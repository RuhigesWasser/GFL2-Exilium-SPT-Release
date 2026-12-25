using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Gfl2.Destroyer
{
    // Visual-only adapter for Unity's native animated additive mesh. The host
    // owns the mesh, atlas, curves and event timing. Never move a host transform,
    // duplicate the emitter or write to a shared material.
    internal sealed partial class CommanderView
    {
        private struct PulseCard
        {
            public MeshRenderer Surface;
            public MeshFilter Filter;
            public Mesh Geometry;
            public Vector3 Pivot;
        }
        private readonly List<PulseCard> pulseCards=new List<PulseCard>(1);
        private readonly List<MuzzleJet> pulseNodes=new List<MuzzleJet>(8);
        private MaterialPropertyBlock pulseProperties;
        private Vector3 pulseSocket;
        private bool hasPulseSocket,pulseShown;
        private Vector3 pulseWorld;

        private bool CollectPulseCard(Renderer candidate)
        {
            if (!Gfl2Cast.Is<MeshRenderer>(candidate, out var card) || card.name!="MuzzleJetCombinedMesh") return false;
            // Empty cards are allocated before the game populates its meshes.
            // Leave unsupported variants in the native pass.
            var filter=card.GetComponent<MeshFilter>();
            var mesh=filter ? filter.sharedMesh : null;
            var pivot=Vector3.zero;
            if (mesh && mesh.vertexCount!=0)
            {
                // The bounds include the spread of every atlas variant. Move
                // the actual emission group, not the midpoint of that spread.
                var bounds=mesh.bounds;
                bounds.Expand(bounds.size.magnitude*.5f);
                tree.GetComponentsInChildren(false,pulseNodes);
                int count=0;
                var worldToLocal=card.transform.worldToLocalMatrix;
                foreach (var node in pulseNodes)
                {
                    if (!node) continue;
                    var p=worldToLocal.MultiplyPoint3x4(node.transform.position);
                    if (!bounds.Contains(p)) continue;
                    pivot+=p;
                    count++;
                }
                pulseNodes.Clear();
                pivot=count>0 ? pivot/count : bounds.center;
            }
            pulseCards.Add(new PulseCard{Surface=card,Filter=filter,Geometry=mesh,Pivot=pivot});
            return true;
        }

        private void BindPulseSocket(SignatureVisualLease lease)
        {
            if (!lease || !SignatureVisual.DollSlot(bookModel,"Silencer",out var local)
                || local.sqrMagnitude<.000001f) return;
            // Use the prefab's display socket, extended by the actual selected
            // end piece. Measure along the authored axis in model space only;
            // animated ribbons, floating glints and scope glass never enter it.
            var basis=Matrix4x4.Rotate(Quaternion.Inverse(authorFrame))*Root.transform.worldToLocalMatrix;
            float end=local.x;
            foreach (var filter in lease.EndPieces)
            {
                if (!filter || !filter.sharedMesh || !filter.gameObject.activeInHierarchy) continue;
                var r=filter.GetComponent<MeshRenderer>();
                if (!r || !r.enabled) continue;
                var m=basis*filter.transform.localToWorldMatrix;
                var b=filter.sharedMesh.bounds;
                float tip=m.MultiplyPoint3x4(b.center).x+ExtentsIn(m,b.extents).x;
                if (tip>local.x && tip-local.x<1f) end=Mathf.Max(end,tip);
            }
            local.x=end;
            pulseSocket=authorFrame*local;
            hasPulseSocket=true;
        }

        private void PreparePulse(Camera camera)
        {
            pulseShown=hasPulseSocket && Root && !NativeDetail;
            if (!pulseShown) return;
            pulseWorld=Root.transform.TransformPoint(pulseSocket);
            foreach (var entry in pulseCards)
            {
                var card=entry.Surface;
                if (!Visible(card,camera) || !card.transform.IsChildOf(tree)) continue;
                var mesh=entry.Filter ? entry.Filter.sharedMesh : null;
                var mat=card.sharedMaterial;
                if (!mesh || mesh!=entry.Geometry || mesh.vertexCount==0 || mesh.subMeshCount!=1 || !mat || !mat.shader ||
                    !mat.shader.isSupported || mat.renderQueue<2501 || mat.passCount!=1) continue;
                masked.Add(card);
                card.forceRenderingOff=true;
            }
        }

        internal void DrawPulseCards(CommandBuffer pass)
        {
            if (!shown || !pulseShown) return;
            foreach (var entry in pulseCards)
            {
                var card=entry.Surface;
                if (!card || !masked.Contains(card)) continue;
                var mesh=entry.Filter ? entry.Filter.sharedMesh : null;
                var mat=card.sharedMaterial;
                if (!mesh || !mat) continue;
                // The vertex centres share the original parent frame. Preserve
                // the camera-dependent non-uniform scale of that frame.
                var matrix=card.localToWorldMatrix;
                var delta=pulseWorld-matrix.MultiplyPoint3x4(entry.Pivot);
                matrix.m03+=delta.x;
                matrix.m13+=delta.y;
                matrix.m23+=delta.z;
                MaterialPropertyBlock block=null;
                if (Gfl2Bool.RendererHasPropertyBlock(card))
                {
                    block=pulseProperties ?? (pulseProperties=new MaterialPropertyBlock());
                    if (WardrobeIl2CppCompat.HasRendererGetPropertyBlockMaterialIndex)
                    {
                        card.GetPropertyBlock(block,0);
                        if (Gfl2Bool.MpbIsEmpty(block)) card.GetPropertyBlock(block);
                    }
                    else
                    {
                        card.GetPropertyBlock(block);
                    }
                }
                pass.DrawMesh(mesh,matrix,mat,0,0,block);
            }
        }
    }
}
