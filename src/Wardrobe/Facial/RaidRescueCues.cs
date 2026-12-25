using System;
using Comfort.Common;
using EFT;
using UnityEngine;

namespace Gfl2.Destroyer
{
    internal static partial class FacialExpressionEngine
    {
        // The patient is the actual local commander in this raid. Never infer a down,
        // a revival or the rescuer from a voice filename or a health percentage.
        static class CommanderEvent
        {
            internal static int Sequence;
            internal static float DownAt = -100, UpAt = -100;
            internal static bool Down;
            internal static int Helper;
            static float next, standingSince = -1;
            static int patient;

            internal static void Clear()
            {
                Down = false;
                DownAt = UpAt = -100;
                standingSince = -1;
                Helper = patient = 0;
                next = 0;
                Sequence++;
            }

            internal static void Start(Player main, float now)
            {
                if (main == null || !main.IsYourPlayer || main.PlayerBody == null ||
                    !FacialConfig.PersonalRaidFaces || !Rendering.RaidWorldReady.IsBattleRaid) return;
                int id = main.PlayerBody.GetInstanceID();
                if (Down && patient == id) return;
                patient = id;
                Sequence++;
                Down = true;
                DownAt = now;
                UpAt = -100;
                standingSince = -1;
                Helper = 0;
                next = now + .10f;
            }

            internal static void Recover(Player main, Player helper, float now)
            {
                if (main == null || !main.IsYourPlayer || main.PlayerBody == null ||
                    main.PlayerBody.GetInstanceID() != patient || EchelonRuntime.AllowCommanderGenuineDeath) return;
                if (Down)
                {
                    Down = false;
                    UpAt = now;
                    standingSince = -1;
                    next = now + .20f;
                }
                if (now - UpAt < 1f && helper != null && helper.PlayerBody != null)
                    Helper = helper.PlayerBody.GetInstanceID();
            }

            // Covers late visibility and the existing KeepMeAlive bridge. A one-frame
            // loss of the external state must not cause an apparent recovery.
            internal static void Tick(GameWorld world, float now)
            {
                if (!FacialConfig.PersonalRaidFaces || world == null || !Rendering.RaidWorldReady.IsBattleRaid ||
                    EchelonRuntime.ActiveMembers.Count == 0)
                {
                    if (patient != 0) Clear();
                    return;
                }
                if (now < next && now >= DownAt) return;
                next = now + .095f;
                Player main = world.MainPlayer;
                if (main == null || main.PlayerBody == null || main.HealthController == null ||
                    !main.HealthController.IsAlive || EchelonRuntime.AllowCommanderGenuineDeath)
                {
                    if (patient != 0) Clear();
                    return;
                }
                if (patient != 0 && (main.PlayerBody.GetInstanceID() != patient || now < DownAt)) Clear();
                if (EchelonRuntime.IsCommanderDowned || EchelonRescueSystem.IsActorDowned(main))
                {
                    standingSince = -1;
                    Start(main, now);
                }
                else if (Down)
                {
                    if (standingSince < 0) standingSince = now;
                    else if (now - standingSince > .16f) Recover(main, null, now);
                }
                else if (patient != 0 && now - UpAt > 9f) Clear();
            }
        }

        // Keep the ordinary signal history on a clothing swap. Release only the
        // per-renderer attachments, including the two authored left-eye poses.
        internal static void ReleaseRaidFace(int bodyId)
        {
            if (StatesByBody.TryGetValue(bodyId, out var state)) state.Performance?.UnbindCharacter();
        }

        private sealed partial class RaidPerformance
        {
            int companionId;
            float personalLoss = -100, apologyAt = -100, reachedExit = -100;
            internal void FriendlyHit(float now) { apologyAt = now; }
            internal void Evacuated(float now) { reachedExit = now; }

