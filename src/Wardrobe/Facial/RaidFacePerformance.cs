using System;
using EFT;
using UnityEngine;

namespace Gfl2.Destroyer
{
    internal static partial class FacialExpressionEngine
    {
        private sealed partial class RaidPerformance
        {
            RaidNativeFace bank;
            FacialChannelMap schema;
            float[] neutral, target, smoothed, final, native;
            bool protectedEyes, male, wasEquipment, wasMoving;
            int evaluated = -1, lastSignal = -1;
            float bagAt = -90, equipAt = -90, restAt = -90, lastState = -90, began = -90;
            float nextVitals, nextCheck, storyStart, storyDuration, storyRate;
            float hRatio = 1, lowEnergy, nextStory, nativeStart, nativeUntil, nativeEnter, nativeTail;
            float poseLevel, stateWeight, atRest, settling, afterRun = -90, injury, switchUntil;
            internal float nativeWeight, nativePhase, blinkValue, voiceStress;
            NativeFaceTake activeTake, story;
            FacialMood lastMood;
            SignatureAction previousAction;
            internal bool Active => bank != null && lastVisible > 0;

            internal void Invalidate()
            {
                UnbindCharacter();
                lastVisible = -90; lastEye = -90; evaluated = gazeFrame = -1;
                nextFix = 0; waitingForArrival = false; look = LookReason.None;
            }

            bool Bind(PresentationMotion motion, FacialChannelMap map)
            {
                if (ReferenceEquals(map, schema)) return bank != null;
                schema = map;
                bank = RaidNativeFace.For(motion.SourceModel, map.NativeShapeNames);
                if (bank == null) return false;
                int n = motion.ShapeCount;
                neutral = new float[n]; target = new float[n]; smoothed = new float[n];
                final = new float[n]; native = new float[n];
                // Time zero excludes the legacy periodic blink. Do not carry barracks
                // presentation weights from an inspection camera into a live raid.
                motion.SampleBaseFaceWeights(false, 0f, 0f, 0f, neutral);
                protectedEyes = !bank.Blink &&
                    Math.Min(Read(neutral, FacialSlot.EyeCloseDownL), Read(neutral, FacialSlot.EyeCloseDownR)) > 68f;
                male = map.Archetype == FacialArchetype.MaleCommander;
                mouth = new MouthMap(map.NativeShapeNames, bank);
                Invalidate();
                return true;
            }

            void ResetVisible(ActorFacialState st, float now)
            {
                if (persona != null && lastVisible >= 0f)
                {
                    float away = now - lastVisible;
                    if (away < 0f) { tears = reveal = redLevel = 0; ClearEyeBeat(); }
                    else
                    {
                        if (!CommanderEvent.Down) tears *= Mathf.Exp(-away / .89f);
                        if (now >= openUntil) reveal *= Mathf.Exp(-away / .182f);
                        if (now >= guardUntil) redLevel = 0f;
                    }
                    nextPatient = stillInSight = 0f; hadSight = false;
                }
                Array.Copy(neutral, smoothed, neutral.Length);
                st.SmoothedEyeYawDeg = st.SmoothedEyePitchDeg = 0;
                st.WasGazingAtTarget = false;
                st.SmoothedLipOpen = st.VoiceEndAt > now ? st.SmoothedLipOpen : 0;
                nextFix = 0; nextVitals = 0; nextCheck = 0; lastEye = -90;
                noticed = contactUntil = -90;
                nextBlink = now + Roll(.65f, 3.82f); blinkAt = lastBlink = -90;
                blinkValue = 0; doubleAt = -90; gestureAt = -90;
                nextGesture = now + Roll(2.25f, 5.10f);
                nextStory = now + Roll(5.35f, 10.15f);
                restAt = now - Roll(0, 1.9f); storyDuration = 0;
                storyRate = Roll(.78f, 1.07f);
                lastState = now; began = now; lastSignal = -1; lastMood = FacialMood.Neutral;
                activeTake = NativeFaceTake.Rest;
                alert = focus = aim = gear = listen = settling = 0;
                priorVoice = talk = voiceStress = 0;
                if (now - shot > 3f) heat = 0;
                if (now - lastVisible > 7f && now - impact > 4f && now - shot > 4f && now - report > 3f)
                { tension = 0; exert = 0; strain = 0; }
                waitingForArrival = false; arrived = -90; look = LookReason.None;
                wasEquipment = wasMoving = false;
                atRest = 1f;
            }

