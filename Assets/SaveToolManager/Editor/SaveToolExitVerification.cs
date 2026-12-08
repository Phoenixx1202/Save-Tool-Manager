using System;
using System.Threading;
using System.Threading.Tasks;
using SaveToolManager.Platform;

namespace SaveToolManager.Editor
{
    public static class SaveToolExitVerification
    {
        public static void Run(Action<bool,string> check)
        {
            var queue=new ConsoleWorkQueue();
            using(var started=new ManualResetEventSlim())
            using(var release=new ManualResetEventSlim())
            using(var cancel=new CancellationTokenSource()){
                // Model a native read that cannot be interrupted by cancellation.
                var read=queue.Run(()=>{started.Set();if(!release.Wait(5000))throw new TimeoutException();return 7;},cancel.Token);
                try{
                    check(started.Wait(2000),"Exit test reader started");
                    var drained=queue.Stop();cancel.Cancel();
                    check(!drained.IsCompleted&&queue.Active==1,"Cancelling does not falsely report a running native read as drained");
                    bool ran=false,rejected=false;
                    try{queue.Run(()=>{ran=true;return 0;}).GetAwaiter().GetResult();}catch(OperationCanceledException){rejected=true;}
                    check(rejected&&!ran,"No new work starts after exit is requested");
                    check(!drained.Wait(25),"An unfinished read keeps exit blocked instead of forcing termination");
                    release.Set();check(read.GetAwaiter().GetResult()==7&&drained.Wait(2000)&&queue.Active==0,"Exit proceeds only after the active read releases its resources");
                }finally{release.Set();read.Wait(2000);}
            }
            queue.Resume();
            check(queue.Run(()=>42).GetAwaiter().GetResult()==42,"A refused exit allows normal work again");
            try{queue.Run<int>(()=>throw new InvalidOperationException()).GetAwaiter().GetResult();}catch(InvalidOperationException){}
            check(queue.Stop().IsCompleted&&queue.Active==0,"A failed read does not strand the exit barrier");
            queue.Resume();
            using(var cancel=new CancellationTokenSource()){
                cancel.Cancel();try{queue.Run(()=>1,cancel.Token).GetAwaiter().GetResult();}catch(OperationCanceledException){}
                check(queue.Stop().IsCompleted&&queue.Active==0,"A cancelled queued read does not strand the exit barrier");
            }
        }
    }
}
