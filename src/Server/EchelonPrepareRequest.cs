using SPTarkov.Server.Core.Models.Utils;

namespace Gfl2.CharacterAppearance.Server;

public sealed class EchelonPrepareRequest : IRequestData
{
	public int protocol { get; set; } = 1;

	public int demoTier { get; set; } = 3;

	public string location { get; set; } = "factory4_day";

	public EchelonSlotRequest[]? slots { get; set; }
}
