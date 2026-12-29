using UnityEngine;

namespace Gfl2.Destroyer
{
    internal sealed partial class OriginalRig
    {
        // World rig for the local full-body male commander. Read the native
        // equipment anchors as targets. Solve the visual chain backwards from
        // the thorax, with the original bind lengths and the native bend. The
        // hip socket can pitch without rolling the pelvis into a straight leg.
        // Lengths use Unity metres, pole corrections use radians unless noted.

        // Limit only the additive collision correction. The game continues
        // to own hand targets, foot placement and the animation clock.
        private struct BendOffset
        {
            private int tick;
            private float start;
            private float value;
            private bool valid;
            internal float Follow(float target, float rate)
            {
                int now = Time.frameCount;
                if (!valid || now < tick || now - tick > 1)
                {
                    tick = now;
                    valid = true;
                    start = value = target;
                }

                if (now != tick)
                {
                    tick = now;
                    start = value;
                }

                value = Mathf.MoveTowards(start, target, rate * Mathf.Clamp(Time.deltaTime, 0f, .055f));
                return value;
            }
        }

        private BendOffset leftKnee, rightKnee, leftElbow, rightElbow, leftWrist, rightWrist, sideBend, beltTuck, lowerReach;
        private float unladenGroundBlend;
        private float unladenKneel;
        private float lowLeft, lowRight;
        private bool gearEvaluated, hasTorsoKit, lightArms, commanderBodyActive;
        private bool restoreSpineNodes;
        private Vector3 restLumbarOffset;
        private bool hasNativeLumbarRest;
        private Vector3 nativeLumbarRestLocal;

        private Vector3 ResolveNativeSpine1Shift(int mid, out Vector3 undisturbedLumbar)
        {
            if (!hasNativeLumbarRest && mid >= 0 && pelvis >= 0 && pelvis < native.Length &&
                source[mid].Driver >= 0 && source[mid].Driver < native.Length)
            {
                nativeLumbarRestLocal = native[pelvis].Bind.MultiplyPoint3x4(
                    Position(native[source[mid].Driver].Bind.inverse));
                hasNativeLumbarRest = true;
            }

            Vector3 pelPos = driver[sourceRoot].position;
            Vector3 midPos = driver[mid].position;
            if (hasNativeLumbarRest)
            {
                Vector3 expectedMid = driver[sourceRoot].TransformPoint(nativeLumbarRestLocal);
                Vector3 lumbar = expectedMid - pelPos;
                if (lumbar.sqrMagnitude >= 1e-5f)
                {
                    undisturbedLumbar = lumbar;
                    return midPos - expectedMid;
                }
            }

            undisturbedLumbar = midPos - pelPos;
            return Vector3.zero;
        }

        internal void SetTorsoKit(bool loaded)
        {
            gearEvaluated = true;
            hasTorsoKit = loaded;
        }

        private bool CanPlaceCommander(bool dead, bool skipSecondary)
        {
            if (!(gearEvaluated && ownerPlayer != null && ownerPlayer.IsYourPlayer) || skipSecondary || portrait ||
                dead || isDead || policy == null || policy.model != "CommanderMale" || !policy.wearTarkovGear ||
                policy.headOnlyMode || spine2Index < 0 || chestIndex < 0 || neckIndex < 0 || headIndex < 0)
                return false;
            int mid = source[spine2Index].Parent;
            if (mid < 0 || source[mid].Parent != sourceRoot || source[chestIndex].Parent != spine2Index ||
                source[neckIndex].Parent != chestIndex || source[headIndex].Parent != neckIndex ||
                !driver[sourceRoot] || !driver[mid] || !driver[spine2Index] || !driver[chestIndex] ||
                !driver[neckIndex] || !driver[headIndex])
                return false;
            for (int i = 0; i < 4; ++i)
            {
                var limb = limbs[i];
                if (!driver[limb.A] || !driver[limb.B] || !driver[limb.End] || (i < 2 && limb.Collar < 0))
                    return false;
            }

            return true;
        }

        // Rotate about the base of the neck for a low draw or a tight
        // cross-body reach. The sight line and the base of the neck stay put.
        private BendOffset reachRoll, reachPitch, tuckedShoulder;
        private void TurnThoraxForReach(float leftGrip, float rightGrip)
        {
            var chest = proxy[chestIndex];
            var neck = proxy[neckIndex];
            var pivot = chest.TransformPoint(neckRestLocalPos);
            var center = proxy[spine2Index].position;
            var stage = holder.transform;
            float LowSide(Limb arm)
            {
                var d = driver[arm.End].position - center;
                float depth = Vector3.Dot(d, stage.forward);
                return (1f - GlslSmoothStep(.065f, .224f, depth)) * GlslSmoothStep(.065f, .155f, arm.SideSign *
                    Vector3.Dot(d, stage.right)) * (1f - GlslSmoothStep(.277f, .48f, d.magnitude));
            }

            float drawing = Mathf.Max(1f - GlslSmoothStep(.05f, .92f, leftGrip), smoothedUnarmedGate) * GlslSmoothStep(.02f, .5f, rightGrip);
            float roll = reachRoll.Follow(-LowSide(limbs[1]) * drawing, 6.5f);
            // A long weapon can fold the support wrist into the upper chest
            // when the runner brakes against an obstacle. Retain the gun grip.
            var reach = driver[limbs[0].End].position - chest.position;
            float squeeze = (1f - GlslSmoothStep(.120f, .205f, reach.magnitude)) *
                (1f - GlslSmoothStep(.08f, .195f, Vector3.Dot(reach, stage.forward)));
            float armTuck = tuckedShoulder.Follow(squeeze * leftGrip * rightGrip * sprintBlend, 8.0f);
            roll += armTuck * .88f;
            var fore = driver[limbs[0].B].position;
            var palm = driver[limbs[0].End].position;
            float across = Vector3.Distance(chest.position, ClosestOnLine(chest.position, fore, palm));
            float close = (1f - GlslSmoothStep(.165f, .305f, across));
            float acrossFront = GlslSmoothStep(-.12f, .13f, Vector3.Dot(palm - fore, stage.right));
            float level = (1f - GlslSmoothStep(.6f, .9f, Vector3.Dot(driver[sourceRoot].position - stage.position, stage.up)));
            float raise = GlslSmoothStep(.06f, .5f, smoothedUnarmedGate) * rightGrip;
            float pitch = reachPitch.Follow(close * (1f - level) * Mathf.Max(acrossFront * raise, sprintBlend), 7.5f) + .9f * armTuck;
            float nativeLean = 0f;
            if (driver[neckIndex] && driver[chestIndex])
            {
                var neckLink = chest.TransformDirection(neckRestLocalPos);
                var nativeLink = driver[neckIndex].position - driver[chestIndex].position;
                var fromSide = Vector3.ProjectOnPlane(neckLink, stage.forward);
                var toSide = Vector3.ProjectOnPlane(nativeLink, stage.forward);
                if (fromSide.sqrMagnitude > .006f && toSide.sqrMagnitude > .006f)
                {
                    int midLean = source[spine2Index].Parent;
                    Vector3 leanShift = midLean >= 0 && driver[midLean] ? ResolveNativeSpine1Shift(midLean, out _) : Vector3.zero;
                    var body = Vector3.ProjectOnPlane(chest.position - proxy[sourceRoot].position, stage.forward);
                    var refBody = Vector3.ProjectOnPlane((driver[chestIndex].position - leanShift) - driver[sourceRoot].position, stage.forward);
                    float mismatch = Vector3.SignedAngle(refBody, body, stage.forward);
                    float turnGoal = Mathf.Clamp(Vector3.SignedAngle(fromSide, toSide, stage.forward) * 1.12f, -8f, 8f);
                    float gain = GlslSmoothStep(0f, 8f, mismatch * Mathf.Sign(turnGoal));
                    nativeLean = turnGoal * leanSupport * gain;
                }
            }

            if (Mathf.Abs(roll) + pitch < .0001f && Mathf.Abs(nativeLean) < .001f)
                return;
            var turn = Quaternion.AngleAxis(roll * 8.75f + nativeLean, stage.forward) * Quaternion.AngleAxis(pitch * 7f, stage.right);
            var pos = neck.position;
            var rot = neck.rotation;
            var leftRotation = proxy[limbs[0].Collar].rotation;
            var rightRotation = proxy[limbs[1].Collar].rotation;
            chest.SetPositionAndRotation(pivot + turn * (chest.position - pivot), turn * chest.rotation);
            neck.SetPositionAndRotation(pos, rot);
            proxy[limbs[0].Collar].rotation = leftRotation;
            proxy[limbs[1].Collar].rotation = rightRotation;
        }

