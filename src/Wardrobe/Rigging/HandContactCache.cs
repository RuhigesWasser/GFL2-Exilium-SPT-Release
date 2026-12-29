using UnityEngine;
using static Gfl2.Destroyer.FirstPersonHandShape;

namespace Gfl2.Destroyer
{
    internal sealed partial class FirstPersonHandPose
    {
        // The complete result of an unchanged animation sample can ride
        // the same surface as a rigid transform. Recheck input rotations,
        // owner, profile and action on every call, including the camera pass.
        private struct PoseSample
        {
            internal bool Valid;
            internal CommanderView Owner;
            internal HandEnvelope Body;
            internal string Visual;
            internal object Item;
            internal NativeHandSection Profile;
            internal HandSurface Contact;
            internal Vector3 Offset;
        }
        private readonly PoseSample[] settledPose=new PoseSample[2];
        private readonly Quaternion[] settledInput=new Quaternion[Total];
        private readonly Quaternion[] settledRotation=new Quaternion[Total];
        private bool rightReused;
        // One physical resting pose per current pair of meshes. In
        // particular, a second camera or an inspection must not make a
        // nearly equivalent thumb solution win on the way back.
        private struct RestContact
        {
            internal HandEnvelope Body;
            internal NativeHandSection Native;
            internal bool Live=>Body!=null || Native!=null;
            internal CommanderView Display;
            internal HandSurface Section;
            internal Vector3 Wrist;
            internal Vector3 WristFromDriver;
            internal Quaternion BasisFromDriver;
            internal bool WaitForTrigger;
        }
        private readonly RestContact[] neutralContact=new RestContact[2];
        private readonly Quaternion[] contactPose=new Quaternion[Total];
        private readonly Quaternion[] sourceReference=new Quaternion[Total];
        private readonly Quaternion[] beforeContact=new Quaternion[Total];

