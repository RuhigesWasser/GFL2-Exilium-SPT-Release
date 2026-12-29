using System;
using System.Collections.Generic;
using EFT;
using HarmonyLib;
using UnityEngine;

namespace Gfl2.Destroyer
{
    // Exilium owns raid charges and command windows. Only per-actor effects live here.
    // The optional adapter supplies these delegates so the wardrobe has no SAIN reference.
    public static class EchelonSkillEffects
    {
        public static Func<BotOwner, bool?> SainSuppressed;
        public static Func<BotOwner, Player, bool> SainAddSuppression;
        public static Func<BotOwner, float, Action> SainForceSuppression;

        private sealed class Actor
        {
            internal EchelonMemberState Member;
            internal bool Vanguard, Hidden, FirstShot, HeadPriority, MeleeBurst;
            internal BurstSettings Burst;
            internal Action RestoreSuppression;
            internal float LastTick;
        }

        // EFT shares preset categories across bots, even after BotSettingsComponents.Copy().
        // Save the actual per-bot references, swap only private copies and put them back on exit.
        private sealed class BurstSettings
        {
            internal readonly BotSettingsComponents File;
            private readonly BotCoreSettings core;
            private readonly BotGlobalLookData look;
            private readonly BotGlobalAimingSettings aiming;
            private readonly BotGlobalShootData shoot;
            private readonly List<(BotAimingData Data, BotGlobalAimingSettings Prev)> aimingSwaps;

            internal BurstSettings(BotOwner bot, BotSettingsComponents file)
            {
                File = file;
                core = file.Core;
                look = file.Look;
                aiming = file.Aiming;
                shoot = file.Shoot;
                var c = EchelonRuntime.CopyCategory(core);
                var l = EchelonRuntime.CopyCategory(look);
                var a = EchelonRuntime.CopyCategory(aiming);
                var s = EchelonRuntime.CopyCategory(shoot);
                c.AccuratySpeed = 0.02f;
                c.ScatteringPerMeter = c.ScatteringClosePerMeter = 0.007f;
                l.BASE_RUNTIME_EFFECT_K = 0.015f;
                a.BOTTOM_COEF = a.FIRST_CONTACT_ADD_SEC = 0f;
                s.RECOIL_PER_METER *= 0.2f;
                s.MAX_RECOIL_PER_METER *= 0.2f;
                s.WAIT_NEXT_SINGLE_SHOT /= 1.9f;
                s.BASE_AUTOMATIC_TIME *= 1.9f;
                file.Core = c;
                file.Look = l;
                file.Aiming = a;
                file.Shoot = s;
                // In IL2CPP, BotAimingData.get_AimingSettings shares its native ICF body with 25 unrelated getters
                // and is inlined by EFT callers, so swap AimingSettings directly on the bot's live BotAimingData instances.
                var mgr = bot?.AimingManager;
                if (mgr != null)
                {
                    aimingSwaps = new List<(BotAimingData, BotGlobalAimingSettings)>(4);
                    void SwapOne(IBotAiming iface)
                    {
                        var bad = iface?.TryCast<BotAimingData>();
                        if (bad == null) return;
                        for (int i = 0; i < aimingSwaps.Count; i++)
                            if (Gfl2Ref.Same(aimingSwaps[i].Data, bad)) return;
                        aimingSwaps.Add((bad, bad.AimingSettings));
                        bad.AimingSettings = a;
                    }
                    SwapOne(mgr.CurrentAiming);
                    var dict = mgr._aimingTypes;
                    if (dict != null)
                    {
                        var en = dict.Values.GetEnumerator();
                        while (en.MoveNext()) SwapOne(en.Current);
                    }
                }
            }

            internal void Restore()
            {
                File.Core = core;
                File.Look = look;
                File.Aiming = aiming;
                File.Shoot = shoot;
                if (aimingSwaps != null)
                {
                    for (int i = 0; i < aimingSwaps.Count; i++)
                    {
                        var (data, prev) = aimingSwaps[i];
                        if (data != null) data.AimingSettings = prev;
                    }
                    aimingSwaps.Clear();
                }
            }
        }

        private sealed class Pressure
        {
            internal float LightUntil, HeavyUntil, FearUntil;
            internal int Level;
            internal bool Native;
            internal Action Restore;

            internal int LevelAt(float now) =>
                FearUntil > now ? 3 : HeavyUntil > now ? 2 : LightUntil > now ? 1 : 0;

