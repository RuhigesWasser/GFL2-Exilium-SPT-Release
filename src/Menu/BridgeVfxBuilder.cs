using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;

namespace Gfl2.MainMenu;

internal static class BridgeVfxBuilder
{
	private static readonly int BaseMapId = Shader.PropertyToID("_BaseMap");

	private static readonly int BumpMapId = Shader.PropertyToID("_BumpMap");

	private static readonly int RmoTexId = Shader.PropertyToID("_RMOTex");

	private static readonly int DissolveTexId = Shader.PropertyToID("_DissolveTex");

	private static readonly int BaseMapStId = Shader.PropertyToID("_BaseMap_ST");

	private static readonly int BumpMapStId = Shader.PropertyToID("_BumpMap_ST");

	private static readonly int RmoTexStId = Shader.PropertyToID("_RMOTex_ST");

	private static readonly int DissolveTexStId = Shader.PropertyToID("_DissolveTex_ST");

	private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

	private static readonly int FinalTintId = Shader.PropertyToID("_FinalTint");

	private static readonly int AoeSelectColorId = Shader.PropertyToID("_AoeSelectColor");

	private static readonly int EmissiveIntensityId = Shader.PropertyToID("_EmissiveIntensity");

	private static readonly int DissolveIntensityId = Shader.PropertyToID("_DissolveIntensity");

	private static readonly int EnableHoloScanId = Shader.PropertyToID("_EnableHolographicScanline");

	private static readonly int HoloIntensityId = Shader.PropertyToID("_HolographicIntensity");

	private static readonly int HoloColorId = Shader.PropertyToID("_HolographicColor");

	private static readonly int HoloWidthId = Shader.PropertyToID("_HolographicWidth");

	private static readonly int UseRampMapId = Shader.PropertyToID("_UseRampMap");

	private static readonly int TutorialColorId = Shader.PropertyToID("_TutorialColor");

	private static Mesh GetOrCreateLocalCardQuad(ref Mesh cardQuad)
	{
		if (cardQuad != null)
		{
			return cardQuad;
		}
		Mesh mesh = new Mesh();
		try
		{
			mesh.name = "ElmoBridgeVfx_LocalCardQuad";
			mesh.vertices = new Vector3[4]
			{
				new Vector3(-0.5f, -0.5f, 0f),
				new Vector3(0.5f, -0.5f, 0f),
				new Vector3(-0.5f, 0.5f, 0f),
				new Vector3(0.5f, 0.5f, 0f)
			};
			mesh.normals = new Vector3[4]
			{
				Vector3.back,
				Vector3.back,
				Vector3.back,
				Vector3.back
			};
			mesh.tangents = new Vector4[4]
			{
				new Vector4(1f, 0f, 0f, -1f),
				new Vector4(1f, 0f, 0f, -1f),
				new Vector4(1f, 0f, 0f, -1f),
				new Vector4(1f, 0f, 0f, -1f)
			};
			mesh.colors = new Color[4]
			{
				Color.white,
				Color.white,
				Color.white,
				Color.white
			};
			mesh.uv = new Vector2[4]
			{
				new Vector2(0f, 0f),
				new Vector2(1f, 0f),
				new Vector2(0f, 1f),
				new Vector2(1f, 1f)
			};
			mesh.triangles = new int[12]
			{
				0, 3, 1, 3, 0, 2, 0, 1, 3, 3,
				2, 0
			};
			mesh.RecalculateBounds();
		}
		catch
		{
			UnityEngine.Object.Destroy(mesh);
			throw;
		}
		cardQuad = mesh;
		return mesh;
	}

