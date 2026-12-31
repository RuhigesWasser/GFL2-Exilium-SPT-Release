using System;
using System.Collections.Generic;
using System.Text;
using EFT;
using EFT.Ballistics;
using HarmonyLib;
using UnityEngine;

namespace Gfl2.Destroyer
{
    // Tracks projectile launch and impact callbacks for escort combat feedback.
    internal static partial class EchelonResponseMetrics
    {
        static partial void ObserveRifleInstall(Harmony harmony);
        static partial void ObserveRifleParent(EchelonMemberState member, Shot shot);
        static partial void ObserveRifleImpact(EchelonMemberState member, Player victim, ShotId id, DamageInfo info);
        static partial void ObserveRiflePump(bool end);
        static partial void ObserveLaunchAngle(EchelonMemberState member, Shot shot);
        static partial void PumpLaunchAngles(bool end);
        static partial void ReadCommanderWait(EchelonMemberState member, ref string stage);
        private static readonly bool Detailed = false;
        private static readonly bool TraceEnabled = false;
        private const float FlightGrace = 3f;
        private static int ownerThread, summaries;
        private static float nextFlush;
        private static bool shotsPatched, hitsPatched;
        internal static bool ObservesLaunches501 => shotsPatched;
        private static readonly List<Window> Windows = new(8);
        private static Window active;
        private static bool OnMainThread => Environment.CurrentManagedThreadId == ownerThread;

        // Only these fixed stage names may reach the log. Offsets and durations use game time.
        private const int Aim = 5, NoLane = 12, NotReady = 13, Close = 20, Ally = 21;
        private const int Ready = 35, AnswerRequest = 36, AnswerAccepted = 37, Solid = 38, Grenade = 39;
        private static readonly Dictionary<string, int> Stages = new(StringComparer.Ordinal)
        {
            ["report"]=0, ["contact"]=1, ["visible"]=2, ["lock"]=3, ["retarget"]=4,
            ["aim"]=Aim, ["request"]=6, ["accepted"]=7, ["rejected"]=8, ["shooting"]=9,
            ["blocked"]=10, ["no_sight"]=11, ["no_lane"]=NoLane, ["not_ready"]=NotReady, ["turn"]=14,
            ["reload"]=15, ["cooldown"]=16, ["hold"]=17, ["rescue"]=18, ["busy"]=19,
            ["close"]=Close, ["ally"]=Ally, ["lost_goal"]=22, ["regroup"]=23, ["native_override"]=24,
            ["aim_reset"]=25, ["no_contact"]=26, ["down"]=27, ["bag"]=28,
            ["medic"]=29, ["melee"]=30, ["tactic"]=31, ["order"]=32, ["assigned"]=33, ["inactive"]=34,
            ["ready"]=Ready, ["answer_request"]=AnswerRequest, ["answer_accepted"]=AnswerAccepted, ["solid"]=Solid,
            ["grenade"]=Grenade
        };

        // Count each observation at most once per seat/frame. A missing previous
        // sight and a later rejection can both be true. Never add them as waits.
        private sealed class AnswerFrames
        {
            private static readonly string[] Labels = {
                "sample", "other", "noTarget", "postLost", "notReady", "turn", "badSolution",
                "offAxis", "gunAway", "drift", "ally", "solid", "noLane", "noSight", "reload",
                "cooldown", "busy", "stale", "lostGoal", "recalc", "resumed", "nonCombat",
                "lostPoint", "lostObstacle", "rejected"
            };
            private static readonly Dictionary<string, int> Indices = new(StringComparer.Ordinal);
            static AnswerFrames()
            {
                for (int i = 0; i < Labels.Length; ++i) Indices.Add("answer_" + Labels[i], i);
            }
            private readonly int[] counts = new int[Labels.Length];
            private float frame, at;
            private uint seen;
            private bool direct;

            internal static void Note(Seat seat, string key, float stamp, float now)
            {
                if (!Indices.TryGetValue(key, out int index)) return;
                var row = seat.Answers;
                if (index < 2)
                {
                    // Only sample/other carry a frame number in Mark's optional
                    // argument. They never enter the angle or dwell-time tables.
                    if (row == null) seat.Answers = row = new AnswerFrames();
                    if (row.frame != stamp || row.at != now) row.seen = 0;
                    row.frame = stamp;
                    row.at = now;
                    row.direct = index == 0;
                }
                else if (row == null || !row.direct || row.at != now) return;
                uint bit = 1u << index;
                if ((row.seen & bit) != 0) return;
                row.seen |= bit;
                ++row.counts[index];
            }

