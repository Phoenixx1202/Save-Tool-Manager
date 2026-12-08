using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using SaveToolManager.Platform;

namespace SaveToolManager.Editor
{
    public static class SaveToolRecoveryVerification
    {
        sealed class Transaction : ISaveRegistration { public bool committed,disposed,fail;public void Commit(){if(fail)throw new IOException("registration_failure");committed=true;} public void Dispose(){disposed=true;} }
        internal static byte[] Sfo(bool paramsUser=false){
            var fields=new Dictionary<string,byte[]>{{"TITLE_ID",Encoding.UTF8.GetBytes("PPSA12345\0")},{"SAVEDATA_DIRECTORY",Encoding.UTF8.GetBytes("save00\0")},{"MAINTITLE",Encoding.UTF8.GetBytes("Jogo\0")},{"SUBTITLE",Encoding.UTF8.GetBytes("Capítulo recuperado\0")},{"DETAIL",Encoding.UTF8.GetBytes("Progresso original\0")},{"SAVEDATA_BLOCKS",BitConverter.GetBytes(2L)},{"SYSTEM_BLOCKS",BitConverter.GetBytes(1L)},{"ACCOUNT_ID",BitConverter.GetBytes(123456L)},{"SAVEDATA_LIST_PARAM",BitConverter.GetBytes(3)},{"USER_ID",BitConverter.GetBytes(0x1234)}};
            if(paramsUser){fields.Remove("USER_ID");var p=new byte[0x70];Buffer.BlockCopy(BitConverter.GetBytes(0x1234),0,p,4,4);Buffer.BlockCopy(Encoding.ASCII.GetBytes("PPSA12345"),0,p,0x3c,9);fields.Add("PARAMS",p);}
            int keyStart=20+16*fields.Count,dataStart=keyStart+fields.Keys.Sum(s=>s.Length+1);var output=new byte[dataStart+fields.Values.Sum(b=>b.Length)];
            Action<int,uint> put=(at,n)=>Buffer.BlockCopy(BitConverter.GetBytes(n),0,output,at,4);
            put(0,0x46535000);put(4,0x101);put(8,(uint)keyStart);put(12,(uint)dataStart);put(16,(uint)fields.Count);int key=0,pos=0,i=0;
            foreach(var field in fields){int at=20+16*i++;Buffer.BlockCopy(BitConverter.GetBytes((ushort)key),0,output,at,2);put(at+4,(uint)field.Value.Length);put(at+8,(uint)field.Value.Length);put(at+12,(uint)pos);byte[] name=Encoding.ASCII.GetBytes(field.Key+"\0");Buffer.BlockCopy(name,0,output,keyStart+key,name.Length);Buffer.BlockCopy(field.Value,0,output,dataStart+pos,field.Value.Length);key+=name.Length;pos+=field.Value.Length;}
            return output;
        }
        public static void Run(Action<bool,string> check){
            string root=Path.GetFullPath("Temp/SaveToolRecoveryTests/"+Guid.NewGuid().ToString("N"));
            string source=ConsoleCatalog.At(root,"/user/home/00001234/savedata_prospero/PPSA12345/sdimg_save00");Directory.CreateDirectory(Path.GetDirectoryName(source));
            byte[] image=File.ReadAllBytes(SaveToolSaveVerification.VerifiedSlots[0].imagePath);File.WriteAllBytes(source,image);
            string meta=ConsoleCatalog.At(root,"/user/home/00001234/savedata_prospero_meta/user/PPSA12345/sce_bu_save00.sfo");Directory.CreateDirectory(Path.GetDirectoryName(meta));File.WriteAllBytes(meta,Sfo());
            var slot=new PreviewSlot{owner=0x1234,saveTitleId="PPSA12345",directoryName="save00",imagePath=source,bytes=image.Length,name="Capítulo",kind="Save do PS5"};
            var console=new BackupDevice{index=0,identity=10,path=ConsoleBackup.DevicePath(0)};var usb=new BackupDevice{index=1,identity=20,path=ConsoleBackup.DevicePath(1)};
            Directory.CreateDirectory(ConsoleCatalog.At(root,console.path));Directory.CreateDirectory(ConsoleCatalog.At(root,usb.path));
            Func<int,BackupDevice> probe=i=>i==0?console:i==1?usb:null;
            ConsoleBackup.Create(root,"PPSA12345",slot,console,probe,CancellationToken.None);ConsoleBackup.Create(root,"PPSA12345",slot,usb,probe,CancellationToken.None);
            File.Delete(source);File.Delete(meta);var game=new PreviewGame{id="PPSA12345",saveSlots=new PreviewSlot[0]};
            ConsoleBackup.AttachInventory(root,slot.owner,new[]{game},new[]{console,usb},CancellationToken.None);
            check(game.saveCount==0&&game.backupCount==2&&game.saveSlots.Length==1&&game.saveSlots[0].backupOnly,"Recovery: deleted slot stays visible through Console and USB backups without counting as a live save");
            var foreign=new PreviewGame{id="PPSA12345"};ConsoleBackup.AttachInventory(root,slot.owner+1,new[]{foreign},new[]{usb},CancellationToken.None);check(foreign.backupCount==0,"Recovery: backup inventory remains profile isolated");
            var backup=ConsoleBackup.List(root,slot.owner,game.id,new[]{usb},CancellationToken.None).Single();
            var transaction=new Transaction();SaveRegistration row=null;
            var result=ConsoleBackup.Restore(root,game.id,game.saveSlots[0],backup,probe,CancellationToken.None,()=>{},(a,b)=>{throw new Exception("Existing-slot replace must not run");},null,r=>{row=r;return transaction;});
            check(result.recovered&&transaction.committed&&transaction.disposed&&File.ReadAllBytes(source).SequenceEqual(image)&&File.ReadAllBytes(meta).SequenceEqual(Sfo()),"Recovery: recreates encrypted image and exact metadata before registering the slot");
            check(row.user==slot.owner&&row.title==slot.saveTitleId&&row.directory==slot.directoryName&&row.account==123456&&row.sub=="Capítulo recuperado","Recovery: registration uses verified original SFO fields");
            check(!result.slot.backupOnly&&result.slot.name=="Capítulo recuperado","Recovery: returned slot becomes live after registration");
            File.Delete(source);File.Delete(meta);transaction=new Transaction{fail=true};bool failed=false;
            try{ConsoleBackup.Restore(root,game.id,slot,backup,probe,CancellationToken.None,()=>{},null,null,r=>transaction);}catch(IOException){failed=true;}
            check(failed&&transaction.disposed&&!transaction.committed&&!File.Exists(source)&&!File.Exists(meta),"Recovery: failed registration rolls back newly published files");
            using(var cancel=new CancellationTokenSource()){failed=false;try{ConsoleBackup.Restore(root,game.id,slot,backup,probe,cancel.Token,()=>{},null,(phase,n,total)=>cancel.Cancel(),r=>new Transaction());}catch(OperationCanceledException){failed=true;}check(failed&&!File.Exists(source),"Recovery: cancellation never publishes a partial save");}
            File.WriteAllBytes(meta,new byte[]{1,2,3});failed=false;try{ConsoleBackup.Restore(root,game.id,slot,backup,probe,CancellationToken.None,()=>{},null,null,r=>new Transaction());}catch(IOException){failed=true;}
            check(failed&&!File.Exists(source)&&File.ReadAllBytes(meta).SequenceEqual(new byte[]{1,2,3}),"Recovery: residual metadata is never overwritten");File.Delete(meta);
            byte[] invalid=Sfo();invalid[8]=255;failed=false;try{ConsoleBackup.RecoveryMetadata(invalid,slot,game.id,"db");}catch(IOException){failed=true;}check(failed,"Recovery: malformed SFO offsets are rejected");
            check(!Directory.GetFiles(Path.GetDirectoryName(source),".stm-recover-*").Any(),"Recovery: temporary files cleaned after failure");
            File.WriteAllBytes(source,image);File.WriteAllBytes(meta,Sfo());var legacy=ConsoleBackup.Create(root,game.id,slot,console,probe,CancellationToken.None);File.Delete(source);File.Delete(meta);
            var legacyManifest=Newtonsoft.Json.Linq.JObject.Parse(legacy.manifest);var legacyFiles=(Newtonsoft.Json.Linq.JArray)legacyManifest["files"];
            legacyFiles.First(e=>(string)e["file"]=="param.sfo").Remove();legacyManifest.Remove("canRecoverDeleted");File.Delete(Path.Combine(legacy.directory,"param.sfo"));File.WriteAllText(Path.Combine(legacy.directory,"backup.json"),legacyManifest.ToString());
            var incomplete=ConsoleBackup.List(root,slot.owner,game.id,new[]{console},CancellationToken.None).Single(b=>b.directory==legacy.directory);
            failed=false;try{ConsoleBackup.Restore(root,game.id,slot,incomplete,probe,CancellationToken.None,()=>{},null,null,r=>new Transaction());}catch(IOException e){failed=e.Message=="recovery_metadata_missing";}
            check(failed&&!File.Exists(source),"Recovery: legacy backup without original metadata stays listed but cannot create a fake registered slot");
        }
    }
}
