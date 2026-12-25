using System.Collections.Generic;
using UnityEngine;

namespace Gfl2.MainMenu
{
    // Each entry is a physical surface in camera space. Its corners have
    // individual depths, including between rows during the hand-off.
    internal sealed class BridgeReceiver
    {
        internal readonly Vector3[] Corners=new Vector3[4];
        internal float Focus,Touch;
        internal Vector3 Spot;
    }

    internal sealed partial class BridgeSceneStage
    {
        // The optical shader samples RGBA before fixed-function blending. The
        // lookup stores hue along U and opacity along V, with no premultiplication.
        private sealed class ProjectionMesh
        {
            readonly List<Vector3> verts = new List<Vector3>(2048);
            readonly List<Vector2> uv = new List<Vector2>(2048);
            readonly List<int> indices = new List<int>(3072);
            readonly Mesh mesh;
            readonly MeshRenderer renderer;
            float pixel, gain;
            Vector2 mid;

            internal ProjectionMesh(BridgeSceneStage stage, string name, Texture2D ramp, bool additive)
            {
                mesh = new Mesh { name = "Bridge." + name };
                mesh.MarkDynamic();
                stage._meshes.Add(mesh);
                var mat=stage.AntMaterial(name,ramp,Vector3.one,1,additive,additive?3042:3041);
                var node=AntMeshNode("Dinergate."+name,stage.StageCamera.transform,mesh,mat);
                renderer=node.GetComponent<MeshRenderer>();
                renderer.enabled=false;
            }
            internal void Hide(){if(renderer!=null)renderer.enabled=false;}
            internal void Begin(Vector2 size,float tan,float amount)
            {
                verts.Clear();uv.Clear();indices.Clear();
                pixel=2*tan/size.y; mid=size*.5f; gain=amount;
            }
            internal void End()
            {
                mesh.Clear(false);
                mesh.SetVertices(Il2CppBridge.ToIl2CppList(verts));mesh.SetUVs(0,Il2CppBridge.ToIl2CppList(uv));
                mesh.SetTriangles(indices.ToArray(),0,true);
                renderer.enabled=verts.Count!=0;
            }
            // Geometry lives under the perspective camera. Multiplying the
            // projected offset by its depth keeps both endpoints registered.
            void V(Vector2 p,float z,float tint,float alpha)
            {
                Vector2 r=(p-mid)*(pixel*z);
                Add(new Vector3(r.x,r.y,z),tint,alpha);
            }
            void Add(Vector3 p,float tint,float alpha)
            {
                verts.Add(p);
                uv.Add(new Vector2(tint,(.5f+63f*Mathf.Clamp01(alpha*gain))/64f));
            }
            internal Vector3 Lift(Vector2 p,float z)
            {
                var r=(p-mid)*(pixel*z);
                return new Vector3(r.x,r.y,z);
            }
            internal Vector2 Project(Vector3 p)=>mid+new Vector2(p.x,p.y)/(pixel*p.z);
            internal void Face(Vector3 a,Vector3 b,Vector3 c,Vector3 d,float t0,float t1,float f0,float f1,float start,float end)
            {
                int j=verts.Count;
                Add(a,t0,f0*start);Add(b,t0,f1*start);Add(c,t1,f0*end);Add(d,t1,f1*end);
                indices.Add(j);indices.Add(j+2);indices.Add(j+1);
                indices.Add(j+1);indices.Add(j+2);indices.Add(j+3);
            }
            // A broad, softly attenuated floor of light reaches the full aperture.
            internal void Slice(Vector3 origin,Vector3[] end,float t,float hue,float energy,int steps=12)
            {
                for(int j=0;j<=steps;j++){
                    float v=(float)j/steps;
                    Vector3 left=Vector3.Lerp(end[0],end[3],v),right=Vector3.Lerp(end[1],end[2],v);
                    float y=4f*v*(1f-v);
                    for(int k=0;k<=steps;k++){
                        float u=(float)k/steps;
                        float x=4f*u*(1f-u);
                        int i=verts.Count;
                        float falloff=Mathf.Min(1,x*3.16f)*Mathf.Min(1,y*3.16f);
                        Add(Vector3.Lerp(origin,Vector3.Lerp(left,right,u),t),hue,energy*falloff*(1.04f-.12f*x*y));
                        if(k==0||j==0)continue;
                        int a=i-steps-2;
                        indices.Add(a);indices.Add(i-1);indices.Add(i);
                        indices.Add(a);indices.Add(i);indices.Add(a+1);
                    }
                }
            }
            internal void Stroke(Vector3 a,Vector3 b,float w0,float w1,float t0,float t1,float a0,float a1)
                =>Ray(Project(a),Project(b),a.z,b.z,w0,w1,t0,t1,a0,a1);

