using System;
using System.Collections.Generic;
using EFT;
using EFT.HealthSystem;
using HarmonyLib;
using UnityEngine;
using Buff = EFT.HealthSystem.EffectsSettings.StimulatorSettings.StimulatorBuffSettings;

namespace Gfl2.Destroyer
{
    internal static class DemoCommanderPassives
    {
        private static Player carryOwner;
        private static ActiveHealthController observing;
        private static Il2CppSystem.Action<IHealthEffect> changed, removed;
        private static readonly Dictionary<int, (ActiveHealthController.Effect Effect, float Work, float Max)> Durations = new();
        private static ActiveHealthController durationOwner;
        private static bool extending;
        private static bool carryInstalled;

        internal static void Install(Harmony harmony)
        {
            try
            {
                harmony.Patch(AccessTools.PropertyGetter(typeof(Player), nameof(Player.CarryingWeightAbsoluteModifier)),
                    postfix: new HarmonyMethod(typeof(DemoCommanderPassives), nameof(AddCarryLimit)));
                carryInstalled = true;
            }
            catch (Exception ex) { Rendering.Plugin.Log?.LogWarning("[Escort skills] Carry limit: " + ex.GetBaseException().Message); }
            harmony.Patch(AccessTools.Method(typeof(EffectsSettings.StimulatorSettings), "GetPersonalBuffSettings"),
                postfix: new HarmonyMethod(typeof(DemoCommanderPassives), nameof(ExtendPositiveBuff)));
        }

        // Add to the value read by Physical. Never overwrite the controller's own strength/Endurance modifier.
        private static void AddCarryLimit(Player __instance, ref float __result)
        {
            if (carryOwner != null && Gfl2Ref.Same(carryOwner, __instance) && DemoRoleSkills.HasRolePassive(EchelonRole.Defender))
                __result += 20f;
        }

        private static void RefreshWeight(Player player)
        {
            if (!EchelonRaidManager.IsLiveObject(player) || player.HealthController?.IsAlive != true) return;
            player.Physical?.OnWeightLimitsUpdated();
            player.Inventory?.UpdateTotalWeight(null);
            player.Inventory?._onWeightUpdated?.Invoke();
        }

        internal static void Tick(Player main)
        {
            var owner = carryInstalled && DemoRoleSkills.HasRolePassive(EchelonRole.Defender) ? main : null;
            if (!Gfl2Ref.Same(carryOwner, owner))
            {
                var previous = carryOwner;
                carryOwner = owner;
                RefreshWeight(previous);
                RefreshWeight(owner);
            }

            var hc = DemoRoleSkills.HasRolePassive(EchelonRole.Medic) ? main?.ActiveHealthController : null;
            if (Gfl2Ref.Same(hc, observing)) return;
            Detach();
            if (hc == null) return;
            // Keep the attribution when the last medic is temporarily downed. A replacement
            // controller can reuse the same numeric effect IDs and must get its own ledger.
            if (!Gfl2Ref.Same(durationOwner, hc))
            {
                durationOwner = hc;
                Durations.Clear();
            }
            // Keep exactly the same IL2CPP delegate instances for the matching removals.
            changed = (Action<IHealthEffect>)OnChanged;
            removed = (Action<IHealthEffect>)OnRemoved;
            observing = hc;
            try
            {
                hc.add_EffectStartedEvent(changed);
                hc.add_EffectUpdatedEvent(changed);
                hc.add_EffectRemovedEvent(removed);
            }
            catch { Detach(); throw; }
        }

        private static void Detach()
        {
            var hc = observing;
            observing = null;
            if (hc != null)
            {
                try { hc.remove_EffectStartedEvent(changed); } catch (Exception ex) { DemoRoleSkills.Warn(ex); }
                try { hc.remove_EffectUpdatedEvent(changed); } catch (Exception ex) { DemoRoleSkills.Warn(ex); }
                try { hc.remove_EffectRemovedEvent(removed); } catch (Exception ex) { DemoRoleSkills.Warn(ex); }
            }
            changed = removed = null;
        }

        internal static void ResetRaid()
        {
            var previous = carryOwner;
            carryOwner = null;
            Detach();
            Durations.Clear();
            durationOwner = null;
            extending = false;
            RefreshWeight(previous);
        }

        private static void ExtendPositiveBuff(SkillManager __2, ref Buff __result)
        {
            if (__result == null || __2 == null || !DemoRoleSkills.HasRolePassive(EchelonRole.Medic)) return;
            try
            {
                if (!__result.IsBuff || !Gfl2Ref.Same(__2, DemoRoleSkills.Commander?.Skills)) return;
                var copy = Gfl2Cast.As<Buff>(__result.Clone());
                if (copy == null || Gfl2Ref.Same(__result, copy)) return;
                copy.Duration *= 1.30f;
                __result = copy;
            }
            catch (Exception ex) { DemoRoleSkills.Warn(ex); }
        }

