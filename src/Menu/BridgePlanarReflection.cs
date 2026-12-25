using System;
using System.Collections.Generic;
using UnityEngine;

namespace Gfl2.MainMenu;

internal sealed class BridgePlanarReflection : MonoBehaviour
{
	private sealed class Pane
	{
		public MeshRenderer Card;

		public Vector3 Point;

		public Vector3 Normal;

		public Bounds Opening;

		public RenderTexture Image;

		public Vector3 Position;

		public Quaternion Rotation;

		public float Fov;

		public float Aspect;

		public float TimeStamp;

		public bool Valid;

		public bool WasVisible;
	}

	private static readonly int DissolveTexId = Shader.PropertyToID("_DissolveTex");

	private static readonly int DissolveTexStId = Shader.PropertyToID("_DissolveTex_ST");

	private static readonly int DissolveIntensityId = Shader.PropertyToID("_DissolveIntensity");

	private Transform _stageRoot;

	private float _planarFloorLocalY = -0.955f;

	private MeshRenderer _skyDomeRenderer;

	private readonly List<BridgeFloorMaterialEntry> _floorMaterials = new List<BridgeFloorMaterialEntry>();

	private Camera _reflCam;

	private RenderTexture _rt;

	private int _rtW;

	private int _rtH;

	private bool _isRendering;

	private bool _hasRendered;

	private Pane[] _glass;

	private BridgeSceneStage _owner;

	private bool _glassFailed;

	private readonly Plane[] _cameraPlanes = new Plane[6];

	private static readonly int Mirror = Shader.PropertyToID("_BumpMap");

	private static readonly int MirrorParams = Shader.PropertyToID("_BumpMap_ST");

	public void Init(Transform stageRoot, float planarFloorLocalY, List<BridgeFloorMaterialEntry> floorMaterials, MeshRenderer skyDomeRenderer)
	{
		_stageRoot = stageRoot;
		_planarFloorLocalY = planarFloorLocalY;
		_skyDomeRenderer = skyDomeRenderer;
		_floorMaterials.Clear();
		if (floorMaterials != null)
		{
			_floorMaterials.AddRange(floorMaterials);
		}
		GameObject gameObject = new GameObject("ElmoBridgePlanarReflCam");
		gameObject.layer = 28;
		gameObject.transform.SetParent(base.transform, worldPositionStays: false);
		_reflCam = gameObject.AddComponent<Camera>();
		_reflCam.enabled = false;
		_reflCam.renderingPath = RenderingPath.Forward;
		_reflCam.allowHDR = false;
		_reflCam.allowMSAA = true;
		_reflCam.useOcclusionCulling = false;
		_reflCam.clearFlags = CameraClearFlags.Color;
		_reflCam.backgroundColor = new Color(0.06f, 0.08f, 0.1f, 1f);
		_reflCam.cullingMask = 268435456;
	}

	public void RenderForStageCamera(Camera srcCam)
	{
		if (_isRendering || srcCam == null || _reflCam == null || _stageRoot == null || _floorMaterials.Count == 0 || !base.gameObject.activeInHierarchy)
		{
			return;
		}
		float num = _stageRoot.position.y + _planarFloorLocalY;
		if (!base.enabled || srcCam.transform.position.y <= num + 0.08f || srcCam.transform.forward.y > 0.38f)
		{
			SetFloorPlanarState(0f, num);
			return;
		}
		_isRendering = true;
		bool invertCulling = GL.invertCulling;
		bool flag = _skyDomeRenderer != null && _skyDomeRenderer.enabled;
		try
		{
			EnsureRT(srcCam);
			SetFloorPlanarState(0f, num);
			if (flag)
			{
				_skyDomeRenderer.enabled = false;
			}
			_reflCam.fieldOfView = srcCam.fieldOfView;
			_reflCam.aspect = ((srcCam.aspect > 0.1f) ? srcCam.aspect : 1.7777778f);
			_reflCam.nearClipPlane = Mathf.Max(0.1f, srcCam.nearClipPlane * 0.5f);
			_reflCam.farClipPlane = Mathf.Min(36f, srcCam.farClipPlane);
			_reflCam.targetTexture = _rt;
			Vector3 vector = new Vector3(0f, num, 0f);
			Vector3 up = Vector3.up;
			float w = 0f - Vector3.Dot(up, vector);
			Matrix4x4 matrix4x = CalculateReflectionMatrix(new Vector4(up.x, up.y, up.z, w));
			_reflCam.transform.position = matrix4x.MultiplyPoint(srcCam.transform.position);
			_reflCam.worldToCameraMatrix = srcCam.worldToCameraMatrix * matrix4x;
			Vector4 clipPlane = CameraSpacePlane(_reflCam, vector, up, 1f, 0.03f);
			_reflCam.projectionMatrix = srcCam.CalculateObliqueMatrix(clipPlane);
			GL.invertCulling = true;
			_reflCam.Render();
			_hasRendered = true;
			RenderGlazing(srcCam);
		}
		catch
		{
		}
		finally
		{
			if (flag && _skyDomeRenderer != null)
			{
				_skyDomeRenderer.enabled = true;
			}
			GL.invertCulling = invertCulling;
			if (_reflCam != null)
			{
				_reflCam.targetTexture = null;
			}
			SetFloorPlanarState((_rt != null && _hasRendered) ? 1f : 0f, num);
			_isRendering = false;
		}
	}

