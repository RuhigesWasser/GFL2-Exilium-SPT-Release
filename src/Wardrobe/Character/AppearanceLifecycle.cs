using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Comfort.Common;
using Diz.Binding;
using EFT;
using EFT.Interactive;
using EFT.InventoryLogic;
using EFT.NextObservedPlayer;
using EFT.UI;
using EFT.UI.Matchmaker;
using EFT.Visual;
using Gfl2.Destroyer.Rendering;
using HarmonyLib;
using UnityEngine;

namespace Gfl2.Destroyer;

internal static class AppearanceLifecycle
{
	private sealed class VisualIdentity
	{
		public string ProfileId;
	}

	[HarmonyPatch(typeof(InventoryPlayerModelWithStatsWindow), "CG_ShowPreview")]
	internal static class OverviewOpen
	{
		private static void Postfix(PlayerModelView ____playerModelView)
		{
			DefaultPortraitFraming.Open(____playerModelView);
		}
	}

	[HarmonyPatch(typeof(InventoryPlayerModelWithStatsWindow), "ShowPreview")]
	internal static class OverviewShowPreview
	{
		private static void Postfix(PlayerModelView ____playerModelView)
		{
			DefaultPortraitFraming.Open(____playerModelView);
		}
	}

	[HarmonyPatch(typeof(InventoryPlayerModelWithStatsWindow), "Show", new Type[]
	{
		typeof(Profile),
		typeof(InventoryController),
		typeof(bool)
	})]
	internal static class OverviewProfile
	{
		private static void Prefix(ref Profile __0)
		{
			if (DestroyerAppearance.Instance != null)
			{
				__0 = DestroyerAppearance.Instance.PresentedProfile(__0);
			}
		}
	}

	[HarmonyPatch(typeof(PlayerModelView), "Show", new Type[]
	{
		typeof(Profile),
		typeof(InventoryController),
		typeof(Action),
		typeof(float),
		typeof(Vector3?),
		typeof(bool)
	})]
	internal static class MenuProfile
	{
		private static void Prefix(PlayerModelView __instance, ref Profile __0)
		{
			if (DestroyerAppearance.Instance != null && (UnityEngine.Object)(object)((Component)(object)__instance).GetComponentInParent<MenuScreen>() != null)
			{
				__0 = DestroyerAppearance.Instance.PresentedProfile(__0);
			}
			if (__0 != null)
			{
				RememberView(__instance, __0.Id);
				if (__0.Inventory?.Equipment != null)
				{
					visualOwners.GetOrCreateValue(__0.Inventory.Equipment).ProfileId = __0.Id;
				}
			}
		}
	}

	[HarmonyPatch(typeof(Profile), "GetVisualEquipmentState")]
	internal static class ProfileVisual
	{
		private static void Prefix(Profile __instance)
		{
			RememberProfileRole(__instance);
			CustomizationFallback.SanitizeProfile(__instance);
		}

		private static void Postfix(Profile __instance, PlayerVisualRepresentation __result)
		{
			Remember(__result, __instance.Id);
		}
	}

	[HarmonyPatch(typeof(Profile), "GetAllPrefabPaths")]
	internal static class ProfilePrefabPaths
	{
		private static void Prefix(Profile __instance)
		{
			CustomizationFallback.SanitizeProfile(__instance);
		}
	}

	[HarmonyPatch(typeof(PlayerModelLoader), "Load")]
	internal static class ModelLoaderSanitize
	{
		private static void Prefix(PlayerVisualRepresentation playerVisual)
		{
			CustomizationFallback.SanitizeVisual(playerVisual);
		}
	}

	[HarmonyPatch(typeof(Player), "Init")]
	internal static class PlayerVoiceGuard
	{
		private static void Prefix(Profile profile)
		{
			RememberProfileRole(profile);
			CustomizationFallback.SanitizeVoiceOnly(profile);
		}

