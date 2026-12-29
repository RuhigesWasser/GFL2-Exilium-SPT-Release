using System;
using Section = Gfl2.Destroyer.RuntimeContracts501.Part;
using System.Diagnostics;
using System.Reflection;
using Context=Il2CppSystem.Threading.ExecutionContext;
using Callback=Il2CppSystem.Threading.ContextCallback;
using World=Comfort.Common.Singleton<EFT.GameWorld>;
using U=UnityEngine;
using Builder=Il2CppSystem.Runtime.CompilerServices.AsyncTaskMethodBuilder<Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<EFT.Profile>>;
using InputTask=Il2CppSystem.Threading.Tasks.Task<Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<EFT.ProfileDescriptor>>;
using InputAwaiter=Il2CppSystem.Runtime.CompilerServices.TaskAwaiter<Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<EFT.ProfileDescriptor>>;
using CancelTask=Il2CppSystem.Threading.Tasks.TaskCanceledException;
using System.Threading;
using Comfort.Common;
using AwaitGate=Il2CppSystem.Threading.Tasks.AwaitTaskContinuation;
using Source=Il2CppSystem.Threading.CancellationTokenSource;
using NativeException=Il2CppSystem.Exception;
using NativeObject=Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase;
using HarmonyLib;
using EFT;
using Runner=Il2CppSystem.Runtime.CompilerServices.AsyncMethodBuilderCore.MoveNextRunner;
using Machine=EFT.ClientBackendSession._LoadBots_d__234;
using Mapper=EFT.ClientBackendSession.__c;
using Descs=Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<EFT.ProfileDescriptor>;
using Profiles=Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<EFT.Profile>;
using BotTask=Il2CppSystem.Threading.Tasks.Task<Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<EFT.Profile>>;
namespace Gfl2.Destroyer
{
    /// <summary>
    /// Smooths the synchronous inventory construction tail of large ordinary bot
    /// responses. No changes to spawn rules, the backend request or the game mapper.
    /// Only the owner thread enters Unity. One original task, one completion.
    /// </summary>
    internal static class RaidProfilePump
    {
        const string Owner = "local.gfl2.wardrobe.profilebatch";
        const int MinSlice = 2, MaxSlice = 8, MinBatch = 12, MaxBatch = 112;
        static int main;
        static bool tried, installed, disabled, ready;
        static Harmony patches;
        static MethodInfo load, gate, map, move, run;
        static Ticket pending;
        static Work queued;
        static Callback stage, complete;
        static Work calling, replay;
        static long epoch;
        static bool accepting;
        static int Frame => U.Time.frameCount;
        static long Now => Stopwatch.GetTimestamp();
        static bool Main => Environment.CurrentManagedThreadId == main;
        static void Warn(string message, Exception e)
        {
            try { Rendering.Plugin.Log?.LogWarning("[GFL2] AI profile scheduling " + message + " (" + e.GetType().Name + ")"); }
            catch { }
        }
        static bool Same(NativeObject a, NativeObject b) =>
            !ReferenceEquals(a, null) && !ReferenceEquals(b, null) && !a.WasCollected && !b.WasCollected && a.Pointer == b.Pointer;
        static bool Live(U.Object o) => !ReferenceEquals(o, null) && !o.WasCollected && o.m_CachedPtr != IntPtr.Zero;

        // The local game, player, bot service and world have different lifetimes.
        // Never identify a raid by map name, profile id or a timer alone.
        sealed class Ticket
        {
            internal readonly long Epoch = epoch;
            internal readonly long Issued = Now;
            internal readonly BotTask Target;
            internal readonly LocalGame Game;
            internal readonly GameWorld World;
            internal readonly Player Player;
            internal readonly BotSpawner Spawner;
            internal readonly Source Cancellation;
            internal Ticket(BotTask task, LocalGame game, GameWorld world, BotSpawner spawner)
            {
                Target = task;
                Game = game;
                World = world;
                Player = world.MainPlayer;
                Spawner = spawner;
                Cancellation = spawner._cancellationTokenSource;
            }
            internal bool Attached() => Epoch == epoch && Live(Game) && Live(World) &&
                Same(Game, Singleton<AbstractGame>.Instance) && Same(World, Singleton<GameWorld>.Instance);
            internal bool OwnersMatch() => Attached() && Live(Player) && Same(Player, World.MainPlayer) &&
                Singleton<IBotGame>.Instantiated && Same(Spawner, Singleton<IBotGame>.Instance?.BotsController?.BotSpawner) &&
                Same(Cancellation, Spawner._cancellationTokenSource);
            internal bool Running() => Game.Status == GameStatus.Started && !Player._gameSessionEndWasCalled &&
                !Spawner._gameEnd && !Cancellation.IsCancellationRequested;
            internal bool Current() => accepting && OwnersMatch() && Running();
        }

