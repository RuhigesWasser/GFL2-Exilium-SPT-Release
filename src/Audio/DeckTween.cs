using System;
using UnityEngine;

namespace Gfl2.ElmoAudio;

internal sealed class DeckTween : MonoBehaviour
{
	private CanvasGroup opacity;

	private RectTransform box;

	private float elapsed;

	private float duration;

	private float from;

	private float to;

	private Vector2 home;

	private Vector2 offset;

	private Action done;

	internal void Begin(float a, float b, float seconds, Vector2 shift, Action end)
	{
		box = (RectTransform)base.transform;
		home = box.anchoredPosition;
		opacity = GetComponent<CanvasGroup>() ?? base.gameObject.AddComponent<CanvasGroup>();
		opacity.alpha = (from = a);
		to = b;
		elapsed = 0f;
		duration = seconds;
		offset = shift;
		done = end;
		base.enabled = true;
		if (b <= 0f)
		{
			opacity.blocksRaycasts = false;
		}
	}

	private void LateUpdate()
	{
		if (!opacity || !box)
		{
			base.enabled = false;
			return;
		}
		elapsed += Time.unscaledDeltaTime;
		float num = Mathf.Clamp01(elapsed / Mathf.Max(0.01f, duration));
		num = 1f - Mathf.Pow(1f - num, 3f);
		float num2 = Mathf.Lerp(from, to, num);
		opacity.alpha = num2;
		if (offset != Vector2.zero)
		{
			box.anchoredPosition = home + offset * (1f - num2);
		}
		if (elapsed >= duration)
		{
			base.enabled = false;
			Action action = done;
			done = null;
			action?.Invoke();
		}
	}
}
