using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using SaveToolManager.Platform;
using UnityEngine;

namespace SaveToolManager
{
    public sealed partial class SaveToolCanvas
    {
        int trophyReturnFilter;
        bool CanBackupTrophies => Game.HasTrophies && Game.progressKnown && Game.total>0 && Game.earned>0;
        void OpenTrophyBackup()
        {
            if(backupBusy||exitPending||screen!=PreviewScreen.Trophies||!CanBackupTrophies)return;
            trophyReturnFilter=filter;filter=0;deviceIndex=0;
            if(consoleData)ProbeBackupDevices();screen=PreviewScreen.TrophyBackup;Draw();
        }
        void DrawTrophyBackupShell()
        {
            Label(root,"Breadcrumb","TROFÉUS / FAZER BACKUP",84,28,1752,27,13,Muted);
            Picture(root,"Full cover",84,106,160,160,covers[selected]);
            Label(root,"Platform",Game.platform+" · "+SaveToolLanguage.Text("Troféus"),302,89,1534,30,14,Muted,localize:false);
            Label(root,"Game title",Game.title,299,128,1537,130,58,White,TextAnchor.UpperLeft,false);
            Label(root,"Panel context","Coleção completa de troféus deste jogo",302,283,1450,43,17,Muted);
            Label(root,"Operation heading","Escolher destino",84,348,1000,48,18);
            Label(root,"Operation context","Console ou USB",1200,348,636,48,14,Muted,TextAnchor.MiddleRight);
            Rule(root,84,396,1752);Footer();
            Label(root,"Trophy backup explanation","Preserva conquistas, datas e catálogo. Feche o jogo antes do backup.",84,920,960,44,15,Muted);
        }
        void DrawTrophyDeviceInfo()
        {
            if(side==null)return;Clear(side);if(consoleData&&SelectedBackupDevice==null)return;
            Label(side,"Eyebrow","BACKUP DE TROFÉUS",0,0,672,25,13,Accent);
            Label(side,"Device",DeviceName(deviceIndex),0,36,672,81,31,White,TextAnchor.UpperLeft);
            Fact(side,"Conquistados",Game.progressKnown?Game.earned.ToString():"—",0,132,320);
            Fact(side,"Total de troféus",Game.total.ToString(),353,132,319);
            Fact(side,"Espaço disponível",DeviceFree(deviceIndex),0,226,320);
            Fact(side,"Perfil",consoleData?ProfileName:"Jogador",353,226,319);
            Fact(side,"Formato","ZIP · Troféus PS5",0,320,320);Fact(side,"ID do título",Game.id,353,320,319);
            Rule(side,0,418,672);
            Button(side,"trophy-save-destination","Salvar no "+DeviceName(deviceIndex),0,449,245,43,BeginTrophyBackup,true,"side").hintOnly=true;
            Label(side,"Trophy destination",deviceIndex==0?"/data/SaveToolManager/trophies/backups/":"USB:/SaveToolManager/trophies/backups/",0,499,672,25,13,Muted,localize:false);

        }
        async void BeginTrophyBackup()
        {
            if(exitPending||backupBusy||screen!=PreviewScreen.TrophyBackup||!CanBackupTrophies)return;
#if UNITY_PS5 && !UNITY_EDITOR
            int user=ConsolePlatform.ActiveUser(),generation=loadGeneration;var device=SelectedBackupDevice;
            if(user!=consoleUser)return;
            if(device==null){ShowNotification(SaveToolLanguage.Text("Destino de backup indisponível."));return;}
            string title=Game.id,location=Game.installationPath,version=Application.version;
            var profile=ConsoleAccountActivation.Read(user,out var profileError);
            var cancel=new CancellationTokenSource();backupCancellation=cancel;backupBusy=true;observedBackupUser=user;
            backupDone=0;backupTotal=1000000;batchProgressPrefix="";restoreInProgress=false;
            backupPhase="Criando e verificando backup de troféus… {0}%";
            foreach(var control in controls)if(control.key!="back")control.interactable=false;
            string message;
            try{
                string path=await consoleWork.Run(()=>{
                    Action guard=()=>{if(Interlocked.CompareExchange(ref observedBackupUser,0,0)!=user)throw new OperationCanceledException();
                        if(!LegacyJailbreakClient.HasSystemAccess())throw new IOException("system_access_unavailable");};
                    guard();if(string.IsNullOrEmpty(location))throw new IOException("trophy_backup_incomplete");
                    return ConsoleTrophyBackup.Create("/",title,user,profile?.accountId,version,ConsoleCatalog.MetadataDirectories("/",location,title),
                        device,ConsoleBackup.Probe,cancel.Token,guard,(done,total)=>{Interlocked.Exchange(ref backupTotal,total);Interlocked.Exchange(ref backupDone,done);});
                });
                message=SaveToolLanguage.Text("Backup de troféus concluído em {0}: {1}",device.Name,Path.GetFileName(path));
            }catch(OperationCanceledException){message=SaveToolLanguage.Text("Backup de troféus cancelado.");}
            catch(Exception e){
                message=SaveToolLanguage.Text(e is InvalidDataException||e is FileNotFoundException||e is DirectoryNotFoundException||e.Message.StartsWith("trophy_")?
                    "Não foi possível validar todos os arquivos de troféus deste jogo. Nenhum backup foi publicado.":"Não foi possível criar o backup de troféus.");
                if(e.Message=="backup_source_changed")message=SaveToolLanguage.Text("Os troféus mudaram durante a cópia. Feche o jogo e tente novamente.");
                else if(!e.Message.StartsWith("trophy_")&&!(e is InvalidDataException))message+=" "+BackupError(e);
                Debug.LogWarning("[STM] Trophy backup: "+e);
            }finally{backupBusy=false;backupCancellation=null;cancel.Dispose();}
            if(this==null||generation!=loadGeneration||ConsolePlatform.ActiveUser()!=user)return;
            ProbeBackupDevices();Draw();ShowNotification(message);
#else
            await Task.CompletedTask;
            ShowNotification(SaveToolLanguage.Text("Prévia: o backup de troféus seria salvo em {0}.",DeviceName(deviceIndex)));
#endif
        }
    }
}
