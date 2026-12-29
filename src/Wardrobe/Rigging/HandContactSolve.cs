using System;
using UnityEngine;
using static Gfl2.Destroyer.FirstPersonHandShape;

namespace Gfl2.Destroyer
{
    internal sealed partial class FirstPersonHandPose
    {
        private readonly Vector3[] savedPose=new Vector3[SideCount];
        private readonly Quaternion[] savedRotation=new Quaternion[SideCount];
        private readonly float[] confidence=new float[2];
        private readonly float[] neutralGap=new float[2];
        private readonly Vector3[] neutralMarker=new Vector3[2];
        private readonly int[] steadyMarker=new int[2];
        private SignatureAction motion;
        private bool interacting;
        private int drawSteady;
        private bool approachedGrip;
        private Transform drawAnchor;
        private Vector3 drawWrist;
        private Quaternion drawRotation;

        // A separate foregrip can move the support wrist several centimetres
        // away from the animation helper. Track the end of the inbound
        // movement in the weapon's own space, before camera compression.
        private void TrackDrawArrival(bool drawing,Vector3 markerLocal,float gap)
        {
            var pivot=drawing?NativeAnchor():null;
            if(!pivot || watchingGesture || lastGestureBlend>.001f || supportAway || wristAway)
            {
                approachedGrip=false;
                drawSteady=0;
                drawAnchor=null;
                return;
            }
            var wrist=pivot.InverseTransformPoint(driver[Wrist].position);
            var rotation=Quaternion.Inverse(pivot.rotation)*driver[Wrist].rotation;
            if(drawAnchor!=pivot || previousKey[0].Tick!=Time.frameCount-1)
            {
                approachedGrip=false;
                drawSteady=0;
            }
            else
            {
                float travel=(wrist-drawWrist).sqrMagnitude;
                if(gap<.126f && travel>.000025f && markerLocal.sqrMagnitude<neutralMarker[0].sqrMagnitude)
                    approachedGrip=true;
                bool arrived=approachedGrip && gap<.115f && travel<.000004f &&
                    Quaternion.Angle(rotation,drawRotation)<2.5f;
                drawSteady=arrived?Math.Min(3,drawSteady+1):0;
                if(drawSteady>=1)neutralGap[0]=Mathf.Max(0,gap-.022f);
            }
            drawAnchor=pivot;
            drawWrist=wrist;
            drawRotation=rotation;
        }
        private readonly HandSurface[] targets=new HandSurface[2];
        private readonly Quaternion[] heldShape=new Quaternion[Total];
        private readonly bool[] haveShape=new bool[2];
        private readonly CommanderView[] shapeOwner=new CommanderView[2];
        private float neutralTime;
        private void HoldShape(int s,CommanderView art,float w,bool stable)
        {
            int side=s==0?0:1;
            if(art==null && sections[side]!=null && sections[side].Moving)
            {haveShape[side]=false;return;}
            if(w<.21f || shapeOwner[side]!=art)haveShape[side]=false;
            var wrist=q[s+Wrist];
            if(!haveShape[side])
            {
                if(!stable || w<.997f || art!=null && !resolvingCamera)return;
                var inv=Quaternion.Inverse(wrist);
                for(int k=s+Digits;k<s+SideCount;k++)heldShape[k]=inv*q[k];
                haveShape[side]=true;
                shapeOwner[side]=art;
                return;
            }
            var amount=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.21f,.99f,w));
            for(int k=s+Digits;k<s+SideCount;k++)
            {
                // Keep the resting fingers in palm space while the host moves
                // its aim marker. Permit the active fingers to animate on top.
                float arc=motion==SignatureAction.Idle ? .45f : 6f;
                if(side==1 && k-s>=11 && k-s<=13)arc=motion==SignatureAction.Idle?4f:24f;
                var adjusted=Quaternion.RotateTowards(wrist*heldShape[k],q[k],arc);
                q[k]=amount>.9999f?adjusted:Quaternion.Slerp(q[k],adjusted,amount);
            }
            RebuildFingers(s);
        }
        private Vector3 idlePalm;
        private bool idleValid;
        private int updateFrame=-1;
        private float lastGestureBlend;

        private static Vector2 Unit(Vector2 d,Vector2 fallback) => d.sqrMagnitude<1e-10f?fallback:d.normalized;
        private static Vector2 Ellipse(Vector2 normal,Vector2 radii)
        {
            var v=Vector2.Scale(radii,normal);
            return Vector2.Scale(v.normalized,radii);
        }
        private static Vector2 Normal(Vector2 p,Vector2 axes,Vector2 backup)
        {
            return Unit(new Vector2(p.x/(axes.x*axes.x),p.y/(axes.y*axes.y)),backup);
        }
        private float GestureBlend(Camera camera)
        {
            if(!camera || !player)return 0;
            Vector3 local=camera.transform.InverseTransformPoint(driver[Wrist].position);
            float time=Time.unscaledTime;
            bool playing=player.MovementContext?.PlayerAnimator?.AnimatedInteractions?.IsInteractionPlaying==true;
            if(!playing && time-gestureStart>.33f && time>activeUntil){idlePalm=local;idleValid=true;}
            float desired=0;
            // Long or slowed gestures can outlive a wall-clock window.
            // Keep the wrist free for the actual interaction, then disarm
            // it so an unrelated animation cannot reuse the last gesture.
            if(!playing && time>activeUntil)watchingGesture=false;
            if(watchingGesture)
            {
                if(playing)activeUntil=time+.09f;
                if(time<activeUntil)
                {
                    float distance=Vector3.Distance(local,baseWrist);
                    desired=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.024f,.116f,distance));
                }
            }
            float dt=HandStep;
            if(desired>.86f)gestureDeparted=true;
            lastGestureBlend=Mathf.MoveTowards(lastGestureBlend,desired,dt*9f);
            return Mathf.SmoothStep(0,1,lastGestureBlend);
        }

        // Only a genuine weapon draw receives this gate. Wardrobe
        // changes, reloads and ordinary gestures keep their own timing.
        private float drawArrival=1,priorDrawArrival=1;
        private bool drawGripSeated;
        private readonly float[] frameConfidence=new float[2];
        private readonly Vector3[] heldDisplacement=new Vector3[2];
        private readonly CommanderView[] heldDisplay=new CommanderView[2];
        private readonly HandSurface[] localTargets=new HandSurface[2];
        private readonly CommanderView[] targetArt=new CommanderView[2];
        private readonly MeshRenderer[] retainedSurface=new MeshRenderer[2];
        private bool resolvingCamera;
        private static HandSurface Relative(HandSurface f,Transform parent,bool decode)
        {
            var r=decode?parent.rotation:Quaternion.Inverse(parent.rotation);
            f.Center=decode ? parent.position+r*f.Center : r*(f.Center-parent.position);
            f.Axis=r*f.Axis;
            f.Right=r*f.Right;
            f.Across=r*f.Across;
            if(f.Paired && f.Presentation!=default)f.Presentation=r*f.Presentation;
            return f;
        }

        private void ApplyContact(int s)
        {
            if(s!=0)rightReused=false;
            if(!player || !referenceFrame || references==null || references.Length<2)return;
            int i=s==0?0:1;
            var marker=references[i];
            bool attached=marker && marker.IsChildOf(referenceFrame) && marker.gameObject.activeInHierarchy;
            int kind=CommanderCategory.Resolve(player.HandsController?.Item);
            if(kind<=0 || kind>6)return;
            var contactMarker=attached?marker.position:default;
            // A small number of paired receivers omit the support helper
            // even though the original clip holds them with both hands.
            // Use the measured, rigid wrist landmark in the weapon's own
            // frame. Travel away from the landmark still releases the hand.
            if(!attached && i==0 && kind==1 && HasTwoHandFit() && references[1] &&
                references[1].IsChildOf(referenceFrame) && references[1].parent)
            {
                var mounted=MountedGrip();
                if(mounted!=null && mounted.Support.sqrMagnitude>.0001f)
                {
                    contactMarker=references[1].parent.TransformPoint(mounted.Support);
                    attached=true;
                }
            }
            float gap=attached ? Vector3.Distance(driver[s+Wrist].position,contactMarker) : 1f;
            // Some host clips move an IK target independently of the stored
            // grip marker. A sustained neutral offset is not a release.
            var live=activeMarkers!=null && activeMarkers.Length>i ? activeMarkers[i] : null;
            float liveGap=live && live.IsChildOf(referenceFrame) ?
                Vector3.Distance(driver[s+Wrist].position,live.position) : gap;
            bool drawing=attached && motion==SignatureAction.Switch && !interacting &&
                Gfl2Cast.Is<EFT.Player.FirearmController>(player.HandsController, out var firearm) &&
                Gfl2Cast.Is<EFT.Player.FirearmController.SpawnOperation>(firearm.CurrentOperation);
            if(updateFrame!=Time.frameCount)
            {
                var markerLocal=attached?Quaternion.Inverse(referenceFrame.rotation)*(driver[s+Wrist].position-contactMarker):default;
                if(i==0)TrackDrawArrival(drawing && kind!=1,markerLocal,gap);
                if(attached && motion==SignatureAction.Idle && !interacting && (i==1 || lastGestureBlend<.01f) &&
                   (markerLocal-neutralMarker[i]).sqrMagnitude<.000009f)
                    steadyMarker[i]=Math.Min(steadyMarker[i]+1,3);
                else steadyMarker[i]=0;
                neutralMarker[i]=markerLocal;
                if(s==0)
                {
                    TrackRaisedSupport(attached,kind==1,gap);
                    TrackWrist(attached,markerLocal,gap);
                }
            }
            bool stableMotion=neutralTime>.36f || neutralTime>.06f && steadyMarker[i]>=2;
            bool onGrip=gap<Mathf.Max(.045f,neutralGap[i]+.037f);
            bool offsetReady=drawing && i==0 && drawSteady>=1;
            bool settled=attached && motion==SignatureAction.Idle && !interacting &&
                (s!=0 || lastGestureBlend<.01f) && (onGrip || stableMotion && Mathf.Min(liveGap,gap)<.185f);
            if(s==0 && (wristAway || supportAway || player.IsInventoryOpened))settled=false;
            if(settled)
            {
                if(stableMotion && gap<.17f && Mathf.Abs(liveGap-gap)<.032f)
                    neutralGap[i]=Mathf.Clamp(gap-.022f,0,.13f);
                gap=Mathf.Min(gap,liveGap);
            }
            else if(motion==SignatureAction.Inspect && !interacting)
                gap=Mathf.Max(0,gap-neutralGap[i]);
            float factor=settled || offsetReady ? 1f : 1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(.043f,.11f,gap));
            if(s==0)
            {
                if(wristAway && attached)
                    factor=1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(.018f,kind==1?.048f:.078f,awayDistance));
                var anim=player.HandsAnimator;
                if(watchingGesture && wristKnown && attached)
                {
                    // A fully returned wrist may be far from the animation
                    // helper. Measure displacement from its own resting
                    // position, in the moving rig's coordinate system. This
                    // also avoids grabbing as it passes the helper en route.
                    gap=Vector3.Distance(neutralMarker[0],homeWrist);
                    factor=1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(.010f,.086f,gap));
                }
                else if(anim!=null && anim.IsInInteraction)
                    factor*=1-Mathf.Clamp01(anim.GetLeftHandProgress());
                factor*=1-lastGestureBlend;
            }
            var art=activeArt;
            HandSurface frame;
            bool valid;
            // Before culling the presentation root may still be in the previous
            // camera's world space. Reapply the last local patch in the current
            // animation frame. The main camera supplies the exact result below.
            bool reuse=art!=null && !resolvingCamera && !placedForSkin && targetArt[i]==art && localTargets[i].Horizontal>0;
            if(reuse)
            {
                frame=Relative(localTargets[i],referenceFrame,true);
                valid=true;
            }
            else
            {
                bool capture=settled && neutralTime>.105f && (steadyMarker[i]>=2 || neutralTime>.44f);
                if(drawing && art==null && kind!=1)PrepareGripSurfaces();
                valid=art!=null?art.HandTarget(i==0,out frame):ReferenceContact(i==0,kind==1,out frame,
                    capture,drawing && (offsetReady || onGrip || frameConfidence[i]>.12f),offsetReady || gap<.009f,
                    drawing && i==0 && kind!=1);
                if(valid && s==0 && art==null && frame.OffsetLoop && frame.Overhand)
                    FollowMovingHandle(ref frame);
                if(valid && s==SideCount && art==null && !frame.Paired)
                    FollowPrimary(ref frame);
                if(valid && (frame.Center-referenceFrame.position).sqrMagnitude>1.35f*1.35f)valid=false;
                if(valid)
                {
                    localTargets[i]=Relative(frame,referenceFrame,false);
                    targetArt[i]=art;
                }
            }
            bool followsClip=s==0 && supportAway && valid;
            if(followsClip)factor=1-Mathf.InverseLerp(.012f,.100f,supportTravel);
            // LOOK moves the wrist before the generic release threshold.
            // Fade the grip from actual travel, including the return stroke.
            bool b25Look=s==0 && b25Surface>=0 && valid && attached && art==null &&
                frame.Column && !frame.Paired && motion==SignatureAction.Inspect &&
                !interacting && !watchingGesture && lastGestureBlend<.001f && !player.IsInventoryOpened &&
                Gfl2Cast.Is<EFT.Player.FirearmController>(player.HandsController, out var rifle) &&
                Gfl2Cast.Is<EFT.Player.FirearmController.UtilityOperation>(rifle.CurrentOperation, out var look) &&
                look._utilityOperationType==EFT.Player.FirearmController.UtilityOperation.EUtilityType.ExamineWeapon;
            if(b25Look && wristKnown)
                factor=1-Mathf.InverseLerp(.003f,.078f,awayDistance);
            // A top-carry animation and an underslung display can have
            // opposite wrist normals. Share that turn over the free
            // approach instead of flipping the palm on the last two frames.
            float spread=followsClip && art!=null && !frame.Column?frame.Canopy:0;
            if(spread>.001f)
                factor=Mathf.Lerp(factor,1-Mathf.InverseLerp(.010f,.196f,supportTravel),spread);
            // The host's LOOK clip can open the palm beyond a shorter cosmetic.
            // Use the actual visual support surface, never the loading or chamber hand.
            if (valid && s==0 && art!=null && !frame.Paired && !watchingGesture &&
                lastGestureBlend<.001f && !player.IsInventoryOpened &&
                Gfl2Cast.Is<EFT.Player.FirearmController>(player.HandsController, out var fc) &&
                Gfl2Cast.Is<EFT.Player.FirearmController.UtilityOperation>(fc.CurrentOperation, out var op) &&
                op._utilityOperationType==EFT.Player.FirearmController.UtilityOperation.EUtilityType.ExamineWeapon)
            {
                factor=1f;
                wristAway=false;
                handFreeTime=0f;
            }
            if(!valid)factor=0;
            if(s==0)
            {
                // In the incoming clip the hand can cross several
                // unrelated meshes before it reaches its real support.
                // Preserve the animated wrist until the local surface
                // exists. Only the contact adjustment blends in here.
                if(drawing && art==null && !frame.Paired)
                {
                    bool measured=valid && sections[0]?.Ready==true;
                    // A completed grip can request another cross section while
                    // the support part settles. Waiting for that readback a
                    // second time pulls a closed hand back to the raw wrist.
                    if(measured && frameConfidence[0]>.995f && priorDrawArrival>.995f)
                        drawGripSeated=true;
                    float arrival=drawGripSeated || measured ||
                        gap<.002f && !Gfl2Bool.SupportsAsyncGPUReadback()?1:0;
                    drawArrival=Mathf.MoveTowards(priorDrawArrival,arrival,HandStep*14f);
                }
                else if(drawing || motion!=SignatureAction.Idle || frame.Paired || art!=null)
                    drawArrival=1;
                else if(priorDrawArrival<.9999f)
                    drawArrival=Mathf.MoveTowards(priorDrawArrival,1,HandStep*14f);
            }
            // Both pre-skinning and camera refresh start at the same value.
            // Multiple camera callbacks must never advance this blend twice.
            float w=frameConfidence[i];
            float speed=factor>w ? i==0 && watchingGesture?6.5f:9f : 13f;
            w=followsClip?factor:Mathf.MoveTowards(w,factor,HandStep*speed);
            // A single low-rate step can span the entire departure. Release
            // by actual travel, retaining the usual ramp on re-grip.
            bool released=s==0 && wristAway && !watchingGesture && !followsClip &&
                          (player.IsInventoryOpened || motion==SignatureAction.Idle ||
                           player.MovementContext!=null && player.IsSprintEnabled);
            if(released)w=Mathf.Min(w,factor);
            confidence[i]=w;
            if(!valid)
            {
                if(targetArt[i]!=art || !referenceFrame)return;
                frame=Relative(localTargets[i],referenceFrame,true);
            }
            targets[i]=frame;
            if(frame.Horizontal<.0001f)return;
            // Releasing a smaller hand must not undo the entire art offset
            // in a single grip fade. Carry the contact displacement into the
            // original animation trajectory until the hand moves away.
            var carry=Vector3.zero;
            if(w<.999f && heldDisplay[i]==art && attached)
            {
                float keep=1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(.095f,.43f,gap));
                if(released)keep=1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(.045f,.18f,awayDistance));
                if(followsClip)keep=1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(.047f,.234f,supportTravel));
                if(s==0)keep*=1-lastGestureBlend;
                carry=referenceFrame.rotation*heldDisplacement[i]*keep;
            }
            if(s==0)carry=FollowAnimatedPart(art,gap,carry);
            if(w<.21f)haveShape[i]=false;
            if(w<.0001f)
            {
                if(carry.sqrMagnitude>1e-10f)
                    for(int k=s+Wrist;k<s+SideCount;k++)p[k]+=carry;
                return;
            }
            var raw=p[s+Wrist];
            if(w<.999f)
                for(int j=Wrist;j<SideCount;j++){savedPose[j]=p[s+j];savedRotation[j]=q[s+j];}
            if(shapeOwner[i]!=art)haveShape[i]=false;
            bool aligned=drawing && !frame.Paired && (art!=null || sections[i]?.Ready==true) &&
                w>.995f && factor>.995f;
            bool cacheable=(settled || aligned) && w>.9999f && factor>.9999f &&
                (art!=null || sections[i]==null || !sections[i].Moving);
            if(!FromContactPose(s,frame,art,b25Look) && !RestoreRestingPose(s,frame,art,cacheable))
            {
                bool measuredContact=s==0?PlaceOffsetHand(frame,art):PlacePrimaryHand(frame,art);
                if(!measuredContact)FitContact(s,frame);
                HoldShape(s,art,w,settled || aligned);
                bool outerThumb=s==0 && !measuredContact && HasOuterThumb(frame);
                if(s==0 && !measuredContact && !outerThumb && art!=null && w>.68f)SeatReturningThumb(frame,art);
                if(art!=null && !frame.Paired && !measuredContact && w>.16f)
                {
                    var scene=art.TouchMap();
                    if(scene.Active)
                    {
                        if(s==0)scene.Surface=frame;
                        var basis=Quaternion.LookRotation(frame.Axis,frame.Across);
                        var undo=Quaternion.Inverse(basis);
                        for(int i0=s+Digits;i0<s+SideCount;i0+=3)
                            if(!outerThumb || i0!=Digits)ClearDisplayedFinger(i0,frame,scene,basis,undo);
                        if(outerThumb)PlaceOuterThumb(frame,scene);
                        else if(s==0 && frame.Column && frame.Length>.001f)
                            KeepThumbBehindCorner(frame,1f);
                    }
                }
                // Choose the same side of the guard throughout the approach.
                // Waiting for a fully closed palm can otherwise choose an
                // entirely different thumb arc once the wrist has stopped.
                bool preparing=!cacheable && drawing && s==0 && w>.12f && !followsClip;
                if(!frame.Paired && !measuredContact && (cacheable || preparing) &&
                   (art!=null?resolvingCamera || (preparing && placedForSkin):sections[i]?.HasTravel==true))
                    SpaceGripFingers(s,frame,art,preparing);
                if(outerThumb)
                {
                    var scene=art.TouchMap();scene.Surface=frame;
                    PlaceOuterThumb(frame,scene);
                    if(cacheable)
                    {
                        var undo=Quaternion.Inverse(q[Wrist]);
                        for(int j=Digits;j<Digits+3;j++)heldShape[j]=undo*q[j];
                    }
                }
                if(cacheable)RememberRestingPose(s,frame,art);
            }
            if(cacheable && !neutralContact[i].Live)SaveContactPose(s,frame,art,aligned);
            if(s==0 && art==null && frame.OffsetLoop && frame.Overhand)RollRaisedGrip(frame);
            if(w>=.999f && factor>=.996f && !followsClip)
            {
                heldDisplay[i]=art;
                heldDisplacement[i]=Quaternion.Inverse(referenceFrame.rotation)*(p[s+Wrist]-raw);
            }
            if(w<.999f)
            {
                int wrist=s+Wrist;
                float blend=Mathf.Lerp(Mathf.SmoothStep(0,1,w),w,spread);
                float position=followsClip?Mathf.Min(blend,1-Mathf.SmoothStep(0,1,
                    Mathf.InverseLerp(.012f,.049f,supportTravel))):blend;
                if(drawing && i==0 && !frame.Paired)
                {
                    // The moving fingers can prepare in advance; the
                    // wrist must not overtake an advancing support hand.
                    float close=1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(.014f,.089f,gap));
                    // At a high sampling rate the last approach may never
                    // cross the per-frame motion threshold. The arrival
                    // must still meet the fully seated pose at w=.999.
                    float seated=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.77f,.999f,w));
                    close=Mathf.Max(close,seated);
                    position*=Mathf.Lerp(.20f,1f,close);
                }
                var targetWrist=p[wrist];
                p[wrist]=Vector3.Lerp(savedPose[Wrist]+carry,targetWrist,position);
                if(drawing && i==0 && HasOuterThumb(frame))
                {
                    // The web stays to the outside of the column. Carry the
                    // open fingers past its front face before closing them.
                    // Project the wrist onto the same grip-local plane as
                    // the measured hand, leaving the clip in charge of rise.
                    var remaining=targetWrist-p[wrist];
                    float approach=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.115f,.46f,w));
                    float open=1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(.76f,.99f,w));
                    float tangent=Mathf.Clamp(Vector3.Dot(remaining,frame.Across),0,.039f);
                    float side=Mathf.Clamp(Vector3.Dot(remaining,frame.Right),-.014f,0);
                    float route=Mathf.Min(.014f,frame.Vertical*.84f)*open;
                    p[wrist]+=approach*(frame.Across*(tangent+route)+
                        frame.Right*(side-Mathf.Min(.003f,frame.Horizontal*.12f)*open));
                }
                for(int j=Wrist;j<SideCount;j++)q[s+j]=Quaternion.Slerp(savedRotation[j],q[s+j],blend);
                RebuildFingers(s);
            }
            if(drawing && s==0 && HasOuterThumb(frame) && w<.9999f)
            {
                // An open support hand approaches from below the upper
                // mounting rail. A straight interpolation between two
                // clear endpoints cuts its index through the lower lip.
                // Carry the entire palm below the lip while it closes.
                float sweep=shape.FingerAxis[11].magnitude+shape.FingerAxis[12].magnitude+shape.DistalCap[13].magnitude;
                float shelf=Mathf.Min(frame.Length*.86f,shape.FingerPad[11]+shape.FingerPad[12]+sweep*.063f);
                float opening=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.01f,.321f,w));
                float closing=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.474f,1f,w));
                var clearance=frame.Axis*(shelf*opening*(1-closing));
                for(int j=Wrist;j<SideCount;j++)p[j]-=clearance;
            }
            if(s==0 && drawArrival<.9999f && (drawing || motion==SignatureAction.Idle) &&
                !frame.Paired && art==null)
            {
                var correction=(raw-p[Wrist])*(1-Mathf.SmoothStep(0,1,drawArrival));
                for(int k=Wrist;k<SideCount;k++)p[k]+=correction;
            }
        }

        private void RebuildFingers(int s)
        {
            var rest=shape.Rest;
            for(int k=s+Digits;k<s+SideCount;k++)
            {
                int parent=(k-s-Digits)%3==0?s+Wrist:k-1;
                p[k]=p[parent]+q[parent]*(rest[k]-rest[parent]);
            }
        }

        // Use the actual outline of the selected skin to refine the
        // analytic pose. Move a finger through its joints only. No vertex
        // projection or scaling is applied to the hand mesh.
        private float SeatPalm(HandEnvelope.Contact map,int wrist,Vector3 start,Vector3 outward)
        {
            float peak=0,second=0;
            foreach(var pad in shape.ContactPad[wrist])
            {
                var x=start+q[wrist]*pad;
                float pressure=map.Pressure(x,outward,.012f);
                if(pressure>peak){second=peak;peak=pressure;}
                else if(pressure>second)second=pressure;
            }
            return Mathf.Max(0,.32f*peak+.68f*second-.0005f);
        }
        private void SeatFinger(HandEnvelope.Contact map,HandSurface patch,int joint,Vector2 dims,Vector2 start)
        {
            int end=joint+2;
            for(int k=joint;k<=end;k++)
            {
                var center=p[k]+q[k]*shape.FingerAxis[k]*.54f;
                Vector2 radial=Normal(patch.Coordinates(center),dims,start);
                Vector3 outward=patch.Vector(radial);
                float peak=0,second=0;
                Vector3 point=default;
                foreach(var v in shape.ContactPad[k])
                {
                    var x=p[k]+q[k]*v;
                    float pressure=map.Pressure(x,outward,.012f);
                    if(pressure>peak){second=peak;peak=pressure;point=x;}
                    else if(pressure>second)second=pressure;
                }
                var magnitude=.38f*peak+.62f*second;
                if(magnitude<.0007f)continue;
                int pivot=k>joint?k-1:k;
                if(k==end && Vector3.Cross(outward,point-p[pivot]).sqrMagnitude<.00012f)pivot=joint;
                var shift=outward*(magnitude-.0004f);
                Turn(pivot,end,point,shift,k==end?9f:10f);
            }
        }

        private readonly float[] webLift=new float[2];
        private void SeatWeb(HandEnvelope.Contact map,HandSurface frame,int start,Vector2 out2,Vector2 radii)
        {
            int side=start==0?0:1;
            var outward=frame.Vector(out2);
            float amount=webLift[side];
            if(!haveShape[side] || shapeOwner[side]!=targetArt[side] || confidence[side]<.995f ||
                map.Section!=null && map.Section.Moving)
            {
                float maximum=0,runner=0;
                foreach(var probe in shape.Web[side])
                {
                    var x=ProbePosition(probe);
                    if(Vector3.Dot(x-frame.Center,outward)<.0005f)continue;
                    float depth=map.Pressure(x,outward,.009f);
                    if(depth>maximum){runner=maximum;maximum=depth;}
                    else if(depth>runner)runner=depth;
                }
                amount=webLift[side]=Mathf.Clamp(maximum*.78f+runner*.22f-.00024f,0,.008f);
            }
            if(amount<.0002f)return;
            Vector3 shift=outward*amount;
            for(int k=start+Wrist;k<start+SideCount;k++)p[k]+=shift;
            for(int joint=start+Digits;joint<start+SideCount;joint+=3)
            {
                int end=joint+2;
                var tip=p[end]+q[end]*shape.FingerAxis[end]*.65f;
                // A rigid palm correction must leave the finger pads on the
                // surface. Orbit each chain back about its first knuckle.
                Turn(joint,end,tip,-shift*.90f,10f);
                if(amount>.002f)SeatFinger(map,frame,joint,radii,out2);
            }
        }

        // A hand supporting a horizontal surface has a pronounced forward
        // thumb track in the host animation. Keep the original palm plane
        // and the direction of each phalanx. A cylindrical wrap would pull
        // the thumb upwards even on an unobstructed surface.
        private float RestoreSupportPlane(HandSurface frame,HandEnvelope.Contact map,Vector2 normal)
        {
            if(frame.Column || frame.Overhand || frame.Paired || targetArt[0]!=null ||
               !driver[8] || !driver[9] || !driver[10] || !driver[11] || !driver[14] || !driver[20])return 0;
            var ahead=driver[10].position-driver[8].position;
            var length=driver[14].position-driver[7].position;
            var width=driver[11].position-driver[20].position;
            if(ahead.sqrMagnitude<.0001f || Vector3.Cross(length,width).sqrMagnitude<1e-7f)return 0;
            float amount=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.27f,.76f,Vector3.Dot(ahead.normalized,frame.Axis)));
            if(amount<.0001f)return 0;
            if(PlaceCradle(frame,length,width,amount))return amount;
            var pose=Quaternion.LookRotation(length,width);
            var current=Quaternion.LookRotation(p[14]-p[7],p[11]-p[20]);
            var turn=Quaternion.RotateTowards(Quaternion.identity,pose*Quaternion.Inverse(current),44f);
            turn=Quaternion.Slerp(Quaternion.identity,turn,amount);
            var pivot=(p[11]+p[14]+p[17]+p[20])*.25f;
            p[7]=pivot+turn*(p[7]-pivot);
            for(int k=Wrist;k<SideCount;k++)q[k]=turn*q[k];
            RebuildFingers(0);
            if(map.Active)
            {
                var outside=frame.Vector(normal);
                var lift=outside*SeatPalm(map,Wrist,p[7],outside);
                for(int k=Wrist;k<SideCount;k++)p[k]+=lift;
            }
            return amount;
        }

        private void AllowForGlove(HandSurface f,NativeHandSection section,float forward)
        {
            // A forward palm turns the proximal crease under the lower
            // edge. The joint itself may be clear while the line between
            // two landmarks is touching. Reserve a small part of the
            // measured finger pad at the edge, in the moving profile.
            if(f.Column || f.Overhand || section==null || !section.Ready || !nativePivots[0])return;
            var map=section.CoordinatesIn(nativePivots[0]);
            var below=-f.Across;
            var outward=-f.Right;
            float pad=Mathf.Clamp(shape.FingerPad[11]*.24f,.00145f,.00205f);
            float underside=0,edge=0;
            for(int k=8;k<SideCount;k++)
            foreach(var probe in shape.Crease[k])
            {
                var x=ProbePosition(probe);
                var point=f.Coordinates(x);
                if(k>=11 && point.y<-.50f*f.Vertical && Mathf.Abs(point.x)<f.Horizontal*.95f)
                {
                    if(point.y> -f.Vertical-.0015f && point.y<-.78f*f.Vertical)
                        underside=Mathf.Max(underside,pad*forward);
                    float gap=section.MovingPressure(map,x-below*.00055f,below,.0025f);
                    underside=Mathf.Max(underside,gap-.0002f);
                }
                if(k<=10 && point.x<-.68f*f.Horizontal)
                {
                    float push=section.MovingPressure(map,x,outward,.0046f);
                    edge=Mathf.Max(edge,push-.0001f);
                }
            }
            float width=Mathf.Clamp(edge,0,.0038f)*section.Blend;
            float height=Mathf.Min(.0023f,underside)*section.Blend;
            if(width+height<.0001f)return;
            var delta=outward*width+below*height;
            for(int k=Wrist;k<SideCount;k++)p[k]+=delta;
        }

        // Keep the arc of the source thumb. A sequence of independent
        // rim targets can overshoot the middle contact on a shorter hand,
        // forcing the last phalanx nearly horizontal. Rotate all three
        // links together so the distal joint keeps its source bend.
        private bool FitUpperThumb(HandSurface frame,float pad,float breadth)
        {
            if(!driver[8] || !driver[9] || !driver[10] || !driver[11])return false;
            var a=driver[8].rotation*shape.FromDriver[8];
            var b=driver[9].rotation*shape.FromDriver[9];
            var c=driver[10].rotation*shape.FromDriver[10];
            var reach=a*shape.FingerAxis[8]+b*shape.FingerAxis[9];
            float margin=Mathf.Max(pad*3.65f,1.20f*(shape.FingerPad[8]+shape.FingerPad[11]));
            float depth=Mathf.Min(-.42f*breadth,Vector3.Dot(p[11]-frame.Center,frame.Axis)-margin);
            float rise=frame.Vertical+2.10f*pad;
            var contact=frame.Center+frame.Right*(frame.Horizontal*.25f)+frame.Across*rise+frame.Axis*depth;
            var toward=contact-p[8];
            if(reach.sqrMagnitude<.00002f || toward.sqrMagnitude<.00002f)return false;
            var adjust=Quaternion.RotateTowards(Quaternion.identity,Quaternion.FromToRotation(reach,toward),34f);
            q[8]=adjust*a;q[9]=adjust*b;q[10]=adjust*c;
            p[9]=p[8]+q[8]*shape.FingerAxis[8];
            p[10]=p[9]+q[9]*shape.FingerAxis[9];
            return true;
        }

        // A curled fingertip can be closer to the underside of a thin
        // raised trim than to its top. Probe the two visible exits with
        // the blended skin weights, preserving the first knuckle.
        private void ClearUpperCrease(HandSurface frame,NativeHandSection section)
        {
            if(section==null || !section.Ready || !nativePivots[0])return;
            var toLocal=section.CoordinatesIn(nativePivots[0]);
            for(int end=13;end<=22;end+=3)
            {
                for(int pass=0;pass<2;pass++)
                {
                    float peak=.00045f;
                    Vector3 point=default,axis=default;
                    foreach(var probe in shape.Crease[end])
                    {
                        var x=ProbePosition(probe);
                        var uv=frame.Coordinates(x);
                        if(uv.x<-.001f || uv.y<.002f)continue;
                        var near=uv.y<frame.Vertical*.82f?-frame.Across:frame.Across;
                        float leave=section.MovingPressure(toLocal,x-near*.00028f,near,.007f);
                        float side=section.MovingPressure(toLocal,x-frame.Right*.00028f,frame.Right,.007f);
                        if(leave<.0001f || side<.0001f)continue;
                        float depth=Mathf.Min(leave,side);
                        if(depth<=peak)continue;
                        point=x;axis=side<leave?frame.Right:near;peak=depth;
                    }
                    if(peak<.00046f)break;
                    Turn(end-1,end,point,axis*Mathf.Min(peak,.004f),pass==0?8f:4f);
                }
            }
        }

        private void CheckThumbSeparation(HandSurface frame)
        {
            int count=PadSurface(11,1,3);
            if(count==0)return;
            var outward=-frame.Axis;
            float root=SkinOverlap(count,shape.Crease[9],outward,.0036f,out var lower);
            float tip=SkinOverlap(count,shape.Crease[10],outward,.0036f,out var upper);
            float depth=Mathf.Max(root,tip);
            if(depth>.00055f)
                Turn(8,10,tip>root?upper:lower,outward*Mathf.Min(.009f,depth+.00045f),9f);
        }

        // A mounted foregrip is not rotationally symmetric in use.
        // Keep the opposing thumb on the open side during the approach.
        // A new minimum on the far side of the handle is unreachable
        // without passing through the handle or releasing the whole hand.
        private bool HasOuterThumb(HandSurface f)=>f.Column && !f.Paired && f.Length>.001f &&
            activeArt!=null && targetArt[0]==activeArt && shape.CanBend[8] &&
            shape.CanBend[9] && shape.CanBend[10];

        private void PlaceOuterThumb(HandSurface f,HandEnvelope.Contact map)
        {
            // Build the contact end of the interpolation in the rigid
            // handle frame. The free end is still the unmodified native clip.
            // No animation-time blend or camera-space hand pose is sampled here.
            float l0=shape.FingerAxis[8].magnitude;
            float l1=shape.FingerAxis[9].magnitude;
            float l2=shape.DistalCap[10].magnitude;
            float height=Vector3.Dot(p[8]-f.Center,f.Axis);
            float room=f.Length-shape.FingerPad[9]-height;
            float rise=Mathf.Clamp(room/Mathf.Max(.01f,l0+l1+l2),.16f,.39f);
            float near=-f.Horizontal-shape.FingerPad[9]-.00105f;
            float origin=Vector3.Dot(p[8]-f.Center,f.Right);
            float extra=0;
            for(int pass=0;pass<4;pass++)
            {
                float reach=near-extra;
                var previous=Quaternion.identity;
                for(int k=8;k<=10;k++)
                {
                    float x=Vector3.Dot(p[k]-f.Center,f.Right);
                    float sideways=k==8?Mathf.Clamp((reach-origin)/l0,-.31f,.36f):
                        k==9?Mathf.Clamp((reach-x)/l1,-.14f,.14f):-.029f;
                    float up=rise+(k==8?.079f:k==9?.005f:-.042f);
                    var dir=f.Right*sideways+f.Axis*up+f.Across*Mathf.Sqrt(Mathf.Max(.01f,1-up*up-sideways*sideways));
                    var orientation=Quaternion.LookRotation(dir,f.Right-f.Axis*.13f);
                    if(k!=8 && BendInPlane(Quaternion.Inverse(previous)*orientation,true,k==10,out var safe))
                        orientation=previous*safe;
                    previous=orientation;
                    q[k]=orientation*Quaternion.Inverse(shape.DigitFrame[k]);
                    if(k!=10)p[k+1]=p[k]+q[k]*shape.FingerAxis[k];
                }
                if(pass==3 || !map.Active)return;
                float peak=0;
                for(int k=8;k<=10;k++)
                    foreach(var sample in shape.Crease[k])
                        peak=Mathf.Max(peak,map.Inside(ProbePosition(sample)));
                if(peak<.00068f || extra>=.011f)return;
                extra=Mathf.Min(.011f,extra+Mathf.Min(.0065f,peak+.00034f));
            }
        }

        private void FitContact(int s,HandSurface frame)
        {
            if(frame.Paired && PlaceTwoHands(s,frame))return;
            if(s==0 && frame.OffsetLoop && targetArt[0]==null)
            {
                SeatOffsetSupport(frame);
                return;
            }
            if(s==0 && frame.Column && !frame.Paired && targetArt[0]==null)
            {
                SeatSupportHandle(frame);
                return;
            }
            var rest=shape.Rest;
            int wrist=s+Wrist,thumb=s+Digits,index=thumb+3,middle=index+3,little=middle+6;
            var support=frame;
            bool left=s==0;
            float breadth=Vector3.Distance(rest[index],rest[little]);
            float pad=Mathf.Clamp(breadth*.14f,.0053f,.0094f);
            var radii=new Vector2(frame.Horizontal,frame.Vertical);
            if(frame.Paired && left)
            {
                frame.Center-=frame.Axis*(breadth*.155f);
                radii+=new Vector2(pad*1.18f,pad*2.13f);
            }
            if(frame.Column && !left && !frame.Paired)
                frame.Center-=frame.Axis*(breadth*.145f);
            // Keep the heel of each palm outside the inner hand. Bigger
            // gloves need more clearance at the wrist than at the knuckles.
            var heel=Mathf.InverseLerp(.041f,.061f,breadth);
            float yaw=frame.Paired ? Mathf.Lerp(.042f,.125f,heel) : .045f;
            if(left && frame.Column && !frame.Paired && targetArt[0]!=null)
            {
                float room=targetArt[0].ClearanceYaw(frame);
                float bulky=Mathf.Max(shape.CuffSpread[0],Mathf.InverseLerp(.032f,.055f,shape.Sleeve));
                float turn=Mathf.Atan(yaw+.74f*room)+room*Mathf.Lerp(.22f,.71f,bulky);
                yaw=Mathf.Tan(Mathf.Min(1.15f,turn));
                frame.Center-=frame.Axis*(room*Mathf.Lerp(.014f,.022f,heel));
            }
            Vector2 out2=frame.Column?new Vector2(left?-.99f:.99f,yaw):
                frame.Overhand?new Vector2(-.65f,.76f):new Vector2(-.63f,-.78f);
            if(left && frame.Wide>0)
                out2=Vector2.Lerp(out2,new Vector2(.045f,-1f),frame.Wide);
            out2.Normalize();
            float direction0=frame.Column&&left || frame.Overhand?-1f:1f;
            Vector3 curl=frame.Vector(new Vector2(-out2.y,out2.x))*direction0;
            float incline=frame.Column?(frame.Paired ? (left?.13f:.18f) : left?.08f:.15f):frame.Overhand?.36f:Mathf.Lerp(.92f,.48f,frame.Wide);
            if(frame.Paired)
            {
                incline+=shape.CuffSpread[left?0:1]*(left?.56f:.20f);
                if(!left)frame.Center-=frame.Axis*(breadth*.073f);
            }
            Vector3 lengthAxis=curl*Mathf.Cos(incline)+frame.Axis*Mathf.Sin(incline);
            Vector3 widthAxis=frame.Axis*Mathf.Cos(incline)-curl*Mathf.Sin(incline);
            if(frame.Overhand)widthAxis=-widthAxis;
            var src=Quaternion.LookRotation(p[middle]-p[wrist],p[index]-p[little]);
            var aim=Quaternion.LookRotation(lengthAxis,widthAxis)*Quaternion.Inverse(src);
            // The contact frame constrains both palm axes. Limiting this turn
            // in world space makes an otherwise stationary palm slide when
            // the host changes its IK marker. The release blend below controls
            // how far the constrained pose contributes to the actual gesture.
            var rot=aim.normalized;
            for(int k=wrist;k<s+SideCount;k++)q[k]=rot*q[k];
            RebuildFingers(s);
            Vector3 reach=p[middle]-p[wrist];
            float thickness=shape.PalmDepth[left?0:1];
            // The metacarpal line is not the center of the skin. In particular
            // the character's thumb pad can sit much further towards the prop.
            float clearancePalm=frame.Column ? Mathf.Max(pad*1.63f,thickness*.96f) :
                Mathf.Max(pad*1.40f,thickness*.80f);
            if(frame.Paired && left)clearancePalm=Mathf.Max(pad*1.55f,thickness*.82f);
            if(!frame.Paired || !left)
            {
                float relief=shape.PalmPad[left?0:1]*(frame.Column?(left?.98f:1.045f):.928f);
                if(!left && !frame.Paired)relief+=.0015f;
                clearancePalm=Mathf.Min(clearancePalm+.0115f,Mathf.Max(clearancePalm,relief));
            }
            var tangent=Ellipse(out2,radii)+out2*clearancePalm;
            Vector3 planned=frame.Center+frame.Vector(tangent);
            var delta=planned-(p[wrist]+reach*(frame.Column?.66f:.86f));
            var art=targetArt[left?0:1];
            var map=art!=null && !frame.Paired ? art.TouchMap():default;
            if(art!=null && left && !frame.Paired)
            {
                map.Surface=support;
                if(!frame.Column && map.Active && BodyPose.Rear>.0001f)
                {
                    // A movable handguard contact may slide within its
                    // bearing strip. Never move a socket or the prop.
                    float slide=0;
                    for(int i=1;i<=5;i++)
                    {
                        float travel=BodyPose.Rear*i*.2f;
                        var seat=frame.Center-frame.Axis*(travel+.4f*BodyPose.Breadth);
                        if(map.Inside(seat)<.005f || map.Inside(seat-frame.Across*(frame.Vertical+.006f))>.004f)break;
                        slide=travel;
                    }
                    delta-=frame.Axis*slide;
                    frame.Center-=frame.Axis*slide;
                }
            }
            var section=sections[left?0:1];
            bool sliced=art==null && !frame.Paired && section!=null && section.Ready;
            if(sliced)map=new HandEnvelope.Contact{Section=section,Surface=frame};
            if(map.Active)
            {
                var outward=frame.Vector(out2);
                delta+=outward*SeatPalm(map,wrist,p[wrist]+delta,outward);
            }
            if(left && frame.Paired)delta-=frame.Right*PalmRoom(frame,p[wrist]+delta);
            for(int k=wrist;k<s+SideCount;k++)p[k]+=delta;
            float follow=left?RestoreSupportPlane(frame,map,out2):0;
            for(int finger=0;finger<5;finger++)
            {
                int joint=thumb+3*finger;
                if(left && frame.Overhand && finger==0 && FitUpperThumb(frame,pad,breadth))
                {
                    if(map.Active)SeatFinger(map,frame,joint,radii,out2);
                    continue;
                }
                float direction=direction0;
                if(finger==0)direction=-direction;
                float clearance=Mathf.Max(shape.FingerPad[joint+1],pad*(finger==0?1.16f:finger==4?.82f:.96f));
                if(finger==0 && !(frame.Paired && left))clearance+=frame.Column?.0024f:.0006f;
                if(sliced && left && !frame.Overhand && finger>0)clearance+=(finger==4?.0052f:.0018f)*section.Blend;
                var dims=radii+Vector2.one*(clearance+Mathf.Min(.0036f,.22f*pad));
                for(int k=joint;k<joint+3;k++)
                {
                    Vector3 bone=shape.FingerAxis[k];
                    var source=q[k]*bone;
                    float length=source.magnitude;
                    if(length<.001f)continue;
                    var begin=frame.Coordinates(p[k]);
                    var radial=Unit(new Vector2(begin.x/dims.x,begin.y/dims.y),out2);
                    float advance=Mathf.Clamp(Vector3.Dot(source,frame.Axis),-length*.58f,length*.58f);
                    float retained=frame.Column && !left && finger==1?.59f:.13f;
                    if(frame.Paired && !left && finger>0)
                    {
                        var z=Vector3.Dot(p[k]-frame.Center,frame.Axis);
                        float limit=breadth*(.47f-(finger-1)*.295f);
                        advance=Mathf.Max(-length*.48f,Mathf.Min(advance,limit-z));
                        if(finger==1)retained=.32f;
                    }
                    float l=Mathf.Sqrt(Mathf.Max(.0f,length*length-advance*advance));
                    float target=Mathf.Atan2(radial.y,radial.x);
                    // Approximate the local arc length then correct its chord.
                    float tangentLength=new Vector2(dims.x*radial.y,dims.y*radial.x).magnitude;
                    float angle=Mathf.Clamp(l/Mathf.Max(.004f,tangentLength),.09f,1.8f);
                    Vector2 step=default;
                    for(int n=0;n<4;n++)
                    {
                        float endAngle=target+direction*angle;
                        Vector2 rim=new Vector2(Mathf.Cos(endAngle)*dims.x,Mathf.Sin(endAngle)*dims.y);
                        step=rim-begin;
                        float qlen=step.magnitude;
                        if(Mathf.Abs(qlen-l)<.0001f)break;
                        angle=Mathf.Clamp(angle*l/Mathf.Max(.001f,qlen),.03f,1.9f);
                    }
                    var curved=frame.Vector(Unit(step,radial)*l)+advance*frame.Axis;
                    var preferred=Vector3.Slerp(curved.normalized,source.normalized,retained)*length;
                    Vector3 align=preferred;
                    for(int n=0;n<3;n++)
                    {
                        var tip=frame.Coordinates(p[k]+align);
                        Vector2 norm=Normal(tip,dims,radial);
                        float intrusion=Vector2.Dot(Ellipse(norm,dims)-tip,norm);
                        if(intrusion<.0001f)break;
                        align=(align+frame.Vector(norm)*intrusion).normalized*length;
                    }
                    // Paired poses share one patch. Keep both thumbs on the
                    // outside, staggered along the prop instead of solving two
                    // mirrored loops that meet inside the other hand.
                    if(frame.Paired && finger==0)
                    {
                        int link=k-joint;
                        float x=left?-(frame.Horizontal+pad*(link==0?2.38f:link==1?3.3f:3.0f)):
                            link==0?-frame.Horizontal*.80f:-frame.Horizontal-pad*(link==1?1.7f:1.56f);
                        float y=frame.Vertical*(left?(link==0?-1.32f:link==1?-.26f:1.04f):
                            (link==0?-1.42f:link==1?-.88f:.63f));
                        if(left)y+=link==0?-.003f:link==1?.005f:.010f;
                        float z=breadth*(left?(link==0?.56f:.73f):(link==0?.46f:.67f));
                        var thumbGoal=frame.Center+frame.Vector(new Vector2(x,y))+frame.Axis*z;
                        var distance=thumbGoal-p[k];
                        if(distance.sqrMagnitude>1e-8f)align=distance.normalized*length;
                    }
                    if(frame.Overhand && finger>0)
                    {
                        float floor=-frame.Vertical*.40f;
                        var to=frame.Coordinates(p[k]+align);
                        if(to.y<floor)
                        {
                            float dx=Mathf.Max(0,dims.x-to.x);
                            align=(align+frame.Vector(new Vector2(dx,.34f*(floor-to.y)))).normalized*length;
                        }
                    }
                    if(finger==0 && left && !frame.Column && art!=null)
                    {
                        // Preserve forward travel on a clear horizontal
                        // contact, including a substituted display. When
                        // host and presentation have different palm axes,
                        // use the longitudinal axis of the visible patch.
                        var raw=driver[10].position-driver[8].position;
                        float forwardBlend=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.60f,.85f,
                            Vector3.Dot(raw.normalized,frame.Axis)));
                        var along=(frame.Axis+Mathf.Lerp(.20f,.56f,frame.Wide)*frame.Across+
                            Mathf.Lerp(.08f,.38f,frame.Wide)*frame.Right).normalized;
                        if(forwardBlend>.001f)
                        {
                            var dir=k<10?driver[k+1].position-driver[k].position:driver[k].rotation*shape.FromDriver[k]*bone;
                            if(dir.sqrMagnitude>1e-8f)
                                along=Vector3.Slerp(along,dir.normalized,forwardBlend*.72f);
                        }
                        float aimAlong=Mathf.Max(forwardBlend*.83f,frame.Wide*.89f);
                        align=Vector3.Slerp(align,along*length,aimAlong);
                    }
                    if(finger==0 && follow>.001f)
                    {
                        var native=driver[k].rotation*shape.FromDriver[k];
                        var line=k<10?driver[k+1].position-driver[k].position:native*bone;
                        if(line.sqrMagnitude>1e-8f)
                        {
                            q[k]=Quaternion.Slerp(q[k],native,follow);
                            source=q[k]*bone;
                            align=Vector3.Slerp(align,line.normalized*length,follow);
                        }
                    }
                    var steering=Quaternion.RotateTowards(Quaternion.identity,Quaternion.FromToRotation(source,align),
                        finger==0?(frame.Overhand?66f:55f):frame.Column?50f:49f);
                    q[k]=steering*q[k];
                    for(int child=k+1;child<joint+3;child++)q[child]=steering*q[child];
                    if(k<joint+2)p[k+1]=p[k]+q[k]*bone;
                }
                if(map.Active)SeatFinger(map,frame,joint,dims,out2);
            }
            if(map.Active)
            {
                SeatWeb(map,frame,s,out2,radii);
                int side=left?0:1;
                if(!haveShape[side] && confidence[side]>.99f && motion==SignatureAction.Idle &&
                   !interacting && (map.Section==null || !map.Section.Moving))
                    RelaxCreases(s,map,frame,radii,out2);
            }
            else webLift[left?0:1]=0;
            if(sliced && left)AllowForGlove(frame,section,follow);
            if(sliced && left && !frame.Overhand && !frame.Column && section.HasTravel &&
                nativePivots[0] && !haveShape[0] && (motion==SignatureAction.Idle || section.DuringDraw) && confidence[0]>.99f)
            {
                if(follow>.1f)RestCradleThumb(frame,follow);
                ConstrainDigits(0);
                SeatHandleDigit(Digits,section.CoordinatesIn(nativePivots[0]),section,
                    frame.Right,frame.Across,section.Blend);
            }
            if(left && frame.Canopy>.001f && !frame.Paired && !frame.Column)
            {
                // A wide top-mounted part hides the far side of the hand.
                // Seat the palm lower around the actual cylindrical support;
                // keep the entire thumb, wrist, fingers and glove together.
                var radial=frame.Coordinates(p[Wrist]);
                float oldAngle=Mathf.Atan2(-radial.y,-radial.x)*Mathf.Rad2Deg;
                float turn=Mathf.Clamp(66f-oldAngle,0,57)*frame.Canopy;
                var roll=Quaternion.AngleAxis(turn,frame.Axis);
                p[Wrist]=frame.Center+roll*(p[Wrist]-frame.Center)-frame.Axis*(frame.Canopy*.016f);
                for(int k=Wrist;k<SideCount;k++)q[k]=roll*q[k];
                RebuildFingers(0);
                // Keep the thumb along the fore-end instead of curling
                // the end of the thumb up and back under the rim.
                var distal=shape.DistalCap[10];
                if(distal.sqrMagnitude>1e-7f)
                {
                    var line=p[10]+q[10]*distal-p[8];
                    float rake=Mathf.Atan2(Vector3.Dot(line,frame.Axis),Vector3.Dot(line,frame.Across))*Mathf.Rad2Deg;
                    var swing=Quaternion.AngleAxis(Mathf.Clamp(34f-rake,0,19)*frame.Canopy,frame.Right);
                    for(int k=8;k<=10;k++)q[k]=swing*q[k];
                    var middleLink=q[9]*shape.FingerAxis[9];
                    q[10]=Quaternion.RotateTowards(q[10],Aligned(q[10],distal,middleLink),21f*frame.Canopy);
                    RebuildFingers(0);
                    var test=p[10]+q[10]*distal*.62f;
                    var point=frame.Coordinates(test);
                    var normal=Normal(point,radii,Vector2.left);
                    var padPoint=Ellipse(normal,radii)+normal*(shape.FingerPad[10]+.0028f);
                    var difference=frame.Vector(padPoint-point);
                    if(Vector3.Dot(difference,frame.Vector(normal))<0)
                    {
                        var contact=Quaternion.FromToRotation(test-p[8],test+difference-p[8]);
                        var press=Quaternion.RotateTowards(Quaternion.identity,contact,17f*frame.Canopy);
                        for(int k=8;k<=10;k++)q[k]=press*q[k];
                        RebuildFingers(0);
                    }
                }
            }
            if(sliced && !left && frame.Column && nativePivots[1] && !haveShape[1] &&
               (motion==SignatureAction.Idle || section.DuringDraw) && confidence[1]>.99f)
            {
                // Recheck the actual primary grip after the joint limits.
                // A straightened pad can touch a different section than the
                // uncorrected finger. Leave a clear finger free to animate.
                ConstrainDigits(s);
                var reference=section.CoordinatesIn(nativePivots[1]);
                for(int first=thumb;first<s+SideCount;first+=3)
                    SeatHandleDigit(first,reference,section,-frame.Right,frame.Across,section.Blend);
            }
            if(left && frame.Overhand)
            {
                ClearUpperCrease(frame,section);
                CheckThumbSeparation(frame);
                ClearTouchingTips(frame);
            }
            if(frame.Paired && left)SeparatePair(frame);
        }
    }
}
