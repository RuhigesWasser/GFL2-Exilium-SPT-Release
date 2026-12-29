using System;
using System.Collections.Generic;
using EFT;
using UnityEngine;

namespace Gfl2.Destroyer
{
    // A cross section of the displayed prop in world coordinates. Read only,
    // entirely separate from inventory, physics and the simulation skeleton.
    internal struct HandSurface
    {
        internal Vector3 Center,Right,Across,Axis;
        internal Quaternion Presentation;
        internal float Horizontal,Vertical,Length,Wide,Canopy;
        internal bool Column,Paired,Overhand,OffsetLoop,Joined;
        internal Vector2 Coordinates(Vector3 p)
        {
            Vector3 v=p-Center;
            return new Vector2(Vector3.Dot(Right,v),Vector3.Dot(Across,v));
        }
        internal Vector3 Vector(Vector2 p) => Right*p.x+Across*p.y;
        internal static HandSurface At(Vector3 center,Vector3 right,Vector3 up,Vector3 front,float width,float span,bool column,bool paired,float slope=0)
        {
            var axis=column?(up+front*slope).normalized:front;
            var across=column?Vector3.Cross(right,axis).normalized:Vector3.Cross(axis,right).normalized;
            return new HandSurface{Center=center, Right=right,Across=across,Axis=axis,Column=column,Paired=paired,
                Horizontal=Mathf.Clamp(width,.008f,.037f),Vertical=Mathf.Clamp(span,.009f,.041f)};
        }
    }

    public sealed partial class DestroyerAppearance
    {
        internal bool HasOriginalHands(EFT.PlayerBody body)
        {
            foreach(var entry in changed.Values)
                if(entry.Slot==3 && entry.Owner==body && entry.Binding?.Hand?.Valid==true)return true;
            return false;
        }
        internal CommanderView LocalHandDisplay(Player actor)
        {
            var v=commanderView;
            if(v==null || v.Parked || commanderLocal!=actor || !v.Root || !v.Root.activeInHierarchy ||
               !v.Current() || !CanShowCommanderView(actor))return null;
            return v;
        }
    }

    internal sealed partial class HandEnvelope
    {
        // Signed distance in the authored fore-end. A missing section
        // must not look like a contact just because its depth is zero.
        internal float SkinDepth(Vector3 p)
        {
            float d=Sample(p,true);
            return d+Mathf.Abs(p.z)>.00045f?d:-.10f;
        }

        // Detect a wide shelf on the camera side of the support from the
        // real presentation geometry. A narrow rail or an open sight is
        // not an overhang. The sample is evaluated once per display.
        internal float SupportCanopy(Vector3 seat)
        {
            float first=0,second=0;
            for(int i=0;i<=15;i++)
            {
                float width=0;
                for(int j=0;j<=7;j++)
                    width=Mathf.Max(width,Sample(new Vector3(seat.x-.055f-i*.012f,seat.y+.009f+j*.009f,0),true));
                if(width>first){second=first;first=width;}
                else if(width>second)second=width;
            }
            return Mathf.SmoothStep(0,1,Mathf.InverseLerp(.056f,.084f,second));
        }
    }

    internal sealed partial class CommanderView
    {
        private HandEnvelope measuredCanopy;
        private float canopy;
        private float CanopyWeight()
        {
            var h=ContactShape;
            if(h==null || string.IsNullOrEmpty(bookModel))return 0;
            if(h!=measuredCanopy)
            {
                measuredCanopy=h;
                canopy=ArtSurfaces.TryGetValue(bookModel,out var entry)?h.SupportCanopy(entry.Support):0;
            }
            return canopy;
        }
        // The old view was fitted to the host's stretched arms. Give the
        // shorter source fingers room in the idle view. A constant shift in
        // view-rig space keeps the original sway; the lens path is unchanged.
        private void FrameOriginalHands(Camera camera)
        {
            if(!camera || !Root || !anchor || Type<1 || Type>6 || lensMix>=.9999f)return;
            var host=DestroyerAppearance.Instance;
            if(!host || !host.HasOriginalHands(OwnerBody))return;
            bool paired=Type==1;
            float up=paired?.044f:.025f;
            float forward=paired?.085f:Mathf.Lerp(.078f,.097f,nativeNarrow);
            if(!paired)
            {
                float plate=CanopyWeight();
                forward-=.042f*plate;
                // The round magazine masks the contact from above. Keep
                // the palm where the receiver was measured, and lift the
                // complete display slightly away from the viewing ray.
                bool roundPan=bookModel=="LewisSR01_WL" || bookModel=="LewisR01_WL" ||
                    bookModel=="LewisSSR01_WL" || bookModel=="MG_SSR_Set011_WL" ||
                    bookModel=="MG_SR_Cla_B025_WL" || bookModel=="MG_SSR_Cla_Lewis_WL";
                up-=(roundPan?.005f:.040f)*plate;
                // Let a broad top cover clear the support side by a
                // modest resting cant around the long axis of the prop.
                // Follow() starts from the source transform at every draw.
                // Fade to the exact sight transform during the aim blend.
                if(plate>.001f && ArtSurfaces.TryGetValue(bookModel,out var surface))
                {
                    var t=Root.transform;
                    var pivot=t.TransformPoint(authorFrame*surface.Support);
                    var axis=t.TransformVector(authorFrame*Vector3.right).normalized;
                    var roll=Quaternion.AngleAxis((roundPan?-14f:-10f)*plate*(1-lensMix),axis);
                    t.SetPositionAndRotation(pivot+roll*(t.position-pivot),roll*t.rotation);
                }
            }
            Vector3 offset;
            if(anchor.name=="Weapon_root")offset=anchor.forward*up-anchor.up*forward;
            else offset=camera.transform.up*up+camera.transform.forward*forward;
            Root.transform.position+=offset*(1-lensMix);
        }

