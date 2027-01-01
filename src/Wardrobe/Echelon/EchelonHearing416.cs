using System;
using System.Linq.Expressions;
using System.Reflection;
using EFT;
using HarmonyLib;
using UnityEngine;

namespace Gfl2.Destroyer
{
    public static partial class EchelonRuntime
    {
        private static volatile int hearingThread416;
        private static bool shotObserver416;
        private static Harmony observerHarmony416;
        private static Action<string> observerInfo416;
        private static Action<string> observerWarn416;
        internal static void InstallObservers416(Harmony owner, Action<string> info = null, Action<string> warn = null)
        {
            if (owner == null || hearingThread416 != 0) return;
            hearingThread416 = Environment.CurrentManagedThreadId;
            observerHarmony416 = owner;
            observerInfo416 = info ?? (msg => Rendering.Plugin.Log?.LogInfo(msg));
            observerWarn416 = warn ?? (msg => Rendering.Plugin.Log?.LogWarning(msg));
            bool Patch(Type type, string name, string after, Type[] args, string before = null)
            {
                try
                {
                    var target = AccessTools.DeclaredMethod(type, name, args);
                    if (target == null) throw new MissingMethodException(name);
                    owner.Patch(target, prefix: before == null ? null : new HarmonyMethod(typeof(EchelonRuntime), before),
                        postfix: new HarmonyMethod(typeof(EchelonRuntime), after));
                    return true;
                }
                catch (Exception ex)
                {
                    observerWarn416?.Invoke($"[Echelon/416] {name} unavailable: {ex.GetBaseException().Message}");
                    return false;
                }
            }
            if (Patch(typeof(BotHearingSensor), "SoundHeared", nameof(Heard416),
                new[] { typeof(IPlayer), typeof(Vector3), typeof(float), typeof(bool), typeof(AISoundType) }))
                Patch(typeof(BotHearingSensor), "OnSoundPlayedInner", nameof(AfterNearSound416),
                    new[] { typeof(IPlayer), typeof(Vector3), typeof(float), typeof(AISoundType) }, nameof(BeforeNearSound416));
            Patch(typeof(Player), "OnPhraseTold", nameof(Spoken416),
                new[] { typeof(EPhraseTrigger), typeof(TaggedClip), typeof(TagBank), typeof(BaseSpeaker) });
            shotObserver416 = Patch(typeof(EFT.Ballistics.BallisticsCalculator), "Shoot", nameof(Shot416),
                new[] { typeof(EFT.Ballistics.Shot) });
            if (shotObserver416) Patch(typeof(Player), "ApplyShot", nameof(Impact416),
                new[] { typeof(EFT.Ballistics.DamageInfo), typeof(EBodyPart), typeof(EBodyPartColliderType),
                    typeof(EArmorPlateCollider), typeof(EFT.Ballistics.ShotId) }, nameof(BeforeImpact416));
            InstallSainReads416(owner);
        }

        internal static void EnsureSainReads416()
        {
            var owner = observerHarmony416;
            if (sainReads || owner == null) return;
            if (hearingThread416 != 0 && hearingThread416 != Environment.CurrentManagedThreadId) return;
            InstallSainReads416(owner);
        }

        internal static void ResetObservers416()
        {
            hearingThread416 = 0;
            shotObserver416 = false;
            pendingNearSensor416 = null;
            observerHarmony416 = null;
            observerInfo416 = null;
            observerWarn416 = null;
            ResetSainReads416();
        }

        private static bool CanListen416(EchelonMemberState m, BotOwner bot) =>
            m != null && bot != null && m.IsAlive && !m.IsDowned && !m.HoldFire && !m.ReturnFire &&
            !m.IsBagOpenByCommander && !m.HasUrgentRescueTask && m.Commander != null &&
            m.CombatOrder == EchelonCombatOrderType.None && m.TacticalAction == EchelonTacticalActionType.None &&
            m.MeleeChargeUntil <= Time.time && m.MedicRequestedUntil <= Time.time &&
            m.UrgentRegroupUntil <= Time.time && !EmergencyRegroup416(m) &&
            ReferenceEquals(m.BotOwner, bot) && ReferenceEquals(m.Player, bot.GetPlayer);

