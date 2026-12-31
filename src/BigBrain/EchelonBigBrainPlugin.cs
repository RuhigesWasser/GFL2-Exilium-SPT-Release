using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using BepInEx;
using DrakiaXYZ.BigBrain.Brains;
using EFT;
using UnityEngine;

namespace Gfl2.Destroyer.BigBrainBridge
{
    [BepInPlugin("local.gfl2.echelon.bigbrain", PluginName, "0.27.1")]
    [BepInDependency("xyz.drakia.bigbrain", BepInDependency.DependencyFlags.HardDependency)]
    [BepInDependency("local.gfl2.destroyerappearance", BepInDependency.DependencyFlags.HardDependency)]
    [BepInProcess("EscapeFromTarkov.exe")]
    public sealed class EchelonBigBrainPlugin : BaseUnityPlugin
    {
#if FORGE_METADATA
        private const string PluginName = "pxfield-ExiliumEscort";
#else
        private const string PluginName = "GFL2 Echelon BigBrain & SAIN Bridge";
#endif
        // Complete EFT 4.1.6 BaseBrain.ShortName() coverage (exact verified ShortName values)
        private static readonly List<string> TargetBrainNames = new List<string>
        {
            "PmcUsec",
            "PmcBear",
            "PMC",
            "Assault",
            "CursAssault",
            "ExUsec",
            "ArenaFighter",
            "FollowerGluharAssault",
            "FollowerGluharProtect",
            "FollowerGluharScout",
            "FollowerBully",
            "FollowerSanitar",
            "FollowerKojaniy",
            "Knight",
            "BigPipe",
            "BirdEye",
            "Marksman",
            "Tagilla",
            "TagillaFollower",
            "Killa"
        };

        private static readonly string[] HijackerLayerKeywords =
        {
            "Exfiltration",
            "Extract",
            "Orbit",
            "Looting",
            "LootPatrol",
            "Questing",
            "CrewLayer",
            "Peaceful",
            "Squad Layer"
        };

        private void Awake()
        {
            try
            {
                // Priority Ladder:
                //   180 = DownedLock (beats all SAIN/Questing/Icebreaker layers)
                //   175 = UrgentRescue (guaranteed high-priority revive rush + Medic smoke cover)
                //   170 = EchelonTacticalAction (Breach & Clear, tactical frag/flash/smoke grenades, OpenDoor)
                //   165 = EchelonUrgent (bag open, medic request, urgent regroup, tactical waypoint/hold/overwatch/assault transit)
                //   155 = EchelonHoldFire (strict Hold-Fire stealth ROE above SAIN, unlocking ONLY on <=4.5m point-blank CQB rush!)
                //   125 = EchelonCombatOrder (crosshair Focus-Fire & sustained Point Suppression)
                // 40743: stale GoalEnemy alone can activate PMC layers 50/60. CanWalkSweep
                // yields on live contact. Requests (70), malfunctions (78) and danger (80) still win.
                //   38  = EchelonPeaceFollow (beats ORBIT=19, LootingBots, and PeacefulRequest=30 100% of the time!)
                BrainManager.AddCustomLayer(typeof(EchelonDownedLockLayer), TargetBrainNames, 180);
                BrainManager.AddCustomLayer(typeof(EchelonRescueLayer), TargetBrainNames, 175);
                BrainManager.AddCustomLayer(typeof(EchelonTacticalActionLayer), TargetBrainNames, 170);
                BrainManager.AddCustomLayer(typeof(EchelonUrgentLayer), TargetBrainNames, 165);
                BrainManager.AddCustomLayer(typeof(EchelonHoldFireLayer), TargetBrainNames, 155);
                BrainManager.AddCustomLayer(typeof(EchelonCombatOrderLayer), TargetBrainNames, 125);
                BrainManager.AddCustomLayer(typeof(EchelonSweepLayer), TargetBrainNames, 61);
                BrainManager.AddCustomLayer(typeof(EchelonPeaceFollowLayer), TargetBrainNames, 38);
                EchelonRuntime.BigBrainBridgeActive = true;
                Logger.LogInfo("[GFL2-Echelon] Bound BigBrain layers (Downed=180, Rescue=175, TacticalAction=170, Urgent=165, HoldFire=155, CombatOrder=125, AreaSweep=61, PeaceFollow=38).");
            }
            catch (Exception e)
            {
                EchelonRuntime.BigBrainBridgeActive = false;
                Logger.LogError("[GFL2-Echelon] Failed binding BigBrain layers, falling back to native follower AI: " + e);
            }

            try
            {
                BrainManager.AddCustomLayer(typeof(Gfl2.ExiliumProgression.BigBrain.EchelonMeleeHardcoreLayer), TargetBrainNames, 112);
                Gfl2.ExiliumProgression.Client.ExiliumCombatEngine.Bind();
            }
            catch (Exception e)
            {
                Logger.LogError("[GFL2-Echelon] Demo signature integration failed: " + e);
            }
        }

