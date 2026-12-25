using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BepInEx.Logging;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Gfl2.ElmoAudio;

internal sealed class RecordPanel : MonoBehaviour
{
	private static RecordPanel current;

	private string area;

	private BridgeRecords.Album[] cds;

	private BridgeRecords.State state;

	private RectTransform page;

	private RectTransform left;

	private RectTransform right;

	private RectTransform albums;

	private RectTransform tracks;

	private RectTransform dots;

	private ScrollRect list;

	private Text title;

	private Text now;

	private readonly List<GameObject> lines = new List<GameObject>();

	private readonly List<GameObject> markers = new List<GameObject>();

	private readonly List<Animator> vinyl = new List<Animator>();

	private int index = -1;

	private bool closing;

	private bool dirty;

	private bool wasVisible;

	private float targetY;

	private float dragY;

	private float startY;

	private CursorLockMode wasLock;

	private bool dragging;

	private float stride;

	private int scrollTo = -1;

	internal static bool Opened => current;

	internal static bool InBridge
	{
		get
		{
			if ((bool)current)
			{
				return current.area == "bridge";
			}
			return false;
		}
	}

	internal static float CloseTime { get; private set; } = -10f;

	internal static bool Closing => Time.unscaledTime - CloseTime < 0.24f;

	internal static RecordPanel Current => current;

	private static T Find<T>(Transform parent, string path) where T : Component
	{
		Transform transform = parent.Find(path);
		T obj = (transform ? transform.GetComponent<T>() : null);
		if (!obj)
		{
			throw new InvalidDataException("Missing music binding " + path + " " + typeof(T).Name);
		}
		return obj;
	}

	private static void Stretch(RectTransform r)
	{
		r.anchorMin = Vector2.zero;
		r.anchorMax = Vector2.one;
		r.offsetMin = Vector2.zero;
		r.offsetMax = Vector2.zero;
	}

	private static Button ButtonFor(GameObject host, Action click)
	{
		Button obj = host.GetComponent<Button>() ?? host.AddComponent<Button>();
		obj.transition = Selectable.Transition.None;
		obj.navigation = new Navigation
		{
			mode = Navigation.Mode.None
		};
		Graphic graphic = host.GetComponent<Graphic>();
		if (!graphic)
		{
			Image image = host.AddComponent<Image>();
			image.color = Color.clear;
			graphic = image;
		}
		graphic.raycastTarget = true;
		obj.targetGraphic = graphic;
		obj.onClick.AddListener(delegate
		{
			click();
		});
		return obj;
	}

	internal static Action AttachBridge(RectTransform mount)
	{
		if (!mount || !BridgeRecords.Available)
		{
			return null;
		}
		RectTransform entry = BridgeRecords.Spawn("button", mount);
		RectTransform rectTransform = entry;
		RectTransform rectTransform2 = entry;
		Vector2 vector = (entry.pivot = new Vector2(0.5f, 0.5f));
		Vector2 anchorMin = (rectTransform2.anchorMax = vector);
		rectTransform.anchorMin = anchorMin;
		entry.anchoredPosition = Vector2.zero;
		float value = Mathf.Min(mount.rect.width / entry.sizeDelta.x, mount.rect.height / entry.sizeDelta.y);
		entry.localScale = Vector3.one * Mathf.Clamp(value, 0.1f, 1f);
		Text label = Find<Text>(entry, "Root/GrpMaskText/Text_Name");
		Refresh("bridge");
		ButtonFor(entry.gameObject, delegate
		{
			AudioLinks.PanelCue(1020103);
			Open("bridge");
		});
		BridgeRecords.Changed += Refresh;
		return delegate
		{
			BridgeRecords.Changed -= Refresh;
			if ((bool)entry)
			{
				UnityEngine.Object.Destroy(entry.gameObject);
			}
		};
		void Refresh(string zone)
		{
			if (!(zone != "bridge") && (bool)label)
			{
				label.text = BridgeRecords.Read(zone)?.SelectedTitle ?? string.Empty;
			}
		}
	}