        internal static void Begin(GameWorld world)
        {
            try
            {
                if (!Main || !installed || disabled || !Live(world)) return;
                if (queued != null) Close();
                Disarm();
                ++epoch;
                accepting = !disabled && Rendering.RaidWorldReady.IsBattleRaid && Same(world, World.Instance);
            }
            catch (Exception e) { accepting = false; Warn("skipped starting raid", e); }
        }
        static void Disarm() => Volatile.Write(ref pending, null);
        static void BeforeEnd(object __instance)
        {
            if (!Main) return;
            try
            {
                var t = queued?.Scope ?? pending;
                if (!(__instance is NativeObject host)) return;
                if (t == null)
                {
                    if (!accepting) return;
                    if ((__instance is LocalGame && Same(host, Singleton<AbstractGame>.Instance)) ||
                        (__instance is GameWorld && Same(host, World.Instance)) ||
                        (__instance is Player && Same(host, World.Instance?.MainPlayer)) ||
                        (__instance is BotSpawner && Singleton<IBotGame>.Instantiated &&
                            Same(host, Singleton<IBotGame>.Instance?.BotsController?.BotSpawner)))
                        accepting = false;
                    return;
                }
                if (Same(t.Game, host) || Same(t.World, host) || Same(t.Player, host) || Same(t.Spawner, host))
                    Close();
            }
            catch (Exception e) { Warn("closing raid", e); Close(); }
        }
        static void Close()
        {
            accepting = false;
            Disarm();
            var c = queued;
            if (c == null) return;
            c.Drain = true;
            if (calling == null && replay == null) Pump(c);
        }

        static bool Free(MethodInfo m) => m != null && (Harmony.GetPatchInfo(m)?.Owners.Count ?? 0) == 0;
        static bool OnlyOurHook(MethodInfo m, bool prefix, string name)
        {
            var info = Harmony.GetPatchInfo(m);
            if (info == null || info.Owners.Count != 1 || info.Transpilers.Count != 0 ||
                info.Finalizers.Count != 0 || info.ILManipulators.Count != 0) return false;
            var list = prefix ? info.Prefixes : info.Postfixes;
            return list.Count == 1 && (prefix ? info.Postfixes : info.Prefixes).Count == 0 &&
                list[0].owner == Owner && list[0].PatchMethod == AccessTools.DeclaredMethod(typeof(RaidProfilePump), name);
        }
        static MethodInfo[] stops;
        static bool Compatible()
        {
            if (!OnlyOurHook(load, false, nameof(AfterLoad)) || !OnlyOurHook(gate, true, nameof(Intercept)) ||
                !Free(move) || !Free(map) || !Free(run)) return false;
            var hook = AccessTools.DeclaredMethod(typeof(RaidProfilePump), nameof(BeforeEnd));
            foreach (var stop in stops)
            {
                var info = Harmony.GetPatchInfo(stop);
                if (info == null) return false;
                bool found = false;
                foreach (var p in info.Prefixes)
                    if (p.owner == Owner && p.PatchMethod == hook) found = true;
                if (!found) return false;
            }
            return true;
        }

