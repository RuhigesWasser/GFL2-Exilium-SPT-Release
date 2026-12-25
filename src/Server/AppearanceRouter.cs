using System.Threading;
using System.Threading.Tasks;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Utils;

namespace Gfl2.CharacterAppearance.Server;

[Injectable(InjectionType.Singleton, int.MaxValue)]
public sealed class AppearanceRouter : StaticRouter
{
	public AppearanceRouter(JsonUtil json, AppearanceRegistry registry)
		: base(json, new RouteAction[1]
		{
			new RouteAction<AppearanceRequest>("/character-appearance/v1/sync", (string url, AppearanceRequest request, MongoId session, string? output, CancellationToken cancellation) => new ValueTask<string>(registry.Sync(session, request)))
		})
	{
	}
}
