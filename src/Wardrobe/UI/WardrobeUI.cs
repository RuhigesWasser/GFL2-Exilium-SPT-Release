using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using EFT;
using EFT.UI;
using Gfl2.Destroyer.Rendering;
using HarmonyLib;
using Newtonsoft.Json;
using SPT.Common.Http;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Gfl2.Destroyer;

internal sealed class WardrobeUI : IDisposable
{
	[Serializable]
	private sealed class EnemyPreviewRequestPayload
	{
		public int protocol = 1;

		public string roleKey = "";
	}

	[Serializable]
	private sealed class EnemyPreviewResponsePayload
	{
		public int protocol;

		public string roleKey;

		public string resolvedRole;

		public string profileJson;

		public string error;
	}

	[HarmonyPatch(typeof(InventoryScreen), "Show", new Type[] { typeof(InventoryScreen.InventoryScreenController) })]
	private static class CharacterScreenOpening
	{
		[HarmonyPriority(0)]
		[HarmonyAfter(new string[] { "com.hysocs.operatortraits" })]
		private static void Prefix(InventoryScreen __instance, InventoryScreen.InventoryScreenController __0)
		{
			try
			{
				current?.Register(__instance, __0);
			}
			catch (Exception ex)
			{
				current?.Detach();
				if (__0.LastSelectedTab == (EInventoryTab)4675378)
				{
					__0.LastSelectedTab = EInventoryTab.Gear;
				}
				Plugin.Log.LogError("Cannot attach refitting room to character navigation: " + ex);
			}
		}
	}

	[HarmonyPatch(typeof(InventoryScreen), "Close")]
	private static class CharacterScreenClosing
	{
		private static void Prefix(InventoryScreen __instance)
		{
			try
			{
				WardrobeUI current = WardrobeUI.current;
				if (current != null && (UnityEngine.Object)(object)current.screen == (UnityEngine.Object)(object)__instance)
				{
					current.OnInventoryScreenClosing();
				}
			}
			catch (Exception ex)
			{
				Plugin.Log?.LogWarning("[GFL2-Wardrobe] CharacterScreenClosing warning: " + ex.Message);
			}
		}
	}

	[HarmonyPatch(typeof(InventoryScreen), "TranslateCommand", new Type[] { typeof(EFT.InputSystem.ECommand) })]
	private static class DollSearchInput
	{
		[HarmonyPrefix]
		private static bool Prefix(InventoryScreen __instance, ref EFT.InputSystem.InputNode.ETranslateResult __result)
		{
			if (current == null || !ReferenceEquals(__instance, current.screen) || !current.IsOpen ||
				!current.page.IsDollSearchTyping) return true;
			__result = EFT.InputSystem.InputNode.ETranslateResult.BlockAll;
			return false;
		}
	}

	[HarmonyPatch(typeof(TabGroup), "SelectionChangedHandler")]
	private static class TabGroupSelectionGuard
	{
		private static bool Prefix(TabGroup __instance, Tab __0, bool __1)
		{
			try
			{
				WardrobeUI current = WardrobeUI.current;
				if (current == null || !current.IsActiveGroup(__instance))
				{
					return true;
				}
				if (current.awaitingInitialTabShow)
				{
					if (__0 == current.tab && __1 && current.tabAvailable)
					{
						current.deferredInitialRefitTab = true;
						return false;
					}
					if (__1 && __0 != null)
					{
						current.deferredInitialRefitTab = false;
					}
				}
				else if (__0 == current.tab && __1 && !current.tabAvailable)
				{
					return false;
				}
			}
			catch (Exception ex)
			{
				Plugin.Log?.LogWarning("[GFL2-Wardrobe] TabGroupSelectionGuard warning: " + ex.Message);
			}
			return true;
		}
	}

	[HarmonyPatch(typeof(TabGroup), "Show")]
	private static class TabGroupShowGuard
	{
		private static void Prefix(TabGroup __instance, ref Tab __0, bool __1)
		{
			try
			{
				WardrobeUI current = WardrobeUI.current;
				if (current == null || !current.IsActiveGroup(__instance))
				{
					return;
				}
				current.awaitingInitialTabShow = false;
				if (current.deferredInitialRefitTab)
				{
					current.deferredInitialRefitTab = false;
					if (current.tabAvailable && current.tab != null)
					{
						__0 = current.tab;
					}
				}
			}
			catch (Exception ex)
			{
				Plugin.Log?.LogWarning("[GFL2-Wardrobe] TabGroupShowGuard warning: " + ex.Message);
			}
		}
	}

	[HarmonyPatch(typeof(TabGroup), "SelectTab")]
	private static class TabGroupSelectTabGuard
	{
		private static void Prefix(TabGroup __instance, Tab __0, bool __1)
		{
			try
			{
				WardrobeUI current = WardrobeUI.current;
				if (current == null || !current.IsActiveGroup(__instance))
				{
					return;
				}
				current.awaitingInitialTabShow = false;
				if (__0 != current.tab)
				{
					bool flag = current.overallTab != null && __0 == current.overallTab;
					if (current.mounted || current.IsOpen || (current.controller != null && current.controller.IsShowing) || IsTabSelected(current.tab))
					{
						current.ForceCleanExit(!flag);
					}
					else if (!flag && (UnityEngine.Object)(object)current.screen != null && (UnityEngine.Object)(object)current.screen._overallScreen != null && ((Component)(object)current.screen._overallScreen).gameObject.activeSelf)
					{
						current.screen._overallScreen.Close();
					}
					return;
				}
				if (__instance._tabs != null)
				{
					for (int i = 0; i < __instance._tabs.Length; i++)
					{
						Tab tab = __instance._tabs[i];
						if (tab != null && tab != current.tab && IsTabSelected(tab))
						{
							try
							{
								tab.UpdateVisual(selected: false);
							}
							catch
							{
							}
						}
					}
				}
				if ((UnityEngine.Object)(object)current.screen != null && (UnityEngine.Object)(object)current.screen._itemsPanel != null && ((Component)(object)current.screen._itemsPanel).gameObject.activeSelf)
				{
					current.screen._itemsPanel.Close();
				}
			}
			catch (Exception ex)
			{
				Plugin.Log?.LogWarning("[GFL2-Wardrobe] TabGroupSelectTabGuard warning: " + ex.Message);
			}
		}
	}

	[HarmonyPatch(typeof(OverallScreen), "Show")]
	private static class OverallScreenShowGuard
	{
		private static void Prefix(OverallScreen __instance)
		{
			try
			{
				WardrobeUI current = WardrobeUI.current;
				if (current != null && !((UnityEngine.Object)(object)current.screen == null) && !((UnityEngine.Object)(object)current.screen._overallScreen != (UnityEngine.Object)(object)__instance) && !current.inNativeShow && (current.mounted || current.IsOpen || (current.controller != null && current.controller.IsShowing) || IsTabSelected(current.tab)))
				{
					current.ForceCleanExit(closeOverall: false);
				}
			}
			catch (Exception ex)
			{
				Plugin.Log?.LogWarning("[GFL2-Wardrobe] OverallScreenShowGuard warning: " + ex.Message);
			}
		}
	}

	private sealed class RefitTabHoverPolish : MonoBehaviour, IPointerEnterHandler, IEventSystemHandler, IPointerExitHandler
	{
		internal Image NormalIcon;

		internal TMP_Text NormalCaption;

		internal Image FallbackBg;

		internal Sprite IdleSprite;

		internal Sprite HoverSprite;

		internal Color IdleIconColor;

		internal Color HoverIconColor;

		internal Color IdleTextColor;

		internal Color HoverTextColor;

		public void OnPointerEnter(PointerEventData eventData)
		{
			SetHovered(hovered: true);
		}

		public void OnPointerExit(PointerEventData eventData)
		{
			SetHovered(hovered: false);
		}

		private void OnDisable()
		{
			SetHovered(hovered: false);
		}

		private void SetHovered(bool hovered)
		{
			if (NormalIcon != null)
			{
				NormalIcon.color = (hovered ? HoverIconColor : IdleIconColor);
			}
			if (NormalCaption != null)
			{
				NormalCaption.color = (hovered ? HoverTextColor : IdleTextColor);
			}
			if (FallbackBg != null && IdleSprite != null && HoverSprite != null)
			{
				FallbackBg.sprite = (hovered ? HoverSprite : IdleSprite);
			}
		}
	}

	private sealed class NativePage : ITabController
	{
		private readonly WardrobeUI owner;

		private Tab originalTab;

		private ITabController showing;

		internal bool IsShowing => showing != null;

		internal NativePage(WardrobeUI owner, Tab originalTab)
		{
			this.owner = owner;
			this.originalTab = originalTab;
		}

		internal void SetOriginalTab(Tab nextOriginalTab)
		{
			if (nextOriginalTab != null)
			{
				originalTab = nextOriginalTab;
			}
		}

		internal void ForceReset()
		{
			showing = null;
		}

		public void Show()
		{
			ITabController tabController = ((originalTab != null) ? (NativeController.GetValue(originalTab) as ITabController) : null);
			if (tabController == null)
			{
				Plugin.Log?.LogWarning("[GFL2-Wardrobe] OverallTabController is not initialized yet; skipping premature refit show.");
				owner.ForceCleanExit(closeOverall: false);
			}
			else
			{
				if (showing != null && owner.IsOpen && (UnityEngine.Object)(object)owner.screen != null && (UnityEngine.Object)(object)owner.screen._overallScreen != null && ((Component)(object)owner.screen._overallScreen).gameObject.activeSelf)
				{
					return;
				}
				showing = tabController;
				bool flag = false;
				owner.inNativeShow = true;
				try
				{
					tabController.Show();
					flag = true;
					owner.Mount();
				}
				catch (Exception ex)
				{
					showing = null;
					try
					{
						owner.Unmount();
					}
					catch
					{
					}
					if (flag)
					{
						try
						{
							tabController.TryHide();
						}
						catch
						{
						}
					}
					try
					{
						owner.tab?.UpdateVisual(selected: false);
					}
					catch
					{
					}
					Plugin.Log.LogError("Opening refitting room page: " + ex);
				}
				finally
				{
					owner.inNativeShow = false;
				}
			}
		}

