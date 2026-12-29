using System;
using System.Collections.Generic;
using EFT;
using UnityEngine;
using CameraManager=EFT.CameraControl.CameraManager;
using Object=UnityEngine.Object;
using static Gfl2.Destroyer.FirstPersonHandShape;

namespace Gfl2.Destroyer
{
    // A separate, unit-scale skin palette for the local player's hand renderers.
    // The animation tree is input-only. Each visible bone is a rigid transform
    // of a joint from the original character rest mesh.
    internal sealed partial class FirstPersonHandPose : IDisposable
    {
        private readonly FirstPersonHandShape shape;
        private readonly Player player;
        private readonly Transform[] driver=new Transform[Total];
        private readonly Vector3[] p=new Vector3[Total];
        private readonly Quaternion[] q=new Quaternion[Total];
        private readonly GameObject root;
        internal readonly Transform[] Palette;
        private int last=-1;
        private CommanderView activeArt;
        private bool placedForSkin;
        private float gestureStart=-100,activeUntil=-100;
        private Vector3 baseWrist;
        private EInteraction gesture;
        private bool watchingGesture;

        internal FirstPersonHandPose(FirstPersonHandShape shape,Dictionary<string,Transform> bones,Player owner)
        {
            this.shape=shape;
            Palette=new Transform[shape.PaletteSize];
            player=owner;
            for(int i=0;i<Total;i++)
            {
                string name=shape.DriverNames[i];
                if(name!=null)bones.TryGetValue(name,out driver[i]);
                if(shape.Required[i] && !driver[i])throw new ArgumentException("Missing live pose "+name);
            }
            root=new GameObject("Wardrobe original hands"){hideFlags=HideFlags.HideAndDontSave};
            try
            {
                for(int i=0;i<Palette.Length;i++)
                {
                    var b=new GameObject("GF2_FP_"+(i<Total?shape.SourceNames[i]:i<Total+shape.Hanging.Count?"Accessory_"+(i-Total):i==shape.WristWear?"Support_Trim":shape.CuffName(i))){hideFlags=HideFlags.HideAndDontSave};
                    b.transform.SetParent(root.transform,false);
                    Palette[i]=b.transform;
                }
                Apply();
            }
            catch{Dispose();throw;}
        }
        internal void BeginGesture(Player actor,EInteraction kind)
        {
            if(!actor || actor!=player || !driver[Wrist] || !CameraManager.Exist)return;
            var cam=CameraManager.Instance.Camera;
            if(!cam)return;
            baseWrist=idleValid?idlePalm:cam.transform.InverseTransformPoint(driver[Wrist].position);
            gesture=kind;
            watchingGesture=true;gestureDeparted=false;
            gestureStart=Time.unscaledTime;
            activeUntil=gestureStart+.3f;
        }
        private bool needsRebind;
        internal bool Valid => !needsRebind && player && root && driver[Wrist] && driver[SideCount+Wrist];
        internal void Apply(bool sync=false)
        {
            if((last==Time.frameCount && !sync) || !Valid)return;
            last=Time.frameCount;
            completedHandFrame=-1;
            for(int i=0;i<Total;i++)
            {
                if(!driver[i]){if(shape.Required[i]){needsRebind=true;return;} q[i]=Quaternion.identity;}
                else q[i]=(driver[i].rotation*shape.FromDriver[i]).normalized;
            }
            var camera=CameraManager.Exist?CameraManager.Instance.Camera:null;
            RefreshContact();
            resolvingCamera=sync;
            var plugin=DestroyerAppearance.Instance;
            activeArt=plugin?plugin.LocalHandDisplay(player):null;
            placedForSkin=!sync && activeArt!=null && activeArt.PrepareHandPlacement(camera);
            if(updateFrame!=Time.frameCount)
            {
                motion=CommanderView.ReadLocalAction(player);
                interacting=player && player.MovementContext?.PlayerAnimator?.AnimatedInteractions?.IsInteractionPlaying==true;
                neutralTime=motion==SignatureAction.Idle && !interacting ? neutralTime+PoseStep : 0;
                priorDrawArrival=drawArrival;
                BeginHandOffFrame();
                StartFingerFrame();
                initialArms[0]=armChoices[0];initialArms[1]=armChoices[1];
                UpdateActionPath();
                frameConfidence[0]=confidence[0];frameConfidence[1]=confidence[1];
                GestureBlend(camera);
            }
            SolveSide(SideCount,camera);
            SolveSide(0,camera);
            updateFrame=Time.frameCount;
            for(int i=0;i<Total;i++) Palette[i].SetPositionAndRotation(p[i],q[i]);
            if(shape.Hanging.Count>0)PoseHanging(camera);
            FollowCuff(0);FollowCuff(1);
            FollowApproachRim(0);FollowApproachRim(1);
            FollowFrill(0);FollowFrill(1);
            PoseOuterSleeve();
            if(shape.WristWear>=Total)
            {
                var aligned=Aligned(q[Wrist],shape.Rest[Elbow]-shape.Rest[Wrist],p[Elbow]-p[Wrist]);
                float held=Mathf.SmoothStep(0,1,confidence[0])*(1-lastGestureBlend);
                Palette[shape.WristWear].SetPositionAndRotation(p[Wrist],Quaternion.Slerp(q[Wrist],aligned,held));
            }
            completedHandFrame=Time.frameCount;
        }

