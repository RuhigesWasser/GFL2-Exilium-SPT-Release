using System;
using System.Collections.Generic;
using Comfort.Common;
using EFT;
using EFT.InventoryLogic;
using EFT.NextObservedPlayer;

namespace Gfl2.Destroyer;

internal sealed class WardrobeActors
{
	private sealed class Actor
	{
		internal string Target;

		internal string Nickname;

		internal string ProfileId;

		internal bool IsFriendly;

		internal bool IsEscort;

		internal WildSpawnType? Role;
	}

	private readonly WardrobeAssignments rules;

	private readonly AppearanceSync sync;

	private readonly Action<string> warn;

	private readonly Dictionary<string, Actor> byId = new Dictionary<string, Actor>(StringComparer.Ordinal);

	private readonly Dictionary<string, string> equipment = new Dictionary<string, string>(StringComparer.Ordinal);

	private readonly EscortSlotMap seats = new EscortSlotMap();

	private readonly List<EscortSeatRequest> activeEscorts = new List<EscortSeatRequest>();

	private readonly MiyakoRelations miyako;

	private GameWorld world;

	private string localProfile;

	private string localEquipment;

	private bool errorReported;

	internal WardrobeActors(WardrobeAssignments rules, AppearanceSync sync, Action<string> warn)
	{
		this.rules = rules;
		this.sync = sync;
		this.warn = warn;
		miyako = new MiyakoRelations(warn);
	}

	internal void Refresh(GameWorld current)
	{
		if ((object)world != current)
		{
			byId.Clear();
			equipment.Clear();
			seats.Clear();
			miyako.Reset();
			world = current;
			errorReported = false;
			localProfile = null;
			localEquipment = null;
		}
		Player player = ((current == null) ? null : current.MainPlayer);
		if (player != null)
		{
			localProfile = player.ProfileId;
			InventoryEquipment inventoryEquipment = player.PlayerBody?.Equipment;
			if (inventoryEquipment != null)
			{
				localEquipment = inventoryEquipment.Id.ToString();
			}
		}
		if (!rules.Active || current == null || current.MainPlayer == null)
		{
			return;
		}
		miyako.Refresh();
		List<IPlayer> registeredPlayers = current.RegisteredPlayers;
		if (registeredPlayers == null)
		{
			return;
		}
		activeEscorts.Clear();
		for (int i = 0; i < registeredPlayers.Count; i++)
		{
			Observe(registeredPlayers[i], current.MainPlayer);
		}
		seats.Update(activeEscorts);
		foreach (EscortSeatRequest activeEscort in activeEscorts)
		{
			int num = seats.Get(activeEscort.Id);
			if (byId.TryGetValue(activeEscort.Id, out var value))
			{
				value.Target = ((num > 0 && num <= 4) ? ("escort." + num) : null);
			}
		}
	}

	internal void ObserveImmediate(IPlayer player, GameWorld current)
	{
		if (player == null || current == null)
		{
			return;
		}
		if ((object)world != current)
		{
			byId.Clear();
			equipment.Clear();
			seats.Clear();
			miyako.Reset();
			world = current;
			errorReported = false;
			localProfile = null;
			localEquipment = null;
		}
		Player mainPlayer = current.MainPlayer;
		if (mainPlayer != null)
		{
			localProfile = mainPlayer.ProfileId;
			InventoryEquipment inventoryEquipment = mainPlayer.PlayerBody?.Equipment;
			if (inventoryEquipment != null)
			{
				localEquipment = inventoryEquipment.Id.ToString();
			}
		}
		if (!rules.Active || mainPlayer == null || ReferenceEquals(player, mainPlayer))
		{
			return;
		}
		miyako.Refresh();
		activeEscorts.Clear();
		Observe(player, mainPlayer);
		if (activeEscorts.Count <= 0)
		{
			return;
		}
		seats.Update(activeEscorts);
		foreach (EscortSeatRequest activeEscort in activeEscorts)
		{
			int num = seats.Get(activeEscort.Id);
			if (byId.TryGetValue(activeEscort.Id, out var value))
			{
				value.Target = ((num > 0 && num <= 4) ? ("escort." + num) : null);
			}
		}
	}

