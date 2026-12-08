using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using UnityEngine;

namespace SaveToolManager.Platform
{
    [Serializable] public sealed class ConsoleAccount
    {
        public int user,slot,flags;
        public string accountId,type,name;
        public ProfileActivation State {get{return flags==4098||type=="np"?ProfileActivation.Active:ProfileActivation.Inactive;}}
    }
    public static class ConsoleAccountActivation
    {
#if UNITY_PS5 && !UNITY_EDITOR
        [DllImport("SaveToolPlatform",CallingConvention=CallingConvention.Cdecl)]static extern int SaveToolReadActivation(int user,out int slot,out int flags,out ulong id,[Out]byte[] type,[Out]byte[] name);
        [DllImport("SaveToolPlatform",CallingConvention=CallingConvention.Cdecl)]static extern int SaveToolActivateAccount(int user,int slot,int flags,ulong id,[MarshalAs(UnmanagedType.LPStr)]string type,[MarshalAs(UnmanagedType.LPStr)]string name);
#endif
        public static ConsoleAccount Read(int user,out string error)
        {
            error=null;
#if UNITY_PS5 && !UNITY_EDITOR
            if(user<=0||user!=ConsolePlatform.ActiveUser()){error="active_user_changed";return null;}
            if(!LegacyJailbreakClient.HasSystemAccess()){error="system_access_unavailable";return null;}
            try{
                var type=new byte[17];var name=new byte[33];int slot,flags;ulong id;
                int code=SaveToolReadActivation(user,out slot,out flags,out id,type,name);
                if(code!=0){error="0x"+code.ToString("X8");return null;}
                return new ConsoleAccount{user=user,slot=slot,flags=flags,accountId=id.ToString("X16"),type=Decode(type),name=Decode(name)};
            }catch(Exception e){error=e.GetType().Name;return null;}
#else
            error="console_only";return null;
#endif
        }
        static string Decode(byte[] bytes){int end=Array.IndexOf(bytes,(byte)0);return Encoding.UTF8.GetString(bytes,0,end<0?bytes.Length:end);}
        public static string Activate(ConsoleAccount expected)
        {
#if UNITY_PS5 && !UNITY_EDITOR
            if(expected==null||expected.user!=ConsolePlatform.ActiveUser())return "active_user_changed";
            if(!ConsolePlatform.StorageReady||!LegacyJailbreakClient.HasSystemAccess())return "storage_unavailable";
            string error;var current=Read(expected.user,out error);if(current==null)return error;
            if(JsonUtility.ToJson(current)!=JsonUtility.ToJson(expected))return "account_changed";
            if(current.State==ProfileActivation.Active)return null;
            try{
                // Durable original snapshot before registry writes; preserve every attempt separately.
                string directory=Path.Combine(ConsoleStorage.DataDirectory,"activation");Directory.CreateDirectory(directory);
                string path=Path.Combine(directory,expected.user.ToString("X8")+"-"+Guid.NewGuid().ToString("N")+".json");
                var bytes=Encoding.UTF8.GetBytes(JsonUtility.ToJson(current,true));
                using(var file=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None)){file.Write(bytes,0,bytes.Length);file.Flush(true);}
                if(File.ReadAllText(path,Encoding.UTF8)!=Encoding.UTF8.GetString(bytes))return "backup_failed";
                if(expected.user!=ConsolePlatform.ActiveUser())return "active_user_changed";
                ulong id=Convert.ToUInt64(expected.accountId,16);
                int code=SaveToolActivateAccount(expected.user,expected.slot,expected.flags,id,expected.type,expected.name);
                if(code==-11008)return "rollback_failed";
                if(code!=0)return "0x"+code.ToString("X8");
                var verified=Read(expected.user,out error);
                return verified!=null&&verified.State==ProfileActivation.Active?null:error??"verification_failed";
            }catch(Exception e){return e.GetType().Name;}
#else
            return "console_only";
#endif
        }
    }
}
