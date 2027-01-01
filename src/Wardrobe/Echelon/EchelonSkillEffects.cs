using System;
using System.Collections.Generic;
using EFT;
using HarmonyLib;
using UnityEngine;

namespace Gfl2.Destroyer
{
    // The optional adapter supplies these delegates so the wardrobe has no SAIN reference.
    public static class EchelonSkillEffects
    {
        public static Func<BotOwner, bool?> SainSuppressed;
        public static Func<BotOwner, Player, bool> SainAddSuppression;
        public static Func<BotOwner, float, Action> SainForceSuppression;

        private sealed class Actor
        {
            internal EchelonMemberState Member;
            internal bool Vanguard, Hidden, FirstShot;
            internal float LastTick;
        }

        private sealed class Pressure
        {
            internal float LightUntil, HeavyUntil;
            internal int Level;
            internal bool Native;
            internal Action Restore;

            internal int LevelAt(float now) =>
                HeavyUntil > now ? 2 : LightUntil > now ? 1 : 0;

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
                        Restore = SainForceSuppression.Invoke(bot, 16f);
                        return;
                    }
                }

                var settings = bot.Settings?.Current;
                if (settings == null) return;
                float scatter = level == 2 ? 2f : 1.35f;
                var mod = new BotSettingsInGameModif
                {
                    ScatteringCoef = scatter,
                    PriorityScatteringCoef = scatter,
                    AccuratySpeedCoef = scatter,
                    VisibleDistCoef = 1f,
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
        private static bool reportingHit;

        internal static void Tick(EchelonMemberState member, bool sniperHidden)
        {
            var bot = member?.BotOwner;
            if (bot == null) return;
            var role = EchelonRuntime.RoleOf(member);
            if (!member.IsAlive || member.IsDowned ||
                (role != EchelonRole.Vanguard && role != EchelonRole.Sniper))
            {
                Actors.Remove(bot);
                return;
            }
            if (!Actors.TryGetValue(bot, out var state))
                Actors[bot] = state = new Actor { Member = member };
            state.LastTick = Time.time;
            state.Vanguard = role == EchelonRole.Vanguard;
            bool deployed = role == EchelonRole.Sniper && EchelonRuntime.IsOverwatchActive(member);
            bool hidden = deployed && sniperHidden;
            if (hidden != state.Hidden) state.FirstShot = hidden;
            state.Hidden = hidden;

        }

        internal static void Forget(EchelonMemberState member)
        {
            var bot = member?.BotOwner;
            if (!ReferenceEquals(bot, null)) Actors.Remove(bot);
        }

        public static void Advance()
        {
            float now = Time.time;
            Expired.Clear();
            foreach (var pair in Actors)
                if (pair.Key == null || now - pair.Value.LastTick > 0.5f ||
                    pair.Value.Member.IsDowned || !pair.Value.Member.IsAlive)
                    Expired.Add(pair.Key);
            foreach (var bot in Expired) Actors.Remove(bot);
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
            foreach (var effect in Targets.Values) effect.Restore?.Invoke();
            Actors.Clear();
            Targets.Clear();
            Expired.Clear();
        }

        public static bool IsVanguard(BotOwner bot) =>
            bot != null && Actors.TryGetValue(bot, out var actor) && actor.Vanguard;

        public static bool IsSuppressed(Player target)
        {
            var bot = target?.AIData?.BotOwner;
            if (bot == null) return false;
            if (Targets.TryGetValue(bot, out var p) && p.LevelAt(Time.time) > 0) return true;
            return SainSuppressed?.Invoke(bot) ?? (bot.Memory?.IsUnderFire == true);
        }

        public static void Suppress(Player target, Player attacker, float seconds)
        {
            var bot = target?.AIData?.BotOwner;
            if (bot == null || attacker == null || !(seconds > 0f) || target.HealthController?.IsAlive != true ||
                EchelonRuntime.IsForbiddenNeutralTarget(target)) return;
            var source = attacker.AIData?.BotOwner;
            bool light = IsVanguard(source) || (EchelonRuntime.TryGetMemberByBot(source, out var member) &&
                EchelonRuntime.RoleOf(member) == EchelonRole.Vanguard);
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
            ApplyPressure(bot, attacker, seconds, light, false);
        }

        private static void ApplyPressure(BotOwner bot, Player attacker, float seconds, bool light, bool nearMiss)
        {
            float now = Time.time;
            if (!Targets.TryGetValue(bot, out var p)) Targets[bot] = p = new Pressure();
            if (light) p.LightUntil = Mathf.Max(p.LightUntil, now + seconds);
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
            bot.ShootData?.BlockFor(light ? 0.15f : 0.6f);
            if (light) return;
            bot.DangerPointsData?.AddPointOfDanger(new PlaceForCheck(attacker.Position, PlaceForCheckType.danger), true);
        }

        private static void NearMiss(BotOwner ____owner, IPlayer __0)
        {
            if (reportingHit || Actors.Count == 0 || !(__0 is Player attacker) ||
                !IsVanguard(attacker.AIData?.BotOwner) || ____owner?.GetPlayer == null ||
                EchelonRuntime.IsForbiddenNeutralTarget(____owner.GetPlayer) ||
                attacker.AIData.BotOwner.BotsGroup?.IsEnemy(____owner.GetPlayer) != true ||
                SainSuppressed?.Invoke(____owner) != null) return;
            ApplyPressure(____owner, attacker, 1.5f, true, true);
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

        private static void AimTime(BotAimingData __instance, BotOwner ____owner, ref float __result)
        {
            if (____owner != null && Actors.TryGetValue(____owner, out var actor) && actor.FirstShot)
                __result *= 0.8f;
            __result = EchelonRuntime.OpeningAimDuration416(__instance, __result);
        }

        private static void Shot(BotOwner ____owner)
        {
            if (____owner == null) return;
            if (Actors.TryGetValue(____owner, out var actor)) actor.FirstShot = false;
        }

        private static void BeforeScatter(float ____curScatering, out float __state) => __state = ____curScatering;

        private static void AfterScatter(BotOwner ____owner, ref float ____curScatering, float __state)
        {
            if (IsVanguard(____owner) && ____owner.WeaponManager?.IsNowAutomatic == true && ____curScatering > __state)
                ____curScatering = __state + (____curScatering - __state) * 0.8f;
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
            Hook(typeof(BotAimingData), "CalcTimeShoot", nameof(AimTime));
            Hook(typeof(ShootData), "ShootDoneWeapon", nameof(Shot));
            Hook(typeof(BotScatteringData), "ShootDone", nameof(AfterScatter), nameof(BeforeScatter));
            Hook(typeof(BotMemory), "SetUnderFire", nameof(NearMiss));
        }
    }
}
