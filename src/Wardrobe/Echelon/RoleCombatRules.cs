using System;

namespace Gfl2.ExiliumProgression.Client
{
    // Per escort, per raid. Ending an effect (including a down or a mode change)
    // must never refund a once-per-raid activation.
    internal sealed class RoleCombatState
    {
        internal bool Spent { get; private set; }
        private bool designating;
        private float burstUntil;
        private float anchoredAt = -1f;
        private float killUntil;

        internal bool TryActivate(float now, float duration)
        {
            if (Spent) return false;
            Spent = true;
            burstUntil = now + duration;
            return true;
        }

        internal bool InBurst(float now) => now < burstUntil;
        internal bool TryBeginDesignation()
        {
            if (Spent || designating) return false;
            designating = true;
            return true;
        }
        internal void EndDesignation(bool applied)
        {
            designating = false;
            if (applied) Spent = true;
        }
        internal bool AfterKill(float now) => now < killUntil;
        internal void RewardKill(float now, bool melee) => killUntil = now + (melee ? 3f : 5f);
        internal void EndBurst() => burstUntil = 0f;

        internal void Cancel()
        {
            burstUntil = killUntil = 0f;
            anchoredAt = -1f;
        }

        internal bool Concealed(float now, bool anchored)
        {
            if (!anchored) anchoredAt = -1f;
            else if (anchoredAt < 0f) anchoredAt = now;
            return anchoredAt >= 0f && now - anchoredAt >= 3f;
        }
    }

    internal static class RoleCombatRules
    {
        internal static bool Precision(int tier, bool anchored, float distance, float height, float minDistance = 45f) =>
            tier >= 3 && anchored && (distance >= minDistance || height >= 1.5f);

        // Compare only candidates that are alive, visible and hostile.
        internal static bool PreferTarget(int rank, float health, float distance,
            int bestRank, float bestHealth, float bestDistance)
        {
            if (rank == 0) return false;
            if (rank != bestRank) return rank > bestRank; // boss (2) before follower (1)
            if (rank == 1 && health != bestHealth) return health > bestHealth;
            return distance < bestDistance;
        }

        internal static float MeleeReduction(int tier, bool charging, bool burst, bool kill)
        {
            float rush = !charging ? 0f : burst ? .50f : tier >= 5 ? .35f : .25f;
            return Math.Max(rush, kill ? .30f : 0f);
        }

        internal static float MeleeSpeed(bool charging, bool burst, bool kill, float chargeKeyMult = 1f, float killChaseKeyMult = 1f) =>
            charging && burst ? 1.25f * chargeKeyMult
            : kill ? 1.20f * killChaseKeyMult
            : charging ? 1.12f * chargeKeyMult
            : 1f;

        private static readonly int[] Torso = { 2, 3, 4, 4, 5, 6 };
        private static readonly int[] Face = { 0, 1, 2, 3, 3, 4 };
        private static readonly float[] Delay = { 18, 17, 16, 15, 14, 12 };
        private static readonly float[] Rate = { .030f, .033f, .036f, .040f, .045f, .050f };
        private static readonly float[] Slash = { 46, 65, 84, 103, 166, 293 };
        private static readonly float[] Stab = { 56, 79, 101, 125, 199, 415 };
        internal static int FrameClass(int tier, int zone, bool face) =>
            zone != 0 ? Torso[tier - 1] : face ? Face[tier - 1] : tier;

        internal static float BladeDamage(int tier, bool stab) => (stab ? Stab : Slash)[tier - 1];

        internal static float Recharge(int tier, float now, float lastCheck, float lastCombat,
            float delayReductionSec = 0f, float rateMult = 1f)
        {
            float delay = Math.Max(0f, Delay[tier - 1] - delayReductionSec);
            return Math.Max(0f, now - Math.Max(lastCheck, lastCombat + delay)) * Rate[tier - 1] * rateMult;
        }

        internal static float Restore(float durability, float capacity, float fraction) =>
            Math.Min(capacity, durability + fraction * capacity);

        internal static float FrameLinerCapacity(float outerCapacity) =>
            (float)Math.Ceiling(outerCapacity * 0.5f);

        private static readonly float[] HeadRicochet = { 0f, .08f, .14f, .16f, .22f, .24f };
        internal static float FrameHeadRicochetChance(int tier, int zone, bool face) =>
            zone == 0 && !face && tier >= 2 && tier <= 6 ? HeadRicochet[tier - 1] : 0f;

        // Progressive EFT-like penetration curve: high-pen rounds (M995/BS/SNB/M61) can still crack Lv.6/Class-7.
        internal static float FramePenetrationChance(int armorClass, float durRatio, float penPower)
        {
            if (armorClass <= 0 || durRatio <= 0f) return 1f;
            float r = durRatio < 0f ? 0f : durRatio > 1f ? 1f : durRatio;
            float effArmor = (121f - 5000f / (45f + r * 200f)) * armorClass * 0.1f;
            if (penPower >= effArmor)
            {
                float over = 0.90f + 0.01f * (penPower - effArmor);
                return over > 1f ? 1f : over;
            }
            float gap = effArmor - penPower;
            if (gap >= 15f) return 0f;
            float rem = 15f - gap;
            return 0.4f * rem * rem / 100f;
        }
    }
}