        static void Install()
        {
            tried = true;
            main = Environment.CurrentManagedThreadId;
            try
            {
                if (!RuntimeContracts501.Matches(Section.Pump, typeof(ClientBackendSession).Module) ||
                    !RuntimeContracts501.Matches(Section.Async, typeof(Context).Module) ||
                    !RuntimeContracts501.Matches(Section.Singleton, typeof(World).Module) ||
                    !RuntimeContracts501.Matches(Section.Unity, typeof(U.Object).Module) ||
                    !RuntimeContracts501.Matches(Section.Interop, typeof(Il2CppInterop.Runtime.IL2CPP).Module) ||
                    !RuntimeContracts501.Matches(Section.Harmony, typeof(Harmony).Module) ||
                    typeof(SPTushonka.Common.Http.RequestHandler).Assembly.GetName().Version != new System.Version(5, 0, 1, 0) ||
                    WardrobeIl2CppCompat.FindTypeSafe("Fika.Core.Main.GameMode.CoopGame") != null)
                    return;
                load = AccessTools.DeclaredMethod(typeof(ClientBackendSession), "LoadBots");
                move = AccessTools.DeclaredMethod(typeof(Machine), "MoveNext", Type.EmptyTypes);
                map = AccessTools.DeclaredMethod(typeof(Mapper), "_LoadBots_b__234_2");
                run = AccessTools.DeclaredMethod(typeof(Runner), "Run", Type.EmptyTypes);
                gate = AccessTools.DeclaredMethod(typeof(AwaitGate), "InvokeAction", new[] { typeof(Il2CppSystem.Object) });
                if (!Free(load) || !Free(run) || !Free(gate) || !Free(map) || !Free(move) ||
                    !gate.IsStatic || gate.ReturnType != typeof(void) || load.ReturnType != typeof(BotTask)) return;
                stops = new[]
                {
                    AccessTools.DeclaredMethod(typeof(LocalGame), "Stop"),
                    AccessTools.DeclaredMethod(typeof(Player), "OnGameSessionEnd"),
                    AccessTools.DeclaredMethod(typeof(BotSpawner), "Stop", Type.EmptyTypes),
                    AccessTools.DeclaredMethod(typeof(GameWorld), "Dispose", Type.EmptyTypes)
                };
                // Only unique native targets on this pinned build. GameWorld.OnDestroy shares a stub with unrelated methods.
                int[] tokens = { 0x0601C324, 0x0601855D, 0x06017C2C, 0x06016ED3 };
                for (int i = 0; i < stops.Length; ++i)
                    if (stops[i] == null || stops[i].IsStatic || stops[i].MetadataToken != tokens[i]) return;
                stage = (Callback)new Action<Il2CppSystem.Object>(BuildChunk);
                complete = (Callback)new Action<Il2CppSystem.Object>(Commit);
                patches = new Harmony(Owner);
                HarmonyMethod Hook(string name) => new HarmonyMethod(typeof(RaidProfilePump), name);
                foreach (var stop in stops) patches.Patch(stop, prefix: Hook(nameof(BeforeEnd)));
                patches.Patch(load, postfix: Hook(nameof(AfterLoad)));
                patches.Patch(gate, prefix: Hook(nameof(Intercept)));
                installed = Compatible();
            }
            catch (Exception e) { Warn("unsupported", e); }
            finally { if (!installed) Remove(); }
        }
        static void Remove()
        {
            installed = false;
            try { patches?.UnpatchSelf(); }
            catch (Exception e) { Warn("uninstall", e); }
            patches = null;
        }
        internal static void Dispose()
        {
            if (!installed || !Main) return;
            Close();
            Remove();
        }
        static bool Ordinary(WildSpawnType role) => role == WildSpawnType.assault || role == WildSpawnType.marksman;
        static void AfterLoad(BotTask __result, Il2CppSystem.Collections.Generic.List<CountTypeBotWave> __0)
        {
            if (!Main || !installed || disabled || !accepting) return;
            try
            {
                // Requests that overlap, finish inline or originate outside local play
                // keep the default scheduling. Complete any already started batch first.
                if (queued != null || pending != null || replay != null)
                {
                    Disarm();
                    if (queued != null)
                    {
                        queued.Drain = true;
                        if (calling == null && replay == null) Pump(queued);
                    }
                    return;
                }
                if (__result == null || __result.IsCompleted || __0 == null || __0.Count < 1 ||
                    !Rendering.RaidWorldReady.IsBattleRaid || !Singleton<AbstractGame>.Instantiated || !Singleton<IBotGame>.Instantiated)
                    return;
                for (int i = 0; i < __0.Count; ++i)
                    if (!Ordinary(__0[i].Role)) return;
                var game = Singleton<AbstractGame>.Instance?.TryCast<LocalGame>();
                var world = World.Instance;
                var spawner = Singleton<IBotGame>.Instance?.BotsController?.BotSpawner;
                if (!Live(game) || !Live(world) || spawner == null || spawner.WasCollected ||
                    game.GetIl2CppType()?.FullName != typeof(LocalGame).FullName) return;
                var t = new Ticket(__result, game, world, spawner);
                if (t.Current()) Volatile.Write(ref pending, t);
            }
            catch (Exception e) { Disarm(); Warn("skipped request", e); }
        }

