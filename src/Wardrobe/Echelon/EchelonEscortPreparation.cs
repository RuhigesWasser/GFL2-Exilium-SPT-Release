using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Comfort.Common;
using Diz.Jobs;
using EFT;
using EFT.InventoryLogic;
using Newtonsoft.Json;
using SPT.Common.Http;
using NativeCancellation = Il2CppSystem.Threading.CancellationTokenSource;

namespace Gfl2.Destroyer
{
    internal sealed partial class EchelonRaidManager
    {
        private EscortPreparation pendingPreparation;
        private NativeCancellation nativeRaidTasks;
        private bool escortRaidStopped;

        // ActivateBot's native callback can outlive the task returned by the
        // creator. Its token belongs to the raid, not to a single submission.
        private void CancelNativeRaidTasks()
        {
            escortOwnerChanged = false;
            var source = nativeRaidTasks;
            nativeRaidTasks = null;
            if (source == null) return;
            try { source.Cancel(); } catch { }
            try { source.Dispose(); } catch { }
        }

        private sealed class EscortPreparation
        {
            internal bool InHandoff;
            internal AbstractGame Game;
            internal Player Commander;
            internal string ProfileId;
            internal string Location;
            internal List<EchelonSlotPayload> Slots;
            internal Task<List<(EchelonGeneratedMemberDto Dto, Profile Profile)>> Loading;

            internal bool SameOwner(Player player) =>
                IsLiveObject(Game) && Singleton<AbstractGame>.Instantiated && Gfl2Ref.Same(Game, Singleton<AbstractGame>.Instance) &&
                IsLiveObject(Commander) && IsLiveObject(player) && Gfl2Ref.Same(Commander, player) &&
                ProfileId == player.ProfileId;

            internal bool SameSession(Player player, string location) =>
                SameOwner(player) && string.Equals(Location, location, StringComparison.OrdinalIgnoreCase);

            internal bool Matches(Player player, string location, List<EchelonSlotPayload> slots) =>
                SameSession(player, location) && EchelonSlotPayload.SameRoster(Slots, slots);
        }

        // Tick drains the dispatcher before checking world ownership. Keep a signal
        // for the observer if a handoff finishes during that window and drops its task.
        private bool escortOwnerChanged;

        private bool OwnsPreparation(EscortPreparation request, GameWorld world, CancellationToken token) =>
            !token.IsCancellationRequested && ReferenceEquals(pendingPreparation, request) &&
            IsLiveObject(world) && request.SameOwner(world.MainPlayer);

        // A retained IL2CPP wrapper can outlive its underlying Unity object.
        internal static bool IsLiveObject(UnityEngine.Object value) =>
            !ReferenceEquals(value, null) && !value.WasCollected && value.m_CachedPtr != IntPtr.Zero;

        private static bool IsEscortGameActive(bool allowLoading = true)
        {
            if (!Singleton<AbstractGame>.Instantiated || !IsLiveObject(Singleton<AbstractGame>.Instance)) return false;
            var status = Singleton<AbstractGame>.Instance.Status;
            return status == GameStatus.Started || (allowLoading &&
                (status == GameStatus.Running || status == GameStatus.Runned || status == GameStatus.Starting));
        }

        private static bool CanPrepareEscorts(GameWorld world, Player player) =>
            IsLiveObject(player) && !player._gameSessionEndWasCalled && player.Side != EPlayerSide.Savage && !string.IsNullOrEmpty(player.ProfileId) &&
            !string.IsNullOrEmpty(world.LocationId) && Singleton<ObjectsFactory>.Instantiated && IsEscortGameActive();

        private bool CurrentEscortRaid(GameWorld world, Player commander, CancellationToken token,
            string location = null, BotSpawner spawner = null, bool allowLoading = false) =>
            !token.IsCancellationRequested && IsEscortGameActive(allowLoading) && IsLiveObject(world) && Gfl2Ref.Same(currentWorld, world) &&
            Singleton<GameWorld>.Instantiated && Gfl2Ref.Same(Singleton<GameWorld>.Instance, world) &&
            IsLiveObject(commander) && Gfl2Ref.Same(world.MainPlayer, commander) && !commander._gameSessionEndWasCalled &&
            commander.Side != EPlayerSide.Savage && commander.HealthController?.IsAlive == true &&
            (location == null || string.Equals(location, world.LocationId, StringComparison.OrdinalIgnoreCase)) &&
            (ReferenceEquals(spawner, null) || (!spawner.WasCollected && Singleton<IBotGame>.Instantiated &&
                Gfl2Ref.Same(spawner, Singleton<IBotGame>.Instance?.BotsController?.BotSpawner)));

