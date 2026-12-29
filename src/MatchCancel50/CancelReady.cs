using System.Collections.Generic;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Callbacks;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Spt.Mod;
using SPTarkov.Server.Core.Routers.Static;
using SPTarkov.Server.Core.Utils;
using SemanticVersioning;

namespace Exilium.MatchCancel50;

public sealed record ModMetadata : IModMetadata
{
    public string ModGuid { get; init; } = "local.exilium.matchcancel50";
    public string Name { get; init; } = "Exilium Match Cancel 5.0";
    public string Author { get; init; } = "GFL2 Exilium SPT contributors";
    public Version Version { get; init; } = new("0.1.3");
    public Range SptVersion { get; init; } = new("~5.0.0");
    public string License { get; init; } = "LicenseRef-MITNC-1.1";
    public List<string>? Contributors { get; init; }
    public List<string>? Incompatibilities { get; init; }
    public Dictionary<string, Range>? ModDependencies { get; init; }
    public bool HasPrepatcher { get; init; }
    public string? Url { get; init; }
}

[Injectable(InjectionType.Singleton)]
public sealed class CancelReadyRouter : StaticRouter
{
    private const string Ready = "/client/match/raid/ready";
    private const string GroupReady = "/client/match/group/raid/ready";
    private const string Unready = "/client/match/raid/not-ready";
    private const string GroupUnready = "/client/match/group/raid/not-ready";

    public CancelReadyRouter(JsonUtil json, MatchCallbacks callbacks)
        : base(json, Aliases(json, callbacks)) { }

    private static IEnumerable<RouteAction> Aliases(JsonUtil json, MatchCallbacks callbacks)
    {
        // 48982 can send the shorter URLs on both entry and exit. Prefer each native route independently.
        var routes = new MatchStaticRouter(json, callbacks);
        if (!routes.CanHandle(Ready, false) && routes.CanHandle(GroupReady, false))
            yield return new RouteAction<EmptyRequestData>(Ready,
                (_, request, session, _, _) => callbacks.RaidReady(GroupReady, request, session));

        if (!routes.CanHandle(Unready, false) && routes.CanHandle(GroupUnready, false))
            yield return new RouteAction<EmptyRequestData>(Unready,
                (_, request, session, _, _) => callbacks.NotRaidReady(GroupUnready, request, session));
    }
}
