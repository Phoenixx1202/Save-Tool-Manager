using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
internal static class SaveToolPlaytimeReader
{
    static readonly object gate=new object();
    static string cachedPath;static int cachedUser;static DateTime cachedAt;
    static Dictionary<string,long> cached;
    static int epoch,cachedEpoch;
    public static void Invalidate(){System.Threading.Interlocked.Increment(ref epoch);}
    public static Dictionary<string,long> Read(string path,int user)
    {
        if(user<0)return new Dictionary<string,long>();
        lock(gate){
            int generation=System.Threading.Volatile.Read(ref epoch);
            if(cachedEpoch==generation && cached!=null && cachedPath==path && cachedUser==user && DateTime.UtcNow-cachedAt<TimeSpan.FromSeconds(30))return new Dictionary<string,long>(cached);
            Dictionary<string,long> totals=null;
            for(int attempt=0;attempt<3;attempt++)try{totals=ReadUncached(path,user);break;}
                catch(IOException)when(attempt<2){System.Threading.Thread.Sleep(100*(attempt+1));}
            cachedEpoch=generation;cached=totals;cachedPath=path;cachedUser=user;cachedAt=DateTime.UtcNow;
            return new Dictionary<string,long>(totals);
        }
    }
    struct SessionRow { public string json; public int slot,participants; }
#if UNITY_PS5 && !UNITY_EDITOR
    [System.Runtime.InteropServices.DllImport("__Internal")] static extern int SaveToolActivityOpen(string path,int user,out IntPtr handle);
    [System.Runtime.InteropServices.DllImport("__Internal")] static extern int SaveToolActivityNext(IntPtr handle,out IntPtr json,out int slot,out int participants);
    [System.Runtime.InteropServices.DllImport("__Internal")] static extern void SaveToolActivityClose(IntPtr handle);
#endif
    static IEnumerable<SessionRow> SessionRows(string path,int user)
    {
#if UNITY_PS5 && !UNITY_EDITOR
        int code=SaveToolActivityOpen(path,user,out var handle);
        if(code!=0)throw new IOException("Activity SQLite open "+code);
        try {
            while(true){
                int rc=SaveToolActivityNext(handle,out var text,out var slot,out var participants);
                if(rc==0)yield break;
                if(rc<0)throw new IOException("Activity SQLite read "+(-rc));
                if(slot>=0 && text!=IntPtr.Zero)yield return new SessionRow{json=System.Runtime.InteropServices.Marshal.PtrToStringAnsi(text),slot=slot,participants=participants};
            }
        }finally{SaveToolActivityClose(handle);}
#else
        using(var db=SaveToolSqliteSnapshot.OpenPaged(path)){
            var table=db.Tables().FirstOrDefault(t=>t.Name=="tbl_log");
            if(table==null || table.Columns.Count==0 || table.Columns[0]!="event_id")throw new InvalidDataException("Activity schema");
            int log=table.Columns.IndexOf("log");
            var users=Enumerable.Range(0,4).Select(i=>table.Columns.IndexOf("user_id"+i)).ToArray();
            if(log<0 || users.Any(i=>i<0))throw new InvalidDataException("Activity user columns");
            foreach(var row in db.Rows(table.Root,"ApplicationSessionEndBi")){
                int slot=-1,participants=0;
                for(int i=0;i<4;i++){
                    long uid=users[i]<row.Count && row[users[i]] is long n?n:-1;
                    if(uid>0 && uid!=255)participants++;
                    if(uid==user)slot=i;
                }
                if(slot>=0 && log<row.Count && row[log] is string json)yield return new SessionRow{json=json,slot=slot,participants=participants};
            }
            db.EnsureUnchanged();
        }
#endif
    }
    static Dictionary<string,long> ReadUncached(string path,int user)
    {
        var sessions=new Dictionary<string,long>(StringComparer.Ordinal);
        foreach(var row in SessionRows(path,user)){
            string json=row.json;int slot=row.slot,participants=row.participants;
                    JObject entry;try{entry=JObject.Parse(json);}catch(Newtonsoft.Json.JsonException){continue;}
                    string id=(string)entry["appTitleId"],session=(string)entry["appSessionId"];
                    if(!SaveToolInstalledReader.IsPs5Title(id) || string.IsNullOrEmpty(session) || session.Length>128)continue;
                    JToken duration=null;
                    if(entry["fgTime"] is JArray times && slot<times.Count)duration=times[slot];
                    else if(participants==1)duration=entry["totalFgTime"];
                    if(duration==null || duration.Type!=JTokenType.Integer || !long.TryParse(duration.ToString(),out var seconds) || seconds<0 || seconds>366L*24*3600)continue;
                    string key=id+"|"+session;
                    // Duplicate reporting and cumulative updates of the same session
                    // must never be added twice, nor mixed with ApplicationSessionEnd.
                    if(!sessions.TryGetValue(key,out var prior) || seconds>prior)sessions[key]=seconds;
        }
            var totals=new Dictionary<string,long>(StringComparer.Ordinal);
            foreach(var session in sessions){string id=session.Key.Substring(0,9);totals.TryGetValue(id,out var total);totals[id]=checked(total+session.Value);}
        return totals;
    }

}
