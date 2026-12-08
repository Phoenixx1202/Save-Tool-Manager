using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace SaveToolManager.Platform
{
    public sealed class TrophyPackage
    {
        public string path,title,created,manifestHash,stamp;
        public int sourceUser,deviceIndex,earned,total;
        public long deviceIdentity,bytes;
        public string[] sets;
        public string Source=>deviceIndex==0?"Console":"USB "+deviceIndex;
        public string Name=>Path.GetFileNameWithoutExtension(path);
    }
    public static class ConsoleTrophyPackage
    {
        public static string Hash(byte[] data){using(var h=SHA256.Create())return BitConverter.ToString(h.ComputeHash(data)).Replace("-","").ToLowerInvariant();}
        public static string Folder(string root,BackupDevice d,string title)=>Path.Combine(ConsoleCatalog.At(root,d.path),d.index==0?"trophies/backups":"SaveToolManager/trophies/backups",title);
        static InvalidDataException Invalid()=>new InvalidDataException("trophy_restore_package");
        public static byte[] ReadEntry(ZipArchiveEntry e,int limit)
        {
            if(e==null||e.Length<1||e.Length>limit)throw Invalid();
            using(var s=e.Open()){var b=SaveToolTrophyArchive.Exact(s,(int)e.Length);if(s.ReadByte()!=-1)throw Invalid();return b;}
        }
        public static JObject Manifest(ZipArchive zip,string title,out byte[] header)
        {
            if(zip.Entries.Count<3||zip.Entries.Count>129||zip.Entries.Select(e=>e.FullName).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=zip.Entries.Count)throw Invalid();
            header=ReadEntry(zip.GetEntry("trophies.json"),4*1024*1024);
            string json=Encoding.UTF8.GetString(header);
            using(var reader=new JsonTextReader(new StringReader(json))){
                reader.MaxDepth=64;var objects=new Stack<HashSet<string>>();
                while(reader.Read()){
                    if(reader.TokenType==JsonToken.StartObject)objects.Push(new HashSet<string>(StringComparer.Ordinal));
                    else if(reader.TokenType==JsonToken.EndObject)objects.Pop();
                    else if(reader.TokenType==JsonToken.PropertyName&&(objects.Count==0||!objects.Peek().Add((string)reader.Value)))throw Invalid();
                }
            }
            var m=JObject.Parse(json);
            if((string)m["format"]!="SaveToolManager.Trophies"||(int?)m["version"]!=1||(string)m["platform"]!="PS5"||(string)m["gameTitleId"]!=title||!SaveToolInstalledReader.IsPs5Title(title))throw Invalid();
            int user=(int?)m["sourceUserId"]??0;if(user<=0||user==255)throw Invalid();
            DateTime when;if(!DateTime.TryParse((string)m["createdUtc"],System.Globalization.CultureInfo.InvariantCulture,System.Globalization.DateTimeStyles.RoundtripKind,out when))throw Invalid();
            var sets=m["sets"] as JArray;var files=m["files"] as JArray;
            if(sets==null||sets.Count<1||sets.Count>32||files==null||files.Count<2||files.Count>128||files.Count+1!=zip.Entries.Count)throw Invalid();
            var names=new HashSet<string>(StringComparer.Ordinal);
            foreach(var set in sets){string id=(string)set["npwr"];int total=(int?)set["total"]??0,earned=(int?)set["earned"]??-1;
                if(!SaveToolTrophyArchive.ValidSet(id)||!names.Add(id)||total<1||total>4096||earned<0||earned>total)throw Invalid();}
            var paths=new HashSet<string>(StringComparer.Ordinal);long sum=0;
            foreach(var file in files){
                string path=(string)file["path"],hash=(string)file["sha256"];long bytes=(long?)file["bytes"]??0;
                if(path==null||!paths.Add(path)||hash==null||hash.Length!=64||hash.Any(c=>!Uri.IsHexDigit(c))||bytes<1)throw Invalid();
                var parts=path.Split('/');long max=0;
                if(parts.Length==3&&parts[0]=="sets"&&names.Contains(parts[1]))max=parts[2]=="TRPTITLE.DAT"?4*1024*1024:parts[2]=="TROPHY.UCP"?512L*1024*1024:0;
                else if(parts.Length==3&&parts[0]=="bindings"&&parts[1].Length==2&&parts[1].All(c=>c>='0'&&c<='9')&&parts[2]=="npbind.dat")max=1024*1024;
                var entry=zip.GetEntry(path);if(bytes>max||entry==null||entry.Length!=bytes)throw Invalid();sum=checked(sum+bytes);
            }
            if(sum>2L*1024*1024*1024||names.Any(n=>!paths.Contains("sets/"+n+"/TRPTITLE.DAT")||!paths.Contains("sets/"+n+"/TROPHY.UCP")))throw Invalid();
            return m;
        }
        public static TrophyPackage Inspect(string root,string title,string path,BackupDevice device)
        {
            string parent=Path.GetFullPath(Folder(root,device,title));path=Path.GetFullPath(path);
            if(Path.GetDirectoryName(path)!=parent||Path.GetExtension(path)!=".zip")throw Invalid();ConsoleBackup.NoLinks(root,path);
            if(new FileInfo(path).Length>2L*1024*1024*1024+16*1024*1024)throw Invalid();
            using(var f=File.OpenRead(path))using(var z=new ZipArchive(f,ZipArchiveMode.Read)){
                byte[] header;var m=Manifest(z,title,out header);var sets=(JArray)m["sets"];
                return new TrophyPackage{path=path,title=title,created=(string)m["createdUtc"],sourceUser=(int)m["sourceUserId"],deviceIndex=device.index,deviceIdentity=device.identity,
                    manifestHash=Hash(header),stamp=ConsoleBackup.Stamp(path),sets=sets.Select(s=>(string)s["npwr"]).OrderBy(s=>s,StringComparer.Ordinal).ToArray(),
                    total=sets.Sum(s=>(int)s["total"]),earned=sets.Sum(s=>(int)s["earned"]),bytes=((JArray)m["files"]).Sum(e=>(long)e["bytes"])};
            }
        }
        public static TrophyPackage[] List(string root,string title,IEnumerable<BackupDevice> devices,CancellationToken cancel)
        {
            if(!SaveToolInstalledReader.IsPs5Title(title))return new TrophyPackage[0];var result=new List<TrophyPackage>();
            foreach(var device in devices){cancel.ThrowIfCancellationRequested();string folder=Folder(root,device,title);ConsoleBackup.NoLinks(root,folder);if(!Directory.Exists(folder))continue;
                foreach(string path in Directory.EnumerateFiles(folder,"*.zip").Take(512)){
                    cancel.ThrowIfCancellationRequested();try{result.Add(Inspect(root,title,path,device));}
                    catch(Exception e) when(e is IOException||e is InvalidDataException||e is UnauthorizedAccessException||e is JsonException||e is FormatException||e is InvalidCastException||e is OverflowException||e is ArgumentException){ConsoleTrophyBackup.Log(root,title,"inventory-rejected "+Path.GetFileName(path)+" "+e.GetType().Name);}
                }
            }
            return result.OrderByDescending(p=>p.created,StringComparer.Ordinal).ToArray();
        }
    }
}
