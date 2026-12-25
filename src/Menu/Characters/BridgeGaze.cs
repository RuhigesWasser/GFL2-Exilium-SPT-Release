using System;
using System.Collections.Generic;
using RootMotion.FinalIK;
using UnityEngine;

namespace Gfl2.MainMenu
{
    internal sealed partial class BridgeSceneStage
    {
        // Bind the host's look-at solver to the live proxy skeleton, after the
        // wardrobe pose and expression pass. No persistent component on the avatar.
        private sealed class AdjutantGaze
        {
            internal Transform Root, Neck, Head, Left, Right, LeftIris, RightIris;
            internal Vector3 LeftPosition, RightPosition;
            internal float LeftRadius, RightRadius;
            internal IKSolverLookAt Solver;
            internal Quaternion NeckPose, HeadPose, LeftPose, RightPose;
            internal bool Applied, Failed;
            internal Vector3 HeadAxis,LeftAxis,RightAxis,NeckAxis;
            internal Quaternion LeftTipPose,RightTipPose;
            internal LensPair Pair;
        }
        private bool _gazeEnabled=true;
        // Dorm look-at chain: equal torso/head weights and full binocular aim.
        private Vector3 _lookWeights=new Vector3(.5f,.5f,1f);

        public bool AdjutantGazeEnabled
        {
            get => _gazeEnabled;
            set
            {
                if (_gazeEnabled==value) return;
                RestoreAdjutantGaze();
                _gazeEnabled=value;
            }
        }

        private static AdjutantGaze BindAdjutantGaze(Transform root, Transform[] proxy, Dictionary<string,int> ids)
        {
            if (proxy==null || ids==null) return null;
            Transform Bone(string key)=>ids.TryGetValue(key,out int i) && (uint)i<proxy.Length?proxy[i]:null;
            var g=new AdjutantGaze {Root=root,Head=Bone("Head_M"),Neck=Bone("Neck_M"),
                                     Left=Bone("Face_Base_Eye_L"),Right=Bone("Face_Base_Eye_R")};
            if(g.Head==null)return null;
            if(g.Neck!=null && !g.Head.IsChildOf(g.Neck))g.Neck=null;
            // The eye tips carry the iris. The base joints rotate them about
            // their sockets. An incomplete pair leaves gaze to the head chain.
            if(g.Left==null||g.Right==null||!g.Left.IsChildOf(g.Head)||!g.Right.IsChildOf(g.Head))
                g.Left=g.Right=null;
            if(g.Left!=null)
            {
                Transform l=Bone("Face_Eye_L"),r=Bone("Face_Eye_R");
                if(l!=null&&r!=null&&l.parent==g.Left&&r.parent==g.Right)
                {
                    g.LeftIris=l;g.RightIris=r;
                }
            }
            return g;
        }

