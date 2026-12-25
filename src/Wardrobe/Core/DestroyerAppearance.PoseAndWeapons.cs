using System;
using System.Collections.Generic;
using System.IO;
using BepInEx;
using BepInEx.Configuration;
using Comfort.Common;
using Diz.Skinning;
using EFT;
using EFT.NextObservedPlayer;
using EFT.UI;
using UnityEngine;
using UnityEngine.LowLevel;

namespace Gfl2.Destroyer
{
    public sealed partial class DestroyerAppearance : MonoBehaviour
    {
        private void SanitizeWeaponMotionVectorsUnder(Transform root)
        {
            if (root == null) return;
            int id = root.GetInstanceID();
            int cc = root.childCount;
            if (sanitizedWeaponChildCount.TryGetValue(id, out int prevCc) && prevCc == cc && ((Time.frameCount + id) & 31) != 0) return;
            sanitizedWeaponChildCount[id] = cc;
            tempRenderers.Clear();
            root.GetComponentsInChildren(true, tempRenderers);
            for (int i = 0; i < tempRenderers.Count; i++)
            {
                var r = tempRenderers[i];
                if (r == null) continue;
                if (!savedWeaponMotion.ContainsKey(r))
                {
                    var smrSave = Gfl2Cast.As<SkinnedMeshRenderer>(r);
                    bool isSmr = smrSave != null;
                    savedWeaponMotion[r] = new SavedMotionVectorState
                    {
                        Mode = r.motionVectorGenerationMode,
                        SkinnedMotionVectors = isSmr && Gfl2Bool.SkinnedMotionVectors(smrSave),
                        IsSkinned = isSmr
                    };
                }
                if (r.motionVectorGenerationMode != MotionVectorGenerationMode.Camera)
                    r.motionVectorGenerationMode = MotionVectorGenerationMode.Camera;
                if (Gfl2Cast.Is<SkinnedMeshRenderer>(r, out var smr) && Gfl2Bool.SkinnedMotionVectors(smr))
                    smr.skinnedMotionVectors = false;
            }
        }

        private void RestoreWeaponMotionVectorsUnder(Transform root)
        {
            if (root == null) return;
            int id = root.GetInstanceID();
            if (!sanitizedWeaponChildCount.Remove(id)) return;
            tempRenderers.Clear();
            root.GetComponentsInChildren(true, tempRenderers);
            for (int i = 0; i < tempRenderers.Count; i++)
            {
                var r = tempRenderers[i];
                if (r != null && savedWeaponMotion.TryGetValue(r, out var saved))
                {
                    r.motionVectorGenerationMode = saved.Mode;
                    if (saved.IsSkinned && Gfl2Cast.Is<SkinnedMeshRenderer>(r, out var smr))
                        smr.skinnedMotionVectors = saved.SkinnedMotionVectors;
                    savedWeaponMotion.Remove(r);
                }
            }
        }

        private void RestoreAllWeaponMotionVectors()
        {
            foreach (var kv in savedWeaponMotion)
            {
                var r = kv.Key;
                if (r == null) continue;
                r.motionVectorGenerationMode = kv.Value.Mode;
                if (kv.Value.IsSkinned && Gfl2Cast.Is<SkinnedMeshRenderer>(r, out var smr))
                    smr.skinnedMotionVectors = kv.Value.SkinnedMotionVectors;
            }
            savedWeaponMotion.Clear();
            sanitizedWeaponChildCount.Clear();
        }

        private struct Gfl2PreSimulationRestoreStage { }
        private struct Gfl2PreSkinningPoseStage { }
        private Camera.CameraCallback _preCullCb;
        private Camera.CameraCallback _postRenderCb;
        private PlayerLoopSystem.UpdateFunction _loopRestoreCb;
        private PlayerLoopSystem.UpdateFunction _loopPoseCb;

        private static bool SameLoopType(Il2CppSystem.Type a, Il2CppSystem.Type b) =>
            a != null && b != null && a.Pointer == b.Pointer;

        private static bool RemoveStageFromSubSystems(ref PlayerLoopSystem parent, Il2CppSystem.Type stageType)
        {
            var subs = parent.subSystemList;
            if (subs == null || subs.Length == 0) return false;
            int keep = 0;
            for (int i = 0; i < subs.Length; i++)
                if (!SameLoopType(subs[i].type, stageType)) keep++;
            if (keep == subs.Length) return false;
            var next = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<PlayerLoopSystem>(keep);
            int idx = 0;
            for (int i = 0; i < subs.Length; i++)
                if (!SameLoopType(subs[i].type, stageType)) next[idx++] = subs[i];
            parent.subSystemList = next;
            return true;
        }

        private static bool InsertStageBefore(ref PlayerLoopSystem parent, Il2CppSystem.Type anchorType, PlayerLoopSystem stage)
        {
            var subs = parent.subSystemList;
            if (subs == null) return false;
            int insertAt = -1;
            if (anchorType == null)
            {
                insertAt = 0;
            }
            else
            {
                for (int i = 0; i < subs.Length; i++)
                {
                    if (SameLoopType(subs[i].type, anchorType)) { insertAt = i; break; }
                }
            }
            if (insertAt < 0) return false;
            var next = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<PlayerLoopSystem>(subs.Length + 1);
            for (int i = 0; i < insertAt; i++) next[i] = subs[i];
            next[insertAt] = stage;
            for (int i = insertAt; i < subs.Length; i++) next[i + 1] = subs[i];
            parent.subSystemList = next;
            return true;
        }

        private static int FindStageIndex(PlayerLoopSystem parent, Il2CppSystem.Type stageType)
        {
            var subs = parent.subSystemList;
            if (subs == null) return -1;
            for (int i = 0; i < subs.Length; i++)
                if (SameLoopType(subs[i].type, stageType)) return i;
            return -1;
        }

        private void InstallPreSkinningPlayerLoop()
        {
            try
            {
                var earlyType = Il2CppInterop.Runtime.Il2CppType.Of<UnityEngine.PlayerLoop.EarlyUpdate>();
                var postType = Il2CppInterop.Runtime.Il2CppType.Of<UnityEngine.PlayerLoop.PostLateUpdate>();
                var restoreMarker = Il2CppInterop.Runtime.Il2CppType.Of<EarlyWeaponShiftRestorer>();
                var poseMarker = Il2CppInterop.Runtime.Il2CppType.Of<DestroyerAppearance>();
                var updRenderers = Il2CppInterop.Runtime.Il2CppType.Of<UnityEngine.PlayerLoop.PostLateUpdate.UpdateAllRenderers>();
                var updSkinned = Il2CppInterop.Runtime.Il2CppType.Of<UnityEngine.PlayerLoop.PostLateUpdate.UpdateAllSkinnedMeshes>();
                var finishFrame = Il2CppInterop.Runtime.Il2CppType.Of<UnityEngine.PlayerLoop.PostLateUpdate.FinishFrameRendering>();

                var root = PlayerLoop.GetCurrentPlayerLoop();
                if (root.subSystemList == null) return;
                bool earlyAlreadyOk = false;
                bool postAlreadyOk = false;
                for (int i = 0; i < root.subSystemList.Length; i++)
                {
                    var sys = root.subSystemList[i];
                    if (SameLoopType(sys.type, earlyType))
                    {
                        earlyAlreadyOk = FindStageIndex(sys, restoreMarker) >= 0;
                    }
                    else if (SameLoopType(sys.type, postType))
                    {
                        int poseIdx = FindStageIndex(sys, poseMarker);
                        int anchorIdx = FindStageIndex(sys, updRenderers);
                        if (anchorIdx < 0) anchorIdx = FindStageIndex(sys, updSkinned);
                        if (anchorIdx < 0) anchorIdx = FindStageIndex(sys, finishFrame);
                        postAlreadyOk = poseIdx >= 0 && anchorIdx >= 0 && poseIdx < anchorIdx;
                    }
                }
                if (earlyAlreadyOk && postAlreadyOk)
                {
                    preSkinningLoopInstalled = true;
                    nextPreSkinningLoopVerifyAt = Time.unscaledTime + 2.0f;
                    return;
                }

                if (_loopRestoreCb == null)
                    _loopRestoreCb = Il2CppInterop.Runtime.DelegateSupport.ConvertDelegate<PlayerLoopSystem.UpdateFunction>(new Action(RunPreSimulationRestore));
                if (_loopPoseCb == null)
                    _loopPoseCb = Il2CppInterop.Runtime.DelegateSupport.ConvertDelegate<PlayerLoopSystem.UpdateFunction>(new Action(RunPreSkinningPose));

                bool insertedPost = postAlreadyOk;
                string anchorUsed = "none";
                for (int i = 0; i < root.subSystemList.Length; i++)
                {
                    var sys = root.subSystemList[i];
                    if (SameLoopType(sys.type, earlyType) && !earlyAlreadyOk)
                    {
                        RemoveStageFromSubSystems(ref sys, restoreMarker);
                        var restoreStage = new PlayerLoopSystem
                        {
                            type = restoreMarker,
                            updateDelegate = _loopRestoreCb
                        };
                        InsertStageBefore(ref sys, null, restoreStage);
                        root.subSystemList[i] = sys;
                    }
                    else if (SameLoopType(sys.type, postType) && !postAlreadyOk)
                    {
                        RemoveStageFromSubSystems(ref sys, poseMarker);
                        var poseStage = new PlayerLoopSystem
                        {
                            type = poseMarker,
                            updateDelegate = _loopPoseCb
                        };
                        if (InsertStageBefore(ref sys, updRenderers, poseStage))
                        {
                            insertedPost = true;
                            anchorUsed = "UpdateAllRenderers";
                        }
                        else if (InsertStageBefore(ref sys, updSkinned, poseStage))
                        {
                            insertedPost = true;
                            anchorUsed = "UpdateAllSkinnedMeshes";
                        }
                        else if (InsertStageBefore(ref sys, finishFrame, poseStage))
                        {
                            insertedPost = true;
                            anchorUsed = "FinishFrameRendering";
                        }
                        root.subSystemList[i] = sys;
                    }
                }
                if (insertedPost)
                {
                    PlayerLoop.SetPlayerLoop(root);
                    bool firstInstall = !preSkinningLoopInstalled;
                    preSkinningLoopInstalled = true;
                    nextPreSkinningLoopVerifyAt = Time.unscaledTime + 2.0f;
                    if (firstInstall)
                        Logger.LogInfo("Installed pre-skinning PlayerLoop pose hook before PostLateUpdate." + anchorUsed + " (0-frame DLSS motion vector sync).");
                }
            }
            catch (Exception e)
            {
                WarnOnce("preskin-loop-install", "Pre-skinning PlayerLoop hook fallback to Camera.onPreCull: " + e.Message);
            }
        }

