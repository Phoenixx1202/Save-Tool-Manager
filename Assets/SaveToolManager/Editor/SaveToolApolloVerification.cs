using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using SaveToolManager.Platform;

namespace SaveToolManager.Editor
{
    public static class SaveToolApolloVerification
    {
        static void Put(string path,byte[] data){Directory.CreateDirectory(Path.GetDirectoryName(path));File.WriteAllBytes(path,data);}
        static void Zip(string path,byte[] sfo,string extra=null,int attributes=0){
            Directory.CreateDirectory(Path.GetDirectoryName(path));using(var stream=File.Create(path))using(var zip=new ZipArchive(stream,ZipArchiveMode.Create)){
                using(var f=zip.CreateEntry("save00/sce_sys/param.sfo").Open())f.Write(sfo,0,sfo.Length);
                using(var f=zip.CreateEntry("save00/sce_sys/keystone").Open())f.WriteByte(99);
                using(var f=zip.CreateEntry("save00/nested/progress.dat").Open())f.WriteByte(77);
                using(var f=zip.CreateEntry("save00/empty.dat").Open()){}
                if(extra!=null){var e=zip.CreateEntry(extra);e.ExternalAttributes=attributes;using(var f=e.Open())f.WriteByte(1);}
            }
        }
        public static void Run(Action<bool,string> check){
            string root=Path.GetFullPath("Temp/SaveToolApollo/"+Guid.NewGuid().ToString("N")),game="CUSA12345";int user=0x5678;ulong account=987654;
            var console=new BackupDevice{index=0,path=ConsoleBackup.DevicePath(0),identity=1};var usb=new BackupDevice{index=1,path=ConsoleBackup.DevicePath(1),identity=2};
            Directory.CreateDirectory(ConsoleCatalog.At(root,console.path));Func<int,BackupDevice> probe=i=>i==0?console:i==1?usb:null;
            byte[] sfo=SaveToolRecoveryVerification.Sfo(true),from=Encoding.ASCII.GetBytes("PPSA12345"),to=Encoding.ASCII.GetBytes(game);
            for(int i=0;i<=sfo.Length-from.Length;i++)if(sfo.Skip(i).Take(from.Length).SequenceEqual(from))Buffer.BlockCopy(to,0,sfo,i,to.Length);
            byte[] patched=new ExternalSaveMetadata(sfo).ForUser(user,account);
            string zip=ConsoleCatalog.At(root,"/mnt/usb0/SaveToolManager/imports/PS4/"+game+"/apollo.zip");Zip(zip,sfo);byte[] original=File.ReadAllBytes(zip);
            Func<PreviewBackup[]> list=()=>ConsoleBackup.ExternalList(root,user,game,new[]{usb},CancellationToken.None);
            var source=list().Single();check(source.apolloZip&&source.contents.directoryName=="save00"&&source.contents.bytes==1,"Apollo: complete ZIP discovered by internal SFO, including empty game files");
            bool missing=false;try{ConsoleBackup.PrepareExternal(root,user,account,game,source,probe,CancellationToken.None,()=>{});}catch(IOException e){missing=e.Message=="import_apollo_too_large";}check(missing,"Apollo: undersized container metadata rejected before creation");
            var image=new byte[131072];BitConverter.GetBytes(1UL).CopyTo(image,0);BitConverter.GetBytes(20130315UL).CopyTo(image,8);BitConverter.GetBytes(65536).CopyTo(image,32);BitConverter.GetBytes(2UL).CopyTo(image,56);
            var key=new byte[96];Encoding.ASCII.GetBytes("pfsSKKey").CopyTo(key,0);
            string target=ConsoleCatalog.At(root,"/user/home/00005678/savedata/"+game+"/sdimg_save00"),keyPath=Path.Combine(Path.GetDirectoryName(target),"save00.bin");Put(target,image);Put(keyPath,key);
            Func<string,string,string,string,string,int,ulong,Action,byte[]> apply=(p,m,g,t,d,u,a,guard)=>{
                string staged=Path.Combine(Path.GetDirectoryName(p),"apollo");guard();
                check(File.ReadAllBytes(Path.Combine(staged,"nested/progress.dat")).SequenceEqual(new byte[]{77})&&new FileInfo(Path.Combine(staged,"empty.dat")).Length==0,"Apollo: bounded extraction preserves game content and empty files");
                check(!Directory.Exists(Path.Combine(staged,"sce_sys"))&&File.ReadAllBytes(Path.Combine(Path.GetDirectoryName(p),"key.bin")).SequenceEqual(key),"Apollo: foreign security metadata is not staged; own sealed key retained");
                using(var f=File.OpenWrite(p)){f.Position=f.Length-1;f.WriteByte(77);}return patched;
            };
            var prepared=ConsoleBackup.PrepareExternal(root,user,account,game,source,probe,CancellationToken.None,()=>{},null,apply);
            check(!prepared.IsExternal&&prepared.contents.bytes==image.Length&&!Directory.Exists(Path.Combine(prepared.directory,"apollo")),"Apollo: produces a normal own-account backup, no decrypted payload retained after publication");
            check(File.ReadAllBytes(zip).SequenceEqual(original)&&File.ReadAllBytes(target).SequenceEqual(image)&&File.ReadAllBytes(keyPath).SequenceEqual(key),"Apollo: ZIP, live destination and key unchanged by preparation");
            check(ConsoleBackup.List(root,user,game,new[]{console},CancellationToken.None).Length==1,"Apollo: prepared backup persists without source USB");
            int count=1;Action<Action,string> reject=(act,label)=>{bool failed=false;try{act();}catch(IOException){failed=true;}check(failed&&ConsoleBackup.List(root,user,game,new[]{console},CancellationToken.None).Length==count,label);};
            reject(()=>ConsoleBackup.PrepareExternal(root,user,0,game,source,probe,CancellationToken.None,()=>{}),"Apollo: inactive account cannot import");
            console.freeBytes=0;reject(()=>ConsoleBackup.PrepareExternal(root,user,account,game,source,probe,CancellationToken.None,()=>{},null,apply),"Apollo: insufficient workspace space rejected");console.freeBytes=-1;
            bool unplug=false;reject(()=>ConsoleBackup.PrepareExternal(root,user,account,game,source,i=>i==1&&unplug?null:probe(i),CancellationToken.None,()=>{},null,(p,m,g,t,d,u,a,guard)=>{unplug=true;guard();return patched;}),"Apollo: USB removal prevents publication");
            using(var cancel=new CancellationTokenSource()){bool stopped=false;try{ConsoleBackup.PrepareExternal(root,user,account,game,source,probe,cancel.Token,()=>{},null,(p,m,g,t,d,u,a,guard)=>{cancel.Cancel();guard();return patched;});}catch(OperationCanceledException){stopped=true;}check(stopped,"Apollo: cancellation preserves live save");}
            foreach(string bad in new[]{"save00/../../escape","save00/NESTED/PROGRESS.DAT","save00/sce_SYS/evil","other/data","save00/nested","save00/file:stream"}){
                string path=Path.Combine(Path.GetDirectoryName(zip),"bad.zip");Zip(path,sfo,bad);check(list().Length==1,"Apollo: rejects ambiguous or unsafe ZIP entry "+bad);File.Delete(path);
            }
            string link=Path.Combine(Path.GetDirectoryName(zip),"link.zip");Zip(link,sfo,"save00/link",unchecked((int)0xa1ff0000));check(list().Length==1,"Apollo: ZIP symlinks rejected");File.Delete(link);
            byte[] wrong=(byte[])sfo.Clone();for(int i=0;i<=wrong.Length-to.Length;i++)if(wrong.Skip(i).Take(to.Length).SequenceEqual(to))wrong[i+8]=(byte)'6';
            string mismatch=Path.Combine(Path.GetDirectoryName(zip),"wrong.zip");Zip(mismatch,wrong);check(list().Length==1,"Apollo: title mismatch rejected without offering a region conversion");File.Delete(mismatch);
            reject(()=>ConsoleBackup.PrepareExternal(root,user,account,game,source,probe,CancellationToken.None,()=>{},null,(p,m,g,t,d,u,a,guard)=>{throw new IOException("import_unmount_worker_lost");}),"Apollo: uncertain unmount publishes nothing");
            string work=ConsoleCatalog.At(root,"/data/SaveToolManager/import-work");check(Directory.GetFiles(work,"save.img",SearchOption.AllDirectories).Length==1&&Directory.GetFiles(work,"progress.dat",SearchOption.AllDirectories).Length==1,"Apollo: uncertain worker retains private image and payload; normal failures clean up");
            var targetSlot=new PreviewSlot{owner=user,saveTitleId=game,directoryName="save00",imagePath=target,bytes=image.Length};
            var restored=ConsoleBackup.Restore(root,game,targetSlot,prepared,probe,CancellationToken.None,()=>{},(a,b)=>{File.Replace(a,b,null);return 0;});
            check(File.ReadAllBytes(target).Last()==77&&File.ReadAllBytes(Path.Combine(restored.safetyDirectory,"save.img")).SequenceEqual(image),"Apollo: separate restoration uses existing PS4 safety backup and replacement flow");
            string samples="Artifacts/ConsoleIntegration/ApolloSamples";
            if(Directory.Exists(samples))foreach(string sample in Directory.GetFiles(samples,"*.zip")){
                string dst=ConsoleCatalog.At(root,"/mnt/usb0/SaveToolManager/imports/PS4/CUSA41097/"+Path.GetFileName(sample));Put(dst,File.ReadAllBytes(sample));
                var real=ConsoleBackup.ExternalList(root,user,"CUSA41097",new[]{usb},CancellationToken.None).Single(b=>b.externalPath==dst);
                check(real.apolloZip,"Apollo: real export SFO and archive layout accepted: "+Path.GetFileName(sample));
                byte[] realSfo,realData;string payloadName;
                using(var fs=File.OpenRead(sample))using(var z=new ZipArchive(fs,ZipArchiveMode.Read)){
                    var e=z.Entries.Single(x=>x.FullName.EndsWith("/sce_sys/param.sfo"));using(var f=e.Open())using(var ms=new MemoryStream()){f.CopyTo(ms);realSfo=ms.ToArray();}
                    e=z.Entries.Single(x=>x.FullName.EndsWith(".sav"));payloadName=e.FullName.Substring(real.contents.directoryName.Length+1);using(var f=e.Open())using(var ms=new MemoryStream()){f.CopyTo(ms);realData=ms.ToArray();}
                }
                VerifyFresh(check,root,user,account,real,probe,realSfo,realData,payloadName);
                var baseImage=new byte[1048576];Buffer.BlockCopy(image,0,baseImage,0,64);BitConverter.GetBytes(16UL).CopyTo(baseImage,56);Put(real.contents.imagePath,baseImage);Put(Path.Combine(Path.GetDirectoryName(real.contents.imagePath),real.contents.directoryName+".bin"),key);
                var converted=ConsoleBackup.PrepareExternal(root,user,account,"CUSA41097",real,probe,CancellationToken.None,()=>{},null,(p,m,g,t,d,u,a,guard)=>{
                    check(File.ReadAllBytes(Path.Combine(Path.GetDirectoryName(p),"apollo",payloadName)).SequenceEqual(realData),"Apollo: real exported game bytes extracted exactly: "+d);
                    return new ExternalSaveMetadata(realSfo).ForUser(u,a);
                });
                check(converted.contents.directoryName==real.contents.directoryName&&File.ReadAllBytes(real.contents.imagePath).SequenceEqual(baseImage),"Apollo: real ZIP prepares isolated backup for its own slot: "+real.contents.directoryName);
            }
        }
        sealed class Registration : ISaveRegistration {
            public bool fail,committed,disposed;
            public void Commit(){if(fail)throw new IOException("test_registration_failure");committed=true;}
            public void Dispose(){disposed=true;}
        }
        static void VerifyFresh(Action<bool,string> check,string root,int user,ulong account,PreviewBackup source,Func<int,BackupDevice> probe,byte[] sfo,byte[] payload,string payloadName){
            string game=source.gameTitleId,target=source.contents.imagePath,dir=source.contents.directoryName;
            string keyPath=Path.Combine(Path.GetDirectoryName(target),dir+".bin");
            Func<byte[]> psid=()=>Enumerable.Range(1,16).Select(n=>(byte)n).ToArray();
            byte[] expected=new ExternalSaveMetadata(sfo).ForNewPs4(user,account,psid());
            check(new ExternalSaveMetadata(sfo).Ps4ImageBytes==10649600,"Apollo fresh: exact geometry matches actual PS5 backup: "+dir);
            // Independent HMAC vector for OpenPSID 01..10 (Python hashlib/hmac).
            byte[] digest=ConvertHex("3834016834ecf9ff7ff6b2cd85cede97f1008419c83f69b0c4325373eb963053");
            check(Enumerable.Range(0,expected.Length-digest.Length+1).Any(i=>expected.Skip(i).Take(digest.Length).SequenceEqual(digest)),"Apollo fresh: console PSID binding matches independent HMAC vector");
            int calls=0;
            Func<string,string,string,string,string,int,ulong,Action,byte[]> create=(p,m,g,t,d,u,a,guard)=>{
                calls++;guard();string work=Path.GetDirectoryName(p);var request=File.ReadAllBytes(Path.Combine(work,"create-ps4.bin"));
                check(!File.Exists(target)&&!File.Exists(keyPath)&&Encoding.ASCII.GetString(request,0,4)=="STMC"&&BitConverter.ToInt64(request,8)==10649600,"Apollo fresh: request creates private container only");
                check(File.ReadAllBytes(Path.Combine(work,"apollo-meta/param.sfo")).SequenceEqual(expected)&&File.ReadAllBytes(Path.Combine(work,"apollo",payloadName)).SequenceEqual(payload),"Apollo fresh: own metadata and exact exported game payload staged separately");
                var img=new byte[10649600];BitConverter.GetBytes(1UL).CopyTo(img,0);BitConverter.GetBytes(20130315UL).CopyTo(img,8);BitConverter.GetBytes(32768).CopyTo(img,32);BitConverter.GetBytes(325UL).CopyTo(img,56);Put(p,img);
                var key=new byte[96];Encoding.ASCII.GetBytes("pfsSKKey").CopyTo(key,0);key[50]=85;Put(Path.Combine(work,"key.bin"),key);
                return expected;
            };
            Action<Action,string> reject=(act,label)=>{bool failed=false;try{act();}catch(IOException){failed=true;}check(failed&&!File.Exists(target),label);};
            reject(()=>ConsoleBackup.PrepareExternal(root,user,account,game,source,probe,CancellationToken.None,()=>{},null,create,()=>new byte[16]),"Apollo fresh: absent console identity rejected before worker");
            Put(keyPath,new byte[96]);reject(()=>ConsoleBackup.PrepareExternal(root,user,account,game,source,probe,CancellationToken.None,()=>{},null,create,psid),"Apollo fresh: partial local image/key pair protected");File.Delete(keyPath);
            reject(()=>ConsoleBackup.PrepareExternal(root,user,account,game,source,probe,CancellationToken.None,()=>{},null,(p,m,g,t,d,u,a,guard)=>{create(p,m,g,t,d,u,a,guard);return new ExternalSaveMetadata(sfo).ForUser(u,a);},psid),"Apollo fresh: returned metadata must retain console identity binding");
            var prepared=ConsoleBackup.PrepareExternal(root,user,account,game,source,probe,CancellationToken.None,()=>{},null,create,psid);
            check(prepared.recoveryMetadataAvailable&&!File.Exists(target)&&File.Exists(Path.Combine(prepared.directory,"icon0.png"))&&!Directory.Exists(Path.Combine(prepared.directory,"apollo-meta"))&&!File.Exists(Path.Combine(prepared.directory,"create-ps4.bin")),"Apollo fresh: verified restorable backup published with icon; no live slot until confirmation");
            string meta=ConsoleCatalog.At(root,"/user/home/"+user.ToString("x8")+"/savedata_meta/user/"+game+"/sce_bu_"+dir+".sfo");
            var transaction=new Registration{fail=true};
            reject(()=>ConsoleBackup.Restore(root,game,source.contents,prepared,probe,CancellationToken.None,()=>{},null,null,r=>transaction),"Apollo fresh: failed registration rolls back newly created slot");
            check(transaction.disposed&&!transaction.committed&&!File.Exists(keyPath)&&!File.Exists(meta),"Apollo fresh: rollback includes companion key and SFO");
            transaction=new Registration();SaveRegistration row=null;
            var result=ConsoleBackup.Restore(root,game,source.contents,prepared,probe,CancellationToken.None,()=>{},(a,b)=>{throw new Exception("Unexpected existing-slot replace");},null,r=>{row=r;return transaction;});
            check(result.recovered&&transaction.committed&&transaction.disposed&&row.user==user&&row.account==(long)account&&row.blocks==325&&row.sizeKiB==10400&&row.directory==dir&&row.title==game,"Apollo fresh: confirmed restore registers correct owner, slot and geometry");
            check(File.ReadAllBytes(meta).SequenceEqual(expected)&&File.ReadAllBytes(keyPath)[50]==85&&new FileInfo(target).Length==10649600,"Apollo fresh: registered slot contains generated image/key and exact own metadata");
            // Remove only test fixtures before exercising the existing-slot import branch.
            File.Delete(target);File.Delete(keyPath);File.Delete(meta);File.Delete(Path.Combine(Path.GetDirectoryName(meta),dir+"_icon0.png"));
        }
        static byte[] ConvertHex(string value){return Enumerable.Range(0,value.Length/2).Select(i=>Convert.ToByte(value.Substring(i*2,2),16)).ToArray();}
    }
}
