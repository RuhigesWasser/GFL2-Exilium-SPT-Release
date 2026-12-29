using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using EFT;
using EFT.Ballistics;
using EFT.InventoryLogic;
using HarmonyLib;
using Gfl2.ExiliumProgression.Client;
using UnityEngine;
using LogSource = Gfl2.Destroyer.Rendering.Plugin;

namespace Gfl2.Destroyer
{
    internal static class DemoFrameArmor
    {
        private static int Tier => DemoFrame.Tier;
        private static readonly Dictionary<EchelonMemberState, Frame> Frames = new Dictionary<EchelonMemberState, Frame>();
        private static bool enabled;
        private static bool bound;

        internal sealed class Frame
        {
            internal readonly int Rank = Tier;
            internal readonly int OuterBonus;
            internal readonly float[] OuterCapacity, LinerCapacity, Outer, Liner;
            internal Frame(bool defender = false)
            {
                OuterBonus = defender && Rank >= 5 ? 1 : 0;
                // Keep the multiplier rational up to the last division. Rounding 54 upward by an
                // ulp would incorrectly grant the tier-five defender 28 instead of 27 points of liner.
                int numerator = (Rank + 4) * (defender && Rank >= 4 ? 6 : 5);
                OuterCapacity = new[] { (float)numerator, 45f * numerator / 25f, 4f * numerator };
                LinerCapacity = Array.ConvertAll(OuterCapacity, RoleCombatRules.FrameLinerCapacity);
                Outer = (float[])OuterCapacity.Clone();
                Liner = (float[])LinerCapacity.Clone();
            }

            internal float LastHit;
            internal float LastCheck;
        }

        internal static void Bind()
        {
            if (bound) return;
            bound = true;
            try
            {
                var shot = AccessTools.DeclaredMethod(typeof(Player), nameof(Player.ApplyShot))
                    ?? throw new MissingMethodException(nameof(Player.ApplyShot));
                new Harmony("local.gfl2.demo.blade").Patch(shot,
                    prefix: new HarmonyMethod(typeof(DemoFrameArmor), nameof(BeforeBladeArmor)));
            }
            catch (Exception e)
            {
                LogSource.Log?.LogWarning("[Melee] Keeping native knife damage: " + e.Message);
            }

            var harmony = new Harmony("local.gfl2.demo.framearmor");
            void Patch(Type type, string method, string prefix)
            {
                var target = AccessTools.DeclaredMethod(type, method) ?? throw new MissingMethodException(type.FullName, method);
                harmony.Patch(target, prefix: new HarmonyMethod(typeof(DemoFrameArmor), prefix));
                var patches = Harmony.GetPatchInfo(target);
                if (patches != null)
                    foreach (var patch in patches.Prefixes)
                        if (patch.PatchMethod?.DeclaringType == typeof(DemoFrameArmor) && patch.PatchMethod.Name == prefix)
                            return;
                throw new InvalidOperationException($"Missing armor prefix for {type.Name}.{method}");
            }

            try
            {
                Patch(typeof(Player), nameof(Player.ApplyDamageInfo), nameof(ApplyDamagePrefix));
                Patch(typeof(Player), nameof(Player.ProceedDamageThroughArmor), nameof(ProceedArmorPrefix));
                Patch(typeof(Player), nameof(Player.IsShotDeflectedByHeavyArmor), nameof(IgnoreArmorBoolPrefix));
                Patch(typeof(Player), nameof(Player.IsBleedingBlockedByLightArmor), nameof(IgnoreArmorBoolPrefix));
                Patch(typeof(Player), nameof(Player.ApplyExplosionDamageToArmor), nameof(ExplosionArmorPrefix));
                var fikaBot = Type.GetType("Fika.Core.Main.Players.FikaBot, Fika.Core", false);
                if (fikaBot != null && AccessTools.DeclaredMethod(fikaBot, nameof(Player.ApplyExplosionDamageToArmor)) != null)
                    Patch(fikaBot, nameof(Player.ApplyExplosionDamageToArmor), nameof(ExplosionArmorPrefix));
                enabled = true;
                LogSource.Log?.LogInfo($"[Escort armor] Squad frame armor enabled, FikaBot={fikaBot != null}");
            }
            catch (Exception e)
            {
                // All prefixes require enabled, so a partial bind keeps native armor.
                LogSource.Log?.LogError("[Escort armor] Failed to bind armor, keeping native protection: " + e);
            }
        }

