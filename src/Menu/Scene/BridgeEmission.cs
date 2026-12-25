using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

namespace Gfl2.MainMenu
{
    internal sealed partial class BridgeSceneStage
    {
        internal Shader EmissionShader{
            get{
                _shaders.TryGetValue("ElmoBridge/EmitterGlass",out var program);
                return program;
            }
        }
    }

    // Install as the final per-object material modifier. TMP continues to own
    // font lookup, layout, strings, atlas resources and the shared font material.
    internal sealed class BridgeInk : MonoBehaviour, IMaterialModifier
    {
        public BridgeInk(System.IntPtr ptr) : base(ptr) { }
        static readonly int Main=Shader.PropertyToID("_MainTex");
        static readonly int Clock=Shader.PropertyToID("_BaseColor");
        static readonly int Grid=Shader.PropertyToID("_FinalTint");
        static readonly int Basis=Shader.PropertyToID("_AoeSelectColor");
        static readonly int Damage=Shader.PropertyToID("_DissolveTex");
        static readonly int Centre=Shader.PropertyToID("_HolographicColor");
        static readonly int RotationU=Shader.PropertyToID("_TutorialColor");
        static readonly int RotationV=Shader.PropertyToID("_OnHitColor");
        private Material _film;
        private Graphic _graphic;
        private int _layer;
        private bool _glyph;
        private bool _childrenDirty;
        internal int Layer=>_layer;
        private void OnTransformChildrenChanged(){_childrenDirty=true;}
        internal bool RecheckAtlas(){
            if(!_childrenDirty || !_graphic || _graphic.TryCast<TextMeshProUGUI>()==null)return false;
            _childrenDirty=false;
            return true;
        }
        internal void Bind(Graphic target,int layer){
            _layer=layer;
            _graphic=target;
            bool isTmp=target && target.TryCast<TextMeshProUGUI>()!=null;
            _glyph=isTmp || (target && target.TryCast<TMP_SubMeshUI>()!=null);
            _childrenDirty=isTmp;
        }
        public Material GetModifiedMaterial(Material original){
            if(!_film||!original||!isActiveAndEnabled)return original;
            if(_glyph){
                if(!original.HasProperty(Main)||!original.HasProperty("_GradientScale"))return original;
                var atlas=original.GetTexture(Main);
                if(!atlas)return original;
                if(_film.GetTexture(Main)!=atlas)_film.SetTexture(Main,atlas);
            }
            return _film;
        }
        internal void Pump(Shader program,Vector4 grid,Vector4 basis,Texture state,Vector4 clock,BridgeSheet sheet){
            if(!_graphic)return;
            if(!_film){
                _film=new Material(program){hideFlags=HideFlags.DontSave,name="Bridge.Emission."+_graphic.name};
                _film.SetTexture(Main,_graphic.mainTexture);
                _film.SetTexture(Damage,state);
                _graphic.SetMaterialDirty();
            }else if(!_glyph && _film.GetTexture(Main)!=_graphic.mainTexture){
                // Optional live icons can change atlas after the plate was built.
                _film.SetTexture(Main,_graphic.mainTexture);
            }
            clock.y=_layer;
            _film.SetVector(Clock,clock);
            _film.SetVector(Grid,grid);
            _film.SetVector(Basis,basis);
            _film.SetVector(Centre,sheet.ClipOrigin);
            _film.SetVector(RotationU,sheet.ClipX);
            _film.SetVector(RotationV,sheet.ClipY);
        }
        private void OnDestroy(){
            if(_film)Destroy(_film);
        }
    }

