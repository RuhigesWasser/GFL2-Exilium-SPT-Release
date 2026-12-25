using UnityEngine;

namespace Gfl2.MainMenu
{
    // The original panorama meshes stay where they were. Reflect in the
    // sloping glass of the cabin, never in the distant card itself.
    internal sealed partial class BridgePlanarReflection
    {
        private sealed class Pane
        {
            public MeshRenderer Card;
            public Vector3 Point, Normal;
            public Bounds Opening;
            public RenderTexture Image;
            public Vector3 Position;
            public Quaternion Rotation;
            public float Fov,Aspect,TimeStamp;
            public bool Valid,WasVisible;
        }
        private Pane[] _glass;
        private BridgeSceneStage _owner;
        private bool _glassFailed;
        private readonly Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Plane> _cameraPlanes=new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Plane>(6);
        private static readonly int Mirror=Shader.PropertyToID("_BumpMap");
        private static readonly int MirrorParams=Shader.PropertyToID("_BumpMap_ST");

        internal void BindGlazing(BridgeSceneStage owner,MeshRenderer[] cards)
        {
            if(cards==null || cards.Length!=3)return;
            _owner=owner;
            _glass=new Pane[3];
            for(int i=0;i<3;i++){
                float side=i==0?1:-1;
                var point=i==1?new Vector3(-36.88f,1.85f,0):new Vector3(-19,1.60f,6.50f*side);
                _glass[i]=new Pane{
                    Card=cards[i],
                    Point=_stageRoot.TransformPoint(point),
                    Normal=_stageRoot.TransformDirection((i==1?new Vector3(1,-.789f,0):new Vector3(0,-.43f,-side)).normalized),
                    Opening=new Bounds(_stageRoot.TransformPoint(point),i==1?new Vector3(3,3.6f,14):new Vector3(31,3.6f,1.8f))
                };
            }
        }

        private void RenderGlazing(Camera src)
        {
            if(_glass==null || _glassFailed || !_owner)return;
            bool on=_owner.WindowReflectionsEnabled && _owner.DockLightingEnabled;
            GeometryUtility.CalculateFrustumPlanes(src,_cameraPlanes);
            // While a mirror is bound as a render target no material can sample
            // it. Hide only the three exterior cards, leaving frame occlusion.
            foreach(var p in _glass){
                p.WasVisible=p.Card.enabled;
                p.Card.enabled=false;
                p.Card.sharedMaterial.SetVector(MirrorParams,Vector4.zero);
            }
            try {
                if(!on)return;
                float now=Time.unscaledTime;
                for(int i=0;i<_glass.Length;i++){
                    var p=_glass[i];
                    if(!p.WasVisible || !GeometryUtility.TestPlanesAABB(_cameraPlanes,p.Opening) ||
                       Vector3.Dot(src.transform.position-p.Point,p.Normal)<.06f)continue;
                    bool update=!p.Valid || !p.Image || !p.Image.IsCreated() || now-p.TimeStamp>.15f ||
                        (p.Position-src.transform.position).sqrMagnitude>.0001f ||
                        Quaternion.Angle(p.Rotation,src.transform.rotation)>.12f ||
                        Mathf.Abs(p.Fov-src.fieldOfView)>.08f || Mathf.Abs(p.Aspect-src.aspect)>.001f;
                    if(update){
                        if(!p.Image){
                            p.Image=new RenderTexture(768,432,16,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB){
                                name="Bridge.Glass."+i, useMipMap=true,autoGenerateMips=true,
                                filterMode=FilterMode.Trilinear,wrapMode=TextureWrapMode.Clamp
                            };
                            p.Image.Create();
                        }
                        p.Position=src.transform.position;p.Rotation=src.transform.rotation;
                        p.Fov=src.fieldOfView;p.Aspect=src.aspect;
                        var n=p.Normal;
                        var reflect=CalculateReflectionMatrix(new Vector4(n.x,n.y,n.z,-Vector3.Dot(n,p.Point)));
                        _reflCam.targetTexture=p.Image;
                        _reflCam.transform.position=reflect.MultiplyPoint(p.Position);
                        _reflCam.worldToCameraMatrix=src.worldToCameraMatrix*reflect;
                        _reflCam.projectionMatrix=src.CalculateObliqueMatrix(CameraSpacePlane(_reflCam,p.Point,n,1,.018f));
                        _reflCam.Render();
                        _reflCam.targetTexture=null;
                        p.TimeStamp=now;p.Valid=true;
                    }
                    var material=p.Card.sharedMaterial;
                    material.SetTexture(Mirror,p.Image);
                    material.SetVector(MirrorParams,new Vector4(i==1?.28f:.34f,0,0,0));
                }
            }catch(System.Exception ex){
                _glassFailed=true;
                Debug.LogWarning("[Bridge] Window reflections disabled: "+ex.Message);
                foreach(var p in _glass)p.Card.sharedMaterial.SetVector(MirrorParams,Vector4.zero);
            }finally{
                foreach(var p in _glass)p.Card.enabled=p.WasVisible;
            }
        }

        private void ReleaseGlazingTargets()
        {
            if(_glass==null)return;
            foreach(var p in _glass){
                if(p.Card && p.Card.sharedMaterial){
                    p.Card.sharedMaterial.SetVector(MirrorParams,Vector4.zero);
                    p.Card.sharedMaterial.SetTexture(Mirror,null);
                }
                if(p.Image){p.Image.Release();Destroy(p.Image);p.Image=null;}
                p.Valid=false;
            }
        }

        private void ReleaseGlazing()
        {
            if(_glass==null)return;
            foreach(var p in _glass)if(p.Image){p.Image.Release();Destroy(p.Image);}
            _glass=null;_owner=null;
        }
    }
}
