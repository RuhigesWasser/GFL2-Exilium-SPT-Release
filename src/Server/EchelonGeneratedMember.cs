using System;

namespace Gfl2.CharacterAppearance.Server;

public sealed class EchelonGeneratedMember
{
	public int seat { get; set; }

    public bool resolvedSignatureWeapon { get; set; }

	public int aid { get; set; }

	public string profileId { get; set; } = "";

	public string equipmentId { get; set; } = "";

	public string dollId { get; set; } = "";

	public string nickname { get; set; } = "";

	public string profileJson { get; set; } = "";

	public string[] initialItemIds { get; set; } = Array.Empty<string>();
}
