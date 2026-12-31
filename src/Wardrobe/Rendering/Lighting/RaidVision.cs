using Comfort.Common;
using EFT.CameraControl;
using UnityEngine;
using UnityEngine.Rendering;

namespace Gfl2.Destroyer.Rendering
{
    // Sample once while the world camera builds its draws. _NightVisionOn is
    // shared by Unity cameras; a nested optic can leave another view's value.
    internal readonly struct RaidVision
    {
        internal readonly bool Intensified;
        private readonly bool thermalView;
        internal bool SensorActive => Intensified || thermalView;
        internal bool BypassRoom => SensorActive || !BattleLighting.LowLight;
        private readonly Color ambientDelta;
        internal bool UseLowLight => BattleLighting.LowLight && !Intensified;

        private RaidVision(Color delta,bool thermal=false)
        {
            thermalView = thermal;
            Intensified = !thermal;
            ambientDelta = delta;
        }

        internal static RaidVision Read(Camera camera)
        {
            if (!camera || !CameraManager.Exist) return default;
            var manager = CameraManager.Instance;
            var optic = manager.OpticCameraManager;
            bool main = camera == manager.Camera;
            if (!main && (optic == null || camera != optic.Camera)) return default;

            // A passive lens is still viewed through the headset. An active
            // thermal image, including a thermal scope, has its own response.
            var thermal = main ? manager.Camera?.GetComponent<ThermalVision>() : camera.GetComponent<ThermalVision>();
            if (thermal && thermal.isActiveAndEnabled && thermal.On) return new RaidVision(default,true);
            bool rsThermal = false, rsNight = false;
            if (EftRenderStackBridge.TryGetVisionState(camera, out rsThermal, out rsNight))
            {
                if (rsThermal) return new RaidVision(default,true);
            }
            var headset = manager.Camera?.GetComponent<BSG.CameraEffects.NightVision>();
            bool night = (headset && headset.isActiveAndEnabled && headset.On) || rsNight;
            if (!main && !night)
            {
                if (EftRenderStackBridge.TryGetVisionState(manager.Camera, out bool mainRsThermal, out bool mainRsNight))
                {
                    if (mainRsThermal) return new RaidVision(default,true);
                    night |= mainRsNight;
                }
                var sensor = optic.NightVision;
                night |= sensor != null && sensor.Enabled && sensor.On;
            }
            if (!night) return default;

            // Screen receivers measure this light directly. Only the cheaper
            // probe path needs the difference between the two EFT sky inputs.
            var level = Singleton<LevelSettings>.Instantiated ? Singleton<LevelSettings>.Instance : null;
            if (!level) return new RaidVision(Color.clear);
            Color sky = level.NightVisionSkyColor.linear;
            Color normal = level.SkyColor.linear;
            return new RaidVision(new Color(Delta(sky.r, normal.r), Delta(sky.g, normal.g), Delta(sky.b, normal.b), 0f));
        }

        private static float Delta(float night, float normal)
        {
            float value = night - normal;
            return value > 0f && !float.IsInfinity(value) ? value : 0f;
        }

        internal void ApplyToProbe(ref SphericalHarmonicsL2 probe)
        {
            if (!Intensified) return;
            if (BattleLighting.UseSourceLighting)
            {
                // Preserve the night-vision lift without injecting the host sky tint.
                float lift = ambientDelta.r*.2126f + ambientDelta.g*.7152f + ambientDelta.b*.0722f;
                float y = Gfl2Ambient.Luminance(probe);
                for (int c = 0; c < 3; c++)
                    probe[c,0] += y > .00001f ? lift * probe[c,0] / y : lift;
                return;
            }
            // DC only. Preserve the actual directional lobes, material response,
            // local lights and the light/shadow boundaries of the original draw.
            probe[0,0] += ambientDelta.r;
            probe[1,0] += ambientDelta.g;
            probe[2,0] += ambientDelta.b;
        }
    }
}