        private void RemovePreSkinningPlayerLoop()
        {
            if (!preSkinningLoopInstalled) return;
            preSkinningLoopInstalled = false;
            try
            {
                var earlyType = Il2CppInterop.Runtime.Il2CppType.Of<UnityEngine.PlayerLoop.EarlyUpdate>();
                var postType = Il2CppInterop.Runtime.Il2CppType.Of<UnityEngine.PlayerLoop.PostLateUpdate>();
                var restoreMarker = Il2CppInterop.Runtime.Il2CppType.Of<EarlyWeaponShiftRestorer>();
                var poseMarker = Il2CppInterop.Runtime.Il2CppType.Of<DestroyerAppearance>();
                var root = PlayerLoop.GetCurrentPlayerLoop();
                if (root.subSystemList == null) return;
                bool changedLoop = false;
                for (int i = 0; i < root.subSystemList.Length; i++)
                {
                    var sys = root.subSystemList[i];
                    if (SameLoopType(sys.type, earlyType) && RemoveStageFromSubSystems(ref sys, restoreMarker))
                    {
                        root.subSystemList[i] = sys;
                        changedLoop = true;
                    }
                    else if (SameLoopType(sys.type, postType) && RemoveStageFromSubSystems(ref sys, poseMarker))
                    {
                        root.subSystemList[i] = sys;
                        changedLoop = true;
                    }
                }
                if (changedLoop) PlayerLoop.SetPlayerLoop(root);
            }
            catch { }
        }

        private void RunPreSimulationRestore()
        {
            try
            {
                if (shiftedWeapons.Count > 0) EndWeaponShifts();
                if (skinsMasked) EndSkinMask();
            }
            catch { }
        }

        // The native renderers are masked while a replacement is drawn.
        // With CullUpdateTransforms, the arms can feed last frame's solved
        // rotation back to ShiftWeaponRoot. The body also stops writing its
        // gait. Keep the active party's source transforms for one animation
        // pass, even while outside the frustum. Waiting for the first visible
        // pose would be one animator evaluation too late. Offscreen rendering,
        // cloth and wardrobe poses still skip the frame as usual.
        private readonly List<IAnimator> visibleDrivers = new List<IAnimator>(8);

        private void RequestDriver(IAnimator animator)
        {
            if (animator == null || animator.cullingMode != AnimatorCullingMode.CullUpdateTransforms ||
                !animator.enabled) return;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            visibleDrivers.Add(animator);
        }

        private void KeepPartyDrivers(Player player, ObservedPlayerView remote)
        {
            try
            {
                if (player && !player.IsYourPlayer && !Gfl2Cast.Is<HideoutPlayer>(player))
                {
                    RequestDriver(player.BodyAnimatorCommon);
                    RequestDriver(player.ArmsAnimatorCommon);
                }
                else if (!player && remote)
                {
                    RequestDriver(remote.BodyAnimatorCommon);
                    RequestDriver(remote.ArmsAnimatorCommon);
                }
            }
            catch (Exception e)
            {
                WarnOnce("visible-driver:" + e.GetType().Name, "Animator no longer available: " + e.Message);
            }
        }

        internal void RestoreVisibleDrivers()
        {
            for (int i = 0; i < visibleDrivers.Count; ++i)
            {
                var animator = visibleDrivers[i];
                try
                {
                    if (animator != null && animator.cullingMode == AnimatorCullingMode.AlwaysAnimate)
                        animator.cullingMode = AnimatorCullingMode.CullUpdateTransforms;
                }
                catch (Il2CppInterop.Runtime.Il2CppException) { }
                catch (NullReferenceException) { }
                catch (Exception e)
                {
                    WarnOnce("restore-driver:" + e.GetType().Name, "Could not release animator: " + e.Message);
                }
            }
            visibleDrivers.Clear();
        }

        private void RunPreSkinningPose()
        {
            try
            {
                lastPreSkinningFrame = Time.frameCount;
                if (catalog == null || originals.Count == 0) return;
                EnsureSkinsMasked();
                EnsureFramePose(true);
                BeginWeaponShifts();
                PoseFirstPersonHands();
            }
            catch (Exception e)
            {
                WarnOnce("preskin-pose:" + e.GetType().Name, "Pre-skinning pose warning: " + e);
            }
        }

        internal void RestoreWeaponShiftsBeforeSimulation()
        {
            CloseWorldAppearanceFrame();
            if (shiftedWeapons.Count > 0) EndWeaponShifts();
        }

        private void BeginWeaponShifts()
        {
            if (shiftedWeapons.Count > 0) EndWeaponShifts();
            lastWeaponShiftFrame = Time.frameCount;
            bool wornGear = showWornGear != null && showWornGear.Value;
            foreach (var pair in originals)
            {
                var rig = pair.Value;
                if (!rig.Alive || !rig.Active) continue;
                Transform heldWt = rig.ResolveWeaponTransform();
                Vector3 liveShift = rig.LiveWeaponShift;
                var previewAnimator = rig.PreviewMeleeAnimator(heldWt);
                if (heldWt != null && (liveShift.sqrMagnitude >= 1e-8f || previewAnimator != null))
                {
                    bool duplicate = false;
                    for (int i = 0; i < shiftedWeapons.Count; i++)
                    {
                        if (Gfl2Ref.Same(shiftedWeapons[i].Target, heldWt)) { duplicate = true; break; }
                    }
                    if (!duplicate)
                    {
                        // A skinned attachment becoming visible can reset the
                        // entire item animator to bind pose during culling.
                        // Pin only this preview item for the render interval.
                        var saved = new ShiftedWeapon { Target = heldWt, SavedLocalPosition = heldWt.localPosition };
                        if (previewAnimator && previewAnimator.cullingMode == AnimatorCullingMode.CullUpdateTransforms)
                        {
                            saved.PreviewAnimator = previewAnimator;
                            previewAnimator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                        }
                        shiftedWeapons.Add(saved);
                        heldWt.position += liveShift;
                    }
                }
                int bid = pair.Key;
                if (bodies.TryGetValue(bid, out var bOwner) && bOwner?.Body?.SlotViews != null)
                {
                    bodyPacks.TryGetValue(bid, out var bPack);
                    if (bPack?.Policy != null && bPack.Policy.wearTarkovGear && !bPack.Policy.headOnlyMode &&
                        ShouldShowWornGearForBody(bOwner.Body, bPack))
                    {
                        EnsureCommanderHeadGearPreCullSync(bOwner.Body, bPack);
                    }
                    if (!OriginalRig.AdaptHolsteredWeapons) continue;
                    if (bPack?.Policy != null && bPack.Policy.headOnlyMode) continue;
                    bool bodyWornGear = ShouldShowWornGearForBody(bOwner.Body, bPack);
                    if (!bodyWornGear && !wornGear) continue;
                bool isPortrait = bOwner.Portrait;
                if (!isPortrait && (!bodyVisibleFrame.TryGetValue(bid, out int vf) || vf != Time.frameCount)) continue;
                if (!isPortrait && bodyPlayers.TryGetValue(bid, out var lp) && lp != null && lp.IsYourPlayer && lp.FirstPersonPointOfView &&
                    lp.PlayerBody?.PointOfView?.Value != EPointOfView.FreeCamera) continue;
                for (int s = 0; s < HolsteredWeaponSlots.Length; s++)
                {
                    var slot = HolsteredWeaponSlots[s];
                    if (!bOwner.Body.SlotViews.TryGetByKey(slot, out var sv) || sv == null) continue;
                    GameObject modelGo = sv._model != null ? sv._model : sv.ParentedModel?.Value;
                    if (modelGo == null || !modelGo.activeInHierarchy) continue;
                    Transform mt = modelGo.transform;
                    if (heldWt != null && (Gfl2Ref.Same(mt, heldWt) || mt.IsChildOf(heldWt))) continue;
                    bool dup = false;
                    for (int i = 0; i < shiftedWeapons.Count; i++)
                    {
                        if (Gfl2Ref.Same(shiftedWeapons[i].Target, mt)) { dup = true; break; }
                    }
                    if (dup) continue;
                    if (rig.TryComputeHolsteredSlotPose(mt, slot, bodyWornGear || wornGear, out Vector3 newPos, out Quaternion newRot))
                    {
                        shiftedWeapons.Add(new ShiftedWeapon
                        {
                            Target = mt,
                            SavedLocalPosition = mt.localPosition,
                            SavedLocalRotation = mt.localRotation,
                            RestoreRotation = true
                        });
                        mt.SetPositionAndRotation(newPos, newRot);
                        }
                    }
                }
            }
        }

