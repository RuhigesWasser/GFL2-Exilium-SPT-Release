using System;
using System.IO;
using System.Text;
using UnityEngine;

namespace Gfl2.MainMenu
{
    internal sealed partial class BridgeSceneStage
    {
        // Commandcenter Idle and Hint share a rest frame. The body carries
        // the aperture, the other twelve transforms are relative to the body.
        private sealed class OpticMotion
        {
            internal const int Count=13;
            internal readonly Vector3 Pivot;
            internal readonly byte[] Map;
            private readonly Track idle,hint;
            internal readonly Vector3[] Shift=new Vector3[Count];
            internal readonly Quaternion[] Turn=new Quaternion[Count];
            private float elapsed;
            internal float HintWeight;
            internal float Sweep { get; private set; }
            private sealed class Track
            {
                internal readonly int Frames;
                internal readonly float Duration;
                internal readonly Vector3[] Position;
                internal readonly Quaternion[] Rotation;
                internal Track(BinaryReader r){
                    Frames=r.ReadInt32();Duration=r.ReadSingle();
                    if(Frames<2||Frames>512||!(Duration>.1f && Duration<8.5f) ||
                       Mathf.Abs((Frames-1)-60*Duration)>.01f)throw new InvalidDataException("Optic timing");
                    Position=new Vector3[Frames*Count];Rotation=new Quaternion[Position.Length];
                    for(int i=0;i<Position.Length;i++){
                        Position[i]=new Vector3(r.ReadSingle(),r.ReadSingle(),r.ReadSingle());
                        var q=new Quaternion(r.ReadSingle(),r.ReadSingle(),r.ReadSingle(),r.ReadSingle());
                        if(!(Position[i].sqrMagnitude<4f) || !(Mathf.Abs(Quaternion.Dot(q,q)-1)<.0001f))
                            throw new InvalidDataException("Optic transform");
                        Rotation[i]=q;
                    }
                }
            }

