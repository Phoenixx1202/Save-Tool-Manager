using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;

namespace SaveToolManager
{
    public enum ProfileActivation { Unknown, Active, Inactive }
    public sealed partial class SaveToolCanvas
    {
        public Shader menuBlurShader;
        public ProfileActivation previewActivation=ProfileActivation.Active;
        public KeyCode menuKey=KeyCode.JoystickButton7;
        RectTransform menuRoot,menuPortrait;
        CanvasGroup menuCopy;
        RawImage menuBackdrop,headerAvatar;
        PreviewRounded menuVeil;
        RenderTexture menuSource,menuFrost;
        Material menuBlur;
        Rect menuFrom,menuAt;
        float menuStarted,menuFade,menuText,menuReturnFade,menuReturnText,menuElapsed;
        bool menuReturning,menuReady,exitConfirmation,exitPending,exitConfirmQueued;
        bool activationConfirmation,activationBusy,activationBlocked;
        string activationMessage;
        Platform.ConsoleAccount activationExpected;
        public bool ActivationConfirmationVisible {get{return MenuVisible&&activationConfirmation;}}
        Text exitMessage;
        public bool ExitConfirmationVisible {get{return MenuVisible&&exitConfirmation;}}
        public bool ExitPending {get{return exitPending;}}
#if UNITY_EDITOR
        public System.Func<string> exitOverrideForTests;
        public System.Func<string> activationOverrideForTests;
#endif
        string menuReturnFocus;
        public bool MenuVisible {get{return menuRoot!=null;}}
        string ProfileName {get{return consoleData?(string.IsNullOrWhiteSpace(consoleUserName)?SaveToolLanguage.Text("Usuário ativo"):consoleUserName):SaveToolLanguage.Text("Jogador");}}
        static readonly Rect ProfileHome=new Rect(1556,33,44,44),ProfileCenter=new Rect(872,274,176,176);

