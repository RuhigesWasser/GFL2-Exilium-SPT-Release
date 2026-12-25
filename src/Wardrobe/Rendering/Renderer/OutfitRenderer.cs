using EFT;
using UnityEngine;
using UnityEngine.Rendering;

namespace Gfl2.Destroyer
{
    // EFT owns the source, including its GPU skinning buffers. An outfit never
    // assigns a mesh to it. The child inherits its transform and active state.
    internal sealed class OutfitRenderer
    {
        internal readonly SkinnedMeshRenderer Source, Donor, Renderer;
        internal readonly Transform StandaloneAnchor;
        private readonly PlayerBody standaloneBody;
        private readonly int standaloneSlot;
        private readonly int sourceSlot;
        private readonly bool standalonePortrait;
        private bool masking, previousOff;
        internal bool SuppressedByOverlay;

        internal OutfitRenderer(SkinnedMeshRenderer source, Transform rootBoneOverride = null, int slot = -1, bool isLocalOrPortrait = true)
        {
            Source = source;
            sourceSlot = slot;
            var child = new GameObject("Wardrobe " + source.name);
            try
            {
                child.transform.SetParent(source.transform, false);
                child.layer = source.gameObject.layer;
                Renderer = child.AddComponent<SkinnedMeshRenderer>();
                Renderer.enabled = false;
                Renderer.rootBone = rootBoneOverride != null ? rootBoneOverride : source.rootBone;
                // Never force off-screen skinning on remote/AI enemy bodies or heads: Unity otherwise skins
                // every bot's 10k-vertex head mesh across the entire map even behind the camera!
                Renderer.updateWhenOffscreen = slot == 3 || (isLocalOrPortrait && (slot == 2 || source.updateWhenOffscreen));
                // Always enable skinned object motion vectors on raid outfits so DLSS/TAA never falls back to 0-MV
                // if EFT's donor LOD had skinnedMotionVectors disabled.
                Renderer.skinnedMotionVectors = true;
                Renderer.motionVectorGenerationMode = MotionVectorGenerationMode.Object;
                Renderer.allowOcclusionWhenDynamic = Gfl2Bool.RendererAllowOcclusionWhenDynamic(source);
                Renderer.lightProbeUsage = source.lightProbeUsage;
                Renderer.reflectionProbeUsage = source.reflectionProbeUsage;
                Renderer.probeAnchor = source.probeAnchor;
                Renderer.renderingLayerMask = source.renderingLayerMask;
                Renderer.sortingLayerID = source.sortingLayerID;
                Renderer.sortingOrder = source.sortingOrder;
            }
            catch { Object.Destroy(child); throw; }
        }

        internal OutfitRenderer(Transform anchor, Transform rootBone, int layer, bool portrait, SkinnedMeshRenderer donor, PlayerBody ownerBody = null, int slot = -1, bool isLocalOrPortrait = true)
        {
            StandaloneAnchor = anchor;
            Donor = donor;
            standaloneBody = ownerBody;
            standaloneSlot = slot;
            standalonePortrait = portrait;
            var child = new GameObject("Wardrobe " + anchor.name);
            try
            {
                child.transform.SetParent(anchor, false);
                child.layer = layer;
                Renderer = child.AddComponent<SkinnedMeshRenderer>();
                Renderer.rootBone = rootBone;
                if (donor != null)
                {
                    Renderer.updateWhenOffscreen = isLocalOrPortrait && donor.updateWhenOffscreen;
                    Renderer.skinnedMotionVectors = !portrait;
                    Renderer.motionVectorGenerationMode = portrait
                        ? MotionVectorGenerationMode.ForceNoMotion
                        : MotionVectorGenerationMode.Object;
                    Renderer.allowOcclusionWhenDynamic = Gfl2Bool.RendererAllowOcclusionWhenDynamic(donor);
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
                    Renderer.motionVectorGenerationMode = portrait ? MotionVectorGenerationMode.ForceNoMotion : MotionVectorGenerationMode.Object;
                    Renderer.lightProbeUsage = LightProbeUsage.BlendProbes;
                    Renderer.reflectionProbeUsage = ReflectionProbeUsage.BlendProbes;
                    Renderer.shadowCastingMode = ShadowCastingMode.On;
                    Renderer.receiveShadows = !portrait;
                }
                Renderer.enabled = true;
            }
            catch { Object.Destroy(child); throw; }
        }

