using Comfort.Common;
using EFT;
using UnityEngine;

namespace Gfl2.Destroyer
{
    internal static partial class FacialExpressionEngine
    {
        private enum LookReason : byte
        {
            None, Rest, Resolve, Walk, Head, Scan, Check, Aim, OwnFire, Hurt, Sound, Speaker,
            Commander, Cue, Inspect, Contact, Breath
        }

        private sealed partial class RaidPerformance
        {
            // Eye rest axes are set by the original model rig. This controller changes only
            // the two eye local rotations after the native body has solved its pose.
            internal LookReason look;
            internal float nextFix, fixAt = -90, fixX, fixY, scanSide = 1f, nextMicro, microX, microY;
            internal float arrived = -90, attention, dwell, browSide, lastYaw, lastTurn = -90;
            internal int fixation, gazeFrame = -1;
            private bool waitingForArrival;
            private int previousStep;
            private float headStill, posGuard = -90, lastEye = -90;
            private static readonly int coverLayers = LayerMask.GetMask("LowPolyCollider", "HighPolyWithTerrainCollider",
                "Terrain", "Interactive", "HighPolyCollider");
            private float nextContactCheck, noticed = -90, acknowledge = -90, contactUntil = -90, contactCooldown;
            private Vector3 facePoint;

            bool EyeContact(ActorFacialState st, Transform head, float now)
            {
                if (st.IsLocal || !st.IsFriendly || st.CachedPlayer == null || speed > .82f || alert > .30f ||
                    tension > .29f || now - phraseEnd < .75f || now - report < 3f || now < heardEnd ||
                    now < st.EventUntil || now < st.GazeAtCommanderUntil || isBag || now < taskEnd)
                {
                    noticed = contactUntil = -90;
                    return false;
                }
                if (now >= nextContactCheck && (now < contactUntil || now >= contactCooldown))
                {
                    nextContactCheck = now + .16f;
                    var main = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance?.MainPlayer : null;
                    if (main == null || main == st.CachedPlayer)
                    { noticed = contactUntil = -90; return false; }
                    Vector3 eyes = main.PlayerBones?.Head != null ? main.PlayerBones.Head.position : main.Position + Vector3.up * 1.55f;
                    var delta = head.position - eyes;
                    float d2 = delta.sqrMagnitude;
                    if (d2 < .25f || d2 > 17.64f || Vector3.Dot(delta.normalized, main.LookDirection) < .961f ||
                        Vector3.Dot(-delta.normalized, FaceForward(head, TurnedHead, YawedHead)) < .53f ||
                        (coverLayers != 0 && Physics.Linecast(eyes, head.position, coverLayers, QueryTriggerInteraction.Ignore)))
                    {
                        noticed = -90;
                        if (now < contactUntil) contactUntil = Mathf.Min(contactUntil, now + .18f);
                        return false;
                    }
                    facePoint = eyes;
                    if (noticed < 0) noticed = now + Roll(.23f, .62f);
                    if (now >= noticed && now >= contactCooldown)
                    {
                        acknowledge = now; contactUntil = now + Roll(1.15f, 2.4f);
                        contactCooldown = now + Roll(11f, 19.5f);
                        noticed = -90;
                    }
                }
                if (now >= contactUntil || !Point(head, facePoint, 6.2f, out float h, out float v)) return false;
                Track(now, LookReason.Contact, h, v, .83f);
                return true;
            }

            void Fix(float now, LookReason reason, int step, float x, float y, float hold, float power)
            {
                float distance = Mathf.Abs(fixX - x) + Mathf.Abs(fixY - y);
                if (reason != look || step != previousStep || distance > .95f)
                {
                    bool acquire = distance > .38f || reason != look;
                    if (acquire)
                    {
                        fixAt = now; fixation++; nextMicro = now + Roll(.23f, .52f);
                        microX = microY = 0;
                        attention = power;
                        browSide = Mathf.Abs(x) > .46f ? Mathf.Sign(x) : Sign();
                        dwell = Roll(.26f, .73f);
                        waitingForArrival = power > .02f;
                        if (distance > 5.6f && reason != LookReason.Aim && reason != LookReason.OwnFire &&
                            reason != LookReason.Scan && now - lastBlink > 1.55f && Roll(0, 1) < .26f)
                            nextBlink = Mathf.Min(nextBlink, now + Roll(.10f, .22f));
                    }
                }
                look = reason; previousStep = step;
                fixX = x; fixY = y; nextFix = now + hold;
            }

