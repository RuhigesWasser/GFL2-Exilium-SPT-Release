using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using ChatShared;
using Comfort.Common;
using Diz.Binding;
using EFT;
using EFT.InventoryLogic;
using EFT.UI;
using EFT.UI.Matchmaker;
using HarmonyLib;
using Newtonsoft.Json;
using SPT.Common.Http;
using UI.Matchmaker.Group;
using UnityEngine;

namespace Gfl2.Destroyer
{
    internal sealed class EchelonLobbyGroupBridge : IDisposable
    {
        internal const int BaseEchelonAid = 8829100;
        private const string FriendMongoPrefix = "67f0ec00000000000";

        private static EchelonLobbyGroupBridge activeBridge;

        private static EftFieldBinding ScreenMatchmakerField => EftReflectionBindings.ScreenMatchmakerField;
        private static EftFieldBinding ScreenSessionField => EftReflectionBindings.ScreenSessionField;
        private static EftFieldBinding ScreenProfileField => EftReflectionBindings.ScreenProfileField;
        private static EftFieldBinding ScreenRaidSettingsField => EftReflectionBindings.ScreenRaidSettingsField;
        private static EftFieldBinding ScreenAcceptButtonField => EftReflectionBindings.ScreenAcceptButtonField;
        private static EftFieldBinding ControllerCurrentPlayerField => EftReflectionBindings.ControllerCurrentPlayerField;
        private static MethodInfo ControllerGetGroupStatusMethod => EftReflectionBindings.ControllerGetGroupStatusMethod;
        private static EftFieldBinding MenuOperationMatchmakerField => EftReflectionBindings.MenuOperationMatchmakerField;
        private static EftFieldBinding TarkovAppRaidSettingsField => EftReflectionBindings.TarkovAppRaidSettingsField;
        private static EftFieldBinding TarkovAppMenuOperationField => EftReflectionBindings.TarkovAppMenuOperationField;

        internal sealed class PreparedMemberEntry
        {
            public int Seat;
            public int Aid;
            public EchelonGeneratedMemberDto Dto;
            public Profile Profile;
            public GroupPlayer GroupMember;
            public GroupPlayer ReadyListMember;
            public RaidPlayer RaidMember;
            private string lastDisplayName;

            // The same prepared squad can be reused after switching languages.
            // Refresh only its UI copies, retaining custom names and the original DTO.
            internal void RefreshDisplayName()
            {
                string source = Dto?.nickname;
                if (string.IsNullOrEmpty(source)) return;
                string previous = lastDisplayName ?? source;
                string display = ExiliumLanguage.Display(source);
                if (previous == display) return;

                void UpdateName(JsonType.PlayerInfo info)
                {
                    if (info == null) return;
                    if (info.Nickname == previous) info.Nickname = display;
                    if (info.SavageNickname == previous) info.SavageNickname = display;
                }
                UpdateName(GroupMember?.Info);
                UpdateName(GroupMember?.PlayerVisualRepresentation?.Info);
                UpdateName(ReadyListMember?.Info);
                UpdateName(ReadyListMember?.PlayerVisualRepresentation?.Info);
                UpdateName(RaidMember?.Info);
                UpdateName(RaidMember?.PlayerVisualRepresentation?.Info);
                lastDisplayName = display;
            }
        }

        private readonly EchelonRaidManager manager;
        private readonly object cacheLock = new object();

        private MatchMakerAcceptScreen currentLobbyScreen;
        private IEftSession currentSession;
        private CancellationTokenSource lobbyPrepCts;
        private volatile bool suppressLobbyGroupInjection;

        private string cachedLocationId = "";
        private string cachedAllAssignedSig = "";
        private float cachedAtUnscaledTime = -999f;
        private readonly List<PreparedMemberEntry> cachedPreparedEntries = new List<PreparedMemberEntry>(4);
        private RaidPlayer cachedCommanderRaidPlayer;

        internal EchelonLobbyGroupBridge(EchelonRaidManager raidManager)
        {
            manager = raidManager;
            activeBridge = this;
        }

        public void Dispose()
        {
            CancelLobbyPrep();
            currentLobbyScreen = null;
            currentSession = null;
            if (Gfl2Ref.Same(activeBridge, this))
                activeBridge = null;
        }

        private void CancelLobbyPrep()
        {
            if (lobbyPrepCts != null)
            {
                try { lobbyPrepCts.Cancel(); lobbyPrepCts.Dispose(); } catch { }
                lobbyPrepCts = null;
            }
        }

        internal static bool TryParseEchelonAid(string accountId, out int seat)
        {
            seat = 0;
            if (string.IsNullOrEmpty(accountId)) return false;
            if (!int.TryParse(accountId.Trim(), out int parsed)) return false;
            int offset = parsed - BaseEchelonAid;
            if (offset >= 1 && offset <= WardrobeAssignments.EscortSeats)
            {
                seat = offset;
                return true;
            }
            return false;
        }

        internal static bool IsEchelonFriendId(string id)
        {
            return !string.IsNullOrEmpty(id) && id.StartsWith(FriendMongoPrefix, StringComparison.OrdinalIgnoreCase);
        }

