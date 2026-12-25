using System;

namespace Gfl2.Destroyer;

[Serializable]
internal sealed class CharacterArchiveCatalog
{
	public int version = 1;

	public CharacterArchiveEntry[] entries;
}