        private void SolveSide(int start,Camera camera)
        {
            var rest=shape.Rest;
            int w=start+Wrist;
            var wrist=driver[w].position;
            p[w]=wrist;
            Vector3 offset=Vector3.zero;
            float count=0f;
            for(int f=0;f<5;f++)
            {
                int baseJoint=start+Digits+3*f;
                p[baseJoint]=wrist+q[w]*(rest[baseJoint]-rest[w]);
                for(int j=baseJoint+1;j<=baseJoint+2;j++)
                    p[j]=p[j-1]+q[j-1]*(rest[j]-rest[j-1]);
                // Map the native contact patch to the smaller character palm.
                // Do not scale the palm to the separation of the host joints.
                float importance=f==0?.65f:f==1?.8f:1f;
                offset+=importance*((driver[baseJoint].position-p[baseJoint])*.6f+
                    (driver[baseJoint+1].position-p[baseJoint+1])*.32f+
                    (driver[baseJoint+2].position-p[baseJoint+2])*.08f);
                count+=importance;
            }
            offset/=count;
            if(start==0 && camera)
            {
                PresentOpenHand(camera);
                offset=FrameGesture(camera,wrist,offset);
            }
            for(int j=w;j<start+SideCount;j++)p[j]+=offset;
            var animatedWrist=p[w];
            ApplyContact(start);
            ProjectHandMotion(start);
            if(start==0){FollowRaisedMotion();PrepareReturningThumb();ClearInspection();}
            int side=start==0?0:1;
            if(referenceFrame && confidence[side]>.999f && motion==SignatureAction.Idle && !interacting)
                heldDisplacement[side]=Quaternion.Inverse(referenceFrame.rotation)*(p[w]-animatedWrist);
            if(start==0){ArticulateGesture();MatchReturningGesture();}
            ConstrainDigits(start);
            bool filtered=BlendContactFingers(start);
            // Test the interpolated glove, including the change in curl
            // since last frame. A free hand may have a clear target at
            // both ends yet touch an accessory between them.
            if(start==0)
            {
                if((filtered || motion==SignatureAction.Switch || confidence[0]<.9999f) && ClearNativeThumb())filtered=true;
                if(checkFinalPassage)ClearContactTransition(targets[1]);
                SeparateInspectionPads();
                FollowPairedDraw();
                ClearJoiningHands();
                if(supportAway && activeArt!=null && targets[0].Canopy>.001f)
                    LeaveSupportFromBelow(targets[0]);
            }
            // The history must represent the actual final skin. Project
            // again only when an interpolation or paired clearance could
            // have changed the relative joint angles.
            if(filtered || (start==0 && targets[0].Paired))
            {
                ConstrainDigits(start);
                var inverse=Quaternion.Inverse(q[w]);
                for(int k=start+Digits;k<start+SideCount;k++)outputPose[k].Draw=inverse*q[k];
            }
            SolveArm(start,camera);
            ApproachAroundStock(start);
            ClearPairedSleeve(start);
        }

