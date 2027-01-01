using Plugin = Gfl2.Destroyer.Rendering.Plugin;
using System;
using System.Collections.Generic;
using System.Linq.Expressions;
using System.Runtime.CompilerServices;
using Comfort.Common;
using EFT;
using EFT.Animations;
using EFT.HealthSystem;
using EFT.InventoryLogic;
using Gfl2.Destroyer;
using HarmonyLib;
using UnityEngine;

namespace Gfl2.ExiliumProgression.Client
{
    /// <summary>Raid-local modifiers applied on top of EFT's skill and equipment calculations.</summary>
    internal static class DemoRoleHandling
    {
        private const float Handling = 1.2f;
        private const float Sway = 0.8f;
        private static Player commander;
        private static float commanderAimSpeedScale = 1f;
        private static float commanderAimSwayScale = 1f;
        private static float commanderBreathSwayScale = 1f;
        private static float commanderMagTimeScale = 1f;
        private static readonly Dictionary<MovementContext, float> MoveRates = new Dictionary<MovementContext, float>();
        private static readonly Dictionary<Player, int> Charges = new Dictionary<Player, int>();
        private static readonly List<Player> ExpiredCharges = new List<Player>();

        internal static void Install(Harmony harmony)
        {
            void Prefix(Type type, string method, string patch)
            {
                harmony.Patch(AccessTools.Method(type, method), prefix: new HarmonyMethod(typeof(DemoRoleHandling), patch));
            }
            Prefix(typeof(MovementContext), nameof(MovementContext.ProjectMotionToSurface), nameof(ScaleMovement));
            Prefix(typeof(MovementContext), nameof(MovementContext.SetPhysicalCondition), nameof(FilterFracture));
            Prefix(typeof(Player), nameof(Player.ApplyHitDebuff), nameof(FilterHitDebuff));
            Prefix(typeof(FirearmsAnimator), nameof(FirearmsAnimator.SetSpeedParameters), nameof(ScaleAnimator));
            Prefix(typeof(PlayerAnimator), nameof(PlayerAnimator.SetSpeedParameters), nameof(ScaleAnimator));
            foreach (var method in new[] { nameof(ProceduralWeaponAnimation.UpdateWeaponVariables), nameof(ProceduralWeaponAnimation.ManualSetVariables) })
                harmony.Patch(AccessTools.Method(typeof(ProceduralWeaponAnimation), method),
                    prefix: new HarmonyMethod(typeof(DemoRoleHandling), nameof(BeforeWeaponUpdate)),
                    postfix: new HarmonyMethod(typeof(DemoRoleHandling), nameof(AfterWeaponUpdate)));
            harmony.Patch(AccessTools.Method(typeof(BreathEffector), nameof(BreathEffector.Process)),
                prefix: new HarmonyMethod(typeof(DemoRoleHandling), nameof(BeforeBreath)),
                finalizer: new HarmonyMethod(typeof(DemoRoleHandling), nameof(AfterBreath)));
            var load = AccessTools.Inner(typeof(Player.PlayerInventoryController), "LoadMagazineProcess");
            var ctor = load == null ? null : AccessTools.Constructor(load, new[]
            {
                typeof(InventoryController), typeof(Magazine), typeof(Ammo), typeof(int), typeof(bool), typeof(float)
            });
            if (ctor != null)
                harmony.Patch(ctor, prefix: new HarmonyMethod(typeof(DemoRoleHandling), nameof(ScaleMagazineTime)));
            else
                Plugin.Log?.LogWarning("Vanguard magazine loading bonus unavailable: missing LoadMagazineProcess constructor.");

        }