		public Task<bool> TryHide()
		{
			ITabController tabController = showing;
			showing = null;
			try
			{
				if (owner.IsOpen)
				{
					ElmoV5SfxEngine.Play(ElmoSfx.HangarClose, 0.68f);
				}
			}
			catch
			{
			}
			try
			{
				owner.Unmount();
			}
			catch (Exception ex)
			{
				Plugin.Log?.LogWarning("[GFL2-Wardrobe] Error unmounting refitting room: " + ex.Message);
			}
			try
			{
				if (tabController != null)
				{
					return tabController.TryHide();
				}
				if ((UnityEngine.Object)(object)owner.screen != null && (UnityEngine.Object)(object)owner.screen._overallScreen != null && ((Component)(object)owner.screen._overallScreen).gameObject.activeSelf)
				{
					owner.screen._overallScreen.Close();
				}
			}
			catch (Exception ex2)
			{
				Plugin.Log?.LogWarning("[GFL2-Wardrobe] Error closing OverallScreen in TryHide: " + ex2.Message);
			}
			return Task.FromResult(result: true);
		}
	}

	private sealed class Visibility
	{
		private readonly CanvasGroup group;

		private readonly bool interactable;

		private readonly bool blocks;

		private readonly float alpha;

		internal Visibility(GameObject target, HashSet<CanvasGroup> addedGroups)
		{
			group = target.GetComponent<CanvasGroup>();
			if (group == null)
			{
				group = target.AddComponent<CanvasGroup>();
				addedGroups.Add(group);
			}
			alpha = group.alpha;
			interactable = group.interactable;
			blocks = group.blocksRaycasts;
			group.alpha = 0f;
			group.interactable = false;
			group.blocksRaycasts = false;
		}

		internal void SetVisible(bool show)
		{
			if (!(group == null))
			{
				group.alpha = (show ? 1f : 0f);
				group.interactable = show;
				group.blocksRaycasts = show;
			}
		}

		internal void Restore()
		{
			if (!(group == null))
			{
				group.alpha = alpha;
				group.interactable = interactable;
				group.blocksRaycasts = blocks;
			}
		}
	}

	internal const EInventoryTab TabId = (EInventoryTab)4675378;

	private static WardrobeUI current;

	private static int pendingOpenMode;

	private static float pendingOpenUntil;

	private readonly DestroyerAppearance plugin;

	private InventoryScreen screen;

	private Tab tab;

	private Tab overallTab;

	private GameObject slot;

	private TabSizeController tabSizing;

	private TabElement tabElement;

	private Action releaseSize;

	private IReadOnlyDictionary<EInventoryTab, Tab> previous;

	private IReadOnlyDictionary<EInventoryTab, Tab> registered;

	private NativePage controller;

	private RectTransform host;

	private RectTransform contentFrame;

	private RectTransform previewFrame;

	private RectTransform[] regions;

	private readonly Vector3[] corners = new Vector3[4];

	private readonly List<Visibility> hidden = new List<Visibility>();

	private readonly HashSet<CanvasGroup> addedGroups = new HashSet<CanvasGroup>();

	private WardrobePage page;

	private bool mounted;

	private bool tabAvailable;

	private bool awaitingInitialTabShow;

	private float awaitingInitialTabSince;

	private bool deferredInitialRefitTab;

	private bool inNativeShow;

	private int lastPosScreenW = -1;

	private int lastPosScreenH = -1;

	private Vector2 lastPosContentSize;

	private static readonly FieldInfo OverallPmcProfileField = AccessTools.Field(typeof(OverallScreen), "_pmcProfile");

	private Texture2D customTabIconTex;

	private Sprite customTabIconSprite;

	private Texture2D metallicNormalTex;

	private Texture2D metallicHoverTex;

	private Texture2D metallicSelectedTex;

	private Sprite metallicNormalSprite;

	private Sprite metallicHoverSprite;

	private Sprite metallicSelectedSprite;

	private readonly Dictionary<string, Profile> cachedVanillaEnemyProfiles = new Dictionary<string, Profile>(StringComparer.OrdinalIgnoreCase);

	private readonly ConcurrentQueue<Action> pendingStageActions = new ConcurrentQueue<Action>();

	private int mainThreadId;

	private int previewRequestVersion;

	private bool showingCustomPreviewProfile;

	private bool pendingRestoreOnNextMount;

	private string activeCustomPreviewRole;

	private static FieldInfo NativeController => EftReflectionBindings.TabControllerField;

	private static FieldInfo NativeNormalSprite => EftReflectionBindings.TabNormalSpriteField;

	private static FieldInfo NativeGroup => EftReflectionBindings.InventoryTabsField;

	private static FieldInfo SizedTabs => EftReflectionBindings.SizedTabsField;

	private static FieldInfo TabSelectedField => EftReflectionBindings.TabSelectedField;

	private static FieldInfo TabUiSelectedField => EftReflectionBindings.TabUiSelectedField;

	internal static WardrobeUI Current => current;

	internal Profile CurrentPmcProfile
	{
		get
		{
			if (!((UnityEngine.Object)(object)screen != null) || !((UnityEngine.Object)(object)screen._overallScreen != null) || !(OverallPmcProfileField != null))
			{
				return null;
			}
			return OverallPmcProfileField.GetValue(screen._overallScreen) as Profile;
		}
	}

	internal bool IsOpen
	{
		get
		{
			if (page != null && host != null)
			{
				return host.gameObject.activeInHierarchy;
			}
			return false;
		}
	}

	internal bool IsEscortRefitBody(PlayerBody body)
	{
		if (IsOpen && page.IsEscortPreview)
		{
			return IsLeftPortrait(body);
		}
		return false;
	}

	internal bool IsCommanderRefitBody(PlayerBody body)
	{
		if (IsOpen && page.IsCommanderPreview && !showingCustomPreviewProfile)
		{
			return IsLeftPortrait(body);
		}
		return false;
	}

	private bool IsLeftPortrait(PlayerBody body)
	{
		if (body == null || (UnityEngine.Object)(object)screen == null || (UnityEngine.Object)(object)screen._overallScreen == null)
		{
			return false;
		}
		InventoryPlayerModelWithStatsWindow playerModelWithStatsWindow = screen._overallScreen.PlayerModelWithStatsWindow;
		if ((UnityEngine.Object)(object)playerModelWithStatsWindow != null && (UnityEngine.Object)(object)playerModelWithStatsWindow._playerModelView != null)
		{
			return playerModelWithStatsWindow._playerModelView.PlayerBody == body;
		}
		return false;
	}

	internal static void RequestOpenOnNextInventoryShow()
	{
		pendingOpenMode = 1;
		pendingOpenUntil = Time.realtimeSinceStartup + 5f;
	}

	internal static void RequestGearOnNextInventoryShow()
	{
		pendingOpenMode = 2;
		pendingOpenUntil = Time.realtimeSinceStartup + 5f;
	}

	private static int ConsumePendingOpenMode()
	{
		int result = ((pendingOpenMode != 0 && Time.realtimeSinceStartup <= pendingOpenUntil) ? pendingOpenMode : 0);
		pendingOpenMode = 0;
		pendingOpenUntil = 0f;
		return result;
	}

	internal static bool IsBlockingInput()
	{
		if (current == null)
		{
			return false;
		}
		if (current.IsOpen)
		{
			return true;
		}
		if ((UnityEngine.Object)(object)current.screen != null)
		{
			return ((Behaviour)(object)current.screen).isActiveAndEnabled;
		}
		return false;
	}

	internal WardrobeUI(DestroyerAppearance owner, Harmony harmony)
	{
		plugin = owner;
		current = this;
		harmony.CreateClassProcessor(typeof(CharacterScreenOpening)).Patch();
		harmony.CreateClassProcessor(typeof(CharacterScreenClosing)).Patch();
		harmony.CreateClassProcessor(typeof(DollSearchInput)).Patch();
		harmony.CreateClassProcessor(typeof(TabGroupSelectionGuard)).Patch();
		harmony.CreateClassProcessor(typeof(TabGroupShowGuard)).Patch();
		harmony.CreateClassProcessor(typeof(TabGroupSelectTabGuard)).Patch();
		harmony.CreateClassProcessor(typeof(OverallScreenShowGuard)).Patch();
	}

	private bool IsActiveGroup(TabGroup group)
	{
		if (group == null || (UnityEngine.Object)(object)screen == null)
		{
			return false;
		}
		return NativeGroup?.GetValue(screen) as TabGroup == group;
	}

	private static bool IsTabSelected(Tab targetTab)
	{
		if (targetTab == null)
		{
			return false;
		}
		bool flag = default(bool);
		int num;
		if (TabSelectedField != null)
		{
			object value = TabSelectedField.GetValue(targetTab);
			if (value is bool)
			{
				flag = (bool)value;
				num = 1;
			}
			else
			{
				num = 0;
			}
		}
		else
		{
			num = 0;
		}
		int num2 = num & (flag ? 1 : 0);
		bool flag2 = default(bool);
		int num3;
		if (TabUiSelectedField != null)
		{
			object value = TabUiSelectedField.GetValue(targetTab);
			if (value is bool)
			{
				flag2 = (bool)value;
				num3 = 1;
			}
			else
			{
				num3 = 0;
			}
		}
		else
		{
			num3 = 0;
		}
		bool flag3 = (byte)((uint)num3 & (flag2 ? 1u : 0u)) != 0;
		return (byte)((uint)num2 | (flag3 ? 1u : 0u)) != 0;
	}

	private void ForceCleanExit(bool closeOverall)
	{
		controller?.ForceReset();
		try
		{
			Unmount();
		}
		catch (Exception ex)
		{
			Plugin.Log?.LogWarning("[GFL2-Wardrobe] ForceCleanExit Unmount warning: " + ex.Message);
		}
		if (tab != null)
		{
			try
			{
				tab.UpdateVisual(selected: false);
			}
			catch
			{
			}
		}
		if (closeOverall && (UnityEngine.Object)(object)screen != null && (UnityEngine.Object)(object)screen._overallScreen != null && ((Component)(object)screen._overallScreen).gameObject.activeSelf)
		{
			try
			{
				screen._overallScreen.Close();
			}
			catch (Exception ex2)
			{
				Plugin.Log?.LogWarning("[GFL2-Wardrobe] ForceCleanExit OverallScreen.Close warning: " + ex2.Message);
			}
		}
	}

	private void OnInventoryScreenClosing()
	{
		awaitingInitialTabShow = false;
		deferredInitialRefitTab = false;
		ForceCleanExit(closeOverall: true);
	}