        internal void InstallPatches(Harmony harmony)
        {
            if (harmony == null) return;

            TryPatch(harmony,
                AccessTools.DeclaredMethod(typeof(FriendListInvitePlayerPanel), nameof(FriendListInvitePlayerPanel.Show)),
                prefix: new HarmonyMethod(typeof(EchelonLobbyGroupBridge), nameof(OnFriendListPanelShowPrefix)));

            TryPatch(harmony,
                AccessTools.DeclaredMethod(typeof(EftClientBackendSession), nameof(EftClientBackendSession.GetGroupStatus)),
                prefix: new HarmonyMethod(typeof(EchelonLobbyGroupBridge), nameof(OnGetGroupStatusPrefix)));

            TryPatch(harmony,
                AccessTools.DeclaredMethod(typeof(ClientBackendSession), nameof(ClientBackendSession.GetRaidReadyStatus)),
                prefix: new HarmonyMethod(typeof(EchelonLobbyGroupBridge), nameof(OnGetRaidReadyStatusPrefix)));

            TryPatch(harmony,
                AccessTools.DeclaredMethod(typeof(ClientBackendSession), nameof(ClientBackendSession.SendGroupInvite)),
                prefix: new HarmonyMethod(typeof(EchelonLobbyGroupBridge), nameof(OnSendGroupInvitePrefix)));

            TryPatch(harmony,
                AccessTools.DeclaredMethod(typeof(ClientBackendSession), nameof(ClientBackendSession.RemovePlayerFromGroup)),
                prefix: new HarmonyMethod(typeof(EchelonLobbyGroupBridge), nameof(OnRemovePlayerFromGroupPrefix)));

            TryPatch(harmony,
                AccessTools.DeclaredMethod(typeof(ClientBackendSession), nameof(ClientBackendSession.DisbandRaidGroup)),
                prefix: new HarmonyMethod(typeof(EchelonLobbyGroupBridge), nameof(OnDisbandRaidGroupPrefix)));

            TryPatch(harmony,
                AccessTools.Method(typeof(MatchMakerAcceptScreen), nameof(MatchMakerAcceptScreen.Show),
                    new[] { typeof(IEftSession), typeof(RaidSettings), typeof(RaidSettings) }),
                postfix: new HarmonyMethod(typeof(EchelonLobbyGroupBridge), nameof(OnMatchMakerAcceptShowPostfix)));

            TryPatch(harmony,
                AccessTools.DeclaredMethod(typeof(MatchMakerAcceptScreen), nameof(MatchMakerAcceptScreen.MatchingAvailabilityChanged)),
                prefix: new HarmonyMethod(typeof(EchelonLobbyGroupBridge), nameof(OnMatchingAvailabilityChangedPrefix)),
                postfix: new HarmonyMethod(typeof(EchelonLobbyGroupBridge), nameof(OnMatchingAvailabilityChangedPostfix)));

            TryPatch(harmony,
                AccessTools.DeclaredMethod(typeof(MatchMakerAcceptScreen), nameof(MatchMakerAcceptScreen.RaidReadyStatusChangedHandler)),
                prefix: new HarmonyMethod(typeof(EchelonLobbyGroupBridge), nameof(OnRaidReadyStatusChangedPrefix)));

            // IL2CPP inlines MatchMakerAcceptScreen.GameStart() into _Awake_b__33_0() and
            // TarkovApplication.OnReadyToStartMatchingAsync() into Method_Private_Void_PDM_0().
            TryPatch(harmony,
                AccessTools.DeclaredMethod(typeof(MatchMakerAcceptScreen), "_Awake_b__33_0"),
                prefix: new HarmonyMethod(typeof(EchelonLobbyGroupBridge), nameof(OnMatchMakerGameStartPrefix)));

            TryPatch(harmony,
                AccessTools.DeclaredMethod(typeof(MatchMakerAcceptScreen), nameof(MatchMakerAcceptScreen.Close)),
                prefix: new HarmonyMethod(typeof(EchelonLobbyGroupBridge), nameof(OnMatchMakerAcceptClosePrefix)));

            TryPatch(harmony,
                AccessTools.DeclaredMethod(typeof(MatchmakerOperation), nameof(MatchmakerOperation.ShowMatchmakerAcceptScreen)),
                prefix: new HarmonyMethod(typeof(EchelonLobbyGroupBridge), nameof(OnMatchmakerShowAcceptScreenPrefix)));

            TryPatch(harmony,
                AccessTools.DeclaredMethod(typeof(MatchmakerOperation), nameof(MatchmakerOperation.OnReadyPressed)),
                prefix: new HarmonyMethod(typeof(EchelonLobbyGroupBridge), nameof(OnMatchmakerStartMatchingPrefix)));

            TryPatch(harmony,
                AccessTools.DeclaredMethod(typeof(MatchmakerOperation), nameof(MatchmakerOperation.Ready), new[] { typeof(bool) }),
                prefix: new HarmonyMethod(typeof(EchelonLobbyGroupBridge), nameof(OnMatchmakerStartMatchingPrefix)));

            TryPatch(harmony,
                AccessTools.DeclaredMethod(typeof(TarkovApplication), "Method_Private_Void_PDM_0"),
                prefix: new HarmonyMethod(typeof(EchelonLobbyGroupBridge), nameof(OnTarkovAppReadyToStartMatchingPrefix)));

            var partyShow = AccessTools.DeclaredMethod(typeof(PartyInfoPanel), nameof(PartyInfoPanel.Show));
            if (partyShow != null)
            {
                var lowPrioPrefix = new HarmonyMethod(typeof(EchelonLobbyGroupBridge), nameof(OnPartyInfoPanelShowPrefix))
                {
                    priority = Priority.Low
                };
                TryPatch(harmony, partyShow, prefix: lowPrioPrefix);
            }

            var translit = AccessTools.DeclaredMethod(typeof(Transliteration), nameof(Transliteration.Transliterate), new[] { typeof(string) });
            if (translit != null)
            {
                TryPatch(harmony, translit,
                    prefix: new HarmonyMethod(typeof(EchelonLobbyGroupBridge), nameof(OnTransliterateNullGuardPrefix)));
            }
        }

        private static void TryPatch(Harmony harmony, MethodBase target, HarmonyMethod prefix = null, HarmonyMethod postfix = null)
        {
            if (target == null) return;
            try
            {
                harmony.Patch(target, prefix: prefix, postfix: postfix);
            }
            catch (Exception e)
            {
                Rendering.Plugin.Log?.LogWarning("[GFL2-Echelon] Optional lobby hook skipped (" + target.DeclaringType?.Name + "." + target.Name + "): " + e.GetBaseException().Message);
            }
        }

        internal EchelonPrepareResponse TryConsumePreparedRaid(string locationId, List<EchelonSlotPayload> activeSlots)
        {
            if (activeSlots == null || activeSlots.Count == 0)
                return null;

            lock (cacheLock)
            {
                if (cachedPreparedEntries.Count == 0)
                    return null;
                if (Time.unscaledTime - cachedAtUnscaledTime > 900f)
                    return null;
                if (!string.IsNullOrEmpty(locationId) &&
                    !string.IsNullOrEmpty(cachedLocationId) &&
                    !string.Equals(locationId, cachedLocationId, StringComparison.OrdinalIgnoreCase))
                {
                    return null;
                }

                var matchedDtos = new List<EchelonGeneratedMemberDto>(activeSlots.Count);
                for (int i = 0; i < activeSlots.Count; i++)
                {
                    var req = activeSlots[i];
                    var found = cachedPreparedEntries.FirstOrDefault(e =>
                        e != null &&
                        e.Seat == req.seat &&
                        string.Equals(e.Dto?.dollId, req.dollId, StringComparison.OrdinalIgnoreCase));
                    if (found?.Dto == null)
                        return null;
                    matchedDtos.Add(found.Dto);
                }

                return new EchelonPrepareResponse
                {
                    protocol = 1,
                    members = matchedDtos.ToArray()
                };
            }
        }

