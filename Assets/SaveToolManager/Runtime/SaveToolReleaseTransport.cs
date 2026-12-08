using System;
using System.IO;
using System.Net;
using System.Security.Authentication;
using System.Text;
using System.Threading;

namespace SaveToolManager
{
    public enum ReleaseFailure { None, Connection, Timeout, Certificate, Response, Cancelled }
    public static class SaveToolReleaseTransport
    {
        static readonly object logGate=new object();
        public static ReleaseFailure Classify(Exception error,bool cancelled=false)
        {
            if(cancelled||error is OperationCanceledException)return ReleaseFailure.Cancelled;
            for(var e=error;e!=null;e=e.InnerException){
                if(e is AuthenticationException)return ReleaseFailure.Certificate;
                var web=e as WebException;if(web==null)continue;
                switch(web.Status){
                    case WebExceptionStatus.TrustFailure:case WebExceptionStatus.SecureChannelFailure:return ReleaseFailure.Certificate;
                    case WebExceptionStatus.Timeout:return ReleaseFailure.Timeout;
                    case WebExceptionStatus.NameResolutionFailure:case WebExceptionStatus.ProxyNameResolutionFailure:
                    case WebExceptionStatus.ConnectFailure:case WebExceptionStatus.ConnectionClosed:
                    case WebExceptionStatus.ReceiveFailure:case WebExceptionStatus.SendFailure:return ReleaseFailure.Connection;
                }
            }
            return ReleaseFailure.Response;
        }
        public static string ReadBody(Stream input,long expected,CancellationToken cancel)
        {
            if(expected>SaveToolReleases.MaxResponseBytes)throw new IOException("Release response exceeds limit");
            using(var output=new MemoryStream()){
                var buffer=new byte[8192];
                while(true){
                    cancel.ThrowIfCancellationRequested();int count=input.Read(buffer,0,buffer.Length);
                    if(count==0)break;
                    if(output.Length+count>SaveToolReleases.MaxResponseBytes)throw new IOException("Release response exceeds limit");
                    output.Write(buffer,0,count);
                }
                cancel.ThrowIfCancellationRequested();
                if(expected>=0&&output.Length!=expected)throw new EndOfStreamException("Incomplete release response");
                return new UTF8Encoding(false,true).GetString(output.ToArray());
            }
        }
        // Fixed public endpoint only. No credentials, redirects or certificate bypass.
        public static ReleaseCheckResult Check(string installed,CancellationToken cancel,string logPath)
        {
            long code=0;string stage="tls",detail="";ReleaseCheckResult result;
            Log(logPath,"start current="+SaveToolReleases.DisplayVersion(installed)+" transport=managed-https roots="+SaveToolTls.RootCount);
            try{
                cancel.ThrowIfCancellationRequested();SaveToolTls.EnsureReady();
                stage="request";
                var request=(HttpWebRequest)WebRequest.Create(SaveToolReleases.Endpoint);
                request.Method="GET";request.AllowAutoRedirect=false;request.KeepAlive=false;
                request.Timeout=15000;request.ReadWriteTimeout=10000;request.MaximumResponseHeadersLength=32;
                request.UserAgent="SaveToolManager/"+SaveToolReleases.DisplayVersion(installed);
                request.Accept="application/vnd.github+json";
                request.Headers["X-GitHub-Api-Version"]="2022-11-28";
                request.AutomaticDecompression=DecompressionMethods.None;
                request.Headers[HttpRequestHeader.AcceptEncoding]="identity";
                using(cancel.Register(()=>{try{request.Abort();}catch(Exception){}})){
                    cancel.ThrowIfCancellationRequested();HttpWebResponse response;
                    try{response=(HttpWebResponse)request.GetResponse();}
                    catch(WebException e){response=e.Response as HttpWebResponse;if(response==null)throw;}
                    using(response){
                        code=(long)response.StatusCode;stage="response";
                        string json=null;
                        if(code==200){
                            if(!string.IsNullOrEmpty(response.ContentEncoding)&&response.ContentEncoding!="identity")throw new IOException("Unexpected content encoding");
                            using(var stream=response.GetResponseStream())json=ReadBody(stream,response.ContentLength,cancel);
                        }
                        cancel.ThrowIfCancellationRequested();stage="evaluate";
                        result=SaveToolReleases.Evaluate(code,json,installed,response.Headers["Retry-After"]);
                        if(result.state==ReleaseCheckState.Unavailable)result.failure=ReleaseFailure.Response;
                        detail=" bytes="+(json==null?0:Encoding.UTF8.GetByteCount(json))+" remaining="+response.Headers["X-RateLimit-Remaining"];
                    }
                }
            }catch(Exception e){
                result=new ReleaseCheckResult{state=ReleaseCheckState.Unavailable,retrySeconds=300,failure=Classify(e,cancel.IsCancellationRequested)};
                detail=" error="+e.GetType().Name+" message="+e.Message+" inner="+e.GetBaseException().Message;
            }
            Log(logPath,"end stage="+stage+" http="+code+" state="+result.state+" failure="+result.failure+" latest="+(result.version??"unknown")+detail);
            return result;
        }
        public static void Log(string path,string message)
        {
            if(string.IsNullOrEmpty(path))return;
            try{lock(logGate){
                // Keep only a bounded local diagnostic; never log response bodies.
                var info=new FileInfo(path);
                if(info.Exists&&(info.Attributes&FileAttributes.ReparsePoint)!=0)return;
                var mode=info.Exists&&info.Length<256*1024?FileMode.Append:FileMode.Create;
                message=message.Replace('\r',' ').Replace('\n',' ');if(message.Length>2048)message=message.Substring(0,2048);
                using(var file=new FileStream(path,mode,FileAccess.Write,FileShare.Read)){
                    byte[] bytes=Encoding.UTF8.GetBytes(DateTime.UtcNow.ToString("O")+" "+message+"\n");file.Write(bytes,0,bytes.Length);
                }
            }}catch(Exception){}
        }
    }
}
