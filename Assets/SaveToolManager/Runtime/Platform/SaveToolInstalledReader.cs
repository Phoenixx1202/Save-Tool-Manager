using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

[Serializable]
public sealed class SaveToolInstalledTitle
{
    public string id,title,version,contentId,cover,hero,location,lastPlayed;
    public string format="Unknown";
    public long bytes,playedSeconds=-1;
    public bool playtimeFromPsn,playtimeFromSessions,playtimeStale;
}
public sealed class SaveToolInstalledSnapshot
{
    public readonly List<SaveToolInstalledTitle> titles=new List<SaveToolInstalledTitle>();
    public string error,activityError,playtimeError;
    public bool available;
    public int userId=-1;
    public void PreserveActivity(SaveToolInstalledSnapshot previous)
    {
        if(userId<0 || previous==null || previous.userId!=userId)return;
        var old=previous.titles.ToDictionary(t=>t.id,StringComparer.OrdinalIgnoreCase);
        foreach(var title in titles)if(old.TryGetValue(title.id,out var prior)){
            if(title.playedSeconds<0 && prior.playedSeconds>=0){
                title.playedSeconds=prior.playedSeconds;title.playtimeFromPsn=prior.playtimeFromPsn;
                title.playtimeFromSessions=prior.playtimeFromSessions;title.playtimeStale=true;
            }
            if(string.IsNullOrEmpty(title.lastPlayed) && activityError!=null)title.lastPlayed=prior.lastPlayed;
        }
    }
}
public static class SaveToolInstalledReader
{
    public static bool IsPs5Title(string id)=>id!=null && Regex.IsMatch(id,"^PPSA[0-9]{5}$");
    public static bool IsPs4Title(string id)=>id!=null && Regex.IsMatch(id,"^CUSA[0-9]{5}$");
    public static bool IsSaveTitle(string id)=>IsPs5Title(id)||IsPs4Title(id);
    static string Under(string root,string path)=>Path.Combine(root,path.TrimStart('/').Replace('/',Path.DirectorySeparatorChar));
    static object Value(List<object> row,List<string> columns,string key)
    {int index=columns.FindIndex(c=>string.Equals(c,key,StringComparison.OrdinalIgnoreCase));return index>=0 && index<row.Count?row[index]:null;}
    static string Text(List<object> row,List<string> columns,string key)=>Convert.ToString(Value(row,columns,key),CultureInfo.InvariantCulture);
    static long Number(object value,long fallback=-1){return value!=null && long.TryParse(Convert.ToString(value,CultureInfo.InvariantCulture),out var n)?n:fallback;}
    static string[] AppRoots={"/user/app","/mnt/ext0/user/app","/mnt/ext1/user/app"};
    public static SaveToolInstalledSnapshot Read(string root,int activeUser,string language,bool includeSessions=true,bool includePs4=false)
    {
        var result=new SaveToolInstalledSnapshot{userId=activeUser,activityError=activeUser<0?"active_user_unavailable":null};
        var found=new Dictionary<string,SaveToolInstalledTitle>(StringComparer.OrdinalIgnoreCase);
        var registered=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // Filesystem presence excludes stale Store/history-only database entries.
        foreach(var appRoot in AppRoots){
            string path=Under(root,appRoot);
            if(!Directory.Exists(path))continue;
            try{
                foreach(string folder in Directory.EnumerateDirectories(path)){
                    string id=Path.GetFileName(folder);if(!(IsPs5Title(id)||(includePs4&&IsPs4Title(id)))||found.ContainsKey(id))continue;
                    found[id]=new SaveToolInstalledTitle{id=id,title=id,location=folder};
                }
                result.available=true;
            }catch(Exception e){result.error=e.GetType().Name;}
        }
        try{
            string path=Under(root,"/system_data/priv/mms/app.db");
            if(File.Exists(path)){
                var db=SaveToolSqliteSnapshot.Open(path);
                string suffix=activeUser<0?null:((uint)activeUser).ToString("D10",CultureInfo.InvariantCulture);
                var tables=db.Tables().ToList();
                string activityTable=suffix==null?null:tables.Find(t=>t.Name=="tbl_iconinfo_"+suffix)?.Name ??
                    (suffix==null?null:tables.Find(t=>string.Equals(t.Name,"tbl_iconinfo_"+((uint)activeUser).ToString("x8"),StringComparison.OrdinalIgnoreCase))?.Name);
                if(activeUser>=0 && activityTable==null)result.activityError="profile_activity_unavailable";
                foreach(var table in tables){
                    bool content=table.Name=="tbl_contentinfo" || table.Name=="tbl_appbrowse";
                    bool activity=table.Name==activityTable;
                    if(!content && !activity)continue;
                    foreach(var row in db.Rows(table.Root)){
                        string id=Text(row,table.Columns,"titleId");if(!found.TryGetValue(id,out var item))continue;
                        if(content){
                            registered.Add(id);
                            string title=Text(row,table.Columns,"titleName");if(!string.IsNullOrWhiteSpace(title))item.title=title;
                            item.bytes=Math.Max(item.bytes,Number(Value(row,table.Columns,"size"),0));
                            item.contentId=Text(row,table.Columns,"contentId");
                        }else{
                            item.playedSeconds=Number(Value(row,table.Columns,"playedTimeOnConsole"));
                            if(item.playedSeconds<0){
                                item.playedSeconds=Number(Value(row,table.Columns,"gltTotalPlayedTime"));
                                item.playtimeFromPsn=item.playedSeconds>=0;
                            }
                            item.lastPlayed=Text(row,table.Columns,"lastPlayedDateOnConsole");
                            if(string.IsNullOrEmpty(item.lastPlayed))item.lastPlayed=Text(row,table.Columns,"lastPlayedDate");
                        }
                    }
                }
            }else if(result.activityError==null)result.activityError="database_unavailable";
        }catch(Exception e){result.activityError=e.GetType().Name+": "+e.Message;}
        foreach(var item in found.Values){
            bool metadata=false;
            try{metadata=ReadMetadata(root,item,language);}catch(Exception){/* One damaged title must not hide the library. */}
            try{item.format=DetectFormat(root,item.location);}catch(IOException){ }catch(UnauthorizedAccessException){ }
            if(metadata || registered.Contains(item.id) || File.Exists(Path.Combine(item.location,"app.pkg")))result.titles.Add(item);
        }
        if(includeSessions&&activeUser>0&&activeUser!=255&&result.titles.Any(t=>t.playedSeconds<0)){
            string activity=Under(root,"/system_data/priv/system_logger2/nobackup/database/sl2_log.db");
            if(File.Exists(activity))try{
                var times=SaveToolPlaytimeReader.Read(activity,activeUser);
                foreach(var title in result.titles)if(title.playedSeconds<0&&times.TryGetValue(title.id,out var seconds)){
                    title.playedSeconds=seconds;title.playtimeFromSessions=true;
                }
            }catch(Exception e){result.playtimeError=e.GetType().Name+": "+e.Message;}
            else result.playtimeError="session_database_unavailable";
        }
        result.titles.Sort((a,b)=>StringComparer.OrdinalIgnoreCase.Compare(a.title,b.title));
        return result;
    }
    internal static string DetectFormat(string root,string directory)
    {
        // A PKG container alone cannot prove that its signature is fake.
        if(File.Exists(Path.Combine(directory,"app.pkg")))return "PKG";
        if(File.Exists(Path.Combine(directory,"eboot.bin")))return "Folder";
        string link=Path.Combine(directory,"mount.lnk");
        if(File.Exists(link) && new FileInfo(link).Length<=4096){
            string destination=File.ReadAllText(link).Trim('\0',' ','\t','\r','\n');
            if(!destination.StartsWith("/",StringComparison.Ordinal))return "Unknown";
            string target=Under(root,destination);
            if(Directory.Exists(target))return "Folder";
            if(File.Exists(target)){
                string extension=Path.GetExtension(target).ToLowerInvariant();
                if(extension==".pkg"||extension==".fpkg")return "PKG";
                if(extension==".iso")return "ISO";
            }
        }
        // Metadata-only launcher entries do not reveal the underlying format.
        return "Unknown";
    }
    static bool ReadMetadata(string root,SaveToolInstalledTitle item,string language)
    {
        bool valid=false,named=false;
        var paths=new[]{Under(root,"/user/patch/"+item.id+"/sce_sys"),
            Path.Combine(item.location,"sce_sys"),Under(root,"/system_data/priv/appmeta/"+item.id),
            Under(root,"/system_data/priv/appmeta/external/"+item.id),Under(root,"/user/appmeta/"+item.id),
            Under(root,"/user/appmeta/external/"+item.id),item.location};
        foreach(string dir in paths){
            string json=Path.Combine(dir,"param.json");
            if(File.Exists(json) && new FileInfo(json).Length<=1024*1024){
                try{
                    var meta=JObject.Parse(File.ReadAllText(json));
                    if((string)meta["titleId"]!=item.id)continue;
                    valid=true;
                    if(string.IsNullOrEmpty(item.version))item.version=(string)meta["contentVersion"];
                    if(string.IsNullOrEmpty(item.contentId))item.contentId=(string)meta["contentId"];
                    var labels=meta["localizedParameters"];
                    if(labels!=null&&!named){
                        string name=(string)labels[language]?["titleName"] ?? (string)labels["en-US"]?["titleName"];
                        string fallback=(string)labels["defaultLanguage"];
                        if(string.IsNullOrEmpty(name)&&fallback!=null)name=(string)labels[fallback]?["titleName"];
                        if(!string.IsNullOrWhiteSpace(name)){item.title=name;named=true;}
                    }
                }catch(Exception){ }
            }
            if(IsPs4Title(item.id)){
                string sfo=Path.Combine(dir,"param.sfo");
                if(File.Exists(sfo))try{
                    var meta=new SaveToolManager.Platform.ExternalSaveMetadata(SaveToolManager.Platform.ConsoleCatalog.ReadBounded(sfo,32768));
                    if(meta.Text("TITLE_ID")==item.id){
                        valid=true;if(string.IsNullOrEmpty(item.version))item.version=meta.Text("APP_VER");
                        if(!named){string title=meta.Text(language=="pt-BR"?"TITLE_17":language=="es-ES"?"TITLE_03":"TITLE_01");if(string.IsNullOrWhiteSpace(title))title=meta.Text("TITLE");if(!string.IsNullOrWhiteSpace(title)){item.title=title;named=true;}}
                    }
                }catch(IOException){}
            }
            if(item.cover==null)item.cover=Image(dir,"icon0.png");
            if(item.hero==null)item.hero=Image(dir,"pic1.png")??Image(dir,"pic0.png");
        }
        return valid;
    }
    static string Image(string dir,string name)
    {
        var path=Path.Combine(dir,name);var file=new FileInfo(path);
        return file.Exists && file.Length>0 && file.Length<=16*1024*1024?new Uri(Path.GetFullPath(path)).AbsoluteUri:null;
    }
    // Local metadata images only; arbitrary files from catalog data are never opened.
    public static byte[] ReadImage(string uri)
    {
        var parsed=new Uri(uri);if(!parsed.IsFile)throw new InvalidDataException("Local image expected");
        string path=parsed.LocalPath.Replace('\\','/');
        string name=Path.GetFileName(path);
        if(name!="icon0.png"&&name!="pic0.png"&&name!="pic1.png")throw new InvalidDataException("Installed artwork name");
        if(!Regex.IsMatch(path,"/(?:app|appmeta|patch)/(?:external/)?(?:PPSA|CUSA)[0-9]{5}/(?:sce_sys/)?(?:icon0|pic0|pic1)\\.png$"))throw new InvalidDataException("Installed artwork path");
        using(var file=new FileStream(parsed.LocalPath,FileMode.Open,FileAccess.Read,FileShare.ReadWrite)){
            if(file.Length>16*1024*1024)throw new InvalidDataException("Installed artwork size");
            var bytes=new byte[(int)file.Length];int at=0,n;
            while(at<bytes.Length&&(n=file.Read(bytes,at,bytes.Length-at))>0)at+=n;
            if(at!=bytes.Length)throw new EndOfStreamException();return bytes;
        }
    }
}

