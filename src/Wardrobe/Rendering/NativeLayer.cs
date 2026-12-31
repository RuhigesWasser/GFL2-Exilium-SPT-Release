using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using EFT;
using EFT.CameraControl;
using EFT.Interactive;
using Tarkov.CharacterRendering;
using UnityEngine;
using UnityEngine.Rendering;

namespace Gfl2.Destroyer.Rendering;

internal sealed class NativeLayer : IDisposable
{
	private sealed class Entry
	{
		internal SkinnedMeshRenderer R;

		internal int InstanceId;
        internal bool BounceReceived;

		internal ICharacterRenderAnchor Rig;

		internal SubjectEnvironment State;

		internal int Slot;

		internal Material[] Support;

		internal NativeLibrary.Surface[] Source;

		internal bool LightingCompatible;
        internal bool HasStockingReceiver;

		internal bool NeedsLayeredSun;

		internal int[] ConsolidatedShadowSubs;

		internal bool[] ConsolidatedShadowCullOff;

		internal bool[] SubFoldedInShadow;

		internal bool[] SubMicroNoShadow;

		internal Transform LeftEye;

		internal Transform RightEye;
	}

	private sealed class DrawItem
	{
		internal Entry E;

		internal int Sub;

		internal int RenderQueue;

		internal Material M;

		internal NativeLibrary.Surface Source;

		internal bool SkipOutline;

		internal bool SkipSecondaryPasses;
	}

	private sealed class DrawItemComparer : IComparer<DrawItem>
	{
		internal static readonly DrawItemComparer Instance = new DrawItemComparer();

		public int Compare(DrawItem a, DrawItem b)
		{
			int num = a.RenderQueue.CompareTo(b.RenderQueue);
			if (num != 0)
			{
				return num;
			}
			num = a.Sub.CompareTo(b.Sub);
			if (num != 0)
			{
				return num;
			}
			num = a.E.Slot.CompareTo(b.E.Slot);
			if (num == 0)
			{
				return a.E.InstanceId.CompareTo(b.E.InstanceId);
			}
			return num;
		}
	}

	private struct SubmeshMeta
	{
		internal bool HasOutlineBias;

		internal bool HasScreenPix;

		internal bool HasSceneDiffuse;

		internal bool FlattenFace;

		internal bool HasReflectionIntensity;

		internal bool HasLampCookies;

		internal bool HasNativeSun;

		internal bool HasSunVolume;

		internal float AuthoredOutlineBias;

		internal float AuthoredSpecular;

		internal float AuthoredReflectionIntensity;

		internal bool HasStrandLobe;

		internal float AuthoredAnisotropy;

		internal float LastAnisotropy;

		internal Vector4 BoundScreenPix;

		internal Vector4 LastStrandLampScale;

		internal Texture BoundSceneDiffuse;

		internal Texture BoundLampCookies;

		internal Texture BoundNativeSun;

		internal Texture BoundSunVolume;

		internal Texture BoundPriorSun;

		internal float LastOutlineBias;

		internal float LastSpecular;

		internal float LastReflection;

		internal float LastStrandShare;

		internal sbyte MainShadowState;

		internal sbyte AddShadowState;

		internal int LightingVersion;
	}

	private sealed class DrawData
	{
		internal Entry E;

		internal Material[] Mats;

		internal SubmeshMeta[] Meta;

		internal DrawItem[] Draws;

		internal ComputeBuffer Fragment;

		internal ComputeBuffer SurfaceFragment;

		internal Texture BoundCube;

		internal readonly Vector4[] Data = new Vector4[33];

		internal Vector3 LastMainDir;

		internal Color LastMainColor;

		internal Vector4 LastCastVec;
        internal float LastFaceSoftening;


		internal Vector4 LastThresholdVec;

		internal int LastLightCount = -1;


		internal int LastLightsHash;

		internal int LightingVersion;

		internal void Release()
		{
			Material[] mats = Mats;
			foreach (Material material in mats)
			{
				if (material != null)
				{
					UnityEngine.Object.Destroy(material);
				}
			}
			if (Fragment != null)
			{
				Fragment.Release();
			}
			if (SurfaceFragment != null)
			{
				SurfaceFragment.Release();
			}
		}
	}

	private sealed class Frame
	{
		internal Camera Cam;

		internal RenderTexture Lit;

		internal RenderTexture Aux;

		internal RenderTexture Coverage;

		internal Material Compose;

		internal Material PreviewGrade;

		internal bool UsedCameraColor;

		internal WorldSurfaceComposite WorldSurface;

		internal Action<Shader, RenderTexture> BindContour;

		internal SourcePostFrame Post;

		internal DepthTextureMode InitialDepth;

		internal int ShadedFrame = -1;

		internal int AOVisits;

		internal bool World;

		internal bool RawSun;

		internal bool DepthReady;

		internal bool BattleResponse;

		internal bool Simple;

		internal PrismEffects Prism;

		internal Behaviour ScopeTonemap;

		internal string PreviewSource;

		internal SourceShadowAtlas Shadows;

		internal CameraIllumination SceneLight;

		internal CommandBuffer Prepass;

		internal CommandBuffer Color;

		internal CommandBuffer Present;

		internal SignatureHeldLayer Held;

		internal List<SignatureHeldModel> HeldGroup;

		internal bool PrepassHooked;

		internal readonly Dictionary<int, DrawData> Data = new Dictionary<int, DrawData>();

		internal readonly List<DrawItem> Items = new List<DrawItem>();

		internal readonly Dictionary<Material, int> Saved = new Dictionary<Material, int>();

		internal readonly Dictionary<Material, int> SavedQueues = new Dictionary<Material, int>();

		internal void Release()
		{
			RestorePasses(this);
			if (Cam != null)
			{
				if (PrepassHooked && Prepass != null)
				{
					Cam.RemoveCommandBuffer(CameraEvent.AfterGBuffer, Prepass);
				}
				Cam.RemoveCommandBuffer(CameraEvent.AfterForwardOpaque, Color);
				if (Present != null)
				{
					Cam.RemoveCommandBuffer(CameraEvent.AfterImageEffects, Present);
				}
				if ((InitialDepth & DepthTextureMode.Depth) == 0 && Cam.depthTextureMode == (InitialDepth | DepthTextureMode.Depth))
				{
					Cam.depthTextureMode = InitialDepth;
				}
			}
			PrepassHooked = false;
			if (SceneLight != null)
			{
				SceneLight.Dispose();
			}
			if (Prepass != null)
			{
				Prepass.Release();
			}
			if (Color != null)
			{
				Color.Release();
			}
			if (Present != null)
			{
				Present.Release();
			}
			Held?.Dispose();
			Held = null;
			foreach (DrawData value in Data.Values)
			{
				value.Release();
			}
			Data.Clear();
			ReleaseTarget(ref Lit);
			ReleaseTarget(ref Aux);
			if (Post != null)
			{
				Post.Dispose();
			}
			if (Shadows != null)
			{
				Shadows.Dispose();
			}
			if (WorldSurface != null)
			{
				WorldSurface.Dispose();
			}
			if (Compose != null)
			{
				UnityEngine.Object.Destroy(Compose);
			}
			if (PreviewGrade != null)
			{
				UnityEngine.Object.Destroy(PreviewGrade);
			}
		}
	}

	private readonly CharacterOcclusion occlusion;

	private static readonly string[] AutoPasses = new string[15]
	{
		"DEFERRED", "FORWARD_DELTA", "Meta", "ForwardBase", "ForwardAdd", "FORWARDBASE", "FORWARDADD", "Always", "FORWARD", "FORWARD_ADD",
		"OUTLINE", "FRONT", "BACK", "FRONT_ADD", "BACK_ADD"
	};

	private static readonly RenderTargetIdentifier[] DeferredGBufferHdr = new RenderTargetIdentifier[4]
	{
		BuiltinRenderTextureType.GBuffer0,
		BuiltinRenderTextureType.GBuffer1,
		BuiltinRenderTextureType.GBuffer2,
		BuiltinRenderTextureType.CameraTarget
	};

	private static readonly RenderTargetIdentifier[] DeferredGBufferLdr = new RenderTargetIdentifier[4]
	{
		BuiltinRenderTextureType.GBuffer0,
		BuiltinRenderTextureType.GBuffer1,
		BuiltinRenderTextureType.GBuffer2,
		BuiltinRenderTextureType.GBuffer3
	};

	private static readonly int GlobalOutlineBias = Shader.PropertyToID("GlobalCharOutlineZBias");

	private static readonly int MaterialOutlineBias = Shader.PropertyToID("_OutlineZBias");

	private static readonly int MainPosition = Shader.PropertyToID("_D8inLightPosition");

	private static readonly int MainColor = Shader.PropertyToID("_D8inLightColor");

	private static readonly int Threshold = Shader.PropertyToID("_D8adowThresholdLightDirection");

	private static readonly int Count = Shader.PropertyToID("_D8ditionalLightsCount");

	private static readonly int Positions = Shader.PropertyToID("_D8ditionalLightsPosition");

	private static readonly int Colors = Shader.PropertyToID("_D8ditionalLightsColor");

	private static readonly int Attenuation = Shader.PropertyToID("_D8ditionalLightsAttenuation");

	private static readonly int Directions = Shader.PropertyToID("_D8ditionalLightsSpotDir");

	private static readonly int Cube = Shader.PropertyToID("_DST8_SpecCube0");

	private static readonly int ShadowTexture = Shader.PropertyToID("_D8inLightShadowmapTexture");

	private static readonly int ShadowMatrices = Shader.PropertyToID("_D8inLightWorldToShadow");

	private static readonly int ShadowParams = Shader.PropertyToID("_D8inLightShadowParams");

	private static readonly int ShadowSize = Shader.PropertyToID("_D8inLightShadowmapSize");

	private static readonly int CascadeDepthBias = Shader.PropertyToID("_D8scadeDepthBiasArray");

	private static readonly int CascadeNormalBias = Shader.PropertyToID("_D8scadeNormalBiasArray");

	private static readonly int AnisotropyId = Shader.PropertyToID("_Anisotropy");

	private static readonly int FillAmountId = Shader.PropertyToID("_FillAmount");

	private static readonly int ScreenPixId = Shader.PropertyToID("_DstScreenPix");

	private static readonly int SceneDiffuseId = Shader.PropertyToID("_DstSceneDiffuse");

	private static readonly int SpecularIntensityId = Shader.PropertyToID("_SpecularIntensity");

	private static readonly int ReflectionIntensityId = Shader.PropertyToID("_ReflectionIntensity");

	private static readonly int LampCookiesId = Shader.PropertyToID("_DstLampCookies");

	private static readonly int NativeSunId = Shader.PropertyToID("_DstNativeSun");

	private static readonly int SunVolumeId = Shader.PropertyToID("_DstSunVolume");

	private static readonly int PriorSunId = Shader.PropertyToID("_DstPriorSun");

	private static readonly int HairCastVectorId = Shader.PropertyToID("_DstHairCastVector");

	private static readonly Matrix4x4[] ScreenReceiverMatrices = MakeReceiverMatrices();

	private static readonly int LocalShadowTexture = Shader.PropertyToID("_D8ditionalLightsShadowmapTexture");

	private static readonly int LocalShadowMatrices = Shader.PropertyToID("_D8ditionalLightsWorldToShadow");

	private static readonly int LocalShadowParams = Shader.PropertyToID("_D8ditionalShadowParams");

	private static readonly int LocalShadowSize = Shader.PropertyToID("_D8ditionalShadowmapSize");

	private readonly Matrix4x4[] localMatrices = new Matrix4x4[4];

	private readonly Matrix4x4[] sourceSunMatrices = new Matrix4x4[5];

	private readonly Vector4[] localShadowWeights = new Vector4[4];

	private const int MaxBotRefreshesPerFrame = 3;

	internal static bool DiagSkipOutline;

	internal static bool DiagSkipHostIrradiance;

	internal static bool DiagSkipNativeShadows;

	internal static bool DiagUseOriginalShader;

	internal static bool DiagDisableAOProtect;

	internal static bool DiagSkipPrepass;

	private int botRefreshFrame = -1;

	private int botRefreshesThisFrame;

	private readonly List<SubjectEnvironment> activeDonors = new List<SubjectEnvironment>(32);

	private readonly Dictionary<SubjectEnvironment, List<Entry>> subjectEntries = new Dictionary<SubjectEnvironment, List<Entry>>();

	private readonly List<KeyValuePair<Entry, float>> prepassCandidates = new List<KeyValuePair<Entry, float>>(64);

	private readonly HashSet<int> prepassEntryIds = new HashSet<int>();

	private readonly HashSet<int> receiverEntryIds = new HashSet<int>();

	private readonly HashSet<int> coverageConsolidatedDrawn = new HashSet<int>();

	private readonly List<Rect> raidScissorRects = new List<Rect>(16);

	private readonly Dictionary<Shader, int> supportPassMaskCache = new Dictionary<Shader, int>(64);

	private static readonly ShaderTagId LightModeTagId = new ShaderTagId("LightMode");

	private static readonly int[] BoxEdgeA = new int[12]
	{
		0, 2, 4, 6, 0, 1, 4, 5, 0, 1,
		2, 3
	};

	private static readonly int[] BoxEdgeB = new int[12]
	{
		1, 3, 5, 7, 2, 3, 6, 7, 4, 5,
		6, 7
	};

	private readonly Vector3[] scissorViewCorners = new Vector3[8];

	private readonly float[] scissorCornerDepths = new float[8];

	private readonly NativeLibrary source;

	private readonly Material coverage;

	private readonly Dictionary<ICharacterRenderAnchor, SubjectEnvironment> subjects = new Dictionary<ICharacterRenderAnchor, SubjectEnvironment>();

	private readonly Dictionary<int, Entry> entries = new Dictionary<int, Entry>();

	private readonly Dictionary<Camera, Frame> frames = new Dictionary<Camera, Frame>();

	private readonly Plane[] planes = new Plane[6];

	private readonly List<Entry> visible = new List<Entry>();

	private readonly List<int> dead = new List<int>();

	private readonly Vector4[] strandColours = new Vector4[4];

	private readonly Vector4[] lightsPos = new Vector4[4];

	private readonly Vector4[] lightsCol = new Vector4[4];

	private readonly Vector4[] lightsAtt = new Vector4[4];

	private readonly Vector4[] lightsDir = new Vector4[12];

	private readonly Light[] chosen = new Light[4];

	private readonly RaidLightMemory memory;

	private readonly RaidCameraColor battleColor;

	private readonly RaidVisibilityProbe visibilityProbe;

	private SubjectEnvironment castingSubject;

	private readonly List<Renderer> hiddenCasters = new List<Renderer>();

	private readonly Mesh triangle;

	private bool hooked;

	private bool failed;

	private int lastPrunedFrame = -300;

	private int lastApertureSweepFrame = -1;

	private readonly Action<CommandBuffer, Vector3, int> recordNativeCastersAction;

	private readonly Action<bool> excludeCharacterCastersAction;

	private readonly Dictionary<int, (Shader shader, bool isEyeBlend)> eyeBlendShaderCache = new Dictionary<int, (Shader, bool)>(64);

	private static readonly RenderTargetIdentifier[] mrtPair = new RenderTargetIdentifier[2];

	private Camera lastInvCam;

	private bool lastInvCamResult;

	private int beforeCallSeq;

	private readonly RaycastHit[] skyHits = new RaycastHit[12];

	private static readonly Vector3[] SkyDirections = BuildSkyDirections(17);

	private static readonly Vector3[] SkyDirectionsFar = BuildSkyDirections(7);

	private readonly List<Renderer> portraitGearScratch = new List<Renderer>(32);

	private readonly List<Material> portraitMatsScratch = new List<Material>(8);

	private readonly HashSet<Transform> portraitRootsScratch = new HashSet<Transform>();

	internal bool Active => !failed;

	private static Matrix4x4[] MakeReceiverMatrices()
	{
		Matrix4x4 zero = Matrix4x4.zero;
		zero.SetColumn(3, new Vector4(0.5f, 0.5f, 0.5f, 1f));
		return new Matrix4x4[5] { zero, zero, zero, zero, zero };
	}

	private bool IsInventoryCamera(Camera cam)
	{
		if (cam == null || cam.targetTexture == null)
		{
			return false;
		}
		if ((object)cam == lastInvCam)
		{
			return lastInvCamResult;
		}
		lastInvCam = cam;
		lastInvCamResult = cam.name.IndexOf("inventory", StringComparison.OrdinalIgnoreCase) >= 0;
		return lastInvCamResult;
	}

	private bool IsEyeBlendShader(Shader sh)
	{
		if (sh == null)
		{
			return false;
		}
		int instanceID = sh.GetInstanceID();
		if (eyeBlendShaderCache.TryGetValue(instanceID, out (Shader, bool) value) && (object)value.Item1 == sh)
		{
			return value.Item2;
		}
		if (eyeBlendShaderCache.Count > 256)
		{
			eyeBlendShaderCache.Clear();
		}
		bool flag = sh.name.IndexOf("eyeblend", StringComparison.Ordinal) >= 0;
		eyeBlendShaderCache[instanceID] = (sh, flag);
		return flag;
	}

	private Vector3 GetShadowCenter(SubjectEnvironment st)
	{
		if (st.CachedShadowCenterSeq == beforeCallSeq)
		{
			return st.CachedShadowCenter;
		}
		st.CachedShadowCenterSeq = beforeCallSeq;
		return st.CachedShadowCenter = st.Anchor.ShadowCenter;
	}