            internal void SetLevel(BotOwner bot, int level)
            {
                if (Level == level) return;
                Restore?.Invoke();
                Restore = null;
                Native = false;
                Level = level;
                if (level == 0 || bot == null) return;
                bool sainManaged = SainSuppressed?.Invoke(bot) != null;
                if (sainManaged)
                {
                    // Under SAIN, light suppression (level 1) is applied through SainAddSuppression;
                    // keep Targets[bot].LightUntil solely for consistent IsSuppressed() checks
                    // without injecting native EFT BotSettingsInGameModif / BlockFor.
                    if (level == 1) return;
                    if (SainForceSuppression != null)
                    {
                        // Respect SAIN Boss/Doll suppression immunity: if SainForceSuppression declines
                        // (returns null), do NOT fall back to native EFT modifiers on a SAIN bot.
                        Restore = SainForceSuppression.Invoke(bot, level == 3 ? 30f : 16f);
                        return;
                    }
                }

                var settings = bot.Settings?.Current;
                if (settings == null) return;
                float scatter = level == 3 ? 3f : level == 2 ? 2f : 1.35f;
                var mod = new BotSettingsInGameModif
                {
                    ScatteringCoef = scatter,
                    PriorityScatteringCoef = scatter,
                    AccuratySpeedCoef = scatter,
                    VisibleDistCoef = level == 3 ? 0.33f : 1f,
                    WaitInCoverCoef = level > 1 ? 2f : 1.25f
                };
                settings.Apply(mod, -1f);
                Native = true;
                Restore = () => settings.Dismiss(mod);
            }
        }

        private static readonly Dictionary<BotOwner, Actor> Actors = new Dictionary<BotOwner, Actor>();
        private static readonly Dictionary<BotOwner, Pressure> Targets = new Dictionary<BotOwner, Pressure>();
        private static readonly List<BotOwner> Expired = new List<BotOwner>();
        private static int activeBurstCount;
        private static bool reportingHit;

        public static void Tick(EchelonMemberState member, int roleTier, bool vanguardBurst, bool sniperHidden, bool meleeBurst)
        {
            var bot = member?.BotOwner;
            if (bot == null) return;
            var role = EchelonRuntime.RoleOf(member);
            if (roleTier < 1 || !member.IsAlive || member.IsDowned ||
                (role != EchelonRole.Vanguard && role != EchelonRole.Sniper && role != EchelonRole.Melee))
            {
                RemoveActor(bot);
                return;
            }
            if (!Actors.TryGetValue(bot, out var state))
                Actors[bot] = state = new Actor { Member = member };
            state.LastTick = Time.time;
            state.Vanguard = role == EchelonRole.Vanguard;
            bool deployed = role == EchelonRole.Sniper && EchelonRuntime.IsOverwatchActive(member);
            state.HeadPriority = deployed && roleTier >= 6;
            bool hidden = deployed && sniperHidden;
            if (hidden != state.Hidden) state.FirstShot = hidden;
            state.Hidden = hidden;

            bool burst = state.Vanguard && roleTier >= 6 && vanguardBurst;
            bool melee = role == EchelonRole.Melee && roleTier >= 6 && meleeBurst;
            if (burst == (state.Burst != null) && melee == state.MeleeBurst) return;
            if (state.Burst != null)
            {
                state.Burst.Restore();
                state.Burst = null;
                activeBurstCount = Math.Max(0, activeBurstCount - 1);
            }
            state.MeleeBurst = melee;
            state.RestoreSuppression?.Invoke();
            state.RestoreSuppression = null;
            member.LastHeadRollAt = -99f;
            if (burst)
            {
                var file = EchelonRuntime.EnsurePrivateBotFileSettings(bot);
                if (file?.Core != null && file.Look != null && file.Aiming != null && file.Shoot != null)
                {
                    state.Burst = new BurstSettings(bot, file);
                    activeBurstCount++;
                }
            }
            if (state.Burst != null || melee)
                state.RestoreSuppression = SainForceSuppression?.Invoke(bot, 0f);
        }

        private static void RemoveActor(BotOwner bot)
        {
            if (!Actors.TryGetValue(bot, out var actor)) return;
            Actors.Remove(bot);
            if (actor.Burst != null)
            {
                actor.Burst.Restore();
                actor.Burst = null;
                activeBurstCount = Math.Max(0, activeBurstCount - 1);
            }
            actor.RestoreSuppression?.Invoke();
        }

        public static void Advance()
        {
            float now = Time.time;
            Expired.Clear();
            foreach (var pair in Actors)
                if (pair.Key == null || now - pair.Value.LastTick > 0.5f ||
                    pair.Value.Member.IsDowned || !pair.Value.Member.IsAlive)
                    Expired.Add(pair.Key);
            foreach (var bot in Expired) RemoveActor(bot);
            Expired.Clear();
            foreach (var pair in Targets)
            {
                int level = pair.Key == null || pair.Key.GetPlayer?.HealthController?.IsAlive != true
                    ? 0 : pair.Value.LevelAt(now);
                pair.Value.SetLevel(pair.Key, level);
                if (level == 0) Expired.Add(pair.Key);
            }
            foreach (var bot in Expired) Targets.Remove(bot);
            Expired.Clear();
        }

