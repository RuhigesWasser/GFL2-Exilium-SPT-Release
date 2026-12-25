using System;
using UnityEngine;

namespace Gfl2.Destroyer
{
    internal static partial class FacialExpressionEngine
    {
        private sealed partial class RaidPerformance
        {
            // The voice callback can precede the first renderer bind. Keep this
            // immutable selection on the speaker, never on a shared costume.
            Cadence cadence;
            TrioFace living;
            int speechEdition;
            float nextWarmth=-100;
            string warmthSpeaker;

            void SelectCadence(string actor, string path, float duration)
            {
                cadence = Cadence.Find(actor,path,duration);
                if (cadence != null)
                {
                    spoken = cadence.Base;
                    living?.Address(path,speechEdition);
                }
            }

            void EndCadence()
            {
                cadence = null;
                speechEdition++;
                living?.ClearLine();
            }
            void ReleaseLiving()
            {
                living?.Release();
                living = null;
            }
            void BindLiving()
            {
                if (!PreviewRig(boundRole,bank.Model)) return;
                var tracks = LocalCues.For(bank);
                if (tracks != null) living = new TrioFace(this, tracks);
            }

            sealed partial class TrioFace
            {
                readonly RaidPerformance owner;
                readonly LocalCues tracks;
                readonly bool isMacqiato, isDestroyer, isFlorence, isPilot, turned, yawed;
                readonly float neckGain, eyeGain;
                readonly int n;
                readonly float[] basePose, transition, ornament, sustainedPose, accentPose;
                readonly bool[] corner, aperture;
                readonly int upL, upR, inL, inR, outL, outR, wide, topL, topR, botL, botR;
                readonly int smile, press, tight, lipL, lipR;
                int edition = -1;
                Cadence line;
                SpeechBeat beat;
                internal int beatIndex = -1, fragment = -1;
                internal float age, strength, detail, flush, vocal, lift, hold, recenter;
                internal LineTone tone;
                internal bool active, voicedLine, dangerous;
                internal bool releaseLine;
                float lastRegional = -100f;
                // The default Destroyer rig has no standalone blink metadata, but its
                // native Shy and LongRest each close both eyes fully. Never use this
                // to open or to override a closed-eye character.
                internal bool BlinkCapable => isDestroyer && topL>=0 && topR>=0 && botL>=0 && botR>=0 && !owner.protectedEyes;
                internal string state;
                float elapsed, remain, peak, stress, hush, previousHold, nextPause, pauseAt = -100f;
                float interrupted = -100, suppressAffection;
                float blinkBlock = -100;
                int lastBeat = -1;
                RaidCheekTint colour;
                internal int colourFrame => colour == null ? -1 : colour.LastDrawFrame;

                internal TrioFace(RaidPerformance actor, LocalCues tracks)
                {
                    owner = actor; this.tracks = tracks;
                    var names = actor.bank.Names; n=names.Length;
                    isMacqiato=actor.persona.Who=="macqiato"; isDestroyer=actor.persona.Who=="destroyer";
                    isFlorence=actor.persona.Who=="florence"; isPilot=isMacqiato||isDestroyer||isFlorence;
                    turned=actor.bank.Model=="DestroyerSSR01"; yawed=actor.bank.Model=="AgentSSR0101";
                    RaidRigProfile.GazeGains(actor.bank.Model, out neckGain, out eyeGain);
                    int Index(string key) => Array.IndexOf(names,key);
                    int Pick(params string[] keys)
                    {
                        for (int k=0;k<keys.Length;k++) { int idx=Index(keys[k]); if (idx>=0) return idx; }
                        return -1;
                    }
                    upL=Index("Brow_Up_Left"); upR=Index("Brow_Up_Right");
                    inL=Index("Brow_In_Down_Left"); inR=Index("Brow_In_Down_Right");
                    outL=Index("Brow_Out_Down_Left"); outR=Index("Brow_Out_Down_Right");
                    wide=Index("Eyes_Suprise"); topL=Index("Eyes_Close_Down_Left"); topR=Index("Eyes_Close_Down_Right");
                    botL=Index("Eyes_Close_Up_Left"); botR=Index("Eyes_Close_Up_Right");
                    if (isPilot)
                    {
                        press=Index(isDestroyer ? "Mouth_Down" : "Mouth_Sad");
                        smile=Index(isDestroyer ? "Mouth_Up" : "Mouth_Smile");
                        tight=Index("Mouth_Anger");
                        lipL=Index(isDestroyer ? "Mouth_Down_Left" : "Mouth_Sad_Left");
                        lipR=Index(isDestroyer ? "Mouth_Down_Right" : "Mouth_Sad_Left2");
                    }
                    else
                    {
                        bool vowelCorners = Index("Mouth_Up")>=0 && Index("Mouth_Down")>=0;
                        press=vowelCorners ? Index("Mouth_Down") : Pick("Mouth_Sad","Mouth_Sad2");
                        smile=vowelCorners ? Index("Mouth_Up") : Index("Mouth_Smile");
                        tight=Index("Mouth_Anger");
                        lipL=vowelCorners ? Index("Mouth_Down_Left") : Index("Mouth_Sad_Left");
                        lipR=vowelCorners ? Index("Mouth_Down_Right") : Pick("Mouth_Sad_Right","Mouth_Sad_Left2");
                    }
                    basePose=new float[n]; transition=new float[n]; ornament=new float[n];
                    sustainedPose=new float[n]; accentPose=new float[n];
                    corner=new bool[n]; aperture=new bool[n];
                    // Checked against each head's measured upper/lower lip pair separation (oralRange[n+i]).
                    // Pilot 3 retain exact reviewed mapping; all 66 other dolls verify sealed corners physically.
                    for (int i=0;i<n;i++)
                    {
                        if (isPilot)
                            corner[i] = i==smile || i==press || i==lipL || i==lipR || (isMacqiato && i==tight);
                        else
                        {
                            int gap = (actor.oralRange != null && actor.oralRange.Length >= n * 2) ? actor.oralRange[n + i] : 0;
                            bool sealedCorner = gap <= 10 || i == press;
                            bool sealedTight = tight >= 0 && i == tight && gap <= 6;
                            corner[i] = ((i==smile || i==press || i==lipL || i==lipR) && sealedCorner) || sealedTight;
                        }
                        aperture[i] = !corner[i] && actor.schema.IsMouthChannel[i];
                    }
                    SetSpeechChannels(names);
                }