            void ObserveBody(ActorFacialState st, float now, float dt)
            {
                Player p = st.CachedPlayer;
                bool breathLock = false, tired = false, sprint = false, raised = false, low = false;
                float velocity = 0, pose = 1;
                var a = p != null ? p.ProceduralWeaponAnimation : null;
                var gun = p != null ? p.HandsController as Player.FirearmController : null;
                if (p != null)
                {
                    Vector3 v = p.Velocity;
                    velocity = Mathf.Min(8f, Mathf.Sqrt(v.x * v.x + v.z * v.z));
                    if (p.MovementContext != null)
                    {
                        sprint = p.IsSprintEnabled && velocity > 1.25f;
                        low = p.IsInPronePose;
                        pose = p.PoseLevel;
                    }
                    if (p.Physical != null)
                    {
                        tired = p.Physical.Exhausted;
                        breathLock = p.Physical.HoldingBreath;
                    }
                    raised = (a != null && a.IsAiming) || (gun != null && gun.IsAiming);
                    shoulderLeft = a != null && a.InLeftStance;
                    if (now >= nextVitals)
                    {
                        nextVitals = now + .16f;
                        if (p.HealthController != null)
                            hRatio = Sat(p.HealthController.GetBodyPartHealth(EBodyPart.Common, false).Normalized);
                    }
                    if (now >= nextCheck)
                    {
                        nextCheck = now + .088f;
                        var action = SignatureAction.Idle;
                        if (gun != null && gun.CurrentOperation != null)
                        {
                            var op = gun.CurrentOperation;
                            if (gun.IsInReloadOperation() || op is Player.FirearmController.LauncherReload) action = SignatureAction.Reload;
                            else if (op is Player.FirearmController.UtilityOperation || op is Player.FirearmController.LauncherUtilityOperation)
                                action = SignatureAction.Inspect;
                            else if (op is Player.FirearmController.SpawnOperation || op is Player.FirearmController.Remove)
                                action = SignatureAction.Switch;
                        }
                        bool active = action == SignatureAction.Reload || action == SignatureAction.Inspect ||
                            p.HandsController is Player.MedsController;
                        if (active && !wasEquipment && now - task > .6f) WeaponTask(now, false);
                        if (active && !raised && now - shot > .45f)
                            taskEnd = Mathf.Max(taskEnd, now + .38f);
                        if (!active && wasEquipment && now - malfunction > 1.5f)
                            taskEnd = Mathf.Min(taskEnd, now + .12f);
                        if (action == SignatureAction.Switch && previousAction != action && now - began > .42f)
                            switchUntil = now + .53f;
                        wasEquipment = active; previousAction = action;
                    }
                }
                scope = false;
                if (raised && a != null)
                {
                    // On an uninitialised weapon there is no current sight. Never borrow
                    // the global optic camera for another actor.
                    if (a.ScopeAimTransforms != null && a.AimIndex >= 0 && a.AimIndex < a.ScopeAimTransforms.Count)
                        scope = a.CurrentScope.IsOptic;
                }
                if (raised && !aimed) { equipAt = now; nextFix = 0; scan = -90; }
                if (!raised && aimed) { cleanRelease = now; nextFix = 0; }
                if (pose < .56f && !crouched) { posGuard = now; nextFix = 0; }
                crouched = low || pose < .56f;
                poseLevel = Follow(poseLevel, crouched ? 1 : 0, dt, .27f, .37f);
                aimed = raised;
                bool moving = velocity > 1.35f;
                if (wasMoving && !moving && speed > 1.12f) { afterRun = now; nextFix = 0; }
                wasMoving = moving; running = sprint || velocity > 3.85f; spent = tired;
                speed = Follow(speed, velocity, dt, .14f, .4f);
                if (now - shot > .40f) heat *= Mathf.Exp(-dt / .82f);
                bool fire = now - shot < 1.36f;
                float shortLoad = Sat((velocity - .55f) / 4.6f);
                float pulse = Mathf.Max(shortLoad * .68f, running ? 1 : 0);
                exert = Follow(exert, Mathf.Max(tired ? .98f : 0, pulse), dt, .79f, 5.6f);
                lowEnergy = Follow(lowEnergy, tired ? 1 : Sat((.65f - hRatio) / .47f), dt, .40f, 2.2f);
                heldBreath = Follow(heldBreath, breathLock && raised ? 1 : 0, dt, .13f, .33f);
                tension = Follow(tension, Mathf.Max(raised ? .72f : .04f, fire ? .86f : shortLoad * .47f), dt, .27f, 5.65f);
                strain = Follow(strain, Mathf.Max(lowEnergy, now < st.PainUntil ? 1f : 0), dt, .10f, 3.7f);
                injury = Sat((.91f - hRatio) / .67f);
                load = Sat(Mathf.Max(exert, Mathf.Max(strain, .34f * tension + .30f * heat)));
                breathPhase += dt * 6.2831853f * (.209f + .47f * load + .084f * alert) * (1 - heldBreath * .85f);
                if (breathPhase > 6.2831853f) breathPhase -= 6.2831853f;
                inhale = (.5f - .5f * Mathf.Cos(breathPhase)) * (1 - heldBreath * .92f);
                aim = Follow(aim, raised ? 1 : 0, dt, .105f, .16f);
                gear = Follow(gear, now < taskEnd && !raised && !fire ? 1f : 0f, dt, .12f, .26f);
                bool hear = now >= heard && now < heardEnd && phraseEnd < now && !fire;
                listen = Follow(listen, hear ? heardWeight : 0, dt, .17f, .38f);
                isBag = false;
                if (st.IsFriendly && !st.IsLocal && p != null &&
                    EchelonRuntime.TryGetMember(p.ProfileId, out var member) && member != null)
                    isBag = member.IsBagOpenByCommander;
                if (isBag && bagAt < 0) { bagAt = now; if (now - lastBag > .4f) lastBag = now; }
                if (!isBag) bagAt = -90;
            }

