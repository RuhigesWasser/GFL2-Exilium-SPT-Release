using System;
using System.Collections.Generic;
using UnityEngine;

namespace Gfl2.MainMenu
{
    internal sealed partial class BridgeSceneStage
    {
        // Per-stage state only. Keep the original material instances so that the
        // planar reflection pass can continue to update their textures and UVs.
        private sealed class DockLightState
        {
            internal Vector4 Key;
            internal Color Clear;
            internal readonly List<Renderer> Hidden = new List<Renderer>(10);
            internal readonly Dictionary<Material,Vector4> Receivers = new Dictionary<Material,Vector4>();
            internal readonly Dictionary<Material,Vector4> Dust = new Dictionary<Material,Vector4>();

            internal void Hide(Renderer r)
            {
                if (r == null || !r.enabled) return;
                Hidden.Add(r);
                r.enabled = false;
            }
        }

        private DockLightState _dockLights;
        private GameObject _dockFittings;

        // Allows same-frame lighting comparisons without loading the scene again.
        public bool DockLightingEnabled
        {
            get => _dockLights != null;
            set
            {
                if (value && _dockVistaActive) ApplyDockLighting();
                else RestoreDockLighting();
            }
        }

        // Called after window calibration and before the fallback probe capture.
        // BridgeVista now contains the dock and must remain visible in both views.
        private void ApplyDockLighting()
        {
            if (!_dockVistaActive) { RestoreDockLighting(); return; }
            if (_dockLights != null || StageRoot == null || StageCamera == null) return;

            var state = new DockLightState { Key = MainLightColorVec, Clear = StageCamera.backgroundColor };
            _dockLights = state;
            try
            {
                // The existing camera guard scopes this linear key to the bridge.
                // Retain its direction for the companion's local shadow projection.
                MainLightColorVec = new Vector4(.105f, .135f, .165f, 1f);
                StageCamera.backgroundColor = new Color(.022f, .031f, .047f, 1f);
                if (_dockFittings==null) BuildDockFittings();
                if (_dockFittings!=null) _dockFittings.SetActive(true);
                if (_tableLinear!=null) _tableLinear.SetVector(BumpMapStId,new Vector4(1,0,0,0));
                state.Hide(_skyDomeRenderer);
                int shafts = 0;
                foreach (var r in StageRoot.GetComponentsInChildren<MeshRenderer>(true))
                {
                    if (!r.name.StartsWith("VFXMesh_light_CM", StringComparison.Ordinal)) continue;
                    state.Hide(r);
                    ++shafts;
                }

                // Only the bridge's own room materials opt into the dock response.
                // Never touch the table layers, projectors or wardrobe materials.
                foreach (var m in _materials)
                {
                    if (m == null || m.shader == null) continue;
                    if (m.shader.name == "ElmoLounge/RoomBakedGI_BridgeMeasured")
                    {
                        if (state.Receivers.ContainsKey(m)) continue;
                        // DissolveIntensity is rewritten by the planar pass. The
                        // measured opaque shader reserves negative tint.w for the dock.
                        var tint=m.GetVector(FinalTintId);
                        state.Receivers.Add(m,tint);
                        tint.w=-1;
                        m.SetVector(FinalTintId,tint);
                    }
                    else if (m.shader.name == "ElmoLounge/BridgeDust" && !state.Dust.ContainsKey(m))
                    {
                        // The existing particles carry warm vertex colours. Compensate
                        // them in the material so already emitted specks change too.
                        Vector4 gain = m.GetVector(BaseColorId);
                        state.Dust.Add(m, gain);
                        bool fine = m.GetVector(FinalTintId).x > .5f;
                        var tint = fine ? new Vector4(.87f, 1.10f, 1.28f, 1f)
                                        : new Vector4(1.38f, 1.84f, 2.16f, 1f);
                        m.SetVector(BaseColorId, Vector4.Scale(gain, tint));
                    }
                }
                _log?.LogInfo($"[Bridge] Dock lighting: {state.Receivers.Count} surfaces, {shafts} shafts off, {state.Dust.Count} cooled dust volumes.");
            }
            catch (Exception ex)
            {
                RestoreDockLighting();
                _log?.LogWarning("[Bridge] Restored cabin lighting after dock setup failed: " + ex.Message);
            }
        }

        private void RestoreDockLighting()
        {
            var state = _dockLights;
            if (state == null) return;
            if (_dockFittings!=null) _dockFittings.SetActive(false);
            if (_tableLinear!=null) _tableLinear.SetVector(BumpMapStId,Vector4.zero);
            MainLightColorVec = state.Key;
            if (StageCamera != null) StageCamera.backgroundColor = state.Clear;
            foreach (var r in state.Hidden) if (r != null) r.enabled = true;
            foreach (var entry in state.Receivers)
                if (entry.Key != null) entry.Key.SetVector(FinalTintId, entry.Value);
            foreach (var entry in state.Dust)
                if (entry.Key != null) entry.Key.SetVector(BaseColorId, entry.Value);
            _dockLights = null;
        }
    }
}