                internal void ClearLine()
                {
                    line=null; active=voicedLine=false;
                    strength=detail=hold=previousHold=lift=vocal=0;
                    lastBeat=beatIndex=fragment=-1;
                    hush=stress=0; recenter=0; Array.Clear(lips,0,lips.Length);
                    tone=LineTone.None; state="rest";
                }
                internal void Release()
                {
                    ClearLine();
                    colour?.Reset(); colour=null;
                }
                static bool Friendly(LineTone value) => value==LineTone.Smile || value==LineTone.Bright ||
                    value==LineTone.Shy || value==LineTone.Proud || value==LineTone.Relief || value==LineTone.Play;

                // The base mood timer and the per-line player are independent. If a
                // shot or a hit cuts a friendly exchange, retiring just the movement
                // track would let a second smile restart under the weapon on release.
                internal void GuardSpeech(ActorFacialState st,float now,ref FacialMood mood,ref float power)
                {
                    var a=owner;
                    if (a.cadence==null || now<st.VoiceStartedAt || now>=st.VoiceEndAt ||
                        !FacialConfig.SpokenRaidFaces || a.voiceOwner!=a.boundRole ||
                        a.cadence.Base.Actor!=st.BoundCharId || a.cadence.Base.Conflicting ||
                        (!st.IsLocal && !st.IsFriendly) || st.IsPortrait) return;
                    bool blocked=a.aimed || a.underFire || a.scope || a.closeScope>.055f ||
                        now-a.impact<.95f || now-a.report<.74f && a.reportPower>.47f;
                    bool interruptedHere=edition==a.speechEdition && interrupted>0;
                    if (!blocked && !interruptedHere) return;
                    if (a.treating || a.assigned || a.critical || now<st.PainUntil ||
                        a.reaction==Response.Impact || a.reaction==Response.Aid || a.reaction==Response.Return ||
                        a.reaction==Response.Tears || a.reaction==Response.Distress || a.reaction==Response.Defend ||
                        a.reaction==Response.Notice || a.reaction==Response.Check || a.reaction==Response.Breathe) return;
                    bool oldMood=mood==FacialMood.FriendlySmile || mood==FacialMood.AffectionWarm ||
                        mood==FacialMood.Cheerful || mood==FacialMood.ShyWarm;
                    if (!(oldMood || a.reaction==Response.Courtesy || a.reaction==Response.Victory ||
                          a.partApplied && a.spokenPart.Bright)) return;
                    a.partApplied=false; a.speechEyes=false; a.spokenTag=null;
                    a.reaction=Response.Plain;
                    a.portrayal=NativeFaceTake.Rest; a.portrayalWeight=0; a.portrayalIndex=-1;
                    a.winkAt=-100; a.lastWink=-100;
                    if (oldMood)
                    {
                        mood=a.underFire?FacialMood.CombatFocus:FacialMood.AlertTense;
                        power=a.underFire?.76f:.45f;
                    }
                }

