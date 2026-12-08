using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;

namespace SaveToolManager.Editor
{
    public static class SaveToolPreviewVerification
    {
        static void Require(bool condition,string message){if(!condition)throw new InvalidOperationException(message);}
        [MenuItem("Save Tool Manager/Verify Visual Navigation")]
        public static void Run()
        {
            RunChecks(false);
        }
        [MenuItem("Save Tool Manager/Verify in Play Mode")]
        public static void RunPlayMode()
        {
            if(EditorApplication.isPlaying)throw new InvalidOperationException("Leave Play Mode before running this check.");
            SaveToolSceneBuilder.Create();
            SessionState.SetBool("SaveToolManager.VerifyPlay",true);
            EditorApplication.playModeStateChanged+=OnPlayState;
            EditorApplication.isPlaying=true;
        }
        [InitializeOnLoadMethod]
        static void ResumeVerification()
        {
            if(SessionState.GetBool("SaveToolManager.VerifyPlay",false)){EditorApplication.playModeStateChanged-=OnPlayState;EditorApplication.playModeStateChanged+=OnPlayState;}
        }
        static void OnPlayState(PlayModeStateChange state)
        {
            if(state!=PlayModeStateChange.EnteredPlayMode)return;
            EditorApplication.playModeStateChanged-=OnPlayState;SessionState.SetBool("SaveToolManager.VerifyPlay",false);
            EditorApplication.delayCall+=()=>RunChecks(true);
        }
        static void RunChecks(bool runtime)
        {
            try {
                SaveToolIntegrationVerification.Run();
                SaveToolLanguage.Override="pt-BR";SaveToolLanguage.Initialize();
                if(runtime)UnityEngine.Object.FindObjectOfType<SaveToolCanvas>().Build();
                if(!runtime)SaveToolSceneBuilder.Create();
                var ui=UnityEngine.Object.FindObjectOfType<SaveToolCanvas>();
                Require(ui!=null,"Preview canvas missing");
                Require(ui.loadingArtwork!=null,"Loading artwork must be serialized before console initialization");
                ui.PreviewLoadingScreen();Capture(ui,"00-loading");ui.Build();
                Require(ui.covers.All(t=>t!=null)&&ui.backgrounds.All(t=>t!=null),"Missing game artwork");
                Require(ui.cross!=null&&ui.circle!=null&&ui.triangle!=null&&ui.square!=null,"Missing controller icons");
                Require(ui.uiIcons!=null&&ui.uiIcons.Length>0&&ui.uiIcons.All(t=>t!=null),"UI icons must be serialized into the startup scene");
                Require(ui.uiIcons.All(t=>PreviewGlyph.Artwork(t.name)==t),"All glyphs and trophy effects must be resident before Legacy");
                Require(ui.roundedMaterial!=null&&ui.roundedMaterial.shader.isSupported,"Rounded UI shader unsupported");
                Require(!ShaderUtil.ShaderHasError(ui.roundedMaterial.shader),"Rounded UI shader compile error");
                CheckLibraryNavigation(ui);
                CheckMenu(ui);
                CheckExit(ui);
                CheckActivation(ui);
                CheckReleaseNotice(ui);
                Capture(ui,"01-library");Capture(ui,"01-library-720p",1280,720);
                ui.ActivatePreviewControl("game-2");Require(ui.CurrentScreen==PreviewScreen.Installed,"Installed route");Capture(ui,"02-installed");Capture(ui,"02-installed-shine",1920,1080,4.65f);Capture(ui,"02-installed-720p",1280,720);
                if(runtime){
                    var effects=ui.GetComponentsInChildren<PreviewTrophyMotion>();Require(effects.Length==4,"Four trophy effect groups expected");
                    Require(effects.All(e=>e.shine.GetComponent<RawImage>().texture!=null),"Trophy shine texture must be loaded");
                    var earnedEffect=effects.First(e=>e.earned);earnedEffect.RenderAt(earnedEffect.delay+4.65f);
                    Require(earnedEffect.shine.gameObject.activeSelf,"Earned trophy must show the periodic shine");
                    earnedEffect.RenderAt(earnedEffect.delay+1);Require(!earnedEffect.shine.gameObject.activeSelf,"Shine must rest between sweeps");
                    var unearned=effects.First(e=>!e.earned);unearned.RenderAt(unearned.delay+4.65f);Require(!unearned.shine.gameObject.activeSelf,"Unearned trophy must not shine");
                }
                string snapshot=ui.SlotSnapshot();ui.ActivatePreviewControl("launch");Require(snapshot==ui.SlotSnapshot(),"Launch changed fixture data");
                ui.Back();ui.ActivatePreviewControl("section-1");ui.ActivatePreviewControl("game-2");Require(ui.CurrentScreen==PreviewScreen.Trophies,"Trophy route");Capture(ui,"03-trophies");
                ui.NavigateShoulder(1);Require(UnityEngine.Object.FindObjectsOfType<PreviewControl>().Count(c=>c.group=="rows")==12,"Earned trophy filter");
                ui.NavigateShoulder(1);Require(UnityEngine.Object.FindObjectsOfType<PreviewControl>().Count(c=>c.group=="rows")==19,"Pending trophy filter");
                var reveal=ui.GetComponentsInChildren<PreviewControl>().Single(c=>c.key=="reveal");Require(reveal.group=="footer","Reveal belongs beside Back in the footer");
                var hidden=ui.GetComponentsInChildren<PreviewControl>().Single(c=>c.key=="trophy-19");EventSystem.current.SetSelectedGameObject(hidden.gameObject);
                Require(hidden.GetComponentsInChildren<Text>().Any(t=>t.text=="Troféu oculto"),"Reveal test requires an initially hidden trophy");
                var trophyOffset=ui.GetComponentInChildren<ScrollRect>().content.anchoredPosition;
                ui.ToggleHiddenTrophies();Require(EventSystem.current.currentSelectedGameObject.name=="trophy-19","Reveal must preserve trophy focus");
                Require(ui.GetComponentInChildren<ScrollRect>().content.anchoredPosition==trophyOffset,"Reveal must preserve scroll position");
                Require(!EventSystem.current.currentSelectedGameObject.GetComponentsInChildren<Text>().Any(t=>t.text=="Troféu oculto"),"Square must reveal the hidden trophy");Capture(ui,"03-trophies-revealed");
                ui.ToggleHiddenTrophies();Require(EventSystem.current.currentSelectedGameObject.GetComponentsInChildren<Text>().Any(t=>t.text=="Troféu oculto"),"Square must hide trophy details again: "+EventSystem.current.currentSelectedGameObject.name+" / "+string.Join(";",EventSystem.current.currentSelectedGameObject.GetComponentsInChildren<Text>().Select(t=>t.text)));
                CheckTrophyBackupAvailability(ui);
                ui.Navigate(4);ui.Navigate(2);
                var backupAction=ui.GetComponentsInChildren<PreviewControl>().Single(c=>c.key=="trophy-backup");
                Require(EventSystem.current.currentSelectedGameObject==backupAction.gameObject&&backupAction.focusOutline.gameObject.activeSelf,"Trophy backup has a visible external focus outline");
                Capture(ui,"03-trophy-backup-focused");ui.Navigate(1);
                Require(!backupAction.focusOutline.gameObject.activeSelf,"Trophy backup outline clears when focus leaves");
                string unchangedSlots=ui.SlotSnapshot();ui.ActivatePreviewControl("trophy-backup");
                Require(ui.CurrentScreen==PreviewScreen.TrophyBackup,"Trophy backup has an independent screen");
                Require(!ui.GetComponentsInChildren<Text>().Any(t=>t.text.Contains("Slot de origem")),"Trophy panel must not show save slots");
                Capture(ui,"03-trophy-backup-console");ui.NavigateShoulder(1);
                Require(EventSystem.current.currentSelectedGameObject.name=="device-1","Trophy USB tab selects its destination");
                ui.Navigate(2);Require(EventSystem.current.currentSelectedGameObject.name=="device-1","Trophy D-pad does not move to footer hints");
                ui.Navigate(4);Require(EventSystem.current.currentSelectedGameObject.name=="device-2","Trophy USB devices use vertical navigation");
                Capture(ui,"03-trophy-backup-usb");ui.ConfirmSelection();
                Require(unchangedSlots==ui.SlotSnapshot(),"Trophy export preview must not modify saves");
                ui.Back();Require(ui.CurrentScreen==PreviewScreen.Trophies,"Back from trophy backup returns to trophies");
                Require(EventSystem.current.currentSelectedGameObject.name=="trophy-backup","Trophy backup return preserves action focus");
                CheckTrophyRestoreNavigation(ui);
                ui.Back();ui.ActivatePreviewControl("section-2");ui.ActivatePreviewControl("game-2");Require(ui.SlotCount==10,"Returnal must have ten slots");
                if(runtime){for(int i=0;i<9;i++)ui.Navigate(4);}else ui.ActivatePreviewControl("slot-9");Require(ui.SelectedSlotNumber==10,"Slot selection");Capture(ui,"04-saves-slot-10");
                snapshot=ui.SlotSnapshot();ui.NavigateShoulder(1);Require(EventSystem.current.currentSelectedGameObject.name=="slot-9"&&ui.SelectedSaveAction==1,"R1 chooses Restore while retaining row focus");
                ui.NavigateShoulder(-1);Require(EventSystem.current.currentSelectedGameObject.name=="slot-9"&&ui.SelectedSaveAction==0&&ui.SelectedSlotNumber==10,"L1 selects Backup without changing slot");
                ui.ConfirmSelection();Require(ui.CurrentScreen==PreviewScreen.Backup,"X opens the selected save operation");ui.NavigateShoulder(1);
                Require(EventSystem.current.currentSelectedGameObject.name=="device-1","USB tab focuses its selected destination");ui.Navigate(4);Capture(ui,"05-backup-usb");
                ui.ConfirmSelection();Require(snapshot==ui.SlotSnapshot(),"Backup must not mutate slots");
                Require(ui.GetComponentsInChildren<Text>().Any(t=>t.text=="Fazer backup · prévia visual, operação não implementada."),"X must activate backup directly from destination row");
                ui.Back();Require(ui.SelectedSlotNumber==10,"Returning from destination lost selected slot");
                Require(UnityEngine.Object.FindObjectsOfType<ScrollRect>().First().content.anchoredPosition.y>700,"Returning from destination lost scroll position");
                ui.NavigateShoulder(1);ui.ConfirmSelection();ui.ActivatePreviewControl("backup-3");Capture(ui,"06-restore-usb");
                ui.ConfirmSelection();Require(ui.ConfirmationVisible,"X must open restore confirmation directly from backup row");
                if(EventSystem.current!=null)Require(EventSystem.current.currentSelectedGameObject!=null&&EventSystem.current.currentSelectedGameObject.name=="confirm-restore","Confirmation should initially focus the white Confirm button");Capture(ui,"07-confirmation");
                ui.NavigateShoulder(1);Require(ui.ConfirmationVisible,"Shoulder escaped confirmation");
                for(int direction=1;direction<=4;direction++){ui.Navigate(direction);Require(EventSystem.current.currentSelectedGameObject.name=="confirm-restore","Confirmation navigation must not focus footer commands");}
                ui.ConfirmSelection();Require(snapshot==ui.SlotSnapshot(),"Visual confirmation mutated data");
                ui.Back();Require(!ui.ConfirmationVisible&&ui.CurrentScreen==PreviewScreen.Restore,"Back should close confirmation only");
                Require(EventSystem.current.currentSelectedGameObject.name=="backup-3","Closing confirmation must return to the selected backup");
                ui.Back();Require(ui.SelectedSlotNumber==10,"Restore navigation lost selected slot");ui.Back();
                // Unsupported homebrews remain accessible from Installed.
                ui.ActivatePreviewControl("section-0");ui.ChangePage(1);ui.ActivatePreviewControl("game-9");ui.ActivatePreviewControl("launch");
                CheckFeatureAvailability(ui);
                foreach(string locale in new[]{"en-US","es-ES"}){
                    SaveToolLanguage.Override=locale;SaveToolLanguage.Initialize();if(ui.CurrentScreen!=PreviewScreen.Library)ui.Back();ui.ActivatePreviewControl("section-0");ui.Build();Capture(ui,"08-library-"+locale);
                    ui.ChangePage(-99);ui.ActivatePreviewControl("game-0");Capture(ui,"09-installed-"+locale);ui.Back();
                    ui.ActivatePreviewControl("section-1");ui.ActivatePreviewControl("game-0");Capture(ui,"10-trophies-"+locale);ui.ActivatePreviewControl("trophy-backup");
                    Require(ui.GetComponentsInChildren<Text>().Any(t=>t.text==(locale=="en-US"?"TROPHIES / BACKUP":"TROFEOS / COPIA DE SEGURIDAD")),"Localized trophy backup heading");Capture(ui,"10-trophy-backup-"+locale);ui.Back();ui.Back();
                }
                SaveToolLanguage.Override="pt-BR";SaveToolLanguage.Initialize();ui.Build();
                CheckConsoleSaves(ui);
                CheckSaveSelection(ui);
                if(!runtime)SaveToolSceneBuilder.Create();else {if(ui.CurrentScreen!=PreviewScreen.Library)ui.Back();File.WriteAllText("Artifacts/UnityPreview/runtime-validation.txt","PASS: Trophy restore cross-account listing, zero-earned destination, confirmation/cancel/focus and inert Editor action; Trophy backup Console/USB routes, device navigation, return focus, inert Editor operation and three languages; Play Mode navigation, filters, ten slots, USB examples, confirmation focus/cancel, independent feature support, Menu account activation states/confirmation/cancel/failure/success/deduplication, Spectrum exit confirmation/cancel/retry/deduplication and inert Editor terminal actions; PS4 save visibility, backup navigation, platform badges and PS4 restore and cross-account import confirmation/cancel/retry; persistent slot focus, independent shoulders, multi-selection, batch review and ready-import focus/badges.\n"+DateTime.UtcNow.ToString("O"));EditorApplication.isPlaying=false;}
                Debug.Log("[SaveToolManager] VERIFIED: native routes, trophy filters, 10 slots, USB destinations, restore confirmation, focus, Back, empty saves and inert terminal actions.");
                if(Application.isBatchMode)EditorApplication.Exit(0);
            } catch(Exception e){if(runtime)EditorApplication.isPlaying=false;Debug.LogException(e);if(Application.isBatchMode)EditorApplication.Exit(1);else throw;}
        }
        static void CheckTrophyRestoreNavigation(SaveToolCanvas ui)
        {
            var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;var type=typeof(SaveToolCanvas);
            var game=(PreviewGame)type.GetProperty("Game",flags).GetValue(ui);int earned=game.earned;bool known=game.progressKnown;
            string snapshot=ui.SlotSnapshot();
            try{
                game.earned=0;game.progressKnown=true;type.GetMethod("Draw",flags).Invoke(ui,new object[]{null});
                var action=ui.GetComponentsInChildren<PreviewControl>().Single(c=>c.key=="trophy-restore");Require(action.IsInteractable(),"Trophy restoration works with zero earned trophies");
                ui.ActivatePreviewControl("trophy-restore");Require(ui.CurrentScreen==PreviewScreen.TrophyRestore,"Trophy restoration has a separate route");
                ui.NavigateShoulder(1);Require(!ui.GetComponentsInChildren<PreviewControl>().Any(c=>c.group=="rows"),"Console filter hides USB trophy backup");
                ui.NavigateShoulder(1);Require(EventSystem.current.currentSelectedGameObject.name=="trophy-package-0","USB filter focuses trophy backup");
                ui.Navigate(2);Require(EventSystem.current.currentSelectedGameObject.name=="trophy-package-0","Trophy restore ignores footer navigation");Capture(ui,"43-trophy-restore-usb");
                ui.ConfirmSelection();Require(ui.ConfirmationVisible&&ui.CurrentScreen==PreviewScreen.TrophyRestore,"Trophy restore requires confirmation");
                Require(EventSystem.current.currentSelectedGameObject.name=="confirm-restore","Trophy confirmation focuses primary action");
                Require(ui.GetComponentsInChildren<Text>().Any(t=>t.text=="PROGRESSO QUE SERÁ SUBSTITUÍDO"),"Trophy confirmation identifies overwritten progress");Capture(ui,"44-trophy-restore-confirmation");
                ui.NavigateShoulder(-1);ui.Navigate(4);Require(ui.ConfirmationVisible&&EventSystem.current.currentSelectedGameObject.name=="confirm-restore","Trophy confirmation blocks background navigation");
                ui.ConfirmSelection();Require(ui.SlotSnapshot()==snapshot&&game.earned==0,"Editor trophy confirmation is inert and never changes saves");
                ui.Back();Require(!ui.ConfirmationVisible&&EventSystem.current.currentSelectedGameObject.name=="trophy-package-0","Cancelling trophy confirmation restores selected backup");
                ui.Back();Require(ui.CurrentScreen==PreviewScreen.Trophies&&EventSystem.current.currentSelectedGameObject.name=="trophy-restore","Returning from trophy restore preserves action focus");
            }finally{game.earned=earned;game.progressKnown=known;if(ui.ConfirmationVisible)ui.Back();if(ui.CurrentScreen==PreviewScreen.TrophyRestore)ui.Back();type.GetMethod("Draw",flags).Invoke(ui,new object[]{null});}
        }
        static void CheckTrophyBackupAvailability(SaveToolCanvas ui)
        {
            var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
            var type=typeof(SaveToolCanvas);var game=(PreviewGame)type.GetProperty("Game",flags).GetValue(ui);
            int earned=game.earned,total=game.total;bool known=game.progressKnown;
            Action draw=()=>type.GetMethod("Draw",flags).Invoke(ui,new object[]{null});
            try{
                foreach(int state in new[]{0,1,2}){
                    game.earned=state==0?0:earned;game.total=state==2?0:total;game.progressKnown=state!=1;draw();
                    var button=ui.GetComponentsInChildren<PreviewControl>().Single(c=>c.key=="trophy-backup");
                    Require(!button.IsInteractable(),"Trophy backup disabled for zero earned, unknown progress or empty catalog");
                    Require(!ui.GetComponentsInChildren<PreviewControl>().Any(c=>c.key=="trophy-backup-command"),"Unavailable trophy backup has no triangle shortcut");
                    type.GetMethod("OpenTrophyBackup",flags).Invoke(ui,null);
                    Require(ui.CurrentScreen==PreviewScreen.Trophies,"Unavailable trophy backup cannot open through shortcut");
                    ui.Navigate(4);var selected=EventSystem.current.currentSelectedGameObject;ui.Navigate(2);
                    Require(EventSystem.current.currentSelectedGameObject!=button.gameObject,"D-pad skips disabled trophy backup");
                    if(state==0)Capture(ui,"03-trophy-backup-disabled");
                }
            }finally{game.earned=earned;game.total=total;game.progressKnown=known;draw();}
        }
        static void CheckSaveSelection(SaveToolCanvas ui){
            var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
            Func<string,System.Reflection.FieldInfo> field=n=>typeof(SaveToolCanvas).GetField(n,flags);
            Action draw=()=>typeof(SaveToolCanvas).GetMethod("Draw",flags).Invoke(ui,new object[]{null});
            Action<string> focus=key=>EventSystem.current.SetSelectedGameObject(ui.GetComponentsInChildren<PreviewControl>().Single(c=>c.key==key).gameObject);
            string[] fields={"slots","backups","slotIndex","backupIndex","screen","section","selected","filter","saveAction"};var old=fields.Select(n=>field(n).GetValue(ui)).ToArray();
            try{
                var slots=Enumerable.Range(0,3).Select(i=>new PreviewSlot{number=i+1,directoryName=i==2?"Global":"GameSave"+i,saveTitleId="CUSA41097",name=i==2?"Configurações":"Progresso "+i,kind="Save do PS4",bytes=10649600,updated="2026-12-07T22:30:00Z"}).ToArray();
                field("slots").SetValue(ui,slots);field("slotIndex").SetValue(ui,0);field("selected").SetValue(ui,0);field("screen").SetValue(ui,PreviewScreen.Saves);field("saveAction").SetValue(ui,0);draw();
                ui.SelectAllSaveSlots();Require(ui.SaveSelectionCount==slots.Count(s=>!s.backupOnly),"Triangle selects all local slots");ui.SelectAllSaveSlots();Require(ui.SaveSelectionCount==0,"Triangle clears all slot selections");
                ui.ToggleSaveSelection();ui.Navigate(4);ui.ToggleSaveSelection();Require(ui.SaveSelectionCount==2,"Square marks distinct slots");
                var row=EventSystem.current.currentSelectedGameObject;
                ui.Navigate(1);ui.Navigate(2);Require(EventSystem.current.currentSelectedGameObject==row&&ui.SelectedSaveAction==0,"Dpad horizontal does not switch save actions");
                ui.NavigateShoulder(1);Require(EventSystem.current.currentSelectedGameObject==row&&ui.SelectedSaveAction==1&&ui.SaveSelectionCount==2,"R1 preserves highlighted slot and multi-selection");
                ui.NavigateShoulder(1);Require(ui.SelectedSaveAction==2&&ui.SaveSelectionCount==2&&EventSystem.current.currentSelectedGameObject==row,"R1 selects Export ZIP without moving the slot or selection");
                Capture(ui,"41-share-slots");ui.ConfirmSelection();Require(ui.CurrentScreen==PreviewScreen.Backup&&ui.GetComponentsInChildren<Text>().Any(t=>t.text=="Criar ZIP"),"Export reuses destination panel");
                ui.NavigateShoulder(1);Capture(ui,"42-share-destination");ui.ConfirmSelection();Require(ui.GetComponentsInChildren<Text>().Any(t=>t.text.Contains("ZIP com 2 slots")),"Editor export is an inert notification");ui.PreviewDismissNotification();
                ui.Back();ui.NavigateShoulder(-1);row=EventSystem.current.currentSelectedGameObject;
                ui.NavigateShoulder(-1);Require(EventSystem.current.currentSelectedGameObject==row&&ui.SelectedSaveAction==0,"L1 preserves highlighted slot");Capture(ui,"36-multiple-save-slots");
                ui.ConfirmSelection();Require(ui.CurrentScreen==PreviewScreen.Backup&&ui.GetComponentsInChildren<Text>().Any(t=>t.text=="2 slots selecionados"),"Backup destination describes all selected slots");ui.Back();
                Require(ui.SaveSelectionCount==2&&ui.SelectedSlotNumber==2&&EventSystem.current.currentSelectedGameObject.name=="slot-1","Back retains selection and returns to slot, not an action button");
                ui.NavigateShoulder(1);ui.ConfirmSelection();Require(((PreviewBackup[])field("backups").GetValue(ui)).Length==8,"Restore lists backups for each marked slot");
                focus("backup-0");ui.ToggleSaveSelection();focus("backup-1");ui.ToggleSaveSelection();Require(ui.SaveSelectionCount==1,"Cannot select two copies for the same slot");
                focus("backup-4");ui.ToggleSaveSelection();Require(ui.SaveSelectionCount==2,"Can select one backup per distinct slot");
                ui.NavigateShoulder(1);ui.NavigateShoulder(1);Require(ui.SaveSelectionCount==2,"Hidden selection survives Console/USB filters");
                ui.ConfirmSelection();Require(ui.ConfirmationVisible&&ui.GetComponentsInChildren<Text>().Any(t=>t.text=="2 saves selecionados"),"Batch review lists selected entries even when hidden by the filter");Capture(ui,"37-multiple-restore-confirmation");
                ui.Back();Require(!ui.ConfirmationVisible&&ui.SaveSelectionCount==2,"Cancel keeps the selected backup plan");
                // Simulate the async import return: new copies must win over stale deferred focus.
                var ready=slots.Take(2).Select((slot,i)=>new PreviewBackup{contents=slot,name=slot.directoryName,source="Console",directory="/new/"+i,created="2026-12-07T23:00:00Z",imported=true,recoveryMetadataAvailable=true}).ToArray();
                field("pendingFocus").SetValue(ui,"backup-6");typeof(SaveToolCanvas).GetMethod("AcceptImportedBackups",flags).Invoke(ui,new object[]{ready});draw();typeof(SaveToolCanvas).GetMethod("LateUpdate",flags).Invoke(ui,null);
                Require(EventSystem.current.currentSelectedGameObject.name=="backup-0"&&ui.SaveSelectionCount==2,"Fresh imports are selected and stale deferred focus cannot return to the USB source");
                Require(ui.GetComponentsInChildren<Text>().Count(t=>t.text=="NOVO · PRONTO PARA RESTAURAR")==2&&ui.GetComponentsInChildren<Text>().Any(t=>t.text=="Já adaptado à sua conta. Restaure esta cópia para aplicar o progresso."),"Fresh imports identify next step and completed account adaptation");Capture(ui,"38-imports-ready-to-restore");Capture(ui,"38-imports-ready-720p",1280,720);
                ui.ConfirmSelection();Require(ui.GetComponentsInChildren<Text>().Any(t=>t.text=="Confirmar restauração"),"Import completion still requires separate restore confirmation");ui.Back();
                ready[0].importApplied=true;draw();Require(ui.GetComponentsInChildren<Text>().Count(t=>t.text=="NOVO · PRONTO PARA RESTAURAR")==1&&ui.GetComponentsInChildren<Text>().Any(t=>t.text=="IMPORTADO · JÁ RESTAURADO"),"Applied import no longer appears new");
                foreach(var locale in new[]{"en-US","es-ES"}){SaveToolLanguage.Override=locale;SaveToolLanguage.Initialize();draw();Capture(ui,"38-imports-ready-"+locale);}
            }finally{
                if(ui.ConfirmationVisible)ui.Back();typeof(SaveToolCanvas).GetMethod("ClearSaveSelection",flags).Invoke(ui,null);
                for(int i=0;i<fields.Length;i++)field(fields[i]).SetValue(ui,old[i]);SaveToolLanguage.Override="pt-BR";SaveToolLanguage.Initialize();draw();
            }
        }
        static void CheckConsoleSaves(SaveToolCanvas ui)
        {
            var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
            Func<string,System.Reflection.FieldInfo> field=name=>typeof(SaveToolCanvas).GetField(name,flags);
            var games=(PreviewGame[])field("games").GetValue(ui);var original=games[0];var originalCover=ui.covers[0];var originalBackground=ui.backgrounds[0];
            string oldName=(string)field("consoleUserName").GetValue(ui);
            try{
                games[0]=new PreviewGame{id="PPSA12345",title="Jogo de teste",platform="PS5",saveSlots=SaveToolSaveVerification.VerifiedSlots,saveCount=10,saveBytes=1310720,saveSupport=PreviewFeatureSupport.Supported,savesScanned=true};
                for(int i=1;i<games.Length;i++)games[i].saveCount=0;
                field("loading").SetValue(ui,true); // Suppress native polling/art eviction during the synchronous fixture check.
                field("consoleData").SetValue(ui,true);field("consoleSavesComplete").SetValue(ui,true);field("consoleUserName").SetValue(ui,"Perfil de teste");
                ui.ActivatePreviewControl("section-2");
                Require(ui.GetComponentsInChildren<PreviewControl>().Count(c=>c.group=="games")==1,"Console Saves includes only installed games with actual saves");
                ui.ActivatePreviewControl("game-0");Require(ui.SlotCount==10,"Console slot list comes from reader, not demo factory");
                ui.ActivatePreviewControl("slot-9");
                Require(ui.GetComponentsInChildren<Text>().Any(t=>t.name=="Save name"&&t.text=="Capítulo 10"),"Selecting real slot updates right panel");
                Require(ui.GetComponentsInChildren<Text>().Any(t=>t.name=="Perfil value"&&t.text=="Perfil de teste"),"Real slot panel displays current profile");
                Capture(ui,"18-console-saves-slot-10");string before=ui.SlotSnapshot();
                Func<int,SaveToolManager.Platform.BackupDevice> probe=i=>i==0?new SaveToolManager.Platform.BackupDevice{index=0,identity=10,path="/data/SaveToolManager"}:null;
                field("backupDeviceProbe").SetValue(ui,probe);ui.ConfirmSelection();
                Require(ui.CurrentScreen==PreviewScreen.Backup&&ui.GetComponentsInChildren<PreviewControl>().Any(x=>x.key=="device-0"),"Console backup opens actual destination panel");
                ui.ConfirmSelection();Require(before==ui.SlotSnapshot(),"Editor cannot write through the production backup action");
                ui.NavigateShoulder(1);Require(!ui.GetComponentsInChildren<PreviewControl>().Any(x=>x.key=="device-1"||x.key=="save-destination"),"Disconnected USB never produces a fake destination or confirmation button");
                Capture(ui,"19-backup-no-usb");
                long freeBytes=128L*1024*1024*1024;
                field("backupDeviceProbe").SetValue(ui,(Func<int,SaveToolManager.Platform.BackupDevice>)(i=>i<2?new SaveToolManager.Platform.BackupDevice{index=i,identity=i+10,path=SaveToolManager.Platform.ConsoleBackup.DevicePath(i),freeBytes=freeBytes}:null));
                ui.ActivatePreviewControl("filter-1");Require(ui.GetComponentsInChildren<PreviewControl>().Any(x=>x.key=="device-1"),"Connected USB appears after rescan");
                var spaceLabel=ui.GetComponentsInChildren<Text>().Single(t=>t.name=="Espaço disponível value");
                Require(spaceLabel.text==SaveToolCanvas.FormatSize(freeBytes),"Available space comes from selected volume");
                var selectedControl=EventSystem.current.currentSelectedGameObject;
                freeBytes=0;typeof(SaveToolCanvas).GetMethod("ProbeBackupDevices",flags).Invoke(ui,null);typeof(SaveToolCanvas).GetMethod("RefreshDeviceSpace",flags).Invoke(ui,null);
                Require(spaceLabel.text=="0 MB"&&EventSystem.current.currentSelectedGameObject==selectedControl,"Full drive shows zero and refreshing space preserves focus");
                freeBytes=128L*1024*1024*1024;typeof(SaveToolCanvas).GetMethod("ProbeBackupDevices",flags).Invoke(ui,null);typeof(SaveToolCanvas).GetMethod("RefreshDeviceSpace",flags).Invoke(ui,null);
                Capture(ui,"20-backup-usb-real-panel");
                string notice=SaveToolLanguage.Text("Backup concluído no {0}.","USB 1");
                typeof(SaveToolCanvas).GetMethod("ShowNotification",flags).Invoke(ui,new object[]{notice});
                field("notificationStarted").SetValue(ui,Time.unscaledTime-1);
                typeof(SaveToolCanvas).GetMethod("TickNotification",flags).Invoke(ui,null);
                Require(ui.GetComponentsInChildren<Text>().Count(t=>t.text==notice)==1,"Completion appears once, inside notification only");
                var toast=(CanvasGroup)field("notification").GetValue(ui);
                Require(!toast.blocksRaycasts&&!toast.interactable&&EventSystem.current.currentSelectedGameObject==selectedControl,"Notification never steals controller or pointer focus");
                Capture(ui,"22-backup-notification");
                ui.Back();Require(ui.SelectedSlotNumber==10,"Backup return preserves selected real slot");
                Require(ui.GetComponentsInChildren<Text>().Count(t=>t.text==notice)==1,"Notification survives screen navigation without duplication");
                field("notificationStarted").SetValue(ui,Time.unscaledTime-6);typeof(SaveToolCanvas).GetMethod("TickNotification",flags).Invoke(ui,null);
                Require(!ui.GetComponentsInChildren<Text>().Any(t=>t.text==notice),"Notification dismisses automatically");
                field("backups").SetValue(ui,new[]{new PreviewBackup{name="Capítulo anterior",source="USB 1",created="2026-12-01T12:00:00Z",contents=SaveToolSaveVerification.VerifiedSlots[9]}});
                field("backupIndex").SetValue(ui,0);field("filter").SetValue(ui,0);field("screen").SetValue(ui,PreviewScreen.Restore);
                typeof(SaveToolCanvas).GetMethod("Draw",flags).Invoke(ui,new object[]{null});
                ui.ConfirmSelection();Require(ui.ConfirmationVisible,"Real backup X opens full-screen confirmation");
                Require(ui.GetComponentsInChildren<Text>().Any(t=>t.name=="Perfil value"&&t.text=="Perfil de teste"),"Real restore confirmation identifies actual profile");
                Require(!ui.GetComponentsInChildren<Text>().Any(t=>t.text.Contains("nenhuma alteração")),"Real confirmation must not claim actions are simulated");
                Capture(ui,"21-console-restore-confirmation");ui.ConfirmSelection();Require(before==ui.SlotSnapshot(),"Production restore action remains inert inside Editor");
                ui.Back();Require(!ui.ConfirmationVisible&&ui.CurrentScreen==PreviewScreen.Restore,"Cancel real confirmation returns to backup selection");
                ui.ConfirmSelection();Require(ui.ConfirmationVisible,"Real confirmation reopens with one X");ui.Back();ui.Back();Require(ui.SelectedSlotNumber==10,"Restore return retains real slot");ui.Back();
                games[0].saveSlots=new[]{new PreviewSlot{number=10,directoryName="save09",saveTitleId="PPSA12345",owner=0x1234,backupOnly=true,name="Capítulo 10",kind="Save do PS5",bytes=131072}};
                games[0].saveCount=0;games[0].backupCount=2;
                ui.ActivatePreviewControl("section-2");ui.ActivatePreviewControl("game-0");
                Require(ui.GetComponentsInChildren<PreviewControl>().Any(c=>c.key=="restore")&&!ui.GetComponentsInChildren<PreviewControl>().Any(c=>c.key=="make-backup"),"Backup-only slot stays accessible and cannot back up a missing local image");
                Capture(ui,"23-deleted-slot-backups");
                field("backups").SetValue(ui,new[]{new PreviewBackup{name="Capítulo anterior",source="USB 1",created="2026-12-01T12:00:00Z",contents=games[0].saveSlots[0],recoveryMetadataAvailable=true}});
                field("screen").SetValue(ui,PreviewScreen.Restore);field("filter").SetValue(ui,0);typeof(SaveToolCanvas).GetMethod("Draw",flags).Invoke(ui,new object[]{null});ui.ConfirmSelection();
                Require(ui.GetComponentsInChildren<Text>().Any(t=>t.text=="SLOT QUE SERÁ CRIADO"),"Deleted-slot confirmation says recovery, not replacement");
                Capture(ui,"24-deleted-slot-confirmation");ui.Back();
                ((PreviewBackup[])field("backups").GetValue(ui))[0].recoveryMetadataAvailable=false;
                typeof(SaveToolCanvas).GetMethod("Draw",flags).Invoke(ui,new object[]{null});
                Require(ui.GetComponentsInChildren<Text>().Any(t=>t.text=="Os metadados serão recuperados da cópia antes de criar o slot."),"Legacy PS5 backup explains internal metadata recovery");
                ui.ConfirmSelection();Require(ui.ConfirmationVisible,"Legacy PS5 backup reaches confirmation without an existing slot");ui.Back();ui.Back();ui.Back();
                games[0].saveSlots[0].externalOnly=true;games[0].backupCount=0;games[0].externalCount=1;
                ui.ActivatePreviewControl("section-2");ui.ActivatePreviewControl("game-0");
                Require(ui.GetComponentsInChildren<Text>().Any(t=>t.text=="Ver saves externos"),"External-only game opens the import slot without a local save");
                field("backups").SetValue(ui,new[]{new PreviewBackup{name="PPSA12345 / save09",source="USB 1",created="2026-12-01T12:00:00Z",contents=games[0].saveSlots[0],externalPath="/mnt/usb0/SaveToolManager/imports/PS5/PPSA12345/sdimg_save09"}});
                field("screen").SetValue(ui,PreviewScreen.Restore);field("backupIndex").SetValue(ui,0);field("filter").SetValue(ui,0);typeof(SaveToolCanvas).GetMethod("Draw",flags).Invoke(ui,new object[]{null});
                Require(ui.GetComponentsInChildren<Text>().Any(t=>t.text=="Importar para minha conta"),"External entry exposes import rather than direct restore");Capture(ui,"25-external-save-import");
                ui.ConfirmSelection();Require(ui.ConfirmationVisible&&ui.GetComponentsInChildren<Text>().Any(t=>t.text=="CÓPIA PARA SUA CONTA"),"Import confirmation describes preparation without replacing a slot");Capture(ui,"26-external-save-confirmation");
                ui.ConfirmSelection();Require(ui.ConfirmationVisible,"Editor import cannot mutate files");ui.Back();Require(!ui.ConfirmationVisible,"Import cancel returns to the same list");ui.ConfirmSelection();Require(ui.ConfirmationVisible,"Import confirmation reopens with a single X");ui.Back();ui.Back();ui.Back();
                games[0].importOnly=true;games[0].title="PPSA12345";games[0].description="Jogo não instalado. Os saves continuam disponíveis para importação.";games[0].trophySupport=PreviewFeatureSupport.Supported;games[0].total=10;ui.covers[0]=null;ui.backgrounds[0]=null;
                ui.ActivatePreviewControl("section-0");Require(!ui.GetComponentsInChildren<PreviewControl>().Any(c=>c.key=="game-0"),"Uninstalled import source never appears in Installed");
                ui.ActivatePreviewControl("section-1");Require(!ui.GetComponentsInChildren<PreviewControl>().Any(c=>c.key=="game-0"),"Uninstalled import source never appears in Trophies");
                ui.ActivatePreviewControl("section-2");Require(ui.GetComponentsInChildren<PreviewControl>().Any(c=>c.key=="game-0")&&ui.GetComponentsInChildren<Text>().Any(t=>t.text=="Não instalado"),"Uninstalled source remains visible and identified in Saves");Capture(ui,"27-uninstalled-save-source");
                ui.ActivatePreviewControl("game-0");
                var foreign=new PreviewBackup{name="Outro perfil · save09",source="Console",sourceUser=0x5678,sourceProfile="Outro perfil",created="2026-12-01T12:00:00Z",contents=games[0].saveSlots[0],externalPath="/user/home/00005678/savedata_prospero/PPSA12345/sdimg_save09"};
                field("backups").SetValue(ui,new[]{foreign});field("screen").SetValue(ui,PreviewScreen.Restore);field("backupIndex").SetValue(ui,0);field("filter").SetValue(ui,0);typeof(SaveToolCanvas).GetMethod("Draw",flags).Invoke(ui,new object[]{null});
                ui.ConfirmSelection();Require(ui.ConfirmationVisible&&ui.GetComponentsInChildren<Text>().Any(t=>t.text=="Console · Outro perfil")&&ui.GetComponentsInChildren<Text>().Any(t=>t.text=="Perfil de teste"),"Foreign profile confirmation distinguishes source from current destination");Capture(ui,"28-foreign-profile-import");ui.Back();
                foreign.externalPath=null;foreign.recoveryMetadataAvailable=true;ui.ConfirmSelection();Require(!ui.ConfirmationVisible&&ui.GetComponentsInChildren<Text>().Any(t=>t.text=="Instale o jogo correspondente antes de restaurar este backup."),"Converted backup cannot restore until its matching game is installed");ui.Back();ui.Back();
                games[0]=new PreviewGame{id="CUSA12345",platform="PS4",title="Jogo PS4 de teste",saveCount=1,saveSupport=PreviewFeatureSupport.Supported,savesScanned=true,saveSlots=new[]{new PreviewSlot{number=1,owner=0x1234,saveTitleId="CUSA12345",directoryName="sce_sdmemory",name="Capítulo PS4",kind="Save do PS4",bytes=131072,updated="2026-12-07T12:00:00Z"}}};
                ui.covers[0]=originalCover;ui.backgrounds[0]=originalBackground;
                ui.ActivatePreviewControl("section-0");Require(!ui.GetComponentsInChildren<PreviewControl>().Any(c=>c.key=="game-0"),"PS4 save integration does not expose unsupported Installed route");
                ui.ActivatePreviewControl("section-1");Require(!ui.GetComponentsInChildren<PreviewControl>().Any(c=>c.key=="game-0"),"PS4 trophies are not fabricated");
                ui.ActivatePreviewControl("section-2");Require(ui.GetComponentsInChildren<RawImage>().Any(t=>t.name=="PS4 logo"&&t.texture!=null),"PS4 artwork distinguishes save library cards");Capture(ui,"29-ps4-save-library");
                ui.ActivatePreviewControl("game-0");Require(ui.GetComponentsInChildren<Text>().Any(t=>t.text=="PS4 · Saves"),"PS4 saves panel identifies platform");
                Require(ui.GetComponentsInChildren<Text>().Any(t=>t.text=="Dados do jogo")&&!ui.GetComponentsInChildren<Text>().Any(t=>t.text.Contains("sce_sdmemory")),"System save identifier has a friendly display name");
                Require(ui.GetComponentsInChildren<Text>().Any(t=>t.text=="Restaurar save"),"PS4 offers restore in the same save panel");
                ui.NavigateShoulder(1);Require(EventSystem.current.currentSelectedGameObject.name=="slot-0"&&ui.SelectedSaveAction==1,"R1 chooses PS4 restore without leaving slot");
                ui.NavigateShoulder(-1);Require(EventSystem.current.currentSelectedGameObject.name=="slot-0"&&ui.SelectedSaveAction==0,"L1 chooses PS4 backup without leaving slot");Capture(ui,"30-ps4-slot");
                ui.ConfirmSelection();ui.NavigateShoulder(1);Require(ui.CurrentScreen==PreviewScreen.Backup,"PS4 backup reuses destination navigation");Capture(ui,"31-ps4-backup-usb");ui.Back();
                field("backups").SetValue(ui,new[]{new PreviewBackup{name="Capítulo PS4",source="USB 1",created="2026-12-07T12:30:00Z",contents=games[0].saveSlots[0]}});
                field("screen").SetValue(ui,PreviewScreen.Restore);field("backupIndex").SetValue(ui,0);field("filter").SetValue(ui,0);typeof(SaveToolCanvas).GetMethod("Draw",flags).Invoke(ui,new object[]{null});
                Require(ui.GetComponentsInChildren<PreviewControl>().Any(c=>c.key=="restore-selected"),"PS4 backup selection exposes the restore action");
                Capture(ui,"32-ps4-backup-inspection");ui.ConfirmSelection();Require(ui.ConfirmationVisible&&ui.GetComponentsInChildren<Text>().Any(t=>t.text=="PS4 · Saves"),"PS4 X opens the full restore confirmation with correct platform");Capture(ui,"33-ps4-restore-confirmation");ui.Back();Require(!ui.ConfirmationVisible&&ui.CurrentScreen==PreviewScreen.Restore,"PS4 cancel returns to backup selection");ui.ConfirmSelection();Require(ui.ConfirmationVisible,"PS4 confirmation reopens on the first X");ui.Back();ui.Back();ui.Back();
                ui.ActivatePreviewControl("game-0");
                var ps4Foreign=new PreviewBackup{name="Outro perfil · Capítulo PS4",source="USB 1",sourceUser=0x5678,sourceProfile="Outro perfil",created="2026-12-07T12:30:00Z",contents=games[0].saveSlots[0],externalPath="/mnt/usb0/SaveToolManager/backups/00005678/CUSA12345/example/save.img",externalKeyPath="/mnt/usb0/SaveToolManager/backups/00005678/CUSA12345/example/key.bin"};
                field("backups").SetValue(ui,new[]{ps4Foreign});field("screen").SetValue(ui,PreviewScreen.Restore);field("backupIndex").SetValue(ui,0);field("filter").SetValue(ui,0);typeof(SaveToolCanvas).GetMethod("Draw",flags).Invoke(ui,new object[]{null});
                Require(ui.GetComponentsInChildren<Text>().Any(t=>t.text=="Importar para minha conta")&&!ui.GetComponentsInChildren<Text>().Any(t=>t.text.Contains("sce_sdmemory")),"PS4 external source uses import and friendly slot label");Capture(ui,"34-ps4-import-selection");
                ui.ConfirmSelection();Require(ui.ConfirmationVisible&&ui.GetComponentsInChildren<Text>().Any(t=>t.text=="PS4 · Saves")&&ui.GetComponentsInChildren<Text>().Any(t=>t.text=="USB 1 · Outro perfil")&&ui.GetComponentsInChildren<Text>().Any(t=>t.text=="CÓPIA PARA SUA CONTA"),"PS4 import confirmation identifies origin and separate destination copy");Capture(ui,"35-ps4-import-confirmation");
                ui.ConfirmSelection();Require(ui.ConfirmationVisible,"PS4 Editor import is inert");ui.Back();Require(!ui.ConfirmationVisible,"PS4 import cancel returns to selection");ui.ConfirmSelection();Require(ui.ConfirmationVisible,"PS4 import confirmation reopens with one X");ui.Back();
                ps4Foreign.externalPath=null;ps4Foreign.recoveryMetadataAvailable=true;typeof(SaveToolCanvas).GetMethod("Draw",flags).Invoke(ui,new object[]{null});
                Require(ui.GetComponentsInChildren<Text>().Any(t=>t.text=="Restaurar save"),"Prepared PS4 copy uses a distinct restore action");ui.ConfirmSelection();Require(ui.ConfirmationVisible&&ui.GetComponentsInChildren<Text>().Any(t=>t.text=="Confirmar restauração"),"Prepared PS4 copy still needs separate restore confirmation");ui.Back();ui.Back();ui.Back();
            }finally{
                field("consoleData").SetValue(ui,false);field("loading").SetValue(ui,false);field("consoleUserName").SetValue(ui,oldName);games[0]=original;ui.covers[0]=originalCover;ui.backgrounds[0]=originalBackground;
                field("backupDeviceProbe").SetValue(ui,(Func<int,SaveToolManager.Platform.BackupDevice>)SaveToolManager.Platform.ConsoleBackup.Probe);
                field("screen").SetValue(ui,PreviewScreen.Library);ui.Build();
            }
        }
        static void CheckLibraryNavigation(SaveToolCanvas ui)
        {
            Action<string> expect=key=>Require(EventSystem.current.currentSelectedGameObject!=null&&EventSystem.current.currentSelectedGameObject.name==key,"Expected focus: "+key);
            var cards=ui.GetComponentsInChildren<PreviewControl>().Where(c=>c.group=="games").ToArray();
            Require(cards.Length==8&&cards.All(c=>((RectTransform)c.transform).rect.size==new Vector2(208,257.5f)),"Eight Spectrum portrait cover frames per page");
            foreach(var card in cards){
                var cover=card.GetComponentInChildren<RawImage>();var size=cover.rectTransform.rect.size;var uv=cover.uvRect;
                Require(size==new Vector2(198,247.5f),"Cover must fill the full 4:5 frame, without side gaps");
                Require(Mathf.Abs(uv.width*cover.texture.width/(uv.height*cover.texture.height)-.8f)<.001f,"Spectrum cover fill must preserve image proportions");
            }
            Require(ui.GetComponentsInChildren<PreviewControl>().Where(c=>c.group=="footer").All(c=>c.hintOnly),"Footer controls are command hints only");
            Require(!ui.GetComponentsInChildren<Text>().Any(t=>t.text=="Atualizar"||t.text=="SUA BIBLIOTECA, EM UM SÓ LUGAR"),"Removed library refresh and slogan");
            ui.Navigate(4);expect("game-0");
            Require(ui.GetComponentsInChildren<Text>().Any(t=>t.name=="Page"&&t.text=="1 / 2"),"First page indicator");
            Require(ui.GetComponentsInChildren<Text>().Any(t=>t.text=="L2")&&ui.GetComponentsInChildren<Text>().Any(t=>t.text=="R2"),"Page trigger hints");
            ui.NavigatePage(1);Require(ui.GetComponentsInChildren<Text>().Any(t=>t.name=="Page"&&t.text=="2 / 2"),"R2 changes page");
            ui.NavigatePage(1);Require(ui.GetComponentsInChildren<Text>().Any(t=>t.name=="Page"&&t.text=="2 / 2"),"R2 clamps at final page");ui.NavigatePage(-1);
            ui.Navigate(3);expect("search");ui.Navigate(2);expect("sort");ui.Navigate(1);expect("search");
            ui.Navigate(3);expect("section-0");ui.Navigate(4);expect("search");ui.Navigate(4);expect("game-0");
            ui.ActivatePreviewControl("sort-command");expect("sort-option-0");
            ui.NavigatePage(1);expect("sort-option-0");
            ui.NavigateShoulder(1);expect("sort-option-0");ui.Navigate(2);expect("sort-option-0");
            ui.Navigate(4);expect("sort-option-1");ui.Back();expect("game-0");
            ui.ActivatePreviewControl("sort-command");ui.ActivatePreviewControl("sort-option-1");
            Require(ui.CurrentScreen==PreviewScreen.Library,"Sort shortcut must stay in the library");
            Require(EventSystem.current.currentSelectedGameObject.name.StartsWith("game-"),"Sorting lost card focus");
            ui.ActivatePreviewControl("sort-command");ui.ActivatePreviewControl("sort-option-0");
            var input=ui.GetComponentInChildren<InputField>();input.onEndEdit.Invoke("__no_such_game__");expect("search");
            ui.Navigate(2);expect("sort");ui.Navigate(4);expect("search");
            ui.GetComponentInChildren<InputField>().onEndEdit.Invoke("");ui.ChangePage(0);expect("game-0");
        }
        static void CheckFeatureAvailability(SaveToolCanvas ui)
        {
            Func<string,bool> hasText=text=>ui.GetComponentsInChildren<Text>().Any(t=>t.text==text);
            Func<string,bool> hasGroup=group=>ui.GetComponentsInChildren<PreviewControl>().Any(c=>c.group==group);
            Func<bool> hasHomebrew=()=>ui.GetComponentsInChildren<PreviewControl>().Any(c=>c.key=="game-9");
            Action<string> expectCount=count=>Require(ui.GetComponentsInChildren<Text>().Any(t=>t.name=="Game count"&&t.text==count),"Filtered library count: "+count);
            Require(hasText("Sem suporte a troféus")&&hasText("Sem suporte a saves"),"Installation must identify unavailable features independently");
            Require(ui.GetComponentsInChildren<PreviewTrophyMotion>().Length==0,"Unsupported trophies must not animate");Capture(ui,"09-homebrew-installation");
            ui.Back();Require(hasHomebrew(),"Installed must keep unsupported homebrews");expectCount("10");
            ui.ActivatePreviewControl("section-1");Require(!hasHomebrew(),"Trophies must hide unsupported homebrews");expectCount("9");
            Require(EventSystem.current.currentSelectedGameObject.GetComponent<PreviewControl>().group=="games","Filtering must retain focus on a visible game");
            Capture(ui,"10-filtered-trophies");
            ui.ActivatePreviewControl("section-2");Require(!hasHomebrew(),"Saves must hide unsupported homebrews");expectCount("9");Capture(ui,"11-filtered-saves");
            Require(!hasText("Progresso de troféus")&&hasText("Dados salvos"),"Saves summary must describe saves, not trophies");
            var original=ui.catalog;var fixture=JsonUtility.FromJson<PreviewCatalog>(original.text);var homebrew=fixture.games[9];
            try {
                // A homebrew may offer saves independently of trophies.
                homebrew.saveSupport=PreviewFeatureSupport.Supported;homebrew.saveCount=1;
                ui.catalog=new TextAsset(JsonUtility.ToJson(fixture));ui.Build();ui.ActivatePreviewControl("game-9");
                Require(ui.SlotCount==1&&hasGroup("side"),"Supported homebrew saves must remain accessible");ui.Back();
                ui.ActivatePreviewControl("section-1");Require(!hasHomebrew(),"Save support must not imply trophy visibility");expectCount("9");
                UnityEngine.Object.DestroyImmediate(ui.catalog);
                homebrew.trophySupport=PreviewFeatureSupport.Supported;homebrew.total=1;homebrew.earned=0;homebrew.progressKnown=true;homebrew.saveCount=0;
                ui.catalog=new TextAsset(JsonUtility.ToJson(fixture));ui.Build();ui.ActivatePreviewControl("game-9");
                Require(hasGroup("rows")&&hasGroup("filters"),"Supported homebrew trophies must remain accessible at zero progress");ui.Back();
                ui.ActivatePreviewControl("section-2");Require(!hasHomebrew(),"Saves must hide homebrews with zero saves");expectCount("9");
                ui.ActivatePreviewControl("section-0");Require(hasHomebrew(),"Installed must keep titles with zero saves");ui.ActivatePreviewControl("section-2");
                UnityEngine.Object.DestroyImmediate(ui.catalog);
                homebrew.trophySupport=homebrew.saveSupport=PreviewFeatureSupport.Unknown;homebrew.saveCount=1;
                ui.catalog=new TextAsset(JsonUtility.ToJson(fixture));ui.Build();
                Require(!hasHomebrew(),"Unknown save support must not enter Saves based only on a count");expectCount("9");
                ui.ActivatePreviewControl("section-0");ui.ActivatePreviewControl("game-9");
                Require(hasText("Saves: não verificado")&&ui.SlotCount==0&&!hasGroup("side"),"Unknown support must not be inferred from counts");ui.Back();
                ui.ActivatePreviewControl("section-1");Require(!hasHomebrew(),"Unknown trophy support must not enter the trophy tab");expectCount("9");
                ui.ActivatePreviewControl("section-0");ui.ActivatePreviewControl("game-9");
                Require(hasText("Troféus: não verificado"),"Installed must retain unknown trophy support");ui.Back();
                UnityEngine.Object.DestroyImmediate(ui.catalog);
                fixture.games[0].trophySupport=PreviewFeatureSupport.Unknown;fixture.games[1].total=0;
                ui.catalog=new TextAsset(JsonUtility.ToJson(fixture));ui.Build();ui.ActivatePreviewControl("section-1");expectCount("7");
                Require(!ui.GetComponentsInChildren<PreviewControl>().Any(c=>c.key=="game-0"||c.key=="game-1"),"Trophies excludes ordinary applications with unknown support or no trophies, independently of type");
                ui.ActivatePreviewControl("section-0");expectCount("10");
                UnityEngine.Object.DestroyImmediate(ui.catalog);
                // Shrinking the Saves list from two pages to one must clamp the page and focus.
                for(int i=0;i<fixture.games.Length;i++)fixture.games[i].saveCount=i<3?1:0;
                ui.catalog=new TextAsset(JsonUtility.ToJson(fixture));ui.Build();ui.ActivatePreviewControl("section-2");expectCount("3");
                Require(hasText("1 / 1"),"Saves page indicator must use the filtered total");
                Require(ui.GetComponentsInChildren<PreviewControl>().Where(c=>c.group=="games").All(c=>int.Parse(c.key.Substring(5))<3),"Saves must hide ordinary games with zero saves");
                ui.GetComponentInChildren<InputField>().onEndEdit.Invoke("__no_such_game__");
                Require(!ui.GetComponentsInChildren<Text>().Any(t=>t.name=="Page"),"Empty results must not display an invalid page count");
                Require(!ui.GetComponentsInChildren<RectTransform>().Any(t=>t.name=="Quick information")&&ui.GetComponentsInChildren<Text>().Single(t=>t.name=="Game metadata").text=="","Empty Saves must not show the previous game's information");
                ui.GetComponentInChildren<InputField>().onEndEdit.Invoke("");ui.ActivatePreviewControl("section-0");expectCount("10");
            } finally {if(ui.catalog!=original)UnityEngine.Object.DestroyImmediate(ui.catalog);ui.catalog=original;ui.Build();}
        }
        static void CheckMenu(SaveToolCanvas ui)
        {
            Require(ui.menuBlurShader!=null&&ui.menuBlurShader.isSupported&&!ShaderUtil.ShaderHasError(ui.menuBlurShader),"Menu blur shader must be included and supported");
            string previous=EventSystem.current.currentSelectedGameObject.name;
            ui.ActivatePreviewControl("menu-command");Require(ui.MenuVisible,"Options shortcut opens Menu");
            ui.RenderMenuAt(.3f);Capture(ui,"12-menu-transition");
            ui.Navigate(2);ui.NavigateShoulder(1);ui.NavigatePage(1);ui.ConfirmSelection();ui.ActivatePreviewControl("section-2");
            Require(ui.MenuVisible&&ui.CurrentScreen==PreviewScreen.Library&&EventSystem.current.currentSelectedGameObject==null,"Menu must isolate background navigation and keep footer hints unfocused");
            ui.RenderMenuAt(.8f);Capture(ui,"13-menu");
            Require(!ui.GetComponentsInChildren<PreviewControl>().Any(c=>c.key=="menu-exit"||c.key=="account-activate"),"Active account Menu offers neither exit nor activation");
            Require(ui.GetComponentsInChildren<RawImage>().Single(p=>p.name=="Menu backdrop").texture!=null,"Menu captures a backdrop for the Spectrum blur transition");
            ui.Back();ui.RenderMenuAt(.6f);Require(!ui.MenuVisible&&EventSystem.current.currentSelectedGameObject.name==previous,"Menu return animation restores the previous card focus");
            var activation=ui.previewActivation;
            try{ui.previewActivation=ProfileActivation.Inactive;ui.Build();Require(ui.GetComponentsInChildren<Text>().Any(t=>t.name=="Activation state"&&t.text=="Inativo"),"Inactive account badge");
                ui.previewActivation=ProfileActivation.Unknown;ui.Build();Require(ui.GetComponentsInChildren<Text>().Any(t=>t.name=="Activation state"&&t.text=="Não verificado"),"Unknown activation must not be shown as inactive");
            }finally{ui.previewActivation=activation;ui.Build();}
        }
        static void CheckExit(SaveToolCanvas ui)
        {
            string previous=EventSystem.current.currentSelectedGameObject.name;int calls=0;
            Require(Platform.ConsolePlatform.ExitToHome()=="console_only","Editor exit must stay inert");
            try{
                ui.exitOverrideForTests=()=>{calls++;return "test_exit_failure";};
                ui.Back();Require(ui.ExitConfirmationVisible,"Circle from library opens the Spectrum exit confirmation");
                ui.ConfirmSelection();Require(calls==0,"Exit cannot be confirmed during the entry animation");
                var active=RenderTexture.active;var callerTarget=new RenderTexture(16,16,0);callerTarget.Create();
                try{RenderTexture.active=callerTarget;ui.RenderMenuAt(.8f);Require(RenderTexture.active==callerTarget,"Exit blur must restore the caller's render target before temporary textures are released");}
                finally{RenderTexture.active=active;callerTarget.Release();UnityEngine.Object.DestroyImmediate(callerTarget);}
                Capture(ui,"14-exit-confirmation");
                ui.ConfirmSelection();Require(calls==1&&!ui.ExitPending&&ui.ExitConfirmationVisible,"A failed exit remains visible and retryable");
                Require(ui.GetComponentsInChildren<Text>().Any(t=>t.text=="Não foi possível encerrar. Tente novamente ou volte."),"Exit failure message");
                ui.ConfirmSelection();Require(calls==2,"Failed exit can be retried");
                ui.Back();ui.RenderMenuAt(.6f);Require(!ui.MenuVisible&&EventSystem.current.currentSelectedGameObject.name==previous,"Cancelling exit returns to the same card with the reverse transition");
                for(int cycle=0;cycle<3;cycle++){
                    int before=calls;ui.Back();ui.RenderMenuAt(.5f);ui.ConfirmSelection();
                    Require(calls==before,"Exit waits for entrance completion after a visible early X");
                    ui.RenderMenuAt(.8f);Require(calls==before+1,"One X must be retained when reopening exit after cancellation");
                    ui.RenderMenuAt(1);Require(calls==before+1,"Queued X must be consumed exactly once");
                    ui.Back();ui.RenderMenuAt(.6f);
                    Require(EventSystem.current.currentSelectedGameObject.name==previous,"Repeated cancellation preserves focus");
                }
                int cancelled=calls;ui.Back();ui.RenderMenuAt(.5f);ui.ConfirmSelection();ui.Back();ui.RenderMenuAt(.6f);
                Require(calls==cancelled&&!ui.MenuVisible,"Cancel clears an X queued during entrance");
                ui.Back();ui.RenderMenuAt(.8f);Require(calls==cancelled,"Reopening cannot inherit a cancelled X");ui.Back();ui.RenderMenuAt(.6f);
                ui.OpenMenu();ui.RenderMenuAt(.8f);ui.ConfirmSelection();Require(!ui.ExitConfirmationVisible&&calls==cancelled,"Options never offers or requests exit");
                ui.Back();ui.RenderMenuAt(.6f);
                ui.exitOverrideForTests=()=>{calls++;return null;};
                ui.Back();ui.RenderMenuAt(.8f);ui.ConfirmSelection();int accepted=calls;
                ui.ConfirmSelection();ui.Back();ui.NavigatePage(1);
                Require(ui.ExitPending&&ui.ExitConfirmationVisible&&calls==accepted,"Accepted exit blocks duplicate requests and cancellation");
            }finally{ui.exitOverrideForTests=null;ui.Build();}
        }
        static void CheckActivation(SaveToolCanvas ui)
        {
            var original=ui.previewActivation;int writes=0;
            Require(Platform.ConsoleAccountActivation.Activate(null)=="console_only","Editor activation cannot write to the console");
            try{
                ui.previewActivation=ProfileActivation.Unknown;ui.Build();ui.OpenMenu();ui.RenderMenuAt(.8f);ui.ConfirmSelection();
                Require(!ui.ActivationConfirmationVisible&&!ui.GetComponentsInChildren<PreviewControl>().Any(c=>c.key=="account-activate"),"Unknown status cannot activate");
                ui.CloseMenu();ui.RenderMenuAt(.6f);
                ui.previewActivation=ProfileActivation.Inactive;ui.Build();ui.OpenMenu();ui.RenderMenuAt(.8f);Capture(ui,"15-menu-inactive");
                ui.activationOverrideForTests=()=>{writes++;return "test_error";};
                ui.ConfirmSelection();Require(ui.ActivationConfirmationVisible&&writes==0,"First X opens activation confirmation without writes");Capture(ui,"16-activation-confirmation");
                ui.CloseMenu();Require(ui.MenuVisible&&!ui.ActivationConfirmationVisible&&writes==0,"Circle cancels activation and returns to Menu");
                ui.ConfirmSelection();ui.ConfirmSelection();Require(writes==1&&ui.previewActivation==ProfileActivation.Inactive,"Activation failure does not show Active");
                ui.activationOverrideForTests=()=>{writes++;return null;};ui.ConfirmSelection();ui.ConfirmSelection();
                Require(writes==2&&ui.previewActivation==ProfileActivation.Active,"Successful activation updates status");
                ui.ConfirmSelection();Require(writes==2&&!ui.GetComponentsInChildren<PreviewControl>().Any(c=>c.key=="account-activate"),"Active account cannot submit again");
                Require(ui.GetComponentsInChildren<Text>().Any(t=>t.text=="Usuário ativado. Reinicie o console para aplicar."),"Successful activation asks for reboot");Capture(ui,"17-activation-complete");
            }finally{ui.activationOverrideForTests=null;ui.previewActivation=original;ui.Build();}
        }
        static void CheckReleaseNotice(SaveToolCanvas ui)
        {
            ui.Build();ui.PreviewDismissNotification();ui.PreviewReleaseResult(ReleaseCheckState.Available,"1.001.000");
            ui.OpenMenu();ui.RenderMenuAt(.8f);ui.PreviewReleaseToast();
            Require(!ui.GetComponentsInChildren<Text>().Any(t=>t.name=="Notification message"),"Update toast deferred while menu is open");
            var label=ui.GetComponentsInChildren<Text>().Single(t=>t.name=="Update status");
            Require(label.text.Contains("1.001.000")&&!label.supportRichText,"Update version is visible safely in User Status");
            Require(ui.GetComponentsInChildren<Text>().Single(t=>t.name=="Homebrew version").text=="v"+SaveToolReleases.DisplayVersion(Application.version),"Installed version uses padded PS5 format");
            Capture(ui,"39-update-status");
            ui.PreviewReleaseResult(ReleaseCheckState.Unavailable);
            Require(label.text.Contains("Não foi possível"),"Failed check is never shown as up to date");
            ui.PreviewReleaseResult(ReleaseCheckState.Available,"1.001.000");ui.CloseMenu();ui.RenderMenuAt(1);ui.PreviewReleaseToast();
            Require(ui.GetComponentsInChildren<Text>().Any(t=>t.name=="Notification message"&&t.text.Contains("1.001.000")),"New version toast delivered after returning to library");
            ui.PreviewRevealNotification();Capture(ui,"40-update-notification");ui.PreviewDismissNotification();
            ui.PreviewReleaseResult(ReleaseCheckState.Available,"1.001.000");ui.PreviewReleaseToast();
            Require(!ui.GetComponentsInChildren<Text>().Any(t=>t.name=="Notification message"),"Same update only notified once per session");
            ui.PreviewReleaseResult(ReleaseCheckState.NotChecked);ui.Build();
        }
        static void Capture(SaveToolCanvas ui,string name,int width=1920,int height=1080,float animationTime=1)
        {
            var canvas=ui.GetComponent<Canvas>();var camera=Camera.main;var texture=new RenderTexture(width,height,24);
            var oldMode=canvas.renderMode;var oldCamera=canvas.worldCamera;var oldTarget=camera.targetTexture;
            camera.targetTexture=texture;canvas.renderMode=RenderMode.ScreenSpaceCamera;canvas.worldCamera=camera;canvas.planeDistance=1;
            foreach(var motion in ui.GetComponentsInChildren<PreviewTrophyMotion>())motion.RenderAt(animationTime);
            Canvas.ForceUpdateCanvases();camera.Render();
            var oldActive=RenderTexture.active;RenderTexture.active=texture;var image=new Texture2D(width,height,TextureFormat.RGB24,false);image.ReadPixels(new Rect(0,0,width,height),0,0);image.Apply();
            Directory.CreateDirectory("Artifacts/UnityPreview");File.WriteAllBytes("Artifacts/UnityPreview/"+name+".png",image.EncodeToPNG());
            RenderTexture.active=oldActive;camera.targetTexture=oldTarget;canvas.renderMode=oldMode;canvas.worldCamera=oldCamera;
            UnityEngine.Object.DestroyImmediate(image);texture.Release();UnityEngine.Object.DestroyImmediate(texture);
        }
    }
}