        private sealed class ArtContact
        {
            internal readonly string Digest;
            internal readonly Vector3 Primary,Support;
            internal readonly Vector2 PrimarySize,SupportSize;
            internal readonly float Lean;
            internal ArtContact(string hash,float x,float y,float w,float d,float tilt,float u,float v,float a,float b)
            {
                Digest=hash;Primary=new Vector3(x,y,0);Support=new Vector3(u,v,0);
                PrimarySize=new Vector2(w,d);SupportSize=new Vector2(a,b);Lean=tilt;
            }
        }
        internal HandEnvelope ContactShape=>movingLease?movingLease.HandHull:null;
        internal string GripVisual=>bookModel;
        private Mesh measuredFront;
        private string frontName;
        internal string FrontContactName
        {
            get
            {
                if(!movingLease || movingLease.HandShapes.Count==0)return null;
                var socket=movingLease.HandShapes[0];
                if(!socket || !socket.gameObject.activeInHierarchy)return null;
                var mesh=socket.sharedMesh;
                if(!mesh)return null;
                if(measuredFront!=mesh)
                {
                    measuredFront=mesh;
                    frontName=mesh.name;
                }
                return frontName;
            }
        }

        // A skin has one real size throughout a first-person session. The
        // measured palm, front support and lens all share this scale. Keep
        // camera compression and the host weapon completely independent.
        // Values below are settled view-space measurements (before z squash).
        private float RestingGripSpan(string model)
        {
            if(string.IsNullOrEmpty(model) || !ArtSurfaces.TryGetValue(model,out var surface))return 0;
            switch(model)
            {
                case "VoymastinaSR01_WL":size=1.088604f;break;
                case "LewisSR01_WL":case "NikketaSR01_WL":size=1.04f;break;
                case "BastiSSR01_WL":size=.937662f;break;
                case "EaglettaSSR01_WL":size=.870483f;break;
                case "FlorenceSSR01_WL":size=.963474f;break;
                case "WelrodSSR01_WL":size=.724539f;break;
                case "BastiR01_WL":case "BastiSR01_WL":
                case "HR_SR_Cla_B032_WL":case "HR_SSR_Cla_Basti_WL":size=1.037177f;break;
                case "HR_SR_Cla_A001_WL":size=.938050f;break;
                case "HR_SR_Cla_B028_WL":case "HR_SSR_Cla_Welrod_WL":
                case "WelrodSR01_WL":size=.738770f;break;
                case "WelrodR01_WL":size=.741237f;break;
                default:size=Type==1?1.04f:1f;break;
            }
            if(Type==1 || surface.SupportSize.x<=0)return 0;
            return Mathf.Clamp(size*(surface.Support.x-surface.Primary.x),0,.65f);
        }

        internal bool HandTarget(bool left,out HandSurface frame)
        {
            frame=default;
            if(!FirstPerson || !Root || !movingLease || Type<1 || Type>6 || string.IsNullOrEmpty(bookModel) ||
               !ArtSurfaces.TryGetValue(bookModel,out var s) || !movingLease.Meshes.ContainsKey(s.Digest))return false;
            var t=Root.transform;
            Vector3 rx=t.TransformVector(authorFrame*Vector3.back);
            Vector3 up=t.TransformVector(authorFrame*Vector3.up);
            Vector3 front=t.TransformVector(authorFrame*Vector3.right);
            bool pair=Type==1;
            bool column=!left || pair;
            Vector3 center=column?s.Primary:s.Support;
            Vector2 extent=column?s.PrimarySize:s.SupportSize;
            var pos=t.TransformPoint(authorFrame*center);
            float w=extent.x*rx.magnitude;
            float h=extent.y*(column?front:up).magnitude;
            float slope=column?s.Lean*front.magnitude/Mathf.Max(.01f,up.magnitude):0;
            float supportLength=0;
            if(left && !pair && movingLease.HandShapes.Count>0)
            {
                var socket=movingLease.HandShapes[0];
                if(socket && socket.gameObject.activeInHierarchy && socket.sharedMesh)
                {
                    var b=socket.sharedMesh.bounds;
                    var ctr=socket.transform.TransformPoint(b.center);
                    var ext=ExtentsIn(t.worldToLocalMatrix*socket.transform.localToWorldMatrix,b.extents);
                    var extents=ExtentsIn(Matrix4x4.Rotate(Quaternion.Inverse(authorFrame)),ext);
                    if(extents.y>.021f && extents.y>extents.x*1.07f && extents.y>extents.z &&
                       extents.y<.096f && (ctr-pos).sqrMagnitude<.011f)
                    {
                        pos=ctr;
                        w=Mathf.Clamp(extents.z*rx.magnitude,.011f,.037f);
                        h=Mathf.Clamp(extents.x*front.magnitude,.012f,.025f);
                        supportLength=extents.y*up.magnitude;
                        column=true;
                    }
                }
            }
            frame=HandSurface.At(pos,rx.normalized,up.normalized,front.normalized,w,h,column,pair,slope);
            frame.Length=supportLength;
            if(left && !pair)
            {
                CheckShelf(ref frame);
                if(!column)frame.Canopy=CanopyWeight();
            }
            frame.Presentation=Quaternion.LookRotation(front,up);
            return true;
        }
    }