        // These portrait rigs attach an iris surface to the end of a long
        // eye joint. Rotating that whole lever as if it were the globe sends
        // the iris into the eyelid. Find the actual extent of each eye in bind
        // space once for the current head, independent of character and skin.
        private void BindIrisSurfaces(AdjutantGaze g,Mesh mesh,Transform[] bones,bool portrait)
        {
            if(g==null||!mesh || !mesh.isReadable)return;
            var bind=mesh.bindposes;
            Vector3 OpticalAxis(Transform joint){
                int idx=joint?Array.IndexOf(bones,joint):-1;
                return idx>=0 && idx<bind.Length?bind[idx].MultiplyVector(Vector3.forward).normalized:Vector3.zero;
            }
            g.HeadAxis=OpticalAxis(g.Head);g.NeckAxis=OpticalAxis(g.Neck);
            g.LeftAxis=OpticalAxis(g.Left);g.RightAxis=OpticalAxis(g.Right);
            if(g.LeftIris==null||g.RightIris==null)return;
            float spacing=Vector3.Distance(g.Left.position,g.Right.position);
            g.LeftRadius=g.RightRadius=spacing*.2f;
            int li=Array.IndexOf(bones,g.LeftIris),ri=Array.IndexOf(bones,g.RightIris);
            if(li<0||ri<0)return;
            var vertices=mesh.vertices;
            var weights=mesh.boneWeights;
            if(weights.Length!=vertices.Length||li>=bind.Length||ri>=bind.Length)return;
            if(portrait && BindLensPair(g,bones,bind,vertices,weights,li,ri))return;
            float Radius(int id,Transform iris){
                int count=0;
                Vector3 min=Vector3.positiveInfinity,max=Vector3.negativeInfinity;
                for(int i=0;i<weights.Length;i++){
                    if(weights[i].boneIndex0!=id || weights[i].weight0<.95f)continue;
                    Vector3 p=bind[id].MultiplyPoint3x4(vertices[i]);
                    min=Vector3.Min(min,p);max=Vector3.Max(max,p);count++;
                }
                float r=.5f*Mathf.Min(iris.TransformVector((max.x-min.x)*Vector3.right).magnitude,
                                       iris.TransformVector((max.y-min.y)*Vector3.up).magnitude);
                return count>=4 && r>.001f && r<spacing*.46f?r:spacing*.2f;
            }
            g.LeftRadius=Radius(li,g.LeftIris);
            g.RightRadius=Radius(ri,g.RightIris);
            _log?.LogInfo($"[Bridge] Iris extents (m) {g.LeftRadius:F5}/{g.RightRadius:F5}, socket spacing {spacing:F5}.");
        }

        // Preserve FinalIK's optical direction and use the local dimensions for
        // the translation of the flat iris. Restore the authored pivot every frame.
        private static void ProjectIris(Transform eye,Transform iris,Quaternion rest,float radius)
        {
            var arm=iris.position-eye.position;
            float len=arm.magnitude;
            if(len<=radius||radius<=0f)return;
            var neutral=eye.parent.rotation*rest*Quaternion.Inverse(eye.rotation)*arm;
            iris.position=eye.position+Vector3.Lerp(neutral,arm,radius/len);
        }

        private void RestoreAdjutantGaze()=>RestoreGaze(_adjutantActor?.Sight);

        private static void RestoreGaze(AdjutantGaze g)
        {
            if (g==null || !g.Applied)return;
            if(g.Neck!=null)g.Neck.localRotation=g.NeckPose;
            if(g.Head!=null)g.Head.localRotation=g.HeadPose;
            if(g.Left!=null)g.Left.localRotation=g.LeftPose;
            if(g.Right!=null)g.Right.localRotation=g.RightPose;
            if(g.LeftIris!=null)g.LeftIris.localPosition=g.LeftPosition;
            if(g.RightIris!=null)g.RightIris.localPosition=g.RightPosition;
            if(g.Pair!=null){
                g.LeftIris.localRotation=g.LeftTipPose;
                g.RightIris.localRotation=g.RightTipPose;
            }
            g.Applied=false;
        }

