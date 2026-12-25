using UnityEngine;
using static Gfl2.Destroyer.FirstPersonHandShape;

namespace Gfl2.Destroyer
{
    internal sealed partial class FirstPersonHandPose
    {
        // All candidates originate at the visible wrist. The original elbow
        // and wrist define a line on the screen. Rotating inside the plane
        // through that line and the eye changes depth without changing the
        // projected direction. Leave the plane only for a real obstruction
        // or if the wrist cannot bend to the requested pose.
        private struct ArmProjection
        {
            internal Vector3 Ray,Screen,Perpendicular,Source,Continuation;
            internal float Pitch,BendCos;
            internal bool Valid;

            internal static ArmProjection At(Camera camera,Vector3 source,Vector3 end,
                Vector3 origin,Vector3 continuation)
            {
                var target=(end-source).normalized;
                var value=new ArmProjection{Source=target,Continuation=continuation.normalized,BendCos=.585f};
                if(!camera || target.sqrMagnitude<.9f)return value;
                var eye=camera.transform;
                var forward=eye.forward;
                var a=source-eye.position;
                var b=origin-eye.position;
                float z=Vector3.Dot(a,forward);
                if(z<.021f || Vector3.Dot(b,forward)<.021f)return value;
                var screen=target-a*(Vector3.Dot(target,forward)/z);
                if(screen.sqrMagnitude<.0016f)return value;
                value.Ray=b.normalized;
                value.Screen=screen.normalized;
                value.Perpendicular=Vector3.Cross(forward,value.Screen).normalized;
                var flat=Vector3.ProjectOnPlane(value.Screen,value.Ray).normalized;
                value.Pitch=Mathf.Clamp(Mathf.Atan2(Vector3.Dot(target,value.Ray),Vector3.Dot(target,flat)),-1.26f,1.26f);
                value.Valid=true;
                return value;
            }
            internal Vector3 Plane(float tilt)
            {
                var flat=Screen*Mathf.Cos(tilt)+Perpendicular*Mathf.Sin(tilt);
                return Vector3.ProjectOnPlane(flat,Ray).normalized;
            }
            internal Vector3 Direction(Vector3 plane,float pitch)
            {
                return plane*Mathf.Cos(pitch)+Ray*Mathf.Sin(pitch);
            }
        }
        private struct ArmChoice
        {
            internal bool Valid;
            internal float Turn,PitchDeviation;
            internal int Identity;
        }
        private readonly ArmChoice[] armChoices=new ArmChoice[2];
        private readonly ArmChoice[] initialArms=new ArmChoice[2];