    internal sealed partial class FirstPersonHandPose
    {
        private Transform referenceFrame;
        private Transform[] references,activeMarkers;
        private readonly List<MeshRenderer> surfaces=new List<MeshRenderer>(80);
        private readonly int[] chosen={-1,-1};
        private readonly List<LODGroup> levels=new List<LODGroup>(32);
        private readonly HashSet<Renderer> lowerDetail=new HashSet<Renderer>();
        private int detailKey;
        // Classify once per topology change. An enabled bolt can have the
        // dimensions of a fore-end and may even use a sibling gun's LOD.
        // It can never carry a hand. Nested rails have their own slots.
        private readonly HashSet<MeshRenderer> foreEnds=new HashSet<MeshRenderer>();
        private readonly HashSet<MeshRenderer> movingParts=new HashSet<MeshRenderer>();
        private readonly HashSet<MeshRenderer> gasTubes=new HashSet<MeshRenderer>();
        private void RegisterContactRole(MeshRenderer mesh,Transform root)
        {
            for(var node=mesh.transform;node && node!=root;node=node.parent)
            {
                var name=node.name;
                if(name=="weapon_bolt" || name.StartsWith("weapon_bolt_",StringComparison.Ordinal) ||
                   name=="weapon_slide" || name=="weapon_charging_handle" || name=="weapon_charge_handle")
                {
                    movingParts.Add(mesh);
                    return;
                }
                if(!name.StartsWith("mod_",StringComparison.Ordinal))continue;
                if(name=="mod_handguard" || name.StartsWith("mod_handguard_",StringComparison.Ordinal))
                    foreEnds.Add(mesh);
                else if(name=="mod_gas_block" || name.StartsWith("mod_gas_block_",StringComparison.Ordinal))
                    gasTubes.Add(mesh);
                return;
            }
        }
        internal static void FindDistantSurfaces(Transform root,List<LODGroup> levels,HashSet<Renderer> lower,IList<MeshRenderer> all=null)
        {
            lower.Clear();
            root.GetComponentsInChildren(true,levels);
            foreach(var group in levels)
            {
                if(!group || group.lodCount<2)continue;
                bool high=false;
                foreach(var lod in group.GetLODs())
                {
                    if(lod.renderers==null)continue;
                    bool active=false;
                    foreach(var r in lod.renderers)
                    {
                        if(!r)continue;
                        if(high)lower.Add(r);
                        else if(r.enabled && r.gameObject.activeInHierarchy)active=true;
                    }
                    high|=active;
                }
            }
            // Some first-person groups have no LODGroup component in this
            // hierarchy. Hidden low-detail siblings can still be enabled.
            // Suppress a lower layer only with a matching active near mesh.
            if(all==null)all=root.GetComponentsInChildren<MeshRenderer>(true);
            foreach(var r in all)
            {
                if(!r || lower.Contains(r) || !r.enabled || !r.gameObject.activeInHierarchy)continue;
                string label=r.name;
                int at=label.LastIndexOf("LOD",StringComparison.OrdinalIgnoreCase);
                int digit=at+3;
                if(at<0 || digit>=label.Length || label[digit]<'1' || label[digit]>'9')continue;
                string close=label.Substring(0,digit)+"0"+label.Substring(digit+1);
                var parent=r.transform.parent;
                if(!parent)continue;
                foreach(var v in all)
                {
                    if(!v || v==r || v.transform.parent!=parent || !v.enabled || !v.gameObject.activeInHierarchy)continue;
                    if(!string.Equals(v.name,close,StringComparison.OrdinalIgnoreCase))continue;
                    lower.Add(r);break;
                }
            }
        }
        private object item;
        private float scan;
        private Transform NativeAnchor()
        {
            // The outer view root includes the camera's depth compression.
            // The inner marker parent follows actual draw and inspection clips.
            if(references!=null && references.Length>1 && references[1])
            {
                var parent=references[1].parent;
                if(parent && parent.IsChildOf(referenceFrame))return parent;
            }
            return referenceFrame;
        }
        private HandSurface FromNative(HandSurface local,Transform pivot)
        {
            var frame=local;
            var x=pivot.TransformVector(local.Right);
            var y=pivot.TransformVector(local.Across);
            var axis=pivot.TransformVector(local.Axis).normalized;
            var right=Vector3.ProjectOnPlane(x,axis).normalized;
            if(local.Joined)
            {
                // In an inspection the depth-compressed native basis is
                // sheared. Use its closest in-plane rotation so the palm
                // follows both the stock side and the fore-aft direction.
                var normal=Vector3.Cross(axis,y);
                if(Vector3.Dot(right,normal)>0)right=(right+normal.normalized).normalized;
            }
            frame.Center=pivot.TransformPoint(local.Center);
            frame.Right=right;
            frame.Axis=axis;
            frame.Across=local.Column?Vector3.Cross(right,axis).normalized:Vector3.Cross(axis,right).normalized;
            frame.Horizontal*=Mathf.Clamp(Mathf.Abs(Vector3.Dot(x,right)),.63f,1.50f);
            frame.Vertical*=Mathf.Clamp(Mathf.Abs(Vector3.Dot(y,frame.Across)),.63f,1.50f);
            return frame;
        }
        private readonly NativeHandSection[] sections=new NativeHandSection[2];
        private readonly HandSurface[] nativeLocal=new HandSurface[2];
        private readonly Transform[] nativePivots=new Transform[2];
        private readonly int[] consecutive=new int[2];
        // Preparing a local cross section is independent of accepting
        // a resting pose. The draw action has several frames of useful
        // geometry before the animation returns control to the player.
        private struct PreparedGrip
        {
            internal MeshRenderer Surface,Lower;
            internal Transform Pivot;
            internal HandSurface Frame;
            internal NativeHandSection Section;
            internal int Request;
            internal bool Same(MeshRenderer part,MeshRenderer lower,Transform pivot,HandSurface f)
            {
                if(Section==null || !Surface || Surface!=part || Lower!=lower || Pivot!=pivot ||
                   f.Overhand!=Frame.Overhand || f.Column!=Frame.Column || f.Joined!=Frame.Joined ||
                   f.OffsetLoop!=Frame.OffsetLoop || Mathf.Abs(Frame.Horizontal-f.Horizontal)>.002f ||
                   Mathf.Abs(Frame.Vertical-f.Vertical)>.003f)return false;
                var change=pivot.TransformVector(f.Center-Frame.Center);
                var axis=pivot.TransformVector(f.Axis).normalized;
                float along=Vector3.Dot(change,axis);
                return Mathf.Abs(along)<.009f && (change-axis*along).sqrMagnitude<.000009f;
            }
        }
        private readonly PreparedGrip[] preparedGrip=new PreparedGrip[2];
        private NativeHandSection.DrawGeometry drawGeometry;
        private void PrepareGripSurfaces()
        {
            if(drawGeometry!=null || references==null || references.Length<2 ||
                !references[0] || !references[1] || !references[0].IsChildOf(referenceFrame) ||
                !references[1].IsChildOf(referenceFrame))return;
            drawGeometry=new NativeHandSection.DrawGeometry();
            try{drawGeometry.Prepare(surfaces,references[0],references[1]);}
            catch{drawGeometry=null;}
        }