	private Sprite GetOrLoadRefitTabSprite()
	{
		if (customTabIconSprite != null)
		{
			return customTabIconSprite;
		}
		try
		{
			string path = Path.Combine(plugin.Catalog.Root, "WardrobeUI", "Theme");
			string path2 = Path.Combine(path, "tab_refit.png");
			if (!File.Exists(path2))
			{
				path2 = Path.Combine(path, "tab_refit_alt.png");
			}
			if (!File.Exists(path2))
			{
				path2 = Path.Combine(path, "icon_skin.png");
			}
			if (!File.Exists(path2))
			{
				return null;
			}
			Texture2D texture2D = new Texture2D(2, 2, TextureFormat.RGBA32, mipChain: false);
			if (!texture2D.LoadImage(File.ReadAllBytes(path2), markNonReadable: true))
			{
				UnityEngine.Object.Destroy(texture2D);
				return null;
			}
			texture2D.wrapMode = TextureWrapMode.Clamp;
			texture2D.filterMode = FilterMode.Bilinear;
			customTabIconTex = texture2D;
			customTabIconSprite = Sprite.Create(texture2D, new Rect(0f, 0f, texture2D.width, texture2D.height), new Vector2(0.5f, 0.5f), 100f);
			return customTabIconSprite;
		}
		catch
		{
			return null;
		}
	}

	private Sprite TryLoadThemeTabSprite(string fileName, out Texture2D loadedTex)
	{
		loadedTex = null;
		try
		{
			string path = Path.Combine(plugin.Catalog.Root, "WardrobeUI", "Theme", fileName);
			if (!File.Exists(path))
			{
				return null;
			}
			Texture2D texture2D = new Texture2D(2, 2, TextureFormat.RGBA32, mipChain: false);
			if (!texture2D.LoadImage(File.ReadAllBytes(path), markNonReadable: true))
			{
				UnityEngine.Object.Destroy(texture2D);
				return null;
			}
			texture2D.name = "GFL2_" + Path.GetFileNameWithoutExtension(fileName);
			texture2D.wrapMode = TextureWrapMode.Clamp;
			texture2D.filterMode = FilterMode.Bilinear;
			loadedTex = texture2D;
			return Sprite.Create(texture2D, new Rect(0f, 0f, texture2D.width, texture2D.height), new Vector2(0.5f, 0.5f), 200f, 0u, SpriteMeshType.FullRect, new Vector4(32f, 0f, 108f, 0f));
		}
		catch
		{
			if (loadedTex != null)
			{
				UnityEngine.Object.Destroy(loadedTex);
				loadedTex = null;
			}
			return null;
		}
	}

	private static Image ApplyStateTabBackground(GameObject stateContainer, Sprite tabSprite, Image iconImg)
	{
		if (stateContainer == null || tabSprite == null)
		{
			return null;
		}
		Transform transform = stateContainer.transform.Find("FillingMask");
		if (transform != null)
		{
			transform.gameObject.SetActive(value: false);
		}
		Transform transform2 = stateContainer.transform.Find("Outline");
		Image image = ((transform2 != null) ? transform2.GetComponent<Image>() : FindTabBackgroundImage(stateContainer, iconImg));
		if (image != null)
		{
			image.sprite = tabSprite;
			image.type = Image.Type.Sliced;
			image.pixelsPerUnitMultiplier = 1f;
			image.color = Color.white;
			image.enabled = true;
		}
		return image;
	}

	private static Image FindTabBackgroundImage(GameObject stateRoot, Image iconImg)
	{
		if (stateRoot == null)
		{
			return null;
		}
		Image component = stateRoot.GetComponent<Image>();
		if (component != null && component != iconImg && component.sprite != null)
		{
			return component;
		}
		Image[] componentsInChildren = stateRoot.GetComponentsInChildren<Image>(includeInactive: true);
		Image image = null;
		foreach (Image image2 in componentsInChildren)
		{
			if (!(image2 == null) && !(image2 == iconImg) && (image2.name == null || image2.name.IndexOf("Icon", StringComparison.OrdinalIgnoreCase) < 0))
			{
				if (image2.sprite != null)
				{
					return image2;
				}
				if (image == null)
				{
					image = image2;
				}
			}
		}
		return image;
	}

	private static bool TryExtractNativeSpriteAlpha(Sprite src, out float[] alpha, out int sw, out int sh)
	{
		alpha = null;
		sw = (sh = 0);
		if (src == null || src.texture == null)
		{
			return false;
		}
		Texture2D texture = src.texture;
		Rect rect = src.rect;
		sw = Mathf.RoundToInt(rect.width);
		sh = Mathf.RoundToInt(rect.height);
		if (sw < 8 || sh < 8 || sw > 1024 || sh > 512)
		{
			return false;
		}
		RenderTexture active = RenderTexture.active;
		RenderTexture renderTexture = null;
		Texture2D texture2D = null;
		try
		{
			renderTexture = RenderTexture.GetTemporary(texture.width, texture.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Default);
			Graphics.Blit(texture, renderTexture);
			RenderTexture.active = renderTexture;
			texture2D = new Texture2D(sw, sh, TextureFormat.RGBA32, mipChain: false);
			float value = (float)texture.height - (rect.y + rect.height);
			texture2D.ReadPixels(new Rect(rect.x, Mathf.Clamp(value, 0f, texture.height - sh), sw, sh), 0, 0, recalculateMipMaps: false);
			texture2D.Apply(updateMipmaps: false, makeNoLongerReadable: false);
			Color32[] pixels = texture2D.GetPixels32();
			alpha = new float[sw * sh];
			int num = 0;
			for (int i = 0; i < pixels.Length; i++)
			{
				float num2 = (float)(int)pixels[i].a / 255f;
				alpha[i] = num2;
				if (num2 > 0.25f)
				{
					num++;
				}
			}
			if ((float)num / (float)(sw * sh) < 0.15f)
			{
				alpha = null;
				return false;
			}
			float num3 = 0f;
			float num4 = 0f;
			int num5 = 0;
			int num6 = 0;
			for (int j = 0; j < sh; j++)
			{
				int num7 = -1;
				int num8 = j * sw;
				for (int num9 = sw - 1; num9 >= 0; num9--)
				{
					if (alpha[num8 + num9] > 0.35f)
					{
						num7 = num9;
						break;
					}
				}
				if (num7 >= 0)
				{
					if (j >= sh * 2 / 3)
					{
						num3 += (float)num7;
						num5++;
					}
					else if (j <= sh / 3)
					{
						num4 += (float)num7;
						num6++;
					}
				}
			}
			if (num5 > 0 && num6 > 0 && num3 / (float)num5 > num4 / (float)num6 + 1f)
			{
				float[] array = new float[sw * sh];
				for (int k = 0; k < sh; k++)
				{
					Array.Copy(alpha, k * sw, array, (sh - 1 - k) * sw, sw);
				}
				alpha = array;
			}
			return true;
		}
		catch
		{
			alpha = null;
			return false;
		}
		finally
		{
			RenderTexture.active = active;
			if (renderTexture != null)
			{
				RenderTexture.ReleaseTemporary(renderTexture);
			}
			if (texture2D != null)
			{
				UnityEngine.Object.Destroy(texture2D);
			}
		}
	}

	private static float SampleAlphaBilinear(float[] src, int sw, int sh, float u, float v)
	{
		float num = Mathf.Clamp(u * (float)sw - 0.5f, 0f, (float)sw - 1f);
		float num2 = Mathf.Clamp(v * (float)sh - 0.5f, 0f, (float)sh - 1f);
		int num3 = Mathf.FloorToInt(num);
		int num4 = Mathf.FloorToInt(num2);
		int num5 = Mathf.Min(num3 + 1, sw - 1);
		int num6 = Mathf.Min(num4 + 1, sh - 1);
		float t = num - (float)num3;
		float t2 = num2 - (float)num4;
		float a = src[num4 * sw + num3];
		float b = src[num4 * sw + num5];
		float a2 = src[num6 * sw + num3];
		return Mathf.Lerp(b: Mathf.Lerp(a2, src[num6 * sw + num5], t), a: Mathf.Lerp(a, b, t), t: t2);
	}

	private static float Smooth01(float e0, float e1, float x)
	{
		float num = Mathf.Clamp01((x - e0) / Mathf.Max(0.0001f, e1 - e0));
		return num * num * (3f - 2f * num);
	}

	private static float HashRow(int y, int seed)
	{
		int num = y * 374761393 + seed * 668265263;
		int num2 = (num ^ (num >>> 13)) * 1274126177;
		return (float)(uint)((num2 ^ (num2 >>> 16)) & 0xFFFF) / 65535f;
	}

	private static float Hash2D(int x, int y, int seed)
	{
		int num = x * 374761393 + y * 668265263 + seed * 1442695041;
		int num2 = (num ^ (num >>> 13)) * 1274126177;
		return (float)(uint)((num2 ^ (num2 >>> 16)) & 0xFFFF) / 65535f;
	}

	private static float ValueNoise2D(float x, float y, int seed)
	{
		int num = Mathf.FloorToInt(x);
		int num2 = Mathf.FloorToInt(y);
		float num3 = x - (float)num;
		float num4 = y - (float)num2;
		float t = num3 * num3 * (3f - 2f * num3);
		float t2 = num4 * num4 * (3f - 2f * num4);
		float a = Hash2D(num, num2, seed);
		float b = Hash2D(num + 1, num2, seed);
		float a2 = Hash2D(num, num2 + 1, seed);
		return Mathf.Lerp(b: Mathf.Lerp(a2, Hash2D(num + 1, num2 + 1, seed), t), a: Mathf.Lerp(a, b, t), t: t2);
	}

	private static float Fbm2D(float x, float y, int seed)
	{
		return 0f + 0.55f * ValueNoise2D(x, y, seed) + 0.3f * ValueNoise2D(x * 2.07f + 5.3f, y * 2.07f + 2.9f, seed + 41) + 0.15f * ValueNoise2D(x * 4.19f + 11.7f, y * 4.19f + 8.1f, seed + 97);
	}