        private static void RecordClue416(EchelonMemberState m, IPlayer actor, Vector3 point, float now, float duration)
        {
            var s = m.Intent;
            if (!ValidPoint416(point) || actor == null) return;
            if (!ReferenceEquals(s.Source, actor) || now >= s.ClueUntil) s.ForgetClue();
            s.Source = actor;
            s.Clue = point;
            s.ClueAt = now;
            s.ClueUntil = now + duration;
            s.NextScan = 0f;
        }

        private static void AcceptNearSound416(EchelonMemberState m, IPlayer actor, Vector3 point, AISoundType kind)
        {
            float range = kind == AISoundType.gun ? 100f : kind == AISoundType.silencedGun ? 75f :
                kind == AISoundType.step ? 32f : 0f;
            if (kind == AISoundType.step) point += Vector3.up * 1.25f;
            if (range > 0f) Listen416(m, actor, point, range, kind != AISoundType.step);
        }

        private static void Listen416(EchelonMemberState m, IPlayer actor, Vector3 point, float range, bool gun)
        {
            float now = Time.time;
            if (!CanListen416(m, m?.BotOwner) || !ValidPoint416(point) || !Hostile416(m, actor) ||
                (point - m.Player.Position).sqrMagnitude > range * range ||
                gun && (point - m.Commander.Position).sqrMagnitude > range * range) return;
            foreach (var peer in activeList)
            {
                // At most one hop. Keep the emitted point, never re-read the source transform.
                if (!ReferenceEquals(peer.Commander, m.Commander) || !CanListen416(peer, peer.BotOwner) ||
                    !ReferenceEquals(m, peer) && ((peer.Player.Position - m.Player.Position).sqrMagnitude > 144f ||
                        !Hostile416(peer, actor))) continue;
                var s = peer.Intent;
                if (s.Contact?.IsVisible == true || now - s.LastSeen < .5f || now < s.ReturnUntil ||
                    s.Source != null && now - s.ClueAt < .25f) continue;
                RecordClue416(peer, actor, point, now, gun ? 6f : 4f);
            }
        }

        private static void Heard416(BotHearingSensor __instance, IPlayer __0, Vector3 __1,
            bool __3, AISoundType __4, bool __runOriginal)
        {
            NoteNearDecision416(__instance);
            if (!__runOriginal || !__3 || hearingThread416 != Environment.CurrentManagedThreadId ||
                ActiveMembers.Count == 0 || LootSettledForCurrentRaid) return;
            try
            {
                var bot = __instance?._botOwner;
                if (bot != null && TryGetMemberByBot(bot, out var m) && ReferenceEquals(bot.HearingSensor, __instance))
                    AcceptNearSound416(m, __0, __1, __4);
            }
            catch { /* A despawning sensor must not interrupt EFT's sound path. */ }
        }

        [ThreadStatic] private static BotHearingSensor pendingNearSensor416;
        // Save only an identity token for this synchronous dispatch. A nested sound
        // temporarily replaces it and restores the parent via Harmony's call-local state.
        private static void BeforeNearSound416(BotHearingSensor __instance, out BotHearingSensor __state)
        {
            __state = pendingNearSensor416;
            pendingNearSensor416 = null;
            if (hearingThread416 != Environment.CurrentManagedThreadId ||
                LootSettledForCurrentRaid || ActiveMembers.Count == 0) return;
            try { if (__instance != null) pendingNearSensor416 = __instance; }
            catch { }
        }

        // Called before any filtering in the existing SoundHeared observer.
        // Both acceptance and explicit refusal settle this event for this sensor.
        private static void NoteNearDecision416(BotHearingSensor sensor)
        {
            if (pendingNearSensor416 == null) return;
            try
            {
                if (sensor == null || sensor == pendingNearSensor416)
                    pendingNearSensor416 = null;
            }
            catch { pendingNearSensor416 = null; }
        }

