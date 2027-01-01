using Gfl2.ExiliumProgression.Client;
using System;
using System.Collections.Generic;
using EFT;
using EFT.HealthSystem;
using UnityEngine;

namespace Gfl2.Destroyer
{
    internal static class DemoFieldCare
    {
        private const int Limit = 5;
        private const float RangeSquared = 6.5f * 6.5f;
        private static readonly Dictionary<string, (int Used, float Ready)> Patients = new(StringComparer.Ordinal);
        private static readonly EBodyPart[] Limbs = { EBodyPart.LeftArm, EBodyPart.RightArm,
            EBodyPart.LeftLeg, EBodyPart.RightLeg, EBodyPart.Stomach };
        private static float nextScan;
        private static float lastCommanderHit = float.NegativeInfinity;
        // Borrow the existing medical movement order briefly. Only an exact matching
        // deadline is ours. A manual call replacing it always keeps its own deadline.
        private static EchelonMemberState approaching, stalled;
        private static float approachUntil, approachStarted, lastProgress, bestDistance, retryAt;
        private static EchelonMemberState requestedMedic;
        private static Player requestedActor;

        internal static void ResetRaid()
        {
            StopApproach();
            CancelRequest();
            stalled = null;
            retryAt = 0f;
            Patients.Clear();
            nextScan = 0f;
            lastCommanderHit = float.NegativeInfinity;
        }

        internal static void CommanderHit(float now)
        {
            lastCommanderHit = now;
            StopApproach();
        }

        private static bool CanAssist(EchelonMemberState m) =>
            DemoRoleSkills.IsCurrent(m) && DemoRoles.Resolve(m) == EchelonRole.Medic && !m.HasUrgentRescueTask &&
            !m.IsPrimaryRescuer && !m.IsBagOpenByCommander && m.BotOwner != null &&
            m.BotOwner.BotState == EBotState.Active && ReferenceEquals(m.BotOwner.GetPlayer, m.Player) &&
            m.Player.HandsController is not Player.MedsController && m.BotOwner.Medecine?.Using != true;

        // The addressed actor owns the 20 s call, including its shorter treatment cooldown.
        // Another medic may still respond independently under the normal automatic rules.
        internal static EchelonMemberState Request(Player main, int seatMask, float now)
        {
            if (main == null || !ReferenceEquals(main, DemoRoleSkills.Commander) ||
                main.ActiveHealthController?.IsAlive != true || EchelonRuntime.IsCommanderDowned ||
                EchelonRuntime.IsPlayerDowned(main)) return null;
            EchelonMemberState nearest = null;
            float best = float.PositiveInfinity;
            foreach (var m in EchelonRuntime.ActiveMembers)
            {
                if (m == null || m.Seat < 1 || m.Seat > 4 ||
                    (seatMask != 0 && (seatMask & (1 << (m.Seat - 1))) == 0) || !CanAssist(m)) continue;
                float sq = (main.Position - m.Player.Position).sqrMagnitude;
                if (sq < best) { best = sq; nearest = m; }
            }
            if (nearest == null) return null;
            ClearCommanderRequests();
            requestedMedic = nearest;
            requestedActor = nearest.Player;
            nearest.MedicRequestedUntil = now + 20f;
            nearest.NextMoveCommandTime = 0f;
            return nearest;
        }

        internal static void Cancel(EchelonMemberState m)
        {
            if (ReferenceEquals(approaching, m)) StopApproach();
            if (ReferenceEquals(requestedMedic, m)) CancelRequest();
            if (ReferenceEquals(stalled, m)) stalled = null;
            m.MedicRequestedUntil = 0f;
        }

        private static void CancelRequest()
        {
            if (requestedMedic != null && !OwnsApproach(requestedMedic)) requestedMedic.MedicRequestedUntil = 0f;
            requestedMedic = null;
            requestedActor = null;
        }

        private static bool Safe(EchelonMemberState m, float now) =>
            m.BotOwner?.Memory?.IsUnderFire != true && now - Math.Max(m.LastCombatEngageTime, m.LastHostileHitAt) >= 8f;

        private static bool CanApproach(EchelonMemberState m, float now) =>
            CanAssist(m) && Safe(m, now) && m.Order == EchelonOrder.Follow && m.Lock == EchelonLock.None &&
            m.UrgentRegroupUntil <= now && m.TacticalAction == EchelonTacticalActionType.None &&
            (m.CombatOrder == EchelonCombatOrderType.None || m.CombatOrderUntil <= now) &&
            m.BotOwner?.Memory != null && m.BotOwner.Memory.GoalEnemy?.IsVisible != true &&
            m.BotOwner.ShootData?.Shooting != true && !EchelonRuntime.IsMemberBusyWithGrenade(m);

