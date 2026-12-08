using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using Newtonsoft.Json.Linq;

namespace SaveToolManager.Platform
{
    // Read-only source operation. This format is deliberately independent of save archives.
    public static class ConsoleTrophyBackup
    {
        const long Limit=2L*1024*1024*1024, Scale=1000000;
        static int busy;
        sealed class Source { public string path,name,stamp,hash; public long bytes; }
        static uint U32(byte[] b,int p)=>(uint)b[p]<<24|(uint)b[p+1]<<16|(uint)b[p+2]<<8|b[p+3];
        static ulong U64(byte[] b,int p)=>(ulong)U32(b,p)<<32|U32(b,p+4);
        static string Account(byte[] raw)
        {
            var data=new byte[(raw.Length-64)/1056*1024];
            for(int i=0;i<data.Length/1024;i++)Buffer.BlockCopy(raw,64+i*1056,data,i*1024,1024);
            for(int i=0;i<U32(data,8);i++){
                int row=48+i*32;
                if(U32(data,row)==2&&U32(data,row+12)==1&&U32(data,row+4)>=48)
                    return U64(data,checked((int)U64(data,row+16))+16+32).ToString("X16");
            }
            throw new IOException("trophy_backup_invalid");
        }
        internal static void Log(string root,string title,string stage)
        {
            try{string path=ConsoleCatalog.At(root,"/data/SaveToolManager/trophies.log");ConsoleBackup.NoLinks(root,path);
                Directory.CreateDirectory(Path.GetDirectoryName(path));File.AppendAllText(path,DateTime.UtcNow.ToString("O")+" "+title+" "+stage+"\n");
            }catch(IOException){}catch(UnauthorizedAccessException){}
        }
        public static string Create(string root,string title,int user,string profileAccountId,string appVersion,
            IEnumerable<string> metadataDirectories,BackupDevice device,Func<int,BackupDevice> probe,
            CancellationToken cancel,Action guardUser,Action<long,long> progress=null)
        {
            if(Interlocked.CompareExchange(ref busy,1,0)!=0)throw new IOException("backup_busy");
            string partial=null;long reported=0;
            Action<long> report=n=>{reported=Math.Max(reported,Math.Min(n,Scale));progress?.Invoke(reported,Scale);};
            Action guard=()=>{cancel.ThrowIfCancellationRequested();guardUser();
                var live=device==null?null:probe(device.index);
                if(live==null||device.index<0||device.index>8||device.identity==0||live.identity!=device.identity||
                    device.path!=ConsoleBackup.DevicePath(device.index)||live.path!=device.path)throw new IOException("backup_device_changed");};
            try{
                if(!SaveToolInstalledReader.IsPs5Title(title)||user<=0||user==255||metadataDirectories==null)throw new IOException("trophy_backup_invalid");
                guard();report(0);Log(root,title,"requested");
                var directories=metadataDirectories.Distinct().ToArray();
                if(directories.Length>32)throw new IOException("trophy_backup_invalid");
                var bindings=new List<string>();
                foreach(string dir in directories)foreach(string relative in new[]{"trophy2/npbind.dat","npbind.dat"}){
                    string path=Path.Combine(dir,relative);ConsoleBackup.NoLinks(root,path);
                    if(File.Exists(path)&&!bindings.Contains(path))bindings.Add(path);
                }
                var sources=new List<Source>();
                Action<string,string,long> add=(path,name,max)=>{
                    ConsoleBackup.NoLinks(root,path);var info=new FileInfo(path);
                    if(!info.Exists||info.Length<1||info.Length>max)throw new IOException("trophy_backup_incomplete");
                    sources.Add(new Source{path=path,name=name,bytes=info.Length,stamp=ConsoleBackup.Stamp(path)});
                };
                for(int i=0;i<bindings.Count;i++)add(bindings[i],"bindings/"+(i+1).ToString("D2")+"/npbind.dat",1024*1024);
                // Capture bindings before parsing them, so a change in the title->set association aborts export.
                foreach(var f in sources)f.hash=ConsoleBackup.Hash(f.path,f.bytes,guard,null);
                var sets=ConsoleCatalog.ReadBindings(directories).OrderBy(s=>s,StringComparer.Ordinal).ToArray();
                if(sets.Length==0||sets.Length>32)throw new IOException("trophy_backup_incomplete");
                foreach(string set in sets){
                    add(ConsoleCatalog.At(root,"/user/trophy2/nobackup/conf/"+set+"/TROPHY.UCP"),"sets/"+set+"/TROPHY.UCP",512L*1024*1024);
                    add(ConsoleCatalog.At(root,"/user/home/"+user.ToString("x8")+"/trophy2/nobackup/data/"+set+"/TRPTITLE.DAT"),"sets/"+set+"/TRPTITLE.DAT",4*1024*1024);
                }
                long total=sources.Sum(f=>f.bytes),done=0;if(total>Limit)throw new IOException("trophy_backup_invalid");
                if(device.freeBytes>=0&&device.freeBytes<total+16*1024*1024)throw new IOException("backup_no_space");
                foreach(var f in sources){
                    if(f.hash==null)f.hash=ConsoleBackup.Hash(f.path,f.bytes,guard,n=>report(250000*(done+n)/total));
                    done+=f.bytes;report(250000*done/total);
                }
                Action stable=()=>{guard();foreach(var f in sources){ConsoleBackup.NoLinks(root,f.path);if(ConsoleBackup.Stamp(f.path)!=f.stamp)throw new IOException("backup_source_changed");}};
                var descriptions=new JArray();
                foreach(string set in sets){
                    stable();var dat=sources.Single(f=>f.name=="sets/"+set+"/TRPTITLE.DAT");
                    var raw=ConsoleCatalog.ReadBounded(dat.path,4*1024*1024);HashSet<int> ids;
                    var earned=SaveToolTrophyArchive.Progress(raw,set,user,out ids);
                    using(var catalog=new SaveToolTrophyArchive(sources.Single(f=>f.name=="sets/"+set+"/TROPHY.UCP").path)){
                        var definition=catalog.Metadata(set,"en-US");
                        if(!ids.SetEquals(((JArray)definition["trophies"]).Select(t=>(int)t["id"])))throw new IOException("trophy_backup_invalid");
                        descriptions.Add(new JObject{["npwr"]=set,["total"]=ids.Count,["earned"]=earned.Count,["accountId"]=Account(raw),
                            ["unlocked"]=new JArray(earned.OrderBy(t=>t.Key).Select(t=>new JObject{["id"]=t.Key,["unixSeconds"]=t.Value}))});
                    }
                }
                var manifest=new JObject{["format"]="SaveToolManager.Trophies",["version"]=1,["platform"]="PS5",["gameTitleId"]=title,
                    ["sourceUserId"]=user,["profileAccountId"]=profileAccountId,["applicationVersion"]=appVersion,["createdUtc"]=DateTime.UtcNow.ToString("O"),
                    ["sets"]=descriptions,["files"]=new JArray(sources.Select(f=>new JObject{["path"]=f.name,["bytes"]=f.bytes,["sha256"]=f.hash}))};
                byte[] header=Encoding.UTF8.GetBytes(manifest.ToString());if(header.Length>4*1024*1024)throw new IOException("trophy_backup_invalid");
                string parent=Path.Combine(ConsoleCatalog.At(root,device.path),device.index==0?"trophies/backups":"SaveToolManager/trophies/backups",title);
                stable();string volume=ConsoleCatalog.At(root,device.path);ConsoleBackup.NoLinks(root,volume);if(!Directory.Exists(volume))throw new IOException("backup_device_changed");
                ConsoleBackup.NoLinks(root,parent);Directory.CreateDirectory(parent);
                string final=Path.Combine(parent,DateTime.UtcNow.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N").Substring(0,8)+".zip");partial=final+".partial";
                Log(root,title,"writing sets="+sets.Length+" bytes="+total+" destination="+device.Name);done=0;
                using(var output=new FileStream(partial,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None,1024*1024)){
                    using(var zip=new ZipArchive(output,ZipArchiveMode.Create,true)){
                        foreach(var f in sources){stable();
                            using(var input=File.OpenRead(f.path))using(var entry=zip.CreateEntry(f.name,CompressionLevel.Fastest).Open())
                                if(ConsoleBackup.CopyShareStream(input,entry,f.bytes,guard,n=>report(250000+250000*(done+n)/total))!=f.hash)throw new IOException("backup_source_changed");
                            done+=f.bytes;
                        }
                        using(var entry=zip.CreateEntry("trophies.json").Open())entry.Write(header,0,header.Length);
                    }output.Flush(true);
                }
                Log(root,title,"verifying-archive");done=0;stable();
                using(var input=File.OpenRead(partial))using(var zip=new ZipArchive(input,ZipArchiveMode.Read)){
                    if(zip.Entries.Count!=sources.Count+1)throw new IOException("backup_verification_failed");
                    var info=zip.GetEntry("trophies.json");if(info==null||info.Length!=header.Length)throw new IOException("backup_verification_failed");
                    using(var stream=info.Open())using(var copy=new MemoryStream()){
                        ConsoleBackup.CopyShareStream(stream,copy,header.Length,guard,null);
                        if(!copy.ToArray().SequenceEqual(header))throw new IOException("backup_verification_failed");
                    }
                    foreach(var f in sources){
                        var entry=zip.GetEntry(f.name);if(entry==null||entry.Length!=f.bytes)throw new IOException("backup_verification_failed");
                        using(var stream=entry.Open())if(ConsoleBackup.CopyShareStream(stream,null,f.bytes,guard,n=>report(500000+250000*(done+n)/total))!=f.hash)throw new IOException("backup_verification_failed");
                        done+=f.bytes;
                    }
                }
                Log(root,title,"verifying-source");done=0;
                foreach(var f in sources){stable();if(ConsoleBackup.Hash(f.path,f.bytes,guard,n=>report(750000+240000*(done+n)/total))!=f.hash)throw new IOException("backup_source_changed");done+=f.bytes;}
                stable();File.Move(partial,final);partial=null;report(Scale);Log(root,title,"complete "+Path.GetFileName(final));return final;
            }catch(Exception e){Log(root,title,"failed "+e.GetType().Name+" "+e.Message);throw;}
            finally{
                try{var live=device==null?null:probe(device.index);if(partial!=null&&live!=null&&live.identity==device.identity&&live.path==device.path){ConsoleBackup.NoLinks(root,partial);if(File.Exists(partial))File.Delete(partial);}}
                catch(IOException){}catch(UnauthorizedAccessException){}
                Interlocked.Exchange(ref busy,0);
            }
        }
    }
}
