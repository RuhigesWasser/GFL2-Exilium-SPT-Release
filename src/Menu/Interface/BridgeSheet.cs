using UnityEngine;

namespace Gfl2.MainMenu
{
    // A sample is the azimuth command and the actual vertical, pitch and bank
    // channels of the current Dinergate motion. History has finite support:
    // when the drive stops, every plate reaches exactly the same pose command.
    internal sealed class BridgeSteering
    {
        const int Slots=192;
        private readonly float[] at=new float[Slots];
        private readonly Vector4[] drive=new Vector4[Slots];
        private int last,count;
        private float now;
        private static readonly float[] WaitPan={.398f,.235f,.098f,0f,.052f,.085f,.113f};
        private static readonly float[] WaitLift={.216f,.141f,.071f,0f,.015f,.019f,.023f};
        private static readonly float[] Aperture={.123f,.10f,.078f,.058f,.065f,.070f,.075f};
        internal void Clear(){count=0;last=0;now=0;}
        internal void Push(Vector4 sample,float dt){
            // Keep at least 3/4 s even at render rates above 240 Hz.
            if(count>0 && dt<=0)return;
            now+=Mathf.Max(0,dt);
            if(now>=64f){
                for(int i=0;i<Slots;i++)at[i]-=64f;
                now-=64f;
            }
            if(count>0 && now-at[last]<.004f)return;
            last=(last+1)%Slots;
            count=Mathf.Min(count+1,Slots);
            // Limit the *input* of the quick double nod. Clipping after
            // integration would collapse most of each ascent into two frames.
            sample.y/=Mathf.Sqrt(1f+sample.y*sample.y/(1.72f*1.72f));
            sample.z/=Mathf.Sqrt(1f+sample.z*sample.z/(11.4f*11.4f));
            at[last]=now;drive[last]=sample;
        }
        private Vector4 Past(float age){
            float stamp=now-age;
            int a=last;
            if(stamp>=at[a])return drive[a];
            for(int k=1;k<count;k++){
                int b=a==0?Slots-1:a-1;
                if(at[b]<=stamp)return Vector4.LerpUnclamped(drive[b],drive[a],(stamp-at[b])/(at[a]-at[b]));
                a=b;
            }
            return drive[a];
        }
        // Triangular exposure, never an elastic or recursive filter.
        private Vector4 Sample(float start,float span){
            return (Past(start)+2*Past(start+.25f*span)+3*Past(start+.5f*span)
                +2*Past(start+.75f*span)+Past(start+span))*(1f/9f);
        }
        internal Vector4 Read(int index){
            float a=WaitLift[index],b=.025f+Aperture[index]*.067f;
            Vector4 fast=(Past(a)+2*Past(a+b)+3*Past(a+2*b)+4*Past(a+3*b)+5*Past(a+4*b)+
                5*Past(a+5*b)+4*Past(a+6*b)+3*Past(a+7*b)+2*Past(a+8*b)+Past(a+9*b))/30;
            fast.x=Sample(WaitPan[index],Aperture[index]*2.2f).x;
            return fast;
        }
    }

    // Each receiver lives on its own rigid transform in the bridge camera's
    // metre coordinate system. The camera projection, lens volumes and picking
    // all use the same corners. Only the final compositing is done by the HUD.
    internal sealed class BridgeSheet
    {
        internal Transform Pose{get;private set;}
        internal Vector3 ClipOrigin,ClipX,ClipY;
        internal Vector2 MetresPerUnit;
        internal Vector2 Design;
        internal Vector3 Normal;
        internal Vector3 Centre;
        internal Vector3 Right,Down;
        internal float Heading,Pitch,Roll;
        internal const float FocusDepth=-.020f;
        private static readonly float[] FaceDelay={.204f,.128f,.061f,0f,.019f,.039f,.059f};
        internal Vector4 Command;
        internal bool Ready;
        private float ix,iy,bx,by;
        private Vector3 lastAngles;
        // Each receiver has its own finite angular speed. The head is the
        // driver. A held pointing request advances without restarting on
        // every row and returning to standby retains the current velocity.
        private float focus,speed,lastDemand,retain;
        private Vector3 approachPoint,approachAngles;
        internal bool Coasting=>focus>0;
        internal void ResetFocus(){focus=speed=lastDemand=retain=0;}
        private float Follow(float phase,int index,float dt)
        {
            // Phase is the unfiltered head-turn clock. Move from the optic
            // outwards; the lip stays grouped below the fourth panel.
            float delay=.05f+FaceDelay[index]*1.25f;
            float demand=BridgeSceneStage.EaseSelection((phase-delay)/(1f-delay));
            if(dt<=0)return focus;
            bool open=demand<lastDemand || phase<=0;
            if(open)retain=Mathf.Max(0,retain-dt*2.85f);
            // Closed form for x'' + 2*z*w*x' + w*w*(x-target) = 0.
            // Hold a midpoint input over each substep, so a slow UI frame
            // cannot add spring energy. Let the first swing cross zero.
            int steps=Mathf.Max(1,Mathf.CeilToInt(dt*120f));
            float h=dt/steps;
            float omega=(open?14.8f:10.9f)-FaceDelay[index]*5.2f;
            float damping=(open?.95f:.57f)*omega;
            float wd=Mathf.Sqrt(omega*omega-damping*damping);
            float e=Mathf.Exp(-damping*h);
            float c=Mathf.Cos(wd*h)*e,s=Mathf.Sin(wd*h)*e/wd;
            for(int i=0;i<steps;i++){
                float target=Mathf.LerpUnclamped(lastDemand,demand,(i+.5f)/steps);
                float d=focus-target;
                focus=target+(c+damping*s)*d+s*speed;
                speed=(c-damping*s)*speed-(omega*omega*s)*d;
            }
            lastDemand=demand;
            if(demand<=0&&focus<.00005f&&speed<=.0001f)focus=speed=0;
            return focus;
        }

