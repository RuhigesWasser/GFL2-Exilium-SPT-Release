using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using Comfort.Common;
using Diz.Resources;
using EFT;
using EFT.InventoryLogic;
using HarmonyLib;
using UnityEngine;

namespace Gfl2.ExiliumProgression.Client
{
    /// <summary>
    /// Makes gunshot muzzle/tail audio follow the actual tier bullet caliber on our independent
    /// placeholder signature weapons (69f20014...), while keeping weapon animations/IK locked to
    /// the unified skeleton prefab and restoring pooled GameObjects whenever vanilla guns reuse them.
    /// </summary>
    internal static class ExiliumWeaponAudioOverride
    {
        private const string SigWeaponTplPrefix = "69f20014";

        private sealed class SoundBankSnapshot
        {
            public SoundBank Body;
            public SoundBank Tail;
            public SoundBank Doublet;
            public SoundBank BodySilenced;
            public SoundBank TailSilenced;
            public SoundBank DoubletSilenced;
            public bool NonAuto;
            public float FiringLoopLength;
        }

        private static readonly FieldInfo FiringLoopLengthField =
            AccessTools.Field(typeof(WeaponSoundPlayer), "_firingLoopLength");

        private static readonly ConditionalWeakTable<WeaponSoundPlayer, SoundBankSnapshot> OriginalBanks =
            new ConditionalWeakTable<WeaponSoundPlayer, SoundBankSnapshot>();

        private static readonly Dictionary<string, SoundBankSnapshot> CachedDonorBanks =
            new Dictionary<string, SoundBankSnapshot>(StringComparer.OrdinalIgnoreCase);

        private static float nextDiagLogAt;

        private static void LogDiagThrottled(string context, string tplId, Exception ex)
        {
            float now = Time.time;
            if (now < nextDiagLogAt) return;
            nextDiagLogAt = now + 5f;
            Gfl2.Destroyer.Rendering.Plugin.Log?.LogWarning($"[ExiliumAudio] {context} tpl={tplId}: {ex.GetType().Name}: {ex.Message}");
        }

        internal static void Install(Harmony harmony)
        {
            var initSoundPlayer = AccessTools.DeclaredMethod(typeof(Player.FirearmController), "InitSoundPlayer");
            if (initSoundPlayer != null)
            {
                harmony.Patch(
                    initSoundPlayer,
                    postfix: new HarmonyMethod(typeof(ExiliumWeaponAudioOverride), nameof(AfterInitSoundPlayer)));
            }
        }

        internal static void ResetRaidCache()
        {
            CachedDonorBanks.Clear();
        }

        /// <summary>
        /// Called by EchelonRaidManager right before ObjectsFactory.LoadBundlesAndCreatePools so
        /// only the caliber donor bundles actually needed by the deployed squad are preloaded asynchronously.
        /// </summary>
        internal static void CollectCaliberAudioKeys(Profile profile, ICollection<ResourceKey> keys)
        {
            if (profile?.Inventory?.Equipment == null || keys == null) return;
            try
            {
                var eq = profile.Inventory.Equipment;
                TryCollectFromSlot(eq.GetSlot(EquipmentSlot.FirstPrimaryWeapon)?.ContainedItem as Weapon, keys);
                TryCollectFromSlot(eq.GetSlot(EquipmentSlot.SecondPrimaryWeapon)?.ContainedItem as Weapon, keys);
                TryCollectFromSlot(eq.GetSlot(EquipmentSlot.Holster)?.ContainedItem as Weapon, keys);
            }
            catch { }
        }

        private static void TryCollectFromSlot(Weapon weapon, ICollection<ResourceKey> keys)
        {
            if (weapon == null || !IsIndependentSignatureWeapon(weapon)) return;
            if (!TryResolveDonorAudioBundle(weapon, out string donorPath)) return;
            string ownPath = weapon.Template?.Prefab?.path ?? "";
            if (string.Equals(donorPath, ownPath, StringComparison.OrdinalIgnoreCase)) return;

            foreach (var existing in keys)
            {
                if (existing != null && string.Equals(existing.path, donorPath, StringComparison.OrdinalIgnoreCase))
                    return;
            }
            keys.Add(new ResourceKey { path = donorPath });
        }

