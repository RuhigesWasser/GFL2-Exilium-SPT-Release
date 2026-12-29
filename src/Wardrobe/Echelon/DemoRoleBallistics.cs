using System;
using System.Collections.Generic;
using Comfort.Common;
using EFT;
using EFT.Ballistics;
using EFT.InventoryLogic;
using Gfl2.ExiliumProgression.Client;
using HarmonyLib;
using UnityEngine;

namespace Gfl2.Destroyer
{
    internal static class DemoRoleBallistics
    {
        private static readonly HashSet<string> Credited = new(StringComparer.Ordinal);
        private static Il2CppSystem.Collections.Generic.List<ArmorComponent> armorBuffer;

        // The armor callbacks do not identify the target. Carry the context only inside
        // the specific hostile hit, including when a different mod nests a damage call.
        private struct Scope
        {
            internal int Epoch, Depth;
            internal object Item;
            internal Player Target;
            internal bool Piercing, Vulnerable, AddedPen;
            internal float AddedWear;
        }

        [ThreadStatic] private static List<Scope> stack;
        private static int raidEpoch;

        private static Scope Begin(object item, Player target)
        {
            if (!DemoRoleSkills.Active) return default;
            var frames = stack ??= new List<Scope>(4);
            if (frames.Count > 0 && frames[0].Epoch != raidEpoch) frames.Clear();
            var scope = new Scope { Epoch = raidEpoch, Item = item, Target = target, Depth = frames.Count + 1 };
            frames.Add(scope);
            return scope;
        }

        private static bool SameHit(Scope scope, object item, Player target)
        {
            if (!ReferenceEquals(target, null) && !Gfl2Ref.Same(scope.Target, target)) return false;
            if (Gfl2Ref.Same(scope.Item, item)) return true;
            // 48982 boxes the native DamageInfo value again at the plate and health callbacks.
            // Compare only within the current call chain. A shared ammo ID alone is insufficient.
            return scope.Item is DamageInfo a && item is DamageInfo b &&
                a.DamageType == b.DamageType && a.FireIndex == b.FireIndex &&
                a.Player != null && Gfl2Ref.Same(a.Player, b.Player) &&
                string.Equals(a.SourceId, b.SourceId, StringComparison.Ordinal);
        }

        private static bool Inherit(ref Scope scope)
        {
            // Nested callbacks for the same projectile must see, not multiply, the original bonuses.
            for (int i = scope.Depth - 2; i >= 0; --i)
            {
                var previous = stack[i];
                if (!SameHit(previous, scope.Item, scope.Target)) continue;
                scope.Piercing = previous.Piercing;
                scope.Vulnerable = previous.Vulnerable;
                return true;
            }
            return false;
        }

        private static void Commit(Scope scope)
        {
            if (scope.Depth > 0 && scope.Epoch == raidEpoch && stack?.Count == scope.Depth)
                stack[scope.Depth - 1] = scope;
        }

        private static void End(Scope scope)
        {
            if (scope.Depth > 0 && scope.Epoch == raidEpoch && stack != null && stack.Count >= scope.Depth)
                stack.RemoveRange(scope.Depth - 1, stack.Count - scope.Depth + 1);
        }

        private static Scope Current(object item, Player target = null)
        {
            var frames = stack;
            if (frames == null || frames.Count == 0 || !DemoRoleSkills.Active) return default;
            var top = frames[frames.Count - 1];
            return top.Epoch == raidEpoch && SameHit(top, item, target) ? top : default;
        }

        internal static void Install(Harmony harmony)
        {
            void Patch(Type type, string method, string before, string after = null, string end = null)
            {
                try
                {
                    HarmonyMethod Hook(string key) => key == null ? null : new HarmonyMethod(typeof(DemoRoleBallistics), key);
                    var target = AccessTools.DeclaredMethod(type, method) ?? throw new MissingMethodException(type.Name, method);
                    harmony.Patch(target, prefix: Hook(before), postfix: Hook(after), finalizer: Hook(end));
                }
                catch (Exception ex)
                {
                    Rendering.Plugin.Log?.LogWarning($"[Escort skills] {type.Name}.{method} unavailable: {ex.GetBaseException().Message}");
                }
            }

            Patch(typeof(Player), nameof(Player.SetShotStatus), nameof(BeforeStatus), end: nameof(EndStatus));
            Patch(typeof(Player), nameof(Player.ApplyShot), nameof(BeforeArmor), end: nameof(EndArmor));
            Patch(typeof(ArmorComponent), nameof(ArmorComponent.Deflects), nameof(AllowRicochet));
            Patch(typeof(ArmorComponent), nameof(ArmorComponent.ApplyDamage), nameof(BeforePlate), nameof(AfterPlate));
            Patch(typeof(Player), nameof(Player.ApplyDamageInfo), nameof(OnHit));
            Patch(typeof(Player), nameof(Player.OnBeenKilledByAggressor), null, nameof(Killed));
        }

