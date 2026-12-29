// Portions adapted from KawaiiPhysics, copyright (c) 2019-2026 pafuhana1213.
// See licenses/KawaiiPhysics.txt for the MIT terms.

using UnityEngine;

namespace Gfl2.Destroyer
{
    internal sealed partial class KawaiiPhysicsSolver
    {
        private Vector3 drapeRight, drapeUp, drapeForward;
        private bool hasDrapeFrame, useDrapeFrame, hasLegacyPanels, hasFittedPanels;
        private float drapeSwing;
        private Vector3 drapeVelocity, drapeImpulse;
        private bool haveVelocity;

        // Translate a change of velocity once. A garment moving with a character
        // at constant speed should not receive the same acceleration every tick.
        private void UpdateDrapeVelocity(Transform holder, Vector3 actualDelta, float dt, bool reset)
        {
            drapeImpulse = Vector3.zero;
            if (reset || !useDrapeFrame || !hasFittedPanels || dt < .0001f)
            {
                haveVelocity = false;
                return;
            }
            Vector3 velocity = Vector3.ClampMagnitude(actualDelta / dt, 8f);
            if (haveVelocity)
            {
                Vector3 acceleration = velocity - drapeVelocity;
                drapeImpulse = holder.InverseTransformVector(Vector3.ClampMagnitude(acceleration, 4.2f)) * FixedDt;
                drapeVelocity += acceleration * (1f - Mathf.Exp(-18f * dt));
            }
            else drapeVelocity = velocity;
            haveVelocity = true;
        }

        private float measuredThigh, measuredCalf;
        private DrapeSupport[] supports;
        private struct SeatSupport
        {
            internal int Index;
            internal float Weight, Padding;
            internal Vector3 Rest;
        }

        private SeatSupport[] seat;
        private struct DrapeSupport
        {
            internal int Index;
            internal float Height, Weight, Fold;
            internal Vector3 Rest, Origin, Axis, Normal;
            internal float Radius, Span;
        }

        private Matrix4x4 drapeSkin;
        private struct WaistPoint
        {
            internal int Index;
            internal Vector3 Rest;
            internal float Weight;
        }

