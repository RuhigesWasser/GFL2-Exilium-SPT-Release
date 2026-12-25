using System;
using System.Collections.Generic;
using Tarkov.CharacterRendering;
using UnityEngine;
using UnityEngine.Rendering;

namespace Gfl2.Destroyer.Rendering;

internal sealed class CameraIllumination : IDisposable
{
	private readonly Camera camera;

	private readonly Material stableSolar;

	private readonly Material incident;

	private readonly Material layeredL1;

	private bool layeredRequired;

	private int layeredIdle;

	private readonly ReceiverFrame receiverFrame;

	private bool lastHands;
    private bool lastWasHead;

    internal void ReserveReceiver(SubjectEnvironment state) => receiverFrame.Register(state);
    internal bool HeadBounced { get; private set; }

	private RenderTexture neutralScratch;

	private readonly RenderTargetIdentifier[] incidentTargets = new RenderTargetIdentifier[2];

	private int lastRow;

	private readonly Material resolve;

	private readonly Material scopedResolve;

	private readonly Material mark;

	private readonly Material restore;

	private readonly Material solarPass;

	private readonly Material layeredPass;

	private readonly Material resetStencil;

	private readonly MaterialPropertyBlock solarInputs = new MaterialPropertyBlock();

	private readonly RenderTexture[] sunFrames = new RenderTexture[3];

	private int sunFrame = -1;

	private int sunIndex;

	private Vector2 lastHead;

	private Vector2 lastBody;

	private Vector3 lastPosition;

	private Vector3 lastDir;

	private Vector3 lastAnchor;

	private Quaternion lastRotation;

	private double lastTime;

	private double olderTime;

	private float lastFov;

	private RenderTexture layeredSun;

	private readonly MaterialPropertyBlock layeredInputs = new MaterialPropertyBlock();

	private Material ambientMaterial;

	private readonly Texture2D clearSpec;

	private readonly MaterialPropertyBlock inputs = new MaterialPropertyBlock();

	private readonly MaterialPropertyBlock geometry = new MaterialPropertyBlock();

	private readonly MaterialPropertyBlock stencilProps = new MaterialPropertyBlock();

	private readonly CommandBuffer start = new CommandBuffer
	{
		name = "Character native diffuse receiver"
	};

	private readonly CommandBuffer finish = new CommandBuffer
	{
		name = "Character native irradiance"
	};

	private readonly CommandBuffer late = new CommandBuffer
	{
		name = "Character albedo for native area lights"
	};

	private RenderTexture initial;

	private RenderTexture complete;

	private RenderTexture ambient;

	private RenderTexture result;

	private RenderTexture flatResult;

	private RenderTexture actorSurface;

	private RenderTexture surfaceNormals;

	private readonly RenderTargetIdentifier[] receiverTargets = new RenderTargetIdentifier[3];

	private readonly RenderTargetIdentifier[] markedTargets = new RenderTargetIdentifier[2]
	{
		BuiltinRenderTextureType.GBuffer0,
		BuiltinRenderTextureType.GBuffer2
	};

	private static readonly int Albedo = Shader.PropertyToID("_DstSceneAlbedo");

	internal static readonly int HeadSphereGlobalId = Shader.PropertyToID("_DstHeadSphereVec0");

	internal static readonly int HeadForwardLdrGlobalId = Shader.PropertyToID("_DstHeadFwdLdr0");

	private ICharacterRenderAnchor lastStartAnchor;

	private bool hasStartAnchor;

	private SubjectEnvironment recordState;

	private RenderTexture recordSun;

	private int recordWidth;

	private int recordHeight;

	private bool recordFlattenFace = true;

	private int flatResultIdleFrames;

	private readonly List<Rect> scissorRects = new List<Rect>(8);

	private static readonly Color InvalidSunSentinel = new Color(1f, -1f, 0f, 0f);

	private static readonly Color InvalidDiffuseSentinel = new Color(0f, 0f, 0f, -1f);

	private bool hasNeutral;

	internal bool Enhanced { get; private set; }
	internal bool ScreenAmbientRecorded { get; private set; }
	internal bool FaceAmbientRecorded => Enhanced && hasNeutral;

