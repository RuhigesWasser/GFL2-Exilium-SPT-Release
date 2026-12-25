using System;
using System.Collections.Generic;

namespace Gfl2.MainMenu;

[Serializable]
internal sealed class BridgeManifest
{
	public string version;

	public string sceneFile;

	public string shaderBundle;

	public float[] stageWorldOffset = new float[3] { 0f, -450f, 0f };

	public float[] ambientLinear = new float[3] { 0.2474f, 0.2487f, 0.2342f };

	public float exposure = 1.04f;

	public float planarFloorLocalY = -0.955f;

	public BridgeExteriorFogDef exteriorFog;

	public BridgeReflProbeDef reflectionProbe;

	public List<BridgeReflProbeDef> reflectionProbes = new List<BridgeReflProbeDef>();

	public BridgeDirLightDef mainDirectionalLight;

	public BridgeSkyboxDef skybox;

	public BridgeCamPoseDef bridgeCamera;

	public BridgeHoloCamDef holoTableCamera;

	public BridgePoseDef adjutantPoint;

	public BridgePoseDef companionPoint;

	public Dictionary<string, string> standingProfiles;

	public float[] holoTableCenter = new float[3] { -14.338f, -0.268f, -0.019f };

	public List<BridgeEscortSlotDef> escortPoints = new List<BridgeEscortSlotDef>();

	public List<BridgeRealtimeLightDef> realtimeLights = new List<BridgeRealtimeLightDef>();
}
