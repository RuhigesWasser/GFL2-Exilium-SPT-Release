using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Threading.Tasks;
using BepInEx.Configuration;
using EFT;
using EFT.Hideout;
using EFT.UI;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace Gfl2.ElmoAudio;

internal sealed partial class AudioLinks : IDisposable
{
	private readonly AudioPlugin plugin;

	private readonly Harmony hooks = new Harmony("com.gfl2.elmoaudio");

	private static AudioLinks self;

	private Func<bool> active;

	private ConfigEntry<bool> menuOption;

	private EventInfo mapEvent;

	private EventInfo bridgeEvent;

	private Type hudType;

	private FieldInfo dutyKey;

	private FieldInfo location;

	private FieldInfo time;

	private FieldInfo ready;

	private PropertyInfo dutyOpen;

	private object lastTeam;

	private int picking = -1;

	private bool openingDuty;

	private Component hud;

	private GameObject drawer;

	private bool drawerUp;

	private readonly List<KeyValuePair<Button, UnityAction>> attached = new List<KeyValuePair<Button, UnityAction>>();

	private readonly List<HoverCue> hoverCues = new List<HoverCue>();

	private float nextHoverScan;

	internal bool Holo;

	internal bool Refit;

	private GameObject startupCover;

	private Behaviour hideoutCover;

	private Task opening;

	private Task entering;

	internal bool BridgeActive
	{
		get
		{
			if (active != null)
			{
				return active();
			}
			return false;
		}
	}

	internal bool MenuEnabled
	{
		get
		{
			if (active != null)
			{
				if (menuOption != null)
				{
					return menuOption.Value;
				}
				return true;
			}
			return false;
		}
	}

	internal bool StartupVisible
	{
		get
		{
			if ((bool)startupCover)
			{
				return startupCover.activeInHierarchy;
			}
			return false;
		}
	}

	internal bool LoadingHideout
	{
		get
		{
			if (opening != null && opening.IsCompleted)
			{
				opening = null;
			}
			if (entering != null && entering.IsCompleted)
			{
				entering = null;
			}
			if (opening != null || entering != null)
			{
				return true;
			}
			if (!hideoutCover || !hideoutCover.isActiveAndEnabled)
			{
				return false;
			}
			if (hideoutCover is HideoutLoadingScreen { _background: var background, _centerLogo: var centerLogo } && ((bool)background || (bool)centerLogo))
			{
				if (!background || !background.isActiveAndEnabled || !(background.color.a > 0.001f))
				{
					if ((bool)centerLogo && centerLogo.gameObject.activeInHierarchy)
					{
						return centerLogo.alpha > 0.001f;
					}
					return false;
				}
				return true;
			}
			return true;
		}
	}

	internal static void PanelCue(int id)
	{
		self?.Sound(id);
	}

	internal AudioLinks(AudioPlugin p)
	{
		plugin = p;
		self = this;
	}

	private bool Hook(MethodBase target, string pre, string post)
	{
		if (target == null)
		{
			plugin.Warn("Missing optional integration " + (pre ?? post));
			return false;
		}
		try
		{
			hooks.Patch(target, (pre == null) ? null : new HarmonyMethod(typeof(AudioLinks), pre), (post == null) ? null : new HarmonyMethod(typeof(AudioLinks), post));
			return true;
		}
		catch (Exception ex)
		{
			plugin.Warn(target.Name + " hook: " + ex.Message);
			return false;
		}
	}

	private void HudHook(string method, string pre = null, string post = null)
	{
		Hook(AccessTools.Method(hudType, method), pre, post);
	}

	private static Type Find(string full)
	{
		Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
		for (int i = 0; i < assemblies.Length; i++)
		{
			Type type = assemblies[i].GetType(full, throwOnError: false);
			if (type != null)
			{
				return type;
			}
		}
		return null;
	}

