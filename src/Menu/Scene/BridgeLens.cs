using System;
using UnityEngine;

namespace Gfl2.MainMenu
{
    internal sealed partial class BridgeSceneStage
    {
        // All positions are relative to Head_M in the skin's bind pose. In
        // particular, Face_Base_Eye is a controller and is often *absent*
        // from the renderer's compact bone list. Never calibrate that axis
        // from an arbitrary first sample of a glance animation.
        private struct IrisRest
        {
            internal Vector3 Origin,Center;
            internal Quaternion Orientation,Socket;
            internal Vector3 Axis;
            internal float Size;
        }
        private sealed class LensPair
        {
            internal IrisRest Left,Right;
            internal Quaternion Basis;
            internal Vector3 Center;
        }

        private bool BindLensPair(AdjutantGaze g,Transform[] bones,Matrix4x4[] bind,
            Vector3[] vertices,BoneWeight[] weights,int li,int ri)
        {
            int h=Array.IndexOf(bones,g.Head);
            if(h<0 || h>=bind.Length || li<0 || ri<0 || g.HeadAxis.sqrMagnitude<.95f)return false;
            Matrix4x4 home=bind[h];
            var up=home.MultiplyVector(Vector3.up).normalized;
            if(Vector3.Cross(up,g.HeadAxis).sqrMagnitude<.8f)return false;
            var basis=Quaternion.LookRotation(g.HeadAxis,up);
            bool Fit(int n,Transform eye,out IrisRest result){
                result=default;
                int points=0;
                var min=Vector3.positiveInfinity;var max=Vector3.negativeInfinity;
                var lo=Vector3.positiveInfinity;var hi=Vector3.negativeInfinity;
                for(int i=0;i<weights.Length;i++){
                    if(weights[i].boneIndex0!=n || weights[i].weight0<.95f)continue;
                    Vector3 p=vertices[i];
                    // The GPU rotates the iris about its own joint, which may
                    // be offset from the centre of the textured surface.
                    Vector3 q=bind[n].MultiplyPoint3x4(p);
                    min=Vector3.Min(min,q);max=Vector3.Max(max,q);
                    lo=Vector3.Min(lo,p);hi=Vector3.Max(hi,p);points++;
                }
                if(points<4)return false;
                var map=home*bind[n].inverse;
                result.Origin=map.MultiplyPoint3x4(Vector3.zero);
                result.Center=map.MultiplyPoint3x4((min+max)*.5f);
                result.Orientation=map.rotation;
                result.Socket=Quaternion.Inverse(g.Head.rotation)*eye.rotation;
                result.Axis=Quaternion.Inverse(result.Socket)*g.HeadAxis;
                // Measure in the authored face plane. Some rigs use Y for
                // the optical axis while other rigs use Z.
                float w=home.MultiplyVector((hi.x-lo.x)*Vector3.right).magnitude;
                float height=home.MultiplyVector((hi.y-lo.y)*Vector3.up).magnitude;
                result.Size=.5f*Mathf.Min(w,height);
                return result.Size>.0001f && result.Size<.06f;
            }
            if(!Fit(li,g.Left,out var a) || !Fit(ri,g.Right,out var b))return false;
            float gap=Vector3.Distance(a.Center,b.Center);
            if(!(gap>2f*Mathf.Max(a.Size,b.Size)))return false;
            g.Pair=new LensPair{Left=a,Right=b,Basis=basis,Center=(a.Center+b.Center)*.5f};
            g.LeftAxis=a.Axis;g.RightAxis=b.Axis;
            if(g.Neck && g.NeckAxis.sqrMagnitude<.9f)
                g.NeckAxis=g.Neck.InverseTransformDirection(g.Head.TransformDirection(g.HeadAxis));
            g.LeftRadius=g.Head.TransformVector(basis*Vector3.right*a.Size).magnitude;
            g.RightRadius=g.Head.TransformVector(basis*Vector3.right*b.Size).magnitude;
            return true;
        }

