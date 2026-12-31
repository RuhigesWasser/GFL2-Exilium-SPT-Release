using EFT;
using UnityEngine;

namespace Gfl2.Destroyer
{
    // A bounded, per-seat journal. One sample per source, no registry, no allocations
    // during pursuit. References identify the observation; they are never queried for
    // a new world position here. Nothing in this journal authorizes a shot.
    internal struct EchelonMind501
    {
        private struct Sample
        {
            internal object Actor;
            internal EnemyInfo Record;
            internal Vector3 Point;
            internal float When, Until;
            internal int Serial;

            internal bool Active(float now) => now >= When && now < Until;
        }

        private BotOwner owner;
        private Player actor;
        private object marked, leader;
        private EchelonOrder order;
        private EchelonCombatOrderType directive;
        private EchelonLock assigned;
        private EchelonRole role;
        private bool returnFire;
        private float issued, lastUpdate;
        private Sample sight, impact, probe, sound, heard, exposure;
        // Keep the two most recent footfall sources even if a different sound
        // wins the current investigation in between the EFT and SAIN callbacks.
        private struct StepStamp
        {
            internal object Person;
            internal Vector3 Point;
            internal float At;
            internal bool Same(float now, object actor, Vector3 point) =>
                now >= At && now - At < .16f && Person != null && Gfl2Ref.Same(Person, actor) &&
                (Point - point).sqrMagnitude <= 1.8f * 1.8f;
        }
        private StepStamp lastStep, otherStep;
        internal enum Noise : byte { None, Step, Voice, Suppressed, Gun }
        private Noise noise;
        internal bool FromLeader;
        // Independent of aim memory. A lost watch or a changed shared report
        // cannot move an old exposure. A new order resets the whole journal.
        internal struct Investigation
        {
            internal object Actor;
            internal EchelonMemberState Listener;
            internal EnemyInfo Registered;
            internal Vector3 Bearing, Origin, Goal, LastPost;
            internal float Since, Observed, Until, Next, Rest, Dwell;
            internal int Turn, Shoulder;
            internal long Ticket;
            internal Noise Kind;
            internal bool Advanced, Started, SourceChanged;
        }
        internal Investigation Search;
        internal EnemyInfo Inspected;
        internal float InspectedUntil;
        // A single suspect may be checked outside the routine scan. This is
        // identification only. Only a fresh native sight check can write Inspected.
        internal object InspectSubject(float now)
        {
            if (now < InspectedUntil && Inspected?.IsVisible == true) return Inspected.Person;
            if (Search.Started && now < Search.Until) return Search.Actor;
            if (heard.Active(now) && heard.Actor != null) return heard.Actor;
            return null;
        }
        internal bool HasExposure => exposure.Actor != null;
        private object sensor;
        private float heardDistance, nextAcousticScan;
        internal float YieldUntil;
        private float soundRead;
        private Vector3 motionSample, crossing;
        private float sampleAt, crossingAt;

        // An order replacement, body replacement or timer reset starts a new history.
        // All evidence stays with the seat that received it.
        internal bool Begin(EchelonMemberState m, EchelonRole currentRole, float now)
        {
            if (!(now >= 0f && now < float.MaxValue) || !m.IsAlive || m.IsDowned || m.HoldFire ||
                m.IsBagOpenByCommander || (m.HasUrgentRescueTask && m.IsPrimaryRescuer))
            {
                this = default;
                return false;
            }
            if (!Gfl2Ref.Same(owner, m.BotOwner) || !Gfl2Ref.Same(actor, m.Player) ||
                !Gfl2Ref.Same(leader, m.Commander) || !Gfl2Ref.Same(marked, m.FocusTargetPlayer) ||
                issued != m.CommandIssuedTime || order != m.Order || assigned != m.Lock ||
                directive != m.CombatOrder || role != currentRole || returnFire != m.ReturnFire ||
                !(now >= lastUpdate))
            {
                this = default;
                owner = m.BotOwner;
                actor = m.Player;
                leader = m.Commander;
                marked = m.FocusTargetPlayer;
                issued = m.CommandIssuedTime;
                order = m.Order;
                assigned = m.Lock;
                directive = m.CombatOrder;
                role = currentRole;
                returnFire = m.ReturnFire;
            }
            lastUpdate = now;
            if (now >= InspectedUntil) Inspected = null;
            if (sight.Record != null && now - sight.When > 8f) ForgetSight();
            if (!impact.Active(now)) impact = default;
            if (!probe.Active(now)) probe = default;
            if (heard.Actor != null && !heard.Active(now)) DropHearing();
            if (lastStep.Person != null && now - lastStep.At >= .16f) lastStep = default;
            if (otherStep.Person != null && now - otherStep.At >= .16f) otherStep = default;
            if (exposure.Actor != null && !exposure.Active(now)) exposure = default;
            // An unchanging audio report must go quiet before it can count again.
            if (now - soundRead > .45f) sound = default;
            return true;
        }

