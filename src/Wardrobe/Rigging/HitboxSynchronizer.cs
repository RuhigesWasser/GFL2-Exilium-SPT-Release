using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using Diz.Skinning;
using EFT;
using EFT.NextObservedPlayer;
using HarmonyLib;
#pragma warning disable 0649

namespace Gfl2.Destroyer
{
    internal sealed partial class OriginalRig : IDisposable, Tarkov.CharacterRendering.ICharacterRenderAnchor
    {

        private static object ResolveHitboxHost(Player player, ObservedPlayerView observed)
        {
            if (player != null && !player.IsYourPlayer) return player;
            if (observed != null && observed.IsAI) return observed;
            return null;
        }

        internal void SetOwners(int bodyId, Player player, ObservedPlayerView observed, global::MenuPlayerPoser poser)
        {
            ownerBodyId = bodyId;
            object nextHost = (object)player ?? (object)observed ?? poser;
            if (!Gfl2Ref.Same(cachedGripHost, nextHost))
            {
                cachedGripHost = null;
                cachedMarkers = null;
                cachedGripRefs = null;
                cachedLimbsHost = null;
                cachedLimbsIk = null;
            }
            object nextHbHost = ResolveHitboxHost(player, observed);
            if (!Gfl2Ref.Same(hitboxBoundHost, nextHbHost))
                RestoreHitboxes();
            ownerPlayer = player;
            ownerObserved = observed;
            ownerPoser = poser;
        }

        private int ResolveHitboxBoneIndex(EBodyPartColliderType ctype, EBodyPart partType)
        {
            switch (ctype)
            {
                case EBodyPartColliderType.HeadCommon:
                case EBodyPartColliderType.ParietalHead:
                case EBodyPartColliderType.BackHead:
                case EBodyPartColliderType.Ears:
                case EBodyPartColliderType.Eyes:
                case EBodyPartColliderType.Jaw:
                    return headIndex;
                case EBodyPartColliderType.NeckFront:
                case EBodyPartColliderType.NeckBack:
                    return neckIndex;
                case EBodyPartColliderType.RibcageUp:
                case EBodyPartColliderType.RightSideChestUp:
                case EBodyPartColliderType.LeftSideChestUp:
                case EBodyPartColliderType.SpineTop:
                    return chestIndex >= 0 ? chestIndex : sourceRoot;
                case EBodyPartColliderType.RibcageLow:
                case EBodyPartColliderType.RightSideChestDown:
                case EBodyPartColliderType.LeftSideChestDown:
                case EBodyPartColliderType.SpineDown:
                    return spine2Index >= 0 ? spine2Index : (chestIndex >= 0 ? chestIndex : sourceRoot);
                case EBodyPartColliderType.Pelvis:
                case EBodyPartColliderType.PelvisBack:
                    return sourceRoot;
                case EBodyPartColliderType.LeftUpperArm:
                    return limbs != null ? limbs[0].A : -1;
                case EBodyPartColliderType.LeftForearm:
                    return limbs != null ? limbs[0].B : -1;
                case EBodyPartColliderType.RightUpperArm:
                    return limbs != null ? limbs[1].A : -1;
                case EBodyPartColliderType.RightForearm:
                    return limbs != null ? limbs[1].B : -1;
                case EBodyPartColliderType.LeftThigh:
                    return limbs != null ? limbs[2].A : -1;
                case EBodyPartColliderType.LeftCalf:
                    return limbs != null ? limbs[2].B : -1;
                case EBodyPartColliderType.RightThigh:
                    return limbs != null ? limbs[3].A : -1;
                case EBodyPartColliderType.RightCalf:
                    return limbs != null ? limbs[3].B : -1;
            }
            switch (partType)
            {
                case EBodyPart.Head: return headIndex;
                case EBodyPart.Chest: return chestIndex >= 0 ? chestIndex : sourceRoot;
                case EBodyPart.Stomach: return spine2Index >= 0 ? spine2Index : sourceRoot;
                case EBodyPart.LeftArm: return limbs != null ? limbs[0].A : -1;
                case EBodyPart.RightArm: return limbs != null ? limbs[1].A : -1;
                case EBodyPart.LeftLeg: return limbs != null ? limbs[2].A : -1;
                case EBodyPart.RightLeg: return limbs != null ? limbs[3].A : -1;
                default: return -1;
            }
        }