	private static Sprite SynthesizeMetallicTabSprite(Sprite templateSprite, int mode, out Texture2D createdTex)
	{
		float[] alpha;
		int sw;
		int sh;
		bool flag = TryExtractNativeSpriteAlpha(templateSprite, out alpha, out sw, out sh);
		float num = 1f;
		if (flag && alpha != null)
		{
			float num2 = 0f;
			for (int i = 0; i < alpha.Length; i++)
			{
				if (alpha[i] > num2)
				{
					num2 = alpha[i];
				}
			}
			num = Mathf.Max(0.25f, num2);
		}
		int num3 = (flag ? (sw * 2) : 196);
		int num4 = (flag ? (sh * 2) : 48);
		Vector4 border = (flag ? (templateSprite.border * 2f) : ((mode == 2) ? new Vector4(14f, 8f, 48f, 8f) : new Vector4(48f, 8f, 48f, 8f)));
		float pixelsPerUnit = (flag ? (templateSprite.pixelsPerUnit * 2f) : 200f);
		Vector2 pivot = ((flag && templateSprite.rect.width > 0f && templateSprite.rect.height > 0f) ? new Vector2(templateSprite.pivot.x / templateSprite.rect.width, templateSprite.pivot.y / templateSprite.rect.height) : new Vector2(0.5f, 0.5f));
		float[] array = new float[num3 * num4];
		float[] array2 = new float[num4];
		float[] array3 = new float[num4];
		int num5 = num4;
		int num6 = -1;
		float num7 = (float)num4 * 0.92f;
		for (int j = 0; j < num4; j++)
		{
			float num8 = ((float)j + 0.5f) / (float)num4;
			float num9 = 1f - num8;
			float num10 = ((mode == 2) ? 0.5f : (num9 * num7));
			float num11 = (float)num3 - 1f - num7 + num9 * num7;
			float num12 = -1f;
			float num13 = -1f;
			for (int k = 0; k < num3; k++)
			{
				float num15;
				if (flag)
				{
					float num14 = SampleAlphaBilinear(alpha, sw, sh, ((float)k + 0.5f) / (float)num3, num8);
					num15 = Smooth01(0.08f, 0.48f, num14 / num);
				}
				else
				{
					float num16 = ((mode == 2) ? ((float)k + 0.5f - num10) : (((float)k + 0.5f - num10) * 0.73f));
					float num17 = (num11 - ((float)k + 0.5f)) * 0.73f;
					num15 = Mathf.Clamp01(num16 + 0.6f) * Mathf.Clamp01(num17 + 0.6f);
				}
				array[j * num3 + k] = num15;
				if (num15 > 0.25f)
				{
					if (num12 < 0f)
					{
						num12 = k;
					}
					num13 = k;
				}
			}
			array2[j] = ((num12 >= 0f) ? num12 : num10);
			array3[j] = ((num13 >= 0f) ? num13 : num11);
			if (num13 >= num12 && num12 >= 0f)
			{
				if (j < num5)
				{
					num5 = j;
				}
				if (j > num6)
				{
					num6 = j;
				}
			}
		}
		if (num6 < num5)
		{
			num5 = 0;
			num6 = num4 - 1;
		}
		if (num5 > 0 || num6 < num4 - 1)
		{
			int num18 = Mathf.Clamp(num5 + 2, 0, num4 - 1);
			int num19 = Mathf.Clamp(num6 - 2, num18, num4 - 1);
			float num20 = Mathf.Max(1f, num19 - num18);
			float num21 = (array2[num19] - array2[num18]) / num20;
			float num22 = (array3[num19] - array3[num18]) / num20;
			for (int l = 0; l < num4; l++)
			{
				float num23 = array2[num18] + (float)(l - num18) * num21;
				float num24 = array3[num18] + (float)(l - num18) * num22;
				if (l >= num5 + 2 && l <= num6 - 2)
				{
					continue;
				}
				array2[l] = num23;
				array3[l] = num24;
				for (int m = 0; m < num3; m++)
				{
					float num25 = ((mode == 2 && Mathf.Abs(num21) < 0.15f) ? ((float)m + 0.5f - num23) : (((float)m + 0.5f - num23) * 0.75f));
					float num26 = (num24 - ((float)m + 0.5f)) * 0.75f;
					float num27 = Mathf.Clamp01(num25 + 0.55f) * Mathf.Clamp01(num26 + 0.55f);
					if (num27 > array[l * num3 + m])
					{
						array[l * num3 + m] = num27;
					}
				}
			}
			num5 = 0;
			num6 = num4 - 1;
		}
		float num28 = Mathf.Max(1f, (float)(num6 - num5) + 1f);
		Color32[] array4 = new Color32[num3 * num4];
		for (int n = 0; n < num4; n++)
		{
			int num29 = Mathf.Max(num5, n - 2);
			int num30 = Mathf.Min(num6, n + 2);
			float num31 = Mathf.Max(1f, num30 - num29);
			float num32 = Mathf.Abs((array2[num30] - array2[num29]) / num31);
			float num33 = Mathf.Abs((array3[num30] - array3[num29]) / num31);
			float num34 = 1f / Mathf.Sqrt(1f + num32 * num32);
			float num35 = 1f / Mathf.Sqrt(1f + num33 * num33);
			float num36 = Mathf.Clamp01(((float)(n - num5) + 0.5f) / num28);
			float num37 = Mathf.Max(0f, (float)(num6 - n) + 0.5f);
			float num38 = Mathf.Max(0f, (float)(n - num5) + 0.5f);
			float num39 = HashRow(n, 17) - 0.5f;
			float num40 = (HashRow(n / 2, 53) - 0.5f) * 0.7f;
			float num41 = num39 * 0.68f + num40 * 0.32f;
			float num42 = array2[n];
			float num43 = array3[n];
			float num44 = Mathf.Max(1f, num43 - num42);
			for (int num45 = 0; num45 < num3; num45++)
			{
				float num46 = array[n * num3 + num45];
				if (num46 <= 0.004f)
				{
					array4[n * num3 + num45] = new Color32(0, 0, 0, 0);
					continue;
				}
				float num47 = Mathf.Max(0f, ((float)num45 + 0.5f - num42) * num34);
				float num48 = Mathf.Max(0f, (num43 - ((float)num45 + 0.5f)) * num35);
				float num49 = Mathf.Min(Mathf.Min(num47, num48), Mathf.Min(num37, num38));
				float t = Mathf.Clamp01(((float)num45 - num42) / num44);
				float num50 = ValueNoise2D((float)num45 * 0.032f, (float)n * 1.1f, 179) - 0.5f;
				float num51 = (Hash2D(num45, n, 71) - 0.5f) * 0.55f + (ValueNoise2D((float)num45 * 0.42f, (float)n * 0.48f, 113) - 0.5f) * 0.45f;
				float num52 = Fbm2D((float)num45 * 0.024f, (float)n * 0.04f, 37) - 0.5f;
				float num53 = Fbm2D((float)num45 * 0.16f + 9.3f, (float)n * 0.2f + 4.1f, 223) * 0.56f + ValueNoise2D((float)num45 * 0.52f + 2.7f, (float)n * 0.56f + 6.3f, 311) * 0.44f;
				float num54 = Mathf.Exp((0f - Mathf.Abs(num49 - 5.4f)) / 3.4f);
				float num55 = Mathf.Exp((0f - num38) / 6.8f);
				float num56 = (Mathf.Exp((0f - num47) / 14f) + Mathf.Exp((0f - num48) / 14f)) * (Mathf.Exp((0f - num38) / 14f) * 0.8f + Mathf.Exp((0f - num37) / 16f) * 0.4f);
				float num57 = Mathf.Clamp01(num54 * 0.68f + num55 * 0.44f + num56 * 0.42f + 0.08f);
				float x = num53 * (0.42f + 0.78f * num57);
				float num58 = Smooth01(0.46f, 0.62f, x) * num57;
				float num59 = Smooth01(0.58f, 0.8f, x) * Mathf.Clamp01(num57 * 1.15f);
				Color a2;
				if (mode == 0 || mode == 1)
				{
					bool flag2 = mode == 1;
					Color b = (flag2 ? new Color(0.84f, 0.88f, 0.93f) : new Color(0.76f, 0.8f, 0.85f));
					Color color = (flag2 ? new Color(0.72f, 0.76f, 0.81f) : new Color(0.66f, 0.7f, 0.75f));
					Color a = (flag2 ? new Color(0.61f, 0.65f, 0.7f) : new Color(0.56f, 0.6f, 0.65f));
					a2 = ((num36 > 0.5f) ? Color.Lerp(color, b, Smooth01(0.5f, 0.94f, num36)) : Color.Lerp(a, color, Smooth01(0.06f, 0.5f, num36)));
					float num60 = num50 * 0.042f + num41 * 0.032f + num51 * 0.028f + num52 * 0.03f;
					a2.r += num60 * 0.94f;
					a2.g += num60 * 0.98f;
					a2.b += num60 * 1.03f;
					if (num49 < 4.6f && num37 >= 3.8f)
					{
						float num61 = Smooth01(4.6f, 3f, num49);
						a2 = Color.Lerp(a2, new Color(0.28f, 0.31f, 0.35f), num61 * 0.78f);
					}
					if (num58 > 0.001f)
					{
						a2 = Color.Lerp(a2, new Color(0.3f, 0.28f, 0.27f), num58 * 0.34f);
					}
					if (num59 > 0.001f)
					{
						a2 = Color.Lerp(a2, new Color(0.48f, 0.3f, 0.19f), num59 * 0.46f);
					}
					if (num37 < 4f)
					{
						float num62 = Mathf.Clamp01((4f - num37) / 1.8f);
						Color a3 = Color.Lerp(flag2 ? new Color(0.96f, 0.98f, 1f) : new Color(0.89f, 0.92f, 0.96f), flag2 ? new Color(0.85f, 0.89f, 0.94f) : new Color(0.78f, 0.82f, 0.87f), t);
						a3 = Color.Lerp(a3, new Color(0.55f, 0.36f, 0.24f), num59 * 0.55f);
						a2 = Color.Lerp(a2, a3, num62 * 0.9f);
					}
					else if (num38 < 2.6f)
					{
						a2 = Color.Lerp(a2, new Color(0.2f, 0.23f, 0.26f), Mathf.Clamp01((2.6f - num38) / 1.8f) * 0.84f);
					}
				}
				else
				{
					Color b2 = new Color(0.27f, 0.3f, 0.34f);
					Color color2 = new Color(0.2f, 0.22f, 0.25f);
					Color a4 = new Color(0.14f, 0.16f, 0.19f);
					a2 = ((num36 > 0.5f) ? Color.Lerp(color2, b2, Smooth01(0.5f, 0.94f, num36)) : Color.Lerp(a4, color2, Smooth01(0.06f, 0.5f, num36)));
					float num63 = num50 * 0.048f + num41 * 0.036f + num51 * 0.03f + num52 * 0.034f;
					a2.r += num63 * 0.92f;
					a2.g += num63 * 0.97f;
					a2.b += num63 * 1.05f;
					if (num49 < 5.2f)
					{
						float num64 = Smooth01(5.2f, 3.6f, num49);
						a2 = Color.Lerp(a2, new Color(0.12f, 0.14f, 0.17f), num64 * 0.88f);
					}
					if (num49 >= 4.4f && num49 <= 7f)
					{
						float value = 1f - Mathf.Abs(num49 - 5.7f) / 1.3f;
						a2 = Color.Lerp(a2, new Color(0.06f, 0.07f, 0.09f), Mathf.Clamp01(value) * 0.72f);
					}
					if (num58 > 0.001f)
					{
						a2 = Color.Lerp(a2, new Color(0.13f, 0.12f, 0.11f), num58 * 0.45f);
					}
					if (num59 > 0.001f)
					{
						a2 = Color.Lerp(a2, new Color(0.36f, 0.22f, 0.14f), num59 * 0.52f);
					}
					if (num37 < 2.2f)
					{
						float num65 = Mathf.Clamp01((2.2f - num37) / 1.5f);
						Color b3 = Color.Lerp(new Color(0.46f, 0.5f, 0.56f), new Color(0.35f, 0.23f, 0.16f), num59 * 0.65f);
						a2 = Color.Lerp(a2, b3, num65 * 0.76f);
					}
					else if (num38 < 2.2f)
					{
						float num66 = Mathf.Clamp01((2.2f - num38) / 1.5f);
						a2 = Color.Lerp(a2, new Color(0.06f, 0.07f, 0.09f), num66 * 0.85f);
					}
				}
				byte r = (byte)Mathf.RoundToInt(Mathf.Clamp01(a2.r) * 255f);
				byte g = (byte)Mathf.RoundToInt(Mathf.Clamp01(a2.g) * 255f);
				byte b4 = (byte)Mathf.RoundToInt(Mathf.Clamp01(a2.b) * 255f);
				byte a5 = (byte)Mathf.RoundToInt(Mathf.Clamp01(num46) * 255f);
				array4[n * num3 + num45] = new Color32(r, g, b4, a5);
			}
		}
		createdTex = new Texture2D(num3, num4, TextureFormat.RGBA32, mipChain: false)
		{
			name = "GFL2_RefitTab_ColdSteel_" + mode,
			wrapMode = TextureWrapMode.Clamp,
			filterMode = FilterMode.Bilinear
		};
		createdTex.SetPixels32(array4);
		createdTex.Apply(updateMipmaps: false, makeNoLongerReadable: true);
		return Sprite.Create(createdTex, new Rect(0f, 0f, num3, num4), pivot, pixelsPerUnit, 0u, SpriteMeshType.FullRect, border);
	}

