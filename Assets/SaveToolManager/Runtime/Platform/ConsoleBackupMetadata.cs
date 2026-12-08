using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace SaveToolManager.Platform
{
    public static partial class ConsoleBackup
    {
#if UNITY_PS5 && !UNITY_EDITOR
        [DllImport("SaveToolPlatform",CallingConvention=CallingConvention.Cdecl)]
        static extern int SaveToolImportReadMetadata(string image,byte[] output,int capacity);
#endif
        static byte[] ReadMetadataBlob(string image)
        {
#if UNITY_PS5 && !UNITY_EDITOR
            var data=new byte[32768];int length=SaveToolImportReadMetadata(image,data,data.Length);
            if(length<20||length>data.Length)throw new IOException("backup_metadata_read_"+length);
            return data.Take(length).ToArray();
#else
            throw new IOException("recovery_metadata_missing");
#endif
        }
        static void MetadataLog(string root,string stage,PreviewSlot slot,string detail)
        {
            if(slot==null)return;
            try{
                string path=Resolve(root,"/data/SaveToolManager/backup.log");NoLinks(root,path);
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.AppendAllText(path,DateTime.UtcNow.ToString("O")+" "+stage+" "+slot.saveTitleId+"/"+slot.directoryName+" "+detail+"\n");
            }catch(IOException){}catch(UnauthorizedAccessException){}
        }
        // The native reader only issues PS5PARAM read ioctls. No mount, resign,
        // worker launch or write ioctl. Its path guard accepts private copies only.
        static byte[] ReadPs5RecoveryMetadata(string root,string game,PreviewSlot slot,string source,Func<int,BackupDevice> probe,Action guard,Func<string,byte[]> reader)
        {
            string work=null,copy=null;
            try{
                guard();NoLinks(root,source);long bytes;
                if(!ConsoleSaves.IsPs5Image(source,out bytes))throw new IOException("backup_invalid_image");
                var volume=probe(0);if(volume==null||volume.identity==0)throw new IOException("backup_device_changed");
                if(volume.freeBytes>=0&&volume.freeBytes<bytes+2*1024*1024)throw new IOException("backup_no_space");
                Action stable=()=>{guard();var current=probe(0);if(current==null||current.identity!=volume.identity)throw new IOException("backup_device_changed");};
                string stamp=Stamp(source),digest=Hash(source,bytes,stable,null);
                work=Resolve(root,"/data/SaveToolManager/import-work/"+Guid.NewGuid().ToString("N"));NoLinks(root,work);Directory.CreateDirectory(work);
                copy=Path.Combine(work,"save.img");
                CopyRestoreFile(root,source,copy,bytes,digest,stable);
                MetadataLog(root,"metadata-read",slot,"private PS5PARAM copy");
                stable();byte[] sfo=(reader??ReadMetadataBlob)(copy);stable();
                if(Stamp(source)!=stamp||Hash(source,bytes,stable,null)!=digest||Hash(copy,bytes,stable,null)!=digest)throw new IOException("backup_source_changed");
                ValidateRecoverySfo(sfo,slot,game);
                MetadataLog(root,"metadata-verified",slot,"bytes="+sfo.Length);
                return sfo;
            }catch(Exception e){MetadataLog(root,"metadata-failed",slot,e.Message);throw;}
            finally{
                // Never recursively remove a job, mount point or unknown file.
                if(copy!=null)try{NoLinks(root,copy);if(File.Exists(copy))File.Delete(copy);}catch(IOException){}catch(UnauthorizedAccessException){}
                if(work!=null)try{NoLinks(root,work);Directory.Delete(work,false);}catch(IOException){}catch(UnauthorizedAccessException){}
            }
        }
        static void ValidateRecoverySfo(byte[] sfo,PreviewSlot slot,string game)
        {
            var metadata=new ExternalSaveMetadata(sfo);
            metadata.Validate(game,slot.saveTitleId,slot.directoryName);
            metadata.ValidateOwner(slot.owner);
            RecoveryMetadata(sfo,slot,game,"");
        }
    }
}
