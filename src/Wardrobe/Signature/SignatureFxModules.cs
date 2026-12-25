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
            main.startSize3D = B(init,"size3D");
            main.startSizeX = Curve(init["startSize"],1);
            if (main.startSize3D)
            {
                main.startSizeY = Curve(init["startSizeY"],1);
                main.startSizeZ = Curve(init["startSizeZ"],1);
            }
            main.startRotation3D = B(init,"rotation3D");
            if (main.startRotation3D)
            {
                main.startRotationX = Curve(init["startRotationX"]);
                main.startRotationY = Curve(init["startRotationY"]);
            }
            main.startRotationZ = Curve(init["startRotation"]);
            main.flipRotation = F(init,"randomizeRotationDirection");
            main.gravityModifier = Curve(init["gravityModifier"]);
            main.startColor = GradientRange(init["startColor"]);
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
            emission.enabled = Enabled(data);
            if (emission.enabled)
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
                    emission.SetBursts(bursts);
                }
            }

            data = p["ShapeModule"];
            var shape = ps.shape;
            shape.enabled = Enabled(data);
            if (shape.enabled)
            {
                shape.shapeType = (ParticleSystemShapeType)I(data,"type");
                shape.position = V(data["m_Position"]);
                shape.rotation = V(data["m_Rotation"]);
                shape.scale = V(data["m_Scale"],1);
                shape.boxThickness = V(data["boxThickness"]);
                shape.angle = F(data,"angle");
                shape.length = F(data,"length",1);
                shape.radiusThickness = F(data,"radiusThickness",1);
                shape.radius = F(data["radius"],"value",1);
                shape.radiusMode = (ParticleSystemShapeMultiModeValue)I(data["radius"],"mode");
                shape.radiusSpread = F(data["radius"],"spread");
                shape.radiusSpeed = Curve(data["radius"]?["speed"],1);
                shape.arc = F(data["arc"],"value",360);
                shape.arcMode = (ParticleSystemShapeMultiModeValue)I(data["arc"],"mode");
                shape.arcSpread = F(data["arc"],"spread");
                shape.arcSpeed = Curve(data["arc"]?["speed"],1);
                shape.randomDirectionAmount = F(data,"randomDirectionAmount");
                shape.randomPositionAmount = F(data,"randomPositionAmount");
                shape.sphericalDirectionAmount = F(data,"sphericalDirectionAmount");
                shape.alignToDirection = B(data,"alignToDirection");
                if (!string.IsNullOrEmpty(effect.shapeMesh))
                {
                    shape.meshShapeType = (ParticleSystemMeshShapeType)I(data,"placementMode");
                    shape.normalOffset = F(data,"m_MeshNormalOffset");
                    shape.useMeshColors = B(data,"m_UseMeshColors");
                    shape.mesh = MeshAsset(effect.shapeMesh,lease,true);
                }
            }

            data = p["ColorModule"];
            if (Enabled(data))
            {
                var color = ps.colorOverLifetime;
                color.enabled = true;
                color.color = GradientRange(data["gradient"]);
            }
            data = p["SizeModule"];
            if (Enabled(data))
            {
                var size = ps.sizeOverLifetime;
                size.enabled = true;
                size.separateAxes = B(data,"separateAxes");
                if (size.separateAxes)
                {
                    size.x = Curve(data["curve"],1);
                    size.y = Curve(data["y"],1);
                    size.z = Curve(data["z"],1);
                }
                else size.size = Curve(data["curve"],1);
            }
            data = p["RotationModule"];
            if (Enabled(data))
            {
                var rotation = ps.rotationOverLifetime;
                rotation.enabled = true;
                rotation.separateAxes = B(data,"separateAxes");
                if (rotation.separateAxes)
                {
                    rotation.x = Curve(data["x"]);
                    rotation.y = Curve(data["y"]);
                }
                rotation.z = Curve(data["curve"]);
            }

            data = p["UVModule"];
            if (Enabled(data))
            {
                var sheet = ps.textureSheetAnimation;
                sheet.enabled = true;
                sheet.mode = ParticleSystemAnimationMode.Grid;
                sheet.numTilesX = Mathf.Max(1,I(data,"tilesX"));
                sheet.numTilesY = Mathf.Max(1,I(data,"tilesY"));
                sheet.animation = (ParticleSystemAnimationType)I(data,"animationType");
                sheet.rowMode = (ParticleSystemAnimationRowMode)I(data,"rowMode");
                sheet.rowIndex = I(data,"rowIndex");
                sheet.cycleCount = Mathf.Max(1,I(data,"cycles",1));
                sheet.startFrame = Curve(data["startFrame"]);
                sheet.frameOverTime = Curve(data["frameOverTime"]);
                sheet.uvChannelMask = (UVChannelFlags)I(data,"uvChannelMask",1);
            }
            data = p["CustomDataModule"];
            if (Enabled(data))
            {
                var custom = ps.customData;
                custom.enabled = true;
                for (int i=0; i<2; i++)
                {
                    var stream = (ParticleSystemCustomData)i;
                    var mode = (ParticleSystemCustomDataMode)I(data,"mode"+i);
                    custom.SetMode(stream,mode);
                    if (mode == ParticleSystemCustomDataMode.Vector)
                    {
                        int count = Mathf.Clamp(I(data,"vectorComponentCount"+i,4),1,4);
                        custom.SetVectorComponentCount(stream,count);
                        for (int j=0; j<count; j++) custom.SetVector(stream,j,Curve(data["vector"+i+"_"+j]));
                    }
                    else if (mode == ParticleSystemCustomDataMode.Color)
                        custom.SetColor(stream,GradientRange(data["color"+i]));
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
                var v = ps.velocityOverLifetime;
                v.enabled = true;
                v.space = Space(data);
                v.x = Curve(data["x"]); v.y = Curve(data["y"]); v.z = Curve(data["z"]);
                v.orbitalX = Curve(data["orbitalX"]); v.orbitalY = Curve(data["orbitalY"]); v.orbitalZ = Curve(data["orbitalZ"]);
                v.orbitalOffsetX = Curve(data["orbitalOffsetX"]);
                v.orbitalOffsetY = Curve(data["orbitalOffsetY"]);
                v.orbitalOffsetZ = Curve(data["orbitalOffsetZ"]);
                v.radial = Curve(data["radial"]);
                v.speedModifier = Curve(data["speedModifier"],1);
            }
            data = p["ClampVelocityModule"];
            if (Enabled(data))
            {
                var limiter = ps.limitVelocityOverLifetime;
                limiter.enabled = true;
                limiter.space = Space(data);
                limiter.separateAxes = B(data,"separateAxis");
                if (limiter.separateAxes)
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
                var noise = ps.noise;
                noise.enabled = true;
                noise.separateAxes = B(data,"separateAxes");
                if (noise.separateAxes)
                {
                    noise.strengthX = Curve(data["strength"]);
                    noise.strengthY = Curve(data["strengthY"]);
                    noise.strengthZ = Curve(data["strengthZ"]);
                }
                else noise.strength = Curve(data["strength"]);
                noise.frequency = F(data,"frequency",.5f);
                noise.damping = B(data,"damping");
                noise.octaveCount = Mathf.Clamp(I(data,"octaves",1),1,4);
                noise.octaveMultiplier = F(data,"octaveMultiplier",.5f);
                noise.octaveScale = F(data,"octaveScale",2);
                noise.quality = (ParticleSystemNoiseQuality)I(data,"quality");
                noise.scrollSpeed = Curve(data["scrollSpeed"]);
                noise.remapEnabled = B(data,"remapEnabled");
                if (noise.remapEnabled) noise.remap = Curve(data["remap"]);
                noise.positionAmount = Curve(data["positionAmount"],1);
                noise.rotationAmount = Curve(data["rotationAmount"]);
                noise.sizeAmount = Curve(data["sizeAmount"]);
            }
            data = p["TrailModule"];
            if (Enabled(data))
            {
                var trails = ps.trails;
                trails.enabled = true;
                trails.mode = (ParticleSystemTrailMode)I(data,"mode");
                trails.ratio = Mathf.Clamp01(F(data,"ratio",1));
                trails.lifetime = Curve(data["lifetime"],1);
                trails.minVertexDistance = F(data,"minVertexDistance",.1f);
                trails.textureMode = (ParticleSystemTrailTextureMode)I(data,"textureMode");
                trails.ribbonCount = Mathf.Max(1,I(data,"ribbonCount",1));
                trails.shadowBias = F(data,"shadowBias",.5f);
                trails.worldSpace = B(data,"worldSpace");
                trails.dieWithParticles = B(data,"dieWithParticles");
                trails.sizeAffectsWidth = B(data,"sizeAffectsWidth");
                trails.sizeAffectsLifetime = B(data,"sizeAffectsLifetime");
                trails.inheritParticleColor = B(data,"inheritParticleColor");
                trails.generateLightingData = B(data,"generateLightingData");
                trails.splitSubEmitterRibbons = B(data,"splitSubEmitterRibbons");
                trails.attachRibbonsToTransform = B(data,"attachRibbonsToTransform");
                trails.colorOverLifetime = GradientRange(data["colorOverLifetime"]);
                trails.colorOverTrail = GradientRange(data["colorOverTrail"]);
                trails.widthOverTrail = Curve(data["widthOverTrail"],1);
            }
            data = p["ForceModule"];
            if (Enabled(data))
            {
                var forces = ps.forceOverLifetime;
                forces.enabled = true;
                forces.space = Space(data);
                forces.x = Curve(data["x"]); forces.y = Curve(data["y"]); forces.z = Curve(data["z"]);
                forces.randomized = B(data,"randomizePerFrame");
            }
        }
    }
}
