using UnityEngine;
using UnityEngine.UI;

namespace SaveToolManager
{
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class PreviewRounded : MaskableGraphic
    {
        public float radius=12, borderWidth;
        public Color borderColor=new Color(.75f,.88f,1,.2f);

        // Stencil writes use Unity's standard UI shader. Visible surfaces use the
        // analytic shader, so masking and antialiasing do not depend on each other.
        public override Material material
        {
            get {return GetComponent<Mask>()!=null?defaultGraphicMaterial:base.material;}
            set {base.material=value;}
        }
        void PopulateStencil(VertexHelper mesh,Rect r,float rad)
        {
            var centers=new[]{new Vector2(r.xMax-rad,r.yMax-rad),new Vector2(r.xMin+rad,r.yMax-rad),new Vector2(r.xMin+rad,r.yMin+rad),new Vector2(r.xMax-rad,r.yMin+rad)};
            mesh.AddVert(r.center,color,Vector2.zero);
            for(int corner=0;corner<4;corner++)for(int step=0;step<33;step++){
                float angle=(corner*90+step*90f/32)*Mathf.Deg2Rad;
                mesh.AddVert(centers[corner]+new Vector2(Mathf.Cos(angle),Mathf.Sin(angle))*rad,color,Vector2.zero);
            }
            for(int i=0;i<132;i++)mesh.AddTriangle(0,i+1,(i+1)%132+1);
        }
        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            Rect r=rectTransform.rect;
            if(r.width<=0||r.height<=0)return;
            float rad=Mathf.Clamp(radius,0,Mathf.Min(r.width,r.height)/2);
            if(GetComponent<Mask>()!=null){PopulateStencil(mesh,r,rad);return;}
            float padding=1.5f/(canvas!=null?Mathf.Max(.1f,canvas.scaleFactor):1);
            var shape=new Vector4(r.width/2,r.height/2,rad,Mathf.Max(0,borderWidth));
            Vector2[] positions={new Vector2(r.xMin-padding,r.yMin-padding),new Vector2(r.xMin-padding,r.yMax+padding),new Vector2(r.xMax+padding,r.yMax+padding),new Vector2(r.xMax+padding,r.yMin-padding)};
            foreach(var point in positions){
                var v=UIVertex.simpleVert;v.position=point;v.color=color;
                v.uv0=point-r.center;v.uv1=shape;v.uv2=new Vector4(borderColor.r,borderColor.g,borderColor.b,borderColor.a);
                mesh.AddVert(v);
            }
            mesh.AddTriangle(0,1,2);mesh.AddTriangle(2,3,0);
        }
    }
}
