using UnityEngine;

namespace Gfl2.Destroyer
{
    internal static partial class FacialExpressionEngine
    {
        // The rig re-solves all driven rotations (or restores rest locals) at the
        // start of every Pose. Apply a bounded visual delta to this solve only,
        // before hair/cloth simulation. No writes to native skeletons or AI data.
        internal static void ApplyNearbyPose(int bodyId,Transform neck,Transform head)
        {
            if (head==null || !FacialConfig.EyeGazeEnabled || !FacialConfig.PersonalRaidFaces ||
                !Rendering.RaidWorldReady.IsBattleRaid || !StatesByBody.TryGetValue(bodyId,out var st) ||
                st.IsLocal || st.IsPortrait || !st.IsFriendly || st.Performance==null) return;
            st.Performance.NearbyPose(st,neck,head);
        }
        private sealed partial class RaidPerformance
        {
            internal void NearbyPose(ActorFacialState st,Transform neck,Transform head)
            {
                if (living==null || !Active || Time.unscaledTime-lastVisible>.58f ||
                    st.BoundCharId!=boundRole || st.CachedPlayer==null) return;
                living.Sense(st,head,Time.unscaledTime);
                float yaw=living.nearYaw, pitch=living.nearPitch;
                if (Mathf.Abs(yaw)+Mathf.Abs(pitch)<.01f) return;
                var original=head.rotation;
                var basis=TurnedHead ? original*Quaternion.Euler(-90f,0f,0f) :
                    YawedHead ? original*Quaternion.Euler(0f,-13.1391f,0f) : original;
                var adjustment=basis*Quaternion.Euler(-pitch,yaw,0)*Quaternion.Inverse(basis);
                if (neck!=null && neck!=head && head.IsChildOf(neck))
                {
                    float neckShare=living.NeckGain/(living.NeckGain+.70f);
                    neck.rotation=Quaternion.Slerp(Quaternion.identity,adjustment,neckShare)*neck.rotation;
                }
                head.rotation=adjustment*original;
            }
        }
    }
}