	private bool IsCorpseState(SubjectEnvironment st)
	{
		if (st.OwnerPlayer?.HealthController != null)
		{
			return !st.OwnerPlayer.HealthController.IsAlive;
		}
		Transform ownerRoot = st.OwnerRoot;
		if (ownerRoot == null)
		{
			return false;
		}
		if (st.CorpseCheckedSeq != beforeCallSeq || (object)st.CorpseCheckedRoot != ownerRoot)
		{
			st.CorpseCheckedSeq = beforeCallSeq;
			st.CorpseCheckedRoot = ownerRoot;
			st.IsCorpseCached = ownerRoot.GetComponent<Corpse>() != null;
		}
		return st.IsCorpseCached;
	}

	internal NativeLayer(NativeLibrary source, Material coverage)
	{
		if (coverage == null)
		{
			throw new InvalidDataException("Visible-depth coverage is required by the native colour layer.");
		}
		this.source = source;
		this.coverage = coverage;
		occlusion = new CharacterOcclusion(source.Host.CharacterOcclusion);
		memory = new RaidLightMemory(source.Environments.Profiles.Length);
		battleColor = new RaidCameraColor(source.Host);
		visibilityProbe = new RaidVisibilityProbe(source.Host.ProbeVisibility);
		recordNativeCastersAction = RecordNativeCasters;
		excludeCharacterCastersAction = ExcludeCharacterCasters;
		triangle = new Mesh
		{
			name = "Destroyer host composite"
		};
		triangle.vertices = new Vector3[3]
		{
			new Vector3(-1f, -1f, 0f),
			new Vector3(3f, -1f, 0f),
			new Vector3(-1f, 3f, 0f)
		};
		triangle.triangles = new int[3] { 0, 1, 2 };
		triangle.UploadMeshData(markNoLongerReadable: true);
	}

	internal bool ShadowMaterials(OriginalRig rig, out Material back, out Material both)
	{
		back = (both = null);
		if (rig == null || !subjects.TryGetValue(rig, out var value) || value.IsPortrait || !subjectEntries.TryGetValue(value, out var value2))
		{
			return false;
		}
		foreach (Entry item in value2)
		{
			if (item.Support == null)
			{
				continue;
			}
			Material[] support = item.Support;
			foreach (Material material in support)
			{
				if (!(material == null))
				{
					if (back == null)
					{
						back = source.GetConsolidatedShadowSupport(material, cullOff: false);
					}
					if (both == null)
					{
						both = source.GetConsolidatedShadowSupport(material, cullOff: true);
					}
					if (back != null && both != null)
					{
						return true;
					}
				}
			}
		}
		if (!back)
		{
			return both;
		}
		return true;
	}

	internal SubjectEnvironment WorldLighting(OriginalRig rig)
	{
		if (failed || rig == null || !subjects.TryGetValue(rig, out var value) || value.IsPortrait || !value.WorldInitialized)
		{
			return null;
		}
		return value;
	}

	internal bool CanShade(Camera cam, bool raid)
	{
		if (!failed && cam != null && !cam.stereoEnabled && cam.cameraType == CameraType.Game)
		{
			if (!raid && !(cam.targetTexture != null))
			{
				return PreviewResources.IsCamera(cam);
			}
			return true;
		}
		return false;
	}

	internal bool ReferencesAnyMaterial(Material[] mats)
	{
		return ReferencesAnyMaterial((IList<Material>)mats);
	}

	internal bool ReferencesAnyMaterial(IList<Material> mats)
	{
		if (mats == null || mats.Count == 0 || entries.Count == 0)
		{
			return false;
		}
		foreach (Entry value in entries.Values)
		{
			if (value.R == null || value.Support == null)
			{
				continue;
			}
			for (int i = 0; i < value.Support.Length; i++)
			{
				Material material = value.Support[i];
				if ((object)material == null || material == null)
				{
					continue;
				}
				for (int j = 0; j < mats.Count; j++)
				{
					if ((object)material == mats[j])
					{
						return true;
					}
				}
			}
		}
		return false;
	}

	private static bool HasInvalidSurface(Entry entry)
	{
		if (entry?.Source == null || entry.Source.Length == 0)
		{
			return true;
		}
		bool flag = false;
		for (int i = 0; i < entry.Source.Length; i++)
		{
			NativeLibrary.Surface surface = entry.Source[i];
			if (surface != null)
			{
				if (surface.Material == null)
				{
					return true;
				}
				flag = true;
			}
		}
		return !flag;
	}

	internal void Register(SkinnedMeshRenderer r, ICharacterRenderAnchor rig, int slot, bool isPortrait, Player player, Transform ownerRoot, bool isLocal, string profileId)
	{
		if (failed || r == null || rig == null)
		{
			return;
		}
		Unregister(r);
		Material[] sharedMaterials = r.sharedMaterials;
		if (sharedMaterials == null || sharedMaterials.Length == 0)
		{
			return;
		}
		Mesh sharedMesh = r.sharedMesh;
		int num = ((sharedMesh != null) ? sharedMesh.subMeshCount : (-1));
		NativeLibrary.Surface[] array = new NativeLibrary.Surface[sharedMaterials.Length];
		bool[] array2 = null;
		bool[] array3 = null;
		List<int> list = null;
		List<bool> list2 = null;
		bool flag = false;
		bool flag2 = true;
		bool flag3 = false;
		for (int i = 0; i < sharedMaterials.Length; i++)
		{
			Material material = sharedMaterials[i];
			if (material != null && source.IsConsolidatedShadowMaterial(material, out var cullOff))
			{
				if (list == null)
				{
					list = new List<int>(2);
					list2 = new List<bool>(2);
				}
				list.Add(i);
				list2.Add(cullOff);
			}
			else
			{
				if ((num >= 0 && (i >= num || sharedMesh.GetIndexCount(i) == 0)) || !(material != null) || !source.Surfaces.TryGetValue(material, out var value) || value == null || !(value.Material != null))
				{
					continue;
				}
				array[i] = value;
				flag2 &= !value.Scope.UnverifiedLighting && (value.Receiver == null || value.TaggedReceiver != null);
				flag3 |= value.NeedsSurfaceDepth;
				flag = true;
				if (source.IsNoShadowFoldedClone(material))
				{
					if (array2 == null)
					{
						array2 = new bool[sharedMaterials.Length];
					}
					array2[i] = true;
				}
				else if (source.IsNoShadowMicroClone(material))
				{
					if (array3 == null)
					{
						array3 = new bool[sharedMaterials.Length];
					}
					array3[i] = true;
				}
			}
		}
		if (flag)
		{
			if (!subjects.TryGetValue(rig, out var value2))
			{
				value2 = new SubjectEnvironment(rig, source)
				{
					IsPortrait = isPortrait,
					IsLocal = isLocal,
					ProfileId = profileId,
					OwnerRoot = ownerRoot,
					OwnerPlayer = player
				};
				subjects.Add(rig, value2);
			}
			value2.ShadowRadius = Mathf.Max(value2.ShadowRadius, Mathf.Clamp(r.localBounds.extents.magnitude * r.transform.lossyScale.magnitude / Mathf.Sqrt(3f), 2f, 4f));
			if (!isPortrait)
			{
				battleColor.Watching = true;
			}
			value2.SetReceiver(r, slot, present: true);
			value2.References++;
			int instanceID = r.GetInstanceID();
			Entry entry = new Entry
			{
				R = r,
				InstanceId = instanceID,
				Rig = rig,
				State = value2,
				Slot = slot,
				Support = sharedMaterials,
				Source = array,
				LightingCompatible = flag2,
                HasStockingReceiver = slot == 1 && Array.Exists(array, x => x != null && x.Transparent && x.Receiver != null && x.TaggedReceiver != null),
				NeedsLayeredSun = flag3,
				ConsolidatedShadowSubs = list?.ToArray(),
				ConsolidatedShadowCullOff = list2?.ToArray(),
				SubFoldedInShadow = array2,
				SubMicroNoShadow = array3,
				LeftEye = ((isPortrait && slot == 2) ? EftSceneBridge.FindSkeletonBone(r, "Destroyer::Face_Eye_L") : null),
				RightEye = ((isPortrait && slot == 2) ? EftSceneBridge.FindSkeletonBone(r, "Destroyer::Face_Eye_R") : null)
			};
			entries[instanceID] = entry;
			if (!subjectEntries.TryGetValue(value2, out var value3))
			{
				value3 = new List<Entry>(4);
				subjectEntries.Add(value2, value3);
			}
			value3.Add(entry);
			if (!hooked)
			{
				CharacterOcclusionHook.Register(this);
				Camera.onPreCull = (Camera.CameraCallback)Delegate.Combine(Camera.onPreCull, new Camera.CameraCallback(Before));
				Camera.onPostRender = (Camera.CameraCallback)Delegate.Combine(Camera.onPostRender, new Camera.CameraCallback(After));
				hooked = true;
			}
		}
	}

	internal void Unregister(SkinnedMeshRenderer r)
	{
		if ((object)r == null)
		{
			return;
		}
		int instanceID = r.GetInstanceID();
		if (!RemoveEntry(instanceID))
		{
			return;
		}
		List<Camera> list = new List<Camera>();
		foreach (Frame value2 in frames.Values)
		{
			if (value2.Data.TryGetValue(instanceID, out var value))
			{
				value.Release();
				value2.Data.Remove(instanceID);
			}
			if (value2.Prepass != null)
			{
				value2.Prepass.Clear();
			}
			value2.Color.Clear();
			if (value2.Present != null)
			{
				value2.Present.Clear();
			}
			if (value2.Data.Count == 0)
			{
				list.Add(value2.Cam);
			}
		}
		foreach (Camera item in list)
		{
			ReleaseCamera(item);
		}
		if (entries.Count == 0)
		{
			Idle();
		}
	}

	internal void ReleaseCamera(Camera camera)
	{
		if ((object)camera == null)
		{
			return;
		}
		if (camera != null)
		{
			if (frames.TryGetValue(camera, out var value) && frames.Remove(camera))
			{
				value.Release();
			}
		}
		else
		{
			EftSceneBridge.PruneDeadKeys(frames, delegate(Frame stale)
			{
				stale.Release();
			});
		}
		EftSceneBridge.ReleaseCamera(camera);
		PreviewResources.Restore(camera);
	}

	private bool RemoveEntry(int id)
	{
		if (!entries.TryGetValue(id, out var value))
		{
			return false;
		}
		entries.Remove(id);
		value.State.SetReceiver(value.R, value.Slot, present: false);
		if (subjectEntries.TryGetValue(value.State, out var value2))
		{
			value2.Remove(value);
		}
		if (--value.State.References == 0)
		{
			subjectEntries.Remove(value.State);
			value.State.Dispose();
			subjects.Remove(value.Rig);
			if (!value.State.IsPortrait)
			{
				memory.Save();
				battleColor.RememberLatest();
				battleColor.Watching = subjects.Values.Any((SubjectEnvironment s) => !s.IsPortrait);
			}
		}
		return true;
	}

