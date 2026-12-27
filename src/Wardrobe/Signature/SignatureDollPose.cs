using UnityEngine;

namespace Gfl2.Destroyer
{
    internal static partial class SignatureVisual
    {
        // Read authored slots before applying the active accessories.
        internal static bool DollSlot(string model,string slot,out Vector3 p)
        {
            p=Vector3.zero;
            var data=Find(model);
            if (data==null || !data.slots.TryGetValue(slot,out var v) || v==null || v.Length!=12) return false;
            p=Quaternion.Inverse(ViewerBasis(model))*new Vector3(v[3],v[7],v[11]);
            return p.sqrMagnitude<4f;
        }
    }

    internal sealed partial class OriginalRig
    {
        internal sealed class DollArmFrame
        {
            internal bool Pending,Pole,MovedPrimary,MovedCollar;
            internal CarryHistory Carry=CarryHistory.Empty;
            private CarryHistory startOfFrame;
            private int lastCarryFrame=-1;

            // A view can be released and prepared again inside one Unity
            // frame, including on a visibility or late camera transition.
            // Re-evaluate the current skeleton using the same prior pose.
            // Restoring the model must never advance the arm or spine twice.
            internal void BeginCarry(int frame)
            {
                if (lastCarryFrame==frame)
                    Carry=startOfFrame;
                else
                {
                    startOfFrame=Carry;
                    lastCarryFrame=frame;
                }
            }
            internal Quaternion A,B,End,Collar;
            internal Vector3 LastPole;
            internal Quaternion RightEnd;
            internal HandGuide Guide;
            internal Quaternion[] SavedLeft,SavedRight;
            internal Quaternion SupportRotation;
            internal Quaternion[] SupportFingers;
            internal bool HasSupportRotation,LeftSaved,Vertical,PistolPair;
            internal double StableSince=-1;
            internal Quaternion Candidate;
            internal float ReachAdjustment;
            internal bool ReachCalibrated;
            internal Quaternion Cup;
            internal Vector3 CupPosition;
            internal bool Relaxed;
        }

        internal sealed class HandGuide
        {
            internal Vector3 RightWrist;
            internal Quaternion Rotation;
            internal Quaternion[] Fingers;
            internal float Scale;
        }
        private bool measuredHands;
        private HandGuide handGuide;

        internal void SampleHands(DollArmFrame state,string defaultModel)
        {
            if (!Alive || motion==null || limbs==null || limbs.Length<2 || limbs[0]==null || limbs[1]==null) return;
            if (!measuredHands)
            {
                measuredHands=true;
                var clip=SignatureMotion.Load(motion);
                if (ReadDollHandGuide(clip,defaultModel,out var wrist,out var locals,out var s))
                {
                    var correction=Quaternion.Inverse(SignatureVisual.ViewerBasis(defaultModel));
                    var pivot=correction*wrist.MultiplyPoint3x4(Vector3.zero);
                    if (SignatureMotion.ValidDollWrist(wrist,correction) && limbs[1].AllHandFingers!=null)
                    {
                        var fingers=limbs[1].AllHandFingers;
                        handGuide=new HandGuide{RightWrist=pivot,Rotation=correction*wrist.rotation,Scale=s,
                            Fingers=System.Array.ConvertAll(fingers,i=>locals[i].rotation)};
                    }
                }
            }
            state.Guide=handGuide;
            if (handGuide!=null) state.SavedRight=new Quaternion[handGuide.Fingers.Length];
            if (limbs[0].AllHandFingers!=null)
            {
                state.SavedLeft=new Quaternion[limbs[0].AllHandFingers.Length];
                state.SupportFingers=new Quaternion[state.SavedLeft.Length];
            }
        }

        internal Vector3 WristOrigin(DollArmFrame state,Quaternion basis,Vector3 fallback,ref float scale)
        {
            if (state.Guide==null) return fallback;
            scale=modelScale*state.Guide.Scale;
            return proxy[limbs[1].End].position-basis*(state.Guide.RightWrist*scale);
        }

        internal Transform DollWrist => Alive && limbs!=null && limbs.Length>1 && limbs[1]!=null
            ? proxy[limbs[1].End] : null;

