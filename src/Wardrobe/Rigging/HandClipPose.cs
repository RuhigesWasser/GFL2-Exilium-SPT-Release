using EFT;
using UnityEngine;
using static Gfl2.Destroyer.FirstPersonHandShape;

namespace Gfl2.Destroyer
{
    internal sealed partial class FirstPersonHandPose
    {
        private float inspectMix,raiseMix,changeMix,contactLift,frameLift;
        private bool openedDuringInspection;
        private readonly Quaternion[] clipAngles=new Quaternion[SideCount];
        private void UpdateActionPath()
        {
            initialPadShift=lastPadShift;
            priorInspectionTravel=inspectionTravel;
            priorSweep=sweep;beginPassage=passage;
            startClosure=closure;
            if(motion!=SignatureAction.Inspect || !targets[1].Paired)insideTurn=Quaternion.identity;
            initialInsideTurn=insideTurn;
            priorCrossingSpace=crossingSpace;crossingSpace=0;
            frameLift=contactLift;
            if(inspectMix<.001f)frameLift=contactLift=0;
            float dt=PoseStep;
            float inspect=motion==SignatureAction.Inspect?1:0;
            // Some clips continue after the second hand has returned. Let
            // both wrists recover together at actual contact. At the start
            // of the clip they are still together, so wait for a release.
            if(inspect==0 || !targets[1].Paired)openedDuringInspection=false;
            else
            {
                if(confidence[0]<.28f)openedDuringInspection=true;
                if(openedDuringInspection)
                    inspect*=1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(.06f,.86f,confidence[0]));
            }
            inspectMix=Mathf.MoveTowards(inspectMix,inspect,dt*9f);
            bool raised=player && Gfl2Cast.Is<Player.FirearmController>(player.HandsController, out var c) && c.IsAiming;
            raiseMix=Mathf.MoveTowards(raiseMix,raised?1:0,dt*6f);
            changeMix=Mathf.MoveTowards(changeMix,motion==SignatureAction.Switch?1:0,dt*8f);
        }

