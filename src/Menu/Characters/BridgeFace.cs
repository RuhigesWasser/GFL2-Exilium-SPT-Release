using System;
using System.IO;
using System.Reflection;
using UnityEngine;
using Object=UnityEngine.Object;

namespace Gfl2.MainMenu
{
    internal sealed partial class BridgeSceneStage
    {
        private struct RestJoint
        {
            internal Vector3 Position,Scale;
            internal Quaternion Turn;
            internal void Store(Transform joint){
                Position=joint.localPosition;Turn=joint.localRotation;Scale=joint.localScale;
            }
            internal void Restore(Transform j){
                j.SetLocalPositionAndRotation(Position,Turn);j.localScale=Scale;
            }
            internal void Blend(Transform j,float amount){
                var scale=j.localScale;
                // Use a discrete visibility key for alternate hidden costume branches.
                bool switchBranch=(scale.sqrMagnitude<.002f)!=(Scale.sqrMagnitude<.002f);
                float u=switchBranch?(amount>.5f?1:0):amount;
                j.SetLocalPositionAndRotation(Vector3.LerpUnclamped(Position,j.localPosition,u),
                    Quaternion.SlerpUnclamped(Turn,j.localRotation,u));
                j.localScale=Vector3.LerpUnclamped(Scale,scale,u);
            }
        }
        private static Vector3 Eyes(AdjutantGaze g){
            if(g.Pair!=null)return g.Head.TransformPoint(g.Pair.Center);
            if(g.LeftIris&&g.RightIris)return (g.LeftIris.position+g.RightIris.position)*.5f;
            return g.Left&&g.Right?(g.Left.position+g.Right.position)*.5f:g.Head.position;
        }
        private static float PupilSpacing(AdjutantGaze g){
            float width=g.Pair!=null?g.Head.TransformVector(g.Pair.Left.Center-g.Pair.Right.Center).magnitude:
                g.Left&&g.Right?Vector3.Distance(g.Left.position,g.Right.position):0;
            return Mathf.Clamp(width,.054f,.097f);
        }
        private static void BlendLens(Camera camera,Vector3 pivot,Vector3 source,Quaternion before,float home,
            Vector3 destination,Quaternion to,float fov,float t){
            if(t<=0)return;
            if(t>=1){
                camera.transform.SetPositionAndRotation(destination,to);camera.fieldOfView=fov;return;
            }
            // Interpolate the optical axis and apparent size independently.
            // Straight world-space camera lerp sweeps the face out of the frame.
            var a=Quaternion.Inverse(before)*(pivot-source);
            var b=Quaternion.Inverse(to)*(pivot-destination);
            float x=Mathf.Tan(home*Mathf.Deg2Rad*.5f),y=Mathf.Tan(fov*Mathf.Deg2Rad*.5f);
            float scale=Mathf.Lerp(x,y,t);
            var q=Quaternion.Slerp(before,to,t);
            float depth=Mathf.Exp(Mathf.Lerp(Mathf.Log(Mathf.Max(.05f,a.z)),Mathf.Log(Mathf.Max(.05f,b.z)),t));
            var position=Vector2.Lerp(new Vector2(a.x,a.y)/(x*Mathf.Max(.05f,a.z)),
                new Vector2(b.x,b.y)/(y*Mathf.Max(.05f,b.z)),t);
            var delta=new Vector3(position.x*scale,position.y*scale,1)*depth;
            camera.transform.SetPositionAndRotation(pivot-q*delta,q);
            camera.fieldOfView=2*Mathf.Atan(scale)*Mathf.Rad2Deg;
        }
        private sealed class FaceTake:IDisposable
        {
            internal const float Intro=1.08f,Outro=.95f;
            internal float Clock;
            internal readonly SpawnedDollActor Actor;
            internal readonly FaceTrack Track;
            internal readonly Transform Frame;
            internal readonly FaceMedia Media;
            internal readonly FaceEffects Effects;
            internal readonly float InitialZoom;
            internal float Weight,Flight;
            private Passage _edge;
            private readonly BridgeSceneStage _stage;
            private readonly Transform[] _joints;
            private readonly RestJoint[] _base;
            private readonly bool[] _world;
            private readonly float[] _face;
            private readonly AccessoryFit _fittings;
            private readonly int[] _shape;
            private readonly Mesh _headMesh;
            private readonly int _shapeCount;
            private bool _applied;
            private readonly float _initialClip;
            private readonly Vector3 _pivot;
            private readonly ResidentOutfit _wardrobe;
            // The handoff was authored on an unarmed resident. Keep only an
            // accessory which the native pose already puts in a hand. The arm
            // remains on its approved track; the grip follows that arm.
            private sealed class CarriedProp
            {
                private readonly Transform joint,hand;
                private readonly bool[] local;
                private Vector3 offset;
                private Quaternion turn;
                internal bool Owns(int i)=>local[i];

