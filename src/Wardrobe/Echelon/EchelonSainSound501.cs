using System;
using System.Collections.Generic;
using System.Linq.Expressions;
using System.Reflection;
using EFT;
using HarmonyLib;
using UnityEngine;

namespace Gfl2.Destroyer
{
    // rc4 disables AIData.TryPlayShootSound. Its cache fan-out skips independent
    // listeners, including escorts. Read both caches before their separate Clear calls.
    internal static class EchelonSainSound501
    {
        private static Action<object> read;
        private static int thread;
        private static Action<string> warnOnce;

        internal static void Install(Harmony owner, object plugin, Action<string> info, Action<string> warn)
        {
            if (read != null) return;
            try
            {
                var type = plugin.GetType();
                var assembly = type.Assembly;
                if (type.FullName != "SAIN.SAINPlugin" || assembly.IsDynamic ||
                    assembly.GetName().Name != "SAIN" || assembly.GetName().Version != new System.Version(5, 0, 0, 0) ||
                    assembly.ManifestModule.ModuleVersionId != new Guid("94467463-e4ba-472c-83e7-2b1f13154adb"))
                    throw new NotSupportedException();
                var player = assembly.GetType("SAIN.Components.PlayerComponentSpace.PlayerComponent", true);
                var sound = assembly.GetType("SAIN.Components.PlayerComponentSpace.SoundEvent", true);
                var world = assembly.GetType("SAIN.Components.GameWorldComponent", true);
                const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly;
                var update = world.GetMethod("UpdatePlayerSoundCache", flags, null, new[] { player }, null);
                if (update == null || update.MetadataToken != 0x06000aaf || update.ReturnType != typeof(void))
                    throw new MissingMethodException();
                var bind = typeof(EchelonSainSound501).GetMethod(nameof(Bind), flags).MakeGenericMethod(player, sound);
                var callback = (Action<object>)bind.Invoke(null, new object[] {
                    (Action<Player,Vector3,float,bool>)EchelonRuntime.ReceiveSainGun501 });
                var prefix = typeof(EchelonSainSound501).GetMethod(nameof(BeforeFanOut), flags);
                owner.Patch(update, prefix: new HarmonyMethod(prefix));
                thread = Environment.CurrentManagedThreadId;
                warnOnce = warn;
                read = callback;
                info?.Invoke("[GFL2-Echelon] Read-only SAIN rc4 gunshot relay enabled.");
                info?.Invoke("[GFL2-Echelon] Read-only SAIN rc4 footstep playback relay enabled.");
            }
            catch (Exception ex)
            {
                Reset();
                warn?.Invoke("[GFL2-Echelon] Native hearing only: " + ex.GetBaseException().GetType().Name);
            }
        }

        internal static void Reset() { read = null; warnOnce = null; thread = 0; }

        // No result, argument writes, list mutation or re-broadcast to ordinary bots.
        private static void BeforeFanOut(object __0)
        {
            if (__0 == null || thread != Environment.CurrentManagedThreadId) return;
            try { read?.Invoke(__0); }
            catch (Exception ex)
            {
                var warn = warnOnce;
                warnOnce = null;
                try { warn?.Invoke("[GFL2-Echelon] Skipped SAIN sound cache: " + ex.GetBaseException().GetType().Name); }
                catch { }
            }
        }

