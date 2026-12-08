using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;

namespace SaveToolManager
{
    // Missing metadata stays Unknown; neither the application type nor a zero count proves support.
    public enum PreviewFeatureSupport { Unknown=0, Supported=1, Unsupported=2 }
    [Serializable] public class PreviewGame
    {
        public string slug, title, id, platform, description, version, storage, lastPlayed, type;
        public long bytes;
        public long playedSeconds=-1;public bool playtimeFromSessions;
        public int total, earned, hours, saveCount;
        public int backupCount,externalCount;
        public bool importOnly; // Save sources without an installed application.
        public bool progressKnown;
        public PreviewFeatureSupport trophySupport, saveSupport;
        public string coverPath,backgroundPath,trophyError,installationPath;
        public Platform.ConsoleTrophy[] trophies;
        public PreviewSlot[] saveSlots;
        public bool savesScanned;
        public long saveBytes;
        public bool HasTrophies { get { return trophySupport==PreviewFeatureSupport.Supported; } }
        public bool HasSaves { get { return saveSupport==PreviewFeatureSupport.Supported; } }
    }
    [Serializable] public class PreviewCatalog { public string mode; public PreviewGame[] games; }
    public enum PreviewScreen { Library, Installed, Trophies, Saves, Backup, Restore, TrophyBackup, TrophyRestore }
    public sealed class PreviewSlot
    {
        public int number; public string name, kind, updated; public int megabytes=16;
        public string directoryName,saveTitleId,imagePath,detail;
        public long bytes=-1;public int owner;public bool metadataKnown;
        public bool backupOnly,externalOnly;
        public string Label { get { return directoryName=="sce_sdmemory"?"Dados do jogo":string.IsNullOrEmpty(directoryName)?"Slot "+number.ToString("00"):directoryName; } }
    }
    public sealed class PreviewBackup
    {
        public string name, source, created; public PreviewSlot contents;
        public string directory,manifestHash; public int deviceIndex; public long deviceIdentity;
        public bool recoveryMetadataAvailable,apolloZip,imported,importApplied,importStatusKnown;
        public bool shareZip;
        public string shareSlot,shareManifestHash;
        public bool ReadyToRestore=>imported&&importStatusKnown&&!importApplied&&!IsExternal;
        public string externalPath,externalStamp,externalKeyPath,externalKeyStamp;
        public string gameTitleId,sourceProfile;
        public int sourceUser;
        public bool IsExternal=>!string.IsNullOrEmpty(externalPath);
    }

    // The Editor uses fixtures. The PS5 player loads the local console catalog.
    public sealed partial class SaveToolCanvas : MonoBehaviour
    {
        public Font font;
        public Material roundedMaterial;
        public TextAsset catalog;
        public Texture2D[] covers, backgrounds;
        public Texture2D shade, detailShade, avatar, cross, circle, triangle, square;
        public Texture2D[] uiIcons;
        public Texture2D loadingArtwork;
        public const int PageSize=8;
        [Header("Legacy controller mapping (configurable per platform)")]
        public KeyCode confirmKey=KeyCode.JoystickButton0, backKey=KeyCode.JoystickButton1;
        [UnityEngine.Serialization.FormerlySerializedAs("savesKey")]
        public KeyCode sortKey=KeyCode.JoystickButton2;
        public KeyCode searchKey=KeyCode.JoystickButton3;
        public KeyCode leftShoulder=KeyCode.JoystickButton4, rightShoulder=KeyCode.JoystickButton5;
        public KeyCode leftTrigger=KeyCode.JoystickButton6, rightTrigger=KeyCode.JoystickButton7;
        PreviewGame[] games;
        PreviewScreen screen;
        int section, selected, page, slotIndex, backupIndex, deviceIndex, filter, sort, saveAction;
        string query="";
        bool reveal, confirming;
        RectTransform root, side, listContent, modal;
        ScrollRect listScroll;
        CanvasGroup pageGroup;
        RawImage scenery;
        Text heroTitle, heroMeta, heroDescription, heroProgress, heroSaves, status;
        PreviewRounded heroFill, heroTrack;
        InputField search;
        readonly List<PreviewControl> controls=new List<PreviewControl>();
        readonly List<int> visibleGames=new List<int>();
        PreviewSlot[] slots;
        PreviewBackup[] backups;
        float nextMove, suppressInputUntil; int heldDirection;
        static readonly Color Ink=new Color(.04f,.065f,.10f), White=new Color(.94f,.96f,.98f);
        static readonly Color Muted=new Color(.65f,.72f,.78f), Accent=new Color(.73f,.90f,.93f);
        static readonly Color PanelColor=new Color(.13f,.19f,.25f,.36f), Pale=new Color(.92f,.95f,.97f);
        static readonly string[] Sections={"Instalados","Troféus","Saves"};
        PreviewGame Game { get { return games[selected]; } }
        PreviewSlot Slot { get { return slots[slotIndex]; } }
        public PreviewScreen CurrentScreen { get { return screen; } }
        public bool ConfirmationVisible { get { return confirming; } }
        public int SelectedSlotNumber { get { return slots==null||slots.Length==0?0:Slot.number; } }
        public int SlotCount { get { return slots==null?0:slots.Length; } }

