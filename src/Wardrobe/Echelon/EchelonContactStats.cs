using System;
using System.Collections.Generic;
using System.Text;
using EFT;
using UnityEngine;

namespace Gfl2.Destroyer
{
    // Cumulative, per-seat observations across the raid, including periods without a commander alert.
    // Game-thread only. Target references are scoped to short observations, never serialized.
    internal static partial class EchelonContactStats
    {
        static partial void ObserveRifleRequest(EchelonMemberState member, string stage);
        private static readonly string[] Stages =
        {
            "probe", "hostile", "clear", "repair", "cue", "native", "lock", "lane",
            "aim", "request", "accepted", "pellet", "hit", "error", "reverse", "focus", "other",
            "retainWarn", "retainNeutral", "lostStatus", "lostPoint", "lostObstacle", "lostAim",
            "defRetain", "defMissing", "defHidden", "defVisible", "defRedirect", "defHeld", "aimDrift",
            "solid", "openPart", "solidLate", "noNativeTarget", "nonCombatAim", "resumedAim", "repointedGoal",
            "track", "hold", "rescue", "no_lane", "no_sight", "blocked", "not_ready", "turn", "reload",
            "cooldown", "rejected", "ally", "lost_goal", "shooting",
            "markMissing", "markBlind", "markWatch", "markBlocked", "markReady",
            "groupLost", "personalLost", "fieldReject", "eyeBlocked", "teamCue", "initiative",
            "retainFocus", "retainInitiative", "nativeLaneClosed", "policyClosed", "weaponMissing",
            "step", "stepFailed", "stepWalking", "stand", "swapLane", "openingAim", "weaponBusy",
            "medDispatch", "medAbort", "medBlocked", "medStall", "medTreat", "medCooldown", "medExhausted", "medCommander",
            "badSolution", "offAxis", "gunAway", "realign", "sainHeading", "staleHeading", "staleContact", "launchDrift",
            "fixedTurn", "nativeClosed", "partLane", "partBlocked", "aimKept",
            "turnReached", "turnCloser", "turnStalled", "sprintHeld",
            "advance", "screen", "seekLane", "support", "pursuitReturn", "pursuitStalled", "sainTurn",
            "triggerCooldown", "cueTurn", "solidRecover", "nativeAimSkip", "nativeShootSkip",
            "sainStepPlan", "sainStepChanged", "sainRoutePlan", "sainRouteChanged", "doorWait", "doorTimeout",
            "heard", "heardLook", "keepEffective", "recheckRefused", "nearOverride",
            "heardStep", "heardGun", "heardQuiet", "heardVoice", "heardNear",
            "heardSquad", "squadSound", "heardFar",
            "searchSound", "searchSight", "searchShared", "searchGo", "searchProgress", "searchFound",
            "searchNoPost", "searchDrop", "searchDone", "searchTurn",
            "searchSourceChanged", "searchRecall", "searchRevoked", "searchVeto", "searchInvalid",
            "searchOvertaken", "searchRetry", "searchAdvance", "searchCheck", "searchClear", "searchBlind",
            "briefSightLoss", "responseAngle", "responseSearch", "routeRecheck", "resumeLane", "laneOpened",
            "routeMissing", "routeMismatch", "routeSideStep", "routeNoOffer", "routeDeclined",
            "triggerWait", "triggerNoLaunch", "triggerRecover", "triggerRefusalRecover", "triggerCycle",
            "triggerObstructed", "triggerDry", "triggerFault", "sainGunInput", "sainGunHeard",
            "sainStepInput", "sainStepHeard", "searchNoGeometry", "searchMoveDenied",
            "sainSearchPlan", "sainSearchChanged", "searchBackoff", "sainPeekCheck", "sainPeekUsed"
        };
        private static readonly Dictionary<string, int> Index = new(StringComparer.Ordinal);
        private static readonly bool Enabled;
        private static readonly Seat[] Seats = { new(), new(), new(), new() };
        private static bool dirty;
        private static int started, lastSummary, snapshots;

        private sealed class Seat
        {
            internal readonly int[] Counts = new int[Stages.Length];
            internal bool Seen;
            internal float LockTime = -1f;
            internal int DelayMs = -1;
            internal Encounter Near;
            internal int Samples;
            internal float NextSample;
        }

        // One sampled contact per seat. A sight probe is not proof of visibility or a firing lane.
        private sealed class Encounter
        {
            internal EchelonMemberState Member;
            internal IPlayer Target;
            internal float Start, LastSeen;
            internal string Origin, StartMode, Mode;
            internal int RangeDm, Lock = -1, Aim = -1, Request = -1, Accepted = -1, Fired = -1, Unmatched;
            internal readonly int[] Counts = new int[Stages.Length];
            internal int Ms(float now) => (int)Math.Max(0f, (now - Start) * 1000f + .5f);
        }

        private const float Duration = 3f, LostAfter = .75f;
        private const int SampleLimit = 24;