                internal void Evaluate(ActorFacialState st,float now,float dt)
                {
                    var a=owner;
                    if (edition!=a.speechEdition || line!=a.cadence)
                    {
                        ClearLine(); edition=a.speechEdition;
                        line=a.cadence; pauseAt=-100; nextPause=-100; suppressAffection=0;
                        interrupted=-100; blinkBlock=-100;
                    }
                    age=now-st.VoiceStartedAt;
                    voicedLine=line!=null && FacialConfig.SpokenRaidFaces && a.voiceOwner==a.boundRole &&
                        st.BoundCharId==a.boundRole && !st.IsPortrait && (st.IsLocal||st.IsFriendly) &&
                        now<st.VoiceEndAt && age>=0 && age<line.Base.Duration+.02f;
                    float threat=Mathf.Max(a.impact,a.shot);
                    bool patient=(st.IsFriendly&&!st.IsLocal&&CommanderEvent.Down)||a.assigned||a.treating||
                        a.reaction==Response.Aid || a.reaction==Response.Tears || a.reaction==Response.Distress;
                    dangerous=a.underFire || a.aimed || a.scope || a.critical || a.running || a.heldBreath>.29f ||
                        now<st.PainUntil || now-threat<.91f || now-a.report<.74f && a.reportPower>.47f ||
                        a.closeScope>.055f || now<a.taskEnd || a.gear>.32f || now-a.allyFell<2.90f;
                    if (dangerous || patient)
                    {
                        if (voicedLine && age>.06f && (threat>=st.VoiceStartedAt || a.aimed || a.running || patient || a.report>=st.VoiceStartedAt && a.reportPower>.47f))
                            interrupted=now;
                        suppressAffection=1;
                    }
                    else suppressAffection=Follow(suppressAffection,0,dt,.1f,.37f);
                    state=patient?"aid":dangerous?"task":"rest";
                    active=false; strength=detail=0; fragment=-1;
                    hold=0;lift=0;vocal=0;
                    // A pooled sound may finish without an end notification. The
                    // old high-level cue lives slightly longer than its clip; do not
                    // start a fresh full smile on that tail or after an interruption.
                    releaseLine=!voicedLine && now-lastRegional<.71f && !dangerous && !patient &&
                        now>=st.VoiceEndAt && !a.forceGuard && a.sceneTime<=lastRegional &&
                        a.listenerTime<=lastRegional && now-a.impact>1.5f && now-a.report>1f;
                    if (!voicedLine) { tone=LineTone.None; beatIndex=-1; return; }
                    var beats=line.Beats;
                    beatIndex=0;
                    while (beatIndex+1<beats.Length && age>=beats[beatIndex+1].Start)beatIndex++;
                    beat=beats[beatIndex];
                    elapsed=age-beat.Start;remain=beat.End-age;
                    tone=beat.Tone;
                    Prosody(st,now,dt);
                    if (elapsed<0 || remain<0 || tone==LineTone.None || line.Base.Conflicting || dangerous)
                    {state=dangerous?"task":"unscored";return;}
                    bool positive=Friendly(tone);
                    bool concerned=tone==LineTone.Concern;
                    if (patient || a.forceGuard || a.reaction==Response.Impact || a.reaction==Response.Return)
                    {
                        state="aid"; return;
                    }
                    if (positive && (now-a.impact<1.52f || now-a.report<.94f || a.look==LookReason.Hurt ||
                        now-a.allyFell<3.55f || interrupted>0 || now-a.commanderHit<2.7f))
                    {state="vigilant";return;}
                    if (!a.partApplied && (!a.partActive || a.reaction==Response.Defend && !concerned || a.reaction==Response.Check))
                    { state="reserved"; return; }
                    if (lastBeat!=beatIndex)
                    {
                        lastBeat=beatIndex;
                        if (positive && a.blinkValue<.02f && a.nextBlink<now+.17f)
                            a.nextBlink=Mathf.Max(a.nextBlink,now+.21f);
                    }
                    active=true;state="line";lastRegional=now;
                    bool quick=tone==LineTone.Alert || tone==LineTone.Startle;
                    float start=Ease((age-line.Base.Start+.045f)/(quick?.11f:.22f));
                    float end=Ease((line.Base.Tail-age+.055f)/.34f);
                    float u=age-beat.Accent;
                    float width=quick?.165f:.26f;
                    peak=Ease((u+width+.10f)/(width+.10f))*Ease((width*2.25f-u)/(width*2.25f));
                    float emphasis=.74f+.19f*peak+.13f*lift+.053f*Mathf.Sin(a.breathPhase-.32f);
                    strength=Sat(start*end*emphasis)*(positive?1-suppressAffection:1);
                    if (tone==LineTone.Focus) strength*=.63f;
                    if (tone==LineTone.Doubt) strength*=.86f;
                    if (a.isBag) strength*=.78f;
                    if (a.persona.Who=="zhaohui") strength*=.58f;
                }

