using UnityEngine;
using static Gfl2.Destroyer.FirstPersonHandShape;

namespace Gfl2.Destroyer
{
    internal sealed partial class FirstPersonHandPose
    {
        // The host animator advances in game time. Unscaled elapsed time
        // includes loading and readback stalls, which previously consumed
        // most of the release in one update.
        private static float PoseStep=>Mathf.Clamp(Time.deltaTime,0,1f/30f);
        // At a steady low frame rate the controller can advance more
        // than 1/30 s every update. Keep that time for finger motion and
        // release weights. A suspension or a load is not an animation step.
        private static float HandStep=>Time.deltaTime>.085f ? PoseStep : Mathf.Clamp(Time.deltaTime,0,1f/15f);
        private bool gestureDeparted;

        // Each entry is in its own wrist's coordinates. Never filter the
        // camera, parent transform or animation controller. Keep two copies
        // because the camera can resample the pose several times per frame.
        private struct MotionSample
        {
            internal Quaternion Input,Draw;
        }
        private struct MotionKey
        {
            internal Transform Parent;
            internal CommanderView Display;
            internal int Tick,Pending;
            internal Vector3 Position;
            internal Quaternion Rotation;
        }
        private readonly MotionSample[] previousPose=new MotionSample[Total];
        private readonly MotionSample[] outputPose=new MotionSample[Total];
        private readonly MotionKey[] previousKey=new MotionKey[2];
        private readonly MotionKey[] outputKey=new MotionKey[2];
        private void StartFingerFrame()
        {
            previousKey[0]=outputKey[0];previousKey[1]=outputKey[1];
            System.Array.Copy(outputPose,previousPose,Total);
        }

