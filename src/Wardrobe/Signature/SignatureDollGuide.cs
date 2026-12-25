using UnityEngine;

namespace Gfl2.Destroyer
{
    internal sealed partial class OriginalRig
    {
        // Missing/left-only sources keep the host's authored wrist and fingers.
        // Never mirror across a skeleton with asymmetric roll and cup joints.
        internal bool PreferNativeHands {get;private set;}=true;
        internal int DollGuideFrame {get;private set;}=-1;
        internal bool DollGuideFromInspection {get;private set;}

        internal bool ReadDollHandGuide(SignatureMotion clip,string defaultModel,
            out Matrix4x4 wrist,out Matrix4x4[] locals,out float scale)
        {
            wrist=Matrix4x4.identity;
            locals=null;
            scale=1;
            PreferNativeHands=true;
            DollGuideFrame=-1;
            DollGuideFromInspection=false;
            if (motion==null || string.IsNullOrEmpty(defaultModel) ||
                limbs==null || limbs.Length<2 || limbs[1]?.AllHandFingers==null || limbs[0]==null)
                return false;
            var frameBasis=Quaternion.Inverse(SignatureVisual.ViewerBasis(defaultModel));
            int right=limbs[1].End,left=limbs[0].End;
            if (clip!=null && clip.TrySampleHands(motion,source,ids,right,left,out wrist,out _,out locals,out scale)
                && SignatureMotion.ValidDollWrist(wrist,frameBasis))
            {
                DollGuideFrame=clip.ContactEnd;
                PreferNativeHands=false;
                return true;
            }
            // Integrated outfits sometimes hide the normal prop altogether.
            // The matching inspection clip can contain a sustained visible hold.
            bool inspection=clip==null || !clip.HasAnchor;
            if (inspection) clip=SignatureMotion.Load(motion,".inspect.bin");
            if (clip==null) return false;
            int frame=clip.StableRightFrame(motion,source,ids,right,frameBasis);
            if (frame<0 || !clip.TrySampleHands(motion,source,ids,right,left,out wrist,out _,out locals,out scale,frame)
                || !SignatureMotion.ValidDollWrist(wrist,frameBasis)) return false;
            DollGuideFrame=frame;
            DollGuideFromInspection=inspection;
            PreferNativeHands=false;
            return true;
        }
    }
}