        private float stanceLock, feetPlanted, leanSupport;
        // Both boots can be low and wide at every heel strike. Only motion of
        // the actor root separates travel from a stationary lean or reload.
        private int commanderTravelFrame = -1;
        private Vector3 commanderLastOrigin;
        private float commanderMovingUntil, commanderTravel;
        private void UpdateCommanderTravel(Transform stage)
        {
            int frame = Time.frameCount;
            if (frame == commanderTravelFrame) return;

            float dt = Time.deltaTime;
            Vector3 origin = stage.position;
            bool teleported = commanderTravelFrame < 0 || frame < commanderTravelFrame ||
                (frame - commanderTravelFrame) > 10 || (origin - commanderLastOrigin).sqrMagnitude >= 1.44f;
            bool canDiffPos = !teleported && frame == commanderTravelFrame + 1 && dt > .0001f && dt <= .25f;
            Vector3 velocity = canDiffPos ? (origin - commanderLastOrigin) / dt :
                (ownerPlayer != null ? ownerPlayer.Velocity : Vector3.zero);
            commanderLastOrigin = origin;
            commanderTravelFrame = frame;
            if (teleported) walkWaistFrame = -10;
            if (dt <= .0001f) return;

            float speed = Vector3.ProjectOnPlane(velocity, stage.up).magnitude;
            float now = Time.time;
            if (teleported) commanderMovingUntil = now;
            bool sprintingNow = sprintBlend > .01f;
            if (!sprintingNow && ownerPlayer != null)
            {
                try { sprintingNow = ownerPlayer.MovementContext != null && ownerPlayer.IsSprintEnabled; }
                catch { }
            }
            // A short hold bridges individual frames without a movement tick.
            if (speed > .12f || sprintingNow)
                commanderMovingUntil = now + .10f;
            bool travelling = now < commanderMovingUntil || speed > .055f;
            float target = travelling ? 1f : 0f;
            commanderTravel = !teleported
                ? Mathf.MoveTowards(commanderTravel, target, (travelling ? 8f : 5f) * Mathf.Min(dt, .05f))
                : target;
        }

        private float StandingWeight()
        {
            var stage = holder.transform;
            float pelvisHeight = Vector3.Dot(driver[sourceRoot].position - stage.position, stage.up);
            int mid = source[spine2Index].Parent;
            var spine = (driver[spine2Index].position - driver[mid].position).normalized;
            var thorax = (driver[neckIndex].position - driver[chestIndex].position).normalized;
            float lean = Mathf.Abs(Vector3.Dot(spine, stage.right));
            float fold = Vector3.Dot(thorax, stage.up);
            float lateral = Vector3.Dot(driver[sourceRoot].position - stage.position, stage.right);
            float grade = GlslSmoothStep(.025f, .078f, Mathf.Abs(lateral)) * GlslSmoothStep(.085f, .268f, lean);
            float height = Mathf.Max(Vector3.Dot(driver[limbs[2].End].position - stage.position, stage.up), Vector3.Dot(driver[limbs[3].End].position - stage.position, stage.up));
            float rest = (1f - GlslSmoothStep(.078f, .166f, height)) * GlslSmoothStep(.715f, .85f, pelvisHeight) * (1f - sprintBlend);
            UpdateCommanderTravel(stage);
            feetPlanted = rest * (1f - commanderTravel);
            leanSupport = feetPlanted * grade;
            var gaze = Vector3.Dot(proxy[chestIndex].TransformDirection(source[chestIndex].Bind.MultiplyVector(Vector3.forward).normalized), stage.up);
            float level = GlslSmoothStep(.58f, .795f, fold) * (1f - GlslSmoothStep(.115f, .39f, gaze));
            return feetPlanted * Mathf.Lerp(level, 1f, grade);
        }

        private void ReleaseSpineNodes()
        {
            lightArms = false;
            commanderBodyActive = false;
            lowLeft = lowRight = 0f;
            stanceLock = feetPlanted = leanSupport = 0f;
            unladenGroundBlend = 0f;
            unladenKneel = 0f;
            if (restoreSpineNodes)
                proxy[source[spine2Index].Parent].localPosition = restLumbarOffset;
            restoreSpineNodes = false;
        }

        private float MatchStance(float drop, Vector3 up)
        {
            // Match each native knee's flexion, rather than applying the pelvis
            // offset and ankle offset independently to unequal limb proportions.
            float total = 0f, weight = 0f;
            for (int i = 2; i < 4; ++i)
            {
                var leg = limbs[i];
                Transform a = driver[leg.A], b = driver[leg.B], c = driver[leg.End];
                if (!a || !b || !c)
                    continue;
                Vector3 thigh = a.position - b.position, calf = c.position - b.position;
                if (thigh.sqrMagnitude < .01f || calf.sqrMagnitude < .01f)
                    continue;
                float bend = Vector3.Dot(thigh.normalized, calf.normalized);
                var hip = proxy[leg.A].position;
                var knee = proxy[leg.B].position;
                var ankle = proxy[leg.End].position;
                float upper = Vector3.Distance(hip, knee), lower = Vector3.Distance(ankle, knee);
                float reachSq = upper * upper + lower * lower - 2f * upper * lower * bend;
                var goal = ComputeFootWorldGoal(leg, Vector3.zero);
                var direction = hip - goal;
                float height = Vector3.Dot(direction, up);
                float support = GlslSmoothStep(.45f, .79f, height);
                if (support <= 0f)
                    continue;
                float vertical = Mathf.Sqrt(Mathf.Max(0f, reachSq - Vector3.ProjectOnPlane(direction, up).sqrMagnitude));
                total += Mathf.Clamp(height - vertical, 0f, .050f) * support;
                weight += support;
            }

            float adjust = total / Mathf.Max(1f, weight);
            return Mathf.Max(drop, adjust * .64f);
        }

