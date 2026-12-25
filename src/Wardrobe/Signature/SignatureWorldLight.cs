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
        private readonly List<ReflectionProbeBlendInfo> probes=new List<ReflectionProbeBlendInfo>(4);
        private Renderer probeAnchor;
        private float nextLight;
        private bool lightWasIntensified;
        private bool lightWasThermal;
        private string lightingProfile;
        private float escortGloss;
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
                if (!ReferenceEquals(lastActorSlots[i],actor.LocalLights[i].Source)) return true;
                var l=sources[i];
                if (!ReferenceEquals(l,null) && (!l || !l.isActiveAndEnabled || l.intensity<=0f ||
                    (l.cullingMask & (1<<layer))==0)) return true;
            }
            return false;
        }
        private Texture2D sceneLightData;
        private Vector3 lightHalfSpan;
        private float lastSample;
        private int firstLightFrame;
        internal string ProbeDescription {get;private set;}

        private void PrepareWorldMaterials()
        {
            firstLightFrame=Time.frameCount;
            surfaces.Clear();
            float extent=0;
            foreach (var renderer in visuals)
            {
                if (!(renderer is MeshRenderer) && !(renderer is ParticleSystemRenderer)) continue;
                foreach (var mat in renderer.sharedMaterials)
                {
                    if (!mat || !mat.HasProperty("_MapSpecCubeRef")) continue;
                    if (!surfaces.Contains(mat)) surfaces.Add(mat);
                    float e=renderer.bounds.size.sqrMagnitude;
                    if (renderer is MeshRenderer && e>extent) { probeAnchor=renderer; extent=e; }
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
            cube.width>=16 && (!(cube is RenderTexture rt) || rt.IsCreated());

        internal void RefreshWorldLight(Rendering.SubjectEnvironment actor, Rendering.RaidVision vision)
        {
            // A scope and the main camera can share the same cosmetic surface.
            // Do not reuse or blend exposure from a different viewing mode.
            if (lightWasIntensified != vision.Intensified || (!FirstPerson && lightWasThermal != vision.Thermal))
            {
                lightWasIntensified=vision.Intensified;
                lightWasThermal=vision.Thermal;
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
            if (now<nextLight && !NeedLightUpdate(actor) && (ValidTexture(boundCube) || ReferenceEquals(boundCube,null)) &&
                (ProbeDescription!="character" || actor!=null && actor.Reflection==boundCube))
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
            if (actor!=null) lightingProfile=actor.ProfileId;
            bool escort=!FirstPerson && !vision.Intensified && !vision.Thermal &&
                actor?.IsLocal!=true && actor?.IsPortrait!=true && Rendering.RaidWorldReady.IsBattleRaid &&
                EchelonRuntime.IsEchelonProfile(lightingProfile ?? (player ? player.ProfileId : null));
            double sampleAt = actor==null ? 0.0 : (escort ? actor.LastLightingSampleAt : actor.LastActualRefreshAt);
            bool live=actor!=null && (!escort || sampleAt>0) && now-sampleAt<1.5;
            bool missing=escort && !live;
            if (live && ValidTexture(actor.Reflection))
            {
                cube=actor.Reflection;
                decode=actor.ReflectionDecode;
                weight=.60f;
                kind="character";
            }
            // The character's 16px scene rig is a low frequency fallback.
            // Prefer a local, authored map reflection for glossy details.
            if (!missing && (!cube || cube.width<=16) && probeAnchor)
            {
                probes.Clear();
                probeAnchor.GetClosestReflectionProbes(probes);
                float best=0f;
                foreach (var match in probes)
                {
                    if (match.weight<=best || !match.probe || !ValidTexture(match.probe.texture) ||
                        match.probe.texture.width<=16 || match.probe.intensity<=0) continue;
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
            if (!missing && !cube && ValidTexture(ReflectionProbe.defaultTexture))
            {
                cube=ReflectionProbe.defaultTexture;
                decode=ReflectionProbe.defaultTextureHDRDecodeValues;
                kind="sky";
                weight=.32f;
            }
            if (!(decode.x>0 && decode.x<=20) || !(decode.y>=0 && decode.y<=10))
                decode=new Vector4(1,1,0,0);
            decode.x=Mathf.Min(3,decode.x);
            var sh=RenderSettings.ambientProbe;
            if (live) { sh=actor.SH; vision.ApplyToProbe(ref sh); }
            else if (missing)
            {
                // An unbound actor is not evidence of open sky. Hold only the
                // last dim indirect colour and keep evaluating real local lamps.
                sh=default;
                if (warmed)
                {
                    sh[0,0]=Mathf.Min(.02f,filteredAmbient.r);
                    sh[1,0]=Mathf.Min(.02f,filteredAmbient.g);
                    sh[2,0]=Mathf.Min(.02f,filteredAmbient.b);
                }
                kind="waiting";
            }
            else if (probeAnchor && LightmapSettings.lightProbes!=null)
                LightProbes.GetInterpolatedProbe(anchor.position,probeAnchor,out sh);
            // The studio minimum is not incident light. Amplifying it through
            // a sensor would turn even a dark carried prop into a bright patch.
            const float studioFloor=.04f;
            bool lowLight=live && Rendering.BattleLighting.LowLight && Rendering.BattleLighting.ReadyForWorld &&
                Rendering.RaidWorldReady.IsBattleRaid && !actor.IsPortrait;
            float floor=missing || (live && vision.Intensified) || (escort && lowLight) ? 0f : studioFloor;
            Color ambient=new Color(Mathf.Clamp(sh[0,0],floor,1f),Mathf.Clamp(sh[1,0],floor,1f),Mathf.Clamp(sh[2,0],floor,1f),1);
            // Only the live world pass owns these uniforms. In a dark room
            // fade the studio fallback and the local probe together. Keep
            // actual direct lamps, explicit emission and the viewer unchanged.
            float gloss=missing ? 0f : 1f,sourceScale=missing ? 0f : 1f;
            if (lowLight)
            {
                if (vision.Intensified)
                {
                    // The real probe and sun already contain the light we need.
                    // Limit only the fallback cubemap to the measured support.
                    gloss=Mathf.Max(actor.HighlightSupport,Mathf.Clamp01(ambient.grayscale/studioFloor));
                }
                else
                {
                    // Diffuse follows the measured SH. Applying the glossy
                    // cutoff to both terms crushed even a valid indoor probe.
                    gloss=Mathf.Lerp(escort ? .075f : .025f,1f,actor.HighlightSupport);
                    float diffuse=escort ? Mathf.Lerp(.32f,1f,actor.HighlightSupport) : gloss;
                    if (escort && warmed)
                    {
                        float response=1f-Mathf.Exp(-Mathf.Max(0f,now-lastSample)*10f);
                        gloss=Mathf.Lerp(escortGloss,gloss,response);
                    }
                    sourceScale=actor.KeySupport;
                    ambient.r*=diffuse; ambient.g*=diffuse; ambient.b*=diffuse;
                    for (int c=0;c<3;c++)
                        for (int j=0;j<9;j++) sh[c,j]*=diffuse;
                }
                if (cube)
                {
                    weight=Mathf.Lerp(1f,weight,gloss);
                    decode.x*=gloss;
                }
            }
            if (escort) escortGloss=gloss;
            var sun=Rendering.EftSceneBridge.ActiveShadowSun;
            if (!sun) sun=RenderSettings.sun;
            int lightCount=UpdateLightRows(live ? actor : null,sh,sun,now);
            var direction=live ? actor.Direction : sun ? -sun.transform.forward : Vector3.up;
            var direct=live ? actor.MainColor*(actor.Aperture!=null && actor.Aperture.Texture ? 1f : Mathf.Clamp01(actor.DirectVisibility)) :
                sun && sun.isActiveAndEnabled ? sun.color.linear*sun.intensity : Color.black;
            direct*=sourceScale;
            float peak=direct.maxColorComponent;
            if (peak>1.7f) direct*=1.7f/peak;
            if (direction.sqrMagnitude<.01f) direction=Vector3.up;
            float blend=warmed ? .36f : 1f;
            filteredAmbient=Color.Lerp(filteredAmbient,ambient,blend);
            filteredDirect=Color.Lerp(filteredDirect,direct,blend);
            filteredDirection=warmed ? Vector3.Slerp(filteredDirection,direction,blend).normalized : direction.normalized;
            float room=live ? Mathf.Clamp01(actor.EyeIlluminance*.9f+actor.Sky*.4f) : filteredAmbient.grayscale;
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