    internal sealed partial class SchemeADeckHud
    {
        private sealed class EmissionPlate
        {
            internal OpticalButton Sensor;
            internal readonly List<BridgeInk> Surfaces=new List<BridgeInk>(12);
            // A CJK string can draw through several atlas pages. Cover newly
            // created TMP child meshes, including a page allocated solely for
            // a single character. Do not mutate the shared typeface.
            internal void RefreshAtlases(){
                for(int i=Surfaces.Count-1;i>=0;i--){
                    var ink=Surfaces[i];
                    if(!ink){Surfaces.RemoveAt(i);continue;}
                    if(!ink.RecheckAtlas())continue;
                    var t=ink.transform;
                    for(int j=0;j<t.childCount;j++){
                        var page=t.GetChild(j).GetComponent<TMP_SubMeshUI>();
                        if(page&&!page.GetComponent<BridgeInk>())Add(page,ink.Layer);
                    }
                }
            }
            internal void Add(Graphic graphic,int kind){
                if(!graphic)return;
                var layer=graphic.gameObject.AddComponent<BridgeInk>();
                layer.Bind(graphic,kind);Surfaces.Add(layer);
            }
        }
        private readonly List<EmissionPlate> _emission=new List<EmissionPlate>(7);
        private bool _reportInk;
        private void LayFilm(OpticalButton sensor,Image glass,Image focus,Image icon,
                             Image trim,TextMeshProUGUI label,TextMeshProUGUI secondary=null,TextMeshProUGUI index=null){
            sensor.Film=new BridgeDiffraction(!icon);
            sensor.Sheet=new BridgeSheet();
            // Give the inverse projection room at oblique corners. The sensor's
            // analytic cut-line, not the rectangular padding, grants the click.
            glass.raycastPadding=Vector4.one*(-180f);
            var plate=new EmissionPlate{Sensor=sensor};
            plate.Add(glass,icon?0:5);
            plate.Add(focus,6);
            plate.Add(icon,1);
            plate.Add(trim,2);
            plate.Add(label,3);
            plate.Add(secondary,4);
            plate.Add(index,4);
            _emission.Add(plate);
        }
        private static int PumpPlate(EmissionPlate layer,Shader program,Camera camera,float clock,int i,bool stationary){
            var sensor=layer.Sensor;
            if(!sensor||!sensor.Rect)return 0;
            var tr=sensor.Rect;
            var bounds=tr.rect;
            var upper=RectTransformUtility.WorldToScreenPoint(camera,tr.TransformPoint(new Vector3(bounds.xMin,bounds.yMax)));
            if(sensor.Film==null)return 0;
            // Recover both axes from the real corners. This applies equally to
            // the glyph atlas, the luminous edge and each small shortcut.
            Vector2 u=RectTransformUtility.WorldToScreenPoint(camera,tr.TransformPoint(bounds.max))-upper;
            Vector2 v=RectTransformUtility.WorldToScreenPoint(camera,tr.TransformPoint(bounds.min))-upper;
            u.y=-u.y;v.y=-v.y;
            float det=u.x*v.y-u.y*v.x;
            if(Mathf.Abs(det)<1f)return 0;
            var dims=sensor.Film.Size;
            var grid=new Vector4(upper.x,Screen.height-upper.y,dims.x/u.magnitude,dims.y/v.magnitude);
            var basis=new Vector4(v.y*dims.x,-v.x*dims.x,-u.y*dims.y,u.x*dims.y)/det;
            var time=new Vector4(clock,0,i,Mathf.Max(sensor.Force,sensor.Pressed));
            if(stationary){
                // Same phosphor and pressure field as the left HUD.
                // Native canvas depth and all three corner-derived axes
                // map precisely onto the stationary button silhouette.
                float nx=2f/Screen.width,ny=2f/Screen.height;
                var sheet=sensor.Sheet;
                sheet.ClipX=new Vector3(u.x*nx,-u.y*ny,0)/dims.x;
                sheet.ClipY=new Vector3(v.x*nx,-v.y*ny,0)/dims.y;
                sheet.ClipOrigin=new Vector3(upper.x*nx-1,upper.y*ny-1,1)+
                    (sheet.ClipX*dims.x+sheet.ClipY*dims.y)*.5f;
            }
            layer.RefreshAtlases();
            foreach(var surface in layer.Surfaces){
                surface.Pump(program,grid,basis,sensor.Film.State,time,sensor.Sheet);
            }
            return layer.Surfaces.Count;
        }
        private void EmitGlass(float clock){
            var program=_stage.EmissionShader;
            if(!program||!program.isSupported){
                if(!_reportInk){Plugin.Log?.LogWarning("[Bridge] No optical surface program. Using standard interface materials.");_reportInk=true;}
                return;
            }
            var canvas=_projectionCanvas;
            var camera=canvas && canvas.renderMode!=RenderMode.ScreenSpaceOverlay?canvas.worldCamera:null;
            int count=0;
            for(int i=0;i<_emission.Count;i++){
                count+=PumpPlate(_emission[i],program,camera,clock,i,false);
            }
            if(!_reportInk && count>0){
                _reportInk=true;
                Plugin.Log?.LogInfo("[Bridge] Optical surfaces active: "+count+" elements / "+_emission.Count+" receivers.");
            }
        }
    }
}