        private WaistPoint[] waistPoints = System.Array.Empty<WaistPoint>();
        internal void ConfigureWaist(SourceBone[] source, int pelvis, int spine, int spine2, int chest, float hipY, BodySurfaceProfile surface)
        {
            // Retain the sewn upper edge. Below the belt, a long lever parented to an upper
            // spine joint otherwise swings the entire back panel through the actor on a lean.
            if (pelvis < 0 || pelvis >= source.Length)
                return;
            // Sparse secondary chains can belong to the same panel, but a waist
            // pivot alone is insufficient evidence for an entirely separate coat.
            bool fittedGrid = false;
            for (int k = 0; k < source.Length; k++)
                if (source[k].FittedPanel) { fittedGrid = true; break; }
            var points = new System.Collections.Generic.List<WaistPoint>();
            for (int i = 0; i < bones.Length; i++)
            {
                ref var b = ref bones[i];
                if (b.Group != BoneGroup.LowerCloth || b.ParentIndex < 0)
                    continue;
                int head = b.ParentIndex;
                while (bones[head].ParentIndex >= 0)
                    head = bones[head].ParentIndex;
                int root = bones[head].ProxyIndex;
                if (root < 0)
                    continue;
                int owner = source[root].Parent;
                b.FittedPanel = source[root].FittedPanel;
                b.FlaredPanel = b.IsDenseCloth && source[root].FlaredPanel;
                if (fittedGrid && !b.IsDenseCloth && owner >= 0 && (owner == pelvis || owner == spine))
                {
                    Vector3 v = (Vector3)source[root].EffectiveRest.GetColumn(3) - (Vector3)source[pelvis].EffectiveRest.GetColumn(3);
                    b.FittedPanel = v.y < .135f && v.x * v.x + v.z * v.z < .038f;
                }

                if (!b.FittedPanel)
                {
                    hasLegacyPanels = true;
                    continue;
                }

                hasFittedPanels = true;
                if (owner < 0 || owner == pelvis || (owner != spine && owner != spine2 && owner != chest))
                    continue;
                if (source[root].EffectiveRest.m13 - hipY > .160f || !b.IsDenseCloth)
                    continue;
                Vector3 rest;
                if (b.IsDummy)
                {
                    int parent = bones[b.ParentIndex].ProxyIndex;
                    if (parent < 0)
                        continue;
                    Matrix4x4 basis = source[parent].EffectiveRest;
                    rest = (Vector3)basis.GetColumn(3) + basis.rotation * b.LocalTipOffset;
                }
                else
                    rest = source[b.ProxyIndex].EffectiveRest.GetColumn(3);
                float blendY = Mathf.Min(hipY + .060f, source[root].EffectiveRest.m13);
                float blend = 1f - SmoothRange(Mathf.Min(hipY - .049f, blendY - .088f), blendY, rest.y);
                if (blend > .0001f)
                {
                    points.Add(new WaistPoint { Index = i, Rest = rest, Weight = blend });
                }
            }

            waistPoints = points.ToArray();
            measuredThigh = Mathf.Clamp(surface.ThighRadius, .065f, .108f);
            measuredCalf = Mathf.Clamp(surface.CalfRadius, .046f, .082f);
            var list = new System.Collections.Generic.List<DrapeSupport>();
            var back = new System.Collections.Generic.List<SeatSupport>();
            float seatRadius = Mathf.Clamp(surface.GluteBackExtent, .098f, .165f);
            Vector3 center = source[pelvis].EffectiveRest.GetColumn(3);
            for (int i = 0; i < bones.Length; i++)
            {
                ref var b = ref bones[i];
                if (!b.FittedPanel || b.Group != BoneGroup.LowerCloth || b.ParentIndex < 0 || !b.IsDenseCloth || b.ProxyIndex < 0 || b.IsDummy || (b.ColliderMask & LayerLegs) == 0)
                    continue;
                Vector3 pt = source[b.ProxyIndex].EffectiveRest.GetColumn(3);
                Vector3 local = pt - center;
                float across = SmoothRange(.12f, .68f, -b.RestOutwardDir.z);
                float coverage = across * SmoothRange(-.196f, -.096f, local.y) * (1f - SmoothRange(.043f, .106f, local.y));
                if (coverage > .002f && !source[b.ProxyIndex].SewnWaist)
                {
                    float normalizedY = (local.y + .022f) / (seatRadius * 1.28f);
                    float thickness = seatRadius * Mathf.Sqrt(Mathf.Max(0, 1f - normalizedY * normalizedY));
                    float outer = Mathf.Max(0, Mathf.Abs(local.x) - .035f);
                    float depth = Mathf.Sqrt(Mathf.Max(0, thickness * thickness - outer * outer * .66f));
                    float padding = Mathf.Clamp(depth + .010f + local.z, .003f, .024f);
                    back.Add(new SeatSupport { Index = i, Rest = pt, Weight = coverage, Padding = padding });
                }

                if (pt.y > hipY + .025f || b.RestOutwardDir.sqrMagnitude < .25f)
                    continue;
                list.Add(new DrapeSupport { Index = i, Rest = pt, Height = hipY - pt.y, Fold = source[b.ProxyIndex].InnerFold });
            }

            supports = list.ToArray();
            previousDrape = new Vector3[supports.Length];
            seat = back.ToArray();
            CachePanelEdges(source, hipY);
            BuildPassiveMap(source);
            ConfigureHipContacts(source, pelvis, spine, spine2, hipY);
        }

        internal void SetDrapeFrame(Matrix4x4 rootSkin)
        {
            if (legPrePartTargets.Length == 0)
                return;
            drapeSkin = rootSkin;
            drapeUp = rootSkin.MultiplyVector(Vector3.up).normalized;
            drapeRight = rootSkin.MultiplyVector(Vector3.right).normalized;
            drapeForward = Vector3.Cross(drapeRight, drapeUp).normalized;
            hasDrapeFrame = drapeForward.sqrMagnitude > .9f && legHipL >= 0 && legHipR >= 0 && legKneeL >= 0 && legKneeR >= 0;
        }

        private struct LegGuide
        {
            internal Vector3 Hip, Motion, Axis, Knee, Shin;
            internal Quaternion Swing, ShinSwing;
            internal float Flex, Length, Radius, SideTravel, Lift, Angle, ShinAngle, ThighSpan, CalfSpan;
        }

