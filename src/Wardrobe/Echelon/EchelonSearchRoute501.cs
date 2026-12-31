namespace Gfl2.Destroyer
{
    using System;
    using UnityEngine;
    using UnityEngine.AI;

    public static partial class EchelonRuntime
    {
        private static float SearchRadius501(EchelonRole role) => role switch
        {
            EchelonRole.Vanguard => 30f,
            EchelonRole.Melee => 22f,
            EchelonRole.Defender => 6f,
            EchelonRole.Sniper => 10f,
            _ => 0f
        };

        // bearing is a frozen world-space observation, not a direction or
        // a person's feet. No access to contact memory, movement or fire here.
        private static bool TrySearchPost501(EchelonMemberState m, EchelonRole role, Vector3 origin,
            Vector3 bearing, int turn, int shoulder, float now, out Vector3 goal)
        {
            goal = default;
            float radius = SearchRadius501(role);
            if (radius == 0f || (uint)turn >= 3u || (shoulder != 1 && shoulder != -1) ||
                !float.IsFinite(now) || now < 0f || !float.IsFinite(origin.sqrMagnitude) ||
                !(bearing.sqrMagnitude > .0001f && bearing.sqrMagnitude < float.MaxValue) ||
                m?.Player == null || m.Commander == null || m.BotOwner?.Mover == null ||
                m.Seat < 1 || m.Seat > 4 || !m.IsAlive || m.IsDowned || m.HasUrgentRescueTask ||
                m.IsBagOpenByCommander || m.HoldFire || m.ReturnFire || m.Order != EchelonOrder.Follow ||
                m.LeashRecallActive || m.AssaultPerimeterRecallActive || m.UrgentRegroupUntil > now ||
                m.MedicRequestedUntil > now || m.MeleeChargeUntil > now ||
                m.TacticalAction != EchelonTacticalActionType.None ||
                (m.CombatOrder != EchelonCombatOrderType.None && now < m.CombatOrderUntil) ||
                m.BotOwner.DoorOpener?.Interacting == true || m.BotOwner.Medecine?.Using == true ||
                m.GrenadeBusyUntil > now || m.GrenadeAnimUntil > now || IsMemberThrowingGrenadeNow(m) ||
                EmergencyRegroupPending(m)) return false;

            var here = m.Player.Position;
            var leader = m.Commander.Position;
            var ground = bearing - Vector3.up * 1.25f;
            if (!((here - leader).sqrMagnitude <= radius * radius) || Mathf.Abs(origin.y - here.y) > 1.5f ||
                Mathf.Abs(ground.y - here.y) > 2.2f) return false;

            bool guard = role == EchelonRole.Defender, rifle = role == EchelonRole.Sniper;
            var anchor = guard ? leader : rifle ? origin : here;
            var delta = bearing - anchor;
            delta.y = 0f;
            float distance = delta.magnitude;
            if (!(distance >= .5f && distance < float.MaxValue)) return false;
            var forward = delta.normalized;
            var flank = Vector3.Cross(Vector3.up, forward) * shoulder;
            float standOff = rifle ? 10f : guard ? 1.8f : role == EchelonRole.Melee ? 2.2f : 2.8f;

            // Rank clear angles only. Optional queries use coordinates, never an
            // enemy object. The first legal corner remains the blind fallback.
            var angles = new EchelonPositionPlan501(true);
            Vector3? corner = null;
            Span<Vector3> checkedGoals = stackalloc Vector3[5];
            bool clear = false, peek = false;
            int count = 0;
            for (int i = 0; i < 5; ++i)
            {
                bool wide = i >= 2;
                float depth, lateral;
                if (guard)
                {
                    depth = wide ? 3.15f : 2.15f;
                    lateral = (wide ? 2.45f : 1.65f) + turn * .65f;
                }
                else if (rifle)
                {
                    depth = wide ? -.65f : .25f;
                    lateral = (wide ? 3f : 1.85f) + turn * 2.15f;
                }
                else if (distance <= standOff + 1.5f)
                {
                    // Do not overrun the report when already beside it.
                    depth = Math.Min(0f, distance - standOff) - (wide ? .8f : .15f);
                    lateral = (wide ? 2.65f : 1.55f) + turn * .7f;
                }
                else
                {
                    // Short advances start at the actor's new feet. Retain a
                    // straight probe in narrow corridors and a shallow turn at walls.
                    if (!wide)
                    {
                        depth = turn == 0 ? 5.4f : turn == 1 ? 4.4f : 1.5f;
                        lateral = 1.6f + turn * 1.4f;
                    }
                    else if (turn == 2)
                    {
                        depth = 0f;
                        lateral = 1.6f;
                    }
                    else
                    {
                        depth = i == 2 ? (turn == 0 ? 6.65f : 3.9f) : (turn == 0 ? 2.8f : 1.15f);
                        lateral = i == 2 ? 0f : (turn == 0 ? 3.35f : -4.25f);
                    }
                    depth = Math.Min(depth, distance - standOff);
                }
                var raw = anchor + forward * depth + flank * ((i & 1) == 0 ? lateral : -lateral);
                // At the leash edge a long forward probe can still provide
                // a lateral view. Project before sampling, never after validation.
                if (!guard && !rifle && (raw - leader).sqrMagnitude > radius * radius)
                {
                    raw = Vector3.MoveTowards(leader, raw, radius - .05f);
                    raw.y = here.y;
                }
                // Only retry a blocked angle, never replace an open native post.
                // The next turn already alternates the shoulder. Keep the same
                // reservation, path, floor, role and friendly-lane checks below.
                if (i == 4)
                {
                    if (turn == 0 || clear || !angles.Enabled ||
                        !EchelonSainPeek501.Try(m, here, flank, bearing, out raw)) break;
                }
                if (!NavMesh.SamplePosition(raw, out var hit, .65f, NavMesh.AllAreas)) continue;
                var p = hit.position;
                var leg = p - here;
                var gap = bearing - p;
                gap.y = 0f;
                if (!(leg.sqrMagnitude >= .8f * .8f && (p - leader).sqrMagnitude <= radius * radius &&
                      gap.sqrMagnitude >= standOff * standOff && Mathf.Abs(leg.y) <= .6f) ||
                    (guard && !InDefenderPosition(p, leader, ground)) ||
                    (rifle && ((p - origin).sqrMagnitude > 64f || Vector3.Dot(p - origin, forward) > .8f)) ||
                    (!guard && !rifle && (leg.sqrMagnitude > 7.4f * 7.4f ||
                        (distance > standOff + 1.5f && Vector3.Dot(leg, forward) < -.25f)))) continue;
                bool duplicate = false;
                for (int j = 0; j < count; ++j)
                    if ((checkedGoals[j] - p).sqrMagnitude < .15f * .15f) { duplicate = true; break; }
                if (duplicate) continue;
                checkedGoals[count++] = p;
                if (SearchPostReserved501(m, p, now) ||
                    !SafeCombatWalk(m, here, p, leader, ground, now, role, radius + 1f, in angles, out var crosses, origin))
                    continue;

                // SafeCombatWalk uses the larger combat perimeter for a vanguard.
                // Validate the same full path against the search radius and floor.
                var corners = sharedNavPath.corners;
                bool inside = Mathf.Abs(p.y - origin.y) <= 1.5f;
                for (int j = 0; inside && j < corners.Length; ++j)
                    inside = (corners[j] - leader).sqrMagnitude <= radius * radius &&
                        Mathf.Abs(corners[j].y - origin.y) <= 1.5f && Mathf.Abs(corners[j].y - here.y) <= 1f;
                if (!inside) continue;

                if (Physics.Linecast(p + Vector3.up * 1.6f, bearing, EchelonTacticalSight.SolidMask,
                        QueryTriggerInteraction.Ignore) ||
                    (rifle && Physics.Linecast(p + Vector3.up * 1.35f, bearing, EchelonTacticalSight.SolidMask,
                        QueryTriggerInteraction.Ignore)))
                {
                    if (i < 4) corner ??= p;
                    continue;
                }
                clear = true;
                peek = i == 4;
                if (!angles.WantMore(p, ground, crosses)) break;
            }
            if (angles.Take(out goal, out bool changed))
            {
                if (angles.Enabled)
                {
                    EchelonContactStats.Note(m, "sainSearchPlan");
                    if (changed) EchelonContactStats.Note(m, "sainSearchChanged");
                }
                if (peek) EchelonContactStats.Note(m, "sainPeekUsed");
                return true;
            }
            if (!corner.HasValue) return false;
            goal = corner.Value;
            return true;
        }
    }
}