	public static List<BridgeVfxSpec> ReadVfxSpecs(BinaryReader br, uint vfxCount, bool isV5, bool isV6, bool isV7, bool isV8 = false)
	{
		List<BridgeVfxSpec> list = new List<BridgeVfxSpec>((int)vfxCount);
		for (uint num = 0u; num < vfxCount; num++)
		{
			BridgeVfxSpec bridgeVfxSpec = new BridgeVfxSpec
			{
				Name = ReadStr(br),
				TexName = ReadStr(br),
				Pos = ReadVec3(br),
				Rot = new Quaternion(br.ReadSingle(), br.ReadSingle(), br.ReadSingle(), br.ReadSingle()),
				Scale = ReadVec3(br),
				Looping = (br.ReadByte() != 0),
				SimSpace = br.ReadByte(),
				RenderMode = br.ReadByte(),
				Additive = (br.ReadByte() != 0),
				Duration = br.ReadSingle(),
				StartDelay = br.ReadSingle(),
				LifeMin = br.ReadSingle(),
				LifeMax = br.ReadSingle(),
				SpeedMin = br.ReadSingle(),
				SpeedMax = br.ReadSingle(),
				SizeMin = br.ReadSingle(),
				SizeMax = br.ReadSingle(),
				Gravity = br.ReadSingle(),
				Rate = br.ReadSingle(),
				Burst = br.ReadSingle(),
				MaxParticles = (int)br.ReadUInt32(),
				StartColor = new Color(br.ReadSingle(), br.ReadSingle(), br.ReadSingle(), br.ReadSingle()),
				EndColor = new Color(br.ReadSingle(), br.ReadSingle(), br.ReadSingle(), br.ReadSingle()),
				SizeEnd = br.ReadSingle(),
				RotSpeed = br.ReadSingle(),
				ShapeType = br.ReadByte(),
				ShapeRadius = br.ReadSingle(),
				ShapeAngle = br.ReadSingle(),
				ShapeScale = ReadVec3(br),
				VelLinear = ReadVec3(br),
				TilesX = br.ReadUInt16(),
				TilesY = br.ReadUInt16(),
				MeshIdx = br.ReadInt32(),
				UvScrollU = br.ReadSingle(),
				UvScrollV = br.ReadSingle(),
				EmBoost = br.ReadSingle()
			};
			if (isV5)
			{
				bridgeVfxSpec.MaskTex = ReadStr(br);
				bridgeVfxSpec.Mask2Tex = ReadStr(br);
				bridgeVfxSpec.TurbTex = ReadStr(br);
				bridgeVfxSpec.MainSt = ReadVec4(br);
				bridgeVfxSpec.MaskSt = ReadVec4(br);
				bridgeVfxSpec.Mask2St = ReadVec4(br);
				bridgeVfxSpec.TurbSt = ReadVec4(br);
				bridgeVfxSpec.PanMainMask1 = ReadVec4(br);
				bridgeVfxSpec.PanMask2Turb = ReadVec4(br);
				bridgeVfxSpec.MatHdrColor = ReadVec4(br);
				bridgeVfxSpec.TurbPower = br.ReadSingle();
				bridgeVfxSpec.VfxFlags = br.ReadSingle();
				bridgeVfxSpec.FresnelPower = br.ReadSingle();
				bridgeVfxSpec.MaskPower = br.ReadSingle();
				bridgeVfxSpec.AlphaMode = br.ReadSingle();
				bridgeVfxSpec.UseSize3D = br.ReadByte() != 0;
				bridgeVfxSpec.Size3D = ReadVec3(br);
				bridgeVfxSpec.UseRot3D = br.ReadByte() != 0;
				bridgeVfxSpec.Rot3D = ReadVec3(br);
				if (isV6)
				{
					bridgeVfxSpec.IsV6 = true;
					bridgeVfxSpec.LengthScale = br.ReadSingle();
					bridgeVfxSpec.VelocityScale = br.ReadSingle();
					if (isV7)
					{
						bridgeVfxSpec.IsV7 = true;
						bridgeVfxSpec.MaxParticleSize = br.ReadSingle();
						bridgeVfxSpec.ShapeRadiusThickness = br.ReadSingle();
						if (isV8)
						{
							bridgeVfxSpec.IsV8 = true;
							ReadStr(br);
							ReadVec4(br);
							ReadVec4(br);
							ReadVec4(br);
							ReadVec4(br);
							bridgeVfxSpec.Pivot = ReadVec3(br);
							br.ReadByte();
							ReadVec4(br);
							br.ReadByte();
							byte b = br.ReadByte();
							byte b2 = br.ReadByte();
							for (int i = 0; i < b; i++)
							{
								ReadVec4(br);
							}
							for (int j = 0; j < b2; j++)
							{
								br.ReadSingle();
								br.ReadSingle();
							}
							switch (br.ReadByte())
							{
							case 1:
							{
								byte b4 = br.ReadByte();
								for (int m = 0; m < b4; m++)
								{
									br.ReadSingle();
									br.ReadSingle();
								}
								break;
							}
							case 2:
							{
								for (int k = 0; k < 3; k++)
								{
									byte b3 = br.ReadByte();
									for (int l = 0; l < b3; l++)
									{
										br.ReadSingle();
										br.ReadSingle();
									}
								}
								break;
							}
							}
							byte num2 = br.ReadByte();
							if ((num2 & 1) != 0)
							{
								ReadVec3(br);
							}
							if ((num2 & 2) != 0)
							{
								ReadVec3(br);
								ReadVec3(br);
							}
							if ((num2 & 4) != 0)
							{
								br.ReadSingle();
								br.ReadSingle();
							}
							if ((num2 & 8) != 0)
							{
								br.ReadSingle();
								br.ReadSingle();
							}
							if (br.ReadByte() != 0)
							{
								br.ReadByte();
								ReadVec3(br);
								ReadVec3(br);
							}
							if (br.ReadByte() != 0)
							{
								bridgeVfxSpec.NoiseEnabled = true;
								bridgeVfxSpec.NoiseParams = ReadVec4(br);
								bridgeVfxSpec.NoisePosAmt = br.ReadSingle();
							}
							if (br.ReadByte() != 0)
							{
								br.ReadSingle();
								br.ReadSingle();
							}
							if (br.ReadByte() != 0)
							{
								br.ReadByte();
								br.ReadByte();
								for (int n = 0; n < 5; n++)
								{
									br.ReadSingle();
								}
							}
							byte b5 = br.ReadByte();
							for (int num3 = 1; num3 <= 2; num3 <<= 1)
							{
								if ((b5 & num3) != 0)
								{
									for (int num4 = 0; num4 < 4; num4++)
									{
										switch (br.ReadByte())
										{
										case 0:
											br.ReadSingle();
											continue;
										case 2:
											br.ReadSingle();
											br.ReadSingle();
											continue;
										}
										byte b6 = br.ReadByte();
										for (int num5 = 0; num5 < b6; num5++)
										{
											br.ReadSingle();
											br.ReadSingle();
										}
									}
								}
							}
							if (br.ReadByte() != 0)
							{
								br.ReadByte();
								for (int num6 = 0; num6 < 5; num6++)
								{
									br.ReadSingle();
								}
								br.ReadByte();
								ReadStr(br);
								ReadVec4(br);
							}
							bridgeVfxSpec.ShapePos = ReadVec3(br);
							bridgeVfxSpec.ShapeRot = ReadVec3(br);
							bridgeVfxSpec.ShapeRandDir = br.ReadSingle();
							bridgeVfxSpec.ShapeSphDir = br.ReadSingle();
						}
					}
				}
			}
			else
			{
				bridgeVfxSpec.PanMainMask1 = new Vector4(bridgeVfxSpec.UvScrollU, bridgeVfxSpec.UvScrollV, 0f, 0f);
			}
			list.Add(bridgeVfxSpec);
		}
		return list;
	}

