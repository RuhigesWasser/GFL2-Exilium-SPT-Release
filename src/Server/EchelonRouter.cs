using System.Threading;
using System.Threading.Tasks;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Utils;

namespace Gfl2.CharacterAppearance.Server;

[Injectable(InjectionType.Singleton, int.MaxValue)]
public sealed class EchelonRouter : StaticRouter
{
	public EchelonRouter(JsonUtil json, EchelonServerService service)
		: base(json, new RouteAction[3]
		{
			new RouteAction<EchelonPrepareRequest>("/character-appearance/v1/echelon/prepare-raid", (string url, EchelonPrepareRequest request, MongoId session, string? output, CancellationToken cancellation) => new ValueTask<string>(service.PrepareRaidEchelon(session, request))),
			new RouteAction<EchelonSettleRequest>("/character-appearance/v1/echelon/settle-loot", (string url, EchelonSettleRequest request, MongoId session, string? output, CancellationToken cancellation) => new ValueTask<string>(service.SettleCarriedLoot(session, request))),
			new RouteAction<EchelonEnemyPreviewRequest>("/character-appearance/v1/echelon/preview-enemy", (string url, EchelonEnemyPreviewRequest request, MongoId session, string? output, CancellationToken cancellation) => new ValueTask<string>(service.PreviewVanillaEnemy(session, request)))
		})
	{
	}
}