        internal static void Tick()
        {
            var members = EchelonRuntime.ActiveMembers;
            var main = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance?.MainPlayer : null;
            if (!DemoRoleSkills.Active || members.Count == 0 ||
                main == null || main.HealthController?.IsAlive != true)
            {
                Reset();
                return;
            }

            commander = main;
            bool hasVanguard = DemoRoleSkills.HasRolePassive(EchelonRole.Vanguard);
            bool hasSniper = DemoRoleSkills.HasRolePassive(EchelonRole.Sniper);
            bool hasMelee = DemoRoleSkills.HasRolePassive(EchelonRole.Melee);
            commanderAimSpeedScale = hasVanguard ? Handling : 1f;
            commanderAimSwayScale = commanderBreathSwayScale = hasSniper ? Sway : 1f;
            commanderMagTimeScale = hasVanguard ? 1f / Handling : 1f;
            var physical = main.Physical as Physical;
            AimDrain.Sync(physical, hasSniper ? .70f : 1f);
            BreathDrain.Sync(physical, hasSniper ? .70f : 1f);
            SprintDrain.Sync(physical, hasMelee ? .75f : 1f);
            SyncAim(main.ProceduralWeaponAnimation);

            MoveRates.Clear();
            ExpiredCharges.Clear();
            foreach (var p in Charges.Keys) ExpiredCharges.Add(p);
            Track(main, DemoRoleSkills.RoleDrawSpeed(main));
            for (int i = 0; i < members.Count; i++)
            {
                var member = members[i];
                if (member == null || member.Player == null || !member.IsAlive || member.IsDowned) continue;
                Track(member.Player, DemoRoleSkills.RoleDrawSpeed(member.Player));
                int tier = DemoRoleSkills.MeleeChargeTier(member.Player);
                if (tier <= 0) continue;
                ExpiredCharges.Remove(member.Player);
                SetCharge(member.Player, tier);
            }
            FlushExpired();
        }

        private static void Track(Player player, float draw)
        {
            float speed = DemoRoleSkills.RoleMoveSpeed(player);
            if (Math.Abs(speed - 1f) > 0.0005f && player.MovementContext != null)
                MoveRates[player.MovementContext] = speed;
            if (!(player.HandsController is Player.FirearmController gun)) return;
            float reload = DemoRoleSkills.RoleReloadSpeed(player);
            if (Math.Abs(reload - 1f) <= 0.0005f && Math.Abs(draw - 1f) <= 0.0005f) return;
            SyncAnimator(gun.FirearmsAnimator, reload, draw);
            SyncAnimator(player.MovementContext?.PlayerAnimator, reload, draw);
        }

        internal static void Reset()
        {
            if (ReferenceEquals(commander, null) && Charges.Count == 0 && Animators.Count == 0) return;
            commander = null;
            commanderAimSpeedScale = 1f;
            commanderAimSwayScale = 1f;
            commanderBreathSwayScale = 1f;
            commanderMagTimeScale = 1f;
            AimDrain.Sync(null, 1f);
            BreathDrain.Sync(null, 1f);
            SprintDrain.Sync(null, 1f);
            RestoreAim();
            MoveRates.Clear();
            ExpiredCharges.Clear();
            foreach (var p in Charges.Keys) ExpiredCharges.Add(p);
            foreach (var pair in Animators) pair.Value.Active = false;
            FlushExpired();
        }

        private static void FlushExpired()
        {
            foreach (var player in ExpiredCharges) SetCharge(player, 0);
            ExpiredCharges.Clear();
            ExpiredAnimators.Clear();
            foreach (var pair in Animators)
            {
                if (!pair.Value.Active) ExpiredAnimators.Add(pair.Key);
                pair.Value.Active = false;
            }
            foreach (var animator in ExpiredAnimators)
            {
                var rates = Animators[animator];
                Animators.Remove(animator);
                try { rates.Apply(animator, 1f, 1f); }
                catch (Exception ex) when (ex is MissingReferenceException || ex is ObjectDisposedException || ex is NullReferenceException)
                {
                    // A detached Unity weapon can lose its backing animator before the next tick.
                    NativeSpeeds.Remove(animator);
                }
            }
            ExpiredAnimators.Clear();
        }

        // EFT projects this blended delta onto the ground, then adds gravity and resolves collision.
        // Leave falls, vaulting, interaction animations and vertical motion untouched.
        private static void ScaleMovement(MovementContext __instance, ref Vector3 __0)
        {
            if (!MoveRates.TryGetValue(__instance, out float scale)) return;
            var state = __instance.CurrentState?.Name;
            if (state != EPlayerState.Run && state != EPlayerState.Sprint) return;
            __0.x *= scale;
            __0.z *= scale;
        }

