using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading;

namespace SaveToolManager.Platform
{
    public static partial class ConsoleBackup
    {
        // Backups belong to the profile/title, not to the existence of a live image.
        public static PreviewGame[] AttachInventory(string root,int user,PreviewGame[] games,BackupDevice[] devices,CancellationToken cancel)
        {
            var installed=games.Where(g=>!g.importOnly||g.platform=="PS4").ToList();
            var external=ExternalList(root,user,null,devices,cancel,installed.Select(g=>g.id).ToArray());
            var titles=new HashSet<string>(external.Select(b=>b.gameTitleId),StringComparer.Ordinal);
            foreach(var device in devices){
                if(device.index<0||device.index>8||device.identity==0||device.path!=DevicePath(device.index))continue;
                string parent=Path.Combine(Resolve(root,device.path),device.index==0?"backups":"SaveToolManager/backups",user.ToString("x8"));
                try{NoLinks(root,parent);if(Directory.Exists(parent))foreach(string path in Directory.EnumerateDirectories(parent).Take(8192)){cancel.ThrowIfCancellationRequested();NoLinks(root,path);string id=Path.GetFileName(path);if(SaveToolInstalledReader.IsSaveTitle(id))titles.Add(id);}}catch(IOException){}catch(UnauthorizedAccessException){}
            }
            foreach(string id in titles.OrderBy(id=>id,StringComparer.Ordinal))if(!installed.Any(g=>g.id==id))installed.Add(new PreviewGame{id=id,title=id,slug=id,platform=SaveToolInstalledReader.IsPs4Title(id)?"PS4":"PS5",type="game",importOnly=true,description="Jogo não instalado. Os saves continuam disponíveis para importação.",saveSupport=PreviewFeatureSupport.Supported,saveSlots=new PreviewSlot[0],savesScanned=true});
            foreach(var game in installed){
                cancel.ThrowIfCancellationRequested();
                var copies=List(root,user,game.id,devices,cancel).Concat(external.Where(b=>b.gameTitleId==game.id)).ToArray();
                var local=(game.saveSlots??new PreviewSlot[0]).Where(s=>!s.backupOnly).ToList();
                game.backupCount=copies.Count(b=>!b.IsExternal);game.externalCount=copies.Count(b=>b.IsExternal);
                foreach(var group in copies.GroupBy(b=>b.contents.saveTitleId+"/"+b.contents.directoryName)){
                    var slot=group.First().contents;
                    if(local.Any(s=>s.saveTitleId==slot.saveTitleId&&s.directoryName==slot.directoryName))continue;
                    slot.backupOnly=true;local.Add(slot);
                }
                game.saveSlots=local.ToArray();game.saveCount=local.Count(s=>!s.backupOnly);
                game.saveBytes=local.Where(s=>!s.backupOnly).Sum(s=>System.Math.Max(0,s.bytes));
                if(local.Count>0)game.saveSupport=PreviewFeatureSupport.Supported;
            }
            return installed.Where(g=>!g.importOnly||g.saveCount>0||g.backupCount>0||g.externalCount>0).ToArray();
        }
    }
}
