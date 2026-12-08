using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using Newtonsoft.Json.Linq;

namespace SaveToolManager.Platform
{
    public sealed class TrophyRestorePlan
    {
        public sealed class Item { public string set,target,beforeHash,afterHash,catalog,catalogHash; public byte[] before,after; }
        public TrophyPackage package;
        public int user,currentEarned,earned,total;
        public ulong account;
        public Item[] items;
        public string Fingerprint=>user+":"+account+":"+package.manifestHash+":"+string.Join("|",items.Select(i=>i.set+":"+i.beforeHash+":"+i.afterHash));
    }
    public static class ConsoleTrophyRestore
    {
        static int busy;
        static IOException Error(string code)=>new IOException(code);
        internal static string Target(string root,int user,string set)=>ConsoleCatalog.At(root,"/user/home/"+user.ToString("x8")+"/trophy2/nobackup/data/"+set+"/TRPTITLE.DAT");
        static string JournalRoot(string root,int user)=>ConsoleCatalog.At(root,"/data/SaveToolManager/trophies/recovery/"+user.ToString("x8"));
        static void Write(string root,string path,byte[] data){ConsoleBackup.NoLinks(root,path);using(var f=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None)){f.Write(data,0,data.Length);f.Flush(true);}if(ConsoleTrophyPackage.Hash(File.ReadAllBytes(path))!=ConsoleTrophyPackage.Hash(data))throw Error("backup_verification_failed");}
        static void Mark(string root,string folder,string name){string path=Path.Combine(folder,name);if(!File.Exists(path))Write(root,path,Encoding.ASCII.GetBytes(name));}
        static string Digest(string path,Action guard)=>ConsoleBackup.Hash(path,new FileInfo(path).Length,guard,null);
        public static TrophyRestorePlan Prepare(string root,string title,int user,ulong account,TrophyPackage selected,IEnumerable<string> metadataDirectories,Func<int,BackupDevice> probe,CancellationToken cancel,Action guardUser)
        {
            if(user<=0||user==255||selected==null||selected.title!=title)throw Error("trophy_restore_package");
            Action guard=()=>{cancel.ThrowIfCancellationRequested();guardUser();var volume=probe(selected.deviceIndex);if(volume==null||volume.identity!=selected.deviceIdentity)throw Error("backup_device_changed");};
            guard();var console=probe(0);if(console==null)throw Error("backup_device_changed");if(console.freeBytes>=0&&console.freeBytes<selected.sets.Length*12L*1024*1024+16*1024*1024)throw Error("backup_no_space");var device=probe(selected.deviceIndex);var current=ConsoleTrophyPackage.Inspect(root,title,selected.path,device);
            if(current.manifestHash!=selected.manifestHash||current.stamp!=selected.stamp)throw Error("backup_source_changed");
            var bindings=ConsoleCatalog.ReadBindings(metadataDirectories);if(!bindings.SequenceEqual(selected.sets))throw Error("trophy_restore_catalog");
            var plan=new TrophyRestorePlan{package=selected,user=user,account=account};var items=new List<TrophyRestorePlan.Item>();
            ConsoleTrophyBackup.Log(root,title,"restore-validating source="+selected.Source);
            using(var file=File.OpenRead(selected.path))using(var zip=new ZipArchive(file,ZipArchiveMode.Read)){
                byte[] header;var manifest=ConsoleTrophyPackage.Manifest(zip,title,out header);if(ConsoleTrophyPackage.Hash(header)!=selected.manifestHash)throw Error("backup_source_changed");
                foreach(var entry in (JArray)manifest["files"]){guard();using(var stream=zip.GetEntry((string)entry["path"]).Open())if(ConsoleBackup.CopyShareStream(stream,null,(long)entry["bytes"],guard,null)!=(string)entry["sha256"])throw Error("backup_verification_failed");}
                foreach(string set in selected.sets){
                    guard();string target=Target(root,user,set),catalog=ConsoleCatalog.At(root,"/user/trophy2/nobackup/conf/"+set+"/TROPHY.UCP");ConsoleBackup.NoLinks(root,target);ConsoleBackup.NoLinks(root,catalog);
                    if(!File.Exists(target))throw Error("trophy_restore_registration");
                    var cat=((JArray)manifest["files"]).Single(f=>(string)f["path"]=="sets/"+set+"/TROPHY.UCP");
                    if(!File.Exists(catalog)||new FileInfo(catalog).Length!=(long)cat["bytes"]||Digest(catalog,guard)!=(string)cat["sha256"])throw Error("trophy_restore_catalog");
                    byte[] source=ConsoleTrophyPackage.ReadEntry(zip.GetEntry("sets/"+set+"/TRPTITLE.DAT"),4*1024*1024),before=ConsoleCatalog.ReadBounded(target,4*1024*1024);
                    var originalLayout=ConsoleTrophyProgress.Read(source,set,selected.sourceUser);var targetLayout=ConsoleTrophyProgress.Read(before,set,user);
                    if(originalLayout.schema!=targetLayout.schema||originalLayout.catalogIdentity!=targetLayout.catalogIdentity||source.Length!=before.Length)throw Error("trophy_restore_layout");
                    HashSet<int> ids,localIds;var earned=SaveToolTrophyArchive.Progress(source,set,selected.sourceUser,out ids);var local=SaveToolTrophyArchive.Progress(before,set,user,out localIds);
                    using(var ucp=new SaveToolTrophyArchive(catalog)){if(!ids.SetEquals(((JArray)ucp.Metadata(set,"en-US")["trophies"]).Select(t=>(int)t["id"]))||!ids.SetEquals(localIds))throw Error("trophy_restore_catalog");}
                    var info=((JArray)manifest["sets"]).Single(s=>(string)s["npwr"]==set);
                    if((int)info["total"]!=ids.Count||(int)info["earned"]!=earned.Count||(string)info["accountId"]!=originalLayout.account.ToString("X16"))throw Error("trophy_restore_package");
                    var after=ConsoleTrophyProgress.Adapt(source,set,selected.sourceUser,user,account);
                    items.Add(new TrophyRestorePlan.Item{set=set,target=target,before=before,after=after,beforeHash=ConsoleTrophyPackage.Hash(before),afterHash=ConsoleTrophyPackage.Hash(after),catalog=catalog,catalogHash=(string)cat["sha256"]});
                    plan.currentEarned+=local.Count;plan.earned+=earned.Count;plan.total+=ids.Count;
                }
            }
            guard();if(ConsoleBackup.Stamp(selected.path)!=selected.stamp)throw Error("backup_source_changed");plan.items=items.ToArray();return plan;
        }
        static void Stable(string root,TrophyRestorePlan plan,Action guard)
        {
            foreach(var item in plan.items){guard();ConsoleBackup.NoLinks(root,item.target);ConsoleBackup.NoLinks(root,item.catalog);
                if(!File.Exists(item.target)||Digest(item.target,guard)!=item.beforeHash)throw Error("trophy_restore_target_changed");
                if(!File.Exists(item.catalog)||Digest(item.catalog,guard)!=item.catalogHash)throw Error("trophy_restore_catalog");}
        }
        public static string Apply(string root,TrophyRestorePlan plan,Action guardUser,CancellationToken cancel,Func<string,string,int> replace,Action<long,long> progress=null)
        {
            if(Interlocked.CompareExchange(ref busy,1,0)!=0)throw Error("backup_busy");string journal=null;bool committing=false;
            Action guard=()=>{cancel.ThrowIfCancellationRequested();guardUser();};
            try{
                guard();Recover(root,plan.user,replace,guardUser);Stable(root,plan,guard);
                string token=Guid.NewGuid().ToString("N");journal=Path.Combine(JournalRoot(root,plan.user),token);ConsoleBackup.NoLinks(root,journal);Directory.CreateDirectory(journal);
                var entries=new JArray();foreach(var item in plan.items){
                    guard();Write(root,Path.Combine(journal,item.set+".dat"),item.before);
                    entries.Add(new JObject{["set"]=item.set,["beforeHash"]=item.beforeHash,["afterHash"]=item.afterHash,["bytes"]=item.before.Length});
                }
                Write(root,Path.Combine(journal,"journal.json"),Encoding.UTF8.GetBytes(new JObject{["version"]=1,["user"]=plan.user,["title"]=plan.package.title,["items"]=entries}.ToString()));
                ConsoleTrophyBackup.Log(root,plan.package.title,"restore-safety-copy "+token);progress?.Invoke(20,100);
                foreach(var item in plan.items){guard();string stage=Path.Combine(Path.GetDirectoryName(item.target),".stm-restore-trophy-"+token);Write(root,stage,item.after);}
                Stable(root,plan,guard);guard();Mark(root,journal,"committing");committing=true;
                for(int i=0;i<plan.items.Length;i++){
                    var item=plan.items[i];guard();if(Digest(item.target,guard)!=item.beforeHash)throw Error("trophy_restore_target_changed");
                    int rc=replace(Path.Combine(Path.GetDirectoryName(item.target),".stm-restore-trophy-"+token),item.target);
                    ConsoleTrophyBackup.Log(root,plan.package.title,"restore-commit set="+item.set+" rc="+rc);
                    if(rc!=0)throw Error("trophy_restore_commit_"+rc);
                    if(Digest(item.target,()=>{})!=item.afterHash)throw Error("backup_verification_failed");progress?.Invoke(20+70*(i+1)/plan.items.Length,100);
                }
                guard();foreach(var item in plan.items)if(Digest(item.target,guard)!=item.afterHash)throw Error("backup_verification_failed");
                Mark(root,journal,"complete");progress?.Invoke(100,100);ConsoleTrophyBackup.Log(root,plan.package.title,"restore-complete verified sets="+plan.items.Length+" earned="+plan.earned+" recovery="+token);return journal;
            }catch(Exception e){
                ConsoleTrophyBackup.Log(root,plan.package.title,"restore-failed "+e.GetType().Name+" "+e.Message);
                if(journal!=null&&committing){try{RecoverOne(root,plan.user,journal,replace);ConsoleTrophyBackup.Log(root,plan.package.title,"restore-rollback-complete");}catch(Exception rollback){ConsoleTrophyBackup.Log(root,plan.package.title,"restore-rollback-pending "+rollback.Message);throw Error("trophy_restore_recovery_required");}}
                throw;
            }finally{
                if(journal!=null){string token=Path.GetFileName(journal);foreach(var item in plan.items){string stage=Path.Combine(Path.GetDirectoryName(item.target),".stm-restore-trophy-"+token);try{ConsoleBackup.NoLinks(root,stage);if(File.Exists(stage))File.Delete(stage);}catch(IOException){}catch(UnauthorizedAccessException){}}}
                Interlocked.Exchange(ref busy,0);
            }
        }
        public static void Recover(string root,int user,Func<string,string,int> replace,Action guard)
        {
            if(user<=0||user==255)return;string parent=JournalRoot(root,user);ConsoleBackup.NoLinks(root,parent);if(!Directory.Exists(parent))return;
            foreach(string folder in Directory.EnumerateDirectories(parent)){guard();ConsoleBackup.NoLinks(root,folder);if(File.Exists(Path.Combine(folder,"complete"))||File.Exists(Path.Combine(folder,"rolled-back")))continue;RecoverOne(root,user,folder,replace);}
        }
        static void RecoverOne(string root,int user,string folder,Func<string,string,int> replace)
        {
            string token=Path.GetFileName(folder);Guid guid;if(token.Length!=32||!Guid.TryParseExact(token,"N",out guid))throw Error("trophy_restore_recovery_required");
            string manifest=Path.Combine(folder,"journal.json");ConsoleBackup.NoLinks(root,manifest);if(!File.Exists(manifest))return;
            var m=JObject.Parse(Encoding.UTF8.GetString(ConsoleCatalog.ReadBounded(manifest,1024*1024)));var entries=m["items"] as JArray;
            if((int?)m["version"]!=1||(int?)m["user"]!=user||entries==null||entries.Count<1||entries.Count>32||entries.Select(e=>(string)e["set"]).Distinct().Count()!=entries.Count)throw Error("trophy_restore_recovery_required");
            if(!File.Exists(Path.Combine(folder,"committing"))){
                foreach(var entry in entries){string set=(string)entry["set"];if(!SaveToolTrophyArchive.ValidSet(set))throw Error("trophy_restore_recovery_required");
                    string stage=Path.Combine(Path.GetDirectoryName(Target(root,user,set)),".stm-restore-trophy-"+token);ConsoleBackup.NoLinks(root,stage);if(File.Exists(stage))File.Delete(stage);}
                Mark(root,folder,"rolled-back");return;
            }
            var prepared=new List<Tuple<string,byte[],string,string>>();
            foreach(var entry in entries){
                string set=(string)entry["set"];if(!SaveToolTrophyArchive.ValidSet(set))throw Error("trophy_restore_recovery_required");
                string backup=Path.Combine(folder,set+".dat"),target=Target(root,user,set);ConsoleBackup.NoLinks(root,backup);ConsoleBackup.NoLinks(root,target);
                var bytes=ConsoleCatalog.ReadBounded(backup,4*1024*1024);string oldHash=(string)entry["beforeHash"],newHash=(string)entry["afterHash"];
                if(bytes.Length!=(int)entry["bytes"]||ConsoleTrophyPackage.Hash(bytes)!=oldHash||!File.Exists(target))throw Error("trophy_restore_recovery_required");
                ConsoleTrophyProgress.Read(bytes,set,user);string current=Digest(target,()=>{});
                if(current!=oldHash&&current!=newHash)throw Error("trophy_restore_recovery_required");prepared.Add(Tuple.Create(target,bytes,oldHash,current));
            }
            // Validate the entire journal before rolling back any set. Rollback is not cancellable.
            foreach(var item in prepared){
                string stage=Path.Combine(Path.GetDirectoryName(item.Item1),".stm-restore-trophy-"+token);ConsoleBackup.NoLinks(root,stage);if(File.Exists(stage))File.Delete(stage);
                if(item.Item4!=item.Item3){Write(root,stage,item.Item2);if(replace(stage,item.Item1)!=0||Digest(item.Item1,()=>{})!=item.Item3)throw Error("trophy_restore_recovery_required");}
            }
            Mark(root,folder,"rolled-back");ConsoleTrophyBackup.Log(root,(string)m["title"],"recovery-complete "+token);
        }
    }
}
