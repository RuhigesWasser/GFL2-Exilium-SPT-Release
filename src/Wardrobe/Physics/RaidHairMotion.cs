// Portions adapted from KawaiiPhysics, copyright (c) 2019-2026 pafuhana1213.
// See licenses/KawaiiPhysics.txt for the MIT terms.

using System;
using UnityEngine;

namespace Gfl2.Destroyer
{
    internal sealed partial class KawaiiPhysicsSolver
    {
        // Only hair with a head attachment uses the moving reference frame.
        // The same solver groups can also contain ears, bows or other accessories.
        private struct HairMotion
        {
            internal bool Strand, Nape;
            internal float Flex, Travel, Length, Cone, Drift, Hang, ContactCone, SafeCone, Decay, Pull;
            internal Vector3 Reference, World, Velocity, SmoothDrive, Delta, Prior, Transport, Previous;
        }

        private HairMotion[] strands;
        private int[] strandIds;
        private int hairHead = -1;
        private Quaternion hairBasis;
        private Matrix4x4 hairHeadBind;
        private bool liveStrands, freshStrands;
        private double lastStrandTime;
        private float trailing;
        private Vector3 hairOrigin, airTilt;

        private static bool HairName(string name, bool fringeCloth)
        {
            if (string.IsNullOrEmpty(name)) return false;
            // Faelynn's strands by the cheeks carry the original Cloth_*010 names.
            if (fringeCloth && (name == "Cloth_L010" || name == "Cloth_R010")) return true;
            return name.IndexOf("Hair", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   name.IndexOf("Bang", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   name.IndexOf("Braid", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   name.IndexOf("Ponytail", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   name.IndexOf("Twintail", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   name.IndexOf("Fringe", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   name.IndexOf("Ahoge", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        internal void ConfigureStrands(SourceBone[] source, int head)
        {
            if (head < 0 || bones.Length == 0) return;
            bool fringeCloth = Array.Exists(source, b => b.Name == "Bangs_R010") &&
                               Array.Exists(source, b => b.Name == "Ear_R01");
            var list = new System.Collections.Generic.List<int>();
            var arcs = new HairMotion[bones.Length];
            for (int i = 0; i < bones.Length; i++)
            {
                ref var b = ref bones[i];
                if (b.Group != BoneGroup.SideHair && b.Group != BoneGroup.BackHair) continue;
                ref var a = ref arcs[i];
                if (b.ParentIndex < 0)
                {
                    if (b.ProxyIndex < 0 || !HairName(source[b.ProxyIndex].Name, fringeCloth)) continue;
                    int n = b.ProxyIndex;
                    for (int j = 0; n >= 0 && j < source.Length && n != head; ++j) n = source[n].Parent;
                    if (n != head) continue;
                    a.Strand = true;
                    Vector3 at = (Vector3)source[b.ProxyIndex].EffectiveRest.GetColumn(3) -
                        (Vector3)source[head].EffectiveRest.GetColumn(3);
                    a.Nape = at.y < .055f && at.z < -.015f && Mathf.Abs(at.x) < .084f;
                    list.Add(i);
                    continue;
                }
                if (!arcs[b.ParentIndex].Strand) continue;
                a.Strand = true;
                a.Length = arcs[b.ParentIndex].Length + b.BoneLength;
                a.Nape = arcs[b.ParentIndex].Nape && a.Length < .135f;
                float u = Mathf.InverseLerp(.075f, .42f, a.Length);
                a.Flex = u * u * (3f - 2f * u);
                a.Travel = Mathf.Lerp(.040f, .166f, a.Flex);
                a.Decay = Mathf.Exp(-Mathf.Lerp(35f, 24f, a.Flex) * FixedDt);
                a.Pull = 1f - Mathf.Exp(-Mathf.Lerp(24f, 14.5f, a.Flex) * FixedDt);
                a.SafeCone = b.LimitAngle > .6f ? 2f * Mathf.Sin(b.LimitAngle * .42f * Mathf.Deg2Rad) : 2f;
                a.Cone = 2f * Mathf.Sin(Mathf.Lerp(12f, 59f, a.Flex) * .5f * Mathf.Deg2Rad);
                // Low roots at the nape have to clear a collar when the head turns.
                // Their wider contact arc must not spread to the forehead.
                if (a.Nape) a.Cone = Mathf.Max(a.Cone, .352f);
                a.ContactCone = Mathf.Min(1.27f, a.Cone + (a.Nape ? .154f : .048f) + .46f * a.Flex);
                a.Drift = Mathf.Lerp(.090f, .215f, a.Flex);
                float below = !b.IsDummy && b.ProxyIndex >= 0
                    ? source[head].EffectiveRest.m13 - source[b.ProxyIndex].EffectiveRest.m13
                    : .14f;
                // Preserve the cut and crown. Longer hair hangs progressively under gravity.
                float fall = Mathf.InverseLerp(.105f, .325f, a.Length) * Mathf.InverseLerp(-.064f, .095f, below);
                a.Hang = fall * (b.Group == BoneGroup.BackHair ? .82f : .34f);
                a.Travel *= 1f - .33f * a.Hang;
                list.Add(i);
            }
            if (list.Count == 0) return;
            hairHead = head;
            hairHeadBind = source[head].EffectiveBind;
            strandIds = list.ToArray();
            strands = arcs;
        }

        private bool UsesStrand(int i) => liveStrands && strands[i].Strand;

        // Transport the previous deflection in the moving head frame. A change of
        // stance is a change of reference pose, not a 50 cm impact on the hair.
        private void BeginStrandFrame(Transform holder, Transform[] proxy, bool enable, bool discontinuity, bool carryOnly = false)
        {
            if (!enable || strands == null || !SecondaryPhysics.RestrainedHair ||
                proxy[hairHead] == null || !Rendering.RaidWorldReady.IsBattleRaid)
            {
                liveStrands = false;
                return;
            }
            double now = Time.unscaledTimeAsDouble;
            float dt = (float)(now - lastStrandTime);
            freshStrands = discontinuity || !liveStrands || dt > .14f || dt < 0f;
            liveStrands = true;
            lastStrandTime = now;
            float strandDt = Mathf.Clamp(dt, .001f, .05f);
            var toWorld = holder.localToWorldMatrix;
            var toLocal = holder.worldToLocalMatrix;
            Quaternion local = Quaternion.Inverse(holder.rotation) * proxy[hairHead].rotation;
            Quaternion carry = freshStrands ? Quaternion.identity : local * Quaternion.Inverse(hairBasis);
            hairBasis = local;
            // The apparent down direction tilts away from the direction of travel.
            // Only sustained planar velocity reaches the hanging lengths. A single
            // crouch, jump or aim adjustment cannot briefly produce a strong wind.
            Vector3 origin = holder.position;
            if (freshStrands) airTilt = Vector3.zero;
            else if (dt > .0001f)
            {
                Vector3 travel = origin - hairOrigin;
                travel.y = 0f;
                Vector3 wind = Vector3.ClampMagnitude(travel * (.054f / dt), .32f);
                airTilt += (wind - airTilt) * (1f - Mathf.Exp(-8.5f * strandDt));
            }
            hairOrigin = origin;
            Vector3 up = (toLocal * proxy[hairHead].localToWorldMatrix * hairHeadBind).MultiplyVector(Vector3.up);
            Quaternion drape = up.sqrMagnitude > 1e-6f
                ? Quaternion.RotateTowards(Quaternion.identity,
                    Quaternion.FromToRotation(up, holder.InverseTransformDirection(Vector3.up + airTilt)), 62f)
                : Quaternion.identity;
            float blend = 1f - Mathf.Exp(-14f * strandDt);
            float invDt = 1f / strandDt;
            for (int k = 0; k < strandIds.Length; k++)
            {
                int i = strandIds[k];
                ref var b = ref bones[i];
                ref var a = ref strands[i];
                a.Previous = b.Location;
                Vector3 pose = b.RawPoseLocation;
                if (b.ParentIndex >= 0)
                {
                    ref var parent = ref bones[b.ParentIndex];
                    Vector3 link = pose - parent.RawPoseLocation;
                    Vector3 hung = a.Hang > 0f ? Quaternion.LerpUnclamped(Quaternion.identity, drape, a.Hang) * link : link;
                    pose = strands[b.ParentIndex].Reference + hung;
                    if (!carryOnly) b.PoseLocation += pose - b.RawPoseLocation;
                }
                Vector3 world = toWorld.MultiplyPoint3x4(pose);
                Vector3 move = world - a.World;
                if (freshStrands)
                {
                    a.Delta = a.SmoothDrive = a.Velocity = a.Prior = Vector3.zero;
                    b.Location = b.PrevLocation = pose;
                }
                else
                {
                    a.Prior = carry * (b.Location - a.Reference);
                    a.Velocity = carry * a.Velocity;
                    b.Location = pose + a.Prior;
                    b.PrevLocation = b.Location - a.Velocity * strandDt;
                    if (move.sqrMagnitude > .16f)
                    {
                        a.Delta = a.SmoothDrive = Vector3.zero;
                    }
                    else if (dt >= .0001f)
                    {
                        Vector3 drive = Vector3.ClampMagnitude(move * invDt, 9f);
                        Vector3 surge = drive - a.SmoothDrive;
                        a.SmoothDrive += surge * blend;
                        // Mild drag at sustained speed, stronger response to onset and braking.
                        a.Delta = -toLocal.MultiplyVector(Vector3.ClampMagnitude(surge + .11f * drive, 4.6f));
                    }
                }
                a.Transport = b.Location;
                a.Reference = pose;
                a.World = world;
            }
        }

        private void IntegrateHair(int i, float dt, Vector3 gravity)
        {
            ref var b = ref bones[i];
            ref var a = ref strands[i];
            float keep = a.Decay, pull = a.Pull, travel = a.Travel;
            if (dt != FixedDt)
            {
                keep = Mathf.Exp(-(35f - 11f * a.Flex) * dt);
                pull = 1f - Mathf.Exp(-(24f - 9.5f * a.Flex) * dt);
                travel *= (1f - keep) / (1f - a.Decay);
            }
            Vector3 v = a.Velocity * keep + a.Delta * travel;
            v += gravity * ((.14f + .34f * a.Flex) * dt);
            b.PrevLocation = b.Location;
            b.Location += v * dt;
            b.Location += (b.SafePoseLocation - b.Location) * pull;
        }

        private static Vector3 CapLink(Vector3 link, Vector3 rest, float len, float chord)
        {
            if (len < .0001f || rest.sqrMagnitude < 1e-10f) return link;
            float q = link.sqrMagnitude;
            Vector3 home = rest / Mathf.Sqrt(rest.sqrMagnitude);
            Vector3 trial = q > 1e-10f ? link / Mathf.Sqrt(q) : home;
            float dot = Vector3.Dot(trial, home);
            float c = 1f - .5f * chord * chord;
            if (dot < c)
            {
                // Keep a stable direction even when a contact has pushed almost backwards.
                Vector3 tangent = trial - dot * home;
                trial = tangent.sqrMagnitude > 1e-9f
                    ? home * c + tangent.normalized * Mathf.Sqrt(Mathf.Max(0f, 1f - c * c)) : home;
            }
            return trial * len;
        }

        // The coat uses a broad support plane. Only use the part behind the
        // upper body for hair. An infinite plane also catches locks above the ears.
        private void BackSupport(int i, ref Vector3 point)
        {
            ref var b = ref bones[i];
            if ((b.ColliderMask & LayerBackPlane) == 0u || (planeLayerMask & LayerBackPlane) == 0u) return;
            for (int j = 0; j < fastPlaneCount; ++j)
            {
                ref var plane = ref fastPlanes[j];
                if (plane.LayerBit != LayerBackPlane) continue;
                Vector3 d = point - plane.Point;
                float up = Vector3.Dot(d, torsoUp);
                float side = Mathf.Abs(Vector3.Dot(d, torsoRight));
                // A skinned lock extends a little past its centreline. Allow for its
                // thickness where the cut falls directly across the back.
                float need = b.Radius + .027f * strands[i].Hang - Vector3.Dot(d, plane.Normal);
                if (need <= 0f || up > .18f || up < -.70f || side > .25f) continue;
                float amount = Mathf.InverseLerp(.18f, .08f, up) * Mathf.InverseLerp(-.70f, -.50f, up)
                    * Mathf.InverseLerp(.25f, .155f, side);
                point += plane.Normal * (Mathf.Min(need, .12f) * amount);
            }
        }

        private void BeginStrandStep(float dt)
        {
            if (liveStrands) trailing = Mathf.Exp(-13.5f * dt);
        }

        private void GuardHairTarget(int i, ref Vector3 target)
        {
            ref var b = ref bones[i];
            ref var p = ref bones[b.ParentIndex];
            BackSupport(i, ref target);
            target = p.SafePoseLocation + CapLink(target - p.SafePoseLocation,
                strands[i].Reference - strands[b.ParentIndex].Reference, b.BoneLength, strands[i].Cone);
        }

        private void FinishHair(int i, float dt, bool settle)
        {
            ref var b = ref bones[i];
            ref var p = ref bones[b.ParentIndex];
            ref var a = ref strands[i];
            BackSupport(i, ref b.Location);
            Vector3 link = a.Reference - strands[b.ParentIndex].Reference;
            float len = b.BoneLength;
            Vector3 target = CapLink(b.Location - p.Location, link, len, a.Cone);
            if (!settle && !freshStrands)
            {
                Vector3 old = link + a.Prior - strands[b.ParentIndex].Prior;
                if (a.Hang > 0f)
                {
                    // Leave part of the distal strand behind on quick head motions.
                    // Filter directions, not positions, so lengths remain exact.
                    Vector3 previous = a.Previous - strands[b.ParentIndex].Previous;
                    float lag = a.Hang * trailing;
                    if (Vector3.Dot(previous, link) > 0f)
                        target = Vector3.LerpUnclamped(target, previous, lag);
                }
                float f = Mathf.Clamp(dt * 60f, .12f, 3f);
                target = CapLink(target, old, len, a.Drift * f);
                target = CapLink(target, link, len, a.Cone);
            }
            // A swing cap is not an obstacle. Reproject any residual intersection
            // using the nearest normal rather than flipping to the far side of an arm.
            Vector3 point = p.Location + target;
            uint mask = b.ColliderMask & ~LayerBackPlane;
            if (mask != 0u)
            {
                Vector3 outside = point;
                ResolvePointCollisions(ref outside, point, b.Radius, mask, Vector3.zero, Vector3.zero,
                    b.MaxLegClearance, b.MaxTorsoClearance, b.LayerShellBias, b.MaxFaceClearance, b.MaxAbdomenClearance);
                BackSupport(i, ref outside);
                Vector3 correction = outside - point;
                if (correction.sqrMagnitude > .00000025f)
                {
                    Vector3 projected = target + Vector3.ClampMagnitude(correction, len * .52f);
                    target = CapLink(projected, link, len, a.ContactCone);
                    hadContact[i] = true;
                }
            }
            b.Location = p.Location + target;
            if (settle || freshStrands) a.Velocity = Vector3.zero;
            else
            {
                float limit = .33f + 1.43f * a.Flex;
                Vector3 v = (b.Location - a.Transport) / Mathf.Max(.001f, dt);
                a.Velocity = Vector3.ClampMagnitude(v, limit) * (hadContact[i] ? .18f : .91f);
            }
            b.PrevLocation = b.Location - a.Velocity * dt;
        }
    }
}
