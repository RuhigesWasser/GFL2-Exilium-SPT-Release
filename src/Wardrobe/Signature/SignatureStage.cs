using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Gfl2.Destroyer
{
    // An off-screen studio with its own clipping volume. No player, equipment or gameplay components.
    internal sealed class SignatureStage : IDisposable
    {
        internal const int Layer = 30;
        private static readonly List<Camera> ActiveStudioCameras = new List<Camera>(2);
        internal readonly GameObject Root;
        internal readonly Camera Camera;
        internal readonly RenderTexture Texture;
        private readonly RenderTexture hdr;
        private readonly Material bloom;
        private float next;
        private readonly float interval;
        private bool rendering;

        internal static bool IsStudioCamera(Camera cam)
        {
            if (ActiveStudioCameras.Count == 0 || ReferenceEquals(cam, null)) return false;
            for (int i = ActiveStudioCameras.Count - 1; i >= 0; i--)
            {
                var c = ActiveStudioCameras[i];
                if (c == null)
                {
                    ActiveStudioCameras.RemoveAt(i);
                    continue;
                }
                if (Gfl2Ref.Same(c, cam)) return true;
            }
            return false;
        }

        private static void RegisterStudioCamera(Camera cam)
        {
            if (cam == null || IsStudioCamera(cam)) return;
            ActiveStudioCameras.Add(cam);
        }

        private static void UnregisterStudioCamera(Camera cam)
        {
            if (ActiveStudioCameras.Count == 0) return;
            for (int i = ActiveStudioCameras.Count - 1; i >= 0; i--)
            {
                var c = ActiveStudioCameras[i];
                if (c == null || (!ReferenceEquals(cam, null) && Gfl2Ref.Same(c, cam)))
                    ActiveStudioCameras.RemoveAt(i);
            }
        }

        internal int BloomPassCount { get; }

        internal SignatureStage(int index, int width, int height, int fps)
        {
            interval = 1f / fps;
            Root = new GameObject("Refit Studio " + index) { hideFlags = HideFlags.HideAndDontSave };
            Root.transform.position = new Vector3(12f * index, -512f, 0f);
            var bloomProgram = index == 0 && SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.ARGBHalf)
                ? SignatureVisual.RefitShader("Bloom") : null;
            if (bloomProgram != null)
            {
                // Use native Material.passCount instead of Shader.passCount (rebuilt ICall in Unity 6000.5).
                var bloomCandidate = new Material(bloomProgram) { hideFlags = HideFlags.HideAndDontSave };
                BloomPassCount = bloomCandidate.passCount;
                if (BloomPassCount == 4)
                {
                    var hdrCandidate = new RenderTexture(width, height, 24, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear)
                        { name = "Refit HDR", hideFlags = HideFlags.HideAndDontSave, antiAliasing = 2 };
                    if (hdrCandidate.Create())
                    {
                        hdr = hdrCandidate;
                        bloom = bloomCandidate;
                        bloom.SetVector("_FinalTint",new Vector4(0,0,.89f,.16f));
                        bloom.SetVector("_BaseColor",new Vector4(.58f,0,0,.92f));
                        SignatureVisual.SetGrade(bloom);
                    }
                    else
                    {
                        hdrCandidate.Release();
                        Object.Destroy(hdrCandidate);
                        Object.Destroy(bloomCandidate);
                    }
                }
                else
                {
                    Object.Destroy(bloomCandidate);
                }
            }
            Texture = new RenderTexture(width, height, hdr ? 0 : 24, RenderTextureFormat.ARGB32)
                { name = Root.name, hideFlags = HideFlags.HideAndDontSave };
            Texture.Create();
            Camera = new GameObject("Refit Camera " + index).AddComponent<Camera>();
            Camera.enabled = false;
            Camera.transform.SetParent(Root.transform, false);
            Camera.cullingMask = 1 << Layer;
            Camera.useOcclusionCulling = false;
            Camera.backgroundColor = Color.clear;
            Camera.clearFlags = CameraClearFlags.SolidColor;
            Camera.orthographic = true;
            Camera.nearClipPlane = .05f;
            Camera.farClipPlane = 12;
            Camera.allowHDR = hdr != null;
            Camera.allowMSAA = hdr != null;
            if (index == 0) Camera.renderingPath = RenderingPath.Forward;
            Camera.targetTexture = hdr ?? Texture;
            Camera.aspect = width / (float)height;
            RegisterStudioCamera(Camera);
        }

        internal bool Due => Time.unscaledTime >= next;
        internal bool LinearTarget => hdr != null;
        internal void Render()
        {
            if (rendering || Camera == null || Texture == null) return;
            rendering = true;
            var old = RenderTexture.active;
            try
            {
                Camera.Render();
                if (hdr != null && bloom != null) ResolveGlow();
                next = Time.unscaledTime + interval;
            }
            finally
            {
                RenderTexture.active = old;
                rendering = false;
            }
        }

        private readonly RenderTexture[] levels = new RenderTexture[4];
        private void ResolveGlow()
        {
            // The lounge's soft knee, 13-tap downsample and 9-tap tent upsample
            // run on the prop only. Do not grade the surrounding UI or inventory.
            try
            {
                for (int i=0;i<levels.Length;++i)
                {
                    var level = levels[i] = RenderTexture.GetTemporary(hdr.width >> (i+1),
                        hdr.height >> (i+1), 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
                    level.filterMode = FilterMode.Bilinear;
                    level.wrapMode = TextureWrapMode.Clamp;
                    var previous = i == 0 ? hdr : levels[i-1];
                    bloom.SetTexture("_BaseMap",previous);
                    Graphics.Blit(previous,level,bloom,i == 0 ? 0 : 1);
                }
                for (int i=levels.Length-1;i>0;--i)
                {
                    bloom.SetTexture("_BaseMap",levels[i]);
                    Graphics.Blit(levels[i],levels[i-1],bloom,2);
                }
                bloom.SetTexture("_BaseMap",hdr);
                bloom.SetTexture("_BumpMap",levels[0]);
                Graphics.Blit(hdr,Texture,bloom,3);
            }
            finally
            {
                bloom.SetTexture("_BaseMap",null);
                bloom.SetTexture("_BumpMap",null);
                for (int i=0;i<levels.Length;++i)
                {
                    if (levels[i]) RenderTexture.ReleaseTemporary(levels[i]);
                    levels[i]=null;
                }
            }
        }

        public void Dispose()
        {
            if (Camera != null) { UnregisterStudioCamera(Camera); PreviewResources.Restore(Camera); Camera.targetTexture = null; }
            if (Root != null) { Root.SetActive(false); Object.Destroy(Root); }
            if (bloom != null) Object.Destroy(bloom);
            if (hdr != null) { hdr.Release(); Object.Destroy(hdr); }
            if (Texture != null) { Texture.Release(); Object.Destroy(Texture); }
        }
    }

    internal sealed class SignatureSpin : MonoBehaviour, IDragHandler, IScrollHandler, IPointerDownHandler, IPointerUpHandler
    {
        public SignatureSpin(IntPtr ptr) : base(ptr) { }
        internal Action<float, float, float> Move;
        internal Action<bool> Contact;
        public void OnPointerDown(PointerEventData e) => Contact?.Invoke(true);
        public void OnPointerUp(PointerEventData e) => Contact?.Invoke(false);
        private void OnDisable() => Contact?.Invoke(false);
        public void OnDrag(PointerEventData e) => Move?.Invoke(e.delta.x, e.delta.y, 0);
        public void OnScroll(PointerEventData e) => Move?.Invoke(0, 0, e.scrollDelta.y);
    }

    internal sealed class SignatureViewer : IDisposable
    {
        private readonly SignatureStage stage = new SignatureStage(0, 1920, 600, 30);
        private readonly RawImage target;
        private GameObject subject;
        private Vector3 center;
        private float size, yaw, pitch, zoom;
        private Quaternion front;
        private bool held,restoring,autoHome=true;
        private float lastTouch,homeStart,initialYaw,initialPitch,initialZoom;
        private readonly SignatureSpin spin;
        private string modelName;
        private bool renderPending;
        internal bool LinearTarget => stage.LinearTarget;
        internal int BloomPassCount => stage.BloomPassCount;
        internal bool AutoHome { get => autoHome; set { autoHome=value; Touched(); } }
        private void Touched(){ lastTouch=Time.unscaledTime; restoring=false; }
        private void Contact(bool down){ held=down; Touched(); }

        internal bool ProjectSlot(int slot,out Vector2 point)
        {
            point=Vector2.zero;
            if(subject==null || !SignatureVisual.RefitPoint(modelName,slot,out var local))return false;
            var v=stage.Camera.WorldToViewportPoint(subject.transform.TransformPoint(local));
            if(v.z<=0 || v.x<0 || v.x>1 || v.y<0 || v.y>1)return false;
            point=new Vector2(v.x*target.rectTransform.rect.width,(1-v.y)*target.rectTransform.rect.height);
            return true;
        }
        private readonly Light key, rim;

        internal SignatureViewer(RawImage view)
        {
            target = view;
            target.color = Color.clear;
            spin=target.gameObject.AddComponent<SignatureSpin>();
            spin.Move=Move;
            spin.Contact=Contact;
            key = StudioLamp("Key", new Color(1f,.94f,.86f), 1.1f);
            rim = StudioLamp("Rim", new Color(.73f,.85f,1f), 1.35f);
            stage.Camera.orthographic = false;
            stage.Camera.fieldOfView = 20f;
        }

        private Light StudioLamp(string name, Color color, float intensity)
        {
            var lamp = new GameObject(name).AddComponent<Light>();
            lamp.transform.SetParent(stage.Root.transform, false);
            lamp.type = LightType.Point;
            lamp.cullingMask = 1 << SignatureStage.Layer;
            lamp.color = color;
            lamp.intensity = intensity;
            lamp.shadows = LightShadows.None;
            return lamp;
        }

        internal bool Show(SignatureBook book, SignatureBook.Look look, bool reset)
        {
            // Keep only the last rendered image until LateTick commits the next one.
            bool ready = false;
            try
            {
                ready = PrepareSubject(book, look, reset);
                return ready;
            }
            finally
            {
                if (!ready)
                {
                    renderPending = false;
                    modelName = null;
                    if (subject != null) { subject.SetActive(false); Object.Destroy(subject); subject = null; }
                }
            }
        }

        private bool PrepareSubject(SignatureBook book, SignatureBook.Look look, bool reset)
        {
            bool replacing = subject != null;
            modelName=book.Skin(look.skin)?.model;
            var next = SignatureAttachment.Create(stage.Root.transform, book, look, SignatureStage.Layer,stage.LinearTarget);
            if (subject != null) { subject.SetActive(false); Object.Destroy(subject); }
            subject = next;
            if (subject == null) return false;
            var bounds = new Bounds();
            bool found = false;
            foreach (var r in subject.GetComponentsInChildren<Renderer>())
            {
                if (!r.enabled || (!Gfl2Cast.Is<MeshRenderer>(r) && !Gfl2Cast.Is<SkinnedMeshRenderer>(r))) continue;
                if (!found) { bounds = r.bounds; found = true; } else bounds.Encapsulate(r.bounds);
            }
            if (!found || bounds.size.sqrMagnitude < .000001f) return false;
            var span = bounds.size;
            center = bounds.center;
            front = SignatureVisual.ViewerBasis(book.Skin(look.skin).model) * Quaternion.Euler(0,180,0);
            var right = front * Vector3.right;
            var up = front * Vector3.up;
            float width = Vector3.Dot(span, new Vector3(Mathf.Abs(right.x), Mathf.Abs(right.y), Mathf.Abs(right.z)));
            float height = Vector3.Dot(span, new Vector3(Mathf.Abs(up.x), Mathf.Abs(up.y), Mathf.Abs(up.z)));
            size = Mathf.Max(height * .77f, width / stage.Camera.aspect * .61f);
            if (reset) Reset(); else Frame();
            if (replacing) SignatureVisual.PlaySwitch(subject,reset);
            // Defer Camera.Render() out of Button.onClick / Update into LateTick (PreLateUpdate)
            // to avoid re-entrant UI-event -> Camera.Render -> CoreCLR stack nesting on SPT 5.0.
            renderPending = true;
            return true;
        }

        private void Move(float dx, float dy, float wheel)
        {
            Touched();
            yaw = Mathf.DeltaAngle(0f,yaw + dx * .44f);
            pitch = Mathf.Clamp(pitch - dy * .36f, -84, 84);
            zoom = Mathf.Clamp(zoom - wheel * .11f, .36f, 1.6f);
            Frame();
            renderPending = true;
        }

        internal void Reset() { Touched(); yaw = 0; pitch = 0; zoom = 1; Frame(); renderPending = true; }

        private void TickReturn()
        {
            if (!autoHome || held || subject==null || (yaw==0 && pitch==0 && zoom==1)) return;
            float now=Time.unscaledTime;
            if (now-lastTouch<1.6f) return;
            if(!restoring)
            {
                homeStart=now;
                initialYaw=Mathf.DeltaAngle(0f,yaw);
                initialPitch=pitch;
                initialZoom=zoom;
                restoring=true;
            }
            float u=Mathf.Clamp01((now-homeStart)/.65f);
            if (u>=1f){ Reset(); return; }
            float k=1f-u*u*(3f-2f*u);
            yaw=initialYaw*k; pitch=initialPitch*k; zoom=1+(initialZoom-1)*k;
            Frame();
        }
        private void Frame()
        {
            if (subject == null) return;
            var cam = stage.Camera;
            var rotation = front * Quaternion.Euler(pitch, yaw, 0);
            var distance = Mathf.Max(.12f, size * zoom / Mathf.Tan(cam.fieldOfView * Mathf.Deg2Rad * .5f));
            cam.farClipPlane = Mathf.Max(3f, 2 * distance);
            cam.transform.SetPositionAndRotation(center - rotation * Vector3.forward * distance, rotation);
            key.range = rim.range = Mathf.Clamp(size * 6, .5f, 5f);
            key.transform.position = center + rotation * new Vector3(-1.3f, 1.8f, -1.5f) * size;
            rim.transform.position = center + rotation * new Vector3(1.5f, 1.3f, .7f) * size;
        }

        internal void Tick()
        {
            // Smooth auto-home state runs in Update; GPU camera render is driven cleanly by LateTick().
            if (subject != null && target != null) TickReturn();
        }

        internal void LateTick()
        {
            if (subject == null || target == null) return;
            if (!renderPending && (target.texture == null || !stage.Due)) return;
            TickReturn();
            stage.Render();
            renderPending = false;
            target.texture = stage.Texture;
            target.color = Color.white;
        }
        public void Dispose()
        {
            if (target != null) { target.color = Color.clear; target.texture = null; }
            if(spin!=null){spin.Move=null;spin.Contact=null;}
            stage.Dispose();
        }
    }

    internal static partial class SignatureVisual
    {
        // Use the exact socket transform that Create/Place use for the mounted cosmetic.
        internal static bool RefitPoint(string model,int slot,out Vector3 local)
        {
            local=Vector3.zero;
            var body=Find(model);
            if (body?.slots==null)return false;
            foreach(var kv in body.slots)
            {
                if(Slot(kv.Key)!=slot || kv.Value==null || kv.Value.Length!=12) continue;
                var m=kv.Value;
                local=new Vector3(m[3],m[7],m[11]); return true;
            }
            return false;
        }
    }
}
