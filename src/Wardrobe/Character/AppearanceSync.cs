using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using BepInEx.Logging;
using EFT;
using SPT.Common.Http;
using UnityEngine;

namespace Gfl2.Destroyer;

internal sealed class AppearanceSync
{
	[Serializable]
	internal sealed class Selection
	{
		public string profileId;

		public string equipmentId;

		public string model;
	}

	[Serializable]
	internal sealed class Escort
	{
		public string profileId;

		public string equipmentId;

		public string nickname;

		public string model;

		public int seat;

		public bool peer;
	}

	[Serializable]
	private sealed class Snapshot
	{
		public int protocol;

		public long revision;

		public string error;

		public string selfProfileId;

		public Selection[] players;

		public Escort[] escorts;
	}

	[Serializable]
	private sealed class Publish
	{
		public int protocol = 1;

		public string model;

		public string scavModel;
	}

	internal const string ModelId = "gfl2.destroyer.cn29186";

	private readonly Dictionary<string, Selection> profiles = new Dictionary<string, Selection>(StringComparer.Ordinal);

	private readonly Dictionary<string, Selection> equipment = new Dictionary<string, Selection>(StringComparer.Ordinal);

	private readonly Dictionary<string, Escort> escortProfiles = new Dictionary<string, Escort>(StringComparer.Ordinal);

	private readonly Dictionary<string, Escort> escortEquipment = new Dictionary<string, Escort>(StringComparer.Ordinal);

	private readonly Dictionary<string, Escort> localEscortProfiles = new Dictionary<string, Escort>(StringComparer.Ordinal);

	private readonly Dictionary<string, Escort> localEscortEquipment = new Dictionary<string, Escort>(StringComparer.Ordinal);

	private readonly ManualLogSource log;

	private Task<string> pending;

	private double next;

	private double lastImmediateSync;

	private string sentProfile;

	private string sentModel;

	private string sentScavModel;

	private string lastEscortSignature = "";

	private bool warned;

	private long revision = -1L;

	internal bool Available { get; private set; }

	internal string SelfProfileId { get; private set; }

	internal bool IsPending
	{
		get
		{
			if (pending != null)
			{
				return !pending.IsCompleted;
			}
			return false;
		}
	}

	internal AppearanceSync(ManualLogSource logger)
	{
		log = logger;
	}

	internal string Resolve(string profileId, string equipmentId)
	{
		Selection value;
		if (!string.IsNullOrEmpty(profileId))
		{
			if (!profiles.TryGetValue(profileId, out value))
			{
				return null;
			}
			return value.model;
		}
		if (string.IsNullOrEmpty(equipmentId) || !equipment.TryGetValue(equipmentId, out value))
		{
			return null;
		}
		return value.model;
	}

	internal string ProfileForEquipment(string equipmentId)
	{
		if (string.IsNullOrEmpty(equipmentId))
		{
			return null;
		}
		if (escortEquipment.TryGetValue(equipmentId, out var value))
		{
			return value.profileId;
		}
		if (localEscortEquipment.TryGetValue(equipmentId, out var value2))
		{
			return value2.profileId;
		}
		if (!equipment.TryGetValue(equipmentId, out var value3))
		{
			return null;
		}
		return value3.profileId;
	}

	internal Escort FindEscort(string profileId, string equipmentId)
	{
		Escort value;
		if (!string.IsNullOrEmpty(profileId))
		{
			if (escortProfiles.TryGetValue(profileId, out value))
			{
				return value;
			}
			if (localEscortProfiles.TryGetValue(profileId, out value))
			{
				return value;
			}
			return null;
		}
		if (!string.IsNullOrEmpty(equipmentId))
		{
			if (escortEquipment.TryGetValue(equipmentId, out value))
			{
				return value;
			}
			if (localEscortEquipment.TryGetValue(equipmentId, out value))
			{
				return value;
			}
		}
		return null;
	}

	internal void RegisterLocalEscortImmediate(string profileId, string equipmentId, string nickname, int seat)
	{
		if (!string.IsNullOrEmpty(profileId))
		{
			Escort value = new Escort
			{
				profileId = profileId,
				equipmentId = (equipmentId ?? ""),
				nickname = (nickname ?? ""),
				seat = seat
			};
			localEscortProfiles[profileId] = value;
			escortProfiles[profileId] = value;
			if (!string.IsNullOrEmpty(equipmentId))
			{
				localEscortEquipment[equipmentId] = value;
				escortEquipment[equipmentId] = value;
			}
		}
	}

