using System;
using System.Reflection;
using EFT;
using HarmonyLib;
using UnityEngine;

namespace Gfl2.Destroyer
{
    public static partial class EchelonRuntime
    {
        private const float VoiceRange501 = 40f;

        // Player.Say and the command dispatcher can run before selection, queueing or refusal.
        // OnPhraseTold receives the selected take after the speaker has committed to playing it.
        // Use only this local game event. The command/event bus and VOIP are unrelated.
        private static bool InstallVoice501(Harmony owner, Action<string> info, Action<string> warn)
        {
            if (owner == null) return false;
            MethodInfo target = null, hook = null;
            try
            {
                const BindingFlags declared = BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly;
                var args = new[] { typeof(EPhraseTrigger), typeof(TaggedClip), typeof(TagBank), typeof(BaseSpeaker) };
                target = typeof(Player).GetMethod(nameof(Player.OnPhraseTold), declared, null, args, null);
                if (target == null || target.IsGenericMethod || target.ReturnType != typeof(void) || !target.IsVirtual)
                    return false;
                var parameters = target.GetParameters();
                for (int i = 0; i < args.Length; ++i)
                    if (parameters[i].ParameterType != args[i]) return false;
                hook = typeof(EchelonRuntime).GetMethod(nameof(Spoken501), BindingFlags.Static | BindingFlags.NonPublic);
                if (hook == null) return false;
                owner.Patch(target, postfix: new HarmonyMethod(hook));
            }
            catch (Exception e)
            {
                if (target != null && hook != null) try { owner.Unpatch(target, hook); } catch { }
                try { warn?.Invoke("[GFL2-Echelon] Optional phrase hearing unavailable: " + e.GetBaseException().GetType().Name); } catch { }
                return false;
            }
            try { info?.Invoke("[GFL2-Echelon] Enabled local phrase hearing."); } catch { }
            return true;
        }

        private static void Spoken501(Player __instance, EPhraseTrigger __0, TaggedClip __1,
            BaseSpeaker __3, bool __runOriginal)
        {
            if (!__runOriginal || hearingThread501 != Environment.CurrentManagedThreadId ||
                __0 == EPhraseTrigger.None || __0 == EPhraseTrigger.PhraseNone || __0 == EPhraseTrigger.OnBreath ||
                LootSettledForCurrentRaid || ActiveMembers.Count == 0) return;
            try
            {
                if (__instance == null || __instance.IsYourPlayer || __instance.HealthController?.IsAlive != true ||
                    __3 == null || !Gfl2Ref.Same(__instance.Speaker, __3) || !__3.Speaking ||
                    __1 == null || !Gfl2Ref.Same(__3.Clip, __1) || __1.Clip == null) return;
                float volume = __1.Volume;
                int falloff = __1.Falloff;
                if (!(volume > 0f && volume < float.MaxValue) || falloff <= 0) return;
                for (int i = 0; i < ActiveMembers.Count; ++i)
                {
                    var m = ActiveMembers[i];
                    if (m != null && (Gfl2Ref.Same(m.Player, __instance) || Gfl2Ref.Same(m.Commander, __instance))) return;
                }

                // Take a single head-position snapshot. Never resolve it again when a cue is consumed.
                var head = __instance.PlayerBones?.Head;
                if (head == null) return;
                var point = head.position;
                if (!ValidBearing(point)) return;
                float emitted = falloff * Mathf.Min(1f, volume);
                RelaySquadVoice501(__instance, point, emitted);
                float power = Mathf.Min(VoiceRange501, emitted);
                for (int i = 0; i < ActiveMembers.Count; ++i)
                {
                    try { ListenForVoice501(ActiveMembers[i], __instance, point, power); }
                    catch { } // One listener may have despawned during the speech callback.
                }
            }
            catch { } // A stale speaker must not interrupt the original speech or its audio hooks.
        }

        private static void ListenForVoice501(EchelonMemberState m, IPlayer source, Vector3 point, float power)
        {
            var bot = m?.BotOwner;
            if (!CanListen501(m, bot)) return;
            var sensor = bot.HearingSensor;
            if (sensor == null || !Gfl2Ref.Same(sensor._botOwner, bot)) return;
            var head = m.Player.PlayerBones?.Head;
            if (head == null) return;
            var ear = head.position;
            if (!ValidBearing(ear) || !((ear - point).sqrMagnitude <= VoiceRange501 * VoiceRange501)) return;

            // 48982 has only step, gun and silencedGun. Reuse the non-gun distance test,
            // never publish a synthetic footstep or require sight for a sound.
            if (!sensor.IsSoundHeard(point, power, AISoundType.step, out float distance) ||
                !(distance >= 0f && distance <= VoiceRange501)) return;
            AcceptVoice501(m, source, point); // Common hostile, command and per-listener memory gates.
        }
    }
}
