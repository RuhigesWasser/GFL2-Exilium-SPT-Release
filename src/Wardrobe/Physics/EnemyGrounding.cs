using System;
using System.Collections.Generic;
using UnityEngine;

namespace Gfl2.Destroyer
{
    // A ragdoll follows the EFT skeleton, but a helmet, pauldrons and boots can be wider
    // than those capsules. Only the replacement's visual armature gets this correction.
    internal sealed partial class AppearancePack
    {
        private EnemyRestSupport[] restSupport;
        internal EnemyRestSupport[] GetRestSupport(Dictionary<string, int> roles)
        {
            if (restSupport != null) return restSupport;
            var selection = new int[originalRig.Length];
            var build = new List<EnemyRestSupport>();
            void Add(string role, int part)
            {
                if (!roles.TryGetValue(role, out int id) || selection[id] > 0) return;
                build.Add(new EnemyRestSupport(id, part, originalRig[id].Bind));
                selection[id] = build.Count;
            }

            Add("Root_M", 0); Add("Spine1_M", 0); Add("Spine2_M", 0); Add("Chest_M", 0);
            Add("Head_M", 1);
            for (int j = 0; j < 2; j++)
            {
                string suffix = j == 0 ? "_L" : "_R";
                Add("Shoulder" + suffix, 2 + j);
                Add("Hip" + suffix, 4 + j);
                Add("Elbow" + suffix, 6 + j);
                Add("Knee" + suffix, 8 + j);
                Add("Wrist" + suffix, 10 + j);
                Add("Ankle" + suffix, 12 + j);
            }
            for (int i = 0; i < selection.Length; i++)
            {
                if (selection[i] > 0) continue;
                string name = originalRig[i].Name.ToLowerInvariant();
                if (originalRig[i].Driver < 0 && !(name.Contains("helmet") || name.Contains("hat_") ||
                    name.StartsWith("glass_", StringComparison.Ordinal) || name.StartsWith("wyj_", StringComparison.Ordinal) ||
                    name.StartsWith("accessory_", StringComparison.Ordinal) || name.StartsWith("bone0", StringComparison.Ordinal) ||
                    name.Contains("finger") || name.Contains("toe") || name.Contains("twist") ||
                    name.Contains("hippart") || name.Contains("kneepart") || name.Contains("elbowpart"))) continue;
                int parent = originalRig[i].Parent;
                while (parent >= 0 && selection[parent] == 0) parent = originalRig[parent].Parent;
                if (parent >= 0) selection[i] = selection[parent];
            }

            for (int slot = 0; slot < 3; slot++)
            {
                var part = parts[slot];
                if (part?.Mesh == null) continue;
                var v = part.Mesh.vertices;
                var w = part.Mesh.boneWeights;
                for (int i = 0; i < v.Length; i++)
                {
                    var bw = w[i];
                    int index = selection[part.Bones[bw.m_BoneIndex0]];
                    if (index > 0 && bw.m_Weight0 >= .43f) build[index - 1].Include(v[i]);
                }
            }
            build.RemoveAll(p => !p.Ready());
            restSupport = build.ToArray();
            return restSupport;
        }
    }

    internal sealed class EnemyRestSupport
    {
        internal readonly int Index, Region;
        private readonly Matrix4x4 bind;
        private Vector3[] points = new Vector3[26];
        private float[] extents = new float[26];
        private static readonly Vector3[] normals = Directions();

        private static Vector3[] Directions()
        {
            var result = new List<Vector3>(26);
            for (int x = -1; x <= 1; x++) for (int y = -1; y <= 1; y++) for (int z = -1; z <= 1; z++)
                if (x != 0 || y != 0 || z != 0) result.Add(new Vector3(x, y, z).normalized);
            return result.ToArray();
        }

        internal EnemyRestSupport(int index, int part, Matrix4x4 local)
        {
            Index = index; Region = part; bind = local;
        }

        internal void Include(Vector3 v)
        {
            v = bind.MultiplyPoint3x4(v);
            if (v.sqrMagnitude > .64f) return;
            for (int i = 0; i < normals.Length; i++)
            {
                float d = Vector3.Dot(v, normals[i]);
                if (d > extents[i]) { extents[i] = d; points[i] = v; }
            }
        }