        public static void Reset()
        {
            foreach (var actor in Actors.Values)
            {
                actor.Burst?.Restore();
                actor.RestoreSuppression?.Invoke();
            }
            foreach (var effect in Targets.Values) effect.Restore?.Invoke();
            Actors.Clear();
            Targets.Clear();
            Expired.Clear();
            activeBurstCount = 0;
        }

        public static bool IsVanguardBurst(BotOwner bot) =>
            activeBurstCount > 0 && bot != null && Actors.TryGetValue(bot, out var actor) && actor.Burst != null;

        public static bool IsBurstFile(BotSettingsComponents file)
        {
            if (activeBurstCount <= 0 || file == null) return false;
            foreach (var actor in Actors.Values)
                if (actor.Burst != null && Gfl2Ref.Same(actor.Burst.File, file)) return true;
            return false;
        }

        public static bool IsImmune(BotOwner bot) =>
            bot != null && Actors.TryGetValue(bot, out var actor) && (actor.Burst != null || actor.MeleeBurst);

        public static bool IsVanguard(BotOwner bot) =>
            bot != null && Actors.TryGetValue(bot, out var actor) && actor.Vanguard;

        public static bool PrioritizeHead(BotOwner bot) =>
            bot != null && Actors.TryGetValue(bot, out var actor) && actor.HeadPriority;

        public static bool IsFeared(BotOwner bot) =>
            bot != null && Targets.TryGetValue(bot, out var p) && p.FearUntil > Time.time;

        public static bool IsSuppressed(Player target)
        {
            var bot = target?.AIData?.BotOwner;
            if (bot == null || IsImmune(bot)) return false;
            if (Targets.TryGetValue(bot, out var p) && p.LevelAt(Time.time) > 0) return true;
            return SainSuppressed?.Invoke(bot) ?? (bot.Memory?.IsUnderFire == true);
        }

        public static void Suppress(Player target, Player attacker, float seconds, bool fear)
        {
            var bot = target?.AIData?.BotOwner;
            if (bot == null || attacker == null || !(seconds > 0f) || target.HealthController?.IsAlive != true ||
                EchelonRuntime.IsForbiddenNeutralTarget(target)) return;
            var source = attacker.AIData?.BotOwner;
            bool light = !fear && (IsVanguard(source) || (EchelonRuntime.TryGetMemberByBot(source, out var member) &&
                EchelonRuntime.RoleOf(member) == EchelonRole.Vanguard));
            if (light && SainSuppressed?.Invoke(bot) != null)
            {
                SainAddSuppression?.Invoke(bot, attacker);
                float now = Time.time;
                if (!Targets.TryGetValue(bot, out var lp)) Targets[bot] = lp = new Pressure();
                lp.LightUntil = Mathf.Max(lp.LightUntil, now + seconds);
                int level = lp.LevelAt(now);
                if (level != lp.Level) lp.SetLevel(bot, level);
                return;
            }
            ApplyPressure(bot, attacker, seconds, fear, light, false);
        }

        private static void ApplyPressure(BotOwner bot, Player attacker, float seconds, bool fear, bool light, bool nearMiss)
        {
            float now = Time.time;
            if (!Targets.TryGetValue(bot, out var p)) Targets[bot] = p = new Pressure();
            if (fear) p.FearUntil = Mathf.Max(p.FearUntil, now + seconds);
            else if (light) p.LightUntil = Mathf.Max(p.LightUntil, now + seconds);
            else p.HeavyUntil = Mathf.Max(p.HeavyUntil, now + seconds);
            int level = p.LevelAt(now);
            if (level == p.Level) return;
            p.SetLevel(bot, level);
            if (!p.Native) return;

            // Don't feed a scripted hit back into the native bullet-near hook.
            if (!nearMiss)
            {
                reportingHit = true;
                try { bot.Memory?.SetUnderFire(attacker); }
                finally { reportingHit = false; }
            }
            bot.ShootData?.EndShoot();
            bot.ShootData?.BlockFor(light ? 0.15f : fear ? 1.2f : 0.6f);
            if (light) return;
            bot.DangerPointsData?.AddPointOfDanger(new PlaceForCheck(attacker.Position, PlaceForCheckType.danger), true);
            if (!fear || bot.Covers == null) return;
            var away = bot.Position - attacker.Position;
            away.y = 0f;
            var cover = bot.Covers.GetFreeClosePoint(bot.Position + away.normalized * 10f, 25f, false);
            if (cover != null && (cover.Position - attacker.Position).sqrMagnitude > away.sqrMagnitude)
                bot.GoToPoint(cover);
        }

