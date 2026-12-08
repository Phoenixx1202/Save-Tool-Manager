using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;

namespace SaveToolManager
{
    public sealed partial class SaveToolCanvas
    {
        Task<ReleaseCheckResult> releaseTask;
        CancellationTokenSource releaseCancellation;
        bool releaseStopped;
        ReleaseCheckResult releaseResult=new ReleaseCheckResult{state=ReleaseCheckState.NotChecked};
        readonly HashSet<string> releaseNotices=new HashSet<string>(StringComparer.Ordinal);
        string pendingReleaseNotice;
        float nextReleaseCheck;
        Text releaseLabel;

        void DrawReleaseStatus(RectTransform parent)
        {
            releaseLabel=Label(parent,"Update status",SaveToolReleases.StatusText(releaseResult),1136,978,700,30,16,releaseResult.state==ReleaseCheckState.Available?Accent:Muted,TextAnchor.MiddleRight,false);
            releaseLabel.supportRichText=false;
        }
        void SetReleaseResult(ReleaseCheckResult result)
        {
            releaseResult=result;
            if(releaseLabel!=null){releaseLabel.text=SaveToolReleases.StatusText(result);releaseLabel.color=result.state==ReleaseCheckState.Available?Accent:Muted;}
            pendingReleaseNotice=result.state==ReleaseCheckState.Available&&!releaseNotices.Contains(result.version)?result.version:null;
        }
        void TickReleaseCheck()
        {
            if(!consoleData||exitPending||launchPending)return;
            if(releaseTask!=null){
                if(releaseTask.IsCompleted){
                    try{
                        var result=releaseTask.GetAwaiter().GetResult();
                        if(!releaseStopped){
                            if(result.failure==ReleaseFailure.Cancelled)result.failure=ReleaseFailure.Timeout;
                            SetReleaseResult(result);nextReleaseCheck=Time.realtimeSinceStartup+result.retrySeconds;
                        }
                    }catch(Exception e){if(!releaseStopped)ReleaseCheckFailed(e);}
                    finally{releaseTask=null;releaseCancellation?.Dispose();releaseCancellation=null;}
                }
            }else if(!loading&&!backupBusy&&!activationBusy&&Time.realtimeSinceStartup>=nextReleaseCheck){
                try{
                    SaveToolTls.Initialize();
                    string installed=Application.version;
                    string log=Platform.ConsolePlatform.StorageReady?Platform.ConsoleStorage.DataDirectory+"/updates.log":null;
                    releaseStopped=false;releaseCancellation=new CancellationTokenSource();releaseCancellation.CancelAfter(20000);
                    var token=releaseCancellation.Token;
                    SetReleaseResult(new ReleaseCheckResult{state=ReleaseCheckState.Checking});
                    // Count this worker in the same exit drain as save readers.
                    releaseTask=consoleWork.Run(()=>SaveToolReleaseTransport.Check(installed,token,log));
                }catch(Exception e){releaseCancellation?.Dispose();releaseCancellation=null;ReleaseCheckFailed(e);}
            }
            TryShowReleaseNotice();
        }
        void TryShowReleaseNotice()
        {
            // Do not obscure save results, a confirmation, loading, or the account panel.
            if(pendingReleaseNotice!=null&&!loading&&!backupBusy&&!activationBusy&&!confirming&&!MenuVisible&&screen==PreviewScreen.Library&&root!=null&&notificationMessage==null){
                string version=pendingReleaseNotice;pendingReleaseNotice=null;releaseNotices.Add(version);
                ShowNotification(SaveToolLanguage.Text("Nova versão: {0}. Disponível nos Releases do GitHub.",version));
            }
        }
        void ReleaseCheckFailed(Exception e)
        {
            SetReleaseResult(new ReleaseCheckResult{state=ReleaseCheckState.Unavailable,failure=SaveToolReleaseTransport.Classify(e)});nextReleaseCheck=Time.realtimeSinceStartup+300;
            Debug.LogWarning("[STM] release-check failed: "+e.GetType().Name);
            if(Platform.ConsolePlatform.StorageReady)SaveToolReleaseTransport.Log(Platform.ConsoleStorage.DataDirectory+"/updates.log","start-failed "+e);
        }
        void StopReleaseCheck()
        {
            releaseStopped=true;releaseCancellation?.Cancel();pendingReleaseNotice=null;
            // Keep the task tracked until it has actually terminated.
            if(releaseResult.state==ReleaseCheckState.Checking)SetReleaseResult(new ReleaseCheckResult{state=ReleaseCheckState.NotChecked});
            nextReleaseCheck=Time.realtimeSinceStartup+5;
        }
#if UNITY_EDITOR
        public bool PreviewSimulateUpdate(string version)
        {
            if(loading||backupBusy||activationBusy||confirming||MenuVisible||screen!=PreviewScreen.Library||root==null)return false;
            PreviewDismissNotification();
            releaseNotices.Remove(version);
            PreviewReleaseResult(ReleaseCheckState.Available,version);
            TryShowReleaseNotice();
            return notificationMessage!=null;
        }
        public void PreviewReleaseResult(ReleaseCheckState state,string version=null){SetReleaseResult(new ReleaseCheckResult{state=state,version=version});}
        public void PreviewReleaseToast(){TryShowReleaseNotice();}
        public void PreviewRevealNotification(){notificationStarted=Time.unscaledTime-.5f;TickNotification();}
        public void PreviewDismissNotification(){notificationMessage=null;RemoveNotification();}
#endif
    }
}
