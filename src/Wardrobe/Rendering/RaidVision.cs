using BSG.CameraEffects;
using Comfort.Common;
using EFT.CameraControl;
using UnityEngine;
using UnityEngine.Rendering;

namespace Gfl2.Destroyer.Rendering;

internal readonly struct RaidVision
{
	internal readonly bool Intensified;
    internal readonly bool Thermal;

    private RaidVision(bool thermal)
    {
        Thermal = thermal;
        Intensified = false;
        ambientDelta = default;
    }

	private readonly Color ambientDelta;

	internal bool UseLowLight
	{
		get
		{
			if (BattleLighting.LowLight)
			{
				return !Intensified;
			}
			return false;
		}
	}

	private RaidVision(Color delta)
	{
		Thermal = false;
        Intensified = true;
		ambientDelta = delta;
	}

	internal static RaidVision Read(Camera camera)
	{
		if (!camera || !CameraManager.Exist)
		{
			return default(RaidVision);
		}
		CameraManager instance = CameraManager.Instance;
		OpticCameraManager opticCameraManager = instance.OpticCameraManager;
		bool flag = camera == instance.Camera;
		if (!flag && (opticCameraManager == null || camera != opticCameraManager.Camera))
		{
			return default(RaidVision);
		}
		ThermalVision thermalVision = (flag ? instance.ThermalVision : camera.GetComponent<ThermalVision>());
		if ((bool)thermalVision && thermalVision.isActiveAndEnabled && thermalVision.On)
		{
			return new RaidVision(true);
		}
		NightVision nightVision = instance.NightVision;
		bool flag2 = (bool)nightVision && nightVision.isActiveAndEnabled && nightVision.On;
		if (!flag && !flag2)
		{
			NightVision nightVision2 = opticCameraManager.NightVision;
			flag2 = (bool)nightVision2 && nightVision2.isActiveAndEnabled && nightVision2.On;
		}
		if (!flag2)
		{
			return default(RaidVision);
		}
		LevelSettings levelSettings = (Singleton<LevelSettings>.Instantiated ? Singleton<LevelSettings>.Instance : null);
		if (!levelSettings)
		{
			return new RaidVision(Color.clear);
		}
		Color linear = levelSettings.NightVisionSkyColor.linear;
		Color linear2 = levelSettings.SkyColor.linear;
		return new RaidVision(new Color(Delta(linear.r, linear2.r), Delta(linear.g, linear2.g), Delta(linear.b, linear2.b), 0f));
	}

	private static float Delta(float night, float normal)
	{
		float num = night - normal;
		if (!(num > 0f) || float.IsInfinity(num))
		{
			return 0f;
		}
		return num;
	}

	internal void ApplyToProbe(ref SphericalHarmonicsL2 probe)
	{
		if (Intensified)
		{
			probe[0, 0] += ambientDelta.r;
			probe[1, 0] += ambientDelta.g;
			probe[2, 0] += ambientDelta.b;
		}
	}
}
