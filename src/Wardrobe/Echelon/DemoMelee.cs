using System;
using System.Collections.Generic;
using EFT;
using EFT.Ballistics;
using EFT.HealthSystem;
using Gfl2.Destroyer;

using HarmonyLib;
using UnityEngine;
using UnityEngine.AI;

namespace Gfl2.ExiliumProgression.Client
{
    public sealed partial class ExiliumCombatEngine
    {
        private sealed class MeleeLeapState
        {
            internal float NextCoverLeapAt;
            internal Vector3 CachedLeapPoint;
        }
        private static readonly Dictionary<string, MeleeLeapState> meleeLeapStates = new Dictionary<string, MeleeLeapState>(StringComparer.Ordinal);

        public static void Bind()
        {
            DemoFrame.Bind();
            DemoFrameArmor.Bind();
            EchelonRuntime.ShouldRunMeleeTacticsHook = ShouldRunMeleeTactics;
            EchelonRuntime.TickMeleeTacticsHook = TickMeleeTactics;
            EchelonRuntime.CollectExtraPreloadResourceKeys = ExiliumWeaponAudioOverride.CollectCaliberAudioKeys;
            try
            {
                var blade = new Harmony("local.gfl2.demo.frame.blade");
                blade.Patch(AccessTools.Method(typeof(Player), nameof(Player.ApplyShot)),
                    prefix: new HarmonyMethod(typeof(ExiliumCombatEngine), nameof(BeforeBladeArmor)));
            }
            catch (Exception error)
            {
                Gfl2.Destroyer.Rendering.Plugin.Log?.LogWarning("[Melee] Using native knife damage: " + error.Message);
            }
            ExiliumWeaponAudioOverride.Install(new Harmony("local.gfl2.demo.signature.audio"));
        }

        // R6 determines slash/stab before the target's own armor is evaluated.
        private static void BeforeBladeArmor(Player __instance, ref DamageInfo damageInfo)
        {
            if (damageInfo.DamageType != EDamageType.Melee || __instance == null || !__instance.IsAI ||
                __instance.HealthController?.IsAlive != true || EchelonRaidManager.IsRemoteFikaClient()) return;
            if (!EchelonRuntime.TryGetMember(damageInfo.Player?.iPlayer?.ProfileId, out var member) ||
                !member.IsAlive || member.IsDowned || !member.ResolvedSignatureWeapon ||
                EchelonRuntime.RoleOf(member) != EchelonRole.Melee ||
                !(member.Player.HandsController is Player.BaseKnifeController blade)) return;
            if (EchelonRuntime.IsForbiddenNeutralTarget(__instance) ||
                member.BotOwner?.BotsGroup?.IsEnemy(__instance) != true) return;

            damageInfo.Damage = DemoFrame.BladeDamage(blade.LastKickType == Player.EKickType.Stab);
        }

        internal static void ResetRaid()
        {
            meleeLeapStates.Clear();
            DemoFrame.ResetRaid();
            DemoFrameArmor.ResetRaid();
            ExiliumWeaponAudioOverride.ResetRaidCache();
        }
        public static void EndMeleeCharge(EchelonMemberState member)
        {
            if (member != null) member.MeleeChargeUntil = 0f;
        }
        public static void RefreshMeleeCharge(EchelonMemberState member)
        {
            if (ShouldRunMeleeTactics(member)) member.MeleeChargeUntil = Time.time + .65f;
            else EndMeleeCharge(member);
        }
        public static void ResetMeleeLeapState(EchelonMemberState member)
        {
            if (member?.ProfileId != null && meleeLeapStates.TryGetValue(member.ProfileId, out var leap))
            {
                leap.NextCoverLeapAt = 0f;
                leap.CachedLeapPoint = Vector3.zero;
            }
        }