        private static bool OwnsApproach(EchelonMemberState m) =>
            ReferenceEquals(m, approaching) && m != null && m.MedicRequestedUntil == approachUntil;

        private static void StopApproach()
        {
            var medic = approaching;
            if (medic == null) return;
            if (OwnsApproach(medic)) medic.MedicRequestedUntil = 0f;
            approaching = null;
        }

        private static bool NeedsApproach(ActiveHealthController hc)
        {
            if (HasActiveHeavyBleeding(hc)) return true;
            foreach (var part in MedicalParts)
            {
                bool vital = part == EBodyPart.Head || part == EBodyPart.Chest;
                if (hc.IsBodyPartDestroyed(part))
                {
                    if (!vital) return true;
                    continue;
                }
                var hp = hc.GetBodyPartHealth(part);
                if (hp.Maximum > 0f && hp.Current < hp.Maximum * (vital ? .75f : .50f)) return true;
            }
            return false;
        }

        private static void ApproachCommander(Player main, float now, EchelonMemberState medic, float distanceSq)
        {
            if (medic == null || string.IsNullOrEmpty(main.ProfileId) || !NeedsApproach(main.ActiveHealthController))
            {
                StopApproach();
                return;
            }
            if (Patients.TryGetValue(main.ProfileId, out var budget) && (budget.Used >= Limit || now < budget.Ready))
            {
                StopApproach();
                return;
            }
            float distance = (float)Math.Sqrt(distanceSq);
            if (!OwnsApproach(medic))
            {
                StopApproach();
                approaching = medic;
                approachStarted = lastProgress = now;
                bestDistance = distance;
                medic.NextMoveCommandTime = 0f;
            }
            else if (distance < bestDistance - .5f)
            {
                lastProgress = now;
                bestDistance = distance;
            }
            if (now - lastProgress >= 2.5f || now - approachStarted >= 12f)
            {
                stalled = medic;
                retryAt = now + 6f;
                StopApproach();
                return;
            }
            medic.MedicRequestedUntil = approachUntil = now + .8f;
        }

