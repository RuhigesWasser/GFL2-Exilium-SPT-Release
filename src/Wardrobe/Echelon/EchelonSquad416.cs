using EFT;
using EFT.Ballistics;
using UnityEngine;
using Gfl2.ExiliumProgression.Client;

namespace Gfl2.Destroyer
{
    internal enum SquadTask416 : byte
    {
        None, Rally, Support, Engage, Screen, SeekLane, Advance, SearchLastSeen, Intercept, Hold
    }

    // Task ownership never grants a shot. The actor still checks identity, sight,
    // weapon, muzzle and friendly safety at execution. Intercept belongs to DemoMelee.
    internal readonly struct SquadPlan416
    {
        internal readonly long Id;
        internal readonly SquadTask416 Task;
        internal readonly int Side, Offset, Priority;
        internal bool ShouldReturn => Task == SquadTask416.Rally;
        internal bool ShouldMove => Task == SquadTask416.Screen || Task == SquadTask416.SeekLane ||
            Task == SquadTask416.Advance || Task == SquadTask416.SearchLastSeen;

        internal SquadPlan416(long id, SquadTask416 task, int side, int offset, int priority)
        {
            Id = id;
            Task = task;
            Side = side;
            Offset = offset;
            Priority = priority;
        }
    }

    // Main thread only. A seat owns an order, not an enemy object. Never publish
    // coordinates or visibility to another seat. A teammate can influence which
    // angle to try first but cannot grant, veto or delay the other bot's shot.
    internal static class EchelonSquadBrain416
    {
        private const float Lease = 1.5f;
        private const float LastSightLimit = 10f;
        private const float ReplanInterval = .45f;

        private struct Assignment
        {
            internal EchelonMemberState Owner;
            internal string Target;
            internal EchelonRole Role;
            internal long Id;
            internal bool Focus, Seen, AttemptFailed;
            internal float Command, Updated, LastSight, RetryAt;
            internal int Attempt, Slot;
            internal SquadTask416 Task;

            internal bool Renewed(float now) =>
                Owner != null && Updated <= now && now - Updated <= Lease &&
                Owner.CommandIssuedTime == Command && Focus == IsFocus(Owner, now);

            internal bool Valid(float now) => Renewed(now) && Eligible(Owner, now);
        }

        private static readonly Assignment[] assignments = new Assignment[4];
        private static long nextId;

        internal static void Reset()
        {
            // Keep the sequence across raids so delayed completions cannot match.
            System.Array.Clear(assignments, 0, assignments.Length);
        }

        internal static void Release(EchelonMemberState m)
        {
            if (m == null) return;
            // A departing member may already have lost or changed its seat.
            // Match the owner, never the new occupant of the same seat number.
            for (int i = 0; i < assignments.Length; ++i)
                if (ReferenceEquals(assignments[i].Owner, m)) assignments[i] = default;
        }

        private static bool IsFocus(EchelonMemberState m, float now) =>
            m.CombatOrder == EchelonCombatOrderType.FocusFire && now < m.CombatOrderUntil;

        // A bridge over a brief occlusion must never renew its own timestamp.
        // A stale seat, switched target or fresh command ends it immediately.
        internal static bool OwnsObservation(EchelonMemberState m, long id, string target, float now)
        {
            if (id == 0 || m == null || m.Seat < 1 || m.Seat > assignments.Length ||
                string.IsNullOrEmpty(target)) return false;
            ref var a = ref assignments[m.Seat - 1];
            return ReferenceEquals(a.Owner, m) && a.Id == id && a.Target == target &&
                a.Seen && !a.Focus && a.Valid(now);
        }

        private static bool Eligible(EchelonMemberState m, float now) =>
            m.IsAlive && !m.IsDowned && !m.HoldFire && !m.HasUrgentRescueTask && !m.IsBagOpenByCommander &&
            m.Order == EchelonOrder.Follow && (m.CombatOrder == EchelonCombatOrderType.None ||
            now >= m.CombatOrderUntil || IsFocus(m, now));

        private static bool Flanks(SquadTask416 task) =>
            task == SquadTask416.Advance || task == SquadTask416.SearchLastSeen ||
            task == SquadTask416.SeekLane || task == SquadTask416.Screen;

