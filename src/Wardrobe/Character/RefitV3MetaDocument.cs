using System;
using System.Collections.Generic;

namespace Gfl2.Destroyer;

[Serializable]
internal sealed class RefitV3MetaDocument
{
	public int version = 2;

	public RefitV3SquadSpec[] squads = Array.Empty<RefitV3SquadSpec>();

	public Dictionary<string, RefitV3CharacterMeta> characters = new Dictionary<string, RefitV3CharacterMeta>(StringComparer.OrdinalIgnoreCase);

	public Dictionary<string, RefitV3EnemyIntel> enemyIntel = new Dictionary<string, RefitV3EnemyIntel>(StringComparer.OrdinalIgnoreCase);
}
