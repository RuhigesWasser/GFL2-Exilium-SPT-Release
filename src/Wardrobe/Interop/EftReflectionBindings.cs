using System;
using System.Collections.Generic;
using System.Reflection;
using EFT;
using EFT.CameraControl;
using EFT.NextObservedPlayer;
using EFT.UI;
using EFT.UI.Gestures;
using EFT.UI.Matchmaker;
using HarmonyLib;
using UnityEngine;
using Il2CppInterop.Runtime.InteropTypes.Arrays;

namespace Gfl2.Destroyer
{
    /// <summary>
    /// Uniform wrapper for EFT private/internal member bindings:
    /// wraps <see cref="FieldInfo"/> on Mono (SPT 4.1.6) and <see cref="PropertyInfo"/> (with
    /// IL2CPP array unwrapping where callers expect managed arrays) on IL2CPP (SPT 5.0).
    /// </summary>
    internal sealed class EftFieldBinding
    {
        private readonly PropertyInfo prop;
        private readonly Func<object, object> customGet;
        private readonly Action<object, object> customSet;
        private readonly bool unwrapArray;

        internal EftFieldBinding(PropertyInfo prop, bool unwrapArray = false)
        {
            this.prop = prop;
            this.unwrapArray = unwrapArray;
        }

        internal EftFieldBinding(Func<object, object> getter, Action<object, object> setter = null)
        {
            this.customGet = getter;
            this.customSet = setter;
        }

        internal bool IsValid => prop != null || customGet != null;
        internal Type FieldType => prop?.PropertyType;
        internal string Name => prop?.Name ?? "";
        internal Type DeclaringType => prop?.DeclaringType;

        internal object GetValue(object obj)
        {
            object val = customGet != null ? customGet(obj) : prop?.GetValue(obj, null);
            if (!unwrapArray || val == null) return val;
            if (val is Il2CppStringArray sa) return (string[])sa;
            if (val is Il2CppReferenceArray<Transform> ta) return (Transform[])ta;
            if (val is Il2CppReferenceArray<RootMotion.FinalIK.LimbIK> la) return (RootMotion.FinalIK.LimbIK[])la;
            if (val is Il2CppReferenceArray<BotZone> za) return (BotZone[])za;
            return val;
        }

        internal void SetValue(object obj, object value)
        {
            if (customSet != null) customSet(obj, value);
            else prop?.SetValue(obj, value, null);
        }

        internal static EftFieldBinding Bind(Type type, string name, bool unwrapArray = false)
        {
            var p = AccessTools.Property(type, name);
            return p != null ? new EftFieldBinding(p, unwrapArray) : null;
        }
    }

    /// <summary>
    /// Centralized registry for all private/internal EFT reflection bindings.
    /// Isolates obfuscated or internal member names into a single self-validating module so future
    /// EFT client updates only require adjusting bindings in one place.
    /// </summary>
    internal static class EftReflectionBindings
    {
        // --- PlayerModelView & Matchmaker Preview ---
        internal static readonly EftFieldBinding ViewLoaderField =
            EftFieldBinding.Bind(typeof(PlayerModelView), "_playerModelLoader");
        internal static readonly EftFieldBinding ViewCancelField =
            EftFieldBinding.Bind(typeof(PlayerModelView), "_loadingCancellation");
        internal static readonly EftFieldBinding PreviewPlayerField =
            EftFieldBinding.Bind(typeof(MatchMakerPlayerPreview), "_player");
        internal static readonly EftFieldBinding PreviewModelViewField =
            EftFieldBinding.Bind(typeof(MatchMakerPlayerPreview), "_playerModelView");
        internal static readonly EftFieldBinding OfflineCullingPlayerField =
            EftFieldBinding.Bind(typeof(OfflinePlayerCulling), "_player");

