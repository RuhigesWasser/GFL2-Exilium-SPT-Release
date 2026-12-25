using UnityEngine;

namespace Gfl2.MainMenu;

internal sealed class BridgeCameraLightingGuard : MonoBehaviour
{
	public BridgeSceneStage Owner;

	private Vector4 _prevMainLightPos;

	private Vector4 _prevMainLightCol;

	private Vector4 _prevAddCount;

	internal static readonly int MainLightPosId = Shader.PropertyToID("_MainLightPosition");

	internal static readonly int MainLightColId = Shader.PropertyToID("_MainLightColor");

	internal static readonly int AddCountId = Shader.PropertyToID("_AdditionalLightsCount");

	internal static readonly int AddPosId = Shader.PropertyToID("_AdditionalLightsPosition");

	internal static readonly int AddColId = Shader.PropertyToID("_AdditionalLightsColor");

	internal static readonly int AddAttenId = Shader.PropertyToID("_AdditionalLightsAttenuation");

	internal static readonly int AddSpotId = Shader.PropertyToID("_AdditionalLightsSpotDir");

	private void OnPreCull()
	{
		if (!(Owner == null))
		{
			_prevMainLightPos = Shader.GetGlobalVector(MainLightPosId);
			_prevMainLightCol = Shader.GetGlobalVector(MainLightColId);
			_prevAddCount = Shader.GetGlobalVector(AddCountId);
			Owner.UploadLightsToGlobalRegisters(includeBoxProjection: true);
			Owner.PlanarReflection?.RenderForStageCamera(Owner.StageCamera);
			Owner.UpdateContact();
			Owner.UploadLightsToGlobalRegisters(includeBoxProjection: true);
		}
	}

	private void OnPostRender()
	{
		Shader.SetGlobalVector(MainLightPosId, _prevMainLightPos);
		Shader.SetGlobalVector(MainLightColId, _prevMainLightCol);
		Shader.SetGlobalVector(AddCountId, _prevAddCount);
	}
}
