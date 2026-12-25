using Comfort.Common;
using EFT;
using HarmonyLib;

namespace Gfl2.Destroyer.Rendering;

[HarmonyPatch(typeof(GameWorld), "OnGameStarted")]
internal static class RaidWorldReady
{
	private static GameWorld playable;

	internal static bool IsReady
	{
		get
		{
			GameWorld gameWorld = (Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null);
			if (gameWorld != null)
			{
				if (!(gameWorld == playable))
				{
					return gameWorld is HideoutGameWorld;
				}
				return true;
			}
			return false;
		}
	}

	internal static bool IsBattleRaid
	{
		get
		{
			GameWorld gameWorld = (Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null);
			if (gameWorld != null && gameWorld == playable)
			{
				return !(gameWorld is HideoutGameWorld);
			}
			return false;
		}
	}

	private static void Postfix(GameWorld __instance)
	{
		playable = __instance;
		if (__instance != null && !(__instance is HideoutGameWorld))
		{
			WardrobeUI.Current?.ReleaseForBattleRaid();
		}
	}
}
