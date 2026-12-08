using System;
using System.IO;
using System.Linq;
using System.Threading;
using SaveToolManager.Platform;
using UnityEngine;
using UnityEngine.UI;

namespace SaveToolManager
{
    public sealed partial class SaveToolCanvas
    {
        TrophyPackage[] trophyPackages=new TrophyPackage[0];
        int trophyPackageIndex;
        TrophyRestorePlan trophyPlan;
        string observedTrophyAccount;
        bool trackTrophyAccount;
        float nextTrophyScan;
        bool CanRestoreTrophies=>Game.HasTrophies&&Game.platform=="PS5"&&Game.total>0;
        TrophyPackage SelectedTrophyPackage=>trophyPackageIndex>=0&&trophyPackageIndex<trophyPackages.Length?trophyPackages[trophyPackageIndex]:null;
        void TrophyActionOutline(PreviewControl button,float width){
            var outline=Surface((RectTransform)button.transform,"Focus outline",-6,-6,width+12,55,Color.clear,27.5f,2);
            outline.borderColor=Accent;outline.raycastTarget=false;outline.gameObject.SetActive(false);button.focusOutline=outline;
        }
        void OpenTrophyRestore(){
            if(backupBusy||exitPending||screen!=PreviewScreen.Trophies||!CanRestoreTrophies)return;
            trophyReturnFilter=filter;filter=0;trophyPackageIndex=0;trophyPlan=null;trophyPackages=new TrophyPackage[0];screen=PreviewScreen.TrophyRestore;
            if(!consoleData){trophyPackages=new[]{new TrophyPackage{path="20261208-120000-backup.zip",title=Game.id,sourceUser=0x1234,deviceIndex=1,created="2026-12-08T12:00:00Z",earned=Math.Min(Game.total,Math.Max(2,Game.earned)),total=Game.total,sets=new[]{"NPWR12345_00"},bytes=5*1024*1024}};Draw();}
            else{Draw();LoadTrophyPackages();}
        }
        async void LoadTrophyPackages(){
            if(backupBusy||exitPending||confirming||screen!=PreviewScreen.TrophyRestore)return;nextTrophyScan=Time.unscaledTime+5;
            int generation=loadGeneration,user=consoleUser;string title=Game.id,old=SelectedTrophyPackage?.path;
            backupBusy=true;observedBackupUser=user;backupDone=0;backupTotal=1;batchProgressPrefix="";restoreInProgress=false;backupPhase="Lendo backups de troféus…";
            var cancellation=new CancellationTokenSource();backupCancellation=cancellation;
            try{
                var devices=ConsoleBackup.Devices();var found=await consoleWork.Run(()=>ConsoleTrophyPackage.List("/",title,devices,cancellation.Token));
                if(this==null||generation!=loadGeneration||screen!=PreviewScreen.TrophyRestore)return;
                bool changed=string.Join("|",found.Select(p=>p.path+p.manifestHash+p.stamp))!=string.Join("|",trophyPackages.Select(p=>p.path+p.manifestHash+p.stamp));
                trophyPackages=found;trophyPackageIndex=Math.Max(0,Array.FindIndex(found,p=>p.path==old));SelectVisibleTrophyPackage();if(changed)Draw();
            }catch(OperationCanceledException){}catch(Exception e){ShowNotification(TrophyRestoreError(e));}
            finally{backupBusy=false;backupCancellation=null;cancellation.Dispose();if(status!=null)status.text="";}
        }
        void SelectVisibleTrophyPackage(){if(!VisibleTrophyPackages().Contains(trophyPackageIndex))trophyPackageIndex=VisibleTrophyPackages().DefaultIfEmpty(-1).First();}
        int[] VisibleTrophyPackages()=>Enumerable.Range(0,trophyPackages.Length).Where(i=>filter==0||(filter==1?trophyPackages[i].deviceIndex==0:trophyPackages[i].deviceIndex>0)).ToArray();
        void DrawTrophyRestoreShell(){
            Label(root,"Breadcrumb","TROFÉUS / RESTAURAR",84,28,1752,27,13,Muted);Picture(root,"Full cover",84,106,160,160,covers[selected]);
            Label(root,"Platform",Game.platform+" · "+SaveToolLanguage.Text("Troféus"),302,89,1534,30,14,Muted,localize:false);
            Label(root,"Game title",Game.title,299,128,1537,130,58,White,TextAnchor.UpperLeft,false);
            Label(root,"Panel context",SaveToolLanguage.Text("Conta de destino")+" · "+(consoleData?ProfileName:"Jogador"),302,283,1450,43,17,Muted,localize:false);
            Label(root,"Operation heading","Escolher backup",84,348,1000,48,18);Label(root,"Operation context","Console e USB",1200,348,636,48,14,Muted,TextAnchor.MiddleRight);Rule(root,84,396,1752);Footer();
        }
        void DrawTrophyRestore(){
            Filters(new[]{"Todos","Console","USB"});CreateList(490,464);var visible=VisibleTrophyPackages();listContent.sizeDelta=new Vector2(950,Mathf.Max(458,visible.Length*125));
            if(visible.Length==0)Label(listContent,"Empty trophy backups","Nenhum backup de troféus encontrado neste destino.",10,40,920,100,22,Muted);
            for(int j=0;j<visible.Length;j++){
                int n=visible[j];var data=trophyPackages[n];var button=Button(listContent,"trophy-package-"+n,"",0,j*125,944,116,()=>Focus("trophy-package-"+n),false,"rows",j);
                button.focused=()=>SelectRow(button,()=>{trophyPackageIndex=n;DrawTrophyRestoreInfo();});button.Mark(n==trophyPackageIndex);var row=(RectTransform)button.transform;
                Glyph(row,data.deviceIndex==0?"disk":"usb",24,38,38);Label(row,"Source",data.Source,87,14,640,25,13,Accent);
                Label(row,"Name",SaveToolLanguage.Text("{0} troféus conquistados",data.earned),87,43,640,34,21,localize:false);
                Label(row,"Created",SaveToolLanguage.Date(data.created),87,80,640,24,13,Muted,localize:false);Label(row,"Size",FormatSize(data.bytes),727,40,191,35,16,Muted,TextAnchor.MiddleRight);
            }
            side=Box(root,"Selected trophy backup",1164,424,672,530);DrawTrophyRestoreInfo();
        }
        void DrawTrophyRestoreInfo(){
            if(side==null)return;Clear(side);var data=SelectedTrophyPackage;if(data==null)return;
            Label(side,"Eyebrow","BACKUP DE TROFÉUS",0,0,672,25,13,Accent);Label(side,"Name",SaveToolLanguage.Text("{0} troféus conquistados",data.earned),0,36,672,81,31,White,TextAnchor.UpperLeft,false);
            Fact(side,"Origem",data.Source,0,132,320);Fact(side,"Criado em",SaveToolLanguage.Date(data.created),353,132,319);
            Fact(side,"Conta de origem",data.sourceUser.ToString("X8"),0,226,320);Fact(side,"Conta de destino",consoleData?ProfileName:"Jogador",353,226,319);
            Fact(side,"Total de troféus",data.total.ToString(),0,320,320);Fact(side,"Formato","ZIP · Troféus PS5",353,320,319);Rule(side,0,418,672);
            Button(side,"restore-trophies-selected","Restaurar troféus",0,449,340,43,ReviewTrophyRestore,true,"side").hintOnly=true;
            Label(side,"Trophy restore hint","Os troféus serão adaptados à conta atual. A confirmação será exibida antes de substituir o progresso.",0,497,672,62,15,Muted);
        }
        static string TrophyRestoreError(Exception e){
            string key=e.Message;
            return SaveToolLanguage.Text(key=="trophy_restore_registration"?"Abra o jogo uma vez nesta conta para registrar os troféus. Feche o jogo e tente novamente.":
                key=="trophy_restore_catalog"||key=="trophy_restore_layout"?"Este backup não é compatível com o catálogo de troféus registrado nesta conta.":
                key=="trophy_restore_target_changed"?"O progresso de destino mudou. Revise a restauração novamente.":
                key=="trophy_restore_account"?"Não foi possível confirmar a conta de destino. Abra novamente os troféus.":
                key=="trophy_restore_recovery_required"?"A recuperação dos troféus precisa ser concluída. Não abra o jogo. Consulte trophies.log.":
                key=="backup_device_changed"?"O dispositivo foi removido ou alterado. Operação interrompida.":
                key=="backup_no_space"?"Espaço insuficiente para o backup.":
                "Não foi possível restaurar os troféus. Consulte trophies.log.");
        }
        static Func<int,BackupDevice> TrophyRestoreProbe(){
            var space=ConsoleBackup.ProbeSpace(0);
            return index=>{var live=ConsoleBackup.Probe(index);if(index==0&&live!=null&&space!=null&&live.identity==space.identity)live.freeBytes=space.freeBytes;return live;};
        }
        Action TrophyGuard(int user,string account)=>()=>{
            if(Interlocked.CompareExchange(ref observedBackupUser,0,0)!=user||Volatile.Read(ref observedTrophyAccount)!=account)throw new OperationCanceledException();
            if(!LegacyJailbreakClient.HasSystemAccess())throw new IOException("system_access_unavailable");
        };
        async void ReviewTrophyRestore(){
            if(backupBusy||exitPending||confirming||screen!=PreviewScreen.TrophyRestore||SelectedTrophyPackage==null)return;
#if UNITY_PS5 && !UNITY_EDITOR
            int user=ConsolePlatform.ActiveUser(),generation=loadGeneration;if(user!=consoleUser)return;
            var account=ConsoleAccountActivation.Read(user,out var error);if(account==null){ShowNotification(TrophyRestoreError(new IOException("trophy_restore_account")));return;}
            var selection=SelectedTrophyPackage;string location=Game.installationPath,title=Game.id;var cancel=new CancellationTokenSource();backupCancellation=cancel;backupBusy=true;observedBackupUser=user;observedTrophyAccount=account.accountId;trackTrophyAccount=true;
            backupPhase="Verificando backup e conta de destino… {0}%";backupDone=0;backupTotal=1;batchProgressPrefix="";restoreInProgress=false;
            try{
                trophyPlan=await consoleWork.Run(()=>{var guard=TrophyGuard(user,account.accountId);ConsoleTrophyRestore.Recover("/",user,ConsoleBackup.ReplaceSave,guard);
                    return ConsoleTrophyRestore.Prepare("/",title,user,Convert.ToUInt64(account.accountId,16),selection,ConsoleCatalog.MetadataDirectories("/",location,title),TrophyRestoreProbe(),cancel.Token,guard);});
                if(this!=null&&generation==loadGeneration&&ConsolePlatform.ActiveUser()==user)ShowTrophyConfirmation();
            }catch(OperationCanceledException){}catch(Exception e){ShowNotification(TrophyRestoreError(e));ConsoleTrophyBackup.Log("/",title,"restore-review-failed "+e.Message);}
            finally{backupBusy=false;backupCancellation=null;trackTrophyAccount=false;cancel.Dispose();if(status!=null)status.text="";}
#else
            var p=SelectedTrophyPackage;trophyPlan=new TrophyRestorePlan{package=p,currentEarned=Game.earned,earned=p.earned,total=p.total};ShowTrophyConfirmation();await System.Threading.Tasks.Task.CompletedTask;
#endif
        }
        void ShowTrophyConfirmation(){
            if(trophyPlan==null)return;confirming=true;reviewScroll=null;pageGroup.interactable=false;pageGroup.blocksRaycasts=false;
            modal=Box((RectTransform)transform,"Trophy confirmation",0,0,1920,1080);modal.anchorMin=modal.anchorMax=modal.pivot=new Vector2(.5f,.5f);modal.anchoredPosition=Vector2.zero;var p=modal;
            Surface(p,"Backdrop",0,0,1920,1080,Ink,0).raycastTarget=true;Picture(p,"Scenery",0,0,1920,1080,backgrounds[selected],false);Picture(p,"Shade",0,0,1920,1080,detailShade,false);
            Label(p,"Breadcrumb","TROFÉUS / CONFIRMAR RESTAURAÇÃO",84,28,1752,27,13,Muted);Picture(p,"Full cover",84,106,160,160,covers[selected]);
            Label(p,"Platform",Game.platform+" · "+SaveToolLanguage.Text("Troféus"),302,89,1534,30,14,Muted,localize:false);Label(p,"Game title",Game.title,299,128,1537,130,58,White,TextAnchor.UpperLeft,false);
            Button(p,"confirm-restore","Confirmar restauração",302,283,282,43,BeginTrophyRestore,true,"modal",1);
            Label(p,"Operation heading","Revisar restauração",84,348,1000,48,18);Rule(p,84,396,1752);
            var data=trophyPlan.package;Label(p,"Backup heading","BACKUP SELECIONADO",84,428,760,38,13,Accent);
            Label(p,"Backup count",SaveToolLanguage.Text("{0} troféus conquistados",trophyPlan.earned),84,483,760,82,31,White,TextAnchor.UpperLeft,false);
            Fact(p,"Origem",data.Source,84,589,355);Fact(p,"Criado em",SaveToolLanguage.Date(data.created),489,589,355);Fact(p,"Conta de origem",data.sourceUser.ToString("X8"),84,696,760);
            Label(p,"Direction","→",900,577,120,80,40,Accent,TextAnchor.MiddleCenter);Label(p,"Destination heading","PROGRESSO QUE SERÁ SUBSTITUÍDO",1076,428,760,38,13,Muted);
            Label(p,"Destination profile",consoleData?ProfileName:"Jogador",1076,483,760,82,31,White,TextAnchor.UpperLeft,false);
            Fact(p,"Conquistados",trophyPlan.currentEarned.ToString(),1076,589,355);Fact(p,"Após restaurar",trophyPlan.earned.ToString(),1481,589,355);Fact(p,"Total de troféus",trophyPlan.total.ToString(),1076,696,760);
            Rule(p,84,850,1752);Label(p,"Explanation","Feche o jogo. O progresso atual será substituído, sem mesclar conquistas. Uma cópia de segurança será preservada.",84,875,1752,65,20);
            Rule(p,84,980,1752);TrophyModalCommand(p,"cancel-restore","Voltar",circle,84,CloseConfirmation);TrophyModalCommand(p,"confirm-restore-command","Confirmar",cross,238,BeginTrophyRestore);
            status=Label(p,"Status","",800,1010,1036,42,14,Muted,TextAnchor.MiddleRight);Focus("confirm-restore");
        }
        void TrophyModalCommand(RectTransform p,string key,string text,Texture icon,float x,Action action){
            var b=Button(p,key,"",x,1010,178,42,action,false,"modal");b.hintOnly=true;b.baseColor=b.surface.color=Color.clear;b.surface.borderWidth=0;
            Surface((RectTransform)b.transform,"Ring",0,6,30,30,Color.clear,15,1);Picture((RectTransform)b.transform,"Icon",5,11,20,20,icon);Label((RectTransform)b.transform,"Label",text,39,0,139,42,17,Muted);
        }
        async void BeginTrophyRestore(){
            if(backupBusy||exitPending||!confirming||screen!=PreviewScreen.TrophyRestore||trophyPlan==null)return;
#if UNITY_PS5 && !UNITY_EDITOR
            int user=ConsolePlatform.ActiveUser(),generation=loadGeneration;var account=ConsoleAccountActivation.Read(user,out var error);
            if(account==null||user!=trophyPlan.user||Convert.ToUInt64(account.accountId,16)!=trophyPlan.account){ShowNotification(TrophyRestoreError(new IOException("trophy_restore_account")));return;}
            var reviewed=trophyPlan;string location=Game.installationPath,title=Game.id;var cancel=new CancellationTokenSource();backupCancellation=cancel;backupBusy=true;observedBackupUser=user;observedTrophyAccount=account.accountId;trackTrophyAccount=true;
            backupPhase="Restaurando e verificando troféus… {0}%";backupDone=0;backupTotal=100;batchProgressPrefix="";restoreInProgress=true;string message;
            try{
                await consoleWork.Run(()=>{var guard=TrophyGuard(user,account.accountId);var fresh=ConsoleTrophyRestore.Prepare("/",title,user,reviewed.account,reviewed.package,ConsoleCatalog.MetadataDirectories("/",location,title),TrophyRestoreProbe(),cancel.Token,guard);
                    if(fresh.Fingerprint!=reviewed.Fingerprint)throw new IOException("trophy_restore_target_changed");
                    return ConsoleTrophyRestore.Apply("/",fresh,guard,cancel.Token,ConsoleBackup.ReplaceSave,(done,total)=>{Interlocked.Exchange(ref backupDone,done);Interlocked.Exchange(ref backupTotal,total);});});
                if(Game.trophies!=null)foreach(var item in reviewed.items){System.Collections.Generic.HashSet<int> ids;var progress=SaveToolTrophyArchive.Progress(item.after,item.set,user,out ids);foreach(var trophy in Game.trophies.Where(t=>t.set==item.set))trophy.earned=progress.ContainsKey(trophy.id);}
                Game.earned=reviewed.earned;Game.progressKnown=true;message=SaveToolLanguage.Text("Troféus restaurados e verificados. Reinicie o PS5 antes de validar no jogo.");
            }catch(OperationCanceledException){message=SaveToolLanguage.Text("Restauração de troféus cancelada.");}catch(Exception e){message=TrophyRestoreError(e);ConsoleTrophyBackup.Log("/",title,"restore-ui-failed "+e.Message);}
            finally{backupBusy=false;restoreInProgress=false;backupCancellation=null;trackTrophyAccount=false;cancel.Dispose();}
            if(this==null||generation!=loadGeneration||ConsolePlatform.ActiveUser()!=user)return;CloseConfirmation();Draw();ShowNotification(message);
#else
            await System.Threading.Tasks.Task.CompletedTask;ShowNotification(SaveToolLanguage.Text("Prévia visual · nenhuma alteração de dados será executada."));
#endif
        }
    }
}