            internal void Append(StringBuilder b)
            {
                for (int i = 0; i < Labels.Length; ++i)
                    if (i < 2 || counts[i] != 0) b.Append(' ').Append(Labels[i]).Append('=').Append(counts[i]);
            }
        }

        private sealed class Window
        {
            internal int Id, Hits;
            internal IPlayer Attacker;
            internal float Start, End;
            internal readonly List<Seat> Seats = new(4);

            internal Seat Find(EchelonMemberState member)
            {
                for (int i = 0; i < Seats.Count; ++i)
                    if (ReferenceEquals(Seats[i].Member, member)) return Seats[i];
                return null;
            }
        }

        private sealed class Seat
        {
            internal readonly EchelonMemberState Member;
            internal readonly int Number;
            internal readonly EchelonOrder Order;
            internal readonly int[] Count = new int[Stages.Count];
            internal readonly int[] First = new int[Stages.Count];
            internal readonly int[] Ms = new int[Stages.Count];
            internal int Current = -1, Since;
            internal AnswerFrames Answers;
            internal bool Answering;
            internal int PreNotReady, PreAlly, PreSolid;
            private int prePhase = -1;
            internal int Total, Aimed, HitAttacker, AimedHits, HitOther, Unlinked, UnknownImpact, Evictions;
            internal int FirstLaunch = -1, FirstAimed = -1, FirstHit = -1, FirstOther = -1;
            internal int FirstAngle = -1, BestAngle = -1, MuzzleError = -1, FirstPelletHit = -1;

            internal Seat(EchelonMemberState member)
            {
                Member = member;
                Number = member.Seat;
                Order = member.Order;
                Array.Fill(First, -1);
            }

            // The first shot at a different enemy must not close this interval. At teardown
            // At(-1, ...) also charges the last unfinished wait if there was no aimed shot.
            internal void ChargeBeforeLaunch(int at)
            {
                if (FirstAimed >= 0 || prePhase < 0) return;
                int elapsed = Math.Max(0, at - Since);
                if (prePhase == NotReady) PreNotReady += elapsed;
                else if (prePhase == Ally) PreAlly += elapsed;
                else if (prePhase == Solid) PreSolid += elapsed;
            }

            internal void At(int phase, int at)
            {
                int before = phase == Solid || (Answering && (phase == NotReady || phase == Ally)) ? phase : -1;
                // Keep the original full-window no_lane aggregate for existing log readers.
                if (phase == Solid) phase = NoLane;
                if (Current == phase && prePhase == before) return;
                ChargeBeforeLaunch(at);
                if (Current >= 0) Ms[Current] += Math.Max(0, at - Since);
                Current = phase;
                prePhase = before;
                Since = at;
            }
        }

        // Retain only recent links, including shots still in flight when the attacker changes.
        // ShotId is scoped by shooter and FireIndex. Neither ammo nor player IDs are logged.
        private struct Flight
        {
            internal Window Window;
            internal Seat Seat;
            internal string Ammo;
            internal int Fragment, FireIndex;
            internal bool Aimed, First, HitAttacker, HitOther;
            internal float LaunchTime;
        }

        private static readonly Flight[] Flights = new Flight[256];
        private static int cursor;

        internal static void Install(Harmony harmony)
        {
            ownerThread = Environment.CurrentManagedThreadId;
            hitsPatched = shotsPatched = false;
            try
            {
                var shoot = AccessTools.DeclaredMethod(typeof(BallisticsCalculator), nameof(BallisticsCalculator.Shoot), new[] {typeof(Shot)});
                harmony.Patch(shoot, postfix: new HarmonyMethod(typeof(EchelonResponseMetrics), nameof(Fired)));
                shotsPatched = true;
            }
            catch (Exception) { WarnMissingHook(); }
            if (!TraceEnabled && !shotsPatched) return;
            try
            {
                var hit = AccessTools.DeclaredMethod(typeof(Player), nameof(Player.ApplyShot));
                harmony.Patch(hit, prefix: new HarmonyMethod(typeof(EchelonResponseMetrics), nameof(BeforeImpact501)),
                    postfix: new HarmonyMethod(typeof(EchelonResponseMetrics), nameof(Impact)));
                hitsPatched = true;
            }
            catch (Exception) { WarnMissingHook(); }
            if (TraceEnabled && shotsPatched && hitsPatched) ObserveRifleInstall(harmony);
        }

