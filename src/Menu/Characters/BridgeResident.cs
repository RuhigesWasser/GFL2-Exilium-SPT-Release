using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using UnityEngine;

namespace Gfl2.MainMenu
{
    internal sealed partial class BridgeSceneStage
    {
        // The second deck is gently pitched. Cache the actual floor triangles
        // before batching the scene. Query only at costume changes.
        private readonly List<DeckTriangle> _standingDeck=new List<DeckTriangle>();
        private struct DeckTriangle
        {
            internal Vector3 A,B,C;
            internal float Inv;
            internal bool Height(Vector3 point,out float y)
            {
                var d=point-A;
                float b=(d.x*C.z-d.z*C.x)*Inv,c=(B.x*d.z-B.z*d.x)*Inv;
                y=A.y+B.y*b+C.y*c;
                return b>=-.00001f && c>=-.00001f && b+c<=1.00001f;
            }
        }
        private readonly Dictionary<int,List<DeckTriangle>> _lowerDeck=new Dictionary<int,List<DeckTriangle>>();
        private static int DeckKey(int x,int z)=>x*256+z;
        private void RegisterStandingDeck(Mesh mesh,Matrix4x4 toStage,bool lower)
        {
            if(!mesh || !mesh.isReadable)return;
            var p=mesh.vertices;var indices=mesh.triangles;
            for(int i=0;i+2<indices.Length;i+=3){
                var a=toStage.MultiplyPoint3x4(p[indices[i]]);
                var b=toStage.MultiplyPoint3x4(p[indices[i+1]])-a;
                var c=toStage.MultiplyPoint3x4(p[indices[i+2]])-a;
                var normal=Vector3.Cross(b,c);
                if(Mathf.Abs(normal.y)<.00001f || Mathf.Abs(normal.normalized.y)<.85f)continue;
                var face=new DeckTriangle{A=a,B=b,C=c,Inv=-1f/normal.y};
                if(!lower){_standingDeck.Add(face);continue;}
                var lo=Vector3.Min(a,Vector3.Min(a+b,a+c));var hi=Vector3.Max(a,Vector3.Max(a+b,a+c));
                if(hi.y<-1.14f || lo.y>-.86f || hi.x< -20f || lo.x> -8f || lo.z>4f || hi.z< -4f)continue;
                // Repeated sole samples look up a half-metre bin, never the
                // entire floor batch. Adjacent triangles overlap at the seam.
                for(int x=Mathf.FloorToInt(2f*Mathf.Max(-20f,lo.x));x<=Mathf.FloorToInt(2f*Mathf.Min(-8f,hi.x));x++)
                    for(int z=Mathf.FloorToInt(2f*Mathf.Max(-4f,lo.z));z<=Mathf.FloorToInt(2f*Mathf.Min(4f,hi.z));z++){
                        int key=DeckKey(x,z);
                        if(!_lowerDeck.TryGetValue(key,out var list))_lowerDeck[key]=list=new List<DeckTriangle>();
                        list.Add(face);
                    }
            }
        }
        private float DeckLevel(Vector3 point,float nominal)
        {
            float highest=float.NegativeInfinity;
            var deck=_standingDeck;
            if(nominal<-.7f && !_lowerDeck.TryGetValue(DeckKey(Mathf.FloorToInt(point.x*2),Mathf.FloorToInt(point.z*2)),out deck))return nominal;
            foreach(var face in deck)
                if(face.Height(point,out float y) && Mathf.Abs(y-nominal)<.18f && y>highest)highest=y;
            return float.IsNegativeInfinity(highest)?nominal:highest;
        }

