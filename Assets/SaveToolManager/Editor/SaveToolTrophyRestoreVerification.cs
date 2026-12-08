using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Security.Cryptography;
using Newtonsoft.Json.Linq;
using SaveToolManager.Platform;

namespace SaveToolManager.Editor
{
    public static class SaveToolTrophyRestoreVerification
    {
        static string Target(string root,int user,string set)=>ConsoleCatalog.At(root,"/user/home/"+user.ToString("x8")+"/trophy2/nobackup/data/"+set+"/TRPTITLE.DAT");
        const int Source=0x1234,Destination=0x2345;
        static void Put(byte[] b,int p,ulong v,int n=4){for(int i=n-1;i>=0;i--){b[p+i]=(byte)v;v>>=8;}}
        static void Write(string p,byte[] b){Directory.CreateDirectory(Path.GetDirectoryName(p));File.WriteAllBytes(p,b);}
        internal static byte[] Data(string set,int user,ulong account,bool earned)
        {
            int[] kinds={1,2,0x100,0x300,0x400,0x500,0x600,0x700,0x800},sizes={0x30,0x60,0x40,0x480,0x90,0xc0,0x1f0,0xb0,0x50};
            int[] counts={1,1,1,1,1,3,1,1,3};int length=0x150;for(int i=0;i<9;i++)length+=(sizes[i]+16)*counts[i];var data=new byte[(length+1023)/1024*1024];
            Put(data,0,0x54325444);Put(data,4,0x10000);Put(data,8,9);int offset=0x150;
            for(int i=0;i<9;i++){
                int desc=48+i*32;Put(data,desc,(uint)kinds[i]);Put(data,desc+4,(uint)sizes[i]);Put(data,desc+12,(uint)counts[i]);Put(data,desc+16,(uint)offset,8);
                for(int j=0;j<counts[i];j++){int record=offset+j*(sizes[i]+16),body=record+16;Put(data,record,(uint)kinds[i]);Put(data,record+4,(uint)sizes[i]);
                    if(kinds[i]==2){Put(data,body+32,account,8);Put(data,body+40,(uint)user);}
                    if(kinds[i]==0x300)Buffer.BlockCopy(Encoding.ASCII.GetBytes(set),0,data,body,12);
                    if(kinds[i]==0x800){Put(data,body,(uint)new[]{2,9,15}[j]);Put(data,body+4,(uint)(earned&&j==1?1:0));if(earned&&j==1)Put(data,body+16,62135596800000000UL+1700000000000000UL,8);}
                }offset+=(sizes[i]+16)*counts[i];
            }
            var raw=new byte[64+data.Length/1024*1056];Put(raw,0,0x54325044);Put(raw,4,0x10000);Put(raw,8,1056,8);Put(raw,32,(uint)(data.Length/1024),8);
            using(var sha=SHA256.Create())for(int i=0;i<data.Length/1024;i++){Buffer.BlockCopy(data,i*1024,raw,64+i*1056,1024);Buffer.BlockCopy(sha.ComputeHash(data,i*1024,1024),0,raw,64+i*1056+1024,32);}return raw;
        }
        static byte[] Catalog(string set){var raw=SaveToolIntegrationVerification.Archive();byte[] old=Encoding.ASCII.GetBytes("NPWR12345_00"),next=Encoding.ASCII.GetBytes(set);for(int i=0;i<=raw.Length-12;i++)if(raw.Skip(i).Take(12).SequenceEqual(old))Buffer.BlockCopy(next,0,raw,i,12);return raw;}
        public static void Run(Action<bool,string> check)
        {
            string root=Path.GetFullPath("Temp/TrophyRestoreTests/"+Guid.NewGuid().ToString("N")),title="PPSA12345",set="NPWR12345_00",set2="NPWR12346_00";
            var sets=new[]{set,set2};string meta=ConsoleCatalog.At(root,"/system_data/priv/appmeta/"+title);
            Write(Path.Combine(meta,"trophy2/npbind.dat"),Encoding.ASCII.GetBytes(string.Join("\0",sets)));
            foreach(string id in sets){Write(ConsoleCatalog.At(root,"/user/trophy2/nobackup/conf/"+id+"/TROPHY.UCP"),Catalog(id));Write(Target(root,Source,id),Data(id,Source,0x1111,true));Write(Target(root,Destination,id),Data(id,Destination,0x2222,false));}
            var console=new BackupDevice{index=0,path=ConsoleBackup.DevicePath(0),identity=10,freeBytes=1024L*1024*1024};var usb=new BackupDevice{index=1,path=ConsoleBackup.DevicePath(1),identity=20,freeBytes=1024L*1024*1024};bool connected=true;
            Directory.CreateDirectory(ConsoleCatalog.At(root,console.path));Directory.CreateDirectory(ConsoleCatalog.At(root,usb.path));Func<int,BackupDevice> probe=i=>i==0?console:i==1&&connected?usb:null;
            string zip=ConsoleTrophyBackup.Create(root,title,Source,"0000000000001111","1.001.001",new[]{meta},usb,probe,CancellationToken.None,()=>{});
            var packages=ConsoleTrophyPackage.List(root,title,new[]{console,usb},CancellationToken.None);check(packages.Length==1&&packages[0].sourceUser==Source,"Trophy restore: backup from another account is discoverable");var selected=packages[0];
            Func<TrophyRestorePlan> prepare=()=>ConsoleTrophyRestore.Prepare(root,title,Destination,0x2222,selected,new[]{meta},probe,CancellationToken.None,()=>{});
            Func<string,string,int> replace=(stage,target)=>{File.Replace(stage,target,null);return 0;};
            Action reset=()=>{foreach(string id in sets)Write(Target(root,Destination,id),Data(id,Destination,0x2222,false));};
            Func<bool> original=()=>sets.All(id=>File.ReadAllBytes(Target(root,Destination,id)).SequenceEqual(Data(id,Destination,0x2222,false)));
            Action<Action,string> reject=(action,label)=>{bool failed=false;try{action();}catch(Exception e) when(e is IOException||e is InvalidDataException||e is OperationCanceledException){failed=true;}check(failed,"Trophy restore rejects "+label);};
            var plan=prepare();check(plan.currentEarned==0&&plan.earned==2&&plan.total==6,"Trophy restore: zero-earned destination is eligible and confirmation counts are real");
            foreach(var item in plan.items){var layout=ConsoleTrophyProgress.Read(item.after,item.set,Destination);check(layout.account==0x2222,"Trophy restore: adapted destination account");check(!item.after.SequenceEqual(item.before),"Trophy restore: source progress replaces destination");}
            string journal=ConsoleTrophyRestore.Apply(root,plan,()=>{},CancellationToken.None,replace);check(File.Exists(Path.Combine(journal,"complete")),"Trophy restore: durable completed journal");
            check(plan.items.All(i=>File.ReadAllBytes(i.target).SequenceEqual(i.after)),"Trophy restore: all destination sets read back exactly");
            check(plan.items.All(i=>File.ReadAllBytes(Path.Combine(journal,i.set+".dat")).SequenceEqual(i.before)),"Trophy restore: original destination safety copies retained");
            check(sets.All(id=>File.ReadAllBytes(Target(root,Source,id)).SequenceEqual(Data(id,Source,0x1111,true))),"Trophy restore: original account remains unchanged");
            check(sets.All(id=>File.ReadAllBytes(ConsoleCatalog.At(root,"/user/trophy2/nobackup/conf/"+id+"/TROPHY.UCP")).SequenceEqual(Catalog(id))),"Trophy restore: shared catalogs never overwritten");
            // Simulate a process loss after some replacements: recover from the durable journal.
            File.Delete(Path.Combine(journal,"complete"));Write(plan.items[1].target,plan.items[1].before);ConsoleTrophyRestore.Recover(root,Destination,replace,()=>{});
            check(original()&&File.Exists(Path.Combine(journal,"rolled-back")),"Trophy restore: restart recovers a partially committed multi-set operation");
            plan=prepare();int calls=0;reject(()=>ConsoleTrophyRestore.Apply(root,plan,()=>{},CancellationToken.None,(a,b)=>++calls==2?-55:replace(a,b)),"second-set commit failure");check(original(),"Trophy restore: failure rolls first committed set back");
            plan=prepare();using(var cancel=new CancellationTokenSource()){reject(()=>ConsoleTrophyRestore.Apply(root,plan,()=>{},cancel.Token,replace,(n,t)=>{if(n>=50)cancel.Cancel();}),"cancellation after first set");check(original(),"Trophy restore: cancellation rolls all destination files back");}
            plan=prepare();var changed=Data(set,Destination,0x2222,true);Write(plan.items[0].target,changed);reject(()=>ConsoleTrophyRestore.Apply(root,plan,()=>{},CancellationToken.None,replace),"changed destination since review");check(File.ReadAllBytes(plan.items[0].target).SequenceEqual(changed),"Trophy restore: changed destination is not overwritten");reset();
            string target=Target(root,Destination,set);File.Delete(target);reject(()=>prepare(),"unregistered destination");reset();
            string cat=ConsoleCatalog.At(root,"/user/trophy2/nobackup/conf/"+set+"/TROPHY.UCP");Write(cat,new byte[]{1,2,3});reject(()=>prepare(),"incompatible catalog");Write(cat,Catalog(set));
            Write(target,Data(set,Source,0x1111,false));reject(()=>prepare(),"destination owned by another local user");reset();
            connected=false;reject(()=>prepare(),"removed USB");connected=true;
            console.freeBytes=1;reject(()=>prepare(),"insufficient console space");console.freeBytes=1024L*1024*1024;
            reject(()=>ConsoleTrophyRestore.Prepare(root,title,Destination,0x2222,selected,new[]{meta},probe,CancellationToken.None,()=>{throw new OperationCanceledException();}),"active account changed");
            var inactive=ConsoleTrophyProgress.Adapt(Data(set,Source,0x1111,true),set,Source,Destination,0);
            check(ConsoleTrophyProgress.Read(inactive,set,Destination).account==0,"Trophy restore: inactive destination identity is supported");
            var same=ConsoleTrophyProgress.Adapt(Data(set,Source,0x1111,true),set,Source,Source,0x1111);
            check(same.SequenceEqual(Data(set,Source,0x1111,true)),"Trophy restore: same-account adaptation preserves every byte");
            plan=prepare();calls=0;reject(()=>ConsoleTrophyRestore.Apply(root,plan,()=>{},CancellationToken.None,(a,b)=>++calls>=2?-55:replace(a,b)),"interrupted rollback");
            ConsoleTrophyRestore.Recover(root,Destination,replace,()=>{});check(original(),"Trophy restore: next launch finishes interrupted rollback");
            var corrupt=Data(set,Source,0x1111,true);corrupt[90]^=1;reject(()=>ConsoleTrophyProgress.Adapt(corrupt,set,Source,Destination,0x2222),"corrupted progress hash");
            string badZip=Path.Combine(Path.GetDirectoryName(zip),"invalid.zip");using(var f=File.Create(badZip))using(var z=new ZipArchive(f,ZipArchiveMode.Create)){using(var s=z.CreateEntry("trophies.json").Open()){var b=Encoding.UTF8.GetBytes("{}");s.Write(b,0,b.Length);}z.CreateEntry("../TRPTITLE.DAT");z.CreateEntry("bad");}
            reject(()=>ConsoleTrophyPackage.Inspect(root,title,badZip,usb),"invalid/traversal package");
            check(ConsoleTrophyPackage.List(root,title,new[]{usb},CancellationToken.None).Length==1,"Trophy restore: invalid archives do not hide valid backups");
            check(original(),"Trophy restore: rejected preparations leave destination unchanged");
            check(File.ReadAllText(ConsoleCatalog.At(root,"/data/SaveToolManager/trophies.log")).Contains("restore-complete"),"Trophy restore: operation stages recorded in trophies.log");
        }
    }
}