        private void EndWeaponShifts()
        {
            for (int i = shiftedWeapons.Count - 1; i >= 0; i--)
            {
                var item = shiftedWeapons[i];
                if (item.PreviewAnimator && item.PreviewAnimator.cullingMode == AnimatorCullingMode.AlwaysAnimate)
                    item.PreviewAnimator.cullingMode = AnimatorCullingMode.CullUpdateTransforms;
                if (item.Target != null)
                {
                    item.Target.localPosition = item.SavedLocalPosition;
                    if (item.RestoreRotation) item.Target.localRotation = item.SavedLocalRotation;
                }
            }
            shiftedWeapons.Clear();
            lastWeaponShiftFrame = -1;
        }

        private void FinishCamera(Camera camera)
        {
            if (SignatureStage.IsStudioCamera(camera)) return;
            EndWorldCamera(camera);
            if (cameraDepth > 0) --cameraDepth;
            if (cameraDepth == 0) lowerBody?.ForCamera(true);
            // Weapon shifts stay active consistently across UpdateAllRenderers and all cameras in FinishFrameRendering
            // (main + optic + shadows) so Unity preserves native Object Motion Vectors on held weapons, and are
            // restored cleanly before next frame's simulation via Gfl2PreSimulationRestoreStage / EarlyWeaponShiftRestorer.
            // If an off-loop Camera.Render() ran earlier in Update/LateUpdate before PostLateUpdate, restore immediately.
            if ((!preSkinningLoopInstalled || lastPreSkinningFrame != Time.frameCount) && cameraDepth == 0 && shiftedWeapons.Count > 0) EndWeaponShifts();
        }

        private bool IsBodyDead(int bodyId, BodyOwner owner)
        {
            if (owner != null && owner.Portrait) return false;
            if (owner != null && owner.IsCorpse) return true;
            int frame = Time.frameCount;
            if (owner != null && owner.LastDeadCheckFrame == frame) return owner.LastDeadResult;
            if (bodyPlayers.TryGetValue(bodyId, out var p) && p != null)
            {
                var hc = p.HealthController;
                if (hc != null)
                {
                    if (!hc.IsAlive) { if (owner != null) { owner.LastDeadCheckFrame = frame; owner.LastDeadResult = true; } return true; }
                    // Wave 1 telemetry confirmed 0 / 224,384 alive-corpse hits for local Player in PvE;
                    // skip GetComponentInParent<Corpse>() on living local Players while preserving ObservedPlayerView checks.
                    if (owner != null) { owner.LastDeadCheckFrame = frame; owner.LastDeadResult = false; }
                    return false;
                }
            }
            else if (bodyObserved.TryGetValue(bodyId, out var obs) && obs != null)
            {
                var ohc = obs.ObservedPlayerController?.HealthController;
                if (ohc != null)
                {
                    if (!ohc.IsAlive) { if (owner != null) { owner.LastDeadCheckFrame = frame; owner.LastDeadResult = true; } return true; }
                }
            }
            if (owner?.Body != null && !owner.WasDead)
            {
                bool foundCorpse = owner.Body.GetComponentInParent<EFT.Interactive.Corpse>() != null;

                if (foundCorpse)
                {
                    owner.IsCorpse = true;
                    owner.LastDeadCheckFrame = frame;
                    owner.LastDeadResult = true;
                    return true;
                }
            }
            if (owner != null) { owner.LastDeadCheckFrame = frame; owner.LastDeadResult = false; }
            return false;
        }

        private void EnsureSkinsMasked()
        {
            if (!skinsMasked)
            {
                skinsMasked = true;
                for (int i = 0; i < dedicatedSkinList.Count; i++) dedicatedSkinList[i].BeginCamera();
            }
            else
            {
                for (int i = 0; i < dedicatedSkinList.Count; i++) dedicatedSkinList[i].EnsureMaskedInCamera();
            }
        }

        private void PreparePose(Camera ignored)
        {
            if (SignatureStage.IsStudioCamera(ignored)) return;
            if (cameraFrame != Time.frameCount) { cameraDepth = 0; cameraFrame = Time.frameCount; }
            cameraDepth++;
            // Re-attach pre-skinning PlayerLoop stage automatically if EFT rebuilt PlayerLoop on scene/raid transition.
            // Check > 1 frame lag so early-frame Camera.Render() calls before PostLateUpdate never trigger redundant work.
            if (preSkinningLoopInstalled && (Time.frameCount - lastPreSkinningFrame) > 1 && Time.unscaledTime >= nextPreSkinningLoopVerifyAt)
            {
                nextPreSkinningLoopVerifyAt = Time.unscaledTime + 2.0f;
                InstallPreSkinningPlayerLoop();
            }
            EnsureSkinsMasked();
            EnsureFramePose();
            if (lastWeaponShiftFrame != Time.frameCount && cameraDepth == 1) BeginWeaponShifts();
            // Visibility belongs to each camera, never to the pre-skinning callback.
            bool mainHandCamera=EFT.CameraControl.CameraManager.Exist &&
                ignored==EFT.CameraControl.CameraManager.Instance.Camera;
            if (lastPreSkinningFrame!=Time.frameCount && mainHandCamera) PoseFirstPersonHands();
            lowerBody?.ForCamera(mainHandCamera);
            BeginCommanderCamera(ignored);
            if (commanderView!=null && mainHandCamera) PoseFirstPersonHands(true);
        }