        // ===================== FRIENDS LIST SYNC =====================
        private List<UpdatableChatMember> BuildAssignedFriendMembers(Profile commanderProfile)
        {
            var result = new List<UpdatableChatMember>(WardrobeAssignments.EscortSeats);
            var app = manager?.Owner;
            if (app?.Assignments == null || app.Catalog == null)
                return result;
            if (EchelonRaidManager.IsRemoteFikaClient())
                return result;

            string selfId = commanderProfile?.Id ?? "";
            var occupiedMcs = new HashSet<int>();
            if (EchelonSettings.Current.YieldToMcsWhenActive && !string.IsNullOrEmpty(selfId))
                app.HasActiveMcsEscorts(selfId, occupiedMcs);

            int level = Mathf.Clamp(commanderProfile?.Info?.Level ?? 35, 20, 79);
            EChatMemberSide chatSide = (commanderProfile?.Side ?? EPlayerSide.Usec) == EPlayerSide.Bear
                ? EChatMemberSide.Bear
                : EChatMemberSide.Usec;

            for (int seat = 1; seat <= WardrobeAssignments.EscortSeats; seat++)
            {
                if (occupiedMcs.Contains(seat))
                    continue;

                string[] pool = app.Assignments.GetCustomPool("escort." + seat);
                if (pool == null || pool.Length == 0)
                    continue;
                string dollId = pool[0];
                if (string.IsNullOrEmpty(dollId) || dollId == WardrobeAssignments.Original)
                    continue;

                var choice = app.Catalog.FindPlayable(dollId);
                string charName = CleanDisplayName(choice?.Character?.name ?? (ExiliumLanguage.Choice("战术人形 #", "Doll #") + seat));
                int aid = BaseEchelonAid + seat;
                string friendId = FriendMongoPrefix + aid.ToString("D7");

                var member = new UpdatableChatMember(friendId)
                {
                    AccountId = aid.ToString()
                };
                if (member.Info != null)
                {
                    member.Info.Nickname = ExiliumLanguage.Display(charName);
                    member.Info.Side = chatSide;
                    member.Info.Level = level;
                    member.Info.MemberCategory = EMemberCategory.UniqueId;
                    member.Info.SelectedMemberCategory = EMemberCategory.UniqueId;
                    member.Info.Ignored = false;
                    member.Info.Banned = false;
                }
                result.Add(member);
            }
            return result;
        }

        private void SyncBindableFriendsList(BindableList<UpdatableChatMember> friendsList, Profile commanderProfile)
        {
            if (friendsList == null) return;
            try
            {
                var desired = BuildAssignedFriendMembers(commanderProfile);
                var desiredByAid = desired.ToDictionary(m => m.AccountId, StringComparer.Ordinal);

                var toRemove = new List<UpdatableChatMember>();
                foreach (var existing in friendsList)
                {
                    if (existing == null) continue;
                    if (TryParseEchelonAid(existing.AccountId, out _) || IsEchelonFriendId(existing.Id))
                    {
                        if (!desiredByAid.ContainsKey(existing.AccountId ?? ""))
                            toRemove.Add(existing);
                    }
                }
                for (int i = 0; i < toRemove.Count; i++)
                    friendsList.Remove(toRemove[i]);

                for (int i = 0; i < desired.Count; i++)
                {
                    var d = desired[i];
                    var existing = friendsList.FirstOrDefault(x => x != null && x.AccountId == d.AccountId);
                    if (existing != null)
                    {
                        if (existing.Info != null && d.Info != null)
                        {
                            existing.Info.Nickname = d.Info.Nickname;
                            existing.Info.Side = d.Info.Side;
                            existing.Info.Level = d.Info.Level;
                            existing.Info.MemberCategory = d.Info.MemberCategory;
                            existing.Info.SelectedMemberCategory = d.Info.SelectedMemberCategory;
                        }
                    }
                    else
                    {
                        friendsList.Add(d);
                    }
                }
            }
            catch (Exception e)
            {
                Rendering.Plugin.Log?.LogWarning("[GFL2-Echelon] SyncBindableFriendsList warning: " + e.Message);
            }
        }

        private static string CleanDisplayName(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "战术人形";
            int idx = raw.IndexOf('(');
            if (idx > 0) raw = raw.Substring(0, idx);
            int idx2 = raw.IndexOf('（');
            if (idx2 > 0) raw = raw.Substring(0, idx2);
            return raw.Trim();
        }

        // ===================== PRE-RAID LOBBY SQUAD PREPARATION =====================
        private static string ComputeSlotsSignature(List<EchelonSlotPayload> slots)
        {
            if (slots == null || slots.Count == 0) return "";
            return string.Join("|", slots.OrderBy(s => s.seat).Select(s =>
                $"{s.seat}:{s.dollId}:{s.loadoutMode}:{s.armoryTpl}:{s.buildId}:{(s.snapshotJson != null ? s.snapshotJson.Length : 0)}"));
        }

        private void BeginLobbyPreparation(MatchMakerAcceptScreen screen, IEftSession session, RaidSettings raidSettings)
        {
            currentLobbyScreen = screen;
            currentSession = session;

            if (screen == null || raidSettings == null || raidSettings.IsScav || EchelonRaidManager.IsRemoteFikaClient())
            {
                suppressLobbyGroupInjection = true;
                CancelLobbyPrep();
                var scavMm = screen != null ? Gfl2Cast.As<MatchmakerPlayersController>(ScreenMatchmakerField?.GetValue(screen)) : null;
                StripSyntheticEchelonFromController(scavMm);
                return;
            }

            suppressLobbyGroupInjection = false;
            Profile commanderProfile = Gfl2Cast.As<Profile>(ScreenProfileField?.GetValue(screen)) ?? session?.Profile ?? manager.Owner?.CurrentProfile();
            if (session?.SocialNetwork?.FriendsList != null)
                SyncBindableFriendsList(session.SocialNetwork.FriendsList, commanderProfile);

            CancelLobbyPrep();
            lobbyPrepCts = new CancellationTokenSource();
            _ = PrepareAndApplyLobbySquadAsync(screen, commanderProfile, raidSettings, lobbyPrepCts.Token);
        }

