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
    /// <summary>
    /// Bridges the built-in Elmo Echelon companions into EFT's Friends list, Pre-Raid Group Lobby
    /// (MatchMakerAcceptScreen 3D squad formation + Invite/Kick/Disband), and Raid Loading Screen
    /// (MatchmakerTimeHasCome / PartyInfoPanel), while caching prepared raid profiles for 0-delay raid spawn.
    /// Compatible with Standalone SPT, Fika 2.4.x, and MiyakoCarryService (MCS).
    /// </summary>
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
        // The loading panel may be given the main profile even for a Scav run.
        // A cached roster alone is never a reason to populate a new loading view.
        private bool loadingAsPmc50;
        private int loadingGroupLimit50 = 5;
        private int loadingHumanCount50;
        private bool matchingStarted50;
        private int lobbyGeneration50;

        private EchelonTacticalHud.LoadingText loadingText;
        private bool queuedLoadingText;

        internal static void StepLoadingText(EchelonTacticalHud hud, DestroyerAppearance owner, bool inBattle)
        {
            var bridge = activeBridge;
            if (!inBattle && bridge != null && bridge.matchingStarted50 && bridge.loadingAsPmc50 &&
                ReferenceEquals(bridge.manager?.Owner, owner))
                VoiceSubtitleOverlay.PrepareLoadingCaptionCode(owner);
            var pending = bridge?.loadingText;
            if (pending == null) return;
            bool keep = false;
            try
            {
                keep = !inBattle && bridge.matchingStarted50 && bridge.loadingAsPmc50 &&
                    ReferenceEquals(bridge.manager?.Owner, owner) && pending.Step(hud);
            }
            catch (Exception) { /* An unavailable typeface must not interfere with HUD updates. */ }
            if (!keep && ReferenceEquals(bridge.loadingText, pending))
            {
                bridge.loadingText = null;
            }
        }

        // Quick Ready may skip roster preparation. Read the local selections for
        // font warm-up only. Never register a member or change the displayed party.
        private void QueueQuickHudText(Profile profile)
        {
            if (!matchingStarted50 || !loadingAsPmc50 || queuedLoadingText || loadingText != null ||
                loadingHumanCount50 > 1 || loadingGroupLimit50 < 2 || ExiliumLanguage.Active) return;
            try
            {
                var owner = manager?.Owner;
                if (owner?.Assignments == null || owner.Catalog == null || string.IsNullOrEmpty(profile?.Id)) return;
                var slots = manager.BuildRequestedSlotsForProfile(profile.Id);
                if (slots == null || slots.Count == 0) return;
                var text = new EchelonTacticalHud.LoadingText();
                foreach (var slot in slots)
                    text.Add(slot.seat, slot.nickname, slot.dollId);
                loadingText = text;
                queuedLoadingText = true;
            }
            catch (Exception) { /* The live HUD can still populate its own font. */ }
        }

        private bool CanInjectLobby50()
        {
            if (activeBridge != this || suppressLobbyGroupInjection || !loadingAsPmc50 ||
                currentLobbyScreen == null || EchelonRaidManager.IsRemoteFikaClient()) return false;
            var settings = currentLobbyScreen._raidSettings;
            return settings?.Side == ESideType.Pmc && !settings.isInTransition &&
                currentLobbyScreen._offlineRaidSettings?.isInTransition != true &&
                !IsPartyFollower50(currentLobbyScreen.MatchmakerPlayersController);
        }

        private bool CanInviteEscort50()
        {
            if (!CanInjectLobby50()) return false;
            var mm = currentLobbyScreen.MatchmakerPlayersController;
            if (mm == null || mm.Disposed || mm.GroupPlayers == null) return false;
            var self = Gfl2Cast.As<RaidPlayer>(ControllerCurrentPlayerField?.GetValue(mm));
            if (self == null) return false;
            // A prepared escort may not have reached the native preview yet.
            int humans = 1;
            var seats = new HashSet<int>(GetActiveDeployedEntries().Select(e => e.Seat));
            foreach (var p in mm.GroupPlayers)
            {
                if (p == null || p.AccountId == self.AccountId) continue;
                if (TryParseEchelonAid(p.AccountId, out int seat)) seats.Add(seat);
                else humans++;
            }
            return humans + seats.Count < LobbyGroupLimit50(mm);
        }

        private string cachedLocationId = "";
        private string cachedCommanderId;
        private List<EchelonSlotPayload> cachedSlots;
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

        private static void ResetClosedLobby50()
        {
            var bridge = activeBridge;
            // Close may precede a legitimate loading panel. Reset only on
            // returning to selection or the menu, never over a new open lobby.
            if (bridge == null || bridge.currentLobbyScreen != null) return;
            bridge.loadingText = null;
            bridge.queuedLoadingText = false;
            bridge.matchingStarted50 = false;
            bridge.loadingAsPmc50 = false;
            bridge.loadingGroupLimit50 = 5;
            bridge.loadingHumanCount50 = 0;
            bridge.cachedCommanderRaidPlayer = null;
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
                AccessTools.DeclaredMethod(typeof(MatchMakerAcceptScreen), nameof(MatchMakerAcceptScreen.RaidReadyStatusChangedHandler)),
                prefix: new HarmonyMethod(typeof(EchelonLobbyGroupBridge), nameof(OnRaidReadyStatusChangedPrefix)));

            TryPatch(harmony,
                AccessTools.DeclaredMethod(typeof(MatchmakerOperation), nameof(MatchmakerOperation.ShowMatchmakerSideSelection)),
                prefix: new HarmonyMethod(typeof(EchelonLobbyGroupBridge), nameof(ResetClosedLobby50)));
            TryPatch(harmony,
                AccessTools.DeclaredMethod(typeof(TarkovApplication), nameof(TarkovApplication.OnAbortFinished)),
                prefix: new HarmonyMethod(typeof(EchelonLobbyGroupBridge), nameof(ResetClosedLobby50)));
            TryPatch(harmony,
                AccessTools.DeclaredMethod(typeof(TarkovApplication), nameof(TarkovApplication.ComebackToMainMenu)),
                prefix: new HarmonyMethod(typeof(EchelonLobbyGroupBridge), nameof(ResetClosedLobby50)));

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


            // MatchMakerPlayerPreview.Show calls Transliteration.Transliterate(_mainProfileInfo.SavageNickname)
            // unconditionally before binding VisualChanged -> _playerModelView.Show; guard null strings so
            // companion previews (which have no Scav sub-profile) never throw NullReferenceException.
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

        // ===================== RAID HANDOFF CACHE =====================
        private bool ReuseLobbyRoster(string commanderId, string locationId, List<EchelonSlotPayload> slots)
        {
            lock (cacheLock)
            {
                if (cachedPreparedEntries.Count > 0 && cachedCommanderId == commanderId &&
                    string.Equals(cachedLocationId, locationId, StringComparison.OrdinalIgnoreCase) &&
                    EchelonSlotPayload.SameRoster(cachedSlots, slots) &&
                    Time.unscaledTime - cachedAtUnscaledTime < 300f) return true;

                // Invalidate before sending a replacement. A cancelled request
                // can still change the server's last squad (A -> B -> A).
                cachedSlots = null;
                cachedPreparedEntries.Clear();
                return false;
            }
        }

        internal EchelonPrepareResponse TryConsumePreparedRaid(string commanderId, string locationId, List<EchelonSlotPayload> activeSlots)
        {
            if (string.IsNullOrEmpty(commanderId) || activeSlots == null || activeSlots.Count == 0)
                return null;

            lock (cacheLock)
            {
                // The server replaces its squad record on the next request, even
                // after a cache miss. Keep visuals but never reuse stale profiles.
                var offeredSlots = cachedSlots;
                cachedSlots = null;
                if (cachedPreparedEntries.Count == 0 || offeredSlots == null || cachedCommanderId != commanderId)
                    return null;
                if (Time.unscaledTime - cachedAtUnscaledTime > 900f)
                    return null;
                if (string.IsNullOrEmpty(locationId) ||
                    !string.Equals(locationId, cachedLocationId, StringComparison.OrdinalIgnoreCase))
                {
                    return null;
                }

                var matchedDtos = new List<EchelonGeneratedMemberDto>(activeSlots.Count);
                for (int i = 0; i < activeSlots.Count; i++)
                {
                    var req = activeSlots[i];
                    if (req == null || !offeredSlots.Exists(req.Matches)) return null;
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
                    demoTier = matchedDtos.Count == 0 ? 0 : matchedDtos[0].preparedTier,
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
                // The same native contacts list survives a return to side selection.
                var desired = CanInjectLobby50() && commanderProfile != null
                    ? BuildAssignedFriendMembers(commanderProfile) : new List<UpdatableChatMember>();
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
        private void BeginLobbyPreparation(MatchMakerAcceptScreen screen, IEftSession session, RaidSettings raidSettings)
        {
            currentLobbyScreen = screen;
            currentSession = session;
            // A Show can reuse the very same screen. Capture an epoch, not its pointer.
            ++lobbyGeneration50;
            loadingText = null;
            queuedLoadingText = false;
            matchingStarted50 = false;
            var controller = screen?.MatchmakerPlayersController;
            loadingAsPmc50 = screen != null && raidSettings?.Side == ESideType.Pmc && !raidSettings.isInTransition &&
                screen._offlineRaidSettings?.isInTransition != true && !IsPartyFollower50(controller) &&
                !EchelonRaidManager.IsRemoteFikaClient();
            loadingGroupLimit50 = loadingAsPmc50 ? LobbyGroupLimit50(controller) : 0;
            loadingHumanCount50 = loadingAsPmc50 ? CountLobbyHumans50(controller) : 0;
            cachedCommanderRaidPlayer = null;
            if (!loadingAsPmc50)
            {
                suppressLobbyGroupInjection = true;
                if (session?.SocialNetwork?.FriendsList != null)
                    SyncBindableFriendsList(session.SocialNetwork.FriendsList, null);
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
                        cachedSlots = null;
                    }
                    ApplyCachedSquadToLobbyUi(screen);
                    return;
                }

                string locId = !string.IsNullOrEmpty(raidSettings?.LocationId) ? raidSettings.LocationId : "factory4_day";

                if (!ReuseLobbyRoster(selfProfileId, locId, allAssignedSlots))
                {
                    var reqPayload = new EchelonPreparePayload
                    {
                        protocol = 1,
                        demoTier = allAssignedSlots[0].presetTier,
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
                            if (!token.IsCancellationRequested)
                                BuildCachedEntriesOnMainThread(screen, selfProfileId, locId, allAssignedSlots, respJson);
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

        private void BuildCachedEntriesOnMainThread(MatchMakerAcceptScreen screen, string commanderId, string locId,
            List<EchelonSlotPayload> slots, string respJson)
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
                    dto.preparedTier = resp.demoTier;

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
                cachedCommanderId = commanderId;
                cachedSlots = slots;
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
            if (!CanInviteEscort50())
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

            return !anyOtherHumans;
        }

        private static bool IsPartyFollower50(MatchmakerPlayersController mm)
        {
            if (mm == null || mm.Disposed) return false;
            // A newly joined party may not have received its first player list yet.
            if (mm.CurrentProfileMatchingStatus == EMatchingType.GroupPlayer ||
                mm.MatchingStatus == EMatchingStatus.GroupPlayer) return true;
            var self = Gfl2Cast.As<RaidPlayer>(ControllerCurrentPlayerField?.GetValue(mm));
            return self != null && mm.GroupPlayers != null && mm.GroupPlayers.Any(p =>
                p != null && p.IsLeader && p.AccountId != self.AccountId && !TryParseEchelonAid(p.AccountId, out _));
        }

        private static int LobbyGroupLimit50(MatchmakerPlayersController mm)
        {
            if (mm == null || mm.Disposed) return 5;
            if (mm.MatchingStatus == EMatchingStatus.GroupExceedsLocationLimit) return 0;
            int lobby = mm.MaxLobbyGroupPlayerCount;
            int limit = lobby > 0 ? Math.Min(5, lobby) : 5;
            if (mm.EnforceLocationGroupLimit)
            {
                int map = mm.MaxGroupPlayersCount;
                if (map > 0) limit = Math.Min(limit, map);
            }
            return limit;
        }

        private static int CountLobbyHumans50(MatchmakerPlayersController mm)
        {
            if (mm == null || mm.Disposed || mm.GroupPlayers == null) return 0;
            var self = Gfl2Cast.As<RaidPlayer>(ControllerCurrentPlayerField?.GetValue(mm));
            int others = mm.GroupPlayers.Count(p => p != null && !TryParseEchelonAid(p.AccountId, out _) &&
                (self == null || p.AccountId != self.AccountId));
            return others + (self == null ? 0 : 1);
        }

        private void ApplyCachedSquadToLobbyUi(MatchMakerAcceptScreen screen)
        {
            if (!CanInjectLobby50() || !Gfl2Ref.Same(screen, currentLobbyScreen)) return;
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
                // Never take leadership from a human party or override native map restrictions.
                loadingHumanCount50 = CountLobbyHumans50(mm);
                loadingGroupLimit50 = LobbyGroupLimit50(mm);
                bool localOnly = currentPlayer != null && loadingHumanCount50 == 1 && loadingGroupLimit50 > 0;
                int seats = currentPlayer == null ? 0 : Math.Max(0, loadingGroupLimit50 - loadingHumanCount50);
                if (activeEntries.Count > seats)
                    activeEntries.RemoveRange(seats, activeEntries.Count - seats);

                // Synchronize GroupPlayers BindableList directly AND trigger GetGroupStatus so EFT's native
                // MatchMakerGroupPreview 3D stage, member counter, and context menus update seamlessly!
                var stale = mm.GroupPlayers.Where(p => p != null && TryParseEchelonAid(p.AccountId, out int s) && activeEntries.All(a => a.Seat != s)).ToList();
                for (int i = stale.Count - 1; i >= 0; --i)
                    mm.GroupPlayers.Remove(stale[i]);

                if (activeEntries.Count > 0)
                {
                    if (localOnly)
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

                    if (localOnly)
                        screen.MatchingTypeUpdate(EMatchingType.GroupLeader);
                }
                else
                {
                    if (localOnly)
                    {
                        if (currentPlayer != null)
                            currentPlayer.IsLeader = false;
                        screen.MatchingTypeUpdate(EMatchingType.Single);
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
            if (!CanInjectLobby50()) return serverPlayers;

            var raidSettings = Gfl2Cast.As<RaidSettings>(ScreenRaidSettingsField?.GetValue(screen));
            if (raidSettings != null && raidSettings.IsScav)
                return serverPlayers;

            var activeEntries = GetActiveDeployedEntries();
            if (activeEntries.Count == 0)
                return serverPlayers;

            var mm = Gfl2Cast.As<MatchmakerPlayersController>(ScreenMatchmakerField?.GetValue(screen));
            if (mm == null || mm.Disposed || mm.GroupPlayers == null) return serverPlayers;
            var currentPlayer = Gfl2Cast.As<RaidPlayer>(ControllerCurrentPlayerField?.GetValue(mm));
            if (currentPlayer == null) return serverPlayers;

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

            // An incomplete network reply cannot establish a solo group. Keep the
            // server's rows unchanged while a known human is missing from the reply.
            if ((merged.Count > 0 && !merged.Any(p => p.AccountId == currentPlayer.AccountId)) ||
                mm.GroupPlayers.Any(p => p != null && p.AccountId != currentPlayer.AccountId &&
                    !TryParseEchelonAid(p.AccountId, out _) && !merged.Any(q => q.AccountId == p.AccountId)))
                return serverPlayers;
            int limit = LobbyGroupLimit50(mm);
            if (merged.Count >= limit) return merged.ToArray();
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

            for (int i = 0; i < activeEntries.Count && merged.Count < limit; i++)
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
            if (!bridge.CanInjectLobby50()) return;
            int generation = bridge.lobbyGeneration50;
            callback = (Action<Result<MatchmakerGroupStatus<RaidSettings>>>)(res =>
            {
                try
                {
                    if (generation == bridge.lobbyGeneration50 && bridge.CanInjectLobby50() && res.Succeed && res.Value != null)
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
            if (!bridge.CanInjectLobby50()) return;
            int generation = bridge.lobbyGeneration50;
            callback = (Action<Result<MatchmakerPlayersStatus>>)(res =>
            {
                try
                {
                    if (generation == bridge.lobbyGeneration50 && bridge.CanInjectLobby50() && res.Succeed && res.Value != null)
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
                            int insertAt = 0;
                            for (int i = 0; i < standby.Count; i++)
                            {
                                if (standby[i].ReadyListMember != null)
                                    list.Insert(insertAt++, standby[i].ReadyListMember);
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
            if (!bridge.CanInviteEscort50())
            {
                // A stale synthetic invite must never reach the server or change the saved squad.
                callback?.Invoke(new Result<GroupInviteResponse>(new GroupInviteResponse { requestId = accountId }));
                return false;
            }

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
            if (!bridge.CanInjectLobby50())
            {
                callback?.Invoke(new SuccessfulResult());
                return false;
            }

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
            if (bridge == null || !bridge.CanInjectLobby50())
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
                // A delayed button click can arrive after Back. Direct Ready has
                // separate operation and application hooks and needs no live screen.
                if (__instance == null || activeBridge?.currentLobbyScreen == null ||
                    !Gfl2Ref.Same(activeBridge.currentLobbyScreen, __instance)) return;
                ForceLocalSoloIfNoHumans50(null, __instance?.MatchmakerPlayersController,
                    __instance?._raidSettings, __instance?._offlineRaidSettings, logRoute: false);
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
                    if (__instance == null || !Gfl2Ref.Same(bridge.currentLobbyScreen, __instance)) return;
                    ++bridge.lobbyGeneration50;
                    if (!bridge.matchingStarted50) bridge.loadingAsPmc50 = false;
                    bridge.currentSession = null;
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
            // The application and the active operation can expose distinct controllers
            // during the final handoff. Neither is allowed to discard a known party.
            var operationController = mo?.MatchmakerPlayersController;
            mm = mm ?? operationController;
            bool separate = operationController != null && !Gfl2Ref.Same(mm, operationController);
            var offlineSettings = mo?._offlineRaidSettings;
            bool transit = primarySettings?.isInTransition == true || secondarySettings?.isInTransition == true ||
                offlineSettings?.isInTransition == true;
            bool follower = mo?.MatchingType == EMatchingType.GroupPlayer || IsPartyFollower50(mm) ||
                (separate && IsPartyFollower50(operationController));
            bool unknownParty = !string.IsNullOrEmpty(mo?.GroupId) && (mm == null || mm.Disposed || mm.GroupPlayers == null ||
                (separate && (operationController.Disposed || operationController.GroupPlayers == null)));
            var bridge = activeBridge;
            if (bridge != null)
            {
                bridge.suppressLobbyGroupInjection = true;
                bridge.matchingStarted50 = primarySettings != null && !transit && !follower && !unknownParty;
                bridge.loadingAsPmc50 = bridge.matchingStarted50 && primarySettings.Side == ESideType.Pmc &&
                    !EchelonRaidManager.IsRemoteFikaClient();
                bridge.loadingGroupLimit50 = LobbyGroupLimit50(mm);
                bridge.loadingHumanCount50 = CountLobbyHumans50(mm);
                if (separate)
                {
                    bridge.loadingGroupLimit50 = Math.Min(bridge.loadingGroupLimit50, LobbyGroupLimit50(operationController));
                    bridge.loadingHumanCount50 = Math.Max(bridge.loadingHumanCount50, CountLobbyHumans50(operationController));
                }
                bridge.CancelLobbyPrep();
            }

            bool soloNoHumanGroup = StripSyntheticEchelonFromController(mm);
            if (separate)
                soloNoHumanGroup &= StripSyntheticEchelonFromController(operationController);
            if (!soloNoHumanGroup || follower || transit || unknownParty || primarySettings == null || EchelonRaidManager.IsRemoteFikaClient())
                return;

            // Scav skips the offline setup page. Local Ready clears IsPveOffline
            // and applies the offline copy (including Side) back to the main one.
            // Synchronize just the selection, leaving map/time/bots to EFT.
            var chosenSide = primarySettings.Side;

            // Only an actual local departure can normalize the commander's state.
            // Closing a screen, browsing Scav or visiting a remote lobby is read-only.
            if (mm != null && !mm.Disposed && mm.GroupPlayers != null)
            {
                var self = Gfl2Cast.As<RaidPlayer>(ControllerCurrentPlayerField?.GetValue(mm));
                if (self != null)
                {
                    self.IsLeader = false;
                    self.IsReady = true;
                    if (mm.GroupPlayers.Count == 0)
                        mm.GroupPlayers.Add(self);
                }
            }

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
                // OnlinePveRaid uses a location key specific to the current side.
                if ((chosenSide == ESideType.Savage || chosenSide == ESideType.Pmc) && rs.Side != chosenSide)
                    rs.Side = chosenSide;
                if (!rs.Local || !rs.IsPveOffline || rs.OnlinePveRaid)
                    rerouted = true;
                rs.RaidMode = ERaidMode.Local;
                rs.IsPveOffline = true;
                rs.OnlinePveRaid = false;
            }
            Normalize(primarySettings);
            if (!Gfl2Ref.Same(secondarySettings, primarySettings))
                Normalize(secondarySettings);
            if (offlineSettings != null && !Gfl2Ref.Same(offlineSettings, primarySettings) &&
                !Gfl2Ref.Same(offlineSettings, secondarySettings))
                Normalize(offlineSettings);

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
                var mo = __instance.MatchmakerOperation;
                var appSettings = __instance._raidSettings;
                if (mo == null && appSettings != null)
                {
                    // A menu operation may outlive a cancelled selection.
                    var menuMatchmaker = __instance._menuOperation?.Matchmaker;
                    if (Gfl2Ref.Same(menuMatchmaker?._raidSettings, appSettings))
                        mo = menuMatchmaker;
                }
                var mm = __instance.Matchmaker ?? mo?.MatchmakerPlayersController;
                // The application can hold a separate copy at the final handoff.
                // The live operation owns the selection, including map-page Ready.
                ForceLocalSoloIfNoHumans50(mo, mm, mo?._raidSettings ?? appSettings, appSettings, logRoute: true);
            }
            catch (Exception e)
            {
                Rendering.Plugin.Log?.LogWarning("[GFL2-Echelon] OnTarkovAppReadyToStartMatchingPrefix warning: " + e.Message);
            }
        }

        private static void OnPartyInfoPanelShowPrefix(ref BindableList<RaidPlayer> groupPlayers, Profile profile)
        {
            var bridge = activeBridge;
            if (bridge == null)
                return;

            try
            {
                int limit = bridge.loadingGroupLimit50;
                bool showEscorts = bridge.loadingAsPmc50 && profile != null && limit > 0 &&
                    (bridge.currentLobbyScreen == null || bridge.matchingStarted50 || bridge.CanInjectLobby50()) &&
                    profile.Side != EPlayerSide.Savage && !EchelonRaidManager.IsRemoteFikaClient();
                var activeEntries = showEscorts ? bridge.GetActiveDeployedEntries() : null;
                if (showEscorts && activeEntries?.Count == 0 && (groupPlayers?.Count ?? 0) <= 1)
                    bridge.QueueQuickHudText(profile);
                bool hasCachedSeats = groupPlayers != null && groupPlayers.Any(p =>
                    p != null && TryParseEchelonAid(p.AccountId, out _));
                if (!hasCachedSeats && (activeEntries == null || activeEntries.Count == 0 || groupPlayers?.Count >= limit))
                    return;

                // The native list also backs the next lobby. Overlay only this loading view.
                var visible = new BindableList<RaidPlayer>();
                if (groupPlayers != null)
                    foreach (var p in groupPlayers)
                        if (p != null && !TryParseEchelonAid(p.AccountId, out _))
                            visible.Add(p);
                groupPlayers = visible;
                // A partial loading reply cannot establish that a human's seat is free.
                if (activeEntries == null || activeEntries.Count == 0 ||
                    (bridge.loadingHumanCount50 > 1 && visible.Count < bridge.loadingHumanCount50))
                    return;

                if (groupPlayers.Count == 0 && bridge.cachedCommanderRaidPlayer != null)
                {
                    groupPlayers.Add(bridge.cachedCommanderRaidPlayer);
                }

                for (int i = 0; i < activeEntries.Count; i++)
                {
                    if (groupPlayers.Count >= limit) break;
                    var entry = activeEntries[i];
                    var rp = entry?.RaidMember;
                    if (rp == null) continue;

                    bridge.manager?.Owner?.RegisterLocalEscortImmediate(
                        entry.Profile?.Id,
                        entry.Dto?.equipmentId,
                        entry.Dto?.nickname,
                        entry.Seat);

                    if (!groupPlayers.Any(existing => existing != null && existing.AccountId == rp.AccountId))
                    {
                        groupPlayers.Add(rp);
                        if (!bridge.queuedLoadingText && bridge.matchingStarted50 && showEscorts)
                        {
                            bridge.loadingText ??= new EchelonTacticalHud.LoadingText();
                            bridge.loadingText.Add(entry.Seat, entry.Dto?.nickname, entry.Dto?.dollId);
                        }
                    }
                }
                if (!bridge.queuedLoadingText && bridge.loadingText != null)
                {
                    bridge.queuedLoadingText = true;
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
