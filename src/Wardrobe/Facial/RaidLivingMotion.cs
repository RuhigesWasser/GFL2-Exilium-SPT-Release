using System;
using UnityEngine;

namespace Gfl2.Destroyer
{
    internal static partial class FacialExpressionEngine
    {
        private sealed partial class RaidPerformance
        {
            sealed partial class TrioFace
            {
                // A quiet change of focus can move a single brow or the lower lid.
                // The movement is coupled to an existing fixation or a breath, never a free
                // running sequence of smiles. The tactical solver always keeps its target.
                internal void Quiet(ActorFacialState st, float now, float dt)
                {
                    var a=owner;
                    if (dangerous || a.protectedEyes || a.underFire || a.running || a.treating ||
                        a.assigned || a.reaction==Response.Tears || a.reaction==Response.Aid) return;
                    var w=a.target;
                    bool pain=a.reaction==Response.Distress || a.reaction==Response.Return ||
                        a.reaction==Response.Check || a.reaction==Response.Notice;
                    bool occupied=pain || a.reaction==Response.Defend || a.forceGuard || a.look==LookReason.Sound;
                    float since=now-a.arrived;
                    float interested=FacialConfig.EyeGazeEnabled ? Sat(a.attention+.15f) : 0f;
                    float side=a.browSide;
                    float catchUp=Window(since-.045f,.148f,.10f,.44f)*interested;
                    float observe=Window(since-.195f,.23f,.23f,.56f)*interested;
                    float release=Window(since-.375f,.25f,.04f,.57f)*interested;
                    float still=active?.48f:1f;
                    if (!occupied)
                    {
                        float front=still*(a.look==LookReason.Contact || a.look==LookReason.Speaker?1.15f:.88f);
                        Add(w,side<0?upL:upR,11.3f*front*catchUp);
                        Add(w,side<0?inR:inL,4.3f*front*observe);
                        Add(w,topL,(side<0?5.6f:3.2f)*front*observe);
                        Add(w,topR,(side>0?5.6f:3.2f)*front*observe);
                        if (!voicedLine && a.atRest>.22f)
                        {
                            // A short release of lip tension follows the eye movement.
                            Add(w,press,release*8.2f*front);
                            float exhale=Mathf.Max(0,a.inhale-.60f)*a.atRest;
                            Add(w,topL,exhale*9.7f); Add(w,topR,exhale*10.8f);
                        }
                    }
                    if (pain && a.portrayal==NativeFaceTake.Sad && !a.nowFiring)
                    {
                        // Leave the real patient gaze, breathing, injury and tears in place.
                        // Only retain closed-lip and outer-brow support from this model.
                        var sad=a.bank.Take(NativeFaceTake.Sad);
                        if (sad!=null)
                        {
                            float amount=Sat(a.portrayalWeight)*(.76f+.15f*a.inhale);
                            float phase=Mathf.Repeat(a.actAge/Mathf.Max(.03f,sad.Seconds),1);
                            if (outL>=0) w[outL]=Mathf.Max(w[outL],sad.Channel(outL,phase)*amount);
                            if (outR>=0) w[outR]=Mathf.Max(w[outR],sad.Channel(outR,phase)*amount);
                            if (press>=0) w[press]=Mathf.Max(w[press],sad.Channel(press,phase)*amount);
                        }
                    }
                }
                static void Add(float[] dst,int ch,float v)
                {
                    if (ch>=0 && v>0) dst[ch]=Mathf.Min(100f,dst[ch]+v);
                }
                static float At(float[] a,int i) => i>=0 ? a[i] : 0;
                static void Bound(float[] dst,int ch,float cap)
                {
                    if (ch>=0) dst[ch]=Mathf.Min(dst[ch],cap);
                }

