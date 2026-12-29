using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Gfl2.Destroyer
{
    internal static partial class SignatureVisual
    {
        // Source/renderer contain the original Unity modules. Retain the compact fields
        // so existing R1 appearance archives can still be loaded independently.
        private sealed class Effect
        {
            public string name, slot, mesh, mesh1, path, id, shapeMesh;
            public JObject source, renderer;
            public Surface material, trailMaterial;
            public bool disabled, trailOnly;
            public float[] pose, color, rotation, speed, lifetime;
            public float duration, delay, rate, simulationSpeed, length, velocity;
            public float[][] bursts, sizeKeys, alphaKeys, rgbKeys, size;
            public bool loop, prewarm, hold, uniform;
            public int capacity, render, alignment;
            public SourceShape shape;
        }

        private sealed class SourceShape
        {
            public int kind;
            public float angle, radius, length, thickness;
            public float[] position, rotation, scale;
        }

        private static float F(JToken t, string key, float fallback = 0f)
        {
            var value = t?[key];
            if (value == null || value.Type == JTokenType.Null) return fallback;
            float v = value.Value<float>();
            return float.IsNaN(v) ? fallback : v;
        }

        private static int I(JToken t, string key, int fallback = 0) =>
            t?[key]?.Value<int>() ?? fallback;
        private static bool B(JToken t, string key, bool fallback = false) =>
            t?[key]?.Value<bool>() ?? fallback;
        private static bool Enabled(JToken t) => B(t,"enabled");
        private static Vector3 V(JToken t, float fallback = 0f) =>
            new Vector3(F(t,"x",fallback), F(t,"y",fallback), F(t,"z",fallback));
        private static Color C(JToken t) =>
            new Color(F(t,"r",1), F(t,"g",1), F(t,"b",1), F(t,"a",1));
        private static Vector3 Vector(float[] v) => new Vector3(v[0],v[1],v[2]);

        private static AnimationCurve Keys(JToken data)
        {
            var keys = data?["m_Curve"] as JArray;
            if (keys == null || keys.Count == 0) return AnimationCurve.Constant(0f,1f,1f);
            var result = new Keyframe[keys.Count];
            for (int i=0; i<keys.Count; i++)
            {
                var k = keys[i];
                result[i] = new Keyframe(F(k,"time"),F(k,"value"),F(k,"inSlope"),F(k,"outSlope"),
                    F(k,"inWeight",1f/3f),F(k,"outWeight",1f/3f)) { weightedMode = (WeightedMode)I(k,"weightedMode") };
            }
            return new AnimationCurve(result);
        }

        private static ParticleSystem.MinMaxCurve Curve(JToken t, float fallback = 0f)
        {
            float scalar = F(t,"scalar",fallback);
            switch (I(t,"minMaxState"))
            {
                case 1: return new ParticleSystem.MinMaxCurve(scalar,Keys(t["maxCurve"]));
                case 2: return new ParticleSystem.MinMaxCurve(scalar,Keys(t["minCurve"]),Keys(t["maxCurve"]));
                case 3: return new ParticleSystem.MinMaxCurve(F(t,"minScalar"),scalar);
                default: return new ParticleSystem.MinMaxCurve(scalar);
            }
        }

        private static Gradient GradientKeys(JToken t)
        {
            var colors = new GradientColorKey[Mathf.Clamp(I(t,"m_NumColorKeys"),2,8)];
            var alpha = new GradientAlphaKey[Mathf.Clamp(I(t,"m_NumAlphaKeys"),2,8)];
            for (int i=0; i<colors.Length; i++)
                colors[i] = new GradientColorKey(C(t?["key"+i]), F(t,"ctime"+i,i*65535f)/65535f);
            for (int i=0; i<alpha.Length; i++)
                alpha[i] = new GradientAlphaKey(F(t?["key"+i],"a",1), F(t,"atime"+i,i*65535f)/65535f);
            var g = new Gradient { mode = (GradientMode)I(t,"m_Mode") };
            g.SetKeys(colors,alpha);
            return g;
        }

        private static ParticleSystem.MinMaxGradient GradientRange(JToken t)
        {
            switch (I(t,"minMaxState"))
            {
                case 1: return new ParticleSystem.MinMaxGradient(GradientKeys(t["maxGradient"]));
                case 2: return new ParticleSystem.MinMaxGradient(C(t["minColor"]), C(t["maxColor"]));
                case 3: return new ParticleSystem.MinMaxGradient(GradientKeys(t["minGradient"]), GradientKeys(t["maxGradient"]));
                case 4: return new ParticleSystem.MinMaxGradient(GradientKeys(t["maxGradient"])) { mode = ParticleSystemGradientMode.RandomColor };
                default: return new ParticleSystem.MinMaxGradient(C(t?["maxColor"]));
            }
        }

        private static readonly List<ParticleSystemVertexStream> FxStreams = new List<ParticleSystemVertexStream>
        {
            ParticleSystemVertexStream.Position, ParticleSystemVertexStream.Normal,
            ParticleSystemVertexStream.Color, ParticleSystemVertexStream.UV,
            ParticleSystemVertexStream.UV2, ParticleSystemVertexStream.Custom1XYZW,
            ParticleSystemVertexStream.Custom2XYZW
        };
        private static readonly List<ParticleSystemVertexStream> ArcStreams = new List<ParticleSystemVertexStream>
        {
            ParticleSystemVertexStream.Position,ParticleSystemVertexStream.Normal,
            ParticleSystemVertexStream.Color,ParticleSystemVertexStream.UV,ParticleSystemVertexStream.UV2,
            ParticleSystemVertexStream.Custom1XYZW,ParticleSystemVertexStream.Tangent
        };
        private static readonly List<ParticleSystemVertexStream> SurfaceStreams = new List<ParticleSystemVertexStream>
        {
            ParticleSystemVertexStream.Position,ParticleSystemVertexStream.Normal,
            ParticleSystemVertexStream.Tangent,ParticleSystemVertexStream.Color,ParticleSystemVertexStream.UV
        };

        private static bool IsParticleSurface(Effect e) =>
            e.render==(int)ParticleSystemRenderMode.Mesh && e.material?.maps!=null &&
            (string.Equals(e.material.shader,"gf_shader/pbr/character/uber",StringComparison.OrdinalIgnoreCase) ||
             string.Equals(e.material.shader,"gf_shader/pbr/character/ubertrans",StringComparison.OrdinalIgnoreCase));

        // 38173 E994 and 44165 E1378-E1416 have the same surface inputs as
        // the wardrobe props. Their particle tint is unrelated to albedo.
        private static Material ParticleSurface(Surface d, SignatureVisualLease lease)
        {
            var input=new Surface {
                name=d.name, shader=d.shader, queue=d.queue, alpha=d.alpha ||
                    d.shader.EndsWith("/ubertrans",StringComparison.OrdinalIgnoreCase),
                @base=d.@base, bump=d.bump, rmo=d.rmo, ramp=d.ramp, color=d.color,
                maps=d.maps, transforms=d.transforms, colors=d.colors, floats=d.floats,
                samplers=d.samplers, cut=d.cut, emission=d.emission
            };
            var m=StudioSurface(input,lease);
            if (!m) return null;
            // The prefab stores an sRGB colour, e.g. 0.240566. The captured
            // material buffer has its linear value (0.0472) at c11.x.
            Color baseColor=m.GetVector("_BaseColor");
            m.SetVector("_BaseColor",baseColor.linear);
            if (string.IsNullOrEmpty(d.@base)) m.SetTexture("_BaseMap",Texture2D.whiteTexture);
            if (string.IsNullOrEmpty(d.rmo))
            {
                // An untextured emissive insert binds UnityWhite at the RMO
                // slot. Its alpha is one, so preserve the emission multiplier.
                m.SetTexture("_RMOTex",Texture2D.whiteTexture);
                var channels=m.GetVector("_StockingFalloffColor");
                channels.y=1;
                m.SetVector("_StockingFalloffColor",channels);
            }
            return m;
        }

        private static void PlayEffects(Transform parent, Effect[] effects, HashSet<int> hidden, SignatureVisualLease lease,
            List<ParticleSystem> timeline = null)
        {
            if (effects == null || effects.Length == 0) return;
            var created = new Dictionary<Effect,ParticleSystem>();
            var ids = new Dictionary<string,ParticleSystem>(StringComparer.Ordinal);
            var children = new HashSet<ParticleSystem>();
            foreach (var e in effects)
            {
                if (e == null || e.material == null || e.disabled || (hidden != null && hidden.Contains(Slot(e.slot)))) continue;
                Transform node = null;
                try
                {
                    var mat = IsParticleSurface(e) ? ParticleSurface(e.material,lease) : null;
                    bool surface=mat!=null;
                    if (!surface) mat=EffectMaterial(e.material, lease, Enabled(e.source?["CustomDataModule"]));
                    node = Child(parent,e.name);
                    node.gameObject.SetActive(false);
                    if (e.pose != null) Place(node,e.pose);
                    int order = I(e.renderer,"m_SortingOrder");
                    if (!surface && e.material.queue < 0) mat.renderQueue = order <= 0 ? 2999 : 3001;
                    if ((!surface && TrySurfaceStrip(node,e,mat,lease)) || TryFixedEmitter(node,e,mat,lease,surface)) continue;
                    var ps = node.gameObject.AddComponent<ParticleSystem>();
                    ps.Stop(false,ParticleSystemStopBehavior.StopEmittingAndClear);
                    if (e.source == null) LegacyModules(ps,e);
                    else SourceModules(ps,e,lease);
                    var renderer = ps.GetComponent<ParticleSystemRenderer>();
                    renderer.sharedMaterial = e.trailOnly ? null : mat;
                    if (Enabled(e.source?["TrailModule"]))
                    {
                        renderer.trailMaterial = e.trailOnly || e.trailMaterial == null ? mat :
                            EffectMaterial(e.trailMaterial,lease,false);
                    }
                    renderer.renderMode = (ParticleSystemRenderMode)I(e.renderer,"m_RenderMode",e.render);
                    renderer.alignment = (ParticleSystemRenderSpace)I(e.renderer,"m_RenderAlignment",e.alignment);
                    renderer.lengthScale = F(e.renderer,"m_LengthScale",e.length);
                    renderer.velocityScale = F(e.renderer,"m_VelocityScale",e.velocity);
                    renderer.cameraVelocityScale = F(e.renderer,"m_CameraVelocityScale");
                    renderer.minParticleSize = F(e.renderer,"m_MinParticleSize");
                    renderer.maxParticleSize = F(e.renderer,"m_MaxParticleSize",1);
                    renderer.sortMode = (ParticleSystemSortMode)I(e.renderer,"m_SortMode");
                    renderer.sortingFudge = F(e.renderer,"m_SortingFudge");
                    renderer.sortingOrder = I(e.renderer,"m_SortingOrder");
                    // Source frame 12231 draws 23 interior emitters (order 0) before
                    // the translucent shell, then 6 exterior highlights (order 1).

                    renderer.pivot = V(e.renderer?["m_Pivot"]);
                    renderer.flip = V(e.renderer?["m_Flip"]);
                    renderer.normalDirection = F(e.renderer,"m_NormalDirection",1);
                    renderer.allowRoll = B(e.renderer,"m_AllowRoll",true);
                    renderer.shadowCastingMode = ShadowCastingMode.Off;
                    renderer.receiveShadows = false;
                    renderer.lightProbeUsage = LightProbeUsage.Off;
                    renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
                    if (!string.IsNullOrEmpty(e.mesh))
                    {
                        renderer.mesh = MeshAsset(e.mesh,lease,true);
                        if (!string.IsNullOrEmpty(e.mesh1) && e.mesh1!=e.mesh)
                        {
                            try
                            {
                                var alternate=MeshAsset(e.mesh1,lease,true);
                                renderer.SetMeshes(new[]{renderer.mesh,alternate});
                            }
                            catch (Exception ex)
                            {
                                Warn("Secondary particle mesh unavailable for "+e.name+": "+ex.Message);
                            }
                        }
                        // Crossed glow cards use partial UVs and can have opaque texels
                        // on an outer edge. Fade their footprint in the native card UV.
                        if (!surface && renderer.mesh.vertexCount <= 12 && mat.HasProperty("_EnableHolographicScanline"))
                            mat.SetFloat("_EnableHolographicScanline",mat.GetFloat("_EnableHolographicScanline")+262144);
                    }
                    // 51954 E1299 uses the same Arc VS as 32221 E1573. Its
                    // Custom1 vector has one value. Pad to XYZW to preserve
                    // the shader's TEXCOORD1.x after packing UV and UV2.
                    if (surface) renderer.SetActiveVertexStreams(SurfaceStreams);
                    else if (mat.HasProperty("_SourceArcNoise")) renderer.SetActiveVertexStreams(ArcStreams);
                    else if (Enabled(e.source?["CustomDataModule"])) renderer.SetActiveVertexStreams(FxStreams);
                    created[e] = ps;
                    if (!string.IsNullOrEmpty(e.id)) ids[e.id] = ps;
                }
                catch (Exception ex)
                {
                    if (node) Object.Destroy(node.gameObject);
                    Warn("Emitter " + (e.path ?? e.name) + " skipped. " + ex.Message);
                }
            }

            // The exporter flattens the transforms. Restore the emitter hierarchy before
            // starting playback so nested bursts cannot run both independently and by event.
            foreach (var pair in created)
            {
                var entries = pair.Key.source?["SubModule"]?["subEmitters"] as JArray;
                if (entries == null) continue;
                foreach (var link in entries)
                {
                    var key = link["emitter"]?["m_PathID"]?.ToString();
                    if (key == null || !ids.TryGetValue(key,out var child) || child == pair.Value) continue;
                    try
                    {
                        var sub = pair.Value.subEmitters;
                        sub.enabled = true;
                        child.transform.SetParent(pair.Value.transform,true);
                        sub.AddSubEmitter(child,(ParticleSystemSubEmitterType)I(link,"type"),
                            (ParticleSystemSubEmitterProperties)I(link,"properties"),F(link,"emitProbability",1));
                        children.Add(child);
                    }
                    catch (Exception ex) { Warn("Sub-emitter " + key + " skipped. " + ex.Message); }
                }
            }
            foreach (var pair in created)
            {
                var ps = pair.Value;
                var main = ps.main;
                // A preview can be created while its animated prop root is hidden.
                // Play on activation as well as on initial construction.
                main.playOnAwake = !children.Contains(ps);
                ps.gameObject.SetActive(true);
                // Destroy runs at frame end. A hierarchy scan can still pick up
                // emitters that failed configuration and are pending destruction.
                timeline?.Add(ps);
            }
            foreach (var ps in created.Values)
                if (ps.gameObject.activeInHierarchy && !children.Contains(ps) && !ps.isPlaying)
                    ps.Play(false);
        }

        private static void PlayEffect(Transform parent, Effect e, SignatureVisualLease lease) =>
            PlayEffects(parent,new[] { e }, null,lease);

        private static ParticleSystem.MinMaxCurve Range(float[] v) => v[0] == v[1] ?
            new ParticleSystem.MinMaxCurve(v[1]) : new ParticleSystem.MinMaxCurve(v[0],v[1]);

        private static void LegacyModules(ParticleSystem ps, Effect e)
        {
            var main = ps.main;
            main.useUnscaledTime = true;
            main.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;
            main.duration = Mathf.Max(.01f,e.duration);
            main.loop = e.loop;
            main.prewarm = e.loop && e.prewarm;
            main.startDelay = e.delay;
            main.startLifetime = Range(e.lifetime);
            main.startSpeed = Range(e.speed);
            main.simulationSpeed = e.simulationSpeed;
            ParticleSystem.MinMaxGradient startColor = Tint(e.color);
            main.startColor = startColor;
            main.startSize3D = !e.uniform;
            main.startSizeX = Range(e.size[0]);
            if (!e.uniform)
            {
                main.startSizeY = Range(e.size[1]);
                main.startSizeZ = Range(e.size[2]);
            }
            main.startRotation3D = true;
            main.startRotationX = e.rotation[0];
            main.startRotationY = e.rotation[1];
            main.startRotationZ = e.rotation[2];
            main.maxParticles = Mathf.Clamp(e.capacity,1,512);
            if (e.hold) main.ringBufferMode = ParticleSystemRingBufferMode.PauseUntilReplaced;
            if (e.shape != null)
            {
                WardrobeParticleCompat.ConfigureShape(ps, true,
                    (ParticleSystemShapeType)e.shape.kind,
                    Vector(e.shape.position), Vector(e.shape.rotation), Vector(e.shape.scale), Vector3.zero,
                    e.shape.angle, e.shape.length, e.shape.thickness, e.shape.radius);
            }
            else WardrobeParticleCompat.ConfigureShape(ps, false);
            var emission = ps.emission;
            emission.enabled = true;
            emission.rateOverTime = Mathf.Clamp(e.rate,0,256);
            if (e.bursts != null)
                WardrobeParticleCompat.SetBurstsSafe(emission, Array.ConvertAll(e.bursts,b => new ParticleSystem.Burst(b[0],(short)Mathf.Clamp(b[1],1,256))
                { cycleCount = (int)b[2], repeatInterval = Mathf.Max(.001f,b[3]), probability = b[4] }));
            if (e.sizeKeys != null && e.sizeKeys.Length > 0)
            {
                WardrobeParticleCompat.ConfigureSizeOverLifetime(ps, true, false,
                    new ParticleSystem.MinMaxCurve(1,new AnimationCurve(Array.ConvertAll(e.sizeKeys,b => new Keyframe(b[0],b[1])))));
            }
            if (e.alphaKeys != null && e.alphaKeys.Length > 1)
            {
                var gradient = new Gradient();
                gradient.SetKeys(Array.ConvertAll(e.rgbKeys,b => new GradientColorKey(new Color(b[1],b[2],b[3]),b[0])),
                                 Array.ConvertAll(e.alphaKeys,b => new GradientAlphaKey(b[1],b[0])));
                WardrobeParticleCompat.ConfigureColorOverLifetime(ps, startColor, new ParticleSystem.MinMaxGradient(gradient));
            }
        }
    }
}