                private CarriedProp(Transform root,Transform wrist,Transform[] bones)
                {
                    joint=root;hand=wrist;local=new bool[bones.Length];
                    for(int i=0;i<bones.Length;i++)
                        local[i]=bones[i]==root || bones[i].IsChildOf(root);
                }

                internal static CarriedProp Find(Transform[] joints,string[] names,
                    System.Collections.Generic.ICollection<string> allowed,Transform frame)
                {
                    if(allowed==null || allowed.Count==0)return null;
                    var members=new System.Collections.Generic.HashSet<Transform>();
                    for(int i=0;i<names.Length;i++)
                        if(allowed.Contains(names[i]))members.Add(joints[i]);
                    int left=Array.IndexOf(names,"Wrist_L"),right=Array.IndexOf(names,"Wrist_R");
                    int head=Array.IndexOf(names,"Head_M");
                    if(left<0 || right<0 || head<0)return null;
                    float radius=.14f*frame.TransformVector(Vector3.right).magnitude;
                    CarriedProp found=null;
                    foreach(var node in members){
                        // Exclude face accessories, unweighted scene roots and
                        // anything which could move an arm rather than a prop.
                        if(members.Contains(node.parent) || node.IsChildOf(joints[head]) ||
                           joints[left].IsChildOf(node) || joints[right].IsChildOf(node) ||
                           joints[head].IsChildOf(node) || node.localScale.sqrMagnitude<.002f)continue;
                        float a=(node.position-joints[left].position).magnitude;
                        float b=(node.position-joints[right].position).magnitude;
                        if(Mathf.Min(a,b)>radius || Mathf.Max(a,b)<=radius)continue;
                        if(found!=null)return null;
                        found=new CarriedProp(node,joints[a<b?left:right],joints);
                    }
                    return found;
                }

                internal void Store()
                {
                    offset=hand.InverseTransformPoint(joint.position);
                    turn=Quaternion.Inverse(hand.rotation)*joint.rotation;
                }

                internal void Apply(float amount)
                {
                    joint.SetPositionAndRotation(hand.TransformPoint(offset),hand.rotation*turn);
                    // The native scale was freshly sampled before this handoff.
                    // Do not accumulate scale changes or modify the live outfit.
                    joint.localScale*=Mathf.Clamp01(amount);
                }
            }
            private readonly System.Collections.Generic.ICollection<string> _propJoints;
            private CarriedProp _carry;
            private bool _gripResolved;
            private IDisposable _performance;
            private Action<float,bool> _samplePerformance;
            private ContactFit _contactFit;
            private bool _disposed;

