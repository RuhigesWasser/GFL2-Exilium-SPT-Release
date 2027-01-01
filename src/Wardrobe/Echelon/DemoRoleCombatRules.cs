using System;

namespace Gfl2.ExiliumProgression.Client
{
    internal sealed class RoleCombatState
    {
        private float anchoredAt = -1f;
        private float killUntil;

        internal bool AfterKill(float now) => now < killUntil;
        internal void RewardKill(float now, bool melee) => killUntil = now + (melee ? 3f : 5f);

        internal void Cancel()
        {
            killUntil = 0f;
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
        internal static bool Precision(int tier, bool anchored, float distance, float height) =>
            (tier == 3 || tier == 5) && anchored && (distance >= 45f || height >= 1.5f);

        internal static float MeleeReduction(int tier, bool charging, bool kill)
        {
            float rush = !charging ? 0f : tier == 5 ? .35f : .25f;
            return Math.Max(rush, kill ? .30f : 0f);
        }

        internal static float MeleeSpeed(bool charging, bool kill) =>
            kill ? 1.20f : charging ? 1.12f : 1f;
    }
}