        sealed class Work
        {
            internal readonly Runner Job;
            internal readonly Machine Origin;
            internal readonly Context Capture;
            internal readonly InputTask Awaited;
            internal readonly BotTask Target;
            internal readonly Builder Final;
            internal readonly Ticket Scope;
            internal readonly Descs Input;
            internal readonly Profiles Output;
            internal readonly long Begin = Now;
            internal readonly int LocalVersion;
            internal readonly IntPtr LocalValues;
            internal int Built, Last = -1;
            internal int Slice;
            internal long LastTick, StepTicks;
            internal bool Drain, Committing, Started;
            internal NativeException Error;
            internal Work(Runner job, Machine origin, BotTask task, Ticket scope, Descs args)
            {
                Job = job;
                Origin = origin;
                Capture = job.m_context;
                Awaited = origin.__u__1.m_task;
                Target = task;
                Scope = scope;
                Final = origin.__t__builder;
                Input = args;
                Output = new Profiles(args.Length);
                var values = Capture._localValues;
                LocalVersion = values?._version ?? 0;
                LocalValues = values?.Pointer ?? IntPtr.Zero;
            }
        }

        // Reading LogicalCallContext or IllogicalCallContext allocates an empty
        // container on this runtime. Inspect only the backing fields. A container
        // with data or a host never qualifies as an empty execution context.
        static bool Quiet(Context ctx)
        {
            if ((ctx?._localChangeNotifications?.Count ?? 0) != 0) return false;
            var logical = ctx?._logicalCallContext;
            if (logical != null && (logical.HasInfo || logical.m_IsCorrelationMgr || logical.m_HostContext != null))
                return false;
            var ambient = ctx?._illogicalCallContext;
            return ambient == null || (!ambient.HasUserData && ambient.m_HostContext == null);
        }

        static bool SafeCapture(Context ctx)
        {
            if (ctx == null || !ctx.isNewCapture || ctx.isFlowSuppressed || ctx._syncContext != null ||
                ctx._syncContextNoFlow != null || !Quiet(ctx) ||
                (Il2CppSystem.Threading.Thread.CurrentThread.m_ExecutionContext?._localChangeNotifications?.Count ?? 0) != 0)
                return false;
            var values = ctx._localValues;
            if (values == null || values.Count == 0) return true;
            if (values.Count != 1) return false;
            var it = values.GetEnumerator();
            if (!it.MoveNext()) return false;
            var kv = it.Current;
            var local = kv.Key?.TryCast<Il2CppSystem.Threading.AsyncLocal<int>>();
            return local != null && local.m_valueChangedHandler == null && kv.Value?.GetIl2CppType()?.FullName == "System.Int32";
        }

        static bool SameContext(Work c, Context ctx)
        {
            var values = ctx?._localValues;
            return (values?.Pointer ?? IntPtr.Zero) == c.LocalValues && (values?._version ?? 0) == c.LocalVersion && Quiet(ctx);
        }
        static bool InOrigin(Work c) => SameContext(c, Il2CppSystem.Threading.Thread.CurrentThread.m_ExecutionContext);

