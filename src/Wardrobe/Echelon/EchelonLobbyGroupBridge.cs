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
using Gfl2.Destroyer.Rendering;
using HarmonyLib;
using JsonType;
using Newtonsoft.Json;
using SPT.Common.Http;
using UI.Matchmaker.Group;
using UnityEngine;
using PartyPlayerItem = EFT.UI.UI.Matchmaker.PartyPlayerItem;

namespace Gfl2.Destroyer;

internal sealed class EchelonLobbyGroupBridge : IDisposable
{
	internal sealed class PreparedMemberEntry
	{
		public int Seat;

		public int Aid;

		public EchelonGeneratedMemberDto Dto;

		public Profile Profile;

		public GroupPlayer GroupMember;

		public GroupPlayer ReadyListMember;

		public RaidPlayer RaidMember;
	}

	internal const int BaseEchelonAid = 8829100;

	private const string FriendMongoPrefix = "67f0ec00000000000";

	private static EchelonLobbyGroupBridge activeBridge;

	private readonly EchelonRaidManager manager;

	private readonly object cacheLock = new object();

	private MatchMakerAcceptScreen currentLobbyScreen;

	private IEftSession currentSession;

	private CancellationTokenSource lobbyPrepCts;

	private volatile bool suppressLobbyGroupInjection;

	private string cachedLocationId = "";

	private string cachedAllAssignedSig = "";
	private int cachedRequestedTier;
	private int cachedConfirmedTier;

	private float cachedAtUnscaledTime = -999f;

	private readonly List<PreparedMemberEntry> cachedPreparedEntries = new List<PreparedMemberEntry>(4);

	private RaidPlayer cachedCommanderRaidPlayer;

	private static FieldInfo ScreenMatchmakerField => EftReflectionBindings.ScreenMatchmakerField;

	private static FieldInfo ScreenSessionField => EftReflectionBindings.ScreenSessionField;

	private static FieldInfo ScreenProfileField => EftReflectionBindings.ScreenProfileField;

	private static FieldInfo ScreenRaidSettingsField => EftReflectionBindings.ScreenRaidSettingsField;

	private static FieldInfo ScreenAcceptButtonField => EftReflectionBindings.ScreenAcceptButtonField;

	private static FieldInfo ControllerCurrentPlayerField => EftReflectionBindings.ControllerCurrentPlayerField;

	private static MethodInfo ControllerGetGroupStatusMethod => EftReflectionBindings.ControllerGetGroupStatusMethod;

	private static FieldInfo MenuOperationMatchmakerField => EftReflectionBindings.MenuOperationMatchmakerField;

	private static FieldInfo TarkovAppRaidSettingsField => EftReflectionBindings.TarkovAppRaidSettingsField;

