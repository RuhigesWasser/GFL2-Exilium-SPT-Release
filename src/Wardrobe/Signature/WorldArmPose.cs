using UnityEngine;

namespace Gfl2.Destroyer
{
    internal sealed partial class OriginalRig
    {
        // The observed-player hierarchy may not expose the same renderers as a
        // local avatar. Resolve the replicated animation node first.
        internal Transform AnimatedItem
        {
            get
            {
                if (ownerObserved)
                {
                    var links = ownerObserved.BundleAnimationBones?._handsHierarchy;
                    var motion = links != null ? links.GetTransformOutOfRangeSafe(ECharacterWeaponBones.weapon) : null;
                    if (motion) return motion;
                    return ownerObserved.PlayerBones?.Weapon_Root_Anim;
                }
                return ownerPlayer ? ownerPlayer.PlayerBones?.Weapon_Root_Anim : null;
            }
        }

        internal struct BendMemory
        {
            internal Vector3 Elbow, Wrist;
            internal Quaternion Upper, Lower, PalmRotation;
        }

        // Stable coordinates for an individual costume. A camera or actor turn
        // moves the whole solution and does not consume the angular budget.
        internal struct CarryHistory
        {
            internal static CarryHistory Empty => new CarryHistory {
                Time=-1, BasisTime=-1, FreeTime=-1, PairTime=-1
            };
            internal double Time;
            internal Quaternion Frame, BodyOffset;
            internal UpperBodyHistory Body;
            internal TurnHistory Turn;
            internal double BasisTime;
            internal Vector3 Main;
            internal BendMemory Left, Right;
            internal double FreeTime, PairTime;
            internal ArmReturn Return;
            internal Quaternion Collar;
            internal Quaternion RightUpper, RightLower, RightWrist;
            internal Quaternion OriginalCollar, PrimaryCollar;
        }

        internal struct TurnHistory
        {
            internal int Frame;
            internal double At;
            internal Quaternion Heading, Chest, Item, Shift, Restore;
            internal Vector3 Eye, Position;
            internal bool Applied, Tracking;
        }

        private static float HeadingStep(Quaternion from, Quaternion to)
        {
            var delta=to*Quaternion.Inverse(from);
            return 2f*Mathf.Rad2Deg*Mathf.Atan2(delta.w<0f ? -delta.y : delta.y,Mathf.Abs(delta.w));
        }

        // A turn-in-place can first advance the actor root with the old
        // chest and weapon tracks, then counter-rotate them a tick later.
        // Only reject a common yaw impulse that contradicts the actual gaze.
        // Guard the visual spine before solving either hand, leaving the
        // pivoting feet and the host's controller and aim untouched.
        private void GuardStandingTurn(DollArmFrame state, Transform model, ref Vector3 target,
                                       ref Quaternion basis, bool held)
        {
            ref var h=ref state.Carry.Turn;
            if (!held || !model || portrait || hasChestGearAnchor || chestIndex<0 || spine2Index<0 ||
                (!ownerPlayer && !ownerObserved) || (ownerPlayer && ownerPlayer.IsYourPlayer))
            {
                h.Tracking=false;
                return;
            }
            var chest=proxy[chestIndex];
            var spine=proxy[spine2Index];
            var pivot=spine?spine.parent:null;
            if (!pivot || !chest || pivot.parent!=proxy[sourceRoot] || chest.parent!=spine ||
                !proxy[limbs[0].A].IsChildOf(chest) || !proxy[limbs[1].A].IsChildOf(chest))
            {
                h.Tracking=false;
                return;
            }
            var eye=ownerPlayer ? ownerPlayer.LookDirection : ownerObserved.LookDirection;
            eye.y=0;
            var pos=ownerPlayer ? ownerPlayer.Position : ownerObserved.Position;
            var heading=Holder.rotation;
            var time=Time.unscaledTimeAsDouble;
            float dt=(float)(time-h.At);
            var rawItem=basis;
            float correct=0f;
            if (h.Tracking && Time.frameCount==h.Frame+1 && dt>0f && dt<.14f &&
                eye.sqrMagnitude>.20f && (pos-h.Position).sqrMagnitude<.16f*dt*dt)
            {
                float look=Vector3.SignedAngle(h.Eye,eye,Vector3.up);
                float body=HeadingStep(h.Chest,chest.rotation);
                float root=HeadingStep(h.Heading,heading);
                float item=HeadingStep(h.Item,rawItem);
                float excess=Mathf.DeltaAngle(look,body);
                // The pelvis can outrun the upper track on a long frame.
                // For a large turn require at least half the yaw to pass
                // through the chest, in the same direction as the root.
                float tolerance=Mathf.Max(14f,.50f*Mathf.Abs(root));
                if (Mathf.Abs(look)<7f && Mathf.Abs(excess)>10f && Mathf.Abs(excess)<70f &&
                    Mathf.Abs(root)>13f && root*body>0f && Mathf.Abs(root-body)<tolerance &&
                    Mathf.Abs(item-body)<8f)
                    correct=-excess;
                else if (h.Shift.w<.99999f && Mathf.Abs(excess)<70f)
                {
                    float release=Mathf.Clamp(440f*dt,5f,18f);
                    correct=Mathf.Clamp(excess,-release,release)-excess;
                }
            }
            h.Shift=Quaternion.identity;
            if (Mathf.Abs(correct)>.05f)
            {
                var shift=h.Shift=Quaternion.AngleAxis(correct,Vector3.up);
                var center=pivot.position;
                h.Restore=pivot.localRotation;
                h.Applied=true;
                pivot.rotation=shift*pivot.rotation;
                model.SetPositionAndRotation(center+shift*(model.position-center),shift*model.rotation);
                target=center+shift*(target-center);
                basis=shift*basis;
                UpdateOrnaments();
            }
            h.Tracking=eye.sqrMagnitude>.20f;
            h.Eye=eye; h.Position=pos; h.Heading=heading;
            h.Item=rawItem; h.Chest=chest.rotation;
            h.At=time; h.Frame=Time.frameCount;
        }