	private static void EnsureCaptionBevelBackplate(TMP_Text caption, Color backColor, Vector2 offset)
	{
		if (!(caption == null) && !(caption.transform.parent == null))
		{
			Transform parent = caption.transform.parent;
			Transform transform = parent.Find("GFL2_CaptionBevelShadow");
			if (transform != null)
			{
				UnityEngine.Object.DestroyImmediate(transform.gameObject);
			}
			GameObject gameObject = UnityEngine.Object.Instantiate(caption.gameObject, parent, worldPositionStays: false);
			gameObject.name = "GFL2_CaptionBevelShadow";
			LocalizedText[] components = gameObject.GetComponents<LocalizedText>();
			for (int i = 0; i < components.Length; i++)
			{
				UnityEngine.Object.DestroyImmediate((UnityEngine.Object)(object)components[i]);
			}
			LayoutElement[] components2 = gameObject.GetComponents<LayoutElement>();
			for (int i = 0; i < components2.Length; i++)
			{
				UnityEngine.Object.DestroyImmediate(components2[i]);
			}
			gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
			TMP_Text component = gameObject.GetComponent<TMP_Text>();
			if (component != null)
			{
				component.text = ExiliumLanguage.Choice("整备室","Refit");
				component.color = backColor;
				component.raycastTarget = false;
			}
			RectTransform rectTransform = caption.rectTransform;
			RectTransform component2 = gameObject.GetComponent<RectTransform>();
			component2.anchorMin = rectTransform.anchorMin;
			component2.anchorMax = rectTransform.anchorMax;
			component2.pivot = rectTransform.pivot;
			component2.sizeDelta = rectTransform.sizeDelta;
			component2.anchoredPosition = rectTransform.anchoredPosition + offset;
			component2.SetSiblingIndex(caption.transform.GetSiblingIndex());
		}
	}

	private static void CopyRectTransform(RectTransform src, RectTransform dst)
	{
		if (!(src == null) && !(dst == null))
		{
			dst.anchorMin = src.anchorMin;
			dst.anchorMax = src.anchorMax;
			dst.pivot = src.pivot;
			dst.sizeDelta = src.sizeDelta;
			dst.anchoredPosition = src.anchoredPosition;
			dst.offsetMin = src.offsetMin;
			dst.offsetMax = src.offsetMax;
			dst.localScale = src.localScale;
		}
	}

	private void ApplyRefitTabMetallicTheme(Tab targetTab, GameObject tabSlot, Sprite iconSprite, Tab referenceNeighborTab = null)
	{
		if (targetTab == null || tabSlot == null)
		{
			return;
		}
		GameObject normalVersion = targetTab._normalVersion;
		GameObject selectedVersion = targetTab._selectedVersion;
		Image image = ((!(normalVersion != null)) ? null : normalVersion.transform.Find("Icon")?.GetComponent<Image>());
		Image image2 = ((!(selectedVersion != null)) ? null : selectedVersion.transform.Find("Icon")?.GetComponent<Image>());
		GameObject gameObject = ((targetTab._idleGraphic != null) ? targetTab._idleGraphic : ((!(normalVersion != null)) ? null : normalVersion.transform.Find("Background")?.gameObject));
		GameObject gameObject2 = ((targetTab._hoverGraphic != null) ? targetTab._hoverGraphic : ((!(normalVersion != null)) ? null : normalVersion.transform.Find("Hover")?.gameObject));
		GameObject gameObject3 = ((!(selectedVersion != null)) ? null : (selectedVersion.transform.Find("Background")?.gameObject ?? selectedVersion));
		Image image3 = ((!(gameObject != null)) ? FindTabBackgroundImage(normalVersion, image) : (gameObject.transform.Find("Outline")?.GetComponent<Image>() ?? FindTabBackgroundImage(gameObject, image)));
		Image image4 = ((!(gameObject3 != null)) ? null : (gameObject3.transform.Find("Outline")?.GetComponent<Image>() ?? FindTabBackgroundImage(gameObject3, image2)));
		Sprite templateSprite = ((image3 != null) ? image3.sprite : null);
		Sprite templateSprite2 = ((image4 != null) ? image4.sprite : null);
		if (referenceNeighborTab != null)
		{
			GameObject normalVersion2 = referenceNeighborTab._normalVersion;
			GameObject selectedVersion2 = referenceNeighborTab._selectedVersion;
			Image image5 = ((!(normalVersion2 != null)) ? null : normalVersion2.transform.Find("Icon")?.GetComponent<Image>());
			Image image6 = ((!(selectedVersion2 != null)) ? null : selectedVersion2.transform.Find("Icon")?.GetComponent<Image>());
			GameObject gameObject4 = ((referenceNeighborTab._idleGraphic != null) ? referenceNeighborTab._idleGraphic : ((!(normalVersion2 != null)) ? null : normalVersion2.transform.Find("Background")?.gameObject));
			GameObject gameObject5 = ((referenceNeighborTab._hoverGraphic != null) ? referenceNeighborTab._hoverGraphic : ((!(normalVersion2 != null)) ? null : normalVersion2.transform.Find("Hover")?.gameObject));
			GameObject gameObject6 = ((!(selectedVersion2 != null)) ? null : (selectedVersion2.transform.Find("Background")?.gameObject ?? selectedVersion2));
			Image image7 = ((!(gameObject4 != null)) ? FindTabBackgroundImage(normalVersion2, image5) : (gameObject4.transform.Find("Outline")?.GetComponent<Image>() ?? FindTabBackgroundImage(gameObject4, image5)));
			Image image8 = ((!(gameObject6 != null)) ? null : (gameObject6.transform.Find("Outline")?.GetComponent<Image>() ?? FindTabBackgroundImage(gameObject6, image6)));
			if (normalVersion2 != null && normalVersion != null)
			{
				CopyRectTransform(normalVersion2.GetComponent<RectTransform>(), normalVersion.GetComponent<RectTransform>());
			}
			if (selectedVersion2 != null && selectedVersion != null)
			{
				CopyRectTransform(selectedVersion2.GetComponent<RectTransform>(), selectedVersion.GetComponent<RectTransform>());
			}
			if (gameObject4 != null && gameObject != null)
			{
				CopyRectTransform(gameObject4.GetComponent<RectTransform>(), gameObject.GetComponent<RectTransform>());
			}
			if (gameObject5 != null && gameObject2 != null)
			{
				CopyRectTransform(gameObject5.GetComponent<RectTransform>(), gameObject2.GetComponent<RectTransform>());
			}
			if (gameObject6 != null && gameObject3 != null && gameObject6 != selectedVersion2 && gameObject3 != selectedVersion)
			{
				CopyRectTransform(gameObject6.GetComponent<RectTransform>(), gameObject3.GetComponent<RectTransform>());
			}
			if (image7 != null)
			{
				if (image3 != null)
				{
					CopyRectTransform(image7.rectTransform, image3.rectTransform);
				}
				Image image9 = ((!(gameObject2 != null)) ? null : gameObject2.transform.Find("Outline")?.GetComponent<Image>());
				if (image9 != null)
				{
					CopyRectTransform(image7.rectTransform, image9.rectTransform);
				}
				if (image7.sprite != null)
				{
					templateSprite = image7.sprite;
				}
			}
			if (image8 != null)
			{
				if (image4 != null)
				{
					CopyRectTransform(image8.rectTransform, image4.rectTransform);
				}
				if (image8.sprite != null)
				{
					templateSprite2 = image8.sprite;
				}
			}
			if (image5 != null && image != null)
			{
				CopyRectTransform(image5.rectTransform, image.rectTransform);
			}
			if (image6 != null && image2 != null)
			{
				CopyRectTransform(image6.rectTransform, image2.rectTransform);
			}
		}
		if (metallicNormalSprite == null)
		{
			metallicNormalSprite = TryLoadThemeTabSprite("tab_refit_bg_idle.png", out metallicNormalTex) ?? SynthesizeMetallicTabSprite(templateSprite, 0, out metallicNormalTex);
		}
		if (metallicHoverSprite == null)
		{
			metallicHoverSprite = TryLoadThemeTabSprite("tab_refit_bg_hover.png", out metallicHoverTex) ?? SynthesizeMetallicTabSprite(templateSprite, 1, out metallicHoverTex);
		}
		if (metallicSelectedSprite == null)
		{
			metallicSelectedSprite = TryLoadThemeTabSprite("tab_refit_bg_selected.png", out metallicSelectedTex) ?? SynthesizeMetallicTabSprite(templateSprite2, 2, out metallicSelectedTex);
		}
		Image image10 = ApplyStateTabBackground(gameObject ?? normalVersion, metallicNormalSprite, image);
		ApplyStateTabBackground(gameObject2, metallicHoverSprite, image);
		ApplyStateTabBackground(gameObject3, metallicSelectedSprite, image2);
		if (image10 != null && metallicNormalSprite != null)
		{
			targetTab._targetImage = image10;
			NativeNormalSprite?.SetValue(targetTab, metallicNormalSprite);
			if (metallicHoverSprite != null)
			{
				targetTab._hoverSprite = metallicHoverSprite;
			}
		}
		Color color = new Color(0.08f, 0.09f, 0.11f, 1f);
		Color hoverIconColor = new Color(0.03f, 0.04f, 0.06f, 1f);
		Color color2 = new Color(0.07f, 0.08f, 0.1f, 1f);
		Color hoverTextColor = new Color(0.02f, 0.03f, 0.05f, 1f);
		Color color3 = new Color(0.93f, 0.96f, 0.99f, 1f);
		Color color4 = new Color(0.95f, 0.98f, 1f, 1f);
		Vector2 sizeDelta = new Vector2(28f, 18f);
		TMP_Text tMP_Text = null;
		if (normalVersion != null)
		{
			TMP_Text[] componentsInChildren = normalVersion.GetComponentsInChildren<TMP_Text>(includeInactive: true);
			foreach (TMP_Text tMP_Text2 in componentsInChildren)
			{
				if (tMP_Text2 != null && tMP_Text2.name != "GFL2_CaptionBevelShadow")
				{
					tMP_Text = tMP_Text2;
					break;
				}
			}
			if (tMP_Text != null)
			{
				tMP_Text.color = color2;
				tMP_Text.fontStyle |= FontStyles.Bold;
				EnsureCaptionBevelBackplate(tMP_Text, new Color(0.95f, 0.97f, 0.99f, 0.56f), new Vector2(0f, -0.8f));
			}
			if (image != null)
			{
				image.rectTransform.sizeDelta = sizeDelta;
				if (iconSprite != null)
				{
					image.sprite = iconSprite;
					image.preserveAspect = true;
				}
				image.color = color;
				Shadow component = image.GetComponent<Shadow>();
				if (component != null)
				{
					component.enabled = false;
				}
			}
		}
		if (selectedVersion != null)
		{
			TMP_Text tMP_Text3 = null;
			TMP_Text[] componentsInChildren = selectedVersion.GetComponentsInChildren<TMP_Text>(includeInactive: true);
			foreach (TMP_Text tMP_Text4 in componentsInChildren)
			{
				if (tMP_Text4 != null && tMP_Text4.name != "GFL2_CaptionBevelShadow")
				{
					tMP_Text3 = tMP_Text4;
					break;
				}
			}
			if (tMP_Text3 != null)
			{
				tMP_Text3.color = color4;
				tMP_Text3.fontStyle |= FontStyles.Bold;
				EnsureCaptionBevelBackplate(tMP_Text3, new Color(0.04f, 0.05f, 0.07f, 0.92f), new Vector2(1f, -1f));
			}
			if (image2 != null)
			{
				image2.rectTransform.sizeDelta = sizeDelta;
				if (iconSprite != null)
				{
					image2.sprite = iconSprite;
					image2.preserveAspect = true;
				}
				image2.color = color3;
				Shadow obj = image2.GetComponent<Shadow>() ?? image2.gameObject.AddComponent<Shadow>();
				obj.enabled = true;
				obj.effectColor = new Color(0.04f, 0.05f, 0.07f, 0.92f);
				obj.effectDistance = new Vector2(1f, -1f);
			}
		}
		RefitTabHoverPolish obj2 = tabSlot.GetComponent<RefitTabHoverPolish>() ?? tabSlot.AddComponent<RefitTabHoverPolish>();
		obj2.NormalIcon = image;
		obj2.NormalCaption = tMP_Text;
		obj2.FallbackBg = ((targetTab._targetImage == null && gameObject2 == null) ? image10 : null);
		obj2.IdleSprite = metallicNormalSprite;
		obj2.HoverSprite = metallicHoverSprite;
		obj2.IdleIconColor = color;
		obj2.HoverIconColor = hoverIconColor;
		obj2.IdleTextColor = color2;
		obj2.HoverTextColor = hoverTextColor;
	}

