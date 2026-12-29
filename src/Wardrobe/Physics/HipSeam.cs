// Portions adapted from KawaiiPhysics, copyright (c) 2019-2026 pafuhana1213.
// See licenses/KawaiiPhysics.txt for the MIT terms.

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

        // Calibration from matched surface replays. Gap and taper are ratios of
        // thigh length. The fallback preserves normal, unmeasured and layered rigs.
        private static readonly Dictionary<ulong, SeamFit> SeamFits = new Dictionary<ulong, SeamFit>
        {
            { 0x06A21990D633CACFUL, new SeamFit(0.011f, 0.021f, Arc.Back, 0.04f, 0.32f) },
            { 0x09D621192A71B3A3UL, new SeamFit(0.011f, 0.021f) },
            { 0x0F2D16CD9C32BC64UL, new SeamFit(0.011f, 0.021f, Arc.Back, 0.04f, 0.32f) },
            { 0x1828ECBFE05355FDUL, new SeamFit(0.046f, 0.03f, Arc.Front, 0.06f, 0.37f) },
            { 0x19FF8AC5ACDE5E8AUL, new SeamFit(0.011f, 0.021f) },
            { 0x1C6BD9DEC9A098ECUL, new SeamFit(0.015f, 0f, Arc.LowerFront, 0.06f, 0.37f) },
            { 0x1F117F57BD195891UL, new SeamFit(0.015f, 0f, Arc.LowerFront, 0.06f, 0.37f) },
            { 0x2240CBF11DC5933DUL, new SeamFit(0.011f, 0.021f) },
            { 0x28AE6CCCC063A822UL, new SeamFit(0.04f, 0.028f) },
            { 0x2ECB357EDBB37C24UL, new SeamFit(0.011f, 0.021f, Arc.Front, -0.04f, 0.28f) },
            { 0x2EE26C5E8C76C564UL, new SeamFit(0.011f, 0.021f, Arc.Front, -0.04f, 0.28f) },
            { 0x31F07F78F1D98E52UL, new SeamFit(0.011f, 0.021f, Arc.Front, -0.04f, 0.28f) },
            { 0x32A0D78A7D99BFFCUL, new SeamFit(0.011f, 0.021f, Arc.Front, -0.04f, 0.28f) },
            { 0x35086BB3D49F2B47UL, new SeamFit(0.027f, 0.03f, Arc.Side, 0.83f, 1f) },
            { 0x3A3EF3363793EED7UL, new SeamFit(0.011f, 0.021f) },
            { 0x3F55CB550F0BBCB9UL, new SeamFit(0.027f, 0.03f, Arc.Side, 0.83f, 1f) },
            { 0x470F6702C06AAF6CUL, new SeamFit(0.027f, 0.03f, Arc.Side, 0.83f, 1f) },
            { 0x4E7D889DBAEE3170UL, new SeamFit(0.019f, 0.021f, Arc.Upper, 0.02f, 0.19f) },
            { 0x4F56B7BEE398542CUL, new SeamFit(0.011f, 0.043f, Arc.Side, 0.69f, 0.95f) },
            { 0x51800AF68635F528UL, new SeamFit(0.011f, 0.021f) },
            { 0x524DFD2E3E5EE921UL, new SeamFit(0.027f, 0.03f, Arc.Side, 0.83f, 1f) },
            { 0x59854866901B243DUL, new SeamFit(0.011f, 0.021f) },
            { 0x5D0BDDB8F07F22D7UL, new SeamFit(0.011f, 0.021f, Arc.Front, -0.04f, 0.28f) },
            { 0x60BD4D8469A00C01UL, new SeamFit(0.011f, 0.021f) },
            { 0x6BAB9F8A20189029UL, new SeamFit(0.011f, 0.021f, Arc.Front, -0.04f, 0.28f) },
            { 0x7F346B715AE5C7FCUL, new SeamFit(0.011f, 0.021f) },
            { 0x81062EB9841B4140UL, new SeamFit(0.011f, 0.021f, Arc.Back, 0.04f, 0.32f) },
            { 0x82ED0B5EA377BA83UL, new SeamFit(0.027f, 0.03f, Arc.Side, 0.83f, 1f) },
            { 0x839F97983BFBF02CUL, new SeamFit(0.011f, 0.021f, Arc.Front, -0.04f, 0.28f) },
            { 0x83F8552F13D8E2C1UL, new SeamFit(0.011f, 0.021f) },
            { 0x85A8B47985C60631UL, new SeamFit(0.011f, 0.021f, Arc.Front, -0.04f, 0.28f) },
            { 0x864FEAC5B3EE8164UL, new SeamFit(0.032f, 0.038f, Arc.Front, 0.03f, 0.4f) },
            { 0x87654974C641623EUL, new SeamFit(0.029f, 0.03f) },
            { 0x8CDCE9259754350CUL, new SeamFit(0.027f, 0.03f, Arc.Side, 0.83f, 1f) },
            { 0x8F7CC503F38AB0DFUL, new SeamFit(0.011f, 0.021f) },
            { 0x9397624CBCCB8650UL, new SeamFit(0.011f, 0.021f) },
            { 0x9F9773ABB1445D72UL, new SeamFit(0.027f, 0.03f, Arc.Side, 0.83f, 1f) },
            { 0xA0E0DEE897950290UL, new SeamFit(0.025f, 0f, Arc.Lower, 0f, 0.18f) },
            { 0xA1F68694A8F29974UL, new SeamFit(0.011f, 0.021f) },
            { 0xA4CF4B37C0FADE01UL, new SeamFit(0.011f, 0.021f) },
            { 0xA6A891DD243094D9UL, new SeamFit(0.011f, 0.021f, Arc.Front, -0.04f, 0.28f) },
            { 0xAC996E3073FDD3A1UL, new SeamFit(0.011f, 0.021f) },
            { 0xAEFC3397BED04A5FUL, new SeamFit(0.011f, 0.021f) },
            { 0xB573DEB3F588D10BUL, new SeamFit(0.011f, 0.021f) },
            { 0xBA4135E6A35F8350UL, new SeamFit(0.027f, 0.03f, Arc.Side, 0.83f, 1f) },
            { 0xBBC4C7B9B92DA5BCUL, new SeamFit(0.027f, 0.03f, Arc.Side, 0.83f, 1f) },
            { 0xC3026F5154B61911UL, new SeamFit(0.011f, 0.021f, Arc.Front, -0.04f, 0.28f) },
            { 0xCB6A73D35470CEA5UL, new SeamFit(0.027f, 0.03f, Arc.Side, 0.83f, 1f) },
            { 0xCC6A3D760A9BA0E0UL, new SeamFit(0.011f, 0.021f, Arc.Front, -0.04f, 0.28f) },
            { 0xD1B1286BC6FDA705UL, new SeamFit(0.011f, 0.043f, Arc.Side, 0.69f, 0.95f) },
            { 0xD237B9D9DED31813UL, new SeamFit(0.011f, 0.021f, Arc.Front, -0.04f, 0.28f) },
            { 0xD4B32AD38720EA08UL, new SeamFit(0.011f, 0.021f) },
            { 0xDD14376EE0A19484UL, new SeamFit(0.011f, 0.021f) },
            { 0xE61A0C7A12A9D56FUL, new SeamFit(0.011f, 0.021f, Arc.Front, -0.04f, 0.28f) },
            { 0xF0E63DDFE7A6BF37UL, new SeamFit(0.011f, 0.021f) },
            { 0xF38E7485207DF799UL, new SeamFit(0.019f, 0.024f) },
            { 0xF89D1A603C03B210UL, new SeamFit(0.011f, 0.021f, Arc.Front, -0.04f, 0.28f) },
            { 0xFAB83AD2F13581AEUL, new SeamFit(0.011f, 0.021f, Arc.Front, -0.04f, 0.28f) },
            { 0xFC159A2FF7F7E5A8UL, new SeamFit(0.011f, 0.043f, Arc.Side, 0.69f, 0.95f) },
            { 0xFD78C5AFDBE8E45AUL, new SeamFit(0.011f, 0.021f, Arc.Front, -0.04f, 0.28f) },
        };
    }
}