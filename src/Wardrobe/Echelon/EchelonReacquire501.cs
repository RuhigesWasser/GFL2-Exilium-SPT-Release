using EFT;
using UnityEngine;

namespace Gfl2.Destroyer
{
    public static partial class EchelonRuntime
    {
        // Save the exposed point, including its height. A shared report may later
        // change EnemyLastPosition, but cannot move a personally witnessed corner.
        private static void RememberWatchPoint(EchelonMemberState m, EnemyInfo target, Vector3 point)
        {
            ref var w = ref m.Watch;
            float now = Time.time;
            var role = RoleOf(m);
            if (!m.Mind.Begin(m, role, now) || target?.IsVisible != true ||
                !OrdinaryCornerWatch(m, role) || !ValidBearing(point) || WatchInterrupted(m, m.BotOwner, now))
            {
                w.Cancelled = true;
                m.Mind.ForgetSight();
                return;
            }
            if (w.Lost || w.Cancelled) m.Mind.ForgetSight();
            if (w.Cancelled || !Gfl2Ref.Same(w.Contact, target) || w.CommandAt != m.CommandIssuedTime ||
                w.Order != m.Order || w.Role != role || w.ReturnFire != m.ReturnFire)
                w = default;
            m.Mind.See(target, point, now);
            w.Contact = target;
            w.Order = m.Order;
            w.CommandAt = m.CommandIssuedTime;
            w.ReturnFire = m.ReturnFire;
            w.Role = role;
            w.SeenAt = now;
            w.Point = point;
            w.Lost = false;
        }

        private static bool OrdinaryCornerWatch(EchelonMemberState m, EchelonRole role) =>
            m.Lock == EchelonLock.None && !m.HasSniperPriorityZone && role != EchelonRole.Melee &&
            (m.Order == EchelonOrder.HoldPosition || m.Order == EchelonOrder.Follow ||
             m.Order == EchelonOrder.MoveToPoint);

        // Apply these vetoes to the last visible frame as well as to the loss.
        // Finishing a charge, recall or cease-fire cannot revive the old angle.
        private static bool WatchInterrupted(EchelonMemberState m, BotOwner bot, float now) =>
            m.HoldFire || m.HasUrgentRescueTask || m.MedicRequestedUntil > now || m.MeleeChargeUntil > now ||
            m.UrgentRegroupUntil > now || m.LeashRecallActive || m.AssaultPerimeterRecallActive ||
            m.CombatOrder != EchelonCombatOrderType.None || m.TacticalAction != EchelonTacticalActionType.None ||
            bot.WeaponManager?.Selector?.IsWeaponReady != true || bot.WeaponManager.ShootController == null ||
            bot.ShootData?.CanShootByState != true;

