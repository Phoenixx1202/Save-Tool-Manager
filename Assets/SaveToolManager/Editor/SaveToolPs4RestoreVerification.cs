using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using SaveToolManager.Platform;

namespace SaveToolManager.Editor
{
    public static class SaveToolPs4RestoreVerification
    {
        sealed class Transaction:ISaveRegistration {public bool fail,committed;public void Commit(){if(fail)throw new IOException("registration_failure");committed=true;}public void Dispose(){}}
        public static void Run(Action<bool,string> check)
        {
            string root=Path.GetFullPath("Temp/SaveToolPs4Restore/"+Guid.NewGuid().ToString("N")),game="CUSA12345";
            string source=ConsoleCatalog.At(root,"/user/home/00001234/savedata/"+game+"/sdimg_save00"),key=Path.Combine(Path.GetDirectoryName(source),"save00.bin");Directory.CreateDirectory(Path.GetDirectoryName(source));
            var oldImage=new byte[131072];BitConverter.GetBytes(1UL).CopyTo(oldImage,0);BitConverter.GetBytes(20130315UL).CopyTo(oldImage,8);BitConverter.GetBytes(65536).CopyTo(oldImage,32);BitConverter.GetBytes(2UL).CopyTo(oldImage,56);
            var oldKey=new byte[96];Encoding.ASCII.GetBytes("pfsSKKey").CopyTo(oldKey,0);oldKey[50]=7;
            var currentImage=(byte[])oldImage.Clone();currentImage[currentImage.Length-1]=99;var currentKey=(byte[])oldKey.Clone();currentKey[50]=88;
            Action current=()=>{File.WriteAllBytes(source,currentImage);File.WriteAllBytes(key,currentKey);};
            Func<bool> unchanged=()=>File.ReadAllBytes(source).SequenceEqual(currentImage)&&File.ReadAllBytes(key).SequenceEqual(currentKey);
            File.WriteAllBytes(source,oldImage);File.WriteAllBytes(key,oldKey);
            var slot=new PreviewSlot{owner=0x1234,directoryName="save00",saveTitleId=game,imagePath=source,bytes=oldImage.Length,name="Progresso antigo PS4",kind="Save do PS4"};
            var console=new BackupDevice{index=0,identity=10,path=ConsoleBackup.DevicePath(0)};var usb=new BackupDevice{index=1,identity=20,path=ConsoleBackup.DevicePath(1)};
            Directory.CreateDirectory(ConsoleCatalog.At(root,console.path));Directory.CreateDirectory(ConsoleCatalog.At(root,usb.path));BackupDevice connected=usb;
            Func<int,BackupDevice> probe=i=>i==0?console:i==1?connected:null;
            var copy=ConsoleBackup.Create(root,game,slot,usb,probe,CancellationToken.None);
            var backup=ConsoleBackup.List(root,slot.owner,game,new[]{usb},CancellationToken.None).Single();current();
            int calls=0;Func<string,string,int> replace=(a,b)=>{File.Replace(a,b,null);calls++;return 0;};
            Func<RestoreResult> restore=()=>ConsoleBackup.Restore(root,game,slot,backup,probe,CancellationToken.None,()=>{},replace);
            var result=restore();
            check(calls==2&&File.ReadAllBytes(source).SequenceEqual(oldImage)&&File.ReadAllBytes(key).SequenceEqual(oldKey),"PS4 restore: selected USB image AND different key replace the existing pair");
            check(File.ReadAllBytes(Path.Combine(result.safetyDirectory,"save.img")).SequenceEqual(currentImage)&&File.ReadAllBytes(Path.Combine(result.safetyDirectory,"key.bin")).SequenceEqual(currentKey),"PS4 restore: automatic Console safety backup retains both originals");
            check(File.ReadAllBytes(Path.Combine(copy.directory,"save.img")).SequenceEqual(oldImage)&&File.ReadAllBytes(Path.Combine(copy.directory,"key.bin")).SequenceEqual(oldKey),"PS4 restore: USB source remains byte-identical");
            var receipt=new PreviewSlot{owner=slot.owner,saveTitleId=game,directoryName=slot.directoryName,imagePath=source};ConsoleBackup.ApplyRestoreReceipt(root,receipt);
            check(result.slot.kind=="Save do PS4"&&receipt.kind=="Save do PS4"&&receipt.name==slot.name,"PS4 restore: selected slot and reload receipt retain PS4 metadata");
            File.SetLastWriteTimeUtc(key,File.GetLastWriteTimeUtc(key).AddMinutes(1));receipt.name="Changed key";ConsoleBackup.ApplyRestoreReceipt(root,receipt);check(receipt.name=="Changed key","PS4 restore: changed key invalidates display receipt");
            current();bool failed=false;int attempt=0;
            try{ConsoleBackup.Restore(root,game,slot,backup,probe,CancellationToken.None,()=>{},(a,b)=>++attempt==2?-55:replace(a,b));}catch(IOException e){failed=e.Message.StartsWith("restore_replace_failed");}
            check(failed&&unchanged(),"PS4 restore: failure replacing key rolls the already-replaced image back");
            current();attempt=0;failed=false;
            try{ConsoleBackup.Restore(root,game,slot,backup,probe,CancellationToken.None,()=>{},(a,b)=>{attempt++;if(attempt>=2)return -55;return replace(a,b);});}catch(IOException e){failed=e.Message=="restore_ps4_pending";}
            string pending=ConsoleCatalog.At(root,"/data/SaveToolManager/ps4-restore-pending/00001234");
            check(failed&&Directory.GetFiles(pending,"*.json").Length==1,"PS4 restore: failed rollback retains durable journal and original files");
            connected=null;ConsoleBackup.RecoverPs4Restores(root,slot.owner,replace,CancellationToken.None);connected=usb;
            check(unchanged()&&!Directory.GetFiles(pending,"*.json").Any(),"PS4 restore: restart recovery repairs interrupted pair without the USB");
            attempt=0;try{ConsoleBackup.Restore(root,game,slot,backup,probe,CancellationToken.None,()=>{},(a,b)=>++attempt>=2?-55:replace(a,b));}catch(IOException){}
            var newGame=(byte[])currentImage.Clone();newGame[newGame.Length-2]=44;File.WriteAllBytes(source,newGame);failed=false;
            try{ConsoleBackup.RecoverPs4Restores(root,slot.owner,replace,CancellationToken.None);}catch(IOException e){failed=e.Message=="restore_ps4_pending";}
            check(failed&&File.ReadAllBytes(source).SequenceEqual(newGame),"PS4 recovery: unexpected game changes are not overwritten");
            File.WriteAllBytes(source,oldImage);ConsoleBackup.RecoverPs4Restores(root,slot.owner,replace,CancellationToken.None);
            using(var cancel=new CancellationTokenSource()){
                current();failed=false;int before=calls;
                try{ConsoleBackup.Restore(root,game,slot,backup,probe,cancel.Token,()=>{},replace,(phase,n,total)=>{if(phase.StartsWith("Preparando"))cancel.Cancel();});}catch(OperationCanceledException){failed=true;}
                check(failed&&calls==before&&unchanged(),"PS4 restore: cancel while staging leaves both live files intact");
            }
            using(var cancel=new CancellationTokenSource()){
                current();var done=ConsoleBackup.Restore(root,game,slot,backup,probe,cancel.Token,()=>{},(a,b)=>{int rc=replace(a,b);cancel.Cancel();connected=null;return rc;});connected=usb;
                check(done!=null&&File.ReadAllBytes(key).SequenceEqual(oldKey),"PS4 restore: cancellation/USB removal after first rename cannot split the pair");
            }
            Action<Action,string> rejects=(action,label)=>{current();int before=calls;bool rejected=false;try{action();}catch(IOException){rejected=true;}check(rejected&&calls==before&&unchanged(),label);};
            File.WriteAllBytes(Path.Combine(copy.directory,"key.bin"),currentKey);rejects(()=>restore(),"PS4 restore: modified backup key rejected before writes");File.WriteAllBytes(Path.Combine(copy.directory,"key.bin"),oldKey);
            slot.owner++;rejects(()=>restore(),"PS4 restore: backup from another user rejected");slot.owner--;
            rejects(()=>ConsoleBackup.Restore(root,"PPSA12345",slot,backup,probe,CancellationToken.None,()=>{},replace),"PS4 restore: cross-platform selection rejected");
            rejects(()=>ConsoleBackup.Restore(root,game,slot,backup,probe,CancellationToken.None,()=>{},replace,(phase,n,total)=>{if(phase.StartsWith("Preparando"))connected=null;}),"PS4 restore: USB removal before commit preserves original pair");connected=usb;
            bool changed=false;current();failed=false;
            try{ConsoleBackup.Restore(root,game,slot,backup,probe,CancellationToken.None,()=>{},replace,(phase,n,total)=>{if(!changed&&phase.StartsWith("Preparando")){changed=true;File.WriteAllBytes(key,oldKey);}});}catch(IOException e){failed=e.Message=="backup_source_changed";}
            check(failed&&File.ReadAllBytes(source).SequenceEqual(currentImage)&&File.ReadAllBytes(key).SequenceEqual(oldKey),"PS4 restore: concurrent current key change is detected and preserved");
            current();check(!Directory.GetFiles(Path.GetDirectoryName(source),".stm-restore-*").Any(),"PS4 restore: successful rollback and cancellation clean their staging files");
            File.Delete(source);File.Delete(key);failed=false;try{restore();}catch(IOException e){failed=e.Message=="recovery_metadata_missing";}
            check(failed&&!File.Exists(source)&&!File.Exists(key),"PS4 recovery: backup lacking SFO cannot invent a deleted slot registration");
            // PS4 original SFO uses CUSA; the native schema also has system_blocks.
            var sfo=SaveToolRecoveryVerification.Sfo();byte[] oldId=Encoding.ASCII.GetBytes("PPSA12345"),newId=Encoding.ASCII.GetBytes(game);
            for(int i=0;i<=sfo.Length-oldId.Length;i++)if(sfo.Skip(i).Take(oldId.Length).SequenceEqual(oldId))Buffer.BlockCopy(newId,0,sfo,i,newId.Length);
            string meta=ConsoleCatalog.At(root,"/user/home/00001234/savedata_meta/user/"+game+"/sce_bu_save00.sfo");Directory.CreateDirectory(Path.GetDirectoryName(meta));File.WriteAllBytes(meta,sfo);
            File.WriteAllBytes(source,oldImage);File.WriteAllBytes(key,oldKey);var full=ConsoleBackup.Create(root,game,slot,console,probe,CancellationToken.None);
            var fullBackup=ConsoleBackup.List(root,slot.owner,game,new[]{console},CancellationToken.None).Single(b=>b.directory==full.directory);
            File.Delete(source);File.Delete(key);File.Delete(meta);SaveRegistration row=null;var transaction=new Transaction();
            result=ConsoleBackup.Restore(root,game,slot,fullBackup,probe,CancellationToken.None,()=>{},replace,null,r=>{row=r;return transaction;});
            check(fullBackup.recoveryMetadataAvailable&&result.recovered&&transaction.committed&&row.database.Contains("system_data"+Path.DirectorySeparatorChar+"savedata")&&File.ReadAllBytes(key).SequenceEqual(oldKey)&&File.ReadAllBytes(source).SequenceEqual(oldImage)&&result.slot.kind=="Save do PS4","PS4 recovery: original SFO recreates image/key and registers the deleted slot");
            File.Delete(source);File.Delete(key);File.Delete(meta);failed=false;
            try{ConsoleBackup.Restore(root,game,slot,fullBackup,probe,CancellationToken.None,()=>{},replace,null,r=>new Transaction{fail=true});}catch(IOException){failed=true;}
            check(failed&&!File.Exists(source)&&!File.Exists(key)&&!File.Exists(meta),"PS4 recovery: database failure rolls back all newly created files");
            // Exercise the batch coordinator with actual pair replacements and a failed second key.
            var batchSlots=Enumerable.Range(1,3).Select(i=>new PreviewSlot{owner=slot.owner,saveTitleId=game,directoryName="batch"+i,imagePath=Path.Combine(Path.GetDirectoryName(source),"sdimg_batch"+i),bytes=oldImage.Length,kind="Save do PS4"}).ToArray();
            foreach(var s in batchSlots){File.WriteAllBytes(s.imagePath,oldImage);File.WriteAllBytes(Path.Combine(Path.GetDirectoryName(source),s.directoryName+".bin"),oldKey);ConsoleBackup.Create(root,game,s,usb,probe,CancellationToken.None);File.WriteAllBytes(s.imagePath,currentImage);File.WriteAllBytes(Path.Combine(Path.GetDirectoryName(source),s.directoryName+".bin"),currentKey);}
            var plan=ConsoleBackup.List(root,slot.owner,game,new[]{usb},CancellationToken.None).Where(b=>b.contents.directoryName.StartsWith("batch")).OrderBy(b=>b.contents.directoryName).ToArray();
            ConsoleSaveBatch.Validate(plan);int started=0;
            var batch=ConsoleSaveBatch.Run<PreviewBackup,RestoreResult>(plan,CancellationToken.None,null,b=>{started++;return ConsoleBackup.Restore(root,game,batchSlots.Single(s=>s.directoryName==b.contents.directoryName),b,probe,CancellationToken.None,()=>{},(a,d)=>d.EndsWith("batch2.bin",StringComparison.Ordinal)?-55:replace(a,d));});
            check(started==2&&batch.completed.Count==1&&batch.error!=null&&File.ReadAllBytes(batchSlots[0].imagePath).SequenceEqual(oldImage)&&File.ReadAllBytes(Path.Combine(Path.GetDirectoryName(source),"batch1.bin")).SequenceEqual(oldKey)&&batchSlots.Skip(1).All(s=>File.ReadAllBytes(s.imagePath).SequenceEqual(currentImage)&&File.ReadAllBytes(Path.Combine(Path.GetDirectoryName(source),s.directoryName+".bin")).SequenceEqual(currentKey)),"PS4 batch: first pair commits, second pair rolls back, third pair is never touched");
        }
    }
}