        // Compact two-handed holds can place the support arm diagonally across
        // the abdomen as the muzzle dips. Leave the elbow above the thigh.
        private float CrossBodyLow(Limb arm)
        {
            var delta = driver[arm.End].position - proxy[sourceRoot].position;
            var stage = holder.transform;
            float across = -Vector3.Dot(delta, stage.right) * arm.SideSign;
            float height = Vector3.Dot(delta, stage.up);
            return GlslSmoothStep(.005f, .092f, across) *
                GlslSmoothStep(.17f, .315f, Vector3.Dot(delta, stage.forward)) *
                (1f - GlslSmoothStep(-.01f, .175f, height)) * (1f - sprintBlend);
        }

        // Retain the width of the chest. Rotate the clavicle on its own
        // socket; shortening a shoulder or moving the grip is not necessary.
        private void MatchUnladenShoulder(Limb arm, float grip, Vector3 gripShift)
        {
            if (arm.Collar < 0 || !driver[arm.A] || !driver[arm.B] || !driver[arm.End])
                return;
            var collar = proxy[arm.Collar];
            var shoulder = proxy[arm.A];
            var origin = collar.position;
            var link = shoulder.position - origin;
            float length = link.magnitude;
            if (length < .04f)
                return;
            var a = driver[arm.A].position;
            var e = driver[arm.B].position;
            var w = driver[arm.End].position;
            var axis = driver[arm.End].TransformPoint(arm.GoalOffset * grip) + gripShift - origin;
            float distance = axis.magnitude;
            if (distance < .08f)
                return;
            axis /= distance;
            var upper = e - a;
            var fore = w - e;
            if (upper.sqrMagnitude < .001f || fore.sqrMagnitude < .001f)
                return;
            float u = Vector3.Distance(shoulder.position, proxy[arm.B].position);
            float v = Vector3.Distance(proxy[arm.B].position, proxy[arm.End].position);
            float fold = Vector3.Dot(upper.normalized, fore.normalized);
            float reachSq = u * u + v * v + 2f * u * v * fold;
            float axial = Vector3.Dot(axis, link);
            float desired = (length * length + distance * distance - reachSq) / (.00001f + 2f * distance);
            float minProjection = (length * length + distance * distance - (u + v) * (u + v) * .84f) / (2f * distance);
            desired = Mathf.Max(desired, Mathf.Min(axial, minProjection));
            float along = Mathf.Clamp(Mathf.Lerp(axial, desired, .58f), -.992f * length, .992f * length);
            var toNative = Vector3.ProjectOnPlane(a - origin, axis);
            var radial = Vector3.ProjectOnPlane(link, axis);
            if (toNative.sqrMagnitude < .0001f || radial.sqrMagnitude < .0001f)
                return;
            var direction = Vector3.RotateTowards(radial.normalized, toNative.normalized, .27f, 0f);
            var want = axis * along + direction * Mathf.Sqrt(Mathf.Max(0f, length * length - along * along));
            var azimuth = axis * axial + direction * radial.magnitude;
            var step = Vector3.RotateTowards(link, want, .24f, 0f);
            var native = a - origin;
            float gap = (link - native).magnitude;
            float gain = gap - (step - native).magnitude;
            float lateralGain = gap - (azimuth - native).magnitude;
            // An axial reach request can compete with the native shoulder.
            // Retain the viable azimuth instead of dropping the full correction.
            float fade = GlslSmoothStep(0f, .016f, lateralGain - gain);
            step = Vector3.Slerp(step, azimuth, fade * .76f);
            gain = gap - (step - native).magnitude;
            if (gain <= 0f)
                return;
            float keep = GlslSmoothStep(0f, .014f, gain) * (1f - (arm.SideSign < 0f ? lowLeft : lowRight));
            // The chest pouch is a child of the left clavicle. Keep its mount
            // clear of the cuff during a chamber check or cross-body reach.
            if (arm.SideSign < 0f && ids.TryGetValue("Bag_L02", out int pouch) && proxy[pouch])
            {
                var pocket = proxy[pouch].position;
                float room = Vector3.Distance(pocket, ClosestOnLine(pocket, e, w));
                float moving = GlslSmoothStep(.25f, .80f, smoothedHorizSpeed);
                keep *= GlslSmoothStep(.091f + .037f * moving, .142f + .050f * moving, room);
            }

            step = Vector3.Slerp(link, step, keep);
            if ((link - step).sqrMagnitude < 1e-10f)
                return;
            var q = shoulder.rotation;
            collar.rotation = Quaternion.FromToRotation(link, step) * collar.rotation;
            shoulder.rotation = q;
            ConstrainCollar(arm);
        }

        private Vector3 ProneAnkle(Limb leg, Vector3 up, Vector3 standing)
        {
            if (!driver[leg.A] || !driver[leg.B])
                return standing;
            if (unladenKneel > 0f)
            {
                float heel = Vector3.Dot(driver[leg.End].position - driver[leg.B].position, up);
                float folded = GlslSmoothStep(-.018f, .126f, heel);
                standing -= up * (unladenKneel * folded * leg.WorldSoleAnkleLift * .81f);
            }

            if (unladenGroundBlend <= 0f)
                return standing;
            var a = driver[leg.A].position;
            var b = driver[leg.B].position;
            var c = driver[leg.End].position;
            var hip = proxy[leg.A].position;
            var knee = proxy[leg.B].position;
            var ankle = proxy[leg.End].position;
            var planar = Vector3.ProjectOnPlane(c - a, up);
            float side = planar.magnitude;
            if (side < .05f)
                return standing;
            float u = Vector3.Distance(hip, knee), v = Vector3.Distance(knee, ankle);
            float reachSq = u * u + v * v + 2 * u * v * Vector3.Dot((b - a).normalized, (c - b).normalized);
            float h = Vector3.Dot(c - hip, up) + .36f * leg.WorldSoleAnkleLift;
            float span = Mathf.Sqrt(Mathf.Max(.00001f, reachSq - h * h));
            var onGround = hip + up * h + planar * (span / side);
            float blend = unladenGroundBlend * GlslSmoothStep(.14f, .50f, side);
            return Vector3.Lerp(standing, onGround, blend);
        }

        private static Vector3 ClosestOnLine(Vector3 p, Vector3 a, Vector3 b)
        {
            Vector3 dir = b - a;
            return a + dir * Mathf.Clamp01(Vector3.Dot(p - a, dir) / Mathf.Max(1e-8f, dir.sqrMagnitude));
        }

        // A swivel around hip-to-ankle or shoulder-to-wrist changes neither
        // the support point nor the length of the two segments.
        private void Swivel(Limb l, Vector3 axis, float radians)
        {
            if (Mathf.Abs(radians) < .00005f || axis.sqrMagnitude < .01f)
                return;
            var end = proxy[l.End];
            var joint = proxy[l.A];
            var q = end.rotation;
            joint.rotation = Quaternion.AngleAxis(radians * Mathf.Rad2Deg, axis) * joint.rotation;
            end.rotation = q;
        }

