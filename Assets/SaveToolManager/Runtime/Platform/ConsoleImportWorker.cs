using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace SaveToolManager.Platform
{
    // Local one-job helper. No remote service, public bind or raw mounting in Unity.
    public static class ConsoleImportWorker
    {
        const uint Magic=0x574d5453,Version=1;
        const int Limit=32768,Port=9237;
        static byte[] payload;
        public static void Configure(byte[] elf){
            if(elf==null||elf.Length<4096||elf.Length>8*1024*1024||elf[0]!=127||elf[1]!='E'||elf[2]!='L'||elf[3]!='F')throw new IOException("import_worker_payload_invalid");
            using(var sha=SHA256.Create())if(BitConverter.ToString(sha.ComputeHash(elf)).Replace("-","").ToLowerInvariant()!=SaveToolWorkerPayload.Sha256)throw new IOException("import_worker_payload_invalid");
            payload=(byte[])elf.Clone();
        }
        public static byte[] Resign(string image,string game,string title,string slot,int user,ulong account,Action guard){
#if UNITY_PS5 && !UNITY_EDITOR
            const string prefix="/data/SaveToolManager/import-work/";
            if(image==null||image.Length!=prefix.Length+32+9||!image.StartsWith(prefix,StringComparison.Ordinal)||!image.EndsWith("/save.img",StringComparison.Ordinal))throw new IOException("import_worker_path_invalid");
            string job=image.Substring(prefix.Length,image.Length-prefix.Length-9);
            return RunJob(job,user,account,guard,(stream,token)=>Exchange(stream,job,user,account,token,sfo=>{
                guard();var metadata=new ExternalSaveMetadata(sfo);metadata.Validate(game,title,slot);return metadata.ForUser(user,account);
            },guard));
#else
            throw new IOException("console_only");
#endif
        }
        public static byte[] ReadConsoleIdentity(int user,ulong account,Action guard){
            string job=Guid.NewGuid().ToString("N");
            return RunJob(job,user,account,guard,(stream,token)=>ExchangeIdentity(stream,job,user,account,token,guard));
        }
        static byte[] RunJob(string job,int user,ulong account,Action guard,Func<NetworkStream,byte[],byte[]> exchange){
#if UNITY_PS5 && !UNITY_EDITOR
            if(user<=0||user==255||account==0)throw new IOException("import_worker_request_invalid");
            ValidateJob(job);if(payload==null)throw new IOException("import_worker_payload_invalid");
            guard();
            using(var existing=Connect(Port,250,guard)){if(existing!=null)throw new IOException("import_worker_busy");}
            var token=new byte[32];using(var rng=RandomNumberGenerator.Create())rng.GetBytes(token);
            WriteToken(token);guard();
            using(var loader=Connect(9021,4000,guard)){
                if(loader==null)throw new IOException("import_worker_loader_unavailable");
                loader.SendTimeout=10000;using(var stream=loader.GetStream()){
                    for(int at=0;at<payload.Length;at+=65536){guard();stream.Write(payload,at,Math.Min(65536,payload.Length-at));}
                    loader.Client.Shutdown(SocketShutdown.Send);
                }
            }
            var timer=Stopwatch.StartNew();TcpClient client=null;
            while(timer.ElapsedMilliseconds<20000&&client==null){guard();client=Connect(Port,300,guard);if(client==null)Thread.Sleep(100);}
            if(client==null)throw new IOException("import_worker_start_failed");
            using(client){client.ReceiveTimeout=500;client.SendTimeout=5000;using(var stream=client.GetStream())
                return exchange(stream,token);
            }
#else
            throw new IOException("console_only");
#endif
        }
        // A separate authenticated read-only job. It cannot mount/create a save.
        public static byte[] ExchangeIdentity(Stream stream,string job,int user,ulong account,byte[] token,Action guard){
            ValidateJob(job);if(token==null||token.Length!=32||user<=0||user==255||account==0)throw new IOException("import_worker_request_invalid");
            var hello=new byte[76];Buffer.BlockCopy(token,0,hello,0,32);Buffer.BlockCopy(Encoding.ASCII.GetBytes(job),0,hello,32,32);
            Buffer.BlockCopy(BitConverter.GetBytes(user),0,hello,64,4);Buffer.BlockCopy(BitConverter.GetBytes(account),0,hello,68,8);
            byte[] response=null;
            try{
                guard();WriteFrame(stream,9,hello);uint op;response=ReadFrame(stream,out op,guard);
                if(op!=8||response.Length!=64||!response.SequenceEqual(hello.Take(64)))throw new IOException("import_worker_protocol");
                response=ReadFrame(stream,out op,guard);bool settled=false;CheckError(op,response,ref settled);
                if(op!=10||response.Length!=16||response.All(b=>b==0))throw new IOException("import_console_identity_unavailable");
                // The identity helper closes its listener before this connection.
                // Await EOF so the following import cannot collide with that listener.
                var watch=Stopwatch.StartNew();var end=new byte[1];
                while(true){guard();if(watch.ElapsedMilliseconds>5000)throw new IOException("import_worker_timeout");
                    try{if(stream.Read(end,0,1)==0)break;throw new IOException("import_worker_protocol");}
                    catch(IOException e){if(e.InnerException is SocketException se&&(se.SocketErrorCode==SocketError.TimedOut||se.SocketErrorCode==SocketError.WouldBlock))continue;throw;}
                }
                guard();return (byte[])response.Clone();
            }finally{if(response!=null)Array.Clear(response,0,response.Length);Array.Clear(hello,0,hello.Length);}
        }
        static TcpClient Connect(int port,int milliseconds,Action guard){
            var client=new TcpClient(AddressFamily.InterNetwork);IAsyncResult pending=null;
            try{
                pending=client.BeginConnect(IPAddress.Loopback,port,null,null);var watch=Stopwatch.StartNew();
                while(!pending.AsyncWaitHandle.WaitOne(40)){guard();if(watch.ElapsedMilliseconds>=milliseconds){client.Close();return null;}}
                client.EndConnect(pending);return client;
            }catch(SocketException){client.Close();return null;}
            catch{client.Close();throw;}
            finally{if(pending!=null)pending.AsyncWaitHandle.Close();}
        }
        static void WriteToken(byte[] token){
            const string root="/data/SaveToolManager";
            foreach(string dir in new[]{"/data",root})if((File.GetAttributes(dir)&FileAttributes.ReparsePoint)!=0)throw new IOException("import_worker_path_invalid");
            string target=root+"/import-worker.token",temp=root+"/worker-"+Guid.NewGuid().ToString("N")+".tmp";
            try{
                using(var f=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){f.Write(token,0,token.Length);f.Flush(true);}
                if(File.Exists(target)){if((File.GetAttributes(target)&FileAttributes.ReparsePoint)!=0)throw new IOException("import_worker_path_invalid");File.Delete(target);}
                File.Move(temp,target);
            }finally{if(File.Exists(temp))File.Delete(temp);}
        }
        static void ValidateJob(string job){if(job==null||job.Length!=32||job.Any(c=>!(c>='0'&&c<='9')&&!(c>='a'&&c<='f')))throw new IOException("import_worker_path_invalid");}
        static void WriteFrame(Stream stream,uint op,byte[] data){
            var h=new byte[16];Buffer.BlockCopy(BitConverter.GetBytes(Magic),0,h,0,4);Buffer.BlockCopy(BitConverter.GetBytes(Version),0,h,4,4);
            Buffer.BlockCopy(BitConverter.GetBytes(op),0,h,8,4);Buffer.BlockCopy(BitConverter.GetBytes((uint)data.Length),0,h,12,4);
            stream.Write(h,0,h.Length);stream.Write(data,0,data.Length);stream.Flush();
        }
        static byte[] ReadExact(Stream stream,int count,Action guard,Stopwatch watch){
            var data=new byte[count];int at=0;
            while(at<count){
                guard();if(watch.ElapsedMilliseconds>120000)throw new IOException("import_worker_timeout");
                try{int n=stream.Read(data,at,count-at);if(n==0)throw new EndOfStreamException();at+=n;}
                catch(IOException e){if(e.InnerException is SocketException se&&(se.SocketErrorCode==SocketError.TimedOut||se.SocketErrorCode==SocketError.WouldBlock))continue;throw;}
            }return data;
        }
        static byte[] ReadFrame(Stream stream,out uint op,Action guard){
            var watch=Stopwatch.StartNew();byte[] h=ReadExact(stream,16,guard,watch);
            if(BitConverter.ToUInt32(h,0)!=Magic||BitConverter.ToUInt32(h,4)!=Version||BitConverter.ToUInt32(h,12)>Limit)throw new IOException("import_worker_protocol");
            op=BitConverter.ToUInt32(h,8);return ReadExact(stream,(int)BitConverter.ToUInt32(h,12),guard,watch);
        }
        static void CheckError(uint op,byte[] data,ref bool settled){
            if(op!=6)return;
            if(data.Length!=8||BitConverter.ToUInt32(data,4)>1)throw new IOException("import_worker_protocol");
            settled=BitConverter.ToUInt32(data,4)==0;
            throw new IOException((settled?"import_worker_error_":"import_unmount_worker_")+BitConverter.ToInt32(data,0));
        }
        // Public test seam: exact production framing over a fragmented/failing stream.
        public static byte[] Exchange(Stream stream,string job,int user,ulong account,byte[] token,Func<byte[],byte[]> patch,Action guard){
            ValidateJob(job);if(token==null||token.Length!=32||user<=0||user==255||account==0)throw new IOException("import_worker_request_invalid");
            var hello=new byte[76];Buffer.BlockCopy(token,0,hello,0,32);Buffer.BlockCopy(Encoding.ASCII.GetBytes(job),0,hello,32,32);
            Buffer.BlockCopy(BitConverter.GetBytes(user),0,hello,64,4);Buffer.BlockCopy(BitConverter.GetBytes(account),0,hello,68,8);
            bool started=false,ready=false,committed=false,settled=false;
            try{
                guard();started=true;WriteFrame(stream,1,hello);
                uint op;byte[] response=ReadFrame(stream,out op,guard);
                if(op!=8||response.Length!=64||!response.SequenceEqual(hello.Take(64)))throw new IOException("import_worker_protocol");
                response=ReadFrame(stream,out op,guard);CheckError(op,response,ref settled);
                if(op!=2||response.Length<20)throw new IOException("import_worker_protocol");ready=true;
                guard();byte[] updated=patch(response);
                if(updated==null||updated.Length!=response.Length||updated.Length>Limit)throw new IOException("import_metadata_invalid");
                guard();committed=true;WriteFrame(stream,3,updated);
                response=ReadFrame(stream,out op,guard);CheckError(op,response,ref settled);
                if(op!=5||!updated.SequenceEqual(response))throw new IOException("import_worker_protocol");
                settled=true;guard();return updated;
            }catch(Exception error){
                if(ready&&!committed&&!settled){
                    try{WriteFrame(stream,4,new byte[0]);uint op;var r=ReadFrame(stream,out op,()=>{});CheckError(op,r,ref settled);settled=op==7&&r.Length==0;}catch(Exception){/* No verified detach: preserve copied image. */}
                }
                if(started&&!settled)throw new IOException("import_unmount_worker_lost",error);
                throw;
            }
        }
    }
}
