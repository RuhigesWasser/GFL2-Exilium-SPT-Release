using System;
using System.Collections.Generic;
using EFT;
using Gfl2.ExiliumProgression.Client;
using HarmonyLib;
using UnityEngine;
using LogSource = Gfl2.Destroyer.Rendering.Plugin;

namespace Gfl2.Destroyer
{
    // Raid-local state is keyed by the deployed actor, never by the role or seat.
    internal static class DemoRoleSkills
    {
        private static readonly Dictionary<EchelonMemberState, RoleCombatState> States = new();
        private static bool bound;
        private static bool handling;
        private static int passives;
        private static float nextTick, nextWarning;
        internal static Player Commander { get; private set; }
        internal static bool Active => !ReferenceEquals(Commander, null) && !EchelonRuntime.LootSettledForCurrentRaid;

        internal static void Bind()
        {
            if (bound) return;
            bound = true;
            EchelonRuntime.HasMedicReviveBonus = m => IsCurrent(m) && DemoRoles.Resolve(m) == EchelonRole.Medic;
            EchelonRuntime.OnMemberDowned += Cancel;
            EchelonRuntime.OnReviveCompleted += DemoFieldCare.OnRevived;
            var harmony = new Harmony("local.gfl2.demo.role-skills");
            void Install(string label, Action<Harmony> install)
            {
                try { install(harmony); }
                catch (Exception ex) { LogSource.Log?.LogWarning("[Escort skills] " + label + ": " + ex.GetBaseException().Message); }
            }
            Install("suppression", EchelonSkillEffects.Install);
            Install("handling", h => { DemoRoleHandling.Install(h); handling = true; });
            Install("ballistics", DemoRoleBallistics.Install);
            Install("commander", DemoCommanderPassives.Install);
        }

        internal static bool IsCurrent(EchelonMemberState m)
        {
            if (!Active || m == null || m.IsDowned || m.AllowGenuineDeath || !ReferenceEquals(m.Commander, Commander) ||
                m.Player == null || !m.Player.IsAI || m.Player.IsYourPlayer || !m.IsAlive ||
                m.Player.ProfileId != m.ProfileId || m.BotOwner == null || !ReferenceEquals(m.BotOwner.GetPlayer, m.Player) ||
                DemoRoles.Resolve(m) == EchelonRole.Unknown) return false;
            var members = EchelonRuntime.ActiveMembers;
            for (int i = 0; i < members.Count; ++i)
                if (ReferenceEquals(members[i], m)) return true;
            return false;
        }

        internal static bool TryMember(Player actor, out EchelonMemberState m)
        {
            m = null;
            return Active && actor != null && EchelonRuntime.TryGetMember(actor.ProfileId, out m) &&
                ReferenceEquals(m.Player, actor) && IsCurrent(m);
        }

        // Booleans, not counters: two of the same class never multiply a commander passive.
        internal static bool HasRolePassive(EchelonRole role) => Active && (passives & (1 << (int)role)) != 0;

        internal static bool Assaulting(EchelonMemberState m) =>
            m.Order == EchelonOrder.PushAssault || m.Order == EchelonOrder.AreaSweep ||
            m.TacticalAction == EchelonTacticalActionType.BreachAndClear && Time.time < m.TacticalActionUntil;

        private static RoleCombatState State(EchelonMemberState m)
        {
            if (!States.TryGetValue(m, out var state)) States[m] = state = new RoleCombatState();
            return state;
        }

        private static bool AfterKill(EchelonMemberState m) =>
            DemoFrame.Tier == 5 && States.TryGetValue(m, out var state) && state.AfterKill(Time.time);

        internal static float IncomingScale(EchelonMemberState m)
        {
            if (!IsCurrent(m)) return 1f;
            return DemoRoles.Resolve(m) switch
            {
                EchelonRole.Defender => .80f,
                EchelonRole.Vanguard when Assaulting(m) => .85f,
                EchelonRole.Medic when DemoFrame.Tier == 5 && m.IsPrimaryRescuer && m.ReviveChannelStartTime >= 0f => .75f,
                EchelonRole.Melee => 1f - RoleCombatRules.MeleeReduction(DemoFrame.Tier,
                    EchelonRuntime.IsMeleeCharging(m), AfterKill(m)),
                _ => 1f
            };
        }

        internal static float RoleMoveSpeed(Player player)
        {
            if (ReferenceEquals(player, Commander)) return HasRolePassive(EchelonRole.Melee) ? 1.08f : 1f;
            if (!TryMember(player, out var m)) return 1f;
            return DemoRoles.Resolve(m) switch
            {
                EchelonRole.Melee => RoleCombatRules.MeleeSpeed(EchelonRuntime.IsMeleeCharging(m), AfterKill(m)),
                EchelonRole.Vanguard when Assaulting(m) => 1.12f,
                _ => 1f
            };
        }

        internal static float RoleReloadSpeed(Player player)
        {
            if (ReferenceEquals(player, Commander)) return RoleDrawSpeed(player);
            if (!TryMember(player, out var m) || DemoRoles.Resolve(m) != EchelonRole.Vanguard) return 1f;
            return AfterKill(m) ? 2.50f : 1.25f;
        }

        internal static float RoleDrawSpeed(Player player) =>
            ReferenceEquals(player, Commander) && HasRolePassive(EchelonRole.Vanguard) ? 1.2f : 1f;