        // An overhand source lifts the palm first. Carrying a displayed
        // fore-end from underneath reverses the clear side. Preserve the
        // native release and return times, but leave on the normal of
        // the visible contact before following the free-hand trajectory.
        private void LeaveSupportFromBelow(HandSurface f)
        {
            if(f.Column || f.Paired || supportTravel>=.18f || targetArt[0]!=activeArt ||
                !neutralContact[0].Live || neutralContact[0].Display!=activeArt)return;
            var seat=neutralContact[0].Wrist;
            var hand=f.Coordinates(p[Wrist]);
            float reach=Vector3.Distance(shape.Rest[14],shape.Rest[Wrist]);
            float t=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.004f,.073f,supportTravel));
            float outwards=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.032f,.111f,supportTravel));
            float free=1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(.091f,.178f,supportTravel));
            float height=seat.y-t*(reach*.80f+f.Vertical);
            float left=seat.x-outwards*(reach+f.Horizontal*1.6f);
            var shift=f.Right*Mathf.Min(0,left-hand.x)+f.Across*Mathf.Min(0,height-hand.y);
            shift*=free*f.Canopy;
            for(int k=Wrist;k<SideCount;k++)p[k]+=shift;
        }

        // Keep the timing and translation of the source clip. Only take up
        // room at the edges of a narrow field of view. All offsets apply to
        // the complete free hand, including glove tips and finger ornaments.
        private Vector3 FrameGesture(Camera cam,Vector3 wrist,Vector3 contact)
        {
            float blend=lastGestureBlend;
            if(blend<=.0001f)return contact;
            var eye=cam.transform;
            var view=eye.worldToLocalMatrix;
            var low=Vector3.one*100f;
            var high=-low;
            for(int i=Wrist;i<SideCount;i++)
            {
                var x=view.MultiplyPoint3x4(p[i]);
                float r=i==Wrist?.011f:.006f;
                low=Vector3.Min(low,x-Vector3.one*r);
                high=Vector3.Max(high,x+Vector3.one*r);
                if(i<Digits || (i-Digits)%3!=2)continue;
                var box=shape.TipBounds[(i-Digits)/3];
                var rotate=Quaternion.Inverse(eye.rotation)*q[i];
                var c=x+rotate*box.center;
                var ext=box.extents;
                var dx=(rotate*Vector3.right)*ext.x;
                var dy=(rotate*Vector3.up)*ext.y;
                var dz=(rotate*Vector3.forward)*ext.z;
                var bound=new Vector3(Mathf.Abs(dx.x)+Mathf.Abs(dy.x)+Mathf.Abs(dz.x),
                    Mathf.Abs(dx.y)+Mathf.Abs(dy.y)+Mathf.Abs(dz.y),
                    Mathf.Abs(dx.z)+Mathf.Abs(dy.z)+Mathf.Abs(dz.z));
                low=Vector3.Min(low,c-bound);high=Vector3.Max(high,c+bound);
            }
            float fy=Mathf.Tan(cam.fieldOfView*Mathf.Deg2Rad*.5f);
            float fx=fy*cam.aspect;
            var center=(high+low)*.5f;
            float scale=Vector3.Distance(shape.Rest[Wrist],shape.Rest[14]);
            float range=Mathf.Max(cam.nearClipPlane+.134f,1.58f*scale/Mathf.Max(.24f,fy));
            var native=center+view.MultiplyVector(contact);
            float distance=range+Mathf.Clamp((native.z-.275f)*.50f,-.025f,.092f);
            float fit=Mathf.Max((high.x-low.x)/(1.86f*fx),(high.y-low.y)/(1.70f*fy));
            float advance=Mathf.Max(distance-center.z,Mathf.Max(cam.nearClipPlane+.020f,fit)-low.z);
            float room=low.z+advance;
            float bias=-fx*.36f*(center.z+advance);
            float followX=Mathf.Lerp(bias,native.x,.62f);
            float y=native.y*.60f+.008f;
            float Soft(float value,float a,float b)
            {
                float half=Mathf.Max(.0001f,(b-a)*.5f);
                float u=(value-(a+b)*.5f)/half;
                float edge=Mathf.Abs(u);
                if(edge<=.65f)return value;
                float capped=1-.35f*Mathf.Exp(-2.857f*(edge-.65f));
                return (a+b)*.5f+Mathf.Sign(u)*half*capped;
            }
            float horizontal=Soft(followX-center.x,-.94f*fx*room-low.x,.94f*fx*room-high.x);
            float vertical=Soft(y-center.y,-.90f*fy*room-low.y,.815f*fy*room-high.y);
            var correction=new Vector3(horizontal,vertical,advance);
            return Vector3.Lerp(contact,eye.TransformVector(correction),blend);
        }

        private static Quaternion Aligned(Quaternion basis,Vector3 rest,Vector3 direction)
        {
            if(direction.sqrMagnitude<1e-9f || rest.sqrMagnitude<1e-9f)return basis;
            return (Quaternion.FromToRotation(basis*rest,direction)*basis).normalized;
        }

        // The upper arm is cut at the virtual shoulder. A clear shoulder
        // alone cannot keep that opening out of frame when the elbow moves
        // inside the view cone. Use both segments at their bind lengths,
        // with the palm, grip and camera fixed. Prefer the plane through
        // which the animated forearm originally entered the shot.
        private void KeepUpperSleeveOutside(int s,Camera camera)
        {
            if(!camera || !driver[s] || !driver[s+Elbow])return;
            float radius=Mathf.Max(shape.UpperSleeveRadius[s/SideCount],shape.BoundSleeve[s/SideCount]);
            if(radius<.005f)return;
            var eye=camera.transform;
            var upper=p[s]-p[s+Elbow];
            var lower=p[s+Elbow]-p[s+Wrist];
            var wrist=p[s+Wrist]-eye.position;
            var elbow=wrist+lower;
            var shoulder=elbow+upper;
            float deep=Mathf.Max(Vector3.Dot(elbow,eye.forward),Vector3.Dot(shoulder,eye.forward));
            if(deep+radius<camera.nearClipPlane)return;
            float fy=Mathf.Tan(Mathf.Clamp(camera.fieldOfView,20f,110f)*Mathf.Deg2Rad*.5f);
            var down=(-eye.up-eye.forward*fy).normalized;
            var side=(eye.right*(s==0?-1f:1f)-eye.forward*(fy*camera.aspect)).normalized;
            float radiusLimit=Mathf.Min(radius+.004f,upper.magnitude*.5f);
            float Bound(Vector3 n)=>Mathf.Min(Vector3.Dot(elbow,n),Vector3.Dot(shoulder,n));
            // Choosing the nearer edge anew at every aim step can
            // turn the elbow through a large angle in a single frame.
            // Anchor the choice to the shoulder and fade at a corner.
            var source=driver[s].position-eye.position;
            float entersBelow=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.025f,.092f,-Vector3.Dot(source,eye.up)))*
                Mathf.SmoothStep(0,1,Mathf.InverseLerp(.04f,.105f,-Vector3.Dot(driver[s+Elbow].position-eye.position,eye.up)));
            float weight=Mathf.Max(entersBelow,Mathf.SmoothStep(0,1,Mathf.InverseLerp(-.065f,.065f,
                Vector3.Dot(source,down-side))));
            var normal=Vector3.Lerp(side,down,weight).normalized;
            float border=Mathf.Max(Bound(down),Bound(side));
            float fade=Mathf.SmoothStep(0,1,(deep+radius-camera.nearClipPlane)/radius);
            fade*=1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(radiusLimit,radiusLimit+.065f,border));
            if(fade<.0001f)return;
            float reach=Vector3.Dot(elbow,normal);
            float offset=Vector3.Dot(wrist,normal);
            float goal=Mathf.Min(radiusLimit,offset+lower.magnitude*.98f);
            if(goal>reach)
            {
                var next=ClearSleeveJoint(lower,normal,goal-offset);
                var turn=Vector3.RotateTowards(lower,next,.55f*fade,0);
                // Respect the wrist, including when a free hand crosses
                // the centre during an interaction or an inspection.
                var palm=(p[s+11]+p[s+14]+p[s+17]+p[s+20])*.25f-p[s+Wrist];
                float before=Vector3.Angle(-lower,palm),after=Vector3.Angle(-turn,palm);
                float available=Mathf.Max(0,62f-before);
                float mix=after>before+.1f?Mathf.Clamp01(available/(after-before)):1f;
                lower=Vector3.Slerp(lower,turn,mix);
                elbow=wrist+lower;
                p[s+Elbow]=p[s+Wrist]+lower;
            }
            var corrected=ClearSleeveJoint(upper,normal,radiusLimit-Vector3.Dot(elbow,normal));
            p[s]=p[s+Elbow]+Vector3.RotateTowards(upper,corrected,.62f*fade,0);
        }

        private void SolveArm(int s,Camera camera)
        {
            int elbow=s+Elbow,wrist=s+Wrist;
            var rest=shape.Rest;
            Vector3 upper=rest[elbow]-rest[s],lower=rest[wrist]-rest[elbow];
            float a=upper.magnitude,b=lower.magnitude;
            var fallback=(q[wrist]*(rest[elbow]-rest[wrist])).normalized;
            var direction=FollowArm(s,camera,b,fallback);
            p[elbow]=p[wrist]+direction*b;

            // First-person shoulders are virtual origins. Reconstruct the
            // upper arm from the original animated direction, with no scale
            // transfer and no fixed pole on either side of the screen.
            Vector3 parent=driver[s] && driver[elbow]?driver[s].position-driver[elbow].position:-(q[s]*upper);
            if(parent.sqrMagnitude<1e-8f)parent=-(q[s]*upper);
            p[s]=p[elbow]+FollowShoulder(s,parent.normalized,a)*a;
            if(camera && driver[s] && driver[elbow] && !watchingGesture &&
               (player.MovementContext!=null && player.IsSprintEnabled ||
                s==0 && (player.IsInventoryOpened || wristAway && motion==SignatureAction.Idle)))
            {
                float slope=.20f*Mathf.Tan(camera.fieldOfView*Mathf.Deg2Rad*.5f)*
                            Mathf.Sqrt(1f+camera.aspect*camera.aspect);
                var view=camera.transform;
                ClearUpperSleeve(view.position,view.forward,slope,camera.nearClipPlane,shape.UpperSleeveRadius[s/SideCount],
                    driver[s].position,driver[elbow].position,p[wrist],ref p[elbow],ref p[s]);
            }
            if(targets[s/SideCount].Paired && HasTwoHandFit())BracePairedArm(s,a,b);
            else SupportArm(s,camera,a,b);
            KeepUpperSleeveOutside(s,camera);
            q[s]=Aligned(q[s],upper,p[elbow]-p[s]);
            q[elbow]=Aligned(q[elbow],lower,p[wrist]-p[elbow]);
            var rollEnd=Aligned(q[wrist],lower,p[wrist]-p[elbow]);
            for(int i=s+1;i<wrist;i++)
            {
                if(i==elbow)continue;
                int start=i<elbow?s:elbow;
                int end=i<elbow?elbow:wrist;
                p[i]=p[start]+q[start]*(rest[i]-rest[start]);
                var guide=i>elbow ? Quaternion.Slerp(q[elbow],rollEnd,shape.Along[i]) :
                    driver[i]?q[i]:Quaternion.Slerp(q[start],q[end],shape.Along[i]);
                q[i]=Aligned(guide,rest[end]-rest[start],p[end]-p[start]);
            }
        }
        public void Dispose()
        {
            needsRebind=true;
            if(root)Object.Destroy(root);
        }
    }
}