                // Relative timing comes from the actual same-actor native track. At a
                // short phrase boundary release early instead of squeezing the entire
                // take into the remaining word. Repeated gestures do not restart a face.
                void Source(LineTone mode,float t,float[] dst)
                {
                    Array.Clear(dst,0,n); Array.Clear(sustainedPose,0,n);
                    NativeFaceTake kind;

                    switch (mode)
                    {
                        case LineTone.Shy: kind=NativeFaceTake.Shy; break;
                        case LineTone.Doubt: case LineTone.Concern:
                            kind=NativeFaceTake.Sad; break;
                        case LineTone.Startle: case LineTone.Alert:
                            if (owner.bank.Has(NativeFaceTake.Startle)) kind=NativeFaceTake.Startle;
                            else kind=NativeFaceTake.Sad;
                            break;
                        case LineTone.Sharp: case LineTone.Focus: case LineTone.Resolve:
                            kind=NativeFaceTake.Angry; break;
                        default: kind=NativeFaceTake.Happy; break;
                    }
                    if (!isPilot) kind = owner.Supported(kind);
                    var holdClip=owner.bank.Take(kind);
                    if (holdClip==null) return;
                    var onset=owner.bank.Take(kind,0);
                    float length=onset==null?0f:onset.Seconds;
                    // Use a picked-up portion of the real motion at natural speed for
                    // concern. The very first frames still show the pre-expression smile.
                    if (mode==LineTone.Concern) t+=isMacqiato?.76f:isDestroyer?.52f:.17f;
                    if (mode==LineTone.Doubt) t+=.48f;
                    if (mode==LineTone.Proud) t+=.29f;
                    t=Mathf.Max(0,t);
                    float blend=onset==null ? 0f : Ease((length+.025f-t)/.32f);
                    float loopAt=Mathf.Max(0,t-length);
                    float rest=kind==NativeFaceTake.Startle ? Sat(t/holdClip.Seconds):
                        Mathf.Repeat(loopAt/holdClip.Seconds,1);
                    holdClip.Add(rest,1,sustainedPose);
                    if (blend>.001f) onset.Add(Sat(t/length),1,dst);
                    float mix=blend;
                    if (mode==LineTone.Concern || mode==LineTone.Doubt) mix*=.72f;
                    else if (mode==LineTone.Shy) mix*=.89f;
                    else if (mode==LineTone.Proud || mode==LineTone.Play || mode==LineTone.Smile) mix*=.55f;
                    for (int i=0;i<n;i++) dst[i]=Mathf.LerpUnclamped(sustainedPose[i],dst[i],mix);
                }