        internal static void Tick(Player main, float now)
        {
            bool quiet = now - Math.Max(EchelonRuntime.CommanderLastHitTime, lastCommanderHit) >= 8f;
            if (approaching != null && (!quiet || !OwnsApproach(approaching) || !CanApproach(approaching, now) ||
                main?.ActiveHealthController?.IsAlive != true || EchelonRuntime.IsCommanderDowned ||
                EchelonRuntime.IsPlayerDowned(main))) StopApproach();
            if (requestedMedic != null && (requestedMedic.MedicRequestedUntil <= now ||
                !CanAssist(requestedMedic) || !ReferenceEquals(requestedActor, requestedMedic.Player) ||
                main?.ActiveHealthController?.IsAlive != true || EchelonRuntime.IsCommanderDowned ||
                EchelonRuntime.IsPlayerDowned(main))) CancelRequest();
            if (now < nextScan) return;
            nextScan = now + .50f;
            // External rescue can own the downed state without setting the built-in flag.
            if (!DemoRoleSkills.HasRolePassive(EchelonRole.Medic) || main?.ActiveHealthController?.IsAlive != true ||
                EchelonRuntime.IsCommanderDowned || EchelonRuntime.IsPlayerDowned(main))
            {
                ClearCommanderRequests();
                return;
            }
            var members = EchelonRuntime.ActiveMembers;
            bool manual = false;
            // All medics consider the commander first. A pending call always takes precedence over autonomous care.
            for (int i = 0; i < members.Count; ++i)
            {
                var medic = members[i];
                if (medic == null || medic.MedicRequestedUntil <= now || OwnsApproach(medic)) continue;
                if (!CanAssist(medic))
                {
                    medic.MedicRequestedUntil = 0f;
                    continue;
                }
                manual = true;
                StopApproach();
                if ((main.Position - medic.Player.Position).sqrMagnitude <= 3.2f * 3.2f &&
                    Treat(medic, main, true, now, null)) return;
            }
            EchelonMemberState runner = null;
            float bestSq = float.PositiveInfinity;
            for (int i = 0; i < members.Count; ++i)
            {
                var medic = members[i];
                if (!CanAssist(medic) || (medic.MedicRequestedUntil > now && !OwnsApproach(medic))) continue;
                if (!quiet || !Safe(medic, now))
                {
                    continue;
                }
                float sq = (main.Position - medic.Player.Position).sqrMagnitude;
                if (sq <= RangeSquared)
                {
                    if (OwnsApproach(medic)) StopApproach();
                    if (Treat(medic, main, false, now, null)) return;
                    continue;
                }
                if (manual || (ReferenceEquals(stalled, medic) && now < retryAt) ||
                    (approaching != null && !OwnsApproach(medic)) || !(sq < bestSq)) continue;
                if (!CanApproach(medic, now))
                {
                    continue;
                }
                runner = medic;
                bestSq = sq;
            }
            if (!manual && quiet) ApproachCommander(main, now, runner, bestSq);
            for (int i = 0; i < members.Count; ++i)
            {
                var medic = members[i];
                if (!CanAssist(medic) || medic.MedicRequestedUntil > now || !Safe(medic, now)) continue;
                for (int j = 0; j < members.Count; ++j)
                {
                    var ally = members[j];
                    if (i == j || !DemoRoleSkills.IsCurrent(ally) || ally.BotOwner?.Medecine?.Using == true || !Safe(ally, now) ||
                        (medic.Player.Position - ally.Player.Position).sqrMagnitude > RangeSquared) continue;
                    if (Treat(medic, ally.Player, false, now, ally)) return;
                }
                // Self-triage is only a last resort when the bot has no usable item for a heavy bleed.
                var bot = medic.BotOwner;
                if (bot?.Medecine != null && !EchelonRuntime.HasUsableHeavyBleedMedKit(bot.Medecine.FirstAid) &&
                    HasActiveHeavyBleeding(medic.Player.ActiveHealthController) &&
                    !EchelonRuntime.TryDeferSelfTriageForMedSupply(bot) && Treat(medic, medic.Player, false, now, medic))
                    return;
            }
        }

        private static bool Treat(EchelonMemberState medic, Player patient, bool requested, float now, EchelonMemberState ally)
        {
            var id = patient?.ProfileId;
            if (string.IsNullOrEmpty(id) || patient.HandsController is Player.MedsController ||
                (ally == null ? now < EchelonRuntime.CommanderInvulnerableUntil :
                    now < ally.InvulnerableUntil || ally.HasUrgentRescueTask || ally.IsPrimaryRescuer || ally.IsBagOpenByCommander) ||
                (!ReferenceEquals(medic.Player, patient) &&
                    !EchelonRescueSystem.HasValidReviveContact(medic.Player.Position, patient.Position, requested ? 3.2f : 6.5f))) return false;
            Patients.TryGetValue(id, out var budget);
            if (budget.Used >= Limit)
            {
                if (requested)
                {
                    medic.MedicRequestedUntil = 0f;
                    Notice(medic, ExiliumLanguage.Choice("本局治疗次数已用完", "No treatments left this raid."));
                }
                return false;
            }
            if (now < budget.Ready - (requested ? 25f : 0f))
            {
                return false;
            }
            var hc = patient.ActiveHealthController;
            if (hc == null || !hc.IsAlive) return false;
            if (requested) medic.MedicRequestedUntil = 0f;
            if (!TryHeal(hc, requested, out bool surgery))
            {
                if (requested) Notice(medic, ExiliumLanguage.Choice("目前无需治疗", "No treatment needed."));
                return false;
            }
            Patients[id] = (++budget.Used, now + 30f);
            if (ally == null)
            {
                ClearCommanderRequests();
            }
            string who = ally == null ? ExiliumLanguage.Choice("指挥官", "Commander") : ExiliumLanguage.Display(ally.Nickname);
            string action = surgery ? ExiliumLanguage.Choice("战地手术", "Field surgery") : ExiliumLanguage.Choice("战地包扎", "First aid");
            Notice(medic, $"{action} · {who}  {budget.Used}/{Limit}");
            return true;
        }

        private static void ClearCommanderRequests()
        {
            StopApproach();
            CancelRequest();
            var squad = EchelonRuntime.ActiveMembers;
            for (int i = 0; i < squad.Count; ++i)
                if (squad[i] != null) squad[i].MedicRequestedUntil = 0f;
        }