        private static void TrackLens(AdjutantGaze g,Vector3 lens,float weight)
        {
            var pair=g.Pair;
            var head=g.Head;
            var solver=g.Solver;
            solver.SetIKPosition(lens);
            if(g.Neck)solver.SolveSpine();
            solver.SolveHead();
            // The neck and head take the gross motion. Leave a small speaking
            // range to the eyes. Use the visible pair as origin instead of the
            // lower skull pivot, and preserve the authored head roll.
            var center=head.TransformPoint(pair.Center);
            var basis=head.rotation*pair.Basis;
            var towards=Quaternion.Inverse(basis)*(lens-center).normalized;
            if(towards.z<.1f)return;
            float pitch=Mathf.Asin(Mathf.Clamp(towards.y,-1f,1f))*Mathf.Rad2Deg;
            float yaw=Mathf.Atan2(towards.x,towards.z)*Mathf.Rad2Deg;
            // Match the friendly portrait solver's small vertical allowance.
            // A soft knee prevents the neck from freezing at the angular cap.
            float FreeAngle(float a,float limit)=>a/Mathf.Sqrt(1+a*a/(limit*limit));
            // At this range a horizontal deviation of one iris separation
            // is conspicuous. Keep the turn within half that angular span.
            float halfAngle=Mathf.Atan2(head.TransformVector(pair.Left.Center-pair.Right.Center).magnitude*.5f,
                Vector3.Distance(center,lens))*Mathf.Rad2Deg;
            float y=FreeAngle(yaw,Mathf.Clamp(halfAngle,.65f,2.25f));
            float x=FreeAngle(pitch,Mathf.Clamp(halfAngle*2,1.5f,3.5f));
            var remaining=Quaternion.Euler(-x,y,0)*Vector3.forward;
            var turn=Quaternion.FromToRotation(basis*remaining,lens-center);
            var capped=Quaternion.RotateTowards(Quaternion.identity,turn,34);
            head.rotation=Quaternion.Slerp(Quaternion.identity,capped,weight)*head.rotation;

            // Normalize both controls before solving. Each iris has a much
            // shorter effective radius than its skeletal animation lever.
            g.Left.rotation=head.rotation*pair.Left.Socket;
            g.Right.rotation=head.rotation*pair.Right.Socket;
            solver.SetIKPosition(lens);
            solver.SolveEyes();
            var forward=head.TransformDirection(g.HeadAxis);
            void Aim(Transform eye,Transform tip,IrisRest rest,Quaternion animated,Vector3 tipPos,Quaternion tipRot){
                Vector3 neutral=head.TransformPoint(rest.Center);
                Vector3 arm=head.TransformVector(g.HeadAxis*rest.Size);
                var pivot=neutral-arm;
                Vector3 ray=lens-pivot;
                var delta=Quaternion.FromToRotation(forward,ray);
                var destination=pivot+delta*arm;
                // Refine the base control to converge on the lens, not the
                // marker at the centre of the screen or the rig root.
                eye.rotation=Quaternion.FromToRotation(eye.TransformDirection(rest.Axis),lens-eye.position)*eye.rotation;
                if(weight<1f)eye.localRotation=Quaternion.Slerp(animated,eye.localRotation,weight);
                tip.SetPositionAndRotation(destination+delta*head.TransformVector(rest.Origin-rest.Center),
                    delta*head.rotation*rest.Orientation);
                if(weight<1f){
                    tip.localRotation=Quaternion.Slerp(tipRot,tip.localRotation,weight);
                    tip.localPosition=Vector3.Lerp(tipPos,tip.localPosition,weight);
                }
            }
            Aim(g.Left,g.LeftIris,pair.Left,g.LeftPose,g.LeftPosition,g.LeftTipPose);
            Aim(g.Right,g.RightIris,pair.Right,g.RightPose,g.RightPosition,g.RightTipPose);
        }
    }
}
