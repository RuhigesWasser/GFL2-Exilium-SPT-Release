using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Gfl2.Destroyer
{
    internal static partial class SignatureVisual
    {
        private static AssetBundle studioShaders, playerScene;
        private static Cubemap reflection;
        private static Texture2D grade, look;
        private static bool checkedStudio;
        private static readonly Dictionary<string, Shader> studio = new Dictionary<string, Shader>();
        private static Vector4 studioLight, studioRadiance, studioAmbient;
        private static float studioSaturation;

        internal static Shader RefitShader(string key)
        {
            if (!checkedStudio)
            {
                checkedStudio = true;
                string path = Path.Combine(Root, "signature-surface.bundle");
                if (!File.Exists(path)) { Warn("Missing refit shader bundle, using compatibility materials."); return null; }
                try
                {
                    studioShaders = BundleLease.Open(path);
                    if (!studioShaders) throw new InvalidDataException("Studio shader library could not be loaded");
                    foreach (var s in studioShaders.LoadAllAssets<Shader>())
                    {
                        if (s && s.isSupported && s.name.StartsWith("GFL2Refit/",StringComparison.Ordinal))
                            studio[s.name.Substring("GFL2Refit/".Length)] = s;
                    }

                    string assets = Path.Combine(Path.GetDirectoryName(Root),"Materials");
                    playerScene = BundleLease.Open(Path.Combine(assets, "original-d3d11.bundle"));
                    if (playerScene) reflection = playerScene.LoadAsset<Cubemap>("assets/destroyer/original/selectplayer.cubemap");
                    if (!reflection) throw new InvalidDataException("Missing select-player reflection");
                    using (var reader = new BinaryReader(File.OpenRead(Path.Combine(Root,"refit-grade.bin"))))
                    {
                        grade = ReadGrade(reader,TextureFormat.RGBAHalf,8);
                        look = ReadGrade(reader,TextureFormat.RGBA32,4);
                    }
                    using (var f = new BinaryReader(File.OpenRead(Path.Combine(assets,"select-player.light"))))
                    {
                        if (System.Text.Encoding.ASCII.GetString(f.ReadBytes(8)) != "DSTLGT01")
                            throw new InvalidDataException("Unexpected studio-light version");
                        studioLight = new Vector4(f.ReadSingle(), f.ReadSingle(), f.ReadSingle(), 0);
                        studioRadiance = new Vector4(f.ReadSingle(), f.ReadSingle(), f.ReadSingle(), 0)*f.ReadSingle();
                        studioRadiance.w = f.ReadSingle();
                        studioSaturation = 1f + f.ReadSingle()*.01f;
                        // Four SH probes share the same L0 term in this studio, with the
                        // remaining coefficients below 0.0002. Use the central probe.
                        float[] sh = new float[27];
                        f.BaseStream.Position = 8 + 15 * sizeof(float);
                        for (int k=0; k<sh.Length; ++k) sh[k] = f.ReadSingle();
                        studioAmbient = new Vector4(sh[0],sh[9],sh[18],QualitySettings.activeColorSpace == ColorSpace.Gamma ? 1f : 0f);
                    }
                    Debug.Log("[SignatureVisual] " + studio.Count + " refit shaders, reflection " + reflection.name +
                        ", mip count " + reflection.mipmapCount + ", " + QualitySettings.activeColorSpace);
                }
                catch (Exception e) { Warn("Cannot initialize refit studio: " + e); }
            }
            if (studio.TryGetValue(key, out var shader) && shader) return shader;
            Warn("No supported shader for " + key);
            return null;
        }

        private static Texture2D ReadGrade(BinaryReader reader, TextureFormat format, int stride)
        {
            int expected = 1024 * 32 * stride;
            var raw = reader.ReadBytes(expected);
            if (raw.Length != expected) throw new InvalidDataException("Truncated refit grade LUT");
            var tex = new Texture2D(1024,32,format,false,true)
                { name = "Refit color grade", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            Gfl2Bool.LoadRawTextureData(tex, raw);
            tex.Apply(false,true);
            return tex;
        }

        internal static void SetGrade(Material m)
        {
            m.SetTexture("_SourceColorLut",grade);
            m.SetTexture("_SourceIrradiance",look);
        }

        private static Texture2D StudioTexture(Surface data, string slot, string hash, SignatureVisualLease lease)
        {
            if (string.IsNullOrEmpty(hash)) return null;
            var texture = TextureAsset(hash,lease);
            if (data.samplers != null && data.samplers.TryGetValue(slot,out var sampler) && sampler?.Length >= 4)
            {
                texture.wrapModeU = (TextureWrapMode)Mathf.Clamp(sampler[0],0,3);
                texture.wrapModeV = (TextureWrapMode)Mathf.Clamp(sampler[1],0,3);
                texture.filterMode = (FilterMode)Mathf.Clamp(sampler[2],0,2);
                texture.anisoLevel = Mathf.Clamp(sampler[3],1,16);
            }
            return texture;
        }

        private static Vector4 StudioVector(Dictionary<string,float[]> dict,string name,Vector4 fallback) =>
            dict != null && dict.TryGetValue(name,out var v) && v?.Length == 4
                ? new Vector4(v[0],v[1],v[2],v[3]) : fallback;

        private static Material StudioSurface(Surface data, SignatureVisualLease lease)
        {
            if (data.maps == null) return null;
            bool doubleSided = data.floats != null && data.floats.TryGetValue("_Cull",out var cull) && cull == 0;
            bool premul=data.alpha && lease.LinearTarget && data.floats!=null &&
                data.floats.TryGetValue("_PreMulAlpha",out var flag) && flag>.5f;
            var shader = RefitShader((lease.Held ? "Held" : "") + (premul ? "Premul" :
                data.alpha ? "Transparent" : doubleSided ? "TwoSided" : "Surface"));
            if (!shader || !reflection) return null;
            var m = lease.Own(new Material(shader) { name = data.name, hideFlags = HideFlags.HideAndDontSave });
            var albedo = StudioTexture(data,"_BaseMap",data.@base,lease);
            var normal = StudioTexture(data,"_BumpMap",data.bump,lease);
            var rmo = StudioTexture(data,"_RMOTex",data.rmo,lease);
            var ramp = StudioTexture(data,"_RampMap",data.ramp,lease);
            if (albedo) m.SetTexture("_BaseMap",albedo);
            if (normal) m.SetTexture("_BumpMap",normal);
            if (rmo) m.SetTexture("_RMOTex",rmo);
            if (ramp) m.SetTexture("_RampMap",ramp);
            m.SetTexture("_SourceReflection",reflection);
            if (lease.Held && m.HasProperty("_MapSpecCubeRef")) m.SetTexture("_MapSpecCubeRef",reflection);
            var unit = new Vector4(1,1,0,0);
            m.SetVector("_BaseMap_ST",StudioVector(data.transforms,"_BaseMap",unit));
            m.SetVector("_BumpMap_ST",StudioVector(data.transforms,"_BumpMap",unit));
            m.SetVector("_RMOTex_ST",StudioVector(data.transforms,"_RMOTex",unit));
            m.SetVector("_BaseColor",StudioVector(data.colors,"_BaseColor",Tint(data.color)));
            m.SetVector("_FinalTint",StudioVector(data.colors,"_FinalTint",Vector4.one));
            m.SetVector("_StockingCenterColor",studioRadiance);
            m.SetVector("_StockingFalloffColor",new Vector4(normal?1:0,rmo?1:0,lease.World ? 0 : studioSaturation,
                lease.FirstPerson ? 4 : lease.World ? 3 : lease.Held ? 2 : lease.LinearTarget ? 1 : 0));
            SetGrade(m);
            m.SetVector("_InsideBaseColor",studioAmbient);
            var light = studioLight;
            light.w = data.cut;
            m.SetVector("_AoeSelectColor",light);
            m.SetFloat("_EmissiveIntensity",data.emission);
            bool rampEnabled = data.floats == null || !data.floats.TryGetValue("_UseRampMap",out var enabled) || enabled > 0;
            m.SetFloat("_UseRampMap",ramp && rampEnabled ? 1f : 0f);
            if (data.queue >= 0) m.renderQueue = data.queue;
            else if (data.alpha) m.renderQueue = 3000;
            return m;
        }

        internal static void ReleaseStudio()
        {
            studio.Clear();
            checkedStudio = false;
            reflection = null;
            if (grade) UnityEngine.Object.Destroy(grade);
            if (look) UnityEngine.Object.Destroy(look);
            grade = look = null;
            if (playerScene) BundleLease.Close(playerScene);
            if (studioShaders) BundleLease.Close(studioShaders);
            playerScene = studioShaders = null;
        }
    }
}