        private static void AfterNearSound416(BotHearingSensor __instance, IPlayer __0, Vector3 __1,
            float __2, AISoundType __3, bool __runOriginal, BotHearingSensor __state)
        {
            var pending = pendingNearSensor416;
            pendingNearSensor416 = __state;
            if (pending == null || !__runOriginal || hearingThread416 != Environment.CurrentManagedThreadId ||
                LootSettledForCurrentRaid || ActiveMembers.Count == 0 || __0 == null ||
                !(__2 > 0f && __2 < float.MaxValue) || !ValidPoint416(__1)) return;
            float range;
            switch (__3)
            {
                case AISoundType.step: range = 8f; break;
                case AISoundType.silencedGun: range = 16f; break;
                case AISoundType.gun: range = 24f; break;
                default: return;
            }
            try
            {
                if (__instance == null || __instance != pending) return;
                var bot = __instance._botOwner;
                if (bot == null || !TryGetMemberByBot(bot, out var m) ||
                    !ReferenceEquals(bot.HearingSensor, __instance) || !CanListen416(m, bot) ||
                    ReferenceEquals(__0, m.Player) || ReferenceEquals(__0, m.Commander) || __0.IsYourPlayer ||
                    __0.HealthController?.IsAlive != true || bot.BotsGroup?.IsAlly(__0) != false) return;
                float limit = range * range;
                if (!((__1 - bot.Position).sqrMagnitude <= limit &&
                      (__1 - m.Commander.Position).sqrMagnitude <= limit) ||
                    !__instance.IsSoundHeard(__1, __2, out float distance) ||
                    !(distance >= 0f && distance <= range)) return;

                // Outside the guaranteed footstep zone the native sensor can decline a
                // step probabilistically without ever calling SoundHeared. Never reroll.
                if (__3 == AISoundType.step &&
                    !(distance < __instance._botSettings.Current.CloseHearingSense)) return;
                // A wall can deny the eventual shot, never a verified sound.
                // Preserve the reported position. The common queue raises a step exactly once.
                AcceptNearSound416(m, __0, __1, __3);
            }
            catch { } // Abandon stale listeners without affecting EFT or any other sensor.
        }
        private const float VoiceRange416 = 40f;
        private static void Spoken416(Player __instance, EPhraseTrigger __0, TaggedClip __1,
            BaseSpeaker __3, bool __runOriginal)
        {
            if (!__runOriginal || hearingThread416 != Environment.CurrentManagedThreadId ||
                __0 == EPhraseTrigger.None || __0 == EPhraseTrigger.PhraseNone || __0 == EPhraseTrigger.OnBreath ||
                LootSettledForCurrentRaid || ActiveMembers.Count == 0) return;
            try
            {
                if (__instance == null || __instance.IsYourPlayer || __instance.HealthController?.IsAlive != true ||
                    __3 == null || !ReferenceEquals(__instance.Speaker, __3) || !__3.Speaking ||
                    __1 == null || !ReferenceEquals(__3.Clip, __1) || __1.Clip == null) return;
                float volume = __1.Volume;
                int falloff = __1.Falloff;
                if (!(volume > 0f && volume < float.MaxValue) || falloff <= 0) return;
                for (int i = 0; i < ActiveMembers.Count; ++i)
                {
                    var m = ActiveMembers[i];
                    if (m != null && (ReferenceEquals(m.Player, __instance) || ReferenceEquals(m.Commander, __instance))) return;
                }

                // Take a single head-position snapshot. Never resolve it again when a cue is consumed.
                var head = __instance.PlayerBones?.Head;
                if (head == null) return;
                var point = head.position;
                if (!ValidPoint416(point)) return;
                float emitted = falloff * Mathf.Min(1f, volume);
                float power = Mathf.Min(VoiceRange416, emitted);
                for (int i = 0; i < ActiveMembers.Count; ++i)
                {
                    try { ListenForVoice416(ActiveMembers[i], __instance, point, power); }
                    catch { } // One listener may have despawned during the speech callback.
                }
            }
            catch { } // A stale speaker must not interrupt the original speech or its audio hooks.
        }

