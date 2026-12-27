using UnityEngine;
using static Gfl2.Destroyer.FirstPersonHandShape;

namespace Gfl2.Destroyer
{
    internal sealed partial class FirstPersonHandPose
    {
        // Grip-local, paired landmarks. Each shape has two bracketing
        // fits, one for a broad grip and one for a slim grip. The palm
        // transform is followed by five joint orientations, never scale.
        private sealed class Grasp
        {
            internal readonly float[] Broad,Slim;
            internal Grasp(float[] broad,float[] slim){Broad=broad;Slim=slim;}
        }

        private Grasp DefaultGrasp()
        {
            int group=shape.Proportions.Group*100+shape.Proportions.Arm;
            switch(group)
            {
                case 103:return grasps[0];
                case 203:return grasps[1];
                case 302:return grasps[2];
                case 304:return grasps[3];
                case 406:return grasps[4];
                case 507:return grasps[5];
                case 508:return grasps[6];
                case 605:return grasps[7];
                case 701:return grasps[8];
                case 810:return grasps[9];
                case 911:return grasps[10];
                case 912:return grasps[11];
                case 1013:return grasps[12];
                case 1014:return grasps[13];
                case 1109:return grasps[14];
                case 1215:return grasps[15];
                case 1316:return grasps[16];
                default:return null;
            }
        }

        // The body type establishes reach. The actual glove, cuff and
        // nail surfaces determine the final separation. Resolve them just
        // once at binding. A new skin still receives the body-specific fit.
        private Grasp fittedGrasp;
        private int gloveIndex=-1;
        private bool graspResolved;
        private Grasp CurrentGrasp()
        {
            if(graspResolved)return fittedGrasp;
            var fallback=DefaultGrasp();
            if(!shape.Mesh)return fallback;
            var group=shape.Proportions.Group*100+shape.Proportions.Arm;
            int count=shape.Mesh.vertexCount;
            fittedGrasp=fallback;
            float best=float.MaxValue;
            for(int index=0;index<Glove.Fitted.Length;index++)
            {
                var glove=Glove.Fitted[index];
                if(glove.Body!=group || glove.Count!=count)continue;
                float distance=0;
                for(int j=0;j<30;j++)
                {
                    int k=j<15?Digits+j:SideCount+Digits+j-15;
                    float delta=shape.FingerPad[k]*100000f-glove.Radii[j];
                    if(Mathf.Abs(delta)>1.05f){distance=float.MaxValue;break;}
                    distance+=delta*delta;
                }
                if(distance>=best)continue;
                best=distance;
                gloveIndex=index;
                fittedGrasp=glove.Pose;
            }
            graspResolved=true;
            return fittedGrasp;
        }

        private bool HasTwoHandFit()=>CurrentGrasp()!=null && shape.CanBend[8] && shape.CanBend[31];
        private Transform pairedRoot;
        private CommanderView pairedDisplay;
        private object pairedItem;
        private string pairedModel;
        private object sourceItem;
        private string sourceDisplay;
        private ReceiverGrip sourceGrip,displayGrip;
        private readonly bool[] pairedKnown=new bool[2];
        private readonly Quaternion[] pairedBase=new Quaternion[Total];

        private ReceiverGrip MountedGrip()
        {
            if(!ReferenceEquals(sourceItem,item))
            {
                sourceItem=item;
                var gun=player.HandsController?.Item;
                sourceGrip=gun==null?null:ReceiverGrip.Find(gun.TemplateId.ToString());
            }
            return sourceGrip;
        }

        // Some receivers have no separate grip renderer. Their magazine
        // may be removed or a different length. Use the measured rest
        // frame in the weapon rig, never a detachable renderer as a pivot.
        private bool TryMeasuredGrip(Transform pivot,int side,out HandSurface frame)
        {
            frame=default;
            var measured=MountedGrip();
            if(measured==null || measured.Width<=0 || !pivot || references==null ||
               references.Length<2 || !references[1] || references[1].parent!=pivot)return false;
            // The controller can reapply camera compression after equip.
            // Keep the mount local, and form the basis at the current scale.
            var basis=HandSurface.At(measured.Anchor,Vector3.right,Vector3.forward,Vector3.down,
                measured.Width,measured.Depth,true,true);
            var scale=referenceFrame.TransformVector(Vector3.up).magnitude;
            if(scale<.001f)return false;
            basis.Across=Vector3.down/scale;
            nativeLocal[side]=basis;
            nativePivots[side]=pivot;
            retainedSurface[side]=null;
            sections[side]=null;
            frame=FromNative(basis,pivot);
            return true;
        }

