using Comfort.Common;
using EFT;
using UnityEngine;

namespace Gfl2.Destroyer
{
    internal static partial class FacialExpressionEngine
    {
        private sealed partial class RaidPerformance
        {
            // The default Destroyer head has Y forward and -Z up; AgentSSR0101 has a -13.14 deg Y bind axis.
            // Transform only the local gaze frame and two local eye deltas. Neither weapon nor body moves here.
            bool TurnedHead => living != null && living.Rotated;
            bool YawedHead => living != null && living.Yawed;
            const float AgentYawCos = 0.9738177f, AgentYawSin = 0.2273304f;
            static Vector3 FaceForward(Transform head, bool turned, bool yawed) =>
                turned ? head.up : yawed ? head.forward * AgentYawCos - head.right * AgentYawSin : head.forward;
            static Vector3 ToFaceLocal(Transform head, Vector3 point, bool turned, bool yawed)
            {
                Vector3 p = head.InverseTransformPoint(point);
                if (turned) return new Vector3(p.x, -p.z, p.y);
                if (yawed) return new Vector3(AgentYawCos * p.x + AgentYawSin * p.z, p.y, -AgentYawSin * p.x + AgentYawCos * p.z);
                return p;
            }
            static Quaternion LocalEye(Quaternion q, bool swapped, bool yawed)
            {
                if (swapped) return new Quaternion(q.x, q.z, -q.y, q.w);
                if (yawed) return new Quaternion(AgentYawCos * q.x - AgentYawSin * q.z, q.y, AgentYawSin * q.x + AgentYawCos * q.z, q.w);
                return q;
            }

            // Exactly one destination per frame. Offline actor poses provide
            // brows, eyelids and lips, never a second eye rotation or iris scale.
            // Only numeric ids and short-lived observations survive an update.
            int heardBody;
            internal void RememberSpeaker(int id)
            {
                if (living != null) heardBody=id;
            }

            sealed partial class TrioFace
            {
                internal bool Rotated => turned;
                internal bool Yawed => yawed;
                internal string purpose="forward";
                internal int acquisitions, sourceBody;
                internal float destinationX, destinationY;
                int rayBody=-1;
                bool clear;
                float nextRay=-100, lastSample=-100;
                float lastClear=-100, savedX, savedY;
                float moveAt=-100, turnUntil=-100, turnAmount, turnAt=-100;
                Vector3 direction;
                bool addressed;
                int dialogueEdition=-1;
                float lastScan=-100, sweep;
                float rememberedTalk=-100;
                int talkBody;

                void Set(float now,LookReason reason,string subject,float h,float v,float attention,int id=0)
                {
                    h=Mathf.Clamp(h,-7.1f,7.1f); v=Mathf.Clamp(v,-4.2f,3.2f);
                    bool change=subject!=purpose || reason!=owner.look || sourceBody!=id;
                    float distance=Mathf.Abs(h-owner.fixX)+Mathf.Abs(v-owner.fixY);
                    if (change)
                    {
                        acquisitions++;
                        purpose=subject;sourceBody=id;
                        owner.fixAt=now;owner.fixation++;
                        owner.waitingForArrival=attention>.02f && distance>.32f;
                        owner.dwell=.51f;
                        if (Mathf.Abs(h)>.30f) owner.browSide=Mathf.Sign(h);
                    }
                    // A walking target moves continuously. Ignore sub-pixel jitter of
                    // the head skeleton while it is stationary. Zero is always exact.
                    if (change || Mathf.Abs(owner.fixX-h)>.19f || h==0f) owner.fixX=h;
                    if (change || Mathf.Abs(owner.fixY-v)>.16f || v==0f) owner.fixY=v;
                    destinationX=owner.fixX;destinationY=owner.fixY;
                    owner.look=reason;owner.attention=attention;
                    owner.microX=owner.microY=0;
                }