        private LegGuide LegAt(Transform holder, Transform[] proxy, int hip, int knee, int ankle, Vector3 rest)
        {
            Vector3 origin = holder.InverseTransformPoint(proxy[hip].position);
            Vector3 end = holder.InverseTransformPoint(proxy[knee].position);
            Vector3 span = end - origin;
            Vector3 axis = span.normalized;
            Vector3 basis = drapeRight * rest.x + drapeUp * rest.y + drapeForward * rest.z;
            Vector3 diff = axis - basis;
            Vector3 travel = diff - drapeUp * Vector3.Dot(diff, drapeUp);
            Vector3 shin = ankle >= 0 ? holder.InverseTransformPoint(proxy[ankle].position) - end : Vector3.down;
            float f = Vector3.Dot(span, drapeForward);
            float y = -Vector3.Dot(span, drapeUp);
            float angle = Mathf.Atan2(f, y);
            float shinAngle = Mathf.Atan2(Vector3.Dot(shin, drapeForward), -Vector3.Dot(shin, drapeUp));
            float lift = SmoothRange(.54f, 1.46f, angle) * SmoothRange(.02f, .22f, f);
            return new LegGuide
            {
                Hip = origin,
                Motion = travel.normalized,
                Axis = axis,
                Knee = end,
                Shin = shin.normalized,
                ThighSpan = span.magnitude,
                CalfSpan = shin.magnitude,
                ShinSwing = Quaternion.FromToRotation(-drapeUp, shin.normalized),
                Swing = Quaternion.FromToRotation(basis, axis),
                Flex = diff.magnitude,
                Length = Mathf.Sqrt(f * f + y * y),
                SideTravel = Vector3.Dot(span, drapeRight),
                Radius = Mathf.Clamp(span.magnitude * .219f, .061f, .119f),
                Angle = angle,
                Lift = lift,
                ShinAngle = Mathf.Max(-.20f, Mathf.Min(shinAngle, angle))
            };
        }

        private static float SmoothRange(float from, float to, float value)
        {
            float t = Mathf.Clamp01((value - from) / (to - from));
            return t * t * (3f - 2f * t);
        }

        private struct BendContact
        {
            internal float Weight;
            internal Vector3 Target;
        }

        private BendContact[] bendContacts;
        private bool hasBend;
        private float FrontContact(in LegGuide leg, Vector3 relative, Vector3 radial)
        {
            if (leg.Lift <= 0)
                return 0;
            float sideDistance = Mathf.Abs(Vector3.Dot(relative, drapeRight));
            float near = 1f - SmoothRange(.70f * leg.Radius, 2.05f * leg.Radius, sideDistance);
            return leg.Lift * near * SmoothRange(.04f, .56f, radial.z);
        }

        private Vector3 KneeLine(in LegGuide leg, Vector3 relative, float below)
        {
            // Continue the front strip around the knee along its tangent. Rotating the
            // entire length about the hip makes a long hem project past the foot.
            float radius = Mathf.Clamp(Vector3.Dot(relative, drapeForward), leg.Radius * 1.08f, leg.Radius * 1.56f);
            float angle = leg.Angle;
            float along = Mathf.Max(0f, below + leg.Radius * 1.12f * leg.Lift);
            float excess = Mathf.Max(0f, along - leg.Length);
            float sweep = Mathf.Clamp(excess / radius, 0f, Mathf.Max(0f, angle - leg.ShinAngle));
            float tail = Mathf.Max(0f, excess - sweep * radius);
            float x = Vector3.Dot(relative, drapeRight) + leg.SideTravel * Mathf.Clamp01(along / Mathf.Max(.01f, leg.Length)) * .65f;
            float z = Mathf.Min(along, leg.Length) * Mathf.Sin(angle) + radius * Mathf.Cos(angle - sweep) + tail * Mathf.Sin(leg.ShinAngle);
            float y = -Mathf.Min(along, leg.Length) * Mathf.Cos(angle) + radius * Mathf.Sin(angle - sweep) - tail * Mathf.Cos(leg.ShinAngle);
            return leg.Hip + drapeRight * x + drapeUp * y + drapeForward * z;
        }

