using System;
using UnityEngine;
using Object=UnityEngine.Object;

namespace Gfl2.Destroyer.Rendering
{
    // A small camera-owned lookup shared by the matte receiver and solar history.
    // Row zero contains projection data. A live rig owns the same row until it goes
    // out of view. No actor IDs, transforms or buffers are shared across cameras.
    internal sealed class ReceiverFrame : IDisposable
    {
        internal const int Width=17, Capacity=27;
        private struct View
        {
            internal int Frame,W,H,Target,SunId;
            internal double Time;
            internal float Decay;
            internal Vector3 Position,Sun;
            internal Quaternion Rotation;
            internal Matrix4x4 Stable,InverseView,ViewMatrix;
            internal float Near,Far,Fov;
            internal bool Valid;
            internal bool CanFollow(View prev){
                return Valid && prev.Valid && Frame==prev.Frame+1 && Time>=prev.Time && Time-prev.Time<.24 &&
                    Target==prev.Target && SunId==prev.SunId && W==prev.W && H==prev.H &&
                    (prev.Position-Position).sqrMagnitude<.8f && Quaternion.Angle(prev.Rotation,Rotation)<13f &&
                    Mathf.Abs(prev.Near-Near)<.00001f && Mathf.Abs(prev.Far-Far)<.02f &&
                    Mathf.Abs(prev.Fov-Fov)<2f && Vector3.Dot(prev.Sun,Sun)>.993f;
            }
        }
        private struct Pose
        {
            internal int Frame;
            internal Vector3 Body,Head,Left,Right,Forward;
            internal Quaternion HeadRotation,LeftRotation,RightRotation;
            internal bool Hands,FirstPerson;
        }
        private struct Track
        {
            internal SubjectEnvironment Subject;
            internal Pose Last,Prior;
        }

        private readonly Track[] tracks=new Track[Capacity+1];
        private readonly int[] headRows=new int[Capacity+1];
        private int spare;
        private readonly Color[] rows=new Color[(Capacity+1)*Width];
        private View last,prior,current;
        private Matrix4x4 firstClip,secondClip;
        private bool continuous;
        private int sameFrame=-1;
        private readonly Texture2D table;
        internal bool Ready {get;private set;}
        internal Texture Data=>table;
        internal float Weight {get;private set;}

