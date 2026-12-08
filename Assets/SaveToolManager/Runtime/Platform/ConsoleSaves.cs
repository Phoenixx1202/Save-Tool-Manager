using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;

namespace SaveToolManager.Platform
{
    // Read-only inventory. No mount, decrypt, service initialization or save writes.
    // Format/path references and limits are documented in SAVES.md.
    public sealed class ConsoleSaveSnapshot
    {
        public readonly Dictionary<string,PreviewSlot[]> titles=new Dictionary<string,PreviewSlot[]>(StringComparer.Ordinal);
        public bool complete;
        public int rejected;
        public string error;
    }
    public static class ConsoleSaves
    {
        sealed class Metadata
        {
            public string title,game,directory,name,detail,time;
            public bool broken;
        }
        static object Value(List<object> row,List<string> columns,string key)
        {int i=columns.FindIndex(c=>string.Equals(c,key,StringComparison.OrdinalIgnoreCase));return i>=0&&i<row.Count?row[i]:null;}
        static string Text(List<object> row,List<string> columns,string key)=>Convert.ToString(Value(row,columns,key),CultureInfo.InvariantCulture);
        static bool Recoverable(Exception e)=>e is InvalidDataException||e is IOException||e is UnauthorizedAccessException||e is ArgumentException||e is OverflowException||e is FormatException||e is InvalidCastException;
        static bool Component(string s)=>!string.IsNullOrWhiteSpace(s)&&s.Length<=255&&s!="."&&s!=".."&&!s.Any(c=>char.IsControl(c)||c=='/'||c=='\\'||c==':');
        static bool Plain(string path)=> (File.GetAttributes(path)&FileAttributes.ReparsePoint)==0;
        static string Clean(string s,int limit)=>new string((s??"").Where(c=>!char.IsControl(c)||c=='\n').Take(limit).ToArray());
        static string Key(string title,string directory)=>title+"/"+directory;
        static ulong LE(byte[] b,int at,int count){ulong n=0;for(int i=count-1;i>=0;i--)n=(n<<8)|b[at+i];return n;}
        public static bool IsPs5Image(string path,out long bytes)=>IsImage(path,false,out bytes);
        public static bool IsPs4Image(string path,out long bytes)=>IsImage(path,true,out bytes);
        public static bool IsPs4Key(string path)
        {
            if(!Plain(path))return false;
            var key=ConsoleCatalog.ReadBounded(path,96);
            return key.Length==96&&System.Text.Encoding.ASCII.GetString(key,0,8)=="pfsSKKey";
        }
        static bool IsImage(string path,bool ps4,out long bytes)
        {
            bytes=-1;
            using(var f=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite)){
                var b=new byte[64];int n=0,read;while(n<b.Length&&(read=f.Read(b,n,b.Length-n))>0)n+=read;
                if(n!=64||LE(b,0,8)!=(ps4?1UL:2UL)||LE(b,8,8)!=20130315)return false;
                ulong blockSize=LE(b,32,4),blocks=LE(b,56,8);
                if((blockSize!=32768&&blockSize!=65536)||blocks<2||blocks>64UL*1024*1024*1024/blockSize||f.Length>64L*1024*1024*1024||f.Length<(long)(blocks*blockSize))return false;
                bytes=f.Length;return true;
            }
        }
        public static ConsoleSaveSnapshot Read(string root,int user,IEnumerable<string> installed,CancellationToken cancel)
        {
            var ids=installed.ToArray();
            var result=ReadPlatform(root,user,ids,cancel,false);
            if(user<=0||user==255)return result;
            var ps4=new HashSet<string>(ids.Where(SaveToolInstalledReader.IsPs4Title),StringComparer.Ordinal);
            string home=ConsoleCatalog.At(root,"/user/home/"+user.ToString("x8"));
            string folder=Path.Combine(home,"savedata");
            try{
                if(Directory.Exists(folder)){
                    if(!Plain(home)||!Plain(folder))throw new IOException("save_root_link");
                    foreach(string path in Directory.EnumerateDirectories(folder).Take(8193)){
                        cancel.ThrowIfCancellationRequested();string id=Path.GetFileName(path);
                        if(SaveToolInstalledReader.IsPs4Title(id))ps4.Add(id);
                    }
                }
            }catch(Exception e) when(Recoverable(e)){result.complete=false;result.error=result.error??"ps4_save_scan_"+e.GetType().Name;}
            if(ps4.Count>0){
                var other=ReadPlatform(root,user,ps4,cancel,true);
                foreach(var pair in other.titles)result.titles[pair.Key]=pair.Value;
                result.complete &= other.complete;result.rejected+=other.rejected;
                result.error=result.error??other.error;
            }
            return result;
        }
        static ConsoleSaveSnapshot ReadPlatform(string root,int user,IEnumerable<string> installed,CancellationToken cancel,bool ps4)
        {
            Func<string,bool> valid=ps4?(Func<string,bool>)SaveToolInstalledReader.IsPs4Title:SaveToolInstalledReader.IsPs5Title;
            string area=ps4?"savedata":"savedata_prospero";
            var result=new ConsoleSaveSnapshot();cancel.ThrowIfCancellationRequested();
            if(user<=0||user==255){result.error="active_user_unavailable";return result;}
            var ids=new HashSet<string>(installed.Where(id=>valid(id)),StringComparer.Ordinal);
            var aliases=new Dictionary<string,string>(StringComparer.Ordinal);
            var metadata=new Dictionary<string,Metadata>(StringComparer.Ordinal);
            var excluded=new HashSet<string>(StringComparer.Ordinal);
            var seen=new HashSet<string>(StringComparer.Ordinal);
            string uid=user.ToString("x8"),home=ConsoleCatalog.At(root,"/user/home/"+uid);
            string basePath=Path.Combine(home,area);
            bool databaseOk=false;
            try{
                string path=ConsoleCatalog.At(root,"/system_data/priv/mms/appinfo.db");
                if(File.Exists(path))using(var db=SaveToolSqliteSnapshot.OpenPaged(path)){
                    var table=db.Tables().FirstOrDefault(t=>t.Name=="tbl_appinfo");
                    if(table!=null)foreach(var row in db.Rows(table.Root)){
                        cancel.ThrowIfCancellationRequested();
                        string id=Text(row,table.Columns,"titleId"),alias=Text(row,table.Columns,"val");
                        if(ids.Contains(id)&&Text(row,table.Columns,"key")=="INSTALL_DIR_SAVEDATA"&&valid(alias))aliases[id]=alias;
                    }
                    db.EnsureUnchanged();
                }
            }catch(Exception e) when(Recoverable(e)){aliases.Clear();result.error="save_aliases_"+e.GetType().Name;}
            try{
                string path=ConsoleCatalog.At(root,"/system_data/"+area+"/"+uid+"/db/user/savedata.db");
                if(File.Exists(path))using(var db=SaveToolSqliteSnapshot.OpenPaged(path)){
                    var table=db.Tables().FirstOrDefault(t=>t.Name=="savedata");
                    if(table==null||!new[]{"title_id","dir_name"}.All(c=>table.Columns.Contains(c)))throw new InvalidDataException("save_schema");
                    int count=0;
                    foreach(var row in db.Rows(table.Root)){
                        cancel.ThrowIfCancellationRequested();if(++count>32768)throw new InvalidDataException("save_limit");
                        string title=Text(row,table.Columns,"title_id"),dir=Text(row,table.Columns,"dir_name"),owner=Text(row,table.Columns,"user_id");
                        if(!valid(title)||!Component(dir)||dir.StartsWith("sce_bu_",StringComparison.Ordinal)){result.rejected++;continue;}
                        if(owner.Length>0&&(!long.TryParse(owner,out var ownerId)||ownerId!=user)){result.rejected++;excluded.Add(Key(title,dir));result.error=result.error??"save_owner_mismatch";continue;}
                        var item=new Metadata{title=title,directory=dir,game=Text(row,table.Columns,"game_title_id"),name=Clean(Text(row,table.Columns,"sub_title"),256),detail=Clean(Text(row,table.Columns,"detail"),1024),time=Text(row,table.Columns,"mtime"),broken=Text(row,table.Columns,"is_broken")=="1"};
                        string key=Key(title,dir);if(metadata.ContainsKey(key))throw new InvalidDataException("duplicate_save");metadata.Add(key,item);
                    }
                    db.EnsureUnchanged();databaseOk=true;
                }
            }catch(Exception e) when(Recoverable(e)){metadata.Clear();result.error="save_metadata_"+e.GetType().Name;}
            var found=ids.ToDictionary(id=>id,id=>new List<PreviewSlot>(),StringComparer.Ordinal);
            try{
                // Enumerating rather than Exists distinguishes absent data from denied access.
                if(!Plain(home))throw new IOException("save_home_link");
                var homeDirs=Directory.GetDirectories(home);
                if(!homeDirs.Contains(basePath,StringComparer.Ordinal)){
                    if(metadata.Count>0)throw new IOException("save_files_missing");
                    result.complete=result.error==null;return result;
                }
                if(!Plain(basePath))throw new IOException("save_root_link");
                int visited=0;
                foreach(string dir in Directory.EnumerateDirectories(basePath)){
                    cancel.ThrowIfCancellationRequested();if(++visited>8192)throw new InvalidDataException("save_title_limit");
                    string title=Path.GetFileName(dir);if(!valid(title)||!Plain(dir))continue;
                    try{
                        int fileCount=0;
                        foreach(string file in Directory.EnumerateFiles(dir)){
                            cancel.ThrowIfCancellationRequested();if(++fileCount>4096)throw new InvalidDataException("save_slot_limit");
                            string filename=Path.GetFileName(file);
                            if(filename.StartsWith(".")||filename.EndsWith(".bin",StringComparison.OrdinalIgnoreCase)||!Plain(file))continue;
                            string directory=filename.StartsWith("sdimg_",StringComparison.Ordinal)?filename.Substring(6):filename;
                            if(!Component(directory)||directory.StartsWith("sce_bu_",StringComparison.Ordinal))continue;
                            string identity=Key(title,directory);if(excluded.Contains(identity))continue;
                            metadata.TryGetValue(Key(title,directory),out var meta);
                            string[] targets=ids.Where(id=>meta!=null&&valid(meta.game)?id==meta.game:id==title||(aliases.TryGetValue(id,out var alias)&&alias==title)).ToArray();
                            if(targets.Length==0)continue;
                            try{
                                long bytes;if(!IsImage(file,ps4,out bytes)||(ps4&&!IsPs4Key(Path.Combine(dir,directory+".bin")))){result.rejected++;result.error=result.error??"save_image_invalid";continue;}
                                if(!seen.Add(identity)){result.rejected++;result.error=result.error??"save_duplicate_image";continue;}
                                string time=File.GetLastWriteTimeUtc(file).ToString("O");
                                if(meta!=null&&DateTimeOffset.TryParse(meta.time,CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal,out var stamp))time=stamp.UtcDateTime.ToString("O");
                                foreach(string id in targets){var slot=new PreviewSlot{directoryName=directory,saveTitleId=title,owner=user,imagePath=file,bytes=bytes,
                                    name=string.IsNullOrWhiteSpace(meta?.name)?directory:meta.name,detail=meta?.detail??"",kind=meta!=null&&meta.broken?"Save marcado como danificado":ps4?"Save do PS4":"Save do PS5",updated=time,metadataKnown=meta!=null};
                                    ConsoleBackup.ApplyRestoreReceipt(root,slot);found[id].Add(slot);}
                            }catch(Exception e) when(Recoverable(e)){result.rejected++;result.error=result.error??"save_file_"+e.GetType().Name;}
                        }
                    }catch(Exception e) when(Recoverable(e)){result.error=result.error??"save_directory_"+e.GetType().Name;}
                }
                if(databaseOk&&metadata.Values.Any(m=>ids.Contains(m.game)&&!seen.Contains(Key(m.title,m.directory))))result.error=result.error??"save_registered_file_missing";
                result.complete=result.error==null;
            }catch(Exception e) when(Recoverable(e)){result.error=result.error??"save_scan_"+e.GetType().Name;}
            foreach(var pair in found){
                var slots=pair.Value.OrderByDescending(s=>s.updated,StringComparer.Ordinal).ThenBy(s=>s.directoryName,StringComparer.Ordinal).ToArray();
                for(int i=0;i<slots.Length;i++)slots[i].number=i+1;
                result.titles[pair.Key]=slots;
            }
            // Metadata is optional: file identity, size and modification time remain real.
            if(!databaseOk){result.complete=false;if(result.error==null)result.error="save_metadata_unavailable";}
            return result;
        }
    }
}
