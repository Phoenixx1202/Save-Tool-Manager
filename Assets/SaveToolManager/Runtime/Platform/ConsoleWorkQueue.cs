using System;
using System.Threading;
using System.Threading.Tasks;

namespace SaveToolManager.Platform
{
    // Exit must wait for work to finish, not merely request cancellation.
    public sealed class ConsoleWorkQueue
    {
        readonly object gate=new object();
        int active;
        bool stopping;
        TaskCompletionSource<bool> drained;
        public int Active { get { lock(gate)return active; } }
        public async Task<T> Run<T>(Func<T> work,CancellationToken cancel=default)
        {
            lock(gate){if(stopping)throw new OperationCanceledException();active++;}
            try{return await Task.Run(work,cancel).ConfigureAwait(false);}
            finally{lock(gate){if(--active==0)drained?.TrySetResult(true);}}
        }
        public Task Run(Action work,CancellationToken cancel=default)=>Run(()=>{work();return true;},cancel);
        public Task Stop()
        {
            lock(gate){
                stopping=true;
                if(active==0)return Task.CompletedTask;
                if(drained==null)drained=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                return drained.Task;
            }
        }
        public void Resume(){lock(gate){stopping=false;drained=null;}}
    }
}
