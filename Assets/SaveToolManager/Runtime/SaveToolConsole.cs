using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SaveToolManager.Platform;
using UnityEngine;
using UnityEngine.EventSystems;

namespace SaveToolManager
{
    public sealed partial class SaveToolCanvas
    {
        bool consoleData,loading,launchPending,consoleSavesComplete;
        int consoleUser=-1,artGeneration,loadGeneration;
        float nextUserCheck,nextNameCheck;
        string consoleStatus="",consoleLanguage;
        string consoleUserName="";
        Platform.ConsoleAccount consoleAccount;
        ProfileActivation AccountState {get{return activationBlocked?ProfileActivation.Unknown:consoleData?(consoleAccount==null?ProfileActivation.Unknown:consoleAccount.State):previewActivation;}}
        void RefreshAccount()
        {
            if(!consoleData)return;
            string error;consoleAccount=Platform.ConsoleAccountActivation.Read(consoleUser,out error);
            if(consoleAccount==null)Debug.LogWarning("[STM] Activation read: "+error);
            else if(string.IsNullOrWhiteSpace(consoleUserName))consoleUserName=consoleAccount.name;
        }
        Texture2D consoleAvatar;
        CancellationTokenSource consoleCancellation;
        readonly ConsoleWorkQueue consoleWork=new ConsoleWorkQueue();
        void Awake()
        {
            PreviewGlyph.Preload(uiIcons);
            SaveToolLanguage.Initialize();
#if UNITY_PS5 && !UNITY_EDITOR
            consoleData=true;ReloadConsole();
#else
            Build();
#endif
        }
        void OnDestroy(){StopReleaseCheck();backupCancellation?.Cancel();DisposeMenu();loadGeneration++;artGeneration++;consoleCancellation?.Cancel();consoleCancellation?.Dispose();ReleaseConsoleArt();}
        void OnApplicationQuit(){StopReleaseCheck();TraceExit("managed-quit");backupCancellation?.Cancel();consoleCancellation?.Cancel();}
        void CheckConsoleUser()
        {
            if(!consoleData||loading||exitPending||activationBusy||Time.unscaledTime<nextUserCheck)return;
            nextUserCheck=Time.unscaledTime+2;
            SaveToolLanguage.Initialize();
            if(consoleUser!=ConsolePlatform.ActiveUser()||consoleLanguage!=SaveToolLanguage.Language)ReloadConsole();
            else if(string.IsNullOrWhiteSpace(consoleUserName)&&Time.unscaledTime>=nextNameCheck){
                nextNameCheck=Time.unscaledTime+15;consoleUserName=ConsolePlatform.UserName(consoleUser);
                if(!string.IsNullOrWhiteSpace(consoleUserName)){
                    foreach(var text in GetComponentsInChildren<UnityEngine.UI.Text>())
                        if(text.name=="Profile"||text.name=="Menu profile")text.text=consoleUserName;
                    RefreshHeaderActivation();
                }
            }
        }
        async void ReloadConsole()
        {
            if(loading||exitPending)return;
            ClearSaveSelection();
            notificationMessage=null;DrawNotification();
            int generation=++loadGeneration;artGeneration++;loading=true;launchPending=false;
            consoleCancellation?.Cancel();consoleCancellation?.Dispose();consoleCancellation=new CancellationTokenSource();var cancel=consoleCancellation.Token;
            activationMessage=null;consoleAccount=null;consoleUser=ConsolePlatform.ActiveUser();consoleLanguage=SaveToolLanguage.Language;
            consoleUserName=ConsolePlatform.UserName(consoleUser,false);
            ReleaseConsoleArt();games=new PreviewGame[0];visibleGames.Clear();screen=PreviewScreen.Library;selected=page=section=0;query="";
            consoleStatus="Lendo dados do console…";DrawConsoleState();
            try{
                bool access=await ConsolePlatform.Access(cancel);
                cancel.ThrowIfCancellationRequested();
                if(!access)throw new InvalidOperationException("system_access_unavailable");
                RefreshAccount();
                if(string.IsNullOrEmpty(consoleUserName))consoleUserName=ConsolePlatform.UserName(consoleUser);
                await LoadProfileAvatar(cancel);
                var snapshot=await consoleWork.Run(()=>{ConsoleBackup.RecoverPs4Restores("/",consoleUser,ConsoleBackup.ReplaceSave,cancel);ConsoleTrophyRestore.Recover("/",consoleUser,ConsoleBackup.ReplaceSave,()=>cancel.ThrowIfCancellationRequested());return ConsoleCatalog.Read("/",consoleUser,consoleLanguage,cancel);},cancel);
                var backupVolumes=ConsoleBackup.Devices();
                snapshot.games=await consoleWork.Run(()=>ConsoleBackup.AttachInventory("/",consoleUser,snapshot.games,backupVolumes,cancel),cancel);
                cancel.ThrowIfCancellationRequested();if(this==null||exitPending||generation!=loadGeneration)return;
                if(!snapshot.available)throw new InvalidOperationException(snapshot.error??"storage_unavailable");
                games=snapshot.games;consoleSavesComplete=snapshot.saves!=null&&snapshot.saves.complete;covers=new Texture2D[games.Length];backgrounds=new Texture2D[games.Length];
                Debug.Log("[STM] saves slots="+games.Sum(g=>g.saveCount)+" external="+games.Sum(g=>g.externalCount)+" uninstalled_sources="+games.Count(g=>g.importOnly)+" complete="+consoleSavesComplete+" rejected="+snapshot.saves?.rejected+" status="+(snapshot.saves?.error??"ok"));
                consoleStatus=games.Length==0?"Nenhum título PS5 encontrado.":snapshot.metadataFailures>0||snapshot.error!=null?"Leitura parcial · alguns dados indisponíveis":"Dados locais do console";
                if(consoleUser<=0)consoleStatus="Usuário ativo indisponível · progresso não verificado";
                if(!ConsolePlatform.StorageReady)consoleStatus+=" · Pasta do aplicativo indisponível";
                Debug.Log("[STM] catalog titles="+games.Length+" trophy_errors="+snapshot.metadataFailures+" progress_unknown="+snapshot.progressUnknown+" status="+(snapshot.error??"ok"));
            }catch(OperationCanceledException){return;}
            catch(Exception e){consoleStatus="Não foi possível ler o console. Verifique o serviço de acesso e tente novamente.";Debug.LogWarning("[STM] catalog failed: "+e.Message);}
            finally{if(this!=null&&generation==loadGeneration)loading=false;}
            if(this==null||exitPending||generation!=loadGeneration)return;
            if(games.Length==0)DrawConsoleState();else Draw();
        }
        void DrawConsoleState()
        {
            DisposeMenu();
            confirming=false;modal=null;Clear((RectTransform)transform);controls.Clear();
            root=Box((RectTransform)transform,"Console state",0,0,1920,1080);root.anchorMin=root.anchorMax=root.pivot=new Vector2(.5f,.5f);root.anchoredPosition=Vector2.zero;
            Surface(root,"Background",0,0,1920,1080,Ink,0);
            if(loading){
                Picture(root,"Loading artwork",360,340,1200,400,loadingArtwork);
                if(EventSystem.current!=null){EventSystem.current.SetSelectedGameObject(null);EventSystem.current.sendNavigationEvents=false;}
                return;
            }
            Label(root,"Brand","SAVE TOOL MANAGER",84,44,1752,45,24);
            Label(root,"Title","Biblioteca do PS5",84,240,1752,80,48);
            Label(root,"State",consoleStatus,84,350,1500,110,24,Muted);
            if(!loading){Button(root,"reload","Atualizar biblioteca",84,510,270,43,ReloadConsole,true);Focus("reload");}
            if(EventSystem.current!=null)EventSystem.current.sendNavigationEvents=false;
        }
#if UNITY_EDITOR
        public void PreviewLoadingScreen()
        {
            bool previous=loading;loading=true;DrawConsoleState();loading=previous;
        }
#endif
        void LaunchSelected()
        {
            if(Game.importOnly)return;
            if(!consoleData){VisualOnly("Iniciar "+(Game.type=="homebrew"?"homebrew":"jogo"));return;}
            if(launchPending)return;
            string error=ConsolePlatform.Launch(Game.id,consoleUser);
            launchPending=error==null;
            if(launchPending)StopReleaseCheck();
            status.text=SaveToolLanguage.Text(error==null?"Iniciando aplicativo…":"Falha ao iniciar: {0}",error);
            Debug.Log("[STM] launch "+Game.id+" "+(error??"accepted"));
        }
        void ReleaseConsoleArt()
        {
            if(!consoleData)return;
            // Only textures created by this loader are owned here; never destroy imported fixture art.
            foreach(var texture in ownedArt)if(texture!=null)Destroy(texture);
            ownedArt.Clear();
            if(consoleAvatar!=null){Destroy(consoleAvatar);consoleAvatar=null;}
        }
        async Task LoadProfileAvatar(CancellationToken cancel)
        {
            if(consoleUser<=0)return;
            try{
                byte[] bytes=await consoleWork.Run(()=>SaveToolProfile.Avatar("/",consoleUser),cancel);
                cancel.ThrowIfCancellationRequested();if(this==null||bytes==null)return;
                Texture2D texture;
                if(bytes.Length>4&&bytes[0]=='D'&&bytes[1]=='D'){
                    int width,height;var pixels=SaveToolProfile.DecodeDds(bytes,out width,out height);
                    texture=new Texture2D(width,height,TextureFormat.RGBA32,false);texture.LoadRawTextureData(pixels);texture.Apply(false,true);
                }else{
                    if(bytes.Length<24||bytes[0]!=137||bytes[1]!=80)return;
                    uint w=0,h=0;for(int i=0;i<4;i++){w=w<<8|bytes[16+i];h=h<<8|bytes[20+i];}if(w==0||h==0||w>512||h>512)return;
                    texture=new Texture2D(2,2,TextureFormat.RGBA32,false);if(!texture.LoadImage(bytes,true)){Destroy(texture);return;}
                }
                texture.name="Active profile avatar";texture.filterMode=FilterMode.Bilinear;texture.wrapMode=TextureWrapMode.Clamp;consoleAvatar=texture;
            }catch(OperationCanceledException){throw;}catch(Exception e){Debug.LogWarning("[STM] Avatar: "+e.GetType().Name);}
        }
        readonly System.Collections.Generic.List<Texture2D> ownedArt=new System.Collections.Generic.List<Texture2D>();
        async void QueueConsoleArt()
        {
            if(!consoleData||loading||exitPending||games.Length==0||confirming)return;
            int generation=++artGeneration;
            if(screen==PreviewScreen.Library&&visibleGames.Count==0)return;
            var indexes=(screen==PreviewScreen.Library?visibleGames.Skip(page*PageSize).Take(PageSize):new[]{selected}).Append(selected).Distinct().ToArray();
            // Keep only the visible covers and selected backdrop in decoded memory.
            for(int i=0;i<games.Length;i++){
                if(!indexes.Contains(i)&&covers[i]!=null){ownedArt.Remove(covers[i]);Destroy(covers[i]);covers[i]=null;}
                if(i!=selected&&backgrounds[i]!=null){ownedArt.Remove(backgrounds[i]);Destroy(backgrounds[i]);backgrounds[i]=null;}
            }
            foreach(int index in indexes){
                if(covers[index]==null&&games[index].coverPath!=null){
                    var texture=await LoadConsoleImage(games[index].coverPath,generation);
                    if(this==null||exitPending||generation!=artGeneration){if(texture!=null)Destroy(texture);return;}
                    covers[index]=texture;if(texture!=null)ownedArt.Add(texture);
                }
            }
            int hero=selected;
            if(backgrounds[hero]==null&&games[hero].backgroundPath!=null){
                var texture=await LoadConsoleImage(games[hero].backgroundPath,generation);
                if(this==null||exitPending||generation!=artGeneration){if(texture!=null)Destroy(texture);return;}
                backgrounds[hero]=texture;if(texture!=null)ownedArt.Add(texture);
            }
            if(this==null||exitPending||generation!=artGeneration)return;
            // Update existing graphics; loading art never steals navigation focus or scroll.
            foreach(var pic in root.GetComponentsInChildren<UnityEngine.UI.RawImage>()){
                if(pic.name=="Scenery")pic.texture=backgrounds[selected];
                else if(pic.name=="Full cover")pic.texture=covers[selected];
                else if(pic.name=="Cover"){
                    var control=pic.GetComponentInParent<PreviewControl>();int index;
                    if(control!=null&&int.TryParse(control.key.Replace("game-",""),out index))pic.texture=covers[index];
                }
                else continue;
                if(pic.texture!=null){pic.color=Color.white;FitConsolePicture(pic);}
            }
        }
        static void FitConsolePicture(UnityEngine.UI.RawImage pic)
        {
            if(pic.texture==null)return;
            if(pic.name=="Scenery"){
                float a=(float)pic.texture.width/pic.texture.height,b=1920f/1080f;
                pic.uvRect=a>b?new Rect((1-b/a)/2,0,b/a,1):new Rect(0,(1-a/b)/2,1,a/b);
            }else if(pic.name=="Cover")FitLibraryCover(pic);
            else if(pic.name=="Full cover"){
                var area=((RectTransform)pic.transform.parent).rect;float fit=Mathf.Min(area.width/pic.texture.width,area.height/pic.texture.height);
                var size=new Vector2(pic.texture.width*fit,pic.texture.height*fit);
                pic.rectTransform.sizeDelta=size;pic.rectTransform.anchoredPosition=new Vector2((area.width-size.x)/2,-(area.height-size.y)/2);
            }
        }
        static void FitLibraryCover(UnityEngine.UI.RawImage pic)
        {
            if(pic.texture==null)return;
            // Spectrum library: fixed 4:5 frame, centered cover fill without stretching.
            // Use the same UV fit for imported previews and asynchronously loaded console art.
            var size=pic.rectTransform.rect.size;
            float ratio=size.x/size.y/((float)pic.texture.width/pic.texture.height);
            pic.uvRect=ratio<1?new Rect((1-ratio)/2,0,ratio,1):new Rect(0,(1-1/ratio)/2,1,1/ratio);
        }
        async Task<Texture2D> LoadConsoleImage(string path,int generation)
        {
            try{
                byte[] bytes=await consoleWork.Run(()=>SaveToolInstalledReader.ReadImage(path),consoleCancellation?.Token??CancellationToken.None);
                if(this==null||exitPending||generation!=artGeneration)return null;
                // Validate decoded dimensions before Unity allocates a texture.
                if(bytes.Length<24||bytes[0]!=137||bytes[1]!=80||bytes[2]!=78||bytes[3]!=71)return null;
                uint w=0,h=0;for(int i=0;i<4;i++){w=w<<8|bytes[16+i];h=h<<8|bytes[20+i];}
                if(w==0||h==0||w>4096||h>4096||(ulong)w*h>8388608)return null;
                var texture=new Texture2D(2,2,TextureFormat.RGBA32,false);texture.name="Console artwork";
                if(!texture.LoadImage(bytes,true)){Destroy(texture);return null;}return texture;
            }catch(Exception e){Debug.LogWarning("[STM] artwork: "+e.GetType().Name);return null;}
        }
    }
}