        private bool PlaceTwoHands(int start,HandSurface surface)
        {
            if(!surface.Paired || !HasTwoHandFit())return false;
            var model=activeArt?.GripVisual;
            if(sourceDisplay!=model)
            {
                sourceDisplay=model;
                displayGrip=model==null?null:ReceiverGrip.Find(model);
            }
            if(pairedRoot!=referenceFrame || pairedDisplay!=activeArt || pairedModel!=model ||
               !ReferenceEquals(pairedItem,item))
            {
                pairedRoot=referenceFrame;pairedDisplay=activeArt;pairedModel=model;pairedItem=item;
                pairedKnown[0]=pairedKnown[1]=false;
            }
            // Both palms follow the same moving grip. The primary web
            // covers its back. The supporting palm wraps the curled
            // primary fingers, with its thumb lower and farther forward.
            var f=targets[1].Paired && targets[1].Horizontal>.001f?targets[1]:surface;
            var fit=CurrentGrasp();
            bool right=start!=0;
            int side=right?1:0;
            int at=right?35:0;
            // A visual finish and the host receiver are independent shapes.
            // Do not interpolate between unrelated grips by width, or spread
            // the two wrists apart after measuring their contact.
            var calibrated=activeArt!=null?displayGrip:MountedGrip();
            var basisPose=activeArt!=null?fit.Slim:fit.Broad;
            var numbers=calibrated?.Coordinates;
            int offset=70*gloveIndex+at;
            bool bound=numbers!=null && gloveIndex>=0 && offset+35<=numbers.Length &&
                numbers[70*gloveIndex]!=short.MinValue;
            PresentMeasuredHand(start,f,side,at,numbers,offset,bound,basisPose,false);
            return true;
        }

        private MeshRenderer fittedHandle;
        private bool measuredHandle,measuredColumn;
        private bool MeasuredFrontPart()
        {
            if(chosen[0]<0 || chosen[0]>=surfaces.Count)return false;
            var part=surfaces[chosen[0]];
            if(!part)return false;
            if(fittedHandle!=part)
            {
                fittedHandle=part;
                string name=part.name;
                measuredHandle=name.StartsWith("pkm_carry_handle_axis_",System.StringComparison.Ordinal) &&
                    (part.localBounds.extents-new Vector3(.042304f,.059887f,.010531f)).sqrMagnitude<.00000025f;
                measuredColumn=name.StartsWith("foregrip_all_stark_se_5_express_grip_",System.StringComparison.Ordinal);
            }
            return measuredHandle || measuredColumn;
        }

        // The handle swings independently of Weapon_root during draw.
        // Its resting contact was measured in this mesh's own axes. Apply
        // the current camera compression, then rebuild a rigid palm basis.
        // Nothing from the hinge is propagated as scale to the fingers.
        private void FollowMovingHandle(ref HandSurface frame)
        {
            if(!MeasuredFrontPart() || !measuredHandle || !HasTwoHandFit() || gloveIndex<0)return;
            var t=fittedHandle.transform;
            var axis=t.TransformVector(Vector3.down);
            var up=t.TransformVector(new Vector3(-.342894f,-.003993f,.939413f));
            if(axis.sqrMagnitude<.000001f || Vector3.Cross(axis,up).sqrMagnitude<.000001f)return;
            var basis=Quaternion.LookRotation(axis,up);
            frame.Center=t.TransformPoint(new Vector3(-.056465f,.061431f,.000189f));
            frame.Axis=basis*Vector3.forward;
            frame.Across=basis*Vector3.up;
            frame.Right=basis*Vector3.right;
        }