            internal void Quad(Vector2 a,Vector2 b,Vector2 c,Vector2 d,float z0,float z1,
                float t0,float t1,float aa,float ab,float ac,float ad)
            {
                int j=verts.Count;
                V(a,z0,t0,aa); V(b,z0,t0,ab); V(c,z1,t1,ac); V(d,z1,t1,ad);
                indices.Add(j);indices.Add(j+2);indices.Add(j+1);
                indices.Add(j+1);indices.Add(j+2);indices.Add(j+3);
            }
            internal void Ray(Vector2 a,Vector2 b,float z0,float z1,float w0,float w1,
                              float t0,float t1,float f0,float f1)
            {
                Vector2 diff=b-a;
                if(diff.sqrMagnitude<.001f)return;
                Vector2 n=new Vector2(-diff.y,diff.x).normalized;
                var l=n*w0;var r=n*w1;
                Quad(a-l,a,b-r,b,z0,z1,t0,t1,0,f0,0,f1);
                Quad(a,a+l,b,b+r,z0,z1,t0,t1,f0,0,f1,0);
            }
            internal void Glow(Vector2 center,float z,float radius,float tone,float energy)
            {
                Vector2 a=Vector2.right*radius;
                for(int j=1;j<=20;j++){
                    float angle=j*Mathf.PI*.1f;
                    var b=new Vector2(Mathf.Cos(angle),Mathf.Sin(angle))*radius;
                    Quad(center,center,center+a,center+b,z,z,tone,tone,energy,energy,0,0);
                    a=b;
                }
            }
        }

        // Four surfaces direct the cones to the outer limits of the paper.
        // The last strip and the outside samples always emit zero. There are
        // no persistent edge strokes, corner lamps or illuminated diagonals.
        private static void LightSheet(ProjectionMesh light,Vector3 source,Vector3[] rim,float t)
        {
            const int strips=22;
            for(int face=0;face<4;face++){
                Vector3 a=rim[face],b=rim[(face+1)&3];
                float density=face==1?.052f:face==3?.082f:.126f;
                float sweep=.5f+.47f*Mathf.Sin(t*.96f+face*2.75f);
                var near=source;
                var mid=Vector3.Lerp(source,a,.64f);
                var far=a;
                float last=0;
                for(int i=1;i<=strips;i++){
                    float k=i/(float)strips;
                    Vector3 hit=Vector3.Lerp(a,b,k);
                    float fade=Mathf.SmoothStep(0,1,Mathf.Min(k,1-k)*5.8f);
                    float peak=Mathf.Clamp01(1f-Mathf.Abs(sweep-k)*6f);
                    float e=fade*density*(.71f+.54f*peak+.19f*Mathf.Cos(k*47+t*1.63f));
                    Vector3 front=Vector3.Lerp(source,hit,.025f);
                    Vector3 shoulder=Vector3.Lerp(source,hit,.64f);
                    light.Face(near,front,mid,shoulder,.65f,.54f,last,e,.84f,.83f);
                    light.Face(mid,shoulder,far,hit,.54f,.48f,last,e,.83f,0);
                    near=front;mid=shoulder;far=hit;last=e;
                }
            }
        }