            bool Point(Transform head, Vector3 pos, float cap, out float yaw, out float pitch)
            {
                if (TurnedHead || YawedHead)
                {
                    Vector3 v = ToFaceLocal(head, pos, TurnedHead, YawedHead);
                    yaw = pitch = 0;
                    if (v.sqrMagnitude < .0025f || v.normalized.z < .45f) return false;
                    yaw = Mathf.Atan2(v.x, v.z) * Mathf.Rad2Deg * .22f;
                    pitch = Mathf.Atan2(v.y, Mathf.Max(.01f, Mathf.Sqrt(v.x * v.x + v.z * v.z))) * Mathf.Rad2Deg * .18f;
                }
                else if (!ComputeHeadLocalGazeAngles(head, pos, cap, 4.1f, out yaw, out pitch)) return false;
                yaw = Mathf.Clamp(yaw * 1.33f, -cap, cap);
                pitch = Mathf.Clamp(pitch * 1.32f, -4.1f, 4.1f);
                return true;
            }

            void Track(float now, LookReason why, float x, float y, float power)
            {
                if (look != why || Mathf.Abs(x - fixX) + Mathf.Abs(y - fixY) > 2.8f && now - fixAt > .40f)
                    Fix(now, why, 0, x, y, .16f, power);
                else { fixX = x; fixY = y; nextFix = now + .07f; }
            }

