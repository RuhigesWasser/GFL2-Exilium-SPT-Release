using SPTarkov.Server.Core.Models.Utils;

namespace Gfl2.CharacterAppearance.Server;

public sealed class EchelonSettleRequest : IRequestData
{
	public int protocol { get; set; } = 1;

	public string raidId { get; set; } = "";

	public string[]? escortNames { get; set; }

	public bool englishMail { get; set; }

    public string itemsJson { get; set; } = "";
}
