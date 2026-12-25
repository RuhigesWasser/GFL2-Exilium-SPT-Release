using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Gfl2.Destroyer
{
    internal static partial class SignatureVisual
    {
        private static readonly Dictionary<string,Model> FxEvents = new Dictionary<string,Model>(StringComparer.Ordinal);

        internal static void PlaySwitch(GameObject subject, bool isSkin) =>
            PlayEvent(subject,isSkin ? "BarrackFX_weaponskin_switch001" : "BarrackFX_weapon_switch001", "Signature switch");

        internal static void PlayEntrance(GameObject subject, string sourceModel)
        {
            if (string.IsNullOrEmpty(sourceModel) || Path.GetFileName(sourceModel) != sourceModel) return;
            PlayEvent(subject,"BarrackFX_" + sourceModel + "_Entrance_Normal01_Weapon01", "Signature entrance");
        }

        private static void PlayEvent(GameObject subject, string key, string group)
        {
            if (!subject) return;
            GameObject eventRoot = null;
            try
            {
                if (!FxEvents.TryGetValue(key,out var data))
                {
                    string path = Path.Combine(Root,"events",key+".json");
                    if (File.Exists(path)) data = JsonConvert.DeserializeObject<Model>(File.ReadAllText(path));
                    FxEvents[key] = data;
                }
                if (data?.effects == null || data.effects.Length == 0 || data.name != key) return;
                var previous = subject.transform.Find(group);
                if (previous)
                {
                    previous.name += " retiring";
                    previous.gameObject.SetActive(false);
                    Object.Destroy(previous.gameObject);
                }
                eventRoot = new GameObject(group) { layer = subject.layer };
                var lease = eventRoot.AddComponent<SignatureVisualLease>();
                var owner = subject.GetComponent<SignatureVisualLease>();
                lease.LinearTarget = owner?.LinearTarget ?? false;
                lease.Held = owner?.Held ?? false;
                lease.World = owner?.World ?? false;
                eventRoot.transform.SetParent(subject.transform,false);
                PlayEffects(eventRoot.transform,data.effects,null,lease);
                var lifetime = eventRoot.AddComponent<SignatureFxExpiry>();
                lifetime.Track(eventRoot.GetComponentsInChildren<ParticleSystem>(true),group=="Signature switch");
            }
            catch (Exception ex)
            {
                if (eventRoot) Object.Destroy(eventRoot);
                Warn(key + " skipped. " + ex.Message);
            }
        }
    }

    // Only the isolated preview camera has a clear, transparent background.
    // Capture its opaque coverage once per frame during a switch. This has
    // no dependency on the inventory or world camera's depth texture.
    internal sealed class SignatureFxCoverage : MonoBehaviour
    {
        public SignatureFxCoverage(IntPtr ptr) : base(ptr) { }
        private const CameraEvent Stage=CameraEvent.BeforeForwardAlpha;
        private Camera target;
        private RenderTexture coverage;
        private CommandBuffer capture;

        internal static bool Bind(SignatureVisualLease lease,Material mat)
        {
            if (lease.Held || lease.World || !lease.LinearTarget) return false;
            var subject=lease.transform.parent;
            var room=subject ? subject.parent : null;
            // The neutral studio root is on Unity's default layer. Only its
            // subject subtree and the offscreen culling mask use layer 30.
            if (!room || subject.gameObject.layer!=SignatureStage.Layer) return false;
            var camera=room.GetComponentInChildren<Camera>(true);
            if (!camera || camera.enabled || !camera.targetTexture ||
                camera.cullingMask!=(1<<SignatureStage.Layer) || camera.backgroundColor.a!=0f) return false;
            var owner=lease.GetComponent<SignatureFxCoverage>() ?? lease.gameObject.AddComponent<SignatureFxCoverage>();
            if (!owner.coverage)
            {
                try
                {
                    var source=camera.targetTexture;
                    owner.coverage=new RenderTexture(source.width,source.height,0,RenderTextureFormat.ARGB32,RenderTextureReadWrite.Linear)
                    {
                        name="Refit switch coverage",hideFlags=HideFlags.HideAndDontSave,
                        wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Point
                    };
                    if (!owner.coverage.Create()) { owner.Release(); return false; }
                    owner.target=camera;
                    owner.capture=new CommandBuffer { name="Refit switch coverage" };
                    owner.capture.Blit(BuiltinRenderTextureType.CameraTarget,owner.coverage);
                    owner.capture.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);
                    owner.capture.SetViewport(camera.pixelRect);
                    camera.AddCommandBuffer(Stage,owner.capture);
                }
                catch (Exception error)
                {
                    owner.Release();
                    Debug.LogWarning("[SignatureVisual] Switch coverage unavailable: "+error.Message);
                    return false;
                }
            }
            mat.SetTexture("_RampMap",owner.coverage);
            return true;
        }

        private void Release()
        {
            if (capture!=null)
            {
                if (target) target.RemoveCommandBuffer(Stage,capture);
                capture.Release();
                capture=null;
            }
            if (coverage) { coverage.Release(); Destroy(coverage); coverage=null; }
            target=null;
        }
        private void OnDisable() { Release(); }
    }

    internal sealed class SignatureFxExpiry : MonoBehaviour
    {
        public SignatureFxExpiry(IntPtr ptr) : base(ptr) { }
        private ParticleSystem[] emitters;
        private float started;
        private bool switching;
        private float progress;
        private int lastFrame;
        internal void Track(ParticleSystem[] systems, bool isSwitch)
        {
            emitters=systems;
            switching=isSwitch;
            if (!switching) return;
            // The short switches are independent one-shots. Seed the first
            // rendered frame rather than consuming the asset load as delta time.
            progress=1f/60;
            lastFrame=Time.frameCount;
            foreach (var ps in emitters)
                if (ps) ps.Simulate(progress,false,true,false);
        }
        private void LateUpdate()
        {
            if (!switching || emitters==null || lastFrame==Time.frameCount) return;
            lastFrame=Time.frameCount;
            float dt=Mathf.Min(Time.unscaledDeltaTime,1f/30);
            progress+=dt;
            foreach (var ps in emitters)
                if (ps) ps.Simulate(dt,false,false,false);
        }
        private void OnEnable() { started = Time.unscaledTime; }
        private void Update()
        {
            float t = switching ? progress : Time.unscaledTime - started;
            if (emitters == null || t < .2f) return;
            if (switching && t<1.1f) return;
            if (!switching && t < 20f)
                foreach (var ps in emitters) if (ps && Gfl2Bool.ParticleSystemIsAlive(ps, false)) return;
            gameObject.SetActive(false);
            Destroy(gameObject);
        }
    }
}
