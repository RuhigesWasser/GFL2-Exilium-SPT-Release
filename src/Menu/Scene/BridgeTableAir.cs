using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Gfl2.MainMenu
{

// Chart-local light volume and suspended dust, drawn once after the relief.
// Camera-facing dust positions are evaluated in metres so they also read
// correctly on the way in. This renderer never receives UI input.
internal sealed class BridgeTableAir : IDisposable
{
    private const int Count=117, AirSlices=18;
    private const int FirstMote=24+4*(AirSlices+1);
    private readonly GameObject holder;
    private readonly Mesh mesh;
    private readonly Material material;
    private readonly Transform root;
    private readonly Vector3[] vertices=new Vector3[FirstMote+Count*4];
    private readonly Vector3[] normals=new Vector3[FirstMote+Count*4];
    private readonly Color32[] colors=new Color32[FirstMote+Count*4];
    private readonly Vector2[] uv=new Vector2[FirstMote+Count*4];
    private readonly Vector3[] motes=new Vector3[Count];
    private readonly float[] speed=new float[Count],radius=new float[Count],power=new float[Count];
    private static readonly Vector3 Center=new Vector3(-14.375f,.127f,0);
    public BridgeTableAir(Transform stage,Material top,Shader shader){
        root=stage;
        var tris=new List<int>();
        var axes=new[]{Vector3.right,Vector3.up,Vector3.forward};
        var size=new Vector3(1.885f,.34f,1.14f);
        for(int i=0;i<FirstMote/4+Count;i++){
            int k=i*4;
            tris.AddRange(new[]{k,k+1,k+2,k,k+2,k+3});
            int id=i/2,sign=i%2==0?-1:1;
            for(int a=0;a<4;a++){
                bool left=a==0 || a==3;
                uv[k+a]=new Vector2(left?0:1,a<2?0:1);
                if(i>=6)continue;
                var p=axes[id]*sign;
                p+=axes[(id+1)%3]*(left?-1:1);
                p+=axes[(id+2)%3]*(a<2?-1:1);
                vertices[k+a]=Vector3.Scale(p,size);
                normals[k+a]=axes[id]*sign;
                colors[k+a]=new Color32(0,0,0,0);
            }
        }
        // Axes match the emitter used for both shadow samples. Light
        // is scattered between the fixture and the table, not on the wall.
        var led=new Vector3(-14.58f,3.59f,0);
        var aim=new Vector3(-14.35f,-.16f,0);
        Vector3 start=led-Center;
        Vector3 finish=aim-Center;
        var direction=(finish-start).normalized;
        var sideAxis=Vector3.Cross(direction,Vector3.up).normalized;
        var front=Vector3.Cross(sideAxis,direction).normalized;
        float penumbra=2.45f;
        for(int i=0;i<AirSlices;i++){
            float off=2f*(i+.5f)/AirSlices-1f;
            for(int a=0;a<4;a++){
                int k=24+i*4+a;
                float s=uv[k].x*2-1,q=uv[k].y;
                vertices[k]=Vector3.Lerp(start,finish,q)+sideAxis*(s*(.72f+1.06f*q))+
                    front*(off*(.084f+q*penumbra));
                normals[k]=front;
                colors[k]=new Color32((byte)((i+.5f)*255/AirSlices),0,0,50);
            }
        }
        for(int j=0;j<4;j++){
            int k=FirstMote-4+j;
            float halfWidth=.81f;
            vertices[k]=start+Vector3.up*(.009f+.106f*(uv[k].y*2-1))+
                sideAxis*((uv[k].x*2-1)*halfWidth)+Vector3.right*.211f;
            normals[k]=Vector3.right;
            colors[k]=new Color32(0,0,0,112);
        }
        var random=new System.Random(92065);
        float Draw()=> (float)random.NextDouble();
        for(int j=0;j<Count;j++){
            bool near=j<58;
            float h=Draw();
            var pos=near?new Vector3((Draw()-.5f)*3.67f,h*.64f-.151f,(Draw()-.5f)*2.12f):
                Vector3.Lerp(start,finish,.07f+.883f*h)+sideAxis*((.93f+1.15f*h)*(Draw()-.5f))+
                front*((Draw()-.5f)*1.42f*h);
            motes[j]=pos;
            power[j]=Mathf.Lerp(.32f,.88f,Draw())*(near?.76f:1f);
            speed[j]=Mathf.Lerp(.32f,1.08f,Draw());radius[j]=Mathf.Lerp(.010f,.031f,Mathf.Pow(Draw(),2));
        }
        mesh=new Mesh{name="Bridge.ChartScatter"};mesh.MarkDynamic();
        mesh.vertices=vertices;mesh.normals=normals;mesh.colors32=colors;mesh.uv=uv;
        mesh.SetTriangles(tris.ToArray(),0,false);
        mesh.bounds=new Bounds(Vector3.up,new Vector3(14,9,12));
        holder=new GameObject("Chart lighting volume");
        holder.AddComponent<MeshFilter>().sharedMesh=mesh;
        var renderer=holder.AddComponent<MeshRenderer>();
        holder.layer=stage.gameObject.layer;
        holder.transform.SetParent(root,false);holder.transform.localPosition=Center;
        renderer.shadowCastingMode=ShadowCastingMode.Off;renderer.receiveShadows=false;
        renderer.lightProbeUsage=LightProbeUsage.Off;renderer.reflectionProbeUsage=ReflectionProbeUsage.Off;
        material=new Material(top){name="Chart light and dust",shader=shader,renderQueue=3029};
        material.SetVector("_AoeSelectColor",root.TransformPoint(Center));
        renderer.sharedMaterial=material;
    }
    public void SetVisible(bool show) {
        if(holder && holder.activeSelf!=show)holder.SetActive(show);
    }
    public void Tick(Camera camera,Vector4 phase){
        float t=phase.x;
        material.SetVector("_FinalTint",phase);
        var r=root.InverseTransformDirection(camera.transform.right);
        var u=root.InverseTransformDirection(camera.transform.up);
        for(int i=0;i<Count;i++){
            float a=t*speed[i]+i*1.7403f;
            float c=Mathf.Cos(a),s=Mathf.Sin(a);
            Vector3 p=motes[i]+new Vector3(s*.13f,c*.093f,Mathf.Sin(a*.75f)*.09f);
            var col=(Color32)new Color(i<58?.145f:.68f,power[i]*(.52f+.46f*c*c),.1f,1);
            int k=FirstMote+i*4;
            for(int a0=k;a0<k+4;a0++){
                colors[a0]=col;
                vertices[a0]=p+(r*(uv[a0].x*2-1)+u*(uv[a0].y*2-1)*1.27f)*radius[i];
            }
        }
        mesh.vertices=vertices;mesh.colors32=colors;
    }
    public void Dispose(){
        SetVisible(false);
        UnityEngine.Object.Destroy(holder);UnityEngine.Object.Destroy(mesh);UnityEngine.Object.Destroy(material);
    }
}

internal sealed partial class BridgeSceneStage
{
    private BridgeTableAir _tableAir;

    private void AttachChartLight()
    {
        if(!_dockVistaActive || !_region || !StageRoot ||
           !_shaders.TryGetValue("ElmoLounge/BridgeChartAir",out var air) || !air || !air.isSupported)
            return;
        _tableAir=new BridgeTableAir(StageRoot.transform,_region,air);
        TickChartLight();
        _log?.LogInfo("[Bridge] C06 A overhead and 64-sample deck shadows active.");
    }

    private void TickChartLight()
    {
        if(_tableAir==null)return;
        bool active=DockLightingEnabled && _region && StageCamera && HoloFlightProgress<.90f;
        _tableAir.SetVisible(active);
        if(active)_tableAir.Tick(StageCamera,_region.GetVector(FinalTintId));
    }
}
}