        private float HandSupportsWeight(Limb arm, Limb leg)
        {
            if (arm.SideSign != leg.SideSign)
                return 0f;
            var up = holder.transform.up;
            var wrist = driver[arm.End].position;
            var elbow = driver[arm.B].position;
            var hip = driver[leg.A].position;
            float outside = Vector3.Dot(wrist - hip, holder.transform.right) * leg.SideSign;
            float clearance = Vector3.Dot(elbow - driver[leg.B].position, holder.transform.right) * leg.SideSign;
            return GlslSmoothStep(.012f, .034f, clearance) * GlslSmoothStep(.025f, .109f, outside) *
                (1f - GlslSmoothStep(.105f, .265f, Vector3.Dot(wrist - elbow, up)));
        }

        // Use the animated side of the knee, not a hard left/right switch at
        // the closest point. Both feet and the weapon hands remain anchored.
        private void KneeRoom(Limb leg, Limb l, Limb r, float weight, float grip)
        {
            var up = holder.transform.up;
            var hip = proxy[leg.A].position;
            var knee = proxy[leg.B].position;
            var axis = (proxy[leg.End].position - hip).normalized;
            var slope = Vector3.Cross(axis, knee - hip);
            var lateral = holder.transform.right * leg.SideSign;
            var native = driver[leg.B].position;
            float forwardLeg = GlslSmoothStep(-.10f, .23f, Vector3.Dot(native - driver[leg.End].position, up));
            float open = GlslSmoothStep(.008f, .142f, Vector3.Dot(native - driver[leg.A].position, lateral));
            float Avoid(Limb arm)
            {
                var elbow = proxy[arm.B].position;
                var nearest = ClosestOnLine(knee, elbow, proxy[arm.End].position);
                var upper = ClosestOnLine(knee, elbow, proxy[arm.A].position);
                float d = Mathf.Min(Vector3.Distance(knee, nearest), Vector3.Distance(knee, upper));
                float near = 1f - GlslSmoothStep(.128f, .224f, d);
                float side = Vector3.Dot(driver[arm.B].position - native, lateral);
                float sideCorrection = .338f - .453f * GlslSmoothStep(-.068f, .09f, side);
                float support = HandSupportsWeight(arm, leg);
                float target = Mathf.Lerp(sideCorrection, .345f, open);
                if (grip > .001f && arm.SideSign == leg.SideSign)
                {
                    // A hand dropping inside the raised leg needs room before
                    // the elbow, thigh and knee all meet in the same plane.
                    var hand = driver[arm.End].position;
                    var hipToKnee = driver[leg.A].position - native;
                    float inside = 1f - GlslSmoothStep(-.024f, .065f, Vector3.Dot(hand - driver[leg.A].position, lateral));
                    float dropping = 1f - GlslSmoothStep(.03f, .20f, Vector3.Dot(hand - driver[arm.B].position, up));
                    float horizontal = 1f - GlslSmoothStep(.10f, .24f, Vector3.Dot(hipToKnee, up));
                    float preload = grip * inside * dropping * horizontal * (1f - GlslSmoothStep(.24f, .45f, d));
                    target = Mathf.Lerp(target, .34f, preload);
                    near = Mathf.Max(near, preload);
                }

                return near * Mathf.Lerp(target, -.312f, support);
            }

            float correction = weight < .001f ? 0f : (Avoid(l) + Avoid(r)) * Mathf.Clamp(Vector3.Dot(lateral, slope) * 2.8f, -1f, 1f);
            var target = Mathf.Clamp(correction, -.35f, .35f) * weight * forwardLeg;
            float angle = leg.SideSign < 0f ? leftKnee.Follow(target, 2.55f) : rightKnee.Follow(target, 2.55f);
            Swivel(leg, axis, angle);
        }

        private void FreeWrist(Limb l, float amount)
        {
            if (amount <= .001f)
                return;
            var wrist = proxy[l.End].position;
            var up = holder.transform.up;
            float lift = 0f;
            for (int i = 2; i < 4; i++)
            {
                var leg = limbs[i];
                var knee = proxy[leg.B].position;
                var thigh = ClosestOnLine(wrist, proxy[leg.A].position, knee);
                var d = wrist - thigh;
                var height = Vector3.Dot(d, up);
                var planar = Vector3.ProjectOnPlane(d, up).magnitude;
                float proximity = 1f - GlslSmoothStep(.09f, .28f, planar);
                float required = Mathf.Min(.18f, Mathf.Max(0f, .190f - height)) * GlslSmoothStep(-.13f, -.01f, height);
                required *= GlslSmoothStep(.03f, .23f, Vector3.Dot(knee - proxy[leg.A].position, holder.transform.forward));
                lift = Mathf.Max(lift, required * proximity);
            }

            lift = l.SideSign < 0f ? leftWrist.Follow(lift, 1.12f) : rightWrist.Follow(lift, 1.12f);
            var forward = holder.transform.forward;
            var offset = (up + forward * .64f) * (lift * amount);
            float tuck = Vector3.Dot(proxy[sourceRoot].position - holder.transform.position, up);
            float folded = (1f - GlslSmoothStep(.77f, .935f, tuck)) * (1f - unladenKneel);
            offset += holder.transform.right * (l.SideSign * .050f * folded * amount);
            var torso = ClosestOnLine(wrist, proxy[sourceRoot].position, proxy[neckIndex].position);
            float clearance = Vector3.Dot(wrist - torso, forward);
            if (clearance > .012f)
                offset += forward * (.048f * amount * GlslSmoothStep(.012f, .18f, clearance) * (1f - GlslSmoothStep(.29f, .37f, clearance)));
            if (unladenGroundBlend > 0f)
            {
                float height = Vector3.Dot(holder.transform.position - wrist, up);
                float plant = Mathf.Clamp(height + .104f, 0f, .31f);
                offset = Vector3.Lerp(offset, (up + forward * .68f) * (plant * amount), unladenGroundBlend);
            }

            if (offset.sqrMagnitude > 1e-8f)
                SolveLimb(l, offset);
        }