        // A shared callback can run on any worker thread. Even while a request is
        // pending we inspect only the main-thread delegate targeting that exact task.
        static bool Intercept(Il2CppSystem.Object __0)
        {
            var t = Volatile.Read(ref pending);
            if (t == null || !Main || disabled) return true;
            try
            {
                var action = __0?.TryCast<Il2CppSystem.Action>();
                if (action == null || action.delegates != null) return true;
                var job = action.m_target?.TryCast<Runner>();
                var origin = job?.m_stateMachine?.TryCast<Machine>();
                if (origin == null || origin.__1__state != 0 || !Same(origin.__t__builder?.m_task, t.Target)) return true;
                Disarm();
                if (queued != null || replay != null || !t.Current() || t.Target.IsCompleted ||
                    action.Method?.Name != "Run" || !Compatible()) return true;
                var input = origin.__u__1?.m_task;
                if (input == null || !input.IsCompletedSuccessfully) return true;
                var args = input.Result;
                int n = args?.Length ?? 0;
                if (n < MinBatch || n > MaxBatch) return true;
                for (int i = 0; i < n; i++)
                {
                    var descriptor = args[i];
                    var info = descriptor?.Info;
                    if (descriptor?.Inventory == null || info?.Settings == null || info.Side != EPlayerSide.Savage ||
                        !Ordinary(info.Settings.Role)) return true;
                }
                var ctx = job.m_context;
                if (!SafeCapture(ctx)) return true;
                var c = new Work(job, origin, t.Target, t, args);
                var copy = ctx.CreateCopy();
                try { if (!SameContext(c, copy)) return true; }
                finally { copy.Dispose(); }
                if (!ready)
                {
                    var empty = Part(c, new Descs(0), true);
                    if (!empty.IsCompletedSuccessfully || empty.Result?.Length != 0 || t.Target.IsCompleted || origin.__1__state != 0)
                    {
                        disabled = true;
                        return true;
                    }
                    ready = true;
                }
                // Even an empty native probe may synchronously close or replace a raid.
                if (pending != null || queued != null || disabled || !installed || !t.Current() ||
                    t.Target.IsCompleted || !OriginIntact(c) || !CaptureIntact(c))
                {
                    Disarm();
                    return true;
                }
                queued = c;
                return false;
            }
            catch (Exception e)
            {
                disabled = true;
                Disarm();
                Warn("skipped response", e);
                return true;
            }
        }

        // Enter the native post-await branch on a private, completed input.
        // This branch maps descriptors in order and is never allowed to issue a
        // request. Do not resume or replay the original mapper after first use.
        static BotTask Part(Work c, Descs part, bool probe = false)
        {
            var b = Builder.Create();
            var expected = b.Task;
            var done = new InputTask(part);
            if (expected == null || expected.IsCompleted || Same(expected, c.Target) || !done.IsCompletedSuccessfully)
                throw new InvalidOperationException("Unexpected AI input");
            var machine = new Machine(0, b, c.Origin.conditions, c.Origin.__4__this, done.GetAwaiter());
            if (machine.__1__state != 0 || !Same(machine.__t__builder?.m_task, expected) ||
                !Same(machine.__u__1?.m_task, done) || !Same(done.Result, part))
                throw new InvalidOperationException("Unexpected AI mapper state");
            if (!probe) c.Started = true;
            machine.MoveNext();
            if (!expected.IsCompleted || machine.__1__state != -2 || !Same(machine.__t__builder?.m_task, expected))
                throw new InvalidOperationException("Incomplete AI mapper");
            return expected;
        }

        // A stop prefix closes admission before the owners themselves stop.
        // Only a still-live batch may drain. Check again after each native call
        // because it can synchronously trigger Stop, Begin or another request.
        static bool LiveBatch(Work c)
        {
            if (c.Target.IsCompleted) { c.Drain = disabled = true; return false; }
            bool owned = c.Scope.OwnersMatch();
            if (owned && c.Scope.Running()) return true;
            c.Drain = disabled = true;
            if (c.Error == null)
                c.Error = new Il2CppSystem.OperationCanceledException(owned ? "Local raid stopped." : "Local raid owner changed.");
            return false;
        }
        static bool OriginIntact(Work c) =>
            Same(c.Job.m_stateMachine?.TryCast<Machine>(), c.Origin) && c.Origin.__1__state == 0 &&
            Same(c.Origin.__t__builder?.m_task, c.Target) && Same(c.Origin.__u__1?.m_task, c.Awaited);
        static bool CaptureIntact(Work c) =>
            Same(c.Job.m_context, c.Capture) && c.Capture.isNewCapture && !c.Capture.isFlowSuppressed &&
            c.Capture._syncContext == null && c.Capture._syncContextNoFlow == null && SameContext(c, c.Capture);
        static void Reject(Work c)
        {
            c.Drain = disabled = true;
            if (c.Error == null)
                c.Error = new Il2CppSystem.InvalidOperationException("Local AI profile continuation changed.");
        }
        static void Commit(Il2CppSystem.Object unused)
        {
            var c = replay;
            if (c == null || c.Committing) return;
            c.Committing = true;
            try
            {
                // Do not touch an origin that now belongs to another task.
                if (Same(c.Origin.__t__builder?.m_task, c.Target))
                {
                    c.Origin.__u__1 = new InputAwaiter();
                    c.Origin.__1__state = -2;
                }
                if (c.Error != null) c.Final.SetException(c.Error);
                else c.Final.SetResult(c.Output);
            }
            catch (Exception e) { disabled = true; Warn("task completion", e); }
        }