        // Two ranks on either side. Preserve a successful post even when a closer
        // one becomes free. When blocked, prefer the opposite side and then a
        // distinct rank. These are preferences, never exclusive navigation cells.
        private static int Allocate(in Assignment current, float now, bool blocked)
        {
            int occupied = 0;
            if (!string.IsNullOrEmpty(current.Target))
            {
                for (int i = 0; i < assignments.Length; ++i)
                {
                    ref var peer = ref assignments[i];
                    if (peer.Owner == null || ReferenceEquals(peer.Owner, current.Owner) ||
                        now < peer.Updated) continue;
                    // A casualty can miss its own update while another seat takes
                    // over. Retire that order before reusing its angle so neither
                    // recovery nor a delayed path result can reclaim the old slot.
                    if (peer.Owner.Seat != i + 1 || !peer.Valid(now))
                    {
                        peer = default;
                        continue;
                    }
                    if (peer.Target == current.Target && peer.Slot >= 0 && Flanks(peer.Task))
                        occupied |= 1 << peer.Slot;
                }
            }
            int old = current.Slot;
            if (old >= 0 && !blocked && (occupied & (1 << old)) == 0) return old;
            int first = (old < 0 ? current.Owner.Seat : old) & 1;
            if (blocked)
            {
                first ^= 1;
                if ((occupied & (1 << first)) == 0) return first;
                if ((occupied & (1 << (first + 2))) == 0) return first + 2;
                // Both opposite slots are occupied. Try a different depth first.
                if (old >= 0 && (occupied & (1 << (old ^ 2))) == 0) return old ^ 2;
            }
            for (int i = 0; i < 4; ++i)
            {
                int slot = first ^ i;
                if ((occupied & (1 << slot)) == 0) return slot;
            }
            return first;
        }

        // The caller has already validated the hostile contact and command lock.
        // A renewed focus on the same target, moving from support to a clear
        // shot, or a switch between visual tracking and search are one order.
        internal static SquadPlan416 Plan(EchelonMemberState m, EchelonRole role, string targetId,
            float now, bool visible, bool lane, bool returning, bool screen, bool suspend, bool answering = false,
            float personalSeenAt = float.NegativeInfinity)
        {
            if (m == null || m.Seat < 1 || m.Seat > assignments.Length || !(now >= 0 && now < float.MaxValue) ||
                !Eligible(m, now))
            {
                Release(m);
                return default;
            }
            ref var a = ref assignments[m.Seat - 1];
            bool focus = IsFocus(m, now);
            // Eligibility was checked above. Avoid a second native health
            // lookup on every tick just to renew a managed assignment.
            if (!ReferenceEquals(a.Owner, m) || a.Target != targetId || a.Role != role || !a.Renewed(now))
            {
                // A seat reshuffle must not leave a second live assignment for
                // this actor, even if the original seat is restored immediately.
                if (!ReferenceEquals(a.Owner, m)) Release(m);
                a = new Assignment
                {
                    Owner = m, Target = targetId, Role = role, Id = ++nextId, Slot = -1,
                    Command = m.CommandIssuedTime, Focus = focus, Attempt = -1
                };
            }
            a.Updated = now;
            if (visible)
            {
                a.Seen = true;
                a.LastSight = now;
            }
            else if (role == EchelonRole.Vanguard && !string.IsNullOrEmpty(targetId) &&
                personalSeenAt >= 0f && personalSeenAt <= now && now - personalSeenAt <= LastSightLimit &&
                (!a.Seen || personalSeenAt > a.LastSight))
            {
                // A path lease can expire while a bot is busy. Only the caller's
                // verified sighting of this same contact may seed its next search.
                a.Seen = true;
                a.LastSight = personalSeenAt;
            }

            // Caller owns role-specific radii, access to the last observation,
            // sight selection, grade timing and weapon policy.
            SquadTask416 task;
            if (returning) task = SquadTask416.Rally;
            else if (suspend) task = SquadTask416.Hold;
            else if (!visible)
                task = role == EchelonRole.Vanguard && a.Seen && now - a.LastSight <= LastSightLimit &&
                    !string.IsNullOrEmpty(targetId) ? SquadTask416.SearchLastSeen : SquadTask416.Hold;
            else if (role == EchelonRole.Melee) task = SquadTask416.Intercept;
            else if (role == EchelonRole.Defender && screen) task = SquadTask416.Screen;
            else if (lane) task = SquadTask416.Engage;
            else if (role == EchelonRole.Vanguard) task = SquadTask416.Advance;
            else if (role == EchelonRole.Sniper) task = SquadTask416.SeekLane;
            else if (role == EchelonRole.Medic) task = SquadTask416.Support;
            else task = SquadTask416.Hold;

            bool moving = Flanks(task);
            if (moving && !Flanks(a.Task)) a.Slot = Allocate(in a, now, false);
            a.Task = task;
            int priority = returning ? 4 : focus ? 3 : answering ? 2 : 1;
            return new SquadPlan416(a.Id, task, moving ? Sign(a.Slot) : 0, moving ? a.Slot >> 1 : 0, priority);
        }

