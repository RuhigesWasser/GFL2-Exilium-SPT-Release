using System;

namespace Gfl2.Destroyer;

[Serializable]
internal sealed class RefitV3CharacterMeta
{
	public string squad = "";

	public string squadKey = "";

	public string squadName = "";

	public string logoKey = "";

	internal string EffectiveSquadKey
	{
		get
		{
			string text;
			if (string.IsNullOrEmpty(squad))
			{
				text = squadKey;
				if (text == null)
				{
					return "";
				}
			}
			else
			{
				text = squad;
			}
			return text;
		}
	}
}
