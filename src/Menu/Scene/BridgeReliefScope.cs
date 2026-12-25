using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Gfl2.MainMenu
{
    internal sealed partial class BridgeSceneStage
    {
        // A read-only copy of the derived terrain, for the information panel.
        // No change to the map surface, its transform or its selectable markers.
        internal float ScopeHeight(float x,float y)
        {
            if(_heights==null || x<0||x>1||y<0||y>1)return 0;
            int i=Mathf.Min(Segments-1,(int)(x*Segments)),j=Mathf.Min(Segments-1,(int)(y*Segments));
            int start=j*(Segments+1)+i;
            float u=x*Segments-i,v=y*Segments-j;
            return Mathf.Lerp(Mathf.Lerp(_heights[start],_heights[start+1],u),
                Mathf.Lerp(_heights[start+Segments+1],_heights[start+Segments+2],u),v);
        }
        internal Vector2 ScopePoint(HoloSectorNode site)
        {
            var p=new Vector2(site.NormX,site.NormY);
            return _mapInset.width>.5f?_mapInset.min+Vector2.Scale(p,_mapInset.size):p;
        }
        internal string[] RosterImages()
        {
            var ids=ResolveActiveEscortChoiceIds(out _);
            for(int i=0;i<ids.Length;i++){
                if(string.IsNullOrEmpty(ids[i]))continue;
                int k=ids[i].LastIndexOf('.');
                ids[i]=k<=0?null:ids[i].Substring(0,k);
            }
            return ids;
        }
    }

    internal sealed class BridgeReliefScope : MaskableGraphic
    {
        public BridgeReliefScope(IntPtr ptr) : base(ptr) { }
        private BridgeSceneStage _stage;
        private HoloSectorNode _focus;
        private IReadOnlyList<HoloSectorNode> _sites;
        private const int U=47,V=22;
        private readonly Vector2[] _samples=new Vector2[(U+1)*(V+1)];
        private readonly float[] _h=new float[(U+1)*(V+1)];
        private bool _sampled;
        public void Set(BridgeSceneStage owner,IReadOnlyList<HoloSectorNode> sites,HoloSectorNode focus)
        {
            _stage=owner;_sites=sites;_focus=focus;raycastTarget=false;SetVerticesDirty();
        }
        private void Update(){
            if(!_sampled && _stage && _stage.RegionReady)SetVerticesDirty();
        }
        private static void Draw(VertexHelper v,Vector2 a,Vector2 b,float w,Color col)
        {
            var side=b-a;
            var q=new Vector2(-side.y,side.x).normalized*(w*.5f);
            int n=v.currentVertCount;
            v.AddVert(a+q,col,Vector2.zero);v.AddVert(b+q,col,Vector2.zero);
            v.AddVert(b-q,col,Vector2.zero);v.AddVert(a-q,col,Vector2.zero);
            v.AddTriangle(n,n+1,n+2);v.AddTriangle(n,n+2,n+3);
        }
        private static void Dot(VertexHelper v,Vector2 at,float radius,Color color){
            float prev=0;Vector2 p=at+Vector2.right*radius;
            for(int i=1;i<=18;i++){
                prev=i*(6.2831853f/18);
                Vector2 q=at+new Vector2(Mathf.Cos(prev),Mathf.Sin(prev))*radius;
                Draw(v,p,q,1.22f,color);
                p=q;
            }
        }
        public override void OnPopulateMesh(Mesh m)
        {
            useLegacyMeshGeneration = false;
            var vh = new VertexHelper();
            try { OnPopulateMesh(vh); vh.FillMesh(m); }
            finally { vh.Dispose(); }
        }
        public override void OnPopulateMesh(VertexHelper v){
            v.Clear();
            if(!_stage||_sites==null)return;
            _sampled=_stage.RegionReady;
            Rect bounds=rectTransform.rect;
            Vector2 target=_focus==null?new Vector2(.5f,.5f):_stage.ScopePoint(_focus);
            float span=_focus==null?1.12f:.54f;
            float vertical=span*.83f;
            Vector2 Project(float x,float y,float z){
                float u=(x-target.x)/span,vv=(y-target.y)/vertical;
                return new Vector2(bounds.center.x+(u*.79f+vv*.17f)*bounds.width,
                    bounds.yMin+(.38f+vv*.54f-u*.084f+z*.42f)*bounds.height);
            }
            const int width=U+1;
            for(int j=0;j<=V;j++)for(int i=0;i<=U;i++){
                float x=target.x+((float)i/U-.5f)*span;
                float y=target.y+((float)j/V-.5f)*vertical;
                int k=j*width+i;
                float h=_h[k]=_stage.ScopeHeight(x,y);
                _samples[k]=Project(x,y,h);
                var tone=Color.Lerp(new Color(.02f,.113f,.15f,.44f),new Color(.06f,.61f,.724f,.92f),h);
                v.AddVert(_samples[k],tone,Vector2.zero);
                if(j==0||i==0)continue;
                v.AddTriangle(k-width-1,k-1,k);v.AddTriangle(k-width-1,k,k-width);
            }
            for(int j=0;j<=V;j++)for(int i=0;i<=U;i++){
                int k=j*width+i;
                float height=_h[k];
                var c=new Color(.12f+.26f*height,.68f+.24f*height,.875f,.20f+.53f*height);
                if(i>0)Draw(v,_samples[k-1],_samples[k],.8f,c);
                c.a*=.48f;
                if(j>0&&(i%2)==0)Draw(v,_samples[k-width],_samples[k],.73f,c);
                if(j==0&&i%3==0){
                    var top=_samples[k];c.a=.34f;Draw(v,top,top-Vector2.up*(4+height*14),.8f,c);
                }
            }
            foreach(var node in _sites){
                var point=_stage.ScopePoint(node);
                if(Mathf.Abs(point.x-target.x)>.48f*span || Mathf.Abs(point.y-target.y)>.46f*vertical)continue;
                var p=Project(point.x,point.y,_stage.ScopeHeight(point.x,point.y));
                bool chosen=node==_focus;
                float radius=chosen?6:2;
                var ink=node.Locked?new Color(.64f,.70f,.72f,.9f):
                    chosen?new Color(1,.68f,.274f):new Color(.72f,.98f,1,_focus==null?.96f:.49f);
                Dot(v,p,radius,ink);
                if(!chosen)continue;
                var glow=ink;glow.a=.42f;
                Dot(v,p,radius+5,glow);
                Draw(v,p-Vector2.up*2,p+Vector2.up*2,3f,ink);
                Draw(v,p+Vector2.up*5,p+Vector2.up*24,1.2f,ink);
                Draw(v,p+Vector2.up*24,p+Vector2.up*24+Vector2.right*15,1.4f,ink);
            }
        }
    }
}
