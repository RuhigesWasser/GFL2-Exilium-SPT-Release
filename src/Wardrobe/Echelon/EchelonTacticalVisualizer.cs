using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using EFT;
using EFT.CameraControl;
using EFT.Interactive;
using UnityEngine;
using UnityEngine.Rendering;

namespace Gfl2.Destroyer;

internal sealed class EchelonTacticalVisualizer : IDisposable
{
	private sealed class CameraVizState
	{
		public CommandBuffer Buffer;

		public Mesh VisibleMesh;

		public Mesh OccludedMesh;

		public void ClearAndRelease(Camera cam)
		{
			if (cam != null && Buffer != null)
			{
				try
				{
					cam.RemoveCommandBuffer(CameraEvent.AfterForwardAlpha, Buffer);
				}
				catch
				{
				}
			}
			Buffer?.Release();
			Buffer = null;
			if (VisibleMesh != null)
			{
				UnityEngine.Object.Destroy(VisibleMesh);
			}
			if (OccludedMesh != null)
			{
				UnityEngine.Object.Destroy(OccludedMesh);
			}
			VisibleMesh = null;
			OccludedMesh = null;
		}
	}

	private sealed class MeshBuilder
	{
		public readonly List<Vector3> Verts = new List<Vector3>(1024);

		public readonly List<Color32> Colors = new List<Color32>(1024);

		public readonly List<int> Indices = new List<int>(1536);

		public bool HasGeometry
		{
			get
			{
				if (Verts.Count >= 3)
				{
					return Indices.Count >= 3;
				}
				return false;
			}
		}

		public void Clear()
		{
			Verts.Clear();
			Colors.Clear();
			Indices.Clear();
		}

		public void AddQuad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color32 ca, Color32 cb, Color32 cc, Color32 cd)
		{
			int count = Verts.Count;
			Verts.Add(a);
			Verts.Add(b);
			Verts.Add(c);
			Verts.Add(d);
			Colors.Add(ca);
			Colors.Add(cb);
			Colors.Add(cc);
			Colors.Add(cd);
			Indices.Add(count);
			Indices.Add(count + 1);
			Indices.Add(count + 2);
			Indices.Add(count);
			Indices.Add(count + 2);
			Indices.Add(count + 3);
		}

		public void AddBillboardRibbon(Vector3 p0, Vector3 p1, float halfW0, float halfW1, Color32 c0, Color32 c1, Vector3 camPos)
		{
			Vector3 lhs = p1 - p0;
			if (!(lhs.sqrMagnitude < 1E-06f))
			{
				Vector3 vector = (p0 + p1) * 0.5f;
				Vector3 rhs = camPos - vector;
				Vector3 vector2 = Vector3.Cross(lhs, rhs);
				if (vector2.sqrMagnitude < 1E-06f)
				{
					vector2 = Vector3.Cross(lhs, Vector3.up);
				}
				if (vector2.sqrMagnitude < 1E-06f)
				{
					vector2 = Vector3.Cross(lhs, Vector3.right);
				}
				vector2.Normalize();
				AddQuad(p0 - vector2 * halfW0, p0 + vector2 * halfW0, p1 + vector2 * halfW1, p1 - vector2 * halfW1, c0, c0, c1, c1);
			}
		}

