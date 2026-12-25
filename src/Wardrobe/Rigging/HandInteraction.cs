using UnityEngine;

namespace Gfl2.Destroyer
{
    internal sealed partial class CommanderView
    {
        internal bool TryAnimatedHandOffset(Vector3 palm,Vector3 index,Vector3 middle,out Vector3 offset,out float proximity)
        {
            offset=default;proximity=0;
            if(!FirstPerson || !SectionAction || !driverReady || !displayDriver || !displayReference ||
               !displayDriver.gameObject.activeInHierarchy || !displayReference.gameObject.activeInHierarchy ||
               !displayReference.transform.IsChildOf(displayDriver))return false;
            var part=displayReference.transform;
            var bounds=displayReference.localBounds;
            if(bounds.size.sqrMagnitude<.00001f || bounds.size.sqrMagnitude>1)return false;
            var center=part.TransformPoint(bounds.center);
            if(movingLease && movingLease.MovingSection && movingRenderer && movingRenderer.enabled)
                offset=movingLease.MovingSection.TransformPoint(movingLease.SectionCenter)-center;
            else if(!insertReady)return false;
            if(offset.sqrMagnitude>.60f*.60f)return false;
            float Distance(Vector3 p)
            {
                var t=part.InverseTransformPoint(p);
                return (part.TransformPoint(bounds.ClosestPoint(t))-p).magnitude;
            }
            float gap=Mathf.Min(Distance(palm),Mathf.Min(Distance(index),Distance(middle)));
            proximity=1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(.020f,.095f,gap));
            return true;
        }
    }

    internal sealed partial class FirstPersonHandPose
    {
        private bool wristKnown,wristAway;
        private Vector3 homeWrist;
        private float awayDistance;
        private float handFreeTime;

        // Some source clips use a different support pose while the
        // view is raised. Both clips still report Idle, and the current
        // IK helper moves with the free wrist. Measure the animated hands
        // relative to each other in the original moving frame. This also
        // works when the cosmetic shell is far from the original contact.
        private Vector3 supportSpan;
        private bool spanKnown,supportAway,supportClosing;
        private float supportTravel,supportReset;
        private void TrackRaisedSupport(bool attached,bool paired,float gap)
        {
            var prior=supportTravel;
            supportTravel=0;supportClosing=false;
            if(!attached || paired || motion!=SignatureAction.Idle || interacting ||
               lastGestureBlend>.001f || watchingGesture || !driver[30])
            {
                supportAway=false;supportReset=0;
                return;
            }
            // The outer root keeps moving while the original hands have
            // already rejoined. Transport the animated span through the
            // actual marker parent, including its camera-side scaling.
            var pivot=NativeAnchor();
            if(!pivot)return;
            var axis=pivot.TransformVector(Vector3.down).normalized;
            var right=Vector3.ProjectOnPlane(pivot.TransformVector(Vector3.right),axis).normalized;
            if(right.sqrMagnitude<.9f || axis.sqrMagnitude<.9f)return;
            var up=Vector3.Cross(axis,right);
            var arms=driver[7].position-driver[30].position;
            var span=new Vector3(Vector3.Dot(arms,right),Vector3.Dot(arms,up),Vector3.Dot(arms,axis));
            bool raised=raiseMix>.001f;
            if(!raised && !supportAway)
            {
                if(neutralTime>.08f && steadyMarker[0]>=2 && frameConfidence[0]>.995f)
                {
                    supportSpan=span;
                    spanKnown=true;
                }
                return;
            }
            float distance=spanKnown?Vector3.Distance(span,supportSpan):0;
            // A change of outfit may start in an already released clip.
            // Use the auxiliary offset only if the raw hand is also well
            // below its partner, never merely because aim is active.
            if(!spanKnown && raised && gap>.168f && span.y<-.073f)distance=.25f;
            if(!raised && (distance<.012f || !spanKnown))
            {
                supportAway=false;supportReset=0;
                return;
            }
            if(distance>.018f)supportAway=true;
            if(!supportAway)return;
            supportReset=!raised && steadyMarker[0]>=2 && gap<.17f?supportReset+PoseStep:0;
            if(supportReset>.42f)
            {
                supportSpan=span;spanKnown=true;
                supportAway=false;supportReset=0;
                return;
            }
            supportTravel=distance;
            supportClosing=prior>distance+.00035f && distance<.19f;
        }

        // The visible body can end well in front of the source motion.
        // Transport the original departure around that extra depth. The
        // offset vanishes at both ends and for an unchanged contact.
        private void FollowRaisedMotion()
        {
            if(!supportAway || activeArt==null || heldDisplay[0]!=activeArt ||
               targets[0].Paired || targets[0].Column || supportTravel>.242f ||
               !referenceFrame || targetArt[0]!=activeArt)return;
            var f=targets[0];
            float depth=Vector3.Dot(referenceFrame.rotation*heldDisplacement[0],f.Axis);
            float width=Vector3.Distance(shape.Rest[11],shape.Rest[20]);
            float radius=Mathf.Min(.40f*width,Mathf.Max(0,depth-.035f)*.114f);
            if(radius<.00025f)return;
            // Leave sideways first, then clear the upper edge in depth.
            // Simultaneous rotation on a deep shell can catch the other
            // four fingertips while the thumb is already in the clear.
            float along=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.033f,.097f,supportTravel));
            float outwards=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.013f,.061f,supportTravel));
            float decay=1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(.118f,.238f,supportTravel));
            var arc=(-f.Right*outwards+.50f*f.Axis*along)*(decay*radius);
            for(int i=7;i<23;i++)p[i]+=arc;
            if(!supportClosing)return;
            var target=neutralContact[0];
            if(!target.Live || target.Display!=activeArt || target.Body!=activeArt.ContactShape)return;
            // Anticipate contact while the hand is still in free motion.
            // The normal per-finger angular and travel limits apply below.
            float close=1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(.032f,.176f,supportTravel));
            if(close<.0001f)return;
            var basis=q[7]*Quaternion.Inverse(contactPose[7]);
            for(int k=8;k<=10;k++)q[k]=Quaternion.Slerp(q[k],basis*contactPose[k],close);
            RebuildFingers(0);
        }

        private void TrackWrist(bool attached,Vector3 marker,float gap)
        {
            // Inventory and sprint transitions can report Idle. The live IK
            // helper follows the hand even when it is far from the fore-end.
            // Compare against the weapon marker and the last real grip.
            bool inventory=player.IsInventoryOpened;
            bool running=player.MovementContext!=null && player.IsSprintEnabled;
            bool idle=!inventory && !running && !supportAway && motion==SignatureAction.Idle && !interacting && lastGestureBlend<.001f;
            bool moving=motion==SignatureAction.Reload || motion==SignatureAction.CheckMovingPart ||
                        motion==SignatureAction.Inspect;
            if(!attached)
            {
                if(inventory || running){wristAway=true;awayDistance=gap;handFreeTime=0;}
                return;
            }
            float distance=wristKnown?Vector3.Distance(marker,homeWrist):gap;
            if(moving && distance>.062f && !watchingGesture)wristAway=true;
            if(!watchingGesture && !supportAway && (inventory || running || motion==SignatureAction.Idle) &&
                (inventory && distance>.018f || running && gap>.045f && distance>.045f ||
                 gap>.185f && distance>.062f))
                wristAway=true;
            if(wristAway)
            {
                handFreeTime=idle && steadyMarker[0]>=2 && gap<.17f?
                    handFreeTime+PoseStep:0;
                // The neutral pose itself can change during an interaction.
                // Let a genuinely new, stationary sample replace it.
                if(distance<.018f || handFreeTime>.44f)
                {
                    wristAway=false;handFreeTime=0;
                    if(idle){homeWrist=marker;wristKnown=true;}
                }
            }
            else if(idle && neutralTime>.12f && steadyMarker[0]>=2 && gap<.17f)
            {
                homeWrist=marker;wristKnown=true;
            }
            awayDistance=distance;
        }

        private float handoff,handoffStart;
        private Vector3 handoffDelta,handoffOrigin;
        private void BeginHandOffFrame()
        {
            handoffStart=handoff;handoffOrigin=handoffDelta;
        }

        private Vector3 FollowAnimatedPart(CommanderView art,float gap,Vector3 carry)
        {
            // Only a hand near the host's animated insert inherits its visual
            // offset. Keep free movement and interactions in the original clip.
            if(art==null || lastGestureBlend>.001f){handoff=0;return carry;}
            float target=0;
            var offset=Vector3.zero;
            bool relevant=motion==SignatureAction.Reload || motion==SignatureAction.CheckMovingPart;
            bool tracked=relevant && art.TryAnimatedHandOffset(driver[7].position,
                driver[12].position,driver[15].position,out offset,out target);
            if(tracked)target*=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.045f,.125f,gap));
            float dt=Mathf.Min(.045f,Time.unscaledDeltaTime);
            handoff=Mathf.MoveTowards(handoffStart,target,dt*(target>handoffStart?10f:8f));
            if(handoff<=.0001f)return carry;
            if(tracked)
            {
                var local=Quaternion.Inverse(referenceFrame.rotation)*offset;
                handoffDelta=handoffStart<.001f ? local : Vector3.MoveTowards(handoffOrigin,local,dt*1.65f);
            }
            return Vector3.Lerp(carry,referenceFrame.rotation*handoffDelta,Mathf.SmoothStep(0,1,handoff));
        }
    }
}
