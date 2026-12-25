using System;
using UnityEngine;

namespace Gfl2.Destroyer
{
    internal static partial class SignatureVisual
    {
        private sealed class Pane
        {
            internal readonly Vector3 Local;
            internal readonly Vector3 Right,Up;
            internal readonly Vector3 FrontOffset;
            internal readonly int Shape,Motif;
            internal readonly Vector2[] Contour;
            internal readonly bool Punch;
            private readonly int[] cuts,arcs;
            private readonly Vector3 axis;
            internal Pane(Vector3 p,Vector3 right,Vector3 up,Vector3 offset,int shape,int motif,bool punch,int[] ranges,
                          Vector3 arcAxis,int[] arcRuns,Vector2[] contour)
            {
                Local=p; Right=right; Up=up; FrontOffset=offset;
                Shape=shape; Motif=motif; Punch=punch; cuts=ranges;
                axis=arcAxis;arcs=arcRuns;Contour=contour;
            }

            internal Mesh Open(Mesh original,bool clip)
            {
                if (!clip && cuts.Length==0) return original;
                var result=UnityEngine.Object.Instantiate(original);
                try
                {
                    if (clip)
                    {
                        // Reserve UV1 on the open, cosmetic-only copy. Map vertices
                        // into the exact local plane used for the native image.
                        if (arcs!=null) new RimSubdivision(result,arcs,axis,Vector3.Cross(Right,Up).normalized);
                        var p=result.vertices;
                        var uv=new System.Collections.Generic.List<Vector4>(p.Length);
                        var forward=Vector3.Cross(Right,Up).normalized;
                        var u=Right/Right.sqrMagnitude;
                        var v=Up/Up.sqrMagnitude;
                        for (int i=0;i<p.Length;i++)
                        {
                            var d=p[i]-Local;
                            uv.Add(new Vector4(Vector3.Dot(d,u),Vector3.Dot(d,v),Vector3.Dot(d,forward),1));
                        }
                        result.SetUVs(1,uv);
                    }
                    for(int group=0;!clip && group<original.subMeshCount;++group)
                    {
                        var input=original.GetTriangles(group);
                        int next=0,count=0;
                        for(int i=0;i<cuts.Length;i+=3)
                        {
                            if (cuts[i]!=group) continue;
                            int start=cuts[i+1],length=cuts[i+2];
                            if (start<next || length<0 || start+length>input.Length)
                                throw new InvalidOperationException("Unexpected preview mesh layout");
                            Array.Copy(input,next,input,count,start-next);
                            count+=start-next;
                            next=start+length;
                        }
                        if (next==0) continue;
                        Array.Copy(input,next,input,count,input.Length-next);
                        Array.Resize(ref input,count+input.Length-next);
                        result.SetTriangles(input,group,false);
                    }
                    result.bounds=original.bounds;
                    result.UploadMeshData(true);
                    return result;
                }
                catch { UnityEngine.Object.Destroy(result); throw; }
            }
        }

        private static void BindPane(string key,MeshFilter filter,SignatureVisualLease lease)
        {
            if (!lease.World || lease.ViewFilter || !PaneByMesh.TryGetValue(key,out var panel)) return;
            var closed=filter.sharedMesh;
            lease.ViewPunch=panel.Punch && RefitShader("HeldViewImage");
            var open=panel.Open(closed,lease.ViewPunch);
            if (closed != null && closed.isReadable) closed.UploadMeshData(true);
            if (open!=closed) lease.Meshes.Add("window:"+key,open);
            lease.ViewFilter=filter;
            lease.ClosedPane=closed;
            lease.OpenPane=open;
            lease.ViewLocal=panel.Local;
            lease.ViewRight=panel.Right;
            lease.ViewUp=panel.Up;
            lease.ViewShape=panel.Shape;
            lease.ViewContour=panel.Contour;
            lease.ViewMotif=panel.Motif;
            lease.ViewFrontOffset=panel.FrontOffset;
        }
    }

