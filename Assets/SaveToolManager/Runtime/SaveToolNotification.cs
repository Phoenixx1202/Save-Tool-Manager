using UnityEngine;

namespace SaveToolManager
{
    public sealed partial class SaveToolCanvas
    {
        string notificationMessage;
        float notificationStarted;
        CanvasGroup notification;
        const float NotificationDuration=5.5f;

        void RemoveNotification()
        {
            if(notification==null)return;
            notification.gameObject.SetActive(false);
            if(Application.isPlaying)Destroy(notification.gameObject);else DestroyImmediate(notification.gameObject);
            notification=null;
        }

        void ShowNotification(string message)
        {
            notificationMessage=message;
            notificationStarted=Time.unscaledTime;
            DrawNotification();
        }
        void DrawNotification()
        {
            RemoveNotification();
            if(root==null||string.IsNullOrEmpty(notificationMessage)||Time.unscaledTime-notificationStarted>=NotificationDuration)return;
            var panel=Surface(root,"Operation notification",1276,38,560,108,new Color(.065f,.09f,.12f,.98f),18,1);
            notification=panel.gameObject.AddComponent<CanvasGroup>();
            notification.interactable=false;notification.blocksRaycasts=false;
            var rect=(RectTransform)panel.transform;
            Surface(rect,"Icon background",20,28,52,52,new Color(.72f,.87f,.9f,.08f),14);
            Glyph(rect,"save",32,40,28);
            Label(rect,"Notification message",notificationMessage,92,18,444,72,21,White,TextAnchor.MiddleLeft,false);
            TickNotification();
        }
        void TickNotification()
        {
            float age=Time.unscaledTime-notificationStarted;
            if(age>=NotificationDuration){
                notificationMessage=null;
                RemoveNotification();
                return;
            }
            if(notification==null)return;
            float enter=Mathf.SmoothStep(0,1,Mathf.Clamp01(age/.28f));
            float leave=Mathf.SmoothStep(0,1,Mathf.Clamp01((age-(NotificationDuration-.35f))/.35f));
            notification.alpha=enter*(1-leave);
            ((RectTransform)notification.transform).anchoredPosition=new Vector2(1276+32*(1-enter)+16*leave,-38);
            notification.transform.SetAsLastSibling();
        }
    }
}