        private void ApplyDrapeTargets(Transform holder, Transform[] proxy)
        {
            for (int i = 0; i < waistPoints.Length; i++)
            {
                ref var anchor = ref waistPoints[i];
                ref var b = ref bones[anchor.Index];
                b.PoseLocation = Vector3.LerpUnclamped(b.RawPoseLocation, drapeSkin.MultiplyPoint3x4(anchor.Rest), anchor.Weight);
            }

            LegGuide l = LegAt(holder, proxy, legHipL, legKneeL, legAnkleL, restThighDirL);
            LegGuide r = LegAt(holder, proxy, legHipR, legKneeR, legAnkleR, restThighDirR);
            leftGuide = l;
            rightGuide = r;
            float motion = Mathf.Max(l.Flex, r.Flex);
            float stride = SmoothRange(.20f, .94f, motion);
            drapeSwing = .66f * stride;
            hasBend = l.Lift > 0f || r.Lift > 0f;
            if (supports != null)
                PrepareSupports(l, r);
            if (!hasFittedPanels || motion < .001f)
            {
                hasBend = false;
                return;
            }

            for (int t = 0; t < legPrePartTargets.Length; t++)
            {
                ref var b = ref bones[legPrePartTargets[t]];
                if (hasBend)
                    bendContacts[t].Weight = 0f;
                if (!b.FittedPanel)
                    continue;
                Vector3 radial = b.RestOutwardDir;
                if (radial.sqrMagnitude < .25f)
                    continue;
                Vector3 outward = drapeRight * radial.x + drapeForward * radial.z;
                float cL = Mathf.Clamp01((.55f - radial.x) / .65f) * SmoothRange(-.14f, .64f, Vector3.Dot(outward, l.Motion));
                float cR = Mathf.Clamp01((.55f + radial.x) / .65f) * SmoothRange(-.14f, .64f, Vector3.Dot(outward, r.Motion));
                float wl = cL * l.Flex, wr = cR * r.Flex;
                float w = wl + wr;
                if (w < .0001f)
                    continue;
                Vector3 dl = b.PoseLocation - l.Hip;
                Vector3 dr = b.PoseLocation - r.Hip;
                float below = -Vector3.Dot((dl + dr) * .5f, drapeUp);
                if (below <= -.015f)
                    continue;
                float follow = SmoothRange(-.015f, .096f, below) * Mathf.Lerp(.67f, .88f, stride);
                follow *= 1f - .55f * SmoothRange(.40f, .90f, radial.z) * (1f - SmoothRange(.03f, .66f, stride));
                float pastKnee = Mathf.Max(0f, below - Mathf.Max(l.Length, r.Length));
                follow *= 1f - .64f * SmoothRange(.0f, .42f, pastKnee);
                Vector3 delta = ((l.Swing * dl - dl) * (wl * cL) + (r.Swing * dr - dr) * (wr * cR)) / w;
                b.PoseLocation += delta * follow;
                if (hasBend && b.IsDenseCloth)
                {
                    float al = FrontContact(l, dl, radial), ar = FrontContact(r, dr, radial);
                    float a = Mathf.Max(al, ar);
                    if (a < .001f)
                        continue;
                    float mix = ar * ar / (al * al + ar * ar);
                    Vector3 target = Vector3.LerpUnclamped(KneeLine(l, dl, below), KneeLine(r, dr, below), mix);
                    b.PoseLocation = Vector3.LerpUnclamped(b.PoseLocation, target, a);
                    bendContacts[t].Weight = a;
                    bendContacts[t].Target = target;
                }
            }
        }

        private void PrepareSupports(in LegGuide left, in LegGuide right)
        {
            // A panel can pass completely through a thigh between poses. Preserve the
            // original side of the limb, even after the closest capsule normal reverses.
            for (int i = 0; i < supports.Length; i++)
            {
                ref var point = ref supports[i];
                ref var b = ref bones[point.Index];
                Vector3 rest = drapeSkin.MultiplyPoint3x4(point.Rest);
                bool onRight = b.RestOutwardDir.x > 0f;
                ref readonly var leg = ref (onRight ? ref right : ref left);
                float h = point.Height;
                point.Weight = 0f;
                if (leg.ThighSpan < .01f || leg.CalfSpan < .01f)
                    continue;
                float along = Mathf.Clamp01(h / leg.ThighSpan);
                float outer = Vector3.Dot(rest - leg.Hip, drapeRight);
                outer = onRight ? Mathf.Max(0f, outer) : Mathf.Min(0f, outer);
                float front = Vector3.Dot(rest - leg.Hip, drapeForward) + .012f * along;
                Vector3 radial = drapeRight * outer + drapeForward * front;
                float radius = radial.magnitude;
                if (radius < .008f || radius > .235f)
                    continue;
                radial /= radius;
                bool calf = h > leg.ThighSpan + .045f && (leg.Lift < .28f || front < 0f);
                Vector3 normal = (calf ? leg.ShinSwing : leg.Swing) * radial;
                Vector3 axis = calf ? leg.Shin : leg.Axis;
                normal = Vector3.ProjectOnPlane(normal, axis).normalized;
                point.Origin = calf ? leg.Knee : leg.Hip;
                point.Normal = normal;
                point.Axis = axis;
                point.Span = calf ? leg.CalfSpan : leg.ThighSpan;
                float actual = calf ? measuredCalf : measuredThigh * (1f - .22f * along);
                float lower = Mathf.Min(b.MaxLegClearance + .004f, actual + .005f);
                float motion = SmoothRange(.20f, .72f, leg.Flex);
                point.Radius = Mathf.Lerp(lower, actual + .011f, motion);
                float longHem = SmoothRange(.63f, 1.05f, h / leg.ThighSpan);
                point.Radius += longHem * (point.Fold + .006f);
                float frontKnee = SmoothRange(.62f, .92f, h / leg.ThighSpan) * SmoothRange(.55f, .92f, b.RestOutwardDir.z);
                point.Radius += frontKnee * motion * .011f;
                point.Weight = SmoothRange(-.012f, .077f, h) * (1f - SmoothRange(.148f, .235f, radius));
            }
        }