        private void RestoreStandingTurn(DollArmFrame state)
        {
            ref var h=ref state.Carry.Turn;
            if (!h.Applied) return;
            h.Applied=false;
            var spine=proxy[spine2Index];
            if (spine && spine.parent) spine.parent.localRotation=h.Restore;
            UpdateOrnaments();
        }

        internal struct UpperBodyHistory
        {
            internal Quaternion Pelvis, First, Second, Chest, Relative;
            internal Quaternion RestoreFirst, RestoreSecond, RestoreChest;
            internal double At;
            internal int Frame;
            internal bool Tracking, Recovering, Applied;
        }

        // The input animation can switch the whole upper spine by 40-70
        // degrees for one or two ticks, then undo it. Only reject impulses
        // during locomotion when the pelvis did not make the same turn.
        // The native skeleton is read-only. The proxy and cosmetic move
        // together and the original locals are restored after the view.
        internal void GuardUpperBody(DollArmFrame state, Transform model, ref Vector3 target,
                                     int frame, double time, bool held)
        {
            ref var h=ref state.Carry.Body;
            if (!state.Pending || !state.MovedPrimary || !held || chestIndex<0 || spine2Index<0 ||
                hasChestGearAnchor || !proxy[sourceRoot] || !proxy[chestIndex] || !proxy[spine2Index])
            {
                h.Tracking=false;
                return;
            }

            var root=proxy[sourceRoot];
            var chest=proxy[chestIndex];
            var second=proxy[spine2Index];
            var first=second.parent;
            if (!first || first==root || first.parent!=root || chest.parent!=second)
            {
                h.Tracking=false;
                return;
            }
            var pelvis=root.localRotation;
            var relative=Quaternion.Inverse(root.rotation)*chest.rotation;
            var dt=(float)(time-h.At);
            bool continuous=h.Tracking && frame==h.Frame+1 && dt>0f && dt<=.065f;
            bool adjust=false;
            float t=1f;
            if (continuous)
            {
                var angular=Quaternion.Angle(h.Relative,relative);
                var step=Mathf.Min(15f,410f*dt);
                if (h.Recovering && angular>step)
                {
                    adjust=true;
                    t=step/angular;
                }
                else if (!h.Recovering && (sprintBlend>.25f || smoothedHorizSpeed>.8f) &&
                         angular>Mathf.Max(32f,900f*dt) && Quaternion.Angle(h.Pelvis,pelvis)<12f)
                {
                    adjust=true;
                    t=0f;
                }
            }
            if (adjust && proxy[limbs[0].A].IsChildOf(chest) && proxy[limbs[1].A].IsChildOf(chest))
            {
                var origin=chest.position;
                var old=chest.rotation;
                h.RestoreFirst=first.localRotation;
                h.RestoreSecond=second.localRotation;
                h.RestoreChest=chest.localRotation;
                h.Applied=true;
                first.localRotation=Quaternion.Slerp(h.First,h.RestoreFirst,t);
                second.localRotation=Quaternion.Slerp(h.Second,h.RestoreSecond,t);
                chest.localRotation=Quaternion.Slerp(h.Chest,h.RestoreChest,t);
                var shift=chest.rotation*Quaternion.Inverse(old);
                var center=chest.position;
                model.SetPositionAndRotation(center+shift*(model.position-origin),shift*model.rotation);
                target=center+shift*(target-origin);
                relative=Quaternion.Inverse(root.rotation)*chest.rotation;
            }
            h.First=first.localRotation;
            h.Second=second.localRotation;
            h.Chest=chest.localRotation;
            h.Relative=relative;
            h.Pelvis=pelvis;
            h.At=time;
            h.Frame=frame;
            h.Recovering=h.Applied;
            h.Tracking=true;
        }

        private void RestoreUpperBody(DollArmFrame state)
        {
            ref var h=ref state.Carry.Body;
            if (!h.Applied) return;
            h.Applied=false;
            var second=proxy[spine2Index];
            if (second && second.parent) second.parent.localRotation=h.RestoreFirst;
            if (second) second.localRotation=h.RestoreSecond;
            if (proxy[chestIndex]) proxy[chestIndex].localRotation=h.RestoreChest;
        }

        private struct ArmArc
        {
            public Transform Upper, Lower, Hand;
            public Vector3 Shoulder, Palm, Rest, Current;
            public float U, V, Reach, Sign;
            public Vector3 Elbow, Wrist;
            public Quaternion Rotation;

            public ArmArc(Transform[] joints, Limb chain, Quaternion toLocal, Vector3 center)
            {
                Upper = joints[chain.A];
                Lower = joints[chain.B];
                Hand = joints[chain.End];
                Sign = chain.SideSign;
                var shoulderPosition=Upper.position;
                var elbowPosition=Lower.position;
                Shoulder = toLocal * (shoulderPosition - center);
                Current = toLocal * (elbowPosition - shoulderPosition);
                U = Current.magnitude;
                Hand.GetPositionAndRotation(out var handPosition, out var handRotation);
                V = Vector3.Distance(elbowPosition, handPosition);
                Reach = U + V;
                Palm = Quaternion.Inverse(handRotation) * Hand.TransformVector(chain.SourcePalm);
                Rest = chain.RestSourcePalm.normalized;
                Elbow = Wrist = Vector3.zero;
                Rotation = Quaternion.identity;
            }

            public bool Valid => U > .001f && V > .001f && Reach > .02f && Reach < 5f;

            // Keep an elbow bend at both limits. These are fractions of
            // a measured arm, not a fixed length in scene units.
            public float Minimum => .41f * Reach;
            public float Maximum => .967f * Reach;

            public Vector3 Project(Vector3 wrist)
            {
                var span = wrist - Shoulder;
                float length = span.magnitude;
                if (length < 1e-5f) return Shoulder + Vector3.forward * (.45f * Reach);
                return Shoulder + span * (Mathf.Clamp(length, Minimum, Maximum) / length);
            }

