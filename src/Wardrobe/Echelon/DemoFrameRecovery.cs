using System;
using System.Collections.Generic;
using EFT;
using EFT.HealthSystem;

namespace Gfl2.Destroyer
{
    // Local escort frames only. This passive neither invokes nor spends field care.
    internal static class DemoFrameRecovery
    {
        // Triple the frame armor's quiet time, one ninth of its fraction per second.
        private const float Delay3 = 48f, Delay5 = 42f;
        private const float Rate3 = .004f, Rate5 = .005f;
        private static readonly EBodyPart[] Parts = { EBodyPart.Head, EBodyPart.Chest, EBodyPart.Stomach,
            EBodyPart.LeftArm, EBodyPart.RightArm, EBodyPart.LeftLeg, EBodyPart.RightLeg };

        [Flags]
        private enum Injury : byte
        {
            None = 0, Light = 1, Heavy = 2, Bleed = Light | Heavy, Fracture = 4, Black = 8
        }

        private sealed class Record
        {
            internal EchelonMemberState Member;
            internal Player Player;
            internal ActiveHealthController Health;
            internal int Tier;
            internal float LastDanger, LastScan, Seen;
            internal EnemyInfo VisibleGoal, VisibleTrack;
            internal float NextThreatCheck;
            internal bool Threat;
            internal readonly float[] Previous = new float[Parts.Length];
            // Last slot also covers controllers reporting an effect only via Common.
            internal readonly Injury[] Injuries = new Injury[Parts.Length + 1];
            internal bool Bleeding;
            internal float RetryRepairAt, RetryBleedAt;
        }

        private static readonly List<Record> Records = new(4);

        internal static void ResetRaid() => Records.Clear();

        internal static void Forget(EchelonMemberState m)
        {
            for (int i = Records.Count - 1; i >= 0; --i)
                if (ReferenceEquals(Records[i].Member, m)) Records.RemoveAt(i);
        }

        // Called after field care by the local role tick. A new body, controller or
        // preset starts a new quiet period, even if its profile ID is unchanged.
        internal static void Tick(float now)
        {
            int tier = DemoFrame.Tier;
            if (!DemoRoleSkills.Active || (tier != 3 && tier != 5) || EchelonRaidManager.IsRemoteFikaClient())
            {
                ResetRaid();
                return;
            }
            var members = EchelonRuntime.ActiveMembers;
            for (int i = 0; i < members.Count; ++i)
            {
                var m = members[i];
                try
                {
                    if (!DemoRoleSkills.IsCurrent(m) || !m.Player.IsAI || Gfl2Ref.Same(m.Player, DemoRoleSkills.Commander) ||
                        EchelonRuntime.FrameTier?.Invoke(m) != tier || EchelonRuntime.IsPlayerDowned(m.Player)) continue;
                    var hc = m.Player.ActiveHealthController;
                    if (hc == null || !hc.IsAlive) continue;
                    Record state = null;
                    for (int j = 0; j < Records.Count; ++j)
                        if (ReferenceEquals(Records[j].Member, m)) { state = Records[j]; break; }
                    if (state == null || !Gfl2Ref.Same(state.Player, m.Player) || !Gfl2Ref.Same(state.Health, hc) ||
                        state.Tier != tier || now < state.Seen)
                    {
                        if (state != null) Forget(m);
                        state = new Record { Member = m, Player = m.Player, Health = hc, Tier = tier,
                            LastDanger = now, LastScan = now - 1f };
                        Records.Add(state);
                    }
                    state.Seen = now;
                    Check(state, now);
                }
                catch (Exception e) { Forget(m); DemoRoleSkills.Warn(e); }
            }
            for (int i = Records.Count - 1; i >= 0; --i)
                if (Records[i].Seen != now) Records.RemoveAt(i);
        }