        private void EnsureFramePose(bool force = false)
        {
            if (force || lastPose != Time.frameCount)
            {
                lastPose = Time.frameCount;

                if (hiddenSkinLods.Count > 0)
                {
                    foreach (var sl in hiddenSkinLods)
                    {
                        if (sl.Key != null && !sl.Key.forceRenderingOff)
                            sl.Key.forceRenderingOff = true;
                    }
                }
                if (hiddenWear.Count > 0)
                {
                    expiredWear.Clear();

                    if (hiddenWeaponRenderers.Count > 0)
                    {
                        foreach (var wr in hiddenWeaponRenderers)
                        {
                            if (wr == null || !hiddenWear.TryGetValue(wr, out var wRec))
                            {
                                expiredWear.Add(wr);
                                continue;
                            }
                            if (wRec.Body != null && bodies.TryGetValue(wRec.Body.GetInstanceID(), out var wOwn) && (wOwn.WasDead || wOwn.IsCorpse))
                                continue;

                            if (IsCurrentlyHeldWeaponRenderer(wRec.Body, wr))
                            {
                                wr.forceRenderingOff = wRec.SavedForceOff;
                                expiredWear.Add(wr);
                            }
                        }
                        if (expiredWear.Count > 0)
                        {
                            for (int i = 0; i < expiredWear.Count; i++)
                            {
                                var er = expiredWear[i];
                                hiddenWeaponRenderers.Remove(er);
                                if (er != null) hiddenWear.Remove(er);
                            }
                            expiredWear.Clear();
                        }
                    }
                    int curFrame = Time.frameCount;
                    if (lastHiddenWearScanFrame != curFrame && (hiddenWear.Count <= 64 || spawnGuardUntil.Count > 0 || (curFrame & 3) == 0))
                    {
                        lastHiddenWearScanFrame = curFrame;
                        int wearVisits = 0, wearWrites = 0;
                        foreach (var hw in hiddenWear)
                        {
                            wearVisits++;
                            if (hw.Key == null)
                            {
                                expiredWear.Add(hw.Key);
                                continue;
                            }
                            if (!hw.Key.forceRenderingOff)
                            {
                                hw.Key.forceRenderingOff = true;
                                wearWrites++;
                            }
                        }

                        if (expiredWear.Count > 0)
                        {
                            for (int i = 0; i < expiredWear.Count; i++)
                            {
                                hiddenWear.Remove(expiredWear[i]);
                                hiddenWeaponRenderers.Remove(expiredWear[i]);
                            }
                            expiredWear.Clear();
                        }
                    }
                }

                if (shiftedWeapons.Count > 0) EndWeaponShifts();
                FlushImmediateBinds();
                var gameWorld = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null;
                var player = gameWorld != null ? gameWorld.MainPlayer : null;
                if (player == null && Gfl2Cast.Is<HideoutGameWorld>(gameWorld)) player = UnityEngine.Object.FindObjectOfType<HideoutPlayer>();
                bool externalFreecam = ExternalCameraBridge.IsExternalFreecamActive;
                bool externalThirdPerson = ExternalCameraBridge.IsExternalThirdPersonActive;
                bool inspecting = externalFreecam || (player != null && player.IsYourPlayer && player.PlayerBody != null &&
                    player.PlayerBody.PointOfView.Value == EPointOfView.FreeCamera);
                if (player != null && player.FirstPersonPointOfView && !inspecting && !externalThirdPerson)
                {
                    Transform fpWt = player.HandsController?.HandsHierarchy?.Self ?? player.PlayerBones?.Weapon_Root_Anim;
                    if (fpWt != null && sanitizedWeaponChildCount.ContainsKey(fpWt.GetInstanceID()))
                        RestoreWeaponMotionVectorsUnder(fpWt);
                }

                Camera raidCam = Singleton<GameWorld>.Instantiated && EFT.CameraControl.CameraManager.Exist ? EFT.CameraControl.CameraManager.Instance.Camera : null;
                bool hasRaidCam = raidCam != null && raidCam.isActiveAndEnabled;
                Vector3 camPos = hasRaidCam ? raidCam.transform.position : Vector3.zero;
                if (hasRaidCam) GeometryUtility.CalculateFrustumPlanes(raidCam, poseFrustum);
                bool playerAiming = player != null && player.ProceduralWeaponAnimation != null && player.ProceduralWeaponAnimation.IsAiming;
                Camera cmOptic = Singleton<GameWorld>.Instantiated && EFT.CameraControl.CameraManager.Exist && EFT.CameraControl.CameraManager.Instance.OpticCameraManager != null
                    ? EFT.CameraControl.CameraManager.Instance.OpticCameraManager.Camera : null;
                bool hasOpticCam = cmOptic != null && cmOptic.isActiveAndEnabled;
                if (hasOpticCam) GeometryUtility.CalculateFrustumPlanes(cmOptic, opticPoseFrustum);
                int mainBodyId = player != null && player.PlayerBody != null ? player.PlayerBody.GetInstanceID() : 0;
                int crowd = lastVisibleAliveNpcs;
                int visibleAliveCount = 0;
                int enemySecondaryBudget = PerformanceProfile.EnemySecondaryBudget;

                foreach (var pair in originals)
                {
                    var r = pair.Value;
                    if (!r.Alive || !r.Active) continue;
                    int bid = pair.Key;
                    bodies.TryGetValue(bid, out var bOwner);
                    if (bOwner != null && bOwner.Portrait)
                    {
                        ReleaseWorldDollPose(bid);
                        if (bOwner.Body != null && bodyPacks.TryGetValue(bid, out var portPack) && portPack?.Policy != null && portPack.Policy.wearTarkovGear)
                        {
                            try { SyncGearAdaptedMeshes(bOwner.Body, portPack); }
                            catch (Exception ge) { WarnOnce("gear-sync-port:" + bid, "Portrait gear mesh sync warning: " + ge.Message); }
                        }
                        int pLayer = bodyRenderers.TryGetValue(bid, out var prList) && prList.Count > 0 && prList[0] != null
                            ? prList[0].gameObject.layer
                            : ResolveBodyLayer(bOwner.Body, null, "character screen");
                        PoseRefitPortrait(r, bOwner, pLayer);
                        covenantBracelets.SyncBody(bid, bOwner.Body, r, bOwner.BoundCharacterId, bOwner.AllowCovenantVisual, false, false, pLayer, Affinity);
                        continue;
                    }
                    bool dead = IsBodyDead(bid, bOwner);
                    if (dead && bOwner != null && !bOwner.WasDead)
                    {
                        bOwner.WasDead = true;
                        bOwner.DeadSince = Time.unscaledTime;
                        bOwner.StationaryFrames = 0;
                        bOwner.CorpseSettled = false;
                    }
                    else if (!dead && bOwner != null && bOwner.WasDead && !bOwner.IsCorpse)
                    {
                        bOwner.WasDead = false;
                        bOwner.CorpseSettled = false;
                        bOwner.StationaryFrames = 0;
                    }
                    if (player != null && bid == mainBodyId)
                    {
                        bodyVisibleFrame[bid] = Time.frameCount;
                        bool skipOwnSecondary = player.FirstPersonPointOfView && !inspecting && !externalThirdPerson;
                        if (bodyPacks.TryGetValue(bid, out var ownPack) && ownPack?.Policy != null && ownPack.Policy.wearTarkovGear)
                        {
                            try { EnsureCommanderHeadGearPreCullSync(player.PlayerBody, ownPack); }
                            catch (Exception ge) { WarnOnce("gear-sync-own:" + bid, "Local gear mesh sync warning: " + ge.Message); }
                        }
                        SyncLocalFeetMeshForPov(player.PlayerBody, skipOwnSecondary && !dead);

                        ReleaseWorldDollPose(bid);
                        r.Pose(inspecting, false, !player.FirstPersonPointOfView || inspecting || externalThirdPerson, dead, skipOwnSecondary, false);
                        r.WorldBodyFrame = Time.frameCount;
                        if (!dead) PoseWorldDoll(bid,r);
                        PoseLowerBody(player, r, skipOwnSecondary && !dead);

                        int mLayer = bodyRenderers.TryGetValue(bid, out var mrList) && mrList.Count > 0 && mrList[0] != null
                            ? mrList[0].gameObject.layer
                            : player.PlayerBody.gameObject.layer;
                        covenantBracelets.SyncBody(bid, player.PlayerBody, r, bOwner?.BoundCharacterId, true, dead, skipOwnSecondary, mLayer, Affinity);
                        continue;
                    }
                    bool inView = !hasRaidCam;
                    float distSqr = 0f;
                    bool isDownedActor = bodyPlayers.TryGetValue(bid, out var candPlayer) && candPlayer != null && EchelonRescueSystem.IsActorDowned(candPlayer);
                    if (hasRaidCam && bodyRenderers.TryGetValue(bid, out var rList) && rList.Count > 0 && rList[0] != null)
                    {
                        Bounds b = isDownedActor
                            ? new Bounds(candPlayer.Position + Vector3.up * 0.85f, new Vector3(3.2f, 2.6f, 3.2f))
                            : rList[0].bounds;
                        distSqr = (b.center - camPos).sqrMagnitude;
                        inView = distSqr <= 12.25f || GeometryUtility.TestPlanesAABB(poseFrustum, b) ||
                                 (hasOpticCam && GeometryUtility.TestPlanesAABB(opticPoseFrustum, b));
                    }

                    bool isFriendlyNpc = bOwner != null && bOwner.CachedIsFriendly;
                    bool activeView = worldDolls.TryGetValue(bid, out var view) && bOwner != null &&
                        view.Owner == bOwner && view.Rig == r && view.Character == bOwner.BoundCharacterId &&
                        view.Touched == Time.frameCount;
                    // A held item can enter the camera before the smaller
                    // torso bounds do. Both sides of the grip need this pose.
                    if (activeView && view.Visible) inView = true;
                    if (hasRaidCam && !dead && !isDownedActor && bOwner != null && !bOwner.Own && !r.WearsTarkovGear &&
                        !string.IsNullOrEmpty(bOwner.BoundCharacterId) && (isFriendlyNpc || activeView))
                    {
                        bodyObserved.TryGetValue(bid, out var remoteDriver);
                        KeepPartyDrivers(candPlayer, remoteDriver);
                        if (inView && bodyPacks.TryGetValue(bid, out var standingLook) && !standingLook.IsEnemyPack)
                            r.CheckSoles(standingLook.SolePoints);
                    }
                    if (!inView)
                    {
                        ReleaseWorldDollPose(bid);
                        covenantBracelets.SyncBody(bid, bOwner?.Body, r, null, false, true, false, 0, Affinity);
                        continue;
                    }
                    bodyVisibleFrame[bid] = Time.frameCount;
                    if (dead)
                    {
                        ReleaseWorldDollPose(bid);
                        covenantBracelets.SyncBody(bid, bOwner?.Body, r, null, false, true, false, 0, Affinity);
                        var pelvis = r.NativePelvis;
                        if (bOwner != null && pelvis != null)
                        {
                            Vector3 pPos = pelvis.position; Quaternion pRot = pelvis.rotation;
                            bool moved = (pPos - bOwner.LastPelvisPos).sqrMagnitude > 0.000025f || Quaternion.Angle(pRot, bOwner.LastPelvisRot) > 0.15f;
                            if (moved)
                            {
                                bool wasSettled = bOwner.CorpseSettled;
                                bOwner.LastPelvisPos = pPos; bOwner.LastPelvisRot = pRot;
                                bOwner.StationaryFrames = 0; bOwner.CorpseSettled = false;
                                if (wasSettled && bodyRenderers.TryGetValue(bid, out var wakeCorpseList))
                                {
                                    for (int cri = 0; cri < wakeCorpseList.Count; cri++)
                                    {
                                        var csr = wakeCorpseList[cri];
                                        if (csr != null)
                                        {
                                            csr.motionVectorGenerationMode = MotionVectorGenerationMode.Object;
                                            csr.skinnedMotionVectors = true;
                                        }
                                    }
                                }
                            }
                            else if (Time.unscaledTime - bOwner.DeadSince > 2.8f && ++bOwner.StationaryFrames >= 24)
                            {
                                bOwner.CorpseSettled = true;
                                if (bodyRenderers.TryGetValue(bid, out var corpseRList))
                                {
                                    for (int cri = 0; cri < corpseRList.Count; cri++)
                                    {
                                        var csr = corpseRList[cri];
                                        if (csr != null)
                                        {
                                            csr.skinnedMotionVectors = false;
                                            csr.motionVectorGenerationMode = MotionVectorGenerationMode.Camera;
                                        }
                                    }
                                }
                            }
                            if (bOwner.CorpseSettled) continue;
                        }
                        bool skipCorpseSecondary = distSqr > 400f;
                        r.Pose(false, false, !skipCorpseSecondary, true, skipCorpseSecondary, true);
                        continue;
                    }
                    visibleAliveCount++;
                    float fovScalePose = hasOpticCam && cmOptic != null
                        ? Mathf.Clamp(60f / Mathf.Max(4f, cmOptic.fieldOfView), 1f, 12f)
                        : (hasRaidCam ? Mathf.Clamp(60f / Mathf.Max(4f, raidCam.fieldOfView), 1f, 12f) : 1f);
                    float opticalDistSqrPose = distSqr / (fovScalePose * fovScalePose);
                    bool hasBodyRList = bodyRenderers.TryGetValue(bid, out var lodRList);
                    if (Rendering.EftSceneBridge.EnemyCrowdLod && hasBodyRList)
                    {
                        float bone4Thresh = isFriendlyNpc ? 484f : 196f;
                        float bone2Max = isFriendlyNpc ? PerformanceProfile.Bone2MaxDistSqEscort : PerformanceProfile.Bone2MaxDistSqEnemy;
                        var targetQual = opticalDistSqrPose <= bone4Thresh
                            ? SkinQuality.Bone4
                            : (bone2Max > 0f && opticalDistSqrPose > bone2Max ? SkinQuality.Bone1 : SkinQuality.Bone2);
                        for (int ri = 0; ri < lodRList.Count; ri++)
                        {
                            var sr = lodRList[ri];
                            if (sr != null && sr.quality != targetQual) sr.quality = targetQual;
                        }
                    }
                    int interval = 1;
                    if (isFriendlyNpc)
                    {
                        // Escort squad is at most 4 Dolls: keep full-rate posing & skinned motion vectors at all visible distances.
                        interval = 1;
                    }
                    else if (playerAiming)
                    {
                        interval = (crowd > 12 && opticalDistSqrPose > 3600f) ? 2 : 1;
                    }
                    else if (crowd <= 6)
                    {
                        interval = opticalDistSqrPose <= 3600f ? 1 : (opticalDistSqrPose <= 6400f ? 2 : 3);
                    }
                    else if (crowd <= 12)
                    {
                        interval = opticalDistSqrPose <= 2500f ? 1 : (opticalDistSqrPose <= 4900f ? 2 : 3);
                    }
                    else
                    {
                        interval = opticalDistSqrPose <= 2025f ? 1 : (opticalDistSqrPose <= 4225f ? 2 : 3);
                    }
                    if (hasBodyRList)
                    {
                        bool wantSkinnedMv = interval == 1;
                        // Never downgrade living visible characters to MotionVectorGenerationMode.Camera (which emits 0 object MV
                        // against static backgrounds and causes DLSS ghosting trails); keep Object MV even when skinning throttles far away.
                        for (int ri = 0; ri < lodRList.Count; ri++)
                        {
                            var sr = lodRList[ri];
                            if (sr == null) continue;
                            if (Gfl2Bool.SkinnedMotionVectors(sr) != wantSkinnedMv) sr.skinnedMotionVectors = wantSkinnedMv;
                            if (sr.motionVectorGenerationMode != MotionVectorGenerationMode.Object)
                                sr.motionVectorGenerationMode = MotionVectorGenerationMode.Object;
                        }
                    }
                    if (interval > 1 && !(activeView && view.Visible))
                    {
                        int phase = (int)(((uint)bid * 2654435761u) >> 16);
                        if (((Time.frameCount + phase) % interval) != 0) continue;
                    }
                    float escortFullSq = PerformanceProfile.EscortPhysicsFullDistSq;
                    float escortHalfSq = PerformanceProfile.EscortPhysicsHalfDistSq;
                    bool nearEnemyPhysics = !isFriendlyNpc && opticalDistSqrPose <= 256f && enemySecondaryBudget > 0;
                    if (nearEnemyPhysics) enemySecondaryBudget--;
                    bool allowSecondary = isFriendlyNpc || nearEnemyPhysics || (enemyClothPhysicsConfig != null && enemyClothPhysicsConfig.Value);
                    bool fullDetail = allowSecondary && (isFriendlyNpc
                        ? (escortFullSq > 0f && opticalDistSqrPose <= escortFullSq)
                        : opticalDistSqrPose <= (crowd > 10 ? 100f : 196f));
                    // Escort Dolls use tier-configured optical-distance physics: full-rate, half-rate, or smooth rest.
                    bool skipSecondary = !allowSecondary ||
                                         (isFriendlyNpc ? (escortHalfSq <= 0f || opticalDistSqrPose > escortHalfSq) : (crowd > 8 && opticalDistSqrPose > 256f));
                    bool halfRateSecondary = isFriendlyNpc && !skipSecondary && opticalDistSqrPose > escortFullSq;
                    bool skipWeaponShift = opticalDistSqrPose > 484f;
                    if (bOwner?.Body != null && bodyPacks.TryGetValue(bid, out var npcPack) && npcPack?.Policy != null &&
                        npcPack.Policy.wearTarkovGear && ShouldShowWornGearForBody(bOwner.Body, npcPack))
                    {
                        try { EnsureCommanderHeadGearPreCullSync(bOwner.Body, npcPack); }
                        catch (Exception ge) { WarnOnce("gear-sync-npc:" + bid, "NPC gear mesh sync warning: " + ge.Message); }
                    }

                    ReleaseWorldDollPose(bid);
                    r.Pose(false, false, fullDetail, false, skipSecondary, skipWeaponShift, halfRateSecondary, opticalDistSqrPose);
                    r.WorldBodyFrame = Time.frameCount;
                    PoseWorldDoll(bid,r);

                    if (isFriendlyNpc && bOwner?.Body != null)
                    {
                        bool npcVis = bodyRenderers.TryGetValue(bid, out var nrList) && nrList.Count > 0 && nrList[0] != null && !nrList[0].forceRenderingOff;
                        int nLayer = npcVis ? nrList[0].gameObject.layer : bOwner.Body.gameObject.layer;
                        covenantBracelets.SyncBody(bid, bOwner.Body, r, bOwner.BoundCharacterId, npcVis, false, false, nLayer, Affinity);
                    }
                    else
                    {
                        covenantBracelets.SyncBody(bid, bOwner?.Body, r, null, false, true, false, 0, Affinity);
                    }
                }
                lastVisibleAliveNpcs = visibleAliveCount;
                float fovScaleFace = hasOpticCam && cmOptic != null
                    ? Mathf.Clamp(60f / Mathf.Max(4f, cmOptic.fieldOfView), 1f, 12f)
                    : (hasRaidCam ? Mathf.Clamp(60f / Mathf.Max(4f, raidCam.fieldOfView), 1f, 12f) : 1f);
                float invFovFaceSq = 1f / (fovScaleFace * fovScaleFace);
                foreach (var c in changed.Values)
                {
                    if (c.Pack.Motion == null || c.FaceWeights == null || c.Renderer == null || !c.Pack.IsValidSlotMesh(c.Slot, c.Renderer.sharedMesh) || c.SourceRig == null || !c.SourceRig.Alive) continue;
                    int ownerId = c.Owner != null ? c.Owner.GetInstanceID() : 0;
                    bodies.TryGetValue(ownerId, out var faceOwner);
                    bool faceDead = IsBodyDead(ownerId, faceOwner);
                    if (faceDead)
                    {
                        if (!c.DeathFaceApplied)
                        {
                            FacialExpressionEngine.ReleaseRaidFace(ownerId);
                            c.Pack.Motion.ApplyDeathFace(c.Renderer, c.FaceWeights);
                            c.DeathFaceApplied = true;
                        }
                        continue;
                    }
                    if (c.DeathFaceApplied) c.DeathFaceApplied = false;
                    bool isPortraitFace = faceOwner != null && faceOwner.Portrait;
                    bool isSelfFace = !isPortraitFace && player != null && ownerId == mainBodyId;
                    if (!isPortraitFace)
                    {
                        if (isSelfFace)
                        {
                            // Auto-enable self facial expressions for F4 FreeCam, F6/F8 ThirdPerson, AND any external
                            // camera mod (HollywoodCam / SPT-Freecam / BodyCamera) whenever the camera leaves the 1P head!
                            bool camOutsideHead = hasRaidCam && (c.Renderer.bounds.center - camPos).sqrMagnitude > 0.14f;
                            bool selfVisible = !player.FirstPersonPointOfView || inspecting ||
                                               camOutsideHead;
                            if (!selfVisible) continue;
                        }
                        if (!bodyVisibleFrame.TryGetValue(ownerId, out int vf) || vf != Time.frameCount) continue;
                        if (hasRaidCam)
                        {
                            float faceDistSqr = (c.Renderer.bounds.center - camPos).sqrMagnitude;
                            if (faceDistSqr * invFovFaceSq > 324f) continue; // 18m unzoomed; ~72m through 4x optic
                        }
                    }
                    Player facePlayer = null;
                    if (!isPortraitFace)
                        bodyPlayers.TryGetValue(ownerId, out facePlayer);
                    bool faceFriendly = isPortraitFace || isSelfFace || (faceOwner != null && faceOwner.CachedIsFriendly);
                    string faceProfileId = faceOwner != null ? (isPortraitFace ? faceOwner.PreviewProfile : faceOwner.ProfileId) : null;
                    if (isPortraitFace && c.SourceRig.ApplySignatureFace(c.Renderer, c.FaceWeights)) continue;
                    FacialExpressionEngine.ApplyToRenderer(
                        c.Pack.Motion, c.Renderer, isPortraitFace, c.SourceRig.PresentationActive,
                        c.SourceRig.AnimationTime, c.FaceWeights, ownerId, faceProfileId, faceOwner?.BoundCharacterId,
                        facePlayer, isSelfFace, faceFriendly);
                }
            }
        }

