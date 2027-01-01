using System.Collections.Generic;
using EFT;
using UnityEngine;
using UnityEngine.AI;

namespace Gfl2.Destroyer
{
    internal sealed partial class EchelonRaidManager
    {
        private void BeginAreaSweep(
            Player player,
            EchelonTarget target,
            EchelonSweepMode mode = EchelonSweepMode.AtPoint,
            int overrideSeatMask = 0,
            bool fromVoicePhrase = false)
        {
            if (mode == EchelonSweepMode.None) mode = EchelonSweepMode.AtPoint;
            Vector3 center = player.Position;
            if (mode == EchelonSweepMode.AtPoint &&
                !TryOrderPoint(player, EchelonWheelActionKind.SweepAtPoint, out center, out _)) return;
            float sweepRadius = mode == EchelonSweepMode.AroundPlayer
                ? EchelonTacticalSight.AroundRadius : EchelonTacticalSight.PointRadius;
            var walkers = new List<EchelonMemberState>(4);
            int mask = EchelonRuntime.SelectSeats(target, offensive: true);
            if (overrideSeatMask != 0) mask &= overrideSeatMask;
            // Validate the sweep before releasing any existing posts or assigning observers.
            if (mask != 0 && mode == EchelonSweepMode.AroundPlayer && EchelonRuntime.TrySampleSweepSeed(center, out var sweepSeed))
                center = sweepSeed;
            var route = mask == 0 ? new List<Vector3>() : EchelonRuntime.BuildSweepRoute(center, sweepRadius, mode);
            Rendering.Plugin.Log?.LogInfo($"[Echelon/Sweep] t={Time.time:F1} request mode={mode} target={target} voice={fromVoicePhrase} eligible={mask:X} nodes={route.Count} radius={sweepRadius:F0}");
            if (mask != 0 && route.Count == 0)
            {
                Rendering.Plugin.Log?.LogInfo("[Echelon/Sweep] rejected reason=no-connected-nodes");
                NotificationManagerClass_Notify((ExiliumLanguage.Active ? "No reachable sweep points on this floor. Check doors or choose another spot." : "清理区域内没有同层连通的巡查点，请检查门和落点"));
                return;
            }
            foreach (var m in EchelonRuntime.ActiveMembers)
            {
                int seatBit = 1 << (m.Seat - 1);
                if ((mask & seatBit) != 0)
                    walkers.Add(m);
            }
            if (walkers.Count == 0)
            {
                Rendering.Plugin.Log?.LogInfo("[Echelon/Sweep] rejected reason=no-eligible-seats");
                NotificationManagerClass_Notify((ExiliumLanguage.Active ? "No units available to sweep." : "当前没有可执行区域清理的队员"));
                return;
            }

            int observers = 0;
            int overwatchAlignedCount = 0;
            int observerMask = 0;
            var observerList = new List<EchelonMemberState>(2);
            EchelonMemberState firstObserver = null;
            foreach (var m in EchelonRuntime.ActiveMembers)
            {
                int seatBit = 1 << (m.Seat - 1);
                if ((mask & seatBit) != 0) continue;
                if (m.IsAlive && !m.IsDowned && EchelonRuntime.RoleOf(m) == EchelonRole.Sniper)
                {
                    // Deployed SniperOverwatch stays on post and aligns onto the sweep zone unless holding an explicit Priority Attack Zone!
                    if (m.Lock == EchelonLock.SniperOverwatch)
                    {
                        if (m.HasSniperPriorityZone) continue;
                        if (!m.OverwatchSweepAligned)
                        {
                            m.SavedOverwatchWatchDirection = m.AnchorWatchDirection;
                            m.OverwatchSweepAligned = true;
                        }
                        Vector3 toSweep = center - m.Player.Position;
                        if (toSweep.sqrMagnitude > 0.01f)
                            m.AnchorWatchDirection = toSweep.normalized;
                        overwatchAlignedCount++;
                        observerMask |= seatBit;
                        if (firstObserver == null) firstObserver = m;
                    }
                    else if ((overrideSeatMask == 0 || (overrideSeatMask & seatBit) != 0) &&
                             (target == EchelonTarget.Specialist || target == EchelonTarget.Everyone || target == EchelonTarget.Squad))
                    {
                        m.Order = EchelonOrder.HoldPosition;
                        m.HoldAnchor = m.Player.Position;
                        m.WaypointAnchorReached = true;
                        EchelonRuntime.OnOrderIssued(m, false, false);
                        Vector3 toSweep = center - m.Player.Position;
                        if (toSweep.sqrMagnitude > 0.01f)
                            m.AnchorWatchDirection = toSweep.normalized;
                        observerList.Add(m);
                        observers++;
                        observerMask |= seatBit;
                        if (firstObserver == null) firstObserver = m;
                    }
                }
            }

            int count = Mathf.Min(walkers.Count, route.Count);
            int appliedMask = observerMask;
            for (int i = 0; i < count; i++)
            {
                var m = walkers[i];
                m.Order = EchelonOrder.AreaSweep;
                m.Lock = EchelonLock.None;
                m.GuardAnchor = null;
                m.SweepRoute = new Queue<Vector3>(route.GetRange(i * route.Count / count,
                    (i + 1) * route.Count / count - i * route.Count / count));
                m.SweepOrigin = center;
                m.SweepRadius = sweepRadius;
                m.SweepNodeUntil = 0f;
                m.SweepLastWalkAt = Time.time;
                m.SweepPauseReason = null;
                m.SweepPauseUntil = 0f;
                m.SweepSkippedNodes = 0;
                m.UrgentRegroupUntil = 0f;
                m.HoldFire = m.ReturnFire = false;
                EchelonRuntime.OnOrderIssued(m, false, false);
                Rendering.Plugin.Log?.LogInfo($"[Echelon/Sweep] t={Time.time:F1} seat={m.Seat} assigned nodes={m.SweepRoute.Count} observers={observerMask:X}");
                appliedMask |= (1 << (m.Seat - 1));
            }
            for (int i = 0; i < observerList.Count; i++)
                observerList[i].SweepObserverActive = true;

            EchelonRuntime.ActiveSweepMode = mode;
            EchelonRuntime.ActiveSweepCenter = center;
            EchelonRuntime.ActiveSweepRadius = sweepRadius;
            string modeLabel = mode == EchelonSweepMode.AroundPlayer ? "周边清理" : "定点清理";
            EchelonRuntime.SetTacticalBeacon(
                "Sweep",
                center,
                mode == EchelonSweepMode.AroundPlayer ? (ExiliumLanguage.Active ? "Nearby sweep" : "🔍 周边清理区") : (ExiliumLanguage.Active ? "Sweep area" : "🔍 定点清理区"),
                new Color(0.28f, 0.92f, 0.72f, 0.96f),
                10.0f,
                radiusMeters: sweepRadius);

            string sniperSuffix = overwatchAlignedCount > 0 ? (ExiliumLanguage.Active ? $" · Overwatch: {overwatchAlignedCount}" : $" · {overwatchAlignedCount} 名架枪狙击协同警戒") : "";
            NotificationManagerClass_Notify((ExiliumLanguage.Active ? $"{EchelonWheelText.Label(modeLabel)} · Units: {count} · Points: {route.Count} (R={sweepRadius:F0}m{sniperSuffix})" : $"{modeLabel} · {count} 人，{route.Count} 个节点（R={sweepRadius:F0}m{sniperSuffix}）"));
            if (fromVoicePhrase) spokenOrderSeats = appliedMask;
            if (!fromVoicePhrase)
            {
                EmitCommanderOrderFeedback(player, EInteraction.ThereGesture, "Order_PushAssault",
                    EPhraseTrigger.Spreadout, isMajorOrder: true, wingmanCategory: "Assault",
                    targetSeatMask: appliedMask, silent: false, fallbackResponder: count > 0 ? walkers[0] : firstObserver);
            }
        }
    }