        private async Task PrepareAndApplyLobbySquadAsync(
            MatchMakerAcceptScreen screen,
            Profile commanderProfile,
            RaidSettings raidSettings,
            CancellationToken token)
        {
            try
            {
                string selfProfileId = commanderProfile?.Id ?? "";
                var allAssignedSlots = manager.BuildRequestedSlotsForProfile(selfProfileId, includeUndeployed: true);
                if (allAssignedSlots.Count == 0)
                {
                    lock (cacheLock)
                    {
                        cachedPreparedEntries.Clear();
                        cachedAllAssignedSig = "";
                    }
                    ApplyCachedSquadToLobbyUi(screen);
                    return;
                }

                string locId = !string.IsNullOrEmpty(raidSettings?.LocationId) ? raidSettings.LocationId : "factory4_day";
                string sig = ComputeSlotsSignature(allAssignedSlots);

                bool canReuseCache;
                lock (cacheLock)
                {
                    canReuseCache = cachedPreparedEntries.Count > 0 &&
                                    string.Equals(cachedLocationId, locId, StringComparison.OrdinalIgnoreCase) &&
                                    string.Equals(cachedAllAssignedSig, sig, StringComparison.Ordinal) &&
                                    (Time.unscaledTime - cachedAtUnscaledTime) < 300f;
                }

                if (!canReuseCache)
                {
                    var reqPayload = new EchelonPreparePayload
                    {
                        protocol = 1,
                        location = locId,
                        slots = allAssignedSlots.ToArray()
                    };

                    string reqJson = JsonConvert.SerializeObject(reqPayload);
                    string respJson = await RequestHandler.PostJsonAsync("/character-appearance/v1/echelon/prepare-raid", reqJson);
                    if (token.IsCancellationRequested)
                        return;

                    var tcs = new TaskCompletionSource<bool>();
                    manager.EnqueueMainThread(() =>
                    {
                        try
                        {
                            BuildCachedEntriesOnMainThread(screen, locId, sig, respJson);
                            tcs.TrySetResult(true);
                        }
                        catch (Exception ex)
                        {
                            tcs.TrySetException(ex);
                        }
                    });
                    await tcs.Task;
                }

                if (token.IsCancellationRequested)
                    return;

                manager.EnqueueMainThread(() =>
                {
                    if (token.IsCancellationRequested || screen == null)
                        return;
                    ApplyCachedSquadToLobbyUi(screen);
                });
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception e)
            {
                Rendering.Plugin.Log?.LogWarning("[GFL2-Echelon] PrepareAndApplyLobbySquadAsync warning: " + e.Message);
            }
        }

        private void BuildCachedEntriesOnMainThread(MatchMakerAcceptScreen screen, string locId, string sig, string respJson)
        {
            var resp = string.IsNullOrEmpty(respJson) ? null : JsonConvert.DeserializeObject<EchelonPrepareResponse>(respJson);
            var mm = screen != null ? Gfl2Cast.As<MatchmakerPlayersController>(ScreenMatchmakerField?.GetValue(screen)) : null;

            var built = new List<PreparedMemberEntry>(4);
            if (resp?.members != null)
            {
                foreach (var dto in resp.members.OrderBy(m => m?.seat ?? 99))
                {
                    if (dto == null || string.IsNullOrEmpty(dto.profileJson))
                        continue;

                    Profile dollProfile;
                    try
                    {
                        var descriptor = WardrobeIl2CppCompat.ParseEftJson<ProfileDescriptor>(dto.profileJson);
                        if (descriptor == null) continue;
                        if (descriptor.Info != null)
                        {
                            descriptor.Info.MemberCategory = EMemberCategory.UniqueId;
                            descriptor.Info.SelectedMemberCategory = EMemberCategory.UniqueId;
                        }
                        dollProfile = new Profile(descriptor);
                    }
                    catch (Exception pe)
                    {
                        Rendering.Plugin.Log?.LogWarning("[GFL2-Echelon] Lobby doll profile parse skipped: " + pe.Message);
                        continue;
                    }

                    CustomizationFallback.SanitizeProfile(dollProfile);
                    AppearanceLifecycle.RememberProfileRole(dollProfile);

                    string fallbackScavNick = !string.IsNullOrEmpty(dto.nickname) ? ExiliumLanguage.Display(dto.nickname) : (ExiliumLanguage.Choice("战术人形 #", "Doll #") + dto.seat);

                    string eqId = dollProfile.Inventory?.Equipment?.Id.ToString() ?? dto.equipmentId ?? "";
                    int aid = dto.aid > 0 ? dto.aid : (BaseEchelonAid + dto.seat);
                    dto.aid = aid;

                    manager.Owner?.RegisterLocalEscortImmediate(dollProfile.Id, eqId, dto.nickname, dto.seat);
                    EchelonRuntime.PreRegisterExpectedMember(dollProfile.Id, eqId, dto.seat);

                    PlayerVisualRepresentation pvr = null;
                    try
                    {
                        pvr = dollProfile.GetVisualEquipmentState(false);
                    }
                    catch { }

                    var pInfo = pvr?.Info;
                    try
                    {
                        if (mm != null)
                            pInfo = mm.CreateRaidPlayerInfo(dollProfile, null) ?? pInfo;
                    }
                    catch { }

                    if (pInfo != null)
                    {
                        pInfo.MemberCategory = EMemberCategory.UniqueId;
                        pInfo.SelectedMemberCategory = EMemberCategory.UniqueId;
                        if (string.IsNullOrEmpty(pInfo.SavageNickname))
                            pInfo.SavageNickname = fallbackScavNick;
                    }
                    if (pvr?.Info != null)
                    {
                        pvr.Info.MemberCategory = EMemberCategory.UniqueId;
                        pvr.Info.SelectedMemberCategory = EMemberCategory.UniqueId;
                        if (string.IsNullOrEmpty(pvr.Info.SavageNickname))
                            pvr.Info.SavageNickname = fallbackScavNick;
                    }

                    if (pvr == null && pInfo != null)
                        pvr = new PlayerVisualRepresentation(pInfo, dollProfile.Customization, dollProfile.Inventory.Equipment);

                    var groupMember = new GroupPlayer
                    {
                        AccountId = aid.ToString(),
                        Id = dollProfile.Id,
                        LookingForGroup = false,
                        IsLeader = false,
                        IsReady = true,
                        Info = pInfo,
                        PlayerVisualRepresentation = pvr
                    };

                    var readyListMember = new GroupPlayer
                    {
                        AccountId = aid.ToString(),
                        Id = dollProfile.Id,
                        LookingForGroup = true,
                        IsLeader = false,
                        IsReady = true,
                        Info = pInfo,
                        PlayerVisualRepresentation = pvr
                    };

                    var raidPlayer = new RaidPlayer(groupMember);
                    raidPlayer.UpdateReadyStatus(true, false);

                    built.Add(new PreparedMemberEntry
                    {
                        Seat = dto.seat,
                        Aid = aid,
                        Dto = dto,
                        Profile = dollProfile,
                        GroupMember = groupMember,
                        ReadyListMember = readyListMember,
                        RaidMember = raidPlayer
                    });
                }
            }

            lock (cacheLock)
            {
                cachedLocationId = locId;
                cachedAllAssignedSig = sig;
                cachedAtUnscaledTime = Time.unscaledTime;
                cachedPreparedEntries.Clear();
                cachedPreparedEntries.AddRange(built);
            }

            manager.Owner?.RequestImmediateSync();
        }