            // Find a point on the two-bone circle. Track the bend separately
            // from the base avatar solver, whose pole is restored every frame.
            public void Solve(Vector3 wrist, ref BendMemory previous, bool fresh, float dt)
            {
                var line = wrist - Shoulder;
                float radius = line.magnitude;
                Vector3 axis = radius > 1e-5f ? line / radius : Vector3.forward;
                float dist = Mathf.Clamp(radius, Mathf.Abs(U - V) + .0001f, Reach * .987f);
                float along = (U * U - V * V + dist * dist) / (2f * dist);
                float height = Mathf.Sqrt(Mathf.Max(0f, U * U - along * along));
                Vector3 preferred = Vector3.ProjectOnPlane(new Vector3(Sign,-1.1f,-.36f), axis);
                if (preferred.sqrMagnitude < .04f) preferred = Vector3.ProjectOnPlane(Vector3.back, axis);
                preferred.Normalize();
                var pole = Vector3.ProjectOnPlane(Current, axis);
                float confidence = Mathf.InverseLerp(.025f,.23f,pole.magnitude / Reach);
                pole.Normalize();
                float keep = Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(-.06f,.68f,Vector3.Dot(preferred,pole))) * confidence;
                pole = Vector3.Lerp(preferred,pole,keep).normalized;
                if (!fresh)
                {
                    Vector3 last = Vector3.ProjectOnPlane(previous.Elbow, axis);
                    if (last.sqrMagnitude > .0001f)
                    {
                        float limit = Mathf.Min(.34f, 8f * dt);
                        // Both vectors already lie in the hinge plane.
                        // Keep the exact target on small turns: a generic
                        // direction interpolation can snap to the previous
                        // pole when the two are nearly parallel.
                        var prior=last.normalized;
                        if (Vector3.Dot(prior,pole)<Mathf.Cos(limit))
                        {
                            float turn=Vector3.Dot(Vector3.Cross(prior,pole),axis)<0f ? -limit : limit;
                            pole=Quaternion.AngleAxis(turn*Mathf.Rad2Deg,axis)*prior;
                        }
                    }
                }
                if (pole.sqrMagnitude < .9f) pole = preferred;
                Elbow = Shoulder + axis * along + pole * height;
                Wrist = Shoulder + axis * dist;
            }

            // Anatomical limit based on the rest knuckles, without relying on
            // a particular joint roll or numbering in the source skeleton.
            public bool LimitWrist()
            {
                Vector3 forward = Rotation * Rest;
                Vector3 arm = (Wrist - Elbow) / V;
                if (Rest.sqrMagnitude < .9f || Vector3.Dot(arm,forward) >= .225f) return false;
                Vector3 limit = Vector3.RotateTowards(arm,forward,1.32f,0f);
                Rotation = Quaternion.FromToRotation(forward,limit) * Rotation;
                return true;
            }

            // Remove only excess twist around this segment. Interpolating the
            // entire bone rotation here would move the child off the solution.
            private static Quaternion BoundTwist(Quaternion current, Quaternion previous, Vector3 axis,float dt)
            {
                Quaternion delta = previous * Quaternion.Inverse(current);
                float w = delta.w;
                float sin = delta.x * axis.x + delta.y * axis.y + delta.z * axis.z;
                if (w < 0) { w = -w; sin = -sin; }
                float angle = 2f * Mathf.Rad2Deg * Mathf.Atan2(sin,w);
                float step = 510f * dt;
                if (Mathf.Abs(angle) <= step) return current;
                return Quaternion.AngleAxis(angle - Mathf.Sign(angle)*step,axis) * current;
            }

            // Preserve sub-degree swings at near-parallel endpoints. A
            // direction threshold here would convert small rotations into
            // a discrete on/off step on repeated evaluations of the same pose.
            private static Quaternion SegmentTurn(Vector3 from, Vector3 to)
            {
                var a=from.normalized;
                var b=to.normalized;
                float dot=Vector3.Dot(a,b);
                if (dot<.999f) return Quaternion.FromToRotation(from,to);
                var cross=Vector3.Cross(a,b);
                return new Quaternion(cross.x,cross.y,cross.z,1f+dot).normalized;
            }

            public void Apply(Quaternion chest, ref BendMemory memory, bool fresh, float dt)
            {
                Vector3 a = (Elbow - Shoulder) / U;
                Vector3 b = (Wrist - Elbow) / V;
                // Consume both poses before writing either parent. A later pass
                // always reads new poses after all transforms have changed.
                Lower.GetPositionAndRotation(out var oldMid,out var lowerRotation);
                Upper.GetPositionAndRotation(out var oldRoot,out var upperRotation);
                Vector3 oldUpper = oldMid - oldRoot;
                Vector3 oldLower = Hand.position - oldMid;
                var inv = Quaternion.Inverse(chest);
                var upperSwing = SegmentTurn(inv*oldUpper,a);
                Quaternion upper = upperSwing*(inv * upperRotation);
                Quaternion lower = SegmentTurn(upperSwing*(inv*oldLower), b)*upperSwing*(inv*lowerRotation);
                if (!fresh)
                {
                    upper=BoundTwist(upper,memory.Upper,a,dt);
                    lower=BoundTwist(lower,memory.Lower,b,dt);
                }
                Upper.rotation = chest * upper;
                Lower.rotation = chest * lower;
                Hand.rotation = chest * Rotation;
                memory.Upper=upper;
                memory.Lower=lower;
                memory.PalmRotation=Rotation;
                memory.Elbow=Elbow-Shoulder;
                memory.Wrist=Wrist;
            }
        }

