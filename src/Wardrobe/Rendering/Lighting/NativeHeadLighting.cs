using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Gfl2.Destroyer
{
    // Use the game's own opaque deferred Standard surface for skin, irises
    // and hair. It writes normals, albedo and occluding depth in the same
    // geometry pass as native solid objects. No stencil replay or alpha edges
    // are used for the large surfaces of the head.
    internal sealed class NativeHeadLighting : IDisposable
    {
        private readonly List<KeyValuePair<Material,int>> materials=new List<KeyValuePair<Material,int>>();
        private readonly Shader shader;
        private readonly AssetBundle catalog;
        private readonly Light key,fill,rim;
        internal static int PreviewLayer=-1;
        internal static bool AppearanceVisible;
        internal static Camera TestCamera;
        internal static int TestKeySign=1;
        private int lastCameraMode=-1;
        private Camera lastCheckedCam;
        private bool lastCheckedInventory;
        private bool lightsOn=true;

        public NativeHeadLighting(string path)
        {
            shader=Shader.Find("Standard");
            if(shader==null || !shader.isSupported)
            {
                catalog=AssetBundle.LoadFromFile(path);
                if(catalog!=null)shader=catalog.LoadAsset<Shader>("assets/local/destroyer-standard.shader");
            }
            if(shader==null || !shader.isSupported)throw new InvalidOperationException("EFT's opaque deferred Standard shader is unavailable.");
            key=Make("Destroyer portrait key");fill=Make("Destroyer portrait fill");rim=Make("Destroyer portrait rim");
            _preCullCb = (Camera.CameraCallback)BeforeCamera;
            _postRenderCb = (Camera.CameraCallback)AfterCamera;
            Camera.onPreCull += _preCullCb; Camera.onPostRender += _postRenderCb;
        }
        private Camera.CameraCallback _preCullCb, _postRenderCb;
        private static Light Make(string name)
        {
            var go=new GameObject(name);UnityEngine.Object.DontDestroyOnLoad(go);go.hideFlags=HideFlags.DontSave;
            var l=go.AddComponent<Light>();l.type=LightType.Directional;l.renderMode=LightRenderMode.ForcePixel;
            l.shadows=LightShadows.None;l.enabled=false;return l;
        }
        public Material Create(string name,Texture2D image,int role)
        {
            var m=new Material(shader);m.name="Destroyer "+name;
            m.SetOverrideTag("RenderType","Opaque");m.renderQueue=2000;
            m.SetFloat("_Mode",0);m.SetInt("_SrcBlend",(int)BlendMode.One);m.SetInt("_DstBlend",(int)BlendMode.Zero);m.SetInt("_ZWrite",1);
            foreach(string kw in new[]{"_ALPHATEST_ON","_ALPHABLEND_ON","_ALPHAPREMULTIPLY_ON","_METALLICGLOSSMAP","_NORMALMAP"})m.DisableKeyword(kw);
            m.SetTexture("_MainTex",image);m.SetColor("_Color",Color.white);
            m.SetFloat("_Metallic",0);m.SetFloat("_Glossiness",role==1?.34f:role==2?.59f:.24f);
            if(role==2)
            {
                m.SetFloat("_SpecularHighlights",0);m.SetFloat("_GlossyReflections",0);
                m.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");m.EnableKeyword("_GLOSSYREFLECTIONS_OFF");
            }
            m.SetTexture("_EmissionMap",image);m.EnableKeyword("_EMISSION");
            m.globalIlluminationFlags=MaterialGlobalIlluminationFlags.None;
            m.SetColor("_EmissionColor",Emission(role,false));
            materials.Add(new KeyValuePair<Material,int>(m,role));return m;
        }
        private static Color Emission(int role,bool raid)
        {
            if(role==3){float reflectionFloor=raid?.008f:.032f;return new Color(reflectionFloor,reflectionFloor,reflectionFloor,1);}
            float a=raid?Mathf.Clamp(.055f+.12f*RenderSettings.ambientLight.maxColorComponent,.05f,.19f):
                    (role==1?.28f:role==2?.31f:.34f);
            return new Color(a,a*(role==0?.99f:1f),a*(role==1?1.04f:1f),1);
        }
        private static void SetLight(Light l,int layer,Vector3 from,Color colour,float strength)
        {
            l.gameObject.layer=layer;l.cullingMask=1<<layer;l.color=colour;l.intensity=strength;
            l.transform.rotation=Quaternion.LookRotation(-from.normalized,Vector3.up);l.enabled=true;
        }
        private void BeforeCamera(Camera cam)
        {
            if(cam==null || cam.cameraType!=CameraType.Game || Gfl2.Destroyer.SignatureStage.IsStudioCamera(cam))return;
            if(!AppearanceVisible){if(lightsOn){key.enabled=fill.enabled=rim.enabled=false;lightsOn=false;}return;}
            if(!Gfl2Ref.Same(cam,lastCheckedCam)){lastCheckedCam=cam;lastCheckedInventory=cam.name.IndexOf("inventory",StringComparison.OrdinalIgnoreCase)>=0;}
            bool inventory=lastCheckedInventory;
            bool preview=cam==TestCamera || inventory;
            bool raid=!preview;
            int mode=raid?0:inventory?2:1;
            if(lastCameraMode!=mode)
            {
                foreach(var pair in materials)if(pair.Key!=null)
                {
                    int role=pair.Value;float gain=inventory?(role==0?.77f:role==1?.83f:role==2?.90f:.90f):1f;
                    var tint=role==0?new Color(1.04f,.96f,.945f,1):role==2?new Color(1.04f,.99f,.85f,1):Color.white;
                    pair.Key.SetColor("_Color",new Color(gain*tint.r,gain*tint.g,gain*tint.b,1));
                    pair.Key.SetColor("_EmissionColor",Emission(role,raid)*(inventory?.76f:1f));
                }
                lastCameraMode=mode;
            }
            if(lightsOn){key.enabled=fill.enabled=rim.enabled=false;lightsOn=false;}
            if(raid||PreviewLayer<0||(cam.cullingMask&(1<<PreviewLayer))==0)return;
            var tr=cam.transform;float sign=cam==TestCamera?TestKeySign:1;
            float power=inventory?.57f:1f;
            SetLight(key,PreviewLayer,-tr.forward*.77f-tr.right*.73f*sign+tr.up*.66f,new Color(1f,.94f,.88f),.91f*power);
            SetLight(fill,PreviewLayer,-tr.forward*.79f+tr.right*.6f*sign+tr.up*.19f,new Color(.75f,.84f,1f),.32f*power);
            SetLight(rim,PreviewLayer,tr.forward*.62f+tr.right*.7f*sign+tr.up*.52f,new Color(.81f,.88f,1f),.48f*power);
            lightsOn=true;
        }
        private void AfterCamera(Camera cam){if(Gfl2.Destroyer.SignatureStage.IsStudioCamera(cam))return;if(lightsOn && key!=null){key.enabled=false;fill.enabled=false;rim.enabled=false;lightsOn=false;}}
        public void Dispose()
        {
            if(_preCullCb!=null)Camera.onPreCull-=_preCullCb;
            if(_postRenderCb!=null)Camera.onPostRender-=_postRenderCb;
            if(key!=null)UnityEngine.Object.Destroy(key.gameObject);
            if(fill!=null)UnityEngine.Object.Destroy(fill.gameObject);
            if(rim!=null)UnityEngine.Object.Destroy(rim.gameObject);
            if(catalog!=null)catalog.Unload(false);materials.Clear();
        }
    }
}