        private void OnDestroy()
        {
            EchelonRuntime.BigBrainBridgeActive = false;
        }

        private static readonly List<int> pruneKeyBuffer = new List<int>(8);

        // Surgically deactivate non-combat hijacker layers (Exfiltration, Extract, ORBIT, Looting, CrewLayer, SAIN Squad Layer)
        // ONLY on Echelon squadmates, leaving all hostile enemy PMCs on the map 100% untouched!
        // Re-scans periodically if layer count grows so late-injected SAIN/ORBIT/Crew layers can never hijack a Doll.
        internal static void MarkHeartbeatAndPruneHijackers(BotOwner botOwner, EchelonMemberState member)
        {
            if (member == null) return;
            float nowUnscaled = Time.unscaledTime;
            member.LastBigBrainPollTime = nowUnscaled;
            var baseBrain = botOwner?.Brain?.BaseBrain;
            if (baseBrain == null)
                return;
            if (member.ConflictingLayersPruned && nowUnscaled < member.NextHijackerPruneTime)
                return;

            member.NextHijackerPruneTime = nowUnscaled + 2.5f;
            try
            {
                var layers = baseBrain._layers;
                if (layers == null || layers.Count == 0) return;
                int totalEntries = layers.Count;
                if (member.ConflictingLayersPruned && totalEntries == member.LastPrunedLayerCount)
                    return;

                pruneKeyBuffer.Clear();
                foreach (var kv in layers)
                {
                    var layerObj = kv.Value;
                    if (layerObj == null) continue;
                    string layerName = layerObj.Name() ?? layerObj.GetType().Name;
                    if (string.IsNullOrEmpty(layerName) || layerName.StartsWith("GFL2_", StringComparison.Ordinal))
                        continue;

                    for (int k = 0; k < HijackerLayerKeywords.Length; k++)
                    {
                        if (layerName.IndexOf(HijackerLayerKeywords[k], StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            pruneKeyBuffer.Add(kv.Key);
                            break;
                        }
                    }
                }

                for (int i = 0; i < pruneKeyBuffer.Count; i++)
                {
                    try { baseBrain.DeactivateLayer(pruneKeyBuffer[i]); } catch { }
                }
                pruneKeyBuffer.Clear();

                member.ConflictingLayersPruned = true;
                member.LastPrunedLayerCount = totalEntries;
            }
            catch { }
        }
    }

    /// <summary>
    /// Fast-path CustomLayer base: hostile bots cache non-escort status on first poll (1 branch thereafter),
    /// and escort Dolls cache per-frame IsActive() so BigBrain's IsCurrentActionEnding() never doubles perception scans.
    /// </summary>
    public abstract class EchelonCachedLayer : CustomLayer
    {
        private bool cachedNonEscort;
        private EchelonMemberState cachedMember;
        private int cachedRosterVersion = -1;
        private int lastEvalFrame = -1;
        private bool lastEvalResult;

        protected EchelonCachedLayer(BotOwner botOwner, int priority) : base(botOwner, priority) { }

