using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

namespace SaveToolManager.Platform
{
    // Only ownership bytes and page digests may change. No unlock/merge operation.
    public static class ConsoleTrophyProgress
    {
        public sealed class Layout { public byte[] data; public int identity; public string schema,catalogIdentity; public ulong account; }
        static uint U32(byte[] b,int p)=>(uint)b[p]<<24|(uint)b[p+1]<<16|(uint)b[p+2]<<8|b[p+3];
        static ulong U64(byte[] b,int p)=>(ulong)U32(b,p)<<32|U32(b,p+4);
        static void Put(byte[] b,int p,ulong value,int bytes){for(int i=bytes-1;i>=0;i--){b[p+i]=(byte)value;value>>=8;}}
        static InvalidDataException Invalid()=>new InvalidDataException("trophy_restore_layout");
        public static Layout Read(byte[] raw,string set,int user)
        {
            HashSet<int> ids;SaveToolTrophyArchive.Progress(raw,set,user,out ids);
            if(U32(raw,8)!=0||U32(raw,32)!=0)throw Invalid();
            var data=new byte[(raw.Length-64)/1056*1024];
            for(int i=0;i<data.Length/1024;i++)Buffer.BlockCopy(raw,64+i*1056,data,i*1024,1024);
            if(U32(data,4)!=0x10000)throw Invalid();
            int count=checked((int)U32(data,8)),identity=-1;var seen=new HashSet<uint>();var ranges=new List<Tuple<int,int>>();var schema=new List<string>();string catalogIdentity=null;
            for(int i=0;i<count;i++){
                int p=48+i*32;uint kind=U32(data,p);int size=checked((int)U32(data,p+4)),n=checked((int)U32(data,p+12)),offset=checked((int)U64(data,p+16));
                if(!seen.Add(kind)||size<1||n<1)throw Invalid();
                int end=checked(offset+(size+16)*n);if(ranges.Any(r=>offset<r.Item2&&end>r.Item1))throw Invalid();ranges.Add(Tuple.Create(offset,end));
                for(int j=0;j<n;j++){int record=offset+j*(size+16);if(U32(data,record)!=kind||U32(data,record+4)!=size)throw Invalid();}
                if(kind==0x100){if(n!=1||size!=0x40)throw Invalid();catalogIdentity=BitConverter.ToString(data,offset+16,20);}
                if(kind==2){if(n!=1||size!=0x60)throw Invalid();identity=offset+16+32;}
                schema.Add(kind+":"+size+":"+n+":"+offset);
            }
            if(identity<0||catalogIdentity==null||!seen.Contains(0x100)||!seen.Contains(0x300)||!seen.Contains(0x800))throw Invalid();
            return new Layout{data=data,identity=identity,account=U64(data,identity),schema=string.Join("|",schema),catalogIdentity=catalogIdentity};
        }
        public static byte[] Adapt(byte[] original,string set,int sourceUser,int targetUser,ulong account)
        {
            if(targetUser<=0||targetUser==255)throw Invalid();
            var before=Read(original,set,sourceUser);var output=(byte[])original.Clone();
            Put(before.data,before.identity,account,8);Put(before.data,before.identity+8,(uint)targetUser,4);
            var pages=new HashSet<int>();for(int i=0;i<12;i++){int logical=before.identity+i,page=logical/1024;output[64+page*1056+logical%1024]=before.data[logical];pages.Add(page);}
            using(var sha=SHA256.Create())foreach(int page in pages){int offset=64+page*1056;Buffer.BlockCopy(sha.ComputeHash(output,offset,1024),0,output,offset+1024,32);}
            var after=Read(output,set,targetUser);if(after.account!=account||after.schema!=before.schema)throw Invalid();
            for(int i=0;i<output.Length;i++)if(output[i]!=original[i]){
                int p=i-64,page=p/1056,at=p%1056,logical=page*1024+at;
                if(p<0||!(at<1024&&logical>=before.identity&&logical<before.identity+12||at>=1024&&pages.Contains(page)))throw Invalid();
            }
            HashSet<int> a,b;var x=SaveToolTrophyArchive.Progress(original,set,sourceUser,out a);var y=SaveToolTrophyArchive.Progress(output,set,targetUser,out b);
            if(!a.SetEquals(b)||x.Count!=y.Count||x.Any(t=>!y.ContainsKey(t.Key)||y[t.Key]!=t.Value))throw Invalid();
            return output;
        }
    }
}
