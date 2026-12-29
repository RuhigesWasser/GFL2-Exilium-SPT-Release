using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Gfl2.Destroyer
{
    // The outer bounds can include trim well behind the hand. Measure three
    // short sections of the actual display, once per retained contact. Only
    // small scalar extents survive these callbacks. Never edit the host mesh,
    // enable CPU access, or stall a frame to wait for a graphics buffer.
    internal sealed class NativeHandSection
    {
        private const int Rows=145,Middle=72;
        private readonly float[] outline=new float[Rows*3];
        private int pending;
        // Keep the contact section separate from a wider, coarser strip
        // used only as the free hand moves along the same visible geometry.
        // A fingertip can pass several centimetres behind the resting pad.
        private const int TravelRows=121;
        private int travelColumns=24,travelOrigin=15;
        private float travelStep=.010f;
        private byte[] travel;
        // Separate the trigger opening from the section of the pistol grip.
        // The upper receiver must never change the width or pose of the grip.
        private byte[] guard;
        internal bool HasHousing=>ready && guard!=null;
        internal float HousingDepth(Vector3 point)
        {
            if(!HasHousing)return -.05f;
            float x=point.y*500f+60,z=point.z/travelStep+travelOrigin;
            int i=(int)x,j=(int)z;
            if(x<0 || z<0 || i>=TravelRows-1 || j>=travelColumns-1)return -.05f;
            float u=x-i,v=z-j;
            int a=j*TravelRows+i,b=a+TravelRows;
            float h0=guard[a]+u*(guard[a+1]-guard[a]);
            float h1=guard[b]+u*(guard[b+1]-guard[b]);
            float radius=(h0+v*(h1-h0))*.00025f;
            return radius>.0001f?radius-Mathf.Abs(point.x):-.05f;
        }
        // A side handle can be tilted relative to the renderer origin.
        // Retain its individual cut centres. Mirroring around x=0 would
        // create a second invisible surface on the outside of this handle.
        private Vector4[] loopCuts;
        internal bool HasTravel=>ready && travel!=null;
        internal bool LoopAt(float at,out Vector3 result)
        {
            result=default;
            if(loopCuts==null || !ready)return false;
            // The thin bracket beyond either end of the grip is not
            // a second, wider handle. Continue the last complete section
            // into the bevel for the edge of a wide palm.
            float z=at/travelStep+travelOrigin;
            if(z<firstLoop-5 || z>lastLoop+5 || firstLoop>=lastLoop)return false;
            z=Mathf.Clamp(z,firstLoop,lastLoop);
            int a=Mathf.FloorToInt(z);
            if(a<0 || a>=loopCuts.Length-1)return false;
            var u=loopCuts[a];var v=loopCuts[a+1];
            if(u.w<=0 && v.w<=0)return false;
            var weight=Mathf.Clamp01(z-a);
            var h=u.w<=0?v:v.w<=0?u:Vector4.Lerp(u,v,weight);
            result=new Vector3(h.x,h.y,h.z);
            return true;
        }
        private int firstLoop,lastLoop;
        private void FitLoop()
        {
            for(int i=0;i<loopCuts.Length;i++)
            {
                var ext=loopCuts[i];
                float rx=(ext.y-ext.x)*.5f,ry=(ext.w-ext.z)*.5f;
                if(rx<.006f || ry<.005f || rx>.024f || ry>.024f ||
                   Mathf.Abs(ext.x+ext.y)>.024f || Mathf.Abs(ext.z+ext.w)>.026f)
                    loopCuts[i]=default;
                else
                    loopCuts[i]=new Vector4((ext.x+ext.y)*.5f,(ext.z+ext.w)*.5f,(rx+ry)*.5f,1f);
            }
            firstLoop=lastLoop=travelOrigin;
            while(firstLoop>0 && loopCuts[firstLoop-1].w>0)firstLoop--;
            while(lastLoop<loopCuts.Length-1 && loopCuts[lastLoop+1].w>0)lastLoop++;
        }
        internal float TravelDepth(Vector3 point)=>Mathf.Max(0,SignedOverlap(point));
        internal float SignedOverlap(Vector3 point)
        {
            if(!HasTravel)return -.05f;
            if(LoopAt(point.z,out var ring))
            {
                float a=point.x-ring.x,b=point.y-ring.y;
                return ring.z-Mathf.Sqrt(a*a+b*b);
            }
            if(loopCuts!=null && lastLoop>firstLoop)return -.05f;
            float x=point.y*500f+60,z=point.z/travelStep+travelOrigin;
            int i=(int)x,j=(int)z;
            if(x<0 || z<0 || i>=TravelRows-1 || j>=travelColumns-1)return -.05f;
            float u=x-i,v=z-j;
            int n=j*TravelRows+i;
            float low=travel[n]+u*(travel[n+1]-travel[n]);
            float high=travel[n+TravelRows]+u*(travel[n+TravelRows+1]-travel[n+TravelRows]);
            float radius=(low+v*(high-low))*.00025f;
            return radius>.0001f?radius-Mathf.Abs(point.x):-.05f;
        }
        // Lateral overlap is a poor distance estimate at the bottom
        // edge of a stock. Measure the nearest wall of the acquired
        // section in both directions. This runs only when binding a grasp.
        internal float BearingDistance(Vector3 point)
        {
            if(!HasTravel)return -.016f;
            float z=point.z/travelStep+travelOrigin;
            if(z<0 || z>=travelColumns-1)return -.016f;
            int layer=(int)z,offset=layer*TravelRows;
            float weight=z-layer;
            float row=point.y*500f+60f;
            if(row<0 || row>=TravelRows-1)return -.016f;
            int index=(int)row;
            float lateral=Mathf.Abs(point.x);
            float Level(int k)
            {
                int j=offset+k;
                return (travel[j]+(travel[j+TravelRows]-travel[j])*weight)*.00025f;
            }
            float a=Level(index),b=Level(index+1);
            bool inside=a+(b-a)*(row-index)>lateral;
            float best=.016f*.016f;
            for(int k=0;k<=8;k++)
            {
                float lower=Mathf.Max(0,(k-1)*.002f);
                if(lower*lower>=best)break;
                for(int j=0;j<2;j++)
                {
                    int level=j==0?index+k:index-1-k;
                    if(level<0 || level>=TravelRows-1)continue;
                    float baseWidth=Level(level),end=Level(level+1);
                    if(baseWidth+end<.0003f)continue;
                    float delta=end-baseWidth,dx=lateral-baseWidth,dy=(row-level)*.002f;
                    float t=Mathf.Clamp01((dx*delta+dy*.002f)/(delta*delta+.000004f));
                    float h=dy-t*.002f,w=dx-t*delta;
                    best=Mathf.Min(best,h*h+w*w);
                }
            }
            return (inside?1f:-1f)*Mathf.Sqrt(best);
        }
        private void AddTravel(Vector3 a,Vector3 b,Vector3 c,bool upper)
        {
            var layer=upper?guard:travel;
            if(layer==null)return;
            float left=Mathf.Min(a.z,Mathf.Min(b.z,c.z)),right=Mathf.Max(a.z,Mathf.Max(b.z,c.z));
            int u=Mathf.Max(0,Mathf.CeilToInt(left/travelStep+travelOrigin));
            int v=Mathf.Min(travelColumns-1,Mathf.FloorToInt(right/travelStep+travelOrigin));
            for(int ix=u;ix<=v;ix++)
            {
                float z=(ix-travelOrigin)*travelStep;
                var p=a;var q=b;var r=c;
                bool i=p.z>z,j=q.z>z,k=r.z>z;
                if(i==j && j==k)continue;
                if(i==j){p=c;r=a;}
                else if(i==k){p=b;q=a;}
                var x=p+(q-p)*((z-p.z)/(q.z-p.z));
                var y=p+(r-p)*((z-p.z)/(r.z-p.z));
                if(x.y>y.y){var tmp=x;x=y;y=tmp;}
                int start=Mathf.Max(-60,Mathf.CeilToInt(x.y*500));
                int end=Mathf.Min(60,Mathf.FloorToInt(y.y*500));
                if(start>end)continue;
                float slope=(y.x-x.x)/Mathf.Max(.000001f,y.y-x.y);
                for(int row=start;row<=end;row++)
                {
                    float hit=x.x+(row*.002f-x.y)*slope;
                    if(loopCuts!=null && Mathf.Abs(hit)<.030f && Mathf.Abs(row)<15)
                    {
                        var cut=loopCuts[ix];
                        cut.x=Mathf.Min(cut.x,hit);cut.y=Mathf.Max(cut.y,hit);
                        cut.z=Mathf.Min(cut.z,row*.002f);cut.w=Mathf.Max(cut.w,row*.002f);
                        loopCuts[ix]=cut;
                    }
                    float penetration=Mathf.Abs(hit);
                    if(penetration>.048f)continue;
                    int n=ix*TravelRows+row+60;
                    byte value=(byte)Mathf.RoundToInt(penetration*4000f);
                    if(layer[n]<value)layer[n]=value;
                }
            }
        }
        private float finished=-100;
        private float width,height,center,tilt;
        private bool column,open;
        private bool ready,fitted;
        private Matrix4x4 fromAnchor;
        internal Matrix4x4 CoordinatesIn(Transform pivot)=>fromAnchor*pivot.worldToLocalMatrix;
        // Geometry read while the source is drawing the weapon is
        // applied during that approach. A changing outfit at rest still
        // uses the original arrival time.
        internal bool DuringDraw;
        private float Progress=>ready?(DuringDraw?1f:Mathf.SmoothStep(0,1,(Time.unscaledTime-finished)/.14f)):0;
        internal bool Moving=>pending>0 || !DuringDraw && ready && Time.unscaledTime-finished<.15f;
        internal bool Ready=>ready;
        internal float Blend=>Progress;
        // Interpolate longitudinally. Opposite ends of a resting hand can
        // touch quite different profiles, especially the little finger.
        private float DepthAt(Vector3 p)
        {
            float row=p.y*1000+Middle,layer=p.z/.031f+1;
            if(row<0 || row>=Rows-1 || layer<-.85f || layer>2.85f)return -1;
            layer=Mathf.Clamp(layer,0,2);
            int j=Mathf.Min(1,(int)layer),i=(int)row,at=i+j*Rows;
            var a=Mathf.Lerp(outline[at],outline[at+1],row-i);
            var b=Mathf.Lerp(outline[at+Rows],outline[at+Rows+1],row-i);
            return Mathf.Lerp(a,b,layer-j)-Mathf.Abs(p.x);
        }
        internal float MovingPressure(Matrix4x4 profile,Vector3 p,Vector3 direction,float limit)
        {
            // Follow the mesh in its own frame while the inspection clip
            // rotates below a parent with non-uniform scale.
            var x=profile.MultiplyPoint3x4(p);
            if(DepthAt(x)<.0002f)return 0;
            var step=profile.MultiplyVector(direction);
            float a=0,b=limit;
            for(int j=0;j<5;j++)
            {
                float d=(a+b)*.5f;
                if(DepthAt(x+d*step)>0)a=d;else b=d;
            }
            return (a+b)*.5f*Progress;
        }
        internal float Pressure(HandSurface frame,Vector3 p,Vector3 direction,float limit)
        {
            float t=Progress;
            var v=p-frame.Center;
            float lean=tilt*t;
            float c=1/Mathf.Sqrt(1+lean*lean),s=lean*c;
            var y=frame.Across*c+frame.Axis*s;
            var z=frame.Axis*c-frame.Across*s;
            var q=new Vector3(Vector3.Dot(v,frame.Right),Vector3.Dot(v,y)+center*t,Vector3.Dot(v,z));
            if(DepthAt(q)<.0002f)return 0;
            var move=new Vector3(Vector3.Dot(direction,frame.Right),Vector3.Dot(direction,y),Vector3.Dot(direction,z));
            float a=0,b=limit;
            for(int j=0;j<5;j++)
            {
                float d=(a+b)*.5f;
                if(DepthAt(q+d*move)>0)a=d;else b=d;
            }
            return (a+b)*.5f*t;
        }
        // A short-lived staging buffer for the weapon being drawn. It
        // contains only immutable mesh-local coordinates. The final slice
        // is calculated at the actual grip, never the passing draw pose.
        internal sealed class DrawGeometry
        {
            internal sealed class Part
            {
                internal Vector3[] Local;
                internal int[] Order;
            }
            private readonly Dictionary<Mesh,Part> parts=new Dictionary<Mesh,Part>();
            private int vertices;
            internal readonly float TimeStarted=Time.unscaledTime;
            internal bool Read(Mesh mesh,out Part part)=>parts.TryGetValue(mesh,out part) &&
                part.Local!=null && part.Order!=null && part.Local.Length==mesh.vertexCount;
            private void Request(MeshRenderer part)
            {
                if(!part.TryGetComponent(out MeshFilter filter))return;
                var mesh=filter.sharedMesh;
                if(!mesh || parts.ContainsKey(mesh) || mesh.vertexCount+vertices>92000 || parts.Count>=14 ||
                    !Format(mesh,out int stream,out int stride,out int offset,out int size))return;
                var target=new Part();
                parts.Add(mesh,target);vertices+=mesh.vertexCount;
                var request=new Sample(null,Matrix4x4.identity,default,mesh,size,stride,offset,false,target);
                request.Queue(mesh,stream);
            }
            internal void Prepare(List<MeshRenderer> surfaces,Transform left,Transform right)
            {
                if(!Gfl2Bool.SupportsAsyncGPUReadback() || !left || !right)return;
                // Prefer the broad supporting surfaces around the real
                // destination markers. Do not queue sights and distant stock.
                for(int pass=0;pass<2;pass++)
                foreach(var r in surfaces)
                {
                    if(!r || !r.enabled || !r.gameObject.activeInHierarchy)continue;
                    var b=r.bounds;
                    if(b.extents.sqrMagnitude<(pass==0?.0018f:.00022f))continue;
                    float d=Mathf.Min(b.SqrDistance(left.position),b.SqrDistance(right.position));
                    if(d>(pass==0?.009f:.018f))continue;
                    Request(r);
                }
            }
        }
        private DrawGeometry drawData;
        internal void Begin(MeshRenderer selected,MeshRenderer lower,Matrix4x4 toRig,Vector3 pick,
            bool vertical,bool hollow,List<MeshRenderer> renderers,Vector3 span,Transform pivot,
            bool support=false,bool offsetLoop=false,bool joined=false,DrawGeometry staging=null)
        {
            drawData=staging;
            pending++;
            try{Collect(selected,lower,toRig,pick,vertical,hollow,renderers,span,pivot,support,offsetLoop,joined);}
            finally{drawData=null;if(--pending==0)Finish();}
        }
        private void Collect(MeshRenderer selected,MeshRenderer lower,Matrix4x4 toRig,Vector3 pick,
            bool vertical,bool hollow,List<MeshRenderer> renderers,Vector3 span,Transform pivot,
            bool support,bool offsetLoop,bool joined)
        {
            column=vertical;open=hollow;
            var coordinate=Matrix4x4.identity;
            coordinate.SetRow(0,new Vector4(1,0,0,-pick.x));
            coordinate.SetRow(vertical?2:1,new Vector4(0,0,1,-pick.y));
            coordinate.SetRow(vertical?1:2,new Vector4(0,-1,0,-pick.z));
            fromAnchor=coordinate*toRig*pivot.localToWorldMatrix;
            if(!Gfl2Bool.SupportsAsyncGPUReadback())return;
            if(vertical || offsetLoop){travelStep=.0025f;travelColumns=99;travelOrigin=49;}
            if(!hollow || offsetLoop)travel=new byte[TravelRows*travelColumns];
            if(offsetLoop)
            {
                loopCuts=new Vector4[travelColumns];
                for(int j=0;j<travelColumns;j++)loopCuts[j]=new Vector4(1,-1,1,-1);
            }
            if(selected)Open(selected,toRig,pick);
            if(lower && lower!=selected)Open(lower,toRig,pick);
            if(support || joined)
            {
                // A support grip is mounted below another surface. A rail
                // or magazine can meet the fingers without owning the hand.
                // Include their triangles in travel only, never in the
                // three sections that define the handle's position.
                int count=0;
                foreach(var r in renderers)
                {
                    if(!r || r==selected || !r.enabled || !r.gameObject.activeInHierarchy)continue;
                    var b=r.localBounds;var m=toRig*r.transform.localToWorldMatrix;
                    var c=m.MultiplyPoint3x4(b.center);var e=b.extents;
                    float Ext(int n)=>Mathf.Abs(m[n,0])*e.x+Mathf.Abs(m[n,1])*e.y+Mathf.Abs(m[n,2])*e.z;
                    if(Mathf.Abs(c.x-pick.x)>.020f || Mathf.Abs(c.y+pick.z)>Ext(1)+(joined?.028f:.045f) ||
                       Mathf.Abs(c.z-pick.y)>Ext(2)+.069f || Ext(0)<.007f || Ext(1)<.014f)continue;
                    Open(r,toRig,pick,true);
                    if(++count>=6)break;
                }
                return;
            }
            if(vertical && !hollow && selected)
            {
                // Include the actual receiver and moving trigger when the
                // primary grip is a separate mesh. A magazine is detachable.
                int seen=0;
                foreach(var r in renderers)
                {
                    if(!r || r==selected || r==lower || !r.enabled || !r.gameObject.activeInHierarchy)continue;
                    string name=r.name;
                    if(!name.StartsWith("weapon_",StringComparison.OrdinalIgnoreCase) &&
                       name.IndexOf("trigger",StringComparison.OrdinalIgnoreCase)<0 &&
                       name.IndexOf("lower_receiver",StringComparison.OrdinalIgnoreCase)<0)continue;
                    var bounds=r.localBounds;
                    var matrix=toRig*r.transform.localToWorldMatrix;
                    var pos=matrix.MultiplyPoint3x4(bounds.center);
                    var e=bounds.extents;
                    float along=Mathf.Abs(matrix.m10)*e.x+Mathf.Abs(matrix.m11)*e.y+Mathf.Abs(matrix.m12)*e.z;
                    float rise=Mathf.Abs(matrix.m20)*e.x+Mathf.Abs(matrix.m21)*e.y+Mathf.Abs(matrix.m22)*e.z;
                    if(Mathf.Abs(pos.x-pick.x)>.042f || Mathf.Abs(pos.y+pick.z+.041f)>along+.058f ||
                       Mathf.Abs(pos.z-pick.y-.023f)>rise+.052f)continue;
                    if(guard==null)guard=new byte[TravelRows*travelColumns];
                    Open(r,toRig,pick,true,true);
                    if(++seen>=4)break;
                }
            }
            if(vertical || hollow)return;
            // Small additional layers on the sides and lower face can lie
            // between the palm and the selected main surface. Only sample
            // those in the immediate contact area, not the whole hierarchy.
            int available=5;
            foreach(var renderer in renderers)
            {
                if(!renderer || renderer==selected || renderer==lower || !renderer.enabled ||
                   !renderer.gameObject.activeInHierarchy)continue;
                var b=renderer.localBounds;
                var m=toRig*renderer.transform.localToWorldMatrix;
                var v=m.MultiplyPoint3x4(b.center);var e=b.extents;
                var d=new Vector3(v.x-pick.x,v.z-pick.y,-v.y-pick.z);
                if(Mathf.Abs(d.x)>.046f || d.y<-.062f || d.y>.048f || Mathf.Abs(d.z)>.36f)continue;
                float extentX=Mathf.Abs(m.m00)*e.x+Mathf.Abs(m.m01)*e.y+Mathf.Abs(m.m02)*e.z;
                float extentZ=Mathf.Abs(m.m10)*e.x+Mathf.Abs(m.m11)*e.y+Mathf.Abs(m.m12)*e.z;
                float extentY=Mathf.Abs(m.m20)*e.x+Mathf.Abs(m.m21)*e.y+Mathf.Abs(m.m22)*e.z;
                // A wide rear shell can end inside the hand even when its
                // own centre falls well beyond this particular contact.
                if(d.z<-.04f && d.z+extentZ>=-.043f && d.z+extentZ<.015f &&
                   Mathf.Abs(d.x)<.010f && extentX>.015f && extentX<.041f &&
                   extentY>.020f && extentY<.084f && extentZ>.046f &&
                   Mathf.Abs(d.y)<extentY+.016f)
                {
                    Open(renderer,toRig,pick);
                    if(--available==0)break;
                    continue;
                }
                if(Mathf.Abs(d.z)>.084f)continue;
                if(extentX>.033f || extentY>.026f || extentZ>.095f || extentZ<.006f ||
                   Mathf.Abs(d.z)>extentZ+.019f || Mathf.Abs(d.x)>extentX+span.x+.009f ||
                   Mathf.Abs(d.y)>extentY+span.y+.011f)continue;
                bool underneath=d.y-extentY < -.90f*span.y && d.y<0;
                bool side=Mathf.Abs(d.x)>.009f && Mathf.Abs(d.x)+extentX>span.x;
                bool upper=d.y>0 && d.y-extentY<span.y*.76f && d.y+extentY>span.y &&
                           Mathf.Abs(d.x)<.009f && extentX>.012f && extentZ>.031f;
                if(!underneath && !side && !upper)
                {
                    // Split shells can be wider at the thumb than the central
                    // rail. Include their walls without moving the load surface.
                    if(Mathf.Abs(d.x)>.006f || extentX<=span.x || extentY<.01f ||
                       extentZ-Mathf.Abs(d.z)<.021f)continue;
                    Open(renderer,toRig,pick,true);
                    if(--available==0)break;
                    continue;
                }
                Open(renderer,toRig,pick);
                if(--available==0)break;
            }
        }
        private static bool Format(Mesh mesh,out int channel,out int stride,out int offset,out int size)
        {
            channel=stride=offset=size=0;
            if(!mesh || !mesh.HasVertexAttribute(VertexAttribute.Position) ||
               mesh.vertexCount<12 || mesh.vertexCount>75000 || mesh.subMeshCount>48)return false;
            var format=mesh.GetVertexAttributeFormat(VertexAttribute.Position);
            if(format!=VertexAttributeFormat.Float32 && format!=VertexAttributeFormat.Float16)return false;
            if(mesh.GetVertexAttributeDimension(VertexAttribute.Position)<3)return false;
            offset=mesh.GetVertexAttributeOffset(VertexAttribute.Position);
            channel=mesh.GetVertexAttributeStream(VertexAttribute.Position);
            size=format==VertexAttributeFormat.Float16?2:4;
            stride=mesh.GetVertexBufferStride(channel);
            return offset>=0 && offset%size==0 && stride%size==0 && stride>=offset+3*size && stride<=128;
        }
        private void Open(MeshRenderer part,Matrix4x4 toRig,Vector3 pick,bool travelOnly=false,bool upper=false)
        {
            if(!part.TryGetComponent(out MeshFilter filter))return;
            var mesh=filter.sharedMesh;
            if(!Format(mesh,out int channel,out int stride,out int offset,out int size))return;
            var job=new Sample(this,toRig*part.transform.localToWorldMatrix,pick,mesh,size,stride,offset,travelOnly){Upper=upper};
            pending++;
            if(drawData!=null && drawData.Read(mesh,out var partData))job.FromDraw(partData);
            else job.Queue(mesh,channel);
        }
        private sealed class Sample
        {
            private readonly NativeHandSection section;
            private readonly Matrix4x4 toRig;
            private readonly Vector3 pick;
            private readonly int count,size,stride,offset;
            private readonly bool longIndices,travelOnly;
            internal bool Upper;
            private readonly SubMeshDescriptor[] parts;
            private int[] indices;
            private Vector3[] points;
            private GraphicsBuffer source,order;
            private bool ended;
            private readonly DrawGeometry.Part stage;
            internal void FromDraw(DrawGeometry.Part data)
            {
                points=new Vector3[count];
                for(int i=0;i<count;i++)Place(i,data.Local[i]);
                indices=data.Order;
                End(true);
            }
            internal Sample(NativeHandSection section,Matrix4x4 toRig,Vector3 pick,Mesh mesh,int size,int stride,int offset,bool travelOnly,DrawGeometry.Part stage=null)
            {
                this.stage=stage;
                this.section=section;this.toRig=toRig;this.pick=pick;this.travelOnly=travelOnly;
                this.size=size;this.stride=stride/size;this.offset=offset/size;
                count=mesh.vertexCount;
                longIndices=mesh.indexFormat==IndexFormat.UInt32;
                parts=new SubMeshDescriptor[mesh.subMeshCount];
                for(int i=0;i<parts.Length;i++)parts[i]=mesh.GetSubMesh(i);
            }
            internal void Queue(Mesh mesh,int stream)
            {
                try
                {
                    source=WardrobeIl2CppCompat.GetMeshVertexBuffer(mesh,stream);
                    order=WardrobeIl2CppCompat.GetMeshIndexBuffer(mesh);
                    if(source==null || order==null || !source.IsValid() || !order.IsValid() || order.count>480000 || source.count<count)
                    {DisposeBuffer(ref source);DisposeBuffer(ref order);End(false);return;}
                    AsyncGPUReadback.Request(source,(Il2CppSystem.Action<AsyncGPUReadbackRequest>)Positions);
                    try{AsyncGPUReadback.Request(order,(Il2CppSystem.Action<AsyncGPUReadbackRequest>)Triangles);}
                    catch{DisposeBuffer(ref order);End(false);}
                }
                catch{DisposeBuffer(ref source);DisposeBuffer(ref order);End(false);}
            }
            private static void DisposeBuffer(ref GraphicsBuffer b)
            {
                try{b?.Dispose();}catch{}
                b=null;
            }
            private void Positions(AsyncGPUReadbackRequest result)
            {
                try
                {
                    if(ended)return;
                    if(Gfl2Bool.ReadbackHasError(result)){End(false);return;}
                    points=new Vector3[count];
                    if(size==4)
                    {
                        if(!Gfl2Bool.TryReadbackFloats(result,out var data)||count*stride>data.Length){End(false);return;}
                        for(int i=0,k=offset;i<count;i++,k+=stride)
                            Place(i,new Vector3(data[k],data[k+1],data[k+2]));
                    }
                    else
                    {
                        if(!Gfl2Bool.TryReadbackUShorts(result,out var data)||count*stride>data.Length){End(false);return;}
                        for(int i=0,k=offset;i<count;i++,k+=stride)
                            Place(i,new Vector3(Mathf.HalfToFloat(data[k]),Mathf.HalfToFloat(data[k+1]),Mathf.HalfToFloat(data[k+2])));
                    }
                    if(indices!=null)End(true);
                }
                catch{End(false);}
                finally{DisposeBuffer(ref source);}
            }
            private void Place(int i,Vector3 point)
            {
                if(stage!=null){points[i]=point;return;}
                var v=toRig.MultiplyPoint3x4(point);
                var d=new Vector3(v.x-pick.x,v.z-pick.y,-v.y-pick.z);
                points[i]=section.column?new Vector3(d.x,d.z,d.y):d;
            }
            private void Triangles(AsyncGPUReadbackRequest result)
            {
                try
                {
                    if(ended)return;
                    if(Gfl2Bool.ReadbackHasError(result)){End(false);return;}
                    if(longIndices)
                    {
                        if(!Gfl2Bool.TryReadbackInts(result,out indices)){End(false);return;}
                    }
                    else
                    {
                        if(!Gfl2Bool.TryReadbackUShorts(result,out var data)){End(false);return;}
                        indices=new int[data.Length];
                        for(int i=0;i<indices.Length;i++)indices[i]=data[i];
                    }
                    if(points!=null)End(true);
                }
                catch{End(false);}
                finally{DisposeBuffer(ref order);}
            }
            private void End(bool use)
            {
                if(ended)return;
                ended=true;
                if(stage!=null)
                {
                    if(use){stage.Local=points;stage.Order=indices;}
                    points=null;indices=null;
                    return;
                }
                try
                {
                    if(use)foreach(var part in parts)
                    {
                        if(part.topology!=MeshTopology.Triangles || part.indexStart<0 || part.indexCount<3 ||
                           part.indexStart+part.indexCount>indices.Length)continue;
                        for(int j=part.indexStart;j+2<part.indexStart+part.indexCount;j+=3)
                        {
                            int ia=indices[j]+part.baseVertex,ib=indices[j+1]+part.baseVertex,ic=indices[j+2]+part.baseVertex;
                            if((uint)ia>=count || (uint)ib>=count || (uint)ic>=count)continue;
                            var a=points[ia];var b=points[ib];var c=points[ic];
                            if(section.travel!=null)section.AddTravel(a,b,c,Upper);
                            if(travelOnly)continue;
                            if(a.z>.032f && b.z>.032f && c.z>.032f || a.z<-.032f && b.z<-.032f && c.z<-.032f)continue;
                            for(int k=0;k<3;k++)section.Slice(a,b,c,k);
                        }
                    }
                }
                finally
                {
                    indices=null;points=null;
                    if(--section.pending==0)section.Finish();
                }
            }
        }
        private void Slice(Vector3 a,Vector3 b,Vector3 c,int part)
        {
            float z=(part-1)*.031f;
            bool u=a.z>z,v=b.z>z,w=c.z>z;
            if(u==v && v==w)return;
            if(u==v){var t=c;c=a;a=t;}
            else if(u==w){var t=b;b=a;a=t;}
            var x=a+(b-a)*((z-a.z)/(b.z-a.z));
            var y=a+(c-a)*((z-a.z)/(c.z-a.z));
            if(x.y>y.y){var t=x;x=y;y=t;}
            int first=Mathf.Max(-Middle,Mathf.CeilToInt(x.y*1000));
            int last=Mathf.Min(Middle,Mathf.FloorToInt(y.y*1000));
            if(first>last)return;
            float slope=(y.x-x.x)/Mathf.Max(.000001f,y.y-x.y);
            for(int j=first;j<=last;j++)
            {
                float depth=Mathf.Abs(x.x+(j*.001f-x.y)*slope);
                int index=part*Rows+j+Middle;
                if(depth<=.040f && depth>outline[index])outline[index]=depth;
            }
        }
        private void Finish()
        {
            // Even an incomplete or highly irregular set of cuts can
            // constrain a finger. Only refit the axes for a coherent set.
            int samples=0;
            foreach(var v in outline)if(v>.003f)samples++;
            if(samples<=12)return;
            if(loopCuts!=null)FitLoop();
            finished=Time.unscaledTime;ready=true;
            if(open)return;
            float lo=0,hi=0,across=0;
            int valid=0;
            float first=0,last=0,largest=0,smallest=float.MaxValue;
            for(int k=0;k<3;k++)
            {
                int s=k*Rows;
                int a=Middle,b=Middle;
                float peak=0;
                for(int j=Middle;j>0 && a-j<5;j--)
                    if(outline[s+j]>.004f)a=j;
                for(int j=Middle;j<Rows && j-b<5;j++)
                    if(outline[s+j]>.004f)b=j;
                for(int j=a;j<=b;j++)peak=Mathf.Max(peak,outline[s+j]);
                if(b-a<17 || peak<.008f || peak>.036f || a==0 || b==Rows-1)continue;
                float span=b-a;
                if(k==0)first=(a+b)*.5f-Middle;
                if(k==2)last=(a+b)*.5f-Middle;
                largest=Mathf.Max(largest,span);smallest=Mathf.Min(smallest,span);
                lo+=a-Middle;hi+=b-Middle;across+=peak;valid++;
            }
            if(valid<2)return;
            if(column)
            {
                if(valid<3 || largest>smallest*1.7f)return;
                tilt=Mathf.Clamp((last-first)/62,-.40f,.40f);
            }
            width=across/valid;
            height=Mathf.Clamp((hi-lo)*.0005f/valid,.011f,.043f);
            center=Mathf.Clamp((hi+lo)*.0005f/valid,-.016f,.016f);
            fitted=true;
        }
        internal HandSurface Fit(HandSurface surface)
        {
            if(!fitted)return surface;
            float blend=Progress;
            surface.Center+=surface.Across*(center*blend);
            if(column)
            {
                surface.Axis=(surface.Axis+surface.Across*(tilt*blend)).normalized;
                surface.Across=Vector3.Cross(surface.Right,surface.Axis).normalized;
            }
            surface.Vertical=Mathf.Lerp(surface.Vertical,
                Mathf.Clamp(height,surface.Vertical*.54f,surface.Vertical*1.26f),blend);
            surface.Horizontal=Mathf.Lerp(surface.Horizontal,
                Mathf.Clamp(width,surface.Horizontal*.72f,surface.Horizontal*1.19f),blend);
            return surface;
        }
    }
}
