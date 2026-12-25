using System;
using System.Collections.Generic;
using UnityEngine;

namespace Gfl2.MainMenu
{
    internal sealed partial class BridgeSceneStage
    {
        // The stage uses the wardrobe's unarmed rig and cloth simulation. The
        // posture class is a model-level observation, not an animation stream.
        private sealed class StandingPose
        {
            internal string Style;
            internal Transform Root, Spine, Chest, Pelvis;
            internal readonly StandingArm[] Arms = new StandingArm[2];
            internal Quaternion TorsoPose, ChestPose;
            internal bool Applied;
            internal float Phase;
        }
        private sealed class StandingArm
        {
            internal Transform Collar, Shoulder, Elbow, Wrist, Hip, Index, Pinky;
            internal Quaternion CollarPose, UpperPose, LowerPose, HandPose;
            internal bool Left;
            internal void Store(){
                if(Collar!=null)CollarPose=Collar.localRotation;
                UpperPose=Shoulder.localRotation;
                LowerPose=Elbow.localRotation;
                HandPose=Wrist.localRotation;
            }
            internal void Restore(){
                if(Collar!=null)Collar.localRotation=CollarPose;
                if(Shoulder!=null)Shoulder.localRotation=UpperPose;
                if(Elbow!=null)Elbow.localRotation=LowerPose;
                if(Wrist!=null)Wrist.localRotation=HandPose;
            }
        }

        public bool NaturalStandingEnabled { get;set; } = true;

        private StandingPose BindStandingPose(SpawnedDollActor actor,Transform[] bones,Dictionary<string,int> ids)
        {
            if(bones==null||ids==null)return null;
            Transform Bone(string key)=>ids.TryGetValue(key,out int i)&&(uint)i<bones.Length?bones[i]:null;
            var motion=actor.MotionInstance;
            string model=motion?.GetType().GetProperty("SourceModel",AllFlags)?.GetValue(motion) as string;
            string role=null;
            if(!string.IsNullOrEmpty(model))Manifest.standingProfiles?.TryGetValue(model,out role);
            var pose=new StandingPose{Root=actor.Root.transform,Spine=Bone("Spine2_M"),Chest=Bone("Chest_M"),
                Pelvis=Bone("Root_M"),Style=role??"relaxed"};
            if(pose.Spine==null||pose.Chest==null||pose.Pelvis==null)return null;
            for(int i=0;i<2;i++){
                string id=i==0?"_L":"_R";
                var a=new StandingArm{Left=i==0,Collar=Bone("Scapula"+id),Shoulder=Bone("Shoulder"+id),
                    Index=Bone("IndexFinger1"+id),Pinky=Bone("PinkyFinger1"+id),
                    Elbow=Bone("Elbow"+id),Wrist=Bone("Wrist"+id),Hip=Bone("Hip"+id)};
                if(a.Shoulder==null||a.Elbow==null||a.Wrist==null||a.Hip==null||
                    !a.Elbow.IsChildOf(a.Shoulder)||!a.Wrist.IsChildOf(a.Elbow))return null;
                if(a.Collar!=null&&!a.Shoulder.IsChildOf(a.Collar))a.Collar=null;
                pose.Arms[i]=a;
            }
            _log?.LogInfo($"[Bridge] Standing pose model={model}, class={pose.Style}");
            return pose;
        }
        private void RestoreStance()
        {
            var p=_adjutantActor?.Stance;
            if(p==null||!p.Applied)return;
            if(p.Spine!=null)p.Spine.localRotation=p.TorsoPose;
            if(p.Chest!=null)p.Chest.localRotation=p.ChestPose;
            foreach(var arm in p.Arms)arm.Restore();
            p.Applied=false;
        }