        private static int Sign(int slot) => (slot & 1) == 0 ? 1 : -1;

        internal static int SideFor(EchelonMemberState m, float now, int round)
        {
            if (m == null) return 1;
            if (m.Seat > 0 && m.Seat <= assignments.Length)
            {
                ref var a = ref assignments[m.Seat - 1];
                if (ReferenceEquals(m, a.Owner) && a.Valid(now) && Flanks(a.Task))
                    return Sign(a.Slot);
            }
            return Sign(m.Seat + round);
        }

        internal static int OffsetFor(EchelonMemberState m, float now)
        {
            if (m == null || m.Seat < 1 || m.Seat > assignments.Length) return 0;
            ref var a = ref assignments[m.Seat - 1];
            return ReferenceEquals(m, a.Owner) && a.Valid(now) && Flanks(a.Task) ? a.Slot >> 1 : 0;
        }

        // An attempt number identifies one actual navigation request. Without
        // one, coalesce repeated failures in the route planner's sampling window.
        // Neither reports nor an unavailable route extend an observation.
        internal static bool Report(EchelonMemberState m, long id, float now, bool progress, bool failed, int attempt = -1)
        {
            if (m == null || m.Seat < 1 || m.Seat > assignments.Length || id == 0 || progress == failed) return false;
            ref var a = ref assignments[m.Seat - 1];
            // An obsolete callback must never invalidate a newer seat owner.
            if (!ReferenceEquals(m, a.Owner) || a.Id != id || !(now >= a.Updated && now < float.MaxValue)) return false;
            if (!a.Valid(now))
            {
                a = default;
                return false;
            }
            if (!Flanks(a.Task) ||
                (attempt >= 0 && (attempt < a.Attempt || (attempt == a.Attempt && (a.AttemptFailed || !failed)))) ||
                (attempt < 0 && failed && now < a.RetryAt)) return false;
            if (attempt >= 0)
            {
                // An accepted, moving path may later stall. It can fail once.
                a.Attempt = attempt;
                a.AttemptFailed = failed;
            }
            if (failed)
            {
                a.Slot = Allocate(in a, now, true);
                a.RetryAt = now + ReplanInterval;
            }
            else a.RetryAt = 0f;
            return true;
        }
    }

    internal sealed class EscortIntent416
    {
        internal int Frame = -1, AimFrame = -1, MoveFrame = -1, WatchFrame = -1, ProbeIndex;
        internal int ActionFrame = -1;
        internal float NextScan, NextProbe, NextHitReport, LastSeen = -99f, ReturnUntil;
        internal float NextSprint, NextTurn, SearchUntil, NextSearch, ClueAt, ClueUntil, NextRepair;
        internal float NextPartRefreshAt;
        internal int SearchTurns;
        internal Vector3 Clue, Aim;
        internal IPlayer Source, LastAttacker;
        internal EnemyInfo Contact, Target;
        internal bool Search, TriggerValidated, HadAim;
        internal BotAimingData LastSolver;
        internal EnemyInfo LastSight;
        internal float LastAimAt, AimProgress;
        internal int ProgressFrame = -1;
        internal bool OpeningSpent;
        internal int VerifiedAimFrame = -1;
        internal EnemyInfo VerifiedAimTarget;
        internal Vector3 VerifiedAimPoint;
        internal bool VerifiedAimOk;
        internal string VerifiedAimBlockReason;
        internal long Order;
        internal SquadPlan416 Plan;
        internal void ForgetClue()
        {
            Source = null;
            Search = false;
            ClueUntil = SearchUntil = NextSearch = 0f;
            SearchTurns = 0;
        }
        internal void ClearVerifiedAim()
        {
            VerifiedAimFrame = -1;
            VerifiedAimTarget = null;
            VerifiedAimPoint = default;
            VerifiedAimOk = false;
            VerifiedAimBlockReason = null;
        }
    }

