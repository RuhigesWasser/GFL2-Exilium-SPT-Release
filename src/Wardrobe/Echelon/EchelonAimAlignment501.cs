using EFT;
using UnityEngine;

namespace Gfl2.Destroyer
{
    public static partial class EchelonRuntime
    {
        // The optional reader uses SAIN's player data only. The shooter stays under
        // the same command, movement, tier, line of sight and friendly-fire rules.
        internal static EchelonSainHeading501 SainHeading;

        private static bool ValidBearing(Vector3 v) =>
            v.sqrMagnitude > 0.0001f && v.sqrMagnitude < float.MaxValue;

        private static bool TryWeaponBearing(EchelonMemberState member, Vector3 muzzle, out Vector3 direction)
        {
            direction = default;
            try
            {
                var hands = Gfl2Cast.As<Player.FirearmController>(member.Player?.HandsController);
                var port = hands?.CurrentFireport;
                if (port?.Original == null || !((port.position - muzzle).sqrMagnitude <= 0.25f)) return false;
                var live = hands.WeaponDirection;
                if (!(live.sqrMagnitude > 0.8f && live.sqrMagnitude < 1.2f)) return false;
                direction = live;
                // SAIN incorporates AdjustShotVectors. Its cache can lag a turn or a weapon change.
                if (SainHeading != null && SainHeading.TryRead(member, muzzle, out var adjusted))
                {
                    if (ValidBearing(adjusted) && Vector3.Angle(adjusted, live) <= 5f)
                    {
                        // Observe the optional reader, but never use its previous
                        // player update as a second vote on the live barrel.
                        EchelonContactStats.Note(member, "sainHeading");
                    }
                    else EchelonContactStats.Note(member, "staleHeading");
                }
                return true;
            }
            catch { return ValidBearing(direction); }
        }

        // Use only a currently visible contact. An old body-part transform can survive a
        // despawn or a handoff to a replacement actor; a clear ray to it proves nothing.
        private static bool AtContact(Vector3 point, Vector3 anchor) =>
            ValidBearing(point) && (point - anchor).sqrMagnitude <= 3.25f * 3.25f;

        private static bool RegisteredContact(EchelonMemberState member, EnemyInfo target)
        {
            var bot = member.BotOwner;
            var contacts = bot.EnemiesController?.EnemyInfos;
            if (target.Person == null) return false;
            if (contacts != null && contacts.TryGetValue(target.Person, out var current))
                return Gfl2Ref.Same(current, target);
            // EFT can rebuild the entire list during a hit. Only the still visible,
            // independently verified attacker in the current memory slot can bridge it.
            return (contacts == null || contacts.Count == 0) && Gfl2Ref.Same(bot.Memory?.GoalEnemy, target) &&
                Gfl2Ref.Same(target.Person, commanderAttacker) && IsCommanderFireTarget(member, target);
        }

        // A cleared sight or stale endpoint must not translate into a real shot simply because
        // the previous solve returned AimComplete. Never use a world pitch limit on slopes.
        private static bool AlignedForFire(EchelonMemberState member, EnemyInfo target, Vector3 aim,
            Vector3 real, Vector3 end, Vector3 root, Vector3 muzzle, bool ready, bool answering)
        {
            var bot = member.BotOwner;
            Vector3 view = aim - root;
            // Keep the actual muzzle for the collision and friendly checks. A long
            // barrel can extend up to, or beyond, a point-blank target.
            bool nearPort = (aim - muzzle).sqrMagnitude <= 2.25f;
            var origin = nearPort ? root : muzzle;
            Vector3 intended = aim - origin;
            var facing = bot.LookDirection;
            bool close = view.sqrMagnitude <= 10f * 10f;
            float maxAngle = close ? 30f : 18f;
            // An unpopulated zero endpoint is allowed when the real point and bearing are good.
            // An explicit non-finite point or a point in another direction is not.
            bool badSolve = !ValidBearing(intended) || !ValidBearing(view) ||
                !(ValidBearing(real) && ValidBearing(real - origin) &&
                  Vector3.Angle(real - origin, intended) < maxAngle) ||
                (ready && end.sqrMagnitude != 0f && !(ValidBearing(end) && ValidBearing(end - origin) &&
                    Vector3.Angle(end - origin, intended) < maxAngle));
            bool turning = !ValidBearing(facing) || !(Vector3.Angle(facing, view) < maxAngle);
            // At contact distance, a small displacement from the shoulder to the muzzle can
            // produce a large angle. Leave EFT's point-blank aim solution intact there.
            bool weaponAway = !turning && !badSolve && !nearPort &&
                TryWeaponBearing(member, muzzle, out var direction) &&
                !(Vector3.Angle(direction, intended) < maxAngle);

            bool drift = member.DriftContact != null && Gfl2Ref.Same(member.DriftContact, target) &&
                Time.time >= member.DriftAt && Time.time - member.DriftAt <= .25f;
            member.DriftContact = null;
            if (!badSolve && !turning && !weaponAway && !drift)
            {
                member.OffAxisFrame = -2;
                return true;
            }

            if (bot.ShootData?.Shooting == true) bot.ShootData.EndShoot();
            EchelonContactStats.Note(member, drift ? "launchDrift" : badSolve ? "badSolution" : turning ? "offAxis" : "gunAway");
            if (answering) EchelonResponseMetrics.Mark(member, drift ? "answer_drift" :
                badSolve ? "answer_badSolution" : turning ? "answer_offAxis" : "answer_gunAway");
            RecoverTurn(member, view, drift, badSolve || weaponAway);
            // A heading error is a request to turn, not a new aim solution.
            // Only rebuild a genuinely invalid solution or a measured launch drift.
            float now = Time.time;
            if (ValidBearing(view) && (drift || (badSolve && now - member.OffAxisSince >= .20f)) &&
                now >= member.NextReaimAt)
            {
                member.NextReaimAt = now + .75f;
                member.LastAimCreditFrame = -1;
                var solver = bot.AimingManager?.CurrentAiming?.TryCast<BotAimingData>();
                if (solver != null)
                {
                    solver.RecalcTarget(BotAimTarget.Enemy(aim, target.GetAimObstacleType()));
                    solver.UpdateEndTargetPoint();
                    EchelonContactStats.Note(member, "realign");
                }
                else member.HasAimPoint = false;
            }
            return false;
        }