		private static void Postfix(Player __instance, Profile profile)
		{
			try
			{
				if (__instance != null && __instance.PlayerBody != null)
				{
					DestroyerAppearance.Instance?.NotifyPlayerSpawned(__instance, profile?.Id);
				}
			}
			catch
			{
			}
		}
	}

	[HarmonyPatch(typeof(ObservedPlayerControllerFactory), "CreateInstance")]
	internal static class ObservedVoiceGuard
	{
		private static void Prefix(ObservedPlayerSpawnMessage message)
		{
			if (message.Customization != null)
			{
				CustomizationFallback.Sanitize(message.Customization, message.Side, includeHands: false, includeVoice: true);
			}
		}
	}

	[HarmonyPatch(typeof(ObjectsFactory.Pools), "ConvertResourceInfo", new Type[] { typeof(ICollection<ResourceKey>) })]
	internal static class PoolResourceGuard
	{
		private static void Prefix(ref ICollection<ResourceKey> resources)
		{
			CustomizationFallback.FilterValidResources(ref resources);
		}
	}

	[HarmonyPatch(typeof(RaidPlayer), "UpdateVisualRepresentation")]
	internal static class GroupVisual
	{
		private static void Prefix(RaidPlayer __instance, PlayerVisualRepresentation __0)
		{
			CustomizationFallback.SanitizeVisual(__0);
			Remember(__0, __instance.Id);
		}
	}

	[HarmonyPatch(typeof(MatchMakerPlayerPreview), "Show")]
	internal static class MatchmakerPreviewShow
	{
		private static void Prefix(MatchMakerPlayerPreview __instance, RaidPlayer player)
		{
			if (player != null && !string.IsNullOrEmpty(player.Id))
			{
				Remember(player.PlayerVisualRepresentation, player.Id);
				if (PreviewModelViewField?.GetValue(__instance) is PlayerModelView view)
				{
					RememberView(view, player.Id);
				}
				DestroyerAppearance.Instance?.NotifyMatchmakerPreview(player.Id, player.PlayerVisualRepresentation?.Equipment?.Id.ToString());
			}
		}
	}

	[HarmonyPatch(typeof(MatchMakerPlayerPreview), "UpdateVisual")]
	internal static class MatchmakerPreviewVisual
	{
		private static void Prefix(MatchMakerPlayerPreview __instance)
		{
			if (PreviewPlayerField?.GetValue(__instance) is RaidPlayer raidPlayer && !string.IsNullOrEmpty(raidPlayer.Id))
			{
				Remember(raidPlayer.PlayerVisualRepresentation, raidPlayer.Id);
				if (PreviewModelViewField?.GetValue(__instance) is PlayerModelView view)
				{
					RememberView(view, raidPlayer.Id);
				}
				DestroyerAppearance.Instance?.NotifyMatchmakerPreview(raidPlayer.Id, raidPlayer.PlayerVisualRepresentation?.Equipment?.Id.ToString());
			}
		}
	}

	[HarmonyPatch(typeof(PlayerBody), "Init", new Type[]
	{
		typeof(BodyCustomization),
		typeof(InventoryEquipment),
		typeof(BindableState<Item>),
		typeof(int),
		typeof(EPlayerSide),
		typeof(string),
		typeof(Dictionary<EquipmentSlot, Transform>),
		typeof(bool)
	})]
	internal static class BodyInitializedFull
	{
		private static bool Prefix(PlayerBody __instance, BodyCustomization __0, InventoryEquipment __1, EPlayerSide __4, Dictionary<EquipmentSlot, Transform> __6, ref Task __result)
		{
			if ((object)__instance == null || __instance == null || __0 == null || __1 == null || !Singleton<CustomizationSolver>.Instantiated || __instance.BodyCustomizationId == null || __instance.PlayerSide == null || __instance.SlotViews == null || __instance.BodySkins == null || __instance.SkeletonRootJoint == null || ((__6 == null || __6.Count == 0) && (__instance.PlayerBones == null || __instance.PlayerBones.Head == null || __instance.PlayerBones.RightShoulder == null)))
			{
				__result = Task.CompletedTask;
				return false;
			}
			try
			{
				DestroyerAppearance.Instance?.ForgetBody(__instance);
			}
			catch
			{
			}
			try
			{
				if (!__0.ContainsKey(EBodyModelPart.Body))
				{
					CustomizationFallback.Sanitize(__0, __4, __0.ContainsKey(EBodyModelPart.Hands), includeVoice: false);
				}
			}
			catch
			{
			}
			return true;
		}