        private static void WarnMissingHook()
        {
            try { Rendering.Plugin.Log?.LogWarning("[Escort response] Incomplete projectile observation. Accuracy data unavailable."); }
            catch { } // Never prevent registration of the subsequent trigger safety hooks.
        }

        internal static void Alert(int id, IPlayer attacker)
        {
            if (!TraceEnabled || !OnMainThread || attacker == null) return;
            try
            {
                float now = Time.time;
                if (active == null || id != active.Id || now >= active.End || !Gfl2Ref.Same(active.Attacker, attacker))
                {
                    if (active != null) active.End = Math.Min(active.End, now);
                    if (Windows.Count == 16) FlushFirst(truncated: true);
                    active = new Window { Id = id, Start = now, Attacker = attacker };
                    Windows.Add(active);
                }
                active.Hits++;
                active.End = now + 8f;
                var members = EchelonRuntime.ActiveMembers;
                for (int i = 0; i < members.Count; ++i)
                {
                    var m = members[i];
                    if (m != null && active.Find(m) == null) active.Seats.Add(new Seat(m));
                }
            }
            catch { } // Observations must never affect threat delivery.
        }

        private static int Offset(Window w, float time) => (int)Math.Max(0, (time - w.Start) * 1000f + .5f);

        internal static IPlayer CurrentAttacker(float now) => active != null && now < active.End ? active.Attacker : null;

        internal static void Mark(EchelonMemberState member, string stage, float angle = -1f)
        {
            var w = active;
            if (w == null || !OnMainThread || stage == null) return;
            var seat = w.Find(member);
            if (seat == null) return;
            if (stage == "busy") ReadCommanderWait(member, ref stage);
            if (stage == null) return;
            float now = Time.time;
            if (now >= w.End) return;
            if (!Stages.TryGetValue(stage, out int index))
            {
                if (stage.StartsWith("answer_", StringComparison.Ordinal))
                    AnswerFrames.Note(seat, stage, angle, now);
                return;
            }
            int at = Offset(w, now);
            if (seat.Count[index]++ == 0) seat.First[index] = at;
            if (index == Solid && seat.Count[NoLane]++ == 0) seat.First[NoLane] = at;
            // Only the response target emits aim. A closer alternative emits close first.
            if (index == Aim) seat.Answering = true;
            else if (index == Close) seat.Answering = false;
            if (angle >= 0f && angle <= 180f)
            {
                int tenths = (int)(angle * 10f + .5f);
                if (seat.FirstAngle < 0) seat.FirstAngle = tenths;
                if (seat.BestAngle < 0 || seat.BestAngle > tenths) seat.BestAngle = tenths;
            }
            // Milestones can recur within a waiting state, e.g. aim -> no_lane every frame.
            if ((index >= 6 && index < Ready && index != 25) || index == Solid || index == Grenade) seat.At(index, at);
        }

        private static EchelonMemberState MemberFor(IPlayer player)
        {
            if (player == null) return null;
            var roster = EchelonRuntime.ActiveMembers;
            for (int i = 0; i < roster.Count; ++i)
            {
                var m = roster[i];
                if (m != null && Gfl2Ref.Same(m.Player, player)) return m;
            }
            return null;
        }