	internal static bool Open(string area)
	{
		if (area != "bridge")
		{
			return false;
		}
		if ((bool)current || Closing || (area != "bridge" && area != "lounge"))
		{
			return false;
		}
		GameObject gameObject = null;
		try
		{
			BridgeRecords.Album[] array = BridgeRecords.Library(area);
			BridgeRecords.State state = BridgeRecords.Read(area);
			if (array.Length == 0 || state == null)
			{
				return false;
			}
			gameObject = new GameObject("Elmo.Music." + area, typeof(RectTransform));
			gameObject.SetActive(value: false);
			UnityEngine.Object.DontDestroyOnLoad(gameObject);
			Canvas canvas = gameObject.AddComponent<Canvas>();
			canvas.renderMode = RenderMode.ScreenSpaceOverlay;
			canvas.sortingOrder = 31900;
			CanvasScaler canvasScaler = gameObject.AddComponent<CanvasScaler>();
			canvasScaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
			canvasScaler.referenceResolution = new Vector2(1600f, 900f);
			canvasScaler.matchWidthOrHeight = 0.5f;
			gameObject.AddComponent<GraphicRaycaster>();
			RecordPanel recordPanel = gameObject.AddComponent<RecordPanel>();
			recordPanel.Init(area, array, state, canvas);
			current = recordPanel;
			recordPanel.wasLock = Cursor.lockState;
			recordPanel.wasVisible = Cursor.visible;
			BridgeRecords.Changed += recordPanel.Mark;
			gameObject.SetActive(value: true);
			recordPanel.dirty = true;
			recordPanel.Unlock();
			AudioLinks.PanelCue(1020030);
			return true;
		}
		catch (Exception ex)
		{
			if ((bool)gameObject)
			{
				UnityEngine.Object.Destroy(gameObject);
			}
			BepInEx.Logging.Logger.CreateLogSource("Bridge records")?.LogError("[RecordPanel] " + ex);
			return false;
		}
	}

	private void Init(string zone, BridgeRecords.Album[] library, BridgeRecords.State first, Canvas canvas)
	{
		area = zone;
		cds = library;
		state = first;
		if (!EventSystem.current)
		{
			new GameObject("Events", typeof(EventSystem), typeof(StandaloneInputModule)).transform.SetParent(base.transform, worldPositionStays: false);
		}
		page = BridgeRecords.Spawn("music", base.transform);
		Stretch(page);
		left = Find<RectTransform>(page, "Root/GrpContent/GrpLeft");
		right = Find<RectTransform>(page, "Root/GrpContent/GrpRight");
		title = Find<Text>(left, "GrpDecoCDTop/GrpName/Text_MusicName");
		now = Find<Text>(right, "GrpTop/Text_Music");
		Find<Text>(left, "GepTitle/TitleText").text = "背景音乐选择";
		left.Find("GrpText").gameObject.SetActive(value: false);
		Transform transform = page.Find("Root/GrpTop/GrpTopLeftBtn");
		transform.Find("BtnDescription").gameObject.SetActive(value: false);
		string[] array = new string[2] { "BtnBack", "BtnHome" };
		foreach (string text in array)
		{
			RectTransform rectTransform = BridgeRecords.Spawn("topbutton", transform.Find(text));
			Stretch(rectTransform);
			rectTransform.GetComponentsInChildren<Image>(includeInactive: true).First((Image r) => r.name == "IconNor").sprite = BridgeRecords.Art(text);
			ButtonFor(rectTransform.gameObject, Close);
		}
		RectTransform rectTransform2 = Find<RectTransform>(left, "GrpList/Viewport");
		albums = Find<RectTransform>(rectTransform2, "Content");
		VerticalLayoutGroup component = albums.GetComponent<VerticalLayoutGroup>();
		rectTransform2.gameObject.AddComponent<RectMask2D>().softness = new Vector2Int(0, 96);
		rectTransform2.gameObject.AddComponent<RecordScroll>().owner = this;
		Image image = rectTransform2.GetComponent<Image>() ?? rectTransform2.gameObject.AddComponent<Image>();
		if (!image.sprite && !image.materialForRendering.name.Contains("Fx"))
		{
			image.color = Color.clear;
		}
		image.raycastTarget = true;
		dots = Find<RectTransform>(left, "GrpDotList/Content");
		GameObject gameObject = dots.Find("ImgDot").gameObject;
		gameObject.SetActive(value: false);
		for (int num = 0; num < cds.Length; num++)
		{
			int n = num;
			RectTransform rectTransform3 = BridgeRecords.Spawn("disc", albums);
			Image image2 = Find<Image>(rectTransform3, "Root/Img_CD");
			image2.sprite = BridgeRecords.Art(cds[n].CoverKey);
			image2.raycastTarget = true;
			LayoutElement component2 = rectTransform3.GetComponent<LayoutElement>();
			stride = component2.preferredHeight + component.spacing;
			vinyl.Add(Find<Animator>(rectTransform3, "Root"));
			ButtonFor(image2.gameObject, delegate
			{
				if (n != index)
				{
					Browse(n);
				}
			});
			GameObject gameObject2 = UnityEngine.Object.Instantiate(gameObject, dots.transform, worldPositionStays: false);
			gameObject2.SetActive(value: true);
			markers.Add(gameObject2);
			ButtonFor(gameObject2, delegate
			{
				Browse(n);
			});
		}
		list = Find<ScrollRect>(right, "GrpList");
		tracks = Find<RectTransform>(list.transform, "Viewport/Content");
		list.content = tracks;
		list.viewport = (RectTransform)tracks.parent;
		list.horizontal = false;
		list.vertical = true;
		list.scrollSensitivity = 48f;
		VerticalLayoutGroup verticalLayoutGroup = tracks.gameObject.AddComponent<VerticalLayoutGroup>();
		verticalLayoutGroup.padding = new RectOffset(10, 10, 4, 4);
		verticalLayoutGroup.spacing = 14f;
		bool flag = (verticalLayoutGroup.childForceExpandWidth = true);
		bool childControlWidth = (verticalLayoutGroup.childControlHeight = flag);
		verticalLayoutGroup.childControlWidth = childControlWidth;
		verticalLayoutGroup.childForceExpandHeight = false;
		(tracks.GetComponent<ContentSizeFitter>() ?? tracks.gameObject.AddComponent<ContentSizeFitter>()).verticalFit = ContentSizeFitter.FitMode.PreferredSize;
		int b = Array.FindIndex(cds, (BridgeRecords.Album a) => a.Tracks.Any((BridgeRecords.Track q) => q.AudioId == state.SelectedId));
		Browse(Mathf.Max(0, b), instant: true);
	}