    public static partial class EchelonRuntime
    {
        [System.ThreadStatic] internal static bool InternalGoalWrite416;
        private static bool escortFixChecked416;
        private static bool escortFixPresent416;

        internal static void ResetEscortFixCache416()
        {
            escortFixChecked416 = false;
        }

        // True only when third-party ExiliumEscortFix is loaded and actively owns
        // AimAndFire via Harmony; standalone R4 keeps 100% of its native gates.
        internal static bool EscortFixActive416
        {
            get
            {
                if (!escortFixChecked416)
                {
                    escortFixChecked416 = true;
                    escortFixPresent416 = DetectEscortFixActive416();
                }
                return escortFixPresent416;
            }
        }

        private static bool DetectEscortFixActive416()
        {
            try
            {
                const string guid = "extrave.exilium.escortfix";
                var plugins = BepInEx.Bootstrap.Chainloader.PluginInfos;
                if (plugins == null || !plugins.ContainsKey(guid)) return false;
                var aimMethod = HarmonyLib.AccessTools.DeclaredMethod(typeof(EchelonRuntime), "AimAndFire");
                if (aimMethod == null) return false;
                var info = HarmonyLib.Harmony.GetPatchInfo(aimMethod);
                if (info?.Prefixes == null) return false;
                for (int i = 0; i < info.Prefixes.Count; i++)
                {
                    if (string.Equals(info.Prefixes[i].owner, guid, System.StringComparison.Ordinal))
                        return true;
                }
            }
            catch { }
            return false;
        }

        internal static bool EscortFixContact416(EchelonMemberState m, EnemyInfo e)
        {
            var bot = m?.BotOwner;
            if (bot == null || e?.Person == null || !ReferenceEquals(e.Owner, bot) ||
                !Hostile416(m, e.Person)) return false;
            var contacts = bot.EnemiesController?.EnemyInfos;
            return contacts != null && contacts.TryGetValue(e.Person, out var live) && ReferenceEquals(e, live);
        }

        internal static void SetGoalEnemyScoped416(BotMemory memory, EnemyInfo target)
        {
            if (memory == null || ReferenceEquals(memory.GoalEnemy, target)) return;
            bool prev = InternalGoalWrite416;
            InternalGoalWrite416 = true;
            try { memory.GoalEnemy = target; }
            finally { InternalGoalWrite416 = prev; }
        }

        internal static bool ShouldProtectGoalEnemy416(EchelonMemberState member, EnemyInfo current, EnemyInfo incoming)
        {
            if (EscortFixActive416)
                return false;
            if (member == null || current == null || ReferenceEquals(incoming, current))
                return false;
            if (!member.IsAlive || member.IsDowned || member.HoldFire || member.IsBagOpenByCommander)
                return false;
            var bot = member.BotOwner;
            if (bot == null || current.Person == null || !ReferenceEquals(current.Owner, bot) ||
                !Hostile416(member, current.Person))
                return false;

            var intent = member.Intent;
            int frame = Time.frameCount;
            bool recentAim = intent.AimFrame >= 0 && unchecked((uint)(frame - intent.AimFrame)) <= 2u;
            bool recentWatch = intent.WatchFrame >= 0 && unchecked((uint)(frame - intent.WatchFrame)) <= 2u;
            bool recentPlan = intent.Frame >= 0 && unchecked((uint)(frame - intent.Frame)) <= 2u &&
                (intent.Search || intent.Contact != null);
            string activeLayer = null;
            try { activeLayer = bot.Brain?.ActiveLayerName(); } catch { }
            bool echelonLayer = !string.IsNullOrEmpty(activeLayer) &&
                activeLayer.StartsWith("Echelon", System.StringComparison.Ordinal);

            // Yield GoalEnemy control to SAIN when SAIN owns the active layer and Echelon is not engaged.
            if (!echelonLayer && !recentAim && !recentWatch && !recentPlan)
                return false;

            float now = Time.time;
            if (PersonalContact416(member, current))
                return true;

            if (ReferenceEquals(current, intent.Target) || ReferenceEquals(current, intent.Contact))
            {
                if (recentAim || recentWatch || recentPlan ||
                    (current.HaveSeen && now - current.TimeLastSeen <= 6f) ||
                    (now - intent.LastSeen <= 6f))
                    return true;
            }

            if (intent.Search && intent.Source != null && ReferenceEquals(current.Person, intent.Source) &&
                now < intent.SearchUntil)
                return true;

            if (recentWatch && current.HaveSeen && now - current.TimeLastSeen <= 8f)
                return true;

            return false;
        }

