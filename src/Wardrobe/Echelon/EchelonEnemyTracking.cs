using System;
using EFT;
using HarmonyLib;

namespace Gfl2.Destroyer
{
    // A removed EnemyInfo keeps its old PriorityIndex. A pending sight check
    // can still write its Distance after EFT has compacted or reused the slot.
    internal static class EchelonEnemyTracking
    {
        internal static void Install(Harmony harmony)
        {
            void Guard(string method, string prefix, params Type[] arguments)
            {
                try
                {
                    var original = AccessTools.DeclaredMethod(typeof(BotEnemiesController), method, arguments);
                    if (original == null) throw new MissingMethodException(nameof(BotEnemiesController), method);
                    harmony.Patch(original, prefix: new HarmonyMethod(typeof(EchelonEnemyTracking), prefix));
                }
                catch (Exception ex)
                {
                    Rendering.Plugin.Log?.LogWarning($"[Echelon/Vision] Failed to guard {method}: {ex.GetBaseException().Message}");
                }
            }
            Guard(nameof(BotEnemiesController.UpdateFor), nameof(CurrentTarget), typeof(EnemyInfo));
            Guard(nameof(BotEnemiesController.ChangeByIndex), nameof(ValidSwap), typeof(int), typeof(int));
            Guard(nameof(BotEnemiesController.SetInfo), nameof(ReserveTail), typeof(IPlayer), typeof(EnemyInfo));
        }

        private static bool CurrentTarget(BotEnemiesController __instance, EnemyInfo __0)
        {
            if (__0 == null) return false;
            int index = __0.PriorityIndex;
            var slots = __instance.SortedInfos;
            return slots != null && index >= 0 && index < __instance._countEnemies &&
                   index < slots.Length && Gfl2Ref.Same(slots[index], __0);
        }

        // Check both indices before EFT writes either slot. An exception after the
        // first write would leave the table and the surviving enemy's index corrupt.
        private static bool ValidSwap(BotEnemiesController __instance, int __0, int __1)
        {
            var slots = __instance.SortedInfos;
            if (slots == null) return false;
            int count = Math.Min(__instance._countEnemies, slots.Length);
            return __0 >= 0 && __0 < count && __1 >= 0 && __1 < count &&
                   slots[__0]?.PriorityIndex == __0 && slots[__1]?.PriorityIndex == __1;
        }

        // EFT 4.1.6 Remove shifts entries by reading slots[i+1], including the
        // empty sentinel after the last target. Grow only on reaching that limit.
        private static void ReserveTail(BotEnemiesController __instance)
        {
            var slots = __instance.SortedInfos;
            if (slots == null || __instance._countEnemies < slots.Length - 1) return;
            int newLen = Math.Max(slots.Length * 2, __instance._countEnemies + 2);
            var grown = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<EnemyInfo>(newLen);
            for (int i = 0; i < slots.Length; i++) grown[i] = slots[i];
            __instance.SortedInfos = grown;
        }
    }
}