        private bool UpdateBody(PlayerBody body, string where, AppearancePack pack)
        {
            if (body == null || body.BodySkins == null || pack == null) return false;
            int bodyId = body.GetInstanceID();
            UnmaskPendingPreview(bodyId);
            bool freshBind = false;
            if (bodyPacks.TryGetValue(bodyId, out var previousPack) && previousPack != pack)
            {
                ClearBody(body);
                freshBind = true;
            }
            bodyPacks[bodyId] = pack;
            OriginalRig ownRig;
            bool isPortrait = where == "character screen";
            bodies.TryGetValue(bodyId, out var owner);
            Player player;
            ObservedPlayerView observed;
            if (owner != null && owner.OwnerHostResolved && !freshBind)
            {
                player = owner.CachedPlayer;
                observed = owner.CachedObserved;
            }
            else
            {
                player = body.GetComponentInParent<Player>();
                observed = player == null && !isPortrait ? body.GetComponentInParent<ObservedPlayerView>() : null;
                if (owner != null)
                {
                    owner.CachedPlayer = player;
                    owner.CachedObserved = observed;
                    owner.OwnerHostResolved = true;
                }
            }
            var poser = isPortrait ? (body.GetComponentInParent<global::MenuPlayerPoser>(true) ?? body.GetComponentInParent<PlayerModelView>(true)?.ModelPlayerPoser) : null;
            if (!originals.TryGetValue(bodyId, out ownRig) || !ownRig.Alive)
            {
                if (ownRig != null) { ClearBody(body); bodyPacks[bodyId] = pack; }
                var available = Available(body.SkeletonRootJoint, new Transform[0]);
                if (!available.ContainsKey("Base HumanPelvis") || !available.ContainsKey("Base HumanHead")) return false;
                ownRig = pack.CreateOriginalRig(available, isPortrait, player, bodyId, observed, poser);
                originals.Add(bodyId, ownRig);
                freshBind = true;
            }
            else
            {
                ownRig.SetOwners(bodyId, player, observed, poser);
            }
            if (freshBind && owner != null) { owner.GearSyncDirty = true; owner.InvalidateFastBind(); }
            if (player != null) bodyPlayers[bodyId] = player; else bodyPlayers.Remove(bodyId);
            if (observed != null) bodyObserved[bodyId] = observed; else bodyObserved.Remove(bodyId);

            // A1: Safe O(1) steady-state fast-path during 0.65s Refresh() sweeps.
            // Verifies live BodySkins slot primaries, rootBones, late Slot-3 FP hands, and SyncEnemyHitboxes config state
            // so async clothing swaps, rootBone resets, or hitbox setting toggles fall through on the exact same tick (0ms delay).
            float nowUnscaled = Time.unscaledTime;
            bool bodyDead = IsBodyDead(bodyId, owner);
            bool headOnly = pack.Policy != null && pack.Policy.headOnlyMode;
            bool curHitboxSync = OriginalRig.SyncEnemyHitboxes;
            bool recentCorpse = owner != null && (owner.IsCorpse || owner.WasDead) && (nowUnscaled - owner.DeadSince < 6.0f);
            bool inSpawnGuard = spawnGuardUntil.TryGetValue(bodyId, out float guardUntil) && nowUnscaled < guardUntil;
            bool wearGearDirty = pack.Policy != null && pack.Policy.wearTarkovGear && (owner == null || owner.GearSyncDirty);
            if (!freshBind && owner != null && owner.FastPack == pack && owner.FastRig == ownRig &&
                owner.FastDeadState == bodyDead && owner.FastHitboxSyncState == curHitboxSync &&
                owner.FastBodySkinCount == body.BodySkins.Count &&
                !recentCorpse && !inSpawnGuard && !wearGearDirty &&
                !pendingImmediateBodies.Contains(bodyId) && nowUnscaled < owner.NextFullAuditAt &&
                owner.FastSeenKeys.Count > 0 && bodyRenderers.TryGetValue(bodyId, out var fastRenderers) &&
                fastRenderers != null && fastRenderers.Count > 0)
            {
                bool allValid = true;
                for (int fi = 0; fi < owner.FastSeenKeys.Count; fi++)
                {
                    int fk = owner.FastSeenKeys[fi];
                    if (!changed.TryGetValue(fk, out var fe) || fe.Owner != body || fe.SourceRig != ownRig ||
                        fe.Renderer == null || fe.Dedicated == null || fe.Renderer.rootBone == null ||
                        fe.Binding?.CurrentHands==false ||
                        (fe.Dedicated.StandaloneAnchor == null && fe.Dedicated.Source == null) ||
                        !pack.IsValidSlotMesh(fe.Slot, fe.Renderer.sharedMesh))
                    {
                        allValid = false;
                        break;
                    }
                }
                // Verify each live BodySkins slot primary renderer still matches our bound Change (catches async swaps,
                // late-arriving Slot 3 FP hands, and rootBone resets immediately instead of waiting for periodic audit!).
                if (allValid)
                {
                    foreach (var kv in body.BodySkins)
                    {
                        int slot = (int)kv.Key;
                        if (slot < 0 || slot > 3 || kv.Value == null || kv.Value._lods == null) continue;
                        if (headOnly && slot != 2)
                        {
                            foreach (var rawLod in kv.Value._lods)
                            {
                                var r = rawLod?.SkinnedMeshRenderer;
                                if (r != null && changed.TryGetValue(r.GetInstanceID(), out var prevEdit) && prevEdit.Owner == body)
                                {
                                    allValid = false;
                                    break;
                                }
                            }
                            if (!allValid) break;
                            continue;
                        }
                        var skeleton = slot == 3 ? body.SkeletonHands : body.SkeletonRootJoint;
                        SkinnedMeshRenderer primary = null;
                        foreach (var sourceLod in kv.Value._lods)
                            if (sourceLod != null && sourceLod.SkinnedMeshRenderer != null && sourceLod.SkinnedMeshRenderer.sharedMesh != null && sourceLod.SkinnedMeshRenderer.rootBone != null)
                            { primary = sourceLod.SkinnedMeshRenderer; break; }
                        if (primary == null && slot != 3 && skeleton != null)
                        {
                            foreach (var sourceLod in kv.Value._lods)
                                if (sourceLod != null && sourceLod.SkinnedMeshRenderer != null)
                                { primary = sourceLod.SkinnedMeshRenderer; break; }
                        }
                        if (primary == null) continue;
                        int pk = primary.GetInstanceID();
                        if (!owner.FastSeenKeys.Contains(pk) || !changed.TryGetValue(pk, out var slotEdit) ||
                            slotEdit.Dedicated == null || slotEdit.Dedicated.Source != primary ||
                            slotEdit.Renderer == null || slotEdit.Renderer.rootBone == null ||
                            (slot == 3
                                ? slotEdit.Renderer.rootBone != primary.rootBone
                                : (slotEdit.Renderer.rootBone.name != "Base HumanPelvis" && slotEdit.Renderer.rootBone != primary.rootBone)))
                        {
                            allValid = false;
                            break;
                        }
                    }
                }
                if (allValid)
                {
                    for (int li = 0; li < owner.FastLodKeys.Count; li++)
                    {
                        int lk = owner.FastLodKeys[li];
                        if (!nativeLods.TryGetValue(lk, out var nl) || nl.Group == null)
                        {
                            allValid = false;
                            break;
                        }
                    }
                }
                if (allValid)
                {
                    liveBodies.Add(bodyId);
                    for (int fi = 0; fi < owner.FastSeenKeys.Count; fi++) seen.Add(owner.FastSeenKeys[fi]);
                    for (int li = 0; li < owner.FastLodKeys.Count; li++) activeLods.Add(owner.FastLodKeys[li]);
                    if (nowUnscaled >= owner.NextWearScan)
                    {
                        HideIncompatibleWear(body);
                        owner.NextWearScan = nowUnscaled + 2.5f;
                    }
                    if (pack.Policy != null && pack.Policy.wearTarkovGear)
                    {
                        try { EnsureCommanderHeadGearPreCullSync(body, pack); }
                        catch (Exception ge) { WarnOnce("gear-sync-fast:" + bodyId, "Fast gear mesh sync warning: " + ge.Message); }
                    }
                    return true;
                }
                owner.InvalidateFastBind();
            }

            if (owner != null) { owner.FastSeenKeys.Clear(); owner.FastLodKeys.Clear(); }
            if (!isPortrait) ownRig.SyncHitboxesImmediate(bodyDead);
            if (!bodyRenderers.TryGetValue(bodyId, out var renderList)) { renderList = new List<SkinnedMeshRenderer>(4); bodyRenderers[bodyId] = renderList; }
            else renderList.Clear();
            liveBodies.Add(bodyId);
            var profile = CurrentProfile();
            string equipIdStr = body.Equipment?.Id.ToString();
            bool local = owner != null && (owner.Portrait ? IsOwnPortraitBody(owner, profile) :
                player != null ? player.IsYourPlayer : owner.Own || actors?.IsLocal(owner.ProfileId, equipIdStr) == true ||
                (profile != null && owner.ProfileId == profile.Id));
            if (owner != null)
            {
                string selId = SelectionFor(owner, profile);
                var selChoice = catalog.Find(selId);
                owner.BoundCharacterId = selChoice?.Character?.id;
                bool isFriendly = !isPortrait && !local && IsFriendlyActor(owner.ProfileId, equipIdStr, player);
                owner.CachedIsFriendly = isFriendly;
                owner.AllowCovenantVisual = isPortrait || local || isFriendly;
            }
            int visibleParts = 0;
            bool bound0 = false, bound1 = false, bound2 = false;
            SkinnedMeshRenderer donor = null;
            foreach (var kv in body.BodySkins)
            {
                int slot = (int)kv.Key;
                if (slot < 0 || slot > 3 || kv.Value == null || kv.Value._lods == null) continue;
                if (headOnly && slot != 2)
                {
                    var rawGroup = kv.Value.GetComponentInChildren<LODGroup>(true);
                    if (rawGroup != null && nativeLods.TryGetValue(rawGroup.GetInstanceID(), out var prevLod))
                    {
                        prevLod.Restore();
                        nativeLods.Remove(rawGroup.GetInstanceID());
                    }
                    foreach (var rawLod in kv.Value._lods)
                    {
                        var r = rawLod?.SkinnedMeshRenderer;
                        if (r == null) continue;
                        if (donor == null && slot != 3 && r.sharedMesh != null && r.rootBone != null) donor = r;
                        if (changed.TryGetValue(r.GetInstanceID(), out var prevEdit) && prevEdit.Owner == body)
                        {
                            RestoreChange(prevEdit);
                            changed.Remove(r.GetInstanceID());
                        }
                        if (hiddenSkinLods.TryGetValue(r, out var prevSkinHidden))
                        {
                            r.forceRenderingOff = prevSkinHidden.SavedForceOff;
                            hiddenSkinLods.Remove(r);
                        }
                        if (hiddenWear.TryGetValue(r, out var prevHidden))
                        {
                            r.forceRenderingOff = prevHidden.SavedForceOff;
                            hiddenWear.Remove(r);
                            hiddenWeaponRenderers.Remove(r);
                        }
                    }
                    continue;
                }
                var skeleton = slot == 3 ? body.SkeletonHands : body.SkeletonRootJoint;
                SkinnedMeshRenderer primary = null;
                foreach (var sourceLod in kv.Value._lods)
                    if (sourceLod != null && sourceLod.SkinnedMeshRenderer != null && sourceLod.SkinnedMeshRenderer.sharedMesh != null && sourceLod.SkinnedMeshRenderer.rootBone != null)
                    { primary = sourceLod.SkinnedMeshRenderer; break; }
                if (primary == null && slot != 3 && skeleton != null)
                {
                    foreach (var sourceLod in kv.Value._lods)
                        if (sourceLod != null && sourceLod.SkinnedMeshRenderer != null)
                        { primary = sourceLod.SkinnedMeshRenderer; break; }
                }
                if (primary == null) continue;
                if (donor == null && slot != 3) donor = primary;
                if (hiddenSkinLods.TryGetValue(primary, out var previousSkinRec))
                {
                    primary.forceRenderingOff = previousSkinRec.SavedForceOff;
                    hiddenSkinLods.Remove(primary);
                }
                if (hiddenWear.TryGetValue(primary, out var previousRec))
                {
                    primary.forceRenderingOff = previousRec.SavedForceOff;
                    hiddenWear.Remove(primary);
                    hiddenWeaponRenderers.Remove(primary);
                }
                var applied = BindSlot(body, pack, ownRig, skeleton, primary, slot, where, local, owner);
                if (applied == null) continue;
                LODGroup group = null;
                if (owner == null || !owner.CachedSlotLodGroups.TryGetValue(slot, out group) || group == null)
                {
                    group = kv.Value.GetComponentInChildren<LODGroup>(true);
                    if (owner != null && group != null) owner.CachedSlotLodGroups[slot] = group;
                }
                if (group != null)
                {
                    int id = group.GetInstanceID();
                    if (!nativeLods.TryGetValue(id, out var original))
                    {
                        float prevSize = group.size;
                        original = new NativeLod { Group = group, Original = group.GetLODs(), Fade = group.fadeMode, Cross = group.animateCrossFading, SavedSize = prevSize < 0.05f ? prevSize : 0f };
                        nativeLods.Add(id, original); group.fadeMode = LODFadeMode.None; group.animateCrossFading = false;
                        if (prevSize < 0.05f) group.size = 0.5f;
                    }
                    if (original.Primary != applied)
                    {
                        group.SetLODs(new[] { new LOD(0f, new Renderer[] { applied }) }); original.Primary = applied;
                    }
                    activeLods.Add(id);
                    owner?.FastLodKeys.Add(id);
                    foreach (var level in original.Original) foreach (var r in level.renderers) if (r != primary) HideSkinLodRenderer(body, r);
                }
                if (where == "character screen" && slot == 2) NativeHeadLighting.PreviewLayer = primary.gameObject.layer;
                foreach (var lod in kv.Value._lods)
                {
                    var other = lod == null ? null : lod.SkinnedMeshRenderer;
                    if (other == null || other == primary) continue;
                    if (changed.TryGetValue(other.GetInstanceID(), out var previous) && previous.Owner == body)
                    {
                        RestoreChange(previous); changed.Remove(other.GetInstanceID());
                    }
                    HideSkinLodRenderer(body, other);
                }
                if (slot == 0) bound0 = true;
                else if (slot == 1) bound1 = true;
                else if (slot == 2) bound2 = true;
                if (slot != 3) { ++visibleParts; renderList.Add(applied); }
                if (notices.Add("ok:" + where + ":" + slot)) Logger.LogInfo("Bound " + kv.Key + " to the native " + where + " skeleton.");
            }
            if (headOnly ? !bound2 : (!bound0 || !bound1 || !bound2))
            {
                for (int slot = 0; slot < 3; slot++)
                {
                    if (headOnly && slot != 2) continue;
                    if ((slot == 0 && bound0) || (slot == 1 && bound1) || (slot == 2 && bound2)) continue;
                    var applied = BindStandaloneSlot(body, pack, ownRig, body.SkeletonRootJoint, donor, slot, where, local, owner);
                    if (applied == null) continue;
                    if (where == "character screen" && slot == 2) NativeHeadLighting.PreviewLayer = applied.gameObject.layer;
                    ++visibleParts;
                    renderList.Add(applied);
                    if (notices.Add("ok-standalone:" + where + ":" + slot)) Logger.LogInfo("Bound standalone slot " + (EBodyModelPart)slot + " to the native " + where + " skeleton.");
                }
            }
            if (visibleParts > 0 && (freshBind || owner == null || recentCorpse || nowUnscaled >= owner.NextWearScan))
            {
                HideIncompatibleWear(body);
                if (owner != null) owner.NextWearScan = nowUnscaled + (recentCorpse ? 0.6f : 2.5f);
            }
            if (pack.Policy != null && pack.Policy.wearTarkovGear)
            {
                try { SyncGearAdaptedMeshes(body, pack); }
                catch (Exception ge) { WarnOnce("gear-sync-bind:" + bodyId, "Bind gear mesh sync warning: " + ge.Message); }
            }
            bool completeBind = headOnly ? (visibleParts >= 1) : (visibleParts == 3);
            if (owner != null && completeBind && owner.FastSeenKeys.Count > 0)
            {
                owner.FastPack = pack;
                owner.FastRig = ownRig;
                owner.FastDeadState = bodyDead;
                owner.FastHitboxSyncState = curHitboxSync;
                owner.FastBodySkinCount = body.BodySkins.Count;
                owner.NextFullAuditAt = nowUnscaled + 4.5f;
            }
            else if (owner != null)
            {
                owner.InvalidateFastBind();
            }
            return completeBind;
        }