        // Some wooden fore-ends and their vertical handle are a single
        // mesh with no separate grip slot. A full-mesh bounding box would
        // put the fingers on the upper cover. Locate the lower column
        // from the animated hand, then let the measured cuts refine it.
        private bool IntegratedForegrip(Matrix4x4 toRig,Vector3 hand,out int found,out Vector3 at,out Vector3 extent)
        {
            found=-1;at=extent=default;
            if(foreEnds.Count==0)return false;
            var spread=toRig.MultiplyVector(driver[11].position-driver[20].position);
            if(spread.z<.042f || spread.z<Mathf.Abs(spread.y)*1.45f)return false;
            var middle=toRig.MultiplyPoint3x4((driver[14].position+driver[17].position)*.5f);
            var curl=toRig.MultiplyPoint3x4((driver[15].position+driver[18].position)*.5f);
            if(curl.x-middle.x<.018f || Mathf.Abs(curl.x)>.035f)return false;
            float best=float.MaxValue;
            for(int k=0;k<surfaces.Count;k++)
            {
                var v=surfaces[k];
                if(!v || !foreEnds.Contains(v) || !v.enabled || !v.gameObject.activeInHierarchy ||
                    !v.transform.IsChildOf(referenceFrame))continue;
                var m=toRig*v.transform.localToWorldMatrix;
                var b=v.localBounds;
                var c=m.MultiplyPoint3x4(b.center);
                var e=b.extents;
                float Ext(int i)=>Mathf.Abs(m[i,0])*e.x+Mathf.Abs(m[i,1])*e.y+Mathf.Abs(m[i,2])*e.z;
                float half=Ext(2),width=Ext(0),length=Ext(1);
                if(half<=.055f || width<.01f || width>.035f || length<.032f ||
                   Mathf.Abs(c.x)>.018f || Mathf.Abs(c.y-hand.y)>length+.01f ||
                   middle.z>c.z || middle.z-(c.z-half)<.020f || middle.z>-.04f)continue;
                float radius=Mathf.Clamp(width*.80f,.011f,.021f);
                float seat=Mathf.Clamp(curl.y+radius*2f,c.y-length+radius,c.y+length-radius);
                float error=Mathf.Abs(seat-c.y)+Mathf.Abs(c.x);
                if(error>=best)continue;
                best=error;found=k;
                at=new Vector3(c.x,middle.z,-seat);
                extent=new Vector3(width,half,radius);
            }
            return found>=0;
        }