        // Soft changes in transmitted intensity between the rotating vanes.
        // They open towards the receiver, then disappear into its surface.
        // All vanes sample the interior of the cone, never its perimeter.
        private static void DrawFlutes(ProjectionMesh light,Vector3 source,Vector3[] rim,float clock)
        {
            for(int i=0;i<7;i++){
                float wave=.5f+.5f*Mathf.Cos(clock*1.47f+2.37f*i);
                float theta=clock*.54f+i*1.91f;
                int side=i<4?0:i<6?2:1;
                float u=i<4?.13f+.232f*i:i<6?.29f+.40f*(i-4):.46f;
                u+=.045f*Mathf.Sin(theta);
                Vector3 end=Vector3.Lerp(rim[side],rim[(side+1)&3],u);
                Vector3 start=Vector3.Lerp(source,end,.064f);
                Vector3 crest=Vector3.Lerp(source,end,.28f+.19f*wave);
                Vector3 tip=Vector3.Lerp(source,end,.98f);
                float d=Vector2.Distance(light.Project(source),light.Project(end));
                float width=Mathf.Clamp(d*.063f,16,39);
                float gain=(.049f+.09f*wave)*(side==2?.8f:1);
                light.Stroke(start,crest,2.3f,width*.56f,.73f,.65f,0,gain);
                light.Stroke(crest,tip,width*.56f,width,.65f,.55f,gain,0);
            }
        }

        // Short, moving signal traces. The source is the moving lens, and
        // every target sits inside the existing receiver polygon. Perspective
        // depth at each endpoint prevents an opaque overlay across the body.
        private static void DrawAperture(ProjectionMesh light,Vector3 source,Vector3 centre,
            Vector3[] corners,float clock,float focus)
        {
            var axis=(centre-source).normalized;
            if(axis.sqrMagnitude<.5f)return;
            var right=Vector3.Cross(Vector3.up,axis).normalized;
            var up=Vector3.Cross(axis,right);
            Vector3 Radial(float angle)=>right*Mathf.Cos(angle)+up*Mathf.Sin(angle);
            var opening=source+axis*.012f;
            // Two unequal reflected crescents skim the rotating aperture.
            for(int j=0;j<2;j++){
                float a=clock*1.57f+j*Mathf.PI;
                float len=(j==0?1.38f:.70f)+.18f*Mathf.Sin(clock*2.4f);
                float r=.0152f+.0012f*Mathf.Sin(clock*2.1f+j);
                var start=opening+Radial(a)*r;
                for(int k=1;k<=13;k++){
                    float f=k/13f;
                    var stop=opening+Radial(a+len*f)*r;
                    float e=Mathf.Sin(Mathf.PI*f);
                    light.Stroke(start,stop,.98f,1.16f,.78f,.97f,.34f+.27f*e,.31f+.29f*e);
                    start=stop;
                }
            }

            // Two slow spokes stay optically connected to the aperture even
            // when all the travelling streaks are inside the letters.
            for(int i=0;i<2;i++){
                float spin=clock*1.72f+Mathf.PI*i;
                Vector3 origin=opening+Radial(spin)*.0124f;
                float stretch=.5f+.5f*Mathf.Cos(spin*1.26f+i*.69f);
                float bright=.42f+.42f*stretch;
                float u=.18f+.12f*Mathf.Sin(spin);
                float v=.54f+.24f*Mathf.Cos(spin);
                Vector3 dest=Vector3.Lerp(Vector3.Lerp(corners[0],corners[1],u),
                    Vector3.Lerp(corners[3],corners[2],u),v);
                float d=Vector2.Distance(light.Project(origin),light.Project(dest));
                if(d<22f)continue;
                var end=Vector3.Lerp(origin,dest,Mathf.Min(.81f,(47+38*stretch)/d));
                light.Stroke(origin,end,2.6f,.7f,.98f,.78f,.32f*bright,0);
                light.Stroke(origin,end,1.34f,.72f,1,.97f,bright,.06f*bright);
            }
            for(int i=0;i<7;i++){
                float phase=Mathf.Repeat(clock*(.675f+.042f*i)+i*.372f,1f);
                float angle=clock*1.09f+2.39996f*i;
                int side=i&3;
                float u=.5f+.482f*Mathf.Cos(angle);
                Vector3 cross=Vector3.Lerp(corners[side],corners[(side+1)&3],u);
                Vector3 port=opening+.0095f*Radial(angle);
                var start=light.Project(port);
                var end=light.Project(cross);
                var step=end-start;
                float extent=step.magnitude;
                if(extent<18f)continue;
                // Uniform screen speed on a receding ray with perspective-correct Z.
                float sweep=extent;
                float fade=Mathf.Sin(Mathf.PI*phase)*.85f;
                float front=Mathf.Lerp(5f,sweep,phase);
                float tail=Mathf.Max(1f,front-(24f+fade*(49f+i*8f+18f*focus)));
                Vector3 Along(float offset){
                    float k=offset/extent;
                    return light.Lift(start+step*k,1f/Mathf.Lerp(1f/port.z,1f/cross.z,k));
                }
                float opacity=fade*(.92f+.08f*focus);
                if(i%2==0)opacity*=.78f;
                Vector3 a=Along(tail), b=Along(front-2), c=Along(front);
                light.Stroke(a,b,1.8f,4.2f,.46f,.86f,0,.226f*opacity);
                light.Stroke(a,b,.78f,1.64f,.86f,.999f,.15f*opacity,opacity);
                light.Stroke(b,c,1.64f,.87f,.999f,.98f,opacity,.04f);
                light.Glow(light.Project(b),b.z,4.3f,.89f,.26f*opacity);
            }
        }