            FacialMood Decide(ActorFacialState st, float now, out float weight)
            {
                if (impact > phrase && impact > recovery && now - impact < 2.45f &&
                    (st.EventMood == FacialMood.FriendlySmile || st.EventMood == FacialMood.AffectionWarm ||
                     st.EventMood == FacialMood.Cheerful || st.EventMood == FacialMood.AlertTense))
                    st.EventUntil = Mathf.Min(now, st.EventUntil);
                ResolveRaidMood(st, st.CachedPlayer, now, out var mood, out weight);
                critical = mood == FacialMood.WeakExhausted;
                bool emergency = now < st.PainUntil || critical;
                if (now - shot < 1.25f && shot >= malfunction || aimed)
                {
                    // A shot must not leave a smiling or lookout face pinned under voice priority.
                    if (!emergency)
                    {
                        weight = Mathf.Max(.85f, heat);
                        mood = FacialMood.CombatFocus;
                    }
                    if (now - shot < .25f || aimed)
                    {
                        st.IsLookoutScanning = false;
                        if (st.EventPriority <= 5 && st.EventMood != FacialMood.ShockedHurt &&
                            st.EventMood != FacialMood.PainBurst && st.EventMood != FacialMood.WeakExhausted)
                            st.EventUntil = Mathf.Min(st.EventUntil, now);
                    }
                }
                else if (!emergency && now - impact < 3.8f && impact > phrase && impact > recovery &&
                    (mood == FacialMood.FriendlySmile || mood == FacialMood.AffectionWarm || mood == FacialMood.Cheerful))
                { mood = FacialMood.CombatFocus; weight = .85f; }
                else if (!emergency && now - malfunction < 1.46f && shot < malfunction)
                { mood = FacialMood.ShockedHurt; weight = .88f; }
                else if (!emergency && now < taskEnd && mood != FacialMood.ShockedHurt && mood != FacialMood.AnxiousWorried)
                { mood = FacialMood.AlertTense; weight = .83f; }
                else if (!emergency && now - scan < 5.5f && (mood == FacialMood.Neutral || mood == FacialMood.AlertTense))
                { mood = FacialMood.AlertTense; weight = .86f; }
                else if (!emergency && (now - report < 1.45f || now < switchUntil) && mood == FacialMood.Neutral)
                { mood = FacialMood.AlertTense; weight = .72f; }
                if (now > st.LookoutScanUntil) st.IsLookoutScanning = false;
                return mood;
            }

