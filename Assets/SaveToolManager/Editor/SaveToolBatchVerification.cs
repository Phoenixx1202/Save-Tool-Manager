using System;
using System.IO;
using System.Linq;
using System.Threading;
using SaveToolManager.Platform;

namespace SaveToolManager.Editor
{
    public static class SaveToolBatchVerification
    {
        public static void Run(Action<bool,string> check){
            var slots=Enumerable.Range(0,3).Select(i=>new PreviewSlot{owner=0x1234,saveTitleId="CUSA12345",directoryName="slot"+i}).ToArray();
            var items=slots.Select((s,i)=>new PreviewBackup{contents=s,externalPath="/USB/"+i}).ToArray();
            ConsoleSaveBatch.Validate(items);check(true,"Batch: distinct slots form one import plan");
            Action<PreviewBackup[],string> reject=(v,label)=>{bool fail=false;try{ConsoleSaveBatch.Validate(v);}catch(InvalidOperationException){fail=true;}check(fail,label);};
            reject(new[]{items[0],new PreviewBackup{contents=slots[0],externalPath="/another-copy"}},"Batch: two versions cannot overwrite the same slot in one plan");
            reject(new[]{items[0],new PreviewBackup{contents=slots[1]}},"Batch: import and restore cannot be silently mixed");
            reject(new PreviewBackup[0],"Batch: empty plan rejected");
            var order=new System.Collections.Generic.List<int>();
            var done=ConsoleSaveBatch.Run<int,int>(new[]{1,2,3},CancellationToken.None,null,n=>{order.Add(n);return n*10;});
            check(order.SequenceEqual(new[]{1,2,3})&&done.completed.Select(x=>x.Item2).SequenceEqual(new[]{10,20,30})&&done.error==null,"Batch: sequential execution and results preserve order");
            order.Clear();var failResult=ConsoleSaveBatch.Run<int,int>(new[]{1,2,3},CancellationToken.None,null,n=>{order.Add(n);if(n==2)throw new IOException("USB removed");return n;});
            check(order.SequenceEqual(new[]{1,2})&&failResult.completed.Count==1&&failResult.stoppedItem==2&&failResult.error is IOException,"Batch: failure preserves completed result and never starts later slots");
            using(var cancel=new CancellationTokenSource()){
                var stopped=ConsoleSaveBatch.Run<int,int>(new[]{1,2,3},cancel.Token,null,n=>{cancel.Cancel();return n;});
                check(stopped.cancelled&&stopped.completed.Count==1&&stopped.stoppedItem==2,"Batch: cancellation after commit reports partial completion truthfully");
                stopped=ConsoleSaveBatch.Run<int,int>(new[]{1,2},cancel.Token,null,n=>{throw new Exception("must not execute");});
                check(stopped.cancelled&&stopped.completed.Count==0,"Batch: cancellation before start changes no item");
            }
            var warning=ConsoleSaveBatch.Run<int,int>(new[]{1,2,3},CancellationToken.None,null,n=>n,n=>n==2);
            check(warning.stopped&&warning.completed.Count==2&&warning.error==null,"Batch: durability or metadata warning stops before the next save");
        }
    }
}
