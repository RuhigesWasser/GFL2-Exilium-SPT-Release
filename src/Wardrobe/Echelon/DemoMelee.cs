using System;
using System.Collections.Generic;
using EFT;
using EFT.Ballistics;
using EFT.InventoryLogic;
using HarmonyLib;
using UnityEngine;
using UnityEngine.AI;

namespace Gfl2.Destroyer
{
    internal static class DemoMelee
    {
        private sealed class BladeState
        {
            internal EnemyInfo Target;
            internal IPlayer Deferred;
            internal EchelonOrder Order;
            internal float Command, DeferredUntil, Started, GainAt, Best, LastHit;
            internal float NextPoll, NextSwap, RecoveryAt, PathAt;
            internal int Retries, Frame = -1;
            internal Vector3 Origin, PathEnd, LeapEnemy;
            internal bool Driving, Owned, FollowDrive;
            internal float NextCoverLeapAt;
            internal Vector3 CachedLeapPoint;
            internal float NextCheck;
            internal float WarnAt;
            internal Action<DamageInfo, EBodyPart, float> OnHit;
        }

        private static readonly Dictionary<EchelonMemberState, BladeState> blades = new();

        internal static void Bind()
        {
            EchelonRuntime.ShouldRunMeleeTacticsHook = ShouldRunMeleeTactics;
            EchelonRuntime.TickMeleeTacticsHook = TickMeleeTactics;
        }

        internal static void ResetRaid()
        {
            foreach (var pair in blades)
            {
                try
                {
                    if (pair.Value.OnHit != null && EchelonRaidManager.IsLiveObject(pair.Key.Player))
                        pair.Key.Player.BeingHitAction -= pair.Value.OnHit;
                }
                catch { } // The native player may have already been released.
            }
            blades.Clear();
        }

        internal static void InstallSightPatch(Harmony harmony)
        {
            try
            {
                var canShoot = AccessTools.DeclaredMethod(typeof(AIUtility), nameof(AIUtility.CanShoot),
                    new[] { typeof(BotOwner), typeof(EnemyInfo) });
                if (canShoot == null) throw new MissingMethodException("AIUtility.CanShoot(BotOwner, EnemyInfo)");
                harmony.Patch(canShoot, prefix: new HarmonyMethod(typeof(DemoMelee), nameof(OnBladeCanShootPrefix)));
            }
            catch (Exception e)
            {
                Rendering.Plugin.Log?.LogWarning("[Melee] Sight source patch unavailable: " + e.GetBaseException().Message);
            }
        }

        internal static void TrackSpawn(EchelonMemberState member)
        {
            if (EchelonRuntime.RoleOf(member) == EchelonRole.Melee)
                blades[member] = new BladeState { WarnAt = Time.unscaledTime + 3f };
        }

        internal static void CheckSpawn(EchelonMemberState m, float now)
        {
            if (!blades.TryGetValue(m, out var state) || now < state.NextCheck || m.IsDowned) return;
            state.NextCheck = now + .25f;
            try
            {
                var bot = m.BotOwner;
                if (bot == null || bot.BotState == EBotState.Disposed || bot.BotState == EBotState.Active)
                {
                    state.NextCheck = float.PositiveInfinity;
                    return;
                }

                string waiting = PrepareBladeSensors(m, bot, state);
                if (waiting == null || now < state.WarnAt) return;
                state.WarnAt = now + 30f;
                Rendering.Plugin.Log?.LogWarning($"[Melee] {m.CharacterSlug} state={bot.BotState} waiting={waiting}");
            }
            catch (Exception ex)
            {
                if (now < state.WarnAt) return;
                state.WarnAt = now + 30f;
                Rendering.Plugin.Log?.LogWarning($"[Melee] {m.CharacterSlug} activation: {ex.GetBaseException().Message}");
            }
        }