        private static void SolveStandingArm(StandingPose p,StandingArm a,bool atHip,float breath)
        {
            Vector3 up=p.Root.up,front=p.Root.forward;
            float side=Vector3.Dot(a.Shoulder.position-p.Pelvis.position,p.Root.right)>=0 ? 1f : -1f;
            Vector3 outward=p.Root.right*side;
            if(a.Collar!=null){
                // Ease the shoulder girdle down slightly instead of rotating
                // the entire chain as a rigid arm.
                Vector3 span=a.Shoulder.position-a.Collar.position;
                if(span.sqrMagnitude>.0001f)
                    a.Collar.rotation=Quaternion.FromToRotation(span,span-up*(span.magnitude*(atHip?.046f:.093f))) * a.Collar.rotation;
            }
            Vector3 shoulder=a.Shoulder.position;
            Vector3 upper=a.Elbow.position-shoulder;
            Vector3 forearm=a.Wrist.position-a.Elbow.position;
            float u=upper.magnitude,v=forearm.magnitude,length=u+v;
            if(u<.05f||v<.05f)return;
            float lateral=Vector3.Dot(shoulder-p.Pelvis.position,outward);
            float hip=Vector3.Dot(a.Hip.position-p.Pelvis.position,outward);
            float waist=Mathf.Max(lateral+.04f*length,hip+length*.194f);
            Vector3 target,pole;
            if(p.Style=="front"){
                target=p.Pelvis.position+outward*(length*.082f)+up*(length*(a.Left?.074f:.018f))+
                    front*(length*(a.Left?.422f:.357f));
                pole=outward-front*.22f;
            }else if(p.Style=="cross"){
                target=p.Pelvis.position-outward*(length*.118f)+up*(length*(a.Left?.444f:.329f))+
                    front*(length*(a.Left?.424f:.335f));
                pole=outward*.98f-up*.70f+front*.35f;
            }else if(atHip){
                target=p.Pelvis.position+outward*waist+up*(length*.108f)+front*(length*.122f);
                pole=outward*.89f-front*.49f;
            }else{
                float reach=a.Left?.939f:.925f;
                float width=Mathf.Max(.14f*length+lateral,hip+length*.281f);
                float drop=Vector3.Dot(shoulder-p.Pelvis.position,up)-reach*length;
                target=p.Pelvis.position+up*drop+outward*width+
                    front*(length*((a.Left?.068f:.102f)+.004f*breath));
                pole=outward*.136f-front;
            }
            // Analytic two-link solve with the actual segment lengths. Never
            // scale the model, stretch the hands or write to the foot chain.
            Vector3 dir=(target-shoulder).normalized;
            float dist=Mathf.Clamp(Vector3.Distance(target,shoulder),Mathf.Abs(u-v)+.001f,length*.99f);
            float along=(dist*dist+u*u-v*v)/(2*dist);
            float height=Mathf.Sqrt(Mathf.Max(0,u*u-along*along));
            Vector3 elbowDelta=dir*along+Vector3.ProjectOnPlane(pole,dir).normalized*height;
            var hand=a.Wrist.rotation;
            a.Shoulder.rotation=Quaternion.FromToRotation(upper,elbowDelta)*a.Shoulder.rotation;
            a.Elbow.rotation=Quaternion.FromToRotation(a.Wrist.position-a.Elbow.position,
                                                      shoulder+dir*dist-a.Elbow.position)*a.Elbow.rotation;
            float keep=atHip?.68f:p.Style=="cross"?.015f:p.Style=="front"?.15f:.28f;
            a.Wrist.rotation=Quaternion.Slerp(a.Wrist.rotation,hand,keep);
            if((p.Style=="cross"||p.Style=="front") && a.Index!=null&&a.Pinky!=null){
                Vector3 knuckles=(a.Index.position+a.Pinky.position)*.5f-a.Wrist.position;
                Vector3 goal=p.Style=="cross"
                    ? -outward-front*(a.Left?.48f:.55f)+up*(a.Left?.32f:.16f)
                    : -outward*.67f-up-front*(a.Left?.13f:.04f);
                if(knuckles.sqrMagnitude>.00001f)
                    a.Wrist.rotation=Quaternion.FromToRotation(knuckles,goal)*a.Wrist.rotation;
            }
        }
        private void ApplyStandingPose()
        {
            var p=_adjutantActor?.Stance;
            if(!NaturalStandingEnabled||p==null||p.Applied||p.Root==null||!p.Root.gameObject.activeInHierarchy)return;
            p.TorsoPose=p.Spine.localRotation;
            p.ChestPose=p.Chest.localRotation;
            foreach(var arm in p.Arms)arm.Store();
            p.Applied=true;
            p.Phase=Mathf.Repeat(p.Phase+Mathf.Min(Time.unscaledDeltaTime,.06f)*Mathf.PI,Mathf.PI*2);
            float breath=Mathf.Sin(p.Phase);
            float lead=p.Style=="hipR"?-1:1;
            var up=p.Root.up;var forward=p.Root.forward;
            p.Spine.rotation=Quaternion.AngleAxis(lead*(1.62f+.18f*breath),forward)*p.Spine.rotation;
            p.Chest.rotation=Quaternion.AngleAxis(-lead*.93f,forward)*p.Chest.rotation;
            if(StageCamera!=null && HoloFlightProgress<.28f){
                // Face the viewer with the actual shoulder line, even when a
                // model uses a different armature correction at the root.
                Vector3 a=p.Arms[0].Shoulder.position,b=p.Arms[1].Shoulder.position;
                Vector3 normal=Vector3.Cross(b-a,up);
                if(Vector3.Dot(normal,forward)<0)normal=-normal;
                Vector3 aim=Vector3.ProjectOnPlane(StageRoot.transform.TransformPoint(_bridgeCamLocalPos)-(a+b)*.5f,up);
                float yaw=Mathf.Clamp(Vector3.SignedAngle(normal,aim,up),-10f,10f);
                float w=1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(.015f,.28f,HoloFlightProgress));
                p.Chest.rotation=Quaternion.AngleAxis(w*yaw,up)*p.Chest.rotation;
            }
            foreach(var a in p.Arms)
                SolveStandingArm(p,a,p.Style=="hips"||p.Style==(a.Left?"hipL":"hipR"),breath);
        }
    }
}
