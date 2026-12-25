namespace Gfl2.MainMenu;

internal sealed class HoloSectorNode
{
	public string Id;

	public string MongoId;

	public string LocalizedName;

	public string Description;

	public float NormX;

	public float NormY;

	public int EscapeTimeLimit;

	public int MinPlayers;

	public int MaxPlayers;

	public bool Locked;

	public bool TimeChoice;

	public bool PmcAllowed;

	public bool IsIcebreaker;

	public int MinLevel;

	public int MaxLevel;

	public bool DisabledForScav;

	public bool HasAccessKeyRequirement;

	public bool HasBosses;

	public bool IsModMap;
}
