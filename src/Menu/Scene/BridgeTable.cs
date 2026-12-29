using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace Gfl2.MainMenu
{
    internal sealed partial class BridgeSceneStage
    {
        // Stage-local axes measured at the draw, with the stage offset applied by the parent.
        private sealed class TableLayer
        {
            public Transform Node;
            public Material Surface;
            public Vector4 Tint;

            public void SetGain(float gain)
            {
                var color = Tint;
                color.w *= gain;
                Surface.SetVector(BaseColorId, color);
            }
        }

        private TableLayer[] _tableLayers;
        private float _tableSeconds;
        private bool _hasTableProjection;

        private bool IsLegacyTableEffect(BridgeVfxSpec s)
        {
            if (_tableLayers == null || s == null || string.IsNullOrEmpty(s.Name)) return false;
            // The old command-room file also has a particle named "Particle System" at the window.
            if (Mathf.Abs(s.Pos.x + 14.37f) > 0.65f || Mathf.Abs(s.Pos.z) > 0.55f
                || Mathf.Abs(s.Pos.y + 0.14f) > 0.55f) return false;
            switch (s.Name.Trim().ToLowerInvariant())
            {
                case "dian":
                case "map":
                case "map_1":
                case "map_1 (1)":
                case "map_2":
                case "hud_map":
                case "line (1)":
                case "line (2)":
                case "particle system":
                case "particle system (1)":
                    return true;
                case "bian":
                case "glow_an":
                    // Only the dedicated shader covers the entire original glass opening.
                    return _hasTableProjection;
                default:
                    return false;
            }
        }

        private bool BuildMeasuredTable(Transform parent)
        {
            if (_tableLayers != null) return true;
            _shaders.TryGetValue("ElmoLounge/BridgeTableProjection", out var normal);
            _shaders.TryGetValue("ElmoLounge/BridgeTableGrid", out var add);
            bool dedicated = normal != null && add != null && normal.isSupported && add.isSupported;
            if (!dedicated)
            {
                _shaders.TryGetValue("ElmoLounge/Gfl2VfxAlpha", out normal);
                _shaders.TryGetValue("ElmoLounge/Gfl2VfxAdd", out add);
            }
            if (parent == null || normal == null || add == null || !normal.isSupported || !add.isSupported)
            {
                _log?.LogWarning("[ElmoMainMenu] Table shaders unavailable. Keeping the packaged table.");
                return false;
            }

            GameObject root = null;
            int firstMesh = _meshes.Count, firstMat = _materials.Count;
            try
            {
                // Resolve the full set before suppressing any packaged emitter or terrain.
                Texture2D Required(string name)
                {
                    var texture = GetOrLoadTexture(name);
                    if (texture == null) throw new InvalidOperationException("Missing " + name);
                    return texture;
                }
                var grid = Required("object_116_98192.rawtex");
                var gridNoise = Required("object_116_s_7501.rawtex");
                var band = Required("mask_014_re_57026.rawtex");
                root = new GameObject("BridgeTableProjection") { layer = BridgeLayer };
                root.SetActive(false);
                root.transform.SetParent(parent, false);
                var layers = new TableLayer[dedicated ? 8 : 7];
                // Batch_009's top glass spans X [-16.819,-11.931], Z [-1.109,1.109].
                // The cover is just above it, beneath the lower grid. Its shader draws
                // a narrow inset edge and feathers the corners against the metal.
                var deck = new Vector3(-14.375f, -0.242f, 0f);
                var world = parent.TransformPoint(deck);
                var unit = new Vector4(1f, 1f, 0f, 0f);
                // Frame 16834. The queue gap before 6694 leaves space for the cabin light shafts.
                void Layer(int i, string name, Vector3 center, Vector3 u, Vector3 v, Color32 color,
                    Vector4 tint, Texture2D main, Texture2D mask, Texture2D aux, Vector4 mainST,
                    Vector4 maskST, bool additive = false)
                {
                    var node = new GameObject(name) { layer = BridgeLayer };
                    node.transform.SetParent(root.transform, false);
                    node.transform.localPosition = center;
                    var mesh = new Mesh { name = name };
                    _meshes.Add(mesh);
                    u *= 0.5f;
                    v *= 0.5f;
                    mesh.vertices = new[] { -u - v, u - v, u + v, -u + v };
                    mesh.uv = new[] { Vector2.zero, Vector2.right, Vector2.one, Vector2.up };
                    mesh.colors32 = new[] { color, color, color, color };
                    mesh.triangles = new[] { 0, 1, 2, 0, 2, 3 };
                    mesh.RecalculateNormals();
                    mesh.RecalculateBounds();
                    mesh.UploadMeshData(true);
                    node.AddComponent<MeshFilter>().sharedMesh = mesh;

                    // Opaque furniture and actors have already populated the depth buffer.
                    // Keep the two horizontal fields on their original planes.
                    int queue = i == 7 ? 3018 : 3019 + i + (i == 6 ? 1 : 0);
                    var mat = new Material(additive ? add : normal) { name = name, renderQueue = queue };
                    _materials.Add(mat);
                    mat.SetTexture(BaseMapId, main);
                    mat.SetTexture(BumpMapId, mask);
                    mat.SetTexture(RmoTexId, aux ?? _whiteTex);
                    mat.SetTexture(DissolveTexId, additive ? gridNoise : _midGreyTex);
                    mat.SetTexture(RampMapId, _whiteTex);
                    mat.SetVector(BaseMapStId, mainST);
                    mat.SetVector(BumpMapStId, maskST);
                    mat.SetVector(RmoTexStId, unit);
                    mat.SetVector(DissolveTexStId, unit);
                    mat.SetVector(BaseColorId, tint);
                    mat.SetVector(HoloColorId, Vector4.one);
                    mat.SetVector(FinalTintId, dedicated ? new Vector4(i, 0f, 0f, 0f) : Vector4.zero);
                    mat.SetVector(AoeSelectColorId, dedicated ? new Vector4(world.x, world.y, world.z, 1f) : Vector4.zero);
                    mat.SetFloat(ConcealLerpId, 0f);
                    mat.SetFloat(EmissiveIntensityId, 1f);
                    mat.SetFloat(DissolveIntensityId, additive ? 0.08f : 0f);
                    mat.SetFloat(EnableHoloScanId, 0f);
                    mat.SetFloat(HoloWidthId, 1f);
                    // These BC7 images carry coverage in red. Their alpha channel is opaque.
                    mat.SetFloat(UseRampMapId, 2f);

                    var renderer = node.AddComponent<MeshRenderer>();
                    renderer.sharedMaterial = mat;
                    renderer.shadowCastingMode = ShadowCastingMode.Off;
                    renderer.receiveShadows = false;
                    renderer.lightProbeUsage = LightProbeUsage.Off;
                    renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
                    layers[i] = new TableLayer { Node = node.transform, Surface = mat, Tint = tint };
                }

                var gridU = Vector3.forward * 2.177946f;
                var gridV = Vector3.right * 4.807198f;
                var gridTint = new Vector4(0f, 1.223529f, 1.498039f, 1f);
                Layer(4, "Table_LowerGrid", new Vector3(-14.37f, -0.23f, -0.031058f), gridU, gridV,
                    new Color32(255, 255, 255, 59), gridTint, band, grid, null,
                    new Vector4(1f, 0.6f, 0f, 0f), new Vector4(5f, 5f, 0f, 0f), true);
                Layer(5, "Table_UpperGrid", new Vector3(-14.37f, -0.17f, -0.031058f), gridU, gridV,
                    new Color32(255, 255, 255, 76), gridTint, band, grid, null,
                    unit, new Vector4(3f, 2f, 0f, 0f), true);
                if (dedicated)
                    Layer(7, "Table_Glass", deck, Vector3.forward * 2.218f, Vector3.right * 4.888f,
                        new Color32(255, 255, 255, 255), Vector4.one, _whiteTex, _whiteTex, null, unit, unit);

                _tableLayers = layers;
                _hasTableProjection = dedicated;
                PrepareTableLinear(world);
                _regionParent=root.transform;
                _tableSeconds = 0f;
                ApplyTableTime(0f);
                root.SetActive(true);
                _log?.LogInfo("[ElmoMainMenu] Table: glass, rim and both floor grids. HDR projection=" + dedicated);
                return true;
            }
            catch (Exception e)
            {
                _tableLayers = null;
                _tableLinear = null;
                _tableDraws = null;
                _hasTableProjection = false;
                if (root != null) { root.SetActive(false); Destroy(root); }
                for (int i = firstMat; i < _materials.Count; i++) Destroy(_materials[i]);
                for (int i = firstMesh; i < _meshes.Count; i++) Destroy(_meshes[i]);
                _materials.RemoveRange(firstMat, _materials.Count - firstMat);
                _meshes.RemoveRange(firstMesh, _meshes.Count - firstMesh);
                _log?.LogWarning("[ElmoMainMenu] Keeping the packaged table. " + e.Message);
                return false;
            }
        }

        private void TickMeasuredTable()
        {
            if (_tableLayers == null) return;
            _tableSeconds += Time.unscaledDeltaTime;
            ApplyTableTime(_tableSeconds);
        }

        // Authored particle gradients in the packaged command-room scene. Both grids
        // use the same envelope, with independent lifetimes of two and six seconds.
        private static float GridEnvelope(float age)
        {
            return Mathf.Clamp01(Mathf.Min(age / 0.135f, (1f - age) / 0.174f));
        }

        private void ApplyTableTime(float t)
        {
            var a=_tableLayers;
            float phase=t+284.070282f;
            // Original 15-second pan, reveal and intensity curves drive the new
            // relief. Neither of the old perpendicular scan planes is spawned.
            float pan=Mathf.Repeat(t / 3f + 3.95828f,5f);
            float age=pan*.2f;
            float cutoff=Mathf.Clamp01(Mathf.Max(1f-age/.0839f,(age-.853f)/.097f));
            float dim = Mathf.Min(Mathf.InverseLerp(0.247f, 0.332f, age),
                                  1f - Mathf.InverseLerp(0.485f, 0.559f, age));
            float pulse = 1f - 0.216f * dim;
            float lower = GridEnvelope(Mathf.Repeat((t + 1.08f) / 6f, 1f));
            float upper = GridEnvelope(Mathf.Repeat((t + 0.82f) / 2f, 1f));
            if(!TableLinearEnabled){
                a[4].SetGain(lower);
                a[5].SetGain(upper);
            }
            SetTableLinearState(phase, pan, cutoff, pulse, pulse * (242f / 255f),
                                lower * (59f / 255f), upper * (76f / 255f));
        }
    }
}