    public static partial class EchelonRuntime
    {
        internal const float SweepHeight = 2.2f;
        private static readonly Vector3[] sweepCorners = new Vector3[48];

        // Bound pathfinding to the local area instead of triangulating the entire map.
        // The NavMesh can remain connected across a closed dynamic door, so also
        // check each actual path segment against the current physical geometry.
        internal static bool ConnectedSweepPoint(Vector3 origin, Vector3 point, float radius)
        {
            var offset = point - origin;
            if (Mathf.Abs(offset.y) > SweepHeight || offset.x * offset.x + offset.z * offset.z > radius * radius)
                return false;
            RaidPerfProfiler.AddNavPath();
            if (!NavMesh.CalculatePath(origin, point, NavMesh.AllAreas, sharedNavPath) ||
                sharedNavPath.status != NavMeshPathStatus.PathComplete) return false;
            var corners = sweepCorners;
            int count = sharedNavPath.GetCornersNonAlloc(corners);
            if (count == 0) return false;
            if (count == corners.Length)
            {
                corners = sharedNavPath.corners;
                count = corners.Length;
            }
            var prev = origin;
            for (int i = 0; i < count; i++)
            {
                var next = corners[i];
                var d = next - origin;
                if (Mathf.Abs(d.y) > SweepHeight || d.x * d.x + d.z * d.z > radius * radius ||
                    Physics.Linecast(prev + Vector3.up, next + Vector3.up,
                        EchelonTacticalSight.SolidMask, QueryTriggerInteraction.Ignore)) return false;
                prev = next;
            }
            return (prev - point).sqrMagnitude < 1f &&
                !Physics.Linecast(prev + Vector3.up, point + Vector3.up,
                    EchelonTacticalSight.SolidMask, QueryTriggerInteraction.Ignore);
        }