        // A primary grip can be replaced independently of the handguard.
        // A known receiver is only applicable while its measured grip is
        // installed. An unknown attachment keeps the live section solver.
        private MeshRenderer fittedRear;
        private object rearItem;
        private string rearModel;
        private int fittedNative;
        private SupportProfiles.PrimaryContact rearFit;

        private SupportProfiles.PrimaryContact SelectPrimary(CommanderView display)
        {
            string model=display?.GripVisual;
            if(display==null)
            {
                if(chosen[1]<0 || chosen[1]>=surfaces.Count)return null;
                var renderer=surfaces[chosen[1]];
                if(!renderer)return null;
                if(fittedRear!=renderer || !ReferenceEquals(item,rearItem))
                {
                    fittedRear=renderer;
                    rearItem=item;
                    fittedNative=0;
                    var gun=player.HandsController?.Item;
                    if(gun==null){fittedRear=null;return null;}
                    var key=gun.TemplateId.ToString();
                    var size=renderer.localBounds.extents;
                    if(key=="6a3bffbebc377285900b85cf" &&
                       renderer.name.StartsWith("pistolgrip_ar15_howa_type20_std_",System.StringComparison.Ordinal) &&
                       (size-new Vector3(.015077f,.042738f,.063498f)).sqrMagnitude<.00000025f)fittedNative=1;
                    else if(key=="64637076203536ad5600c990" &&
                       renderer.name.StartsWith("pistolgrip_pkm_zid_pk_std_",System.StringComparison.Ordinal) &&
                       (size-new Vector3(.014225f,.035137f,.055468f)).sqrMagnitude<.00000025f)fittedNative=2;
                }
                if(fittedNative==0)return null;
                model=fittedNative==1?"6a3bffbebc377285900b85cf":"64637076203536ad5600c990";
            }
            if(model==null)return null;
            if(rearModel!=model)
            {
                rearModel=model;
                rearFit=SupportProfiles.ForPrimary(model);
            }
            return rearFit;
        }

        private bool HasPrimaryProfile(HandSurface f,CommanderView display,out SupportProfiles.PrimaryContact fit)
        {
            fit=null;
            // The primary hand runs first, including draws where the other
            // hand is still free. Resolve this skin before reading its index.
            if(!f.Column || f.Paired || f.Joined || !HasTwoHandFit() || gloveIndex<0)return false;
            fit=SelectPrimary(display);
            return fit!=null && gloveIndex<fit.Index.Length && fit.Index[gloveIndex]!=byte.MaxValue;
        }

        // The native section is read asynchronously. On these two grips
        // the renderer is already available during the draw, before that
        // section settles. Use the same rigid attachment space throughout.
        private void FollowPrimary(ref HandSurface frame)
        {
            if(!HasPrimaryProfile(frame,null,out _))return;
            var t=fittedRear.transform;
            bool first=fittedNative==1;
            var axis=t.TransformVector(first?new Vector3(0,-.350322f,.9714f):new Vector3(0,-.2907f,.9920f));
            var across=Vector3.Cross(t.TransformVector(Vector3.right),axis);
            if(axis.sqrMagnitude<.000001f || across.sqrMagnitude<.000001f)return;
            var orient=Quaternion.LookRotation(across,axis);
            frame.Center=t.TransformPoint(first?new Vector3(0,.032004f,-.041683f):new Vector3(-.000311f,.035173f,-.046031f));
            frame.Right=orient*Vector3.right;
            frame.Axis=orient*Vector3.up;
            frame.Across=orient*Vector3.forward;
            frame.Horizontal=first?.01317f:.01282f;
            frame.Vertical=first?.015f:.0145f;
        }

        private bool PlacePrimaryHand(HandSurface frame,CommanderView display)
        {
            if(!HasPrimaryProfile(frame,display,out var fit))return false;
            int row=35*fit.Index[gloveIndex];
            var pose=fit.Coordinates;
            if(display!=null)
                SupportProfiles.ApplyJointContact(display.GripVisual,gloveIndex*2+1,ref pose,ref row);
            PresentMeasuredHand(SideCount,frame,1,0,pose,row,true,null,true);
            return true;
        }