        internal bool DollContacts(out Vector3 a,out Transform native,out float weight,out float primary,
            out float scale,out bool action)
        {
            a=Vector3.zero;
            native=null;
            action=false;
            primary=weight=0;
            scale=1;
            if (!TryCosmeticPalm(out a) || limbs[0]==null || !proxy[limbs[0].End] || !proxy[limbs[0].A] || !proxy[limbs[0].B] ||
                !driver[limbs[0].End] || !driver[limbs[0].B] ||
                !proxy[limbs[1].A] || !proxy[limbs[1].B]) return false;
            native=ownerPlayer ? ownerPlayer.PlayerBones?.LeftPalm : ownerObserved ? ownerObserved.PlayerBones?.LeftPalm : null;
            if (!native) native=driver[limbs[0].End];
            ComputeGripWeights(out float left,out primary);
            scale=Mathf.Clamp(modelScale*1.174f,.78f,1.08f);
            // A one-handed emote can still have both native IK values at one.
            // Respect the native left-arm action before applying the proxy pose.
            ObjectInHandsAnimator animator=ownerPlayer ? ownerPlayer.HandsAnimator :
                ownerObserved ? ownerObserved.FirearmsAnimator : null;
            action=animator!=null && animator.IsInInteraction;
            weight=Mathf.Min(left,primary);
            return true;
        }

        internal float DollContactError(Vector3 contact)
        {
            if (!Alive || !proxy[limbs[0].End]) return -1;
            return Vector3.Distance(contact,proxy[limbs[0].End].TransformPoint(limbs[0].SourcePalm));
        }