	public static ParticleSystem SpawnVfx(Transform parent, BridgeVfxSpec spec, Mesh[] meshes, Func<string, Texture2D> texLoader, Texture2D softDotFallback, Texture2D whiteTex, Texture2D midGreyTex, Shader vfxAddShader, Shader vfxAlphaShader, List<Material> matOwner, Vector3 stageOrigin, ref Mesh cardQuad)
	{
		if (spec == null)
		{
			return null;
		}
		Shader shader = spec.Additive ? vfxAddShader : vfxAlphaShader;
		if (!shader || !shader.isSupported) shader = spec.Additive ? vfxAlphaShader : vfxAddShader;
		if (!shader || !shader.isSupported || matOwner == null) return null;

		var root = new GameObject("VFX_" + (spec.Name ?? "Particle"));
		Material material = null;
		try
		{
			material = new Material(shader);
			material.name = "Gfl2BridgeVfxMat_" + (spec.Name ?? "Part");
			var emitter = BuildVfx(root, material, parent, spec, meshes, texLoader, softDotFallback, whiteTex, midGreyTex, stageOrigin, ref cardQuad);
			// Static cards return no emitter. Their material still belongs to the stage.
			matOwner.Add(material);
			return emitter;
		}
		catch
		{
			root.SetActive(false);
			UnityEngine.Object.Destroy(root);
			if (material) UnityEngine.Object.Destroy(material);
			throw;
		}
	}