        internal static void ResetRaid() => Frames.Clear();
        internal static void Forget(EchelonMemberState member) => Frames.Remove(member);
        internal static float LastHit(EchelonMemberState member) =>
            Frames.TryGetValue(member, out var frame) ? frame.LastHit : float.NegativeInfinity;

        private static bool TryGetEscort(Player player, out EchelonMemberState member)
        {
            member = null;
            var members = EchelonRuntime.ActiveMembers;
            if (!enabled || members.Count == 0 || player == null) return false;

            // Multiple wrappers can point to the same IL2CPP player. A replacement bot
            // with the same profile ID must never inherit another body's protection.
            for (int i = 0; i < members.Count; i++)
            {
                var m = members[i];
                if (m == null || !Gfl2Ref.Same(m.Player, player)) continue;
                if (m.AllowGenuineDeath || player.IsYourPlayer || EchelonRaidManager.IsRemoteFikaClient() ||
                    EchelonRuntime.FrameTier?.Invoke(m) != Tier || EchelonRuntime.RoleOf(m) == EchelonRole.Unknown)
                    return false;
                member = m;
                return true;
            }
            return false;
        }

        // The target's armor still processes the adjusted slash/stab, exactly once.
        private static void BeforeBladeArmor(Player __instance, ref DamageInfo damageInfo)
        {
            if (EchelonRuntime.ActiveMembers.Count == 0 || damageInfo == null || damageInfo.DamageType != EDamageType.Melee ||
                __instance == null || !__instance.IsAI || __instance.HealthController?.IsAlive != true ||
                EchelonRaidManager.IsRemoteFikaClient()) return;

            var source = damageInfo.Player?.iPlayer;
            if (source == null || !EchelonRuntime.TryGetMember(source.ProfileId, out var member) ||
                !Gfl2Ref.Same(member.Player, source) || !member.IsAlive || member.IsDowned ||
                !member.ResolvedSignatureWeapon || EchelonRuntime.RoleOf(member) != EchelonRole.Melee ||
                !Gfl2Cast.Is<Player.BaseKnifeController>(member.Player.HandsController, out var blade)) return;
            if (EchelonRuntime.IsForbiddenNeutralTarget(__instance) ||
                member.BotOwner?.BotsGroup?.IsEnemy(__instance) != true) return;
            damageInfo.Damage = DemoFrame.BladeDamage(blade.LastKickType == Player.EKickType.Stab);
        }

        internal static bool IsCombatDamageType(EDamageType type)
        {
            switch (type)
            {
                case EDamageType.Bullet:
                case EDamageType.Melee:
                case EDamageType.Explosion:
                case EDamageType.GrenadeFragment:
                case EDamageType.Landmine:
                case EDamageType.Sniper:
                case EDamageType.Blunt:
                case EDamageType.Btr:
                case EDamageType.Artillery:
                case EDamageType.ThermobaricExplosion:
                case EDamageType.Impact:
                    return true;
                default:
                    return false;
            }
        }

        private static void ApplyDamagePrefix(Player __instance, ref DamageInfo damageInfo,
            EBodyPart bodyPartType, EBodyPartColliderType colliderType)
        {
            if (damageInfo == null || damageInfo.Damage <= 0.01f || !IsCombatDamageType(damageInfo.DamageType) ||
                !TryGetEscort(__instance, out var member) || member.IsDowned) return;
            float now = Time.time;
            if (now < member.InvulnerableUntil) return;
            if (!Frames.TryGetValue(member, out var frame))
                Frames.Add(member, frame = new Frame(EchelonRuntime.RoleOf(member) == EchelonRole.Defender));
            damageInfo.Damage = Mitigate(frame, bodyPartType, colliderType, damageInfo.Damage, damageInfo.PenetrationPower, now,
                DemoRoleSkills.IncomingScale(member));
        }

        private static bool ProceedArmorPrefix(Player __instance, ref DamageInfo damageInfo, ref Il2CppSystem.Collections.Generic.List<ArmorComponent> __result)
        {
            if (damageInfo == null || !IsCombatDamageType(damageInfo.DamageType) || !TryGetEscort(__instance, out _)) return true;
            __result = new Il2CppSystem.Collections.Generic.List<ArmorComponent>(0);
            return false;
        }

        private static bool IgnoreArmorBoolPrefix(Player __instance, ref bool __result)
        {
            if (!TryGetEscort(__instance, out _)) return true;
            __result = false;
            return false;
        }

