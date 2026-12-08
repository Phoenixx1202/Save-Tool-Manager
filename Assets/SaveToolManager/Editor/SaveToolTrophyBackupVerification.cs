using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Newtonsoft.Json.Linq;
using SaveToolManager.Platform;

namespace SaveToolManager.Editor
{
    public static class SaveToolTrophyBackupVerification
    {
        const int User=0x1234;
        static void Put(string path,byte[] bytes){Directory.CreateDirectory(Path.GetDirectoryName(path));File.WriteAllBytes(path,bytes);}
        static void U32(byte[] b,int p,uint value){for(int i=3;i>=0;i--){b[p+i]=(byte)value;value>>=8;}}
        static byte[] Rename(byte[] b,string set){byte[] from=Encoding.ASCII.GetBytes("NPWR12345_00"),to=Encoding.ASCII.GetBytes(set);for(int i=0;i<=b.Length-from.Length;i++)if(b.Skip(i).Take(from.Length).SequenceEqual(from))Buffer.BlockCopy(to,0,b,i,to.Length);return b;}
        static string Hash(byte[] b){using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(b));}
        static string Tree(string root)=>string.Join("|",Directory.GetFiles(root,"*",SearchOption.AllDirectories).OrderBy(p=>p).Select(p=>p+Hash(File.ReadAllBytes(p))));
        static byte[] Data(string set,bool sparse=false){
            byte[] b=Rename(SaveToolIntegrationVerification.Progress(),set);
            // AccountID in the identity record. Keep it distinct from the profile metadata to prove byte preservation.
            for(int i=0;i<8;i++)b[64+144+16+32+i]=(byte)(i+1);
            using(var sha=SHA256.Create())Buffer.BlockCopy(sha.ComputeHash(b,64,1024),0,b,1088,32);
            if(sparse){Array.Resize(ref b,b.Length+1056);U32(b,36,2);}return b;
        }
        public static void Run(Action<bool,string> check)
        {
            string root=Path.GetFullPath("Temp/TrophyBackupTests/"+Guid.NewGuid().ToString("N")),title="PPSA12345";
            string meta=ConsoleCatalog.At(root,"/system_data/priv/appmeta/"+title),home=ConsoleCatalog.At(root,"/user");
            string[] sets={"NPWR12345_00","NPWR12346_00"};
            Put(Path.Combine(meta,"trophy2/npbind.dat"),Encoding.ASCII.GetBytes(string.Join("\0",sets)));
            foreach(string set in sets){Put(ConsoleCatalog.At(root,"/user/trophy2/nobackup/conf/"+set+"/TROPHY.UCP"),Rename(SaveToolIntegrationVerification.Archive(),set));
                Put(ConsoleCatalog.At(root,"/user/home/00001234/trophy2/nobackup/data/"+set+"/TRPTITLE.DAT"),Data(set,set==sets[1]));}
            var console=new BackupDevice{index=0,identity=10,path=ConsoleBackup.DevicePath(0),freeBytes=1024L*1024*1024};
            var usb=new BackupDevice{index=1,identity=20,path=ConsoleBackup.DevicePath(1),freeBytes=1024L*1024*1024};bool connected=true;
            Func<int,BackupDevice> probe=i=>i==0?console:i==1&&connected?usb:null;
            Directory.CreateDirectory(ConsoleCatalog.At(root,console.path));Directory.CreateDirectory(ConsoleCatalog.At(root,usb.path));
            string before=Tree(home),beforeMeta=Tree(meta);var progress=new List<long>();
            Func<BackupDevice,CancellationToken,Action<long,long>,string> export=(device,cancel,callback)=>ConsoleTrophyBackup.Create(root,title,User,"1111111111111111","1.001.001",new[]{meta},device,probe,cancel,()=>{},callback);
            foreach(var device in new[]{console,usb}){
                progress.Clear();bool early=false;
                string zipPath=export(device,CancellationToken.None,(n,t)=>{progress.Add(n);if(t!=1000000)throw new Exception("Progress denominator");if(n==t)early=!Directory.GetFiles(ConsoleCatalog.At(root,device.path),"*.zip",SearchOption.AllDirectories).Any();});
                check(File.Exists(zipPath)&&zipPath.Replace('\\','/').Contains("trophies/backups/"+title),"Trophy backup: dedicated "+device.Name+" namespace");
                check(progress.First()==0&&progress.Last()==1000000&&progress.Zip(progress.Skip(1),(a,b)=>a<=b).All(v=>v)&&!early,"Trophy backup: monotonic verified completion on "+device.Name);
                using(var file=File.OpenRead(zipPath))using(var zip=new ZipArchive(file,ZipArchiveMode.Read)){
                    JObject m;using(var stream=new StreamReader(zip.GetEntry("trophies.json").Open()))m=JObject.Parse(stream.ReadToEnd());
                    check((string)m["format"]=="SaveToolManager.Trophies"&&(int)m["version"]==1&&(int)m["sourceUserId"]==User&&((JArray)m["sets"]).Count==2,"Trophy backup: distinct versioned format includes all title sets");
                    check(((JArray)m["sets"]).All(s=>(int)s["total"]==3&&(int)s["earned"]==1&&(string)s["accountId"]=="0102030405060708"),"Trophy backup: earned progress and actual source identity retained");
                    check(zip.GetEntry("share.json")==null&&zip.GetEntry("save.img")==null,"Trophy backup: archive contains no save package");
                    foreach(var item in (JArray)m["files"]){
                        string path=(string)item["path"];byte[] bytes;using(var stream=zip.GetEntry(path).Open())using(var output=new MemoryStream()){stream.CopyTo(output);bytes=output.ToArray();}
                        check(bytes.LongLength==(long)item["bytes"]&&Hash(bytes).Replace("-","").ToLowerInvariant()==(string)item["sha256"],"Trophy backup: entry SHA256 and length "+path);
                        if(path.EndsWith("TRPTITLE.DAT")){string set=path.Split('/')[1];check(bytes.SequenceEqual(Data(set,set==sets[1])),"Trophy backup: exact original progress including timestamps and empty pages");}
                    }
                }
            }
            check(Tree(home)==before&&Tree(meta)==beforeMeta,"Trophy backup: both exports leave profile, catalog and bindings byte-identical");
            string usbRoot=ConsoleCatalog.At(root,usb.path);
            Func<int> published=()=>Directory.GetFiles(usbRoot,"*.zip",SearchOption.AllDirectories).Length;
            Action<Action,string> rejected=(action,label)=>{int count=published();bool failed=false;try{action();}catch(Exception e) when(e is IOException||e is InvalidDataException){failed=true;}check(failed&&published()==count,"Trophy backup rejects "+label+" without publishing");};
            foreach(long threshold in new long[]{0,300000,550000,800000})using(var cancel=new CancellationTokenSource()){
                int count=published();bool stopped=false;long last=0;
                try{export(usb,cancel.Token,(n,t)=>{last=n;if(n>=threshold)cancel.Cancel();});}catch(OperationCanceledException){stopped=true;}
                check(stopped&&last<1000000&&published()==count&&!Directory.GetFiles(usbRoot,"*.partial",SearchOption.AllDirectories).Any(),"Trophy backup: cancellation at stage "+threshold+" cleans unpublished archive");
            }
            string dat=ConsoleCatalog.At(root,"/user/home/00001234/trophy2/nobackup/data/"+sets[0]+"/TRPTITLE.DAT"),ucp=ConsoleCatalog.At(root,"/user/trophy2/nobackup/conf/"+sets[0]+"/TROPHY.UCP");
            byte[] original=File.ReadAllBytes(dat),originalCatalog=File.ReadAllBytes(ucp);
            var bad=(byte[])original.Clone();bad[100]^=1;File.WriteAllBytes(dat,bad);
            rejected(()=>export(usb,CancellationToken.None,null),"bad page hash");File.WriteAllBytes(dat,original);
            File.Delete(dat);rejected(()=>export(usb,CancellationToken.None,null),"missing progress");File.WriteAllBytes(dat,original);
            bad=(byte[])original.Clone();U32(bad,64+144+16+40,0x9999);using(var sha=SHA256.Create())Buffer.BlockCopy(sha.ComputeHash(bad,64,1024),0,bad,1088,32);File.WriteAllBytes(dat,bad);
            rejected(()=>export(usb,CancellationToken.None,null),"different source user");File.WriteAllBytes(dat,original);
            File.WriteAllBytes(dat,Data("NPWR99999_00"));rejected(()=>export(usb,CancellationToken.None,null),"different NPWR");File.WriteAllBytes(dat,original);
            File.WriteAllBytes(ucp,new byte[]{1,2,3});rejected(()=>export(usb,CancellationToken.None,null),"invalid catalog");File.WriteAllBytes(ucp,originalCatalog);
            usb.freeBytes=1;rejected(()=>export(usb,CancellationToken.None,null),"insufficient space");usb.freeBytes=1024L*1024*1024;
            bool changed=false;rejected(()=>export(usb,CancellationToken.None,(n,t)=>{if(!changed&&n>=750000){changed=true;File.SetLastWriteTimeUtc(dat,DateTime.UtcNow.AddMinutes(5));}}),"source changed during export");
            rejected(()=>export(usb,CancellationToken.None,(n,t)=>{if(n>=300000)connected=false;}),"USB removed while writing");connected=true;
            check(Tree(home)==before&&Tree(meta)==beforeMeta,"Trophy backup: fault tests do not mutate original trophy bytes");
            check(File.ReadAllText(ConsoleCatalog.At(root,"/data/SaveToolManager/trophies.log")).Contains("complete"),"Trophy backup: dedicated operation log records completion");
        }
    }
}