        private void ApplyAdjutantGaze()
        {
            var g=_adjutantActor?.Sight;
            if(!_gazeEnabled||g==null||g.Failed||g.Head==null||g.Root==null||
               !g.Root.gameObject.activeInHierarchy||StageCamera==null||g.Applied)return;
            float progress=HoloFlightProgress;
            float weight=1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(.015f,.285f,progress));
            if(weight<=.0001f)return;
            Vector3 target=StageCamera.transform.position;
            Vector3 offset=target-g.Head.position;
            if(offset.sqrMagnitude<.04f)return;
            float forward=Vector3.Dot(offset.normalized,g.Root.forward);
            weight*=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.19f,.60f,forward));
            if(weight<=.0001f)return;
            try
            {
                if(g.Solver==null)
                {
                    var spine=g.Neck!=null?new[]{g.Neck}:Array.Empty<Transform>();
                    var eyes=g.Left!=null&&g.Right!=null?new[]{g.Left,g.Right}:Array.Empty<Transform>();
                    var solver=new IKSolverLookAt { clampSmoothing=2 };
                    if(!solver.SetChain(spine,g.Head,eyes,g.Root))
                        throw new InvalidOperationException("Look-at chain did not initialise.");
                    // Initial animation frames vary in yaw and pitch. Measure
                    // the visual axis at bind, independent of that first frame.
                    if(g.HeadAxis.sqrMagnitude>.9f)solver.head.axis=g.HeadAxis;
                    if(g.Neck && g.NeckAxis.sqrMagnitude>.9f)solver.spine[0].axis=g.NeckAxis;
                    if(eyes.Length==2){
                        if(g.LeftAxis.sqrMagnitude>.9f)solver.eyes[0].axis=g.LeftAxis;
                        if(g.RightAxis.sqrMagnitude>.9f)solver.eyes[1].axis=g.RightAxis;
                    }
                    g.Solver=solver;
                    _log?.LogInfo($"[Bridge] FinalIK look-at ready: {_adjutantActor.ChoiceId}, neck={spine.Length}, eyes={eyes.Length}");
                }
                g.HeadPose=g.Head.localRotation;
                if(g.Neck!=null)g.NeckPose=g.Neck.localRotation;
                if(g.Left!=null)g.LeftPose=g.Left.localRotation;
                if(g.Right!=null)g.RightPose=g.Right.localRotation;
                if(g.LeftIris!=null)g.LeftPosition=g.LeftIris.localPosition;
                if(g.RightIris!=null)g.RightPosition=g.RightIris.localPosition;
                g.Applied=true;
                g.Solver.SetLookAtWeight(weight,_lookWeights.x,_lookWeights.y,_lookWeights.z,.5f,.5f,.5f);
                if(g.Pair!=null){
                    g.LeftTipPose=g.LeftIris.localRotation;
                    g.RightTipPose=g.RightIris.localRotation;
                    TrackLens(g,target,weight);
                    return;
                }
                // Fallback for older meshes that have no separate weighted iris surfaces.
                // The neck only takes part of the elevation. Both eye axes
                // converge on the real stage camera, including shorter rigs.
                Vector3 socket=g.Left!=null && g.Right!=null ?
                    (g.Left.position+g.Right.position)*.5f : g.Head.position;
                Vector3 toLens=target-socket;
                float elevation=Mathf.Atan2(toLens.y,new Vector2(toLens.x,toLens.z).magnitude)*Mathf.Rad2Deg;
                float rise=Mathf.Tan(Mathf.Clamp((elevation-4.5f)*.58f,-2f,7.0f)*Mathf.Deg2Rad);
                Vector3 LevelAt(Vector3 joint){
                    Vector3 dest=target;
                    dest.y=joint.y+new Vector2(target.x-joint.x,target.z-joint.z).magnitude*rise;
                    return dest;
                }
                if(g.Neck!=null){
                    g.Solver.SetIKPosition(LevelAt(g.Neck.position));
                    g.Solver.SolveSpine();
                }
                g.Solver.SetIKPosition(LevelAt(g.Head.position));
                g.Solver.SolveHead();
                if(g.Left!=null && g.Right!=null){
                    g.Solver.SetIKPosition(target);
                    g.Solver.SolveEyes();
                    foreach(var eye in g.Solver.eyes){
                        var t=eye.transform;
                        var align=Quaternion.FromToRotation(eye.forward,target-t.position);
                        t.rotation=Quaternion.Slerp(Quaternion.identity,align,weight)*t.rotation;
                    }
                }
                if(g.LeftIris!=null&&g.RightIris!=null){
                    ProjectIris(g.Left,g.LeftIris,g.LeftPose,g.LeftRadius);
                    ProjectIris(g.Right,g.RightIris,g.RightPose,g.RightRadius);
                }
            }
            catch(Exception e)
            {
                RestoreAdjutantGaze();
                g.Failed=true;
                _log?.LogWarning("[Bridge] Keeping the wardrobe pose for this rig. "+e.Message);
            }
        }
    }
}