	private void Register(InventoryScreen target, InventoryScreen.InventoryScreenController navigation)
	{
		if ((UnityEngine.Object)(object)screen != (UnityEngine.Object)(object)target)
		{
			Detach();
		}
		bool flag = (tabAvailable = !navigation.InRaid && !navigation.IsInventoryBlocked);
		awaitingInitialTabShow = true;
		awaitingInitialTabSince = Time.realtimeSinceStartup;
		deferredInitialRefitTab = false;
		ForceCleanExit(closeOverall: false);
		if ((UnityEngine.Object)(object)target != null && (UnityEngine.Object)(object)target._overallScreen != null && ((Component)(object)target._overallScreen).gameObject.activeSelf)
		{
			try
			{
				target._overallScreen.Close();
			}
			catch
			{
			}
		}
		int num = ConsumePendingOpenMode();
		if (flag && num == 1)
		{
			navigation.LastSelectedTab = (EInventoryTab)4675378;
		}
		else if (num == 2 && navigation.LastSelectedTab == (EInventoryTab)4675378)
		{
			navigation.LastSelectedTab = EInventoryTab.Gear;
		}
		else if (!flag && navigation.LastSelectedTab == (EInventoryTab)4675378)
		{
			navigation.LastSelectedTab = EInventoryTab.Gear;
		}
		if ((UnityEngine.Object)(object)screen == (UnityEngine.Object)(object)target && slot != null && target._tabDictionary != null && target._tabDictionary.TryGetValue((EInventoryTab)4675378, out var value) && value == tab)
		{
			if (target._tabDictionary.TryGetValue(EInventoryTab.Overall, out var value2))
			{
				overallTab = value2;
				if (controller == null)
				{
					controller = new NativePage(this, value2);
				}
				else
				{
					controller.SetOriginalTab(value2);
				}
			}
			controller?.ForceReset();
			tab.Init(controller);
			tab.UpdateVisual(selected: false);
			slot.SetActive(flag);
			tab.SetInteractable(flag);
		}
		else
		{
			if (!flag)
			{
				return;
			}
			if ((UnityEngine.Object)(object)screen == (UnityEngine.Object)(object)target)
			{
				Detach();
			}
			IReadOnlyDictionary<EInventoryTab, Tab> tabDictionary = target._tabDictionary;
			if (tabDictionary == null || !tabDictionary.TryGetValue(EInventoryTab.Gear, out var value3) || !tabDictionary.TryGetValue(EInventoryTab.Overall, out var value4) || !tabDictionary.TryGetValue(EInventoryTab.Prestige, out var value5))
			{
				return;
			}
			if (tabDictionary.ContainsKey((EInventoryTab)4675378))
			{
				throw new InvalidOperationException("Refitting Room tab identifier is already assigned.");
			}
			screen = target;
			previous = tabDictionary;
			Transform transform = CommonAncestor(value3.transform, value5.transform);
			RectTransform rectTransform = Branch(value3.transform, transform) as RectTransform;
			RectTransform rectTransform2 = Branch(value5.transform, transform) as RectTransform;
			RectTransform rectTransform3 = Branch(tabDictionary[EInventoryTab.Achievements].transform, transform) as RectTransform;
			if (rectTransform == null || rectTransform2 == null || rectTransform3 == null)
			{
				throw new InvalidOperationException("Inventory navigation row has no layout.");
			}
			slot = UnityEngine.Object.Instantiate(rectTransform.gameObject, transform, worldPositionStays: false);
			slot.name = "GFL2 Elmo Refitting Room Tab";
			RectTransform rectTransform4 = (RectTransform)slot.transform;
			rectTransform4.SetSiblingIndex(rectTransform2.GetSiblingIndex() + 1);
			rectTransform4.sizeDelta = rectTransform2.sizeDelta;
			rectTransform4.localScale = rectTransform2.localScale;
			LayoutElement component = rectTransform2.GetComponent<LayoutElement>();
			if (component != null)
			{
				LayoutElement obj2 = slot.GetComponent<LayoutElement>() ?? slot.AddComponent<LayoutElement>();
				obj2.minWidth = component.minWidth;
				obj2.preferredWidth = component.preferredWidth;
				obj2.flexibleWidth = component.flexibleWidth;
				obj2.minHeight = component.minHeight;
				obj2.preferredHeight = component.preferredHeight;
				obj2.flexibleHeight = component.flexibleHeight;
			}
			LayoutGroup component2 = transform.GetComponent<LayoutGroup>();
			if (component2 == null || !component2.isActiveAndEnabled)
			{
				rectTransform4.anchorMin = rectTransform2.anchorMin;
				rectTransform4.anchorMax = rectTransform2.anchorMax;
				rectTransform4.pivot = rectTransform2.pivot;
				rectTransform4.sizeDelta = rectTransform2.sizeDelta;
				Vector3 vector = rectTransform2.localPosition - rectTransform3.localPosition;
				rectTransform4.localPosition = rectTransform2.localPosition + vector;
			}
			tab = slot.GetComponentInChildren<Tab>(includeInactive: true);
			if (tab == null)
			{
				throw new InvalidOperationException("Inventory tab template has no Tab component.");
			}
			LocalizedText[] componentsInChildren = slot.GetComponentsInChildren<LocalizedText>(includeInactive: true);
			foreach (LocalizedText obj3 in componentsInChildren)
			{
				((Behaviour)(object)obj3).enabled = false;
				obj3.SetLabelText(ExiliumLanguage.Choice("整备室","Refit"));
			}
			TMP_Text[] componentsInChildren2 = slot.GetComponentsInChildren<TMP_Text>(includeInactive: true);
			for (int i = 0; i < componentsInChildren2.Length; i++)
			{
				componentsInChildren2[i].text = ExiliumLanguage.Choice("整备室","Refit");
			}
			Sprite sprite = GetOrLoadRefitTabSprite();
			if (sprite == null)
			{
				InventoryClothingSelectionPanel clothingPanel = target._overallScreen.PlayerModelWithStatsWindow._clothingPanel;
				Image image = ((!((UnityEngine.Object)(object)clothingPanel != null)) ? null : ((Component)(object)clothingPanel).transform.Find("Upper/Icon")?.GetComponent<Image>());
				if (image != null)
				{
					sprite = image.sprite;
				}
			}
			ApplyRefitTabMetallicTheme(tab, slot, sprite, value5);
			overallTab = value4;
			controller = new NativePage(this, value4);
			tab.Init(controller);
			tab.UpdateVisual(selected: false);
			tab.SetInteractable(active: true);
			slot.SetActive(value: true);
			if (tab._targetImage != null && metallicNormalSprite != null)
			{
				NativeNormalSprite?.SetValue(tab, metallicNormalSprite);
				if (metallicHoverSprite != null)
				{
					tab._hoverSprite = metallicHoverSprite;
				}
			}
			tabSizing = transform.GetComponent<TabSizeController>();
			tabElement = slot.GetComponent<TabElement>();
			if ((UnityEngine.Object)(object)tabSizing != null && (UnityEngine.Object)(object)tabElement != null)
			{
				tabElement.OrderNumber = (from x in tabDictionary.Values
					select x.GetComponent<TabElement>() into x
					where (UnityEngine.Object)(object)x != null
					select x).Max((TabElement x) => x.OrderNumber) + 1;
				List<TabElement> list = (List<TabElement>)SizedTabs.GetValue(tabSizing);
				if (list.Count > 0 && !list.Contains(tabElement))
				{
					list.Add(tabElement);
					releaseSize = tabElement.OnLayoutUpdatedEvent.Subscribe(tabSizing.UpdateLayout);
					if (((Behaviour)(object)tabElement).isActiveAndEnabled)
					{
						tabSizing.UpdateLayout();
					}
				}
			}
			Dictionary<EInventoryTab, Tab> dictionary = tabDictionary.ToDictionary((KeyValuePair<EInventoryTab, Tab> x) => x.Key, (KeyValuePair<EInventoryTab, Tab> x) => x.Value);
			dictionary.Add((EInventoryTab)4675378, tab);
			registered = dictionary;
			target._tabDictionary = dictionary;
		}
	}