        private void SleeveRoom(Limb l, float grip)
        {
            var a = proxy[l.A].position;
            var e = proxy[l.B].position;
            var w = proxy[l.End].position;
            var axis = (w - a).normalized;
            var slope = Vector3.Cross(axis, e - a);
            float radius = slope.magnitude;
            if (radius < .008f)
                return;
            var low = proxy[sourceRoot].position;
            var high = proxy[neckIndex].position;
            float plus = 0f, minus = 0f;
            for (int j = 0; j < 5; j++)
            {
                float t = j * .2f;
                var p = Vector3.Lerp(e, w, t);
                var gap = p - ClosestOnLine(p, low, high);
                float len = gap.magnitude;
                float distance = .233f - t * .019f;
                if (len >= distance)
                    continue;
                float rate = Vector3.Dot(gap, slope) * (1f - t) / Mathf.Max(.05f, len);
                float turn = rate * SoftExcess(distance - len, .021f) / (rate * rate + .0045f);
                plus = Mathf.Max(plus, turn);
                minus = Mathf.Min(minus, turn);
            }

            for (int i = 2; i <= 3; i++)
            {
                var leg = limbs[i];
                var hip = proxy[leg.A].position;
                var knee = proxy[leg.B].position;
                for (int j = 0; j < 5; j++)
                {
                    float t = .20f * j;
                    var p = Vector3.Lerp(e, w, t);
                    var gap = p - ClosestOnLine(p, hip, knee);
                    float len = gap.magnitude;
                    if (len >= .182f)
                        continue;
                    float rate = Vector3.Dot(gap, slope) * (1f - t) / Mathf.Max(.05f, len);
                    float turn = rate * SoftExcess(.182f - len, .019f) / (rate * rate + .005f);
                    turn *= GlslSmoothStep(.065f, .14f, len);
                    plus = Mathf.Max(plus, turn);
                    minus = Mathf.Min(minus, turn);
                }
            }

            float angle = plus + minus;
            if (smoothedUnarmedGate > .01f)
            {
                var torso = ClosestOnLine(e, low, high);
                float near = 1f - GlslSmoothStep(.198f, .257f, Vector3.Distance(torso, e));
                float rate = Vector3.Dot(slope, e - torso);
                angle += Mathf.Clamp(rate * 45f, -.18f, .18f) * smoothedUnarmedGate * near;
            }

            if (unladenKneel < .95f)
            {
                var front = holder.transform.forward;
                for (int i = 2; i <= 3; i++)
                {
                    var leg = limbs[i];
                    var hip = proxy[leg.A].position;
                    var delta = e - ClosestOnLine(e, hip, proxy[leg.B].position);
                    float depth = Vector3.Dot(delta, front);
                    float d = delta.magnitude;
                    if (d > .222f || depth <= .04f)
                        continue;
                    float rate = Vector3.Dot(slope, front);
                    float turn = rate * SoftExcess(.218f - d, .025f) / (rate * rate + .004f);
                    angle += (1f - unladenKneel) * turn * GlslSmoothStep(.04f, .14f, depth);
                }
            }

            if (unladenKneel > .001f)
            {
                for (int j = 2; j <= 3; j++)
                {
                    var leg = limbs[j];
                    var knee = proxy[leg.B].position;
                    var close = ClosestOnLine(knee, e, w);
                    float gap = Vector3.Distance(close, knee);
                    if (gap >= .204f)
                        continue;
                    var relative = driver[l.B].position - driver[leg.B].position;
                    var lateral = holder.transform.right * leg.SideSign;
                    float side = GlslSmoothStep(-.10f, .09f, Vector3.Dot(relative, lateral));
                    float open = GlslSmoothStep(.008f, .142f, Vector3.Dot(driver[leg.B].position - driver[leg.A].position, lateral));
                    var direction = holder.transform.up * .45f + lateral * Mathf.Lerp(2f * side *
                        (1f - open) - 1f, .86f, HandSupportsWeight(l, leg));
                    float turn = Mathf.Clamp(Vector3.Dot(slope, direction) * 5.6f, -1f, 1f);
                    angle += turn * .16f * (1f - GlslSmoothStep(.075f, .181f, gap)) * unladenKneel;
                }
            }

            if (unladenGroundBlend > 0f)
            {
                var up = holder.transform.up;
                float height = Vector3.Dot(e - holder.transform.position, up);
                float turn = Vector3.Dot(slope, up) * 7f * Mathf.Clamp01((.067f - height) / .07f);
                angle += Mathf.Clamp(turn, -1f, 1f) * unladenGroundBlend * .16f;
            }

            var ownLeg = limbs[l.SideSign < 0f ? 2 : 3];
            var sideAxis = holder.transform.right * l.SideSign;
            var ownHip = proxy[ownLeg.A].position;
            var toLeg = e - ClosestOnLine(e, ownHip, proxy[ownLeg.B].position);
            float outside = GlslSmoothStep(.055f, .110f, Vector3.Dot(toLeg, sideAxis));
            float lateralTurn = Mathf.Clamp(Vector3.Dot(slope, sideAxis) * 8f, -1f, 1f);
            angle += lateralTurn * .155f * outside * (1f - GlslSmoothStep(.16f, .225f, toLeg.magnitude));
            // A re-gripping hand can pass directly across the waistband.
            // Hold the outward elbow correction until the cuff clears it.
            float regrip = GlslSmoothStep(.02f, .46f, smoothedUnarmedGate) * grip;
            if (regrip > .001f)
            {
                var away = ClosestOnLine(low, e, w) - low;
                float close = 1f - GlslSmoothStep(.20f, .29f, away.magnitude);
                float pressure = Mathf.Clamp(Vector3.Dot(slope, away.normalized) * 6f, -1f, 1f);
                angle += pressure * (.112f * close * regrip);
            }

            float pocketRoom = 0f;
            if (stanceLock > .001f && l.SideSign < 0f)
            {
                if (ids.TryGetValue("Bag_L02", out int pouch) && proxy[pouch])
                {
                    var bag = proxy[pouch].position;
                    float distance = Vector3.Distance(bag, ClosestOnLine(bag, e, w));
                    pocketRoom = stanceLock * (1f - GlslSmoothStep(.065f, .145f, distance));
                }

                float frontGap = Vector3.Distance(e, ClosestOnLine(e, low, high));
                float cross = GlslSmoothStep(-.09f, .035f, Vector3.Dot(w - low, holder.transform.right));
                angle -= pocketRoom * 0.126f + stanceLock * cross * (1f - GlslSmoothStep(.182f, .25f, frontGap)) * 0.094f;
            }

            float limit = .30f + .02f * smoothedUnarmedGate + .156f * sprintBlend + pocketRoom * .14f;
            angle = Mathf.Clamp(angle, -limit, limit) * GlslSmoothStep(.028f, .10f, radius);
            angle *= 1f - (l.SideSign < 0f ? lowLeft : lowRight);
            float rateLimit = 2.5f + sprintBlend * 3.1f;
            angle = l.SideSign < 0f ? leftElbow.Follow(angle, rateLimit) : rightElbow.Follow(angle, rateLimit);
            Swivel(l, axis, angle * GlslSmoothStep(.008f, .032f, radius));
        }

