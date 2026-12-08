using System;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;

namespace SaveToolManager
{
    public sealed partial class SaveToolCanvas
    {
        void CollectGames()
        {
            var items=Enumerable.Range(0,games.Length).Where(i=>(games[i].platform=="PS5"||(section==2&&games[i].platform=="PS4"))
                &&(!games[i].importOnly||section==2)
                &&(section!=1||(games[i].HasTrophies&&games[i].total>0))
                &&(games[i].type!="homebrew"||section!=2||games[i].saveSupport!=PreviewFeatureSupport.Unsupported)
                &&(section!=2||(games[i].HasSaves&&(games[i].saveCount>0||games[i].backupCount>0||games[i].externalCount>0)))
                &&(query.Length==0||games[i].title.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0||games[i].id.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0));
            if(sort==1)items=items.OrderBy(i=>games[i].title);else if(sort==2)items=items.OrderByDescending(i=>games[i].HasTrophies&&games[i].progressKnown&&games[i].total>0?(float)games[i].earned/games[i].total:-1);else if(sort==3)items=items.OrderByDescending(i=>games[i].bytes);
            visibleGames.Clear();visibleGames.AddRange(items);page=Mathf.Clamp(page,0,Mathf.Max(0,(visibleGames.Count-1)/PageSize));
            if(visibleGames.Count>0&&!visibleGames.Skip(page*PageSize).Take(PageSize).Contains(selected))selected=visibleGames[page*PageSize];
        }
        void DrawLibrary()
        {
            CollectGames();
            Surface(root,"Brand icon",84,32,45,45,PanelColor,13,1);Glyph(root,"save",94,42,25);
            Label(root,"Brand","SAVE TOOL",143,32,280,27,20);Label(root,"Brand subtitle","M A N A G E R",144,61,250,17,11,Muted);
            Shoulder(root,"L1",672,44);Shoulder(root,"R1",1192,44);
            for(int i=0;i<3;i++){int n=i;Button(root,"section-"+i,Sections[i],725+i*150,35,143,43,()=>SetSection(n),section==i,"tabs",i);}
            DrawProfile();
            Rule(root,84,108,1752);
            heroTitle=Label(root,"Game title","",82,157,1100,104,46,White,TextAnchor.UpperLeft);
            heroMeta=Label(root,"Game metadata","",84,270,1100,25,14,Muted);
            heroDescription=Label(root,"Description","",84,315,900,55,16,Muted,TextAnchor.UpperLeft);
            var quick=(RectTransform)Surface(root,"Quick information",1415,246,421,147,new Color(.063f,.106f,.149f,.66f),16,1).transform;
            quick.gameObject.SetActive(visibleGames.Count>0);
            Glyph(quick,section==2?"save":"trophy",24,25,23);Label(quick,"Heading",section==2?"Dados salvos":"Progresso de troféus",60,20,310,32,16);
            heroProgress=Label(quick,"Progress","",24,65,373,27,15,Muted);
            heroTrack=Surface(quick,"Track",24,105,373,4,new Color(1,1,1,.12f),2);heroFill=Surface(quick,"Progress fill",24,105,373,4,Accent,2);
            heroSaves=Label(quick,"Saves","",24,117,373,23,12,Muted);
            Label(root,"Section heading",Sections[section],84,438,320,40,27);
            float badgeX=section==0?266:section==1?242:222;Surface(root,"Count badge",badgeX,445,38,26,Color.clear,6,1);Label(root,"Game count",visibleGames.Count.ToString(),badgeX,445,38,26,13,Muted,TextAnchor.MiddleCenter);
            var searchControl=Button(root,"search","",1360,436,300,43,BeginSearch,false,"tools",0);
            var inputSurface=searchControl.surface;inputSurface.radius=8;
            Glyph((RectTransform)inputSurface.transform,"search",14,12,19,Muted);
            var entry=Box((RectTransform)inputSurface.transform,"Search entry",43,0,245,43);
            search=entry.gameObject.AddComponent<InputField>();search.targetGraphic=inputSurface;
            search.transition=Selectable.Transition.None;search.navigation=new Navigation{mode=Navigation.Mode.None};
            search.textComponent=Label(entry,"Text","",0,0,245,43,15);search.placeholder=Label(entry,"Placeholder","Buscar jogo ou ID",0,0,245,43,15,Muted);
            search.text=query;search.onEndEdit.AddListener(value=>{suppressInputUntil=Time.unscaledTime+.15f;if(query==value.Trim()){Focus("search");return;}query=value.Trim();page=0;Draw("search");});
            string[] sorts={"Recentes","Nome A–Z","Troféus","Tamanho"};
            Button(root,"sort",sorts[sort]+"  ⌄",1675,436,161,43,OpenSortMenu,false,"tools",1);
            int count=Mathf.Min(PageSize,visibleGames.Count-page*PageSize);
            for(int i=0;i<count;i++)
            {
                int index=visibleGames[page*PageSize+i];var g=games[index];float x=84+i*220;
                var b=Button(root,"game-"+index,"",x,552,208,257.5f,()=>{selected=index;OpenGame();},false,"games",i);
                b.baseColor=Color.clear;b.surface.color=Color.clear;
                Picture((RectTransform)b.transform,"Cover",5,5,198,247.5f,covers[index]);
                if(g.importOnly){var tile=(RectTransform)b.transform;Surface(tile,"External tile",5,5,198,247.5f,PanelColor,12,1);Glyph(tile,"save",74,67,60,Accent);Label(tile,"External ID",g.id,10,158,188,30,17,White,TextAnchor.MiddleCenter,false);Label(tile,"External status","Não instalado",10,193,188,25,13,Muted,TextAnchor.MiddleCenter);}
                if(section==2){
                    var badge=(RectTransform)Surface((RectTransform)b.transform,"Platform badge",14,14,80,32,new Color(.025f,.045f,.065f,.92f),7,0).transform;
                    var artwork=PreviewGlyph.Artwork(g.platform=="PS4"?"platform-ps4":"platform-ps5");
                    if(artwork!=null)Picture(badge,g.platform+" logo",2,2,76,28,artwork);
                    else Label(badge,"Platform",g.platform,0,0,80,32,12,White,TextAnchor.MiddleCenter,false);
                }
                b.focused=()=>SelectLibraryGame(index);
                Label(root,"Title "+index,g.title,x+5,824,198,50,15,White,TextAnchor.UpperLeft,false);
                bool progress=section!=2&&g.HasTrophies&&g.progressKnown&&g.total>0;
                if(progress)Track(root,x+5,887,198,(float)g.earned/g.total);
                string info=section==0?Size(g):section==1?(!g.HasTrophies?FeatureStatus(g.trophySupport,"troféus"):g.progressKnown?g.earned+" / "+g.total+" conquistados":"Progresso indisponível"):SaveSummary(g);
                Label(root,"Card metadata "+index,info,x+5,905,progress?148:198,22,12,Muted);
                if(progress)Label(root,"Percentage "+index,Percentage(g),x+161,905,42,22,12,Muted,TextAnchor.MiddleRight);
            }
            if(count==0)Label(root,"Empty library",consoleData&&section==2&&query.Length==0?(consoleSavesComplete?"Nenhum save encontrado para este perfil.":"Não foi possível concluir a leitura dos saves deste perfil."):"Nenhum jogo encontrado.",84,580,1752,100,23,Muted,TextAnchor.MiddleCenter);
            else {
                Shoulder(root,"L2",850,942);Label(root,"Page",(page+1)+" / "+((visibleGames.Count+PageSize-1)/PageSize),900,939,120,31,14,Muted,TextAnchor.MiddleCenter);Shoulder(root,"R2",1032,942);
            }
            Footer(true);SelectLibraryGame(selected);
        }
        void SelectLibraryGame(int index)
        {
            selected=index;var g=Game;scenery.texture=backgrounds[index];
            heroSaves.text=section==2?"":SaveSummary(g);heroTitle.text=visibleGames.Count>0?g.title:SaveToolLanguage.Text(Sections[section]);heroMeta.text=g.platform+"    ·    "+g.id+"    ·    "+(g.importOnly?SaveToolLanguage.Text("Não instalado"):Size(g));heroDescription.text=g.importOnly?SaveToolLanguage.Text(g.description):g.description;
            heroProgress.text=section==2?SaveSummary(g):!g.HasTrophies?FeatureStatus(g.trophySupport,"troféus"):g.progressKnown?g.earned+" / "+g.total+" conquistados   ·   "+Percentage(g):"Progresso indisponível";
            bool progress=section!=2&&g.HasTrophies&&g.progressKnown&&g.total>0;
            heroTrack.gameObject.SetActive(progress);heroFill.gameObject.SetActive(progress);
            heroFill.rectTransform.sizeDelta=new Vector2(progress?373f*g.earned/g.total:0,4);
            heroSaves.text=SaveToolLanguage.Text(heroSaves.text);heroProgress.text=SaveToolLanguage.Text(heroProgress.text);
            if(visibleGames.Count==0){heroMeta.text="";heroDescription.text="";scenery.texture=null;scenery.color=Color.clear;}
            foreach(var c in controls.Where(c=>c.group=="games"))c.Mark(c.key=="game-"+index);
            QueueConsoleArt();
        }
        void SetSection(int next){section=(next+3)%3;page=0;if(visibleGames.Contains(selected))page=visibleGames.IndexOf(selected)/PageSize;Draw();if(section==2)RefreshSaveInventory();}
        public void ChangePage(int step){page=Mathf.Clamp(page+step,0,Mathf.Max(0,(visibleGames.Count-1)/PageSize));if(visibleGames.Count>0)selected=visibleGames[page*PageSize];Draw();}
        string sortReturnFocus="sort";
        bool SortMenuOpen { get { return controls.Any(c=>c.group=="sort-options"); } }
        void BeginSearch()
        {
            if(search==null||SortMenuOpen)return;
            EventSystem.current.SetSelectedGameObject(search.gameObject);search.ActivateInputField();
            var surface=(PreviewRounded)search.targetGraphic;surface.borderWidth=2;surface.borderColor=White;surface.SetVerticesDirty();
        }
        void OpenSortMenu()
        {
            if(SortMenuOpen){Draw(sortReturnFocus);return;}
            var focused=EventSystem.current.currentSelectedGameObject;
            var control=focused==null?null:focused.GetComponent<PreviewControl>();
            sortReturnFocus=control==null?"sort":control.key;
            var dismiss=Button(root,"sort-dismiss","",0,0,1920,1080,()=>Draw(sortReturnFocus),false,"sort-dismiss");
            dismiss.baseColor=Color.clear;dismiss.surface.color=Color.clear;dismiss.surface.borderWidth=0;
            var p=(RectTransform)Surface(root,"Sort options",1595,485,241,196,new Color(.04f,.075f,.12f,.99f),12,1).transform;
            string[] labels={"Recentes","Nome A–Z","Troféus","Tamanho"};
            for(int i=0;i<4;i++){int n=i;Button(p,"sort-option-"+i,labels[i],8,8+i*45,225,43,()=>{sort=n;page=0;Draw(sortReturnFocus.StartsWith("game-")?null:sortReturnFocus);},i==sort,"sort-options",i);}
            Focus("sort-option-"+sort);
        }
        void DrawShell()
        {
            if(screen==PreviewScreen.TrophyBackup){DrawTrophyBackupShell();return;}
            if(screen==PreviewScreen.TrophyRestore){DrawTrophyRestoreShell();return;}
            string crumb=screen==PreviewScreen.Installed?"INSTALADOS / INFORMAÇÕES":screen==PreviewScreen.Trophies?"TROFÉUS / CONQUISTAS":screen==PreviewScreen.Saves?"SAVES / SALVAMENTOS":screen==PreviewScreen.Backup?(saveAction==2?"SAVES / EXPORTAR ZIP":"SAVES / FAZER BACKUP"):"SAVES / RESTAURAR";
            Label(root,"Breadcrumb",crumb,84,28,1752,27,13,Muted);
            Picture(root,"Full cover",84,106,160,160,covers[selected]);
            string platform=screen==PreviewScreen.Installed?Game.platform+" · "+(Game.type=="homebrew"?"Homebrew":Game.type=="application"?"Aplicativo":"Jogo")+" · "+Game.storage:Game.platform+" · "+(screen==PreviewScreen.Trophies?"Troféus":"Saves");
            Label(root,"Platform",platform,302,89,1534,30,14,Muted);
            Label(root,"Game title",Game.title,299,128,1537,130,58,White,TextAnchor.UpperLeft,false);
            if(screen==PreviewScreen.Installed)Button(root,"launch",Game.type=="homebrew"?"Iniciar homebrew":Game.type=="application"?"Iniciar aplicativo":"Iniciar jogo",302,283,220,43,LaunchSelected,true);
            else {
                string context=screen==PreviewScreen.Trophies?(Game.HasTrophies?(consoleData?"Coleção · ":"Jogo base · ")+Game.total+" troféus":FeatureStatus(Game.trophySupport,"troféus")):screen==PreviewScreen.Saves?(Game.HasSaves?"Salvamentos locais":FeatureStatus(Game.saveSupport,"saves")):(screen==PreviewScreen.Backup?"Origem":"Destino")+" · "+Slot.Label+" · "+SlotName(Slot);
                if((screen==PreviewScreen.Backup||screen==PreviewScreen.Restore)&&OperationSlots().Length>1)context=SaveToolLanguage.Text("{0} slots selecionados",OperationSlots().Length);
                Label(root,"Panel context",context,302,283,1450,43,17,Muted);
            }
            string heading=screen==PreviewScreen.Installed?"Informações da instalação":screen==PreviewScreen.Trophies?"Troféus deste jogo":screen==PreviewScreen.Saves?"Dados salvos":screen==PreviewScreen.Backup?"Escolher destino":"Escolher backup";
            Label(root,"Operation heading",heading,84,348,1000,48,18);
            if(screen!=PreviewScreen.Installed)Label(root,"Operation context",screen==PreviewScreen.Backup?"Console ou USB":screen==PreviewScreen.Restore?"Console e USB":consoleData?"Perfil ativo":"Perfil Jogador",1200,348,636,48,14,Muted,TextAnchor.MiddleRight);
            Rule(root,84,396,1752);Footer();
        }
        void DrawInstallation()
        {
            Glyph(root,"disk",84,429,25);Label(root,"Installation heading","Instalação",122,423,800,37,23);
            Fact(root,"Tamanho instalado",Size(Game),84,494,400);Fact(root,"Versão",Game.version,570,494,400);
            Fact(root,"Armazenamento",Game.storage,84,592,400);Fact(root,"ID do título",Game.id,570,592,400);
            Fact(root,"Tipo",Game.type=="homebrew"?"Homebrew":Game.type=="application"?"Aplicativo":"Jogo",84,690,400);Fact(root,"Estado","Instalado",570,690,400);
            Rule(root,84,802,960);Glyph(root,"clock",84,831,24);Fact(root,"Tempo de jogo",Playtime(Game),122,828,360);Fact(root,"Última sessão",SaveToolLanguage.Date(Game.lastPlayed),570,828,400);
            if(consoleData&&Game.playtimeFromSessions)Label(root,"Playtime source","Sessões registradas no console",122,917,600,26,13,Muted);
            TrophySummary(1164,424,672,365);
            var saves=(RectTransform)Surface(root,"Save overview",1164,806,672,112,PanelColor,15,1).transform;
            Glyph(saves,"save",24,35,34);Label(saves,"Heading","Dados salvos",78,23,430,29,20);Label(saves,"Detail",SaveSummary(Game),78,60,430,25,15,Muted);
            if(Game.HasSaves&&Game.saveCount>0)Label(saves,"Count",Game.saveCount.ToString(),550,19,92,74,36,White,TextAnchor.MiddleRight);
        }
        int Grade(int i){return Game.trophies!=null?Game.trophies[i].grade:i==Game.total-1?0:i%9==0?1:i%3==0?2:3;}
        bool TrophyEarned(int i){return Game.progressKnown&&(Game.trophies!=null?Game.trophies[i].earned:i<Game.earned);}
        Color GradeColor(int grade){return grade==0?new Color(164/255f,217/255f,234/255f):grade==1?new Color(222/255f,194/255f,140/255f):grade==2?new Color(184/255f,196/255f,209/255f):new Color(199/255f,151/255f,122/255f);}
        void TrophySummary(float x,float y,float width,float height)
        {
            var p=(RectTransform)Surface(root,"Trophy overview",x,y,width,height,new Color(.082f,.129f,.192f,.52f),16,1).transform;
            Label(p,"Heading","Troféus",25,22,width-160,40,23);
            if(!Game.HasTrophies){
                Glyph(p,"trophy",25,108,40,Muted);
                Label(p,"Availability",FeatureStatus(Game.trophySupport,"troféus"),25,173,width-50,42,24);
                Label(p,"Availability detail",FeatureExplanation(Game.trophySupport,"troféus"),25,231,width-50,78,17,Muted,TextAnchor.UpperLeft);return;
            }
            Label(p,"Completion",Percentage(Game),width-130,19,105,44,32,Accent,TextAnchor.MiddleRight);
            string summary=Game.progressKnown?Game.earned+" de "+Game.total+" troféus conquistados":"Progresso de troféus indisponível.";
            Label(p,"Summary",summary,25,76,width-50,40,16,Muted);Track(p,25,133,width-50,Game.total>0&&Game.progressKnown?(float)Game.earned/Game.total:0);
            string[] labels={"Platina","Ouro","Prata","Bronze"};float column=(width-50)/4;
            for(int i=0;i<4;i++){
                int n=i,count=Game.progressKnown?Enumerable.Range(0,Mathf.Max(0,Game.total)).Count(j=>Grade(j)==n&&TrophyEarned(j)):0;
                float left=25+i*column;
                var stat=Box(p,"Trophy stat "+labels[i],left,164,column,150);
                var entry=stat.gameObject.AddComponent<CanvasGroup>();
                var frame=Box(stat,"Trophy sculpture",(column-58)/2,0,58,62);
                var frameOpacity=frame.gameObject.AddComponent<CanvasGroup>();frameOpacity.alpha=count>0?1:.45f;
                var clip=Surface(frame,"Sculpture clip",0,0,58,62,Color.white,14);clip.gameObject.AddComponent<Mask>().showMaskGraphic=false;
                var sculpture=(RectTransform)clip.transform;
                var glow=Picture(sculpture,"Halo",0,0,58,62,PreviewGlyph.Artwork("trophy-glow"),false);glow.color=GradeColor(i);
                var shadow=Picture(sculpture,"Soft shadow",0,0,58,62,PreviewGlyph.Artwork("trophy-shadow"),false);
                var trophy=Glyph(sculpture,"trophy-thin",10.5f,9,37,GradeColor(i));trophy.rectTransform.sizeDelta=new Vector2(37,44);
                trophy.rectTransform.pivot=new Vector2(.5f,.5f);trophy.rectTransform.anchoredPosition=new Vector2(29,-31);
                shadow.rectTransform.pivot=new Vector2(.5f,.5f);shadow.rectTransform.anchoredPosition=new Vector2(29,-31);
                var shine=Picture(sculpture,"Light sweep",-17.4f,-18.6f,92.8f,99.2f,PreviewGlyph.Artwork("trophy-shine"),false);
                shine.gameObject.SetActive(false);
                int total=Enumerable.Range(0,Mathf.Max(0,Game.total)).Count(j=>Grade(j)==n);
                string number=Game.progressKnown?(screen==PreviewScreen.Trophies?count+"<size=13><color=#93A9BD> / "+total+"</color></size>":count.ToString()):"—";
                Label(stat,"Count "+i,number,0,69,column,36,screen==PreviewScreen.Trophies?25:23,White,TextAnchor.MiddleCenter);
                Label(stat,"Grade "+i,labels[i],0,111,column,25,13,Muted,TextAnchor.MiddleCenter);
                if(Application.isPlaying){
                    var motion=stat.gameObject.AddComponent<PreviewTrophyMotion>();motion.delay=i*.1f;motion.earned=count>0;
                    motion.icon=trophy.rectTransform;motion.shadow=shadow.rectTransform;motion.shine=shine.rectTransform;motion.entry=entry;motion.RenderAt(0);
                }
            }
        }
        void Filters(string[] labels)
        {
            Shoulder(root,"L1",84,431);float x=136;
            for(int i=0;i<labels.Length;i++){int n=i;float w=labels[i]=="Conquistados"?165:128;Button(root,"filter-"+i,labels[i],x,423,w,43,()=>ChangeFilter(n),filter==i,"filters",i);x+=w+10;}
            Shoulder(root,"R1",x+4,431);
        }
        void ChangeFilter(int value)
        {
            filter=value;
            if(screen==PreviewScreen.Backup||screen==PreviewScreen.TrophyBackup){deviceIndex=filter==0?0:1;if(consoleData)ProbeBackupDevices();}
            if(screen==PreviewScreen.TrophyRestore)SelectVisibleTrophyPackage();
            if(screen==PreviewScreen.Restore){var index=Enumerable.Range(0,backups.Length).FirstOrDefault(i=>filter==0||(filter==1?backups[i].source=="Console":backups[i].source!="Console"));backupIndex=index;}
            Draw(screen==PreviewScreen.Backup||screen==PreviewScreen.TrophyBackup||screen==PreviewScreen.TrophyRestore||screen==PreviewScreen.Restore?null:"filter-"+filter);
        }
        public void ToggleHiddenTrophies()
        {
            if(screen!=PreviewScreen.Trophies||!Game.HasTrophies)return;
            var current=EventSystem.current==null?null:EventSystem.current.currentSelectedGameObject;
            var control=current==null?null:current.GetComponent<PreviewControl>();
            string focus=control==null?DefaultFocus():control.key;
            var offset=listContent==null?Vector2.zero:listContent.anchoredPosition;
            reveal=!reveal;Draw(focus);
            if(listContent!=null)listContent.anchoredPosition=offset;
        }
        void DrawTrophies()
        {
            if(!Game.HasTrophies){FeatureUnavailable(Game.trophySupport,"troféus","trophy");return;}
            Filters(new[]{"Todos","Conquistados","Pendentes"});
            TrophySummary(1164,424,672,365);
            Label(root,"Trophies remaining",Game.progressKnown?(Game.total-Game.earned)+" troféus pendentes":consoleData?"Não foi possível verificar o progresso deste perfil.":"Conecte uma fonte de dados em uma etapa futura.",1190,815,620,70,19,Muted);
            var backup=Button(root,"trophy-backup","Fazer backup dos troféus",1164,895,350,43,OpenTrophyBackup,CanBackupTrophies,"side");
            backup.interactable=CanBackupTrophies;
            if(CanBackupTrophies){
                var outline=Surface((RectTransform)backup.transform,"Focus outline",-6,-6,362,55,Color.clear,27.5f,2);
                outline.borderColor=Accent;outline.raycastTarget=false;outline.gameObject.SetActive(false);backup.focusOutline=outline;
            }else{
                backup.GetComponentInChildren<UnityEngine.UI.Text>().color=Muted;
                Label(root,"Trophy backup unavailable",Game.progressKnown?"Nenhum troféu conquistado para fazer backup.":"Verifique o progresso dos troféus antes de fazer backup.",1164,942,672,34,14,Muted);
            }
            if(CanRestoreTrophies){var restore=Button(root,"trophy-restore","Restaurar troféus",1532,895,304,43,OpenTrophyRestore,true,"side",1);TrophyActionOutline(restore,304);}
            CreateList(512,442);
            if(!Game.progressKnown&&(Game.trophies==null||filter!=0)){Label(listContent,"Unknown","O progresso deste jogo ainda não está disponível.",10,35,920,100,21,Muted);return;}
            string[] names={"O início da jornada","Primeiros passos","Além do horizonte","Sem olhar para trás","Explorador","Segredos revelados","Força e coragem","Uma nova história","Desafio superado","Colecionador","A última fronteira","Todos os caminhos"};
            var indices=Enumerable.Range(0,Game.total).Where(i=>filter==0||(filter==1?TrophyEarned(i):!TrophyEarned(i))).ToArray();
            Label(root,"Filtered count",indices.Length+" troféus",84,474,960,30,14,Muted);
            listContent.sizeDelta=new Vector2(950,Mathf.Max(436,indices.Length*118));
            for(int j=0;j<indices.Length;j++){
                int i=indices[j];bool earned=TrophyEarned(i),hidden=(Game.trophies!=null?Game.trophies[i].hidden:i%7==5)&&!earned&&!reveal;int grade=Grade(i);
                var b=Button(listContent,"trophy-"+i,"",0,j*118,944,118,()=>{},false,"rows",j);b.focused=()=>EnsureVisible((RectTransform)b.transform);b.baseColor=Color.clear;b.surface.color=Color.clear;b.surface.borderWidth=0;
                var row=(RectTransform)b.transform;Rule(row,0,117,944);Surface(row,"Trophy emblem",8,29,54,60,PanelColor,12,1);Glyph(row,hidden?"lock":"trophy",19,42,32,earned?GradeColor(grade):Muted);
                string title=hidden?"Troféu oculto":Game.trophies!=null?Game.trophies[i].name:i==Game.total-1?"Uma jornada completa":names[i%names.Length]+(i>=names.Length?" "+(i/names.Length+1):"");
                Label(row,"Grade",new[]{"PLATINA","OURO","PRATA","BRONZE"}[grade],88,14,640,20,11,GradeColor(grade));
                Label(row,"Name",title,88,40,640,29,18,localize:hidden||!consoleData);Label(row,"Description",hidden?"Continue jogando para revelar esta conquista.":Game.trophies!=null?Game.trophies[i].detail:"Complete os desafios e avance em sua jornada.",88,74,640,40,13,Muted,localize:hidden||!consoleData);
                Label(row,"State",!Game.progressKnown?"Não verificado":earned?"Conquistado":"Pendente",735,43,188,30,13,earned?Accent:Muted,TextAnchor.MiddleRight);
            }
        }
        static string SlotName(PreviewSlot slot)=>slot.name=="sce_sdmemory"?SaveToolLanguage.Text("Dados do jogo"):slot.name;
        static string BackupName(PreviewBackup backup)=>backup.name=="sce_sdmemory"?SaveToolLanguage.Text("Dados do jogo"):backup.name;
        void DrawSaves()
        {
            if(!Game.HasSaves){FeatureUnavailable(Game.saveSupport,"saves","save");return;}
            Label(root,"Saves heading","Salvamentos",84,424,500,38,23);Label(root,"Slot navigation","Por slot",800,424,244,38,15,Muted,TextAnchor.MiddleRight);
            CreateList();listContent.sizeDelta=new Vector2(950,Mathf.Max(464,slots.Length*126));
            if(slots.Length==0){Label(listContent,"Empty saves","Nenhum save encontrado para este perfil.",10,40,920,90,22,Muted);return;}
            for(int i=0;i<slots.Length;i++){
                int n=i;var s=slots[i];var b=Button(listContent,"slot-"+i,"",0,i*126,944,116,()=>Focus("slot-"+n),false,"rows",i);
                b.focused=()=>SelectRow(b,()=>{slotIndex=n;DrawSlotInfo();});b.Mark(i==slotIndex);
                var row=(RectTransform)b.transform;SelectionBox(row,checkedSlots.Contains(SlotKey(s)));Glyph(row,"save",59,36,32);
                Label(row,"Slot",SaveToolLanguage.Text(s.Label)+" · "+SaveToolLanguage.Text(s.kind),112,12,640,25,13,Muted,localize:false);Label(row,"Name",SlotName(s),112,41,640,34,21,localize:!consoleData);
                Label(row,"Updated",SlotDate(s),112,80,640,24,13,Muted);Label(row,"Size",SlotSize(s),780,39,140,38,18,Muted,TextAnchor.MiddleRight);
            }
            side=Box(root,"Selected slot information",1164,424,672,530);DrawSlotInfo();EnsureVisible((RectTransform)controls.Find(c=>c.key=="slot-"+slotIndex).transform);
        }
        string FeatureExplanation(PreviewFeatureSupport support,string feature)
        {
            return support==PreviewFeatureSupport.Unsupported?"Este título não oferece "+feature+".":"O suporte a "+feature+" deste título ainda não foi verificado.";
        }
        void FeatureUnavailable(PreviewFeatureSupport support,string feature,string icon)
        {
            var panel=(RectTransform)Surface(root,"Feature availability",84,424,1752,350,PanelColor,16,1).transform;
            Glyph(panel,icon,36,36,42,Muted);
            Label(panel,"Availability",FeatureStatus(support,feature),36,108,1680,48,28);
            Label(panel,"Availability detail",FeatureExplanation(support,feature),36,177,1680,70,19,Muted,TextAnchor.UpperLeft);
        }
        void DrawSlotInfo()
        {
            if(side==null)return;Clear(side);var s=Slot;
            Label(side,"Slot heading",consoleData?SaveToolLanguage.Text(s.Label):SaveToolLanguage.Text(s.Label).ToUpperInvariant(),0,0,672,25,13,Accent,localize:!consoleData);Label(side,"Save name",SlotName(s),0,36,672,81,31,White,TextAnchor.UpperLeft,localize:!consoleData);
            Fact(side,"Tipo",s.kind,0,132,320);Fact(side,"Tamanho",SlotSize(s),353,132,319);
            Fact(side,"Última atualização",SlotDate(s),0,226,320);Fact(side,"Perfil",consoleData?ProfileName:"Jogador",353,226,319);
            Fact(side,"Armazenamento",s.externalOnly?"Importação disponível":s.backupOnly?"Somente backup":"Console",0,320,320);Fact(side,"ID do título",Game.id,353,320,319);
            Rule(side,0,418,672);
            if(OperationSlots().Any(slot=>slot.backupOnly)){saveAction=1;var onlyRestore=Button(side,"restore",s.externalOnly?"Ver saves externos":"Restaurar save",0,449,245,43,OpenRestore,true,"side",1);onlyRestore.hintOnly=true;Label(side,"Missing slot",s.externalOnly?"Escolha um arquivo para importar para sua conta.":"O save local foi apagado. Os backups continuam disponíveis.",0,501,672,28,14,Muted);return;}
            Shoulder(side,"L1",0,458);Shoulder(side,"R1",638,458);
            var backup=Button(side,"make-backup","Fazer backup",48,449,180,43,()=>{SelectSaveAction(0);OpenBackup();},saveAction==0,"side",0);
            var restore=Button(side,"restore","Restaurar save",238,449,180,43,()=>{SelectSaveAction(1);OpenRestore();},saveAction==1,"side",1);
            var share=Button(side,"share-zip","Exportar ZIP",428,449,196,43,()=>{SelectSaveAction(2);OpenBackup();},saveAction==2,"side",2);
            backup.hintOnly=restore.hintOnly=share.hintOnly=true;
        }
        void SelectSaveAction(int action)
        {
            saveAction=action;
            foreach(var button in controls.Where(c=>c.group=="side")){
                bool primary=button.index==action;button.baseColor=primary?Pale:PanelColor;
                var label=button.GetComponentInChildren<Text>();if(label!=null)label.color=primary?Ink:White;
                button.Mark(false);
            }
        }
        void ConfirmSaveOperation()
        {
            if(screen==PreviewScreen.Saves){if(saveAction==1)OpenRestore();else OpenBackup();}
            else if(screen==PreviewScreen.Backup){if(saveAction==2)BeginShareExport();else if(consoleData)BeginConsoleBackup();else VisualOnly("Fazer backup");}
            else if(screen==PreviewScreen.Restore&&!confirming)OpenConfirmation();
        }
        void DrawBackup()
        {
            Filters(new[]{"Console","USB"});CreateList(490,464);
            int[] devices=consoleData?backupDevices.Where(d=>filter==0?d.index==0:d.index>0).Select(d=>d.index).ToArray():filter==0?new[]{0}:new[]{1,2};listContent.sizeDelta=new Vector2(950,Mathf.Max(458,devices.Length*137));
            if(devices.Length==0)Label(listContent,"Empty devices",filter==0?"Destino de backup indisponível.":"Conecte um dispositivo USB para salvar o backup.",10,40,920,100,22,Muted);
            for(int j=0;j<devices.Length;j++){
                int n=devices[j];var b=Button(listContent,"device-"+n,"",0,j*137,944,125,()=>Focus("device-"+n),false,"rows",j);
                b.focused=()=>SelectRow(b,()=>{deviceIndex=n;DrawDeviceInfo();});b.Mark(n==deviceIndex);var row=(RectTransform)b.transform;
                Glyph(row,n==0?"disk":"usb",24,40,38);Label(row,"Name",DeviceName(n),87,18,640,34,22);
                Label(row,"Description",n==0?"Backup no armazenamento do console":consoleData?"Dispositivo USB conectado":"Dispositivo USB de demonstração",87,58,640,30,15,Muted);
                Label(row,"Free space",consoleData&&DeviceFree(n)=="—"?"Espaço não informado":DeviceFree(n)+" livres",727,43,191,35,16,Muted,TextAnchor.MiddleRight);
            }
            side=Box(root,"Selected destination information",1164,424,672,530);DrawDeviceInfo();
        }
        string DeviceName(int n){return n==0?"Console":"USB "+n;}
        string DeviceFree(int n){if(consoleData)return FormatSize(backupDevices.FirstOrDefault(d=>d.index==n)?.freeBytes??-1);return n==0?"120 GB":n==1?"32 GB":"64 GB";}
        void DrawDeviceInfo()
        {
            if(screen==PreviewScreen.TrophyBackup){DrawTrophyDeviceInfo();return;}
            if(side==null)return;Clear(side);
            if(consoleData&&SelectedBackupDevice==null)return;
            Label(side,"Eyebrow",saveAction==2?"EXPORTAR PARA COMPARTILHAR":"DESTINO DO BACKUP",0,0,672,25,13,Accent);Label(side,"Device",DeviceName(deviceIndex),0,36,672,81,31,White,TextAnchor.UpperLeft);
            var selectedSlots=OperationSlots();
            Fact(side,"Slot de origem",selectedSlots.Length>1?SaveToolLanguage.Text("{0} slots selecionados",selectedSlots.Length):Slot.Label+" · "+SlotName(Slot),0,132,320);Fact(side,saveAction==2?"Tamanho dos saves":"Tamanho do backup",selectedSlots.Length>1?FormatSize(selectedSlots.Sum(s=>Math.Max(0,s.bytes>=0?s.bytes:s.megabytes*1048576L))):SlotSize(Slot),353,132,319);
            Fact(side,"Espaço disponível",DeviceFree(deviceIndex),0,226,320);Fact(side,"Perfil",consoleData?ProfileName:"Jogador",353,226,319);
            Fact(side,"Tipo",Slot.kind,0,320,320);Fact(side,"ID do título",Game.id,353,320,319);Rule(side,0,418,672);
            Button(side,"save-destination",saveAction==2?"Criar ZIP":"Salvar no "+DeviceName(deviceIndex),0,449,245,43,ConfirmSaveOperation,true,"side").hintOnly=true;
            if(saveAction==2)Label(side,"Backup hint",deviceIndex==0?"/data/SaveToolManager/exports/":"USB:/SaveToolManager/exports/",0,501,672,28,14,Muted,localize:false);
            else if(consoleData)Label(side,"Backup hint","Feche o jogo antes de fazer o backup.",0,501,672,28,14,Muted);
        }
        void RefreshDeviceSpace()
        {
            // Update only the values: polling must not rebuild controls or move focus.
            if(listContent!=null)foreach(var control in listContent.GetComponentsInChildren<PreviewControl>()){
                int index;if(!control.key.StartsWith("device-")||!int.TryParse(control.key.Substring(7),out index))continue;
                var label=control.transform.Find("Free space")?.GetComponent<UnityEngine.UI.Text>();
                if(label!=null){string free=DeviceFree(index);label.text=SaveToolLanguage.Text(free=="—"?"Espaço não informado":free+" livres");}
            }
            var value=side!=null?side.GetComponentsInChildren<UnityEngine.UI.Text>().FirstOrDefault(t=>t.name=="Espaço disponível value"):null;
            if(value!=null)value.text=DeviceFree(deviceIndex);
        }
        void DrawRestore()
        {
            Filters(new[]{"Todos","Console","USB"});CreateList(490,464);
            var indices=Enumerable.Range(0,backups.Length).Where(i=>filter==0||(filter==1?backups[i].source=="Console":backups[i].source!="Console")).OrderByDescending(i=>backups[i].ReadyToRestore).ThenByDescending(i=>backups[i].created,StringComparer.Ordinal).ToArray();
            listContent.sizeDelta=new Vector2(950,Mathf.Max(458,indices.Length*126));
            if(indices.Length==0){Label(listContent,"Empty backups","Nenhum backup encontrado neste destino.",10,40,920,100,22,Muted);return;}
            if(!indices.Contains(backupIndex))backupIndex=indices[0];
            for(int j=0;j<indices.Length;j++){
                int n=indices[j];var data=backups[n];var b=Button(listContent,"backup-"+n,"",0,j*126,944,116,()=>Focus("backup-"+n),false,"rows",j);
                b.focused=()=>SelectRow(b,()=>{backupIndex=n;DrawBackupInfo();});b.Mark(n==backupIndex);var row=(RectTransform)b.transform;
                SelectionBox(row,checkedBackups.Contains(BackupKey(data)));Glyph(row,data.source=="Console"?"disk":"usb",59,36,32);Label(row,"Source",data.source+" · "+data.contents.Label,112,12,390,25,13,Accent);
                if(data.ReadyToRestore){var badge=(RectTransform)Surface(row,"Ready badge",505,10,415,29,new Color(.15f,.3f,.31f,.9f),14).transform;Label(badge,"Ready label","NOVO · PRONTO PARA RESTAURAR",8,0,399,29,12,Accent,TextAnchor.MiddleCenter);}
                else if(data.IsExternal)Label(row,"External state","EXTERNO · IMPORTAR",540,12,380,25,12,Muted,TextAnchor.MiddleRight);
                else if(data.imported)Label(row,"Applied state",data.importApplied?"IMPORTADO · JÁ RESTAURADO":"IMPORTADO · SUA CONTA",505,12,415,25,12,Muted,TextAnchor.MiddleRight);
                Label(row,"Name",BackupName(data),112,41,630,34,21,localize:!consoleData);Label(row,"Created",consoleData?SaveToolLanguage.Date(data.created):data.created,112,80,630,24,13,Muted);Label(row,"Size",SlotSize(data.contents),780,40,140,35,18,Muted,TextAnchor.MiddleRight);
            }
            side=Box(root,"Selected backup information",1164,424,672,530);DrawBackupInfo();
        }
        void DrawBackupInfo()
        {
            if(side==null)return;Clear(side);var data=backups[backupIndex];
            Label(side,"Eyebrow",data.IsExternal?"SAVE EXTERNO":data.ReadyToRestore?"PRONTO PARA RESTAURAR":"BACKUP SELECIONADO",0,0,672,25,13,Accent);Label(side,"Name",BackupName(data),0,36,672,81,31,White,TextAnchor.UpperLeft,localize:!consoleData);
            Fact(side,"Criado em",consoleData?SaveToolLanguage.Date(data.created):data.created,0,132,320);Fact(side,"Tamanho",SlotSize(data.contents),353,132,319);
            Fact(side,"Origem",data.source+(string.IsNullOrEmpty(data.sourceProfile)?"":" · "+data.sourceProfile),0,226,320);Fact(side,data.IsExternal?"Conta de destino":"Perfil",consoleData?ProfileName:"Jogador",353,226,319);
            Fact(side,"Slot de origem",data.contents.Label,0,320,320);Fact(side,"Slot de destino",BackupTarget(data).Label,353,320,319);Rule(side,0,418,672);
            var operation=OperationBackups();bool importing=operation.Length>0&&operation[0].IsExternal;
            string action=checkedBackups.Count>0?(operation.Length==1?(importing?"Importar para minha conta":"Restaurar save"):SaveToolLanguage.Text(importing?"Importar {0} saves":"Restaurar {0} saves",operation.Length)):data.IsExternal?"Importar para minha conta":"Restaurar save";
            Button(side,"restore-selected",action,0,449,340,43,OpenConfirmation,true,"side").hintOnly=true;
            if(data.IsExternal)Label(side,"Import hint","O original será preservado. A restauração será confirmada depois.",0,497,672,58,15,Muted);
            else if(data.ReadyToRestore)Label(side,"Ready hint","Já adaptado à sua conta. Restaure esta cópia para aplicar o progresso.",0,497,672,58,15,Accent);
            else if(consoleData&&BackupTarget(data).backupOnly&&!data.recoveryMetadataAvailable)Label(side,"Recovery metadata hint",SaveToolInstalledReader.IsPs5Title(data.contents.saveTitleId)?"Os metadados serão recuperados da cópia antes de criar o slot.":"Metadados insuficientes. Crie um save no jogo, feche-o e tente restaurar novamente.",0,497,672,58,15,Muted);
        }
        void OpenConfirmation()
        {
            if(backups==null||backups.Length==0||backupIndex<0||backupIndex>=backups.Length)return;
            var operation=OperationBackups();
            try{SaveToolManager.Platform.ConsoleSaveBatch.Validate(operation);}catch(InvalidOperationException e){ShowNotification(BatchSelectionError(e.Message));return;}
            bool external=operation[0].IsExternal;
            if(consoleData&&Game.importOnly&&!external){ShowNotification(SaveToolLanguage.Text("Instale o jogo correspondente antes de restaurar este backup."));return;}
            if(consoleData&&!external&&operation.Any(b=>BackupTarget(b).backupOnly&&!b.recoveryMetadataAvailable&&!SaveToolInstalledReader.IsPs5Title(b.contents.saveTitleId))){ShowNotification(SaveToolLanguage.Text("Metadados insuficientes. Crie um save no jogo, feche-o e tente restaurar novamente."));return;}
            if(confirming)return;confirmedBackups=operation.ToArray();reviewScroll=null;confirming=true;pageGroup.interactable=false;pageGroup.blocksRaycasts=false;
            modal=Box((RectTransform)transform,"Restore confirmation overlay",0,0,1920,1080);modal.anchorMin=modal.anchorMax=modal.pivot=new Vector2(.5f,.5f);modal.anchoredPosition=Vector2.zero;
            // Full-screen confirmation uses the same visual stage and spacing as the other panels.
            var p=modal;
            var backdrop=Surface(p,"Confirmation backdrop",0,0,1920,1080,Ink,0);backdrop.raycastTarget=true;
            Picture(p,"Scenery",0,0,1920,1080,backgrounds[selected],false);
            Picture(p,"Scenery shade",0,0,1920,1080,detailShade,false);
            Label(p,"Breadcrumb",external?"SAVES / IMPORTAR":"SAVES / CONFIRMAR RESTAURAÇÃO",84,28,1752,27,13,Muted);
            Picture(p,"Full cover",84,106,160,160,covers[selected]);
            Label(p,"Platform",Game.platform+" · Saves",302,89,1534,30,14,Muted);
            Label(p,"Game title",Game.title,299,128,1537,130,58,White,TextAnchor.UpperLeft,false);
            var data=operation[0];var target=BackupTarget(data);
            Text message=null;
            Button(p,"confirm-restore",external?"Confirmar importação":"Confirmar restauração",302,283,282,43,()=>{if(consoleData)BeginConsoleRestore();else{message.text=SaveToolLanguage.Text("Restauração não implementada nesta prévia visual.");VisualOnly("Restaurar save");}},true,"modal",1);
            Label(p,"Operation heading",external?"Revisar importação":"Revisar restauração",84,348,1000,48,18);
            Label(p,"Operation context",consoleData?ProfileName:"Perfil Jogador",1200,348,636,48,14,Muted,TextAnchor.MiddleRight);Rule(p,84,396,1752);
            if(operation.Length>1)DrawBatchReview(operation,external);else {
            Glyph(p,data.source=="Console"?"disk":"usb",84,435,27);
            Label(p,"Backup heading",external?"SAVE EXTERNO":"BACKUP SELECIONADO",126,428,700,38,13,Accent);
            Label(p,"Backup name",BackupName(data),84,483,760,82,31,White,TextAnchor.UpperLeft);
            Fact(p,"Origem",data.source+" · "+(string.IsNullOrEmpty(data.sourceProfile)?data.contents.Label:data.sourceProfile),84,589,355);
            Fact(p,"Criado em",consoleData?SaveToolLanguage.Date(data.created):data.created,489,589,355);
            Fact(p,"Conteúdo",SlotName(data.contents),84,696,760);
            Label(p,"Backup type",SaveToolLanguage.Text(data.contents.kind)+" · "+SlotSize(data.contents),84,790,760,30,16,Muted);
            Label(p,"Direction","→",900,577,120,80,40,Accent,TextAnchor.MiddleCenter);
            Glyph(p,"save",1076,435,27);
            Label(p,"Slot heading",external?"CÓPIA PARA SUA CONTA":target.backupOnly?"SLOT QUE SERÁ CRIADO":"SLOT QUE SERÁ SUBSTITUÍDO",1118,428,718,38,13,Muted);
            Label(p,"Slot name",target.Label+" · "+SlotName(target),1076,483,760,82,31,White,TextAnchor.UpperLeft);
            Fact(p,"Armazenamento","Console",1076,589,355);
            Fact(p,"Última atualização",SlotDate(target),1481,589,355);
            Fact(p,"Perfil",consoleData?ProfileName:"Jogador",1076,696,760);
            Label(p,"Slot type",SaveToolLanguage.Text(target.kind)+" · "+SlotSize(target),1076,790,760,30,16,Muted);
            }
            Rule(p,84,850,1752);
            Label(p,"Explanation",operation.Length>1?(external?"Os saves serão adaptados à sua conta. Depois, confirme a restauração das novas cópias.":"Os slots listados serão restaurados, um por vez. Se houver falha, os próximos não serão alterados."):external?"Uma cópia será adaptada à sua conta e salva no Console. Nenhum save local será substituído nesta etapa.":consoleData?(target.backupOnly?"Feche o jogo. O slot será criado na sua conta a partir deste backup.":"Feche o jogo. O slot será substituído após uma cópia de segurança automática."):"Os dados atuais do "+Slot.Label.ToLowerInvariant()+" serão substituídos pelo backup selecionado.",84,875,1752,55,20);
            Rule(p,84,980,1752);
            var cancel=Button(p,"cancel-restore","",84,1010,138,42,CloseConfirmation,false,"modal",0);cancel.hintOnly=true;cancel.surface.color=Color.clear;cancel.baseColor=Color.clear;cancel.surface.borderWidth=0;
            Surface((RectTransform)cancel.transform,"Controller ring",0,6,30,30,Color.clear,15,1);Picture((RectTransform)cancel.transform,"Circle",5,11,20,20,circle);Label((RectTransform)cancel.transform,"Label","Voltar",39,0,95,42,17,Muted);
            var confirm=Button(p,"confirm-restore-command","",238,1010,178,42,()=>ActivatePreviewControl("confirm-restore"),false,"modal",2);confirm.hintOnly=true;confirm.baseColor=Color.clear;confirm.surface.color=Color.clear;confirm.surface.borderWidth=0;
            Surface((RectTransform)confirm.transform,"Controller ring",0,6,30,30,Color.clear,15,1);Picture((RectTransform)confirm.transform,"Cross",5,11,20,20,cross);Label((RectTransform)confirm.transform,"Label","Confirmar",39,0,130,42,17,Muted);
            message=Label(p,"Visual scope",consoleData?"":"Prévia visual · nenhuma alteração de dados será executada.",850,1010,986,38,14,Muted,TextAnchor.MiddleRight);
            if(consoleData)status=message;
            Focus("confirm-restore");
        }
        void CloseConfirmation()
        {
            if(backupBusy){backupCancellation?.Cancel();return;}
            if(!confirming)return;confirming=false;Clear(modal);if(Application.isPlaying)Destroy(modal.gameObject);else DestroyImmediate(modal.gameObject);modal=null;pageGroup.interactable=true;pageGroup.blocksRaycasts=true;Focus(DefaultFocus());
        }
    }
}
