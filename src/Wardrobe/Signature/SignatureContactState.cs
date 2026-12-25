using System;
using UnityEngine;

namespace Gfl2.Destroyer
{
    // This belongs to one costume instance. Keep offsets in animated host space:
    // no world-space filtering, which would lag behind the character in turns.
    internal sealed class SignatureContactState
    {
        private int frame=-1;
        private double at;
        private float primary,secondary;
        private Vector3 seated;
        private bool actionPending,hasRestPose;
        private double lastAction;
        private Vector3 restPoint;
        private Quaternion restRotation;
        internal float Primary {get;private set;}
        internal float Secondary {get;private set;}
        // The free arm of a one-hand pose is not a second contact. Finish
        // its own release arc even if the primary hand lets go first.
        internal float FreeArmWeight => Mathf.SmoothStep(0,1,secondary);
        internal Vector3 Offset {get;private set;}

        private static float Unit(float value) =>
            float.IsNaN(value) || float.IsInfinity(value) ? 0 : Mathf.Clamp01(value);

        private static float Ramp(float from,float to,float seconds)
        {
            // Release promptly for native gestures. Reacquisition is deliberately
            // slower to prevent a one-frame snap on return to the idle clip.
            float rate=to<from ? 1f/.065f : 1f/.105f;
            return Mathf.MoveTowards(from,to,seconds*rate);
        }

        private bool BorrowedHand(double now,bool active,Vector3 point,Quaternion rotation)
        {
            if (active)
            {
                actionPending=true;
                lastAction=now;
                return true;
            }
            if (actionPending)
            {
                // The engine clears its interaction flag before the return
                // animation ends. Observe the actual palm in host space too.
                double age=now-lastAction;
                bool displaced=!hasRestPose || (point-restPoint).sqrMagnitude>.075f*.075f ||
                    Quaternion.Angle(restRotation,rotation)>16f;
                if (age<.16 || (displaced && age<.72)) return true;
                actionPending=false;
            }
            restPoint=point;
            restRotation=rotation;
            hasRestPose=true;
            return false;
        }

        internal void Update(int current,double now,float right,float left,Vector3 wrist,Vector3 fallback,
            bool active=false, Vector3 nativePoint=default,Quaternion nativeRotation=default,bool relaxed=false)
        {
            if (current==frame) return;
            right=Unit(right);
            left=Mathf.Min(right,Unit(left));
            double dt=now-at;
            bool fresh=frame<0 || current<frame || dt<0 || dt>.5;
            if (fresh) { actionPending=false; hasRestPose=false; }
            bool borrowed=BorrowedHand(now,active,nativePoint,nativeRotation);
            if (borrowed) left=0;
            float elapsed=(float)Math.Min(.065,Math.Max(0,dt));
            if (fresh)
            {
                primary=right;
                secondary=left;
                seated=right>=.96f ? wrist : fallback;
            }
            else
            {
                primary=Ramp(primary,right,elapsed);
                // A relaxed arm has a much longer arc to travel. Limit the
                // blend step even when a frame stalls or an actor uses LOD.
                float duration=relaxed ? .39f : (left<secondary ? .14f : .20f);
                float step=Mathf.Min(relaxed ? .155f : .32f,elapsed/duration);
                secondary=Mathf.MoveTowards(secondary,left,step);
            }
            frame=current;
            at=now;
            Primary=Mathf.SmoothStep(0,1,primary);
            Secondary=Mathf.Min(Primary,Mathf.SmoothStep(0,1,secondary));

            // A released wrist can travel far from the prop. Hold the last
            // trusted host-relative position until the hand actually returns.
            if (right>=.96f && primary>=.999f) seated=wrist;
            float catchup=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.50f,.96f,right));
            Offset=Vector3.Lerp(seated,wrist,catchup*Primary);
        }
    }
}