		private static void Postfix(PlayerBody __instance, int layer, string playerProfileID, bool isYourPlayer, bool __runOriginal)
		{
			try
			{
				if (__runOriginal && !(__instance == null))
				{
					bool portrait = string.IsNullOrEmpty(playerProfileID) && layer != LayersMaskController.PlayerLayer && __instance.GetComponentInParent<Player>() == null;
					DestroyerAppearance.Instance?.TrackBody(__instance, playerProfileID, isYourPlayer, portrait);
				}
			}
			catch (Exception ex)
			{
				Plugin.Log?.LogWarning("PlayerBody.Init TrackBody guard: " + ex.Message);
			}
		}

		private static Exception Finalizer(Exception __exception, ref Task __result)
		{
			if (__exception != null)
			{
				Plugin.Log?.LogWarning("Guarded PlayerBody.Init exception: " + __exception.GetType().Name + ": " + __exception.Message);
				if (__result == null)
				{
					__result = Task.CompletedTask;
				}
			}
			return null;
		}
	}

	[HarmonyPatch(typeof(PlayerBody), "Init", new Type[]
	{
		typeof(BodyCustomization),
		typeof(int),
		typeof(EPlayerSide)
	})]
	internal static class BodyInitializedSimple
	{
		private static bool Prefix(PlayerBody __instance, BodyCustomization __0, EPlayerSide __2, ref Task __result)
		{
			if ((object)__instance == null || __instance == null || __0 == null || !Singleton<CustomizationSolver>.Instantiated || __instance.BodyCustomizationId == null || __instance.PlayerSide == null || __instance.SlotViews == null || __instance.BodySkins == null || __instance.SkeletonRootJoint == null)
			{
				__result = Task.CompletedTask;
				return false;
			}
			try
			{
				DestroyerAppearance.Instance?.ForgetBody(__instance);
			}
			catch
			{
			}
			try
			{
				if (!__0.ContainsKey(EBodyModelPart.Body))
				{
					CustomizationFallback.Sanitize(__0, __2, __0.ContainsKey(EBodyModelPart.Hands), includeVoice: false);
				}
			}
			catch
			{
			}
			return true;
		}

		private static void Postfix(PlayerBody __instance, int layer, bool __runOriginal)
		{
			try
			{
				if (__runOriginal && !(__instance == null))
				{
					bool portrait = layer != LayersMaskController.PlayerLayer && __instance.GetComponentInParent<Player>() == null;
					DestroyerAppearance.Instance?.TrackBody(__instance, null, own: false, portrait);
				}
			}
			catch (Exception ex)
			{
				Plugin.Log?.LogWarning("PlayerBody.Init(simple) TrackBody guard: " + ex.Message);
			}
		}

		private static Exception Finalizer(Exception __exception, ref Task __result)
		{
			if (__exception != null)
			{
				Plugin.Log?.LogWarning("Guarded PlayerBody.Init(simple) exception: " + __exception.GetType().Name + ": " + __exception.Message);
				if (__result == null)
				{
					__result = Task.CompletedTask;
				}
			}
			return null;
		}
	}

	[HarmonyPatch(typeof(PlayerBody), "SetSkin")]
	internal static class SkinChanged
	{
		private static void Postfix(PlayerBody __instance)
		{
			try
			{
				DestroyerAppearance.Instance?.RebindBody(__instance);
			}
			catch
			{
			}
		}
	}

