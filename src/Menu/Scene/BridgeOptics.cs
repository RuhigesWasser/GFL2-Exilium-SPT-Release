using UnityEngine;

namespace Gfl2.MainMenu
{
    internal sealed partial class BridgeSceneStage
    {
        private Material _opticScatter;

        private void RecordOpticScatter()
        {
            if (!_shaders.TryGetValue("ElmoLounge/BridgeOpticalScatter",out var shader) || shader==null || !shader.isSupported)
                return;
            if (_opticScatter==null)
            {
                _opticScatter=new Material(shader){name="Bridge.OpticalScatter"};
                _materials.Add(_opticScatter);
                _opticScatter.SetFloat(ConcealLerpId,0);
                _opticScatter.SetVector(BaseColorId,Vector4.zero);
            }
            _afterEverythingCmd.DrawMesh(_alphaSealQuadMesh,Matrix4x4.identity,_opticScatter,0,0);
        }

        // Compose optical scattering after the wardrobe colour resolve so that
        // a strand crossing the beam can receive the same coloured illumination.
        private void UpdateOpticScatter()
        {
            if (_opticScatter==null) return;
            _opticScatter.SetVector(BaseColorId,Vector4.zero);
            if (_antEye==null || _antBody==null || StageCamera==null || StageDisplayTexture==null ||
                !_antEye.gameObject.activeInHierarchy || HoloFlightProgress>.23f) return;
            Vector3 origin=_antEye.position;
            Vector3 view=StageCamera.transform.position-origin;
            Vector3 normal=_antEye.forward;
            float facing=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.24f,.92f,Vector3.Dot(normal,view.normalized)));
            float amount=(1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(.07f,.22f,HoloFlightProgress)))*facing;
            Vector3 center=StageCamera.WorldToViewportPoint(origin);
            if (center.z<StageCamera.nearClipPlane || amount<=0) return;
            int w=StageDisplayTexture.width,h=StageDisplayTexture.height;
            var tip=StageCamera.WorldToViewportPoint(origin+.08f*normal);
            Vector2 direction=new Vector2((tip.x-center.x)*w,(tip.y-center.y)*h).normalized;
            if (direction.sqrMagnitude<.5f)direction=Vector2.right;
            if (_projectionPower>0f)
                direction=Vector2.Lerp(direction,_projectionAxis,_projectionPower).normalized;
            float radius=.036f*h/(2*center.z*Mathf.Tan(StageCamera.fieldOfView*Mathf.Deg2Rad*.5f));
            _opticScatter.SetVector(FinalTintId,new Vector4(1f/w,1f/h,w,h));
            _opticScatter.SetVector(AoeSelectColorId,new Vector4(direction.x,direction.y,0,0));
            _opticScatter.SetVector(BaseColorId,new Vector4(center.x,center.y,radius,amount));
        }
    }
}