        internal void ForgetSight()
        {
            sight = default;
            motionSample = crossing = default;
            sampleAt = crossingAt = 0f;
        }

        // Learn only a sweep order, never an extrapolated target. Ignore vertical
        // animation, aim-point jitter, teleports and samples from a previous peek.
        internal void See(EnemyInfo contact, Vector3 point, float seenAt)
        {
            float elapsed = seenAt - sampleAt;
            var subject = contact?.Person;
            if (subject == null || !(seenAt >= issued && seenAt <= lastUpdate) ||
                !(point.sqrMagnitude > .0001f && point.sqrMagnitude < float.MaxValue))
            {
                ForgetSight();
                return;
            }
            if (!Gfl2Ref.Same(sight.Record, contact) || !Gfl2Ref.Same(sight.Actor, subject) ||
                elapsed < 0f || elapsed > .35f || seenAt < sight.When)
            {
                crossing = default;
                motionSample = point;
                sampleAt = seenAt;
            }
            else if (elapsed >= .12f)
            {
                var drift = point - motionSample;
                drift.y = 0f;
                float span = drift.sqrMagnitude;
                crossing = span >= .35f * .35f && span <= 100f * elapsed * elapsed ? drift : default;
                crossingAt = seenAt;
                motionSample = point;
                sampleAt = seenAt;
            }
            sight = new Sample { Record = contact, Actor = subject, Point = point, When = seenAt };
            if (seenAt >= exposure.When)
                exposure = new Sample { Record = contact, Actor = subject, Point = point,
                    When = seenAt, Until = seenAt + 6f };
        }

        internal bool LastExposure(float now, out EnemyInfo contact, out Vector3 point, out float at)
        {
            contact = exposure.Record;
            point = exposure.Point;
            at = exposure.When;
            return contact != null && exposure.Active(now) && Gfl2Ref.Same(exposure.Actor, contact.Person);
        }

        internal bool CrossedOpposite(Vector3 side)
        {
            float along = crossing.x * side.x + crossing.z * side.z;
            return sight.When - crossingAt <= .25f && along < 0f &&
                along * along > .25f * .25f * side.sqrMagnitude;
        }

        internal bool Recall(EnemyInfo contact, float now, out Vector3 point, out float seenAt)
        {
            if (contact != null && Gfl2Ref.Same(sight.Record, contact) &&
                Gfl2Ref.Same(sight.Actor, contact.Person) && sight.When >= issued &&
                now >= sight.When && now - sight.When <= 8f)
            {
                point = sight.Point;
                seenAt = sight.When;
                return true;
            }
            point = default;
            seenAt = 0f;
            ForgetSight();
            return false;
        }

        // A repeated damage report carries the alert sequence and the actual hit
        // timestamp. Re-evaluation is not a new impact and cannot refresh its point.
        internal bool Report(object attacker, int serial, float hit, float until, float now, ref Vector3 point)
        {
            if (attacker == null || !(hit >= 0f && hit <= now && now < until && until < float.MaxValue &&
                now - hit <= 8f) || hit < impact.When) return false;
            if (!Gfl2Ref.Same(impact.Actor, attacker) || impact.Serial != serial || hit > impact.When)
                impact = new Sample { Actor = attacker, Point = point, When = hit, Until = until, Serial = serial };
            if (impact.When != hit || !impact.Active(now)) return false;
            point = impact.Point;
            return true;
        }