	internal bool HasIncident { get; private set; }

	internal RenderTexture ResolvedSun { get; private set; }

	internal RenderTexture LayeredSun => layeredSun;

	internal RenderTexture Result => result;

	internal RenderTexture TaggedSurface
	{
		get
		{
			if (!Enhanced)
			{
				return null;
			}
			return actorSurface;
		}
	}

	internal RenderTexture FlattenedResult
	{
		get
		{
			if (!recordFlattenFace || !(flatResult != null))
			{
				return result;
			}
			return flatResult;
		}
	}

	internal int DrawCount { get; private set; }

	private bool HasScissor => scissorRects.Count > 0;

	private void SetScissorRects(IReadOnlyList<Rect> rects)
	{
		scissorRects.Clear();
		if (rects != null)
		{
			for (int i = 0; i < rects.Count; i++)
			{
				scissorRects.Add(rects[i]);
			}
		}
	}

	private void DrawProceduralScissored(CommandBuffer cb, Material mat, MaterialPropertyBlock props)
	{
		if (scissorRects.Count > 0)
		{
			for (int i = 0; i < scissorRects.Count; i++)
			{
				cb.EnableScissorRect(scissorRects[i]);
				cb.DrawProcedural(Matrix4x4.identity, mat, 0, MeshTopology.Triangles, 3, 1, props);
				cb.DisableScissorRect();
			}
		}
		else
		{
			cb.DrawProcedural(Matrix4x4.identity, mat, 0, MeshTopology.Triangles, 3, 1, props);
		}
	}

	internal static void WriteActorGlobals(CommandBuffer cb, ICharacterRenderAnchor rig, float ldrFill)
	{
		Transform transform = rig?.LightHead;
		if (transform != null)
		{
			Vector3 vector = rig.Direction(Vector3.up);
			Vector3 vector2 = rig.Direction(Vector3.forward);
			Vector3 vector3 = transform.position + vector * 0.045f;
			cb.SetGlobalVector(HeadSphereGlobalId, new Vector4(vector3.x, vector3.y, vector3.z, 1f));
			cb.SetGlobalVector(HeadForwardLdrGlobalId, new Vector4(vector2.x * 0.24f, vector2.y * 0.24f, vector2.z * 0.24f, ldrFill));
		}
		else
		{
			cb.SetGlobalVector(HeadSphereGlobalId, Vector4.zero);
			cb.SetGlobalVector(HeadForwardLdrGlobalId, new Vector4(0f, 0f, 0f, ldrFill));
		}
	}

	internal CameraIllumination(Camera cam, SharedRenderShaders shaders, BattleLighting lighting)
	{
		if (lighting != null)
		{
			try
			{
				receiverFrame = new ReceiverFrame();
				stableSolar = new Material(lighting.Sun);
				incident = new Material(lighting.Diffuse);
				layeredL1 = new Material(lighting.Layered);
			}
			catch (Exception ex)
			{
				receiverFrame?.Dispose();
				receiverFrame = null;
				if (stableSolar != null)
				{
					UnityEngine.Object.Destroy(stableSolar);
				}
				if (incident != null)
				{
					UnityEngine.Object.Destroy(incident);
				}
				if (layeredL1 != null)
				{
					UnityEngine.Object.Destroy(layeredL1);
				}
				Plugin.Log.LogWarning("L1 pass unavailable; using compatibility path: " + ex.Message);
			}
		}
		camera = cam;
		scopedResolve = new Material(shaders.ScopedSceneIrradiance);
		resetStencil = new Material(shaders.ResetCharacterStencil);
		layeredPass = new Material(shaders.LayeredSolar);
		resolve = new Material(shaders.SceneIrradiance);
		solarPass = new Material(shaders.SolarConfidence);
		mark = new Material(shaders.MarkReceiver);
		restore = new Material(shaders.RestoreReceiver);
		clearSpec = new Texture2D(1, 1, TextureFormat.RGBA32, mipChain: false, linear: true);
		clearSpec.SetPixel(0, 0, Color.clear);
		clearSpec.Apply(updateMipmaps: false, makeNoLongerReadable: true);
		cam.AddCommandBuffer(CameraEvent.BeforeLighting, start);
		cam.AddCommandBuffer(CameraEvent.BeforeForwardOpaque, finish);
		cam.AddCommandBuffer(CameraEvent.BeforeImageEffectsOpaque, late);
	}