        private static string Mode(EchelonMemberState m, IPlayer target, float now)
        {
            bool focus = m.CombatOrder == EchelonCombatOrderType.FocusFire && now < m.CombatOrderUntil &&
                Gfl2Ref.Same(m.FocusTargetPlayer, target);
            var attacker = EchelonResponseMetrics.CurrentAttacker(now);
            if (attacker != null && Gfl2Ref.Same(attacker, target)) return focus ? "focus+response" : "response";
            return focus ? "focus" : attacker != null ? "otherAlert" : "normal";
        }

        private static void Begin(Seat seat, EchelonMemberState member, IPlayer target, float distance, float now, string origin)
        {
            if (seat.Samples >= SampleLimit || now < seat.NextSample) return;
            string mode = Mode(member, target, now);
            seat.Near = new Encounter { Member = member, Target = target, Origin = origin, Start = now,
                LastSeen = now, StartMode = mode, Mode = mode, RangeDm = (int)(10f * distance + .5f) };
            ++seat.Samples;
        }

        internal static void Near(EchelonMemberState member, IPlayer nearest, float squaredDistance)
        {
            if (!Enabled || member == null || nearest == null || !(squaredDistance >= 0 && squaredDistance <= 100f)) return;
            try
            {
                if (member.Seat < 1 || member.Seat > Seats.Length) return;
                var seat = Seats[member.Seat - 1];
                float now = Time.time;
                if (seat.Near is Encounter w)
                {
                    if (Expired(seat, w, now)) return;
                    if (ReferenceEquals(w.Member, member) && Gfl2Ref.Same(w.Target, nearest))
                    {
                        w.LastSeen = now;
                        return;
                    }
                    // Another probe may run while this seat is engaging its marked enemy.
                    if (w.Lock >= 0 && ReferenceEquals(w.Member, member)) return;
                    End(seat, now, "changed");
                }
                Begin(seat, member, nearest, (float)Math.Sqrt(squaredDistance), now, "probe");
            }
            catch { }
        }

        internal static void NearLock(EchelonMemberState member, EnemyInfo target)
        {
            if (!Enabled || member == null || member.Seat < 1 || member.Seat > Seats.Length) return;
            try
            {
                var seat = Seats[member.Seat - 1];
                if (seat.Samples >= SampleLimit && seat.Near == null) return;
                float now = Time.time;
                if (seat.Near == null && now < seat.NextSample) return;
                var enemy = target?.Person;
                if (seat.Near is Encounter prev)
                {
                    if (Expired(seat, prev, now)) return;
                    if (enemy == null || !ReferenceEquals(prev.Member, member) || !Gfl2Ref.Same(prev.Target, enemy))
                        End(seat, now, enemy == null ? "lost" : "switched");
                }
                if (enemy == null) return;
                if (seat.Near == null)
                {
                    float range = target.Distance;
                    if (!(range > 0f && range <= 10f) || !target.IsVisible) return;
                    Begin(seat, member, enemy, range, now, "lock");
                }
                var w = seat.Near;
                if (w == null) return;
                if (w.Lock < 0)
                {
                    w.Lock = w.Ms(now);
                    w.Mode = Mode(member, enemy, now);
                }
                if (target.IsVisible) w.LastSeen = now;
            }
            catch { }
        }

        // Invoked exclusively for a real parent projectile. This does not assert a hit.
        internal static void NearShot(EchelonMemberState member, float now)
        {
            if (!Enabled || member == null || member.Seat < 1 || member.Seat > Seats.Length) return;
            try
            {
                var seat = Seats[member.Seat - 1];
                var w = seat.Near;
                if (w == null || w.Fired >= 0 || Expired(seat, w, now)) return;
                if (w.Lock < 0 || !ReferenceEquals(w.Member, member) ||
                    !Gfl2Ref.Same(w.Target, member.TrackingEnemy?.Person) ||
                    !Gfl2Ref.Same(w.Target, member.BotOwner?.Memory?.GoalEnemy?.Person))
                {
                    ++w.Unmatched;
                    return;
                }
                w.Mode = Mode(member, w.Target, now);
                w.Fired = w.Ms(now);
                // Shoot() may synchronously launch before returning its accepted flag.
            }
            catch { }
        }

        private static bool Expired(Seat seat, Encounter w, float now)
        {
            string result = w.Fired >= 0 ? "fired" : w.Member.HoldFire ? "hold" :
                w.Member.HasUrgentRescueTask && w.Member.IsPrimaryRescuer ? "rescue" :
                now - w.LastSeen > LostAfter ? "lost" : now - w.Start >= Duration ? "timeout" : null;
            if (result == null) return false;
            End(seat, now, result);
            return true;
        }

        internal static void Tick(float now)
        {
            if (!Enabled) return;
            foreach (var seat in Seats)
                if (seat.Near is Encounter w) Expired(seat, w, now);
        }

