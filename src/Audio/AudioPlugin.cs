using System;
using System.IO;
using System.Threading;
using BepInEx;
using BepInEx.Configuration;
using Comfort.Common;
using EFT;
using EFT.UI.Screens;
using UnityEngine;
using UnityEngine.Audio;

namespace Gfl2.ElmoAudio;

[BepInPlugin(Id, PluginName, "1.0.10")]
[BepInProcess("EscapeFromTarkov.exe")]
[BepInDependency("com.gfl2.mainmenuoverhaul", BepInDependency.DependencyFlags.SoftDependency)]
[BepInDependency("local.gfl2.destroyerappearance", BepInDependency.DependencyFlags.SoftDependency)]
public sealed class AudioPlugin : BaseUnityPlugin
{
	public const string Id = "com.gfl2.elmoaudio";
#if FORGE_METADATA
	private const string PluginName = "pxfield-ExiliumAudio";
#else
	private const string PluginName = "Exilium • Elmo audio";
#endif

	private ConfigEntry<int> home;

	private ConfigEntry<bool> enabledSetting;

	internal ConfigEntry<bool> HoverSoundEnabled;

	internal ConfigEntry<float> MusicLoudnessScale;

	internal ConfigEntry<float> CabinAmbienceScale;

	internal Catalog Library;

	internal TarkovDisc Tarkov;

	internal NativeMix Mix;
	internal EftOutputs Outputs;

	internal MusicPlayer Player;

	internal AudioLinks Links;

	internal readonly SpeechFocus Speech = new SpeechFocus();

	private int thread;

	private int preview;

	private int homeGood;

	private string previewScope;

	private string area;

	private string mode = "native";

	private GameObject host;

	private bool dirty;

	private bool known;

	private bool prevZero;

	private bool wasRaid;

	private float inventoryAt;

	private float menuGap = -1f;

	private volatile bool rebuild;

	private EEftScreenType lastScreen;

	private bool fault;

	private int faultStreak;

	private float faultUntil;

	internal bool Ready { get; private set; }

	internal bool OnMainThread => Thread.CurrentThread.ManagedThreadId == thread;

	internal bool Active
	{
		get
		{
			if (Ready && base.isActiveAndEnabled)
			{
				return enabledSetting.Value;
			}
			return false;
		}
	}

	internal string Mode => mode;

	internal string Area => area;

	internal bool LoadingMenu
	{
		get
		{
			if (known && !(mode == "startup") && !(mode == "hideout-load"))
			{
				return Startup(Screen());
			}
			return true;
		}
	}

	internal void Changed()
	{
		dirty = true;
	}

	internal void Warn(string s)
	{
		base.Logger.LogWarning("[ElmoAudio] " + s);
	}

	internal void LoggerNote(string s)
	{
		base.Logger.LogInfo("[ElmoAudio] " + s);
	}

	internal static AudioSource MakeSource(GameObject host, AudioMixerGroup group)
	{
		if (!group)
		{
			throw new InvalidOperationException("No native mixer");
		}
		AudioSource audioSource = host.AddComponent<AudioSource>();
		audioSource.playOnAwake = false;
		audioSource.spatialBlend = 0f;
		audioSource.ignoreListenerPause = true;
		audioSource.outputAudioMixerGroup = group;
		audioSource.priority = 64;
		audioSource.dopplerLevel = 0f;
		audioSource.volume = 0f;
		return audioSource;
	}