        private struct PanelEdge
        {
            internal int A, B;
            internal float Fold, Rest;
            internal Vector3 Outward;
        }

        private PanelEdge[] panelEdges = System.Array.Empty<PanelEdge>();
        private LegGuide leftGuide, rightGuide;
        // Reuse connected pairs from the existing sheet grid. An edge can span
        // a knee even when the points at both ends are outside its collision volume.
        private void CachePanelEdges(SourceBone[] source, float hipY)
        {
            if (supports.Length == 0)
                return;
            var edges = new System.Collections.Generic.List<PanelEdge>();
            foreach (var pair in constraints)
            {
                ref var a = ref bones[pair.IndexA];
                ref var b = ref bones[pair.IndexB];
                if (a.IsDummy || b.IsDummy || !a.FittedPanel || !b.FittedPanel || !a.IsDenseCloth || !b.IsDenseCloth || a.LayerOrder != b.LayerOrder || pair.RestLength > .154f || a.ProxyIndex < 0 || b.ProxyIndex < 0)
                    continue;
                var sa = source[a.ProxyIndex];
                var sb = source[b.ProxyIndex];
                if (Mathf.Max(sa.EffectiveRest.m13, sb.EffectiveRest.m13) > hipY - .106f)
                    continue;
                Vector3 outward = (a.RestOutwardDir + b.RestOutwardDir).normalized;
                if (Mathf.Abs(outward.z) < .34f || !(sa.InnerFold > 0 || sb.InnerFold > 0 || Mathf.Min(sa.EffectiveRest.m13, sb.EffectiveRest.m13) < hipY - .26f))
                    continue;
                edges.Add(new PanelEdge { A = pair.IndexA, B = pair.IndexB, Rest = pair.RestLength, Outward = outward, Fold = (sa.InnerFold + sb.InnerFold) * .5f });
            }

            panelEdges = edges.ToArray();
        }

        private void SupportPanelEdges()
        {
            for (int i = 0; i < panelEdges.Length; i++)
            {
                ref var edge = ref panelEdges[i];
                ref var a = ref bones[edge.A];
                ref var b = ref bones[edge.B];
                Vector3 ab = b.Location - a.Location;
                float sq = ab.sqrMagnitude;
                if (sq < .001225f || (sq < edge.Rest * edge.Rest * 1.06f && drapeSwing < .12f))
                    continue;
                Vector3 centre = (a.Location + b.Location) * .5f;
                Vector3 normal = drapeRight * (edge.Outward.x * .36f) + drapeForward * edge.Outward.z;
                Vector3 push = Vector3.zero;
                float best = 0f;
                ProjectEdge(leftGuide, normal, edge, a.Location, ab, centre, sq, ref best, ref push);
                ProjectEdge(rightGuide, normal, edge, a.Location, ab, centre, sq, ref best, ref push);
                if (best < .00001f)
                    continue;
                push *= Mathf.Min(best, .034f) * .72f;
                a.Location += push;
                b.Location += push;
                a.PrevLocation += push;
                b.PrevLocation += push;
                hadContact[edge.A] = hadContact[edge.B] = true;
            }
        }

