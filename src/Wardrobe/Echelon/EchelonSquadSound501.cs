using System;
using Comfort.Common;
using EFT;
using UnityEngine;

namespace Gfl2.Destroyer
{
    public static partial class EchelonRuntime
    {
        // Observe the event itself. In 48982 AIData.TryPlayShootSound invokes the
        // delegate inline, and individual BotHearingSensor work can be delayed.
        private sealed class SquadSoundBinding501
        {
            internal GlobalEventDispatcher Bus;
            internal GlobalEventDispatcher.SoundDelegate Listener;

            internal void Receive(IPlayer actor, Vector3 point, float power, AISoundType type)
            {
                if (!ReferenceEquals(this, squadSoundBinding501)) return;
                try { RelaySquadSound501(actor, point, power, Noise501(type)); }
                catch { } // Keep the rest of EFT's multicast invocation intact.
            }
        }

        private static SquadSoundBinding501 squadSoundBinding501;
        private static Player squadSoundCommander501;
        private static float nextSquadSoundBind501;
        private static bool squadSoundWarned501;

        // Called on the game thread. Do not keep the old bus or the player rooted
        // between raids, including transitions with an unchanged singleton.
        internal static void ResetSquadSound501()
        {
            squadSoundCommander501 = null;
            nextSquadSoundBind501 = 0f;
            squadSoundWarned501 = false;
            UnbindSquadSound501();
        }

        private static void UnbindSquadSound501()
        {
            var old = squadSoundBinding501;
            squadSoundBinding501 = null;
            if (old == null) return;
            try { old.Bus.remove_OnSoundPlayed(old.Listener); }
            catch { } // An already-destroyed dispatcher cannot deliver a stale cue.
            old.Bus = null;
            old.Listener = null;
        }

        internal static void TickSquadSound501(Player commander)
        {
            if (hearingThread501 != Environment.CurrentManagedThreadId) return;
            if (ActiveMembers.Count == 0 || LootSettledForCurrentRaid || commander == null)
            {
                if (!ReferenceEquals(squadSoundCommander501, null)) ResetSquadSound501();
                return;
            }
            try
            {
                if (!Gfl2Ref.Same(commander, squadSoundCommander501))
                {
                    ResetSquadSound501();
                    squadSoundCommander501 = commander;
                }
                float now = Time.unscaledTime;
                if (now < nextSquadSoundBind501) return;
                nextSquadSoundBind501 = now + .5f;
                var bus = Singleton<GlobalEventDispatcher>.Instantiated ? Singleton<GlobalEventDispatcher>.Instance : null;
                if (bus != null && Gfl2Ref.Same(bus, squadSoundBinding501?.Bus)) return;
                UnbindSquadSound501();
                if (bus == null) return;
                var binding = new SquadSoundBinding501 { Bus = bus };
                // Convert once. The managed event accessors convert on both add
                // and remove, which need not yield the same IL2CPP delegate.
                binding.Listener = new Action<IPlayer, Vector3, float, AISoundType>(binding.Receive);
                if (binding.Listener == null) return;
                squadSoundBinding501 = binding;
                bus.add_OnSoundPlayed(binding.Listener);
                try { Rendering.Plugin.Log?.LogInfo("[GFL2-Echelon] Commander sound relay active."); } catch { }
            }
            catch (Exception ex)
            {
                UnbindSquadSound501();
                if (squadSoundWarned501) return;
                squadSoundWarned501 = true;
                try { Rendering.Plugin.Log?.LogWarning("[GFL2-Echelon] Commander sound relay unavailable: " + ex.GetType().Name); } catch { }
            }
        }

        // Speech is not an AISoundType. Only the verified OnPhraseTold path can
        // call here, with its one-time position and the playing clip's falloff.
        private static void RelaySquadVoice501(IPlayer actor, Vector3 point, float power)
        {
            try { RelaySquadSound501(actor, point, power, EchelonMind501.Noise.Voice); }
            catch { }
        }

        private static void RelaySquadSound501(IPlayer actor, Vector3 point, float power, EchelonMind501.Noise kind,
            bool fromSain = false)
        {
            if (hearingThread501 != Environment.CurrentManagedThreadId || LootSettledForCurrentRaid ||
                ActiveMembers.Count == 0 || actor == null || !(power > 0f && power < float.MaxValue) ||
                !ValidBearing(point)) return;
            var commander = squadSoundCommander501;
            // The AI sound event is evidence of sound only. Sight and firing
            // lanes are evaluated separately and never gate this observation.
            // Give an actual, positive sound a reliable near-field radius before
            // capping the boosted falloff. Silence cannot create a new bearing.
            float near = kind switch
            {
                EchelonMind501.Noise.Step => 24f,
                EchelonMind501.Noise.Voice => 30f,
                EchelonMind501.Noise.Gun => 55f,
                EchelonMind501.Noise.Suppressed => 35f,
                _ => 0f
            };
            float range = Mathf.Min(HearingRange501(kind), Mathf.Max(near, power * 1.35f));
            if (!(range > 0f) || commander == null || Gfl2Ref.Same(actor, commander)) return;
            var origin = commander.Position;
            float squared = (point - origin).sqrMagnitude;
            if (!(squared <= range * range)) return;
            for (int i = 0; i < ActiveMembers.Count; ++i)
                if (Gfl2Ref.Same(actor, ActiveMembers[i]?.Player)) return;
            if (actor.IsYourPlayer || actor.HealthController?.IsAlive != true ||
                commander.HealthController?.IsAlive != true) return;

            // Relay only a sound snapshot. The common queue still validates
            // faction, command, contact identity, visibility and hearing cadence.
            for (int i = 0; i < ActiveMembers.Count; ++i)
            {
                var m = ActiveMembers[i];
                try
                {
                    if (m == null || !Gfl2Ref.Same(m.Commander, commander) || m.BotOwner == null ||
                        !((m.BotOwner.Position - origin).sqrMagnitude <= ReportReach501 * ReportReach501)) continue;
                    EchelonContactStats.Note(m, "squadSound");
                    bool step = kind == EchelonMind501.Noise.Step;
                    if (fromSain) EchelonContactStats.Note(m, step ? "sainStepInput" : "sainGunInput");
                    if (QueueNoise501(m, actor, point, kind, true))
                    {
                        EchelonContactStats.Note(m, "heardSquad");
                        if (fromSain) EchelonContactStats.Note(m, step ? "sainStepHeard" : "sainGunHeard");
                    }
                }
                catch { } // A departing seat must not silence the other listeners.
            }
        }
    }
}