        // --- PlayerBody & Diz.Skinning ---
        internal static readonly EftFieldBinding BodyLayerField =
            EftFieldBinding.Bind(typeof(PlayerBody), "_layer");
        internal static readonly EftFieldBinding BodyHoodedDressField =
            EftFieldBinding.Bind(typeof(PlayerBody), "_hoodedDress");
        internal static readonly EftFieldBinding DizSkinBonePathsField =
            EftFieldBinding.Bind(typeof(Diz.Skinning.Skin), "_bonePaths", unwrapArray: true);
        internal static readonly EftFieldBinding DizSkinRootBonePathField =
            EftFieldBinding.Bind(typeof(Diz.Skinning.Skin), "_rootBonePath");
        internal static readonly EftFieldBinding DizSkinSkeletonField =
            EftFieldBinding.Bind(typeof(Diz.Skinning.Skin), "_skeleton");
        internal static readonly EftFieldBinding DizSkinSmrField =
            EftFieldBinding.Bind(typeof(Diz.Skinning.Skin), "_skinnedMeshRenderer");
        internal static readonly EftFieldBinding ArmBandCustomizationPairsField =
            EftFieldBinding.Bind(typeof(EFT.Visual.ArmBandView), "_customizationIdPair");

        // --- Player & Weapon IK ---
        internal static readonly EftFieldBinding PlayerMarkersField =
            EftFieldBinding.Bind(typeof(Player), "_markers", unwrapArray: true);
        internal static readonly EftFieldBinding PlayerGripRefsField =
            EftFieldBinding.Bind(typeof(Player), "_gripReferences", unwrapArray: true);
        internal static readonly EftFieldBinding PlayerLimbsField =
            EftFieldBinding.Bind(typeof(Player), "_limbs", unwrapArray: true);
        internal static readonly EftFieldBinding PlayerRawWeightField =
            EftFieldBinding.Bind(typeof(Player), "_rawWeight");
        internal static readonly EftFieldBinding PlayerSpeechSourceField =
            EftFieldBinding.Bind(typeof(Player), "_speechSource");
        internal static readonly EftFieldBinding PlayerStepSourceField =
            EftFieldBinding.Bind(typeof(Player), "NestedStepSoundSource");
        internal static readonly EftFieldBinding PlayerCurrentSurfaceSetField =
            EftFieldBinding.Bind(typeof(Player), "_currentSet");
        internal static readonly EftFieldBinding BabLimbsField =
            EftFieldBinding.Bind(typeof(BundleAnimationBones), "_limbs", unwrapArray: true);
        internal static readonly EftFieldBinding PoserWeaponAnimatorField =
            EftFieldBinding.Bind(typeof(global::MenuPlayerPoser), "_weaponAnimator");

        // --- ObservedPlayerAudioController & Speakers ---
        internal static readonly EftFieldBinding ObservedViewField =
            EftFieldBinding.Bind(typeof(ObservedPlayerAudioController), "_observer");
        internal static readonly EftFieldBinding ObservedSpeakerField =
            EftFieldBinding.Bind(typeof(ObservedPlayerAudioController), "_speaker");
        internal static readonly EftFieldBinding ObservedStepSourceField =
            EftFieldBinding.Bind(typeof(ObservedPlayerAudioController), "_nestedStepSoundSource");
        internal static readonly EftFieldBinding ObservedSurfaceSetField =
            EftFieldBinding.Bind(typeof(ObservedPlayerAudioController), "_currentSet");
        internal static readonly EftFieldBinding ObservedGroundField =
            EftFieldBinding.Bind(typeof(ObservedPlayerAudioController), "_currentSurface");
        internal static readonly EftFieldBinding ObservedEnvironmentField =
            EftFieldBinding.Bind(typeof(ObservedPlayerAudioController), "Environment");
        internal static readonly EftFieldBinding ObservedSpecificStepField =
            EftFieldBinding.Bind(typeof(ObservedPlayerAudioController), "_specificStepAudioController");
        internal static readonly MethodInfo ObservedStepSoundMethod =
            AccessTools.Method(typeof(ObservedPlayerAudioController), "PlayStepSound", Type.EmptyTypes)
            ?? AccessTools.Method(typeof(ObservedPlayerAudioController), "method_53", Type.EmptyTypes);
        internal static readonly MethodInfo ObservedTurnSoundMethod =
            AccessTools.Method(typeof(ObservedPlayerAudioController), "PlayTurnSound");
        internal static readonly MethodInfo ObservedInitializeMethod =
            AccessTools.Method(typeof(ObservedPlayerAudioController), "Initialize");

