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
            if (carryOwner != null && ReferenceEquals(carryOwner, __instance) && DemoRoleSkills.HasRolePassive(EchelonRole.Defender))
                __result += 20f;
        }

        private static void RefreshWeight(Player player)
        {
            if (player == null || player.HealthController?.IsAlive != true) return;
            player.Physical?.OnWeightLimitsUpdated();
            player.Inventory?.UpdateTotalWeight(null);
            player.Inventory?._onWeightUpdated?.Invoke();
        }

        internal static void Tick(Player main)
        {
            var owner = carryInstalled && DemoRoleSkills.HasRolePassive(EchelonRole.Defender) ? main : null;
            if (!ReferenceEquals(carryOwner, owner))
            {
                var previous = carryOwner;
                carryOwner = owner;
                RefreshWeight(previous);
                RefreshWeight(owner);
            }

            var hc = DemoRoleSkills.HasRolePassive(EchelonRole.Medic) ? main?.ActiveHealthController : null;
            if (ReferenceEquals(hc, observing)) return;
            Detach();
            if (hc == null) return;
            // Keep the attribution when the last medic is temporarily downed. A replacement
            // controller can reuse the same numeric effect IDs and must get its own ledger.
            if (!ReferenceEquals(durationOwner, hc))
            {
                durationOwner = hc;
                Durations.Clear();
            }
            observing = hc;
            try
            {
                hc.EffectStartedEvent += OnChanged;
                hc.EffectUpdatedEvent += OnChanged;
                hc.EffectRemovedEvent += OnRemoved;
            }
            catch { Detach(); throw; }
        }

        private static void Detach()
        {
            var hc = observing;
            observing = null;
            if (hc != null)
            {
                try { hc.EffectStartedEvent -= OnChanged; } catch (Exception ex) { DemoRoleSkills.Warn(ex); }
                try { hc.EffectUpdatedEvent -= OnChanged; } catch (Exception ex) { DemoRoleSkills.Warn(ex); }
                try { hc.EffectRemovedEvent -= OnRemoved; } catch (Exception ex) { DemoRoleSkills.Warn(ex); }
            }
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
                if (!__result.IsBuff || !ReferenceEquals(__2, DemoRoleSkills.Commander?.Skills)) return;
                var copy = __result.Clone() as Buff;
                if (copy == null || ReferenceEquals(__result, copy)) return;
                copy.Duration *= 1.30f;
                __result = copy;
            }
            catch (Exception ex) { DemoRoleSkills.Warn(ex); }
        }

        private static bool IsExtendablePositiveHealthEffect(IHealthEffect effect)
        {
            if (effect == null) return false;
            // Exclude hand-use animations, stimulator containers (already scaled per IsBuff entry), permanent/passive states, and all negative debuffs
            if (effect is IMedEffect || effect is IStimulator || effect is IExistence || effect is IPermanent ||
                effect is IBleeding || effect is IFracture || effect is IPain || effect is ITremor ||
                effect is IContusion || effect is IFlash || effect is IStun || effect is ITunnelVision ||
                effect is IDehydration || effect is IExhaustion || effect is IIntoxication ||
                effect is ILethalIntoxication || effect is IMusclePain || effect is IChronicStaminaFatigue ||
                effect is IOverEncumbered || effect is IEncumbered || effect is IStaminaZeroEffect ||
                effect is IDisorientation || effect is IFrostbite || effect is IRadExposure ||
                effect is IZombieInfection || effect is IWound || effect is IMisfireEffect ||
                effect is IPanicEffect || effect is ILowEdgeHealth || effect is IStimulatorDebuff)
                return false;

            return effect is IPainKiller ||
                   effect is IBerserk ||
                   effect is IEndurance ||
                   effect is IHealthBoost ||
                   effect is IRegeneration ||
                   effect is IFullHealthRegenerationEffect ||
                   effect is IHalloweenBuff ||
                   effect is IDesirable;
        }

        private static void OnRemoved(IHealthEffect effect)
        {
            try
            {
                if (effect is ActiveHealthController.Effect e && ReferenceEquals(e.HealthController, observing) &&
                    Durations.TryGetValue(e.Id, out var row) && ReferenceEquals(row.Effect, e))
                    Durations.Remove(e.Id);
            }
            catch (Exception ex) { DemoRoleSkills.Warn(ex); }
        }

        private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

        private static void OnChanged(IHealthEffect effect)
        {
            if (extending || observing == null || !DemoRoleSkills.HasRolePassive(EchelonRole.Medic)) return;
            try
            {
                if (!IsExtendablePositiveHealthEffect(effect) ||
                    effect is not ActiveHealthController.Effect e ||
                    !ReferenceEquals(e.HealthController, observing) || e.State != EEffectState.Started) return;
                float work = e.WorkStateTime;
                if (!Finite(work) || work <= .05f) return;
                Durations.TryGetValue(e.Id, out var previous);
                if (!ReferenceEquals(e, previous.Effect)) previous = default;
                float bonus;
                float max = 0f;
                var pk = e as ActiveHealthController.PainKiller;
                if (pk != null &&
                    pk.MaxDuration > .05f && Finite(pk.MaxDuration))
                {
                    if (previous.Max > 0f && Math.Abs(pk.MaxDuration - previous.Max) <= .5f) return;
                    max = pk.MaxDuration * 1.3f;
                    float remaining = e.TimeLeft;
                    bonus = (remaining > .05f && Finite(remaining) ? remaining : work) * .30f;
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