	[HarmonyPatch(typeof(PlayerBody), "OnSlotViewChanged")]
	internal static class GearChanged
	{
		private static void Postfix(PlayerBody __instance)
		{
			try
			{
				DestroyerAppearance.Instance?.NotifyWearChanged(__instance);
				DestroyerAppearance.Instance?.RebindBody(__instance);
			}
			catch
			{
			}
		}
	}

	[HarmonyPatch(typeof(PlayerBody), "UpdatePlayerRenders")]
	internal static class BodyRendersUpdated
	{
		private static void Postfix(PlayerBody __instance)
		{
			try
			{
				DestroyerAppearance.Instance?.NotifyWearChanged(__instance);
			}
			catch
			{
			}
		}
	}

	[HarmonyPatch]
	internal static class HoodedDressValidated
	{
		private static IEnumerable<MethodBase> TargetMethods()
		{
			return from m in typeof(PlayerBody).GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
				where m.Name == "ValidateHoodedDress"
				select m;
		}

		private static void Postfix(PlayerBody __instance)
		{
			try
			{
				DestroyerAppearance.Instance?.NotifyWearChanged(__instance);
			}
			catch
			{
			}
		}
	}

	// Restore the outgoing instance before EFT clears the slot and returns the item to its pool.
	[HarmonyPatch(typeof(PlayerBody.SlotView), nameof(PlayerBody.SlotView.DestroyCurrentModel))]
	internal static class SlotViewModelReleasing
	{
		private static void Prefix(PlayerBody.SlotView __instance)
		{
			try
			{
				DestroyerAppearance.Instance?.ReleaseWornGear(__instance);
			}
			catch (Exception ex)
			{
				Plugin.Log?.LogWarning("Wearable release failed: " + ex.GetBaseException().Message);
			}
		}
	}

	[HarmonyPatch(typeof(PlayerBody.SlotView), "CreateAndParent")]
	internal static class SlotViewModelAttached
	{
		private static void Postfix(PlayerBody playerBody)
		{
			try
			{
				DestroyerAppearance.Instance?.NotifyWearChanged(playerBody);
			}
			catch
			{
			}
		}
	}

	[HarmonyPatch(typeof(Dress), "Skin")]
	internal static class DressSkinned
	{
		private static void Postfix(Dress __instance)
		{
			try
			{
				if (__instance != null)
				{
					PlayerBody componentInParent = __instance.GetComponentInParent<PlayerBody>();
					if (componentInParent != null)
					{
						DestroyerAppearance.Instance?.NotifyWearChanged(componentInParent);
					}
				}
			}
			catch
			{
			}
		}
	}

	[HarmonyPatch(typeof(ArmBandView), "SetBodyHandler")]
	internal static class ArmBandBodyChanged
	{
		private static void Postfix(ArmBandView __instance)
		{
			try
			{
				if (__instance != null)
				{
					PlayerBody componentInParent = __instance.GetComponentInParent<PlayerBody>();
					if (componentInParent != null)
					{
						DestroyerAppearance.Instance?.NotifyWearChanged(componentInParent);
					}
				}
			}
			catch
			{
			}
		}
	}

	[HarmonyPatch(typeof(PlayerBody), "Dispose")]
	internal static class BodyDisposed
	{
		private static void Prefix(PlayerBody __instance)
		{
			try
			{
				DestroyerAppearance.Instance?.ForgetBody(__instance);
			}
			catch
			{
			}
		}
	}

	[HarmonyPatch(typeof(PlayerBody), "OnDestroy")]
	internal static class BodyDestroyed
	{
		private static void Prefix(PlayerBody __instance)
		{
			try
			{
				DestroyerAppearance.Instance?.ForgetBody(__instance);
			}
			catch
			{
			}
		}
	}

	[HarmonyPatch(typeof(PlayerBody), "IsVisible")]
	internal static class BodyVisibility
	{
		private static void Postfix(PlayerBody __instance, ref bool __result)
		{
			try
			{
				if (!__result)
				{
					DestroyerAppearance.Instance?.CheckBodyVisible(__instance, ref __result);
				}
			}
			catch
			{
			}
		}
	}