        public void Build()
        {
            PreviewGlyph.Preload(uiIcons);
            if(consoleData)return;
            if(catalog==null||font==null)return;
            games=JsonUtility.FromJson<PreviewCatalog>(catalog.text).games;
            if(games==null||games.Length==0)return;
            foreach(var game in games)game.trophies=null; // JsonUtility may materialize absent fixture arrays as empty arrays.
            selected=Mathf.Clamp(selected,0,games.Length-1);
            if(EventSystem.current!=null)EventSystem.current.sendNavigationEvents=false;
            Draw();
        }
        void Clear(RectTransform parent)
        {
            controls.RemoveAll(c=>c==null||c.transform.IsChildOf(parent));
            for(int i=parent.childCount-1;i>=0;i--){var o=parent.GetChild(i).gameObject;o.SetActive(false);if(Application.isPlaying)Destroy(o);else DestroyImmediate(o);}
        }
        void Draw(string focus=null)
        {
            pendingFocus=null;
            DisposeMenu();
            if(consoleData&&(games==null||games.Length==0)){DrawConsoleState();return;}
            confirming=false; modal=null; search=null; listScroll=null; listContent=null; side=null;
            Clear((RectTransform)transform);controls.Clear();
            root=Box((RectTransform)transform,"Main Interface",0,0,1920,1080);
            root.anchorMin=root.anchorMax=root.pivot=new Vector2(.5f,.5f);root.anchoredPosition=Vector2.zero;
            pageGroup=root.gameObject.AddComponent<CanvasGroup>();
            scenery=Picture(root,"Scenery",0,0,1920,1080,backgrounds[selected],false);
            Picture(root,"Scenery shade",0,0,1920,1080,screen==PreviewScreen.Library?shade:detailShade,false);
            if(screen==PreviewScreen.Library)DrawLibrary();
            else { DrawShell(); switch(screen){case PreviewScreen.Installed:DrawInstallation();break;case PreviewScreen.Trophies:DrawTrophies();break;case PreviewScreen.Saves:DrawSaves();break;case PreviewScreen.Backup:case PreviewScreen.TrophyBackup:DrawBackup();break;case PreviewScreen.Restore:DrawRestore();break;case PreviewScreen.TrophyRestore:DrawTrophyRestore();break;} }
            Focus(focus??DefaultFocus());
            QueueConsoleArt();
            DrawNotification();
        }
        string DefaultFocus()
        {
            if(screen==PreviewScreen.Library)return visibleGames.Count>0?"game-"+selected:"search";
            if(screen==PreviewScreen.Installed)return "launch";
            if(screen==PreviewScreen.Trophies)return Game.HasTrophies?"filter-"+filter:"back";
            if(screen==PreviewScreen.Saves)return slots.Length>0?"slot-"+slotIndex:"back";
            if(screen==PreviewScreen.TrophyRestore)return "trophy-package-"+trophyPackageIndex;
            if(screen==PreviewScreen.Restore)return "backup-"+backupIndex;
            return "device-"+deviceIndex;
        }
        void Focus(string key)
        {
            if(MenuVisible)return;
            if(EventSystem.current!=null&&EventSystem.current.alreadySelecting){pendingFocus=key;return;}
            var c=controls.Find(b=>b!=null&&!b.hintOnly&&b.key==key&&b.IsInteractable());
            if(c==null)c=controls.Find(b=>b!=null&&!b.hintOnly&&b.group=="rows"&&b.IsInteractable());
            if(c==null)c=controls.Find(b=>b!=null&&!b.hintOnly&&b.IsInteractable());
            if(EventSystem.current!=null)EventSystem.current.SetSelectedGameObject(c==null?null:c.gameObject);
        }
        public void ActivatePreviewControl(string key)
        {
            if(MenuVisible&&key!="menu-back"&&key!="account-activate"&&key!="activation-confirm"&&key!="activation-hint"&&key!="exit-confirm")return;
            var control=controls.Find(c=>c!=null&&c.key==key);
            if(control==null||!control.IsInteractable())throw new InvalidOperationException("Unavailable control: "+key);
            if(confirming&&!control.transform.IsChildOf(modal))return;
            if(control.focused!=null)control.focused();
            control.onClick.Invoke();
        }
        public string SlotSnapshot()
        {
            return slots==null?"":string.Join("|",slots.Select(s=>s.Label+":"+s.name+":"+s.updated+":"+s.kind+":"+s.megabytes));
        }
        void VisualOnly(string action){status.text=SaveToolLanguage.Text(action+" · prévia visual, operação não implementada.");}
        void SeedSlots()
        {
            if(consoleData){slots=Game.saveSlots??new PreviewSlot[0];slotIndex=0;return;}
            slots=Enumerable.Range(0,Game.HasSaves?Mathf.Max(0,Game.saveCount):0).Select(i=>new PreviewSlot{number=i+1,
                name=i==0?"Progresso principal":i==1?"Salvamento automático":i==2?"Novo jogo +":"Salvamento "+(i+1),
                kind=i==1?"Automático":"Manual",updated=i==0?"Hoje, 14:32":i==1?"Ontem, 21:10":"04/12/2026, 18:45"}).ToArray();
            slotIndex=0;
        }
        void SeedBackups()
        {
            if(consoleData){backups=new PreviewBackup[0];return;}
            string[] names={"Backup mais recente","Backup da jornada","Backup anterior","Backup de segurança"};
            string[] sources={"Console","USB 1","Console","USB 2"};
            string[] dates={"06/12/2026, 12:00","05/12/2026, 21:10","04/12/2026, 18:45","02/12/2026, 09:30"};
            backups=OperationSlots().SelectMany(slot=>Enumerable.Range(0,4).Select(i=>new PreviewBackup{name=names[i],source=sources[i],created=dates[i],contents=new PreviewSlot{number=slot.number,directoryName=slot.directoryName,saveTitleId=slot.saveTitleId,name=i==1?"Salvamento automático":slot.name,kind=i==1?"Automático":"Manual",updated=dates[i]}})).ToArray();
        }
        void OpenGame()
        {
            ClearSaveSelection();
            if(screen==PreviewScreen.Library&&visibleGames.Count==0)return;
            SeedSlots();filter=0;reveal=false;saveAction=slots.Length>0&&Slot.backupOnly?1:0;
            screen=section==0?PreviewScreen.Installed:section==1?PreviewScreen.Trophies:PreviewScreen.Saves;Draw();
        }
        void OpenBackup(){if(backupBusy||!Game.HasSaves||slots==null||slots.Length==0||OperationSlots().Any(s=>s.backupOnly))return;filter=0;deviceIndex=0;if(consoleData)ProbeBackupDevices();screen=PreviewScreen.Backup;Draw();}
        void OpenRestore(){if(backupBusy)return;checkedBackups.Clear();if(consoleData){OpenConsoleBackups();return;}if(!Game.HasSaves||slots==null||slots.Length==0)return;SeedBackups();filter=0;backupIndex=0;screen=PreviewScreen.Restore;Draw();}
        void SaveOperationUnavailable(){if(status!=null)status.text=SaveToolLanguage.Text("Restauração ainda não disponível.");}
        public void Back()
        {
            if(backupBusy){backupCancellation?.Cancel();return;}
            if(MenuVisible){CloseMenu();return;}
            if(SortMenuOpen){Draw(sortReturnFocus);return;}
            if(confirming){CloseConfirmation();return;}
            if(screen==PreviewScreen.TrophyRestore){filter=trophyReturnFilter;screen=PreviewScreen.Trophies;Draw("trophy-restore");return;}
            if(screen==PreviewScreen.TrophyBackup){filter=trophyReturnFilter;screen=PreviewScreen.Trophies;Draw("trophy-backup");return;}
            if(screen==PreviewScreen.Backup||screen==PreviewScreen.Restore){checkedBackups.Clear();screen=PreviewScreen.Saves;Draw();return;}
            if(screen!=PreviewScreen.Library){screen=PreviewScreen.Library;Draw();return;}
            if(query.Length>0){query="";page=0;Draw();}else OpenExitConfirmation();
        }
        RectTransform Box(RectTransform parent,string name,float x,float y,float w,float h)
        {
            var obj=new GameObject(name,typeof(RectTransform));obj.layer=gameObject.layer;var r=(RectTransform)obj.transform;r.SetParent(parent,false);
            r.anchorMin=r.anchorMax=r.pivot=new Vector2(0,1);r.anchoredPosition=new Vector2(x,-y);r.sizeDelta=new Vector2(w,h);return r;
        }
        PreviewRounded Surface(RectTransform p,string name,float x,float y,float w,float h,Color color,float radius=12,float border=0)
        {
            var s=Box(p,name,x,y,w,h).gameObject.AddComponent<PreviewRounded>();s.canvasRenderer.cullTransparentMesh=false;s.material=roundedMaterial;s.color=color;s.radius=radius;s.borderWidth=border;s.raycastTarget=false;return s;
        }
        Text Label(RectTransform p,string name,string value,float x,float y,float w,float h,int size=18,Color? color=null,TextAnchor align=TextAnchor.MiddleLeft,bool localize=true)
        {
            var t=Box(p,name,x,y,w,h).gameObject.AddComponent<Text>();t.font=font;t.text=localize?SaveToolLanguage.Text(value):value;t.fontSize=size;t.color=color??White;t.alignment=align;
            t.horizontalOverflow=HorizontalWrapMode.Wrap;t.verticalOverflow=VerticalWrapMode.Truncate;t.raycastTarget=false;return t;
        }
        RawImage Picture(RectTransform p,string name,float x,float y,float w,float h,Texture image,bool contain=true)
        {
            if(image!=null&&contain&&name!="Cover"){float fit=Mathf.Min(w/image.width,h/image.height);float nw=image.width*fit,nh=image.height*fit;x+=(w-nw)/2;y+=(h-nh)/2;w=nw;h=nh;}
            if(contain&&(name=="Cover"||name=="Full cover"||name=="Profile avatar")){var mask=Surface(p,name+" mask",x,y,w,h,Color.white,name=="Profile avatar"?w/2:7);mask.gameObject.AddComponent<Mask>().showMaskGraphic=false;p=(RectTransform)mask.transform;x=0;y=0;}
            var pic=Box(p,name,x,y,w,h).gameObject.AddComponent<RawImage>();pic.texture=image;pic.raycastTarget=false;
            if(image==null)pic.color=Color.clear;
            if(name=="Cover")FitLibraryCover(pic);
            if(!contain&&image!=null&&name=="Scenery"){float a=(float)image.width/image.height,b=w/h;if(a>b){float u=b/a;pic.uvRect=new Rect((1-u)/2,0,u,1);}else{float v=a/b;pic.uvRect=new Rect(0,(1-v)/2,1,v);}}
            return pic;
        }
        PreviewGlyph Glyph(RectTransform p,string icon,float x,float y,float size,Color? color=null)
        {
            var g=Box(p,icon,x,y,size,size).gameObject.AddComponent<PreviewGlyph>();g.SetIcon(icon);g.color=color??Accent;g.raycastTarget=false;return g;
        }
        PreviewControl Button(RectTransform p,string key,string label,float x,float y,float w,float h,Action action,bool primary=false,string group="actions",int index=0)
        {
            var s=Surface(p,key,x,y,w,h,primary?Pale:PanelColor,h<=54?h/2:12,primary?0:1);s.raycastTarget=true;
            var b=s.gameObject.AddComponent<PreviewControl>();b.key=key;b.group=group;b.index=index;b.surface=s;b.baseColor=s.color;b.targetGraphic=s;
            b.transition=Selectable.Transition.None;b.navigation=new Navigation{mode=Navigation.Mode.None};
            if(action!=null)b.onClick.AddListener(()=>{if(!backupBusy||key=="back"||key=="cancel-restore")action();});
            if(label.Length>0)Label((RectTransform)b.transform,"Label",label,12,0,w-24,h,16,primary?Ink:White,TextAnchor.MiddleCenter);
            controls.Add(b);return b;
        }
        void Rule(RectTransform p,float x,float y,float w){Surface(p,"Divider",x,y,w,1,new Color(.8f,.88f,.94f,.15f),0);}
        void Track(RectTransform p,float x,float y,float w,float fraction){Surface(p,"Track",x,y,w,4,new Color(1,1,1,.12f),2);Surface(p,"Progress",x,y,w*Mathf.Clamp01(fraction),4,Accent,2);}
        void Fact(RectTransform p,string label,string value,float x,float y,float w=300){Label(p,label,label,x,y,w,22,14,Muted);Label(p,label+" value",value,x,y+29,w,44,19,White,TextAnchor.UpperLeft);}
        public static string FormatSize(long bytes){return bytes<0?"—":bytes<1073741824L?(bytes/1048576d).ToString("0.#",SaveToolLanguage.Culture)+" MB":(bytes/1073741824d).ToString("0.0",SaveToolLanguage.Culture)+" GB";}
        string Size(PreviewGame g){return FormatSize(g.bytes);}
        string Playtime(PreviewGame g){return consoleData?(g.playedSeconds<0?"—":g.playedSeconds<3600?(g.playedSeconds/60)+" min":(g.playedSeconds/3600)+" h "+((g.playedSeconds%3600)/60)+" min"):(g.hours<0?"—":g.hours+" h");}
        string Percentage(PreviewGame g){return g.HasTrophies&&g.progressKnown&&g.total>0?Mathf.RoundToInt(g.earned*100f/g.total)+"%":"—";}
        string FeatureStatus(PreviewFeatureSupport support,string feature)
        {
            return support==PreviewFeatureSupport.Unsupported?"Sem suporte a "+feature:feature=="troféus"?"Troféus: não verificado":"Saves: não verificado";
        }
        string SaveSummary(PreviewGame g)
        {
            if(consoleData)return g.saveCount>0?SaveToolLanguage.Text("{0} saves · {1}",g.saveCount,FormatSize(g.saveBytes)):g.backupCount>0?SaveToolLanguage.Text("{0} backups disponíveis",g.backupCount):g.externalCount>0?SaveToolLanguage.Text("{0} saves externos",g.externalCount):g.savesScanned?"Nenhum save encontrado":"Saves: não verificado";
            return !g.HasSaves?FeatureStatus(g.saveSupport,"saves"):g.saveCount==0?"Nenhum save encontrado":g.saveCount+" saves · "+g.saveCount*16+" MB";
        }
        string SlotSize(PreviewSlot s)=>consoleData?FormatSize(s.bytes+(s.bytes>=0&&SaveToolInstalledReader.IsPs4Title(s.saveTitleId)?96:0)):s.megabytes+" MB";
        string SlotDate(PreviewSlot s)=>consoleData?SaveToolLanguage.Date(s.updated):s.updated;
        void Footer(bool library=false)
        {
            Rule(root,84,980,1752);
            Command("back","Voltar",circle,library?238:84,1010,Back);
            if(library){Command("details","Detalhes",cross,84,1010,OpenGame);Command("search-command","Buscar",triangle,380,1010,BeginSearch);Command("sort-command","Ordenar",square,530,1010,OpenSortMenu);MenuCommand();}
            else if(screen==PreviewScreen.Trophies&&Game.HasTrophies){
                Command("reveal",reveal?"Ocultar novamente":"Revelar ocultos",square,238,1010,ToggleHiddenTrophies,250);
                if(CanBackupTrophies)Command("trophy-backup-command","Backup de troféus",triangle,530,1010,OpenTrophyBackup,260);
            }
            else if(screen==PreviewScreen.TrophyRestore)Command("confirm-command","Confirmar",cross,238,1010,ReviewTrophyRestore);
            else if(screen==PreviewScreen.TrophyBackup)Command("confirm-command","Confirmar",cross,238,1010,BeginTrophyBackup);
            else if(screen==PreviewScreen.Backup||screen==PreviewScreen.Restore||(screen==PreviewScreen.Saves&&Game.HasSaves&&slots.Length>0)){
                Command("confirm-command","Confirmar",cross,238,1010,ConfirmSaveOperation);
                if(screen!=PreviewScreen.Backup)Command("select-command","Selecionar",square,410,1010,ToggleSaveSelection,175);
                if(screen==PreviewScreen.Saves&&slots.Any(s=>!s.backupOnly))Command("select-all-command","Selecionar todos",triangle,610,1010,SelectAllSaveSlots,260);
                Label(root,"Selection count",SaveSelectionCount>0?SaveToolLanguage.Text("{0} selecionados",SaveSelectionCount):"",screen==PreviewScreen.Saves?900:610,1010,230,38,15,Accent,localize:false);
            }
            status=Label(root,"Preview status",consoleData?"":"Prévia visual · dados de demonstração",850,1010,986,38,14,Muted,TextAnchor.MiddleRight);
        }
        void Command(string key,string label,Texture icon,float x,float y,Action action,float width=138)
        {
            var b=Button(root,key,"",x,y,width,42,action,false,"footer");b.surface.color=Color.clear;b.baseColor=Color.clear;b.surface.borderWidth=0;
            b.hintOnly=true;
            Surface((RectTransform)b.transform,"Controller ring",0,6,30,30,Color.clear,15,1);
            Picture((RectTransform)b.transform,"Control",5,11,20,20,icon);Label((RectTransform)b.transform,"Label",label,39,0,width-43,42,17,Muted);
        }
        void CreateList(float y=474,float height=470)
        {
            var view=Box(root,"Scrollable list",84,y,960,height);var bg=view.gameObject.AddComponent<Image>();bg.color=Color.clear;
            view.gameObject.AddComponent<RectMask2D>();listScroll=view.gameObject.AddComponent<ScrollRect>();listScroll.horizontal=false;listScroll.vertical=true;listScroll.movementType=ScrollRect.MovementType.Clamped;
            listScroll.scrollSensitivity=40;listScroll.viewport=view;listContent=Box(view,"Rows",3,3,950,height-6);listScroll.content=listContent;
        }
        void EnsureVisible(RectTransform row)
        {
            if(listScroll==null||listContent==null)return;
            float top=-row.anchoredPosition.y, bottom=top+row.rect.height,h=listScroll.viewport.rect.height-6;
            float offset=listContent.anchoredPosition.y+3;
            if(top<offset)offset=top;else if(bottom>offset+h)offset=bottom-h;
            offset=Mathf.Clamp(offset,0,Mathf.Max(0,listContent.rect.height-h));listContent.anchoredPosition=new Vector2(3,offset-3);
        }
        void SelectRow(PreviewControl row,Action action)
        {
            foreach(var c in controls.Where(c=>c.group=="rows"))c.Mark(c==row);
            EnsureVisible((RectTransform)row.transform);action();
        }
        void Shoulder(RectTransform p,string text,float x,float y){var s=Surface(p,text,x,y,38,26,new Color(.1f,.15f,.2f,.4f),5,1);Label((RectTransform)s.transform,"Label",text,0,0,38,26,13,Muted,TextAnchor.MiddleCenter);}
    }
}