        // --- Seasonal Step Layer Controller (Winter Snow / Mud / DryLeaves) ---
        internal static readonly Type StepLayerControllerType =
            AccessTools.TypeByName("Audio.AmbientSubsystem.PlayerStepLayerAudioController");
        internal static readonly MethodInfo StepLayerPlayMethod =
            StepLayerControllerType != null ? AccessTools.Method(StepLayerControllerType, "Play") : null;
        internal static readonly EftFieldBinding StepLayerPlayerField =
            StepLayerControllerType != null ? EftFieldBinding.Bind(StepLayerControllerType, "_player") : null;
        internal static readonly EftFieldBinding StepLayerSurfaceField =
            StepLayerControllerType != null ? EftFieldBinding.Bind(StepLayerControllerType, "_currentSurface") : null;
        internal static readonly EftFieldBinding StepLayerUnderRoofField =
            StepLayerControllerType != null ? EftFieldBinding.Bind(StepLayerControllerType, "_isUnderRoof") : null;
        internal static readonly EftFieldBinding GesturesMenuAvailableField =
            EftFieldBinding.Bind(typeof(GesturesMenu), "_availablePhrases");
        internal static readonly EftFieldBinding GesturesQuickAvailableField =
            EftFieldBinding.Bind(typeof(GesturesQuickPanel), "_availablePhrases");
        internal static readonly EftFieldBinding SpeakerImportanceField =
            EftFieldBinding.Bind(typeof(BaseSpeaker), "_importance");

        // --- BotSpawner & Raid World ---
        internal static readonly EftFieldBinding SpawnerBotCreatorField =
            EftFieldBinding.Bind(typeof(BotSpawner), "_botCreator");
        internal static readonly EftFieldBinding SpawnerDeadBodiesField =
            EftFieldBinding.Bind(typeof(BotSpawner), "_deadBodiesController");
        internal static readonly EftFieldBinding SpawnerAllPlayersField =
            EftFieldBinding.Bind(typeof(BotSpawner), "_allPlayers");
        internal static readonly EftFieldBinding SpawnerInSpawnProcessField =
            EftFieldBinding.Bind(typeof(BotSpawner), "_inSpawnProcess");
        internal static readonly EftFieldBinding OwnerLocationField =
            EftFieldBinding.Bind(typeof(GamePlayerOwner), "_location");

        // --- MatchMakerAcceptScreen, MainMenuShowOperation & TarkovApplication ---
        internal static readonly EftFieldBinding ScreenMatchmakerField =
            EftFieldBinding.Bind(typeof(MatchMakerAcceptScreen), "MatchmakerPlayersController");
        internal static readonly EftFieldBinding ScreenSessionField =
            EftFieldBinding.Bind(typeof(MatchMakerAcceptScreen), "_backEndSession");
        internal static readonly EftFieldBinding ScreenProfileField =
            EftFieldBinding.Bind(typeof(MatchMakerAcceptScreen), "_selectedProfile");
        internal static readonly EftFieldBinding ScreenRaidSettingsField =
            EftFieldBinding.Bind(typeof(MatchMakerAcceptScreen), "_raidSettings");
        internal static readonly EftFieldBinding ScreenAcceptButtonField =
            EftFieldBinding.Bind(typeof(MatchMakerAcceptScreen), "_acceptButton");
        internal static readonly EftFieldBinding ControllerCurrentPlayerField =
            EftFieldBinding.Bind(typeof(MatchmakerPlayersController), "CurrentPlayer");
        internal static readonly MethodInfo ControllerGetGroupStatusMethod =
            AccessTools.Method(typeof(MatchmakerPlayersController), "GetGroupStatus");
        internal static readonly EftFieldBinding MenuOperationMatchmakerField =
            new EftFieldBinding(obj => Gfl2Cast.As<MainMenuShowOperation>(obj)?.Matchmaker?.MatchmakerPlayersController);
        internal static readonly MethodInfo MenuOperationGroupIdSetter =
            AccessTools.PropertySetter(typeof(MatchmakerOperation), "GroupId");
        internal static readonly MethodInfo MenuOperationMatchingTypeSetter =
            AccessTools.PropertySetter(typeof(MatchmakerOperation), "MatchingType");
        internal static readonly EftFieldBinding TarkovAppRaidSettingsField =
            EftFieldBinding.Bind(typeof(TarkovApplication), "_raidSettings");
        internal static readonly EftFieldBinding TarkovAppMenuOperationField =
            EftFieldBinding.Bind(typeof(TarkovApplication), "_menuOperation");