	private static Transform CommonAncestor(Transform first, Transform second)
	{
		Transform transform = first;
		while (transform != null)
		{
			if (second.IsChildOf(transform))
			{
				return transform;
			}
			transform = transform.parent;
		}
		return null;
	}

	private static Transform Branch(Transform leaf, Transform parent)
	{
		if (parent == null || leaf == null || leaf == parent)
		{
			return null;
		}
		while (leaf != null && leaf.parent != parent)
		{
			leaf = leaf.parent;
		}
		return leaf;
	}

	private void Mount()
	{
		Unmount();
		OverallScreen overallScreen = screen._overallScreen;
		RectTransform rectTransform = (RectTransform)((Component)(object)overallScreen).transform;
		InventoryPlayerModelWithStatsWindow playerModelWithStatsWindow = overallScreen.PlayerModelWithStatsWindow;
		previewFrame = (RectTransform)((Component)(object)playerModelWithStatsWindow).transform;
		Transform transform = ((Component)(object)overallScreen._backButton).transform;
		Component[] obj = new Component[5]
		{
			(Component)(object)overallScreen.OverallStatsPanel,
			(Component)(object)overallScreen._statsSpawn,
			(Component)(object)overallScreen._overallToggle,
			(Component)(object)overallScreen._pmcToggle,
			(Component)(object)overallScreen._scavToggle
		};
		HashSet<RectTransform> hashSet = new HashSet<RectTransform>();
		Component[] array = obj;
		foreach (Component component in array)
		{
			if (!(component == null))
			{
				Transform transform2 = component.transform;
				while (transform2.parent != null && transform2.parent != rectTransform && !previewFrame.IsChildOf(transform2.parent) && !transform.IsChildOf(transform2.parent))
				{
					transform2 = transform2.parent;
				}
				if (!previewFrame.IsChildOf(transform2) && !transform.IsChildOf(transform2) && transform2 is RectTransform item)
				{
					hashSet.Add(item);
				}
			}
		}
		regions = hashSet.ToArray();
		if (regions.Length == 0)
		{
			throw new InvalidOperationException("Overall statistics layout is unavailable.");
		}
		if (contentFrame != rectTransform && page != null)
		{
			DestroyMountedPage();
		}
		contentFrame = rectTransform;
		RectTransform[] array2 = regions;
		foreach (RectTransform rectTransform2 in array2)
		{
			hidden.Add(new Visibility(rectTransform2.gameObject, addedGroups));
		}
		array = new Component[8]
		{
			playerModelWithStatsWindow._shortStatsPanel,
			playerModelWithStatsWindow._playerLevelPanel,
			playerModelWithStatsWindow._sideImage,
			playerModelWithStatsWindow._prestigeImage,
			(Component)(object)playerModelWithStatsWindow._clothingPanel,
			playerModelWithStatsWindow._nicknameLabel,
			(Component)(object)playerModelWithStatsWindow._specialIcon,
			playerModelWithStatsWindow._experienceLabel
		};
		foreach (Component component2 in array)
		{
			if (component2 != null && component2.gameObject.activeSelf)
			{
				hidden.Add(new Visibility(component2.gameObject, addedGroups));
			}
		}
		mainThreadId = Thread.CurrentThread.ManagedThreadId;
		if (pendingRestoreOnNextMount)
		{
			pendingRestoreOnNextMount = false;
			showingCustomPreviewProfile = true;
			RestoreOwnModelViewIfOverridden();
		}
		if (host != null && page != null)
		{
			host.gameObject.SetActive(value: true);
			host.SetAsLastSibling();
			mounted = true;
			PositionContent(force: true);
			page.OnRemounted();
			return;
		}
		host = new GameObject("GFL2 Refitting Room Content", typeof(RectTransform), typeof(LayoutElement)).GetComponent<RectTransform>();
		host.SetParent(contentFrame, worldPositionStays: false);
		host.SetAsLastSibling();
		host.GetComponent<LayoutElement>().ignoreLayout = true;
		RectTransform rectTransform3 = host;
		RectTransform rectTransform4 = host;
		Vector2 vector = (host.pivot = Vector2.zero);
		Vector2 anchorMin = (rectTransform4.anchorMax = vector);
		rectTransform3.anchorMin = anchorMin;
		Canvas.ForceUpdateCanvases();
		mounted = true;
		PositionContent(force: true);
		try
		{
			page = new WardrobePage(plugin, host);
		}
		catch
		{
			DestroyMountedPage();
			throw;
		}
	}

	private Rect BoundsInFrame(RectTransform rect)
	{
		rect.GetWorldCorners(corners);
		Vector2 vector = contentFrame.InverseTransformPoint(corners[0]);
		Vector2 lhs = vector;
		for (int i = 1; i < corners.Length; i++)
		{
			Vector2 rhs = contentFrame.InverseTransformPoint(corners[i]);
			vector = Vector2.Min(vector, rhs);
			lhs = Vector2.Max(lhs, rhs);
		}
		return Rect.MinMaxRect(vector.x, vector.y, lhs.x, lhs.y);
	}

	private void PositionContent(bool force = false)
	{
		Rect rect = contentFrame.rect;
		if (force || Screen.width != lastPosScreenW || Screen.height != lastPosScreenH || !((rect.size - lastPosContentSize).sqrMagnitude < 0.05f))
		{
			lastPosScreenW = Screen.width;
			lastPosScreenH = Screen.height;
			lastPosContentSize = rect.size;
			Rect rect2 = BoundsInFrame(regions[0]);
			for (int i = 1; i < regions.Length; i++)
			{
				Rect rect3 = BoundsInFrame(regions[i]);
				rect2 = Rect.MinMaxRect(Mathf.Min(rect2.xMin, rect3.xMin), Mathf.Min(rect2.yMin, rect3.yMin), Mathf.Max(rect2.xMax, rect3.xMax), Mathf.Max(rect2.yMax, rect3.yMax));
			}
			float num = Mathf.Max(rect.xMin, rect2.xMin);
			float xMax = BoundsInFrame(previewFrame).xMax;
			if (xMax > num && xMax < rect.xMax - rect.width * 0.25f)
			{
				num = xMax;
			}
			float num2 = Mathf.Max(rect.yMin, rect2.yMin);
			Vector2 vector = new Vector2(num - rect.xMin, num2 - rect.yMin);
			Vector2 vector2 = new Vector2(Mathf.Max(1f, Mathf.Min(rect.xMax, rect2.xMax) - num), Mathf.Max(1f, Mathf.Min(rect.yMax, rect2.yMax) - num2));
			if ((host.anchoredPosition - vector).sqrMagnitude > 0.01f)
			{
				host.anchoredPosition = vector;
			}
			if ((host.sizeDelta - vector2).sqrMagnitude > 0.01f)
			{
				host.sizeDelta = vector2;
			}
		}
	}

	internal void Tick()
	{
		mainThreadId = Thread.CurrentThread.ManagedThreadId;
		Action result;
		while (pendingStageActions.TryDequeue(out result))
		{
			try
			{
				result?.Invoke();
			}
			catch (Exception ex)
			{
				Plugin.Log?.LogWarning("[GFL2-Wardrobe] Stage preview callback warning: " + ex.Message);
			}
		}
		if (awaitingInitialTabShow && ((UnityEngine.Object)(object)screen == null || !((Behaviour)(object)screen).isActiveAndEnabled || Time.realtimeSinceStartup - awaitingInitialTabSince > 1.5f))
		{
			awaitingInitialTabShow = false;
			deferredInitialRefitTab = false;
		}
		if (mounted && page != null)
		{
			if (host == null || (UnityEngine.Object)(object)screen == null || !((Behaviour)(object)screen).isActiveAndEnabled || !host.gameObject.activeInHierarchy)
			{
				ForceCleanExit(closeOverall: false);
				return;
			}
			PositionContent();
			page.Tick();
		}
	}

