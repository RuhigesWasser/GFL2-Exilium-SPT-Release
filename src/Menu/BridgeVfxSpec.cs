using UnityEngine;

namespace Gfl2.MainMenu;

internal sealed class BridgeVfxSpec
{
	public string Name;

	public string TexName;

	public Vector3 Pos;

	public Quaternion Rot;

	public Vector3 Scale;

	public bool Looping;

	public byte SimSpace;

	public byte RenderMode;

	public bool Additive;

	public float Duration;

	public float StartDelay;

	public float LifeMin;

	public float LifeMax;

	public float SpeedMin;

	public float SpeedMax;

	public float SizeMin;

	public float SizeMax;

	public float Gravity;

	public float Rate;

	public float Burst;

	public int MaxParticles;

	public Color StartColor;

	public Color EndColor;

	public float SizeEnd;

	public float RotSpeed;

	public byte ShapeType;

	public float ShapeRadius;

	public float ShapeAngle;

	public Vector3 ShapeScale;

	public Vector3 VelLinear;

	public ushort TilesX;

	public ushort TilesY;

	public int MeshIdx;

	public float UvScrollU;

	public float UvScrollV;

	public float EmBoost;

	public string MaskTex;

	public string Mask2Tex;

	public string TurbTex;

	public Vector4 MainSt = new Vector4(1f, 1f, 0f, 0f);

	public Vector4 MaskSt = new Vector4(1f, 1f, 0f, 0f);

	public Vector4 Mask2St = new Vector4(1f, 1f, 0f, 0f);

	public Vector4 TurbSt = new Vector4(1f, 1f, 0f, 0f);

	public Vector4 PanMainMask1 = Vector4.zero;

	public Vector4 PanMask2Turb = Vector4.zero;

	public Vector4 MatHdrColor = Vector4.one;

	public float TurbPower;

	public float VfxFlags;

	public float FresnelPower;

	public float MaskPower = 1f;

	public float AlphaMode;

	public bool UseSize3D;

	public Vector3 Size3D = Vector3.one;

	public bool UseRot3D;

	public Vector3 Rot3D = Vector3.zero;

	public bool IsV6;

	public bool IsV7;

	public bool IsV8;

	public float LengthScale = 1.6f;

	public float VelocityScale = 0.06f;

	public float MaxParticleSize = 15f;

	public float ShapeRadiusThickness = 1f;

	public Vector3 Pivot = Vector3.zero;

	public Vector3 ShapePos = Vector3.zero;

	public Vector3 ShapeRot = Vector3.zero;

	public float ShapeRandDir;

	public float ShapeSphDir;

	public bool NoiseEnabled;

	public Vector4 NoiseParams = Vector4.zero;

	public float NoisePosAmt = 1f;
}
