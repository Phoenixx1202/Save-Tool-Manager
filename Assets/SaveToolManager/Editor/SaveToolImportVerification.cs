using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using SaveToolManager.Platform;

namespace SaveToolManager.Editor
{
    public static class SaveToolImportVerification
    {
        public static void Run(Action<bool,string> check){
            byte[] sfo=SaveToolRecoveryVerification.Sfo();var metadata=new ExternalSaveMetadata(sfo);
            metadata.Validate("PPSA12345","PPSA12345","save00");byte[] patched=metadata.ForUser(0x5678,987654);
            var row=ConsoleBackup.RecoveryMetadata(patched,new PreviewSlot{owner=0x5678,saveTitleId="PPSA12345",directoryName="save00"},"PPSA12345","db");
            check(row.account==987654&&row.user==0x5678&&!patched.SequenceEqual(sfo),"Import: account and indexed USER_ID patched in a copy");
            check(new ExternalSaveMetadata(patched).Text("DETAIL")==metadata.Text("DETAIL")&&sfo.SequenceEqual(SaveToolRecoveryVerification.Sfo()),"Import: metadata and input bytes preserved");
            var paramsSource=SaveToolRecoveryVerification.Sfo(true);var paramsMeta=new ExternalSaveMetadata(paramsSource);paramsMeta.Validate("PPSA12345","PPSA12345","save00");var paramsPatched=paramsMeta.ForUser(0x5678,987654);
            check(new ExternalSaveMetadata(paramsPatched).GameId=="PPSA12345"&&new ExternalSaveMetadata(paramsPatched).ForUser(0x5678,987654).SequenceEqual(paramsPatched)&&!paramsSource.SequenceEqual(paramsPatched),"Import: PARAMS local-user field supported without changing its game binding");
            bool failed=false;try{metadata.Validate("PPSA00000","PPSA12345","save00");}catch(IOException){failed=true;}check(failed,"Import: internal title mismatch rejected");
            failed=false;try{metadata.Validate("PPSA12345","PPSA12345","wrong");}catch(IOException){failed=true;}check(failed,"Import: internal directory mismatch rejected");
            failed=false;try{metadata.ForUser(0x5678,0);}catch(IOException){failed=true;}check(failed,"Import: empty account rejected");
            var broken=(byte[])sfo.Clone();Buffer.BlockCopy(BitConverter.GetBytes(uint.MaxValue),0,broken,32,4);failed=false;try{new ExternalSaveMetadata(broken);}catch(IOException){failed=true;}check(failed,"Import: overflowing SFO entry rejected");
            broken=(byte[])sfo.Clone();Buffer.BlockCopy(broken,32,broken,48,4);failed=false;try{new ExternalSaveMetadata(broken);}catch(IOException){failed=true;}check(failed,"Import: overlapping SFO fields rejected");
            string root=Path.GetFullPath("Temp/SaveToolImportTests/"+Guid.NewGuid().ToString("N"));
            var console=new BackupDevice{index=0,identity=10,path=ConsoleBackup.DevicePath(0)};var usb=new BackupDevice{index=1,identity=20,path=ConsoleBackup.DevicePath(1)};
            Func<int,BackupDevice> probe=i=>i==0?console:i==1?usb:null;
            Directory.CreateDirectory(ConsoleCatalog.At(root,console.path));
            string source=ConsoleCatalog.At(root,"/mnt/usb0/SaveToolManager/imports/PS5/PPSA12345/sdimg_save00");Directory.CreateDirectory(Path.GetDirectoryName(source));
            byte[] image=File.ReadAllBytes(SaveToolSaveVerification.VerifiedSlots[0].imagePath);Buffer.BlockCopy(Encoding.ASCII.GetBytes("pfsSKKey"),0,image,0x800,8);File.WriteAllBytes(source,image);
            var external=ConsoleBackup.ExternalList(root,0x5678,"PPSA12345",new[]{usb},CancellationToken.None).Single();
            check(external.IsExternal&&external.contents.backupOnly&&external.contents.externalOnly&&external.contents.directoryName=="save00","Import: external encrypted slot discovered without local save or manifest");
            check(ConsoleBackup.ExternalList(root,0x5678,"PPSA99999",new[]{usb},CancellationToken.None).Length==0,"Import: different title not mixed into selection");
            foreach(string bad in new[]{"Saves/PPSA12345/sdimg_save00","SaveToolManager/imports/PPSA12345/Collection/sdimg_save00","SaveToolManager/imports/PS4/PPSA12345/Collection/sdimg_save00","SaveToolManager/imports/PS5/Game-PPSA12345/Collection/sdimg_save00","SaveToolManager/imports/PS5/PPSA12345/Recebido_01/sdimg_save00","SaveToolManager/imports/PS5/PPSA12345/Collection_01/nested/sdimg_save00","SaveToolManager/imports/PS5/PPSA12345/Bad collection/sdimg_save00"}){string path=ConsoleCatalog.At(root,"/mnt/usb0/"+bad);Directory.CreateDirectory(Path.GetDirectoryName(path));File.WriteAllBytes(path,image);}
            check(ConsoleBackup.ExternalList(root,0x5678,null,new[]{usb},CancellationToken.None).Length==1,"Layout: rejects loose, legacy, PS4, descriptive title, extra collection folders and nested files");
            string second=ConsoleCatalog.At(root,"/mnt/usb0/SaveToolManager/imports/PS5/PPSA99999/sdimg_save00");Directory.CreateDirectory(Path.GetDirectoryName(second));File.WriteAllBytes(second,image);
            check(ConsoleBackup.ExternalList(root,0x5678,null,new[]{usb},CancellationToken.None).Length==2,"Layout: same slot filename in different titles remains separate");File.Delete(second);
            string consoleImport=ConsoleCatalog.At(root,"/data/SaveToolManager/imports/PS5/PPSA12345/sdimg_save00");Directory.CreateDirectory(Path.GetDirectoryName(consoleImport));File.WriteAllBytes(consoleImport,image);
            check(ConsoleBackup.ExternalList(root,0x5678,null,new[]{console},CancellationToken.None).Length==1,"Layout: console imports use the same PS5/title structure");File.Delete(consoleImport);
            var game=new PreviewGame{id="PPSA12345",saveSlots=new PreviewSlot[0]};ConsoleBackup.AttachInventory(root,0x5678,new[]{game},new[]{usb},CancellationToken.None);
            check(game.externalCount==1&&game.backupCount==0&&game.saveCount==0&&game.HasSaves,"Import: game visible using external inventory without claiming a local save");
            var result=ConsoleBackup.PrepareExternal(root,0x5678,987654,game.id,external,probe,CancellationToken.None,()=>{},null,(p,m,g,t,d,u,a,guard)=>{
                guard();check(p!=source&&File.ReadAllBytes(p).SequenceEqual(image),"Import: native resign receives only a verified working copy");using(var f=File.OpenWrite(p)){f.Position=0x900;f.WriteByte(77);}return new ExternalSaveMetadata(sfo).ForUser(u,a);
            });
            check(!result.IsExternal&&result.recoveryMetadataAvailable&&result.contents.owner==0x5678&&File.ReadAllBytes(source).SequenceEqual(image),"Import: same-user backup published; original untouched");
            check(!File.Exists(result.contents.imagePath),"Import: preparation never installs or overwrites a live slot");
            check(ConsoleBackup.List(root,0x5678,game.id,new[]{console},CancellationToken.None).Length==1,"Import: converted backup is restorable and survives relisting");
            check(result.ReadyToRestore&&ConsoleBackup.List(root,0x5678,game.id,new[]{console},CancellationToken.None).Single().ReadyToRestore,"Import status: imported manifest persists pending restore across relisting");
            byte[] originalManifest=File.ReadAllBytes(Path.Combine(result.directory,"backup.json"));
            check(ConsoleBackup.MarkImportApplied(root,result)&&result.importApplied&&!result.ReadyToRestore,"Import status: successful application can acknowledge the exact prepared backup");
            check(ConsoleBackup.List(root,0x5678,game.id,new[]{console},CancellationToken.None).Single().importApplied&&File.ReadAllBytes(Path.Combine(result.directory,"backup.json")).SequenceEqual(originalManifest),"Import status: applied receipt persists without changing manifest/hash");
            string statusDir=ConsoleCatalog.At(root,"/data/SaveToolManager/import-state/00005678");var statusFile=Directory.GetFiles(statusDir,"*.json").Single();
            File.WriteAllText(statusFile,"{\"applied\":true,\"userId\":1,\"manifestHash\":\"wrong\"}");
            check(ConsoleBackup.List(root,0x5678,game.id,new[]{console},CancellationToken.None).Single().ReadyToRestore,"Import status: a foreign or stale receipt cannot hide pending import");
            ConsoleBackup.MarkImportApplied(root,result);
            failed=false;try{ConsoleBackup.PrepareExternal(root,0x5678,987654,game.id,external,probe,CancellationToken.None,()=>{},null,(p,m,g,t,d,u,a,guard)=>{throw new IOException("mount_failed");});}catch(IOException){failed=true;}
            check(failed&&Directory.GetDirectories(ConsoleCatalog.At(root,"/data/SaveToolManager/import-work")).Length==0&&File.ReadAllBytes(source).SequenceEqual(image),"Import: mount failure cleans only private working files");
            using(var cancel=new CancellationTokenSource()){failed=false;try{ConsoleBackup.PrepareExternal(root,0x5678,987654,game.id,external,probe,cancel.Token,()=>{},null,(p,m,g,t,d,u,a,guard)=>{cancel.Cancel();guard();return patched;});}catch(OperationCanceledException){failed=true;}check(failed&&File.ReadAllBytes(source).SequenceEqual(image),"Import: cancellation leaves original and local slots untouched");}
            failed=false;bool disconnected=false;try{ConsoleBackup.PrepareExternal(root,0x5678,987654,game.id,external,i=>i==1&&disconnected?null:probe(i),CancellationToken.None,()=>{},null,(p,m,g,t,d,u,a,guard)=>{disconnected=true;guard();return patched;});}catch(IOException e){failed=e.Message=="backup_device_changed";}check(failed,"Import: USB removal prevents publication");
            failed=false;try{ConsoleBackup.PrepareExternal(root,0x5678,987654,game.id,external,probe,CancellationToken.None,()=>{},null,(p,m,g,t,d,u,a,guard)=>sfo);}catch(IOException){failed=true;}check(failed,"Import: returned metadata must match destination account and user");
            failed=false;try{ConsoleBackup.PrepareExternal(root,0x5678,987654,game.id,external,probe,CancellationToken.None,()=>{},null,(p,m,g,t,d,u,a,guard)=>{throw new IOException("import_unmount_-1");});}catch(IOException){failed=true;}check(failed&&Directory.GetFiles(ConsoleCatalog.At(root,"/data/SaveToolManager/import-work"),"save.img",SearchOption.AllDirectories).Length==1,"Import: failed unmount preserves the private image instead of unlinking a mounted filesystem");
            File.SetLastWriteTimeUtc(source,DateTime.UtcNow.AddMinutes(1));failed=false;try{ConsoleBackup.PrepareExternal(root,0x5678,987654,game.id,external,probe,CancellationToken.None,()=>{});}catch(IOException e){failed=e.Message=="backup_source_changed";}check(failed,"Import: changed source requires reselecting");
            // Keep discovery coverage independent of the user's changing Downloads folder.
            {
                string fixture=Path.GetFullPath("Temp/SaveToolDiscoveryTests/"+Guid.NewGuid().ToString("N"));
                for(int i=0;i<9;i++){
                    string title=i<8?"PPSA01547":"PPSA38500",target=ConsoleCatalog.At(fixture,"/mnt/usb0/SaveToolManager/imports/PS5/"+title+"/sdimg_slot"+i);
                    Directory.CreateDirectory(Path.GetDirectoryName(target));File.WriteAllBytes(target,image);
                }
                var files=Directory.GetFiles(fixture,"sdimg_*",SearchOption.AllDirectories);
                check(files.Length==9&&files.All(f=>ConsoleSaves.IsPs5Image(f,out var size)),"Import: nine synthetic PS5 images in two collections pass header validation");
                var discovered=ConsoleBackup.AttachInventory(fixture,0x5678,new PreviewGame[0],new[]{usb},CancellationToken.None);
                check(discovered.Length==2&&discovered.All(g=>g.importOnly&&g.platform=="PS5")&&discovered.Sum(g=>g.externalCount)==9,"Discovery: standardized files appear as two collections even with no installed games");
                check(discovered.Single(g=>g.id=="PPSA01547").saveSlots.Length==8&&discovered.Single(g=>g.id=="PPSA38500").saveSlots.Length==1,"Discovery: standardized title folders retain all slots independently");
            }
            string profiles=Path.GetFullPath("Temp/SaveToolProfileImportTests/"+Guid.NewGuid().ToString("N"));
            string foreignImage=ConsoleCatalog.At(profiles,"/user/home/00001234/savedata_prospero/PPSA12345/sdimg_save00");Directory.CreateDirectory(Path.GetDirectoryName(foreignImage));File.WriteAllBytes(foreignImage,image);
            string ownImage=ConsoleCatalog.At(profiles,"/user/home/00005678/savedata_prospero/PPSA12345/save00");Directory.CreateDirectory(Path.GetDirectoryName(ownImage));File.WriteAllBytes(ownImage,image);
            Directory.CreateDirectory(ConsoleCatalog.At(profiles,console.path));
            var others=ConsoleBackup.ExternalList(profiles,0x5678,"PPSA12345",new[]{console},CancellationToken.None);
            check(others.Length==1&&others[0].sourceUser==0x1234&&others[0].sourceProfile=="00001234"&&others[0].contents.owner==0x5678&&others[0].externalPath==foreignImage,"Profiles: inactive profile is offered as an import source with separate destination ownership");
            check(others[0].contents.imagePath==ownImage,"Profiles: target filename follows the existing destination slot, not the foreign image prefix");
            var own=ConsoleSaves.Read(profiles,0x5678,new[]{"PPSA12345"},CancellationToken.None).titles["PPSA12345"];
            var installed=new PreviewGame{id="PPSA12345",platform="PS5",saveSlots=own};var merged=ConsoleBackup.AttachInventory(profiles,0x5678,new[]{installed},new[]{console},CancellationToken.None);
            check(merged.Length==1&&!merged[0].importOnly&&merged[0].saveCount==1&&merged[0].externalCount==1&&merged[0].saveSlots.Length==1,"Profiles: matching local/foreign slots stay one destination with another source, not duplicate local saves");
            var imported=ConsoleBackup.PrepareExternal(profiles,0x5678,987654,"PPSA12345",others[0],probe,CancellationToken.None,()=>{},null,(p,m,g,t,d,u,a,guard)=>new ExternalSaveMetadata(sfo).ForUser(u,a));
            check(imported.contents.owner==0x5678&&imported.contents.imagePath==ownImage&&File.ReadAllBytes(foreignImage).SequenceEqual(image)&&File.ReadAllBytes(ownImage).SequenceEqual(image),"Profiles: preparation adapts only a copy; both users' live images remain unchanged");
            var reverse=ConsoleBackup.ExternalList(profiles,0x1234,"PPSA12345",new[]{console},CancellationToken.None);
            check(reverse.Length==2&&reverse.All(b=>b.sourceUser==0x5678&&b.contents.owner==0x1234)&&reverse.Any(b=>b.externalPath==ownImage)&&reverse.Count(b=>b.manifestHash!=null)==1,"Profiles: switching user offers the other profile's live save and backup, never own saves as external");
            var consoleOnly=ConsoleBackup.AttachInventory(profiles,0x5678,new PreviewGame[0],new[]{console},CancellationToken.None);
            check(consoleOnly.Length==1&&consoleOnly[0].importOnly&&consoleOnly[0].backupCount==1,"Discovery: prepared backups remain visible without a USB or installed title");
            using(var cancel=new CancellationTokenSource()){cancel.Cancel();failed=false;try{ConsoleBackup.ExternalList(profiles,0x5678,null,new[]{console},cancel.Token);}catch(OperationCanceledException){failed=true;}check(failed,"Profiles: cancelled scan cannot publish another user's inventory");}
            File.WriteAllBytes(ConsoleCatalog.At(profiles,"/user/home/00001234/username.dat"),Encoding.UTF8.GetBytes("Phoenixx\0"));
            Directory.CreateDirectory(ConsoleCatalog.At(profiles,usb.path));
            var sourceSlot=ConsoleSaves.Read(profiles,0x1234,new[]{"PPSA12345"},CancellationToken.None).titles["PPSA12345"].Single();
            string backupMeta=ConsoleCatalog.At(profiles,"/user/home/00001234/savedata_prospero_meta/user/PPSA12345/sce_bu_save00.sfo");Directory.CreateDirectory(Path.GetDirectoryName(backupMeta));File.WriteAllBytes(backupMeta,SaveToolRecoveryVerification.Sfo());
            var foreignUsb=ConsoleBackup.Create(profiles,"PPSA12345",sourceSlot,usb,probe,CancellationToken.None);
            var foreignConsole=ConsoleBackup.Create(profiles,"PPSA12345",sourceSlot,console,probe,CancellationToken.None);
            var usbSources=ConsoleBackup.ExternalList(profiles,0x5678,"PPSA12345",new[]{usb},CancellationToken.None);
            check(usbSources.Length==1&&usbSources[0].source=="USB 1"&&usbSources[0].sourceUser==0x1234&&usbSources[0].sourceProfile=="Phoenixx"&&usbSources[0].contents.owner==0x5678&&usbSources[0].IsExternal,"Foreign backup: USB source retains original user and device while targeting current account");
            check(ConsoleBackup.ExternalList(profiles,0x1234,"PPSA12345",new[]{usb},CancellationToken.None).Length==0&&ConsoleBackup.List(profiles,0x1234,"PPSA12345",new[]{usb},CancellationToken.None).Length==1,"Foreign backup: own backups keep direct restore and are not duplicated as imports");
            check(ConsoleBackup.ExternalList(profiles,0x5678,"PPSA12345",new[]{console},CancellationToken.None).Count(b=>b.manifestHash!=null)==1,"Foreign backup: Console backup and live foreign slot remain independent sources");
            File.Move(foreignImage,foreignImage+".held");
            var usbCatalog=ConsoleBackup.AttachInventory(profiles,0x5678,new PreviewGame[0],new[]{usb},CancellationToken.None);
            check(usbCatalog.Length==1&&usbCatalog[0].externalCount==1&&usbCatalog[0].importOnly,"Foreign backup: discovery does not depend on source user's live save or installed title");
            string originalBackupHash=Convert.ToBase64String(File.ReadAllBytes(Path.Combine(foreignUsb.directory,"save.img")));
            var preparedUsb=ConsoleBackup.PrepareExternal(profiles,0x5678,987654,"PPSA12345",usbSources[0],probe,CancellationToken.None,()=>{},null,(p,m,g,t,d,u,a,guard)=>new ExternalSaveMetadata(sfo).ForUser(u,a));
            check(preparedUsb.contents.owner==0x5678&&Convert.ToBase64String(File.ReadAllBytes(Path.Combine(foreignUsb.directory,"save.img")))==originalBackupHash&&File.ReadAllBytes(ownImage).SequenceEqual(image),"Foreign backup: preparation verifies and copies USB image without touching backup or current slot");
            string manifestPath=Path.Combine(foreignUsb.directory,"backup.json"),manifestText=File.ReadAllText(manifestPath);File.AppendAllText(manifestPath," ");
            failed=false;try{ConsoleBackup.PrepareExternal(profiles,0x5678,987654,"PPSA12345",usbSources[0],probe,CancellationToken.None,()=>{});}catch(IOException e){failed=e.Message=="backup_source_changed";}check(failed,"Foreign backup: manifest changed since selection is rejected");File.WriteAllText(manifestPath,manifestText);
            var pinned=ConsoleBackup.ExternalList(profiles,0x5678,"PPSA12345",new[]{usb},CancellationToken.None).Single();string backupImage=pinned.externalPath;var timestamp=File.GetLastWriteTimeUtc(backupImage);
            using(var f=File.OpenWrite(backupImage)){f.Position=0x900;f.WriteByte(99);}File.SetLastWriteTimeUtc(backupImage,timestamp);
            bool resigned=false;failed=false;try{ConsoleBackup.PrepareExternal(profiles,0x5678,987654,"PPSA12345",pinned,probe,CancellationToken.None,()=>{},null,(p,m,g,t,d,u,a,guard)=>{resigned=true;return patched;});}catch(IOException e){failed=e.Message=="backup_verification_failed";}check(failed&&!resigned,"Foreign backup: hash mismatch with unchanged size/date is rejected before native mounting");
            string realFixture=Path.GetFullPath("Temp/ForeignUsbConsoleFixture");
            if(Directory.Exists(realFixture)){
                var real=ConsoleBackup.ExternalList(realFixture,0x144120a9,"PPSA02800",new[]{usb},CancellationToken.None);
                check(real.Length==1&&real[0].sourceUser==0x144120a8&&real[0].contents.owner==0x144120a9&&real[0].source=="USB 1"&&real[0].contents.directoryName=="SaveSlot1"&&real[0].contents.bytes==33554432,"Foreign backup: actual Phoenixx USB backup appears for Ativar using a read-only local fixture");
                var realCatalog=ConsoleBackup.AttachInventory(realFixture,0x144120a9,new PreviewGame[0],new[]{usb},CancellationToken.None);
                check(realCatalog.Length==1&&realCatalog[0].id=="PPSA02800"&&realCatalog[0].externalCount==1&&realCatalog[0].saveCount==0,"Foreign backup: actual USB fixture is discoverable without any destination local slot");
            }
        }
    }
}
