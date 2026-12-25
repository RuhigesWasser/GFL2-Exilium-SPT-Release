using EFT;
using UnityEngine;
using UnityEngine.Rendering;

namespace Gfl2.Destroyer;

internal sealed class OutfitRenderer
{
	internal readonly SkinnedMeshRenderer Source;

	internal readonly SkinnedMeshRenderer Donor;

	internal readonly SkinnedMeshRenderer Renderer;

	internal readonly Transform StandaloneAnchor;

	private readonly PlayerBody standaloneBody;

	private readonly int standaloneSlot;

	private readonly int sourceSlot;

	private readonly bool standalonePortrait;

	private bool masking;

	private bool previousOff;

	internal bool SuppressedByOverlay;

	internal OutfitRenderer(SkinnedMeshRenderer source, Transform rootBoneOverride = null, int slot = -1, bool isLocalOrPortrait = true)
	{
		Source = source;
		sourceSlot = slot;
		GameObject gameObject = new GameObject("Wardrobe " + source.name);
		try
		{
			gameObject.transform.SetParent(source.transform, worldPositionStays: false);
			gameObject.layer = source.gameObject.layer;
			Renderer = gameObject.AddComponent<SkinnedMeshRenderer>();
			Renderer.enabled = false;
			Renderer.rootBone = ((rootBoneOverride != null) ? rootBoneOverride : source.rootBone);
			Renderer.updateWhenOffscreen = slot == 3 || (isLocalOrPortrait && (slot == 2 || source.updateWhenOffscreen));
			Renderer.skinnedMotionVectors = true;
			Renderer.motionVectorGenerationMode = MotionVectorGenerationMode.Object;
			Renderer.allowOcclusionWhenDynamic = source.allowOcclusionWhenDynamic;
			Renderer.lightProbeUsage = source.lightProbeUsage;
			Renderer.reflectionProbeUsage = source.reflectionProbeUsage;
			Renderer.probeAnchor = source.probeAnchor;
			Renderer.renderingLayerMask = source.renderingLayerMask;
			Renderer.sortingLayerID = source.sortingLayerID;
			Renderer.sortingOrder = source.sortingOrder;
		}
		catch
		{
			Object.Destroy(gameObject);
			throw;
		}
	}

	internal OutfitRenderer(Transform anchor, Transform rootBone, int layer, bool portrait, SkinnedMeshRenderer donor, PlayerBody ownerBody = null, int slot = -1, bool isLocalOrPortrait = true)
	{
		StandaloneAnchor = anchor;
		Donor = donor;
		standaloneBody = ownerBody;
		standaloneSlot = slot;
		standalonePortrait = portrait;
		GameObject gameObject = new GameObject("Wardrobe " + anchor.name);
		try
		{
			gameObject.transform.SetParent(anchor, worldPositionStays: false);
			gameObject.layer = layer;
			Renderer = gameObject.AddComponent<SkinnedMeshRenderer>();
			Renderer.rootBone = rootBone;
			if (donor != null)
			{
				Renderer.updateWhenOffscreen = isLocalOrPortrait && donor.updateWhenOffscreen;
				Renderer.skinnedMotionVectors = !portrait;
				Renderer.motionVectorGenerationMode = ((!portrait) ? MotionVectorGenerationMode.Object : MotionVectorGenerationMode.ForceNoMotion);
				Renderer.allowOcclusionWhenDynamic = donor.allowOcclusionWhenDynamic;
				Renderer.lightProbeUsage = donor.lightProbeUsage;
				Renderer.reflectionProbeUsage = donor.reflectionProbeUsage;
				Renderer.probeAnchor = donor.probeAnchor;
				Renderer.renderingLayerMask = donor.renderingLayerMask;
				Renderer.sortingLayerID = donor.sortingLayerID;
				Renderer.sortingOrder = donor.sortingOrder;
				Renderer.shadowCastingMode = donor.shadowCastingMode;
				Renderer.receiveShadows = donor.receiveShadows;
			}
			else
			{
				Renderer.updateWhenOffscreen = portrait;
				Renderer.skinnedMotionVectors = !portrait;
				Renderer.motionVectorGenerationMode = ((!portrait) ? MotionVectorGenerationMode.Object : MotionVectorGenerationMode.ForceNoMotion);
				Renderer.lightProbeUsage = LightProbeUsage.BlendProbes;
				Renderer.reflectionProbeUsage = ReflectionProbeUsage.BlendProbes;
				Renderer.shadowCastingMode = ShadowCastingMode.On;
				Renderer.receiveShadows = !portrait;
			}
			Renderer.enabled = true;
		}
		catch
		{
			Object.Destroy(gameObject);
			throw;
		}
	}