        private void ProjectEdge(in LegGuide leg, Vector3 normal, in PanelEdge edge, Vector3 start, Vector3 ab, Vector3 center, float lengthSq, ref float best, ref Vector3 push)
        {
            if (leg.ThighSpan < .01f || leg.CalfSpan < .01f)
                return;
            Vector3 down = center - leg.Knee;
            if (down.sqrMagnitude > .255f + .62f * lengthSq)
                return;
            for (int part = 0; part < 2; part++)
            {
                bool upper = part == 0;
                Vector3 axis = upper ? leg.Axis : leg.Shin;
                float span = upper ? leg.ThighSpan : leg.CalfSpan;
                Vector3 v = start - (upper ? leg.Hip : leg.Knee);
                float along = Vector3.Dot(v, axis), sweep = Vector3.Dot(ab, axis);
                float divisor = lengthSq - sweep * sweep;
                if (divisor < .00001f)
                    continue;
                float t = (along * sweep - Vector3.Dot(v, ab)) / divisor;
                if (t < -.12f || t > 1.12f)
                    continue;
                t = Mathf.Clamp01(t);
                float axial = along + t * sweep;
                if (axial < -.032f || axial > span + .032f)
                    continue;
                Vector3 offset = v + ab * t - axis * Mathf.Clamp(axial, 0f, span);
                float radius = upper ? measuredThigh * (1f - .19f * Mathf.Clamp01(axial / span)) : measuredCalf;
                radius += .011f + edge.Fold * .77f;
                float sq = offset.sqrMagnitude;
                if (sq >= radius * radius)
                    continue;
                Vector3 n = Vector3.ProjectOnPlane(normal, axis);
                if (n.sqrMagnitude < .02f)
                    continue;
                n.Normalize();
                float side = Vector3.Dot(offset, n);
                float crossSq = Mathf.Max(0f, sq - side * side);
                float reach = Mathf.Sqrt(Mathf.Max(0, radius * radius - crossSq));
                float depth = (reach - side) * Mathf.Lerp(.27f, 1f, SmoothRange(0, .16f, Mathf.Min(t, 1 - t)));
                if (depth > best)
                {
                    best = depth;
                    push = n;
                }
            }
        }

        private void GuardDrapeSides(bool atRest)
        {
            if (supports == null)
                return;
            for (int i = 0; i < supports.Length; i++)
            {
                ref var p = ref supports[i];
                if (p.Weight < .001f)
                    continue;
                ref var b = ref bones[p.Index];
                Vector3 d = (atRest ? b.PoseLocation : b.Location) - p.Origin;
                float t = Vector3.Dot(d, p.Axis);
                float excess = Mathf.Max(-t, t - p.Span);
                if (excess > p.Radius)
                    continue;
                float s = Vector3.Dot(d, p.Normal);
                float deficit = p.Radius - s;
                if (deficit <= 0f)
                    continue;
                Vector3 cross = d - p.Axis * t - p.Normal * s;
                float crossSq = cross.sqrMagnitude;
                // A narrow centre panel often clears a thigh to one side. Use the
                // remaining radius along its outward normal, rather than the full
                // capsule radius, unless a strong swing needs the side guard.
                if (b.RestOutwardDir.z > .42f && drapeSwing < .47f)
                {
                    float clearance = Mathf.Sqrt(Mathf.Max(0f, p.Radius * p.Radius - crossSq));
                    float soft = SmoothRange(.42f, .84f, b.RestOutwardDir.z) *
                        (1f - SmoothRange(.095f, .47f, drapeSwing));
                    deficit -= soft * (p.Radius - clearance);
                    if (deficit <= 0f) continue;
                }
                float gain = (1f - SmoothRange(.0064f, .0289f, crossSq)) * (1f - SmoothRange(.0f, p.Radius, excess));
                if (gain <= 0)
                    continue;
                Vector3 push = p.Normal * (gain * p.Weight * deficit);
                if (atRest)
                    b.PoseLocation += push;
                else
                {
                    b.Location += push;
                    b.PrevLocation += push;
                    hadContact[p.Index] = true;
                }
            }
        }

        private void GuardSeat(bool pose)
        {
            if (seat == null)
                return;
            for (int j = 0; j < seat.Length; j++)
            {
                ref var s = ref seat[j];
                ref var b = ref bones[s.Index];
                Vector3 off = (pose ? b.PoseLocation : b.Location) - drapeSkin.MultiplyPoint3x4(s.Rest);
                float into = Vector3.Dot(off, drapeForward) + s.Padding;
                float twist = Vector3.Dot(off, drapeRight);
                Vector3 push = -drapeForward * Mathf.Max(0f, into);
                float free = .006f + (1f - s.Weight) * .02f;
                push -= drapeRight * (twist - Mathf.Clamp(twist, -free, free));
                push *= s.Weight;
                if (pose)
                    b.PoseLocation += push;
                else if (push.sqrMagnitude > 1e-10f)
                {
                    b.Location += push;
                    b.PrevLocation += push;
                    hadContact[s.Index] = true;
                }
            }
        }

