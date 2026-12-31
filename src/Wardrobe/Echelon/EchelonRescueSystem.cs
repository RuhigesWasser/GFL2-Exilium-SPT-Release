using System;
using System.Collections.Generic;
using System.Linq.Expressions;
using System.Reflection;
using BepInEx.Bootstrap;
using Comfort.Common;
using EFT;
using EFT.Communications;
using EFT.HealthSystem;
using HarmonyLib;
using UnityEngine;
using UnityEngine.AI;

namespace Gfl2.Destroyer
{
    /// <summary>
    /// Self-contained Bidirectional High-Priority Mutual Rescue System (`EchelonRescueSystem`):
    ///   1. Lethal hit interception (`DestroyBodyPart` + `TryToKillAfterDestroyPart` + `Kill` + `ApplyDamage` shield)
    ///      for both Echelon Dolls and Commander (`MainPlayer`), preventing 0-HP recursive death loops.
    ///   2. Ghost De-Aggro protocol across `BotsGroup`, `BotMemory`, and optional `SAIN` so hostile AI switch fire
    ///      to standing squadmates instead of executing downed actors.
    ///   3. Priority-99 AI Rescue Brain + Cover Guard perimeter + 4.5s NavMesh stuck-terrain safe warp fallback.
    ///   4. Zero-softlock squad-wipe & manual `[Backspace]` give-up handling + tactical HUD progress overlay.
    ///   5. Full integration with the 964-line `interactions-rescue.json` voice dialogue engine + Neural Affinity XP,
    ///      plus soft reflection compatibility with external `KeepMeAlive` (`com.keepmealive.fika`).
    /// </summary>
    internal sealed class EchelonRescueSystem : IDisposable
    {
        internal const float PlayerReviveChannelSeconds = 3.2f;
        internal const float AiReviveCommanderSeconds = 3.0f;
        internal const float AiReviveDollSeconds = 3.4f;

        private static readonly EBodyPart[] AllRestoreParts =
        {
            EBodyPart.Head,
            EBodyPart.Chest,
            EBodyPart.Stomach,
            EBodyPart.LeftArm,
            EBodyPart.RightArm,
            EBodyPart.LeftLeg,
            EBodyPart.RightLeg
        };

        private static EchelonRescueSystem activeInstance;

        private readonly EchelonRaidManager manager;
        private float nextArbitrationTime;
        private float lastIncomingAt = float.NegativeInfinity;
        private float assessedAt;
        private Vector3 lastIncomingFrom;
        private readonly Dictionary<string, Vector3> visibleHostiles = new Dictionary<string, Vector3>();
        private readonly Dictionary<EchelonMemberState, (float visible, float shootable)> threats =
            new Dictionary<EchelonMemberState, (float, float)>();
        private readonly HashSet<Player> exposedPatients = new HashSet<Player>();
        private bool combat;
        private int standing;
        private float nextSmokeCheck;
        private float nextDeferLog;
        private float commanderWipeDeathAt = -1f;
        private float backspaceHoldSeconds;
        private float lastSquadDownedVoiceAt = -999f;

        // Player -> Downed Doll [F] revive channel state
        private EchelonMemberState activePlayerReviveTarget;
        private float playerReviveStartTime = -1f;
        private float playerReviveRequiredDuration = PlayerReviveChannelSeconds;

        // Authoritative rescue assignments keyed by downed patient ProfileId (prevents AI bleedout read/write mismatch,
        // enables parallel multi-downed rescues, locks active channels against stealing, and bounds bleedout grace).
        private sealed class RescueAssignment
        {
            internal string PatientProfileId;
            internal Player PatientPlayer;
            internal EchelonMemberState PatientDoll;
            internal EchelonMemberState Rescuer;
            internal float ChannelStartTime = -1f;
            internal float RequiredDuration;
            internal float LastValidContactAt = -99f;
            internal float BleedoutGraceUntil = -1f;
        }

        private readonly Dictionary<string, RescueAssignment> activeRescueAssignments =
            new Dictionary<string, RescueAssignment>(StringComparer.Ordinal);
        private readonly List<WeakReference<BotsGroup>> purgedCommanderHostileGroups =
            new List<WeakReference<BotsGroup>>();
        private float commanderReAggroAt = -1f;

        // Soft compatibility with external KeepMeAlive 1.1.0+ (`com.keepmealive.fika`)
        private bool kmaChecked;
        private bool hasExternalKeepMeAlive;
        private bool wasExternalKmaDowned;
        private bool kmaTeamAuthSentForCurrentDown;
        private MethodInfo kmaTryGetStateMethod;
        private MethodInfo kmaIsCriticalMethod;
        private PropertyInfo kmaStateProp;
        private PropertyInfo kmaIsCriticalProp;
        private PropertyInfo kmaCriticalTimerProp;
        private PropertyInfo kmaIsSelfRevivingProp;
        private PropertyInfo kmaReviveReqSourceProp;
        private PropertyInfo kmaCurrentReviverIdProp;
        private MethodInfo kmaAuthorizeReviveStartMethod;
        private MethodInfo kmaCompleteLocalReviveMethod;
        private MethodInfo kmaBeginPostRevivalMethod;
        private MethodInfo kmaLegacyReviveMethod;
        // O6: Compiled zero-alloc delegates + 0.1s state cache for hot KeepMeAlive probes
        private Func<string, object> kmaTryGetStateFast;
        private Func<string, bool> kmaIsCriticalMethodFast;
        private Func<object, float> kmaCriticalTimerFast;
        private Func<object, bool> kmaIsSelfRevivingFast;
        private Func<object, bool> kmaIsCriticalPropFast;
        private Func<object, int> kmaStateCodeFast;
        private bool kmaStatePropIsBool;
        private Func<object, bool> kmaStateBoolFast;
        private Player kmaCachedPlayer;
        private float kmaCacheUntil;
        private bool kmaCachedDowned;
        private float kmaCachedBleedRemain;

        // Lightweight IMGUI styles & textures for tactical downed/revive banner
        private Texture2D barBgTex;
        private Texture2D barFillAmberTex;
        private Texture2D barFillCrimsonTex;
        private GUIStyle bannerTitleStyle;
        private GUIStyle bannerSubStyle;

        internal bool IsPlayerRevivingDoll => activePlayerReviveTarget != null;

        internal static bool TryGetActivePlayerReviveProgress(EchelonMemberState target, out float progress01)
        {
            progress01 = 0f;
            var inst = activeInstance;
            if (inst == null || target == null || !ReferenceEquals(inst.activePlayerReviveTarget, target) || inst.playerReviveStartTime < 0f)
                return false;
            float req = inst.playerReviveRequiredDuration > 0.1f ? inst.playerReviveRequiredDuration : PlayerReviveChannelSeconds;
            progress01 = Mathf.Clamp01((Time.time - inst.playerReviveStartTime) / req);
            return true;
        }

        internal EchelonRescueSystem(EchelonRaidManager raidManager)
        {
            manager = raidManager;
            activeInstance = this;
            EchelonRuntime.ExecuteRescueLogicHook = ExecuteRescueLogic;
            EchelonRuntime.IsActorDownedHook = IsActorDowned;
            DetectKeepMeAliveBridge();
        }

        public void Dispose()
        {
            ResetRaid();
            if (ReferenceEquals(EchelonRuntime.ExecuteRescueLogicHook, (Action<EchelonMemberState>)ExecuteRescueLogic))
                EchelonRuntime.ExecuteRescueLogicHook = null;
            if (ReferenceEquals(EchelonRuntime.IsActorDownedHook, (Func<IPlayer, bool>)IsActorDowned))
                EchelonRuntime.IsActorDownedHook = null;
            if (ReferenceEquals(activeInstance, this))
                activeInstance = null;
            if (barBgTex != null) UnityEngine.Object.Destroy(barBgTex);
            if (barFillAmberTex != null) UnityEngine.Object.Destroy(barFillAmberTex);
            if (barFillCrimsonTex != null) UnityEngine.Object.Destroy(barFillCrimsonTex);
        }

        internal void ResetRaid()
        {
            lastIncomingAt = float.NegativeInfinity;
            nextSmokeCheck = nextDeferLog = 0f;
            visibleHostiles.Clear();
            exposedPatients.Clear();
            threats.Clear();
            nextArbitrationTime = 0f;
            commanderWipeDeathAt = -1f;
            backspaceHoldSeconds = 0f;
            lastSquadDownedVoiceAt = -999f;
            wasExternalKmaDowned = false;
            kmaTeamAuthSentForCurrentDown = false;
            kmaCachedPlayer = null;
            kmaCacheUntil = 0f;
            kmaCachedDowned = false;
            kmaCachedBleedRemain = 0f;
            activeRescueAssignments.Clear();
            purgedCommanderHostileGroups.Clear();
            commanderReAggroAt = -1f;
            CancelPlayerReviveChannel(silent: true);
            EchelonRuntime.IsCommanderDowned = false;
            EchelonRuntime.CommanderDownedAtTime = 0f;
            EchelonRuntime.CommanderBleedoutExpireTime = 0f;
            EchelonRuntime.CommanderInvulnerableUntil = 0f;
            EchelonRuntime.AllowCommanderGenuineDeath = false;
            EchelonRuntime.CommanderRevivesUsed = 0;
            EchelonRuntime.CommanderCurrentReviverName = "";
            EchelonRuntime.CommanderReviveProgress01 = 0f;
        }

        internal void InstallPatches(Harmony harmony)
        {
            if (harmony == null) return;
            try
            {
                var destroyPart = AccessTools.DeclaredMethod(typeof(ActiveHealthController), nameof(ActiveHealthController.DestroyBodyPart));
                if (destroyPart != null)
                    harmony.Patch(destroyPart, prefix: new HarmonyMethod(typeof(EchelonRescueSystem), nameof(OnDestroyBodyPartPrefix)));

                var kill = AccessTools.DeclaredMethod(typeof(ActiveHealthController), nameof(ActiveHealthController.Kill));
                if (kill != null)
                    harmony.Patch(kill, prefix: new HarmonyMethod(typeof(EchelonRescueSystem), nameof(OnKillPrefix)));

                var applyDamage = AccessTools.DeclaredMethod(typeof(ActiveHealthController), nameof(ActiveHealthController.ApplyDamage));
                if (applyDamage != null)
                    harmony.Patch(applyDamage, prefix: new HarmonyMethod(typeof(EchelonRescueSystem), nameof(OnApplyDamagePrefix)));

                var botMemAdd = AccessTools.DeclaredMethod(typeof(BotMemory), nameof(BotMemory.AddEnemy));
                if (botMemAdd != null)
                    harmony.Patch(botMemAdd, prefix: new HarmonyMethod(typeof(EchelonRescueSystem), nameof(OnBotMemoryAddEnemyPrefix)));

                TryPatchOptionalSainAggro(harmony);
            }
            catch (Exception e)
            {
                Rendering.Plugin.Log?.LogWarning("[GFL2-Rescue] Optional health/aggro patch warning: " + e.GetBaseException().Message);
            }
        }