        public sealed override bool IsActive()
        {
            if (EchelonRuntime.ActiveMembers.Count == 0)
                return false;

            int rosterVer = EchelonRuntime.RosterVersion;
            if (cachedRosterVersion != rosterVer)
            {
                cachedRosterVersion = rosterVer;
                cachedMember = null;
                cachedNonEscort = false;
                lastEvalFrame = -1;
            }
            if (cachedNonEscort)
                return false;

            int frame = Time.frameCount;
            if (lastEvalFrame == frame)
                return lastEvalResult;

            var member = cachedMember;
            if (member == null || !ReferenceEquals(member.BotOwner, BotOwner))
            {
                if (!EchelonRuntime.TryGetMemberByBot(BotOwner, out member))
                {
                    cachedMember = null;
                    string pid = BotOwner?.ProfileId;
                    if (!string.IsNullOrEmpty(pid) && !EchelonRuntime.IsEchelonProfile(pid))
                        cachedNonEscort = true;
                    lastEvalFrame = frame;
                    lastEvalResult = false;
                    return false;
                }
                cachedMember = member;
            }

            EchelonBigBrainPlugin.MarkHeartbeatAndPruneHijackers(BotOwner, member);
            lastEvalResult = EvaluateActive(member);
            lastEvalFrame = frame;
            return lastEvalResult;
        }

        protected abstract bool EvaluateActive(EchelonMemberState member);

        public sealed override bool IsCurrentActionEnding() => !IsActive();
    }

    public sealed class EchelonDownedLockLogic : CustomLogic
    {
        public EchelonDownedLockLogic(BotOwner botOwner) : base(botOwner)
        {
        }

        public override void Start()
        {
            base.Start();
            EchelonRuntime.EnsureEchelonMovementAuthority(BotOwner, forceResync: true, resetSainDecisions: true, dropSainAds: true);
        }

        public override void Update(CustomLayer.ActionData data)
        {
            if (EchelonRuntime.TryGetMemberByBot(BotOwner, out var member))
            {
                EchelonRuntime.EnforceDownedDollImmobilization(member);
                return;
            }
            try
            {
                BotOwner.ShootData?.EndShoot();
                BotOwner.Sprint(false);
                BotOwner.Mover?.Stop();
                BotOwner.SetPose(0f);
            }
            catch { }
        }

        public override void BuildDebugText(StringBuilder stringBuilder)
        {
            if (EchelonRuntime.TryGetMemberByBot(BotOwner, out var m))
                stringBuilder.AppendLine($"GFL2 Downed Lock #{m.Seat} ({m.Nickname})");
        }
    }

    public sealed class EchelonSweepLayer : EchelonCachedLayer
    {
        public EchelonSweepLayer(BotOwner bot, int priority) : base(bot, priority) { }
        public override string GetName() => "GFL2_AreaSweep";
        protected override bool EvaluateActive(EchelonMemberState m) => EchelonRuntime.CanWalkSweep(m);
        public override Action GetNextAction() => new Action(typeof(EchelonSweepLogic), "AreaSweep");
    }

    public sealed class EchelonSweepLogic : CustomLogic
    {
        public EchelonSweepLogic(BotOwner bot) : base(bot) { }
        public override void Start()
        {
            base.Start();
            EchelonRuntime.EnsureEchelonMovementAuthority(BotOwner, forceResync: true);
        }
        public override void Update(CustomLayer.ActionData data)
        {
            if (!EchelonRuntime.TryGetMemberByBot(BotOwner, out var m)) return;
            EchelonBigBrainPlugin.MarkHeartbeatAndPruneHijackers(BotOwner, m);
            EchelonRuntime.TickSweep(m);
        }
        public override void BuildDebugText(StringBuilder sb) => sb.AppendLine("GFL2 Area Sweep");
    }

    public sealed class EchelonDownedLockLayer : EchelonCachedLayer
    {
        public EchelonDownedLockLayer(BotOwner botOwner, int priority) : base(botOwner, priority)
        {
        }

        public override string GetName() => "GFL2_EchelonDownedLock";

        protected override bool EvaluateActive(EchelonMemberState member) => member.IsAlive && member.IsDowned;

        public override Action GetNextAction()
        {
            return new Action(typeof(EchelonDownedLockLogic), "EchelonDownedWaitRevive");
        }
    }

    public sealed class EchelonRescueLogic : CustomLogic
    {
        public EchelonRescueLogic(BotOwner botOwner) : base(botOwner)
        {
        }

        public override void Start()
        {
            base.Start();
            EchelonRuntime.EnsureEchelonMovementAuthority(BotOwner, forceResync: true, resetSainDecisions: true, dropSainAds: true);
        }

        public override void Update(CustomLayer.ActionData data)
        {
            if (!EchelonRuntime.TryGetMemberByBot(BotOwner, out var member))
                return;
            EchelonBigBrainPlugin.MarkHeartbeatAndPruneHijackers(BotOwner, member);
            EchelonRuntime.ExecuteRescueLogic(member);
        }