        private List<PreparedMemberEntry> GetActiveDeployedEntries()
        {
            var list = new List<PreparedMemberEntry>(4);
            if (!EchelonSettings.Current.MasterEnabled || EchelonRaidManager.IsRemoteFikaClient())
                return list;

            string selfId = manager?.Owner?.CurrentProfile()?.Id ?? "";
            var occupiedMcs = new HashSet<int>();
            if (EchelonSettings.Current.YieldToMcsWhenActive && !string.IsNullOrEmpty(selfId) && manager?.Owner != null)
                manager.Owner.HasActiveMcsEscorts(selfId, occupiedMcs);

            lock (cacheLock)
            {
                for (int i = 0; i < cachedPreparedEntries.Count; i++)
                {
                    var entry = cachedPreparedEntries[i];
                    if (entry == null || occupiedMcs.Contains(entry.Seat))
                        continue;
                    if (EchelonSettings.GetSlot(entry.Seat).DeployEnabled)
                        list.Add(entry);
                }
            }
            return list;
        }

        private List<PreparedMemberEntry> GetStandbyInviteableEntries()
        {
            var list = new List<PreparedMemberEntry>(4);
            if (EchelonRaidManager.IsRemoteFikaClient())
                return list;

            var activeSeats = new HashSet<int>(GetActiveDeployedEntries().Select(e => e.Seat));
            lock (cacheLock)
            {
                for (int i = 0; i < cachedPreparedEntries.Count; i++)
                {
                    var entry = cachedPreparedEntries[i];
                    if (entry != null && !activeSeats.Contains(entry.Seat))
                        list.Add(entry);
                }
            }
            return list;
        }

        private static bool IsNativeAcceptButtonActive(MatchMakerAcceptScreen screen)
        {
            var btn = Gfl2Cast.As<DefaultUIButton>(ScreenAcceptButtonField?.GetValue(screen));
            return btn == null || btn.gameObject.activeSelf;
        }

        private static bool StripSyntheticEchelonFromController(MatchmakerPlayersController mm)
        {
            if (mm == null || mm.Disposed || mm.GroupPlayers == null)
                return true;

            var currentPlayer = Gfl2Cast.As<RaidPlayer>(ControllerCurrentPlayerField?.GetValue(mm));
            var synthetic = mm.GroupPlayers.Where(p => p != null && TryParseEchelonAid(p.AccountId, out _)).ToList();
            // ItemsChanged redraws the formation synchronously. Removing the
            // front slot first reassigns the following previews and starts
            // weapon loads for views the same teardown is about to destroy.
            for (int i = synthetic.Count - 1; i >= 0; --i)
                mm.GroupPlayers.Remove(synthetic[i]);

            bool anyOtherHumans = mm.GroupPlayers.Any(p =>
                p != null &&
                !TryParseEchelonAid(p.AccountId, out _) &&
                (currentPlayer == null || p.AccountId != currentPlayer.AccountId));

            if (!anyOtherHumans)
            {
                if (currentPlayer != null)
                {
                    currentPlayer.IsLeader = false;
                    currentPlayer.IsReady = true;
                    if (mm.GroupPlayers.Count == 0)
                        mm.GroupPlayers.Add(currentPlayer);
                }
                return true;
            }

            return false;
        }

        private void ApplyCachedSquadToLobbyUi(MatchMakerAcceptScreen screen)
        {
            if (screen == null || suppressLobbyGroupInjection) return;
            try
            {
                var raidSettings = Gfl2Cast.As<RaidSettings>(ScreenRaidSettingsField?.GetValue(screen));
                if (raidSettings != null && raidSettings.IsScav)
                    return;

                var mm = Gfl2Cast.As<MatchmakerPlayersController>(ScreenMatchmakerField?.GetValue(screen));
                if (mm == null || mm.Disposed || mm.GroupPlayers == null)
                    return;

                var currentPlayer = Gfl2Cast.As<RaidPlayer>(ControllerCurrentPlayerField?.GetValue(mm));
                if (currentPlayer != null)
                    cachedCommanderRaidPlayer = currentPlayer;

                lock (cacheLock)
                    foreach (var entry in cachedPreparedEntries) entry.RefreshDisplayName();
                var activeEntries = GetActiveDeployedEntries();
                bool nativeAcceptActive = IsNativeAcceptButtonActive(screen);

                // Synchronize GroupPlayers BindableList directly AND trigger GetGroupStatus so EFT's native
                // MatchMakerGroupPreview 3D stage, member counter, and context menus update seamlessly!
                var stale = mm.GroupPlayers.Where(p => p != null && TryParseEchelonAid(p.AccountId, out int s) && activeEntries.All(a => a.Seat != s)).ToList();
                for (int i = stale.Count - 1; i >= 0; --i)
                    mm.GroupPlayers.Remove(stale[i]);

                if (activeEntries.Count > 0)
                {
                    if (currentPlayer != null)
                    {
                        currentPlayer.IsLeader = true;
                        currentPlayer.IsReady = true;
                        if (!mm.GroupPlayers.Any(p => p != null && p.AccountId == currentPlayer.AccountId))
                            mm.GroupPlayers.Insert(0, currentPlayer);
                    }

                    for (int i = 0; i < activeEntries.Count; i++)
                    {
                        var rp = activeEntries[i].RaidMember;
                        if (rp == null) continue;
                        rp.IsReady = true;
                        rp.IsLeader = false;
                        manager.Owner?.RegisterLocalEscortImmediate(
                            activeEntries[i].Profile?.Id,
                            activeEntries[i].Dto?.equipmentId,
                            activeEntries[i].Dto?.nickname,
                            activeEntries[i].Seat);

                        if (!mm.GroupPlayers.Any(p => p != null && p.AccountId == rp.AccountId))
                            mm.GroupPlayers.Add(rp);
                    }

                    screen.MatchingTypeUpdate(EMatchingType.GroupLeader);
                    if (nativeAcceptActive)
                        screen.MatchingAvailabilityChanged(EMatchingStatus.Ready);
                }
                else
                {
                    bool anyOtherHumans = mm.GroupPlayers.Any(p => p != null && currentPlayer != null && p.AccountId != currentPlayer.AccountId);
                    if (!anyOtherHumans)
                    {
                        if (currentPlayer != null)
                            currentPlayer.IsLeader = false;
                        screen.MatchingTypeUpdate(EMatchingType.Single);
                        if (nativeAcceptActive)
                            screen.MatchingAvailabilityChanged(EMatchingStatus.Ready);
                    }
                }

                // Keep EFT's hidden AcceptButton inert if Fika's MatchMakerUIScript deactivated it.
                if (!nativeAcceptActive)
                {
                    var btn = Gfl2Cast.As<DefaultUIButton>(ScreenAcceptButtonField?.GetValue(screen));
                    if (btn != null)
                    {
                        btn.Interactable = false;
                        btn.enabled = false;
                    }
                }

                // Also let EFT's native GetGroupStatus pipeline run through our OnGetGroupStatusPrefix
                // so MatchmakerUpdatableGroup (_group) and 3D MatchMakerGroupPreview stay 100% in sync!
                try { ControllerGetGroupStatusMethod?.Invoke(mm, null); } catch { }
            }
            catch (Exception e)
            {
                Rendering.Plugin.Log?.LogWarning("[GFL2-Echelon] ApplyCachedSquadToLobbyUi warning: " + e.Message);
            }
        }