        private void SettleUnladenPelvis(float drop)
        {
            if (spine2Index < 0 || chestIndex < 0)
                return;
            int first = source[spine2Index].Parent;
            if (first < 0 || source[first].Parent != sourceRoot || !driver[sourceRoot])
                return;
            var up = holder.transform.up;
            var root = proxy[sourceRoot];
            var chest = proxy[chestIndex];
            Vector3 spine1Shift = driver[first] ? ResolveNativeSpine1Shift(first, out _) : Vector3.zero;
            Vector3 pinned = chest.position - spine1Shift;
            Vector3 lower = (proxy[first].position - root.position).normalized;
            float flat = 1f - GlslSmoothStep(.24f, .85f, Vector3.Dot(lower, up));
            float pelvisHeight = Vector3.Dot(driver[sourceRoot].position - holder.transform.position, up);
            unladenKneel = (1f - flat) * (1f - GlslSmoothStep(.41f, .79f, pelvisHeight)) * (1f - sprintBlend);
            var move = -up * Mathf.Max(drop, unladenKneel * .077f * modelScale);
            float foldForward = Vector3.Dot(pinned - root.position, holder.transform.forward);
            float low = Mathf.Max(lowLeft, lowRight);
            move -= holder.transform.forward * ((.055f + .013f * low) * GlslSmoothStep(.12f, .232f, foldForward) *
                (1f - unladenKneel) * (1f - sprintBlend));
            if (unladenKneel > 0f)
            {
                float Support(Limb leg)
                {
                    Vector3 shin = driver[leg.End].position - driver[leg.B].position;
                    return GlslSmoothStep(-.12f, .082f, Vector3.Dot(shin, up));
                }

                float lateral = Support(limbs[3]) - Support(limbs[2]);
                move += (holder.transform.forward * .072f + holder.transform.right * (lateral * .040f)) * (modelScale * unladenKneel);
            }

            if (flat > 0f)
            {
                // A standing pelvis height offset should not lift the hips
                // into the air once the native pelvis is nearly horizontal.
                var axis = Vector3.ProjectOnPlane(lower, up).normalized;
                var origin = driver[sourceRoot].position;
                var target = origin + axis * (.096f * modelScale) + up * (.018f * modelScale);
                move = Vector3.Lerp(move, target - root.position, flat);
                unladenGroundBlend = flat;
            }

            PlaceRigidTorso(root.position + move);
        }

        private float TranslationRoom(Limb arm, Vector3 change)
        {
            var a = proxy[arm.A].position;
            var e = proxy[arm.B].position;
            var w = proxy[arm.End].position;
            var v = w - a;
            float full = Vector3.Distance(a, e) + Vector3.Distance(e, w);
            float span = full * .983f;
            float extended = GlslSmoothStep(.78f, .965f, v.magnitude / full);
            span = Mathf.Min(span, v.magnitude + Mathf.Lerp(.042f, .003f, extended));
            float ds = change.sqrMagnitude;
            if (ds < 1e-10f || (v - change).sqrMagnitude <= span * span)
                return 1f;
            float along = Vector3.Dot(v, change);
            float spare = Mathf.Max(0f, span * span - v.sqrMagnitude);
            return Mathf.Clamp01((along + Mathf.Sqrt(along * along + ds * spare)) / ds);
        }

        private static Quaternion ShortSwing(Vector3 from, Vector3 to)
        {
            var cross = Vector3.Cross(from, to);
            float w = Mathf.Sqrt(from.sqrMagnitude * to.sqrMagnitude) + Vector3.Dot(from, to);
            if (w <= 1e-8f)
                return Quaternion.FromToRotation(from, to);
            return new Quaternion(cross.x, cross.y, cross.z, w).normalized;
        }

        private void SeatWrist(Limb arm, Vector3 translation)
        {
            var a = proxy[arm.A];
            var b = proxy[arm.B];
            var c = proxy[arm.End];
            var rot = c.rotation;
            var ab = b.position - a.position;
            var bc = c.position - b.position;
            var axis = ab + bc;
            var d = axis - translation;
            float reach = d.magnitude;
            if (reach < .05f || axis.sqrMagnitude < .0025f)
                return;
            var radial = Vector3.ProjectOnPlane(ab, axis);
            if (radial.sqrMagnitude < 1e-9f)
                return;
            var pole = Quaternion.FromToRotation(axis, d) * radial.normalized;
            float along = (ab.sqrMagnitude - bc.sqrMagnitude + reach * reach) / (2f * reach);
            float height = Mathf.Sqrt(Mathf.Max(0f, ab.sqrMagnitude - along * along));
            var upper = d * (along / reach) + pole * height;
            a.rotation = ShortSwing(ab, upper) * a.rotation;
            b.rotation = ShortSwing(c.position - b.position, d - upper) * b.rotation;
            c.rotation = rot;
        }