        internal void PoseDollArm(DollArmFrame state,ref Vector3 contact,float weight,float mainWeight,
            Quaternion basis,bool compact,float availableTravel,Transform paired)
        {
            if (!Alive || state.Pending) return;
            state.BeginCarry(Time.frameCount);
            bool single=compact && paired;
            if (mainWeight<=.001f)
            {
                state.Carry.Time=-1;
                state.Carry.Return.Active=false;
                if (!single || weight<=.001f) { state.Carry.FreeTime=-1; return; }
            }
            var hand=limbs[0];
            Transform end=proxy[hand.End],drv=driver[hand.End];
            if (!end || !drv) return;
            state.A=proxy[hand.A].localRotation;
            state.B=proxy[hand.B].localRotation;
            state.End=end.localRotation;
            if (hand.Collar>=0) state.Collar=proxy[hand.Collar].localRotation;
            state.LastPole=hand.PrevPoleLocal;
            state.Pole=hand.HasPrevPole;
            state.Pending=true;
            GuardStandingTurn(state,paired,ref contact,ref basis,weight>=.999f && mainWeight>=.999f);
            var primary=limbs[1];
            state.MovedPrimary=false;
            if (paired)state.Carry.RightWrist=proxy[primary.End].localRotation;
            if (state.Guide!=null)
            {
                var wrist=proxy[primary.End];
                state.RightEnd=wrist.localRotation;
                // A gesture can release the supporting hand independently.
                wrist.rotation=Quaternion.Slerp(wrist.rotation,basis*state.Guide.Rotation,mainWeight);
                for (int i=0;i<state.SavedRight.Length;i++)
                {
                    var joint=proxy[primary.AllHandFingers[i]];
                    state.SavedRight[i]=joint.localRotation;
                    joint.localRotation=Quaternion.Slerp(joint.localRotation,state.Guide.Fingers[i],mainWeight);
                }
            }
            state.LeftSaved=false;
            state.Relaxed=false;
            if (paired && mainWeight>.001f && (single || weight<=.001f))
                CarrySingle(state,paired,basis,mainWeight,Time.unscaledTimeAsDouble);
            if (weight<=.001f)
            {
                state.StableSince=-1;
                if (!paired) state.Carry.Time=-1;
                state.Carry.PairTime=-1;
                if (paired && !single) KeepReturnPose(state,0f,Time.unscaledTimeAsDouble);
                state.Carry.FreeTime=-1;
                return;
            }
            state.Relaxed=compact;
            if (state.SavedLeft!=null)
            {
                for (int i=0;i<state.SavedLeft.Length;i++)
                    state.SavedLeft[i]=proxy[hand.AllHandFingers[i]].localRotation;
                state.LeftSaved=true;
            }
            if (compact)
            {
                if (hand.CupBone>=0)
                {
                    state.Cup=proxy[hand.CupBone].localRotation;
                    state.CupPosition=proxy[hand.CupBone].localPosition;
                }
                // The free arm needs the same clearance if the remote host
                // temporarily exposes only an anchor. It has no item contact.
                FreeArm(state,Time.unscaledTimeAsDouble,weight);
            }
            else
            {
                // Preserve the original hand shape through temporary releases.
                // A new costume or host allocates a new frame and samples again.
                var native=drv.rotation*source[hand.End].Correction;
                if (state.PistolPair && hand.GripFirst?.Length>=3)
                {
                    var first=hand.GripFirst;
                    var row=proxy[first[0]].position-proxy[first[first.Length-1]].position;
                    var fingers=proxy[first[1]].position-end.position;
                    if (Vector3.Cross(row,fingers).sqrMagnitude>1e-9f)
                    {
                        var wrap=basis*Quaternion.LookRotation(new Vector3(1f,.04f,-.22f),Vector3.up);
                        native=wrap*Quaternion.Inverse(Quaternion.LookRotation(fingers,row))*end.rotation;
                    }
                }
                else if (state.Vertical && hand.IndexFinger1>=0 && hand.PinkyFinger1>=0)
                {
                    var row=proxy[hand.IndexFinger1].position-proxy[hand.PinkyFinger1].position;
                    if (row.sqrMagnitude>.00001f)
                    {
                        // Swing the native palm to the selected visual's long
                        // axis. Preserve the twist from the animation.
                        native=Quaternion.FromToRotation(row,basis*Vector3.up)*end.rotation;
                    }
                }
                if (!state.HasSupportRotation)
                {
                    // Costume changes can present a bind pose for one frame.
                    // Capture only a short contiguous, settled contact.
                    var q=Quaternion.Inverse(basis)*native;
                    double now=Time.unscaledTimeAsDouble;
                    if (weight<.98f) state.StableSince=-1;
                    else if (state.StableSince<0 || Quaternion.Angle(state.Candidate,q)>6f)
                    {
                        state.Candidate=q;
                        state.StableSince=now;
                    }
                    else if (now-state.StableSince>=.12)
                    {
                        state.SupportRotation=q;
                        if (state.LeftSaved)
                            System.Array.Copy(state.SavedLeft,state.SupportFingers,state.SavedLeft.Length);
                        state.HasSupportRotation=true;
                    }
                }
                var rotation=state.HasSupportRotation ? basis*state.SupportRotation : native;
                if (state.HasSupportRotation && state.LeftSaved)
                    for(int i=0;i<state.SavedLeft.Length;i++)
                        proxy[hand.AllHandFingers[i]].localRotation=
                            Quaternion.Slerp(state.SavedLeft[i],state.SupportFingers[i],weight);
                if (state.PistolPair && state.LeftSaved && hand.GripFirst!=null)
                {
                    // Curl the four support fingers around the firing hand. The
                    // saved pose is restored after rendering and during releases.
                    var toHand=end.rotation*Quaternion.Inverse(rotation)*basis;
                    for (int i=0;i<hand.GripFirst.Length;i++)
                    {
                        var first=proxy[hand.GripFirst[i]];
                        var mid=proxy[hand.GripFingers[i]];
                        var tip=proxy[hand.GripLast[i]];
                        var a=Quaternion.FromToRotation(mid.position-first.position,toHand*new Vector3(.64f,-.07f,-.77f));
                        first.rotation=Quaternion.Slerp(Quaternion.identity,a,weight)*first.rotation;
                        var b=Quaternion.FromToRotation(tip.position-mid.position,toHand*new Vector3(-.38f,-.06f,-.92f));
                        mid.rotation=Quaternion.Slerp(Quaternion.identity,b,weight)*mid.rotation;
                    }
                }
                var palmOffset=Quaternion.Inverse(end.rotation)*end.TransformVector(hand.SourcePalm);
                var desired=contact-rotation*palmOffset;
                // A long model can place the nominal second contact outside
                // the arm's reach. Choose a reachable point on the same span
                // once, rather than stretching the skeleton or sliding each frame.
                if (paired)
                {
                    CarryPair(state,paired,basis,rotation,ref contact,Time.unscaledTimeAsDouble,weight,mainWeight);
                    return;
                }
                state.Carry.Time=-1;
                if (!state.Vertical && availableTravel>0)
                {
                    var axis=basis*Vector3.right;
                    if (!state.ReachCalibrated && weight>=.98f)
                    {
                        var a=proxy[hand.A].position;
                        var b=proxy[hand.B].position;
                        float radius=.947f*(Vector3.Distance(a,b)+Vector3.Distance(b,end.position));
                        var v=desired-a;
                        float along=Vector3.Dot(v,axis);
                        float maxAlong=Mathf.Sqrt(Mathf.Max(0,radius*radius-(v-axis*along).sqrMagnitude));
                        state.ReachAdjustment=Mathf.Clamp(along-maxAlong,0,availableTravel);
                        state.ReachCalibrated=state.HasSupportRotation;
                    }
                    contact-=axis*state.ReachAdjustment;
                    desired-=axis*state.ReachAdjustment;
                }
                SolveLimb(hand,desired-drv.TransformPoint(hand.GoalOffset),false,1f);
                end.rotation=rotation;
            }
            // The IK solution includes a shoulder adjustment and an elbow plane.
            // Fade the whole solved chain, so weight zero is exactly the native
            // animation even when the two pole directions differ.
            if (weight<1f)
            {
                if (hand.Collar>=0) BlendLocal(proxy[hand.Collar],state.Collar,weight);
                BlendLocal(proxy[hand.A],state.A,weight);
                BlendLocal(proxy[hand.B],state.B,weight);
                BlendLocal(end,state.End,weight);
            }
        }

