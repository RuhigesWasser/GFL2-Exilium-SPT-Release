using System;
using System.Collections.Generic;
using UnityEngine;

namespace Gfl2.Destroyer
{
    internal sealed partial class KawaiiPhysicsSolver
    {
        // Indexed by the measured rig, never by a character, costume or camera.
        // A shared profile must pass the contact check for the entire layout.
        private readonly struct SeamFit
        {
            internal readonly float Gap, Taper, From, To;
            internal readonly Arc Region;

            internal SeamFit(float gap, float taper, Arc region = Arc.Both, float from = 0, float to = 1)
            {
                Gap = gap;
                Taper = taper;
                Region = region;
                From = from;
                To = to;
            }

            internal float Coverage(float z, float side, float drop, float outer)
            {
                switch (Region)
                {
                    case Arc.Front: return SmoothRange(From, To, z);
                    case Arc.Back: return 1f - SmoothRange(From, To, z);
                    case Arc.Side: return SmoothRange(From, To, side);
                    case Arc.Upper: return 1f - SmoothRange(From, To, drop);
                    case Arc.Outer: return SmoothRange(From, To, outer);
                    case Arc.UpperFront: return SmoothRange(From, To, z) * (1f - SmoothRange(.06f, .34f, drop));
                    case Arc.UpperBack: return (1f - SmoothRange(From, To, z)) * (1f - SmoothRange(.06f, .34f, drop));
                    case Arc.UpperSide: return SmoothRange(From, To, side) * (1f - SmoothRange(.06f, .34f, drop));
                    case Arc.UpperOuter: return SmoothRange(From, To, outer) * (1f - SmoothRange(.06f, .34f, drop));
                    case Arc.LowerFront: return SmoothRange(From, To, z) * SmoothRange(0f, .18f, drop);
                    case Arc.Lower: return SmoothRange(From, To, drop);
                    default: return 1f;
                }
            }
        }

        private enum Arc { Both, Front, Back, Side, Upper, Outer, UpperFront, UpperBack, UpperSide, UpperOuter, LowerFront, Lower }

        // The first mobile rows are sewn close to the hip even on a flared dress.
        // Measure the lateral attachment independently of the free hem's width.
        private struct HipContact
        {
            internal int Index;
            internal float Weight, Drop, Side;
        }

        private HipContact[] hipContacts = Array.Empty<HipContact>();

        private static ulong SeamLayout(SourceBone[] source, float hip)
        {
            // Quantize the rest layout once at rig creation. A changed or unknown
            // layout retains the original collision envelope until measured.
            ulong key = 14695981039346656037UL;
            int n = 0;
            for (int i = 0; i < source.Length; ++i)
            {
                var bone = source[i];
                string name = bone.Name;
                if (string.IsNullOrEmpty(name)) continue;
                var p = bone.EffectiveRest;
                if (name != "Root_M" && name != "Hip_L" && name != "Hip_R" && name != "Knee_L" && name != "Knee_R")
                {
                    if (bone.Driver >= 0 || p.m13 < hip - .34f || p.m13 > hip + .20f) continue;
                    if (!(name.StartsWith("PhysRig_", StringComparison.Ordinal) && name.Contains("_C") && name.Contains("_R"))
                        && !name.Contains("Skirt") && !name.Contains("Cloth")) continue;
                }
                unchecked
                {
                    for (int j = 0; j < name.Length; ++j) key = (key ^ name[j]) * 1099511628211UL;
                    key = (key ^ (uint)Mathf.RoundToInt(p.m03 * 1000f)) * 1099511628211UL;
                    key = (key ^ (uint)Mathf.RoundToInt(p.m13 * 1000f)) * 1099511628211UL;
                    key = (key ^ (uint)Mathf.RoundToInt(p.m23 * 1000f)) * 1099511628211UL;
                }
                ++n;
            }
            return unchecked((key ^ (uint)n) * 1099511628211UL);
        }