        private static void TryPatchOptionalSainAggro(Harmony harmony)
        {
            try
            {
                var sainEnemyCtrl = AccessTools.TypeByName("SAIN.SAINComponent.Classes.EnemyClasses.EnemyListController");
                if (sainEnemyCtrl == null || sainEnemyCtrl.IsGenericType) return;
                MethodInfo target = null;
                foreach (var m in sainEnemyCtrl.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                {
                    if (!string.Equals(m.Name, "tryAddEnemy", StringComparison.OrdinalIgnoreCase)) continue;
                    var ps = m.GetParameters();
                    if (ps.Length >= 1 && typeof(IPlayer).IsAssignableFrom(ps[0].ParameterType))
                    {
                        target = m;
                        break;
                    }
                }
                if (target != null)
                {
                    harmony.Patch(target, prefix: new HarmonyMethod(typeof(EchelonRescueSystem), nameof(OnSainTryAddEnemyPrefix)));
                }
            }
            catch { }
        }

        private void DetectKeepMeAliveBridge()
        {
            if (kmaChecked) return;
            kmaChecked = true;
            try
            {
                if (!Chainloader.PluginInfos.TryGetValue("com.keepmealive.fika", out var info) || info?.Instance == null)
                    return;
                hasExternalKeepMeAlive = true;
                var asm = info.Instance.GetType().Assembly;
                const BindingFlags StaticAny = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
                const BindingFlags InstAny = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

                var rmSession = asm.GetType("KeepMeAlive.Runtime.State.RMSession", false);
                if (rmSession != null)
                {
                    foreach (var m in rmSession.GetMethods(StaticAny))
                    {
                        if (m.Name == "TryGetPlayerState" && m.GetParameters().Length == 2)
                        {
                            kmaTryGetStateMethod = m;
                            var stateType = m.GetParameters()[1].ParameterType.GetElementType();
                            if (stateType != null)
                            {
                                // KeepMeAlive 1.1.0 RMPlayer exposes State (RMState: BleedingOut=2, Reviving=3) & IsCritical (NOT IsDowned)
                                kmaStateProp = stateType.GetProperty("State", InstAny) ?? stateType.GetProperty("IsDowned", InstAny);
                                kmaIsCriticalProp = stateType.GetProperty("IsCritical", InstAny);
                                kmaCriticalTimerProp = stateType.GetProperty("CriticalTimer", InstAny);
                                kmaIsSelfRevivingProp = stateType.GetProperty("IsSelfReviving", InstAny);
                                kmaReviveReqSourceProp = stateType.GetProperty("ReviveRequestedSource", InstAny);
                                kmaCurrentReviverIdProp = stateType.GetProperty("CurrentReviverId", InstAny);
                                CompileKmaFastDelegates(m, stateType);
                            }
                        }
                        else if (m.Name == "IsPlayerCritical" && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType == typeof(string))
                        {
                            kmaIsCriticalMethod = m;
                            try
                            {
                                var p = Expression.Parameter(typeof(string), "pid");
                                var body = Expression.Convert(Expression.Call(m, p), typeof(bool));
                                kmaIsCriticalMethodFast = Expression.Lambda<Func<string, bool>>(body, p).Compile();
                            }
                            catch { kmaIsCriticalMethodFast = null; }
                        }
                    }
                }

                var revAuth = asm.GetType("KeepMeAlive.Gameplay.Revival.RevivalAuthority", false);
                if (revAuth != null)
                {
                    kmaAuthorizeReviveStartMethod = revAuth.GetMethod(
                        "AuthorizeReviveStartAsync",
                        StaticAny,
                        null,
                        new[] { typeof(string), typeof(string), typeof(string) },
                        null);
                }

                var revCtrl = asm.GetType("KeepMeAlive.Gameplay.Revival.RevivalController", false);
                if (revCtrl != null)
                {
                    foreach (var m in revCtrl.GetMethods(StaticAny))
                    {
                        if (m.Name == "CompleteLocalRevive" && m.GetParameters().Length == 2)
                            kmaCompleteLocalReviveMethod = m;
                        else if (m.Name == "CompleteRevive" || m.Name == "RevivePlayer")
                            kmaLegacyReviveMethod = m;
                    }
                }

                var postRevCtrl = asm.GetType("KeepMeAlive.Gameplay.Revival.PostRevivalController", false);
                if (postRevCtrl != null)
                {
                    foreach (var m in postRevCtrl.GetMethods(StaticAny))
                    {
                        if (m.Name == "BeginPostRevival" && m.GetParameters().Length == 4)
                        {
                            kmaBeginPostRevivalMethod = m;
                            break;
                        }
                    }
                }

                Rendering.Plugin.Log?.LogInfo(
                    $"[GFL2-Rescue] Detected external KeepMeAlive (state={kmaStateProp?.Name ?? "none"}, revive={kmaCompleteLocalReviveMethod?.Name ?? kmaLegacyReviveMethod?.Name ?? "none"}); bridging Echelon AI rescue & 964-line voices.");
            }
            catch { }
        }

        private void CompileKmaFastDelegates(MethodInfo tryGetMethod, Type stateType)
        {
            try
            {
                var pPid = Expression.Parameter(typeof(string), "pid");
                var vOut = Expression.Variable(stateType, "st");
                var call = Expression.Call(tryGetMethod, pPid, vOut);
                var body = Expression.Block(
                    new[] { vOut },
                    Expression.Condition(call, Expression.Convert(vOut, typeof(object)), Expression.Constant(null, typeof(object))));
                kmaTryGetStateFast = Expression.Lambda<Func<string, object>>(body, pPid).Compile();
            }
            catch { kmaTryGetStateFast = null; }

            if (kmaCriticalTimerProp != null)
            {
                try
                {
                    var p = Expression.Parameter(typeof(object), "o");
                    var propExpr = Expression.Property(Expression.Convert(p, stateType), kmaCriticalTimerProp);
                    var body = Expression.Convert(propExpr, typeof(float));
                    kmaCriticalTimerFast = Expression.Lambda<Func<object, float>>(body, p).Compile();
                }
                catch { kmaCriticalTimerFast = null; }
            }

            if (kmaIsSelfRevivingProp != null && kmaIsSelfRevivingProp.PropertyType == typeof(bool))
            {
                try
                {
                    var p = Expression.Parameter(typeof(object), "o");
                    var body = Expression.Property(Expression.Convert(p, stateType), kmaIsSelfRevivingProp);
                    kmaIsSelfRevivingFast = Expression.Lambda<Func<object, bool>>(body, p).Compile();
                }
                catch { kmaIsSelfRevivingFast = null; }
            }

            if (kmaIsCriticalProp != null && kmaIsCriticalProp.PropertyType == typeof(bool))
            {
                try
                {
                    var p = Expression.Parameter(typeof(object), "o");
                    var body = Expression.Property(Expression.Convert(p, stateType), kmaIsCriticalProp);
                    kmaIsCriticalPropFast = Expression.Lambda<Func<object, bool>>(body, p).Compile();
                }
                catch { kmaIsCriticalPropFast = null; }
            }

            if (kmaStateProp != null)
            {
                try
                {
                    var p = Expression.Parameter(typeof(object), "o");
                    var propExpr = Expression.Property(Expression.Convert(p, stateType), kmaStateProp);
                    if (kmaStateProp.PropertyType == typeof(bool))
                    {
                        kmaStatePropIsBool = true;
                        kmaStateBoolFast = Expression.Lambda<Func<object, bool>>(propExpr, p).Compile();
                    }
                    else if (kmaStateProp.PropertyType.IsEnum || kmaStateProp.PropertyType == typeof(int))
                    {
                        kmaStatePropIsBool = false;
                        var body = Expression.Convert(propExpr, typeof(int));
                        kmaStateCodeFast = Expression.Lambda<Func<object, int>>(body, p).Compile();
                    }
                }
                catch
                {
                    kmaStateBoolFast = null;
                    kmaStateCodeFast = null;
                }
            }
        }

        private bool TryGetKeepMeAliveStateObj(Player mainPlayer, out object rmPlayerObj)
        {
            rmPlayerObj = null;
            if (!hasExternalKeepMeAlive || mainPlayer == null || kmaTryGetStateMethod == null || string.IsNullOrEmpty(mainPlayer.ProfileId))
                return false;
            if (kmaTryGetStateFast != null)
            {
                try
                {
                    rmPlayerObj = kmaTryGetStateFast(mainPlayer.ProfileId);
                    return rmPlayerObj != null;
                }
                catch { kmaTryGetStateFast = null; }
            }
            try
            {
                object[] args = { mainPlayer.ProfileId, null };
                if ((bool)kmaTryGetStateMethod.Invoke(null, args) && args[1] != null)
                {
                    rmPlayerObj = args[1];
                    return true;
                }
            }
            catch { }
            return false;
        }

        private bool IsKeepMeAlivePlayerDowned(Player mainPlayer, out float bleedRemainSec, bool forceFresh = false)
        {
            bleedRemainSec = 0f;
            if (!hasExternalKeepMeAlive || mainPlayer == null)
                return false;
            float now = Time.unscaledTime;
            if (!forceFresh && kmaCachedPlayer != null && ReferenceEquals(kmaCachedPlayer, mainPlayer) && now < kmaCacheUntil)
            {
                bleedRemainSec = kmaCachedBleedRemain;
                return kmaCachedDowned;
            }
            bool downed = false;
            bool probedOk = false;
            try
            {
                if (TryGetKeepMeAliveStateObj(mainPlayer, out object st))
                {
                    if (kmaCriticalTimerFast != null)
                    {
                        try { bleedRemainSec = Mathf.Max(0f, kmaCriticalTimerFast(st)); } catch { }
                    }
                    else if (kmaCriticalTimerProp != null)
                    {
                        try { bleedRemainSec = Mathf.Max(0f, Convert.ToSingle(kmaCriticalTimerProp.GetValue(st, null))); } catch { }
                    }
                    if (kmaStateProp != null)
                    {
                        if (kmaStatePropIsBool && kmaStateBoolFast != null)
                        {
                            downed = kmaStateBoolFast(st);
                        }
                        else if (!kmaStatePropIsBool && kmaStateCodeFast != null)
                        {
                            int code = kmaStateCodeFast(st);
                            if (code == 2) downed = true;
                            else if (code == 3)
                            {
                                bool selfRev = false;
                                if (kmaIsSelfRevivingFast != null)
                                    try { selfRev = kmaIsSelfRevivingFast(st); } catch { }
                                else if (kmaIsSelfRevivingProp != null)
                                    try { selfRev = Convert.ToBoolean(kmaIsSelfRevivingProp.GetValue(st, null)); } catch { }
                                downed = !selfRev;
                            }
                        }
                        else
                        {
                            object val = kmaStateProp.GetValue(st, null);
                            if (val is bool bVal)
                                downed = bVal;
                            else if (val != null)
                            {
                                // KeepMeAlive RMState: None=0, CoolDown=1, BleedingOut=2, Reviving=3, Revived=4
                                int code = Convert.ToInt32(val);
                                if (code == 2)
                                    downed = true;
                                else if (code == 3)
                                {
                                    bool selfRev = false;
                                    if (kmaIsSelfRevivingProp != null)
                                    {
                                        try { selfRev = Convert.ToBoolean(kmaIsSelfRevivingProp.GetValue(st, null)); } catch { }
                                    }
                                    downed = !selfRev;
                                }
                            }
                        }
                    }
                    else if (kmaIsCriticalPropFast != null)
                    {
                        downed = kmaIsCriticalPropFast(st);
                    }
                    else if (kmaIsCriticalProp != null)
                    {
                        downed = Convert.ToBoolean(kmaIsCriticalProp.GetValue(st, null));
                    }
                    probedOk = true;
                }
                else if (kmaIsCriticalMethodFast != null && !string.IsNullOrEmpty(mainPlayer.ProfileId))
                {
                    downed = kmaIsCriticalMethodFast(mainPlayer.ProfileId);
                    probedOk = true;
                }
                else if (kmaIsCriticalMethod != null && !string.IsNullOrEmpty(mainPlayer.ProfileId))
                {
                    downed = Convert.ToBoolean(kmaIsCriticalMethod.Invoke(null, new object[] { mainPlayer.ProfileId }));
                    probedOk = true;
                }
            }
            catch { }
            if (probedOk)
            {
                kmaCachedPlayer = mainPlayer;
                kmaCachedDowned = downed;
                kmaCachedBleedRemain = bleedRemainSec;
                kmaCacheUntil = now + 0.10f;
            }
            return downed;
        }

        private bool IsKeepMeAlivePlayerDowned(Player mainPlayer, bool forceFresh = false)
        {
            return IsKeepMeAlivePlayerDowned(mainPlayer, out _, forceFresh);
        }

        private void AuthorizeKeepMeAliveTeamRevive(Player mainPlayer, Player rescuer)
        {
            if (!hasExternalKeepMeAlive || kmaTeamAuthSentForCurrentDown || mainPlayer == null)
                return;
            kmaTeamAuthSentForCurrentDown = true;
            try
            {
                if (kmaAuthorizeReviveStartMethod != null && !string.IsNullOrEmpty(mainPlayer.ProfileId))
                {
                    string revId = rescuer?.ProfileId ?? "";
                    kmaAuthorizeReviveStartMethod.Invoke(null, new object[] { mainPlayer.ProfileId, revId, "team" });
                }
            }
            catch { }
        }

        private void CompleteKeepMeAliveRevive(Player patient, Player rescuer)
        {
            if (!hasExternalKeepMeAlive || patient == null)
                return;
            kmaCacheUntil = 0f;
            try
            {
                if (TryGetKeepMeAliveStateObj(patient, out object st))
                {
                    // ReviveSource.Team = 1
                    try { kmaReviveReqSourceProp?.SetValue(st, 1, null); } catch { }
                    try { kmaCurrentReviverIdProp?.SetValue(st, rescuer?.ProfileId ?? "", null); } catch { }

                    if (kmaCompleteLocalReviveMethod != null)
                    {
                        kmaCompleteLocalReviveMethod.Invoke(null, new object[] { patient, st });
                        // Verify state left BleedingOut (2); if not, enforce BeginPostRevival directly
                        if (IsKeepMeAlivePlayerDowned(patient, forceFresh: true) && kmaBeginPostRevivalMethod != null)
                        {
                            kmaBeginPostRevivalMethod.Invoke(null, new object[] { patient, patient.ProfileId ?? "", st, true });
                            kmaCacheUntil = 0f;
                        }
                        return;
                    }
                    if (kmaBeginPostRevivalMethod != null)
                    {
                        kmaBeginPostRevivalMethod.Invoke(null, new object[] { patient, patient.ProfileId ?? "", st, true });
                        return;
                    }
                }
                if (kmaLegacyReviveMethod != null)
                {
                    var ps = kmaLegacyReviveMethod.GetParameters();
                    if (ps.Length == 1 && ps[0].ParameterType == typeof(Player))
                        kmaLegacyReviveMethod.Invoke(null, new object[] { patient });
                    else if (ps.Length == 2)
                        kmaLegacyReviveMethod.Invoke(null, new object[] { patient, rescuer });
                }
            }
            catch (Exception e)
            {
                Rendering.Plugin.Log?.LogWarning("[GFL2-Rescue] KeepMeAlive CompleteRevive bridge warning: " + e.GetBaseException().Message);
            }
        }

        // ===================== PUBLIC QUERIES =====================
        internal static bool IsActorDowned(IPlayer person)
        {
            if (person == null) return false;
            var gw = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null;
            if (gw?.MainPlayer != null && ReferenceEquals(person, gw.MainPlayer))
                return EchelonRuntime.IsCommanderDowned || (activeInstance != null && activeInstance.IsKeepMeAlivePlayerDowned(gw.MainPlayer, forceFresh: true));
            string pid = person.ProfileId;
            return EchelonRuntime.TryGetMember(pid, out var m) && m.IsDowned &&
                   ReferenceEquals(m.Player, person) && InCurrentSquad(m);
        }

        // A seat or profile can be reused while an interaction or a rescue assignment is pending.
        private static bool InCurrentSquad(EchelonMemberState member)
        {
            var members = EchelonRuntime.ActiveMembers;
            for (int i = 0; i < members.Count; i++)
                if (ReferenceEquals(members[i], member)) return true;
            return false;
        }

        // The health hooks also receive hits outside the current PMC raid and on unrelated bots.
        private static bool TryGetRescueActor(Player player, out EchelonMemberState member)
        {
            member = null;
            if (player == null || !EchelonSettings.Current.MasterEnabled || !EchelonSettings.Current.EnableMutualRescue ||
                EchelonRuntime.ActiveMembers.Count == 0) return false;
            if (!player.IsYourPlayer && (!EchelonRuntime.TryGetMember(player.ProfileId, out member) ||
                !ReferenceEquals(member.Player, player) || !InCurrentSquad(member))) return false;
            var world = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null;
            var commander = world?.MainPlayer;
            return world != null && !(world is HideoutGameWorld) && commander != null && commander.IsYourPlayer &&
                   ReferenceEquals(member == null ? player : member.Commander, commander) &&
                   (commander.Side == EPlayerSide.Usec || commander.Side == EPlayerSide.Bear) &&
                   !EchelonRaidManager.IsRemoteFikaClient();
        }

        private bool IsCurrentPatient(Player patient, EchelonMemberState expected)
        {
            if (!TryGetRescueActor(patient, out var member) || !ReferenceEquals(member, expected) ||
                patient.HealthController?.IsAlive != true) return false;
            if (member != null) return member.IsDowned && !member.AllowGenuineDeath;
            return !EchelonRuntime.AllowCommanderGenuineDeath &&
                   (hasExternalKeepMeAlive ? IsKeepMeAlivePlayerDowned(patient) : EchelonRuntime.IsCommanderDowned);
        }

        private static bool HasStandingRescuer(Player commander, EchelonMemberState patient = null)
        {
            var members = EchelonRuntime.ActiveMembers;
            for (int i = 0; i < members.Count; i++)
            {
                var m = members[i];
                if (m != null && !ReferenceEquals(m, patient) && ReferenceEquals(m.Commander, commander) && CanRescue(m))
                    return true;
            }
            return false;
        }

        private bool IsInvulnerableOrDowned(Player player)
        {
            if (player == null) return false;
            float now = Time.time;
            if (player.IsYourPlayer)
            {
                if (EchelonRuntime.AllowCommanderGenuineDeath || hasExternalKeepMeAlive) return false;
                return (EchelonRuntime.IsCommanderDowned || now < EchelonRuntime.CommanderInvulnerableUntil) &&
                       TryGetRescueActor(player, out _);
            }
            if (EchelonRuntime.TryGetMember(player.ProfileId, out var m))
            {
                if (m.AllowGenuineDeath) return false;
                return (m.IsDowned || now < m.InvulnerableUntil) && TryGetRescueActor(player, out _);
            }
            return false;
        }

        private bool CanInterceptLethal(Player player, out EchelonMemberState dollState)
        {
            if (!TryGetRescueActor(player, out dollState)) return false;
            var cfg = EchelonSettings.Current;

            if (player.IsYourPlayer)
            {
                if (hasExternalKeepMeAlive) return false;
                if (EchelonRuntime.AllowCommanderGenuineDeath) return false;
                if (EchelonRuntime.IsCommanderDowned) return true;
                if (cfg.MaxCommanderRevivesPerRaid > 0 && EchelonRuntime.CommanderRevivesUsed >= cfg.MaxCommanderRevivesPerRaid)
                    return false;
                return HasStandingRescuer(player);
            }

            if (dollState != null)
            {
                if (dollState.AllowGenuineDeath) return false;
                if (dollState.IsDowned) return true;
                if (cfg.MaxDollRevivesPerRaid > 0 && dollState.DownedCountThisRaid >= cfg.MaxDollRevivesPerRaid)
                    return false;
                // Only intercept doll death if Commander (not native-downed or KMA-downed) or at least one other doll is standing
                var main = dollState.Commander;
                bool cmdDowned = EchelonRuntime.IsCommanderDowned || (hasExternalKeepMeAlive && IsKeepMeAlivePlayerDowned(main, forceFresh: true));
                bool cmdStanding = main != null && main.HealthController != null && main.HealthController.IsAlive && !cmdDowned;
                return cmdStanding || HasStandingRescuer(main, dollState);
            }
            return false;
        }

        private static void RestoreMinimumVitalHealth(ActiveHealthController ahc)
        {
            if (ahc == null) return;
            try
            {
                if (ahc.IsBodyPartDestroyed(EBodyPart.Head)) ahc.FullRestoreBodyPart(EBodyPart.Head);
                var head = ahc.GetBodyPartHealth(EBodyPart.Head, false);
                if (head.Current < 8f) ahc.ChangeHealth(EBodyPart.Head, 10f - head.Current, default);

                if (ahc.IsBodyPartDestroyed(EBodyPart.Chest)) ahc.FullRestoreBodyPart(EBodyPart.Chest);
                var chest = ahc.GetBodyPartHealth(EBodyPart.Chest, false);
                if (chest.Current < 14f) ahc.ChangeHealth(EBodyPart.Chest, 18f - chest.Current, default);

                ahc.RemoveNegativeEffects(EBodyPart.Common);
            }
            catch { }
        }

        private void EnterDowned(Player victim, EchelonMemberState dollState)
        {
            if (victim == null) return;
            float now = Time.time;
            var cfg = EchelonSettings.Current;

            if (victim.IsYourPlayer)
            {
                if (EchelonRuntime.IsCommanderDowned) return;
                EchelonRuntime.IsCommanderDowned = true;
                EchelonRuntime.NotifyCommanderDowned();
                EchelonRuntime.CommanderDownedAtTime = now;
                EchelonRuntime.CommanderBleedoutExpireTime = now + Mathf.Max(25f, cfg.CommanderBleedoutSeconds);
                EchelonRuntime.CommanderInvulnerableUntil = now + 2.5f;
                EchelonRuntime.CommanderRevivesUsed++;
                EchelonRuntime.CommanderCurrentReviverName = "";
                EchelonRuntime.CommanderReviveProgress01 = 0f;
                commanderWipeDeathAt = -1f;
                backspaceHoldSeconds = 0f;
                CancelPlayerReviveChannel(silent: true);

                try
                {
                    victim.EnableSprint(false);
                    if (victim.MovementContext != null)
                    {
                        if (victim.MovementContext.CanProne)
                            victim.MovementContext.IsInPronePose = true;
                        else
                            victim.MovementContext.SetPoseLevel(0f, true);
                    }
                    if (victim.HandsController is Player.FirearmController fc)
                        fc.SetTriggerPressed(false);
                }
                catch { }

                PurgeHostileAggroAgainst(victim);
                nextArbitrationTime = 0f;

                var rescuers = EchelonRuntime.ActiveMembers;
                EchelonMemberState nearest = null;
                float bestSq = float.MaxValue;
                for (int i = 0; i < rescuers.Count; i++)
                {
                    var r = rescuers[i];
                    if (r == null || !r.IsAlive || r.IsDowned || r.Player == null) continue;
                    float sq = (r.Player.Position - victim.Position).sqrMagnitude;
                    if (sq < bestSq) { bestSq = sq; nearest = r; }
                }
                if (nearest != null)
                {
                    EchelonRaidManager.NotificationManagerClass_Notify(
                        (ExiliumLanguage.Active ? "Commander down! Squad assessing rescue options." : "【心智危急】指挥官重伤倒地！小队正在评估救援位置。"));
                    if (bestSq > 12.25f)
                        manager.Owner?.Audio?.PlayStandardTrigger(nearest.Player, EPhraseTrigger.OnFriendlyDown, urgent: true);
                }
                return;
            }

            if (dollState != null && !dollState.IsDowned)
            {
                dollState.IsDowned = true;
                EchelonRuntime.InvalidateAliveDefendersCache();
                EchelonRuntime.NotifyMemberDowned(dollState);
                dollState.DownedAtTime = now;
                dollState.BleedoutExpireTime = now + Mathf.Max(30f, cfg.DollBleedoutSeconds);
                dollState.InvulnerableUntil = now + 2.5f;
                dollState.DownedCountThisRaid++;
                dollState.CurrentReviverProfileId = "";
                dollState.ReviveChannelStartTime = -1f;
                dollState.HasUrgentRescueTask = false;
                dollState.IsPrimaryRescuer = false;
                dollState.RescueTargetPlayer = null;
                dollState.IsBagOpenByCommander = false;

                EchelonRuntime.EnforceDownedDollImmobilization(dollState);

                PurgeHostileAggroAgainst(victim);
                nextArbitrationTime = 0f;

                EchelonRaidManager.NotificationManagerClass_Notify(
                    (ExiliumLanguage.Active ? $"{ExiliumLanguage.Display(dollState.Nickname)} down! Press F nearby to revive ({(int)cfg.DollBleedoutSeconds}s)." : $"【小队警报】{dollState.Nickname} 重伤倒地待援！（靠近按 F 紧急施救 · 剩余 {(int)cfg.DollBleedoutSeconds}s）"));

                if (manager.Owner?.Audio != null)
                {
                    float unscaledNow = Time.unscaledTime;
                    bool withinSquadMergeWindow = (unscaledNow - lastSquadDownedVoiceAt) < 2.5f;
                    if (!withinSquadMergeWindow && !manager.Owner.Audio.HasRecentSevereHurt(victim, 5.0f))
                    {
                        bool playedDowned = manager.Owner.Audio.HasTriggerClip(victim, "HurtNearDeath")
                            ? manager.Owner.Audio.PlayStandardTrigger(victim, EPhraseTrigger.HurtNearDeath, urgent: true)
                            : manager.Owner.Audio.PlayStandardTrigger(victim, EPhraseTrigger.NeedHelp, urgent: true);
                        if (playedDowned)
                            lastSquadDownedVoiceAt = unscaledNow;
                    }
                }
            }
        }

        private void PurgeHostileAggroAgainst(Player victim)
        {
            if (victim == null) return;
            try
            {
                var botGame = Singleton<IBotGame>.Instantiated ? Singleton<IBotGame>.Instance : null;
                var bots = botGame?.BotsController?.Bots?.BotOwners;
                if (bots == null) return;
                bool recordForCommander = victim.IsYourPlayer;
                var seenGroups = new HashSet<BotsGroup>();
                // First remove from each unique BotsGroup so OnEnemyRemove notifies SAIN cleanly before per-bot memory cleanup.
                foreach (var bot in bots)
                {
                    if (bot == null || EchelonRuntime.IsEchelonProfile(bot.ProfileId))
                        continue;
                    var group = bot.BotsGroup;
                    if (group == null || ReferenceEquals(group, EchelonRuntime.AlliedBotsGroup) || !seenGroups.Add(group))
                        continue;
                    if (recordForCommander && !EchelonRuntime.IsBtrGroup(group) && group.IsEnemy(victim))
                        RecordPurgedCommanderGroup(group);
                    try { group.RemoveEnemy(victim, EBotEnemyCause.death); } catch { }
                }
                foreach (var bot in bots)
                {
                    if (bot == null || EchelonRuntime.IsEchelonProfile(bot.ProfileId))
                        continue;
                    try { bot.Memory?.DeleteInfoAboutEnemy(victim); } catch { }
                }
            }
            catch { }
        }

        private void RecordPurgedCommanderGroup(BotsGroup group)
        {
            if (group == null) return;
            for (int i = purgedCommanderHostileGroups.Count - 1; i >= 0; i--)
            {
                if (!purgedCommanderHostileGroups[i].TryGetTarget(out var existing) || existing == null)
                {
                    purgedCommanderHostileGroups.RemoveAt(i);
                    continue;
                }
                if (ReferenceEquals(existing, group))
                    return;
            }
            purgedCommanderHostileGroups.Add(new WeakReference<BotsGroup>(group));
        }

        private void RestorePurgedCommanderHostility(Player mainPlayer)
        {
            if (mainPlayer == null || mainPlayer.HealthController?.IsAlive != true || IsActorDowned(mainPlayer))
                return;
            for (int i = 0; i < purgedCommanderHostileGroups.Count; i++)
            {
                if (!purgedCommanderHostileGroups[i].TryGetTarget(out var group) || group == null)
                    continue;
                if (group.MembersCount <= 0 || ReferenceEquals(group, EchelonRuntime.AlliedBotsGroup) || EchelonRuntime.IsBtrGroup(group))
                    continue;
                if (!group.IsEnemy(mainPlayer))
                {
                    try { group.AddEnemy(mainPlayer, EBotEnemyCause.initial); } catch { }
                }
            }
            purgedCommanderHostileGroups.Clear();
        }

        // ===================== COMPLETE REVIVE & 964-LINE VOICE TRIGGER =====================
        private void CompleteRevive(Player patient, Player rescuer)
        {
            if (patient == null) return;
            float now = Time.time;

            if (ReferenceEquals(activePlayerReviveTarget?.Player, patient))
            {
                activePlayerReviveTarget = null;
                playerReviveStartTime = -1f;
                playerReviveRequiredDuration = PlayerReviveChannelSeconds;
            }

            string patientLabel = (ExiliumLanguage.Active ? "Commander" : "指挥官");
            string rescuerLabel = (ExiliumLanguage.Active ? "Commander" : "指挥官");
            if (rescuer != null && EchelonRuntime.TryGetMember(rescuer.ProfileId, out var rescuerDoll))
                rescuerLabel = rescuerDoll.Nickname;
            if (!patient.IsYourPlayer && EchelonRuntime.TryGetMember(patient.ProfileId, out var patientDoll))
            {
                patientLabel = patientDoll.Nickname;
                patientDoll.IsDowned = false;
                EchelonRuntime.InvalidateAliveDefendersCache();
                patientDoll.CurrentReviverProfileId = "";
                patientDoll.ReviveChannelStartTime = -1f;
                patientDoll.InvulnerableUntil = now + 3.5f;
                patientDoll.ReAggroHostilesAt = now + 2.2f;
                try
                {
                    if (patient.MovementContext != null)
                    {
                        patient.MovementContext.IsInPronePose = false;
                        patient.MovementContext.SetPoseLevel(1f, true);
                        patient.MovementContext.SetCharacterMovementSpeed(1f, true);
                    }
                    patientDoll.BotOwner?.SetPose(1f);
                }
                catch { }
            }
            else if (patient.IsYourPlayer)
            {
                EchelonRuntime.IsCommanderDowned = false;
                EchelonRuntime.CommanderInvulnerableUntil = now + 3.5f;
                commanderReAggroAt = now + 2.2f;
                EchelonRuntime.CommanderCurrentReviverName = "";
                EchelonRuntime.CommanderReviveProgress01 = 0f;
                commanderWipeDeathAt = -1f;
                backspaceHoldSeconds = 0f;
                wasExternalKmaDowned = false;
                kmaTeamAuthSentForCurrentDown = false;

                if (hasExternalKeepMeAlive)
                    CompleteKeepMeAliveRevive(patient, rescuer);

                try
                {
                    if (patient.MovementContext != null)
                    {
                        patient.MovementContext.IsInPronePose = false;
                        patient.MovementContext.SetPoseLevel(1f, false);
                    }
                }
                catch { }
            }


            // Clear authoritative rescue assignment & all active AI rescue locks targeting this patient
            if (!string.IsNullOrEmpty(patient.ProfileId))
                activeRescueAssignments.Remove(patient.ProfileId);
            var allMembers = EchelonRuntime.ActiveMembers;
            for (int i = 0; i < allMembers.Count; i++)
            {
                var m = allMembers[i];
                if (m != null && ReferenceEquals(m.RescueTargetPlayer, patient))
                {
                    m.HasUrgentRescueTask = false;
                    m.IsPrimaryRescuer = false;
                    m.RescueTargetPlayer = null;
                    m.ReviveChannelStartTime = -1f;
                }
            }

            // Base revive restoration runs FIRST so ExiliumProgression Medic Lv.1-5 bonuses stack cleanly on top:
            //   - Always restore destroyed vitals (Head/Chest) so the patient survives.
            //   - When standalone (no ExiliumProgression role system), also restore non-vital black limbs;
            //     when ExiliumProgression is active, leave non-vital black limbs for Medic Lv.5 lossless revive
            //     or Medic Lv.3 field surgery!
            bool standaloneNoRoles = EchelonRuntime.ResolveRole == null || !EchelonRuntime.RoleBonusesEnabled;
            var ahc = patient.ActiveHealthController;
            if (ahc != null && ahc.IsAlive)
            {
                try
                {
                    for (int i = 0; i < AllRestoreParts.Length; i++)
                    {
                        var part = AllRestoreParts[i];
                        bool isVital = part == EBodyPart.Head || part == EBodyPart.Chest;
                        if (ahc.IsBodyPartDestroyed(part))
                        {
                            if (isVital || standaloneNoRoles)
                                ahc.FullRestoreBodyPart(part);
                            else
                                continue;
                        }
                        var hp = ahc.GetBodyPartHealth(part, false);
                        float targetHp = Mathf.Max(12f, hp.Maximum * 0.65f);
                        if (hp.Current < targetHp)
                            ahc.ChangeHealth(part, targetHp - hp.Current, default);
                    }
                    ahc.RemoveNegativeEffects(EBodyPart.Common);
                    ahc.DoPainKiller();
                }
                catch { }
            }

            // Fire post-revive callbacks AFTER base 65% restore so Medic Lv.1-3 (+40% remaining), Lv.4 (100% HP),
            // and Lv.5 (lossless black-limb restoration) are never overwritten by the base floor!
            EchelonRuntime.NotifyReviveCompleted(rescuer?.ProfileId ?? "", patient.ProfileId ?? "", patient.IsYourPlayer);

            EchelonRaidManager.NotificationManagerClass_Notify(
                patient.IsYourPlayer
                    ? (ExiliumLanguage.Active ? $"{rescuerLabel} revived you." : $"【紧急救援完成】{rescuerLabel} 已将你成功拉起！")
                    : (ExiliumLanguage.Active ? $"{rescuerLabel} revived {patientLabel}." : $"【紧急救援完成】{rescuerLabel} 已拉起 {patientLabel}，恢复作战状态！"));

            nextArbitrationTime = 0f;
        }

        // ===================== PLAYER [F] REVIVE INTERACTION =====================
        internal bool CanPlayerReviveDoll(Player mainPlayer, EchelonMemberState doll) =>
            mainPlayer != null && doll != null && ReferenceEquals(doll.Commander, mainPlayer) &&
            IsCurrentPatient(doll.Player, doll) && mainPlayer.HealthController?.IsAlive == true &&
            !EchelonRuntime.IsCommanderDowned && !(hasExternalKeepMeAlive && IsKeepMeAlivePlayerDowned(mainPlayer)) &&
            HasValidReviveContact(mainPlayer.Position, doll.Player.Position, 3.45f);

        internal void BeginPlayerReviveDoll(Player mainPlayer, EchelonMemberState doll)
        {
            if (activePlayerReviveTarget != null || !CanPlayerReviveDoll(mainPlayer, doll))
                return;

            activePlayerReviveTarget = doll;
            playerReviveStartTime = Time.time;
            float cmdKeyMult = EchelonRuntime.CommanderReviveDurationMultiplier?.Invoke() ?? 1f;
            playerReviveRequiredDuration = PlayerReviveChannelSeconds * Mathf.Clamp(cmdKeyMult, 0.25f, 1.5f);
            doll.CurrentReviverProfileId = mainPlayer.ProfileId;
            doll.ReviveChannelStartTime = Time.time;

            // Release any AI doll that was assigned to revive this doll so she provides cover fire instead
            if (!string.IsNullOrEmpty(doll.ProfileId))
                activeRescueAssignments.Remove(doll.ProfileId);
            var members = EchelonRuntime.ActiveMembers;
            for (int i = 0; i < members.Count; i++)
            {
                var m = members[i];
                if (m != null && ReferenceEquals(m.RescueTargetPlayer, doll.Player))
                {
                    m.HasUrgentRescueTask = false;
                    m.IsPrimaryRescuer = false;
                    m.RescueTargetPlayer = null;
                    m.ReviveChannelStartTime = -1f;
                }
            }
        }

        private void CancelPlayerReviveChannel(bool silent)
        {
            if (activePlayerReviveTarget != null)
            {
                var d = activePlayerReviveTarget;
                activePlayerReviveTarget = null;
                playerReviveStartTime = -1f;
                playerReviveRequiredDuration = PlayerReviveChannelSeconds;
                var gw = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null;
                if (d.CurrentReviverProfileId == gw?.MainPlayer?.ProfileId)
                {
                    d.CurrentReviverProfileId = "";
                    d.ReviveChannelStartTime = -1f;
                }
                if (!silent && d.IsAlive && d.IsDowned)
                    EchelonRaidManager.NotificationManagerClass_Notify((ExiliumLanguage.Active ? $"Revive interrupted: {d.Nickname}" : $"【施救中断】无法继续救援 {d.Nickname}"));
                nextArbitrationTime = 0f;
            }
        }

        // ===================== PER-FRAME TICK & GLOBAL RESCUE ARBITRATION =====================
        internal void Tick(Player mainPlayer)
        {
            if (mainPlayer == null) return;
            float now = Time.time;

            // 1. Tick Player -> Doll [F] channel if active
            if (activePlayerReviveTarget != null)
            {
                var tDoll = activePlayerReviveTarget;
                if (!CanPlayerReviveDoll(mainPlayer, tDoll) || mainPlayer.Physical?.Sprinting == true)
                    CancelPlayerReviveChannel(silent: EchelonRuntime.IsCommanderDowned);
                else if (now - playerReviveStartTime >= (playerReviveRequiredDuration > 0.1f ? playerReviveRequiredDuration : PlayerReviveChannelSeconds))
                    CompleteRevive(tDoll.Player, mainPlayer);
            }

            // 1b. Restore previously-hostile BotsGroup aggro onto revived Commander after brief post-revive grace
            if (commanderReAggroAt > 0f && now >= commanderReAggroAt)
            {
                commanderReAggroAt = -1f;
                RestorePurgedCommanderHostility(mainPlayer);
            }

            // 2. Tick Downed Dolls bleedout & post-revive re-aggro
            var members = EchelonRuntime.ActiveMembers;
            for (int i = 0; i < members.Count; i++)
            {
                var m = members[i];
                if (m == null || !m.IsAlive) continue;

                if (m.ReAggroHostilesAt > 0f && now >= m.ReAggroHostilesAt)
                {
                    m.ReAggroHostilesAt = -1f;
                    if (!m.IsDowned && m.Player != null)
                        manager.ReRegisterRevivedDollHostility(m.Player, mainPlayer);
                }

                if (m.IsDowned && !m.AllowGenuineDeath)
                {
                    EchelonRuntime.EnforceDownedDollImmobilization(m);
                    if (now >= m.BleedoutExpireTime)
                    {
                        // Grant strictly bounded grace ONLY while an active, contact-valid revive channel is underway.
                        if (!HasValidActiveReviveGrace(m.ProfileId, now))
                        {
                            activeRescueAssignments.Remove(m.ProfileId);
                            m.IsDowned = false;
                            m.AllowGenuineDeath = true;
                            m.CurrentReviverProfileId = "";
                            m.ReviveChannelStartTime = -1f;
                            EchelonRaidManager.NotificationManagerClass_Notify((ExiliumLanguage.Active ? $"{m.Nickname} bled out." : $"【艾莫号通讯】{m.Nickname} 重伤失能退出战斗！"));
                            try { m.Player?.ActiveHealthController?.Kill(EDamageType.HeavyBleeding); } catch { }
                        }
                    }
                }
            }

            // 2b. Bridge external KeepMeAlive downed transitions into instant Echelon AI rescue & Ghost De-Aggro!
            if (hasExternalKeepMeAlive)
            {
                bool kmaDownedNow = mainPlayer.HealthController != null &&
                                    mainPlayer.HealthController.IsAlive &&
                                    IsKeepMeAlivePlayerDowned(mainPlayer);
                if (kmaDownedNow && !wasExternalKmaDowned)
                {
                    wasExternalKmaDowned = true;
                    kmaTeamAuthSentForCurrentDown = false;
                    CancelPlayerReviveChannel(silent: true);
                    PurgeHostileAggroAgainst(mainPlayer);
                    nextArbitrationTime = 0f;

                    EchelonMemberState nearest = null;
                    float bestSq = float.MaxValue;
                    for (int i = 0; i < members.Count; i++)
                    {
                        var r = members[i];
                        if (r == null || !r.IsAlive || r.IsDowned || r.Player == null) continue;
                        float sq = (r.Player.Position - mainPlayer.Position).sqrMagnitude;
                        if (sq < bestSq) { bestSq = sq; nearest = r; }
                    }
                    if (nearest != null)
                    {
                        EchelonRaidManager.NotificationManagerClass_Notify(
                            (ExiliumLanguage.Active ? "Commander down! Squad assessing rescue options." : "【心智危急】指挥官重伤倒地！小队正在评估救援位置。"));
                        if (bestSq > 12.25f)
                            manager.Owner?.Audio?.PlayStandardTrigger(nearest.Player, EPhraseTrigger.OnFriendlyDown, urgent: true);
                    }
                }
                else if (!kmaDownedNow && wasExternalKmaDowned)
                {
                    wasExternalKmaDowned = false;
                    kmaTeamAuthSentForCurrentDown = false;
                    if (!string.IsNullOrEmpty(mainPlayer.ProfileId))
                        activeRescueAssignments.Remove(mainPlayer.ProfileId);
                    commanderReAggroAt = now + 2.2f;
                    EchelonRuntime.CommanderCurrentReviverName = "";
                    EchelonRuntime.CommanderReviveProgress01 = 0f;
                    nextArbitrationTime = 0f;
                }
            }

            // 3. Tick Native Commander Downed posture, bleedout, wipe check & [Backspace] give-up
            if (EchelonRuntime.IsCommanderDowned && !EchelonRuntime.AllowCommanderGenuineDeath)
            {
                TickNativeCommanderDowned(mainPlayer, now);
            }

            // 4. Global Priority-99 AI Rescue Arbitration every 0.20s
            if (now >= nextArbitrationTime)
            {
                nextArbitrationTime = now + 0.20f;
                ArbitrateAiRescueTasks(mainPlayer, now);
            }
        }

        private void TickNativeCommanderDowned(Player mainPlayer, float now)
        {
            try
            {
                mainPlayer.EnableSprint(false);
                if (mainPlayer.MovementContext != null)
                {
                    if (!mainPlayer.MovementContext.IsInPronePose && mainPlayer.MovementContext.CanProne)
                        mainPlayer.MovementContext.IsInPronePose = true;
                    else if (!mainPlayer.MovementContext.IsInPronePose)
                        mainPlayer.MovementContext.SetPoseLevel(0f, true);
                }
                if (mainPlayer.HandsController is Player.FirearmController fc)
                    fc.SetTriggerPressed(false);
            }
            catch { }

            if (!WardrobeUI.IsBlockingInput() && Input.GetKey(KeyCode.Backspace))
            {
                backspaceHoldSeconds += Time.unscaledDeltaTime;
                if (backspaceHoldSeconds >= 1.8f)
                {
                    ForceCommanderGenuineDeath(mainPlayer);
                    return;
                }
            }
            else
            {
                backspaceHoldSeconds = 0f;
            }

            if (now >= EchelonRuntime.CommanderBleedoutExpireTime &&
                !HasValidActiveReviveGrace(mainPlayer.ProfileId, now))
            {
                if (!string.IsNullOrEmpty(mainPlayer.ProfileId))
                    activeRescueAssignments.Remove(mainPlayer.ProfileId);
                ForceCommanderGenuineDeath(mainPlayer);
                return;
            }

            if (!EchelonRuntime.HasAnyStandingRescuer())
            {
                if (commanderWipeDeathAt < 0f)
                {
                    commanderWipeDeathAt = now + 1.8f;
                    EchelonRaidManager.NotificationManagerClass_Notify((ExiliumLanguage.Active ? "Squad down. No rescuers left." : "【艾莫号通讯】全小队失能，紧急救援中断！"));
                }
                else if (now >= commanderWipeDeathAt)
                {
                    ForceCommanderGenuineDeath(mainPlayer);
                }
            }
            else
            {
                commanderWipeDeathAt = -1f;
            }
        }

        private static void ForceCommanderGenuineDeath(Player mainPlayer)
        {
            EchelonRuntime.IsCommanderDowned = false;
            EchelonRuntime.AllowCommanderGenuineDeath = true;
            try { mainPlayer?.ActiveHealthController?.Kill(EDamageType.HeavyBleeding); } catch { }
        }

        internal static bool HasValidReviveContact(Vector3 rescuerPos, Vector3 patientPos, float maxDistance = 2.35f)
        {
            if (Vector3.Distance(rescuerPos, patientPos) > maxDistance) return false;
            if (Mathf.Abs(rescuerPos.y - patientPos.y) > 1.6f) return false;
            Vector3 patientChest = patientPos + Vector3.up * 0.50f;
            // Rescue requires physical access. Transparent glass can still block both reach heights.
            return !Physics.Linecast(rescuerPos + Vector3.up * 0.95f, patientChest, EchelonTacticalSight.SolidMask, QueryTriggerInteraction.Ignore) ||
                   !Physics.Linecast(rescuerPos + Vector3.up * 1.35f, patientChest, EchelonTacticalSight.SolidMask, QueryTriggerInteraction.Ignore);
        }

        private bool HasValidActiveReviveGrace(string patientProfileId, float now)
        {
            if (string.IsNullOrEmpty(patientProfileId)) return false;
            if (activePlayerReviveTarget != null &&
                string.Equals(activePlayerReviveTarget.ProfileId, patientProfileId, StringComparison.Ordinal) &&
                playerReviveStartTime > 0f &&
                (now - playerReviveStartTime) <= (playerReviveRequiredDuration > 0.1f ? playerReviveRequiredDuration : PlayerReviveChannelSeconds) + 1.5f)
            {
                return true;
            }

            if (!activeRescueAssignments.TryGetValue(patientProfileId, out var a) || a == null)
                return false;
            if (!CanRescue(a.Rescuer) || !IsCurrentPatient(a.PatientPlayer, a.PatientDoll) ||
                a.ChannelStartTime < 0f || (now - a.LastValidContactAt) > 0.65f)
            {
                return false;
            }

            if (a.BleedoutGraceUntil < 0f)
            {
                float req = a.RequiredDuration > 0f ? a.RequiredDuration : AiReviveDollSeconds;
                float remaining = Mathf.Max(0f, req - (now - a.ChannelStartTime));
                a.BleedoutGraceUntil = now + Mathf.Min(remaining + 1.5f, 8.0f);
            }
            return now < a.BleedoutGraceUntil;
        }

        private void ArbitrateAiRescueTasks(Player mainPlayer, float now)
        {
            var members = EchelonRuntime.ActiveMembers;
            if (members.Count == 0) return;

            bool cmdNeedRescue = (EchelonRuntime.IsCommanderDowned || IsKeepMeAlivePlayerDowned(mainPlayer)) &&
                                 IsCurrentPatient(mainPlayer, null);
            bool needed = cmdNeedRescue || activeRescueAssignments.Count != 0;
            for (int i = 0; !needed && i < members.Count; i++)
                needed = members[i]?.IsDowned == true || members[i]?.HasUrgentRescueTask == true;
            if (!needed)
            {
                EchelonRuntime.CommanderCurrentReviverName = "";
                EchelonRuntime.CommanderReviveProgress01 = 0f;
                return;
            }
            AssessRescueArea(mainPlayer, cmdNeedRescue, now);
            if (cmdNeedRescue && mainPlayer != null && mainPlayer.HealthController != null && mainPlayer.HealthController.IsAlive)
            {
                string cmdId = mainPlayer.ProfileId ?? "";
                RescueAssignment existingCmd = null;
                activeRescueAssignments.TryGetValue(cmdId, out existingCmd);
                if (existingCmd != null && !ReferenceEquals(existingCmd.PatientPlayer, mainPlayer))
                {
                    CancelAiRescue(existingCmd);
                    existingCmd = null;
                }
                foreach (var assignment in activeRescueAssignments.Values)
                    if (assignment.PatientDoll != null) CancelAiRescue(assignment);
                activeRescueAssignments.Clear();

                EchelonMemberState best = null;
                if (existingCmd != null && SafeRank(existingCmd.Rescuer, mainPlayer, 0) >= 0 &&
                    existingCmd.ChannelStartTime > 0f &&
                    (now - existingCmd.LastValidContactAt) <= 0.65f)
                {
                    best = existingCmd.Rescuer;
                }
                else
                {
                    best = PickRescuer(mainPlayer, null);
                }
                if (existingCmd != null && !ReferenceEquals(existingCmd.Rescuer, best))
                    CancelAiRescue(existingCmd);

                if (best != null && !string.IsNullOrEmpty(cmdId))
                {
                    if (existingCmd != null && ReferenceEquals(existingCmd.Rescuer, best))
                    {
                        existingCmd.PatientPlayer = mainPlayer;
                        activeRescueAssignments[cmdId] = existingCmd;
                    }
                    else
                    {
                        activeRescueAssignments[cmdId] = new RescueAssignment
                        {
                            PatientProfileId = cmdId,
                            PatientPlayer = mainPlayer,
                            PatientDoll = null,
                            Rescuer = best
                        };
                    }
                }

                EchelonRuntime.CommanderCurrentReviverName = best != null ? best.Nickname : "";
                if (best == null)
                    EchelonRuntime.CommanderReviveProgress01 = 0f;

                for (int i = 0; i < members.Count; i++)
                {
                    var m = members[i];
                    if (m == null || !m.IsAlive || m.IsDowned || m.Player == null)
                    {
                        if (m != null)
                        {
                            m.HasUrgentRescueTask = false;
                            m.IsPrimaryRescuer = false;
                            m.RescueTargetPlayer = null;
                            if (m.IsDowned && !ReferenceEquals(activePlayerReviveTarget, m))
                            {
                                m.CurrentReviverProfileId = "";
                                m.ReviveChannelStartTime = -1f;
                            }
                        }
                        continue;
                    }

                    if (ReferenceEquals(m, best))
                    {
                        if (!m.IsPrimaryRescuer || !ReferenceEquals(m.RescueTargetPlayer, mainPlayer))
                        {
                            m.RescueLastProgressPos = m.Player.Position;
                            m.RescueStuckSince = now;
                            m.ReviveChannelStartTime = -1f;
                        }
                        m.HasUrgentRescueTask = true;
                        if (m.Lock == EchelonLock.SniperOverwatch) m.WaypointAnchorReached = false;
                        m.IsPrimaryRescuer = true;
                        m.RescueTargetPlayer = mainPlayer;
                    }
                    else
                    {
                        m.HasUrgentRescueTask = false;
                        m.IsPrimaryRescuer = false;
                        m.RescueTargetPlayer = null;
                        m.ReviveChannelStartTime = -1f;
                        // CoverGuard: pull within 7.5m of downed Commander, then let SAIN fight & suppress enemies!
                        float d = Vector3.Distance(m.Player.Position, mainPlayer.Position);
                        if (d > 7.5f && !combat)
                            m.UrgentRegroupUntil = Mathf.Max(m.UrgentRegroupUntil, now + 1.4f);
                    }
                }
                return;
            }

            if (mainPlayer != null && !string.IsNullOrEmpty(mainPlayer.ProfileId))
                activeRescueAssignments.Remove(mainPlayer.ProfileId);
            EchelonRuntime.CommanderCurrentReviverName = "";
            EchelonRuntime.CommanderReviveProgress01 = 0f;

            // Priority 2: Parallel Doll-to-Doll rescue when Commander is standing.
            // Even an active channel must yield if the patient or rescuer comes under fire.
            var staleKeys = new List<string>();
            var occupiedRescuers = new HashSet<EchelonMemberState>();
            foreach (var kv in activeRescueAssignments)
            {
                var a = kv.Value;
                bool patientOk = a?.PatientDoll != null &&
                                 IsCurrentPatient(a.PatientPlayer, a.PatientDoll) &&
                                 !ReferenceEquals(activePlayerReviveTarget, a.PatientDoll);
                bool rescuerOk = CanRescue(a?.Rescuer) && !ReferenceEquals(a.Rescuer, a.PatientDoll);
                if (!patientOk || !rescuerOk)
                {
                    staleKeys.Add(kv.Key);
                    continue;
                }
                if (SafeRank(a.Rescuer, a.PatientPlayer, occupiedRescuers.Count) < 0)
                {
                    CancelAiRescue(a);
                    staleKeys.Add(kv.Key);
                    continue;
                }
                occupiedRescuers.Add(a.Rescuer);
            }
            for (int i = 0; i < staleKeys.Count; i++)
                activeRescueAssignments.Remove(staleKeys[i]);

            // 2) Collect remaining unassigned downed Dolls sorted by urgency (shortest remaining bleedout first).
            var unassignedPatients = new List<EchelonMemberState>();
            for (int i = 0; i < members.Count; i++)
            {
                var m = members[i];
                if (m == null || !m.IsDowned || !IsCurrentPatient(m.Player, m)) continue;
                if (ReferenceEquals(activePlayerReviveTarget, m)) continue;
                if (activeRescueAssignments.ContainsKey(m.ProfileId)) continue;
                unassignedPatients.Add(m);
            }
            unassignedPatients.Sort((a, b) => a.BleedoutExpireTime.CompareTo(b.BleedoutExpireTime));

            // 3) Reserve each rescuer once. Distance breaks ties within a role.
            for (int pIdx = 0; pIdx < unassignedPatients.Count; pIdx++)
            {
                var patientDoll = unassignedPatients[pIdx];
                var bestRescuer = PickRescuer(patientDoll.Player, occupiedRescuers);
                if (bestRescuer != null)
                {
                    Rendering.Plugin.Log?.LogInfo($"[Echelon/Rescue] patient={patientDoll.Seat} rescuer={bestRescuer.Seat} role={EchelonRuntime.RoleOf(bestRescuer)} lock={bestRescuer.Lock}");
                    occupiedRescuers.Add(bestRescuer);
                    activeRescueAssignments[patientDoll.ProfileId] = new RescueAssignment
                    {
                        PatientProfileId = patientDoll.ProfileId,
                        PatientPlayer = patientDoll.Player,
                        PatientDoll = patientDoll,
                        Rescuer = bestRescuer
                    };
                }
            }

            // 4) Sync member mirror fields cleanly (no stale CurrentReviverProfileId or orphaned tasks).
            var assignmentByRescuer = new Dictionary<EchelonMemberState, RescueAssignment>();
            foreach (var kv in activeRescueAssignments)
            {
                if (kv.Value?.Rescuer != null)
                    assignmentByRescuer[kv.Value.Rescuer] = kv.Value;
            }

            for (int i = 0; i < members.Count; i++)
            {
                var m = members[i];
                if (m == null) continue;
                if (m.IsDowned)
                {
                    m.HasUrgentRescueTask = false;
                    m.IsPrimaryRescuer = false;
                    m.RescueTargetPlayer = null;
                    if (!ReferenceEquals(activePlayerReviveTarget, m))
                    {
                        if (activeRescueAssignments.TryGetValue(m.ProfileId, out var a) && a?.Rescuer != null)
                        {
                            m.CurrentReviverProfileId = a.Rescuer.ProfileId;
                            m.ReviveChannelStartTime = a.ChannelStartTime;
                        }
                        else
                        {
                            m.CurrentReviverProfileId = "";
                            m.ReviveChannelStartTime = -1f;
                        }
                    }
                    continue;
                }

                if (assignmentByRescuer.TryGetValue(m, out var assigned) && assigned.PatientPlayer != null)
                {
                    if (!m.IsPrimaryRescuer || !ReferenceEquals(m.RescueTargetPlayer, assigned.PatientPlayer))
                    {
                        m.RescueLastProgressPos = m.Player != null ? m.Player.Position : Vector3.zero;
                        m.RescueStuckSince = now;
                        m.ReviveChannelStartTime = assigned.ChannelStartTime;
                    }
                    m.HasUrgentRescueTask = true;
                    if (m.Lock == EchelonLock.SniperOverwatch) m.WaypointAnchorReached = false;
                    m.IsPrimaryRescuer = true;
                    m.RescueTargetPlayer = assigned.PatientPlayer;
                }
                else
                {
                    m.HasUrgentRescueTask = false;
                    m.IsPrimaryRescuer = false;
                    m.RescueTargetPlayer = null;
                    m.ReviveChannelStartTime = -1f;
                }
            }
        }

        private static bool CanRescue(EchelonMemberState m) =>
            m != null && !m.IsDowned && !m.AllowGenuineDeath && !m.IsBagOpenByCommander &&
            InCurrentSquad(m) && m.IsAlive && m.BotOwner != null && m.BotOwner.BotState == EBotState.Active;

        internal static void NoteIncomingFire(IPlayer attacker)
        {
            if (activeInstance == null) return;
            // Keep the last reported firing position, never follow an unseen enemy through a wall.
            activeInstance.lastIncomingFrom = attacker.Position;
            activeInstance.lastIncomingAt = Time.time;
        }

        private static bool UnderPressure(EchelonMemberState m) =>
            m.BotOwner.Memory?.IsUnderFire == true || Time.time - m.LastHostileHitAt < 2f;

        // Run on the existing 0.2 s arbitration tick only when there is a casualty.
        private void AssessRescueArea(Player commander, bool commanderDown, float now)
        {
            assessedAt = now;
            visibleHostiles.Clear();
            threats.Clear();
            exposedPatients.Clear();
            standing = 0;
            combat = now - EchelonRuntime.LastSquadHitTime < 3f;
            var members = EchelonRuntime.ActiveMembers;
            for (int i = 0; i < members.Count; i++)
            {
                var m = members[i];
                if (!CanRescue(m)) continue;
                standing++;
                float visible = float.PositiveInfinity, shootable = float.PositiveInfinity;
                void Observe(EnemyInfo enemy, bool sain = false)
                {
                    if (enemy == null || (!sain && !enemy.IsVisible) || enemy.Person?.HealthController?.IsAlive != true ||
                        EchelonRuntime.IsForbiddenNeutralTarget(enemy.Person)) return;
                    Vector3 pos = enemy.Person.Position;
                    visibleHostiles[enemy.Person.ProfileId] = pos;
                    float distance = Vector3.Distance(m.Player.Position, pos);
                    visible = Mathf.Min(visible, distance);
                    if (enemy.CanShoot || sain) shootable = Mathf.Min(shootable, distance);
                }
                Observe(m.BotOwner.Memory?.GoalEnemy);
                var infos = m.BotOwner.EnemiesController?.EnemyInfos;
                if (infos != null)
                    foreach (var pair in infos) Observe(pair.Value);
                // Read-only SAIN query. The close-contact helper also changes the current target.
                Observe(EchelonRuntime.SainTryFindVisibleInZone?.Invoke(m, m.Player.Position, 0f, 35f), true);
                threats[m] = (visible, shootable);
                combat |= UnderPressure(m) || visible < float.PositiveInfinity;
            }

            void CheckPatient(Player patient)
            {
                if (patient == null) return;
                bool exposed = now - lastIncomingAt < 3f && Exposed(patient, lastIncomingFrom);
                if (!exposed)
                    foreach (var position in visibleHostiles.Values)
                        if (Exposed(patient, position)) { exposed = true; break; }
                if (!exposed) return;
                exposedPatients.Add(patient);
                combat = true;
            }
            if (commanderDown) CheckPatient(commander);
            else for (int i = 0; i < members.Count; i++)
            {
                var patient = members[i];
                if (patient != null && patient.IsAlive && patient.IsDowned && !ReferenceEquals(patient, activePlayerReviveTarget))
                    CheckPatient(patient.Player);
            }
            if (exposedPatients.Count > 0 && now >= nextDeferLog)
            {
                nextDeferLog = now + 3f;
                Rendering.Plugin.Log?.LogInfo($"[Echelon/Rescue] defer exposed={exposedPatients.Count} contacts={visibleHostiles.Count} standing={standing}");
            }
        }

        // Check the height of someone kneeling over the casualty, not the prone patient's hitbox.
        private static bool Exposed(Player patient, Vector3 from) =>
            EchelonTacticalSight.Clear(from + Vector3.up * 1.5f, patient.Position + Vector3.up);

        private int SafeRank(EchelonMemberState m, Player patient, int assigned)
        {
            if (!CanRescue(m) || !threats.TryGetValue(m, out var seen) || Time.time < m.RescueRetryAt ||
                Time.time - m.LastRescueSmokeAt < 3f) return -1;
            return EchelonOrders.RescuePriority(EchelonRuntime.RoleOf(m), m.Lock, UnderPressure(m),
                seen.visible, seen.shootable, exposedPatients.Contains(patient), combat, standing, assigned);
        }

        private void CancelAiRescue(RescueAssignment a)
        {
            var m = a.Rescuer;
            if (a.PatientDoll == null)
            {
                EchelonRuntime.CommanderReviveProgress01 = 0f;
                EchelonRuntime.CommanderCurrentReviverName = "";
                kmaTeamAuthSentForCurrentDown = false;
            }
            else if (!ReferenceEquals(activePlayerReviveTarget, a.PatientDoll))
            {
                a.PatientDoll.CurrentReviverProfileId = "";
                a.PatientDoll.ReviveChannelStartTime = -1f;
            }
            if (m == null) return;
            Rendering.Plugin.Log?.LogInfo($"[Echelon/Rescue] abort seat={m.Seat} channel={a.ChannelStartTime >= 0} exposed={exposedPatients.Contains(a.PatientPlayer)} pressure={CanRescue(m) && UnderPressure(m)}");
            m.RescueRetryAt = Time.time + 1f;
            m.HasUrgentRescueTask = m.IsPrimaryRescuer = false;
            m.RescueTargetPlayer = null;
            m.ReviveChannelStartTime = -1f;
            m.NextMoveCommandTime = 0f;
            if (!CanRescue(m)) return;
            m.BotOwner.Sprint(false, false);
            m.BotOwner.Mover?.Stop();
        }

        private EchelonMemberState PickRescuer(Player patient, HashSet<EchelonMemberState> occupied)
        {
            var members = EchelonRuntime.ActiveMembers;
            if (exposedPatients.Contains(patient))
            {
                // A medic may throw from safety. Throwing smoke alone does not authorize a rush.
                if (standing > 1 && Time.time >= nextSmokeCheck && (occupied == null || occupied.Count == 0))
                {
                    nextSmokeCheck = Time.time + 0.5f;
                    for (int i = 0; i < members.Count; i++)
                    {
                        var medic = members[i];
                        if (!CanRescue(medic) || EchelonRuntime.RoleOf(medic) != EchelonRole.Medic ||
                            UnderPressure(medic) || !threats.TryGetValue(medic, out var seen) || seen.visible <= 15f ||
                            EchelonRuntime.IsMemberBusyWithGrenade(medic)) continue;
                        if (!EchelonRuntime.TryMedicSmokeCoverBeforeRevive(medic, patient)) continue;
                        nextSmokeCheck = Time.time + 4f;
                        break;
                    }
                }
                return null;
            }
            EchelonMemberState best = null;
            int bestRank = int.MaxValue;
            float bestSq = float.MaxValue;
            for (int i = 0; i < members.Count; i++)
            {
                var m = members[i];
                if (!CanRescue(m) || ReferenceEquals(m.Player, patient) || occupied?.Contains(m) == true) continue;
                int rank = SafeRank(m, patient, occupied?.Count ?? 0);
                if (rank < 0 || rank > bestRank) continue;
                float sq = (m.Player.Position - patient.Position).sqrMagnitude;
                if (rank == bestRank && sq >= bestSq) continue;
                best = m;
                bestRank = rank;
                bestSq = sq;
            }
            return best;
        }

        // ===================== PRIORITY-99 AI RESCUE EXECUTION (BIGBRAIN & FALLBACK) =====================
        private void ExecuteRescueLogic(EchelonMemberState rescuer)
        {
            if (rescuer == null || !rescuer.IsAlive || rescuer.IsDowned || rescuer.BotOwner == null || rescuer.Player == null)
                return;

            var patient = rescuer.RescueTargetPlayer;
            if (patient == null || patient.HealthController == null || !patient.HealthController.IsAlive)
            {
                rescuer.HasUrgentRescueTask = false;
                rescuer.IsPrimaryRescuer = false;
                rescuer.RescueTargetPlayer = null;
                rescuer.ReviveChannelStartTime = -1f;
                return;
            }

            var bot = rescuer.BotOwner;
            float now = Time.time;
            Vector3 botPos = rescuer.Player.Position;
            Vector3 patPos = patient.Position;
            float dist = Vector3.Distance(botPos, patPos);
            bool savingCommander = patient.IsYourPlayer;
            string patId = patient.ProfileId ?? "";
            if (!activeRescueAssignments.TryGetValue(patId, out var assignment) ||
                !ReferenceEquals(assignment.Rescuer, rescuer))
            {
                rescuer.HasUrgentRescueTask = rescuer.IsPrimaryRescuer = false;
                rescuer.RescueTargetPlayer = null;
                rescuer.ReviveChannelStartTime = -1f;
                return;
            }

            // Hits and new close contacts can arrive between arbitration and the last revive frame.
            var goal = bot.Memory?.GoalEnemy;
            bool newContact = goal != null && goal.IsVisible && goal.Person?.HealthController?.IsAlive == true &&
                EchelonOrders.RescueThreat(goal.Distance, goal.CanShoot ? goal.Distance : float.PositiveInfinity) &&
                !EchelonRuntime.IsForbiddenNeutralTarget(goal.Person);
            if (!CanRescue(rescuer) || !ReferenceEquals(assignment.PatientPlayer, patient) ||
                !IsCurrentPatient(patient, assignment.PatientDoll) ||
                !ReferenceEquals(rescuer.Commander, assignment.PatientDoll?.Commander ?? patient) ||
                UnderPressure(rescuer) || newContact ||
                (lastIncomingAt >= assessedAt && Exposed(patient, lastIncomingFrom)))
            {
                activeRescueAssignments.Remove(patId);
                CancelAiRescue(assignment);
                return;
            }
            EchelonRuntime.EnsureEchelonMovementAuthority(bot);
            if (HasValidReviveContact(botPos, patPos))
            {
                try
                {
                    bot.ShootData?.EndShoot();
                    bot.Sprint(false);
                    bot.Mover?.Stop();
                    bot.SetPose(0f);
                    bot.Steering?.LookToPoint(patPos + Vector3.up * 0.35f);
                }
                catch { }

                if (assignment.ChannelStartTime < 0f)
                {
                    float lockedDur = savingCommander ? AiReviveCommanderSeconds : AiReviveDollSeconds;
                    if (EchelonRuntime.HasMedicReviveBonus?.Invoke(rescuer) == true) lockedDur *= 0.75f;
                    float keyMult = EchelonRuntime.ReviveDurationMultiplier?.Invoke(rescuer) ?? 1f;
                    lockedDur *= Mathf.Clamp(keyMult, 0.25f, 1.5f);
                    assignment.RequiredDuration = lockedDur;
                    assignment.ChannelStartTime = now;
                    assignment.BleedoutGraceUntil = -1f;
                    rescuer.ReviveChannelStartTime = now;
                    if (assignment.PatientDoll != null)
                    {
                        assignment.PatientDoll.CurrentReviverProfileId = rescuer.ProfileId;
                        assignment.PatientDoll.ReviveChannelStartTime = now;
                    }
                    if (savingCommander && hasExternalKeepMeAlive)
                        AuthorizeKeepMeAliveTeamRevive(patient, rescuer.Player);
                }
                assignment.LastValidContactAt = now;
                float reqDur = assignment.RequiredDuration > 0f ? assignment.RequiredDuration : (savingCommander ? AiReviveCommanderSeconds : AiReviveDollSeconds);
                float elapsed = now - assignment.ChannelStartTime;
                if (savingCommander)
                    EchelonRuntime.CommanderReviveProgress01 = Mathf.Clamp01(elapsed / reqDur);

                if (elapsed >= reqDur)
                    CompleteRevive(patient, rescuer.Player);
                return;
            }

            // Moving toward downed patient (allow brief 0.65s contact flicker before cancelling an active channel)
            bool shouldResetChannel = assignment.ChannelStartTime < 0f ||
                                      dist > 2.85f ||
                                      (now - assignment.LastValidContactAt) > 0.65f;
            if (shouldResetChannel)
            {
                assignment.ChannelStartTime = -1f;
                assignment.BleedoutGraceUntil = -1f;
                if (assignment.PatientDoll != null && !ReferenceEquals(activePlayerReviveTarget, assignment.PatientDoll))
                    assignment.PatientDoll.ReviveChannelStartTime = -1f;
                rescuer.ReviveChannelStartTime = -1f;
                if (savingCommander)
                {
                    EchelonRuntime.CommanderReviveProgress01 = 0f;
                    kmaTeamAuthSentForCurrentDown = false;
                }
            }

            // Track progress & execute 4.5s stuck-terrain safe warp so closed doors / ledges never strand the rescuer
            if (EchelonRuntime.IsMemberBusyWithGrenade(rescuer))
            {
                rescuer.RescueLastProgressPos = botPos;
                rescuer.RescueStuckSince = now;
                // Let the smoke throw animation complete cleanly (bounded <= 2.2s) instead of immediately sprinting
                // on the next frame, which cancels BotGrenadeController's grenade release!
                var gren = bot.WeaponManager?.Grenades;
                bool throwingAnimActive = (gren != null && (gren.ThrowindNow || gren.ReadyToThrow)) ||
                                          rescuer.Player.HandsController is Player.BaseGrenadeHandsController;
                if (throwingAnimActive && (now - rescuer.LastRescueSmokeAt) <= 2.2f)
                {
                    try
                    {
                        bot.Sprint(false, false);
                        bot.Mover?.Stop();
                    }
                    catch { }
                    return;
                }
            }
            else if ((botPos - rescuer.RescueLastProgressPos).sqrMagnitude > 0.85f)
            {
                rescuer.RescueLastProgressPos = botPos;
                rescuer.RescueStuckSince = now;
            }
            else if (!combat && rescuer.RescueStuckSince > 0f && now - rescuer.RescueStuckSince >= 4.5f && now - rescuer.LastTeleportTime >= 4.0f)
            {
                Vector3 patFwd = patient.LookDirection.sqrMagnitude > 0.01f ? patient.LookDirection : Vector3.forward;
                Vector3 safeWarpPos = EchelonRuntime.FindReachableTacticalNavPoint(patPos, patFwd, 180f, 1.10f, 2.2f);
                try
                {
                    EchelonRuntime.EnsureEchelonMovementAuthority(bot, forceResync: false, resetSainDecisions: true, dropSainAds: true);
                    if (bot.Mover != null && bot.Mover.Pause) bot.Mover.Pause = false;
                    bot.Mover?.Stop();
                    bot.Mover?.Teleport(safeWarpPos);
                    try { rescuer.Player.Teleport(safeWarpPos, false); } catch { }
                    EchelonRuntime.ResyncBotMoverFromSain(bot);
                    rescuer.LastTeleportTime = now;
                    rescuer.RescueLastProgressPos = safeWarpPos;
                    rescuer.RescueStuckSince = now;
                    return;
                }
                catch { }
            }

            try
            {
                bot.DoorOpener?.UpdateDoorInteractionStatus();

                if (now >= rescuer.NextMoveCommandTime)
                {
                    rescuer.NextMoveCommandTime = now + 0.30f;
                    EchelonRuntime.IssueReliableBotMove(bot, patPos, false, true, 1f, 1f);
                }
            }
            catch { }
        }

        // ===================== TACTICAL HUD OVERLAY =====================
        private void EnsureGuiResources()
        {
            if (barBgTex == null)
            {
                barBgTex = MakeSolidTex(new Color(0.07f, 0.09f, 0.11f, 0.88f));
                barFillAmberTex = MakeSolidTex(new Color(0.95f, 0.68f, 0.22f, 0.95f));
                barFillCrimsonTex = MakeSolidTex(new Color(0.88f, 0.24f, 0.24f, 0.95f));
            }
            if (bannerTitleStyle == null)
            {
                bannerTitleStyle = new GUIStyle(GUI.skin.label)
                {
                    alignment = TextAnchor.MiddleCenter,
                    fontSize = 16,
                    fontStyle = FontStyle.Bold,
                    richText = true
                };
                bannerTitleStyle.normal.textColor = new Color(0.96f, 0.97f, 0.98f, 1f);
            }
            if (bannerSubStyle == null)
            {
                bannerSubStyle = new GUIStyle(GUI.skin.label)
                {
                    alignment = TextAnchor.MiddleCenter,
                    fontSize = 13,
                    richText = true
                };
                bannerSubStyle.normal.textColor = new Color(0.80f, 0.85f, 0.90f, 0.95f);
            }
        }

        private static Texture2D MakeSolidTex(Color c)
        {
            var t = new Texture2D(1, 1, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
            t.SetPixel(0, 0, c);
            t.Apply();
            return t;
        }

        internal void DrawOnGui()
        {
            if (Event.current == null || Event.current.type != EventType.Repaint) return;
            var gw = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null;
            var main = gw?.MainPlayer;
            if (main == null) return;

            bool nativeCmdDowned = EchelonRuntime.IsCommanderDowned && !EchelonRuntime.AllowCommanderGenuineDeath;
            float kmaBleedRem = 0f;
            bool kmaCmdDowned = !nativeCmdDowned &&
                                hasExternalKeepMeAlive &&
                                EchelonRuntime.ActiveMembers.Count > 0 &&
                                main.HealthController != null &&
                                main.HealthController.IsAlive &&
                                IsKeepMeAlivePlayerDowned(main, out kmaBleedRem);
            bool showCmdDowned = nativeCmdDowned || kmaCmdDowned;
            bool showPlayerRevive = activePlayerReviveTarget != null && activePlayerReviveTarget.IsDowned;
            if (!showCmdDowned && !showPlayerRevive)
                return;

            EnsureGuiResources();
            float sw = Screen.width;
            float sh = Screen.height;
            float w = Mathf.Clamp(sw * 0.38f, 480f, 680f);
            float h = 68f;
            float x = (sw - w) * 0.5f;
            float y = sh * 0.14f;

            GUI.DrawTexture(new Rect(x, y, w, h), barBgTex);

            if (showCmdDowned)
            {
                float rem = nativeCmdDowned
                    ? Mathf.Max(0f, EchelonRuntime.CommanderBleedoutExpireTime - Time.time)
                    : kmaBleedRem;
                string revName = EchelonRuntime.CommanderCurrentReviverName;
                float prog = EchelonRuntime.CommanderReviveProgress01;

                string statusPart;
                if (!string.IsNullOrEmpty(revName))
                {
                    float dist = 0f;
                    var members = EchelonRuntime.ActiveMembers;
                    for (int i = 0; i < members.Count; i++)
                    {
                        if (members[i]?.Nickname == revName && members[i].Player != null)
                        {
                            dist = Vector3.Distance(main.Position, members[i].Player.Position);
                            break;
                        }
                    }
                    statusPart = prog > 0.01f
                        ? (ExiliumLanguage.Active ? $"<color=#7CE8FF>{revName}</color> reviving you ({Mathf.RoundToInt(prog * 100f)}%)" : $"<color=#7CE8FF>{revName}</color> 正在紧急包扎拉起 ({Mathf.RoundToInt(prog * 100f)}%)")
                        : (ExiliumLanguage.Active ? $"<color=#7CE8FF>{revName}</color> approaching ({dist:F1}m)" : $"<color=#7CE8FF>{revName}</color> 正在全速突进施救 ({dist:F1}m)");
                }
                else
                {
                    statusPart = EchelonRuntime.HasAnyStandingRescuer()
                        ? (ExiliumLanguage.Active ? "<color=#FFC875>Waiting for a safe opening</color>" : "<color=#FFC875>等待安全施救时机</color>")
                        : (ExiliumLanguage.Active ? "<color=#FF6B6B>No rescuers left</color>" : "<color=#FF6B6B>全小队失能 · 救援中断</color>");
                }

                GUI.Label(new Rect(x + 12f, y + 6f, w - 24f, 26f),
                    (ExiliumLanguage.Active ? $"<color=#FF6B6B>Downed</color>  Bleedout in {(int)rem}s   |   {statusPart}" : $"<color=#FF6B6B>【心智危急 · 等待小队救援】</color>  流血剩余 {(int)rem}s   |   {statusPart}"),
                    bannerTitleStyle);

                string giveUp = backspaceHoldSeconds > 0.05f
                    ? (ExiliumLanguage.Active ? $"Giving up... {Mathf.Clamp01(backspaceHoldSeconds / 1.8f) * 100f:F0}%" : $"正在放弃救援... {Mathf.Clamp01(backspaceHoldSeconds / 1.8f) * 100f:F0}%")
                    : (ExiliumLanguage.Active ? "Hold [Backspace] to give up" : "长按 [Backspace] 放弃救援");
                GUI.Label(new Rect(x + 12f, y + 31f, w - 24f, 20f), giveUp, bannerSubStyle);

                float fill = prog > 0.01f ? prog : Mathf.Clamp01(rem / Mathf.Max(1f, EchelonSettings.Current.CommanderBleedoutSeconds));
                GUI.DrawTexture(new Rect(x + 14f, y + h - 10f, (w - 28f) * fill, 5f), prog > 0.01f ? barFillAmberTex : barFillCrimsonTex);
            }
            else if (showPlayerRevive)
            {
                float req = playerReviveRequiredDuration > 0.1f ? playerReviveRequiredDuration : PlayerReviveChannelSeconds;
                float prog = Mathf.Clamp01((Time.time - playerReviveStartTime) / req);
                GUI.Label(new Rect(x + 12f, y + 8f, w - 24f, 26f),
                    (ExiliumLanguage.Active ? $"Reviving <color=#7CE8FF>{activePlayerReviveTarget.Nickname}</color> ... {Mathf.RoundToInt(prog * 100f)}%" : $"<color=#FFB84D>【紧急战地施救】</color>  正在拉起 <color=#7CE8FF>{activePlayerReviveTarget.Nickname}</color> ... {Mathf.RoundToInt(prog * 100f)}%"),
                    bannerTitleStyle);
                GUI.Label(new Rect(x + 12f, y + 33f, w - 24f, 20f),
                    (ExiliumLanguage.Active ? "Stay nearby. Sprinting or moving away interrupts the revive." : "保持近身完成战地急救（移动过远或冲刺将中断施救）"),
                    bannerSubStyle);
                GUI.DrawTexture(new Rect(x + 14f, y + h - 10f, (w - 28f) * prog, 5f), barFillAmberTex);
            }
        }

        // ===================== HARMONY PATCH CALLBACKS =====================
        private static void StabilizeLastStandVitals(ActiveHealthController health)
        {
            foreach (var part in VitalParts)
            {
                bool destroyed = health.IsBodyPartDestroyed(part);
                if (destroyed) health.FullRestoreBodyPart(part);
                try { health.RemoveNegativeEffects(part); } catch { }
                float hp = health.GetBodyPartHealth(part).Current;
                if (destroyed || hp < 1f) health.ChangeHealth(part, 1f - hp, default);
            }
        }

        private static bool TryDefenderLastStand(ActiveHealthController health)
        {
            var player = health.Player;
            if (EchelonRuntime.RoleTier == null || EchelonRaidManager.IsRemoteFikaClient()) return false;
            if (player.IsYourPlayer)
            {
                bool kmaDowned = activeInstance != null && activeInstance.hasExternalKeepMeAlive && activeInstance.IsKeepMeAlivePlayerDowned(player, forceFresh: true);
                if (EchelonRuntime.AllowCommanderGenuineDeath || EchelonRuntime.IsCommanderDowned || kmaDowned) return false;
                if (EchelonRuntime.CommanderLastStandUsed && Time.time < EchelonRuntime.CommanderInvulnerableUntil)
                {
                    StabilizeLastStandVitals(health);
                    return true;
                }
                if (EchelonRuntime.CommanderLastStandUsed) return false;
                bool protectedByDefender = false;
                foreach (var m in EchelonRuntime.ActiveMembers)
                    if (m.IsAlive && !m.IsDowned && EchelonRuntime.RoleOf(m) == EchelonRole.Defender && EchelonRuntime.RoleTier(m) >= 6)
                    { protectedByDefender = true; break; }
                if (!protectedByDefender) return false;
                EchelonRuntime.CommanderLastStandUsed = true;
                EchelonRuntime.CommanderInvulnerableUntil = Time.time + 1f;
                StabilizeLastStandVitals(health);
                EchelonRaidManager.NotificationManagerClass_Notify("【防卫 · 名刀司命】抵挡致死伤害！指挥官锁血 1 秒！");
                EchelonRuntime.NotifyCommanderLastStand(player);
                return true;
            }
            else
            {
                if (!EchelonRuntime.TryGetMember(player.ProfileId, out var m) || m.IsDowned || m.AllowGenuineDeath ||
                    EchelonRuntime.RoleOf(m) != EchelonRole.Defender || EchelonRuntime.RoleTier(m) < 6) return false;
                if (m.LastStandUses > 0 && Time.time < m.InvulnerableUntil)
                {
                    StabilizeLastStandVitals(health);
                    return true;
                }
                if (m.LastStandUses >= 2) return false;
                m.LastStandUses++;
                m.InvulnerableUntil = Time.time + 2f;
                StabilizeLastStandVitals(health);
                EchelonRaidManager.NotificationManagerClass_Notify($"{m.Nickname} · 名刀司命触发（锁血 2 秒，本局剩余 {2 - m.LastStandUses} 次）");
                return true;
            }
        }

        private static readonly EBodyPart[] VitalParts = { EBodyPart.Head, EBodyPart.Chest };

        private static bool OnDestroyBodyPartPrefix(ActiveHealthController __instance, EBodyPart bodyPart)
        {
            try
            {
                if (activeInstance == null || __instance?.Player == null) return true;
                if (bodyPart != EBodyPart.Head && bodyPart != EBodyPart.Chest) return true;
                if (__instance.Player.IsYourPlayer && activeInstance.hasExternalKeepMeAlive)
                    activeInstance.kmaCacheUntil = 0f;
                if (TryDefenderLastStand(__instance)) return false;
                if (activeInstance.CanInterceptLethal(__instance.Player, out var doll))
                {
                    RestoreMinimumVitalHealth(__instance);
                    activeInstance.EnterDowned(__instance.Player, doll);
                    return false;
                }
            }
            catch { }
            return true;
        }

        private static bool OnKillPrefix(ActiveHealthController __instance)
        {
            try
            {
                if (activeInstance == null || __instance?.Player == null) return true;
                if (__instance.Player.IsYourPlayer && activeInstance.hasExternalKeepMeAlive)
                    activeInstance.kmaCacheUntil = 0f;
                if (TryDefenderLastStand(__instance)) return false;
                if (activeInstance.CanInterceptLethal(__instance.Player, out var doll))
                {
                    RestoreMinimumVitalHealth(__instance);
                    activeInstance.EnterDowned(__instance.Player, doll);
                    return false;
                }
            }
            catch { }
            return true;
        }

        private static bool OnApplyDamagePrefix(ActiveHealthController __instance, ref float damage, ref float __result)
        {
            try
            {
                if (activeInstance == null || __instance?.Player == null) return true;
                if (activeInstance.IsInvulnerableOrDowned(__instance.Player))
                {
                    damage = 0f;
                    __result = 0f;
                    return false;
                }
            }
            catch { }
            return true;
        }

        private static bool OnBotMemoryAddEnemyPrefix(BotMemory __instance, IPlayer enemy)
        {
            try
            {
                if (enemy == null) return true;
                if (IsActorDowned(enemy))
                    return false;
                if (EchelonRuntime.IsBtrBot(__instance?._owner) && EchelonRuntime.IsProtectedFriendly(enemy))
                    return false;
            }
            catch { }
            return true;
        }

        private static bool OnSainTryAddEnemyPrefix(IPlayer __0, ref object __result)
        {
            try
            {
                if (__0 != null && IsActorDowned(__0))
                {
                    __result = null;
                    return false;
                }
            }
            catch { }
            return true;
        }
    }
}
