using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace SaveToolManager.Platform
{
    // Each item retains the existing verified single-save transaction. Never run
    // native save workers concurrently or imply that a whole batch is atomic.
    public sealed class SaveBatchResult<T,R>
    {
        public readonly List<Tuple<T,R>> completed=new List<Tuple<T,R>>();
        public Exception error;
        public T stoppedItem;
        public bool cancelled,stopped;
    }
    public static class ConsoleSaveBatch
    {
        public static string SlotKey(PreviewSlot slot)=>slot.saveTitleId+"/"+(string.IsNullOrEmpty(slot.directoryName)?"#"+slot.number:slot.directoryName);
        public static void Validate(PreviewBackup[] items)
        {
            if(items==null||items.Length==0||items.Any(b=>b==null||b.contents==null))throw new InvalidOperationException("batch_empty");
            if(items.Any(b=>b.IsExternal!=items[0].IsExternal))throw new InvalidOperationException("batch_mixed");
            if(items.Select(b=>SlotKey(b.contents)).Distinct().Count()!=items.Length)throw new InvalidOperationException("batch_duplicate_slot");
        }
        public static SaveBatchResult<T,R> Run<T,R>(T[] items,CancellationToken cancel,Action<int,int,T> starting,Func<T,R> execute,Func<R,bool> stopAfter=null)
        {
            var result=new SaveBatchResult<T,R>();
            for(int i=0;i<items.Length;i++){
                result.stoppedItem=items[i];
                try{
                    cancel.ThrowIfCancellationRequested();starting?.Invoke(i+1,items.Length,items[i]);
                    R value=execute(items[i]);result.completed.Add(Tuple.Create(items[i],value));
                    if(stopAfter!=null&&stopAfter(value)){result.stopped=true;break;}
                }catch(OperationCanceledException){result.cancelled=true;break;}
                catch(Exception e){result.error=e;break;}
            }
            return result;
        }
    }
}
