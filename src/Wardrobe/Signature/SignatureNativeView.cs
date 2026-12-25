using System;
using EFT;
using EFT.Animations;
using HarmonyLib;
using UnityEngine;

namespace Gfl2.Destroyer
{
    internal sealed partial class CommanderView
    {
        // The host owns input, transition, FOV and every lens camera.
        private static readonly Func<ProceduralWeaponAnimation,float> ReadBlend=FindBlend();
        private float lastNativeView=float.NegativeInfinity;
        private Transform nativeContact;
        private Vector3 contactCorrection;
        private Vector3 nativeContactOrigin;
        private Vector3 lastLocalContact;
        private bool boundContact;
        private Vector3 nativeForward,nativeUp;
        private float nativeNarrow;

        // Fit in the real view rig's local coordinate system. The host's IK
        // marker lives inside that hierarchy and follows camera animation.
        // Its transform and all hand bones remain read-only.
        private void FitNativeContact(string model,Vector3 forward,Vector3 up,float narrow)
        {
            if (!FirstPerson || !player || Type<1 || Type>6) return;
            nativeForward=forward;
            nativeUp=up;
            nativeNarrow=narrow;
            // Establish the physical presentation before any early return.
            // During equip the left marker travels all the way from the old
            // receiver. Its instantaneous distance is not a model dimension.
            float span=RestingGripSpan(model);
            var refs=EftReflectionBindings.PlayerMarkersField?.GetValue(player) as Transform[];
            if (refs==null || refs.Length<2 || !refs[1] || !refs[1].IsChildOf(tree)) return;
            var p=DisplaySpace.InverseTransformPoint(refs[1].position);
            if (p.sqrMagnitude>2 || p.sqrMagnitude<.00001f) return;
            // Use the same authored contact frame across finishes. An
            // accessory swap must not recenter the art on a larger AABB.
            bool haveSlot=SignatureVisual.DollSlot(model,"Grip",out var mount);
            bool haveTop=SignatureVisual.DollSlot(model,"Sight",out var sight);
            if (!haveTop && !haveSlot) return;
            var primary=Type==1
                ? haveSlot && mount.x<.04f ? mount : new Vector3(-.023f,-.036f,0)
                : haveSlot && mount.x<-.025f ? mount : new Vector3(-.071f,-.069f,0);
            if (primary.sqrMagnitude>.055f) return;
            nativeContact=refs[1];
            nativeContactOrigin=p;
            lastLocalContact=p;
            boundContact=true;
            // The native marker is on the hand surface. Retain the host's
            // lateral centre plane, including its left-shoulder mirroring.
            var side=Vector3.Cross(forward,up);
            contactCorrection=side*Vector3.Dot(localPosition-p,side)-
                (forward*primary.x+up*primary.y)*size;
            // The native camera compresses its attached render tree in depth.
            // At narrow FOVs the hand itself can be behind the near plane.
            // Use one constant framing offset per host (independent of skin,
            // accessory bounds and animation phase), retaining its full motion.
            float depth=Type==1 ? .135f : Mathf.Clamp(.82f*span,.16f,.25f);
            contactCorrection+=(forward*depth+up*(Type==1 ? .056f : .031f))*narrow;
            // Guard against early contact samples in the draw clip. Keep this
            // in the rig's frame so it still follows the inspection animation.
            if (anchor.name=="Weapon_root")
            {
                var placed=p+contactCorrection;
                contactCorrection+=forward*Mathf.Max(0,.45f*narrow-Vector3.Dot(placed,forward));
                contactCorrection+=up*Mathf.Max(0,.016f*narrow-Vector3.Dot(placed,up))*narrow;
            }
        }

        private bool FollowNativeContact(Quaternion rotation, Vector3 scale)
        {
            if (!boundContact) return false;
            // Temporary marker reparenting must not switch the visual back
            // to an AABB fit. The cached point still travels with the host.
            if (!displayBody && nativeContact && nativeContact.gameObject.activeInHierarchy && nativeContact.IsChildOf(tree))
            {
                var point=anchor.InverseTransformPoint(nativeContact.position);
                if ((point-nativeContactOrigin).sqrMagnitude<=.16f) lastLocalContact=point;
            }
            var position=lastLocalContact+contactCorrection;
            if (nativeNarrow>0 && Type!=7)
            {
                position+=nativeForward*Mathf.Max(0,.45f*nativeNarrow-Vector3.Dot(position,nativeForward));
                position+=nativeUp*Mathf.Max(0,.016f*nativeNarrow-Vector3.Dot(position,nativeUp))*nativeNarrow;
            }
            Root.transform.SetPositionAndRotation(anchor.TransformPoint(position),rotation);
            Root.transform.localScale=scale;
            return true;
        }

        private void RefreshNativeContact()
        {
            if (!FirstPerson || !fitted || !Root || nativeForward==Vector3.zero) return;
            var markers=EftReflectionBindings.PlayerMarkersField?.GetValue(player) as Transform[];
            var next=markers!=null && markers.Length>1 ? markers[1] : null;
            if (!next || !next.IsChildOf(tree) || (boundContact && next==nativeContact)) return;
            FitNativeContact(bookModel,nativeForward,nativeUp,nativeNarrow);
            lightHalfSpan=nativeForward*(.44f*size*Mathf.Abs(Vector3.Dot(
                ExtentsIn(Matrix4x4.Rotate(localRotation),art.size),nativeForward)));
        }

        private static Func<ProceduralWeaponAnimation,float> FindBlend()
        {
            try
            {
                var field=AccessTools.Field(typeof(ProceduralWeaponAnimation),"_aimingWeight");
                if (field==null || field.FieldType!=typeof(float)) return null;
                var get=AccessTools.FieldRefAccess<ProceduralWeaponAnimation,float>(field);
                return animation=>get(animation);
            }
            catch { return null; }
        }

        private void SamplePresentationView()
        {
            lensMix=0;
            Lens=SignatureLens.Free;
            ViewFeatures=SignatureViewFlags.None;
            if (!player) return;
            var anim=player.ProceduralWeaponAnimation;
            bool hostView=(anim!=null && anim.IsAiming) ||
                (player.HandsController is Player.FirearmController controller && controller.IsAiming);
            if (hostView) lastNativeView=Time.unscaledTime;
            float blend=anim!=null && ReadBlend!=null ? Mathf.Clamp01(ReadBlend(anim)) : hostView ? 1f : 0;
            if (!hostView && blend<=.001f && Time.unscaledTime-lastNativeView>=.055f) return;
            if (!anim || !ReadPresentationView(anim))
            {
                Lens=SignatureLens.Unresolved;
                displayBone=null;
                lensGlass=null;
            }
            lensMix=Mathf.SmoothStep(0,1,blend);
        }
    }
}
