using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace SaveToolManager.Platform
{
    public static partial class ConsoleBackup
    {
        const long ShareLimit=64L*1024*1024*1024;
        const int ShareSlots=128;
        sealed class SharePackage { public JObject manifest; public JArray slots; public string hash; }
        static SharePackage InspectShare(ZipArchive zip,Action guard)
        {
            if(zip.Entries.Count<2||zip.Entries.Count>ShareSlots*4+1)throw new IOException("share_invalid");
            var entries=new Dictionary<string,ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);long total=0;
            foreach(var entry in zip.Entries){
                guard();int mode=(entry.ExternalAttributes>>16)&0xf000;
                if(entries.ContainsKey(entry.FullName)||entry.FullName.Length>100||entry.FullName.Split('/').Any(p=>!Component(p))||
                    (mode!=0&&mode!=0x8000)||(entry.ExternalAttributes&0x400)!=0||entry.Length<0||entry.Length>ShareLimit)
                    throw new IOException("share_invalid");
                entries.Add(entry.FullName,entry);total=checked(total+entry.Length);if(total>ShareLimit)throw new IOException("share_invalid");
            }
            var header=zip.GetEntry("share.json");if(header==null||header.Length<1||header.Length>1024*1024)throw new IOException("share_invalid");
            byte[] raw;using(var input=header.Open())using(var output=new MemoryStream()){
                CopyShareStream(input,output,header.Length,guard,null);raw=output.ToArray();
            }
            string json=new UTF8Encoding(false,true).GetString(raw);
            using(var reader=new JsonTextReader(new StringReader(json))){
                reader.MaxDepth=16;var objects=new Stack<HashSet<string>>();
                while(reader.Read()){
                    if(reader.TokenType==JsonToken.StartObject)objects.Push(new HashSet<string>(StringComparer.Ordinal));
                    else if(reader.TokenType==JsonToken.EndObject)objects.Pop();
                    else if(reader.TokenType==JsonToken.PropertyName&&!objects.Peek().Add((string)reader.Value))throw new IOException("share_invalid");
                }
            }
            var m=JObject.Parse(json);string game=(string)m["gameTitleId"],platform=(string)m["platform"];
            bool ps4=SaveToolInstalledReader.IsPs4Title(game);
            var slots=m["slots"] as JArray;
            if((string)m["format"]!="SaveToolManager.Share"||(int?)m["version"]!=1||!SaveToolInstalledReader.IsSaveTitle(game)||platform!=(ps4?"PS4":"PS5")||
                slots==null||slots.Count<1||slots.Count>ShareSlots||!DateTimeOffset.TryParse((string)m["createdUtc"],CultureInfo.InvariantCulture,DateTimeStyles.RoundtripKind,out var time))throw new IOException("share_invalid");
            var used=new HashSet<string>(StringComparer.Ordinal){"share.json"};var keys=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for(int i=0;i<slots.Count;i++){
                var slot=slots[i] as JObject;if(slot==null)throw new IOException("share_invalid");string id=(string)slot["id"],title=(string)slot["saveTitleId"],dir=(string)slot["directoryName"];
                if(id!=(i+1).ToString("D4")||!(ps4?SaveToolInstalledReader.IsPs4Title(title):SaveToolInstalledReader.IsPs5Title(title))||!Component(dir)||dir.Length>100||dir.StartsWith("sce_bu_",StringComparison.Ordinal)||
                    !keys.Add(title+"/"+dir)||((string)slot["name"]??"").Length>256)throw new IOException("share_invalid");
                var files=slot["files"] as JArray;if(files==null||files.Count<1||files.Count>(ps4?4:3))throw new IOException("share_invalid");
                var names=new HashSet<string>(StringComparer.Ordinal);
                foreach(var file in files){
                    if(!(file is JObject))throw new IOException("share_invalid");
                    string name=(string)file["file"],hash=(string)file["sha256"];long size=(long?)file["bytes"]??-1;
                    string path="slots/"+id+"/"+name;
                    if((name!="save.img"&&name!="param.sfo"&&name!="icon0.png"&&!(ps4&&name=="key.bin"))||!names.Add(name)||
                        size<0||(name=="save.img"?size<65536:size>16*1024*1024)||(name=="key.bin"&&size!=96)||hash==null||hash.Length!=64||!hash.All(Uri.IsHexDigit)||
                        zip.GetEntry(path)==null||zip.GetEntry(path).Length!=size||!used.Add(path))throw new IOException("share_invalid");
                }
                if(!names.Contains("save.img")||(ps4&&!names.Contains("key.bin")))throw new IOException("share_invalid");
            }
            if(entries.Count!=used.Count||zip.Entries.Any(e=>!used.Contains(e.FullName)))throw new IOException("share_invalid");
            using(var sha=SHA256.Create())return new SharePackage{manifest=m,slots=slots,hash=Hex(sha.ComputeHash(raw))};
        }
        internal static string CopyShareStream(Stream input,Stream output,long expected,Action guard,Action<long> progress)
        {
            using(var sha=SHA256.Create()){
                byte[] buffer=new byte[1024*1024];long done=0;int n;
                while((n=input.Read(buffer,0,buffer.Length))>0){guard();done+=n;if(done>expected)throw new IOException("share_invalid");output?.Write(buffer,0,n);sha.TransformBlock(buffer,0,n,buffer,0);progress?.Invoke(done);}
                if(done!=expected)throw new IOException("share_invalid");sha.TransformFinalBlock(buffer,0,0);return Hex(sha.Hash);
            }
        }
        static PreviewBackup[] ShareEntries(string root,int user,string title,string path,BackupDevice device,CancellationToken cancel)
        {
            NoLinks(root,path);long length=new FileInfo(path).Length;if(length<1||length>ShareLimit+16*1024*1024)return new PreviewBackup[0];
            using(var input=File.OpenRead(path))using(var zip=new ZipArchive(input,ZipArchiveMode.Read)){
                var package=InspectShare(zip,()=>cancel.ThrowIfCancellationRequested());string game=(string)package.manifest["gameTitleId"];
                if(title!=null&&title!=game)return new PreviewBackup[0];
                return package.slots.Select(slot=>{
                    string saveTitle=(string)slot["saveTitleId"],dir=(string)slot["directoryName"];
                    return new PreviewBackup{shareZip=true,shareSlot=(string)slot["id"],shareManifestHash=package.hash,externalPath=path,externalStamp=Stamp(path),directory=Path.GetDirectoryName(path),
                        gameTitleId=game,sourceProfile="ZIP",name=(string)slot["name"]??dir,source=device.Name,created=(string)package.manifest["createdUtc"],deviceIndex=device.index,deviceIdentity=device.identity,
                        contents=new PreviewSlot{owner=user,saveTitleId=saveTitle,directoryName=dir,name=(string)slot["name"]??dir,kind=SaveToolInstalledReader.IsPs4Title(game)?"Save do PS4":"Save do PS5",
                            bytes=(long)((JArray)slot["files"]).Single(f=>(string)f["file"]=="save.img")["bytes"],backupOnly=true,externalOnly=true,
                            imagePath=ExternalTarget(root,user,saveTitle,dir,"sdimg_"+dir)}};
                }).ToArray();
            }
        }
        static void ExtractShare(string root,PreviewBackup current,string work,Action guard,out string imageHash,out string keyHash)
        {
            imageHash=keyHash=null;
            using(var input=File.OpenRead(current.externalPath))using(var zip=new ZipArchive(input,ZipArchiveMode.Read)){
                var package=InspectShare(zip,guard);
                if(package.hash!=current.shareManifestHash||(string)package.manifest["gameTitleId"]!=current.gameTitleId)throw new IOException("backup_source_changed");
                var slot=package.slots.Single(s=>(string)s["id"]==current.shareSlot);
                foreach(var file in (JArray)slot["files"]){
                    string name=(string)file["file"],expected=(string)file["sha256"],hash;long size=(long)file["bytes"];
                    // The source SFO is verified but never installed: the worker returns destination metadata.
                    using(var stream=zip.GetEntry("slots/"+current.shareSlot+"/"+name).Open()){
                        if(name=="param.sfo")hash=CopyShareStream(stream,null,size,guard,null);
                        else {string output=Path.Combine(work,name);NoLinks(root,output);using(var dest=new FileStream(output,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                            hash=CopyShareStream(stream,dest,size,guard,null);dest.Flush(true);
                        }if(Hash(output,size,guard,null)!=hash)throw new IOException("backup_verification_failed");}
                    }
                    if(!string.Equals(hash,expected,StringComparison.OrdinalIgnoreCase))throw new IOException("backup_verification_failed");
                    if(name=="save.img")imageHash=hash;else if(name=="key.bin")keyHash=hash;
                }
                bool ps4=SaveToolInstalledReader.IsPs4Title(current.gameTitleId);long bytes;
                if(!(ps4?ConsoleSaves.IsPs4Image(Path.Combine(work,"save.img"),out bytes):ConsoleSaves.IsPs5Image(Path.Combine(work,"save.img"),out bytes))||bytes!=current.contents.bytes||
                    (ps4&&!ConsoleSaves.IsPs4Key(Path.Combine(work,"key.bin"))))throw new IOException("backup_invalid_image");
            }
        }
        // A single atomic ZIP, containing verified snapshots; no local save is modified.
        public static string ExportShare(string root,string game,PreviewSlot[] slots,BackupDevice device,Func<int,BackupDevice> probe,CancellationToken cancel,Action guardUser,Action<long,long> progress=null,Func<int,BackupDevice> spaceProbe=null)
        {
            if(Interlocked.CompareExchange(ref writing,1,0)!=0)throw new IOException("backup_busy");
            string work=null,partial=null;BackupDevice stagingDevice=null;
            // One fixed scale across all slots and phases; 100% means a verified, published ZIP.
            const long scale=1000000;long reported=0;
            Action<long> report=n=>{reported=Math.Max(reported,Math.Min(scale,n));progress?.Invoke(reported,scale);};
            Action guard=()=>{cancel.ThrowIfCancellationRequested();guardUser();var live=device==null?null:probe(device.index);if(live==null||device.index<0||device.index>8||device.identity==0||live.identity!=device.identity||device.path!=DevicePath(device.index)||live.path!=DevicePath(device.index))throw new IOException("backup_device_changed");};
            try{
                if(slots==null||slots.Length<1||slots.Length>ShareSlots||slots.Any(s=>s==null||s.backupOnly)||slots.Select(s=>s.owner).Distinct().Count()!=1||slots.Select(ConsoleSaveBatch.SlotKey).Distinct().Count()!=slots.Length)throw new IOException("backup_invalid_selection");
                guard();string basePath=Resolve(root,device.path);NoLinks(root,basePath);
                string parent=Path.Combine(basePath,device.index==0?"exports":"SaveToolManager/exports");NoLinks(root,parent);Directory.CreateDirectory(parent);
                string id=Guid.NewGuid().ToString("N");report(0);guard();
                long estimate=slots.Sum(s=>{NoLinks(root,s.imagePath);return new FileInfo(s.imagePath).Length;});
                if(estimate>ShareLimit-64*1024*1024)throw new IOException("share_invalid");
                // Prefer console staging: USB receives the final archive once, followed by its full readback.
                // Keep the destination fallback when internal space is unknown or insufficient.
                long budget=checked(estimate+(long)slots.Length*32*1024*1024+64*1024*1024);
                var internalVolume=(spaceProbe??probe)(0);
                bool internalStaging=device.index!=0&&internalVolume!=null&&internalVolume.identity!=0&&
                    internalVolume.path==DevicePath(0)&&internalVolume.freeBytes>=budget+slots.Max(s=>new FileInfo(s.imagePath).Length);
                stagingDevice=internalStaging?internalVolume:device;
                var live=(spaceProbe??probe)(device.index);guard();
                if(live==null||live.identity!=device.identity)throw new IOException("backup_device_changed");
                long free=live.freeBytes>=0?live.freeBytes:device.freeBytes;
                if(free>=0&&free<(internalStaging?budget:budget*2))throw new IOException("backup_no_space");
                string stagingParent=internalStaging?Resolve(root,"/data/SaveToolManager/export-work"):parent;
                work=Path.Combine(stagingParent,".share-"+id);NoLinks(root,work);Directory.CreateDirectory(work);
                Action stageGuard=()=>{guard();var current=probe(stagingDevice.index);
                    if(current==null||current.identity!=stagingDevice.identity||current.path!=stagingDevice.path)throw new IOException("backup_device_changed");};
                var copies=new List<BackupResult>();var snapshots=new Dictionary<string,string>();long prepared=0;
                foreach(var slot in slots){
                    long weight=new FileInfo(slot.imagePath).Length;stageGuard();
                    var copy=CreateCore(root,game,slot,stagingDevice,i=>{stageGuard();return probe(i);},cancel,
                        (n,t)=>report(650000*(prepared+(long)(weight*((double)Math.Min(n,Math.Max(0,t-1))/Math.Max(1,t))))/Math.Max(1,estimate)),work);copies.Add(copy);
                    prepared+=weight;report(650000*prepared/Math.Max(1,estimate));
                    snapshots[slot.imagePath]=Stamp(slot.imagePath);
                    if(SaveToolInstalledReader.IsPs4Title(game)){string key=Path.Combine(Path.GetDirectoryName(slot.imagePath),slot.directoryName+".bin");snapshots[key]=Stamp(key);}
                }
                Action stable=()=>{stageGuard();foreach(var snapshot in snapshots){NoLinks(root,snapshot.Key);if(Stamp(snapshot.Key)!=snapshot.Value)throw new IOException("backup_source_changed");}};
                string fileName=game+"-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss",CultureInfo.InvariantCulture)+"-"+id.Substring(0,8)+".zip";
                string final=Path.Combine(parent,fileName);partial=final+".partial";
                var manifests=new JArray();long done=0,total=copies.Sum(c=>c.bytes);
                using(var output=new FileStream(partial,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None,1024*1024)){
                    using(var zip=new ZipArchive(output,ZipArchiveMode.Create,true)){
                        for(int i=0;i<copies.Count;i++){
                            var m=JObject.Parse(copies[i].manifest);string slotId=(i+1).ToString("D4");
                            var item=new JObject{["id"]=slotId,["saveTitleId"]=m["saveTitleId"],["directoryName"]=m["directoryName"],["name"]=m["name"],["files"]=m["files"]};manifests.Add(item);
                            foreach(var f in (JArray)item["files"]){
                                stable();string name=(string)f["file"];long size=(long)f["bytes"];
                                using(var input=File.OpenRead(Path.Combine(copies[i].directory,name)))using(var entry=zip.CreateEntry("slots/"+slotId+"/"+name,CompressionLevel.Fastest).Open())
                                    if(CopyShareStream(input,entry,size,stageGuard,n=>report(650000+175000*(done+n)/Math.Max(1,total)))!=(string)f["sha256"])throw new IOException("backup_verification_failed");
                                done+=size;
                            }
                        }
                        var header=new JObject{["format"]="SaveToolManager.Share",["version"]=1,["platform"]=SaveToolInstalledReader.IsPs4Title(game)?"PS4":"PS5",["gameTitleId"]=game,["createdUtc"]=DateTime.UtcNow.ToString("O"),["slots"]=manifests};
                        using(var entry=zip.CreateEntry("share.json").Open()){byte[] data=Encoding.UTF8.GetBytes(header.ToString());entry.Write(data,0,data.Length);}
                    }output.Flush(true);
                }
                using(var input=File.OpenRead(partial))using(var zip=new ZipArchive(input,ZipArchiveMode.Read)){
                    var inspected=InspectShare(zip,stable);
                    foreach(var slot in inspected.slots)foreach(var f in (JArray)slot["files"]){
                        using(var entry=zip.GetEntry("slots/"+(string)slot["id"]+"/"+(string)f["file"]).Open())
                            if(CopyShareStream(entry,null,(long)f["bytes"],stageGuard,n=>report(825000+165000*(done+n-total)/Math.Max(1,total)))!=(string)f["sha256"])throw new IOException("backup_verification_failed");
                        done+=(long)f["bytes"];
                    }
                }
                stable();CleanupApolloDirectory(root,work);work=null;
                stable();File.Move(partial,final);partial=null;report(scale);return final;
            }finally{
                try{var live=device==null?null:probe(device.index);if(live!=null&&live.identity==device.identity){
                    if(partial!=null){NoLinks(root,partial);if(File.Exists(partial))File.Delete(partial);}
                }}catch(IOException){}catch(UnauthorizedAccessException){}
                // Internal staging can be cleaned even if the destination USB was unplugged.
                try{var live=stagingDevice==null?null:probe(stagingDevice.index);
                    if(work!=null&&live!=null&&live.identity==stagingDevice.identity&&live.path==stagingDevice.path)CleanupApolloDirectory(root,work);
                }catch(IOException){}catch(UnauthorizedAccessException){}
                Interlocked.Exchange(ref writing,0);
            }
        }
    }
}
