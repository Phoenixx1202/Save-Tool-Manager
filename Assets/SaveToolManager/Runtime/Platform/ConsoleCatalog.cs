using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Newtonsoft.Json.Linq;

namespace SaveToolManager.Platform
{
    // Console reads are isolated from Unity objects and run on a worker.
    public sealed class ConsoleCatalog
    {
        public PreviewGame[] games=new PreviewGame[0];
        public string error;
        public int metadataFailures, progressUnknown;
        public bool available;
        public ConsoleSaveSnapshot saves;
        public static string At(string root,string path) { return Path.Combine(root,path.TrimStart('/').Replace('/',Path.DirectorySeparatorChar)); }
        public static string[] MetadataDirectories(string root,string location,string id)
        {
            return new[]{At(root,"/user/patch/"+id+"/sce_sys"),Path.Combine(location,"sce_sys"),At(root,"/system_data/priv/appmeta/"+id),At(root,"/system_data/priv/appmeta/external/"+id),At(root,"/user/appmeta/"+id),At(root,"/user/appmeta/external/"+id),location};
        }
        public static byte[] ReadBounded(string path,int max)
        {
            using(var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite)){
                if(file.Length<1||file.Length>max)throw new InvalidDataException("file_size");
                return SaveToolTrophyArchive.Exact(file,(int)file.Length);
            }
        }
        public static string[] ReadBindings(IEnumerable<string> directories)
        {
            var sets=new HashSet<string>(StringComparer.Ordinal);
            foreach(string directory in directories)foreach(string relative in new[]{"trophy2/npbind.dat","npbind.dat"}){
                string file=Path.Combine(directory,relative);
                if(!File.Exists(file))continue;
                var bytes=ReadBounded(file,1024*1024);
                for(int i=0;i+12<=bytes.Length;i++)if(bytes[i]=='N'){
                    string set=Encoding.ASCII.GetString(bytes,i,12);
                    if(SaveToolTrophyArchive.ValidSet(set))sets.Add(set);
                }
            }
            if(sets.Count>32)throw new InvalidDataException("trophy_set_limit");
            return sets.OrderBy(s=>s,StringComparer.Ordinal).ToArray();
        }
        public static ConsoleCatalog Read(string root,int user,string language,CancellationToken cancel)
        {
            cancel.ThrowIfCancellationRequested();
            var source=SaveToolInstalledReader.Read(root,user,language,true,true);
            var result=new ConsoleCatalog{available=source.available,error=source.error??source.activityError??source.playtimeError};
            var games=new List<PreviewGame>();
            foreach(var installed in source.titles){
                cancel.ThrowIfCancellationRequested();
                if(installed.id==ConsolePlatform.TitleId)continue;
                var game=new PreviewGame{id=installed.id,slug=installed.id,title=installed.title,platform=SaveToolInstalledReader.IsPs4Title(installed.id)?"PS4":"PS5",type="application",version=installed.version??"—",bytes=installed.bytes>0?installed.bytes:-1,
                    description="",storage=installed.location.Replace('\\','/').Contains("/mnt/ext")?"Armazenamento externo":"Armazenamento do console",
                    hours=installed.playedSeconds<0?-1:(int)(installed.playedSeconds/3600),playedSeconds=installed.playedSeconds,playtimeFromSessions=installed.playtimeFromSessions,lastPlayed=installed.lastPlayed??"—",saveCount=0,
                    coverPath=installed.cover,backgroundPath=installed.hero,installationPath=installed.location,trophySupport=PreviewFeatureSupport.Unknown,saveSupport=PreviewFeatureSupport.Unknown};
                try{
                    var directories=MetadataDirectories(root,installed.location,game.id);
                    var sets=game.platform=="PS4"?new string[0]:ReadBindings(directories);
                    // No bindings is unknown, never proof that an application has no trophies.
                    if(sets.Length>0){
                        game.type="game";game.trophySupport=PreviewFeatureSupport.Supported;
                        var trophies=new List<ConsoleTrophy>();bool known=user>0&&user!=255;
                        foreach(string set in sets){
                            cancel.ThrowIfCancellationRequested();
                            using(var archive=new SaveToolTrophyArchive(At(root,"/user/trophy2/nobackup/conf/"+set+"/TROPHY.UCP"))){
                                var meta=archive.Metadata(set,language);var rows=(JArray)meta["trophies"];
                                var unlocked=new Dictionary<int,long>();bool setKnown=false;
                                if(known)try{
                                    HashSet<int> ids;var bytes=ReadBounded(At(root,"/user/home/"+user.ToString("x8")+"/trophy2/nobackup/data/"+set+"/TRPTITLE.DAT"),4*1024*1024);
                                    unlocked=SaveToolTrophyArchive.Progress(bytes,set,user,out ids);
                                    setKnown=ids.SetEquals(rows.Select(t=>(int)t["id"]));
                                }catch(Exception ex) when(Recoverable(ex)){setKnown=false;}
                                foreach(JObject row in rows){
                                    long stamp;bool earned=setKnown&&unlocked.TryGetValue((int)row["id"],out stamp);
                                    string grade=(string)row["grade"];
                                    trophies.Add(new ConsoleTrophy{set=set,id=(int)row["id"],name=(string)row["name"],detail=(string)row["detail"],
                                        grade=grade=="platinum"?0:grade=="gold"?1:grade=="silver"?2:3,hidden=(bool)row["hidden"],earned=earned});
                                }
                                known&=setKnown;
                            }
                        }
                        game.trophies=trophies.ToArray();game.total=trophies.Count;game.progressKnown=known;
                        game.earned=known?trophies.Count(t=>t.earned):0;
                        if(!known)result.progressUnknown++;
                    }
                }catch(Exception ex) when(Recoverable(ex)){
                    result.metadataFailures++;game.progressKnown=false;game.trophyError=ex.GetType().Name;
                    // Keep the installed title even when a trophy archive is unavailable.
                }
                games.Add(game);
            }
            result.saves=ConsoleSaves.Read(root,user,games.Select(g=>g.id),cancel);
            AddPs4SaveTitles(games,result.saves);
            foreach(var game in games){
                game.saveSlots=result.saves.titles.TryGetValue(game.id,out var slots)?slots:new PreviewSlot[0];
                game.saveCount=game.saveSlots.Length;game.saveBytes=game.saveSlots.Sum(s=>s.bytes);
                game.savesScanned=result.saves.complete;
                if(game.saveCount>0)game.saveSupport=PreviewFeatureSupport.Supported;
            }
            result.games=games.OrderByDescending(g=>g.lastPlayed=="—"?"":g.lastPlayed,StringComparer.Ordinal).ThenBy(g=>g.title,StringComparer.OrdinalIgnoreCase).ToArray();
            return result;
        }
        public static void AddPs4SaveTitles(List<PreviewGame> games,ConsoleSaveSnapshot saves)
        {
            foreach(var entry in saves.titles)if(SaveToolInstalledReader.IsPs4Title(entry.Key)&&entry.Value.Length>0&&!games.Any(g=>g.id==entry.Key))
                games.Add(new PreviewGame{id=entry.Key,slug=entry.Key,title=entry.Key,platform="PS4",type="game",importOnly=true,saveSupport=PreviewFeatureSupport.Supported,saveSlots=entry.Value,saveCount=entry.Value.Length,savesScanned=saves.complete});
        }
        static bool Recoverable(Exception e){return e is InvalidDataException||e is IOException||e is UnauthorizedAccessException||e is ArgumentException||e is OverflowException||e is InvalidCastException||e is Newtonsoft.Json.JsonException;}
    }
    [Serializable] public sealed class ConsoleTrophy {public string set,name,detail;public int id,grade;public bool hidden,earned;}
}
