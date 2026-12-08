using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

// Bounded, read-only SQLite table reader. No SQLite native runtime is loaded into Unity.
internal sealed class SaveToolSqliteSnapshot : IDisposable
{
    readonly byte[] data,sourceHeader;
    readonly FileStream stream;
    long length;
    FileStream walStream;
    readonly Dictionary<int,long> walPages=new Dictionary<int,long>();
    byte[] walHeader,walCommit;
    long walCommitOffset;
    string journalStamp;
    readonly string sourcePath,sourceStamp;
    readonly int pageSize, usable;
    readonly Encoding encoding;
    public sealed class Table { public string Name; public int Root; public List<string> Columns; }
    public SaveToolSqliteSnapshot(byte[] bytes):this(bytes,bytes.LongLength,null,null) { }
    SaveToolSqliteSnapshot(byte[] bytes,long size,FileStream file,string path)
    {
        data=file==null?bytes:null;sourceHeader=file==null?null:bytes;stream=file;length=size;sourcePath=path;
        sourceStamp=path==null?null:Stamp(path);
        if(bytes.Length<100 || Encoding.ASCII.GetString(bytes,0,16)!="SQLite format 3\0")throw new InvalidDataException("SQLite header");
        pageSize=U16(bytes,16);if(pageSize==1)pageSize=65536;
        if(pageSize<512 || (pageSize&(pageSize-1))!=0 || size%pageSize!=0)throw new InvalidDataException("SQLite pages");
        usable=pageSize-bytes[20];
        uint enc=U32(bytes,56);encoding=enc==2?Encoding.Unicode:enc==3?Encoding.BigEndianUnicode:Encoding.UTF8;
    }
    // Large activity logs are read page-by-page on a worker, never copied into RAM.
    public static SaveToolSqliteSnapshot OpenPaged(string path)
    {
        if(JournalPending(path))throw new IOException("Activity transaction pending");
        string journalBefore=Stamp(path+"-journal");
        string before=Stamp(path);
        var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite);
        SaveToolSqliteSnapshot reader=null;
        try{
            if(file.Length>2L*1024*1024*1024)throw new InvalidDataException("Activity database limit");
            var header=new byte[100];int at=0,n;
            while(at<header.Length && (n=file.Read(header,at,header.Length-at))>0)at+=n;
            if(at!=header.Length)throw new EndOfStreamException();
            reader=new SaveToolSqliteSnapshot(header,file.Length,file,path){journalStamp=journalBefore};
            if(before!=reader.sourceStamp)throw new IOException("Activity database changed during open");
            reader.OpenWal();reader.EnsureUnchanged();
            return reader;
        }catch{if(reader!=null)reader.Dispose();else file.Dispose();throw;}
    }
    static bool JournalPending(string path)
    {
        path+="-journal";if(!File.Exists(path))return false;
        using(var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite)){
            // PERSIST mode retains a journal with a zeroed header after commit.
            // Nonzero/partially written headers are conservatively deferred.
            for(int i=0;i<28 && i<file.Length;i++)if(file.ReadByte()!=0)return true;
        }
        return false;
    }
    static void Exact(FileStream file,byte[] bytes,long offset)
    {
        file.Position=offset;int at=0,n;
        while(at<bytes.Length && (n=file.Read(bytes,at,bytes.Length-at))>0)at+=n;
        if(at!=bytes.Length)throw new EndOfStreamException();
    }
    void OpenWal()
    {
        string path=sourcePath+"-wal";
        if(!File.Exists(path) || new FileInfo(path).Length==0)return;
        walStream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite);
        if(walStream.Length<32 || walStream.Length>128L*1024*1024)throw new IOException("Activity WAL size");
        walHeader=new byte[32];Exact(walStream,walHeader,0);
        uint magic=U32(walHeader,0);
        if((magic!=0x377f0682 && magic!=0x377f0683) || U32(walHeader,8)!=pageSize)throw new InvalidDataException("Activity WAL header");
        bool little=magic==0x377f0682;uint a=0,b=0;
        Checksum(walHeader,0,24,little,ref a,ref b);
        if(a!=U32(walHeader,24)||b!=U32(walHeader,28))throw new InvalidDataException("Activity WAL checksum");
        var header=new byte[24];var page=new byte[pageSize];long end=walStream.Length;
        // Index offsets only; the large system log stays on disk. Never expose
        // frames after the last checksum-validated commit.
        for(long at=32;at+24+pageSize<=end;at+=24+pageSize){
            Exact(walStream,header,at);
            if(U32(header,8)!=U32(walHeader,16)||U32(header,12)!=U32(walHeader,20))break;
            Exact(walStream,page,at+24);Checksum(header,0,8,little,ref a,ref b);Checksum(page,0,pageSize,little,ref a,ref b);
            if(a!=U32(header,16)||b!=U32(header,20))break;
            if(U32(header,0)==0)throw new InvalidDataException("Activity WAL page");
            uint count=U32(header,4);
            if(count!=0){
                if((long)count*pageSize>2L*1024*1024*1024)throw new InvalidDataException("Activity WAL bounds");
                length=(long)count*pageSize;walCommitOffset=at;walCommit=(byte[])header.Clone();
            }
        }
        for(long at=32;at<=walCommitOffset;at+=24+pageSize){
            Exact(walStream,header,at);uint number=U32(header,0);
            if(number>0 && (long)number*pageSize<=length)walPages[(int)number]=at+24;
        }
    }
    public void EnsureUnchanged()
    {
        if(sourcePath!=null)using(var check=new FileStream(sourcePath,FileMode.Open,FileAccess.Read,FileShare.ReadWrite)){
            for(int i=0;i<sourceHeader.Length;i++)if(check.ReadByte()!=sourceHeader[i])throw new IOException("Activity database header changed");
        }
        if(sourcePath!=null && (sourceStamp!=Stamp(sourcePath) || journalStamp!=Stamp(sourcePath+"-journal") || JournalPending(sourcePath)))
            throw new IOException("Activity database changed during read");
        if(sourcePath==null)return;
        if(walHeader==null){if(File.Exists(sourcePath+"-wal") && new FileInfo(sourcePath+"-wal").Length>0)throw new IOException("Activity WAL appeared");return;}
        using(var check=new FileStream(sourcePath+"-wal",FileMode.Open,FileAccess.Read,FileShare.ReadWrite)){
            var bytes=new byte[32];Exact(check,bytes,0);
            for(int i=0;i<32;i++)if(bytes[i]!=walHeader[i])throw new IOException("Activity WAL restarted");
            if(walCommit!=null){bytes=new byte[24];Exact(check,bytes,walCommitOffset);for(int i=0;i<24;i++)if(bytes[i]!=walCommit[i])throw new IOException("Activity WAL commit changed");}
        }
    }
    public void Dispose(){walStream?.Dispose();stream?.Dispose();}
    byte[] Page(int page)
    {
        if(page<=0 || (long)page*pageSize>length)throw new InvalidDataException("SQLite page bounds");
        var bytes=new byte[pageSize];long offset=((long)page-1)*pageSize;
        if(walPages.TryGetValue(page,out var walOffset))Exact(walStream,bytes,walOffset);
        else if(data!=null)Buffer.BlockCopy(data,checked((int)offset),bytes,0,pageSize);
        else{
            stream.Position=offset;int at=0,n;
            while(at<pageSize && (n=stream.Read(bytes,at,pageSize-at))>0)at+=n;
            if(at!=pageSize)throw new EndOfStreamException();
        }
        return bytes;
    }
    static byte[] Read(string path,int limit)
    {
        using(var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite)){
            if(stream.Length>limit)throw new InvalidDataException("Snapshot too large");
            var b=new byte[(int)stream.Length];int at=0,n;
            while(at<b.Length && (n=stream.Read(b,at,b.Length-at))>0)at+=n;
            if(at!=b.Length)throw new EndOfStreamException();return b;
        }
    }
    static string Stamp(string path){var f=new FileInfo(path);return f.Exists?f.Length+":"+f.LastWriteTimeUtc.Ticks:"absent";}
    public static SaveToolSqliteSnapshot Open(string path)
    {
        for(int attempt=0;attempt<3;attempt++){
            string wal=path+"-wal",before=Stamp(path)+Stamp(wal);
            var bytes=Read(path,64*1024*1024);
            var log=File.Exists(wal)?Read(wal,128*1024*1024):null;
            if(before!=Stamp(path)+Stamp(wal))continue;
            if(log!=null && log.Length>=32)bytes=ApplyWal(bytes,log);
            return new SaveToolSqliteSnapshot(bytes);
        }
        throw new IOException("Console database is changing; retry later");
    }
    static byte[] ApplyWal(byte[] db,byte[] wal)
    {
        uint magic=U32(wal,0);if(magic!=0x377f0682 && magic!=0x377f0683)throw new InvalidDataException("WAL header");
        int size=checked((int)U32(wal,8));
        int dbSize=U16(db,16);if(dbSize==1)dbSize=65536;
        if(size!=dbSize)throw new InvalidDataException("WAL page size");
        bool little=magic==0x377f0682;uint c0=0,c1=0;
        Checksum(wal,0,24,little,ref c0,ref c1);
        if(c0!=U32(wal,24)||c1!=U32(wal,28))throw new InvalidDataException("WAL checksum");
        int commit=-1,pages=0;
        for(int at=32;at+(long)24+size<=wal.Length;at+=24+size){
            if(U32(wal,at+8)!=U32(wal,16)||U32(wal,at+12)!=U32(wal,20))break;
            Checksum(wal,at,8,little,ref c0,ref c1);Checksum(wal,at+24,size,little,ref c0,ref c1);
            if(c0!=U32(wal,at+16)||c1!=U32(wal,at+20))break;
            uint count=U32(wal,at+4);
            if(count>0){if(count*(long)size>64*1024*1024)throw new InvalidDataException("WAL bounds");commit=at;pages=(int)count;}
        }
        if(commit<0)return db;
        var result=new byte[checked(pages*size)];Buffer.BlockCopy(db,0,result,0,Math.Min(result.Length,db.Length));
        for(int at=32;at<=commit;at+=24+size){
            uint page=U32(wal,at);if(page==0)throw new InvalidDataException("WAL page");
            if(page<=pages)Buffer.BlockCopy(wal,at+24,result,checked(((int)page-1)*size),size);
        }
        return result;
    }
    static void Checksum(byte[] b,int at,int n,bool little,ref uint a,ref uint c)
    {
        unchecked{for(int i=at;i<at+n;i+=8){uint x=Word(b,i,little),y=Word(b,i+4,little);a+=x+c;c+=y+a;}}
    }
    static uint Word(byte[] b,int p,bool little)=>little?(uint)(b[p]|b[p+1]<<8|b[p+2]<<16|b[p+3]<<24):U32(b,p);
    static int U16(byte[] b,int p)=>(b[p]<<8)|b[p+1];
    static uint U32(byte[] b,int p)=>(uint)(b[p]<<24|b[p+1]<<16|b[p+2]<<8|b[p+3]);
    static ulong Var(byte[] b,ref int p,int end)
    {
        ulong n=0;for(int i=0;i<9;i++){
            if(p>=end)throw new InvalidDataException("SQLite varint");byte v=b[p++];
            if(i==8)return(n<<8)|v;n=(n<<7)|(uint)(v&127);if(v<128)return n;
        }throw new InvalidDataException();
    }
    public IEnumerable<Table> Tables()
    {
        foreach(var row in Rows(1))if(row.Count>=5 && Convert.ToString(row[0])=="table"){
            string sql=Convert.ToString(row[4]);if(string.IsNullOrEmpty(sql))continue;
            yield return new Table{Name=Convert.ToString(row[1]),Root=Convert.ToInt32(row[3]),Columns=Columns(sql)};
        }
    }
    static List<string> Columns(string sql)
    {
        var columns=new List<string>();int start=sql.IndexOf('(')+1,depth=0;char quote='\0';
        if(start==0)return columns;
        for(int i=start;i<sql.Length;i++){
            char c=sql[i];if(quote!='\0'){if(c==quote)quote='\0';continue;}
            if(c=='\''||c=='"'||c=='`'||c=='['){quote=c=='['?']':c;continue;}
            if(c=='('){depth++;continue;}
            if(c==')'&&depth>0){depth--;continue;}
            if((c==','||c==')')&&depth==0){
                string part=sql.Substring(start,i-start).Trim();start=i+1;
                string name=part.Split(new[]{' ','\t','\r','\n'},StringSplitOptions.RemoveEmptyEntries)[0].Trim('"','`','[',']');
                if(name!="PRIMARY"&&name!="UNIQUE"&&name!="CONSTRAINT"&&name!="CHECK"&&name!="FOREIGN")columns.Add(name);
                if(c==')')break;
            }
        }return columns;
    }
    public IEnumerable<List<object>> Rows(int root,string firstColumnEquals=null)
    {
        var stack=new Stack<int>();var visited=new HashSet<int>();stack.Push(root);int records=0;
        while(stack.Count>0){
            int page=stack.Pop();if(!visited.Add(page))throw new InvalidDataException("SQLite tree");
            var bytes=Page(page);int at=page==1?100:0,type=bytes[at];
            if(type!=5 && type!=13)throw new InvalidDataException("Unsupported SQLite table");
            int count=U16(bytes,at+3),header=type==5?12:8;
            if(at+header+count*2>usable)throw new InvalidDataException("SQLite cells");
            if(type==5)stack.Push(checked((int)U32(bytes,at+8)));
            for(int i=0;i<count;i++){
                int cell=U16(bytes,at+header+i*2);
                if(cell<at+header+count*2 || cell>=usable)throw new InvalidDataException("SQLite cell offset");
                if(type==5){if(cell+4>usable)throw new InvalidDataException();stack.Push(checked((int)U32(bytes,cell)));continue;}
                ulong size=Var(bytes,ref cell,usable);Var(bytes,ref cell,usable);
                if(size>4*1024*1024 || ++records>1000000)throw new InvalidDataException("SQLite record limit");
                int total=(int)size,max=usable-35,min=(usable-12)*32/255-23;
                int local=total<=max?total:min+(total-min)%(usable-4);if(local>max)local=min;
                if(cell+local+(local<total?4:0)>usable)throw new InvalidDataException("SQLite payload bounds");
                // Filter the event name before loading overflow pages for unrelated logs.
                if(firstColumnEquals!=null && FirstColumnDiffers(bytes,cell,local,firstColumnEquals))continue;
                var payload=new byte[total];Buffer.BlockCopy(bytes,cell,payload,0,local);
                int copied=local,next=local<total?checked((int)U32(bytes,cell+local)):0;var overflow=new HashSet<int>();
                while(copied<total){
                    if(!overflow.Add(next))throw new InvalidDataException("SQLite overflow cycle");
                    var extra=Page(next);int n=Math.Min(usable-4,total-copied);
                    Buffer.BlockCopy(extra,4,payload,copied,n);copied+=n;next=checked((int)U32(extra,0));
                }
                var row=Record(payload);
                if(firstColumnEquals==null || (row.Count>0 && Convert.ToString(row[0])==firstColumnEquals))yield return row;
            }
        }
    }
    bool FirstColumnDiffers(byte[] bytes,int start,int count,string expected)
    {
        int at=start,end=start+count;
        if(count<10)return false;
        ulong header=Var(bytes,ref at,end);
        if(header>(ulong)count || at>=start+(int)header)return false;
        ulong serial=Var(bytes,ref at,start+(int)header);
        if(serial<13 || (serial&1)==0)return false;
        ulong size=(serial-13)/2;
        if(header+size>(ulong)count)return false;
        return encoding.GetString(bytes,start+(int)header,(int)size)!=expected;
    }
    List<object> Record(byte[] b)
    {
        int h=0,end=checked((int)Var(b,ref h,b.Length)),value=end;
        if(end>b.Length)throw new InvalidDataException("SQLite record header");
        var row=new List<object>();
        while(h<end){
            ulong serial=Var(b,ref h,end);int n=serial>=12?checked((int)((serial-12)/2)):serial<=4?(int)serial:serial==5?6:serial==6||serial==7?8:0;
            if(value+(long)n>b.Length)throw new InvalidDataException("SQLite record value");
            object item=null;
            if(serial>=13&&(serial&1)==1)item=encoding.GetString(b,value,n);
            else if(serial>=12){item=null;}
            else if(serial==8||serial==9)item=(long)serial-8;
            else if(serial>=1&&serial<=6){long number=(b[value]&128)!=0?-1:0;for(int j=0;j<n;j++)number=(number<<8)|b[value+j];item=number;}
            else if(serial==7){var v=new byte[8];Buffer.BlockCopy(b,value,v,0,8);if(BitConverter.IsLittleEndian)Array.Reverse(v);item=BitConverter.ToDouble(v,0);}
            row.Add(item);value+=n;
        }return row;
    }
}