	private void Awake()
	{
		thread = Thread.CurrentThread.ManagedThreadId;
		try
		{
			Library = Catalog.Open(Path.GetDirectoryName(base.Info.Location));
			Tarkov = new TarkovDisc(this);
			enabledSetting = base.Config.Bind("Audio", "Enabled", defaultValue: true, "Use Elmo music and bridge feedback. Volume stays under the game sound controls.");
			HoverSoundEnabled = base.Config.Bind("Audio", "HoverSoundEnabled", defaultValue: true, "Play UI hover highlight cue (1020292) when moving the cursor over bridge controls.");
			MusicLoudnessScale = base.Config.Bind("Audio", "MusicLoudnessScale", 2f,
				new ConfigDescription("Record volume on top of EFT Overall and Music. 1 = original level, 0 = mute. Applies immediately.",
					new AcceptableValueRange<float>(0f, 6f)));
			CabinAmbienceScale = base.Config.Bind("Audio", "CabinAmbienceScale", 2f,
				new ConfigDescription("Bridge ambience only. SPT 4.1.6 uses EFT Overall and Interface. 1 = original level, 0 = mute.",
					new AcceptableValueRange<float>(0f, 5f)));
			home = base.Config.Bind("Records", "Bridge", 30027, "Main menu record AudioId.");
			homeGood = Pick("bridge");
			host = new GameObject("Elmo native mix");
			host.transform.SetParent(base.transform, worldPositionStays: false);
			Mix = new NativeMix(host, Library, this);
			Outputs = new EftOutputs(this);
			Player = new MusicPlayer(this, host, Mix);
			Links = new AudioLinks(this);
			Links.Install();
			AudioSettings.OnAudioConfigurationChanged += DeviceChanged;
			Ready = true;
			ElmoMusicApi.Owner = this;
			dirty = true;
			base.Logger.LogInfo("[ElmoAudio] records " + Library.Records.Length + " / albums " + Library.Albums.Length + " / game mixer only.");
		}
		catch (Exception ex)
		{
			base.Logger.LogError("[ElmoAudio] Setup failed; retaining native sound. " + ex);
			TearDown();
		}
	}

	internal int Pick(string scope)
	{
		int value = home.Value;
		if (Library.CanSelect(scope, value))
		{
			return value;
		}
		int num = 30027;
		if (!Library.Available(num))
		{
			return 0;
		}
		return num;
	}

	internal void Failed(int id)
	{
		if (preview == id)
		{
			ClearPreview();
		}
		if (home.Value == id && homeGood != id && Library.Available(homeGood))
		{
			home.Value = homeGood;
		}
		Changed();
	}

	internal bool Select(string scope, int id)
	{
		if (!Active || !Library.CanSelect(scope, id))
		{
			return false;
		}
		ConfigEntry<int> configEntry = home;
		if (previewScope == scope)
		{
			Player.FinishPreview(scope, id);
			ClearPreview();
		}
		if (configEntry.Value == id)
		{
			return true;
		}
		try
		{
			configEntry.Value = id;
		}
		catch (Exception ex)
		{
			Warn("Could not save selection: " + ex.Message);
			return false;
		}
		Player.Forget(scope);
		Changed();
		return true;
	}

	private bool PreviewAllowed(string scope)
	{
		if (Active && scope == area && Mix.Valid)
		{
			if (!(mode == "home"))
			{
				return mode == "inventory";
			}
			return true;
		}
		return false;
	}

	internal bool Preview(string scope, int id)
	{
		if (!PreviewAllowed(scope) || !Library.CanSelect(scope, id))
		{
			return false;
		}
		previewScope = scope;
		preview = id;
		Changed();
		return true;
	}

	internal bool Cancel(string scope)
	{
		if (previewScope != scope)
		{
			return false;
		}
		ClearPreview();
		return true;
	}

	internal bool Commit(string scope)
	{
		if (previewScope == scope && preview != 0 && PreviewAllowed(scope))
		{
			return Select(scope, preview);
		}
		return false;
	}

	private void ClearPreview()
	{
		preview = 0;
		previewScope = null;
		Changed();
	}

