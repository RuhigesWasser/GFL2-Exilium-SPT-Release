using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Gfl2.MainMenu;

internal sealed class OpticalButton : MonoBehaviour, IPointerEnterHandler, IEventSystemHandler, IPointerExitHandler, IPointerDownHandler, IPointerUpHandler, ICanvasRaycastFilter, ISelectHandler, IDeselectHandler
{
	internal RectTransform Rect;

	internal Button Button;

	internal Graphic Light;

	internal Graphic Icon;

	internal Graphic Switch;

	internal float Force;

	internal float Pressed;

	internal float Flash = 1f;

	internal BridgeDiffraction Film;

	internal BridgeWatchKey Watch;

	internal Graphic WarmEdge;

	internal BridgeSheet Sheet;

	private Vector2 last;

	private Vector2 previousPointer;

	private bool tracking;

	private int eventFrame;

	private bool inside;

	private bool down;

	private bool focus;

	private Camera ui;

	private Color cold;

	internal bool OverGlass { get; private set; }

	internal Vector2 GlassPoint { get; private set; }

	internal void Init(Button button, Graphic light, Graphic icon, Graphic indicator)
	{
		Button = button;
		Rect = (RectTransform)button.transform;
		Light = light;
		Icon = icon;
		Switch = indicator;
		if ((bool)Icon)
		{
			cold = Icon.color;
		}
		Apply();
	}

	public bool IsRaycastLocationValid(Vector2 point, Camera camera)
	{
		if (Film != null)
		{
			if (At(point, camera, out var p))
			{
				return Film.Contains(p);
			}
			return false;
		}
		return true;
	}

	private bool At(Vector2 screen, Camera camera, out Vector2 p)
	{
		p = Vector2.zero;
		if (Sheet != null && Sheet.Ready)
		{
			return Sheet.Intersect(screen, out p);
		}
		if (!Rect || Film == null || !RectTransformUtility.ScreenPointToLocalPointInRectangle(Rect, screen, camera, out var localPoint))
		{
			return false;
		}
		Rect rect = Rect.rect;
		if (rect.width <= 0f || rect.height <= 0f)
		{
			return false;
		}
		p = new Vector2((localPoint.x - rect.xMin) * Film.Size.x / rect.width, (rect.yMax - localPoint.y) * Film.Size.y / rect.height);
		return true;
	}

	private void Sweep(Vector2 point, bool press = false)
	{
		if (!At(point, ui, out var p) || (!press && tracking && (point - previousPointer).sqrMagnitude < 0.12f && Film.Contains(p)))
		{
			return;
		}
		previousPointer = point;
		bool flag = Film.Contains(p);
		if (flag && OverGlass)
		{
			GlassPoint = point;
		}
		if (press && flag)
		{
			Film.Stamp(p, p, press: true);
		}
		else if (tracking)
		{
			if ((p - last).sqrMagnitude < 1.5f && flag)
			{
				return;
			}
			Film.Stamp(last, p, press: false);
		}
		else if (flag)
		{
			Film.Stamp(p, p, press: false);
		}
		last = p;
		tracking = flag;
	}

	public void OnPointerEnter(PointerEventData ev)
	{
		if (Film != null && ev.button == PointerEventData.InputButton.Left)
		{
			OverGlass = true;
			GlassPoint = ev.position;
		}
		if ((bool)Button && Button.IsInteractable())
		{
			inside = true;
			ui = ev.enterEventCamera;
			eventFrame = Time.frameCount;
			tracking = false;
			if (Film != null && ev.delta.sqrMagnitude > 0.5f && At(ev.position - ev.delta, ui, out var p))
			{
				last = p;
				previousPointer = ev.position - ev.delta;
				tracking = true;
			}
			Sweep(ev.position);
		}
	}

	public void OnPointerExit(PointerEventData ev)
	{
		OverGlass = false;
		if (inside && tracking)
		{
			Sweep(ev.position);
		}
		tracking = (inside = (down = false));
	}

	public void OnPointerDown(PointerEventData ev)
	{
		if (ev.button == PointerEventData.InputButton.Left && (bool)Button && Button.IsInteractable())
		{
			ui = ev.pressEventCamera;
			eventFrame = Time.frameCount;
			Sweep(ev.position, press: true);
			down = true;
			Flash = 0f;
			Pressed = 1f;
			Apply();
		}
	}

	public void OnPointerUp(PointerEventData ev)
	{
		down = false;
	}

	public void OnSelect(BaseEventData ev)
	{
		if (!(ev is PointerEventData))
		{
			focus = true;
		}
	}

	public void OnDeselect(BaseEventData ev)
	{
		focus = false;
	}

	internal void ClearFilm()
	{
		OverGlass = (tracking = (inside = (focus = (down = false))));
		Force = (Pressed = 0f);
		Flash = 1f;
		Film?.Reset();
		Apply();
	}

	private void OnDisable()
	{
		ClearFilm();
	}

	private void OnDestroy()
	{
		Film?.Release();
		Film = null;
		Sheet?.Release();
		Sheet = null;
	}

	private void Apply()
	{
		if ((bool)Watch)
		{
			Watch.Illuminate(Force, Pressed);
		}
		if ((bool)WarmEdge)
		{
			WarmEdge.color = new Color(1f, 1f, 1f, Mathf.Max(Pressed, Mathf.Lerp(0.38f, 1f, Force)));
		}
		if ((bool)Light)
		{
			Light.color = new Color(1f, 1f, 1f, Mathf.Max(Force * ((Film != null) ? 0.47f : 0.94f), Pressed));
		}
		if ((bool)Switch)
		{
			Switch.color = Color.Lerp(new Color(1f, 0.94f, 0.88f, 0.88f), Color.white, Force);
		}
		if ((bool)Icon)
		{
			Icon.color = Color.Lerp(cold, Color.white, Force);
			Icon.rectTransform.localScale = Vector3.one * (1f + 0.061f * Force - 0.09f * Pressed);
		}
	}

	private void Update()
	{
		if (!Button)
		{
			return;
		}
		bool flag = (inside || focus) && Button.IsInteractable();
		if (!flag && Force == 0f && Pressed == 0f && Flash >= 1f && (Film == null || !Film.Active))
		{
			return;
		}
		float num = Mathf.Min(0.067f, Time.unscaledDeltaTime);
		if (Film != null)
		{
			if (inside && flag && Input.mousePresent && eventFrame != Time.frameCount)
			{
				Sweep(Input.mousePosition);
			}
			Film.Advance(num);
		}
		Force = Mathf.MoveTowards(Force, flag ? 1f : 0f, num * (flag ? 7.8f : 5.2f));
		Pressed = Mathf.MoveTowards(Pressed, (down && flag) ? 1 : 0, num * 9f);
		Flash = Mathf.Min(1f, Flash + num * 2.8f);
		Apply();
	}
}
