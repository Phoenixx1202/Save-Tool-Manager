using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading;
using Newtonsoft.Json.Linq;

namespace SaveToolManager.Platform
{
    public sealed class BackupDevice
    {
        public int index; // 0 = console; 1..8 = usb0..usb7
        public long identity,freeBytes=-1;
        public string path;
        public string Name=>index==0?"Console":"USB "+index;
    }
    public sealed class BackupResult { public string directory,manifest; public long bytes; }
    public static partial class ConsoleBackup
    {
        static int writing;
#if UNITY_PS5 && !UNITY_EDITOR
        [DllImport("SaveToolPlatform",CallingConvention=CallingConvention.Cdecl)]static extern long SaveToolBackupVolume(int slot);
        [DllImport("SaveToolPlatform",CallingConvention=CallingConvention.Cdecl)]static extern long SaveToolBackupFreeBytes(int slot,long identity);
#endif
        public static BackupDevice Probe(int index)=>ProbeVolume(index,false);
        public static BackupDevice ProbeSpace(int index)=>ProbeVolume(index,true);
        static BackupDevice ProbeVolume(int index,bool space)
        {
            if(index<0||index>8)return null;
#if UNITY_PS5 && !UNITY_EDITOR
            if(!LegacyJailbreakClient.HasSystemAccess()||(index==0&&!ConsolePlatform.StorageReady))return null;
            long id=SaveToolBackupVolume(index-1);if(id==0)return null;
            return new BackupDevice{index=index,identity=id,path=DevicePath(index),freeBytes=space?SaveToolBackupFreeBytes(index-1,id):-1};
#else
            return null; // Editor never uses real console paths.
#endif
        }
        public static string DevicePath(int index)=>index==0?"/data/SaveToolManager":"/mnt/usb"+(index-1);
        public static BackupDevice[] Devices()=>Enumerable.Range(0,9).Select(Probe).Where(d=>d!=null).ToArray();
        public static PreviewBackup[] List(string root,int user,string gameId,BackupDevice[] devices,CancellationToken cancel)
        {
            if(user<=0||user==255||!SaveToolInstalledReader.IsSaveTitle(gameId))return new PreviewBackup[0];
            bool ps4=SaveToolInstalledReader.IsPs4Title(gameId);
            var results=new List<PreviewBackup>();
            foreach(var device in devices){
                cancel.ThrowIfCancellationRequested();
                if(device.index<0||device.index>8||device.identity==0||device.path!=DevicePath(device.index))continue;
                string parent=Path.Combine(Resolve(root,device.path),device.index==0?"backups":"SaveToolManager/backups",user.ToString("x8"),gameId);
                try{
                    NoLinks(root,parent);if(!Directory.Exists(parent))continue;int count=0;
                    foreach(string directory in Directory.EnumerateDirectories(parent)){
                        cancel.ThrowIfCancellationRequested();if(++count>2000)break;
                        if(Path.GetFileName(directory).StartsWith("."))continue;
                        try{
                            NoLinks(root,directory);string file=Path.Combine(directory,"backup.json");NoLinks(root,file);
                            var manifestBytes=ConsoleCatalog.ReadBounded(file,1024*1024);
                            var m=JObject.Parse(System.Text.Encoding.UTF8.GetString(manifestBytes));
                            if((string)m["format"]!="SaveToolManager.EncryptedSave"||(int?)m["version"]!=(ps4?2:1)||(string)m["platform"]!=(ps4?"PS4":"PS5")||(int?)m["userId"]!=user||(string)m["gameTitleId"]!=gameId||!Component((string)m["directoryName"])||!(ps4?SaveToolInstalledReader.IsPs4Title((string)m["saveTitleId"]):SaveToolInstalledReader.IsPs5Title((string)m["saveTitleId"])))continue;
                            var files=(JArray)m["files"];if(files==null||files.Count<1||files.Count>(ps4?4:3))continue;
                            var names=new HashSet<string>();long imageBytes=0;bool valid=true;
                            foreach(var entry in files){
                                string name=(string)entry["file"],hash=(string)entry["sha256"];long length=(long?)entry["bytes"]??-1;
                                if((name!="save.img"&&name!="icon0.png"&&name!="param.sfo"&&!(ps4&&name=="key.bin"))||!names.Add(name)||length<0||hash==null||hash.Length!=64||!hash.All(Uri.IsHexDigit)){valid=false;break;}
                                string path=Path.Combine(directory,name);NoLinks(root,path);if(new FileInfo(path).Length!=length){valid=false;break;}if(name=="save.img")imageBytes=length;
                            }
                            if(!valid||!names.Contains("save.img"))continue;
                            if(ps4&&(!names.Contains("key.bin")||!ConsoleSaves.IsPs4Key(Path.Combine(directory,"key.bin"))||!ConsoleSaves.IsPs4Image(Path.Combine(directory,"save.img"),out imageBytes)))continue;
                            string created=(string)m["createdUtc"];
                            if(!DateTimeOffset.TryParse(created,CultureInfo.InvariantCulture,DateTimeStyles.RoundtripKind,out var time))continue;
                            string manifestHash;using(var sha=SHA256.Create())manifestHash=Hex(sha.ComputeHash(manifestBytes));
                            string original=(string)m["originalFileName"],dirName=(string)m["directoryName"];
                            if(original!=dirName&&original!="sdimg_"+dirName)continue;
                            if(ps4&&(string)m["originalKeyFileName"]!=dirName+".bin")continue;
                            results.Add(new PreviewBackup{importStatusKnown=((int?)m["importStatusVersion"]??0)>=1,imported=(bool?)m["imported"]??false,importApplied=((bool?)m["imported"]??false)&&ImportWasApplied(root,user,manifestHash),name=(string)m["name"]??(string)m["directoryName"],source=device.Name,created=time.UtcDateTime.ToString("O"),directory=directory,manifestHash=manifestHash,deviceIndex=device.index,deviceIdentity=device.identity,recoveryMetadataAvailable=names.Contains("param.sfo")&&((bool?)m["canRecoverDeleted"]??true),
                                contents=new PreviewSlot{directoryName=dirName,imagePath=Resolve(root,"/user/home/"+user.ToString("x8")+(ps4?"/savedata/":"/savedata_prospero/")+(string)m["saveTitleId"]+"/"+original),name=(string)m["name"],kind=(string)m["kind"],updated=(string)m["updated"],detail=(string)m["detail"],metadataKnown=(bool?)m["metadataKnown"]??false,saveTitleId=(string)m["saveTitleId"],owner=user,bytes=imageBytes}});
                        }catch(Exception e) when(e is IOException||e is InvalidDataException||e is UnauthorizedAccessException||e is Newtonsoft.Json.JsonException||e is ArgumentException||e is FormatException||e is InvalidCastException||e is OverflowException||e is InvalidOperationException){}
                    }
                }catch(IOException){}catch(UnauthorizedAccessException){}
            }
            return results.OrderByDescending(b=>b.created,StringComparer.Ordinal).ToArray();
        }
        static bool Component(string name)=>!string.IsNullOrWhiteSpace(name)&&name.Length<=255&&name!="."&&name!=".."&&!name.Any(c=>char.IsControl(c)||c=='/'||c=='\\'||c==':');
        static string Resolve(string root,string path)=>ConsoleCatalog.At(root,path);
        internal static void NoLinks(string root,string path)
        {
            string full=Path.GetFullPath(path),basePath=Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar;
            var comparison=Path.DirectorySeparatorChar=='\\'?StringComparison.OrdinalIgnoreCase:StringComparison.Ordinal;
            if(!full.StartsWith(basePath,comparison))throw new IOException("backup_path_invalid");
            string current=full;
            while(current.Length>=basePath.Length){
                try{if((File.GetAttributes(current)&FileAttributes.ReparsePoint)!=0)throw new IOException("backup_path_link");}
                catch(FileNotFoundException){}catch(DirectoryNotFoundException){}
                current=Path.GetDirectoryName(current);if(current==null)break;
            }
        }
        internal static string Stamp(string path){var f=new FileInfo(path);return f.Length+":"+f.LastWriteTimeUtc.Ticks;}
        static string Hex(byte[] bytes)=>BitConverter.ToString(bytes).Replace("-","").ToLowerInvariant();
        internal static string Hash(string path,long expected,Action guard,Action<long> progress)
        {
            using(var sha=SHA256.Create())using(var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,1024*1024)){
                var buffer=new byte[1024*1024];int n;long done=0;
                while((n=file.Read(buffer,0,buffer.Length))>0){guard();done+=n;if(done>expected)throw new IOException("backup_source_changed");sha.TransformBlock(buffer,0,n,buffer,0);progress?.Invoke(done);}
                if(done!=expected)throw new IOException("backup_source_changed");
                sha.TransformFinalBlock(buffer,0,0);return Hex(sha.Hash);
            }
        }
        // Injectable root/probe for filesystem fault tests; production always passes root '/'.
        // The destination is derived from its fixed index, never accepted from a manifest/UI path.
        public static BackupResult Create(string root,string gameId,PreviewSlot slot,BackupDevice device,Func<int,BackupDevice> probe,CancellationToken cancel,Action<long,long> progress=null,Func<string,byte[]> metadataReader=null)
        {
            if(Interlocked.CompareExchange(ref writing,1,0)!=0)throw new IOException("backup_busy");
            try{return CreateCore(root,gameId,slot,device,probe,cancel,progress,null,metadataReader);}
            catch(Exception e){MetadataLog(root,"backup-failed",slot,e.Message);throw;}
            finally{Interlocked.Exchange(ref writing,0);}
        }
        static BackupResult CreateCore(string root,string gameId,PreviewSlot slot,BackupDevice device,Func<int,BackupDevice> probe,CancellationToken cancel,Action<long,long> progress,string stagingParent=null,Func<string,byte[]> metadataReader=null)
        {
            bool ps4=SaveToolInstalledReader.IsPs4Title(gameId);
            string partial=null;var createdFiles=new List<string>();
            Action guard=()=>{
                cancel.ThrowIfCancellationRequested();
                var live=probe(device.index);
                if(live==null||live.identity==0||live.identity!=device.identity||live.path!=DevicePath(device.index))throw new IOException("backup_device_changed");
            };
            try{
                if(slot==null||device==null||device.index<0||device.index>8||device.identity==0||device.path!=DevicePath(device.index)||slot.owner<=0||slot.owner==255||!SaveToolInstalledReader.IsSaveTitle(gameId)||!(ps4?SaveToolInstalledReader.IsPs4Title(slot.saveTitleId):SaveToolInstalledReader.IsPs5Title(slot.saveTitleId))||!Component(slot.directoryName))throw new IOException("backup_invalid_selection");
                guard();
                if(ps4){string pending=Ps4JournalRoot(root,slot.owner);NoLinks(root,pending);if(Directory.Exists(pending)&&Directory.EnumerateFiles(pending,"*.json").Any())throw new IOException("restore_ps4_pending");}
                string sourceDir=Resolve(root,"/user/home/"+slot.owner.ToString("x8")+(ps4?"/savedata/":"/savedata_prospero/")+slot.saveTitleId);
                string source=Path.GetFullPath(slot.imagePath??"");
                if(source!=Path.GetFullPath(Path.Combine(sourceDir,"sdimg_"+slot.directoryName))&&source!=Path.GetFullPath(Path.Combine(sourceDir,slot.directoryName)))throw new IOException("backup_invalid_source");
                NoLinks(root,source);
                long imageBytes;if(!(ps4?ConsoleSaves.IsPs4Image(source,out imageBytes):ConsoleSaves.IsPs5Image(source,out imageBytes)))throw new IOException("backup_invalid_image");
                string basePath=Resolve(root,DevicePath(device.index));NoLinks(root,basePath);
                if(!Directory.Exists(basePath))throw new IOException("backup_device_changed");
                string parent=stagingParent??Path.Combine(basePath,device.index==0?"backups":"SaveToolManager/backups",slot.owner.ToString("x8"),gameId);
                string stamp=DateTime.UtcNow.ToString("yyyyMMddTHHmmssfffZ",CultureInfo.InvariantCulture)+"-"+Guid.NewGuid().ToString("N");
                string final=Path.Combine(parent,stamp);partial=Path.Combine(parent,"."+stamp+".partial");
                var sources=new List<Tuple<string,string>>{Tuple.Create(source,"save.img")};
                if(ps4){string key=Path.Combine(sourceDir,slot.directoryName+".bin");NoLinks(root,key);if(!ConsoleSaves.IsPs4Key(key))throw new IOException("backup_ps4_key_invalid");sources.Add(Tuple.Create(key,"key.bin"));}
                string metaRoot=Resolve(root,"/user/home/"+slot.owner.ToString("x8")+(ps4?"/savedata_meta/user/":"/savedata_prospero_meta/user/")+slot.saveTitleId);
                foreach(var pair in new[]{Tuple.Create(slot.directoryName+"_icon0.png","icon0.png"),Tuple.Create("sce_bu_"+slot.directoryName+".sfo","param.sfo")}){
                    string path=Path.Combine(metaRoot,pair.Item1);NoLinks(root,path);
                    if(File.Exists(path)){if(new FileInfo(path).Length>16*1024*1024)throw new IOException("backup_metadata_limit");sources.Add(Tuple.Create(path,pair.Item2));}
                }
                long total=sources.Sum(s=>new FileInfo(s.Item1).Length),workTotal=checked(total*4),done=0;
                var liveDevice=probe(device.index);
                if(liveDevice==null)throw new IOException("backup_device_changed");
                if(liveDevice.freeBytes>=0&&liveDevice.freeBytes<total+2*1024*1024)throw new IOException("backup_no_space");
                var stamps=sources.ToDictionary(s=>s.Item1,s=>Stamp(s.Item1));
                guard();NoLinks(root,parent);Directory.CreateDirectory(parent);guard();NoLinks(root,parent);
                Directory.CreateDirectory(partial);var files=new JArray();
                foreach(var pair in sources){
                    guard();NoLinks(root,pair.Item1);NoLinks(root,partial);
                    string target=Path.Combine(partial,pair.Item2);string digest;long copied=0;
                    using(var sha=SHA256.Create())using(var input=new FileStream(pair.Item1,FileMode.Open,FileAccess.Read,FileShare.Read,1024*1024))
                    using(var output=new FileStream(target,FileMode.CreateNew,FileAccess.Write,FileShare.None,1024*1024)){
                        createdFiles.Add(target);var buffer=new byte[1024*1024];int n;
                        long expected=input.Length;
                        while((n=input.Read(buffer,0,buffer.Length))>0){guard();if(copied+n>expected)throw new IOException("backup_source_changed");output.Write(buffer,0,n);sha.TransformBlock(buffer,0,n,buffer,0);copied+=n;progress?.Invoke(done+copied,workTotal);}
                        sha.TransformFinalBlock(buffer,0,0);digest=Hex(sha.Hash);output.Flush(true);
                    }
                    done+=copied;guard();
                    if(Hash(target,copied,guard,n=>progress?.Invoke(done+n,workTotal))!=digest)throw new IOException("backup_verification_failed");
                    done+=copied;
                    if(Hash(pair.Item1,copied,guard,n=>progress?.Invoke(done+n,workTotal))!=digest||Stamp(pair.Item1)!=stamps[pair.Item1])throw new IOException("backup_source_changed");
                    done+=copied;files.Add(new JObject{["file"]=pair.Item2,["bytes"]=copied,["sha256"]=digest});
                }
                if(!ps4){
                    byte[] sfo;string metadataPath=Path.Combine(partial,"param.sfo");
                    if(File.Exists(metadataPath)){
                        sfo=ConsoleCatalog.ReadBounded(metadataPath,32768);ValidateRecoverySfo(sfo,slot,gameId);
                    }else{
                        sfo=ReadPs5RecoveryMetadata(root,gameId,slot,Path.Combine(partial,"save.img"),probe,guard,metadataReader);
                        createdFiles.Add(metadataPath);
                        using(var output=new FileStream(metadataPath,FileMode.CreateNew,FileAccess.Write,FileShare.None)){output.Write(sfo,0,sfo.Length);output.Flush(true);}
                        string digest;using(var sha=SHA256.Create())digest=Hex(sha.ComputeHash(sfo));
                        if(Hash(metadataPath,sfo.Length,guard,null)!=digest)throw new IOException("backup_verification_failed");
                        files.Add(new JObject{["file"]="param.sfo",["bytes"]=sfo.Length,["sha256"]=digest});total+=sfo.Length;
                    }
                }
                guard();foreach(var sourceFile in sources){
                    var entry=files.First(e=>(string)e["file"]==sourceFile.Item2);long size=(long)entry["bytes"];
                    if(Stamp(sourceFile.Item1)!=stamps[sourceFile.Item1]||Hash(sourceFile.Item1,size,guard,n=>progress?.Invoke(done+n,workTotal))!=(string)entry["sha256"])throw new IOException("backup_source_changed");
                    done+=size;
                }
                var manifest=new JObject{["format"]="SaveToolManager.EncryptedSave",["version"]=ps4?2:1,["platform"]=ps4?"PS4":"PS5",["createdUtc"]=DateTime.UtcNow.ToString("O"),["source"]=device.Name,
                    ["userId"]=slot.owner,["gameTitleId"]=gameId,["saveTitleId"]=slot.saveTitleId,["directoryName"]=slot.directoryName,["originalFileName"]=Path.GetFileName(source),
                    ["name"]=slot.name,["kind"]=slot.kind,["updated"]=slot.updated,["sourceModifiedUtc"]=File.GetLastWriteTimeUtc(source).ToString("O"),["detail"]=slot.detail,["metadataKnown"]=slot.metadataKnown,["files"]=files};
                if(!ps4){manifest["canRecoverDeleted"]=true;manifest["recoveryMetadataVersion"]=1;}
                if(ps4){manifest["originalKeyFileName"]=slot.directoryName+".bin";manifest["canRecoverDeleted"]=sources.Any(s=>s.Item2=="param.sfo");}
                string text=manifest.ToString(),manifestPath=Path.Combine(partial,"backup.json");
                using(var output=new FileStream(manifestPath,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                    createdFiles.Add(manifestPath);byte[] data=System.Text.Encoding.UTF8.GetBytes(text);output.Write(data,0,data.Length);output.Flush(true);
                }
                if(File.ReadAllText(manifestPath)!=text)throw new IOException("backup_verification_failed");
                guard();NoLinks(root,partial);Directory.Move(partial,final);partial=null;
                MetadataLog(root,"backup-verified",slot,device.Name+" "+final);
                return new BackupResult{directory=final,manifest=text,bytes=total};
            }finally{
                // Never traverse/delete a changed USB or an unrelated directory. Unplugged partials stay hidden.
                if(partial!=null)try{
                    var live=device==null?null:probe(device.index);
                    if(live!=null&&live.identity==device.identity){NoLinks(root,partial);foreach(string file in createdFiles){NoLinks(root,file);if(File.Exists(file))File.Delete(file);}if(Directory.Exists(partial))Directory.Delete(partial,false);}
                }catch(IOException){}catch(UnauthorizedAccessException){}
            }
        }
    }
}