	internal PlaybackState Snapshot(string scope)
	{
		int num = Pick(scope);
		bool flag = area == scope && Active;
		int num2 = (flag ? Player.Current : 0);
		bool flag2 = ((previewScope == scope && flag) ? preview : num) == 91000000;
		return new PlaybackState
		{
			Area = scope,
			SelectedId = num,
			SelectedTitle = Library.Title(num),
			PreviewId = ((previewScope == scope) ? preview : 0),
			Context = mode,
			Active = flag,
			CanPreview = PreviewAllowed(scope),
			PlayingId = num2,
			CurrentTitle = Library.Title(num2),
			PendingId = (flag ? Player.Pending : 0),
			Muted = (Mix.MusicZero || !Mix.Valid || flag2),
			Playing = (flag && Player.Running),
			Seconds = (flag ? Player.Elapsed : 0.0),
			Length = (flag ? Player.Duration : 0.0)
		};
	}

	private static EEftScreenType Screen()
	{
		return (EftScreenManager.Instance?.CurrentScreenController?.ScreenType).GetValueOrDefault();
	}

	private static bool HideoutWorld()
	{
		if (Singleton<GameWorld>.Instantiated)
		{
			return Singleton<GameWorld>.Instance is HideoutGameWorld;
		}
		return false;
	}

	private static bool Raid()
	{
		if (Singleton<AbstractGame>.Instantiated && Singleton<AbstractGame>.Instance.InRaid)
		{
			return !HideoutWorld();
		}
		return false;
	}

	private static bool Startup(EEftScreenType x)
	{
		if (x != EEftScreenType.Login && x != EEftScreenType.Welcome && x != EEftScreenType.ProfileLoading && x != EEftScreenType.ValidateDeviceId && x != EEftScreenType.SetNickname && x != EEftScreenType.SelectPlayerSide)
		{
			return x == EEftScreenType.RestorePassword;
		}
		return true;
	}

	private static bool HideoutPage(EEftScreenType x)
	{
		if (x != EEftScreenType.Hideout && x != EEftScreenType.HideoutAreaItemsTransfer && x != EEftScreenType.HideoutAreaMannequinEquipment)
		{
			return x == EEftScreenType.HideoutCircleOfCultists;
		}
		return true;
	}

	private static bool Trading(EEftScreenType screen)
	{
		if (screen != EEftScreenType.Trader && screen != EEftScreenType.Traders && screen != EEftScreenType.TraderDialog)
		{
			return screen == EEftScreenType.FleaMarket;
		}
		return true;
	}

	private static bool End(EEftScreenType x)
	{
		if (x != EEftScreenType.ExitStatus && x != EEftScreenType.KillList && x != EEftScreenType.SessionStatistics && x != EEftScreenType.SessionExperience)
		{
			return x == EEftScreenType.HealthTreatment;
		}
		return true;
	}

	private static bool SetupScreen(EEftScreenType x)
	{
		if (x != EEftScreenType.SelectRaidSide && x != EEftScreenType.SelectLocation && x != EEftScreenType.MapPoints && x != EEftScreenType.MatchMakerAccept && x != EEftScreenType.Insurance && x != EEftScreenType.OfflineRaid)
		{
			return x == EEftScreenType.KeyAccess;
		}
		return true;
	}

	private void SetMode(string value, string scope)
	{
		if (!(area == scope) || !(value == mode))
		{
			mode = value;
			area = scope;
			dirty = true;
			if (preview != 0 && !PreviewAllowed(previewScope))
			{
				ClearPreview();
			}
		}
	}

	private void Native(string state, bool hard = false, bool holdMenu = false)
	{
		SetMode(state, null);
		Player.Halt(keep: true, hard, holdMenu);
		Mix.Bed(on: false, dim: false, cut: true);
		if (hard)
		{
			Mix.Silence();
		}
	}

	internal void HoldForLoad(string state)
	{
		menuGap = -1f;
		Speech.Reset();
		Native(state, hard: false, Links.MenuEnabled);
	}