        static void Failed(Work c, Exception e)
        {
            disabled = c.Drain = true;
            if (c.Started && c.Error == null)
                c.Error = new Il2CppSystem.InvalidOperationException("Local AI profile conversion interrupted.");
            Warn("disabled for this session", e);
        }

        static void Map(Work c, int count)
        {
            int start = c.Built;
            var part = new Descs(count);
            for (int i = 0; i < count; ++i) part[i] = c.Input[start+i];
            var t = Part(c, part);
            if (!t.IsCompletedSuccessfully)
            {
                c.Error = t.IsCanceled ? t.GetCancellationExceptionDispatchInfo()?.SourceException ?? new CancelTask(t)
                                       : t.Exception?.InnerException;
                if (c.Error == null) throw new InvalidOperationException("Missing native exception");
                c.Drain = true;
                return;
            }
            var result = t.Result;
            if (result?.Length != count) throw new InvalidOperationException("Invalid profile count");
            for (int i = 0; i < count; i++) c.Output[start+i] = result[i];
            c.Built = start + count;
        }

        // If a mapper changes thread-local data, complete the suffix before
        // leaving the active context. Never apply that side effect a second time.
        static void BuildChunk(Il2CppSystem.Object unused)
        {
            var c = calling;
            if (c == null || c.Committing) return;
            try
            {
                if (!LiveBatch(c)) return;
                if (!InOrigin(c))
                {
                    c.Drain = disabled = true;
                    if (c.Started) Reject(c);
                    return;
                }
                int remaining = c.Input.Length - c.Built;
                var rng = U.Random.state;
                Map(c, c.Drain ? remaining : Math.Min(remaining, c.Slice));
                var next = U.Random.state;
                if (!InOrigin(c) || rng.s0 != next.s0 || rng.s1 != next.s1 || rng.s2 != next.s2 || rng.s3 != next.s3)
                    c.Drain = disabled = true;
                if (c.Error == null && LiveBatch(c) && c.Drain && c.Built < c.Input.Length)
                {
                    if (!OriginIntact(c) || !Free(move) || !Free(map)) Reject(c);
                    else
                    {
                        Map(c, c.Input.Length - c.Built);
                        if (c.Error == null) LiveBatch(c);
                    }
                }
                if (c.Error != null || c.Built == c.Input.Length) CommitHere(c);
            }
            catch (Exception e)
            {
                Failed(c, e);
                // The final chunk is already running in the original capture.
                // Complete it here, before ExecutionContext.Run consumes it.
                if (c.Error != null) CommitHere(c);
            }
        }
        static void CommitHere(Work c)
        {
            if (c.Committing || c.Target.IsCompleted) return;
            if (queued == c) queued = null;
            replay = c;
            try { Commit(null); }
            finally { replay = null; }
        }