        // When the source thumb starts closing on the approach, let it
        // start adapting to the visible surface before the wrist arrives.
        private void PrepareReturningThumb()
        {
            if(!wristAway || inspectMix<.01f || activeArt==null || targets[0].Paired ||
               neutralContact[0].Body==null || neutralContact[0].Body!=activeArt.ContactShape ||
               lastGestureBlend>.01f || confidence[0]>.995f)return;
            float near=1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(.106f,.169f,awayDistance));
            if(near<=0)return;
            var wrist=Quaternion.Inverse(driver[Wrist].rotation*shape.FromDriver[Wrist]);
            float spread=0;
            for(int k=8;k<=10;k++)
                spread+=Quaternion.Angle(wrist*driver[k].rotation*shape.FromDriver[k],sourceReference[k]);
            float close=1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(3.5f,19.5f,spread/3));
            float influence=inspectMix*near*close;
            if(influence<.001f)return;
            var palm=q[Wrist]*Quaternion.Inverse(contactPose[Wrist]);
            for(int k=8;k<=10;k++)
                q[k]=Quaternion.Slerp(q[k],palm*contactPose[k],influence);
            RebuildFingers(0);
        }
        private void MatchReturningGesture()
        {
            var endpoint=neutralContact[0];
            if(!gestureDeparted || !watchingGesture || !wristKnown || !endpoint.Live ||
                endpoint.Display!=activeArt || lastGestureBlend>.95f || confidence[0]>.999f)return;
            float distance=Vector3.Distance(neutralMarker[0],homeWrist);
            float arrive=1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(.018f,.132f,distance));
            if(arrive<=.001f)return;
            var palm=q[Wrist]*Quaternion.Inverse(contactPose[Wrist]);
            var raw=Quaternion.Inverse(driver[Wrist].rotation*shape.FromDriver[Wrist]);
            for(int k=Digits;k<SideCount;k+=3)
            {
                // A finger may still be completing the sign while its
                // neighbours are already folding back into the hand.
                float spread=0;
                for(int child=k;child<k+3;child++)
                    spread+=Quaternion.Angle(raw*driver[child].rotation*shape.FromDriver[child],sourceReference[child]);
                float amount=arrive*(1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(6,49,spread/3)));
                for(int child=k;child<k+3;child++)
                    q[child]=Quaternion.Slerp(q[child],palm*contactPose[child],amount);
            }
            RebuildFingers(0);
        }

        // Limit only the extra motion from contact fitting. Measure the
        // travel of each chain at its joints and tip. Apply one fraction
        // to all three phalanges to keep the curl coherent.
        private bool BlendContactFingers(int s)
        {
            int side=s==0?0:1;
            var before=previousKey[side];
            int tick=Time.frameCount;
            bool known=before.Tick==tick-1 && before.Parent==referenceFrame && before.Display==activeArt;
            int wrist=s+Wrist;
            var unroll=referenceFrame?Quaternion.Inverse(referenceFrame.rotation):Quaternion.identity;
            var anchor=referenceFrame?referenceFrame.position:Vector3.zero;
            var position=unroll*(driver[wrist].position-anchor);
            var rotation=unroll*driver[wrist].rotation;
            outputKey[side]=new MotionKey{Parent=referenceFrame,Display=activeArt,Tick=tick,
                Position=position,Rotation=rotation};
            float speed=0;
            bool returning=watchingGesture && gestureDeparted && lastGestureBlend<.95f;
            if(known && side==0 && !targets[side].Paired && (supportAway || returning || inspectMix>.001f && activeArt!=null))
            {
                // A closed thumb on the source and on the displayed model
                // can have very different angles. Let the rolling wrist
                // provide travel while it is still moving. At the end of
                // the motion this extra allowance goes back to zero.
                speed=Mathf.Clamp01(Mathf.Max(Quaternion.Angle(rotation,before.Rotation)/14f,
                    Vector3.Distance(position,before.Position)/.024f))*(supportAway || returning?1:inspectMix);
            }
            // During a real draw the host already carries the new hand
            // into place. Complete the relative finger turn on that arc.
            // Applying the slow release budget here used to keep closing
            // fingers for several frames after the weapon was stationary.
            bool drawing=known && motion==SignatureAction.Switch && player &&
                Gfl2Cast.Is<EFT.Player.FirearmController>(player.HandsController, out var firearm) &&
                Gfl2Cast.Is<EFT.Player.FirearmController.SpawnOperation>(firearm.CurrentOperation);
            float approach=0;
            if(drawing)
            {
                float step=Mathf.Max(.001f,HandStep);
                float linear=Vector3.Distance(position,before.Position)/step;
                float rotationSpeed=Quaternion.Angle(rotation,before.Rotation)/step;
                float travel=Mathf.Abs(confidence[side]-frameConfidence[side])/step;
                approach=Mathf.Clamp01(Mathf.Max(travel*.20f,Mathf.Max(linear*3.5f,rotationSpeed*.008f)));
            }
            var local=Quaternion.Inverse(q[wrist]);
            var raw=Quaternion.Inverse(driver[wrist].rotation*shape.FromDriver[wrist]);
            bool settling=referenceFrame && (confidence[side]>.001f || frameConfidence[side]>.001f ||
                inspectMix>.001f || (side==0 && (supportClosing && activeArt!=null || watchingGesture && lastGestureBlend<.97f)));
            bool moved=false;
            for(int first=s+Digits;first<s+SideCount;first+=3)
            {
                // A contact weight of zero is not proof that this
                // digit has finished releasing. Keep only the outstanding
                // links rate limited, including the first fully free pose.
                int bit=1<<((first-s-Digits)/3);
                bool continueRelease=known && (before.Pending & bit)!=0;
                bool limit=known && (settling || continueRelease);
                float sourceTurn=0,visualTurn=0,sourceTravel=0,visualTravel=0;
                var sourceStep=Vector3.zero;
                var visualStep=Vector3.zero;
                for(int k=first;k<first+3;k++)
                {
                    var input=raw*driver[k].rotation*shape.FromDriver[k];
                    var drawn=local*q[k];
                    outputPose[k]=new MotionSample{Input=input,Draw=drawn};
                    if(!limit)continue;
                    var prev=previousPose[k];
                    var axis=shape.FingerAxis[k];
                    sourceStep+=input*axis-prev.Input*axis;
                    visualStep+=drawn*axis-prev.Draw*axis;
                    sourceTravel=Mathf.Max(sourceTravel,sourceStep.sqrMagnitude);
                    visualTravel=Mathf.Max(visualTravel,visualStep.sqrMagnitude);
                    sourceTurn=Mathf.Max(sourceTurn,Quaternion.Angle(input,prev.Input));
                    visualTurn=Mathf.Max(visualTurn,Quaternion.Angle(drawn,prev.Draw));
                }
                if(!limit)continue;
                var dt=HandStep;
                float part=1;
                bool free=continueRelease && confidence[side]<.22f;
                float rate=free?356f:164f+speed*184f;
                float travel=free?.36f:.110f+speed*.18f;
                if(drawing && settling)
                {
                    // A rising wrist already contributes the full native swing.
                    // A free cradle must not add that swing once more to the
                    // thumb in wrist space as a measured wall becomes ready.
                    var surface=targets[side];
                    if(first==Digits && activeArt==null && !surface.Column && !surface.Overhand &&
                       !surface.OffsetLoop && !surface.Paired && foreEnds.Contains(SelectedSurface(0)))
                    {
                        rate=210f;
                        travel=.125f;
                    }
                    else
                    {
                        rate=Mathf.Max(rate,330f+approach*390f);
                        travel=Mathf.Max(travel,.34f+approach*.45f);
                    }
                }
                if(visualTurn>.001f)part=Mathf.Min(part,(sourceTurn+dt*rate)/visualTurn);
                if(visualTravel>.00000001f)
                    part=Mathf.Min(part,(Mathf.Sqrt(sourceTravel)+dt*travel)/Mathf.Sqrt(visualTravel));
                if(part>=.99999f)continue;
                outputKey[side].Pending|=bit;
                for(int k=first;k<first+3;k++)
                {
                    var final=Quaternion.Slerp(previousPose[k].Draw,outputPose[k].Draw,part);
                    outputPose[k].Draw=final;
                    q[k]=q[wrist]*final;
                }
                moved=true;
            }
            if(moved)RebuildFingers(s);
            return moved;
        }
    }
}