        private static void Notice(EchelonMemberState medic, string message) =>
            EchelonRaidManager.NotificationManagerClass_Notify($"[{ExiliumLanguage.Display(medic.Nickname)} Lv.{DemoFrame.Tier}] {message}");

        private static bool HasActiveHeavyBleeding(ActiveHealthController hc)
        {
            if (hc == null) return false;
            if (hc.FindActiveEffect<IHeavyBleeding>(EBodyPart.Common) != null) return true;
            for (int i = 0; i < MedicalParts.Length; i++)
                if (hc.FindActiveEffect<IHeavyBleeding>(MedicalParts[i]) != null) return true;
            return false;
        }

        private static readonly EBodyPart[] MedicalParts = { EBodyPart.Head, EBodyPart.Chest, EBodyPart.Stomach,
            EBodyPart.LeftArm, EBodyPart.RightArm, EBodyPart.LeftLeg, EBodyPart.RightLeg };

        internal static bool TryHeal(ActiveHealthController hc, bool requested, out bool surgery)
        {
            surgery = false;
            if (hc == null || !hc.IsAlive) return false;
            bool trauma = HasActiveHeavyBleeding(hc);
            if (!trauma)
            {
                foreach (var part in Limbs)
                {
                    if (!hc.IsBodyPartDestroyed(part)) continue;
                    // Mono multiplies the current cap by this value before applying the surgery skill.
                    bool restored = DemoFrame.Tier == 5 ? hc.FullRestoreBodyPart(part) : hc.RestoreBodyPart(part, .75f);
                    if (!restored) continue;
                    hc.RemoveNegativeEffects(part);
                    hc.ChangeHealth(part, Math.Max(15f, hc.GetBodyPartHealth(part).Maximum * .45f), default);
                    surgery = true;
                    return true;
                }
            }

            bool NeedsAid(EBodyPart part) => hc.FindActiveEffect<ILightBleeding>(part) != null ||
                hc.FindActiveEffect<IFracture>(part) != null;
            bool injured = trauma || NeedsAid(EBodyPart.Common);
            for (int i = 0; !injured && i < MedicalParts.Length; ++i)
            {
                var part = MedicalParts[i];
                var hp = hc.GetBodyPartHealth(part);
                injured = NeedsAid(part) || (hp.Maximum > 0f && !hc.IsBodyPartDestroyed(part) &&
                    hp.Current < hp.Maximum * (requested ? .99f : .82f));
            }
            if (!injured) return false;
            foreach (var part in MedicalParts)
            {
                hc.RemoveNegativeEffects(part);
                if (hc.IsBodyPartDestroyed(part)) continue;
                var hp = hc.GetBodyPartHealth(part);
                if (hp.Maximum > 0f && hp.Current < hp.Maximum)
                    hc.ChangeHealth(part, hp.Maximum * (DemoFrame.Tier == 5 ? .55f : .40f), default);
            }
            return true;
        }

        internal static void OnRevived(string rescuerId, string patientId, bool commander)
        {
            if (string.IsNullOrEmpty(patientId) || string.IsNullOrEmpty(rescuerId)) return;
            try
            {
                if (!EchelonRuntime.TryGetMember(rescuerId, out var medic) || !DemoRoleSkills.IsCurrent(medic) ||
                    DemoRoles.Resolve(medic) != EchelonRole.Medic) return;
                Player patient = DemoRoleSkills.Commander;
                if (!commander)
                {
                    if (!EchelonRuntime.TryGetMember(patientId, out var member) || !DemoRoleSkills.IsCurrent(member)) return;
                    patient = member.Player;
                }
                if (patient == null || patient.ProfileId != patientId || patient.ActiveHealthController?.IsAlive != true) return;
                if (commander) ClearCommanderRequests();
                var hc = patient.ActiveHealthController;
                hc.RemoveNegativeEffects(EBodyPart.Common);
                foreach (var part in MedicalParts)
                {
                    if (hc.IsBodyPartDestroyed(part))
                    {
                        if (DemoFrame.Tier != 5 || !hc.FullRestoreBodyPart(part)) continue;
                    }
                    var hp = hc.GetBodyPartHealth(part);
                    if (hp.Current < hp.Maximum)
                        hc.ChangeHealth(part, (hp.Maximum - hp.Current) * (DemoFrame.Tier == 5 ? 1f : .4f), default);
                }
            }
            catch (Exception ex) { DemoRoleSkills.Warn(ex); }
        }
    }
}