        private static void BlendLocal(Transform bone,Quaternion from,float weight)
        {
            bone.localRotation=Quaternion.Slerp(from,bone.localRotation,weight);
        }

        internal void ResetDollArm(DollArmFrame state)
        {
            if (!state.Pending) return;
            state.Pending=false;
            if (!Alive) return;
            RestoreUpperBody(state);
            RestoreStandingTurn(state);
            var hand=limbs[0];
            if (hand.Collar>=0 && proxy[hand.Collar]) proxy[hand.Collar].localRotation=state.Collar;
            if (proxy[hand.A]) proxy[hand.A].localRotation=state.A;
            if (proxy[hand.B]) proxy[hand.B].localRotation=state.B;
            if (proxy[hand.End]) proxy[hand.End].localRotation=state.End;
            if (state.MovedCollar)
            {
                int collar=limbs[1].Collar;
                if (collar>=0 && proxy[collar]) proxy[collar].localRotation=state.Carry.OriginalCollar;
                state.MovedCollar=false;
            }
            if (state.MovedPrimary)
            {
                var limb=limbs[1];
                proxy[limb.A].localRotation=state.Carry.RightUpper;
                proxy[limb.B].localRotation=state.Carry.RightLower;
                proxy[limb.End].localRotation=state.Carry.RightWrist;
                state.MovedPrimary=false;
            }
            hand.PrevPoleLocal=state.LastPole;
            hand.HasPrevPole=state.Pole;
            if (state.Guide!=null)
            {
                var right=limbs[1];
                proxy[right.End].localRotation=state.RightEnd;
                for(int i=0;i<state.SavedRight.Length;i++)
                    proxy[right.AllHandFingers[i]].localRotation=state.SavedRight[i];
            }
            if (state.LeftSaved)
            {
                for(int i=0;i<state.SavedLeft.Length;i++) proxy[hand.AllHandFingers[i]].localRotation=state.SavedLeft[i];
            }
            if (state.Relaxed)
            {
                if (hand.CupBone>=0)
                {
                    proxy[hand.CupBone].localRotation=state.Cup;
                    proxy[hand.CupBone].localPosition=state.CupPosition;
                }
            }
        }
    }

