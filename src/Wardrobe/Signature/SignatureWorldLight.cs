using System;
using System.Collections.Generic;
using Tarkov.CharacterRendering;
using UnityEngine;
using UnityEngine.Rendering;

namespace Gfl2.Destroyer
{
    internal sealed partial class CommanderView
    {
        private readonly List<Material> surfaces=new List<Material>(8);
        private readonly List<ReflectionProbeBlendCompat> probes=new List<ReflectionProbeBlendCompat>(4);
        private Renderer probeAnchor;
        private float nextLight;
        private bool lightWasIntensified,lightBypassedRoom;
        private bool lightWasWaiting,lightUsedRaidProbe;
        private Texture boundCube;
        private bool warmed;
        private Color filteredAmbient;
        private Vector3 filteredDirection;
        private Color filteredDirect;
        private readonly LocalLightSet localSet=new LocalLightSet();
        private readonly Rendering.ReceiverLights receiver=new Rendering.ReceiverLights();
        private readonly Color[] lightRows=new Color[28];
        private readonly Vector3[] open=new Vector3[4];
        private readonly Light[] sources=new Light[4];
        private readonly Light[] lastActorSlots=new Light[4];
        private readonly Dictionary<int,Vector3> surfaceVisibility=new Dictionary<int,Vector3>(8);
        private Vector3 queryCenter,querySpan;
        private Transform queryOwner;

        private float VisibleFraction(Light lamp)
        {
            var mask=Visibility(queryCenter,querySpan,lamp,queryOwner);
            surfaceVisibility[lamp.GetInstanceID()]=mask;
            return (mask.x+mask.y+mask.z)/3f;
        }

        private bool NeedLightUpdate(Rendering.SubjectEnvironment actor)
        {
            if (actor==null || !actor.LocalResponse.Responsive) return receiver.Responsive;
            if (!receiver.Responsive) return true;
            for (int i=0;i<4;++i)
            {
                if (!Gfl2Ref.Same(lastActorSlots[i],actor.LocalLights[i].Source)) return true;
                var l=sources[i];
                if (!ReferenceEquals(l,null) && (!l || !l.isActiveAndEnabled || l.intensity<=0f ||
                    (l.cullingMask & (1<<layer))==0)) return true;
            }
            return false;
        }
        private Texture2D sceneLightData;
        private Vector3 lightHalfSpan;
        private float lastSample;
        // Environment support for metal must be measured at the gun. A lamp
        // reaching the owner's head can be occluded along the weapon and vice
        // versa. Reuse the same 3-point visibility and analytic cone as the
        // local BRDF. This signal restores only the reflected lobe.
        internal float WeaponLightSupport { get; private set; }
        private int firstLightFrame;
        internal string ProbeDescription {get;private set;}

        private void PrepareWorldMaterials()
        {
            firstLightFrame=Time.frameCount;
            surfaces.Clear();
            float extent=0;
            foreach (var renderer in visuals)
            {
                if (!Gfl2Cast.Is<MeshRenderer>(renderer) && !Gfl2Cast.Is<ParticleSystemRenderer>(renderer)) continue;
                foreach (var mat in renderer.sharedMaterials)
                {
                    if (!mat || !mat.HasProperty("_MapSpecCubeRef")) continue;
                    if (!surfaces.Contains(mat)) surfaces.Add(mat);
                    float e=renderer.bounds.size.sqrMagnitude;
                    if (Gfl2Cast.Is<MeshRenderer>(renderer) && e>extent) { probeAnchor=renderer; extent=e; }
                }
            }
            if (!probeAnchor || surfaces.Count==0) throw new InvalidOperationException("Missing world reflection bindings");
            probeAnchor.reflectionProbeUsage=ReflectionProbeUsage.Simple;
            // t7 holds the grading LUT on the composite. It is free on world
            // surfaces, which all share the same small per-instance light table.
            sceneLightData=new Texture2D(4,7,TextureFormat.RGBAFloat,false,true) {
                name="Refit receiver lighting",hideFlags=HideFlags.HideAndDontSave,
                wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Point
            };
            foreach(var m in surfaces) m.SetTexture("_SourceIrradiance",sceneLightData);
        }

        private void ReleaseSurfaceLights()
        {
            if (sceneLightData) UnityEngine.Object.Destroy(sceneLightData);
            sceneLightData=null;
            surfaces.Clear();
            probeAnchor=null;
        }