        private Vector3 FollowShoulder(int s,Vector3 source,float length)
        {
            int side=s==0?0:1;
            var art=targetArt[side];
            if(art==null || activeArt!=art || targets[side].Paired || confidence[side]<.05f ||
               side==0 && lastGestureBlend>.01f)return source;
            // The upper sleeve can fold back towards the object from the
            // far end of the forearm. Do not move the elbow to solve this.
            var sweep=art.ForearmSpace(p[s+Elbow],length,.047f,side==1);
            if(!sweep.Active)return source;
            var normal=targets[side].Right*(side==0?-1:1);
            float start=sweep.Intrusion(source);
            if(start<.0015f)return source;
            float amount=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.05f,.62f,confidence[side]));
            var best=source;
            float error=start;
            var other=targets[side].Axis;
            void Prefer(Vector3 delta)
            {
                var candidate=(source+delta).normalized;
                if(candidate.sqrMagnitude<.95f || Vector3.Dot(candidate,source)<.82f)return;
                float penalty=sweep.Intrusion(candidate)+.017f*(source-candidate).sqrMagnitude;
                if(penalty>error-.00025f)return;
                best=candidate;error=penalty;
            }
            for(int k=1;k<=6;k++)
            {
                float arc=.10f*k;
                Prefer(arc*normal);
                if(side==1 && error>.001f)
                {
                    // In a folded pose the native upper arm can face back
                    // across the object. A small turn in depth will clear
                    // this case where simply pulling sideways cannot.
                    Prefer(arc*other);Prefer(-arc*other);
                    Prefer(arc*targets[side].Across);Prefer(-arc*targets[side].Across);
                }
                if(error<.001f)break;
            }
            return Vector3.Slerp(source,best,amount).normalized;
        }

        private Vector3 FollowArm(int s,Camera camera,float length,Vector3 fallback)
        {
            int side=s==0?0:1,w=s+Wrist,e=s+Elbow;
            var continuation=q[w]*(shape.Rest[e]-shape.Rest[w]);
            if(!driver[e] || !driver[w])return fallback;
            var aim=ArmProjection.At(camera,driver[w].position,driver[e].position,p[w],continuation);
            if(!aim.Valid)
            {
                armChoices[side]=default;
                var raw=aim.Source.sqrMagnitude>.9f?aim.Source:fallback;
                return Vector3.RotateTowards(aim.Continuation,raw,1.14f,0).normalized;
            }
            float contact=Mathf.SmoothStep(0,1,confidence[side]);
            if(side==0)contact*=1-lastGestureBlend;
            else contact*=Mathf.SmoothStep(0,1,inspectMix);
            var art=targetArt[side];
            bool surface=art!=null && activeArt==art && !targets[side].Paired && contact>.01f;
            float radius=side==0?shape.Sleeve:shape.InsideSleeve+.003f*inspectMix;
            var sweep=surface?art.ForearmSpace(p[w],length,radius,side==1):default;
            var prior=initialArms[side];
            int id=referenceFrame?referenceFrame.GetInstanceID():0;
            bool history=prior.Valid && prior.Identity==id;
            if(side==0 && lastGestureBlend>.01f)aim.BendCos=.62f;
            float best=float.PositiveInfinity,turn=0,pitch=aim.Pitch;
            float bestHit=0;
            void Try(float yaw,Vector3 plane,float angle)
            {
                if(Mathf.Abs(angle)>1.29f || Mathf.Abs(yaw)>.58f)return;
                var v=aim.Direction(plane,angle);
                float bend=Mathf.Max(0,aim.BendCos-Vector3.Dot(aim.Continuation,v));
                float drift=1-Mathf.Clamp(Vector3.Dot(aim.Source,v),-1,1);
                float penalty=(side==0?1.2f:1.85f)*yaw*yaw+.118f*drift+1.35f*bend*bend;
                if(history)
                {
                    float a=yaw-prior.Turn,b=angle-aim.Pitch-prior.PitchDeviation;
                    penalty+=.08f*a*a+.017f*b*b;
                }
                if(penalty>=best)return;
                float hit=sweep.Active?sweep.Intrusion(v):0;
                float clearance=Mathf.Max(0,hit-.0012f)*contact;
                penalty+=2300f*clearance*clearance;
                if(penalty>=best)return;
                best=penalty;turn=yaw;pitch=angle;bestHit=hit;
            }
            void Depth(float yaw)
            {
                var plane=aim.Plane(yaw);
                Try(yaw,plane,aim.Pitch);
                float neutral=Mathf.Atan2(Vector3.Dot(aim.Continuation,aim.Ray),Vector3.Dot(aim.Continuation,plane));
                Try(yaw,plane,Mathf.Clamp(neutral,-1.18f,1.18f));
                for(int i=1;i<=6;i++)
                {
                    float n=.167f*i;
                    Try(yaw,plane,aim.Pitch+n);Try(yaw,plane,aim.Pitch-n);
                }
            }
            var home=aim.Plane(0);
            Try(0,home,aim.Pitch);
            float currentCos=Vector3.Dot(aim.Direction(home,aim.Pitch),aim.Continuation);
            if(history)Try(prior.Turn,aim.Plane(prior.Turn),aim.Pitch+prior.PitchDeviation);
            if(bestHit>.0012f || currentCos<aim.BendCos || best>.002f)
            {
                Depth(0);
                if(best>.004f)
                {
                    Depth(.095f);Depth(-.095f);
                    if(best>.044f){Depth(.245f);Depth(-.245f);}
                    if(best>.15f){Depth(.44f);Depth(-.44f);}
                }
                float move=.077f,slide=.044f;
                for(int pass=0;pass<3;pass++)
                {
                    float x=turn,y=pitch;
                    var plane=aim.Plane(x);
                    Try(x,plane,y-move);Try(x,plane,y+move);
                    if(best>.0009f)
                    {
                        Try(x-slide,aim.Plane(x-slide),y);
                        Try(x+slide,aim.Plane(x+slide),y);
                    }
                    move*=.50f;slide*=.50f;
                }
            }
            float adjust=pitch-aim.Pitch;
            if(history)
            {
                // Limit only the change to the collision correction.
                // Host movement and camera sway have no additional latency.
                float dt=PoseStep;
                adjust=Mathf.MoveTowards(prior.PitchDeviation,adjust,dt*6.8f);
                turn=Mathf.MoveTowards(prior.Turn,turn,dt*4.6f);
            }
            armChoices[side]=new ArmChoice{Valid=true,Identity=id,Turn=turn,PitchDeviation=adjust};
            var result=aim.Direction(aim.Plane(turn),Mathf.Clamp(aim.Pitch+adjust,-1.29f,1.29f));
            return Vector3.RotateTowards(aim.Continuation,result,1.19f,0).normalized;
        }
    }
    internal sealed partial class CommanderView
    {
        internal HandEnvelope.ArmSweep ForearmSpace(Vector3 wrist,float length,float radius,bool right)
        {
            if(!ElbowSpace(out var map,out var inverse,out var scale))return default;
            return new HandEnvelope.ArmSweep(map,inverse,scale,wrist,length,radius,right);
        }
    }

    internal sealed partial class HandEnvelope
    {
        // Treat the arm as a tapered volume, sampled in the same two-sided
        // field as the fingertips. Sampling the centre alone misses the edge
        // of a broad cuff at the corner of an asymmetric body.
        internal readonly struct ArmSweep
        {
            private readonly byte[] surface;
            private readonly Matrix4x4 local;
            private readonly float x0,y0,z0,dx,dy,dz,end,girth,unit;
            internal bool Active=>surface!=null;
            internal ArmSweep(HandEnvelope map,Matrix4x4 inverse,Vector3 scale,Vector3 wrist,
                float length,float radius,bool right)
            {
                surface=right?map.negative:map.positive;
                local=inverse;
                var pos=inverse.MultiplyPoint3x4(wrist);
                x0=(pos.x-Back)*(Detail/Step);y0=(pos.y-Bottom)*(Detail/Step);
                dx=Detail/(Step*scale.x);dy=Detail/(Step*scale.y);
                dz=right?-scale.z:scale.z;
                z0=pos.z*dz;unit=Unit*scale.z;
                girth=Mathf.Clamp(radius,.023f,.051f);end=Mathf.Min(length,.265f);
            }
            private float Depth(float x,float y,float r)
            {
                int i=(int)(x+.5f),j=(int)(y+.5f);
                if((uint)i>=NX || (uint)j>=NY)return -1;
                int h=surface[j*NX+i];
                return h==0?-1:h*unit+r;
            }
            internal float Intrusion(Vector3 direction)
            {
                var v=local.MultiplyVector(direction);
                float sx=v.x*(Detail/Step),sy=v.y*(Detail/Step),sz=v.z*dz;
                float peak=0;
                for(float u=.021f;u<end;u+=.014f)
                {
                    float z=z0+u*sz;
                    float r=girth*(.75f+.52f*Mathf.Min(1,u/.158f));
                    if(z>.157f+r)continue;
                    float x=x0+u*sx,y=y0+u*sy;
                    float a=dx*r*.72f,b=dy*r*.72f;
                    if(x+a<0 || x-a>NX || y+b<0 || y-b>NY)continue;
                    float limit=Depth(x,y,r);
                    float side=.70f*r;
                    limit=Mathf.Max(limit,Depth(x-a,y,side));limit=Mathf.Max(limit,Depth(x+a,y,side));
                    limit=Mathf.Max(limit,Depth(x,y-b,side));limit=Mathf.Max(limit,Depth(x,y+b,side));
                    a*=.706f;b*=.706f;
                    limit=Mathf.Max(limit,Depth(x-a,y-b,side));limit=Mathf.Max(limit,Depth(x+a,y-b,side));
                    limit=Mathf.Max(limit,Depth(x-a,y+b,side));limit=Mathf.Max(limit,Depth(x+a,y+b,side));
                    peak=Mathf.Max(peak,limit-z);
                }
                return peak;
            }
        }
    }
}
