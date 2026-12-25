using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Gfl2.MainMenu
{
    // Drawn within the original 136 x 136 terminal dial. A point is returned on
    // the passage of the beam, then decays over time until the next revolution.
    internal sealed class BridgeSweep : MaskableGraphic
    {
        public BridgeSweep(System.IntPtr ptr) : base(ptr) { }
        const float Tau=Mathf.PI*2f;
        const float Cycle=4.8f;
        const float Radius=66.8f;
        internal List<HoloSectorNode> Sites;
        private float angle,redraw;
        private static readonly Color32 Echo=new Color32(126,249,253,255);
        private static readonly Color32 Rim=new Color32(183,255,255,255);
        private static readonly Color32 Ocean=new Color32(39,186,213,255);
        private static Vector2 Vector(float a)=>new Vector2(Mathf.Sin(a),Mathf.Cos(a));
        private void Update()
        {
            float t=Time.unscaledTime;
            if(t<redraw || canvasRenderer.cull)return;
            redraw=t+1f/60f;
            angle=Mathf.Repeat(t,Cycle)*Tau/Cycle;
            SetVerticesDirty();
        }
        private static Color32 Alpha(Color32 c,float a){c.a=(byte)(Mathf.Clamp01(a)*255);return c;}
        private static void Vertex(VertexHelper v,Vector2 p,Color32 c,float a)=>v.AddVert(p,Alpha(c,a),Vector2.zero);
        private static void Fan(VertexHelper v,Vector2 center,Vector2 a,Vector2 b,Color32 c,float strength,float edgeA,float edgeB)
        {
            int n=v.currentVertCount;
            Vertex(v,center,c,strength);Vertex(v,a,c,edgeA);Vertex(v,b,c,edgeB);
            v.AddTriangle(n,n+1,n+2);
        }
        private static void Spot(VertexHelper v,Vector2 p,float r,float fade,Color32 color)
        {
            int n=v.currentVertCount;
            Vertex(v,p,color,fade);
            for(int i=0;i<12;i++)Vertex(v,p+Vector(i*Tau/12)*r,color,0);
            for(int i=0;i<12;i++)v.AddTriangle(n,n+1+i,n+1+(i+1)%12);
        }
        private static void Wipe(VertexHelper v,Vector2 c,Vector2 d,float width,float alpha,Color32 col)
        {
            var n=new Vector2(d.y,-d.x)*width;
            int start=v.currentVertCount;
            Vertex(v,c+2.4f*d-n,col,alpha*.39f); Vertex(v,c+2.4f*d+n,col,alpha*.39f);
            Vertex(v,c+Radius*d+n,col,alpha); Vertex(v,c+Radius*d-n,col,alpha);
            v.AddTriangle(start,start+1,start+2);v.AddTriangle(start,start+2,start+3);
        }
        public override void OnPopulateMesh(Mesh m)
        {
            useLegacyMeshGeneration = false;
            var vh = new VertexHelper();
            try { OnPopulateMesh(vh); vh.FillMesh(m); }
            finally { vh.Dispose(); }
        }
        public override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            var center=rectTransform.rect.center;
            // An angular intensity falloff across the trail, without a second bright edge.
            const int steps=54;
            for(int i=0;i<steps;i++){
                float e0=1f-i/(float)steps,e1=1f-(i+1)/(float)steps;
                var a=center+Vector(angle-1.72f*(1-e0))*Radius;
                var b=center+Vector(angle-1.72f*(1-e1))*Radius;
                Fan(vh,center,a,b,Ocean,.084f*e0*e0,.52f*e0*e0,.52f*e1*e1);
            }
            var dir=Vector(angle);
            Wipe(vh,center,dir,2.9f,.085f,Echo);
            Wipe(vh,center,dir,1.42f,.23f,Echo);
            Wipe(vh,center,dir,.62f,.96f,Rim);
            Spot(vh,center+Radius*dir,5,.66f,Echo);
            if(Sites==null || Sites.Count==0)return;
            // Project the current host's map locations. This display never reads live entities.
            Vector2 lo=Vector2.one,hi=Vector2.zero;
            float span=.001f;
            for(int i=0;i<Sites.Count;i++){
                var item=Sites[i];
                var p=new Vector2(item.NormX,item.NormY);
                lo=Vector2.Min(lo,p);hi=Vector2.Max(hi,p);
            }
            Vector2 mid=(lo+hi)*.5f;
            for(int i=0;i<Sites.Count;i++){
                var site=Sites[i];
                span=Mathf.Max(span,(new Vector2(site.NormX,site.NormY)-mid).sqrMagnitude);
            }
            float fit=.88f*Radius/Mathf.Sqrt(span);
            for(int i=0;i<Sites.Count && i<128;i++){
                var site=Sites[i];if(site.Locked)continue;
                var offset=(new Vector2(site.NormX,site.NormY)-mid)*fit;
                if(offset.sqrMagnitude<23)continue;
                float bearing=Mathf.Atan2(offset.x,offset.y);
                float age=Mathf.Repeat(angle-bearing,Tau)*Cycle/Tau;
                float after=Mathf.Exp(-age*1.76f);
                if(after<.026f)continue;
                var p=offset+center;
                Spot(vh,p,4.8f+2.5f*after,.45f*after,Echo);
                Spot(vh,p,2.64f,1.3f*Mathf.Sqrt(after),Rim);
                if(age<.38f){
                    float f=1-age/.38f;
                    var tangent=new Vector2(offset.y,-offset.x).normalized;
                    Spot(vh,p+tangent*1.9f,1.9f,.85f*f,Echo);
                    Spot(vh,p-tangent*1.9f,1.9f,.85f*f,Echo);
                }
            }
        }
    }
}