        private SkinnedMeshRenderer BindStandaloneSlot(PlayerBody body, AppearancePack pack, OriginalRig rig, Skeleton skeleton,
            SkinnedMeshRenderer donor, int slot, string where, bool local, BodyOwner owner)
        {
            if (body == null || skeleton == null) return null;
            Transform hostParent = body.MeshTransform != null ? body.MeshTransform : body.transform;
            string anchorName = "WardrobeSlot_" + slot;
            Transform anchor = hostParent.Find(anchorName);
            int layer = ResolveBodyLayer(body, donor, where);
            if (anchor == null)
            {
                var go = new GameObject(anchorName);
                go.layer = layer;
                go.transform.SetParent(hostParent, false);
                anchor = go.transform;
            }
            else if (anchor.gameObject.layer != layer)
            {
                anchor.gameObject.layer = layer;
            }

            int key = anchor.GetInstanceID();
            if (changed.TryGetValue(key, out var old))
            {
                var target = old.Renderer;
                if (old.Owner == body && old.SourceRig == rig && target != null && pack.IsValidSlotMesh(slot, target.sharedMesh) &&
                    old.Binding?.CurrentHands!=false &&
                    old.Dedicated != null && old.Dedicated.StandaloneAnchor == anchor)
                {
                    if (target.rootBone == null && old.Binding.Bones.Length > 0) target.bones = old.Binding.Bones;
                    old.Dedicated.SyncVisibility();
                    seen.Add(key);
                    owner?.FastSeenKeys.Add(key);
                    return target;
                }
                RestoreChange(old); changed.Remove(key);
                var go = new GameObject(anchorName);
                go.layer = layer;
                go.transform.SetParent(hostParent, false);
                anchor = go.transform;
                key = anchor.GetInstanceID();
            }

            var lookup = Available(skeleton, donor != null ? donor.bones : Array.Empty<Transform>());
            if (lookup.Count == 0) { UnityEngine.Object.Destroy(anchor.gameObject); return null; }
            var binding = BindAppearanceSlot(body,pack,lookup,slot,rig,local,where);
            if (binding == null) { UnityEngine.Object.Destroy(anchor.gameObject); return null; }
            var materials = binding.Materials ?? pack.Materials(slot);
            if (materials == null) { binding.Hand?.Dispose(); UnityEngine.Object.Destroy(anchor.gameObject); return null; }
            Transform rootBone = lookup.TryGetValue("Base HumanPelvis", out var pelvis) && pelvis != null ? pelvis :
                (donor != null && donor.rootBone != null ? donor.rootBone : anchor);
            bool portrait = where == "character screen";
            var edit = new Change { Pack = pack, Owner = body, SourceRig = rig, Before = null, After = binding.Mesh, Binding = binding, Slot = slot };
            try
            {
                edit.Dedicated = new OutfitRenderer(anchor, rootBone, layer, portrait, donor, body, slot, local || portrait);
                edit.Renderer = edit.Dedicated.Renderer; dedicatedSkins.Add(edit.Renderer, edit.Dedicated); dedicatedSkinList.Add(edit.Dedicated);
                var renderer = edit.Renderer;
                bool hideFpHands = slot == 1 && local && !portrait && body.PointOfView != null && body.PointOfView.Value == EPointOfView.FirstPerson;
                renderer.bones = binding.Bones;
                renderer.sharedMesh = slot == 3 ? binding.Mesh : pack.ResolveSlotMesh(slot, hideFpHands);
                renderer.sharedMaterials = materials;
                renderer.quality = (local || portrait || !Rendering.EftSceneBridge.EnemyCrowdLod) ? SkinQuality.Bone4 : SkinQuality.Bone2;
                renderer.localBounds = new Bounds(Vector3.zero, (local || portrait) ? new Vector3(4.4f, 4.4f, 4.4f) : new Vector3(2.8f, 3.2f, 2.8f));
                if (slot == 2 && pack.Motion != null)
                {
                    edit.FaceWeights = new float[pack.Motion.ShapeCount];
                    for (int i = 0; i < edit.FaceWeights.Length; i++) edit.FaceWeights[i] = float.NaN;
                    if (IsBodyDead(body.GetInstanceID(), owner)) pack.Motion.ApplyDeathFace(renderer, edit.FaceWeights);
                    else pack.Motion.ApplyFace(renderer, rig.PresentationActive, rig.AnimationTime, edit.FaceWeights);
                }
                if (pack.UsesNativeMaterials)
                {
                    edit.Registered = true; edit.Native = pack.OriginalLibrary?.Layer;
                    var hostPlayer = body.GetComponentInParent<Player>();
                    if (edit.Native != null)
                    {
                        string actorId = portrait && owner != null ? PreviewOwner(owner) : owner?.ProfileId;
                        actorId = actorId ?? sync.FindEscort(null, body.Equipment?.Id)?.profileId ?? sync.ProfileForEquipment(body.Equipment?.Id);
                        if (local)
                        {
                            bool localScav = body.PlayerSide != null && body.PlayerSide.Value == EPlayerSide.Savage;
                            actorId = localScav
                                ? (owner?.ProfileId ?? CurrentScavProfile()?.Id ?? actorId)
                                : (sync.SelfProfileId ?? CurrentProfile()?.Id ?? actorId);
                        }
                        Transform actorRoot = body.transform;
                        foreach (var component in body.GetComponentsInParent<MonoBehaviour>(true)) if (Gfl2Cast.Is<IPlayer>(component)) { actorRoot = component.transform; break; }
                        var corpse = body.GetComponentInParent<EFT.Interactive.Corpse>(); if (corpse != null) actorRoot = corpse.transform;
                        edit.Native.Register(renderer, rig, slot, portrait, hostPlayer, actorRoot, local, actorId);
                    }
                }
                if (skinsMasked || cameraDepth != 0) edit.Dedicated.BeginCamera(); else edit.Dedicated.SyncVisibility();
                changed.Add(key, edit); seen.Add(key); owner?.FastSeenKeys.Add(key);
                return renderer;
            }
            catch
            {
                RestoreChange(edit);
                if (anchor != null) UnityEngine.Object.Destroy(anchor.gameObject);
                throw;
            }
        }