        internal static bool TrySampleSweepSeed(Vector3 center, out Vector3 seedPosition)
        {
            seedPosition = center;
            if (!NavMesh.SamplePosition(center, out var seed, 1.5f, NavMesh.AllAreas) ||
                Mathf.Abs(seed.position.y - center.y) > 1f ||
                Physics.Linecast(center + Vector3.up, seed.position + Vector3.up,
                    EchelonTacticalSight.SolidMask, QueryTriggerInteraction.Ignore)) return false;
            seedPosition = seed.position;
            return true;
        }

        internal static List<Vector3> BuildSweepRoute(Vector3 center, float radius, EchelonSweepMode mode)
        {
            var nodes = new List<Vector3>();
            if (!TrySampleSweepSeed(center, out var seedPos)) return nodes;
            // Probe outward in concentric Chebyshev rings and cap NavMesh path checks so a single click
            // never spikes 200+ synchronous CalculatePath calls on dense indoor maps.
            const int maxPathProbes = 64;
            const int maxSweepNodes = 24;
            int pathProbes = 0;
            var cells = new HashSet<Vector2Int>();
            int steps = Mathf.CeilToInt(radius / 4f);
            float radSq = radius * radius;
            bool SampleOffset(int x, int z)
            {
                if (pathProbes >= maxPathProbes || nodes.Count >= maxSweepNodes) return false;
                var offset = new Vector3(4f * x, 0f, 4f * z);
                if (offset.sqrMagnitude > radSq ||
                    !NavMesh.SamplePosition(center + offset, out var hit, 2.25f, NavMesh.AllAreas)) return true;
                var delta = hit.position - center;
                float sq = delta.x * delta.x + delta.z * delta.z;
                if (sq > radSq || Mathf.Abs(delta.y) > SweepHeight ||
                    (mode == EchelonSweepMode.AroundPlayer && sq < 3.5f * 3.5f)) return true;
                var cell = new Vector2Int(Mathf.FloorToInt(delta.x / 8f), Mathf.FloorToInt(delta.z / 8f));
                if (cells.Contains(cell)) return true;
                pathProbes++;
                if (!ConnectedSweepPoint(seedPos, hit.position, radius)) return true;
                cells.Add(cell);
                nodes.Add(hit.position);
                return nodes.Count < maxSweepNodes && pathProbes < maxPathProbes;
            }
            if (SampleOffset(0, 0))
            {
                for (int ring = 1; ring <= steps && pathProbes < maxPathProbes && nodes.Count < maxSweepNodes; ring++)
                {
                    for (int x = -ring; x <= ring; x++)
                    {
                        if (!SampleOffset(x, -ring)) break;
                        if (!SampleOffset(x, ring)) break;
                    }
                    for (int z = -ring + 1; z <= ring - 1 && pathProbes < maxPathProbes && nodes.Count < maxSweepNodes; z++)
                    {
                        if (!SampleOffset(-ring, z)) break;
                        if (!SampleOffset(ring, z)) break;
                    }
                }
            }
            var route = new List<Vector3>(nodes.Count);
            Vector3 previous = center;
            while (nodes.Count > 0)
            {
                int best = 0;
                for (int i = 1; i < nodes.Count; i++)
                    if ((nodes[i] - previous).sqrMagnitude < (nodes[best] - previous).sqrMagnitude) best = i;
                previous = nodes[best];
                route.Add(previous);
                nodes.RemoveAt(best);
            }
            return route;
        }

