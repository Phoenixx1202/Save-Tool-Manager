using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace SaveToolManager.Platform
{
    public static class ConsolePlatform
    {
        public const string TitleId="PPSA42702";
        public static bool StorageReady {get;private set;}
        public static string StorageError {get;private set;}
        public static string UserName(int user,bool allowNative=true)
        {
#if UNITY_PS5 && !UNITY_EDITOR
            if(user<=0||user==255)return "";
            try{for(int slot=0;slot<4;slot++){
                var details=UnityEngine.PS5.PS5Input.RefreshUsersDetails(slot,UnityEngine.PS5.PS5Input.UserDetailsRefreshFlags.Name);
                if(details.status==1&&details.userId==user&&!string.IsNullOrWhiteSpace(details.userName))return details.userName.Trim();
            }}catch(Exception e){Debug.LogWarning("[STM] Unity profile name: "+e.GetType().Name);}
            if(!allowNative)return "";
            try{var bytes=new byte[256];int code=SaveToolReadUserName(user,bytes,bytes.Length);if(code==0){int length=Array.IndexOf(bytes,(byte)0);return System.Text.Encoding.UTF8.GetString(bytes,0,length<0?bytes.Length:length);}
                Debug.LogWarning("[STM] User name unavailable: 0x"+code.ToString("X8"));
            }catch(Exception e){Debug.LogWarning("[STM] Profile: "+e.GetType().Name);}
#endif
            return "";
        }
        public static int ActiveUser()
        {
#if UNITY_PS5 && !UNITY_EDITOR
            try{
                int single=-1,count=0;
                for(int slot=0;slot<4;slot++){
                    var user=UnityEngine.PS5.PS5Input.RefreshUsersDetails(slot,UnityEngine.PS5.PS5Input.UserDetailsRefreshFlags.Nothing);
                    if(user.status!=1||user.userId<=0||user.userId==255)continue;
                    if(user.primaryUser)return user.userId;
                    if(single!=user.userId){single=user.userId;count++;}
                }
                if(count==1)return single;
            }catch(Exception e){Debug.LogWarning("[STM] user: "+e.GetType().Name);}
#endif
            return -1;
        }
        public static string StoredUserName(int user)
        {
#if UNITY_PS5 && !UNITY_EDITOR
            // Worker-safe native lookup, including profiles that are not logged in.
            if(user<=0||user==255)return "";
            try{var bytes=new byte[256];if(SaveToolReadUserName(user,bytes,bytes.Length)==0){int n=Array.IndexOf(bytes,(byte)0);return System.Text.Encoding.UTF8.GetString(bytes,0,n<0?bytes.Length:n).Trim();}}catch(Exception){}
#endif
            return "";
        }
        public static async Task<bool> Access(CancellationToken cancel)
        {
            StorageReady=false;StorageError=null;
#if UNITY_PS5 && !UNITY_EDITOR
            return await Task.Run(async()=>{
                bool access=LegacyJailbreakClient.HasSystemAccess()||await LegacyJailbreakClient.RequestAsync(GetPid(),TitleId,m=>Debug.Log("[STM] "+m),cancel);
                cancel.ThrowIfCancellationRequested();
                if(!access){Debug.LogWarning("[STM] LegacyJB: system access unavailable; /data was not prepared.");return false;}
                Debug.Log("[STM] LegacyJB: system access confirmed.");
                Debug.Log("[STM] Service resolver: existing modules / Sysmodule / legacy fallback; worker runtime v0.43.");
                string error;
                StorageReady=ConsoleStorage.Prepare(ConsoleStorage.DataDirectory,true,cancel,out error);StorageError=error;
                if(StorageReady){
                    Debug.Log("[STM] Storage write verified: "+ConsoleStorage.DataDirectory);
                    try{Debug.Log("[STM] System-service binding failures: "+SaveToolProbeServices()+". Details: /data/SaveToolManager/services.log");}
                    catch(Exception e){Debug.LogWarning("[STM] Service probe: "+e.GetType().Name);}
                }
                else Debug.LogWarning("[STM] Storage unavailable: "+error);
                // Like Spectrum, a private-storage failure must not hide readable installed titles.
                return true;
            },cancel);
#else
            await Task.CompletedTask;return false;
#endif
        }
#if UNITY_PS5 && !UNITY_EDITOR
        [DllImport("__Internal",EntryPoint="getpid",CallingConvention=CallingConvention.Cdecl)]static extern int GetPid();
        [DllImport("SaveToolPlatform",CallingConvention=CallingConvention.Cdecl)]static extern int DuskLaunchInstalledTitle([MarshalAs(UnmanagedType.LPStr)]string title,int user);
        [DllImport("SaveToolPlatform",CallingConvention=CallingConvention.Cdecl)]static extern int SaveToolReadUserName(int user,[Out]byte[] output,int capacity);
        [DllImport("SaveToolPlatform",CallingConvention=CallingConvention.Cdecl)]static extern int SaveToolExitToHome();
        [DllImport("SaveToolPlatform",CallingConvention=CallingConvention.Cdecl)]static extern int SaveToolProbeServices();
#endif
        public static string ExitToHome()
        {
#if UNITY_PS5 && !UNITY_EDITOR
            try{int code=SaveToolExitToHome();return code>=0?null:"0x"+code.ToString("X8");}
            catch(Exception e){return e.GetType().Name;}
#else
            // Editor verification must never close Unity or the user's desktop applications.
            return "console_only";
#endif
        }
        public static string Launch(string title,int expectedUser)
        {
            if(!SaveToolInstalledReader.IsPs5Title(title)||title==TitleId)return "invalid_title";
#if UNITY_PS5 && !UNITY_EDITOR
            int user=ActiveUser();if(user<=0||user!=expectedUser)return "active_user_changed";
            if(!LegacyJailbreakClient.HasSystemAccess())return "system_access_unavailable";
            try {int code=DuskLaunchInstalledTitle(title,user);return code>=0||code==unchecked((int)0x80940010)?null:"0x"+code.ToString("X8");}
            catch(Exception e){return e.GetType().Name;}
#else
            return "console_only";
#endif
        }
    }
}
