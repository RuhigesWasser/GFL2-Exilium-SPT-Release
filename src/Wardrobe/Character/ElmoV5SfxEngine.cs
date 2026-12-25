using EFT.UI;
using UnityEngine;

namespace Gfl2.Destroyer;

internal static class ElmoV5SfxEngine
{
	private static float lastTickAt;

	internal static void EnsureInitialized(string catalogRoot)
	{
	}

	internal static void Play(ElmoSfx sfx, float volume = 0.72f, float pitch = 1f)
	{
		try
		{
			if (sfx == ElmoSfx.PickerTick || sfx == ElmoSfx.ClosetGlide)
			{
				float unscaledTime = Time.unscaledTime;
				if (unscaledTime - lastTickAt < 0.035f)
				{
					return;
				}
				lastTickAt = unscaledTime;
			}
			WardrobePage.PlayEftSound(sfx switch
			{
				ElmoSfx.HangarOpen => EUISoundType.MenuModdingOpen,
				ElmoSfx.HangarClose => EUISoundType.MenuModdingClose,
				ElmoSfx.SortieEngage => EUISoundType.MenuInstallModVital,
				ElmoSfx.SortieStandby => EUISoundType.MenuWeaponDisassemble,
				ElmoSfx.PickerTick => EUISoundType.ButtonClick,
				ElmoSfx.DispatchConfirm => EUISoundType.TacticalClothingApply,
				ElmoSfx.LoungeEnter => EUISoundType.MenuInspectorWindowOpen,
				ElmoSfx.FolderTabFlip => EUISoundType.ButtonBottomBarClick,
				ElmoSfx.ClosetGlide => EUISoundType.MenuDropdownSelect,
				ElmoSfx.AccSilkSnap => EUISoundType.MenuInstallModGear,
				ElmoSfx.DossierPaper => EUISoundType.MenuOpenContainer,
				ElmoSfx.RealmToHostile => EUISoundType.MenuTraderPress,
				ElmoSfx.CloudSectorSwap => EUISoundType.ButtonBottomBarClick,
				ElmoSfx.MainframeCartInsert => EUISoundType.MenuInstallMag,
				_ => EUISoundType.ButtonClick,
			});
		}
		catch
		{
		}
	}
}