        // Read only the active costume. The pack contains the same local-joint
        // channels and blendshape names as the lounge resident player.
        private sealed class ResidentIdle
        {
            private BridgeSceneStage _stage;
            private Transform[] _joints;
            private Transform _root, _pelvis, _head;
            private float[] _samples, _zero, _steps, _wrapDelta;
            private ushort[] _index, _data;
            private string[] _names;
            private int[] _shape;
            private int _frames,_smile=-1;
            private float _elapsed, _yaw;
            private Vector3 _shift;
            private Quaternion _correction;
            private bool _placed;
            private ResidentIdle _watch;
            private bool _watching;
            internal bool InWatch=>_watching;
            internal bool HasWatch=>_watch!=null;
            internal IEnumerable<Vector3> Footprints(){
                foreach(var f in _feet)yield return _root.TransformPoint(f.Contact);
            }
            // One rigid transform maps the lounge trajectory to this deck station.
            // The station never follows the animated midpoint of the shoes.
            private Vector3 _referencePosition, _stationOrigin;
            internal Transform Shoe(int side)=>_feet[side].Ankle;
            internal Transform Tip(int side)=>_feet[side].Toe;
            internal void BindLong(SpawnedDollActor actor,Transform[] proxy,Dictionary<string,int> ids){
                _watch=Load(_stage,Path.Combine(_stage._assetsDir,"bridge_watch.bin"),actor,proxy,ids);
                if(_watch==null)return;
                _elapsed=Period*Mathf.Repeat(.66f+.381966f*actor.Anchor,1f);
            }
            private ResidentIdle Advance(SpawnedDollActor actor,float dt)
            {
                if(!_placed)return this;
                float step=Mathf.Clamp(dt,0,.10f);
                if(_watching){
                    _watch._elapsed+=step;
                    if(_watch._elapsed<_watch.Period)return _watch;
                    _elapsed=_watch._elapsed-_watch.Period;
                    _watching=false;
                }else{
                    _elapsed+=step;
                    if(_elapsed>=Period){
                        _elapsed=Mathf.Repeat(_elapsed,Period);
                        if(_watch!=null && _stage.StartWatch(actor.Anchor,_watch.Period)){
                            _watching=true;_watch._elapsed=_elapsed;_elapsed=0;return _watch;
                        }
                    }
                }
                return this;
            }
            private readonly Foot[] _feet = new Foot[2];
            internal string Model;
            internal float Duration, Period;
            internal int AnimatedChannels=>_index.Length;
            internal float Phase=>_elapsed/Period;

            private sealed class Foot
            {
                internal Transform Hip,Knee,Ankle,Toe;
                // The rest contact is only a reference for the projected shadow.
                internal Vector3 Contact;
            }

            static int Size(BinaryReader r,int max)
            {
                int n=r.ReadInt32();
                if(n<0 || n>max)throw new InvalidDataException("Resident channel count");
                return n;
            }
            static string Name(BinaryReader r){
                int length=r.ReadUInt16();
                if(length<1 || length>1024)throw new InvalidDataException("Resident name length");
                return Encoding.UTF8.GetString(r.ReadBytes(length));
            }
            static T[] Data<T>(BinaryReader r,int n,int bytes){
                byte[] raw=r.ReadBytes(checked(n*bytes));
                if(raw.Length!=n*bytes)throw new EndOfStreamException();
                var values=new T[n];Buffer.BlockCopy(raw,0,values,0,raw.Length);return values;
            }

            internal static ResidentIdle Load(BridgeSceneStage stage,string file,SpawnedDollActor actor,Transform[] proxy,Dictionary<string,int> ids)
            {
                string model=actor.MotionInstance?.GetType().GetProperty("SourceModel",AllFlags)?.GetValue(actor.MotionInstance) as string;
                if(string.IsNullOrEmpty(model) || proxy==null || ids==null || !File.Exists(file))return null;
                using(var stream=File.OpenRead(file))
                using(var b=new BinaryReader(stream))
                {
                    if(Encoding.ASCII.GetString(b.ReadBytes(8))!="BRIDLE01")throw new InvalidDataException("Resident pack version");
                    int count=Size(b,2048);
                    for(int i=0;i<count;i++){
                        string key=Name(b);
                        float scale=b.ReadSingle();
                        var offset=new Vector3(b.ReadSingle(),b.ReadSingle(),b.ReadSingle());
                        float yaw=b.ReadSingle();
                        int bytes=Size(b,16*1024*1024);
                        if(bytes<8 || bytes>stream.Length-stream.Position)throw new InvalidDataException("Resident range");
                        if(key!=model){stream.Position+=bytes;continue;}
                        if(b.ReadUInt32()!=0x314d4452)throw new InvalidDataException("Resident clip version");
                        int length=Size(b,32*1024*1024);
                        var player=new ResidentIdle{Model=model,_yaw=yaw,_stage=stage};
                        using(var body=new MemoryStream(b.ReadBytes(bytes-8),false))
                        using(var deflate=new DeflateStream(body,CompressionMode.Decompress))
                        using(var r=new BinaryReader(deflate))
                            player.Bind(r,length,actor,proxy,ids);
                        if(!(scale>.2f&&scale<4f) || offset.sqrMagnitude>1.5f)throw new InvalidDataException("Invalid frame");
                        return player;
                    }
                }
                return null;
            }