        private SkinnedMeshRenderer BindSlot(PlayerBody body, AppearancePack pack, OriginalRig rig, Skeleton skeleton,
            SkinnedMeshRenderer source, int slot, string where, bool local, BodyOwner owner)
        {
            int key = source.GetInstanceID();
            if (changed.TryGetValue(key, out var old))
            {
                var target = old.Renderer;
                if (old.Owner == body && old.SourceRig == rig && target != null && pack.IsValidSlotMesh(slot, target.sharedMesh) &&
                    old.Binding?.CurrentHands!=false &&
                    old.Dedicated != null && old.Dedicated.Source == source &&
                    target.rootBone != null &&
                    (slot == 3 ? target.rootBone == source.rootBone : (target.rootBone.name == "Base HumanPelvis" || target.rootBone == source.rootBone)))
                {
                    seen.Add(key); owner?.FastSeenKeys.Add(key); return target;
                }
                RestoreChange(old); changed.Remove(key);
            }
            var stockBones = source.bones;
            var lookup = Available(skeleton, stockBones);
            if (lookup.Count == 0) return null;
            var binding = BindAppearanceSlot(body,pack,lookup,slot,rig,local,where);
            if (binding == null)
            {
                WarnOnce("bones:" + where + slot, "Waiting for the skeleton for slot " + slot + " in " + where + ".");
                return null;
            }
            var materials = binding.Materials ?? pack.Materials(slot);
            if (materials == null) { binding.Hand?.Dispose(); return null; }
            Transform preferredRoot = slot != 3 && lookup.TryGetValue("Base HumanPelvis", out var pelvisRoot) && pelvisRoot != null ? pelvisRoot : source.rootBone;
            var edit = new Change { Pack = pack, Owner = body, SourceRig = rig, Before = source.sharedMesh, After = binding.Mesh, Binding = binding, Slot = slot };
            try
            {
                bool portrait = where == "character screen";
                edit.Dedicated = new OutfitRenderer(source, preferredRoot, slot, local || portrait);
                edit.Renderer = edit.Dedicated.Renderer; dedicatedSkins.Add(edit.Renderer, edit.Dedicated); dedicatedSkinList.Add(edit.Dedicated);
                var renderer = edit.Renderer;
                bool hideFpHands = slot == 1 && local && !portrait && body.PointOfView != null && body.PointOfView.Value == EPointOfView.FirstPerson;
                renderer.bones = binding.Bones;
                renderer.sharedMesh = slot == 3 ? binding.Mesh : pack.ResolveSlotMesh(slot, hideFpHands);
                renderer.sharedMaterials = materials;
                renderer.quality = (local || portrait || !Rendering.EftSceneBridge.EnemyCrowdLod) ? SkinQuality.Bone4 : SkinQuality.Bone2;
                renderer.localBounds = new Bounds(Vector3.zero, (local || portrait) ? new Vector3(4.4f, 4.4f, 4.4f) : new Vector3(2.8f, 3.2f, 2.8f));
                if (slot == 2 && pack.Motion != null)
                {
                    edit.FaceWeights = new float[pack.Motion.ShapeCount];
                    for (int i = 0; i < edit.FaceWeights.Length; i++) edit.FaceWeights[i] = float.NaN;
                    if (IsBodyDead(body.GetInstanceID(), owner)) pack.Motion.ApplyDeathFace(renderer, edit.FaceWeights);
                    else pack.Motion.ApplyFace(renderer, rig.PresentationActive, rig.AnimationTime, edit.FaceWeights);
                }
                if (pack.UsesNativeMaterials)
                {
                    edit.Registered = true; edit.Native = pack.OriginalLibrary?.Layer;
                    var hostPlayer = body.GetComponentInParent<Player>();
                    if (edit.Native != null)
                    {
                        string actorId = portrait && owner != null ? PreviewOwner(owner) : owner?.ProfileId;
                        actorId = actorId ?? sync.FindEscort(null, body.Equipment?.Id)?.profileId ?? sync.ProfileForEquipment(body.Equipment?.Id);
                        if (local)
                        {
                            bool localScav = body.PlayerSide != null && body.PlayerSide.Value == EPlayerSide.Savage;
                            actorId = localScav
                                ? (owner?.ProfileId ?? CurrentScavProfile()?.Id ?? actorId)
                                : (sync.SelfProfileId ?? CurrentProfile()?.Id ?? actorId);
                        }
                        Transform actorRoot = body.transform;
                        foreach (var component in body.GetComponentsInParent<MonoBehaviour>(true)) if (Gfl2Cast.Is<IPlayer>(component)) { actorRoot = component.transform; break; }
                        var corpse = body.GetComponentInParent<EFT.Interactive.Corpse>(); if (corpse != null) actorRoot = corpse.transform;
                        edit.Native.Register(renderer, rig, slot, portrait, hostPlayer, actorRoot, local, actorId);
                    }
                }
                if (edit.Dedicated != null)
                {
                    if (skinsMasked || cameraDepth != 0) edit.Dedicated.BeginCamera(); else edit.Dedicated.SyncVisibility();
                }
                changed.Add(key, edit); seen.Add(key); owner?.FastSeenKeys.Add(key);
                return renderer;
            }
            catch { RestoreChange(edit); throw; }
        }