        private static void Fired(Shot shot, bool __runOriginal)
        {
            if (!__runOriginal || !OnMainThread || EchelonRuntime.ActiveMembers.Count == 0) return;
            try
            {
                if (shot == null || shot.Parent != null) return;
                var m = MemberFor(shot.Player?.iPlayer);
                if (m == null || !(shot.StartVelocity.sqrMagnitude > .001f)) return;
                float now = Time.time;
                m.Feedback.ParentLaunched501(now);
                m.LastCombatEngageTime = now;
                m.LastAimCreditFrame = -1;
                m.OpeningSpent = true;
                ObserveRifleParent(m, shot);
                EchelonContactStats.Note(m, "pellet");
                EchelonContactStats.NearShot(m, now);
                // A real projectile can invalidate the next aim even with diagnostics disabled.
                ObserveLaunchAngle(m, shot);

                // Record only a direct parent launch. Consult the same tracked
                // entity as the firearm decision; a changed native goal invalidates
                // the link. The token guard still applies to synchronous callbacks.
                if (m.Feedback.FireId != 0 && shot.StartVelocity.sqrMagnitude > .001f)
                {
                    var intended = m.TrackingEnemy?.Person;
                    if (intended != null && Gfl2Ref.Same(intended, m.BotOwner?.Memory?.GoalEnemy?.Person))
                        m.Feedback.Projectile(intended, shot.Ammo?.Id, shot.FireIndex, shot.FragmentIndex,
                            now, m.BotOwner?.ShootData?.Shooting == true);
                }

                var w = active;
                if (w == null || now >= w.End) return;
                var seat = w.Find(m);
                if (seat == null) return;
                var bot = m.BotOwner;
                var target = bot?.Memory?.GoalEnemy;
                bool aimed = Gfl2Ref.Same(target?.Person, w.Attacker);
                int at = Offset(w, now);
                seat.Total++;
                if (seat.FirstLaunch < 0) seat.FirstLaunch = at;
                if (aimed)
                {
                    seat.Aimed++;
                    if (seat.FirstAimed < 0)
                    {
                        seat.ChargeBeforeLaunch(at);
                        seat.FirstAimed = at;
                    }
                }
                var ammo = shot.Ammo?.Id;
                if (string.IsNullOrEmpty(ammo)) { seat.Unlinked++; return; }
                ref Flight previous = ref Flights[cursor];
                if (previous.Window != null && now - previous.LaunchTime <= FlightGrace) previous.Seat.Evictions++;
                Flights[cursor] = new Flight { Window = w, Seat = seat, Ammo = ammo,
                    Fragment = shot.FragmentIndex, FireIndex = shot.FireIndex, Aimed = aimed,
                    First = seat.Total == 1, LaunchTime = now };
                cursor = (cursor + 1) % Flights.Length;
                if (!Detailed || !aimed || seat.MuzzleError >= 0 || !target.IsVisible) return;
                var aiming = bot.AimingManager?.CurrentAiming;
                if (aiming == null) return;
                var offset = aiming.RealTargetPoint - shot.StartPosition;
                if (offset.sqrMagnitude > .001f && shot.StartVelocity.sqrMagnitude > .001f)
                    seat.MuzzleError = (int)(Vector3.Angle(offset, shot.StartVelocity) * 10f + .5f);
            }
            catch { } // Do not surface expired native handles through the ballistics callback.
        }

        // On 5.0.1 the DamageInfo passed to ApplyShot can be a copy whose
        // DidBodyDamage remains zero even on a lethal hit. Measure only the
        // synchronous loss in the same call, after armour and role mitigation.
        // Never read or change health outside the raid thread.
        private static float BodyHealth501(Player victim)
        {
            try
            {
                var health = victim.HealthController;
                if (health != null)
                {
                    float value = health.GetBodyPartHealth(EBodyPart.Common, false).Current;
                    if (value >= 0f && float.IsFinite(value)) return value;
                }
            }
            catch { } // A health controller can be disposed during death.
            return -1f;
        }

        private static void BeforeImpact501(Player __instance, DamageInfo damageInfo, out float __state)
        {
            __state = -1f;
            if (!OnMainThread || __instance == null || EchelonRuntime.ActiveMembers.Count == 0) return;
            try
            {
                if (damageInfo == null || damageInfo.DamageType is not (EDamageType.Bullet or EDamageType.Blunt)) return;
                if (!__instance.IsYourPlayer && MemberFor(__instance) == null && MemberFor(damageInfo.Player?.iPlayer) == null)
                    return;
                __state = BodyHealth501(__instance);
            }
            catch { }
        }