            internal void ReplyToCommander(ActorFacialState st, string label, float now, float duration)
            {
                if (label == "Praise_DollRescueSave" && CommanderEvent.Helper == st.BodyId &&
                    now - CommanderEvent.UpAt < 9f) HeardCommand(label, now, duration);
                if (label == "Apology_FriendlyFire" && now - apologyAt < 7f)
                {
                    HeardCommand(label, now, duration);
                    apologyAt = -100;
                }
            }

            // A31028/519, /527 and /528 distinguish the three witnesses. An
            // anonymous casualty call is not sufficient to identify their friend.
            internal void Witness(Player witness, Player patient, float now)
            {
                if (patient == null || patient.PlayerBody == null || !EchelonRuntime.TryGetMember(patient.ProfileId, out var peer) ||
                    peer == null || peer.Player != patient || peer.CharacterSlug != "faelynn" ||
                    (witness.Position - patient.Position).sqrMagnitude > 144f) return;
                if (witness.PlayerBones?.Head == null || patient.PlayerBones?.Head == null) return;
                if (coverLayers != 0 && Physics.Linecast(witness.PlayerBones.Head.position, patient.PlayerBones.Head.position,
                    coverLayers, QueryTriggerInteraction.Ignore)) return;
                companionId = patient.PlayerBody.GetInstanceID();
                personalLoss = now;
            }

            internal void RecoveredAlly(int id, float now)
            {
                if (id != companionId) return;
                companionId = 0; personalLoss = -100;
                if (allyFell <= now) allyFell = -100;
            }

            float allyFell = -100, commanderHit = -100, tearAt = -100;
            int attentionTarget;
            float noticeTime = -100, followedAt = -100, helpedAt = -100;
            string sceneCue, listenerCue;
            float sceneTime = -100, listenerTime = -100, listenerEnd = -100;
            bool helperNow, treating, witnessed, closeEnough, assigned, closer, highTrust, attendingOther;
            float mainDistance, trustAt, lookThrough, checkFrom, assistEnded = -100;
            int knownSequence = -1;
            Vector3 patientPosition;
            bool hasPatient;
            float nextPatient, stillInSight;
            bool hadSight;
            internal void Alarm(float now, bool fromCommander, bool direct)
            {
                if (fromCommander) commanderHit = now;
                else allyFell = now;
                if (direct) { noticeTime = now; nextFix = 0; }
            }
            internal void HeardCommand(string label, float now, float seconds)
            {
                if (String.IsNullOrEmpty(label)) return;
                listenerCue = label;
                listenerTime = now;
                listenerEnd = now + Mathf.Clamp(seconds, .85f, 5.5f);
            }
            internal void RememberScene(string label, float now)
            {
                if (sceneCue == label && now - sceneTime < .28f) return;
                sceneCue = label;
                sceneTime = now;
            }