        private PlayerBones ResolveHitboxPlayerBones(out object hostKey)
        {
            hostKey = null;
            if (portrait) return null;
            if (ownerPlayer != null)
            {
                if (ownerPlayer.IsYourPlayer) return null;
                hostKey = ownerPlayer;
                return ownerPlayer.PlayerBones;
            }
            if (ownerObserved != null && ownerObserved.IsAI)
            {
                hostKey = ownerObserved;
                return ownerObserved.PlayerBones;
            }
            return null;
        }

        internal void SyncHitboxesImmediate(bool dead)
        {
            SyncEnemyHitboxesLive(dead);
        }

        private void EnsureHitboxBindings()
        {
            var pb = ResolveHitboxPlayerBones(out object hostKey);
            EnsureResolvedHitboxBindings(pb, hostKey);
        }

        private void EnsureResolvedHitboxBindings(PlayerBones pb, object hostKey)
        {
            if (pb == null || hostKey == null) return;
            if (Gfl2Ref.Same(hitboxBoundHost, hostKey) && hitboxBindings != null) return;
            RestoreHitboxes();
            hitboxBoundHost = hostKey;

            var list = new List<HitboxBinding>(32);
            var seenCols = new HashSet<int>();

            Vector3 nativeHeadCenterWorld = Vector3.zero;
            bool hasNativeHeadCenter = false;
            if (pb.BodyPartColliders != null)
            {
                for (int i = 0; i < pb.BodyPartColliders.Length; i++)
                {
                    var bpc = pb.BodyPartColliders[i];
                    if (bpc?.Collider == null) continue;
                    if (bpc.BodyPartColliderType == EBodyPartColliderType.HeadCommon)
                    {
                        Vector3 lc = Gfl2Cast.Is<SphereCollider>(bpc.Collider, out var s0) ? s0.center :
                                     (Gfl2Cast.Is<CapsuleCollider>(bpc.Collider, out var c0) ? c0.center :
                                     (Gfl2Cast.Is<BoxCollider>(bpc.Collider, out var b0) ? b0.center : Vector3.zero));
                        nativeHeadCenterWorld = bpc.Collider.transform.TransformPoint(lc);
                        hasNativeHeadCenter = true;
                        break;
                    }
                }
            }
            if (!hasNativeHeadCenter && pb.Head?.Original != null)
            {
                nativeHeadCenterWorld = pb.Head.Original.position + pb.Head.Original.up * 0.075f;
                hasNativeHeadCenter = true;
            }

            void AddCollider(BodyPartCollider bpc)
            {
                if (bpc == null || bpc.Collider == null) return;
                int cid = bpc.Collider.GetInstanceID();
                if (!seenCols.Add(cid)) return;
                int bi = ResolveHitboxBoneIndex(bpc.BodyPartColliderType, bpc.BodyPartType);
                bool isHeadZone = (bi == headIndex || bi == neckIndex || bpc.BodyPartType == EBodyPart.Head);
                if (isHeadZone && headIndex >= 0) bi = headIndex;
                if (bi < 0 || bi >= proxy.Length || proxy[bi] == null) return;
                if (!isHeadZone && (policy == null || !policy.mascotMode) && driver[bi] == null) return;

                var hb = new HitboxBinding
                {
                    Col = bpc.Collider,
                    ColTr = bpc.Collider.transform,
                    BoneIndex = bi,
                    IsHead = isHeadZone
                };
                if (Gfl2Cast.Is<SphereCollider>(bpc.Collider, out var sc))
                {
                    hb.Col = sc;
                    hb.SavedCenter = sc.center;
                    hb.SavedRadius = sc.radius;
                    if (isHeadZone && hasNativeHeadCenter)
                        hb.SubZoneLocalOffset = sc.center - hb.ColTr.InverseTransformPoint(nativeHeadCenterWorld);
                    list.Add(hb);
                }
                else if (Gfl2Cast.Is<CapsuleCollider>(bpc.Collider, out var cc))
                {
                    hb.Col = cc;
                    hb.SavedCenter = cc.center;
                    hb.SavedRadius = cc.radius;
                    hb.SavedHeight = cc.height;
                    if (isHeadZone && hasNativeHeadCenter)
                        hb.SubZoneLocalOffset = cc.center - hb.ColTr.InverseTransformPoint(nativeHeadCenterWorld);
                    list.Add(hb);
                }
                else if (Gfl2Cast.Is<BoxCollider>(bpc.Collider, out var bc))
                {
                    hb.Col = bc;
                    hb.SavedCenter = bc.center;
                    hb.SavedSize = bc.size;
                    if (isHeadZone && hasNativeHeadCenter)
                        hb.SubZoneLocalOffset = bc.center - hb.ColTr.InverseTransformPoint(nativeHeadCenterWorld);
                    list.Add(hb);
                }
            }

            if (pb.BodyPartColliders != null)
            {
                for (int i = 0; i < pb.BodyPartColliders.Length; i++)
                    AddCollider(pb.BodyPartColliders[i]);
            }
            if (pb.ArmorPlateColliders != null)
            {
                for (int i = 0; i < pb.ArmorPlateColliders.Length; i++)
                    AddCollider(pb.ArmorPlateColliders[i]);
            }

            hitboxBindings = list.ToArray();
            // Scale head hitboxes directly to measured 3D GFL2 head envelope (normal anime ~0.85..1.05x, Lumi/GreenMew ~1.9..2.25x)
            hitboxHeadScale = Mathf.Clamp((measuredHeadRadius * modelScale) / 0.105f, 0.80f, 2.25f);
        }

