namespace Gfl2.CharacterAppearance.Server;

public sealed record EscortPreview(string profileId, string equipmentId, string nickname, int seat, string model = "", bool peer = false);
