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
    ///   1. Lethal hit interception (`DestroyBodyPart` + `Kill` + `ApplyDamage` shield)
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
        private Vector3 lastIncomingFrom;
        private readonly Dictionary<string, Vector3> visibleHostiles = new Dictionary<string, Vector3>();
        private readonly Dictionary<EchelonMemberState, (float visible, float shootable)> threats =
            new Dictionary<EchelonMemberState, (float, float)>();
        private readonly HashSet<string> exposedPatients = new HashSet<string>(StringComparer.Ordinal);
        private bool combat;
        private bool hostileSight;
        private int standing;
        private float nextSmokeCheck;
        private bool healthHooksReady;
        internal bool CanOfferRevive => healthHooksReady && EchelonSettings.Current.MasterEnabled &&
            EchelonSettings.Current.EnableMutualRescue;

        // Health prefixes are global. Limit interception to the host's registered actors in this live PMC raid.
        private bool CanProtectActor(Player player)
        {
            if (!CanOfferRevive || EchelonRuntime.ActiveMembers.Count == 0 || !EchelonRaidManager.IsLiveObject(player))
                return false;
            EchelonMemberState member = null;
            if (player.IsYourPlayer)
            {
                if (hasExternalKeepMeAlive) return false;
            }
            else if (!EchelonRuntime.TryGetMember(player.ProfileId, out member) ||
                     member == null || !Gfl2Ref.Same(player, member.Player) || !InCurrentSquad(member))
                return false;
            if (!EchelonRaidManager.TryGetTransitCommander(out var commander) || commander == null ||
                (commander.Side != EPlayerSide.Usec && commander.Side != EPlayerSide.Bear) ||
                EchelonRaidManager.IsRemoteFikaClient()) return false;
            return Gfl2Ref.Same(member == null ? player : member.Commander, commander);
        }

        // A replacement can reuse a seat or profile while an F prompt or AI channel is still active.
        private static bool InCurrentSquad(EchelonMemberState member)
        {
            var members = EchelonRuntime.ActiveMembers;
            for (int i = 0; i < members.Count; i++)
                if (Gfl2Ref.Same(members[i], member)) return true;
            return false;
        }

        private bool IsCurrentPatient(Player patient, EchelonMemberState expected = null)
        {
            if (!CanOfferRevive || !EchelonRaidManager.IsLiveObject(patient) ||
                patient.HealthController?.IsAlive != true) return false;
            if (patient.IsYourPlayer)
                return expected == null && EchelonRaidManager.TryGetTransitCommander(out var commander) &&
                    Gfl2Ref.Same(patient, commander) && !EchelonRuntime.AllowCommanderGenuineDeath &&
                    (hasExternalKeepMeAlive ? IsKeepMeAlivePlayerDowned(patient) : EchelonRuntime.IsCommanderDowned);
            return CanProtectActor(patient) && EchelonRuntime.TryGetMember(patient.ProfileId, out var doll) &&
                (expected == null || Gfl2Ref.Same(doll, expected)) && doll.IsDowned && !doll.AllowGenuineDeath;
        }

        private static bool HasStandingRescuer(Player commander, EchelonMemberState patient = null)
        {
            var members = EchelonRuntime.ActiveMembers;
            for (int i = 0; i < members.Count; i++)
            {
                var m = members[i];
                if (m == null || m == patient || !Gfl2Ref.Same(m.Commander, commander)) continue;
                if (CanRescue(m)) return true;
            }
            return false;
        }

        private static bool HasHealthPrefix(MethodInfo target, string prefix)
        {
            var patches = Harmony.GetPatchInfo(target);
            if (patches == null) return false;
            foreach (var patch in patches.Prefixes)
                if (patch.PatchMethod?.DeclaringType == typeof(EchelonRescueSystem) && patch.PatchMethod.Name == prefix)
                    return true;
            return false;
        }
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
            internal Vector3? Approach;
            internal Vector3? StagingPoint;
            internal float ReassessRouteAt;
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
            if (inst == null || target == null || !Gfl2Ref.Same(inst.activePlayerReviveTarget, target) || inst.playerReviveStartTime < 0f)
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
            healthHooksReady = false;
            // IsActorDowned is static. An older manager must not detach a new raid's hooks.
            if (Gfl2Ref.Same(activeInstance, this))
            {
                ResetRaid();
                if (EchelonRuntime.ExecuteRescueLogicHook == ExecuteRescueLogic)
                    EchelonRuntime.ExecuteRescueLogicHook = null;
                if (EchelonRuntime.IsActorDownedHook == IsActorDowned)
                    EchelonRuntime.IsActorDownedHook = null;
            }
            if (Gfl2Ref.Same(activeInstance, this))
                activeInstance = null;
            if (barBgTex != null) UnityEngine.Object.Destroy(barBgTex);
            if (barFillAmberTex != null) UnityEngine.Object.Destroy(barFillAmberTex);
            if (barFillCrimsonTex != null) UnityEngine.Object.Destroy(barFillCrimsonTex);
        }

        internal void ResetRaid()
        {
            lastIncomingAt = float.NegativeInfinity;
            nextSmokeCheck = 0f;
            combat = hostileSight = false;
            standing = 0;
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
            healthHooksReady = false;
            if (harmony == null) return;
            try
            {
                var destroyPart = AccessTools.DeclaredMethod(typeof(ActiveHealthController), nameof(ActiveHealthController.DestroyBodyPart),
                    new[] { typeof(EBodyPart), typeof(EDamageType) });
                var kill = AccessTools.DeclaredMethod(typeof(ActiveHealthController), nameof(ActiveHealthController.Kill),
                    new[] { typeof(EDamageType) });
                var applyDamage = AccessTools.DeclaredMethod(typeof(ActiveHealthController), nameof(ActiveHealthController.ApplyDamage),
                    new[] { typeof(EBodyPart), typeof(float), typeof(EFT.Ballistics.DamageInfo) });
                if (destroyPart == null || kill == null || applyDamage == null || applyDamage.ReturnType != typeof(float))
                    throw new MissingMethodException("SPT 5 health signatures changed; native death handling retained.");
                harmony.Patch(destroyPart, prefix: new HarmonyMethod(typeof(EchelonRescueSystem), nameof(OnDestroyBodyPartPrefix)));
                harmony.Patch(kill, prefix: new HarmonyMethod(typeof(EchelonRescueSystem), nameof(OnKillPrefix)));
                harmony.Patch(applyDamage, prefix: new HarmonyMethod(typeof(EchelonRescueSystem), nameof(OnApplyDamagePrefix)));
                // A partially installed set must remain inert, including ApplyDamage's invulnerability branch.
                healthHooksReady = HasHealthPrefix(destroyPart, nameof(OnDestroyBodyPartPrefix)) &&
                    HasHealthPrefix(kill, nameof(OnKillPrefix)) && HasHealthPrefix(applyDamage, nameof(OnApplyDamagePrefix));
                if (!healthHooksReady) throw new InvalidOperationException("Incomplete health patches; native death handling retained.");
                Rendering.Plugin.Log?.LogInfo("[GFL2-Rescue] Health hooks ready. Commander rescue: " +
                    (hasExternalKeepMeAlive ? "KeepMeAlive." : "built-in."));

                var botMemAdd = AccessTools.DeclaredMethod(typeof(BotMemory), nameof(BotMemory.AddEnemyInfo));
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
                var sainEnemyCtrl = WardrobeIl2CppCompat.FindTypeSafe("SAIN.SAINComponent.Classes.EnemyClasses.EnemyListController");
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

                if (kmaTryGetStateMethod == null || (kmaStateProp == null && kmaIsCriticalProp == null) ||
                    (kmaCompleteLocalReviveMethod == null && kmaLegacyReviveMethod == null))
                    Rendering.Plugin.Log?.LogWarning("[GFL2-Rescue] KeepMeAlive owns player health, but its rescue bridge is incomplete.");
                else
                    Rendering.Plugin.Log?.LogInfo("[GFL2-Rescue] KeepMeAlive owns player health; squad rescue bridge available.");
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
            if (!forceFresh && kmaCachedPlayer != null && Gfl2Ref.Same(kmaCachedPlayer, mainPlayer) && now < kmaCacheUntil)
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
            if (activeInstance?.CanOfferRevive != true || EchelonRuntime.ActiveMembers.Count == 0) return false;
            if (person == null) return false;
            var gw = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null;
            if (gw?.MainPlayer != null && Gfl2Ref.Same(person, gw.MainPlayer))
                return EchelonRuntime.IsCommanderDowned || (activeInstance != null && activeInstance.IsKeepMeAlivePlayerDowned(gw.MainPlayer, forceFresh: true));
            // Keep the commander's live health probe above this fast path.
            if (EchelonRaidManager.OnRaidThread && !EchelonRuntime.HasDownedMember()) return false;
            string pid = person.ProfileId;
            return EchelonRuntime.TryGetMember(pid, out var m) && m.IsDowned && InCurrentSquad(m) && Gfl2Ref.Same(m.Player, person);
        }

        private bool IsInvulnerableOrDowned(Player player)
        {
            if (player == null) return false;
            // The global ApplyDamage hot path only needs a live-world lookup for an active shield.
            if (!CanOfferRevive || EchelonRuntime.ActiveMembers.Count == 0) return false;
            if (player.IsYourPlayer)
                return !EchelonRuntime.AllowCommanderGenuineDeath &&
                    (EchelonRuntime.IsCommanderDowned || Time.time < EchelonRuntime.CommanderInvulnerableUntil) &&
                    CanProtectActor(player);
            return EchelonRuntime.TryGetMember(player.ProfileId, out var m) && !m.AllowGenuineDeath &&
                (m.IsDowned || Time.time < m.InvulnerableUntil) && CanProtectActor(player);
        }

        private bool CanInterceptLethal(Player player, out EchelonMemberState dollState)
        {
            dollState = null;
            if (player == null) return false;
            if (!CanProtectActor(player)) return false;
            var cfg = EchelonSettings.Current;
            if (!cfg.EnableMutualRescue) return false;

            if (player.IsYourPlayer)
            {
                if (hasExternalKeepMeAlive) return false;
                if (EchelonRuntime.AllowCommanderGenuineDeath) return false;
                if (EchelonRaidManager.IsRemoteFikaClient()) return false;
                if (EchelonRuntime.IsCommanderDowned) return true;
                if (cfg.MaxCommanderRevivesPerRaid > 0 && EchelonRuntime.CommanderRevivesUsed >= cfg.MaxCommanderRevivesPerRaid)
                    return false;
                return HasStandingRescuer(player);
            }

            if (EchelonRuntime.TryGetMember(player.ProfileId, out dollState) && dollState != null)
            {
                if (dollState.AllowGenuineDeath) return false;
                if (dollState.IsDowned) return true;
                if (cfg.MaxDollRevivesPerRaid > 0 && dollState.DownedCountThisRaid >= cfg.MaxDollRevivesPerRaid)
                    return false;
                // Only intercept doll death if Commander (not native-downed or KMA-downed) or at least one other doll is standing
                // CanProtectActor already matched this member to the current raid's live commander.
                var main = dollState.Commander;
                if (!EchelonRaidManager.IsLiveObject(main)) return false;
                bool cmdDowned = EchelonRuntime.IsCommanderDowned || (hasExternalKeepMeAlive && IsKeepMeAlivePlayerDowned(main, forceFresh: true));
                bool cmdStanding = main != null && main.HealthController != null && main.HealthController.IsAlive && !cmdDowned;
                if (cmdStanding) return true;
                return HasStandingRescuer(main, dollState);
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
                    if (Gfl2Cast.Is<Player.FirearmController>(victim.HandsController, out var fc))
                        fc.SetTriggerPressed(false);
                }
                catch { }

                PurgeHostileAggroAgainst(victim);
                nextArbitrationTime = 0f;

                // Optional UI and voice failures must not roll back an established downed state.
                try
                {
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
                        (ExiliumLanguage.Active ? "[Critical] Commander down! Squad assessing rescue options." : "【心智危急】指挥官重伤倒地！小队正在评估救援位置。"));
                    if (bestSq > 12.25f)
                        manager.Owner?.Audio?.PlayStandardTrigger(nearest.Player, EPhraseTrigger.OnFriendlyDown, urgent: true);
                }
                }
                catch (Exception ex) { Rendering.Plugin.Log?.LogWarning("[GFL2-Rescue] Commander notice: " + ex.Message); }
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

                try
                {
                EchelonRaidManager.NotificationManagerClass_Notify(
                    (ExiliumLanguage.Active ? $"[Squad] {ExiliumLanguage.Display(dollState.Nickname)} is down! Press [F] nearby to revive · {(int)cfg.DollBleedoutSeconds}s left." : $"【小队警报】{dollState.Nickname} 重伤倒地待援！（靠近按 F 紧急施救 · 剩余 {(int)cfg.DollBleedoutSeconds}s）"));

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
                catch (Exception ex) { Rendering.Plugin.Log?.LogWarning("[GFL2-Rescue] Escort notice: " + ex.Message); }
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
                    if (group == null || Gfl2Ref.Same(group, EchelonRuntime.AlliedBotsGroup) || !seenGroups.Add(group))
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
                if (Gfl2Ref.Same(existing, group))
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
                if (group.MembersCount <= 0 || Gfl2Ref.Same(group, EchelonRuntime.AlliedBotsGroup) || EchelonRuntime.IsBtrGroup(group))
                    continue;
                if (!group.IsEnemy(mainPlayer))
                {
                    try { group.AddEnemy(mainPlayer, EBotEnemyCause.initial); } catch { }
                }
            }
            purgedCommanderHostileGroups.Clear();
        }

        // ===================== COMPLETE REVIVE & 964-LINE VOICE TRIGGER =====================
        internal void CompleteRevive(Player patient, Player rescuer)
        {
            if (patient == null) return;
            if (!IsCurrentPatient(patient) || rescuer == null ||
                (!rescuer.IsYourPlayer && !CanProtectActor(rescuer))) return;
            float now = Time.time;

            if (Gfl2Ref.Same(activePlayerReviveTarget?.Player, patient))
            {
                activePlayerReviveTarget = null;
                playerReviveStartTime = -1f;
                playerReviveRequiredDuration = PlayerReviveChannelSeconds;
            }

            string patientLabel = ExiliumLanguage.Choice("指挥官", "Commander");
            string rescuerLabel = ExiliumLanguage.Choice("指挥官", "Commander");
            if (rescuer != null && EchelonRuntime.TryGetMember(rescuer.ProfileId, out var rescuerDoll))
                rescuerLabel = ExiliumLanguage.Display(rescuerDoll.Nickname);
            if (!patient.IsYourPlayer && EchelonRuntime.TryGetMember(patient.ProfileId, out var patientDoll))
            {
                patientLabel = ExiliumLanguage.Display(patientDoll.Nickname);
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
                if (m != null && Gfl2Ref.Same(m.RescueTargetPlayer, patient))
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
                    ? (ExiliumLanguage.Active ? $"{rescuerLabel} revived you!" : $"【紧急救援完成】{rescuerLabel} 已将你成功拉起！")
                    : (ExiliumLanguage.Active ? $"{rescuerLabel} revived {patientLabel}." : $"【紧急救援完成】{rescuerLabel} 已拉起 {patientLabel}，恢复作战状态！"));


            nextArbitrationTime = 0f;
        }

        // ===================== PLAYER [F] REVIVE INTERACTION =====================
        internal void BeginPlayerReviveDoll(Player mainPlayer, EchelonMemberState doll)
        {
            if (!IsCurrentPatient(doll?.Player, doll) || !Gfl2Ref.Same(doll.Commander, mainPlayer)) return;
            if (mainPlayer == null || doll == null || !doll.IsAlive || !doll.IsDowned || EchelonRuntime.IsCommanderDowned)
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
                if (m != null && Gfl2Ref.Same(m.RescueTargetPlayer, doll.Player))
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
                    EchelonRaidManager.NotificationManagerClass_Notify((ExiliumLanguage.Active ? $"Revive interrupted. Stay close to {ExiliumLanguage.Display(d.Nickname)}." : $"【施救中断】与 {d.Nickname} 距离过远或动作打断"));
                nextArbitrationTime = 0f;
            }
        }

        // ===================== PER-FRAME TICK & GLOBAL RESCUE ARBITRATION =====================
        internal void Tick(Player mainPlayer)
        {
            if (!healthHooksReady || mainPlayer == null ||
                (mainPlayer.Side != EPlayerSide.Usec && mainPlayer.Side != EPlayerSide.Bear) ||
                EchelonRaidManager.IsRemoteFikaClient()) return;
            // Conclude an existing down even if the last escort or an optional AI bridge disappeared.
            if (EchelonRuntime.IsCommanderDowned && !EchelonRuntime.AllowCommanderGenuineDeath)
            {
                TickNativeCommanderDowned(mainPlayer, Time.time);
                if (EchelonRuntime.AllowCommanderGenuineDeath) return;
            }
            if (!CanOfferRevive || EchelonRuntime.ActiveMembers.Count == 0) return;
            if (mainPlayer == null) return;
            float now = Time.time;

            // 1. Tick Player -> Doll [F] channel if active
            if (activePlayerReviveTarget != null)
            {
                var tDoll = activePlayerReviveTarget;
                if (EchelonRuntime.IsCommanderDowned || !IsCurrentPatient(tDoll.Player, tDoll) ||
                    !Gfl2Ref.Same(tDoll.Commander, mainPlayer))
                {
                    CancelPlayerReviveChannel(silent: true);
                }
                else
                {
                    float dist = Vector3.Distance(mainPlayer.Position, tDoll.Player.Position);
                    bool sprinting = mainPlayer.Physical?.Sprinting == true;
                    if (dist > 3.45f || sprinting)
                    {
                        CancelPlayerReviveChannel(silent: false);
                    }
                    else if (now - playerReviveStartTime >= (playerReviveRequiredDuration > 0.1f ? playerReviveRequiredDuration : PlayerReviveChannelSeconds))
                    {
                        CompleteRevive(tDoll.Player, mainPlayer);
                    }
                }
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
                            EchelonRaidManager.NotificationManagerClass_Notify((ExiliumLanguage.Active ? $"[Elmo] {ExiliumLanguage.Display(m.Nickname)} is out of action." : $"【艾莫号通讯】{m.Nickname} 重伤失能退出战斗！"));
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
                            (ExiliumLanguage.Active ? "[Critical] Commander down! Squad assessing rescue options." : "【心智危急】指挥官重伤倒地！小队正在评估救援位置。"));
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
                if (Gfl2Cast.Is<Player.FirearmController>(mainPlayer.HandsController, out var fc))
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

            if (!HasStandingRescuer(mainPlayer))
            {
                if (commanderWipeDeathAt < 0f)
                {
                    commanderWipeDeathAt = now + 1.8f;
                    EchelonRaidManager.NotificationManagerClass_Notify(ExiliumLanguage.Choice("【艾莫号通讯】全小队失能，紧急救援中断！", "[Elmo] Squad incapacitated. Rescue aborted."));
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

        private static bool HasValidReviveContact(Vector3 rescuerPos, Vector3 patientPos)
        {
            if (Vector3.Distance(rescuerPos, patientPos) > 2.35f) return false;
            if (Mathf.Abs(rescuerPos.y - patientPos.y) > 1.6f) return false;
            Vector3 patientChest = patientPos + Vector3.up * 0.50f;
            // Seeing through a window is insufficient for physical contact.
            return !Physics.Linecast(rescuerPos + Vector3.up * 0.95f, patientChest,
                       EchelonTacticalSight.SolidMask, QueryTriggerInteraction.Ignore) ||
                   !Physics.Linecast(rescuerPos + Vector3.up * 1.35f, patientChest,
                       EchelonTacticalSight.SolidMask, QueryTriggerInteraction.Ignore);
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
            if (!IsCurrentPatient(a.PatientPlayer, a.PatientDoll) || !CanRescue(a.Rescuer)) return false;
            if (a.Rescuer == null || !a.Rescuer.IsAlive || a.Rescuer.IsDowned ||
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

            bool cmdNeedRescue = EchelonRuntime.IsCommanderDowned || IsKeepMeAlivePlayerDowned(mainPlayer);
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
                foreach (var assignment in activeRescueAssignments.Values)
                    if (assignment.PatientDoll != null) CancelAiRescue(assignment);
                activeRescueAssignments.Clear();

                EchelonMemberState best = null;
                Vector3? approach = existingCmd?.Approach;
                Vector3? staging = existingCmd?.StagingPoint;
                float reviewAt = existingCmd?.ReassessRouteAt ?? 0f;
                if (existingCmd != null && !Gfl2Ref.Same(existingCmd.PatientPlayer, mainPlayer))
                {
                    CancelAiRescue(existingCmd);
                    existingCmd = null;
                }
                if (existingCmd != null && SafeRank(existingCmd.Rescuer, mainPlayer, 0) >= 0 &&
                    ((existingCmd.ChannelStartTime > 0f && now - existingCmd.LastValidContactAt <= 0.65f) ||
                     (now < reviewAt && (!approach.HasValue || HasValidReviveContact(approach.Value, mainPlayer.Position)))))
                {
                    best = existingCmd.Rescuer;
                }
                else
                {
                    best = PickRescuer(mainPlayer, null, out approach);
                    staging = best != null && !approach.HasValue
                        ? FindRescueStagingPoint(best.Player.Position, mainPlayer.Position) : null;
                    reviewAt = now + 0.75f;
                }

                if (existingCmd != null && !Gfl2Ref.Same(existingCmd.Rescuer, best))
                    CancelAiRescue(existingCmd);
                if (best != null && !string.IsNullOrEmpty(cmdId))
                {
                    if (existingCmd != null && Gfl2Ref.Same(existingCmd.Rescuer, best))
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
                    activeRescueAssignments[cmdId].Approach = approach;
                    activeRescueAssignments[cmdId].StagingPoint = staging;
                    activeRescueAssignments[cmdId].ReassessRouteAt = reviewAt;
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
                            if (m.IsDowned && !Gfl2Ref.Same(activePlayerReviveTarget, m))
                            {
                                m.CurrentReviverProfileId = "";
                                m.ReviveChannelStartTime = -1f;
                            }
                        }
                        continue;
                    }

                    if (Gfl2Ref.Same(m, best))
                    {
                        if (!m.IsPrimaryRescuer || !Gfl2Ref.Same(m.RescueTargetPlayer, mainPlayer))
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
                        if (d > 7.5f && !combat && !hostileSight)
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
                                 a.PatientDoll.IsAlive &&
                                 a.PatientDoll.IsDowned &&
                                 a.PatientDoll.Player != null &&
                                 !Gfl2Ref.Same(activePlayerReviveTarget, a.PatientDoll);
                patientOk = patientOk && IsCurrentPatient(a.PatientPlayer, a.PatientDoll);
                bool rescuerOk = CanRescue(a?.Rescuer) && !Gfl2Ref.Same(a.Rescuer, a.PatientDoll);
                if (!patientOk || !rescuerOk)
                {
                    if (a != null) CancelAiRescue(a);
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
                if (m == null || !m.IsAlive || !m.IsDowned || m.Player == null) continue;
                if (Gfl2Ref.Same(activePlayerReviveTarget, m)) continue;
                if (activeRescueAssignments.ContainsKey(m.ProfileId)) continue;
                unassignedPatients.Add(m);
            }
            unassignedPatients.Sort((a, b) => a.BleedoutExpireTime.CompareTo(b.BleedoutExpireTime));

            // 3) Reserve each rescuer once. Distance breaks ties within a role.
            for (int pIdx = 0; pIdx < unassignedPatients.Count; pIdx++)
            {
                var patientDoll = unassignedPatients[pIdx];
                var bestRescuer = PickRescuer(patientDoll.Player, occupiedRescuers, out _);
                if (bestRescuer != null)
                {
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
                    if (!Gfl2Ref.Same(activePlayerReviveTarget, m))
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
                    if (!m.IsPrimaryRescuer || !Gfl2Ref.Same(m.RescueTargetPlayer, assigned.PatientPlayer))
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
            InCurrentSquad(m) &&
            EchelonRaidManager.IsLiveObject(m.Player) && EchelonRaidManager.IsLiveObject(m.BotOwner) &&
            m.BotOwner.BotState == EBotState.Active && m.IsAlive;

        internal static void NoteIncomingFire(IPlayer attacker)
        {
            if (activeInstance?.CanOfferRevive != true || attacker == null) return;
            // Keep the last reported firing position, never follow an unseen enemy through a wall.
            activeInstance.lastIncomingFrom = attacker.Position;
            activeInstance.lastIncomingAt = Time.time;
        }

        private static bool UnderPressure(EchelonMemberState m) =>
            m.BotOwner.Memory?.IsUnderFire == true || Time.time - m.LastHostileHitAt < 2f;

        // A lone rescuer has no covering teammate. Even a long firing lane
        // must hold the rescue, but mere observation from cover need not.
        private static bool NeedsCover(float visible, float shootable) =>
            EchelonOrders.RescueThreat(visible, shootable) || shootable < float.PositiveInfinity;

        // At arbitration collect the whole team's sightings. Between ticks
        // only the last active responder needs a fresh check of this patient.
        private bool ReadRescueContacts(EchelonMemberState m, Player patient,
            out (float visible, float shootable) seen)
        {
            seen = default;
            float visible = float.PositiveInfinity, shootable = float.PositiveInfinity;
            bool SafeContact(EnemyInfo enemy, bool sain = false)
            {
                if (enemy == null || (!sain && !enemy.IsVisible) || enemy.Person?.HealthController?.IsAlive != true ||
                    EchelonRuntime.IsForbiddenNeutralTarget(enemy.Person)) return true;
                var pos = enemy.Person.Position;
                var id = enemy.Person.ProfileId;
                float distance = Vector3.Distance(m.Player.Position, pos);
                if (string.IsNullOrEmpty(id) || !(distance < float.PositiveInfinity)) return false;
                visible = Mathf.Min(visible, distance);
                if (enemy.CanShoot || sain) shootable = Mathf.Min(shootable, distance);
                if (patient != null)
                {
                    // A sighting between arbitration ticks also forbids a
                    // stuck-position teleport on this same movement step.
                    hostileSight = true;
                    return !NeedsCover(visible, shootable) && !Exposed(patient, pos);
                }
                visibleHostiles[id] = pos;
                return true;
            }
            try
            {
                var goal = m.BotOwner.Memory?.GoalEnemy;
                if (!SafeContact(goal)) return false;
                var infos = m.BotOwner.EnemiesController?.EnemyInfos;
                if (infos != null)
                    foreach (var pair in infos)
                    {
                        var enemy = pair.Value;
                        if (!ReferenceEquals(enemy, goal) && !SafeContact(enemy)) return false;
                    }
                // Read-only SAIN query. The close-contact helper changes the target.
                if (!SafeContact(EchelonRuntime.SainTryFindVisibleInZone?.Invoke(m, m.Player.Position, 0f, 35f), true))
                    return false;
                seen = (visible, shootable);
                return true;
            }
            catch { return false; } // An invalid observation never authorizes a blind revive.
        }

        // Run on the existing 0.2 s arbitration tick only when there is a casualty.
        private void AssessRescueArea(Player commander, bool commanderDown, float now)
        {
            visibleHostiles.Clear();
            threats.Clear();
            exposedPatients.Clear();
            standing = 0;
            combat = now - EchelonRuntime.LastSquadHitTime < 3f;
            hostileSight = false;
            var members = EchelonRuntime.ActiveMembers;
            for (int i = 0; i < members.Count; i++)
            {
                var m = members[i];
                if (!CanRescue(m)) continue;
                if (!ReadRescueContacts(m, null, out var seen))
                {
                    combat = true;
                    continue;
                }
                standing++;
                threats[m] = seen;
                hostileSight |= seen.visible < float.PositiveInfinity;
                combat |= UnderPressure(m) || NeedsCover(seen.visible, seen.shootable);
            }

            void CheckPatient(Player patient)
            {
                if (patient == null) return;
                bool exposed = IncomingExposes(patient, now);
                if (!exposed)
                    foreach (var position in visibleHostiles.Values)
                        if (Exposed(patient, position)) { exposed = true; break; }
                if (!exposed) return;
                exposedPatients.Add(patient.ProfileId);
                combat = true;
            }
            if (commanderDown) CheckPatient(commander);
            else for (int i = 0; i < members.Count; i++)
            {
                var patient = members[i];
                if (patient != null && patient.IsAlive && patient.IsDowned && !Gfl2Ref.Same(patient, activePlayerReviveTarget))
                    CheckPatient(patient.Player);
            }
            // Keep broad combat semantics for regroup, stuck relocation and
            // multi-escort backup. Only the last responder's rank is relaxed.
            if (standing != 1) combat |= hostileSight;
        }

        // Check the height of someone kneeling over the casualty, not the prone patient's hitbox.
        private static bool Exposed(Player patient, Vector3 from) =>
            EchelonTacticalSight.Clear(from + Vector3.up * 1.5f, patient.Position + Vector3.up);

        // Cover can disappear after arbitration, even on the last channel frame.
        private bool IncomingExposes(Player patient, float now) =>
            now - lastIncomingAt < 3f && Exposed(patient, lastIncomingFrom);

        private int SafeRank(EchelonMemberState m, Player patient, int assigned)
        {
            if (patient == null || !CanRescue(m) || !threats.TryGetValue(m, out var seen) ||
                (standing == 1 && !CanProtectActor(m.Player)) || Time.time < m.RescueRetryAt ||
                Time.time - m.LastRescueSmokeAt < 3f) return -1;
            return EchelonOrders.RescuePriority(EchelonRuntime.RoleOf(m), m.Lock, UnderPressure(m),
                seen.visible, seen.shootable, exposedPatients.Contains(patient.ProfileId), combat, standing, assigned);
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
            else if (!Gfl2Ref.Same(activePlayerReviveTarget, a.PatientDoll))
            {
                a.PatientDoll.CurrentReviverProfileId = "";
                a.PatientDoll.ReviveChannelStartTime = -1f;
            }
            if (m == null) return;
            m.RescueRetryAt = Time.time + 1f;
            m.HasUrgentRescueTask = m.IsPrimaryRescuer = false;
            m.RescueTargetPlayer = null;
            m.ReviveChannelStartTime = -1f;
            m.NextMoveCommandTime = 0f;
            if (!CanRescue(m)) return;
            try { m.BotOwner.Sprint(false, false); m.BotOwner.Mover?.Stop(); }
            catch { }
        }

        // Only used for a downed commander, not in the normal squad tick.
        private NavMeshPath rescuePath;
        private static bool CanRecoverRescuer(Vector3 from, Vector3 landing, Vector3 patient)
        {
            if (!Gfl2Bool.HasCheckCapsule || !NavMesh.SamplePosition(landing, out var floor, 0.35f, NavMesh.AllAreas) ||
                !HasValidReviveContact(floor.position, patient) || Mathf.Abs(from.y - landing.y) > 1.6f)
                return false;
            int mask = EchelonTacticalSight.SolidMask;
            return !Physics.Linecast(from + Vector3.up * 0.45f, landing + Vector3.up * 0.45f, mask, QueryTriggerInteraction.Ignore) &&
                   !Physics.Linecast(from + Vector3.up * 1.35f, landing + Vector3.up * 1.35f, mask, QueryTriggerInteraction.Ignore) &&
                   !Gfl2Bool.CheckCapsule(landing + Vector3.up * 0.35f, landing + Vector3.up * 1.55f,
                       0.30f, mask, QueryTriggerInteraction.Ignore);
        }

        private float ApproachLength(Vector3 start, Vector3 end)
        {
            float direct = Vector3.Distance(start, end);
            // The IL2CPP bridge also returns false when its native probe is absent.
            // Require a measured endpoint before taking the straight-line shortcut.
            if (!Gfl2Bool.NavMeshRaycast(start, end, out var hit, NavMesh.AllAreas) &&
                hit.distance > 0f && (hit.position - end).sqrMagnitude <= 0.04f) return direct;
            rescuePath ??= new NavMeshPath();
            if (!NavMesh.CalculatePath(start, end, NavMesh.AllAreas, rescuePath) ||
                rescuePath.status != NavMeshPathStatus.PathComplete) return float.PositiveInfinity;
            var corners = rescuePath.corners;
            if (corners == null || corners.Length == 0) return float.PositiveInfinity;
            float distance = 0f;
            var previous = start;
            for (int i = 0; i < corners.Length; ++i)
            {
                var point = corners[i];
                distance += Vector3.Distance(previous, point);
                previous = point;
            }
            return (end - previous).sqrMagnitude <= 0.25f
                ? distance + Vector3.Distance(previous, end) : float.PositiveInfinity;
        }

        // Only for the selected runner when no safe responder has a complete route.
        // The last reachable corner is a movement target, never a revive or warp point.
        private Vector3? FindRescueStagingPoint(Vector3 from, Vector3 patient)
        {
            try
            {
                if (!NavMesh.SamplePosition(from, out var start, 0.85f, NavMesh.AllAreas) ||
                    !NavMesh.SamplePosition(patient, out var end, 0.65f, NavMesh.AllAreas)) return null;
                rescuePath ??= new NavMeshPath();
                if (!NavMesh.CalculatePath(start.position, end.position, NavMesh.AllAreas, rescuePath) ||
                    rescuePath.status != NavMeshPathStatus.PathPartial) return null;
                var corners = rescuePath.corners;
                if (corners == null || corners.Length < 2) return null;
                var edge = corners[corners.Length - 1];
                if (!(Mathf.Abs(edge.y - patient.y) <= 1.6f && Mathf.Abs(edge.y - from.y) <= 1.6f &&
                      Vector3.Distance(edge, patient) + 0.85f < Vector3.Distance(from, patient)) ||
                    !NavMesh.SamplePosition(edge, out var floor, 0.20f, NavMesh.AllAreas) ||
                    !(ApproachLength(start.position, floor.position) < float.PositiveInfinity)) return null;
                return floor.position;
            }
            catch { return null; }
        }

        private bool TryCommanderApproach(Vector3 from, Vector3 patient, out Vector3 destination, out float length)
        {
            destination = patient;
            length = 0f;
            if (HasValidReviveContact(from, patient)) return true;
            try
            {
                if (!NavMesh.SamplePosition(from, out var start, 0.85f, NavMesh.AllAreas)) return false;
                float direct = Vector3.Distance(start.position, patient);
                var offset = start.position - patient;
                var forward = new Vector3(offset.x, 0f, offset.z).normalized;
                var side = new Vector3(-forward.z, 0f, forward.x);
                length = float.PositiveInfinity;
                // Keep the normal destination for a direct route. Only probe the near
                // and lateral edges for blocked or winding routes. 1.3 + EFT's 0.85 m
                // arrival tolerance fits inside the existing 2.35 m revive radius.
                for (int i = 0; i < 4; i++)
                {
                    var offsetDir = i == 0 ? Vector3.zero : i == 1 ? forward : i == 2 ? side : side * -1f;
                    if (!NavMesh.SamplePosition(patient + offsetDir * 1.30f, out var end, 0.65f, NavMesh.AllAreas) ||
                        !HasValidReviveContact(end.position, patient) ||
                        (i != 0 && Vector3.Distance(end.position, patient) > 1.48f)) continue;
                    var route = ApproachLength(start.position, end.position);
                    if (!(route < length)) continue;
                    destination = end.position;
                    length = route;
                    if (length <= direct + 2f) break;
                }
                return length < float.PositiveInfinity;
            }
            catch { return false; } // Missing navigation data must not disable ordinary rescue.
        }

        private EchelonMemberState PickRescuer(Player patient, HashSet<EchelonMemberState> occupied, out Vector3? approach)
        {
            approach = null;
            var members = EchelonRuntime.ActiveMembers;
            if (exposedPatients.Contains(patient.ProfileId))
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
            float bestRoute = float.PositiveInfinity;
            for (int i = 0; i < members.Count; i++)
            {
                var m = members[i];
                if (!CanRescue(m) || Gfl2Ref.Same(m.Player, patient) || occupied?.Contains(m) == true) continue;
                int rank = SafeRank(m, patient, occupied?.Count ?? 0);
                if (rank < 0) continue;
                if (patient.IsYourPlayer && TryCommanderApproach(m.Player.Position, patient.Position, out var point, out var length))
                {
                    // Prefer a medic on comparable routes, but let a safe nearby
                    // backup take over a long detour. Keep the current runner on ties.
                    float score = length == 0f ? -2f : length + (rank == 0 ? 0f : 12f + rank * 3f);
                    if (m.IsPrimaryRescuer && Gfl2Ref.Same(m.RescueTargetPlayer, patient)) score -= 1f;
                    if (score < bestRoute)
                    {
                        bestRoute = score;
                        best = m;
                        approach = point;
                    }
                    continue;
                }
                if (approach.HasValue || rank > bestRank) continue;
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
                !Gfl2Ref.Same(assignment.Rescuer, rescuer))
            {
                rescuer.HasUrgentRescueTask = rescuer.IsPrimaryRescuer = false;
                rescuer.RescueTargetPlayer = null;
                rescuer.ReviveChannelStartTime = -1f;
                return;
            }

            // Hits and new close contacts can arrive between arbitration and the last revive frame.
            // Solo execution remeasures all visible contacts just like the
            // selector, rather than trusting a stale native GoalEnemy.Distance.
            var goal = standing == 1 ? null : bot.Memory?.GoalEnemy;
            bool newContact = goal != null && goal.IsVisible && goal.Person?.HealthController?.IsAlive == true &&
                EchelonOrders.RescueThreat(goal.Distance, goal.CanShoot ? goal.Distance : float.PositiveInfinity) &&
                !EchelonRuntime.IsForbiddenNeutralTarget(goal.Person);
            if (!CanRescue(rescuer) || !Gfl2Ref.Same(assignment.PatientPlayer, patient) ||
                !IsCurrentPatient(patient, assignment.PatientDoll) || UnderPressure(rescuer) || newContact ||
                (standing == 1 && (now - EchelonRuntime.LastSquadHitTime < 3f || !CanProtectActor(rescuer.Player) ||
                    !ReadRescueContacts(rescuer, patient, out _))) ||
                IncomingExposes(patient, now))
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

                if (assignment != null)
                {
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
            }

            // Moving toward downed patient (allow brief 0.65s contact flicker before cancelling an active channel)
            bool shouldResetChannel = assignment == null ||
                                      assignment.ChannelStartTime < 0f ||
                                      dist > 2.85f ||
                                      (now - assignment.LastValidContactAt) > 0.65f;
            if (shouldResetChannel)
            {
                if (assignment != null)
                {
                    assignment.ChannelStartTime = -1f;
                    assignment.BleedoutGraceUntil = -1f;
                    if (assignment.PatientDoll != null && !Gfl2Ref.Same(activePlayerReviveTarget, assignment.PatientDoll))
                        assignment.PatientDoll.ReviveChannelStartTime = -1f;
                }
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
                                          Gfl2Cast.Is<Player.BaseGrenadeHandsController>(rescuer.Player.HandsController);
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
            else if (!combat && !hostileSight && rescuer.RescueStuckSince > 0f &&
                     now - rescuer.RescueStuckSince >= 4.5f && now - rescuer.LastTeleportTime >= 4.0f)
            {
                Vector3 patFwd = patient.LookDirection.sqrMagnitude > 0.01f ? patient.LookDirection : Vector3.forward;
                Vector3 safeWarpPos = EchelonRuntime.FindReachableTacticalNavPoint(patPos, patFwd, 180f, 1.10f, 2.2f);
                if (!CanRecoverRescuer(botPos, safeWarpPos, patPos))
                {
                    // Replan instead of teleporting across walls or onto a different floor.
                    assignment.ReassessRouteAt = 0f;
                    rescuer.RescueStuckSince = now;
                    rescuer.NextMoveCommandTime = 0f;
                }
                else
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


            // Ignore all medium/long-range enemies; sprint straight to patient
            try
            {
                bot.DoorOpener?.UpdateDoorInteractionStatus();

                if (now >= rescuer.NextMoveCommandTime)
                {
                    rescuer.NextMoveCommandTime = now + 0.30f;
                    Vector3 destination = patPos;
                    if (savingCommander && assignment.Approach.HasValue &&
                        HasValidReviveContact(assignment.Approach.Value, patPos))
                        destination = assignment.Approach.Value;
                    else if (savingCommander && assignment.StagingPoint.HasValue)
                    {
                        var edge = assignment.StagingPoint.Value;
                        if (Vector3.Distance(botPos, edge) > 0.85f && Vector3.Distance(edge, patPos) < dist)
                            destination = edge;
                        else
                            assignment.StagingPoint = null;
                    }
                    // Aim the short traversal probe across the break when close to its edge.
                    var probeTarget = savingCommander && assignment.StagingPoint.HasValue &&
                        (destination - botPos).sqrMagnitude <= 1.8f * 1.8f ? patPos : destination;
                    if (!EchelonRuntime.IsMemberBusyWithGrenade(rescuer) &&
                        EchelonRuntime.TryLocalTraversal(rescuer, probeTarget, now)) return;
                    EchelonRuntime.IssueReliableBotMove(bot, destination, false, true, 1f, 1f);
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
                    font = WardrobeTypeface.Regular ?? GUI.skin.label.font,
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
                    font = WardrobeTypeface.Regular ?? GUI.skin.label.font,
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
            if (!CanOfferRevive || EchelonRuntime.ActiveMembers.Count == 0) return;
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
                        ? (ExiliumLanguage.Active ? $"<color=#7CE8FF>{ExiliumLanguage.Display(revName)}</color> reviving ({Mathf.RoundToInt(prog * 100f)}%)" : $"<color=#7CE8FF>{revName}</color> 正在紧急包扎拉起 ({Mathf.RoundToInt(prog * 100f)}%)")
                        : (ExiliumLanguage.Active ? $"<color=#7CE8FF>{ExiliumLanguage.Display(revName)}</color> en route ({dist:F1}m)" : $"<color=#7CE8FF>{revName}</color> 正在全速突进施救 ({dist:F1}m)");
                }
                else
                {
                    statusPart = ExiliumLanguage.Choice("<color=#FF6B6B>全小队失能 · 救援中断</color>", "<color=#FF6B6B>Squad down · Rescue aborted</color>");
                }

                GUI.Label(new Rect(x + 12f, y + 6f, w - 24f, 26f),
                    (ExiliumLanguage.Active ? $"<color=#FF6B6B>Downed</color> · Bleedout {(int)rem}s | {statusPart}" : $"<color=#FF6B6B>【心智危急 · 等待小队救援】</color>  流血剩余 {(int)rem}s   |   {statusPart}"),
                    bannerTitleStyle);

                string giveUp = backspaceHoldSeconds > 0.05f
                    ? (ExiliumLanguage.Active ? $"Giving up... {Mathf.Clamp01(backspaceHoldSeconds / 1.8f) * 100f:F0}%" : $"正在放弃救援... {Mathf.Clamp01(backspaceHoldSeconds / 1.8f) * 100f:F0}%")
                    : ExiliumLanguage.Choice("长按 [Backspace] 放弃救援", "Hold [Backspace] to give up");
                GUI.Label(new Rect(x + 12f, y + 31f, w - 24f, 20f), giveUp, bannerSubStyle);

                float fill = prog > 0.01f ? prog : Mathf.Clamp01(rem / Mathf.Max(1f, EchelonSettings.Current.CommanderBleedoutSeconds));
                GUI.DrawTexture(new Rect(x + 14f, y + h - 10f, (w - 28f) * fill, 5f), prog > 0.01f ? barFillAmberTex : barFillCrimsonTex);
            }
            else if (showPlayerRevive)
            {
                float req = playerReviveRequiredDuration > 0.1f ? playerReviveRequiredDuration : PlayerReviveChannelSeconds;
                float prog = Mathf.Clamp01((Time.time - playerReviveStartTime) / req);
                GUI.Label(new Rect(x + 12f, y + 8f, w - 24f, 26f),
                    (ExiliumLanguage.Active ? $"<color=#FFB84D>Reviving</color> <color=#7CE8FF>{ExiliumLanguage.Display(activePlayerReviveTarget.Nickname)}</color> ... {Mathf.RoundToInt(prog * 100f)}%" : $"<color=#FFB84D>【紧急战地施救】</color>  正在拉起 <color=#7CE8FF>{activePlayerReviveTarget.Nickname}</color> ... {Mathf.RoundToInt(prog * 100f)}%"),
                    bannerTitleStyle);
                GUI.Label(new Rect(x + 12f, y + 33f, w - 24f, 20f),
                    ExiliumLanguage.Choice("保持近身完成战地急救（移动过远或冲刺将中断施救）", "Stay close. Moving away or sprinting interrupts the revive."),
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
                EchelonRaidManager.NotificationManagerClass_Notify(ExiliumLanguage.Choice("【防卫 · 名刀司命】抵挡致死伤害！指挥官锁血 1 秒！", "[Defender · Last Stand] Fatal hit blocked. Commander protected for 1s."));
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
                EchelonRaidManager.NotificationManagerClass_Notify((ExiliumLanguage.Active ? $"{ExiliumLanguage.Display(m.Nickname)} · Last Stand (protected for 2s, {2 - m.LastStandUses} uses left this raid)" : $"{m.Nickname} · 名刀司命触发（锁血 2 秒，本局剩余 {2 - m.LastStandUses} 次）"));
                return true;
            }
        }

        private static readonly EBodyPart[] VitalParts = { EBodyPart.Head, EBodyPart.Chest };

        private bool TryDownInsteadOfKill(ActiveHealthController health)
        {
            var player = health.Player;
            if (!CanInterceptLethal(player, out var doll) || !Gfl2Ref.Same(player.ActiveHealthController, health))
                return false;
            try
            {
                RestoreMinimumVitalHealth(health);
                if (health.IsAlive && !health.IsBodyPartDestroyed(EBodyPart.Head) &&
                    !health.IsBodyPartDestroyed(EBodyPart.Chest) &&
                    health.GetBodyPartHealth(EBodyPart.Head, false).Current > 0f &&
                    health.GetBodyPartHealth(EBodyPart.Chest, false).Current > 0f)
                {
                    EnterDowned(player, doll);
                    return doll == null ? EchelonRuntime.IsCommanderDowned : doll.IsDowned;
                }
            }
            catch (Exception error)
            {
                Rendering.Plugin.Log?.LogWarning("[GFL2-Rescue] Native death fallback: " + error.GetBaseException().Message);
            }
            // A failed down transition must not retain invulnerability or re-enter Kill.
            if (doll != null)
            {
                doll.IsDowned = false;
                doll.AllowGenuineDeath = true;
            }
            else
            {
                EchelonRuntime.IsCommanderDowned = false;
                EchelonRuntime.AllowCommanderGenuineDeath = true;
            }
            return false;
        }

        private static bool OnDestroyBodyPartPrefix(ActiveHealthController __instance, EBodyPart bodyPart, EDamageType damageType)
        {
            try
            {
                if (activeInstance == null || __instance?.Player == null) return true;
                if (bodyPart != EBodyPart.Head && bodyPart != EBodyPart.Chest) return true;
                // Bleeding can black a vital part without killing. Only the native Kill path is definitive.
                if (DamageHelper.IsBleeding(damageType)) return true;
                if (__instance.Player.IsYourPlayer && activeInstance.hasExternalKeepMeAlive)
                    activeInstance.kmaCacheUntil = 0f;
                return !activeInstance.TryDownInsteadOfKill(__instance);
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
                return !activeInstance.TryDownInsteadOfKill(__instance);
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
                    if (!Gfl2Ref.Same(__instance.Player.ActiveHealthController, __instance)) return true;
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
                if (activeInstance?.CanOfferRevive != true || EchelonRuntime.ActiveMembers.Count == 0) return true;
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
