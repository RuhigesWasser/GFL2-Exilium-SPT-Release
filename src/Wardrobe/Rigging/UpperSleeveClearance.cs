using System.Collections.Generic;
using UnityEngine;

namespace Gfl2.Destroyer
{
    internal sealed partial class FirstPersonHandShape
    {
        internal readonly float[] UpperSleeveRadius=new float[2];

        private void MeasureUpperSleeves(List<Vector3> pos,List<BoneWeight> weights,List<bool> loose)
        {
            var rest=Rest;
            // Measure each upper sleeve once in bind space. A loose
            // accessory or wrist ornament does not define its radius.
            for(int i=0;i<pos.Count;i++)
            {
                var skin=weights[i];
                int joint=skin.boneIndex0;
                if(joint>=Total || joint%SideCount>=Elbow || skin.weight0<.5f || loose[i])continue;
                int side=joint/SideCount, start=side*SideCount;
                var axis=rest[start+Elbow]-rest[start];
                var v=pos[i]-rest[start];
                float along=Mathf.Clamp01(Vector3.Dot(v,axis)/Mathf.Max(1e-8f,axis.sqrMagnitude));
                UpperSleeveRadius[side]=Mathf.Max(UpperSleeveRadius[side],
                    (v-axis*along).sqrMagnitude);
            }
            for(int side=0;side<2;side++)
                UpperSleeveRadius[side]=Mathf.Sqrt(UpperSleeveRadius[side]);
        }
    }

    internal sealed partial class FirstPersonHandPose
    {
        // Move a joint on its existing sphere about its child. Preserve the
        // direction parallel to the clearance plane and never stretch a limb.
        private static Vector3 ClearSleeveJoint(Vector3 link,Vector3 normal,float required)
        {
            float projection=Vector3.Dot(link,normal);
            if(projection>=required)return link;
            float lengthSq=link.sqrMagnitude;
            if(lengthSq<1e-9f)return link;
            var tangent=link-normal*projection;
            if(tangent.sqrMagnitude<1e-10f)return link;
            float target=Mathf.Min(required,Mathf.Sqrt(lengthSq));
            return normal*target+tangent*Mathf.Sqrt(Mathf.Max(0,lengthSq-target*target)/tangent.sqrMagnitude);
        }

        // Use the side occupied by the source shoulder, even when the torso
        // is turned. The two endpoints keep the whole upper-arm capsule on
        // that side of the view centre. Leave intentional hand motion alone.
        private static void ClearUpperSleeve(Vector3 eye,Vector3 forward,float slope,float near,
            float radius,Vector3 sourceShoulder,Vector3 sourceElbow,Vector3 wrist,
            ref Vector3 elbow,ref Vector3 shoulder)
        {
            if(radius<=0)return;
            var upper=shoulder-elbow;
            radius=Mathf.Min(radius+.004f,upper.magnitude*.5f);
            float front=Mathf.Max(Vector3.Dot(shoulder-eye,forward),Vector3.Dot(elbow-eye,forward));
            if(front+radius<=near)return;
            var side=Vector3.ProjectOnPlane(sourceShoulder-eye,forward);
            if(side.sqrMagnitude<.0001f)return;
            var normal=(side.normalized-slope*forward).normalized;
            float limit=Mathf.Min(radius,Mathf.Min(Vector3.Dot(sourceShoulder-eye,normal),
                                                  Vector3.Dot(sourceElbow-eye,normal)));
            if(limit<=0)return;
            float clearance=Mathf.Min(Vector3.Dot(elbow-eye,normal),Vector3.Dot(shoulder-eye,normal));
            if(clearance>=limit)return;
            // Fade in at the near plane, including when the camera swings
            // back past the upper arm in a single frame.
            limit=Mathf.Lerp(clearance,limit,Mathf.SmoothStep(0,1,Mathf.Clamp01((front+radius-near)/radius)));
            elbow=wrist+ClearSleeveJoint(elbow-wrist,normal,limit-Vector3.Dot(wrist-eye,normal));
            shoulder=elbow+ClearSleeveJoint(upper,normal,limit-Vector3.Dot(elbow-eye,normal));
        }
    }
}
