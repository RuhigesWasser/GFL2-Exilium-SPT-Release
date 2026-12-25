using Comfort.Common;
using EFT;
using UnityEngine;

namespace Gfl2.Destroyer
{
    internal static partial class FacialExpressionEngine
    {
        private sealed partial class RaidPerformance
        {
            sealed partial class TrioFace
            {
                // LoungeLife/gaze.json and ResidentAttention: use the observing
                // actor's feet for range, head for the actual target and 180° front
                // sector. This is visual only and never modifies the AI's steering.
                const float NearRadius=3f, NearExit=3.25f, NearEase=.30f;
                internal float nearYaw, nearPitch, nearWeight, nearDistance;
                internal bool nearby;
                internal string nearReason="none";
                int nearFrame=-1,nearId;
                float nearUpdated=-100,nearSeen=-100,nearStart=-100,stepStarted=-100;
                Vector3 nearPoint;
                bool inside;
                internal float NeckGain => neckGain;
                internal float EyeGain => eyeGain;

                bool Calm(ActorFacialState st,Player other,float now,out bool urgent)
                {
                    var a=owner; var doll=st.CachedPlayer;
                    urgent=true;
                    if (st.IsLocal || !st.IsFriendly || st.IsPortrait || other==null || other==doll ||
                        other.PlayerBody==null || other.HealthController==null || !other.HealthController.IsAlive ||
                        doll==null || doll.IsYourPlayer || doll.AIData?.BotOwner?.Memory?.HaveEnemy==true ||
                        doll.AIData?.BotOwner?.Memory?.IsUnderFire==true || doll.HealthController==null || !doll.HealthController.IsAlive ||
                        !FacialConfig.EyeGazeEnabled || !Rendering.RaidWorldReady.IsBattleRaid ||
                        CommanderEvent.Down || a.assigned || a.treating || a.hasPatient || a.forceGuard ||
                        a.aimed || a.underFire || a.scope || a.nowFiring || a.running || doll.IsSprintEnabled ||
                        doll.ProceduralWeaponAnimation?.IsAiming==true ||
                        (doll.HandsController as Player.FirearmController)?.IsAiming==true ||
                        now<st.PainUntil || a.critical || a.isBag || now<a.taskEnd ||
                        now-a.report<1.15f || now-a.shot<1.8f || now-a.impact<1.8f ||
                        now-a.allyFell<3.1f || now-a.commanderHit<2.6f || now-a.scan<5.5f ||
                        a.reaction==Response.Aid || a.reaction==Response.Defend || a.reaction==Response.Distress ||
                        a.reaction==Response.Tears || a.reaction==Response.Impact) return false;
                    urgent=false;
                    var vel=doll.Velocity;
                    float planar=vel.x*vel.x+vel.z*vel.z;
                    // A stationary guard often shifts her feet while turning in place.
                    // Do not drop then reacquire the same face on such a short step.
                    // A new target still requires a settled posture.
                    if (planar>.84f*.84f)
                    {
                        if (stepStarted<0)stepStarted=now;
                        if (!inside || planar>2.55f*2.55f || now-stepStarted>.44f) return false;
                    }
                    else stepStarted=-100;
                    bool selfContact = inside && a.cueLabel == "Contact" && a.reaction == Response.Voice;
                    if (a.speed>(inside?1.62f:.82f) || a.tension>.35f ||
                        (!selfContact && a.alert>.47f) || a.gear>.13f || a.heat>.16f || a.heldBreath>.12f ||
                        now-a.report<2.4f || now-a.shot<2.75f || now-a.impact<2.6f) return false;
                    // Only idle proximity starts tracking. An existing follow
                    // may continue through that same person's calm conversation.
                    if (now<st.VoiceEndAt) return inside && ReplyToPlayer(st,now);
                    if (now<a.heardEnd && a.heardBody!=other.PlayerBody.GetInstanceID()) return false;
                    if (now<st.EventUntil && (st.EventMood==FacialMood.AlertTense ||
                        st.EventMood==FacialMood.AngryFierce || st.EventMood==FacialMood.CombatFocus ||
                        st.EventMood==FacialMood.ShockedHurt || st.EventMood==FacialMood.FierceProtect)) return false;
                    return true;
                }