        // A cue is an unobstructed sector probe. Its native lifetime is authoritative.
        internal bool Probe(float until, float now, ref Vector3 point)
        {
            if (!(now < until && until < float.MaxValue)) return false;
            if (until > probe.Until)
                probe = new Sample { Point = point, When = now, Until = until };
            if (until != probe.Until || !probe.Active(now)) return false;
            point = probe.Point;
            return true;
        }

        // One event shared by the short turn and a separately bounded search.
        // A duplicate callback (or a burst) cannot move the point every frame.
        internal bool HasHearing => heard.Actor != null;
        // Native sound and the commander relay often deliver the same event.
        // Deduplicate the emitter, not the whole seat. A nearby step can take
        // priority over an unrelated distant burst in the very same frame.
        internal bool Listening(float now, Noise kind, object person, float metres, Vector3 point)
        {
            if (kind == Noise.Step && (lastStep.Same(now, person, point) || otherStep.Same(now, person, point)))
                return false;
            if (!heard.Active(now) || heard.Actor == null) return true;
            float elapsed = now - heard.When;
            if (Gfl2Ref.Same(heard.Actor, person))
            {
                // EFT step callbacks and rc4's playback cache can describe the same
                // footfall a tick apart. Never delay a stronger cue or another actor.
                if (kind == Noise.Step && noise >= Noise.Suppressed && elapsed < .25f)
                    return false;
                return elapsed >= .09f || kind > noise;
            }
            if (metres + 4f < heardDistance) return true;
            if (elapsed < .45f && heardDistance <= 18f && metres > heardDistance + 6f) return false;
            return true;
        }

        internal bool RequestAcousticScan(float now)
        {
            if (now < nextAcousticScan) return false;
            nextAcousticScan = now + .08f;
            return true;
        }

        internal void EnqueueHearing(object source, object person, EnemyInfo contact, Vector3 point,
            float now, int generation, Noise kind, float metres)
        {
            sensor = source;
            float age = kind == Noise.Step ? 3.6f : kind == Noise.Voice ? 4.5f : 6f;
            float until = now + age;
            if (kind == Noise.Step)
            {
                if (!Gfl2Ref.Same(lastStep.Person, person)) otherStep = lastStep;
                lastStep = new StepStamp { Person = person, Point = point, At = now };
            }
            // A moving shooter's newer bearing may help, but must not shorten
            // the remaining validity of a gunshot from the same actor.
            if (heard.Active(now) && Gfl2Ref.Same(heard.Actor, person) && heard.Until > until)
                until = heard.Until;
            noise = kind;
            heard = new Sample { Actor = person, Record = contact, Point = point,
                When = now, Until = until, Serial = generation };
            heardDistance = metres;
        }

        internal void DropHearing()
        {
            FromLeader = false;
            sensor = null;
            heard = default;
            noise = Noise.None;
        }

        internal bool ReadHearing(object source, float now, int generation, out object person,
            out EnemyInfo contact, out Vector3 point, out float at, out float until, out Noise kind)
        {
            person = heard.Actor;
            contact = heard.Record;
            point = heard.Point;
            at = heard.When;
            until = heard.Until;
            kind = noise;
            return person != null && heard.Active(now) && heard.Serial == generation &&
                Gfl2Ref.Same(sensor, source) && (contact == null || Gfl2Ref.Same(person, contact.Person));
        }

        // EnemyLastPosition can change through squad reports. Polls of one continuous
        // sound do not constitute independent sightings. Face its first bearing briefly.
        internal bool Hear(EnemyInfo contact, float now, ref Vector3 point, bool underAttack)
        {
            var subject = contact?.Person;
            if (subject == null) return false;
            // Record even a muted poll so it ages normally during a response.
            bool first = sound.Record == null || now - soundRead > .45f;
            soundRead = now;
            if (first || !Gfl2Ref.Same(sound.Record, contact) || !Gfl2Ref.Same(sound.Actor, subject))
                sound = new Sample { Actor = subject, Record = contact, Point = point, When = now, Until = now + .35f };
            if (underAttack || !sound.Active(now)) return false;
            point = sound.Point;
            return true;
        }
    }
}