            // Some wardrobe heads carry only the weighted field hairstyle,
            // while both branches are present in the dorm motion. The dormant
            // branch is hidden by shrinking several siblings about one common
            // anchor. Read that scale from the clip instead of editing the mesh.
            private Transform _headStyle;
            private Transform[] _styleRoots;
            private StrandPair[] _strands;
            private void BindHeadStyle(SpawnedDollActor actor,Transform[] proxy,Dictionary<string,int> ids){
                if(!actor.HeadRenderer||!ids.TryGetValue("Head_M_Fight",out int n)||!ids.TryGetValue("Head_M_Dorm",out int d)||
                   (uint)n>=proxy.Length || (uint)d>=proxy.Length || !proxy[n] || proxy[n].parent!=_head)return;
                var skin=actor.HeadRenderer.bones;
                if(Array.IndexOf(skin,proxy[n])<0 || Array.IndexOf(skin,proxy[d])>=0)return;
                var roots=new List<Transform>();
                foreach(var item in ids){
                    if(!item.Key.StartsWith("HairFight_",StringComparison.Ordinal) &&
                       !item.Key.StartsWith("BangsFight_",StringComparison.Ordinal) && item.Key!="Head_M_Fight")continue;
                    if((uint)item.Value>=proxy.Length)continue;
                    var part=proxy[item.Value];
                    if(!part||part.parent!=_head||Array.IndexOf(_joints,part)<0)continue;
                    foreach(var bone in skin)
                        if(bone && (bone==part||bone.IsChildOf(part))){roots.Add(part);break;}
                }
                if(!roots.Contains(proxy[n])||roots.Count==1)return;
                _headStyle=proxy[n];_styleRoots=roots.ToArray();
                _strands=PairStyles(_head,ids,proxy,roots);
                if(ids.TryGetValue("Neck_M_Fight",out int tip)&&(uint)tip<proxy.Length)
                    FitNape(actor.HeadRenderer,skin,_headStyle,proxy[tip]);
            }
            internal void ShowHeadStyle(){
                if(!_headStyle)return;
                float s=_headStyle.localScale.x;
                if(s<.001f||s>.025f)return;
                var anchor=_headStyle.localPosition;
                foreach(var t in _styleRoots){
                    if((t.localScale-Vector3.one*s).sqrMagnitude>1e-7f)continue;
                    t.localPosition=anchor+(t.localPosition-anchor)/s;
                    t.localScale/=s;
                }
                foreach(var path in _strands)path.Follow();
            }