    internal sealed partial class CommanderView
    {
        private OriginalRig.DollArmFrame armFrame;
        private Vector3 dominant,support,target;
        private float blend,primaryWeight;
        private bool framePose;
        internal float DollSupportWeight => blend;
        internal float DollSupportResidual {get;private set;}

        private bool compact,nativeCompact,useAuthoredWrist;
        internal void ConfigureDollPose(string model,string defaultModel,bool escort=false)
        {
            if (FirstPerson || costume==null || Type<1 || Type>7) return;
            if (Type==7)
            {
                if (SignatureVisual.DollSlot(model,"Grip",out var handle))
                    dominant=new Vector3(0,handle.y,handle.z);
                return;
            }
            bool grip=SignatureVisual.DollSlot(model,"Grip",out var mount);
            bool trim=SignatureVisual.DollSlot(model,"Stool",out var outer);
            bool top=SignatureVisual.DollSlot(model,"Sight",out var sight);
            if (!top && !grip) return;
            armFrame=new OriginalRig.DollArmFrame();
            nativeCompact=Type==1 && CommanderCategory.Resolve(item)==1;
            // Escort pistols on long hosts use the support point beside the
            // primary hand. Native pistol animations and portraits stay unchanged.
            compact=Type==1 && !nativeCompact && !escort;
            // Keep both authored EFT hand animations for a matching compact host.
            // The cosmetic follows the palm, with no second pose solve.
            // A PMC can wear any actor. Never import that actor's unrelated weapon pose.
            if (!nativeCompact && !portraitCommander && !string.IsNullOrEmpty(defaultModel))
                costume.SampleHands(armFrame,defaultModel);
            useAuthoredWrist=model==defaultModel && !portraitCommander;
            armFrame.PistolPair=Type==1 && !nativeCompact && !compact;
            float h=top ? Mathf.Clamp(sight.y-.105f,-.09f,-.035f) : -.07f;
            if (Type==1)
            {
                dominant=grip && mount.x<.04f ? mount : new Vector3(-.023f,-.036f,0);
                dominant.y=Mathf.Clamp(dominant.y,-.05f,-.027f);
                support=dominant+new Vector3(.026f,-.011f,.029f);
            }
            else
            {
                dominant=grip && mount.x<-.025f ? mount : new Vector3(-.071f,h,0);
                float x=grip && mount.x>.065f ? mount.x : trim ? outer.x*.64f : .19f;
                float y=grip && mount.x>.065f ? mount.y : trim ? outer.y : -.025f;
                support=new Vector3(Mathf.Clamp(x,.105f,.31f),Mathf.Clamp(y-.008f,-.065f,.01f),0);
            }
        }

        private void FitDollContact(SignatureVisualLease lease)
        {
            if (armFrame==null || !lease) return;
            if (!nativeCompact && ArtSurfaces.TryGetValue(bookModel,out var surface) &&
                lease.Meshes.ContainsKey(surface.Digest))
            {
                // Wrist guides are measured on the default model only. Swapped
                // receivers must use the contact of the mesh actually in hand.
                dominant=surface.Primary;
                if (armFrame.Guide!=null && !useAuthoredWrist) armFrame.Guide=null;
                support=Type==1 ? dominant+new Vector3(.018f,-.009f,.022f) : surface.Support;
            }
            if (Type==1 || lease.HandShapes.Count==0) return;
            // The socket is the attachment's origin, often above the hand.
            // Use the actual currently displayed mesh, excluding FX shells.
            var toFrame=Matrix4x4.Rotate(Quaternion.Inverse(authorFrame))*lease.transform.worldToLocalMatrix;
            Bounds body=default;
            bool found=false;
            foreach(var filter in lease.HandShapes)
            {
                if (!filter || !filter.sharedMesh || !filter.gameObject.activeInHierarchy) continue;
                var transform=toFrame*filter.transform.localToWorldMatrix;
                var mesh=filter.sharedMesh.bounds;
                var box=new Bounds(transform.MultiplyPoint3x4(mesh.center),ExtentsIn(transform,mesh.size));
                if (!found) {body=box;found=true;} else body.Encapsulate(box);
            }
            var size=body.size;
            if (!found || size.y<.038f || size.y>.19f || size.y<size.x*.9f || size.y<size.z ||
                (body.center-support).sqrMagnitude>.015f || body.center.x<.04f) return;
            support=body.center;
            armFrame.Vertical=true;
        }