        private ProjectionMesh _projectionFilm,_projectionRays;
        private Vector2 _projectionAxis;
        private float _projectionPower;
        private bool _lightUnavailable;
        private readonly Vector3[] _beamCorners=new Vector3[4];

        private bool CreateMenuBeam()
        {
            if(_lightUnavailable)return false;
            if(_projectionRays!=null)return true;
            if(!_shaders.ContainsKey("ElmoLounge/BridgeAntLight") ||
               !_shaders.ContainsKey("ElmoLounge/BridgeAntLens"))return false;
            try
            {
                var tex=new Texture2D(64,64,TextureFormat.RGBA32,false,true){
                    name="Bridge.EmitterSpectrum",wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Bilinear};
                var pixels=new Color32[64*64];
                for(int x=0;x<64;x++){
                    float t=x/63f;
                    Color hue=t<.55f?Color.Lerp(new Color(.032f,.32f,.86f),new Color(.025f,.89f,1f),t/.55f):
                        Color.Lerp(new Color(.025f,.89f,1f),new Color(.82f,1f,1f),(t-.55f)/.45f);
                    for(int y=0;y<64;y++){hue.a=y/63f;pixels[y*64+x]=hue;}
                }
                tex.SetPixels32(pixels);tex.Apply(false,true);_textures[tex.name]=tex;
                _projectionFilm=new ProjectionMesh(this,"Projector.Film",tex,false);
                _projectionRays=new ProjectionMesh(this,"Projector.Light",tex,true);
                _log?.LogInfo("[Bridge] Dinergate light connected to four menu receivers.");
                return true;
            }
            catch(System.Exception ex){
                _lightUnavailable=true;
                _log?.LogWarning("[Bridge] Projector unavailable. Keeping menu input active. "+ex.Message);
                return false;
            }
        }

        internal void StopMenuBeam()
        {
            _projectionFilm?.Hide(); _projectionRays?.Hide();
            _projectionPower=0;
        }