        // Bind once. The cache is usually empty. Do not box events, use reflection
        // per frame, or keep a reference to any raid's players or sound lists.
        private static Action<object> Bind<C,T>(Action<Player,Vector3,float,bool> receive)
            where C : class where T : struct
        {
            Func<C,V> Getter<V>(string name) =>
                (Func<C,V>)typeof(C).GetProperty(name).GetMethod.CreateDelegate(typeof(Func<C,V>));
            var cache = Getter<List<T>>("AISoundCachedEvents");
            var active = Getter<bool>("IsActive");
            var actor = Expression.Parameter(typeof(C));
            var sound = Expression.Parameter(typeof(T));
            MemberExpression Field(string name) => Expression.Field(sound, name);
            var kind = Field("SoundType");
            Expression Is(string name) => Expression.Equal(kind, Expression.Constant(Enum.Parse(kind.Type, name)));
            var quiet = Is("SuppressedShot");
            var gun = Expression.AndAlso(Field("IsGunShot"), Expression.OrElse(Is("Shot"), quiet));
            var own = Expression.ReferenceEqual(actor, Field("PlayerComponent"));
            var playback = Field("IsMovementPlayback");
            var step = Expression.AndAlso(Expression.Not(Field("IsGunShot")),
                Expression.AndAlso(playback, Expression.OrElse(Is("FootStep"), Is("Sprint"))));
            var player = Expression.Property(actor, "Player");
            var point = Field("Position");
            var power = Field("BaseRangeWithVolume");

            // A rejected, silent or malformed shot cannot mask a real footfall.
            static bool Usable(Vector3 position, float strength) =>
                strength > 0f && strength < float.MaxValue &&
                position.sqrMagnitude > .0001f && position.sqrMagnitude < float.MaxValue;
            Func<Vector3,float,bool> valid = Usable;
            var usable = Expression.AndAlso(own, Expression.Invoke(Expression.Constant(valid), point, power));
            Func<C,T,bool> Reader(Expression match, Expression emit) =>
                Expression.Lambda<Func<C,T,bool>>(Expression.AndAlso(match, Expression.AndAlso(usable,
                    Expression.Block(emit, Expression.Constant(true)))), actor, sound).Compile();
            var inspectGun = Reader(Expression.AndAlso(gun, Expression.Not(playback)),
                Expression.Invoke(Expression.Constant(receive), player, point, power, quiet));
            var last = Expression.Parameter(typeof(T));
            Func<Vector3, Vector3, bool> sameOrigin = (a, b) => (a - b).sqrMagnitude < .0025f;
            var sameBurst = Expression.Lambda<Func<T,T,bool>>(Expression.AndAlso(
                Expression.Equal(kind, Expression.Field(last, "SoundType")),
                Expression.AndAlso(Expression.Equal(power, Expression.Field(last, "BaseRangeWithVolume")),
                    Expression.Invoke(Expression.Constant(sameOrigin), point, Expression.Field(last, "Position")))), sound, last).Compile();
            Action<Player,Vector3,float> onStep = EchelonRuntime.ReceiveSainStep501;
            var inspectStep = Reader(step, Expression.Invoke(Expression.Constant(onStep), player, point, power));

            // PlayerStepLayerAudioController.Play feeds a separate, bounded list.
            // UseGaitRange selects how SAIN calculated BaseRangeWithVolume, not
            // whether the step was played. Do not apply gait or weather twice.
            var controller = Expression.Property(actor, "SoundController");
            var local = Expression.Variable(controller.Type);
            var sounds = Expression.Field(local, "_movementSounds");
            var readSteps = Expression.Lambda<Func<C,List<T>>>(Expression.Block(new[] { local },
                Expression.Assign(local, controller),
                Expression.Condition(Expression.ReferenceEqual(local, Expression.Constant(null, local.Type)),
                    Expression.Constant(null, typeof(List<T>)), sounds)), actor).Compile();
            return instance =>
            {
                if (!(instance is C source)) return;
                var list = cache(source);
                bool hasEvents = list != null && list.Count != 0;
                if (hasEvents)
                {
                    if (!active(source)) return;
                    bool fired = false;
                    T previous = default;
                    for (int i = 0; i < list.Count; ++i)
                    {
                        var item = list[i];
                        if (fired && sameBurst(item, previous)) continue;
                        if (!inspectGun(source, item)) continue;
                        previous = item;
                        fired = true;
                    }
                    if (fired) return;
                }
                var steps = readSteps(source);
                if (steps == null || steps.Count == 0 || (!hasEvents && !active(source))) return;
                // Give at most one recent playback position per speaker and dispatch.
                for (int i = steps.Count - 1; i >= 0; --i)
                    if (inspectStep(source, steps[i])) break;
            };
        }
    }

    public static partial class EchelonRuntime
    {
        internal static void ReceiveSainGun501(Player player, Vector3 point, float power, bool suppressed)
        {
            if (hearingThread501 != Environment.CurrentManagedThreadId || LootSettledForCurrentRaid ||
                ActiveMembers.Count == 0 || player == null || squadSoundCommander501 == null ||
                Gfl2Ref.Same(player, squadSoundCommander501)) return;
            var kind = suppressed ? EchelonMind501.Noise.Suppressed : EchelonMind501.Noise.Gun;
            RelaySquadSound501(Gfl2Cast.As<IPlayer>(player), point, power, kind, true);
        }

        internal static void ReceiveSainStep501(Player player, Vector3 point, float power)
        {
            if (hearingThread501 != Environment.CurrentManagedThreadId || LootSettledForCurrentRaid ||
                ActiveMembers.Count == 0 || player == null || squadSoundCommander501 == null ||
                Gfl2Ref.Same(player, squadSoundCommander501)) return;
            // Keep the original world position. The shared queue lifts a step once.
            RelaySquadSound501(Gfl2Cast.As<IPlayer>(player), point, power, EchelonMind501.Noise.Step, true);
        }
    }
}