        private static void ReleaseBurst416(EchelonMemberState m)
        {
            if (m.Feedback.FireId != 0 || m.Intent.HadAim)
            {
                try { m.BotOwner?.ShootData?.EndShoot(); } catch { }
            }
            m.Intent.HadAim = false;
            m.Intent.ProgressFrame = -1;
            m.Intent.LastSolver = null;
            m.Intent.Target = null;
            m.Intent.WatchFrame = -1;
            m.Intent.ClearVerifiedAim();
            m.CqbSightEnemyId = "";
            m.CqbSightStartTime = -1f;
            m.FriendlyBlocked = false;
        }

        internal static void CancelIntent416(EchelonMemberState m)
        {
            ReleaseBurst416(m);
            EndCombatStep(m);
            EchelonSquadBrain416.Release(m);
            m.CombatStep = default;
            m.Feedback.Cancel();
            var intent = m.Intent;
            intent.ForgetClue();
            intent.Contact = null;
            intent.Target = null;
            intent.Plan = default;
            intent.NextScan = intent.NextRepair = intent.ReturnUntil = intent.NextPartRefreshAt = 0f;
            intent.LastAttacker = null;
            intent.LastSeen = -99f;
            intent.Frame = intent.AimFrame = intent.WatchFrame = -1;
            intent.ClearVerifiedAim();
            intent.Order++;
            m.NextMoveCommandTime = 0f;
            var mem = m.BotOwner?.Memory;
            var ge = mem?.GoalEnemy;
            if (ge != null && (m.IsDowned || m.HoldFire || !Hostile416(m, ge.Person)))
                SetGoalEnemyScoped416(mem, null);
        }

        // BigBrain and the fallback manager can both poll during a handoff.
        // Reserve execution, not evaluation. A downed lock always preempts.
        internal static bool ClaimAction416(EchelonMemberState m)
        {
            if (m.Intent.ActionFrame == Time.frameCount) return false;
            m.Intent.ActionFrame = Time.frameCount;
            return true;
        }

        private static bool ValidPoint416(Vector3 point) =>
            point.sqrMagnitude > .0001f && point.sqrMagnitude < float.MaxValue;

        internal static bool Hostile416(EchelonMemberState m, IPlayer actor)
        {
            var bot = m?.BotOwner;
            var group = bot?.BotsGroup;
            return group != null && actor != null && actor.IsAI && actor.HealthController?.IsAlive == true &&
                !ReferenceEquals(actor, m.Player) && !ReferenceEquals(actor, m.Commander) &&
                !IsForbiddenNeutralTarget(actor) && !IsPlayerDowned(actor) && !group.IsAlly(actor) &&
                group.IsEnemy(actor);
        }

        // Never let a shared report or an old slot substitute for this bot's own sight.
        internal static bool PersonalContact416(EchelonMemberState m, EnemyInfo e)
        {
            var bot = m?.BotOwner;
            if (bot == null || e?.Person == null || !ReferenceEquals(e.Owner, bot) ||
                !e.IsVisible || !Hostile416(m, e.Person)) return false;
            var contacts = bot.EnemiesController?.EnemyInfos;
            return contacts != null && contacts.TryGetValue(e.Person, out var live) && ReferenceEquals(e, live) &&
                SainVisible416(bot, e);
        }

        private static bool ActiveVictim416(Player victim, Player leader, EchelonMemberState seat) =>
            victim != null && leader != null && (ReferenceEquals(victim, leader) ||
            seat != null && ReferenceEquals(seat.Commander, leader) && ReferenceEquals(seat.Player, victim));