        // --- Camera & UI Tabs ---
        internal static readonly EftFieldBinding CameraCurrentStateField =
            EftFieldBinding.Bind(typeof(PlayerCameraController), "_currentCameraState");
        internal static readonly EftFieldBinding TabControllerField =
            EftFieldBinding.Bind(typeof(global::Tab), "Controller");
        internal static readonly EftFieldBinding TabNormalSpriteField =
            EftFieldBinding.Bind(typeof(global::Tab), "_normalSprite");
        internal static readonly EftFieldBinding TabSelectedField =
            EftFieldBinding.Bind(typeof(global::Tab), "_selected");
        internal static readonly EftFieldBinding TabUiSelectedField =
            EftFieldBinding.Bind(typeof(global::Tab), "_uiSelected");
        internal static readonly EftFieldBinding TabGroupIsChangingField =
            EftFieldBinding.Bind(typeof(TabGroup), "_isChangingSelection");
        internal static readonly EftFieldBinding InventoryTabsField =
            EftFieldBinding.Bind(typeof(InventoryScreen), "_tabs");
        internal static readonly EftFieldBinding SizedTabsField =
            EftFieldBinding.Bind(typeof(TabSizeController), "_tabs");

        private static bool validated;

        internal static void ValidateStartupBindings()
        {
            if (validated) return;
            validated = true;

            var missing = new List<string>();
            Check(ViewLoaderField, "PlayerModelView._playerModelLoader", missing);
            Check(ViewCancelField, "PlayerModelView._loadingCancellation", missing);
            Check(PreviewPlayerField, "MatchMakerPlayerPreview._player", missing);
            Check(BodyLayerField, "PlayerBody._layer", missing);
            Check(PlayerLimbsField, "Player._limbs", missing);
            Check(PlayerStepSourceField, "Player.NestedStepSoundSource", missing);
            Check(ObservedStepSourceField, "ObservedPlayerAudioController.stepSource", missing);
            Check(SpawnerBotCreatorField, "BotSpawner._botCreator", missing);
            Check(ScreenMatchmakerField, "MatchMakerAcceptScreen.MatchmakerPlayersController", missing);
            Check(ControllerCurrentPlayerField, "MatchmakerPlayersController.CurrentPlayer", missing);
            Check(InventoryTabsField, "InventoryScreen._tabs", missing);
            Check(TabSelectedField, "Tab._selected", missing);
            Check(TabGroupIsChangingField, "TabGroup._isChangingSelection", missing);

            if (missing.Count > 0)
            {
                Rendering.Plugin.Log?.LogWarning("[GFL2-Interop] Reflection binding drift detected (" +
                    missing.Count + "): " + string.Join(", ", missing.ToArray()));
            }
            else
            {
                Rendering.Plugin.Log?.LogInfo("[GFL2-Interop] All core EFT reflection bindings verified.");
            }
        }

        private static void Check(EftFieldBinding member, string label, List<string> missing)
        {
            if (member == null || !member.IsValid) missing.Add(label);
        }
    }
}