	internal bool TryResolveWithFallback(PlayerBody body, string profile, string gearId, EPlayerSide side, out string selection)
	{
		if (TryResolve(profile, gearId, out selection))
		{
			return true;
		}
		if (!rules.Active)
		{
			return false;
		}
		GameWorld gameWorld = (Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null);
		if (gameWorld != null && gameWorld.MainPlayer != null && body != null)
		{
			IPlayer componentInParent = body.GetComponentInParent<Player>();
			if (componentInParent == null)
			{
				componentInParent = body.GetComponentInParent<ObservedPlayerView>();
			}
			if (componentInParent != null && !ReferenceEquals(componentInParent, gameWorld.MainPlayer))
			{
				ObserveImmediate(componentInParent, gameWorld);
				if (TryResolve(profile ?? componentInParent.ProfileId, gearId, out selection))
				{
					return true;
				}
			}
		}
		if (!string.IsNullOrEmpty(profile) && !IsLocal(profile, gearId))
		{
			if (EchelonRuntime.TryGetEscortSeat(profile, gearId, out var seat) && seat > 0 && seat <= 4)
			{
				return rules.TryResolveActor("escort." + seat, profile, out selection);
			}
			if (sync?.FindEscort(profile, gearId) != null)
			{
				return false;
			}
			WildSpawnType? role = AppearanceLifecycle.KnownRole(profile);
			if (role.HasValue || side == EPlayerSide.Savage || side == EPlayerSide.Usec || side == EPlayerSide.Bear)
			{
				string text = ClassifyEnemyTarget(side, role);
				if (!string.IsNullOrEmpty(text))
				{
					return rules.TryResolveActor(text, profile, out selection);
				}
			}
		}
		return false;
	}

	private void Observe(IPlayer player, Player main)
	{
		if (player == null || ReferenceEquals(player, main))
		{
			return;
		}
		try
		{
			string profileId = player.ProfileId;
			if (string.IsNullOrEmpty(profileId) || profileId == main.ProfileId || (byId.ContainsKey(profileId) && player.HealthController != null && !player.HealthController.IsAlive))
			{
				return;
			}
			int seat;
			MiyakoMember miyakoMember = miyako.Relation(main.ProfileId, profileId, out seat);
			string text = (player.PlayerBody?.Equipment)?.Id.ToString();
			int seat2;
			bool flag = EchelonRuntime.TryGetEscortSeat(profileId, text, out seat2);
			if (seat <= 0 && flag && seat2 > 0)
			{
				seat = seat2;
			}
			AppearanceSync.Escort escort = sync?.FindEscort(profileId, text);
			if (seat <= 0 && escort != null && escort.seat > 0)
			{
				seat = escort.seat;
			}
			BotOwner botOwner = player.AIData?.BotOwner;
			bool flag2 = player.IsAI || botOwner != null;
			if (miyakoMember == MiyakoMember.Unknown && !flag && escort == null && !flag2)
			{
				byId.Remove(profileId);
				return;
			}
			string text2 = player.Profile?.Nickname;
			string remoteVoice = null;
			if (player is ObservedPlayerView observedPlayerView)
			{
				if (text2 == null)
				{
					text2 = observedPlayerView.NickName;
				}
				remoteVoice = observedPlayerView.Voice;
			}
			if (text2 == null && escort != null)
			{
				text2 = escort.nickname;
			}
			bool flag3 = botOwner == null && flag2 && !string.IsNullOrEmpty(main.GroupId) && player.GroupId == main.GroupId;
			WildSpawnType? role = player.Profile?.Info?.Settings?.Role;
			WildSpawnType? wildSpawnType = AppearanceLifecycle.KnownRole(profileId);
			if (wildSpawnType.HasValue && wildSpawnType.Value != WildSpawnType.assault && (!role.HasValue || role.Value == WildSpawnType.assault))
			{
				role = wildSpawnType;
			}
			else if (role.HasValue && role.Value != WildSpawnType.assault && !string.IsNullOrEmpty(profileId))
			{
				AppearanceLifecycle.RememberRoleId(profileId, role.Value);
			}
			string target = null;
			bool isFriendly = false;
			bool isEscort = false;
			if (flag || miyakoMember == MiyakoMember.Ours || escort != null || flag3 || (miyakoMember == MiyakoMember.Unknown && IsEscort(botOwner, main)))
			{
				isEscort = true;
				isFriendly = true;
				if (escort == null || !escort.peer)
				{
					activeEscorts.Add(new EscortSeatRequest(profileId, seat));
				}
				if (seat > 0 && seat <= 4)
				{
					target = "escort." + seat;
				}
			}
			else if (miyakoMember == MiyakoMember.Other)
			{
				isFriendly = true;
				target = null;
			}
			else
			{
				BotsGroup botsGroup = botOwner?.BotsGroup;
				bool flag4 = botsGroup?.Enemies.ContainsKey(main) ?? false;
				if (botsGroup != null && !flag4 && (botsGroup.IsAlly(main) || main.BotsGroup == botsGroup))
				{
					isFriendly = true;
					target = null;
				}
				else
				{
					target = ClassifyEnemyTarget(player.Side, role, remoteVoice, text2);
				}
			}
			if (!byId.TryGetValue(profileId, out var value))
			{
				value = new Actor();
				byId.Add(profileId, value);
			}
			value.Target = target;
			value.Nickname = text2;
			value.ProfileId = profileId;
			value.IsFriendly = isFriendly;
			value.IsEscort = isEscort;
			value.Role = role;
			if (text != null)
			{
				equipment[text] = profileId;
			}
		}
		catch (Exception ex)
		{
			if (!errorReported)
			{
				warn("Actor appearance observation: " + ex.GetBaseException().Message);
				errorReported = true;
			}
		}
	}