        private GroupPlayer[] MergeActiveEchelonIntoGroupPlayers(GroupPlayer[] serverPlayers)
        {
            if (suppressLobbyGroupInjection)
            {
                return serverPlayers == null
                    ? null
                    : serverPlayers.Where(p => p != null && !TryParseEchelonAid(p.AccountId, out _)).ToArray();
            }

            var screen = currentLobbyScreen;
            if (screen == null) return serverPlayers;

            var raidSettings = Gfl2Cast.As<RaidSettings>(ScreenRaidSettingsField?.GetValue(screen));
            if (raidSettings != null && raidSettings.IsScav)
                return serverPlayers;

            var activeEntries = GetActiveDeployedEntries();
            if (activeEntries.Count == 0)
                return serverPlayers;

            var mm = Gfl2Cast.As<MatchmakerPlayersController>(ScreenMatchmakerField?.GetValue(screen));
            var currentPlayer = (mm != null ? Gfl2Cast.As<RaidPlayer>(ControllerCurrentPlayerField?.GetValue(mm)) : null) ?? cachedCommanderRaidPlayer;

            var merged = new List<GroupPlayer>(5);
            if (serverPlayers != null)
            {
                for (int i = 0; i < serverPlayers.Length; i++)
                {
                    var sp = serverPlayers[i];
                    if (sp != null && !TryParseEchelonAid(sp.AccountId, out _))
                        merged.Add(sp);
                }
            }

            if (merged.Count == 0 && currentPlayer != null)
            {
                merged.Add(new GroupPlayer
                {
                    AccountId = currentPlayer.AccountId,
                    Id = currentPlayer.Id,
                    LookingForGroup = false,
                    IsLeader = true,
                    IsReady = true,
                    Info = currentPlayer.Info,
                    PlayerVisualRepresentation = currentPlayer.PlayerVisualRepresentation
                });
            }
            else if (merged.Count > 0 && !merged.Any(p => p.IsLeader))
            {
                merged[0].IsLeader = true;
                merged[0].IsReady = true;
            }

            for (int i = 0; i < activeEntries.Count && merged.Count < 5; i++)
            {
                var gm = activeEntries[i].GroupMember;
                if (gm == null) continue;
                gm.IsLeader = false;
                gm.IsReady = true;
                merged.Add(gm);
            }

            return merged.ToArray();
        }

        // ===================== HARMONY HOOKS =====================
        private static void OnGetFriendsListPrefix(ClientBackendSession __instance, ref Callback<ChatContacts> callback)
        {
            var bridge = activeBridge;
            if (bridge == null || callback == null) return;

            var orig = callback;
            callback = (Action<Result<ChatContacts>>)(res =>
            {
                try
                {
                    if (res.Succeed && res.Value != null)
                    {
                        var desired = bridge.BuildAssignedFriendMembers(__instance?.Profile ?? bridge.manager?.Owner?.CurrentProfile());
                        if (desired.Count > 0)
                        {
                            var list = new List<UpdatableChatMember>();
                            if (res.Value.EftFriends != null)
                            {
                                for (int i = 0; i < res.Value.EftFriends.Length; i++)
                                {
                                    var f = res.Value.EftFriends[i];
                                    if (f != null && !TryParseEchelonAid(f.AccountId, out _) && !IsEchelonFriendId(f.Id))
                                        list.Add(f);
                                }
                            }
                            list.AddRange(desired);
                            res.Value.EftFriends = list.ToArray();
                        }
                    }
                }
                catch { }
                orig.Invoke(res);
            });
        }

        private static void OnFriendListPanelShowPrefix(BindableList<UpdatableChatMember> friendsList)
        {
            var bridge = activeBridge;
            if (bridge == null || friendsList == null) return;
            var profile = bridge.currentSession?.Profile ?? bridge.manager?.Owner?.CurrentProfile();
            bridge.SyncBindableFriendsList(friendsList, profile);
        }

        private static void OnMatchMakerAcceptShowPostfix(
            MatchMakerAcceptScreen __instance,
            IEftSession session,
            RaidSettings raidSettings)
        {
            activeBridge?.BeginLobbyPreparation(__instance, session, raidSettings);
        }

        private static void OnGetGroupStatusPrefix(ref Callback<MatchmakerGroupStatus<RaidSettings>> callback)
        {
            var bridge = activeBridge;
            if (bridge == null || callback == null) return;

            var orig = callback;
            callback = (Action<Result<MatchmakerGroupStatus<RaidSettings>>>)(res =>
            {
                try
                {
                    if (res.Succeed && res.Value != null)
                    {
                        res.Value.Players = bridge.MergeActiveEchelonIntoGroupPlayers(res.Value.Players);
                    }
                }
                catch { }
                orig.Invoke(res);
            });
        }

        private static void OnGetRaidReadyStatusPrefix(ref Callback<MatchmakerPlayersStatus> callback)
        {
            var bridge = activeBridge;
            if (bridge == null || callback == null) return;

            var orig = callback;
            callback = (Action<Result<MatchmakerPlayersStatus>>)(res =>
            {
                try
                {
                    if (res.Succeed && res.Value != null)
                    {
                        var standby = bridge.GetStandbyInviteableEntries();
                        if (standby.Count > 0)
                        {
                            var list = new List<GroupPlayer>();
                            if (res.Value.Players != null)
                            {
                                for (int i = 0; i < res.Value.Players.Length; i++)
                                {
                                    var p = res.Value.Players[i];
                                    if (p != null && !TryParseEchelonAid(p.AccountId, out _))
                                        list.Add(p);
                                }
                            }
                            for (int i = 0; i < standby.Count; i++)
                            {
                                if (standby[i].ReadyListMember != null)
                                    list.Insert(i, standby[i].ReadyListMember);
                            }
                            res.Value.Players = list.ToArray();
                        }
                    }
                }
                catch { }
                orig.Invoke(res);
            });
        }