        private bool ReferenceContact(bool left,bool pair,out HandSurface result,bool capture=false,bool drawing=false,bool arriving=false,bool supportApproach=false)
        {
            result=default;
            var root=referenceFrame;
            if(!root || root.name!="Weapon_root")return false;
            bool vertical=!left || pair;
            int s=left && !pair?0:23;
            int index=left?0:1;
            var pivot=NativeAnchor();
            if(!pivot)return false;
            if(pair && HasTwoHandFit() && TryMeasuredGrip(pivot,index,out result))return true;
            var cached=retainedSurface[index];
            if(cached && cached.enabled && cached.gameObject.activeInHierarchy &&
               cached.transform.IsChildOf(root) && nativePivots[index]==pivot &&
               nativeLocal[index].Horizontal>0)
            {
                result=FromNative(nativeLocal[index],pivot);
                if(!pair && sections[index]!=null)result=sections[index].Fit(result);
                return true;
            }
            retainedSurface[index]=null;
            sections[index]=null;
            var scale=new Vector3(root.TransformVector(Vector3.right).magnitude,
                root.TransformVector(Vector3.up).magnitude,root.TransformVector(Vector3.forward).magnitude);
            if(Mathf.Min(scale.x,Mathf.Min(scale.y,scale.z))<.001f)return false;
            var toRig=Matrix4x4.Scale(scale)*pivot.worldToLocalMatrix;
            var right=Vector3.right;
            var up=Vector3.forward;
            var front=Vector3.down;
            var center=toRig.MultiplyPoint3x4((driver[s+12].position+driver[s+14].position+driver[s+17].position)/3);
            float z=Vector3.Dot(front,center)-(vertical?.01f:0);
            float y=Vector3.Dot(up,toRig.MultiplyPoint3x4(driver[s+(vertical?14:10)].position));
            // Some host animations turn the palm over a raised loop. The
            // knuckle order along the prop and thumb height both reverse.
            // Infer this from the live hand rather than the inventory group.
            bool over=false;
            if(!vertical)
            {
                var sign=toRig.MultiplyVector(driver[11].position-driver[20].position);
                var rise=toRig.MultiplyVector((driver[14].position+driver[17].position)*.5f-driver[8].position);
                over=Vector3.Dot(sign,front)<-.009f && Vector3.Dot(rise,up)>.015f;
            }
            float score=float.MaxValue;
            int best=-1;
            // A normal cradle belongs to the installed guard at the palm,
            // not to whichever long part happens to be closest to the thumb.
            bool onGuard=false;
            Vector3 pick=default,ext=default;
            for(int k=0;k<surfaces.Count;k++)
            {
                var v=surfaces[k];if(!v || !v.enabled || !v.gameObject.activeInHierarchy)continue;
                // During a draw the animated knuckles can pass the gas tube
                // before reaching an integral handle. Wait for a real bearing.
                if(!vertical && (movingParts.Contains(v) ||
                   (!over && foreEnds.Count!=0 && gasTubes.Contains(v))))continue;
                var tr=v.transform;
                if(!tr.IsChildOf(root))continue;
                var b=v.localBounds;
                var m=toRig*tr.localToWorldMatrix;
                var ctr=m.MultiplyPoint3x4(b.center);
                var d=ctr;
                float x0=Vector3.Dot(d,right),y0=Vector3.Dot(d,up),z0=Vector3.Dot(d,front);
                if(Mathf.Abs(x0)>.044f || Mathf.Abs(y0-y)>.12f)continue;
                var a=m.MultiplyVector(new Vector3(b.extents.x,0,0));
                var b0=m.MultiplyVector(new Vector3(0,b.extents.y,0));
                var c=m.MultiplyVector(new Vector3(0,0,b.extents.z));
                float Ext(Vector3 axis)=>Mathf.Abs(Vector3.Dot(a,axis))+Mathf.Abs(Vector3.Dot(b0,axis))+Mathf.Abs(Vector3.Dot(c,axis));
                float width=Ext(right),height=Ext(up),length=Ext(front);
                if(width<.007f||width>.041f)continue;
                float cost;
                if(vertical)
                {
                    if(height<.029f || length>.058f || length<.011f || height<.94f*length || y0>-.013f ||
                       Mathf.Abs(z0-z)>.078f)continue;
                    cost=Mathf.Abs(z0-z)+.52f*Mathf.Abs(y0-y)+.34f*Mathf.Abs(width-.016f)+.8f*Mathf.Abs(length-.024f);
                }
                else
                {
                    if(length<.035f || height<.010f || height>.055f || length<height ||
                       Mathf.Abs(z-z0)>length+.026f || Mathf.Abs(y0-y)>.059f)continue;
                    cost=Mathf.Abs(y-y0)+1.25f*Mathf.Abs(width-.026f)+.72f*Mathf.Abs(height-.03f)+
                         Mathf.Max(0,Mathf.Abs(z-z0)-length+.02f);
                }
                bool guard=!vertical && !over && foreEnds.Contains(v) &&
                    Mathf.Abs(z0-z)<=length+.006f && Mathf.Abs(x0)<.026f;
                // A previous cover must not displace the actual load face.
                // Retain only a tie-break on parts in the handguard slot.
                if(!capture && k==chosen[index])cost-=guard?.0005f:.004f;
                if(guard)
                {
                    // On a split guard the vented cover is directly above
                    // the thumb. Prefer the load face nearest the knuckles.
                    float low=y0-height;
                    cost+=Mathf.Clamp(low-center.z,0f,.085f)*.60f;
                }
                if(guard==onGuard ? cost>=score : !guard)continue;
                onGuard=guard;
                pick=new Vector3(x0,y0,z0);
                ext=new Vector3(width,height,length);
                score=cost;best=k;
            }
            int selectedHandle=-1;
            Vector3 hit=default,span=default;
            bool canted=left && !pair && b25Surface>=0;
            bool handle=canted || left && !pair && !over && FindSupportGeometry(toRig,center,out selectedHandle,out hit,out span);
            bool builtIn=!handle && left && !pair && !over &&
                IntegratedForegrip(toRig,center,out selectedHandle,out hit,out span);
            handle|=builtIn;
            if(canted)
            {
                if(!ActiveB25(root))return false;
                best=b25Surface;vertical=true;over=false;
                var mount=toRig*surfaces[best].transform.parent.localToWorldMatrix;
                pick=B25Seat(mount,ref toRig,out right,out up,out front);
                ext=new Vector3(.01874f,.0331f,.01874f);
            }
            else if(handle)
            {
                best=selectedHandle;pick=hit;ext=span;vertical=true;
            }
            bool offsetLoop=left && !pair && over &&
                FindOffsetSupport(toRig,center,out selectedHandle,out hit,out span);
            if(offsetLoop){best=selectedHandle;pick=hit;ext=span;}
            bool integral=left && !pair && !over && !handle &&
                FindIntegralSupport(toRig,center,best,ext,out selectedHandle,out hit,out span);
            if(integral){best=selectedHandle;pick=hit;ext=span;}
            bool joined=!left && !pair && best<0 && FindJoinedGrip(toRig,out selectedHandle,out hit,out span);
            if(joined){best=selectedHandle;pick=hit;ext=span;}
            if(best<0)return false;
            chosen[index]=best;
            MeshRenderer outerShell=null;
            float belowCost=float.MaxValue;
            if(!vertical && !offsetLoop)
            {
                pick.z=Mathf.Clamp(z,pick.z-.82f*ext.z,pick.z+.82f*ext.z);
                // A narrow trim can be the closest renderer at the thumb
                // while a wider layer occupies the palm on the same patch.
                // Only merge concentric, sustained surfaces through the hand.
                float outer=ext.x;
                foreach(var v in surfaces)
                {
                    if(!v || !v.enabled || !v.gameObject.activeInHierarchy || !v.transform.IsChildOf(root) ||
                       movingParts.Contains(v))continue;
                    var bounds=v.localBounds;
                    var m=toRig*v.transform.localToWorldMatrix;
                    var ctr=m.MultiplyPoint3x4(bounds.center);
                    var e=bounds.extents;
                    float width=Mathf.Abs(m.m00)*e.x+Mathf.Abs(m.m01)*e.y+Mathf.Abs(m.m02)*e.z;
                    float length=Mathf.Abs(m.m10)*e.x+Mathf.Abs(m.m11)*e.y+Mathf.Abs(m.m12)*e.z;
                    float height=Mathf.Abs(m.m20)*e.x+Mathf.Abs(m.m21)*e.y+Mathf.Abs(m.m22)*e.z;
                    if(over)
                    {
                        // The inside edge under a raised loop is separate
                        // from its upper surface. Include it in the pad test,
                        // without enclosing the empty middle in a solid oval.
                        float rise=pick.y-ctr.z;
                        if(rise>.012f && rise<.068f && height>.009f && height<.042f &&
                           width>.010f && width<.034f && Mathf.Abs(ctr.x-pick.x)<.007f &&
                           Mathf.Abs(-ctr.y-pick.z)<length-.01f && length>.045f)
                        {
                            float cost=Mathf.Abs(rise-height-ext.y)+Mathf.Abs(width-ext.x)*.3f;
                            if(cost<belowCost){belowCost=cost;outerShell=v;}
                        }
                        continue;
                    }
                    // Do not compare a renderer with itself. A sub-tenth-mm
                    // roundoff in the projected bounds cannot create a second
                    // contact layer and invalidate a ready GPU section.
                    if(v==surfaces[best] || width<=outer+.0001f || width>.033f || length<.045f || height<.016f || height>.063f ||
                       Mathf.Abs(ctr.x-pick.x)>.006f || Mathf.Abs(ctr.z-pick.y)>height*.92f ||
                       Mathf.Abs(-ctr.y-pick.z)>length-.021f)continue;
                    outer=Mathf.Max(outer,width+Mathf.Max(0,pick.x-ctr.x));
                    outerShell=v;
                }
                if(!over)ext.x=Mathf.Min(outer,ext.x+.009f);
            }
            else if(!handle && !offsetLoop)pick.y=Mathf.Clamp(y,pick.y-.48f*ext.y,pick.y+.48f*ext.y);
            var basis=HandSurface.At(right*pick.x+up*pick.y+front*pick.z,
                                     right,up,front,ext.x,vertical?ext.z:ext.y,vertical,pair);
            basis.Overhand=over;basis.OffsetLoop=offsetLoop;basis.Joined=joined;
            var inv=new Vector3(1/scale.x,1/scale.y,1/scale.z);
            basis.Center=Vector3.Scale(inv,basis.Center);
            basis.Right=Vector3.Scale(inv,basis.Right);
            basis.Across=Vector3.Scale(inv,basis.Across);
            basis.Axis=Vector3.Scale(inv,basis.Axis);
            if(updateFrame!=Time.frameCount)
            {
                var previous=nativeLocal[index];
                if(nativePivots[index]==pivot && previous.Horizontal>0 && previous.Overhand==over && previous.Column==vertical && previous.OffsetLoop==offsetLoop && previous.Joined==joined &&
                   (previous.Center-basis.Center).sqrMagnitude<.000009f &&
                   Mathf.Abs(previous.Horizontal-basis.Horizontal)<.002f &&
                   Mathf.Abs(previous.Vertical-basis.Vertical)<.002f)
                    consecutive[index]++;
                else consecutive[index]=0;
            }
            nativeLocal[index]=basis;
            nativePivots[index]=pivot;
            result=FromNative(basis,pivot);
            bool usable=result.Horizontal<.0368f && (canted || offsetLoop || Mathf.Abs(basis.Center.x)<.029f) &&
                (result.Center-root.position).sqrMagnitude<1.35f*1.35f;
            bool commit=capture && consecutive[index]>=4 && usable;
            if(pair)
            {
                if(commit)retainedSurface[index]=surfaces[best];
                return true;
            }
            ref var candidate=ref preparedGrip[index];
            // Sample a fixed grip in its own coordinates before the moving
            // palm reaches it. A change in knuckle height must not discard
            // an asynchronous mesh read and start over on the next frame.
            var samplingFrame=basis;
            var sample=pick;
            if(handle && !builtIn && (supportApproach || candidate.Section?.DuringDraw==true))
            {
                if(!canted)
                {
                    var mesh=surfaces[best];
                    var centre=(toRig*mesh.transform.localToWorldMatrix).MultiplyPoint3x4(mesh.localBounds.center);
                    sample.y=centre.z;
                    samplingFrame.Center+=samplingFrame.Axis*(sample.y-pick.y);
                }
                if(supportApproach){drawing=true;arriving=true;}
            }
            bool matches=candidate.Same(surfaces[best],outerShell,pivot,samplingFrame);
            bool warm=drawing && usable && (consecutive[index]>=1 || arriving) &&
                (candidate.Section==null || arriving && !candidate.Section.Moving ||
                 Time.frameCount-candidate.Request>=2 && !candidate.Section.Moving);
            if(!matches && (warm || commit))
            {
                var section=new NativeHandSection{DuringDraw=warm};
                try
                {
                    section.Begin(surfaces[best],outerShell,toRig,sample,vertical,over,surfaces,ext,pivot,handle,offsetLoop,joined,drawGeometry);
                    candidate=new PreparedGrip{Surface=surfaces[best],Lower=outerShell,Pivot=pivot,
                        Frame=samplingFrame,Section=section,Request=Time.frameCount};
                    matches=true;
                }
                catch{candidate=default;}
                haveShape[index]=false;settledPose[index]=default;
            }
            if(matches)
            {
                var loaded=candidate.Section;
                sections[index]=loaded;
                if(loaded.DuringDraw)
                {
                    // Keep the animation's current longitudinal seat.
                    // The pressure map remains in its sampling frame.
                    var from=candidate.Frame;
                    var diff=basis.Center-from.Center;
                    from.Center+=Vector3.Project(diff,from.Axis);
                    nativeLocal[index]=from;
                    result=loaded.Fit(FromNative(from,pivot));
                }
            }
            if(commit)
            {
                retainedSurface[index]=surfaces[best];
                if(!matches){haveShape[index]=false;settledPose[index]=default;}
                candidate=default;
            }
            return true;
        }
        private bool ActiveB25(Transform root)
        {
            if(!root || b25Surface<0 || b25Surface>=surfaces.Count)return false;
            var part=surfaces[b25Surface];
            return part && part.enabled && part.gameObject.activeInHierarchy && part.transform.IsChildOf(root);
        }

