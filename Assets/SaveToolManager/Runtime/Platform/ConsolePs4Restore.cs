using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Newtonsoft.Json.Linq;

namespace SaveToolManager.Platform
{
    public static partial class ConsoleBackup
    {
        // A PS4 save is a PFS image plus a sealed key. Two renames are not atomic.
        // Durable originals and a journal allow rollback before catalog access,
        // without requiring the USB to remain connected after an interruption.
        static string Ps4JournalRoot(string root,int user)=>Resolve(root,"/data/SaveToolManager/ps4-restore-pending/"+user.ToString("x8"));
        static void SyncRestoreDirectory(string directory)
        {
#if UNITY_PS5 && !UNITY_EDITOR
            if(SaveToolRecoverySync(directory)!=0)throw new IOException("restore_directory_flush");
#endif
        }
        static void WriteRestoreJson(string path,JObject value)
        {
            using(var f=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                var b=Encoding.UTF8.GetBytes(value.ToString());f.Write(b,0,b.Length);f.Flush(true);
            }
            SyncRestoreDirectory(Path.GetDirectoryName(path));
        }
        static void CopyRestoreFile(string root,string source,string target,long bytes,string hash,Action guard,Action<long,long> progress=null)
        {
            NoLinks(root,source);NoLinks(root,target);
            using(var input=new FileStream(source,FileMode.Open,FileAccess.Read,FileShare.Read,1024*1024))
            using(var output=new FileStream(target,FileMode.CreateNew,FileAccess.Write,FileShare.None,1024*1024)){
                byte[] buffer=new byte[1024*1024];long done=0;int n;
                while((n=input.Read(buffer,0,buffer.Length))>0){guard();done+=n;if(done>bytes)throw new IOException("backup_source_changed");output.Write(buffer,0,n);progress?.Invoke(done,bytes);}
                if(done!=bytes)throw new IOException("backup_source_changed");output.Flush(true);
            }
            if(Hash(target,bytes,guard,null)!=hash)throw new IOException("backup_verification_failed");
        }
        static string Ps4Stage(string directory,string id,string role,int index)=>Path.Combine(directory,".stm-restore-"+id+"-"+role+"-"+index+".tmp");
        static void DeleteRestoreFile(string root,string path){NoLinks(root,path);if(File.Exists(path))File.Delete(path);}
        static void CleanupPs4Journal(string root,string journal,string directory,string id)
        {
            // Retire and flush the journal BEFORE removing the originals it references.
            DeleteRestoreFile(root,journal);SyncRestoreDirectory(Path.GetDirectoryName(journal));
            for(int i=0;i<2;i++)foreach(string role in new[]{"old","new"})DeleteRestoreFile(root,Ps4Stage(directory,id,role,i));
            DeleteRestoreFile(root,journal+".commit");SyncRestoreDirectory(directory);
        }
        static bool ValidHash(string hash)=>hash!=null&&hash.Length==64&&hash.All(Uri.IsHexDigit);
        static void RecoverPs4Journal(string root,int user,string journal,Func<string,string,int> replace)
        {
            NoLinks(root,journal);
            var j=JObject.Parse(Encoding.UTF8.GetString(ConsoleCatalog.ReadBounded(journal,16384)));
            string id=(string)j["id"],title=(string)j["title"],slot=(string)j["slot"],file=(string)j["file"];
            if(id==null||id.Length!=32||!id.All(Uri.IsHexDigit)||Path.GetFileName(journal)!=id+".json"||(int?)j["version"]!=1||(int?)j["user"]!=user||!SaveToolInstalledReader.IsPs4Title(title)||!Component(slot)||(file!=slot&&file!="sdimg_"+slot))throw new IOException("restore_ps4_pending");
            string directory=Resolve(root,"/user/home/"+user.ToString("x8")+"/savedata/"+title);NoLinks(root,directory);
            string marker=journal+".commit";NoLinks(root,marker);
            if(File.Exists(marker)){
                if(Encoding.UTF8.GetString(ConsoleCatalog.ReadBounded(marker,64))!=id)throw new IOException("restore_ps4_pending");
                CleanupPs4Journal(root,journal,directory,id);return;
            }
            var entries=j["entries"] as JArray;if(entries==null||entries.Count!=2)throw new IOException("restore_ps4_pending");
            var targets=new[]{Path.Combine(directory,file),Path.Combine(directory,slot+".bin")};
            var needs=new bool[2];
            // Check BOTH live files and originals before touching either. A game-written
            // file after interruption is never silently overwritten by recovery.
            for(int i=0;i<2;i++){
                string old=(string)entries[i]["old"],next=(string)entries[i]["new"];long bytes=(long?)entries[i]["bytes"]??0;
                if(!ValidHash(old)||!ValidHash(next)||bytes<=0||bytes>64L*1024*1024*1024||(i==1&&bytes!=96))throw new IOException("restore_ps4_pending");
                NoLinks(root,targets[i]);string current=Hash(targets[i],bytes,()=>{},null);
                if(current==old)continue;
                if(current!=next)throw new IOException("restore_ps4_pending");
                string original=Ps4Stage(directory,id,"old",i);NoLinks(root,original);
                if(Hash(original,bytes,()=>{},null)!=old)throw new IOException("restore_ps4_pending");needs[i]=true;
            }
            for(int i=0;i<2;i++)if(needs[i]){
                string original=Ps4Stage(directory,id,"old",i);int rc=replace(original,targets[i]);
                if(rc<0||Hash(targets[i],(long)entries[i]["bytes"],()=>{},null)!=(string)entries[i]["old"])throw new IOException("restore_ps4_pending");
            }
            SyncRestoreDirectory(directory);CleanupPs4Journal(root,journal,directory,id);
        }
        public static void RecoverPs4Restores(string root,int user,Func<string,string,int> replace,CancellationToken cancel)
        {
            if(user<=0||user==255)return;
            if(Interlocked.CompareExchange(ref writing,1,0)!=0)throw new IOException("backup_busy");
            try{RecoverPs4Core(root,user,replace,cancel);}finally{Interlocked.Exchange(ref writing,0);}
        }
        static void RecoverPs4Core(string root,int user,Func<string,string,int> replace,CancellationToken cancel)
        {
            string folder=Ps4JournalRoot(root,user);NoLinks(root,folder);if(!Directory.Exists(folder))return;
            int count=0;
            foreach(string journal in Directory.EnumerateFiles(folder,"*.json")){
                cancel.ThrowIfCancellationRequested();if(++count>256)throw new IOException("restore_ps4_pending");
                try{RecoverPs4Journal(root,user,journal,replace);}catch(Exception e) when(e is IOException||e is UnauthorizedAccessException||e is Newtonsoft.Json.JsonException||e is InvalidCastException||e is FormatException||e is OverflowException){throw new IOException("restore_ps4_pending",e);}
            }
        }
        static RestoreResult RestorePs4(string root,string game,PreviewSlot target,PreviewBackup selected,JObject manifest,Func<int,BackupDevice> probe,CancellationToken cancel,Action guardUser,Func<string,string,int> replace,Action<string,long,long> progress,Func<SaveRegistration,ISaveRegistration> register)
        {
            RecoverPs4Core(root,target.owner,replace,cancel);
            string directory=Path.GetDirectoryName(target.imagePath),key=Path.Combine(directory,target.directoryName+".bin");
            NoLinks(root,key);
            // Recreating the console's PS4 index needs original registration metadata;
            // v2 backups may lack it. Never fabricate a registered slot from UI labels.
            if(!File.Exists(target.imagePath))return RestoreMissing(root,game,target,selected,manifest,probe,cancel,guardUser,progress,register);
            if(!File.Exists(key))throw new IOException("restore_incompatible");
            long bytes,backupBytes;string image=Path.Combine(selected.directory,"save.img");
            if(!ConsoleSaves.IsPs4Image(target.imagePath,out bytes)||!ConsoleSaves.IsPs4Image(image,out backupBytes)||bytes!=backupBytes||!ConsoleSaves.IsPs4Key(key))throw new IOException("restore_incompatible");
            using(var a=File.OpenRead(target.imagePath))using(var b=File.OpenRead(image)){
                a.Position=b.Position=32;for(int i=0;i<4;i++)if(a.ReadByte()!=b.ReadByte())throw new IOException("restore_incompatible");
                a.Position=b.Position=56;for(int i=0;i<8;i++)if(a.ReadByte()!=b.ReadByte())throw new IOException("restore_incompatible");
            }
            var volume=probe(0);if(volume==null)throw new IOException("restore_safety_unavailable");
            Action guard=()=>{cancel.ThrowIfCancellationRequested();guardUser();var usb=probe(selected.deviceIndex);var live=probe(0);if(usb==null||usb.identity!=selected.deviceIdentity||usb.path!=DevicePath(usb.index)||live==null||live.identity!=volume.identity)throw new IOException("backup_device_changed");};
            var entries=(JArray)manifest["files"];
            foreach(var entry in entries){guard();string path=Path.Combine(selected.directory,(string)entry["file"]);NoLinks(root,path);string before=Stamp(path);long length=(long)entry["bytes"];if(Hash(path,length,guard,n=>progress?.Invoke("Verificando backup… {0}%",n,length))!=(string)entry["sha256"]||Stamp(path)!=before)throw new IOException("backup_verification_failed");}
            string[] liveFiles={target.imagePath,key};string[] stamps=liveFiles.Select(Stamp).ToArray();
            var safety=CreateCore(root,game,target,volume,probe,cancel,(n,total)=>{guard();progress?.Invoke("Criando cópia de segurança… {0}%",n,total);});
            var oldEntries=(JArray)JObject.Parse(safety.manifest)["files"];
            string[] names={"save.img","key.bin"};long[] sizes={bytes,96};
            string[] oldHashes=names.Select(n=>(string)oldEntries.Single(e=>(string)e["file"]==n)["sha256"]).ToArray();
            string[] newHashes=names.Select(n=>(string)entries.Single(e=>(string)e["file"]==n)["sha256"]).ToArray();
            string id=Guid.NewGuid().ToString("N"),folder=Ps4JournalRoot(root,target.owner);NoLinks(root,folder);Directory.CreateDirectory(folder);SyncRestoreDirectory(Path.GetDirectoryName(folder));SyncRestoreDirectory(Resolve(root,"/data/SaveToolManager"));
            string journal=Path.Combine(folder,id+".json");bool prepared=false,committed=false,applying=false;bool warning=false;
            try{
                for(int i=0;i<2;i++){
                    CopyRestoreFile(root,Path.Combine(safety.directory,names[i]),Ps4Stage(directory,id,"old",i),sizes[i],oldHashes[i],guard);
                    CopyRestoreFile(root,Path.Combine(selected.directory,names[i]),Ps4Stage(directory,id,"new",i),sizes[i],newHashes[i],guard,(n,total)=>progress?.Invoke("Preparando restauração… {0}%",n,total));
                }
                SyncRestoreDirectory(directory);
                for(int i=0;i<2;i++)if(Stamp(liveFiles[i])!=stamps[i]||Hash(liveFiles[i],sizes[i],guard,null)!=oldHashes[i])throw new IOException("backup_source_changed");
                var records=new JArray();for(int i=0;i<2;i++)records.Add(new JObject{["old"]=oldHashes[i],["new"]=newHashes[i],["bytes"]=sizes[i]});
                // A partially written JSON is never published as a recovery journal.
                string pending=journal+".tmp";NoLinks(root,pending);
                WriteRestoreJson(pending,new JObject{["version"]=1,["id"]=id,["user"]=target.owner,["title"]=target.saveTitleId,["slot"]=target.directoryName,["file"]=Path.GetFileName(target.imagePath),["entries"]=records});
                File.Move(pending,journal);prepared=true;SyncRestoreDirectory(folder);
                guard();for(int i=0;i<2;i++)if(Stamp(liveFiles[i])!=stamps[i])throw new IOException("backup_source_changed");
                progress?.Invoke("Aplicando restauração…",0,1);guard();
                // No cancellation/profile/USB dependence after the first rename.
                applying=true;
                for(int i=0;i<2;i++){
                    int rc=replace(Ps4Stage(directory,id,"new",i),liveFiles[i]);if(rc<0)throw new IOException("restore_replace_failed_"+rc);warning|=rc!=0;
                }
                for(int i=0;i<2;i++)if(Hash(liveFiles[i],sizes[i],()=>{},null)!=newHashes[i])throw new IOException("backup_verification_failed");
                SyncRestoreDirectory(directory);
                using(var f=new FileStream(journal+".commit",FileMode.CreateNew,FileAccess.Write,FileShare.None)){byte[] token=Encoding.ASCII.GetBytes(id);f.Write(token,0,token.Length);f.Flush(true);}
                committed=true;try{SyncRestoreDirectory(folder);}catch(IOException){warning=true;}
                var restored=new PreviewSlot{owner=target.owner,saveTitleId=target.saveTitleId,directoryName=target.directoryName,imagePath=target.imagePath,bytes=bytes,name=Limited(manifest,"name",256),detail=Limited(manifest,"detail",1024),updated=Limited(manifest,"updated",64),kind="Save do PS4",metadataKnown=true};
                var result=new RestoreResult{slot=restored,safetyDirectory=safety.directory,durabilityWarning=warning};
                try{
                    string receipt=ReceiptPath(root,target);NoLinks(root,receipt);Directory.CreateDirectory(Path.GetDirectoryName(receipt));DeleteRestoreFile(root,receipt);
                    WriteRestoreJson(receipt,new JObject{["userId"]=target.owner,["saveTitleId"]=target.saveTitleId,["directoryName"]=target.directoryName,["stamp"]=Stamp(target.imagePath),["keyStamp"]=Stamp(key),["name"]=restored.name,["detail"]=restored.detail,["updated"]=restored.updated,["safetyDirectory"]=safety.directory});
                }catch(IOException){result.metadataWarning=true;}catch(UnauthorizedAccessException){result.metadataWarning=true;}
                try{CleanupPs4Journal(root,journal,directory,id);}catch(IOException){result.durabilityWarning=true;}catch(UnauthorizedAccessException){result.durabilityWarning=true;}
                return result;
            }catch(Exception original){
                if(prepared&&!committed){try{DeleteRestoreFile(root,journal+".commit");if(applying)RecoverPs4Journal(root,target.owner,journal,replace);else CleanupPs4Journal(root,journal,directory,id);prepared=false;}catch(Exception rollback){throw new IOException("restore_ps4_pending",new AggregateException(original,rollback));}}
                throw;
            }finally{
                if(!prepared)foreach(string path in new[]{Ps4Stage(directory,id,"old",0),Ps4Stage(directory,id,"old",1),Ps4Stage(directory,id,"new",0),Ps4Stage(directory,id,"new",1),journal+".tmp"})try{DeleteRestoreFile(root,path);}catch(IOException){}catch(UnauthorizedAccessException){}
            }
        }
    }
}
