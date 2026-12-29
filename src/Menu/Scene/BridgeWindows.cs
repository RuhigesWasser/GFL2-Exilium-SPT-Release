using System;
using UnityEngine;

namespace Gfl2.MainMenu
{
    internal sealed partial class BridgeSceneStage
    {
        // Local renderer centres and straight vertex colours at the nine additive draws.
        // Each entry reuses the mesh in bridge_command_room.elmoscn, including its orientation.
        private struct WindowShaft
        {
            public string Node;
            public Vector3 Center;
            public Vector4 Tint;
            public int Queue;

            public WindowShaft(int index, float x, float y, float z, int r, int g, int b, int a, int queue)
            {
                Node = "VFXMesh_light_CM" + (index == 0 ? "" : " (" + index + ")");
                Center = new Vector3(x, y, z);
                Tint = new Vector4(r, g, b, a) * (1f / 255f);
                Queue = queue;
            }
        }

        // EID 6694 (the last table layer) falls between the first four and the last five draws.
        private static readonly WindowShaft[] WindowShafts =
        {
            new WindowShaft(7, -29.722063f, .644102f, -2.418197f, 229,166,110,67,3025),
            new WindowShaft(4, -19.205051f, .691529f, -3.980945f, 255,177,109,21,3025),
            new WindowShaft(2, -16.117715f, .930789f, -4.061329f, 255,177,109,61,3025),
            new WindowShaft(1, -12.735177f, .308101f, -3.125005f, 255,177,109,61,3025),
            new WindowShaft(0, -9.622751f, .787125f, -3.285446f, 255,177,109,79,3027),
            new WindowShaft(5, -6.566530f, 1.140874f, -3.904512f, 255,177,109,61,3027),
            new WindowShaft(3, -7.460013f, .826304f, -3.338980f, 255,214,144,105,3027),
            new WindowShaft(6, -3.509073f, 1.140747f, -4.032374f, 255,177,109,61,3027),
            new WindowShaft(8, -.946918f, 2.973675f, 1.104737f, 114,80,51,67,3027)
        };

        // The 5.0 client can expose the sheet module while stripping both tile
        // setters. Keep one complete cell per volume without changing the atlas
        // shared with other materials. The stage owns and disposes _textures.
        private Texture WindowFleckFrame(Texture atlas, bool window)
        {
            string name = atlas.name;
            if (name.EndsWith("#window", StringComparison.Ordinal) ||
                name.EndsWith("#aisle", StringComparison.Ordinal)) return atlas;
            string key = name + (window ? "#window" : "#aisle");
            if (_textures.TryGetValue(key, out var frame) && frame) return frame;
            if (!_textures.TryGetValue(name, out var source) || !source ||
                source.format != TextureFormat.BC7 ||
                (SystemInfo.copyTextureSupport & UnityEngine.Rendering.CopyTextureSupport.Basic) == 0)
                return _softParticleTex;

            try
            {
                // CopyTexture takes full-resolution coordinates, even when Unity
                // loaded a lower mip. The non-mipped destination uses GPU pixels.
                int width = source.width / 2, height = source.height / 2;
                int limit = source.activeMipmapLimit;
                int w = width >> limit, h = height >> limit;
                if (w < 4 || h < 4 || ((w | h) & 3) != 0 ||
                    (w << limit) * 2 != source.width || (h << limit) * 2 != source.height)
                    return _softParticleTex;
                frame = new Texture2D(w, h, source.format, false, !source.isDataSRGB)
                {
                    name = key,
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Bilinear
                };
                frame.Apply(false, true);
                Graphics.CopyTexture(source, 0, 0, window ? 0 : width, height, width, height, frame, 0, 0, 0, 0);
                _textures[key] = frame;
                return frame;
            }
            catch (Exception ex)
            {
                if (frame) Destroy(frame);
                _log?.LogWarning($"[Bridge] Using soft particle fallback for {key}: {ex.Message}");
                return _softParticleTex;
            }
        }

