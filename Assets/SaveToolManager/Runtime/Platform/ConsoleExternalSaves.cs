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
    public static partial class ConsoleBackup
    {
        // Exact layout: imports/<PS5|PS4>/<title>/sdimg_<slot>; PS4 requires <slot>.bin.
        public static PreviewBackup[] ExternalList(string root,int user,string gameId,BackupDevice[] devices,CancellationToken cancel,string[] knownGames=null){
            var result=new List<PreviewBackup>();
            if(user<=0||user==255||(gameId!=null&&!SaveToolInstalledReader.IsSaveTitle(gameId)))return result.ToArray();
            foreach(var device in devices){
                if(device.identity==0||device.path!=DevicePath(device.index))continue;
                var roots=new[]{device.path+(device.index==0?"/imports":"/SaveToolManager/imports")};
                foreach(string path in roots){
                    var pending=new Stack<Tuple<string,int>>();pending.Push(Tuple.Create(Resolve(root,path),0));int visited=0;
                    while(pending.Count>0&&visited<10000){
                        cancel.ThrowIfCancellationRequested();var dir=pending.Pop();
                        try{
                            NoLinks(root,dir.Item1);if(!System.IO.Directory.Exists(dir.Item1))continue;
                            foreach(string entry in System.IO.Directory.EnumerateFileSystemEntries(dir.Item1)){
                                cancel.ThrowIfCancellationRequested();if(++visited>10000)break;
                                try{
                                    NoLinks(root,entry);
                                    if(System.IO.Directory.Exists(entry)){
                                        string folder=Path.GetFileName(entry);
                                        bool accepted=dir.Item2==0?(folder=="PS5"||folder=="PS4"):dir.Item2==1&&(Path.GetFileName(dir.Item1)=="PS4"?SaveToolInstalledReader.IsPs4Title(folder):SaveToolInstalledReader.IsPs5Title(folder))&&(gameId==null||folder==gameId);
                                        if(accepted)pending.Push(Tuple.Create(entry,dir.Item2+1));continue;
                                    }
                                    string name=Path.GetFileName(entry);
                                    if(dir.Item2==0&&name.EndsWith(".zip",StringComparison.OrdinalIgnoreCase)){
                                        try{result.AddRange(ShareEntries(root,user,gameId,entry,device,cancel));}
                                        catch(Exception e) when(e is InvalidDataException||e is ArgumentException||e is NotSupportedException||e is OverflowException||e is Newtonsoft.Json.JsonException||e is InvalidCastException||e is FormatException||e is InvalidOperationException){}
                                        continue;
                                    }
                                    if(dir.Item2==2&&SaveToolInstalledReader.IsPs4Title(Path.GetFileName(dir.Item1))&&name.EndsWith(".zip",StringComparison.OrdinalIgnoreCase)){
                                        try{var apollo=ApolloEntry(root,user,Path.GetFileName(dir.Item1),entry,device,cancel);if(apollo!=null)result.Add(apollo);}
                                        catch(InvalidDataException){}catch(ArgumentException){}catch(NotSupportedException){}catch(OverflowException){}
                                        continue;
                                    }
                                    if(!name.StartsWith("sdimg_",StringComparison.Ordinal)||!Component(name.Substring(6)))continue;
                                    if(dir.Item2!=2)continue;
                                    string title=Path.GetFileName(Path.GetDirectoryName(entry));
                                    bool ps4=SaveToolInstalledReader.IsPs4Title(title);string slot=name.Substring(6),key=null;
                                    if(slot.StartsWith("sce_bu_",StringComparison.Ordinal))continue;
                                    long bytes;if(!(ps4?ConsoleSaves.IsPs4Image(entry,out bytes):ConsoleSaves.IsPs5Image(entry,out bytes)))continue;
                                    if(ps4){key=Path.Combine(dir.Item1,slot+".bin");NoLinks(root,key);if(!ConsoleSaves.IsPs4Key(key))continue;}
                                    else using(var f=File.OpenRead(entry)){f.Position=0x800;byte[] magic=new byte[8];if(f.Read(magic,0,8)!=8||Encoding.ASCII.GetString(magic)!="pfsSKKey")continue;}
                                    result.Add(new PreviewBackup{gameTitleId=title,externalPath=entry,externalStamp=Stamp(entry),externalKeyPath=key,externalKeyStamp=key==null?null:Stamp(key),directory=Path.GetDirectoryName(entry),name=Path.GetFileName(Path.GetDirectoryName(entry))+" / "+slot,source=device.Name,created=File.GetLastWriteTimeUtc(entry).ToString("O"),deviceIndex=device.index,deviceIdentity=device.identity,
                                        contents=new PreviewSlot{owner=user,saveTitleId=title,directoryName=slot,bytes=bytes,backupOnly=true,externalOnly=true,name=slot,kind="Save externo",updated=File.GetLastWriteTimeUtc(entry).ToString("O"),imagePath=ExternalTarget(root,user,title,slot,name)}});
                                }catch(IOException){}catch(UnauthorizedAccessException){}
                            }
                        }catch(IOException){}catch(UnauthorizedAccessException){}
                    }
                }
            }
            result.AddRange(ForeignBackupSaves(root,user,gameId,devices,cancel));
            var console=devices.FirstOrDefault(d=>d.index==0&&d.identity!=0&&d.path==DevicePath(0));
            if(console!=null)result.AddRange(ForeignProfileSaves(root,user,gameId,console,cancel,knownGames));
            return result.OrderBy(b=>b.name,StringComparer.Ordinal).ToArray();
        }
        static string ExternalTarget(string root,int user,string title,string slot,string original){
            string parent=Resolve(root,"/user/home/"+user.ToString("x8")+(SaveToolInstalledReader.IsPs4Title(title)?"/savedata/":"/savedata_prospero/")+title);
            foreach(string name in new[]{"sdimg_"+slot,slot})if(File.Exists(Path.Combine(parent,name)))return Path.Combine(parent,name);
            return Path.Combine(parent,original);
        }
        static string SourceProfileName(string root,int user){
            try{
                string path=Resolve(root,"/user/home/"+user.ToString("x8")+"/username.dat");NoLinks(root,path);
                byte[] bytes=ConsoleCatalog.ReadBounded(path,256);int end=Array.IndexOf(bytes,(byte)0);
                string name=new UTF8Encoding(false,true).GetString(bytes,0,end<0?bytes.Length:end).Trim();
                if(name.Length>0&&name.Length<=64&&!name.Any(char.IsControl))return name;
            }catch(IOException){}catch(UnauthorizedAccessException){}catch(DecoderFallbackException){}
            string fallback=ConsolePlatform.StoredUserName(user);return string.IsNullOrWhiteSpace(fallback)?user.ToString("X8"):fallback;
        }
        static IEnumerable<PreviewBackup> ForeignBackupSaves(string root,int destination,string gameId,BackupDevice[] devices,CancellationToken cancel){
            var result=new List<PreviewBackup>();
            foreach(var device in devices){
                cancel.ThrowIfCancellationRequested();
                if(device.index<0||device.index>8||device.identity==0||device.path!=DevicePath(device.index))continue;
                string parent=Path.Combine(Resolve(root,device.path),device.index==0?"backups":"SaveToolManager/backups");
                try{
                    NoLinks(root,parent);if(!Directory.Exists(parent))continue;
                    foreach(string profile in Directory.EnumerateDirectories(parent).Take(64)){
                        cancel.ThrowIfCancellationRequested();string hex=Path.GetFileName(profile);
                        if(hex.Length!=8||!int.TryParse(hex,System.Globalization.NumberStyles.HexNumber,System.Globalization.CultureInfo.InvariantCulture,out var sourceUser)||sourceUser<=0||sourceUser==255||sourceUser==destination||hex!=sourceUser.ToString("x8"))continue;
                        try{
                            NoLinks(root,profile);
                            var titles=gameId!=null?new[]{gameId}:Directory.EnumerateDirectories(profile).Take(8192).Select(Path.GetFileName).Where(SaveToolInstalledReader.IsSaveTitle).ToArray();
                            string name=SourceProfileName(root,sourceUser);
                            foreach(string title in titles)foreach(var backup in List(root,sourceUser,title,new[]{device},cancel)){
                                cancel.ThrowIfCancellationRequested();string image=Path.Combine(backup.directory,"save.img");long bytes;
                                bool ps4=SaveToolInstalledReader.IsPs4Title(title);
                                if(!(ps4?ConsoleSaves.IsPs4Image(image,out bytes):ConsoleSaves.IsPs5Image(image,out bytes)))continue;
                                if(ps4){backup.externalKeyPath=Path.Combine(backup.directory,"key.bin");NoLinks(root,backup.externalKeyPath);if(!ConsoleSaves.IsPs4Key(backup.externalKeyPath))continue;backup.externalKeyStamp=Stamp(backup.externalKeyPath);}
                                backup.gameTitleId=title;backup.sourceUser=sourceUser;backup.sourceProfile=name;
                                backup.externalPath=image;backup.externalStamp=Stamp(image);backup.name=name+" · "+backup.name;
                                var slot=backup.contents;slot.imagePath=ExternalTarget(root,destination,slot.saveTitleId,slot.directoryName,Path.GetFileName(slot.imagePath));
                                slot.owner=destination;slot.backupOnly=slot.externalOnly=true;slot.kind="Save de outro usuário";
                                result.Add(backup);
                            }
                        }catch(IOException){}catch(UnauthorizedAccessException){}
                    }
                }catch(IOException){}catch(UnauthorizedAccessException){}
            }
            return result;
        }
        static JObject ExternalManifest(string root,PreviewBackup backup){
            if(string.IsNullOrEmpty(backup.manifestHash))return null;
            string path=Path.Combine(backup.directory,"backup.json");NoLinks(root,path);byte[] bytes=ConsoleCatalog.ReadBounded(path,1024*1024);
            using(var sha=System.Security.Cryptography.SHA256.Create())if(Hex(sha.ComputeHash(bytes))!=backup.manifestHash)throw new IOException("backup_source_changed");
            return JObject.Parse(Encoding.UTF8.GetString(bytes));
        }
        static IEnumerable<PreviewBackup> ForeignProfileSaves(string root,int destination,string gameId,BackupDevice console,CancellationToken cancel,string[] knownGames){
            var result=new List<PreviewBackup>();string home=Resolve(root,"/user/home");
            try{
                NoLinks(root,home);if(!Directory.Exists(home))return result;int count=0;
                foreach(string profile in Directory.EnumerateDirectories(home)){
                    cancel.ThrowIfCancellationRequested();if(++count>64)break;
                    string hex=Path.GetFileName(profile);
                    if(hex.Length!=8||!int.TryParse(hex,System.Globalization.NumberStyles.HexNumber,System.Globalization.CultureInfo.InvariantCulture,out var sourceUser)||sourceUser<=0||sourceUser==255||sourceUser==destination)continue;
                    try{
                        NoLinks(root,profile);var discovered=new List<string>();
                        foreach(string area in new[]{"savedata_prospero","savedata"}){
                            string saves=Path.Combine(profile,area);NoLinks(root,saves);
                            if(Directory.Exists(saves))discovered.AddRange(Directory.EnumerateDirectories(saves).Take(8192).Select(Path.GetFileName).Where(SaveToolInstalledReader.IsSaveTitle));
                        }
                        var ids=gameId!=null?new[]{gameId}:discovered.Concat(knownGames??new string[0]).Distinct().ToArray();
                        var snapshot=ConsoleSaves.Read(root,sourceUser,ids,cancel);string profileName=SourceProfileName(root,sourceUser);
                        var seen=new HashSet<string>(StringComparer.Ordinal);
                        foreach(var title in snapshot.titles.Where(t=>SaveToolInstalledReader.IsSaveTitle(t.Key)&&(gameId==null||t.Key==gameId)).OrderByDescending(t=>(knownGames??new string[0]).Contains(t.Key))){
                            foreach(var slot in title.Value){
                                cancel.ThrowIfCancellationRequested();NoLinks(root,slot.imagePath);if(!seen.Add(slot.imagePath))continue;
                                string key=SaveToolInstalledReader.IsPs4Title(slot.saveTitleId)?Path.Combine(Path.GetDirectoryName(slot.imagePath),slot.directoryName+".bin"):null;
                                if(key!=null){NoLinks(root,key);if(!ConsoleSaves.IsPs4Key(key))continue;}
                                result.Add(new PreviewBackup{externalKeyPath=key,externalKeyStamp=key==null?null:Stamp(key),gameTitleId=title.Key,sourceUser=sourceUser,sourceProfile=profileName,externalPath=slot.imagePath,externalStamp=Stamp(slot.imagePath),directory=Path.GetDirectoryName(slot.imagePath),name=profileName+" · "+slot.name,source="Console",created=slot.updated,deviceIndex=0,deviceIdentity=console.identity,
                                    contents=new PreviewSlot{owner=destination,saveTitleId=slot.saveTitleId,directoryName=slot.directoryName,bytes=slot.bytes,backupOnly=true,externalOnly=true,name=slot.name,detail=slot.detail,kind="Save de outro usuário",updated=slot.updated,imagePath=ExternalTarget(root,destination,slot.saveTitleId,slot.directoryName,Path.GetFileName(slot.imagePath))}});
                            }
                        }
                    }catch(IOException){}catch(UnauthorizedAccessException){}
                }
            }catch(IOException){}catch(UnauthorizedAccessException){}
            return result;
        }
        static byte[] ResignExternalCopy(string image,string mount,string game,string title,string slot,int user,ulong account,Action guard){
            return ConsoleImportWorker.Resign(image,game,title,slot,user,account,guard);
        }
        // Produces a verified, same-user backup. Installing it is a separate confirmed restore.
        public static PreviewBackup PrepareExternal(string root,int user,ulong account,string game,PreviewBackup selected,Func<int,BackupDevice> probe,CancellationToken cancel,Action guardUser,Action<string,long,long> progress=null,Func<string,string,string,string,string,int,ulong,Action,byte[]> resign=null,Func<byte[]> openPsid=null){
            if(Interlocked.CompareExchange(ref writing,1,0)!=0)throw new IOException("backup_busy");
            string work=null;bool unsafeMount=false;
            try{
                if(account==0||user<=0||user==255)throw new IOException("import_account_inactive");
                if(selected==null||!selected.IsExternal||!SaveToolInstalledReader.IsSaveTitle(game))throw new IOException("import_invalid_selection");
                bool ps4=SaveToolInstalledReader.IsPs4Title(game);
                var device=probe(selected.deviceIndex);var console=probe(0);
                if(device==null||console==null||device.identity!=selected.deviceIdentity)throw new IOException("backup_device_changed");
                var current=ExternalList(root,user,game,new[]{device},cancel).FirstOrDefault(b=>b.externalPath==selected.externalPath&&b.externalStamp==selected.externalStamp&&b.sourceUser==selected.sourceUser&&b.manifestHash==selected.manifestHash&&b.externalKeyPath==selected.externalKeyPath&&b.externalKeyStamp==selected.externalKeyStamp&&b.shareSlot==selected.shareSlot&&b.shareManifestHash==selected.shareManifestHash);
                if(current==null||current.apolloZip!=selected.apolloZip||current.shareZip!=selected.shareZip)throw new IOException("backup_source_changed");
                bool apollo=current.apolloZip,shared=current.shareZip,createApollo=false;
                string sourceImage=apollo?current.contents.imagePath:current.externalPath;
                string sourceKey=apollo?Path.Combine(Path.GetDirectoryName(sourceImage),current.contents.directoryName+".bin"):current.externalKeyPath;
                string baseStamp=null,keyStamp=null;long size=current.contents.bytes;
                if(apollo){
                    NoLinks(root,sourceImage);NoLinks(root,sourceKey);
                    bool hasImage=File.Exists(sourceImage),hasKey=File.Exists(sourceKey);
                    if(hasImage!=hasKey)throw new IOException("import_apollo_partial_slot");
                    createApollo=!hasImage;
                    if(createApollo)size=ApolloCreationSize(current,()=>cancel.ThrowIfCancellationRequested());
                    else if(!ConsoleSaves.IsPs4Image(sourceImage,out size)||!ConsoleSaves.IsPs4Key(sourceKey))throw new IOException("backup_invalid_image");
                    string pending=Ps4JournalRoot(root,user);NoLinks(root,pending);
                    if(Directory.Exists(pending)&&Directory.EnumerateFiles(pending,"*.json").Any())throw new IOException("restore_ps4_pending");
                    if(!createApollo){baseStamp=Stamp(sourceImage);keyStamp=Stamp(sourceKey);}
                }
                Action guard=()=>{cancel.ThrowIfCancellationRequested();guardUser();var d=probe(device.index);var c=probe(0);if(d==null||d.identity!=device.identity||c==null||c.identity!=console.identity)throw new IOException("backup_device_changed");NoLinks(root,current.externalPath);if(Stamp(current.externalPath)!=current.externalStamp)throw new IOException("backup_source_changed");if(ps4&&!createApollo&&!shared){NoLinks(root,sourceKey);if(Stamp(sourceKey)!=(apollo?keyStamp:current.externalKeyStamp)||!ConsoleSaves.IsPs4Key(sourceKey))throw new IOException("backup_source_changed");}if(createApollo){NoLinks(root,sourceImage);NoLinks(root,sourceKey);if(File.Exists(sourceImage)||File.Exists(sourceKey))throw new IOException("backup_source_changed");}if(apollo&&!createApollo){NoLinks(root,sourceImage);if(Stamp(sourceImage)!=baseStamp)throw new IOException("backup_source_changed");}ExternalManifest(root,current);};
                guard();var sourceManifest=ExternalManifest(root,current);
                if(sourceManifest!=null)foreach(var entry in (JArray)sourceManifest["files"]){
                    string path=Path.Combine(current.directory,(string)entry["file"]);NoLinks(root,path);long bytes=(long)entry["bytes"];
                    if(Hash(path,bytes,guard,null)!=(string)entry["sha256"])throw new IOException("backup_verification_failed");
                }
                guard();string id=Guid.NewGuid().ToString("N");work=Resolve(root,"/data/SaveToolManager/import-work/"+id);NoLinks(root,work);Directory.CreateDirectory(work);
                string image=Path.Combine(work,"save.img");
                string archiveHash=(apollo||shared)?Hash(current.externalPath,new FileInfo(current.externalPath).Length,guard,null):null;
                if(console.freeBytes>=0&&console.freeBytes<size+(apollo?current.contents.bytes:0)+2*1024*1024)throw new IOException("backup_no_space");
                string originalHash=null,keyHash=null;
                if(createApollo)StageApolloCreation(root,current,work,size,user,account,guard,openPsid);
                else if(shared)ExtractShare(root,current,work,guard,out originalHash,out keyHash);
                else {
                using(var input=File.OpenRead(sourceImage))using(var output=new FileStream(image,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                    byte[] buffer=new byte[1024*1024];long done=0;int n;while((n=input.Read(buffer,0,buffer.Length))>0){guard();done+=n;if(done>size)throw new IOException("backup_source_changed");output.Write(buffer,0,n);progress?.Invoke("Preparando importação… {0}%",done,size);}if(done!=size)throw new IOException("backup_source_changed");output.Flush(true);
                }
                originalHash=Hash(sourceImage,size,guard,null);if(Hash(image,size,guard,null)!=originalHash)throw new IOException("backup_verification_failed");
                if(sourceManifest!=null&&originalHash!=(string)((JArray)sourceManifest["files"]).Single(e=>(string)e["file"]=="save.img")["sha256"])throw new IOException("backup_verification_failed");
                if(ps4){
                    guard();keyHash=Hash(sourceKey,96,guard,null);byte[] key=ConsoleCatalog.ReadBounded(sourceKey,96);
                    string keyFile=Path.Combine(work,"key.bin");using(var f=new FileStream(keyFile,FileMode.CreateNew,FileAccess.Write,FileShare.None)){f.Write(key,0,key.Length);f.Flush(true);}
                    if(Hash(keyFile,96,guard,null)!=keyHash)throw new IOException("backup_source_changed");
                    if(sourceManifest!=null&&keyHash!=(string)((JArray)sourceManifest["files"]).Single(e=>(string)e["file"]=="key.bin")["sha256"])throw new IOException("backup_verification_failed");
                }
                }
                if(apollo)ExtractApollo(root,current,work,size,guard);
                progress?.Invoke("Adaptando save à sua conta…",0,1);byte[] sfo;
                try{sfo=(resign??ResignExternalCopy)(image,Resolve(root,"/data/SaveToolManager/import-mount"),game,current.contents.saveTitleId,current.contents.directoryName,user,account,guard);}
                catch(IOException e){unsafeMount=e.Message.StartsWith("import_unmount_");throw;}
                guard();var metadata=new ExternalSaveMetadata(sfo);metadata.Validate(game,current.contents.saveTitleId,current.contents.directoryName);
                if(!metadata.ForUser(user,account).SequenceEqual(sfo))throw new IOException("import_metadata_invalid");
                if(!createApollo&&!shared&&Hash(sourceImage,size,guard,null)!=originalHash)throw new IOException("backup_source_changed");
                if(ps4&&!createApollo&&!shared&&(Hash(sourceKey,96,guard,null)!=keyHash||Hash(Path.Combine(work,"key.bin"),96,guard,null)!=keyHash))throw new IOException("backup_source_changed");
                if(shared&&ps4&&Hash(Path.Combine(work,"key.bin"),96,guard,null)!=keyHash)throw new IOException("backup_source_changed");
                if((apollo||shared)&&Hash(current.externalPath,new FileInfo(current.externalPath).Length,guard,null)!=archiveHash)throw new IOException("backup_source_changed");
                long newSize;if(!(ps4?ConsoleSaves.IsPs4Image(image,out newSize):ConsoleSaves.IsPs5Image(image,out newSize))||newSize!=size)throw new IOException("backup_invalid_image");
                if(createApollo){
                    if(!sfo.SequenceEqual(File.ReadAllBytes(Path.Combine(work,"apollo-meta/param.sfo"))))throw new IOException("import_metadata_invalid");
                    string generatedKey=Path.Combine(work,"key.bin");NoLinks(root,generatedKey);
                    if(!ConsoleSaves.IsPs4Key(generatedKey))throw new IOException("backup_invalid_image");
                    keyHash=Hash(generatedKey,96,guard,null);
                    if(metadata.Ps4ImageBytes!=size)throw new IOException("import_metadata_invalid");
                    string icon=Path.Combine(work,"apollo-meta/icon0.png");if(File.Exists(icon))CopyRestoreFile(root,icon,Path.Combine(work,"icon0.png"),new FileInfo(icon).Length,Hash(icon,new FileInfo(icon).Length,guard,null),guard);
                }
                bool canRecover=true;try{RecoveryMetadata(sfo,current.contents,game,"");}catch(IOException){canRecover=false;}
                if(createApollo&&!canRecover)throw new IOException("recovery_metadata_missing");
                string sfoPath=Path.Combine(work,"param.sfo");using(var f=new FileStream(sfoPath,FileMode.CreateNew,FileAccess.Write,FileShare.None)){f.Write(sfo,0,sfo.Length);f.Flush(true);}
                var files=new JArray();foreach(string name in (ps4?new[]{"save.img","key.bin","param.sfo"}:new[]{"save.img","param.sfo"}).Concat(File.Exists(Path.Combine(work,"icon0.png"))?new[]{"icon0.png"}:new string[0])){string file=Path.Combine(work,name);long bytes=new FileInfo(file).Length;files.Add(new JObject{["file"]=name,["bytes"]=bytes,["sha256"]=Hash(file,bytes,guard,null)});}
                var m=new JObject{["format"]="SaveToolManager.EncryptedSave",["version"]=ps4?2:1,["platform"]=ps4?"PS4":"PS5",["createdUtc"]=DateTime.UtcNow.ToString("O"),["userId"]=user,["gameTitleId"]=game,["saveTitleId"]=current.contents.saveTitleId,["directoryName"]=current.contents.directoryName,["originalFileName"]=Path.GetFileName(current.externalPath),["name"]=metadata.Text("SUBTITLE"),["kind"]=ps4?"Save do PS4":"Save do PS5",["updated"]=current.created,["detail"]=metadata.Text("DETAIL"),["metadataKnown"]=true,["files"]=files,["imported"]=true,["importStatusVersion"]=1,["originalSha256"]=originalHash};
                m["originalFileName"]=Path.GetFileName(current.contents.imagePath);m["sourceUserId"]=current.sourceUser;
                if(ps4){m["originalKeyFileName"]=current.contents.directoryName+".bin";m[createApollo?"generatedKeySha256":"originalKeySha256"]=keyHash;}
                if(shared){m["importFormat"]="SaveToolManager.Share";m["originalArchiveSha256"]=archiveHash;m["archiveSlot"]=current.shareSlot;}
                if(apollo){m["importFormat"]="Apollo.ZIP";m["originalArchiveSha256"]=archiveHash;m["createdContainer"]=createApollo;}
                m["canRecoverDeleted"]=canRecover;if(string.IsNullOrWhiteSpace((string)m["name"]))m["name"]=current.contents.directoryName;
                using(var f=new FileStream(Path.Combine(work,"backup.json"),FileMode.CreateNew,FileAccess.Write,FileShare.None)){byte[] b=Encoding.UTF8.GetBytes(m.ToString());f.Write(b,0,b.Length);f.Flush(true);}
                string parent=Resolve(root,"/data/SaveToolManager/backups/"+user.ToString("x8")+"/"+game);NoLinks(root,parent);Directory.CreateDirectory(parent);string final=Path.Combine(parent,"import-"+id);
                guard();if(apollo)CleanupApollo(root,work);guard();Directory.Move(work,final);work=null;
                return List(root,user,game,new[]{console},CancellationToken.None).Single(b=>b.directory==final);
            }finally{
                if(work!=null&&!unsafeMount)try{NoLinks(root,work);CleanupApollo(root,work);foreach(string name in new[]{"save.img","key.bin","param.sfo","icon0.png","backup.json"}){string f=Path.Combine(work,name);NoLinks(root,f);if(File.Exists(f))File.Delete(f);}Directory.Delete(work,false);}catch(IOException){}catch(UnauthorizedAccessException){}
                Interlocked.Exchange(ref writing,0);
            }
        }
    }
}