        private static void ListenForVoice416(EchelonMemberState m, IPlayer source, Vector3 point, float power)
        {
            var bot = m?.BotOwner;
            if (!CanListen416(m, bot)) return;
            var sensor = bot.HearingSensor;
            if (sensor == null || !ReferenceEquals(sensor._botOwner, bot)) return;
            var head = m.Player.PlayerBones?.Head;
            if (head == null) return;
            var ear = head.position;
            if (!ValidPoint416(ear) || !((ear - point).sqrMagnitude <= VoiceRange416 * VoiceRange416)) return;

            // Use the native distance test,
            // never publish a synthetic footstep or require sight for a sound.
            if (!sensor.IsSoundHeard(point, power, out float distance) ||
                !(distance >= 0f && distance <= VoiceRange416)) return;
            Listen416(m, source, point, VoiceRange416, false); // Common hostile, command and per-listener memory gates.
        }
    }

    public static partial class EchelonRuntime
    {
        // Read-only, keyed to the same 4.5.1 DLL as Vision416. Binding failures
        // are local to this adapter. The original movement handoff is independent.
        private static readonly Guid Sain451Mvid = new Guid("fa495b69-dd2a-4d3e-a747-3d47d3c53a22");
        private static PropertyInfo sainOwner, sainActive, sainLayers, sainEnemies, sainVisible, sainLos,
            sainInfo, sainValid, sainController, sainPlayer, sainTransform, sainWeapon, sainPort, sainDirection,
            sainCover, sainPoints, sainPosition, sainHearingOwner, sainHeard, sainType, sainPoint, sainBotInfoOwner;
        private static Func<object, BotOwner> sainBotInfoOwnerFast;
        private static bool sainReads;
        private static bool sainHearingPatched;
        private static bool sainPresetPatched;

        private static Func<object, BotOwner> CompileSainBotOwnerGetter416(PropertyInfo prop)
        {
            if (prop?.GetMethod == null || prop.DeclaringType == null) return null;
            try
            {
                var param = Expression.Parameter(typeof(object), "o");
                var cast = Expression.Convert(param, prop.DeclaringType);
                var access = Expression.Property(cast, prop);
                var result = Expression.Convert(access, typeof(BotOwner));
                return Expression.Lambda<Func<object, BotOwner>>(result, param).Compile();
            }
            catch
            {
                return null;
            }
        }

        private static BotOwner ReadSainInfoBotOwner416(object info)
        {
            if (info == null) return null;
            if (sainBotInfoOwnerFast != null) return sainBotInfoOwnerFast(info);
            return sainBotInfoOwner?.GetValue(info) as BotOwner;
        }

