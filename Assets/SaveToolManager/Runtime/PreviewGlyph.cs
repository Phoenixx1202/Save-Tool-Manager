using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace SaveToolManager
{
    // These textures are rasterized from the prototype's original SVG paths at 16x.
    // Trilinear mip filtering preserves the original rounded stroke at small UI sizes.
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class PreviewGlyph : MaskableGraphic
    {
        public string glyph="save";
        [SerializeField] Texture2D artwork;
        static readonly Dictionary<string,Texture2D> Cache=new Dictionary<string,Texture2D>();
        public static void Preload(Texture2D[] textures)
        {
            foreach(var texture in textures!=null&&textures.Length>0?textures:Resources.LoadAll<Texture2D>("PreviewIcons"))if(texture!=null)Cache[texture.name]=texture;
        }
        public static Texture2D Artwork(string name){Texture2D texture;return Cache.TryGetValue(name,out texture)?texture:null;}
        public override Texture mainTexture {get{return artwork!=null?artwork:Texture2D.whiteTexture;}}
        public void SetIcon(string name)
        {
            glyph=name;
            artwork=Artwork(name);
            SetAllDirty();
        }
        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();if(artwork==null)return;
            Rect r=rectTransform.rect;float side=Mathf.Min(r.width,r.height);
            Vector2 center=r.center;
            Vector2[] pos={center+new Vector2(-side,-side)/2,center+new Vector2(-side,side)/2,center+new Vector2(side,side)/2,center+new Vector2(side,-side)/2};
            Vector2[] uv={Vector2.zero,Vector2.up,Vector2.one,Vector2.right};
            for(int i=0;i<4;i++)mesh.AddVert(pos[i],color,uv[i]);
            mesh.AddTriangle(0,1,2);mesh.AddTriangle(2,3,0);
        }
    }
}