        private bool FromContactPose(int s,HandSurface f,CommanderView display,bool b25Look)
        {
            int side=s==0?0:1;
            ref var sample=ref neutralContact[side];
            var shell=display?.ContactShape;
            var profile=display==null?sections[side]:null;
            // Native sections are created only after the display and pose
            // have both settled. Keep their contact target through the
            // entire release, including the last frames of the inspection.
            if(f.Paired || shell==null && (profile==null || !profile.Ready || profile.Moving))
            {
                sample=default;
                return false;
            }
            var section=sample.Section;
            var inv=Quaternion.Inverse(q[s+Wrist]);
            for(int k=s+Digits;k<s+SideCount;k++)beforeContact[k]=inv*q[k];
            if(!sample.Live || sample.Display!=display || sample.Body!=shell || sample.Native!=profile ||
                f.Overhand!=section.Overhand ||
                f.Column!=section.Column || Mathf.Abs(f.Length-section.Length)>.00005f ||
                profile==null && (Mathf.Abs(f.Horizontal-section.Horizontal)>.00005f ||
                                  Mathf.Abs(f.Vertical-section.Vertical)>.00005f ||
                                  Mathf.Abs(f.Wide-section.Wide)>.001f))
            {
                sample=default;
                return false;
            }
            // Reaching the grip during equip can precede the native
            // index finger settling on the guard. Treat the first idle
            // sample as zero trigger travel. Carrying the earlier index
            // pose into idle otherwise bakes a permanent extra bend.
            if(sample.WaitForTrigger)
            {
                bool spawning=Gfl2Cast.Is<EFT.Player.FirearmController>(player.HandsController, out var fire) &&
                    Gfl2Cast.Is<EFT.Player.FirearmController.SpawnOperation>(fire.CurrentOperation);
                bool idle=Gfl2Cast.Is<EFT.Player.FirearmController>(player.HandsController, out var gun) &&
                    Gfl2Cast.Is<EFT.Player.FirearmController.Idling>(gun.CurrentOperation);
                if(spawning || idle)
                    for(int i=s+11;i<=s+13;i++)sourceReference[i]=beforeContact[i];
                if(!spawning)sample.WaitForTrigger=false;
            }
            var basis=Quaternion.LookRotation(f.Axis,f.Across);
            if(b25Look)
            {
                // Transport the fitted glove with the animated wrist. Holding
                // it in rail space here would discard the start of the arc.
                var source=driver[Wrist];
                basis=source.rotation*sample.BasisFromDriver;
                p[Wrist]=source.position+source.rotation*sample.WristFromDriver;
            }
            else p[s+Wrist]=f.Center+basis*sample.Wrist;
            if(!b25Look && profile!=null && !(s==0 && f.OffsetLoop && f.Overhand && measuredHandle))
            {
                // A native presentation is depth-compressed by the camera.
                // Turning it during inspection changes the apparent span,
                // even when the underlying section is exactly the same.
                // Adjust the resting contact, never the finger lengths.
                float width=f.Horizontal-section.Horizontal;
                float depth=f.Vertical-section.Vertical;
                if(f.Column)p[s+Wrist]+=f.Right*(side==0?-width:width);
                else p[s+Wrist]-=f.Right*(.64f*width)+f.Across*(f.Overhand?-.76f:.78f)*depth;
            }
            q[s+Wrist]=basis*contactPose[s+Wrist];
            // This is only the contact endpoint. The raw animated hand
            // remains the other endpoint, including its free trajectory.
            for(int k=s+Digits;k<s+SideCount;k++)
            {
                var target=basis*contactPose[k];
                bool activeIndex=side==1 && k-s>=11 && k-s<=13;
                bool held=motion==SignatureAction.Idle || motion==SignatureAction.Switch;
                float arc=activeIndex?(held?4f:motion==SignatureAction.Inspect?7f:18f):
                    held?0:motion==SignatureAction.Inspect?(side==1?1.5f:0):4f;
                if(arc>.001f)
                {
                    var native=Quaternion.Inverse(sourceReference[k])*beforeContact[k];
                    target*=Quaternion.RotateTowards(Quaternion.identity,native,arc);
                }
                q[k]=target;
            }
            RebuildFingers(s);
            return true;
        }

        private void SaveContactPose(int s,HandSurface f,CommanderView display,bool arriving=false)
        {
            int side=s==0?0:1;
            var shell=display?.ContactShape;
            var profile=display==null?sections[side]:null;
            // A native-only frame has no second camera solve. Commit its
            // contact in the first pass, while a display waits for its
            // final camera placement.
            if(display!=null && !resolvingCamera || f.Paired || shell==null && (profile==null || !profile.Ready || profile.Moving) ||
                !haveShape[side] || inspectMix>.001f || interacting)return;
            // Do not reselect a different finger arc when the controller
            // changes from its draw operation to idle. Require arrival
            // on the real support marker, not elapsed time alone.
            bool joined=arriving && motion==SignatureAction.Switch && references!=null && references.Length>=2 &&
                references[0] && references[1] && references[0].IsChildOf(referenceFrame) && references[1].IsChildOf(referenceFrame) &&
                ((driver[Wrist].position-references[0].position).sqrMagnitude<.000016f ||
                 drawSteady>=2 && (driver[Wrist].position-references[0].position).sqrMagnitude<.115f*.115f) &&
                (driver[SideCount+Wrist].position-references[1].position).sqrMagnitude<.000016f &&
                (display!=null || consecutive[side]>=1);
            if(!joined && (neutralTime<.12f || steadyMarker[side]<2 || motion!=SignatureAction.Idle || changeMix>.001f))return;
            var basis=Quaternion.LookRotation(f.Axis,f.Across);
            var inv=Quaternion.Inverse(basis);
            // The wrist and fingers now share a settled, measured seat.
            // Hold its renderer and section together through the handoff to
            // idle, instead of choosing a new arc while the gun is lifting.
            // Keep movable grips, paired hands and raised loops on their own paths.
            if(joined && side==0 && display==null && profile.DuringDraw &&
               !f.Column && !f.Overhand && !f.OffsetLoop && !f.Joined)
            {
                ref var seat=ref preparedGrip[0];
                if(seat.Section==profile && seat.Surface && seat.Surface==SelectedSurface(0) &&
                   seat.Pivot==nativePivots[0] && seat.Surface.enabled && seat.Surface.gameObject.activeInHierarchy)
                {
                    retainedSurface[0]=seat.Surface;
                    seat=default;
                }
            }
            neutralContact[side]=new RestContact{Display=display,Body=shell,Native=profile,Section=f,Wrist=inv*(p[s+Wrist]-f.Center),
                WaitForTrigger=joined && side==1 && HasPrimaryProfile(f,display,out _)};
            if(s==0 && b25Surface>=0 && display==null && f.Column)
            {
                var source=driver[Wrist];
                var local=Quaternion.Inverse(source.rotation);
                neutralContact[0].WristFromDriver=local*(p[Wrist]-source.position);
                neutralContact[0].BasisFromDriver=local*basis;
            }
            for(int k=s+Wrist;k<s+SideCount;k++)
            {
                sourceReference[k]=beforeContact[k];
                contactPose[k]=inv*q[k];
            }
        }