        private static Vector3 FeasibleMain(ref ArmArc right, ref ArmArc left, Vector3 p, Vector3 separation,
            Vector3 previous, bool fresh, float dt)
        {
            // Fast path for a naturally reachable pose. Both constraints use
            // measured segment lengths. Never extend either bone to close a gap.
            float front = Mathf.Max(right.Reach * .36f, left.Reach * .29f - separation.z);
            for (int i = 0; i < 3; i++)
            {
                Vector3 was = p;
                p.z = Mathf.Max(p.z, front);
                p = right.Project(p);
                p = left.Project(p + separation) - separation;
                if ((was-p).sqrMagnitude < 1e-10f) break;
            }
            // Alternating projections alone can recollapse the first elbow as
            // the opposite arm reaches its outer limit. Solve the intersection
            // of two spherical shells. At each axial position both shells
            // constrain the squared radius of the same point.
            Vector3 v = p - right.Shoulder;
            float r0 = right.Minimum, r1 = right.Maximum;
            float r2 = v.sqrMagnitude;
            if (r2 >= r0*r0 - 1e-7f && r2 <= r1*r1 + 1e-7f) return p;
            float l0 = left.Minimum, l1 = left.Maximum;
            Vector3 between = left.Shoulder - separation - right.Shoulder;
            float length = between.magnitude;
            if (length < 1e-5f) return right.Project(p);
            Vector3 axis = between/length;
            float low = Mathf.Max(Mathf.Max(-r1,length-l1),
                (length*length + r0*r0 - l1*l1)/(2f*length));
            float high = Mathf.Min(Mathf.Min(r1,length+l1),
                (length*length + r1*r1 - l0*l0)/(2f*length));
            // If no common solution exists, prefer the primary hand and let
            // the analytic arm solver stop at the other arm's physical limit.
            if (low > high) return right.Project(p);
            float axial = Vector3.Dot(v,axis);
            float x = Mathf.Clamp(axial,low,high);
            float y = x-length;
            float minRad = Mathf.Max(0f,Mathf.Max(r0*r0-x*x,l0*l0-y*y));
            float maxRad = Mathf.Max(minRad,Mathf.Min(r1*r1-x*x,l1*l1-y*y));
            Vector3 radial = v-axis*axial;
            float radius = Mathf.Sqrt(Mathf.Clamp(radial.sqrMagnitude,minRad,maxRad));
            if (radial.sqrMagnitude<1e-8f) radial = Vector3.ProjectOnPlane(Vector3.forward,axis);
            if (radial.sqrMagnitude<1e-8f) radial = Vector3.ProjectOnPlane(Vector3.down,axis);
            radial.Normalize();
            // Near the common axis a tiny change in input can select the
            // opposite side of the same circle. Preserve the previous side
            // within the new feasible radius, including on the inner limit.
            if (!fresh)
            {
                var prior=Vector3.ProjectOnPlane(previous-right.Shoulder,axis);
                if (prior.sqrMagnitude>.0001f)
                {
                    prior.Normalize();
                    float angle=Vector3.SignedAngle(prior,radial,axis);
                    float step=Mathf.Min(16f,420f*dt);
                    radial=Quaternion.AngleAxis(Mathf.Clamp(angle,-step,step),axis)*prior;
                }
            }
            return right.Shoulder + axis*x + radial*radius;
        }

        // Near a tangency, millimetres of shoulder motion can change the radius
        // of the common solution circle by centimetres. Use the remaining
        // safe flexion margin for a short step, on the same contact pair.
        // Never cross the inner sphere or extend an arm to slow the gesture.
        private static float UsableTravel(Vector3 offset, Vector3 direction, float reach, float travel)
        {
            float t=Vector3.Dot(offset,direction);
            float side=Mathf.Max(0f,offset.sqrMagnitude-t*t);
            float outer=.981f*reach, inner=.37f*reach;
            float max=-t+Mathf.Sqrt(Mathf.Max(0f,outer*outer-side));
            if (t<0 && side<inner*inner)
                max=Mathf.Min(max,-t-Mathf.Sqrt(inner*inner-side));
            return Mathf.Max(0f,Mathf.Min(max,travel));
        }

        private static Vector3 StepWithinReach(ref ArmArc right, ref ArmArc left, Vector3 goal,
                                                Vector3 separation, Vector3 previous, float dt)
        {
            var back=previous-goal;
            float step=Mathf.Min(.048f,2.4f*dt);
            if (back.sqrMagnitude<=step*step) return goal;
            float length=back.magnitude;
            var direction=back/length;
            float travel=UsableTravel(goal-right.Shoulder,direction,right.Reach,length-step);
            travel=UsableTravel(goal+separation-left.Shoulder,direction,left.Reach,travel);
            return goal+direction*travel;
        }

        // Parked or throttled views can expose a previous frame's torso axes with
        // this tick's chest transform. Recover from the last coherent frame
        // in chest space; do not carry any world-space orientation forward.
        private Quaternion CarryBasis(ref CarryHistory history, double time)
        {
            var basis=Quaternion.LookRotation(liveTorsoForward,liveTorsoUp);
            if (history.Turn.Applied) basis=history.Turn.Shift*basis;
            if (chestIndex<0 || neckIndex<0 || !proxy[chestIndex] || !proxy[neckIndex]) return basis;
            Vector3 spine=proxy[neckIndex].position-proxy[sourceRoot].position;
            float length=spine.magnitude;
            if (length<.001f) return basis;
            var up=spine/length;
            var chestRotation=proxy[chestIndex].rotation;
            var offset=Quaternion.Inverse(chestRotation)*basis;
            double elapsed=time-history.BasisTime;
            bool continuous=history.BasisTime>=0 && elapsed>=0 && elapsed<=.30;
            if (Vector3.Dot(up,history.Turn.Applied?history.Turn.Shift*liveTorsoUp:liveTorsoUp)<.999f)
            {
                if (continuous) return chestRotation*history.BodyOffset;
                basis=Quaternion.FromToRotation(basis*Vector3.up,up)*basis;
                offset=Quaternion.Inverse(chestRotation)*basis;
            }
            // Only bound motion *relative* to the actual chest bone. Twists
            // from the animation and a turn of the whole character pass through.
            if (continuous)
            {
                offset=Quaternion.RotateTowards(history.BodyOffset,offset,Mathf.Min(4f,150f*(float)elapsed));
                basis=chestRotation*offset;
            }
            history.BodyOffset=offset;
            history.BasisTime=time;
            return basis;
        }

