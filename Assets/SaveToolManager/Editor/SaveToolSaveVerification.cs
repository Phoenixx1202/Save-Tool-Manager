using System;
using System.IO;
using System.Linq;
using System.Threading;
using SaveToolManager.Platform;

namespace SaveToolManager.Editor
{
    public static class SaveToolSaveVerification
    {
        public static PreviewSlot[] VerifiedSlots;
        static void Put(string p,byte[] bytes){Directory.CreateDirectory(Path.GetDirectoryName(p));File.WriteAllBytes(p,bytes);}
        static byte[] Image(byte version=2)
        {
            var b=new byte[131072];b[0]=version;
            Buffer.BlockCopy(BitConverter.GetBytes(20130315UL),0,b,8,8);
            Buffer.BlockCopy(BitConverter.GetBytes(65536U),0,b,32,4);
            Buffer.BlockCopy(BitConverter.GetBytes(2UL),0,b,56,8);return b;
        }
        public static void Run(Action<bool,string> check)
        {
            string root=Path.GetFullPath("Temp/SaveToolSaves/"+Guid.NewGuid().ToString("N"));
            string home=Path.Combine(root,"user/home/00001234/savedata_prospero");
            string db=Path.Combine(root,"system_data/savedata_prospero/00001234/db/user/savedata.db");
            Put(db,File.ReadAllBytes("Tools/Tests/Fixtures/saves.db"));
            Put(Path.Combine(root,"system_data/priv/mms/appinfo.db"),File.ReadAllBytes("Tools/Tests/Fixtures/save-appinfo.db"));
            for(int i=0;i<10;i++)Put(Path.Combine(home,i<8?"PPSA12345":"PPSA33333","sdimg_save"+i.ToString("00")),Image());
            foreach(string name in new[]{"sdimg_foreign","sdimg_sce_bu_save00","save00.bin",".temp"})Put(Path.Combine(home,"PPSA12345",name),Image());
            Put(Path.Combine(home,"PPSA33333/shared"),Image());Put(Path.Combine(home,"PPSA99999/sdimg_uninstalled"),Image());
            Put(Path.Combine(home,"CUSA12345/sdimg_ps4"),Image(1));
            Put(Path.Combine(root,"user/home/00001235/savedata_prospero/PPSA12345/another"),Image());
            string[] ids={"PPSA12345","PPSA22222","PPSA44444"};
            Func<ConsoleSaveSnapshot> read=()=>ConsoleSaves.Read(root,0x1234,ids,CancellationToken.None);
            var original=Directory.GetFiles(root,"*",SearchOption.AllDirectories).ToDictionary(p=>p,File.ReadAllBytes);
            var s=read();var slots=s.titles[ids[0]];
            VerifiedSlots=slots;
            check(slots.Length==10,"Saves: ten actual files, region/base ID mapping, system backups and foreign owner excluded");
            check(slots[0].name=="Capítulo 1"&&slots[0].detail=="Descrição real 1"&&slots[0].directoryName=="save00"&&slots[0].bytes==131072&&slots[0].updated=="2026-12-01T14:30:00.0000000Z","Saves: database metadata and exact image size, stable slot identity");
            check(s.titles[ids[1]].Length==1&&s.titles[ids[1]][0].directoryName=="shared"&&s.titles[ids[2]].Length==0,"Saves: INSTALL_DIR_SAVEDATA alias without assigning regional metadata to the wrong app");
            check(!s.complete&&s.error=="save_owner_mismatch","Saves: mismatched owner reported, never silently treated as empty");
            check(original.Count==Directory.GetFiles(root,"*",SearchOption.AllDirectories).Length&&original.All(p=>p.Value.SequenceEqual(File.ReadAllBytes(p.Key))),"Saves: source images and databases remain byte-for-byte unchanged");
            foreach(string id in ids)Put(Path.Combine(root,"user/app/"+id+"/sce_sys/param.json"),System.Text.Encoding.UTF8.GetBytes("{\"titleId\":\""+id+"\"}"));
            var catalog=ConsoleCatalog.Read(root,0x1234,"pt-BR",CancellationToken.None);
            var game=catalog.games.Single(g=>g.id==ids[0]);
            check(game.HasSaves&&game.saveCount==10&&game.saveBytes==1310720&&game.saveSlots[9].directoryName=="save09","Saves: console catalog carries real slots and byte totals into the UI model");
            check(catalog.games.Single(g=>g.id==ids[2]).saveCount==0&&!catalog.games.Single(g=>g.id==ids[2]).HasSaves,"Saves: installed games without saves are retained without invented support");
            var foreign=ConsoleSaves.Read(root,0x1235,ids,CancellationToken.None);
            check(foreign.titles[ids[0]].Length==1&&foreign.titles[ids[0]][0].directoryName=="another","Saves: inventory isolated to current user");
            check(ConsoleSaves.Read(root,-1,ids,CancellationToken.None).titles.Count==0&&ConsoleSaves.Read(root,255,ids,CancellationToken.None).error=="active_user_unavailable","Saves: unavailable/guest profile never enumerates other homes");
            Put(db,new byte[100]);s=read();
            check(s.titles[ids[0]].Length>0&&s.titles[ids[0]].All(x=>!x.metadataKnown)&&s.error.StartsWith("save_metadata_"),"Saves: damaged DB preserves genuine image names, size and timestamps");
            string bad=Path.Combine(home,"PPSA12345/invalid");Put(bad,Image(1));long length;
            check(!ConsoleSaves.IsPs5Image(bad,out length),"Saves: PS4 image rejected even inside PS5 directory");
            Put(bad,new byte[20]);check(!ConsoleSaves.IsPs5Image(bad,out length),"Saves: short or unknown image rejected");
            var truncated=Image();Buffer.BlockCopy(BitConverter.GetBytes(4UL),0,truncated,56,8);Put(bad,truncated);
            check(!ConsoleSaves.IsPs5Image(bad,out length),"Saves: truncated image geometry rejected");
            string empty=root+"-empty";Directory.CreateDirectory(Path.Combine(empty,"user/home/00001234"));
            check(ConsoleSaves.Read(empty,0x1234,ids,CancellationToken.None).complete,"Saves: accessible home with no saves distinguished from access failure");
            check(!ConsoleSaves.Read(root+"-missing",0x1234,ids,CancellationToken.None).complete,"Saves: missing/inaccessible profile does not report zero verified saves");
            using(var cancelled=new CancellationTokenSource()){
                cancelled.Cancel();bool thrown=false;try{ConsoleSaves.Read(root,0x1234,ids,cancelled.Token);}catch(OperationCanceledException){thrown=true;}
                check(thrown,"Saves: cancelled user load cannot publish inventory");
            }
        }
    }
}