        private static void AfterInitSoundPlayer(Player.FirearmController __instance)
        {
            if (__instance == null) return;
            WeaponSoundPlayer wsp = null;
            string tplId = "";
            try
            {
                wsp = __instance.WeaponSoundPlayer;
                if (wsp == null) return;

                var weapon = __instance.Item as Weapon;
                tplId = weapon?.TemplateId.ToString() ?? "";
                if (weapon != null && IsIndependentSignatureWeapon(weapon) &&
                    TryResolveDonorAudioBundle(weapon, out string donorPath))
                {
                    string ownPath = weapon.Template?.Prefab?.path ?? "";
                    if (!string.Equals(donorPath, ownPath, StringComparison.OrdinalIgnoreCase) &&
                        TryGetDonorBanks(donorPath, out var donorBanks))
                    {
                        var orig = EnsureOriginalSaved(wsp);
                        try
                        {
                            ApplyBanks(wsp, donorBanks, restoreExact: false);
                        }
                        catch (Exception swapEx)
                        {
                            LogDiagThrottled("swap rollback", tplId, swapEx);
                            try { ApplyBanks(wsp, orig, restoreExact: true); } catch (Exception rbEx) { LogDiagThrottled("rollback", tplId, rbEx); }
                        }
                        return;
                    }
                }

                // Restore pooled prefab's original SoundBanks whenever recycled to a vanilla or same-caliber weapon
                if (OriginalBanks.TryGetValue(wsp, out var savedOrig))
                {
                    ApplyBanks(wsp, savedOrig, restoreExact: true);
                }
            }
            catch (Exception ex)
            {
                LogDiagThrottled("init/restore", tplId, ex);
            }
        }

        private static bool IsIndependentSignatureWeapon(Weapon weapon)
        {
            string tpl = weapon?.TemplateId.ToString();
            return !string.IsNullOrEmpty(tpl) && tpl.StartsWith(SigWeaponTplPrefix, StringComparison.OrdinalIgnoreCase);
        }

        private static bool TryResolveDonorAudioBundle(Weapon weapon, out string bundlePath)
        {
            bundlePath = null;
            var tpl = weapon?.Template;
            if (tpl == null) return false;

            string caliber = weapon.CurrentAmmoTemplate?.Caliber;
            if (string.IsNullOrEmpty(caliber))
                caliber = tpl.ammoCaliber;
            if (string.IsNullOrEmpty(caliber))
                return false;

            bool isAuto = false;
            if (tpl.weapFireType != null)
            {
                for (int i = 0; i < tpl.weapFireType.Length; i++)
                {
                    if (tpl.weapFireType[i] == Weapon.EFireMode.fullauto)
                    {
                        isAuto = true;
                        break;
                    }
                }
            }

            string weapClass = tpl.weapClass ?? "";
            bool isMg = string.Equals(weapClass, "machinegun", StringComparison.OrdinalIgnoreCase);

            // Verified native SPT 4.1.6 weapon bundle paths for every caliber in the 84-tier table
            switch (caliber)
            {
                case "Caliber9x18PM":
                case "Caliber9x18PMM":
                    bundlePath = isAuto
                        ? "assets/content/weapons/pp-91/weapon_zmz_pp-9_9x18pmm_container.bundle"
                        : "assets/content/weapons/pm/weapon_izhmeh_pm_9x18pm_container.bundle";
                    return true;
                case "Caliber9x19PARA":
                    bundlePath = isAuto
                        ? "assets/content/weapons/mpx/weapon_sig_mpx_9x19_container.bundle"
                        : "assets/content/weapons/m9a3/weapon_beretta_m9a3_9x19_container.bundle";
                    return true;
                case "Caliber57x28":
                    bundlePath = "assets/content/weapons/p90/weapon_fn_p90_57x28_container.bundle";
                    return true;
                case "Caliber46x30":
                    bundlePath = "assets/content/weapons/mp7/weapon_hk_mp7a1_46x30_container.bundle";
                    return true;
                case "Caliber545x39":
                    bundlePath = isMg
                        ? "assets/content/weapons/rpk16/weapon_izhmash_rpk16_545x39_container.bundle"
                        : "assets/content/weapons/ak12/weapon_izhmash_ak12_545x39_container.bundle";
                    return true;
                case "Caliber556x45NATO":
                    bundlePath = "assets/content/weapons/hk416/weapon_hk_416a5_556x45_container.bundle";
                    return true;
                case "Caliber762x39":
                    bundlePath = "assets/content/weapons/akm/weapon_izhmash_akm_762x39_container.bundle";
                    return true;
                case "Caliber366TKM":
                    bundlePath = "assets/content/weapons/vpo215/weapon_molot_vpo_215_366tkm_container.bundle";
                    return true;
                case "Caliber762x51":
                    bundlePath = isAuto
                        ? "assets/content/weapons/m60_v1/weapon_usord_m60e6_v1_762x51_fde_container.bundle"
                        : "assets/content/weapons/m700/weapon_remington_model_700_762x51_container.bundle";
                    return true;
                case "Caliber762x54R":
                    bundlePath = isAuto
                        ? "assets/content/weapons/pkm/weapon_zid_pkm_762x54r_container.bundle"
                        : "assets/content/weapons/sv98/weapon_izhmash_sv-98_762x54r_container.bundle";
                    return true;
                case "Caliber86x70":
                    bundlePath = "assets/content/weapons/axmc/weapon_accuracy_international_axmc_86x70_container.bundle";
                    return true;
                case "Caliber127x99":
                    bundlePath = "assets/content/weapons/ak50/weapon_theakguy_ak50_127x99_container.bundle";
                    return true;
                case "Caliber12g":
                    bundlePath = "assets/content/weapons/saiga12/weapon_kiba_saiga12k_fa_12g_container.bundle";
                    return true;
                case "Caliber20g":
                    bundlePath = "assets/content/weapons/toz106/weapon_toz_toz-106_20g_container.bundle";
                    return true;
                default:
                    return false;
            }
        }