	private void ResolveScene()
	{
		if (!Active)
		{
			if (mode != "disabled")
			{
				Reset();
			}
			return;
		}
		if (Mix.Resolve())
		{
			Player.Halt(keep: true, dropCache: false, Mix.Claimed);
		}
		Tarkov.Sync(Mix.Menu);
		Links.PollHud();
		if (prevZero != Mix.MusicZero)
		{
			prevZero = Mix.MusicZero;
			dirty = true;
		}
		EEftScreenType eEftScreenType = Screen();
		bool enteringRaid = eEftScreenType is EEftScreenType.FinalCountdown or EEftScreenType.Reconnect or EEftScreenType.TimeHasCome;
		bool flag = enteringRaid || Raid();
		bool flag2 = eEftScreenType switch
		{
			EEftScreenType.MainMenu => !Links.BridgeActive,
			EEftScreenType.None => true,
			_ => false,
		};
		bool flag3 = Startup(eEftScreenType) || (!known && eEftScreenType switch
		{
			EEftScreenType.MainMenu => !Links.BridgeActive || Links.StartupVisible,
			EEftScreenType.None => true,
			_ => false,
		});
		bool flag4 = HideoutPage(eEftScreenType);
		if (lastScreen != eEftScreenType)
		{
			if (eEftScreenType == EEftScreenType.Inventory)
			{
				inventoryAt = Time.unscaledTime;
			}
			lastScreen = eEftScreenType;
		}
		if (!enteringRaid && (!flag || !Singleton<GameWorld>.Instantiated) && !End(eEftScreenType))
		{
			if (Links.LoadingHideout || (flag2 && (mode == "hideout-load" || mode == "hideout")))
			{
				HoldForLoad("hideout-load");
				return;
			}
			if (flag3)
			{
				known = false;
				HoldForLoad("startup");
				return;
			}
		}
		Speech.Tick(Mix, Time.unscaledDeltaTime, End(eEftScreenType) || !flag);
		if (End(eEftScreenType))
		{
			wasRaid = false;
			Native("native");
			return;
		}
		if (!flag && (flag4 || (eEftScreenType == EEftScreenType.BattleUI && HideoutWorld())))
		{
			Native("hideout", hard: false, Links.MenuEnabled && Mix.MenuFading);
			return;
		}
		if (eEftScreenType == EEftScreenType.BattleUI || flag)
		{
			if (!wasRaid)
			{
				Links.Holo = false;
				wasRaid = true;
			}
			Native("raid", hard: true);
			return;
		}
		if (!Links.MenuEnabled)
		{
			Native("native");
			return;
		}
		if (!flag2)
		{
			menuGap = -1f;
		}
		if (Trading(eEftScreenType))
		{
			// Keep the bridge player and cursor through vendors and the flea market.
			known = true;
			SetMode("trader", "bridge");
			Mix.Bed(on: false, cut: true);
			PlaySelection(0, "bridge");
			return;
		}
		if (eEftScreenType == EEftScreenType.MainMenu && Links.BridgeActive)
		{
			known = true;
			wasRaid = false;
			bool holo = Links.Holo;
			SetMode(holo ? "map" : "home", "bridge");
			Mix.Bed(on: true, holo);
			PlaySelection(holo ? 30014 : 0, holo ? "prepare" : "bridge");
			return;
		}
		if (flag2 && area == "bridge" && (mode == "home" || mode == "trader" || mode == "inventory" || mode == "utility"))
		{
			if (menuGap < 0f)
			{
				menuGap = Time.unscaledTime;
			}
			if (Time.unscaledTime - menuGap < 0.75f)
			{
				Mix.Bed(on: false);
				PlaySelection(0, "bridge");
				return;
			}
		}
		if (known && SetupScreen(eEftScreenType))
		{
			SetMode("prepare", "bridge");
			Mix.Bed(on: false);
			PlaySelection(30014, "prepare");
		}
		else if (known && eEftScreenType == EEftScreenType.Inventory)
		{
			SetMode("inventory", "bridge");
			Mix.Bed(on: false);
			PlaySelection(0, "bridge");
		}
		else if (known && area == "bridge" && eEftScreenType is
			EEftScreenType.TransferItems or EEftScreenType.EditBuild or EEftScreenType.WeaponModding or
			EEftScreenType.Handbook or EEftScreenType.EquipmentBuilds or EEftScreenType.Settings or
			EEftScreenType.OtherPlayerProfile or EEftScreenType.NewsHub or EEftScreenType.ObtainPrestige or
			EEftScreenType.ProfileEditor or EEftScreenType.DressRoom)
		{
			SetMode("utility", "bridge");
			Mix.Bed(on: false);
			PlaySelection(0, "bridge");
		}
		else
		{
			Native("native");
		}
	}

