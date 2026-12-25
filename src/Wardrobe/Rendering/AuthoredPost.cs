using System;

namespace Gfl2.Destroyer.Rendering;

[Serializable]
internal sealed class AuthoredPost
{
	public string name;

	public string lookup;

	public int tone;

	public int bloomType;

	public int aoScale;

	public int taaQuality;

	public float[] film;

	public float[] filter;

	public float[] vignette;

	public float[] vignetteColor;

	public float[] bloomTints;

	public float[] fogColor;

	public float[] fogScatter;

	public float[] shaftTint;

	public float shaftIntensity;

	public float shaftThreshold;

	public float shaftDepth;

	public float shaftMax;

	public float shaftBase;

	public float shaftDistance;

	public int shaftSamples;

	public int shaftScale;

	public float contrast;

	public float saturation;

	public float hue;

	public float exposure;

	public float lookupStrength;

	public float bloom;

	public float threshold;

	public float bloomClamping;

	public float bloomExposure;

	public float bloomContrast;

	public float bloomSourceMix;

	public float bloomMix;

	public float ao;

	public float aoRadius;

	public float aoPower;

	public float aoFalloff;

	public float taaSharp;

	public float fogNear;

	public float fogFar;

	public float fogDensity;

	public float fogHeight;

	public float fogFalloff;

	public float fogSecondDensity;

	public float fogSecondFalloff;

	public float fogHeightOffset;

	public float fogMax;

	public float fogStart;

	public float fogCutoff;

	public bool rounded;

	public bool whiteCapable;

	public bool taa;

	public bool taaAlpha;

	public bool bloomHigh;

	public bool toon;

	public bool fogLinear;

	public bool fogHeightEnabled;

	public string[] active;
}