	internal void ReleaseRaidAliases()
	{
		localEscortProfiles.Clear();
		localEscortEquipment.Clear();
	}

	internal void Invalidate()
	{
		next = 0.0;
		sentModel = null;
		sentScavModel = null;
	}

	internal void RequestImmediateSync(Profile profile, string selected, string scavSelected = "")
	{
		double unscaledTimeAsDouble = Time.unscaledTimeAsDouble;
		if (!(unscaledTimeAsDouble - lastImmediateSync < 0.75))
		{
			lastImmediateSync = unscaledTimeAsDouble;
			next = 0.0;
			if (profile != null && pending == null)
			{
				string id = profile.Id;
				string model = selected ?? "";
				string scavModel = scavSelected ?? "";
				pending = RequestHandler.PostJsonAsync("/character-appearance/v1/sync", WardrobeJson.ToJson(new Publish
				{
					model = model,
					scavModel = scavModel
				}));
				sentProfile = id;
				sentModel = model;
				sentScavModel = scavModel;
				next = unscaledTimeAsDouble + 8.0;
			}
		}
	}

	internal bool Tick(Profile profile, string selected, string scavSelected = "")
	{
		bool result = false;
		if (pending != null && pending.IsCompleted)
		{
			try
			{
				Snapshot snapshot = WardrobeJson.FromJson<Snapshot>(pending.GetAwaiter().GetResult());
				if (snapshot == null || snapshot.protocol != 1 || snapshot.players == null || !string.IsNullOrEmpty(snapshot.error))
				{
					throw new InvalidOperationException("Appearance registry is unavailable.");
				}
				Available = true;
				SelfProfileId = snapshot.selfProfileId;
				escortProfiles.Clear();
				escortEquipment.Clear();
				List<string> list = new List<string>((snapshot.escorts != null) ? snapshot.escorts.Length : 0);
				if (snapshot.escorts != null)
				{
					Escort[] escorts = snapshot.escorts;
					foreach (Escort escort in escorts)
					{
						if (escort != null && !string.IsNullOrEmpty(escort.profileId))
						{
							escortProfiles[escort.profileId] = escort;
							if (!string.IsNullOrEmpty(escort.equipmentId))
							{
								escortEquipment[escort.equipmentId] = escort;
							}
							list.Add(escort.profileId + "|" + escort.equipmentId + "|" + escort.seat + "|" + escort.nickname + "|" + escort.model + "|" + escort.peer);
						}
					}
				}
				list.Sort(StringComparer.Ordinal);
				string text = string.Join(";", list);
				if (text != lastEscortSignature)
				{
					lastEscortSignature = text;
					result = true;
				}
				if (snapshot.revision != revision)
				{
					profiles.Clear();
					equipment.Clear();
					Selection[] players = snapshot.players;
					foreach (Selection selection in players)
					{
						if (selection != null && !string.IsNullOrEmpty(selection.profileId) && !string.IsNullOrEmpty(selection.model))
						{
							profiles[selection.profileId] = selection;
							if (!string.IsNullOrEmpty(selection.equipmentId))
							{
								equipment[selection.equipmentId] = selection;
							}
						}
					}
					revision = snapshot.revision;
					result = true;
				}
			}
			catch (Exception ex)
			{
				Available = false;
				next = Time.unscaledTimeAsDouble + 30.0;
				if (!warned)
				{
					warned = true;
					log.LogWarning("Shared appearance service not available; local appearance remains usable. Install Exilium.Demo.Appearance on the shared SPT server. " + ex.GetBaseException().Message);
				}
			}
			pending = null;
		}
		if (profile == null || pending != null)
		{
			return result;
		}
		string id = profile.Id;
		string text2 = selected ?? "";
		string text3 = scavSelected ?? "";
		if (!(id != sentProfile) && !(text2 != sentModel) && !(text3 != sentScavModel) && Time.unscaledTimeAsDouble < next)
		{
			return result;
		}
		pending = RequestHandler.PostJsonAsync("/character-appearance/v1/sync", WardrobeJson.ToJson(new Publish
		{
			model = text2,
			scavModel = text3
		}));
		sentProfile = id;
		sentModel = text2;
		sentScavModel = text3;
		next = Time.unscaledTimeAsDouble + 8.0;
		return result;
	}
}
