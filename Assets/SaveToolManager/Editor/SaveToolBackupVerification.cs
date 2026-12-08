using System;
using System.IO;
using System.Linq;
using System.Threading;
using Newtonsoft.Json.Linq;
using SaveToolManager.Platform;

namespace SaveToolManager.Editor
{
    public static class SaveToolBackupVerification
    {
        static void Put(string path,byte[] data){Directory.CreateDirectory(Path.GetDirectoryName(path));File.WriteAllBytes(path,data);}
        public static void Run(Action<bool,string> check)
        {
            string root=Path.GetFullPath("Temp/SaveToolBackupTests/"+Guid.NewGuid().ToString("N"));
            var sample=SaveToolSaveVerification.VerifiedSlots[0];byte[] original=File.ReadAllBytes(sample.imagePath);
            string source=ConsoleCatalog.At(root,"/user/home/00001234/savedata_prospero/PPSA12345/sdimg_save00");Put(source,original);
            Put(ConsoleCatalog.At(root,"/user/home/00001234/savedata_prospero_meta/user/PPSA12345/save00_icon0.png"),new byte[]{1,2,3});
            Put(ConsoleCatalog.At(root,"/user/home/00001234/savedata_prospero_meta/user/PPSA12345/sce_bu_save00.sfo"),SaveToolRecoveryVerification.Sfo());
            var slot=new PreviewSlot{directoryName="save00",saveTitleId="PPSA12345",imagePath=source,owner=0x1234,bytes=original.Length,name="Capítulo 1",updated="2026-12-01T12:00:00Z",kind="Save do PS5"};
            var console=new BackupDevice{index=0,identity=10,path=ConsoleBackup.DevicePath(0),freeBytes=100000000};
            var usb=new BackupDevice{index=1,identity=20,path=ConsoleBackup.DevicePath(1),freeBytes=100000000};
            Directory.CreateDirectory(ConsoleCatalog.At(root,console.path));Directory.CreateDirectory(ConsoleCatalog.At(root,usb.path));
            BackupDevice connected=usb;Func<int,BackupDevice> probe=i=>i==0?console:i==1?connected:null;
            Func<BackupDevice,BackupResult> create=device=>ConsoleBackup.Create(root,"PPSA12345",slot,device,probe,CancellationToken.None);
            var a=create(console);var b=create(usb);var c=create(console);
            check(a.directory!=c.directory&&Directory.Exists(a.directory)&&Directory.Exists(c.directory),"Backup: repeated backups create independent directories without overwriting");
            check(File.ReadAllBytes(Path.Combine(a.directory,"save.img")).SequenceEqual(original)&&File.ReadAllBytes(source).SequenceEqual(original),"Backup: exact encrypted copy and unchanged original save");
            var m=JObject.Parse(b.manifest);
            check((string)m["source"]=="USB 1"&&(int)m["userId"]==0x1234&&(string)m["directoryName"]=="save00"&&((JArray)m["files"]).Count==3,"Backup: durable manifest identifies user, title, slot, destination and optional metadata");
            using(var sha=System.Security.Cryptography.SHA256.Create())check((string)m["files"][0]["sha256"]==BitConverter.ToString(sha.ComputeHash(original)).Replace("-","").ToLowerInvariant(),"Backup: manifest SHA-256 matches original image");
            var listed=ConsoleBackup.List(root,slot.owner,"PPSA12345",new[]{console,usb},CancellationToken.None);
            check(listed.Length==3&&listed.Count(x=>x.source=="Console")==2&&listed.Count(x=>x.source=="USB 1")==1,"Backup: persisted console/USB copies are listed after rescanning");
            check(ConsoleBackup.List(root,slot.owner+1,"PPSA12345",new[]{console,usb},CancellationToken.None).Length==0,"Backup: listing isolates profiles");
            Action<Action,string> fails=(action,code)=>{bool failed=false;try{action();}catch(IOException e){failed=code==null||e.Message==code;}check(failed,"Backup rejects "+code);};
            connected=null;fails(()=>create(usb),"backup_device_changed");connected=usb;
            console.freeBytes=0;fails(()=>create(console),"backup_no_space");console.freeBytes=100000000;
            var invalid=new PreviewSlot{directoryName="../escape",saveTitleId=slot.saveTitleId,owner=slot.owner,imagePath=source};
            fails(()=>ConsoleBackup.Create(root,"PPSA12345",invalid,console,probe,CancellationToken.None),"backup_invalid_selection");
            string originalPath=slot.imagePath;slot.imagePath=Path.Combine(root,"other-save");fails(()=>create(console),"backup_invalid_source");slot.imagePath=originalPath;
            using(var cancel=new CancellationTokenSource()){
                bool canceled=false;try{ConsoleBackup.Create(root,"PPSA12345",slot,console,probe,cancel.Token,(done,total)=>cancel.Cancel());}catch(OperationCanceledException){canceled=true;}
                check(canceled&&ConsoleBackup.List(root,slot.owner,"PPSA12345",new[]{console,usb},CancellationToken.None).Length==3,"Backup: cancellation never publishes a complete backup");
                string parent=Path.GetDirectoryName(a.directory);check(!Directory.GetDirectories(parent).Any(p=>Path.GetFileName(p).StartsWith(".")),"Backup: canceled partial files are removed on the same volume");
            }
            bool changed=false;
            fails(()=>ConsoleBackup.Create(root,"PPSA12345",slot,console,probe,CancellationToken.None,(done,total)=>{
                if(!changed&&done>=original.Length*2){changed=true;var data=(byte[])original.Clone();data[data.Length-1]^=1;File.WriteAllBytes(source,data);}
            }),"backup_source_changed");Put(source,original);
            bool duplicateBlocked=false;
            ConsoleBackup.Create(root,"PPSA12345",slot,console,probe,CancellationToken.None,(done,total)=>{
                if(duplicateBlocked)return;try{create(console);}catch(IOException e){duplicateBlocked=e.Message=="backup_busy";}
            });check(duplicateBlocked,"Backup: concurrent/double submission is blocked");
            fails(()=>ConsoleBackup.Create(root,"PPSA12345",slot,usb,probe,CancellationToken.None,(done,total)=>connected=new BackupDevice{index=1,identity=99,path=usb.path}),"backup_device_changed");
            connected=usb;
            check(ConsoleBackup.List(root,slot.owner,"PPSA12345",new[]{usb},CancellationToken.None).Length==1,"Backup: unplugged/replaced USB leaves partial copies invisible");
            var bad=JObject.Parse(File.ReadAllText(Path.Combine(a.directory,"backup.json")));bad["files"][0]["file"]="../outside";File.WriteAllText(Path.Combine(a.directory,"backup.json"),bad.ToString());
            check(ConsoleBackup.List(root,slot.owner,"PPSA12345",new[]{console},CancellationToken.None).Length==2,"Backup: malformed/path-escaping manifests are not listed");
            check(File.ReadAllBytes(source).SequenceEqual(original)&&File.ReadAllBytes(Path.Combine(b.directory,"save.img")).SequenceEqual(original),"Backup failures preserve the source and previous backups");
            check(ConsoleBackup.Probe(0)==null&&ConsoleBackup.Probe(1)==null,"Backup: Editor never invents real connected console/USB devices");
        }
    }
}