        private void OnDestroy()
        {
            RestoreVisibleDrivers();
            ClearWorldAppearances();
            EndWeaponShifts();
            RestoreAllWeaponMotionVectors();
            if (earlyShiftRestorer != null) { UnityEngine.Object.Destroy(earlyShiftRestorer); earlyShiftRestorer = null; }
            if (gearBakeScratchMesh != null) { UnityEngine.Object.Destroy(gearBakeScratchMesh); gearBakeScratchMesh = null; }
            torsoEnvelopeCache.Clear();
            EndSkinMask();
            covenantBracelets.Dispose();
            tacticalHud?.Dispose(); tacticalHud = null;
            echelon?.Dispose(); echelon = null;
            voiceEvents?.Dispose(); voiceEvents = null;
            interactions?.Dispose(); interactions = null;
            subtitles?.Dispose(); subtitles = null;
            Audio?.Dispose(); Audio = null;
            WeaponFireTracker.Reset();
            FacialExpressionEngine.Reset();
            FacialLipSyncEnvelope.Clear();
            MiyakoHighlightBridge.Reset();
            ExternalCameraBridge.Reset();
            Instance = null;
            PreviewResources.Reset();
            AppearanceLifecycle.Reset();
            bodies.Clear(); pendingImmediateBodies.Clear(); spawnGuardUntil.Clear(); bodyRenderers.Clear(); bodyPlayers.Clear(); bodyVisibleFrame.Clear();
            foreach (var edit in changed.Values) RestoreChange(edit);
            changed.Clear();
            ReleaseLowerBody();
            if (_preCullCb != null) Camera.onPreCull -= _preCullCb;
            if (_postRenderCb != null) Camera.onPostRender -= _postRenderCb;
            RemovePreSkinningPlayerLoop();
            FlushPendingPreviewMasks(true);
            NativeHeadLighting.AppearanceVisible = false;
            foreach (var pair in hiddenWear) if (pair.Key != null) pair.Key.forceRenderingOff = pair.Value.SavedForceOff;
            hiddenWear.Clear();
            hiddenWeaponRenderers.Clear();
            foreach (var pair in hiddenSkinLods) if (pair.Key != null) pair.Key.forceRenderingOff = pair.Value.SavedForceOff;
            hiddenSkinLods.Clear();
            foreach (var l in nativeLods.Values) l.Restore(); nativeLods.Clear();
            EndSignaturePreview();
            foreach (var rig in originals.Values) rig.Dispose(); originals.Clear();
            wardrobe?.Dispose(); catalog?.Dispose(); bodyPacks.Clear();
            Rendering.AsyncFileReplace.FlushAllSync(4000);
            AdaptiveMemoryGovernor.Reset();
            NativeMemoryProbe.Dispose();
            SignatureVisual.ReleaseStudio();
            if (ambientPatch != null) ambientPatch.UnpatchSelf();
            activeViews.Clear();
        }
    }
}
