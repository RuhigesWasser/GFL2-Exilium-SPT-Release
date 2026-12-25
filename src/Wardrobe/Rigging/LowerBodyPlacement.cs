using UnityEngine;

namespace Gfl2.Destroyer
{
    internal sealed partial class OriginalRig
    {
        private int supportFrame = -1;
        private AppearancePack.SurfaceSample[] supports;
        private static int supportMask;
        private Vector3 lastSupportOrigin;
        private float supportWeight;
        internal void CheckSoles(AppearancePack.SurfaceSample[] soles)
        {
            if (soles == null || !ownerPlayer || ownerPlayer.IsYourPlayer || ownerPlayer.MovementContext == null ||
                !ownerPlayer.MovementContext.IsGrounded || ownerPlayer.MovementContext.IsInPronePose) return;
            int frame = Time.frameCount;
            if (frame == supportFrame) return;
            // Pelvis sway during stationary turns is not a step. Check
            // translation of the host, independently of the animated pelvis.
            Vector3 origin = ownerPlayer.Position;
            Vector3 velocity = frame == supportFrame + 1 && Time.deltaTime > .0001f
                ? (origin - lastSupportOrigin) / Time.deltaTime : ownerPlayer.Velocity;
            velocity.y = 0;
            supportWeight = 1f - GlslSmoothStep(.12f, .76f, velocity.magnitude);
            lastSupportOrigin = origin;
            supportFrame = frame;
            supports = soles;
            if (supportMask == 0)
                supportMask = LayerMask.GetMask("HighPolyWithTerrainCollider", "LowPolyCollider",
                    "HighPolyCollider", "Terrain");
        }

        // Predict the same end rotation used by SolveLimb. Only lift a
        // penetrating planted foot. Preserve gait, pelvis and airborne poses.
        private Vector3 ClearStandingSole(Limb leg, Transform ankle, Transform target, Vector3 goal)
        {
            if (supportWeight <= 0f || sprintBlend > .01f || !ownerPlayer) return goal;
            var orientation = target.rotation * source[leg.End].Correction * Quaternion.Inverse(ankle.rotation);
            Vector3 lowest = goal;
            int first = leg.SideSign < 0 ? 0 : AppearancePack.SoleDirections;
            for (int n = first; n < first + AppearancePack.SoleDirections; n++)
            {
                var point = supports[n];
                if (!point.Valid || !proxy[point.Bone]) continue;
                Vector3 v = goal + orientation * (proxy[point.Bone].TransformPoint(point.Local) - ankle.position);
                if (v.y < lowest.y) lowest = v;
            }
            float baseY = ownerPlayer.Position.y;
            if (lowest.y < baseY - .13f || lowest.y > baseY + .10f || lowest.y >= goal.y) return goal;
            if (!Physics.Raycast(lowest + Vector3.up * .24f, Vector3.down, out var hit, .30f,
                supportMask, QueryTriggerInteraction.Ignore) || hit.normal.y < .85f ||
                Mathf.Abs(hit.point.y - baseY) > .105f) return goal;
            float depth = hit.point.y - lowest.y;
            if (depth < .003f || depth > .135f) return goal;
            goal.y += depth * GlslSmoothStep(.003f, .009f, depth) * supportWeight;
            return goal;
        }

        private Vector3 previousStage, leftStepGoal, rightStepGoal;
        private float strideTime, sidewaysBlend;
        private bool hasStrideSample, useStepPair;
        private Vector3 lastLeft, lastRight;
        private bool trackingPair;
        private Vector3 previousNativeLeft, previousNativeRight;
        private float contactLeft, contactRight;
        private static float PlantedCorrection(Vector3 source, Vector3 previous, Vector3 goal, Vector3 right, float anchor, float support, float blend, float dt)
        {
            if (support <= 0f || blend <= 0f || dt <= .0001f || dt > .08f)
                return 0f;
            float speed = Mathf.Abs(Vector3.Dot(source - previous, right)) / dt;
            float weight = support * blend * (1f - GlslSmoothStep(.22f, 1.10f, speed));
            float delta = anchor - Vector3.Dot(goal - source, right);
            return .036f * (float)System.Math.Tanh(delta / .036f) * weight;
        }

        private static Vector3 LimitStep(Vector3 step, Vector3 previous, Transform stage, float dt)
        {
            Vector3 diff = Vector3.ProjectOnPlane(step - stage.TransformPoint(previous), stage.up);
            float d = diff.magnitude;
            float limit = dt * 3.32f + .0006f;
            if (d <= limit)
                return step;
            float band = .36f * limit;
            float smooth = limit + band * (float)System.Math.Tanh((d - limit) / band);
            return step + diff * (smooth / d - 1f);
        }

