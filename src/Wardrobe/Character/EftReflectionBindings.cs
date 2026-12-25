using System.Collections.Generic;
using System.Reflection;
using Diz.Skinning;
using EFT;
using EFT.CameraControl;
using EFT.NextObservedPlayer;
using EFT.UI;
using EFT.UI.Gestures;
using EFT.UI.Matchmaker;
using EFT.Visual;
using Gfl2.Destroyer.Rendering;
using HarmonyLib;

namespace Gfl2.Destroyer;

internal static class EftReflectionBindings
{
	internal static readonly FieldInfo ViewLoaderField = AccessTools.Field(typeof(PlayerModelView), "_playerModelLoader");

	internal static readonly FieldInfo ViewCancelField = AccessTools.Field(typeof(PlayerModelView), "_loadingCancellation");

	internal static readonly FieldInfo PreviewPlayerField = AccessTools.Field(typeof(MatchMakerPlayerPreview), "_player");

	internal static readonly FieldInfo PreviewModelViewField = AccessTools.Field(typeof(MatchMakerPlayerPreview), "_playerModelView");

	internal static readonly FieldInfo OfflineCullingPlayerField = AccessTools.Field(typeof(OfflinePlayerCulling), "_player");

	internal static readonly FieldInfo BodyLayerField = AccessTools.Field(typeof(PlayerBody), "_layer");

	internal static readonly FieldInfo BodyHoodedDressField = AccessTools.Field(typeof(PlayerBody), "_hoodedDress");

	internal static readonly FieldInfo DizSkinBonePathsField = AccessTools.Field(typeof(Skin), "_bonePaths");

	internal static readonly FieldInfo DizSkinRootBonePathField = AccessTools.Field(typeof(Skin), "_rootBonePath");

	internal static readonly FieldInfo DizSkinSkeletonField = AccessTools.Field(typeof(Skin), "_skeleton");

	internal static readonly FieldInfo DizSkinSmrField = AccessTools.Field(typeof(Skin), "_skinnedMeshRenderer");

	internal static readonly FieldInfo ArmBandCustomizationPairsField = AccessTools.Field(typeof(ArmBandView), "_customizationIdPair");

	internal static readonly FieldInfo PlayerMarkersField = AccessTools.Field(typeof(Player), "_markers");

	internal static readonly FieldInfo PlayerGripRefsField = AccessTools.Field(typeof(Player), "_gripReferences");

	internal static readonly FieldInfo PlayerLimbsField = AccessTools.Field(typeof(Player), "_limbs");

	internal static readonly FieldInfo PlayerRawWeightField = AccessTools.Field(typeof(Player), "_rawWeight");

	internal static readonly FieldInfo PlayerSpeechSourceField = AccessTools.Field(typeof(Player), "_speechSource");

	internal static readonly FieldInfo PlayerStepSourceField = AccessTools.Field(typeof(Player), "NestedStepSoundSource");

	internal static readonly FieldInfo PlayerCurrentSurfaceSetField = AccessTools.Field(typeof(Player), "_currentSet");

	internal static readonly FieldInfo BabLimbsField = AccessTools.Field(typeof(BundleAnimationBones), "_limbs");

	internal static readonly FieldInfo PoserWeaponAnimatorField = AccessTools.Field(typeof(MenuPlayerPoser), "_weaponAnimator");

	internal static readonly FieldInfo ObservedViewField = AccessTools.Field(typeof(ObservedPlayerAudioController), "_observer");

	internal static readonly FieldInfo ObservedSpeakerField = AccessTools.Field(typeof(ObservedPlayerAudioController), "_speaker");

	internal static readonly FieldInfo ObservedStepSourceField = AccessTools.Field(typeof(ObservedPlayerAudioController), "betterSource_0");

	internal static readonly FieldInfo ObservedSurfaceSetField = AccessTools.Field(typeof(ObservedPlayerAudioController), "_currentSet");

	internal static readonly FieldInfo ObservedGroundField = AccessTools.Field(typeof(ObservedPlayerAudioController), "_currentSurface");

	internal static readonly FieldInfo GesturesMenuAvailableField = AccessTools.Field(typeof(GesturesMenu), "_availablePhrases");

	internal static readonly FieldInfo GesturesQuickAvailableField = AccessTools.Field(typeof(GesturesQuickPanel), "_availablePhrases");

	internal static readonly FieldInfo SpeakerImportanceField = AccessTools.Field(typeof(BaseSpeaker), "_importance");

	internal static readonly FieldInfo SpawnerBotCreatorField = AccessTools.Field(typeof(BotSpawner), "_botCreator");

	internal static readonly FieldInfo SpawnerDeadBodiesField = AccessTools.Field(typeof(BotSpawner), "_deadBodiesController");

	internal static readonly FieldInfo SpawnerAllPlayersField = AccessTools.Field(typeof(BotSpawner), "_allPlayers");