        private void LimitPanelStretch()
        {
            if (supports == null)
                return;
            // Share excess between adjacent movable rows before the forward length pass.
            for (int pass = 0; pass < 2; pass++)
            {
                bool reverse = pass == 0;
                for (int k = 0; k < supports.Length; k++)
                {
                    int i = reverse ? supports.Length - 1 - k : k;
                    int index = supports[i].Index;
                    ref var b = ref bones[index];
                    ref var parent = ref bones[b.ParentIndex];
                    Vector3 v = b.Location - parent.Location;
                    float sq = v.sqrMagnitude;
                    float target = b.BoneLength;
                    if (sq < 1e-10f || sq <= target * target * 1.2544f && sq >= target * target * .81f)
                        continue;
                    float length = Mathf.Sqrt(sq);
                    Vector3 push = v * (Mathf.Clamp(length, .90f * target, 1.12f * target) / length - 1f);
                    if (reverse && parent.ParentIndex >= 0)
                    {
                        push *= .5f;
                        parent.Location -= push;
                        parent.PrevLocation -= push;
                        hadContact[b.ParentIndex] = true;
                    }

                    b.Location += push;
                    b.PrevLocation += push;
                    hadContact[index] = true;
                }
            }
        }

        // Measure the driving pose separately from solver output: changes in contact
        // branch can otherwise feed a large velocity into the following fixed step.
        private Vector3 lastWaist, lastKneeL, lastKneeR, lastAnkleL, lastAnkleR, lastFacing, lastUp;
        private float quietSeconds, poseTravel;
        private bool hadPose;
        private Vector3[] previousDrape;
        private void TrackDrapePose(Transform holder, Transform[] proxy, float dt)
        {
            if (!useDrapeFrame || supports == null || supports.Length == 0)
            {
                hadPose = false;
                return;
            }

            Vector3 hip = (proxy[legHipL].position + proxy[legHipR].position) * .5f;
            Vector3 kl = proxy[legKneeL].position, kr = proxy[legKneeR].position;
            Vector3 al = legAnkleL < 0 ? kl : proxy[legAnkleL].position;
            Vector3 ar = legAnkleR < 0 ? kr : proxy[legAnkleR].position;
            Vector3 forward = holder.TransformDirection(torsoFwd);
            Vector3 up = holder.TransformDirection(torsoUp);
            if (hadPose && initialized && dt > .00001f)
            {
                float maxSq = Mathf.Max((hip - lastWaist).sqrMagnitude, (kl - lastKneeL).sqrMagnitude);
                maxSq = Mathf.Max(maxSq, (kr - lastKneeR).sqrMagnitude);
                maxSq = Mathf.Max(maxSq, (al - lastAnkleL).sqrMagnitude);
                maxSq = Mathf.Max(maxSq, (ar - lastAnkleR).sqrMagnitude);
                maxSq = Mathf.Max(maxSq, .085f * ((forward - lastFacing).sqrMagnitude + (up - lastUp).sqrMagnitude));
                poseTravel = Mathf.Sqrt(maxSq) / dt;
                if (poseTravel < .14f)
                    quietSeconds += dt;
                else
                    quietSeconds = 0f;
            }
            else if (!hadPose || !initialized)
            {
                quietSeconds = 0f;
                poseTravel = 1f;
            }

            lastWaist = hip;
            lastKneeL = kl;
            lastKneeR = kr;
            lastAnkleL = al;
            lastAnkleR = ar;
            lastFacing = forward;
            lastUp = up;
            hadPose = true;
        }

        private void LimitContactVelocity(float dt)
        {
            float quiet = SmoothRange(.12f, .34f, quietSeconds);
            float maxSpeed = Mathf.Lerp(4.3f, .043f + 1.8f * poseTravel, quiet);
            float maxDistance = maxSpeed * dt;
            float threshold = maxDistance * maxDistance;
            for (int i = 0; i < supports.Length; i++)
            {
                int index = supports[i].Index;
                ref var bone = ref bones[index];
                Vector3 delta = bone.Location - previousDrape[i];
                float sq = delta.sqrMagnitude;
                if (sq <= threshold)
                    continue;
                float len = Mathf.Sqrt(sq);
                float band = maxDistance * .22f;
                float limit = maxDistance + band * (float)System.Math.Tanh((len - maxDistance) / band);
                bone.Location = previousDrape[i] + delta * (limit / len);
                bone.PrevLocation = previousDrape[i];
                hadContact[index] = true;
            }
        }

        private struct PassivePoint
        {
            internal int Index;
            internal Vector3 Local, LastGoal, Residual;
            internal Quaternion Rotation;
        }

