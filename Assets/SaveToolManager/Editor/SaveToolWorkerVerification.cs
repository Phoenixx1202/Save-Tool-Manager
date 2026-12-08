using System;
using System.IO;
using System.Linq;
using System.Text;
using SaveToolManager.Platform;
namespace SaveToolManager.Editor
{
    public static class SaveToolWorkerVerification
    {
        sealed class Wire:Stream
        {
            readonly MemoryStream input;public readonly MemoryStream output=new MemoryStream();
            public Wire(byte[] bytes){input=new MemoryStream(bytes);}
            public override int Read(byte[] b,int o,int n)=>input.Read(b,o,Math.Min(n,3));
            public override void Write(byte[] b,int o,int n)=>output.Write(b,o,n);
            public override void Flush(){} public override bool CanRead=>true;public override bool CanWrite=>true;public override bool CanSeek=>false;
            public override long Length=>input.Length;public override long Position{get=>input.Position;set=>throw new NotSupportedException();}
            public override long Seek(long a,SeekOrigin o)=>throw new NotSupportedException();public override void SetLength(long n)=>throw new NotSupportedException();
        }
        static byte[] Frame(uint op,byte[] data,uint version=1){return BitConverter.GetBytes(0x574d5453u).Concat(BitConverter.GetBytes(version)).Concat(BitConverter.GetBytes(op)).Concat(BitConverter.GetBytes((uint)data.Length)).Concat(data).ToArray();}
        static byte[] Join(params byte[][] chunks)=>chunks.SelectMany(c=>c).ToArray();
        public static void Run(Action<bool,string> check){
            var resource=UnityEngine.Resources.Load<UnityEngine.TextAsset>("SaveToolImportWorker");
            bool packaged=false;try{ConsoleImportWorker.Configure(resource==null?null:resource.bytes);packaged=true;}catch(IOException){}
            check(packaged,"Worker: bundled ELF passes pinned SHA-256 validation");
            bool tampered=false;var changed=(byte[])resource.bytes.Clone();changed[changed.Length-1]^=1;try{ConsoleImportWorker.Configure(changed);}catch(IOException){tampered=true;}
            check(tampered,"Worker: altered payload rejected before launch");
            string job="0123456789abcdef0123456789abcdef";byte[] token=Enumerable.Range(0,32).Select(x=>(byte)x).ToArray();byte[] ack=token.Concat(Encoding.ASCII.GetBytes(job)).ToArray();
            byte[] original=SaveToolRecoveryVerification.Sfo();byte[] patched=new ExternalSaveMetadata(original).ForUser(0x5678,987654);
            Func<Wire,Func<byte[],byte[]>,byte[]> run=(wire,patch)=>ConsoleImportWorker.Exchange(wire,job,0x5678,987654,token,patch,()=>{});
            var success=new Wire(Join(Frame(8,ack),Frame(2,original),Frame(5,patched)));
            check(run(success,s=>new ExternalSaveMetadata(s).ForUser(0x5678,987654)).SequenceEqual(patched),"Worker: fragmented production frame exchange returns only verified final metadata");
            check(BitConverter.ToUInt32(success.output.ToArray(),8)==1&&BitConverter.ToUInt32(success.output.ToArray(),100)==3,"Worker: HELLO followed by PATCH, never arbitrary paths or file commands");
            string error="";try{run(new Wire(Frame(8,ack,2)),s=>patched);}catch(IOException e){error=e.Message;}
            check(error=="import_unmount_worker_lost","Worker: protocol version mismatch preserves uncertain working image");
            var badAck=(byte[])ack.Clone();badAck[0]^=1;error="";try{run(new Wire(Frame(8,badAck)),s=>patched);}catch(IOException e){error=e.Message;}
            check(error=="import_unmount_worker_lost","Worker: wrong session rejected");
            error="";try{run(new Wire(Join(Frame(8,ack),Frame(2,original))),s=>patched);}catch(IOException e){error=e.Message;}
            check(error=="import_unmount_worker_lost","Worker: disconnect after PATCH prevents publication and keeps working image");
            byte[] failure=BitConverter.GetBytes(-12006).Concat(BitConverter.GetBytes(0)).ToArray();error="";
            try{run(new Wire(Join(Frame(8,ack),Frame(6,failure))),s=>patched);}catch(IOException e){error=e.Message;}
            check(error=="import_worker_error_-12006","Worker: verified unmounted error permits private-copy cleanup");
            failure[4]=1;error="";try{run(new Wire(Join(Frame(8,ack),Frame(6,failure))),s=>patched);}catch(IOException e){error=e.Message;}
            check(error=="import_unmount_worker_lost","Worker: failed detach preserves private copy");
            var cancelled=new Wire(Join(Frame(8,ack),Frame(2,original),Frame(7,new byte[0])));bool wasCancelled=false;
            try{run(cancelled,s=>throw new OperationCanceledException());}catch(OperationCanceledException){wasCancelled=true;}
            check(wasCancelled&&BitConverter.ToUInt32(cancelled.output.ToArray(),100)==4,"Worker: cancellation sends ABORT and waits for confirmed unmount");
            error="";try{run(new Wire(Join(Frame(8,ack),Frame(2,original),Frame(5,original))),s=>patched);}catch(IOException e){error=e.Message;}
            check(error=="import_unmount_worker_lost","Worker: wrong final metadata never publishes backup");
            bool rejected=false;try{ConsoleImportWorker.Exchange(new Wire(new byte[0]),"../source",1,1,token,s=>s,()=>{});}catch(IOException){rejected=true;}
            check(rejected,"Worker: invalid job rejected before network request");
            var identity=Enumerable.Range(1,16).Select(i=>(byte)i).ToArray();
            var identityWire=new Wire(Join(Frame(8,ack),Frame(10,identity)));
            check(ConsoleImportWorker.ExchangeIdentity(identityWire,job,0x5678,987654,token,()=>{}).SequenceEqual(identity)&&identityWire.output.Length==92&&BitConverter.ToUInt32(identityWire.output.ToArray(),8)==9,"Identity: authenticated fragmented read-only exchange; no PATCH or mount request");
            foreach(var packet in new[]{Frame(10,new byte[16]),Frame(10,new byte[15]),Frame(2,original),Frame(10,identity).Concat(new byte[]{1}).ToArray()}){
                error="";try{ConsoleImportWorker.ExchangeIdentity(new Wire(Join(Frame(8,ack),packet)),job,0x5678,987654,token,()=>{});}catch(IOException e){error=e.Message;}
                check(error.Length>0,"Identity: reject zero, truncated, wrong operation or trailing response");
            }
            error="";try{ConsoleImportWorker.ExchangeIdentity(new Wire(Join(Frame(8,badAck),Frame(10,identity))),job,0x5678,987654,token,()=>{});}catch(IOException e){error=e.Message;}
            check(error=="import_worker_protocol","Identity: wrong authenticated session rejected before using console ID");
            error="";try{ConsoleImportWorker.ExchangeIdentity(new Wire(Join(Frame(8,ack),Frame(6,BitConverter.GetBytes(-12019).Concat(new byte[4]).ToArray()))),job,0x5678,987654,token,()=>{});}catch(IOException e){error=e.Message;}
            check(error=="import_worker_error_-12019","Identity: native failure propagates without inventing console identity");
            var cancelIdentity=new Wire(new byte[0]);bool identityCancelled=false;
            try{ConsoleImportWorker.ExchangeIdentity(cancelIdentity,job,0x5678,987654,token,()=>{throw new OperationCanceledException();});}catch(OperationCanceledException){identityCancelled=true;}
            check(identityCancelled&&cancelIdentity.output.Length==0,"Identity: cancellation before start sends no request");
        }
    }
}
