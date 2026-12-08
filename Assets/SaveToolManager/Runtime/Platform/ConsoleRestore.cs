using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Newtonsoft.Json.Linq;

namespace SaveToolManager.Platform
{
    public sealed class RestoreResult
    {
        public string safetyDirectory;
        public PreviewSlot slot;
        public bool metadataWarning,durabilityWarning,recovered;
    }
    public static partial class ConsoleBackup
    {
#if UNITY_PS5 && !UNITY_EDITOR
        [DllImport("SaveToolPlatform",CallingConvention=CallingConvention.Cdecl)]
        static extern int SaveToolReplaceSave(string staged,string target);
#endif
        public static int ReplaceSave(string staged,string target)
        {
#if UNITY_PS5 && !UNITY_EDITOR
            return SaveToolReplaceSave(staged,target);
#else
            throw new IOException("console_only");
#endif
        }
        static string ReceiptPath(string root,PreviewSlot slot)
        {
            string key;using(var sha=SHA256.Create())key=Hex(sha.ComputeHash(Encoding.UTF8.GetBytes(slot.directoryName)));
            return Resolve(root,"/data/SaveToolManager/restore-state/"+slot.owner.ToString("x8")+"/"+slot.saveTitleId+"/"+key+".json");
        }
        static string Limited(JObject m,string key,int length)=>new string(((string)m[key]??"").Where(c=>!char.IsControl(c)||c=='\n').Take(length).ToArray());
        // Local display cache only. Never changes the console's savedata.db. A new game save
        // invalidates it by file size/mtime; image integrity is checked during restoration.
        public static void ApplyRestoreReceipt(string root,PreviewSlot slot)
        {
            try{
                string path=ReceiptPath(root,slot);NoLinks(root,path);if(!File.Exists(path))return;
                var m=JObject.Parse(Encoding.UTF8.GetString(ConsoleCatalog.ReadBounded(path,16384)));
                if((int?)m["userId"]!=slot.owner||(string)m["saveTitleId"]!=slot.saveTitleId||(string)m["directoryName"]!=slot.directoryName||(string)m["stamp"]!=Stamp(slot.imagePath))return;
                if(SaveToolInstalledReader.IsPs4Title(slot.saveTitleId)&&(string)m["keyStamp"]!=Stamp(Path.Combine(Path.GetDirectoryName(slot.imagePath),slot.directoryName+".bin")))return;
                slot.name=Limited(m,"name",256);slot.detail=Limited(m,"detail",1024);slot.updated=Limited(m,"updated",64);
                slot.kind=SaveToolInstalledReader.IsPs4Title(slot.saveTitleId)?"Save do PS4":"Save do PS5";slot.metadataKnown=true;
            }catch(Exception e) when(e is IOException||e is UnauthorizedAccessException||e is Newtonsoft.Json.JsonException||e is ArgumentException||e is InvalidCastException||e is FormatException||e is OverflowException){}
        }
        static JObject Manifest(string root,PreviewBackup selected,string gameId,PreviewSlot target,Func<int,BackupDevice> probe,CancellationToken cancel)
        {
            bool ps4=SaveToolInstalledReader.IsPs4Title(gameId);
            if(selected==null||target==null||selected.IsExternal||selected.deviceIndex<0||selected.deviceIndex>8||selected.deviceIdentity==0||!Component(target.directoryName)||!SaveToolInstalledReader.IsSaveTitle(gameId)||!(ps4?SaveToolInstalledReader.IsPs4Title(target.saveTitleId):SaveToolInstalledReader.IsPs5Title(target.saveTitleId))||target.owner<=0||target.owner==255)throw new IOException("restore_incompatible");
            var device=probe(selected.deviceIndex);
            if(device==null||device.identity!=selected.deviceIdentity)throw new IOException("backup_device_changed");
            string parent=Path.Combine(Resolve(root,DevicePath(device.index)),device.index==0?"backups":"SaveToolManager/backups",target.owner.ToString("x8"),gameId);
            string directory=Path.GetFullPath(selected.directory??"");
            if(Path.GetDirectoryName(directory)!=Path.GetFullPath(parent)||!Component(Path.GetFileName(directory))||Path.GetFileName(directory).StartsWith("."))throw new IOException("restore_incompatible");
            // Reuse the bounded schema/path/length validator and pin the manifest shown to the user.
            var current=List(root,target.owner,gameId,new[]{device},cancel).FirstOrDefault(b=>Path.GetFullPath(b.directory)==directory);
            if(current==null||current.manifestHash!=selected.manifestHash||current.contents.saveTitleId!=target.saveTitleId||current.contents.directoryName!=target.directoryName)throw new IOException("restore_incompatible");
            string path=Path.Combine(directory,"backup.json");NoLinks(root,path);byte[] bytes=ConsoleCatalog.ReadBounded(path,1024*1024);
            using(var sha=SHA256.Create())if(Hex(sha.ComputeHash(bytes))!=selected.manifestHash)throw new IOException("restore_incompatible");
            var m=JObject.Parse(Encoding.UTF8.GetString(bytes));
            string expected=Resolve(root,"/user/home/"+target.owner.ToString("x8")+(ps4?"/savedata/":"/savedata_prospero/")+target.saveTitleId);
            string file=Path.GetFileName(target.imagePath);
            if(file!=(string)m["originalFileName"]||(file!=target.directoryName&&file!="sdimg_"+target.directoryName)||Path.GetFullPath(target.imagePath)!=Path.GetFullPath(Path.Combine(expected,file)))throw new IOException("restore_incompatible");
            NoLinks(root,target.imagePath);NoLinks(root,directory);
            return m;
        }
        // replace must atomically replace ONE existing image, returning <0 before any change,
        // 0 on success, or 1 if committed but directory flush failed. No copy-over fallback.
        public static RestoreResult Restore(string root,string gameId,PreviewSlot target,PreviewBackup selected,Func<int,BackupDevice> probe,CancellationToken cancel,Action guardUser,Func<string,string,int> replace,Action<string,long,long> progress=null,Func<SaveRegistration,ISaveRegistration> register=null,Func<string,byte[]> metadataReader=null)
        {
            if(Interlocked.CompareExchange(ref writing,1,0)!=0)throw new IOException("backup_busy");
            string staged=null,receiptTemp=null;
            try{
                Action guard=()=>{
                    cancel.ThrowIfCancellationRequested();guardUser();
                    var d=selected==null?null:probe(selected.deviceIndex);
                    if(d==null||d.identity!=selected.deviceIdentity||d.path!=DevicePath(d.index))throw new IOException("backup_device_changed");
                };
                guard();var m=Manifest(root,selected,gameId,target,probe,cancel);
                if(SaveToolInstalledReader.IsPs4Title(gameId))return RestorePs4(root,gameId,target,selected,m,probe,cancel,guardUser,replace,progress,register);
                if(!File.Exists(target.imagePath))return RestoreMissing(root,gameId,target,selected,m,probe,cancel,guardUser,progress,register,metadataReader);
                long targetBytes,backupBytes;string image=Path.Combine(selected.directory,"save.img");
                if(!ConsoleSaves.IsPs5Image(target.imagePath,out targetBytes)||!ConsoleSaves.IsPs5Image(image,out backupBytes)||targetBytes!=backupBytes)throw new IOException("restore_incompatible");
                using(var a=File.OpenRead(target.imagePath))using(var b=File.OpenRead(image)){
                    a.Position=b.Position=32;for(int i=0;i<4;i++)if(a.ReadByte()!=b.ReadByte())throw new IOException("restore_incompatible");
                    a.Position=b.Position=56;for(int i=0;i<8;i++)if(a.ReadByte()!=b.ReadByte())throw new IOException("restore_incompatible");
                }
                string imageHash=null;
                foreach(var entry in (JArray)m["files"]){
                    guard();string path=Path.Combine(selected.directory,(string)entry["file"]);NoLinks(root,path);long bytes=(long)entry["bytes"];
                    string before=Stamp(path),digest=Hash(path,bytes,guard,n=>progress?.Invoke("Verificando backup… {0}%",n,bytes));
                    if(digest!=(string)entry["sha256"]||Stamp(path)!=before)throw new IOException("backup_verification_failed");
                    if((string)entry["file"]=="save.img")imageHash=digest;
                }
                var console=probe(0);if(console==null)throw new IOException("restore_safety_unavailable");
                string originalStamp=Stamp(target.imagePath);
                var safety=CreateCore(root,gameId,target,console,probe,cancel,(n,total)=>{guardUser();progress?.Invoke("Criando cópia de segurança… {0}%",n,total);});
                string originalHash=(string)JObject.Parse(safety.manifest)["files"][0]["sha256"];
                Action guardConsole=()=>{guard();var c=probe(0);if(c==null||c.identity!=console.identity)throw new IOException("restore_safety_unavailable");};
                guardConsole();
                staged=Path.Combine(Path.GetDirectoryName(target.imagePath),".stm-restore-"+Guid.NewGuid().ToString("N")+".tmp");NoLinks(root,staged);
                using(var input=new FileStream(image,FileMode.Open,FileAccess.Read,FileShare.Read,1024*1024))
                using(var output=new FileStream(staged,FileMode.CreateNew,FileAccess.Write,FileShare.None,1024*1024)){
                    byte[] buffer=new byte[1024*1024];int n;long done=0;
                    while((n=input.Read(buffer,0,buffer.Length))>0){guardConsole();done+=n;if(done>backupBytes)throw new IOException("backup_verification_failed");output.Write(buffer,0,n);progress?.Invoke("Preparando restauração… {0}%",done,backupBytes);}
                    if(done!=backupBytes)throw new IOException("backup_verification_failed");output.Flush(true);
                }
                if(Hash(staged,backupBytes,guardConsole,n=>progress?.Invoke("Verificando cópia… {0}%",n,backupBytes))!=imageHash)throw new IOException("backup_verification_failed");
                if(Hash(target.imagePath,targetBytes,guardConsole,n=>progress?.Invoke("Conferindo slot atual… {0}%",n,targetBytes))!=originalHash||Stamp(target.imagePath)!=originalStamp)throw new IOException("backup_source_changed");
                var restored=new PreviewSlot{owner=target.owner,saveTitleId=target.saveTitleId,directoryName=target.directoryName,imagePath=target.imagePath,bytes=backupBytes,name=Limited(m,"name",256),detail=Limited(m,"detail",1024),updated=Limited(m,"updated",64),kind="Save do PS5",metadataKnown=true};
                string receipt=ReceiptPath(root,target);NoLinks(root,receipt);Directory.CreateDirectory(Path.GetDirectoryName(receipt));receiptTemp=receipt+"."+Guid.NewGuid().ToString("N")+".tmp";
                var state=new JObject{["userId"]=target.owner,["saveTitleId"]=target.saveTitleId,["directoryName"]=target.directoryName,["stamp"]=Stamp(staged),["imageHash"]=imageHash,["name"]=restored.name,["detail"]=restored.detail,["updated"]=restored.updated,["safetyDirectory"]=safety.directory};
                using(var output=new FileStream(receiptTemp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){byte[] b=Encoding.UTF8.GetBytes(state.ToString());output.Write(b,0,b.Length);output.Flush(true);}
                guardConsole();NoLinks(root,target.imagePath);NoLinks(root,staged);
                if(Stamp(target.imagePath)!=originalStamp)throw new IOException("backup_source_changed");
                progress?.Invoke("Aplicando restauração…",0,1);
                // Cancellation is honored until this point. Once committed, report success,
                // even if the user presses Back during the atomic operation.
                guardConsole();int code=replace(staged,target.imagePath);
                if(code<0)throw new IOException("restore_replace_failed_"+code);
                staged=null;
                var result=new RestoreResult{safetyDirectory=safety.directory,slot=restored,durabilityWarning=code!=0};
                try{if(File.Exists(receipt))File.Delete(receipt);File.Move(receiptTemp,receipt);receiptTemp=null;}
                catch(IOException){result.metadataWarning=true;}catch(UnauthorizedAccessException){result.metadataWarning=true;}
                return result;
            }finally{
                try{foreach(string path in new[]{staged,receiptTemp})if(path!=null)try{NoLinks(root,path);if(File.Exists(path))File.Delete(path);}catch(IOException){}catch(UnauthorizedAccessException){}}
                finally{Interlocked.Exchange(ref writing,0);}
            }
        }
    }
}
