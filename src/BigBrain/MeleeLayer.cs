using System;
using System.Collections.Generic;
using System.Text;
using BepInEx;
using DrakiaXYZ.BigBrain.Brains;
using EFT;
using Gfl2.Destroyer;
using UnityEngine;

namespace Gfl2.ExiliumProgression.BigBrain
{
    public sealed class EchelonMeleeHardcoreLayer : CustomLayer
    {
        private bool cachedNonEscort;
        private EchelonMemberState cachedMember;
        private int cachedRosterVersion = -1;
        private int lastEvalFrame = -1;
        private bool lastEvalResult;

        public EchelonMeleeHardcoreLayer(BotOwner botOwner, int priority) : base(botOwner, priority) { }

        public override string GetName() => "GFL2_Exilium_MeleeHardcore";

        public override bool IsActive()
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
            member.LastBigBrainPollTime = Time.unscaledTime;
            lastEvalResult = Client.ExiliumCombatEngine.ShouldRunMeleeTactics(member);
            lastEvalFrame = frame;
            return lastEvalResult;
        }

        public override Action GetNextAction() => new Action(typeof(EchelonMeleeHardcoreLogic), "HardcoreBladeRush");

        public override bool IsCurrentActionEnding() => !IsActive();
    }

    public sealed class EchelonMeleeHardcoreLogic : CustomLogic
    {
        public EchelonMeleeHardcoreLogic(BotOwner botOwner) : base(botOwner) { }

        public override void Start()
        {
            base.Start();
            if (EchelonRuntime.TryGetMemberByBot(BotOwner, out var member))
                Client.ExiliumCombatEngine.ResetMeleeLeapState(member);
            EchelonRuntime.EnsureEchelonMovementAuthority(BotOwner, forceResync: true, resetSainDecisions: true, dropSainAds: true);
            if (BotOwner.BotLay != null && BotOwner.BotLay.IsLay)
            {
                try { BotOwner.BotLay.IsLay = false; } catch { }
            }
            try
            {
                if (BotOwner.WeaponManager?.Selector != null && !BotOwner.WeaponManager.IsMelee)
                {
                    BotOwner.WeaponManager.Selector.CanChangeToMeleeWeapons = true;
                    BotOwner.WeaponManager.Selector.ChangeToMelee();
                }
            }
            catch { }
        }

        public override void Update(CustomLayer.ActionData data)
        {
            if (!EchelonRuntime.TryGetMemberByBot(BotOwner, out var member))
                return;
            member.LastBigBrainPollTime = Time.unscaledTime;
            Client.ExiliumCombatEngine.TickMeleeTactics(member);
        }

        public override void Stop()
        {
            if (EchelonRuntime.TryGetMemberByBot(BotOwner, out var member))
                Client.ExiliumCombatEngine.EndMeleeCharge(member);
            base.Stop();
        }

        public override void BuildDebugText(StringBuilder sb)
        {
            sb.AppendLine("GFL2 Pure-Blade Hardcore Rush");
        }
    }

}