        private static void NearMiss(BotMemory __instance, IPlayer __0)
        {
            var owner = __instance?._owner;
            if (reportingHit || Actors.Count == 0 || !Gfl2Cast.Is<Player>(__0, out var attacker) ||
                !IsVanguard(attacker.AIData?.BotOwner) || owner?.GetPlayer == null ||
                EchelonRuntime.IsForbiddenNeutralTarget(owner.GetPlayer) ||
                attacker.AIData.BotOwner.BotsGroup?.IsEnemy(owner.GetPlayer) != true ||
                SainSuppressed?.Invoke(owner) != null) return;
            ApplyPressure(owner, attacker, 1.5f, false, true, true);
        }

        // Both vanilla and SAIN ultimately check VisibleDist + GetAdditionalSensorDistance.
        private static bool IsHidden(EnemyInfo enemy)
        {
            if (Actors.Count == 0) return false;
            var target = enemy?.Person?.AIData?.BotOwner;
            return target != null && Actors.TryGetValue(target, out var actor) && actor.Hidden;
        }

        [HarmonyPriority(Priority.Last)]
        private static void SensorDistance(EnemyInfo __instance, ref float __result)
        {
            if (IsHidden(__instance) && __instance.Owner?.LookSensor != null)
                __result -= (__instance.Owner.LookSensor.VisibleDist + __result) * 0.25f;
        }

        private static void VisionSpeed(EnemyInfo __instance, ref float __result)
        {
            if (IsHidden(__instance)) __result *= 0.75f;
        }

        private static void AimTime(BotAimingData __instance, ref float __result)
        {
            var owner = __instance?._owner;
            if (owner != null && Actors.TryGetValue(owner, out var actor) && actor.FirstShot)
                __result *= 0.8f;
            __result = EchelonRuntime.OpeningAimDuration(__instance, __result);
        }

        private static void Shot(ShootData __instance)
        {
            var owner = __instance?._owner;
            if (owner == null) return;
            if (Actors.TryGetValue(owner, out var actor)) actor.FirstShot = false;
            if (Targets.TryGetValue(owner, out var p) && p.Native && p.FearUntil > Time.time)
                owner.ShootData?.BlockFor(Mathf.Min(0.65f, p.FearUntil - Time.time));
        }

        private static bool AllowAimPunch(BotAimingData __instance) => !IsImmune(__instance?._owner);

        private static void VisibleHead(EnemyInfo __instance, ref Vector3 __result)
        {
            if (PrioritizeHead(__instance.Owner) && EchelonRuntime.TryVisibleHead(__instance, out var point))
                __result = point;
        }

        private static void BeforeScatter(BotScatteringData __instance, out float __state) =>
            __state = __instance != null ? __instance._curScatering : 0f;

        private static void AfterScatter(BotScatteringData __instance, float __state)
        {
            if (__instance == null) return;
            var owner = __instance._owner;
            if (IsVanguard(owner) && owner.WeaponManager?.IsNowAutomatic == true && __instance._curScatering > __state)
                __instance._curScatering = __state + (__instance._curScatering - __state) * 0.8f;
        }

        public static void Install(Harmony harmony)
        {
            void Hook(Type type, string name, string postfix = null, string prefix = null, int priority = -1)
            {
                try
                {
                    var method = AccessTools.Method(type, name);
                    var pre = prefix == null ? null : new HarmonyMethod(typeof(EchelonSkillEffects), prefix);
                    var post = postfix == null ? null : new HarmonyMethod(typeof(EchelonSkillEffects), postfix);
                    if (priority >= 0)
                    {
                        if (pre != null) pre.priority = priority;
                        if (post != null) post.priority = priority;
                    }
                    harmony.Patch(method, prefix: pre, postfix: post);
                }
                catch (Exception ex)
                {
                    Rendering.Plugin.Log?.LogWarning($"[Echelon] {type.Name}.{name} unavailable: {ex.GetBaseException().Message}");
                }
            }
            Hook(typeof(EnemyInfo), "GetAdditionalSensorDistance", nameof(SensorDistance), priority: Priority.Last);
            Hook(typeof(EnemyInfo), "GetVisibilityChangeSpeedK", nameof(VisionSpeed));
            Hook(typeof(EnemyInfo), "GetVisiblePartToShoot", nameof(VisibleHead));
            Hook(typeof(EnemyInfo), "GetPartToShoot", nameof(VisibleHead));
            Hook(typeof(BotAimingData), "CalcTimeShoot", nameof(AimTime));
            Hook(typeof(BotAimingData), "GetHit", prefix: nameof(AllowAimPunch));
            Hook(typeof(ShootData), "ShootDoneWeapon", nameof(Shot));
            Hook(typeof(BotScatteringData), "ShootDone", nameof(AfterScatter), nameof(BeforeScatter));
            Hook(typeof(BotMemory), "SetUnderFire", nameof(NearMiss));
        }
    }
}
