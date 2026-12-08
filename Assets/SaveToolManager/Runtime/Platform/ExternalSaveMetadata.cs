using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Security.Cryptography;

namespace SaveToolManager.Platform
{
    // Patch fields by their indexed keys, never by offsets guessed from another save.
    public sealed class ExternalSaveMetadata
    {
        readonly byte[] data;
        readonly Dictionary<string,Tuple<int,int>> fields=new Dictionary<string,Tuple<int,int>>();
        public ExternalSaveMetadata(byte[] source){
            if(source==null||source.Length<20||source.Length>32768)throw new IOException("import_metadata_invalid");
            data=(byte[])source.Clone();
            long keys=U32(8),values=U32(12),count=U32(16);
            if(U32(0)!=0x46535000||count>512||keys<20+count*16||keys>=values||values>data.Length)throw new IOException("import_metadata_invalid");
            var ranges=new List<Tuple<long,long>>();
            for(int i=0;i<count;i++){
                int at=20+i*16;long key=keys+BitConverter.ToUInt16(data,at),size=U32(at+4),capacity=U32(at+8),pos=values+U32(at+12);
                if(key>=values||size>capacity||pos>data.Length||capacity>data.Length-pos)throw new IOException("import_metadata_invalid");
                int end=(int)key;while(end<values&&data[end]!=0)end++;
                if(end==values||end-key>128)throw new IOException("import_metadata_invalid");
                string name=Encoding.ASCII.GetString(data,(int)key,end-(int)key);
                if(fields.ContainsKey(name)||ranges.Any(r=>pos<r.Item2&&pos+capacity>r.Item1))throw new IOException("import_metadata_invalid");
                ranges.Add(Tuple.Create(pos,pos+capacity));fields.Add(name,Tuple.Create((int)pos,(int)size));
            }
        }
        long U32(int at)=>BitConverter.ToUInt32(data,at);
        Tuple<int,int> Field(string key,int minimum){if(!fields.TryGetValue(key,out var f)||f.Item2<minimum)throw new IOException("import_metadata_invalid");return f;}
        public string Text(string key){if(!fields.TryGetValue(key,out var f))return "";return Encoding.UTF8.GetString(data,f.Item1,f.Item2).TrimEnd('\0');}
        public string GameId {get{if(!fields.TryGetValue("PARAMS",out var f)||f.Item2<0x45)return Text("TITLE_ID");return Encoding.ASCII.GetString(data,f.Item1+0x3c,9);}}
        public string Title=>Text("TITLE_ID");
        public string Directory=>Text("SAVEDATA_DIRECTORY");
        public long Ps4ImageBytes {
            get {
                var f=Field("SAVEDATA_BLOCKS",8);if(f.Item2!=8)throw new IOException("import_apollo_invalid");
                ulong blocks=BitConverter.ToUInt64(data,f.Item1);
                if(blocks==0||blocks>32768)throw new IOException("import_apollo_too_large");
                return (long)blocks*32768;
            }
        }
        public byte[] ForNewPs4(int user,ulong account,byte[] openPsid){
            if(!SaveToolInstalledReader.IsPs4Title(Title))throw new IOException("import_apollo_invalid");
            if(openPsid==null||openPsid.Length!=16||openPsid.All(b=>b==0))throw new IOException("import_console_identity_unavailable");
            var result=ForUser(user,account);var p=Field("PARAMS",0x70);
            // PS4 PARAMS embeds HMAC-SHA256(OpenPSID), not the raw console ID.
            // Layout/algorithm: Apollo PS4 source/sfo.c (sfo_patch_psid).
            using(var hmac=new HMACSHA256(new byte[]{0x13,0xd1,0xdf,0x06,0x75,0xc9,0xfd,0x95,0x0a,0x17,0xe5,0x64,0xc2,0x77,0x7f,0x2c}))
                Buffer.BlockCopy(hmac.ComputeHash(openPsid),0,result,p.Item1+8,32);
            return result;
        }
        public void Validate(string game,string title,string directory){
            if(GameId!=game||Title!=title||Directory!=directory)throw new IOException("import_title_mismatch");
            Field("ACCOUNT_ID",8);
            if(!fields.ContainsKey("USER_ID")&&!fields.ContainsKey("PARAMS"))throw new IOException("import_metadata_invalid");
        }
        public void ValidateOwner(int user){
            if(user<=0||user==255)throw new IOException("recovery_account_mismatch");
            bool found=false;
            if(fields.ContainsKey("USER_ID")){var f=Field("USER_ID",4);if(f.Item2!=4||BitConverter.ToInt32(data,f.Item1)!=user)throw new IOException("recovery_account_mismatch");found=true;}
            if(fields.ContainsKey("PARAMS")){var f=Field("PARAMS",8);if(BitConverter.ToInt32(data,f.Item1+4)!=user)throw new IOException("recovery_account_mismatch");found=true;}
            if(!found)throw new IOException("recovery_metadata_missing");
        }
        public byte[] ForUser(int user,ulong account){
            if(user<=0||user==255||account==0)throw new IOException("import_account_inactive");
            var result=(byte[])data.Clone();var a=Field("ACCOUNT_ID",8);
            if(a.Item2!=8)throw new IOException("import_metadata_invalid");
            Buffer.BlockCopy(BitConverter.GetBytes(account),0,result,a.Item1,8);
            bool patched=false;
            if(fields.ContainsKey("USER_ID")){var u=Field("USER_ID",4);if(u.Item2!=4)throw new IOException("import_metadata_invalid");Buffer.BlockCopy(BitConverter.GetBytes(user),0,result,u.Item1,4);patched=true;}
            if(fields.ContainsKey("PARAMS")){var p=Field("PARAMS",8);Buffer.BlockCopy(BitConverter.GetBytes(user),0,result,p.Item1+4,4);patched=true;}
            if(!patched)throw new IOException("import_metadata_invalid");return result;
        }
    }
}
