using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Security.Cryptography;
using System.Threading;
using Newtonsoft.Json.Linq;
using SaveToolManager.Platform;
using UnityEditor;
using UnityEngine;

namespace SaveToolManager.Editor
{
    public static class SaveToolIntegrationVerification
    {
        const string Set="NPWR12345_00";
        const int User=0x1234;
        static int checks;
        static void Check(bool condition,string message){if(!condition)throw new Exception(message);checks++;Debug.Log("[STM test] "+message);}
        static void Put(string path,byte[] data){Directory.CreateDirectory(Path.GetDirectoryName(path));File.WriteAllBytes(path,data);}
        static byte[] Utf(string s){return Encoding.UTF8.GetBytes(s);}
        static void U32(byte[] b,int p,uint n){for(int i=3;i>=0;i--){b[p+i]=(byte)n;n>>=8;}}
        static void U64(byte[] b,int p,ulong n){for(int i=7;i>=0;i--){b[p+i]=(byte)n;n>>=8;}}
        internal static byte[] Archive()
        {
            var conf=new JObject{["trophyNpCommId"]=Set,["defaultLanguage"]="en-US",["trophies"]=new JArray(
                new JObject{["id"]=2,["grade"]="B"},new JObject{["id"]=9,["grade"]="S",["hidden"]=true},new JObject{["id"]=15,["grade"]="P"})};
            string[] names={"tropconf.json","tropmeta_en-US.json","tropmeta_pt-BR.json","tropmeta_es-ES.json"};
            var payloads=new byte[4][];payloads[0]=Utf(conf.ToString());
            for(int i=1;i<4;i++)payloads[i]=Utf(new JObject{["trophyNpCommId"]=Set,["metadata"]=new JObject{["trophyMetadata"]=new JArray(new[]{2,9,15}.Select(id=>new JObject{["id"]=id,["name"]=(i==1?"Earned":i==2?"Conquistado":"Conseguido")+id,["detail"]="Description "+id}))}}.ToString());
            int offset=96+64*4;var bytes=new byte[offset+payloads.Sum(p=>p.Length)];U32(bytes,0,0xb228c60a);U64(bytes,8,(ulong)bytes.Length);U32(bytes,16,4);U32(bytes,20,64);
            for(int i=0;i<4;i++){int row=96+i*64;Buffer.BlockCopy(Utf(names[i]),0,bytes,row,names[i].Length);U64(bytes,row+32,(ulong)offset);U64(bytes,row+40,(ulong)payloads[i].Length);Buffer.BlockCopy(payloads[i],0,bytes,offset,payloads[i].Length);offset+=payloads[i].Length;}return bytes;
        }
        internal static byte[] Progress()
        {
            var data=new byte[1024];U32(data,0,0x54325444);U32(data,8,3);
            uint[] kinds={2,0x300,0x800},sizes={48,16,32},counts={1,1,3};int at=144;
            for(int i=0;i<3;i++){int d=48+i*32;U32(data,d,kinds[i]);U32(data,d+4,sizes[i]);U32(data,d+12,counts[i]);U64(data,d+16,(ulong)at);
                for(int j=0;j<counts[i];j++){U32(data,at,kinds[i]);U32(data,at+4,sizes[i]);int body=at+16;
                    if(i==0)U32(data,body+40,User);else if(i==1)Buffer.BlockCopy(Utf(Set),0,data,body,12);
                    else{U32(data,body,(uint)new[]{2,9,15}[j]);U32(data,body+4,j==1?1u:0x10u);if(j==1)U64(data,body+16,63835596800000000UL);}
                    at+=(int)sizes[i]+16;
                }
            }
            var raw=new byte[1120];U32(raw,0,0x54325044);U32(raw,4,0x10000);U32(raw,12,1056);U32(raw,36,1);Buffer.BlockCopy(data,0,raw,64,1024);
            using(var hash=SHA256.Create())Buffer.BlockCopy(hash.ComputeHash(data),0,raw,1088,32);return raw;
        }
        static string HashTree(string root)
        {
            using(var hash=SHA256.Create())return string.Join("|",Directory.GetFiles(root,"*",SearchOption.AllDirectories).OrderBy(p=>p).Select(p=>p+Convert.ToBase64String(hash.ComputeHash(File.ReadAllBytes(p)))));
        }
        [MenuItem("Save Tool Manager/Verify Console Readers and Languages")]
        public static void Run()
        {
            checks=0;
            SaveToolReleaseVerification.Run(Check);
            SaveToolExitVerification.Run(Check);
            SaveToolSaveVerification.Run(Check);
            SaveToolBackupVerification.Run(Check);
            SaveToolRestoreVerification.Run(Check);
            SaveToolRecoveryVerification.Run(Check);
            SaveToolBackupMetadataVerification.Run(Check);
            SaveToolImportVerification.Run(Check);
            string root=Path.GetFullPath("Temp/SaveToolReaderTests/"+Guid.NewGuid().ToString("N"));
            string storage=Path.Combine(root,"data/SaveToolManager"),storageError;
            Check(!ConsoleStorage.Prepare(storage,false,CancellationToken.None,out storageError)&&!Directory.Exists(storage),"Private folder is not created before confirmed Legacy access");
            Check(ConsoleStorage.Prepare(storage,true,CancellationToken.None,out storageError)&&File.ReadAllText(Path.Combine(storage,"startup.txt")).Contains(ConsolePlatform.TitleId),"Private folder and startup write/read verified after access");
            File.WriteAllText(Path.Combine(storage,"existing.txt"),"preserve me");
            Check(ConsoleStorage.Prepare(storage,true,CancellationToken.None,out storageError)&&File.ReadAllText(Path.Combine(storage,"existing.txt"))=="preserve me","Repeated startup preserves existing application data");
            string occupied=Path.Combine(storage,"occupied");File.WriteAllText(occupied,"file");
            Check(!ConsoleStorage.Prepare(occupied,true,CancellationToken.None,out storageError)&&storageError!=null,"Private-storage failure is reported without crashing startup");
            using(var stopped=new CancellationTokenSource()){
                stopped.Cancel();bool stoppedBeforeWrite=false;
                try{ConsoleStorage.Prepare(storage+"-cancelled",true,stopped.Token,out storageError);}catch(OperationCanceledException){stoppedBeforeWrite=true;}
                Check(stoppedBeforeWrite&&!Directory.Exists(storage+"-cancelled"),"Cancelled startup does not create private storage");
            }
            string app=Path.Combine(root,"user/app/PPSA12345/sce_sys");
            Put(Path.Combine(app,"param.json"),Utf("{\"titleId\":\"PPSA12345\",\"contentVersion\":\"01.002.000\",\"localizedParameters\":{\"en-US\":{\"titleName\":\"Test game\"},\"pt-BR\":{\"titleName\":\"Jogo de teste\"},\"es-ES\":{\"titleName\":\"Juego de prueba\"}}}"));
            Put(Path.Combine(root,"user/app/CUSA12345/sce_sys/param.json"),Utf("{\"titleId\":\"CUSA12345\"}"));
            Put(Path.Combine(root,"user/app/PPSA42702/sce_sys/param.json"),Utf("{\"titleId\":\"PPSA42702\"}"));
            Put(Path.Combine(app,"trophy2/npbind.dat"),Utf("\0"+Set+"\0"));
            string archive=Path.Combine(root,"user/trophy2/nobackup/conf/"+Set+"/TROPHY.UCP");Put(archive,Archive());
            string progress=Path.Combine(root,"user/home/00001234/trophy2/nobackup/data/"+Set+"/TRPTITLE.DAT");Put(progress,Progress());
            Put(Path.Combine(root,"system_data/priv/mms/app.db"),File.ReadAllBytes("Tools/Tests/Fixtures/installed.db"));
            string before=HashTree(root);
            foreach(string language in new[]{"pt-BR","en-US","es-ES"}){
                var result=ConsoleCatalog.Read(root,User,language,CancellationToken.None);
                Check(result.available&&result.games.Length==2&&result.games.Any(g=>g.id=="CUSA12345"&&g.platform=="PS4")&&!result.games.Any(g=>g.id==ConsolePlatform.TitleId),"PS5 and PS4 inventory, own application excluded: "+language);
                var game=result.games.Single(g=>g.id=="PPSA12345");Check(game.bytes==2147483648L&&game.hours==2&&game.lastPlayed=="2026-12-01T14:30:00Z"&&game.version=="01.002.000","SQLite size, per-user activity, param version");
                Check(game.total==3&&game.earned==1&&game.progressKnown,"Verified aggregate progress: "+language);
                Check(game.trophies[1].id==9&&game.trophies[1].earned&&game.trophies[1].hidden&&game.trophies[1].grade==2&&!game.trophies[0].earned,"Non-contiguous trophy IDs and unlock bit, hidden flag, grade");
                Check(game.title==(language=="pt-BR"?"Jogo de teste":language=="es-ES"?"Juego de prueba":"Test game"),"Localized installed title");
                Check(game.trophies[1].name==(language=="pt-BR"?"Conquistado9":language=="es-ES"?"Conseguido9":"Earned9"),"Localized UCP metadata");
            }
            Check(HashTree(root)==before,"Installed and trophy reads leave source files unchanged");
            Put(Path.Combine(root,"system_data/priv/mms/app.db"),File.ReadAllBytes("Tools/Tests/Fixtures/installed-no-time.db"));
            Put(Path.Combine(root,"system_data/priv/system_logger2/nobackup/database/sl2_log.db"),File.ReadAllBytes("Tools/Tests/Fixtures/activity.db"));
            string activityBefore=HashTree(root);var sessions=ConsoleCatalog.Read(root,User,"en-US",CancellationToken.None).games.Single(g=>g.id=="PPSA12345");
            Check(sessions.playedSeconds==509&&sessions.playtimeFromSessions,"Spectrum session fallback: deduplication, per-user multiplayer foreground, correct event type");
            Check(HashTree(root)==activityBefore,"Session fallback does not modify the console databases");
            Check(SaveToolCanvas.FormatSize(512*1048576L).EndsWith(" MB")&&SaveToolCanvas.FormatSize(2*1073741824L).EndsWith(" GB")&&SaveToolCanvas.FormatSize(-1)=="—","Size uses MB below one GB and preserves unknown values");
            var dds=new byte[144];Buffer.BlockCopy(Utf("DDS "),0,dds,0,4);dds[12]=dds[16]=4;Buffer.BlockCopy(Utf("DXT5"),0,dds,84,4);dds[128]=255;dds[136]=0;dds[137]=248;
            int avatarWidth,avatarHeight;var rgba=SaveToolProfile.DecodeDds(dds,out avatarWidth,out avatarHeight);
            Check(avatarWidth==4&&avatarHeight==4&&rgba.Length==64&&rgba[0]==255&&rgba[3]==255,"Console DDS avatar decodes to RGBA without platform compressed texture support");
            Put(Path.Combine(root,"system_data/priv/cache/profile/0x00001234/avatar128.dds"),dds);
            Check(SaveToolProfile.Avatar(root,User)!=null&&SaveToolProfile.Avatar(root,User+1)==null,"Avatar lookup is isolated by active profile");
            var foreign=ConsoleCatalog.Read(root,User+1,"en-US",CancellationToken.None).games.Single(g=>g.id=="PPSA12345");Check(!foreign.progressKnown&&foreign.trophies.Length==3,"Missing user progress remains unknown, metadata retained");
            Put(Path.Combine(root,"user/home/00001235/trophy2/nobackup/data/"+Set+"/TRPTITLE.DAT"),Progress());
            Check(!ConsoleCatalog.Read(root,User+1,"en-US",CancellationToken.None).games.Single(g=>g.id=="PPSA12345").progressKnown,"Progress belonging to a different user is rejected");
            var corrupt=Progress();corrupt[200]^=1;Put(progress,corrupt);
            Check(!ConsoleCatalog.Read(root,User,"en-US",CancellationToken.None).games.Single(g=>g.id=="PPSA12345").progressKnown,"Corrupted SHA-256 page does not become zero progress");
            Put(archive,new byte[100]);var damaged=ConsoleCatalog.Read(root,User,"en-US",CancellationToken.None);Check(damaged.games.Length==2&&damaged.metadataFailures==1&&!damaged.games.Single(g=>g.id=="PPSA12345").progressKnown,"Corrupt UCP preserves installed entry and reports failure");
            Check(!ConsoleCatalog.Read(root+"-absent",User,"en-US",CancellationToken.None).available,"Unavailable storage is distinct from an empty library");
            Directory.CreateDirectory(Path.Combine(root+"-empty","user/app"));Check(ConsoleCatalog.Read(root+"-empty",User,"en-US",CancellationToken.None).available,"Readable empty storage is available");
            var cancel=new CancellationTokenSource();cancel.Cancel();bool cancelled=false;try{ConsoleCatalog.Read(root,User,"en-US",cancel.Token);}catch(OperationCanceledException){cancelled=true;}Check(cancelled,"Cancelled catalog does not publish results");
            Check(ConsolePlatform.Launch("CUSA12345",User)=="invalid_title"&&ConsolePlatform.Launch(ConsolePlatform.TitleId,User)=="invalid_title"&&ConsolePlatform.Launch("PPSA12345",User)=="console_only","Launch rejects invalid/self titles and stays inert in Editor");
            Check(SaveToolLanguage.Resolve(SystemLanguage.Portuguese)=="pt-BR"&&SaveToolLanguage.Resolve(SystemLanguage.Spanish)=="es-ES"&&SaveToolLanguage.Resolve(SystemLanguage.Japanese)=="en-US","System language mapping and English fallback");
            string previous=SaveToolLanguage.Override;
            try{foreach(string language in new[]{"en-US","es-ES","pt-BR"}){
                SaveToolLanguage.Override=language;SaveToolLanguage.Initialize();
                Check(SaveToolLanguage.Text("Troféus")== (language=="en-US"?"Trophies":language=="es-ES"?"Trofeos":"Troféus"),"Translated label "+language);
                Check(SaveToolLanguage.Text("2 / 3 conquistados")== (language=="en-US"?"2 / 3 earned":language=="es-ES"?"2 / 3 conseguidos":"2 / 3 conquistados"),"Translated dynamic progress "+language);
                Check(SaveToolLanguage.Text("Sem suporte a troféus")== (language=="en-US"?"No support for trophies":language=="es-ES"?"Sin soporte para trofeos":"Sem suporte a troféus"),"Translated feature status "+language);
            }}finally{SaveToolLanguage.Override=previous;SaveToolLanguage.Initialize();}
            SaveToolWorkerVerification.Run(Check);
            SaveToolPs4Verification.Run(Check);
            SaveToolPs4ImportVerification.Run(Check);
            SaveToolApolloVerification.Run(Check);
            SaveToolPs4RestoreVerification.Run(Check);
            SaveToolBatchVerification.Run(Check);
            SaveToolShareVerification.Run(Check);
            SaveToolTrophyBackupVerification.Run(Check);
            SaveToolTrophyRestoreVerification.Run(Check);
            Directory.CreateDirectory("Artifacts/ConsoleIntegration");File.WriteAllText("Artifacts/ConsoleIntegration/reader-validation.txt","PASS "+checks+" checks\n"+DateTime.UtcNow.ToString("O")+"\nSynthetic UCP/T2PD and installed fixtures. No console contacted.\n");
            Debug.Log("[STM] INTEGRATION PASS "+checks);
        }
    }
}