	[HarmonyPatch]
	internal static class CorpseReady
	{
		private static bool Prepare()
		{
			return TargetMethod() != null;
		}

		private static MethodBase TargetMethod()
		{
			return typeof(Corpse).GetMethods(BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Public).FirstOrDefault((MethodInfo m) => m.Name == "Init" && m.GetParameters().Length != 0 && m.GetParameters()[0].ParameterType == typeof(string));
		}

		private static void Postfix(Corpse __instance)
		{
			try
			{
				if (!(__instance == null))
				{
					PlayerBody componentInChildren = __instance.GetComponentInChildren<PlayerBody>(includeInactive: true);
					if (componentInChildren != null)
					{
						DestroyerAppearance.Instance?.ForgetBody(componentInChildren);
						DestroyerAppearance.Instance?.TrackBody(componentInChildren, __instance.PlayerProfileID, own: false, portrait: false, isCorpse: true);
					}
				}
			}
			catch
			{
			}
		}
	}

	[HarmonyPatch(typeof(PlayerModelView), "OnLoadingCompleted")]
	internal static class PreviewReady
	{
		private static void Prefix(PlayerModelView __instance)
		{
			try
			{
				DestroyerAppearance.Instance?.PreviewLoaded(__instance);
			}
			catch
			{
			}
		}
	}

	[HarmonyPatch]
	internal static class PreviewReload
	{
		private static bool Prepare()
		{
			return TargetMethod() != null;
		}

		private static MethodBase TargetMethod()
		{
			return typeof(PlayerModelView).GetMethods().FirstOrDefault((MethodInfo m) => m.Name == "Show" && m.GetParameters().Length != 0 && m.GetParameters()[0].ParameterType == typeof(PlayerVisualRepresentation));
		}

		private static void Prefix(PlayerModelView __instance, PlayerVisualRepresentation __0)
		{
			try
			{
				if (__0?.Equipment != null && visualOwners.TryGetValue(__0.Equipment, out var value) && !string.IsNullOrEmpty(value.ProfileId))
				{
					RememberView(__instance, value.ProfileId);
				}
				if (ViewCancelField?.GetValue(__instance) is CancellationTokenSource)
				{
					try
					{
						__instance.Destroy();
					}
					catch
					{
					}
				}
				if (ViewLoaderField?.GetValue(__instance) is PlayerModelLoader playerModelLoader)
				{
					playerModelLoader.LoadingCompletedEvent -= __instance.OnLoadingCompleted;
					try
					{
						playerModelLoader.Clear();
					}
					catch
					{
					}
					ViewLoaderField.SetValue(__instance, new PlayerModelLoader());
				}
			}
			catch
			{
			}
		}
	}

	[HarmonyPatch(typeof(CameraImage), "InitCamera")]
	internal static class ImageCamera
	{
		private static void Postfix(CameraImage __instance)
		{
			try
			{
				PreviewResources.Register(__instance);
			}
			catch
			{
			}
		}
	}

	[HarmonyPatch(typeof(CameraImage), "RecreateTexture")]
	internal static class ImageTexture
	{
		private static void Postfix(CameraImage __instance)
		{
			try
			{
				PreviewResources.Register(__instance);
			}
			catch
			{
			}
		}
	}

	[HarmonyPatch(typeof(CameraImage), "CleanUp")]
	internal static class ImageClosed
	{
		private static void Prefix(CameraImage __instance)
		{
			try
			{
				if (__instance != null)
				{
					DestroyerAppearance.Instance?.ReleasePreview(__instance.targetCamera);
					PreviewResources.Unregister(__instance);
				}
			}
			catch
			{
			}
		}
	}

	[HarmonyPatch(typeof(PlayerProfilePreview), "Show")]
	internal static class ProfileCamera
	{
		private static void Prefix(PlayerProfilePreview __instance)
		{
			try
			{
				if ((UnityEngine.Object)(object)__instance != null)
				{
					PreviewResources.RegisterCamera(__instance._camera);
				}
			}
			catch
			{
			}
		}
	}