        private static float Soft(float v,float top)=>v/Mathf.Sqrt(1+v*v/(top*top));

        internal void Place(Camera camera,Vector4 command,Vector3 pivot,Vector3 slot,Vector2 texel,
            float travel,float unit,float cant,int index,Vector2 design,float phase,Vector3 stable,Vector3 bearing,
            bool start,float dt,float driftRoom)
        {
            if(!Pose){
                var go=new GameObject("Bridge.Projector.Panel."+index){hideFlags=HideFlags.DontSave};
                Pose=go.transform;
            }
            if(Pose.parent!=camera.transform)Pose.SetParent(camera.transform,false);
            Command=command;Design=design;MetresPerUnit=texel;
            float turn=Mathf.Clamp01(command.x);
            float activation=.13f*turn+.87f*Mathf.SmoothStep(0,1,Mathf.InverseLerp(.105f,.893f,turn));
            float lift=command.y;
            float nod=command.z;
            float bank=Soft(command.w,3);
            Heading=-27.0f+26.0f*activation+.76f*lift+.104f*nod;
            Pitch=1.6f+4.26f*lift+.203f*nod;
            Roll=cant-.84f+1.12f*activation+bank*.20f;
            var freeAngles=new Vector3(Pitch,Heading,Roll);
            var freeRotation=Quaternion.Euler(freeAngles);
            var travel3d=new Vector3((travel*(.5f-activation)+lift*2.4f-bank*1.1f)*unit,
                (5.20f*lift+nod*.108f)*unit,-.029f*activation);
            if(start){
                // Capture only once, at the actual contact on each rigid
                // surface. A slow top row must not slide under the pointer
                // while the lower keys are already rotating.
                retain=1;
                if(Ready){
                    approachPoint=Centre-pivot+Pose.localRotation*(bearing-slot);
                    approachAngles=lastAngles;
                }else{
                    approachPoint=travel3d+freeRotation*bearing;
                    approachAngles=freeAngles;
                }
            }
            float square=Follow(phase,index,dt);
            // Derive the small rest motion from the pilot's original idle.
            // The bearing stays under the pointer. A whole receiver translates
            // and turns, including its cast, UVs, occlusion and inverse pick.
            float rise=Soft(lift,1.3f);
            float lean=Soft(nod,5f);
            var quietAngles=new Vector3(.28f*rise+.037f*lean,.25f*rise-.086f*bank,.041f*bank);
            var quietShift=driftRoom*new Vector3((.46f*rise-.24f*bank)*unit,
                (1.70f*rise+.095f*lean)*unit,-.00032f*rise);
            float anchor=BridgeSceneStage.EaseSelection(retain);
            var startAngles=Vector3.LerpUnclamped(freeAngles,approachAngles,anchor);
            lastAngles=Vector3.LerpUnclamped(startAngles,quietAngles,square);
            Pitch=lastAngles.x;Heading=lastAngles.y;Roll=lastAngles.z;
            var turn3d=Quaternion.Euler(lastAngles);
            var from=Vector3.LerpUnclamped(travel3d+freeRotation*bearing,approachPoint,anchor);
            Pose.localPosition=pivot+Vector3.LerpUnclamped(from,stable+bearing+quietShift,square)+turn3d*(slot-bearing);
            Pose.localRotation=turn3d;
            Centre=Pose.localPosition;
            Right=turn3d*Vector3.right;
            Down=turn3d*Vector3.down;
            Normal=turn3d*Vector3.forward;

            // Right-handed projection matrices look down -Z. Export clip X,Y,W
            // per design unit, so D3D interpolates the glyph and cell UVs with
            // the true depth of each vertex rather than affine screen UVs.
            Matrix4x4 p=camera.projectionMatrix;
            ix=1f/p.m00;iy=1f/p.m11;bx=p.m02;by=p.m12;
            Vector3 Clip(Vector3 v,float w){
                Vector4 c=p*new Vector4(v.x,v.y,-v.z,w);
                return new Vector3(c.x,c.y,c.w);
            }
            ClipOrigin=Clip(Centre,1);
            ClipX=Clip(Right*texel.x,0);
            ClipY=Clip(Down*texel.y,0);
            Ready=true;
        }
        internal Vector3 At(float x,float y)=>Centre+Right*((x-.5f*Design.x)*MetresPerUnit.x)
            +Down*((y-.5f*Design.y)*MetresPerUnit.y);
        internal Vector2 Display(Vector2 design){
            var delta=design-Design*.5f;
            var clip=ClipOrigin+ClipX*delta.x+ClipY*delta.y;
            return new Vector2((1+clip.x/clip.z)*.5f*Screen.width,(1+clip.y/clip.z)*.5f*Screen.height);
        }
        internal bool Intersect(Vector2 pixels,out Vector2 design){
            // Undo the *presented* pose on the input thread, before the next
            // LateUpdate. No previous screen offsets or hover rectangles.
            var ray=new Vector3((2*pixels.x/Screen.width-1+bx)*ix,(2*pixels.y/Screen.height-1+by)*iy,1);
            float dot=Vector3.Dot(ray,Normal);
            if(dot<=.01f){design=Vector2.zero;return false;}
            Vector3 point=ray*(Vector3.Dot(Centre,Normal)/dot)-Centre;
            design=Design*.5f+new Vector2(Vector3.Dot(point,Right)/MetresPerUnit.x,Vector3.Dot(point,Down)/MetresPerUnit.y);
            return true;
        }
        internal void Release(){
            if(Pose)Object.Destroy(Pose.gameObject);
            Pose=null;Ready=false;
        }
    }
}