                bool AimAt(Transform head,Vector3 point,float gain,out float h,out float v)
                {
                    h=v=0;
                    Vector3 p=ToFaceLocal(head,point,turned,yawed);
                    if (p.sqrMagnitude<.003f || p.normalized.z<.5f) return false;
                    float yaw=Mathf.Atan2(p.x,p.z)*Mathf.Rad2Deg;
                    float pitch=Mathf.Atan2(p.y,Mathf.Max(.01f,Mathf.Sqrt(p.x*p.x+p.z*p.z)))*Mathf.Rad2Deg;
                    // Saturate smoothly near the socket limits. A target in the
                    // centre or at the same height should not trigger a search.
                    float x=Mathf.Max(0,Mathf.Abs(yaw)-.42f)*gain;
                    float y=Mathf.Max(0,Mathf.Abs(pitch)-2.0f)*gain;
                    h=Mathf.Sign(yaw)*x/Mathf.Sqrt(1+x*x/47.61f);
                    v=Mathf.Sign(pitch)*y/Mathf.Sqrt(1+y*y/12.25f);
                    return true;
                }

                bool Visible(Transform head, Vector3 point, int id,float now)
                {
                    if (rayBody!=id || now>=nextRay)
                    {
                        clear=coverLayers==0 || !Physics.Linecast(head.position,point,coverLayers,QueryTriggerInteraction.Ignore);
                        rayBody=id;nextRay=now+.105f;
                    }
                    return clear;
                }

                static Vector3 Face(Player actor) => actor.PlayerBones?.Head!=null ?
                    actor.PlayerBones.Head.position : actor.Position + Vector3.up*1.55f;

                bool Partner(ActorFacialState st,Transform head,float now,Player other,int id,LookReason role,
                             string label,float radius,float weight,float dip)
                {
                    if (other==null || other==st.CachedPlayer || id==st.BodyId || other.HealthController==null ||
                        !other.HealthController.IsAlive) return false;
                    Vector3 pt=Face(other);float d2=(pt-head.position).sqrMagnitude;
                    if (d2<.12f || d2>radius*radius || !AimAt(head,pt,.88f,out float x,out float y)) return false;
                    if (!Visible(head,pt,id,now))
                    {
                        // Do not track a hidden pawn. Coast briefly at its last visible
                        // location, then release the fixation if the obstruction persists.
                        if (sourceBody!=id || now-lastClear>.16f) return false;
                        x=savedX;y=savedY;
                    }
                    else { lastClear=now; savedX=x; savedY=y; }
                    Set(now,role,label,x*(1-.40f*dip),Mathf.Lerp(y,-2.05f,dip),weight,id);
                    return true;
                }

                float BashfulBreak(ActorFacialState st,float now)
                {
                    // One short vertical break on a specific flustered line, followed
                    // by the previous fixation. No random side or per-syllable shifts.
                    var a=owner;var script=a.cadence;
                    if (script==null || !script.Base.Selected || script.Base.Conflicting || a.underFire ||
                        script.Base.Actor!=st.BoundCharId || !FacialConfig.SpokenRaidFaces ||
                        a.forceGuard || a.treating || a.assigned || now-a.impact<1.5f ||
                        (edition==a.speechEdition && interrupted>0) || now>=st.VoiceEndAt) return 0;
                    float t=now-st.VoiceStartedAt;
                    for (int k=0;k<script.Beats.Length;k++)
                    {
                        var b=script.Beats[k];
                        if (b.Tone!=LineTone.Shy) continue;
                        float len=b.End-b.Start;
                        if (len<1.18f) return 0;
                        float mark=script.Flush && script.Beats.Length==2 ? b.End-1.60f :
                            Mathf.Clamp(b.Accent,b.Start+.60f,b.End-.52f);
                        return Window(t-mark+.32f,.29f,.26f,.47f)*Ease((b.End-t)/.31f);
                    }
                    return 0;
                }