	[HarmonyPatch(typeof(CameraViewporter), "Update")]
	internal static class ViewportCamera
	{
		private static void Postfix(CameraViewporter __instance)
		{
			try
			{
				if (__instance != null && __instance._weaponPreview != null)
				{
					PreviewResources.RegisterCamera(__instance.TargetCamera);
				}
			}
			catch
			{
			}
		}
	}

	[HarmonyPatch(typeof(CameraViewporter), "OnDisable")]
	internal static class ViewportClosed
	{
		private static void Prefix(CameraViewporter __instance)
		{
			try
			{
				if (!(__instance == null) && !(__instance._weaponPreview == null))
				{
					Camera targetCamera = __instance.TargetCamera;
					DestroyerAppearance.Instance?.ReleasePreview(targetCamera);
					PreviewResources.UnregisterCamera(targetCamera);
				}
			}
			catch
			{
			}
		}
	}

	[HarmonyPatch(typeof(OfflinePlayerCulling), "ApplyVisibleState")]
	internal static class OfflineCullingMaskGuard
	{
		private static FieldInfo PlayerField => EftReflectionBindings.OfflineCullingPlayerField;

		private static void Postfix(OfflinePlayerCulling __instance)
		{
			try
			{
				if (__instance != null && !(DestroyerAppearance.Instance == null))
				{
					Player player = PlayerField?.GetValue(__instance) as Player;
					if (player?.PlayerBody != null)
					{
						DestroyerAppearance.Instance.EnforceBodyMaskImmediate(player.PlayerBody);
					}
				}
			}
			catch
			{
			}
		}
	}

	[HarmonyPatch]
	internal static class FikaCorpseCullingMaskGuard
	{
		private static Type targetType;

		private static FieldInfo obsPlayerField;

		private static FieldInfo obsCorpseField;

		private static bool Prepare()
		{
			targetType = AccessTools.TypeByName("Fika.Core.Main.ObservedClasses.ObservedCorpseCulling");
			if (targetType == null)
			{
				return false;
			}
			obsPlayerField = AccessTools.Field(targetType, "_observedPlayer");
			obsCorpseField = AccessTools.Field(targetType, "_observedCorpse");
			return TargetMethod() != null;
		}

		private static MethodBase TargetMethod()
		{
			if (!(targetType != null))
			{
				return null;
			}
			return AccessTools.Method(targetType, "ChangeRendererState");
		}

		private static void Postfix(object __instance)
		{
			try
			{
				if (__instance == null || DestroyerAppearance.Instance == null)
				{
					return;
				}
				if (obsPlayerField?.GetValue(__instance) is Player player && player.PlayerBody != null)
				{
					DestroyerAppearance.Instance.EnforceBodyMaskImmediate(player.PlayerBody);
				}
				else if (obsCorpseField?.GetValue(__instance) is Corpse corpse && corpse != null)
				{
					PlayerBody componentInChildren = corpse.GetComponentInChildren<PlayerBody>(includeInactive: true);
					if (componentInChildren != null)
					{
						DestroyerAppearance.Instance.EnforceBodyMaskImmediate(componentInChildren);
					}
				}
			}
			catch
			{
			}
		}
	}

	[HarmonyPatch(typeof(TacticalComboVisualController), "UpdateBeams")]
	internal static class TacticalLightToggleHook
	{
		private static void Postfix(TacticalComboVisualController __instance)
		{
			try
			{
				if (__instance != null)
				{
					EftSceneBridge.RegisterDynamicLightsUnder(__instance);
				}
			}
			catch
			{
			}
		}
	}

	private static ConditionalWeakTable<InventoryEquipment, VisualIdentity> visualOwners = new ConditionalWeakTable<InventoryEquipment, VisualIdentity>();

	private static ConditionalWeakTable<PlayerModelView, VisualIdentity> previewOwners = new ConditionalWeakTable<PlayerModelView, VisualIdentity>();

