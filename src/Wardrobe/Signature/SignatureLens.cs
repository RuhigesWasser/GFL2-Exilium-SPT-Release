using System;
using System.Collections.Generic;
using EFT.Animations;
using UnityEngine;
using UnityEngine.Rendering;

namespace Gfl2.Destroyer
{
    internal enum SignatureLens { Free, BuiltIn, Overlay, Optical, Sensor, Custom, Unresolved }
    [Flags]
    internal enum SignatureViewFlags { None=0, Multiple=1, Modes=2, Variable=4, Auxiliary=8, Angled=16 }

    internal sealed partial class CommanderView
    {
        internal SignatureLens Lens { get; private set; }
        internal SignatureViewFlags ViewFeatures { get; private set; }
        private float lensMix;
        private Transform displayBone;
        private Renderer lensGlass;
        private readonly HashSet<Renderer> nativeFrames=new HashSet<Renderer>();
        private readonly HashSet<Transform> glassFrames=new HashSet<Transform>();
        private readonly HashSet<Renderer> imageLayers=new HashSet<Renderer>();

        private bool IsDisplayFrame(Renderer r)
        {
            if (!FirstPerson) return false;
            var main=r.sharedMaterial;
            if (main && main.shader)
            {
                var shader=main.shader.name;
                if (shader=="Custom/OpticGlass" || shader=="CW FX/BackLens" || shader=="CW FX/OpticSight" ||
                    shader.IndexOf("Collimator",StringComparison.OrdinalIgnoreCase)>=0)
                    imageLayers.Add(r);
            }
            var frame=r.GetComponentInParent<ScopePrefabCache>();
            if (frame)
            {
                var mat=r.sharedMaterial;
                if (mat && mat.shader && mat.shader.name=="Custom/OpticGlass") glassFrames.Add(frame.transform);
                return true;
            }
            if (r.name.IndexOf("sight",StringComparison.OrdinalIgnoreCase)>=0) return true;
            var animation=player ? player.ProceduralWeaponAnimation : null;
            if (!animation || animation.ScopeAimTransforms==null) return false;
            foreach(var view in animation.ScopeAimTransforms)
            {
                var parent=view?.Bone ? view.Bone.parent : null;
                if(parent && parent!=tree && parent!=anchor && parent.IsChildOf(tree) && r.transform.IsChildOf(parent))
                    return true;
            }
            return false;
        }
        private bool frameReady;
        internal bool NativeDetail => FirstPerson && lensMix>.12f;

        private static ProceduralWeaponAnimation.SightNBone SelectedView(ProceduralWeaponAnimation animation)
        {
            if (!animation || animation.ScopeAimTransforms==null) return null;
            var list=animation.ScopeAimTransforms;
            int index=animation.AimIndex;
            return (uint)index<(uint)list.Count ? list[index] : null;
        }

        private void ReadPresentationBasis(ref Vector3 forward,ref Vector3 up)
        {
            // Derive axes in the *local* animation frame. Fitting to a camera
            // during the draw clip can mistake the long axis for the vertical.
            if (!player || Type==7) return;
            if (anchor.name=="Weapon_root") {forward=Vector3.down;up=Vector3.forward;return;}
            var animation=player.ProceduralWeaponAnimation;
            if (animation && animation.ScopeAimTransforms!=null)
            {
                foreach (var view in animation.ScopeAimTransforms)
                {
                    if (view==null || !view.Bone || !view.Bone.IsChildOf(tree) || Mathf.Abs(view.Rotation)>.1f) continue;
                    var f=anchor.InverseTransformDirection(-view.Bone.forward);
                    var u=anchor.InverseTransformDirection(view.Bone.up);
                    if (f.sqrMagnitude<.9f || u.sqrMagnitude<.9f || Mathf.Abs(Vector3.Dot(f,u))>.01f) continue;
                    forward=f.normalized;
                    up=u.normalized;
                    return;
                }
            }
        }

        private bool ReadPresentationView(ProceduralWeaponAnimation anim)
        {
            Lens=SignatureLens.Unresolved;
            displayBone=null;
            lensGlass=null;
            var selected=SelectedView(anim);
            if (selected==null || !selected.Bone || !selected.Bone.IsChildOf(tree)) return false;
            displayBone=selected.Bone;
            var mod=selected.Mod;
            if (anim.ScopeAimTransforms.Count>1) ViewFeatures|=SignatureViewFlags.Multiple;
            if (Mathf.Abs(selected.Rotation)>.1f) ViewFeatures|=SignatureViewFlags.Angled;
            if (mod!=null)
            {
                if (mod.AdjustableOpticData?.IsAdjustableOptic==true) ViewFeatures|=SignatureViewFlags.Variable;
                if (!string.IsNullOrEmpty(mod.CustomAimPlane))
                { Lens=SignatureLens.Custom; return true; }
            }
            var cache=selected.ScopePrefabCache;
            if (!cache) {Lens=SignatureLens.BuiltIn;return true;}
            var modes=cache._scopeModeInfos;
            if (modes==null || modes.Length==0) return false;
            int mode=cache.CurrentModeId;
            if ((uint)mode>=(uint)modes.Length || modes[mode]==null) return false;
            if (modes.Length>1) ViewFeatures|=SignatureViewFlags.Modes;
            var optics=modes[mode].OpticSight;
            var overlay=modes[mode].CollimatorSight;
            if (optics && selected.BoneRelatesToOptics && !modes[mode].IgnoreOpticsForCameraPlane)
            {
                var camMgr = EFT.CameraControl.CameraManager.Exist ? EFT.CameraControl.CameraManager.Instance?.OpticCameraManager : null;
                if (camMgr != null && ((camMgr.NightVision != null && camMgr.NightVision.On) ||
                                       (camMgr.ThermalVision != null && camMgr.ThermalVision.On)))
                { Lens=SignatureLens.Sensor; lensGlass=optics.LensRenderer; return true; }
                lensGlass=optics.LensRenderer;
                if (!lensGlass) return false;
                Lens=SignatureLens.Optical;
                return true;
            }
            if (optics) ViewFeatures|=SignatureViewFlags.Auxiliary;
            Lens=overlay || glassFrames.Contains(cache.transform) ? SignatureLens.Overlay : SignatureLens.BuiltIn;
            lensGlass=overlay ? overlay.Renderer : null;
            return true;
        }