        internal bool DrawMenuBeam(BridgeReceiver[] plates,float power,float clock)
        {
            if(StageCamera==null || _antEye==null || !_antEye.gameObject.activeInHierarchy ||
               !StageCamera.isActiveAndEnabled || power<=.001f || HoloFlightProgress>=.22f || !CreateMenuBeam())
            { StopMenuBeam();return false; }
            float tan=Mathf.Tan(StageCamera.fieldOfView*Mathf.Deg2Rad*.5f);
            Vector2 size=new Vector2(1080*StageCamera.aspect,1080);
            var film=_projectionFilm;
            var light=_projectionRays;
            film.Begin(size,tan,power);
            light.Begin(size,tan,power);

            // Aim through the effective centre of the array. The emitter and
            // the light both use the scene positions from the same LateUpdate.
            Vector3 centre=Vector3.Lerp(plates[1].Spot,plates[2].Spot,.758f);
            _beamFocus=centre;
            _restReceiver=Vector2.Scale(light.Project(centre),new Vector2(1/size.x,1/size.y));
            if(_optic!=null)AimCompanion(StageCamera.transform.TransformPoint(centre));
            var corners=_beamCorners;
            corners[0]=plates[0].Corners[0];
            corners[1]=plates[0].Corners[1];
            corners[2]=plates[6].Corners[2];
            corners[3]=plates[4].Corners[3];
            Vector3 vp=StageCamera.WorldToViewportPoint(_antEye.position);
            if(vp.z<=StageCamera.nearClipPlane+.08f||vp.x<=0||vp.x>=1||vp.y<=0||vp.y>=1)
            { StopMenuBeam();return false; }
            Vector2 eye=Vector2.Scale(vp,size);
            float src=vp.z-.004f;
            Vector3 source=_optic==null?light.Lift(eye,src):
                StageCamera.transform.InverseTransformPoint(_antEye.position+.004f*_antEye.forward);
            float radius=Mathf.Clamp(.02222f*540/(vp.z*tan),9,66);
            _projectionAxis=(light.Project(centre)-eye).normalized;
            _projectionPower=power;
            if(_optic!=null)UpdateOpticScatter();

            float focus=0;
            for(int i=0;i<plates.Length;i++)focus=Mathf.Max(focus,plates[i].Focus);
            LightSheet(light,source,corners,clock);
            DrawFlutes(light,source,corners,clock);
            for(int j=1;j<=11;j++){
                float t=j/11f;
                float pulse=1f+.085f*Mathf.Sin(3.4f*clock-6.2f*t);
                // More light at the receiving end; the lens already has a bloom pass.
                float opacity=Mathf.Lerp(.008f,.017f,t)*pulse;
                light.Slice(source,corners,t,Mathf.Lerp(.69f,.36f,t),opacity);
                if(j%3==0)film.Slice(source,corners,t,.32f,opacity*.81f);
            }
            for(int i=0;i<plates.Length;i++){
                var p=plates[i];
                // Feather the light over each actual receiver without tracing
                // an enclosing wire. Inclination and offsets can differ by row.
                for(int j=1;j<=5;j++){
                    float distance=.5f+.1f*j;
                    light.Slice(source,p.Corners,distance,.51f,.023f*(.6f+distance+.68f*p.Focus),6);
                }
                var receiver=p.Spot;
                if(p.Focus>.01f)light.Glow(light.Project(receiver),receiver.z,28+58*p.Focus,.46f,.24f*p.Focus);
                if(p.Focus>.01f || p.Touch>.01f){
                    // A soft secondary focus inside the same volume. The
                    // boundary stays registered to all four outer corners.
                    for(int j=1;j<=11;j++){
                        float f=j/11f;
                        var pt=Vector3.Lerp(source,receiver,f);
                        float a=(.038f*p.Focus+.052f*p.Touch)*Mathf.Sin(f*2.2f);
                        light.Glow(light.Project(pt),pt.z,14+62*f,.58f,a);
                    }
                }
            }
            for(int i=0;i<35;i++){
                float s=Mathf.Repeat(i*.381966f,1),v=Mathf.Repeat(i*.75488f,1);
                float t=Mathf.Repeat(clock*(.18f+.073f*(i%4))+i*.7082039f,1);
                Vector3 end=Vector3.Lerp(Vector3.Lerp(corners[0],corners[1],s),
                                         Vector3.Lerp(corners[3],corners[2],s),v);
                float f=Mathf.Sin(t*Mathf.PI);
                light.Stroke(Vector3.Lerp(source,end,t-.004f-.003f*(i%5)),Vector3.Lerp(source,end,t),
                             .86f,1.16f,.26f,.74f,0,.47f*f);
            }
            DrawAperture(light,source,centre,corners,clock,focus);
            light.Glow(eye,src,2.6f*radius,.46f,.12f);
            light.Glow(eye,src,.56f*radius,.86f,.36f);
            light.Glow(eye+_projectionAxis*radius*.57f,src-.02f,1.68f*radius,.55f,.17f);
            film.End();light.End();
            return true;
        }
    }
}
