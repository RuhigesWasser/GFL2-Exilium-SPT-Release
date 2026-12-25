using System.Collections.Generic;
using UnityEngine;

namespace Gfl2.Destroyer
{
    internal sealed partial class SignatureMotion
    {
        // Read an authored sample without advancing a clock, instantiating a
        // preview, or changing any gameplay transforms.
        private static Matrix4x4 ContactMatrix(float[] set,int frame)
        {
            int at=set.Length==Stride ? 0 : frame*Stride;
            return Matrix4x4.TRS(Position(set,at),Rotation(set,at),Position(set,at+7));
        }

        internal int ContactEnd => count-1;

        internal static bool ValidDollWrist(Matrix4x4 wrist,Quaternion correction)
        {
            var p=correction*wrist.MultiplyPoint3x4(Vector3.zero);
            // An open hand alongside the prop can be stable in an entrance
            // clip without being a valid contact. Reject laterally distant wrists.
            return p.sqrMagnitude<.20f && Mathf.Abs(p.z)<.060f && Mathf.Abs(p.y)<.18f &&
                   wrist.determinant>.001f;
        }

        // An entrance may hand the prop to the other side before reaching idle.
        // Only accept a contiguous hold, never a passing hand. Inspect a bounded
        // number of complete ancestor chains, then decode fingers once.
        internal int StableRightFrame(PresentationMotion owner,SourceBone[] bones,
            Dictionary<string,int> indices,int right,Quaternion correction)
        {
            if (!HasAnchor || right<0) return -1;
            var trackFor=new int[bones.Length];
            for (int j=0;j<tracks.Length;j++)
                if (indices.TryGetValue(owner.Tracks[j].Name,out int index)) trackFor[index]=j+1;
            if (trackFor[right]==0) return -1;
            int step=Mathf.Max(1,(count+39)/40);
            int first=-1, best=-1, longest=0;
            Quaternion rotation=Quaternion.identity;
            Vector3 position=Vector3.zero;
            for (int frame=0;frame<count;frame+=step)
            {
                if (!OnStage(entranceAnchor,frame)) {first=-1;continue;}
                var anchor=ContactMatrix(entranceAnchor,frame);
                float scale=anchor.lossyScale.x;
                if (scale<.5f || scale>1.6f || Mathf.Abs(anchor.determinant)<.001f) {first=-1;continue;}
                var wrist=Matrix4x4.identity;
                for (int id=right; id>=0; id=bones[id].Parent)
                {
                    int p=bones[id].Parent;
                    int t=trackFor[id]-1;
                    Matrix4x4 local=t>=0 ? ContactMatrix(tracks[t],frame) :
                        p<0 ? bones[id].EffectiveRest : bones[p].EffectiveBind*bones[id].EffectiveRest;
                    wrist=local*wrist;
                }
                wrist=anchor.inverse*wrist;
                if (!ValidDollWrist(wrist,correction)) {first=-1;continue;}
                var pos=wrist.MultiplyPoint3x4(Vector3.zero);
                var rot=wrist.rotation;
                if (first<0 || (pos-position).sqrMagnitude>.012f*.012f || Quaternion.Angle(rot,rotation)>10f)
                {
                    first=frame;
                    position=pos;
                    rotation=rot;
                    continue;
                }
                int span=frame-first;
                if (span>=step*3 && span*Duration/(count-1)>=.25f && span>longest)
                {
                    longest=span;
                    best=first+(span/(2*step))*step;
                }
            }
            return best;
        }

        internal bool TrySampleHands(PresentationMotion owner, SourceBone[] bones,
            Dictionary<string,int> indices,int right,int left,out Matrix4x4 rightWrist,
            out Matrix4x4 leftWrist,out Matrix4x4[] local,out float anchorScale,int frame=-1)
        {
            rightWrist=leftWrist=Matrix4x4.identity;
            local=null;
            anchorScale=1;
            if (frame<0) frame=count-1;
            if (!HasAnchor || frame>=count || !OnStage(entranceAnchor,frame)) return false;
            Matrix4x4 origin=ContactMatrix(entranceAnchor,frame);
            anchorScale=origin.lossyScale.x;
            if (anchorScale<.5f || anchorScale>1.6f || Mathf.Abs(origin.determinant)<.001f) return false;
            local=new Matrix4x4[bones.Length];
            for (int i=0;i<bones.Length;i++)
            {
                int p=bones[i].Parent;
                local[i]=p<0 ? bones[i].EffectiveRest : bones[p].EffectiveBind*bones[i].EffectiveRest;
            }
            bool found=false;
            for (int j=0;j<tracks.Length;j++)
            {
                if (!indices.TryGetValue(owner.Tracks[j].Name,out int id)) continue;
                local[id]=ContactMatrix(tracks[j],frame);
                if (id==right) found=true;
            }
            if (!found) return false;
            for (int id=right; id>=0; id=bones[id].Parent) rightWrist=local[id]*rightWrist;
            for (int id=left; id>=0; id=bones[id].Parent) leftWrist=local[id]*leftWrist;
            rightWrist=origin.inverse*rightWrist;
            leftWrist=origin.inverse*leftWrist;
            return true;
        }
    }
}