        private bool TryObserveEscortWorld(GameWorld world, out bool newWorld)
        {
            // Keep the active roster for session-end loot settlement. If EFT
            // later reuses this world, start afresh even on the same map.
            newWorld = false;
            if ((raidCts != null || escortRaidStopped) && !IsEscortGameActive())
            {
                if (raidCts != null) CancelSpawnTasks();
                escortRaidStopped = true;
                return false;
            }
            newWorld = escortRaidStopped || !IsLiveObject(currentWorld) || !Gfl2Ref.Same(currentWorld, world) ||
                (spawnTriggeredForWorld && raidCts != null && Singleton<AbstractGame>.Instance.Status != GameStatus.Started);
            escortRaidStopped = false;
            if (!newWorld && (escortOwnerChanged || (pendingPreparation != null &&
                !pendingPreparation.SameSession(world.MainPlayer, world.LocationId))))
            {
                CancelSpawnTasks();
                raidLiveSince = -1f;
                spawnTriggeredForWorld = false;
            }
            return true;
        }

        internal static bool TryGetTransitCommander(out Player commander)
        {
            commander = null;
            var manager = activeInstance;
            if (manager?.raidCts == null || !manager.spawnTriggeredForWorld || manager.escortRaidStopped ||
                EchelonRuntime.LootSettledForCurrentRaid || !IsLiveObject(manager.currentWorld)) return false;
            commander = manager.currentWorld.MainPlayer;
            return manager.CurrentEscortRaid(manager.currentWorld, commander, manager.raidCts.Token);
        }

        private void BeginEscortPreparation(GameWorld world, Player commander, CancellationToken token)
        {
            try
            {
                var slots = BuildRequestedSlots(commander);
                if (slots.Count == 0 || token.IsCancellationRequested) return;
                pendingPreparation = new EscortPreparation
                {
                    Game = Singleton<AbstractGame>.Instance,
                    Commander = commander,
                    ProfileId = commander.ProfileId,
                    Location = world.LocationId,
                    Slots = slots
                };
                // Publish the generation even when the response completes inline.
                pendingPreparation.Loading = PrepareEscortsAsync(world, commander, world.LocationId, slots, true, token);
            }
            catch (Exception error)
            {
                Rendering.Plugin.Log?.LogWarning("[GFL2-Echelon] Early preparation skipped: " + error.GetBaseException().Message);
            }
        }

        // Bound only the managed poll. ActivateBot may complete before its native
        // callback runs. The callback keeps its own profile/seat and raid token,
        // and only that callback can reserve an in-progress spawn slot.
        private static async Task AwaitEscortSeatAsync(Il2CppSystem.Threading.Tasks.Task task,
            CancellationToken token, int timeoutMs = 30000)
        {
            token.ThrowIfCancellationRequested();
            if (task == null) throw new InvalidOperationException("Missing escort task.");
            using var wait = CancellationTokenSource.CreateLinkedTokenSource(token);
            wait.CancelAfter(timeoutMs);
            try
            {
                await WardrobeIl2CppCompat.AwaitIl2CppTask(task, wait.Token);
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested && wait.IsCancellationRequested)
            {
                throw new TimeoutException($"No completion after {timeoutMs} ms. Continuing without resubmitting this seat.");
            }
        }

