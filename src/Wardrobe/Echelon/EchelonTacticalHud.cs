using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using KeyboardShortcut = BepInEx.Unity.IL2CPP.Configuration.KeyboardShortcut;
using Comfort.Common;
using EFT;
using EFT.HealthSystem;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Gfl2.Destroyer
{
    /// <summary>
    /// Tactical Squad HUD &amp; Full-Map Downed Teammate X-Ray Highlight (`EchelonTacticalHud`):
    ///   1. Toggleable Squad Health Bar Panel (`HUD / ShowTeammateHealthBars` + optional custom F12 hotkey):
    ///      Displays live HP/MaxHP bars, trauma badges (bleeding/fracture), tactical ROE/order state, and distance
    ///      for all deployed Echelon Dolls and friendly co-op teammates.
    ///   2. Full-Map Through-Wall Downed Teammate Highlight &amp; Rescue Beacon (`HUD / HighlightDownedTeammates`):
    ///      - True 3D depth-tested (`ZTest Greater` + `LessEqual`) pulsing X-Ray body silhouette rendered via
    ///        `CameraEvent.AfterForwardAlpha` CommandBuffer (bypasses Umbra wall occlusion &amp; AI distance culling,
    ///        zero GPU/CPU overhead when nobody is downed).
    ///      - Unlimited-range 3D World-to-Screen emergency beacon (clamped cleanly to screen border with directional
    ///        arrow when off-screen or behind camera) showing teammate name, exact distance, and bleedout/revive progress.
    /// </summary>
    internal sealed class EchelonTacticalHud : IDisposable
    {
        private static readonly int ColorPropId = Shader.PropertyToID("_Color");
        private static readonly int SrcBlendPropId = Shader.PropertyToID("_SrcBlend");
        private static readonly int DstBlendPropId = Shader.PropertyToID("_DstBlend");
        private static readonly int CullPropId = Shader.PropertyToID("_Cull");
        private static readonly int ZWritePropId = Shader.PropertyToID("_ZWrite");
        private static readonly int ZTestPropId = Shader.PropertyToID("_ZTest");

        private struct TeammateHudEntry
        {
            public string ProfileId;
            public string SeatLabel;
            public string DisplayName;
            public Player Player;
            public EchelonMemberState Member;
            public Vector3 WorldPos;
            public float DistanceMeters;
            public bool IsAlive;
            public bool IsDowned;
            public float CurrentHp;
            public float MaxHp;
            public float HpNorm;
            public float BleedRemainSec;
            public float BleedRatio01;
            public float ReviveProgress01;
            public string ReviverName;
            public bool HasHeavyBleed;
            public bool HasLightBleed;
            public bool HasFracture;
            public string StatusText;
            public string StatusHex;
            public Color AccentColor;
        }

        private struct SavedSmrFlags
        {
            public bool UpdateWhenOffscreen;
            public bool AllowOcclusionWhenDynamic;
        }

        internal static EchelonTacticalHud Instance { get; private set; }

        private readonly DestroyerAppearance owner;
        private readonly EchelonTacticalVisualizer visualizer;
        internal bool ShowBeaconThroughWalls => visualizer.ShowBeaconThroughWalls;
        private readonly ConfigEntry<bool> showHealthBarsConfig;
        private readonly ConfigEntry<KeyboardShortcut> toggleHealthBarsKeyConfig;
        private readonly ConfigEntry<bool> highlightDownedConfig;
        private readonly ConfigEntry<float> hudVerticalPosConfig;

        private sealed class CardTextCache
        {
            public bool InitHeader, InitStatus, InitMetric, MetricEnglish;
            public bool LastAlive, LastDowned;
            public string LastSeat, LastName, LastStatusText, LastStatusHex;
            public int LastDistInt, LastHpInt, LastMaxHpInt, LastRevivePct, LastBleedSec, LastHpTier, LastTraumaMask;
            public string HeaderText, StatusText, MetricText, TraumaText;
        }
        private readonly Dictionary<string, CardTextCache> cardTextCaches = new Dictionary<string, CardTextCache>(8, StringComparer.Ordinal);
        private static readonly string[] TraumaLookup =
        {
            "",
            "<color=#FB923C>[骨折]</color>",
            "<color=#FBBF24>[出血]</color> ",
            "<color=#FBBF24>[出血]</color> <color=#FB923C>[骨折]</color>",
            "<color=#FF5252>[大出血]</color> ",
            "<color=#FF5252>[大出血]</color> <color=#FB923C>[骨折]</color>",
            "<color=#FF5252>[大出血]</color> ",
            "<color=#FF5252>[大出血]</color> <color=#FB923C>[骨折]</color>"
        };

        private static readonly string[] TraumaLookupEn =
        {
            "",
            "<color=#FB923C>[FX]</color>",
            "<color=#FBBF24>[Bleed]</color> ",
            "<color=#FBBF24>[Bleed]</color> <color=#FB923C>[FX]</color>",
            "<color=#FF5252>[Heavy bleed]</color> ",
            "<color=#FF5252>[Heavy bleed]</color> <color=#FB923C>[FX]</color>",
            "<color=#FF5252>[Heavy bleed]</color> ",
            "<color=#FF5252>[Heavy bleed]</color> <color=#FB923C>[FX]</color>"
        };

        private readonly List<TeammateHudEntry> entries = new List<TeammateHudEntry>(6);
        private readonly HashSet<string> seenProfiles = new HashSet<string>(StringComparer.Ordinal);
        private readonly Dictionary<string, bool> friendlyActorCache = new Dictionary<string, bool>(StringComparer.Ordinal);
        private readonly Dictionary<string, float> smoothedHpNorm = new Dictionary<string, float>(StringComparer.Ordinal);

        // Zero-leak X-Ray CommandBuffer & renderer occlusion override state
        private readonly Dictionary<Camera, CommandBuffer> cameraBuffers = new Dictionary<Camera, CommandBuffer>(4);
        private readonly List<Camera> deadCameras = new List<Camera>(4);
        private readonly Dictionary<SkinnedMeshRenderer, SavedSmrFlags> overriddenSmrs = new Dictionary<SkinnedMeshRenderer, SavedSmrFlags>(16);
        private readonly HashSet<SkinnedMeshRenderer> activeFrameSmrs = new HashSet<SkinnedMeshRenderer>();
        private readonly List<SkinnedMeshRenderer> releaseSmrScratch = new List<SkinnedMeshRenderer>(16);
        private readonly Dictionary<int, int> submeshMaskCache = new Dictionary<int, int>(32);
        private readonly Dictionary<int, Mesh> bakedMeshCache = new Dictionary<int, Mesh>(8);
        private readonly List<SkinnedMeshRenderer> fallbackVanillaSmrs = new List<SkinnedMeshRenderer>(8);

        private Material xrayOccludedFillMat;
        private Material xrayOccludedGlowMat;
        private Material xrayVisibleRimMat;
        private bool xrayMaterialsFailed;

        private GameWorld trackedWorld;
        private float nextRosterPollTime;
        private float lastToggleToastAt = -99f;
        private int activeDownedCount;

        // Cached IMGUI textures & styles
        private Texture2D cardBgTex;
        private Texture2D cardDownedBgTex;
        private Texture2D barTrackTex;
        private Texture2D whiteTex;
        private GUIStyle headerLabelStyle;
        private GUIStyle statusRightStyle;
        private GUIStyle hpNumStyle;
        private GUIStyle badgeStyle;
        private GUIStyle beaconBoxStyle;
        private GUIStyle beaconTitleStyle;
        private GUIStyle beaconSubStyle;

        internal bool ShowHealthBars => showHealthBarsConfig != null && showHealthBarsConfig.Value;
        internal bool HighlightDowned => highlightDownedConfig != null && highlightDownedConfig.Value;

        internal EchelonTacticalHud(DestroyerAppearance plugin, ConfigFile config)
        {
            owner = plugin;
            Instance = this;

            showHealthBarsConfig = config.BindLocalized(
                "HUD",
                "ShowTeammateHealthBars",
                true,
                "在战局画面左侧显示友方小队/护航人形实时血条、伤势标签、战术状态与距离面板（可在 F12 随时开关或绑定自定义热键）。");

            toggleHealthBarsKeyConfig = config.BindLocalized(
                "HUD",
                "ToggleTeammateHudKey",
                KeyboardShortcut.Empty,
                "局内快速开关友方队友血条面板快捷键（默认留空，可在 F12 按需绑定为自定义按键）。");

            highlightDownedConfig = config.BindLocalized(
                "HUD",
                "HighlightDownedTeammates",
                true,
                "队友濒死倒地时开启全图无视距离穿墙 3D 轮廓透视高亮与倒地方位救援信标。");

            hudVerticalPosConfig = config.BindLocalized(
                "HUD",
                "TeammateHudVerticalAnchor",
                0.26f,
                new ConfigDescription("队友血条面板在屏幕左侧的纵向高度比例（0.08 = 偏上，0.65 = 偏下）。", new AcceptableValueRange<float>(0.08f, 0.72f)));

            highlightDownedConfig.SettingChanged += (_, __) =>
            {
                if (!highlightDownedConfig.Value)
                    ClearAllXRayState();
            };

            visualizer = new EchelonTacticalVisualizer(config);
            _preCullCb = (Camera.CameraCallback)OnCameraPreCull;
            Camera.onPreCull += _preCullCb;
        }
        private Camera.CameraCallback _preCullCb;

        internal void ToggleHealthBarsInteractive()
        {
            if (showHealthBarsConfig == null) return;
            bool next = !showHealthBarsConfig.Value;
            showHealthBarsConfig.Value = next;
            owner?.Config?.Save();

            float now = Time.unscaledTime;
            if (now - lastToggleToastAt >= 0.25f)
            {
                lastToggleToastAt = now;
                EchelonRaidManager.NotificationManagerClass_Notify(
                    next ? ExiliumLanguage.Choice("【艾莫号 HUD】队友实时血条面板：已开启", "Elmo HUD: Squad health on") : ExiliumLanguage.Choice("【艾莫号 HUD】队友实时血条面板：已隐藏", "Elmo HUD: Squad health off"));
            }
        }

        // Only the active PMC loading view hands us its own, actually displayed seats.
        // Work lives for this loading screen. No OnGUI, game text or event is replaced.
        internal sealed class LoadingText
        {
            private readonly List<(int Seat, string Name, string Doll)> members = new(4);
            private readonly List<string> units = new(88);
            private GUIStyle style;
            private Font font;
            private int next;
            private int lastFrame = -1;
            private bool healthBars, mutualRescue;

            internal void Add(int seat, string nickname, string doll)
            {
                if (seat > 0 && seat <= 4 && members.Count < 4)
                    members.Add((seat, nickname, doll));
            }

            private void Prepare()
            {
                var seen = new HashSet<char>();
                void Text(string value, bool together = false)
                {
                    string block = "";
                    foreach (char c in value)
                    {
                        if (!seen.Add(c)) continue;
                        if (together) block += c;
                        else units.Add(c.ToString());
                    }
                    if (block.Length != 0) units.Add(block);
                }

                foreach (var member in members)
                {
                    if (healthBars)
                    {
                        Text(member.Seat.ToString("00", System.Globalization.CultureInfo.InvariantCulture));
                        string badge = ResolveRoleShortBadge(DemoRoles.ResolveSlug(EchelonRaidManager.ExtractSlug(member.Doll)));
                        if (!string.IsNullOrEmpty(badge)) Text("·" + badge);
                        Text(" ");
                    }
                    // Do not interpret nicknames as rich text or preload arbitrary Unicode.
                    string name = member.Name;
                    if (!string.IsNullOrEmpty(name) && name.Length <= 12)
                        foreach (char c in name)
                            if (c >= '\u4e00' && c <= '\u9fff') Text(c.ToString());
                    if (healthBars) Text("编队随行 · 0123456789m/");
                }
                members.Clear();
                if (mutualRescue)
                {
                    Text("【心智危急 · 等待小队救援】  流血剩余 0123456789");
                    // Keep the distance punctuation and the complete key name together.
                    // Unity appends kerning records by the set of new glyphs in a label.
                    string separator = System.Globalization.CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator;
                    if (separator != "." && separator != ",") separator = ".";
                    Text("s   |   正在全速突进施救 (" + separator + "m)", true);
                    Text("长按 ");
                    Text("[Backspace]", true);
                    Text("放弃救援正在紧急包扎拉起%全小队失能救援中断");
                }
                if (healthBars)
                {
                    Text("受击应战寻找掩体掩护还击");
                    Text("交火迎敌还击");
                }
            }

            // true means another loading tick is needed. Never catch up missed frames in a burst.
            internal bool Step(EchelonTacticalHud hud)
            {
                if (ExiliumLanguage.Active || !EchelonSettings.Current.MasterEnabled) return false;
                if (Singleton<AbstractGame>.Instantiated)
                {
                    var game = Singleton<AbstractGame>.Instance;
                    if (!EchelonRaidManager.IsLiveObject(game) || game.Status == GameStatus.Started) return false;
                }
                int frame = Time.frameCount;
                if (frame == lastFrame) return true;
                lastFrame = frame;
                if (style == null)
                {
                    if (members.Count == 0) return false;
                    string culture = EFT.LocalizationManager.Instance?.Culture?.Trim();
                    if (string.IsNullOrEmpty(culture)) return false;
                    if (culture.Length > 2) culture = culture.Substring(0, 2);
                    if (!culture.Equals("ch", StringComparison.OrdinalIgnoreCase) &&
                        !culture.Equals("zh", StringComparison.OrdinalIgnoreCase) &&
                        !culture.Equals("cn", StringComparison.OrdinalIgnoreCase)) return false;
                    healthBars = hud.ShowHealthBars;
                    mutualRescue = EchelonSettings.Current.EnableMutualRescue;
                    if (!healthBars && !mutualRescue) return false;
                    Prepare();
                    if (units.Count == 0) return false;
                    font = WardrobeTypeface.OwnedRegular;
                    if (!font) return false;
                    style = new GUIStyle
                    {
                        font = font, fontSize = 18, fontStyle = FontStyle.Bold,
                        richText = true, alignment = TextAnchor.MiddleLeft, clipping = TextClipping.Clip
                    };
                }
                else if (!font || healthBars != hud.ShowHealthBars ||
                         mutualRescue != EchelonSettings.Current.EnableMutualRescue) return false;
                style.CalcSize(new GUIContent(units[next]));
                return ++next < units.Count;
            }
        }

        internal void Tick()
        {
            var gw = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null;
            bool inBattleRaid = gw != null && !Gfl2Cast.Is<HideoutGameWorld>(gw) && Rendering.RaidWorldReady.IsBattleRaid;
            EchelonLobbyGroupBridge.StepLoadingText(this, owner, inBattleRaid);
            if (!inBattleRaid)
            {
                if (trackedWorld != null || entries.Count > 0 || cameraBuffers.Count > 0 || overriddenSmrs.Count > 0)
                {
                    trackedWorld = null;
                    entries.Clear();
                    seenProfiles.Clear();
                    friendlyActorCache.Clear();
                    smoothedHpNorm.Clear();
                    activeDownedCount = 0;
                    ClearAllXRayState();
                }
                visualizer?.Tick(false, null);
                return;
            }

            if (!Gfl2Ref.Same(gw, trackedWorld))
            {
                trackedWorld = gw;
                entries.Clear();
                seenProfiles.Clear();
                friendlyActorCache.Clear();
                smoothedHpNorm.Clear();
                activeDownedCount = 0;
                nextRosterPollTime = 0f;
                ClearAllXRayState();
            }

            var main = gw.MainPlayer;
            if (main == null || main.HealthController == null || !main.HealthController.IsAlive)
            {
                entries.Clear();
                activeDownedCount = 0;
                ClearAllXRayState();
                visualizer?.Tick(false, null);
                return;
            }

            visualizer?.Tick(true, main);

            // Handle optional custom F12 hotkey
            if (!WardrobeUI.IsBlockingInput() && toggleHealthBarsKeyConfig != null &&
                toggleHealthBarsKeyConfig.Value.MainKey != KeyCode.None && toggleHealthBarsKeyConfig.Value.IsDown())
            {
                if (Time.unscaledTime - lastToggleToastAt >= 0.20f)
                    ToggleHealthBarsInteractive();
            }

            float now = Time.unscaledTime;
            if (now >= nextRosterPollTime)
            {
                nextRosterPollTime = now + 0.08f;
                RebuildTeammateSnapshot(gw, main);
            }
            else
            {
                // Keep live world positions & distances crisp every frame for smooth 3D beacon tracking!
                for (int i = 0; i < entries.Count; i++)
                {
                    var e = entries[i];
                    if (e.Player != null)
                    {
                        e.WorldPos = e.Player.Position;
                        e.DistanceMeters = Vector3.Distance(main.Position, e.WorldPos);
                        entries[i] = e;
                    }
                }
            }

            if (activeDownedCount == 0 || !HighlightDowned)
            {
                if (cameraBuffers.Count > 0 || overriddenSmrs.Count > 0)
                    ClearAllXRayState();
            }
        }

        private void RebuildTeammateSnapshot(GameWorld gw, Player main)
        {
            entries.Clear();
            seenProfiles.Clear();
            activeDownedCount = 0;

            float dollMaxBleed = Mathf.Max(10f, EchelonSettings.Current.DollBleedoutSeconds);

            // 1. Registered Echelon Escort Dolls (Seats 1..4)
            var members = EchelonRuntime.ActiveMembers;
            for (int i = 0; i < members.Count; i++)
            {
                var m = members[i];
                if (m == null || string.IsNullOrEmpty(m.ProfileId)) continue;
                seenProfiles.Add(m.ProfileId);
                var entry = BuildEntryFromMember(main, m, dollMaxBleed);
                if (entry.IsAlive && entry.IsDowned)
                    activeDownedCount++;
                entries.Add(entry);
            }

            // 2. Additional Co-op Friendly Players / External Allied Companions
            var reg = gw.RegisteredPlayers;
            if (reg != null && owner != null)
            {
                int allyIdx = 1;
                for (int i = 0; i < reg.Count && entries.Count < 6; i++)
                {
                    var p = Gfl2Cast.As<Player>(reg[i]);
                    if (p == null || Gfl2Ref.Same(p, main) || string.IsNullOrEmpty(p.ProfileId)) continue;
                    if (seenProfiles.Contains(p.ProfileId)) continue;
                    if (!friendlyActorCache.TryGetValue(p.ProfileId, out bool isFriendly))
                    {
                        string eqId = p.PlayerBody?.Equipment?.Id.ToString();
                        isFriendly = owner.IsFriendlyActor(p.ProfileId, eqId, p);
                        if (friendlyActorCache.Count > 256) friendlyActorCache.Clear();
                        friendlyActorCache[p.ProfileId] = isFriendly;
                    }
                    if (!isFriendly) continue;

                    seenProfiles.Add(p.ProfileId);
                    var entry = BuildEntryFromAllyPlayer(main, p, allyIdx++, dollMaxBleed);
                    if (entry.IsAlive && entry.IsDowned)
                        activeDownedCount++;
                    entries.Add(entry);
                }
            }

            // Smooth HP interpolation
            float dt = 0.08f;
            for (int i = 0; i < entries.Count; i++)
            {
                var e = entries[i];
                float target = e.IsAlive ? e.HpNorm : 0f;
                if (smoothedHpNorm.TryGetValue(e.ProfileId, out float cur))
                    e.HpNorm = Mathf.MoveTowards(cur, target, dt * 2.8f);
                smoothedHpNorm[e.ProfileId] = e.HpNorm;
                entries[i] = e;
            }
        }

        private TeammateHudEntry BuildEntryFromMember(Player main, EchelonMemberState m, float maxBleedSec)
        {
            Player p = m.Player;
            bool alive = m.IsAlive;
            bool downed = alive && m.IsDowned && !m.AllowGenuineDeath;
            Vector3 pos = p != null ? p.Position : m.LastProgressPos;
            float dist = p != null ? Vector3.Distance(main.Position, pos) : 0f;

            var role = EchelonRuntime.RoleOf(m);
            float fallbackMaxHp = DemoFrame.MaxHealth(role);
            ReadHealthAndTrauma(p, alive, fallbackMaxHp, out float curHp, out float maxHp, out float hpNorm,
                out bool heavyBleed, out bool lightBleed, out bool fracture);

            float bleedRem = 0f;
            float bleedRatio = 0f;
            float revProg = 0f;
            string revName = "";

            if (downed)
            {
                bleedRem = Mathf.Max(0f, m.BleedoutExpireTime - Time.time);
                bleedRatio = Mathf.Clamp01(bleedRem / maxBleedSec);
                ResolveDollReviveProgress(m, out revName, out revProg);
            }

            string dispName = ResolveCleanTeammateName(p, m.Nickname);
            ResolveMemberStatus(m, alive, downed, revName, revProg, out string statusTxt, out string statusHex, out Color accent);

            string roleBadge = ResolveRoleShortBadge(role);
            string seatStr = m.Seat > 0 ? m.Seat.ToString("00") : ExiliumLanguage.Choice("友", "A");
            if (!string.IsNullOrEmpty(roleBadge)) seatStr += "·" + roleBadge;

            return new TeammateHudEntry
            {
                ProfileId = m.ProfileId,
                SeatLabel = seatStr,
                DisplayName = dispName,
                Player = p,
                Member = m,
                WorldPos = pos,
                DistanceMeters = dist,
                IsAlive = alive,
                IsDowned = downed,
                CurrentHp = curHp,
                MaxHp = maxHp,
                HpNorm = hpNorm,
                BleedRemainSec = bleedRem,
                BleedRatio01 = bleedRatio,
                ReviveProgress01 = revProg,
                ReviverName = revName,
                HasHeavyBleed = heavyBleed,
                HasLightBleed = lightBleed,
                HasFracture = fracture,
                StatusText = statusTxt,
                StatusHex = statusHex,
                AccentColor = accent
            };
        }

        private TeammateHudEntry BuildEntryFromAllyPlayer(Player main, Player p, int allyIdx, float maxBleedSec)
        {
            var hc = p.HealthController;
            bool alive = hc != null && hc.IsAlive;
            bool downed = alive && CharacterAudio.IsPlayerDowned(p);
            Vector3 pos = p.Position;
            float dist = Vector3.Distance(main.Position, pos);

            ReadHealthAndTrauma(p, alive,
                440f,
                out float curHp, out float maxHp, out float hpNorm,
                out bool heavyBleed, out bool lightBleed, out bool fracture);

            string rawName = p.Profile?.Nickname;
            string dispName = ResolveCleanTeammateName(p, string.IsNullOrEmpty(rawName) ? (ExiliumLanguage.Choice("友军 #", "Ally #") + allyIdx) : rawName);

            string statusTxt = !alive ? ExiliumLanguage.Choice("阵亡", "KIA") : (downed ? ExiliumLanguage.Choice("⚠ 濒死倒地", "Downed") : ExiliumLanguage.Choice("友军协战", "Ally"));
            string statusHex = !alive ? "#94A3B8" : (downed ? "#FF5252" : "#7CE8FF");
            Color accent = !alive
                ? new Color(0.45f, 0.50f, 0.56f, 0.85f)
                : (downed ? new Color(1.0f, 0.30f, 0.28f, 1.0f) : new Color(0.35f, 0.82f, 0.98f, 0.95f));

            return new TeammateHudEntry
            {
                ProfileId = p.ProfileId,
                SeatLabel = "C" + allyIdx,
                DisplayName = dispName,
                Player = p,
                Member = null,
                WorldPos = pos,
                DistanceMeters = dist,
                IsAlive = alive,
                IsDowned = downed,
                CurrentHp = curHp,
                MaxHp = maxHp,
                HpNorm = hpNorm,
                BleedRemainSec = downed ? maxBleedSec : 0f,
                BleedRatio01 = downed ? 1f : 0f,
                ReviveProgress01 = 0f,
                ReviverName = "",
                HasHeavyBleed = heavyBleed,
                HasLightBleed = lightBleed,
                HasFracture = fracture,
                StatusText = statusTxt,
                StatusHex = statusHex,
                AccentColor = accent
            };
        }

        private string ResolveCleanTeammateName(Player p, string fallback)
        {
            if (p != null && owner != null)
            {
                var ch = owner.AudioChoice(p);
                string cid = ch?.Character?.id;
                if (!string.IsNullOrEmpty(cid))
                {
                    string spk = VoiceSubtitleOverlay.LookupSpeakerName(cid, null);
                    if (!string.IsNullOrEmpty(spk))
                        return ExiliumLanguage.Display(spk);
                }
            }
            return string.IsNullOrEmpty(fallback) ? ExiliumLanguage.Choice("战术人形", "Doll") : ExiliumLanguage.Display(fallback);
        }

        private static void ReadHealthAndTrauma(
            Player p,
            bool alive,
            float fallbackMaxHp,
            out float curHp,
            out float maxHp,
            out float hpNorm,
            out bool heavyBleed,
            out bool lightBleed,
            out bool fracture)
        {
            curHp = 0f;
            maxHp = fallbackMaxHp;
            hpNorm = 0f;
            heavyBleed = false;
            lightBleed = false;
            fracture = false;
            if (!alive || p?.HealthController == null)
                return;

            try
            {
                var hc = p.HealthController;
                var common = hc.GetBodyPartHealth(EBodyPart.Common, false);
                maxHp = common.Maximum > 1f ? common.Maximum : fallbackMaxHp;
                curHp = Mathf.Clamp(common.Current, 0f, maxHp);
                hpNorm = Mathf.Clamp01(curHp / maxHp);

                heavyBleed = hc.FindExistingEffect<IHeavyBleeding>(EBodyPart.Common) != null;
                lightBleed = !heavyBleed && hc.FindExistingEffect<ILightBleeding>(EBodyPart.Common) != null;
                fracture = hc.FindExistingEffect<IFracture>(EBodyPart.Common) != null;
            }
            catch { }
        }

        private static void ResolveDollReviveProgress(EchelonMemberState patient, out string reviverName, out float progress01)
        {
            reviverName = "";
            progress01 = 0f;
            if (patient == null) return;

            if (EchelonRescueSystem.TryGetActivePlayerReviveProgress(patient, out float playerProg))
            {
                reviverName = ExiliumLanguage.Choice("指挥官", "Commander");
                progress01 = playerProg;
                return;
            }

            var members = EchelonRuntime.ActiveMembers;
            for (int i = 0; i < members.Count; i++)
            {
                var r = members[i];
                if (r == null || Gfl2Ref.Same(r, patient) || !r.IsAlive || r.IsDowned) continue;
                if (r.IsPrimaryRescuer && Gfl2Ref.Same(r.RescueTargetPlayer, patient.Player))
                {
                    reviverName = ExiliumLanguage.Display(r.Nickname);
                    if (r.ReviveChannelStartTime > 0f)
                        progress01 = Mathf.Clamp01((Time.time - r.ReviveChannelStartTime) / EchelonRescueSystem.AiReviveDollSeconds);
                    return;
                }
            }
        }

        private static string ResolveRoleShortBadge(EchelonRole role)
        {
            switch (role)
            {
                case EchelonRole.Medic: return ExiliumLanguage.Choice("医", "M");
                case EchelonRole.Defender: return ExiliumLanguage.Choice("防", "D");
                case EchelonRole.Vanguard: return ExiliumLanguage.Choice("尖", "V");
                case EchelonRole.Sniper: return ExiliumLanguage.Choice("狙", "S");
                case EchelonRole.Melee: return ExiliumLanguage.Choice("刃", "B");
                default: return "";
            }
        }

        private static string RoeSuffix(EchelonMemberState m)
        {
            if (m.HoldFire) return ExiliumLanguage.Choice("·禁射", " · Hold fire");
            if (m.ReturnFire) return ExiliumLanguage.Choice("·还击", " · Return fire");
            return "";
        }

        private static void ResolveMemberStatus(
            EchelonMemberState m,
            bool alive,
            bool downed,
            string reviverName,
            float revProg,
            out string statusText,
            out string statusHex,
            out Color accent)
        {
            if (!alive)
            {
                statusText = ExiliumLanguage.Choice("阵亡失能", "KIA");
                statusHex = "#94A3B8";
                accent = new Color(0.45f, 0.50f, 0.56f, 0.80f);
                return;
            }
            if (downed)
            {
                if (revProg > 0.01f && !string.IsNullOrEmpty(reviverName))
                {
                    statusText = (ExiliumLanguage.Active ? $"Reviving {Mathf.RoundToInt(revProg * 100f)}%" : $"⚡ 施救 {Mathf.RoundToInt(revProg * 100f)}%");
                    statusHex = "#38BDF8";
                    accent = new Color(0.22f, 0.78f, 0.98f, 1.0f);
                }
                else if (!string.IsNullOrEmpty(reviverName))
                {
                    statusText = (ExiliumLanguage.Active ? $"Down · {reviverName} en route" : $"⚠ 倒地·{reviverName}驰援");
                    statusHex = "#FF7849";
                    accent = new Color(1.0f, 0.36f, 0.24f, 1.0f);
                }
                else
                {
                    statusText = ExiliumLanguage.Choice("⚠ 濒死倒地", "Downed");
                    statusHex = "#FF5252";
                    accent = new Color(1.0f, 0.26f, 0.26f, 1.0f);
                }
                return;
            }

            if (m.IsPrimaryRescuer && m.HasUrgentRescueTask)
            {
                statusText = ExiliumLanguage.Choice("✚ 紧急驰援", "Rescuing");
                statusHex = "#38BDF8";
                accent = new Color(0.22f, 0.78f, 0.98f, 0.95f);
                return;
            }

            if (m.MedicRequestedUntil > Time.time)
            {
                statusText = ExiliumLanguage.Choice("✚ 前往急救", "Moving to assist");
                statusHex = "#34D399";
                accent = new Color(0.20f, 0.83f, 0.60f, 0.96f);
                return;
            }

            if (EchelonRuntime.HasActiveTacticalAction(m))
            {
                if (m.TacticalAction == EchelonTacticalActionType.BreachAndClear)
                    statusText = m.BreachRole == EchelonBreachRole.Breacher ? ExiliumLanguage.Choice("⚡ 破门顶前", "Breaching") : ExiliumLanguage.Choice("⚡ 抛闪突入", "Flash entry");
                else if (m.TacticalAction == EchelonTacticalActionType.ThrowGrenade)
                    statusText = m.TacticalGrenadeType == EFT.InventoryLogic.ThrowWeapType.smoke_grenade ? ExiliumLanguage.Choice("💨 拉烟掩护", "Smoke") : ExiliumLanguage.Choice("💣 投掷战术雷", "Grenade");
                else if (m.TacticalAction == EchelonTacticalActionType.DeliverSupply)
                    statusText = ExiliumLanguage.Choice("📦 投送补给", "Resupply");
                else
                    statusText = ExiliumLanguage.Choice("🚪 前往开门", "Opening door");
                statusHex = "#F97316";
                accent = new Color(0.98f, 0.45f, 0.09f, 0.96f);
                return;
            }

            if (EchelonRuntime.HasActiveCombatOrder(m))
            {
                statusText = m.CombatOrder == EchelonCombatOrderType.FocusFire ? ExiliumLanguage.Choice("🎯 集火标靶", "Focus fire") : ExiliumLanguage.Choice("🔥 火力压制", "Suppressing");
                statusHex = "#EF4444";
                accent = new Color(0.95f, 0.30f, 0.24f, 0.96f);
                return;
            }

            if (EchelonRuntime.IsRespondingToCommander(m))
            {
                bool movingToCover = EchelonRuntime.HasResponseCover(m) &&
                    (m.ResponseCover - m.Player.Position).sqrMagnitude > 1f;
                bool shooting = false;
                try { shooting = m.BotOwner?.ShootData?.Shooting == true; } catch { }
                statusText = shooting ? ExiliumLanguage.Choice("掩护还击", "Returning fire")
                    : movingToCover ? ExiliumLanguage.Choice("寻找掩体", "Taking cover")
                    : ExiliumLanguage.Choice("受击应战", "On guard");
                statusHex = "#FB923C";
                accent = new Color(0.98f, 0.56f, 0.22f, 0.96f);
                return;
            }
            string roe = RoeSuffix(m);
            if (m.Lock == EchelonLock.SniperOverwatch)
            {
                if (m.HasSniperPriorityZone)
                {
                    statusText = (m.WaypointAnchorReached ? ExiliumLanguage.Choice("🎯 架枪·优先狙杀", "Overwatch+") : ExiliumLanguage.Choice("🔒 前往架枪", "Moving to post")) + roe;
                    statusHex = "#FB7185";
                    accent = new Color(0.96f, 0.28f, 0.42f, 0.96f);
                }
                else
                {
                    statusText = (m.WaypointAnchorReached ? ExiliumLanguage.Choice("🔒 定点架枪", "Overwatch") : ExiliumLanguage.Choice("🔒 前往架枪", "Moving to post")) + roe;
                    statusHex = "#A78BFA";
                    accent = new Color(0.65f, 0.55f, 0.98f, 0.96f);
                }
                return;
            }
            if (m.HasSniperPriorityZone)
            {
                statusText = ExiliumLanguage.Choice("🎯 优先狙杀区", "Priority zone") + roe;
                statusHex = "#FB7185";
                accent = new Color(0.96f, 0.28f, 0.42f, 0.96f);
                return;
            }
            if (m.Lock == EchelonLock.GuardSniper)
            {
                statusText = ExiliumLanguage.Choice("🔒 护卫狙击", "Sniper escort") + roe;
                statusHex = "#60A5FA";
                accent = new Color(0.38f, 0.65f, 0.98f, 0.96f);
                return;
            }

            bool inCombat = false;
            try
            {
                var mem = m.BotOwner?.Memory;
                inCombat = mem != null && (mem.IsUnderFire || (mem.HaveEnemy && mem.GoalEnemy != null && mem.GoalEnemy.IsVisible));
            }
            catch { }

            if (inCombat && !m.HoldFire)
            {
                statusText = m.ReturnFire ? ExiliumLanguage.Choice("交火·还击", "Returning fire") : ExiliumLanguage.Choice("交火迎敌", "Engaging");
                statusHex = "#FB923C";
                accent = new Color(0.98f, 0.56f, 0.22f, 0.96f);
                return;
            }

            switch (m.Order)
            {
                case EchelonOrder.AreaSweep:
                    statusText = ExiliumLanguage.Choice("区域巡查", "Patrol") + roe;
                    statusHex = "#F59E0B";
                    accent = new Color(0.96f, 0.62f, 0.04f, 0.96f);
                    return;
                case EchelonOrder.HoldPosition:
                    statusText = m.HoldFire ? ExiliumLanguage.Choice("驻守·禁射", "Post · Hold fire") : (m.ReturnFire ? ExiliumLanguage.Choice("驻守·还击", "Post · Return fire") : ExiliumLanguage.Choice("定点驻守", "Holding"));
                    statusHex = "#FACC15";
                    accent = new Color(0.96f, 0.78f, 0.22f, 0.95f);
                    return;
                case EchelonOrder.PushAssault:
                    statusText = ExiliumLanguage.Choice("突击清扫", "Assault");
                    statusHex = "#FB923C";
                    accent = new Color(0.98f, 0.50f, 0.20f, 0.95f);
                    return;
                case EchelonOrder.MoveToPoint:
                    statusText = m.HoldFire ? ExiliumLanguage.Choice("前进·禁射", "Move · Hold fire") : (m.ReturnFire ? ExiliumLanguage.Choice("前进·还击", "Move · Return fire") : ExiliumLanguage.Choice("定点前进", "Moving"));
                    statusHex = "#67E8F9";
                    accent = new Color(0.35f, 0.85f, 0.98f, 0.95f);
                    return;
                default:
                    if (m.HoldFire)
                    {
                        statusText = ExiliumLanguage.Choice("随行·禁射", "Follow · Hold fire");
                        statusHex = "#38BDF8";
                        accent = new Color(0.24f, 0.74f, 0.96f, 0.95f);
                    }
                    else if (m.ReturnFire)
                    {
                        statusText = ExiliumLanguage.Choice("随行·还击", "Follow · Return fire");
                        statusHex = "#FDE047";
                        accent = new Color(0.95f, 0.84f, 0.24f, 0.95f);
                    }
                    else
                    {
                        statusText = ExiliumLanguage.Choice("编队随行", "Following");
                        statusHex = "#A7F3D0";
                        accent = new Color(0.95f, 0.62f, 0.16f, 0.95f);
                    }
                    return;
            }
        }

        // ===================== 3D THROUGH-WALL X-RAY SILHOUETTE (COMMANDBUFFER) =====================
        private bool EnsureXRayMaterials()
        {
            if (xrayMaterialsFailed) return false;
            if (xrayOccludedFillMat != null && xrayOccludedGlowMat != null && xrayVisibleRimMat != null)
                return true;

            Shader sh = Shader.Find("Hidden/Internal-Colored") ?? Shader.Find("Sprites/Default");
            if (sh == null)
            {
                xrayMaterialsFailed = true;
                return false;
            }

            xrayOccludedFillMat = new Material(sh)
            {
                name = "GFL2_DownedXRay_OccludedFill",
                hideFlags = HideFlags.HideAndDontSave
            };
            xrayOccludedFillMat.SetInt(SrcBlendPropId, (int)BlendMode.SrcAlpha);
            xrayOccludedFillMat.SetInt(DstBlendPropId, (int)BlendMode.OneMinusSrcAlpha);
            xrayOccludedFillMat.SetInt(CullPropId, (int)CullMode.Back);
            xrayOccludedFillMat.SetInt(ZWritePropId, 0);
            xrayOccludedFillMat.SetInt(ZTestPropId, (int)CompareFunction.Greater);

            xrayOccludedGlowMat = new Material(sh)
            {
                name = "GFL2_DownedXRay_OccludedGlow",
                hideFlags = HideFlags.HideAndDontSave
            };
            xrayOccludedGlowMat.SetInt(SrcBlendPropId, (int)BlendMode.SrcAlpha);
            xrayOccludedGlowMat.SetInt(DstBlendPropId, (int)BlendMode.One);
            xrayOccludedGlowMat.SetInt(CullPropId, (int)CullMode.Back);
            xrayOccludedGlowMat.SetInt(ZWritePropId, 0);
            xrayOccludedGlowMat.SetInt(ZTestPropId, (int)CompareFunction.Greater);

            xrayVisibleRimMat = new Material(sh)
            {
                name = "GFL2_DownedXRay_VisibleGlow",
                hideFlags = HideFlags.HideAndDontSave
            };
            xrayVisibleRimMat.SetInt(SrcBlendPropId, (int)BlendMode.SrcAlpha);
            xrayVisibleRimMat.SetInt(DstBlendPropId, (int)BlendMode.One);
            xrayVisibleRimMat.SetInt(CullPropId, (int)CullMode.Back);
            xrayVisibleRimMat.SetInt(ZWritePropId, 0);
            xrayVisibleRimMat.SetInt(ZTestPropId, (int)CompareFunction.LessEqual);

            return true;
        }

        private int GetCleanSubmeshMask(SkinnedMeshRenderer smr, Mesh mesh)
        {
            int id = smr.GetInstanceID();
            if (submeshMaskCache.TryGetValue(id, out int mask))
                return mask;

            int count = Mathf.Min(30, mesh.subMeshCount);
            var mats = smr.sharedMaterials;
            mask = 0;
            for (int i = 0; i < count; i++)
            {
                Material m = mats != null && i < mats.Length ? mats[i] : null;
                if (m != null)
                {
                    string mName = m.name ?? "";
                    string sName = m.shader != null ? m.shader.name : "";
                    if (sName.IndexOf("EyeBlend", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        mName.IndexOf("eyeblend", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        mName.IndexOf("glint", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        mName.IndexOf("ShadowProxy", StringComparison.OrdinalIgnoreCase) >= 0)
                        continue;
                }
                mask |= (1 << i);
            }
            if (mask == 0 && count > 0) mask = 1;
            submeshMaskCache[id] = mask;
            return mask;
        }

        private void OnCameraPreCull(Camera cam)
        {
            if (cam == null || SignatureStage.IsStudioCamera(cam) || activeDownedCount <= 0 || !HighlightDowned)
                return;
            if (!Singleton<GameWorld>.Instantiated || !EFT.CameraControl.CameraManager.Exist)
                return;

            var camMgr = EFT.CameraControl.CameraManager.Instance;
            if (camMgr == null) return;
            Camera mainCam = camMgr.Camera;
            Camera opticCam = camMgr.OpticCameraManager != null ? camMgr.OpticCameraManager.Camera : null;
            if (!Gfl2Ref.Same(cam, mainCam) && !Gfl2Ref.Same(cam, opticCam))
                return;

            if (!EnsureXRayMaterials())
                return;

            // Prune destroyed cameras
            if (cameraBuffers.Count > 2)
            {
                deadCameras.Clear();
                foreach (var kv in cameraBuffers)
                {
                    if (kv.Key == null) deadCameras.Add(kv.Key);
                }
                for (int i = 0; i < deadCameras.Count; i++)
                {
                    if (cameraBuffers.TryGetValue(deadCameras[i], out var oldCb) && oldCb != null)
                        oldCb.Release();
                    cameraBuffers.Remove(deadCameras[i]);
                }
                deadCameras.Clear();
            }

            if (!cameraBuffers.TryGetValue(cam, out var cb) || cb == null)
            {
                cb = new CommandBuffer { name = "GFL2_DownedTeammateXRay" };
                cam.AddCommandBuffer(CameraEvent.AfterForwardAlpha, cb);
                cameraBuffers[cam] = cb;
            }
            cb.Clear();

            float pulse = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 5.4f);
            bool anyBeingRevived = false;
            for (int i = 0; i < entries.Count; i++)
            {
                if (entries[i].IsAlive && entries[i].IsDowned && entries[i].ReviveProgress01 > 0.01f)
                {
                    anyBeingRevived = true;
                    break;
                }
            }

            Color fillCol = anyBeingRevived
                ? Color.Lerp(new Color(0.14f, 0.78f, 0.96f, 0.62f), new Color(0.98f, 0.78f, 0.22f, 0.80f), pulse)
                : Color.Lerp(new Color(1.00f, 0.20f, 0.16f, 0.65f), new Color(1.00f, 0.64f, 0.16f, 0.84f), pulse);
            Color glowCol = anyBeingRevived
                ? new Color(0.30f, 0.88f, 1.00f, 0.24f + 0.14f * pulse)
                : new Color(1.00f, 0.42f, 0.14f, 0.22f + 0.16f * pulse);
            Color visCol = anyBeingRevived
                ? new Color(0.25f, 0.86f, 1.00f, 0.14f + 0.12f * pulse)
                : new Color(1.00f, 0.34f, 0.16f, 0.14f + 0.14f * pulse);

            xrayOccludedFillMat.SetColor(ColorPropId, fillCol);
            xrayOccludedGlowMat.SetColor(ColorPropId, glowCol);
            xrayVisibleRimMat.SetColor(ColorPropId, visCol);

            bool isMainCamPass = Gfl2Ref.Same(cam, mainCam);
            if (isMainCamPass)
                activeFrameSmrs.Clear();

            for (int i = 0; i < entries.Count; i++)
            {
                var e = entries[i];
                if (!e.IsAlive || !e.IsDowned || e.Player?.PlayerBody == null)
                    continue;

                var body = e.Player.PlayerBody;
                IList<SkinnedMeshRenderer> renderers = null;
                if (owner != null && owner.TryGetBodyRenderers(body, out var gflList) && gflList != null && gflList.Count > 0)
                {
                    renderers = gflList;
                }
                else if (body.BodySkins != null)
                {
                    fallbackVanillaSmrs.Clear();
                    foreach (var kv in body.BodySkins)
                    {
                        int slot = (int)kv.Key;
                        if (slot == 3 || kv.Value?._lods == null) continue;
                        for (int l = 0; l < kv.Value._lods.Length; l++)
                        {
                            var smr = kv.Value._lods[l]?.SkinnedMeshRenderer;
                            if (smr != null && smr.sharedMesh != null)
                            {
                                fallbackVanillaSmrs.Add(smr);
                                break;
                            }
                        }
                    }
                    renderers = fallbackVanillaSmrs;
                }

                if (renderers == null || renderers.Count == 0)
                    continue;

                for (int rIdx = 0; rIdx < renderers.Count; rIdx++)
                {
                    var smr = renderers[rIdx];
                    if (smr == null || smr.sharedMesh == null) continue;
                    if (smr.shadowCastingMode == ShadowCastingMode.ShadowsOnly) continue;

                    // Ensure Umbra wall occlusion never disables vertex skinning while downed!
                    if (isMainCamPass)
                    {
                        activeFrameSmrs.Add(smr);
                        bool smrAllowOcc = Gfl2Bool.RendererAllowOcclusionWhenDynamic(smr);
                        if (!overriddenSmrs.ContainsKey(smr))
                        {
                            overriddenSmrs[smr] = new SavedSmrFlags
                            {
                                UpdateWhenOffscreen = smr.updateWhenOffscreen,
                                AllowOcclusionWhenDynamic = smrAllowOcc
                            };
                        }
                        if (!smr.updateWhenOffscreen) smr.updateWhenOffscreen = true;
                        if (smrAllowOcc) smr.allowOcclusionWhenDynamic = false;
                    }

                    int mask = GetCleanSubmeshMask(smr, smr.sharedMesh);
                    int subCount = Mathf.Min(30, smr.sharedMesh.subMeshCount);
                    bool rendererCulledByHost = !smr.enabled || smr.forceRenderingOff || !smr.gameObject.activeInHierarchy;

                    if (rendererCulledByHost)
                    {
                        int bid = smr.GetInstanceID();
                        if (!bakedMeshCache.TryGetValue(bid, out var baked) || baked == null)
                        {
                            baked = new Mesh { name = "GFL2_DownedXRayBake", hideFlags = HideFlags.HideAndDontSave };
                            bakedMeshCache[bid] = baked;
                        }
                        if (isMainCamPass)
                            smr.BakeMesh(baked);
                        Matrix4x4 trs = smr.transform.localToWorldMatrix;
                        for (int sub = 0; sub < subCount; sub++)
                        {
                            if ((mask & (1 << sub)) == 0) continue;
                            cb.DrawMesh(baked, trs, xrayOccludedFillMat, sub, 0);
                            cb.DrawMesh(baked, trs, xrayOccludedGlowMat, sub, 0);
                            cb.DrawMesh(baked, trs, xrayVisibleRimMat, sub, 0);
                        }
                    }
                    else
                    {
                        for (int sub = 0; sub < subCount; sub++)
                        {
                            if ((mask & (1 << sub)) == 0) continue;
                            cb.DrawRenderer(smr, xrayOccludedFillMat, sub, 0);
                            cb.DrawRenderer(smr, xrayOccludedGlowMat, sub, 0);
                            cb.DrawRenderer(smr, xrayVisibleRimMat, sub, 0);
                        }
                    }
                }
            }

            if (isMainCamPass && overriddenSmrs.Count > activeFrameSmrs.Count)
            {
                releaseSmrScratch.Clear();
                foreach (var kv in overriddenSmrs)
                {
                    if (kv.Key == null || !activeFrameSmrs.Contains(kv.Key))
                        releaseSmrScratch.Add(kv.Key);
                }
                for (int i = 0; i < releaseSmrScratch.Count; i++)
                {
                    var s = releaseSmrScratch[i];
                    if (s != null && overriddenSmrs.TryGetValue(s, out var saved))
                    {
                        s.updateWhenOffscreen = saved.UpdateWhenOffscreen;
                        s.allowOcclusionWhenDynamic = saved.AllowOcclusionWhenDynamic;
                    }
                    overriddenSmrs.Remove(s);
                }
                releaseSmrScratch.Clear();
            }
        }

        private void ClearAllXRayState()
        {
            foreach (var kv in overriddenSmrs)
            {
                if (kv.Key != null)
                {
                    kv.Key.updateWhenOffscreen = kv.Value.UpdateWhenOffscreen;
                    kv.Key.allowOcclusionWhenDynamic = kv.Value.AllowOcclusionWhenDynamic;
                }
            }
            overriddenSmrs.Clear();
            activeFrameSmrs.Clear();

            foreach (var kv in cameraBuffers)
            {
                if (kv.Key != null && kv.Value != null)
                {
                    try { kv.Key.RemoveCommandBuffer(CameraEvent.AfterForwardAlpha, kv.Value); } catch { }
                }
                kv.Value?.Release();
            }
            cameraBuffers.Clear();
            submeshMaskCache.Clear();

            foreach (var m in bakedMeshCache.Values)
            {
                if (m != null) Object.Destroy(m);
            }
            bakedMeshCache.Clear();
        }

        // ===================== TACTICAL SQUAD HP BARS & 3D RESCUE BEACONS (IMGUI) =====================
        private void EnsureGuiResources()
        {
            if (whiteTex == null)
            {
                whiteTex = MakeTex(Color.white);
                cardBgTex = MakeTex(new Color(0.055f, 0.070f, 0.095f, 0.82f));
                cardDownedBgTex = MakeTex(new Color(0.24f, 0.06f, 0.07f, 0.90f));
                barTrackTex = MakeTex(new Color(0.12f, 0.15f, 0.19f, 0.92f));
            }
            if (headerLabelStyle == null)
            {
                headerLabelStyle = new GUIStyle(GUI.skin.label)
                {
                    font = WardrobeTypeface.Regular ?? GUI.skin.label.font,
                    alignment = TextAnchor.MiddleLeft,
                    fontSize = 13,
                    fontStyle = FontStyle.Bold,
                    richText = true,
                    clipping = TextClipping.Clip
                };
                headerLabelStyle.normal.textColor = new Color(0.95f, 0.97f, 0.99f, 1f);
            }
            if (statusRightStyle == null)
            {
                statusRightStyle = new GUIStyle(GUI.skin.label)
                {
                    font = WardrobeTypeface.Regular ?? GUI.skin.label.font,
                    alignment = TextAnchor.MiddleRight,
                    fontSize = 11,
                    fontStyle = FontStyle.Bold,
                    richText = true
                };
                statusRightStyle.normal.textColor = new Color(0.84f, 0.89f, 0.94f, 0.96f);
            }
            if (hpNumStyle == null)
            {
                hpNumStyle = new GUIStyle(GUI.skin.label)
                {
                    font = WardrobeTypeface.Regular ?? GUI.skin.label.font,
                    alignment = TextAnchor.MiddleRight,
                    fontSize = 11,
                    fontStyle = FontStyle.Bold,
                    richText = true
                };
                hpNumStyle.normal.textColor = new Color(0.88f, 0.92f, 0.96f, 0.95f);
            }
            if (badgeStyle == null)
            {
                badgeStyle = new GUIStyle(GUI.skin.label)
                {
                    font = WardrobeTypeface.Regular ?? GUI.skin.label.font,
                    alignment = TextAnchor.MiddleLeft,
                    fontSize = 10,
                    fontStyle = FontStyle.Bold,
                    richText = true
                };
                badgeStyle.normal.textColor = Color.white;
            }
            if (beaconBoxStyle == null)
            {
                beaconBoxStyle = new GUIStyle(GUI.skin.box)
                {
                    normal = { background = cardDownedBgTex },
                    padding = new RectOffset(8, 8, 4, 4)
                };
            }
            if (beaconTitleStyle == null)
            {
                beaconTitleStyle = new GUIStyle(GUI.skin.label)
                {
                    font = WardrobeTypeface.Regular ?? GUI.skin.label.font,
                    alignment = TextAnchor.MiddleCenter,
                    fontSize = 13,
                    fontStyle = FontStyle.Bold,
                    richText = true
                };
                beaconTitleStyle.normal.textColor = Color.white;
            }
            if (beaconSubStyle == null)
            {
                beaconSubStyle = new GUIStyle(GUI.skin.label)
                {
                    font = WardrobeTypeface.Regular ?? GUI.skin.label.font,
                    alignment = TextAnchor.MiddleCenter,
                    fontSize = 11,
                    fontStyle = FontStyle.Bold,
                    richText = true
                };
                beaconSubStyle.normal.textColor = new Color(0.94f, 0.96f, 0.98f, 0.96f);
            }
        }

        private static Texture2D MakeTex(Color c)
        {
            var t = new Texture2D(1, 1, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
            t.SetPixel(0, 0, c);
            t.Apply();
            return t;
        }

        private static void DrawSolidRect(Rect r, Texture2D tex, Color tint)
        {
            Color prev = GUI.color;
            GUI.color = tint;
            GUI.DrawTexture(r, tex);
            GUI.color = prev;
        }

        internal void DrawGui()
        {
            if (Event.current == null || Event.current.type != EventType.Repaint)
                return;
            if (entries.Count == 0 || trackedWorld == null)
                return;
            var main = trackedWorld.MainPlayer;
            if (main == null || main.HealthController == null || !main.HealthController.IsAlive)
                return;

            // Automatically hide tactical HUD while inventory / Esc menu / Wardrobe / F12 cursor is open!
            if (WardrobeUI.IsBlockingInput() || (Cursor.visible && Cursor.lockState != CursorLockMode.Locked))
                return;

            visualizer?.DrawGui();

            bool drawHp = ShowHealthBars;
            bool drawDownedBeacons = HighlightDowned && activeDownedCount > 0;
            if (!drawHp && !drawDownedBeacons)
                return;

            EnsureGuiResources();

            if (drawDownedBeacons)
                DrawDownedTeammateBeacons(main);

            if (drawHp)
                DrawSquadHealthPanel();
        }

        private void DrawSquadHealthPanel()
        {
            float sw = Screen.width;
            float sh = Screen.height;
            float scale = Mathf.Clamp(sh / 1080f, 0.85f, 1.35f);

            float cardW = Mathf.Round((ExiliumLanguage.Active ? 350f : 244f) * scale);
            float cardH = Mathf.Round(46f * scale);
            float gap = Mathf.Round(6f * scale);
            float startX = Mathf.Round(18f * scale);
            float anchorRatio = hudVerticalPosConfig != null ? Mathf.Clamp(hudVerticalPosConfig.Value, 0.08f, 0.72f) : 0.26f;
            float startY = Mathf.Round(sh * anchorRatio);

            headerLabelStyle.fontSize = Mathf.RoundToInt(13f * scale);
            statusRightStyle.fontSize = Mathf.RoundToInt(11f * scale);
            hpNumStyle.fontSize = Mathf.RoundToInt(11f * scale);
            badgeStyle.fontSize = Mathf.RoundToInt(10f * scale);

            float pulse = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 5.4f);

            for (int i = 0; i < entries.Count; i++)
            {
                var e = entries[i];
                float y = startY + i * (cardH + gap);
                var cardRect = new Rect(startX, y, cardW, cardH);

                // Card backdrop + top hairline + 3px status accent stripe
                GUI.DrawTexture(cardRect, e.IsDowned ? cardDownedBgTex : cardBgTex);
                DrawSolidRect(new Rect(startX, y, cardW, 1f), whiteTex, new Color(1f, 1f, 1f, 0.10f));
                Color stripeCol = e.IsDowned
                    ? Color.Lerp(e.AccentColor, Color.white, 0.30f * pulse)
                    : e.AccentColor;
                DrawSolidRect(new Rect(startX, y, Mathf.Max(3f, Mathf.Round(3f * scale)), cardH), whiteTex, stripeCol);

                float padL = startX + Mathf.Round(9f * scale);
                float innerW = cardW - Mathf.Round(16f * scale);

                string cacheKey = !string.IsNullOrEmpty(e.ProfileId) ? e.ProfileId : e.SeatLabel;
                if (!cardTextCaches.TryGetValue(cacheKey, out var tc))
                {
                    tc = new CardTextCache();
                    cardTextCaches[cacheKey] = tc;
                }

                // Row 1: Seat + Name (left) | Tactical Status + Distance (right) — P2-3 zero-alloc cached rich strings!
                if (!tc.InitHeader || tc.LastAlive != e.IsAlive || tc.LastDowned != e.IsDowned ||
                    !string.Equals(tc.LastSeat, e.SeatLabel, StringComparison.Ordinal) ||
                    !string.Equals(tc.LastName, e.DisplayName, StringComparison.Ordinal))
                {
                    tc.InitHeader = true;
                    tc.LastAlive = e.IsAlive;
                    tc.LastDowned = e.IsDowned;
                    tc.LastSeat = e.SeatLabel;
                    tc.LastName = e.DisplayName;
                    string seatHex = e.IsAlive ? "#F59E0B" : "#64748B";
                    string nameHex = !e.IsAlive ? "#94A3B8" : (e.IsDowned ? "#FFE4E6" : "#F8FAFC");
                    tc.HeaderText = $"<color={seatHex}>{e.SeatLabel}</color> <color={nameHex}>{e.DisplayName}</color>";
                }
                GUI.Label(
                    new Rect(padL, y + Mathf.Round(3f * scale), innerW * (ExiliumLanguage.Active ? 0.43f : 0.58f), Mathf.Round(20f * scale)),
                    tc.HeaderText,
                    headerLabelStyle);

                int distInt = e.IsAlive ? Mathf.RoundToInt(e.DistanceMeters) : -1;
                if (!tc.InitStatus || tc.LastDistInt != distInt ||
                    !string.Equals(tc.LastStatusText, e.StatusText, StringComparison.Ordinal) ||
                    !string.Equals(tc.LastStatusHex, e.StatusHex, StringComparison.Ordinal))
                {
                    tc.InitStatus = true;
                    tc.LastDistInt = distInt;
                    tc.LastStatusText = e.StatusText;
                    tc.LastStatusHex = e.StatusHex;
                    string distPart = distInt >= 0 ? $" <color=#CBD5E1>· {distInt}m</color>" : "";
                    tc.StatusText = $"<color={e.StatusHex}>{e.StatusText}</color>{distPart}";
                }
                GUI.Label(
                    new Rect(padL + innerW * (ExiliumLanguage.Active ? 0.43f : 0.36f), y + Mathf.Round(3f * scale), innerW * (ExiliumLanguage.Active ? 0.57f : 0.64f), Mathf.Round(20f * scale)),
                    tc.StatusText,
                    statusRightStyle);

                // Row 2: HP / Bleedout Bar + Trauma Badges + Numeric Readout
                float barY = y + cardH - Mathf.Round(13f * scale);
                float barH = Mathf.Max(5f, Mathf.Round(6f * scale));
                float numW = Mathf.Round((ExiliumLanguage.Active ? 78f : 66f) * scale);
                float barW = innerW - numW - Mathf.Round(6f * scale);

                GUI.DrawTexture(new Rect(padL, barY, barW, barH), barTrackTex);

                float fillRatio;
                Color fillCol;
                int hpInt = Mathf.CeilToInt(e.CurrentHp);
                int maxHpInt = Mathf.RoundToInt(e.MaxHp);
                int revPct = e.ReviveProgress01 > 0.01f ? Mathf.RoundToInt(e.ReviveProgress01 * 100f) : -1;
                int bleedSec = Mathf.CeilToInt(e.BleedRemainSec);
                int hpTier;

                if (!e.IsAlive)
                {
                    fillRatio = 0f;
                    fillCol = new Color(0.4f, 0.4f, 0.45f, 0.5f);
                    hpTier = -2;
                }
                else if (e.IsDowned)
                {
                    fillRatio = e.ReviveProgress01 > 0.01f ? e.ReviveProgress01 : e.BleedRatio01;
                    fillCol = e.ReviveProgress01 > 0.01f
                        ? new Color(0.24f, 0.84f, 0.98f, 0.96f)
                        : Color.Lerp(new Color(0.92f, 0.18f, 0.20f, 0.95f), new Color(1.0f, 0.58f, 0.18f, 0.98f), pulse);
                    hpTier = -1;
                }
                else
                {
                    fillRatio = Mathf.Clamp01(e.HpNorm);
                    if (fillRatio > 0.65f)
                    {
                        fillCol = new Color(0.20f, 0.83f, 0.60f, 0.95f); // Mint Emerald
                        hpTier = 2;
                    }
                    else if (fillRatio > 0.35f)
                    {
                        fillCol = new Color(0.98f, 0.75f, 0.16f, 0.95f); // Tactical Amber
                        hpTier = 1;
                    }
                    else
                    {
                        fillCol = Color.Lerp(new Color(0.94f, 0.24f, 0.24f, 0.96f), new Color(1.0f, 0.48f, 0.28f, 0.98f), pulse);
                        hpTier = 0;
                    }
                }

                if (!tc.InitMetric || tc.MetricEnglish != ExiliumLanguage.Active || tc.LastHpTier != hpTier || tc.LastHpInt != hpInt || tc.LastMaxHpInt != maxHpInt ||
                    tc.LastRevivePct != revPct || tc.LastBleedSec != bleedSec)
                {
                    tc.InitMetric = true;
                    tc.MetricEnglish = ExiliumLanguage.Active;
                    tc.LastHpTier = hpTier;
                    tc.LastHpInt = hpInt;
                    tc.LastMaxHpInt = maxHpInt;
                    tc.LastRevivePct = revPct;
                    tc.LastBleedSec = bleedSec;
                    if (hpTier == -2)
                        tc.MetricText = $"<color=#64748B>0 / {maxHpInt}</color>";
                    else if (hpTier == -1)
                        tc.MetricText = revPct >= 0 ? $"<color=#7CE8FF>{ExiliumLanguage.Choice("急救", "Aid")} {revPct}%</color>" : $"<color=#FCA5A5>{ExiliumLanguage.Choice("流血", "Bleed")} {bleedSec}s</color>";
                    else
                    {
                        string hpHex = hpTier == 2 ? "#D1FAE5" : (hpTier == 1 ? "#FEF08A" : "#FECACA");
                        tc.MetricText = $"<color={hpHex}>{hpInt}</color><color=#94A3B8>/{maxHpInt}</color>";
                    }
                }

                if (fillRatio > 0.005f)
                    DrawSolidRect(new Rect(padL, barY, barW * fillRatio, barH), whiteTex, fillCol);

                GUI.Label(
                    new Rect(padL + barW + Mathf.Round(4f * scale), barY - Mathf.Round(7f * scale), numW, Mathf.Round(18f * scale)),
                    tc.MetricText,
                    hpNumStyle);

                // Trauma micro-tags overlaid cleanly above the bar's right end when injured (zero allocation static lookup!)
                if (e.IsAlive && !e.IsDowned && (e.HasHeavyBleed || e.HasLightBleed || e.HasFracture))
                {
                    int tMask = (e.HasHeavyBleed ? 4 : 0) | (e.HasLightBleed ? 2 : 0) | (e.HasFracture ? 1 : 0);
                    GUI.Label(
                        new Rect(padL, barY - Mathf.Round(14f * scale), barW, Mathf.Round(14f * scale)),
                        (ExiliumLanguage.Active ? TraumaLookupEn : TraumaLookup)[tMask],
                        badgeStyle);
                }
            }
        }

        private void DrawDownedTeammateBeacons(Player main)
        {
            var cam = EFT.CameraControl.CameraManager.Exist ? EFT.CameraControl.CameraManager.Instance.Camera : Camera.main;
            if (cam == null) return;

            float sw = Screen.width;
            float sh = Screen.height;
            float scale = Mathf.Clamp(sh / 1080f, 0.85f, 1.35f);
            beaconTitleStyle.fontSize = Mathf.RoundToInt(13f * scale);
            beaconSubStyle.fontSize = Mathf.RoundToInt(11f * scale);

            float pulse = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 5.8f);
            float boxW = Mathf.Round((ExiliumLanguage.Active ? 290f : 228f) * scale);
            float boxH = Mathf.Round(48f * scale);
            float marginX = boxW * 0.5f + Mathf.Round(28f * scale);
            float marginY = boxH * 0.5f + Mathf.Round(42f * scale);

            for (int i = 0; i < entries.Count; i++)
            {
                var e = entries[i];
                if (!e.IsAlive || !e.IsDowned) continue;
                // Hide floating beacon for the exact doll the player is actively channeling revive on (center banner already shows it)
                if (e.Member != null && EchelonRescueSystem.TryGetActivePlayerReviveProgress(e.Member, out _))
                    continue;

                Vector3 worldAnchor = e.WorldPos + Vector3.up * 0.98f;
                Vector3 sp = cam.WorldToScreenPoint(worldAnchor);

                float cx = sw * 0.5f;
                float cy = sh * 0.5f;
                float guiX, guiY;
                bool clampedOffscreen = false;
                string dirArrow = "▼";

                if (sp.z <= 0.15f)
                {
                    // Behind camera: reflect across screen center and push to perimeter
                    clampedOffscreen = true;
                    Vector2 dir = new Vector2(-(sp.x - cx), (sp.y - cy));
                    if (dir.sqrMagnitude < 0.001f) dir = Vector2.up;
                    dir.Normalize();
                    ClampRayToScreenEdge(cx, cy, dir, sw, sh, marginX, marginY, out guiX, out guiY, out dirArrow);
                }
                else
                {
                    guiX = sp.x;
                    guiY = sh - sp.y - Mathf.Round(26f * scale);
                    if (guiX < marginX || guiX > sw - marginX || guiY < marginY || guiY > sh - marginY)
                    {
                        clampedOffscreen = true;
                        Vector2 dir = new Vector2(guiX - cx, guiY - cy);
                        if (dir.sqrMagnitude < 0.001f) dir = Vector2.down;
                        dir.Normalize();
                        ClampRayToScreenEdge(cx, cy, dir, sw, sh, marginX, marginY, out guiX, out guiY, out dirArrow);
                    }
                }

                var rect = new Rect(guiX - boxW * 0.5f, guiY - boxH * 0.5f, boxW, boxH);
                GUI.Box(rect, GUIContent.none, beaconBoxStyle);

                Color borderCol = e.ReviveProgress01 > 0.01f
                    ? Color.Lerp(new Color(0.22f, 0.82f, 1.0f, 0.85f), Color.white, 0.3f * pulse)
                    : Color.Lerp(new Color(1.0f, 0.25f, 0.20f, 0.85f), new Color(1.0f, 0.72f, 0.20f, 1.0f), pulse);
                DrawSolidRect(new Rect(rect.x, rect.y, rect.width, 2f), whiteTex, borderCol);
                DrawSolidRect(new Rect(rect.x, rect.yMax - 2f, rect.width, 2f), whiteTex, borderCol);

                string distStr = $"{Mathf.RoundToInt(e.DistanceMeters)}m";
                string titleLine = clampedOffscreen
                    ? (ExiliumLanguage.Active ? $"<color=#FFB84D>{dirArrow}</color> <color=#FF6B6B>+ {e.DisplayName} down</color>  <color=#F8FAFC>{distStr}</color>" : $"<color=#FFB84D>{dirArrow}</color> <color=#FF6B6B>✚ {e.DisplayName} 倒地</color>  <color=#F8FAFC>{distStr}</color>")
                    : (ExiliumLanguage.Active ? $"<color=#FF6B6B>+ {e.DisplayName} needs aid</color>  <color=#FDE047>{distStr}</color>" : $"<color=#FF6B6B>✚ {e.DisplayName} 倒地求援</color>  <color=#FDE047>{distStr}</color>");

                string subLine;
                if (e.ReviveProgress01 > 0.01f && !string.IsNullOrEmpty(e.ReviverName))
                    subLine = (ExiliumLanguage.Active ? $"<color=#7CE8FF>{e.ReviverName} reviving ({Mathf.RoundToInt(e.ReviveProgress01 * 100f)}%)</color>" : $"<color=#7CE8FF>⚡ {e.ReviverName} 正在急救 ({Mathf.RoundToInt(e.ReviveProgress01 * 100f)}%)</color>");
                else if (e.DistanceMeters <= 3.0f)
                    subLine = (ExiliumLanguage.Active ? $"<color=#FDE047>Aim and press [F] to revive</color> · {Mathf.CeilToInt(e.BleedRemainSec)}s left" : $"<color=#FDE047>对准按 [F] 紧急拉起</color> · 剩余 {Mathf.CeilToInt(e.BleedRemainSec)}s");
                else if (!string.IsNullOrEmpty(e.ReviverName))
                    subLine = (ExiliumLanguage.Active ? $"<color=#FCA5A5>Bleedout {Mathf.CeilToInt(e.BleedRemainSec)}s</color> · <color=#7CE8FF>{e.ReviverName} en route</color>" : $"<color=#FCA5A5>流血 {Mathf.CeilToInt(e.BleedRemainSec)}s</color> · <color=#7CE8FF>{e.ReviverName} 驰援中</color>");
                else
                    subLine = (ExiliumLanguage.Active ? $"<color=#FCA5A5>Bleedout in {Mathf.CeilToInt(e.BleedRemainSec)}s · Needs aid</color>" : $"<color=#FCA5A5>流血倒计时 {Mathf.CeilToInt(e.BleedRemainSec)}s · 急需救援</color>");

                GUI.Label(new Rect(rect.x + 6f, rect.y + Mathf.Round(3f * scale), rect.width - 12f, Mathf.Round(20f * scale)), titleLine, beaconTitleStyle);
                GUI.Label(new Rect(rect.x + 6f, rect.y + Mathf.Round(21f * scale), rect.width - 12f, Mathf.Round(18f * scale)), subLine, beaconSubStyle);

                float pBarW = rect.width - 16f;
                float pBarY = rect.yMax - Mathf.Round(7f * scale);
                GUI.DrawTexture(new Rect(rect.x + 8f, pBarY, pBarW, 4f), barTrackTex);
                float ratio = e.ReviveProgress01 > 0.01f ? e.ReviveProgress01 : e.BleedRatio01;
                DrawSolidRect(new Rect(rect.x + 8f, pBarY, pBarW * Mathf.Clamp01(ratio), 4f), whiteTex, borderCol);
            }
        }

        internal static void ClampRayToScreenEdge(
            float cx,
            float cy,
            Vector2 dir,
            float sw,
            float sh,
            float marginX,
            float marginY,
            out float outX,
            out float outY,
            out string arrow)
        {
            float halfW = Mathf.Max(40f, cx - marginX);
            float halfH = Mathf.Max(40f, cy - marginY);
            float tx = Mathf.Abs(dir.x) > 0.0001f ? halfW / Mathf.Abs(dir.x) : float.MaxValue;
            float ty = Mathf.Abs(dir.y) > 0.0001f ? halfH / Mathf.Abs(dir.y) : float.MaxValue;
            float t = Mathf.Min(tx, ty);
            outX = cx + dir.x * t;
            outY = cy + dir.y * t;

            float ang = Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg; // 0=Right, 90=Down, -90=Up
            if (ang >= -22.5f && ang < 22.5f) arrow = "▶";
            else if (ang >= 22.5f && ang < 67.5f) arrow = "◢";
            else if (ang >= 67.5f && ang < 112.5f) arrow = "▼";
            else if (ang >= 112.5f && ang < 157.5f) arrow = "◣";
            else if (ang >= -67.5f && ang < -22.5f) arrow = "◥";
            else if (ang >= -112.5f && ang < -67.5f) arrow = "▲";
            else if (ang >= -157.5f && ang < -112.5f) arrow = "◤";
            else arrow = "◀";
        }

        public void Dispose()
        {
            if (_preCullCb != null) Camera.onPreCull -= _preCullCb;
            visualizer?.Dispose();
            ClearAllXRayState();
            cardTextCaches.Clear();
            if (xrayOccludedFillMat != null) Object.Destroy(xrayOccludedFillMat);
            if (xrayOccludedGlowMat != null) Object.Destroy(xrayOccludedGlowMat);
            if (xrayVisibleRimMat != null) Object.Destroy(xrayVisibleRimMat);
            if (whiteTex != null) Object.Destroy(whiteTex);
            if (cardBgTex != null) Object.Destroy(cardBgTex);
            if (cardDownedBgTex != null) Object.Destroy(cardDownedBgTex);
            if (barTrackTex != null) Object.Destroy(barTrackTex);
            if (Gfl2Ref.Same(Instance, this))
                Instance = null;
        }
    }
}
