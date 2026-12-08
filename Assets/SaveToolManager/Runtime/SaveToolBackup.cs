using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SaveToolManager.Platform;
using UnityEngine;

namespace SaveToolManager
{
    public sealed partial class SaveToolCanvas
    {
        bool backupBusy;
        CancellationTokenSource backupCancellation;
        BackupDevice[] backupDevices=new BackupDevice[0];
        string backupPhase="Copiando e verificando backup… {0}%";
        string batchProgressPrefix="";
        int observedBackupUser;
        bool restoreInProgress;
        long backupDone,backupTotal;
        float nextBackupProbe;
        bool refreshingSaves;
        float nextSaveVolumeCheck;
        float nextInventoryRefresh;
        string saveVolumeSignature="";
        async void RefreshSaveInventory()
        {
            if(!consoleData||loading||exitPending||MenuVisible||backupBusy||refreshingSaves)return;
            refreshingSaves=true;nextInventoryRefresh=Time.unscaledTime+15;int generation=loadGeneration,user=consoleUser;var cancel=consoleCancellation?.Token??CancellationToken.None;
            try{
                var devices=ConsoleBackup.Devices();saveVolumeSignature=string.Join("|",devices.Select(d=>d.index+":"+d.identity));
                var snapshot=games.Where(g=>!g.importOnly||g.platform=="PS4").Select(g=>new PreviewGame{id=g.id,platform=g.platform,title=g.title,slug=g.slug,type=g.type,importOnly=g.importOnly,description=g.description}).ToArray();
                await consoleWork.Run(()=>{
                    var saves=ConsoleSaves.Read("/",user,snapshot.Select(g=>g.id),cancel);
                    var list=snapshot.ToList();ConsoleCatalog.AddPs4SaveTitles(list,saves);snapshot=list.ToArray();
                    foreach(var game in snapshot){game.saveSlots=saves.titles.TryGetValue(game.id,out var found)?found:new PreviewSlot[0];game.savesScanned=saves.complete;}
                    snapshot=ConsoleBackup.AttachInventory("/",user,snapshot,devices,cancel);
                });
                cancel.ThrowIfCancellationRequested();
                if(this==null||exitPending||generation!=loadGeneration||user!=ConsolePlatform.ActiveUser()||screen!=PreviewScreen.Library||MenuVisible||SortMenuOpen||(search!=null&&search.isFocused))return;
                string selectedId=games.Length>0?Game.id:null;
                string before=SaveInventorySignature(games);
                var focusObject=UnityEngine.EventSystems.EventSystem.current?.currentSelectedGameObject;string focus=focusObject==null?null:focusObject.GetComponent<PreviewControl>()?.key;
                var existing=games.Select((g,i)=>new{game=g,cover=covers[i],background=backgrounds[i]}).ToDictionary(x=>x.game.id);
                artGeneration++;
                games=snapshot.Select(item=>{if(item.importOnly||!existing.TryGetValue(item.id,out var old))return item;var game=old.game;game.saveSlots=item.saveSlots;game.saveCount=item.saveCount;game.saveBytes=item.saveBytes;game.backupCount=item.backupCount;game.externalCount=item.externalCount;game.savesScanned=item.savesScanned;if(item.HasSaves)game.saveSupport=item.saveSupport;return game;}).ToArray();
                covers=games.Select(g=>existing.TryGetValue(g.id,out var old)?old.cover:null).ToArray();backgrounds=games.Select(g=>existing.TryGetValue(g.id,out var old)?old.background:null).ToArray();
                selected=Math.Max(0,Array.FindIndex(games,g=>g.id==selectedId));
                if(screen==PreviewScreen.Library&&section==2&&before!=SaveInventorySignature(games)){if(focus!=null&&focus.StartsWith("game-"))focus="game-"+selected;Draw(focus);}
            }catch(OperationCanceledException){}catch(Exception e){Debug.LogWarning("[STM] Backup inventory: "+e.Message);}
            finally{refreshingSaves=false;}
        }
        static string SaveInventorySignature(PreviewGame[] items)=>string.Join("|",items.Select(g=>g.id+":"+g.saveCount+":"+g.backupCount+":"+g.externalCount+":"+string.Join(",",(g.saveSlots??new PreviewSlot[0]).Select(s=>s.saveTitleId+"/"+s.directoryName+":"+s.bytes+":"+s.updated+":"+s.name))));
        Func<int,BackupDevice> backupDeviceProbe=ConsoleBackup.ProbeSpace;
        BackupDevice SelectedBackupDevice=>backupDevices.FirstOrDefault(d=>d.index==deviceIndex);
        void ProbeBackupDevices()
        {
            backupDevices=Enumerable.Range(0,9).Select(backupDeviceProbe).Where(d=>d!=null).ToArray();
            var visible=backupDevices.Where(d=>filter==0?d.index==0:d.index>0).ToArray();
            if(!visible.Any(d=>d.index==deviceIndex))deviceIndex=visible.Length==0?-1:visible[0].index;
            nextBackupProbe=Time.unscaledTime+2;
        }
        bool TickBackup()
        {
            if(exitPending)return true;
            if(!consoleData)return false;
            if(!loading&&!backupBusy&&!MenuVisible&&screen==PreviewScreen.Library&&section==2&&Time.unscaledTime>=nextSaveVolumeCheck){
                nextSaveVolumeCheck=Time.unscaledTime+3;
                var signature=string.Join("|",ConsoleBackup.Devices().Select(d=>d.index+":"+d.identity));
                if(signature!=saveVolumeSignature||Time.unscaledTime>=nextInventoryRefresh)RefreshSaveInventory();
            }
            if(exitPending||backupBusy){
                Interlocked.Exchange(ref observedBackupUser,ConsolePlatform.ActiveUser());
                if(trackTrophyAccount){var account=ConsoleAccountActivation.Read(consoleUser,out var accountError);Volatile.Write(ref observedTrophyAccount,account?.accountId);}
                if(Input.GetKeyDown(KeyCode.Escape)||Input.GetKeyDown(backKey)||observedBackupUser!=consoleUser)backupCancellation?.Cancel();
                if(status!=null)status.text=batchProgressPrefix+SaveToolLanguage.Text(backupCancellation!=null&&backupCancellation.IsCancellationRequested?(restoreInProgress?"Cancelando restauração…":"Cancelando backup…"):backupPhase,(int)(100*Interlocked.Read(ref backupDone)/Math.Max(1,Interlocked.Read(ref backupTotal))));
                return true;
            }
            if(screen==PreviewScreen.TrophyRestore&&!confirming&&Time.unscaledTime>=nextTrophyScan)LoadTrophyPackages();
            if((screen==PreviewScreen.Backup||screen==PreviewScreen.TrophyBackup)&&Time.unscaledTime>=nextBackupProbe){
                string before=string.Join("|",backupDevices.Select(d=>d.index+":"+d.identity));ProbeBackupDevices();
                if(before!=string.Join("|",backupDevices.Select(d=>d.index+":"+d.identity)))Draw();
                else RefreshDeviceSpace();
            }
            return false;
        }
        async void BeginConsoleBackup()
        {
            if(exitPending||backupBusy)return;
#if UNITY_PS5 && !UNITY_EDITOR
            int user=ConsolePlatform.ActiveUser();var device=SelectedBackupDevice;
            if(user!=consoleUser||OperationSlots().Any(slot=>slot.owner!=user)){if(status!=null)status.text=SaveToolLanguage.Text("O usuário mudou. Abra novamente os saves.");return;}
            if(device==null){if(status!=null)status.text=SaveToolLanguage.Text("Destino de backup indisponível.");return;}
            if(!LegacyJailbreakClient.HasSystemAccess()){if(status!=null)status.text=SaveToolLanguage.Text("Acesso ao console indisponível.");return;}
            var selectedSlots=OperationSlots().ToArray();string title=Game.id;int generation=loadGeneration;
            if(selectedSlots.Any(slot=>slot.backupOnly))return;
            backupBusy=true;backupDone=0;backupTotal=Math.Max(1,selectedSlots.Sum(slot=>Math.Max(0,slot.bytes))*3);
            backupPhase="Copiando e verificando backup… {0}%";observedBackupUser=user;
            backupCancellation=new CancellationTokenSource();var cancellation=backupCancellation;
            foreach(var c in controls)if(c.key!="back")c.interactable=false;
            string message;
            try{
                var batch=await consoleWork.Run(()=>ConsoleSaveBatch.Run<PreviewSlot,BackupResult>(selectedSlots,cancellation.Token,(i,total,slot)=>{batchProgressPrefix=i+" / "+total+" · "+slot.Label+" · ";},selectedSlot=>{
                    var fresh=ConsoleSaves.Read("/",user,new[]{title},cancellation.Token);
                    PreviewSlot[] rows;var source=fresh.titles.TryGetValue(title,out rows)?rows.FirstOrDefault(s=>s.directoryName==selectedSlot.directoryName&&s.saveTitleId==selectedSlot.saveTitleId):null;
                    if(source==null)throw new System.IO.IOException("backup_source_changed");
                    return ConsoleBackup.Create("/",title,source,device,ConsoleBackup.Probe,cancellation.Token,(done,total)=>{Interlocked.Exchange(ref backupDone,done);Interlocked.Exchange(ref backupTotal,total);});
                }));
                foreach(var item in batch.completed){checkedSlots.Remove(SlotKey(item.Item1));Debug.Log("[STM] Backup verified: "+item.Item2.directory+" bytes="+item.Item2.bytes);}
                message=BatchOutcome(batch,selectedSlots.Length,"{0} backups concluídos.","{0} de {1} backups concluídos. Operação interrompida em {2}.",slot=>slot.Label);
                if(batch.error!=null){message+=" "+BackupError(batch.error);Debug.LogWarning("[STM] Backup batch stopped: "+batch.error);}
            }catch(OperationCanceledException){message=SaveToolLanguage.Text("Backup cancelado.");}
            catch(Exception e){message=BackupError(e);Debug.LogWarning("[STM] Backup failed: "+e.Message);}
            finally{backupBusy=false;batchProgressPrefix="";backupCancellation=null;cancellation.Dispose();}
            if(this==null||generation!=loadGeneration||ConsolePlatform.ActiveUser()!=user)return;
            ProbeBackupDevices();Draw();ShowNotification(message);
#else
            await Task.CompletedTask;
            if(status!=null)status.text=SaveToolLanguage.Text("Backup disponível somente no console.");
#endif
        }
        static string BackupError(Exception error)
        {
            string message=error.Message;
            if(message.StartsWith("backup_metadata_read_")||message=="recovery_metadata_missing"||message=="import_metadata_invalid"||message=="import_title_mismatch"||message=="recovery_account_mismatch")return SaveToolLanguage.Text("Não foi possível obter os metadados completos deste save. Nenhum backup incompleto foi publicado. Consulte backup.log.");
            return SaveToolLanguage.Text(message=="backup_ps4_key_invalid"?"A chave do save PS4 está ausente ou inválida. Backup não realizado.":message=="backup_device_changed"?"O dispositivo foi removido ou alterado. Backup não concluído.":
                message=="backup_source_changed"?"O save mudou durante a cópia. Feche o jogo e tente novamente.":
                message=="backup_no_space"?"Espaço insuficiente para o backup.":
                message=="backup_verification_failed"?"Falha na verificação do backup. Tente novamente.":
                "Não foi possível concluir o backup. Verifique espaço, formato e acesso ao destino.");
        }
        async void OpenConsoleBackups()
        {
            if(exitPending||backupBusy)return;backupBusy=true;backupDone=0;backupTotal=1;
            backupPhase="Lendo backups…";
            var cancellation=new CancellationTokenSource();backupCancellation=cancellation;
            int user=consoleUser,generation=loadGeneration;string title=Game.id;observedBackupUser=user;var selectedSlots=OperationSlots().Select(SlotKey).ToArray();
            foreach(var c in controls)if(c.key!="back")c.interactable=false;
            try{
                var devices=ConsoleBackup.Devices();
                var items=await consoleWork.Run(()=>ConsoleBackup.List("/",user,title,devices,cancellation.Token).Concat(ConsoleBackup.ExternalList("/",user,title,devices,cancellation.Token)).ToArray());
                if(this==null||generation!=loadGeneration||ConsolePlatform.ActiveUser()!=user)return;
                backups=items.Where(b=>selectedSlots.Contains(SlotKey(b.contents))).OrderByDescending(b=>b.ReadyToRestore).ThenByDescending(b=>b.created,StringComparer.Ordinal).ToArray();checkedBackups.Clear();filter=0;backupIndex=0;screen=PreviewScreen.Restore;Draw();
            }catch(OperationCanceledException){if(this!=null)Draw();}
            catch(Exception e){if(this!=null){Draw();if(status!=null)status.text=BackupError(e);}}
            finally{backupBusy=false;batchProgressPrefix="";backupCancellation=null;cancellation.Dispose();}
        }
        async void BeginConsoleRestore()
        {
            if(exitPending||backupBusy||!confirming||backups.Length==0||backupIndex<0||backupIndex>=backups.Length)return;
            var operation=confirmedBackups??OperationBackups();
            if(operation.Length==0)return;
            if(operation[0].IsExternal){BeginConsoleImport();return;}
            if(Game.importOnly){ShowNotification(SaveToolLanguage.Text("Instale o jogo correspondente antes de restaurar este backup."));return;}
#if UNITY_PS5 && !UNITY_EDITOR
            int user=ConsolePlatform.ActiveUser(),generation=loadGeneration;
            if(user!=consoleUser||operation.Any(b=>BackupTarget(b).owner!=user)){status.text=SaveToolLanguage.Text("O usuário mudou. Abra novamente os saves.");return;}
            string title=Game.id;var targets=operation.Select(b=>BackupTarget(b)).ToArray();
            var cancellation=new CancellationTokenSource();backupCancellation=cancellation;backupBusy=true;restoreInProgress=true;
            observedBackupUser=user;backupDone=0;backupTotal=1;backupPhase="Verificando backup… {0}%";
            foreach(var c in controls)if(c.key!="cancel-restore")c.interactable=false;
            string message;SaveBatchResult<PreviewBackup,RestoreResult> batch=null;
            try{
                batch=await consoleWork.Run(()=>ConsoleSaveBatch.Run<PreviewBackup,RestoreResult>(operation,cancellation.Token,(i,total,item)=>{batchProgressPrefix=i+" / "+total+" · "+item.contents.Label+" · ";},selectedBackup=>{
                    var selectedSlot=targets[Array.IndexOf(operation,selectedBackup)];
                    Action guard=()=>{if(Interlocked.CompareExchange(ref observedBackupUser,0,0)!=user)throw new OperationCanceledException();if(!LegacyJailbreakClient.HasSystemAccess())throw new System.IO.IOException("system_access_unavailable");};
                    guard();var fresh=ConsoleSaves.Read("/",user,new[]{title},cancellation.Token);
                    PreviewSlot[] rows;var target=fresh.titles.TryGetValue(title,out rows)?rows.FirstOrDefault(s=>s.directoryName==selectedSlot.directoryName&&s.saveTitleId==selectedSlot.saveTitleId):null;
                    if(target==null){
                        if(System.IO.File.Exists(selectedSlot.imagePath))throw new System.IO.IOException("restore_incompatible");
                        target=selectedSlot;
                    }
                    var result=ConsoleBackup.Restore("/",title,target,selectedBackup,ConsoleBackup.Probe,cancellation.Token,guard,ConsoleBackup.ReplaceSave,(phase,done,total)=>{backupPhase=phase;Interlocked.Exchange(ref backupDone,done);Interlocked.Exchange(ref backupTotal,total);});
                    if(!ConsoleBackup.MarkImportApplied("/",selectedBackup))result.metadataWarning=true;
                    Debug.Log("[STM] Restore committed: "+selectedSlot.imagePath+" safety="+result.safetyDirectory+" metadataWarning="+result.metadataWarning+" durabilityWarning="+result.durabilityWarning);
                    return result;
                },result=>result.metadataWarning||result.durabilityWarning));
                message=BatchOutcome(batch,operation.Length,"{0} saves restaurados.","{0} de {1} saves restaurados. Operação interrompida em {2}.",b=>b.contents.Label);
                if(batch.error!=null){message+=" "+RestoreFailure(batch.error);Debug.LogWarning("[STM] Restore batch stopped: "+batch.error);}
                if(batch.stopped)message+=" "+SaveToolLanguage.Text("Restauração concluída com aviso. Consulte o log antes de continuar.");
            }catch(OperationCanceledException){message=SaveToolLanguage.Text("Restauração cancelada. O slot não foi substituído.");}
            catch(Exception e){message=RestoreFailure(e);Debug.LogWarning("[STM] Restore batch failed: "+e);}
            finally{backupBusy=false;restoreInProgress=false;batchProgressPrefix="";backupCancellation=null;cancellation.Dispose();}
            if(this==null||generation!=loadGeneration||ConsolePlatform.ActiveUser()!=user)return;
            if(batch!=null){
                foreach(var item in batch.completed){int at=Array.FindIndex(slots,slot=>SlotKey(slot)==SlotKey(item.Item2.slot));if(at>=0)slots[at]=item.Item2.slot;checkedBackups.Remove(BackupKey(item.Item1));checkedSlots.Remove(SlotKey(item.Item2.slot));}
                Game.saveSlots=slots;Game.saveCount=slots.Count(slot=>!slot.backupOnly);Game.saveBytes=slots.Where(slot=>!slot.backupOnly).Sum(slot=>Math.Max(0,slot.bytes));
                if(batch.completed.Count==operation.Length&&!batch.stopped&&batch.error==null){screen=PreviewScreen.Saves;checkedBackups.Clear();}
                else if(batch.stoppedItem!=null)backupIndex=Math.Max(0,Array.IndexOf(backups,batch.stoppedItem));
            }
            Draw();ShowNotification(message);
#else
            await Task.CompletedTask;
            if(status!=null)status.text=SaveToolLanguage.Text("Restauração disponível somente no console.");
#endif
        }
        static string RestoreFailure(Exception e)=>SaveToolLanguage.Text(e.Message.StartsWith("backup_metadata_read_")?"Não foi possível ler os metadados internos deste backup. Nenhum slot foi criado. Consulte backup.log.":e.Message=="restore_ps4_pending"?"A restauração foi interrompida. Reinicie o aplicativo para recuperar o par original. A cópia de segurança foi preservada.":e.Message=="recovery_metadata_missing"?"Metadados insuficientes. Crie um save no jogo, feche-o e tente restaurar novamente.":e.Message=="recovery_account_mismatch"?"O backup pertence a outra conta. Recuperação não realizada.":e.Message.StartsWith("recovery_registration_")||e.Message=="recovery_target_exists"?"Não foi possível registrar o slot. Feche o jogo e confira o log.":e.Message=="restore_incompatible"?"Backup incompatível com este usuário, jogo ou slot.":e.Message=="backup_source_changed"?"O save mudou durante a cópia. Feche o jogo e tente novamente.":"Restauração não concluída. O slot não foi substituído; consulte o log.");
    }
}