        private int UpdateLightRows(Rendering.SubjectEnvironment actor, SphericalHarmonicsL2 sh, Light sun,float now)
        {
            var center=Root.transform.TransformPoint(art.center);
            var span=PlacementSpace.TransformVector(lightHalfSpan);
            var self=OwnerBody ? OwnerBody.transform : tree;
            var vis=Vector3.one;
            if (actor?.Aperture!=null && actor.Aperture.Texture)
            {
                vis=new Vector3(actor.Aperture.At(center-span),actor.Aperture.At(center),actor.Aperture.At(center+span));
            }
            else if (sun && sun.isActiveAndEnabled && actor==null)
                vis=Visibility(center,span,sun,self);
            Rendering.EftSceneBridge.RefreshSceneLightRegistry();
            bool responsive=actor!=null && actor.LocalResponse.Responsive;
            if (responsive!=receiver.Responsive)
            {
                receiver.Configure(localSet,responsive,0);
                localSet.ReceiverVisibility=receiver.Responsive ? (Func<Light,float>)VisibleFraction : null;
                Array.Clear(sources,0,sources.Length);
            }
            // A small glossy surface can sit on the other side of a doorway
            // from its owner. Test its own span, with the same blocker rules.
            surfaceVisibility.Clear();
            if (responsive)
            {
                queryCenter=center;querySpan=span;queryOwner=self;
                for(int k=0;k<4;k++) lastActorSlots[k]=actor.LocalLights[k].Source;
            }
            localSet.SetReceiverBounds(center,Mathf.Max(.08f,span.magnitude));
            int receiverMask=responsive ? 1<<layer : (1<<layer)|(actor?.ReceiverMask??0);
            localSet.Update(Rendering.EftSceneBridge.QueryNearbySceneLights(center),sun,center,
                receiverMask,Time.frameCount,Time.unscaledTimeAsDouble);
            queryOwner=null;
            Array.Clear(lightRows,0,16);
            float received=0f;
            int count=0;
            float follow=1-Mathf.Exp(-Mathf.Max(0,now-lastSample)*18);
            lastSample=now;
            for (int index=0;index<4;++index)
            {
                var slot=localSet[index];
                var lamp=slot.Source;
                if (!lamp || slot.Weight<=0 || !lamp.isActiveAndEnabled)
                {
                    if (responsive) { sources[index]=null;open[index]=Vector3.zero; }
                    continue;
                }
                if (!surfaceVisibility.TryGetValue(lamp.GetInstanceID(),out var target))
                    target=Visibility(center,span,lamp,self);
                open[index]=sources[index]!=lamp ? target : Vector3.Lerp(open[index],target,follow);
                sources[index]=lamp;
                var mask=open[index];
                if (mask.sqrMagnitude<.00001f) continue;
                if (!slot.Bounce)
                {
                    float reach=(mask.x*LocalLightSet.Falloff(lamp,center-span)
                              +2f*mask.y*LocalLightSet.Falloff(lamp,center)
                              +mask.z*LocalLightSet.Falloff(lamp,center+span))*.25f;
                    received+=Mathf.Max(0f,((Color)slot.Color).grayscale)*slot.Weight*reach;
                }
                int start=4*count++;
                Vector4 pos=slot.Position,col=slot.Color*slot.Weight,dir=slot.Direction;
                var attenuation=slot.Attenuation;
                pos.w=lamp.type==LightType.Directional ? -1 : attenuation.x;
                col.w=slot.Bounce ? 1 : 0;
                dir.w=attenuation.z;
                lightRows[start]=pos;
                lightRows[start+1]=col;
                lightRows[start+2]=dir;
                lightRows[start+3]=new Color(mask.x,mask.y,mask.z,attenuation.w);
            }
            // Same L0/L1/L2 basis as NativeLayer.PackSH, evaluated per normal.
            for (int c=0;c<3;c++)
            {
                lightRows[16+c]=new Color(sh[c,3],sh[c,1],sh[c,2],sh[c,0]-sh[c,6]);
                lightRows[20+c]=new Color(sh[c,4],sh[c,5],3*sh[c,6],sh[c,7]);
            }
            lightRows[19]=new Color(sh[0,8],sh[1,8],sh[2,8],1);
            var axis=span/Mathf.Max(.0001f,span.sqrMagnitude);
            lightRows[24]=new Color(center.x,center.y,center.z,1);
            lightRows[25]=new Color(axis.x,axis.y,axis.z,1);
            lightRows[26]=new Color(vis.x,vis.y,vis.z,1);
            float solar=0f;
            if (actor!=null)
            {
                float access=actor.Aperture!=null && actor.Aperture.Texture
                    ? (vis.x+2f*vis.y+vis.z)*.25f : actor.DirectVisibility;
                solar=actor.MainColor.grayscale*actor.KeySupport*Mathf.Clamp01(access);
            }
            WeaponLightSupport=Mathf.Max(Rendering.RaidRelight.Band(.015f,.20f,solar),
                .86f*Rendering.RaidRelight.Band(.001f,.095f,received));
            sceneLightData.SetPixels(lightRows);
            sceneLightData.Apply(false,false);
            return count;
        }