                internal void Sense(ActorFacialState st,Transform head,float now)
                {
                    if (nearFrame==Time.frameCount) return;
                    nearFrame=Time.frameCount;
                    float dt=now-nearUpdated; nearUpdated=now;
                    if (dt<0 || dt>.35f)
                    { nearYaw=nearPitch=nearWeight=0; nearStart=nearSeen=stepStarted=-100; nearby=inside=false;dt=.016f; }
                    dt=Mathf.Clamp(dt,.0001f,.10f);
                    var main=Singleton<GameWorld>.Instantiated?Singleton<GameWorld>.Instance?.MainPlayer:null;
                    float wantYaw=0,wantPitch=0,goal=0;
                    bool calm=Calm(st,main,now,out bool urgent);
                    bool found=false;
                    if (calm)
                    {
                        Vector3 r=main.Position-st.CachedPlayer.Position;
                        float dist2=r.sqrMagnitude;
                        nearDistance=Mathf.Sqrt(dist2);
                        var front=FaceForward(head,turned,yawed);
                        r.y=0;front.y=0;
                        float dot=Vector3.Dot(front.normalized,r.normalized);
                        if (dist2<=(inside?NearExit*NearExit:NearRadius*NearRadius) &&
                            r.sqrMagnitude>.065f && dot>=(inside?-.044f:0f))
                        {
                            int id=main.PlayerBody.GetInstanceID();
                            Vector3 face=Face(main);
                            if (Visible(head,face,id,now))
                            {
                                if (nearId!=id || !inside || now-nearSeen>.22f)nearStart=now;
                                nearPoint=face; nearId=id;nearSeen=now;found=true;
                            }
                            else if (inside && nearId==id && now-nearSeen<.14f)found=true;
                            nearReason=found?"acquiring":"occluded";
                        }
                        else nearReason=dot<0?"behind":"range";
                    }
                    else nearReason=urgent?"priority":"occupied";

                    bool before=nearby;
                    inside=found;
                    nearby=found && now-nearStart>=.13f;
                    if (nearby)
                    {
                        var local=ToFaceLocal(head,nearPoint,turned,yawed);
                        float h=Mathf.Atan2(local.x,local.z)*Mathf.Rad2Deg;
                        float v=Mathf.Atan2(local.y,Mathf.Max(.01f,Mathf.Sqrt(local.x*local.x+local.z*local.z)))*Mathf.Rad2Deg;
                        // Same off-axis falloff as the lounge. Do not let the chin
                        // cross a raised weapon or twist the doll's torso backward.
                        goal=Sat(120f/Mathf.Max(.01f,2*Mathf.Abs(h)));
                        float headGain=.70f;
                        float total=NeckGain+(1-NeckGain)*headGain*headGain;
                        wantYaw=Mathf.Clamp(h*total,-31f,31f);
                        wantPitch=Mathf.Clamp(v*total,-14f,17f);
                        if(!before)owner.acknowledge=now;
                        owner.contactUntil=now+.21f;
                        nearReason="near";
                    }
                    else
                    {
                        nearStart=found?nearStart:-100;
                        owner.contactUntil=-100;
                    }
                    float tau=urgent?.048f:NearEase*.57f;
                    nearWeight=Follow(nearWeight,goal,dt,tau,tau);
                    float turn=urgent?.044f:.112f;
                    nearYaw=Follow(nearYaw,wantYaw*goal,dt,nearby?.186f:turn,nearby?.186f:turn);
                    nearPitch=Follow(nearPitch,wantPitch*goal,dt,nearby?.186f:turn,nearby?.186f:turn);
                    if (Mathf.Abs(nearYaw)<.012f && !nearby)nearYaw=0;
                    if (Mathf.Abs(nearPitch)<.012f && !nearby)nearPitch=0;
                    if (!nearby && nearWeight<.001f)nearWeight=0;
                }

                bool NearLook(ActorFacialState st,Transform head,float now)
                {
                    if (!nearby || nearId==0 || st.IsLocal || !st.IsFriendly) return false;
                    var p=ToFaceLocal(head,nearPoint,turned,yawed);
                    if (p.sqrMagnitude<.035f || p.normalized.z<-.12f) return false;
                    float yaw=Mathf.Atan2(p.x,p.z)*Mathf.Rad2Deg;
                    float pitch=Mathf.Atan2(p.y,Mathf.Max(.01f,Mathf.Sqrt(p.x*p.x+p.z*p.z)))*Mathf.Rad2Deg;
                    float take=Ease(Mathf.Min(1,nearWeight*2.2f));
                    float eye=EyeGain+(.72f-EyeGain)*Ease((28-Mathf.Abs(yaw))/27f);
                    float h=Mathf.Clamp(yaw*eye,-6.65f,6.65f);
                    float v=Mathf.Clamp(pitch*.42f,-3.75f,2.8f);
                    Set(now,LookReason.Contact,"nearby",take*h,take*v,.82f,nearId);
                    return true;
                }
            }
        }
    }
}