            void Pick(ActorFacialState st, float now, Transform head)
            {
                float x, y;
                float spoken = now - phrase;
                bool talking = now < phraseEnd + .15f;
                float fireAge = now - shot;
                float sinceHit = now - impact;
                if (now < st.PainUntil || sinceHit < .34f)
                {
                    Fix(now, LookReason.Hurt, 0, 0, -.28f, .06f, .04f);
                    return;
                }
                var owner = st.CachedPlayer;
                bool raising = persona != null && owner != null && (owner.ProceduralWeaponAnimation?.IsAiming == true ||
                    (owner.HandsController as Player.FirearmController)?.IsAiming == true);
                if (aimed || raising || fireAge < .95f || heldBreath > .6f)
                {
                    var reason = aimed || raising ? LookReason.Aim : LookReason.OwnFire;
                    if (look != reason || now >= nextFix)
                    {
                        float drift = aimed && !scope && heldBreath < .5f ? .18f : .04f;
                        Fix(now, reason, 0, Roll(-drift, drift), Roll(-drift, drift), Roll(.54f, 1.1f), 0);
                    }
                    return;
                }
                if (persona != null && PatientGaze(st, head, now)) return;
                if (now < taskEnd && !critical)
                {
                    float f = now - task;
                    float inspect = now - malfunction < 1.83f ? 1f : 0f;
                    if (f < .13f) Fix(now, LookReason.Check, 0, .25f * side, -.62f, .05f, .26f);
                    else if (f < .78f + inspect * .34f)
                        Fix(now, LookReason.Check, 1, shoulderLeft ? -1.68f : 1.68f, -5.5f, .1f, .93f);
                    else if (now < taskEnd - .26f)
                        Fix(now, LookReason.Check, 2, shoulderLeft ? -.30f : .30f, -3.72f, .1f, .64f);
                    else Fix(now, LookReason.Check, 3, 0, -.4f, .1f, .75f);
                    return;
                }
                if (critical)
                {
                    if (look != LookReason.Breath || now >= nextFix)
                        Fix(now, LookReason.Breath, 0, Roll(-1.8f, 1.8f), Roll(-3.2f, -.9f), Roll(1.5f, 3.1f), .18f);
                    return;
                }
                if (now < reportEnd && now - report > .055f && Point(head, soundPoint, 7.3f, out x, out y))
                {
                    Track(now, LookReason.Sound, x, y, .92f);
                    return;
                }
                if (talking && spoken < 1.6f)
                {
                    if (intent == RaidIntent.Left || intent == RaidIntent.Right)
                    {
                        Fix(now, LookReason.Cue, 1, (intent == RaidIntent.Left ? -1f : 1f) *
                            (spoken < 1.08f ? 7.15f : 4.42f), .25f, .2f, .96f);
                        return;
                    }
                    if (intent == RaidIntent.Inspect || intent == RaidIntent.Check)
                    {
                        Fix(now, LookReason.Inspect, 0, side * 1.6f, spoken < .88f ? -4.72f : -2.6f, .15f, .85f);
                        return;
                    }
                }
                if (talking && (intent == RaidIntent.Engage || intent == RaidIntent.Forward) ||
                    fireAge < 1.65f || running && speed > 4.7f || sinceHit < 1.58f)
                {
                    if (look != LookReason.Resolve || now >= nextFix)
                        Fix(now, LookReason.Resolve, 0, Roll(-.72f, .72f), Roll(-.28f, .37f), Roll(.48f, 1.13f), .38f);
                    return;
                }
                if (now >= heard && now < heardEnd && !talking && Point(head, speakerPoint, 6.8f, out x, out y))
                {
                    Track(now, LookReason.Speaker, x, y, heardWeight);
                    return;
                }
                if (now - scan < 5.5f && !running && fireAge > 1.65f)
                {
                    float t = now - scan;
                    // Check two separate areas, make a small corrective fixation, then
                    // return through the first sector. There is no continuous scan wave.
                    if (t < .86f) Fix(now, LookReason.Scan, 1, scanSide * 6.8f, .92f, .14f, .90f);
                    else if (t < 1.53f) Fix(now, LookReason.Scan, 2, scanSide * 5.05f, -.78f, .14f, .63f);
                    else if (t < 2.04f) Fix(now, LookReason.Scan, 3, scanSide * 1.3f, .15f, .14f, .42f);
                    else if (t < 3.31f) Fix(now, LookReason.Scan, 4, -scanSide * 7.45f, .48f, .14f, 1.08f);
                    else if (t < 4.18f) Fix(now, LookReason.Scan, 5, -scanSide * 5.54f, -1.37f, .14f, .54f);
                    else if (t < 4.97f) Fix(now, LookReason.Scan, 6, scanSide * 3.25f, .26f, .14f, .76f);
                    else Fix(now, LookReason.Scan, 7, 0, -.12f, .12f, .44f);
                    return;
                }
                if (persona != null && LineGlance(now)) return;
                if (st.IsFriendly && !st.IsLocal && now < st.GazeAtCommanderUntil && !running &&
                    !(persona != null && (CommanderEvent.Down || assigned)))
                {
                    var main = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance?.MainPlayer : null;
                    if (main != null && st.CachedPlayer != main)
                    {
                        Vector3 cmd = main.PlayerBones?.Head != null ? main.PlayerBones.Head.position : main.Position + Vector3.up * 1.55f;
                        float ds = (cmd - head.position).sqrMagnitude;
                        if (ds > .16f && ds <= 196f && Point(head, cmd, 6.8f, out x, out y))
                        {
                            float b = now - lastBag;
                            if (isBag && b > 1.68f && b < 12f)
                            {
                                float beat = Mathf.Repeat(b - 1.68f, 3.81f);
                                if (beat < 1.04f) { x *= .38f; y = -3.7f; }
                            }
                            Track(now, LookReason.Commander, x, y, .72f);
                            return;
                        }
                    }
                }
                if (EyeContact(st, head, now)) return;
                if (now - lastTurn < .25f && Mathf.Abs(headTurn) > .19f && !talking)
                {
                    Track(now, LookReason.Head, Mathf.Clamp(headTurn * 4.6f, -4.6f, 4.6f), -.18f, .66f);
                    return;
                }
                if (talking && (intent == RaidIntent.Listen || intent == RaidIntent.Watch || intent == RaidIntent.Warn))
                {
                    if (look != LookReason.Cue || now >= nextFix || fixAt < phrase)
                    {
                        float u = look == LookReason.Cue && Mathf.Abs(fixX) > 2.2f ? -Mathf.Sign(fixX) : accentSide;
                        float amount = intent == RaidIntent.Warn ? 3.25f : 6.4f;
                        Fix(now, LookReason.Cue, 0, u * Roll(amount * .37f, amount), Roll(-1.27f, 1.23f),
                            Roll(.73f, 1.51f), Roll(.60f, .98f));
                    }
                    return;
                }
                if (talking && intent == RaidIntent.Disagree && spoken < 1.24f)
                {
                    Fix(now, LookReason.Cue, 2, accentSide * 3.86f, -1.4f, .1f, .78f);
                    return;
                }
                LookReason pick = speed > 1.35f ? LookReason.Walk : LookReason.Rest;
                if (pick == look && now < nextFix) return;
                // Uneven fixations with a bias to looking forward; a long hold can stay quiet.
                bool center = Mathf.Abs(fixX) > 2.7f || Roll(0, 1) < (talking ? .46f : .30f);
                float direction = Mathf.Abs(fixX) > 1f ? -Mathf.Sign(fixX) : Sign();
                float max = pick == LookReason.Walk ? 2.55f : talking ? 3.6f : 5.55f;
                float yaw = center ? Roll(-.86f, .86f) : direction * Roll(max * .54f, max);
                float pitch = center ? Roll(-.78f, .54f) : Roll(-1.65f, 1.05f);
                if (headLow) pitch -= .87f;
                if (talking && intent == RaidIntent.Command) { yaw *= .52f; pitch *= .6f; }
                Fix(now, pick, 0, yaw, pitch, Roll(.92f, 2.90f) * (1f - .43f * alert), center ? .40f : .75f);
            }