        internal static void StopCharge(Player player)
        {
            if (ReferenceEquals(player, null)) return;
            SetCharge(player, 0);
            if (player != null && player.MovementContext != null) MoveRates.Remove(player.MovementContext);
        }

        private static void SetCharge(Player player, int tier)
        {
            Charges.TryGetValue(player, out int old);
            if (old == tier) return;
            if (tier > 0) Charges[player] = tier;
            else Charges.Remove(player);
            if (player == null || player.HealthController?.IsAlive != true || player.MovementContext == null) return;
            if (old == 0) player.RemoveStateSpeedLimit(Player.ESpeedLimit.Shot);
            if (old >= 5 || tier >= 5) player.UpdateSpeedLimitByHealth();
        }

        private static bool FilterHitDebuff(Player __instance, EDamageType __3)
        {
            if (!Charges.ContainsKey(__instance) || !DamageHelper.IsWeaponInduced(__3)) return true;
            // Preserve the awareness event. Skip only weapon stagger, stamina burn and forced sprint cancel.
            if (DamageHelper.IsEnemyDamage(__3)) __instance.IncreaseAwareness(20f);
            return false;
        }

        // Re-evaluate the real health state on both edges of the charge. No injury is healed.
        private static void FilterFracture(Player ____player, EPhysicalCondition __0, ref bool __1)
        {
            if (!__1 || ____player == null || !Charges.TryGetValue(____player, out int tier) || tier < 5) return;
            EBodyPart part;
            switch (__0)
            {
                case EPhysicalCondition.LeftLegDamaged: part = EBodyPart.LeftLeg; break;
                case EPhysicalCondition.RightLegDamaged: part = EBodyPart.RightLeg; break;
                default: return;
            }
            var health = ____player.HealthController;
            if (health != null && health.IsBodyPartBroken(part) && !health.IsBodyPartDestroyed(part)) __1 = false;
        }

        // Consumption.Delta is a live function of posture, skills, weapon mass and overweight.
        // Wrap the commander's own entries and only restore a wrapper that still belongs to us.
        private sealed class Drain
        {
            private readonly Physical.EConsumptionType type;
            private float currentScale = 1f;
            private Physical.Consumption entry;
            private Compute<float> original, scaled;

            internal Drain(Physical.EConsumptionType type) { this.type = type; }

            internal void Sync(Physical physical, float scale)
            {
                bool enabled = physical != null && Math.Abs(scale - 1f) > 0.0005f;
                currentScale = enabled ? scale : 1f;
                Physical.Consumption next = null;
                if (enabled && physical.Consumptions != null) physical.Consumptions.TryGetValue(type, out next);
                if (ReferenceEquals(next, entry)) return;
                if (entry != null && ReferenceEquals(entry.Delta, scaled)) entry.Delta = original;
                entry = null;
                original = scaled = null;
                if (next?.Delta == null) return;
                var native = next.Delta;
                original = native;
                entry = next;
                entry.Delta = scaled = new Compute<float>(() => native.Value * currentScale);
            }
        }

        private static readonly Drain AimDrain = new Drain(Physical.EConsumptionType.Aim);
        private static readonly Drain BreathDrain = new Drain(Physical.EConsumptionType.HoldBreath);
        private static readonly Drain SprintDrain = new Drain(Physical.EConsumptionType.Sprint);

        // BaseLoadTime already includes MagDrills and magazine modifiers here. It is a duration.
        private static void ScaleMagazineTime(InventoryController __0, ref float __5)
        {
            if (commander != null && Math.Abs(commanderMagTimeScale - 1f) > 0.0005f &&
                ReferenceEquals(__0, commander.InventoryController))
                __5 *= commanderMagTimeScale;
        }

        // Store the last unmodified speed sent by EFT, including fast draw and injured-arm overrides.
        // Changing the five-second kill bonus also updates a reload already in progress.
        private sealed class AnimatorRates
        {
            internal float Reload = 1f, Draw = 1f;
            internal float BaseReload, BaseDraw;
            internal bool Active;
            internal bool Provisional;