	internal void Install()
	{
		InstallHideoutAudioGuard();
		InstallLoading();
		InstallTarkovDisc();
		InstallOutputs();
		Type type = Find("Gfl2.MainMenu.Plugin");
		hudType = Find("Gfl2.MainMenu.SchemeADeckHud");
		Type type2 = Find("Gfl2.MainMenu.ElmoMainMenuApi");
		if (type != null && hudType != null && type2 != null)
		{
			MethodInfo methodInfo = AccessTools.PropertyGetter(type, "IsBridgeActive");
			if (methodInfo != null)
			{
				active = (Func<bool>)Delegate.CreateDelegate(typeof(Func<bool>), methodInfo);
			}
			menuOption = AccessTools.Field(type, "CfgEnableOverhaul")?.GetValue(null) as ConfigEntry<bool>;
			mapEvent = type2.GetEvent("OnHoloMapModeChanged");
			bridgeEvent = type2.GetEvent("OnBridgeVisibilityChanged");
			mapEvent?.AddEventHandler(null, new Action<bool>(Map));
			bridgeEvent?.AddEventHandler(null, new Action<bool>(Shown));
			dutyKey = AccessTools.Field(hudType, "_dutyKey");
			dutyOpen = AccessTools.Property(hudType, "DutyOpen");
			location = AccessTools.Field(hudType, "_selectedLocationId");
			time = AccessTools.Field(hudType, "_selectedDateTime");
			ready = AccessTools.Field(hudType, "_confirmHolo");
			HudHook("Setup", null, "Setup");
			HudHook("ToggleAdjutantModal", "BeginDuty", "EndDuty");
			HudHook("SelectTeam", null, "Team");
			HudHook("PreviewDuty", "BeforePreview", "AfterPreview");
			HudHook("CloseDuty", "BeforeClose", "AfterClose");
			HudHook("SetPureView", null, "Pure");
			HudHook("SelectHoloLocation", "BeforeSite", "AfterSite");
			HudHook("SelectHoloDateTime", "BeforeTime", "AfterTime");
			Type type3 = Find("Gfl2.MainMenu.MatchmakerFlowBridge");
			if (type3 != null)
			{
				Hook(AccessTools.Method(type3, "Open"), null, "Deployment");
			}
		}
		Type type4 = Find("Gfl2.Destroyer.WardrobePage");
		Type type5 = Find("Cutscene.LipSyncPlayer");
		Type type6 = Find("Audio.NPC.NPCAudioSourceSpatializeController");
		bool flag = type4 != null && Hook(AccessTools.Method(type4, "EnsureAuditionAudioSource"), null, "AuditionVoice");
		bool flag2 = type5 != null && Hook(AccessTools.Method(type5, "PlayAudioSource"), null, "DialogVoice");
		bool flag3 = type6 != null && Hook(AccessTools.Method(type6, "Awake"), null, "NpcVoice");
		plugin.LoggerNote("Speech sources: wardrobe=" + flag + " dialog=" + flag2 + " npc=" + flag3);
		RecordPanelLink.Connect(hooks);
	}

	private static void AuditionVoice(AudioSource __result)
	{
		var x = self;
		if (x == null) return;
		if (__result) EnableVoiceProcessing(__result);
		x.plugin.Outputs.Attach(__result, OutputBus.UI);
		x.plugin.Speech.Watch(__result);
	}

	private static void DialogVoice(AudioSource ___audioSource)
	{
		self?.plugin.Speech.Watch(___audioSource);
	}

	private static void NpcVoice(AudioSource ____speechSource)
	{
		self?.plugin.Speech.Watch(____speechSource);
	}

	private void Shown(bool visible)
	{
		if (visible)
		{
			Refit = false;
		}
		else
		{
			Holo = false;
		}
	}

	private void Map(bool visible)
	{
		if (Holo != visible)
		{
			Holo = visible;
			if (visible && (bool)hud)
			{
				BindHovers(hud);
			}
			if (plugin.Active && BridgeActive)
			{
				Sound(visible ? 1020021 : 1020009);
			}
		}
	}

