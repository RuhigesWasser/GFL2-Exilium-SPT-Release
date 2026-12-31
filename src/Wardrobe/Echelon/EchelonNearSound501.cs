using System;
using System.Reflection;
using EFT;
using HarmonyLib;
using UnityEngine;

namespace Gfl2.Destroyer
{
    public static partial class EchelonRuntime
    {
        // 48982 can invoke the sound delegate inline and schedule individual listeners.
        // Observe only the eventual per-sensor dispatch. Never scan for actors or emit sounds.
        [ThreadStatic] private static IntPtr pendingNearSensor501;

        private static bool InstallNearSound501(Harmony owner, Action<string> info, Action<string> warn)
        {
            if (owner == null) return false;
            MethodInfo target = null, before = null, after = null;
            try
            {
                const BindingFlags instance = BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly;
                const BindingFlags local = BindingFlags.Static | BindingFlags.NonPublic;
                var args = new[] { typeof(IPlayer), typeof(Vector3), typeof(float), typeof(AISoundType) };
                target = typeof(BotHearingSensor).GetMethod("OnSoundPlayedInner", instance, null, args, null);
                if (target == null || target.IsGenericMethod || target.ReturnType != typeof(void)) return false;
                var signature = target.GetParameters();
                if (signature[0].Name != "player" || signature[1].Name != "position" ||
                    signature[2].Name != "power" || signature[3].Name != "type") return false;
                for (int i = 0; i < args.Length; ++i)
                    if (signature[i].ParameterType != args[i]) return false;
                before = typeof(EchelonRuntime).GetMethod(nameof(BeforeNearSound501), local);
                after = typeof(EchelonRuntime).GetMethod(nameof(AfterNearSound501), local);
                if (before == null || after == null) return false;
                owner.Patch(target, prefix: new HarmonyMethod(before), postfix: new HarmonyMethod(after));
            }
            catch (Exception e)
            {
                if (target != null && before != null) try { owner.Unpatch(target, before); } catch { }
                if (target != null && after != null) try { owner.Unpatch(target, after); } catch { }
                try { warn?.Invoke("[GFL2-Echelon] Optional near hearing unavailable: " + e.GetBaseException().GetType().Name); } catch { }
                return false;
            }
            try { info?.Invoke("[GFL2-Echelon] Enabled local near-sound fallback."); } catch { }
            return true;
        }

        // Save only an identity token for this synchronous dispatch. A nested sound
        // temporarily replaces it and restores the parent via Harmony's call-local state.
        private static void BeforeNearSound501(BotHearingSensor __instance, out IntPtr __state)
        {
            __state = pendingNearSensor501;
            pendingNearSensor501 = IntPtr.Zero;
            if (hearingThread501 != Environment.CurrentManagedThreadId ||
                LootSettledForCurrentRaid || ActiveMembers.Count == 0) return;
            try { if (__instance != null) pendingNearSensor501 = __instance.Pointer; }
            catch { }
        }

        // Called before any filtering in the existing SoundHeared observer.
        // Both acceptance and explicit refusal settle this event for this sensor.
        private static void NoteNearDecision501(BotHearingSensor sensor)
        {
            if (pendingNearSensor501 == IntPtr.Zero) return;
            try
            {
                if (sensor == null || sensor.Pointer == pendingNearSensor501)
                    pendingNearSensor501 = IntPtr.Zero;
            }
            catch { pendingNearSensor501 = IntPtr.Zero; }
        }

        private static void AfterNearSound501(BotHearingSensor __instance, IPlayer __0, Vector3 __1,
            float __2, AISoundType __3, bool __runOriginal, IntPtr __state)
        {
            var pending = pendingNearSensor501;
            pendingNearSensor501 = __state;
            if (pending == IntPtr.Zero || !__runOriginal || hearingThread501 != Environment.CurrentManagedThreadId ||
                LootSettledForCurrentRaid || ActiveMembers.Count == 0 || __0 == null ||
                !(__2 > 0f && __2 < float.MaxValue) || !ValidBearing(__1)) return;
            float range;
            switch (__3)
            {
                case AISoundType.step: range = 8f; break;
                case AISoundType.silencedGun: range = 16f; break;
                case AISoundType.gun: range = 24f; break;
                default: return;
            }
            try
            {
                if (__instance == null || __instance.Pointer != pending) return;
                var bot = __instance._botOwner;
                if (bot == null || !TryGetMemberByBot(bot, out var m) ||
                    !Gfl2Ref.Same(bot.HearingSensor, __instance) || !CanListen501(m, bot) ||
                    Gfl2Ref.Same(__0, m.Player) || Gfl2Ref.Same(__0, m.Commander) || __0.IsYourPlayer ||
                    __0.HealthController?.IsAlive != true || bot.BotsGroup?.IsAlly(__0) != false) return;
                float limit = range * range;
                if (!((__1 - bot.Position).sqrMagnitude <= limit &&
                      (__1 - m.Commander.Position).sqrMagnitude <= limit) ||
                    !__instance.IsSoundHeard(__1, __2, __3, out float distance) ||
                    !(distance >= 0f && distance <= range)) return;

                // Outside the guaranteed footstep zone the native sensor can decline a
                // step probabilistically without ever calling SoundHeared. Never reroll.
                if (__3 == AISoundType.step &&
                    !(distance < __instance._botSettings.Current.CloseHearingSense)) return;
                // A wall can deny the eventual shot, never a verified sound.
                // Preserve the reported position. The common queue raises a step exactly once.
                AcceptNearSound501(m, __0, __1, __3);
            }
            catch { } // Abandon stale listeners without affecting EFT or any other sensor.
        }
    }
}