	private void Before(Camera cam)
	{
		if (failed || cam == null || cam.cameraType != CameraType.Game)
		{
			return;
		}
		long start = RaidPerfProfiler.Begin();
		Frame value = null;
		try
		{
			int frameCount = Time.frameCount;
			beforeCallSeq++;
			if (frameCount != lastApertureSweepFrame)
			{
				lastApertureSweepFrame = frameCount;
				foreach (SubjectEnvironment value5 in subjects.Values)
				{
					value5.Aperture?.CompleteIfStale(frameCount);
				}
			}
			if (frameCount - lastPrunedFrame >= 300)
			{
				lastPrunedFrame = frameCount;
				EftSceneBridge.PruneDeadKeys(frames, delegate(Frame stale)
				{
					stale.Release();
				});
				EftSceneBridge.PruneDeadCameras();
				PreviewResources.PruneDeadCameras();
				if (supportPassMaskCache.Count > 1024)
				{
					supportPassMaskCache.Clear();
				}
			}
			frames.TryGetValue(cam, out value);
			if (value != null)
			{
				if (value.SceneLight != null)
				{
					value.SceneLight.Clear();
				}
				value.ShadedFrame = -1;
				RestorePasses(value);
				if (value.Prepass != null)
				{
					value.Prepass.Clear();
				}
				value.Color.Clear();
				if (value.Present != null)
				{
					value.Present.Clear();
				}
				value.Items.Clear();
			}
			bool flag = EftSceneBridge.IsRaidWorldCamera(cam);
			if (flag && !RaidWorldReady.IsReady)
			{
				EftSceneBridge.PrepareCameraSolarMask(cam, raidCamera: false, null);
				return;
			}
			bool flag2 = !flag && (cam.targetTexture != null || PreviewResources.IsCamera(cam));
			if (!CanShade(cam, flag))
			{
				if (flag)
				{
					EftSceneBridge.PrepareCameraSolarMask(cam, raidCamera: false, null);
				}
				return;
			}
			bool flag3 = flag && EftSceneBridge.IsOpticCamera(cam);
			GeometryUtility.CalculateFrustumPlanes(cam, planes);
			visible.Clear();
			dead.Clear();
			foreach (KeyValuePair<int, Entry> entry6 in entries)
			{
				SkinnedMeshRenderer r = entry6.Value.R;
				if (r == null || HasInvalidSurface(entry6.Value))
				{
					dead.Add(entry6.Key);
					continue;
				}
				SubjectEnvironment state = entry6.Value.State;
				if (state.IsPortrait == flag2 && r.enabled && !r.forceRenderingOff && r.gameObject.activeInHierarchy && r.shadowCastingMode != ShadowCastingMode.ShadowsOnly && (!flag3 || !state.IsLocal || !(state.OwnerPlayer != null) || !state.OwnerPlayer.FirstPersonPointOfView) && (cam.cullingMask & (1 << r.gameObject.layer)) != 0 && GeometryUtility.TestPlanesAABB(planes, r.bounds))
				{
					visible.Add(entry6.Value);
				}
			}
			if (dead.Count > 0)
			{
				foreach (int item in dead)
				{
					RemoveEntry(item);
					foreach (Frame value6 in frames.Values)
					{
						if (value6.Data.TryGetValue(item, out var value2))
						{
							value2.Release();
							value6.Data.Remove(item);
						}
					}
				}
				List<Camera> list = null;
				foreach (Frame value7 in frames.Values)
				{
					if (value7.Cam == null || (value7.Data.Count == 0 && ((object)value7.Cam != cam || visible.Count <= 0)))
					{
						(list ?? (list = new List<Camera>(2))).Add(value7.Cam);
					}
				}
				if (list != null)
				{
					for (int num = 0; num < list.Count; num++)
					{
						Camera camera = list[num];
						if ((object)camera == cam)
						{
							value = null;
						}
						ReleaseCamera(camera);
					}
				}
				if (entries.Count == 0)
				{
					Idle();
					return;
				}
			}
			if (visible.Count == 0)
			{
				if (flag)
				{
					EftSceneBridge.PrepareCameraSolarMask(cam, raidCamera: false, null);
				}
				if (flag2)
				{
					if (IsInventoryCamera(cam))
					{
						PortraitOcclusion.Update(cam, 0f);
					}
					DefaultPortraitFraming.Native(cam);
				}
				if (!flag && value != null)
				{
					ReleaseCamera(cam);
				}
				return;
			}
			if (flag2 && IsInventoryCamera(cam))
			{
				PortraitOcclusion.Update(cam, MeasureVisibleEyeWidth(cam));
			}
			bool flag4 = visible[0].Rig is OriginalRig originalRig && originalRig.WearsTarkovGear;
			if (flag2 && flag4)
			{
				DefaultPortraitFraming.Native(cam);
			}
			else if (flag2 && DefaultPortraitFraming.NeedsMeasure(cam, visible[0].Rig))
			{
				Entry entry = null;
				Entry entry2 = null;
				Entry entry3 = null;
				ICharacterRenderAnchor rig = visible[0].Rig;
				foreach (Entry value8 in entries.Values)
				{
					if (value8.Rig == rig && !(value8.R == null) && value8.R.enabled)
					{
						if (value8.Slot == 2)
						{
							entry = value8;
						}
						else if (value8.Slot == 1)
						{
							entry2 = value8;
						}
						else if (value8.Slot == 0)
						{
							entry3 = value8;
						}
					}
				}
				if (entry != null && entry2 != null)
				{
					bool[] faceSlots = Array.ConvertAll(entry.Source, (NativeLibrary.Surface s) => s != null && s.Material != null && s.Material.name.IndexOf("_faceuber", StringComparison.OrdinalIgnoreCase) >= 0);
					DefaultPortraitFraming.Measure(cam, entry.R, faceSlots, entry2.R, entry3?.R);
				}
			}
			if (flag2 && !flag4)
			{
				DefaultPortraitFraming.Apply(cam);
			}
			SubjectEnvironment subjectEnvironment = visible[0].State;
			SubjectEnvironment subjectEnvironment2 = null;
			if (!flag)
			{
				foreach (Entry item2 in visible)
				{
					if (item2.State.IsLocal)
					{
						subjectEnvironment = item2.State;
						break;
					}
				}
			}
			else
			{
				SubjectEnvironment subjectEnvironment3 = null;
				SubjectEnvironment subjectEnvironment4 = null;
				float num2 = float.PositiveInfinity;
				Vector3 position = cam.transform.position;
				for (int num3 = 0; num3 < visible.Count; num3++)
				{
					SubjectEnvironment state2 = visible[num3].State;
					if (state2.IsLocal)
					{
						if (!flag3)
						{
							subjectEnvironment2 = state2;
						}
						if (state2.OwnerPlayer == null || !state2.OwnerPlayer.FirstPersonPointOfView)
						{
							subjectEnvironment3 = state2;
							break;
						}
					}
					else
					{
						float sqrMagnitude = (GetShadowCenter(state2) - position).sqrMagnitude;
						if (sqrMagnitude < num2)
						{
							num2 = sqrMagnitude;
							subjectEnvironment4 = state2;
						}
					}
				}
				if (subjectEnvironment3 != null)
				{
					subjectEnvironment = subjectEnvironment3;
				}
				else if (subjectEnvironment4 != null && (flag3 || cam.transform.forward.y > -0.42f))
				{
					subjectEnvironment = subjectEnvironment4;
				}
				else
				{
					foreach (Entry item3 in visible)
					{
						if (item3.State.IsLocal)
						{
							subjectEnvironment = item3.State;
							break;
						}
					}
				}
			}
			SubjectEnvironment subjectEnvironment5 = (flag ? subjectEnvironment : LiveSubject(subjectEnvironment));
			float num4 = (flag2 ? PreviewResources.Prepare(cam, subjectEnvironment5 == null) : (flag3 ? Mathf.Clamp(Mathf.Tan(cam.fieldOfView * 0.5f * (MathF.PI / 180f)) / Mathf.Tan(MathF.PI / 6f), 0.16f, 1f) : 1f));
			Shader.SetGlobalFloat(GlobalOutlineBias, 0.38f);
			float num5 = 0.38f;
			if (value != null && (value.World != flag || value.Simple != CharacterRenderPolicy.SimplifiedLighting))
			{
				value.Release();
				frames.Remove(cam);
				value = null;
			}
			if (value == null)
			{
				value = NewFrame(cam, flag);
				frames.Add(cam, value);
			}
			int num6 = ((cam.targetTexture != null) ? cam.targetTexture.width : Mathf.Max(1, cam.scaledPixelWidth));
			int num7 = ((cam.targetTexture != null) ? cam.targetTexture.height : Mathf.Max(1, cam.scaledPixelHeight));
			if (flag2 && cam.targetTexture == null)
			{
				num6 = Mathf.Max(Screen.width, Mathf.CeilToInt(cam.pixelRect.xMax));
				num7 = Mathf.Max(Screen.height, Mathf.CeilToInt(cam.pixelRect.yMax));
			}
			int num8 = ((cam.targetTexture != null) ? cam.targetTexture.antiAliasing : ((cam.actualRenderingPath == RenderingPath.DeferredShading || !cam.allowMSAA) ? 1 : Mathf.Max(1, QualitySettings.antiAliasing)));
			EnsureTarget(ref value.Lit, num6, num7, num8);
			if (flag)
			{
				ReleaseTarget(ref value.Aux);
			}
			else
			{
				EnsureTarget(ref value.Aux, num6, num7, num8, RenderTextureFormat.ARGB32);
			}
			Light light = MainLight(subjectEnvironment5 != null);
			SubjectEnvironment subjectEnvironment6 = subjectEnvironment5 ?? subjectEnvironment;
			double unscaledTimeAsDouble = Time.unscaledTimeAsDouble;
			Vector3 position2 = cam.transform.position;
			bool flag5 = subjectEnvironment5 != null || flag;
			if (!flag5)
			{
				for (int num9 = 0; num9 < visible.Count; num9++)
				{
					if (LiveSubject(visible[num9].State) != null)
					{
						flag5 = true;
						break;
					}
				}
			}
			EnvironmentSample env = (flag5 ? source.Environments.WorldReader.Read() : default(EnvironmentSample));
			float num10 = Mathf.Clamp(60f / Mathf.Max(4f, cam.fieldOfView), 1f, 12f);
			RenderTexture renderTexture = ((!DiagSkipNativeShadows && !value.Simple && flag && light != null) ? EftSceneBridge.PrepareCameraSolarMask(cam, raidCamera: true, light) : null);
			if (!flag || renderTexture == null)
			{
				EftSceneBridge.PrepareCameraSolarMask(cam, raidCamera: false, null);
			}
			if (renderTexture != null && (renderTexture.width != num6 || renderTexture.height != num7))
			{
				renderTexture = null;
			}
			bool hasScreenSunMask = renderTexture != null;
			if (subjectEnvironment5 != null)
			{
				RefreshWorld(subjectEnvironment5, env, light, unscaledTimeAsDouble, position2, subjectEnvironment5, num10, value.Color, hasScreenSunMask);
				if (subjectEnvironment5.IsLocal)
				{
					memory.Capture(subjectEnvironment5, env, unscaledTimeAsDouble, battleColor.Live, battleColor.UsesTone, battleColor.HighlightRange(unscaledTimeAsDouble));
				}
			}
			else
			{
				subjectEnvironment6.UpdateStudio(cam, unscaledTimeAsDouble);
			}
			foreach (Entry item4 in visible)
			{
				SubjectEnvironment subjectEnvironment7 = (flag ? item4.State : LiveSubject(item4.State));
				if (subjectEnvironment7 != null)
				{
					RefreshWorld(subjectEnvironment7, env, light, unscaledTimeAsDouble, position2, subjectEnvironment6, num10, value.Color, hasScreenSunMask);
				}
				else if (item4.State != subjectEnvironment6)
				{
					item4.State.UpdateStudio(cam, unscaledTimeAsDouble);
				}
			}
			bool flag6 = cam.actualRenderingPath == RenderingPath.DeferredShading;
			RaidVision raidVision = (flag ? RaidVision.Read(cam) : default(RaidVision));
			float faceStrength = flag && !value.Simple && !DiagUseOriginalShader && BattleLighting.Enabled &&
                !raidVision.Intensified && !raidVision.Thermal ? BattleLighting.EscortFaceBounce : 0f;
            bool winter = faceStrength > 0f && EscortDaylight.Winter;
            bool flag7 = !DiagSkipHostIrradiance && !value.Simple && flag && !flag3 && cam.allowHDR && flag6;
			bool flag8 = flag3 && !value.Simple && !DiagSkipNativeShadows && !DiagUseOriginalShader && source.Lighting != null && BattleLighting.Enabled && BattleLighting.ResponsiveLights && QualitySettings.shadows != ShadowQuality.Disable && (bool)DestroyerAppearance.Instance && DestroyerAppearance.Instance.HasWorldCosmeticSubject(cam);
			if (flag8)
			{
				DestroyerAppearance.Instance.RegisterWorldCosmeticShadows(cam, this);
			}
			bool flag9 = value.Simple && flag && flag6;
			float coveragePct = 100f;
			raidScissorRects.Clear();
			if (flag)
			{
				ComputeActorScissorRects(cam, visible, num6, num7, raidScissorRects, out coveragePct);
			}
			int prepassDraws = RecordDeferredPrepass(value, cam, flag, flag6, flag3, num10, position2, renderTexture);
			float num11 = 1f / (num10 * num10);
			receiverEntryIds.Clear();
			int num12 = 0;
			if (flag7 || flag9)
			{
				bool needFlattenFace = false;
				bool flag10 = flag7 && source.Lighting != null && BattleLighting.Enabled && !DiagUseOriginalShader && num8 == 1;
				int num13 = 0;
				while (flag10 && num13 < visible.Count)
				{
					flag10 = visible[num13].LightingCompatible;
					num13++;
				}
				if (flag10 && BattleLighting.ResponsiveLights && (bool)DestroyerAppearance.Instance)
				{
					DestroyerAppearance.Instance.RegisterWorldCosmeticShadows(cam, this);
				}
				bool flag11 = false;
				if (!flag9)
				{
					for (int num14 = 0; num14 < visible.Count; num14++)
					{
						Entry entry4 = visible[num14];
						if (entry4.Slot == 2)
						{
							SubjectEnvironment state3 = entry4.State;
							if (!((GetShadowCenter(state3) - position2).sqrMagnitude * num11 > 484f) && (state3 == subjectEnvironment6 || (subjectEnvironment6 != null && (GetShadowCenter(state3) - GetShadowCenter(subjectEnvironment6)).sqrMagnitude <= 625f && Mathf.Abs(state3.Sky - subjectEnvironment6.Sky) <= 0.35f)))
							{
								needFlattenFace = true;
								break;
							}
						}
					}
				}
				if (value.SceneLight == null)
				{
					value.SceneLight = new CameraIllumination(cam, source.Host, source.Lighting);
				}
				if (flag9)
				{
					value.SceneLight.RecordDepthOnly(num6, num7, raidScissorRects);
				}
				else
				{
					value.SceneLight.Record(num6, num7, subjectEnvironment6, renderTexture, needFlattenFace, raidScissorRects, flag10, light, value.Lit, raidVision.UseLowLight);
				}
				if (flag7 && value.SceneLight.Enhanced && faceStrength > 0f)
                {
                    foreach (Entry candidate in visible)
                    {
                        var state = candidate.State;
                        if (!state.IsLocal && state != subjectEnvironment6 && (GetShadowCenter(state) - position2).sqrMagnitude * num11 > 484f)
                            continue;
                        foreach (var part in candidate.Source)
                            if (part?.Receiver != null && part.TaggedReceiver != null)
                            {
                                value.SceneLight.ReserveReceiver(state);
                                break;
                            }
                    }
                }
                foreach (Entry item5 in visible)
				{
					SubjectEnvironment state4 = item5.State;
					if (flag && !state4.IsLocal && state4 != subjectEnvironment6 && (GetShadowCenter(state4) - position2).sqrMagnitude * num11 > 484f)
					{
						continue;
					}
					Color headBounce = item5.Slot == 2 && flag7 && value.SceneLight.Enhanced
                        ? EscortDaylight.ForHead(state4, winter, faceStrength) : default;
                    bool flag12 = false;
					for (int num15 = 0; num15 < item5.Source.Length; num15++)
					{
						if (item5.Source[num15]?.Receiver != null)
						{
							NativeLibrary.Surface surface = item5.Source[num15];
							value.SceneLight.DrawReceiver(item5.R, num15, value.SceneLight.Enhanced ? surface.TaggedReceiver : surface.Receiver, state4, item5.Slot, headBounce);
							flag12 = true;
							num12++;
						}
					}
					if (flag12)
					{
						receiverEntryIds.Add(item5.InstanceId);
                        if (item5.Slot == 2)
                            item5.BounceReceived = headBounce.g > 0f && value.SceneLight.HeadBounced;
						flag11 |= item5.NeedsLayeredSun;
					}
				}
				if (flag9)
				{
					value.SceneLight.EndDepthOnly();
				}
				else
				{
					value.SceneLight.EndReceiver(flag11);
				}
			}
			else if (value.SceneLight != null)
			{
				value.SceneLight.Clear();
			}
			SubjectEnvironment subjectEnvironment8 = subjectEnvironment2 ?? subjectEnvironment6;
			SourceEnvironment worldPost = subjectEnvironment8.WorldPost;
			Quaternion quaternion = ((flag2 && subjectEnvironment5 != null) ? (RaidLightMemory.Basis(subjectEnvironment.Anchor) * Quaternion.Inverse(RaidLightMemory.Basis(subjectEnvironment5.Anchor))) : Quaternion.identity);
			if (!flag2 || subjectEnvironment5 == null)
			{
				_ = subjectEnvironment6.SH;
			}
			else
			{
				RaidLightMemory.Rotate(subjectEnvironment6.SH, quaternion);
			}
			Vector3 dir = quaternion * subjectEnvironment6.Direction;
			if (flag2)
			{
				string text = ((subjectEnvironment5 != null) ? "live raid" : "local GF2 authored studio");
				if (value.PreviewSource != text)
				{
					value.PreviewSource = text;
					Plugin.Log.LogInfo("Character preview lighting: " + text);
				}
			}
			bool flag13 = !DiagSkipNativeShadows && !value.Simple && flag && renderTexture == null && value.Shadows.Available && QualitySettings.shadows != ShadowQuality.Disable;
			bool flag14 = flag13 && Mathf.Max(subjectEnvironment6.MainColor.r, Mathf.Max(subjectEnvironment6.MainColor.g, subjectEnvironment6.MainColor.b)) > 0.0005f && subjectEnvironment6.ShadowStrength > 0f;
			SourceShadowAtlas sourceShadowAtlas = null;
			if (!value.Simple && flag2 && subjectEnvironment5 != null && CameraManager.Exist)
			{
				Camera camera2 = CameraManager.Instance.Camera;
				if (camera2 != null && frames.TryGetValue(camera2, out var value3) && value3.World)
				{
					sourceShadowAtlas = value3.Shadows;
				}
				Matrix4x4 matrix4x = Matrix4x4.TRS(GetShadowCenter(subjectEnvironment), quaternion, Vector3.one) * Matrix4x4.Translate(-GetShadowCenter(subjectEnvironment5));
				value.Shadows.BeginPreview(cam, sourceShadowAtlas, matrix4x.inverse, recordNativeCastersAction);
				if (sourceShadowAtlas != null && sourceShadowAtlas.HasSun)
				{
					flag13 = true;
					flag14 = true;
				}
			}
			else if (flag && !value.Simple)
			{
				value.Shadows.Begin(cam, recordNativeCastersAction, excludeCharacterCastersAction);
			}
			if (flag14)
			{
				if (flag)
				{
					value.Shadows.CaptureSun(GetShadowCenter(subjectEnvironment6), subjectEnvironment6.ShadowRadius, dir, (light != null) ? light.cullingMask : cam.cullingMask);
				}
				for (int num16 = 0; num16 < sourceSunMatrices.Length; num16++)
				{
					sourceSunMatrices[num16] = value.Shadows.WorldToSun;
				}
			}
			bool flag15 = !DiagUseOriginalShader && (flag || subjectEnvironment5 != null);
			if (flag13 != value.RawSun || flag15 != value.BattleResponse)
			{
				foreach (DrawData value9 in value.Data.Values)
				{
					value9.Release();
				}
				value.Data.Clear();
				value.RawSun = flag13;
				value.BattleResponse = flag15;
			}
			if (!value.Simple && flag15 && subjectEnvironment5 != null && subjectEnvironment6.Aperture != null)
			{
				_ = subjectEnvironment6.Aperture.Texture != null;
			}
			else
				_ = 0;
			if (!flag2 || subjectEnvironment5 == null)
			{
				_ = Matrix4x4.identity;
			}
			else
			{
				_ = Matrix4x4.TRS(GetShadowCenter(subjectEnvironment5), Quaternion.Inverse(quaternion), Vector3.one) * Matrix4x4.Translate(-GetShadowCenter(subjectEnvironment));
			}
			Vector2 vector = (flag2 ? PreviewResources.DisplaySize(cam) : Vector2.zero);
			Vector2 fallback = (flag ? new Vector2(num6, num7) : new Vector2(Mathf.Max(num6, Mathf.Max(1920f, vector.x * 1.65f)), Mathf.Max(num7, Mathf.Max(1080f, vector.y * 1.35f))));
			if (flag2 && subjectEnvironment5 == null && !RaidWorldReady.IsBattleRaid)
			{
				fallback = PreviewResources.OutlineSize(cam, fallback);
			}
			Vector4 vector2 = new Vector4(fallback.x, fallback.y, 1f + 1f / fallback.x, 1f + 1f / fallback.y);
			float num17 = Mathf.Max(25f, QualitySettings.shadowDistance);
			float num18 = num17 * num17;
			SubjectEnvironment subjectEnvironment9 = null;
			int num19 = -1;
			int num20 = 0;
			int num21 = 0;
			bool flag16 = false;
			bool flag17 = flag && flag7 && value.SceneLight.Enhanced && BattleLighting.ResponsiveLights;
			bool flag18 = flag && flag7 && value.SceneLight.Enhanced && value.BattleResponse && raidVision.UseLowLight;
			bool ordinaryRaid = flag && !value.Simple && flag15 && BattleLighting.ReadyForWorld &&
				!raidVision.Thermal && !raidVision.Intensified;
			// The four atlas tiles are keyed by light. Keep the primary actor's
			// slots first, then reuse the same projections for nearby escorts.
			if (ordinaryRaid && flag17 && !DiagSkipNativeShadows)
			{
				for (int i = 0; i < 4; i++)
				{
					var slot = subjectEnvironment6.LocalLights[i];
					if (slot.Weight > 0f && !subjectEnvironment6.LocalResponse.DiffuseOnly[i] &&
						subjectEnvironment6.LocalResponse.Visible[i] > 1E-05f)
						value.Shadows.Spot(slot.Source, true);
				}
			}
			bool flag19 = false;
			for (int num22 = 0; num22 < visible.Count; num22++)
			{
				Entry entry5 = visible[num22];
				SubjectEnvironment subjectEnvironment10 = (flag ? entry5.State : LiveSubject(entry5.State));
				SubjectEnvironment subjectEnvironment11 = subjectEnvironment10 ?? entry5.State;
				Quaternion quaternion2 = ((flag2 && subjectEnvironment10 != null) ? (RaidLightMemory.Basis(entry5.Rig) * Quaternion.Inverse(RaidLightMemory.Basis(subjectEnvironment11.Anchor))) : Quaternion.identity);
				SphericalHarmonicsL2 probe = ((flag2 && subjectEnvironment10 != null) ? RaidLightMemory.Rotate(subjectEnvironment11.SH, quaternion2) : subjectEnvironment11.SH);
				Vector3 vector3 = quaternion2 * subjectEnvironment11.Direction;
				bool flag20 = !value.Simple && flag15 && subjectEnvironment10 != null && subjectEnvironment11.Aperture != null && subjectEnvironment11.Aperture.Texture != null && (subjectEnvironment11.IsLocal || !flag || (GetShadowCenter(subjectEnvironment11) - position2).sqrMagnitude <= 169f);
				bool flag21 = flag14 && subjectEnvironment11 == subjectEnvironment6;
				Matrix4x4 toWorld = ((flag2 && subjectEnvironment10 != null) ? (Matrix4x4.TRS(GetShadowCenter(subjectEnvironment11), Quaternion.Inverse(quaternion2), Vector3.one) * Matrix4x4.Translate(-entry5.Rig.ShadowCenter)) : Matrix4x4.identity);
				DrawData drawData = DataFor(value, entry5);
				if (subjectEnvironment11.Aperture != null && !value.Simple)
				{
					subjectEnvironment11.Aperture.Write(drawData.Data, toWorld, flag20);
				}
				else
				{
					for (int num23 = 24; num23 < 32; num23++)
					{
						drawData.Data[num23] = Vector4.zero;
					}
					drawData.Data[28].w = 1f;
				}
				float num24 = (flag ? (GetShadowCenter(subjectEnvironment11) - position2).sqrMagnitude : 0f);
				float num25 = num24 * num11;
				bool flag22 = !flag || prepassEntryIds.Contains(entry5.InstanceId);
				bool flag23 = flag7 && receiverEntryIds.Contains(entry5.InstanceId);
				bool flag24 = renderTexture != null && flag22 && (flag23 || num24 <= num18);
				bool flag25 = flag20 || flag21 || flag24;
				bool flag26 = subjectEnvironment11 == subjectEnvironment6 || (subjectEnvironment6 != null && (GetShadowCenter(subjectEnvironment11) - GetShadowCenter(subjectEnvironment6)).sqrMagnitude <= 625f && Mathf.Abs(subjectEnvironment11.Sky - subjectEnvironment6.Sky) <= 0.35f);
				bool flag27 = flag23 && !flag3 && flag26 && num25 <= 484f;
				bool squad = ordinaryRaid && !subjectEnvironment11.IsLocal &&
					EchelonRuntime.TryGetMember(subjectEnvironment11.ProfileId, out _);
				bool adjust = squad && raidVision.UseLowLight && (flag18 || flag3);
				if (adjust)
					subjectEnvironment11.EscortSheltered = EscortIndoorLight.Sheltered(
						subjectEnvironment11.EscortSheltered, subjectEnvironment11.Sky, subjectEnvironment11.DirectVisibility);
				bool sheltered = adjust && subjectEnvironment11.EscortSheltered;
				float indirectScale = 1f;
				if (sheltered)
				{
					flag27 = false;
					indirectScale = EscortIndoorLight.ScaleProbe(ref probe);
				}
				Color fill = entry5.Slot == 2 ? EscortDaylight.ForHead(subjectEnvironment11, winter, faceStrength) : default;
                if (!flag27)
                {
                    probe[0,0] += fill.r;
                    probe[1,0] += fill.g;
                    probe[2,0] += fill.b;
                    raidVision.ApplyToProbe(ref probe);
				}
				drawData.Data[32] = new Vector4(flag27 ? 1 : 0, 0f, (flag13 && flag21) ? 1 : 0, (flag && (flag15 || flag25)) ? 1 : 0);
				drawData.Data[28].z = (flag24 ? 1 : 0);
				drawData.Data[28].w = (flag15 ? subjectEnvironment11.DirectVisibility : 1f);
				float t = ((flag18 || adjust) ? subjectEnvironment11.HighlightSupport : 1f);
				SetActor(drawData, subjectEnvironment11, probe, Mathf.Lerp(0.12f, 1f, t));
				float num26 = ((flag15 || flag25) ? 1f : subjectEnvironment11.DirectVisibility);
				float shadowStrength = subjectEnvironment11.ShadowStrength;
				Vector3 vector4 = quaternion2 * subjectEnvironment11.CastVector;
				Vector4 vector5 = new Vector4(vector4.x, vector4.y, vector4.z, 0f);
				bool flag28 = vector4.sqrMagnitude > 1E-06f;
				Vector4 vector6 = (flag28 ? ((Vector4)vector4.normalized) : Vector4.zero);
				int layer = entry5.R.gameObject.layer;
				int num27;
				bool flag29;
				int num28;
				if (!flag2 && subjectEnvironment11 == subjectEnvironment9 && layer == num19)
				{
					num27 = num20;
					flag29 = flag16;
					num28 = num21;
				}
				else
				{
					num27 = ((!value.Simple) ? Nearby(entry5, subjectEnvironment11, quaternion2, flag2, subjectEnvironment10 != null) : 0);
					if (!value.Simple)
					{
						RaidPerfProfiler.AddNearbyCall();
					}
					flag29 = false;
					bool shareSpots = squad && flag17 && num24 <= 144f;
					if (!DiagSkipNativeShadows && !value.Simple && (subjectEnvironment11 == subjectEnvironment6 || shareSpots) && (flag || sourceShadowAtlas != null))
					{
						for (int num29 = 0; num29 < 4; num29++)
						{
							int num30 = ((num29 < num27) ? value.Shadows.Spot(chosen[num29], flag17) : (-1));
							localMatrices[num29] = ((num30 >= 0) ? value.Shadows.MatrixFor(num30) : Matrix4x4.identity);
							localShadowWeights[num29] = ((num30 >= 0) ? new Vector4(chosen[num29].shadowStrength, (chosen[num29].shadows == LightShadows.Soft) ? 1f : 0f, 0f, 0f) : Vector4.zero);
							flag29 = flag29 || num30 >= 0;
						}
					}
					num28 = ComputeLocalLightsHash(num27, flag17);
					if (!flag2)
					{
						subjectEnvironment9 = subjectEnvironment11;
						num19 = layer;
						num20 = num27;
						flag16 = flag29;
						num21 = num28;
					}
				}
				float num31 = (flag ? Mathf.Lerp(0.18f, 0.38f, Mathf.Clamp01(subjectEnvironment11.EyeIlluminance * 0.85f)) : 1f);
				float num32 = (flag ? Mathf.Lerp(0.84f, 0.96f, Mathf.Clamp01(subjectEnvironment11.EyeIlluminance * 0.8f + subjectEnvironment11.Sky * 0.2f)) : 1f);
				Color color = subjectEnvironment11.PaintedSun * num26;
				if (flag18 || adjust)
				{
					color *= subjectEnvironment11.KeySupport;
				}
				float hairSun = adjust && entry5.Slot == 2
					? EscortIndoorLight.HairSun(subjectEnvironment11.Sky, subjectEnvironment11.DirectVisibility) : 1f;
				float faceSoftening = Mathf.Clamp01(fill.g / .05f);
                if (Mathf.Abs(faceSoftening - drawData.LastFaceSoftening) > .002f || drawData.LastLightCount != num27 || drawData.LastLightsHash != num28 || (drawData.LastMainDir - vector3).sqrMagnitude > 1E-08f || Mathf.Abs(drawData.LastMainColor.r - color.r) > 0.0001f || Mathf.Abs(drawData.LastMainColor.g - color.g) > 0.0001f || Mathf.Abs(drawData.LastMainColor.b - color.b) > 0.0001f || (drawData.LastCastVec - vector5).sqrMagnitude > 1E-08f || (flag28 && (drawData.LastThresholdVec - vector6).sqrMagnitude > 1E-08f))
				{
					drawData.LastLightCount = num27;
                    drawData.LastFaceSoftening = faceSoftening;
					drawData.LastLightsHash = num28;
					drawData.LastMainDir = vector3;
					drawData.LastMainColor = color;
					drawData.LastCastVec = vector5;
					drawData.LastThresholdVec = vector6;
					drawData.LightingVersion++;
				}
				int lightingVersion = drawData.LightingVersion;
				bool flag30 = EftSceneBridge.EnemyCrowdLod && flag && !subjectEnvironment11.IsLocal;
				float outlineMaxDistSq = PerformanceProfile.OutlineMaxDistSq;
				float outlineCrowdMaxDistSq = PerformanceProfile.OutlineCrowdMaxDistSq;
				float secondaryPassMaxDistSq = PerformanceProfile.SecondaryPassMaxDistSq;
				float secondaryPassCrowdMaxDistSq = PerformanceProfile.SecondaryPassCrowdMaxDistSq;
				bool flag31 = DiagSkipOutline || (flag30 && (outlineMaxDistSq <= 0f || (visible.Count > 6 && num25 > outlineCrowdMaxDistSq) || num25 > outlineMaxDistSq));
				bool skipSecondaryPasses = flag30 && ((visible.Count > 6 && num25 > secondaryPassCrowdMaxDistSq) || num25 > secondaryPassMaxDistSq);
				Mesh sharedMesh = entry5.R.sharedMesh;
				Vector4 vector7 = Vector4.one;
				bool flag32 = false;
				int num33 = ((sharedMesh != null) ? sharedMesh.subMeshCount : (-1));
				for (int num34 = 0; num34 < entry5.Source.Length; num34++)
				{
					Material material = drawData.Mats[num34];
					ref SubmeshMeta reference = ref drawData.Meta[num34];
					NativeLibrary.Surface surface2 = entry5.Source[num34];
					if (surface2 == null || material == null || (num33 >= 0 && (num34 >= num33 || sharedMesh.GetIndexCount(num34) == 0)))
					{
						continue;
					}
					// Tint the raid camera copy only. The shared material belongs to the wardrobe.
					if (flag && entry5.Slot == 2)
						RaidCheekTint.BindCamera(entry5.InstanceId, entry5.R, material, surface2.Material);
					if (surface2.LiquidAnchor >= 0 && entry5.Rig is OriginalRig originalRig2)
					{
						Vector3 vector8 = originalRig2.SourcePoint(surface2.LiquidAnchor, surface2.LiquidLocal);
						material.SetFloat(FillAmountId, surface2.LiquidFill + entry5.R.localToWorldMatrix.GetColumn(3).y - vector8.y);
					}
					if ((flag2 || flag) && reference.HasOutlineBias)
					{
						float num35 = (num5 + reference.AuthoredOutlineBias) * num4 - num5;
						if (Mathf.Abs(reference.LastOutlineBias - num35) > 1E-06f || float.IsNaN(reference.LastOutlineBias))
						{
							reference.LastOutlineBias = num35;
							material.SetFloat(MaterialOutlineBias, num35);
						}
					}
					if (reference.HasScreenPix && reference.BoundScreenPix != vector2)
					{
						reference.BoundScreenPix = vector2;
						material.SetVector(ScreenPixId, vector2);
					}
					if (flag27 && reference.HasSceneDiffuse)
					{
						Texture texture = (reference.FlattenFace ? value.SceneLight.FlattenedResult : value.SceneLight.Result);
						if ((object)reference.BoundSceneDiffuse != texture)
						{
							reference.BoundSceneDiffuse = texture;
							material.SetTexture(SceneDiffuseId, texture);
						}
					}
					if (reference.HasStrandLobe)
					{
						float num36 = reference.AuthoredAnisotropy * Mathf.Lerp(0.12f, 1f, t);
						if (Mathf.Abs(reference.LastAnisotropy - num36) > 1E-05f || float.IsNaN(reference.LastAnisotropy))
						{
							reference.LastAnisotropy = num36;
							material.SetFloat(AnisotropyId, num36);
						}
					}
					if (surface2.Glint)
					{
						float num37 = reference.AuthoredSpecular * Mathf.Clamp01(subjectEnvironment11.EyeIlluminance + subjectEnvironment11.ActiveEyeSparkle * 0.85f);
						if (Mathf.Abs(reference.LastSpecular - num37) > 1E-05f || float.IsNaN(reference.LastSpecular))
						{
							reference.LastSpecular = num37;
							material.SetFloat(SpecularIntensityId, num37);
						}
					}
					if (reference.HasReflectionIntensity)
					{
						float num38 = reference.AuthoredReflectionIntensity * (surface2.IsStrandHair ? num31 : num32);
						if (Mathf.Abs(reference.LastReflection - num38) > 1E-05f || float.IsNaN(reference.LastReflection))
						{
							reference.LastReflection = num38;
							material.SetFloat(ReflectionIntensityId, num38);
						}
					}
					float num39 = ((flag27 && flag24 && entry5.Slot != 3 && surface2.UsesHairLight) ? value.SceneLight.StrandShare(subjectEnvironment11) : 0f);
					if (surface2.IsStrandHair && hairSun < 1f)
						num39 = 1f - (1f - num39) * hairSun;
					bool flag33 = reference.HasStrandLobe && (flag18 || adjust) && num27 > 0;
					if (flag33 && !flag32)
					{
						vector7 = StrandLampScale(subjectEnvironment11, position2, num27);
						for (int num40 = 0; num40 < 4; num40++)
						{
							Vector4 vector9 = lightsCol[num40];
							if (sheltered)
								vector7[num40] = EscortIndoorLight.HairLamp(vector7[num40], t);
							float num41 = vector7[num40];
							strandColours[num40] = new Vector4(vector9.x * num41, vector9.y * num41, vector9.z * num41, vector9.w);
						}
						flag32 = true;
					}
					Vector4 vector10 = (flag33 ? vector7 : Vector4.one);
					if (reference.LightingVersion != lightingVersion || Mathf.Abs(reference.LastStrandShare - num39) > 1E-05f || (reference.LastStrandLampScale - vector10).sqrMagnitude > 1E-09f)
					{
						reference.LastStrandLampScale = vector10;
						reference.LightingVersion = lightingVersion;
						reference.LastStrandShare = num39;
						Color color2 = color;
						color2.r *= 1f - num39;
						color2.g *= 1f - num39;
						color2.b *= 1f - num39;
						SetLighting(material, vector3, color2, num27, flag33 ? strandColours : lightsCol);
						if (value.BattleResponse)
						{
							material.SetVector(HairCastVectorId, reference.FlattenFace ? vector5 * (((flag18 || adjust) ? .80f : 1f) * (1f - .22f * faceSoftening)) : vector5);
							if (flag28)
							{
								material.SetVector(Threshold, vector6);
							}
						}
					}
					if (value.BattleResponse)
					{
						if (subjectEnvironment11.Cookies.Atlas != null && reference.HasLampCookies && (object)reference.BoundLampCookies != subjectEnvironment11.Cookies.Atlas)
						{
							reference.BoundLampCookies = subjectEnvironment11.Cookies.Atlas;
							material.SetTexture(LampCookiesId, subjectEnvironment11.Cookies.Atlas);
						}
						if (flag24 && reference.HasNativeSun)
						{
							Texture texture2 = ((flag23 && surface2.NeedsSurfaceDepth) ? value.SceneLight.LayeredSun : ((flag23 && value.SceneLight.ResolvedSun != null) ? value.SceneLight.ResolvedSun : renderTexture));
							if ((object)reference.BoundNativeSun != texture2)
							{
								reference.BoundNativeSun = texture2;
								material.SetTexture(NativeSunId, texture2);
							}
						}
						if (flag20 && reference.HasSunVolume)
						{
							Texture texture3 = subjectEnvironment11.Aperture.Texture;
							Texture previous = subjectEnvironment11.Aperture.Previous;
							if ((object)reference.BoundSunVolume != texture3)
							{
								reference.BoundSunVolume = texture3;
								material.SetTexture(SunVolumeId, texture3);
							}
							if ((object)reference.BoundPriorSun != previous)
							{
								reference.BoundPriorSun = previous;
								material.SetTexture(PriorSunId, previous);
							}
						}
					}
					if (surface2.ReceivesScreenShadow)
					{
						if (flag21)
						{
							if (reference.MainShadowState != 1)
							{
								material.EnableKeyword("_MAIN_LIGHT_SHADOWS");
								reference.MainShadowState = 1;
							}
							material.SetTexture(ShadowTexture, value.Shadows.Sun, RenderTextureSubElement.Depth);
							material.SetMatrixArray(ShadowMatrices, sourceSunMatrices);
							int width = value.Shadows.Sun.width;
							material.SetVector(ShadowSize, new Vector4(1f / (float)width, 1f / (float)width, width, width));
							material.SetVector(ShadowParams, new Vector4(shadowStrength, 0f, 0f, 0f));
							float num42 = 0f - 2f * subjectEnvironment11.ShadowRadius / (float)width;
							material.SetVector(CascadeDepthBias, Vector4.one * num42);
							material.SetVector(CascadeNormalBias, Vector4.one * num42);
						}
						else if (reference.MainShadowState != -1)
						{
							material.DisableKeyword("_MAIN_LIGHT_SHADOWS");
							reference.MainShadowState = -1;
						}
						if (flag29)
						{
							if (reference.AddShadowState != 1)
							{
								material.EnableKeyword("_ADDITIONAL_LIGHT_SHADOWS");
								reference.AddShadowState = 1;
							}
							material.SetTexture(LocalShadowTexture, value.Shadows.LocalMap, RenderTextureSubElement.Depth);
							material.SetMatrixArray(LocalShadowMatrices, localMatrices);
							material.SetVectorArray(LocalShadowParams, localShadowWeights);
							int width2 = value.Shadows.LocalMap.width;
							material.SetVector(LocalShadowSize, new Vector4(1f / (float)width2, 1f / (float)width2, width2, width2));
						}
						else if (reference.AddShadowState != -1)
						{
							material.DisableKeyword("_ADDITIONAL_LIGHT_SHADOWS");
							reference.AddShadowState = -1;
						}
					}
					DrawItem drawItem = drawData.Draws[num34];
					drawItem.RenderQueue = material.renderQueue;
					drawItem.SkipOutline = flag31;
					if (surface2.UsesStocking && !flag31 && surface2.Outline >= 0)
					{
						flag19 = true;
					}
					drawItem.SkipSecondaryPasses = skipSecondaryPasses;
					value.Items.Add(drawItem);
				}
			}
			value.Items.Sort(DrawItemComparer.Instance);
			if (flag && !value.Simple)
			{
				visibilityProbe.Request(subjectEnvironment6, value.Shadows, unscaledTimeAsDouble);
			}
			if (!value.Simple && (flag || sourceShadowAtlas != null))
			{
				castingSubject = subjectEnvironment;
				value.Shadows.Assemble(value.Color, flag17 || flag8);
				castingSubject = null;
			}
			MRT(value.Color, cam, value.Lit, value.Aux, clear: true);
			if (flag7 || flag9)
			{
				value.SceneLight.ResetStencil(value.Color);
			}
			RenderOpaque(value.Color, value.Items);
			value.Color.SetRenderTarget(new RenderTargetIdentifier(value.Lit), BuiltinRenderTextureType.CameraTarget);
			coverageConsolidatedDrawn.Clear();
			foreach (DrawItem item6 in value.Items)
			{
				if (item6.Source.Transparent || IsEyeBlendShader(item6.M.shader))
				{
					continue;
				}
				if (item6.E.SubFoldedInShadow != null && item6.Sub < item6.E.SubFoldedInShadow.Length && item6.E.SubFoldedInShadow[item6.Sub])
				{
					if (!coverageConsolidatedDrawn.Add(item6.E.InstanceId) || item6.E.ConsolidatedShadowSubs == null)
					{
						continue;
					}
					Mesh sharedMesh2 = item6.E.R.sharedMesh;
					int num43 = ((sharedMesh2 != null) ? sharedMesh2.subMeshCount : (-1));
					for (int num44 = 0; num44 < item6.E.ConsolidatedShadowSubs.Length; num44++)
					{
						int num45 = item6.E.ConsolidatedShadowSubs[num44];
						if (num43 < 0 || (num45 < num43 && sharedMesh2.GetIndexCount(num45) != 0))
						{
							value.Color.DrawRenderer(item6.E.R, coverage, num45, 0);
						}
					}
				}
				else
				{
					value.Color.DrawRenderer(item6.E.R, coverage, item6.Sub, 0);
				}
			}
			RenderTexture renderTexture2 = value.Post.OpaquePass(value.Color, cam, worldPost, value.Lit, value.Aux, value.DepthReady);
			MRT(value.Color, cam, renderTexture2, value.Aux, clear: false);
			if (renderTexture2 != value.Lit)
			{
				value.Color.SetViewProjectionMatrices(cam.worldToCameraMatrix, cam.projectionMatrix);
			}
			RenderTransparent(value.Color, value.Items);
			value.Coverage = renderTexture2;
			value.ShadedFrame = Time.frameCount;
			Texture texture4 = ((flag2 && subjectEnvironment5 != null) ? battleColor.ForPreview(live: true) : null);
			bool flag34 = false;
			if (flag3 && cam.allowHDR)
			{
				flag34 = battleColor.UsesTone;
				if (!flag34 && CameraManager.Exist)
				{
					Camera camera3 = CameraManager.Instance.Camera;
					if (camera3 != null && frames.TryGetValue(camera3, out var value4) && value4.Prism != null && value4.Prism.isActiveAndEnabled && value4.Prism.useTonemap)
					{
						flag34 = true;
					}
				}
			}
			bool flag35 = (value.Prism != null && value.Prism.isActiveAndEnabled && value.Prism.useTonemap) || (value.ScopeTonemap != null && value.ScopeTonemap.isActiveAndEnabled) || flag34;
			value.Post.SceneReferred = (flag ? flag35 : (texture4 != null && ((subjectEnvironment5 != null) ? battleColor.UsesTone : memory.Value.displayOwnsTone)));
			Vector2 highlightRange = ((!value.Post.SceneReferred) ? Vector2.zero : ((subjectEnvironment5 != null) ? battleColor.HighlightRange(unscaledTimeAsDouble) : ((memory.Value != null) ? memory.Value.highlightRange : Vector2.zero)));
			value.Post.HostBloom = flag;
			value.Post.ExposureOffsetEv = BattleLighting.ExposureFor(flag && !DiagUseOriginalShader, raidVision);
			value.Post.Finish(value.Color, cam, worldPost, renderTexture2, renderTexture2, value.Aux, triangle, subjectEnvironment8, flag ? raidScissorRects : null);
			if (flag)
			{
				if (value.BindContour != null)
				{
					bool flag36 = flag17 && flag19;
					value.BindContour(flag36 ? source.Lighting.Contour : null, flag36 ? value.SceneLight.TaggedSurface : null);
				}
				value.WorldSurface.Record(value.Color, cam, value.Post.Output, renderTexture2, highlightRange, raidScissorRects);
				bool flag37 = false;
				for (int num46 = 0; num46 < value.Items.Count; num46++)
				{
					DrawItem drawItem2 = value.Items[num46];
					Material transDepth = drawItem2.Source.TransDepth;
					if (!(transDepth == null))
					{
						if (!flag37)
						{
							value.Color.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);
							value.Color.SetViewport(cam.pixelRect);
							value.Color.SetViewProjectionMatrices(cam.worldToCameraMatrix, cam.projectionMatrix);
							flag37 = true;
						}
						value.Color.DrawRenderer(drawItem2.E.R, transDepth, drawItem2.Sub, 0);
					}
				}
				if (flag7 || flag9)
				{
					value.SceneLight.ResetStencil(value.Color);
				}
				RaidPerfProfiler.RecordNativeFrameStats(visible.Count, value.Items.Count, prepassDraws, num12, raidScissorRects.Count, coveragePct);
			}
			else
			{
				bool flag38 = QualitySettings.activeColorSpace == ColorSpace.Gamma;
				value.UsedCameraColor = texture4 != null;
				if (value.UsedCameraColor)
				{
					value.PreviewGrade.SetTexture("_MainTex", value.Post.Output);
					value.PreviewGrade.SetTexture("_Specularmap", texture4);
					value.PreviewGrade.SetVector("_FinalTint", new Vector4(flag38 ? 1 : 0, 1f, highlightRange.x, highlightRange.y));
					value.Color.SetRenderTarget(value.Post.Graded);
					value.Color.SetViewport(new Rect(0f, 0f, num6, num7));
					value.Color.DrawProcedural(Matrix4x4.identity, value.PreviewGrade, 0, MeshTopology.Triangles, 3);
				}
				value.Compose.SetTexture("_MainTex", value.UsedCameraColor ? value.Post.Graded : value.Post.Output);
				value.Compose.SetTexture("_Specularmap", renderTexture2);
				value.Compose.SetVector("_FinalTint", new Vector4((flag38 && !value.UsedCameraColor) ? 1 : 0, 0f, 0f, 0f));
				PresentToCamera(value.Present, cam, value.Compose, triangle, flag ? cam.pixelWidth : num6, flag ? cam.pixelHeight : num7);
				if (cam.targetTexture != null && coverage != null)
				{
					RecordPortraitWornGearAlphaRestore(value.Present, cam);
				}
				List<SignatureHeldModel> list2 = value.HeldGroup;
				list2?.Clear();
				if (cam.targetTexture != null)
				{
					for (int num47 = 0; num47 < visible.Count; num47++)
					{
						if (!(visible[num47].Rig is OriginalRig portrait)) continue;
						AddHeld(portrait.PerformanceLayer);
						AddHeld(portrait.HeldAppearance);

						void AddHeld(SignatureHeldModel item)
						{
							if (!item || !item.isActiveAndEnabled || (cam.cullingMask & (1 << item.gameObject.layer)) == 0) return;
							if (list2 == null) list2 = value.HeldGroup = new List<SignatureHeldModel>(4);
							if (!list2.Contains(item)) list2.Add(item);
						}
					}
				}
				if (list2 != null && list2.Count != 0)
				{
					try
					{
						if (value.Held == null || !value.Held.Matches(num6, num7, num8))
						{
							value.Held?.Dispose();
							value.Held = new SignatureHeldLayer(num6, num7, num8);
						}
						if (list2.Count == 1)
						{
							value.Held.Record(cam, list2[0], value.Color, value.Present, triangle);
						}
						else
						{
							value.Held.RecordGroup(cam, list2, value.Color, value.Present, triangle);
						}
					}
					catch (Exception ex)
					{
						Plugin.Log.LogWarning("Refit held layer: " + ex.Message);
					}
					finally
					{
						list2.Clear();
					}
				}
				else if (value.Held != null)
				{
					value.Held.Dispose();
					value.Held = null;
				}
			}
			value.Color.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);
			value.Color.SetViewport(cam.pixelRect);
			foreach (Entry item7 in visible)
			{
				for (int num48 = 0; num48 < item7.Support.Length; num48++)
				{
					Material material2 = item7.Support[num48];
					HideAutoPasses(value, material2);
					if (flag && material2 != null && num48 < item7.Source.Length && item7.Source[num48]?.TransDepth != null && material2.renderQueue > 2500 && !value.SavedQueues.ContainsKey(material2))
					{
						value.SavedQueues[material2] = material2.renderQueue;
						material2.renderQueue = 2450;
					}
				}
			}
		}
		catch (Exception ex2)
		{
			failed = true;
			if (value != null)
			{
				if (value.Prepass != null)
				{
					value.Prepass.Clear();
				}
				value.Color.Clear();
				if (value.Present != null)
				{
					value.Present.Clear();
				}
				RestorePasses(value);
			}
			Plugin.Log.LogError("Native character rendering reverted to the compatible EFT path: " + ex2);
			Idle();
		}
		finally
		{
			RaidPerfProfiler.EndNativeBefore(start);
		}
	}

	private bool TryCurrentFrame(Camera cam, out Frame f)
	{
		f = null;
		if (!failed && cam != null && frames.TryGetValue(cam, out f) && f.World && f.ShadedFrame == Time.frameCount && f.Items.Count != 0)
		{
			return f.Coverage != null;
		}
		return false;
	}

	internal bool TryGetRaidLighting(Camera cam, out RaidLightingView view)
	{
		view = default(RaidLightingView);
		if (!TryCurrentFrame(cam, out var f))
		{
			return false;
		}
		CameraIllumination sceneLight = f.SceneLight;
		view = new RaidLightingView(f.ShadedFrame, f.Coverage, (sceneLight != null && sceneLight.HasIncident) ? sceneLight : null);
		return true;
	}

	internal void ProtectSurfaceAO(Camera cam, Material effect, CommandBuffer queue)
	{
		if (!DiagDisableAOProtect && TryCurrentFrame(cam, out var f) && occlusion.Apply(effect, f.Coverage, queue))
		{
			f.AOVisits++;
		}
	}

	private static Light MainLight(bool raid)
	{
		if (!raid)
		{
			return null;
		}
		Light light = ((TODSkyProvider.IsAvailable && TODSkyProvider.Instance != null) ? TODSkyProvider.Instance.LightObject : RenderSettings.sun);
		if (light != null && light.type == LightType.Directional && light.isActiveAndEnabled && light.intensity > 0f)
		{
			return light;
		}
		Light sun = RenderSettings.sun;
		if (sun != null && sun.isActiveAndEnabled && sun.intensity > 0f)
		{
			return sun;
		}
		if (!(light != null) || light.type != LightType.Directional)
		{
			return null;
		}
		return light;
	}

	private SubjectEnvironment LiveSubject(SubjectEnvironment preview)
	{
		if (!RaidWorldReady.IsBattleRaid)
		{
			return null;
		}
		foreach (SubjectEnvironment value in subjects.Values)
		{
			if (!value.IsPortrait && !(value.OwnerPlayer is HideoutPlayer) && value.ProbeRenderer != null && value.Anchor.LightHead != null && ((!string.IsNullOrEmpty(preview.ProfileId) && value.ProfileId == preview.ProfileId) || (preview.IsLocal && value.IsLocal)))
			{
				return value;
			}
		}
		return null;
	}

	private void UpdateSubjectLocalLights(SubjectEnvironment state, Vector3 eye, Light sun, double now, bool isPriority, float distSqr)
	{
		state.LastLocalLightAt = now;
		state.RefreshReceiverMask();
		bool flag = source.Lighting != null && BattleLighting.ResponsiveLights && !CharacterRenderPolicy.SimplifiedLighting;
		state.LocalResponse.Configure(state.LocalLights, flag, flag ? battleColor.LocalWhitePoint : 0f);
		Vector3 shadowCenter = GetShadowCenter(state);
		float radius = (CharacterRenderPolicy.SimplifiedLighting ? 0f : (eye - shadowCenter).magnitude);
		state.LocalResponse.Prepare(state.Anchor, state.OwnerRoot, now, !isPriority && distSqr > 144f);
		if (flag && state.IsLocal && state.OwnerPlayer != null && state.OwnerPlayer.FirstPersonPointOfView)
		{
			PlayerBones playerBones = state.OwnerPlayer.PlayerBones;
			radius = state.LocalResponse.AddHands(shadowCenter, radius, playerBones?.LeftPalm, playerBones?.RightPalm);
		}
		if (flag && !state.IsLocal && distSqr <= 64f && EchelonRuntime.TryGetMember(state.ProfileId, out _))
			radius = state.LocalResponse.AddEscortLegs(state.Anchor, shadowCenter, radius);
		state.LocalLights.SetReceiverBounds(shadowCenter, radius);
		EftSceneBridge.RefreshSceneLightRegistry();
		state.LocalLights.Update(EftSceneBridge.QueryNearbySceneLights(eye), sun, eye, state.ReceiverMask, Time.frameCount, now);
		state.LocalResponse.Update(state.LocalLights, state.Anchor, state.OwnerRoot, state.ReferenceWhite, now);
	}

	private float MeasureVisibleEyeWidth(Camera cam)
	{
		float num = 0f;
		for (int i = 0; i < visible.Count; i++)
		{
			Entry entry = visible[i];
			if (!(entry.LeftEye == null) && !(entry.RightEye == null))
			{
				Vector3 vector = cam.WorldToViewportPoint(entry.LeftEye.position);
				Vector3 vector2 = cam.WorldToViewportPoint(entry.RightEye.position);
				if (vector.z > 0f && vector2.z > 0f)
				{
					num = Mathf.Max(num, Vector2.Distance(vector, vector2));
				}
			}
		}
		return num;
	}

	private int RecordDeferredPrepass(Frame f, Camera cam, bool raid, bool deferred, bool optic, float fovScale, Vector3 camPos, RenderTexture solarMask)
	{
		prepassEntryIds.Clear();
		if (!deferred)
		{
			if (f.Prepass != null)
			{
				f.Prepass.Clear();
			}
			return 0;
		}
		if (f.Prepass == null)
		{
			f.Prepass = new CommandBuffer
			{
				name = "Destroyer 0mm G-Buffer Prepass"
			};
		}
		if (!f.PrepassHooked)
		{
			cam.AddCommandBuffer(CameraEvent.AfterGBuffer, f.Prepass);
			f.PrepassHooked = true;
		}
		f.Prepass.Clear();
		int num = 0;
		if (!raid)
		{
			for (int i = 0; i < visible.Count; i++)
			{
				Entry entry = visible[i];
				Mesh sharedMesh = entry.R.sharedMesh;
				int num2 = ((sharedMesh != null) ? sharedMesh.subMeshCount : (-1));
				if (entry.ConsolidatedShadowSubs != null)
				{
					for (int j = 0; j < entry.ConsolidatedShadowSubs.Length; j++)
					{
						int num3 = entry.ConsolidatedShadowSubs[j];
						if (num2 < 0 || (num3 < num2 && sharedMesh.GetIndexCount(num3) != 0))
						{
							Material consolidatedPrepassDepth = source.GetConsolidatedPrepassDepth(entry.ConsolidatedShadowCullOff[j]);
							if (consolidatedPrepassDepth != null)
							{
								f.Prepass.DrawRenderer(entry.R, consolidatedPrepassDepth, num3, 0);
								num++;
							}
						}
					}
				}
				for (int k = 0; k < entry.Source.Length; k++)
				{
					if ((entry.SubFoldedInShadow == null || !entry.SubFoldedInShadow[k]) && (num2 < 0 || (k < num2 && sharedMesh.GetIndexCount(k) != 0)))
					{
						Material material = entry.Source[k]?.PrepassDepth;
						if (material != null)
						{
							f.Prepass.DrawRenderer(entry.R, material, k, 0);
							num++;
						}
					}
				}
			}
			return num;
		}
		if (solarMask != null)
		{
			EftSceneBridge.RecordSolarMaskDefaultClear(f.Prepass, solarMask);
		}
		if (DiagSkipPrepass)
		{
			if (solarMask != null)
			{
				f.Prepass.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);
				f.Prepass.SetViewport(cam.pixelRect);
			}
			return 0;
		}
		f.Prepass.SetRenderTarget(cam.allowHDR ? DeferredGBufferHdr : DeferredGBufferLdr, BuiltinRenderTextureType.CameraTarget);
		f.Prepass.SetViewport(cam.pixelRect);
		float ldrFill = (cam.allowHDR ? 0f : 1f);
		ICharacterRenderAnchor characterRenderAnchor = null;
		bool flag = false;
		float num4 = 1f / (fovScale * fovScale);
		int num5 = ((!optic && EftSceneBridge.EnemyCrowdLod) ? 60 : int.MaxValue);
		prepassCandidates.Clear();
		for (int l = 0; l < visible.Count; l++)
		{
			Entry entry2 = visible[l];
			SubjectEnvironment state = entry2.State;
			if (state.IsLocal)
			{
				if (!flag || characterRenderAnchor != entry2.Rig)
				{
					CameraIllumination.WriteActorGlobals(f.Prepass, entry2.Rig, ldrFill);
					characterRenderAnchor = entry2.Rig;
					flag = true;
				}
				bool flag2 = false;
				for (int m = 0; m < entry2.Source.Length; m++)
				{
					Material material2 = entry2.Source[m]?.PrepassGBuffer;
					if (material2 != null)
					{
						f.Prepass.DrawRenderer(entry2.R, material2, m, 0);
						num++;
						flag2 = true;
					}
				}
				if (flag2)
				{
					prepassEntryIds.Add(entry2.InstanceId);
				}
			}
			else
			{
				float sqrMagnitude = (GetShadowCenter(state) - camPos).sqrMagnitude;
				float num6 = sqrMagnitude * num4;
				bool flag3 = IsCorpseState(state);
				if (!(num6 > (flag3 ? 250000f : 1000000f)))
				{
					float value = (flag3 ? 1E+12f : 0f) + sqrMagnitude;
					prepassCandidates.Add(new KeyValuePair<Entry, float>(entry2, value));
				}
			}
		}
		if (prepassCandidates.Count > num5)
		{
			prepassCandidates.Sort((KeyValuePair<Entry, float> a, KeyValuePair<Entry, float> b) => a.Value.CompareTo(b.Value));
		}
		int num7 = Mathf.Min(prepassCandidates.Count, num5);
		for (int num8 = 0; num8 < num7; num8++)
		{
			Entry key = prepassCandidates[num8].Key;
			if (!flag || characterRenderAnchor != key.Rig)
			{
				CameraIllumination.WriteActorGlobals(f.Prepass, key.Rig, ldrFill);
				characterRenderAnchor = key.Rig;
				flag = true;
			}
			bool flag4 = false;
			for (int num9 = 0; num9 < key.Source.Length; num9++)
			{
				Material material3 = key.Source[num9]?.PrepassGBuffer;
				if (material3 != null)
				{
					f.Prepass.DrawRenderer(key.R, material3, num9, 0);
					num++;
					flag4 = true;
				}
			}
			if (flag4)
			{
				prepassEntryIds.Add(key.InstanceId);
			}
		}
		f.Prepass.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);
		f.Prepass.SetViewport(cam.pixelRect);
		return num;
	}

	private void RefreshWorld(SubjectEnvironment state, EnvironmentSample env, Light sun, double now, Vector3 camPos, SubjectEnvironment primaryActor, float fovScale = 1f, CommandBuffer asyncCubeCb = null, bool hasScreenSunMask = false)
	{
		if (botRefreshFrame != Time.frameCount)
		{
			botRefreshFrame = Time.frameCount;
			botRefreshesThisFrame = 0;
			activeDonors.Clear();
		}
		if (state.WorldFrame == Time.frameCount)
		{
			return;
		}
		state.WorldFrame = Time.frameCount;
		Vector3 position = state.Anchor.LightHead.position;
		float sqrMagnitude = (GetShadowCenter(state) - camPos).sqrMagnitude;
		float num = sqrMagnitude / (fovScale * fovScale);
		Player ownerPlayer = state.OwnerPlayer;
		if (ownerPlayer != null)
		{
			env.Interior = ((ownerPlayer.Environment == EnvironmentType.Indoor) ? 1 : 0);
		}
		bool flag = state.IsLocal || state == primaryActor;
		bool escort = !state.IsLocal && EchelonRuntime.TryGetMember(state.ProfileId, out _);
		if (!flag)
		{
			float num2 = ((sqrMagnitude > 225f) ? 0.36f : 0.09f);
			if (state.WorldInitialized && state.NextWorldRefresh > 0.0 && now < state.NextWorldRefresh && (position - state.LastRefreshHead).sqrMagnitude < num2)
			{
				if ((num <= 6400f && now - state.LastLocalLightAt >= 0.032) || (num <= 22500f && now - state.LastLocalLightAt >= 0.3))
				{
					UpdateSubjectLocalLights(state, position, sun, now, isPriority: false, sqrMagnitude);
				}
				activeDonors.Add(state);
				return;
			}
			if (!escort && visible.Count > 6 && sqrMagnitude > 81f)
			{
				for (int i = 0; i < activeDonors.Count; i++)
				{
					SubjectEnvironment subjectEnvironment = activeDonors[i];
					if (subjectEnvironment.WorldInitialized && now - subjectEnvironment.LastActualRefreshAt < 0.22 && Mathf.Abs(subjectEnvironment.LastInterior - env.Interior) < 0.5f && (subjectEnvironment.LastRefreshHead - position).sqrMagnitude <= 25f)
					{
						state.CopyLightingFrom(subjectEnvironment);
                    state.LastSunBlendAt = now;
						if (num <= 6400f || (!state.WorldInitialized && num <= 22500f) || (num <= 22500f && now - state.LastLocalLightAt >= 0.3))
						{
							UpdateSubjectLocalLights(state, position, sun, now, isPriority: false, sqrMagnitude);
						}
						state.LastRefreshHead = position;
						state.LastInterior = env.Interior;
						state.WorldInitialized = true;
						state.NextWorldRefresh = now + 0.2;
						return;
					}
				}
			}
			if (botRefreshesThisFrame >= 3)
			{
				if (!state.WorldInitialized)
				{
					SubjectEnvironment subjectEnvironment2 = null;
					float num3 = float.PositiveInfinity;
					if (primaryActor != null && primaryActor.WorldInitialized && Mathf.Abs(primaryActor.LastInterior - env.Interior) < 0.5f)
					{
						subjectEnvironment2 = primaryActor;
						num3 = (primaryActor.LastRefreshHead - position).sqrMagnitude;
					}
					for (int j = 0; j < activeDonors.Count; j++)
					{
						SubjectEnvironment subjectEnvironment3 = activeDonors[j];
						if (subjectEnvironment3.WorldInitialized && !(Mathf.Abs(subjectEnvironment3.LastInterior - env.Interior) >= 0.5f))
						{
							float sqrMagnitude2 = (subjectEnvironment3.LastRefreshHead - position).sqrMagnitude;
							if (sqrMagnitude2 < num3)
							{
								num3 = sqrMagnitude2;
								subjectEnvironment2 = subjectEnvironment3;
							}
						}
					}
					if (subjectEnvironment2 != null)
					{
						state.CopyLightingFrom(subjectEnvironment2);
                    state.LastSunBlendAt = now;
					}
					else
					{
						state.InitializeColdStartFast(env, sun, now, source.StudioCube);
					}
					state.NextWorldRefresh = 0.0;
				}
				if ((num <= 6400f && now - state.LastLocalLightAt >= 0.032) || (!state.WorldInitialized && num <= 22500f))
				{
					UpdateSubjectLocalLights(state, position, sun, now, isPriority: false, sqrMagnitude);
				}
				return;
			}
			botRefreshesThisFrame++;
		}
		state.LastRefreshHead = position;
		double num4 = ((visible.Count > 24) ? 0.05 : 0.0);
		state.NextWorldRefresh = now + ((sqrMagnitude <= 144f) ? 0.045 : ((sqrMagnitude <= 400f) ? 0.11 : 0.18)) + num4;
		UpdateSubjectLocalLights(state, position, sun, now, flag, sqrMagnitude);
		float num5 = SkyVisibility(state, sqrMagnitude);
		bool shareReflection = false;
		Texture sharedReflection = null;
		Vector4 sharedDecode = default(Vector4);
		if (!flag && !escort)
		{
			SubjectEnvironment subjectEnvironment4 = null;
			if (primaryActor != null && primaryActor.Reflection != null && Mathf.Abs(primaryActor.LastInterior - env.Interior) < 0.5f && (GetShadowCenter(primaryActor) - GetShadowCenter(state)).sqrMagnitude <= 100f && Mathf.Abs(primaryActor.Sky - num5) <= 0.2f)
			{
				subjectEnvironment4 = primaryActor;
			}
			else
			{
				for (int k = 0; k < activeDonors.Count; k++)
				{
					SubjectEnvironment subjectEnvironment5 = activeDonors[k];
					if (subjectEnvironment5.Reflection != null && Mathf.Abs(subjectEnvironment5.LastInterior - env.Interior) < 0.5f && (GetShadowCenter(subjectEnvironment5) - GetShadowCenter(state)).sqrMagnitude <= 100f && Mathf.Abs(subjectEnvironment5.Sky - num5) <= 0.2f)
					{
						subjectEnvironment4 = subjectEnvironment5;
						break;
					}
				}
			}
			if (subjectEnvironment4 != null)
			{
				shareReflection = true;
				sharedReflection = subjectEnvironment4.Reflection;
				sharedDecode = subjectEnvironment4.ReflectionDecode;
			}
		}
		int maxCubeSize = ((flag && !escort) ? 128 : 64);
		state.Update(env, num5, state.ProbeRenderer, sun, Time.frameCount, now, map: true, null, shareReflection, sharedReflection, sharedDecode, asyncCubeCb, maxCubeSize);
		bool flag2 = (state == primaryActor || state.IsLocal) && sqrMagnitude <= 100f;
		if (!CharacterRenderPolicy.SimplifiedLighting && flag2 && state.Aperture == null)
		{
			state.Aperture = new SunAperture();
		}
		if (CharacterRenderPolicy.SimplifiedLighting && state.Aperture != null)
		{
			state.Aperture.Dispose();
			state.Aperture = null;
		}
		bool flag3 = num5 <= 0.03f && state.SunVisibility <= 0.01f && state.Aperture != null && state.Aperture.Texture != null && now - state.LastApertureIndoorCheck < 1.5;
		if (!CharacterRenderPolicy.SimplifiedLighting && flag2 && !flag3 && state.MainColor.maxColorComponent > 0.0001f && sun != null)
		{
			state.LastApertureIndoorCheck = now;
			state.Aperture.Update(GetShadowCenter(state), state.ShadowRadius, sun, state.Direction, state.OwnerRoot, now, hasScreenSunMask);
		}
		else if (state.Aperture != null)
		{
			state.Aperture.CompletePendingDiscard();
		}
		if (now >= (double)state.NextSunQuery || (position - state.SunQueryPoint).sqrMagnitude > 0.09f || Vector3.Dot(state.Direction, state.SunQueryDir) < 0.997f)
		{
			state.NextSunQuery = (float)now + 0.16f;
			state.SunQueryPoint = position;
			state.SunQueryDir = state.Direction;
			if (sun == null || !sun.isActiveAndEnabled)
			{
				state.SunVisibility = 1f;
			}
			else
			{
				Transform ownerRoot = state.OwnerRoot;
				int num6 = 0;
				for (int l = 0; l < 3; l++)
				{
					if (RayClear(Vector3.Lerp(position, GetShadowCenter(state), (float)l * 0.5f), state.Direction, Mathf.Max(15f, QualitySettings.shadowDistance), ownerRoot, sun.cullingMask))
					{
						num6++;
					}
				}
				state.SunVisibility = (float)num6 / 3f;
			}
		}
		double elapsed = state.WorldInitialized && state.LastSunBlendAt > 0.0 && now > state.LastSunBlendAt
            ? now - state.LastSunBlendAt : Time.unscaledDeltaTime;
        state.DirectVisibility = Mathf.Lerp(state.DirectVisibility, state.SunVisibility, SubjectEnvironment.SunResponse(elapsed, 0.15f));
		float num7 = state.MainColor.grayscale * state.DirectVisibility;
		Vector3 vector = state.Direction * num7;
		float num8 = num7;
		for (int m = 0; m < 4; m++)
		{
			LocalLightSet.Slot slot = state.LocalLights[m];
			Light light = slot.Source;
			if (!(light == null) && !state.LocalResponse.DiffuseOnly[m] && !(slot.Weight <= 0f))
			{
				float num9 = ((Color)slot.Color).grayscale * slot.Weight * state.LocalResponse.Contribution(m) * LocalLightSet.Falloff(light, position);
				Vector3 vector2 = ((light.type == LightType.Directional) ? (-light.transform.forward) : (light.transform.position - position).normalized);
				vector += vector2 * num9;
				num8 += num9;
			}
		}
		float num10 = Mathf.Max(0f, 0.2126f * state.SH[0, 0] + 0.7152f * state.SH[1, 0] + 0.0722f * state.SH[2, 0]);
		Vector3 b = vector / Mathf.Max(0.0001f, num8 + num10);
		state.CastVector = Vector3.Lerp(state.CastVector, b, SubjectEnvironment.SunResponse(elapsed, 0.1f));
		state.WorldInitialized = true;
		state.LastSunBlendAt = state.LastActualRefreshAt = now;
		state.LastInterior = env.Interior;
		activeDonors.Add(state);
	}

	private bool RayClear(Vector3 p, Vector3 ray, float distance, Transform self, int layers)
	{
		int num = Physics.RaycastNonAlloc(p, ray, skyHits, distance, layers, QueryTriggerInteraction.Ignore);
		for (int i = 0; i < num; i++)
		{
			Transform transform = skyHits[i].transform;
			if (!SunAperture.TransmitsCollider(skyHits[i].collider) && transform != null && (self == null || !transform.IsChildOf(self)))
			{
				return false;
			}
		}
		return true;
	}

	private int ComputeLocalLightsHash(int count, bool exact)
	{
		if (count <= 0)
		{
			return 0;
		}
		int num = count;
		for (int i = 0; i < count; i++)
		{
			Vector4 vector = lightsPos[i];
			Vector4 vector2 = lightsCol[i];
			Vector4 vector3 = lightsAtt[i];
			Vector4 vector4 = lightsDir[i];
			if (exact && chosen[i] != null && chosen[i].type == LightType.Spot)
			{
				num = (num * 397) ^ vector.x.GetHashCode();
				num = (num * 397) ^ vector.y.GetHashCode();
				num = (num * 397) ^ vector.z.GetHashCode();
				num = (num * 397) ^ vector4.x.GetHashCode();
				num = (num * 397) ^ vector4.y.GetHashCode();
				num = (num * 397) ^ vector4.z.GetHashCode();
			}
			else
			{
				num = (num * 397) ^ Mathf.RoundToInt(vector4.x * 100f);
				num = (num * 397) ^ Mathf.RoundToInt(vector4.y * 100f);
				num = (num * 397) ^ Mathf.RoundToInt(vector4.z * 100f);
				num = (num * 397) ^ Mathf.RoundToInt(vector.x * 100f);
				num = (num * 397) ^ Mathf.RoundToInt(vector.y * 100f);
				num = (num * 397) ^ Mathf.RoundToInt(vector.z * 100f);
			}
			num = (num * 397) ^ Mathf.RoundToInt(vector2.x * 1000f);
			num = (num * 397) ^ Mathf.RoundToInt(vector2.y * 1000f);
			num = (num * 397) ^ Mathf.RoundToInt(vector2.z * 1000f);
			num = (num * 397) ^ Mathf.RoundToInt(vector3.x * 1000f);
			num = (num * 397) ^ Mathf.RoundToInt(vector3.y * 1000f);
			num = (num * 397) ^ vector3.z.GetHashCode();
			num = (num * 397) ^ vector3.w.GetHashCode();
			num = (num * 397) ^ lightsDir[4 + i].GetHashCode();
			num = (num * 397) ^ lightsDir[8 + i].GetHashCode();
		}
		return num;
	}

	private static void AddOrMergeRect(List<Rect> rects, Rect r, float padOverlap)
	{
		if (r.width <= 0f || r.height <= 0f)
		{
			return;
		}
		for (int i = 0; i < rects.Count; i++)
		{
			Rect rect = rects[i];
			if (r.xMax + padOverlap >= rect.xMin && rect.xMax + padOverlap >= r.xMin && r.yMax + padOverlap >= rect.yMin && rect.yMax + padOverlap >= r.yMin)
			{
				float num = Mathf.Min(rect.xMin, r.xMin);
				float num2 = Mathf.Min(rect.yMin, r.yMin);
				float num3 = Mathf.Max(rect.xMax, r.xMax);
				float num4 = Mathf.Max(rect.yMax, r.yMax);
				rects.RemoveAt(i);
				AddOrMergeRect(rects, new Rect(num, num2, num3 - num, num4 - num2), padOverlap);
				return;
			}
		}
		rects.Add(r);
	}

	private void ComputeActorScissorRects(Camera cam, List<Entry> vis, int w, int h, List<Rect> outRects, out float coveragePct)
	{
		outRects.Clear();
		coveragePct = 100f;
		if (vis == null || vis.Count == 0 || w < 64 || h < 64)
		{
			return;
		}
		Matrix4x4 worldToCameraMatrix = cam.worldToCameraMatrix;
		Matrix4x4 projM = cam.projectionMatrix;
		float num = Mathf.Max(0.01f, cam.nearClipPlane + 0.02f);
		for (int i = 0; i < vis.Count; i++)
		{
			SkinnedMeshRenderer r = vis[i].R;
			if (r == null)
			{
				continue;
			}
			Bounds bounds = r.bounds;
			Vector3 center = bounds.center;
			Vector3 vector = bounds.extents;
			if (vector.sqrMagnitude < 1E-06f)
			{
				vector = new Vector3(0.5f, 0.9f, 0.5f);
			}
			bool flag = false;
			for (int j = 0; j < 8; j++)
			{
				Vector3 point = new Vector3(center.x + (((j & 1) != 0) ? vector.x : (0f - vector.x)), center.y + (((j & 2) != 0) ? vector.y : (0f - vector.y)), center.z + (((j & 4) != 0) ? vector.z : (0f - vector.z)));
				Vector3 vector2 = worldToCameraMatrix.MultiplyPoint3x4(point);
				scissorViewCorners[j] = vector2;
				float num2 = 0f - vector2.z;
				scissorCornerDepths[j] = num2;
				if (num2 > num)
				{
					flag = true;
				}
			}
			if (!flag)
			{
				continue;
			}
			float minX = w;
			float minY = h;
			float maxX = 0f;
			float maxY = 0f;
			bool hasProjected = false;
			for (int k = 0; k < 8; k++)
			{
				if (scissorCornerDepths[k] > num)
				{
					ProjectViewPoint(scissorViewCorners[k]);
				}
			}
			for (int l = 0; l < 12; l++)
			{
				int num3 = BoxEdgeA[l];
				int num4 = BoxEdgeB[l];
				float num5 = scissorCornerDepths[num3];
				float num6 = scissorCornerDepths[num4];
				if (num5 > num != num6 > num)
				{
					float t = (num5 - num) / (num5 - num6);
					ProjectViewPoint(Vector3.LerpUnclamped(scissorViewCorners[num3], scissorViewCorners[num4], t));
				}
			}
			if (hasProjected)
			{
				int num7 = Mathf.Clamp(Mathf.FloorToInt(minX - 40f), 0, w);
				int num8 = Mathf.Clamp(Mathf.CeilToInt(maxX + 40f), 0, w);
				int num9 = Mathf.Clamp(Mathf.FloorToInt(minY - 40f), 0, h);
				int num10 = Mathf.Clamp(Mathf.CeilToInt(maxY + 40f), 0, h);
				if (num8 > num7 && num10 > num9)
				{
					AddOrMergeRect(outRects, new Rect(num7, num9, num8 - num7, num10 - num9), 16f);
					AddOrMergeRect(outRects, new Rect(num7, h - num10, num8 - num7, num10 - num9), 16f);
				}
			}
			void ProjectViewPoint(Vector3 v)
			{
				Vector4 vector3 = projM * new Vector4(v.x, v.y, v.z, 1f);
				if (!(Mathf.Abs(vector3.w) < 1E-05f))
				{
					float num25 = 1f / vector3.w;
					float num26 = (vector3.x * num25 * 0.5f + 0.5f) * (float)w;
					float num27 = (vector3.y * num25 * 0.5f + 0.5f) * (float)h;
					if (num26 < minX)
					{
						minX = num26;
					}
					if (num26 > maxX)
					{
						maxX = num26;
					}
					if (num27 < minY)
					{
						minY = num27;
					}
					if (num27 > maxY)
					{
						maxY = num27;
					}
					hasProjected = true;
				}
			}
		}
		while (outRects.Count > 6)
		{
			int index = 0;
			int index2 = 1;
			float num11 = float.PositiveInfinity;
			for (int m = 0; m < outRects.Count; m++)
			{
				Rect rect = outRects[m];
				float num12 = rect.width * rect.height;
				for (int n = m + 1; n < outRects.Count; n++)
				{
					Rect rect2 = outRects[n];
					float num13 = Mathf.Min(rect.xMin, rect2.xMin);
					float num14 = Mathf.Min(rect.yMin, rect2.yMin);
					float num15 = Mathf.Max(rect.xMax, rect2.xMax);
					float num16 = Mathf.Max(rect.yMax, rect2.yMax);
					float num17 = (num15 - num13) * (num16 - num14) - num12 - rect2.width * rect2.height;
					if (num17 < num11)
					{
						num11 = num17;
						index = m;
						index2 = n;
					}
				}
			}
			Rect rect3 = outRects[index];
			Rect rect4 = outRects[index2];
			float num18 = Mathf.Min(rect3.xMin, rect4.xMin);
			float num19 = Mathf.Min(rect3.yMin, rect4.yMin);
			float num20 = Mathf.Max(rect3.xMax, rect4.xMax);
			float num21 = Mathf.Max(rect3.yMax, rect4.yMax);
			outRects.RemoveAt(index2);
			outRects.RemoveAt(index);
			AddOrMergeRect(outRects, new Rect(num18, num19, num20 - num18, num21 - num19), 0f);
		}
		float num22 = 0f;
		for (int num23 = 0; num23 < outRects.Count; num23++)
		{
			num22 += outRects[num23].width * outRects[num23].height;
		}
		float num24 = (float)w * (float)h;
		if (outRects.Count == 0 || num22 >= 0.78f * num24)
		{
			outRects.Clear();
			coveragePct = 100f;
		}
		else
		{
			coveragePct = 100f * num22 / num24;
		}
	}

	private int Nearby(Entry entry, SubjectEnvironment actor, Quaternion turn, bool portrait, bool live)
	{
		actor.ActiveEyeSparkle = 0f;
		if (portrait && !live)
		{
			return 0;
		}
		int num = 0;
		RaidLightSample value = memory.Value;
		Quaternion quaternion = ((portrait && !live) ? RaidLightMemory.Basis(entry.Rig) : Quaternion.identity);
		for (int i = 0; i < 4; i++)
		{
			lightsDir[4 + i] = (lightsDir[8 + i] = Vector4.zero);
			chosen[i] = null;
			lightsCol[i] = (lightsPos[i] = (lightsDir[i] = Vector4.zero));
			lightsAtt[i] = new Vector4(0f, 1f, 0f, 1f);
			if (!live)
			{
				if (value == null || value.color[i].sqrMagnitude <= 1E-06f)
				{
					continue;
				}
				Vector4 vector = value.position[i];
				Vector3 vector2 = quaternion * vector + ((vector.w == 0f) ? Vector3.zero : entry.Rig.ShadowCenter);
				lightsPos[i] = new Vector4(vector2.x, vector2.y, vector2.z, vector.w);
				lightsCol[i] = value.color[i];
				lightsAtt[i] = value.attenuation[i];
				lightsDir[i] = quaternion * value.spotDirection[i];
			}
			else
			{
				LocalLightSet.Slot slot = actor.LocalLights[i];
				if (slot.Weight <= 0f || actor.LocalResponse.DiffuseOnly[i] || actor.LocalResponse.Visible[i] <= 1E-05f)
				{
					continue;
				}
				int num2 = (portrait ? actor.ProbeRenderer.gameObject.layer : entry.R.gameObject.layer);
				if (slot.Source != null && (slot.Source.cullingMask & (1 << num2)) == 0)
				{
					continue;
				}
				chosen[i] = slot.Source;
				Vector4 position = slot.Position;
				Vector3 vector3 = position;
				if (portrait)
				{
					vector3 = ((position.w == 0f) ? (turn * vector3) : (entry.Rig.ShadowCenter + turn * (vector3 - GetShadowCenter(actor))));
				}
				float num3 = actor.LocalResponse.Contribution(i);
				lightsPos[i] = new Vector4(vector3.x, vector3.y, vector3.z, position.w);
				lightsCol[i] = slot.Color * (slot.Weight * num3);
				lightsAtt[i] = slot.Attenuation;
				lightsAtt[i].y = actor.LocalResponse.Shoulder[i];
				lightsDir[i] = turn * slot.Direction;
				if (actor.Cookies.Set(i, slot.Source))
				{
					float num4 = 0.5f / Mathf.Max(0.0001f, Mathf.Tan(slot.Source.spotAngle * 0.5f * (MathF.PI / 180f)));
					Vector3 vector4 = turn * slot.Source.transform.right * num4;
					Vector3 vector5 = turn * slot.Source.transform.up * num4;
					lightsDir[4 + i] = new Vector4(vector4.x, vector4.y, vector4.z, 1f);
					lightsDir[8 + i] = new Vector4(vector5.x, vector5.y, vector5.z, 0f);
				}
			}
			num = i + 1;
		}
		if (live && !portrait && WeaponFireTracker.TrySampleMuzzleFlash(actor.Anchor.LightHead.position, out var lightPos, out var linearColor, out var range, out var eyeSparkle))
		{
			actor.ActiveEyeSparkle = eyeSparkle;
			int num5 = -1;
			for (int j = 0; j < 4; j++)
			{
				if (lightsCol[j].sqrMagnitude <= 1E-05f)
				{
					num5 = j;
					break;
				}
			}
			if (num5 < 0)
			{
				float num6 = linearColor.r * linearColor.r + linearColor.g * linearColor.g + linearColor.b * linearColor.b;
				for (int k = 0; k < 4; k++)
				{
					float sqrMagnitude = lightsCol[k].sqrMagnitude;
					if (sqrMagnitude < num6)
					{
						num6 = sqrMagnitude;
						num5 = k;
					}
				}
			}
			if (num5 >= 0)
			{
				chosen[num5] = null;
				lightsPos[num5] = new Vector4(lightPos.x, lightPos.y, lightPos.z, 1f);
				lightsCol[num5] = new Vector4(linearColor.r, linearColor.g, linearColor.b, 1f);
				lightsAtt[num5] = new Vector4(1f / Mathf.Max(0.25f, range * range), 0.35f, 0f, 1f);
				lightsDir[num5] = new Vector4(0f, 0f, 1f, 0f);
				lightsDir[4 + num5] = (lightsDir[8 + num5] = Vector4.zero);
				if (num5 + 1 > num)
				{
					num = num5 + 1;
				}
			}
		}
		return num;
	}

	private static Vector3[] BuildSkyDirections(int count)
	{
		Vector3[] array = new Vector3[count];
		array[0] = Vector3.up;
		for (int i = 1; i < array.Length; i++)
		{
			float num = ((float)i - 0.5f) / (float)(array.Length - 1);
			float num2 = Mathf.Sqrt(1f - num * num);
			float f = (float)i * 2.3999631f;
			array[i] = new Vector3(Mathf.Cos(f) * num2, num, Mathf.Sin(f) * num2);
		}
		return array;
	}

	private float SkyVisibility(SubjectEnvironment state, float distSqr)
	{
		Vector3 position = state.Anchor.LightHead.position;
		if (Time.unscaledTime < state.NextSkyQuery && (position - state.SkyPosition).sqrMagnitude < 0.16f)
		{
			return state.SkyOpenness;
		}
		Transform ownerRoot = state.OwnerRoot;
		int skyBlockerMask = SunAperture.GetSkyBlockerMask();
		int num;
		Vector3[] array;
		if (!state.IsLocal && !EchelonRuntime.TryGetMember(state.ProfileId, out _))
		{
			num = ((distSqr > 625f) ? 1 : 0);
			if (num != 0)
			{
				array = SkyDirectionsFar;
				goto IL_0070;
			}
		}
		else
		{
			num = 0;
		}
		array = SkyDirections;
		goto IL_0070;
		IL_0070:
		Vector3[] array2 = array;
		float num2 = ((num != 0) ? 0.5f : 0.3f);
		if (CharacterRenderPolicy.SimplifiedLighting)
		{
			bool flag = false;
			for (int i = 0; i < array2.Length; i++)
			{
				if (RayClear(position, array2[i], 1000f, ownerRoot, skyBlockerMask))
				{
					flag = true;
					break;
				}
			}
			state.SkyPosition = position;
			state.NextSkyQuery = Time.unscaledTime + num2;
			return state.SkyOpenness = (flag ? 1 : 0);
		}
		int num3 = 0;
		float maxDistance = Mathf.Clamp(QualitySettings.shadowDistance, 35f, 90f);
		for (int j = 0; j < array2.Length; j++)
		{
			int num4 = Physics.RaycastNonAlloc(position, array2[j], skyHits, maxDistance, skyBlockerMask, QueryTriggerInteraction.Ignore);
			RaidPerfProfiler.AddSkyRays(1);
			bool flag2 = false;
			for (int k = 0; k < num4; k++)
			{
				if (!SunAperture.TransmitsCollider(skyHits[k].collider))
				{
					Transform transform = skyHits[k].transform;
					if (transform != null && (ownerRoot == null || !transform.IsChildOf(ownerRoot)))
					{
						flag2 = true;
						break;
					}
				}
			}
			if (!flag2)
			{
				num3++;
			}
		}
		state.SkyPosition = position;
		state.NextSkyQuery = Time.unscaledTime + num2;
		return state.SkyOpenness = (float)num3 / (float)array2.Length;
	}

	private static void MRT(CommandBuffer cb, Camera cam, RenderTexture color, RenderTexture auxiliary, bool clear)
	{
		if (auxiliary != null)
		{
			mrtPair[0] = new RenderTargetIdentifier(color);
			mrtPair[1] = new RenderTargetIdentifier(auxiliary);
			cb.SetRenderTarget(mrtPair, BuiltinRenderTextureType.CameraTarget);
		}
		else
		{
			cb.SetRenderTarget(new RenderTargetIdentifier(color), BuiltinRenderTextureType.CameraTarget);
		}
		cb.SetViewport(cam.pixelRect);
		if (clear)
		{
			cb.ClearRenderTarget(clearDepth: false, clearColor: true, Color.clear);
		}
	}

	private static void PresentToCamera(CommandBuffer cb, Camera cam, Material m, Mesh mesh, int w, int h)
	{
		cb.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);
		cb.SetViewport(new Rect(0f, 0f, w, h));
		cb.DrawMesh(mesh, Matrix4x4.identity, m, 0, 0);
		cb.SetViewport(cam.pixelRect);
	}

	private Vector4 StrandLampScale(SubjectEnvironment actor, Vector3 camera, int count)
	{
		Vector4 one = Vector4.one;
		Transform lightHead = actor.Anchor.LightHead;
		if (!lightHead || actor.HighlightSupport >= 0.99999f)
		{
			return one;
		}
		Vector3 position = lightHead.position;
		Vector3 lhs = camera - position;
		if (lhs.sqrMagnitude < 0.0025f)
		{
			return one;
		}
		lhs.Normalize();
		for (int i = 0; i < count; i++)
		{
			if (!(lightsPos[i].w <= 0f) && !(lightsCol[i].sqrMagnitude < 1E-10f))
			{
				Vector3 vector = (Vector3)lightsPos[i] - position;
				if (!(vector.sqrMagnitude < 0.0001f))
				{
					float value = 0f - Vector3.Dot(lhs, vector.normalized);
					float num = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.015f, 0.79f, value));
					one[i] = 1f - 0.96f * (1f - actor.HighlightSupport) * num;
				}
			}
		}
		return one;
	}

	private void SetLighting(Material m, Vector3 dir, Color color, int count, Vector4[] localColours)
	{
		m.SetVector(MainPosition, new Vector4(dir.x, dir.y, dir.z, 0f));
		m.SetVector(MainColor, color);
		m.SetVector(Threshold, new Vector4(dir.x, dir.y, dir.z, 0f));
		m.SetVector(Count, new Vector4(count, 0f, 0f, 0f));
		if (count != 0)
		{
			m.SetVectorArray(Positions, lightsPos);
			m.SetVectorArray(Colors, localColours);
			m.SetVectorArray(Attenuation, lightsAtt);
			m.SetVectorArray(Directions, lightsDir);
		}
	}

	private DrawData DataFor(Frame f, Entry e)
	{
		int instanceId = e.InstanceId;
		if (f.Data.TryGetValue(instanceId, out var value))
		{
			return value;
		}
		value = new DrawData
		{
			E = e,
			Mats = Array.ConvertAll(e.Source, (NativeLibrary.Surface s) => (s != null) ? new Material((!f.BattleResponse) ? ((f.World && !f.RawSun) ? s.World : s.Material) : ((f.World && !f.RawSun) ? s.BattleScreen : s.Battle)) : null),
			Fragment = new ComputeBuffer(33, 16, ComputeBufferType.Constant)
		};
		if (f.World && Array.Exists(e.Source, (NativeLibrary.Surface s) => s?.NeedsSurfaceDepth ?? false))
		{
			value.SurfaceFragment = new ComputeBuffer(33, 16, ComputeBufferType.Constant);
		}
		value.Draws = new DrawItem[value.Mats.Length];
		value.Meta = new SubmeshMeta[value.Mats.Length];
		for (int num = 0; num < value.Mats.Length; num++)
		{
			Material material = value.Mats[num];
			NativeLibrary.Surface surface = e.Source[num];
			if (!(material == null) && surface != null)
			{
				Material material2 = surface.Material;
				value.Draws[num] = new DrawItem
				{
					E = e,
					Sub = num,
					RenderQueue = material.renderQueue,
					M = material,
					Source = surface
				};
				bool flag = material.HasProperty(MaterialOutlineBias);
				bool flag2 = material.HasProperty(ReflectionIntensityId);
				bool flag3 = surface.IsStrandHair && material.HasProperty(AnisotropyId);
				float num2 = (flag3 ? material.GetFloat(AnisotropyId) : 0f);
				value.Meta[num] = new SubmeshMeta
				{
					HasOutlineBias = flag,
					AuthoredOutlineBias = ((flag && material2.HasProperty(MaterialOutlineBias)) ? material2.GetFloat(MaterialOutlineBias) : 0f),
					HasScreenPix = material.HasProperty(ScreenPixId),
					HasSceneDiffuse = material.HasProperty(SceneDiffuseId),
					FlattenFace = (surface.FaceShadow >= 0 && material2.HasProperty("_UseGIFlatten") && material2.GetFloat("_UseGIFlatten") > 0.5f),
					AuthoredSpecular = ((surface.Glint && material2.HasProperty(SpecularIntensityId)) ? material2.GetFloat(SpecularIntensityId) : 0f),
					HasReflectionIntensity = flag2,
					HasStrandLobe = flag3,
					AuthoredAnisotropy = num2,
					LastAnisotropy = num2,
					LastStrandLampScale = Vector4.one,
					AuthoredReflectionIntensity = ((flag2 && material2.HasProperty(ReflectionIntensityId)) ? material2.GetFloat(ReflectionIntensityId) : (flag2 ? material.GetFloat(ReflectionIntensityId) : 1f)),
					HasLampCookies = material.HasProperty(LampCookiesId),
					HasNativeSun = material.HasProperty(NativeSunId),
					HasSunVolume = material.HasProperty(SunVolumeId),
					LastOutlineBias = float.NaN,
					LastSpecular = float.NaN,
					LastReflection = float.NaN
				};
				material.SetConstantBuffer("Dst08PerFrag", (surface.NeedsSurfaceDepth && value.SurfaceFragment != null) ? value.SurfaceFragment : value.Fragment, 0, 528);
				material.EnableKeyword("_MRT");
				if (f.BattleResponse && (surface.Outline >= 0 || surface.UnderOutline >= 0 || surface.TransOutline >= 0))
				{
					material.SetConstantBuffer("DstOutlineLight", value.Fragment, 0, 528);
				}
				if (!f.World && surface.FaceShadow >= 0 && material2.HasProperty("_BlendTex"))
				{
					material.SetTexture("_BlendTex", material2.GetTexture("_BlendTex"));
				}
				if (f.World && surface.ReceivesScreenShadow)
				{
					material.SetMatrixArray(ShadowMatrices, ScreenReceiverMatrices);
					material.SetVector(ShadowParams, new Vector4(1f, 0f, 0f, 0f));
					material.SetVector(ShadowSize, new Vector4(0.25f, 0.25f, 4f, 4f));
				}
			}
		}
		f.Data.Add(instanceId, value);
		return value;
	}

	private void SetActor(DrawData item, SubjectEnvironment lighting, SphericalHarmonicsL2 sh, float reflection)
	{
		Entry e = item.E;
		SkinnedMeshRenderer r = e.R;
		Vector4[] data = item.Data;
		Matrix4x4 localToWorldMatrix = r.localToWorldMatrix;
		Matrix4x4 worldToLocalMatrix = r.worldToLocalMatrix;
		WriteMatrix(data, 0, localToWorldMatrix);
		WriteMatrix(data, 4, worldToLocalMatrix);
		data[9] = new Vector4(0f, 0f, 0f, (!(localToWorldMatrix.determinant < 0f)) ? 1 : (-1));
		data[10] = new Vector4(0f, 4f, 1f, 0f);
		data[11] = new Vector4(0f, 1f, 2f, 3f);
		data[12] = Vector4.zero;
		data[13] = Vector4.one;
		data[15] = (data[16] = new Vector4(1f, 1f, 0f, 0f));
		Texture reflection2 = lighting.Reflection;
		data[14] = lighting.ReflectionDecode;
		data[14].x *= reflection;
		PackSH(data, sh, 1f);
		SetBuffers(item, e, worldToLocalMatrix, reflection2);
	}

	private static void PackSH(Vector4[] data, SphericalHarmonicsL2 sh, float intensity)
	{
		for (int i = 0; i < 3; i++)
		{
			data[17 + i] = intensity * new Vector4(sh[i, 3], sh[i, 1], sh[i, 2], sh[i, 0] - sh[i, 6]);
			data[20 + i] = intensity * new Vector4(sh[i, 4], sh[i, 5], 3f * sh[i, 6], sh[i, 7]);
		}
		data[23] = new Vector4(sh[0, 8] * intensity, sh[1, 8] * intensity, sh[2, 8] * intensity, 1f);
	}

	private static void WriteMatrix(Vector4[] data, int start, Matrix4x4 m)
	{
		for (int i = 0; i < 4; i++)
		{
			data[start + i] = m.GetColumn(i);
		}
	}

	private static void SetBuffers(DrawData d, Entry e, Matrix4x4 inverse, Texture cube)
	{
		if (e.Slot == 2)
		{
			Vector3 vector = e.Rig.Direction(Vector3.forward);
			Vector3 vector2 = e.Rig.Direction(Vector3.up);
			if (Vector3.Cross(vector, vector2).sqrMagnitude > 1E-05f)
			{
				WriteMatrix(d.Data, 4, Matrix4x4.TRS(e.Rig.LightHead.position, Quaternion.LookRotation(vector, vector2), Vector3.one).inverse);
			}
		}
		d.Fragment.SetData(d.Data);
		if (d.SurfaceFragment != null)
		{
			Vector4 vector3 = d.Data[28];
			d.Data[28].z = 0f;
			if (d.Data[32].z > 0f)
			{
				d.Data[28].x = 0f;
				d.Data[28].w = 1f;
			}
			else if (d.Data[32].x > 0f && vector3.z > 0f)
			{
				d.Data[28].z = 1f;
			}
			d.SurfaceFragment.SetData(d.Data);
			d.Data[28] = vector3;
		}
		WriteMatrix(d.Data, 4, inverse);
		if ((object)d.BoundCube == cube)
		{
			return;
		}
		d.BoundCube = cube;
		for (int i = 0; i < d.Mats.Length; i++)
		{
			if (d.Mats[i] != null)
			{
				d.Mats[i].SetTexture(Cube, cube);
			}
		}
	}

	private static void RenderOpaque(CommandBuffer cb, List<DrawItem> items)
	{
		foreach (DrawItem item in items)
		{
			if (item.Source.Under >= 0)
			{
				cb.DrawRenderer(item.E.R, item.M, item.Sub, item.Source.Under);
			}
		}
		foreach (DrawItem item2 in items)
		{
			if (!item2.SkipOutline && item2.Source.UnderOutline >= 0)
			{
				cb.DrawRenderer(item2.E.R, item2.M, item2.Sub, item2.Source.UnderOutline);
			}
		}
		foreach (DrawItem item3 in items)
		{
			if (item3.Source.Base >= 0)
			{
				cb.DrawRenderer(item3.E.R, item3.M, item3.Sub, item3.Source.Base);
			}
		}
		foreach (DrawItem item4 in items)
		{
			if (!item4.SkipSecondaryPasses && item4.Source.HairShadow >= 0)
			{
				cb.DrawRenderer(item4.E.R, item4.M, item4.Sub, item4.Source.HairShadow);
			}
		}
		foreach (DrawItem item5 in items)
		{
			if (!item5.SkipSecondaryPasses)
			{
				NativeLibrary.Surface surface = item5.Source;
				int num = ((surface.HairBattle >= 0) ? surface.HairBattle : ((surface.FaceShadow >= 0) ? surface.FaceShadow : ((surface.FaceSign >= 0) ? surface.FaceSign : surface.Fringe)));
				if (num >= 0)
				{
					cb.DrawRenderer(item5.E.R, item5.M, item5.Sub, num);
				}
			}
		}
		foreach (DrawItem item6 in items)
		{
			if (!item6.SkipOutline && item6.Source.Outline >= 0)
			{
				cb.DrawRenderer(item6.E.R, item6.M, item6.Sub, item6.Source.Outline);
			}
		}
	}

	private void ExcludeCharacterCasters(bool hide)
	{
		if (hide)
		{
			hiddenCasters.Clear();
			{
				foreach (Entry value in entries.Values)
				{
					if (value.R != null && !value.State.IsPortrait && !value.R.forceRenderingOff)
					{
						var shadow = value.Slot == 1 && value.State.IsLocal ? DestroyerAppearance.WorldLegCaster(value.R) : value.R;
                    if (shadow != value.R && !shadow.forceRenderingOff)
                    {
                        hiddenCasters.Add(shadow);
                        shadow.forceRenderingOff = true;
                    }
                    hiddenCasters.Add(value.R);
						value.R.forceRenderingOff = true;
					}
				}
				return;
			}
		}
		foreach (Renderer hiddenCaster in hiddenCasters)
		{
			if (hiddenCaster != null)
			{
				hiddenCaster.forceRenderingOff = false;
			}
		}
		hiddenCasters.Clear();
	}

	private void RecordNativeCasters(CommandBuffer cb, Vector3 lightDirection, int slot)
	{
		if (castingSubject == null || !subjectEntries.TryGetValue(castingSubject, out var value))
		{
			return;
		}
		for (int i = 0; i < value.Count; i++)
		{
			Entry entry = value[i];
			var caster = entry.Slot == 1 && entry.State.IsLocal ? DestroyerAppearance.WorldLegCaster(entry.R) : entry.R;
            if (!entry.R || !entry.R.enabled || entry.R.forceRenderingOff || !caster || !caster.enabled || caster.forceRenderingOff || !caster.gameObject.activeInHierarchy || caster.shadowCastingMode == ShadowCastingMode.Off)
			{
				continue;
			}
			Mesh sharedMesh = entry.R.sharedMesh;
			int num = ((sharedMesh != null) ? sharedMesh.subMeshCount : (-1));
			if (entry.ConsolidatedShadowSubs != null)
			{
				for (int j = 0; j < entry.ConsolidatedShadowSubs.Length; j++)
				{
					int num2 = entry.ConsolidatedShadowSubs[j];
					if (num < 0 || (num2 < num && sharedMesh.GetIndexCount(num2) != 0))
					{
						Material supportShadowMat = (((uint)num2 < (uint)entry.Support.Length) ? entry.Support[num2] : null);
						int passIndex;
						Material consolidatedNativeCaster = source.GetConsolidatedNativeCaster(supportShadowMat, slot, entry.ConsolidatedShadowCullOff[j], out passIndex);
						if (consolidatedNativeCaster != null && passIndex >= 0)
						{
							consolidatedNativeCaster.SetVector("_LightDirection", lightDirection);
							cb.DrawRenderer(caster, consolidatedNativeCaster, num2, passIndex);
						}
					}
				}
			}
			for (int k = 0; k < entry.Source.Length; k++)
			{
				if ((entry.SubFoldedInShadow == null || !entry.SubFoldedInShadow[k]) && (entry.SubMicroNoShadow == null || !entry.SubMicroNoShadow[k]) && (num < 0 || (k < num && sharedMesh.GetIndexCount(k) != 0)))
				{
					NativeLibrary.Surface surface = entry.Source[k];
					if (surface != null && surface.Caster >= 0)
					{
						Material material = source.Caster(surface, slot);
						material.SetVector("_LightDirection", lightDirection);
						cb.DrawRenderer(caster, material, k, surface.Caster);
					}
				}
			}
		}
	}

	private static void RenderTransparent(CommandBuffer cb, List<DrawItem> items)
	{
		foreach (DrawItem item in items)
		{
			if (item.Source.LiquidBack >= 0)
			{
				cb.DrawRenderer(item.E.R, item.M, item.Sub, item.Source.LiquidBack);
			}
		}
		foreach (DrawItem item2 in items)
		{
			if (item2.Source.Transparent)
			{
				cb.DrawRenderer(item2.E.R, item2.M, item2.Sub, item2.Source.Front);
			}
		}
	}

	private void RecordPortraitWornGearAlphaRestore(CommandBuffer cb, Camera cam)
	{
		portraitRootsScratch.Clear();
		bool flag = false;
		for (int i = 0; i < visible.Count; i++)
		{
			Transform transform = visible[i].State?.OwnerRoot;
			if (transform == null || !portraitRootsScratch.Add(transform))
			{
				continue;
			}
			portraitGearScratch.Clear();
			transform.GetComponentsInChildren(includeInactive: false, portraitGearScratch);
			for (int j = 0; j < portraitGearScratch.Count; j++)
			{
				Renderer renderer = portraitGearScratch[j];
				if (renderer == null || !renderer.enabled || renderer.forceRenderingOff || entries.ContainsKey(renderer.GetInstanceID()) || (cam.cullingMask & (1 << renderer.gameObject.layer)) == 0 || (visible[i].Rig is OriginalRig originalRig &&
					((originalRig.HeldAppearance && renderer.transform.IsChildOf(originalRig.HeldAppearance.transform)) ||
					(originalRig.PerformanceLayer && renderer.transform.IsChildOf(originalRig.PerformanceLayer.transform)))))
				{
					continue;
				}
				portraitMatsScratch.Clear();
				renderer.GetSharedMaterials(portraitMatsScratch);
				if (portraitMatsScratch.Count == 0)
				{
					continue;
				}
				if (!flag)
				{
					cb.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);
					cb.SetViewport(cam.pixelRect);
					cb.SetViewProjectionMatrices(cam.worldToCameraMatrix, cam.projectionMatrix);
					flag = true;
				}
				for (int k = 0; k < portraitMatsScratch.Count; k++)
				{
					if (portraitMatsScratch[k] != null)
					{
						cb.DrawRenderer(renderer, coverage, k, 0);
					}
				}
			}
		}
	}

	private Frame NewFrame(Camera cam, bool world)
	{
		Frame frame = new Frame
		{
			Cam = cam,
			Prism = (world ? cam.GetComponent<PrismEffects>() : null),
			ScopeTonemap = (world ? (cam.GetComponent("Tonemapping") as Behaviour) : null),
			World = world,
			InitialDepth = cam.depthTextureMode,
			Simple = CharacterRenderPolicy.SimplifiedLighting,
			Compose = (world ? null : new Material(source.Composite)),
			PreviewGrade = (world ? null : new Material(source.Host.PreviewComposite)),
			WorldSurface = (world ? new WorldSurfaceComposite(source.Host) : null),
			Post = new SourcePostFrame(source, world: true),
			Shadows = (CharacterRenderPolicy.SimplifiedLighting ? null : new SourceShadowAtlas(source.DepthCopy, triangle)),
			Color = new CommandBuffer
			{
				name = "Destroyer original character shading"
			},
			Present = (world ? null : new CommandBuffer
			{
				name = "Destroyer native portrait grading"
			})
		};
		if (world && source.Lighting != null && (bool)source.Lighting.Contour)
		{
			frame.BindContour = (Action<Shader, RenderTexture>)Delegate.CreateDelegate(typeof(Action<Shader, RenderTexture>), frame.WorldSurface, "BindContour", ignoreCase: false, throwOnBindFailure: false);
		}
		cam.depthTextureMode |= DepthTextureMode.Depth;
		cam.AddCommandBuffer(CameraEvent.AfterForwardOpaque, frame.Color);
		if (frame.Present != null)
		{
			cam.AddCommandBuffer(CameraEvent.AfterImageEffects, frame.Present);
		}
		return frame;
	}

	private static void ReleaseTarget(ref RenderTexture t)
	{
		if (t != null)
		{
			t.Release();
			UnityEngine.Object.Destroy(t);
			t = null;
		}
	}

	private static void EnsureTarget(ref RenderTexture target, int w, int h, int samples, RenderTextureFormat format = RenderTextureFormat.ARGBHalf)
	{
		if (!(target != null) || target.width != w || target.height != h || target.antiAliasing != samples || !target.IsCreated())
		{
			ReleaseTarget(ref target);
			target = new RenderTexture(Mathf.Max(1, w), Mathf.Max(1, h), 0, format, RenderTextureReadWrite.Linear)
			{
				name = "Destroyer linear lighting",
				antiAliasing = samples,
				filterMode = FilterMode.Bilinear,
				wrapMode = TextureWrapMode.Clamp
			};
			if (!target.Create())
			{
				throw new NotSupportedException("Could not allocate the camera-matched native lighting target.");
			}
		}
	}

	private void HideAutoPasses(Frame f, Material m)
	{
		if (m == null || f.Saved.ContainsKey(m) || source.IsConsolidatedShadowMaterial(m, out var _))
		{
			return;
		}
		Shader shader = m.shader;
		if (shader == null)
		{
			return;
		}
		if (!supportPassMaskCache.TryGetValue(shader, out var value))
		{
			value = 0;
			int passCount = m.passCount;
			for (int i = 0; i < passCount; i++)
			{
				string passName = m.GetPassName(i);
				string name = shader.FindPassTagValue(i, LightModeTagId).name;
				for (int j = 0; j < AutoPasses.Length; j++)
				{
					string b = AutoPasses[j];
					if (string.Equals(passName, b, StringComparison.OrdinalIgnoreCase) || string.Equals(name, b, StringComparison.OrdinalIgnoreCase))
					{
						value |= 1 << j;
					}
				}
			}
			if (value == 0)
			{
				value = (1 << AutoPasses.Length) - 1;
			}
			supportPassMaskCache[shader] = value;
		}
		int num = 0;
		int num2 = value;
		int num3 = 0;
		long startTicks = RaidPerfProfiler.Begin();
		int num4 = 0;
		while (num2 != 0)
		{
			if ((num2 & 1) != 0 && m.GetShaderPassEnabled(AutoPasses[num4]))
			{
				num |= 1 << num4;
				m.SetShaderPassEnabled(AutoPasses[num4], enabled: false);
				num3++;
			}
			num4++;
			num2 >>= 1;
		}
		if (num3 > 0)
		{
			RaidPerfProfiler.AddPassToggle(num3, startTicks);
		}
		f.Saved[m] = num;
	}

	private static void RestorePasses(Frame f)
	{
		int num = 0;
		long startTicks = RaidPerfProfiler.Begin();
		foreach (KeyValuePair<Material, int> item in f.Saved)
		{
			if (!(item.Key != null))
			{
				continue;
			}
			int num2 = item.Value;
			int num3 = 0;
			while (num2 != 0)
			{
				if ((num2 & 1) != 0)
				{
					item.Key.SetShaderPassEnabled(AutoPasses[num3], enabled: true);
					num++;
				}
				num3++;
				num2 >>= 1;
			}
		}
		if (num > 0)
		{
			RaidPerfProfiler.AddPassToggle(num, startTicks);
		}
		f.Saved.Clear();
		foreach (KeyValuePair<Material, int> savedQueue in f.SavedQueues)
		{
			if (savedQueue.Key != null)
			{
				savedQueue.Key.renderQueue = savedQueue.Value;
			}
		}
		f.SavedQueues.Clear();
	}

	private void After(Camera cam)
	{
		DefaultPortraitFraming.End(cam);
		if (frames.TryGetValue(cam, out var value))
		{
			if (!value.World)
			{
				PreviewResources.End(cam);
			}
			value.DepthReady = true;
			RestorePasses(value);
		}
	}

	private void Idle()
	{
		CharacterOcclusionHook.Remove(this);
		EftSceneBridge.ShutdownSolarBridge();
		memory.Save();
		if (hooked)
		{
			Camera.onPreCull = (Camera.CameraCallback)Delegate.Remove(Camera.onPreCull, new Camera.CameraCallback(Before));
			Camera.onPostRender = (Camera.CameraCallback)Delegate.Remove(Camera.onPostRender, new Camera.CameraCallback(After));
			hooked = false;
		}
		foreach (Frame value in frames.Values)
		{
			PreviewResources.Restore(value.Cam);
			value.Release();
		}
		frames.Clear();
	}

	public void Dispose()
	{
		Idle();
		occlusion.Dispose();
		battleColor.Dispose();
		visibilityProbe.Dispose();
		foreach (SubjectEnvironment value in subjects.Values)
		{
			value.Dispose();
		}
		subjects.Clear();
		subjectEntries.Clear();
		entries.Clear();
		if (triangle != null)
		{
			UnityEngine.Object.Destroy(triangle);
		}
	}
}