        // Only complete a pending knife-only spawn. Firearm users retain native sensor initialization.
        private static string PrepareBladeSensors(EchelonMemberState m, BotOwner bot, BladeState state)
        {
            if (bot.BotState != EBotState.PreActive) return "PreActive";
            var wm = bot.WeaponManager;
            if (wm?.Melee == null || wm.Selector == null) return "weapon manager";
            if (wm.IsReady) return "native activation";
            if (wm.ShootController != null || wm.Selector.IsChanging || !HasBladeOnlyLoadout(m.Player, out var hands, out var knife))
                return "knife hands";
            if (!Gfl2Ref.Same(wm.Melee.KnifeController, knife))
                wm.UpdateHandsController(hands, out _);
            if (!wm.IsMelee || !wm.Selector.IsWeaponReady ||
                !Gfl2Ref.Same(wm.Melee.KnifeController, knife)) return "knife selector";

            var sensor = bot.LookSensor;
            var look = bot.Settings?.FileSettings?.Look;
            if (sensor == null || look == null) return "look settings";
            var root = bot.WeaponRoot;
            if (!HasBladePosition(root) || !HasBladePosition(bot.MyHead)) return "weapon root or head";

            // LookSensor.Init requires CurrentWeapon.Template. Match the non-firearm
            // setup and native range floors without reading a nonexistent gun. The
            // sensor's cached fireport may have no Transform on a scabbard-only bot.
            sensor._weaponRootTransform = root;
            sensor._canLookThroughGrassBySettings = look.LOOK_THROUGH_GRASS;
            sensor.SetLookThroughGrass(look.LOOK_THROUGH_GRASS);
            sensor.MaxShootDist = 30f;
            sensor._weaponShootDistMaxSqr = sensor.MaxShootDist * sensor.MaxShootDist;
            sensor._preferedFireDist = 20f;
            if (state.OnHit == null && !look.LOOK_THROUGH_GRASS && look.LOOK_THROUGH_PERIOD_BY_HIT > 0f)
            {
                try
                {
                    // The interop event exposes a managed delegate. Retain it for raid cleanup.
                    state.OnHit = sensor.OnGetHit;
                    m.Player.BeingHitAction += state.OnHit;
                }
                catch (Exception error)
                {
                    state.OnHit = null;
                    Rendering.Plugin.Log?.LogWarning("[Melee] Hit reaction not bound: " + error.GetBaseException().Message);
                }
            }
            wm.IsReady = true;
            return null;
        }

        private static bool HasBladePosition(BifacialTransform bone)
        {
            if (bone == null || (bone.UseImitation ? bone._positionImitator == null : bone.Original == null))
                return false;
            return bone.position.sqrMagnitude < float.PositiveInfinity;
        }

        private static bool HasBladeOnlyLoadout(Player player, out IHandsController hands, out IKnifeController knife)
        {
            var controller = player?.HandsController;
            knife = Gfl2Cast.As<IKnifeController>(controller);
            hands = knife != null ? Gfl2Cast.As<IHandsController>(controller) : null;
            var item = hands?.Item;
            var eq = player?.Equipment;
            return eq != null && item != null &&
                Gfl2Ref.Same(eq.GetSlot(EquipmentSlot.Scabbard)?.ContainedItem, item) &&
                eq.GetSlot(EquipmentSlot.FirstPrimaryWeapon)?.ContainedItem == null &&
                eq.GetSlot(EquipmentSlot.SecondPrimaryWeapon)?.ContainedItem == null &&
                eq.GetSlot(EquipmentSlot.Holster)?.ContainedItem == null;
        }

        // A scabbard-only bot can lack a native fireport. Use the weapon root for that sight query only.
        private static bool OnBladeCanShootPrefix(BotOwner __0, EnemyInfo __1, ref bool __result)
        {
            if (__0 == null || !EchelonRuntime.TryGetMemberByBot(__0, out var m) || !blades.ContainsKey(m))
                return true;
            try
            {
                if (!m.IsAlive || !HasBladeOnlyLoadout(m.Player, out _, out _)) return true;
                var port = __0.Fireport;
                if (port != null && (port.AccumulatePositionAndRotation ||
                    (port.UseImitation ? port._positionImitator != null : port.Original != null)))
                    return true;
                var root = __0.WeaponRoot;
                __result = __1 != null && HasBladePosition(root) && AIUtility.CanShoot(root.position, __1);
                return false;
            }
            catch { return true; }
        }

