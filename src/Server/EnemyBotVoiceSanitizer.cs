using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Spt.Tables;

namespace Gfl2.CharacterAppearance.Server;

[Injectable(InjectionType.Transient, int.MaxValue, TypePriority = 200500)]
public sealed partial class EnemyBotVoiceSanitizer : IOnLoad
{
	private readonly BotTable botTable;

	private readonly ISptLogger<EnemyBotVoiceSanitizer> logger;

	public EnemyBotVoiceSanitizer(BotTable botTable, ISptLogger<EnemyBotVoiceSanitizer> logger)
	{
		this.botTable = botTable;
		this.logger = logger;
	}

	public Task OnLoadAsync(CancellationToken cancellationToken)
	{
		cancellationToken.ThrowIfCancellationRequested();
		Dictionary<string, BotType> dictionary = botTable?.Types;
		if (dictionary == null)
		{
			return Task.CompletedTask;
		}
		int num = 0;
		num += RestrictVoices(dictionary, "pmcbot", NativeRaiderVoices);
		num += RestrictVoices(dictionary, "usec", NativeUsecVoices);
		num += RestrictVoices(dictionary, "exusec", NativeUsecVoices);
		num += RestrictVoices(dictionary, "bear", NativeBearVoices);
		if (num > 0)
		{
			logger.Info($"[GFL2-CharacterAppearance] Sanitized {num} non-military/custom voice entries from Raider/USEC/ExUSEC/BEAR AI bot pools.");
		}
		return Task.CompletedTask;
	}

	private static int RestrictVoices(IDictionary<string, BotType?> types, string roleKey, HashSet<string> allowed)
	{
		if (!types.TryGetValue(roleKey, out BotType value) || value?.BotAppearance?.Voice == null)
		{
			return 0;
		}
		Dictionary<MongoId, double> voice = value.BotAppearance.Voice;
		List<MongoId> list = voice.Keys.Where((MongoId k) => !allowed.Contains(k.ToString())).ToList();
		if (list.Count == 0 || list.Count >= voice.Count)
		{
			return 0;
		}
		foreach (MongoId item in list)
		{
			voice.Remove(item);
		}
		return list.Count;
	}
}
