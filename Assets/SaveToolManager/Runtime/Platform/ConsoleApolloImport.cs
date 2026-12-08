using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;

namespace SaveToolManager.Platform
{
    public static partial class ConsoleBackup
    {
        // Apollo ZIPs contain one complete decrypted slot. Never extract sce_sys:
        // the destination's SFO, keystone and other security data stay local.
        sealed class ApolloArchive
        {
            public ExternalSaveMetadata metadata;
            public string slot;
            public long bytes;
            public readonly List<ZipArchiveEntry> payload=new List<ZipArchiveEntry>();
        }
        const long ApolloLimit=512L*1024*1024;
        static ApolloArchive InspectApollo(ZipArchive zip,string title,Action guard)
        {
            if(zip.Entries.Count==0||zip.Entries.Count>4096)throw new IOException("import_apollo_invalid");
            var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var files=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var result=new ApolloArchive();long total=0;ZipArchiveEntry sfo=null;
            foreach(var entry in zip.Entries){
                guard();string name=entry.FullName;bool directory=name.EndsWith("/",StringComparison.Ordinal);
                string clean=directory?name.Substring(0,name.Length-1):name;
                string[] parts=clean.Split('/');int mode=(entry.ExternalAttributes>>16)&0xf000;
                if(parts.Length>16||clean.Length>400||parts.Any(p=>!Component(p)||p.Length>100||p.EndsWith(".")||p.EndsWith(" "))||!names.Add(clean)||
                    (mode!=0&&mode!=(directory?0x4000:0x8000))||(entry.ExternalAttributes&0x400)!=0||
                    entry.Length<0||entry.Length>ApolloLimit||(directory&&entry.Length!=0))throw new IOException("import_apollo_invalid");
                if(result.slot==null)result.slot=parts[0];
                if(parts[0]!=result.slot||(!directory&&parts.Length<2))throw new IOException("import_apollo_invalid");
                total=checked(total+entry.Length);if(total>ApolloLimit)throw new IOException("import_apollo_too_large");
                if(!directory){files.Add(clean);if(name==result.slot+"/sce_sys/param.sfo")sfo=entry;}
                // Treat case aliases as invalid, not as game files that could overwrite sce_sys.
                if(parts.Length>1&&string.Equals(parts[1],"sce_sys",StringComparison.OrdinalIgnoreCase)){
                    if(parts[1]!="sce_sys")throw new IOException("import_apollo_invalid");
                    continue;
                }
                if(!directory){result.payload.Add(entry);result.bytes+=entry.Length;}
            }
            foreach(string name in names){string parent=name;while(parent.LastIndexOf('/')>=0){parent=parent.Substring(0,parent.LastIndexOf('/'));if(files.Contains(parent))throw new IOException("import_apollo_invalid");}}
            if(sfo==null||sfo.Length<20||sfo.Length>32768||result.payload.Count==0)throw new IOException("import_apollo_invalid");
            using(var stream=sfo.Open())using(var buffer=new MemoryStream()){
                var bytes=new byte[32769];int done=0,n;while(done<bytes.Length&&(n=stream.Read(bytes,done,bytes.Length-done))>0){guard();done+=n;}
                if(done!=sfo.Length)throw new IOException("import_apollo_invalid");
                result.metadata=new ExternalSaveMetadata(bytes.Take(done).ToArray());
            }
            result.metadata.Validate(title,title,result.slot);
            return result;
        }
        static PreviewBackup ApolloEntry(string root,int user,string title,string path,BackupDevice device,CancellationToken cancel)
        {
            NoLinks(root,path);long length=new FileInfo(path).Length;if(length<=0||length>ApolloLimit)return null;
            using(var stream=File.OpenRead(path))using(var zip=new ZipArchive(stream,ZipArchiveMode.Read)){
                var info=InspectApollo(zip,title,()=>cancel.ThrowIfCancellationRequested());
                return new PreviewBackup{apolloZip=true,gameTitleId=title,sourceProfile="Apollo",externalPath=path,externalStamp=Stamp(path),directory=Path.GetDirectoryName(path),
                    name="Apollo · "+info.slot,source=device.Name,created=File.GetLastWriteTimeUtc(path).ToString("O"),deviceIndex=device.index,deviceIdentity=device.identity,
                    contents=new PreviewSlot{owner=user,saveTitleId=title,directoryName=info.slot,bytes=info.bytes,name=info.slot,kind="Apollo",metadataKnown=true,
                        detail=info.metadata.Text("DETAIL"),backupOnly=true,externalOnly=true,imagePath=ExternalTarget(root,user,title,info.slot,"sdimg_"+info.slot)}};
            }
        }
        static void ExtractApollo(string root,PreviewBackup entry,string work,long capacity,Action guard)
        {
            using(var stream=File.OpenRead(entry.externalPath))using(var zip=new ZipArchive(stream,ZipArchiveMode.Read)){
                var info=InspectApollo(zip,entry.gameTitleId,guard);
                if(info.slot!=entry.contents.directoryName||info.bytes!=entry.contents.bytes)throw new IOException("backup_source_changed");
                if(info.bytes>=capacity)throw new IOException("import_apollo_too_large");
                string target=Path.Combine(work,"apollo");NoLinks(root,target);Directory.CreateDirectory(target);
                var buffer=new byte[65536];
                foreach(var file in info.payload){
                    guard();string relative=file.FullName.Substring(info.slot.Length+1),output=Path.Combine(target,relative.Replace('/',Path.DirectorySeparatorChar));
                    NoLinks(root,output);Directory.CreateDirectory(Path.GetDirectoryName(output));
                    string hash;using(var sha=SHA256.Create())using(var input=file.Open())using(var dest=new FileStream(output,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                        int n;long done=0;while((n=input.Read(buffer,0,buffer.Length))>0){guard();done+=n;if(done>file.Length)throw new IOException("import_apollo_invalid");dest.Write(buffer,0,n);sha.TransformBlock(buffer,0,n,buffer,0);}
                        if(done!=file.Length)throw new IOException("import_apollo_invalid");sha.TransformFinalBlock(buffer,0,0);hash=Hex(sha.Hash);dest.Flush(true);
                    }
                    if(Hash(output,file.Length,guard,null)!=hash)throw new IOException("backup_verification_failed");
                }
            }
        }
        static long ApolloCreationSize(PreviewBackup entry,Action guard)
        {
            using(var stream=File.OpenRead(entry.externalPath))using(var zip=new ZipArchive(stream,ZipArchiveMode.Read)){
                var info=InspectApollo(zip,entry.gameTitleId,guard);long capacity=info.metadata.Ps4ImageBytes;
                // Reserve filesystem/metadata overhead; never silently resize the SFO.
                if(info.bytes+zip.Entries.Where(e=>e.FullName.StartsWith(info.slot+"/sce_sys/",StringComparison.Ordinal)).Sum(e=>e.Length)+1024*1024>=capacity)
                    throw new IOException("import_apollo_too_large");
                return capacity;
            }
        }
        static void StageApolloCreation(string root,PreviewBackup entry,string work,long capacity,int user,ulong account,Action guard,Func<byte[]> openPsid)
        {
            using(var stream=File.OpenRead(entry.externalPath))using(var zip=new ZipArchive(stream,ZipArchiveMode.Read)){
                var info=InspectApollo(zip,entry.gameTitleId,guard);
                if(info.slot!=entry.contents.directoryName||info.bytes!=entry.contents.bytes||info.metadata.Ps4ImageBytes!=capacity)throw new IOException("backup_source_changed");
                string folder=Path.Combine(work,"apollo-meta");NoLinks(root,folder);Directory.CreateDirectory(folder);
                byte[] psid=(openPsid??(()=>ConsoleImportWorker.ReadConsoleIdentity(user,account,guard)))();byte[] sfo;
                try{sfo=info.metadata.ForNewPs4(user,account,psid);}finally{if(psid!=null)Array.Clear(psid,0,psid.Length);}
                WriteApolloFile(Path.Combine(folder,"param.sfo"),sfo);
                foreach(string name in new[]{"keystone","icon0.png","sce_icon0png1"}){
                    var file=zip.GetEntry(info.slot+"/sce_sys/"+name);
                    if(file==null){if(name=="keystone")throw new IOException("import_apollo_invalid");continue;}
                    if(file.Length<1||file.Length>2*1024*1024||(name=="keystone"&&file.Length!=96))throw new IOException("import_apollo_invalid");
                    byte[] data=new byte[(int)file.Length];using(var input=file.Open()){
                        int at=0,n;while(at<data.Length&&(n=input.Read(data,at,data.Length-at))>0){guard();at+=n;}
                        if(at!=data.Length||input.ReadByte()!=-1)throw new IOException("import_apollo_invalid");
                    }
                    if(name=="keystone"&&!data.Take(8).SequenceEqual(System.Text.Encoding.ASCII.GetBytes("keystone")))throw new IOException("import_apollo_invalid");
                    WriteApolloFile(Path.Combine(folder,name),data);
                }
                // Fixed private request, no destination path supplied to the worker.
                var request=new byte[16];System.Text.Encoding.ASCII.GetBytes("STMC").CopyTo(request,0);
                BitConverter.GetBytes(1).CopyTo(request,4);BitConverter.GetBytes(capacity).CopyTo(request,8);
                guard();WriteApolloFile(Path.Combine(work,"create-ps4.bin"),request);
            }
        }
        static void WriteApolloFile(string path,byte[] bytes)
        {
            using(var f=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None)){f.Write(bytes,0,bytes.Length);f.Flush(true);}
            if(!File.ReadAllBytes(path).SequenceEqual(bytes))throw new IOException("backup_verification_failed");
        }
        static void CleanupApollo(string root,string work)
        {
            foreach(string name in new[]{"apollo","apollo-meta"})CleanupApolloDirectory(root,Path.Combine(work,name));
            string marker=Path.Combine(work,"create-ps4.bin");NoLinks(root,marker);if(File.Exists(marker))File.Delete(marker);
        }
        static void CleanupApolloDirectory(string root,string path)
        {
            NoLinks(root,path);if(!Directory.Exists(path))return;
            // Check each directory before enumeration: never recurse through a link.
            var pending=new Stack<string>();var dirs=new List<string>();pending.Push(path);
            while(pending.Count>0){string dir=pending.Pop();NoLinks(root,dir);dirs.Add(dir);
                foreach(string child in Directory.EnumerateFileSystemEntries(dir)){NoLinks(root,child);if(Directory.Exists(child))pending.Push(child);else File.Delete(child);}
            }
            for(int i=dirs.Count-1;i>=0;i--)Directory.Delete(dirs[i],false);
        }
    }
}
