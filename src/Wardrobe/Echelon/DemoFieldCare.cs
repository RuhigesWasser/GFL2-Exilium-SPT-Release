using System;
using System.Collections.Generic;
using EFT;
using EFT.HealthSystem;
using Gfl2.ExiliumProgression.Client;
using UnityEngine;

namespace Gfl2.Destroyer
{
    // 4.1.6 already handles surgery, bleeding, medic movement and revives.
    // Only the raid host may add HP, and only to intact parts outside combat.
    internal static class DemoFieldCare
    {
        private const int Limit = 5;
        private static readonly EBodyPart[] Parts = { EBodyPart.Head, EBodyPart.Chest, EBodyPart.Stomach,
            EBodyPart.LeftArm, EBodyPart.RightArm, EBodyPart.LeftLeg, EBodyPart.RightLeg };

        private sealed class Patient
        {
            internal EchelonMemberState Member;
            internal ActiveHealthController Health;
            internal readonly float[] Previous = new float[Parts.Length];
            internal float LastDanger, LastCare = float.NegativeInfinity;
            internal float Lowest;
            internal int Used;
        }

        private static readonly Dictionary<string, Patient> Patients = new Dictionary<string, Patient>(StringComparer.Ordinal);
        private static readonly List<Patient> Ready = new List<Patient>(5);
        private static float nextCheck, squadDanger;
        private static bool warned;

        internal static void ResetRaid()
        {
            Patients.Clear();
            Ready.Clear();
            nextCheck = squadDanger = 0f;
            warned = false;
        }

        internal static void Tick(Player main)
        {
            float now = Time.time;
            if (Time.timeScale <= 0f) return;
            try
            {
                if (main?.HandsController is Player.FirearmController gun && gun.IsTriggerPressed)
                    squadDanger = now;
                if (now < nextCheck) return;
                nextCheck = now + 1f;
                if (!EchelonSettings.Current.MasterEnabled || main == null || !main.IsYourPlayer ||
                    (main.Side != EPlayerSide.Usec && main.Side != EPlayerSide.Bear) ||
                    EchelonRaidManager.IsRemoteFikaClient() || EchelonRuntime.AllowCommanderGenuineDeath ||
                    EchelonRuntime.AnyMemberDowned() || EchelonRuntime.IsPlayerDowned(main) ||
                    main.ActiveHealthController?.IsAlive != true || main.ActiveHealthController.IsBodyPartDestroyed(EBodyPart.Head) ||
                    main.ActiveHealthController.IsBodyPartDestroyed(EBodyPart.Chest))
                {
                    squadDanger = now;
                    return;
                }

                Ready.Clear();
                squadDanger = Math.Max(squadDanger, Math.Max(EchelonRuntime.LastSquadHitTime, EchelonRuntime.CommanderLastHitTime));
                if (main.HandsController is Player.MedsController || now < EchelonRuntime.CommanderInvulnerableUntil)
                    squadDanger = now;
                else Scan(main, null, now);

                var members = EchelonRuntime.ActiveMembers;
                bool pending = false;
                for (int i = 0; i < members.Count; i++)
                {
                    var m = members[i];
                    if (m == null || !m.IsAlive || m.IsDowned || m.AllowGenuineDeath || !m.Player.IsAI || m.Player.IsYourPlayer ||
                        !ReferenceEquals(m.Commander, main) || m.Player.ProfileId != m.ProfileId ||
                        !EchelonRuntime.TryGetMember(m.ProfileId, out var registered) || !ReferenceEquals(registered, m) ||
                        m.BotOwner == null || m.BotOwner.BotState != EBotState.Active ||
                        EchelonRuntime.FrameTier?.Invoke(m) != DemoFrame.Tier || EchelonRuntime.RoleOf(m) == EchelonRole.Unknown)
                        continue;
                    if (InCombat(m, now) || m.IsPrimaryRescuer || m.HasUrgentRescueTask || now < m.InvulnerableUntil)
                    {
                        squadDanger = now;
                        return;
                    }
                    squadDanger = Math.Max(squadDanger, Math.Max(DemoFrameArmor.LastHit(m),
                        Math.Max(m.LastHostileHitAt, m.LastCombatEngageTime)));
                    pending |= m.MedicRequestedUntil > now;
                    if (m.IsBagOpenByCommander || m.BotOwner.Medecine?.Using == true ||
                        m.Player.HandsController is Player.MedsController) continue;
                    Scan(m.Player, m, now);
                }
                if (now - squadDanger < 8f) return;

                if (EchelonRuntime.RoleBonusesEnabled) TreatNearby(main, now, pending);
                bool high = DemoFrame.Tier == 5;
                for (int i = 0; i < Ready.Count; i++)
                {
                    var p = Ready[i];
                    // No catch-up after a long frame, no passive for the commander.
                    if (p.Member == null || p.Member.MedicRequestedUntil > now || p.Lowest >= 1f || p.LastCare == now ||
                        now - Math.Max(p.LastDanger, squadDanger) < (high ? 42f : 48f)) continue;
                    Apply(p, high ? .005f : .004f);
                }
            }
            catch (Exception error)
            {
                // A disappearing actor must not interrupt rescue or movement processing.
                squadDanger = now;
                if (!warned) Rendering.Plugin.Log?.LogWarning("[Escort care] Skipped treatment: " + error.Message);
                warned = true;
            }
        }