                void Ornament()
                {
                    fragment=-1; detail=0;
                    if (line.AccentType==0 || !owner.speechEyes || owner.isBag ||
                        owner.look==LookReason.Scan || owner.look==LookReason.Sound) return;
                    float local=0,level=0;
                    // A short muscle detail, at original speed. No body, camera, prop,
                    // colour, or mouth animation from the source scene is replayed.
                    switch (line.AccentType)
                    {
                        case 1:
                            if (beatIndex!=0) return;
                            fragment=61; local=age+.048f; level=.29f; break;
                        case 2:
                            if (tone==LineTone.Startle) {fragment=56;local=age+.49f;level=.31f;}
                            else if (tone==LineTone.Concern || tone==LineTone.Doubt)
                            {fragment=57;local=elapsed-.12f;level=.28f;}
                            else if (tone==LineTone.Shy) {fragment=57;local=elapsed-.28f;level=.19f;}
                            break;
                        case 3:
                            if (tone==LineTone.Play)
                            {
                                // The one-sided response is appropriate to teasing, never triage.
                                // A private admission may have two playful beats. Reserve
                                // the asymmetric lid for the last one.
                                if (line.Beats.Length==3 && beatIndex==0)
                                {fragment=57;local=age-beat.Accent+.65f;level=.18f;}
                                else {fragment=33;local=age-beat.Accent+1.05f;level=.31f;}
                            }
                            else if (tone==LineTone.Shy || tone==LineTone.Smile)
                            {fragment=57;local=elapsed-.08f;level=.21f;}
                            break;
                        case 4:
                            if (tone==LineTone.Concern || tone==LineTone.Doubt)
                            {fragment=58;local=elapsed+.09f;level=.24f;}
                            else if (tone==LineTone.Shy)
                            {fragment=58;local=age-beat.Accent+.48f;level=.19f;}
                            else if (tone==LineTone.Startle)
                            {fragment=61;local=age+.022f;level=.26f;}
                            break;
                        case 5:
                            if (tone==LineTone.Proud) {fragment=4;local=age-beat.Accent+.51f;level=.23f;}
                            else if (tone==LineTone.Bright || tone==LineTone.Smile || tone==LineTone.Shy)
                            {fragment=13;local=age-beat.Accent+.62f;level=tone==LineTone.Shy?.16f:.25f;}
                            break;
                        case 6:
                            if (tone==LineTone.Concern) {fragment=58;local=age-beat.Accent+.93f;level=.23f;}
                            else if (tone==LineTone.Relief) {fragment=59;local=elapsed;level=.17f;}
                            break;
                        case 7:
                            if (!isPilot)
                            {
                                int slot=(int)tone;
                                if (slot>=1 && slot<=13)
                                {
                                    var native=tracks[slot];
                                    if (native!=null)
                                    {
                                        fragment=slot;
                                        local=age-beat.Accent+native.Duration*.5f;
                                        level=(tone==LineTone.Startle || tone==LineTone.Concern || tone==LineTone.Play || tone==LineTone.Proud)
                                            ? .26f : (tone==LineTone.Focus || tone==LineTone.Relief) ? .18f : .22f;
                                    }
                                }
                            }
                            break;
                    }
                    var pick=tracks[fragment];
                    if (pick==null || local<=0f || local>=pick.Duration)
                    {fragment=-1;return;}
                    pick.Sample(local,ornament);
                    detail=level*Ease(local/.20f)*Ease((pick.Duration-local)/.29f)*strength*Ease(remain/.27f);
                }
                void PrepareCurves()
                {
                    Source(tone,elapsed,basePose);
                    if (beatIndex>0 && elapsed<.34f)
                    {
                        var prev=line.Beats[beatIndex-1];
                        Source(prev.Tone,age-prev.Start,transition);
                        float f=Ease((elapsed+.065f)/.40f);
                        for(int i=0;i<n;i++)basePose[i]=Mathf.LerpUnclamped(transition[i],basePose[i],f);
                    }
                    Ornament();
                }
                // Give the upper face an earlier response than the held lip corner.
                // Each peak is bounded, and only the sealed, native channels persist.
                void Phrasing(float now, bool anxious, bool shy, bool bright, bool proud, bool tease, bool query)
                {
                    var a=owner; var w=a.target;
                    float word=age-beat.Accent;
                    float gather=Window(word+.265f,.19f,.087f,.48f);
                    float follow=Window(word+.12f,.25f,.11f,.58f);
                    float answer=Window(elapsed-.035f,.15f,.16f,.55f);
                    float dip=Window(now-pauseAt-.065f,.155f,.07f,.47f);
                    float stop=Ease(remain/.35f);
                    float leading=Ease((elapsed+.075f)/.22f);
                    float scale=strength*stop*leading;
                    float pressTime=hold*(.52f+.48f*dip);
                    if (anxious)
                    {
                        float value=scale*(.48f+.31f*follow+.23f*dip+.24f*pressTime);
                        // The same displacement is much less legible on a narrow lid.
                        // The extra closure stays below the authored sad blink.
                        if (!a.protectedEyes)
                        {
                            float fall=isMacqiato?24f:isDestroyer?9f:14f;
                            Add(w,topL,fall*value);Add(w,topR,(fall+1.2f)*value);
                        }
                        Add(w,outL,(isMacqiato?21f:13f)*value);
                        Add(w,outR,(isMacqiato?19f:14f)*value);
                        Add(w,upL,6f*scale*gather);Add(w,upR,5f*scale*gather);
                        if (inL>=0 && inR>=0)
                        {
                            w[inL]*=1-.32f*value;
                            w[inR]*=1-.32f*value;
                        }
                        float close=scale*pressTime;
                        if (press>=0)
                        {
                            var sad=a.bank.Take(NativeFaceTake.Sad);
                            float seal=sad==null ? 0f:sad.Channel(press,Mathf.Repeat(elapsed/sad.Seconds,1));
                            w[press]=Mathf.Max(w[press],seal*Mathf.Min(1,value+.60f*close));
                        }
                        Add(w,press,(isDestroyer?19f:9f)*close);
                        return;
                    }
                    if (shy)
                    {
                        float react=gather*.55f+answer*.32f;
                        float lower=scale*(.36f+.54f*follow+.34f*pressTime);
                        if (!a.protectedEyes) { Add(w,topL,lower*12f); Add(w,topR,lower*10.8f); }
                        Add(w,outL,scale*(16f*react+7f*dip));
                        Add(w,outR,scale*(14f*react+8f*dip));
                        if (isMacqiato && elapsed<1.22f)
                        {
                            Add(w,wide,At(basePose,wide)*.22f*scale);
                            Add(w,upL,At(basePose,upL)*.20f*scale);
                            Add(w,upR,At(basePose,upR)*.20f*scale);
                        }
                        if (isMacqiato) Add(w,press,18f*scale*pressTime);
                        return;
                    }
                    if (bright || proud || tease)
                    {
                        float delayed=Window(elapsed-.15f,.26f,.12f,.68f);
                        float smileLift=(.34f*delayed+.30f*follow+.42f*pressTime)*scale;
                        float eyebrow=(.67f*answer+.63f*gather)*scale;
                        float side=a.browSide;
                        Add(w,side<0?upL:upR,eyebrow*(proud?14f:9f));
                        if (proud && !a.protectedEyes)
                        {
                            // Re-engage eyes after the bashful half of the line.
                            float open=answer*scale;
                            if (topL>=0 && topR>=0) {w[topL]*=1-.53f*open;w[topR]*=1-.53f*open;}
                            Add(w,wide,11f*open);
                        }
                        if (!a.protectedEyes) { Add(w,botL,smileLift*14f);Add(w,botR,smileLift*15f); }
                        Add(w,smile,(isMacqiato?28f:isDestroyer?19f:9f)*smileLift);
                        if (tease && fragment==33 && !a.protectedEyes)
                        {
                            // Keep the brief uneven closure from the character's
                            // own experiment. Let the other eye keep its target.
                            float diff=At(ornament,topR)+At(ornament,botR)-At(ornament,topL)-At(ornament,botL);
                            float lean=Sat(diff/65f)*detail;
                            Add(w,topR,57f*lean);
                            if (botL>=0 && topL>=0) {w[botL]*=1-1.55f*lean;w[topL]*=1-1.55f*lean;}
                        }
                    }
                    else if (query)
                    {
                        float look=scale*Mathf.Max(answer,gather);
                        if (!a.protectedEyes) Add(w,wide,18f*look);
                        Add(w,a.browSide<0?upL:upR,16f*look);
                    }
                }

