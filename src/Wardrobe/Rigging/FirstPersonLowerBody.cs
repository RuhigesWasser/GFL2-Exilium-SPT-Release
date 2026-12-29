using System;
using System.Collections.Generic;
using EFT;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Gfl2.Destroyer
{
    public sealed partial class DestroyerAppearance
    {
        private FirstPersonLowerBody lowerBody;
        private void ReleaseLowerBody()
        {
            lowerBody?.Dispose();
            lowerBody = null;
        }

        // A separate palette for the first-person lower garment. The simulation, native
        // skeleton, world rig and first-person hands remain inputs to this pass, never outputs.
        private void PoseLowerBody(Player player, OriginalRig rig, bool firstPerson)
        {
            try
            {
                if (!firstPerson || !player || player.MovementContext == null || player.MovementContext.IsInPronePose)
                {
                    lowerBody?.Reset();
                    return;
                }
                if (lowerBody != null && !lowerBody.Matches(rig)) ReleaseLowerBody();
                if (lowerBody == null)
                {
                    foreach (var c in changed.Values)
                    {
                        if (c.Slot != 1 || !c.Renderer || c.Owner != player.PlayerBody || c.SourceRig != rig ||
                            c.Binding?.Bones == null || c.Binding.Bones.Length == 0) continue;
                        if (!FirstPersonLowerBody.Supported(rig)) return;
                        lowerBody = new FirstPersonLowerBody(rig, c.Renderer, c.Binding.Bones, c.Pack.ResolveSlotMesh(0,false));
                        break;
                    }
                }
                lowerBody?.Update(player);
            }
            catch (Exception ex)
            {
                ReleaseLowerBody();
                WarnOnce("first-person-lower:" + ex.GetType().Name, "Restored world leg pose: " + ex);
            }
        }
    }

    internal sealed class FirstPersonLowerBody : IDisposable
    {
        private readonly OriginalRig rig;
        private readonly SkinnedMeshRenderer renderer;
        private readonly Transform[] original, display, source, copy;
        private readonly Transform frame, basis, hips, leftHip, rightHip, leftFoot, rightFoot;
        private bool use, bound;

        // The asset baker divides triangles by height. Shared positions on the
        // two sides give us the real cut, including skirts, straps and coat tails.
        // Cache it once on binding. For a separately authored pair of legs, take
        // the upper rim instead. Only referenced vertices of the FP mesh count.
        private sealed class Opening
        {
            private readonly struct Point
            {
                internal readonly Vector3 Vertex;
                internal readonly BoneWeight Weights;
                internal Point(Vector3 v, BoneWeight w) { Vertex=v; Weights=w; }
            }
            private readonly Point[] points;
            private readonly int[] used;
            private readonly Matrix4x4[] bind;
            private readonly Vector4[] rows;

            internal Opening(Mesh upper, Mesh lower)
            {
                var seam = new HashSet<Vector3>(upper.vertices);
                var verts = lower.vertices;
                var weights = lower.boneWeights;
                var referenced = new bool[verts.Length];
                float top = float.NegativeInfinity;
                foreach (int id in lower.triangles)
                {
                    referenced[id] = true;
                    top = Mathf.Max(top, verts[id].y);
                }
                var found = new List<Point>();
                for (int i=0; i<verts.Length; i++)
                    if (referenced[i] && seam.Contains(verts[i])) found.Add(new Point(verts[i],weights[i]));
                if (found.Count==0)
                    for (int i=0; i<verts.Length; i++)
                        if (referenced[i] && verts[i].y>=top-.025f) found.Add(new Point(verts[i],weights[i]));
                points = found.ToArray();
                bind = lower.bindposes;
                rows = new Vector4[bind.Length];
                var joints = new HashSet<int>();
                foreach (var v in points)
                {
                    BoneWeight w=v.Weights;
                    joints.Add(w.boneIndex0);
                    if(w.weight1>0)joints.Add(w.boneIndex1);
                    if(w.weight2>0)joints.Add(w.boneIndex2);
                    if(w.weight3>0)joints.Add(w.boneIndex3);
                }
                used = new int[joints.Count];
                joints.CopyTo(used);
            }

            private static float Project(Vector4 row, Vector3 p)
                => row.x*p.x + row.y*p.y + row.z*p.z + row.w;

            // Project skinned points onto the bottom plane without baking a mesh
            // or touching the original pose. The transform is a yaw about pivot.
            internal float Clearance(Transform[] bones, Vector3 pivot, Quaternion turn, Vector3 plane)
            {
                var n=Quaternion.Inverse(turn)*plane;
                foreach(int i in used)
                {
                    var m=bones[i].localToWorldMatrix*bind[i];
                    rows[i]=new Vector4(
                        n.x*m.m00+n.y*m.m10+n.z*m.m20,
                        n.x*m.m01+n.y*m.m11+n.z*m.m21,
                        n.x*m.m02+n.y*m.m12+n.z*m.m22,
                        n.x*(m.m03-pivot.x)+n.y*(m.m13-pivot.y)+n.z*(m.m23-pivot.z));
                }
                float back=0f;
                foreach (var v in points)
                {
                    var w=v.Weights;
                    float d=Project(rows[w.boneIndex0],v.Vertex)*w.weight0;
                    if(w.weight1>0)d+=Project(rows[w.boneIndex1],v.Vertex)*w.weight1;
                    if(w.weight2>0)d+=Project(rows[w.boneIndex2],v.Vertex)*w.weight2;
                    if(w.weight3>0)d+=Project(rows[w.boneIndex3],v.Vertex)*w.weight3;
                    if(d>back)back=d;
                }
                return back;
            }
        }
        private readonly Opening opening;

        internal bool Owns(SkinnedMeshRenderer target) => Gfl2Ref.Same(renderer,target);
        internal bool Matches(OriginalRig other) => Gfl2Ref.Same(rig,other) && renderer && frame && basis;
        internal static bool Supported(OriginalRig r)
        {
            var ids = r.BoneIds;
            return r.Holder && ids.ContainsKey("Root_M") && ids.ContainsKey("Hip_L") && ids.ContainsKey("Hip_R")
                && ids.ContainsKey("Ankle_L") && ids.ContainsKey("Ankle_R");
        }
        internal FirstPersonLowerBody(OriginalRig r, SkinnedMeshRenderer target, Transform[] palette, Mesh upper)
        {
            rig = r;
            renderer = target;
            original = palette;
            basis = r.Holder;
            opening = new Opening(upper, target.sharedMesh);
            Transform Bone(string key) => r.ProxyBones[r.BoneIds[key]];
            hips = Bone("Root_M");
            leftHip = Bone("Hip_L"); rightHip = Bone("Hip_R");
            leftFoot = Bone("Ankle_L"); rightFoot = Bone("Ankle_R");
            frame = new GameObject("Wardrobe first person lower body") { hideFlags = HideFlags.HideAndDontSave }.transform;
            try
            {
                frame.SetParent(basis.parent, false);
                var map = new Dictionary<Transform, Transform> { { basis, frame } };
                var sources = new List<Transform>();
                var destinations = new List<Transform>();
                Transform Clone(Transform bone)
                {
                    if (!bone) throw new ArgumentException("Leg bone outside the wearable rig");
                    if (map.TryGetValue(bone, out var found)) return found;
                    var parent = Clone(bone.parent);
                    var t = new GameObject("FP1 " + bone.name) { hideFlags = HideFlags.HideAndDontSave }.transform;
                    t.SetParent(parent, false);
                    map.Add(bone, t);
                    sources.Add(bone);
                    destinations.Add(t);
                    return t;
                }
                display = Array.ConvertAll(palette, Clone);
                source = sources.ToArray(); copy = destinations.ToArray();
            }
            catch { Object.Destroy(frame.gameObject); throw; }
        }

        internal void ForCamera(bool first)
        {
            bool show = first && use && frame;
            if (show == bound || !renderer) return;
            renderer.bones = show ? display : original;
            bound = show;
        }

        internal void Reset() { use = false; ForCamera(false); }
        public void Dispose()
        {
            Reset();
            if (frame) Object.Destroy(frame.gameObject);
        }

        internal void Update(Player p)
        {
            Vector2 facing = p.Rotation;
            float pitch = Mathf.DeltaAngle(0f, facing.y);
            float weight = Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(28f,63f,pitch));
            if (!p.CameraPosition || !hips || !leftHip || !rightHip || !leftFoot || !rightFoot)
            {
                Reset();
                return;
            }
            var view = Quaternion.Euler(0f,facing.x,0f);
            var right = view * Vector3.right;
            var forward = view * Vector3.forward;
            var origin = p.CameraPosition.position;
            var center = hips.position;
            // On an about-face after a zone transfer the eye can be behind the
            // pelvis for one animation update, even at zero pitch. In that case
            // the cut plane needs protection before the normal look-down fade.
            float front = Vector3.Dot(center-origin,forward);
            if (weight <= 0f && front <= 0f) { Reset(); return; }
            var span = rightHip.position - leftHip.position;
            float lateral = Vector3.Dot(right,span);
            float depth = Vector3.Dot(forward,span);
            if (lateral*lateral + depth*depth < .0004f) { Reset(); return; }
            // The pelvis faces independently of the upper-body view in EFT. Retain a
            // small natural twist, but do not show a reversed stance while turning.
            float yaw = Mathf.Atan2(depth,lateral) * Mathf.Rad2Deg;
            float rotation = yaw - 13f * Mathf.Sin(yaw * Mathf.Deg2Rad);
            float turnGate = Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(90f,155f,Mathf.Abs(yaw)));
            var turn = weight > 0f ? Quaternion.AngleAxis(rotation * Mathf.Lerp(weight,1f,turnGate),Vector3.up) : Quaternion.identity;
            var feet = (leftFoot.position + rightFoot.position)*.5f;
            var anchor = center + turn * ((feet-center)*.48f);
            float side = Vector3.Dot(anchor-origin,right);
            float trim = side - Mathf.Clamp(side,-.016f,.016f);

            // During fast turns the native rib cage rises and the eye swings back
            // above the hips. Slot 1 is cut off at the waist (sometimes mid-thigh).
            // Reserve the same setback as a bent standing pose, relative to eye
            // height. Use the lower frustum edge to keep the upper opening below it.
            float eyeHeight = Mathf.Clamp(origin.y-p.Position.y,0f,2f);
            // Use the supported wide view envelope even when a menu camera
            // temporarily owns the reported FOV during a view transition.
            const float halfFov = 75f * .5f;
            float edge = Mathf.Tan(Mathf.Clamp(pitch + halfFov - 90f,-60f,38f)*Mathf.Deg2Rad);
            float rim = Mathf.Max(0f,origin.y-center.y)*edge
                + opening.Clearance(original,center,turn,forward - Vector3.up*edge) + .018f;
            // Fade the normal framing adjustment with pitch. A visible cut
            // needs its complete displacement, including on the transition frame.
            float normal = Mathf.Max(0f,.41f*eyeHeight + front) * weight;
            float back = Mathf.Max(normal, front + rim);
            if (weight <= 0f && back <= 0f) { Reset(); return; }
            var translation = -(right*(trim*weight) + forward*back);

            frame.localScale = basis.localScale;
            frame.SetPositionAndRotation(center + turn*(basis.position-center) + translation, turn*basis.rotation);
            for (int i=0; i<source.Length; i++)
            {
                var a = source[i];
                var b = copy[i];
                a.GetLocalPositionAndRotation(out var localPosition, out var localRotation);
                b.SetLocalPositionAndRotation(localPosition, localRotation);
                b.localScale = a.localScale;
            }
            use = true;
            ForCamera(true);
        }
    }
}