        internal static void NoteSquadHit416(Player victim, DamageInfo hit)
        {
            if (victim == null || activeList.Count == 0 || LootSettledForCurrentRaid ||
                !DemoFrameArmor.IsCombatDamageType(hit.DamageType)) return;
            TryGetMember(victim.ProfileId, out var seat);
            var leader = activeList[0].Commander;
            if (!ActiveVictim416(victim, leader, seat)) return;
            var group = AlliedBotsGroup;
            var actor = hit.Player?.iPlayer;
            if (group == null || actor == null || ReferenceEquals(victim, actor) ||
                IsForbiddenNeutralTarget(actor) || group.IsAlly(actor)) return;
            float now = Time.time;
            LastSquadHitTime = now;
            if (ReferenceEquals(leader, victim)) CommanderLastHitTime = now;
            if (seat != null) seat.LastHostileHitAt = now;
            EchelonRescueSystem.NoteIncomingFire(actor);
            if (actor.HealthController?.IsAlive != true || IsPlayerDowned(actor)) return;
            if (!group.IsEnemy(actor)) group.AddEnemy(actor, EBotEnemyCause.addCauseGroup);
            if (!group.IsEnemy(actor) || group.IsAlly(actor)) return;
            var point = actor.Position;
            if (!ValidPoint416(point)) return;
            bool seen = false;
            foreach (var m in activeList)
            {
                if (m?.BotOwner == null || m.IsDowned || !m.IsAlive || !ReferenceEquals(m.Commander, leader)) continue;
                m.Intent.NextScan = 0f;
                m.Intent.LastAttacker = actor;
                m.Intent.ReturnUntil = now + 4f;
                if (m.BotOwner.EnemiesController?.EnemyInfos?.TryGetValue(actor, out var local) == true &&
                    PersonalContact416(m, local)) seen = true;
                else if (!m.HoldFire && !m.HasUrgentRescueTask)
                    RecordClue416(m, actor, point + Vector3.up * 1.25f, now, 4f);
            }
            // Only the actual standing victim reports a sensed bearing to EFT.
            if (seen || seat == null || !seat.IsAlive || seat.IsDowned || seat.BotOwner?.BotState != EBotState.Active ||
                !ReferenceEquals(seat.BotOwner.BotsGroup, group) || now < seat.Intent.NextHitReport) return;
            seat.Intent.NextHitReport = now + .6f;
            group.ReportAboutEnemy(actor, EEnemyPartVisibleType.Sence, seat.BotOwner);
            group.SetEnemyPos(actor, point, point + Vector3.up * 1.3f, EEnemyPartVisibleType.Sence);
        }

        // Repair at most one missing near contact at a time. Do not create sight.
        private static void ProbeNear416(EchelonMemberState m, float now)
        {
            var state = m.Intent;
            if (now < state.NextProbe) return;
            state.NextProbe = now + .25f + .025f * m.Seat;
            var world = Comfort.Common.Singleton<GameWorld>.Instantiated ? Comfort.Common.Singleton<GameWorld>.Instance : null;
            var players = world?.AllAlivePlayersList;
            var group = m.BotOwner.BotsGroup;
            if (players == null || players.Count == 0 || group == null || world.MainPlayer != m.Commander) return;
            for (int i = 0; i < Mathf.Min(8, players.Count); i++)
            {
                if (state.ProbeIndex >= players.Count) state.ProbeIndex = 0;
                var p = players[state.ProbeIndex++];
                if (p == null || !p.IsAI || (p.Position - m.Player.Position).sqrMagnitude > 24f * 24f ||
                    p.HealthController?.IsAlive != true || group.IsEnemy(p) || group.IsAlly(p) || IsPlayerDowned(p) ||
                    !EchelonRaidManager.IsWildHostileToCommander(p, p.AIData?.BotOwner?.BotsGroup, m.Commander)) continue;
                group.AddEnemy(p, EBotEnemyCause.initial);
                break;
            }
        }

