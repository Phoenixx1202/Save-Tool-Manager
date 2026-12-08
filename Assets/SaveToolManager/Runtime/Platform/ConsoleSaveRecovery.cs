using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Newtonsoft.Json.Linq;

namespace SaveToolManager.Platform
{
    public sealed class SaveRegistration
    {
        public string database,title,directory,game,main,sub,detail,time;
        public int user;
        public long blocks,systemBlocks,sizeKiB,account,listParam;
    }
    public interface ISaveRegistration : IDisposable { void Commit(); }
    public static partial class ConsoleBackup
    {
#if UNITY_PS5 && !UNITY_EDITOR
        [DllImport("__Internal",CallingConvention=CallingConvention.Cdecl)]static extern int SaveToolSaveIndexBegin(string path,int user,string title,string directory,string game,string main,string sub,string detail,string time,long blocks,long systemBlocks,long sizeKiB,long account,long listParam,out IntPtr handle);
        [DllImport("__Internal",CallingConvention=CallingConvention.Cdecl)]static extern int SaveToolSaveIndexFinish(IntPtr handle,int commit);
        [DllImport("__Internal",CallingConvention=CallingConvention.Cdecl)]static extern int SaveToolRecoverySync(string path);
#endif
        sealed class NativeRegistration : ISaveRegistration
        {
            IntPtr handle;
            public NativeRegistration(SaveRegistration row){
#if UNITY_PS5 && !UNITY_EDITOR
                string error;var account=ConsoleAccountActivation.Read(row.user,out error);
                if(account==null||Convert.ToUInt64(account.accountId,16)!=unchecked((ulong)row.account))throw new IOException("recovery_account_mismatch");
                int rc=SaveToolSaveIndexBegin(row.database,row.user,row.title,row.directory,row.game,row.main,row.sub,row.detail,row.time,row.blocks,row.systemBlocks,row.sizeKiB,row.account,row.listParam,out handle);
                if(rc!=0)throw new IOException("recovery_registration_"+rc);
#else
                throw new IOException("console_only");
#endif
            }
            public void Commit(){
#if UNITY_PS5 && !UNITY_EDITOR
                var h=handle;handle=IntPtr.Zero;int rc=SaveToolSaveIndexFinish(h,1);if(rc!=0)throw new IOException("recovery_registration_"+rc);
#endif
            }
            public void Dispose(){
#if UNITY_PS5 && !UNITY_EDITOR
                if(handle!=IntPtr.Zero){SaveToolSaveIndexFinish(handle,0);handle=IntPtr.Zero;}
#endif
            }
        }
        // Recovery needs original SFO metadata, not labels inferred from the UI.
        public static SaveRegistration RecoveryMetadata(byte[] data,PreviewSlot slot,string game,string database)
        {
            Func<int,int,ulong> le=(offset,count)=>{if(offset<0||offset>data.Length-count)throw new IOException("recovery_metadata_missing");ulong n=0;for(int i=count-1;i>=0;i--)n=(n<<8)|data[offset+i];return n;};
            if(data.Length<20||le(0,4)!=0x46535000)throw new IOException("recovery_metadata_missing");
            long keys=(long)le(8,4),values=(long)le(12,4),count=(long)le(16,4);
            if(count>512||20+count*16>data.Length||keys<20+count*16||keys>=values||values>data.Length)throw new IOException("recovery_metadata_missing");
            var fields=new Dictionary<string,byte[]>();
            for(int i=0;i<count;i++){
                int at=20+i*16;long key=keys+(long)le(at,2),pos=values+(long)le(at+12,4),len=(long)le(at+4,4);
                if(key>=values||pos<values||len<0||pos+len>data.Length)throw new IOException("recovery_metadata_missing");
                int end=(int)key;while(end<values&&data[end]!=0)end++;
                if(end==values||end-key>128)throw new IOException("recovery_metadata_missing");
                string name=Encoding.ASCII.GetString(data,(int)key,end-(int)key);
                if(fields.ContainsKey(name))throw new IOException("recovery_metadata_missing");
                fields.Add(name,data.Skip((int)pos).Take((int)len).ToArray());
            }
            Func<string,string> text=key=>fields.ContainsKey(key)?Encoding.UTF8.GetString(fields[key]).TrimEnd('\0'):"";
            Func<string,long> number=key=>{byte[] b;if(!fields.TryGetValue(key,out b)||(b.Length!=4&&b.Length!=8))throw new IOException("recovery_metadata_missing");ulong n=0;for(int i=b.Length-1;i>=0;i--)n=(n<<8)|b[i];return unchecked((long)n);};
            if(text("TITLE_ID")!=slot.saveTitleId||text("SAVEDATA_DIRECTORY")!=slot.directoryName||(fields.ContainsKey("USER_ID")&&number("USER_ID")!=slot.owner))throw new IOException("restore_incompatible");
            long blocks=number("SAVEDATA_BLOCKS"),system=SaveToolInstalledReader.IsPs4Title(game)&&!fields.ContainsKey("SYSTEM_BLOCKS")?0:number("SYSTEM_BLOCKS"),account=number("ACCOUNT_ID");
            if(blocks<=0||blocks>1048576||system<0||system>1048576||text("MAINTITLE").Length==0||text("MAINTITLE").Length>512||text("SUBTITLE").Length>512||text("DETAIL").Length>2048)throw new IOException("recovery_metadata_missing");
            return new SaveRegistration{database=database,user=slot.owner,title=slot.saveTitleId,directory=slot.directoryName,game=game,main=text("MAINTITLE"),sub=text("SUBTITLE"),detail=text("DETAIL"),time=DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.00Z"),blocks=blocks,systemBlocks=system,sizeKiB=slot.bytes/1024,account=account,listParam=number("SAVEDATA_LIST_PARAM")};
        }
        static RestoreResult RestoreMissing(string root,string game,PreviewSlot target,PreviewBackup backup,JObject manifest,Func<int,BackupDevice> probe,CancellationToken cancel,Action guardUser,Action<string,long,long> progress,Func<SaveRegistration,ISaveRegistration> register,Func<string,byte[]> metadataReader=null)
        {
            bool ps4=SaveToolInstalledReader.IsPs4Title(game);
            var created=new List<Tuple<string,string>>();var staged=new List<string>();bool committed=false;
            Action guard=()=>{cancel.ThrowIfCancellationRequested();guardUser();var device=probe(backup.deviceIndex);if(device==null||device.identity!=backup.deviceIdentity)throw new IOException("backup_device_changed");};
            try{
                guard();var entries=(JArray)manifest["files"];
                bool hasSfo=entries.Any(e=>(string)e["file"]=="param.sfo");
                if(ps4&&!hasSfo)throw new IOException("recovery_metadata_missing");
                foreach(var entry in entries){string p=Path.Combine(backup.directory,(string)entry["file"]);NoLinks(root,p);long n=(long)entry["bytes"];if(Hash(p,n,guard,v=>progress?.Invoke("Verificando backup… {0}%",v,n))!=(string)entry["sha256"])throw new IOException("backup_verification_failed");}
                string image=Path.Combine(backup.directory,"save.img");long size;if(!(ps4?ConsoleSaves.IsPs4Image(image,out size):ConsoleSaves.IsPs5Image(image,out size)))throw new IOException("backup_invalid_image");
                target.bytes=size;
                string db=Resolve(root,(ps4?"/system_data/savedata/":"/system_data/savedata_prospero/")+target.owner.ToString("x8")+"/db/user/savedata.db");NoLinks(root,db);
                var sfo=hasSfo?ConsoleCatalog.ReadBounded(Path.Combine(backup.directory,"param.sfo"),32768):ReadPs5RecoveryMetadata(root,game,target,image,probe,guard,metadataReader);
                if(hasSfo)using(var sha=System.Security.Cryptography.SHA256.Create())if(Hex(sha.ComputeHash(sfo))!=(string)entries.First(e=>(string)e["file"]=="param.sfo")["sha256"])throw new IOException("backup_verification_failed");
                if(!ps4)ValidateRecoverySfo(sfo,target,game);
                var metadata=RecoveryMetadata(sfo,target,game,db);
                var volume=probe(0);if(volume==null)throw new IOException("restore_safety_unavailable");
                string metaRoot=Resolve(root,"/user/home/"+target.owner.ToString("x8")+(ps4?"/savedata_meta/user/":"/savedata_prospero_meta/user/")+target.saveTitleId);
                var plan=new List<Tuple<string,string,string,long>>();
                foreach(var entry in entries){string name=(string)entry["file"],destination=name=="save.img"?target.imagePath:name=="key.bin"&&ps4?Path.Combine(Path.GetDirectoryName(target.imagePath),target.directoryName+".bin"):Path.Combine(metaRoot,name=="icon0.png"?target.directoryName+"_icon0.png":"sce_bu_"+target.directoryName+".sfo");
                    NoLinks(root,destination);if(File.Exists(destination))throw new IOException("recovery_target_exists");
                    plan.Add(Tuple.Create(Path.Combine(backup.directory,name),destination,(string)entry["sha256"],(long)entry["bytes"]));
                }
                if(!hasSfo){
                    string destination=Path.Combine(metaRoot,"sce_bu_"+target.directoryName+".sfo");NoLinks(root,destination);
                    if(File.Exists(destination))throw new IOException("recovery_target_exists");
                    string digest;using(var sha=System.Security.Cryptography.SHA256.Create())digest=Hex(sha.ComputeHash(sfo));
                    plan.Add(Tuple.Create((string)null,destination,digest,(long)sfo.Length));
                }
                foreach(var item in plan){
                    guard();NoLinks(root,item.Item2);Directory.CreateDirectory(Path.GetDirectoryName(item.Item2));
                    string temp=Path.Combine(Path.GetDirectoryName(item.Item2),".stm-recover-"+Guid.NewGuid().ToString("N")+".tmp");staged.Add(temp);
                    using(var src=item.Item1==null?(Stream)new MemoryStream(sfo,false):File.OpenRead(item.Item1))using(var dst=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                        byte[] buffer=new byte[1024*1024];long done=0;int n;while((n=src.Read(buffer,0,buffer.Length))>0){guard();done+=n;if(done>item.Item4)throw new IOException("backup_source_changed");dst.Write(buffer,0,n);progress?.Invoke("Preparando restauração… {0}%",done,item.Item4);}if(done!=item.Item4)throw new IOException("backup_source_changed");dst.Flush(true);
                    }
                    if(Hash(temp,item.Item4,guard,null)!=item.Item3)throw new IOException("backup_verification_failed");
                }
                // Acquire the database write lock only after copying and verification.
                // Registration refuses any existing row and any unsupported schema.
                guard();NoLinks(root,db);
                using(var transaction=(register??(row=>new NativeRegistration(row)))(metadata)){
                    for(int i=0;i<plan.Count;i++){
                        guard();var live=probe(0);if(live==null||live.identity!=volume.identity)throw new IOException("backup_device_changed");
                        NoLinks(root,plan[i].Item2);if(File.Exists(plan[i].Item2))throw new IOException("recovery_target_exists");
                        string stamp=Stamp(staged[i]);File.Move(staged[i],plan[i].Item2);created.Add(Tuple.Create(plan[i].Item2,stamp));
                    }
#if UNITY_PS5 && !UNITY_EDITOR
                    foreach(string directory in plan.Select(p=>Path.GetDirectoryName(p.Item2)).Distinct())if(SaveToolRecoverySync(directory)!=0)throw new IOException("recovery_directory_flush");
#endif
                    guard();transaction.Commit();committed=true;
                    MetadataLog(root,"restore-registered",target,"source="+backup.directory);
                }
                return new RestoreResult{recovered=true,slot=new PreviewSlot{owner=target.owner,saveTitleId=target.saveTitleId,directoryName=target.directoryName,imagePath=target.imagePath,bytes=size,name=metadata.sub,detail=metadata.detail,updated=metadata.time,kind=ps4?"Save do PS4":"Save do PS5",metadataKnown=true}};
            }catch(Exception e){MetadataLog(root,"restore-registration-failed",target,e.Message);throw;}finally{
                foreach(string path in staged)try{NoLinks(root,path);if(File.Exists(path))File.Delete(path);}catch(IOException){}catch(UnauthorizedAccessException){}
                if(!committed)foreach(var item in created)try{NoLinks(root,item.Item1);if(File.Exists(item.Item1)&&Stamp(item.Item1)==item.Item2)File.Delete(item.Item1);}catch(IOException){}catch(UnauthorizedAccessException){}
            }
        }
    }
}