	private void Mark(string zone)
	{
		if (zone == area)
		{
			dirty = true;
		}
	}

	private void Refresh()
	{
		BridgeRecords.State state = BridgeRecords.Read(area);
		if (state != null)
		{
			this.state = state;
		}
		dirty = false;
		if (!now || index < 0)
		{
			return;
		}
		now.text = "正在播放 - <color=#FFAD00>" + this.state.SelectedTitle + "</color>";
		for (int i = 0; i < vinyl.Count; i++)
		{
			bool flag = cds[i].Tracks.Any((BridgeRecords.Track x) => x.AudioId == this.state.SelectedId);
			vinyl[i].SetBool("Play", flag);
			if (i == index)
			{
				left.Find("GrpDecoCD/GrpPlaying").gameObject.SetActive(flag);
			}
		}
		BridgeRecords.Track[] array = cds[index].Tracks;
		for (int num = 0; num < array.Length; num++)
		{
			Transform obj = lines[num].transform;
			bool flag2 = array[num].AudioId == this.state.SelectedId;
			Find<Animator>(obj, "Root").SetBool("Sel", flag2);
			obj.Find("Root/GrpState/Trans_GrpPlaying").gameObject.SetActive(flag2);
			obj.Find("Root/GrpState/Trans_Line").gameObject.SetActive(flag2);
			obj.Find("Root/GrpState/Trans_BtnPlay/Trans_ImgStart").gameObject.SetActive(!flag2);
		}
	}

	internal void Browse(int n, bool instant = false)
	{
		n = Mathf.Clamp(n, 0, cds.Length - 1);
		dragging = false;
		targetY = ((float)n - (float)(cds.Length - 1) * 0.5f) * stride;
		if (instant)
		{
			albums.anchoredPosition = new Vector2(0f, targetY);
		}
		if (n == index)
		{
			return;
		}
		if (!instant)
		{
			AudioLinks.PanelCue(1020294);
		}
		index = n;
		title.text = cds[n].Title;
		for (int i = 0; i < markers.Count; i++)
		{
			Transform obj = markers[i].transform;
			obj.Find("Trans_Select").gameObject.SetActive(i == n);
			obj.Find("Trans_Normal").gameObject.SetActive(i != n);
		}
		BridgeRecords.Track[] array = cds[n].Tracks;
		for (int j = 0; j < array.Length; j++)
		{
			int k = j;
			if (j >= lines.Count)
			{
				RectTransform rectTransform = BridgeRecords.Spawn("track", tracks);
				rectTransform.GetComponent<LayoutElement>().preferredHeight = 86f;
				ButtonFor(rectTransform.Find("Root/GrpState/Trans_BtnPlay").gameObject, delegate
				{
					Choose(k);
				});
				ButtonFor(rectTransform.gameObject, delegate
				{
					Choose(k);
				});
				lines.Add(rectTransform.gameObject);
			}
			GameObject obj2 = lines[j];
			obj2.SetActive(value: true);
			Find<Text>(obj2.transform, "Root/Text_Number").text = array[j].Slot.ToString("D2");
			Find<Text>(obj2.transform, "Root/GrpInfo/Text_Name").text = array[j].Title;
		}
		for (int num = array.Length; num < lines.Count; num++)
		{
			lines[num].SetActive(value: false);
		}
		scrollTo = Mathf.Max(0, Array.FindIndex(array, (BridgeRecords.Track y) => y.AudioId == state.SelectedId));
		if (base.gameObject.activeInHierarchy)
		{
			Refresh();
		}
	}

