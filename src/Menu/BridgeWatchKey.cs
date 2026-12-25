using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Gfl2.MainMenu;

internal sealed class BridgeWatchKey : MonoBehaviour, ICanvasRaycastFilter
{
	internal Image Arrow;

	internal TextMeshProUGUI Name;

	private float previous = -1f;

	public bool IsRaycastLocationValid(Vector2 p, Camera camera)
	{
		RectTransform rectTransform = (RectTransform)base.transform;
		if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(rectTransform, p, camera, out var localPoint))
		{
			return false;
		}
		float num = localPoint.x - rectTransform.rect.xMin;
		float num2 = rectTransform.rect.yMax - localPoint.y;
		Vector2[] button = BridgeWatchProfile.Button;
		Vector2 vector = button[^1];
		for (int i = 0; i < button.Length; i++)
		{
			Vector2 vector2 = button[i];
			if ((vector2.x - vector.x) * (num2 - vector.y) < (vector2.y - vector.y) * (num - vector.x))
			{
				return false;
			}
			vector = vector2;
		}
		return true;
	}

	internal void Illuminate(float focus, float press)
	{
		float num = Mathf.SmoothStep(0f, 1f, focus) - 0.27f * press;
		if (!(Mathf.Abs(num - previous) < 0.0001f) && (bool)Arrow)
		{
			previous = num;
			Arrow.rectTransform.anchoredPosition = new Vector2(225f, -24f - 3.2f * num);
			Arrow.color = Color.Lerp(new Color(0.75f, 0.89f, 0.91f), new Color(1f, 0.75f, 0.42f), focus);
			Name.color = Color.Lerp(new Color(0.897f, 0.968f, 0.98f), Color.white, focus);
		}
	}
}