        private static bool ShouldRunMeleeTactics(EchelonMemberState member)
        {
            if (member == null || EchelonRuntime.RoleOf(member) != EchelonRole.Melee) return false;
            try { return ChooseTarget(member) != null; }
            catch { return false; } // A native opponent can despawn during an update.
        }

        // Only the free Follow dispatch may start an extended charge. A running
        // knife charge can outlive the formation leash, never an explicit recall.
        internal static bool TryFollowPursuit(EchelonMemberState m)
        {
            if (m == null || m.Order != EchelonOrder.Follow || m.ReturnFire ||
                EchelonRuntime.RoleOf(m) != EchelonRole.Melee) return false;
            try
            {
                var enemy = ChooseTarget(m, true);
                if (enemy == null) return false;
                DriveBlade(m, enemy, true);
                return blades.TryGetValue(m, out var s) && s.Target != null;
            }
            catch
            {
                if (blades.TryGetValue(m, out var s) && s.FollowDrive)
                    try { ReleaseBlade(m, s, true); } catch { s.Target = null; m.MeleeChargeUntil = 0f; }
                return false;
            }
        }

        private static bool AllowsBlade(EchelonMemberState member, bool pursuit)
        {
            var bot = member.BotOwner;
            if (pursuit && (member.Order != EchelonOrder.Follow || member.ReturnFire ||
                (member.LeashRecallActive && (!blades.TryGetValue(member, out var prior) || !prior.FollowDrive ||
                    prior.Target == null || prior.Command != member.CommandIssuedTime)))) return false;
            if (bot == null || !member.IsAlive || member.IsDowned || member.HoldFire ||
                member.IsBagOpenByCommander || member.HasUrgentRescueTask ||
                member.MedicRequestedUntil > Time.time || (!pursuit && member.LeashRecallActive) ||
                member.AssaultPerimeterRecallActive || Time.time < member.UrgentRegroupUntil ||
                EchelonRuntime.RoleOf(member) != EchelonRole.Melee ||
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

        private static bool InsidePursuit(EchelonMemberState m, Vector3 point) =>
            (point - m.Commander.Position).sqrMagnitude < 50f * 50f;

        private static bool NextCornerInside(EchelonMemberState m, BotMover mover)
        {
            var path = mover?.ActualPathController;
            return path != null && path.HavePath && InsidePursuit(m, path.CurrentCorner());
        }

        private static bool Eligible(EchelonMemberState m, EnemyInfo enemy, BladeState state, bool fast, bool pursuit)
        {
            var bot = m.BotOwner;
            if (enemy == null || !Gfl2Ref.Same(enemy.Owner, bot) || !enemy.IsVisible) return false;
            var p = enemy.Person;
            if (p?.HealthController?.IsAlive != true || Gfl2Ref.Same(p, m.Player) || Gfl2Ref.Same(p, m.Commander) ||
                (state != null && state.DeferredUntil > Time.time && Gfl2Ref.Same(state.Deferred, p))) return false;
            var known = bot.EnemiesController?.EnemyInfos;
            // The ordinary fallback must not reselect a removed native record
            // immediately after the committed Follow branch rejected it.
            if (m.Order == EchelonOrder.Follow && !m.ReturnFire && (known == null || known.Count == 0)) return false;
            if (known != null && known.Count != 0 &&
                (!known.TryGetValue(p, out var current) || !Gfl2Ref.Same(current, enemy))) return false;
            var point = enemy.CurrPosition;
            if (pursuit ? !InsidePursuit(m, bot.Position) || !InsidePursuit(m, point) :
                !InBladeRange(m, point, fast, state?.Target != null && Gfl2Ref.Same(p, state.Target.Person))) return false;
            if (EchelonRuntime.IsForbiddenNeutralTarget(p) || EchelonRuntime.IsPlayerDowned(p)) return false;
            var group = bot.BotsGroup;
            if (group == null || group.IsAlly(p) || !group.IsEnemy(p)) return false;
            // Never use the gun-only CanShoot condition for a knife. Re-check solid
            // geometry including closed doors and intact glass, even on stale vision.
            var chest = Vector3.up * 1.15f;
            return !Physics.Linecast(bot.Position + chest, point + chest,
                EchelonTacticalSight.SolidMask, QueryTriggerInteraction.Ignore);
        }

        private static EnemyInfo ChooseTarget(EchelonMemberState m, bool pursuit = false)
        {
            if (!AllowsBlade(m, pursuit) || m.Player == null || EchelonRuntime.EmergencyRegroupPending(m)) return null;
            var bot = m.BotOwner;
            if (bot.Memory == null || bot.Medecine?.Using == true || bot.DoorOpener?.Interacting == true ||
                (m.TacticalAction != EchelonTacticalActionType.None && Time.time < m.TacticalActionUntil) ||
                (m.CombatOrder != EchelonCombatOrderType.None && Time.time < m.CombatOrderUntil) ||
                EchelonRuntime.IsMemberBusyWithGrenade(m)) return null;
            blades.TryGetValue(m, out var state);
            bool fast = !pursuit && FastLeader(m);
            var goal = bot.Memory.GoalEnemy;
            if (state?.Target != null && Eligible(m, state.Target, state, fast, pursuit)) return state.Target;
            if (!pursuit && Eligible(m, goal, state, fast, false)) return goal;
            var known = bot.EnemiesController?.EnemyInfos;
            if (known == null || known.Count == 0) return null;
            EnemyInfo best = null;
            float bestSq = float.MaxValue;
            foreach (var kv in known)
            {
                var next = kv.Value;
                if (next == null || !next.IsVisible || (!pursuit && Gfl2Ref.Same(next, goal)) ||
                    !Gfl2Ref.Same(next.Person, kv.Key)) continue;
                float sq = (next.CurrPosition - bot.Position).sqrMagnitude;
                if (sq >= bestSq || !Eligible(m, next, state, fast, pursuit)) continue;
                bestSq = sq;
                best = next;
            }
            return best;
        }

        private static void ReleaseBlade(EchelonMemberState m, BladeState s, bool defer)
        {
            if (s.Target == null) return;
            if (defer) { s.Deferred = s.Target.Person; s.DeferredUntil = Time.time + 2.5f; }
            if (s.FollowDrive && s.Command == m.CommandIssuedTime && m.Order == EchelonOrder.Follow &&
                m.Lock == EchelonLock.None && m.TacticalAction == EchelonTacticalActionType.None &&
                m.CombatOrder == EchelonCombatOrderType.None && !m.HasUrgentRescueTask &&
                m.Commander != null && m.Player != null && (m.Player.Position - m.Commander.Position).sqrMagnitude > 10f * 10f)
                m.LeashRecallActive = true;
            s.FollowDrive = false;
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
                EchelonRuntime.StopCommandMovement(bot);
            }
            bot.Sprint(false, false);
            m.NextMoveCommandTime = 0f;
        }

        // Run before the rescue, inventory, regroup and order branches can return.
        internal static void BeforeBladeMovement(EchelonMemberState m)
        {
            if (blades.Count == 0 || !blades.TryGetValue(m, out var s) || s.Target == null) return;
            try
            {
                if (s.Order == m.Order && s.Command == m.CommandIssuedTime &&
                    Gfl2Ref.Same(ChooseTarget(m, s.FollowDrive), s.Target)) return;
            }
            catch { }
            try { ReleaseBlade(m, s, false); } catch { m.MeleeChargeUntil = 0f; s.Target = null; }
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

        private static bool InsidePath(EchelonMemberState m, NavMeshPath path)
        {
            var corners = path.corners;
            if (corners == null || corners.Length < 2) return false;
            for (int i = 0; i < corners.Length; ++i)
                if (!InsidePursuit(m, corners[i])) return false;
            return true;
        }

        private static bool RecoveryPoint(BotOwner bot, Vector3 enemy, out Vector3 point, EchelonMemberState pursuit)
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
            if (pursuit != null && (!InsidePursuit(pursuit, near.position) || !InsidePath(pursuit, path))) return false;
            point = near.position;
            return true;
        }

        private static void TickMeleeTactics(EchelonMemberState m)
        {
            var enemy = ChooseTarget(m);
            if (enemy == null) return;
            DriveBlade(m, enemy, false);
        }

        private static void DriveBlade(EchelonMemberState m, EnemyInfo enemy, bool pursuit)
        {
            if (!blades.TryGetValue(m, out var s))
                blades[m] = s = new BladeState { NextCheck = float.PositiveInfinity };
            if (s.Frame == Time.frameCount) return;
            s.Frame = Time.frameCount;
            var bot = m.BotOwner;
            float now = Time.time;
            var point = enemy.CurrPosition;
            var delta = point - bot.Position;
            float dist = delta.magnitude;
            if (!Gfl2Ref.Same(s.Target, enemy) || m.Order != s.Order || s.Command != m.CommandIssuedTime)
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
            s.FollowDrive = pursuit;
            if (pursuit)
            {
                m.LeashRecallActive = false;
                m.CombatMovementFrame = -2;
            }
            var weapon = bot.WeaponManager;
            var blade = weapon?.Melee;
            var selector = weapon?.Selector;
            if (blade == null || selector == null || selector.IsChanging || !weapon.IsMelee ||
                !selector.IsWeaponReady || !blade.MeleeWeaponEquipped || blade.KnifeController == null ||
                !HasBladeOnlyLoadout(m.Player, out _, out var knife) || !Gfl2Ref.Same(knife, blade.KnifeController))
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
            if (!Gfl2Ref.Same(bot.Memory.GoalEnemy, enemy)) bot.Memory.GoalEnemy = enemy;
            if (!Gfl2Ref.Same(bot.Memory.GoalEnemy, enemy) || !Eligible(m, enemy, s, !pursuit && FastLeader(m), pursuit))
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
            // The commander can move between native route updates. Check even
            // during the strike/replan cooldown, and only cancel our own leg.
            var mover = bot.Mover;
            if (pursuit && s.Owned && mover?.HasPathAndNoComplete == true &&
                mover.LastPathSetTime == s.PathAt &&
                (!InsidePursuit(m, s.PathEnd) || !NextCornerInside(m, mover)))
            { ReleaseBlade(m, s, true); return; }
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
                if (pursuit)
                {
                    if (now >= m.NextMoveCommandTime)
                    {
                        m.NextMoveCommandTime = now + .45f;
                        var aim = Vector3.Lerp(bot.Position, point, .55f);
                        var approach = new NavMeshPath();
                        if (!NavMesh.SamplePosition(aim, out var mid, 2f, NavMesh.AllAreas) ||
                            !InsidePursuit(m, mid.position) ||
                            !NavMesh.CalculatePath(bot.Position, mid.position, NavMesh.AllAreas, approach) ||
                            approach.status != NavMeshPathStatus.PathComplete || !InsidePath(m, approach))
                        { ReleaseBlade(m, s, true); return; }
                        EchelonRuntime.IssueReliableBotMove(bot, mid.position, true, true);
                    }
                }
                else
                {
                    if ((s.LeapEnemy - point).sqrMagnitude > 9f) s.NextCoverLeapAt = 0f;
                    if (now >= s.NextCoverLeapAt) s.LeapEnemy = point;
                    LongApproach(m, bot, enemy, dist, s);
                }
            }
            else
            {
                if (!close && now >= s.RecoveryAt && s.Retries < 2)
                {
                    ++s.Retries;
                    s.RecoveryAt = now + .8f;
                    if (RecoveryPoint(bot, point, out var recovery, pursuit ? m : null))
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
            if (pursuit && s.Owned && (!InsidePursuit(m, s.PathEnd) || !NextCornerInside(m, mover)))
                ReleaseBlade(m, s, true);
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
                    var closePoints = EchelonRuntime.GetReadyCoverPoints(botOwner, midpoint, 16f);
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