	internal void Choose(int slot)
	{
		if (index >= 0 && slot >= 0 && slot < cds[index].Tracks.Length)
		{
			BridgeRecords.Track track = cds[index].Tracks[slot];
			AudioLinks.PanelCue(track.Available ? 1020020 : 1020004);
			if (track.Available && track.AudioId != state.SelectedId && BridgeRecords.Select(area, track.AudioId))
			{
				Refresh();
			}
		}
	}

	internal void Wheel(float y)
	{
		if (y != 0f)
		{
			Browse(index + ((y < 0f) ? 1 : (-1)));
		}
	}

	internal void Drag(int phase, float y)
	{
		if (phase == 0)
		{
			dragging = true;
			dragY = y;
			startY = albums.anchoredPosition.y;
		}
		else if (dragging)
		{
			float num = Mathf.Clamp(startY + (y - dragY) / GetComponent<Canvas>().scaleFactor, (float)(-(cds.Length - 1)) * 0.5f * stride, (float)(cds.Length - 1) * 0.5f * stride);
			albums.anchoredPosition = new Vector2(0f, num);
			if (phase == 2)
			{
				Browse(Mathf.RoundToInt(num / stride + (float)(cds.Length - 1) * 0.5f));
			}
		}
	}

	private void Unlock()
	{
		Cursor.lockState = CursorLockMode.None;
		Cursor.visible = true;
	}

	private void LateUpdate()
	{
		if (current != this)
		{
			return;
		}
		Unlock();
		if (closing)
		{
			return;
		}
		if (Input.GetKeyDown(KeyCode.Escape))
		{
			Close();
			return;
		}
		if (dirty)
		{
			Refresh();
		}
		if (!dragging)
		{
			float num = Mathf.Lerp(albums.anchoredPosition.y, targetY, 1f - Mathf.Exp(-13f * Time.unscaledDeltaTime));
			albums.anchoredPosition = new Vector2(0f, (Mathf.Abs(num - targetY) < 0.02f) ? targetY : num);
		}
		if (scrollTo >= 0)
		{
			LayoutRebuilder.ForceRebuildLayoutImmediate(tracks);
			float num2 = tracks.rect.height - list.viewport.rect.height;
			list.StopMovement();
			list.verticalNormalizedPosition = ((num2 > 0.01f) ? (1f - Mathf.Clamp01((float)scrollTo * 100f / num2)) : 1f);
			scrollTo = -1;
		}
	}

	internal static void Close()
	{
		if ((bool)current)
		{
			current.Dismiss();
		}
	}

	private void Dismiss()
	{
		if (!closing)
		{
			closing = true;
			BridgeRecords.Changed -= Mark;
			CloseTime = Time.unscaledTime;
			if (current == this)
			{
				current = null;
				Cursor.lockState = wasLock;
				Cursor.visible = wasVisible;
			}
			AudioLinks.PanelCue(1020029);
			DeckUI.Play(page?.Find("Root")?.GetComponent<Animator>(), "FadeOut");
			base.gameObject.AddComponent<DeckTween>().Begin(1f, 0f, 0.22f, Vector2.zero, delegate
			{
				UnityEngine.Object.Destroy(base.gameObject);
			});
			BridgeRecords.Cancel(area);
		}
	}

	private void OnDestroy()
	{
		BridgeRecords.Changed -= Mark;
		if (!(current != this))
		{
			current = null;
			if (!closing)
			{
				Cursor.lockState = wasLock;
				Cursor.visible = wasVisible;
				BridgeRecords.Cancel(area);
			}
		}
	}
}
