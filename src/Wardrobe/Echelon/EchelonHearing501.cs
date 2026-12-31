using System;
using System.Reflection;
using EFT;
using HarmonyLib;
using UnityEngine;

namespace Gfl2.Destroyer
{
    public static partial class EchelonRuntime
    {
        private static volatile int hearingThread501;
        private static int hearingGeneration501;

        // Each callback is scoped to the active raid and an identified listener.
        internal static bool InstallHearing501(Harmony owner, Action<string> info, Action<string> warn)
        {
            if (hearingThread501 != 0) return true;
            if (owner == null) return false;
            MethodInfo target = null, hook = null;
            try
            {
                var sensor = typeof(BotHearingSensor);
                const BindingFlags instance = BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly;
                var args = new[] { typeof(IPlayer), typeof(Vector3), typeof(float), typeof(bool), typeof(AISoundType) };
                target = sensor.GetMethod("SoundHeared", instance, null, args, null);
                var field = sensor.GetProperty("_botOwner", instance);
                if (target == null || target.IsGenericMethod || target.ReturnType != typeof(void) ||
                    field?.GetMethod == null || field.PropertyType != typeof(BotOwner) ||
                    field.GetIndexParameters().Length != 0) return false;
                var signature = target.GetParameters();
                if (signature.Length != args.Length || signature[0].Name != "enemy" ||
                    signature[1].Name != "pos" || signature[3].Name != "wasHeard") return false;
                for (int i = 0; i < args.Length; ++i)
                    if (signature[i].ParameterType != args[i]) return false;
                hook = typeof(EchelonRuntime).GetMethod(nameof(Heard501), BindingFlags.Static | BindingFlags.NonPublic);
                if (hook == null) return false;
                owner.Patch(target, postfix: new HarmonyMethod(hook));
                unchecked { ++hearingGeneration501; }
                hearingThread501 = Environment.CurrentManagedThreadId;
            }
            catch (Exception e)
            {
                if (target != null && hook != null) try { owner.Unpatch(target, hook); } catch { }
                try { warn?.Invoke("[GFL2-Echelon] Optional local hearing unavailable: " + e.GetBaseException().GetType().Name); } catch { }
                return false;
            }
            try { info?.Invoke("[GFL2-Echelon] Enabled observation of native escort hearing."); } catch { }
            try { InstallVoice501(owner, info, warn); }
            catch { try { warn?.Invoke("[GFL2-Echelon] Optional phrase observer unavailable."); } catch { } }
            try { InstallNearSound501(owner, info, warn); }
            catch { try { warn?.Invoke("[GFL2-Echelon] Optional close sound observer unavailable."); } catch { } }
            return true;
        }

        // Called with the owning manager's UnpatchSelf. A new registration cannot
        // consume an observation from the previous installation.
        internal static void ResetHearing501()
        {
            hearingThread501 = 0;
            ResetSquadSound501();
        }

        private static bool CanListen501(EchelonMemberState m, BotOwner bot)
        {
            return m != null && bot != null && m.IsAlive && !m.IsDowned && !m.HoldFire &&
                !m.IsBagOpenByCommander && !m.HasUrgentRescueTask && m.Commander != null &&
                m.CombatOrder == EchelonCombatOrderType.None && m.TacticalAction == EchelonTacticalActionType.None &&
                m.MeleeChargeUntil <= Time.time && !EmergencyRegroupPending(m) &&
                (!m.ReturnFire || Time.time - LastSquadHitTime <= 8f) &&
                Gfl2Ref.Same(m.BotOwner, bot) && m.Player != null && Gfl2Ref.Same(m.Player, bot.GetPlayer);
        }

        // EnemyInfo is optional for a bearing. Hostility is not. Do not promote
        // strangers, install goals or ask the speaker where it is now.
        private static bool HeardHostile501(EchelonMemberState m, IPlayer actor, out EnemyInfo entry)
        {
            entry = null;
            if (actor == null || Gfl2Ref.Same(actor, m.Commander) || Gfl2Ref.Same(actor, m.Player) ||
                actor.HealthController?.IsAlive != true || IsPlayerDowned(actor) || IsForbiddenNeutralTarget(actor)) return false;
            var bot = m.BotOwner;
            var group = bot.BotsGroup;
            if (group == null || group.IsAlly(actor)) return false;
            if (!group.IsEnemy(actor))
            {
                var other = actor.AIData?.BotOwner;
                if (other == null || !Gfl2Ref.Same(other.GetPlayer, actor) ||
                    !EchelonRaidManager.IsWildHostileToCommander(other.GetPlayer, other.BotsGroup, m.Commander)) return false;
            }
            var contacts = bot.EnemiesController?.EnemyInfos;
            if (contacts == null) return false;
            if (!contacts.TryGetValue(actor, out entry)) return true;
            return entry != null && Gfl2Ref.Same(entry.Person, actor) && Gfl2Ref.Same(entry.Owner, bot);
        }