        private static bool OnSendGroupInvitePrefix(string accountId, Callback<GroupInviteResponse> callback)
        {
            var bridge = activeBridge;
            if (bridge == null || !TryParseEchelonAid(accountId, out int seat))
                return true;

            try
            {
                EchelonSettings.Current.MasterEnabled = true;
                EchelonSettings.GetSlot(seat).DeployEnabled = true;
                EchelonSettings.Save();

                if (bridge.currentLobbyScreen != null)
                {
                    var raidSettings = Gfl2Cast.As<RaidSettings>(ScreenRaidSettingsField?.GetValue(bridge.currentLobbyScreen));
                    if (raidSettings != null)
                        bridge.BeginLobbyPreparation(bridge.currentLobbyScreen, bridge.currentSession, raidSettings);
                }

                EchelonRaidManager.NotificationManagerClass_Notify(ExiliumLanguage.Choice("【艾莫号通讯】人形已接受组队邀请，编入当前出击梯队！", "[Elmo] Doll accepted the invitation and joined the squad."));
                callback?.Invoke(new Result<GroupInviteResponse>(new GroupInviteResponse { requestId = accountId }));
            }
            catch (Exception e)
            {
                Rendering.Plugin.Log?.LogWarning("[GFL2-Echelon] SendGroupInvite intercept warning: " + e.Message);
                callback?.Invoke(new Result<GroupInviteResponse>(new GroupInviteResponse { requestId = accountId }));
            }
            return false;
        }

        private static bool OnRemovePlayerFromGroupPrefix(string profileAid, Callback callback)
        {
            var bridge = activeBridge;
            if (bridge == null || !TryParseEchelonAid(profileAid, out int seat))
                return true;

            try
            {
                EchelonSettings.GetSlot(seat).DeployEnabled = false;
                EchelonSettings.Save();

                if (bridge.currentLobbyScreen != null)
                    bridge.ApplyCachedSquadToLobbyUi(bridge.currentLobbyScreen);

                EchelonRaidManager.NotificationManagerClass_Notify(ExiliumLanguage.Choice("【艾莫号通讯】已将该人形移出本局出击小队（可在好友列表重新邀请）", "[Elmo] Doll removed from squad. Invite again from Friends."));
                callback?.Invoke(new SuccessfulResult());
            }
            catch (Exception e)
            {
                Rendering.Plugin.Log?.LogWarning("[GFL2-Echelon] RemovePlayerFromGroup intercept warning: " + e.Message);
                callback?.Invoke(new SuccessfulResult());
            }
            return false;
        }

        private static bool OnDisbandRaidGroupPrefix(Callback callback)
        {
            var bridge = activeBridge;
            if (bridge?.currentLobbyScreen == null)
                return true;

            var mm = Gfl2Cast.As<MatchmakerPlayersController>(ScreenMatchmakerField?.GetValue(bridge.currentLobbyScreen));
            var cur = mm != null ? Gfl2Cast.As<RaidPlayer>(ControllerCurrentPlayerField?.GetValue(mm)) : null;
            if (mm?.GroupPlayers == null)
                return true;

            bool hasEchelon = mm.GroupPlayers.Any(p => p != null && TryParseEchelonAid(p.AccountId, out _));
            bool hasOtherRealPlayers = mm.GroupPlayers.Any(p =>
                p != null &&
                (cur == null || p.AccountId != cur.AccountId) &&
                !TryParseEchelonAid(p.AccountId, out _));

            if (!hasEchelon || hasOtherRealPlayers)
                return true;

            try
            {
                for (int s = 1; s <= WardrobeAssignments.EscortSeats; s++)
                    EchelonSettings.GetSlot(s).DeployEnabled = false;
                EchelonSettings.Save();

                bridge.ApplyCachedSquadToLobbyUi(bridge.currentLobbyScreen);
                EchelonRaidManager.NotificationManagerClass_Notify(ExiliumLanguage.Choice("【艾莫号通讯】已解散当前梯队编组（可在好友列表重新邀请或前往整备室启用）", "[Elmo] Squad disbanded. Invite from Friends or enable in the Refitting Room."));
                callback?.Invoke(new SuccessfulResult());
            }
            catch
            {
                callback?.Invoke(new SuccessfulResult());
            }
            return false;
        }

        private static void OnMatchingAvailabilityChangedPrefix(MatchMakerAcceptScreen __instance, ref EMatchingStatus matchingStatus)
        {
            if (matchingStatus == EMatchingStatus.Ready)
                return;
            var bridge = activeBridge;
            if (bridge == null || __instance == null || !IsNativeAcceptButtonActive(__instance))
                return;

            try
            {
                var mm = Gfl2Cast.As<MatchmakerPlayersController>(ScreenMatchmakerField?.GetValue(__instance));
                if (mm?.GroupPlayers == null || mm.GroupPlayers.Count <= 1)
                    return;

                bool hasEchelon = mm.GroupPlayers.Any(p => p != null && TryParseEchelonAid(p.AccountId, out _));
                if (!hasEchelon)
                    return;

                var cur = Gfl2Cast.As<RaidPlayer>(ControllerCurrentPlayerField?.GetValue(mm));
                bool anyUnreadyHuman = mm.GroupPlayers.Any(p =>
                    p != null &&
                    !TryParseEchelonAid(p.AccountId, out _) &&
                    (cur == null || p.AccountId != cur.AccountId) &&
                    !p.IsReady);

                if (!anyUnreadyHuman)
                    matchingStatus = EMatchingStatus.Ready;
            }
            catch { }
        }

        private static void OnMatchingAvailabilityChangedPostfix(MatchMakerAcceptScreen __instance)
        {
            if (__instance == null || IsNativeAcceptButtonActive(__instance))
                return;

            try
            {
                var btn = Gfl2Cast.As<DefaultUIButton>(ScreenAcceptButtonField?.GetValue(__instance));
                if (btn != null)
                {
                    btn.Interactable = false;
                    btn.enabled = false;
                }
            }
            catch { }
        }

        private static bool OnRaidReadyStatusChangedPrefix(RaidPlayer player, bool status)
        {
            if (player != null && TryParseEchelonAid(player.AccountId, out _) && !status)
            {
                player.IsReady = true;
                return false;
            }
            return true;
        }

        private static void OnMatchMakerGameStartPrefix(MatchMakerAcceptScreen __instance)
        {
            try
            {
                var mm = __instance != null ? Gfl2Cast.As<MatchmakerPlayersController>(ScreenMatchmakerField?.GetValue(__instance)) : null;
                var rs = __instance != null ? Gfl2Cast.As<RaidSettings>(ScreenRaidSettingsField?.GetValue(__instance)) : null;
                ForceLocalSoloIfNoHumans50(null, mm, rs, null, logRoute: false);
            }
            catch (Exception e)
            {
                Rendering.Plugin.Log?.LogWarning("[GFL2-Echelon] OnMatchMakerGameStartPrefix warning: " + e.Message);
            }
        }

        private static void OnMatchMakerAcceptClosePrefix(MatchMakerAcceptScreen __instance)
        {
            try
            {
                var bridge = activeBridge;
                if (bridge != null)
                {
                    bridge.suppressLobbyGroupInjection = true;
                    bridge.CancelLobbyPrep();
                    if (Gfl2Ref.Same(bridge.currentLobbyScreen, __instance))
                        bridge.currentLobbyScreen = null;
                }

                var mm = __instance != null ? Gfl2Cast.As<MatchmakerPlayersController>(ScreenMatchmakerField?.GetValue(__instance)) : null;
                StripSyntheticEchelonFromController(mm);
            }
            catch { }
        }