        private static Profile CreateEscortProfile(EchelonGeneratedMemberDto dto, bool applyGrowth)
        {
            var descriptor = WardrobeIl2CppCompat.ParseEftJson<ProfileDescriptor>(dto.profileJson);
            if (descriptor == null) return null;
            if (descriptor.Info != null)
            {
                descriptor.Info.MemberCategory = EMemberCategory.UniqueId;
                descriptor.Info.SelectedMemberCategory = EMemberCategory.UniqueId;
            }
            if (applyGrowth) EchelonRuntime.PrepareGrowthProfile?.Invoke(descriptor, dto.dollId);
            // Keep the DTO and all network identifiers in the original language.
            if (ExiliumLanguage.Active && !string.IsNullOrEmpty(dto.nickname) && descriptor.Info?.Nickname == dto.nickname)
                descriptor.Info.Nickname = ExiliumLanguage.Display(dto.nickname);

            var profile = new Profile(descriptor);
            CustomizationFallback.SanitizeProfile(profile);
            return profile;
        }

        private static void CollectEscortResources(Profile profile, List<ResourceKey> resources)
        {
            var paths = profile.GetAllPrefabPaths(false);
            if (paths != null)
            {
                // Keep the same per-profile snapshot without two extra IL2CPP enumerations.
                var keys = new List<ResourceKey>(64);
                using var it = paths.GetEnumerator();
                while (it.MoveNext())
                {
                    var key = it.Current;
                    if (key != null) keys.Add(key);
                }
                if (keys.Count > 0)
                {
                    CustomizationFallback.FilterEscortResources(keys);
                    resources.AddRange(keys);
                }
            }
            try { EchelonRuntime.CollectExtraPreloadResourceKeys?.Invoke(profile, resources); }
            catch (Exception ex) { Rendering.Plugin.Log?.LogWarning("[GFL2-Echelon] Extra resources skipped: " + ex.Message); }
        }