	private void EnsureRT(Camera srcCam)
	{
		float num = ((srcCam.aspect > 0.1f) ? srcCam.aspect : 1.7777778f);
		int num2 = Mathf.Clamp(srcCam.pixelWidth, 640, 1920);
		int num3 = Mathf.Clamp(Mathf.RoundToInt((float)num2 / num), 360, 1440);
		if (!(_rt != null) || _rtW != num2 || _rtH != num3 || _rt.antiAliasing != 1 || !_rt.IsCreated())
		{
			ReleaseRT();
			_rtW = num2;
			_rtH = num3;
			_rt = new RenderTexture(_rtW, _rtH, 16, RenderTextureFormat.Default, RenderTextureReadWrite.sRGB)
			{
				name = "ElmoBridge_PlanarReflRT",
				antiAliasing = 1,
				useMipMap = true,
				autoGenerateMips = true,
				filterMode = FilterMode.Trilinear,
				wrapMode = TextureWrapMode.Clamp,
				anisoLevel = 4
			};
			_rt.Create();
		}
	}

	private void SetFloorPlanarState(float opacity, float planeWorldY)
	{
		for (int i = 0; i < _floorMaterials.Count; i++)
		{
			BridgeFloorMaterialEntry bridgeFloorMaterialEntry = _floorMaterials[i];
			if (!(bridgeFloorMaterialEntry.Mat == null))
			{
				bridgeFloorMaterialEntry.Mat.SetFloat(DissolveIntensityId, opacity);
				if (opacity > 0.005f && _rt != null)
				{
					bridgeFloorMaterialEntry.Mat.SetTexture(DissolveTexId, _rt);
					bridgeFloorMaterialEntry.Mat.SetVector(DissolveTexStId, new Vector4(bridgeFloorMaterialEntry.Weight, planeWorldY, 0.36f, 1f));
				}
			}
		}
	}

	internal void ReleaseHiddenTargets()
	{
		SetFloorPlanarState(0f, 0f);
		_hasRendered = false;
		ReleaseRT();
		ReleaseGlazingTargets();
	}

	private void ReleaseRT()
	{
		if (_rt != null)
		{
			_rt.Release();
			UnityEngine.Object.Destroy(_rt);
			_rt = null;
		}
		_rtW = 0;
		_rtH = 0;
	}

	private static Matrix4x4 CalculateReflectionMatrix(Vector4 plane)
	{
		Matrix4x4 identity = Matrix4x4.identity;
		identity.m00 = 1f - 2f * plane.x * plane.x;
		identity.m01 = -2f * plane.x * plane.y;
		identity.m02 = -2f * plane.x * plane.z;
		identity.m03 = -2f * plane.w * plane.x;
		identity.m10 = -2f * plane.y * plane.x;
		identity.m11 = 1f - 2f * plane.y * plane.y;
		identity.m12 = -2f * plane.y * plane.z;
		identity.m13 = -2f * plane.w * plane.y;
		identity.m20 = -2f * plane.z * plane.x;
		identity.m21 = -2f * plane.z * plane.y;
		identity.m22 = 1f - 2f * plane.z * plane.z;
		identity.m23 = -2f * plane.w * plane.z;
		identity.m30 = 0f;
		identity.m31 = 0f;
		identity.m32 = 0f;
		identity.m33 = 1f;
		return identity;
	}

	private static Vector4 CameraSpacePlane(Camera cam, Vector3 pos, Vector3 normal, float sideSign, float clipOffset)
	{
		Vector3 point = pos + normal * clipOffset;
		Matrix4x4 worldToCameraMatrix = cam.worldToCameraMatrix;
		Vector3 lhs = worldToCameraMatrix.MultiplyPoint(point);
		Vector3 rhs = worldToCameraMatrix.MultiplyVector(normal).normalized * sideSign;
		return new Vector4(rhs.x, rhs.y, rhs.z, 0f - Vector3.Dot(lhs, rhs));
	}

	private void OnDestroy()
	{
		SetFloorPlanarState(0f, 0f);
		_floorMaterials.Clear();
		ReleaseGlazing();
		ReleaseRT();
		if (_reflCam != null)
		{
			UnityEngine.Object.Destroy(_reflCam.gameObject);
			_reflCam = null;
		}
	}

	internal void BindGlazing(BridgeSceneStage owner, MeshRenderer[] cards)
	{
		if (cards != null && cards.Length == 3)
		{
			_owner = owner;
			_glass = new Pane[3];
			for (int i = 0; i < 3; i++)
			{
				float num = ((i == 0) ? 1 : (-1));
				Vector3 position = ((i == 1) ? new Vector3(-36.88f, 1.85f, 0f) : new Vector3(-19f, 1.6f, 6.5f * num));
				_glass[i] = new Pane
				{
					Card = cards[i],
					Point = _stageRoot.TransformPoint(position),
					Normal = _stageRoot.TransformDirection(((i == 1) ? new Vector3(1f, -0.789f, 0f) : new Vector3(0f, -0.43f, 0f - num)).normalized),
					Opening = new Bounds(_stageRoot.TransformPoint(position), (i == 1) ? new Vector3(3f, 3.6f, 14f) : new Vector3(31f, 3.6f, 1.8f))
				};
			}
		}
	}

