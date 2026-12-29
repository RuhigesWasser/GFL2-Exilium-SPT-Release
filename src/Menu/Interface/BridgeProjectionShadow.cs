using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Gfl2.MainMenu
{
    internal sealed partial class BridgeSceneStage
    {
        // Stage-local shadow. No global lights, shader variables, depth writes
        // or changes to the character renderer's materials are required.
        private const string ProjectionShaderName = "ElmoLounge/BridgeGarmentShadow";
        private const int ProjectionSize = 256;
        private const float ProjectionSpan = .336f;
        private CommandBuffer _projectionCommand;
        private RenderTexture _casterMask, _receiverMask;
        private Material _projectionCast, _projectionReceive, _projectionMultiply;
        private bool _projectionEnabled = true;
        private GameObject _projectionActor;
        private readonly List<ProjectionSurface> _projectionSurfaces = new List<ProjectionSurface>(12);

        private struct ProjectionSurface
        {
            internal SkinnedMeshRenderer Renderer;
            internal int Submesh;
        }

        public bool ProjectionShadowEnabled
        {
            get => _projectionEnabled;
            set
            {
                _projectionEnabled = value;
                if (!value)
                {
                    _projectionCommand?.Clear();
                    if (_projectionMultiply!=null) _projectionMultiply.SetTexture(BaseMapId, Texture2D.blackTexture);
                }
            }
        }

        public float ProjectionShadowStrength { get; set; } = .34f;

        // Register once, before adding the main AfterEverything resolve.
        private void EnsureProjectionShadow()
        {
            if (_projectionCommand != null || StageCamera == null) return;
            if (!_shaders.TryGetValue(ProjectionShaderName, out var shader) ||
                shader == null || !shader.isSupported || shader.passCount < 4)
            {
                _log?.LogWarning("[Bridge] No garment projection shader. Deck shadow remains available.");
                return;
            }
            Material Pass(string label)
            {
                var m = new Material(shader)
                {
                    name = "ElmoBridge." + label,
                    hideFlags = HideFlags.HideAndDontSave
                };
                m.SetFloat(ConcealLerpId, 0f);
                m.SetVector(BumpMapStId, Vector4.zero);
                return m;
            }
            _projectionCast = Pass("Cast");
            _projectionReceive = Pass("Receive");
            _projectionMultiply = Pass("Attenuate");
            _projectionMultiply.SetTexture(BaseMapId,Texture2D.blackTexture);
            _projectionCommand = new CommandBuffer { name = "ElmoBridge.DinergateGarmentShadow" };
            StageCamera.AddCommandBuffer(CameraEvent.AfterEverything, _projectionCommand);
        }

        private static RenderTexture ProjectionTarget(string label, int w, int h)
        {
            RenderTextureFormat format = SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.R8)
                ? RenderTextureFormat.R8 : RenderTextureFormat.ARGB32;
            var target = new RenderTexture(w, h, label == "GarmentCoverage" ? 24 : 0, format, RenderTextureReadWrite.Linear)
            {
                name = "ElmoBridge." + label, antiAliasing = 1,
                useMipMap = false, autoGenerateMips = false,
                wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave
            };
            target.Create();
            return target;
        }

        private static void DropProjectionTexture(ref RenderTexture target)
        {
            if (target == null) return;
            target.Release();
            Destroy(target);
            target = null;
        }

        private void GatherProjectionSurfaces(GameObject actor)
        {
            _projectionActor = actor;
            _projectionSurfaces.Clear();
            if (actor == null) return;
            foreach (var renderer in actor.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                var mesh = renderer.sharedMesh;
                if (mesh == null || renderer.name == "DollSlot_2") continue;
                var materials = renderer.sharedMaterials;
                for (int sub = 0; sub < mesh.subMeshCount && sub < materials.Length; ++sub)
                {
                    var material = materials[sub];
                    if (material == null || material.renderQueue >= 3000 ||
                        material.name.IndexOf("ShadowProxy", System.StringComparison.OrdinalIgnoreCase) >= 0)
                        continue;
                    _projectionSurfaces.Add(new ProjectionSurface { Renderer = renderer, Submesh = sub });
                }
            }
            _log?.LogInfo("[Bridge] Dinergate garment projection: " + _projectionSurfaces.Count +
                          " receiver submeshes, " + ProjectionSize + "px local caster.");
        }

        // Called once after the active adjutant has been posed. The mesh vertex
        // streams are read by DrawRenderer at render time. No BakeMesh or copies.
        private void TickProjectionShadow()
        {
            var cmd = _projectionCommand;
            if (cmd == null) return;
            cmd.Clear();
            _projectionMultiply.SetTexture(BaseMapId, Texture2D.blackTexture);
            if (!_projectionEnabled || ProjectionShadowStrength <= 0f || _antPose == null ||
                _antBody == null || !_antBody.gameObject.activeInHierarchy || StageCamera == null ||
                StageRenderTexture == null || _alphaSealQuadMesh == null || !StageCamera.enabled ||
                HoloFlightProgress > .27f) return;
            GameObject actor = _adjutantActor?.Root;
            if (!ReferenceEquals(actor, _projectionActor)) GatherProjectionSurfaces(actor);
            if (actor == null || !actor.activeInHierarchy || _projectionSurfaces.Count == 0) return;

            int w = StageDisplayTexture.width, h = StageDisplayTexture.height;
            if (_casterMask == null)
                _casterMask = ProjectionTarget("DinergateCaster", ProjectionSize, ProjectionSize);
            if (_receiverMask == null || _receiverMask.width != w || _receiverMask.height != h)
            {
                DropProjectionTexture(ref _receiverMask);
                _receiverMask = ProjectionTarget("GarmentCoverage", w, h);
                _projectionReceive.SetTexture(BaseMapId, _casterMask);

            }
            if (!_casterMask.IsCreated() && !_casterMask.Create()) return;
            if (!_receiverMask.IsCreated() && !_receiverMask.Create()) return;

            _projectionMultiply.SetTexture(BaseMapId, _receiverMask);
            Vector3 sun = new Vector3(MainLightDirVec.x, MainLightDirVec.y, MainLightDirVec.z).normalized;
            if (sun.sqrMagnitude < .9f) return;
            Vector3 basis = Mathf.Abs(sun.y) > .99f ? Vector3.right : Vector3.up;
            Vector3 u = Vector3.Cross(basis, sun).normalized / ProjectionSpan;
            Vector3 v = Vector3.Cross(sun, u);
            Vector3 center = _antBody.TransformPoint(new Vector3(0f, .314f, -.027f));
            _projectionReceive.SetVector(BaseColorId, new Vector4(center.x, center.y, center.z,
                Mathf.Clamp01(ProjectionShadowStrength)));
            _projectionReceive.SetVector(FinalTintId, new Vector4(u.x, u.y, u.z, 0f));
            _projectionReceive.SetVector(AoeSelectColorId, new Vector4(v.x, v.y, v.z, 0f));

            // The caster VS consumes this affine matrix directly as clip space.
            // Keep it invertible for Unity's per-draw inverse matrix update.
            Matrix4x4 ortho = Matrix4x4.identity;
            ortho.SetRow(0, new Vector4(2f*u.x, 2f*u.y, 2f*u.z, -2f*Vector3.Dot(u, center)));
            ortho.SetRow(1, new Vector4(2f*v.x, 2f*v.y, 2f*v.z, -2f*Vector3.Dot(v, center)));
            ortho.SetRow(2, new Vector4(sun.x, sun.y, sun.z, -Vector3.Dot(sun, center)));
            cmd.SetRenderTarget(_casterMask);
            cmd.SetViewport(new Rect(0,0,ProjectionSize,ProjectionSize));
            cmd.ClearRenderTarget(false, true, Color.clear);
            cmd.DrawMesh(_antPose, ortho * _antBody.localToWorldMatrix, _projectionCast, 0, 0);

            // EFT scales camera depth independently of the display target. Keep skinned
            // receiver depth private so it can never mismatch the colour attachment.
            cmd.SetRenderTarget(_receiverMask);
            cmd.SetViewport(new Rect(0,0,w,h));
            cmd.ClearRenderTarget(true, true, Color.clear);
            cmd.SetViewProjectionMatrices(StageCamera.worldToCameraMatrix, StageCamera.projectionMatrix);
            const int pass = 1;
            foreach (var surface in _projectionSurfaces)
            {
                var renderer = surface.Renderer;
                if (renderer == null || !renderer.enabled || renderer.forceRenderingOff ||
                    !renderer.gameObject.activeInHierarchy) continue;
                cmd.DrawRenderer(renderer, _projectionReceive, surface.Submesh, pass);
            }
            // Restore the camera target. The resolve buffer multiplies the receiver
            // only once, at the exact display extent, before taking UI blur samples.
            cmd.SetRenderTarget(StageRenderTexture);
        }

        private void ReleaseProjectionShadow()
        {
            if (_projectionCommand != null)
            {
                if (StageCamera != null)
                    StageCamera.RemoveCommandBuffer(CameraEvent.AfterEverything, _projectionCommand);
                _projectionCommand.Release();
                _projectionCommand = null;
            }
            DropProjectionTexture(ref _casterMask);
            DropProjectionTexture(ref _receiverMask);
            if (_projectionCast != null) Destroy(_projectionCast);
            if (_projectionReceive != null) Destroy(_projectionReceive);
            if (_projectionMultiply != null) Destroy(_projectionMultiply);
            _projectionCast = _projectionReceive = _projectionMultiply = null;
            _projectionActor = null;
            _projectionSurfaces.Clear();
        }
    }
}