    internal sealed partial class CommanderView
    {
        private bool HasOriginalWindow => FirstPerson && movingLease && movingLease.ViewFilter &&
            movingLease.OpenPane && movingLease.ViewFilter.gameObject.activeInHierarchy;
        private void SetWindowState(bool open, Camera camera=null)
        {
            if (placingForHands || !HasOriginalWindow) return;
            // A transparent authored pane belongs to the original housing.
            // Preserve the pane in the basic view, but don't double the host's
            // own projected image in an optical or secondary display.
            // A solid painted reflex lens also needs the aperture in hip fire.
            // Keep the camera blend and reticle thresholds independent.
            if (camera && movingLease.ViewPunch && movingLease.ViewShape==2) open=true;
            bool retain=open && !movingLease.ViewPunch && movingLease.GlassSurface && Lens==SignatureLens.BuiltIn;
            var mesh=open && !retain ? movingLease.OpenPane : movingLease.ClosedPane;
            var filter=movingLease.ViewFilter;
            if (filter.sharedMesh!=mesh) filter.sharedMesh=mesh;
            if (movingLease.ViewPunch && movingLease.PaneMaterials!=null)
            {
                var eye=new Vector4(1,1,0,0);
                if (open && !retain && camera)
                {
                    var local=filter.transform.InverseTransformPoint(camera.transform.position)-movingLease.ViewLocal;
                    var right=movingLease.ViewRight;
                    var up=movingLease.ViewUp;
                    var forward=Vector3.Cross(right,up).normalized;
                    eye=new Vector4(Vector3.Dot(local,right)/right.sqrMagnitude,
                                    Vector3.Dot(local,up)/up.sqrMagnitude,
                                    Mathf.Max(.0001f,-Vector3.Dot(local,forward)),-movingLease.ViewShape);
                }
                foreach(var surface in movingLease.PaneMaterials)
                    if(surface) surface.SetVector("_DissolveTex_ST",eye);
            }
            if (movingLease.GlassSurface && !movingLease.ViewPunch)
            {
                var tint=movingLease.PaneTint;
                if (retain) tint.w*=Mathf.Lerp(1f,.39f,lensMix);
                movingLease.GlassSurface.SetVector("_DissolveTex_ST",
                    retain && WindowMotif>0 ? new Vector4(0,0,0,-20):new Vector4(1,1,0,0));
                movingLease.GlassSurface.SetVector("_BaseColor",tint);
                // Tint the original glass, including its premultiplied highlights.
                var energy=movingLease.GlassEmission;
                if (retain) energy*=Mathf.Lerp(1f,.61f,lensMix);
                movingLease.GlassSurface.SetVector("_FinalTint",energy);
            }
            if (movingLease.OverlayPane) movingLease.OverlayPane.enabled=!open;
        }

        private void FollowMountedWindow(Camera camera,Vector3 axis,Vector3 forward,float targetDepth)
        {
            // Only the full held model moves. The selected accessory stays on
            // its authored parent, at the original local rotation and scale.
            var t=Root.transform;
            var point=movingLease.ViewFilter.transform.TransformPoint(movingLease.ViewLocal);
            var eye=camera.transform;
            float projection=Mathf.Max(.5f,Vector3.Dot(eye.forward,forward));
            float z=Vector3.Dot(axis-eye.position,eye.forward);
            if (Type==1)
            {
                var half=ExtentsIn(Matrix4x4.Rotate(Quaternion.Inverse(authorFrame)),
                    Vector3.Scale(art.extents,t.localScale)).x;
                float before=Vector3.Dot(point-t.TransformPoint(art.center),forward)+half;
                targetDepth+=Mathf.Max(0,before)*projection;
            }
            var pane=movingLease.ViewFilter.transform;
            float relief=Vector3.Dot(eye.forward,pane.TransformVector(movingLease.ViewFrontOffset));
            targetDepth=Mathf.Max(targetDepth,camera.nearClipPlane+.014f+Mathf.Max(0,relief));
            var target=axis+forward*((targetDepth-z)/projection);
            t.position+=lensMix*(target-point);
            frameReady=true;
            SetWindowState(lensMix>.035f,camera);
        }
    }
}