        private bool RestoreRestingPose(int first,HandSurface surface,CommanderView owner,bool eligible)
        {
            int side=first==0?0:1;
            if(side==1)rightReused=false;
            ref var previous=ref settledPose[side];
            if(!eligible){previous.Valid=false;return false;}
            var record=previous.Contact;
            bool same=previous.Valid && haveShape[side] && previous.Owner==owner &&
                Gfl2Ref.Same(previous.Item,item) && previous.Body==owner?.ContactShape &&
                previous.Visual==owner?.GripVisual &&
                (owner!=null || previous.Profile==sections[side]) &&
                (!surface.Paired || side==1 || rightReused) &&
                record.Paired==surface.Paired && record.Column==surface.Column && record.Overhand==surface.Overhand &&
                Mathf.Abs(record.Horizontal-surface.Horizontal)<.00001f &&
                Mathf.Abs(record.Vertical-surface.Vertical)<.00001f &&
                Mathf.Abs(record.Length-surface.Length)<.00001f;
            var inv=Quaternion.Inverse(q[first+Wrist]);
            if(same)
            {
                for(int i=first+Digits;i<first+SideCount;i++)
                    if(Mathf.Abs(Quaternion.Dot(settledInput[i],inv*q[i]))<.9999996f){same=false;break;}
            }
            if(!same)
            {
                previous.Valid=false;
                for(int i=first+Digits;i<first+SideCount;i++)settledInput[i]=inv*q[i];
                return false;
            }
            var orientation=Quaternion.LookRotation(surface.Axis,surface.Across);
            p[first+Wrist]=surface.Center+orientation*previous.Offset;
            for(int i=first+Wrist;i<first+SideCount;i++)q[i]=orientation*settledRotation[i];
            RebuildFingers(first);
            if(side==1)rightReused=true;
            return true;
        }
        private void RememberRestingPose(int first,HandSurface surface,CommanderView owner)
        {
            int side=first==0?0:1;
            // The pre-skinning pass does not run the complete display
            // clearance. Never let its temporary pose satisfy the camera's
            // cache lookup, even when the two inputs look identical.
            if(owner!=null && !resolvingCamera)return;
            ref var sample=ref settledPose[side];
            sample.Valid=haveShape[side];
            sample.Owner=owner;
            sample.Body=owner?.ContactShape;
            sample.Visual=owner?.GripVisual;
            sample.Item=item;
            sample.Profile=sections[side];
            sample.Contact=surface;
            var inv=Quaternion.Inverse(Quaternion.LookRotation(surface.Axis,surface.Across));
            sample.Offset=inv*(p[first+Wrist]-surface.Center);
            for(int i=first+Wrist;i<first+SideCount;i++)settledRotation[i]=inv*q[i];
        }
    }
}
