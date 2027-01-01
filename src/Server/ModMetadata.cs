using System.Collections.Generic;
using SPTarkov.Server.Core.Models.Spt.Mod;
using SemanticVersioning;

namespace Gfl2.CharacterAppearance.Server;

public record ModMetadata : IModMetadata
{
#if FORGE_METADATA
	internal const string ModuleVersion = "0.27.1";

	public string ModGuid { get; init; } = "local.gfl2.destroyerappearance";

	public string Name { get; init; } = "Exilium";

	public string Author { get; init; } = "GFL2 Exilium SPT contributors";
#else
	internal const string ModuleVersion = "1.0.0";

	public string ModGuid { get; init; } = "local.gfl2.demo.appearance";

	public string Name { get; init; } = "Exilium Demo Appearance and Escort";

	public string Author { get; init; } = "GFL2 Exilium SPT contributors";
#endif

	public List<string>? Contributors { get; init; }

	public Version Version { get; init; } = new Version(ModuleVersion);

	public Range SptVersion { get; init; } = new Range("=4.1.6");

	public bool HasPrepatcher { get; init; }

	public List<string>? Incompatibilities { get; init; }

	public Dictionary<string, Range>? ModDependencies { get; init; }

	public string? Url { get; init; }

	public bool? IsBundleMod { get; init; } = false;

	public string License { get; init; } = "LicenseRef-MITNC-1.1";
}
