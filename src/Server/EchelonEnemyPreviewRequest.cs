using SPTarkov.Server.Core.Models.Utils;

namespace Gfl2.CharacterAppearance.Server;

public sealed class EchelonEnemyPreviewRequest : IRequestData
{
	public int protocol { get; set; } = 1;

	public string roleKey { get; set; } = "";
}