        private static float CombatTurnSpeed(EchelonMemberState member) =>
            (RoleTier?.Invoke(member) ?? 3) >= 5 ? 500f : 400f;

        private static void RememberCombatFacing(EchelonMemberState m, EnemyInfo target, Vector3 point)
        {
            if (m.LastFixedFrame == Time.frameCount - 1 && Gfl2Ref.Same(m.FacingEnemy, target) &&
                m.LastFixedAngle >= 18f && (point - m.FacingPoint).sqrMagnitude < 1f)
            {
                var bot = m.BotOwner;
                float angle = Vector3.Angle(bot.LookDirection, point - (bot.Position + Vector3.up * 1.35f));
                EchelonContactStats.Note(m, angle < 18f ? "turnReached" :
                    angle + .25f < m.LastFixedAngle ? "turnCloser" : "turnStalled");
            }
            m.FacingEnemy = target;
            m.FacingPoint = point;
            m.FacingFrame = Time.frameCount;
            m.FacingAt = Time.time;
            m.FacingCommand = m.CommandIssuedTime;
            m.FacingOrder = m.Order;
            m.FacingCombatOrder = m.CombatOrder;
        }

        // The fixed step can run before the next escort tick. Reissue only the
        // last verified solution from our own physics callback.
        // No aim ticks, trigger input, rotations or native target writes here.
        private static bool CurrentCombatFacing(EchelonMemberState m)
        {
            if (m == null || !m.HasAimPoint || !m.IsAlive || m.IsDowned || m.IsBagOpenByCommander || m.HoldFire ||
                unchecked((uint)(Time.frameCount - m.FacingFrame)) > 1u ||
                m.FacingFrame != m.LastAimUpdateFrame ||
                !(Time.time >= m.FacingAt && Time.time - m.FacingAt <= .08f) ||
                m.FacingCommand != m.CommandIssuedTime || m.FacingOrder != m.Order ||
                m.FacingCombatOrder != m.CombatOrder || Time.time < m.GrenadeBusyUntil ||
                IsMemberThrowingGrenadeNow(m) || EmergencyRegroupPending(m) ||
                (m.HasUrgentRescueTask && m.IsPrimaryRescuer) ||
                (m.ReturnFire && Time.time - LastSquadHitTime > 8f)) return false;
            var bot = m.BotOwner;
            var target = m.FacingEnemy;
            if (bot == null || target == null || !Gfl2Ref.Same(target, m.TrackingEnemy) ||
                bot.Steering == null || bot.Steering._blockSteering || bot.LookedTransform != null ||
                !Gfl2Ref.Same(bot.Memory?.GoalEnemy, target) || !target.IsVisible ||
                target.Person?.HealthController?.IsAlive != true || IsPlayerDowned(target.Person) ||
                IsForbiddenNeutralTarget(target.Person) || bot.BotsGroup?.IsAlly(target.Person) == true ||
                LostMarkedHostility(m, target) || !ValidBearing(m.FacingPoint) ||
                !AtContact(m.LastAimPoint, target.CurrPosition) || bot.Medecine?.Using == true ||
                bot.DoorOpener?.Interacting == true || bot.WeaponManager?.Selector?.IsWeaponReady != true ||
                bot.WeaponManager?.HaveBullets != true || bot.WeaponManager.Reload?.Reloading == true)
                return false;
            return true;
        }