        private static Quaternion SupportedFrame(Quaternion q)
        {
            Vector3 x=q*Vector3.right;
            Vector3 y=q*Vector3.up;
            // Stay in the forward working area, including across an invalid
            // backwards sample at the run/idle boundary. Preserve valid roll.
            if(x.z >= .22f && x.x <= .20f && y.y >= .602f && x.y >= -.56f && x.y <= .62f) return q;
            x.z=Mathf.Max(.22f,x.z);
            x.x=Mathf.Min(.20f,x.x);
            x.Normalize();
            float slope=Mathf.Clamp(x.y,-.56f,.62f);
            x=new Vector3(x.x,0f,x.z).normalized*Mathf.Sqrt(1f-slope*slope)+Vector3.up*slope;
            var z=Vector3.Cross(x,Vector3.up).normalized;
            Vector3 vertical=Vector3.Cross(z,x);
            float roll=Mathf.Atan2(Vector3.Dot(y,z),Mathf.Max(.10f,Vector3.Dot(y,vertical)))*Mathf.Rad2Deg;
            return Quaternion.AngleAxis(Mathf.Clamp(roll,-53f,53f),x)*Quaternion.LookRotation(z,vertical);
        }

        // The native solve can protract the dominant shoulder by the entire
        // clavicle arc on alternating samples. That would move the origin of
        // both arms, even with stationary hands in the torso frame. Limit
        // only its excess rotation and keep the original contact in world
        // coordinates for reattaching the cosmetic after the solve.
        private Vector3 PrimaryOrigin(DollArmFrame state, bool fresh, float dt, float weight,
                                      out Quaternion wrist, out Vector3 contact)
        {
            ref var h=ref state.Carry;
            var arm=limbs[1];
            var hand=proxy[arm.End];
            wrist=hand.rotation;
            contact=hand.TransformPoint(arm.SourcePalm);
            var collar=arm.Collar>=0 ? proxy[arm.Collar] : null;
            if (collar)
            {
                var raw=collar.localRotation;
                if (!fresh)
                {
                    var limited=Quaternion.RotateTowards(h.PrimaryCollar,raw,Mathf.Min(12f,310f*dt));
                    if (Mathf.Abs(Quaternion.Dot(limited,raw))<.999999f)
                    {
                        h.OriginalCollar=raw;
                        state.MovedCollar=true;
                        collar.localRotation=weight<1f ? Quaternion.Slerp(raw,limited,weight) : limited;
                    }
                }
                h.PrimaryCollar=collar.localRotation;
            }
            return proxy[arm.A].position;
        }

        // A one-handed display has no secondary contact. Keep the existing
        // asymmetric hand gesture, and use the same bend and twist continuity
        // for the free arm without ever attracting it to the display.
        private void CarrySingle(DollArmFrame state, Transform model, Quaternion basis,
            float primaryWeight, double time)
        {
            ref var h=ref state.Carry;
            var chest=CarryBasis(ref h,time);
            var local=Quaternion.Inverse(chest);
            float elapsed=(float)(time-h.Time);
            bool fresh=h.Time<0 || elapsed<0 || elapsed>.30f;
            float dt=Mathf.Clamp(elapsed,0f,.048f);
            var center=PrimaryOrigin(state,fresh,dt,primaryWeight,out var wrist,out var original);
            var right=new ArmArc(proxy,limbs[1],local,center);
            if (!right.Valid) { h.Time=-1; return; }
            var q=local*basis;
            var p=local*(original-center);
            if(!fresh)
            {
                q=Quaternion.RotateTowards(h.Frame,q,Mathf.Min(19f,460f*dt));
                p=Vector3.MoveTowards(h.Main,p,Mathf.Min(.060f,dt*1.9f));
            }
            var turn=q*Quaternion.Inverse(basis);
            right.Rotation=turn*wrist;
            if (!fresh) right.Rotation=Quaternion.RotateTowards(h.Right.PalmRotation,right.Rotation,Mathf.Min(26f,dt*640f));
            for(int pass=0;pass<5;pass++)
            {
                right.Solve(right.Project(p-right.Rotation*right.Palm),ref h.Right,fresh,dt);
                if(pass==4 || !right.LimitWrist()) break;
            }
            h.RightUpper=right.Upper.localRotation;
            h.RightLower=right.Lower.localRotation;
            state.MovedPrimary=true;
            right.Apply(chest,ref h.Right,fresh,dt);
            var landing=right.Hand.position+right.Hand.rotation*right.Palm;
            var changed=chest*turn;
            h.Time=time; h.Frame=q; h.Main=local*(landing-center);
            if (primaryWeight < 1f)
            {
                BlendLocal(right.Upper,h.RightUpper,primaryWeight);
                BlendLocal(right.Lower,h.RightLower,primaryWeight);
                right.Hand.rotation=Quaternion.Slerp(wrist,right.Hand.rotation,primaryWeight);
                changed=Quaternion.Slerp(Quaternion.identity,changed,primaryWeight);
                landing=right.Hand.position+right.Hand.rotation*right.Palm;
            }
            model.SetPositionAndRotation(landing+changed*(model.position-original),changed*model.rotation);
        }

        internal AppearancePack.SurfaceSample[] HipSurface;
        private Vector3[] hipContacts;
        internal bool[] HandContactWeights;
        private int[] panelBones;
        private int rigidContacts;

        private int SampleHipSurface()
        {
            if (hipContacts == null)
            {
                // A narrow front or rear panel can swing across the hand
                // even if it never protruded at the hip in the bind pose.
                // Use only weighted garment joints, sampled after simulation.
                var panel=new System.Collections.Generic.List<int>();
                if (HandContactWeights != null)
                {
                    var hip=Position(source[limbs[2].A].Rest);
                    for (int i=0; i<HandContactWeights.Length; ++i)
                    {
                        if (!HandContactWeights[i] || !source[i].Name.StartsWith("PhysRig_",System.StringComparison.Ordinal) ||
                            source[i].Name.IndexOf("Hair",System.StringComparison.OrdinalIgnoreCase)>=0) continue;
                        var d=Position(source[i].Rest)-hip;
                        if (d.x>-.22f && d.x<.14f && d.y>-.34f && d.y<.15f && Mathf.Abs(d.z)<.24f)
                            panel.Add(i);
                    }
                }
                panelBones=panel.ToArray();
                hipContacts=new Vector3[(HipSurface?.Length??0)+panelBones.Length];
            }
            int count=0;
            for (int i=0; HipSurface!=null && i<HipSurface.Length; ++i)
            {
                var p=HipSurface[i];
                if (p.Valid && proxy[p.Bone])
                    hipContacts[count++]=proxy[p.Bone].TransformPoint(p.Local);
            }
            rigidContacts=count;
            foreach (int bone in panelBones)
                if (proxy[bone]) hipContacts[count++]=proxy[bone].position;
            return count;
        }