        private Vector3 FootPlacement(Limb leg, Vector3 shift)
        {
            if (!useStepPair)
                return ComputeFootWorldGoal(leg, shift);
            return (leg.SideSign < 0 ? leftStepGoal : rightStepGoal) + shift;
        }

        private static float PositiveRamp(float x, float width)
        {
            if (x <= 0)
                return 0;
            return x < width ? x * x / (2f * width) : x - .5f * width;
        }

        private Vector3 LimitFootReach(Limb leg, Vector3 original, Vector3 goal, Vector3 up)
        {
            Vector3 hip = proxy[leg.A].position, knee = proxy[leg.B].position;
            float reach = (Vector3.Distance(hip, knee) + Vector3.Distance(knee, proxy[leg.End].position)) * .993f;
            float dy = Vector3.Dot(goal - hip, up);
            Vector3 shift = Vector3.ProjectOnPlane(goal - hip, up);
            float span = Mathf.Max(0f, Mathf.Max((original - hip).sqrMagnitude, reach * reach) - dy * dy);
            if (shift.sqrMagnitude <= span)
                return goal;
            return hip + up * dy + shift.normalized * Mathf.Sqrt(span);
        }

        private void ResetFootPlacement()
        {
            hasStrideSample = useStepPair = trackingPair = false;
            sidewaysBlend = 0f;
        }