        // Waist and hand-clearance guides steer directions. The three offset
        // magnitudes come from the bind pose even in a deep lean or full prone.
        private void PlaceRigidTorso(Vector3 preferredHip)
        {
            int mid = source[spine2Index].Parent;
            var root = proxy[sourceRoot];
            var first = proxy[mid];
            var second = proxy[spine2Index];
            var chest = proxy[chestIndex];
            var neck = proxy[neckIndex];
            var head = proxy[headIndex];
            // The equipment anchors describe targets. They may not rewrite the
            // lengths between the spine, neck and head in the finished pose.
            var top = chest.position;
            var chestRotation = chest.rotation;
            var headAim = head.position;
            var headRotation = head.rotation;
            var neckRotation = neck.rotation;
            var hipsL = proxy[limbs[2].A];
            var hipsR = proxy[limbs[3].A];
            var leftRotation = hipsL.rotation;
            var rightRotation = hipsR.rotation;
            var firstRotation = first.rotation;
            var secondRotation = second.rotation;
            // On two-foot support retain the horizontal centre of the
            // original pelvis rather than advancing it by the bind offset.
            float neutral = stanceLock * (1f - leanSupport);
            if (neutral > .001f)
            {
                var stage = holder.transform;
                float rise = sourcePelvisRest.y * modelScale - nativePelvisRest.y;
                var goal = driver[sourceRoot].position + stage.up * (rise - 0.018f * modelScale) + (stage.forward *
                    0.012f + stage.right * 0.006f) * modelScale;
                preferredHip = Vector3.Lerp(preferredHip, goal, neutral);
            }

            Vector3 spine1Shift = ResolveNativeSpine1Shift(mid, out Vector3 v0);
            float lateralBias = 0f;
            if (leanSupport > .001f)
            {
                var stage = holder.transform;
                var nativeSpan = (driver[headIndex].position - spine1Shift) - driver[sourceRoot].position;
                var targetSpan = (headAim - spine1Shift) - preferredHip;
                float ratio = Mathf.Clamp(Vector3.Dot(targetSpan, stage.up) / Mathf.Max(.18f, Vector3.Dot(nativeSpan, stage.up)), .65f, 1f);
                var sideMistake = Vector3.Dot(targetSpan - ratio * nativeSpan, stage.right);
                lateralBias = Mathf.Clamp(sideMistake, -0.042f, 0.050f) * leanSupport;
                preferredHip += stage.right * lateralBias;
            }

            var chord = (top - spine1Shift) - preferredHip;
            var v1 = driver[spine2Index].position - driver[mid].position;
            var v2 = driver[chestIndex].position - driver[spine2Index].position;
            if (v0.sqrMagnitude < 1e-5f) v0 = holder.transform.up * .0473f;
            if (v1.sqrMagnitude < 1e-5f) v1 = holder.transform.up * .16f;
            if (v2.sqrMagnitude < 1e-5f) v2 = holder.transform.up * .18f;
            var chestLocal = Position(source[spine2Index].Bind * source[chestIndex].Rest);
            var a = v0.normalized * (first.localPosition.magnitude * modelScale);
            var b = v1.normalized * (second.localPosition.magnitude * modelScale);
            var c = v2.normalized * (chestLocal.magnitude * modelScale);
            var sum = a + b + c;
            if (sum.sqrMagnitude < .005f)
            {
                var upFallback = holder.transform.up;
                a = upFallback * a.magnitude;
                b = upFallback * b.magnitude;
                c = upFallback * c.magnitude;
                sum = a + b + c;
            }
            if (chord.sqrMagnitude < .005f)
                chord = sum;
            var fit = Quaternion.FromToRotation(sum, chord);
            var axis0 = first.position - root.position;
            var axis1 = second.position - first.position;
            var axis2 = second.TransformVector(chestLocal);
            // Let the pelvis rock about the hip line. Keep its existing roll
            // so a lean does not lift the opposite thigh or lock its knee.
            var hinge = (hipsR.position - hipsL.position).normalized;
            var raw = Vector3.ProjectOnPlane(axis0, hinge);
            var aim = Vector3.ProjectOnPlane(fit * a, hinge);
            var rock = Quaternion.identity;
            if (raw.sqrMagnitude > 1e-6f && aim.sqrMagnitude > 1e-6f)
                rock = Quaternion.Slerp(Quaternion.identity, Quaternion.FromToRotation(raw, aim), .73f);
            var lowerAxis = Vector3.ProjectOnPlane(rock * axis0, hinge);
            var thorax = Vector3.ProjectOnPlane(chest.TransformDirection(neckRestLocalPos), hinge);
            if (lowerAxis.sqrMagnitude > 1e-6f && thorax.sqrMagnitude > 1e-6f)
            {
                float flex = Vector3.SignedAngle(lowerAxis, thorax, hinge);
                rock = Quaternion.AngleAxis(Mathf.Clamp(.57f * flex, -19f, 22f), hinge) * rock;
            }

            var low = fit * a;
            var upper = fit * c;
            var middle = fit * b;
            var bottom = top - upper - middle - low;
            var p1 = bottom + low;
            var p2 = top - upper;
            var up = holder.transform.up;
            float upright = lightArms ? GlslSmoothStep(.67f, .91f, Vector3.Dot(chord.normalized, up)) : 0f;
            float wristDistance = Mathf.Min(Vector3.Distance(p1, proxy[limbs[0].End].position), Vector3.Distance(p1, proxy[limbs[1].End].position));
            float close = upright * (1f - GlslSmoothStep(.215f, .324f, wristDistance));
            p1 -= Vector3.ProjectOnPlane(p1 - first.position, up) * (.75f * close);
            p2 -= Vector3.ProjectOnPlane(p2 - second.position, up) * (.36f * close);
            // A wrist travelling beside the waist needs a small side bend.
            // Limit this to the height of the holster and keep the chest fixed.
            float Reach(Limb arm)
            {
                var delta = proxy[arm.End].position - second.position;
                float side = Vector3.Dot(delta, holder.transform.right) * arm.SideSign;
                float depth = Vector3.Dot(delta, holder.transform.forward);
                return (1f - GlslSmoothStep(.265f, .447f, delta.magnitude)) *
                    (1f - GlslSmoothStep(.065f, .179f, depth)) * GlslSmoothStep(.050f, .132f, side);
            }

            float belt = sideBend.Follow(upright * (Reach(limbs[0]) - Reach(limbs[1])), 6.6f);
            var give = holder.transform.right * (belt * .026f) + up * (Mathf.Abs(belt) * .008f);
            bottom += holder.transform.right * (belt * .030f);
            p1 += give + holder.transform.right * (belt * .013f);
            p2 += give * .86f + holder.transform.right * (belt * .010f);
            // Give a hand passing in front of the belt a little space without
            // pulling the hand or the weapon off the animated grip.
            float HandAtBelt(Limb arm)
            {
                var hand = proxy[arm.End].TransformPoint(arm.SourcePalm);
                float front = Vector3.Dot(hand - p1, holder.transform.forward);
                float r = Vector3.Distance(hand, p1);
                return GlslSmoothStep(-.028f, .066f, front) * (1f - GlslSmoothStep(.195f, .318f, r));
            }

            float clearance = beltTuck.Follow(upright * Mathf.Max(HandAtBelt(limbs[0]), HandAtBelt(limbs[1])), 6.8f);
            var tuck = (up * .010f - holder.transform.forward * .018f) * clearance;
            p1 += tuck;
            p2 += tuck * .52f;
            // During a sprint the supporting forearm swings across the jacket.
            // Bias the bend back only while that arm is close to the chest.
            var cuff = proxy[limbs[0].B].position;
            var wrist = proxy[limbs[0].End].position;
            float reach = Vector3.Distance(top, ClosestOnLine(top, cuff, wrist));
            float near = lightArms ? sprintBlend * (1f - GlslSmoothStep(.145f, .31f, reach)) : 0f;
            var back = holder.transform.forward * (near * .028f);
            p2 -= back;
            p1 -= back;
            bottom -= back;
            float LowReach(Limb arm)
            {
                var direction = proxy[arm.End].TransformPoint(arm.SourcePalm) - root.position;
                float forward = Vector3.Dot(direction, holder.transform.forward);
                float height = Vector3.Dot(direction, up);
                return GlslSmoothStep(.008f, .075f, forward) * (1f - GlslSmoothStep(.105f, .178f, height)) *
                    (1f - GlslSmoothStep(.145f, .284f, direction.magnitude));
            }

            float stow = lowerReach.Follow(upright * (1f - smoothedUnarmedGate) * Mathf.Max(LowReach(limbs[0]), LowReach(limbs[1])), 6.0f);
            var clearanceAtHip = holder.transform.forward * (.032f * stow);
            bottom -= clearanceAtHip;
            p1 -= clearanceAtHip * .65f;
            p2 -= clearanceAtHip * .29f;
            var bracing = holder.transform.forward * (.041f * clearance * smoothedUnarmedGate);
            bottom -= bracing;
            p1 -= bracing;
            p2 -= bracing * .72f;
            // While the stock shoulders counter-rotate, guide the lumbar
            // arc inside the planted pelvis and chest. Never push a boot.
            var stock = (driver[chestIndex].position - spine1Shift) - driver[sourceRoot].position;
            float twist = Vector3.Dot(stock, holder.transform.right);
            float guide = stanceLock * (1f - leanSupport) * GlslSmoothStep(.018f, .057f, twist);
            var inside = (holder.transform.right * .011f - holder.transform.forward * .014f) * guide;
            p1 += inside;
            p2 += inside * .7f;
            // Guides choose directions only. No hand target, chest target
            // or movement state changes any of the local bind distances.
            low = (p1 - bottom).normalized * a.magnitude;
            upper = (top - p2).normalized * c.magnitude;
            middle = (p2 - p1).normalized * b.magnitude;
            Vector3 seat = Vector3.zero;
            if (stanceLock > .0001f)
            {
                var angle = Quaternion.FromToRotation(low + middle + upper, chord);
                var align = Quaternion.Slerp(Quaternion.identity, angle, stanceLock);
                low = align * low;
                middle = align * middle;
                upper = align * upper;
                var target = (preferredHip + spine1Shift) - (top - upper - middle - low);
                seat = Vector3.ClampMagnitude(target, .028f) * stanceLock;
                seat *= Mathf.Min(TranslationRoom(limbs[0], seat), TranslationRoom(limbs[1], seat));
                top += seat;
                var plantedRotation = Quaternion.AngleAxis(-lateralBias * 118f, holder.transform.forward) *
                    Quaternion.AngleAxis(Mathf.Lerp(8f, 12f, leanSupport), hinge);
                rock = Quaternion.Slerp(rock, plantedRotation, stanceLock);
            }

            // During walking and sprinting, keep a transient leg-reach or
            // belt correction from folding the shorter waist. Applies to both
            // unladen and geared Commander so worn torso kits stay just as steady.
            if (commanderTravel > 0f && !ownerPlayer.IsInPronePose)
            {
                float gaitWeight = commanderTravel *
                    GlslSmoothStep(.55f, .93f, ownerPlayer.PoseLevel);
                if (gaitWeight > .001f)
                    GuideWalkingWaist(top, hinge, spine1Shift, a, b, c, gaitWeight, ref low, ref middle, ref upper, ref rock);
            }

            chest.localPosition = chestLocal;
            root.position = top - upper - middle - low;
            root.rotation = rock * root.rotation;
            // The fixed-length lumbar link swivels at the pelvis socket. A
            // lateral bend need not roll the line between both hip joints.
            restLumbarOffset = first.localPosition;
            var swing = Quaternion.FromToRotation(restLumbarOffset, root.InverseTransformDirection(low));
            first.localPosition = swing * restLumbarOffset;
            first.rotation = Quaternion.FromToRotation(axis1, middle) * firstRotation;
            second.rotation = Quaternion.FromToRotation(axis2, upper) * secondRotation;
            chest.rotation = chestRotation;
            hipsL.rotation = leftRotation;
            hipsR.rotation = rightRotation;
            if (seat.sqrMagnitude > 1e-10f)
            {
                SeatWrist(limbs[0], seat);
                SeatWrist(limbs[1], seat);
            }

            neck.localPosition = neckRestLocalPos;
            head.localPosition = headRestLocalPos;
            neck.rotation = neckRotation;
            var from = head.position - neck.position;
            var to = headAim - neck.position;
            if (from.sqrMagnitude > 1e-6f && to.sqrMagnitude > 1e-6f)
                neck.rotation = Quaternion.FromToRotation(from, to) * neckRotation;
            head.rotation = headRotation;
            restoreSpineNodes = true;
        }