            // This optional wardrobe extension owns just this take. Older
            // wardrobe versions and costumes without a prop keep their pose.
            private System.Collections.Generic.ICollection<string> BindPerformance(SpawnedDollActor actor,string model,string directory){
                var pack=actor.WardrobePack;
                var open=pack?.GetType().GetMethod("OpenPerformanceProps",AllFlags);
                if(open==null)return null;
                try{
                    _performance=open.Invoke(pack,new object[]{actor.RigInstance,BridgeLayer,true}) as IDisposable;
                    if(_performance==null)return null;
                    var type=_performance.GetType();
                    var joints=type.GetProperty("PerformanceJoints",AllFlags)?.GetValue(_performance) as System.Collections.Generic.ICollection<string>;
                    if(joints==null)throw new InvalidDataException("Missing accessory tracks");
                    _samplePerformance=(Action<float,bool>)Delegate.CreateDelegate(typeof(Action<float,bool>),_performance,type.GetMethod("SampleContact",AllFlags));
                    if(joints.Contains("Mask01"))_contactFit=ContactFit.For(actor,model,directory);
                    return joints;
                }catch(Exception e){
                    ReleasePerformance();
                    Plugin.Log?.LogWarning("[Contact] Accessory binding skipped for "+model+" "+e.GetBaseException().Message);
                    return null;
                }
            }
            private static void Release(string name,Action cleanup){
                try{cleanup();}
                catch(Exception ex){Plugin.Log?.LogWarning("[Contact] Could not release "+name+" "+ex.GetBaseException().Message);}
            }
            private void ReleasePerformance(){
                _samplePerformance=null;
                if(_contactFit!=null)Release("contact fit",_contactFit.Dispose);
                _contactFit=null;
                if(_performance!=null)Release("accessories",_performance.Dispose);
                _performance=null;
            }
            private readonly FieldInfo _heldField;
            private readonly Component _layer;
            internal bool Layered=>_layer;
            internal float Duration=>Track.Info.duration;
            internal FaceTake(BridgeSceneStage stage,SpawnedDollActor actor,FaceTrack track,string directory,float zoom){
                Actor=actor;_stage=stage;Track=track;
                var info=track.Info;InitialZoom=zoom;
                Clock=-(track.PassageData?.Lead??(Intro-.35f*zoom));
                _joints=new Transform[info.joints.Length];_world=new bool[_joints.Length];
                _base=new RestJoint[_joints.Length];
                for(int j=0;j<_joints.Length;j++){
                    if(!actor.JointIndex.TryGetValue(info.joints[j],out var at)||!actor.Joints[at])
                        throw new InvalidDataException("Unmatched joint "+info.joints[j]);
                    _joints[j]=actor.Joints[at];
                }
                foreach(var j in info.top)_world[j]=true;
                var mesh=_headMesh=actor.HeadRenderer.sharedMesh;
                if(!mesh||actor.FaceWeights==null)throw new InvalidDataException("Missing contact face mesh");
                _shapeCount=mesh.blendShapeCount;
                _shape=new int[info.channels.Length];_face=new float[_shape.Length];
                for(int j=0;j<_shape.Length;j++){
                    int index=mesh.GetBlendShapeIndex(info.channels[j]);
                    if(index<0||index>=_shapeCount||index>=actor.FaceWeights.Length)
                        throw new InvalidDataException("Unmatched face channel "+info.channels[j]);
                    _shape[j]=index;
                }
                var holder=MainMenuCast.As<Transform>(actor.RigInstance.GetType().GetProperty("Holder",AllFlags)?.GetValue(actor.RigInstance));
                if(!holder)throw new InvalidDataException("Display rig root");
                var cam=stage.StageCamera;
                _initialClip=cam.nearClipPlane;
                _pivot=Eyes(actor.Sight);
                var up=stage.StageRoot.transform.up;
                var axis=Vector3.ProjectOnPlane(cam.transform.position-_pivot,up);
                var basis=Quaternion.LookRotation(axis.normalized,up);
                float scale=holder.TransformVector(Vector3.right).magnitude;
                Frame=new GameObject("Bridge.Close."+info.model){layer=BridgeLayer}.transform;
                try{
                    Frame.SetParent(stage.StageRoot.transform,false);
                    Frame.localScale=Vector3.one*(scale/stage.StageRoot.transform.lossyScale.x);
                    Frame.SetPositionAndRotation(_pivot-basis*(Pos27(info.pivot)*scale),basis);
                    // The native studio presents its characters after ordinary
                    // transparent geometry. Use the actual refit layer sharing
                    // that depth buffer only when real emitters need it.
                    var assembly=actor.RigInstance.GetType().Assembly;
                    var held=assembly.GetType("Gfl2.Destroyer.SignatureHeldModel");
                    var available=assembly.GetType("Gfl2.Destroyer.SignatureHeldLayer")?
                        .GetProperty("Supported",AllFlags)?.GetValue(null);
                    _heldField=actor.RigInstance.GetType().GetField("HeldAppearance",AllFlags);
                    bool layered=(info.scenes.Length+info.sockets.Length)>0 &&
                        held!=null && _heldField!=null && available is bool ok && ok &&
                        _heldField.GetValue(actor.RigInstance)==null;
                    if(layered)Frame.SetParent(actor.Root.transform,true);
                    var props=_propJoints=BindPerformance(actor,info.model,directory);
                    _wardrobe=new ResidentOutfit(_joints,track,directory,props);
                    _fittings=AccessoryFit.Bind(_joints,track,_wardrobe,directory);
                    Media=new FaceMedia(Frame,info,directory);
                    Effects=new FaceEffects(stage,actor,Frame,info,directory,layered,_wardrobe);
                    if(stage._cinematicLens==null && File.Exists(Path.Combine(directory,"lens.json")))
                        stage._cinematicLens=new StudioLens(stage,directory);
                    if(layered){
                        _layer=actor.Root.AddComponent(held);
                        _heldField.SetValue(actor.RigInstance,_layer);
                    }
                }catch{Dispose();throw;}
            }
            // The resident skin may replace the shared mesh on the same renderer.
            // Indices from the old mesh are invalid even if both counts agree.
            internal bool HasBoundFace(){
                var head=Actor.HeadRenderer;
                return head&&_headMesh&&head.sharedMesh==_headMesh&&_headMesh.blendShapeCount==_shapeCount;
            }
            // Restore the input of the previous frame before the resident
            // animation, garment simulation and the normal gaze solver run.
            // A transition never samples the previous blended output.
            internal void Unapply(){
                if(!_applied)return;
                _applied=false;
                for(int j=0;j<_joints.Length;j++)if(_joints[j])_base[j].Restore(_joints[j]);
                var head=Actor.HeadRenderer;
                if(HasBoundFace())for(int i=0;i<_shape.Length;i++){
                    int ch=_shape[i];head.SetBlendShapeWeight(ch,_face[i]);Actor.FaceWeights[ch]=_face[i];
                }
            }
            private void Pose(float amount){
                if(amount<=0)return;
                var live=Actor.HeadRenderer;
                var data=Track.Value;
                for(int j=0;j<_joints.Length;j++)_base[j].Store(_joints[j]);
                for(int j=0;j<_shape.Length;j++)_face[j]=live.GetBlendShapeWeight(_shape[j]);
                _fittings?.Capture();
                _applied=true;
                int p=0;
                for(int j=0;j<_joints.Length;j++,p+=10){
                    var bone=_joints[j];
                    if(!_world[j])Place27(bone,data,p);
                    else{
                        bone.SetPositionAndRotation(Frame.TransformPoint(Pos27(data,p)),Frame.rotation*Rot27(data,p+3));
                        float parent=bone.parent.TransformVector(Vector3.right).magnitude;
                        bone.localScale=Pos27(data,p+7)*(Frame.lossyScale.x/Mathf.Max(.00001f,parent));
                    }
                }
                if(_edge!=null){
                    if(!_gripResolved){
                        _carry=CarriedProp.Find(_joints,Track.Info.joints,_propJoints,Frame);
                        _gripResolved=true;
                    }
                    _carry?.Store();
                    for(int j=0;j<_joints.Length;j++)
                        if(_carry==null || !_carry.Owns(j))_edge.Put(j,_joints[j],_base[j],_world[j],Frame);
                    _carry?.Apply(amount);
                }else if(Track.PassageData!=null){
                    Track.PassageData.ReleaseArm(Clock,_joints);
                }else if(amount<1){
                    for(int j=0;j<_joints.Length;j++)_base[j].Blend(_joints[j],amount);
                }
                _wardrobe.Apply(_joints,_base);
                _fittings?.Apply(_base,Clock);
                Actor.Resident?.ShowHeadStyle();
                for(int j=0;j<_shape.Length;j++){
                    int channel=_shape[j];
                    float weight=_edge?.Face(Track.Info.channels[j])??amount;
                    float value=Mathf.LerpUnclamped(_face[j],data[p+j],weight);
                    live.SetBlendShapeWeight(channel,value);
                    Actor.FaceWeights[channel]=value;
                }
            }
            internal bool Tick(float delta){
                var cam=_stage.StageCamera;
                Clock+=delta;
                var extension=Track.PassageData;
                if(Clock>=Duration+(extension?.Tail??Outro))return false;
                var t=Clock;
                Track.Sample(t);
                if(extension!=null){
                    _edge=extension.Sample(t,Duration)?extension:null;
                    Flight=_edge?.Flight??1f;
                    Weight=_edge?.Body??1f;
                }else{
                    float entry=Intro-.35f*InitialZoom;
                    Flight=EaseSelection((t+entry)/(.74f*entry))*(1-EaseSelection((t-Duration-.27f)/(Outro-.27f)));
                    Weight=EaseSelection((t+entry*.57f)/(entry*.48f))*
                        (1-EaseSelection((t-Duration)/(.54f*Outro)));
                }
                Pose(Weight);
                _samplePerformance?.Invoke(t,Weight>0f);
                var v=Track.Value;int lens=Track.Lens;
                var target=Frame.TransformPoint(Pos27(v,lens));
                var angle=Frame.rotation*Rot27(v,lens+3);
                float clearance=Mathf.Max(1,1.48f/cam.aspect);
                float fov=2*Mathf.Atan(12*clearance/Mathf.Max(10,v[lens+7]))*Mathf.Rad2Deg;
                if(t<0&&InitialZoom>0)_stage.FrameFace(InitialZoom,Actor.Sight);
                cam.nearClipPlane=Mathf.Lerp(_initialClip,.014f,Flight);
                BlendLens(cam,_pivot,cam.transform.position,cam.transform.rotation,cam.fieldOfView,target,angle,fov,Flight);
                Media.Step(t);
                Effects.Step(t);
                if(_stage._cinematicLens!=null)_stage._cinematicLens.Step(Track.Info.model,t);
                return true;
            }
            public void Dispose(){
                if(_disposed)return;
                _disposed=true;
                if(Media!=null)Release("media",Media.Dispose);
                Release("pose",Unapply);
                Release("camera",()=>{
                    if(_stage&&_stage.StageCamera)_stage.StageCamera.nearClipPlane=_initialClip;
                });
                Release("layer binding",()=>{
                    if(!ReferenceEquals(_layer,null)&&Actor.RigInstance!=null&&ReferenceEquals(_heldField.GetValue(Actor.RigInstance),_layer))
                        _heldField.SetValue(Actor.RigInstance,null);
                });
                Release("layer",()=>{if(_layer)Object.Destroy(_layer);});
                Release("lens",()=>_stage._cinematicLens?.Clear());
                ReleasePerformance();
                if(Effects!=null)Release("effects",Effects.Dispose);
                Release("frame",()=>{
                    if(Frame){Frame.gameObject.SetActive(false);Object.Destroy(Frame.gameObject);}
                });
            }
        }
        private FaceTake _take;
        private FaceTrack _recentTake;
        private float _zoomTarget,_faceZoom;
        private int _lastTouchFrame=-1;
        private string _lastTake;
        internal bool FaceBusy=>_take!=null||_zoomTarget>0||_faceZoom>0;
        internal bool Performing=>_take!=null;
        internal void RequestFaceExit(){if(!Performing)_zoomTarget=0;}
        private void FrameFace(float zoom,AdjutantGaze g){
            var cam=StageCamera;
            Vector3 eye=Eyes(g);
            Vector3 forward=(eye-cam.transform.position).normalized;
            var up=StageRoot.transform.up;
            var q=Quaternion.LookRotation(forward,up);
            float height=Mathf.Clamp(PupilSpacing(g)*5.6f,.34f,.49f);
            var dest=eye-q*(Vector3.forward*(height*65/24)+Vector3.up*(height*.045f));
            BlendLens(cam,eye,cam.transform.position,cam.transform.rotation,cam.fieldOfView,
                dest,q,2*Mathf.Atan(12f/65)*Mathf.Rad2Deg,EaseSelection(zoom));
        }
        private bool CanContact()=>
            Plugin.ContactForeground&&
            _adjutantActor?.Sight?.Head&&_adjutantActor.Root&&_adjutantActor.HeadRenderer&&
            _adjutantActor.HasCurrentFace()&&
            _adjutantActor.Resident!=null&&StageCamera&&StageRoot&&StageRoot.activeInHierarchy&&
            !IsHoloModeTarget&&HoloFlightProgress<.005f;
        internal bool PortraitHit(Vector2 vp,bool headOnly){
            if(!CanContact()||Performing)return false;
            var g=_adjutantActor.Sight;
            var eye=Eyes(g);
            var camera=StageCamera;
            var center=camera.WorldToViewportPoint(eye);
            if(center.z<=0)return false;
            var right=camera.WorldToViewportPoint(eye+camera.transform.right*PupilSpacing(g));
            float scale=(right.x-center.x)*camera.aspect;
            if(!(scale>0))return false;
            float dx=(vp.x-center.x)*camera.aspect/scale;
            float dy=(vp.y-center.y)/scale;
            if(headOnly){
                // A tilted face follows the actual projected line of the eyes.
                if(g.LeftIris&&g.RightIris){
                    var axis=camera.WorldToViewportPoint(g.LeftIris.position)-camera.WorldToViewportPoint(g.RightIris.position);
                    float tilt=Mathf.Atan2(axis.y,axis.x*camera.aspect);
                    if(Mathf.Abs(tilt)>Mathf.PI*.5f)tilt-=Mathf.Sign(tilt)*Mathf.PI;
                    float x=dx*Mathf.Cos(tilt)+dy*Mathf.Sin(tilt);
                    dy=dy*Mathf.Cos(tilt)-dx*Mathf.Sin(tilt);dx=x;
                }
                return dx*dx/(1.37f*1.37f)+(dy-.12f)*(dy-.12f)/(1.72f*1.72f)<=1;
            }
            return Mathf.Abs(dx)<(dy< -1.5f?3f:1.56f)&&dy<2f&&dy> -9f;
        }
        internal bool ZoomFace(Vector2 vp,float scroll){
            if(Performing||!CanContact()||Mathf.Abs(scroll)<.01f)return false;
            if(_zoomTarget<=0&&!PortraitHit(vp,false))return false;
            _zoomTarget=scroll>0?1f:0f;
            return true;
        }
        internal bool StartFace(Vector2 vp){
            if(!PortraitHit(vp,true)||_lastTouchFrame==Time.frameCount)return false;
            _lastTouchFrame=Time.frameCount;
            var actor=_adjutantActor;
            var model=actor.Resident.Model;
            var folder=Path.Combine(_assetsDir,"Interaction");
            try{
                if(string.IsNullOrEmpty(model)||Path.GetFileName(model)!=model)return false;
                // This model has a second equally weighted close head branch.
                string file=Path.Combine(folder,"Motions",model+".bin");
                string alternate=Path.Combine(folder,"Motions",model+".around.bin");
                if(File.Exists(alternate)&&UnityEngine.Random.value<.5f)file=alternate;
                // Some wardrobe models can be assigned to two distinct roles.
                // Share the authored interaction, not the incoming posture.
                string role=actor.ChoiceId;
                string binding=Path.ChangeExtension(file,".passage");
                if(!string.IsNullOrEmpty(role)){
                    var parts=role.Split('.');
                    if(parts.Length>1&&parts[1].Length>0&&parts[1].Length<=60&&
                       Array.TrueForAll(parts[1].ToCharArray(),c=>c>='a'&&c<='z'||c>='0'&&c<='9'||c=='_')){
                        string specific=Path.ChangeExtension(file,parts[1]+".passage");
                        if(File.Exists(specific))binding=specific;
                    }
                }
                _log.LogInfo("[Contact] Preparing "+actor.ChoiceId+" "+Path.GetFileName(file));
                if(_recentTake==null||_lastTake!=binding){
                    _recentTake=new FaceTrack(file,model,binding);_lastTake=binding;
                }
                if(_take!=null)return false;
                _take=new FaceTake(this,actor,_recentTake,folder,_faceZoom);
                _zoomTarget=_faceZoom=0;
                _log.LogInfo("[Contact] Begin "+actor.ChoiceId+" "+_recentTake.Info.clip+" "+_take.Duration.ToString("F3")+
                    " outfit=resident junction="+(_recentTake.PassageData?.Binding??"default")+" sounds="+_take.Media.Expected+" effects="+_take.Effects.Gates+
                    " layered="+_take.Layered+" particles="+_take.Effects.Emitters+" draws="+_take.Effects.SurfaceCount);
                return true;
            }catch(Exception e){
                _log.LogError("[Contact] Preparation failed "+model+" "+e);
                EndFace(false);
                return false;
            }
        }
        private void UpdateFace(float dt){
            try{
                if(!CanContact()||(_take!=null&&!ReferenceEquals(_take.Actor,_adjutantActor))){EndFace(false);return;}
                if(_take!=null){
                    if(!_take.HasBoundFace()){
                        _log.LogWarning("[Contact] Face mesh changed during "+_take.Track.Info.clip);
                        EndFace(false);
                        return;
                    }
                    if(!_take.Tick(dt))EndFace(true);
                }else if(_zoomTarget>0||_faceZoom>0){
                    _faceZoom=Mathf.MoveTowards(_faceZoom,_zoomTarget,dt*1.85f);
                    if(_faceZoom>0)FrameFace(_faceZoom,_adjutantActor.Sight);
                }
            }catch(Exception e){_log.LogError("[Contact] Playback stopped safely "+e);EndFace(false);}
        }
        private void EndFace(bool complete){
            _faceZoom=_zoomTarget=0;
            var shot=_take;_take=null;
            if(shot!=null){
                _log.LogInfo("[Contact] "+(complete?"Finish ":"Release ")+shot.Track.Info.clip+" events="+shot.Media.Triggered+
                    " audible="+shot.Media.Audible+" gates="+shot.Effects.Shown+"/"+shot.Effects.Gates);
                shot.Dispose();
            }
        }
        private void DropFace(){
            EndFace(false);_recentTake=null;_lastTake=null;
            _cinematicLens?.Dispose();_cinematicLens=null;
            _faceAssets?.Dispose();_faceAssets=null;
        }
    }
}
