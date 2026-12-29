using System;
using System.Collections.Generic;
using UnityEngine;

namespace Gfl2.Destroyer
{
    internal static partial class SignatureVisual
    {
        // Material slots mirror ElmoLoungeShaders.hlsl. Different source shader
        // families keep obsolete properties, so only consult a family's active controls.
        private static Material EffectSurface(Surface data, SignatureVisualLease lease)
        {
            try { return EffectMaterial(data,lease,false); }
            catch (Exception ex)
            {
                Warn((data?.name ?? "Overlay") + " skipped. " + ex.Message);
                var empty = lease.Own(new Material(Shader.Find("Sprites/Default") ?? Shader.Find("UI/Default")));
                empty.color = Color.clear;
                return empty;
            }
        }

        private static Material EffectMaterial(Surface d, SignatureVisualLease lease, bool hasCustom)
        {
            string family = (d.shader ?? "").ToLowerInvariant();
            bool basic = family.Contains("uv_effect_base_");
            bool softFresnel = family.EndsWith("uvall_fresnel_fast");
            bool particle = family.Contains("particle_base_bland") || family.Contains("basebland");
            bool alphaFade = family.EndsWith("/particle_alphafade_fast");
            bool first = family.EndsWith("uv_effect_uvall_fast");
            bool lightning = family.Contains("vertexoffset");
            bool vertex = family.Contains("uv_effect_vertex");
            bool liquid = family.Contains("wobble_liquid");
            bool glitch = family.Contains("glitch_noise");
            bool scan = family.Contains("forceshield_depth_only");
            bool simple = family.EndsWith("/add");
            bool fresnel = family.EndsWith("/fresnel");
            bool legacy = d.maps == null;

            float Read(string key, float defaultValue = 0f) =>
                d.floats != null && d.floats.TryGetValue(key,out float value) ? value : defaultValue;
            bool Map(string key) => d.maps != null && d.maps.ContainsKey(key);
            Color ColorKey(string key, Color fallback) =>
                d.colors != null && d.colors.TryGetValue(key,out float[] value) ? Tint(value) : fallback;
            Vector4 ST(string key)
            {
                float[] a = null;
                if (d.transforms != null) d.transforms.TryGetValue(key,out a);
                if (a == null && key == "_MainTex") a = d.st;
                return a != null && a.Length == 4 ? new Vector4(a[0],a[1],a[2],a[3]) : new Vector4(1,1,0,0);
            }

            bool softMask=(alphaFade || basic && Map("_MaskTex")) &&
                Read("_SOFTPARTICLES")>.5f && !Map("_DissolveTex");
            bool additive = legacy ? d.additive : particle || alphaFade ? Read("DstBlend",10) == 1 :
                simple || lightning || scan || fresnel || (!liquid && !basic && !vertex && Read("_BlendMode",10) == 1);
            bool wave=Map("_VertexAnimationTex") && (Read("_UseVertexAnimation")>.5f ||
                (d.keywords??"").Contains("_USEVERTEX_ANIMATION_ON"));
            string familyPass=lease.World && additive ? "HeldWorld" : lease.Held ? "HeldFxLinear" :
                lease.LinearTarget ? "FxLinear" : "Fx";
            var shader=RefitShader(familyPass+(lightning ? "Arc" : (additive ? "Add" : "Alpha")+(wave ? "Wave" : "")));
            if (shader == null || !shader.isSupported)
            {
                // Keep old package installs usable while the optional shader bundle is absent.
                var fallback = Shader.Find(additive ? "Legacy Shaders/Particles/Additive" :
                    "Legacy Shaders/Particles/Alpha Blended") ?? Shader.Find("Sprites/Default");
                if (!fallback) throw new InvalidOperationException("Missing preview FX shader");
                var old = lease.Own(new Material(fallback) { name = d.name });
                MainTexture(old,d,lease);
                Color tint = Tint(d.color);
                float peak = Mathf.Max(1,Mathf.Max(tint.r,tint.g,tint.b));
                tint = new Color(tint.r/peak,tint.g/peak,tint.b/peak,d.@base == null ? 0 : tint.a*.42f);
                if (old.HasProperty("_TintColor")) old.SetColor("_TintColor",tint*.5f);
                else if (old.HasProperty("_Color")) old.color = tint;
                return old;
            }
            var mat = lease.Own(new Material(shader) { name = d.name });
            mat.SetFloat("_Tutorial",0);
            mat.SetFloat("_UseGIFlatten",lease.World ? (softMask ? 2f : 1f) : 0f);
            if (d.queue >= 2501 && d.queue <= 5000) mat.renderQueue = d.queue;
            int clamp = alphaFade ? 32 : 0;
            Texture2D Assign(string property, string source, bool use, int bit, Texture2D fallback)
            {
                string id = use && Map(source) ? d.maps[source] : null;
                if (legacy && source == "_MainTex") id = d.@base;
                var tex = TextureAsset(id,lease);
                if (tex && d.samplers != null && d.samplers.TryGetValue(source,out var settings) && settings.Length >= 4)
                {
                    tex.wrapModeU = (TextureWrapMode)settings[0];
                    tex.wrapModeV = (TextureWrapMode)settings[1];
                    tex.filterMode = (FilterMode)Mathf.Clamp(settings[2],0,2);
                    tex.anisoLevel = Mathf.Clamp(settings[3],0,16);
                    if (settings[0] == 1 && settings[1] == 1) clamp |= bit;
                    // The shader envelope supplies only a static clamp sampler for t3/t5.
                    if (bit == 4 || bit == 16)
                    {
                        if (settings[0] == 1) clamp |= bit << 5;
                        if (settings[1] == 1) clamp |= bit << 10;
                    }
                }
                mat.SetTexture(property,tex ? tex : fallback);
                return tex;
            }

            string main = !Map("_MainTex") && Map("_BaseMap") ? "_BaseMap" : "_MainTex";
            string second = basic && Map("_Mask") ? "_Mask" : "_MaskTex2";
            string noise = liquid ? "_WaveTex" : lightning ? "_OffsetTex" : "_TurbulenceTex";
            bool useMask = !particle && !vertex && (basic || Read("_UseMask") > .5f);
            bool useMask2 = !particle && (Read("_UseMask2") > .5f || second == "_Mask");
            bool dissolve = first ? Read("_UseClip") > .5f && Map(noise) :
                Read("_UseDissolve") > .5f && Map("_DissolveTex");
            bool warp = Map(noise) && (basic || liquid || lightning || Read("_UseTurbulence") > .5f || (first && dissolve));
            var albedo = Assign("_BaseMap",main,true,1,Texture2D.whiteTexture);
            Assign("_BumpMap","_MaskTex",useMask,2,Texture2D.whiteTexture);
            Assign("_RMOTex",second,useMask2,4,Texture2D.whiteTexture);
            var perturb=Assign("_DissolveTex",noise,warp,8,Texture2D.grayTexture);
            if (lightning) mat.SetTexture("_SourceArcNoise",perturb ? perturb : Texture2D.grayTexture);
            Assign("_RampMap","_DissolveTex",dissolve && !first,16,Texture2D.whiteTexture);
            if (Read("_MainTexClamp") > .5f) clamp |= 1;

            bool custom = hasCustom && !basic && !particle && Read("_ShaderMode",1) < .5f;
            if (wave)
            {
                Assign("_SourceWaveNoise","_VertexAnimationTex",true,0,Texture2D.grayTexture);
                mat.SetVector("_SourceWaveUV",ST("_VertexAnimationTex"));
                mat.SetVector("_SourceWaveMotion",new Vector4(Read("_VertexPannerX"),Read("_VertexPannerY"),
                    Read("_VertexOffsetAdd"),Read("_VertexOffsetMul")));
                Vector4 scale=ColorKey("_WorldSpaceOffsetMul",Color.white);
                scale.w=(custom ? 2 : 0)+(QualitySettings.activeColorSpace==ColorSpace.Gamma ? 1 : 0);
                mat.SetVector("_SourceWaveScale",scale);
            }
            bool usesFresnel = vertex || fresnel || (family.Contains("uvall") &&
                Read("_FresnelIntensity") > .001f && (family.Contains("fresnel") || family.EndsWith("_new")) &&
                (Read("_FresnelRangeX") != -1 || Read("_FresnelRangeY") != -1));
            bool alphaR = !basic && !particle && (Read("_AlphaIsR") > .5f || Read("_AlphaR") > .5f);
            int flags = (custom ? 1 : 0) |
                (useMask2 && Read("_UseMask2AsColor") > .5f ? 2 : 0) |
                (dissolve ? 4 : 0) | (warp && (Read("_TurbulenceMask1") > .5f || family.EndsWith("fast_2_new")) ? 8 : 0) |
                (alphaR ? 16 : 0) | (basic ? 32 : 0) | (usesFresnel ? 64 : 0) |
                (lightning ? 128 : 0) | (first ? 256 : 0) |
                (albedo && albedo.format == TextureFormat.DXT1 && !alphaR ? 512 : 0) |
                (glitch ? 1024 : 0) | (liquid ? 2048 : 0) |
                (warp && (Read("_TurbulenceMask2") > .5f || family.EndsWith("fast_2_new")) ? 4096 : 0) |
                (basic && warp && Read("_Dis",1) < .999f ? 8192 : 0) |
                (softFresnel ? 16384 : 0) | (Read("_UseMainTexR") > .5f ? 32768 : 0) | (scan ? 65536 : 0) |
                (d.overlay && (family.Contains("uvall") || vertex || fresnel) ? 131072 : 0) |
                (basic && albedo && !useMask2 ? 524288 : 0) |
                (vertex ? 1048576 : 0) | (warp ? 2097152 : 0) |
                (family.EndsWith("uv_effect_base_fast") ? 4194304 : 0) |
                (softFresnel && warp ? 8388608 : 0);

            Color c = Tint(d.color);
            if (particle || alphaFade) c = ColorKey("_FixColor",c);
            else if (scan || glitch) c = ColorKey("_Color",c);
            else if (lightning || simple) c = ColorKey("_TintColor",c);
            else if (vertex) c = ColorKey("_MainColor",c);
            else if (liquid) c = ColorKey("_Tint",c);
            else if (fresnel) c = ColorKey("_Fresnel_color1",c);
            else c = ColorKey("_MainColor",c);
            c.a *= Read("_AdditionalAlpha",1);
            // UVAll_Fresnel_Fast uses AdditionalAlpha only. Its legacy Alpha
            // value is also present on several source materials but never read.
            if (!softFresnel && family.Contains("uvall")) c.a *= Read("_Alpha",1);
            if (legacy && !albedo) c.a = 0;
            float intensity = basic || vertex || scan || simple ? 1 : Read("_Brightness",1);
            // The linear studio grades the entire stack once. Only the small
            // display-space previews need a local highlight shoulder.
            float energy = Mathf.Max(0,intensity);
            if (!lease.LinearTarget && !liquid)
            {
                if (energy > 1) energy = Mathf.Min(3.4f,1f+.55f*Mathf.Log(energy));
                energy *= basic ? .1375f : .25f;
            }
            mat.SetVector("_BaseColor",new Vector4(c.r,c.g,c.b,c.a));
            mat.SetVector("_BaseMap_ST",ST(main));
            mat.SetVector("_BumpMap_ST",ST("_MaskTex"));
            mat.SetVector("_RMOTex_ST",ST(second));
            mat.SetVector("_DissolveTex_ST",lightning ? new Vector4(Read("_FlowSpeed")/20f,Read("_FlowStrength"),
                Read("_LightningWidth"),0) : ST(noise));
            mat.SetVector("_StockingCenterColor",ST("_DissolveTex"));
            var edge = ColorKey(vertex ? "_FresnelColor" : liquid ? "_RimColor" : first ? "_WidthColor" : "_DissolveEdgeColor",Color.white);
            mat.SetVector("_StockingFalloffColor",new Vector4(edge.r,edge.g,edge.b,Read(first ? "_EdgeWidth":"_DissolveEdgeWidth")));
            mat.SetVector("_InsideBaseColor",new Vector4(softFresnel ? Read("_DissolveValue",.5f) : Read("_Dissolve",Read("_DissolveValue")),
                Read(first ? "_Hardness" : "_DissolveHardness"), Read("_DissolvePannerX"), Read("_DissolvePannerY")));
            mat.SetVector("_FinalTint",new Vector4(vertex ? Read("_MainTexSpeed") : Read(basic || particle ? "_MainTexPannerX" : "_MainPannerX"),
                vertex ? Read("_MainTexSpeed") : Read(basic || particle ? "_MainTexPannerY" : "_MainPannerY"),
                Read(basic ? "_MaskTexPannerX" : "_MaskPannerX"), Read(basic ? "_MaskTexPannerY" : "_MaskPannerY")));
            mat.SetVector("_AoeSelectColor",new Vector4(Read("_MaskPannerX2"), Read("_MaskPannerY2"),
                Read(basic ? "_NormalTexPannerX" : "_TurbulencePannerX"), Read(basic ? "_NormalTexPannerY" : "_TurbulencePannerY")));
            mat.SetVector("_HolographicColor",new Vector4(Read("_MainUVRotateAngle",Read("_UVRotateAngle")),Read("_MaskUVRotateAngle"),
                Read("_MaskUV2RotateAngle",Read("_MaskUVRotateAngle2")),0)*Mathf.Deg2Rad);
            mat.SetFloat("_HolographicIntensity",vertex ? Read("_FresnelFadePower") : fresnel ? 0 : Read("_FresnelRangeX"));
            mat.SetFloat("_HolographicWidth",vertex ? Read("_FresnelIntensity",1) : fresnel || scan ? 0 : Read("_FresnelRangeY"));
            mat.SetFloat("_UseRampMap",clamp);
            mat.SetFloat("_EnableHolographicScanline",flags);
            mat.SetFloat("_EmissiveIntensity",energy);
            mat.SetFloat("_DissolveIntensity",basic ? Read("_UVEffectPower") :
                warp && !liquid && !lightning ? Read("_TurbulencePower") : 0);
            if (glitch)
            {
                // Captured glitch passes only read their own effect atlas.
                mat.SetVector("_InsideBaseColor",new Vector4(Read("_Speed"),Read("_GlitchOffset"),
                    Mathf.Clamp(Read("_GlitchNumbers"),0,20),Read("_RGBOffset")));
            }
            // All four switch emitters use the material variant with zero
            // contact depth and Fresnel thresholds. The geometry mask remains.
            if (scan && !(d.keywords??"").Contains("USE_CUSTOM_DATA") &&
                Read("_DepthThreshold")==0 && Read("_Fresnel")==0 && !Map("_SubTex") &&
                SignatureFxCoverage.Bind(lease,mat))
            {
                mat.SetFloat("_HolographicWidth",1);
                mat.SetVector("_FinalTint",new Vector4(Read("_XFlow"),Read("_YFlow"),0,0));
            }
            if (alphaFade)
            {
                mat.SetVector("_FinalTint",new Vector4(Read("_MainTexPannerX"),Read("_MainTexPannerY"),0,0));
            }
            if (basic)
            {
                var control=mat.GetVector("_InsideBaseColor");
                control.z=warp ? -1 : .5f;
                mat.SetVector("_InsideBaseColor",control);
            }
            if (softMask)
            {
                mat.SetFloat("_HolographicWidth",Read("_SoftParticleNear"));
                mat.SetFloat("_HolographicIntensity",Read("_SoftParticleFar",1));
            }
            mat.SetFloat("_InsideColorContrast",Mathf.Clamp(Read(basic ? "_MainTexContrast" : "_Contrast",1),.05f,8));
            mat.SetFloat("_InsideHeightContrast",basic ? Mathf.Clamp(Read("_MainTexBrightness",1),.01f,lease.LinearTarget ? 4096f : 2f) : 1);
            mat.SetFloat("_InsideColorBias",alphaFade ? Read("_ClampCos") : lightning ? Read("_FlowSpeed",10)*.08f :
                liquid ? .5f + Read("_FillAmount") : basic ? Read("_Dis",1) :
                Mathf.Max(.1f,Read(fresnel ? "_Power1":"_FresnelColorPower",1)));
            var clock = lease.GetComponent<SignatureFxClock>() ?? lease.gameObject.AddComponent<SignatureFxClock>();
            clock.Track(mat);
            return mat;
        }
    }

    // One unscaled shader clock per preview root, independent of the paused raid clock.
    internal sealed class SignatureFxClock : MonoBehaviour
    {
        public SignatureFxClock(IntPtr ptr) : base(ptr) { }
        private static readonly int ClockId = Shader.PropertyToID("_InsideHeightBias");
        private readonly List<Material> animated = new List<Material>();
        private float start;
        internal void Track(Material material)
        {
            material.SetFloat(ClockId,0);
            animated.Add(material);
        }
        private void OnEnable() { start = Time.unscaledTime; }
        internal void ResetClock501()
        {
            for (int i=0;i<animated.Count;i++)
                if (animated[i]) animated[i].SetFloat(ClockId,0);
        }
        private void LateUpdate()
        {
            float now = Time.unscaledTime - start;
            for (int i=0; i<animated.Count; i++)
                if (animated[i]) animated[i].SetFloat(ClockId,now);
        }
    }
}
