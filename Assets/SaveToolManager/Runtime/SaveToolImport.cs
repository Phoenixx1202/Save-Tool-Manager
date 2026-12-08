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
        async void BeginConsoleImport(){
            if(exitPending||backupBusy||!confirming||backupIndex<0||backupIndex>=backups.Length)return;
#if UNITY_PS5 && !UNITY_EDITOR
            int user=ConsolePlatform.ActiveUser(),generation=loadGeneration;string title=Game.id;
            if(user!=consoleUser||!LegacyJailbreakClient.HasSystemAccess()){ShowNotification(SaveToolLanguage.Text("O usuário mudou. Abra novamente os saves."));return;}
            string error;var account=ConsoleAccountActivation.Read(user,out error);
            ulong id=account==null?0:Convert.ToUInt64(account.accountId,16);
            if(account==null||account.State!=ProfileActivation.Active||id==0){ShowNotification(SaveToolLanguage.Text("Ative sua conta antes de importar um save."));return;}
            var operation=(confirmedBackups??OperationBackups()).ToArray();var cancellation=new CancellationTokenSource();backupCancellation=cancellation;
            backupBusy=true;restoreInProgress=true;observedBackupUser=user;backupDone=0;backupTotal=1;backupPhase="Preparando importação… {0}%";
            foreach(var c in controls)if(c.key!="cancel-restore")c.interactable=false;
            SaveBatchResult<PreviewBackup,PreviewBackup> batch=null;string message;
            try{
                var helper=Resources.Load<TextAsset>("SaveToolImportWorker");
                ConsoleImportWorker.Configure(helper==null?null:helper.bytes);
                batch=await consoleWork.Run(()=>ConsoleSaveBatch.Run<PreviewBackup,PreviewBackup>(operation,cancellation.Token,(i,total,item)=>{batchProgressPrefix=i+" / "+total+" · "+item.contents.Label+" · ";},source=>ConsoleBackup.PrepareExternal("/",user,id,title,source,ConsoleBackup.Probe,cancellation.Token,()=>{
                    if(Interlocked.CompareExchange(ref observedBackupUser,0,0)!=user)throw new OperationCanceledException();
                    if(!LegacyJailbreakClient.HasSystemAccess())throw new System.IO.IOException("system_access_unavailable");
                },(phase,done,total)=>{backupPhase=phase;Interlocked.Exchange(ref backupDone,done);Interlocked.Exchange(ref backupTotal,total);})));
                message=BatchOutcome(batch,operation.Length,"{0} saves prontos para restaurar. As novas cópias estão selecionadas.","{0} de {1} saves importados. Operação interrompida em {2}.",b=>b.contents.Label);
                if(batch.error!=null)message+=" "+ImportFailure(batch.error);
            }catch(OperationCanceledException){message=SaveToolLanguage.Text("Importação cancelada. Seus saves não foram alterados.");}
            catch(Exception e){message=ImportFailure(e);}
            finally{backupBusy=false;restoreInProgress=false;batchProgressPrefix="";backupCancellation=null;cancellation.Dispose();}
            if(this==null||generation!=loadGeneration||ConsolePlatform.ActiveUser()!=user)return;
            CloseConfirmation();
            if(batch!=null)AcceptImportedBackups(batch.completed.Select(item=>item.Item2).ToArray());
            Draw();ShowNotification(message);
#else
            await Task.CompletedTask;ShowNotification(SaveToolLanguage.Text("Importação disponível somente no console."));
#endif
        }
        static string ImportFailure(Exception e){Debug.LogWarning("[STM] Import: "+e);try{System.IO.File.WriteAllText("/data/SaveToolManager/import-error.txt",DateTime.UtcNow.ToString("O")+"\n"+e);}catch(Exception){}string message=SaveToolLanguage.Text(e.Message=="share_invalid"?"O ZIP está incompleto, danificado ou não é compatível.":e.Message=="import_apollo_partial_slot"?"Este slot está incompleto no console. O arquivo existente foi preservado.":(e.Message=="import_console_identity_unavailable"||e.Message=="import_worker_error_-12019")?"Não foi possível identificar este console para criar o slot. Nenhum save foi alterado.":e.Message=="import_worker_error_-12016"?"Os dados para criar este slot são inválidos ou já existe uma cópia em preparação. Consulte o log.":e.Message=="import_worker_error_-12017"?"Não foi possível criar o contêiner deste save PS4. Consulte o log.":e.Message=="import_worker_error_-12018"?"Não foi possível preparar os metadados do novo slot. Consulte o log.":e.Message=="import_apollo_too_large"?"O save do Apollo é maior que o espaço permitido para este slot.":e.Message=="import_apollo_invalid"||e.Message=="import_worker_error_-12014"?"O ZIP do Apollo não contém um save completo e compatível.":e.Message=="import_worker_error_-12015"?"Não foi possível copiar os arquivos do Apollo para a cópia do slot. Confira o espaço e o log.":e.Message=="import_worker_error_-12013"?"Não foi possível abrir a chave deste save PS4 neste console. O original foi preservado.":e.Message=="import_worker_loader_unavailable"?"O carregador de payloads local não está disponível. Ative-o e tente novamente.":e.Message=="import_worker_busy"?"O serviço de importação ainda está ocupado. Aguarde e tente novamente.":e.Message=="import_worker_start_failed"?"O serviço de importação não iniciou. Consulte o log.":e.Message=="import_worker_payload_invalid"?"O serviço de importação está ausente ou inválido. Reinstale o aplicativo.":e.Message=="import_mount_-11010"?"A importação entre contas precisa de um serviço de montagem compatível. Nenhum save foi alterado.":e.Message=="import_title_mismatch"?"O jogo ou slot interno não corresponde à pasta selecionada.":e.Message=="import_unmount_"||e.Message.StartsWith("import_unmount_")?"Não foi possível desmontar a cópia. Reinicie o aplicativo antes de tentar novamente.":e.Message.StartsWith("import_mount_")||e.Message.StartsWith("import_native_metadata_")?"Não foi possível abrir os metadados deste save no console. Consulte o log.":e.Message=="backup_device_changed"?"O dispositivo foi removido ou alterado. Backup não concluído.":"Importação não concluída. O original e os saves locais foram preservados.");if(e.Message.StartsWith("import_native_metadata_")||e.Message.StartsWith("import_mount_")||e.Message.StartsWith("import_worker_error_")||e.Message.StartsWith("import_unmount_worker_"))message+=" ("+e.Message+")";return message;}
    }
}
