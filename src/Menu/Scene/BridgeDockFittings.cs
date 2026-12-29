using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Gfl2.MainMenu
{
    internal sealed partial class BridgeSceneStage
    {
        // A single immutable mesh. All anchors are on the installed cabin,
        // in metres relative to StageRoot. The first axis is along the tube.
        private void BuildDockFittings()
        {
            if (!_shaders.TryGetValue("ElmoLounge/BridgeFittings",out var sh) || sh==null || !sh.isSupported)
                return;
            var pos=new List<Vector3>();
            var uv=new List<Vector2>();
            var flags=new List<Vector2>();
            var colors=new List<Color>();
            var indices=new List<int>();
            void Quad(Vector3 origin,Vector3 along,Vector3 across,Color color,float aperture,bool glass)
            {
                int i=pos.Count;
                for(int j=0;j<4;j++){
                    float x=j%2==0?-1:1, y=j<2?-1:1;
                    pos.Add(origin+x*along+y*across);
                    uv.Add(new Vector2(x,y));
                    flags.Add(new Vector2(aperture,glass?1:0));
                    colors.Add(color);
                }
                indices.AddRange(new[]{i,i+2,i+1,i+2,i+3,i+1});
            }
            void Strip(Vector3 center,Vector3 normal,Vector3 axis,float length,float width,Color color,float offset=.007f)
            {
                var along=axis.normalized;
                var across=Vector3.Cross(normal,along).normalized;
                Quad(center+normal*offset,along*(length/.71f*.5f),across*(width*4.6f),color,.5f/4.6f,false);
            }
            Vector3 x=Vector3.right,y=Vector3.up,z=Vector3.forward;
            var white=new Color(.65f,.90f,1f);
            var blue=new Color(.18f,.76f,.92f);
            var amber=new Color(1f,.53f,.16f);
            // Header of the forward instrument wall and the two inner mullions.
            for(int s=-1;s<=1;s+=2){
                Strip(new Vector3(-35.20231f,.503f,s),x,z,1.16f,.056f,white);
                var at=new Vector3(-36.633458f,1.854082f,2.538867f*s);
                var along=new Vector3(.619144f,.784512f,-.034655f*s);
                var face=new Vector3(.777446f,-.618589f,-.113687f*s);
                Strip(at,face,along,1.78f,.048f,.73f*white);
                Strip(new Vector3(-22.509f,-.742f,1.9f*s),x,z,1.56f,.026f,.68f*amber);
            }
            // Vertical warm rib lights on the side, broken at the retaining band.
            foreach(float station in new[]{-23.6625f,-21.10669f,-17.69269f,-14.29370f}){
                var at=new Vector3(station,1.60f,6.24f);
                var slope=new Vector3(0,1,-.43f).normalized;
                Strip(at+slope*.12f,x,slope,.98f,.049f,new Color(.87f,.62f,.36f));
                Strip(at-slope*.51f,x,slope,.15f,.057f,.76f*amber);
            }
            // Deck guide lights and the chart-table edge.
            for(int s=0;s<4;s++)
                Strip(new Vector3(-13.64f+s*.66f,-.99179f,-2.22f),y,x,.48f,.032f,.84f*amber);
            Strip(new Vector3(-11.58605f,-.69f,0),x,z,.80f,.018f,.88f*blue);
            Strip(new Vector3(-4.47075f,1.239f,-1.030f),x,z,.166f,.007f,.72f*blue,.002f);
            // Soft light on the air just inside the glass. These surfaces have
            // a depth test, so closer geometry and personnel break the light.
            foreach(float col in new[]{-3.90f,3.25f}){
                var center=new Vector3(-33.60f,2.08f,col);
                Quad(center,z*2.55f,y*2.47f,new Color(.078f,.138f,.172f),0,true);
                Quad(center-y*.088f,z*2.05f,y*.20f,new Color(.046f,.078f,.08f),0,true);
            }
            Quad(new Vector3(-14.31f,1.02f,5.30f),x*2.65f,y*1.58f,new Color(.065f,.104f,.121f),0,true);
            var mesh=new Mesh{name="Dock cabin luminaires"};
            mesh.SetVertices(Il2CppBridge.ToIl2CppList(pos));mesh.SetUVs(0,Il2CppBridge.ToIl2CppList(uv));
            mesh.SetUVs(1,Il2CppBridge.ToIl2CppList(flags));mesh.SetColors(Il2CppBridge.ToIl2CppList(colors));
            mesh.SetTriangles(indices.ToArray(),0);mesh.RecalculateBounds();
            _meshes.Add(mesh);
            var mat=new Material(sh){name="Dock cabin lighting",renderQueue=3023};
            mat.SetFloat(ConcealLerpId,0);
            _materials.Add(mat);
            _dockFittings=new GameObject("Dock cabin fittings"){layer=BridgeLayer};
            _dockFittings.transform.SetParent(StageRoot.transform,false);
            _dockFittings.AddComponent<MeshFilter>().sharedMesh=mesh;
            var renderer=_dockFittings.AddComponent<MeshRenderer>();
            renderer.shadowCastingMode=ShadowCastingMode.Off;
            renderer.receiveShadows=false;renderer.sharedMaterial=mat;
            _log?.LogInfo("[Bridge] Dock cabin radiance patches: "+pos.Count/4);
        }
    }
}