        internal static void PauseSweep(EchelonMemberState m, string reason)
        {
            if (m.SweepPauseReason != null) return;
            m.SweepPauseReason = reason;
            Rendering.Plugin.Log?.LogInfo($"[Echelon/Sweep] t={Time.time:F1} seat={m.Seat} paused reason={reason} left={m.SweepRoute?.Count}");
        }

        private static string SweepBlockReason(EchelonMemberState m)
        {
            if (m.IsDowned || m.HasUrgentRescueTask) return "rescue";
            if (m.IsBagOpenByCommander) return "bag";
            // An unseen focus mark still exists while 125 yields to the sweep.
            // Only block the route when the combat layer can take over.
            if (m.CombatOrder != EchelonCombatOrderType.None && ShouldRunCombatOrderLayer(m)) return "combat-order";
            var bot = m.BotOwner;
            var memory = bot?.Memory;
            if (memory == null || bot.Mover == null) return "not-ready";
            // A bare under-fire flag supplies no action. Check actual threats below.
            if (bot.ShootData?.Shooting == true) return "combat";
            if (bot.Medecine?.Using == true || IsMemberBusyWithGrenade(m)) return "busy";

            // HaveEnemy only checks GoalEnemy != null. TimeLastSeen is shared by the group,
            // so a sniper seeing a distant target must not keep every walker on hold.
            var enemy = memory.GoalEnemy;
            if (enemy?.Person?.HealthController?.IsAlive == true && !IsForbiddenNeutralTarget(enemy.Person))
            {
                if (enemy.IsVisible) return "visible";
                if (enemy.HaveSeenPersonal && Time.time - enemy.PersonalLastSeenTime <= 3f) return "recent";
            }
            return HasCloseCqbContact(m, 20f, 8f, out _) ? "close-contact" : null;
        }

        public static bool CanWalkSweep(EchelonMemberState m)
        {
            if (m.Order != EchelonOrder.AreaSweep || !m.IsAlive) return false;
            string reason = SweepBlockReason(m);
            if (reason == null) return true;
            PauseSweep(m, reason);
            return false;
        }

        public static void TickSweep(EchelonMemberState m)
        {
            if (m != null && ClaimAction416(m)) TickSweepCore416(m);
        }