        // The wooden handle also rolls against the hand when the barrel
        // tilts away during inspection. A palm rigidly welded to its hinge
        // would force the elbow into view. Turn about the occupied wood,
        // using the same transform on all joints including the wrist.
        private void RollRaisedGrip(HandSurface f)
        {
            if(!f.Overhand || !f.OffsetLoop || !MeasuredFrontPart() || !measuredHandle ||
               !HasTwoHandFit() || gloveIndex<0)return;
            var parent=NativeAnchor();
            if(!parent)return;
            var axis=f.Axis;
            var upright=Vector3.ProjectOnPlane(parent.TransformVector(Vector3.forward),axis);
            if(upright.sqrMagnitude<.0001f)return;
            float turn=Vector3.SignedAngle(f.Across,upright,axis);
            if(turn<=0 || motion==SignatureAction.Switch || !driver[Wrist] ||
               !driver[11] || !driver[14] || !driver[17] || !driver[20])return;
            int j=gloveIndex*32;
            var a=SupportProfiles.RestingRoll;
            if(j+31>=a.Length || turn<=a[j])return;
            float Ease(float start,float end,float value)=>
                Mathf.SmoothStep(0,1,Mathf.InverseLerp(start,end,value));
            float phase=Ease(a[j],a[j+1],turn);
            // The same hinge angle occurs with a different hand path
            // when the receiver is rolled back over. Read the live palm.
            var palm=.25f*(driver[11].position+driver[14].position+driver[17].position+driver[20].position)
                     -driver[Wrist].position;
            float yaw=Mathf.Atan2(Vector3.Dot(palm,f.Across),Vector3.Dot(palm,f.Right))*Mathf.Rad2Deg;
            float side=Ease(79f,107f,yaw);
            var t=fittedHandle.transform;
            // Compression is entirely in the item's view transform.
            // Resolve it to the original handle depth for both lateral axes.
            var depth=new Vector3(-.01059f,-.65006f,.00017f);
            float dx=Vector3.Dot(depth,t.InverseTransformVector(f.Right));
            float dy=Vector3.Dot(depth,t.InverseTransformVector(f.Across));
            float high=phase*side;
            float rise=high*(1-Ease(-.09f,.10f,dx));
            float lower=high*Ease(-.04f,.14f,dx)*(1-Ease(.17f,.28f,dy));
            float peak=high*Ease(.19f,.285f,dy);
            float Value(int i)
            {
                int b=j+2+i;
                return high*a[b]+(phase-high)*a[b+6]+rise*a[b+12]+lower*a[b+18]+peak*a[b+24];
            }
            var spin=Value(0)*f.Right+Value(1)*f.Across+Value(2)*axis;
            var center=f.Center+.002f*f.Right-.0017f*f.Across;
            var roll=spin.sqrMagnitude>1e-10f?Quaternion.AngleAxis(spin.magnitude,spin):Quaternion.identity;
            var shift=(Value(3)*f.Right+Value(4)*f.Across+Value(5)*axis)*.001f;
            for(int k=Wrist;k<SideCount;k++)
            {
                p[k]=center+shift+roll*(p[k]-center);
                q[k]=roll*q[k];
            }
        }

        private bool PlaceOffsetHand(HandSurface frame,CommanderView display)
        {
            if(frame.Paired || !HasTwoHandFit() || gloveIndex<0)return false;
            // Select the geometry actually drawn. A receiver style can
            // replace both the barrel and the direction of its front grip.
            short[] pose;
            if(display!=null)
            {
                if(frame.Column)
                {
                    pose=SupportProfiles.ForAttachment(display.GripVisual,display.FrontContactName);
                    if(pose==null)return false;
                }
                else if(display.GripVisual=="LewisSR01_WL" && frame.Canopy>.15f)
                    pose=SupportProfiles.Receiver;
                else
                {
                    pose=SupportProfiles.UnderBarrel(display.GripVisual,frame);
                    if(pose==null)return false;
                }
            }
            else
            {
                if((!frame.Column && !(frame.OffsetLoop && frame.Overhand)) || !MeasuredFrontPart())return false;
                if(frame.Column && measuredColumn)pose=SupportProfiles.MountedColumn;
                else if(!frame.Column && measuredHandle)pose=SupportProfiles.Handle;
                else return false;
            }
            int index=gloveIndex*35;
            if(index+35>pose.Length || pose[index]==short.MinValue)return false;
            if(display!=null)
                SupportProfiles.ApplyJointContact(display.GripVisual,gloveIndex*2,ref pose,ref index);
            PresentMeasuredHand(0,frame,0,0,pose,index,true,null,true);
            return true;
        }

