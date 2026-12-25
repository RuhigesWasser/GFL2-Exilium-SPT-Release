using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using EFT;
using EFT.Ballistics;
using EFT.InventoryLogic;
using Gfl2.Destroyer;
using HarmonyLib;
using UnityEngine;
using LogSource = Gfl2.Destroyer.Rendering.Plugin;

namespace Gfl2.ExiliumProgression.Client
{
    // R6 ExiliumCombatEngine and RoleCombatRules, fixed to the Demo's tier 3
    // frame. Role skills, neural keys and commander bonuses are separate axes.
    internal static class DemoFrameArmor
    {
        private const int Tier = 3;
        private static readonly float[] OuterCapacity = { 35f, 63f, 140f };
        private static readonly float[] LinerCapacity = { 18f, 32f, 70f };
        private static readonly Dictionary<EchelonMemberState, Frame> Frames = new Dictionary<EchelonMemberState, Frame>();
        private static bool enabled;

        internal sealed class Frame
        {
            internal readonly float[] Outer = (float[])OuterCapacity.Clone();
            internal readonly float[] Liner = (float[])LinerCapacity.Clone();
            internal float LastHit;
            internal float LastCheck;
        }

        internal static void Bind()
        {
            if (enabled) return;
            var harmony = new Harmony("local.gfl2.demo.framearmor");
            void Patch(Type type, string method, string prefix)
            {
                var target = AccessTools.DeclaredMethod(type, method) ?? throw new MissingMethodException(type.FullName, method);
                harmony.Patch(target, prefix: new HarmonyMethod(typeof(DemoFrameArmor), prefix));
            }

            try
            {
                // FikaBot.ApplyDamageInfo forwards to Player.ApplyDamageInfo via FikaPlayer.
                // Only the explosion durability override has its own implementation.
                Patch(typeof(Player), nameof(Player.ApplyDamageInfo), nameof(ApplyDamagePrefix));
                Patch(typeof(Player), nameof(Player.ProceedDamageThroughArmor), nameof(ProceedArmorPrefix));
                Patch(typeof(Player), nameof(Player.IsShotDeflectedByHeavyArmor), nameof(IgnoreArmorBoolPrefix));
                Patch(typeof(Player), nameof(Player.IsBleedingBlockedByLightArmor), nameof(IgnoreArmorBoolPrefix));
                Patch(typeof(Player), nameof(Player.ApplyExplosionDamageToArmor), nameof(ExplosionArmorPrefix));
                var fikaBot = Type.GetType("Fika.Core.Main.Players.FikaBot, Fika.Core", false);
                if (fikaBot != null)
                    Patch(fikaBot, nameof(Player.ApplyExplosionDamageToArmor), nameof(ExplosionArmorPrefix));
                enabled = true;
                LogSource.Log?.LogInfo($"[Escort armor] Tier 3 escort armor enabled, FikaBot={fikaBot != null}");
            }
            catch (Exception e)
            {
                // All prefixes require enabled, so a partial bind keeps native armor.
                LogSource.Log?.LogError("[Escort armor] Failed to bind armor, keeping native protection: " + e);
            }
        }

        internal static void ResetRaid() => Frames.Clear();

        private static bool TryGetEscort(Player player, out EchelonMemberState member)
        {
            member = null;
            return enabled && EchelonRuntime.ActiveMembers.Count != 0 && player != null && !player.IsYourPlayer &&
                EchelonRuntime.TryGetMember(player.ProfileId, out member) && ReferenceEquals(member.Player, player) &&
                !member.AllowGenuineDeath && EchelonRuntime.FrameTier?.Invoke(member) == Tier &&
                EchelonRuntime.RoleOf(member) != EchelonRole.Unknown;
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
            if (damageInfo.Damage <= 0.01f || !IsCombatDamageType(damageInfo.DamageType) ||
                !TryGetEscort(__instance, out var member) || member.IsDowned) return;
            float now = Time.time;
            if (now < member.InvulnerableUntil) return;
            if (!Frames.TryGetValue(member, out var frame))
                Frames.Add(member, frame = new Frame());
            damageInfo.Damage = Mitigate(frame, bodyPartType, colliderType, damageInfo.Damage, damageInfo.PenetrationPower, now);
        }

        private static bool ProceedArmorPrefix(Player __instance, ref DamageInfo damageInfo, ref List<ArmorComponent> __result)
        {
            if (!IsCombatDamageType(damageInfo.DamageType) || !TryGetEscort(__instance, out _)) return true;
            __result = new List<ArmorComponent>(0);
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
            float start = Math.Max(frame.LastCheck, Math.Max(frame.LastHit, lastCombat) + 16f);
            frame.LastCheck = now;
            if (now <= start) return;
            float fraction = (now - start) * .036f;
            for (int zone = 0; zone < 3; zone++)
            {
                frame.Outer[zone] = Math.Min(OuterCapacity[zone], frame.Outer[zone] + fraction * OuterCapacity[zone]);
                frame.Liner[zone] = Math.Min(LinerCapacity[zone], frame.Liner[zone] + fraction * LinerCapacity[zone]);
            }
        }

        internal static int FrameClass(int zone, bool face) => zone != 0 ? 4 : face ? 2 : Tier;

        internal static float Mitigate(Frame frame, EBodyPart part, EBodyPartColliderType collider,
            float incomingDmg, float penPower, float now)
        {
            int zone = collider == EBodyPartColliderType.NeckFront || collider == EBodyPartColliderType.NeckBack ? 1 :
                part == EBodyPart.Head ? 0 : part == EBodyPart.Chest || part == EBodyPart.Stomach ? 1 : 2;
            bool face = collider == EBodyPartColliderType.Eyes || collider == EBodyPartColliderType.Jaw;
            int armorClass = FrameClass(zone, face);
            frame.LastHit = frame.LastCheck = now;
            float mult = ResolveLayer(ref frame.Outer[zone], OuterCapacity[zone], armorClass, penPower,
                zone == 0 && !face, out bool penetrated);
            if (penetrated)
                mult *= ResolveLayer(ref frame.Liner[zone], LinerCapacity[zone], armorClass - 1, penPower, false, out _);
            return Math.Min(incomingDmg, Math.Max(1f, incomingDmg * mult));
        }

        private static float ResolveLayer(ref float durability, float maximum, int armorClass, float penPower,
            bool helmet, out bool penetrated)
        {
            penetrated = true;
            if (durability <= 0f) return 1f;
            const float wear = .52f;
            float ratio = durability / maximum;
            if (helmet && ratio > .20f && penPower < armorClass * 10f + 12f && Roll() < .14f)
            {
                penetrated = false;
                durability = Math.Max(0f, durability - 1.5f * wear);
                return .05f;
            }

            float effective = (121f - 5000f / (45f + ratio * 200f)) * armorClass * .1f;
            float gap = effective - penPower;
            float chance = gap <= 0f ? .9f - .01f * gap : gap >= 15f ? 0f : .4f * (15f - gap) * (15f - gap) / 100f;
            if (chance <= 0f || (chance < 1f && Roll() >= chance))
            {
                penetrated = false;
                durability = Math.Max(0f, durability - wear * Math.Max(2.5f, penPower * .26f));
                return .208f;
            }
            float fraction = Math.Min(1f, Math.Max(0f, (10f - gap) / 20f));
            durability = Math.Max(0f, durability - wear * Math.Max(3f, penPower * .20f));
            return .62f + (.96f - .62f) * fraction;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static float Roll() => UnityEngine.Random.value;
    }
}