        internal static int MeleeChargeTier(Player player) =>
            TryMember(player, out var m) && EchelonRuntime.IsMeleeCharging(m) ? DemoFrame.Tier : 0;

        internal static void RewardKill(EchelonMemberState m, bool melee)
        {
            if (DemoFrame.Tier != 5 || !IsCurrent(m) ||
                DemoRoles.Resolve(m) != (melee ? EchelonRole.Melee : EchelonRole.Vanguard)) return;
            State(m).RewardKill(Time.time, melee);
            DemoFrameArmor.RewardKill(m, melee);
            if (melee && m.Player.Physical?.Stamina != null)
                m.Player.Physical.Stamina.Current = m.Player.Physical.Stamina.TotalCapacity.Value;
        }

        internal static void Forget(EchelonMemberState m)
        {
            if (m == null) return;
            Cancel(m);
            States.Remove(m);
            DemoFrameArmor.Forget(m);
            ExiliumCombatEngine.ForgetBlade(m);
        }

        private static void Cancel(EchelonMemberState m)
        {
            if (m == null) return;
            DemoRiflePrecision.Forget(m);
            DemoFrameRecovery.Forget(m);
            if (States.TryGetValue(m, out var state)) state.Cancel();
            ExiliumCombatEngine.EndMeleeCharge(m);
            DemoFieldCare.Cancel(m);
            nextTick = 0f;
            // Remove a downed or replaced actor immediately. A duplicate role remains active.
            int roles = 0;
            foreach (var other in EchelonRuntime.ActiveMembers)
                if (!ReferenceEquals(other, m) && IsCurrent(other)) roles |= 1 << (int)DemoRoles.Resolve(other);
            passives = roles;
            try
            {
                EchelonSkillEffects.Forget(m);
                if (handling && m.Player != null) DemoRoleHandling.StopCharge(m.Player);
            }
            catch (Exception ex) { Warn(ex); }
        }

        internal static void Tick(Player main)
        {
            if (EchelonRuntime.ActiveMembers.Count == 0 || main == null || EchelonRuntime.LootSettledForCurrentRaid)
            {
                if (!ReferenceEquals(Commander, null)) ResetRaid();
                return;
            }
            float now = Time.time;
            if (now < nextTick || Time.timeScale <= 0f) return;
            nextTick = now + .1f;
            try
            {
                if (!main.IsYourPlayer || main.HealthController?.IsAlive != true ||
                    (main.Side != EPlayerSide.Usec && main.Side != EPlayerSide.Bear) ||
                    !EchelonSettings.Current.MasterEnabled || !EchelonRuntime.RoleBonusesEnabled ||
                    EchelonRaidManager.IsRemoteFikaClient())
                {
                    if (!ReferenceEquals(Commander, null)) ResetRaid();
                    return;
                }
                if (!ReferenceEquals(Commander, null) && !ReferenceEquals(main, Commander)) ResetRaid();
                Commander = main;
                passives = 0;
                var members = EchelonRuntime.ActiveMembers;
                EchelonSkillEffects.Advance();
                for (int i = 0; i < members.Count; i++)
                {
                    var m = members[i];
                    if (!IsCurrent(m))
                    {
                        if (m != null && States.ContainsKey(m))
                        {
                            Cancel(m);
                            States.Remove(m);
                        }
                        continue;
                    }
                    var role = DemoRoles.Resolve(m);
                    passives |= 1 << (int)role;
                    bool hidden = State(m).Concealed(now, role == EchelonRole.Sniper && EchelonRuntime.IsOverwatchActive(m));
                    EchelonSkillEffects.Tick(m, hidden);
                    DemoRiflePrecision.Tick(m, role, DemoFrame.Tier);
                }
            }
            catch (Exception ex) { Warn(ex); ResetRaid(); return; }

            if (handling)
            {
                try { DemoRoleHandling.Tick(); }
                catch (Exception ex) { Warn(ex); }
            }
            try { DemoCommanderPassives.Tick(main); }
            catch (Exception ex) { Warn(ex); }
            try { DemoFieldCare.Tick(main, now); }
            catch (Exception ex) { Warn(ex); }
            try { DemoFrameRecovery.Tick(now); }
            catch (Exception ex) { DemoFrameRecovery.ResetRaid(); Warn(ex); }
        }

        internal static void Warn(Exception ex)
        {
            if (Time.unscaledTime < nextWarning) return;
            nextWarning = Time.unscaledTime + 15f;
            LogSource.Log?.LogWarning("[Escort skills] " + ex.GetBaseException().Message);
        }

        internal static void ResetRaid()
        {
            DemoRiflePrecision.ResetRaid();
            DemoFrameRecovery.ResetRaid();
            passives = 0;
            Commander = null;
            nextTick = 0f;
            States.Clear();
            DemoRoleBallistics.ResetRaid();
            DemoFieldCare.ResetRaid();
            try { DemoCommanderPassives.ResetRaid(); }
            catch (Exception ex) { Warn(ex); }
            try { EchelonSkillEffects.Reset(); }
            catch (Exception ex) { Warn(ex); }
            try { DemoRoleHandling.ResetRaidCache(); }
            catch (Exception ex) { Warn(ex); }
        }
    }
}