	private static readonly Dictionary<string, WildSpawnType> knownRoles = new Dictionary<string, WildSpawnType>(StringComparer.Ordinal);

	private static FieldInfo ViewLoaderField => EftReflectionBindings.ViewLoaderField;

	private static FieldInfo ViewCancelField => EftReflectionBindings.ViewCancelField;

	private static FieldInfo PreviewPlayerField => EftReflectionBindings.PreviewPlayerField;

	private static FieldInfo PreviewModelViewField => EftReflectionBindings.PreviewModelViewField;

	internal static string VisualOwner(PlayerBody body)
	{
		if (!(body != null) || body.Equipment == null || !visualOwners.TryGetValue(body.Equipment, out var value))
		{
			return null;
		}
		return value.ProfileId;
	}

	internal static WildSpawnType? KnownRole(string profileId)
	{
		if (string.IsNullOrEmpty(profileId) || !knownRoles.TryGetValue(profileId, out var value))
		{
			return null;
		}
		return value;
	}

	internal static void RememberRoleId(string profileId, WildSpawnType role)
	{
		if (!string.IsNullOrEmpty(profileId) && (role != WildSpawnType.assault || !knownRoles.ContainsKey(profileId)))
		{
			knownRoles[profileId] = role;
		}
	}

	internal static void RememberProfileRole(Profile profile)
	{
		if (profile?.Info?.Settings != null && !string.IsNullOrEmpty(profile.Id))
		{
			RememberRoleId(profile.Id, profile.Info.Settings.Role);
		}
	}

	internal static void Reset()
	{
		visualOwners = new ConditionalWeakTable<InventoryEquipment, VisualIdentity>();
		previewOwners = new ConditionalWeakTable<PlayerModelView, VisualIdentity>();
		knownRoles.Clear();
		DefaultPortraitFraming.Reset();
		CustomizationFallback.Reset();
	}

	private static void Remember(PlayerVisualRepresentation visual, string profileId)
	{
		if (visual?.Equipment != null && !string.IsNullOrEmpty(profileId))
		{
			visualOwners.GetOrCreateValue(visual.Equipment).ProfileId = profileId;
		}
	}

	private static void RememberView(PlayerModelView view, string profileId)
	{
		if ((UnityEngine.Object)(object)view != null && !string.IsNullOrEmpty(profileId))
		{
			previewOwners.GetOrCreateValue(view).ProfileId = profileId;
		}
	}

	internal static string MatchmakerPreviewOwner(PlayerModelView view)
	{
		if ((UnityEngine.Object)(object)view == null)
		{
			return null;
		}
		if (previewOwners.TryGetValue(view, out var value) && !string.IsNullOrEmpty(value.ProfileId))
		{
			return value.ProfileId;
		}
		MatchMakerPlayerPreview componentInParent = ((Component)(object)view).GetComponentInParent<MatchMakerPlayerPreview>(includeInactive: true);
		if ((UnityEngine.Object)(object)componentInParent != null && PreviewPlayerField?.GetValue(componentInParent) is RaidPlayer raidPlayer && !string.IsNullOrEmpty(raidPlayer.Id))
		{
			Remember(raidPlayer.PlayerVisualRepresentation, raidPlayer.Id);
			RememberView(view, raidPlayer.Id);
			return raidPlayer.Id;
		}
		return null;
	}

	internal static void Install(Harmony h)
	{
		Type[] nestedTypes = typeof(AppearanceLifecycle).GetNestedTypes(BindingFlags.NonPublic);
		foreach (Type type in nestedTypes)
		{
			try
			{
				h.CreateClassProcessor(type).Patch();
			}
			catch (Exception ex)
			{
				Plugin.Log?.LogWarning("Optional lifecycle hook skipped (" + type.Name + "): " + ex.GetBaseException().Message);
			}
		}
		CameraImage[] array = UnityEngine.Object.FindObjectsByType<CameraImage>(FindObjectsSortMode.None);
		for (int i = 0; i < array.Length; i++)
		{
			PreviewResources.Register(array[i]);
		}
	}
}