        private static void ForceLocalSoloIfNoHumans50(
            MatchmakerOperation mo,
            MatchmakerPlayersController mm,
            RaidSettings primarySettings,
            RaidSettings secondarySettings,
            bool logRoute)
        {
            var bridge = activeBridge;
            if (bridge != null)
            {
                bridge.suppressLobbyGroupInjection = true;
                bridge.CancelLobbyPrep();
            }

            mm = mm ?? mo?.MatchmakerPlayersController;
            bool soloNoHumanGroup = StripSyntheticEchelonFromController(mm);
            if (!soloNoHumanGroup || EchelonRaidManager.IsRemoteFikaClient())
                return;

            try
            {
                if (mm != null && !mm.Disposed && mm.IsMeInGroup)
                    mm.RemoveGroup(false);
            }
            catch { }

            if (mo != null)
            {
                mo.GroupId = null;
                mo.MatchingType = EMatchingType.Single;
            }

            bool rerouted = false;
            void Normalize(RaidSettings rs)
            {
                if (rs == null) return;
                if (!rs.Local || !rs.IsPveOffline || rs.OnlinePveRaid)
                    rerouted = true;
                rs.RaidMode = ERaidMode.Local;
                rs.IsPveOffline = true;
                rs.OnlinePveRaid = false;
            }
            Normalize(primarySettings);
            if (!Gfl2Ref.Same(secondarySettings, primarySettings))
                Normalize(secondarySettings);

            if (logRoute && rerouted)
                Rendering.Plugin.Log?.LogInfo("[GFL2-Echelon] Routed raid start to LocalGameMatching (prevented BSG NetworkGameMatching fallback).");
        }

        private static void OnMatchmakerShowAcceptScreenPrefix(MatchmakerOperation __instance)
        {
            try
            {
                var mm = __instance?.MatchmakerPlayersController;
                StripSyntheticEchelonFromController(mm);
            }
            catch { }
        }

        private static void OnMatchmakerStartMatchingPrefix(MatchmakerOperation __instance)
        {
            try
            {
                ForceLocalSoloIfNoHumans50(
                    __instance,
                    __instance?.MatchmakerPlayersController,
                    __instance?._raidSettings,
                    __instance?._offlineRaidSettings,
                    logRoute: true);
            }
            catch (Exception e)
            {
                Rendering.Plugin.Log?.LogWarning("[GFL2-Echelon] OnMatchmakerStartMatchingPrefix warning: " + e.Message);
            }
        }

        private static void OnMainMenuShowAcceptScreenPrefix(MainMenuShowOperation __instance)
        {
            try
            {
                var mm = __instance != null ? Gfl2Cast.As<MatchmakerPlayersController>(MenuOperationMatchmakerField?.GetValue(__instance)) : null;
                StripSyntheticEchelonFromController(mm);
            }
            catch { }
        }

        private static void OnMainMenuStartMatchingPrefix(MainMenuShowOperation __instance)
        {
            try
            {
                var bridge = activeBridge;
                if (bridge != null)
                {
                    bridge.suppressLobbyGroupInjection = true;
                    bridge.CancelLobbyPrep();
                }

                var mm = __instance != null ? Gfl2Cast.As<MatchmakerPlayersController>(MenuOperationMatchmakerField?.GetValue(__instance)) : null;
                StripSyntheticEchelonFromController(mm);
            }
            catch (Exception e)
            {
                Rendering.Plugin.Log?.LogWarning("[GFL2-Echelon] OnMainMenuStartMatchingPrefix warning: " + e.Message);
            }
        }

        private static void OnTarkovAppReadyToStartMatchingPrefix(TarkovApplication __instance)
        {
            if (__instance == null) return;
            try
            {
                var menuOp = __instance._menuOperation;
                var mo = __instance.MatchmakerOperation ?? menuOp?.Matchmaker;
                var mm = __instance.Matchmaker ?? mo?.MatchmakerPlayersController;
                ForceLocalSoloIfNoHumans50(mo, mm, __instance._raidSettings, mo?._raidSettings, logRoute: true);
            }
            catch (Exception e)
            {
                Rendering.Plugin.Log?.LogWarning("[GFL2-Echelon] OnTarkovAppReadyToStartMatchingPrefix warning: " + e.Message);
            }
        }

        private static void OnPartyInfoPanelShowPrefix(ref BindableList<RaidPlayer> groupPlayers, Profile profile)
        {
            var bridge = activeBridge;
            if (bridge == null || profile == null || profile.Side == EPlayerSide.Savage)
                return;

            try
            {
                var activeEntries = bridge.GetActiveDeployedEntries();
                if (activeEntries.Count == 0)
                    return;

                if (groupPlayers == null)
                    groupPlayers = new BindableList<RaidPlayer>();

                if (groupPlayers.Count == 0 && bridge.cachedCommanderRaidPlayer != null)
                {
                    bridge.cachedCommanderRaidPlayer.IsLeader = true;
                    bridge.cachedCommanderRaidPlayer.IsReady = true;
                    groupPlayers.Add(bridge.cachedCommanderRaidPlayer);
                }

                for (int i = 0; i < activeEntries.Count; i++)
                {
                    var entry = activeEntries[i];
                    var rp = entry?.RaidMember;
                    if (rp == null) continue;

                    bridge.manager?.Owner?.RegisterLocalEscortImmediate(
                        entry.Profile?.Id,
                        entry.Dto?.equipmentId,
                        entry.Dto?.nickname,
                        entry.Seat);

                    if (!groupPlayers.Any(existing => existing != null && existing.AccountId == rp.AccountId))
                        groupPlayers.Add(rp);
                }
            }
            catch (Exception e)
            {
                Rendering.Plugin.Log?.LogWarning("[GFL2-Echelon] OnPartyInfoPanelShowPrefix warning: " + e.Message);
            }
        }

        private static bool OnPartyInfoEquipClickGuardPrefix(RaidPlayer raidPlayer)
        {
            try
            {
                if (raidPlayer != null && TryParseEchelonAid(raidPlayer.AccountId, out _))
                {
                    var eq = raidPlayer.PlayerVisualRepresentation?.Equipment;
                    if (eq?.CurrentAddress == null || eq.CurrentAddress.GetOwnerOrNull() == null)
                        return false;
                }
            }
            catch { }
            return true;
        }

        private static void OnTransliterateNullGuardPrefix(ref string text)
        {
            if (text == null)
                text = string.Empty;
        }
    }
}