        private readonly SignatureContactState contacts=new SignatureContactState();
        private Transform poseReference;
        private Vector3 referenceOffset;
        private Quaternion referenceRotation;
        private bool FollowDollPose()
        {
            if (!framePose || !poseReference) return false;
            // Accessories, reflection cameras and skipped LOD frames reuse the
            // same pose, including its wrist offset. No extra state update.
            var rotation=poseReference.rotation;
            Root.transform.SetPositionAndRotation(poseReference.position+rotation*referenceOffset,
                rotation*referenceRotation);
            return true;
        }

        private bool SampleDollPose()
        {
            if (armFrame==null || !costume.DollContacts(out var palm,out var native,out var weight,
                out var mainWeight,out var scale,out var action)) return false;
            var prop=Root.transform;
            var placement=PlacementSpace;
            var orientation=placement.rotation*localRotation;
            var basis=orientation*authorFrame;
            // Use the same space for fitting, contact history and playback.
            // A remote hierarchy may expose only the animation node. In that
            // case use its authored axes instead of a transient controller pose.
            Transform frame=placement;
            motionFrame=displayBody ? displayBody : costume.AnimatedItem;
            if (motionFrame && !motionFrame.gameObject.activeInHierarchy) motionFrame=null;
            if (!nativeCompact && !displayBody && motionFrame)
            {
                frame=motionFrame;
                basis=Quaternion.LookRotation(-frame.right,frame.forward);
                orientation=basis*Quaternion.Inverse(authorFrame);
            }
            var attached=costume.WristOrigin(armFrame,basis,palm-basis*(dominant*scale),ref scale);
            var fallback=placement.TransformPoint(localPosition)-orientation*(art.center*scale);
            contacts.Update(Time.frameCount,Time.unscaledTimeAsDouble,mainWeight,weight,
                frame.InverseTransformPoint(attached),frame.InverseTransformPoint(fallback),
                action,frame.InverseTransformPoint(native.position),Quaternion.Inverse(frame.rotation)*native.rotation,compact);
            primaryWeight=contacts.Primary;
            blend=nativeCompact ? 0f : compact && motionFrame ? contacts.FreeArmWeight : contacts.Secondary;
            var origin=frame.TransformPoint(contacts.Offset);
            prop.localScale=Vector3.one*scale;
            prop.SetPositionAndRotation(origin,orientation);
            target=origin+basis*(support*scale);
            DollSupportResidual=-1;
            return true;
        }

        private void ApplyDollPose()
        {
            if (armFrame==null || framePose || nativeCompact) return;
            float travel=Mathf.Min(.18f,Mathf.Max(0,support.x-dominant.x)*.68f*Root.transform.localScale.x);
            costume.PoseDollArm(armFrame,ref target,blend,primaryWeight,Root.transform.rotation*authorFrame,compact,travel,motionFrame ? Root.transform : null);
            if (motionFrame)
                costume.GuardUpperBody(armFrame,Root.transform,ref target,Time.frameCount,Time.unscaledTimeAsDouble,
                                       primaryWeight>=.999f && blend>=.999f);
            if (!compact && blend>.001f) DollSupportResidual=costume.DollContactError(target);
        }

        private void RestoreDollPose()
        {
            if (!framePose && armFrame!=null) costume.ResetDollArm(armFrame);
        }

        internal void PrepareDollArm()
        {
            if (framePose || !fitted || !Root || !anchor || !SampleDollPose()) return;
            ApplyDollPose();
            poseReference=primaryWeight>.001f ? costume.DollWrist :
                motionFrame && !nativeCompact ? motionFrame : anchor;
            var inverse=Quaternion.Inverse(poseReference.rotation);
            referenceOffset=inverse*(Root.transform.position-poseReference.position);
            referenceRotation=inverse*Root.transform.rotation;
            framePose=true;
        }

        internal void ReleaseDollArm()
        {
            framePose=false;
            poseReference=null;
            RestoreDollPose();
        }
    }
}