                void Prosody(ActorFacialState st,float now,float dt)
                {
                    int limit=(line.Lip.Length>>1)-1;
                    float f=Mathf.Clamp((age+.046f)*25,0,limit);
                    int j=(int)f;int k=Math.Min(j+1,limit);
                    float accent=Mathf.Lerp(line.Lip[j*2+1]>>4,line.Lip[k*2+1]>>4,f-j)*(1f/15f);
                    lift=Ease((accent-.32f)/.53f);
                    stress=Follow(stress,lift,dt,.071f,.22f);
                    float v=st.SmoothedLipOpen;
                    float h=1-Ease((v-.025f)/.27f);
                    hush=Follow(hush,h,dt,.060f,.095f);
                    hold=hush;vocal=1-h;
                    if (previousHold<.49f && hold>=.49f && now>nextPause && age>.32f &&
                        line.Base.Tail-age>.49f)
                    { pauseAt=now; nextPause=now+1.32f; }
                    previousHold=hold;
                    recenter=Window(now-pauseAt,.14f,.065f,.34f);
                }
                internal int cheekId => colour==null?0:colour.SurfaceIndex;
                internal int textureWidth => colour==null?0:colour.Width;
                float warmClock=-100;
                int warmEdition=-1;

                float CheekPhrase(float begin,float peakAt,float last,float end,float amount)
                {
                    return amount*Ease((age-begin)/(peakAt-begin))*Ease((end-age)/(end-last));
                }
                float SkinResponse(int cue)
                {
                    // Each ramp resolves on this particular recording's inflection.
                    // Blushing is not a feature of a general pose or a nearby player.
                    if (isMacqiato)
                    {
                        switch(cue)
                        {
                            case 1:return CheekPhrase(2.31f,3.92f,4.82f,7.13f,.72f);
                            case 2:return CheekPhrase(5.59f,7.65f,8.21f,10.39f,.55f);
                            case 3:return CheekPhrase(.72f,2.10f,3.57f,6.34f,.53f);
                            case 4:return CheekPhrase(7.32f,9.18f,9.95f,11.28f,.33f);
                            case 5:return CheekPhrase(.58f,1.79f,2.38f,5.77f,.39f);
                        }
                    }
                    if (isDestroyer)
                    {
                        if(cue==6)return CheekPhrase(1.21f,2.94f,3.88f,6.56f,.45f);
                        if(cue==7)return CheekPhrase(6.55f,7.86f,8.29f,10.22f,.40f);
                    }
                    if (isFlorence && cue==8)return CheekPhrase(4.74f,6.86f,8.36f,10.88f,.32f);
                    if (cue>=9 && RaidRigProfile.WarmEnvelope(cue,owner.persona.Who,out float bg,out float pk,out float ls,out float en,out float amt))
                        return CheekPhrase(bg,pk,ls,en,amt);
                    return 0;
                }
                internal void Draw(SkinnedMeshRenderer face)
                {
                    float now=Time.unscaledTime;
                    if(warmClock==now)return;
                    float dt=Mathf.Clamp(now-warmClock,.0001f,.086f);
                    if(warmClock<0f || now-warmClock>.55f || now<warmClock)flush=0;
                    warmClock=now;
                    bool safe=FacialConfig.SpokenRaidFaces && !dangerous && !owner.underFire && !owner.running &&
                        !owner.critical && !owner.forceGuard && !owner.treating && !owner.assigned &&
                        owner.tears<.01f && !CommanderEvent.Down && !owner.isBag && now-owner.report>1.70f &&
                        now-owner.impact>2.5f && now-owner.shot>2.5f && now-owner.allyFell>3.5f;
                    float target=0;
                    if(safe && line!=null && active && voicedLine && interrupted<0 &&
                        owner.speechEyes && line.WarmCue>0)
                    {
                        target=SkinResponse(line.WarmCue)*Sat(FacialConfig.Intensity);
                        if(target<=.0032f)target=0;
                        else if(warmEdition!=edition)
                        {
                            if(owner.warmthSpeaker==owner.boundRole && now<owner.nextWarmth)target=0;
                            else
                            {
                                warmEdition=edition;
                                owner.warmthSpeaker=owner.boundRole;
                                owner.nextWarmth=now+60f;
                            }
                        }
                    }
                    // Suppress jumps on seek/rebind and never revive an interrupted reply.
                    if(!safe || interrupted>0)flush=0;
                    else flush+=Mathf.Clamp(target-flush,-dt*1.41f,dt*.84f);
                    if(flush<=.0032f)
                    {
                        if(colour!=null) { colour.Reset();colour=null; }
                        return;
                    }
                    if(colour==null)colour=new RaidCheekTint();
                    colour.Request(face,owner.bank.Model,flush);
                }
            }
        }
    }
}
