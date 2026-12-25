using UnityEngine;
using UnityEngine.Rendering;

namespace Gfl2.MainMenu
{
    internal sealed partial class BridgeSceneStage
    {
        private RenderTexture _contact,_roomZ;
        private Material _writeZ;
        private Mesh _contactMesh;
        private Material _contactPass;
        private CommandBuffer _afterCabin;
        public bool ContactEnabled { get; set; } = true;
        public bool CabinScatterEnabled { get; set; } = true;

        private void AttachContact()
        {
            if(_afterCabin!=null && _contactMesh && _contact && _contact.IsCreated())return;
            ReleaseContact();
            if(!_dockVistaActive || !_shaders.TryGetValue("ElmoLounge/BridgeContact",out var sh) || sh==null ||
                !sh.isSupported || !SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.RFloat))return;
            _contact=new RenderTexture(StageRenderTexture.width/2,StageRenderTexture.height/2,0,RenderTextureFormat.ARGBHalf,RenderTextureReadWrite.Linear){
                name="Bridge.ReceiverDepth",filterMode=FilterMode.Point,wrapMode=TextureWrapMode.Clamp};
            _contact.Create();
            _roomZ=new RenderTexture(_contact.width,_contact.height,24,RenderTextureFormat.RFloat,RenderTextureReadWrite.Linear){
                name="Bridge.CabinZ",filterMode=FilterMode.Point,wrapMode=TextureWrapMode.Clamp};
            _roomZ.Create();
            _writeZ=new Material(sh){name="Bridge.WriteZ"};
            _writeZ.SetFloat(ConcealLerpId,0f);
            _contactPass=new Material(sh){name="Bridge.Contact"};
            _contactPass.SetTexture(BaseMapId,_roomZ);
            _contactPass.SetTexture(BumpMapId,_contact);
            _afterCabin=new CommandBuffer{name="Bridge.CabinContacts"};
            _contactMesh=new Mesh { name="Bridge.ContactQuad" };
            _contactMesh.vertices=new[]{new Vector3(-1,-1,0),new Vector3(-1,3,0),new Vector3(3,-1,0)};
            _contactMesh.triangles=new[]{0,1,2};
            _contactMesh.UploadMeshData(true);
            _afterCabin.SetRenderTarget(_roomZ);
            _afterCabin.SetViewport(new Rect(0,0,_roomZ.width,_roomZ.height));
            _afterCabin.ClearRenderTarget(true,true,new Color(64,0,0,0));
            int count=0;
            foreach(var r in StageRoot.GetComponentsInChildren<MeshRenderer>(true)){
                // The contact resolve covers every opaque pixel. Include the
                // moving chassis and outline, or a rail behind the companion
                // will contribute its AO and haze directly onto the paint.
                bool shell=_antBody && (r.transform==_antBody ||
                    (r.transform.parent==_antBody && r.name=="Dinergate.Outline"));
                if(!r.enabled || (!shell && !r.name.StartsWith("Batch_",System.StringComparison.Ordinal)))continue;
                var a=r.sharedMaterials;
                for(int j=0;j<a.Length;j++){
                    if(a[j]==null || a[j].renderQueue>2500)continue;
                    _afterCabin.DrawRenderer(r,_writeZ,j,2);
                    count++;
                }
            }
            _log?.LogInfo("[Bridge] Cabin contact batches "+count);
            _afterCabin.SetRenderTarget(_contact);
            _afterCabin.SetViewport(new Rect(0,0,_contact.width,_contact.height));
            _afterCabin.DrawMesh(_contactMesh,Matrix4x4.identity,_contactPass,0,0);
            _afterCabin.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);
            _afterCabin.DrawMesh(_contactMesh,Matrix4x4.identity,_contactPass,0,1);
            BindContactPass();
        }
        private void BindContactPass()
        {
            if (_afterCabin==null || !StageCamera)return;
            foreach(var cb in StageCamera.GetCommandBuffers(CameraEvent.BeforeForwardAlpha))
                if(cb.name==_afterCabin.name)return;
            StageCamera.AddCommandBuffer(CameraEvent.BeforeForwardAlpha,_afterCabin);
        }
        internal void UpdateContact()
        {
            if(_dockVistaActive && _alphaSealQuadMesh && StageRenderTexture && (!_contactMesh || !_contact || !_contact.IsCreated()))
                AttachContact();
            if(!_contactPass || !StageRenderTexture)return;
            var h=_contact.height;
            float f=2f*Mathf.Tan(.5f*StageCamera.fieldOfView*Mathf.Deg2Rad)/h;
            float near=StageCamera.nearClipPlane;
            var parameters=new Vector4(_contact.width,h,f,ContactEnabled&&DockLightingEnabled?.91f:0f);
            _contactPass.SetVector(BaseColorId,parameters);
            var view=StageCamera.transform;
            var eye=StageRoot.transform.InverseTransformPoint(view.position);
            _contactPass.SetVector(AoeSelectColorId,new Vector4(eye.x,eye.y,eye.z,CabinScatterEnabled&&DockLightingEnabled?1:0));
            _contactPass.SetVector(BaseMapStId,StageRoot.transform.InverseTransformDirection(view.right));
            _contactPass.SetVector(RmoTexStId,StageRoot.transform.InverseTransformDirection(view.up));
            _contactPass.SetVector(BumpMapStId,StageRoot.transform.InverseTransformDirection(view.forward));
            _writeZ.SetVector(FinalTintId,new Vector4(near,near/StageCamera.farClipPlane,Il2CppBridge.UsesReversedZBuffer()?1:0,0));
        }
        private void ReleaseContact()
        {
            if(_contactMesh)Destroy(_contactMesh);
            _contactMesh=null;
            if(_afterCabin!=null){
                if(StageCamera)StageCamera.RemoveCommandBuffer(CameraEvent.BeforeForwardAlpha,_afterCabin);
                _afterCabin.Release();_afterCabin=null;
            }
            if(_contactPass){Destroy(_contactPass);_contactPass=null;}
            if(_writeZ){Destroy(_writeZ);_writeZ=null;}
            if(_roomZ){_roomZ.Release();Destroy(_roomZ);_roomZ=null;}
            if(_contact){_contact.Release();Destroy(_contact);_contact=null;}
        }
    }
}
