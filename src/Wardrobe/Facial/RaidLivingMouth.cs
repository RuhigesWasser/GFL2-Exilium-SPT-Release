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
                int aShape,iShape,uShape,eShape,oShape,flat,roundShape,edge,clench;
                bool vowelRig,tightOpen;
                float gA,gI,gU,gE,gO,gFlat,gTight,gRound,gEdge,gClench;
                float[] lips;
                internal float openMM, voicedShape;
                internal int vowel;
                internal bool Corner(int index) => active && corner[index];

                float CalibrateGain(int ch, float fallback, float cap)
                {
                    if (ch < 0 || owner.oralRange == null || owner.oralRange.Length < n * 2) return fallback;
                    int units = owner.oralRange[n + ch];
                    return units >= 12 ? Mathf.Clamp(500f / units, 2.8f, cap) : fallback;
                }

                void SetSpeechChannels(string[] names)
                {
                    lips = new float[Math.Max(32, n)];
                    int Id(string v) => Array.IndexOf(names,"Mouth_"+v);
                    int Pick(params string[] opts)
                    {
                        for (int k=0;k<opts.Length;k++) { int idx=Array.IndexOf(names,opts[k]); if (idx>=0) return idx; }
                        return -1;
                    }
                    if (isPilot)
                    {
                        aShape=Id("HappyA");iShape=Id("SmileI");uShape=Id("MuaU");
                        eShape=Id("SurpriseE");oShape=Id("AngerO");
                        flat=Id("Happy");roundShape=Id("Suprise");
                        edge=Id("Teeth_Smile");clench=Id("Teeth_Anger");
                        return;
                    }
                    vowelRig = Id("Up") >= 0 && Id("Down") >= 0;
                    if (vowelRig)
                    {
                        aShape = Pick("Mouth_HappyA","Mouth_Happy_A_","Mouth_Happy");
                        iShape = Pick("Mouth_SmileI","Mouth_Smile_I_","Mouth_Smile","Mouth_Anger");
                        uShape = Pick("Mouth_MuaU","Mouth_Mua_U_","Mouth_Mua");
                        eShape = Pick("Mouth_SurpriseE","Mouth_SupriseE","Mouth_Surprise_E_","Mouth_Surprise");
                        oShape = Pick("Mouth_AngerO","Mouth_Anger_O_","Mouth_Anger");
                        gA = CalibrateGain(aShape, 4.3f, 6.2f);
                        gI = CalibrateGain(iShape, 5.9f, 7.2f);
                        gU = CalibrateGain(uShape, 6.5f, 7.2f);
                        gE = CalibrateGain(eShape, 6.8f, 7.4f);
                        gO = CalibrateGain(oShape, 4.0f, 6.0f);
                    }
                    else
                    {
                        flat = Pick("Mouth_Happy","Mouth_BigMouth");
                        roundShape = Pick("Mouth_Suprise","Mouth_Surprise","Mouth_Mua");
                        edge = Pick("Mouth_Teeth_Smile");
                        clench = Pick("Mouth_Teeth_Anger","Mouth_Showteeth");
                        tightOpen = tight >= 0 && aperture[tight];
                        gFlat = CalibrateGain(flat, 4.5f, 7.0f);
                        gTight = tightOpen ? CalibrateGain(tight, 4.5f, 7.0f) : gFlat;
                        gRound = roundShape >= 0 ? CalibrateGain(roundShape, 6.5f, 7.4f) : gFlat;
                        gEdge = edge >= 0 ? CalibrateGain(edge, 5.6f, 7.2f) : gFlat;
                        gClench = clench >= 0 ? CalibrateGain(clench, 6.2f, 7.4f) : gEdge;
                    }
                }

                void Shape(int i,float amount)
                {
                    if (i>=0 && amount>0) lips[i]+=amount;
                }

                // Lift is limited by measured lip separation on this head. A murmur
                // and a stressed syllable preserve the same family of shapes.
                void Vowel(int id,float f,float mm,bool hard,bool bright)
                {
                    if (id==0 || f<=.001f) return;
                    float strength=mm*f;
                    if (isDestroyer)
                    {
                        switch (id)
                        {
                            case 1: Shape(aShape,strength*4.28f);break;
                            case 2: Shape(iShape,strength*5.9f);break;
                            case 3: Shape(uShape,strength*6.7f);break;
                            case 4: Shape(eShape,strength*7.3f);break;
                            case 5: Shape(oShape,strength*3.83f);break;
                            case 6: Shape(uShape,strength*2.45f);break;
                            case 7: Shape(eShape,strength*2.82f);break;
                            default: Shape(hard?oShape:aShape,strength*3.34f); break;
                        }
                    }
                    else if (isMacqiato)
                    {
                        // No phonetic U/I controls on this head. Rounded vs broad aperture
                        // is its actual available contrast. Keep the three sealed corners.
                        float scale=id==6?.15f:id==7?.29f:id==3?.43f:id==2?.58f:id==4?.81f:id==5?.94f:1f;
                        float round=id==5?.93f:id==3||id==6?.73f:bright?.07f:hard?.72f:.38f;
                        Shape(roundShape,strength*round*scale*7.25f);
                        Shape(flat,strength*(1-round)*scale*6.78f);
                    }
                    else if (isFlorence)
                    {
                        float tooth=id==2?.87f:id==4?.67f:id==7?.77f:id==5?.07f:id==3?.22f:.18f;
                        float gain=id==6?.11f:id==7?.28f:id==3?.47f:id==2?.57f:id==4?.84f:1f;
                        int broad=hard?tight:flat;
                        int teeth=hard?clench:edge;
                        Shape(broad,strength*(1-tooth)*gain*3.49f);
                        Shape(teeth,strength*tooth*gain*(hard?6.55f:5.42f));
                    }
                    else if (vowelRig)
                    {
                        switch (id)
                        {
                            case 1: Shape(aShape,strength*gA);break;
                            case 2: Shape(iShape,strength*gI);break;
                            case 3: Shape(uShape,strength*gU);break;
                            case 4: Shape(eShape,strength*gE);break;
                            case 5: Shape(oShape,strength*gO);break;
                            case 6: Shape(uShape,strength*gU*.37f);break;
                            case 7: Shape(eShape,strength*gE*.39f);break;
                            default: Shape(hard?oShape:aShape,strength*(hard?gO:gA)*.80f); break;
                        }
                    }
                    else if (edge >= 0 || clench >= 0)
                    {
                        float tooth=id==2?.84f:id==4?.64f:id==7?.74f:id==5?.07f:id==3?.20f:.16f;
                        float gain=id==6?.12f:id==7?.28f:id==3?.46f:id==2?.57f:id==4?.83f:1f;
                        int teeth = hard ? (clench >= 0 ? clench : edge) : (edge >= 0 ? edge : clench);
                        float gTeeth = hard ? (clench >= 0 ? gClench : gEdge) : (edge >= 0 ? gEdge : gClench);
                        int broad = (hard && tightOpen) ? tight : flat;
                        float gBroad = (hard && tightOpen) ? gTight : gFlat;
                        if (roundShape >= 0)
                        {
                            float round = id==5?.82f:id==3||id==6?.68f:bright?.05f:hard?.45f:.20f;
                            float nonTooth = 1f - tooth;
                            Shape(roundShape, strength * nonTooth * round * gain * gRound);
                            Shape(broad, strength * nonTooth * (1f - round) * gain * gBroad);
                            Shape(teeth, strength * tooth * gain * gTeeth);
                        }
                        else
                        {
                            Shape(broad, strength * (1f - tooth) * gain * gBroad);
                            Shape(teeth, strength * tooth * gain * gTeeth);
                        }
                    }
                    else
                    {
                        float scale=id==6?.15f:id==7?.29f:id==3?.43f:id==2?.58f:id==4?.81f:id==5?.94f:1f;
                        float round=roundShape>=0?(id==5?.93f:id==3||id==6?.73f:bright?.07f:hard?.72f:.38f):0f;
                        if (roundShape >= 0) Shape(roundShape, strength * round * scale * gRound);
                        Shape(flat, strength * (1f - round) * scale * gFlat);
                    }
                }

                void AddFrame(int index,float amount,bool hard,bool happy)
                {
                    int j=index*2,id=line.Lip[j];
                    float mix=(line.Lip[j+1]&15)/15f;
                    Vowel(id&15,amount*(1-mix),openMM,hard,happy);
                    Vowel(id>>4,amount*mix,openMM,hard,happy);
                }
                internal bool Speak(ActorFacialState st,float dt,LipEmotionKind hint)
                {
                    if (!voicedLine || !FacialConfig.LipSyncEnabled || line.Clarity<.62f ||
                        st.VoiceEnvelope==null || st.VoiceEnvelope.Length==0)
                    {
                        Array.Clear(lips,0,lips.Length);
                        openMM=voicedShape=0;vowel=-1;
                        return false;
                    }
                    float level=st.SmoothedLipOpen;
                    float pos=Mathf.Clamp((age+.023f)*25,0,(line.Lip.Length>>1)-1);
                    int first=(int)pos,after=Math.Min(first+1,(line.Lip.Length>>1)-1);
                    float u=pos-first;
                    bool hard=(!active && (hint==LipEmotionKind.Pain || hint==LipEmotionKind.Tense || hint==LipEmotionKind.Angry ||
                        hint==LipEmotionKind.Sad || dangerous)) || active && (tone==LineTone.Focus || tone==LineTone.Sharp ||
                        tone==LineTone.Resolve || tone==LineTone.Concern || tone==LineTone.Startle || tone==LineTone.Alert || tone==LineTone.Doubt);
                    bool happy=active && Friendly(tone);
                    float limit=hard?8.5f:9.4f;
                    if (active && (tone==LineTone.Shy || tone==LineTone.Concern)) limit=7.98f;
                    if (owner.critical) limit=6.6f;
                    openMM=Mathf.Min(limit,level*limit*(1.04f+.19f*stress));
                    vowel=line.Lip[first*2]&15;
                    Array.Clear(accentPose,0,n);
                    Array.Copy(lips,accentPose,n);
                    Array.Clear(lips,0,lips.Length);
                    AddFrame(first,1-u,hard,happy);AddFrame(after,u,hard,happy);
                    float max=0f;
                    for(int i=0;i<n;i++)
                    {
                        if (!aperture[i]) continue;
                        float goal=lips[i];
                        float w=Follow(accentPose[i],goal,dt,.022f,level<.04f?.032f:.038f);
                        lips[i]=w<.04f?0:w;
                        max=Mathf.Max(lips[i],max);
                        // Source poses are not allowed to speak another line inside this one.
                        float keep=active ? 0 : Mathf.Min(.52f,owner.strain+.24f*owner.exert)*(1-vocal);
                        owner.final[i]=Mathf.Max(lips[i],owner.final[i]*keep);
                    }
                    voicedShape=max;
                    return true;
                }
            }
        }
    }
}
