using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace Gfl2.Destroyer
{
    internal static partial class SignatureVisual
    {
        private static void SourceModules(ParticleSystem ps, Effect effect, SignatureVisualLease lease)
        {
            var p = effect.source;
            var init = p["InitialModule"];
            var main = ps.main;
            main.useUnscaledTime = true;
            main.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;
            main.duration = Mathf.Max(.01f,F(p,"lengthInSec",effect.duration));
            main.loop = B(p,"looping",effect.loop);
            main.prewarm = main.loop && B(p,"prewarm");
            main.startDelay = Curve(p["startDelay"]);
            main.startLifetime = Curve(init["startLifetime"],1);
            main.startSpeed = Curve(init["startSpeed"]);
            bool size3D = B(init,"size3D");
            main.startSize3D = size3D;
            main.startSizeX = Curve(init["startSize"],1);
            if (size3D)
            {
                main.startSizeY = Curve(init["startSizeY"],1);
                main.startSizeZ = Curve(init["startSizeZ"],1);
            }
            bool rot3D = B(init,"rotation3D");
            main.startRotation3D = rot3D;
            if (rot3D)
            {
                main.startRotationX = Curve(init["startRotationX"]);
                main.startRotationY = Curve(init["startRotationY"]);
            }
            main.startRotationZ = Curve(init["startRotation"]);
            main.flipRotation = F(init,"randomizeRotationDirection");
            main.gravityModifier = Curve(init["gravityModifier"]);
            var startColor = GradientRange(init["startColor"]);
            main.startColor = startColor;
            main.maxParticles = Mathf.Clamp(I(init,"maxNumParticles",128),1,2048);
            main.simulationSpeed = Mathf.Max(0f,F(p,"simulationSpeed",1));
            main.simulationSpace = I(p,"moveWithTransform") == 1 ? ParticleSystemSimulationSpace.World : ParticleSystemSimulationSpace.Local;
            main.scalingMode = (ParticleSystemScalingMode)I(p,"scalingMode");
            // Exported emitter poses are in model space. Include the presentation
            // root's nonuniform scale in world view, as the attached meshes do.
            if (lease.World && main.scalingMode==ParticleSystemScalingMode.Local)
                main.scalingMode=ParticleSystemScalingMode.Hierarchy;
            main.ringBufferMode = (ParticleSystemRingBufferMode)I(p,"ringBufferMode");
            if (main.ringBufferMode == ParticleSystemRingBufferMode.LoopUntilReplaced)
                main.ringBufferLoopRange = new Vector2(F(p["ringBufferLoopRange"],"x"),F(p["ringBufferLoopRange"],"y",1));
            if (!B(p,"autoRandomSeed",true))
                ps.randomSeed = unchecked((uint)(p["randomSeed"]?.Value<long>() ?? 1L));

            var emission = ps.emission;
            var data = p["EmissionModule"];
            bool emissionOn = Enabled(data);
            emission.enabled = emissionOn;
            if (emissionOn)
            {
                emission.rateOverTime = Curve(data["rateOverTime"]);
                emission.rateOverDistance = Curve(data["rateOverDistance"]);
                if (data["m_Bursts"] is JArray list && list.Count > 0)
                {
                    var bursts = new ParticleSystem.Burst[list.Count];
                    for (int i = 0; i < list.Count; i++)
                    {
                        var b = list[i];
                        bursts[i] = new ParticleSystem.Burst(F(b,"time"),Curve(b["countCurve"],1)) {
                            cycleCount = I(b,"cycleCount",1), repeatInterval = Mathf.Max(.001f,F(b,"repeatInterval",.01f)),
                            probability = Mathf.Clamp01(F(b,"probability",1))
                        };
                    }
                    WardrobeParticleCompat.SetBurstsSafe(emission, bursts);
                }
            }

            data = p["ShapeModule"];
            bool shapeEn = Enabled(data);
            if (shapeEn)
            {
                WardrobeParticleCompat.ConfigureShape(ps, true,
                    (ParticleSystemShapeType)I(data,"type"),
                    V(data["m_Position"]), V(data["m_Rotation"]), V(data["m_Scale"],1), V(data["boxThickness"]),
                    F(data,"angle"), F(data,"length",1), F(data,"radiusThickness",1), F(data["radius"],"value",1),
                    (ParticleSystemShapeMultiModeValue)I(data["radius"],"mode"), F(data["radius"],"spread"), Curve(data["radius"]?["speed"],1),
                    F(data["arc"],"value",360), (ParticleSystemShapeMultiModeValue)I(data["arc"],"mode"), F(data["arc"],"spread"), Curve(data["arc"]?["speed"],1),
                    F(data,"randomDirectionAmount"), F(data,"randomPositionAmount"), F(data,"sphericalDirectionAmount"), B(data,"alignToDirection"),
                    !string.IsNullOrEmpty(effect.shapeMesh) ? MeshAsset(effect.shapeMesh,lease,true) : null,
                    (ParticleSystemMeshShapeType)I(data,"placementMode"), F(data,"m_MeshNormalOffset"), B(data,"m_UseMeshColors"));
            }
            else WardrobeParticleCompat.ConfigureShape(ps, false);

            data = p["ColorModule"];
            if (Enabled(data))
                WardrobeParticleCompat.ConfigureColorOverLifetime(ps, startColor, GradientRange(data["gradient"]));

            data = p["SizeModule"];
            if (Enabled(data))
            {
                bool sep = B(data,"separateAxes");
                WardrobeParticleCompat.ConfigureSizeOverLifetime(ps, true, sep,
                    Curve(data["curve"],1), sep ? Curve(data["y"],1) : null, sep ? Curve(data["z"],1) : null);
            }
            data = p["RotationModule"];
            if (Enabled(data))
            {
                var rotation = ps.rotationOverLifetime;
                rotation.enabled = true;
                bool rotSep = B(data,"separateAxes");
                rotation.separateAxes = rotSep;
                if (rotSep)
                {
                    rotation.x = Curve(data["x"]);
                    rotation.y = Curve(data["y"]);
                }
                rotation.z = Curve(data["curve"]);
            }

            data = p["UVModule"];
            if (Enabled(data))
            {
                WardrobeParticleCompat.ConfigureTextureSheet(ps, true,
                    Mathf.Max(1,I(data,"tilesX")), Mathf.Max(1,I(data,"tilesY")),
                    (ParticleSystemAnimationType)I(data,"animationType"), (ParticleSystemAnimationRowMode)I(data,"rowMode"),
                    I(data,"rowIndex"), Mathf.Max(1,I(data,"cycles",1)),
                    Curve(data["startFrame"]), Curve(data["frameOverTime"]), (UVChannelFlags)I(data,"uvChannelMask",1));
            }
            data = p["CustomDataModule"];
            if (Enabled(data))
            {
                WardrobeParticleCompat.EnableCustomData(ps);
                for (int i=0; i<2; i++)
                {
                    var mode = (ParticleSystemCustomDataMode)I(data,"mode"+i);
                    if (mode == ParticleSystemCustomDataMode.Vector)
                    {
                        int count = Mathf.Clamp(I(data,"vectorComponentCount"+i,4),1,4);
                        var curves = new ParticleSystem.MinMaxCurve[count];
                        for (int j=0; j<count; j++) curves[j] = Curve(data["vector"+i+"_"+j]);
                        WardrobeParticleCompat.SetCustomDataVector(ps, i, count, curves);
                    }
                    else if (mode == ParticleSystemCustomDataMode.Color)
                        WardrobeParticleCompat.SetCustomDataColor(ps, i, GradientRange(data["color"+i]));
                    else
                        WardrobeParticleCompat.SetCustomDataDisabled(ps, i);
                }
            }
            SourceDynamics(ps,p);
        }

        private static ParticleSystemSimulationSpace Space(JToken data) =>
            B(data,"inWorldSpace") ? ParticleSystemSimulationSpace.World : ParticleSystemSimulationSpace.Local;

        private static void SourceDynamics(ParticleSystem ps, JToken p)
        {
            var data = p["VelocityModule"];
            if (Enabled(data))
            {
                WardrobeParticleCompat.ConfigureVelocity(ps, Space(data),
                    Curve(data["x"]), Curve(data["y"]), Curve(data["z"]),
                    Curve(data["orbitalX"]), Curve(data["orbitalY"]), Curve(data["orbitalZ"]),
                    Curve(data["orbitalOffsetX"]), Curve(data["orbitalOffsetY"]), Curve(data["orbitalOffsetZ"]),
                    Curve(data["radial"]), Curve(data["speedModifier"],1));
            }
            data = p["ClampVelocityModule"];
            if (Enabled(data))
            {
                var limiter = ps.limitVelocityOverLifetime;
                limiter.enabled = true;
                limiter.space = Space(data);
                bool limSep = B(data,"separateAxis");
                limiter.separateAxes = limSep;
                if (limSep)
                {
                    limiter.limitX = Curve(data["x"]);
                    limiter.limitY = Curve(data["y"]);
                    limiter.limitZ = Curve(data["z"]);
                }
                else limiter.limit = Curve(data["magnitude"]);
                limiter.dampen = F(data,"dampen");
                limiter.drag = Curve(data["drag"]);
                limiter.multiplyDragByParticleSize = B(data,"multiplyDragByParticleSize");
                limiter.multiplyDragByParticleVelocity = B(data,"multiplyDragByParticleVelocity");
            }
            data = p["NoiseModule"];
            if (Enabled(data))
            {
                bool sep = B(data,"separateAxes");
                bool remapEn = B(data,"remapEnabled");
                WardrobeParticleCompat.ConfigureNoise(ps, sep,
                    Curve(data["strength"]), sep ? Curve(data["strengthY"]) : null, sep ? Curve(data["strengthZ"]) : null,
                    F(data,"frequency",.5f), B(data,"damping"), Mathf.Clamp(I(data,"octaves",1),1,4),
                    F(data,"octaveMultiplier",.5f), F(data,"octaveScale",2), (ParticleSystemNoiseQuality)I(data,"quality"),
                    Curve(data["scrollSpeed"]), remapEn, remapEn ? Curve(data["remap"]) : null,
                    Curve(data["positionAmount"],1), Curve(data["rotationAmount"]), Curve(data["sizeAmount"]));
            }
            data = p["TrailModule"];
            if (Enabled(data))
            {
                WardrobeParticleCompat.ConfigureTrails(ps,
                    (ParticleSystemTrailMode)I(data,"mode"), Mathf.Clamp01(F(data,"ratio",1)),
                    Curve(data["lifetime"],1), F(data,"minVertexDistance",.1f),
                    (ParticleSystemTrailTextureMode)I(data,"textureMode"), Mathf.Max(1,I(data,"ribbonCount",1)),
                    F(data,"shadowBias",.5f), B(data,"worldSpace"), B(data,"dieWithParticles"),
                    B(data,"sizeAffectsWidth"), B(data,"sizeAffectsLifetime"), B(data,"inheritParticleColor"),
                    B(data,"generateLightingData"), B(data,"splitSubEmitterRibbons"), B(data,"attachRibbonsToTransform"),
                    GradientRange(data["colorOverLifetime"]), GradientRange(data["colorOverTrail"]), Curve(data["widthOverTrail"],1));
            }
            data = p["ForceModule"];
            if (Enabled(data))
            {
                WardrobeParticleCompat.ConfigureForce(ps, Space(data),
                    Curve(data["x"]), Curve(data["y"]), Curve(data["z"]), B(data,"randomizePerFrame"));
            }
        }
    }
}
