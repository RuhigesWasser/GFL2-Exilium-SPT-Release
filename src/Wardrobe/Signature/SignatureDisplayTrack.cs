using EFT;
using UnityEngine;

namespace Gfl2.Destroyer
{
    internal sealed partial class CommanderView
    {
        private SignatureVisualLease movingLease;
        private Transform displayDriver,displayBody;
        // The animated mesh node can acquire a quarter turn after the controller
        // is created. Measure the bounds in that node's frame, never in a
        // transient pose relative to the character's hand anchor.
        private Transform DisplaySpace => displayBody ? displayBody : anchor;
        // The local foreground already applies the body transform in ApplyDisplayTrack.
        private Transform PlacementSpace => FirstPerson ? anchor : DisplaySpace;
        private Transform fittedDisplaySpace;
        private Renderer displayReference;
        private Vector3 bodyOffset;
        private Quaternion bodyRotation;
        private bool hasBodyRest;
        private Vector3 seatPosition;
        private Quaternion seatRotation;
        private bool driverReady;
        private bool separatePart;
        private MeshRenderer movingRenderer;
        internal bool SectionAction => Action==SignatureAction.Reload || Action==SignatureAction.CheckMovingPart;
        internal bool HasAnimatedSection => movingLease && movingLease.MovingSection && driverReady && displayDriver;

        // Drop sets the controller flag before the animation has finished.
        // The existing same-item / active-hierarchy checks remain mandatory.
        internal static bool HasVisuals(Player.AbstractHandsController hands) =>
            hands!=null && (!hands.Destroyed ||
                (Gfl2Cast.Is<Player.FirearmController>(hands, out var f) && Gfl2Cast.Is<Player.FirearmController.Remove>(f.CurrentOperation)) ||
                (Gfl2Cast.Is<Player.KnifeController>(hands, out var k) && Gfl2Cast.Is<Player.KnifeController.Remove>(k.CurrentOperation)));

        private void RefreshDisplayTrack(Camera camera)
        {
            if (!displayBody || !displayBody.IsChildOf(tree))
            {
                hasBodyRest=false;
                driverReady=false;
                displayDriver=null;
                displayReference=null;
                var hierarchy=player ? player.HandsController?.HandsHierarchy : null;
                var animated=hierarchy?.GetTransformOutOfRangeSafe(ECharacterWeaponBones.weapon);
                displayBody=animated && animated.IsChildOf(tree) ? animated : null;
                if (!displayBody)
                    foreach(var r in originals)
                        if(r && r.transform.parent && r.transform.parent.name=="weapon" && r.transform.IsChildOf(tree))
                        { displayBody=r.transform.parent; break; }
            }
            if (!displayDriver || (!SectionAction && !displayDriver.IsChildOf(tree)))
            {
                driverReady=false;
                displayDriver=null;
                displayReference=null;
                foreach(var r in originals)
                {
                    if(!r || !r.enabled || !r.gameObject.activeInHierarchy) continue;
                    var group=r.transform.parent;
                    if(!group || !group.parent || group.parent.name!="mod_magazine" || !group.IsChildOf(tree)) continue;
                    displayDriver=group;
                    displayReference=r;
                    break;
                }
            }
            if (displayDriver && displayBody && Action==SignatureAction.Idle)
            {
                seatPosition=displayBody.InverseTransformPoint(displayDriver.position);
                seatRotation=Quaternion.Inverse(displayBody.rotation)*displayDriver.rotation;
                driverReady=true;
            }
        }

        private void ApplyDisplayTrack()
        {
            separatePart=false;
            // Keep one display-space binding for a whole item. A controller
            // may enter idle while the return animation is still moving.
            if (FirstPerson && displayBody && displayBody.gameObject.activeInHierarchy)
            {
                var root=Root.transform;
                if (!hasBodyRest)
                {
                    bodyOffset=anchor.InverseTransformPoint(root.position);
                    bodyRotation=Quaternion.Inverse(anchor.rotation)*root.rotation;
                    hasBodyRest=true;
                }
                root.SetPositionAndRotation(displayBody.TransformPoint(bodyOffset),displayBody.rotation*bodyRotation);
            }
            var section=movingLease ? movingLease.MovingSection : null;
            if (section && !movingRenderer) movingRenderer=section.GetComponent<MeshRenderer>();
            if (!SectionAction || !driverReady || !displayDriver || !displayBody)
            {
                if (movingRenderer) movingRenderer.enabled=true;
                if (section) section.SetLocalPositionAndRotation(Vector3.zero,Quaternion.identity);
                return;
            }
            // Use the animated node relative to its own resting frame. Camera
            // movement, global rig motion and per-skin framing are not baked in.
            var delta=displayDriver.position-displayBody.TransformPoint(seatPosition);
            var turn=displayDriver.rotation*Quaternion.Inverse(displayBody.rotation*seatRotation);
            // Some host clips park an inactive visual far outside the rig.
            // Do not project its parking transform into the scene.
            if (!displayDriver.gameObject.activeInHierarchy || !(delta.sqrMagnitude<=1.44f))
            {
                if (movingRenderer) movingRenderer.enabled=false;
                if (section) section.SetLocalPositionAndRotation(Vector3.zero,Quaternion.identity);
                return;
            }
            if (movingRenderer) movingRenderer.enabled=true;
            if (!section)
            {
                // Integrated cosmetics have no independent insert. Keep the
                // native hand-held detail only after it visibly moves away.
                separatePart=delta.sqrMagnitude>.0025f || Quaternion.Angle(Quaternion.identity,turn)>18f;
                return;
            }
            var parent=section.parent;
            var rotation=Quaternion.Inverse(parent.rotation)*turn*parent.rotation;
            var center=movingLease.SectionCenter;
            var position=parent.InverseTransformVector(delta)+center-rotation*center;
            section.SetLocalPositionAndRotation(position,rotation);
        }

    }
}