        private static void InstallSainReads416(Harmony owner)
        {
            if (sainReads || owner == null) return;
            try
            {
                Assembly assembly = null;
                foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
                    if (a.GetName().Name == "SAIN") { assembly = a; break; }
                if (assembly == null || assembly.ManifestModule.ModuleVersionId != Sain451Mvid) return;
                Type Read(string name) => assembly.GetType("SAIN." + name, true);
                var comp = Read("Components.BotComponent");
                var enemy = Read("SAINComponent.Classes.EnemyClasses.Enemy");
                sainOwner = comp.GetProperty("BotOwner");
                sainActive = comp.GetProperty("BotActive");
                sainLayers = comp.GetProperty("SAINLayersActive");
                sainController = comp.GetProperty("EnemyController");
                sainEnemies = sainController.PropertyType.GetProperty("Enemies");
                sainVisible = enemy.GetProperty("IsVisible");
                sainLos = enemy.GetProperty("InLineOfSight");
                sainValid = enemy.GetProperty("WasValid");
                sainInfo = enemy.GetProperty("EnemyInfo");
                sainPlayer = comp.GetProperty("PlayerComponent");
                sainTransform = sainPlayer.PropertyType.GetProperty("Transform");
                sainWeapon = sainTransform.PropertyType.GetProperty("WeaponData");
                sainPort = sainWeapon.PropertyType.GetProperty("FirePort");
                sainDirection = sainWeapon.PropertyType.GetProperty("PointDirection");
                sainCover = comp.GetProperty("Cover");
                sainPoints = sainCover.PropertyType.GetProperty("CoverPoints");
                sainPosition = Read("SAINComponent.SubComponents.CoverFinder.CoverPoint").GetProperty("Position");
                sainReads = sainOwner != null && sainActive != null && sainEnemies != null &&
                    sainInfo != null && sainLos != null && sainValid != null && sainVisible != null;
                if (!sainReads) return;
                if (!sainHearingPatched)
                {
                    try
                    {
                        var sensor = Read("Classes.Bot.Sense.Hearing.HearingSensor");
                        var data = Read("Components.PlayerComponentSpace.AISoundData");
                        sainHearingOwner = sensor.GetProperty("BotOwner");
                        sainHeard = data.GetProperty("HeardPlayer");
                        sainType = data.GetProperty("SoundType");
                        sainPoint = data.GetProperty("Position");
                        var react = AccessTools.DeclaredMethod(sensor, "ReactToHeardSound", new[] { data });
                        if (react != null && sainHearingOwner != null && sainType != null && sainHeard != null && sainPoint != null)
                        {
                            owner.Patch(react, postfix: new HarmonyMethod(typeof(EchelonRuntime), nameof(SainHeard416)));
                            sainHearingPatched = true;
                        }
                    }
                    catch (Exception ex)
                    {
                        observerWarn416?.Invoke("[Echelon/416] Optional SAIN hearing patch unavailable: " + ex.GetBaseException().Message);
                    }
                }
                if (!sainPresetPatched)
                {
                    try
                    {
                        var botInfo = assembly.GetType("SAIN.SAINComponent.Classes.Info.SAINBotInfoClass", false);
                        var presetType = assembly.GetType("SAIN.Preset.SAINPresetClass", false);
                        var botBase = assembly.GetType("SAIN.SAINComponent.BotBase", false);
                        sainBotInfoOwner = botBase?.GetProperty("BotOwner", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                            ?? botInfo?.GetProperty("BotOwner", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                        sainBotInfoOwnerFast = CompileSainBotOwnerGetter416(sainBotInfoOwner);
                        var configure = botInfo != null && presetType != null
                            ? AccessTools.DeclaredMethod(botInfo, "ConfigureBot", new[] { presetType })
                            : null;
                        if (configure != null && (sainBotInfoOwnerFast != null || sainBotInfoOwner != null))
                        {
                            owner.Patch(configure,
                                prefix: new HarmonyMethod(typeof(EchelonRuntime), nameof(BeforeSainConfigureBot416)),
                                finalizer: new HarmonyMethod(typeof(EchelonRuntime), nameof(AfterSainConfigureBot416)));
                            sainPresetPatched = true;
                        }
                    }
                    catch (Exception ex)
                    {
                        observerWarn416?.Invoke("[Echelon/416] Optional SAIN preset hook unavailable: " + ex.GetBaseException().Message);
                    }
                }
                observerInfo416?.Invoke($"[Echelon/416] Bound SAIN 4.5.1 reads (hearing={sainHearingPatched}, presetHook={sainPresetPatched}).");
            }
            catch (Exception ex)
            {
                observerWarn416?.Invoke("[Echelon/416] Optional SAIN read unavailable: " + ex.GetBaseException().Message);
            }
        }

        private static void ResetSainReads416()
        {
            sainReads = false;
            sainHearingPatched = false;
            sainPresetPatched = false;
            sainBotInfoOwner = null;
            sainBotInfoOwnerFast = null;
        }

        private static void BeforeSainConfigureBot416(object __instance, out EchelonMemberState __state)
        {
            __state = null;
            if (!sainReads || hearingThread416 != Environment.CurrentManagedThreadId ||
                LootSettledForCurrentRaid || activeList.Count == 0 || __instance == null)
                return;
            try
            {
                var bot = ReadSainInfoBotOwner416(__instance);
                if (bot == null || !TryGetMemberByBot(bot, out var member)) return;
                EnsurePrivateBotFileSettings(bot);
                __state = member;
                DemoRiflePrecision.SuspendForPreset(member);
            }
            catch (Exception ex)
            {
                observerWarn416?.Invoke("[Echelon/416] SAIN ConfigureBot prefix: " + ex.GetBaseException().Message);
            }
        }

        // Harmony finalizer must return void so exceptions from ConfigureBot are never swallowed.
        private static void AfterSainConfigureBot416(EchelonMemberState __state)
        {
            if (__state == null) return;
            try
            {
                DemoRiflePrecision.MarkPresetRefreshed(__state);
            }
            catch (Exception ex)
            {
                observerWarn416?.Invoke("[Echelon/416] SAIN ConfigureBot finalizer: " + ex.GetBaseException().Message);
            }
        }

        private static object ActiveSain416(BotOwner bot)
        {
            if (!sainReads || hearingThread416 != Environment.CurrentManagedThreadId) return null;
            var comp = EchelonSainBridge.ReadComponent416(bot);
            return comp != null && ReferenceEquals(sainOwner.GetValue(comp), bot) &&
                sainActive.GetValue(comp) is true ? comp : null;
        }

        private static bool SainVisible416(BotOwner bot, EnemyInfo native)
        {
            if (native?.IsVisible != true) return false;
            try
            {
                var component = ActiveSain416(bot);
                // A suspended SAIN layer can retain an obsolete false contact.
                // In that case leave the verdict to EFT's live enemy table.
                if (component == null || !(sainLayers?.GetValue(component) is true)) return true;
                var controller = sainController.GetValue(component);
                var dictionary = controller == null ? null : sainEnemies.GetValue(controller) as System.Collections.IDictionary;
                var contact = dictionary?[native.Person.ProfileId];
                if (contact == null || !ReferenceEquals(sainInfo.GetValue(contact), native) ||
                    !(sainValid.GetValue(contact) is true)) return true;
                return sainVisible.GetValue(contact) is true && sainLos.GetValue(contact) is true;
            }
            catch { return true; }
        }

        private static Vector3 SainDirection416(BotOwner bot, Vector3 port, Vector3 live)
        {
            try
            {
                var component = ActiveSain416(bot);
                if (component == null) return live;
                var data = sainWeapon.GetValue(sainTransform.GetValue(sainPlayer.GetValue(component)));
                if (data != null && sainPort.GetValue(data) is Vector3 origin &&
                    (port - origin).sqrMagnitude < .25f && sainDirection.GetValue(data) is Vector3 adjusted &&
                    ValidPoint416(adjusted) && Vector3.Angle(adjusted, live) <= 5f) return adjusted;
            }
            catch { }
            return live;
        }

        private static bool SainCover416(BotOwner bot, Vector3 desired, out Vector3 point)
        {
            point = default;
            try
            {
                var component = ActiveSain416(bot);
                if (component == null || !(sainPoints.GetValue(sainCover.GetValue(component)) is System.Collections.IList list))
                    return false;
                float best = 16f;
                for (int i = 0; i < Math.Min(12, list.Count); i++)
                {
                    var item = list[i];
                    if (item == null || !(sainPosition.GetValue(item) is Vector3 p) || !ValidPoint416(p)) continue;
                    float d = (desired - p).sqrMagnitude;
                    if (d >= best) continue;
                    point = p;
                    best = d;
                }
                return best < 16f;
            }
            catch { return false; }
        }

        private static void SainHeard416(object __instance, object __0, bool __runOriginal)
        {
            if (!__runOriginal || !sainReads || activeList.Count == 0 || LootSettledForCurrentRaid ||
                hearingThread416 != Environment.CurrentManagedThreadId) return;
            try
            {
                if (!(sainHearingOwner.GetValue(__instance) is BotOwner bot) ||
                    !TryGetMemberByBot(bot, out var m) || !(sainHeard.GetValue(__0) is Player actor) ||
                    !(sainPoint.GetValue(__0) is Vector3 pos)) return;
                switch (sainType.GetValue(__0)?.ToString())
                {
                    case "Shot": AcceptNearSound416(m, actor, pos, AISoundType.gun); break;
                    case "SuppressedShot": AcceptNearSound416(m, actor, pos, AISoundType.silencedGun); break;
                    case "Sprint":
                    case "FootStep": AcceptNearSound416(m, actor, pos, AISoundType.step); break;
                }
            }
            catch { }
        }
    }

}
