using System;
using System.Collections.Generic;
using EFT;
using EFT.Ballistics;
using EFT.InventoryLogic;
using Gfl2.Destroyer;
using HarmonyLib;
using UnityEngine;
using UnityEngine.AI;

namespace Gfl2.ExiliumProgression.Client
{
    public sealed partial class ExiliumCombatEngine
    {
        private sealed class BladeState
        {
            internal EnemyInfo Target;
            internal IPlayer Deferred;
            internal EchelonOrder Order;
            internal float Command, DeferredUntil, Started, GainAt, Best, LastHit;
            internal float NextPoll, NextSwap, RecoveryAt, PathAt;
            internal int Retries;
            internal Vector3 Origin, PathEnd, LeapEnemy;
            internal bool Driving, Owned;
            internal float NextCoverLeapAt;
            internal Vector3 CachedLeapPoint;
        }

        private static readonly Dictionary<EchelonMemberState, BladeState> blades = new();

        public static void Bind()
        {
            DemoFrame.Bind();
            DemoFrameArmor.Bind();
            DemoRoleSkills.Bind();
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

        // Set the slash or stab damage before the target's own armor is evaluated.
        private static void BeforeBladeArmor(Player __instance, ref DamageInfo damageInfo)
        {
            if (damageInfo.DamageType != EDamageType.Melee || __instance == null || !__instance.IsAI ||
                __instance.HealthController?.IsAlive != true || EchelonRaidManager.IsRemoteFikaClient()) return;
            if (!EchelonRuntime.TryGetMember(damageInfo.Player?.iPlayer?.ProfileId, out var member) ||
                !DemoRoleSkills.IsCurrent(member) || !member.ResolvedSignatureWeapon ||
                !ReferenceEquals(member.Player, damageInfo.Player?.iPlayer) ||
                EchelonRuntime.RoleOf(member) != EchelonRole.Melee ||
                !(member.Player.HandsController is Player.BaseKnifeController blade) ||
                blade is not IKnifeController knife || !EchelonRaidManager.HasBladeOnlyLoadout(member.Player, knife)) return;
            if (EchelonRuntime.IsForbiddenNeutralTarget(__instance) ||
                member.BotOwner?.BotsGroup?.IsEnemy(__instance) != true) return;

            damageInfo.Damage = DemoFrame.BladeDamage(blade.LastKickType == Player.EKickType.Stab);
        }

        internal static void ResetRaid()
        {
            blades.Clear();
            DemoRoleSkills.ResetRaid();
            DemoFrame.ResetRaid();
            DemoFrameArmor.ResetRaid();
            ExiliumWeaponAudioOverride.ResetRaidCache();
        }

        internal static void ForgetBlade(EchelonMemberState m) => blades.Remove(m);

        public static void EndMeleeCharge(EchelonMemberState member)
        {
            if (member == null) return;
            member.MeleeChargeUntil = 0f;
            if (!blades.TryGetValue(member, out var s) || s.Target == null) return;
            try { ReleaseBlade(member, s, false); }
            catch (Exception ex) { DemoRoleSkills.Warn(ex); }
        }

        public static void ResetMeleeLeapState(EchelonMemberState member)
        {
            if (member == null || !blades.TryGetValue(member, out var s)) return;
            s.NextCoverLeapAt = 0f;
            s.CachedLeapPoint = Vector3.zero;
        }

        public static bool ShouldRunMeleeTactics(EchelonMemberState member)
        {
            if (member == null || EchelonRuntime.RoleOf(member) != EchelonRole.Melee) return false;
            try { return ChooseTarget(member) != null; }
            catch (Exception ex) { DemoRoleSkills.Warn(ex); return false; }
        }

        private static bool AllowsBlade(EchelonMemberState member)
        {
            if (!DemoRoleSkills.IsCurrent(member) || member.HoldFire || member.LeashRecallActive ||
                member.IsBagOpenByCommander || member.HasUrgentRescueTask || member.IsPrimaryRescuer ||
                member.MedicRequestedUntil > Time.time || member.AssaultPerimeterRecallActive ||
                Time.time < member.UrgentRegroupUntil || EchelonRuntime.RoleOf(member) != EchelonRole.Melee ||
                EchelonRuntime.ShouldEnforceHoldFireLayer(member)) return false;
            return member.Order == EchelonOrder.PushAssault || member.Order == EchelonOrder.AreaSweep ||
                (member.Order == EchelonOrder.Follow && member.Commander != null && member.Lock == EchelonLock.None);
        }

        // Start inside the existing 14/20 m recall leash. Only the same target can
        // use the outer band. Specialist missions keep their original command ranges.
        private static bool InBladeRange(EchelonMemberState m, Vector3 point, bool fast, bool continuing)
        {
            var pos = m.BotOwner.Position;
            if (m.Order == EchelonOrder.Follow)
            {
                var leader = m.Commander.Position;
                float leash = fast ? 14f : 20f;
                float reach = fast ? (continuing ? 13.5f : 12f) : (continuing ? 19f : 16f);
                if (m.ReturnFire && !m.BotOwner.Memory.IsUnderFire && Time.time - EchelonRuntime.LastSquadHitTime > 8f)
                    reach = 8f;
                return (pos - leader).sqrMagnitude <= leash * leash &&
                    (point - leader).sqrMagnitude <= reach * reach && (point - pos).sqrMagnitude <= 24f * 24f;
            }
            float limit = Mathf.Max(42f, m.OrderedDistance + (m.Order == EchelonOrder.AreaSweep ? 32f : 22f));
            return (m.Commander == null || (pos - m.Commander.Position).sqrMagnitude <= limit * limit) &&
                (point - pos).sqrMagnitude <= 55f * 55f;
        }

        private static bool FastLeader(EchelonMemberState m)
        {
            if (m.Order != EchelonOrder.Follow) return false;
            var v = m.Commander.Velocity;
            return m.Commander.Physical?.Sprinting == true || v.x * v.x + v.z * v.z > 5f;
        }

        private static bool Eligible(EchelonMemberState m, EnemyInfo enemy, BladeState state, bool fast)
        {
            if (!EchelonRuntime.PersonalContact416(m, enemy) ||
                (state != null && state.DeferredUntil > Time.time && ReferenceEquals(state.Deferred, enemy.Person)))
                return false;
            bool continuing = state?.Target != null && state.Order == m.Order && state.Command == m.CommandIssuedTime &&
                ReferenceEquals(enemy.Person, state.Target.Person);
            var point = enemy.CurrPosition;
            if (!InBladeRange(m, point, fast, continuing)) return false;
            // Check solid geometry without looking for a weapon muzzle on a pure blade.
            var chest = Vector3.up * 1.15f;
            return !Physics.Linecast(m.BotOwner.Position + chest, point + chest,
                EchelonTacticalSight.SolidMask, QueryTriggerInteraction.Ignore);
        }

        private static EnemyInfo ChooseTarget(EchelonMemberState m)
        {
            if (!AllowsBlade(m)) return null;
            var bot = m.BotOwner;
            if (bot.Memory == null || bot.Medecine?.Using == true || bot.DoorOpener?.Interacting == true ||
                (m.TacticalAction != EchelonTacticalActionType.None && Time.time < m.TacticalActionUntil) ||
                (m.CombatOrder != EchelonCombatOrderType.None && Time.time < m.CombatOrderUntil) ||
                EchelonRuntime.IsMemberBusyWithGrenade(m)) return null;
            blades.TryGetValue(m, out var state);
            bool fast = FastLeader(m);
            var goal = bot.Memory.GoalEnemy;
            if (state?.Target != null && Eligible(m, state.Target, state, fast)) return state.Target;
            if (Eligible(m, goal, state, fast)) return goal;
            var known = bot.EnemiesController?.EnemyInfos;
            if (known == null || known.Count == 0) return null;
            EnemyInfo best = null;
            float bestSq = float.MaxValue;
            foreach (var kv in known)
            {
                var next = kv.Value;
                if (next == null || !next.IsVisible || (ReferenceEquals(next, goal)) ||
                    !ReferenceEquals(next.Person, kv.Key)) continue;
                float sq = (next.CurrPosition - bot.Position).sqrMagnitude;
                if (sq >= bestSq || !Eligible(m, next, state, fast)) continue;
                bestSq = sq;
                best = next;
            }
            return best;
        }

        private static void ReleaseBlade(EchelonMemberState m, BladeState s, bool defer)
        {
            if (s.Target == null) return;
            if (defer) { s.Deferred = s.Target.Person; s.DeferredUntil = Time.time + 2.5f; }
            s.Target = null;
            s.NextCoverLeapAt = 0f;
            s.CachedLeapPoint = default;
            m.MeleeChargeUntil = 0f;
            if (!s.Driving) return;
            s.Driving = false;
            var bot = m.BotOwner;
            var mover = bot?.Mover;
            if (mover == null) return;
            if (mover.HasPathAndNoComplete)
            {
                var p = mover.TargetPoint;
                if (!s.Owned || mover.LastPathSetTime != s.PathAt || p == null || !p.HasValue ||
                    (p.Value - s.PathEnd).sqrMagnitude > .01f) return;
                mover.Stop();
            }
            bot.Sprint(false, false);
            m.NextMoveCommandTime = 0f;
        }

        private static bool BlocksBlade(Vector3 start, Vector3 delta, Vector3 ally)
        {
            var offset = ally - start;
            var t = Vector3.Dot(offset, delta) / Mathf.Max(.01f, delta.sqrMagnitude);
            if (t <= 0f || t > 1.2f) return false;
            var gap = offset - delta * Mathf.Min(1f, t);
            return Mathf.Abs(gap.y) < 1.4f && gap.x * gap.x + gap.z * gap.z < .7f * .7f;
        }

        private static bool ClearStrike(EchelonMemberState m, Vector3 toTarget)
        {
            var start = m.BotOwner.Position;
            var forward = m.Player.LookDirection;
            if (Vector3.Dot(forward.normalized, toTarget.normalized) < .65f) return false;
            if (m.Commander != null && BlocksBlade(start, toTarget, m.Commander.Position)) return false;
            foreach (var ally in EchelonRuntime.ActiveMembers)
            {
                if (ally == null || ally == m || !ally.IsAlive || ally.Player == null) continue;
                if (BlocksBlade(start, toTarget, ally.Player.Position)) return false;
            }
            return true;
        }

        private static bool RecoveryPoint(BotOwner bot, Vector3 enemy, out Vector3 point)
        {
            point = default;
            var d = bot.Position - enemy;
            d.y = 0;
            if (d.sqrMagnitude < .01f ||
                !NavMesh.SamplePosition(enemy + d.normalized * .9f, out var near, .65f, NavMesh.AllAreas) ||
                Mathf.Abs(near.position.y - enemy.y) > .75f || (near.position - bot.Position).sqrMagnitude < .25f)
                return false;
            var path = new NavMeshPath();
            if (!NavMesh.CalculatePath(bot.Position, near.position, NavMesh.AllAreas, path) ||
                path.status != NavMeshPathStatus.PathComplete) return false;
            point = near.position;
            return true;
        }

        public static void TickMeleeTactics(EchelonMemberState member)
        {
            if (member == null) return;
            try
            {
                var enemy = ChooseTarget(member);
                if (enemy == null) { EndMeleeCharge(member); return; }
                if (!EchelonRuntime.ClaimAction416(member)) return;
                DriveBlade(member, enemy);
            }
            catch (Exception ex) { EndMeleeCharge(member); DemoRoleSkills.Warn(ex); }
        }

        private static void DriveBlade(EchelonMemberState m, EnemyInfo enemy)
        {
            if (!blades.TryGetValue(m, out var s))
                blades[m] = s = new BladeState();
            var bot = m.BotOwner;
            float now = Time.time;
            var point = enemy.CurrPosition;
            var delta = point - bot.Position;
            float dist = delta.magnitude;
            if (!ReferenceEquals(s.Target, enemy) || m.Order != s.Order || s.Command != m.CommandIssuedTime)
            {
                ReleaseBlade(m, s, false);
                s.Target = enemy;
                s.Order = m.Order;
                s.Command = m.CommandIssuedTime;
                s.Best = dist;
                s.Origin = bot.Position;
                s.Started = s.GainAt = now;
                s.NextPoll = s.NextSwap = 0f;
                s.RecoveryAt = now + .8f;
                s.Retries = 0;
                s.Owned = false;
                m.NextMoveCommandTime = now;
            }
            var weapon = bot.WeaponManager;
            var blade = weapon?.Melee;
            var selector = weapon?.Selector;
            if (blade == null || selector == null || selector.IsChanging || !weapon.IsMelee ||
                !selector.IsWeaponReady || !blade.MeleeWeaponEquipped || blade.KnifeController == null ||
                !(m.Player.HandsController is IKnifeController knife) ||
                !EchelonRaidManager.HasBladeOnlyLoadout(m.Player, knife) || !ReferenceEquals(knife, blade.KnifeController))
            {
                if (s.Driving || now - s.Started >= 1.5f) { ReleaseBlade(m, s, true); return; }
                if (selector != null && !selector.IsChanging && !weapon.IsMelee && now >= s.NextSwap)
                {
                    s.NextSwap = now + .45f;
                    selector.CanChangeToMeleeWeapons = true;
                    selector.ChangeToMelee();
                }
                return;
            }

            // The native runner reads Memory.GoalEnemy itself. Do not reset a
            // matching goal every frame, or promote a contact to "visible".
            if (!ReferenceEquals(bot.Memory.GoalEnemy, enemy)) bot.Memory.GoalEnemy = enemy;
            if (!ReferenceEquals(bot.Memory.GoalEnemy, enemy) || !Eligible(m, enemy, s, FastLeader(m)))
            { ReleaseBlade(m, s, false); return; }
            EchelonRuntime.EnsureEchelonMovementAuthority(bot);
            if (bot.BotLay?.IsLay == true) bot.BotLay.IsLay = false;
            if (!s.Driving)
            {
                s.Driving = true;
                s.LastHit = blade.LastTimeEnemyHit;
                s.GainAt = now;
                s.RecoveryAt = now + .8f;
            }
            if ((dist + .4f <= s.Best && (bot.Position - s.Origin).sqrMagnitude >= .1f) ||
                (blade.LastTimeEnemyHit > s.LastHit && blade.LastTimeEnemyHit >= s.Started))
            {
                s.LastHit = blade.LastTimeEnemyHit;
                s.GainAt = now;
                s.Best = dist;
                s.Origin = bot.Position;
                s.RecoveryAt = now + .8f;
                s.Retries = 0;
            }
            if (now - s.GainAt >= 2.5f) { ReleaseBlade(m, s, true); return; }
            var mover = bot.Mover;
            m.MeleeChargeUntil = now + .65f;

            float reach = Mathf.Max(2.6f, blade.DIST_TO_HIT);
            bool close = dist <= reach || enemy.Distance <= reach;
            if (dist <= Mathf.Max(reach, blade.DIST_TO_STOP_SPRINT)) bot.Sprint(false, false);
            if (dist > 5f && bot.Mover?.HasPathAndNoComplete == true) bot.Steering?.LookToMovingDirection();
            else bot.Steering?.LookToPoint(point + Vector3.up * 1.15f);
            if (close && !ClearStrike(m, delta)) return;
            if (now < s.NextPoll) return;

            bool active = mover?.HasPathAndNoComplete == true;
            float stamp = mover?.LastPathSetTime ?? -1f;
            var old = mover?.TargetPoint;
            if (dist > 28f)
            {
                if ((s.LeapEnemy - point).sqrMagnitude > 9f) s.NextCoverLeapAt = 0f;
                if (now >= s.NextCoverLeapAt) s.LeapEnemy = point;
                LongApproach(m, bot, enemy, dist, s);
            }
            else
            {
                if (!close && now >= s.RecoveryAt && s.Retries < 2)
                {
                    ++s.Retries;
                    s.RecoveryAt = now + .8f;
                    if (RecoveryPoint(bot, point, out var recovery))
                    {
                        EchelonRuntime.IssueReliableBotMove(bot, recovery, true, false);
                        s.NextPoll = now + .2f;
                    }
                }
                // RunToEnemyUpdate includes native strike timing. An unsuccessful
                // path update can still have attempted a hit. Never issue a second hit.
                if (now >= s.NextPoll)
                {
                    bool ok = blade.RunToEnemyUpdate();
                    if (!close && (!ok || now - s.GainAt > .6f)) s.NextPoll = now + .12f;
                }
            }
            if (mover?.HasPathAndNoComplete != true) { s.Owned = false; return; }
            var path = mover.TargetPoint;
            if (path != null && path.HasValue && (!active || mover.LastPathSetTime != stamp ||
                old == null || !old.HasValue || (path.Value - old.Value).sqrMagnitude > .01f))
            {
                s.PathEnd = path.Value;
                s.PathAt = mover.LastPathSetTime;
                s.Owned = true;
            }
        }

        private static void LongApproach(EchelonMemberState member, BotOwner botOwner, EnemyInfo enemy,
            float dist, BladeState leap)
        {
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