		public void UploadTo(Mesh mesh, Vector3 boundsCenter)
		{
			mesh.Clear(keepVertexLayout: false);
			if (HasGeometry)
			{
				mesh.SetVertices(Verts);
				mesh.SetColors(Colors);
				mesh.SetTriangles(Indices, 0, calculateBounds: false);
				mesh.bounds = new Bounds(boundsCenter, new Vector3(1200f, 1200f, 1200f));
			}
		}
	}

	private sealed class CachedRingSample
	{
		public Vector3 Center;

		public float Radius;

		public int Segments;

		public float CeilingHeight;

		public float SampledAt;

		public Vector3[] Points;

		public Vector3[] Radials;
	}

	private static readonly int ColorPropId = Shader.PropertyToID("_Color");

	private static readonly int SrcBlendPropId = Shader.PropertyToID("_SrcBlend");

	private static readonly int DstBlendPropId = Shader.PropertyToID("_DstBlend");

	private static readonly int CullPropId = Shader.PropertyToID("_Cull");

	private static readonly int ZWritePropId = Shader.PropertyToID("_ZWrite");

	private static readonly int ZTestPropId = Shader.PropertyToID("_ZTest");

	private readonly ConfigEntry<bool> enabledConfig;

	private readonly ConfigEntry<bool> laserOnWheelConfig;

	private readonly ConfigEntry<KeyboardShortcut> preAimKeyConfig;

	private readonly ConfigEntry<bool> preAimHoldModeConfig;

	private readonly ConfigEntry<bool> throughWallsConfig;

	private readonly ConfigEntry<float> opacityConfig;

	private readonly Dictionary<Camera, CameraVizState> cameraStates = new Dictionary<Camera, CameraVizState>(4);

	private readonly List<Camera> deadCameras = new List<Camera>(4);

	private readonly Dictionary<string, CachedRingSample> ringCache = new Dictionary<string, CachedRingSample>(16, StringComparer.Ordinal);

	private readonly MeshBuilder visibleBuilder = new MeshBuilder();

	private readonly MeshBuilder occludedBuilder = new MeshBuilder();

	private Material visibleMat;

	private Material occludedMat;

	private bool materialsFailed;

	private bool inBattleRaid;

	private Player cachedMainPlayer;

	private bool preAimToggledOn;

	private float lastPreAimToggleAt = -99f;

	private float nextAimSampleAt;

	private bool lastWheelOpen;

	private bool lastWheelSubmenu;

	private bool lastHasAction;

	private EchelonWheelActionKind lastHoveredAction;

	private EchelonWheelPreviewSnapshot wheelSnap;

	private EchelonAimPreview aimPreview;

	private bool laserActiveThisFrame;

	private Texture2D pillBgTex;

	private Texture2D whiteTex;

	private GUIStyle pillLabelStyle;

	internal bool ShowBeaconThroughWalls
	{
		get
		{
			if (throughWallsConfig != null)
			{
				return throughWallsConfig.Value;
			}
			return true;
		}
	}

	internal bool IsEnabled
	{
		get
		{
			if (enabledConfig != null)
			{
				return enabledConfig.Value;
			}
			return false;
		}
	}

	internal EchelonTacticalVisualizer(ConfigFile config)
	{
		enabledConfig = config.Bind("HUD", "EnableCommandVisualizer", defaultValue: true, "战术指令可视化\n开启准星全息战术指示镭射与命令区域 3D 信标/范围环可视化（纯 HUD 视觉辅助，不影响 AI 感知与潜行）。");
		laserOnWheelConfig = config.Bind("HUD", "ShowLaserOnCommandWheel", defaultValue: true, "轮盘指示激光\n长按 Y 打开战术轮盘时自动投射准星全息指示镭射，并按悬停指令实时预览落点、目标与作用范围环。");
		preAimKeyConfig = config.Bind("HUD", "PreAimLaserKey", new KeyboardShortcut(KeyCode.U), "预瞄激光按键\n局内战术预瞄指示镭射快捷键（默认 U 键）：下令前可随时开启镭射精准确认腰射落点、门框或敌方目标，再长按 Y 下令。");
		preAimHoldModeConfig = config.Bind("HUD", "PreAimLaserHoldMode", defaultValue: false, "按住启用预瞄激光\n预瞄镭射快捷键模式：关闭 = 单按开关（推荐，按一下开/再按一下关）；开启 = 按住期间生效。");
		throughWallsConfig = config.Bind("HUD", "ShowBeaconThroughWalls", defaultValue: true, "隔墙显示信标\n允许 3D 命令中心信标与范围环在墙体后以低透明度穿透显示（亮实线 = 墙前直视，淡虚影 = 墙后/跨楼层）。");
		opacityConfig = config.Bind("HUD", "CommandVisualOpacity", 0.85f, new ConfigDescription("指令标记不透明度\n战术指示镭射与 3D 命令区域信标的整体透明度（夜视仪环境下可按需调低）。", new AcceptableValueRange<float>(0.25f, 1f)));
		enabledConfig.SettingChanged += delegate
		{
			if (!enabledConfig.Value)
			{
				preAimToggledOn = false;
				ClearAllCameraBuffers();
			}
		};
		Camera.onPreCull = (Camera.CameraCallback)Delegate.Combine(Camera.onPreCull, new Camera.CameraCallback(OnCameraPreCull));
	}

	internal void Tick(bool battleRaid, Player mainPlayer)
	{
		inBattleRaid = battleRaid && mainPlayer != null && mainPlayer.HealthController != null && mainPlayer.HealthController.IsAlive;
		cachedMainPlayer = (inBattleRaid ? mainPlayer : null);
		if (!inBattleRaid || !IsEnabled || EchelonRuntime.ActiveMembers.Count == 0)
		{
			preAimToggledOn = false;
			laserActiveThisFrame = false;
			wheelSnap = default(EchelonWheelPreviewSnapshot);
			aimPreview = default(EchelonAimPreview);
			if (cameraStates.Count > 0)
			{
				ClearAllCameraBuffers();
			}
			if (!inBattleRaid && ringCache.Count > 0)
			{
				ringCache.Clear();
			}
			return;
		}
		bool flag = !Application.isFocused || mainPlayer.IsInventoryOpened || WardrobeUI.IsBlockingInput() || (Cursor.visible && Cursor.lockState != CursorLockMode.Locked);
		bool flag2 = preAimHoldModeConfig != null && preAimHoldModeConfig.Value;
		bool flag3 = false;
		if (!flag && preAimKeyConfig != null && preAimKeyConfig.Value.MainKey != KeyCode.None)
		{
			KeyboardShortcut value = preAimKeyConfig.Value;
			if (flag2)
			{
				flag3 = value.IsPressed();
			}
			else
			{
				if (value.IsDown() && Time.unscaledTime - lastPreAimToggleAt >= 0.2f)
				{
					lastPreAimToggleAt = Time.unscaledTime;
					preAimToggledOn = !preAimToggledOn;
					EchelonRaidManager.NotificationManagerClass_Notify(preAimToggledOn ? ExiliumLanguage.Choice("【战术指示器】预瞄镭射：已开启（对准目标后长按 Y 下令，再按一次关闭）","Aim preview on · Hold Y for orders, press again to hide") : ExiliumLanguage.Choice("【战术指示器】预瞄镭射：已关闭","Aim preview off"));
				}
				flag3 = preAimToggledOn;
			}
		}
		else if (flag)
		{
			flag3 = false;
		}
		EchelonRaidManager.TryGetWheelPreview(out wheelSnap);
		bool flag4 = wheelSnap.WheelOpen && (laserOnWheelConfig == null || laserOnWheelConfig.Value);
		laserActiveThisFrame = !flag && (flag4 || flag3);
		if (laserActiveThisFrame)
		{
			float unscaledTime = Time.unscaledTime;
			bool num = wheelSnap.WheelOpen != lastWheelOpen || wheelSnap.InSubmenu != lastWheelSubmenu || wheelSnap.HasHoveredAction != lastHasAction || wheelSnap.HoveredAction != lastHoveredAction;
			lastHasAction = wheelSnap.HasHoveredAction;
			lastWheelOpen = wheelSnap.WheelOpen;
			lastWheelSubmenu = wheelSnap.InSubmenu;
			lastHoveredAction = wheelSnap.HoveredAction;
			if (num || unscaledTime >= nextAimSampleAt)
			{
				nextAimSampleAt = unscaledTime + 0.032f;
				EchelonWheelActionKind? action = (wheelSnap.HasHoveredAction ? new EchelonWheelActionKind?(wheelSnap.HoveredAction) : ((EchelonWheelActionKind?)null));
				EchelonRaidManager.ResolveTacticalAimPreview(mainPlayer, action, out aimPreview);
			}
		}
		else
		{
			aimPreview = default(EchelonAimPreview);
			lastWheelOpen = false;
			nextAimSampleAt = 0f;
			lastWheelSubmenu = false;
		}
	}

	private bool EnsureMaterials()
	{
		if (materialsFailed)
		{
			return false;
		}
		if (visibleMat != null && occludedMat != null)
		{
			return true;
		}
		Shader shader = Shader.Find("Hidden/Internal-Colored") ?? Shader.Find("Sprites/Default");
		if (shader == null)
		{
			materialsFailed = true;
			return false;
		}
		visibleMat = new Material(shader)
		{
			name = "GFL2_TacticalViz_Visible",
			hideFlags = HideFlags.HideAndDontSave
		};
		visibleMat.SetColor(ColorPropId, Color.white);
		visibleMat.SetInt(SrcBlendPropId, 5);
		visibleMat.SetInt(DstBlendPropId, 10);
		visibleMat.SetInt(CullPropId, 0);
		visibleMat.SetInt(ZWritePropId, 0);
		visibleMat.SetInt(ZTestPropId, 4);
		occludedMat = new Material(shader)
		{
			name = "GFL2_TacticalViz_Occluded",
			hideFlags = HideFlags.HideAndDontSave
		};
		occludedMat.SetColor(ColorPropId, Color.white);
		occludedMat.SetInt(SrcBlendPropId, 5);
		occludedMat.SetInt(DstBlendPropId, 10);
		occludedMat.SetInt(CullPropId, 0);
		occludedMat.SetInt(ZWritePropId, 0);
		occludedMat.SetInt(ZTestPropId, 5);
		return true;
	}

	private bool HasAnythingToRender()
	{
		if (laserActiveThisFrame && aimPreview.Valid)
		{
			return true;
		}
		if (EchelonRuntime.ActiveBeacons.Count > 0)
		{
			return true;
		}
		if (EchelonRuntime.ActiveSweepMode != EchelonSweepMode.None && EchelonRuntime.ActiveSweepRadius > 1f)
		{
			return true;
		}
		IReadOnlyList<EchelonMemberState> activeMembers = EchelonRuntime.ActiveMembers;
		for (int i = 0; i < activeMembers.Count; i++)
		{
			EchelonMemberState echelonMemberState = activeMembers[i];
			if (echelonMemberState != null && echelonMemberState.IsAlive)
			{
				if (echelonMemberState.Lock == EchelonLock.SniperOverwatch && echelonMemberState.TacticalWaypoint.sqrMagnitude > 0.01f)
				{
					return true;
				}
				if (echelonMemberState.HasSniperPriorityZone && echelonMemberState.SniperPriorityZonePoint.sqrMagnitude > 0.01f)
				{
					return true;
				}
			}
		}
		return false;
	}

	private void OnCameraPreCull(Camera cam)
	{
		if (cam == null || !inBattleRaid || !IsEnabled || cachedMainPlayer == null || EchelonRuntime.ActiveMembers.Count == 0 || !CameraManager.Exist)
		{
			return;
		}
		CameraManager instance = CameraManager.Instance;
		if (instance == null)
		{
			return;
		}
		Camera camera = instance.Camera;
		Camera camera2 = ((instance.OpticCameraManager != null) ? instance.OpticCameraManager.Camera : null);
		bool flag = (object)cam == camera;
		bool flag2 = !flag && (object)cam == camera2;
		if (!flag && !flag2)
		{
			return;
		}
		if (!HasAnythingToRender())
		{
			if (cameraStates.TryGetValue(cam, out var value) && value?.Buffer != null)
			{
				value.Buffer.Clear();
			}
		}
		else
		{
			if (!EnsureMaterials())
			{
				return;
			}
			PruneDeadCameras();
			if (!cameraStates.TryGetValue(cam, out var value2) || value2 == null)
			{
				value2 = new CameraVizState
				{
					Buffer = new CommandBuffer
					{
						name = (flag ? "GFL2_TacticalViz_Main" : "GFL2_TacticalViz_Optic")
					},
					VisibleMesh = CreateDynamicMesh("GFL2_TacticalViz_VisMesh"),
					OccludedMesh = CreateDynamicMesh("GFL2_TacticalViz_OccMesh")
				};
				cam.AddCommandBuffer(CameraEvent.AfterForwardAlpha, value2.Buffer);
				cameraStates[cam] = value2;
			}
			value2.Buffer.Clear();
			visibleBuilder.Clear();
			occludedBuilder.Clear();
			float num = ((opacityConfig != null) ? Mathf.Clamp(opacityConfig.Value, 0.25f, 1f) : 0.85f);
			bool showBeaconThroughWalls = ShowBeaconThroughWalls;
			float num2 = (showBeaconThroughWalls ? 0.24f : 0f);
			float unscaledTime = Time.unscaledTime;
			Vector3 position = cam.transform.position;
			if (laserActiveThisFrame && aimPreview.Valid)
			{
				BuildLaserAndLivePreview(cam, flag, num, num2, unscaledTime);
			}
			bool flag3 = false;
			int num3 = 0;
			int num4 = 0;
			List<EchelonRuntime.TacticalBeacon> activeBeacons = EchelonRuntime.ActiveBeacons;
			for (int i = 0; i < activeBeacons.Count; i++)
			{
				EchelonRuntime.TacticalBeacon tacticalBeacon = activeBeacons[i];
				if (tacticalBeacon != null && !(unscaledTime >= tacticalBeacon.ExpireUnscaledTime) && !(tacticalBeacon.Point.sqrMagnitude < 0.01f))
				{
					if (string.Equals(tacticalBeacon.Category, "Sweep", StringComparison.Ordinal))
					{
						flag3 = true;
					}
					else if (tacticalBeacon.Category == "Overwatch")
					{
						num3 |= tacticalBeacon.SeatMask;
					}
					else if (tacticalBeacon.Category == "SniperPriority")
					{
						num4 |= tacticalBeacon.SeatMask;
					}
					float alphaScale = Mathf.Clamp01((tacticalBeacon.ExpireUnscaledTime - unscaledTime) / 0.9f) * num;
					float num5 = ((tacticalBeacon.RadiusMeters > 0.5f) ? tacticalBeacon.RadiusMeters : ResolveDefaultRingRadius(tacticalBeacon.Category));
					bool flag4 = num5 >= 10f;
					float pillarHeight = (flag4 ? 4.2f : 2.6f);
					AddZoneBeacon3D("beacon_" + i, tacticalBeacon.Point, num5, pillarHeight, tacticalBeacon.Color, alphaScale, num2, flag4, flag4, position, unscaledTime);
				}
			}
			if (!flag3 && EchelonRuntime.ActiveSweepMode != EchelonSweepMode.None && EchelonRuntime.ActiveSweepRadius > 1f && EchelonRuntime.ActiveSweepCenter.sqrMagnitude > 0.01f)
			{
				float alphaScale2 = (laserActiveThisFrame ? 0.78f : 0.46f) * num;
				AddZoneBeacon3D("active_sweep", EchelonRuntime.ActiveSweepCenter, EchelonRuntime.ActiveSweepRadius, 3.4f, new Color(0.28f, 0.92f, 0.72f, 1f), alphaScale2, num2 * 0.75f, dashedRing: true, rotatingSweepTick: true, position, unscaledTime);
			}
			IReadOnlyList<EchelonMemberState> activeMembers = EchelonRuntime.ActiveMembers;
			for (int j = 0; j < activeMembers.Count; j++)
			{
				EchelonMemberState echelonMemberState = activeMembers[j];
				if (echelonMemberState == null || !echelonMemberState.IsAlive)
				{
					continue;
				}
				if (echelonMemberState.Lock == EchelonLock.SniperOverwatch && echelonMemberState.TacticalWaypoint.sqrMagnitude > 0.01f)
				{
					bool flag5 = !echelonMemberState.WaypointAnchorReached;
					float alphaScale3 = ((flag5 || laserActiveThisFrame) ? 0.82f : 0.36f) * num;
					Color baseColor = new Color(0.68f, 0.56f, 1f, 1f);
					if ((num3 & (1 << echelonMemberState.Seat - 1)) == 0 || !flag5)
					{
						AddZoneBeacon3D("overwatch_" + echelonMemberState.Seat, echelonMemberState.TacticalWaypoint, 1.65f, flag5 ? 2.6f : 1.5f, baseColor, alphaScale3, num2 * 0.7f, dashedRing: false, rotatingSweepTick: false, position, unscaledTime);
					}
				}
				else if (laserActiveThisFrame && (echelonMemberState.Order == EchelonOrder.HoldPosition || echelonMemberState.Order == EchelonOrder.MoveToPoint))
				{
					Vector3 center = ((echelonMemberState.Order == EchelonOrder.HoldPosition) ? echelonMemberState.HoldAnchor : echelonMemberState.TacticalWaypoint);
					if (center.sqrMagnitude > 0.01f)
					{
						Color baseColor2 = ((echelonMemberState.Order == EchelonOrder.HoldPosition) ? new Color(0.98f, 0.82f, 0.28f, 1f) : new Color(0.35f, 0.88f, 1f, 1f));
						AddGroundRingOnly("anchor_" + echelonMemberState.Seat, center, 1.15f, baseColor2, 0.42f * num, num2 * 0.5f, dashed: false, rotatingTick: false, unscaledTime);
					}
				}
				if ((num4 & (1 << echelonMemberState.Seat - 1)) == 0 && echelonMemberState.HasSniperPriorityZone && echelonMemberState.SniperPriorityZonePoint.sqrMagnitude > 0.01f && echelonMemberState.SniperPriorityZoneRadius > 1f)
				{
					float alphaScale4 = (laserActiveThisFrame ? 0.8f : 0.48f) * num;
					AddZoneBeacon3D("sniper_priority_" + echelonMemberState.Seat, echelonMemberState.SniperPriorityZonePoint, echelonMemberState.SniperPriorityZoneRadius, 3.4f, new Color(0.96f, 0.28f, 0.42f, 1f), alphaScale4, num2 * 0.75f, dashedRing: true, rotatingSweepTick: true, position, unscaledTime);
				}
			}
			if (occludedBuilder.HasGeometry && showBeaconThroughWalls)
			{
				occludedBuilder.UploadTo(value2.OccludedMesh, position);
				value2.Buffer.DrawMesh(value2.OccludedMesh, Matrix4x4.identity, occludedMat, 0, 0);
			}
			if (visibleBuilder.HasGeometry)
			{
				visibleBuilder.UploadTo(value2.VisibleMesh, position);
				value2.Buffer.DrawMesh(value2.VisibleMesh, Matrix4x4.identity, visibleMat, 0, 0);
			}
		}
	}

	private void BuildLaserAndLivePreview(Camera cam, bool isMainCam, float globalOpacity, float wallAlphaMul, float now)
	{
		ResolvePreviewVisualStyle(out var themeCol, out var zoneCenter, out var radius, out var showZoneRing, out var wideZone, out var showWatchArrow, out var showEnemyLock, out var showDoorLock);
		Vector3 position = cam.transform.position;
		Vector3 forward = cam.transform.forward;
		Vector3 right = cam.transform.right;
		Vector3 up = cam.transform.up;
		Vector3 vector = (aimPreview.HasRawHit ? aimPreview.RawHitPoint : aimPreview.ResolvedPoint);
		if (showEnemyLock && aimPreview.AimedEnemy != null)
		{
			vector = aimPreview.EnemyLockPoint;
		}
		else if (showDoorLock && aimPreview.AimedDoor != null)
		{
			vector = aimPreview.AimedDoor.transform.position + Vector3.up * 1.05f;
		}
		float num = 0.5f + 0.5f * Mathf.Sin(now * 6f);
		if (isMainCam)
		{
			Vector3 vector2 = position + right * 0.13f - up * 0.1f + forward * 0.38f;
			float magnitude = (vector - vector2).magnitude;
			if (magnitude > 0.35f)
			{
				Vector3 vector3 = Vector3.Lerp(vector2, vector, 0.35f);
				float num2 = Mathf.Clamp(0.0055f + magnitude * 0.00042f, 0.0055f, 0.032f);
				float num3 = num2 * 2.8f;
				Color32 c = ToCol32(themeCol, 0.02f * globalOpacity);
				Color32 color = ToCol32(themeCol, 0.22f * globalOpacity);
				Color32 c2 = ToCol32(themeCol, (0.3f + 0.1f * num) * globalOpacity);
				visibleBuilder.AddBillboardRibbon(vector2, vector3, 0.004f, num3 * 0.72f, c, color, position);
				visibleBuilder.AddBillboardRibbon(vector3, vector, num3 * 0.72f, num3, color, c2, position);
				Color32 color2 = Color.Lerp(themeCol, Color.white, 0.55f);
				Color32 c3 = ToCol32(color2, 0.06f * globalOpacity);
				Color32 color3 = ToCol32(color2, 0.58f * globalOpacity);
				Color32 c4 = ToCol32(color2, (0.86f + 0.12f * num) * globalOpacity);
				visibleBuilder.AddBillboardRibbon(vector2, vector3, 0.0018f, num2 * 0.78f, c3, color3, position);
				visibleBuilder.AddBillboardRibbon(vector3, vector, num2 * 0.78f, num2, color3, c4, position);
			}
			float num4 = Vector3.Distance(position, vector);
			float num5 = Mathf.Clamp(0.045f + num4 * 0.0032f, 0.045f, 0.26f);
			AddBillboardDiamond(visibleBuilder, vector, num5, num5 * 0.24f, Color.Lerp(themeCol, Color.white, 0.45f), 0.92f * globalOpacity, position, right, up);
		}
		if (showEnemyLock && aimPreview.AimedEnemy != null)
		{
			Vector3 enemyLockPoint = aimPreview.EnemyLockPoint;
			float num6 = Vector3.Distance(position, enemyLockPoint);
			float radius2 = Mathf.Clamp(0.32f + num6 * 0.006f, 0.32f, 0.95f) * (0.94f + 0.08f * num);
			float thickness = Mathf.Clamp(0.022f + num6 * 0.0012f, 0.022f, 0.09f);
			AddBillboardDiamond(visibleBuilder, enemyLockPoint, radius2, thickness, themeCol, 0.95f * globalOpacity, position, right, up);
			if (wallAlphaMul > 0.01f)
			{
				AddBillboardDiamond(occludedBuilder, enemyLockPoint, radius2, thickness, themeCol, 0.35f * globalOpacity, position, right, up);
			}
			if (!showZoneRing)
			{
				return;
			}
		}
		if (showDoorLock && aimPreview.AimedDoor != null)
		{
			Vector3 vector4 = aimPreview.AimedDoor.transform.position + Vector3.up * 1.05f;
			float num7 = Vector3.Distance(position, vector4);
			float radius3 = Mathf.Clamp(0.36f + num7 * 0.005f, 0.36f, 0.85f) * (0.95f + 0.06f * num);
			float thickness2 = Mathf.Clamp(0.024f + num7 * 0.001f, 0.024f, 0.08f);
			AddBillboardDiamond(visibleBuilder, vector4, radius3, thickness2, themeCol, 0.94f * globalOpacity, position, right, up);
			if (wallAlphaMul > 0.01f)
			{
				AddBillboardDiamond(occludedBuilder, vector4, radius3, thickness2, themeCol, 0.3f * globalOpacity, position, right, up);
			}
		}
		if (isMainCam && aimPreview.HasRawHit && aimPreview.SnappedFromWall && !showEnemyLock)
		{
			Vector3 a = vector;
			Vector3 b = aimPreview.ResolvedPoint + Vector3.up * 0.08f;
			int num8 = 6;
			Color32 color4 = ToCol32(themeCol, 0.65f * globalOpacity);
			for (int i = 0; i < num8; i++)
			{
				float t = (float)i / (float)num8;
				float t2 = ((float)i + 0.55f) / (float)num8;
				visibleBuilder.AddBillboardRibbon(Vector3.Lerp(a, b, t), Vector3.Lerp(a, b, t2), 0.016f, 0.016f, color4, color4, position);
			}
		}
		if (!showZoneRing || !(zoneCenter.sqrMagnitude > 0.01f))
		{
			return;
		}
		AddZoneBeacon3D("live_preview", zoneCenter, radius, wideZone ? 2.8f : 1.55f, themeCol, (0.76f + 0.14f * num) * globalOpacity, wallAlphaMul * 0.8f, wideZone, wideZone, position, now);
		if (showWatchArrow)
		{
			Vector3 flatDir = new Vector3(forward.x, 0f, forward.z);
			if (flatDir.sqrMagnitude > 0.001f)
			{
				flatDir.Normalize();
				AddWatchDirectionArrow(zoneCenter, flatDir, 4.2f, themeCol, 0.85f * globalOpacity, wallAlphaMul * 0.7f);
			}
		}
	}

	private void ResolvePreviewVisualStyle(out Color themeCol, out Vector3 zoneCenter, out float radius, out bool showZoneRing, out bool wideZone, out bool showWatchArrow, out bool showEnemyLock, out bool showDoorLock)
	{
		themeCol = new Color(0.26f, 0.84f, 1f, 1f);
		zoneCenter = aimPreview.ResolvedPoint;
		radius = 1.55f;
		showZoneRing = true;
		wideZone = false;
		showWatchArrow = false;
		showEnemyLock = false;
		showDoorLock = false;
		if (!wheelSnap.WheelOpen || !wheelSnap.InSubmenu || !wheelSnap.HasHoveredAction)
		{
			if (aimPreview.AimedEnemy != null)
			{
				themeCol = new Color(1f, 0.3f, 0.24f, 1f);
				showEnemyLock = true;
				showZoneRing = false;
			}
			else if (aimPreview.AimedDoor != null)
			{
				themeCol = new Color(1f, 0.6f, 0.18f, 1f);
				showDoorLock = true;
				radius = 1.4f;
			}
			return;
		}
		switch (wheelSnap.HoveredAction)
		{
		case EchelonWheelActionKind.SweepAtPoint:
			themeCol = new Color(0.28f, 0.92f, 0.72f, 1f);
			radius = 30f;
			wideZone = true;
			break;
		case EchelonWheelActionKind.SweepAroundPlayer:
			themeCol = new Color(0.28f, 0.92f, 0.72f, 1f);
			zoneCenter = ((cachedMainPlayer != null) ? cachedMainPlayer.Position : aimPreview.ResolvedPoint);
			radius = 26f;
			wideZone = true;
			break;
		case EchelonWheelActionKind.PushAssault:
			themeCol = new Color(1f, 0.45f, 0.22f, 1f);
			radius = 6.5f;
			break;
		case EchelonWheelActionKind.MoveToPoint:
			themeCol = new Color(0.35f, 0.88f, 1f, 1f);
			radius = 2.2f;
			break;
		case EchelonWheelActionKind.HoldPosition:
			themeCol = new Color(0.98f, 0.82f, 0.28f, 1f);
			zoneCenter = ((cachedMainPlayer != null) ? cachedMainPlayer.Position : aimPreview.ResolvedPoint);
			radius = 2.2f;
			break;
		case EchelonWheelActionKind.SniperOverwatch:
			themeCol = new Color(0.68f, 0.56f, 1f, 1f);
			radius = 1.85f;
			showWatchArrow = false;
			break;
		case EchelonWheelActionKind.SniperPriorityZone:
			themeCol = new Color(0.96f, 0.28f, 0.42f, 1f);
			radius = 16f;
			wideZone = true;
			showZoneRing = true;
			if (aimPreview.AimedEnemy != null)
			{
				zoneCenter = aimPreview.AimedEnemy.Position;
				showEnemyLock = true;
			}
			break;
		case EchelonWheelActionKind.SmokeCover:
			themeCol = new Color(0.66f, 0.88f, 1f, 1f);
			radius = 4.5f;
			break;
		case EchelonWheelActionKind.BreachOrGrenade:
			if (aimPreview.AimedDoor != null)
			{
				themeCol = new Color(1f, 0.55f, 0.16f, 1f);
				showDoorLock = true;
				zoneCenter = aimPreview.AimedDoor.transform.position;
				radius = 1.5f;
			}
			else
			{
				themeCol = new Color(1f, 0.38f, 0.18f, 1f);
				radius = 5f;
			}
			break;
		case EchelonWheelActionKind.FocusOrSuppress:
			if (aimPreview.AimedEnemy != null)
			{
				themeCol = new Color(1f, 0.26f, 0.22f, 1f);
				showEnemyLock = true;
				showZoneRing = false;
			}
			else
			{
				themeCol = new Color(1f, 0.6f, 0.16f, 1f);
				radius = 2.8f;
			}
			break;
		case EchelonWheelActionKind.Regroup:
		case EchelonWheelActionKind.HoldFire:
		case EchelonWheelActionKind.ReturnFire:
		case EchelonWheelActionKind.WeaponsFree:
		case EchelonWheelActionKind.GuardSniper:
		case EchelonWheelActionKind.RequestSupply:
			themeCol = new Color(0.45f, 0.88f, 0.76f, 1f);
			showZoneRing = false;
			break;
		case (EchelonWheelActionKind)10:
			break;
		}
	}

	private static float ResolveDefaultRingRadius(string category)
	{
		if (string.IsNullOrEmpty(category))
		{
			return 1.8f;
		}
		switch (category)
		{
		case "Assault":
			return 6.5f;
		case "Smoke":
			return 4.5f;
		case "Grenade":
			return 5f;
		case "Combat":
			return 2.6f;
		case "Flank":
		case "Hold":
		case "Move":
			return 2.2f;
		case "Overwatch":
			return 1.8f;
		case "SniperPriority":
			return 16f;
		case "Door":
			return 1.4f;
		default:
			return 1.8f;
		}
	}

	private CachedRingSample GetOrSampleTerrainRing(string cacheKey, Vector3 center, float radius, int segments, float maxPillarHeight, float now)
	{
		bool num = string.Equals(cacheKey, "live_preview", StringComparison.Ordinal);
		float num2 = (num ? 0.07f : 1.5f);
		float num3 = (num ? 0.04f : 0.09f);
		if (ringCache.TryGetValue(cacheKey, out var value) && value != null && value.Segments == segments && Mathf.Abs(value.Radius - radius) < 0.05f && (value.Center - center).sqrMagnitude <= num3 && now - value.SampledAt < num2)
		{
			return value;
		}
		if (value == null || value.Segments != segments)
		{
			value = new CachedRingSample
			{
				Segments = segments,
				Points = new Vector3[segments],
				Radials = new Vector3[segments]
			};
			ringCache[cacheKey] = value;
		}
		value.Center = center;
		value.Radius = radius;
		value.SampledAt = now;
		int solidMask = EchelonTacticalSight.SolidMask;
		float ceilingHeight = maxPillarHeight;
		if (Physics.Raycast(center + Vector3.up * 0.25f, Vector3.up, out var hitInfo, maxPillarHeight + 0.2f, solidMask, QueryTriggerInteraction.Ignore))
		{
			ceilingHeight = Mathf.Clamp(hitInfo.distance - 0.15f, 0.65f, maxPillarHeight);
		}
		value.CeilingHeight = ceilingHeight;
		float num4 = MathF.PI * 2f / (float)segments;
		for (int i = 0; i < segments; i++)
		{
			float f = (float)i * num4;
			float x = Mathf.Cos(f);
			float z = Mathf.Sin(f);
			Vector3 vector = new Vector3(x, 0f, z);
			value.Radials[i] = vector;
			float num5 = radius;
			if (radius >= 26f && Physics.Raycast(center + Vector3.up, vector, out var hitInfo2, radius, solidMask, QueryTriggerInteraction.Ignore))
			{
				num5 = Mathf.Max(0.1f, hitInfo2.distance - 0.15f);
			}
			Vector3 vector2 = center + vector * num5;
			float y = center.y + 0.06f;
			if (Physics.Raycast(new Vector3(vector2.x, center.y + 1.85f, vector2.z), Vector3.down, out var hitInfo3, 4.4f, solidMask, QueryTriggerInteraction.Ignore) && Mathf.Abs(hitInfo3.point.y - center.y) <= 2.35f)
			{
				y = hitInfo3.point.y + 0.06f;
			}
			value.Points[i] = new Vector3(vector2.x, y, vector2.z);
		}
		return value;
	}

	private void AddZoneBeacon3D(string cacheKey, Vector3 center, float radius, float pillarHeight, Color baseColor, float alphaScale, float wallAlphaMul, bool dashedRing, bool rotatingSweepTick, Vector3 camPos, float now)
	{
		int segments = ((radius >= 12f) ? 64 : ((radius >= 4f) ? 40 : 28));
		CachedRingSample orSampleTerrainRing = GetOrSampleTerrainRing(cacheKey, center, radius, segments, pillarHeight, now);
		float num = 0.5f + 0.5f * Mathf.Sin(now * 4.2f);
		float num2 = Vector3.Distance(camPos, center);
		float ceilingHeight = orSampleTerrainRing.CeilingHeight;
		Vector3 vector = center + Vector3.up * 0.04f;
		Vector3 midPt = vector + Vector3.up * Mathf.Min(0.65f, ceilingHeight * 0.35f);
		Vector3 topPt = vector + Vector3.up * ceilingHeight;
		Vector3 vector2 = camPos - center;
		vector2.y = 0f;
		Vector3 vector3 = ((vector2.sqrMagnitude > 0.0001f) ? Vector3.Cross(Vector3.up, vector2.normalized) : Vector3.right);
		float num3 = Mathf.Clamp(1f + num2 * 0.008f, 1f, 2.2f);
		float num4 = 0.075f * num3;
		float coreW = 0.022f * num3;
		Color color = Color.Lerp(baseColor, Color.white, 0.5f);
		AddVerticalPillar(visibleBuilder, vector, midPt, topPt, vector3, num4, coreW, baseColor, color, alphaScale * (0.82f + 0.14f * num));
		if (wallAlphaMul > 0.01f)
		{
			AddVerticalPillar(occludedBuilder, vector, midPt, topPt, vector3, num4 * 0.85f, coreW, baseColor, color, alphaScale * wallAlphaMul);
		}
		float num5 = Mathf.Min(ceilingHeight * 0.45f, 0.62f + Mathf.Sin(now * 3.4f) * 0.07f);
		Vector3 center2 = center + Vector3.up * num5;
		float radius2 = Mathf.Clamp(0.14f + num2 * 0.0032f, 0.14f, 0.42f);
		float thickness = Mathf.Clamp(0.024f + num2 * 0.0008f, 0.024f, 0.07f);
		Vector3 up = Vector3.up;
		AddBillboardDiamond(visibleBuilder, center2, radius2, thickness, color, alphaScale * 0.95f, camPos, vector3, up);
		if (wallAlphaMul > 0.01f)
		{
			AddBillboardDiamond(occludedBuilder, center2, radius2, thickness, baseColor, alphaScale * wallAlphaMul * 1.15f, camPos, vector3, up);
		}
		float num6 = 0.14f;
		float num7 = Mathf.Min(radius * 0.55f, 0.62f);
		float num8 = 0.026f * num3;
		Color32 color2 = ToCol32(color, alphaScale * 0.82f);
		Color32 color3 = ToCol32(baseColor, alphaScale * wallAlphaMul);
		for (int i = 0; i < 4; i++)
		{
			float f = (float)i * (MathF.PI / 2f);
			Vector3 vector4 = new Vector3(Mathf.Cos(f), 0f, Mathf.Sin(f));
			Vector3 vector5 = new Vector3(0f - vector4.z, 0f, vector4.x) * num8;
			Vector3 vector6 = center + Vector3.up * 0.06f + vector4 * num6;
			Vector3 vector7 = center + Vector3.up * 0.06f + vector4 * num7;
			visibleBuilder.AddQuad(vector6 - vector5, vector6 + vector5, vector7 + vector5, vector7 - vector5, color2, color2, color2, color2);
			if (wallAlphaMul > 0.01f)
			{
				occludedBuilder.AddQuad(vector6 - vector5, vector6 + vector5, vector7 + vector5, vector7 - vector5, color3, color3, color3, color3);
			}
		}
		AddRingGeometryFromSample(orSampleTerrainRing, baseColor, alphaScale, wallAlphaMul, dashedRing, rotatingSweepTick, num2, now);
		if (radius >= 12f)
		{
			AddGroundRingOnly(cacheKey + "_inner", center, 1.85f, baseColor, alphaScale * 0.65f, wallAlphaMul * 0.7f, dashed: false, rotatingTick: false, now);
		}
	}

	private void AddGroundRingOnly(string cacheKey, Vector3 center, float radius, Color baseColor, float alphaScale, float wallAlphaMul, bool dashed, bool rotatingTick, float now)
	{
		int segments = ((radius >= 12f) ? 64 : ((radius >= 4f) ? 40 : 28));
		CachedRingSample orSampleTerrainRing = GetOrSampleTerrainRing(cacheKey, center, radius, segments, 1.5f, now);
		AddRingGeometryFromSample(orSampleTerrainRing, baseColor, alphaScale, wallAlphaMul, dashed, rotatingTick, 18f, now);
	}

	private void AddRingGeometryFromSample(CachedRingSample sample, Color baseColor, float alphaScale, float wallAlphaMul, bool dashed, bool rotatingTick, float distToCenter, float now)
	{
		int segments = sample.Segments;
		Vector3[] points = sample.Points;
		Vector3[] radials = sample.Radials;
		float num = ((sample.Radius >= 12f) ? Mathf.Clamp(0.095f + distToCenter * 0.0018f, 0.095f, 0.24f) : Mathf.Clamp(0.036f + distToCenter * 0.0012f, 0.036f, 0.11f));
		float num2 = (rotatingTick ? (now * 0.55f % 1f) : (-1f));
		Color color = Color.Lerp(baseColor, Color.white, 0.45f);
		for (int i = 0; i < segments; i++)
		{
			if (dashed && i % 4 == 3)
			{
				continue;
			}
			int num3 = (i + 1) % segments;
			Vector3 vector = points[i];
			Vector3 vector2 = points[num3];
			if (Mathf.Abs(vector2.y - vector.y) > 2.4f)
			{
				continue;
			}
			float num4 = 0.72f;
			Color col = baseColor;
			if (rotatingTick)
			{
				float num5 = Mathf.Abs(Mathf.DeltaAngle((float)i / (float)segments * 360f, num2 * 360f)) / 180f;
				if (num5 < 0.12f)
				{
					float num6 = 1f - num5 / 0.12f;
					col = Color.Lerp(baseColor, color, num6 * 0.85f);
					num4 = Mathf.Lerp(0.72f, 1f, num6);
				}
			}
			Vector3 vector3 = radials[i] * num;
			Vector3 vector4 = radials[num3] * num;
			Color32 color2 = ToCol32(col, alphaScale * num4);
			visibleBuilder.AddQuad(vector - vector3, vector + vector3, vector2 + vector4, vector2 - vector4, color2, color2, color2, color2);
			if (wallAlphaMul > 0.01f)
			{
				Color32 color3 = ToCol32(baseColor, alphaScale * wallAlphaMul * 0.85f);
				occludedBuilder.AddQuad(vector - vector3, vector + vector3, vector2 + vector4, vector2 - vector4, color3, color3, color3, color3);
			}
			if (i % (segments / 4) == 0)
			{
				float num7 = Mathf.Clamp(sample.Radius * 0.14f, 0.28f, 1.6f);
				Vector3 vector5 = new Vector3(0f - radials[i].z, 0f, radials[i].x) * (num * 0.85f);
				Vector3 vector6 = vector;
				Vector3 vector7 = vector - radials[i] * num7;
				Color32 color4 = ToCol32(color, alphaScale * 0.82f);
				visibleBuilder.AddQuad(vector6 - vector5, vector6 + vector5, vector7 + vector5, vector7 - vector5, color4, color4, color4, color4);
			}
		}
	}

	private void AddWatchDirectionArrow(Vector3 origin, Vector3 flatDir, float length, Color col, float alphaScale, float wallAlphaMul)
	{
		Vector3 vector = origin + Vector3.up * 0.08f + flatDir * 0.55f;
		Vector3 vector2 = origin + Vector3.up * 0.08f + flatDir * length;
		Vector3 vector3 = new Vector3(0f - flatDir.z, 0f, flatDir.x);
		Color32 color = ToCol32(col, alphaScale * 0.85f);
		Color32 color2 = ToCol32(Color.Lerp(col, Color.white, 0.45f), alphaScale * 0.95f);
		float num = 0.045f;
		visibleBuilder.AddQuad(vector - vector3 * num, vector + vector3 * num, vector2 + vector3 * (num * 0.55f), vector2 - vector3 * (num * 0.55f), color, color, color2, color2);
		Vector3 vector4 = vector2 - flatDir * 0.65f;
		Vector3 vector5 = vector4 - vector3 * 0.42f;
		Vector3 vector6 = vector4 + vector3 * 0.42f;
		Vector3 vector7 = flatDir * 0.08f;
		visibleBuilder.AddQuad(vector2, vector2 - vector7, vector5 - vector7, vector5, color2, color2, color, color);
		visibleBuilder.AddQuad(vector2, vector6, vector6 - vector7, vector2 - vector7, color2, color, color, color2);
		Color32 color3 = ToCol32(col, alphaScale * 0.5f);
		Color32 color4 = ToCol32(col, 0.03f * alphaScale);
		for (int i = -1; i <= 1; i += 2)
		{
			Vector3 vector8 = Quaternion.Euler(0f, (float)i * 26f, 0f) * flatDir;
			Vector3 vector9 = new Vector3(0f - vector8.z, 0f, vector8.x) * 0.025f;
			Vector3 vector10 = origin + Vector3.up * 0.08f + vector8 * 0.85f;
			Vector3 vector11 = origin + Vector3.up * 0.08f + vector8 * (length * 0.92f);
			visibleBuilder.AddQuad(vector10 - vector9, vector10 + vector9, vector11 + vector9, vector11 - vector9, color3, color3, color4, color4);
		}
		if (wallAlphaMul > 0.01f)
		{
			Color32 color5 = ToCol32(col, alphaScale * wallAlphaMul);
			occludedBuilder.AddQuad(vector - vector3 * num, vector + vector3 * num, vector2 + vector3 * (num * 0.55f), vector2 - vector3 * (num * 0.55f), color5, color5, color5, color5);
		}
	}

	private static void AddVerticalPillar(MeshBuilder builder, Vector3 basePt, Vector3 midPt, Vector3 topPt, Vector3 side, float outerW, float coreW, Color outerCol, Color coreCol, float alpha)
	{
		if (!(alpha <= 0.005f))
		{
			Color32 color = ToCol32(outerCol, alpha * 0.42f);
			Color32 color2 = ToCol32(outerCol, alpha * 0.24f);
			Color32 color3 = ToCol32(outerCol, 0f);
			builder.AddQuad(basePt - side * outerW, basePt + side * outerW, midPt + side * (outerW * 0.72f), midPt - side * (outerW * 0.72f), color, color, color2, color2);
			builder.AddQuad(midPt - side * (outerW * 0.72f), midPt + side * (outerW * 0.72f), topPt + side * (outerW * 0.28f), topPt - side * (outerW * 0.28f), color2, color2, color3, color3);
			Color32 color4 = ToCol32(coreCol, alpha * 0.92f);
			Color32 color5 = ToCol32(coreCol, alpha * 0.58f);
			Color32 color6 = ToCol32(coreCol, 0f);
			builder.AddQuad(basePt - side * coreW, basePt + side * coreW, midPt + side * (coreW * 0.8f), midPt - side * (coreW * 0.8f), color4, color4, color5, color5);
			builder.AddQuad(midPt - side * (coreW * 0.8f), midPt + side * (coreW * 0.8f), topPt + side * (coreW * 0.3f), topPt - side * (coreW * 0.3f), color5, color5, color6, color6);
		}
	}

	private static void AddBillboardDiamond(MeshBuilder builder, Vector3 center, float radius, float thickness, Color col, float alpha, Vector3 camPos, Vector3 right, Vector3 up)
	{
		if (!(alpha <= 0.005f))
		{
			Vector3 vector = center + up * radius;
			Vector3 vector2 = center - up * radius;
			Vector3 vector3 = center - right * radius;
			Vector3 vector4 = center + right * radius;
			float num = thickness * 0.5f;
			Color32 color = ToCol32(col, alpha);
			builder.AddBillboardRibbon(vector, vector4, num, num, color, color, camPos);
			builder.AddBillboardRibbon(vector4, vector2, num, num, color, color, camPos);
			builder.AddBillboardRibbon(vector2, vector3, num, num, color, color, camPos);
			builder.AddBillboardRibbon(vector3, vector, num, num, color, color, camPos);
		}
	}

	internal void DrawGui()
	{
		if (Event.current == null || Event.current.type != EventType.Repaint || !inBattleRaid || !IsEnabled || !laserActiveThisFrame || cachedMainPlayer == null || (!aimPreview.Valid && aimPreview.Failure == null) || (CameraManager.Exist ? CameraManager.Instance.Camera : Camera.main) == null)
		{
			return;
		}
		EnsureGuiResources();
		ResolvePreviewVisualStyle(out var themeCol, out var zoneCenter, out var radius, out var showZoneRing, out var _, out var showWatchArrow, out var showEnemyLock, out var showDoorLock);
		string text = ColorUtility.ToHtmlStringRGB(themeCol);
		string text2;
		if (aimPreview.Failure != null)
		{
			themeCol = new Color(1f, 0.52f, 0.2f, 1f);
			text2 = "<color=#FDBA74>" + aimPreview.Failure + "</color>";
		}
		else if (wheelSnap.WheelOpen && wheelSnap.InSubmenu && wheelSnap.HasHoveredAction && wheelSnap.HoveredAction == EchelonWheelActionKind.SniperPriorityZone)
		{
			float num = Vector3.Distance(cachedMainPlayer.Position, zoneCenter);
			string text3 = ((showEnemyLock && aimPreview.AimedEnemy != null) ? ExiliumLanguage.Choice(" · 锁定敌方区域"," · Zone locked") : ExiliumLanguage.Choice(" · 仅点杀区域真敌"," · Enemies only"));
			text2 = $"<color=#{text}>\ud83c\udfaf {wheelSnap.HoveredLabel}</color> <color=#CBD5E1>R{radius:F0}m</color>  <color=#F8FAFC>{num:F0}m</color><color=#94A3B8>{text3}</color>";
		}
		else if (showEnemyLock && aimPreview.AimedEnemy != null)
		{
			float num2 = Vector3.Distance(cachedMainPlayer.Position, aimPreview.AimedEnemy.Position);
			string arg = (wheelSnap.WheelOpen ? ExiliumLanguage.Choice("集火标靶","Focus fire") : ExiliumLanguage.Choice("长按 Y 集火打击","Hold Y to focus"));
			text2 = $"<color=#{text}>\ud83c\udfaf {ExiliumLanguage.Choice("敌方目标锁定","Target locked")}</color>  <color=#F8FAFC>{num2:F0}m</color>  <color=#94A3B8>· {arg}</color>";
		}
		else if (showDoorLock && aimPreview.AimedDoor != null)
		{
			float num3 = Vector3.Distance(cachedMainPlayer.Position, aimPreview.AimedDoor.transform.position);
			string arg2 = ((aimPreview.AimedDoor.DoorState == EDoorState.Locked) ? ExiliumLanguage.Choice("已上锁","Locked") : ((aimPreview.AimedDoor.DoorState == EDoorState.Open) ? ExiliumLanguage.Choice("已开启","Open") : ExiliumLanguage.Choice("可破门/开门","Breach / Open")));
			text2 = $"<color=#{text}>\ud83d\udeaa {ExiliumLanguage.Choice("战术门","Door")} ({arg2})</color>  <color=#F8FAFC>{num3:F0}m</color>";
		}
		else if (wheelSnap.WheelOpen && wheelSnap.InSubmenu && wheelSnap.HasHoveredAction)
		{
			float num4 = Vector3.Distance(cachedMainPlayer.Position, zoneCenter);
			string text4 = ((showZoneRing && radius >= 4f) ? $" <color=#CBD5E1>R{radius:F0}m</color>" : "");
			string text5 = ((wheelSnap.HoveredAction == EchelonWheelActionKind.SniperOverwatch) ? ExiliumLanguage.Choice(" · 360°全向警戒"," · 360°") : (showWatchArrow ? ExiliumLanguage.Choice(" · 含架枪监控扇区"," · Overwatch") : (aimPreview.SnappedFromWall ? ExiliumLanguage.Choice(" · 已贴地修正"," · Grounded") : "")));
			text2 = $"<color=#{text}>⌖ {wheelSnap.HoveredLabel}</color>{text4}  <color=#F8FAFC>{num4:F0}m</color><color=#94A3B8>{text5}</color>";
		}
		else
		{
			string text6 = (aimPreview.SnappedFromWall ? ExiliumLanguage.Choice(" · 贴地落位"," · Grounded") : "");
			string text7 = (wheelSnap.WheelOpen ? ExiliumLanguage.Choice("选择指挥对象","Select unit") : ExiliumLanguage.Choice("长按 Y 下令 / U 关闭","Hold Y · U to hide"));
			text2 = $"<color=#{text}>⌖ {ExiliumLanguage.Choice("战术指示点","Aim point")}</color>  <color=#F8FAFC>{aimPreview.DistanceMeters:F0}m</color><color=#94A3B8>{text6} · {text7}</color>";
		}
		float num5 = Screen.width;
		float num6 = Screen.height;
		float num7 = ExiliumLanguage.Active ? Mathf.Min(390f, Screen.width - 8f) : 316f;
		float height = 26f;
		float x;
		float num8;
		if (wheelSnap.WheelOpen)
		{
			x = num5 * 0.5f - num7 * 0.5f;
			num8 = num6 * 0.53f - 248f;
			if (num8 < 36f)
			{
				num8 = 36f;
			}
		}
		else
		{
			float num9 = num5 * 0.5f;
			float num10 = num6 * 0.5f;
			Color color = GUI.color;
			GUI.color = new Color(themeCol.r, themeCol.g, themeCol.b, 0.85f);
			GUI.DrawTexture(new Rect(num9 - 1.5f, num10 - 1.5f, 3f, 3f), whiteTex);
			GUI.DrawTexture(new Rect(num9 - 10f, num10 - 0.5f, 5f, 1f), whiteTex);
			GUI.DrawTexture(new Rect(num9 + 5f, num10 - 0.5f, 5f, 1f), whiteTex);
			GUI.DrawTexture(new Rect(num9 - 0.5f, num10 - 10f, 1f, 5f), whiteTex);
			GUI.DrawTexture(new Rect(num9 - 0.5f, num10 + 5f, 1f, 5f), whiteTex);
			GUI.color = color;
			x = num9 - num7 * 0.5f;
			num8 = num10 + 28f;
		}
		Rect position = new Rect(x, num8, num7, height);
		GUI.DrawTexture(position, pillBgTex);
		Color color2 = GUI.color;
		GUI.color = new Color(themeCol.r, themeCol.g, themeCol.b, 0.85f);
		GUI.DrawTexture(new Rect(position.x, position.y, 3f, position.height), whiteTex);
		GUI.DrawTexture(new Rect(position.x, position.yMax - 1f, position.width, 1f), whiteTex);
		GUI.color = color2;
		GUI.Label(position, text2, pillLabelStyle);
	}

	private void EnsureGuiResources()
	{
		if (pillBgTex == null)
		{
			pillBgTex = new Texture2D(1, 1, TextureFormat.RGBA32, mipChain: false);
			pillBgTex.SetPixel(0, 0, new Color(0.05f, 0.07f, 0.11f, 0.82f));
			pillBgTex.Apply();
		}
		if (whiteTex == null)
		{
			whiteTex = new Texture2D(1, 1, TextureFormat.RGBA32, mipChain: false);
			whiteTex.SetPixel(0, 0, Color.white);
			whiteTex.Apply();
		}
		if (pillLabelStyle == null)
		{
			pillLabelStyle = new GUIStyle(GUI.skin.label)
			{
				alignment = TextAnchor.MiddleCenter,
				fontSize = 12,
				fontStyle = FontStyle.Bold,
				richText = true,
				normal =
				{
					textColor = new Color(0.94f, 0.96f, 0.99f, 1f)
				}
			};
		}
	}

	private static Mesh CreateDynamicMesh(string name)
	{
		Mesh mesh = new Mesh();
		mesh.name = name;
		mesh.hideFlags = HideFlags.HideAndDontSave;
		mesh.indexFormat = IndexFormat.UInt32;
		mesh.MarkDynamic();
		return mesh;
	}

	private static Color32 ToCol32(Color col, float alpha)
	{
		return new Color32((byte)Mathf.RoundToInt(Mathf.Clamp01(col.r) * 255f), (byte)Mathf.RoundToInt(Mathf.Clamp01(col.g) * 255f), (byte)Mathf.RoundToInt(Mathf.Clamp01(col.b) * 255f), (byte)Mathf.RoundToInt(Mathf.Clamp01(alpha) * 255f));
	}

	private void PruneDeadCameras()
	{
		if (cameraStates.Count <= 2)
		{
			return;
		}
		deadCameras.Clear();
		foreach (KeyValuePair<Camera, CameraVizState> cameraState in cameraStates)
		{
			if (cameraState.Key == null)
			{
				deadCameras.Add(cameraState.Key);
			}
		}
		for (int i = 0; i < deadCameras.Count; i++)
		{
			if (cameraStates.TryGetValue(deadCameras[i], out var value))
			{
				value?.ClearAndRelease(null);
			}
			cameraStates.Remove(deadCameras[i]);
		}
		deadCameras.Clear();
	}

	private void ClearAllCameraBuffers()
	{
		foreach (KeyValuePair<Camera, CameraVizState> cameraState in cameraStates)
		{
			cameraState.Value?.ClearAndRelease(cameraState.Key);
		}
		cameraStates.Clear();
	}

	public void Dispose()
	{
		Camera.onPreCull = (Camera.CameraCallback)Delegate.Remove(Camera.onPreCull, new Camera.CameraCallback(OnCameraPreCull));
		ClearAllCameraBuffers();
		ringCache.Clear();
		if (visibleMat != null)
		{
			UnityEngine.Object.Destroy(visibleMat);
		}
		if (occludedMat != null)
		{
			UnityEngine.Object.Destroy(occludedMat);
		}
		if (pillBgTex != null)
		{
			UnityEngine.Object.Destroy(pillBgTex);
		}
		if (whiteTex != null)
		{
			UnityEngine.Object.Destroy(whiteTex);
		}
		visibleMat = null;
		occludedMat = null;
		pillBgTex = null;
		whiteTex = null;
	}
}
