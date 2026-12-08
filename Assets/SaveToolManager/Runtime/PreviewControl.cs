using System;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;

namespace SaveToolManager
{
    public sealed class PreviewControl : Button
    {
        public string key, group;public int index;public bool hintOnly;
        public Action focused;public bool current;bool hasFocus;
        public PreviewRounded surface,focusOutline;public Color baseColor;
        public void Mark(bool value){current=value;Refresh();}
        void Refresh(){if(focusOutline!=null)focusOutline.gameObject.SetActive(hasFocus&&IsInteractable());if(surface==null)return;bool f=hasFocus;surface.borderWidth=f?2:current?1:0;surface.borderColor=f?new Color(.85f,.96f,1):new Color(.74f,.90f,.95f,.55f);surface.color=current?Color.Lerp(baseColor,new Color(.4f,.6f,.7f,1),.18f):baseColor;surface.SetVerticesDirty();}
        public override void OnSelect(BaseEventData e){if(hintOnly)return;base.OnSelect(e);hasFocus=true;Refresh();if(focused!=null)focused();}
        public override void OnPointerDown(PointerEventData e){if(hintOnly)return;base.OnPointerDown(e);}
        public override void OnDeselect(BaseEventData e){base.OnDeselect(e);hasFocus=false;Refresh();}
    }

}
