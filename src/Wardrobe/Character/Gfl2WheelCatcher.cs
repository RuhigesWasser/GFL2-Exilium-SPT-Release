using System;
using UnityEngine;
using UnityEngine.EventSystems;

namespace Gfl2.Destroyer;

internal sealed class Gfl2WheelCatcher : MonoBehaviour, IScrollHandler, IEventSystemHandler
{
	internal Action<int> OnStep;

	private float lockUntil;

	internal float Cooldown = 0.16f;

	public void OnScroll(PointerEventData eventData)
	{
		float y = eventData.scrollDelta.y;
		float x = eventData.scrollDelta.x;
		float num = ((Mathf.Abs(y) >= Mathf.Abs(x)) ? (0f - y) : x);
		if (!(Mathf.Abs(num) < 0.05f))
		{
			float unscaledTime = Time.unscaledTime;
			if (!(unscaledTime < lockUntil))
			{
				lockUntil = unscaledTime + Cooldown;
				OnStep?.Invoke((num > 0f) ? 1 : (-1));
			}
		}
	}
}