	private static bool IsEscort(BotOwner bot, Player main)
	{
		if (bot != null)
		{
			BotFollower botFollower = bot.BotFollower;
			if (botFollower == null || botFollower.BossToFollow?.IsMe(main) != true)
			{
				BotPlayerFollowData playerFollowData = bot.PlayerFollowData;
				if (playerFollowData == null || !playerFollowData.IsFollower(main))
				{
					IAIData aIData = main.AIData;
					if (aIData == null || aIData.AIBossPlayer?.Followers?.Contains(bot) != true)
					{
						if (main.BotsGroup != null && main.BotsGroup == bot.BotsGroup)
						{
							return main.BotsGroup.Contains(bot);
						}
						return false;
					}
				}
			}
			return true;
		}
		return false;
	}

	internal bool KnownAI(string profile)
	{
		if (profile != null)
		{
			return byId.ContainsKey(profile);
		}
		return false;
	}

	internal bool IsFriendly(string profile, string gearId)
	{
		if (!Singleton<GameWorld>.Instantiated || (object)world != Singleton<GameWorld>.Instance)
		{
			return false;
		}
		Actor value = null;
		if (!string.IsNullOrEmpty(profile))
		{
			byId.TryGetValue(profile, out value);
		}
		if (value == null && string.IsNullOrEmpty(profile) && !string.IsNullOrEmpty(gearId) && equipment.TryGetValue(gearId, out var value2))
		{
			byId.TryGetValue(value2, out value);
		}
		return value?.IsFriendly ?? false;
	}

	internal bool IsEscort(string profile, string gearId)
	{
		if (!Singleton<GameWorld>.Instantiated || (object)world != Singleton<GameWorld>.Instance)
		{
			return false;
		}
		Actor value = null;
		if (!string.IsNullOrEmpty(profile))
		{
			byId.TryGetValue(profile, out value);
		}
		if (value == null && string.IsNullOrEmpty(profile) && !string.IsNullOrEmpty(gearId) && equipment.TryGetValue(gearId, out var value2))
		{
			byId.TryGetValue(value2, out value);
		}
		return value?.IsEscort ?? false;
	}

	internal WildSpawnType? KnownActorRole(string profile, string gearId)
	{
		if (Singleton<GameWorld>.Instantiated && (object)world == Singleton<GameWorld>.Instance)
		{
			Actor value = null;
			if (!string.IsNullOrEmpty(profile))
			{
				byId.TryGetValue(profile, out value);
			}
			if (value == null && string.IsNullOrEmpty(profile) && !string.IsNullOrEmpty(gearId) && equipment.TryGetValue(gearId, out var value2))
			{
				byId.TryGetValue(value2, out value);
			}
			if (value != null && value.Role.HasValue)
			{
				return value.Role;
			}
		}
		return AppearanceLifecycle.KnownRole(profile);
	}