	private void Sound(int id)
	{
		if (!plugin.Active || plugin.Mix == null)
		{
			return;
		}
		try
		{
			plugin.Mix.Click(id);
		}
		catch (Exception ex)
		{
			plugin.Warn("Interface: " + ex.Message);
		}
	}

	internal void Hover()
	{
		if (!plugin.Active || !BridgeActive || plugin.Mix == null)
		{
			return;
		}
		try
		{
			plugin.Mix.Hover();
		}
		catch (Exception ex)
		{
			plugin.Warn("Hover: " + ex.Message);
		}
	}

	internal static int ButtonSound(string key)
	{
		switch (key)
		{
		case "Blade_03_Hideout":
		case "Blade_04_Traders":
		case "Blade_01_Stash":
		case "Blade_02_Wardrobe":
			return 1020282;
		case "SubChip_Handbook":
		case "SubChip_Flea":
		case "SubChip_Mail":
		case "Pill_Profile":
		case "Pill_Settings":
		case "Merchant_Flea":
		case "Pill_Exit":
		case "SubChip_Presets":
		case "VanillaTaskBarToggle":
			return 1020103;
		case "Pill_Mail":
			return 1020278;
		case "Pill_Adjutant":
			return 1020016;
		default:
			return 0;
		}
	}

	private void Detach()
	{
		foreach (KeyValuePair<Button, UnityAction> item in attached)
		{
			if ((bool)item.Key)
			{
				item.Key.onClick.RemoveListener(item.Value);
			}
		}
		attached.Clear();
		foreach (HoverCue hoverCue in hoverCues)
		{
			if ((bool)hoverCue)
			{
				UnityEngine.Object.Destroy(hoverCue);
			}
		}
		hoverCues.Clear();
		drawer = null;
		drawerUp = false;
		hud = null;
		lastTeam = null;
		nextHoverScan = 0f;
	}

	private void BindHovers(Component root)
	{
		if (!root)
		{
			return;
		}
		Button[] componentsInChildren = root.GetComponentsInChildren<Button>(includeInactive: true);
		foreach (Button button in componentsInChildren)
		{
			if ((bool)button)
			{
				HoverCue component = button.GetComponent<HoverCue>();
				if ((bool)component)
				{
					component.Links = this;
					component.Owner = button;
					continue;
				}
				HoverCue hoverCue = button.gameObject.AddComponent<HoverCue>();
				hoverCue.Links = this;
				hoverCue.Owner = button;
				hoverCues.Add(hoverCue);
			}
		}
	}

	private void Attach(Component view)
	{
		Detach();
		hud = view;
		Holo = false;
		drawer = AccessTools.Field(hudType, "_modDockModal")?.GetValue(hud) as GameObject;
		Button[] componentsInChildren = view.GetComponentsInChildren<Button>(includeInactive: true);
		foreach (Button b in componentsInChildren)
		{
			string k = b.name;
			int id = ButtonSound(k);
			if (id == 0)
			{
				continue;
			}
			UnityAction unityAction = delegate
			{
				if ((bool)b && b.interactable && plugin.Active)
				{
					if (k == "Blade_02_Wardrobe")
					{
						Refit = true;
					}
					else if (k == "Blade_01_Stash" || k == "Pill_Profile")
					{
						Refit = false;
					}
					Sound(id);
				}
			};
			b.onClick.AddListener(unityAction);
			attached.Add(new KeyValuePair<Button, UnityAction>(b, unityAction));
		}
		BindHovers(view);
		nextHoverScan = Time.unscaledTime + 0.6f;
	}