        private static bool InCombat(EchelonMemberState m, float now)
        {
            var bot = m.BotOwner;
            if (bot.Memory == null || bot.Memory.IsUnderFire || bot.ShootData?.Shooting == true ||
                m.GrenadeBusyUntil > now || EchelonRuntime.IsMeleeCharging(m)) return true;
            // Unlike the close-contact selector this check must not reassign GoalEnemy.
            bool Visible(EnemyInfo e) => e?.IsVisible == true && e.Person?.HealthController?.IsAlive != false &&
                !EchelonRuntime.IsForbiddenNeutralTarget(e.Person);
            if (Visible(bot.Memory.GoalEnemy)) return true;
            var known = bot.EnemiesController?.EnemyInfos;
            if (known != null)
                foreach (var pair in known)
                    if (Visible(pair.Value)) return true;
            return EchelonRuntime.SainHasNearbyContact?.Invoke(m) == true;
        }

        private static void Scan(Player player, EchelonMemberState m, float now)
        {
            var hc = player.ActiveHealthController;
            if (hc?.IsAlive != true || string.IsNullOrEmpty(player.ProfileId)) return;
            if (!Patients.TryGetValue(player.ProfileId, out var p))
                Patients.Add(player.ProfileId, p = new Patient());
            // A replacement body restarts its quiet period, not its treatment allowance.
            if (!ReferenceEquals(p.Member, m) || !ReferenceEquals(p.Health, hc))
            {
                p.Member = m;
                p.Health = hc;
                p.LastDanger = now;
            }

            bool Bleeding(EBodyPart part) => hc.FindActiveEffect<IHeavyBleeding>(part) != null ||
                hc.FindActiveEffect<ILightBleeding>(part) != null;
            bool blocked = Bleeding(EBodyPart.Common);
            p.Lowest = 1f;
            for (int i = 0; i < Parts.Length; i++)
            {
                var part = Parts[i];
                var hp = hc.GetBodyPartHealth(part, false);
                if (hp.Current < p.Previous[i]) p.LastDanger = now;
                p.Previous[i] = hp.Current;
                if (Bleeding(part)) blocked = true;
                if (hc.IsBodyPartDestroyed(part) || !(hp.Current > 0f && hp.Maximum > 0f))
                {
                    if (part == EBodyPart.Head || part == EBodyPart.Chest) blocked = true;
                    continue;
                }
                p.Lowest = Math.Min(p.Lowest, hp.Current / hp.Maximum);
            }
            if (blocked) p.LastDanger = now;
            else if (now - p.LastDanger >= 8f) Ready.Add(p);
        }

        private static void TreatNearby(Player main, float now, bool pending)
        {
            // Manual requests use the existing 20 s movement order, never issue an AI order here.
            for (int i = 0; i < Ready.Count; i++)
            {
                var medic = Ready[i].Member;
                if (medic == null || EchelonRuntime.RoleOf(medic) != EchelonRole.Medic ||
                    EchelonRuntime.RoleTier?.Invoke(medic) != DemoFrame.Tier || medic.UrgentRegroupUntil > now ||
                    medic.Order == EchelonOrder.RegroupUrgent || medic.TacticalAction != EchelonTacticalActionType.None) continue;
                bool requested = medic.MedicRequestedUntil > now;
                if (pending && !requested) continue;
                for (int j = 0; j < Ready.Count; j++)
                {
                    var p = Ready[j];
                    if (p.Member == medic || (requested && p.Member != null)) continue;
                    if (!requested && (p.Lowest >= .82f || p.Used >= Limit || now - p.LastCare < 30f)) continue;
                    var other = p.Member?.Player ?? main;
                    if (!EchelonRescueSystem.HasValidReviveContact(medic.Player.Position, other.Position, requested ? 3.2f : 6.5f)) continue;
                    if (requested)
                    {
                        medic.MedicRequestedUntil = 0f;
                        if (p.Used >= Limit || p.Lowest >= .99f || now - p.LastCare < 5f)
                        {
                            string why = p.Used >= Limit ? (ExiliumLanguage.Active ? "No treatments left this raid." : "本局治疗次数已用完") :
                                p.Lowest >= .99f ? (ExiliumLanguage.Active ? "No treatment needed." : "目前无需治疗") :
                                (ExiliumLanguage.Active ? "Treatment on cooldown." : "治疗冷却中");
                            EchelonRaidManager.NotificationManagerClass_Notify(why);
                            return;
                        }
                    }
                    if (!Apply(p, DemoFrame.Tier == 5 ? .55f : .40f)) continue;
                    p.Used++;
                    p.LastCare = now;
                    if (p.Member == null)
                        foreach (var ally in EchelonRuntime.ActiveMembers)
                            if (ally != null) ally.MedicRequestedUntil = 0f;
                    string who = p.Member == null ? (ExiliumLanguage.Active ? "Commander" : "指挥官") : ExiliumLanguage.Display(p.Member.Nickname);
                    string action = ExiliumLanguage.Active ? "First aid" : "战地治疗";
                    EchelonRaidManager.NotificationManagerClass_Notify($"[{ExiliumLanguage.Display(medic.Nickname)}] {action} · {who} {p.Used}/{Limit}");
                    return;
                }
            }
        }

        private static bool Apply(Patient p, float fraction)
        {
            bool changed = false;
            for (int i = 0; i < Parts.Length; i++)
            {
                var part = Parts[i];
                var hc = p.Health;
                if (hc.IsBodyPartDestroyed(part)) continue;
                var hp = hc.GetBodyPartHealth(part, false);
                if (!(hp.Current > 0f && hp.Current < hp.Maximum)) continue;
                float before = hp.Current;
                hc.ChangeHealth(part, Math.Min(hp.Maximum - before, hp.Maximum * fraction), default);
                p.Previous[i] = hc.GetBodyPartHealth(part, false).Current;
                changed |= p.Previous[i] > before;
            }
            return changed;
        }
    }
}
