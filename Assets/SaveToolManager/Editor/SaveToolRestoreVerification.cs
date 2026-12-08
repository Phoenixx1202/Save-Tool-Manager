using System;
using System.IO;
using System.Linq;
using System.Threading;
using Newtonsoft.Json.Linq;
using SaveToolManager.Platform;

namespace SaveToolManager.Editor
{
    public static class SaveToolRestoreVerification
    {
        public static void Run(Action<bool,string> check)
        {
            string root=Path.GetFullPath("Temp/SaveToolRestoreTests/"+Guid.NewGuid().ToString("N"));
            string source=ConsoleCatalog.At(root,"/user/home/00001234/savedata_prospero/PPSA12345/sdimg_save00");
            Directory.CreateDirectory(Path.GetDirectoryName(source));
            byte[] old=File.ReadAllBytes(SaveToolSaveVerification.VerifiedSlots[0].imagePath),current=(byte[])old.Clone();current[current.Length-1]^=7;
            File.WriteAllBytes(source,old);
            var slot=new PreviewSlot{owner=0x1234,directoryName="save00",saveTitleId="PPSA12345",imagePath=source,bytes=old.Length,name="Capítulo antigo",detail="Antes do chefe",updated="2026-12-01T12:00:00Z",kind="Save do PS5",metadataKnown=true};
            var console=new BackupDevice{index=0,identity=10,path=ConsoleBackup.DevicePath(0)};
            var usb=new BackupDevice{index=1,identity=20,path=ConsoleBackup.DevicePath(1)};
            Directory.CreateDirectory(ConsoleCatalog.At(root,console.path));Directory.CreateDirectory(ConsoleCatalog.At(root,usb.path));
            BackupDevice connected=usb;Func<int,BackupDevice> probe=i=>i==0?console:i==1?connected:null;
            string meta=ConsoleCatalog.At(root,"/user/home/00001234/savedata_prospero_meta/user/PPSA12345/sce_bu_save00.sfo");Directory.CreateDirectory(Path.GetDirectoryName(meta));File.WriteAllBytes(meta,SaveToolRecoveryVerification.Sfo());
            var copy=ConsoleBackup.Create(root,"PPSA12345",slot,usb,probe,CancellationToken.None);
            var backup=ConsoleBackup.List(root,slot.owner,"PPSA12345",new[]{usb},CancellationToken.None).Single();
            File.WriteAllBytes(source,current);slot.name="Capítulo atual";
            int commits=0;
            Func<string,string,int> replace=(staged,target)=>{File.Replace(staged,target,null);commits++;return 0;};
            Func<RestoreResult> restore=()=>ConsoleBackup.Restore(root,"PPSA12345",slot,backup,probe,CancellationToken.None,()=>{},replace);
            var result=restore();
            check(commits==1&&File.ReadAllBytes(source).SequenceEqual(old),"Restore: selected encrypted image atomically replaces the same slot");
            check(File.ReadAllBytes(Path.Combine(result.safetyDirectory,"save.img")).SequenceEqual(current),"Restore: automatic console backup preserves the exact previous slot");
            check(File.ReadAllBytes(Path.Combine(copy.directory,"save.img")).SequenceEqual(old),"Restore: selected USB backup remains unchanged");
            check(result.slot.name=="Capítulo antigo"&&result.slot.detail=="Antes do chefe"&&!result.metadataWarning,"Restore: verified backup metadata returns to the selected slot");
            var reloaded=new PreviewSlot{owner=slot.owner,saveTitleId=slot.saveTitleId,directoryName=slot.directoryName,imagePath=source,name="Database label"};
            ConsoleBackup.ApplyRestoreReceipt(root,reloaded);
            check(reloaded.name=="Capítulo antigo","Restore: local metadata receipt survives reopening");
            File.SetLastWriteTimeUtc(source,File.GetLastWriteTimeUtc(source).AddMinutes(1));reloaded.name="New game save";ConsoleBackup.ApplyRestoreReceipt(root,reloaded);
            check(reloaded.name=="New game save","Restore: a newly written game save invalidates old display metadata");
            Action<Action,string> rejects=(action,code)=>{int before=commits;bool rejected=false;try{action();}catch(IOException e){rejected=code==null||e.Message.StartsWith(code,StringComparison.Ordinal);}check(rejected&&commits==before,"Restore rejects "+code+" before replacement");};
            File.WriteAllBytes(source,current);
            int owner=slot.owner;slot.owner++;rejects(()=>restore(),"restore_incompatible");slot.owner=owner;
            string dir=slot.directoryName;slot.directoryName="save01";rejects(()=>restore(),"restore_incompatible");slot.directoryName=dir;
            string manifest=File.ReadAllText(Path.Combine(copy.directory,"backup.json"));
            File.AppendAllText(Path.Combine(copy.directory,"backup.json")," ");rejects(()=>restore(),"restore_incompatible");File.WriteAllText(Path.Combine(copy.directory,"backup.json"),manifest);
            string image=Path.Combine(copy.directory,"save.img");File.WriteAllBytes(image,current);rejects(()=>restore(),"backup_verification_failed");File.WriteAllBytes(image,old);
            console.freeBytes=0;rejects(()=>restore(),"backup_no_space");console.freeBytes=-1;
            rejects(()=>ConsoleBackup.Restore(root,"PPSA12345",slot,backup,probe,CancellationToken.None,()=>{},(a,b)=>-55),"restore_replace_failed");
            check(File.ReadAllBytes(source).SequenceEqual(current),"Restore: atomic replacement failure preserves the current image");
            using(var cancel=new CancellationTokenSource()){
                bool canceled=false;try{ConsoleBackup.Restore(root,"PPSA12345",slot,backup,probe,cancel.Token,()=>{},replace,(phase,n,total)=>{if(phase.StartsWith("Preparando"))cancel.Cancel();});}catch(OperationCanceledException){canceled=true;}
                check(canceled&&commits==1&&File.ReadAllBytes(source).SequenceEqual(current),"Restore: cancel during staging never touches the live image");
            }
            bool changed=false;
            rejects(()=>ConsoleBackup.Restore(root,"PPSA12345",slot,backup,probe,CancellationToken.None,()=>{},replace,(phase,n,total)=>{if(!changed&&phase.StartsWith("Preparando")){changed=true;File.WriteAllBytes(source,old);}}),"backup_source_changed");
            check(File.ReadAllBytes(source).SequenceEqual(old),"Restore: concurrent game changes are preserved, not overwritten");File.WriteAllBytes(source,current);
            rejects(()=>ConsoleBackup.Restore(root,"PPSA12345",slot,backup,probe,CancellationToken.None,()=>{},replace,(phase,n,total)=>{if(phase.StartsWith("Preparando"))connected=null;}),"backup_device_changed");connected=usb;
            bool switched=false;try{ConsoleBackup.Restore(root,"PPSA12345",slot,backup,probe,CancellationToken.None,()=>{throw new OperationCanceledException();},replace);}catch(OperationCanceledException){switched=true;}
            check(switched&&commits==1&&File.ReadAllBytes(source).SequenceEqual(current),"Restore: changed profile aborts before writing the slot");
            bool duplicate=false;
            ConsoleBackup.Restore(root,"PPSA12345",slot,backup,probe,CancellationToken.None,()=>{},replace,(phase,n,total)=>{if(duplicate)return;try{restore();}catch(IOException e){duplicate=e.Message=="backup_busy";}});
            check(duplicate&&commits==2,"Restore: repeated confirmation cannot start concurrent writes");
            check(!Directory.GetFiles(Path.GetDirectoryName(source),".stm-restore-*").Any(),"Restore: failed/canceled staging files are cleaned without touching other files");
            using(var cancel=new CancellationTokenSource()){
                var committed=ConsoleBackup.Restore(root,"PPSA12345",slot,backup,probe,cancel.Token,()=>{},(a,b)=>{int code=replace(a,b);cancel.Cancel();return code;});
                check(committed!=null&&File.ReadAllBytes(source).SequenceEqual(old),"Restore: cancellation after atomic commit is reported as completed");
            }
        }
    }
}