        // During loading, do not bind a player, claim a seat, freeze the live
        // squad, or touch AI limits. All of these depend on the final roster.
        private async Task<List<(EchelonGeneratedMemberDto Dto, Profile Profile)>> PrepareEscortsAsync(
            GameWorld world, Player commander, string location, List<EchelonSlotPayload> slots,
            bool allowLobby, CancellationToken token)
        {
            try
            {
                var requestOwner = pendingPreparation;
                var timer = Stopwatch.StartNew();
                var response = allowLobby ? LobbyBridge?.TryConsumePreparedRaid(commander.ProfileId, location, slots) : null;
                bool fromLobby = response != null;
                Rendering.Plugin.Log?.LogInfo($"[GFL2-Echelon] Preparing {slots.Count} seats on {location} from {(fromLobby ? "lobby" : "server")}.");
                if (!fromLobby)
                {
                    var request = new EchelonPreparePayload { location = location, slots = slots.ToArray() };
                    request.demoTier = slots[0].presetTier;
                    string json = await RequestHandler.PostJsonAsync("/character-appearance/v1/echelon/prepare-raid",
                        JsonConvert.SerializeObject(request));
                    token.ThrowIfCancellationRequested();
                    response = string.IsNullOrEmpty(json) ? null : JsonConvert.DeserializeObject<EchelonPrepareResponse>(json);
                    await SwitchToMainThread();
                }
                if (!CurrentEscortRaid(world, commander, token, location, allowLoading: true)) return null;
                if (requestOwner != null && !OwnsPreparation(requestOwner, world, token)) return null;
                if (response?.members == null || response.members.Length == 0)
                {
                    Rendering.Plugin.Log?.LogWarning("[GFL2-Echelon] No prepared members: " + (response?.error ?? "empty roster"));
                    return null;
                }

                var factory = Singleton<ObjectsFactory>.Instantiated ? Singleton<ObjectsFactory>.Instance : null;
                if (factory == null) return null;
                var resources = new List<ResourceKey>(64);
                var result = new List<(EchelonGeneratedMemberDto Dto, Profile Profile)>(slots.Count);
                // No echo means a legacy server that always equips tier 3. Keep the complete squad on that tier.
                int confirmedTier = DemoEscortRoster.NormalizeTier(response.demoTier);
                if (confirmedTier != slots[0].presetTier)
                {
                    if (confirmedTier != DemoEscortRoster.DefaultTier) return null;
                    Rendering.Plugin.Log?.LogWarning("[GFL2-Echelon] Server did not confirm tier 5. Using tier 3 for this raid.");
                }
                foreach (var slot in slots)
                {
                    var dto = Array.Find(response.members, m => m != null && m.seat == slot.seat &&
                        m.dollId == slot.dollId && !string.IsNullOrEmpty(m.profileJson));
                    if (dto == null) continue;
                    dto.preparedTier = confirmedTier;
                    try
                    {
                        var profile = CreateEscortProfile(dto, false);
                        if (profile == null || string.IsNullOrEmpty(profile.Id) || profile.Id == commander.ProfileId ||
                            (!string.IsNullOrEmpty(dto.profileId) && profile.Id != dto.profileId) ||
                            result.Exists(entry => entry.Profile.Id == profile.Id)) continue;
                        CollectEscortResources(profile, resources);
                        result.Add((dto, profile));
                    }
                    catch (Exception ex)
                    {
                        Rendering.Plugin.Log?.LogWarning($"[GFL2-Echelon] Failed loading seat {slot.seat}: {ex.GetBaseException().Message}");
                    }
                }
                if (result.Count == 0 || token.IsCancellationRequested) return null;
                var keys = resources.Where(k => k != null && !string.IsNullOrEmpty(k.path))
                    .GroupBy(k => k.path, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToArray();
                if (keys.Length != 0)
                {
                    var distinct = WardrobeIl2CppCompat.ToIl2CppList(keys);
                    nativeRaidTasks ??= new NativeCancellation();
                    Rendering.Plugin.Log?.LogInfo($"[GFL2-Echelon] Roster ready on {location} after {timer.ElapsedMilliseconds} ms. Loading {keys.Length} resources.");
                    // EFT may still be initializing a shared pool on the Unity thread.
                    // Immediate keeps ExpandPool retrying inline and starves that initialization.
                    var load = factory.LoadBundlesAndCreatePools(ObjectsFactory.PoolsCategory.Raid,
                        ObjectsFactory.AssemblyType.Local,
                        distinct.Cast<Il2CppSystem.Collections.Generic.ICollection<ResourceKey>>(),
                        JobYieldPriority.General, null, nativeRaidTasks.Token);
                    await WardrobeIl2CppCompat.AwaitIl2CppTask(load, token);
                    await SwitchToMainThread();
                }
                if (!CurrentEscortRaid(world, commander, token, location, allowLoading: true)) return null;
                if (requestOwner != null && !OwnsPreparation(requestOwner, world, token)) return null;
                Rendering.Plugin.Log?.LogInfo($"[GFL2-Echelon] Prepared {result.Count} escorts on {location} from {(fromLobby ? "lobby" : "server")} in {timer.ElapsedMilliseconds} ms.");
                return result;
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { return null; }
            catch (Exception ex)
            {
                Rendering.Plugin.Log?.LogWarning("[GFL2-Echelon] Could not prepare escorts: " + ex.GetBaseException().Message);
                return null;
            }
        }

        private async Task<List<(EchelonGeneratedMemberDto Dto, Profile Profile)>> ReadyEscortsAsync(
            GameWorld world, Player commander, string location, CancellationToken token)
        {
            var early = pendingPreparation;
            if (token.IsCancellationRequested || escortOwnerChanged ||
                (early != null && (early.InHandoff || early.Loading == null))) return null;
            if (early == null && !CurrentEscortRaid(world, commander, token, location)) return null;
            // Use the preparation object itself as the generation. A retry or a
            // direct request must remain observable until the final continuation.
            var lease = early ?? new EscortPreparation
            {
                Game = Singleton<AbstractGame>.Instance, Commander = commander,
                ProfileId = commander.ProfileId, Location = location
            };
            lease.InHandoff = true;
            pendingPreparation = lease;
            try
            {
                // The server records its last generated squad. Finish an in-flight
                // request before issuing a replacement for a changed loadout.
                var prepared = early != null ? await early.Loading : null;
                await SwitchToMainThread();
                if (!OwnsPreparation(lease, world, token)) return null;
                if (!CurrentEscortRaid(world, commander, token, location) || !ShouldSpawnOnThisMachine()) return null;

                var slots = BuildRequestedSlots(commander);
                if (slots.Count == 0) return null;
                if (early == null || prepared == null || prepared.Count != slots.Count || !early.Matches(commander, location, slots))
                {
                    // When a stale map snapshot was rejected, observe the requested map during the retry.
                    lease.Location = location;
                    prepared = await PrepareEscortsAsync(world, commander, location, slots, early == null, token);
                    await SwitchToMainThread();
                    if (!OwnsPreparation(lease, world, token)) return null;
                    if (prepared == null || !CurrentEscortRaid(world, commander, token, location)) return null;
                }

                // Growth profiles are refreshed at OnRaidStarted, potentially after
                // preloading. Never apply the previous raid's HP, skills or squad keys.
                var growth = EchelonRuntime.WaitForGrowthProfiles?.Invoke();
                if (growth != null) await growth.WaitAsync(token);
                await SwitchToMainThread();
                if (!OwnsPreparation(lease, world, token)) return null;
                if (!CurrentEscortRaid(world, commander, token, location) || !ShouldSpawnOnThisMachine()) return null;
                var latest = BuildRequestedSlots(commander);
                if (!EchelonSlotPayload.SameRoster(slots, latest))
                {
                    // MCS may register a bot while the last resource request is pending. Keep only
                    // the unchanged seats of a strict subset, never a different tier, kit or doll.
                    if (latest.Count == 0 || latest.Count >= slots.Count ||
                        latest.Exists(seat => !slots.Exists(seat.Matches))) return null;
                    prepared = prepared.Where(entry => latest.Exists(seat => seat.seat == entry.Dto.seat)).ToList();
                }

                // Commit the preset on the main thread only after all asynchronous roster checks pass.
                if (prepared.Count == 0) return null;
                DemoFrame.BeginRaid(prepared[0].Dto.preparedTier);
                try { EchelonRuntime.PrepareSquadRoster?.Invoke(prepared.Select(p => p.Dto.dollId).ToList()); }
                catch (Exception ex) { Rendering.Plugin.Log?.LogWarning("[GFL2-Echelon] PrepareSquadRoster warning: " + ex.Message); }

                if (EchelonRuntime.PrepareGrowthProfile != null)
                {
                    var refreshed = new List<(EchelonGeneratedMemberDto Dto, Profile Profile)>(prepared.Count);
                    foreach (var (dto, original) in prepared)
                    {
                        try
                        {
                            var profile = CreateEscortProfile(dto, true);
                            if (profile != null && profile.Id == original.Id) refreshed.Add((dto, profile));
                        }
                        catch (Exception ex)
                        {
                            Rendering.Plugin.Log?.LogWarning($"[GFL2-Echelon] Skipping seat {dto.seat} after growth refresh: {ex.GetBaseException().Message}");
                        }
                    }
                    return refreshed.Count == 0 ? null : refreshed;
                }
                return prepared;
            }
            finally
            {
                await SwitchToMainThread();
                lease.InHandoff = false;
                if (ReferenceEquals(pendingPreparation, lease))
                {
                    pendingPreparation = null;
                    escortOwnerChanged = !token.IsCancellationRequested && IsLiveObject(world) &&
                        (!lease.SameOwner(world.MainPlayer) ||
                         !string.Equals(location, world.LocationId, StringComparison.OrdinalIgnoreCase));
                }
            }
        }

        private static void ActivatePreparedEscort(BotSpawner spawner, BotOwner bot, BotCreationData data,
            Il2CppSystem.Action<BotOwner> onActivated)
        {
            // The creator's task can complete before this callback arrives.
            // Only the native activation consumes an in-progress spawn slot.
            int before = spawner._inSpawnProcess;
            spawner._inSpawnProcess = checked(before + 1);
            try
            {
                spawner.ActivateBotCallback(bot, data, onActivated, false, Il2CppSystem.Diagnostics.Stopwatch.StartNew());
            }
            catch
            {
                // A failing OnBotCreated subscriber may interrupt EFT before its decrement.
                int current = spawner._inSpawnProcess;
                if (current > before) spawner._inSpawnProcess = current - 1;
                throw;
            }
        }
    }
}
