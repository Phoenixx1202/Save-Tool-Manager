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
        async void BeginShareExport()
        {
            if(exitPending||backupBusy)return;
#if UNITY_PS5 && !UNITY_EDITOR
            int user=ConsolePlatform.ActiveUser(),generation=loadGeneration;string title=Game.id;
            var selection=OperationSlots().ToArray();var device=SelectedBackupDevice;
            if(user!=consoleUser||selection.Any(s=>s.owner!=user||s.backupOnly)||device==null)return;
            var cancellation=new CancellationTokenSource();backupCancellation=cancellation;
            backupBusy=true;observedBackupUser=user;backupDone=0;backupTotal=1000000;backupPhase="Criando e verificando ZIP… {0}%";
            foreach(var control in controls)if(control.key!="back")control.interactable=false;
            string message;
            try{
                string path=await consoleWork.Run(()=>{
                    Action guard=()=>{if(Interlocked.CompareExchange(ref observedBackupUser,0,0)!=user)throw new OperationCanceledException();if(!LegacyJailbreakClient.HasSystemAccess())throw new System.IO.IOException("system_access_unavailable");};
                    guard();var fresh=ConsoleSaves.Read("/",user,new[]{title},cancellation.Token);
                    var sources=selection.Select(slot=>fresh.titles.TryGetValue(title,out var rows)?rows.FirstOrDefault(s=>SlotKey(s)==SlotKey(slot)):null).ToArray();
                    if(sources.Any(s=>s==null))throw new System.IO.IOException("backup_source_changed");
                    return ConsoleBackup.ExportShare("/",title,sources,device,ConsoleBackup.Probe,cancellation.Token,guard,(done,total)=>{Interlocked.Exchange(ref backupTotal,total);Interlocked.Exchange(ref backupDone,done);},ConsoleBackup.ProbeSpace);
                });
                Debug.Log("[STM] Share ZIP verified: "+path+" slots="+selection.Length);
                message=SaveToolLanguage.Text("ZIP criado em {0}: {1}",device.Name,System.IO.Path.GetFileName(path));
            }catch(OperationCanceledException){message=SaveToolLanguage.Text("Exportação cancelada. Nenhum ZIP incompleto foi publicado.");}
            catch(Exception e){message=SaveToolLanguage.Text("Não foi possível exportar o ZIP.")+" "+BackupError(e);Debug.LogWarning("[STM] Share export: "+e);}
            finally{backupBusy=false;backupCancellation=null;cancellation.Dispose();}
            if(this==null||generation!=loadGeneration||ConsolePlatform.ActiveUser()!=user)return;
            ProbeBackupDevices();Draw();ShowNotification(message);
#else
            await Task.CompletedTask;
            ShowNotification(SaveToolLanguage.Text("Prévia: um ZIP com {0} slots seria criado em {1}.",OperationSlots().Length,deviceIndex==0?"/data/SaveToolManager/exports/":"USB:/SaveToolManager/exports/"));
#endif
        }
    }
}