        private static bool CurrentCueFacing(EchelonMemberState m, out Vector3 cuePoint)
        {
            cuePoint = default;
            if (m == null || m.HasAimPoint || !m.IsAlive || m.IsDowned || m.IsBagOpenByCommander || m.HoldFire ||
                m.Cycle.OwnsCurrentOrPriorAttention(Time.frameCount) || Time.time >= m.CueUntil || m.CommandIssuedTime > m.CueUntil - 0.1801f ||
                Time.time < m.GrenadeBusyUntil || IsMemberThrowingGrenadeNow(m) ||
                EmergencyRegroupPending(m) || (m.HasUrgentRescueTask && m.IsPrimaryRescuer) ||
                (m.ReturnFire && Time.time - LastSquadHitTime > 8f) || !ValidBearing(m.ContactCue))
                return false;
            var bot = m.BotOwner;
            if (bot == null || bot.Steering == null || bot.Steering._blockSteering || bot.LookedTransform != null ||
                bot.Medecine?.Using == true || bot.DoorOpener?.Interacting == true)
                return false;
            cuePoint = m.ContactCue;
            return true;
        }

        internal static bool RestoreCombatFacing(EchelonMemberState m)
        {
            if (CurrentCombatFacing(m))
            {
                var bot = m.BotOwner;
                if (bot.Mover?.Sprinting == true)
                {
                    bot.Mover.Sprint(false, false);
                    if (bot.Mover.Sprinting && bot.Mover.HasPathAndNoComplete)
                        EchelonContactStats.Note(m, "sprintHeld");
                }
                m.LastFixedAngle = Vector3.Angle(bot.LookDirection, m.FacingPoint - (bot.Position + Vector3.up * 1.35f));
                m.LastFixedFrame = Time.frameCount;
                bot.Steering.LookToPoint(m.FacingPoint, CombatTurnSpeed(m));
                EchelonContactStats.Note(m, "fixedTurn");
                return true;
            }
            if (!CurrentCueFacing(m, out var cuePoint)) return false;
            var cueBot = m.BotOwner;
            if (cueBot.Mover?.Sprinting == true) cueBot.Mover.Sprint(false, false);
            cueBot.Steering.LookToPoint(cuePoint, CombatTurnSpeed(m));
            var delta = cuePoint - (cueBot.Position + Vector3.up * 1.35f);
            if (ValidBearing(delta) && delta.sqrMagnitude <= 100f)
                cueBot.Steering.SetYByDir(delta.normalized);
            EchelonContactStats.Note(m, "cueTurn");
            return true;
        }

        // Idle/run actions can drop a live aim between two consecutive updates.
        // Protect the still registered native solution across settling, ready waits
        // and active bursts. Loss during target switches or our own resets still executes.
        internal static bool KeepCombatAim(EchelonMemberState m, BotAimingData solver)
        {
            if (solver == null || solver.Status == AimStatus.NoTarget || solver._nextShootRecalc ||
                !CurrentCombatFacing(m) || m.DriftContact != null || m.RetiredContact != null)
                return false;
            var bot = m.BotOwner;
            var target = m.FacingEnemy;
            var aiming = bot.AimingManager?.CurrentAiming;
            var wm = bot.WeaponManager;
            if (aiming == null || !Gfl2Ref.Same(aiming.TryCast<BotAimingData>(), solver) ||
                bot.ShootData == null || wm.ShootController == null ||
                wm.Selector?.IsWeaponReady != true ||
                (!target.CanShoot && !StillExposed(m, target, m.LastAimPoint)) ||
                !RegisteredContact(m, target) || !solver.AimTarget.AttackEnemy ||
                solver.AimTarget.BotToTargetObstacleType != target.GetAimObstacleType() ||
                !MatchesAimPoint(solver.AimTarget.Point, m.LastAimPoint))
                return false;
            if (bot.ShootData.Shooting)
            {
                var muzzle = FireOrigin(bot);
                if (!ClearFiringRay(muzzle, m.LastAimPoint) || bot.ShootData.CheckFriendlyFire(muzzle, m.LastAimPoint))
                    return false;
            }
            EchelonContactStats.Note(m, "aimKept");
            return true;
        }

        private static void RecoverTurn(EchelonMemberState member, Vector3 view, bool drift, bool invalid)
        {
            // A skipped Update, reaction and a partial frame of readiness are not new
            // contacts. Expire a gap by elapsed time, independent of frame rate.
            float now = Time.time;
            if (member.OffAxisFrame == -2 || now < member.LastOffAxisAt || now - member.LastOffAxisAt > .30f)
                member.OffAxisSince = now;
            member.LastOffAxisAt = now;
            member.OffAxisFrame = Time.frameCount;
            if (!ValidBearing(view)) return;
            bool stalled = now - member.OffAxisSince >= .12f;
            if (!invalid && !drift && !stalled) return;
            var steering = member.BotOwner.Steering;
            var direction = view.normalized;
            // LookToPoint has already set horizontal rotation and speed. A
            // second LookToDirection here used to replace it with patrol speed.
            steering?.SetYByDir(direction);
        }
    }
}
