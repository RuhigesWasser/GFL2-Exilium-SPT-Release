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
    // Keep the 4.1.6 damage hooks and use the rank confirmed by the equipment server.
    internal static class DemoFrameArmor
    {
        private static int Tier => DemoFrame.Tier;
        private static readonly Dictionary<EchelonMemberState, Frame> Frames = new Dictionary<EchelonMemberState, Frame>();
        private static bool enabled;

        internal sealed class Frame
        {
            internal readonly int Rank = Tier;
            internal readonly int OuterBonus;
            internal readonly float[] OuterCapacity, LinerCapacity, Outer, Liner;
            internal Frame(bool defender = false)
            {
                OuterBonus = defender && Rank == 5 ? 1 : 0;
                // Use integer scaling before rounding the liner. A Lv.5 defender has exactly 27 head liner.
                int head = (Rank + 4) * (OuterBonus == 1 ? 6 : 5);
                OuterCapacity = new[] { (float)head, 9f * head / 5f, 4f * head };
                LinerCapacity = Array.ConvertAll(OuterCapacity, n => (float)Math.Ceiling(n * .5f));
                Outer = (float[])OuterCapacity.Clone();
                Liner = (float[])LinerCapacity.Clone();
            }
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
                LogSource.Log?.LogInfo($"[Escort armor] Escort armor enabled, FikaBot={fikaBot != null}");
            }
            catch (Exception e)
            {
                // All prefixes require enabled, so a partial bind keeps native armor.
                LogSource.Log?.LogError("[Escort armor] Failed to bind armor, keeping native protection: " + e);
            }
        }

        internal static void ResetRaid() => Frames.Clear();
        internal static void Forget(EchelonMemberState member) => Frames.Remove(member);
        internal static float LastHit(EchelonMemberState m) =>
            Frames.TryGetValue(m, out var frame) ? frame.LastHit : float.NegativeInfinity;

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
                Frames.Add(member, frame = new Frame(EchelonRuntime.RoleOf(member) == EchelonRole.Defender));
            damageInfo.Damage = Mitigate(frame, bodyPartType, colliderType, damageInfo.Damage, damageInfo.PenetrationPower, now,
                DemoRoleSkills.IncomingScale(member));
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
            float start = Math.Max(frame.LastCheck, Math.Max(frame.LastHit, lastCombat) + (frame.Rank == 5 ? 14f : 16f));
            frame.LastCheck = now;
            if (now <= start) return;
            float fraction = (now - start) * (frame.Rank == 5 ? .045f : .036f);
            Restore(frame, fraction, 0);
        }

        internal static void RewardKill(EchelonMemberState member, bool melee)
        {
            if (Frames.TryGetValue(member, out var frame))
                Restore(frame, melee ? .30f : .20f, melee ? 0 : 1);
        }

        private static void Restore(Frame frame, float fraction, int firstZone)
        {
            for (int zone = firstZone; zone < 3; zone++)
            {
                frame.Outer[zone] = Math.Min(frame.OuterCapacity[zone], frame.Outer[zone] + fraction * frame.OuterCapacity[zone]);
                frame.Liner[zone] = Math.Min(frame.LinerCapacity[zone], frame.Liner[zone] + fraction * frame.LinerCapacity[zone]);
            }
        }

        internal static int FrameClass(int rank, int zone, bool face) =>
            zone != 0 ? (rank == 5 ? 5 : 4) : face ? (rank == 5 ? 3 : 2) : rank;

        internal static float Mitigate(Frame frame, EBodyPart part, EBodyPartColliderType collider,
            float incomingDmg, float penPower, float now, float roleScale = 1f)
        {
            int zone = collider == EBodyPartColliderType.NeckFront || collider == EBodyPartColliderType.NeckBack ? 1 :
                part == EBodyPart.Head ? 0 : part == EBodyPart.Chest || part == EBodyPart.Stomach ? 1 : 2;
            bool face = collider == EBodyPartColliderType.Eyes || collider == EBodyPartColliderType.Jaw;
            int armorClass = FrameClass(frame.Rank, zone, face);
            frame.LastHit = frame.LastCheck = now;
            float mult = ResolveLayer(ref frame.Outer[zone], frame.OuterCapacity[zone], armorClass + frame.OuterBonus, penPower, frame.Rank,
                zone == 0 && !face, out bool penetrated);
            if (penetrated)
                mult *= ResolveLayer(ref frame.Liner[zone], frame.LinerCapacity[zone], armorClass - 1, penPower, frame.Rank, false, out _);
            return Math.Min(incomingDmg, Math.Max(1f, incomingDmg * mult * roleScale));
        }

        private static float ResolveLayer(ref float durability, float maximum, int armorClass, float penPower,
            int rank, bool helmet, out bool penetrated)
        {
            penetrated = true;
            if (durability <= 0f) return 1f;
            float wear = rank == 5 ? .44f : .52f;
            float ratio = durability / maximum;
            if (helmet && ratio > .20f && penPower < armorClass * 10f + 12f && Roll() < (rank == 5 ? .22f : .14f))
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
                return rank == 5 ? .156f : .208f;
            }
            float fraction = Math.Min(1f, Math.Max(0f, (10f - gap) / 20f));
            durability = Math.Max(0f, durability - wear * Math.Max(3f, penPower * .20f));
            return .62f + (.96f - .62f) * fraction;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static float Roll() => UnityEngine.Random.value;
    }
}
