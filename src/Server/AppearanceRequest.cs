using SPTarkov.Server.Core.Models.Utils;

namespace Gfl2.CharacterAppearance.Server;

public sealed class AppearanceRequest : IRequestData
{
	public int protocol { get; set; }

	public string model { get; set; } = "";

	public string scavModel { get; set; } = "";
}