        private readonly Vector3[] innerSurface=new Vector3[144];
        private int PadSurface(int first,int step,int count)
        {
            int n=0;
            for(int j=0;j<count;j++)
                foreach(var point in shape.Crease[first+j*step])
                    if(n<innerSurface.Length)innerSurface[n++]=ProbePosition(point);
            return n;
        }
        private float SkinOverlap(int count,SurfacePoint[] outer,Vector3 normal,float radius,out Vector3 lever)
        {
            float largest=0,second=0,r2=radius*radius;
            lever=default;
            foreach(var sample in outer)
            {
                var x=ProbePosition(sample);
                float amount=0;
                for(int j=0;j<count;j++)
                {
                    Vector3 d=innerSurface[j]-x;
                    float a=Vector3.Dot(d,normal);
                    if(a<0 || a>.024f)continue;
                    float side=d.sqrMagnitude-a*a;
                    if(side>r2)continue;
                    amount=Mathf.Max(amount,a*(1-.28f*side/r2));
                }
                if(amount>largest){second=largest;largest=amount;lever=x;}
                else if(amount>second)second=amount;
            }
            return .58f*largest+.42f*second;
        }
        // The open hand can ride over the slide before it takes the
        // supporting grip. The upper pass and the final hold have different
        // anchors. Derive their phases from the live clip, not an equip timer.
        // On a drawn sidearm the two bakes can be separated in the final
        // pose but already meet as the support comes around the primary.
        // Work in the moving grip frame, leaving the controller untouched.
        private float meetingArc;
        private void ClearJoiningHands()
        {
            meetingArc=0;
            var f=targets[1];
            if(!f.Paired || !targets[0].Paired || !HasTwoHandFit() ||
               motion!=SignatureAction.Switch || interacting || !referenceFrame ||
               confidence[1]<.86f || lastGestureBlend>.001f || !driver[10] ||
               !Gfl2Cast.Is<EFT.Player.FirearmController>(player.HandsController, out var controller) ||
               !Gfl2Cast.Is<EFT.Player.FirearmController.SpawnOperation>(controller.CurrentOperation))return;
            float load=confidence[0];
            bool display=activeArt!=null;
            var thumb=driver[10].position-f.Center;
            float lateral=Vector3.Dot(thumb,f.Right);
            float high=Vector3.Dot(thumb,f.Axis);
            float open=1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(.48f,gloveIndex==145?.68f:.85f,load));
            float meet=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.36f,.66f,load))*
                (1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(.82f,1f,load)));
            if(open>.00001f || meet>.00001f)EaseFreeDigits(open,meet);
            if(!display && load<.18f && (gloveIndex==30 || gloveIndex==31 || gloveIndex==32 || gloveIndex==198))
            {
                // A high pinch occupies both sides of the slide. Keep the
                // pinch centred and turn the cuff around it as a unit.
                float clearance=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.023f,.053f,high))*
                      Mathf.SmoothStep(0,1,Mathf.InverseLerp(-.065f,-.010f,lateral))*
                      (1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(.02f,.18f,load)));
                if(clearance>.0001f)
                {
                    if(gloveIndex==198)
                    {
                        var setback=f.Right*(-.004f*clearance);
                        for(int i=Wrist;i<SideCount;i++)p[i]+=setback;
                    }
                    else
                    {
                        var pivot=(p[10]+p[13])*.5f;
                        var ray=p[Wrist]-pivot;
                        var turn=Quaternion.FromToRotation(ray,ray+clearance*(-.005f*f.Right+.008f*f.Axis-.004f*f.Across));
                        for(int i=Wrist;i<SideCount;i++)
                        {
                            p[i]=pivot+turn*(p[i]-pivot);
                            q[i]=turn*q[i];
                        }
                    }
                }
            }
            float approach=display?Mathf.Sqrt(Mathf.SmoothStep(0,1,Mathf.InverseLerp(.014f,.359f,load))):
                 Mathf.SmoothStep(0,1,Mathf.InverseLerp(.035f,.385f,load));
            meetingArc=approach*(1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(.735f,1,load)));
            var offset=Vector3.zero;
            if(display)
            {
                // A narrow grip gives these two palms enough room on the
                // original arc. A wider sweep would put the thumb across it.
                if(gloveIndex!=0 && gloveIndex!=200)
                    offset=meetingArc*(-.0074f*f.Right-.0034f*f.Axis+.0074f*f.Across);
                if(gloveIndex==45)
                {
                    float exit=Mathf.SmoothStep(0,1,Mathf.InverseLerp(-.030f,-.045f,lateral))*
                        Mathf.SmoothStep(0,1,Mathf.InverseLerp(.79f,.99f,load));
                    offset+=exit*(-.0035f*f.Right+.0035f*f.Across);
                }
            }
            else offset=meetingArc*(-.0064f*f.Right-.0021f*f.Axis+(gloveIndex==115?.0097f:.0064f)*f.Across);
            if(offset.sqrMagnitude>1e-12f)for(int i=Wrist;i<SideCount;i++)p[i]+=offset;
        }

        // Calibrated knuckle opening for free digits beside the slide.
        // Both components are in degrees. Rotate all three phalanges
        // together. Nothing persists into a stationary grip.
        private void EaseFreeDigits(float open,float meet)
        {
            var lateral=p[11]-p[20];
            void Turn(int first,float side,float depth,float phase)
            {
                if(phase<=.00001f || !shape.CanBend[first])return;
                var ray=(p[first+2]-p[first]).normalized;
                var a=Vector3.Cross(ray,lateral).normalized;
                var axis=side*a+depth*Vector3.Cross(ray,a);
                float degrees=axis.magnitude*phase;
                if(degrees<.0001f)return;
                var turn=Quaternion.AngleAxis(degrees,axis.normalized);
                for(int k=first;k<first+3;k++)
                {
                    q[k]=turn*q[k];
                    if(k>first)p[k]=p[first]+turn*(p[k]-p[first]);
                }
            }
            switch(gloveIndex)
            {
                case 22:
                    Turn(14,-0.4f,0f,meet);
                    Turn(17,-0.45f,0f,meet);
                    Turn(20,-1.125f,0f,meet);
                    break;
                case 33:
                    Turn(14,-0.4f,0f,open);
                    Turn(17,-0.45f,0f,open);
                    Turn(20,-1.125f,0f,open);
                    break;
                case 49:
                    Turn(14,-0.4f,0f,open);
                    Turn(17,-0.45f,0f,open);
                    Turn(20,-1.125f,0f,open);
                    break;
                case 59:
                    Turn(11,10.69f,1.03f,open);
                    Turn(14,1.57f,0.65f,open);
                    Turn(17,-1.09f,-0.34f,open);
                    Turn(20,-11.51f,-0.8f,open);
                    break;
                case 60:
                    Turn(11,3.3f,0f,open);
                    Turn(14,3.3f,0f,open);
                    Turn(17,0f,1f,open);
                    Turn(20,-4.35f,0f,open);
                    break;
                case 65:
                    Turn(11,0.48f,-0.37f,open);
                    Turn(14,0.2f,-0.7f,open);
                    Turn(17,1.4f,-0.05f,open);
                    Turn(20,-1.68f,-0.58f,open);
                    break;
                case 68:
                    Turn(11,0.45f,0f,open);
                    Turn(14,0.45f,0f,open);
                    Turn(20,-1.275f,0f,open);
                    break;
                case 80:
                    Turn(14,-0.4f,0f,open);
                    Turn(17,-0.45f,0f,open);
                    Turn(20,-1.125f,0f,open);
                    break;
                case 86:
                    Turn(14,-0.4f,0f,open);
                    Turn(17,-0.45f,0f,open);
                    Turn(20,-1.125f,0f,open);
                    break;
                case 87:
                    Turn(14,-0.4f,0f,open);
                    Turn(17,-0.45f,0f,open);
                    Turn(20,-1.125f,0f,open);
                    break;
                case 91:
                    Turn(11,0.45f,0f,open);
                    Turn(14,0.45f,0f,open);
                    Turn(20,-1.275f,0f,open);
                    break;
                case 92:
                    Turn(14,0.9f,0f,open);
                    Turn(17,-0.87f,0f,open);
                    Turn(20,-0.08f,0f,open);
                    break;
                case 93:
                    Turn(11,1.08f,0f,open);
                    Turn(14,2f,0f,open);
                    Turn(17,-1.38f,0f,open);
                    Turn(20,-6f,0f,open);
                    break;
                case 105:
                    Turn(14,0.9f,0f,open);
                    Turn(17,-0.87f,0f,open);
                    Turn(20,-1.08f,0f,open);
                    break;
                case 124:
                    Turn(14,0.6f,0f,open);
                    Turn(17,-0.45f,0f,open);
                    Turn(20,-0.125f,0f,open);
                    break;
                case 143:
                    Turn(11,-0.125f,0f,meet);
                    Turn(20,-2.25f,0f,meet);
                    break;
                case 144:
                    Turn(11,-1.47f,-1.48f,meet);
                    Turn(14,-1.03f,-0.81f,meet);
                    Turn(17,2.51f,-0.61f,meet);
                    Turn(20,-3.18f,-1.09f,meet);
                    break;
                case 145:
                    Turn(14,0.75f,0f,open);
                    Turn(17,-0.345f,0f,open);
                    Turn(20,-1.5f,0f,open);
                    Turn(11,-0.34f,0.72f,meet);
                    Turn(14,0.29f,1.36f,meet);
                    Turn(17,1.29f,1.83f,meet);
                    Turn(20,-0.16f,-1.81f,meet);
                    break;
                case 148:
                    Turn(17,0.825f,0f,meet);
                    Turn(20,-2.5f,0f,meet);
                    break;
                case 167:
                    Turn(17,0.495f,0f,open);
                    Turn(20,-1.5f,0f,open);
                    break;
                case 172:
                    Turn(14,1.5f,0f,open);
                    Turn(17,-1.45f,0f,open);
                    Turn(20,-0.8f,0f,open);
                    break;
                case 176:
                    Turn(11,1.55f,0f,open);
                    Turn(14,2.55f,0f,open);
                    Turn(20,-4.225f,0f,open);
                    break;
                case 200:
                    Turn(14,0.6f,0f,open);
                    Turn(17,-0.45f,0f,open);
                    Turn(20,-1.125f,0f,open);
                    break;
            }
        }

        // A rigid forearm angle, with the palm kept on the exact grip.
        private void ClearPairedSleeve(int start)
        {
            int side=start==0?0:1;
            if(!targets[side].Paired || !targets[1].Paired || !HasTwoHandFit())return;
            float degrees=0;
            if(activeArt!=null && side==0)
            {
                if(gloveIndex==75)degrees=1f;
                else if(gloveIndex==195)degrees=2.5f;
            }
            else if(activeArt==null && side==1)
            {
                if(gloveIndex==97)degrees=-2.5f;
                else if(gloveIndex==125)degrees=-6f;
            }
            if(degrees==0)return;
            float contact=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.48f,.995f,confidence[side]));
            if(side==0)contact*=1-lastGestureBlend;
            if(contact<.0001f)return;
            var angle=Quaternion.AngleAxis(degrees*contact,targets[1].Axis);
            var wrist=p[start+Wrist];
            var delta=angle*(p[start+Elbow]-wrist)-(p[start+Elbow]-wrist);
            for(int i=start;i<start+Elbow;i++)p[i]+=delta;
            for(int i=start+Elbow;i<start+Wrist;i++)
            {
                p[i]=wrist+angle*(p[i]-wrist);
                q[i]=angle*q[i];
            }
        }

        private void FollowPairedDraw()
        {
            var grip=targets[1];
            if(!grip.Paired || !targets[0].Paired || !HasTwoHandFit() ||
               motion!=SignatureAction.Switch || interacting || !referenceFrame ||
               confidence[1]<.86f || lastGestureBlend>.001f ||
               !Gfl2Cast.Is<EFT.Player.FirearmController>(player.HandsController, out var controller) ||
               !Gfl2Cast.Is<EFT.Player.FirearmController.SpawnOperation>(controller.CurrentOperation))return;
            float load=confidence[0];
            if(load>.99999f)return;
            if(activeArt!=null && load>.045f)
            {
                // Open an arc around the primary knuckles. Returning the
                // support palm directly to the grip crosses the curled
                // middle finger, even when both end poses are clear.
                float spread=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.045f,.49f,load))*
                    (1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(.55f,1,load)));
                float web=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.15f,.47f,load))*
                    (1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(.63f,.93f,load)));
                float width=Mathf.Clamp(grip.Horizontal/.0128f,.88f,1.16f);
                // A return from the slide starts below the grip. The
                // supporting thumb must clear the already curled hand.
                float below=driver[10]?Vector3.Dot(driver[10].position-grip.Center,grip.Axis):0;
                float reach=Mathf.SmoothStep(0,1,Mathf.InverseLerp(-.004f,-.024f,below));
                var margin=(-(.007f+.006f*reach)*grip.Right+.003f*grip.Axis+.0065f*grip.Across)*(spread*width);
                for(int j=Wrist;j<SideCount;j++)p[j]+=margin;
                SwingDigit(8,p[10]-p[8],-grip.Right-5*grip.Across,5.1f*web*width);
                float around=reach*Mathf.SmoothStep(0,1,Mathf.InverseLerp(.22f,.53f,load))*
                    (1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(.69f,.965f,load)));
                SwingDigit(8,p[10]-p[8],-grip.Right,7f*around);
            }
            if(load>=.65f || !driver[10] || !driver[13])return;
            var baseThumb=driver[10].position;
            var baseIndex=driver[13].position;
            var direction=baseThumb-baseIndex;
            var offset=baseThumb-grip.Center;
            var height=Mathf.Min(Vector3.Dot(offset,grip.Axis),Vector3.Dot(baseIndex-grip.Center,grip.Axis));
            float contact=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.016f,.049f,height))*
                Mathf.SmoothStep(0,1,Mathf.InverseLerp(-.024f,.026f,Vector3.Dot(direction,grip.Right)))*
                Mathf.SmoothStep(0,1,Mathf.InverseLerp(-.133f,-.038f,Vector3.Dot(offset,grip.Right)))*
                Mathf.SmoothStep(0,1,Mathf.InverseLerp(-.099f,-.052f,Vector3.Dot(offset,grip.Across)))*
                (1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(.05f,.65f,load)));
            // The stock and display can release at different instants.
            // Continue the display's own arc after the stock grip lets go.
            if(contact<.0001f)
            {
                if(activeArt!=null)AlignSlide(grip,baseThumb,baseIndex);
                return;
            }
            // Maintain the opposing contact across the top of the receiver.
            // Grip thickness includes the sight, which the original hand
            // already cleared before the different wrist lengths were applied.
            SwingDigit(11,p[13]-p[11],p[11]-p[14],5.8f*contact);
            var arc=Quaternion.RotateTowards(Quaternion.identity,
                Quaternion.FromToRotation(p[10]-p[13],direction),28*contact);
            var pivot=(p[10]+p[13])*.5f;
            var center=(baseThumb+baseIndex)*.5f;
            float size=Mathf.Clamp(grip.Horizontal/.0162f,.8f,1.18f);
            var room=(-.004f*grip.Right+.026f*grip.Axis-.012f*grip.Across)*size;
            var shift=Vector3.ClampMagnitude(center-pivot+room,.042f)*contact;
            for(int i=Wrist;i<SideCount;i++)
            {
                p[i]=pivot+shift+arc*(p[i]-pivot);
                q[i]=arc*q[i];
            }
            SwingDigit(8,p[10]-p[8],-grip.Axis,4*contact);
            if(activeArt!=null)AlignSlide(grip,baseThumb,baseIndex);
        }

        // The displayed upper surface can be shorter, taller, or further
        // forward than the native one. Carry the whole support hand to
        // the measured surface. Keep the grip hand on its own animation.
        private void AlignSlide(HandSurface f,Vector3 thumb,Vector3 finger)
        {
            var relative=thumb-f.Center;
            float phase=Mathf.SmoothStep(0,1,Mathf.InverseLerp(-.214f,-.015f,Vector3.Dot(relative,f.Right)))*
                Mathf.SmoothStep(0,1,Mathf.InverseLerp(.016f,.071f,Vector3.Dot(relative,f.Axis)))*
                Mathf.SmoothStep(0,1,Mathf.InverseLerp(-.072f,.006f,Vector3.Dot(thumb-finger,f.Right)))*
                Mathf.SmoothStep(0,1,Mathf.InverseLerp(-.169f,-.087f,Vector3.Dot(relative,f.Across)));
            if(phase<.0001f)return;
            // The display can retain the pinch longer than the native
            // slide, including the last few millimetres of travel.
            SwingDigit(11,p[13]-p[11],p[11]-p[14],2.1f*phase);
            // As the thumb drops and the index lifts the native pinch
            // has already started to open. Share the release over this
            // motion instead of waiting until both fingertips have left.
            float opening=Vector3.Dot(finger-thumb,f.Axis);
            phase*=1-.72f*Mathf.SmoothStep(0,1,Mathf.InverseLerp(.012f,.050f,opening));
            float pull,slope,rise;
            Vector3 slot;
            switch(activeArt.GripVisual)
            {
                case "BastiR01_WL":slot=new Vector3(-0.002483f,0.094332f,0.001078f);pull=0.007000f;slope=63.000000f;rise=-0.220000f;break;
                case "BastiSR01_WL":slot=new Vector3(-0.003537f,0.090593f,-0.002823f);pull=0.007000f;slope=63.000000f;rise=-0.220000f;break;
                case "BastiSSR01_WL":slot=new Vector3(-0.001696f,0.072194f,-0.007550f);pull=0.007000f;slope=30.000000f;rise=-0.200000f;break;
                case "BpHRssr001_WL":slot=new Vector3(-0.000355f,0.083622f,-0.000662f);pull=0.007000f;slope=55.000000f;rise=-0.120000f;break;
                case "ColphneDoppelgaengerSSR01_WL":slot=new Vector3(-0.001868f,0.082436f,0.006875f);pull=0.007000f;slope=63.000000f;rise=-0.120000f;break;
                case "ColphneR01_WL":slot=new Vector3(-0.003155f,0.078045f,0.008534f);pull=0.007000f;slope=63.000000f;rise=0.000000f;break;
                case "ColphneSR01_WL":slot=new Vector3(-0.004130f,0.078123f,0.010568f);pull=0.012000f;slope=63.000000f;rise=0.000000f;break;
                case "EaglettaR01_WL":slot=new Vector3(-0.002182f,0.086728f,0.010816f);pull=0.007000f;slope=55.000000f;rise=-0.120000f;break;
                case "EaglettaSR01_WL":slot=new Vector3(-0.003163f,0.083789f,0.003576f);pull=0.007000f;slope=60.000000f;rise=-0.220000f;break;
                case "EaglettaSSR01_WL":slot=new Vector3(-0.003802f,0.073327f,0.008012f);pull=0.007000f;slope=63.000000f;rise=-0.120000f;break;
                case "FayeR01_WL":slot=new Vector3(-0.001733f,0.082672f,0.009936f);pull=0.007000f;slope=60.000000f;rise=-0.120000f;break;
                case "FayeSR01_WL":slot=new Vector3(-0.000803f,0.088606f,0.012289f);pull=0.007000f;slope=60.000000f;rise=-0.120000f;break;
                case "FayeSSR01_WL":slot=new Vector3(-0.000440f,0.087117f,0.010651f);pull=0.007000f;slope=63.000000f;rise=-0.220000f;break;
                case "FlorenceR01_WL":slot=new Vector3(-0.004409f,0.084229f,0.004770f);pull=0.007000f;slope=63.000000f;rise=-0.120000f;break;
                case "FlorenceSR01_WL":slot=new Vector3(-0.004000f,0.079000f,0.000000f);pull=0.009000f;slope=60.000000f;rise=-0.140000f;break;
                case "FlorenceSSR01_WL":slot=new Vector3(-0.000298f,0.078696f,0.002377f);pull=0.007000f;slope=60.000000f;rise=-0.220000f;break;
                case "HR_SR_Cla_A001_WL":slot=new Vector3(-0.002340f,0.086692f,0.008742f);pull=0.007000f;slope=63.000000f;rise=-0.220000f;break;
                case "HR_SR_Cla_B020_WL":slot=new Vector3(-0.005519f,0.081985f,0.008463f);pull=0.007000f;slope=63.000000f;rise=0.000000f;break;
                case "HR_SR_Cla_B028_WL":slot=new Vector3(0.004385f,0.075301f,0.012657f);pull=0.016000f;slope=55.000000f;rise=0.000000f;break;
                case "HR_SR_Cla_B032_WL":slot=new Vector3(-0.001954f,0.093657f,0.000530f);pull=0.007000f;slope=60.000000f;rise=-0.220000f;break;
                case "HR_SR_Cla_B043_WL":slot=new Vector3(-0.005815f,0.083753f,0.004309f);pull=0.007000f;slope=63.000000f;rise=-0.120000f;break;
                case "HR_SR_Cla_C005_WL":slot=new Vector3(-0.000270f,0.080257f,0.001238f);pull=0.007000f;slope=60.000000f;rise=-0.220000f;break;
                case "HR_SR_Cla_C012_WL":slot=new Vector3(0.002226f,0.090080f,0.012820f);pull=0.007000f;slope=55.000000f;rise=-0.120000f;break;
                case "HR_SR_Cla_D013_WL":slot=new Vector3(-0.001098f,0.097236f,0.029354f);pull=0.010000f;slope=46.000000f;rise=-0.350000f;break;
                case "HR_SR_Cla_D027_WL":slot=new Vector3(-0.010078f,0.075908f,0.021978f);pull=0.007000f;slope=47.000000f;rise=-0.220000f;break;
                case "HR_SR_Cla_S101_WL":slot=new Vector3(-0.005199f,0.120838f,-0.031238f);pull=0.014000f;slope=30.000000f;rise=-0.350000f;break;
                case "HR_SSR_Cla_Basti_WL":slot=new Vector3(-0.004164f,0.091392f,0.001683f);pull=0.007000f;slope=60.000000f;rise=-0.120000f;break;
                case "HR_SSR_Cla_Colphne_WL":slot=new Vector3(-0.000766f,0.079143f,0.001190f);pull=0.007000f;slope=60.000000f;rise=-0.200000f;break;
                case "HR_SSR_Cla_Eagletta_WL":slot=new Vector3(0.003243f,0.093865f,0.013364f);pull=0.012000f;slope=63.000000f;rise=-0.220000f;break;
                case "HR_SSR_Cla_Faye_WL":slot=new Vector3(-0.002112f,0.084747f,0.012183f);pull=0.007000f;slope=55.000000f;rise=0.000000f;break;
                case "HR_SSR_Cla_Florence_WL":slot=new Vector3(-0.003047f,0.083788f,0.005117f);pull=0.007000f;slope=55.000000f;rise=-0.120000f;break;
                case "HR_SSR_Cla_Ksenia_WL":slot=new Vector3(-0.002037f,0.072094f,0.001694f);pull=0.007000f;slope=53.000000f;rise=-0.200000f;break;
                case "HR_SSR_Cla_Nagant_WL":slot=new Vector3(-0.004487f,0.085884f,0.016366f);pull=0.007000f;slope=63.000000f;rise=-0.220000f;break;
                case "HR_SSR_Cla_S002_WL":slot=new Vector3(-0.003846f,0.079412f,0.001060f);pull=0.012000f;slope=60.000000f;rise=-0.120000f;break;
                case "HR_SSR_Cla_Welrod_WL":slot=new Vector3(-0.004768f,0.063070f,-0.000103f);pull=0.007000f;slope=63.000000f;rise=0.000000f;break;
                case "KseniaR01_WL":slot=new Vector3(0.003577f,0.088766f,0.009355f);pull=0.007000f;slope=60.000000f;rise=-0.220000f;break;
                case "KseniaSR01_WL":slot=new Vector3(-0.002707f,0.082209f,0.010871f);pull=0.007000f;slope=55.000000f;rise=0.000000f;break;
                case "NagantR01_WL":slot=new Vector3(0.002179f,0.089806f,0.022739f);pull=0.007000f;slope=60.000000f;rise=-0.220000f;break;
                case "NagantSR01_WL":slot=new Vector3(0.004902f,0.091637f,0.018027f);pull=0.007000f;slope=60.000000f;rise=-0.350000f;break;
                case "WelrodR01_WL":slot=new Vector3(-0.002206f,0.066018f,-0.002933f);pull=0.007000f;slope=60.000000f;rise=-0.120000f;break;
                case "WelrodSR01_WL":slot=new Vector3(0.002394f,0.070720f,0.009834f);pull=0.012000f;slope=47.000000f;rise=0.000000f;break;
                case "WelrodSSR01_WL":slot=new Vector3(-0.005138f,0.062743f,0.000775f);pull=0.007000f;slope=63.000000f;rise=0.000000f;break;
                default:return;
            }
            float stroke=Mathf.SmoothStep(0,1,Mathf.InverseLerp(-.007f,-.048f,Vector3.Dot(finger-f.Center,f.Across)));
            var goal=f.Center+f.Right*slot.x+f.Axis*(slot.y-.004f*stroke)+f.Across*(slot.z-pull*stroke);
            var pivot=(p[10]+p[13])*.5f;
            float yaw=slope*Mathf.Deg2Rad;
            var line=f.Right*Mathf.Cos(yaw)+f.Axis*rise-f.Across*Mathf.Sin(yaw);
            var rotation=Quaternion.RotateTowards(Quaternion.identity,Quaternion.FromToRotation(p[10]-p[13],line),28);
            var turn=Quaternion.Slerp(Quaternion.identity,rotation,phase);
            var motionOffset=Vector3.ClampMagnitude(goal-pivot,.120f)*phase;
            for(int j=Wrist;j<SideCount;j++)
            {
                p[j]=pivot+motionOffset+turn*(p[j]-pivot);
                q[j]=turn*q[j];
            }
        }
        private void SwingDigit(int first,Vector3 ray,Vector3 toward,float angle)
        {
            var axis=Vector3.Cross(ray,toward);
            if(angle<.0001f || axis.sqrMagnitude<1e-12f || !shape.CanBend[first])return;
            var change=Quaternion.AngleAxis(angle,axis.normalized);
            for(int i=first;i<=first+2;i++)
            {
                q[i]=change*q[i];
                if(i>first)p[i]=p[first]+change*(p[i]-p[first]);
            }
        }

        private Vector3 startClosure,closure;
        private void SeparateInspectionPads()
        {
            var surface=targets[1];
            if(!surface.Paired || !targets[0].Paired || lastGestureBlend>.01f ||
                confidence[1]<.65f || !referenceFrame)
            {closure=default;return;}
            // The first turn can squeeze the same two pads as the later
            // return. In both directions the hand may still have full
            // contact weight. Sample the actual interpolated skin here.
            Vector3 shift=default;
            if(motion==SignatureAction.Inspect && confidence[0]>.12f &&
               (p[39]-p[9]).sqrMagnitude<.0036f)
            {
                var outer=shape.Crease[9];
                int count=PadSurface(39,1,1);
                if(count>0 && outer.Length>0)
                {
                    var a=Vector3.zero;var b=Vector3.zero;
                    for(int i=0;i<count;i++)b+=innerSurface[i]-p[39];
                    foreach(var sample in outer)a+=ProbePosition(sample)-p[9];
                    var axis=(p[9]+a/outer.Length)-(p[39]+b/count);
                    if(axis.sqrMagnitude>.00001f && axis.sqrMagnitude<.002f)
                    {
                        axis.Normalize();
                        float penetration=SkinOverlap(count,outer,axis,.0045f,out _);
                        float room=Mathf.Clamp(penetration-.00155f,0,.006f);
                        var away=(axis-.42f*surface.Right).normalized;
                        shift=Quaternion.Inverse(referenceFrame.rotation)*away*room;
                    }
                }
            }
            closure=Vector3.MoveTowards(startClosure,shift,PoseStep*.145f);
            if(closure.sqrMagnitude<.00000001f)return;
            var move=referenceFrame.rotation*closure;
            for(int i=Wrist;i<SideCount;i++)p[i]+=move;
        }

        private float lastPadShift,initialPadShift;
        private void SeparateMovingPalms(float hold,float mix)
        {
            if(confidence[1]<.65f)return;
            var normal=Vector3.Cross(p[14]-p[7],p[11]-p[20]).normalized;
            float toe=0,cover=0;
            Vector3 hinge=default;
            if(hold>.03f)
            {
                int n=PadSurface(39,3,3);
                float a=SkinOverlap(n,shape.Crease[8],normal,.0044f,out var p0);
                float b=SkinOverlap(n,shape.Crease[9],normal,.0044f,out var p1);
                toe=Mathf.Max(a,b);hinge=a>b?p0:p1;
            }
            if(hold<.97f)
                cover=SkinOverlap(PadSurface(33,1,1),shape.Web[0],normal,.0044f,out _);
            float desired=Mathf.Min(.018f,Mathf.Lerp(cover*1.10f,toe*.81f,hold))*mix;
            float travel=PoseStep*.26f;
            lastPadShift=Mathf.MoveTowards(initialPadShift,desired,travel);
            var move=normal*(lastPadShift*mix);
            for(int k=Wrist;k<SideCount;k++)p[k]+=move;
            if(toe>.0008f && hold>.01f)
            {
                float remaining=Mathf.Clamp(toe-lastPadShift,0,.012f)*hold*mix;
                var oldTip=p[10]+q[10]*shape.FingerAxis[10];
                Turn(8,10,hinge+move,normal*remaining,14);
                var newTip=p[10]+q[10]*shape.FingerAxis[10];
                Turn(9,10,newTip,.48f*(oldTip-newTip),9);
            }
        }

        // Input pose and display may pivot in different places. Re-express
        // the live inspection in the visible model's own reference frame.
        private Quaternion mappedPose;
        private bool MapDisplayPose(int s,ref Vector3 origin)
        {
            var to=targets[1];
            if(!referenceFrame || !nativePivots[1] || nativeLocal[1].Horizontal<.0001f ||
               !to.Column || to.Horizontal<.001f)return false;
            var from=FromNative(nativeLocal[1],nativePivots[1]);
            if(sections[1]!=null)from=sections[1].Fit(from);
            var src=Quaternion.LookRotation(from.Across,from.Axis);
            var dst=Quaternion.LookRotation(to.Across,to.Axis);
            if(to.Paired)
            {
                // The sloping contact surface is distinct from the visible
                // shell axes. A large tilt used twice would flatten the
                // fingers into a horizontal line during the raised view.
                float correction=shape.Proportions.Unroll*(1-Mathf.SmoothStep(0,1,inspectMix));
                dst=Quaternion.Slerp(dst,to.Presentation,correction);
            }
            var r=mappedPose=dst*Quaternion.Inverse(src);
            var relative=r*(origin-from.Center);
            if(relative.sqrMagnitude>.96f)return false;
            origin=to.Center+relative;
            if(to.Paired)
            {
                origin+=to.Right*((s==0?-1:1)*Mathf.Clamp(to.Horizontal-from.Horizontal,-.006f,.008f));
                origin-=to.Across*Mathf.Clamp(to.Vertical-from.Vertical,-.008f,.008f)*.48f;
                origin-=to.Presentation*Vector3.up*(.005f*(1-inspectMix));
            }
            for(int i=Wrist;i<SideCount;i++)clipAngles[i]=r*clipAngles[i];
            return true;
        }

        // Close the inner fingers before the outer hand wraps around them.
        // A narrow display allows more bend. The longest middle phalanx
        // needs the largest share of the rotation at the tip.
        private void NestFingers(float amount,bool visual)
        {
            if(amount<.001f)return;
            float length=Vector3.Distance(shape.Rest[37],shape.Rest[30]);
            float ratio=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.079f,.086f,length));
            if(ratio<.001f)return;
            var f=targets[1];
            float narrow=visual?Mathf.InverseLerp(.0162f,.0128f,f.Horizontal):0;
            if(shape.Proportions.Arm==9 || shape.Proportions.Arm==13 || shape.Proportions.Arm==14)
            {
                // Only advance an outside wrist that still sits wide after
                // allowing for the thickness of this glove.
                var up=visual?f.Presentation*Vector3.up:f.Axis;
                float gap=-Vector3.Dot(p[8]-f.Center,f.Right)-(.029f+.45f*(f.Horizontal-.016f));
                float turn=Mathf.Clamp(gap*780,0,5)*amount;
                var adjust=Quaternion.AngleAxis(-turn,up);
                p[7]=p[14]+adjust*(p[7]-p[14]);
                q[7]=adjust*q[7];RebuildFingers(0);
            }
            float first=-1f,tip=19f+12f*narrow;
            if(shape.Proportions.Arm==6)
            {
                first=3f+6f*narrow;
                tip=18f+9f*narrow;
                Turn(11,13,p[13]+q[13]*shape.FingerAxis[13],f.Across*(.0025f*amount),4f*amount);
            }
            else if(shape.Proportions.Arm==15 || shape.Proportions.Arm==16)
            {
                first=-2f+14f*narrow;
                tip=32f+3f*narrow;
            }
            var before=Quaternion.AngleAxis(-first*ratio*amount,f.Axis);
            var end=Quaternion.AngleAxis(-tip*ratio*amount,f.Axis);
            q[38]=before*q[38];
            q[39]=end*q[39];
            p[39]=p[38]+q[38]*shape.FingerAxis[38];
            if(shape.Proportions.Arm==15 || shape.Proportions.Arm==16)
            {
                // Thick gloves can also meet under the outside fingertip.
                var tipPoint=p[36]+q[36]*shape.FingerAxis[36];
                float reach=shape.Proportions.Arm==16?1.7f:1;
                Turn(35,36,tipPoint,(f.Axis*.0040f+f.Across*.0030f)*(amount*reach),11f*amount);
                q[42]=Quaternion.AngleAxis(-(6f+narrow*12f)*amount,f.Axis)*q[42];
                Turn(11,13,p[13]+q[13]*shape.FingerAxis[13],f.Across*(.0031f*amount),4f*amount);
            }
        }

        // Transport an approved bend as a single curve, in display space.
        // Scale only the reach calculation by the avatar's own segment
        // lengths. The approach ray leaves the finger free to settle at
        // its natural depth, even for the largest hand profile.
        private void LayerThumb(int s,float hold,bool visual)
        {
            if(hold<.001f)return;
            float strength=hold*(visual?1:shape.Proportions.ThumbBlend);
            if(s!=0 && strength<.001f)return;
            var f=targets[1];
            var basis=visual?f.Presentation:Quaternion.LookRotation(f.Across,f.Axis);
            var side=basis*Vector3.right;var up=basis*Vector3.up;var forward=basis*Vector3.forward;
            float size=Mathf.InverseLerp(.0452f,.060f,Vector3.Distance(shape.Rest[s+11],shape.Rest[s+20]));
            float width=Mathf.Clamp(f.Horizontal-.0162f,-.0012f,.010f);
            float x=(s==0?-.0224f:-.0209f)-size*.0055f-width;
            float y=(s==0?.0219f:.0240f)+size*.0015f-(visual?.006f:0);
            if(s!=0)
            {
                float ease=visual?1:Mathf.InverseLerp(.047f,.060f,Vector3.Distance(shape.Rest[s+11],shape.Rest[s+20]))*.55f;
                x-=(.00175f+.0022f*size)*ease;
                y+=.0031f*ease;
            }
            else if(visual)
            {
                if(shape.Proportions.Arm==7){x-=.0022f;y-=.0026f;}
                else if(shape.Proportions.Arm==4)y-=.0014f;
            }
            if(s==0 && shape.Proportions.Arm==15)y+=.002f;
            if(s==0 && shape.Proportions.Arm==16){x-=.0014f;y+=.0007f;}
            var aim=f.Center+x*side+y*up;
            var ray=(forward-.08f*side-.231f*up).normalized;
            int start=s+Digits,end=s+10;
            var cap=shape.ThumbSurface[s/SideCount];
            if(cap.sqrMagnitude<1e-6f)return;
            if(s==0 && !visual && shape.Proportions.ThumbBlend==0)
            {
                // The same short arm can have a much thicker gauntlet.
                // Leave a matching silhouette untouched.
                var miss=Vector3.ProjectOnPlane(p[end]+q[end]*cap-aim,ray).magnitude;
                strength=hold*.52f*Mathf.SmoothStep(0,1,Mathf.InverseLerp(.005f,.014f,miss));
                if(strength<.001f)return;
            }
            var a=basis*(s==0?new Vector3(.1151f,.7652f,.6335f):new Vector3(-.8417f,.4458f,.3046f));
            var b=basis*(s==0?new Vector3(.0851f,.5614f,.8232f):new Vector3(-.7743f,.4145f,.4782f));
            var c=basis*(s==0?new Vector3(-.3081f,.3755f,.8741f):new Vector3(-.4963f,.3277f,.8039f));
            if(s==0)
            {
                // With a long inside finger the crossing is further
                // forward. Keep the outer joint on the outside of its pad.
                float length=Vector3.Distance(shape.Rest[7],shape.Rest[14]);
                float cross=(shape.Proportions.Arm==6?.95f:.88f)*Mathf.SmoothStep(0,1,Mathf.InverseLerp(.077f,.087f,length));
                a=Vector3.Slerp(a,basis*new Vector3(-.146f,.783f,.605f),cross);
                b=Vector3.Slerp(b,basis*new Vector3(.139f,.554f,.820f),cross);
                c=Vector3.Slerp(c,basis*new Vector3(.208f,.369f,.906f),cross);
            }
            else
            {
                // Use a gentler terminal bend on a long thumb. Its last bone
                // extends further past the joint and into the visible pad.
                c=Vector3.Slerp(c,basis*new Vector3(-.665f,.309f,.680f),size*(shape.Proportions.Arm==16?.30f:.89f));
            }
            var span=a*shape.FingerAxis[start].magnitude+b*shape.FingerAxis[start+1].magnitude+c*cap.magnitude;
            var offset=Vector3.ProjectOnPlane(aim-p[start],ray);
            var arc=offset+Mathf.Sqrt(Mathf.Max(0,span.sqrMagnitude-offset.sqrMagnitude))*ray;
            if(arc.sqrMagnitude<1e-7f)return;
            var align=Quaternion.RotateTowards(Quaternion.identity,Quaternion.FromToRotation(span,arc),32f);
            for(int k=start;k<=end;k++)
            {
                var desired=align*(k==start?a:k==end?c:b);
                var segment=k==end?cap:shape.FingerAxis[k];
                var turn=Quaternion.RotateTowards(Quaternion.identity,Quaternion.FromToRotation(q[k]*segment,desired),45f);
                q[k]=Quaternion.Slerp(Quaternion.identity,turn,strength)*q[k];
                if(k<end)p[k+1]=p[k]+q[k]*segment;
            }
        }

        // The larger palm with the shorter first thumb segment needs
        // extra wrist rotation on sloped compact displays. Rotate the
        // wrist about the middle knuckle before the forearm is solved.
        private void RollInsidePalm(float weight)
        {
            if(shape.Proportions.Arm!=10 || weight<.001f)return;
            var f=targets[1];
            float w=Mathf.Lerp(.85f,1,Mathf.SmoothStep(0,1,raiseMix))*weight;
            if(w<.001f)return;
            var first=p[32]-f.Axis*(.0064f*w);
            var second=p[33]-f.Axis*(.0033f*w);
            var tip=p[33]+q[33]*shape.ThumbSurface[1]-f.Axis*(.0016f*w);
            var turn=Quaternion.AngleAxis(-10f*w,f.Right);
            p[30]=p[37]+turn*(p[30]-p[37]);
            q[30]=turn*q[30];
            RebuildFingers(SideCount);
            GuideThumb(SideCount+Digits,first,second,tip);
        }

        // During a compact inspection the outside thumb crosses the inside
        // fingertips on the way back. Keep it outside their moving envelope
        // until the original clip has handed the motion back to both hands.
        private float crossingSpace,priorCrossingSpace;
        private void GuideHandCrossing(HandSurface f)
        {
            if((inspectMix<.001f && !openedDuringInspection && priorCrossingSpace<.0001f) ||
               confidence[1]<.65f || lastGestureBlend>.001f)return;
            float width=Vector3.Distance(shape.Rest[11],shape.Rest[20]);
            var delta=p[39]-p[9];
            float proximity=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.065f,.043f,delta.magnitude));
            float phase=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.1f,.68f,inspectMix));
            float gap=.525f*width-Vector3.Dot(delta,f.Right);
            float space=Mathf.Clamp(gap,0,.026f)*proximity*phase;
            if(openedDuringInspection)
            {
                // Some clips bring the outside wrist several centimetres
                // past its stationary position before the animation ends.
                float overlap=.42f*width+Vector3.Dot(p[7]-f.Center,f.Right);
                space=Mathf.Max(space,Mathf.Clamp(overlap,0,.022f)*Mathf.SmoothStep(0,1,confidence[0]));
            }
            float rate=PoseStep*.16f;
            crossingSpace=Mathf.Max(space,priorCrossingSpace-rate);
            Vector3 travel=-f.Right*crossingSpace;
            // While open, also test the other thumb against the moving
            // palm plane. There is no contact outside the palm outline.
            var along=p[14]-p[7];
            var normal=Vector3.Cross(along,p[11]-p[20]).normalized;
            var cap=p[33]+q[33]*shape.ThumbSurface[1]-p[7];
            float u=Vector3.Dot(cap,along)/Mathf.Max(.00001f,along.sqrMagnitude);
            if(u>0 && u<1.18f)
            {
                float side=Mathf.Abs(Vector3.Dot(cap,Vector3.Cross(normal,along.normalized)));
                float inside=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.63f,.40f,side/width));
                inside*=Mathf.SmoothStep(0,1,Mathf.InverseLerp(1.18f,.9f,u));
                float lift=Mathf.Clamp(.45f*width+Vector3.Dot(cap,normal),0,.008f);
                travel+=normal*(lift*inside*phase*(1-confidence[0]));
            }
            for(int k=Wrist;k<SideCount;k++)p[k]+=travel;
        }


        // During a raised two-hand pose the longer hand can leave a gap
        // between the palms while its fingertips are still in contact.
        // Carry the wrist around the middle knuckle, then guide each thumb
        // from its base to the pad. All distances are in display space.
        private void AlignRaisedHands(float amount,bool visual)
        {
            var f=targets[1];
            var arm=shape.Proportions.Arm;
            float raised=Mathf.SmoothStep(0,1,raiseMix);
            float w=amount*(arm==10 && visual?Mathf.Lerp(.85f,1,raised):raised);
            if(w<.001f)return;
            if(visual && (arm==2 || arm==3 || arm==4 || arm==10))
            {
                // Long pointed glove tips need additional space between the
                // palms even if the wearers share a small hand skeleton.
                float margin=(arm==10?.026f:.020f)+shape.RingAllowance;
                float overlap=margin+Vector3.Dot(p[7]-f.Center,f.Right);
                if(overlap>0)
                {
                    var away=f.Right*(Mathf.Min(overlap,.009f)*w);
                    for(int i=Wrist;i<SideCount;i++)p[i]-=away;
                }
                if(arm!=10)return;
            }
            float swivel,across,back,lift,inner,outer,capDown,capOut;
            if(arm==10)
            {
                float room=-Vector3.Dot(p[7]-f.Center,f.Right);
                w*=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.0205f,.029f,room))*(visual?1:.62f);
                if(w<.001f)return;
                swivel=3;across=3.5f;back=2.4f;lift=2.5f;
                inner=outer=capDown=capOut=0;
            }
            else if(arm==6 || arm==9 || arm==13 || arm==14)
            {
                swivel=2;across=4;back=5;lift=6;
                inner=arm==6?2.5f:5;outer=arm==6?1.5f:4;
                capDown=arm==6?1:3.4f;capOut=arm==6?.5f:1.8f;
            }
            else if(arm==15)
            {
                swivel=3;across=2;back=3;lift=4;inner=2;outer=1;capDown=.6f;capOut=0;
            }
            else if(arm==8 && visual)
            {
                swivel=3;across=3.5f;back=2;lift=2;inner=1;outer=1;capDown=.5f;capOut=0;
            }
            else return;
            float mm=.001f*w;
            Vector3 leftEnd=p[10]+q[10]*shape.ThumbSurface[0];
            Vector3 middle=p[9]+(f.Right*across-f.Across*back)*mm;
            Vector3 tip=p[10]+(f.Axis*lift+f.Right*(arm==8 || arm==10?.5f:arm==15?0:-1))*mm;
            var turn=Quaternion.AngleAxis(-swivel*w,f.Axis);
            p[7]=p[14]+turn*(p[7]-p[14]);q[7]=turn*q[7];
            RebuildFingers(0);
            GuideThumb(Digits,middle,tip,leftEnd);
            if(arm==10)return;
            GuideThumb(SideCount+Digits,p[32]-f.Axis*(inner*mm),p[33]-f.Axis*(outer*mm),
                p[33]+q[33]*shape.ThumbSurface[1]-(f.Axis*capDown+f.Right*capOut)*mm);
        }

        private void GuideThumb(int start,Vector3 first,Vector3 second,Vector3 third)
        {
            for(int k=start;k<=start+2;k++)
            {
                var to=k==start?first:k==start+1?second:third;
                var axis=k==start+2?shape.ThumbSurface[start/SideCount]:shape.FingerAxis[k];
                if(axis.sqrMagnitude<1e-8f || (to-p[k]).sqrMagnitude<1e-8f)continue;
                q[k]=Quaternion.RotateTowards(q[k],Aligned(q[k],axis,to-p[k]),24f);
                if(k<start+2)p[k+1]=p[k]+q[k]*axis;
            }
        }

        private void FollowTerminal(int end,Vector3 target,float amount)
        {
            if(amount<.001f)return;
            Vector3 tip=p[end]+q[end]*shape.FingerAxis[end];
            var shift=Vector3.ClampMagnitude(target-tip,.028f)*amount;
            if(end!=10)Turn(end-1,end,tip,shift*.43f,8f*amount);
            var second=p[end]+q[end]*shape.FingerAxis[end];
            Turn(end,end,second,(target-second)*amount,22f*amount);
        }
        private Vector3 Terminal(int end)
        {
            // The original clip and the avatar have their last bone at
            // different places inside the distal mesh. Preserve the direction
            // and the overlap of the host silhouettes at the actual end.
            var last=driver[end].position;
            return last+.72f*(last-driver[end-1].position);
        }

        // The two hands in a close pose do not describe two concentric
        // circles. Restore the host's relative wrist direction and tracked
        // knuckles directly, while each avatar keeps its own segment lengths.
        private void ProjectHandMotion(int s)
        {
            int side=s==0?0:1,w=s+Wrist;
            if(!referenceFrame || !player || targets[side].Horizontal<=0 || targetArt[side]!=activeArt)return;
            var visual=activeArt!=null;
            bool pair=targets[side].Paired;
            // For a fitted two-hand pose the animated hand-off has already
            // been applied in grip space. A second independent thumb target
            // here would pull both tips back towards the same screen point.
            if(pair && HasTwoHandFit())
            {
                if(inspectMix<=.001f || confidence[side]>.999f)return;
                pair=false;
            }
            if(visual && side==1 && (!nativePivots[1] || nativeLocal[1].Horizontal<.0001f))
                ReferenceContact(false,pair,out _);
            float amount=pair?Mathf.Max(inspectMix,confidence[side]):inspectMix;
            // While a hand is in contact, it already follows the display
            // and receives the source finger motion in its own local frame.
            // Blending the absolute thumb pose again can pull it through
            // a thicker mesh during a turn.
            if(!pair && side==1)amount*=visual || neutralContact[1].Live?1-confidence[1]:.16f;
            if(!pair && side==0)amount*=1-confidence[0];
            if(s==0)amount*=1-lastGestureBlend;
            if(amount<.0001f)return;
            var rest=shape.Rest;
            float palmLength=Vector3.Distance(rest[s+14],rest[w]);
            float reach=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.085f,.064f,palmLength));
            var forward=driver[s+14].position-driver[w].position;
            var across=driver[s+11].position-driver[s+20].position;
            if(forward.sqrMagnitude<.0001f || across.sqrMagnitude<.0001f ||
               Vector3.Cross(forward,across).sqrMagnitude<1e-7f)return;
            float blend=Mathf.SmoothStep(0,1,amount);
            if(pair && side==1)
            {
                // Keep the inner hand on the actual visible surface as the
                // other palm moves through the inspection animation. Shorter
                // fingers cannot follow all of the original marker positions.
                float hold=shape.Proportions.Inside;
                if(!visual && shape.Proportions.ThumbBlend==0)hold=Mathf.Lerp(1,.61f,reach);
                blend*=Mathf.Lerp(hold,visual?.59f:.77f,Mathf.SmoothStep(0,1,inspectMix));
            }
            var frame=Quaternion.LookRotation(forward,across)*
                Quaternion.Inverse(Quaternion.LookRotation(rest[s+14]-rest[w],rest[s+11]-rest[s+20]));
            var origin=driver[w].position;
            Vector3 fit=Vector3.zero;
            for(int i=11;i<SideCount;i+=3)
                fit+=driver[s+i].position-origin-frame*(rest[s+i]-rest[w]);
            origin+=fit*(.62f/4f);
            var thumbMismatch=driver[s+Digits].position-origin-frame*(rest[s+Digits]-rest[w]);
            origin+=Vector3.ClampMagnitude(thumbMismatch*(pair?.26f:.12f),pair?.011f:.006f);
            clipAngles[Wrist]=frame;
            for(int j=s+Digits;j<s+SideCount;j+=3)
            {
                var basePoint=origin+frame*(rest[j]-rest[w]);
                var transport=basePoint-driver[j].position;
                for(int k=j;k<j+3;k++)
                {
                    var source=driver[k].rotation*shape.FromDriver[k];
                    var vector=shape.FingerAxis[k];
                    if(k<j+2)
                    {
                        var tip=driver[k+1].position;
                        var target=tip-basePoint+transport*(j==s+Digits?.06f:k==j?.40f:.20f);
                        var original=tip-driver[k].position;
                        if(target.sqrMagnitude<.000006f)target=original;
                        if(original.sqrMagnitude>1e-8f)
                            target=Vector3.RotateTowards(original.normalized,target.normalized,.58f,0);
                        var solved=Aligned(source,vector,target);
                        clipAngles[k-s]=solved;
                        basePoint+=solved*vector;
                    }
                    else
                    {
                        var last=driver[k-1].rotation*shape.FromDriver[k-1];
                        clipAngles[k-s]=Quaternion.Slerp(source,clipAngles[k-1-s]*Quaternion.Inverse(last)*source,.68f);
                    }
                }
            }
            if(s==0 && pair && inspectMix>.001f)
            {
                // Follow the open palm as it passes the displayed surface,
                // not the resting two-handed offset from before the turn.
                Vector3 mismatch=Vector3.zero;
                for(int j=8;j<23;j+=3)
                {
                    var tip=origin+frame*(rest[j]-rest[w])+clipAngles[j]*shape.FingerAxis[j]+
                        clipAngles[j+1]*shape.FingerAxis[j+1];
                    mismatch+=driver[j+2].position-tip;
                }
                origin+=Vector3.ClampMagnitude(mismatch*.19f,.012f)*inspectMix*(1-confidence[0]);
            }
            Vector3 thumbGoal=Terminal(s+10),indexGoal=Terminal(s+13);
            Vector3 originalOrigin=origin;
            if(visual)
            {
                if(!MapDisplayPose(s,ref origin))return;
                thumbGoal=origin+mappedPose*(thumbGoal-originalOrigin);
                indexGoal=origin+mappedPose*(indexGoal-originalOrigin);
            }
            if(pair && s==0)
            {
                // Bring the entire shorter outside hand to the inside glove.
                // Keep its length. Do not stretch the thumb across the gap.
                var f=targets[0];
                float close=shape.Proportions.Close;
                float rise=shape.Proportions.Lift;
                if(!visual && shape.Proportions.ThumbBlend==0)
                {
                    close=.0165f*reach-.0045f;rise=.014f*reach;
                }
                var lift=visual?f.Presentation*Vector3.up:f.Axis;
                origin+=(f.Right*close+lift*rise)*Mathf.SmoothStep(0,1,confidence[0]);
            }
            p[w]=Vector3.Lerp(p[w],origin,blend);
            for(int k=Wrist;k<SideCount;k++)
            {
                float turn=blend;
                if(pair && side==1 && k>=Digits)
                {
                    // During inspection a host finger can straighten while
                    // its neighbours stay closed. Follow each chain separately.
                    float weight=k<11?.72f:k<14?.95f:visual?.22f:.33f;
                    turn=Mathf.Lerp(blend,amount*weight,inspectMix);
                }
                q[s+k]=Quaternion.Slerp(q[s+k],clipAngles[k],turn);
            }
            RebuildFingers(s);
            if(pair && blend>.001f && inspectMix<.999f)
            {
                var f=targets[1];
                float scale=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.067f,.088f,palmLength));
                float weight=amount*(1-inspectMix)*scale;
                var axis=visual?f.Presentation*Vector3.up:f.Axis;
                float swivel=shape.Proportions.Arm==6?-17f:-15f;
                var twist=Quaternion.AngleAxis((side==0?swivel:-6f)*weight,axis);
                var pivot=p[s+14];
                p[w]=pivot+twist*(p[w]-pivot);
                q[w]=twist*q[w];
                RebuildFingers(s);
            }
            if(!visual && !pair && side==1 && sections[1]!=null && sections[1].Ready && nativePivots[1] && confidence[1]>.6f)
            {
                var f=targets[1];var section=sections[1];
                var contact=new HandEnvelope.Contact{Section=section,Surface=f,MotionSpace=true,ToLocal=section.CoordinatesIn(nativePivots[1])};
                var lift=Vector3.RotateTowards(f.Right,-f.Across,.20f,0);
                float peak=0;
                foreach(var sample in shape.Web[1])
                {
                    var x=ProbePosition(sample);
                    if(Vector3.Dot(x-f.Center,f.Right)<0)continue;
                    peak=Mathf.Max(peak,contact.Pressure(x,lift,.01f));
                }
                float active=Mathf.SmoothStep(0,1,inspectMix);
                contactLift=Mathf.MoveTowards(frameLift,peak,PoseStep*.18f);
                Vector3 shift=lift*(contactLift*active);
                for(int k=w;k<s+SideCount;k++)p[k]+=shift;
                RelaxCreases(s,contact,f,new Vector2(f.Horizontal,f.Vertical),Vector2.right,active);
            }
            if(pair && s==0)
            {
                if(confidence[0]>.99f && amount>.99f)SeparatePair(targets[0]);
                SeparateMovingPalms(Mathf.SmoothStep(0,1,confidence[0]),blend);
                NestFingers(blend*Mathf.SmoothStep(0,1,confidence[0]*confidence[1])*(1-inspectMix),visual);
            }
            if(pair)
            {
                float wrap=blend*Mathf.SmoothStep(0,1,confidence[side]);
                FollowTerminal(s+10,thumbGoal,wrap*(side==0?.92f:.54f)*(1-.65f*inspectMix));
                LayerThumb(s,amount*Mathf.SmoothStep(0,1,confidence[side])*(1-inspectMix),visual);
                if(side==1)
                {
                    if(visual)RollInsidePalm(blend*confidence[1]*(1-inspectMix));
                    FollowTerminal(s+13,indexGoal,blend*inspectMix*.78f);
                    if(visual)ClearInsideThumb(targets[1],Mathf.SmoothStep(0,1,inspectMix)*confidence[1]);
                }
                else
                {
                    AlignRaisedHands(blend*Mathf.SmoothStep(0,1,confidence[0]*confidence[1])*(1-inspectMix),visual);
                    GuideHandCrossing(targets[1]);
                }
            }
        }
    }
}