        // A stabilized wound can remain visible in the HUD after its active phase.
        private static bool Running(IHealthEffect effect) => effect != null && effect.Active && !effect.Residual;
        private static Injury Effects(ActiveHealthController hc, EBodyPart part)
        {
            Injury found = Injury.None;
            if (Running(hc.FindActiveEffect<IHeavyBleeding>(part))) found |= Injury.Heavy;
            if (Running(hc.FindActiveEffect<ILightBleeding>(part))) found |= Injury.Light;
            if (Running(hc.FindActiveEffect<IFracture>(part))) found |= Injury.Fracture;
            return found;
        }

        // Only the active effect returned by the typed lookup. Common may be an
        // aggregate query, so never pass it to a whole-body removal operation.
        private static void Stabilize(IHealthEffect effect)
        {
            if (Running(effect)) Gfl2Cast.As<ActiveHealthController.Effect>(effect)?.ForceResidue();
        }

        private static bool StopBleeding(Record state, float now)
        {
            if (now < state.RetryBleedAt) return false;
            var hc = state.Health;
            for (int i = 0; i < state.Injuries.Length; ++i)
            {
                var part = i < Parts.Length ? Parts[i] : EBodyPart.Common;
                var flags = state.Injuries[i];
                if ((flags & Injury.Heavy) != 0) Stabilize(hc.FindActiveEffect<IHeavyBleeding>(part));
                if ((flags & Injury.Light) != 0) Stabilize(hc.FindActiveEffect<ILightBleeding>(part));
            }
            // Re-read the live effects. A deferred or rejected native transition
            // must never let HP regeneration offset active blood loss.
            for (int i = 0; i < state.Injuries.Length; ++i)
            {
                var part = i < Parts.Length ? Parts[i] : EBodyPart.Common;
                if (Running(hc.FindActiveEffect<IHeavyBleeding>(part)) ||
                    Running(hc.FindActiveEffect<ILightBleeding>(part)))
                {
                    state.RetryBleedAt = now + 3f;
                    return false;
                }
            }
            state.Bleeding = false;
            return true;
        }

        private static bool Threatening(EnemyInfo visible)
        {
            if (visible == null) return false;
            var person = visible.Person;
            // An incomplete visible contact is unsafe. Only confirmed dead or
            // downed bodies may be ignored while the native visible flag lingers.
            return person == null || (person.HealthController?.IsAlive != false &&
                                      !EchelonRuntime.IsPlayerDowned(person));
        }

        private static bool InContact(Record state, EnemyInfo goal, EnemyInfo track, float now)
        {
            if (goal?.IsVisible != true) goal = null;
            if (Gfl2Ref.Same(track, goal) || track?.IsVisible != true) track = null;
            bool changed = !Gfl2Ref.Same(goal, state.VisibleGoal) || !Gfl2Ref.Same(track, state.VisibleTrack);
            // Resolve a newly visible contact immediately. Recheck a stable pair
            // once per second, always revalidating a clear result before healing.
            if (changed || now >= state.NextThreatCheck || (!state.Threat && now - state.LastScan >= 1f))
            {
                state.VisibleGoal = goal;
                state.VisibleTrack = track;
                state.Threat = Threatening(goal) || Threatening(track);
                state.NextThreatCheck = now + 1f;
            }
            return state.Threat;
        }