        // Resolve in the same outward direction as the thigh. Only points
        // within the swept hand or forearm can contribute a displacement.
        private static float SurfaceClearance(Vector3 sample, Vector3 start, Vector3 span,
                                               float inverse, Vector3 outside, float radius)
        {
            return SurfaceClearanceDelta(sample - start, span, inverse, outside, radius);
        }

        private static float SurfaceClearanceDelta(Vector3 d, Vector3 span,
                                               float inverse, Vector3 outside, float radius)
        {
            d = d - span*Mathf.Clamp01(Vector3.Dot(d,span)*inverse);
            float along=Vector3.Dot(d,outside);
            if (along<=-radius || along>.15f) return 0;
            float rem=radius*radius-(d.sqrMagnitude-along*along);
            if (rem<=0) return 0;
            // An inward crossing needs a continuous ramp at the silhouette.
            // Leave a point already on the clear side untouched.
            if (along>0) along*=GlslSmoothStep(0,.45f*radius*radius,rem);
            return Mathf.Max(0,Mathf.Sqrt(rem)+along);
        }

        // The free hand hangs from the shoulder. Its contact surface is
        // on the animated leg, which can cross the arm when kneeling.
        private static float FreeHandMargin(Vector3 point, Vector3 hip, Vector3 thigh,
                                            float inverse, float radius)
        {
            return FreeHandDelta(point - hip, thigh, inverse, radius);
        }

        private static float FreeHandDelta(Vector3 d, Vector3 thigh, float inverse, float radius)
        {
            d = d - thigh * Mathf.Clamp01(Vector3.Dot(d, thigh) * inverse);
            return d.sqrMagnitude < radius * radius ? radius - d.magnitude : 0f;
        }

        private void FreeArm(DollArmFrame state, double time, float weight)
        {
            ref var h=ref state.Carry;
            var chest=CarryBasis(ref h,time);
            var limb=limbs[0];
            var local=Quaternion.Inverse(chest);
            var left=new ArmArc(proxy,limb,local,proxy[limb.A].position);
            if (!left.Valid) { h.FreeTime=-1; RelaxUnarmedHandFingers(limb,weight); return; }
            float elapsed=(float)(time-h.FreeTime);
            bool fresh=h.FreeTime<0 || elapsed<0 || elapsed>.30f;
            float dt=Mathf.Clamp(elapsed,0f,.048f);
            var neutral=(source[limb.B].Bind*source[limb.End].Rest).rotation.normalized;
            var goal=new Vector3(-.17f,-.90f,.16f)*left.Reach;
            var prior=h.Left;
            var hip=proxy[limbs[2].A].position;
            var thigh=proxy[limbs[2].B].position-hip;
            var farHip=proxy[limbs[3].A].position;
            var farThigh=proxy[limbs[3].B].position-farHip;
            float farInv=1f/Mathf.Max(.00001f,farThigh.sqrMagnitude);
            float length=thigh.magnitude;
            float inv=length>.001f ? 1f/(length*length) : 0f;
            var leg=local*thigh;
            // If the knee is raised and turned sideways, move behind it
            // instead of pushing the arm out along the length of the leg.
            var outside=new Vector3(-Mathf.Max(.22f*length,leg.z),0,
                                     Mathf.Min(0,leg.x+.09f*length)).normalized;
            float span=goal.sqrMagnitude;
            var rest=new Vector3(goal.x,0,goal.z);
            var offset=Vector3.zero;
            if (!fresh)
            {
                var old=new Vector3(prior.Wrist.x,0,prior.Wrist.z)-rest;
                offset=Vector3.MoveTowards(old,Vector3.zero,left.Reach*1.8f*dt);
            }
            int samples=SampleHipSurface();
            float palmRadius=worldThighRadius+.038f*modelScale;
            // A sharp pivot can put the opposite thigh nearer than
            // the left one. In that configuration the chest's lateral
            // axis can run down the inside of the thigh. Exit toward
            // the outside of the pelvis instead.
            var probe=left.Upper.position+chest*goal;
            float far=FreeHandMargin(probe,farHip,farThigh,farInv,palmRadius+.045f*modelScale);
            if (far>0)
            {
                var lateral=local*(hip-farHip);
                lateral.y=0;
                if (lateral.sqrMagnitude>.0001f)
                    outside=Vector3.Lerp(outside,lateral.normalized,.9f*GlslSmoothStep(0,.055f*modelScale,far)).normalized;
            }
            var side=chest*outside;
            float fingerRadius=worldThighRadius+.031f*modelScale;
            for (int pass=0; ; pass++)
            {
                if (offset.sqrMagnitude>1e-9f)
                {
                    var planar=Vector3.ClampMagnitude(rest+offset,left.Reach*.62f);
                    goal=planar-Vector3.up*Mathf.Sqrt(Mathf.Max(0,span-planar.sqrMagnitude));
                }
                if (pass!=0)
                {
                    // Re-evaluate the same source, keeping the relaxed local
                    // finger shape. Advance the bend/twist history only once.
                    left.Upper.localRotation=state.A;
                    left.Lower.localRotation=state.B;
                }
                h.Left=prior;
                left.Solve(goal,ref h.Left,fresh,dt);
                left.Apply(chest,ref h.Left,fresh,dt);
                left.Hand.rotation=left.Lower.rotation*neutral;
                if (pass==0) RelaxUnarmedHandFingers(limb,weight);
                if (pass>=5 || inv<=0) break;
                var wrist=left.Hand.position;
                float need=FreeHandMargin(wrist,hip,thigh,inv,palmRadius);
                var forearm=Vector3.Lerp(wrist,left.Lower.position,.36f);
                need=Mathf.Max(need,FreeHandMargin(forearm,hip,thigh,inv,palmRadius));
                // The opposite leg can cross the same volume on a hard pivot.
                need=Mathf.Max(need,FreeHandMargin(wrist,farHip,farThigh,farInv,palmRadius));
                need=Mathf.Max(need,FreeHandMargin(forearm,farHip,farThigh,farInv,palmRadius));
                var thumb=Vector3.zero;
                var pinky=Vector3.zero;
                // Check the thumb independently. It may face the thigh
                // even with the entire wrist and other knuckles clear.
                for (int i=0; i<limb.AllHandFingers.Length; ++i)
                {
                    if (limb.AllHandFingerSeg[i]!=3 && limb.AllHandFingerGroup[i]!=1 &&
                        limb.AllHandFingerGroup[i]!=4) continue;
                    var point=proxy[limb.AllHandFingers[i]].position;
                    need=Mathf.Max(need,FreeHandMargin(point,hip,thigh,inv,fingerRadius));
                    need=Mathf.Max(need,FreeHandMargin(point,farHip,farThigh,farInv,fingerRadius));
                    if (limb.AllHandFingerGroup[i]==0) thumb=(point-wrist)*1.21f;
                    if (limb.AllHandFingerGroup[i]==4 && limb.AllHandFingerSeg[i]==3) pinky=(point-wrist)*1.15f;
                }
                if (samples>0)
                {
                    var lower=left.Lower.position-wrist;
                    var palm=left.Hand.TransformVector(limb.SourcePalm)*1.55f;
                    float it=1f/Mathf.Max(.00001f,thumb.sqrMagnitude);
                    float il=1f/Mathf.Max(.00001f,lower.sqrMagnitude);
                    float ip=1f/Mathf.Max(.00001f,palm.sqrMagnitude);
                    float ik=1f/Mathf.Max(.00001f,pinky.sqrMagnitude);
                    for (int j=0;j<samples;j++)
                    {
                        // Reuse only within this one contact. Wrist changes between passes.
                        var fromWrist=hipContacts[j]-wrist;
                        if (j>=rigidContacts)
                        {
                            if (fromWrist.sqrMagnitude>.08f) continue;
                            // For moving fabric only repel an actual overlap.
                            need=Mathf.Max(need,FreeHandDelta(fromWrist,lower,il,.049f*modelScale));
                            need=Mathf.Max(need,FreeHandDelta(fromWrist,palm,ip,.052f*modelScale));
                            need=Mathf.Max(need,FreeHandDelta(fromWrist,thumb,it,.037f*modelScale));
                            need=Mathf.Max(need,FreeHandDelta(fromWrist,pinky,ik,.035f*modelScale));
                            continue;
                        }
                        need=Mathf.Max(need,SurfaceClearanceDelta(fromWrist,lower,il,side,.049f*modelScale));
                        need=Mathf.Max(need,SurfaceClearanceDelta(fromWrist,palm,ip,side,.053f*modelScale));
                        need=Mathf.Max(need,SurfaceClearanceDelta(fromWrist,thumb,it,side,.037f*modelScale));
                    }
                }
                if (need<.00035f) break;
                offset+=outside*need;
            }
            h.FreeTime=time;
        }