        private void SyncEnemyHitboxesLive(bool dead)
        {
            var pb = ResolveHitboxPlayerBones(out var hostKey);
            if (pb == null) return;
            if (!SyncEnemyHitboxes || dead)
            {
                if (hitboxesActive) RestoreHitboxes();
                return;
            }
            EnsureResolvedHitboxBindings(pb, hostKey);
            if (hitboxBindings == null || hitboxBindings.Length == 0)
            {
                return;
            }

            hitboxesActive = true;
            bool isMascot = policy != null && policy.mascotMode;
            Vector3 worldHeadCenter = headIndex >= 0 && proxy[headIndex] != null
                ? proxy[headIndex].TransformPoint(measuredHeadLocalCenter)
                : Vector3.zero;
            Vector3 worldMascotBodyCenter = isMascot && sourceRoot >= 0 && proxy[sourceRoot] != null
                ? proxy[sourceRoot].TransformPoint(measuredMascotBodyLocalCenter)
                : Vector3.zero;

            // P0-5: 2mm dirty threshold (4mm beyond 35m) eliminates ~90-98% of redundant PhysX Broadphase shape rebuilds
            // with zero ballistic impact; static head radius/height/size are written once per binding!
            const float closeThresholdSqr = 4e-6f; // (2mm)^2
            const float farThresholdSqr = 1.6e-5f; // (4mm)^2
            float centerThreshSqr = closeThresholdSqr;
            var mainCam = Camera.main;
            if (mainCam != null && sourceRoot >= 0 && proxy[sourceRoot] != null &&
                (proxy[sourceRoot].position - mainCam.transform.position).sqrMagnitude > 1225f)
            {
                centerThreshSqr = farThresholdSqr;
            }

            // Only reuse neighbouring reads until a collider is written.
            int previousBone = -1;
            Vector3 previousDelta = default;
            for (int i = 0; i < hitboxBindings.Length; i++)
            {
                ref var hb = ref hitboxBindings[i];
                if (hb.Col == null || hb.ColTr == null) continue;
                Vector3 targetLocalCenter;
                if (hb.IsHead && headIndex >= 0 && proxy[headIndex] != null)
                {
                    targetLocalCenter = hb.ColTr.InverseTransformPoint(worldHeadCenter) + hb.SubZoneLocalOffset * hitboxHeadScale;
                }
                else if (isMascot)
                {
                    targetLocalCenter = hb.ColTr.InverseTransformPoint(worldMascotBodyCenter);
                }
                else
                {
                    Transform drv = driver[hb.BoneIndex];
                    Transform prx = proxy[hb.BoneIndex];
                    if (drv == null || prx == null) continue;
                    if (hb.BoneIndex != previousBone)
                    {
                        previousDelta = prx.position - drv.position;
                        previousBone = hb.BoneIndex;
                    }
                    targetLocalCenter = hb.SavedCenter + hb.ColTr.InverseTransformVector(previousDelta);
                }

                bool writeCenter = !hb.CenterInitialized || (targetLocalCenter - hb.LastAppliedCenter).sqrMagnitude > centerThreshSqr;
                bool writeHeadScale = hb.IsHead && !hb.HeadScaleApplied;
                if (!writeCenter && !writeHeadScale) continue;

                previousBone = -1;
                // The binding can predate this code. A base IL2CPP wrapper
                // still needs the original checked cast, including retries.
                bool needsCast = !(hb.Col is SphereCollider || hb.Col is CapsuleCollider || hb.Col is BoxCollider);
                if (hb.Col is SphereCollider sc || (needsCast && Gfl2Cast.Is<SphereCollider>(hb.Col, out sc)))
                {
                    if (writeCenter) { sc.center = targetLocalCenter; hb.LastAppliedCenter = targetLocalCenter; hb.CenterInitialized = true; }
                    if (writeHeadScale) { sc.radius = hb.SavedRadius * hitboxHeadScale; hb.HeadScaleApplied = true; }
                }
                else if (hb.Col is CapsuleCollider cc || (needsCast && Gfl2Cast.Is<CapsuleCollider>(hb.Col, out cc)))
                {
                    if (writeCenter) { cc.center = targetLocalCenter; hb.LastAppliedCenter = targetLocalCenter; hb.CenterInitialized = true; }
                    if (writeHeadScale)
                    {
                        cc.radius = hb.SavedRadius * hitboxHeadScale;
                        cc.height = hb.SavedHeight * hitboxHeadScale;
                        hb.HeadScaleApplied = true;
                    }
                }
                else if (hb.Col is BoxCollider bc || (needsCast && Gfl2Cast.Is<BoxCollider>(hb.Col, out bc)))
                {
                    if (writeCenter) { bc.center = targetLocalCenter; hb.LastAppliedCenter = targetLocalCenter; hb.CenterInitialized = true; }
                    if (writeHeadScale) { bc.size = hb.SavedSize * hitboxHeadScale; hb.HeadScaleApplied = true; }
                }
            }
        }

        private void RestoreHitboxes()
        {
            if (hitboxBindings != null)
            {
                for (int i = 0; i < hitboxBindings.Length; i++)
                {
                    ref var hb = ref hitboxBindings[i];
                    if (hb.Col == null) continue;
                    if (Gfl2Cast.Is<SphereCollider>(hb.Col, out var sc))
                    {
                        sc.center = hb.SavedCenter;
                        sc.radius = hb.SavedRadius;
                    }
                    else if (Gfl2Cast.Is<CapsuleCollider>(hb.Col, out var cc))
                    {
                        cc.center = hb.SavedCenter;
                        cc.radius = hb.SavedRadius;
                        cc.height = hb.SavedHeight;
                    }
                    else if (Gfl2Cast.Is<BoxCollider>(hb.Col, out var bc))
                    {
                        bc.center = hb.SavedCenter;
                        bc.size = hb.SavedSize;
                    }
                }
            }
            hitboxesActive = false;
            hitboxBindings = null;
            hitboxBoundHost = null;
        }

        public void Dispose() { EndSquadPreview(); RestoreHitboxes(); if (holder != null) UnityEngine.Object.Destroy(holder); }
    }
}