            internal void Apply(object animator, float reload, float draw)
            {
                if (Math.Abs(Reload - reload) <= 0.0005f && Math.Abs(Draw - draw) <= 0.0005f) return;
                Reload = reload;
                Draw = draw;
                // Both paths run the same prefix again with the original parameters.
                if (animator is FirearmsAnimator gun) gun.SetSpeedParameters(BaseReload, BaseDraw);
                else if (animator is PlayerAnimator body) body.SetSpeedParameters(BaseReload, BaseDraw);
            }
        }

        internal static void ResetRaidCache()
        {
            try { Reset(); }
            finally { NativeSpeeds = new ConditionalWeakTable<object, AnimatorRates>(); }
        }

        // EFT sends initial rates before assigning the hands controller. Hold the raw
        // input weakly until the actor has been registered.
        private static ConditionalWeakTable<object, AnimatorRates> NativeSpeeds =
            new ConditionalWeakTable<object, AnimatorRates>();
        private static readonly Dictionary<object, AnimatorRates> Animators = new Dictionary<object, AnimatorRates>();
        private static readonly List<object> ExpiredAnimators = new List<object>();

        private static void SyncAnimator(object animator, float reload, float draw)
        {
            if (animator == null || !NativeSpeeds.TryGetValue(animator, out var rates)) return;
            rates.Provisional = false;
            if (!Animators.ContainsKey(animator)) Animators.Add(animator, rates);
            rates.Active = true;
            rates.Apply(animator, reload, draw);
        }

        private static readonly Func<object, object> FirearmsBackingAnimatorGetter = BuildObjectGetter(typeof(FirearmsAnimator), "Animator");
        private static readonly Func<object, object> PlayerArmsAnimatorGetter = BuildObjectGetter(typeof(Player), "ArmsAnimatorCommon");

        private static Func<object, object> BuildObjectGetter(Type ownerType, string propertyName)
        {
            try
            {
                var prop = AccessTools.Property(ownerType, propertyName);
                if (prop == null) return null;
                var p = Expression.Parameter(typeof(object), "o");
                var body = Expression.Convert(Expression.Property(Expression.Convert(p, ownerType), prop), typeof(object));
                return Expression.Lambda<Func<object, object>>(body, p).Compile();
            }
            catch { return null; }
        }

        private static bool IsPlayerAnimatorMatch(Player p, object instance)
        {
            if (p == null) return false;
            if (instance is FirearmsAnimator fa)
            {
                if (ReferenceEquals(fa, p.HandsAnimator)) return true;
                if (p.HandsController is Player.FirearmController fc && ReferenceEquals(fa, fc.FirearmsAnimator)) return true;
                if (FirearmsBackingAnimatorGetter != null && PlayerArmsAnimatorGetter != null)
                {
                    object backing = FirearmsBackingAnimatorGetter(fa);
                    if (backing != null && ReferenceEquals(backing, PlayerArmsAnimatorGetter(p))) return true;
                }
                return false;
            }
            if (instance is PlayerAnimator pa)
                return ReferenceEquals(pa, p.MovementContext?.PlayerAnimator);
            return false;
        }

        private static bool IsOwnedByCommanderOrEscort(object instance)
        {
            var main = commander ?? (Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance?.MainPlayer : null);
            if (IsPlayerAnimatorMatch(main, instance)) return true;
            var members = EchelonRuntime.ActiveMembers;
            for (int i = 0; i < members.Count; i++)
            {
                var m = members[i];
                if (m != null && IsPlayerAnimatorMatch(m.Player, instance)) return true;
            }
            return false;
        }