        private static void Check(Record state, float now)
        {
            var m = state.Member;
            var bot = m.BotOwner;
            var memory = bot?.Memory;
            // A visible goal or a visible tracked target is still contact even when
            // the weapon is waiting for aim, reloading or forbidden to shoot.
            if (memory == null || memory.IsUnderFire || bot.ShootData?.Shooting == true ||
                EchelonRuntime.IsMeleeCharging(m) || m.GrenadeBusyUntil > now ||
                InContact(state, memory.GoalEnemy, m.TrackingEnemy, now))
            {
                state.LastDanger = now;
                return;
            }
            if (now - state.LastScan < 1f) return;
            float previousScan = state.LastScan;
            state.LastScan = now;
            var hc = state.Health;
            bool injured = false, lostHealth = false;
            Injury all = Injury.None;
            for (int i = 0; i < state.Injuries.Length; ++i)
            {
                var part = i < Parts.Length ? Parts[i] : EBodyPart.Common;
                Injury found = Effects(hc, part);
                if (part != EBodyPart.Common)
                {
                    var hp = hc.GetBodyPartHealth(part, false);
                    bool black = hc.IsBodyPartDestroyed(part);
                    if ((part == EBodyPart.Head || part == EBodyPart.Chest) &&
                        (black || !(hp.Current > 0f && hp.Maximum > 0f)))
                    {
                        state.LastDanger = now;
                        return;
                    }
                    if (hp.Current < state.Previous[i]) lostHealth = true;
                    state.Previous[i] = hp.Current;
                    if (black) found |= Injury.Black;
                    else if (hp.Current > 0f && hp.Current < hp.Maximum) injured = true;
                }
                state.Injuries[i] = found;
                all |= found;
            }
            // Bleeding can take HP from every part, including on its final tick
            // before a medic intervenes. Only suppress the fallback HP signal.
            // Incoming fire, hostile hits and the armor hit clock still win.
            bool wasBleeding = state.Bleeding;
            state.Bleeding = (all & Injury.Bleed) != 0;
            if (lostHealth && !state.Bleeding && !wasBleeding) { state.LastDanger = now; return; }
            if ((!injured && all == Injury.None) || bot.Medecine?.Using == true ||
                m.HasUrgentRescueTask || m.IsPrimaryRescuer || m.MedicRequestedUntil > now) return;

            float last = Math.Max(Math.Max(state.LastDanger, DemoFrameArmor.LastHit(m)),
                Math.Max(m.LastCombatEngageTime, m.LastHostileHitAt));
            float delay = state.Tier == 5 ? Delay5 : Delay3;
            float ready = last + delay;
            // No catch-up burst after a long frame or a loading pause.
            float seconds = Math.Min(1f, now - Math.Max(previousScan, ready));
            if (!(seconds > 0f)) return;
            if (state.Bleeding && !StopBleeding(state, now)) return;
            bool canRepair = now >= state.RetryRepairAt;
            float fraction = seconds * (state.Tier == 5 ? Rate5 : Rate3);
            for (int i = 0; i < state.Injuries.Length; ++i)
            {
                var part = i < Parts.Length ? Parts[i] : EBodyPart.Common;
                if (canRepair && (state.Injuries[i] & Injury.Fracture) != 0)
                {
                    Stabilize(hc.FindActiveEffect<IFracture>(part));
                    if (Running(hc.FindActiveEffect<IFracture>(part))) state.RetryRepairAt = now + delay;
                }
                if (part == EBodyPart.Common) continue;
                var hp = hc.GetBodyPartHealth(part, false);
                if ((state.Injuries[i] & Injury.Black) != 0)
                {
                    if (!canRepair || part == EBodyPart.Head || part == EBodyPart.Chest ||
                        !(hp.Maximum > 0f) || !hc.IsBodyPartDestroyed(part)) continue;
                    // Native surgery retains the current cap at a multiplier of 1.
                    // Never use FullRestoreBodyPart or add HP on the surgery tick.
                    bool restored = hc.RestoreBodyPart(part, 1f);
                    var after = hc.GetBodyPartHealth(part, false);
                    state.Previous[i] = after.Current;
                    if (!restored || hc.IsBodyPartDestroyed(part) ||
                        !(after.Current > 0f && after.Current <= after.Maximum)) state.RetryRepairAt = now + delay;
                    continue;
                }
                if (!(hp.Current > 0f && hp.Current < hp.Maximum) || hc.IsBodyPartDestroyed(part)) continue;
                hc.ChangeHealth(part, Math.Min(hp.Maximum - hp.Current, hp.Maximum * fraction), default);
                state.Previous[i] = hc.GetBodyPartHealth(part, false).Current;
            }
        }
    }
}
