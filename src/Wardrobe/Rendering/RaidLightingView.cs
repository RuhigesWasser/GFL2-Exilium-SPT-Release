using UnityEngine;

namespace Gfl2.Destroyer.Rendering;

internal readonly struct RaidLightingView
{
	internal readonly int Frame;

	internal readonly RenderTexture Coverage;

	internal readonly RenderTexture Body;

	internal readonly RenderTexture Face;

	internal readonly RenderTexture Solar;

	internal readonly bool MaterialLighting;

	internal RaidLightingView(int frame, RenderTexture coverage, CameraIllumination source)
	{
		Frame = frame;
		Coverage = coverage;
		Body = source?.Result;
		Face = source?.FlattenedResult;
		Solar = source?.ResolvedSun;
		MaterialLighting = source?.Enhanced ?? false;
	}
}
