using UnityEngine;
using static Gfl2.Destroyer.FirstPersonHandShape;

namespace Gfl2.Destroyer
{
    internal sealed partial class FirstPersonHandPose
    {
        private float inspectionTravel,priorInspectionTravel;
        private bool checkFinalPassage;
        // A loose hand may sweep across a different silhouette from the
        // native clip. Query the live skin only over the moving passage.
        private void ClearInspection()
        {
            checkFinalPassage=false;
            var f=targets[1];
            if(!referenceFrame || targetArt[1]!=activeArt || !f.Column || f.Paired || lastGestureBlend>.001f)
            {inspectionTravel=0;sweep=passage=Vector3.zero;return;}
            if(activeArt==null)
            {
                inspectionTravel=0;sweep=Vector3.zero;
                var profile=sections[0];
                if(profile==null || !profile.HasTravel || !nativePivots[0] ||
                   targetArt[0]!=null)
                {passage=default;return;}
                ClearContactTransition(f);
                return;
            }
            float engage=inspectMix*(1-confidence[0]);
            float depth=0;
            // A short body may meet the fingers above the support, a
            // long one below it. Choose the route in the current frame.
            float side=Vector3.Dot(p[14]-targets[0].Center,f.Axis);
            float upper=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.066f,.096f,side));
            var direction=(-.88f*f.Right+Mathf.Lerp(-.50f,.34f,upper)*f.Axis-.20f*f.Across).normalized;
            if(engage>.001f)
            {
                float above=Vector3.Dot(p[7]-p[14],f.Axis);
                float factor=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.006f,.039f,above));
                var contact=activeArt.TouchMap();
                if(contact.Active && factor>.001f)
                {
                    for(int joint=8;joint<SideCount;joint++)
                    foreach(var sample in shape.Crease[joint])
                        depth=Mathf.Max(depth,contact.Pressure(ProbePosition(sample),direction,.027f+.011f*upper));
                    depth=Mathf.Max(0,depth-.0007f)*factor;
                }
            }
            inspectionTravel=Mathf.MoveTowards(priorInspectionTravel,depth,
                PoseStep*.32f);
            if(inspectionTravel>.0001f)
            {
                var shift=direction*(inspectionTravel*engage);
                for(int k=Wrist;k<SideCount;k++)p[k]+=shift;
            }
            ClearSweep(f);
            checkFinalPassage=true;
            float open=inspectMix*Mathf.SmoothStep(0,1,Mathf.InverseLerp(.35f,.71f,confidence[0]))*
                (1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(.87f,.999f,confidence[0])));
            var patch=targets[0];
            if(open>.005f && patch.Column && patch.Length>.001f)KeepThumbBehindCorner(patch,open);
        }

        private void KeepThumbBehindCorner(HandSurface patch,float amount)
        {
            var tip=patch.Coordinates(p[10]);
            if(tip.x< -patch.Horizontal-.010f || tip.y>.011f)return;
            var middle=patch.Coordinates(p[9]);
            var outside=middle.y>-.010f;
            var push=outside?-patch.Right:-patch.Across;
            float radius=outside?patch.Horizontal:patch.Vertical;
            float tangent=outside?patch.Vertical:patch.Horizontal;
            for(int pass=0;pass<2;pass++)
            {
                var max=.0008f;
                var point=Vector3.zero;
                for(int j=9;j<=10;j++)
                foreach(var probe in shape.Crease[j])
                {
                    var x=ProbePosition(probe);
                    if(Mathf.Abs(Vector3.Dot(x-patch.Center,patch.Axis))>patch.Length)continue;
                    var uv=patch.Coordinates(x);
                    float lateral=(outside?uv.y:uv.x)/tangent;
                    if(Mathf.Abs(lateral)>1)continue;
                    float gap=Vector3.Dot(x-patch.Center,push);
                    if(gap<-.006f)continue;
                    float hit=radius*Mathf.Sqrt(1-lateral*lateral)-gap;
                    if(hit>max){max=hit;point=x;}
                }
                if(max<=.0008f)break;
                int joint=pass==0?9:8;
                Turn(joint,10,point,push*(Mathf.Min(.009f,max-.00025f)*amount),(pass==0?13f:8f)*amount);
            }
        }

        // The free and closed poses may both be clear but their interpolated
        // surface can still meet the model. Use the skinned points of this
        // intermediate pose, with a small displacement only during release.
        private Vector3 passage,beginPassage;
        private readonly Vector3[] movingPoints=new Vector3[15*24];
        private void ClearContactTransition(HandSurface f)
        {
            var active=Mathf.Max(inspectMix,supportAway && supportTravel<.24f?1:0)*(1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(.88f,.998f,confidence[0])));
            if(active<.001f){passage=default;return;}
            var field=activeArt!=null?activeArt.TouchMap():
                new HandEnvelope.Contact{Section=sections[0],ToLocal=sections[0].CoordinatesIn(nativePivots[0])};
            if(!field.Active){passage=default;return;}
            field.Surface=targets[0];
            float current=0;
            int count=0;
            for(int k=Digits;k<SideCount;k++)
            {
                var samples=shape.Crease[k];
                for(int i=0;i<samples.Length;i+=activeArt==null?4:2)
                {
                    var sample=ProbePosition(samples[i]);
                    current=Mathf.Max(current,field.Inside(sample));
                    movingPoints[count++]=sample;
                }
            }
            var answer=Vector3.zero;
            if(current>.00185f)
            {
                float best=float.MaxValue;
                void Try(Vector3 offset)
                {
                    float cost=offset.sqrMagnitude*.046f+.015f*(offset-beginPassage).sqrMagnitude;
                    if(cost>=best)return;
                    float peak=0,sum=0;
                    for(int i=0;i<count;i++)
                    {
                        float d=Mathf.Max(0,field.Inside(movingPoints[i]+offset)-.00045f);
                        peak=Mathf.Max(peak,d);
                        sum+=d*d;
                        if(peak*peak+cost>=best)return;
                    }
                    cost+=peak*peak+sum*2/count;
                    if(cost>=best)return;
                    best=cost;answer=offset;
                }
                Try(Vector3.zero);
                Try(beginPassage);
                float length=Mathf.Clamp(current+.001f,.003f,.015f);
                Vector3 down=-f.Axis,near=-f.Right;
                for(int k=0;k<2;k++)
                {
                    Try(near*length);
                    Try(down*length);
                    Try(f.Across*length);
                    Try((near+down)*(.76f*length));
                    Try((down+.7f*f.Across)*(.86f*length));
                    Try((near-.7f*f.Across)*(.86f*length));
                    if(current<.0025f)break;
                    length=Mathf.Min(.023f,length*1.7f);
                }
            }
            passage=Vector3.MoveTowards(beginPassage,answer,PoseStep*.45f);
            if(passage.sqrMagnitude<.00000001f)return;
            for(int k=Wrist;k<SideCount;k++)p[k]+=passage*active;
        }

        // A free thumb can approach a broad side panel long before the
        // palm gets near the centre of the visible model. Compare the travel
        // to the outer face with the shorter way under the display at closure.
        private Vector3 priorSweep,sweep;
        private void ClearSweep(HandSurface f)
        {
            float release=inspectMix*(1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(.82f,.997f,confidence[0])));
            if(release<.001f){sweep=Vector3.zero;return;}
            var map=activeArt.TouchMap();
            if(!map.Active){sweep=Vector3.zero;return;}
            float outside=0,under=0,second=0;
            var lower=(-f.Axis+.33f*f.Across).normalized;
            for(int k=8;k<SideCount;k++)
            foreach(var sample in shape.Crease[k])
            {
                var x=ProbePosition(sample);
                float gap=map.Outside(x);
                if(gap<.0001f)continue;
                if(gap>outside){second=outside;outside=gap;}
                else second=Mathf.Max(second,gap);
                if(confidence[0]>.42f)
                    under=Mathf.Max(under,map.Pressure(x,lower,.028f));
            }
            float need=.61f*outside+.39f*second;
            var desired=new Vector3(Mathf.Clamp(need-.0012f,0,.044f),0,0);
            if(confidence[0]>.42f && under>.001f && under<.026f && need>under+.003f)
            {
                float amount=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.42f,.76f,confidence[0]));
                desired=Vector3.Lerp(desired,new Vector3(0,under,0),amount);
            }
            sweep=Vector3.MoveTowards(priorSweep,desired,PoseStep*.78f);
            var travel=(lower*sweep.y-f.Right*sweep.x)*release;
            for(int k=Wrist;k<SideCount;k++)p[k]+=travel;
            ClearRim(f,map,lower,release);
        }

        // Use the actual secondary patch on the last part of the reach.
        // Once a finger has rounded the far edge, continue around that
        // side rather than translating the palm back across its tip.
        private void CloseAroundEdge(HandSurface support,float amount)
        {
            if(amount<.01f || support.Length<.002f || !support.Column)return;
            for(int k=11;k<SideCount;k+=3)
            {
                int end=k+2;
                float far=Vector3.Dot(p[end]-support.Center,support.Right);
                if(far<0)
                {
                    // A long finger can approach the near corner almost
                    // tangentially. Uncurl about the base joint until the
                    // distal pad has room over the front of the patch.
                    float reach=Vector3.Dot(p[end]-p[k],support.Right);
                    if(reach<.018f || Vector3.Dot(p[end]-support.Center,support.Across)<.004f)continue;
                    float front=0;
                    foreach(var sample in shape.Crease[end])
                    {
                        var x=ProbePosition(sample);
                        if(Mathf.Abs(Vector3.Dot(x-support.Center,support.Axis))>support.Length)continue;
                        var point=support.Coordinates(x);
                        float t=point.x/support.Horizontal;
                        if(Mathf.Abs(t)>1 || point.y<-.003f)continue;
                        front=Mathf.Max(front,support.Vertical*Mathf.Sqrt(1-t*t)-point.y);
                    }
                    if(front>.0012f)
                    {
                        float angle=Mathf.Min(9f,Mathf.Atan2(front*.96f,reach)*Mathf.Rad2Deg);
                        var turn=Quaternion.AngleAxis(-angle*amount,support.Axis);
                        for(int joint=k;joint<=end;joint++)
                        {
                            q[joint]=turn*q[joint];
                            if(joint<end)p[joint+1]=p[joint]+q[joint]*shape.FingerAxis[joint];
                        }
                    }
                    continue;
                }
                float settle=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.002f,.016f,far))*amount;
                if(settle<.01f)continue;
                var outward=(support.Right+.48f*support.Across).normalized;
                float need=0;Vector3 lever=default;
                for(int j=k+1;j<=end;j++)
                foreach(var sample in shape.Crease[j])
                {
                    var x=ProbePosition(sample);
                    if(Mathf.Abs(Vector3.Dot(x-support.Center,support.Axis))>support.Length)continue;
                    var pos=support.Coordinates(x);
                    float u=pos.y/(support.Vertical+.001f);
                    if(Mathf.Abs(u)>1 || pos.x<-.005f)continue;
                    float gap=support.Horizontal*Mathf.Sqrt(1-u*u)-pos.x;
                    if(gap>need){need=gap;lever=x;}
                }
                if(need>.0017f)
                    Turn(k,end,lever,outward*(Mathf.Min(.013f,need-.0005f)*settle),12f*settle);
            }
        }

        private void ClearRim(HandSurface f,HandEnvelope.Contact map,Vector3 lower,float release)
        {
            var support=targets[0];
            float closing=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.35f,.80f,confidence[0]));
            bool extra=support.Column && support.Length>.001f;
            float broad=0,depth=0,thumb=0;
            Vector3 lever=default;
            if(!extra && closing<.001f)return;
            for(int i=8;i<SideCount;i++)
            foreach(var sample in shape.Crease[i])
            {
                var x=ProbePosition(sample);
                if(closing>.001f)
                {
                    float test=map.Pressure(x,lower,.019f);
                    if(i<11 && test>thumb){thumb=test;lever=x;}
                    if(i>=11)depth=Mathf.Max(depth,test);
                }
                if(!extra || i<11)continue;
                var p2=support.Coordinates(x);
                if(Mathf.Abs(p2.x)>support.Horizontal+.003f ||
                   Mathf.Abs(Vector3.Dot(x-support.Center,support.Axis))>support.Length+.001f)continue;
                float span=p2.y/(support.Vertical+.002f);
                if(Mathf.Abs(span)>=1)continue;
                float radius=support.Horizontal*Mathf.Sqrt(1-span*span);
                if(p2.x>=radius)continue;
                broad=Mathf.Max(broad,p2.x+radius);
            }
            // The secondary contact can move independently of the main
            // mesh. On approach, finish the path on the outside of its rim.
            float lead=1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(.64f,.83f,confidence[0]));
            float xTravel=Mathf.Clamp(broad-.0007f,0,.022f)*lead;
            float down=Mathf.Clamp(depth-.0015f,0,.013f)*closing;
            if(thumb>.0018f && closing>.001f && support.Column)
                Turn(8,10,lever,lower*(Mathf.Clamp(thumb-down-.0008f,0,.013f)*closing*release),11f*release);
            var shift=(lower*down-f.Right*xTravel)*release;
            if(shift.sqrMagnitude>1e-10f)
                for(int k=Wrist;k<SideCount;k++)p[k]+=shift;
            if(extra)
                CloseAroundEdge(support,Mathf.SmoothStep(0,1,Mathf.InverseLerp(.55f,.82f,confidence[0]))*release);
            bool withdrawing=Vector3.Dot(p[10]-support.Center,support.Right)<-.009f &&
                Vector3.Dot(p[16]-support.Center,support.Right)<-.002f;
            if((!support.Column || withdrawing) && closing>.001f)
            {
                // The outboard heel of the thumb can meet a flared panel
                // again as a partly closed hand comes up from beneath.
                float clearance=0;
                for(int j=8;j<=10;j++)
                foreach(var sample in shape.Crease[j])
                    clearance=Mathf.Max(clearance,map.Outside(ProbePosition(sample)));
                var lift=f.Right*(Mathf.Clamp(clearance-.0012f,0,.014f)*closing*release);
                for(int k=Wrist;k<SideCount;k++)p[k]-=lift;
            }
        }

        // The stabilized hand can contain a different thumb angle from
        // the live clip. Retest the underside of the display after blending.
        private void SeatReturningThumb(HandSurface f,CommanderView art)
        {
            if(art==null || !f.Column || f.Paired || Vector3.Dot(p[10]-f.Center,f.Right)<.003f ||
               Vector3.Dot(p[10]-f.Center,f.Axis)<.004f)return;
            var contact=art.TouchMap();
            if(!contact.Active)return;
            float hold=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.68f,.99f,confidence[0]));
            for(int pass=0;pass<2;pass++)
            {
                float peak=0;
                Vector3 lever=default;
                for(int joint=9;joint<=10;joint++)
                foreach(var sample in shape.Crease[joint])
                {
                    var pt=ProbePosition(sample);
                    float distance=contact.Pressure(pt,-f.Axis,.012f);
                    if(distance>peak){lever=pt;peak=distance;}
                }
                if(peak<.0016f)break;
                Turn(8,10,lever,-f.Axis*((peak-.0006f)*hold),(pass==0?9f:7f)*hold);
            }
        }
    }
}