        internal struct ArmReturn
        {
            internal double Time;
            internal float Weight;
            internal Quaternion Collar, Upper, Lower, Wrist;
            internal bool Active;
            internal Vector3 UpperAxis, LowerAxis;
        }

        private void KeepReturnPose(DollArmFrame state, float weight, double time)
        {
            var arm = limbs[0];
            ref var held = ref state.Carry.Return;
            held.Active = true;
            held.Time = time;
            held.Weight = weight;
            if (arm.Collar >= 0) held.Collar = proxy[arm.Collar].localRotation;
            Quaternion local = Quaternion.Inverse(CarryBasis(ref state.Carry,time));
            held.Upper = local * proxy[arm.A].rotation;
            held.Lower = local * proxy[arm.B].rotation;
            held.Wrist = local * proxy[arm.End].rotation;
            held.UpperAxis = local * (proxy[arm.B].position - proxy[arm.A].position);
            held.LowerAxis = local * (proxy[arm.End].position - proxy[arm.B].position);
        }

        // A pure quaternion blend can rotate across the chest even when
        // both endpoints point forward. Transport the segment direction,
        // then blend only its remaining twist.
        private static Quaternion ReturnSegment(Vector3 oldAxis, Quaternion oldRotation,
            Vector3 axis, Quaternion rotation, float t)
        {
            Quaternion swing=Quaternion.FromToRotation(oldAxis,axis);
            var aligned=swing * oldRotation;
            var partial=Quaternion.Slerp(Quaternion.identity,swing,t);
            return partial * Quaternion.Inverse(swing) * Quaternion.Slerp(aligned,rotation,t);
        }

        private void FadeSupport(DollArmFrame state, Transform collar, ref ArmArc arm,
                                 float weight, double time, Quaternion chest)
        {
            // While the hand is returning, a changing native start pose can
            // cross the quaternion antipode on every tick. Advance from the
            // actual last visible pose by the remaining fraction of the fade.
            ref var last = ref state.Carry.Return;
            double elapsed = time - last.Time;
            if (last.Active && elapsed >= 0 && elapsed < .30 && weight > last.Weight && last.Weight < 1f)
            {
                float t = Mathf.Clamp01((weight-last.Weight)/(1f-last.Weight));
                var upper = ReturnSegment(chest*last.UpperAxis,chest*last.Upper,
                                          arm.Lower.position-arm.Upper.position,arm.Upper.rotation,t);
                var lower = ReturnSegment(chest*last.LowerAxis,chest*last.Lower,
                                          arm.Hand.position-arm.Lower.position,arm.Lower.rotation,t);
                var hand = Quaternion.Slerp(chest*last.Wrist,arm.Hand.rotation,t);
                if (collar) BlendLocal(collar,last.Collar,t);
                arm.Upper.rotation=upper;
                arm.Lower.rotation=lower;
                arm.Hand.rotation=hand;
            }
            else
            {
                if (collar) BlendLocal(collar,state.Collar,weight);
                BlendLocal(arm.Upper,state.A,weight);
                BlendLocal(arm.Lower,state.B,weight);
                BlendLocal(arm.Hand,state.End,weight);
            }
            KeepReturnPose(state,weight,time);
        }