        private static void Impact(Player __instance, DamageInfo damageInfo, ShotId shotId,
            PlayerHitInfo __result, bool __runOriginal, float __state)
        {
            if (!__runOriginal || !OnMainThread || __result == null || __instance == null ||
                (EchelonRuntime.ActiveMembers.Count == 0 && !TraceEnabled)) return;
            try
            {
                if (damageInfo == null || (damageInfo.DamageType != EDamageType.Bullet && damageInfo.DamageType != EDamageType.Blunt)) return;
                var owner = damageInfo.Player?.iPlayer;
                if (owner == null) return;
                var member = MemberFor(owner);
                if (member == null && !__instance.IsYourPlayer && MemberFor(__instance) == null) return;
                float after = __state > 0f ? BodyHealth501(__instance) : -1f;
                float reported = damageInfo.DidBodyDamage;
                // A measured zero (e.g. transparent armour) wins over estimated
                // damage. A missing sample with no positive receipt is unknown.
                float body = after >= 0f ? Math.Max(0f, __state - after) :
                    reported > 0f && float.IsFinite(reported) ? reported : -1f;
                SettledImpact501(__instance, damageInfo, shotId, body);
                if (!TraceEnabled) return;
                ObserveRifleImpact(member, __instance, shotId, damageInfo);
                if (member != null) EchelonContactStats.Note(member, "hit");
                if (Windows.Count == 0) return;
                string ammo = shotId?._ammoId;
                int fragment = shotId?._fragmentIndex ?? -1, index = damageInfo.FireIndex;
                int match = -1;
                if (!string.IsNullOrEmpty(ammo))
                {
                    for (int i = 0; i < Flights.Length; ++i)
                    {
                        ref Flight f = ref Flights[i];
                        if (f.Window == null || f.FireIndex != index || f.Fragment != fragment || f.Ammo != ammo ||
                            !Gfl2Ref.Same(f.Seat.Member.Player, owner)) continue;
                        // Never attribute ambiguous hits to the newest alert by default.
                        if (match >= 0) { match = -1; break; }
                        match = i;
                    }
                }
                if (match < 0)
                {
                    var unknown = active?.Find(member);
                    if (unknown != null) unknown.UnknownImpact++;
                    return;
                }
                ref Flight flight = ref Flights[match];
                var seat = flight.Seat;
                int at = Offset(flight.Window, Time.time);
                // Each projectile can hit several colliders, or pass through to another player.
                // Count at most one hit per category, never add them to derive a probability.
                if (Gfl2Ref.Same(flight.Window.Attacker, __instance))
                {
                    if (flight.HitAttacker) return;
                    flight.HitAttacker = true;
                    seat.HitAttacker++;
                    if (flight.Aimed) seat.AimedHits++;
                    if (flight.First) seat.FirstPelletHit = at;
                    if (seat.FirstHit < 0) seat.FirstHit = at;
                }
                else if (!flight.HitOther)
                {
                    flight.HitOther = true;
                    seat.HitOther++;
                    if (seat.FirstOther < 0) seat.FirstOther = at;
                }
            }
            catch { }
        }

        // Stable managed observation point, including zero-loss contacts and
        // missing measurements. Never treat contact alone as a damaging hit.
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static void SettledImpact501(Player victim, DamageInfo damageInfo, ShotId shotId, float body)
        {
            if (!(body > 0f) || !float.IsFinite(body) || shotId == null) return;
            var member = MemberFor(damageInfo.Player?.iPlayer);
            if (member != null && member.Feedback.FireId != 0)
                member.Feedback.Impact(victim, shotId._ammoId, damageInfo.FireIndex, shotId._fragmentIndex, Time.time);
        }

        internal static void Tick()
        {
            if (!OnMainThread || !TraceEnabled) return;
            float now = Time.time;
            if (now < nextFlush) return;
            nextFlush = now + .25f;
            ObserveRiflePump(false);
            PumpLaunchAngles(false);
            EchelonContactStats.Tick(now);
            if (active != null && now >= active.End) active = null;
            while (Windows.Count > 0 && now >= Windows[0].End + FlightGrace)
                FlushFirst(truncated: false);
        }

        internal static void Reset()
        {
            ObserveRiflePump(true);
            PumpLaunchAngles(true);
            EchelonContactStats.Flush();
            EchelonContactStats.Reset();
            while (Windows.Count > 0) FlushFirst(truncated: true);
            active = null;
            nextFlush = 0f;
            summaries = cursor = 0;
            Array.Clear(Flights, 0, Flights.Length);
        }

