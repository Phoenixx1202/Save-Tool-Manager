using System;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
namespace SaveToolManager.Editor
{
    public static class SaveToolReleaseVerification
    {
        [MenuItem("Save Tool Manager/Preview Update Notification")]
        static void PreviewNotification()
        {
            var ui=UnityEngine.Object.FindObjectOfType<SaveToolCanvas>();
            if(!Application.isPlaying||ui==null){
                EditorUtility.DisplayDialog("Update notification preview","Enter Play Mode with the Save Tool Manager scene open, then run this command again.","OK");
                return;
            }
            Version current;
            if(!SaveToolReleases.TryVersion(Application.version,out current))current=new Version(1,0,0);
            int major=current.Major,minor=current.Minor,patch=current.Build+1;
            if(patch>999){patch=0;minor++;}
            if(minor>999){minor=0;major++;}
            string version=major+"."+minor.ToString("D3")+"."+patch.ToString("D3");
            if(!ui.PreviewSimulateUpdate(version))
                EditorUtility.DisplayDialog("Update notification preview","Return to the main library and close any open panel before simulating the notification.","OK");
            else Debug.Log("[STM] Editor-only update notification preview: "+version+". No release was downloaded or installed.");
        }
        [MenuItem("Save Tool Manager/Verify Live Release Check")]
        static async void VerifyLiveRelease()
        {
            string path="Artifacts/UpdateCheck/live-release.log";
            System.IO.Directory.CreateDirectory("Artifacts/UpdateCheck");
            SaveToolTls.Initialize();
            string installed=Application.version;
            using(var cancel=new System.Threading.CancellationTokenSource(20000)){
                var result=await System.Threading.Tasks.Task.Run(()=>SaveToolReleaseTransport.Check(installed,cancel.Token,path));
                string text="state="+result.state+" failure="+result.failure+" current="+installed+" latest="+result.version+" roots="+SaveToolTls.RootCount;
                System.IO.File.WriteAllText("Artifacts/UpdateCheck/live-release-result.txt",DateTime.UtcNow.ToString("O")+"\n"+text);
                if(result.state!=ReleaseCheckState.Current&&result.state!=ReleaseCheckState.Available)Debug.LogError("[STM] Live release check: "+text);
                else Debug.Log("[STM] Live release check PASS: "+text);
            }
        }
        static string Release(string tag,bool draft=false,bool preview=false)=>new JObject{["tag_name"]=tag,["draft"]=draft,["prerelease"]=preview,["name"]="An unrelated release title"}.ToString();
        public static void Run(Action<bool,string> check)
        {
            Func<string,ReleaseCheckResult> evaluate=json=>SaveToolReleases.Evaluate(200,json,"1.000.000");
            check(evaluate(Release("1.000.001")).state==ReleaseCheckState.Available,"Releases: patch update");
            check(evaluate(Release("1.001.000")).state==ReleaseCheckState.Available,"Releases: minor update");
            check(evaluate(Release("2.000.000")).state==ReleaseCheckState.Available,"Releases: major update");
            check(SaveToolReleases.Evaluate(200,Release("1.010.000"),"1.009.999").state==ReleaseCheckState.Available,"Releases: numeric comparison across padded components");
            check(evaluate(Release("v1.0.0")).state==ReleaseCheckState.Current&&SaveToolReleases.DisplayVersion("01.000.000")=="1.000.000","Releases: equivalent package/short/v-prefixed versions");
            check(evaluate(Release("0.999.999")).state==ReleaseCheckState.Current,"Releases: never suggest downgrading to marked-latest older version");
            check(evaluate(Release("9.000.000",true)).state==ReleaseCheckState.NoRelease&&evaluate(Release("9.000.000",false,true)).state==ReleaseCheckState.NoRelease,"Releases: draft and prerelease excluded");
            foreach(string invalid in new[]{"latest","1.000.000-beta","1.000.000\n","1.1000.000","1","<b>2.0.0</b>","1.2.3.4","999.0.0"}){
                check(evaluate(Release(invalid)).state==ReleaseCheckState.Unavailable,"Releases: invalid tag does not report current or update: "+invalid);
            }
            foreach(string invalid in new[]{"{","[]","{}","{\"tag_name\":\"2.000.000\",\"draft\":\"false\",\"prerelease\":false}",Release("2.0.0")+"{}","{\"draft\":false,\"draft\":true}"})
                check(evaluate(invalid).state==ReleaseCheckState.Unavailable,"Releases: malformed response rejected");
            check(evaluate(new string(' ',SaveToolReleases.MaxResponseBytes+1)).state==ReleaseCheckState.Unavailable,"Releases: response bound");
            check(SaveToolReleases.Evaluate(200,Release("2.0.0"),"invalid").state==ReleaseCheckState.Unavailable,"Releases: unknown installed version cannot compare");
            check(SaveToolReleases.Evaluate(404,null,"1.0").state==ReleaseCheckState.NoRelease,"Releases: no public release is not up-to-date");
            check(SaveToolReleases.Evaluate(0,null,"1.0").retrySeconds==300&&SaveToolReleases.Evaluate(500,null,"1.0").state==ReleaseCheckState.Unavailable,"Releases: offline/server error retry");
            check(SaveToolReleases.Evaluate(429,null,"1.0","7200").retrySeconds==7200&&SaveToolReleases.Evaluate(403,null,"1.0").retrySeconds==3600,"Releases: rate limit backoff");
            check(SaveToolReleases.Evaluate(429,null,"1.0","999999").retrySeconds==86400&&SaveToolReleases.Evaluate(429,null,"1.0","-1").retrySeconds==3600,"Releases: retry bounds");
            string language=SaveToolLanguage.Override;
            try{foreach(string locale in new[]{"pt-BR","en-US","es-ES"}){
                SaveToolLanguage.Override=locale;SaveToolLanguage.Initialize();
                var result=evaluate(Release("1.001.000"));string text=SaveToolReleases.StatusText(result);
                check(text.Contains("1.001.000")&&!text.Contains("{0}")&&(locale=="pt-BR"||!text.Contains("Disponível")),"Releases: localized status "+locale);
            }}finally{SaveToolLanguage.Override=language;SaveToolLanguage.Initialize();}
            check(SaveToolReleases.DisplayVersion(Application.version)==SaveToolReleases.DisplayVersion((string)JObject.Parse(System.IO.File.ReadAllText("param.json"))["contentVersion"]),"Releases: installed version matches package metadata");
            SaveToolTls.Initialize();
            check(SaveToolTls.Ready&&SaveToolTls.RootCount>0,"Releases: explicit trust roots retained for TLS");
            using(var stream=new System.IO.MemoryStream(System.Text.Encoding.UTF8.GetBytes("{\"draft\":false}")))
                check(SaveToolReleaseTransport.ReadBody(stream,15,System.Threading.CancellationToken.None)=="{\"draft\":false}","Releases: bounded UTF-8 response");
            foreach(int mode in new[]{0,1,2,3,4}){
                bool rejected=false;
                try{
                    byte[] bytes=mode==0?new byte[SaveToolReleases.MaxResponseBytes+1]:mode==4?new byte[]{0xc3,0x28}:new byte[10];
                    using(var stream=new System.IO.MemoryStream(bytes))
                    using(var cancel=new System.Threading.CancellationTokenSource()){
                        if(mode==3)cancel.Cancel();
                        SaveToolReleaseTransport.ReadBody(stream,mode==1?11:mode==2?SaveToolReleases.MaxResponseBytes+1:-1,cancel.Token);
                    }
                }catch(System.IO.IOException){rejected=true;}catch(OperationCanceledException){rejected=true;}catch(System.Text.DecoderFallbackException){rejected=true;}
                check(rejected,"Releases: reject oversized, truncated, advertised oversized, cancelled and invalid UTF-8 response "+mode);
            }
            check(SaveToolReleaseTransport.Classify(new System.Net.WebException("dns",System.Net.WebExceptionStatus.NameResolutionFailure))==ReleaseFailure.Connection,"Releases: DNS classified separately");
            check(SaveToolReleaseTransport.Classify(new System.Net.WebException("tls",System.Net.WebExceptionStatus.TrustFailure))==ReleaseFailure.Certificate,"Releases: certificate failure classified separately");
            check(SaveToolReleaseTransport.Classify(new System.Net.WebException("timeout",System.Net.WebExceptionStatus.Timeout))==ReleaseFailure.Timeout,"Releases: timeout classified separately");
            check(SaveToolReleaseTransport.Check("1.001.001",new System.Threading.CancellationToken(true),null).failure==ReleaseFailure.Cancelled,"Releases: cancelled request never starts network");
            string diagnostic=System.IO.Path.GetFullPath("Temp/release-test.log");
            System.IO.File.WriteAllText(diagnostic,new string('x',256*1024+1));
            SaveToolReleaseTransport.Log(diagnostic,"line1\r\nline2");
            check(new System.IO.FileInfo(diagnostic).Length<4096&&System.IO.File.ReadAllLines(diagnostic).Length==1,"Releases: diagnostics bounded and single-line");

        }
    }
}
