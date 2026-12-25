using System.Collections.Generic;
using UnityEngine;

namespace Gfl2.Destroyer
{
    // Detached cosmetic detail for rigid skins only. No sight geometry.
    internal sealed class SignatureRelief
    {
        private const int Ink=0, Shell=1, Edge=2, Trim=3, Jewel=4, Ice=5, Blush=6, Dark=7, Pearl=8, Hot=9;
        private readonly List<Vector3> points=new List<Vector3>();
        private readonly List<Vector3> normals=new List<Vector3>();
        private readonly List<Vector2> uv=new List<Vector2>();
        private readonly List<Vector4> tangents=new List<Vector4>();
        private readonly List<int> tris=new List<int>();
        private readonly int style;
        internal SignatureRelief(int theme){style=theme;}

        private void Face(Vector3 a,Vector3 b,Vector3 c,int id)
        {
            var n=Vector3.Cross(b-a,c-a);
            if(n.sqrMagnitude<1e-16f)return;
            n.Normalize();
            var tangent=Vector3.Cross(n,Mathf.Abs(n.y)<.95f ? Vector3.up:Vector3.right).normalized;
            var u=new Vector2((id+.5f)/16f,.5f);
            int offset=points.Count;
            points.Add(a);points.Add(b);points.Add(c);
            for(int j=0;j<3;++j)
            {
                normals.Add(n);uv.Add(u);tris.Add(offset+j);
                tangents.Add(new Vector4(tangent.x,tangent.y,tangent.z,1));
            }
        }
        private void Quad(Vector3 a,Vector3 b,Vector3 c,Vector3 d,int id)
        {
            Face(a,b,c,id);Face(a,c,d,id);
        }
        private static Vector3 V(float x,float y,float z)=>new Vector3(x,y,z);
        private void Panel(float x,float y,float w,float h,float z,int colour,float bevel=.02f)
        {
            float l=x-w*.5f,r=x+w*.5f,t=y+h*.5f,b=y-h*.5f;
            var a=V(l,t,z);var c=V(r,t,z);var d=V(r,b,z);var e=V(l,b,z);
            Quad(a,c,d,e,colour);
            if(bevel<=0)return;
            var f=V(l-bevel,t+bevel,z+bevel);var g=V(r+bevel,t+bevel,z+bevel);
            var i=V(r+bevel,b-bevel,z+bevel);var j=V(l-bevel,b-bevel,z+bevel);
            Quad(a,f,g,c,colour);Quad(c,g,i,d,Dark);Quad(d,i,j,e,Ink);Quad(e,j,f,a,colour);
        }
        private void Gem(float x,float y,float w,float h,float z,int colour)
        {
            var top=V(x,y+h,z);var right=V(x+w,y,z);var bottom=V(x,y-h,z);var left=V(x-w,y,z);
            var cut=V(x-w*.16f,y+h*.17f,z-w*.55f);
            Face(top,right,cut,colour);Face(right,bottom,cut,colour==Jewel?Shell:colour);
            Face(bottom,left,cut,colour);Face(left,top,cut,colour==Trim?Pearl:Ice);
        }
        private void Arch(float x,float y,float width,float height,float z)
        {
            // A layered, pointed enamel window with a split mullion.
            for(int level=0;level<3;level++)
            {
                float s=1-.14f*level;
                float w=width*s,h=height*s,depth=z-.008f*level;
                int id=level==0?Edge:level==1?Ink:Jewel;
                var apex=V(x,y+h,depth);var p=V(x+w,y+.19f*h,depth);var q=V(x-w,y+.19f*h,depth);
                Face(apex,p,q,id);
                Quad(q,p,V(x+w,y-h,depth),V(x-w,y-h,depth),id);
            }
            Gem(x,y+.12f*height,.36f*width,.30f*height,z-.024f,Ice);
            Panel(x,y-height*.38f,.115f*width,.69f*height,z-.026f,Edge,0);
        }
        internal Mesh Insert()
        {
            for(int face=0;face<4;face++)
            {
                int start=points.Count;
                Panel(0,0,.92f,.96f,-.46f,Dark,.04f);
                Panel(0,.02f,.78f,.72f,-.505f,Shell,.012f);
                Panel(0,.453f,.93f,.066f,-.508f,Edge,.012f);
                Panel(0,-.406f,.88f,.057f,-.512f,Trim,.012f);
                for(int i=-1;i<=1;i++)
                    if(style==5) Arch(i*.233f,.0f,.098f,.292f,-.531f);
                    else Panel(i*.22f,.01f,.073f,.54f,-.53f,Ink,.007f);
                var turn=Quaternion.Euler(0,face*90,0);
                for(int j=start;j<points.Count;j++)
                {
                    points[j]=turn*points[j];normals[j]=turn*normals[j];
                    tangents[j]=turn*(Vector3)tangents[j];var t=tangents[j];t.w=1;tangents[j]=t;
                }
            }
            return Make("Refit animated insert");
        }

        private Mesh Make(string name)
        {
            var mesh=new Mesh { name=name,hideFlags=HideFlags.HideAndDontSave };
            mesh.SetVertices(points);mesh.SetNormals(normals);mesh.SetTangents(tangents);mesh.SetUVs(0,uv);
            mesh.SetTriangles(tris,0);mesh.RecalculateBounds();mesh.UploadMeshData(true);
            return mesh;
        }
    }
}