        private static bool ExplosionArmorPrefix(Player __instance) => !TryGetEscort(__instance, out _);

        internal static void Tick()
        {
            if (Frames.Count == 0 || Time.timeScale <= 0f) return;
            float now = Time.time;
            var members = EchelonRuntime.ActiveMembers;
            for (int i = 0; i < members.Count; i++)
            {
                var m = members[i];
                if (Frames.TryGetValue(m, out var frame) && m.IsAlive)
                    Recharge(frame, now, m.LastCombatEngageTime, m.IsDowned || m.BotOwner?.Memory?.IsUnderFire == true);
            }
        }

        internal static void Recharge(Frame frame, float now, float lastCombat, bool suppressed)
        {
            if (suppressed) frame.LastHit = now;
            if (now - frame.LastCheck < 1f) return;
            float fraction = RoleCombatRules.Recharge(frame.Rank, now, frame.LastCheck, Math.Max(frame.LastHit, lastCombat));
            frame.LastCheck = now;
            if (fraction > 0f) Restore(frame, fraction, 0);
        }

        internal static void RewardKill(EchelonMemberState m, bool melee)
        {
            if (Frames.TryGetValue(m, out var frame))
                Restore(frame, melee ? .30f : .20f, melee ? 0 : 1);
        }

        internal static void Restore(Frame frame, float fraction, int firstZone)
        {
            for (int z = firstZone; z < 3; z++)
            {
                frame.Outer[z] = RoleCombatRules.Restore(frame.Outer[z], frame.OuterCapacity[z], fraction);
                frame.Liner[z] = RoleCombatRules.Restore(frame.Liner[z], frame.LinerCapacity[z], fraction);
            }
        }

        internal static float Mitigate(Frame frame, EBodyPart part, EBodyPartColliderType collider,
            float incomingDmg, float penPower, float now, float roleScale = 1f)
        {
            int zone = collider == EBodyPartColliderType.NeckFront || collider == EBodyPartColliderType.NeckBack ? 1 :
                       part == EBodyPart.Head ? 0 : part == EBodyPart.Chest || part == EBodyPart.Stomach ? 1 : 2;
            bool face = collider == EBodyPartColliderType.Eyes || collider == EBodyPartColliderType.Jaw;
            int armorClass = RoleCombatRules.FrameClass(frame.Rank, zone, face);
            frame.LastHit = frame.LastCheck = now;
            float mult = ResolveLayer(ref frame.Outer[zone], frame.OuterCapacity[zone], armorClass + frame.OuterBonus,
                penPower, frame.Rank, RoleCombatRules.FrameHeadRicochetChance(frame.Rank, zone, face), out bool penetrated);
            if (penetrated)
                mult *= ResolveLayer(ref frame.Liner[zone], frame.LinerCapacity[zone], armorClass - 1, penPower,
                    frame.Rank, 0f, out _);
            return Math.Min(incomingDmg, Math.Max(1f, incomingDmg * mult * roleScale));
        }

        private static float ResolveLayer(ref float durability, float maximum, int armorClass, float penPower,
            int tier, float ricochet, out bool penetrated)
        {
            penetrated = true;
            if (durability <= 0f) return 1f;
            float tierFraction = (tier - 1) / 5f;
            float wear = .6f - .2f * tierFraction;
            float ratio = durability / maximum;
            if (ricochet > 0f && ratio > .20f && penPower < armorClass * 10f + 12f && Roll() < ricochet)
            {
                penetrated = false;
                durability = Math.Max(0f, durability - 1.5f * wear);
                return .05f;
            }
            float chance = RoleCombatRules.FramePenetrationChance(armorClass, ratio, penPower);
            if (chance <= 0f || (chance < 1f && Roll() >= chance))
            {
                penetrated = false;
                durability = Math.Max(0f, durability - wear * Math.Max(2.5f, penPower * .26f));
                return .26f * (1f - .5f * tierFraction);
            }
            float effective = (121f - 5000f / (45f + ratio * 200f)) * armorClass * .1f;
            float fraction = Math.Min(1f, Math.Max(0f, (penPower - effective + 10f) / 20f));
            durability = Math.Max(0f, durability - wear * Math.Max(3f, penPower * .20f));
            return .62f + (.96f - .62f) * fraction;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static float Roll() => UnityEngine.Random.value;
    }
}