	internal void ShowVanillaEnemyPreview(string roleKey)
	{
		string text = (roleKey ?? "").Trim();
		if (text.StartsWith("role.", StringComparison.OrdinalIgnoreCase))
		{
			text = text.Substring(5);
		}
		if (string.IsNullOrEmpty(text))
		{
			text = "assault";
		}
		if (!showingCustomPreviewProfile || !string.Equals(activeCustomPreviewRole, text, StringComparison.OrdinalIgnoreCase))
		{
			int reqVer = ++previewRequestVersion;
			showingCustomPreviewProfile = true;
			activeCustomPreviewRole = text;
			if (cachedVanillaEnemyProfiles.TryGetValue(text, out var value) && value != null)
			{
				ApplyProfileToModelView(value, isVanillaEnemy: true);
			}
			else
			{
				_ = FetchAndShowVanillaEnemyAsync(text, reqVer);
			}
		}
	}

	private async Task FetchAndShowVanillaEnemyAsync(string normalizedRole, int reqVer)
	{
		string respJson;
		try
		{
			string json = JsonConvert.SerializeObject(new EnemyPreviewRequestPayload
			{
				protocol = 1,
				roleKey = normalizedRole
			});
			respJson = await RequestHandler.PostJsonAsync("/character-appearance/v1/echelon/preview-enemy", json);
			if (mainThreadId != 0 && Thread.CurrentThread.ManagedThreadId != mainThreadId)
			{
				pendingStageActions.Enqueue(FinishOnMainThread);
			}
			else
			{
				FinishOnMainThread();
			}
		}
		catch (Exception ex)
		{
			Plugin.Log?.LogWarning("[GFL2-Wardrobe] Vanilla enemy 3D preview load failed (" + normalizedRole + "): " + ex.GetBaseException().Message);
		}
		void FinishOnMainThread()
		{
			if (reqVer == previewRequestVersion && IsOpen && !string.IsNullOrEmpty(respJson))
			{
				EnemyPreviewResponsePayload enemyPreviewResponsePayload = JsonConvert.DeserializeObject<EnemyPreviewResponsePayload>(respJson);
				if (enemyPreviewResponsePayload != null && !string.IsNullOrEmpty(enemyPreviewResponsePayload.profileJson))
				{
					ProfileDescriptor profileDescriptor = enemyPreviewResponsePayload.profileJson.ParseJsonTo<ProfileDescriptor>(Array.Empty<JsonConverter>());
					if (profileDescriptor != null)
					{
						Profile profile = new Profile(profileDescriptor);
						CustomizationFallback.SanitizeProfile(profile);
						AppearanceLifecycle.RememberProfileRole(profile);
						plugin?.RegisterVanillaPreviewProfile(profile.Id);
						cachedVanillaEnemyProfiles[normalizedRole] = profile;
						ApplyProfileToModelView(profile, isVanillaEnemy: true);
					}
				}
			}
		}
	}

	internal bool RestoreOwnModelViewIfOverridden()
	{
		previewRequestVersion++;
		activeCustomPreviewRole = null;
		if (!showingCustomPreviewProfile)
		{
			return false;
		}
		showingCustomPreviewProfile = false;
		Profile profile = CurrentPmcProfile ?? plugin?.CurrentProfile();
		Profile profile2 = ((plugin != null) ? plugin.PresentedProfile(profile) : profile);
		if (profile2 == null || !ApplyProfileToModelView(profile2, isVanillaEnemy: false))
		{
			pendingRestoreOnNextMount = true;
		}
		return true;
	}

	private bool ApplyProfileToModelView(Profile targetProfile, bool isVanillaEnemy)
	{
		if (targetProfile == null || (UnityEngine.Object)(object)screen == null || (UnityEngine.Object)(object)screen._overallScreen == null)
		{
			return false;
		}
		InventoryPlayerModelWithStatsWindow modelWin = screen._overallScreen.PlayerModelWithStatsWindow;
		PlayerModelView pmv = (((UnityEngine.Object)(object)modelWin != null) ? modelWin._playerModelView : null);
		if ((UnityEngine.Object)(object)pmv == null || !((Component)(object)pmv).gameObject.activeInHierarchy)
		{
			return false;
		}
		Camera componentInChildren = ((Component)(object)pmv).GetComponentInChildren<Camera>(includeInactive: true);
		if (isVanillaEnemy && componentInChildren != null)
		{
			DefaultPortraitFraming.Native(componentInChildren);
		}
		pmv.Show(targetProfile, null, delegate
		{
			try
			{
				if ((UnityEngine.Object)(object)modelWin != null && (UnityEngine.Object)(object)pmv != null && pmv.ModelPlayerPoser != null && modelWin._rotator != null)
				{
					modelWin._rotator.Init(pmv.ModelPlayerPoser.transform);
				}
				Camera camera = (((UnityEngine.Object)(object)pmv != null) ? ((Component)(object)pmv).GetComponentInChildren<Camera>(includeInactive: true) : null);
				if (isVanillaEnemy)
				{
					if (camera != null)
					{
						DefaultPortraitFraming.Native(camera);
					}
				}
				else if ((UnityEngine.Object)(object)pmv != null)
				{
					DefaultPortraitFraming.Open(pmv);
				}
				plugin?.ForceImmediateRefresh();
			}
			catch
			{
			}
		})?.ContinueWith(delegate(Task t)
		{
			_ = t.Exception;
		}, TaskContinuationOptions.OnlyOnFaulted);
		return true;
	}

	internal void Open()
	{
		if (tab != null && tab.isActiveAndEnabled && tab.Interactable && !IsOpen)
		{
			tab.HandlePointerClick(isSelectedNow: false);
		}
	}

	internal void Close()
	{
		Tab value = overallTab;
		if (value == null && previous != null)
		{
			previous.TryGetValue(EInventoryTab.Overall, out value);
		}
		if (IsOpen && value != null)
		{
			value.HandlePointerClick(isSelectedNow: false);
		}
	}

	internal void ReleaseForBattleRaid()
	{
		if (!mounted && page != null)
		{
			DestroyMountedPage();
		}
	}

	private void Unmount()
	{
		mounted = false;
		page?.OnSuspended();
		RestoreOwnModelViewIfOverridden();
		if (host != null)
		{
			host.gameObject.SetActive(value: false);
		}
		for (int num = hidden.Count - 1; num >= 0; num--)
		{
			hidden[num].Restore();
		}
		hidden.Clear();
		if (RaidWorldReady.IsBattleRaid)
		{
			DestroyMountedPage();
		}
	}

	private void DestroyMountedPage()
	{
		mounted = false;
		page?.Dispose();
		page = null;
		if (host != null)
		{
			host.gameObject.SetActive(value: false);
			UnityEngine.Object.Destroy(host.gameObject);
		}
		host = null;
		lastPosScreenW = -1;
		lastPosScreenH = -1;
	}

	private void Detach()
	{
		Unmount();
		DestroyMountedPage();
		foreach (CanvasGroup addedGroup in addedGroups)
		{
			if (addedGroup != null)
			{
				UnityEngine.Object.Destroy(addedGroup);
			}
		}
		addedGroups.Clear();
		releaseSize?.Invoke();
		releaseSize = null;
		if ((UnityEngine.Object)(object)tabSizing != null && (UnityEngine.Object)(object)tabElement != null)
		{
			((List<TabElement>)SizedTabs.GetValue(tabSizing)).Remove(tabElement);
		}
		tabSizing = null;
		tabElement = null;
		if ((UnityEngine.Object)(object)screen != null && previous != null && tab != null)
		{
			if (NativeGroup.GetValue(screen) is TabGroup tabGroup && tabGroup._tabs.Contains(tab))
			{
				tab.OnSelectionChanged -= tabGroup.SelectionChangedHandler;
				if (tabGroup._selectedTab == tab)
				{
					controller.TryHide();
					Tab selectedTab = previous[EInventoryTab.Overall];
					if (((Behaviour)(object)screen).isActiveAndEnabled)
					{
						tabGroup.SelectTab(selectedTab);
					}
					else
					{
						tabGroup._selectedTab = selectedTab;
					}
				}
				tabGroup._tabs = tabGroup._tabs.Where((Tab item) => item != tab).ToArray();
			}
			IReadOnlyDictionary<EInventoryTab, Tab> tabDictionary = screen._tabDictionary;
			Tab value;
			if (tabDictionary == registered)
			{
				screen._tabDictionary = previous;
			}
			else if (tabDictionary != null && tabDictionary.TryGetValue((EInventoryTab)4675378, out value) && value == tab)
			{
				screen._tabDictionary = tabDictionary.Where((KeyValuePair<EInventoryTab, Tab> pair) => pair.Key != (EInventoryTab)4675378).ToDictionary((KeyValuePair<EInventoryTab, Tab> pair) => pair.Key, (KeyValuePair<EInventoryTab, Tab> pair) => pair.Value);
			}
		}
		if (slot != null)
		{
			slot.SetActive(value: false);
			UnityEngine.Object.Destroy(slot);
		}
		slot = null;
		tab = null;
		overallTab = null;
		screen = null;
		registered = (previous = null);
		controller = null;
		tabAvailable = false;
		awaitingInitialTabShow = false;
		deferredInitialRefitTab = false;
		inNativeShow = false;
	}

	public void Dispose()
	{
		Detach();
		if (customTabIconSprite != null)
		{
			UnityEngine.Object.Destroy(customTabIconSprite);
		}
		if (customTabIconTex != null)
		{
			UnityEngine.Object.Destroy(customTabIconTex);
		}
		if (metallicNormalSprite != null)
		{
			UnityEngine.Object.Destroy(metallicNormalSprite);
		}
		if (metallicHoverSprite != null)
		{
			UnityEngine.Object.Destroy(metallicHoverSprite);
		}
		if (metallicSelectedSprite != null)
		{
			UnityEngine.Object.Destroy(metallicSelectedSprite);
		}
		if (metallicNormalTex != null)
		{
			UnityEngine.Object.Destroy(metallicNormalTex);
		}
		if (metallicHoverTex != null)
		{
			UnityEngine.Object.Destroy(metallicHoverTex);
		}
		if (metallicSelectedTex != null)
		{
			UnityEngine.Object.Destroy(metallicSelectedTex);
		}
		customTabIconSprite = null;
		customTabIconTex = null;
		metallicNormalSprite = (metallicHoverSprite = (metallicSelectedSprite = null));
		metallicNormalTex = (metallicHoverTex = (metallicSelectedTex = null));
		if (current == this)
		{
			current = null;
		}
	}
}