        public override void BuildDebugText(StringBuilder stringBuilder)
        {
            if (EchelonRuntime.TryGetMemberByBot(BotOwner, out var m))
                stringBuilder.AppendLine($"GFL2 Urgent Rescue #{m.Seat} ({m.Nickname}) -> {m.RescueTargetPlayer?.Profile?.Nickname}");
        }
    }

    public sealed class EchelonRescueLayer : EchelonCachedLayer
    {
        public EchelonRescueLayer(BotOwner botOwner, int priority) : base(botOwner, priority)
        {
        }

        public override string GetName() => "GFL2_EchelonRescue";

        protected override bool EvaluateActive(EchelonMemberState member) =>
            member.IsAlive &&
            !member.IsDowned &&
            member.HasUrgentRescueTask &&
            member.IsPrimaryRescuer &&
            member.RescueTargetPlayer != null;

        public override Action GetNextAction()
        {
            return new Action(typeof(EchelonRescueLogic), "EchelonUrgentRescue");
        }
    }

    public sealed class EchelonFollowLogic : CustomLogic
    {
        public EchelonFollowLogic(BotOwner botOwner) : base(botOwner)
        {
        }

        public override void Start()
        {
            base.Start();
            EchelonRuntime.EnsureEchelonMovementAuthority(BotOwner, forceResync: true);
        }

        public override void Update(CustomLayer.ActionData data)
        {
            if (!EchelonRuntime.TryGetMemberByBot(BotOwner, out var member))
                return;
            EchelonBigBrainPlugin.MarkHeartbeatAndPruneHijackers(BotOwner, member);
            bool urgent = Time.time < member.UrgentRegroupUntil ||
                          member.LeashRecallActive ||
                          member.AssaultPerimeterRecallActive ||
                          (member.Order == EchelonOrder.Follow &&
                           member.Player != null &&
                           member.Commander != null &&
                           Vector3.Distance(member.Player.Position, member.Commander.Position) > 20f);
            EchelonRuntime.TickCompanionMovement(member, urgent);
        }

        public override void BuildDebugText(StringBuilder stringBuilder)
        {
            if (EchelonRuntime.TryGetMemberByBot(BotOwner, out var m))
                stringBuilder.AppendLine($"GFL2 Echelon Seat #{m.Seat} ({m.Nickname}) Order={m.Order}");
        }
    }

    public sealed class EchelonUrgentLayer : EchelonCachedLayer
    {
        public EchelonUrgentLayer(BotOwner botOwner, int priority) : base(botOwner, priority)
        {
        }

        public override string GetName() => "GFL2_EchelonUrgent";

        protected override bool EvaluateActive(EchelonMemberState member) =>
            member.IsAlive && !member.IsDowned && member.Commander != null &&
            EchelonRuntime.EvaluateEchelonUrgentControl(member);

        public override Action GetNextAction()
        {
            return new Action(typeof(EchelonFollowLogic), "EchelonUrgentMove");
        }
    }

    public sealed class EchelonHoldFireLogic : CustomLogic
    {
        public EchelonHoldFireLogic(BotOwner botOwner) : base(botOwner)
        {
        }

        public override void Start()
        {
            base.Start();
            EchelonRuntime.EnsureEchelonMovementAuthority(BotOwner, forceResync: true, resetSainDecisions: true, dropSainAds: true);
        }

        public override void Update(CustomLayer.ActionData data)
        {
            if (!EchelonRuntime.TryGetMemberByBot(BotOwner, out var member))
                return;
            EchelonBigBrainPlugin.MarkHeartbeatAndPruneHijackers(BotOwner, member);
            try { BotOwner.ShootData?.EndShoot(); } catch { }
            EchelonRuntime.TickCompanionMovement(member, false);
        }

        public override void BuildDebugText(StringBuilder stringBuilder)
        {
            if (EchelonRuntime.TryGetMemberByBot(BotOwner, out var m))
                stringBuilder.AppendLine($"GFL2 Hold-Fire Stealth #{m.Seat} ({m.Nickname}) Order={m.Order}");
        }
    }

    public sealed class EchelonHoldFireLayer : EchelonCachedLayer
    {
        public EchelonHoldFireLayer(BotOwner botOwner, int priority) : base(botOwner, priority)
        {
        }