        private int CalibrateWindowParticles(bool cardsForDock)
        {
            if (!_shaders.TryGetValue("ElmoLounge/BridgeDust", out var shader) || shader == null || !shader.isSupported)
                return 0;
            int updated = 0;
            foreach (var ps in _vfxParticles)
            {
                if (ps == null || !ps.name.StartsWith("VFX_lizi", StringComparison.Ordinal)) continue;
                var renderer = ps.GetComponent<ParticleSystemRenderer>();
                if (renderer == null || renderer.sharedMaterial == null) continue;
                var mat = renderer.sharedMaterial;
                Texture tex = mat.GetTexture(BaseMapId);
                if (tex == null) continue;
                bool fleck = tex.name.StartsWith("glow_024_a_", StringComparison.OrdinalIgnoreCase);
                if (!fleck && !tex.name.StartsWith("glow_028_", StringComparison.OrdinalIgnoreCase)) continue;

                // Preserve the four scene-authored volumes, their rotations and independent drift.
                // The front window and the companion volume behind the camera share texture names.
                bool window = StageRoot.transform.InverseTransformPoint(ps.transform.position).x < -2.5f;
                ps.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
                if (fleck && !Il2CppParticleCompat.SupportsTextureGrid)
                    tex = WindowFleckFrame(tex, window);
                // The two near emitters in the original wide shot lie above
                // and behind the 28-degree E frustum. Keep their sprite sets
                // and animation, moving the local volumes to the two aisles.
                if(!window && cardsForDock){
                    ps.transform.SetPositionAndRotation(StageRoot.transform.TransformPoint(
                        fleck?new Vector3(-12f,.95f,1f):new Vector3(-6.8f,.94f,.65f)),StageRoot.transform.rotation);
                    Il2CppParticleCompat.SetShapeBox(ps, fleck?new Vector3(3.6f,2.9f,8.4f):new Vector3(2f,2f,4.6f), Vector3.zero, Vector3.zero);
                }
                var main = ps.main;
                main.startSize3D = false;
                main.prewarm = true;
                main.startDelay = 0f;
                main.loop = true;
                main.startLifetime = fleck ? new ParticleSystem.MinMaxCurve(2f, 4f) : new ParticleSystem.MinMaxCurve(1f, 2f);
                main.startSize = fleck ? new ParticleSystem.MinMaxCurve(.018f, .134f)
                                       : new ParticleSystem.MinMaxCurve(.105f, .64f);
                if (!window && cardsForDock)
                    main.startSize=fleck?new ParticleSystem.MinMaxCurve(.032f,.14f):new ParticleSystem.MinMaxCurve(.086f,.34f);
                Color minColor = fleck ? new Color32(31,23,15,60) : new Color32(32,25,24,8);
                Color maxColor = fleck ? new Color32(45,34,22,177) : new Color32(47,33,34,29);
                Il2CppParticleCompat.SetStartColorRange(ps, minColor, maxColor);
                // Five separate captures: 258–305 main specks, 84–101 secondary specks,
                // and 7–17 soft flecks. The original conversion capped both types at 72.
                main.maxParticles = fleck ? (window ? 316 : 107) : 18;
                var emission = ps.emission;
                emission.burstCount = 0;
                emission.rateOverTime = fleck ? (window ? 93f : 31f) : 7f;
                Il2CppParticleCompat.ConfigureSizeOverLifetime(ps, fleck, fleck ? new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                    new Keyframe(0f, .02f), new Keyframe(.27f, 1f),
                    new Keyframe(.59f, .87f), new Keyframe(1f, 0f))) : null);
                renderer.maxParticleSize = fleck ? .034f : .092f;
                mat.shader = shader;
                mat.renderQueue = fleck ? 3030 : 3029;
                mat.SetTexture(BaseMapId,tex);
                mat.SetVector(BaseColorId, fleck ? new Vector4(8.47419f,8.47419f,8.47419f,1f)
                                                : new Vector4(1.1545f,1.1913f,1.73585f,1f));
                mat.SetVector(FinalTintId, new Vector4(fleck ? 1f : 0f,cardsForDock?1:0,StageRoot.transform.position.y,0f));
                mat.SetFloat(ConcealLerpId, 0f);
                ps.Play(false);
                updated++;
            }
            return updated;
        }

        private bool _dockVistaActive;
        private MeshRenderer[] _dockPanes;
        public bool WindowReflectionsEnabled {get;set;}=true;
        public bool DockVistaActive => _dockVistaActive;

        private void AttachDockCards(Shader vista)
        {
            // Preserve the three authored renderers and both triangles of each
            // sightline. The side walls previously shared a panorama material.
            var surfaces = new MeshRenderer[3];
            var images = new Texture2D[3];
            var keys = new[] {"west", "front", "east"};
            var ids = new[] {"BR_0110_", "BR_0111_", "BR_0112_"};
            foreach(var r in StageRoot.GetComponentsInChildren<MeshRenderer>(true))
                for(int i=0;i<ids.Length;i++)
                    if(r.name.StartsWith(ids[i],StringComparison.Ordinal) && r.sharedMaterial!=null &&
                       r.sharedMaterial.shader==vista) surfaces[i]=r;
            for(int i=0;i<3;i++)
            {
                images[i]=GetOrLoadTexture("BridgeDock_"+keys[i]+".rawtex");
                if(!surfaces[i]||!images[i]||images[i].width<1024||images[i].mipmapCount<2)
                {
                    _log?.LogWarning("[Bridge] Incomplete dock exterior, retaining the original panorama. Missing "+keys[i]);
                    return;
                }
            }
            for(int i=0;i<3;i++)
            {
                var m=new Material(surfaces[i].sharedMaterial){name="Bridge.Dock."+keys[i]};
                _materials.Add(m);
                m.SetTexture(BaseMapId,images[i]);
                m.SetVector(BaseMapStId,new Vector4(1,1,0,0));
                m.SetVector(BaseColorId,Vector4.one);
                m.SetVector(FinalTintId,new Vector4(i==1?1:0,1,i==0?6.43f:(i==1?18.27f:18.23f),1));
                m.SetVector(BumpMapStId,Vector4.zero);
                surfaces[i].sharedMaterial=m;
            }
            _dockPanes=surfaces;
            // The port sill reveals the camera clear colour at a broadside
            // viewing angle. Extend this same pPlane1 down from its top edge
            // (local Z=-.5). The compiler uses the same overscan for its UVs.
            var port=surfaces[2].transform;
            const float skirt=.16f;
            port.position+=port.TransformVector(Vector3.forward*(skirt*.5f));
            var scale=port.localScale;
            scale.z*=1+skirt;
            port.localScale=scale;
            _dockVistaActive=true;
            _log?.LogInfo("[Bridge] Drydock cards 3/3: west, front, east.");
        }

        private void CalibrateBridgeWindows()
        {
            if (StageRoot == null) return;
            var frame = StageRoot.transform;
            if (!_shaders.TryGetValue("ElmoLounge/BridgeVista", out var vista) || vista == null || !vista.isSupported ||
                !_shaders.TryGetValue("ElmoLounge/BridgeShaft", out var shaft) || shaft == null || !shaft.isSupported)
            {
                _log?.LogWarning("[ElmoMainMenu] Window shaders unavailable. Keeping packaged window materials.");
                return;
            }

            // Only change these dedicated materials. Neither global fog nor the main light is touched.
            int cards = 0, rays = 0;
            foreach (var r in StageRoot.GetComponentsInChildren<MeshRenderer>(true))
            {
                Material m = r.sharedMaterial;
                if (m == null) continue;
                bool front = m.name == "s_slg_commandRoom_lit_BG_02";
                if (front || m.name == "s_slg_commandRoom_lit_BG_01")
                {
                    Texture panorama = m.GetTexture(BaseMapId);
                    if (panorama == null || !panorama.name.StartsWith("MP_05_", StringComparison.OrdinalIgnoreCase)) continue;
                    // EIDs 3942 / 3947 / 3951 have identical UV transforms but two HDR gains.
                    m.shader = vista;
                    m.renderQueue = 2000;
                    m.SetTexture(BaseMapId, panorama);
                    m.SetVector(BaseMapStId, new Vector4(1,1,0,0));
                    m.SetVector(BaseColorId, front ? new Vector4(13.76636f,13.76636f,13.69428f,1)
                                                    : new Vector4(2.14355f,2.14355f,2.13232f,1));
                    m.SetVector(FinalTintId, new Vector4(front ? 1 : 0,0,0,0));
                    m.SetFloat(ConcealLerpId, 0f);
                    cards++;
                }
                else if (r.name.StartsWith("VFXMesh_light_CM", StringComparison.Ordinal))
                {
                    Texture pattern = m.GetTexture(BaseMapId);
                    if (pattern == null || !pattern.name.StartsWith("line_000n3_", StringComparison.OrdinalIgnoreCase)) continue;
                    foreach (var row in WindowShafts)
                    {
                        if (r.name != row.Node) continue;
                        var mf = r.GetComponent<MeshFilter>();
                        if (mf == null || mf.sharedMesh == null || !mf.sharedMesh.isReadable) break;
                        Vector3[] local = mf.sharedMesh.vertices;
                        if (local.Length == 0) break;
                        // Renderer.bounds encloses the transformed local AABB. Fit the actual vertices.
                        Matrix4x4 toStage = frame.worldToLocalMatrix * r.transform.localToWorldMatrix;
                        var bounds = new Bounds(toStage.MultiplyPoint3x4(local[0]), Vector3.zero);
                        for (int i=1; i<local.Length; i++) bounds.Encapsulate(toStage.MultiplyPoint3x4(local[i]));
                        r.transform.position += frame.TransformVector(row.Center - bounds.center);
                        m.shader = shaft;
                        m.renderQueue = row.Queue;
                        m.SetTexture(BaseMapId, pattern);
                        m.SetVector(BaseMapStId, new Vector4(.88f,.50f,.11f,.22f));
                        m.SetVector(BaseColorId, row.Tint);
                        // The source has a separate depth fade and grades the sum in HDR. The bridge
                        // blends on display-referred RGB, so use reduced energy in this one pass.
                        // The v6 isolated draws kept the near glass within two per cent of the
                        // reference, but lost the softer scattering toward the forward stations.
                        // Adjust only the far volumes. Their positions stay fixed when flying in.
                        float forward = Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(10f,21f,-row.Center.x));
                        m.SetVector(FinalTintId, new Vector4(1.49804f,1.41176f,1.29412f,.68f+.23f*forward));
                        m.SetFloat(ConcealLerpId, 0f);
                        rays++;
                        break;
                    }
                }
            }
            // The sky contributes to the reflection view. The three cards already cover the direct
            // view, so the two sightlines above must retain separate exposure independent of the dome.
            if (_skyDomeRenderer != null && _skyDomeRenderer.sharedMaterial != null)
            {
                var sky = _skyDomeRenderer.sharedMaterial;
                if (sky.shader != null && sky.shader.name == "ElmoLounge/Gfl2Skybox")
                {
                    // The legacy dome uses gamma-space tints and a 2x multiplier. Compensate its
                    // convention against the measured 4.594794x radiance and the two fog limits.
                    sky.SetVector(BaseColorId,new Vector4(.9002f,.9098f,.8431f,1f));
                    sky.SetVector(AoeSelectColorId,new Vector4(1f,.9978f,.8868f,1f));
                    sky.SetVector(FinalTintId,new Vector4(266f*Mathf.Deg2Rad,-.22f,.36f,2.297397f));
                }
            }
            if(cards==3)AttachDockCards(vista);
            int dust = CalibrateWindowParticles(_dockVistaActive);
            _log?.LogInfo($"[ElmoMainMenu] Bridge windows: {cards}/3 exterior cards, {rays}/9 light shafts. Dust volumes: {dust}/4.");
        }
    }
}