        private PassivePoint[] passive = System.Array.Empty<PassivePoint>();
        private void BuildPassiveMap(SourceBone[] source)
        {
            var points = new System.Collections.Generic.List<PassivePoint>();
            bool fitted = false;
            for (int i = 0; i < bones.Length; i++)
            {
                ref var b = ref bones[i];
                if (b.ParentIndex < 0)
                    fitted = b.IsDenseCloth && b.Group == BoneGroup.LowerCloth && b.ProxyIndex >= 0 && source[b.ProxyIndex].FittedPanel;
                if (!fitted)
                    continue;
                if (b.IsDummy)
                    points.Add(new PassivePoint { Index = i, Local = b.LocalTipOffset, Rotation = Quaternion.identity });
                else if (b.ParentIndex < 0)
                {
                    int owner = source[b.ProxyIndex].Parent;
                    if (owner < 0)
                    {
                        fitted = false;
                        continue;
                    }

                    Matrix4x4 m = source[owner].EffectiveBind * source[b.ProxyIndex].EffectiveRest;
                    points.Add(new PassivePoint { Index = i, Local = m.GetColumn(3), Rotation = m.rotation });
                }
                else
                {
                    int parent = bones[b.ParentIndex].ProxyIndex;
                    Matrix4x4 m = source[parent].EffectiveBind * source[b.ProxyIndex].EffectiveRest;
                    points.Add(new PassivePoint { Index = i, Local = m.GetColumn(3), Rotation = m.rotation });
                }
            }

            passive = points.ToArray();
        }

        private Matrix4x4 solvedPelvis;
        private bool passiveLast, hasSolvedPelvis;
        internal bool HasPassivePanel => passive.Length > 0;
        internal bool ReadyToCarry => initialized;

        // No simulation or extra colliders on a distant model. Rebuild targets from the
        // animated waist, so a skipped crowd tier cannot freeze the last lifted pose.
        internal void PosePassivePanel(Transform holder, Transform[] proxy, Matrix4x4 pelvis)
        {
            if (passive.Length == 0)
                return;
            if (!passiveLast)
            {
                Matrix4x4 invFrame = hasSolvedPelvis ? solvedPelvis.inverse : Matrix4x4.identity;
                for (int k = 0; k < passive.Length; k++)
                {
                    ref var link = ref passive[k];
                    ref var b = ref bones[link.Index];
                    link.LastGoal = invFrame.MultiplyPoint3x4(b.PoseLocation);
                    link.Residual = hasSolvedPelvis ? invFrame.MultiplyVector(b.Location - b.PoseLocation) : Vector3.zero;
                }
            }

            SetDrapeFrame(pelvis);
            if (!hasDrapeFrame)
                return;
            Quaternion inv = Quaternion.Inverse(holder.rotation);
            for (int k = 0; k < passive.Length; k++)
            {
                ref var link = ref passive[k];
                ref var b = ref bones[link.Index];
                if (b.ParentIndex < 0)
                {
                    var t = proxy[b.ProxyIndex];
                    t.SetLocalPositionAndRotation(link.Local, link.Rotation);
                    CaptureWorldPose(ref b, t, holder, inv);
                }
                else
                {
                    ref var parent = ref bones[b.ParentIndex];
                    b.RawPoseLocation = parent.RawPoseLocation + parent.PoseRotation * link.Local;
                    b.PoseRotation = (parent.PoseRotation * link.Rotation).normalized;
                }

                b.PoseLocation = b.RawPoseLocation;
            }

            ApplyDrapeTargets(holder, proxy);
            GuardDrapeSides(true);
            GuardSeat(true);
            for (int k = 0; k < passive.Length; k++)
            {
                ref var link = ref passive[k];
                ref var b = ref bones[link.Index];
                Vector3 delta = b.PoseLocation - pelvis.MultiplyPoint3x4(link.LastGoal);
                float keep = 1f - SmoothRange(.0004f, .0196f, delta.sqrMagnitude);
                b.PrevLocation = b.Location = b.PoseLocation + pelvis.MultiplyVector(link.Residual) * keep;
            }

            hadPose = false;
            passiveLast = true;
            WriteBackToTransforms(holder, proxy, true);
        }

        private void GuardBend()
        {
            for (int t = 0; t < legPrePartTargets.Length; t++)
            {
                ref var support = ref bendContacts[t];
                if (support.Weight <= 0f)
                    continue;
                int bi = legPrePartTargets[t];
                ref var b = ref bones[bi];
                Vector3 error = b.Location - support.Target;
                float slack = .011f + .025f * b.LengthRate;
                float sq = error.sqrMagnitude;
                if (sq <= slack * slack)
                    continue;
                Vector3 push = error * ((slack / Mathf.Sqrt(sq) - 1f) * support.Weight);
                b.Location += push;
                b.PrevLocation += push;
                hadContact[bi] = true;
            }
        }
    }
}
