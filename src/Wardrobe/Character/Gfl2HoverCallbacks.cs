using System;
using UnityEngine;
using UnityEngine.EventSystems;

namespace Gfl2.Destroyer;

internal sealed class Gfl2HoverCallbacks : MonoBehaviour, IPointerEnterHandler, IEventSystemHandler, IPointerExitHandler
{
	internal Action OnEnter;

	internal Action OnExit;

	private bool hovered;

	public void OnPointerEnter(PointerEventData eventData)
	{
		if (!hovered)
		{
			hovered = true;
			OnEnter?.Invoke();
		}
	}

	public void OnPointerExit(PointerEventData eventData)
	{
		if (hovered)
		{
			hovered = false;
			OnExit?.Invoke();
		}
	}

	private void OnDisable()
	{
		if (hovered)
		{
			hovered = false;
			OnExit?.Invoke();
		}
	}
}
