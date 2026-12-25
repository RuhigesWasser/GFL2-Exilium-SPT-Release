using UnityEngine;

namespace Gfl2.Destroyer
{
    // One entry per observed body/arm combination. The two skeletons
    // sharing an arm index do not necessarily have the same shoulder.
    // All dimensions below are in millimetres, all rotations in degrees.
    internal readonly partial struct HandBodyPose
    {
        internal readonly float Upper,Forearm,Palm,Breadth,Thumb;
        internal readonly float Pitch,Roll,Yaw,Side,Drop,Rear;
        private HandBodyPose(float upper,float forearm,float palm,float breadth,float thumb,
            float pitch,float roll,float yaw,float side,float drop,float rear)
        {
            Upper=upper*.001f;Forearm=forearm*.001f;Palm=palm*.001f;
            Breadth=breadth*.001f;Thumb=thumb*.001f;
            Pitch=pitch;Roll=roll;Yaw=yaw;Side=side;
            Drop=drop*.001f;Rear=rear*.001f;
        }

        internal static HandBodyPose For(int group, int arm) => BodyPose(group, arm);
    }
}