            private void Bind(BinaryReader r,int length,SpawnedDollActor actor,Transform[] proxy,Dictionary<string,int> ids)
            {
                Transform Joint(string name){
                    if(!ids.TryGetValue(name,out int i)||(uint)i>=proxy.Length||!proxy[i])
                        throw new InvalidDataException("Missing resident bone "+name);
                    return proxy[i];
                }
                _root=actor.Root.transform;
                _pelvis=Joint("Root_M");_head=Joint("Head_M");
                for(int i=0;i<2;i++){
                    string s=i==0?"_L":"_R";
                    _feet[i]=new Foot{Hip=Joint("Hip"+s),Knee=Joint("Knee"+s),Ankle=Joint("Ankle"+s)};
                    if(ids.TryGetValue("Toes"+s,out int toe) && (uint)toe<proxy.Length &&
                       proxy[toe] && proxy[toe].parent==_feet[i].Ankle)_feet[i].Toe=proxy[toe];
                }
                _joints=new Transform[Size(r,2048)];
                for(int i=0;i<_joints.Length;i++)_joints[i]=Joint(Name(r));
                BindHeadStyle(actor,proxy,ids);
                _names=new string[Size(r,512)];_shape=new int[_names.Length];
                var mesh=actor.HeadRenderer?actor.HeadRenderer.sharedMesh:null;
                for(int i=0;i<_names.Length;i++){
                    string name=Name(r);_names[i]=name;
                    int k=mesh?mesh.GetBlendShapeIndex(name):-1;
                    _shape[i]=k;
                }
                foreach(string name in new[]{"Mouth_Smile","Mouth_SmileI","Mouth_Smile_I_","Mouth_Up","Mouth_Confidence_Small_Left"}){
                    int i=Array.IndexOf(_names,name);
                    if(i>=0 && _shape[i]>=0){_smile=i;break;}
                }
                _frames=Size(r,2048);
                Duration=r.ReadSingle();
                if(_frames<2 || !(Duration>.25f && Duration<20f))throw new InvalidDataException("Resident timing");
                Period=Duration<2.5f?Duration*1.75f:Duration;
                int width=Size(r,65535),n=Size(r,width);
                if(width!=_joints.Length*10+_names.Length || 4L*width+6L*n+2L*n*_frames>length)
                    throw new InvalidDataException("Resident layout");
                _zero=Data<float>(r,width,4);_samples=new float[width];
                _index=Data<ushort>(r,n,2);_steps=Data<float>(r,n,4);_data=Data<ushort>(r,n*_frames,2);
                foreach(int k in _index)if(k>=width)throw new InvalidDataException("Resident index");
                // A few ordinary loops end with a small residual on the split
                // thigh/twist bones. Only compensate for the endpoint difference.
                // Compare rotations in the same quaternion hemisphere first.
                var first=(float[])_zero.Clone();
                var last=(float[])_zero.Clone();
                for(int i=0;i<n;i++){
                    first[_index[i]]+=_data[i*_frames]*_steps[i];
                    last[_index[i]]+=_data[(i+1)*_frames-1]*_steps[i];
                }
                // Only a material residual on a leg warrants a closure.
                // Hands, clothing and facial controls can have non-looping helper keys.
                float mismatch=0f;
                for(int j=0;j<_joints.Length;j++){
                    var bone=_joints[j];
                    if(!(_feet[0].Ankle.IsChildOf(bone)||_feet[1].Ankle.IsChildOf(bone)))continue;
                    int a=10*j, q=a+3;
                    float dot=0;
                    for(int k=q;k<q+4;k++)dot+=first[k]*last[k];
                    for(int k=a;k<a+10;k++){
                        bool quaternion=k>=q&&k<q+4;
                        float delta=(quaternion && dot<0?-first[k]:first[k])-last[k];
                        if(Mathf.Abs(delta)<.000004f)continue;
                        mismatch=Mathf.Max(mismatch,Mathf.Abs(delta));
                        if(_wrapDelta==null)_wrapDelta=new float[10*_joints.Length];
                        _wrapDelta[k]=delta;
                    }
                }
                if(mismatch<.0004f)_wrapDelta=null;
            }

            private void Sample()
            {
                Array.Copy(_zero,_samples,_samples.Length);
                float frame=Phase*(_frames-1);
                int a=(int)frame,b=Math.Min(a+1,_frames-1);
                float u=frame-a;
                for(int k=0,i=0;i<_index.Length;i++,k+=_frames){
                    int x=_data[k+a];
                    _samples[_index[i]]+=(x+(_data[k+b]-x)*u)*_steps[i];
                }
                float left=(1f-Phase)*Period;
                if(_wrapDelta!=null && left<.18f){
                    float blend=Mathf.SmoothStep(1f,0f,left/.18f);
                    for(int j=0;j<_wrapDelta.Length;j++)_samples[j]+=_wrapDelta[j]*blend;
                }
                for(int i=0,k=0;i<_joints.Length;i++,k+=10){
                    var t=_joints[i];
                    t.localPosition=new Vector3(_samples[k],_samples[k+1],_samples[k+2]);
                    t.localRotation=new Quaternion(_samples[k+3],_samples[k+4],_samples[k+5],_samples[k+6]).normalized;
                    t.localScale=new Vector3(_samples[k+7],_samples[k+8],_samples[k+9]);
                }
            }

