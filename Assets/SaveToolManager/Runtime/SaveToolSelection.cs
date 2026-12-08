using System;
using System.Collections.Generic;
using System.Linq;
using SaveToolManager.Platform;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace SaveToolManager
{
    public sealed partial class SaveToolCanvas
    {
        readonly HashSet<string> checkedSlots=new HashSet<string>(StringComparer.Ordinal);
        readonly HashSet<string> checkedBackups=new HashSet<string>(StringComparer.Ordinal);
        PreviewBackup[] confirmedBackups;
        ScrollRect reviewScroll;
        bool IsSavePanel=>screen==PreviewScreen.Saves||screen==PreviewScreen.Backup||screen==PreviewScreen.Restore;
        static string SlotKey(PreviewSlot slot)=>ConsoleSaveBatch.SlotKey(slot);
        static string BackupKey(PreviewBackup item)=>item.IsExternal?"external:"+item.externalPath+(item.shareZip?"#"+item.shareSlot:""):"own:"+(item.directory??item.source+"/"+item.created+"/"+SlotKey(item.contents));
        public int SaveSelectionCount=>screen==PreviewScreen.Restore?checkedBackups.Count:checkedSlots.Count;
        public int SelectedSaveAction=>saveAction;
        void ClearSaveSelection(){checkedSlots.Clear();checkedBackups.Clear();confirmedBackups=null;reviewScroll=null;}
        PreviewSlot[] OperationSlots()=>checkedSlots.Count>0?slots.Where(s=>checkedSlots.Contains(SlotKey(s))).ToArray():new[]{Slot};
        PreviewBackup[] OperationBackups()=>checkedBackups.Count>0?backups.Where(b=>checkedBackups.Contains(BackupKey(b))).ToArray():backups.Length>0?new[]{backups[backupIndex]}:new PreviewBackup[0];
        PreviewSlot BackupTarget(PreviewBackup item)=>slots.FirstOrDefault(s=>SlotKey(s)==SlotKey(item.contents))??item.contents;
        public void SelectAllSaveSlots(){
            if(backupBusy||confirming||MenuVisible||screen!=PreviewScreen.Saves||slots==null)return;
            var local=slots.Where(s=>!s.backupOnly).ToArray();
            bool all=local.Length>0&&local.All(s=>checkedSlots.Contains(SlotKey(s)));
            checkedSlots.Clear();if(!all)foreach(var slot in local)checkedSlots.Add(SlotKey(slot));
            Draw();
        }
        public void ToggleSaveSelection(){
            if(backupBusy||confirming||MenuVisible)return;
            if(screen==PreviewScreen.Saves&&slots.Length>0){
                string key=SlotKey(Slot);if(!checkedSlots.Remove(key))checkedSlots.Add(key);
                if(OperationSlots().Any(s=>s.backupOnly))saveAction=1;
            }else if(screen==PreviewScreen.Restore&&backups.Length>0){
                var item=backups[backupIndex];string key=BackupKey(item);
                if(!checkedBackups.Remove(key)){
                    var selection=backups.Where(b=>checkedBackups.Contains(BackupKey(b))).Concat(new[]{item}).ToArray();
                    try{ConsoleSaveBatch.Validate(selection);}catch(InvalidOperationException e){ShowNotification(BatchSelectionError(e.Message));return;}
                    checkedBackups.Add(key);
                }
            }else return;
            var offset=listContent==null?Vector2.zero:listContent.anchoredPosition;
            Draw();if(listContent!=null)listContent.anchoredPosition=offset;
        }
        static string BatchSelectionError(string code)=>SaveToolLanguage.Text(code=="batch_mixed"?"Selecione apenas saves externos para importar ou backups da sua conta para restaurar.":code=="batch_duplicate_slot"?"Selecione somente uma cópia por slot. Desmarque a anterior para escolher outra.":"Selecione ao menos um save.");
        void SelectionBox(RectTransform row,bool selected){
            var outline=Surface(row,"Selection box",22,45,24,24,selected?Pale:Color.clear,5,1);outline.borderColor=Accent;
            if(selected)Label(row,"Selection check","✓",22,43,24,27,19,Ink,TextAnchor.MiddleCenter,false);
        }
        void AcceptImportedBackups(PreviewBackup[] results){
            if(results.Length==0)return;
            foreach(var result in results){result.imported=true;result.importApplied=false;result.importStatusKnown=true;}
            var keys=new HashSet<string>(results.Select(BackupKey));
            backups=results.Concat(backups.Where(b=>!keys.Contains(BackupKey(b)))).ToArray();
            checkedBackups.Clear();if(results.Length>1)foreach(var b in results)checkedBackups.Add(BackupKey(b));
            backupIndex=0;filter=1;pendingFocus=null;screen=PreviewScreen.Restore;
        }
        void DrawBatchReview(PreviewBackup[] items,bool external){
            Label(modal,"Batch heading",SaveToolLanguage.Text("{0} saves selecionados",items.Length),84,421,1752,36,23,Accent,localize:false);
            var view=Box(modal,"Batch review list",84,476,1752,350);view.gameObject.AddComponent<RectMask2D>();
            reviewScroll=view.gameObject.AddComponent<ScrollRect>();reviewScroll.horizontal=false;reviewScroll.movementType=ScrollRect.MovementType.Clamped;reviewScroll.scrollSensitivity=45;reviewScroll.viewport=view;
            var content=Box(view,"Batch review entries",0,0,1752,Mathf.Max(350,items.Length*72));reviewScroll.content=content;
            for(int i=0;i<items.Length;i++){
                var item=items[i];float y=i*72;
                Label(content,"Source "+i,BackupName(item),0,y,680,29,20,localize:false);
                Label(content,"Origin "+i,SaveToolLanguage.Text(item.source)+" · "+(consoleData?SaveToolLanguage.Date(item.created):item.created),0,y+31,680,25,14,Muted,localize:false);
                Label(content,"Arrow "+i,"→",740,y,100,53,26,Accent,TextAnchor.MiddleCenter,false);
                Label(content,"Target "+i,SaveToolLanguage.Text(item.contents.Label),900,y,650,29,20,localize:false);
                Label(content,"Target state "+i,external?"Adaptar à sua conta":BackupTarget(item).backupOnly?"Criar slot":"Substituir slot",900,y+31,650,25,14,Muted);
                Label(content,"Size "+i,SlotSize(item.contents),1580,y,172,53,17,Muted,TextAnchor.MiddleRight);
                Rule(content,0,y+65,1752);
            }
            if(items.Length>4)Label(modal,"Review scroll hint","↑ ↓  Revisar lista",1400,427,436,30,15,Muted,TextAnchor.MiddleRight);
        }
        static string BatchOutcome<T,R>(SaveBatchResult<T,R> result,int total,string success,string stopped,Func<T,string> name){
            if(result.error==null&&!result.cancelled&&!result.stopped)return SaveToolLanguage.Text(success,total);
            return SaveToolLanguage.Text(stopped,result.completed.Count,total,name(result.stoppedItem));
        }
    }
}