	internal void SyncVisibility()
	{
		if (Renderer == null)
		{
			return;
		}
		if (Source == null)
		{
			if (!(StandaloneAnchor == null))
			{
				bool activeInHierarchy = StandaloneAnchor.gameObject.activeInHierarchy;
				if (Renderer.enabled != activeInHierarchy)
				{
					Renderer.enabled = activeInHierarchy;
				}
				if (Renderer.forceRenderingOff != SuppressedByOverlay)
				{
					Renderer.forceRenderingOff = SuppressedByOverlay;
				}
				bool num = !standalonePortrait && (standaloneSlot == 0 || standaloneSlot == 2) && standaloneBody != null && standaloneBody.PointOfView != null && standaloneBody.PointOfView.Value == EPointOfView.FirstPerson;
				bool flag = !standalonePortrait && standaloneBody != null && standaloneBody.PointOfView != null && standaloneBody.PointOfView.Value != EPointOfView.FirstPerson;
				ShadowCastingMode shadowCastingMode = (num ? ShadowCastingMode.ShadowsOnly : (flag ? ShadowCastingMode.On : ((!(Donor != null)) ? ShadowCastingMode.On : Donor.shadowCastingMode)));
				if (Renderer.shadowCastingMode != shadowCastingMode)
				{
					Renderer.shadowCastingMode = shadowCastingMode;
				}
				bool flag2 = ((Donor != null) ? Donor.receiveShadows : (!standalonePortrait));
				if (Renderer.receiveShadows != flag2)
				{
					Renderer.receiveShadows = flag2;
				}
				int num2 = ((Donor != null) ? Donor.gameObject.layer : StandaloneAnchor.gameObject.layer);
				if (standalonePortrait && (num2 <= 0 || num2 == LayersMaskController.PlayerLayer) && LayersMaskController.WeaponPreview > 0)
				{
					num2 = LayersMaskController.WeaponPreview;
				}
				if (Renderer.gameObject.layer != num2)
				{
					Renderer.gameObject.layer = num2;
				}
			}
		}
		else
		{
			bool flag3 = ((sourceSlot == 3) ? Source.enabled : Source.gameObject.activeInHierarchy);
			bool flag4 = SuppressedByOverlay || (masking ? previousOff : Source.forceRenderingOff);
			if (Renderer.enabled != flag3)
			{
				Renderer.enabled = flag3;
			}
			if (Renderer.forceRenderingOff != flag4)
			{
				Renderer.forceRenderingOff = flag4;
			}
			ShadowCastingMode shadowCastingMode2 = Source.shadowCastingMode;
			if (Renderer.shadowCastingMode != shadowCastingMode2)
			{
				Renderer.shadowCastingMode = shadowCastingMode2;
			}
			bool receiveShadows = Source.receiveShadows;
			if (Renderer.receiveShadows != receiveShadows)
			{
				Renderer.receiveShadows = receiveShadows;
			}
			int layer = Source.gameObject.layer;
			if (Renderer.gameObject.layer != layer)
			{
				Renderer.gameObject.layer = layer;
			}
		}
	}

	internal void BeginCamera()
	{
		if (Renderer == null)
		{
			return;
		}
		if (Source == null)
		{
			SyncVisibility();
		}
		else if (!masking)
		{
			SyncVisibility();
			previousOff = Source.forceRenderingOff;
			masking = true;
			if (!previousOff)
			{
				Source.forceRenderingOff = true;
			}
		}
	}

	internal void ReconcileExternalCullingChange()
	{
		if (Renderer == null)
		{
			return;
		}
		if (Source == null)
		{
			SyncVisibility();
			return;
		}
		if (!masking)
		{
			SyncVisibility();
			return;
		}
		previousOff = Source.forceRenderingOff;
		bool flag = ((sourceSlot == 3) ? Source.enabled : Source.gameObject.activeInHierarchy);
		bool flag2 = SuppressedByOverlay || previousOff;
		if (Renderer.enabled != flag)
		{
			Renderer.enabled = flag;
		}
		if (Renderer.forceRenderingOff != flag2)
		{
			Renderer.forceRenderingOff = flag2;
		}
		if (!previousOff)
		{
			Source.forceRenderingOff = true;
		}
	}

	internal void EnsureMaskedInCamera()
	{
		if (!(Renderer == null) && !(Source == null) && masking && !Source.forceRenderingOff)
		{
			previousOff = false;
			bool suppressedByOverlay = SuppressedByOverlay;
			if (Renderer.forceRenderingOff != suppressedByOverlay)
			{
				Renderer.forceRenderingOff = suppressedByOverlay;
			}
			Source.forceRenderingOff = true;
		}
	}

	internal void EndCamera()
	{
		if (masking)
		{
			if (!previousOff && Source != null)
			{
				Source.forceRenderingOff = false;
			}
			masking = false;
		}
	}

	internal void Dispose()
	{
		EndCamera();
		if (Renderer != null)
		{
			Renderer.enabled = false;
			Renderer.transform.SetParent(null, worldPositionStays: false);
			Object.Destroy(Renderer.gameObject);
		}
		if (StandaloneAnchor != null)
		{
			StandaloneAnchor.name = "DisposedWardrobeSlot";
			StandaloneAnchor.SetParent(null, worldPositionStays: false);
			Object.Destroy(StandaloneAnchor.gameObject);
		}
	}
}