            private void Expression(SpawnedDollActor actor)
            {
                var head=actor.HeadRenderer;
                if(!actor.HasCurrentFace())return;
                int offset=_joints.Length*10;
                for(int i=0;i<_names.Length;i++){
                    int k=_shape[i];if(k<0 || k>=actor.FaceWeights.Length)continue;
                    string name=_names[i];
                    float target=_samples[offset+i];
                    // Preserve the portrait engine's timed blinks. Ease the
                    // neutral brow and keep a closed-mouth resting expression.
                    if(name.StartsWith("Eyes_Close",StringComparison.Ordinal))
                        target=Mathf.Max(target,head.GetBlendShapeWeight(k));
                    else if(name.StartsWith("Brow_In_Down",StringComparison.Ordinal))target*=.48f;
                    else if(name=="Eyes_Suprise"||name=="Eyes_Surprise")target*=.50f;
                    else if(i==_smile)target=name=="Mouth_Smile"?Mathf.Clamp(17f+.55f*target,17f,52f):
                        Mathf.Clamp(9f+.7f*target,9f,37f);
                    if(Mathf.Abs(head.GetBlendShapeWeight(k)-target)>.003f)head.SetBlendShapeWeight(k,target);
                    actor.FaceWeights[k]=target;
                }
            }

            // Evaluate the actual skinned soles once per costume. Bone weights
            // exclude loose coats, tails and accessories hanging below a heel.
            private Vector2 MeasureSoles(Vector3 offset)
            {
                float scale=_root.localScale.y;
                var toDeck=Matrix4x4.TRS(_root.localPosition,_root.localRotation,_root.localScale);
                var heights=new[]{float.PositiveInfinity,float.PositiveInfinity};
                var left=_root.InverseTransformPoint(_feet[0].Ankle.position);
                var right=_root.InverseTransformPoint(_feet[1].Ankle.position);
                try{
                    foreach(var smr in _root.GetComponentsInChildren<SkinnedMeshRenderer>(true)){
                        Mesh mesh=smr.sharedMesh;
                        if(!mesh || !mesh.isReadable)continue;
                        var bones=smr.bones;
                        var side=new int[bones.Length];
                        bool hasLegs=false;
                        for(int k=0;k<bones.Length;k++)
                            for(int j=0;j<2;j++)
                                if(bones[k] && bones[k].IsChildOf(_feet[j].Ankle)){
                                    side[k]=j+1;hasLegs=true;
                                }
                        if(!hasLegs)continue;
                        var weights=mesh.boneWeights;
                        if(weights.Length!=mesh.vertexCount)continue;
                        // Skin in rig coordinates. BakeMesh can include the
                        // renderer parent's scale, which would scale a heel
                        // correction twice and leave a visible air gap.
                        var bind=mesh.bindposes;
                        var vertices=mesh.vertices;
                        if(bind.Length!=bones.Length)continue;
                        var palette=new Matrix4x4[bones.Length];
                        var inverse=_root.worldToLocalMatrix;
                        for(int i=0;i<bones.Length;i++)
                            if(bones[i])palette[i]=inverse*bones[i].localToWorldMatrix*bind[i];
                        for(int i=0;i<weights.Length && i<vertices.Length;i++){
                            int index=weights[i].boneIndex0;
                            if((uint)index>=side.Length || side[index]==0 || weights[i].weight0<.30f)continue;
                            int foot=side[index]-1;
                            var w=weights[i];var v=vertices[i];
                            var p=palette[index].MultiplyPoint3x4(v)*w.weight0;
                            if(w.weight1>0)p+=palette[w.boneIndex1].MultiplyPoint3x4(v)*w.weight1;
                            if(w.weight2>0)p+=palette[w.boneIndex2].MultiplyPoint3x4(v)*w.weight2;
                            if(w.weight3>0)p+=palette[w.boneIndex3].MultiplyPoint3x4(v)*w.weight3;
                            var ankle=foot==0?left:right;
                            if(p.y>ankle.y+.01f || (p-ankle).sqrMagnitude>=.15f)continue;
                            var q=toDeck.MultiplyPoint3x4(p+offset);
                            heights[foot]=Mathf.Min(heights[foot],(q.y-_stage.DeckLevel(q,_root.localPosition.y))/scale);
                        }
                    }
                }catch(Exception e){Plugin.Log?.LogWarning("[Bridge] Sole measurement unavailable: "+e.Message);}
                return new Vector2(heights[0],heights[1]);
            }