        void ActivationBadge(RectTransform parent,float x,float y,float width,ProfileActivation state,bool prominent=false,bool compact=false)
        {
            Color tint=state==ProfileActivation.Active?new Color(.35f,.83f,.60f):state==ProfileActivation.Inactive?new Color(.79f,.58f,.35f):Muted;
            float height=compact?20:prominent?36:23,dot=compact?6:prominent?8:7,gap=compact?6:prominent?10:7;
            var badge=(RectTransform)Surface(parent,"Account activation",x,y,width,height,new Color(tint.r,tint.g,tint.b,prominent?.12f:.08f),height/2,1).transform;
            var label=Label(badge,"Activation state",state==ProfileActivation.Active?"Ativo":state==ProfileActivation.Inactive?"Inativo":"Não verificado",0,0,width,height,compact?11:prominent?16:12,tint);
            if(compact){width=label.preferredWidth+2+dot+gap+20;badge.sizeDelta=new Vector2(width,height);}
            float textWidth=Mathf.Min(label.preferredWidth+2,width-dot-gap-20),left=(width-dot-gap-textWidth)/2;
            Surface(badge,"Activation dot",left,(height-dot)/2,dot,dot,tint,dot/2);
            label.rectTransform.anchoredPosition=new Vector2(left+dot+gap,0);label.rectTransform.sizeDelta=new Vector2(textWidth,height);
        }
        void DrawProfile()
        {
            headerAvatar=Picture(root,"Profile avatar",ProfileHome.x,ProfileHome.y,ProfileHome.width,ProfileHome.height,consoleData?consoleAvatar:avatar);
            var name=Label(root,"Profile",ProfileName,1616,42.5f,220,25,16,localize:false);
            name.supportRichText=false;name.resizeTextForBestFit=true;name.resizeTextMinSize=12;name.resizeTextMaxSize=16;
            RefreshHeaderActivation();
        }
        void MenuCommand()
        {
            var b=Button(root,"menu-command","",695,1010,145,42,OpenMenu,false,"footer");b.hintOnly=true;
            b.baseColor=b.surface.color=Color.clear;b.surface.borderWidth=0;
            var p=(RectTransform)b.transform;
            Surface(p,"Options outline",3,7,25,28,Color.clear,9,1);
            for(int i=0;i<3;i++)Surface(p,"Options line",10,15+i*5,11,1.5f,Muted,.75f);
            Label(p,"Label","Menu",39,0,102,42,17,Muted);
        }
        public void OpenMenu()
        {
            if(MenuVisible||screen!=PreviewScreen.Library||confirming||SortMenuOpen||search!=null&&search.isFocused)return;
            RefreshAccount();RefreshHeaderActivation();
            var current=EventSystem.current.currentSelectedGameObject;
            menuReturnFocus=current==null?DefaultFocus():current.name;
            if(headerAvatar!=null)headerAvatar.gameObject.SetActive(false);
            CaptureMenuBackdrop();
            menuRoot=Box((RectTransform)transform,"Menu panel",0,0,1920,1080);
            menuRoot.anchorMin=menuRoot.anchorMax=menuRoot.pivot=new Vector2(.5f,.5f);menuRoot.anchoredPosition=Vector2.zero;
            menuBackdrop=Picture(menuRoot,"Menu backdrop",0,0,1920,1080,menuFrost,false);
            menuVeil=Surface(menuRoot,"Menu veil",0,0,1920,1080,Color.clear,0);menuVeil.raycastTarget=true;
            var portrait=Picture(menuRoot,"Profile avatar",0,0,176,176,consoleData?consoleAvatar:avatar);
            menuPortrait=(RectTransform)portrait.transform.parent;
            var copy=Box(menuRoot,"Menu content",0,0,1920,1080);menuCopy=copy.gameObject.AddComponent<CanvasGroup>();
            DrawMenuContent(false);
            pageGroup.interactable=pageGroup.blocksRaycasts=false;
            EventSystem.current.SetSelectedGameObject(null);pendingFocus=null;
            menuFrom=menuAt=ProfileHome;menuReturning=false;menuStarted=Time.unscaledTime;RenderMenuAt(0);
        }
        void DrawMenuContent(bool confirmExit)
        {
            exitConfirmQueued=false;activationConfirmation=false;exitConfirmation=confirmExit;var copy=(RectTransform)menuCopy.transform;Clear(copy);
            Label(copy,"Menu heading",confirmExit?"Sair?":"Status do Usuário",160,475,1600,confirmExit?92:60,confirmExit?72:44,White,TextAnchor.MiddleCenter);
            if(confirmExit){
                exitMessage=Label(copy,"Exit message","Voltar à tela inicial do PS5.",360,587,1200,74,23,Muted,TextAnchor.MiddleCenter);
                MenuHint(copy,"exit-confirm","Sair",cross,776,721,ConfirmMenu);
                MenuHint(copy,"menu-back","Voltar",circle,988,721,CloseMenu);
            }else{
            Label(copy,"Homebrew version","v"+SaveToolReleases.DisplayVersion(Application.version),1596,1015,240,28,16,Muted,TextAnchor.MiddleRight,false);
            DrawReleaseStatus(copy);
            var name=Label(copy,"Menu profile",ProfileName,460,540,1000,40,26,White,TextAnchor.MiddleCenter,false);name.supportRichText=false;
            Surface(copy,"Account status panel",640,600,640,246,new Color(.12f,.18f,.23f,.25f),24,1);
            ActivationBadge(copy,872,622,176,activationBlocked?ProfileActivation.Unknown:AccountState,true);
            Rule(copy,840,680,240);
                if(AccountState==ProfileActivation.Inactive&&!activationBlocked){
                    Button(copy,"account-activate","Ativar usuário",810,774,300,48,BeginActivation,true,"menu");
                    MenuHint(copy,"activation-confirm","Confirmar",cross,776,904,ConfirmMenu);
                    MenuHint(copy,"menu-back","Voltar",circle,988,904,CloseMenu);
                }else{
                MenuHint(copy,"menu-back","Voltar",circle,882,904,CloseMenu);
                }
                string message=activationMessage??(AccountState==ProfileActivation.Active?"Este usuário já está ativado.":AccountState==ProfileActivation.Unknown?"Não foi possível verificar a ativação deste usuário.":"Ativação offline da conta neste console.");
                bool canActivate=AccountState==ProfileActivation.Inactive&&!activationBlocked;
                Label(copy,"Activation message",message,670,canActivate?694:702,580,canActivate?64:120,21,Muted,TextAnchor.MiddleCenter);
            }
            EventSystem.current.SetSelectedGameObject(null);
        }
        void MenuHint(RectTransform parent,string key,string text,Texture icon,float x,float y,System.Action action)
        {
            var hint=Button(parent,key,"",x,y,156,42,action,false,"menu");hint.hintOnly=true;hint.baseColor=hint.surface.color=Color.clear;hint.surface.borderWidth=0;
            var label=Label((RectTransform)hint.transform,"Label",text,0,0,112,42,17,Muted);
            float textWidth=Mathf.Min(label.preferredWidth+2,112),left=(156-39-textWidth)/2;
            Surface((RectTransform)hint.transform,"Controller ring",left,6,30,30,Color.clear,15,1);
            Picture((RectTransform)hint.transform,"Control",left+5,11,20,20,icon);
            label.rectTransform.anchoredPosition=new Vector2(left+39,0);label.rectTransform.sizeDelta=new Vector2(textWidth,42);
        }
        public void OpenExitConfirmation()
        {
            if(exitPending||menuReturning||backupBusy||loading||activationBusy)return;
            if(!MenuVisible)OpenMenu();
            if(MenuVisible)DrawMenuContent(true);
        }
        async void ConfirmMenu()
        {
            if(!MenuVisible||menuReturning||exitPending||activationBusy||backupBusy)return;
            if(!menuReady){
                // Once the confirmation is visible, retain X until the entrance finishes.
                // An opening input before the text appears must never confirm an exit.
                if(exitConfirmation&&menuElapsed>.28f)exitConfirmQueued=true;
                return;
            }
            exitConfirmQueued=false;
            if(!exitConfirmation){if(activationConfirmation)ConfirmActivation();else BeginActivation();return;}
            exitPending=true;
            StopReleaseCheck();
            exitMessage.text=SaveToolLanguage.Text("Saindo…");
            string error=null;
            TraceExit("requested",true);
            // Prevent new reads, cancel cooperative readers and drain even readers
            // that cannot interrupt a native call. Never force exit after a timeout.
            var drained=consoleWork.Stop();
            consoleCancellation?.Cancel();artGeneration++;
            TraceExit("reads-cancelled");
            if(await System.Threading.Tasks.Task.WhenAny(drained,System.Threading.Tasks.Task.Delay(10000))!=drained)error="exit_reads_pending";
            if(this==null)return;
            if(error==null){
                TraceExit("reads-drained");
                if(consoleData)try{PlayerPrefs.Save();}catch(System.Exception e){Debug.LogWarning("[STM] Exit preferences: "+e.GetType().Name);}
                TraceExit("system-service-request");
#if UNITY_EDITOR
            try{error=exitOverrideForTests!=null?exitOverrideForTests():Platform.ConsolePlatform.ExitToHome();}catch(System.Exception e){error=e.GetType().Name;}
#else
            try{error=Platform.ConsolePlatform.ExitToHome();}catch(System.Exception e){error=e.GetType().Name;}
#endif
            }
            if(error==null){
                TraceExit("system-service-returned-success");
                foreach(var control in controls)if(control!=null&&control.group=="menu")control.interactable=false;
                Debug.Log("[STM] Exit: SystemService accepted.");
            }else{
                TraceExit("refused-"+error);
                consoleWork.Resume();
                consoleCancellation?.Dispose();consoleCancellation=new System.Threading.CancellationTokenSource();
                exitPending=false;
                exitMessage.text=SaveToolLanguage.Text(error=="console_only"?"Prévia no Editor · o aplicativo não será encerrado.":"Não foi possível encerrar. Tente novamente ou volte.");
                Debug.LogWarning("[STM] Exit: "+error);
            }
        }
        void TraceExit(string stage,bool first=false)
        {
            if(!consoleData||!Platform.ConsolePlatform.StorageReady)return;
            try{
                string path=Platform.ConsoleStorage.DataDirectory+"/exit.log";
                if(System.IO.File.Exists(path)&&(System.IO.File.GetAttributes(path)&System.IO.FileAttributes.ReparsePoint)!=0)return;
                using(var file=new System.IO.FileStream(path,first?System.IO.FileMode.Create:System.IO.FileMode.Append,System.IO.FileAccess.Write,System.IO.FileShare.Read)){
                    var bytes=System.Text.Encoding.UTF8.GetBytes(System.DateTime.UtcNow.ToString("O")+" "+stage+" jobs="+consoleWork.Active+" inventory="+refreshingSaves+" backup="+backupBusy+"\n");
                    file.Write(bytes,0,bytes.Length);file.Flush(true);
                }
            }catch(System.Exception e){Debug.LogWarning("[STM] Exit trace: "+e.GetType().Name);}
        }
        public void CloseMenu()
        {
            if(!MenuVisible||menuReturning||exitPending||activationBusy)return;
            exitConfirmQueued=false;
            if(activationConfirmation){DrawMenuContent(false);return;}
            menuReturning=true;menuFrom=menuAt;menuReturnFade=menuFade;menuReturnText=menuText;menuStarted=Time.unscaledTime;
        }
        void RefreshHeaderActivation()
        {
            if(root==null)return;
            var profile=root.Find("Profile");if(profile==null)return;
            var name=profile.GetComponent<Text>();name.text=ProfileName;
            for(int i=root.childCount-1;i>=0;i--){var badge=root.GetChild(i);if(badge.name!="Account activation")continue;
                badge.gameObject.SetActive(false);if(Application.isPlaying)Destroy(badge.gameObject);else DestroyImmediate(badge.gameObject);}
            // Measure both labels so the badge follows the name in every language.
            ActivationBadge(root,0,45,148,AccountState,false,true);
            var status=(RectTransform)root.GetChild(root.childCount-1);
            float nameWidth=Mathf.Min(name.preferredWidth+2,220-status.rect.width-10);
            name.rectTransform.sizeDelta=new Vector2(nameWidth,25);
            status.anchoredPosition=new Vector2(1616+nameWidth+10,-45);
        }
        void BeginActivation()
        {
            if(!MenuVisible||!menuReady||menuReturning||exitPending||activationBusy||activationBlocked||activationConfirmation)return;
            RefreshAccount();RefreshHeaderActivation();
            if(AccountState!=ProfileActivation.Inactive){DrawMenuContent(false);return;}
            activationExpected=consoleAccount;activationConfirmation=true;var copy=(RectTransform)menuCopy.transform;Clear(copy);
            Label(copy,"Menu heading","Ativar usuário?",160,475,1600,92,64,White,TextAnchor.MiddleCenter);
            var name=Label(copy,"Activation profile",ProfileName,360,580,1200,42,24,White,TextAnchor.MiddleCenter,false);name.supportRichText=false;
            Label(copy,"Activation explanation","Ativar esta conta offline neste PS5. Após concluir, reinicie o console.",360,645,1200,90,23,Muted,TextAnchor.MiddleCenter);
            Button(copy,"activation-confirm","Ativar usuário",810,770,300,48,ConfirmMenu,true,"menu");
            MenuHint(copy,"activation-hint","Confirmar",cross,776,972,ConfirmMenu);
            MenuHint(copy,"menu-back","Voltar",circle,988,972,CloseMenu);
            EventSystem.current.SetSelectedGameObject(null);
        }
        void ConfirmActivation()
        {
            if(activationBusy||activationBlocked||!activationConfirmation)return;
            activationBusy=true;string error;
            try{
#if UNITY_EDITOR
                error=activationOverrideForTests!=null?activationOverrideForTests():Platform.ConsoleAccountActivation.Activate(activationExpected);
                if(error==null&&!consoleData)previewActivation=ProfileActivation.Active;
#else
                error=Platform.ConsoleAccountActivation.Activate(activationExpected);
#endif
            }catch(System.Exception e){error=e.GetType().Name;}
            finally{activationBusy=false;}
            RefreshAccount();
            if(error=="rollback_failed"){activationBlocked=true;consoleAccount=null;}
            activationMessage=error==null?"Usuário ativado. Reinicie o console para aplicar.":error=="console_only"?"Prévia no Editor · nenhuma conta será alterada.":error=="rollback_failed"?"A ativação não foi concluída e os dados originais não puderam ser restaurados. Consulte o backup em /data/SaveToolManager/activation.":"Não foi possível ativar. Os dados serão verificados antes de tentar novamente.";
            Debug.Log("[STM] Account activation: "+(error??"verified"));
            RefreshHeaderActivation();DrawMenuContent(false);
        }
        bool TickMenu()
        {
            bool queued=exitConfirmQueued;
            if(MenuVisible)RenderMenuAt(Time.unscaledTime-menuStarted);
            // Do not dispatch the same frame's X again after consuming the queued press.
            return queued&&!exitConfirmQueued;
        }
        public void RenderMenuAt(float elapsed)
        {
            if(!MenuVisible)return;
            menuElapsed=elapsed;
            float progress=Mathf.Clamp01(elapsed/(menuReturning?.54f:.76f));
            menuReady=!menuReturning&&progress>=1;
            float ease=menuReturning?PreviewTrophyMotion.Ease(progress,.36f,.08f,.25f,1):PreviewTrophyMotion.Ease(progress,.22f,.7f,.22f,1);
            var target=menuReturning?ProfileHome:ProfileCenter;
            menuAt=new Rect(Vector2.Lerp(menuFrom.position,target.position,ease),Vector2.Lerp(menuFrom.size,target.size,ease));
            float veil=PreviewTrophyMotion.Ease(progress,.25f,.1f,.25f,1);
            menuFade=menuReturning?menuReturnFade*(1-veil):veil;
            menuText=menuReturning?menuReturnText*(1-Mathf.Clamp01(elapsed/.18f)):PreviewTrophyMotion.Ease(Mathf.Clamp01((elapsed-.28f)/.46f),.25f,.1f,.25f,1);
            menuPortrait.anchoredPosition=new Vector2(menuAt.center.x-88,-(menuAt.center.y-88));
            // Scale a fixed circular mask, as Spectrum does, to keep the edge smooth.
            menuPortrait.pivot=new Vector2(.5f,.5f);menuPortrait.anchoredPosition=new Vector2(menuAt.center.x,-menuAt.center.y);menuPortrait.localScale=Vector3.one*(menuAt.width/176);
            menuVeil.color=new Color(.025f,.045f,.07f,.90f*menuFade);menuCopy.alpha=menuText;menuCopy.blocksRaycasts=!menuReturning;
            menuCopy.GetComponent<RectTransform>().anchoredPosition=new Vector2(0,-10*(1-menuText));
            if(menuSource!=null&&menuBlur!=null){
                var active=RenderTexture.active;
                var temp=RenderTexture.GetTemporary(menuFrost.width,menuFrost.height,0,RenderTextureFormat.ARGB32);
                try{menuBlur.SetVector("_Stride",new Vector4(16.67f*menuFade/1600,0,0,0));Graphics.Blit(menuSource,temp,menuBlur,1);
                    menuBlur.SetVector("_Stride",new Vector4(0,16.67f*menuFade/900,0,0));Graphics.Blit(temp,menuFrost,menuBlur,1);
                }finally{RenderTexture.active=active;RenderTexture.ReleaseTemporary(temp);}
                menuBackdrop.color=new Color(1,1,1,menuFade);
            }
            if(menuReturning&&progress>=1){string focus=menuReturnFocus;DisposeMenu();Focus(focus);}
            else if(menuReady&&exitConfirmQueued){exitConfirmQueued=false;ConfirmMenu();}
        }
        void CaptureMenuBackdrop()
        {
            var camera=Camera.main;var canvas=GetComponent<Canvas>();if(camera==null||menuBlurShader==null)return;
            var mode=canvas.renderMode;var worldCamera=canvas.worldCamera;var distance=canvas.planeDistance;var previous=camera.targetTexture;var active=RenderTexture.active;
            try{
                menuSource=new RenderTexture(960,540,24,RenderTextureFormat.ARGB32){filterMode=FilterMode.Bilinear,wrapMode=TextureWrapMode.Clamp};menuSource.Create();
                menuFrost=new RenderTexture(480,270,0,RenderTextureFormat.ARGB32){filterMode=FilterMode.Bilinear,wrapMode=TextureWrapMode.Clamp};menuFrost.Create();
                menuBlur=new Material(menuBlurShader);
                canvas.renderMode=RenderMode.ScreenSpaceCamera;canvas.worldCamera=camera;canvas.planeDistance=1;camera.targetTexture=menuSource;
                Canvas.ForceUpdateCanvases();camera.Render();
            }finally{camera.targetTexture=previous;canvas.renderMode=mode;canvas.worldCamera=worldCamera;canvas.planeDistance=distance;RenderTexture.active=active;}
        }
        void DisposeMenu()
        {
            if(menuRoot!=null){controls.RemoveAll(c=>c==null||c.transform.IsChildOf(menuRoot));menuRoot.gameObject.SetActive(false);if(Application.isPlaying)Destroy(menuRoot.gameObject);else DestroyImmediate(menuRoot.gameObject);menuRoot=null;}
            if(headerAvatar!=null)headerAvatar.gameObject.SetActive(true);
            if(pageGroup!=null)pageGroup.interactable=pageGroup.blocksRaycasts=true;
            if(menuBackdrop!=null)menuBackdrop.texture=null;
            foreach(var target in new[]{menuSource,menuFrost})if(target!=null){if(RenderTexture.active==target)RenderTexture.active=null;target.Release();if(Application.isPlaying)Destroy(target);else DestroyImmediate(target);}
            if(menuBlur!=null){if(Application.isPlaying)Destroy(menuBlur);else DestroyImmediate(menuBlur);}
            menuSource=menuFrost=null;menuBlur=null;menuReturning=menuReady=exitConfirmation=exitPending=exitConfirmQueued=activationConfirmation=false;
        }
    }
}