            bool FastState(FacialMood m)
                => m == FacialMood.CombatFocus || m == FacialMood.FierceProtect || m == FacialMood.AngryFierce;

            void UpdateState(ActorFacialState st, FacialMood mood, float strength, float now, float dt)
            {
                bool combat = FastState(mood);
                bool reactive = mood == FacialMood.PainBurst || mood == FacialMood.ShockedHurt;
                bool guarding = mood == FacialMood.AlertTense;
                float stimulus = combat ? .94f : reactive ? .88f : guarding ? .64f : critical ? .35f : .03f;
                alert = Follow(alert, Mathf.Max(tension * .71f, stimulus), dt, reactive ? .045f : .136f, .62f);
                focus = Follow(focus, combat ? (aimed || now - shot < .70f ? 1f : .72f) : guarding ? .57f : .04f, dt, .093f, .40f);
                float output = mood == FacialMood.Neutral ? .13f : strength;
                stateWeight = Follow(stateWeight, output, dt, .16f, .38f);
                atRest = Follow(atRest, !combat && !reactive && !critical && now > phraseEnd && !isBag &&
                    speed < 1f && listen < .05f && !guarding && now - report > 3f && now > taskEnd ? 1 : 0, dt, 1.1f, .15f);
                resting = Follow(resting, now - afterRun < 2.8f ? 1 : 0, dt, .23f, 1.7f);
                settling = Window(now - cleanRelease, .17f, .11f, .74f);
                if (mood != lastMood) lastState = now;
                st.LastResolvedMood = mood;
                st.LastMoodWeight = strength * FacialConfig.Intensity;
            }

            internal bool Render(ActorFacialState st, PresentationMotion motion, SkinnedMeshRenderer renderer,
                FacialChannelMap map, float[] last, float now, float dt)
            {
                if (!Bind(motion, map) || last.Length < motion.ShapeCount) return false;
                BindCharacter(st, renderer);
                if (evaluated != Time.frameCount)
                {
                    if (lastVisible < 0 || (now - lastVisible > .58f && Time.frameCount - evaluated > 8) || now < lastVisible)
                    {
                        ResetVisible(st, now);
                        dt = .016f;
                    }
                    evaluated = Time.frameCount; lastVisible = now;
                    if (persona != null) SampleSpeechClock(st, now);
                    ObserveBody(st, now, dt);
                    var mood = Decide(st, now, out float weight);
                    if (persona != null) ChooseReaction(st, ref mood, ref weight, now, dt);
                    UpdateState(st, mood, weight, now, dt);
                    Speak(st, now, dt);
                    living?.Evaluate(st, now, dt);
                    SampleTakes(st, mood, now, dt);
                    BodyAccents(st, mood, now, dt);
                    if (persona != null) PerformReaction(st, now);
                    living?.Perform(st, now, dt);
                    FinishFace(st, mood, now, dt);
                    lastMood = mood;
                }
                for (int i = 0; i < final.Length; i++)
                {
                    float v = final[i];
                    if (Mathf.Abs(last[i] - v) < .045f) continue;
                    renderer.SetBlendShapeWeight(i, v);
                    last[i] = v;
                }
                if (persona != null) ApplySignatureEyes(renderer);
                living?.Draw(renderer);
                return true;
            }
        }
    }
}
