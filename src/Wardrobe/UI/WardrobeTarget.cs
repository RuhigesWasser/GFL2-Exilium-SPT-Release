namespace Gfl2.Destroyer;

internal sealed class WardrobeTarget
{
	internal string Key { get; }

	internal string Name { get; }

	internal string Category { get; }

	internal string SubGroup { get; }

	internal bool IsEnemy { get; }

	internal bool AllowCustomPool { get; }

	internal WardrobeTarget(string key, string name, string category, string subGroup, bool isEnemy, bool allowCustomPool)
	{
		Key = key;
		Name = name;
		Category = category;
		SubGroup = subGroup;
		IsEnemy = isEnemy;
		AllowCustomPool = allowCustomPool;
	}
}