        // Called only after target selection, trigger release, sound and commander cues.
        // The caller owns steering. No movement, aim timer, sight or target writes here.
        private static bool TryWatchLastContact(EchelonMemberState m, BotOwner bot, EchelonRole role, out Vector3 point)
        {
            point = default;
            ref var w = ref m.Watch;
            if (w.Cancelled) return false;
            var target = bot.Memory?.GoalEnemy;
            if (target == null && w.Contact == null) return false;
            // Any interruption consumes this observation. Only fresh sight can arm it again.
            w.Cancelled = true;
            float now = Time.time;
            if (!m.Mind.Begin(m, role, now) || target == null || target.Person?.HealthController?.IsAlive != true ||
                IsForbiddenNeutralTarget(target.Person) || IsPlayerDowned(target.Person) ||
                bot.BotsGroup?.IsAlly(target.Person) == true || !RegisteredContact(m, target))
            {
                // Revoke the underlying evidence as well as the current look.
                // A dead or recycled subject cannot become a later plan's cue.
                m.Mind.ForgetSight();
                w = default;
                w.Cancelled = true;
                return false;
            }
            if (target.IsVisible || WatchInterrupted(m, bot, now) ||
                bot.Memory.IsUnderFire || bot.Medecine?.Using == true || bot.DoorOpener?.Interacting == true ||
                !bot.WeaponManager.HaveBullets || bot.WeaponManager.Reload?.Reloading == true ||
                bot.Steering == null || bot.Steering._blockSteering || bot.LookedTransform != null ||
                m.GrenadeBusyUntil > now || IsMemberThrowingGrenadeNow(m) || EmergencyRegroupPending(m)) return false;

            // Registration proves identity only. Seed a passive watch once from
            // this observer's sight. Shared reports cannot arm, move or renew it.
            if (w.Contact == null)
            {
                if (!target.HaveSeenPersonal) return false;
                float seen = target.PersonalLastSeenTime;
                if (!(seen >= m.CommandIssuedTime && seen <= now && now - seen <= 8f)) return false;
                var memory = target.PersonalLastPos;
                if (!ValidBearing(memory)) return false;
                w.Contact = target;
                w.SeenAt = seen;
                w.Point = memory + Vector3.up * 1.25f;
                m.Mind.See(target, w.Point, seen);
                w.CommandAt = m.CommandIssuedTime;
                w.Order = m.Order;
                w.ReturnFire = m.ReturnFire;
                w.Role = role;
                w.Lost = true;
                w.Offset = default;
            }
            // The journal owns the immutable point and time. Watch only retains
            // sweep progress. A replaced contact or subject cannot inherit a sweep.
            if (!m.Mind.Recall(target, now, out w.Point, out w.SeenAt)) return false;
            float age = now - w.SeenAt;
            if (!Gfl2Ref.Same(w.Contact, target) || w.CommandAt != m.CommandIssuedTime ||
                w.Order != m.Order || w.ReturnFire != m.ReturnFire || w.Role != role ||
                !(age >= 0f && age <= 8f) || m.LastHostileHitAt >= w.SeenAt ||
                CommanderLastHitTime >= w.SeenAt) return false;
            var from = bot.Position + Vector3.up * 1.25f;
            var delta = w.Point - from;
            if (!(delta.sqrMagnitude <= 58f * 58f)) return false;

            if (!w.Lost)
            {
                // Compare two losses, not the first frame of a potentially long reappearance.
                w.Repeated = ValidBearing(w.PreviousCorner) && w.SeenAt >= w.PreviousLossAt &&
                    w.SeenAt - w.PreviousLossAt < 3f && (w.PreviousCorner - w.Point).sqrMagnitude < 2.25f;
                w.PreviousCorner = w.Point;
                w.PreviousLossAt = w.SeenAt;
                w.Lost = true;
                delta.y = 0f;
                // The same shallow angle at short range, capped at one metre.
                var side = new Vector3(-delta.z, 0f, delta.x);
                if (m.Mind.CrossedOpposite(side)) side = side * -1f;
                w.Offset = side.sqrMagnitude < 9f ? default :
                    side.sqrMagnitude > 100f ? side.normalized : side * .1f;
            }
            w.Cancelled = false;
            point = w.Point;

            // One pass per loss. Watch a repeated peek longer before checking its sides.
            // Use absolute sight age so a missed update cannot restart an expired pass.
            float sweep = age - (w.Repeated ? .75f : .30f);
            if (sweep >= 0f && sweep < .5f)
                point += w.Offset * (sweep < .25f ? 1f : -1f);
            return true;
        }

        // Called before an observation request enters the per-frame arbitration.
        // Sound, a gunshot report and a sector probe never become personal sight.
        private static bool ReceiveClue501(EchelonMemberState m, LookSource501 source, ref Vector3 point, EnemyInfo contact)
        {
            if (source != LookSource501.Cue && source != LookSource501.CloseSound && source != LookSource501.Impact)
                return true;
            float now = Time.time;
            if (!m.Mind.Begin(m, RoleOf(m), now)) return false;
            if (source == LookSource501.Cue)
                return m.Mind.Probe(m.CueUntil, now, ref point);
            if (source == LookSource501.CloseSound)
            {
                var person = contact?.Person;
                return person?.HealthController?.IsAlive == true && !IsForbiddenNeutralTarget(person) &&
                    !IsPlayerDowned(person) && m.BotOwner?.BotsGroup?.IsAlly(person) != true &&
                    m.Mind.Hear(contact, now, ref point, now < commanderTurnUntil && CanAnswerCommanderHit(m));
            }
            return CanAnswerCommanderHit(m) && m.BotOwner?.BotsGroup?.IsAlly(commanderAttacker) != true &&
                m.Mind.Report(commanderAttacker, commanderResponseId, CommanderLastHitTime,
                    commanderAlertUntil, now, ref point);
        }
    }
}