        private static void TickSweepCore416(EchelonMemberState m)
        {
            if (!CanWalkSweep(m)) return;
            float now = Time.time;
            // Only charge the node deadline while the patrol actually owns movement.
            float gap = now - m.SweepLastWalkAt;
            if (m.SweepPauseReason != null || gap > 1f)
            {
                if (m.SweepNodeUntil > 0f) m.SweepNodeUntil += gap;
                ResetUnstuckTracker(m);
                m.NextMoveCommandTime = 0f;
                Rendering.Plugin.Log?.LogInfo($"[Echelon/Sweep] t={now:F1} seat={m.Seat} resumed after={gap:F1}s left={m.SweepRoute?.Count}");
                m.SweepPauseReason = null;
            }
            m.SweepLastWalkAt = now;
            if (now < m.SweepPauseUntil) return;
            var route = m.SweepRoute;
            // The move request is throttled. Steering must follow the active
            // path each tick, including turns between requests. CanWalkSweep
            // leaves combat, cover, rescue and overwatch to their own logic.
            if (route != null && route.Count != 0 && m.BotOwner.Mover?.HasPathAndNoComplete == true)
                m.BotOwner.Steering?.LookToMovingDirection();
            if (now < m.NextMoveCommandTime) return;
            if (route == null || route.Count == 0)
            {
                Rendering.Plugin.Log?.LogInfo($"[Echelon/Sweep] t={now:F1} seat={m.Seat} complete skipped={m.SweepSkippedNodes}");
                m.Order = EchelonOrder.Follow;
                OnOrderIssued(m, true, false);
                ReleaseSweepObserversIfFinished();
                EchelonRaidManager.NotificationManagerClass_Notify(EchelonWheelText.Member(m) + (m.SweepSkippedNodes == 0
                    ? ExiliumLanguage.Choice(" · 巡查结束，归队", " · Sweep complete. Regrouping.")
                    : ExiliumLanguage.Active ? $" · Sweep complete. Points missed: {m.SweepSkippedNodes}."
                    : " · 巡查结束，未到达 " + m.SweepSkippedNodes + " 处"));
                return;
            }
            Vector3 node = route.Peek();
            bool reached = (m.Player.Position - node).sqrMagnitude <= 4f;
            bool timedOut = m.SweepNodeUntil > 0f && now >= m.SweepNodeUntil;
            if (reached || timedOut || !ConnectedSweepPoint(m.SweepOrigin, node, m.SweepRadius))
            {
                if (!reached) m.SweepSkippedNodes++;
                route.Dequeue();
                string outcome = reached ? "reached" : timedOut ? "timeout" : "disconnected";
                Rendering.Plugin.Log?.LogInfo($"[Echelon/Sweep] t={now:F1} seat={m.Seat} node={outcome} left={route.Count}");
                m.SweepNodeUntil = 0f;
                m.SweepPauseUntil = now + 0.6f;
                EnsureEchelonMovementAuthority(m.BotOwner);
                m.BotOwner.Mover?.Stop();
                // Use the existing pause to begin an about-face only for
                // a clear next leg. Never steer straight through an obstacle.
                if (reached && route.Count > 0)
                {
                    var next = route.Peek();
                    var turn = next - m.Player.Position;
                    turn.y = 0;
                    if (turn.sqrMagnitude > 4f && Vector3.Dot(turn, m.Player.LookDirection) < 0f &&
                        !NavMesh.Raycast(m.Player.Position, next, out _, NavMesh.AllAreas))
                        m.BotOwner.Steering?.LookToDirection(turn.normalized);
                }
                return;
            }
            if (m.SweepNodeUntil <= 0f)
            {
                m.SweepNodeUntil = now + Mathf.Max(15f, Vector3.Distance(m.Player.Position, node) / 3f + 6f);
                Rendering.Plugin.Log?.LogInfo($"[Echelon/Sweep] t={now:F1} seat={m.Seat} moving node={node} left={route.Count} staleGoal={m.BotOwner.Memory.HaveEnemy}");
            }
            UpdateActiveMoveStuckTracker(m, now);
            if (TryAutoUnstuckIfNeeded(m, node, now)) return;
            if (now < m.NextMoveCommandTime) return;
            m.NextMoveCommandTime = now + 0.75f;
            IssueReliableBotMove(m.BotOwner, node, true);
        }

        // OnOrderIssued clears tactical actions and marks. Automatic regroup must
        // wait for a newer order or a rescue to finish before taking movement.
        internal static bool DeferAutoRegroup416(EchelonMemberState m, float now) =>
            m.HasUrgentRescueTask || m.IsBagOpenByCommander || m.MedicRequestedUntil > now ||
            m.CombatOrder != EchelonCombatOrderType.None && m.CombatOrderUntil > now ||
            m.TacticalAction != EchelonTacticalActionType.None && m.TacticalActionUntil > now;

        internal static void ReleaseSweepObserversIfFinished()
        {
            for (int i = 0; i < activeList.Count; i++)
            {
                var a = activeList[i];
                if (a != null && a.IsAlive && !a.IsDowned && a.Order == EchelonOrder.AreaSweep)
                    return;
            }
            ActiveSweepMode = EchelonSweepMode.None;
            ActiveSweepCenter = Vector3.zero;
            ActiveSweepRadius = 0f;
            RemoveTacticalBeacon("Sweep");

            for (int i = 0; i < activeList.Count; i++)
            {
                var o = activeList[i];
                if (o == null || !o.IsAlive || o.IsDowned) continue;
                if (o.OverwatchSweepAligned)
                {
                    o.OverwatchSweepAligned = false;
                    if (o.Lock == EchelonLock.SniperOverwatch)
                        o.AnchorWatchDirection = o.SavedOverwatchWatchDirection.sqrMagnitude > 0.01f
                            ? o.SavedOverwatchWatchDirection
                            : Vector3.zero;
                }
                if (!o.SweepObserverActive || DeferAutoRegroup416(o, Time.time)) continue;
                o.SweepObserverActive = false;
                if (o.Lock == EchelonLock.None && o.Order == EchelonOrder.HoldPosition)
                {
                    o.Order = EchelonOrder.Follow;
                    o.WaypointAnchorReached = false;
                    o.UrgentRegroupUntil = Time.time + 4.5f;
                    OnOrderIssued(o, clearDistantEnemy: true, clearAllEnemies: o.HoldFire);
                }
            }
        }
    }
}
