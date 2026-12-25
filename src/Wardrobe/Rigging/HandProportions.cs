using System;
using System.Collections.Generic;
using UnityEngine;

namespace Gfl2.Destroyer
{
    internal sealed partial class FirstPersonHandShape
    {
        internal readonly HandProportions Proportions;

        // Local motion-library tolerances are in millimetres. Qualify by
        // HeadY / ShoulderW first, then compare all nine upper-body lengths.
        // Related torsos can use the same hands; unrelated hands belonging
        // to the same body type (e.g. a longer thumb) are fitted separately.
        internal readonly struct HandProportions
        {
            internal readonly int Group,Arm;
            internal readonly float Close,Lift,ThumbBlend,Inside,Unroll;
            internal HandProportions(int group,int arm,float close,float lift,float thumb,float inside,float unroll)
            {
                Group=group;Arm=arm;Close=close*.001f;Lift=lift*.001f;
                ThumbBlend=thumb;Inside=inside;Unroll=unroll;
            }
        }

        private sealed class ReferenceBody
        {
            internal readonly int Group,Arm;
            internal readonly float Head,Width,Palm,Breadth,Thumb;
            internal readonly float[] Chain;
            internal ReferenceBody(int body,int arm,float head,float width,float palm,float breadth,float thumb,params float[] chain)
            {Group=body;Arm=arm;Head=head;Width=width;Palm=palm;Breadth=breadth;Thumb=thumb;Chain=chain;}
        }

        private static readonly string[] segments={
            "Root_M","Spine1_M","Spine2_M","Chest_M","Neck_M","Head_M",
            "Scapula_L","Shoulder_L","Elbow_L","Wrist_L"
        };
        private HandProportions ReadProportions(SourceBone[] source,Dictionary<string,int> index)
        {
            float palm=Vector3.Distance(Rest[Wrist],Rest[14])*1000;
            float span=Vector3.Distance(Rest[11],Rest[20])*1000;
            float thumb=(Vector3.Distance(Rest[8],Rest[9])+Vector3.Distance(Rest[9],Rest[10]))*1000;
            var fallback=ForHand(0,0,palm);
            var points=new Vector3[segments.Length];
            for(int i=0;i<points.Length;i++)
            {
                if(!index.TryGetValue(segments[i],out int bone))return fallback;
                points[i]=source[bone].Rest.GetColumn(3);
            }
            // Same root offset as build_rig_helpers() in gf2_rig_and_catalog.
            float height=points[5].y*1000-88.669f;
            float shoulder=Vector3.Distance(Rest[Shoulder],Rest[SideCount+Shoulder])*1000;
            float error=float.MaxValue;
            ReferenceBody model=null;
            foreach(var body in profiles)
            {
                if(Mathf.Abs(body.Head-height)>15 || Mathf.Abs(body.Width-shoulder)>8)continue;
                float difference=Mathf.Max(Mathf.Abs(thumb-body.Thumb),Mathf.Max(Mathf.Abs(span-body.Breadth),Mathf.Abs(palm-body.Palm)));
                for(int k=1;k<points.Length;k++)
                {
                    int parent=k==6?3:k-1;
                    float distance=Vector3.Distance(points[parent],points[k])*1000;
                    difference=Mathf.Max(difference,Mathf.Abs(distance-body.Chain[k-1]));
                }
                if(difference<error){error=difference;model=body;}
            }
            if(model==null || error>.15f)return fallback;
            return ForHand(model.Group,model.Arm,palm);
        }
        // Outside palm travel in mm, upper thumb alignment, inner hand
        // contact and compensation for the angle of the displayed shell.
        private static HandProportions ForHand(int group,int arm,float palm)
        {
            switch(arm)
            {
                case 1: return new HandProportions(group,arm, 8,10,.64f,.69f,.68f);
                case 2: return new HandProportions(group,arm,12,14,0,.61f,.73f);
                case 3: return new HandProportions(group,arm,12,14,0,.61f,.73f);
                case 4: return new HandProportions(group,arm,11,13,.36f,.62f,.72f);
                case 5: return new HandProportions(group,arm, 7,10,.58f,.69f,.66f);
                case 6: return new HandProportions(group,arm,-4, 5,1,.91f,.73f);
                case 7: return new HandProportions(group,arm, 7, 9,.81f,.66f,.75f);
                case 8: return new HandProportions(group,arm, 8,11,.65f,.68f,.71f);
                case 9: return new HandProportions(group,arm,-3, 5,.92f,.86f,.72f);
                case 10:return new HandProportions(group,arm, 4, 8,.68f,.76f,.71f);
                case 11:return new HandProportions(group,arm, 8,10,.64f,.69f,.72f);
                case 12:return new HandProportions(group,arm, 8,10,.66f,.70f,.72f);
                case 13:return new HandProportions(group,arm,-3, 4,.84f,.86f,.73f);
                case 14:return new HandProportions(group,arm,-3, 5,.84f,.86f,.73f);
                case 15:return new HandProportions(group,arm,-6, 5,1,.88f,.74f);
                case 16:return new HandProportions(group,arm,-5, 5,1,.88f,.74f);
            }
            float reach=Mathf.SmoothStep(0,1,Mathf.InverseLerp(85,64,palm));
            return new HandProportions(group,arm,16.5f*reach-4.5f,14*reach,.6f,Mathf.Lerp(.88f,.61f,reach),.65f);
        }
    }
}