        private void ConfigureHipContacts(SourceBone[] source, int pelvis, int spine, int spine2, float hipY)
        {
            int h = Array.FindIndex(source, b => b.Name == "Hip_L");
            int k = Array.FindIndex(source, b => b.Name == "Knee_L");
            if (h < 0 || k < 0) return;
            Vector3 hip = source[h].EffectiveRest.GetColumn(3);
            float thigh = Vector3.Distance(hip, source[k].EffectiveRest.GetColumn(3));
            if (thigh < .1f || !SeamFits.TryGetValue(SeamLayout(source, hip.y), out var fit)) return;
            var contacts = new List<HipContact>();
            for (int i = 0; i < bones.Length; i++)
            {
                ref var b = ref bones[i];
                if (b.ParentIndex < 0 || b.Group != BoneGroup.LowerCloth || b.ProxyIndex < 0 || b.IsDummy ||
                    (b.ColliderMask & LayerLegs) == 0 || b.MaxLegClearance <= .005f ||
                    (b.FittedPanel && b.RestOutwardDir.z > .42f)) continue;
                int head = b.ParentIndex;
                while (bones[head].ParentIndex >= 0) head = bones[head].ParentIndex;
                int anchor = bones[head].ProxyIndex;
                if (anchor < 0) continue;
                int owner = source[anchor].Parent;
                if (owner < 0 || (owner != pelvis && owner != spine && owner != spine2)) continue;
                var rest = source[b.ProxyIndex].EffectiveRest;
                float drop = (hipY - rest.m13) / thigh;
                float lateral = Mathf.Abs(b.RestOutwardDir.x);
                float side = SmoothRange(.665f, .925f, lateral);
                float near = 1f - SmoothRange(.20f, .265f, b.MaxLegClearance / thigh);
                float waist = SmoothRange(-.14f, -.025f, drop) * (1f - SmoothRange(.16f, .48f, drop));
                float outer = (Mathf.Abs(rest.m03) - Mathf.Abs(hip.x)) / b.MaxLegClearance;
                float weight = side * near * waist * fit.Coverage(b.RestOutwardDir.z, lateral, drop, outer);
                if (weight <= .001f) continue;
                float lever = SmoothRange(.015f, .34f, drop);
                b.SeamSlack = (fit.Gap + fit.Taper * lever) * thigh;
                contacts.Add(new HipContact { Index = i, Weight = weight, Drop = lever,
                    Side = SmoothRange(-.55f, .55f, b.RestOutwardDir.x) });
            }
            hipContacts = contacts.ToArray();
        }

        private float seamSupport;
        private bool haveSeamSupport;

        private void PrepareHipContacts(in LegGuide left, in LegGuide right, float dt, bool reset, Vector3 travel)
        {
            if (EnemyCloth || hipContacts.Length == 0) return;
            if (!useDrapeFrame) { haveSeamSupport = false; return; }
            // A torso lean or a bent knee can fully open the global leg shell even
            // while both hips are stationary. Use hip-relative travel for this seam.
            float a = SmoothRange(.22f, 1.18f, left.Flex);
            float b = SmoothRange(.22f, 1.18f, right.Flex);
            float both = Mathf.Max(a, b);
            // Full strides and deep crouches still need the original knee envelope.
            float supported = 1f - SmoothRange(.26f, .655f, Mathf.Max(left.Flex, right.Flex));
            // A reversal or a change in visibility must not switch the seam
            // between two radii in a single frame. Restore leg room faster
            // than the fabric settles back onto the waist.
            if (!reset && dt > .0001f)
                supported *= 1f - SmoothRange(.18f, 1.10f, travel.magnitude / dt);
            if (!haveSeamSupport) seamSupport = supported;
            else seamSupport = Mathf.MoveTowards(seamSupport, supported,
                Mathf.Clamp(dt, 0f, .05f) * (supported < seamSupport ? 6f : 2.8f));
            haveSeamSupport = true;
            for (int i = 0; i < hipContacts.Length; i++)
            {
                ref var point = ref hipContacts[i];
                float local = Mathf.LerpUnclamped(a, b, point.Side);
                float release = (.45f * local + .55f * both) * (.33f + .67f * point.Drop);
                bones[point.Index].SeamRelief = point.Weight * (1f - release) * seamSupport;
            }
        }

    }
}