        internal void SyncVisibility()
        {
            if (Renderer == null) return;
            if (Source == null)
            {
                if (StandaloneAnchor == null) return;
                bool show = StandaloneAnchor.gameObject.activeInHierarchy;
                if (Renderer.enabled != show) Renderer.enabled = show;
                if (Renderer.forceRenderingOff != SuppressedByOverlay) Renderer.forceRenderingOff = SuppressedByOverlay;
                bool hideFirstPersonUpper = !standalonePortrait && (standaloneSlot == 0 || standaloneSlot == 2) &&
                    standaloneBody != null && standaloneBody.PointOfView != null &&
                    standaloneBody.PointOfView.Value == EPointOfView.FirstPerson;
                bool forceVisibleThirdPerson = !standalonePortrait &&
                    standaloneBody != null && standaloneBody.PointOfView != null &&
                    standaloneBody.PointOfView.Value != EPointOfView.FirstPerson;
                var shadows = hideFirstPersonUpper
                    ? ShadowCastingMode.ShadowsOnly
                    : (forceVisibleThirdPerson ? ShadowCastingMode.On : (Donor != null ? Donor.shadowCastingMode : ShadowCastingMode.On));
                if (Renderer.shadowCastingMode != shadows) Renderer.shadowCastingMode = shadows;
                bool receive = Donor != null ? Donor.receiveShadows : !standalonePortrait;
                if (Renderer.receiveShadows != receive) Renderer.receiveShadows = receive;
                int standaloneLayer = Donor != null ? Donor.gameObject.layer : StandaloneAnchor.gameObject.layer;
                if (standalonePortrait && (standaloneLayer <= 0 || standaloneLayer == LayersMaskController.PlayerLayer) && LayersMaskController.WeaponPreview > 0)
                    standaloneLayer = LayersMaskController.WeaponPreview;
                if (Renderer.gameObject.layer != standaloneLayer) Renderer.gameObject.layer = standaloneLayer;
                return;
            }
            // Special EFT head bundles such as Tagilla's wild_head_nonmesh serialize
            // SkinnedMeshRenderer.m_Enabled = false; EFT hides 1st-person body/head via
            // ShadowCastingMode.ShadowsOnly and only toggles Renderer.enabled on Hands (slot 3).
            bool sourceShow = sourceSlot == 3 ? Source.enabled : Source.gameObject.activeInHierarchy;
            bool off = SuppressedByOverlay || (masking ? previousOff : Source.forceRenderingOff);
            if (Renderer.enabled != sourceShow) Renderer.enabled = sourceShow;
            if (Renderer.forceRenderingOff != off) Renderer.forceRenderingOff = off;
            var sourceShadows = Source.shadowCastingMode;
            if (Renderer.shadowCastingMode != sourceShadows) Renderer.shadowCastingMode = sourceShadows;
            bool sourceReceive = Source.receiveShadows;
            if (Renderer.receiveShadows != sourceReceive) Renderer.receiveShadows = sourceReceive;
            int layer = Source.gameObject.layer;
            if (Renderer.gameObject.layer != layer) Renderer.gameObject.layer = layer;
        }

        // Keep the game's own forceRenderingOff value observable between
        // cameras, so equipment, ragdolls and other mods can still control it.
        internal void BeginCamera()
        {
            if (Renderer == null) return;
            if (Source == null)
            {
                SyncVisibility();
                return;
            }
            if (masking) return;
            SyncVisibility();
            previousOff = Source.forceRenderingOff;
            masking = true;
            if (!previousOff) Source.forceRenderingOff = true;
        }

        // Called immediately when EFT's OfflinePlayerCulling / Fika's ObservedCorpseCulling mutates
        // Source.forceRenderingOff after Camera.onPreCull (CullingGroup.onStateChanged) before DrawCalls!
        internal void ReconcileExternalCullingChange()
        {
            if (Renderer == null) return;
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
            bool sourceShow = sourceSlot == 3 ? Source.enabled : Source.gameObject.activeInHierarchy;
            bool off = SuppressedByOverlay || previousOff;
            if (Renderer.enabled != sourceShow) Renderer.enabled = sourceShow;
            if (Renderer.forceRenderingOff != off) Renderer.forceRenderingOff = off;
            if (!previousOff) Source.forceRenderingOff = true;
        }

        internal void EnsureMaskedInCamera()
        {
            if (Renderer == null || Source == null || !masking) return;
            if (!Source.forceRenderingOff)
            {
                previousOff = false;
                bool off = SuppressedByOverlay;
                if (Renderer.forceRenderingOff != off) Renderer.forceRenderingOff = off;
                Source.forceRenderingOff = true;
            }
        }

        internal void EndCamera()
        {
            if (!masking) return;
            if (!previousOff && Source != null) Source.forceRenderingOff = false;
            masking = false;
        }

        internal void Dispose()
        {
            EndCamera();
            if (Renderer != null)
            {
                Renderer.enabled = false;
                Renderer.transform.SetParent(null, false);
                Object.Destroy(Renderer.gameObject);
            }
            if (StandaloneAnchor != null)
            {
                StandaloneAnchor.name = "DisposedWardrobeSlot";
                StandaloneAnchor.SetParent(null, false);
                Object.Destroy(StandaloneAnchor.gameObject);
            }
        }
    }
}