        // Interop Vector3 lacks System.IEquatable<Vector3>. Preserve the CLR field-wise
        // equality used by List.Contains, including signed zero and NaN, without boxing.
        private static bool ContainsPoint(List<Vector3> support, Vector3 point)
        {
            for (int j = 0; j < support.Count; j++)
            {
                var p = support[j];
                if (p.x.Equals(point.x) && p.y.Equals(point.y) && p.z.Equals(point.z)) return true;
            }
            return false;
        }
        internal bool Ready()
        {
            var support = new List<Vector3>(26);
            for (int i = 0; i < points.Length; i++)
                if (extents[i] > .001f && !ContainsPoint(support, points[i])) support.Add(points[i]);
            points = support.ToArray();
            extents = null;
            return points.Length > 0;
        }

        internal float Depth(Transform bone, Vector3 point, Vector3 normal)
        {
            Matrix4x4 transform = bone.localToWorldMatrix;
            float min = float.MaxValue;
            for (int i = 0; i < points.Length; i++)
                min = Mathf.Min(min, Vector3.Dot(transform.MultiplyPoint3x4(points[i]) - point, normal));
            return -min;
        }
    }

    internal sealed partial class OriginalRig
    {
        private AppearancePack enemySurface;
        private float[] supportDepth;
        private float previousLift;

        private void RestOnGround()
        {
            if (enemySurface == null || limbs == null) return;
            var surface = enemySurface.GetRestSupport(ids);
            if (supportDepth == null) supportDepth = new float[14];
            for (int i = 0; i < supportDepth.Length; i++) supportDepth[i] = -1f;
            const int groundLayers = (1 << 11) | (1 << 12) | (1 << 18) | (1 << 28);
            Vector3 center = proxy[sourceRoot].position;
            if (!Physics.Raycast(center + Vector3.up * .32f, Vector3.down, out var baseHit, 1.85f, groundLayers, QueryTriggerInteraction.Ignore)
                || baseHit.normal.y < .52f || baseHit.point.y > center.y + .018f)
            {
                previousLift = 0f;
                return;
            }

            foreach (var hull in surface)
            {
                int zone = hull.Region;
                Transform target = proxy[hull.Index];
                var hit = baseHit;
                Vector3 pos = target.position;
                if ((pos - center).sqrMagnitude > .0729f)
                {
                    if (!Physics.Raycast(pos + Vector3.up * .24f, Vector3.down, out hit, 1.65f, groundLayers, QueryTriggerInteraction.Ignore)
                        || hit.normal.y < .52f || hit.point.y > pos.y + .025f) continue;
                }
                supportDepth[zone] = Mathf.Max(supportDepth[zone], hull.Depth(target, hit.point, hit.normal) / hit.normal.y);
            }
            float core = supportDepth[0], reach = supportDepth[1];
            for (int i = 2; i < 10; i++) reach = Mathf.Max(reach, supportDepth[i]);
            float head = Mathf.Min(supportDepth[1], .068f);
            float depth = Mathf.Max(head, Mathf.Max(core, Mathf.Min(reach, Mathf.Max(.045f, core + .05f))));
            float lift = Mathf.Clamp(depth - .002f, 0f, .165f);
            lift = Mathf.Max(lift, previousLift * .78f - .002f);
            previousLift = lift;
            if (lift > .0001f) proxy[actorRoot].position += Vector3.up * lift;

            // Retain the solved limb lengths and wrist orientation. A small rotation at
            // the elbow/knee clears the hand or toe without lifting the entire torso.
            for (int i = 0; i < 4; i++)
            {
                var limb = limbs[i];
                Transform upper = proxy[limb.A], joint = proxy[limb.B], end = proxy[limb.End];
                float midDepth = Mathf.Max(supportDepth[2 + i], supportDepth[6 + i]);
                float knee = Mathf.Min(.107f, midDepth - lift + .003f);
                float extra = 0f;
                if (knee > .008f)
                {
                    var before = joint.rotation; float current = joint.position.y;
                    Vector3 segment = joint.position - upper.position;
                    if (segment.sqrMagnitude > .03f)
                    {
                        var turn = Quaternion.FromToRotation(segment, segment + Vector3.up * knee);
                        upper.rotation = Quaternion.RotateTowards(Quaternion.identity, turn, 11f) * upper.rotation;
                        joint.rotation = before;
                        extra = joint.position.y - current;
                    }
                }
                float d = Mathf.Min(.108f, supportDepth[10 + i] - lift - extra + .002f);
                if (d < .004f) continue;
                var span = end.position - joint.position;
                if (span.sqrMagnitude < .02f) continue;
                var rotation = end.rotation;
                Quaternion q = Quaternion.FromToRotation(span, span + Vector3.up * d);
                joint.rotation = Quaternion.RotateTowards(Quaternion.identity, q, limb.IsFoot ? 9f : 16f) * joint.rotation;
                end.rotation = rotation;
            }
        }
    }
}
