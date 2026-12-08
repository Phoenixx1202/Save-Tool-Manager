using System.Linq;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace SaveToolManager
{
    public sealed partial class SaveToolCanvas
    {
        string pendingFocus;
        void LateUpdate(){if(pendingFocus!=null){var key=pendingFocus;pendingFocus=null;Focus(key);}}
        void Update()
        {
            TickNotification();
            TickReleaseCheck();
            if(TickBackup())return;
            // Cancel takes priority even on the frame that completes the entrance.
            if(MenuVisible&&(Input.GetKeyDown(KeyCode.Escape)||Input.GetKeyDown(backKey)||Input.GetKeyDown(KeyCode.F2)||Input.GetKeyDown(menuKey))){
                CloseMenu();TickMenu();return;
            }
            if(TickMenu())return;
            CheckConsoleUser();
            if(MenuVisible){
                if(Input.GetKeyDown(KeyCode.Return)||Input.GetKeyDown(KeyCode.KeypadEnter)||Input.GetKeyDown(KeyCode.Space)||Input.GetKeyDown(confirmKey))ConfirmMenu();
                return;
            }
            if(consoleData&&(loading||games==null||games.Length==0)){
                if(!loading&&(Input.GetKeyDown(KeyCode.Return)||Input.GetKeyDown(confirmKey)))ConfirmSelection();return;
            }
            if(games==null||EventSystem.current==null||Time.unscaledTime<suppressInputUntil)return;
            var currentObject=EventSystem.current.currentSelectedGameObject;
            var input=currentObject==null?null:currentObject.GetComponent<InputField>();
            if(input!=null&&input.isFocused){if(Input.GetKeyDown(KeyCode.Escape)||Input.GetKeyDown(backKey)){input.DeactivateInputField();Focus("game-"+selected);}return;}
            if(Input.GetKeyDown(KeyCode.Escape)||Input.GetKeyDown(backKey)){Back();return;}
            if(Input.GetKeyDown(KeyCode.Q)||Input.GetKeyDown(leftShoulder)){NavigateShoulder(-1);return;}
            if(Input.GetKeyDown(KeyCode.E)||Input.GetKeyDown(rightShoulder)){NavigateShoulder(1);return;}
            if(screen==PreviewScreen.Trophies&&(Input.GetKeyDown(KeyCode.F)||Input.GetKeyDown(searchKey))){OpenTrophyBackup();return;}
            if(screen==PreviewScreen.Trophies&&(Input.GetKeyDown(KeyCode.S)||Input.GetKeyDown(sortKey))){ToggleHiddenTrophies();return;}
            if(!confirming&&(screen==PreviewScreen.Saves||screen==PreviewScreen.Restore)&&(Input.GetKeyDown(KeyCode.S)||Input.GetKeyDown(sortKey))){ToggleSaveSelection();return;}
            if(!confirming&&screen==PreviewScreen.Saves&&(Input.GetKeyDown(KeyCode.F)||Input.GetKeyDown(searchKey))){SelectAllSaveSlots();return;}
            if(screen==PreviewScreen.Library&&!confirming){
                if(Input.GetKeyDown(KeyCode.F2)||Input.GetKeyDown(menuKey)){OpenMenu();return;}
                if(Input.GetKeyDown(KeyCode.F)||Input.GetKeyDown(searchKey)){BeginSearch();return;}
                if(Input.GetKeyDown(KeyCode.S)||Input.GetKeyDown(sortKey)){OpenSortMenu();return;}
                if(Input.GetKeyDown(KeyCode.PageDown)||TriggerDown(false)){NavigatePage(1);return;}
                if(Input.GetKeyDown(KeyCode.PageUp)||TriggerDown(true)){NavigatePage(-1);return;}
            }
            if(Input.GetKeyDown(KeyCode.Return)||Input.GetKeyDown(KeyCode.KeypadEnter)||Input.GetKeyDown(KeyCode.Space)||Input.GetKeyDown(confirmKey)){
                ConfirmSelection();return;
            }
            if(Input.GetKeyDown(KeyCode.Tab)){
                var allowed=controls.Where(c=>c!=null&&!c.hintOnly&&c.IsInteractable()&&(!confirming||c.group=="modal")&&(!SortMenuOpen||c.group=="sort-options")).ToList();
                int index=allowed.FindIndex(c=>c.gameObject==currentObject),step=Input.GetKey(KeyCode.LeftShift)||Input.GetKey(KeyCode.RightShift)?-1:1;
                if(allowed.Count>0)Focus(allowed[(index+step+allowed.Count)%allowed.Count].key);return;
            }
            float h=Input.GetAxisRaw("Horizontal"),v=Input.GetAxisRaw("Vertical");
            float dh=Input.GetAxisRaw("PreviewDpadHorizontal"),dv=Input.GetAxisRaw("PreviewDpadVertical");
            if(Mathf.Abs(dh)>.5f)h=dh;if(Mathf.Abs(dv)>.5f)v=dv;
            int direction=Mathf.Abs(h)>.55f?(h<0?1:2):Mathf.Abs(v)>.55f?(v>0?3:4):0;
            if(direction==0){heldDirection=0;return;}
            if(direction!=heldDirection||Time.unscaledTime>=nextMove){nextMove=Time.unscaledTime+(direction!=heldDirection?.34f:.14f);heldDirection=direction;Navigate(direction);}
        }
        bool heldL2,heldR2;
        bool TriggerDown(bool left)
        {
#if UNITY_PS5 && !UNITY_EDITOR
            bool was=left?heldL2:heldR2;bool held=Input.GetAxisRaw(left?"STM_L2":"STM_R2")>(was?.35f:.55f);
            if(left)heldL2=held;else heldR2=held;return held&&!was;
#else
            return Input.GetKeyDown(left?leftTrigger:rightTrigger);
#endif
        }
        public void NavigatePage(int step)
        {
            if(MenuVisible)return;
            if(screen!=PreviewScreen.Library||confirming||SortMenuOpen||search!=null&&search.isFocused)return;
            int next=Mathf.Clamp(page+step,0,Mathf.Max(0,(visibleGames.Count-1)/PageSize));
            if(next!=page)ChangePage(step);
        }
        public void ConfirmSelection()
        {
            if(MenuVisible){ConfirmMenu();return;}
            var current=EventSystem.current==null?null:EventSystem.current.currentSelectedGameObject;
            var control=current==null?null:current.GetComponent<PreviewControl>();
            if(!confirming&&screen==PreviewScreen.TrophyRestore&&control!=null&&control.group=="rows"){ReviewTrophyRestore();return;}
            if(screen==PreviewScreen.TrophyBackup&&control!=null&&control.group=="rows"){BeginTrophyBackup();return;}
            if(!confirming&&control!=null&&control.group=="rows"&&(screen==PreviewScreen.Saves||screen==PreviewScreen.Backup||screen==PreviewScreen.Restore)){ConfirmSaveOperation();return;}
            if(control!=null&&control.IsInteractable())control.onClick.Invoke();
        }
        public void NavigateShoulder(int step)
        {
            if(MenuVisible)return;
            if(confirming||SortMenuOpen)return;
            if(screen==PreviewScreen.Trophies&&!Game.HasTrophies)return;
            if(screen==PreviewScreen.Library){SetSection(section+step);return;}
            if(screen==PreviewScreen.Saves){if(Game.HasSaves&&slots.Length>0){SelectSaveAction(OperationSlots().Any(s=>s.backupOnly)?1:(saveAction+step+3)%3);Focus(DefaultFocus());}return;}
            if(screen==PreviewScreen.Trophies||screen==PreviewScreen.Restore||screen==PreviewScreen.TrophyRestore)ChangeFilter((filter+step+3)%3);
            else if(screen==PreviewScreen.Backup||screen==PreviewScreen.TrophyBackup)ChangeFilter((filter+step+2)%2);
        }
        // Direction: 1 left, 2 right, 3 up, 4 down. Spatial groups keep focus and scroll stable.
        public void Navigate(int direction)
        {
            if(MenuVisible)return;
            var selectedObject=EventSystem.current==null?null:EventSystem.current.currentSelectedGameObject;
            var c=selectedObject==null?null:selectedObject.GetComponent<PreviewControl>();
            if(confirming){if(reviewScroll!=null&&(direction==3||direction==4)){float height=reviewScroll.content.rect.height-reviewScroll.viewport.rect.height;if(height>0)reviewScroll.verticalNormalizedPosition=Mathf.Clamp01(reviewScroll.verticalNormalizedPosition+(direction==3?1:-1)*72/height);}Focus("confirm-restore");return;}
            if(c==null){Focus(DefaultFocus());return;}
            if(IsSavePanel||screen==PreviewScreen.TrophyBackup||screen==PreviewScreen.TrophyRestore){
                if(c.group!="rows"){Focus(DefaultFocus());return;}
                if(direction==3||direction==4){var rows=controls.Where(b=>b.group=="rows"&&b.IsInteractable()).OrderBy(b=>b.index).ToArray();int n=System.Array.IndexOf(rows,c);int next=Mathf.Clamp(n+(direction==3?-1:1),0,rows.Length-1);if(next!=n)Focus(rows[next].key);}
                return;
            }
            if(SortMenuOpen){if(c.group!="sort-options")Focus("sort-option-"+sort);else if(direction==3||direction==4)Focus("sort-option-"+Mathf.Clamp(c.index+(direction==3?-1:1),0,3));return;}
            if(c.group=="games"){
                if(direction==1||direction==2){int pos=visibleGames.IndexOf(selected)+(direction==1?-1:1);if(pos>=0&&pos<visibleGames.Count){selected=visibleGames[pos];if(pos/PageSize!=page){page=pos/PageSize;Draw();}else Focus("game-"+selected);}}
                else if(direction==3)Focus(c.index==PageSize-1?"sort":"search");return;
            }
            if(c.group=="tabs"){
                if(direction==1||direction==2)Focus("section-"+Mathf.Clamp(c.index+(direction==1?-1:1),0,2));else if(direction==4)Focus("search");return;
            }
            if(c.group=="rows"){
                var rows=controls.Where(b=>b.group=="rows"&&b.IsInteractable()).OrderBy(b=>b.index).ToArray();int n=System.Array.IndexOf(rows,c);
                if(direction==3||direction==4){int next=n+(direction==3?-1:1);if(next>=0&&next<rows.Length)Focus(rows[next].key);else if(next<0&&controls.Any(b=>b.group=="filters"))Focus("filter-"+filter);}
                else if(direction==2){var action=controls.FirstOrDefault(b=>b.group=="side"&&b.IsInteractable());if(action!=null)Focus(action.key);}return;
            }
            if(c.group=="side"){
                if(direction==1){if(c.index>0)Focus(controls.First(b=>b.group=="side"&&b.index==c.index-1).key);else Focus(DefaultFocus());}
                else if(direction==2){var next=controls.FirstOrDefault(b=>b.group=="side"&&b.index==c.index+1);if(next!=null)Focus(next.key);}
                else if(direction==3)Focus(DefaultFocus());return;
            }
            if(c.group=="filters"){
                if(direction==4){var first=controls.FirstOrDefault(b=>b.group=="rows");if(first!=null)Focus(first.key);else if(screen==PreviewScreen.Trophies){var action=controls.FirstOrDefault(b=>b.group=="side"&&b.IsInteractable());if(action!=null)Focus(action.key);}}else if(direction==1||direction==2){var options=controls.Where(b=>b.group=="filters").ToList();int next=Mathf.Clamp(options.IndexOf(c)+(direction==1?-1:1),0,options.Count-1);if(screen==PreviewScreen.Trophies&&direction==2&&options.IndexOf(c)==options.Count-1){var action=controls.FirstOrDefault(b=>b.group=="side"&&b.IsInteractable());if(action!=null){Focus(action.key);return;}}Focus(options[next].key);}return;
            }
            if(c.group=="tools"){
                if(direction==3){Focus(c.group=="tools"?"section-"+section:DefaultFocus());return;}
                var peers=controls.Where(b=>b.group==c.group&&b.IsInteractable()).OrderBy(b=>((RectTransform)b.transform).anchoredPosition.x).ToList();
                if(direction==1||direction==2){int next=Mathf.Clamp(peers.IndexOf(c)+(direction==1?-1:1),0,peers.Count-1);Focus(peers[next].key);}else if(c.group=="tools")Focus(DefaultFocus());return;
            }
            Focus(DefaultFocus());
        }
    }
}