        internal static void ResetRaid()
        {
            Credited.Clear();
            unchecked { ++raidEpoch; }
            stack?.Clear();
            armorBuffer = null;
        }

        private static bool Hostile(EchelonMemberState m, Player target) =>
            target != null && target.IsAI && !target.IsYourPlayer && !EchelonRuntime.IsForbiddenNeutralTarget(target) &&
            m.BotOwner?.BotsGroup?.IsEnemy(target) == true;

        private static bool Attacking(IPlayer source, Player target, out EchelonMemberState m)
        {
            m = null;
            return DemoRoleSkills.Active && source != null && target?.HealthController?.IsAlive == true &&
                EchelonRuntime.TryGetMember(source.ProfileId, out m) && Gfl2Ref.Same(m.Player, source) &&
                DemoRoleSkills.IsCurrent(m) && Hostile(m, target);
        }

        private static bool HasArmor(Player target, bool heavy)
        {
            if (target.Inventory == null) return false;
            var armor = armorBuffer ??= new Il2CppSystem.Collections.Generic.List<ArmorComponent>(12);
            try
            {
                target.Inventory.GetPutOnArmorsNonAlloc(armor);
                for (int i = 0; i < armor.Count; i++)
                {
                    var component = armor[i];
                    var repair = component?.Repairable;
                    if (repair == null || repair.MaxDurability <= 0f) continue;
                    if (heavy ? component.ArmorClass >= 5 && repair.Durability > 0f :
                        repair.Durability < .5f * repair.MaxDurability) return true;
                }
                return false;
            }
            finally { armor.Clear(); }
        }

        private static bool Exposed(Player target) => EchelonSkillEffects.IsSuppressed(target) || HasArmor(target, false);

        private static void BeforeStatus(Player __instance, Shot shot, out Scope __state)
        {
            __state = Begin(shot, __instance);
            if (__state.Depth == 0 || DemoFrame.Tier != 5 || shot == null) return;
            try
            {
                if (!Attacking(shot.Player?.iPlayer, __instance, out var m) || Inherit(ref __state)) return;
                var role = DemoRoles.Resolve(m);
                __state.Piercing = role == EchelonRole.Sniper && EchelonRuntime.IsOverwatchActive(m);
                if (role != EchelonRole.Vanguard || !Exposed(__instance)) return;
                shot.PenetrationPower += 5f;
                __state.AddedPen = true;
            }
            catch (Exception ex) { DemoRoleSkills.Warn(ex); }
            finally { Commit(__state); }
        }

        private static void EndStatus(Shot shot, Scope __state)
        {
            End(__state);
            if (__state.AddedPen && shot != null) shot.PenetrationPower = Math.Max(0f, shot.PenetrationPower - 5f);
        }

        private static bool AllowRicochet(Shot shot) =>
            !Current(shot).Piercing || UnityEngine.Random.value < .30f;

        private static void BeforeArmor(Player __instance, ref DamageInfo damageInfo, out Scope __state)
        {
            __state = Begin(damageInfo, __instance);
            if (__state.Depth == 0 || damageInfo?.DamageType != EDamageType.Bullet) return;
            try
            {
                if (!Attacking(damageInfo.Player?.iPlayer, __instance, out var m) || Inherit(ref __state)) return;
                var role = DemoRoles.Resolve(m);
                __state.Piercing = role == EchelonRole.Sniper && DemoFrame.Tier == 5 && EchelonRuntime.IsOverwatchActive(m);
                if (role != EchelonRole.Vanguard) return;
                float extra = damageInfo.ArmorDamage * .35f;
                damageInfo.ArmorDamage += extra;
                __state.AddedWear = extra;
                if (DemoFrame.Tier != 5 || !Exposed(__instance)) return;
                __state.Vulnerable = true;
                damageInfo.PenetrationPower += 5f;
                __state.AddedPen = true;
            }
            catch (Exception ex) { DemoRoleSkills.Warn(ex); }
            finally { Commit(__state); }
        }

        private static void EndArmor(DamageInfo damageInfo, Scope __state)
        {
            End(__state);
            if (damageInfo == null) return;
            if (__state.AddedPen) damageInfo.PenetrationPower = Math.Max(0f, damageInfo.PenetrationPower - 5f);
            if (__state.AddedWear != 0f) damageInfo.ArmorDamage = Math.Max(0f, damageInfo.ArmorDamage - __state.AddedWear);
        }

        private static bool Penetrated(DamageInfo hit) => !hit.BlockedBy.HasValue && !hit.DeflectedBy.HasValue;

        private static void BeforePlate(ArmorComponent __instance, ref DamageInfo damageInfo, out float __state)
        {
            __state = 0f;
            if (Current(damageInfo).Piercing && Penetrated(damageInfo) &&
                __instance.ArmorClass >= 5 && __instance.ArmorClass <= 6)
                __state = damageInfo.Damage;
        }

