using System;
using System.IO;
using System.Text;
using System.Threading;

namespace SaveToolManager.Platform
{
    public static class ConsoleStorage
    {
        public const string DataDirectory="/data/SaveToolManager";

        // Called after Legacy confirms access. The alternate root is for local tests.
        public static bool Prepare(string directory,bool systemAccess,CancellationToken cancel,out string error)
        {
            error=null;cancel.ThrowIfCancellationRequested();
            if(!systemAccess){error="system_access_unavailable";return false;}
            try{
                Directory.CreateDirectory(directory);
                cancel.ThrowIfCancellationRequested();
                string path=Path.Combine(directory,"startup.txt");
                string contents="Save Tool Manager "+ConsolePlatform.TitleId+"\n"+DateTime.UtcNow.ToString("O")+"\nLegacyJB: system access confirmed\n";
                File.WriteAllText(path,contents,new UTF8Encoding(false));
                if(File.ReadAllText(path)!=contents)throw new IOException("startup_verification_failed");
                cancel.ThrowIfCancellationRequested();
                return true;
            }catch(Exception e) when(e is IOException||e is UnauthorizedAccessException||e is System.Security.SecurityException){error=e.GetType().Name+": "+e.Message;return false;}
        }
    }
}
