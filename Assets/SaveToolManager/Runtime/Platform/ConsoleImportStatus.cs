using System;
using System.IO;
using System.Text;
using Newtonsoft.Json.Linq;

namespace SaveToolManager.Platform
{
    public static partial class ConsoleBackup
    {
        // UI receipt only. Leave backup manifests/hashes immutable. Bind status
        // to owner and exact manifest, so another import starts as pending.
        static string ImportReceipt(string root,int user,string hash){
            if(user<=0||string.IsNullOrEmpty(hash)||hash.Length!=64||!System.Linq.Enumerable.All(hash,Uri.IsHexDigit))throw new IOException("import_status_invalid");
            return Resolve(root,"/data/SaveToolManager/import-state/"+user.ToString("x8")+"/"+hash.ToLowerInvariant()+".json");
        }
        static bool ImportWasApplied(string root,int user,string hash){
            try{
                string path=ImportReceipt(root,user,hash);NoLinks(root,path);
                if(!File.Exists(path))return false;
                var m=JObject.Parse(Encoding.UTF8.GetString(ConsoleCatalog.ReadBounded(path,4096)));
                return (int?)m["userId"]==user&&(string)m["manifestHash"]==hash&&(bool?)m["applied"]==true;
            }catch(Exception e) when(e is IOException||e is UnauthorizedAccessException||e is Newtonsoft.Json.JsonException||e is ArgumentException||e is FormatException||e is InvalidCastException||e is OverflowException){return false;}
        }
        public static bool MarkImportApplied(string root,PreviewBackup backup){
            if(backup==null||backup.IsExternal||!backup.imported)return true;
            backup.importApplied=true;string temp=null;
            try{
                string path=ImportReceipt(root,backup.contents.owner,backup.manifestHash);NoLinks(root,path);Directory.CreateDirectory(Path.GetDirectoryName(path));
                temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
                var m=new JObject{["userId"]=backup.contents.owner,["manifestHash"]=backup.manifestHash,["applied"]=true,["appliedUtc"]=DateTime.UtcNow.ToString("O")};
                byte[] bytes=Encoding.UTF8.GetBytes(m.ToString());using(var f=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){f.Write(bytes,0,bytes.Length);f.Flush(true);}
                if(File.Exists(path)){
                    if(ImportWasApplied(root,backup.contents.owner,backup.manifestHash))return true;
                    File.Delete(path);
                }
                File.Move(temp,path);temp=null;return true;
            }catch(Exception e) when(e is IOException||e is UnauthorizedAccessException||e is ArgumentException){return false;}
            finally{if(temp!=null)try{NoLinks(root,temp);if(File.Exists(temp))File.Delete(temp);}catch(IOException){}catch(UnauthorizedAccessException){}}
        }
    }
}