        private static void FlushFirst(bool truncated)
        {
            var w = Windows[0];
            Windows.RemoveAt(0);
            if (ReferenceEquals(w, active)) active = null;
            for (int i = 0; i < Flights.Length; ++i)
                if (ReferenceEquals(Flights[i].Window, w)) Flights[i] = default;
            try
            {
                // A hard per-raid cap also bounds rapid alternating-attacker traffic.
                int limit = Detailed ? 128 : 24;
                if (summaries++ >= limit)
                {
                    if (summaries == limit + 1) Rendering.Plugin.Log?.LogInfo("[Escort response] Summary limit reached.");
                    return;
                }
                var line = new StringBuilder(384);
                line.Append("[Escort response] alert=").Append(w.Id).Append(" hits=").Append(w.Hits)
                    .Append(" ms=").Append(Offset(w, Math.Min(Time.time, w.End)));
                if (!shotsPatched || !hitsPatched) line.Append(" hooks_incomplete");
                if (truncated) line.Append(" partial");
                foreach (var s in w.Seats)
                {
                    s.At(-1, Offset(w, Math.Min(Time.time, w.End)));
                    line.Append(" | seat=").Append(s.Number)
                        .Append(" lock/aim/fire/aimed/hitMs=").Append(s.First[3]).Append('/').Append(s.First[5])
                        .Append('/').Append(s.FirstLaunch).Append('/').Append(s.FirstAimed).Append('/').Append(s.FirstHit)
                        .Append(" req/ok=").Append(s.Count[6]).Append('/').Append(s.Count[7])
                        .Append(" pellets=").Append(s.Total).Append(" vs=").Append(s.AimedHits).Append('/').Append(s.Aimed)
                        .Append(" hit/other=").Append(s.HitAttacker).Append('/').Append(s.HitOther)
                        .Append(" firstPelletHitMs=").Append(s.FirstPelletHit)
                        .Append(" override/lost/reset=").Append(s.Count[24]).Append('/').Append(s.Count[22]).Append('/').Append(s.Count[25]);
                    if (s.Evictions > 0) line.Append(" linkEvictions=").Append(s.Evictions);
                    if (s.Unlinked > 0 || s.UnknownImpact > 0)
                        line.Append(" unmatched=").Append(s.Unlinked).Append('/').Append(s.UnknownImpact);
                    line.Append(" ready/req/okMs=").Append(s.First[Ready]).Append('/').Append(s.First[AnswerRequest])
                        .Append('/').Append(s.First[AnswerAccepted])
                        .Append(" preAimedMs(not_ready/ally/solid)=").Append(s.PreNotReady).Append('/')
                        .Append(s.PreAlly).Append('/').Append(s.PreSolid);
                    bool firstWait = true;
                    foreach (var kv in Stages)
                    {
                        int i = kv.Value;
                        if (i < 8 || i == 9 || s.Ms[i] == 0) continue;
                        line.Append(firstWait ? " wait=" : ",").Append(kv.Key).Append('/').Append(s.Ms[i]);
                        firstWait = false;
                    }
                    if (!Detailed) continue;
                    line.Append(" order=").Append((int)s.Order).Append(" otherMs=").Append(s.FirstOther)
                        .Append(" angle10(first/best/muzzle)=").Append(s.FirstAngle).Append('/').Append(s.BestAngle)
                        .Append('/').Append(s.MuzzleError).Append(" firstMs/count/dwellMs");
                    foreach (var kv in Stages)
                    {
                        int i = kv.Value;
                        if (s.Count[i] != 0) line.Append(' ').Append(kv.Key).Append('=').Append(s.First[i])
                            .Append('/').Append(s.Count[i]).Append('/').Append(s.Ms[i]);
                    }
                }
                Rendering.Plugin.Log?.LogInfo(line.ToString());
                // Keep the legacy line and its parser unchanged. Omitted reasons
                // are zero. Reuse the original per-attacker request/accept counts.
                StringBuilder answer = null;
                foreach (var s in w.Seats)
                {
                    if (s.Answers == null) continue;
                    answer ??= new StringBuilder(384).Append("[Escort answer] alert=").Append(w.Id)
                        .Append(" partial=").Append(truncated ? 1 : 0);
                    answer.Append(" | seat=").Append(s.Number);
                    s.Answers.Append(answer);
                    answer.Append(" req/ok=").Append(s.Count[AnswerRequest]).Append('/').Append(s.Count[AnswerAccepted]);
                }
                if (answer != null) Rendering.Plugin.Log?.LogInfo(answer.ToString());
            }
            catch { } // Logging cannot change simulation or teardown.
        }
    }
}