        public override string GetName() => "GFL2_EchelonHoldFire";

        protected override bool EvaluateActive(EchelonMemberState member) =>
            member.IsAlive && !member.IsDowned && member.Commander != null &&
            EchelonRuntime.ShouldEnforceHoldFireLayer(member);

        public override Action GetNextAction()
        {
            return new Action(typeof(EchelonHoldFireLogic), "EchelonHoldFireStealth");
        }
    }

    public sealed class EchelonTacticalActionLogic : CustomLogic
    {
        public EchelonTacticalActionLogic(BotOwner botOwner) : base(botOwner) { }
        public override void Start()
        {
            base.Start();
            EchelonRuntime.EnsureEchelonMovementAuthority(BotOwner, forceResync: true, resetSainDecisions: true, dropSainAds: true);
        }
        public override void Update(CustomLayer.ActionData data)
        {
            if (!EchelonRuntime.TryGetMemberByBot(BotOwner, out var member)) return;
            EchelonBigBrainPlugin.MarkHeartbeatAndPruneHijackers(BotOwner, member);
            EchelonRuntime.TickTacticalAction(member);
        }
        public override void BuildDebugText(StringBuilder sb)
        {
            if (EchelonRuntime.TryGetMemberByBot(BotOwner, out var m))
                sb.AppendLine($"GFL2 TacticalAction #{m.Seat} ({m.Nickname}) Action={m.TacticalAction}");
        }
    }

    public sealed class EchelonTacticalActionLayer : EchelonCachedLayer
    {
        public EchelonTacticalActionLayer(BotOwner botOwner, int priority) : base(botOwner, priority) { }
        public override string GetName() => "GFL2_EchelonTacticalAction";
        protected override bool EvaluateActive(EchelonMemberState m) => EchelonRuntime.HasActiveTacticalAction(m);
        public override Action GetNextAction() => new Action(typeof(EchelonTacticalActionLogic), "EchelonTacticalAction");
    }

    public sealed class EchelonCombatOrderLogic : CustomLogic
    {
        public EchelonCombatOrderLogic(BotOwner botOwner) : base(botOwner) { }
        public override void Start()
        {
            base.Start();
            EchelonRuntime.EnsureEchelonMovementAuthority(BotOwner, forceResync: true);
        }
        public override void Update(CustomLayer.ActionData data)
        {
            if (!EchelonRuntime.TryGetMemberByBot(BotOwner, out var member)) return;
            EchelonBigBrainPlugin.MarkHeartbeatAndPruneHijackers(BotOwner, member);
            EchelonRuntime.TickCombatOrder(member);
        }
        public override void BuildDebugText(StringBuilder sb)
        {
            if (EchelonRuntime.TryGetMemberByBot(BotOwner, out var m))
                sb.AppendLine($"GFL2 CombatOrder #{m.Seat} ({m.Nickname}) Order={m.CombatOrder}");
        }
    }

    public sealed class EchelonCombatOrderLayer : EchelonCachedLayer
    {
        public EchelonCombatOrderLayer(BotOwner botOwner, int priority) : base(botOwner, priority) { }
        public override string GetName() => "GFL2_EchelonCombatOrder";
        protected override bool EvaluateActive(EchelonMemberState m) => EchelonRuntime.ShouldRunCombatOrderLayer(m);
        public override Action GetNextAction() => new Action(typeof(EchelonCombatOrderLogic), "EchelonCombatOrder");
    }

    public sealed class EchelonPeaceFollowLayer : EchelonCachedLayer
    {
        public EchelonPeaceFollowLayer(BotOwner botOwner, int priority) : base(botOwner, priority)
        {
        }

        public override string GetName() => "GFL2_EchelonPeaceFollow";

        protected override bool EvaluateActive(EchelonMemberState member)
        {
            if (!member.IsAlive || member.IsDowned || member.Commander == null)
                return false;

            if (BotOwner.Memory != null && (BotOwner.Memory.HaveEnemy || BotOwner.Memory.IsUnderFire))
                return false;

            if (EchelonRuntime.HasCloseCqbContact(member, 18f, 8f, out _))
                return false;

            return !EchelonRuntime.HasVanguardFollowContact(member);
        }

        public override Action GetNextAction()
        {
            return new Action(typeof(EchelonFollowLogic), "EchelonPeaceFollow");
        }
    }
}
