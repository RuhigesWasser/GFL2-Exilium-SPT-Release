using System;
using System.Collections.Generic;
using System.Reflection;
using EFT.UI.Screens;
using EFT.UI.Matchmaker;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace Gfl2.MainMenu
{
    internal sealed partial class BridgeSceneStage
    {
        private const int FieldSize=640, Segments=192, MarkerSize=512;
        private const float ChartWidth=2.192f, ChartDepth=3.10f;
        private Transform _regionParent;
        private Material _region;
        private Texture2D _markers;
        private int _markerLayout;
        private Rect _mapInset;
        private float[] _heights;
        private float _nextRegionAttempt;
        private bool _regionFailed;
        internal bool RegionReady=>_region!=null;

        // Reuse the registered screen's map image, even before its first Show.
        // The native Location.RelativeMapPos is in the slightly smaller child
        // rectangle. Read that transform rather than normalising by the set of
        // unlocked locations, which changes with progression.
        private bool FindRegion(out Image image)
        {
            image=null;
            var host=EftScreenManager.Instance;
            if(host==null || !host.TryGetScreen(EEftScreenType.SelectLocation,out var screen))return false;
            var map=screen!=null ? screen.TryCast<MatchMakerSelectionLocationScreen>() : null;
            if(map==null)return false;
            var area=map._locationButtonsContainer ? map._locationButtonsContainer.GetComponent<RectTransform>() : null;
            if(!area)return false;
            for(var p=area.parent;p && p!=screen.transform;p=p.parent){
                var i=p.GetComponent<Image>();
                if(!i || !i.sprite || i.sprite.rect.width<256)continue;
                image=i;break;
            }
            if(!image || !image.mainTexture)return false;
            var r=image.rectTransform;
            if(r.rect.width<=1 || r.rect.height<=1 || area.rect.width<=1 || area.rect.height<=1)return false;
            Vector2 a=r.InverseTransformPoint(area.TransformPoint(area.rect.min));
            Vector2 b=r.InverseTransformPoint(area.TransformPoint(area.rect.max));
            a=Rect.PointToNormalized(r.rect,a);b=Rect.PointToNormalized(r.rect,b);
            _mapInset=Rect.MinMaxRect(a.x,a.y,b.x,b.y);
            return _mapInset.width>.5f && _mapInset.height>.5f;
        }

        // The relief is stylised relief derived at runtime from the same
        // image the client displays. It does not represent surveyed heights.
        private static Color32[] ReadField(Image image)
        {
            var prior=RenderTexture.active;
            var rt=RenderTexture.GetTemporary(FieldSize,FieldSize,0,RenderTextureFormat.ARGB32,RenderTextureReadWrite.Linear);
            Texture2D read=null;
            Material blitMat=null;
            try{
                var uv=UnityEngine.Sprites.DataUtility.GetOuterUV(image.overrideSprite?image.overrideSprite:image.sprite);
                bool fullUv=uv.x<=1e-4f && uv.y<=1e-4f && uv.z>=1f-1e-4f && uv.w>=1f-1e-4f;
                if(fullUv){
                    Graphics.Blit(image.mainTexture,rt);
                }else{
                    var sh=Shader.Find("Hidden/BlitCopy");
                    if(sh!=null){
                        blitMat=new Material(sh){hideFlags=HideFlags.HideAndDontSave};
                        blitMat.mainTextureScale=new Vector2(uv.z-uv.x,uv.w-uv.y);
                        blitMat.mainTextureOffset=new Vector2(uv.x,uv.y);
                        if(blitMat.HasProperty("_Color"))blitMat.SetColor("_Color",Color.white);
                        Graphics.Blit(image.mainTexture,rt,blitMat);
                    }else{
                        Graphics.Blit(image.mainTexture,rt);
                    }
                }
                RenderTexture.active=rt;
                read=new Texture2D(FieldSize,FieldSize,TextureFormat.RGBA32,false,true);
                read.ReadPixels(new Rect(0,0,FieldSize,FieldSize),0,0,false);
                return read.GetPixels32();
            }finally{
                RenderTexture.active=prior;
                RenderTexture.ReleaseTemporary(rt);
                if(read)Destroy(read);
                if(blitMat)Destroy(blitMat);
            }
        }

        private static float Average(double[] sums,int x,int y,int radius)
        {
            const int stride=FieldSize+1;
            int a=Math.Max(0,x-radius),b=Math.Max(0,y-radius);
            int c=Math.Min(FieldSize,x+radius+1),d=Math.Min(FieldSize,y+radius+1);
            return (float)((sums[c+d*stride]-sums[a+d*stride]-sums[c+b*stride]+sums[a+b*stride])/((c-a)*(d-b)));
        }

        private static byte Unorm(float f)=>(byte)(Mathf.Clamp01(f)*255f+.5f);
        private Texture2D MakeField(Color32[] data)
        {
            const int n=FieldSize, stride=n+1;
            var sums=new double[stride*stride];
            var hist=new int[256];
            int count=0,transparent=0;
            for(int i=0;i<data.Length;i++){
                var c=data[i];int l=((c.r*54+c.g*183+c.b*19)>>8);
                if(c.a<18)transparent++;
                if(l>2 && c.a>50){hist[l]++;count++;}
            }
            int high=255,bright=0;
            while(high>5 && bright<count*.035f)bright+=hist[high--];
            if(count<256)throw new InvalidOperationException("No usable region image");
            _log.LogInfo("[Bridge] Region field signal="+count+" p96="+high+" clear="+transparent);
            float scale=1f/(256f*high);
            var intensity=new float[n*n];
            for(int y=0;y<n;y++){
                double row=0;
                for(int x=0;x<n;x++){
                    int j=x+y*n;
                    var c=data[j];
                    float a=c.a*(1f/255);
                    float v=Mathf.Min(1.15f,(54*c.r+183*c.g+19*c.b)*scale)*a;
                    intensity[j]=v;
                    row+=v;
                    sums[(y+1)*stride+x+1]=sums[y*stride+x+1]+row;
                }
            }
            for(int y=0;y<n;y++)for(int x=0;x<n;x++){
                int j=x+y*n;
                float raw=intensity[j],detail=Average(sums,x,y,2),patch=Average(sums,x,y,8);
                float area=Average(sums,x,y,21);
                float margin=Math.Min(Math.Min(x,n-1-x),Math.Min(y,n-1-y))*(1f/19);
                float cover=Mathf.Clamp01((patch*.72f+detail*.28f-.055f)*4.5f)*Mathf.Clamp01(margin);
                float height=Mathf.Clamp01((area*.54f+patch*.34f+detail*.12f)*1.25f)*cover;
                float ink=Mathf.Clamp01(raw*.49f+Mathf.Max(0,raw-detail)*1.9f+Mathf.Abs(detail-patch)*.88f);
                float shore=Mathf.Clamp01((.19f-Mathf.Abs(patch-.19f))/.19f)*Mathf.Clamp01(6f*Mathf.Abs(area-detail));
                data[j]=new Color32(Unorm(height),Unorm(ink),Unorm(cover),Unorm(shore));
            }
            var tex=new Texture2D(n,n,TextureFormat.RGBA32,true,true){
                name="Bridge.RegionSignal",anisoLevel=6,filterMode=FilterMode.Trilinear,wrapMode=TextureWrapMode.Clamp
            };
            _textures.Add("@region",tex);
            tex.SetPixels32(data);tex.Apply(true,false);
            return tex;
        }

        private static Vector3 Surface(Vector2 uv,float height)
        {
            return new Vector3(-14.375f+(.5f-uv.y)*ChartDepth,-.172f+height*.205f,(uv.x-.5f)*ChartWidth);
        }
        private Mesh Relief(Texture2D signal)
        {
            const int n=Segments+1;
            var p=new Vector3[n*n];var uv=new Vector2[n*n];
            var index=new int[6*Segments*Segments];
            _heights=new float[n*n];
            for(int y=0,k=0;y<n;y++)for(int x=0;x<n;x++){
                int j=y*n+x;
                var q=new Vector2(x/(float)Segments,y/(float)Segments);
                float h=signal.GetPixelBilinear(q.x,q.y).r;
                uv[j]=q;_heights[j]=h;p[j]=Surface(q,h);
                if(x==Segments || y==Segments)continue;
                index[k++]=j;index[k++]=j+n;index[k++]=j+1;
                index[k++]=j+1;index[k++]=j+n;index[k++]=j+n+1;
            }
            var mesh=new Mesh{name="Bridge.TarkovRelief"};
            _meshes.Add(mesh);
            mesh.vertices=p;mesh.uv=uv;mesh.triangles=index;
            mesh.RecalculateNormals();mesh.RecalculateBounds();mesh.UploadMeshData(true);
            return mesh;
        }
        private Vector3 RegionPoint(Vector2 uv)
        {
            if(_heights==null)return Surface(uv,.38f);
            // Same triangle split as Relief. A bilinear approximation can
            // put the label anchor inside the mesh close to a ridge.
            float u=Mathf.Clamp01(uv.x)*Segments,v=Mathf.Clamp01(uv.y)*Segments;
            int x=Math.Min(Segments-1,(int)u),y=Math.Min(Segments-1,(int)v);
            u-=x;v-=y;
            int j=y*(Segments+1)+x;
            float a=_heights[j],b=_heights[j+1],c=_heights[j+Segments+1],d=_heights[j+Segments+2];
            float h=u+v<1f?a+(b-a)*u+(c-a)*v:d+(c-d)*(1-u)+(b-d)*(1-v);
            return Surface(uv,h);
        }
        internal void TryBuildRegion()
        {
            if(_region || !_regionParent || _regionFailed || Time.unscaledTime<_nextRegionAttempt)return;
            _nextRegionAttempt=Time.unscaledTime+1f;
            try{
                if(!FindRegion(out var image))return;
                if(!_shaders.TryGetValue("ElmoLounge/BridgeRegion",out var sh) || !sh || !sh.isSupported)
                    throw new InvalidOperationException("Missing relief shader");
                var clock=System.Diagnostics.Stopwatch.StartNew();
                var signal=MakeField(ReadField(image));
                var mesh=Relief(signal);
                signal.Apply(false,true);
                _markers=new Texture2D(MarkerSize,MarkerSize,TextureFormat.RGBA32,true,true){
                    name="Bridge.RegionMarks",filterMode=FilterMode.Trilinear,wrapMode=TextureWrapMode.Clamp,anisoLevel=4
                };
                _textures.Add("@regionMarks",_markers);
                var m=new Material(sh){name="Tarkov.Topography",renderQueue=3027};
                _materials.Add(m);
                m.SetTexture(BaseMapId,signal);
                m.SetTexture(BumpMapId,GetOrLoadTexture("BridgeTable_EffectLinear.rawtex"));
                m.SetTexture(RmoTexId,_markers);
                m.SetTexture(DissolveTexId,GetOrLoadTexture("BridgeTable_CutoffLinear.rawtex"));
                m.SetVector(BaseMapStId,new Vector4(1,1,0,0));
                m.SetVector(AoeSelectColorId,new Vector4(-2,-2,0,0));
                m.SetFloat(ConcealLerpId,0f);
                var go=new GameObject("Bridge.Region"){layer=BridgeLayer};
                go.transform.SetParent(_regionParent,false);
                go.AddComponent<MeshFilter>().sharedMesh=mesh;
                var draw=go.AddComponent<MeshRenderer>();
                draw.sharedMaterial=m;
                draw.shadowCastingMode=ShadowCastingMode.Off;draw.receiveShadows=false;
                draw.lightProbeUsage=LightProbeUsage.Off;draw.reflectionProbeUsage=ReflectionProbeUsage.Off;
                _region=m;
                try{AttachChartLight();}catch(Exception ex){_log?.LogWarning("[Bridge] Ceiling volume unavailable: "+ex.Message);}
                _log.LogInfo("[Bridge] Tarkov relief "+image.mainTexture.name+" inset="+_mapInset.ToString("F5")+" cells="+(Segments*Segments)+" "+clock.ElapsedMilliseconds+" ms");
            }catch(Exception e){
                _regionFailed=true;
                _log.LogWarning("[Bridge] Using the location list and glass only: "+e);
            }
        }
        private void TickRegion(float phase,float pan,float cut,float lines,float flow)
        {
            if(!_region)return;
            _region.SetVector(FinalTintId,new Vector4(Mathf.Repeat(phase,120f),pan,cut,HoloFlightProgress));
            _region.SetVector(BaseColorId,new Vector4(lines,flow,1,1));
        }

        public void SyncHoloBeacons(IReadOnlyList<HoloSectorNode> nodes,string selectedId)
        {
            _sectorTableLocalOffsets.Clear();
            if(nodes==null)return;
            int layout=19;
            Vector4 focus=new Vector4(-2,-2,0,0);
            var inset=_mapInset.width>.5f?_mapInset:new Rect(0,0,1,1);
            foreach(var n in nodes){
                var q=inset.min+Vector2.Scale(inset.size,new Vector2(n.NormX,n.NormY));
                _sectorTableLocalOffsets[n.Id]=RegionPoint(q);
                if(n.Id==selectedId)focus=new Vector4(q.x,q.y,1,n.Locked?1:0);
                unchecked{layout=(layout*397)^q.GetHashCode()^(n.Locked?1:0);}
            }
            if(!_region || !_markers)return;
            _region.SetVector(AoeSelectColorId,focus);
            if(_markerLayout==layout)return;
            _markerLayout=layout;
            const int m=MarkerSize;
            var data=new Color32[m*m];
            foreach(var n in nodes){
                var center=(inset.min+Vector2.Scale(inset.size,new Vector2(n.NormX,n.NormY)))*m;
                for(int y=Math.Max(0,(int)center.y-14);y<Math.Min(m,(int)center.y+15);y++)
                    for(int x=Math.Max(0,(int)center.x-16);x<Math.Min(m,(int)center.x+17);x++){
                        float dx=x+.5f-center.x,dy=(y+.5f-center.y)*ChartDepth/ChartWidth;
                        float r=Mathf.Sqrt(dx*dx+dy*dy);
                        float spot=Mathf.Exp(-r*r*.085f),ring=Mathf.Clamp01(1.5f-Mathf.Abs(r-7f));
                        float aura=Mathf.Exp(-r*r*.014f);
                        if(r>16f)continue;
                        data[m*y+x]=new Color32(Unorm(spot),Unorm(ring),Unorm(aura),Unorm(n.Locked?aura:0));
                    }
            }
            _markers.SetPixels32(data);_markers.Apply(true,false);
        }
    }
}