        private int walkWaistFrame;
        private Vector3 walkLower, walkMiddle, walkUpper;
        private Quaternion walkHips;

        // Work in the player's moving frame. Only the relative bend and roll
        // are bounded. A step up, a turn or a change of floor still travels
        // with the actor. No delay or scaling is applied to the gun or the feet.
        private void GuideWalkingWaist(Vector3 top, Vector3 hinge, Vector3 spine1Shift, Vector3 a, Vector3 b, Vector3 c,
            float amount, ref Vector3 low, ref Vector3 middle, ref Vector3 upper, ref Quaternion rock)
        {
            var stage = holder.transform;
            var turn = stage.rotation;
            var inv = Quaternion.Inverse(turn);
            var up = stage.up;
            var origin = driver[sourceRoot].position + spine1Shift;
            float rise = sourcePelvisRest.y * modelScale - nativePelvisRest.y;
            var hips = origin + up * (rise - .018f * modelScale) + stage.forward * (.036f * modelScale);
            var desired = top - hips;
            if (desired.sqrMagnitude < .001f) desired = up;
            // Use the undisturbed native arc, independent of the support leg.
            var center = Vector3.RotateTowards(up, desired.normalized, .51f, 0f);
            // The gear socket is forward of the native spine. Re-aiming the
            // shorter chain at it on every footfall doubles the running lean.
            // Keep the lateral line of the fitted body and take pitch from the
            // actual native spine, so the two gaits share a continuous basis.
            float running = sprintBlend;
            if (running > 0f)
            {
                var right = stage.right;
                var sagittal = Vector3.ProjectOnPlane(driver[chestIndex].position - origin, right);
                if (sagittal.sqrMagnitude > .01f)
                {
                    float pitch = Vector3.SignedAngle(up, sagittal, right);
                    float angle = Mathf.Clamp(pitch * .51f + 20f, 0f, 39f);
                    var target = Quaternion.AngleAxis(angle, right) * up;
                    var roll = Vector3.Dot(center, right);
                    target = target * Mathf.Sqrt(Mathf.Max(0f, 1f - roll * roll)) + right * roll;
                    center = Vector3.Slerp(center, target, running).normalized;
                }
            }
            var fit = Quaternion.FromToRotation(a + b + c, center);
            int frame = Time.frameCount;
            bool same = frame == walkWaistFrame;
            bool follow = frame >= walkWaistFrame && (frame - walkWaistFrame) <= 4 && walkLower.sqrMagnitude > .5f;
            float dt = same ? 0f : Mathf.Clamp(Time.deltaTime, 0f, .06f);
            Vector3 Guide(Vector3 section, Vector3 original, ref Vector3 last)
            {
                // Keep the three bind lengths even through start and stop.
                var aim = inv * Vector3.RotateTowards(center, fit * original.normalized, .17f, 0f);
                if (follow) aim = Vector3.RotateTowards(last, aim, Mathf.Lerp(1.65f, 1.4f, running) * dt, 0f);
                last = aim.normalized;
                return Vector3.Slerp(section.normalized, turn * last, amount).normalized * original.magnitude;
            }
            low = Guide(low, a, ref walkLower);
            middle = Guide(middle, b, ref walkMiddle);
            upper = Guide(upper, c, ref walkUpper);
            // A rapid weapon raise during braking can move the chest sideways
            // before the hips turn. Let the chain yaw at the chest instead of
            // transporting that change to both legs. Preserve height and length.
            var span = low + middle + upper;
            var plane = Vector3.ProjectOnPlane(span, up);
            float horizontal = plane.magnitude;
            if (horizontal > .035f && Vector3.Dot(plane, stage.forward) > .012f)
            {
                float shift = Vector3.Dot(top - origin - span, stage.right);
                float correction = Mathf.Sign(shift) * Mathf.Max(0f, Mathf.Abs(shift) - .010f);
                if (Mathf.Abs(correction) > .0001f)
                {
                    float side = Vector3.Dot(plane, stage.right);
                    float reach = Mathf.Max(.88f * horizontal, Mathf.Abs(side));
                    float want = Mathf.Clamp(side + correction, -reach, reach);
                    var goal = stage.right * want + stage.forward * Mathf.Sqrt(Mathf.Max(0f, horizontal * horizontal - want * want));
                    float active = amount * GlslSmoothStep(.035f, .080f, horizontal) *
                        GlslSmoothStep(.012f, .047f, Vector3.Dot(plane, stage.forward));
                    var yaw = Quaternion.AngleAxis(Vector3.SignedAngle(plane, goal, up) * active, up);
                    low = yaw * low;
                    middle = yaw * middle;
                    upper = yaw * upper;
                }
            }

            var sourceRotation = proxy[sourceRoot].rotation;
            var desiredRotation = inv * Quaternion.Slerp(Quaternion.AngleAxis(8f, hinge), rock, running * .72f) * sourceRotation;
            walkHips = follow ? Quaternion.RotateTowards(walkHips, desiredRotation, 175f * dt) : desiredRotation;
            rock = Quaternion.Slerp(rock, turn * walkHips * Quaternion.Inverse(sourceRotation), amount);
            walkWaistFrame = frame;
        }
    }
}
