using UnityEngine;
using UnityEngine.UI;

namespace Gfl2.Destroyer;

internal sealed class CameraWindow
{
	private static readonly Vector3[] corners = new Vector3[4];

	private RawImage owner;

	private Rect source;

	private Rect applied;

	private bool overridden;

	private bool cropped;

	private bool align;

	private Rect crop;

	private Rect bounds;

	private Rect viewport;

	internal Vector2 Measure(RawImage image, out Rect uv)
	{
		if (owner != image)
		{
			Restore();
			owner = image;
		}
		if (!overridden || image.uvRect != applied)
		{
			source = image.uvRect;
			overridden = false;
		}
		uv = source;
		Canvas canvas = image.canvas;
		if ((bool)canvas)
		{
			canvas = canvas.rootCanvas;
		}
		Camera cam = (((bool)canvas && canvas.renderMode != RenderMode.ScreenSpaceOverlay) ? canvas.worldCamera : null);
		image.rectTransform.GetWorldCorners(corners);
		Vector2 position = RectTransformUtility.WorldToScreenPoint(cam, corners[0]);
		Vector2 vector = RectTransformUtility.WorldToScreenPoint(cam, corners[2]);
		Vector2 vector2 = new Vector2(Mathf.Abs(vector.x - position.x), Mathf.Abs(vector.y - position.y));
		bounds = new Rect(position, vector2);
		viewport = bounds;
		align = (cropped = false);
		if (vector2.x < 16f || vector2.y < 16f || !canvas || canvas.renderMode == RenderMode.WorldSpace || vector.x <= position.x || vector.y <= position.y || source != new Rect(0f, 0f, 1f, 1f))
		{
			return vector2;
		}
		Vector2 vector3 = RectTransformUtility.WorldToScreenPoint(cam, corners[1]);
		if (Mathf.Abs(vector3.x - position.x) > 0.05f || Mathf.Abs(vector3.y - vector.y) > 0.05f)
		{
			return vector2;
		}
		align = true;
		Rect pixelRect = canvas.pixelRect;
		if (pixelRect.width < 640f || pixelRect.height < 360f || (vector2.x <= pixelRect.width + 16f && vector2.y <= pixelRect.height + 16f))
		{
			return vector2;
		}
		Rect rect = Rect.MinMaxRect(Mathf.Max(position.x, pixelRect.xMin - 4f), Mathf.Max(position.y, pixelRect.yMin - 4f), Mathf.Min(vector.x, pixelRect.xMax + 4f), Mathf.Min(vector.y, pixelRect.yMax + 4f));
		if (rect.width < 64f || rect.height < 64f || rect.width * rect.height > vector2.x * vector2.y * 0.94f)
		{
			return vector2;
		}
		viewport = rect;
		cropped = true;
		crop = new Rect((rect.x - position.x) / vector2.x, (rect.y - position.y) / vector2.y, rect.width / vector2.x, rect.height / vector2.y);
		return rect.size;
	}

	internal void Present(Camera camera, int width, int height)
	{
		Rect rect = source;
		if (cropped)
		{
			camera.aspect = bounds.width / bounds.height;
			camera.ResetProjectionMatrix();
			Matrix4x4 projectionMatrix = camera.projectionMatrix;
			projectionMatrix.SetRow(0, (projectionMatrix.GetRow(0) + (1f - 2f * crop.center.x) * projectionMatrix.GetRow(3)) / crop.width);
			projectionMatrix.SetRow(1, (projectionMatrix.GetRow(1) + (1f - 2f * crop.center.y) * projectionMatrix.GetRow(3)) / crop.height);
			camera.projectionMatrix = projectionMatrix;
			rect = new Rect((0f - crop.x) / crop.width, (0f - crop.y) / crop.height, 1f / crop.width, 1f / crop.height);
		}
		if (align && Mathf.Abs(2f * viewport.width - (float)width) < 0.55f && Mathf.Abs(2f * viewport.height - (float)height) < 0.55f)
		{
			rect = new Rect((2f * bounds.x - Mathf.Round(2f * viewport.x)) / (float)width, (2f * bounds.y - Mathf.Round(2f * viewport.y)) / (float)height, 2f * bounds.width / (float)width, 2f * bounds.height / (float)height);
		}
		applied = rect;
		overridden = applied != source;
		if ((bool)owner && owner.uvRect != rect)
		{
			owner.uvRect = rect;
			if (owner.isActiveAndEnabled)
			{
				owner.Rebuild(CanvasUpdate.PreRender);
			}
		}
	}

	internal void End(Camera camera)
	{
		if (cropped && (bool)camera)
		{
			camera.ResetAspect();
			camera.ResetProjectionMatrix();
		}
		cropped = false;
	}

	internal void Restore()
	{
		if (overridden && (bool)owner && owner.uvRect == applied)
		{
			owner.uvRect = source;
		}
		overridden = false;
		owner = null;
	}
}
