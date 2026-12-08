using System;
using System.IO;
using System.Collections.Generic;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using Newtonsoft.Json.Linq;
using SaveToolManager.Platform;

namespace SaveToolManager.Editor
{
    public static class SaveToolShareVerification
    {
        sealed class Registration:ISaveRegistration { public bool committed;public void Commit(){committed=true;}public void Dispose(){} }
        static void Put(string path,byte[] data){Directory.CreateDirectory(Path.GetDirectoryName(path));File.WriteAllBytes(path,data);}
        static byte[] Metadata(bool ps4,string slot,int user,ulong account){
            byte[] bytes=SaveToolRecoveryVerification.Sfo(ps4);
            Action<string,string> replace=(from,to)=>{byte[] a=Encoding.ASCII.GetBytes(from),b=Encoding.ASCII.GetBytes(to);for(int i=0;i<=bytes.Length-a.Length;i++)if(bytes.Skip(i).Take(a.Length).SequenceEqual(a))Buffer.BlockCopy(b,0,bytes,i,b.Length);};
            if(ps4)replace("PPSA12345","CUSA12345");replace("save00",slot);
            return new ExternalSaveMetadata(bytes).ForUser(user,account);
        }
        public static void Run(Action<bool,string> check){foreach(bool ps4 in new[]{false,true})RunPlatform(ps4,check);}
        static void RunPlatform(bool ps4,Action<bool,string> check)
        {
            string root=Path.GetFullPath("Temp/SaveToolShareTests/"+Guid.NewGuid().ToString("N")),game=ps4?"CUSA12345":"PPSA12345";
            string prefix="Share "+(ps4?"PS4":"PS5")+": ";int owner=0x1234,user=0x5678;ulong account=987654;
            var console=new BackupDevice{index=0,identity=10,path=ConsoleBackup.DevicePath(0),freeBytes=1024L*1024*1024};
            var usb=new BackupDevice{index=1,identity=20,path=ConsoleBackup.DevicePath(1),freeBytes=1024L*1024*1024};BackupDevice connected=usb;
            Func<int,BackupDevice> probe=i=>i==0?console:i==1?connected:null;
            Directory.CreateDirectory(ConsoleCatalog.At(root,console.path));Directory.CreateDirectory(ConsoleCatalog.At(root,usb.path));
            var image=new byte[131072];BitConverter.GetBytes(ps4?1UL:2UL).CopyTo(image,0);BitConverter.GetBytes(20130315UL).CopyTo(image,8);BitConverter.GetBytes(65536).CopyTo(image,32);BitConverter.GetBytes(2UL).CopyTo(image,56);Encoding.ASCII.GetBytes("pfsSKKey").CopyTo(image,0x800);
            var key=new byte[96];Encoding.ASCII.GetBytes("pfsSKKey").CopyTo(key,0);key[50]=42;
            var slots=Enumerable.Range(0,2).Select(i=>{
                string dir="save0"+i,path=ConsoleCatalog.At(root,"/user/home/00001234/"+(ps4?"savedata/":"savedata_prospero/")+game+"/sdimg_"+dir);Put(path,image);
                if(ps4)Put(Path.Combine(Path.GetDirectoryName(path),dir+".bin"),key);
                Put(ConsoleCatalog.At(root,"/user/home/00001234/"+(ps4?"savedata_meta/user/":"savedata_prospero_meta/user/")+game+"/sce_bu_"+dir+".sfo"),Metadata(ps4,dir,owner,123456));
                return new PreviewSlot{owner=owner,saveTitleId=game,directoryName=dir,imagePath=path,bytes=image.Length,name="Progress "+i,kind=ps4?"Save do PS4":"Save do PS5"};
            }).ToArray();
            var progress=new List<long>();bool internalCopy=false,earlyCompletion=false;long progressTotal=0;
            string staging=ConsoleCatalog.At(root,"/data/SaveToolManager/export-work");
            string archive=ConsoleBackup.ExportShare(root,game,slots,usb,probe,CancellationToken.None,()=>{},(n,t)=>{
                progress.Add(n);if(progressTotal!=0&&progressTotal!=t)throw new Exception("ZIP progress denominator changed");progressTotal=t;
                internalCopy|=Directory.Exists(staging)&&Directory.GetFiles(staging,"save.img",SearchOption.AllDirectories).Length>0;
                if(n==t)earlyCompletion=!Directory.GetFiles(ConsoleCatalog.At(root,"/mnt/usb0/SaveToolManager/exports"),"*.zip").Any()||Directory.GetDirectories(staging).Any();
            });
            check(internalCopy&&Directory.Exists(staging)&&!Directory.GetDirectories(staging).Any(),prefix+"USB export stages verified snapshots internally and cleans them");
            check(progress.Count>10&&progress.First()==0&&progress.Last()==progressTotal&&progress.Zip(progress.Skip(1),(a,b)=>a<=b).All(v=>v)&&!earlyCompletion,
                prefix+"whole-operation progress is monotonic across slots and reaches 100 only after verification/publication");
            check(progress.Any(n=>n>650000&&n<825000)&&progress.Any(n=>n>825000&&n<1000000),prefix+"ZIP writing and full readback have separate progress ranges");
            string exports=Path.GetDirectoryName(archive);
            check(File.Exists(archive)&&Directory.GetFiles(exports).Length==1&&!Directory.GetDirectories(exports).Any(),prefix+"two slots publish one verified ZIP and clean private staging");
            check(slots.All(s=>File.ReadAllBytes(s.imagePath).SequenceEqual(image))&&!Directory.Exists(ConsoleCatalog.At(root,"/mnt/usb0/SaveToolManager/backups")),prefix+"export keeps live saves unchanged and does not create extra backup folders");
            string imports=ConsoleCatalog.At(root,"/mnt/usb0/SaveToolManager/imports"),incoming=Path.Combine(imports,"Friend.zip");Put(incoming,File.ReadAllBytes(archive));
            var external=ConsoleBackup.ExternalList(root,user,game,new[]{usb},CancellationToken.None);
            check(external.Length==2&&external.All(b=>b.shareZip&&b.IsExternal&&b.contents.owner==user)&&external.Select(b=>b.shareSlot).Distinct().Count()==2,prefix+"flat imports ZIP exposes independent slots for the destination account");
            ConsoleSaveBatch.Validate(external);
            check(ConsoleBackup.ExternalList(root,user,ps4?"PPSA12345":"CUSA12345",new[]{usb},CancellationToken.None).Length==0,prefix+"platform/title filter remains exact");
            var catalog=ConsoleBackup.AttachInventory(root,user,new PreviewGame[0],new[]{usb},CancellationToken.None);
            check(catalog.Length==1&&catalog[0].externalCount==2&&catalog[0].saveSlots.Length==2&&catalog[0].saveCount==0,prefix+"ZIP appears without installed game or preexisting local slots");
            int workerCalls=0;
            Func<string,string,string,string,string,int,ulong,Action,byte[]> worker=(path,mount,g,t,dir,u,a,guard)=>{
                guard();workerCalls++;check(File.ReadAllBytes(path).SequenceEqual(image)&&(!ps4||File.ReadAllBytes(Path.Combine(Path.GetDirectoryName(path),"key.bin")).SequenceEqual(key)),prefix+"worker receives only verified selected image/key");
                return Metadata(ps4,dir,u,a);
            };
            foreach(var source in external){
                var prepared=ConsoleBackup.PrepareExternal(root,user,account,game,source,probe,CancellationToken.None,()=>{},null,worker);
                check(prepared.ReadyToRestore&&!prepared.IsExternal&&prepared.contents.directoryName==source.contents.directoryName&&!File.Exists(source.contents.imagePath),prefix+"import prepares distinct NEW account copy without restoring");
                var registration=new Registration();
                var restored=ConsoleBackup.Restore(root,game,source.contents,prepared,probe,CancellationToken.None,()=>{},null,null,r=>registration);
                check(registration.committed&&restored.recovered&&File.ReadAllBytes(source.contents.imagePath).SequenceEqual(image),prefix+"separate restore creates and registers selected slot");
            }
            check(workerCalls==2&&File.ReadAllBytes(incoming).SequenceEqual(File.ReadAllBytes(archive)),prefix+"multi-slot preparation preserves shared source ZIP");
            if(ps4){bool changedKey=false;
                try{ConsoleBackup.PrepareExternal(root,user,account,game,external[0],probe,CancellationToken.None,()=>{},null,(p,m,g,t,d,u,a,guard)=>{var changed=(byte[])key.Clone();changed[50]++;File.WriteAllBytes(Path.Combine(Path.GetDirectoryName(p),"key.bin"),changed);return Metadata(true,d,u,a);});}catch(IOException e){changedKey=e.Message=="backup_source_changed";}
                check(changedKey,prefix+"worker cannot silently change the imported key");
            }
            string consoleZip=ConsoleBackup.ExportShare(root,game,new[]{slots[0]},console,probe,CancellationToken.None,()=>{});
            check(File.Exists(consoleZip)&&consoleZip.Contains("exports"),prefix+"Console single-slot export supported");
            using(var cancel=new CancellationTokenSource()){
                bool cancelled=false;try{ConsoleBackup.ExportShare(root,game,slots,usb,probe,cancel.Token,()=>{},(n,t)=>cancel.Cancel());}catch(OperationCanceledException){cancelled=true;}
                check(cancelled&&Directory.GetFiles(exports).Length==1&&!Directory.GetDirectories(exports).Any(),prefix+"cancel cleans staging and never publishes incomplete ZIP");
            }
            using(var cancel=new CancellationTokenSource()){
                bool cancelled=false;long last=0;try{ConsoleBackup.ExportShare(root,game,slots,usb,probe,cancel.Token,()=>{},(n,t)=>{last=n;if(n>825000)cancel.Cancel();});}catch(OperationCanceledException){cancelled=true;}
                check(cancelled&&last<1000000&&Directory.GetFiles(exports).Length==1&&!Directory.GetDirectories(staging).Any(),prefix+"cancel during ZIP verification never reports completion or publishes archive");
            }
            bool mutated=false,rejectedSource=false;
            try{ConsoleBackup.ExportShare(root,game,slots,usb,probe,CancellationToken.None,()=>{},(n,t)=>{
                if(!mutated&&n>=650000){mutated=true;File.SetLastWriteTimeUtc(slots[0].imagePath,DateTime.UtcNow.AddMinutes(2));}
            });}catch(IOException e){rejectedSource=e.Message=="backup_source_changed";}
            check(mutated&&rejectedSource&&Directory.GetFiles(exports).Length==1,prefix+"changed live source after staging prevents ZIP publication");
            bool corrupted=false,rejectedCopy=false;
            try{ConsoleBackup.ExportShare(root,game,slots,usb,probe,CancellationToken.None,()=>{},(n,t)=>{
                if(!corrupted&&n>=650000){corrupted=true;string path=Directory.GetFiles(staging,"save.img",SearchOption.AllDirectories).First();var bad=File.ReadAllBytes(path);bad[bad.Length-1]^=1;File.WriteAllBytes(path,bad);}
            });}catch(IOException e){rejectedCopy=e.Message=="backup_verification_failed";}
            check(corrupted&&rejectedCopy&&Directory.GetFiles(exports).Length==1,prefix+"corrupted staging image rejected by SHA256 while writing ZIP");
            foreach(long freeConsole in new long[]{1,-1}){
                console.freeBytes=freeConsole;bool onUsb=false;
                string fallback=ConsoleBackup.ExportShare(root,game,slots,usb,probe,CancellationToken.None,()=>{},(n,t)=>onUsb|=Directory.GetFiles(exports,"save.img",SearchOption.AllDirectories).Any());
                check(onUsb&&File.Exists(fallback)&&!Directory.GetDirectories(exports).Any(),prefix+"safe USB staging fallback when console space is "+freeConsole);File.Delete(fallback);
            }
            console.freeBytes=1024L*1024*1024;
            usb.freeBytes=1;bool full=false;try{ConsoleBackup.ExportShare(root,game,slots,usb,probe,CancellationToken.None,()=>{});}catch(IOException e){full=e.Message=="backup_no_space";}usb.freeBytes=1024L*1024*1024;
            check(full&&Directory.GetFiles(exports).Length==1,prefix+"insufficient space fails before publication");
            bool unplugged=false;try{ConsoleBackup.ExportShare(root,game,slots,usb,probe,CancellationToken.None,()=>{},(n,t)=>connected=null);}catch(IOException e){unplugged=e.Message=="backup_device_changed";}connected=usb;
            check(unplugged&&Directory.GetFiles(exports,"*.zip").Length==1&&!Directory.GetDirectories(staging).Any(),prefix+"device removal cannot publish an incomplete archive");
            // Deliberately keep valid lengths but corrupt a payload. The worker must never receive it.
            using(var stream=File.Open(incoming,FileMode.Open,FileAccess.ReadWrite))using(var zip=new ZipArchive(stream,ZipArchiveMode.Update)){
                var entry=zip.GetEntry("slots/0001/save.img");entry.Delete();using(var output=zip.CreateEntry("slots/0001/save.img").Open()){var bad=(byte[])image.Clone();bad[bad.Length-1]=1;output.Write(bad,0,bad.Length);}
            }
            external=ConsoleBackup.ExternalList(root,user,game,new[]{usb},CancellationToken.None);bool rejected=false;
            try{ConsoleBackup.PrepareExternal(root,user,account,game,external.Single(b=>b.shareSlot=="0001"),probe,CancellationToken.None,()=>{},null,worker);}catch(IOException e){rejected=e.Message=="backup_verification_failed";}
            check(rejected&&workerCalls==2,prefix+"hash mismatch rejected before native worker");
            foreach(string illegal in new[]{"../escape","slots/0001/SAVE.img","share.json"}){
                File.Copy(archive,incoming,true);using(var stream=File.Open(incoming,FileMode.Open,FileAccess.ReadWrite))using(var zip=new ZipArchive(stream,ZipArchiveMode.Update))using(var output=zip.CreateEntry(illegal).Open())output.WriteByte(1);
                check(ConsoleBackup.ExternalList(root,user,game,new[]{usb},CancellationToken.None).Length==0,prefix+"reject traversal, case aliases and duplicate manifest: "+illegal);
            }
            Put(incoming,new byte[]{1,2,3});check(ConsoleBackup.ExternalList(root,user,game,new[]{usb},CancellationToken.None).Length==0,prefix+"truncated ZIP ignored safely");
        }
    }
}