        private static void AfterPlate(ref DamageInfo damageInfo, float __state)
        {
            if (__state > 0f && Current(damageInfo).Piercing && damageInfo != null && damageInfo.Damage > 0f && damageInfo.Damage < __state && Penetrated(damageInfo))
                damageInfo.Damage += (__state - damageInfo.Damage) * .50f;
        }

        private static void PressureArea(EchelonMemberState m, Player victim)
        {
            var players = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance?.AllAlivePlayersList : null;
            if (players == null) return;
            var center = victim.Position;
            EchelonTacticalSight.BodyPoints(victim, out var origin, out _);
            for (int i = 0; i < players.Count; i++)
            {
                var target = players[i];
                if (target == null || (target.Position - center).sqrMagnitude > 100f || !Hostile(m, target)) continue;
                EchelonTacticalSight.BodyPoints(target, out var chest, out var head);
                if (EchelonTacticalSight.Clear(origin, chest) || (head != chest && EchelonTacticalSight.Clear(origin, head)))
                    EchelonSkillEffects.Suppress(target, m.Player, 3f, false);
            }
        }

        private static void Wound(Player target, EBodyPart part, bool melee)
        {
            var health = target.ActiveHealthController;
            if (health?.IsAlive != true) return;
            health.DoBleed(true, part);
            // EFT only accepts fractures on limbs. A torso/head hit disables a leg.
            var limb = part == EBodyPart.LeftArm || part == EBodyPart.RightArm || part == EBodyPart.RightLeg
                ? part : EBodyPart.LeftLeg;
            health.DoFracture(limb);
            if (melee) health.DoContusion(2.5f, 1f);
        }

        private static void OnHit(Player __instance, ref DamageInfo damageInfo, EBodyPart bodyPartType)
        {
            if (!DemoRoleSkills.Active || damageInfo == null || damageInfo.Damage <= .01f) return;
            if (Gfl2Ref.Same(__instance, DemoRoleSkills.Commander))
            {
                // Ongoing wound damage must not indefinitely restart the medic's combat timer.
                if (DemoFrameArmor.IsCombatDamageType(damageInfo.DamageType))
                    DemoFieldCare.CommanderHit(Time.time);
                EchelonRuntime.NoteCommanderFire(__instance, damageInfo);
                return;
            }
            try
            {
                var hit = damageInfo;
                if (!Attacking(hit.Player?.iPlayer, __instance, out var m)) return;
                var role = DemoRoles.Resolve(m);
                if (role == EchelonRole.Melee && hit.DamageType == EDamageType.Melee)
                {
                    var type = __instance.Profile?.Info?.Settings?.Role;
                    if (DemoFrame.Tier == 5 && ((type.HasValue && (type.Value.IsBoss() || type.Value.IsFollower())) ||
                        HasArmor(__instance, true))) hit.Damage *= 1.30f;
                    Wound(__instance, bodyPartType, true);
                    EchelonSkillEffects.Suppress(__instance, m.Player, 2.5f, false);
                }
                if (hit.DamageType != EDamageType.Bullet) return;
                if (role == EchelonRole.Vanguard)
                {
                    var scope = Current(hit, __instance);
                    if (DemoFrame.Tier == 5 && (scope.Depth > 0 ? scope.Vulnerable : Exposed(__instance))) hit.Damage *= 1.20f;
                    EchelonSkillEffects.Suppress(__instance, m.Player, 1.5f, false);
                }
                if (role != EchelonRole.Sniper || !Penetrated(hit)) return;
                var delta = m.Player.Position - __instance.Position;
                if (RoleCombatRules.Precision(DemoFrame.Tier, EchelonRuntime.IsOverwatchActive(m), delta.magnitude, delta.y))
                {
                    hit.Damage *= 1.20f;
                    Wound(__instance, bodyPartType, false);
                }
                if (DemoFrame.Tier == 5 && bodyPartType == EBodyPart.Head) PressureArea(m, __instance);
            }
            catch (Exception ex) { DemoRoleSkills.Warn(ex); }
        }

        private static void Killed(Player __instance, IPlayer aggressor, EBodyPart bodyPart, EDamageType lethalDamageType)
        {
            if (!DemoRoleSkills.Active || DemoFrame.Tier != 5 || __instance == null || aggressor == null) return;
            try
            {
                if (!EchelonRuntime.TryGetMember(aggressor.ProfileId, out var m) || !Gfl2Ref.Same(aggressor, m.Player) ||
                    !DemoRoleSkills.IsCurrent(m) || !Hostile(m, __instance) || string.IsNullOrEmpty(__instance.ProfileId) ||
                    !Credited.Add(__instance.ProfileId)) return;
                if (DemoRoles.Resolve(m) == EchelonRole.Sniper)
                {
                    if (bodyPart != EBodyPart.Head || lethalDamageType != EDamageType.Bullet) PressureArea(m, __instance);
                    return;
                }
                DemoRoleSkills.RewardKill(m, lethalDamageType == EDamageType.Melee);
            }
            catch (Exception ex) { DemoRoleSkills.Warn(ex); }
        }
    }
}