	internal bool IsLocal(string profile, string gear)
	{
		if (!Singleton<GameWorld>.Instantiated || (object)world != Singleton<GameWorld>.Instance)
		{
			return false;
		}
		if (string.IsNullOrEmpty(profile))
		{
			if (!string.IsNullOrEmpty(gear))
			{
				return gear == localEquipment;
			}
			return false;
		}
		return profile == localProfile;
	}

	internal string ClassifyEnemyTarget(EPlayerSide side, WildSpawnType? role, string remoteVoice = null, string nickname = null)
	{
		if (!string.IsNullOrEmpty(remoteVoice))
		{
			string text = remoteVoice.ToLowerInvariant();
			if (text.Contains("69c68f1a8f75eda7610edac4") || text.Contains("bosswedge"))
			{
				return rules.NamedRole("bossWedge") ?? "role.blackdivboss";
			}
			if (text.Contains("6899fcdea469e729c40cbbde") || text.Contains("6899fff4c17f776ecb07fafd") || text.Contains("blackdiv"))
			{
				return rules.NamedRole("blackdiv") ?? "role.assault";
			}
		}
		if (!string.IsNullOrEmpty(nickname))
		{
			string text2 = nickname.ToLowerInvariant();
			if (text2 == "wedge")
			{
				return rules.NamedRole("bossWedge") ?? "role.blackdivboss";
			}
			if (text2.Contains("black div") || text2.Contains("blackdiv"))
			{
				return rules.NamedRole("blackdiv") ?? "role.assault";
			}
			if (text2.StartsWith("untar ") || text2.Contains("[untar]"))
			{
				return rules.NamedRole("followeruntar") ?? "role.untar";
			}
			if (text2.StartsWith("ruaf ") || text2.Contains("[ruaf]"))
			{
				return rules.NamedRole("ruaf") ?? "role.pmcBEAR";
			}
		}
		if (role.HasValue)
		{
			string text3 = rules.NamedRole(role.Value.ToString()) ?? rules.NamedRole(((int)role.Value).ToString());
			if (text3 != null)
			{
				return text3;
			}
			switch (role.Value)
			{
			case WildSpawnType.pmcUSEC:
				return "role.pmcUSEC";
			case WildSpawnType.pmcBEAR:
				return "role.pmcBEAR";
			case WildSpawnType.marksman:
			case WildSpawnType.assault:
			case WildSpawnType.cursedAssault:
			case WildSpawnType.assaultGroup:
				return "role.assault";
			}
		}
		return side switch
		{
			EPlayerSide.Usec => "role.pmcUSEC",
			EPlayerSide.Bear => "role.pmcBEAR",
			_ => "role.assault",
		};
	}

	internal bool TryResolve(string profile, string gearId, out string selection)
	{
		selection = null;
		if (!rules.Active || !Singleton<GameWorld>.Instantiated || (object)world != Singleton<GameWorld>.Instance)
		{
			return false;
		}
		Actor value = null;
		if (!string.IsNullOrEmpty(profile))
		{
			byId.TryGetValue(profile, out value);
		}
		if (value == null && string.IsNullOrEmpty(profile) && !string.IsNullOrEmpty(gearId) && equipment.TryGetValue(gearId, out var value2))
		{
			byId.TryGetValue(value2, out value);
		}
		if (value == null)
		{
			return false;
		}
		if (string.IsNullOrEmpty(value.Target))
		{
			return value.IsFriendly;
		}
		return rules.TryResolveActor(value.Target, value.ProfileId ?? profile, out selection);
	}

	internal bool HasActiveMcsEscorts(string mainProfileId, HashSet<int> occupiedSeats)
	{
		if (string.IsNullOrEmpty(mainProfileId))
		{
			return false;
		}
		miyako.Refresh();
		GameWorld gameWorld = (Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null);
		if (gameWorld?.RegisteredPlayers == null)
		{
			return false;
		}
		bool result = false;
		for (int i = 0; i < gameWorld.RegisteredPlayers.Count; i++)
		{
			IPlayer player = gameWorld.RegisteredPlayers[i];
			if (player != null && !string.IsNullOrEmpty(player.ProfileId) && !(player.ProfileId == mainProfileId) && !EchelonRuntime.IsEchelonProfile(player.ProfileId) && miyako.Relation(mainProfileId, player.ProfileId, out var seat) == MiyakoMember.Ours)
			{
				result = true;
				if (seat > 0)
				{
					occupiedSeats?.Add(seat);
				}
			}
		}
		return result;
	}
}