        private static float HearingRange501(EchelonMind501.Noise kind) => kind switch
        {
            EchelonMind501.Noise.Gun => 100f,
            EchelonMind501.Noise.Suppressed => 75f,
            EchelonMind501.Noise.Voice => 40f,
            EchelonMind501.Noise.Step => 32f,
            _ => 0f
        };

        // A trailing escort can still be ~20m away on an uninterrupted run.
        // Allow it to remember the report while follow keeps the movement lease.
        private const float ReportReach501 = 28f;

        private static EchelonMind501.Noise Noise501(AISoundType kind) => kind switch
        {
            AISoundType.gun => EchelonMind501.Noise.Gun,
            AISoundType.silencedGun => EchelonMind501.Noise.Suppressed,
            AISoundType.step => EchelonMind501.Noise.Step,
            _ => EchelonMind501.Noise.None
        };

        private static bool QueueNoise501(EchelonMemberState m, IPlayer actor, Vector3 pos, EchelonMind501.Noise kind,
            bool fromLeader = false)
        {
            float range = HearingRange501(kind);
            var bot = m?.BotOwner;
            if (range <= 0f || hearingThread501 != Environment.CurrentManagedThreadId || LootSettledForCurrentRaid ||
                !CanListen501(m, bot) || !ValidBearing(pos))
                return false;
            float distanceSq = (pos - bot.Position).sqrMagnitude;
            float commandSq = (pos - m.Commander.Position).sqrMagnitude;
            // Apply the same leader-relative gun cutoff to all three paths.
            // Hearing through the personal sensor must not re-open a distant fight.
            if ((kind == EchelonMind501.Noise.Gun || kind == EchelonMind501.Noise.Suppressed) &&
                !(commandSq <= range * range)) return false;
            if (fromLeader)
            {
                var origin = m.Commander.Position;
                if (!((bot.Position - origin).sqrMagnitude <= ReportReach501 * ReportReach501 &&
                    (pos - origin).sqrMagnitude <= range * range)) return false;
            }
            else if (!(distanceSq <= range * range)) return false;
            var sensor = bot.HearingSensor;
            float now = Time.time;
            float metres = MathF.Sqrt(MathF.Min(distanceSq, commandSq));
            var point = kind == EchelonMind501.Noise.Step ? pos + Vector3.up * 1.25f : pos;
            if (!ValidBearing(point)) return false;
            if (sensor == null || !Gfl2Ref.Same(sensor._botOwner, bot) ||
                !m.Mind.Begin(m, RoleOf(m), now) || !m.Mind.Listening(now, kind, actor, metres, point) ||
                !HeardHostile501(m, actor, out var entry) || entry?.IsVisible == true) return false;
            m.Mind.EnqueueHearing(sensor, actor, entry, point, now, hearingGeneration501, kind, metres);
            m.Mind.FromLeader = fromLeader;
            if (m.Mind.RequestAcousticScan(now)) m.NextContactAt = 0f;
            EchelonContactStats.Note(m, "heard");
            if (distanceSq > 30f * 30f) EchelonContactStats.Note(m, "heardFar");
            EchelonContactStats.Note(m, kind == EchelonMind501.Noise.Step ? "heardStep" :
                kind == EchelonMind501.Noise.Gun ? "heardGun" :
                kind == EchelonMind501.Noise.Voice ? "heardVoice" : "heardQuiet");
            return true;
        }

        private static bool AcceptVoice501(EchelonMemberState m, IPlayer speaker, Vector3 point) =>
            QueueNoise501(m, speaker, point, EchelonMind501.Noise.Voice);

        private static bool AcceptNearSound501(EchelonMemberState m, IPlayer actor, Vector3 point, AISoundType kind)
        {
            if (!QueueNoise501(m, actor, point, Noise501(kind))) return false;
            EchelonContactStats.Note(m, "heardNear");
            return true;
        }