	internal static readonly FieldInfo SpawnerInSpawnProcessField = AccessTools.Field(typeof(BotSpawner), "_inSpawnProcess");

	internal static readonly FieldInfo OwnerLocationField = AccessTools.Field(typeof(GamePlayerOwner), "_location");

	internal static readonly FieldInfo ScreenMatchmakerField = AccessTools.Field(typeof(MatchMakerAcceptScreen), "MatchmakerPlayersController");

	internal static readonly FieldInfo ScreenSessionField = AccessTools.Field(typeof(MatchMakerAcceptScreen), "_backEndSession");

	internal static readonly FieldInfo ScreenProfileField = AccessTools.Field(typeof(MatchMakerAcceptScreen), "_selectedProfile");

	internal static readonly FieldInfo ScreenRaidSettingsField = AccessTools.Field(typeof(MatchMakerAcceptScreen), "_raidSettings");

	internal static readonly FieldInfo ScreenAcceptButtonField = AccessTools.Field(typeof(MatchMakerAcceptScreen), "_acceptButton");

	internal static readonly FieldInfo ControllerCurrentPlayerField = AccessTools.Field(typeof(MatchmakerPlayersController), "CurrentPlayer");

	internal static readonly MethodInfo ControllerGetGroupStatusMethod = AccessTools.Method(typeof(MatchmakerPlayersController), "GetGroupStatus");

	internal static readonly FieldInfo MenuOperationMatchmakerField = AccessTools.Field(typeof(MainMenuShowOperation), "_matchmakerPlayersController");

	internal static readonly MethodInfo MenuOperationGroupIdSetter = AccessTools.PropertySetter(typeof(MainMenuShowOperation), "GroupId");

	internal static readonly MethodInfo MenuOperationMatchingTypeSetter = AccessTools.PropertySetter(typeof(MainMenuShowOperation), "MatchingType");

	internal static readonly FieldInfo TarkovAppRaidSettingsField = AccessTools.Field(typeof(TarkovApplication), "_raidSettings");

	internal static readonly FieldInfo TarkovAppMenuOperationField = AccessTools.Field(typeof(TarkovApplication), "_menuOperation");

	internal static readonly FieldInfo CameraCurrentStateField = AccessTools.Field(typeof(PlayerCameraController), "_currentCameraState");

	internal static readonly FieldInfo TabControllerField = AccessTools.Field(typeof(Tab), "Controller");

	internal static readonly FieldInfo TabNormalSpriteField = AccessTools.Field(typeof(Tab), "_normalSprite");

	internal static readonly FieldInfo TabSelectedField = AccessTools.Field(typeof(Tab), "_selected");

	internal static readonly FieldInfo TabUiSelectedField = AccessTools.Field(typeof(Tab), "_uiSelected");

	internal static readonly FieldInfo TabGroupIsChangingField = AccessTools.Field(typeof(TabGroup), "_isChangingSelection");

	internal static readonly FieldInfo InventoryTabsField = AccessTools.Field(typeof(InventoryScreen), "_tabs");

	internal static readonly FieldInfo SizedTabsField = AccessTools.Field(typeof(TabSizeController), "_tabs");

	private static bool validated;

	internal static void ValidateStartupBindings()
	{
		if (!validated)
		{
			validated = true;
			List<string> list = new List<string>();
			Check(ViewLoaderField, "PlayerModelView._playerModelLoader", list);
			Check(ViewCancelField, "PlayerModelView._loadingCancellation", list);
			Check(PreviewPlayerField, "MatchMakerPlayerPreview._player", list);
			Check(BodyLayerField, "PlayerBody._layer", list);
			Check(PlayerLimbsField, "Player._limbs", list);
			Check(PlayerStepSourceField, "Player.NestedStepSoundSource", list);
			Check(ObservedStepSourceField, "ObservedPlayerAudioController.betterSource_0", list);
			Check(SpawnerBotCreatorField, "BotSpawner._botCreator", list);
			Check(ScreenMatchmakerField, "MatchMakerAcceptScreen.MatchmakerPlayersController", list);
			Check(InventoryTabsField, "InventoryScreen._tabs", list);
			Check(TabSelectedField, "Tab._selected", list);
			Check(TabGroupIsChangingField, "TabGroup._isChangingSelection", list);
			if (list.Count > 0)
			{
				Plugin.Log?.LogWarning("[GFL2-Interop] Reflection binding drift detected (" + list.Count + "): " + string.Join(", ", list.ToArray()));
			}
			else
			{
				Plugin.Log?.LogInfo("[GFL2-Interop] All core EFT reflection bindings verified.");
			}
		}
	}

	private static void Check(MemberInfo member, string label, List<string> missing)
	{
		if (member == null)
		{
			missing.Add(label);
		}
	}
}