        private Vector3 Visibility(Vector3 center,Vector3 span,Light lamp,Transform self)
        {
            float mid=receiver.Clear(center,lamp,self)?1:0;
            if (span.sqrMagnitude<.007f) return Vector3.one*mid;
            return new Vector3(receiver.Clear(center-span,lamp,self)?1:0,mid,receiver.Clear(center+span,lamp,self)?1:0);
        }

        private static bool ValidTexture(Texture cube) => cube && cube.dimension==TextureDimension.Cube &&
            cube.width>=16 && (!Gfl2Cast.Is<RenderTexture>(cube, out var rt) || rt.IsCreated());

        private static readonly Predicate<ReflectionProbe> GlossyProbe = probe =>
        {
            var cube = probe.texture;
            return ValidTexture(cube) && cube.width > 16 && probe.intensity > 0;
        };

        internal void RefreshWorldLight(Rendering.SubjectEnvironment actor, Rendering.RaidVision vision)
        {
            // A scope and the main camera can share the same cosmetic surface.
            // Do not reuse or blend exposure from a different viewing mode.
            if (lightWasIntensified != vision.Intensified || lightBypassedRoom != vision.BypassRoom)
            {
                lightWasIntensified=vision.Intensified;
                lightBypassedRoom=vision.BypassRoom;
                nextLight=0f;
                warmed=false;
            }
            float now=Time.unscaledTime;
            // The fourth texel of row 6 is free. A brief local pulse must not
            // wait for the 30-180 ms scene probe refresh or displace a room lamp.
            float energy=pulseShown && OwnerBody ?
                WeaponFireTracker.SampleSurfacePulse(OwnerBody.GetInstanceID(),firstLightFrame) : 0;
            bool updatePulse=energy>0 || lightRows[27].a>0;
            if (updatePulse) lightRows[27]=energy>0 ?
                new Color(pulseWorld.x,pulseWorld.y,pulseWorld.z,energy) : Color.clear;
            // Borrowed lighting belongs to the donor's capture time. Check
            // validity before throttling: a nested optic must never leave a
            // bright sensor or waiting-room response on the main camera.
            bool regular=Rendering.BattleLighting.LowLight && Rendering.BattleLighting.ReadyForWorld &&
                Rendering.RaidWorldReady.IsBattleRaid && actor?.IsPortrait!=true && !vision.BypassRoom;
            bool skySurface=regular && Rendering.BattleLighting.Match416 && actor!=null && ValidTexture(actor.SurfaceCube);
            bool requireSample=regular;
            double sampleAt=actor==null ? 0d : requireSample ? actor.LastLightingSampleAt : actor.LastActualRefreshAt;
            bool live=actor!=null && (!requireSample || sampleAt>0d) && now-sampleAt<1.5;
            bool missing=requireSample && !live;
            bool mapped=regular && live;
            if (lightWasWaiting!=missing || lightUsedRaidProbe!=mapped)
            {
                lightWasWaiting=missing;
                lightUsedRaidProbe=mapped;
                nextLight=0f;
                warmed=false;
            }
            if (now<nextLight && !NeedLightUpdate(actor) && (ValidTexture(boundCube) || ReferenceEquals(boundCube,null)) &&
                (ProbeDescription!="character" || actor!=null && (skySurface?actor.SurfaceCube:actor.Reflection)==boundCube))
            {
                if (updatePulse)
                {
                    sceneLightData.SetPixel(3,6,lightRows[27]);
                    sceneLightData.Apply(false,false);
                }
                return;
            }
            float interval=FirstPerson ? .03f : .06f;
            if (!FirstPerson && drawing && (anchor.position-drawing.transform.position).sqrMagnitude>144f)
                interval=.18f;
            nextLight=now+interval;
            Texture cube=null;
            Vector4 decode=new Vector4(1,1,0,0);
            float weight=0;
            string kind="studio";
            if (live && (skySurface || ValidTexture(actor.Reflection)))
            {
                cube=skySurface?actor.SurfaceCube:actor.Reflection;
                decode=skySurface?actor.SurfaceDecode:actor.ReflectionFor(vision);
                weight=.60f;
                kind="character";
            }
            // The character's 16px scene rig is a low frequency fallback.
            // Prefer a local, authored map reflection for glossy details.
            if (!missing && (!cube || cube.width<=16) && probeAnchor)
            {
                probes.Clear();
                WardrobeIl2CppCompat.GetClosestReflectionProbes(probeAnchor,probes,GlossyProbe);
                float best=0f;
                // GlossyProbe filters the list before ranking by map importance.
                // Weight controls strength at the boundary, not which single cubemap wins.
                if (probes.Count>0)
                {
                    var match=probes[0];
                    best=match.weight;
                    cube=match.probe.texture;
                    decode=match.probe.textureHDRDecodeValues;
                }
                if (best>0) { kind="local"; weight=Mathf.Lerp(.30f,.65f,Mathf.Clamp01(best)); }
            }
            if (!missing && (!cube || (cube.width<=16 && live && actor.Sky>.08f)))
            {
                var global=Shader.GetGlobalTexture("_MyGlobalReflectionProbe");
                if (ValidTexture(global) && (!cube || global.width>cube.width))
                {
                    cube=global;
                    decode=new Vector4(1,1,0,0);
                    weight=.44f;
                    kind="map";
                }
            }
            if (!missing && !cube && WardrobeIl2CppCompat.HasReflectionProbeDefaultTexture && ValidTexture(ReflectionProbe.defaultTexture))
            {
                cube=ReflectionProbe.defaultTexture;
                decode=ReflectionProbe.defaultTextureHDRDecodeValues;
                kind="sky";
                weight=.32f;
            }
            if (!((decode.x>0 || (regular && kind=="character" && decode.x==0)) && decode.x<=20) || !(decode.y>=0 && decode.y<=10))
                decode=new Vector4(1,1,0,0);
            decode.x=Mathf.Min(3,decode.x);
            // A user may equip the skin on an unmodified EFT player. There
            // is no character probe in that case: allow only real room probes,
            // ray-tested sun and local lights, never a studio minimum.
            bool bare=missing && actor==null && FirstPerson && DestroyerAppearance.Instance &&
                !DestroyerAppearance.Instance.AppearanceEnabled;
            var sh=RenderSettings.ambientProbe;
            if (live) { sh=actor.ProbeFor(vision); vision.ApplyToProbe(ref sh); }
            else if (missing)
            {
                sh=default;
                if (bare && probeAnchor && LightmapSettings.lightProbes!=null)
                    LightProbes.GetInterpolatedProbe(anchor.position,probeAnchor,out sh);
                kind=bare ? "host" : "waiting";
            }
            else if (probeAnchor && LightmapSettings.lightProbes!=null)
                LightProbes.GetInterpolatedProbe(anchor.position,probeAnchor,out sh);
            bool lowLight=live && Rendering.BattleLighting.LowLight && Rendering.BattleLighting.ReadyForWorld &&
                Rendering.RaidWorldReady.IsBattleRaid && !actor.IsPortrait;
            float weaponIncident=0f,roomSupport=0f,environmentGain=1f;
            if (mapped)
            {
                sh=actor.RaidProbe;
                // OC1 already measures cloud-lit open sky before any artificial
                // floor. Retain the calibrated probe and diffuse contribution
                // there rather than attenuating a second time without a sun.
                float cover=actor.OvercastSupport;
                if (cover>0f)for(int channel=0;channel<3;channel++)
                    for(int i=0;i<9;i++)sh[channel,i]=Mathf.Lerp(sh[channel,i],actor.SH[channel,i],cover);
                weaponIncident=Rendering.DuskResponse.WeaponProbe(ref sh,actor,out roomSupport);
                environmentGain=Rendering.DuskResponse.WeaponShade(ref sh,actor);
            }
            // The actor probe already carries the scene's dark response. The
            // shader uses both its directional SH and a small DC contribution.
            // Both read the same weapon-only response without an extra floor.
            const float studioFloor=.04f;
            float floor=missing || mapped || (live && vision.Intensified) ? 0f : studioFloor;
            Color ambient=new Color(Mathf.Clamp(sh[0,0],floor,1f),Mathf.Clamp(sh[1,0],floor,1f),Mathf.Clamp(sh[2,0],floor,1f),1);
            float gloss=missing ? 0f : 1f,sourceScale=missing && !bare ? 0f : 1f;
            var sun=Rendering.EftSceneBridge.ActiveShadowSun;
            if (!sun) sun=RenderSettings.sun;
            int lightCount=mapped ? UpdateLightRows(actor,sh,sun,now) : 0;
            if (mapped || missing)
            {
                // Retain local specular response in a sealed room. Never feed
                // gun light or muzzle pulses into the character ambient meter.
                if (mapped)
                {
                    float cloud=actor.OvercastSupport;
                    float indirect=Mathf.Max(actor.IndirectSupport,
                        Rendering.RaidRelight.Support(weaponIncident/Mathf.Max(.01f,actor.ReferenceWhite)));
                    indirect=Mathf.Max(indirect,roomSupport);
                    float skyGloss=Rendering.OvercastLighting.Support(indirect,cloud);
                    skyGloss*=1f-.20f*cloud*(1f-actor.HighlightSupport);
                    gloss=Mathf.Max(Mathf.Clamp01(skyGloss)*environmentGain,WeaponLightSupport);
                    sourceScale=actor.KeySupport;
                }
                // RefitWorldLight always starts env at worldStudio, even if
                // there is no cube. Its actual studio fraction is (1-weight).
                // Attenuate both lobes exactly once. A zero decode on a missing
                // cube makes the extra weight blend to black rather than leak.
                float probeShare=weight*gloss;
                weight=1f-(1f-weight)*gloss;
                decode.x=cube && weight>0f ? decode.x*(probeShare/weight) : 0f;
            }
            else if (lowLight)
            {
                // Preserve the separate NV and thermal response. The 5.0
                // sensor probe and its room bypass are selected above.
                if (vision.Intensified)
                    gloss=Mathf.Max(actor.HighlightSupport,Mathf.Clamp01(ambient.grayscale/studioFloor));
                else
                {
                    gloss=Mathf.Lerp(.025f,1f,actor.HighlightSupport);
                    sourceScale=actor.KeySupport;
                    ambient.r*=gloss; ambient.g*=gloss; ambient.b*=gloss;
                    for (int c=0;c<3;c++)
                        for (int j=0;j<9;j++) sh[c,j]*=gloss;
                }
                if (cube)
                {
                    weight=Mathf.Lerp(1f,weight,gloss);
                    decode.x*=gloss;
                }
            }
            if (!mapped) lightCount=UpdateLightRows(live ? actor : null,sh,sun,now);
            var direction=live ? actor.Direction : sun ? -sun.transform.forward : Vector3.up;
            var direct=live ? actor.MainColor*(actor.Aperture!=null && actor.Aperture.Texture ? 1f : Mathf.Clamp01(actor.DirectVisibility)) :
                sun && sun.isActiveAndEnabled ? sun.color.linear*sun.intensity : Color.black;
            direct*=sourceScale;
            float peak=direct.maxColorComponent;
            if (peak>1.7f) direct*=1.7f/peak;
            if (direction.sqrMagnitude<.01f) direction=Vector3.up;
            // Live SH is already time filtered. Do not leave a fixed-frame
            // trail of bright DC behind a moving weapon in the dark.
            float blend=warmed ? .36f : 1f;
            filteredAmbient=mapped || missing ? ambient : Color.Lerp(filteredAmbient,ambient,blend);
            filteredDirect=missing ? (bare ? direct : Color.black) : Color.Lerp(filteredDirect,direct,blend);
            filteredDirection=warmed ? Vector3.Slerp(filteredDirection,direction,blend).normalized : direction.normalized;
            float room=live ? Mathf.Clamp01(actor.EyeFor(vision)*.9f+actor.Sky*.4f) : filteredAmbient.grayscale;
            if (mapped)
                room=Mathf.Clamp01(.9f*Mathf.Max(actor.IncidentAmbient,weaponIncident)/Mathf.Max(.01f,actor.ReferenceWhite)+.4f*actor.Sky);
            decode.z=Mathf.Lerp(.40f,1f,Mathf.Sqrt(Mathf.Clamp01(room)))*gloss;
            warmed=true;
            boundCube=cube;
            ProbeDescription=kind;
            foreach (var m in surfaces)
            {
                if (!m) continue;
                m.SetTexture("_MapSpecCubeRef",cube ? cube : m.GetTexture("_SourceReflection"));
                m.SetFloat("_InsideColorBias",lightCount);
                var f=m.GetVector("_StockingFalloffColor");
                f.z=weight;
                m.SetVector("_StockingFalloffColor",f);
                m.SetVector("_StockingCenterColor",decode);
                m.SetFloat("_InsideColorContrast",cube?Mathf.Max(1,cube.mipmapCount-1):6);
                var a=m.GetVector("_InsideBaseColor");
                m.SetVector("_InsideBaseColor",new Vector4(filteredAmbient.r,filteredAmbient.g,filteredAmbient.b,a.w));
                var key=m.GetVector("_AoeSelectColor");
                m.SetVector("_AoeSelectColor",new Vector4(filteredDirection.x,filteredDirection.y,filteredDirection.z,key.w));
                m.SetVector("_HolographicColor",filteredDirect);
            }
        }
    }
}