        private static void ScaleAnimator(object __instance, ref float __0, ref float __1)
        {
            if (__instance == null || (!DemoRoleSkills.Active && !EchelonRuntime.IsSpawningEscort &&
                !Singleton<GameWorld>.Instantiated)) return;
            if (!NativeSpeeds.TryGetValue(__instance, out var rates))
            {
                bool owned = IsOwnedByCommanderOrEscort(__instance);
                if (!owned && !EchelonRuntime.IsSpawningEscort) return;
                rates = NativeSpeeds.GetOrCreateValue(__instance);
                rates.Provisional = !owned;
            }
            else if (rates.Provisional && !EchelonRuntime.IsSpawningEscort)
            {
                if (IsOwnedByCommanderOrEscort(__instance))
                {
                    rates.Provisional = false;
                }
                else
                {
                    NativeSpeeds.Remove(__instance);
                    return;
                }
            }
            rates.BaseReload = __0;
            rates.BaseDraw = __1;
            __0 *= rates.Reload;
            __1 *= rates.Draw;
        }

        private static readonly AccessTools.FieldRef<ProceduralWeaponAnimation, float> AimSpeed =
            AccessTools.FieldRefAccess<ProceduralWeaponAnimation, float>("_aimingSpeed");
        private static readonly AccessTools.FieldRef<ProceduralWeaponAnimation, float> AimSway =
            AccessTools.FieldRefAccess<ProceduralWeaponAnimation, float>("_aimSwayStrength");
        private static ProceduralWeaponAnimation aiming;
        private static float appliedSpeedScale = 1f, appliedSwayScale = 1f;
        private static float rawSpeed, rawSway;

        private static void BeforeWeaponUpdate(ProceduralWeaponAnimation __instance)
        {
            if (ReferenceEquals(__instance, aiming)) RestoreAim();
        }

        private static void AfterWeaponUpdate(ProceduralWeaponAnimation __instance)
        {
            if (commander != null && ReferenceEquals(__instance, commander.ProceduralWeaponAnimation)) SyncAim(__instance);
        }

        private static void SyncAim(ProceduralWeaponAnimation animation)
        {
            bool needSpeed = Math.Abs(commanderAimSpeedScale - 1f) > 0.0005f;
            bool needSway = Math.Abs(commanderAimSwayScale - 1f) > 0.0005f;
            if (ReferenceEquals(animation, aiming) &&
                Math.Abs(appliedSpeedScale - commanderAimSpeedScale) <= 0.0005f &&
                Math.Abs(appliedSwayScale - commanderAimSwayScale) <= 0.0005f)
                return;
            RestoreAim();
            if (animation == null || (!needSpeed && !needSway)) return;
            aiming = animation;
            appliedSpeedScale = commanderAimSpeedScale;
            appliedSwayScale = commanderAimSwayScale;
            rawSpeed = aiming.AimingSpeed;
            rawSway = aiming.AimSwayStrength;
            if (needSpeed) AimSpeed(aiming) = rawSpeed * appliedSpeedScale;
            if (needSway) AimSway(aiming) = rawSway * appliedSwayScale;
        }

        private static void RestoreAim()
        {
            if (aiming != null)
            {
                if (Math.Abs(appliedSpeedScale - 1f) > 0.0005f && Mathf.Approximately(aiming.AimingSpeed, rawSpeed * appliedSpeedScale))
                    AimSpeed(aiming) = rawSpeed;
                if (Math.Abs(appliedSwayScale - 1f) > 0.0005f && Mathf.Approximately(aiming.AimSwayStrength, rawSway * appliedSwayScale))
                    AimSway(aiming) = rawSway;
            }
            aiming = null;
            appliedSpeedScale = appliedSwayScale = 1f;
        }

        private static void BeforeBreath(BreathEffector __instance, out (float raw, float scale)? __state)
        {
            __state = null;
            if (Math.Abs(commanderBreathSwayScale - 1f) <= 0.0005f || !__instance.IsAiming || commander == null ||
                !ReferenceEquals(__instance.Physical, commander.Physical)) return;
            __state = (__instance.Intensity, commanderBreathSwayScale);
            __instance.Intensity *= commanderBreathSwayScale;
        }

        private static void AfterBreath(BreathEffector __instance, (float raw, float scale)? __state)
        {
            if (__state.HasValue && Mathf.Approximately(__instance.Intensity, __state.Value.raw * __state.Value.scale))
                __instance.Intensity = __state.Value.raw;
        }
    }
}