	private static ParticleSystem BuildVfx(GameObject gameObject, Material material, Transform parent, BridgeVfxSpec spec, Mesh[] meshes, Func<string, Texture2D> texLoader, Texture2D softDotFallback, Texture2D whiteTex, Texture2D midGreyTex, Vector3 stageOrigin, ref Mesh cardQuad)
	{
		gameObject.layer = 28;
		gameObject.transform.SetParent(parent, worldPositionStays: false);
		gameObject.transform.localPosition = spec.Pos;
		gameObject.transform.localRotation = spec.Rot;
		gameObject.transform.localScale = new Vector3(((spec.Scale.x < 0f) ? (-1f) : 1f) * Mathf.Clamp(Mathf.Abs(spec.Scale.x), 0.005f, 1500f), ((spec.Scale.y < 0f) ? (-1f) : 1f) * Mathf.Clamp(Mathf.Abs(spec.Scale.y), 0.005f, 1500f), ((spec.Scale.z < 0f) ? (-1f) : 1f) * Mathf.Clamp(Mathf.Abs(spec.Scale.z), 0.005f, 1500f));
		int num = Mathf.RoundToInt(spec.VfxFlags);
		int num2 = num & 0x7F;
		bool flag = (num & 0x100) != 0;
		bool flag2 = (num & 0x200) != 0;
		bool flag3 = (num & 0x400) != 0;
		int num3 = (num >> 11) & 7;
		bool flag4 = !spec.IsV6 || (num & 0x4000) != 0;
		bool flag5 = spec.IsV6 && (num & 0x8000) != 0;
		int num4 = (num >> 16) & 0xFF;
		bool flag6 = spec.RenderMode == 0 && num3 == 2;
		bool flag7 = (spec.RenderMode == 4 && spec.Rate <= 0.001f && spec.Burst > 0f) || (spec.RenderMode == 4 && spec.MaxParticles <= 2 && Mathf.Abs(spec.SpeedMin) < 0.001f && Mathf.Abs(spec.SpeedMax) < 0.001f && (spec.Burst > 0f || spec.Rate >= 10f)) || (flag6 && spec.Rate <= 0.001f && spec.Burst > 0f) || (flag6 && spec.MaxParticles <= 2 && Mathf.Abs(spec.SpeedMin) < 0.001f && Mathf.Abs(spec.SpeedMax) < 0.001f && (spec.Burst > 0f || spec.Rate >= 10f)) || (spec.LifeMin >= 30f && spec.Rate <= 0.001f && spec.Burst > 0f);
		bool flag8 = spec.RenderMode == 4 && meshes != null && spec.MeshIdx >= 0 && spec.MeshIdx < meshes.Length && meshes[spec.MeshIdx] != null;
		bool num5 = flag7 && (flag8 || flag6) && Mathf.Abs(spec.SpeedMin) < 0.001f && Mathf.Abs(spec.SpeedMax) < 0.001f && spec.VelLinear.sqrMagnitude < 0.0001f && Mathf.Abs(spec.Gravity) < 0.001f && Mathf.Abs(spec.RotSpeed) < 0.1f;
		Color startColor = spec.StartColor;
		startColor.r = Mathf.Clamp01(startColor.r);
		startColor.g = Mathf.Clamp01(startColor.g);
		startColor.b = Mathf.Clamp01(startColor.b);
		startColor.a = Mathf.Clamp(startColor.a, 0.005f, 1f);
		Texture2D texture2D = (string.IsNullOrEmpty(spec.TexName) ? null : texLoader?.Invoke(spec.TexName));
		Texture2D texture2D2 = (string.IsNullOrEmpty(spec.MaskTex) ? null : texLoader?.Invoke(spec.MaskTex));
		Texture2D texture2D3 = (string.IsNullOrEmpty(spec.Mask2Tex) ? null : texLoader?.Invoke(spec.Mask2Tex));
		Texture2D texture2D4 = (string.IsNullOrEmpty(spec.TurbTex) ? null : texLoader?.Invoke(spec.TurbTex));
		Texture2D texture2D5 = ((texture2D2 != null || texture2D3 != null) ? whiteTex : softDotFallback);
		if ((spec.Name ?? "").StartsWith("light_CM", StringComparison.OrdinalIgnoreCase))
		{
			material.renderQueue = 3025;
		}
		material.SetTexture(BaseMapId, (texture2D != null) ? texture2D : texture2D5);
		material.SetTexture(BumpMapId, (texture2D2 != null) ? texture2D2 : whiteTex);
		material.SetTexture(RmoTexId, (texture2D3 != null) ? texture2D3 : whiteTex);
		material.SetTexture(DissolveTexId, (texture2D4 != null) ? texture2D4 : midGreyTex);
		material.SetVector(BaseMapStId, spec.MainSt);
		material.SetVector(BumpMapStId, spec.MaskSt);
		material.SetVector(RmoTexStId, spec.Mask2St);
		material.SetVector(DissolveTexStId, spec.TurbSt);
		material.SetVector(FinalTintId, spec.PanMainMask1);
		material.SetVector(AoeSelectColorId, spec.PanMask2Turb);
		material.SetFloat(EmissiveIntensityId, Mathf.Clamp(spec.EmBoost, 0.1f, 3f));
		material.SetFloat(DissolveIntensityId, spec.TurbPower);
		material.SetFloat(EnableHoloScanId, num2);
		material.SetFloat(HoloIntensityId, spec.FresnelPower);
		material.SetFloat(HoloWidthId, (spec.MaskPower > 0.05f) ? spec.MaskPower : 1f);
		material.SetFloat(UseRampMapId, spec.AlphaMode);
		material.SetVector(TutorialColorId, new Vector4(stageOrigin.x, stageOrigin.y, stageOrigin.z, 0f));
		if (num5)
		{
			Vector4 matHdrColor = spec.MatHdrColor;
			matHdrColor.w = Mathf.Clamp01(matHdrColor.w * startColor.a);
			material.SetVector(BaseColorId, matHdrColor);
			material.SetVector(HoloColorId, new Vector4(startColor.r, startColor.g, startColor.b, 1f));
			GameObject gameObject2 = new GameObject("VFXMesh_" + (spec.Name ?? "Static"));
			gameObject2.layer = 28;
			gameObject2.transform.SetParent(gameObject.transform, worldPositionStays: false);
			gameObject2.transform.localPosition = Vector3.zero;
			if (spec.UseRot3D)
			{
				gameObject2.transform.localRotation = Quaternion.Euler(spec.Rot3D);
			}
			else if (Mathf.Abs(spec.Rot3D.z) > 0.1f)
			{
				gameObject2.transform.localRotation = Quaternion.Euler(0f, 0f, spec.Rot3D.z);
			}
			else
			{
				gameObject2.transform.localRotation = Quaternion.identity;
			}
			float num6 = (flag ? (-1f) : 1f);
			float num7 = (flag2 ? (-1f) : 1f);
			float num8 = (flag3 ? (-1f) : 1f);
			if (spec.UseSize3D)
			{
				gameObject2.transform.localScale = new Vector3(num6 * Mathf.Clamp(Mathf.Abs(spec.Size3D.x), 0.005f, 250f), num7 * Mathf.Clamp(Mathf.Abs(spec.Size3D.y), 0.005f, 250f), num8 * Mathf.Clamp(Mathf.Abs(spec.Size3D.z), 0.005f, 250f));
			}
			else
			{
				float num9 = Mathf.Clamp(spec.SizeMin, 0.005f, 250f);
				gameObject2.transform.localScale = new Vector3(num6 * num9, num7 * num9, num8 * num9);
			}
			gameObject2.AddComponent<MeshFilter>().sharedMesh = (flag8 ? meshes[spec.MeshIdx] : GetOrCreateLocalCardQuad(ref cardQuad));
			MeshRenderer meshRenderer = gameObject2.AddComponent<MeshRenderer>();
			meshRenderer.sharedMaterial = material;
			meshRenderer.shadowCastingMode = ShadowCastingMode.Off;
			meshRenderer.receiveShadows = false;
			meshRenderer.lightProbeUsage = LightProbeUsage.Off;
			meshRenderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
			return null;
		}
		material.SetVector(BaseColorId, spec.MatHdrColor);
		material.SetVector(HoloColorId, Vector4.one);
		ParticleSystem particleSystem = gameObject.AddComponent<ParticleSystem>();
		particleSystem.Stop(withChildren: true, ParticleSystemStopBehavior.StopEmittingAndClear);
		ParticleSystem.MainModule main = particleSystem.main;
		main.playOnAwake = false;
		main.loop = flag7 || spec.Looping;
		main.duration = (flag7 ? 999f : Mathf.Clamp(spec.Duration, 0.25f, 999f));
		main.startDelay = (flag7 ? 0f : Mathf.Clamp(spec.StartDelay, 0f, 3f));
		main.startLifetime = (flag7 ? new ParticleSystem.MinMaxCurve(1000f, 1000f) : new ParticleSystem.MinMaxCurve(Mathf.Clamp(spec.LifeMin, 0.15f, 999f), Mathf.Clamp(Mathf.Max(spec.LifeMin, spec.LifeMax), 0.15f, 999f)));
		main.startSpeed = new ParticleSystem.MinMaxCurve(Mathf.Clamp(spec.SpeedMin, -20f, 20f), Mathf.Clamp(Mathf.Max(spec.SpeedMin, spec.SpeedMax), -20f, 20f));
		if (spec.UseSize3D)
		{
			main.startSize3D = true;
			main.startSizeX = Mathf.Clamp(Mathf.Abs(spec.Size3D.x), 0.005f, 250f);
			main.startSizeY = Mathf.Clamp(Mathf.Abs(spec.Size3D.y), 0.005f, 250f);
			main.startSizeZ = Mathf.Clamp(Mathf.Abs(spec.Size3D.z), 0.005f, 250f);
		}
		else
		{
			main.startSize = new ParticleSystem.MinMaxCurve(Mathf.Clamp(spec.SizeMin, 0.005f, 250f), Mathf.Clamp(Mathf.Max(spec.SizeMin, spec.SizeMax), 0.005f, 250f));
		}
		if (spec.UseRot3D)
		{
			main.startRotation3D = true;
			main.startRotationX = spec.Rot3D.x * (MathF.PI / 180f);
			main.startRotationY = spec.Rot3D.y * (MathF.PI / 180f);
			main.startRotationZ = spec.Rot3D.z * (MathF.PI / 180f);
		}
		else if (Mathf.Abs(spec.Rot3D.z) > 0.1f)
		{
			main.startRotation = spec.Rot3D.z * (MathF.PI / 180f);
		}
		main.gravityModifier = Mathf.Clamp(spec.Gravity, -5f, 5f);
		main.maxParticles = Mathf.Clamp(spec.MaxParticles, 1, 200);
		main.simulationSpace = ((spec.SimSpace == 1 && !flag7) ? ParticleSystemSimulationSpace.World : ParticleSystemSimulationSpace.Local);
		main.scalingMode = ParticleSystemScalingMode.Local;
		main.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;
		main.prewarm = !flag7 && spec.Looping && spec.Duration <= 20f;
		main.startColor = startColor;
		ParticleSystem.EmissionModule emission = particleSystem.emission;
		emission.enabled = true;
		emission.rateOverTime = Mathf.Clamp(spec.Rate, 0f, 220f);
		if (spec.Burst > 0.5f)
		{
			short count = (short)Mathf.Clamp(Mathf.RoundToInt(spec.Burst), 1, 32);
			emission.SetBursts(new ParticleSystem.Burst[1]
			{
				new ParticleSystem.Burst(0f, count)
			});
		}
		ParticleSystem.ShapeModule shape = particleSystem.shape;
		shape.enabled = !flag7 && flag4;
		if (shape.enabled)
		{
			switch (spec.ShapeType)
			{
			case 0:
				shape.shapeType = ParticleSystemShapeType.Sphere;
				break;
			case 2:
				shape.shapeType = ParticleSystemShapeType.Hemisphere;
				break;
			case 5:
				shape.shapeType = ParticleSystemShapeType.Box;
				break;
			case 8:
				shape.shapeType = ParticleSystemShapeType.ConeVolume;
				break;
			case 10:
				shape.shapeType = ParticleSystemShapeType.Circle;
				break;
			case 17:
				shape.shapeType = ParticleSystemShapeType.Donut;
				break;
			default:
				shape.shapeType = ParticleSystemShapeType.Cone;
				break;
			}
			shape.radius = Mathf.Clamp(spec.ShapeRadius, 0.001f, 600f);
			if (spec.IsV7)
			{
				shape.radiusThickness = Mathf.Clamp01(spec.ShapeRadiusThickness);
			}
			shape.angle = Mathf.Clamp(spec.ShapeAngle, 0f, 85f);
			if (num4 > 0 && num4 < 255)
			{
				shape.arc = Mathf.Clamp((float)num4 * 1.4117647f, 1f, 360f);
			}
			shape.scale = new Vector3(Mathf.Clamp(spec.ShapeScale.x, 0.005f, 200f), Mathf.Clamp(spec.ShapeScale.y, 0.005f, 200f), Mathf.Clamp(spec.ShapeScale.z, 0.005f, 200f));
			if (spec.IsV8)
			{
				shape.position = spec.ShapePos;
				shape.rotation = spec.ShapeRot;
				shape.randomDirectionAmount = Mathf.Clamp01(spec.ShapeRandDir);
				shape.sphericalDirectionAmount = Mathf.Clamp01(spec.ShapeSphDir);
			}
		}
		if (spec.IsV8 && spec.NoiseEnabled && !flag7)
		{
			ParticleSystem.NoiseModule noise = particleSystem.noise;
			noise.enabled = true;
			noise.strength = Mathf.Clamp(spec.NoiseParams.x, 0f, 5f);
			noise.frequency = Mathf.Clamp(spec.NoiseParams.y, 0.01f, 20f);
			noise.scrollSpeed = Mathf.Clamp(spec.NoiseParams.z, 0f, 10f);
			noise.positionAmount = Mathf.Clamp(spec.NoisePosAmt, 0f, 3f);
		}
		ParticleSystem.ColorOverLifetimeModule colorOverLifetime = particleSystem.colorOverLifetime;
		if (!flag7 && spec.LifeMin < 30f)
		{
			colorOverLifetime.enabled = true;
			Gradient gradient = new Gradient();
			Color endColor = spec.EndColor;
			endColor.r = Mathf.Clamp01(endColor.r);
			endColor.g = Mathf.Clamp01(endColor.g);
			endColor.b = Mathf.Clamp01(endColor.b);
			gradient.SetKeys(new GradientColorKey[2]
			{
				new GradientColorKey(Color.white, 0f),
				new GradientColorKey(new Color((startColor.r > 0.01f) ? Mathf.Clamp01(endColor.r / startColor.r) : 1f, (startColor.g > 0.01f) ? Mathf.Clamp01(endColor.g / startColor.g) : 1f, (startColor.b > 0.01f) ? Mathf.Clamp01(endColor.b / startColor.b) : 1f), 1f)
			}, new GradientAlphaKey[4]
			{
				new GradientAlphaKey(0f, 0f),
				new GradientAlphaKey(1f, 0.14f),
				new GradientAlphaKey(0.84f, 0.74f),
				new GradientAlphaKey(0f, 1f)
			});
			colorOverLifetime.color = gradient;
		}
		else
		{
			colorOverLifetime.enabled = false;
		}
		if (!flag7 && Mathf.Abs(spec.SizeEnd - 1f) > 0.05f)
		{
			ParticleSystem.SizeOverLifetimeModule sizeOverLifetime = particleSystem.sizeOverLifetime;
			sizeOverLifetime.enabled = true;
			sizeOverLifetime.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, Mathf.Clamp(spec.SizeEnd, 0.05f, 2.5f)));
		}
		if (spec.VelLinear.sqrMagnitude > 0.0001f)
		{
			ParticleSystem.VelocityOverLifetimeModule velocityOverLifetime = particleSystem.velocityOverLifetime;
			velocityOverLifetime.enabled = true;
			velocityOverLifetime.space = (flag5 ? ParticleSystemSimulationSpace.World : ParticleSystemSimulationSpace.Local);
			velocityOverLifetime.x = Mathf.Clamp(spec.VelLinear.x, -120f, 120f);
			velocityOverLifetime.y = Mathf.Clamp(spec.VelLinear.y, -120f, 120f);
			velocityOverLifetime.z = Mathf.Clamp(spec.VelLinear.z, -120f, 120f);
		}
		if (Mathf.Abs(spec.RotSpeed) > 1f)
		{
			ParticleSystem.RotationOverLifetimeModule rotationOverLifetime = particleSystem.rotationOverLifetime;
			rotationOverLifetime.enabled = true;
			rotationOverLifetime.z = MathF.PI / 180f * Mathf.Clamp(spec.RotSpeed, -360f, 360f);
		}
		if (spec.TilesX > 1 || spec.TilesY > 1)
		{
			ParticleSystem.TextureSheetAnimationModule textureSheetAnimation = particleSystem.textureSheetAnimation;
			textureSheetAnimation.enabled = true;
			textureSheetAnimation.numTilesX = Mathf.Clamp(spec.TilesX, 1, 16);
			textureSheetAnimation.numTilesY = Mathf.Clamp(spec.TilesY, 1, 16);
			textureSheetAnimation.cycleCount = 1;
		}
		ParticleSystemRenderer component = gameObject.GetComponent<ParticleSystemRenderer>();
		component.shadowCastingMode = ShadowCastingMode.Off;
		component.receiveShadows = false;
		component.lightProbeUsage = LightProbeUsage.Off;
		component.reflectionProbeUsage = ReflectionProbeUsage.Off;
		switch (spec.RenderMode)
		{
		case 1:
			component.renderMode = ParticleSystemRenderMode.Stretch;
			component.velocityScale = (spec.IsV6 ? Mathf.Clamp(spec.VelocityScale, 0f, 2f) : 0.06f);
			component.lengthScale = (spec.IsV6 ? Mathf.Clamp(spec.LengthScale, -12f, 12f) : 1.6f);
			break;
		case 2:
			component.renderMode = ParticleSystemRenderMode.HorizontalBillboard;
			break;
		case 3:
			component.renderMode = ParticleSystemRenderMode.VerticalBillboard;
			break;
		case 4:
			if (flag8)
			{
				component.renderMode = ParticleSystemRenderMode.Mesh;
				component.mesh = meshes[spec.MeshIdx];
				component.alignment = ParticleSystemRenderSpace.Local;
			}
			else
			{
				component.renderMode = ParticleSystemRenderMode.Billboard;
			}
			break;
		default:
			component.renderMode = ParticleSystemRenderMode.Billboard;
			component.alignment = (ParticleSystemRenderSpace)Mathf.Clamp(num3, 0, 4);
			break;
		}
		if (flag || flag2 || flag3)
		{
			component.flip = new Vector3(flag ? 1f : 0f, flag2 ? 1f : 0f, flag3 ? 1f : 0f);
		}
		component.maxParticleSize = (spec.IsV7 ? Mathf.Clamp(spec.MaxParticleSize, 0.02f, 200f) : 15f);
		component.sharedMaterial = material;
		particleSystem.Play(withChildren: true);
		return particleSystem;
	}

	public static Texture2D BuildSoftParticleDotTexture()
	{
		Texture2D texture2D = new Texture2D(64, 64, TextureFormat.RGBA32, mipChain: false, linear: false)
		{
			name = "ElmoBridge_SoftParticleDot",
			wrapMode = TextureWrapMode.Clamp,
			filterMode = FilterMode.Bilinear
		};
		float num = 31.5f;
		for (int i = 0; i < 64; i++)
		{
			float num2 = ((float)i - num) / num;
			for (int j = 0; j < 64; j++)
			{
				float num3 = ((float)j - num) / num;
				float num4 = Mathf.Sqrt(num3 * num3 + num2 * num2);
				float a = Mathf.Pow(Mathf.Clamp01(1f - num4), 2.1f);
				texture2D.SetPixel(j, i, new Color(1f, 1f, 1f, a));
			}
		}
		texture2D.Apply(updateMipmaps: false, makeNoLongerReadable: true);
		return texture2D;
	}

	private static string ReadStr(BinaryReader br)
	{
		ushort num = br.ReadUInt16();
		if (num != 0)
		{
			return Encoding.UTF8.GetString(br.ReadBytes(num));
		}
		return "";
	}

	private static Vector3 ReadVec3(BinaryReader br)
	{
		return new Vector3(br.ReadSingle(), br.ReadSingle(), br.ReadSingle());
	}

	private static Vector4 ReadVec4(BinaryReader br)
	{
		return new Vector4(br.ReadSingle(), br.ReadSingle(), br.ReadSingle(), br.ReadSingle());
	}
}