                bool ReplyToPlayer(ActorFacialState st,float now)
                {
                    var a=owner;
                    if (st.IsLocal || !st.IsFriendly || a.running || a.assigned || CommanderEvent.Down) return false;
                    if (now<st.GazeAtCommanderUntil) return true;
                    if (a.cadence==null || now>=st.VoiceEndAt || a.cadence.Base.Actor!=st.BoundCharId ||
                        !FacialConfig.SpokenRaidFaces || !addressed || dialogueEdition!=a.speechEdition) return false;
                    return a.intent==RaidIntent.Answer || a.intent==RaidIntent.Question ||
                        a.intent==RaidIntent.Talk || a.intent==RaidIntent.Wounded || a.intent==RaidIntent.Relief;
                }
                internal void Address(string key,int current)
                {
                    dialogueEdition=current;
                    addressed=key.StartsWith("interactions/tactical/doll_cmd/",System.StringComparison.Ordinal) ||
                              key.StartsWith("interactions/solo_duo/",System.StringComparison.Ordinal) ||
                              key.StartsWith("interactions/tactical/doll_companion/",System.StringComparison.Ordinal);
                }

                internal void Orient(ActorFacialState st,float now,Transform head)
                {
                    var a=owner;
                    if (now-lastSample>.42f || now<lastSample)
                    {
                        rayBody=-1;nextRay=lastClear=turnUntil=turnAt=rememberedTalk=moveAt=-100;
                        talkBody=0;sourceBody=0;direction=Vector3.zero;
                    }
                    lastSample=now;
                    Sense(st,head,now);
                    float sinceShot=now-a.shot;
                    float sinceHit=now-a.impact;
                    float t=now-a.phrase;
                    bool talking=t>=0 && now<a.phraseEnd+.1f;
                    Player actor=st.CachedPlayer;
                    bool sight=a.aimed || (actor!=null && (actor.ProceduralWeaponAnimation?.IsAiming==true ||
                         (actor.HandsController as Player.FirearmController)?.IsAiming==true));
                    if (sight || sinceShot<.95f || a.heldBreath>.6f)
                    { Set(now,sight?LookReason.Aim:LookReason.OwnFire,sight?"sight":"barrel",0,0,0);return; }
                    if (now<st.PainUntil || sinceHit<.34f)
                    { Set(now,LookReason.Hurt,"impact",0,-.42f,.08f);return; }
                    float x,y;
                    if (now<a.reportEnd && now-a.report>.06f &&
                        AimAt(head,a.soundPoint,.65f,out x,out y))
                    { Set(now,LookReason.Sound,"muzzle",x,y,.94f);return; }
                    if (a.hasPatient && now>=a.checkFrom && now<a.lookThrough && now<=a.stillInSight &&
                        !a.critical && AimAt(head,a.patientPosition,.82f,out x,out y))
                    { Set(now,LookReason.Commander,"casualty",x,y,a.treating?.97f:.84f);return; }
                    if (now<a.taskEnd && !a.critical)
                    {
                        float depth=Window(now-a.task,.17f,Mathf.Max(.06f,a.taskEnd-a.task-.53f),.36f);
                        Set(now,LookReason.Check,"weapon",depth*(a.shoulderLeft?-1.12f:1.12f),-4f*depth,.82f);
                        return;
                    }
                    if (a.critical)
                    {Set(now,LookReason.Breath,"fatigue",0,-1.54f,.23f);return;}
                    if (talking && t<1.48f && (a.intent==RaidIntent.Left || a.intent==RaidIntent.Right))
                    {
                        float shift=Window(t,.12f,.88f,.46f);
                        Set(now,LookReason.Cue,"named side",shift*(a.intent==RaidIntent.Left?-5.6f:5.6f),0,.9f);
                        return;
                    }
                    if ((talking && t<1.38f && (a.intent==RaidIntent.Inspect || a.intent==RaidIntent.Check)) ||
                        (a.isBag && a.bagAt>0 && now-a.bagAt<1.62f))
                    {
                        float time=a.isBag?now-a.bagAt:t;
                        Set(now,LookReason.Inspect,"equipment",0,-3.55f*Window(time,.2f,.71f,.44f),.78f);
                        return;
                    }
                    if (sinceShot<1.6f || sinceHit<1.42f || a.running ||
                        talking && (a.intent==RaidIntent.Engage || a.intent==RaidIntent.Forward))
                    { Set(now,LookReason.Resolve,"front",0,0,.36f); return; }

                    if (now>=a.heard && now<a.heardEnd && !talking && a.heardBody!=0 &&
                        StatesByBody.TryGetValue(a.heardBody,out var speaker) && !speaker.IsPortrait &&
                        (speaker.IsLocal || speaker.IsFriendly) && speaker.VoiceEndAt>now &&
                        Partner(st,head,now,speaker.CachedPlayer,a.heardBody,LookReason.Speaker,"speaker",13f,a.heardWeight,0))
                    { rememberedTalk=now; talkBody=a.heardBody;return; }

                    // Explicit lookout order only. One measured check in each sector.
                    // Do not continue the path after a real report or a weapon action.
                    if (now>=a.scan && now-a.scan<5.5f && a.report<a.scan && a.task<a.scan && !a.isBag)
                    {
                        if (lastScan!=a.scan)
                        {
                            lastScan=a.scan;
                            sweep=Mathf.Abs(a.fixX)>.94f ? Mathf.Sign(a.fixX) : (a.shoulderLeft?-1f:1f);
                        }
                        float v=now-a.scan;
                        float left=Window(v,.24f,1.29f,.49f);
                        float right=Window(v-2.42f,.29f,1.55f,.55f);
                        Set(now,LookReason.Scan,left>0?"sector A":right>0?"sector B":"scan centre",
                            sweep*(left-right)*5.18f,0,.82f);return;
                    }

                    float dip=talking?BashfulBreak(st,now):0;
                    var main=Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance?.MainPlayer : null;
                    if (ReplyToPlayer(st,now) && main!=null && main.PlayerBody!=null &&
                        Partner(st,head,now,main,main.PlayerBody.GetInstanceID(),LookReason.Commander,"commander",14f,.80f,dip)) return;
                    if (talking && now-rememberedTalk<2.75f && talkBody!=0 && !addressed &&
                        StatesByBody.TryGetValue(talkBody,out var source) && (source.IsLocal || source.IsFriendly) &&
                        Partner(st,head,now,source.CachedPlayer,talkBody,LookReason.Speaker,"reply",13f,.65f,dip)) return;
                    if (!talking && NearLook(st,head,now)) return;
                    if (talking)
                    {
                        Set(now,LookReason.Rest,dip>.01f?"shy break":"speak forward",0,-1.82f*dip,.24f);
                        return;
                    }
                    if (actor!=null && a.speed>1.18f)
                    {
                        var velocity=actor.Velocity;
                        if (velocity.sqrMagnitude>1.2f && AimAt(head,head.position+velocity,.14f,out x,out y))
                        {
                            moveAt=now;
                            direction=new Vector3(Mathf.Clamp(x,-2.55f,2.55f),0,0);
                        }
                        if (now-moveAt<.16f)
                        {Set(now,LookReason.Walk,"travel",direction.x,0,.38f);return;}
                    }
                    // Small idle head sway is not a new object of interest.
                    if (nearWeight<.025f && Mathf.Abs(a.headTurn)>.54f && now-turnAt>.78f && now-a.lastTurn<.14f)
                    { turnAt=now;turnUntil=now+.39f;turnAmount=a.headTurn*2.24f; }
                    if (now<turnUntil)
                    {Set(now,LookReason.Head,"turn",turnAmount*Window(now-turnAt,.06f,.105f,.22f),0,.45f);return;}
                    Set(now,LookReason.Rest,"forward",0,0,0);
                }
            }
        }
    }
}