        private void PresentMeasuredHand(int start,HandSurface f,int side,int at,short[] numbers,int offset,
                                         bool bound,float[] basisPose,bool raised)
        {
            bool right=start!=0;
            float Value(int i)=>bound?numbers[offset+i]*.01f:basisPose[at+i];
            var middle=new Vector3(Value(0),Value(1),Value(2))*.001f;
            var grip=raised && !f.Column?Quaternion.LookRotation(f.Axis,f.Across):Quaternion.LookRotation(f.Across,f.Axis);
            var rest=shape.Rest;
            var palm=Quaternion.LookRotation(rest[start+14]-rest[start+Wrist],rest[start+11]-rest[start+20]);
            var orientation=Quaternion.AngleAxis(Value(5),Vector3.forward)*
                Quaternion.AngleAxis(Value(3),Vector3.up)*Quaternion.AngleAxis(-Value(4),Vector3.right);
            int wrist=start+Wrist;
            q[wrist]=grip*orientation*Quaternion.Inverse(palm);
            p[wrist]=f.Center+grip*middle-q[wrist]*(rest[start+14]-rest[wrist]);
            bool remember=!raised && !pairedKnown[side] && motion==SignatureAction.Idle && !interacting &&
                neutralTime>.105f && confidence[side]>.995f && inspectMix<.001f;
            var inverse=Quaternion.Inverse(driver[wrist].rotation*shape.FromDriver[wrist]);
            for(int j=0;j<5;j++)
            {
                int index=6+j*5,first=start+Digits+3*j;
                float yaw=Value(index)*Mathf.Deg2Rad;
                float pitch=Value(index+1)*Mathf.Deg2Rad;
                var forward=new Vector3(Mathf.Sin(yaw)*Mathf.Cos(pitch),Mathf.Sin(pitch),Mathf.Cos(yaw)*Mathf.Cos(pitch));
                var hinge=j==0?(right?new Vector3(.79f,.6f,.36f):new Vector3(.62f,.76f,-.18f)):
                    (right?Vector3.down:Vector3.up);
                if(raised && !right && f.Column && j==0 && activeArt!=null)hinge=new Vector3(1,-.13f,0);
                if(raised && !f.Column)
                {
                    if(f.OffsetLoop)hinge=j==0?new Vector3(.24f,-.82f,-.56f):Vector3.back;
                    else hinge=j==0?new Vector3(-.7f,.4f,-.52f):new Vector3(-.78f,.18f,.62f);
                }
                var frame=grip*Quaternion.LookRotation(forward,hinge)*Quaternion.AngleAxis(Value(index+4),Vector3.forward);
                for(int k=0;k<3;k++)
                {
                    int bone=first+k;
                    if(k>0)frame*=Quaternion.AngleAxis(Value(index+1+k),Vector3.up);
                    if(j==0 && k>0)
                        frame*=Quaternion.AngleAxis(-Value(29+2*k),Vector3.right)*
                            Quaternion.AngleAxis(Value(30+2*k),Vector3.forward);
                    if(!shape.CanBend[bone])continue;
                    var target=frame*Quaternion.Inverse(shape.DigitFrame[bone]);
                    if(!raised && driver[bone])
                    {
                        var raw=inverse*driver[bone].rotation*shape.FromDriver[bone];
                        if(remember)pairedBase[bone]=raw;
                        if(pairedKnown[side] && motion!=SignatureAction.Switch)
                        {
                            float freedom=right && j==1?12f:motion==SignatureAction.Idle?1.2f:3.5f;
                            var delta=Quaternion.Inverse(pairedBase[bone])*raw;
                            target*=Quaternion.RotateTowards(Quaternion.identity,delta,freedom);
                        }
                    }
                    q[bone]=target;
                }
            }
            if(remember)pairedKnown[side]=true;
            RebuildFingers(start);
        }
    }
}