	internal void PollHud()
	{
		if ((bool)hud && BridgeActive && Time.unscaledTime >= nextHoverScan)
		{
			nextHoverScan = Time.unscaledTime + 0.6f;
			BindHovers(hud);
		}
		bool flag = (bool)drawer && drawer.activeSelf;
		if (flag != drawerUp)
		{
			drawerUp = flag;
			if (flag && (bool)hud)
			{
				BindHovers(hud);
			}
			if ((bool)hud && BridgeActive)
			{
				Sound(flag ? 1020016 : 1020017);
			}
		}
	}

	private static void Setup(object __instance)
	{
		if (self == null)
		{
			return;
		}
		try
		{
			self.Attach((Component)__instance);
		}
		catch (Exception ex)
		{
			self.plugin.Warn("UI binding: " + ex.Message);
		}
	}

	private static void BeginDuty()
	{
		if (self != null)
		{
			self.openingDuty = true;
		}
	}

	private static void EndDuty()
	{
		if (self != null)
		{
			self.openingDuty = false;
			if ((bool)self.hud)
			{
				self.BindHovers(self.hud);
			}
		}
	}

	private static void Team(object __0)
	{
		AudioLinks audioLinks = self;
		if (audioLinks != null && audioLinks.lastTeam != __0)
		{
			audioLinks.lastTeam = __0;
			if (!audioLinks.openingDuty && audioLinks.BridgeActive)
			{
				audioLinks.Sound(1020294);
			}
		}
	}

	private static void BeforePreview(object __instance, out string __state)
	{
		__state = self?.dutyKey?.GetValue(__instance) as string;
	}

	private static void AfterPreview(object __instance, string __state)
	{
		AudioLinks audioLinks = self;
		if (audioLinks != null && audioLinks.BridgeActive && !audioLinks.openingDuty && __state != audioLinks.dutyKey?.GetValue(__instance) as string)
		{
			audioLinks.Sound(1020294);
		}
	}