        private static EnemyInfo ObserveContact416(EchelonMemberState m, float now)
        {
            var s = m.Intent;
            if (now < s.NextScan && (s.Contact == null ?
                m.BotOwner.Memory?.GoalEnemy?.IsVisible != true : PersonalContact416(m, s.Contact)))
                return s.Contact;
            var bot = m.BotOwner;
            ProbeNear416(m, now);
            var contacts = bot.EnemiesController?.EnemyInfos;
            EnemyInfo pick = null;
            float best = float.PositiveInfinity;
            float limit = RoleOf(m) == EchelonRole.Sniper ? SniperRange(m) : 78f;
            if (contacts != null)
            {
                foreach (var pair in contacts)
                {
                    var e = pair.Value;
                    if (e == null || !(e.Distance >= 0f && e.Distance <= limit) || !PersonalContact416(m, e)) continue;
                    float score = e.Distance;
                    bool flank = e.Distance <= 10f;
                    if (flank) score -= 180f;
                    if (now < s.ReturnUntil && ReferenceEquals(e.Person, s.LastAttacker)) score -= 45f;
                    if (!e.CanShoot || (m.FriendlyBlocked && m.CqbSightEnemyId == e.Person.ProfileId)) score += 80f;
                    if (ReferenceEquals(e, s.Contact)) score -= 4f;
                    if (!flank)
                        foreach (var other in activeList)
                            if (other != m && other.IsAlive && !other.IsDowned && now - other.Intent.LastSeen <= .5f &&
                                ReferenceEquals(other.Intent.Contact?.Person, e.Person)) score += 8f;
                    if (score >= best) continue;
                    pick = e;
                    best = score;
                }
            }
            if (!ReferenceEquals(s.Contact, pick))
            {
                if (s.Contact != null)
                {
                    ReleaseBurst416(m);
                    EndCombatStep(m);
                    m.Feedback.Cancel();
                }
                s.Contact = pick;
                m.CombatStep.NextPlan = 0f;
            }
            if (pick != null)
            {
                s.ForgetClue();
                s.LastSeen = now;
                s.Target = pick;
                RecordClue416(m, pick.Person, pick.CurrPosition + Vector3.up * 1.25f, now, 6f);
                SetGoalEnemyScoped416(bot.Memory, pick);
            }
            s.NextScan = now + .12f + .009f * m.Seat;
            return pick;
        }

        private static bool FreeFollow416(EchelonMemberState m, float now) =>
            m.Order == EchelonOrder.Follow && m.Lock == EchelonLock.None && !m.IsDowned && m.IsAlive &&
            !m.IsBagOpenByCommander && !m.HasUrgentRescueTask && !IsCommanderDowned &&
            m.UrgentRegroupUntil <= now && m.MedicRequestedUntil <= now && m.MeleeChargeUntil <= now &&
            m.TacticalAction == EchelonTacticalActionType.None && m.CombatOrder == EchelonCombatOrderType.None &&
            !m.HasSniperPriorityZone && m.BotOwner?.Mover != null && !m.HoldFire &&
            m.BotOwner.Medecine?.Using != true && !IsMemberBusyWithGrenade(m);

        private static float nextPlanWarning416;

        private static bool PlanFollow416(EchelonMemberState m, float now)
        {
            try { return TryPlanFollow416(m, now); }
            catch (System.Exception ex)
            {
                // A retiring actor/contact must not break BigBrain's layer poll.
                CancelIntent416(m);
                m.Intent.Frame = Time.frameCount;
                if (now >= nextPlanWarning416)
                {
                    nextPlanWarning416 = now + 10f;
                    Rendering.Plugin.Log?.LogWarning("[Echelon/416] Releasing stale follow task: " +
                        ex.GetBaseException().Message);
                }
                return false;
            }
        }

        private static bool TryPlanFollow416(EchelonMemberState m, float now)
        {
            var state = m.Intent;
            if (state.Frame == Time.frameCount)
                return state.Search || state.Contact != null && RoleOf(m) != EchelonRole.Melee;
            state.Frame = Time.frameCount;
            if (!FreeFollow416(m, now) || m.LeashRecallActive || ShouldEnforceHoldFireLayer(m))
            {
                if (state.Contact != null || state.Search || m.CombatStep.Active) CancelIntent416(m);
                return false;
            }
            var role = RoleOf(m);
            var target = ObserveContact416(m, now);
            bool visible = target != null;
            bool lane = visible && role != EchelonRole.Melee && !m.FriendlyBlocked &&
                TrySelectVerifiedAimPoint416(m, target, out _, out _);
            if (visible) state.Search = false;
            else UpdateSearch416(m, now);
            state.Plan = EchelonSquadBrain416.Plan(m, role, target?.Person?.ProfileId ?? state.Source?.ProfileId,
                now, visible, lane, false, role == EchelonRole.Defender, false, now < state.ReturnUntil);
            if (state.Search)
            {
                m.Feedback.Begin(state.Plan.Id, state.Source);
                return true;
            }
            if (!visible || role == EchelonRole.Melee)
            {
                if (m.CombatStep.Active) EndCombatStep(m);
                return false;
            }
            m.Feedback.Begin(state.Plan.Id, target.Person);
            return true;
        }
    }

}
