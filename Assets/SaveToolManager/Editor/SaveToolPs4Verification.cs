using System;
using System.IO;
using System.Linq;
using System.Threading;
using Newtonsoft.Json.Linq;
using SaveToolManager.Platform;

namespace SaveToolManager.Editor
{
    public static class SaveToolPs4Verification
    {
        static void Put(string path,byte[] data){Directory.CreateDirectory(Path.GetDirectoryName(path));File.WriteAllBytes(path,data);}
        static byte[] Image(int version=1){var b=new byte[131072];Buffer.BlockCopy(BitConverter.GetBytes((ulong)version),0,b,0,8);Buffer.BlockCopy(BitConverter.GetBytes(20130315UL),0,b,8,8);Buffer.BlockCopy(BitConverter.GetBytes(65536),0,b,32,4);Buffer.BlockCopy(BitConverter.GetBytes(2UL),0,b,56,8);return b;}
        static byte[] Key(){var b=new byte[96];System.Text.Encoding.ASCII.GetBytes("pfsSKKey").CopyTo(b,0);return b;}
        public static void Run(Action<bool,string> check)
        {
            string root=Path.GetFullPath("Temp/SaveToolPs4/"+Guid.NewGuid().ToString("N"));
            string home=Path.Combine(root,"user/home/00001234/savedata"),db=Path.Combine(root,"system_data/savedata/00001234/db/user/savedata.db");
            Put(db,File.ReadAllBytes("Tools/Tests/Fixtures/ps4-saves.db"));
            Action<string,string,int> pair=(title,slot,version)=>{Put(Path.Combine(home,title,"sdimg_"+slot),Image(version));Put(Path.Combine(home,title,slot+".bin"),Key());};
            pair("CUSA12345","alpha",1);pair("CUSA12345","foreign",1);pair("CUSA12345","sce_bu_alpha",1);pair("CUSA33333","region",1);
            var snapshot=ConsoleSaves.Read(root,0x1234,new[]{"CUSA12345"},CancellationToken.None);
            var slots=snapshot.titles["CUSA12345"];
            check(slots.Length==2&&slots.Any(s=>s.name=="Capítulo PS4")&&slots.Any(s=>s.directoryName=="region"),"PS4: image/key pairs, user metadata and regional game mapping; foreign/system backup rows excluded");
            var slot=slots.Single(s=>s.directoryName=="alpha");
            check(slot.owner==0x1234&&slot.bytes==131072&&slot.kind=="Save do PS4","PS4: real image size, owner and platform label");
            long size;
            check(!ConsoleSaves.IsPs5Image(slot.imagePath,out size)&&ConsoleSaves.IsPs4Image(slot.imagePath,out size),"PS4: PFS version 1 never accepted as PS5");
            pair("CUSA12345","wrongVersion",2);Put(Path.Combine(home,"CUSA12345/sdimg_noKey"),Image());
            pair("CUSA12345","badKey",1);Put(Path.Combine(home,"CUSA12345/badKey.bin"),new byte[96]);
            snapshot=ConsoleSaves.Read(root,0x1234,new[]{"CUSA12345"},CancellationToken.None);
            check(snapshot.titles["CUSA12345"].Length==2&&!snapshot.complete&&snapshot.rejected>=3,"PS4: missing/wrong key and PS5 container rejected without hiding valid slots");
            var absent=ConsoleSaves.Read(root,0x5678,new[]{"CUSA12345"},CancellationToken.None);
            check(!absent.titles.ContainsKey("CUSA12345")||absent.titles["CUSA12345"].Length==0,"PS4: active user isolation");
            var original=File.ReadAllBytes(slot.imagePath);string keyPath=Path.Combine(home,"CUSA12345/alpha.bin");var originalKey=File.ReadAllBytes(keyPath);
            var console=new BackupDevice{index=0,path=ConsoleBackup.DevicePath(0),identity=10,freeBytes=999999999};
            var usb=new BackupDevice{index=1,path=ConsoleBackup.DevicePath(1),identity=20,freeBytes=999999999};
            Directory.CreateDirectory(Path.Combine(root,console.path.TrimStart('/')));Directory.CreateDirectory(Path.Combine(root,usb.path.TrimStart('/')));
            Func<int,BackupDevice> probe=i=>i==0?console:i==1?usb:null;
            var a=ConsoleBackup.Create(root,"CUSA12345",slot,console,probe,CancellationToken.None);
            var b=ConsoleBackup.Create(root,"CUSA12345",slot,usb,probe,CancellationToken.None);
            var manifest=JObject.Parse(a.manifest);
            check((string)manifest["platform"]=="PS4"&&(int)manifest["version"]==2&&(string)manifest["originalKeyFileName"]=="alpha.bin"&&a.bytes==131168,"PS4: versioned manifest records required key and complete backup size");
            check(File.ReadAllBytes(Path.Combine(a.directory,"save.img")).SequenceEqual(original)&&File.ReadAllBytes(Path.Combine(b.directory,"key.bin")).SequenceEqual(originalKey),"PS4: Console and USB copy exact encrypted image and sealed key");
            var copies=ConsoleBackup.List(root,0x1234,"CUSA12345",new[]{console,usb},CancellationToken.None);
            check(copies.Length==2&&copies.Any(c=>c.source=="Console")&&copies.Any(c=>c.source=="USB 1")&&copies.All(c=>!c.recoveryMetadataAvailable),"PS4: persisted backup list identifies both devices without enabling recovery");
            check(ConsoleBackup.List(root,0x5678,"CUSA12345",new[]{console,usb},CancellationToken.None).Length==0&&ConsoleBackup.ExternalList(root,0x5678,"CUSA12345",new[]{console,usb},CancellationToken.None).Count(c=>c.manifestHash!=null)==2,"PS4: foreign backups require import while own backup listing remains isolated");
            File.Delete(Path.Combine(a.directory,"key.bin"));
            check(ConsoleBackup.List(root,0x1234,"CUSA12345",new[]{console,usb},CancellationToken.None).Length==1,"PS4: incomplete backup cannot appear as usable pair");
            File.Delete(keyPath);bool rejected=false;try{ConsoleBackup.Create(root,"CUSA12345",slot,console,probe,CancellationToken.None);}catch(IOException){rejected=true;}
            check(rejected,"PS4: key removed before backup prevents publication");Put(keyPath,originalKey);
            bool changed=false;rejected=false;
            try{ConsoleBackup.Create(root,"CUSA12345",slot,console,probe,CancellationToken.None,(done,total)=>{if(!changed){changed=true;var k=Key();k[20]=1;File.WriteAllBytes(keyPath,k);File.SetLastWriteTimeUtc(keyPath,DateTime.UtcNow.AddMinutes(1));}});}catch(IOException){rejected=true;}
            check(rejected&&!Directory.GetDirectories(Path.GetDirectoryName(a.directory)).Any(d=>d.EndsWith(".partial")),"PS4: concurrent key change rejects backup and cleans only partial output");Put(keyPath,originalKey);
            using(var cancel=new CancellationTokenSource()){
                bool cancelled=false;try{ConsoleBackup.Create(root,"CUSA12345",slot,console,probe,cancel.Token,(done,total)=>cancel.Cancel());}catch(OperationCanceledException){cancelled=true;}
                check(cancelled,"PS4: cancellation during copy never publishes a backup");
            }
            bool restoreBlocked=false;try{ConsoleBackup.Restore(root,"PPSA12345",slot,copies[0],probe,CancellationToken.None,()=>{},(x,y)=>throw new Exception("must not write"));}catch(IOException){restoreBlocked=true;}
            check(restoreBlocked,"PS4: restore backend rejects cross-platform selection before replacement");
            check(File.ReadAllBytes(slot.imagePath).SequenceEqual(original)&&File.ReadAllBytes(keyPath).SequenceEqual(originalKey),"PS4: source pair preserved after backup, cancellation and rejected restore");
            var inventory=ConsoleBackup.AttachInventory(root,0x1234,new PreviewGame[0],new[]{usb},CancellationToken.None);
            check(inventory.Any(g=>g.id=="CUSA12345"&&g.platform=="PS4"&&g.backupCount==1&&g.saveSlots[0].backupOnly),"PS4: own backups remain discoverable without installed game or local slot");
            Put(Path.Combine(root,"user/app/CUSA12345/app.pkg"),new byte[]{1});
            var catalog=ConsoleCatalog.Read(root,0x1234,"en-US",CancellationToken.None);
            check(catalog.games.Any(g=>g.id=="CUSA12345"&&g.platform=="PS4"&&g.HasSaves&&!g.HasTrophies),"PS4: catalog carries real saves without inventing trophy support");
            // Optional hardware sample is local evidence only, never included in distributed tests.
            string real="Artifacts/ConsoleIntegration/PS4/fixture";
            if(File.Exists(real+"/sdimg_autoSaveData"))check(ConsoleSaves.IsPs4Image(real+"/sdimg_autoSaveData",out size)&&size==10485760&&ConsoleSaves.IsPs4Key(real+"/autoSaveData.bin"),"PS4: real read-only console sample recognized");
        }
    }
}
