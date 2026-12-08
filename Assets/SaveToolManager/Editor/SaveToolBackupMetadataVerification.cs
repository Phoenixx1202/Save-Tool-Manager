using System;
using System.IO;
using System.Linq;
using System.Threading;
using Newtonsoft.Json.Linq;
using SaveToolManager.Platform;

namespace SaveToolManager.Editor
{
    public static class SaveToolBackupMetadataVerification
    {
        sealed class Registration : ISaveRegistration { public bool committed,fail;public void Commit(){if(fail)throw new IOException("registration_failure");committed=true;}public void Dispose(){} }
        public static void Run(Action<bool,string> check)
        {
            string root=Path.GetFullPath("Temp/SaveToolMetadataTests/"+Guid.NewGuid().ToString("N"));
            string source=ConsoleCatalog.At(root,"/user/home/00001234/savedata_prospero/PPSA12345/sdimg_save00");
            Directory.CreateDirectory(Path.GetDirectoryName(source));
            byte[] original=File.ReadAllBytes(SaveToolSaveVerification.VerifiedSlots[0].imagePath),sfo=SaveToolRecoveryVerification.Sfo();File.WriteAllBytes(source,original);
            var slot=new PreviewSlot{owner=0x1234,saveTitleId="PPSA12345",directoryName="save00",imagePath=source,bytes=original.Length,name="Save"};
            var console=new BackupDevice{index=0,identity=10,path=ConsoleBackup.DevicePath(0),freeBytes=100000000};
            var usb=new BackupDevice{index=1,identity=20,path=ConsoleBackup.DevicePath(1),freeBytes=100000000};
            Directory.CreateDirectory(ConsoleCatalog.At(root,console.path));Directory.CreateDirectory(ConsoleCatalog.At(root,usb.path));
            BackupDevice connected=usb;Func<int,BackupDevice> probe=i=>i==0?console:i==1?connected:null;
            int calls=0;Func<string,byte[]> reader=path=>{
                calls++;check(path!=source&&path.StartsWith(ConsoleCatalog.At(root,"/data/SaveToolManager/import-work/"))&&Path.GetFileName(path)=="save.img","Metadata: native reader receives only a private image copy");
                check(File.ReadAllBytes(path).SequenceEqual(original),"Metadata: private image matches original");return (byte[])sfo.Clone();
            };
            var result=ConsoleBackup.Create(root,"PPSA12345",slot,usb,probe,CancellationToken.None,null,reader);
            var manifest=JObject.Parse(result.manifest);
            check(calls==1&&File.ReadAllBytes(Path.Combine(result.directory,"param.sfo")).SequenceEqual(sfo)&&(bool)manifest["canRecoverDeleted"],"Metadata: missing sidecar recovered and published in complete USB backup");
            check(File.ReadAllBytes(source).SequenceEqual(original)&&!Directory.EnumerateDirectories(ConsoleCatalog.At(root,"/data/SaveToolManager/import-work")).Any(),"Metadata: original preserved and private copy removed");
            var listed=ConsoleBackup.List(root,slot.owner,"PPSA12345",new[]{usb},CancellationToken.None).Single();
            check(listed.recoveryMetadataAvailable,"Metadata: completed backup advertises missing-slot recovery");
            Action<Func<string,byte[]>,string> rejected=(read,label)=>{
                bool failed=false;try{ConsoleBackup.Create(root,"PPSA12345",slot,usb,probe,CancellationToken.None,null,read);}catch(IOException){failed=true;}
                check(failed&&ConsoleBackup.List(root,slot.owner,"PPSA12345",new[]{usb},CancellationToken.None).Length==1,label);
                check(File.ReadAllBytes(source).SequenceEqual(original),"Metadata: rejected read preserves original");
            };
            rejected(p=>{throw new IOException("backup_metadata_read_-13");},"Metadata: native read refusal does not publish incomplete backup");
            rejected(p=>new byte[30],"Metadata: invalid SFO rejected");
            rejected(p=>new ExternalSaveMetadata(sfo).ForUser(0x5678,123456),"Metadata: foreign owner rejected");
            rejected(p=>{var b=File.ReadAllBytes(p);b[b.Length-1]^=1;File.WriteAllBytes(p,b);return sfo;},"Metadata: modified private copy rejected");
            bool changedRejected=false;var timestamp=File.GetLastWriteTimeUtc(source);
            try{ConsoleBackup.Create(root,"PPSA12345",slot,usb,probe,CancellationToken.None,null,p=>{var b=(byte[])original.Clone();b[b.Length-1]^=1;File.WriteAllBytes(source,b);File.SetLastWriteTimeUtc(source,timestamp);return sfo;});}catch(IOException e){changedRejected=e.Message=="backup_source_changed";}
            check(changedRejected&&ConsoleBackup.List(root,slot.owner,"PPSA12345",new[]{usb},CancellationToken.None).Length==1,"Metadata: source change during extraction rejected even with restored size and timestamp");File.WriteAllBytes(source,original);
            console.freeBytes=0;rejected(p=>sfo,"Metadata: insufficient temporary console space rejected");console.freeBytes=100000000;
            using(var cancel=new CancellationTokenSource()){
                bool failed=false;try{ConsoleBackup.Create(root,"PPSA12345",slot,usb,probe,cancel.Token,null,p=>{cancel.Cancel();return sfo;});}catch(OperationCanceledException){failed=true;}
                check(failed&&ConsoleBackup.List(root,slot.owner,"PPSA12345",new[]{usb},CancellationToken.None).Length==1,"Metadata: cancellation after read never publishes a backup");
            }
            // Reproduce a legacy USB backup with no sidecar, preserving its original manifest during restore.
            ((JArray)manifest["files"]).First(e=>(string)e["file"]=="param.sfo").Remove();manifest.Remove("canRecoverDeleted");manifest.Remove("recoveryMetadataVersion");
            File.Delete(Path.Combine(result.directory,"param.sfo"));File.WriteAllText(Path.Combine(result.directory,"backup.json"),manifest.ToString());
            byte[] originalManifest=File.ReadAllBytes(Path.Combine(result.directory,"backup.json"));
            listed=ConsoleBackup.List(root,slot.owner,"PPSA12345",new[]{usb},CancellationToken.None).Single();File.Delete(source);
            var transaction=new Registration();SaveRegistration row=null;
            var restored=ConsoleBackup.Restore(root,"PPSA12345",slot,listed,probe,CancellationToken.None,()=>{},null,null,r=>{row=r;return transaction;},reader);
            check(restored.recovered&&transaction.committed&&row.directory=="save00"&&row.account==123456,"Metadata: legacy PS5 backup registers an absent slot using recovered SFO");
            string meta=ConsoleCatalog.At(root,"/user/home/00001234/savedata_prospero_meta/user/PPSA12345/sce_bu_save00.sfo");
            check(File.ReadAllBytes(source).SequenceEqual(original)&&File.ReadAllBytes(meta).SequenceEqual(sfo),"Metadata: restored image and SFO exactly match validated bytes");
            check(File.ReadAllBytes(Path.Combine(result.directory,"backup.json")).SequenceEqual(originalManifest)&&!File.Exists(Path.Combine(result.directory,"param.sfo")),"Metadata: legacy USB backup and manifest remain immutable");
            File.Delete(source);File.Delete(meta);bool denied=false;
            try{ConsoleBackup.Restore(root,"PPSA12345",slot,listed,probe,CancellationToken.None,()=>{},null,null,r=>{throw new Exception("Must not register");},p=>new ExternalSaveMetadata(sfo).ForUser(0x5678,123456));}catch(IOException){denied=true;}
            check(denied&&!File.Exists(source)&&!File.Exists(meta),"Metadata: wrong owner fails before slot creation");
            bool rolledBack=false;try{ConsoleBackup.Restore(root,"PPSA12345",slot,listed,probe,CancellationToken.None,()=>{},null,null,r=>new Registration{fail=true},p=>sfo);}catch(IOException e){rolledBack=e.Message=="registration_failure";}
            check(rolledBack&&!File.Exists(source)&&!File.Exists(meta),"Metadata: registration failure rolls back both recovered SFO and image");
            bool reached=false;connected=null;
            try{ConsoleBackup.Restore(root,"PPSA12345",slot,listed,probe,CancellationToken.None,()=>{},null,null,r=>new Registration(),p=>{reached=true;return sfo;});}catch(IOException){}
            check(!reached&&!File.Exists(source),"Metadata: removed USB rejected before native read");connected=usb;
        }
    }
}
