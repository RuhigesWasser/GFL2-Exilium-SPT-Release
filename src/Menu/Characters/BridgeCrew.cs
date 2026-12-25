using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace Gfl2.MainMenu
{
    internal sealed partial class BridgeSceneStage
    {
        private static readonly Vector3[] ChartSeats={
            new Vector3(-17.824f,-.998f,-.18f),new Vector3(-14.315f,-.998f,1.79f),
            new Vector3(-10.7f,-.998f,.184f),new Vector3(-11.535f,-.998f,-1.776f)};
        private static readonly Vector3 ChartOverhead=new Vector3(-14.58f,3.59f,0);
        private sealed class MapPost
        {
            internal Vector3 Focus;
            internal Transform Shadow;
            internal readonly Transform[] Contacts=new Transform[2];
            internal object LightSubject;
            internal bool KeyBound,LampBound;
            internal void Release(){
                LightSubject=null;
                if(Shadow){Shadow.gameObject.SetActive(false);Destroy(Shadow.gameObject);}
            }
        }

        private float _rosterSeconds,_nextWatch=3.45f;
        private int _nextReader;
        private Material _heelShade,_bodyShade;
        private Mesh _footprint;
        private bool StartWatch(int anchor,float duration)
        {
            if(_rosterSeconds<_nextWatch || HoloFlightProgress>.04f)return false;
            for(int i=0;i<4;i++){
                int index=(_nextReader+i)%4;
                var who=_escortActors[index];
                if(who?.Post==null || who.Resident==null || !who.Resident.HasWatch || !who.Root)continue;
                if(index!=anchor)return false;
                _nextWatch=_rosterSeconds+duration+1.90f;
                _nextReader=(index+1)%4;
                return true;
            }
            return false;
        }

        private MapPost CreatePost(SpawnedDollActor actor)
        {
            var t=actor.Root.transform;
            var entry=Manifest.escortPoints?.Find(x=>x!=null&&x.slot==actor.Anchor);
            var post=new MapPost{Focus=ToVec3(entry?.lookAt,_holoTableLocalCenter+Vector3.up*.13f)};
            if(!_shaders.ContainsKey("ElmoLounge/RoomGlass"))return post;
            if(!_footprint){
                // The same soft mask and material serve the entire roster,
                // including swaps. Only the contact transforms are per member.
                _footprint=new Mesh{name="Bridge.Sole"};
                _footprint.vertices=new[]{new Vector3(-.5f,0,-.5f),new Vector3(.5f,0,-.5f),
                    new Vector3(.5f,0,.5f),new Vector3(-.5f,0,.5f)};
                _footprint.uv=new[]{Vector2.zero,Vector2.right,Vector2.one,Vector2.up};
                _footprint.triangles=new[]{0,2,1,0,3,2};
                _footprint.RecalculateNormals();_footprint.RecalculateBounds();
                _meshes.Add(_footprint);
                var mask=AntPattern("CrewSoftContact",(x,y)=>Mathf.Pow(Mathf.Max(0f,1f-x*x-y*y),2.25f));
                var tint=new Vector3(.003f,.012f,.018f);
                _heelShade=AntMaterial("CrewContact",mask,tint,.77f,false,3003);
                _bodyShade=AntMaterial("CrewCast",mask,tint,.48f,false,3002);
            }
            post.Shadow=AntNode("Map crew contact "+(actor.Anchor+1),StageRoot.transform);
            Vector3 center=t.localPosition;
            Transform Add(Vector3 target,Vector3 dir,float width,float length,Material material){
                target.y=DeckLevel(target,center.y)+.004f;
                var f=AntMeshNode("Map shadow",post.Shadow,_footprint,material);
                f.localPosition=target;
                f.localRotation=Quaternion.LookRotation(dir,Vector3.up);
                f.localScale=new Vector3(width,1f,length);
                return f;
            }
            Vector3 forward=t.localRotation*Vector3.forward;
            int side=0;
            foreach(var foot in actor.Resident.Footprints()){
                var pt=StageRoot.transform.InverseTransformPoint(foot);
                post.Contacts[side++]=Add(pt+forward*.035f,forward,.245f,.427f,_heelShade);
            }
            var toward=Vector3.ProjectOnPlane(center-ChartOverhead,Vector3.up);
            float length=Mathf.Clamp(toward.magnitude*.412f,.68f,1.55f);
            toward.Normalize();
            Add(center+toward*.105f,toward,.82f,.84f,_bodyShade);
            Add(center+toward*(length*.46f),toward,.91f,length*1.57f,_bodyShade);
            return post;
        }

        private void TickCrew(SpawnedDollActor actor, bool skipSecondary = false, bool halfRateSecondary = false)
        {
            if(actor==null || !actor.Root || !actor.Root.activeInHierarchy)return;
            var g=actor.Sight;
            RestoreGaze(g);
            actor.SetResidentSkin(actor.Resident != null && ResidentMotionEnabled && NaturalStandingEnabled);
            actor.StepPose(skipSecondary, halfRateSecondary);
            if(actor.Resident==null || !ResidentMotionEnabled || !NaturalStandingEnabled)return;
            actor.Resident.Apply(actor,Time.unscaledDeltaTime);
            FocusPost(actor);
            TrackShoeShadows(actor);
        }

        private void TrackShoeShadows(SpawnedDollActor actor)
        {
            var post=actor.Post;
            if(post==null || !post.Shadow)return;
            // Only the shadow moves to the projected contact. It never drives the rig.
            var tr=actor.Root.transform;
            for(int side=0;side<2;side++){
                var shadow=post.Contacts[side];
                var ankle=actor.Resident.Shoe(side);
                var toe=actor.Resident.Tip(side);
                if(!shadow || !ankle)continue;
                var p=StageRoot.transform.InverseTransformPoint(ankle.position);
                Vector3 forward=toe?StageRoot.transform.InverseTransformVector(toe.position-ankle.position):tr.localRotation*Vector3.forward;
                forward.y=0;
                if(forward.sqrMagnitude<.000025f)forward=tr.localRotation*Vector3.forward;
                forward.Normalize();
                var target=p+forward*.035f;
                target.y=DeckLevel(target,tr.localPosition.y)+.004f;
                shadow.localPosition=target;
                shadow.localRotation=Quaternion.LookRotation(forward,Vector3.up);
            }
        }

        private void FocusPost(SpawnedDollActor actor)
        {
            var g=actor.Sight;
            if(actor.Post==null || g==null || !g.Head)return;
            var t=actor.Root.transform;
            float u=_rosterSeconds+actor.Anchor*3.121f;
            var center=StageRoot.transform.TransformPoint(actor.Post.Focus);
            var target=center+t.right*(Mathf.Sin(u*.91f)*.23f+.113f*Mathf.Sin(u*.387f))
                     +t.forward*(Mathf.Sin(u*.48f)*.21f);
            // Direct attention to a different part of the physical relief per
            // member. Retain the authored weight shift and quiet glances.
            var stance=actor.Stance;
            if(stance!=null && stance.Spine)
                stance.Spine.rotation=Quaternion.AngleAxis(3.15f+.7f*Mathf.Sin(u*.79f),t.right)*stance.Spine.rotation;
            g.HeadPose=g.Head.localRotation;
            if(g.Neck)g.NeckPose=g.Neck.localRotation;
            if(g.Left)g.LeftPose=g.Left.localRotation;
            if(g.Right)g.RightPose=g.Right.localRotation;
            if(g.LeftIris)g.LeftPosition=g.LeftIris.localPosition;
            if(g.RightIris)g.RightPosition=g.RightIris.localPosition;
            g.Applied=true;
            Vector3 now=g.HeadAxis.sqrMagnitude>.88f?g.Head.TransformDirection(g.HeadAxis):t.forward;
            var socket=g.Left && g.Right?(g.Left.position+g.Right.position)*.5f:g.Head.position;
            var look=Quaternion.FromToRotation(now,target-socket);
            var limited=Quaternion.RotateTowards(Quaternion.identity,look,42f);
            float ratio=actor.Resident.InWatch?.56f:.81f;
            if(g.Neck)g.Neck.rotation=Quaternion.Slerp(Quaternion.identity,limited,.30f*ratio)*g.Neck.rotation;
            g.Head.rotation=Quaternion.Slerp(Quaternion.identity,limited,g.Neck?.70f*ratio:ratio)*g.Head.rotation;
            void Eye(Transform eye,Vector3 axis,Transform iris,Quaternion rest,float radius){
                if(!eye || axis.sqrMagnitude<.8f)return;
                var rotation=Quaternion.FromToRotation(eye.TransformDirection(axis),target-eye.position);
                eye.rotation=Quaternion.RotateTowards(Quaternion.identity,rotation,15f)*eye.rotation;
                if(iris)ProjectIris(eye,iris,rest,radius);
            }
            Eye(g.Left,g.LeftAxis,g.LeftIris,g.LeftPose,g.LeftRadius);
            Eye(g.Right,g.RightAxis,g.RightIris,g.RightPose,g.RightRadius);
        }

        // Only affect the local bridge camera's own character environments.
        // Lighting is evaluated toward the lamp and table in scene space so
        // a back-facing member receives the same key from the opposite side.
        private void FitMapKey(object env)
        {
            if(!DockLightingEnabled)return;
            var anchor=_subjectAnchor.GetValue(env);
            foreach(var member in _escortActors){
                if(member?.Post==null || !member.Root || !member.Root.activeInHierarchy ||
                   !ReferenceEquals(anchor,member.RigInstance))continue;
                Transform t=member.Root.transform;
                var p=member.Sight?.Head?member.Sight.Head.position:t.position+Vector3.up*1.45f;
                var sun=(StageRoot.transform.TransformPoint(ChartOverhead)-p).normalized;
                var basis=Quaternion.LookRotation(Vector3.ProjectOnPlane(t.position-StageCamera.transform.position,Vector3.up),Vector3.up);
                var sh=_rotateLight(SoftRoom,basis);
                for(int i=0;i<9;i++){sh[0,i]*=.51f;sh[1,i]*=.61f;sh[2,i]*=.69f;}
                var key=new Color(.56f,.735f,.837f,.81f);
                _sunDir.SetValue(env,sun);_shadowDir.SetValue(env,sun);
                _sunColor.SetValue(env,key);_keyColor.SetValue(env,key);
                _coefficients.SetValue(env,sh);_decode.SetValue(env,new Vector4(.40f,1f,0,0));
                member.Post.LightSubject=env;
                member.Post.KeyBound=true;
                return;
            }
        }

        private bool FitMapLamp(object layer,object env)
        {
            foreach(var member in _escortActors){
                if(member?.Post==null || !ReferenceEquals(member.Post.LightSubject,env) || !member.Root ||
                   !member.Root.activeInHierarchy)continue;
                var p=member.Root.transform.localPosition;
                var lit=new Vector3(Mathf.Clamp(p.x,-16.45f,-12.27f),-.074f,Mathf.Clamp(p.z,-.90f,.90f));
                lit=StageRoot.transform.TransformPoint(lit);
                ((Vector4[])_lampPos.GetValue(layer))[0]=new Vector4(lit.x,lit.y,lit.z,1);
                ((Vector4[])_lampColor.GetValue(layer))[0]=new Vector4(.073f,.794f,1.054f,1);
                ((Vector4[])_lampCone.GetValue(layer))[0]=new Vector4(.108f,1.64f,0,1);
                var axes=(Vector4[])_lampAxis.GetValue(layer);
                axes[0]=axes[4]=axes[8]=Vector4.zero;
                ((Light[])_chosen.GetValue(layer))[0]=null;
                member.Post.LampBound=true;
                return true;
            }
            return false;
        }
    }
}