        private void PrepareFootPlacement(float pelvisDelta)
        {
            bool pending = useStepPair;
            useStepPair = false;
            if (portrait || source[sourceRoot].PreserveLowerRig || legHeightRatio < .5f || (policy != null && (policy.wearTarkovGear || policy.mascotMode)))
                return;
            Limb left = limbs[2], right = limbs[3];
            Transform sl = driver[left.End], sr = driver[right.End];
            if (sl == null || sr == null)
            {
                ResetFootPlacement();
                return;
            }

            Transform stage = holder.transform;
            Vector3 up = stage.up;
            Vector3 travelRight = stage.right;
            Vector3 hipRight = Vector3.ProjectOnPlane(proxy[right.A].position - proxy[left.A].position, up);
            if (hipRight.sqrMagnitude < 1e-5f)
            {
                ResetFootPlacement();
                return;
            }

            hipRight.Normalize();
            float facing = Vector3.Dot(hipRight, travelRight);
            float gate = GlslSmoothStep(-.40f, -.17f, pelvisDelta) * GlslSmoothStep(.20f, .60f, facing) * (1f - sprintBlend);
            float now = Time.time;
            float dt = now - strideTime;
            Vector3 point = stage.position;
            Vector3 change = Vector3.ProjectOnPlane(point - previousStage, up);
            if (!hasStrideSample || dt < 0 || dt > .25f || change.sqrMagnitude > 1.44f || gate < .001f)
            {
                sidewaysBlend = 0f;
                trackingPair = false;
            }
            else if (dt > .0001f)
            {
                float travelled = change.magnitude;
                float sideways = Mathf.Abs(Vector3.Dot(change, travelRight));
                float target = GlslSmoothStep(.61f, .94f, sideways / Mathf.Max(travelled, .0001f)) * GlslSmoothStep(.45f, 1.35f, travelled / dt);
                float rate = target > sidewaysBlend ? 22f : 10f;
                sidewaysBlend += (target - sidewaysBlend) * (1f - Mathf.Exp(-rate * dt));
            }

            previousStage = point;
            strideTime = now;
            hasStrideSample = true;
            if (gate < .001f)
                return;
            if (!pending && sidewaysBlend < .001f && smoothedHorizSpeed < .16f)
            {
                trackingPair = false;
                return;
            }

            Vector3 l = ComputeFootWorldGoal(left, Vector3.zero);
            Vector3 r = ComputeFootWorldGoal(right, Vector3.zero);
            float size = Mathf.Clamp(legHeightRatio * 1.15f, .70f, 1.18f);
            float width = Vector3.Dot(r - l, travelRight);
            float hipWidth = Vector3.Dot(r - l, hipRight);
            float side = sidewaysBlend;
            float footDistance = Vector3.ProjectOnPlane(r - l, up).magnitude;
            float medial = 1f - GlslSmoothStep(.13f * size, .27f * size, footDistance);
            float margin = Mathf.Lerp(.047f, .132f, Mathf.Max(side, medial)) * size;
            if (side < .001f && hipWidth >= margin && width >= 0f && !pending)
                return;
            Vector3 dl = Vector3.zero, dr = Vector3.zero;
            float fl = 1f - GlslSmoothStep(.065f, .145f, Vector3.Dot(sl.position - point, up) + stage.localPosition.y);
            float fr = 1f - GlslSmoothStep(.065f, .145f, Vector3.Dot(sr.position - point, up) + stage.localPosition.y);
            float share = (fl - fr);
            if (side > .0001f)
            {
                // Keep the existing pelvis and spine track by redistributing horizontal reach only.
                // Spread a native crossover over the side step. Anchor the lower foot first.
                float offset = .5f * PositiveRamp((.66f * size - width) * .48f, .035f * size);
                // Move the support interval outboard before the step changes feet.
                // Forcing a planted left sole to the right edge leaves no room for the swing.
                float lead = 0.04f * size;
                float pl = Vector3.Dot(sl.position - l, travelRight) + offset - lead;
                float pr = Vector3.Dot(sr.position - r, travelRight) - offset + lead;
                // Weight the planted ankle; a rearward plant needs less outward reach.
                float rearL = Mathf.Clamp(Vector3.Dot(sl.position - point, stage.forward), -.180f, 0f);
                float rearR = Mathf.Clamp(Vector3.Dot(sr.position - point, stage.forward), -.180f, 0f);
                float shift = ((pl + rearL * .65f) * fl + (pr + rearR * .65f) * fr) / Mathf.Max(1f, fl + fr);
                float limit = .48f * size;
                float center = Vector3.Dot((l + r) * .5f - point, travelRight);
                float room = Mathf.Max(0f, limit - .5f * width - offset);
                shift = Mathf.Clamp(shift, -room - center, room - center);
                dl = travelRight * ((shift - offset) * side);
                dr = travelRight * ((shift + offset) * side);
                if (trackingPair)
                {
                    dl += travelRight * PlantedCorrection(sl.position, previousNativeLeft, l + dl, travelRight, contactLeft, fl, side, dt);
                    dr += travelRight * PlantedCorrection(sr.position, previousNativeRight, r + dr, travelRight, contactRight, fr, side, dt);
                }
            }

            // Converting a crossover to a side step shortens the reach. On the swing leg,
            // keep some reach behind the hip so the knee does not rise into the hem.
            float overstep = GlslSmoothStep(-.08f * size, .36f * size, -width);
            if (overstep > .001f && side > .001f)
            {
                float lift = Vector3.Dot(sr.position - sl.position, up);
                float arc = 0.156f * size * overstep * side;
                dr -= stage.forward * (arc * GlslSmoothStep(.030f, .175f, lift));
                dl -= stage.forward * (arc * GlslSmoothStep(.030f, .175f, -lift));
            }

            // The source crosses with a high swing. A shorter side step needs less
            // clearance, but must keep the exact height of any supporting foot.
            if (side > .001f)
            {
                float lift = Vector3.Dot(sr.position - sl.position, up);
                float shorten = side * 0.73f;
                dr -= up * (shorten * PositiveRamp(lift - .042f, .035f));
                dl -= up * (shorten * PositiveRamp(-lift - .042f, .035f));
            }

            // Preserve the lead foot in fore/aft strides. Only close a transverse deficit.
            float apart = .5f * PositiveRamp(margin - Vector3.Dot(r + dr - l - dl, hipRight), .041f * size);
            dl -= hipRight * (apart * (1f - share));
            dr += hipRight * (apart * (1f + share));
            float across = .5f * PositiveRamp(Mathf.Lerp(.023f, .125f, side) * size - Vector3.Dot(r + dr - l - dl, travelRight), .046f * size);
            dl -= travelRight * (across * (1f - share));
            dr += travelRight * (across * (1f + share));
            leftStepGoal = LimitFootReach(left, l, l + dl * gate, up);
            rightStepGoal = LimitFootReach(right, r, r + dr * gate, up);
            if (trackingPair && dt > .0001f && dt < .105f)
            {
                leftStepGoal = LimitStep(leftStepGoal, lastLeft, stage, dt);
                rightStepGoal = LimitStep(rightStepGoal, lastRight, stage, dt);
            }

            previousNativeLeft = sl.position;
            previousNativeRight = sr.position;
            contactLeft = Vector3.Dot(leftStepGoal - previousNativeLeft, travelRight);
            contactRight = Vector3.Dot(rightStepGoal - previousNativeRight, travelRight);
            lastLeft = stage.InverseTransformPoint(leftStepGoal);
            lastRight = stage.InverseTransformPoint(rightStepGoal);
            trackingPair = useStepPair = (leftStepGoal - l).sqrMagnitude + (rightStepGoal - r).sqrMagnitude > 1e-10f;
        }
    }
}