	private static FieldInfo TarkovAppMenuOperationField => EftReflectionBindings.TarkovAppMenuOperationField;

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
		if (activeBridge == this)
		{
			activeBridge = null;
		}
	}

	internal void ReleaseCompletedRaid()
	{
		CancelLobbyPrep();
		currentLobbyScreen = null;
		currentSession = null;
		cachedCommanderRaidPlayer = null;
		lock (cacheLock)
		{
			cachedPreparedEntries.Clear();
			cachedAllAssignedSig = (cachedLocationId = "");
			cachedAtUnscaledTime = -999f;
		}
	}

	private void CancelLobbyPrep()
	{
		if (lobbyPrepCts != null)
		{
			try
			{
				lobbyPrepCts.Cancel();
				lobbyPrepCts.Dispose();
			}
			catch
			{
			}
			lobbyPrepCts = null;
		}
	}

	internal static bool TryParseEchelonAid(string accountId, out int seat)
	{
		seat = 0;
		if (string.IsNullOrEmpty(accountId))
		{
			return false;
		}
		if (!int.TryParse(accountId.Trim(), out var result))
		{
			return false;
		}
		int num = result - 8829100;
		if (num >= 1 && num <= 4)
		{
			seat = num;
			return true;
		}
		return false;
	}

	internal static bool IsEchelonFriendId(string id)
	{
		if (!string.IsNullOrEmpty(id))
		{
			return id.StartsWith("67f0ec00000000000", StringComparison.OrdinalIgnoreCase);
		}
		return false;
	}

	internal void InstallPatches(Harmony harmony)
	{
		if (harmony != null)
		{
			TryPatch(harmony, AccessTools.DeclaredMethod(typeof(ClientBackendSession), "GetFriendsList"), new HarmonyMethod(typeof(EchelonLobbyGroupBridge), "OnGetFriendsListPrefix"));
			TryPatch(harmony, AccessTools.DeclaredMethod(typeof(FriendListInvitePlayerPanel), "Show"), new HarmonyMethod(typeof(EchelonLobbyGroupBridge), "OnFriendListPanelShowPrefix"));
			TryPatch(harmony, AccessTools.DeclaredMethod(typeof(EftClientBackendSession), "GetGroupStatus"), new HarmonyMethod(typeof(EchelonLobbyGroupBridge), "OnGetGroupStatusPrefix"));
			TryPatch(harmony, AccessTools.DeclaredMethod(typeof(ClientBackendSession), "GetRaidReadyStatus"), new HarmonyMethod(typeof(EchelonLobbyGroupBridge), "OnGetRaidReadyStatusPrefix"));
			TryPatch(harmony, AccessTools.DeclaredMethod(typeof(ClientBackendSession), "SendGroupInvite"), new HarmonyMethod(typeof(EchelonLobbyGroupBridge), "OnSendGroupInvitePrefix"));
			TryPatch(harmony, AccessTools.DeclaredMethod(typeof(ClientBackendSession), "RemovePlayerFromGroup"), new HarmonyMethod(typeof(EchelonLobbyGroupBridge), "OnRemovePlayerFromGroupPrefix"));
			TryPatch(harmony, AccessTools.DeclaredMethod(typeof(ClientBackendSession), "DisbandRaidGroup"), new HarmonyMethod(typeof(EchelonLobbyGroupBridge), "OnDisbandRaidGroupPrefix"));
			TryPatch(harmony, AccessTools.Method(typeof(MatchMakerAcceptScreen), "Show", new Type[3]
			{
				typeof(IEftSession),
				typeof(RaidSettings),
				typeof(RaidSettings)
			}), null, new HarmonyMethod(typeof(EchelonLobbyGroupBridge), "OnMatchMakerAcceptShowPostfix"));
			TryPatch(harmony, AccessTools.DeclaredMethod(typeof(MatchMakerAcceptScreen), "MatchingAvailabilityChanged"), new HarmonyMethod(typeof(EchelonLobbyGroupBridge), "OnMatchingAvailabilityChangedPrefix"), new HarmonyMethod(typeof(EchelonLobbyGroupBridge), "OnMatchingAvailabilityChangedPostfix"));
			TryPatch(harmony, AccessTools.DeclaredMethod(typeof(MatchMakerAcceptScreen), "RaidReadyStatusChangedHandler"), new HarmonyMethod(typeof(EchelonLobbyGroupBridge), "OnRaidReadyStatusChangedPrefix"));
			TryPatch(harmony, AccessTools.DeclaredMethod(typeof(MatchMakerAcceptScreen), "GameStart"), new HarmonyMethod(typeof(EchelonLobbyGroupBridge), "OnMatchMakerGameStartPrefix"));
			TryPatch(harmony, AccessTools.DeclaredMethod(typeof(MatchMakerAcceptScreen), "Close"), new HarmonyMethod(typeof(EchelonLobbyGroupBridge), "OnMatchMakerAcceptClosePrefix"));
			TryPatch(harmony, AccessTools.DeclaredMethod(typeof(MainMenuShowOperation), "method_52"), new HarmonyMethod(typeof(EchelonLobbyGroupBridge), "OnMainMenuShowAcceptScreenPrefix"));
			TryPatch(harmony, AccessTools.DeclaredMethod(typeof(MainMenuShowOperation), "method_27"), new HarmonyMethod(typeof(EchelonLobbyGroupBridge), "OnMainMenuStartMatchingPrefix"));
			TryPatch(harmony, AccessTools.DeclaredMethod(typeof(TarkovApplication), "OnReadyToStartMatchingAsync"), new HarmonyMethod(typeof(EchelonLobbyGroupBridge), "OnTarkovAppReadyToStartMatchingPrefix"));
			TryPatch(harmony, AccessTools.DeclaredMethod(typeof(PartyPlayerItem), "Show", new[] { typeof(RaidPlayer) }), postfix: new HarmonyMethod(typeof(EchelonLobbyGroupBridge), nameof(OnPartyPlayerShowPostfix)));
			MethodInfo methodInfo = AccessTools.DeclaredMethod(typeof(PartyInfoPanel), "Show");
			if (methodInfo != null)
			{
				HarmonyMethod prefix = new HarmonyMethod(typeof(EchelonLobbyGroupBridge), "OnPartyInfoPanelShowPrefix")
				{
					priority = 200
				};
				TryPatch(harmony, methodInfo, prefix);
			}
			MethodInfo methodInfo2 = AccessTools.DeclaredMethod(typeof(PartyInfoPanel), "CG_method_3");
			if (methodInfo2 != null)
			{
				TryPatch(harmony, methodInfo2, new HarmonyMethod(typeof(EchelonLobbyGroupBridge), "OnPartyInfoEquipClickGuardPrefix"));
			}
			MethodInfo methodInfo3 = AccessTools.DeclaredMethod(typeof(Transliteration), "Transliterate", new Type[1] { typeof(string) });
			if (methodInfo3 != null)
			{
				TryPatch(harmony, methodInfo3, new HarmonyMethod(typeof(EchelonLobbyGroupBridge), "OnTransliterateNullGuardPrefix"));
			}
		}
	}

	private static void TryPatch(Harmony harmony, MethodBase target, HarmonyMethod prefix = null, HarmonyMethod postfix = null)
	{
		if (target == null)
		{
			return;
		}
		try
		{
			harmony.Patch(target, prefix, postfix);
		}
		catch (Exception ex)
		{
			Plugin.Log?.LogWarning("[GFL2-Echelon] Optional lobby hook skipped (" + target.DeclaringType?.Name + "." + target.Name + "): " + ex.GetBaseException().Message);
		}
	}

	internal EchelonPrepareResponse TryConsumePreparedRaid(string locationId, List<EchelonSlotPayload> activeSlots)
	{
		if (activeSlots == null || activeSlots.Count == 0)
		{
			return null;
		}
		lock (cacheLock)
		{
			if (cachedPreparedEntries.Count == 0 || cachedRequestedTier != activeSlots[0].requestedTier)
			{
				return null;
			}
			if (Time.unscaledTime - cachedAtUnscaledTime > 900f)
			{
				return null;
			}
			if (!string.IsNullOrEmpty(locationId) && !string.IsNullOrEmpty(cachedLocationId) && !string.Equals(locationId, cachedLocationId, StringComparison.OrdinalIgnoreCase))
			{
				return null;
			}
			List<EchelonGeneratedMemberDto> list = new List<EchelonGeneratedMemberDto>(activeSlots.Count);
			for (int i = 0; i < activeSlots.Count; i++)
			{
				EchelonSlotPayload req = activeSlots[i];
				PreparedMemberEntry preparedMemberEntry = cachedPreparedEntries.FirstOrDefault((PreparedMemberEntry e) => e != null && e.Seat == req.seat && string.Equals(e.Dto?.dollId, req.dollId, StringComparison.OrdinalIgnoreCase));
				if (preparedMemberEntry?.Dto == null)
				{
					return null;
				}
				list.Add(preparedMemberEntry.Dto);
			}
			return new EchelonPrepareResponse
			{
				protocol = 1,
				demoTier = cachedConfirmedTier,
				members = list.ToArray()
			};
		}
	}

	private List<UpdatableChatMember> BuildAssignedFriendMembers(Profile commanderProfile)
	{
		List<UpdatableChatMember> list = new List<UpdatableChatMember>(4);
		DestroyerAppearance destroyerAppearance = manager?.Owner;
		if (destroyerAppearance?.Assignments == null || destroyerAppearance.Catalog == null)
		{
			return list;
		}
		if (EchelonRaidManager.IsRemoteFikaClient())
		{
			return list;
		}
		string text = commanderProfile?.Id ?? "";
		HashSet<int> hashSet = new HashSet<int>();
		if (EchelonSettings.Current.YieldToMcsWhenActive && !string.IsNullOrEmpty(text))
		{
			destroyerAppearance.HasActiveMcsEscorts(text, hashSet);
		}
		int level = Mathf.Clamp(commanderProfile?.Info?.Level ?? 35, 20, 79);
		EChatMemberSide side = (((commanderProfile?.Side ?? EPlayerSide.Usec) != EPlayerSide.Bear) ? EChatMemberSide.Usec : EChatMemberSide.Bear);
		for (int i = 1; i <= 4; i++)
		{
			if (hashSet.Contains(i))
			{
				continue;
			}
			string[] customPool = destroyerAppearance.Assignments.GetCustomPool("escort." + i);
			if (customPool == null || customPool.Length == 0)
			{
				continue;
			}
			string text2 = customPool[0];
			if (!string.IsNullOrEmpty(text2) && !(text2 == "$original"))
			{
				string nickname = CleanDisplayName(destroyerAppearance.Catalog.FindPlayable(text2)?.Character?.name ?? ExiliumLanguage.Choice("战术人形 #" + i, "Tactical Doll #" + i));
				int num = 8829100 + i;
				UpdatableChatMember updatableChatMember = new UpdatableChatMember("67f0ec00000000000" + num.ToString("D7"))
				{
					AccountId = num.ToString()
				};
				if (updatableChatMember.Info != null)
				{
					updatableChatMember.Info.Nickname = ExiliumLanguage.Display(nickname);
					updatableChatMember.Info.Side = side;
					updatableChatMember.Info.Level = level;
					updatableChatMember.Info.MemberCategory = EMemberCategory.UniqueId;
					updatableChatMember.Info.SelectedMemberCategory = EMemberCategory.UniqueId;
					updatableChatMember.Info.Ignored = false;
					updatableChatMember.Info.Banned = false;
				}
				list.Add(updatableChatMember);
			}
		}
		return list;
	}

	private void SyncBindableFriendsList(BindableList<UpdatableChatMember> friendsList, Profile commanderProfile)
	{
		if (friendsList == null)
		{
			return;
		}
		try
		{
			List<UpdatableChatMember> list = BuildAssignedFriendMembers(commanderProfile);
			Dictionary<string, UpdatableChatMember> dictionary = list.ToDictionary((UpdatableChatMember m) => m.AccountId, StringComparer.Ordinal);
			List<UpdatableChatMember> list2 = new List<UpdatableChatMember>();
			foreach (UpdatableChatMember friends in friendsList)
			{
				if (friends != null && (TryParseEchelonAid(friends.AccountId, out var _) || IsEchelonFriendId(friends.Id)) && !dictionary.ContainsKey(friends.AccountId ?? ""))
				{
					list2.Add(friends);
				}
			}
			for (int num = 0; num < list2.Count; num++)
			{
				friendsList.Remove(list2[num]);
			}
			for (int num2 = 0; num2 < list.Count; num2++)
			{
				UpdatableChatMember d = list[num2];
				UpdatableChatMember updatableChatMember = friendsList.FirstOrDefault((UpdatableChatMember x) => x != null && x.AccountId == d.AccountId);
				if (updatableChatMember != null)
				{
					if (updatableChatMember.Info != null && d.Info != null)
					{
						updatableChatMember.Info.Nickname = d.Info.Nickname;
						updatableChatMember.Info.Side = d.Info.Side;
						updatableChatMember.Info.Level = d.Info.Level;
						updatableChatMember.Info.MemberCategory = d.Info.MemberCategory;
						updatableChatMember.Info.SelectedMemberCategory = d.Info.SelectedMemberCategory;
					}
				}
				else
				{
					friendsList.Add(d);
				}
			}
		}
		catch (Exception ex)
		{
			Plugin.Log?.LogWarning("[GFL2-Echelon] SyncBindableFriendsList warning: " + ex.Message);
		}
	}

	private static string CleanDisplayName(string raw)
	{
		if (string.IsNullOrEmpty(raw))
		{
			return "战术人形";
		}
		int num = raw.IndexOf('(');
		if (num > 0)
		{
			raw = raw.Substring(0, num);
		}
		int num2 = raw.IndexOf('（');
		if (num2 > 0)
		{
			raw = raw.Substring(0, num2);
		}
		return raw.Trim();
	}

	private static string ComputeSlotsSignature(List<EchelonSlotPayload> slots)
	{
		if (slots == null || slots.Count == 0)
		{
			return "";
		}
		return string.Join("|", from s in slots
			orderby s.seat
			select $"{s.requestedTier}:{s.seat}:{s.dollId}:{s.loadoutMode}:{s.armoryTpl}:{s.buildId}:{((s.snapshotJson != null) ? s.snapshotJson.Length : 0)}");
	}

	private void BeginLobbyPreparation(MatchMakerAcceptScreen screen, IEftSession session, RaidSettings raidSettings)
	{
		currentLobbyScreen = screen;
		currentSession = session;
		if ((UnityEngine.Object)(object)screen == null || raidSettings == null || raidSettings.IsScav || raidSettings.isInTransition || EchelonRaidManager.IsRemoteFikaClient())
		{
			suppressLobbyGroupInjection = true;
			CancelLobbyPrep();
			StripSyntheticEchelonFromController(((UnityEngine.Object)(object)screen != null) ? (ScreenMatchmakerField?.GetValue(screen) as MatchmakerPlayersController) : null);
			return;
		}
		suppressLobbyGroupInjection = false;
		Profile commanderProfile = (ScreenProfileField?.GetValue(screen) as Profile) ?? session?.Profile ?? manager.Owner?.CurrentProfile();
		if (session?.SocialNetwork?.FriendsList != null)
		{
			SyncBindableFriendsList(session.SocialNetwork.FriendsList, commanderProfile);
		}
		CancelLobbyPrep();
		lobbyPrepCts = new CancellationTokenSource();
		_ = PrepareAndApplyLobbySquadAsync(screen, commanderProfile, raidSettings, lobbyPrepCts.Token);
	}

	private async Task PrepareAndApplyLobbySquadAsync(MatchMakerAcceptScreen screen, Profile commanderProfile, RaidSettings raidSettings, CancellationToken token)
	{
		try
		{
			string selfProfileId = commanderProfile?.Id ?? "";
			List<EchelonSlotPayload> list = manager.BuildRequestedSlotsForProfile(selfProfileId, includeUndeployed: true);
			if (list.Count == 0)
			{
				lock (cacheLock)
				{
					cachedPreparedEntries.Clear();
					cachedAllAssignedSig = "";
				}
				ApplyCachedSquadToLobbyUi(screen);
				return;
			}
			string locId = ((!string.IsNullOrEmpty(raidSettings?.LocationId)) ? raidSettings.LocationId : "factory4_day");
			string sig = ComputeSlotsSignature(list);
			bool flag;
			lock (cacheLock)
			{
				flag = cachedPreparedEntries.Count > 0 && string.Equals(cachedLocationId, locId, StringComparison.OrdinalIgnoreCase) && string.Equals(cachedAllAssignedSig, sig, StringComparison.Ordinal) && Time.unscaledTime - cachedAtUnscaledTime < 300f;
			}
			if (!flag)
			{
				string json = JsonConvert.SerializeObject(new EchelonPreparePayload
				{
					protocol = 1,
					demoTier = list[0].requestedTier,
					location = locId,
					slots = list.ToArray()
				});
				string respJson = await RequestHandler.PostJsonAsync("/character-appearance/v1/echelon/prepare-raid", json);
				if (token.IsCancellationRequested)
				{
					return;
				}
				TaskCompletionSource<bool> tcs = new TaskCompletionSource<bool>();
				manager.EnqueueMainThread(delegate
				{
					try
					{
						if (!token.IsCancellationRequested)
							BuildCachedEntriesOnMainThread(screen, locId, sig, respJson, list[0].requestedTier);
						tcs.TrySetResult(result: true);
					}
					catch (Exception exception)
					{
						tcs.TrySetException(exception);
					}
				});
				await tcs.Task;
			}
			if (token.IsCancellationRequested)
			{
				return;
			}
			manager.EnqueueMainThread(delegate
			{
				if (!token.IsCancellationRequested && !((UnityEngine.Object)(object)screen == null))
				{
					ApplyCachedSquadToLobbyUi(screen);
				}
			});
		}
		catch (OperationCanceledException)
		{
		}
		catch (Exception ex2)
		{
			Plugin.Log?.LogWarning("[GFL2-Echelon] PrepareAndApplyLobbySquadAsync warning: " + ex2.Message);
		}
	}

	private void BuildCachedEntriesOnMainThread(MatchMakerAcceptScreen screen, string locId, string sig, string respJson, int requestedTier)
	{
		EchelonPrepareResponse echelonPrepareResponse = (string.IsNullOrEmpty(respJson) ? null : JsonConvert.DeserializeObject<EchelonPrepareResponse>(respJson));
		MatchmakerPlayersController matchmakerPlayersController = (((UnityEngine.Object)(object)screen != null) ? (ScreenMatchmakerField?.GetValue(screen) as MatchmakerPlayersController) : null);
		List<PreparedMemberEntry> list = new List<PreparedMemberEntry>(4);
		if (echelonPrepareResponse?.members != null)
		{
			foreach (EchelonGeneratedMemberDto item in echelonPrepareResponse.members.OrderBy((EchelonGeneratedMemberDto m) => m?.seat ?? 99))
			{
				if (item == null || string.IsNullOrEmpty(item.profileJson))
				{
					continue;
				}
				Profile profile;
				try
				{
					ProfileDescriptor profileDescriptor = item.profileJson.ParseJsonTo<ProfileDescriptor>(Array.Empty<JsonConverter>());
					if (profileDescriptor == null)
					{
						continue;
					}
					if (profileDescriptor.Info != null)
					{
						profileDescriptor.Info.MemberCategory = EMemberCategory.UniqueId;
						profileDescriptor.Info.SelectedMemberCategory = EMemberCategory.UniqueId;
					}
					profile = new Profile(profileDescriptor);
					goto IL_0118;
				}
				catch (Exception ex)
				{
					Plugin.Log?.LogWarning("[GFL2-Echelon] Lobby doll profile parse skipped: " + ex.Message);
				}
				continue;
				IL_0118:
				CustomizationFallback.SanitizeProfile(profile);
				AppearanceLifecycle.RememberProfileRole(profile);
				string savageNickname = ((!string.IsNullOrEmpty(item.nickname)) ? item.nickname : ("战术人形 #" + item.seat));
				string equipmentId = profile.Inventory?.Equipment?.Id.ToString() ?? item.equipmentId ?? "";
				int aid = (item.aid = ((item.aid > 0) ? item.aid : (8829100 + item.seat)));
				manager.Owner?.RegisterLocalEscortImmediate(profile.Id, equipmentId, item.nickname, item.seat);
				EchelonRuntime.PreRegisterExpectedMember(profile.Id, equipmentId, item.seat);
				PlayerVisualRepresentation playerVisualRepresentation = null;
				try
				{
					playerVisualRepresentation = profile.GetVisualEquipmentState(firstLevelItemsOnly: false);
				}
				catch
				{
				}
				PlayerInfo playerInfo = playerVisualRepresentation?.Info;
				try
				{
					if (matchmakerPlayersController != null)
					{
						playerInfo = matchmakerPlayersController.CreateRaidPlayerInfo(profile, null) ?? playerInfo;
					}
				}
				catch
				{
				}
				if (playerInfo != null)
				{
					playerInfo.MemberCategory = EMemberCategory.UniqueId;
					playerInfo.SelectedMemberCategory = EMemberCategory.UniqueId;
					if (string.IsNullOrEmpty(playerInfo.SavageNickname))
					{
						playerInfo.SavageNickname = savageNickname;
					}
				}
				if (playerVisualRepresentation?.Info != null)
				{
					playerVisualRepresentation.Info.MemberCategory = EMemberCategory.UniqueId;
					playerVisualRepresentation.Info.SelectedMemberCategory = EMemberCategory.UniqueId;
					if (string.IsNullOrEmpty(playerVisualRepresentation.Info.SavageNickname))
					{
						playerVisualRepresentation.Info.SavageNickname = savageNickname;
					}
				}
				if (playerVisualRepresentation == null && playerInfo != null)
				{
					playerVisualRepresentation = new PlayerVisualRepresentation(playerInfo, profile.Customization, profile.Inventory.Equipment);
				}
				GroupPlayer groupPlayer = new GroupPlayer
				{
					AccountId = aid.ToString(),
					Id = profile.Id,
					LookingForGroup = false,
					IsLeader = false,
					IsReady = true,
					Info = playerInfo,
					PlayerVisualRepresentation = playerVisualRepresentation
				};
				GroupPlayer readyListMember = new GroupPlayer
				{
					AccountId = aid.ToString(),
					Id = profile.Id,
					LookingForGroup = true,
					IsLeader = false,
					IsReady = true,
					Info = playerInfo,
					PlayerVisualRepresentation = playerVisualRepresentation
				};
				RaidPlayer raidPlayer = new RaidPlayer(groupPlayer);
				raidPlayer.UpdateReadyStatus(ready: true, removeVisual: false);
				list.Add(new PreparedMemberEntry
				{
					Seat = item.seat,
					Aid = aid,
					Dto = item,
					Profile = profile,
					GroupMember = groupPlayer,
					ReadyListMember = readyListMember,
					RaidMember = raidPlayer
				});
			}
		}
		lock (cacheLock)
		{
			cachedLocationId = locId;
			cachedAllAssignedSig = sig;
			cachedRequestedTier = requestedTier;
			cachedConfirmedTier = echelonPrepareResponse?.demoTier ?? 3;
			cachedAtUnscaledTime = Time.unscaledTime;
			cachedPreparedEntries.Clear();
			cachedPreparedEntries.AddRange(list);
		}
		manager.Owner?.RequestImmediateSync();
	}

	private List<PreparedMemberEntry> GetActiveDeployedEntries()
	{
		List<PreparedMemberEntry> list = new List<PreparedMemberEntry>(4);
		if (!EchelonSettings.Current.MasterEnabled || EchelonRaidManager.IsRemoteFikaClient())
		{
			return list;
		}
		string text = manager?.Owner?.CurrentProfile()?.Id ?? "";
		HashSet<int> hashSet = new HashSet<int>();
		if (EchelonSettings.Current.YieldToMcsWhenActive && !string.IsNullOrEmpty(text) && manager?.Owner != null)
		{
			manager.Owner.HasActiveMcsEscorts(text, hashSet);
		}
		lock (cacheLock)
		{
			for (int i = 0; i < cachedPreparedEntries.Count; i++)
			{
				PreparedMemberEntry preparedMemberEntry = cachedPreparedEntries[i];
				if (preparedMemberEntry != null && !hashSet.Contains(preparedMemberEntry.Seat) && EchelonSettings.GetSlot(preparedMemberEntry.Seat).DeployEnabled)
				{
					list.Add(preparedMemberEntry);
				}
			}
			return list;
		}
	}

	private List<PreparedMemberEntry> GetStandbyInviteableEntries()
	{
		List<PreparedMemberEntry> list = new List<PreparedMemberEntry>(4);
		if (EchelonRaidManager.IsRemoteFikaClient())
		{
			return list;
		}
		HashSet<int> hashSet = new HashSet<int>(from e in GetActiveDeployedEntries()
			select e.Seat);
		lock (cacheLock)
		{
			for (int num = 0; num < cachedPreparedEntries.Count; num++)
			{
				PreparedMemberEntry preparedMemberEntry = cachedPreparedEntries[num];
				if (preparedMemberEntry != null && !hashSet.Contains(preparedMemberEntry.Seat))
				{
					list.Add(preparedMemberEntry);
				}
			}
			return list;
		}
	}

	private static bool IsNativeAcceptButtonActive(MatchMakerAcceptScreen screen)
	{
		DefaultUIButton defaultUIButton = ScreenAcceptButtonField?.GetValue(screen) as DefaultUIButton;
		if (!((UnityEngine.Object)(object)defaultUIButton == null))
		{
			return ((Component)(object)defaultUIButton).gameObject.activeSelf;
		}
		return true;
	}

	private static bool StripSyntheticEchelonFromController(MatchmakerPlayersController mm)
	{
		if (mm == null || mm.Disposed || mm.GroupPlayers == null)
		{
			return true;
		}
		RaidPlayer currentPlayer = ControllerCurrentPlayerField?.GetValue(mm) as RaidPlayer;
		int seat;
		List<RaidPlayer> list = mm.GroupPlayers.Where((RaidPlayer p) => p != null && TryParseEchelonAid(p.AccountId, out seat)).ToList();
		for (int num = list.Count - 1; num >= 0; num--)
		{
			mm.GroupPlayers.Remove(list[num]);
		}
		// Removing synthetic previews must not promote or ready any real participant.
		return !IsGuestOrUnknown(mm, currentPlayer) &&
			!mm.GroupPlayers.Any(p => p == null || p.AccountId != currentPlayer.AccountId);
	}

	private static bool IsGuestOrUnknown(MatchmakerPlayersController mm, RaidPlayer self)
	{
		if (mm == null || mm.Disposed || mm.GroupPlayers == null || self == null ||
			string.IsNullOrEmpty(self.AccountId) || EchelonRaidManager.IsRemoteFikaClient()) return true;
		if (mm.CurrentProfileMatchingStatus == EMatchingType.GroupPlayer ||
			mm.MatchingStatus == EMatchingStatus.GroupPlayer) return true;
		return mm.GroupPlayers.Any(p => p == null || string.IsNullOrEmpty(p.AccountId) ||
			(p.IsLeader && p.AccountId != self.AccountId && !TryParseEchelonAid(p.AccountId, out _)));
	}

	private void ApplyCachedSquadToLobbyUi(MatchMakerAcceptScreen screen)
	{
		if ((UnityEngine.Object)(object)screen == null || suppressLobbyGroupInjection)
		{
			return;
		}
		try
		{
			if (!(ScreenMatchmakerField?.GetValue(screen) is MatchmakerPlayersController { Disposed: false, GroupPlayers: not null } matchmakerPlayersController))
			{
				return;
			}
			RaidPlayer currentPlayer = ControllerCurrentPlayerField?.GetValue(matchmakerPlayersController) as RaidPlayer;
			if (ScreenRaidSettingsField?.GetValue(screen) is not RaidSettings { IsScav: false, isInTransition: false } ||
				IsGuestOrUnknown(matchmakerPlayersController, currentPlayer))
			{
				StripSyntheticEchelonFromController(matchmakerPlayersController);
				return;
			}
			cachedCommanderRaidPlayer = currentPlayer;
			int others = matchmakerPlayersController.GroupPlayers.Count(p =>
				p.AccountId != currentPlayer.AccountId && !TryParseEchelonAid(p.AccountId, out _));
			List<PreparedMemberEntry> activeEntries = GetActiveDeployedEntries().Take(Math.Max(0, 4 - others)).ToList();
			bool flag = IsNativeAcceptButtonActive(screen);
			int s;
			List<RaidPlayer> list = matchmakerPlayersController.GroupPlayers.Where((RaidPlayer p) => p != null && TryParseEchelonAid(p.AccountId, out s) && activeEntries.All((PreparedMemberEntry a) => a.Seat != s)).ToList();
			for (int num = list.Count - 1; num >= 0; num--)
			{
				matchmakerPlayersController.GroupPlayers.Remove(list[num]);
			}
			if (activeEntries.Count > 0)
			{
				if (currentPlayer != null)
				{
					currentPlayer.IsLeader = true;
					currentPlayer.IsReady = true;
					if (!matchmakerPlayersController.GroupPlayers.Any((RaidPlayer p) => p != null && p.AccountId == currentPlayer.AccountId))
					{
						matchmakerPlayersController.GroupPlayers.Insert(0, currentPlayer);
					}
				}
				for (int num2 = 0; num2 < activeEntries.Count; num2++)
				{
					RaidPlayer rp = activeEntries[num2].RaidMember;
					if (rp != null)
					{
						rp.IsReady = true;
						rp.IsLeader = false;
						manager.Owner?.RegisterLocalEscortImmediate(activeEntries[num2].Profile?.Id, activeEntries[num2].Dto?.equipmentId, activeEntries[num2].Dto?.nickname, activeEntries[num2].Seat);
						if (!matchmakerPlayersController.GroupPlayers.Any((RaidPlayer p) => p != null && p.AccountId == rp.AccountId))
						{
							matchmakerPlayersController.GroupPlayers.Add(rp);
						}
					}
				}
				screen.MatchingTypeUpdate(EMatchingType.GroupLeader);
				if (flag)
				{
					screen.MatchingAvailabilityChanged(EMatchingStatus.Ready);
				}
			}
			else if (!matchmakerPlayersController.GroupPlayers.Any((RaidPlayer p) => p != null && currentPlayer != null && p.AccountId != currentPlayer.AccountId))
			{
				if (currentPlayer != null)
				{
					currentPlayer.IsLeader = false;
				}
				screen.MatchingTypeUpdate(EMatchingType.Single);
				if (flag)
				{
					screen.MatchingAvailabilityChanged(EMatchingStatus.Ready);
				}
			}
			if (!flag)
			{
				DefaultUIButton defaultUIButton = ScreenAcceptButtonField?.GetValue(screen) as DefaultUIButton;
				if ((UnityEngine.Object)(object)defaultUIButton != null)
				{
					defaultUIButton.Interactable = false;
					((Behaviour)(object)defaultUIButton).enabled = false;
				}
			}
			try
			{
				ControllerGetGroupStatusMethod?.Invoke(matchmakerPlayersController, null);
			}
			catch
			{
			}
		}
		catch (Exception ex)
		{
			Plugin.Log?.LogWarning("[GFL2-Echelon] ApplyCachedSquadToLobbyUi warning: " + ex.Message);
		}
	}

	private GroupPlayer[] MergeActiveEchelonIntoGroupPlayers(GroupPlayer[] serverPlayers)
	{
		int seat2;
		if (suppressLobbyGroupInjection)
		{
			return serverPlayers?.Where((GroupPlayer p) => p != null && !TryParseEchelonAid(p.AccountId, out seat2)).ToArray();
		}
		MatchMakerAcceptScreen matchMakerAcceptScreen = currentLobbyScreen;
		if ((UnityEngine.Object)(object)matchMakerAcceptScreen == null)
		{
			return serverPlayers;
		}
		var mm = ScreenMatchmakerField?.GetValue(matchMakerAcceptScreen) as MatchmakerPlayersController;
		var raidPlayer = mm == null ? null : ControllerCurrentPlayerField?.GetValue(mm) as RaidPlayer;
		if (ScreenRaidSettingsField?.GetValue(matchMakerAcceptScreen) is not RaidSettings { IsScav: false, isInTransition: false } ||
			IsGuestOrUnknown(mm, raidPlayer) ||
			(serverPlayers != null && serverPlayers.Any(p => p == null || string.IsNullOrEmpty(p.AccountId) ||
				(p.IsLeader && p.AccountId != raidPlayer.AccountId && !TryParseEchelonAid(p.AccountId, out _)))))
		{
			return serverPlayers?.Where(p => p != null && !TryParseEchelonAid(p.AccountId, out _)).ToArray();
		}
		List<PreparedMemberEntry> activeDeployedEntries = GetActiveDeployedEntries();
		if (activeDeployedEntries.Count == 0)
		{
			return serverPlayers;
		}
		List<GroupPlayer> list = new List<GroupPlayer>(5);
		if (serverPlayers != null)
		{
			foreach (GroupPlayer groupPlayer in serverPlayers)
			{
				if (groupPlayer != null && !TryParseEchelonAid(groupPlayer.AccountId, out var _))
				{
					list.Add(groupPlayer);
				}
			}
		}
		if (list.Count == 0 && raidPlayer != null)
		{
			list.Add(new GroupPlayer
			{
				AccountId = raidPlayer.AccountId,
				Id = raidPlayer.Id,
				LookingForGroup = false,
				IsLeader = true,
				IsReady = true,
				Info = raidPlayer.Info,
				PlayerVisualRepresentation = raidPlayer.PlayerVisualRepresentation
			});
		}
		else if (!list.Any(p => p.AccountId == raidPlayer.AccountId && (p.IsLeader || list.Count == 1)))
		{
			return list.ToArray();
		}
		for (int num2 = 0; num2 < activeDeployedEntries.Count; num2++)
		{
			if (list.Count >= 5)
			{
				break;
			}
			GroupPlayer groupMember = activeDeployedEntries[num2].GroupMember;
			if (groupMember != null)
			{
				groupMember.IsLeader = false;
				groupMember.IsReady = true;
				list.Add(groupMember);
			}
		}
		return list.ToArray();
	}

	private static void OnGetFriendsListPrefix(ClientBackendSession __instance, ref Callback<ChatContacts> callback)
	{
		EchelonLobbyGroupBridge bridge = activeBridge;
		if (bridge == null || callback == null)
		{
			return;
		}
		Callback<ChatContacts> orig = callback;
		callback = delegate(Result<ChatContacts> res)
		{
			try
			{
				if (res.Succeed && res.Value != null)
				{
					List<UpdatableChatMember> list = bridge.BuildAssignedFriendMembers(__instance?.Profile ?? bridge.manager?.Owner?.CurrentProfile());
					if (list.Count > 0)
					{
						List<UpdatableChatMember> list2 = new List<UpdatableChatMember>();
						if (res.Value.Friends != null)
						{
							for (int i = 0; i < res.Value.Friends.Length; i++)
							{
								UpdatableChatMember updatableChatMember = res.Value.Friends[i];
								if (updatableChatMember != null && !TryParseEchelonAid(updatableChatMember.AccountId, out var _) && !IsEchelonFriendId(updatableChatMember.Id))
								{
									list2.Add(updatableChatMember);
								}
							}
						}
						list2.AddRange(list);
						res.Value.Friends = list2.ToArray();
					}
				}
			}
			catch
			{
			}
			orig(res);
		};
	}

	private static void OnFriendListPanelShowPrefix(BindableList<UpdatableChatMember> friendsList)
	{
		EchelonLobbyGroupBridge echelonLobbyGroupBridge = activeBridge;
		if (echelonLobbyGroupBridge != null && friendsList != null)
		{
			Profile commanderProfile = echelonLobbyGroupBridge.currentSession?.Profile ?? echelonLobbyGroupBridge.manager?.Owner?.CurrentProfile();
			echelonLobbyGroupBridge.SyncBindableFriendsList(friendsList, commanderProfile);
		}
	}

	private static void OnMatchMakerAcceptShowPostfix(MatchMakerAcceptScreen __instance, IEftSession session, RaidSettings raidSettings)
	{
		activeBridge?.BeginLobbyPreparation(__instance, session, raidSettings);
	}

	private static void OnGetGroupStatusPrefix(ref Callback<MatchmakerGroupStatus<RaidSettings>> callback)
	{
		EchelonLobbyGroupBridge bridge = activeBridge;
		if (bridge == null || callback == null)
		{
			return;
		}
		Callback<MatchmakerGroupStatus<RaidSettings>> orig = callback;
		callback = delegate(Result<MatchmakerGroupStatus<RaidSettings>> res)
		{
			try
			{
				if (res.Succeed && res.Value != null)
				{
					res.Value.Players = bridge.MergeActiveEchelonIntoGroupPlayers(res.Value.Players);
				}
			}
			catch
			{
			}
			orig(res);
		};
	}

	private static void OnGetRaidReadyStatusPrefix(ref Callback<MatchmakerPlayersStatus> callback)
	{
		EchelonLobbyGroupBridge bridge = activeBridge;
		if (bridge == null || callback == null)
		{
			return;
		}
		Callback<MatchmakerPlayersStatus> orig = callback;
		callback = delegate(Result<MatchmakerPlayersStatus> res)
		{
			try
			{
				if (res.Succeed && res.Value != null)
				{
					List<PreparedMemberEntry> standbyInviteableEntries = bridge.GetStandbyInviteableEntries();
					if (standbyInviteableEntries.Count > 0)
					{
						List<GroupPlayer> list = new List<GroupPlayer>();
						if (res.Value.Players != null)
						{
							for (int i = 0; i < res.Value.Players.Length; i++)
							{
								GroupPlayer groupPlayer = res.Value.Players[i];
								if (groupPlayer != null && !TryParseEchelonAid(groupPlayer.AccountId, out var _))
								{
									list.Add(groupPlayer);
								}
							}
						}
						for (int j = 0; j < standbyInviteableEntries.Count; j++)
						{
							if (standbyInviteableEntries[j].ReadyListMember != null)
							{
								list.Insert(j, standbyInviteableEntries[j].ReadyListMember);
							}
						}
						res.Value.Players = list.ToArray();
					}
				}
			}
			catch
			{
			}
			orig(res);
		};
	}

	private static bool OnSendGroupInvitePrefix(string accountId, Callback<string> callback)
	{
		EchelonLobbyGroupBridge echelonLobbyGroupBridge = activeBridge;
		if (echelonLobbyGroupBridge == null || !TryParseEchelonAid(accountId, out var seat))
		{
			return true;
		}
		try
		{
			EchelonSettings.Current.MasterEnabled = true;
			EchelonSettings.GetSlot(seat).DeployEnabled = true;
			EchelonSettings.Save();
			if ((UnityEngine.Object)(object)echelonLobbyGroupBridge.currentLobbyScreen != null && ScreenRaidSettingsField?.GetValue(echelonLobbyGroupBridge.currentLobbyScreen) is RaidSettings raidSettings)
			{
				echelonLobbyGroupBridge.BeginLobbyPreparation(echelonLobbyGroupBridge.currentLobbyScreen, echelonLobbyGroupBridge.currentSession, raidSettings);
			}
			EchelonRaidManager.NotificationManagerClass_Notify("【艾莫号通讯】人形已接受组队邀请，编入当前出击梯队！");
			callback?.Invoke(new Result<string>(accountId));
		}
		catch (Exception ex)
		{
			Plugin.Log?.LogWarning("[GFL2-Echelon] SendGroupInvite intercept warning: " + ex.Message);
			callback?.Invoke(new Result<string>(accountId));
		}
		return false;
	}

	private static bool OnRemovePlayerFromGroupPrefix(string profileAid, Callback callback)
	{
		EchelonLobbyGroupBridge echelonLobbyGroupBridge = activeBridge;
		if (echelonLobbyGroupBridge == null || !TryParseEchelonAid(profileAid, out var seat))
		{
			return true;
		}
		try
		{
			EchelonSettings.GetSlot(seat).DeployEnabled = false;
			EchelonSettings.Save();
			if ((UnityEngine.Object)(object)echelonLobbyGroupBridge.currentLobbyScreen != null)
			{
				echelonLobbyGroupBridge.ApplyCachedSquadToLobbyUi(echelonLobbyGroupBridge.currentLobbyScreen);
			}
			EchelonRaidManager.NotificationManagerClass_Notify("【艾莫号通讯】已将该人形移出本局出击小队（可在好友列表重新邀请）");
			callback?.Invoke(new SuccessfulResult());
		}
		catch (Exception ex)
		{
			Plugin.Log?.LogWarning("[GFL2-Echelon] RemovePlayerFromGroup intercept warning: " + ex.Message);
			callback?.Invoke(new SuccessfulResult());
		}
		return false;
	}

	private static bool OnDisbandRaidGroupPrefix(Callback callback)
	{
		EchelonLobbyGroupBridge echelonLobbyGroupBridge = activeBridge;
		if ((UnityEngine.Object)(object)echelonLobbyGroupBridge?.currentLobbyScreen == null)
		{
			return true;
		}
		MatchmakerPlayersController matchmakerPlayersController = ScreenMatchmakerField?.GetValue(echelonLobbyGroupBridge.currentLobbyScreen) as MatchmakerPlayersController;
		RaidPlayer cur = ((matchmakerPlayersController != null) ? (ControllerCurrentPlayerField?.GetValue(matchmakerPlayersController) as RaidPlayer) : null);
		if (matchmakerPlayersController?.GroupPlayers == null)
		{
			return true;
		}
		int seat;
		bool num = matchmakerPlayersController.GroupPlayers.Any((RaidPlayer p) => p != null && TryParseEchelonAid(p.AccountId, out seat));
		bool flag = matchmakerPlayersController.GroupPlayers.Any((RaidPlayer p) => p != null && (cur == null || p.AccountId != cur.AccountId) && !TryParseEchelonAid(p.AccountId, out seat));
		if (!num || flag)
		{
			return true;
		}
		try
		{
			for (int num2 = 1; num2 <= 4; num2++)
			{
				EchelonSettings.GetSlot(num2).DeployEnabled = false;
			}
			EchelonSettings.Save();
			echelonLobbyGroupBridge.ApplyCachedSquadToLobbyUi(echelonLobbyGroupBridge.currentLobbyScreen);
			EchelonRaidManager.NotificationManagerClass_Notify("【艾莫号通讯】已解散当前梯队编组（可在好友列表重新邀请或前往整备室启用）");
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
		if (matchingStatus == EMatchingStatus.Ready || matchingStatus == EMatchingStatus.GroupPlayer || activeBridge == null || (UnityEngine.Object)(object)__instance == null || !IsNativeAcceptButtonActive(__instance))
		{
			return;
		}
		try
		{
			MatchmakerPlayersController matchmakerPlayersController = ScreenMatchmakerField?.GetValue(__instance) as MatchmakerPlayersController;
			if (matchmakerPlayersController?.GroupPlayers != null && matchmakerPlayersController.GroupPlayers.Count > 1 && matchmakerPlayersController.GroupPlayers.Any((RaidPlayer p) => p != null && TryParseEchelonAid(p.AccountId, out var _)))
			{
				RaidPlayer cur = ControllerCurrentPlayerField?.GetValue(matchmakerPlayersController) as RaidPlayer;
				if (!IsGuestOrUnknown(matchmakerPlayersController, cur) &&
					ScreenRaidSettingsField?.GetValue(__instance) is RaidSettings { IsScav: false, isInTransition: false } &&
					!matchmakerPlayersController.GroupPlayers.Any(p => !TryParseEchelonAid(p.AccountId, out _) && p.AccountId != cur.AccountId && !p.IsReady))
				{
					matchingStatus = EMatchingStatus.Ready;
				}
			}
		}
		catch
		{
		}
	}

	private static void OnMatchingAvailabilityChangedPostfix(MatchMakerAcceptScreen __instance)
	{
		if ((UnityEngine.Object)(object)__instance == null || IsNativeAcceptButtonActive(__instance))
		{
			return;
		}
		try
		{
			DefaultUIButton defaultUIButton = ScreenAcceptButtonField?.GetValue(__instance) as DefaultUIButton;
			if ((UnityEngine.Object)(object)defaultUIButton != null)
			{
				defaultUIButton.Interactable = false;
				((Behaviour)(object)defaultUIButton).enabled = false;
			}
		}
		catch
		{
		}
	}

	private static bool OnRaidReadyStatusChangedPrefix(RaidPlayer player, bool status)
	{
		if (player != null && TryParseEchelonAid(player.AccountId, out var _) && !status)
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
			EchelonLobbyGroupBridge echelonLobbyGroupBridge = activeBridge;
			if (echelonLobbyGroupBridge != null)
			{
				echelonLobbyGroupBridge.suppressLobbyGroupInjection = true;
				echelonLobbyGroupBridge.CancelLobbyPrep();
			}
			StripSyntheticEchelonFromController(((UnityEngine.Object)(object)__instance != null) ? (ScreenMatchmakerField?.GetValue(__instance) as MatchmakerPlayersController) : null);
		}
		catch (Exception ex)
		{
			Plugin.Log?.LogWarning("[GFL2-Echelon] OnMatchMakerGameStartPrefix warning: " + ex.Message);
		}
	}

	private static void OnMatchMakerAcceptClosePrefix(MatchMakerAcceptScreen __instance)
	{
		try
		{
			EchelonLobbyGroupBridge echelonLobbyGroupBridge = activeBridge;
			if (echelonLobbyGroupBridge != null)
			{
				echelonLobbyGroupBridge.suppressLobbyGroupInjection = true;
				echelonLobbyGroupBridge.CancelLobbyPrep();
				if (echelonLobbyGroupBridge.currentLobbyScreen == __instance)
				{
					echelonLobbyGroupBridge.currentLobbyScreen = null;
				}
			}
			StripSyntheticEchelonFromController(((UnityEngine.Object)(object)__instance != null) ? (ScreenMatchmakerField?.GetValue(__instance) as MatchmakerPlayersController) : null);
		}
		catch
		{
		}
	}

	private static void OnMainMenuShowAcceptScreenPrefix(MainMenuShowOperation __instance)
	{
		try
		{
			StripSyntheticEchelonFromController((__instance != null) ? (MenuOperationMatchmakerField?.GetValue(__instance) as MatchmakerPlayersController) : null);
		}
		catch
		{
		}
	}

	private static void OnMainMenuStartMatchingPrefix(MainMenuShowOperation __instance)
	{
		try
		{
			EchelonLobbyGroupBridge echelonLobbyGroupBridge = activeBridge;
			if (echelonLobbyGroupBridge != null)
			{
				echelonLobbyGroupBridge.suppressLobbyGroupInjection = true;
				echelonLobbyGroupBridge.CancelLobbyPrep();
			}
			StripSyntheticEchelonFromController((__instance != null) ? (MenuOperationMatchmakerField?.GetValue(__instance) as MatchmakerPlayersController) : null);
		}
		catch (Exception ex)
		{
			Plugin.Log?.LogWarning("[GFL2-Echelon] OnMainMenuStartMatchingPrefix warning: " + ex.Message);
		}
	}

	private static void OnTarkovAppReadyToStartMatchingPrefix(TarkovApplication __instance)
	{
		if (__instance == null)
		{
			return;
		}
		try
		{
			EchelonLobbyGroupBridge echelonLobbyGroupBridge = activeBridge;
			if (echelonLobbyGroupBridge != null)
			{
				echelonLobbyGroupBridge.suppressLobbyGroupInjection = true;
				echelonLobbyGroupBridge.CancelLobbyPrep();
			}
			MainMenuShowOperation mainMenuShowOperation = TarkovAppMenuOperationField?.GetValue(__instance) as MainMenuShowOperation;
			var mm = mainMenuShowOperation != null ? MenuOperationMatchmakerField?.GetValue(mainMenuShowOperation) as MatchmakerPlayersController : null;
			bool solo = StripSyntheticEchelonFromController(mm);
			if (!solo || mm == null || mm.Disposed || mainMenuShowOperation == null ||
				mainMenuShowOperation.MatchingType == EMatchingType.GroupPlayer) return;
			if (TarkovAppRaidSettingsField?.GetValue(__instance) is RaidSettings { Local: false, NeedToGoOnlineInPve: false } raidSettings && !raidSettings.isInTransition)
			{
				raidSettings.RaidMode = ERaidMode.Local;
				raidSettings.IsPveOffline = true;
				if (solo)
				{
					EftReflectionBindings.MenuOperationGroupIdSetter?.Invoke(mainMenuShowOperation, new object[1]);
					EftReflectionBindings.MenuOperationMatchingTypeSetter?.Invoke(mainMenuShowOperation, new object[1] { EMatchingType.Single });
				}
				Plugin.Log?.LogInfo("[GFL2-Echelon] Routed raid start to LocalGameMatching (prevented BSG NetworkGameMatching fallback).");
			}
		}
		catch (Exception ex)
		{
			Plugin.Log?.LogWarning("[GFL2-Echelon] OnTarkovAppReadyToStartMatchingPrefix warning: " + ex.Message);
		}
	}

	private static void OnPartyInfoPanelShowPrefix(ref BindableList<RaidPlayer> groupPlayers, Profile profile)
	{
		EchelonLobbyGroupBridge echelonLobbyGroupBridge = activeBridge;
		if (echelonLobbyGroupBridge == null || profile == null || profile.Side == EPlayerSide.Savage)
		{
			return;
		}
		try
		{
			List<PreparedMemberEntry> activeDeployedEntries = echelonLobbyGroupBridge.GetActiveDeployedEntries();
			if (activeDeployedEntries.Count == 0)
			{
				return;
			}
			if (groupPlayers == null)
			{
				groupPlayers = new BindableList<RaidPlayer>();
			}
			if (groupPlayers.Count == 0 && echelonLobbyGroupBridge.cachedCommanderRaidPlayer != null)
			{
				echelonLobbyGroupBridge.cachedCommanderRaidPlayer.IsLeader = true;
				echelonLobbyGroupBridge.cachedCommanderRaidPlayer.IsReady = true;
				groupPlayers.Add(echelonLobbyGroupBridge.cachedCommanderRaidPlayer);
			}
			for (int i = 0; i < activeDeployedEntries.Count; i++)
			{
				PreparedMemberEntry preparedMemberEntry = activeDeployedEntries[i];
				RaidPlayer rp = preparedMemberEntry?.RaidMember;
				if (rp != null)
				{
					echelonLobbyGroupBridge.manager?.Owner?.RegisterLocalEscortImmediate(preparedMemberEntry.Profile?.Id, preparedMemberEntry.Dto?.equipmentId, preparedMemberEntry.Dto?.nickname, preparedMemberEntry.Seat);
					if (!groupPlayers.Any((RaidPlayer existing) => existing != null && existing.AccountId == rp.AccountId))
					{
						groupPlayers.Add(rp);
					}
				}
			}
		}
		catch (Exception ex)
		{
			Plugin.Log?.LogWarning("[GFL2-Echelon] OnPartyInfoPanelShowPrefix warning: " + ex.Message);
		}
	}

	private string PartyDisplayName(RaidPlayer player)
	{
		if (!TryParseEchelonAid(player?.AccountId, out int seat) || string.IsNullOrEmpty(player.Id))
		{
			return null;
		}
		lock (cacheLock)
		{
			if (!cachedPreparedEntries.Any(e => e.Seat == seat && e.RaidMember?.Id == player.Id))
			{
				return null;
			}
		}
		return ExiliumLanguage.Display(player.Info?.Nickname);
	}

	private static void OnPartyPlayerShowPostfix(PartyPlayerItem __instance, RaidPlayer __0)
	{
		var bridge = activeBridge;
		string display = bridge?.PartyDisplayName(__0);
		if (string.IsNullOrEmpty(display))
		{
			return;
		}
		// The native row reads Nickname directly. Keep the cached raid and Fika identities intact.
		var label = __instance._chatSpecialIcon?._specialLabel;
		if (label == null)
		{
			return;
		}
		label.text = display;
		var locale = EFT.LocalizationManager.Instance;
		if (locale != null)
		{
			__instance.AddDisposable(locale.AddLocaleUpdateListener(() =>
			{
				if (label != null && label.text == display)
				{
					string next = bridge.PartyDisplayName(__0);
					if (!string.IsNullOrEmpty(next))
					{
						display = next;
						label.text = next;
					}
				}
			}));
		}
	}

	private static bool OnPartyInfoEquipClickGuardPrefix(RaidPlayer raidPlayer)
	{
		try
		{
			if (raidPlayer != null && TryParseEchelonAid(raidPlayer.AccountId, out var _))
			{
				InventoryEquipment inventoryEquipment = raidPlayer.PlayerVisualRepresentation?.Equipment;
				if (inventoryEquipment?.CurrentAddress == null || inventoryEquipment.CurrentAddress.GetOwnerOrNull() == null)
				{
					return false;
				}
			}
		}
		catch
		{
		}
		return true;
	}

	private static void OnTransliterateNullGuardPrefix(ref string text)
	{
		if (text == null)
		{
			text = string.Empty;
		}
	}
}
