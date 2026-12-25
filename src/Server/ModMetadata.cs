using System.Collections.Generic;
using SPTarkov.Server.Core.Models.Spt.Mod;
using SemanticVersioning;

namespace Gfl2.CharacterAppearance.Server;

public record ModMetadata : IModMetadata
{
	public string ModGuid { get; init; } = "local.gfl2.demo.appearance";

	public string Name { get; init; } = "Exilium Demo Appearance and Escort";

	public string Author { get; init; } = "GFL2 Exilium";

	public List<string>? Contributors { get; init; }

	public Version Version { get; init; } = new Version("1.0.0");

	public Range SptVersion { get; init; } = new Range("=4.1.6");

	public bool HasPrepatcher { get; init; }

	public List<string>? Incompatibilities { get; init; }

	public Dictionary<string, Range>? ModDependencies { get; init; }

	public string? Url { get; init; }

	public bool? IsBundleMod { get; init; } = false;

	public string License { get; init; } = "LicenseRef-MITNC-1.1";
}