	private static void BeforeClose(object __instance, out bool __state)
	{
		bool flag = default(bool);
		int num;
		if (self != null && self.BridgeActive)
		{
			object obj = self.dutyOpen?.GetValue(__instance, null);
			if (obj is bool)
			{
				flag = (bool)obj;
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
		__state = (byte)((uint)num & (flag ? 1u : 0u)) != 0;
	}

	private static void AfterClose(bool __0, bool __state)
	{
		if (__state)
		{
			self?.Sound(__0 ? 1020020 : 1020019);
		}
	}

	private static void Pure()
	{
		if (self != null && self.BridgeActive)
		{
			self.Sound(1020007);
		}
	}

	private static void BeforeSite(object __instance, out string __state)
	{
		__state = self?.location?.GetValue(__instance) as string;
		if (self != null)
		{
			self.picking = Time.frameCount;
		}
	}

	private static void AfterSite(object __instance, string __state)
	{
		AudioLinks audioLinks = self;
		if (audioLinks != null && audioLinks.Holo && audioLinks.BridgeActive)
		{
			string text = audioLinks.location?.GetValue(__instance) as string;
			if (!string.IsNullOrEmpty(text) && !(text == __state))
			{
				Button button = audioLinks.ready?.GetValue(__instance) as Button;
				audioLinks.Sound(((bool)button && !button.interactable) ? 1020004 : 1020010);
			}
		}
	}

	private static void BeforeTime(object __instance, out object __state)
	{
		__state = self?.time?.GetValue(__instance);
	}

	private static void AfterTime(object __instance, object __state)
	{
		AudioLinks audioLinks = self;
		if (audioLinks != null && audioLinks.Holo && audioLinks.BridgeActive && audioLinks.picking != Time.frameCount && !object.Equals(__state, audioLinks.time?.GetValue(__instance)))
		{
			audioLinks.Sound(1020294);
		}
	}

	private static void Deployment(bool __result)
	{
		if (__result)
		{
			self?.Sound(1020003);
		}
	}

	public void Dispose()
	{
		self = null;
		opening = (entering = null);
		hideoutCover = null;
		startupCover = null;
		RecordPanelLink.Disconnect();
		mapEvent?.RemoveEventHandler(null, new Action<bool>(Map));
		bridgeEvent?.RemoveEventHandler(null, new Action<bool>(Shown));
		Detach();
		hooks.UnpatchSelf();
	}

	private void InstallHideoutAudioGuard()
	{
		try
		{
			MethodInfo methodInfo = AccessTools.DeclaredMethod(typeof(HideoutAudioBackground), "UpdateSounds", Type.EmptyTypes);
			if (methodInfo == null || methodInfo.ReturnType != typeof(void))
			{
				throw new MissingMethodException("HideoutAudioBackground.UpdateSounds");
			}
			hooks.Patch(methodInfo, new HarmonyMethod(typeof(AudioLinks), "CanMixBackground"), null, new HarmonyMethod(typeof(AudioLinks), "CheckBackgroundPlayback"));
		}
		catch (Exception ex)
		{
			plugin.Warn("Native background guard unavailable: " + ex.Message);
		}
	}

	private static bool CanMixBackground(float ____currentTotalValue, float ____maxTotalValue, float ____masterVolume)
	{
		if (____maxTotalValue > 0f && !float.IsInfinity(____maxTotalValue) && !float.IsNaN(____currentTotalValue) && !float.IsInfinity(____currentTotalValue) && !float.IsNaN(____masterVolume))
		{
			return !float.IsInfinity(____masterVolume);
		}
		return false;
	}

	private static void PlayActiveBackground(AudioSource source)
	{
		if ((bool)source && source.isActiveAndEnabled)
		{
			source.Play();
		}
	}

	private static IEnumerable<CodeInstruction> CheckBackgroundPlayback(IEnumerable<CodeInstruction> code)
	{
		MethodInfo play = AccessTools.Method(typeof(AudioSource), "Play", Type.EmptyTypes);
		MethodInfo available = AccessTools.Method(typeof(AudioLinks), "PlayActiveBackground");
		foreach (CodeInstruction item in code)
		{
			if (item.Calls(play))
			{
				item.opcode = OpCodes.Call;
				item.operand = available;
			}
			yield return item;
		}
	}

	private void InstallLoading()
	{
		MethodInfo[] array = (from m in typeof(MainMenuShowOperation).GetMethods(BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
			where m.ReturnType == typeof(Task) && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType == typeof(EAreaType?)
			select m).ToArray();
		Type type = Find("EFT.TarkovApplication+HideoutController");
		bool flag = Hook(AccessTools.Method(typeof(GUISounds), "PlayMenuBackgroundMusic", Type.EmptyTypes), "BeforeStockMusic", null);
		bool flag2 = Hook(AccessTools.Method(typeof(PreloaderUI), "SetLoaderStatus", new Type[1] { typeof(bool) }), null, "StartupOverlay");
		bool flag3 = Hook((array.Length == 1) ? array[0] : null, null, "HideoutRequest");
		bool flag4 = type != null && Hook(AccessTools.Method(type, "HideoutSelectedHandler"), "BeforeEntry", "HideoutEntry");
		bool flag5 = Hook(AccessTools.Method(typeof(HideoutLoadingScreen), "Show", Type.EmptyTypes), "HideoutShow", null);
		plugin.LoggerNote("Loading signals: music=" + flag + " startup=" + flag2 + " request=" + flag3 + " entry=" + flag4 + " overlay=" + flag5);
	}

	private static void BeforeStockMusic(AudioSource ___audioSource_3)
	{
		AudioLinks audioLinks = self;
		if (audioLinks == null || !audioLinks.plugin.OnMainThread || !audioLinks.plugin.Active || !audioLinks.MenuEnabled)
		{
			return;
		}
		try
		{
			if (audioLinks.plugin.LoadingMenu || audioLinks.LoadingHideout)
			{
				audioLinks.plugin.Mix.HoldSource(___audioSource_3);
			}
		}
		catch (Exception ex)
		{
			audioLinks.plugin.Warn("Startup music: " + ex.Message);
		}
	}

	private static void StartupOverlay(GameObject ____loader)
	{
		if (self != null)
		{
			self.startupCover = ____loader;
		}
	}

	private static void HideoutRequest(Task __result)
	{
		AudioLinks audioLinks = self;
		if (audioLinks != null)
		{
			audioLinks.opening = __result;
			if (__result != null && !__result.IsCompleted)
			{
				audioLinks.SilenceForEntry();
			}
		}
	}

	private static void BeforeEntry()
	{
		self?.SilenceForEntry();
	}

	private static void HideoutEntry(Task __result)
	{
		if (self != null)
		{
			self.entering = __result;
		}
	}

	private static void HideoutShow(Behaviour __instance)
	{
		AudioLinks audioLinks = self;
		if (audioLinks != null)
		{
			audioLinks.hideoutCover = __instance;
			audioLinks.SilenceForEntry();
		}
	}

	private void SilenceForEntry()
	{
		if (!plugin.OnMainThread || !plugin.Active)
		{
			return;
		}
		try
		{
			plugin.HoldForLoad("hideout-load");
		}
		catch (Exception ex)
		{
			plugin.Warn("Hideout music: " + ex.Message);
		}
	}

	private void InstallTarkovDisc()
	{
		Type type = Find("Gfl2.ElmoAudio.BridgeRecords");
		Type type2 = Find("Gfl2.ElmoAudio.RecordPanel");
		if (!(type == null) && !(type2 == null))
		{
			MethodInfo methodInfo = AccessTools.Method(type, "Art", new Type[1] { typeof(string) });
			bool flag = methodInfo != null && methodInfo.ReturnType == typeof(Sprite) && Hook(methodInfo, "MenuRecordArt", null);
			bool flag2 = flag && Hook(AccessTools.Method(type2, "Refresh", Type.EmptyTypes), null, "RecordOffDisplay");
			plugin.Tarkov.Frontend = flag;
			plugin.LoggerNote("Tarkov disc panel: art=" + flag + " off display=" + flag2);
		}
	}

	private static bool MenuRecordArt(string __0, ref Sprite __result)
	{
		if (__0 != "Img_MusicAlbum_Tarkov" || self == null)
		{
			return true;
		}
		__result = self.plugin.Tarkov.Art();
		return false;
	}

	private static void RecordOffDisplay(string ___area, Text ___now, RectTransform ___left, List<Animator> ___vinyl, int ___index, List<GameObject> ___lines)
	{
		AudioLinks audioLinks = self;
		if (audioLinks == null || ___area != "bridge" || !audioLinks.plugin.Tarkov.Frontend || !audioLinks.plugin.Tarkov.SelectedOff)
		{
			return;
		}
		try
		{
			if ((bool)___now)
			{
				___now.text = "背景音乐 - <color=#FFAD00>无</color>";
			}
			if (___vinyl != null && ___vinyl.Count > 1 && (bool)___vinyl[1])
			{
				___vinyl[1].SetBool("Play", value: false);
			}
			if ((bool)___left)
			{
				___left.Find("GrpDecoCD/GrpPlaying")?.gameObject.SetActive(value: false);
			}
			if (___index != 1 || ___lines == null)
			{
				return;
			}
			for (int num = ___lines.Count - 1; num >= 0; num--)
			{
				GameObject gameObject = ___lines[num];
				if ((bool)gameObject && gameObject.activeSelf)
				{
					gameObject.transform.Find("Root/GrpState/Trans_GrpPlaying")?.gameObject.SetActive(value: false);
					break;
				}
			}
		}
		catch (Exception ex)
		{
			audioLinks.plugin.Warn("Off display: " + ex.Message);
		}
	}
}
