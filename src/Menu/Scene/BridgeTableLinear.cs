using System;
using UnityEngine;

namespace Gfl2.MainMenu
{
    internal sealed partial class BridgeSceneStage
    {
        // Local, depth-tested composite. The rest of the bridge already outputs
        // display colours, so blending linear emission into that RT is incorrect.
        private Material _tableLinear;
        private MeshRenderer[] _tableDraws;
        private MaterialPropertyBlock[] _tableEdges;
        private bool _requestTableLinear = true;

        public bool TableLinearEnabled
        {
            get => _tableLinear != null && _requestTableLinear;
            set
            {
                _requestTableLinear = value;
                if (_tableLinear == null || _tableDraws == null) return;
                for (int k = 4; k <= 5; k++)
                {
                    var r = _tableDraws[k];
                    bool edge = value && _tableEdges[k] != null;
                    r.sharedMaterial = edge ? _tableLinear : _tableLayers[k].Surface;
                    r.SetPropertyBlock(edge ? _tableEdges[k] : null);
                    r.enabled = !value || edge;
                }
                _tableDraws[7].sharedMaterial = value ? _tableLinear : _tableLayers[7].Surface;
                // Both glass emitters sit at y=-.233, under the physical metal
                // lip at -.2256. Let that lip clip them through the depth buffer.
                var surface = _tableDraws[7].transform;
                surface.localPosition = new Vector3(-14.375f, value ? -.233f : -.242f, 0f);
                surface.localScale = value
                    ? new Vector3(4.968f/4.888f,1f,2.286f/2.218f) : Vector3.one;
            }
        }

        private void PrepareTableLinear(Vector3 deck)
        {
            if (!_hasTableProjection || _tableLayers.Length != 8 ||
                !_shaders.TryGetValue("ElmoLounge/BridgeTableLinear", out var shader) ||
                shader == null || !shader.isSupported) return;
            try
            {
                Texture2D Load(string part, int width, int height)
                {
                    var tex = GetOrLoadTexture("BridgeTable_" + part + "Linear.rawtex");
                    if (tex == null || tex.width != width || tex.height != height || tex.format != TextureFormat.RGBAHalf)
                        throw new InvalidOperationException("Missing or incompatible linear table texture " + part);
                    tex.anisoLevel = 9;
                    return tex;
                }
                var effects = Load("Effect", 256, 256);
                var grids = Load("Grid", 512, 512);
                var cutoff = Load("Cutoff", 64, 64);

                var draws = new MeshRenderer[8];
                for (int i = 0; i < draws.Length; i++)
                {
                    if (_tableLayers[i]==null)continue;
                    draws[i] = _tableLayers[i].Node.GetComponent<MeshRenderer>();
                    if (draws[i] == null) throw new InvalidOperationException("Missing table draw " + i);
                }
                var m = new Material(shader) { name = "Table_LinearComposite", renderQueue = 3024 };
                _materials.Add(m);
                m.SetTexture(BaseMapId, _whiteTex);
                m.SetTexture(BumpMapId, effects);
                m.SetTexture(RmoTexId, grids);
                m.SetTexture(DissolveTexId, cutoff);
                m.SetTexture(RampMapId, _whiteTex);
                m.SetVector(AoeSelectColorId, new Vector4(deck.x, deck.y, deck.z, 0f));
                m.SetFloat(ConcealLerpId, 0f);
                m.SetVector(BumpMapStId, Vector4.zero);
                // Preserve the raised field beyond the edge of the glass.
                _tableEdges = new MaterialPropertyBlock[7];
                foreach (int k in new[] { 5 })
                {
                    var props = new MaterialPropertyBlock();
                    props.SetVector(AoeSelectColorId,new Vector4(deck.x,deck.y,deck.z,k+1));
                    _tableEdges[k] = props;
                }
                _tableDraws = draws;
                _tableLinear = m;
                TableLinearEnabled = _requestTableLinear;
                _log?.LogInfo("[ElmoMainMenu] Table linear composite available, enabled=" + TableLinearEnabled);
            }
            catch (Exception e)
            {
                if (_tableDraws != null)
                {
                    for (int i = 4; i <= 5; i++)
                    {
                        _tableDraws[i].SetPropertyBlock(null);
                        _tableDraws[i].sharedMaterial = _tableLayers[i].Surface;
                        _tableDraws[i].enabled = true;
                    }
                    _tableDraws[7].sharedMaterial = _tableLayers[7].Surface;
                }
                _tableDraws = null;
                _tableLinear = null;
                _log?.LogWarning("[ElmoMainMenu] Using separate table layers: " + e.Message);
            }
        }

        private void SetTableLinearState(float phase, float pan,
            float cutoff, float contour, float flow, float lower, float upper)
        {
            TickRegion(phase,pan,cutoff,contour,flow);
            if (_tableLinear == null) return;
            _tableLinear.SetVector(FinalTintId, new Vector4(0, 0, Mathf.Repeat(phase, 10f), Mathf.Repeat(pan, 1f)));
            _tableLinear.SetVector(BaseColorId, new Vector4(contour, flow, lower, upper));
            var forward=StageCamera != null ? StageCamera.transform.forward : Vector3.zero;
            _tableLinear.SetVector(DissolveTexStId, new Vector4(cutoff, forward.x, forward.y, forward.z));
        }
    }
}