        // High-speed intermediate samples can turn the native target almost
        // halfway around in one tick. Only cap relative motion. A long gap
        // (parked view or a new pose) starts with the current inputs.
        private void CarryPair(DollArmFrame state, Transform model, Quaternion basis, Quaternion rotation, ref Vector3 contact, double time, float weight, float primaryWeight)
        {
            ref var h=ref state.Carry;
            var chest=CarryBasis(ref h,time);
            var local=Quaternion.Inverse(chest);
            // The base solver may have protracted the left clavicle to
            // reach a different target. Don't move the main hand when that
            // shoulder crosses a limit. Preserve the native pose on release.
            var dt=(float)(time-h.Time);
            bool fresh=h.Time<0 || dt<0 || dt>.30f;
            bool freshLeft=fresh || h.PairTime<0 || time-h.PairTime>.30;
            dt=Mathf.Clamp(dt,0f,.048f);
            var center=PrimaryOrigin(state,fresh,dt,primaryWeight,out var wrist,out var original);
            var collar=limbs[0].Collar>=0 ? proxy[limbs[0].Collar] : null;
            if (collar)
            {
                if (!freshLeft)
                    collar.localRotation=Quaternion.RotateTowards(h.Collar,collar.localRotation,Mathf.Min(14f,360f*dt));
                h.Collar=collar.localRotation;
            }
            var left=new ArmArc(proxy,limbs[0],local,center);
            var right=new ArmArc(proxy,limbs[1],local,center);
            if (!left.Valid || !right.Valid) { h.Time=-1; return; }
            var toVisual=Quaternion.Inverse(basis);
            Quaternion q=SupportedFrame(local*basis);
            Vector3 p=local*(original-center);
            Vector3 gripSpan=toVisual*(contact-original);
            if(!fresh)
            {
                q=Quaternion.RotateTowards(h.Frame,q,Mathf.Min(15f,400f*dt));
                p=Vector3.MoveTowards(h.Main,p,Mathf.Min(.048f,dt*1.60f));
                // A small angular change can still move the other hand very
                // far on an extended pose. Limit both ends in the chest frame.
                float far=(p-h.Main+q*gripSpan-h.Frame*gripSpan).magnitude;
                float allowed=Mathf.Min(.062f,2.15f*dt);
                if (far>allowed && far>1e-6f)
                {
                    float t=allowed/far;
                    q=Quaternion.Slerp(h.Frame,q,t);
                    p=Vector3.Lerp(h.Main,p,t);
                }
            }
            Quaternion turn=q*toVisual;
            var span=q*gripSpan;
            right.Rotation=turn*wrist;
            left.Rotation=turn*rotation;
            // If a wrist angle is infeasible, rotate around the point of
            // contact instead of letting the fingers slide across the mesh.
            if (!fresh)
            {
                float step=Mathf.Min(25f,dt*590f);
                right.Rotation=Quaternion.RotateTowards(h.Right.PalmRotation,right.Rotation,step);
                if (!freshLeft) left.Rotation=Quaternion.RotateTowards(h.Left.PalmRotation,left.Rotation,step);
            }
            for(int pass=0;pass<5;pass++)
            {
                var offset=right.Rotation*right.Palm;
                var separation=span-left.Rotation*left.Palm+offset;
                var goal=FeasibleMain(ref right,ref left,p-offset,separation,h.Right.Wrist,fresh,dt);
                if (!freshLeft && weight>=.999f)
                    goal=StepWithinReach(ref right,ref left,goal,separation,h.Right.Wrist,dt);
                if (weight<1f) goal=Vector3.Lerp(right.Project(p-offset),goal,weight);
                right.Solve(goal,ref h.Right,fresh,dt);
                left.Solve(right.Wrist+separation,ref h.Left,freshLeft,dt);
                if (pass==4) break;
                // Evaluate both even when the first one needs correction.
                bool adjusted=right.LimitWrist();
                adjusted |= left.LimitWrist();
                if (!adjusted) break;
            }
            h.RightUpper=right.Upper.localRotation;
            h.RightLower=right.Lower.localRotation;
            state.MovedPrimary=true;
            right.Apply(chest,ref h.Right,fresh,dt);
            left.Apply(chest,ref h.Left,freshLeft,dt);
            var landing=right.Hand.position+right.Hand.rotation*right.Palm;
            h.Time=h.PairTime=time;
            h.Frame=q;
            h.Main=local*(landing-center);
            var changed=chest*turn;
            if (weight < 1f)
            {
                // Give an interaction its native arm back progressively.
                // Keep the still attached hand coincident throughout the fade.
                FadeSupport(state,collar,ref left,weight,time,chest);
            }
            else h.Return.Active=false;
            if (primaryWeight < 1f)
            {
                BlendLocal(right.Upper,h.RightUpper,primaryWeight);
                BlendLocal(right.Lower,h.RightLower,primaryWeight);
                right.Hand.rotation=Quaternion.Slerp(wrist,right.Hand.rotation,primaryWeight);
                changed=Quaternion.Slerp(Quaternion.identity,changed,primaryWeight);
                landing=right.Hand.position+right.Hand.rotation*right.Palm;
            }
            contact=landing+changed*(contact-original);
            model.SetPositionAndRotation(landing+changed*(model.position-original),changed*model.rotation);
        }
    }

    internal sealed partial class CommanderView
    {
        private Transform motionFrame;
    }
}