        private static bool TryGetDonorBanks(string donorBundlePath, out SoundBankSnapshot snapshot)
        {
            if (CachedDonorBanks.TryGetValue(donorBundlePath, out snapshot) && snapshot != null && snapshot.Body != null)
                return true;

            snapshot = null;
            if (!Singleton<IEasyAssets>.Instantiated) return false;
            var easy = Singleton<IEasyAssets>.Instance;
            if (easy == null) return false;

            if (!easy.TryGetAsset(out GameObject donorGo, donorBundlePath, null) || donorGo == null)
                return false;

            var donorWsp = donorGo.GetComponentInChildren<WeaponSoundPlayer>(true);
            if (donorWsp == null || donorWsp.Body == null)
                return false;

            snapshot = CaptureBanks(donorWsp);
            CachedDonorBanks[donorBundlePath] = snapshot;
            return true;
        }

        private static SoundBankSnapshot EnsureOriginalSaved(WeaponSoundPlayer wsp)
        {
            if (OriginalBanks.TryGetValue(wsp, out var existing)) return existing;
            var snap = CaptureBanks(wsp);
            OriginalBanks.Add(wsp, snap);
            return snap;
        }

        private static SoundBankSnapshot CaptureBanks(WeaponSoundPlayer wsp)
        {
            float loopLen = 0f;
            if (FiringLoopLengthField != null && FiringLoopLengthField.GetValue(wsp) is float fl)
                loopLen = fl;
            return new SoundBankSnapshot
            {
                Body = wsp.Body,
                Tail = wsp.Tail,
                Doublet = wsp.Doublet,
                BodySilenced = wsp.BodySilenced,
                TailSilenced = wsp.TailSilenced,
                DoubletSilenced = wsp.DoubletSilenced,
                NonAuto = wsp.Non_auto,
                FiringLoopLength = loopLen
            };
        }

        private static void ApplyBanks(WeaponSoundPlayer wsp, SoundBankSnapshot src, bool restoreExact = false)
        {
            // When swapping to a donor caliber, mirror EFT's set_IsSilenced fallback so donor weapons without
            // dedicated suppressed banks never leave BodySilenced/TailSilenced null. On exact rollback/restore,
            // put back the verbatim original references and saved loop length.
            wsp.Body = src.Body;
            wsp.Tail = src.Tail;
            wsp.Doublet = src.Doublet;
            wsp.BodySilenced = restoreExact ? src.BodySilenced : (src.BodySilenced ?? src.Body);
            wsp.TailSilenced = restoreExact ? src.TailSilenced : (src.TailSilenced ?? src.Tail);
            wsp.DoubletSilenced = restoreExact ? src.DoubletSilenced : (src.DoubletSilenced ?? src.Doublet);
            wsp.Non_auto = src.NonAuto;

            if (FiringLoopLengthField != null && !FiringLoopLengthField.IsLiteral && !FiringLoopLengthField.IsInitOnly)
            {
                float loopLen = src.FiringLoopLength;
                if (!restoreExact)
                {
                    var activeBody = wsp.IsSilenced && wsp.BodySilenced != null ? wsp.BodySilenced : wsp.Body;
                    if (activeBody != null) loopLen = activeBody.ClipLength;
                }
                FiringLoopLengthField.SetValue(wsp, loopLen);
            }
        }
    }
}