        private static bool IsExtendablePositiveHealthEffect(IHealthEffect effect)
        {
            if (effect == null) return false;
            // Exclude hand-use animations, stimulator containers (already scaled per IsBuff entry), permanent/passive states, and all negative debuffs
            if (Gfl2Cast.Is<IMedEffect>(effect) || Gfl2Cast.Is<IStimulator>(effect) || Gfl2Cast.Is<IExistence>(effect) || Gfl2Cast.Is<IPermanent>(effect) ||
                Gfl2Cast.Is<IBleeding>(effect) || Gfl2Cast.Is<IFracture>(effect) || Gfl2Cast.Is<IPain>(effect) || Gfl2Cast.Is<ITremor>(effect) ||
                Gfl2Cast.Is<IContusion>(effect) || Gfl2Cast.Is<IFlash>(effect) || Gfl2Cast.Is<IStun>(effect) || Gfl2Cast.Is<ITunnelVision>(effect) ||
                Gfl2Cast.Is<IDehydration>(effect) || Gfl2Cast.Is<IExhaustion>(effect) || Gfl2Cast.Is<IIntoxication>(effect) ||
                Gfl2Cast.Is<ILethalIntoxication>(effect) || Gfl2Cast.Is<IMusclePain>(effect) || Gfl2Cast.Is<IChronicStaminaFatigue>(effect) ||
                Gfl2Cast.Is<IOverEncumbered>(effect) || Gfl2Cast.Is<IEncumbered>(effect) || Gfl2Cast.Is<IStaminaZeroEffect>(effect) ||
                Gfl2Cast.Is<IDisorientation>(effect) || Gfl2Cast.Is<IFrostbite>(effect) || Gfl2Cast.Is<IRadExposure>(effect) ||
                Gfl2Cast.Is<IZombieInfection>(effect) || Gfl2Cast.Is<IWound>(effect) || Gfl2Cast.Is<IMisfireEffect>(effect) ||
                Gfl2Cast.Is<IPanicEffect>(effect) || Gfl2Cast.Is<ILowEdgeHealth>(effect) || Gfl2Cast.Is<IStimulatorDebuff>(effect))
                return false;

            return Gfl2Cast.Is<IPainKiller>(effect) ||
                   Gfl2Cast.Is<IBerserk>(effect) ||
                   Gfl2Cast.Is<IEndurance>(effect) ||
                   Gfl2Cast.Is<IHealthBoost>(effect) ||
                   Gfl2Cast.Is<IRegeneration>(effect) ||
                   Gfl2Cast.Is<IFullHealthRegenerationEffect>(effect) ||
                   Gfl2Cast.Is<IHalloweenBuff>(effect) ||
                   Gfl2Cast.Is<IDesirable>(effect);
        }

        private static void OnRemoved(IHealthEffect effect)
        {
            try
            {
                if (Gfl2Cast.Is<ActiveHealthController.Effect>(effect, out var e) && Gfl2Ref.Same(e.HealthController, observing) &&
                    Durations.TryGetValue(e.Id, out var row) && Gfl2Ref.Same(row.Effect, e))
                    Durations.Remove(e.Id);
            }
            catch (Exception ex) { DemoRoleSkills.Warn(ex); }
        }

        private static void OnChanged(IHealthEffect effect)
        {
            if (extending || observing == null || !DemoRoleSkills.HasRolePassive(EchelonRole.Medic)) return;
            try
            {
                if (!IsExtendablePositiveHealthEffect(effect) ||
                    !Gfl2Cast.Is<ActiveHealthController.Effect>(effect, out var e) ||
                    !Gfl2Ref.Same(e.HealthController, observing) || e.State != EEffectState.Started) return;
                float work = e.WorkStateTime;
                if (!float.IsFinite(work) || work <= .05f) return;
                Durations.TryGetValue(e.Id, out var previous);
                if (!Gfl2Ref.Same(e, previous.Effect)) previous = default;
                float bonus;
                float max = 0f;
                if (Gfl2Cast.Is<ActiveHealthController.PainKiller>(e, out var pk) &&
                    pk.MaxDuration > .05f && float.IsFinite(pk.MaxDuration))
                {
                    if (previous.Max > 0f && Math.Abs(pk.MaxDuration - previous.Max) <= .5f) return;
                    max = pk.MaxDuration * 1.3f;
                    float remaining = e.TimeLeft;
                    bonus = (remaining > .05f && float.IsFinite(remaining) ? remaining : work) * .30f;
                }
                else bonus = (work - previous.Work) * .30f;
                if (bonus <= .05f) return;
                extending = true;
                float originalMax = max > 0f ? pk.MaxDuration : 0f;
                try
                {
                    if (max > 0f) pk.MaxDuration = max;
                    e.AddWorkTime(bonus, reset: false);
                }
                catch
                {
                    if (max > 0f && pk.MaxDuration == max) pk.MaxDuration = originalMax;
                    throw;
                }
                Durations[e.Id] = (e, e.WorkStateTime, max);
            }
            catch (Exception ex) { DemoRoleSkills.Warn(ex); }
            finally { extending = false; }
        }
    }
}
