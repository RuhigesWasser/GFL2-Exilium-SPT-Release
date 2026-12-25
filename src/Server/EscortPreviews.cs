using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using SPTarkov.Common.Models.Logging;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Profile;

namespace Gfl2.CharacterAppearance.Server;

internal sealed class EscortPreviews
{
	private readonly IServiceProvider services;

	private readonly ISptLogger<AppearanceRegistry> log;

	private readonly object gate = new object();

	private bool bound;

	private bool warned;

	private Func<MongoId, List<SptProfile>>? hires;

	private Func<MongoId, List<SptProfile>>? group;

	internal EscortPreviews(IServiceProvider services, ISptLogger<AppearanceRegistry> log)
	{
		this.services = services;
		this.log = log;
	}

	private Func<MongoId, List<SptProfile>> Bind(Assembly assembly, string typeName, string methodName)
	{
		Type type = assembly.GetType("MiyakoCarryService.Server.Controllers." + typeName, throwOnError: true);
		object target = services.GetService(type) ?? throw new InvalidOperationException(typeName + " is unavailable");
		return type.GetMethod(methodName, new Type[1] { typeof(MongoId) }).CreateDelegate<Func<MongoId, List<SptProfile>>>(target);
	}

	internal EscortPreview[] Read(MongoId leader)
	{
		lock (gate)
		{
			try
			{
				if (!bound)
				{
					Assembly assembly = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault((Assembly a) => a.GetName().Name == "Himesamanoyume.MiyakoCarryServiceServer");
					if (assembly != null)
					{
						hires = Bind(assembly, "ProfileController", "GetAllMcsBotPlayerProfileByBossId");
						group = Bind(assembly, "RaidController", "GetAllGroupMemberProfiles");
					}
					bound = true;
				}
				if (hires == null || group == null)
				{
					return Array.Empty<EscortPreview>();
				}
				List<SptProfile> list = hires(leader);
				if (list.Count == 0)
				{
					return Array.Empty<EscortPreview>();
				}
				List<SptProfile> active = group(leader);
				List<EscortPreview> list2 = new List<EscortPreview>(list.Count * 2);
				AddSide(list2, list, active, (SptProfile p) => p.CharacterData?.PmcData);
				AddSide(list2, list, active, (SptProfile p) => p.CharacterData?.ScavData);
				return list2.ToArray();
			}
			catch (Exception ex)
			{
				if (!warned)
				{
					log.Warning("Could not read Miyako's wardrobe preview roster.", ex);
					warned = true;
				}
				return Array.Empty<EscortPreview>();
			}
		}
	}

	private static void AddSide(List<EscortPreview> result, List<SptProfile> owned, List<SptProfile> active, Func<SptProfile, PmcData?> side)
	{
		List<string> list = active.Select((SptProfile p) => side(p)?.Id?.ToString()).OfType<string>().Distinct<string>(StringComparer.Ordinal)
			.OrderBy<string, string>((string id) => id, StringComparer.Ordinal)
			.ToList();
		foreach (SptProfile item in owned)
		{
			PmcData pmcData = side(item);
			string text = pmcData?.Id?.ToString();
			if (!string.IsNullOrEmpty(text))
			{
				int seat = list.IndexOf(text) + 1;
				result.Add(new EscortPreview(text, pmcData?.Inventory?.Equipment?.ToString() ?? "", pmcData?.Info?.Nickname ?? "", seat));
			}
		}
	}
}