            bool ObserveSquad(ActorFacialState st, float now)
            {
                attendingOther = assigned = treating = helperNow = hasPatient = closer = false;
                mainDistance = 999;
                Player actor = st.CachedPlayer;
                if (st.IsLocal || !st.IsFriendly || actor == null ||
                    !EchelonRuntime.TryGetMember(actor.ProfileId, out var member) ||
                    member == null || member.Player != actor || !member.IsAlive || member.IsDowned)
                {
                    witnessed = false;
                    return false;
                }
                if (now >= trustAt)
                {
                    highTrust = IsHighAffinityDoll(st.BoundCharId);
                    trustAt = now + 1.5f;
                }
                var main = trackedWorld != null ? trackedWorld.MainPlayer : null;
                if (main == null || main == actor || main.HealthController == null ||
                    !main.HealthController.IsAlive || EchelonRuntime.AllowCommanderGenuineDeath)
                {
                    witnessed = false;
                    return false;
                }
                assigned = member.HasUrgentRescueTask && member.RescueTargetPlayer != null;
                if (assigned)
                {
                    helperNow = member.IsPrimaryRescuer && member.RescueTargetPlayer == main;
                    treating = member.IsPrimaryRescuer && member.ReviveChannelStartTime > 0f;
                    attendingOther = treating && member.RescueTargetPlayer != main;
                }
                if (knownSequence != CommanderEvent.Sequence)
                {
                    knownSequence = CommanderEvent.Sequence;
                    witnessed = closeEnough = false;
                    helpedAt = assistEnded = tearAt = -100;
                    attentionTarget = 0; hadSight = false; nextPatient = stillInSight = 0;
                }
                bool down = CommanderEvent.Down;
                bool resumed = now >= CommanderEvent.UpAt && now - CommanderEvent.UpAt < 6.8f;
                if (!(down || resumed || assigned || now - commanderHit < 3.8f)) return true;
                mainDistance = (main.Position - actor.Position).sqrMagnitude;
                closer = mainDistance <= 6.5f * 6.5f;
                bool near = mainDistance <= 30f * 30f;
                Player targetPlayer = assigned && (!down || attendingOther) ? member.RescueTargetPlayer : main;
                int targetId = targetPlayer != null && targetPlayer.PlayerBody != null ? targetPlayer.PlayerBody.GetInstanceID() : 0;
                if (attentionTarget != targetId)
                {
                    attentionTarget = targetId;
                    nextPatient = stillInSight = 0; hadSight = false;
                }
                if (targetPlayer != null && (near || assigned))
                {
                    patientPosition = targetPlayer.PlayerBones?.Head != null
                        ? targetPlayer.PlayerBones.Head.position
                        : targetPlayer.Position + Vector3.up * (down || assigned ? .44f : 1.47f);
                    hasPatient = true;
                    if (now >= nextPatient)
                    {
                        nextPatient = now + .14f;
                        Vector3 eyes = actor.PlayerBones?.Head != null ? actor.PlayerBones.Head.position
                            : actor.Position + Vector3.up * 1.45f;
                        hadSight = coverLayers == 0 || !Physics.Linecast(eyes, patientPosition, coverLayers,
                            QueryTriggerInteraction.Ignore);
                        if (hadSight) stillInSight = now + .22f;
                    }
                }
                if (down && (near || helperNow))
                {
                    if (!witnessed)
                    {
                        witnessed = true;
                        // Distance delays recognition. Do not repeat the startle on re-entry.
                        followedAt = CommanderEvent.DownAt + (helperNow ? .035f :
                            .075f + Mathf.Min(.48f, Mathf.Sqrt(mainDistance) * .014f));
                        if (noticeTime >= CommanderEvent.DownAt - .10f && noticeTime <= CommanderEvent.DownAt + .25f)
                            followedAt = Mathf.Min(followedAt, noticeTime + .105f);
                        nextFix = 0;
                    }
                    bool nearPatient = targetPlayer == main && (helperNow && treating && closer ||
                        hadSight && mainDistance < (highTrust ? 225f : 100f));
                    if (!closeEnough && nearPatient)
                    {
                        closeEnough = true;
                        tearAt = Mathf.Max(now, followedAt);
                    }
                    if (helperNow && treating && closer) helpedAt = now;
                }
                if (resumed && (witnessed || st.BodyId == CommanderEvent.Helper))
                {
                    if (assistEnded < 0f)
                    {
                        assistEnded = CommanderEvent.UpAt;
                        if (st.EventMood == FacialMood.AnxiousWorried && st.EventPriority <= 7 &&
                            phrase < assistEnded && allyFell < assistEnded) st.EventUntil = Mathf.Min(st.EventUntil, now);
                        nextFix = 0;
                    }
                }
                return true;
            }
            bool PatientGaze(ActorFacialState st, Transform head, float now)
            {
                if (!hasPatient || now < checkFrom || now >= lookThrough || now > stillInSight ||
                    now - impact < .35f || aimed || now - shot < .95f || critical ||
                    !Point(head, patientPosition, 7.1f, out var x, out var y)) return false;
                float strength = running ? .48f : treating ? .97f : .81f;
                Track(now, LookReason.Commander, x * strength, y * strength, strength);
                return true;
            }
        }
    }
}