        private static void Heard501(BotHearingSensor __instance, IPlayer __0, Vector3 __1,
            bool __3, AISoundType __4, bool __runOriginal)
        {
            NoteNearDecision501(__instance);
            if (!__runOriginal || !__3 || hearingThread501 != Environment.CurrentManagedThreadId ||
                ActiveMembers.Count == 0 || LootSettledForCurrentRaid) return;
            try
            {
                var bot = __instance?._botOwner;
                if (bot != null && TryGetMemberByBot(bot, out var m) && Gfl2Ref.Same(bot.HearingSensor, __instance))
                    QueueNoise501(m, __0, __1, Noise501(__4));
            }
            catch { /* A despawning sensor must not interrupt EFT's sound path. */ }
        }

        private static bool ReadNoise501(EchelonMemberState m, out IPlayer actor, out EnemyInfo entry,
            out Vector3 point, out float at, out float until, out EchelonMind501.Noise kind)
        {
            actor = null;
            entry = null;
            point = default;
            at = until = 0f;
            kind = default;
            if (hearingThread501 != Environment.CurrentManagedThreadId || m == null || !m.Mind.HasHearing)
                return false;
            try
            {
                float now = Time.time;
                var bot = m.BotOwner;
                if (!LootSettledForCurrentRaid && CanListen501(m, bot) && m.Mind.Begin(m, RoleOf(m), now) &&
                    m.Mind.ReadHearing(bot.HearingSensor, now, hearingGeneration501, out var person, out var queued,
                        out point, out at, out until, out kind) && person is IPlayer source &&
                    HeardHostile501(m, source, out entry) && entry?.IsVisible != true &&
                    (queued == null || Gfl2Ref.Same(queued, entry)))
                {
                    // The commander heard this at emission time. A teammate on the
                    // far side of the formation may still inspect the frozen sector.
                    float range = HearingRange501(kind) + 2f + (m.Mind.FromLeader ? ReportReach501 : 0f);
                    if ((point - bot.Position).sqrMagnitude <= range * range)
                    {
                        actor = source;
                        return true;
                    }
                }
            }
            catch { /* Loss of one optional observer is a lost clue, never a shot. */ }
            m.Mind.DropHearing();
            return false;
        }

        // Acoustics may write evidence during travel. Only a free seat may
        // turn or request a post. In particular, do not set WatchingThreat on
        // a rolling approach: the movement controller uses that to brake.
        private static bool TravelOwnsAttention501(EchelonMemberState m, float now)
        {
            if (m.Order != EchelonOrder.Follow || m.Commander == null || m.Player == null ||
                m.LeashRecallActive || m.AssaultPerimeterRecallActive || m.UrgentRegroupUntil > now ||
                m.RejoiningInCombat) return true;
            var velocity = m.Commander.Velocity;
            if (velocity.x * velocity.x + velocity.z * velocity.z > .36f ||
                m.Commander.Physical?.Sprinting == true)
            {
                m.Mind.YieldUntil = now + .22f;
                return true;
            }
            if (now < m.Mind.YieldUntil) return true;
            if (m.Mind.Search.Started) return false;
            if (m.PursuingCommander && m.BotOwner?.Mover?.HasPathAndNoComplete == true) return true;
            float reach = m.PursuingCommander ? 10f : 12f;
            return (m.Player.Position - m.Commander.Position).sqrMagnitude > reach * reach;
        }

        private static bool FreeToListen501(EchelonMemberState m) =>
            m.Lock == EchelonLock.None && !m.ReturnFire && CanListen501(m, m.BotOwner) &&
            m.BotOwner.ShootData?.Shooting != true && m.TrackingEnemy?.IsVisible != true &&
            m.BotOwner.Memory?.GoalEnemy?.IsVisible != true && Time.time - m.LastCombatEngageTime >= .4f &&
            !TravelOwnsAttention501(m, Time.time);

        private static bool TryNativeSound501(EchelonMemberState m, out EnemyInfo contact, out Vector3 point)
        {
            // A brief idle glance does not consume the investigation.
            if (!ReadNoise501(m, out _, out contact, out point, out var at, out _, out _) ||
                Time.time - at >= .35f || !FreeToListen501(m)) return false;
            return !m.PursuingCommander;
        }
    }
}