            internal bool Gaze(ActorFacialState st, float now, float dt, Transform head, Transform left,
                Transform right, Quaternion l0, Quaternion r0)
            {
                if (bank == null || lastVisible < 0) return false;
                if (now - lastVisible > .55f || (protectedEyes && reveal < .30f))
                {
                    st.SmoothedEyeYawDeg = st.SmoothedEyePitchDeg = 0;
                    st.WasGazingAtTarget = false;
                    left.localRotation = l0; right.localRotation = r0; nextFix = 0;
                    return true;
                }
                if (gazeFrame != Time.frameCount)
                {
                    gazeFrame = Time.frameCount;
                    Vector3 forward = FaceForward(head, TurnedHead, YawedHead);
                    float yaw = Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg;
                    float pitch = Mathf.Asin(Mathf.Clamp(forward.y, -1, 1)) * Mathf.Rad2Deg;
                    if (now - lastEye < .18f)
                    {
                        float turn = Mathf.DeltaAngle(lastYaw, yaw);
                        float v = turn / Mathf.Max(.009f, dt);
                        headTurn = Follow(headTurn, Mathf.Abs(turn) < 25 ? Mathf.Clamp(v / 176f, -1, 1) : 0, dt, .075f, .075f);
                        if (Mathf.Abs(headTurn) > .44f) lastTurn = now;
                        headStill = Follow(headStill, pitch, dt, 5f, 5f);
                        headLow = pitch < headStill - 10f;
                    }
                    else { headTurn = 0; headStill = pitch; nextFix = 0; }
                    lastEye = now; lastYaw = yaw;
                    if (living != null) living.Orient(st,now,head);
                    else Pick(st, now, head);
                    bool locked = look == LookReason.Aim || look == LookReason.OwnFire || look == LookReason.Hurt;
                    if (living == null && now >= nextMicro)
                    {
                        float scale = locked ? 0 : (critical ? .35f : 1);
                        microX = Roll(-.26f, .26f) * scale; microY = Roll(-.17f, .17f) * scale;
                        nextMicro = now + Roll(.42f, 1.04f);
                    }
                    float tau = locked ? .038f : (critical ? .154f : .044f);
                    if (living != null && !locked && !critical)
                        tau = look == LookReason.Sound ? .056f :
                            look == LookReason.Commander || look == LookReason.Speaker || look == LookReason.Contact ?
                            .082f : .102f;
                    float h = Mathf.Clamp(fixX + (locked ? 0 : microX), -7.6f, 7.6f);
                    float p = Mathf.Clamp(fixY + (locked ? 0 : microY), -5.6f, 4.2f);
                    st.SmoothedEyeYawDeg = Follow(st.SmoothedEyeYawDeg, h, dt, tau, tau);
                    st.SmoothedEyePitchDeg = Follow(st.SmoothedEyePitchDeg, p, dt, tau, tau);
                    st.WasGazingAtTarget = !locked && look != LookReason.Rest && look != LookReason.Walk;
                    if (waitingForArrival && Mathf.Abs(st.SmoothedEyeYawDeg - h) + Mathf.Abs(st.SmoothedEyePitchDeg - p) < .54f)
                    {
                        waitingForArrival = false;
                        arrived = now + Roll(.056f, .125f);
                    }
                }
                Quaternion delta = Quaternion.Euler(-st.SmoothedEyePitchDeg, st.SmoothedEyeYawDeg, 0);
                delta = LocalEye(delta, TurnedHead, YawedHead);
                Quaternion a = l0 * delta, b = r0 * delta;
                left.localRotation = a; right.localRotation = b;
                return true;
            }
        }
    }
}
