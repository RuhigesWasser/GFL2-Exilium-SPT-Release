using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;

namespace Gfl2.MainMenu
{
    // The same canvas mesh is used for labels, leaders and the navigation
    // surfaces. All sizes are in the scalable HUD's local coordinates.
    internal sealed class BridgeChartGraphic : MaskableGraphic, IPointerEnterHandler, IPointerExitHandler
    {
        public BridgeChartGraphic(System.IntPtr ptr) : base(ptr) { }
        internal enum Form { Panel, Row, Tag, Lock, Target, Arrow, Clock, Rule, Marker, Signal,
            Search, Clear, Platter
        }
        internal Form Style;
        internal Color Edge,Accent;
        internal float Cut;
        internal bool Chosen;
        private Sprite _art;
        public override Texture mainTexture=>_art!=null?_art.texture:(Texture)Texture2D.whiteTexture;
        internal void Artwork(Sprite art){
            if(_art==art)return;
            _art=art;SetMaterialDirty();SetVerticesDirty();
        }
        internal System.Action<bool> Pointed;
        public void OnPointerEnter(PointerEventData data)=>Pointed?.Invoke(true);
        public void OnPointerExit(PointerEventData data)=>Pointed?.Invoke(false);
        internal void Tint(Color face, Color border, Color accent,bool selected=false)
        {
            color=face;Edge=border;Accent=accent;Chosen=selected;
            SetVerticesDirty();
        }
        private static void Quad(VertexHelper vh,Vector2 a,Vector2 b,Vector2 c,Vector2 d,Color color)
        {
            int i=vh.currentVertCount;
            vh.AddVert(a,color,Vector2.zero);vh.AddVert(b,color,Vector2.zero);
            vh.AddVert(c,color,Vector2.zero);vh.AddVert(d,color,Vector2.zero);
            vh.AddTriangle(i,i+1,i+2);vh.AddTriangle(i,i+2,i+3);
        }
        private static void Stroke(VertexHelper vh,Vector2 a,Vector2 b,float width,Color color)
        {
            var delta=b-a;
            if(delta.sqrMagnitude<.001f)return;
            var r=new Vector2(-delta.y,delta.x).normalized*(width*.5f);
            Quad(vh,a-r,b-r,b+r,a+r,color);
        }
        private static void Ring(VertexHelper vh,Vector2 c,float r,float from,float to,Color col,float w=1.5f)
        {
            int count=Mathf.CeilToInt(Mathf.Abs(to-from)*r*.75f)+1;
            Vector2 At(float a)=>c+new Vector2(Mathf.Cos(a),Mathf.Sin(a))*r;
            var p=At(from);
            for(int i=1;i<=count;i++){
                var q=At(Mathf.Lerp(from,to,i/(float)count));Stroke(vh,p,q,w,col);p=q;
            }
        }
        public override void OnPopulateMesh(Mesh m)
        {
            useLegacyMeshGeneration = false;
            var vh = new VertexHelper();
            try { OnPopulateMesh(vh); vh.FillMesh(m); }
            finally { vh.Dispose(); }
        }
        public override void OnPopulateMesh(VertexHelper v)
        {
            v.Clear();
            var r=rectTransform.rect;
            if(_art){
                v.AddVert(r.min,Color.white,new Vector2(0,0));
                v.AddVert(new Vector3(r.xMin,r.yMax,0),Color.white,new Vector2(0,1));
                v.AddVert(r.max,Color.white,Vector2.one);
                v.AddVert(new Vector3(r.xMax,r.yMin,0),Color.white,new Vector2(1,0));
                v.AddTriangle(0,1,2);v.AddTriangle(0,2,3);
                return;
            }
            Vector2 c=r.center;
            float left=r.xMin,bottom=r.yMin,right=r.xMax,top=r.yMax;
            float radius=Mathf.Min(r.width,r.height)*.5f;
            Vector2 P(float x,float y)=>c+new Vector2(x,y);
            void Line(float ax,float ay,float bx,float by,float w)=>Stroke(v,P(ax,ay),P(bx,by),w,color);
            switch(Style){
                case Form.Search:
                    Ring(v,P(-2.5f,2.5f),7f,0,Mathf.PI*2,color,2f);
                    Line(2.5f,-2.5f,10,-10,2f);return;
                case Form.Clear:
                    Line(-7,7,7,-7,2f);Line(-7,-7,7,7,2f);return;
                case Form.Platter:
                    // The ticks stay fixed. Only the transparent record above the spindle turns.
                    Ring(v,c,radius-7,0,2*Mathf.PI,color,.85f);
                    Ring(v,c,25,0,2*Mathf.PI,color,1f);
                    Ring(v,c,8,0,2*Mathf.PI,Edge,2.5f);
                    for(int i=0;i<60;i++){
                        float angle=i*Mathf.PI/30f;
                        var tick=new Vector2(Mathf.Cos(angle),Mathf.Sin(angle));
                        Stroke(v,c+tick*(radius-5),c+tick*(radius-(i%5==0?0:3)),i%5==0?1.6f:.85f,i==15?Accent:Edge);
                    }
                    return;
                case Form.Lock:
                    Ring(v,P(0,1),4.5f,0,Mathf.PI,color,1.65f);
                    Quad(v,P(-6,-7),P(-6,1),P(6,1),P(6,-7),color);
                    Stroke(v,P(0,-2),P(0,-5),2,new Color(.023f,.052f,.078f,.96f));return;
                case Form.Arrow:
                    Line(-3,7,4,0,2.5f);Line(4,0,-3,-7,2.5f);return;
                case Form.Clock:
                    Ring(v,c,8,0,Mathf.PI*2,color);
                    Line(0,5,0,0,1.7f);Line(0,0,4,-2.5f,1.7f);return;
                case Form.Target:
                case Form.Marker:
                    bool badge=Style==Form.Target;
                    float b=badge?radius*.67f:Chosen?10f:8f;
                    if(badge){
                        for(int i=0;i<4;i++)Ring(v,c,radius*.93f,(i+.06f)*1.5708f,(i+.45f)*1.5708f,color,1.35f);
                    }
                    else{
                        float outer=Chosen?18f:14f;
                        for(int part=0;part<4;part++){
                            float a0=part*1.5707963f+.14f;
                            Ring(v,c,outer,a0,a0+1.27f,Edge,Chosen?1.7f:1.05f);
                            var side=new Vector2(Mathf.Cos(a0-.14f),Mathf.Sin(a0-.14f));
                            Stroke(v,c+side*(outer-.8f),c+side*(outer+3.2f),1.25f,color);
                        }
                        Quad(v,P(-b,0),P(0,b),P(b,0),P(0,-b),new Color(.01f,.035f,.056f,.97f));
                    }
                    Line(-b,0,0,b,2);Line(0,b,b,0,2);Line(b,0,0,-b,2);Line(0,-b,-b,0,2);
                    b*=.4f;
                    Quad(v,P(-b,0),P(0,b),P(b,0),P(0,-b),color);return;
                case Form.Signal:
                    for(int i=0;i<5;i++)Line(-10+5*i,-6,-10+5*i,-2+2*i,2.5f);return;
                case Form.Rule:
                    Quad(v,r.min,new Vector2(left,top),r.max,new Vector2(right,bottom),color);return;
            }
            if(Style==Form.Tag && name.StartsWith("Locator_",System.StringComparison.Ordinal)){
                float brightness=Chosen?1f:.57f;
                Vector2 L(float x,float y)=>new Vector2(left+x,top-y);
                var bg=new Color(.008f,.016f,.026f,.46f);
                Quad(v,L(-1,3),L(-1,r.height+2),L(r.width-7,r.height+2),L(r.width,3),bg);
                Quad(v,L(0,0),L(0,r.height),L(r.width-9,r.height),L(r.width-1,0),color);
                Quad(v,L(r.width-11,0),L(r.width-10,r.height),L(r.width,r.height-8),L(r.width,0),color);
                var glow=Accent;glow.a=.13f*brightness;
                Quad(v,L(1,1),L(1,r.height-1),L(13,r.height-1),L(24,1),glow);
                Stroke(v,L(0,0),L(r.width,0),1f,Edge);Stroke(v,L(0,0),L(0,r.height),1f,Edge);
                Stroke(v,L(0,r.height),L(r.width-9,r.height),1f,Edge);
                Stroke(v,L(r.width-9,r.height),L(r.width,r.height-8),1.3f,Accent);
                Stroke(v,L(r.width,r.height-8),L(r.width,0),1f,Edge);
                Stroke(v,L(2.2f,4),L(2.2f,17),2.6f,Accent);
                Stroke(v,L(r.width-20,1.4f),L(r.width-6,1.4f),1.5f,Accent);
                return;
            }
            float cut=Mathf.Min(radius,Cut);
            Vector2 a=new Vector2(left,bottom),t=new Vector2(left,top),d=new Vector2(right,bottom+cut),e=new Vector2(right-cut,bottom);
            Color c1=color;
            if(Style==Form.Panel)c1=new Color(color.r*1.72f,color.g*1.59f,color.b*1.43f,color.a);
            else if(Style==Form.Tag)c1=new Color(color.r*1.1f,color.g*1.25f,color.b*1.23f,color.a);
            v.AddVert(a,color,Vector2.zero);v.AddVert(t,c1,Vector2.zero);v.AddVert(r.max,c1,Vector2.zero);
            v.AddVert(d,color,Vector2.zero);v.AddVert(e,color,Vector2.zero);
            v.AddTriangle(0,1,2);v.AddTriangle(0,2,3);v.AddTriangle(0,3,4);
            if(Edge.a>.001f){
                Stroke(v,a,t,1,Edge);Stroke(v,t,r.max,1,Edge);Stroke(v,r.max,d,1,Edge);
                Stroke(v,d,e,1.3f,Edge);Stroke(v,e,a,1,Edge);
            }
            if(Accent.a>.001f){
                if(Style==Form.Panel)Stroke(v,t,t+Vector2.right*Mathf.Min(67,r.width),3,Accent);
                else Stroke(v,a+new Vector2(1.6f,1),t+new Vector2(1.6f,-1),3.2f,Accent);
            }
        }
    }
}