        internal ReceiverFrame(){
            table=new Texture2D(Width,Capacity+1,TextureFormat.RGBAFloat,false,true){
                name="GFL2 current and previous receiver views",wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Point};
        }
        private static bool Perspective(Matrix4x4 p){
            return p.m00>1e-4f && p.m11>1e-4f && Mathf.Abs(p.m32+1)<.00001f && Mathf.Abs(p.m33)<.00001f &&
                Mathf.Abs(p.m01)+Mathf.Abs(p.m10)+Mathf.Abs(p.m20)+Mathf.Abs(p.m21)+Mathf.Abs(p.m03)+Mathf.Abs(p.m13)<.00001f;
        }
        private Matrix4x4 HistoryProjection(View prev,int index){
            // Build in camera-relative space to avoid subtracting large world positions in the shader.
            Matrix4x4 relative=prev.ViewMatrix*current.InverseView;
            var shift=prev.ViewMatrix.MultiplyVector(current.Position-prev.Position);
            relative.SetColumn(3,new Vector4(shift.x,shift.y,shift.z,1f));
            var m=prev.Stable*relative;
            rows[index]=m.GetRow(0);rows[index+1]=m.GetRow(1);rows[index+2]=m.GetRow(3);
            return prev.Stable*prev.ViewMatrix;
        }
        private bool useRaidBounce;
        private float observerSky;
        internal bool UseLowLight {get;private set;}
        internal void Begin(Camera cam,int w,int h,Light sun,bool hasMask,bool useLowLight,float sky){
            observerSky=sky;
            spare=Capacity;Array.Clear(headRows,0,headRows.Length);
            UseLowLight=useLowLight;
            useRaidBounce=useLowLight && !RaidVision.Read(cam).BypassRoom;
            Ready=false;
            var stable=cam.nonJitteredProjectionMatrix;
            var render=cam.projectionMatrix;
            var tr=cam.transform;
            current=new View{
                W=w,H=h,Frame=Time.frameCount,Time=Time.unscaledTimeAsDouble,
                Position=tr.position,Rotation=tr.rotation,Sun=sun!=null?-sun.transform.forward:Vector3.zero,
                SunId=sun!=null?sun.GetInstanceID():0,
                Stable=stable,InverseView=cam.cameraToWorldMatrix,ViewMatrix=cam.worldToCameraMatrix,
                Near=cam.nearClipPlane,Far=cam.farClipPlane,Fov=cam.fieldOfView,
                Target=cam.targetTexture?cam.targetTexture.GetInstanceID():0,
                Valid=BattleLighting.Reproject && hasMask && sun!=null && !cam.orthographic && !Gfl2Bool.CameraStereoEnabled(cam) &&
                      Perspective(render) && Perspective(stable) && Gfl2Bool.UsesReversedZBuffer() &&
                      Time.frameCount!=sameFrame
            };
            sameFrame=current.Frame;
            continuous=current.CanFollow(last) && last.CanFollow(prior);
            Weight=0f;
            // The neck boundary also needs the current projection on first sight,
            // in indoor cameras, or with temporal processing disabled.
            if(Perspective(render) && Gfl2Bool.UsesReversedZBuffer() && !cam.orthographic){
                rows[0]=new Color(1f/render.m00,1f/render.m11,render.m02/render.m00,render.m12/render.m11);
                rows[8]=new Color(1f/w,1f/h,1f/current.Far,1f/current.Near-1f/current.Far);
            }else rows[8]=Color.clear;
            if(continuous){
                rows[1]=new Color(stable.m00,stable.m11,-stable.m02,-stable.m12);
                firstClip=HistoryProjection(last,2);
                secondClip=HistoryProjection(prior,5);
                Weight=1f-Mathf.SmoothStep(0,1,Mathf.InverseLerp(.12f,.24f,(float)(current.Time-prior.Time)));
            }
            // Row 0 has no history of its own. A full table never borrows a different actor's light.
            rows[Width-1]=Color.clear;
            Vector3 sunVS=current.ViewMatrix.MultiplyVector(current.Sun);
            // Keep the time between each pair of observations with its own
            // view. A long frame followed by a short one cannot resurrect
            // a stale, darker observation on the next frame.
            current.Decay=useRaidBounce && current.CanFollow(last)
                ? Mathf.Min(.86f,Mathf.Pow(.5f,(float)(current.Time-last.Time)/.027f)) : 0f;
            float d1=continuous?current.Decay:0f, d2=d1*last.Decay;
            rows[10]=new Color(1f,d1,d2,d2*prior.Decay);
            rows[9]=new Color(sunVS.x,sunVS.y,sunVS.z,0f);
        }
        private static Color Shift(Matrix4x4 clip,Vector3 delta,float confidence){
            var d=clip*new Vector4(delta.x,delta.y,delta.z,0);
            return new Color(d.x,d.y,d.w,confidence);
        }
        private void Pair(int offset,Vector3 now,Vector3 previous,Vector3 old,float confidence){
            rows[offset]=Shift(firstClip,previous-now,confidence);
            rows[offset+1]=Shift(secondClip,old-now,confidence);
        }
        private Color ViewPoint(Vector3 p){
            Vector3 q=current.ViewMatrix.MultiplyVector(p-current.Position);
            return new Color(q.x,q.y,q.z,1f);
        }
        private static float Limit(float magnitude,float low,float high){
            return 1f-Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(low,high,magnitude));
        }
        internal int Register(SubjectEnvironment state){
            int row=0,empty=0;
            for(int i=1;i<=Capacity;i++){
                ref var r=ref tracks[i];
                if(Gfl2Ref.Same(r.Subject,state)){row=i;break;}
                if(empty==0&&(r.Subject==null||r.Last.Frame<current.Frame-1))empty=i;
            }
            if(row==0){
                if(empty==0)return 0;
                row=empty;tracks[row]=new Track{Subject=state};
            }
            ref var track=ref tracks[row];
            if(track.Last.Frame==current.Frame && current.Frame!=0)return row;
            var a=state.Anchor;
            var head=a.LightHead;
            var pos=new Pose{Frame=current.Frame,Body=a.ShadowCenter,Head=head?head.position:a.ShadowCenter,
                HeadRotation=head?head.rotation:Quaternion.identity,Forward=a.Direction(Vector3.forward),
                FirstPerson=state.IsLocal && state.OwnerPlayer!=null && state.OwnerPlayer.FirstPersonPointOfView};
            if(pos.FirstPerson){
                var b=state.OwnerPlayer.PlayerBones;
                var l=b?.LeftPalm;var r=b?.RightPalm;
                if(l&&r){
                    pos.Hands=true;pos.Left=l.position;pos.Right=r.position;
                    pos.LeftRotation=l.rotation;pos.RightRotation=r.rotation;
                }
            }
            var p=track.Last;var o=track.Prior;int i0=row*Width;
            bool history=continuous && p.Frame==last.Frame && o.Frame==prior.Frame &&
                p.FirstPerson==pos.FirstPerson && o.FirstPerson==pos.FirstPerson;
            // Confidence and fill are per subject even if a neighbour owns the shadow atlas.
            var fill=useRaidBounce?state.RaidBounce:state.MeasuredBounceFill;
            rows[i0]=new Color(fill.r,fill.g,fill.b,history?1f:0f);
            rows[i0+11]=head?ViewPoint(pos.Head):Color.clear;
            var light=state.PaintedSun;
            if(UseLowLight)light*=state.KeySupport;
            light.a=BattleLighting.StrandShare(state);
            rows[i0+12]=light;
            // Column 14 is independent of the history, palm and head rows.
            // HeadRow copies it together with the actor's source-light budget.
            float daylight=useRaidBounce && !pos.FirstPerson && current.SunId!=0
                ? DaylightResponse.Strength(state) : 0f;
            // X remains daylight. YZW carry the dark diffuse base, the
            // actor's probe and its continuous mix. W<0 is a strict bypass.
            rows[i0+14]=useRaidBounce && !pos.FirstPerson && RaidWorldReady.IsBattleRaid
                ? DuskResponse.Field(state,daylight,observerSky) : new Color(daylight,0,0,-1);
            // A lamp supports the rig's existing secondary light. The dark room
            // response itself uses only the measured neutral field in the shader.
            // A sheltered receiver loses the unsupported fill. An exposed one
            // keeps more of EFT's own skylight, without manufacturing new energy.
            // Z controls face penumbra only. Do not feed the stylised value
            // back into the shadow history or apply it to a sensor or hands.
            float faceConfidence=0f;
            if(useRaidBounce && head && !pos.FirstPerson && RaidWorldReady.IsBattleRaid){
                float pixels=.075f*current.H*Mathf.Abs(current.Stable.m11) /
                    Mathf.Max(.05f,Vector3.Distance(current.Position,pos.Head));
                float key=state.PaintedSun.grayscale/Mathf.Max(.01f,state.ReferenceWhite);
                faceConfidence=RaidRelight.Band(32f,98f,pixels)*RaidRelight.Band(.04f,.15f,key)*
                    RaidRelight.Band(.04f,.30f,state.IndirectSupport);
            }
            rows[i0+13]=new Color(state.LocalSupport,Mathf.Clamp01(state.Sky),faceConfidence,0);
            // Frame-local head basis. These columns never alias motion, hand
            // or weather data and are copied unchanged when the head has a
            // distinct ambient receiver. Clear stale tracks on every view.
            rows[i0+15]=rows[i0+16]=Color.clear;
            if(useRaidBounce && head && !pos.FirstPerson && current.SunId!=0 && rows[8].a>0){
                float contact=ContactResponse.Strength(state);
                if(contact>0){
                    var forward=pos.Forward.normalized;
                    var up=a.Direction(Vector3.up);
                    up-=forward*Vector3.Dot(forward,up);
                    if(up.sqrMagnitude>.01f && forward.sqrMagnitude>.99f){
                        var u=current.ViewMatrix.MultiplyVector(up.normalized);
                        var f=current.ViewMatrix.MultiplyVector(forward);
                        rows[i0+15]=new Color(u.x,u.y,u.z,contact*faceConfidence);
                        rows[i0+16]=new Color(f.x,f.y,f.z,contact);
                    }
                }
            }
            rows[i0+10]=Color.clear;
            if(history){
                float rotation=Vector3.Angle(pos.Forward,p.Forward);
                float bodyWeight=Limit((pos.Body-p.Body).magnitude,.05f,.30f)*Limit(rotation,2f,18f);
                float headWeight=Limit((pos.Head-p.Head).magnitude,.05f,.28f)*Limit(Quaternion.Angle(pos.HeadRotation,p.HeadRotation),1.5f,14f);
                // A rapid change between the two old observations must not
                // reappear in the first stationary frame after a turn.
                if((p.Body-o.Body).sqrMagnitude>.30f*.30f || Vector3.Angle(p.Forward,o.Forward)>18)bodyWeight=0;
                if((p.Head-o.Head).sqrMagnitude>.28f*.28f || Quaternion.Angle(p.HeadRotation,o.HeadRotation)>14)headWeight=0;
                Pair(i0+1,pos.Body,p.Body,o.Body,bodyWeight);
                Pair(i0+3,pos.Head,p.Head,o.Head,headWeight);
                bool hands=pos.Hands && p.Hands && o.Hands;
                rows[i0+9]=hands?ViewPoint(pos.Left):Color.clear;
                rows[i0+10]=hands?ViewPoint(pos.Right):Color.clear;
                if(hands){
                    float left=Limit(Quaternion.Angle(pos.LeftRotation,p.LeftRotation),1,9)*Limit((pos.Left-p.Left).magnitude,.03f,.2f);
                    float right=Limit(Quaternion.Angle(pos.RightRotation,p.RightRotation),1,9)*Limit((pos.Right-p.Right).magnitude,.03f,.2f);
                    if((p.Left-o.Left).sqrMagnitude>.2f*.2f || Quaternion.Angle(p.LeftRotation,o.LeftRotation)>9)left=0;
                    if((p.Right-o.Right).sqrMagnitude>.2f*.2f || Quaternion.Angle(p.RightRotation,o.RightRotation)>9)right=0;
                    Pair(i0+5,pos.Left,p.Left,o.Left,left);
                    Pair(i0+7,pos.Right,p.Right,o.Right,right);
                }
            }
            // RS sometimes reports full sun on the side facing away from
            // the light. Slot 9 is unused on a third-person rig (W=0 keeps
            // it invalid as a hand). HeadRow inherits the same test.
            if(faceConfidence>0f && rows[8].a>0f && current.SunId!=0 && BattleLighting.Match416){
                // No palm motion is tracked for third-person subjects. Reuse
                // the invalid right-palm slot for the fringe trace confidence.
                float above=Vector3.Dot(a.Direction(Vector3.up),current.Sun);
                float front=Vector3.Dot(pos.Forward,current.Sun);
                rows[i0+10].r=faceConfidence*RaidRelight.Band(.36f,.81f,above)*
                    RaidRelight.Band(-.36f,.04f,front)*RaidRelight.Band(.05f,.32f,rows[9].b);
                float behind=RaidRelight.Band(.12f,.77f,-front);
                if(behind>0f){
                    Vector3 crown=pos.Head+a.Direction(Vector3.up)*.087f;
                    Color axis=ViewPoint(crown);axis.a=0f;
                    rows[i0+9]=axis;
                    rows[i0+13].a=behind*faceConfidence;
                }
            }
            track.Prior=p;track.Last=pos;
            return row;
        }
        internal int HeadRow(int actor,Color bounce){
            if(actor==0 || !(bounce.g>0f))return actor;
            if(headRows[actor]!=0)return headRows[actor];
            while(spare>0 && tracks[spare].Subject!=null)--spare;
            if(spare==0)return actor;
            int row=spare--;
            Array.Copy(rows,actor*Width,rows,row*Width,Width);
            rows[row*Width]+=bounce; // alpha stays unchanged for history confidence
            return headRows[actor]=row;
        }
        internal float StrandShare(SubjectEnvironment subject){
            if(!Ready)return 0f;
            for(int i=1;i<=Capacity;i++){
                if(Gfl2Ref.Same(tracks[i].Subject,subject))return rows[i*Width+12].a;
            }
            return 0f;
        }
        internal void Publish(){
            for(int i=1;i<=Capacity;i++)
                if(tracks[i].Subject!=null && tracks[i].Last.Frame!=current.Frame)tracks[i]=default;
            table.SetPixels(rows);table.Apply(false,false);
            prior=last;last=current;Ready=true;
        }
        internal void Break(){
            last=prior=default;Weight=0;Ready=false;
            Array.Clear(tracks,0,tracks.Length);
        }
        public void Dispose(){if(table)Object.Destroy(table);}
    }
}