            internal void Apply(SpawnedDollActor actor,float dt)
            {
                var sight=actor.Sight;
                Vector3 Eye()=>sight?.Left && sight.Right?(sight.Left.position+sight.Right.position)*.5f:_head.position;
                Vector3 before=_placed?Vector3.zero:_root.InverseTransformPoint(Eye());
                var player=Advance(actor,dt);
                player.Sample();
                player.ShowHeadStyle();
                if(!_placed){
                    _correction=Quaternion.AngleAxis(-_yaw,_root.up);
                    _referencePosition=_pelvis.localPosition;
                    _stationOrigin=_root.InverseTransformPoint(_pelvis.position);
                }
                _pelvis.rotation=_correction*_pelvis.rotation;
                if(!_placed){
                    // Maintain the selected lens composition while anchoring
                    // the lower body to the actual deck, not to the camera.
                    Vector3 difference=before-_root.InverseTransformPoint(Eye());
                    _shift=new Vector3(difference.x,0,difference.z);
                    if(actor.AtTable){
                        var center=_root.InverseTransformPoint((_feet[0].Ankle.position+_feet[1].Ankle.position)*.5f);
                        _shift=new Vector3(-center.x,0,-center.z);
                    }
                    var contact=MeasureSoles(_shift);
                    float baseline=Mathf.Min(contact.x,contact.y);
                    var framing=_shift;
                    if(!float.IsInfinity(baseline))framing.y=-baseline;
                    if(!actor.AtTable && _stage.FrameResident(actor,framing)){
                        contact=MeasureSoles(_shift);
                        baseline=Mathf.Min(contact.x,contact.y);
                    }
                    if(!float.IsInfinity(baseline))_shift.y=-baseline;
                    _placed=true;
                    _pelvis.position+=_root.TransformVector(_shift);
                    foreach(var foot in _feet)
                        foot.Contact=_root.InverseTransformPoint(foot.Ankle.position);
                    Plugin.Log.LogInfo("[Bridge] Lounge idle "+Model+" period="+Period+" eyes="+_root.InverseTransformPoint(Eye()).ToString("F4")+" prior="+before.ToString("F4"));
                }else{
                    // Apply the same yaw to translation and rotation. Each sample
                    // is absolute, so a step cannot accumulate across loops.
                    var delta=_pelvis.parent.TransformVector(_pelvis.localPosition-_referencePosition);
                    _pelvis.position=_root.TransformPoint(_stationOrigin+_shift)+_correction*delta;
                }
                player.Expression(actor);
            }
        }

        // A portrait occupies the same slot for every outfit. Measure once
        // in the selected bridge camera, even if a change happened mid-flight.
        // Adjust scale about the grounded root so no lift is applied to a foot.
        private bool FrameResident(SpawnedDollActor actor,Vector3 offset)
        {
            var gaze=actor.Sight;
            if(gaze==null || !gaze.Left || !gaze.Right || !StageRoot)return false;
            var root=actor.Root.transform;
            var fromWorld=Quaternion.Inverse(StageRoot.transform.rotation*_bridgeCamLocalRot);
            var origin=StageRoot.transform.TransformPoint(_bridgeCamLocalPos);
            var basePoint=fromWorld*(root.position-origin);
            var vector=fromWorld*((gaze.Left.position+gaze.Right.position)*.5f+root.TransformVector(offset)-root.position);
            var eye=basePoint+vector;
            if(eye.z<.1f)return false;
            float half=Mathf.Tan(.5f*_bridgeCamFov*Mathf.Deg2Rad);
            float slope=eye.y/eye.z;
            float desired=Mathf.Clamp(slope,.116f*half,.370f*half);
            if(Mathf.Abs(slope-desired)<.00001f)return false;
            float denominator=vector.y-desired*vector.z;
            if(denominator<.1f)return false;
            float factor=Mathf.Clamp((desired*basePoint.z-basePoint.y)/denominator,.90f,1.055f);
            root.localScale*=factor;
            gaze.LeftRadius*=factor;gaze.RightRadius*=factor;
            return true;
        }
        public bool ResidentMotionEnabled {get;set;}=true;
    }
}