	private void PlaySelection(int forced, string bus)
	{
		int num = Pick(area);
		int num2 = ((forced != 0 && num != 91000000) ? forced : num);
		if (preview != 0 && PreviewAllowed(previewScope))
		{
			num2 = preview;
			bus = "preview";
		}
		else if (num2 == 30027 && mode == "inventory" && (Links.Refit || Time.unscaledTime - inventoryAt >= 0.6f) && Library.Available(30028))
		{
			num2 = 30028;
		}
		Player.Tick(num2, bus);
		if (num2 == 91000000 && bus == "bridge")
		{
			homeGood = num2;
		}
		if (Player.Current == num2 && Player.Running && bus == area && area == "bridge")
		{
			homeGood = Pick("bridge");
		}
	}

	private void DeviceChanged(bool deviceChanged)
	{
		rebuild = true;
	}

	private void LateUpdate()
	{
		Outputs?.Tick(rebuild);
		if (!Ready || Time.unscaledTime < faultUntil)
		{
			return;
		}
		try
		{
			if (rebuild)
			{
				rebuild = false;
				bool claimed = Mix.Claimed;
				Player.Halt(keep: true, dropCache: false, claimed);
				Speech.Reset();
				Mix.DeviceReset(claimed);
				Tarkov.Invalidate();
				Changed();
			}
			ResolveScene();
			if (dirty)
			{
				dirty = false;
				ElmoMusicApi.Notify("bridge");
			}
			faultStreak = 0;
		}
		catch (Exception ex)
		{
			if (!fault)
			{
				fault = true;
				Warn("Native handoff: " + ex);
			}
			if (++faultStreak >= 5)
			{
				Ready = false;
				Warn("Native handoff disabled after repeated failures.");
			}
			else
			{
				faultUntil = Time.unscaledTime + 2f;
			}
			try
			{
				Reset();
			}
			catch
			{
			}
			if (dirty)
			{
				dirty = false;
				try
				{
					ElmoMusicApi.Notify("bridge");
					return;
				}
				catch
				{
					return;
				}
			}
		}
	}

	private void Reset()
	{
		Speech.Reset();
		menuGap = -1f;
		preview = 0;
		previewScope = null;
		area = null;
		mode = "disabled";
		known = false;
		wasRaid = false;
		Player?.Halt(keep: true, dropCache: true);
		Mix?.Silence();
		Mix?.Release();
		dirty = true;
	}

	private void OnDisable()
	{
		if (Ready)
		{
			Reset();
		}
	}

	private void OnDestroy()
	{
		TearDown();
	}

	private void TearDown()
	{
		Ready = false;
		AudioSettings.OnAudioConfigurationChanged -= DeviceChanged;
		if (ElmoMusicApi.Owner == this)
		{
			ElmoMusicApi.Detach();
		}
		Speech.Clear();
		Links?.Dispose();
		Links = null;
		Player?.Dispose();
		Player = null;
		Outputs?.Dispose();
		Outputs = null;
		Mix?.Dispose();
		Mix = null;
		Tarkov?.Dispose();
		Tarkov = null;
		if ((bool)host)
		{
			UnityEngine.Object.Destroy(host);
		}
	}
}