        public static bool ShouldRunMeleeTactics(EchelonMemberState member)
        {
            var botOwner = member?.BotOwner;
            if (botOwner == null || !member.IsAlive || member.IsDowned || member.HoldFire ||
                member.IsBagOpenByCommander || member.HasUrgentRescueTask ||
                member.MedicRequestedUntil > Time.time ||
                member.LeashRecallActive || member.AssaultPerimeterRecallActive ||
                Time.time < member.UrgentRegroupUntil)
            {
                return false;
            }
            if (EchelonRuntime.ShouldEnforceHoldFireLayer(member)) return false;
            if (EchelonRuntime.RoleOf(member) != EchelonRole.Melee)
                return false;

            var enemy = botOwner.Memory?.GoalEnemy;
            if (enemy?.Person?.HealthController?.IsAlive != true || EchelonRuntime.IsForbiddenNeutralTarget(enemy.Person))
                return false;

            // Only the specialist/all assault orders reach melee. Close protection
            // on follow is defensive and must never consume the command-only burst.
            if (member.Order != EchelonOrder.PushAssault && member.Order != EchelonOrder.AreaSweep)
                return member.Order == EchelonOrder.Follow && member.Commander != null && enemy.IsVisible &&
                       (enemy.CurrPosition - member.Commander.Position).sqrMagnitude <= 64f &&
                       (botOwner.Position - member.Commander.Position).sqrMagnitude <= 42f * 42f;

            // Keep leash scaled to the issued command distance so melee vanguard honors 150 m orders without drifting off-map.
            float commanderLimit = Mathf.Max(42f, member.OrderedDistance + (member.Order == EchelonOrder.AreaSweep ? 32f : 22f));
            if (member.Commander != null && Vector3.Distance(botOwner.Position, member.Commander.Position) > commanderLimit)
                return false;

            float dist = Vector3.Distance(botOwner.Position, enemy.CurrPosition);
            return dist <= 55f;
        }

        public static void TickMeleeTactics(EchelonMemberState member)
        {
            var botOwner = member?.BotOwner;
            if (botOwner == null || !member.IsAlive || member.IsDowned) return;
            EchelonRuntime.EnsureEchelonMovementAuthority(botOwner);
            if (botOwner.BotLay != null && botOwner.BotLay.IsLay)
            {
                try { botOwner.BotLay.IsLay = false; } catch { }
            }
            var enemy = botOwner.Memory?.GoalEnemy;
            if (enemy == null) return;

            float dist = Vector3.Distance(botOwner.Position, enemy.CurrPosition);

            const bool allowFallback = false;
            try
            {
                if ((!allowFallback || dist <= 28f) && botOwner.WeaponManager?.Selector != null && !botOwner.WeaponManager.IsMelee)
                {
                    botOwner.WeaponManager.Selector.CanChangeToMeleeWeapons = true;
                    botOwner.WeaponManager.Selector.ChangeToMelee();
                }
            }
            catch { }

            if (botOwner.WeaponManager?.IsMelee == true)
                RefreshMeleeCharge(member);

            // Within 28m: Native Tagilla-grade EFT melee sprint & combo slash!
            if (dist <= 28f && botOwner.WeaponManager?.Melee != null)
            {
                try
                {
                    var melee = botOwner.WeaponManager.Melee;
                    if (dist > 5.0f && botOwner.Mover?.HasPathAndNoComplete == true)
                        botOwner.Steering?.LookToMovingDirection();
                    else
                        botOwner.Steering?.LookToPoint(enemy.CurrPosition + Vector3.up * 1.15f);
                    botOwner.Sprint(dist > 2.6f);
                    melee.RunToEnemyUpdate();
                    if (dist <= 2.9f)
                        melee.TryHit(enemy);
                    return;
                }
                catch { }
            }

            // >28m open ground: Leap forward cover-to-cover toward enemy with NavMesh validation and throttled repath.
            string pid = member.ProfileId ?? "";
            if (!meleeLeapStates.TryGetValue(pid, out var leap))
                meleeLeapStates[pid] = leap = new MeleeLeapState();

            float now = Time.time;
            if (now >= leap.NextCoverLeapAt || leap.CachedLeapPoint.sqrMagnitude < 0.01f)
            {
                leap.NextCoverLeapAt = now + 1.4f;
                Vector3 midpoint = Vector3.Lerp(botOwner.Position, enemy.CurrPosition, 0.55f);
                Vector3 bestPt = NavMesh.SamplePosition(midpoint, out NavMeshHit midHit, 3.0f, NavMesh.AllAreas)
                    ? midHit.position
                    : midpoint;
                try
                {
                    var closePoints = botOwner.Covers?.GetClosePoints(midpoint, 16f);
                    if (closePoints != null && closePoints.Count > 0)
                    {
                        float bestDist = float.MaxValue;
                        for (int i = 0; i < closePoints.Count; i++)
                        {
                            var cp = closePoints[i];
                            if (cp == null) continue;
                            float dToEnemy = Vector3.Distance(cp.Position, enemy.CurrPosition);
                            if (dToEnemy < dist - 4f && dToEnemy < bestDist)
                            {
                                bestDist = dToEnemy;
                                bestPt = cp.Position;
                            }
                        }
                    }
                }
                catch { }
                leap.CachedLeapPoint = bestPt;
            }

            try
            {
                if (now >= member.NextMoveCommandTime)
                {
                    member.NextMoveCommandTime = now + 0.45f;
                    EchelonRuntime.IssueReliableBotMove(botOwner, leap.CachedLeapPoint, true, true);
                }
                botOwner.Steering?.LookToMovingDirection();
            }
            catch { }
        }

    }
}
