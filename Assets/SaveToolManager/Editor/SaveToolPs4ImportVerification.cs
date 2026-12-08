using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Newtonsoft.Json.Linq;
using SaveToolManager.Platform;

namespace SaveToolManager.Editor
{
    public static class SaveToolPs4ImportVerification
    {
        static void Put(string path,byte[] bytes){Directory.CreateDirectory(Path.GetDirectoryName(path));File.WriteAllBytes(path,bytes);}
        static byte[] Sfo(){
            byte[] b=SaveToolRecoveryVerification.Sfo(true),from=Encoding.ASCII.GetBytes("PPSA12345"),to=Encoding.ASCII.GetBytes("CUSA12345");
            for(int i=0;i<=b.Length-from.Length;i++)if(b.Skip(i).Take(from.Length).SequenceEqual(from))Buffer.BlockCopy(to,0,b,i,to.Length);
            return b;
        }
        public static void Run(Action<bool,string> check){
            string root=Path.GetFullPath("Temp/SaveToolPs4Import/"+Guid.NewGuid().ToString("N")),game="CUSA12345";
            int user=0x5678;ulong account=987654;
            var image=new byte[131072];BitConverter.GetBytes(1UL).CopyTo(image,0);BitConverter.GetBytes(20130315UL).CopyTo(image,8);BitConverter.GetBytes(65536).CopyTo(image,32);BitConverter.GetBytes(2UL).CopyTo(image,56);
            var key=new byte[96];Encoding.ASCII.GetBytes("pfsSKKey").CopyTo(key,0);key[50]=71;
            string source=ConsoleCatalog.At(root,"/user/home/00001234/savedata/"+game+"/sdimg_save00"),sourceKey=Path.Combine(Path.GetDirectoryName(source),"save00.bin");Put(source,image);Put(sourceKey,key);
            Put(ConsoleCatalog.At(root,"/user/home/00001234/username.dat"),Encoding.UTF8.GetBytes("Origem PS4\0"));
            string target=ConsoleCatalog.At(root,"/user/home/00005678/savedata/"+game+"/save00"),targetKey=Path.Combine(Path.GetDirectoryName(target),"save00.bin");var own=(byte[])image.Clone();own[own.Length-1]=33;Put(target,own);Put(targetKey,key);
            byte[] sfo=Sfo(),patched=new ExternalSaveMetadata(sfo).ForUser(user,account);new ExternalSaveMetadata(patched).Validate(game,game,"save00");
            var row=ConsoleBackup.RecoveryMetadata(patched,new PreviewSlot{owner=user,saveTitleId=game,directoryName="save00"},game,"");
            check(row.account==(long)account&&new ExternalSaveMetadata(patched).GameId==game&&!patched.SequenceEqual(sfo),"PS4 import: indexed ACCOUNT_ID/PARAMS ownership changed, CUSA binding retained");
            BackupDevice console=new BackupDevice{index=0,identity=10,path=ConsoleBackup.DevicePath(0)},usb=new BackupDevice{index=1,identity=20,path=ConsoleBackup.DevicePath(1)};
            Directory.CreateDirectory(ConsoleCatalog.At(root,console.path));Directory.CreateDirectory(ConsoleCatalog.At(root,usb.path));
            Func<int,BackupDevice> probe=i=>i==0?console:i==1?usb:null;
            var sourceSlot=new PreviewSlot{owner=0x1234,saveTitleId=game,directoryName="save00",imagePath=source,bytes=image.Length,name="Progresso PS4",kind="Save do PS4"};
            var usbCopy=ConsoleBackup.Create(root,game,sourceSlot,usb,probe,CancellationToken.None);
            ConsoleBackup.Create(root,game,sourceSlot,console,probe,CancellationToken.None);
            var live=ConsoleBackup.ExternalList(root,user,game,new[]{console},CancellationToken.None);
            check(live.Length==2&&live.All(b=>b.contents.owner==user&&b.contents.imagePath==target&&b.sourceUser==0x1234)&&live.Any(b=>b.externalKeyPath==sourceKey),"PS4 import: other profile live pair and Console backup offered separately for current user");
            var external=ConsoleBackup.ExternalList(root,user,game,new[]{usb},CancellationToken.None).Single();
            check(external.source=="USB 1"&&external.sourceProfile=="Origem PS4"&&external.externalKeyPath==Path.Combine(usbCopy.directory,"key.bin"),"PS4 import: USB source identifies profile, image and companion key");
            check(ConsoleBackup.ExternalList(root,0x1234,game,new[]{usb},CancellationToken.None).Length==0&&ConsoleBackup.List(root,user,game,new[]{usb},CancellationToken.None).Length==0,"PS4 import: own sources are not duplicated as external and foreign sources cannot restore directly");
            check(ConsoleBackup.ExternalList(root,user,"PPSA12345",new[]{console,usb},CancellationToken.None).Length==0,"PS4 import: title/platform filtering does not mix CUSA with PPSA");
            var catalog=ConsoleBackup.AttachInventory(root,user,new PreviewGame[0],new[]{usb},CancellationToken.None);
            check(catalog.Length==1&&catalog[0].platform=="PS4"&&catalog[0].externalCount==1&&catalog[0].saveCount==0,"PS4 import: foreign USB is visible without installed game or destination slot inventory");
            Func<string,string,string,string,string,int,ulong,Action,byte[]> resign=(p,m,g,t,d,u,a,guard)=>{
                guard();check(p!=source&&p!=target&&File.ReadAllBytes(p).SequenceEqual(image)&&File.ReadAllBytes(Path.Combine(Path.GetDirectoryName(p),"key.bin")).SequenceEqual(key),"PS4 import: worker receives only verified private image/key copies");
                using(var f=File.OpenWrite(p)){f.Position=f.Length-1;f.WriteByte(77);}return new ExternalSaveMetadata(sfo).ForUser(u,a);
            };
            var prepared=ConsoleBackup.PrepareExternal(root,user,account,game,external,probe,CancellationToken.None,()=>{},null,resign);
            var manifest=JObject.Parse(File.ReadAllText(Path.Combine(prepared.directory,"backup.json")));
            check(!prepared.IsExternal&&prepared.contents.owner==user&&prepared.recoveryMetadataAvailable&&(int)manifest["version"]==2&&(string)manifest["platform"]=="PS4"&&(string)manifest["originalKeyFileName"]=="save00.bin", "PS4 import: verified version 2 backup published for destination account, with separate restore");
            check(File.ReadAllBytes(source).SequenceEqual(image)&&File.ReadAllBytes(sourceKey).SequenceEqual(key)&&File.ReadAllBytes(target).SequenceEqual(own)&&File.ReadAllBytes(targetKey).SequenceEqual(key)&&File.ReadAllBytes(Path.Combine(usbCopy.directory,"save.img")).SequenceEqual(image),"PS4 import: both live users and original USB pair unchanged after preparation");
            check(ConsoleBackup.List(root,user,game,new[]{console},CancellationToken.None).Length==1,"PS4 import: prepared backup survives relisting without USB");
            var targetSlot=new PreviewSlot{owner=user,saveTitleId=game,directoryName="save00",imagePath=target,bytes=own.Length,name="Destino",kind="Save do PS4"};
            var restored=ConsoleBackup.Restore(root,game,targetSlot,prepared,probe,CancellationToken.None,()=>{},(a,b)=>{File.Replace(a,b,null);return 0;});
            check(File.ReadAllBytes(target).Last()==77&&File.ReadAllBytes(targetKey).SequenceEqual(key)&&File.ReadAllBytes(Path.Combine(restored.safetyDirectory,"save.img")).SequenceEqual(own),"PS4 import: separate own-account restore installs prepared pair and preserves pre-restore safety backup");
            int published=ConsoleBackup.List(root,user,game,new[]{console},CancellationToken.None).Length;
            Action<Action,string> reject=(action,label)=>{bool failed=false;try{action();}catch(IOException){failed=true;}check(failed&&ConsoleBackup.List(root,user,game,new[]{console},CancellationToken.None).Length==published,label);};
            reject(()=>ConsoleBackup.PrepareExternal(root,user,0,game,external,probe,CancellationToken.None,()=>{}),"PS4 import: inactive account rejected before mounting");
            reject(()=>ConsoleBackup.PrepareExternal(root,user,account,game,external,probe,CancellationToken.None,()=>{},null,(p,m,g,t,d,u,a,guard)=>sfo),"PS4 import: worker result with source ownership cannot be published");
            reject(()=>ConsoleBackup.PrepareExternal(root,user,account,game,external,probe,CancellationToken.None,()=>{},null,(p,m,g,t,d,u,a,guard)=>{throw new IOException("import_worker_error_-12013");}),"PS4 import: key decryption failure publishes no backup");
            reject(()=>ConsoleBackup.PrepareExternal(root,user,account,game,external,probe,CancellationToken.None,()=>{},null,(p,m,g,t,d,u,a,guard)=>{var b=(byte[])key.Clone();b[50]++;File.WriteAllBytes(Path.Combine(Path.GetDirectoryName(p),"key.bin"),b);return patched;}),"PS4 import: worker must preserve the sealed companion key");
            string usbKey=external.externalKeyPath;var stamp=File.GetLastWriteTimeUtc(usbKey);var tampered=(byte[])key.Clone();tampered[50]++;
            File.WriteAllBytes(usbKey,tampered);File.SetLastWriteTimeUtc(usbKey,stamp);bool mounted=false;
            reject(()=>ConsoleBackup.PrepareExternal(root,user,account,game,external,probe,CancellationToken.None,()=>{},null,(p,m,g,t,d,u,a,guard)=>{mounted=true;return patched;}),"PS4 import: manifest catches changed key even with unchanged timestamp/size");check(!mounted,"PS4 import: corrupt key is rejected before worker launch");File.WriteAllBytes(usbKey,key);File.SetLastWriteTimeUtc(usbKey,stamp);
            bool unplugged=false;reject(()=>ConsoleBackup.PrepareExternal(root,user,account,game,external,i=>i==1&&unplugged?null:probe(i),CancellationToken.None,()=>{},null,(p,m,g,t,d,u,a,guard)=>{unplugged=true;guard();return patched;}),"PS4 import: USB removal prevents publication");
            using(var cancel=new CancellationTokenSource()){bool stopped=false;try{ConsoleBackup.PrepareExternal(root,user,account,game,external,probe,cancel.Token,()=>{},null,(p,m,g,t,d,u,a,guard)=>{cancel.Cancel();guard();return patched;});}catch(OperationCanceledException){stopped=true;}check(stopped,"PS4 import: cancellation after copying preserves source pair");}
            reject(()=>ConsoleBackup.PrepareExternal(root,user,account,game,external,probe,CancellationToken.None,()=>{},null,(p,m,g,t,d,u,a,guard)=>{throw new IOException("import_unmount_worker_lost");}),"PS4 import: uncertain unmount cannot publish a prepared backup");
            string work=ConsoleCatalog.At(root,"/data/SaveToolManager/import-work");check(Directory.GetFiles(work,"key.bin",SearchOption.AllDirectories).Length==1&&Directory.GetFiles(work,"save.img",SearchOption.AllDirectories).Length==1,"PS4 import: uncertain mount preserves BOTH private files; safe failures clean both");
            string raw=ConsoleCatalog.At(root,"/mnt/usb0/SaveToolManager/imports/PS4/"+game+"/sdimg_save00");Put(raw,image);
            check(ConsoleBackup.ExternalList(root,user,game,new[]{usb},CancellationToken.None).Length==1,"PS4 imports layout: image without companion key is not offered");Put(Path.Combine(Path.GetDirectoryName(raw),"save00.bin"),key);
            check(ConsoleBackup.ExternalList(root,user,game,new[]{usb},CancellationToken.None).Length==2,"PS4 imports layout: direct CUSA image/key pair discovered alongside foreign backup");
            var rawSource=ConsoleBackup.ExternalList(root,user,game,new[]{usb},CancellationToken.None).Single(b=>b.externalPath==raw);
            var rawPrepared=ConsoleBackup.PrepareExternal(root,user,account,game,rawSource,probe,CancellationToken.None,()=>{},null,resign);
            check(rawPrepared.contents.saveTitleId==game&&File.ReadAllBytes(raw).SequenceEqual(image),"PS4 imports layout: direct pair prepares same-user backup without altering input");
            string real="Artifacts/ConsoleIntegration/RestoreDiagnostics/20261207T192236Z/usb-param.sfo";
            if(File.Exists(real)){byte[] bytes=File.ReadAllBytes(real),adapted=new ExternalSaveMetadata(bytes).ForUser(user,account);var meta=new ExternalSaveMetadata(adapted);meta.Validate("CUSA51872","CUSA51872","sce_sdmemory");var r=ConsoleBackup.RecoveryMetadata(adapted,new PreviewSlot{owner=user,saveTitleId="CUSA51872",directoryName="sce_sdmemory"},"CUSA51872","");check(r.account==(long)account&&bytes.SequenceEqual(File.ReadAllBytes(real)),"PS4 import: real console SFO accepts indexed account patch without changing original sample");}
        }
    }
}
