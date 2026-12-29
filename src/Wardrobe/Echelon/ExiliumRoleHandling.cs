using ExiliumCombatEngine = Gfl2.Destroyer.DemoRoleSkills;
using ExiliumRef = global::Gfl2Ref;
using ExiliumCast = global::Gfl2Cast;
using Plugin = Gfl2.Destroyer.Rendering.Plugin;
using System;
using System.Collections.Generic;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.CompilerServices;
using Comfort.Common;
using EFT;
using EFT.Animations;
using EFT.HealthSystem;
using EFT.InventoryLogic;
using EFT.InventoryLogic.Operations;
using Gfl2.Destroyer;
using HarmonyLib;
using UnityEngine;

namespace Gfl2.ExiliumProgression.Client
{
    /// <summary>Raid-local modifiers applied on top of EFT's skill and equipment calculations.</summary>
    internal static class ExiliumRoleHandling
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
                harmony.Patch(AccessTools.Method(type, method), prefix: new HarmonyMethod(typeof(ExiliumRoleHandling), patch));
            }
            Prefix(typeof(MovementContext), nameof(MovementContext.ProjectMotionToSurface), nameof(ScaleMovement));
            Prefix(typeof(MovementContext), nameof(MovementContext.SetPhysicalCondition), nameof(FilterFracture));
            Prefix(typeof(Player), nameof(Player.ApplyHitDebuff), nameof(FilterHitDebuff));
            Prefix(typeof(FirearmsAnimator), nameof(FirearmsAnimator.SetSpeedParameters), nameof(ScaleAnimator));
            Prefix(typeof(PlayerAnimator), nameof(PlayerAnimator.SetSpeedParameters), nameof(ScaleAnimator));
            foreach (var method in new[] { nameof(ProceduralWeaponAnimation.UpdateWeaponVariables), nameof(ProceduralWeaponAnimation.ManualSetVariables) })
                harmony.Patch(AccessTools.Method(typeof(ProceduralWeaponAnimation), method),
                    prefix: new HarmonyMethod(typeof(ExiliumRoleHandling), nameof(BeforeWeaponUpdate)),
                    postfix: new HarmonyMethod(typeof(ExiliumRoleHandling), nameof(AfterWeaponUpdate)));
            harmony.Patch(AccessTools.Method(typeof(BreathEffector), nameof(BreathEffector.Process)),
                prefix: new HarmonyMethod(typeof(ExiliumRoleHandling), nameof(BeforeBreath)),
                finalizer: new HarmonyMethod(typeof(ExiliumRoleHandling), nameof(AfterBreath)));
            var load = AccessTools.Inner(typeof(Player.PlayerInventoryController), "LoadMagazineProcess");
            var ctor = load == null ? null : AccessTools.Constructor(load, new[]
            {
                typeof(InventoryController), typeof(Magazine), typeof(Ammo), typeof(int), typeof(bool), typeof(float)
            });
            if (ctor != null)
                harmony.Patch(ctor, prefix: new HarmonyMethod(typeof(ExiliumRoleHandling), nameof(ScaleMagazineTime)));
            else
                Plugin.Log?.LogWarning("Vanguard magazine loading bonus unavailable: missing LoadMagazineProcess constructor.");

        }

        internal static void Tick()
        {
            var members = EchelonRuntime.ActiveMembers;
            var main = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance?.MainPlayer : null;
            if (!ExiliumCombatEngine.Active || members.Count == 0 ||
                main == null || main.HealthController?.IsAlive != true)
            {
                Reset();
                return;
            }

            commander = main;
            bool hasVanguard = ExiliumCombatEngine.HasRolePassive(EchelonRole.Vanguard);
            bool hasSniper = ExiliumCombatEngine.HasRolePassive(EchelonRole.Sniper);
            bool hasMelee = ExiliumCombatEngine.HasRolePassive(EchelonRole.Melee);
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
            Track(main, ExiliumCombatEngine.RoleDrawSpeed(main));
            for (int i = 0; i < members.Count; i++)
            {
                var member = members[i];
                if (member == null || member.Player == null || !member.IsAlive || member.IsDowned) continue;
                Track(member.Player, ExiliumCombatEngine.RoleDrawSpeed(member.Player));
                int tier = ExiliumCombatEngine.MeleeChargeTier(member.Player);
                if (tier <= 0) continue;
                ExpiredCharges.Remove(member.Player);
                SetCharge(member.Player, tier);
            }
            FlushExpired();
        }

        private static void Track(Player player, float draw)
        {
            float speed = ExiliumCombatEngine.RoleMoveSpeed(player);
            if (Math.Abs(speed - 1f) > 0.0005f && player.MovementContext != null)
                MoveRates[player.MovementContext] = speed;
            if (!ExiliumCast.Is<Player.FirearmController>(player.HandsController, out var gun)) return;
            float reload = ExiliumCombatEngine.RoleReloadSpeed(player);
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

        internal static void ResetRaidCache()
        {
            Reset();
            NativeSpeedsPtr.Clear();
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
                catch (Exception ex) when (ex is ObjectDisposedException || ex is NullReferenceException)
                {
                    // A detached Unity weapon can lose its backing animator before the next tick.
                    RemoveNativeSpeed(animator);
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
            if (old == 6 || tier == 6) player.UpdateArmsCondition();
        }

        private static bool FilterHitDebuff(Player __instance, EDamageType __3)
        {
            if (!Charges.ContainsKey(__instance) || !DamageHelper.IsWeaponInduced(__3)) return true;
            // Preserve the awareness event. Skip only weapon stagger, stamina burn and forced sprint cancel.
            if (DamageHelper.IsEnemyDamage(__3)) __instance.IncreaseAwareness(20f);
            return false;
        }

        // Re-evaluate the real health state on both edges of the charge. No injury is healed.
        private static void FilterFracture(MovementContext __instance, EPhysicalCondition __0, ref bool __1)
        {
            var player = __instance?._player;
            if (!__1 || player == null || !Charges.TryGetValue(player, out int tier) || tier < 5) return;
            EBodyPart part;
            switch (__0)
            {
                case EPhysicalCondition.LeftLegDamaged: part = EBodyPart.LeftLeg; break;
                case EPhysicalCondition.RightLegDamaged: part = EBodyPart.RightLeg; break;
                case EPhysicalCondition.LeftArmDamaged when tier == 6: part = EBodyPart.LeftArm; break;
                case EPhysicalCondition.RightArmDamaged when tier == 6: part = EBodyPart.RightArm; break;
                default: return;
            }
            var health = player.HealthController;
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
                if (ExiliumRef.Same(next, entry)) return;
                if (entry != null && ExiliumRef.Same(entry.Delta, scaled)) entry.Delta = original;
                entry = null;
                original = scaled = null;
                if (next?.Delta == null) return;
                var native = next.Delta;
                original = native;
                entry = next;
                entry.Delta = scaled = new Compute<float>((Func<float>)(() => native.Value * currentScale));
            }
        }

        private static readonly Drain AimDrain = new Drain(Physical.EConsumptionType.Aim);
        private static readonly Drain BreathDrain = new Drain(Physical.EConsumptionType.HoldBreath);
        private static readonly Drain SprintDrain = new Drain(Physical.EConsumptionType.Sprint);

        // BaseLoadTime already includes MagDrills and magazine modifiers here. It is a duration.
        private static void ScaleMagazineTime(InventoryController __0, ref float __5)
        {
            if (commander != null && Math.Abs(commanderMagTimeScale - 1f) > 0.0005f &&
                ExiliumRef.Same(__0, commander.InventoryController))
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
                // During teardown the IL2CPP controller may still exist after its Unity
                // Animator is gone. The trampoline logs before our caller can catch it.
                if (animator is Il2CppInterop.Runtime.InteropTypes.IIl2CppObjectBase owner && owner.WasCollected) return;
                if (!HasSpeedTarget(animator))
                {
                    // Retry a newly equipped weapon on the next tick. An expired one
                    // must not retain its multiplier if the native pointer is reused.
                    if (!Active) RemoveNativeSpeed(animator);
                    return;
                }
                Reload = reload;
                Draw = draw;
                // Both paths run the same prefix again with the original parameters.
                if (ExiliumCast.Is<FirearmsAnimator>(animator, out var gun)) gun.SetSpeedParameters(BaseReload, BaseDraw);
                else if (ExiliumCast.Is<PlayerAnimator>(animator, out var body)) body.SetSpeedParameters(BaseReload, BaseDraw);
            }

            private static bool HasSpeedTarget(object animator)
            {
                object target;
                if (ExiliumCast.Is<FirearmsAnimator>(animator, out var gun)) target = gun.Animator;
                else if (ExiliumCast.Is<PlayerAnimator>(animator, out var body)) target = body.Animator;
                else return false;
                if (target == null || target is Il2CppInterop.Runtime.InteropTypes.IIl2CppObjectBase proxy && proxy.WasCollected)
                    return false;
                // FastAnimatorProcessor implements IAnimator without a Unity Animator.
                return !ExiliumCast.Is<AnimationSystem.UnityAnimatorWrapper>(target, out var unity) ||
                    EchelonRaidManager.IsLiveObject(unity._animator);
            }
        }

        // EFT initializes these two animators before assigning HandsController. Retain the raw
        // inputs weakly so that an asynchronously loaded growth profile can apply them later.
        private static readonly Dictionary<IntPtr, AnimatorRates> NativeSpeedsPtr =
            new Dictionary<IntPtr, AnimatorRates>(64);
        private static bool TryGetNativeSpeed(object animator, out AnimatorRates rates)
        {
            if (animator is Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase ib)
                return NativeSpeedsPtr.TryGetValue(ib.Pointer, out rates);
            rates = null;
            return false;
        }
        private static AnimatorRates GetOrCreateNativeSpeed(object animator)
        {
            if (!(animator is Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase ib)) return new AnimatorRates();
            IntPtr key = ib.Pointer;
            if (!NativeSpeedsPtr.TryGetValue(key, out var r))
            {
                if (NativeSpeedsPtr.Count > 512)
                {
                    var keep = new HashSet<IntPtr>();
                    foreach (var activeAnim in Animators.Keys)
                        if (activeAnim is Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase aib)
                            keep.Add(aib.Pointer);
                    var prune = new List<IntPtr>(NativeSpeedsPtr.Count);
                    foreach (var k in NativeSpeedsPtr.Keys)
                        if (!keep.Contains(k)) prune.Add(k);
                    for (int i = 0; i < prune.Count; i++) NativeSpeedsPtr.Remove(prune[i]);
                }
                r = new AnimatorRates();
                NativeSpeedsPtr[key] = r;
            }
            return r;
        }
        private static void RemoveNativeSpeed(object animator)
        {
            if (animator is Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase ib)
                NativeSpeedsPtr.Remove(ib.Pointer);
        }
        private static readonly Dictionary<object, AnimatorRates> Animators = new Dictionary<object, AnimatorRates>();
        private static readonly List<object> ExpiredAnimators = new List<object>();

        private static void SyncAnimator(object animator, float reload, float draw)
        {
            if (animator == null || !TryGetNativeSpeed(animator, out var rates)) return;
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
            if (ExiliumCast.Is<FirearmsAnimator>(instance, out var fa))
            {
                if (ExiliumRef.Same(fa, p.HandsAnimator)) return true;
                if (ExiliumCast.Is<Player.FirearmController>(p.HandsController, out var fc) && ExiliumRef.Same(fa, fc.FirearmsAnimator)) return true;
                if (FirearmsBackingAnimatorGetter != null && PlayerArmsAnimatorGetter != null)
                {
                    object backing = FirearmsBackingAnimatorGetter(fa);
                    if (backing != null && ExiliumRef.Same(backing, PlayerArmsAnimatorGetter(p))) return true;
                }
                return false;
            }
            if (ExiliumCast.Is<PlayerAnimator>(instance, out var pa))
                return ExiliumRef.Same(pa, p.MovementContext?.PlayerAnimator);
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
            // Remember native speeds during spawn. Before a squad is active no multipliers are applied.
            if (__instance == null || (!ExiliumCombatEngine.Active && !EchelonRuntime.IsSpawningEscort &&
                !Singleton<GameWorld>.Instantiated)) return;
            if (!TryGetNativeSpeed(__instance, out var rates))
            {
                bool owned = IsOwnedByCommanderOrEscort(__instance);
                if (!owned && !EchelonRuntime.IsSpawningEscort) return;
                rates = GetOrCreateNativeSpeed(__instance);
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
                    RemoveNativeSpeed(__instance);
                    return;
                }
            }
            rates.BaseReload = __0;
            rates.BaseDraw = __1;
            __0 *= rates.Reload;
            __1 *= rates.Draw;
        }

        private static ProceduralWeaponAnimation aiming;
        private static float appliedSpeedScale = 1f, appliedSwayScale = 1f;
        private static float rawSpeed, rawSway;

        private static void BeforeWeaponUpdate(ProceduralWeaponAnimation __instance)
        {
            if (ExiliumRef.Same(__instance, aiming)) RestoreAim();
        }

        private static void AfterWeaponUpdate(ProceduralWeaponAnimation __instance)
        {
            if (commander != null && ExiliumRef.Same(__instance, commander.ProceduralWeaponAnimation)) SyncAim(__instance);
        }

        private static void SyncAim(ProceduralWeaponAnimation animation)
        {
            bool needSpeed = Math.Abs(commanderAimSpeedScale - 1f) > 0.0005f;
            bool needSway = Math.Abs(commanderAimSwayScale - 1f) > 0.0005f;
            if (ExiliumRef.Same(animation, aiming) &&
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
            if (needSpeed) aiming._aimingSpeed = rawSpeed * appliedSpeedScale;
            if (needSway) aiming._aimSwayStrength = rawSway * appliedSwayScale;
        }

        private static void RestoreAim()
        {
            if (aiming != null)
            {
                if (Math.Abs(appliedSpeedScale - 1f) > 0.0005f && Mathf.Approximately(aiming.AimingSpeed, rawSpeed * appliedSpeedScale))
                    aiming._aimingSpeed = rawSpeed;
                if (Math.Abs(appliedSwayScale - 1f) > 0.0005f && Mathf.Approximately(aiming.AimSwayStrength, rawSway * appliedSwayScale))
                    aiming._aimSwayStrength = rawSway;
            }
            aiming = null;
            appliedSpeedScale = appliedSwayScale = 1f;
        }

        private static void BeforeBreath(BreathEffector __instance, out (float raw, float scale)? __state)
        {
            __state = null;
            if (Math.Abs(commanderBreathSwayScale - 1f) <= 0.0005f || !__instance.IsAiming || commander == null ||
                !ExiliumRef.Same(__instance.Physical, commander.Physical)) return;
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
