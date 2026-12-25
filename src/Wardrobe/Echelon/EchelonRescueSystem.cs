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
        private float commanderWipeDeathAt = -1f;
        private float backspaceHoldSeconds;
        private float lastSquadDownedVoiceAt = -999f;

        // Player -> Downed Doll [F] revive channel state
        private EchelonMemberState activePlayerReviveTarget;
        private float playerReviveStartTime = -1f;
        private float playerReviveRequiredDuration = PlayerReviveChannelSeconds;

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
            ResetRaid();
            if (Gfl2Ref.Same(EchelonRuntime.ExecuteRescueLogicHook, (Action<EchelonMemberState>)ExecuteRescueLogic))
                EchelonRuntime.ExecuteRescueLogicHook = null;
            if (Gfl2Ref.Same(EchelonRuntime.IsActorDownedHook, (Func<IPlayer, bool>)IsActorDowned))
                EchelonRuntime.IsActorDownedHook = null;
            if (Gfl2Ref.Same(activeInstance, this))
                activeInstance = null;
            if (barBgTex != null) UnityEngine.Object.Destroy(barBgTex);
            if (barFillAmberTex != null) UnityEngine.Object.Destroy(barFillAmberTex);
            if (barFillCrimsonTex != null) UnityEngine.Object.Destroy(barFillCrimsonTex);
        }

        internal void ResetRaid()
        {
            commanderWipeDeathAt = -1f;
            backspaceHoldSeconds = 0f;
            lastSquadDownedVoiceAt = -999f;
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
            Rendering.Plugin.Log?.LogInfo("[GFL2-Rescue] Demo edition: vanilla EFT medical active (combat downed/rescue interception disabled).");
            return;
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
            return false;
        }

        private bool IsInvulnerableOrDowned(Player player)
        {
            if (player == null) return false;
            float now = Time.time;
            if (player.IsYourPlayer)
            {
                if (EchelonRuntime.AllowCommanderGenuineDeath) return false;
                return EchelonRuntime.IsCommanderDowned || now < EchelonRuntime.CommanderInvulnerableUntil;
            }
            if (EchelonRuntime.TryGetMember(player.ProfileId, out var m))
            {
                if (m.AllowGenuineDeath) return false;
                return m.IsDowned || now < m.InvulnerableUntil;
            }
            return false;
        }

        private bool CanInterceptLethal(Player player, out EchelonMemberState dollState)
        {
            dollState = null;
            if (player == null) return false;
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
                return EchelonRuntime.HasAnyStandingRescuer();
            }

            if (EchelonRuntime.TryGetMember(player.ProfileId, out dollState) && dollState != null)
            {
                if (dollState.AllowGenuineDeath) return false;
                if (dollState.IsDowned) return true;
                if (cfg.MaxDollRevivesPerRaid > 0 && dollState.DownedCountThisRaid >= cfg.MaxDollRevivesPerRaid)
                    return false;
                // Only intercept doll death if Commander (not native-downed or KMA-downed) or at least one other doll is standing
                var gw = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null;
                var main = gw?.MainPlayer;
                bool cmdDowned = EchelonRuntime.IsCommanderDowned || (hasExternalKeepMeAlive && IsKeepMeAlivePlayerDowned(main, forceFresh: true));
                bool cmdStanding = main != null && main.HealthController != null && main.HealthController.IsAlive && !cmdDowned;
                if (cmdStanding) return true;
                var members = EchelonRuntime.ActiveMembers;
                for (int i = 0; i < members.Count; i++)
                {
                    var other = members[i];
                    if (other != null && !Gfl2Ref.Same(other, dollState) && other.IsAlive && !other.IsDowned)
                        return true;
                }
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
                FacialExpressionEngine.NotifyActorDowned(victim);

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
                        (ExiliumLanguage.Active ? $"[Critical] Commander down! {ExiliumLanguage.Display(nearest.Nickname)} is rushing to help." : $"【心智危急】指挥官重伤倒地！{nearest.Nickname} 正全速突进施救！"));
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
                FacialExpressionEngine.NotifyActorDowned(victim);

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

            FacialExpressionEngine.NotifyActorRevived(patient, rescuer);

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

            // Award +15 Neural Affinity XP to participating playable doll(s)
            var app = manager.Owner;
            if (app != null && DollAffinityStore.Instance != null)
            {
                string rCid = app.AudioChoice(rescuer)?.Character?.id;
                string pCid = app.AudioChoice(patient)?.Character?.id;
                if (DollAffinityStore.IsPlayableDollId(rCid))
                    DollAffinityStore.Instance.AddRaidXp(rCid, 15);
                if (DollAffinityStore.IsPlayableDollId(pCid))
                    DollAffinityStore.Instance.AddRaidXp(pCid, 15);
            }

            EchelonRaidManager.NotificationManagerClass_Notify(
                patient.IsYourPlayer
                    ? (ExiliumLanguage.Active ? $"{rescuerLabel} revived you!" : $"【紧急救援完成】{rescuerLabel} 已将你成功拉起！")
                    : (ExiliumLanguage.Active ? $"{rescuerLabel} revived {patientLabel}." : $"【紧急救援完成】{rescuerLabel} 已拉起 {patientLabel}，恢复作战状态！"));

            // Trigger bespoke 964-line Mutual Rescue Voice Dialogue (`interactions-rescue.json`)
            if (rescuer != null)
            {
                Gfl2InteractionEngine.Instance?.TryPlayRescueDialogue(rescuer, patient);
            }
        }

        // ===================== PLAYER [F] REVIVE INTERACTION =====================
        internal void BeginPlayerReviveDoll(Player mainPlayer, EchelonMemberState doll)
        {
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
            }
        }

        // ===================== PER-FRAME TICK & GLOBAL RESCUE ARBITRATION =====================
        internal void Tick(Player mainPlayer)
        {
            return;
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

            if (!EchelonRuntime.HasAnyStandingRescuer())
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
            return EchelonTacticalSight.Clear(rescuerPos + Vector3.up * 0.95f, patientChest) ||
                   EchelonTacticalSight.Clear(rescuerPos + Vector3.up * 1.35f, patientChest);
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
            if (cmdNeedRescue && mainPlayer != null && mainPlayer.HealthController != null && mainPlayer.HealthController.IsAlive)
            {
                string cmdId = mainPlayer.ProfileId ?? "";
                RescueAssignment existingCmd = null;
                activeRescueAssignments.TryGetValue(cmdId, out existingCmd);
                activeRescueAssignments.Clear();

                EchelonMemberState best = null;
                if (existingCmd?.Rescuer != null &&
                    existingCmd.Rescuer.IsAlive &&
                    !existingCmd.Rescuer.IsDowned &&
                    existingCmd.Rescuer.Player != null &&
                    existingCmd.ChannelStartTime > 0f &&
                    (now - existingCmd.LastValidContactAt) <= 0.65f)
                {
                    best = existingCmd.Rescuer;
                }
                else
                {
                    float bestSq = float.MaxValue;
                    for (int i = 0; i < members.Count; i++)
                    {
                        var m = members[i];
                        if (m == null || !m.IsAlive || m.IsDowned || m.Player == null) continue;
                        float sq = (m.Player.Position - mainPlayer.Position).sqrMagnitude;
                        if (m.IsPrimaryRescuer && Gfl2Ref.Same(m.RescueTargetPlayer, mainPlayer) && m.ReviveChannelStartTime > 0f)
                            sq *= 0.25f;
                        if (sq < bestSq)
                        {
                            bestSq = sq;
                            best = m;
                        }
                    }
                }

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
                        if (d > 7.5f)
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
            // 1) Prune invalid assignments and lock active channels so new casualties never steal an in-progress revive.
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
                bool rescuerOk = a?.Rescuer != null &&
                                 a.Rescuer.IsAlive &&
                                 !a.Rescuer.IsDowned &&
                                 a.Rescuer.Player != null &&
                                 !Gfl2Ref.Same(a.Rescuer, a.PatientDoll);
                if (!patientOk || !rescuerOk)
                {
                    staleKeys.Add(kv.Key);
                    continue;
                }
                bool channeling = a.ChannelStartTime > 0f && (now - a.LastValidContactAt) <= 0.65f;
                bool waitedLong = (now - a.PatientDoll.DownedAtTime) >= 5.0f;
                if (!channeling && !waitedLong && HasCloseVisibleEnemy(a.Rescuer.BotOwner, 9.5f))
                {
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

            // 3) Pair each unassigned patient with the nearest unoccupied standing rescuer (enabling parallel rescues).
            for (int pIdx = 0; pIdx < unassignedPatients.Count; pIdx++)
            {
                var patientDoll = unassignedPatients[pIdx];
                bool waitedLong = (now - patientDoll.DownedAtTime) >= 5.0f;
                EchelonMemberState bestRescuer = null;
                float bestSq = float.MaxValue;
                for (int i = 0; i < members.Count; i++)
                {
                    var cand = members[i];
                    if (cand == null || Gfl2Ref.Same(cand, patientDoll) || !cand.IsAlive || cand.IsDowned || cand.Player == null)
                        continue;
                    if (occupiedRescuers.Contains(cand))
                        continue;
                    if (!waitedLong && HasCloseVisibleEnemy(cand.BotOwner, 9.5f))
                        continue;
                    float sq = (cand.Player.Position - patientDoll.Player.Position).sqrMagnitude;
                    if (sq < bestSq)
                    {
                        bestSq = sq;
                        bestRescuer = cand;
                    }
                }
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

        private static bool HasCloseVisibleEnemy(BotOwner bot, float radius)
        {
            try
            {
                var enemy = bot?.Memory?.GoalEnemy;
                if (enemy == null || !enemy.IsVisible) return false;
                return enemy.Distance < radius;
            }
            catch { return false; }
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
            EchelonRuntime.EnsureEchelonMovementAuthority(bot);
            Vector3 botPos = rescuer.Player.Position;
            Vector3 patPos = patient.Position;
            float dist = Vector3.Distance(botPos, patPos);
            bool savingCommander = patient.IsYourPlayer;
            string patId = patient.ProfileId ?? "";
            RescueAssignment assignment = null;
            if (!string.IsNullOrEmpty(patId))
            {
                if (!activeRescueAssignments.TryGetValue(patId, out assignment) || assignment == null || !Gfl2Ref.Same(assignment.Rescuer, rescuer))
                {
                    EchelonRuntime.TryGetMember(patId, out var patDoll);
                    assignment = new RescueAssignment
                    {
                        PatientProfileId = patId,
                        PatientPlayer = patient,
                        PatientDoll = savingCommander ? null : patDoll,
                        Rescuer = rescuer
                    };
                    activeRescueAssignments[patId] = assignment;
                }
            }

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
            else if (rescuer.RescueStuckSince > 0f && now - rescuer.RescueStuckSince >= 4.5f && now - rescuer.LastTeleportTime >= 4.0f)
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

            // Medic-exclusive smoke cover before rushing under enemy fire to revive downed Commander/teammate
            if (EchelonRuntime.TryMedicSmokeCoverBeforeRevive(rescuer, patient))
                return;

            // Ignore all medium/long-range enemies; sprint straight to patient
            try
            {
                bot.DoorOpener?.UpdateDoorInteractionStatus();
                var goalEnemy = bot.Memory?.GoalEnemy;
                bool pointBlankThreat = goalEnemy != null && goalEnemy.IsVisible && goalEnemy.Distance < 4.5f && bot.Memory.IsUnderFire;
                if (!pointBlankThreat)
                    bot.ShootData?.EndShoot();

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
            return;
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
