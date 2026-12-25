using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Servers;

namespace Gfl2.CharacterAppearance.Server;

[Injectable(InjectionType.Singleton, int.MaxValue)]
public sealed class AppearanceRegistry
{
	private readonly SaveServer saves;

	private readonly EscortPreviews escorts;

	private readonly EchelonServerService echelonService;

	private readonly object gate = new object();

	private readonly Dictionary<string, long> seen = new Dictionary<string, long>();

	private readonly Dictionary<string, Selection> selections;

	private long revision = DateTime.UtcNow.Ticks;

	public AppearanceRegistry(SaveServer saveServer, EchelonServerService echelon, IServiceProvider services, ISptLogger<AppearanceRegistry> log)
	{
		saves = saveServer;
		echelonService = echelon;
		escorts = new EscortPreviews(services, log);
		selections = new Dictionary<string, Selection>();
	}

	public string Sync(MongoId session, AppearanceRequest request)
	{
		if (request.protocol != 1)
		{
			return JsonSerializer.Serialize(new
			{
				protocol = 1,
				error = "unsupported protocol",
				players = Array.Empty<Selection>()
			});
		}
		string text = request.model ?? "";
		string text2 = request.scavModel ?? "";
		if (text.Length > 96 || text.Any((char c) => !char.IsAsciiLetterOrDigit(c) && c != '.' && c != '-' && c != '_'))
		{
			return JsonSerializer.Serialize(new
			{
				protocol = 1,
				error = "invalid model identifier",
				players = Array.Empty<Selection>()
			});
		}
		if (text2.Length > 96 || text2.Any((char c) => !char.IsAsciiLetterOrDigit(c) && c != '.' && c != '-' && c != '_'))
		{
			return JsonSerializer.Serialize(new
			{
				protocol = 1,
				error = "invalid scav model identifier",
				players = Array.Empty<Selection>()
			});
		}
		if (!saves.ProfileExists(session))
		{
			return JsonSerializer.Serialize(new
			{
				protocol = 1,
				error = "profile not ready",
				players = Array.Empty<Selection>()
			});
		}
		SptProfile value = saves.GetProfile(session);
		if (value?.CharacterData?.PmcData?.Id?.ToString() != session.ToString())
		{
			saves.GetProfiles().TryGetValue(session, out value);
		}
		PmcData? obj = value?.CharacterData?.PmcData;
		PmcData pmcData = value?.CharacterData?.ScavData;
		string text3 = obj?.Id.ToString();
		string text4 = obj?.Inventory?.Equipment.ToString();
		string text5 = pmcData?.Id?.ToString();
		string text6 = pmcData?.Inventory?.Equipment?.ToString();
		if (string.IsNullOrEmpty(text3) || string.IsNullOrEmpty(text4))
		{
			return JsonSerializer.Serialize(new
			{
				protocol = 1,
				error = "profile not ready",
				players = Array.Empty<Selection>()
			});
		}
		EscortPreview[] array = escorts.Read(session);
		EscortPreview[] activeSessionEscorts = echelonService.GetActiveSessionEscorts(session);
		EscortPreview[] array2 = ((array.Length != 0 && activeSessionEscorts.Length != 0) ? (from g in array.Concat(activeSessionEscorts).GroupBy<EscortPreview, string>((EscortPreview x) => x.profileId, StringComparer.Ordinal)
			select g.First()).ToArray() : ((array.Length != 0) ? array : activeSessionEscorts));
		lock (gate)
		{
			bool changed = false;
			long now = Environment.TickCount64;
			string[] array3 = (from pair in seen
				where now - pair.Value > 180000
				select pair.Key).ToArray();
			foreach (string key in array3)
			{
				seen.Remove(key);
				if (selections.Remove(key))
				{
					changed = true;
				}
			}
			Publish(text3, text4, text);
			if (!string.IsNullOrEmpty(text5) && text5 != text3)
			{
				Publish(text5, text6 ?? "", text2);
			}
			if (changed)
			{
				revision++;
			}
			return JsonSerializer.Serialize(new
			{
				protocol = 1,
				revision = revision,
				selfProfileId = text3,
				escorts = array2,
				players = selections.Values.ToArray()
			});
			void Publish(string text7, string gear, string look)
			{
				seen[text7] = now;
				if (string.IsNullOrEmpty(look))
				{
					look = "$original";
				}
				if (!selections.TryGetValue(text7, out Selection value2) || !(value2.model == look) || !(value2.equipmentId == gear))
				{
					selections[text7] = new Selection
					{
						profileId = text7,
						equipmentId = gear,
						model = look
					};
					changed = true;
				}
			}
		}
	}
}