                float lastRelease = -100;
                void ThoughtChange(float now)
                {
                    var a = owner;
                    if (a.protectedEyes) return;
                    if (tone==LineTone.Startle && elapsed<.52f && a.blinkValue<.03f)
                    {
                        // Delay a scheduled blink very briefly while acquiring a threat.
                        // Actual hit / protective closures still run below.
                        a.nextBlink=Mathf.Max(a.nextBlink,now+.085f);
                    }
                    if (beatIndex+1 >= line.Beats.Length || a.closeScope>.02f || a.running ||
                        now-a.lastBlink < 1.96f || now-lastRelease<1.15f || a.sustained>.01f ||
                        a.blinkValue>.02f || now-a.impact<1.23f || now-a.shot<1.23f ||
                        tone==LineTone.Alert || tone==LineTone.Startle) return;
                    // One small lid release on a real breath that changes intention.
                    // No cue on fixed intervals or between successive syllables.
                    var following=line.Beats[beatIndex+1].Tone;
                    if (following==tone || remain<.025f || remain>.22f || hold<.59f ||
                        !((tone==LineTone.Concern && following==LineTone.Resolve) ||
                        tone==LineTone.Shy || following==LineTone.Shy || tone==LineTone.Play)) return;
                    lastRelease=now;
                    a.doubleAt=-90;
                    a.BeginBlink(now,tone==LineTone.Concern?.80f:.97f,tone==LineTone.Concern?1.18f:.88f);
                }

