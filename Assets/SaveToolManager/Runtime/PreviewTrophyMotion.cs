using UnityEngine;

namespace SaveToolManager
{
    // Matches cup-enter (.55s ease), cup-float (5s ease-in-out), and
    // cup-shine (6s ease-in-out) in prototype/dist/style.css.
    public sealed class PreviewTrophyMotion : MonoBehaviour
    {
        public float delay;
        public bool earned;
        public RectTransform icon, shadow, shine;
        public CanvasGroup entry;
        Vector3 origin, iconOrigin, shadowOrigin;
        float started;bool initialized;

        void Start(){Initialize();}
        public void Initialize()
        {
            if(initialized)return;initialized=true;
            origin=transform.localPosition;iconOrigin=icon.localPosition;
            shadowOrigin=shadow.localPosition;started=Time.unscaledTime;
        }
        public static float Ease(float t,float x1,float y1,float x2,float y2)
        {
            t=Mathf.Clamp01(t);float lo=0,hi=1,u=t;
            for(int i=0;i<12;i++){u=(lo+hi)*.5f;float x=3*(1-u)*(1-u)*u*x1+3*(1-u)*u*u*x2+u*u*u;if(x<t)lo=u;else hi=u;}
            return 3*(1-u)*(1-u)*u*y1+3*(1-u)*u*u*y2+u*u*u;
        }
        void Update(){RenderAt(Time.unscaledTime-started);}
        public void RenderAt(float elapsed)
        {
            Initialize();float t=elapsed-delay;
            float enter=Ease(t/.55f,.25f,.1f,.25f,1);
            entry.alpha=t<0?0:enter;
            transform.localPosition=origin-Vector3.up*(8*(1-enter));
            if(!earned){shine.gameObject.SetActive(false);return;}
            float phase=Mathf.Repeat(Mathf.Max(0,t),5)/5;
            float floatEase=Ease(phase<.5f?phase*2:(1-phase)*2,.42f,0,.58f,1);
            icon.localPosition=iconOrigin+Vector3.up*(3*floatEase);
            icon.localRotation=Quaternion.Euler(0,0,3-6*floatEase);
            shadow.localPosition=shadowOrigin+Vector3.up*(3*floatEase);
            shadow.localRotation=icon.localRotation;
            float cycle=Mathf.Repeat(Mathf.Max(0,t),6)/6;
            float sweep=Ease(Mathf.InverseLerp(.65f,.9f,cycle),.42f,0,.58f,1);
            shine.anchoredPosition=new Vector2(-17.4f+Mathf.Lerp(-1.2f,1.2f,sweep)*92.8f,18.6f);
            shine.gameObject.SetActive(t>=0&&cycle>=.65f&&cycle<=.9f);
        }
    }
}
