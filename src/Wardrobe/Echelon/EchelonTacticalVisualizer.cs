using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using KeyboardShortcut = BepInEx.Unity.IL2CPP.Configuration.KeyboardShortcut;
using Comfort.Common;
using EFT;
using EFT.Interactive;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Gfl2.Destroyer
{
    internal struct EchelonWheelPreviewSnapshot
    {
        public bool WheelOpen;
        public bool InSubmenu;
        public EchelonTarget Target;
        public bool HasHoveredAction;
        public EchelonWheelActionKind HoveredAction;
        public string HoveredLabel;
    }

    internal enum EchelonAimFailReason
    {
        None = 0,
        MissOrRange = 1,
        Ceiling = 2,
        WallRetreat = 3,
        WallSphere = 4,
        FloorMiss = 5,
        FloorNormal = 6,
        NavSample = 7,
        NavHeight = 8,
        NavLine = 9,
        AimClear = 10,
        PostNavRange = 11
    }

    internal struct EchelonAimPreview
    {
        public bool Valid;
        public string Failure;
        public EchelonAimFailReason FailReason;
        public bool HasRawHit;
        public Vector3 RawHitPoint;
        public Vector3 ResolvedPoint;
        public bool SnappedFromWall;
        public float DistanceMeters;
        public Player AimedEnemy;
        public Vector3 EnemyLockPoint;
        public Door AimedDoor;
    }

    /// <summary>
    /// 3D Holographic Tactical Designator &amp; Command Zone Visualizer (pure client HUD):
    ///   1. Crosshair Tactical Laser Designator:
    ///      - Auto-activates while Command Wheel (Hold Y) is open, or via F12 Pre-Aim hotkey (default U).
    ///      - Projects a subtle GFL2 holographic beam from lower-right view offset to the exact resolved target
    ///        (never rendered inside PiP OpticCamera scopes), with wall-to-floor NavMesh snap connector,
    ///        hostile/door 3D lock reticles, and dynamic hovered-order area ring preview.
    ///   2. 3D Volumetric Command Zone Beacons:
    ///      - Renders ceiling-clamped center light spires, rotating diamond cores, terrain-conformed ground rings,
    ///        and Sniper Overwatch directional watch-sector arrows for all active &amp; ongoing squad orders.
    ///   3. Zero-DLSS-Ghosting &amp; Zero-GC Architecture:
    ///      - Uses per-camera `CameraEvent.AfterForwardAlpha` CommandBuffers with 2 reusable dynamic `Mesh` buffers
    ///        (front `ZTest LessEqual` + faint through-wall `ZTest Greater`) and cached terrain-conformed rings.
    /// </summary>
    internal sealed class EchelonTacticalVisualizer : IDisposable
    {
        private static readonly int ColorPropId = Shader.PropertyToID("_Color");
        private static readonly int SrcBlendPropId = Shader.PropertyToID("_SrcBlend");
        private static readonly int DstBlendPropId = Shader.PropertyToID("_DstBlend");
        private static readonly int CullPropId = Shader.PropertyToID("_Cull");
        private static readonly int ZWritePropId = Shader.PropertyToID("_ZWrite");
        private static readonly int ZTestPropId = Shader.PropertyToID("_ZTest");

        private sealed class CameraVizState
        {
            public CommandBuffer Buffer;
            public Mesh VisibleMesh;
            public Mesh OccludedMesh;

            public void ClearAndRelease(Camera cam)
            {
                if (cam != null && Buffer != null)
                {
                    try { cam.RemoveCommandBuffer(CameraEvent.AfterForwardAlpha, Buffer); } catch { }
                }
                Buffer?.Release();
                Buffer = null;
                if (VisibleMesh != null) Object.Destroy(VisibleMesh);
                if (OccludedMesh != null) Object.Destroy(OccludedMesh);
                VisibleMesh = null;
                OccludedMesh = null;
            }
        }

        private sealed class MeshBuilder
        {
            public readonly List<Vector3> Verts = new List<Vector3>(1024);
            public readonly List<Color32> Colors = new List<Color32>(1024);
            public readonly List<int> Indices = new List<int>(1536);

            public bool HasGeometry => Verts.Count >= 3 && Indices.Count >= 3;

            public void Clear()
            {
                Verts.Clear();
                Colors.Clear();
                Indices.Clear();
            }

            public void AddQuad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color32 ca, Color32 cb, Color32 cc, Color32 cd)
            {
                int baseIdx = Verts.Count;
                Verts.Add(a);
                Verts.Add(b);
                Verts.Add(c);
                Verts.Add(d);
                Colors.Add(ca);
                Colors.Add(cb);
                Colors.Add(cc);
                Colors.Add(cd);
                Indices.Add(baseIdx);
                Indices.Add(baseIdx + 1);
                Indices.Add(baseIdx + 2);
                Indices.Add(baseIdx);
                Indices.Add(baseIdx + 2);
                Indices.Add(baseIdx + 3);
            }

            public void AddBillboardRibbon(Vector3 p0, Vector3 p1, float halfW0, float halfW1, Color32 c0, Color32 c1, Vector3 camPos)
            {
                Vector3 seg = p1 - p0;
                if (seg.sqrMagnitude < 1e-6f) return;
                Vector3 mid = (p0 + p1) * 0.5f;
                Vector3 viewDir = camPos - mid;
                Vector3 side = Vector3.Cross(seg, viewDir);
                if (side.sqrMagnitude < 1e-6f)
                    side = Vector3.Cross(seg, Vector3.up);
                if (side.sqrMagnitude < 1e-6f)
                    side = Vector3.Cross(seg, Vector3.right);
                side.Normalize();

                AddQuad(
                    p0 - side * halfW0,
                    p0 + side * halfW0,
                    p1 + side * halfW1,
                    p1 - side * halfW1,
                    c0, c0, c1, c1);
            }

            public void UploadTo(Mesh mesh, Vector3 boundsCenter)
            {
                mesh.Clear(false);
                if (!HasGeometry) return;
                mesh.SetVertices(Verts);
                mesh.SetColors(Colors);
                mesh.SetTriangles(Indices, 0, false);
                mesh.bounds = new Bounds(boundsCenter, new Vector3(1200f, 1200f, 1200f));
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
        internal bool ShowBeaconThroughWalls => throughWallsConfig == null || throughWallsConfig.Value;
        private EchelonWheelActionKind lastHoveredAction;

        private EchelonWheelPreviewSnapshot wheelSnap;
        private EchelonAimPreview aimPreview;
        private bool laserActiveThisFrame;

        // Cached IMGUI resources for compact context telemetry pill
        private Texture2D pillBgTex;
        private Texture2D whiteTex;
        private GUIStyle pillLabelStyle;

        internal bool IsEnabled => enabledConfig != null && enabledConfig.Value;

        internal EchelonTacticalVisualizer(ConfigFile config)
        {
            enabledConfig = config.BindLocalized(
                "HUD",
                "EnableCommandVisualizer",
                true,
                "开启准星全息战术指示镭射与命令区域 3D 信标/范围环可视化（纯 HUD 视觉辅助，不影响 AI 感知与潜行）。");

            laserOnWheelConfig = config.BindLocalized(
                "HUD",
                "ShowLaserOnCommandWheel",
                true,
                "长按 Y 打开战术轮盘时自动投射准星全息指示镭射，并按悬停指令实时预览落点、目标与作用范围环。");

            preAimKeyConfig = config.BindLocalized(
                "HUD",
                "PreAimLaserKey",
                new KeyboardShortcut(KeyCode.U),
                "局内战术预瞄指示镭射快捷键（默认 U 键）：下令前可随时开启镭射精准确认腰射落点、门框或敌方目标，再长按 Y 下令。");

            preAimHoldModeConfig = config.BindLocalized(
                "HUD",
                "PreAimLaserHoldMode",
                false,
                "预瞄镭射快捷键模式：关闭 = 单按开关（推荐，按一下开/再按一下关）；开启 = 按住期间生效。");

            throughWallsConfig = config.BindLocalized(
                "HUD",
                "ShowBeaconThroughWalls",
                true,
                "允许 3D 命令中心信标与范围环在墙体后以低透明度穿透显示（亮实线 = 墙前直视，淡虚影 = 墙后/跨楼层）。");

            opacityConfig = config.BindLocalized(
                "HUD",
                "CommandVisualOpacity",
                0.85f,
                new ConfigDescription("战术指示镭射与 3D 命令区域信标的整体透明度（夜视仪环境下可按需调低）。", new AcceptableValueRange<float>(0.25f, 1.0f)));

            enabledConfig.SettingChanged += (_, __) =>
            {
                if (!enabledConfig.Value)
                {
                    preAimToggledOn = false;
                    ClearAllCameraBuffers();
                }
            };

            _preCullCb = (Camera.CameraCallback)OnCameraPreCull;
            Camera.onPreCull += _preCullCb;
        }
        private Camera.CameraCallback _preCullCb;

        internal void Tick(bool battleRaid, Player mainPlayer)
        {
            inBattleRaid = battleRaid && mainPlayer != null && mainPlayer.HealthController != null && mainPlayer.HealthController.IsAlive;
            cachedMainPlayer = inBattleRaid ? mainPlayer : null;

            if (!inBattleRaid || !IsEnabled || EchelonRuntime.ActiveMembers.Count == 0 || EchelonRuntime.IsCommanderDowned)
            {
                preAimToggledOn = false;
                laserActiveThisFrame = false;
                wheelSnap = default;
                aimPreview = default;
                if (cameraStates.Count > 0)
                    ClearAllCameraBuffers();
                if (!inBattleRaid && ringCache.Count > 0)
                    ringCache.Clear();
                return;
            }

            bool uiBlocked = !Application.isFocused || mainPlayer.IsInventoryOpened || WardrobeUI.IsBlockingInput() ||
                             (Cursor.visible && Cursor.lockState != CursorLockMode.Locked);

            // Handle Pre-Aim Laser Hotkey (default U)
            bool holdMode = preAimHoldModeConfig != null && preAimHoldModeConfig.Value;
            bool preAimActive = false;
            if (!uiBlocked && preAimKeyConfig != null && preAimKeyConfig.Value.MainKey != KeyCode.None)
            {
                var sc = preAimKeyConfig.Value;
                if (holdMode)
                {
                    preAimActive = sc.IsPressed();
                }
                else
                {
                    if (sc.IsDown() && Time.unscaledTime - lastPreAimToggleAt >= 0.20f)
                    {
                        lastPreAimToggleAt = Time.unscaledTime;
                        preAimToggledOn = !preAimToggledOn;
                        EchelonRaidManager.NotificationManagerClass_Notify(
                            preAimToggledOn
                                ? ExiliumLanguage.Choice("【战术指示器】预瞄镭射：已开启（对准目标后长按 Y 下令，再按一次关闭）", "Aim preview on · Hold Y for orders, press again to hide")
                                : ExiliumLanguage.Choice("【战术指示器】预瞄镭射：已关闭", "Aim preview off"));
                    }
                    preAimActive = preAimToggledOn;
                }
            }
            else if (uiBlocked)
            {
                preAimActive = false;
            }

            EchelonRaidManager.TryGetWheelPreview(out wheelSnap);
            bool wheelLaser = wheelSnap.WheelOpen && (laserOnWheelConfig == null || laserOnWheelConfig.Value);
            laserActiveThisFrame = !uiBlocked && (wheelLaser || preAimActive);

            if (laserActiveThisFrame)
            {
                float now = Time.unscaledTime;
                bool wheelChanged = wheelSnap.WheelOpen != lastWheelOpen ||
                                    wheelSnap.InSubmenu != lastWheelSubmenu ||
                                    wheelSnap.HasHoveredAction != lastHasAction ||
                                    wheelSnap.HoveredAction != lastHoveredAction;
                lastHasAction = wheelSnap.HasHoveredAction;
                lastWheelOpen = wheelSnap.WheelOpen;
                lastWheelSubmenu = wheelSnap.InSubmenu;
                lastHoveredAction = wheelSnap.HoveredAction;

                if (wheelChanged || now >= nextAimSampleAt)
                {
                    // Sample the beam and footprint together, including misses.
                    nextAimSampleAt = now + 0.032f;
                    EchelonWheelActionKind? action = wheelSnap.HasHoveredAction
                        ? wheelSnap.HoveredAction : (EchelonWheelActionKind?)null;
                    EchelonRaidManager.ResolveTacticalAimPreview(mainPlayer, action, out aimPreview);
                }
            }
            else
            {
                aimPreview = default;
                lastWheelOpen = false;
                nextAimSampleAt = 0f;
                lastWheelSubmenu = false;
            }
        }

        private bool EnsureMaterials()
        {
            if (materialsFailed) return false;
            if (visibleMat != null && occludedMat != null) return true;

            Shader sh = Shader.Find("Hidden/Internal-Colored") ?? Shader.Find("Sprites/Default");
            if (sh == null)
            {
                materialsFailed = true;
                return false;
            }

            visibleMat = new Material(sh)
            {
                name = "GFL2_TacticalViz_Visible",
                hideFlags = HideFlags.HideAndDontSave
            };
            visibleMat.SetColor(ColorPropId, Color.white);
            visibleMat.SetInt(SrcBlendPropId, (int)BlendMode.SrcAlpha);
            visibleMat.SetInt(DstBlendPropId, (int)BlendMode.OneMinusSrcAlpha);
            visibleMat.SetInt(CullPropId, (int)CullMode.Off);
            visibleMat.SetInt(ZWritePropId, 0);
            visibleMat.SetInt(ZTestPropId, (int)CompareFunction.LessEqual);

            occludedMat = new Material(sh)
            {
                name = "GFL2_TacticalViz_Occluded",
                hideFlags = HideFlags.HideAndDontSave
            };
            occludedMat.SetColor(ColorPropId, Color.white);
            occludedMat.SetInt(SrcBlendPropId, (int)BlendMode.SrcAlpha);
            occludedMat.SetInt(DstBlendPropId, (int)BlendMode.OneMinusSrcAlpha);
            occludedMat.SetInt(CullPropId, (int)CullMode.Off);
            occludedMat.SetInt(ZWritePropId, 0);
            occludedMat.SetInt(ZTestPropId, (int)CompareFunction.Greater);

            return true;
        }

        private bool HasAnythingToRender()
        {
            if (laserActiveThisFrame && aimPreview.Valid) return true;
            if (EchelonRuntime.ActiveBeacons.Count > 0) return true;
            if (EchelonRuntime.ActiveSweepMode != EchelonSweepMode.None && EchelonRuntime.ActiveSweepRadius > 1f) return true;
            var members = EchelonRuntime.ActiveMembers;
            for (int i = 0; i < members.Count; i++)
            {
                var m = members[i];
                if (m == null || !m.IsAlive || m.IsDowned) continue;
                if (m.Lock == EchelonLock.SniperOverwatch && m.TacticalWaypoint.sqrMagnitude > 0.01f) return true;
                if (m.HasSniperPriorityZone && m.SniperPriorityZonePoint.sqrMagnitude > 0.01f) return true;
            }
            return false;
        }

        private void OnCameraPreCull(Camera cam)
        {
            if (cam == null || SignatureStage.IsStudioCamera(cam) || !inBattleRaid || !IsEnabled || cachedMainPlayer == null ||
                EchelonRuntime.IsCommanderDowned || EchelonRuntime.ActiveMembers.Count == 0)
                return;
            if (!EFT.CameraControl.CameraManager.Exist)
                return;

            var camMgr = EFT.CameraControl.CameraManager.Instance;
            if (camMgr == null) return;
            Camera mainCam = camMgr.Camera;
            Camera opticCam = camMgr.OpticCameraManager != null ? camMgr.OpticCameraManager.Camera : null;
            bool isMainCam = Gfl2Ref.Same(cam, mainCam);
            bool isOpticCam = !isMainCam && Gfl2Ref.Same(cam, opticCam);
            if (!isMainCam && !isOpticCam)
                return;

            if (!HasAnythingToRender())
            {
                if (cameraStates.TryGetValue(cam, out var existing) && existing?.Buffer != null)
                    existing.Buffer.Clear();
                return;
            }

            if (!EnsureMaterials())
                return;

            PruneDeadCameras();

            if (!cameraStates.TryGetValue(cam, out var state) || state == null)
            {
                state = new CameraVizState
                {
                    Buffer = new CommandBuffer { name = isMainCam ? "GFL2_TacticalViz_Main" : "GFL2_TacticalViz_Optic" },
                    VisibleMesh = CreateDynamicMesh("GFL2_TacticalViz_VisMesh"),
                    OccludedMesh = CreateDynamicMesh("GFL2_TacticalViz_OccMesh")
                };
                cam.AddCommandBuffer(CameraEvent.AfterForwardAlpha, state.Buffer);
                cameraStates[cam] = state;
            }

            state.Buffer.Clear();
            visibleBuilder.Clear();
            occludedBuilder.Clear();

            float globalOpacity = opacityConfig != null ? Mathf.Clamp(opacityConfig.Value, 0.25f, 1.0f) : 0.85f;
            bool allowThroughWall = ShowBeaconThroughWalls;
            float wallAlphaMul = allowThroughWall ? 0.24f : 0f;
            float now = Time.unscaledTime;
            Vector3 camPos = cam.transform.position;

            // 1. Live Crosshair Tactical Designator Laser & Dynamic Hovered-Order Preview (MainCam beam; OpticCam target marker only)
            if (laserActiveThisFrame && aimPreview.Valid)
            {
                BuildLaserAndLivePreview(cam, isMainCam, globalOpacity, wallAlphaMul, now);
            }

            // 2. Active Issued Tactical Beacons (center volumetric pillar + terrain-conformed area ring)
            bool hasSweepBeacon = false;
            int overwatchSeats = 0;
            int prioritySeats = 0;
            var beacons = EchelonRuntime.ActiveBeacons;
            for (int i = 0; i < beacons.Count; i++)
            {
                var b = beacons[i];
                if (b == null || now >= b.ExpireUnscaledTime || b.Point.sqrMagnitude < 0.01f)
                    continue;
                if (string.Equals(b.Category, "Sweep", StringComparison.Ordinal)) hasSweepBeacon = true;
                else if (b.Category == "Overwatch") overwatchSeats |= b.SeatMask;
                else if (b.Category == "SniperPriority") prioritySeats |= b.SeatMask;

                float fade = Mathf.Clamp01((b.ExpireUnscaledTime - now) / 0.9f) * globalOpacity;
                float ringRadius = b.RadiusMeters > 0.5f ? b.RadiusMeters : ResolveDefaultRingRadius(b.Category);
                bool wideZone = ringRadius >= 10f;
                float pillarH = wideZone ? 4.2f : 2.6f;

                AddZoneBeacon3D(
                    cacheKey: "beacon_" + i,
                    center: b.Point,
                    radius: ringRadius,
                    pillarHeight: pillarH,
                    baseColor: b.Color,
                    alphaScale: fade,
                    wallAlphaMul: wallAlphaMul,
                    dashedRing: wideZone,
                    rotatingSweepTick: wideZone,
                    camPos: camPos,
                    now: now);
            }

            // 3. Persistent Ongoing AreaSweep Zone (kept subtly visible even after the initial 6s toast beacon fades!)
            if (!hasSweepBeacon && EchelonRuntime.ActiveSweepMode != EchelonSweepMode.None &&
                EchelonRuntime.ActiveSweepRadius > 1f && EchelonRuntime.ActiveSweepCenter.sqrMagnitude > 0.01f)
            {
                float sweepAlpha = (laserActiveThisFrame ? 0.78f : 0.46f) * globalOpacity;
                AddZoneBeacon3D(
                    cacheKey: "active_sweep",
                    center: EchelonRuntime.ActiveSweepCenter,
                    radius: EchelonRuntime.ActiveSweepRadius,
                    pillarHeight: 3.4f,
                    baseColor: new Color(0.28f, 0.92f, 0.72f, 1f),
                    alphaScale: sweepAlpha,
                    wallAlphaMul: wallAlphaMul * 0.75f,
                    dashedRing: true,
                    rotatingSweepTick: true,
                    camPos: camPos,
                    now: now);
            }

            // 4. Deployed / In-Transit Sniper Overwatch Posts (360° directionless) & Persistent Sniper Priority Zones
            var members = EchelonRuntime.ActiveMembers;
            for (int i = 0; i < members.Count; i++)
            {
                var m = members[i];
                if (m == null || !m.IsAlive || m.IsDowned) continue;

                if (m.Lock == EchelonLock.SniperOverwatch && m.TacticalWaypoint.sqrMagnitude > 0.01f)
                {
                    bool inTransit = !m.WaypointAnchorReached;
                    float owAlpha = (inTransit || laserActiveThisFrame ? 0.82f : 0.36f) * globalOpacity;
                    Color owCol = new Color(0.68f, 0.56f, 1.0f, 1f);

                    if ((overwatchSeats & (1 << (m.Seat - 1))) == 0 || !inTransit)
                    {
                        AddZoneBeacon3D(
                            cacheKey: "overwatch_" + m.Seat,
                            center: m.TacticalWaypoint,
                            radius: 1.65f,
                            pillarHeight: inTransit ? 2.6f : 1.5f,
                            baseColor: owCol,
                            alphaScale: owAlpha,
                            wallAlphaMul: wallAlphaMul * 0.7f,
                            dashedRing: false,
                            rotatingSweepTick: false,
                            camPos: camPos,
                            now: now);
                    }
                }
                else if (laserActiveThisFrame && (m.Order == EchelonOrder.HoldPosition || m.Order == EchelonOrder.MoveToPoint))
                {
                    Vector3 anchor = m.Order == EchelonOrder.HoldPosition ? m.HoldAnchor : m.TacticalWaypoint;
                    if (anchor.sqrMagnitude > 0.01f)
                    {
                        Color col = m.Order == EchelonOrder.HoldPosition
                            ? new Color(0.98f, 0.82f, 0.28f, 1f)
                            : new Color(0.35f, 0.88f, 1.0f, 1f);
                        AddGroundRingOnly("anchor_" + m.Seat, anchor, 1.15f, col, 0.42f * globalOpacity, wallAlphaMul * 0.5f, dashed: false, rotatingTick: false, now: now);
                    }
                }

                bool coveredByActiveToast = (prioritySeats & (1 << (m.Seat - 1))) != 0;
                if (!coveredByActiveToast && m.HasSniperPriorityZone &&
                    m.SniperPriorityZonePoint.sqrMagnitude > 0.01f && m.SniperPriorityZoneRadius > 1f)
                {
                    float pzAlpha = (laserActiveThisFrame ? 0.80f : 0.48f) * globalOpacity;
                    AddZoneBeacon3D(
                        cacheKey: "sniper_priority_" + m.Seat,
                        center: m.SniperPriorityZonePoint,
                        radius: m.SniperPriorityZoneRadius,
                        pillarHeight: 3.4f,
                        baseColor: new Color(0.96f, 0.28f, 0.42f, 1f),
                        alphaScale: pzAlpha,
                        wallAlphaMul: wallAlphaMul * 0.75f,
                        dashedRing: true,
                        rotatingSweepTick: true,
                        camPos: camPos,
                        now: now);
                }
            }

            if (occludedBuilder.HasGeometry && allowThroughWall)
            {
                occludedBuilder.UploadTo(state.OccludedMesh, camPos);
                state.Buffer.DrawMesh(state.OccludedMesh, Matrix4x4.identity, occludedMat, 0, 0);
            }
            if (visibleBuilder.HasGeometry)
            {
                visibleBuilder.UploadTo(state.VisibleMesh, camPos);
                state.Buffer.DrawMesh(state.VisibleMesh, Matrix4x4.identity, visibleMat, 0, 0);
            }
        }

        private void BuildLaserAndLivePreview(Camera cam, bool isMainCam, float globalOpacity, float wallAlphaMul, float now)
        {
            ResolvePreviewVisualStyle(
                out Color themeCol,
                out Vector3 zoneCenter,
                out float previewRadius,
                out bool showZoneRing,
                out bool wideZone,
                out bool showWatchArrow,
                out bool showEnemyLock,
                out bool showDoorLock);

            Vector3 camPos = cam.transform.position;
            Vector3 camFwd = cam.transform.forward;
            Vector3 camRight = cam.transform.right;
            Vector3 camUp = cam.transform.up;

            // A second raw physics ray could stop on glass before the selected point.
            Vector3 beamEnd = aimPreview.HasRawHit ? aimPreview.RawHitPoint : aimPreview.ResolvedPoint;
            if (showEnemyLock && aimPreview.AimedEnemy != null)
                beamEnd = aimPreview.EnemyLockPoint;
            else if (showDoorLock && aimPreview.AimedDoor != null)
                beamEnd = aimPreview.AimedDoor.transform.position + Vector3.up * 1.05f;

            float pulse = 0.5f + 0.5f * Mathf.Sin(now * 6.0f);

            // 1. Tactical Designator Laser Beam (Main Camera ONLY - never clutter PiP OpticCamera!)
            if (isMainCam)
            {
                // Offset subtly to lower-right of view (tactical wrist/shoulder designator feel, never clips near plane center)
                Vector3 beamStart = camPos + camRight * 0.13f - camUp * 0.10f + camFwd * 0.38f;
                Vector3 toEnd = beamEnd - beamStart;
                float beamLen = toEnd.magnitude;
                if (beamLen > 0.35f)
                {
                    Vector3 midPt = Vector3.Lerp(beamStart, beamEnd, 0.35f);
                    float farHalfW = Mathf.Clamp(0.0055f + beamLen * 0.00042f, 0.0055f, 0.032f);
                    float glowFarHalfW = farHalfW * 2.8f;

                    // Outer soft holographic sheath (fades in smoothly away from camera)
                    Color32 g0 = ToCol32(themeCol, 0.02f * globalOpacity);
                    Color32 g1 = ToCol32(themeCol, 0.22f * globalOpacity);
                    Color32 g2 = ToCol32(themeCol, (0.30f + 0.10f * pulse) * globalOpacity);
                    visibleBuilder.AddBillboardRibbon(beamStart, midPt, 0.004f, glowFarHalfW * 0.72f, g0, g1, camPos);
                    visibleBuilder.AddBillboardRibbon(midPt, beamEnd, glowFarHalfW * 0.72f, glowFarHalfW, g1, g2, camPos);

                    // Crisp bright inner laser core
                    Color32 coreCol = Color.Lerp(themeCol, Color.white, 0.55f);
                    Color32 c0 = ToCol32(coreCol, 0.06f * globalOpacity);
                    Color32 c1 = ToCol32(coreCol, 0.58f * globalOpacity);
                    Color32 c2 = ToCol32(coreCol, (0.86f + 0.12f * pulse) * globalOpacity);
                    visibleBuilder.AddBillboardRibbon(beamStart, midPt, 0.0018f, farHalfW * 0.78f, c0, c1, camPos);
                    visibleBuilder.AddBillboardRibbon(midPt, beamEnd, farHalfW * 0.78f, farHalfW, c1, c2, camPos);
                }

                // Crisp impact dot / micro diamond right on the laser hit point
                float hitDist = Vector3.Distance(camPos, beamEnd);
                float dotR = Mathf.Clamp(0.045f + hitDist * 0.0032f, 0.045f, 0.26f);
                AddBillboardDiamond(visibleBuilder, beamEnd, dotR, dotR * 0.24f, Color.Lerp(themeCol, Color.white, 0.45f), 0.92f * globalOpacity, camPos, camRight, camUp);
            }

            // 2. Context-specific 3D Target Lock Reticle (Enemy or Door)
            if (showEnemyLock && aimPreview.AimedEnemy != null)
            {
                Vector3 lockPoint = aimPreview.EnemyLockPoint;
                float d = Vector3.Distance(camPos, lockPoint);
                float lockR = Mathf.Clamp(0.32f + d * 0.006f, 0.32f, 0.95f) * (0.94f + 0.08f * pulse);
                float thick = Mathf.Clamp(0.022f + d * 0.0012f, 0.022f, 0.09f);
                AddBillboardDiamond(visibleBuilder, lockPoint, lockR, thick, themeCol, 0.95f * globalOpacity, camPos, camRight, camUp);
                if (wallAlphaMul > 0.01f)
                    AddBillboardDiamond(occludedBuilder, lockPoint, lockR, thick, themeCol, 0.35f * globalOpacity, camPos, camRight, camUp);
                if (!showZoneRing) return;
            }

            if (showDoorLock && aimPreview.AimedDoor != null)
            {
                Vector3 doorPos = aimPreview.AimedDoor.transform.position + Vector3.up * 1.05f;
                float d = Vector3.Distance(camPos, doorPos);
                float lockR = Mathf.Clamp(0.36f + d * 0.005f, 0.36f, 0.85f) * (0.95f + 0.06f * pulse);
                float thick = Mathf.Clamp(0.024f + d * 0.0010f, 0.024f, 0.08f);
                AddBillboardDiamond(visibleBuilder, doorPos, lockR, thick, themeCol, 0.94f * globalOpacity, camPos, camRight, camUp);
                if (wallAlphaMul > 0.01f)
                    AddBillboardDiamond(occludedBuilder, doorPos, lockR, thick, themeCol, 0.30f * globalOpacity, camPos, camRight, camUp);
            }

            // 3. Wall-to-Floor NavMesh Snap Connector (dashed line from live laser tip to actual floor destination)
            if (isMainCam && aimPreview.HasRawHit && aimPreview.SnappedFromWall && !showEnemyLock)
            {
                Vector3 a = beamEnd;
                Vector3 b = aimPreview.ResolvedPoint + Vector3.up * 0.08f;
                int dashes = 6;
                Color32 dashCol = ToCol32(themeCol, 0.65f * globalOpacity);
                for (int s = 0; s < dashes; s++)
                {
                    float t0 = s / (float)dashes;
                    float t1 = (s + 0.55f) / (float)dashes;
                    visibleBuilder.AddBillboardRibbon(
                        Vector3.Lerp(a, b, t0),
                        Vector3.Lerp(a, b, t1),
                        0.016f, 0.016f, dashCol, dashCol, camPos);
                }
            }

            // 4. Live Zone Ring & Center Micro-Spire Preview at Resolved Destination
            if (showZoneRing && zoneCenter.sqrMagnitude > 0.01f)
            {
                AddZoneBeacon3D(
                    cacheKey: "live_preview",
                    center: zoneCenter,
                    radius: previewRadius,
                    pillarHeight: wideZone ? 2.8f : 1.55f,
                    baseColor: themeCol,
                    alphaScale: (0.76f + 0.14f * pulse) * globalOpacity,
                    wallAlphaMul: wallAlphaMul * 0.8f,
                    dashedRing: wideZone,
                    rotatingSweepTick: wideZone,
                    camPos: camPos,
                    now: now);

                if (showWatchArrow)
                {
                    Vector3 flatFwd = new Vector3(camFwd.x, 0f, camFwd.z);
                    if (flatFwd.sqrMagnitude > 0.001f)
                    {
                        flatFwd.Normalize();
                        AddWatchDirectionArrow(zoneCenter, flatFwd, 4.2f, themeCol, 0.85f * globalOpacity, wallAlphaMul * 0.7f);
                    }
                }
            }
        }

        private void ResolvePreviewVisualStyle(
            out Color themeCol,
            out Vector3 zoneCenter,
            out float radius,
            out bool showZoneRing,
            out bool wideZone,
            out bool showWatchArrow,
            out bool showEnemyLock,
            out bool showDoorLock)
        {
            themeCol = new Color(0.26f, 0.84f, 1.0f, 1f); // GFL2 Elmo Cyan default
            zoneCenter = aimPreview.ResolvedPoint;
            radius = 1.55f;
            showZoneRing = true;
            wideZone = false;
            showWatchArrow = false;
            showEnemyLock = false;
            showDoorLock = false;

            // In Pre-Aim or Wheel Level-1: show smart contextual highlight (enemy > door > nav ground point)
            if (!wheelSnap.WheelOpen || !wheelSnap.InSubmenu || !wheelSnap.HasHoveredAction)
            {
                if (aimPreview.AimedEnemy != null)
                {
                    themeCol = new Color(1.0f, 0.30f, 0.24f, 1f);
                    showEnemyLock = true;
                    showZoneRing = false;
                }
                else if (aimPreview.AimedDoor != null)
                {
                    themeCol = new Color(1.0f, 0.60f, 0.18f, 1f);
                    showDoorLock = true;
                    radius = 1.4f;
                }
                return;
            }

            switch (wheelSnap.HoveredAction)
            {
                case EchelonWheelActionKind.SweepAtPoint:
                    themeCol = new Color(0.28f, 0.92f, 0.72f, 1f);
                    radius = EchelonTacticalSight.PointRadius;
                    wideZone = true;
                    break;

                case EchelonWheelActionKind.SweepAroundPlayer:
                    themeCol = new Color(0.28f, 0.92f, 0.72f, 1f);
                    zoneCenter = cachedMainPlayer != null ? cachedMainPlayer.Position : aimPreview.ResolvedPoint;
                    radius = EchelonTacticalSight.AroundRadius;
                    wideZone = true;
                    break;

                case EchelonWheelActionKind.PushAssault:
                    themeCol = new Color(1.0f, 0.45f, 0.22f, 1f);
                    radius = 6.5f;
                    break;

                case EchelonWheelActionKind.MoveToPoint:
                    themeCol = new Color(0.35f, 0.88f, 1.0f, 1f);
                    radius = 2.2f;
                    break;

                case EchelonWheelActionKind.HoldPosition:
                    themeCol = new Color(0.98f, 0.82f, 0.28f, 1f);
                    zoneCenter = cachedMainPlayer != null ? cachedMainPlayer.Position : aimPreview.ResolvedPoint;
                    radius = 2.2f;
                    break;

                case EchelonWheelActionKind.SniperOverwatch:
                    themeCol = new Color(0.68f, 0.56f, 1.0f, 1f);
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
                    themeCol = new Color(0.66f, 0.88f, 1.0f, 1f);
                    radius = 4.5f;
                    break;

                case EchelonWheelActionKind.BreachOrGrenade:
                    if (aimPreview.AimedDoor != null)
                    {
                        themeCol = new Color(1.0f, 0.55f, 0.16f, 1f);
                        showDoorLock = true;
                        zoneCenter = aimPreview.AimedDoor.transform.position;
                        radius = 1.5f;
                    }
                    else
                    {
                        themeCol = new Color(1.0f, 0.38f, 0.18f, 1f);
                        radius = 5.0f;
                    }
                    break;

                case EchelonWheelActionKind.FocusOrSuppress:
                    if (aimPreview.AimedEnemy != null)
                    {
                        themeCol = new Color(1.0f, 0.26f, 0.22f, 1f);
                        showEnemyLock = true;
                        showZoneRing = false;
                    }
                    else
                    {
                        themeCol = new Color(1.0f, 0.60f, 0.16f, 1f);
                        radius = 2.8f;
                    }
                    break;

                case EchelonWheelActionKind.Regroup:
                case EchelonWheelActionKind.RequestMedic:
                case EchelonWheelActionKind.RequestSupply:
                case EchelonWheelActionKind.GuardSniper:
                case EchelonWheelActionKind.HoldFire:
                case EchelonWheelActionKind.ReturnFire:
                case EchelonWheelActionKind.WeaponsFree:
                    themeCol = new Color(0.45f, 0.88f, 0.76f, 1f);
                    showZoneRing = false;
                    break;
            }
        }

        private static float ResolveDefaultRingRadius(string category)
        {
            if (string.IsNullOrEmpty(category)) return 1.8f;
            switch (category)
            {
                case "Assault": return 6.5f;
                case "Smoke": return 4.5f;
                case "Grenade": return 5.0f;
                case "Combat": return 2.6f;
                case "Move":
                case "Hold":
                case "Flank": return 2.2f;
                case "Overwatch": return 1.8f;
                case "SniperPriority": return 16f;
                case "Door": return 1.4f;
                default: return 1.8f;
            }
        }

        private CachedRingSample GetOrSampleTerrainRing(string cacheKey, Vector3 center, float radius, int segments, float maxPillarHeight, float now)
        {
            bool isLive = string.Equals(cacheKey, "live_preview", StringComparison.Ordinal);
            float ttl = isLive ? 0.07f : 1.5f;
            float moveThresholdSq = isLive ? 0.04f : 0.09f;

            if (ringCache.TryGetValue(cacheKey, out var cached) &&
                cached != null &&
                cached.Segments == segments &&
                Mathf.Abs(cached.Radius - radius) < 0.05f &&
                (cached.Center - center).sqrMagnitude <= moveThresholdSq &&
                (now - cached.SampledAt) < ttl)
            {
                return cached;
            }

            if (cached == null || cached.Segments != segments)
            {
                cached = new CachedRingSample
                {
                    Segments = segments,
                    Points = new Vector3[segments],
                    Radials = new Vector3[segments]
                };
                ringCache[cacheKey] = cached;
            }

            cached.Center = center;
            cached.Radius = radius;
            cached.SampledAt = now;

            int wallMask = EchelonTacticalSight.SolidMask;

            // Clamp beacon spire height to ceiling so indoor beacons never poke into upper floors
            float ceilH = maxPillarHeight;
            if (Physics.Raycast(center + Vector3.up * 0.25f, Vector3.up, out RaycastHit ceilHit, maxPillarHeight + 0.2f, wallMask, QueryTriggerInteraction.Ignore))
                ceilH = Mathf.Clamp(ceilHit.distance - 0.15f, 0.65f, maxPillarHeight);
            cached.CeilingHeight = ceilH;

            float step = (Mathf.PI * 2f) / segments;
            for (int i = 0; i < segments; i++)
            {
                float ang = i * step;
                float cos = Mathf.Cos(ang);
                float sin = Mathf.Sin(ang);
                var radial = new Vector3(cos, 0f, sin);
                cached.Radials[i] = radial;

                // Sweep rings show the near boundary of rooms, even when a window
                // allows the commander to designate a separate zone on the far side.
                float extent = radius;
                if (radius >= EchelonTacticalSight.AroundRadius &&
                    Physics.Raycast(center + Vector3.up, radial, out var boundary, radius, wallMask, QueryTriggerInteraction.Ignore))
                    extent = Mathf.Max(0.1f, boundary.distance - .15f);
                Vector3 sampleXZ = center + radial * extent;
                float y = center.y + 0.06f;
                if (Physics.Raycast(new Vector3(sampleXZ.x, center.y + 1.85f, sampleXZ.z), Vector3.down, out RaycastHit floorHit, 4.4f, wallMask, QueryTriggerInteraction.Ignore))
                {
                    if (Mathf.Abs(floorHit.point.y - center.y) <= 2.35f)
                        y = floorHit.point.y + 0.06f;
                }
                cached.Points[i] = new Vector3(sampleXZ.x, y, sampleXZ.z);
            }

            return cached;
        }

        private void AddZoneBeacon3D(
            string cacheKey,
            Vector3 center,
            float radius,
            float pillarHeight,
            Color baseColor,
            float alphaScale,
            float wallAlphaMul,
            bool dashedRing,
            bool rotatingSweepTick,
            Vector3 camPos,
            float now)
        {
            int segments = radius >= 12f ? 64 : (radius >= 4f ? 40 : 28);
            var sample = GetOrSampleTerrainRing(cacheKey, center, radius, segments, pillarHeight, now);
            float pulse = 0.5f + 0.5f * Mathf.Sin(now * 4.2f);
            float dist = Vector3.Distance(camPos, center);

            // 1. Center Volumetric Light Pillar (camera-facing vertical billboard + bright inner needle)
            float h = sample.CeilingHeight;
            Vector3 basePt = center + Vector3.up * 0.04f;
            Vector3 midPt = basePt + Vector3.up * Mathf.Min(0.65f, h * 0.35f);
            Vector3 topPt = basePt + Vector3.up * h;

            Vector3 toCamFlat = camPos - center;
            toCamFlat.y = 0f;
            Vector3 side = toCamFlat.sqrMagnitude > 1e-4f
                ? Vector3.Cross(Vector3.up, toCamFlat.normalized)
                : Vector3.right;

            float distWidthScale = Mathf.Clamp(1f + dist * 0.008f, 1f, 2.2f);
            float outerW = 0.075f * distWidthScale;
            float coreW = 0.022f * distWidthScale;

            Color brightCore = Color.Lerp(baseColor, Color.white, 0.50f);

            // Visible pillar pass
            AddVerticalPillar(visibleBuilder, basePt, midPt, topPt, side, outerW, coreW, baseColor, brightCore, alphaScale * (0.82f + 0.14f * pulse));
            // Through-wall pillar pass
            if (wallAlphaMul > 0.01f)
                AddVerticalPillar(occludedBuilder, basePt, midPt, topPt, side, outerW * 0.85f, coreW, baseColor, brightCore, alphaScale * wallAlphaMul);

            // 2. Floating Bobbing Center Diamond at y + 0.62m
            float bobY = Mathf.Min(h * 0.45f, 0.62f + Mathf.Sin(now * 3.4f) * 0.07f);
            Vector3 diamondCenter = center + Vector3.up * bobY;
            float diaR = Mathf.Clamp(0.14f + dist * 0.0032f, 0.14f, 0.42f);
            float diaThick = Mathf.Clamp(0.024f + dist * 0.0008f, 0.024f, 0.07f);
            Vector3 up = Vector3.up;
            AddBillboardDiamond(visibleBuilder, diamondCenter, diaR, diaThick, brightCore, alphaScale * 0.95f, camPos, side, up);
            if (wallAlphaMul > 0.01f)
                AddBillboardDiamond(occludedBuilder, diamondCenter, diaR, diaThick, baseColor, alphaScale * wallAlphaMul * 1.15f, camPos, side, up);

            // 3. Ground Center Crosshair Ticks (4 crisp radial bars right at center)
            float crossInner = 0.14f;
            float crossOuter = Mathf.Min(radius * 0.55f, 0.62f);
            float crossHalfW = 0.026f * distWidthScale;
            Color32 crossVis = ToCol32(brightCore, alphaScale * 0.82f);
            Color32 crossOcc = ToCol32(baseColor, alphaScale * wallAlphaMul);
            for (int c = 0; c < 4; c++)
            {
                float a = c * (Mathf.PI * 0.5f);
                Vector3 dDir = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                Vector3 pDir = new Vector3(-dDir.z, 0f, dDir.x) * crossHalfW;
                Vector3 pA = center + Vector3.up * 0.06f + dDir * crossInner;
                Vector3 pB = center + Vector3.up * 0.06f + dDir * crossOuter;
                visibleBuilder.AddQuad(pA - pDir, pA + pDir, pB + pDir, pB - pDir, crossVis, crossVis, crossVis, crossVis);
                if (wallAlphaMul > 0.01f)
                    occludedBuilder.AddQuad(pA - pDir, pA + pDir, pB + pDir, pB - pDir, crossOcc, crossOcc, crossOcc, crossOcc);
            }

            // 4. Perimeter Terrain-Conformed Area Ring
            AddRingGeometryFromSample(sample, baseColor, alphaScale, wallAlphaMul, dashedRing, rotatingSweepTick, dist, now);

            // For wide AreaSweep zones, also draw a subtle compact inner anchor ring (r=1.8m) around the center spire
            if (radius >= 12f)
            {
                AddGroundRingOnly(cacheKey + "_inner", center, 1.85f, baseColor, alphaScale * 0.65f, wallAlphaMul * 0.7f, dashed: false, rotatingTick: false, now: now);
            }
        }

        private void AddGroundRingOnly(string cacheKey, Vector3 center, float radius, Color baseColor, float alphaScale, float wallAlphaMul, bool dashed, bool rotatingTick, float now)
        {
            int segments = radius >= 12f ? 64 : (radius >= 4f ? 40 : 28);
            var sample = GetOrSampleTerrainRing(cacheKey, center, radius, segments, 1.5f, now);
            AddRingGeometryFromSample(sample, baseColor, alphaScale, wallAlphaMul, dashed, rotatingTick, 18f, now);
        }

        private void AddRingGeometryFromSample(
            CachedRingSample sample,
            Color baseColor,
            float alphaScale,
            float wallAlphaMul,
            bool dashed,
            bool rotatingTick,
            float distToCenter,
            float now)
        {
            int n = sample.Segments;
            var pts = sample.Points;
            var rads = sample.Radials;

            float baseHalfW = sample.Radius >= 12f
                ? Mathf.Clamp(0.095f + distToCenter * 0.0018f, 0.095f, 0.24f)
                : Mathf.Clamp(0.036f + distToCenter * 0.0012f, 0.036f, 0.11f);

            float scanPhase = rotatingTick ? (now * 0.55f) % 1f : -1f;
            Color brightCol = Color.Lerp(baseColor, Color.white, 0.45f);

            for (int i = 0; i < n; i++)
            {
                if (dashed && (i % 4 == 3)) continue; // 3-on / 1-off sleek tactical dash pattern

                int next = (i + 1) % n;
                Vector3 p0 = pts[i];
                Vector3 p1 = pts[next];
                // Guard against extreme vertical cliff discontinuity
                if (Mathf.Abs(p1.y - p0.y) > 2.4f) continue;

                float segAlpha = 0.72f;
                Color segCol = baseColor;
                if (rotatingTick)
                {
                    float frac = i / (float)n;
                    float dPhase = Mathf.Abs(Mathf.DeltaAngle(frac * 360f, scanPhase * 360f)) / 180f;
                    if (dPhase < 0.12f)
                    {
                        float boost = 1f - dPhase / 0.12f;
                        segCol = Color.Lerp(baseColor, brightCol, boost * 0.85f);
                        segAlpha = Mathf.Lerp(0.72f, 1.0f, boost);
                    }
                }

                Vector3 r0 = rads[i] * baseHalfW;
                Vector3 r1 = rads[next] * baseHalfW;
                Color32 visC = ToCol32(segCol, alphaScale * segAlpha);
                visibleBuilder.AddQuad(p0 - r0, p0 + r0, p1 + r1, p1 - r1, visC, visC, visC, visC);

                if (wallAlphaMul > 0.01f)
                {
                    Color32 occC = ToCol32(baseColor, alphaScale * wallAlphaMul * 0.85f);
                    occludedBuilder.AddQuad(p0 - r0, p0 + r0, p1 + r1, p1 - r1, occC, occC, occC, occC);
                }

                // 4 cardinal inward perimeter ticks (N / E / S / W)
                if ((i % (n / 4)) == 0)
                {
                    float tickLen = Mathf.Clamp(sample.Radius * 0.14f, 0.28f, 1.6f);
                    Vector3 perp = new Vector3(-rads[i].z, 0f, rads[i].x) * (baseHalfW * 0.85f);
                    Vector3 tOut = p0;
                    Vector3 tIn = p0 - rads[i] * tickLen;
                    Color32 tickVis = ToCol32(brightCol, alphaScale * 0.82f);
                    visibleBuilder.AddQuad(tOut - perp, tOut + perp, tIn + perp, tIn - perp, tickVis, tickVis, tickVis, tickVis);
                }
            }
        }

        private void AddWatchDirectionArrow(Vector3 origin, Vector3 flatDir, float length, Color col, float alphaScale, float wallAlphaMul)
        {
            Vector3 p0 = origin + Vector3.up * 0.08f + flatDir * 0.55f;
            Vector3 tip = origin + Vector3.up * 0.08f + flatDir * length;
            Vector3 right = new Vector3(-flatDir.z, 0f, flatDir.x);

            Color32 shaftStart = ToCol32(col, alphaScale * 0.85f);
            Color32 shaftEnd = ToCol32(Color.Lerp(col, Color.white, 0.45f), alphaScale * 0.95f);
            float halfW = 0.045f;

            // Main center aiming shaft
            visibleBuilder.AddQuad(p0 - right * halfW, p0 + right * halfW, tip + right * (halfW * 0.55f), tip - right * (halfW * 0.55f),
                shaftStart, shaftStart, shaftEnd, shaftEnd);

            // Arrowhead chevron wings
            Vector3 wingBase = tip - flatDir * 0.65f;
            Vector3 wingL = wingBase - right * 0.42f;
            Vector3 wingR = wingBase + right * 0.42f;
            Vector3 wOff = flatDir * 0.08f;
            visibleBuilder.AddQuad(tip, tip - wOff, wingL - wOff, wingL, shaftEnd, shaftEnd, shaftStart, shaftStart);
            visibleBuilder.AddQuad(tip, wingR, wingR - wOff, tip - wOff, shaftEnd, shaftStart, shaftStart, shaftEnd);

            // Subtle ±26 deg firing-cone sector boundary rays
            Color32 cone0 = ToCol32(col, alphaScale * 0.50f);
            Color32 cone1 = ToCol32(col, 0.03f * alphaScale);
            for (int s = -1; s <= 1; s += 2)
            {
                Vector3 cDir = Quaternion.Euler(0f, s * 26f, 0f) * flatDir;
                Vector3 cRight = new Vector3(-cDir.z, 0f, cDir.x) * 0.025f;
                Vector3 cStart = origin + Vector3.up * 0.08f + cDir * 0.85f;
                Vector3 cEnd = origin + Vector3.up * 0.08f + cDir * (length * 0.92f);
                visibleBuilder.AddQuad(cStart - cRight, cStart + cRight, cEnd + cRight, cEnd - cRight, cone0, cone0, cone1, cone1);
            }

            if (wallAlphaMul > 0.01f)
            {
                Color32 occ = ToCol32(col, alphaScale * wallAlphaMul);
                occludedBuilder.AddQuad(p0 - right * halfW, p0 + right * halfW, tip + right * (halfW * 0.55f), tip - right * (halfW * 0.55f), occ, occ, occ, occ);
            }
        }

        private static void AddVerticalPillar(
            MeshBuilder builder,
            Vector3 basePt,
            Vector3 midPt,
            Vector3 topPt,
            Vector3 side,
            float outerW,
            float coreW,
            Color outerCol,
            Color coreCol,
            float alpha)
        {
            if (alpha <= 0.005f) return;

            // Outer soft volumetric sheath
            Color32 oBase = ToCol32(outerCol, alpha * 0.42f);
            Color32 oMid = ToCol32(outerCol, alpha * 0.24f);
            Color32 oTop = ToCol32(outerCol, 0f);
            builder.AddQuad(basePt - side * outerW, basePt + side * outerW, midPt + side * (outerW * 0.72f), midPt - side * (outerW * 0.72f), oBase, oBase, oMid, oMid);
            builder.AddQuad(midPt - side * (outerW * 0.72f), midPt + side * (outerW * 0.72f), topPt + side * (outerW * 0.28f), topPt - side * (outerW * 0.28f), oMid, oMid, oTop, oTop);

            // Crisp inner holographic needle
            Color32 cBase = ToCol32(coreCol, alpha * 0.92f);
            Color32 cMid = ToCol32(coreCol, alpha * 0.58f);
            Color32 cTop = ToCol32(coreCol, 0f);
            builder.AddQuad(basePt - side * coreW, basePt + side * coreW, midPt + side * (coreW * 0.8f), midPt - side * (coreW * 0.8f), cBase, cBase, cMid, cMid);
            builder.AddQuad(midPt - side * (coreW * 0.8f), midPt + side * (coreW * 0.8f), topPt + side * (coreW * 0.3f), topPt - side * (coreW * 0.3f), cMid, cMid, cTop, cTop);
        }

        private static void AddBillboardDiamond(
            MeshBuilder builder,
            Vector3 center,
            float radius,
            float thickness,
            Color col,
            float alpha,
            Vector3 camPos,
            Vector3 right,
            Vector3 up)
        {
            if (alpha <= 0.005f) return;
            Vector3 top = center + up * radius;
            Vector3 bot = center - up * radius;
            Vector3 lft = center - right * radius;
            Vector3 rgt = center + right * radius;

            float hw = thickness * 0.5f;
            Color32 c = ToCol32(col, alpha);
            builder.AddBillboardRibbon(top, rgt, hw, hw, c, c, camPos);
            builder.AddBillboardRibbon(rgt, bot, hw, hw, c, c, camPos);
            builder.AddBillboardRibbon(bot, lft, hw, hw, c, c, camPos);
            builder.AddBillboardRibbon(lft, top, hw, hw, c, c, camPos);
        }

        internal void DrawGui()
        {
            if (Event.current == null || Event.current.type != EventType.Repaint) return;
            if (!inBattleRaid || !IsEnabled || !laserActiveThisFrame || cachedMainPlayer == null ||
                (!aimPreview.Valid && aimPreview.Failure == null))
                return;

            var cam = EFT.CameraControl.CameraManager.Exist ? EFT.CameraControl.CameraManager.Instance.Camera : Camera.main;
            if (cam == null) return;

            EnsureGuiResources();

            ResolvePreviewVisualStyle(
                out Color themeCol,
                out Vector3 zoneCenter,
                out float previewRadius,
                out bool showZoneRing,
                out _,
                out bool showWatchArrow,
                out bool showEnemyLock,
                out bool showDoorLock);

            string hex = ColorUtility.ToHtmlStringRGB(themeCol);
            string text;
            if (aimPreview.Failure != null)
            {
                themeCol = new Color(1f, 0.52f, 0.2f, 1f);
                text = $"<color=#FDBA74>{aimPreview.Failure}</color>";
            }
            else if (wheelSnap.WheelOpen && wheelSnap.InSubmenu && wheelSnap.HasHoveredAction &&
                wheelSnap.HoveredAction == EchelonWheelActionKind.SniperPriorityZone)
            {
                float d = Vector3.Distance(cachedMainPlayer.Position, zoneCenter);
                string lockTag = showEnemyLock && aimPreview.AimedEnemy != null ? ExiliumLanguage.Choice(" · 锁定敌方区域", " · Zone locked") : ExiliumLanguage.Choice(" · 仅点杀区域真敌", " · Enemies only");
                text = $"<color=#{hex}>🎯 {EchelonWheelText.Label(wheelSnap.HoveredLabel)}</color> <color=#CBD5E1>R{previewRadius:F0}m</color>  <color=#F8FAFC>{d:F0}m</color><color=#94A3B8>{lockTag}</color>";
            }
            else if (showEnemyLock && aimPreview.AimedEnemy != null)
            {
                float d = Vector3.Distance(cachedMainPlayer.Position, aimPreview.AimedEnemy.Position);
                string actionTag = wheelSnap.WheelOpen ? ExiliumLanguage.Choice("集火标靶", "Focus fire") : ExiliumLanguage.Choice("长按 Y 集火打击", "Hold Y to focus");
                text = $"<color=#{hex}>{ExiliumLanguage.Choice("🎯 敌方目标锁定", "Target locked")}</color>  <color=#F8FAFC>{d:F0}m</color>  <color=#94A3B8>· {actionTag}</color>";
            }
            else if (showDoorLock && aimPreview.AimedDoor != null)
            {
                float d = Vector3.Distance(cachedMainPlayer.Position, aimPreview.AimedDoor.transform.position);
                string stateTag = aimPreview.AimedDoor.DoorState == EDoorState.Locked
                    ? ExiliumLanguage.Choice("已上锁", "Locked")
                    : (aimPreview.AimedDoor.DoorState == EDoorState.Open ? ExiliumLanguage.Choice("已开启", "Open") : ExiliumLanguage.Choice("可破门/开门", "Breach / Open"));
                text = $"<color=#{hex}>{ExiliumLanguage.Choice("🚪 战术门", "Door")} ({stateTag})</color>  <color=#F8FAFC>{d:F0}m</color>";
            }
            else if (wheelSnap.WheelOpen && wheelSnap.InSubmenu && wheelSnap.HasHoveredAction)
            {
                float d = Vector3.Distance(cachedMainPlayer.Position, zoneCenter);
                string radTag = showZoneRing && previewRadius >= 4f ? $" <color=#CBD5E1>R{previewRadius:F0}m</color>" : "";
                string extra = wheelSnap.HoveredAction == EchelonWheelActionKind.SniperOverwatch
                    ? ExiliumLanguage.Choice(" · 360°全向警戒", " · 360°")
                    : (showWatchArrow ? ExiliumLanguage.Choice(" · 含架枪监控扇区", " · Overwatch") : (aimPreview.SnappedFromWall ? ExiliumLanguage.Choice(" · 已贴地修正", " · Grounded") : ""));
                text = $"<color=#{hex}>⌖ {EchelonWheelText.Label(wheelSnap.HoveredLabel)}</color>{radTag}  <color=#F8FAFC>{d:F0}m</color><color=#94A3B8>{extra}</color>";
            }
            else
            {
                string snapTag = aimPreview.SnappedFromWall ? ExiliumLanguage.Choice(" · 贴地落位", " · Grounded") : "";
                string hint = wheelSnap.WheelOpen ? ExiliumLanguage.Choice("选择指挥对象", "Select unit") : ExiliumLanguage.Choice("长按 Y 下令 / U 关闭", "Hold Y · U to hide");
                text = $"<color=#{hex}>{ExiliumLanguage.Choice("⌖ 战术指示点", "Aim point")}</color>  <color=#F8FAFC>{aimPreview.DistanceMeters:F0}m</color><color=#94A3B8>{snapTag} · {hint}</color>";
            }

            float sw = Screen.width;
            float sh = Screen.height;
            float pillW = ExiliumLanguage.Active ? 380f : 316f;
            float pillH = 26f;
            float x, y;

            if (wheelSnap.WheelOpen)
            {
                // Place cleanly above the Command Wheel so it never collides with radial buttons
                x = sw * 0.5f - pillW * 0.5f;
                y = sh * 0.53f - 232f;
                if (y < 36f) y = 36f;
            }
            else
            {
                // Pre-Aim mode: subtle tiny crosshair center pip + clean telemetry pill just below center
                float cx = sw * 0.5f;
                float cy = sh * 0.5f;
                Color prev = GUI.color;
                GUI.color = new Color(themeCol.r, themeCol.g, themeCol.b, 0.85f);
                GUI.DrawTexture(new Rect(cx - 1.5f, cy - 1.5f, 3f, 3f), whiteTex);
                GUI.DrawTexture(new Rect(cx - 10f, cy - 0.5f, 5f, 1f), whiteTex);
                GUI.DrawTexture(new Rect(cx + 5f, cy - 0.5f, 5f, 1f), whiteTex);
                GUI.DrawTexture(new Rect(cx - 0.5f, cy - 10f, 1f, 5f), whiteTex);
                GUI.DrawTexture(new Rect(cx - 0.5f, cy + 5f, 1f, 5f), whiteTex);
                GUI.color = prev;

                x = cx - pillW * 0.5f;
                y = cy + 28f;
            }

            var rect = new Rect(x, y, pillW, pillH);
            GUI.DrawTexture(rect, pillBgTex);
            Color oldCol = GUI.color;
            GUI.color = new Color(themeCol.r, themeCol.g, themeCol.b, 0.85f);
            GUI.DrawTexture(new Rect(rect.x, rect.y, 3f, rect.height), whiteTex);
            GUI.DrawTexture(new Rect(rect.x, rect.yMax - 1f, rect.width, 1f), whiteTex);
            GUI.color = oldCol;
            GUI.Label(rect, text, pillLabelStyle);
        }

        private void EnsureGuiResources()
        {
            if (pillBgTex == null)
            {
                pillBgTex = new Texture2D(1, 1, TextureFormat.RGBA32, false);
                pillBgTex.SetPixel(0, 0, new Color(0.05f, 0.07f, 0.11f, 0.82f));
                pillBgTex.Apply();
            }
            if (whiteTex == null)
            {
                whiteTex = new Texture2D(1, 1, TextureFormat.RGBA32, false);
                whiteTex.SetPixel(0, 0, Color.white);
                whiteTex.Apply();
            }
            if (pillLabelStyle == null)
            {
                pillLabelStyle = new GUIStyle(GUI.skin.label)
                {
                    font = WardrobeTypeface.Regular ?? GUI.skin.label.font,
                    alignment = TextAnchor.MiddleCenter,
                    fontSize = 12,
                    fontStyle = FontStyle.Bold,
                    richText = true,
                    normal = { textColor = new Color(0.94f, 0.96f, 0.99f, 1f) }
                };
            }
        }

        private static Mesh CreateDynamicMesh(string name)
        {
            var m = new Mesh
            {
                name = name,
                hideFlags = HideFlags.HideAndDontSave,
                indexFormat = IndexFormat.UInt32
            };
            m.MarkDynamic();
            return m;
        }

        private static Color32 ToCol32(Color col, float alpha)
        {
            return new Color32(
                (byte)Mathf.RoundToInt(Mathf.Clamp01(col.r) * 255f),
                (byte)Mathf.RoundToInt(Mathf.Clamp01(col.g) * 255f),
                (byte)Mathf.RoundToInt(Mathf.Clamp01(col.b) * 255f),
                (byte)Mathf.RoundToInt(Mathf.Clamp01(alpha) * 255f));
        }

        private void PruneDeadCameras()
        {
            if (cameraStates.Count <= 2) return;
            deadCameras.Clear();
            foreach (var kv in cameraStates)
            {
                if (kv.Key == null) deadCameras.Add(kv.Key);
            }
            for (int i = 0; i < deadCameras.Count; i++)
            {
                if (cameraStates.TryGetValue(deadCameras[i], out var st))
                    st?.ClearAndRelease(null);
                cameraStates.Remove(deadCameras[i]);
            }
            deadCameras.Clear();
        }

        private void ClearAllCameraBuffers()
        {
            foreach (var kv in cameraStates)
            {
                kv.Value?.ClearAndRelease(kv.Key);
            }
            cameraStates.Clear();
        }

        public void Dispose()
        {
            if (_preCullCb != null) Camera.onPreCull -= _preCullCb;
            ClearAllCameraBuffers();
            ringCache.Clear();
            if (visibleMat != null) Object.Destroy(visibleMat);
            if (occludedMat != null) Object.Destroy(occludedMat);
            if (pillBgTex != null) Object.Destroy(pillBgTex);
            if (whiteTex != null) Object.Destroy(whiteTex);
            visibleMat = null;
            occludedMat = null;
            pillBgTex = null;
            whiteTex = null;
        }
    }
}