        // A reload or an attachment change can reorder the renderer list
        // without changing either grip. Preserve identity, never the slot.
        private MeshRenderer SelectedSurface(int side)
        {
            int index=chosen[side];
            return (uint)index<(uint)surfaces.Count ? surfaces[index] : null;
        }
        private void RestoreSurfaceIndex(int side,MeshRenderer prior)
        {
            int index=-1;
            if(prior && prior.enabled && prior.gameObject.activeInHierarchy)
                for(int i=0;i<surfaces.Count;i++)
                    if(Gfl2Ref.Same(surfaces[i],prior)){index=i;break;}
            chosen[side]=index;
            if(index<0 || !Gfl2Ref.Same(retainedSurface[side],prior))retainedSurface[side]=null;
        }

        private void RefreshContact()
        {
            if(!player)return;
            var hands=player.HandsController;
            var root=hands?.WeaponRoot;
            if(drawGeometry!=null && (Time.unscaledTime-drawGeometry.TimeStarted>2.4f || neutralTime>.18f))
                drawGeometry=null;
            // The same weapon can lose the adapter or switch LOD mid-scan.
            if(referenceFrame==root && Gfl2Ref.Same(item,hands?.Item) && Time.unscaledTime<scan &&
               (b25Surface<0 || ActiveB25(root)))return;
            if(referenceFrame!=root || !Gfl2Ref.Same(item,hands?.Item))
            {
                supportParts.Clear();nextSupportParts.Clear();hasHandle=false;
                b25Surface=-1;drawGeometry=null;drawArrival=priorDrawArrival=1;drawGripSeated=false;
                drawSteady=0;approachedGrip=false;drawAnchor=null;
                neutralTime=0;handoff=0;handoffDelta=Vector3.zero;detailKey=0;
                supportAway=spanKnown=supportClosing=false;supportReset=supportTravel=0;supportSpan=default;
                wristKnown=wristAway=false;handFreeTime=awayDistance=0;homeWrist=default;
                inspectMix=raiseMix=lastPadShift=initialPadShift=0;
                closure=startClosure=passage=beginPassage=sweep=priorSweep=Vector3.zero;
                crossingSpace=priorCrossingSpace=inspectionTravel=priorInspectionTravel=0;
                insideTurn=initialInsideTurn=Quaternion.identity;
                openedDuringInspection=false;
                for(int i=0;i<2;i++)
                {
                    sections[i]=null;webLift[i]=0;settledPose[i]=default;neutralContact[i]=default;
                    chosen[i]=-1;
                    haveShape[i]=false;shapeOwner[i]=null;
                    consecutive[i]=0;neutralGap[i]=0;steadyMarker[i]=0;neutralMarker[i]=default;
                    nativeLocal[i]=default;preparedGrip[i]=default;
                    nativePivots[i]=null;
                    heldDisplay[i]=null;heldDisplacement[i]=Vector3.zero;
                    retainedSurface[i]=null;
                    targetArt[i]=null;
                    confidence[i]=frameConfidence[i]=0;
                    localTargets[i]=targets[i]=default;
                }
            }
            scan=Time.unscaledTime+.45f;
            item=hands?.Item;
            referenceFrame=root;
            references=EftReflectionBindings.PlayerGripRefsField?.GetValue(player) as Transform[];
            activeMarkers=EftReflectionBindings.PlayerMarkersField?.GetValue(player) as Transform[];
            var previousFront=SelectedSurface(0);
            var previousRear=SelectedSurface(1);
            surfaces.Clear();
            if(root)
            {
                root.GetComponentsInChildren(true,surfaces);
                // In first person an enabled LOD1 isn't another physical
                // layer. Choose one level per group and leave every renderer
                // and LOD setting untouched. Refresh on attachment changes.
                int key=17;
                foreach(var v in surfaces)
                    if(v)key=unchecked(key*31+v.GetInstanceID()+(v.enabled && v.gameObject.activeInHierarchy?1:0));
                bool changed=key!=detailKey;
                if(changed)
                {
                    FindDistantSurfaces(root,levels,lowerDetail,surfaces);
                    foreEnds.Clear();movingParts.Clear();gasTubes.Clear();
                    foreach(var v in surfaces)
                        if(v && v.enabled && v.gameObject.activeInHierarchy && !lowerDetail.Contains(v))
                            RegisterContactRole(v,root);
                    detailKey=key;
                }
                if(lowerDetail.Count!=0)
                    for(int i=0;i<surfaces.Count;i++)if(lowerDetail.Contains(surfaces[i]))surfaces[i]=null;
                if(changed)
                {
                    RestoreSurfaceIndex(0,previousFront);
                    RestoreSurfaceIndex(1,previousRear);
                    TrackSupportGeometry(root);
                }
            }
            else
            {
                lowerDetail.Clear();levels.Clear();
                foreEnds.Clear();movingParts.Clear();gasTubes.Clear();
            }
        }
    }
}