        // Only an unstarted job can return to its original callback. A fault
        // or cancellation carries the native exception object to that same task.
        static void Finish(Work c)
        {
            if (queued == c) queued = null;
            bool replayed = false;
            try
            {
                if (!c.Target.IsCompleted && !c.Committing)
                {
                    replay = c;
                    if (!c.Started && c.Error == null && LiveBatch(c))
                    {
                        if (OriginIntact(c) && CaptureIntact(c))
                        {
                            replayed = true;
                            c.Job.Run();
                            return;
                        }
                        Reject(c);
                    }
                    if (c.Built != c.Input.Length && c.Error == null) Reject(c);
                    if (CaptureIntact(c))
                        Context.Run(c.Capture, complete, null, true);
                    else
                    {
                        // No second Run on a consumed or replaced capture.
                        Reject(c);
                        Commit(null);
                    }
                }
            }
            catch (Exception e) { Failed(c, e); }
            finally
            {
                replay = null;
                if (!replayed)
                {
                    try { c.Capture.Dispose(); }
                    catch (Exception e) { Warn("releasing context", e); }
                }
                if (!c.Target.IsCompleted)
                {
                    disabled = true;
                    try
                    {
                        if (!c.Committing)
                        {
                            if (c.Error == null) Reject(c);
                            // Run itself may have failed before invoking its delegate.
                            replay = c;
                            try { Commit(null); }
                            finally { replay = null; }
                        }
                        if (!c.Target.IsCompleted)
                        {
                            var cancellation = c.Error?.TryCast<Il2CppSystem.OperationCanceledException>();
                            if (cancellation != null) c.Target.TrySetCanceled(cancellation.CancellationToken, c.Error);
                            else if (c.Error == null && c.Built == c.Input.Length) c.Target.TrySetResult(c.Output);
                            else c.Target.TrySetException(c.Error ?? new Il2CppSystem.InvalidOperationException("Invalid AI response"));
                        }
                    }
                    catch (Exception e) { Warn("unable to resolve task", e); }
                }
            }
        }

        // Target about 0.85 s at the observed update rate. Reserve the original
        // context for the last slice, so decide the size exactly once, before Run.
        // A hitch must not turn the unfinished tail into another unbounded frame.
        // Stop/owner changes and mapper side effects still take the immediate path.
        static int NextSlice(Work c, long now)
        {
            long interval = now - c.LastTick;
            c.LastTick = now;
            if (c.Built == 0 || interval <= 0) return MinSlice;
            interval = Math.Min(Stopwatch.Frequency / 10, interval);
            c.StepTicks = c.StepTicks == 0 ? interval : (3 * c.StepTicks + interval) / 4;
            long left = Stopwatch.Frequency * 85 / 100 - (now - c.Begin);
            if (left <= 0) return MaxSlice;
            int frames = 1 + (int)(left / Math.Max(1L, c.StepTicks));
            int need = (c.Input.Length - c.Built + frames - 1) / frames;
            return Math.Max(MinSlice, Math.Min(MaxSlice, need));
        }

        static void Pump(Work c)
        {
            if (queued != c || calling != null || replay != null) return;
            try
            {
                if (c.Target.IsCompleted) { queued = null; disabled = true; return; }
                // Normally the synchronous Stop/Dispose prefixes drain the work
                // before anything detaches. Never run an old conversion in a new world.
                if (!LiveBatch(c)) { Finish(c); return; }
                if (!OriginIntact(c) || !CaptureIntact(c))
                {
                    Reject(c);
                    Finish(c);
                    return;
                }
                if (!Free(move) || !Free(map) || !Free(run))
                {
                    // A new owner can observe different mapper invocation counts.
                    if (c.Started) { Reject(c); Finish(c); return; }
                    disabled = c.Drain = true;
                }
                if (!accepting || disabled ||
                    (Il2CppSystem.Threading.Thread.CurrentThread.m_ExecutionContext?._localChangeNotifications?.Count ?? 0) != 0)
                    c.Drain = true;
                if (c.Drain && !c.Started) { Finish(c); return; }
                if (c.Last == Frame && !c.Drain) return;
                c.Last = Frame;
                int from = c.Built;
                calling = c;
                try
                {
                    c.Slice = NextSlice(c, Now);
                    bool last = c.Drain || c.Input.Length - from <= c.Slice;
                    var ctx = last ? c.Capture : c.Capture.CreateCopy();
                    try { Context.Run(ctx, stage, null, true); }
                    finally { if (!last) ctx.Dispose(); }
                }
                finally { calling = null; }
                if (c.Built == from && !c.Drain) throw new InvalidOperationException("AI mapping stalled");
            }
            catch (Exception e) { Failed(c, e); }
            if (c.Drain || c.Committing || c.Built == c.Input.Length) Finish(c);
        }

        internal static void Tick()
        {
            if (!tried) { Install(); return; }
            if (!installed || !Main || calling != null || replay != null) return;
            var t = pending;
            if (t != null)
                try
                {
                    if (disabled || t.Target.IsCompleted || (Now - t.Issued) > Stopwatch.Frequency * 15L || !t.Current())
                        Disarm();
                }
                catch { Disarm(); }
            if (queued != null) Pump(queued);
        }
    }
}