	private static void Target(ref RenderTexture v, int w, int h, string name, int depth = 0, RenderTextureFormat format = RenderTextureFormat.ARGBHalf)
	{
		if (!(v != null) || v.width != w || v.height != h || !v.IsCreated())
		{
			Release(ref v);
			v = new RenderTexture(w, h, depth, format, RenderTextureReadWrite.Linear)
			{
				name = name,
				filterMode = FilterMode.Point,
				wrapMode = TextureWrapMode.Clamp
			};
			if (!v.Create())
			{
				throw new InvalidOperationException("Could not allocate " + name);
			}
		}
	}

	internal void Clear()
	{
		start.Clear();
		finish.Clear();
		late.Clear();
		lastStartAnchor = null;
		hasStartAnchor = false;
		HasIncident = false;
	}

	internal void DrawReceiver(SkinnedMeshRenderer renderer, int sub, Material pass, SubjectEnvironment state, int slot, Color headBounce)
	{
		if (pass == null)
		{
			return;
		}
		float num = ((camera != null && !camera.allowHDR) ? 1f : 0f);
		ICharacterRenderAnchor characterRenderAnchor = state?.Anchor;
		bool flag = slot == 3;
		bool flag2 = !hasStartAnchor || lastStartAnchor != characterRenderAnchor;
		bool head = headBounce.g > 0f;
        if (flag2 || (Enhanced && (flag != lastHands || head != lastWasHead)))
		{
			if (Enhanced)
            {
                int actor = receiverFrame.Register(state);
                lastRow = head ? receiverFrame.HeadRow(actor, headBounce) : actor;
                HeadBounced = lastRow != actor;
            }
            lastWasHead = head;
			WriteActorGlobals(start, characterRenderAnchor, Enhanced ? ((float)lastRow * 16f + (flag ? 8f : 0f)) : num);
			lastHands = flag;
			lastStartAnchor = characterRenderAnchor;
			hasStartAnchor = true;
		}
		start.DrawRenderer(renderer, pass, sub, 0);
		DrawCount++;
	}