                void PlayRegions(float now)
                {
                    var a=owner; var w=a.target;
                    bool anxious=tone==LineTone.Concern;
                    bool query=tone==LineTone.Doubt;
                    bool shy=tone==LineTone.Shy;
                    bool firm=tone==LineTone.Sharp || tone==LineTone.Focus || tone==LineTone.Resolve;
                    bool surprise=tone==LineTone.Alert || tone==LineTone.Startle;
                    bool bright=tone==LineTone.Bright;
                    bool cheeky=tone==LineTone.Play;
                    bool proud=tone==LineTone.Proud;
                    bool gentle=tone==LineTone.Relief || tone==LineTone.Smile;
                    float onset=beatIndex==0?0:.085f;
                    float early=Ease((elapsed+onset+.05f)/(surprise?.11f:.28f));
                    float late=Ease((elapsed+onset-.04f)/.32f);
                    float calm=Ease((elapsed-.21f)/1.24f);
                    float change=Window(elapsed,.14f,.09f,.49f);
                    float last=Ease((.48f-remain)/.45f);
                    float look=Ease((peak+.45f*stress+.28f*recenter));
                    float breath=Mathf.Sin(a.breathPhase-.47f);
                    float amount=strength;
                    float lidMax=anxious?57f:shy?56f:bright?62f:firm?31f:cheeky?44f:34f;
                    float faceMix=anxious?.91f:shy?.79f:bright?.79f:firm?.62f:.69f;
                    float lipMix=anxious?.96f:shy?.88f:bright?.92f:.82f;
                    float drift=1f-.13f*calm+.07f*look+.04f*breath;
                    if (query || gentle) drift*=.81f;
                    if (firm && tone!=LineTone.Sharp) drift*=.71f;
                    float lead=beatIndex==0 ? .35f+.65f*late : 1f;
                    float closing=1f-.54f*last;
                    float onsetWeight=Mathf.Max(early,beatIndex>0?.79f:0);
                    float sway=.89f+.11f*look;
                    float wideK=shy||bright?.74f:anxious?.24f:firm?.58f:.53f;
                    for (int i=0;i<n;i++)
                    {
                        float val=basePose[i];
                        bool lid=a.schema.IsEyelidChannel[i];
                        bool mouth=a.schema.IsMouthChannel[i];
                        if (aperture[i]) continue;
                        if (a.protectedEyes && (lid || i==wide)) continue;
                        if (a.featureShape>=0 && i==a.featureShape && a.featureWeight>.002f) continue;
                        if (detail>.0005f)
                            val=Mathf.LerpUnclamped(val,ornament[i],detail);
                        if (mouth)
                        {
                            if (anxious && i==smile) val=0;
                            if (firm && i==smile) val=0;
                            if (i==smile && proud)val*=.69f;
                            if (i==press && anxious) val*=isDestroyer?1.40f:1.06f;
                            // No summed second jaw. Closed corners stay expressive between sounds.
                            float set=1f-.13f*vocal+.17f*hold+.10f*peak;
                            val*=set;
                        }
                        else if (lid) val=Mathf.Min(lidMax,val)*closing;
                        else if (i==wide) val*=wideK;
                        else if (i==outL||i==outR)
                        {
                            if (anxious) val*=1.22f;
                            else if (shy)val*=.93f;
                        }
                        float layer=mouth ? lipMix*lead : lid ? .69f*sway : faceMix*onsetWeight;
                        // Existing breath, alertness and directional asymmetry never disappear.
                        float k=Mathf.Min(.86f,amount*layer);
                        w[i]=Mathf.LerpUnclamped(w[i],Mathf.Clamp(val*drift,0,100),k);
                    }
                    // Couple the three regions to one physical event, with different latencies.
                    // All accents are relative to the native motion just sampled.
                    float side=a.browSide;
                    if (anxious)
                    {
                        float catchBreath=Window(elapsed-.04f,.15f,.08f,.59f);
                        float lowerPulse=Window(elapsed-.23f,.29f,.13f,.76f);
                        float curve=amount*(.68f+.21f*peak+.11f*a.inhale);
                        float arch=(isMacqiato?18f:10f)*curve;
                        Add(w,upL,arch+curve*5f*catchBreath); Add(w,upR,arch);
                        Add(w,outL,curve*(16f+6f*ObserveSide(side)));Add(w,outR,curve*(16f+6f*ObserveSide(-side)));
                        if (!a.protectedEyes)
                        {
                            Add(w,topL,curve*(10f+8f*lowerPulse+5f*hold));
                            Add(w,topR,curve*(10.5f+7f*lowerPulse+4f*hold));
                        }
                        Add(w,press,(isDestroyer?20f:12f)*curve*(.39f+.61f*hold));
                        bool acute=line.Base.Rescue || line.Base.Alarm;
                        if (acute)
                        {
                            if (!a.protectedEyes) { Add(w,topL,curve*6f); Add(w,topR,curve*6f); }
                            Add(w,outL,curve*6f); Add(w,outR,curve*6f);
                        }
                        // Her rest lip angles upward by 2.31 mm in this rig. Measure
                        // correction against her authored closed Sad pose. Limit by its
                        // actual shape, and return the corner to rest as concern resolves.
                        if (isFlorence && press>=0)
                        {
                            var sad=a.bank.Take(NativeFaceTake.Sad);
                            if (sad!=null)
                            {
                                float original=sad.Channel(press,Mathf.Repeat(elapsed/sad.Seconds,1));
                                float seal=Mathf.Min(1,amount*(acute?1.28f:1.13f));
                                w[press]=Mathf.Max(w[press],original*seal*(.95f+.05f*hold));
                            }
                        }
                        Bound(w,smile,4); if (!a.protectedEyes) Bound(w,wide,13f+11f*catchBreath);
                    }
                    else if (surprise)
                    {
                        float onsetPulse=Window(elapsed,.087f,.16f,.61f)*amount;
                        if (!a.protectedEyes) Add(w,wide,33f*onsetPulse);
                        Add(w,upL,24f*onsetPulse);Add(w,upR,20f*onsetPulse);
                        // Keep the brief first widening readable on rigs that lack
                        // a separate Startle curve. Their Sad follow-up owns the release.
                        if (tone==LineTone.Startle && !a.bank.Has(NativeFaceTake.Startle) && !a.protectedEyes)
                        {
                            float startle=Window(elapsed,.055f,.31f,.39f)*amount;
                            float suppress=1-.92f*startle;
                            if (topL>=0) w[topL]*=suppress;
                            if (topR>=0) w[topR]*=suppress;
                            if (botL>=0) w[botL]*=suppress;
                            if (botR>=0) w[botR]*=suppress;
                            Add(w,wide,14f*startle);
                        }
                        Bound(w,smile,3);
                    }
                    else if (shy)
                    {
                        float peek=amount*(.49f*look+.35f*hold+.16f*a.inhale);
                        Add(w,outL,11f*peek);Add(w,outR,14f*peek);
                        if (!a.protectedEyes) { Add(w,topL,10f*peek*closing);Add(w,topR,7f*peek*closing); }
                        if (isMacqiato) Add(w,press,10f*hold*peek);
                    }
                    else if (proud || query || cheeky)
                    {
                        float insist=amount*(.41f*change+.74f*peak+.25f*stress);
                        Add(w,side<0?upL:upR,insist*(proud?16f:13f));
                        Add(w,side<0?inR:inL,10f*insist);
                        if (query)
                        {
                            Add(w,press,insist*10f); Bound(w,smile,10f);
                        }
                    }
                    if (Friendly(tone) && !shy && isFlorence)
                    {
                        // The same character has unilateral corners and a short teeth
                        // show in her own clips. Use only their measured local contribution.
                        if (fragment==33 || fragment==57 || fragment==59)
                        {
                            float openSide=At(ornament,botR)+At(ornament,topR)-At(ornament,botL)-At(ornament,topL);
                            if (openSide>0) Add(w,topR,detail*openSide*.68f);
                            Add(w,smile,detail*At(ornament,smile)*.24f);
                        }
                    }
                    if (!firm && !anxious && !a.protectedEyes)
                    {
                        float down=amount*(6f*recenter+4f*stress);
                        Add(w,topL,down*closing);Add(w,topR,down*.85f*closing);
                    }
                    if (firm || surprise) Bound(w,smile,5f);
                    // Never let a sustained pose masquerade as a blink. Genuine blinks,
                    // involuntary closures and sighting are composed downstream.
                    Phrasing(now,anxious,shy,bright,proud,cheeky,query);
                    if (!a.protectedEyes)
                    {
                        CapPair(w,topL,botL,lidMax);
                        CapPair(w,topR,botR,cheeky && fragment==33?64f:lidMax);
                    }
                    if (!a.protectedEyes && !shy && !surprise && !anxious && !firm)
                    {
                        // A glint of the source's smiling closure, once at its apex.
                        float shut=Mathf.Min(At(basePose,botL),At(basePose,botR));
                        if (shut>74f && bright && elapsed>.20f && elapsed<1.57f && now-blinkBlock>3.6f &&
                            now-a.lastBlink>1.16f && a.blinkValue<.03f && a.sustained<.01f)
                        {
                            a.BeginBlink(now,.93f,1.08f);
                            blinkBlock=now; a.nextBlink=Mathf.Max(a.nextBlink,now+1.68f);
                        }
                    }
                }
                static float ObserveSide(float value) => value>0?1:0;
                static void CapPair(float[] w,int i,int j,float cap)
                {
                    if (i<0||j<0)return;
                    float full=w[i]+w[j];
                    if (full>cap) { w[i]*=cap/full; w[j]*=cap/full; }
                }
                internal void Perform(ActorFacialState st,float now,float dt)
                {
                    if (active)
                    {
                        PrepareCurves();
                        PlayRegions(now);
                        ThoughtChange(now);
                    }
                    Quiet(st,now,dt);
                }
            }
        }
    }
}