        // Native meshes already share depth with the hand. Keep the cosmetic
        // rear plane at the animated host's near surface instead of pulling it
        // through the fingers. Project local bounds, never the rotating world AABB.
        private static float NearPlane(Renderer source,Vector3 origin,Vector3 axis)
        {
            var matrix=source.localToWorldMatrix;
            var box=source.localBounds;
            var direction=matrix.transpose.MultiplyVector(axis);
            float radius=Vector3.Dot(box.extents,new Vector3(Mathf.Abs(direction.x),
                Mathf.Abs(direction.y),Mathf.Abs(direction.z)));
            return Vector3.Dot(matrix.MultiplyPoint3x4(box.center)-origin,axis)-radius;
        }

        private Renderer ActiveFrame(Camera camera)
        {
            if (!displayBone) return null;
            var parent=displayBone.parent;
            if (!parent || parent==anchor || parent==tree) return null;
            foreach (var r in nativeFrames)
                if (Visible(r,camera) && r.transform.IsChildOf(parent)) return r;
            return null;
        }

        private void FollowPresentationView(Camera camera)
        {
            if (!Root) return;
            var t=Root.transform;
            var orientation=t.rotation*authorFrame;
            var forward=orientation*Vector3.right;
            var up=orientation*Vector3.up;
            var inverse=Matrix4x4.Rotate(Quaternion.Inverse(authorFrame));
            var span=ExtentsIn(inverse,Vector3.Scale(art.extents,t.localScale));
            var hub=Quaternion.Inverse(authorFrame)*Vector3.Scale(art.center,t.localScale);
            float seat=SignatureVisual.DollSlot(bookModel,"Sight",out var top) ? top.y*size : hub.y+span.y;
            var origin=displayBone ? displayBone.position : camera.transform.position+camera.transform.forward*.20f;
            var eye=camera.transform;
            float near=Vector3.Dot(eye.forward,origin-eye.position);
            float targetDepth=Mathf.Max(camera.nearClipPlane+.025f,.088f);
            var frame=ActiveFrame(camera);
            bool compactView=Type==1;
            if (compactView)
            {
                // A temporarily detached insert must never move the whole view.
                bool seated=Action==SignatureAction.Idle && displayDriver && displayReference &&
                    displayReference.transform.IsChildOf(displayDriver) && displayDriver.IsChildOf(tree) &&
                    displayReference.gameObject.activeInHierarchy;
                var reference=seated ? displayReference : frame;
                float surface=reference ? NearPlane(reference,eye.position,eye.forward) : near;
                if (!(surface>camera.nearClipPlane && surface<1f)) surface=near;
                targetDepth=Mathf.Max(targetDepth,surface);
            }
            if (HasOriginalWindow)
            {
                FollowMountedWindow(camera,origin,forward,targetDepth);
                return;
            }
            float advance=(targetDepth-near)/Mathf.Max(.5f,Vector3.Dot(eye.forward,forward))+span.x-hub.x;
            float clearance=Lens==SignatureLens.Optical ? .046f : Lens==SignatureLens.Overlay ? .032f : .012f;
            if (compactView && frame && Lens==SignatureLens.BuiltIn)
                clearance=Mathf.Clamp(-NearPlane(frame,origin,up),.003f,clearance);
            // Without an authored window a high solid body can cover the
            // centre after the rectangular cut is removed. Move the entire
            // cosmetic only as far as necessary, on the same native blend.
            float height=seat+clearance;
            if(movingLease && movingLease.SolidRidge>0f)
            {
                float scale=Vector3.Dot(up,t.TransformVector(authorFrame*Vector3.up));
                height=Mathf.Max(height,movingLease.SolidRidge*scale+.001f);
            }
            var center=origin+forward*advance-up*height;
            t.position=Vector3.Lerp(t.position,center,lensMix);
        }

        internal void RecordDisplay(CommandBuffer buffer,int phase,Camera camera,RenderTexture source=null)
        {
            // An absent authored window still has a complete 3D silhouette.
            // Use the same model in depth, outline, surface and emission passes.
            WorldModel.Draw(buffer,phase,source);
            RecordViewArt(buffer,phase);
        }
    }
}