        private static void End(Seat seat, float now, string reason)
        {
            var w = seat.Near;
            seat.Near = null;
            seat.NextSample = now + .5f;
            try
            {
                var line = new StringBuilder(256);
                line.Append("[Escort near] seat=").Append(w.Member.Seat).Append(" sample=").Append(seat.Samples)
                    .Append(" origin=").Append(w.Origin).Append(" mode=").Append(w.StartMode).Append('/').Append(w.Mode)
                    .Append(" dm=").Append(w.RangeDm).Append(" end=").Append(w.Fired >= 0 ? "fired" : reason)
                    .Append(" ms=").Append(w.Ms(now)).Append(" lock/aim/req/ok/fireMs=").Append(w.Lock)
                    .Append('/').Append(w.Aim).Append('/').Append(w.Request).Append('/').Append(w.Accepted).Append('/').Append(w.Fired)
                    .Append(" unmatchedShots=").Append(w.Unmatched);
                for (int i = 0; i < Stages.Length; ++i)
                    if (w.Counts[i] > 0) line.Append(' ').Append(Stages[i]).Append('=').Append(w.Counts[i]);
                Rendering.Plugin.Log?.LogInfo(line.ToString());
            }
            catch { }
        }

        static EchelonContactStats()
        {
            Enabled = false;
            for (int i = 0; i < Stages.Length; ++i) Index.Add(Stages[i], i);
            Reset();
        }

        internal static void Reset()
        {
            foreach (var seat in Seats)
            {
                Array.Clear(seat.Counts, 0, seat.Counts.Length);
                seat.Seen = false;
                seat.LockTime = -1f;
                seat.DelayMs = -1;
                seat.Near = null;
                seat.Samples = 0;
                seat.NextSample = 0f;
            }
            dirty = false;
            snapshots = 0;
            started = lastSummary = Environment.TickCount;
        }

        internal static void Note(EchelonMemberState member, string stage)
        {
            if (!Enabled || member == null || stage == null) return;
            if (stage is "request" or "accepted" or "rejected") ObserveRifleRequest(member, stage);
            int number = member.Seat;
            if (number < 1 || number > Seats.Length) return;
            try
            {
                var seat = Seats[number - 1];
                if (!Index.TryGetValue(stage, out int index)) index = Index["other"];
                ++seat.Counts[index];
                seat.Seen = dirty = true;
                if (seat.Near is Encounter w && ReferenceEquals(w.Member, member) && w.Lock >= 0 &&
                    (w.Fired < 0 || stage == "accepted" || stage == "rejected"))
                {
                    int at = w.Ms(Time.time);
                    if (stage == "aim" && w.Aim < 0) w.Aim = at;
                    if (stage == "request" && w.Request < 0) w.Request = at;
                    if (stage == "accepted" && w.Accepted < 0) w.Accepted = at;
                    if (index >= Index["track"] || stage is "lane" or "solid" or "solidLate" or "lostAim"
                        or "lostStatus" or "noNativeTarget" or "nonCombatAim" or "resumedAim" or "repointedGoal")
                        ++w.Counts[index];
                }
                // First actual pellet after the first lock, possibly against a different target.
                // A hit is an impact callback, not a deduplicated projectile or a confirmed kill.
                if (stage == "lock" && seat.LockTime < 0f) seat.LockTime = Time.time;
                if (stage == "pellet" && seat.LockTime >= 0f && seat.DelayMs < 0)
                    seat.DelayMs = (int)Math.Max(0f, (Time.time - seat.LockTime) * 1000f + .5f);

                int now = Environment.TickCount;
                if (snapshots < 24 && unchecked((uint)(now - lastSummary)) >= 60000u)
                {
                    ++snapshots;
                    lastSummary = now;
                    Write(now, false);
                }
            }
            catch { } // Observations may not interrupt combat or projectile handling.
        }

        internal static void Flush()
        {
            foreach (var seat in Seats)
                if (seat.Near != null) End(seat, Time.time, "partial");
            if (!dirty && snapshots == 0) return;
            try { Write(Environment.TickCount, true); }
            catch { }
            snapshots = 0;
        }

        private static void Write(int now, bool final)
        {
            var line = new StringBuilder(960);
            line.Append("[Escort contact] cumulative=").Append(final ? "final" : "periodic")
                .Append(" elapsedMs=").Append(unchecked((uint)(now - started)));
            for (int i = 0; i < Seats.Length; ++i)
            {
                var seat = Seats[i];
                if (!seat.Seen) continue;
                line.Append(" | seat=").Append(i + 1);
                for (int j = 0; j < Stages.Length; ++j)
                    line.Append(' ').Append(Stages[j]).Append('=').Append(seat.Counts[j]);
                line.Append(" firstPelletAfterLockMs=").Append(seat.DelayMs);
            }
            Rendering.Plugin.Log?.LogInfo(line.ToString());
            dirty = false;
        }
    }
}