            internal OpticMotion(string path,int vertices){
                using(var r=new BinaryReader(File.OpenRead(path))){
                    if(Encoding.ASCII.GetString(r.ReadBytes(8))!="BRANT001" || r.ReadInt32()!=vertices ||
                       r.ReadInt32()!=Count)throw new InvalidDataException("Optic skeleton does not match mesh");
                    Pivot=new Vector3(r.ReadSingle(),r.ReadSingle(),r.ReadSingle());
                    if((Pivot-new Vector3(0,.3253f,0)).sqrMagnitude>.000001f)throw new InvalidDataException("Optic pivot");
                    Map=r.ReadBytes(vertices);
                    foreach(byte j in Map)if(j>=Count)throw new InvalidDataException("Optic joint index");
                    idle=new Track(r);hint=new Track(r);
                    if(r.BaseStream.Position!=r.BaseStream.Length)throw new InvalidDataException("Optic clip length");
                }
            }
            // A turn ends before a new hint starts. Once the paired nod has
            // begun, the two peaks belong to one continuous authored gesture.
            // A return turn can wrap around the end of the source sequence.
            internal float RemainingMove(){
                float a=idle.Duration*3;
                float b=a+hint.Duration+idle.Duration*5;
                float segment(float start){
                    if(elapsed<start-2.20f || elapsed>=start+3.92f)return 0;
                    if(elapsed<start-.22f)return start-.22f-elapsed;
                    if(elapsed<start)return 0;
                    if(elapsed<start+hint.Duration)return start+hint.Duration-elapsed;
                    return start+3.92f-elapsed;
                }
                if(elapsed<3.92f-hint.Duration)return 3.92f-hint.Duration-elapsed;
                return Mathf.Max(segment(a),segment(b));
            }
            // Pick the same sample in the middle of the longer run of idle
            // cycles. This keeps all 13 joints moving while removing any new
            // pending gesture. Releasing the menu resumes from that idle phase.
            internal void ContinueIdle(){
                float half=idle.Duration*3+hint.Duration;
                float phase=elapsed>=half?elapsed-half:elapsed;
                elapsed=half+2*idle.Duration+Mathf.Repeat(phase,idle.Duration);
            }
            internal void Advance(float seconds){
                // Three breaths, a quick double bounce, five breaths, a second
                // bounce. The short ease matches velocities at both joins.
                float first=idle.Duration*3,half=first+hint.Duration,second=idle.Duration*5;
                elapsed=Mathf.Repeat(elapsed+seconds,half+second+hint.Duration);
                float t=elapsed>=half?elapsed-half:elapsed;
                // Turn inward to acknowledge the two accent beats. Returning
                // to the side takes longer than the initial lift.
                float Window(float firstBeat)=>Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(firstBeat-2.20f,firstBeat-.22f,elapsed))*
                    (1f-Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(firstBeat+1.27f,firstBeat+3.92f,elapsed)));
                float finalBeat=half+second;
                float accent=Window(first)+.64f*Window(finalBeat);
                // The second accent straddles the wrap.
                if(elapsed<2.6f)accent=.64f*(1f-Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(1.27f,3.92f,elapsed+hint.Duration)));
                Sweep=accent;
                float end=elapsed>=half?second:first;
                var track=t>=end?hint:idle;
                t=t>=end?t-end:Mathf.Repeat(t,idle.Duration);
                HintWeight=track==hint?Mathf.SmoothStep(0,1,Mathf.Min(t,track.Duration-t)/.12f):0f;
                const float ease=.088f;
                float u=Mathf.Min(t,track.Duration-t);
                if(u<ease){
                    float f=u/ease;
                    u=u*f*(2f-f);
                    t=t<ease?u:track.Duration-u;
                }
                float frame=t*(track.Frames-1)/track.Duration;
                int a=Mathf.Clamp((int)frame,0,track.Frames-2);
                float f1=Mathf.Clamp01(frame-a);
                for(int j=0;j<Count;j++){
                    int i=a*Count+j;
                    Shift[j]=Vector3.LerpUnclamped(track.Position[i],track.Position[i+Count],f1);
                    Turn[j]=Quaternion.SlerpUnclamped(track.Rotation[i],track.Rotation[i+Count],f1);
                }
                Shift[0]-=idle.Position[0];
                Turn[0]=Turn[0]*Quaternion.Inverse(idle.Rotation[0]);
            }
        }

        private OpticMotion _optic;
        private Vector3 _opticPivot;
        private float _opticRoll,_opticYaw;
        internal Vector4 ProjectionDrive { get; private set; }
        private Vector3 _beamFocus;
        // The first two components locate the housing. The last two are
        // retained for the previous framing study and never resize the UI.
        private Vector4 _companionFraming=new Vector4(.094f,-.146f,87f,39f);
        internal Vector2 ReceiverScale=new Vector2(1.36f,1.35f);
        internal float CompanionDistance=.702f, ReceiverDrop=17f, ReceiverTilt=0f;
        private Vector2 _restReceiver=new Vector2(.174f,.615f);
        private void LoadOpticClip(){
            if(!_antPose)return;
            try{
                _optic=new OpticMotion(Path.Combine(_assetsDir,"bridge_optic.bin"),_antBindVertices.Length);
                _log?.LogInfo("[Bridge] Companion Idle + Hint, 60 Hz, 13 joints, "+_antBindVertices.Length+" vertices.");
            }catch(Exception ex){_log?.LogWarning("[Bridge] Companion track unavailable: "+ex.Message);}
        }

        private void SkinOptic(){
            var track=_optic;
            for(int i=0;i<_antVertices.Length;i++){
                int j=track.Map[i];
                if(j==0)continue;
                Quaternion r=track.Turn[j];
                _antVertices[i]=track.Shift[j]+r*_antBindVertices[i];
                _antNormals[i]=r*_antBindNormals[i];
                _antRimNormal[i]=r*_antRestRimNormal[i];
                if(i<_antTangents.Length){
                    var t=_antRestTangents[i];Vector3 v=r*new Vector3(t.x,t.y,t.z);
                    _antTangents[i]=new Vector4(v.x,v.y,v.z,t.w);
                }
            }
            UploadAntSkin();
        }

        private void MoveCompanion(float dt){
            StepSelection(dt);
            _optic.Advance(dt);
            float weight=_optic.HintWeight;
            var cameraBasis=_bridgeCamLocalRot;
            var travel=AntRest*(_optic.Shift[0]*AntScale*(1f-.27f*weight));
            var relative=_optic.Turn[0]*Vector3.forward;
            var axis=_optic.Turn[0]*Vector3.up;
            float nod=Mathf.Asin(Mathf.Clamp(relative.y,-1f,1f));
            float bank=Mathf.Atan2(axis.x,axis.y);
            _opticRoll=Mathf.Clamp(-bank*Mathf.Rad2Deg-.8f,-5f,5f);
            float freeSweep=_quietDrive?_handoffSweep:_optic.Sweep;
            float attention=SelectionMix;
            float swing=Mathf.Lerp(freeSweep,.93f,attention);
            if(attention>0){
                Vector3 mean=AntRest*(Vector3.up*(.026f*AntScale));
                travel=Vector3.Lerp(travel,mean,.74f*attention);
                _opticRoll*=1-.71f*attention;
            }
            // Use the companion as the pivot of a real camera-space arc.
            // The selected E depth is retained when changing the aspect ratio.
            var rest=Quaternion.Inverse(cameraBasis)*(_antPivot16x9-_bridgeCamLocalPos);
            float scale=2f*Mathf.Tan(.5f*_bridgeCamFov*Mathf.Deg2Rad);
            float aspect=StageCamera.aspect;
            float visibleWidth=1080f*aspect;
            float zScale=CompanionDistance;
            float x=Mathf.Max(101f/zScale,visibleWidth*(_companionFraming.x+.019f*swing));
            // On a narrow screen the smaller field puts the emitter behind the
            // fourth pictogram. Align it to the space between the lower plates
            // with a static camera fit, independent of all moving transforms.
            float narrowLift=.033f*Mathf.InverseLerp(16f/9f,4f/3f,aspect);
            var ray=new Vector3((x-visibleWidth*.5f)/1080f,_companionFraming.y+narrowLift+.004f*swing,1f/scale);
            _opticPivot=_bridgeCamLocalPos+cameraBasis*(ray*(scale*rest.z*zScale))+travel;
            // While selecting, damp only this housing's parallax against the
            // breathing camera. Keep its own small motion, props and scene alive.
            if(attention>0 && HoloFlightProgress<.05f){
                var pull=Vector3.ClampMagnitude(StageCamera.transform.localPosition-_bridgeCamLocalPos,.010f);
                _opticPivot+=pull*(.87f*attention*(1f-Mathf.SmoothStep(0,1,HoloFlightProgress*20)));
            }
            float cant=Mathf.Clamp(nod*13f,-3.3f,3.3f)*(1-.76f*attention);
            _opticYaw=Mathf.Lerp(47.5f,31.5f,swing)+cant;
            // Sample actual lens channels once, before the optical solve. The
            // receiver history uses bounded delays instead of feedback from the
            // last UI position. Natural two-beat lifts stay in the original clip.
            ProjectionDrive=new Vector4(freeSweep,(_optic.Shift[0].y-.026f)/.026f,
                nod*Mathf.Rad2Deg-.9f,_opticRoll);
            SkinOptic();
            // The last nozzle is articulated independently of the housing.
            // Keep the core on the actual emitter as the legs retract.
            var exhaust=_antLift.parent;
            exhaust.localPosition=_optic.Shift[3]+_optic.Turn[3]*new Vector3(-.001f,.091f,-.053f);
            exhaust.localRotation=_optic.Turn[3];
            if(HoloFlightProgress<.221f){
                float z=ReceiverDepth(_restReceiver);
                var dest=StageCamera.ViewportToWorldPoint(new Vector3(_restReceiver.x,_restReceiver.y,z));
                AimCompanion(dest);
            }
        }
        private float ReceiverDepth(Vector2 image)
        {
            // Solve the screen-centre sightline at the requested side angle.
            // A fixed depth ratio puts the optic almost straight at the viewer.
            var p=StageCamera.transform.InverseTransformPoint(_antBody.parent.TransformPoint(_opticPivot));
            float side=Mathf.Atan2(-p.x,p.z)+Mathf.Deg2Rad*_opticYaw;
            float x=(2f*image.x-1f)*Mathf.Tan(.5f*StageCamera.fieldOfView*Mathf.Deg2Rad)*StageCamera.aspect;
            float s=Mathf.Sin(side),c=Mathf.Cos(side);
            float z=(s*p.z+c*p.x)/Mathf.Max(.18f,s+c*x);
            return Mathf.Max(StageCamera.nearClipPlane+.12f,Mathf.Clamp(z,.63f*p.z,1.035f*p.z));
        }

        // Solve for a ray through the actual lens. Its socket is not located
        // at the animated pivot, so a simple pivot.LookAt would miss the plate.
        private void AimCompanion(Vector3 target)
        {
            Transform parent=_antBody.parent;
            Vector3 to=parent.InverseTransformPoint(target)-_opticPivot;
            Vector3 socket=(_antEye.localPosition-_optic.Pivot)*AntScale;
            Vector3 ray=_antEye.localRotation*Vector3.forward;
            float proj=Vector3.Dot(socket,ray);
            float sq=to.sqrMagnitude-socket.sqrMagnitude+proj*proj;
            if(sq<=.0001f||to.sqrMagnitude<.0001f)return;
            Vector3 local=socket+ray*(Mathf.Sqrt(sq)-proj);
            var q=Quaternion.LookRotation(to,Vector3.up)*Quaternion.AngleAxis(_opticRoll,Vector3.forward)*
                  Quaternion.Inverse(Quaternion.LookRotation(local,Vector3.up));
            _antBody.localRotation=q;
            _antBody.localPosition=_opticPivot-q*(_optic.Pivot*AntScale);
            _antPlume.rotation=_antCore.rotation=_antAlert.rotation=StageCamera.transform.rotation;
        }
    }
}