	private void RenderGlazing(Camera src)
	{
		if (_glass == null || _glassFailed || !_owner)
		{
			return;
		}
		bool flag = _owner.WindowReflectionsEnabled && _owner.DockLightingEnabled;
		GeometryUtility.CalculateFrustumPlanes(src, _cameraPlanes);
		Pane[] glass = _glass;
		foreach (Pane obj in glass)
		{
			obj.WasVisible = obj.Card.enabled;
			obj.Card.enabled = false;
			obj.Card.sharedMaterial.SetVector(MirrorParams, Vector4.zero);
		}
		try
		{
			if (!flag)
			{
				return;
			}
			float unscaledTime = Time.unscaledTime;
			for (int j = 0; j < _glass.Length; j++)
			{
				Pane pane = _glass[j];
				if (!pane.WasVisible || !GeometryUtility.TestPlanesAABB(_cameraPlanes, pane.Opening) || Vector3.Dot(src.transform.position - pane.Point, pane.Normal) < 0.06f)
				{
					continue;
				}
				if (!pane.Valid || !pane.Image || !pane.Image.IsCreated() || unscaledTime - pane.TimeStamp > 0.15f || (pane.Position - src.transform.position).sqrMagnitude > 0.0001f || Quaternion.Angle(pane.Rotation, src.transform.rotation) > 0.12f || Mathf.Abs(pane.Fov - src.fieldOfView) > 0.08f || Mathf.Abs(pane.Aspect - src.aspect) > 0.001f)
				{
					if (!pane.Image)
					{
						pane.Image = new RenderTexture(768, 432, 16, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB)
						{
							name = "Bridge.Glass." + j,
							useMipMap = true,
							autoGenerateMips = true,
							filterMode = FilterMode.Trilinear,
							wrapMode = TextureWrapMode.Clamp
						};
						pane.Image.Create();
					}
					pane.Position = src.transform.position;
					pane.Rotation = src.transform.rotation;
					pane.Fov = src.fieldOfView;
					pane.Aspect = src.aspect;
					Vector3 normal = pane.Normal;
					Matrix4x4 matrix4x = CalculateReflectionMatrix(new Vector4(normal.x, normal.y, normal.z, 0f - Vector3.Dot(normal, pane.Point)));
					_reflCam.targetTexture = pane.Image;
					_reflCam.transform.position = matrix4x.MultiplyPoint(pane.Position);
					_reflCam.worldToCameraMatrix = src.worldToCameraMatrix * matrix4x;
					_reflCam.projectionMatrix = src.CalculateObliqueMatrix(CameraSpacePlane(_reflCam, pane.Point, normal, 1f, 0.018f));
					_reflCam.Render();
					_reflCam.targetTexture = null;
					pane.TimeStamp = unscaledTime;
					pane.Valid = true;
				}
				Material sharedMaterial = pane.Card.sharedMaterial;
				sharedMaterial.SetTexture(Mirror, pane.Image);
				sharedMaterial.SetVector(MirrorParams, new Vector4((j == 1) ? 0.28f : 0.34f, 0f, 0f, 0f));
			}
		}
		catch (Exception ex)
		{
			_glassFailed = true;
			Debug.LogWarning("[Bridge] Window reflections disabled: " + ex.Message);
			glass = _glass;
			for (int i = 0; i < glass.Length; i++)
			{
				glass[i].Card.sharedMaterial.SetVector(MirrorParams, Vector4.zero);
			}
		}
		finally
		{
			glass = _glass;
			foreach (Pane pane2 in glass)
			{
				pane2.Card.enabled = pane2.WasVisible;
			}
		}
	}

	private void ReleaseGlazingTargets()
	{
		if (_glass == null)
		{
			return;
		}
		Pane[] glass = _glass;
		foreach (Pane pane in glass)
		{
			if ((bool)pane.Card && (bool)pane.Card.sharedMaterial)
			{
				pane.Card.sharedMaterial.SetVector(MirrorParams, Vector4.zero);
				pane.Card.sharedMaterial.SetTexture(Mirror, null);
			}
			if ((bool)pane.Image)
			{
				pane.Image.Release();
				UnityEngine.Object.Destroy(pane.Image);
				pane.Image = null;
			}
			pane.Valid = false;
		}
	}

	private void ReleaseGlazing()
	{
		if (_glass == null)
		{
			return;
		}
		Pane[] glass = _glass;
		foreach (Pane pane in glass)
		{
			if ((bool)pane.Image)
			{
				pane.Image.Release();
				UnityEngine.Object.Destroy(pane.Image);
			}
		}
		_glass = null;
		_owner = null;
	}
}