	private void Mark(CommandBuffer cb, Material shader)
	{
		float num = Mathf.Max(0.0001f, camera.nearClipPlane);
		float num2 = Mathf.Max(num + 1f, camera.farClipPlane);
		Vector4 value = (SystemInfo.usesReversedZBuffer ? new Vector4(0f, 0f, 1f / num2, 1f / num - 1f / num2) : new Vector4(0f, 0f, 1f / num, 1f / num2 - 1f / num));
		geometry.SetVector("_FinalTint", value);
		if (shader == mark)
		{
			cb.SetRenderTarget(markedTargets, BuiltinRenderTextureType.CameraTarget);
		}
		else
		{
			cb.SetRenderTarget(BuiltinRenderTextureType.GBuffer0);
		}
		cb.SetViewport(camera.pixelRect);
		DrawProceduralScissored(cb, shader, geometry);
		cb.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);
		cb.SetViewport(camera.pixelRect);
	}

	internal void ResetStencil(CommandBuffer commands)
	{
		stencilProps.SetVector("_FinalTint", new Vector4(0f, 0f, 0f, SystemInfo.usesReversedZBuffer ? 1 : (-1)));
		DrawProceduralScissored(commands, resetStencil, stencilProps);
	}

	internal void EndReceiver(bool needLayeredSun)
	{
		layeredRequired = !Enhanced || needLayeredSun;
		if (Enhanced)
		{
			receiverFrame.Publish();
		}
		Mark(start, mark);
		if (!Enhanced)
		{
			start.Blit(BuiltinRenderTextureType.CameraTarget, initial);
		}
		start.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);
		start.SetViewport(camera.pixelRect);
		BuildFinish();
		HasIncident = true;
	}

	internal void RecordDepthOnly(int width, int height, IReadOnlyList<Rect> actorScissors = null)
	{
		SelectPath(use: false);
		Clear();
		DrawCount = 0;
		SetScissorRects(actorScissors);
		Target(ref actorSurface, width, height, "Character visible surface", 32);
		Target(ref ambient, width, height, "Character receiver scratch");
		Target(ref surfaceNormals, width, height, "Character visible normals", 0, RenderTextureFormat.ARGB32);
		geometry.SetTexture("_MainTex", actorSurface);
		geometry.SetTexture("_DstActorDepth", actorSurface, RenderTextureSubElement.Depth);
		stencilProps.SetTexture("_MainTex", actorSurface);
		stencilProps.SetTexture("_DstActorDepth", actorSurface, RenderTextureSubElement.Depth);
		receiverTargets[0] = actorSurface;
		receiverTargets[1] = ambient;
		receiverTargets[2] = surfaceNormals;
		start.SetRenderTarget(receiverTargets, actorSurface);
		start.SetViewport(camera.pixelRect);
		start.ClearRenderTarget(clearDepth: true, clearColor: true, Color.clear);
		start.SetViewProjectionMatrices(camera.worldToCameraMatrix, camera.projectionMatrix);
	}

	internal void EndDepthOnly()
	{
		start.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);
		start.SetViewport(camera.pixelRect);
	}

	private static Vector2 Uv(Camera cam, Vector3 p)
	{
		Vector3 vector = cam.WorldToViewportPoint(p);
		return new Vector2(vector.x, 1f - vector.y);
	}

	private RenderTexture ResolveSun(int w, int h, SubjectEnvironment state, RenderTexture source)
	{
		if (source == null)
		{
			sunFrame = -1;
			return null;
		}
		bool flag = !BattleLighting.Reproject || PerformanceProfile.ForceSingleFrameSun;
		bool flag2 = sunFrames[0] == null || sunFrames[0].width != w || sunFrames[0].height != h;
		bool flag3 = !flag && (sunFrames[1] == null || sunFrames[2] == null || sunFrames[1].width != w || sunFrames[1].height != h || sunFrames[2].width != w || sunFrames[2].height != h);
		if (flag)
		{
			if (flag2)
			{
				Target(ref sunFrames[0], w, h, "Character solar visibility 0");
			}
			for (int i = 1; i < sunFrames.Length; i++)
			{
				if (sunFrames[i] != null)
				{
					Release(ref sunFrames[i]);
				}
			}
		}
		else if (flag2 || flag3)
		{
			for (int j = 0; j < sunFrames.Length; j++)
			{
				Target(ref sunFrames[j], w, h, "Character solar visibility " + j);
			}
		}
		Vector3 shadowCenter = state.Anchor.ShadowCenter;
		Vector2 vector = Uv(camera, state.Anchor.LightHead.position);
		Vector2 vector2 = Uv(camera, shadowCenter);
		Vector3 position = camera.transform.position;
		Quaternion rotation = camera.transform.rotation;
		double unscaledTimeAsDouble = Time.unscaledTimeAsDouble;
		bool flag4 = !flag && Enhanced && BattleLighting.Reproject && receiverFrame.Ready;
		bool flag5 = flag || flag2 || flag3 || sunFrame < 0 || Time.frameCount - sunFrame > 1 || unscaledTimeAsDouble - lastTime > 0.6 || (!flag4 && ((position - lastPosition).sqrMagnitude > 0.8f || (shadowCenter - lastAnchor).sqrMagnitude > 0.35f || Quaternion.Angle(rotation, lastRotation) > 13f || Mathf.Abs(camera.fieldOfView - lastFov) > 2f || Vector3.Dot(lastDir, state.Direction) < 0.993f));
		if (flag)
		{
			sunIndex = 0;
			solarInputs.SetTexture("_MainTex", source);
			solarInputs.SetTexture("_Specularmap", Texture2D.blackTexture);
			solarInputs.SetTexture("_DstPriorRaw", Texture2D.blackTexture);
		}
		else
		{
			if (sunFrame != Time.frameCount)
			{
				sunIndex = (sunIndex + 1) % 3;
			}
			RenderTexture renderTexture = sunFrames[(sunIndex + 2) % 3];
			RenderTexture renderTexture2 = sunFrames[(sunIndex + 1) % 3];
			if (flag5)
			{
				finish.SetRenderTarget(renderTexture);
				finish.ClearRenderTarget(clearDepth: false, clearColor: true, InvalidSunSentinel);
				finish.SetRenderTarget(renderTexture2);
				finish.ClearRenderTarget(clearDepth: false, clearColor: true, InvalidSunSentinel);
			}
			solarInputs.SetTexture("_MainTex", source);
			solarInputs.SetTexture("_Specularmap", renderTexture);
			solarInputs.SetTexture("_DstPriorRaw", renderTexture2);
		}
		solarInputs.SetTexture("_DstSubjectColour", actorSurface);
		solarInputs.SetTexture("_DstSubjectDepth", actorSurface, RenderTextureSubElement.Depth);
		Vector2 vector3 = vector - lastHead;
		Vector2 vector4 = vector2 - lastBody;
		solarInputs.SetFloat("_SpecularIntensity", vector4.x);
		solarInputs.SetFloat("_CorneaParallax", vector4.y);
		float value = (float)(unscaledTimeAsDouble - olderTime);
		float value2 = (flag5 ? 0f : (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.12f, 0.24f, value))));
		solarInputs.SetFloat("_SpecularParallax", value2);
		if (flag4)
		{
			solarInputs.SetFloat("_SpecularParallax", flag5 ? 0f : receiverFrame.Weight);
			solarInputs.SetTexture("_DstEdgeMotion", receiverFrame.Data);
			solarInputs.SetFloat("_ShadowIntensity", BattleLighting.Definition);
		}
		else
		{
			RenderTexture renderTexture3 = (((camera.depthTextureMode & DepthTextureMode.MotionVectors) != DepthTextureMode.None) ? (Shader.GetGlobalTexture("_CameraMotionVectorsTexture") as RenderTexture) : null);
			bool flag6 = renderTexture3 != null && renderTexture3.IsCreated() && renderTexture3.width == w && renderTexture3.height == h;
			solarInputs.SetFloat("_ShadowIntensity", flag6 ? 1 : 0);
			if (flag6)
			{
				solarInputs.SetTexture("_DstEdgeMotion", renderTexture3);
			}
		}
		finish.SetGlobalTexture("_DstCameraDepth", BuiltinRenderTextureType.ResolvedDepth);
		float nearClipPlane = camera.nearClipPlane;
		float farClipPlane = camera.farClipPlane;
		Vector4 vector5 = (SystemInfo.usesReversedZBuffer ? new Vector4(0f, 0f, 1f / nearClipPlane - 1f / farClipPlane, 1f / farClipPlane) : new Vector4(0f, 0f, 1f / farClipPlane - 1f / nearClipPlane, 1f / nearClipPlane));
		Vector2 vector6 = (vector3 + vector4) * 0.5f;
		solarInputs.SetVector("_FinalTint", new Vector4(vector6.x, vector6.y, vector5.w, vector5.z));
		finish.SetRenderTarget(sunFrames[sunIndex]);
		finish.SetViewport(camera.pixelRect);
		if (HasScissor)
		{
			finish.ClearRenderTarget(clearDepth: false, clearColor: true, InvalidSunSentinel);
		}
		DrawProceduralScissored(finish, flag4 ? stableSolar : solarPass, solarInputs);
		if (layeredRequired)
		{
			layeredIdle = 0;
			Target(ref layeredSun, w, h, "Self-depth character sunlight");
			layeredInputs.SetTexture("_MainTex", sunFrames[sunIndex]);
			layeredInputs.SetTexture("_DstLayeredAlbedo", actorSurface);
			layeredInputs.SetTexture("_DstLayeredDepth", actorSurface, RenderTextureSubElement.Depth);
			layeredInputs.SetVector("_FinalTint", new Vector4(0f, 0f, vector5.w, vector5.z));
			finish.SetRenderTarget(layeredSun);
			finish.SetViewport(camera.pixelRect);
			if (HasScissor)
			{
				finish.ClearRenderTarget(clearDepth: false, clearColor: true, InvalidSunSentinel);
			}
			DrawProceduralScissored(finish, Enhanced ? layeredL1 : layeredPass, layeredInputs);
		}
		else if (layeredSun != null && ++layeredIdle > 90)
		{
			Release(ref layeredSun);
			layeredIdle = 0;
		}
		sunFrame = Time.frameCount;
		lastHead = vector;
		lastBody = vector2;
		lastPosition = position;
		lastRotation = rotation;
		lastAnchor = shadowCenter;
		lastDir = state.Direction;
		olderTime = lastTime;
		lastTime = unscaledTimeAsDouble;
		lastFov = camera.fieldOfView;
		return sunFrames[sunIndex];
	}

	private void SelectPath(bool use)
	{
		bool flag = use && receiverFrame != null && stableSolar != null && incident != null;
		if (Enhanced != flag)
		{
			Enhanced = flag;
			receiverFrame?.Break();
			sunFrame = -1;
			inputs.Clear();
			solarInputs.Clear();
			if (flag)
			{
				Release(ref initial);
				Release(ref complete);
			}
		}
	}

	internal void Record(int width, int height, SubjectEnvironment state, RenderTexture sunMask, bool needFlattenFace, IReadOnlyList<Rect> actorScissors, bool useL1, Light sun, RenderTexture lit, bool useLowLight)
	{
		SelectPath(useL1 && lit != null && lit.antiAliasing == 1 && lit.width == width && lit.height == height);
		neutralScratch = ((Enhanced && needFlattenFace) ? lit : null);
		if (Enhanced)
		{
			receiverFrame.Begin(camera, width, height, sun, sunMask != null, useLowLight);
		}
		Clear();
		DrawCount = 0;
		recordState = state;
		recordSun = sunMask;
		recordWidth = width;
		recordHeight = height;
		recordFlattenFace = needFlattenFace;
		SetScissorRects(actorScissors);
		if (!Enhanced)
		{
			Target(ref initial, width, height, "Scene before native lights");
			Target(ref complete, width, height, "Scene after native lights");
		}
		Target(ref ambient, width, height, "Native directional ambient");
		Target(ref result, width, height, "Measured diffuse irradiance");
		if (needFlattenFace)
		{
			flatResultIdleFrames = 0;
			Target(ref flatResult, width, height, "Character flattened indirect light");
		}
		else if (flatResult != null && ++flatResultIdleFrames > 180)
		{
			Release(ref flatResult);
			flatResultIdleFrames = 0;
		}
		Target(ref actorSurface, width, height, "Visible character albedo and depth", 32);
		Target(ref surfaceNormals, width, height, "Visible character normals", 0, RenderTextureFormat.ARGB32);
		geometry.SetTexture("_MainTex", actorSurface);
		geometry.SetTexture("_DstActorDepth", actorSurface, RenderTextureSubElement.Depth);
		geometry.SetTexture("_DstVisibleNormal", surfaceNormals);
		stencilProps.SetTexture("_MainTex", actorSurface);
		stencilProps.SetTexture("_DstActorDepth", actorSurface, RenderTextureSubElement.Depth);
		receiverTargets[0] = actorSurface;
		receiverTargets[1] = ambient;
		receiverTargets[2] = surfaceNormals;
		start.SetRenderTarget(receiverTargets, actorSurface);
		start.SetViewport(camera.pixelRect);
		start.ClearRenderTarget(clearDepth: true, clearColor: true, Color.clear);
		start.SetViewProjectionMatrices(camera.worldToCameraMatrix, camera.projectionMatrix);
	}

	private void BuildFinish()
	{
		if (!Enhanced)
		{
			finish.Blit(BuiltinRenderTextureType.CameraTarget, complete);
		}
		ResolvedSun = ResolveSun(recordWidth, recordHeight, recordState, recordSun);
		finish.SetGlobalTexture(Albedo, BuiltinRenderTextureType.GBuffer0);
		if (Enhanced)
		{
			ResolveIncident(recordState);
		}
		else
		{
			ResolveField(recordState, scoped: false);
		}
		Mark(finish, restore);
		Mark(late, restore);
	}

	private bool ReadAmbient(RenderTexture target, bool face)
	{
		finish.SetRenderTarget(target);
		finish.SetViewport(camera.pixelRect);
		finish.ClearRenderTarget(clearDepth: false, clearColor: true, Color.clear);
		return EftAmbientBridge.RecordScreenAmbient(finish, camera, ref ambientMaterial, clearSpec, surfaceNormals, face, scissorRects);
	}

	// Only the L1 diffuse low-light knee uses this reference. Leave camera exposure,
    // sun visibility, reflections and the actor's real reference white untouched.
    internal static float IncidentWhite(float white, bool lowLight)
        => Mathf.Max(0.01f, white) * (lowLight ? 0.65f : 1f);

    private void IncidentPass(SubjectEnvironment state, RenderTexture field, RenderTexture neutral, RenderTexture dest, bool valid, float definition)
	{
		inputs.SetTexture("_MainTex", (neutral != null) ? ((Texture)neutral) : ((Texture)Texture2D.blackTexture));
		inputs.SetTexture("_Specularmap", field);
		inputs.SetTexture("_DstSceneBase", receiverFrame.Data);
		inputs.SetTexture("_DstReceiverSun", (ResolvedSun != null) ? ((Texture)ResolvedSun) : ((Texture)Texture2D.blackTexture));
		inputs.SetTexture("_DstSubjectColour", actorSurface);
		inputs.SetTexture("_DstSubjectDepth", actorSurface, RenderTextureSubElement.Depth);
		inputs.SetFloat("_ShadowIntensity", definition);
		int num = ((neutral != null) ? 1 : 0) | (receiverFrame.UseLowLight ? 2 : 0);
		inputs.SetVector("_FinalTint", new Vector4((QualitySettings.activeColorSpace == ColorSpace.Gamma) ? 1 : 0, num, valid ? IncidentWhite(state.ReferenceWhite, receiverFrame.UseLowLight) : (-1f), state.EyeIlluminance));
		if (recordFlattenFace && dest == result)
		{
			incidentTargets[0] = result;
			incidentTargets[1] = flatResult;
			finish.SetRenderTarget(incidentTargets, BuiltinRenderTextureType.CameraTarget);
		}
		else
		{
			finish.SetRenderTarget(dest);
		}
		finish.SetViewport(camera.pixelRect);
		if (HasScissor)
		{
			finish.ClearRenderTarget(clearDepth: false, clearColor: true, InvalidDiffuseSentinel);
		}
		DrawProceduralScissored(finish, incident, inputs);
	}

	internal float StrandShare(SubjectEnvironment state)
	{
		if (!Enhanced || !hasNeutral || !(ResolvedSun != null) || !HasIncident)
		{
			return 0f;
		}
		return receiverFrame.StrandShare(state);
	}

	private void ResolveIncident(SubjectEnvironment state)
	{
		bool flag = ScreenAmbientRecorded = ReadAmbient(ambient, face: false);
		bool flag2 = (hasNeutral = recordFlattenFace && flag && ReadAmbient(neutralScratch, face: true));
		IncidentPass(state, ambient, flag2 ? neutralScratch : null, result, flag, flag2 ? BattleLighting.Definition : 0f);
	}

	private void ResolveField(SubjectEnvironment state, bool scoped)
	{
		int w = recordWidth;
		int h = recordHeight;
		RenderTexture renderTexture = recordSun;
		finish.SetRenderTarget(ambient);
		finish.SetViewport(camera.pixelRect);
		finish.ClearRenderTarget(clearDepth: false, clearColor: true, Color.clear);
		bool flag = ScreenAmbientRecorded = EftAmbientBridge.RecordScreenAmbient(finish, camera, ref ambientMaterial, clearSpec, surfaceNormals, flattenForFace: false, scissorRects);
		inputs.SetTexture("_DstSubjectColour", actorSurface);
		inputs.SetTexture("_DstSubjectDepth", actorSurface, RenderTextureSubElement.Depth);
		inputs.SetTexture("_MainTex", complete);
		inputs.SetTexture("_Specularmap", ambient);
		inputs.SetTexture("_DstSceneBase", initial);
		if (ResolvedSun != null)
		{
			inputs.SetTexture("_DstReceiverSun", ResolvedSun);
		}
		inputs.SetFloat("_ShadowIntensity", (renderTexture != null) ? state.MainColor.grayscale : (-1f));
		float z = (flag ? Mathf.Max(0.01f, state.ReferenceWhite) : (-1f));
		inputs.SetVector("_FinalTint", new Vector4((QualitySettings.activeColorSpace == ColorSpace.Gamma) ? 1 : 0, (renderTexture != null) ? state.LocalBudget : state.DirectBudget, z, state.EyeIlluminance));
		Color color = (flag ? state.MeasuredBounceFill : state.BakedSky);
		inputs.SetFloat("_SpecularIntensity", color.r);
		inputs.SetFloat("_CorneaParallax", color.g);
		inputs.SetFloat("_SpecularParallax", color.b);
		finish.SetRenderTarget(result);
		finish.SetViewport(camera.pixelRect);
		if (HasScissor)
		{
			finish.ClearRenderTarget(clearDepth: false, clearColor: true, InvalidDiffuseSentinel);
		}
		DrawProceduralScissored(finish, scoped ? scopedResolve : resolve, inputs);
		if (recordFlattenFace)
		{
			Target(ref flatResult, w, h, "Character flattened indirect light");
			finish.SetRenderTarget(ambient);
			finish.ClearRenderTarget(clearDepth: false, clearColor: true, Color.clear);
			if (!flag || !EftAmbientBridge.RecordScreenAmbient(finish, camera, ref ambientMaterial, clearSpec, surfaceNormals, flattenForFace: true, scissorRects))
			{
				inputs.SetVector("_FinalTint", new Vector4((QualitySettings.activeColorSpace == ColorSpace.Gamma) ? 1 : 0, (renderTexture != null) ? state.LocalBudget : state.DirectBudget, -1f, state.EyeIlluminance));
			}
			finish.SetRenderTarget(flatResult);
			finish.SetViewport(camera.pixelRect);
			if (HasScissor)
			{
				finish.ClearRenderTarget(clearDepth: false, clearColor: true, InvalidDiffuseSentinel);
			}
			DrawProceduralScissored(finish, scoped ? scopedResolve : resolve, inputs);
		}
	}

	private static void Release(ref RenderTexture t)
	{
		if (t != null)
		{
			t.Release();
			UnityEngine.Object.Destroy(t);
			t = null;
		}
	}

	public void Dispose()
	{
		if (camera != null)
		{
			camera.RemoveCommandBuffer(CameraEvent.BeforeLighting, start);
			camera.RemoveCommandBuffer(CameraEvent.BeforeForwardOpaque, finish);
			camera.RemoveCommandBuffer(CameraEvent.BeforeImageEffectsOpaque, late);
		}
		receiverFrame?.Dispose();
		if (layeredL1 != null)
		{
			UnityEngine.Object.Destroy(layeredL1);
		}
		if (stableSolar != null)
		{
			UnityEngine.Object.Destroy(stableSolar);
		}
		if (incident != null)
		{
			UnityEngine.Object.Destroy(incident);
		}
		start.Release();
		finish.Release();
		late.Release();
		Release(ref initial);
		Release(ref complete);
		Release(ref ambient);
		Release(ref result);
		Release(ref flatResult);
		Release(ref actorSurface);
		Release(ref surfaceNormals);
		for (int i = 0; i < sunFrames.Length; i++)
		{
			Release(ref sunFrames[i]);
		}
		Release(ref layeredSun);
		UnityEngine.Object.Destroy(layeredPass);
		UnityEngine.Object.Destroy(resetStencil);
		UnityEngine.Object.Destroy(solarPass);
		UnityEngine.Object.Destroy(resolve);
		UnityEngine.Object.Destroy(scopedResolve);
		UnityEngine.Object.Destroy(mark);
		UnityEngine.Object.Destroy(restore);
		UnityEngine.Object.Destroy(ambientMaterial);
		UnityEngine.Object.Destroy(clearSpec);
	}
}
