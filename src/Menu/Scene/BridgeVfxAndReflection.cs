using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;

namespace Gfl2.MainMenu
{
    internal sealed class BridgeVfxSpec
    {
        public string Name;
        public string TexName;
        public Vector3 Pos;
        public Quaternion Rot;
        public Vector3 Scale;
        public bool Looping;
        public byte SimSpace;     // 0=Local, 1=World
        public byte RenderMode;   // 0=Billboard, 1=Stretch, 2=Horiz, 3=Vert, 4=Mesh
        public bool Additive;
        public float Duration;
        public float StartDelay;
        public float LifeMin;
        public float LifeMax;
        public float SpeedMin;
        public float SpeedMax;
        public float SizeMin;
        public float SizeMax;
        public float Gravity;
        public float Rate;
        public float Burst;
        public int MaxParticles;
        public Color StartColor;
        public Color EndColor;
        public float SizeEnd;
        public float RotSpeed;
        public byte ShapeType;
        public float ShapeRadius;
        public float ShapeAngle;
        public Vector3 ShapeScale;
        public Vector3 VelLinear;
        public ushort TilesX;
        public ushort TilesY;
        public int MeshIdx;
        public float UvScrollU;
        public float UvScrollV;
        public float EmBoost;

        // LOUNGESCN5..7 multi-texture GFL2 VFX & 3D particle transform fields
        public string MaskTex;
        public string Mask2Tex;
        public string TurbTex;
        public Vector4 MainSt = new Vector4(1f, 1f, 0f, 0f);
        public Vector4 MaskSt = new Vector4(1f, 1f, 0f, 0f);
        public Vector4 Mask2St = new Vector4(1f, 1f, 0f, 0f);
        public Vector4 TurbSt = new Vector4(1f, 1f, 0f, 0f);
        public Vector4 PanMainMask1 = Vector4.zero;
        public Vector4 PanMask2Turb = Vector4.zero;
        public Vector4 MatHdrColor = Vector4.one;
        public float TurbPower;
        public float VfxFlags;
        public float FresnelPower;
        public float MaskPower = 1f;
        public float AlphaMode;
        public bool UseSize3D;
        public Vector3 Size3D = Vector3.one;
        public bool UseRot3D;
        public Vector3 Rot3D = Vector3.zero;

        public bool IsV6;
        public bool IsV7;
        public bool IsV8;
        public float LengthScale = 1.6f;
        public float VelocityScale = 0.06f;
        public float MaxParticleSize = 15f;
        public float ShapeRadiusThickness = 1f;
        public Vector3 Pivot = Vector3.zero;
        public Vector3 ShapePos = Vector3.zero;
        public Vector3 ShapeRot = Vector3.zero;
        public float ShapeRandDir;
        public float ShapeSphDir;
        public bool NoiseEnabled;
        public Vector4 NoiseParams = Vector4.zero;
        public float NoisePosAmt = 1f;
    }

    internal static class BridgeVfxBuilder
    {
        private static readonly int BaseMapId = Shader.PropertyToID("_BaseMap");
        private static readonly int BumpMapId = Shader.PropertyToID("_BumpMap");
        private static readonly int RmoTexId = Shader.PropertyToID("_RMOTex");
        private static readonly int DissolveTexId = Shader.PropertyToID("_DissolveTex");
        private static readonly int BaseMapStId = Shader.PropertyToID("_BaseMap_ST");
        private static readonly int BumpMapStId = Shader.PropertyToID("_BumpMap_ST");
        private static readonly int RmoTexStId = Shader.PropertyToID("_RMOTex_ST");
        private static readonly int DissolveTexStId = Shader.PropertyToID("_DissolveTex_ST");
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int FinalTintId = Shader.PropertyToID("_FinalTint");
        private static readonly int AoeSelectColorId = Shader.PropertyToID("_AoeSelectColor");
        private static readonly int EmissiveIntensityId = Shader.PropertyToID("_EmissiveIntensity");
        private static readonly int DissolveIntensityId = Shader.PropertyToID("_DissolveIntensity");
        private static readonly int EnableHoloScanId = Shader.PropertyToID("_EnableHolographicScanline");
        private static readonly int HoloIntensityId = Shader.PropertyToID("_HolographicIntensity");
        private static readonly int HoloColorId = Shader.PropertyToID("_HolographicColor");
        private static readonly int HoloWidthId = Shader.PropertyToID("_HolographicWidth");
        private static readonly int UseRampMapId = Shader.PropertyToID("_UseRampMap");
        private static readonly int TutorialColorId = Shader.PropertyToID("_TutorialColor");

        private static Mesh _sharedLocalCardQuad;

        private static Mesh GetOrCreateLocalCardQuad()
        {
            if (_sharedLocalCardQuad != null) return _sharedLocalCardQuad;
            var m = new Mesh { name = "ElmoBridgeVfx_LocalCardQuad" };
            m.vertices = new[]
            {
                new Vector3(-0.5f, -0.5f, 0f),
                new Vector3( 0.5f, -0.5f, 0f),
                new Vector3(-0.5f,  0.5f, 0f),
                new Vector3( 0.5f,  0.5f, 0f)
            };
            m.normals = new[] { Vector3.back, Vector3.back, Vector3.back, Vector3.back };
            m.tangents = new[]
            {
                new Vector4(1f, 0f, 0f, -1f),
                new Vector4(1f, 0f, 0f, -1f),
                new Vector4(1f, 0f, 0f, -1f),
                new Vector4(1f, 0f, 0f, -1f)
            };
            m.colors = new[] { Color.white, Color.white, Color.white, Color.white };
            m.uv = new[]
            {
                new Vector2(0f, 0f),
                new Vector2(1f, 0f),
                new Vector2(0f, 1f),
                new Vector2(1f, 1f)
            };
            m.triangles = new[] { 0, 3, 1, 3, 0, 2, 0, 1, 3, 3, 2, 0 };
            m.RecalculateBounds();
            _sharedLocalCardQuad = m;
            return m;
        }

        public static List<BridgeVfxSpec> ReadVfxSpecs(BinaryReader br, uint vfxCount, bool isV5, bool isV6, bool isV7, bool isV8 = false)
        {
            var list = new List<BridgeVfxSpec>((int)vfxCount);
            for (uint i = 0; i < vfxCount; i++)
            {
                var spec = new BridgeVfxSpec
                {
                    Name = ReadStr(br),
                    TexName = ReadStr(br),
                    Pos = ReadVec3(br),
                    Rot = new Quaternion(br.ReadSingle(), br.ReadSingle(), br.ReadSingle(), br.ReadSingle()),
                    Scale = ReadVec3(br),
                    Looping = br.ReadByte() != 0,
                    SimSpace = br.ReadByte(),
                    RenderMode = br.ReadByte(),
                    Additive = br.ReadByte() != 0,
                    Duration = br.ReadSingle(),
                    StartDelay = br.ReadSingle(),
                    LifeMin = br.ReadSingle(),
                    LifeMax = br.ReadSingle(),
                    SpeedMin = br.ReadSingle(),
                    SpeedMax = br.ReadSingle(),
                    SizeMin = br.ReadSingle(),
                    SizeMax = br.ReadSingle(),
                    Gravity = br.ReadSingle(),
                    Rate = br.ReadSingle(),
                    Burst = br.ReadSingle(),
                    MaxParticles = (int)br.ReadUInt32(),
                    StartColor = new Color(br.ReadSingle(), br.ReadSingle(), br.ReadSingle(), br.ReadSingle()),
                    EndColor = new Color(br.ReadSingle(), br.ReadSingle(), br.ReadSingle(), br.ReadSingle()),
                    SizeEnd = br.ReadSingle(),
                    RotSpeed = br.ReadSingle(),
                    ShapeType = br.ReadByte(),
                    ShapeRadius = br.ReadSingle(),
                    ShapeAngle = br.ReadSingle(),
                    ShapeScale = ReadVec3(br),
                    VelLinear = ReadVec3(br),
                    TilesX = br.ReadUInt16(),
                    TilesY = br.ReadUInt16(),
                    MeshIdx = br.ReadInt32(),
                    UvScrollU = br.ReadSingle(),
                    UvScrollV = br.ReadSingle(),
                    EmBoost = br.ReadSingle()
                };
                if (isV5)
                {
                    spec.MaskTex = ReadStr(br);
                    spec.Mask2Tex = ReadStr(br);
                    spec.TurbTex = ReadStr(br);
                    spec.MainSt = ReadVec4(br);
                    spec.MaskSt = ReadVec4(br);
                    spec.Mask2St = ReadVec4(br);
                    spec.TurbSt = ReadVec4(br);
                    spec.PanMainMask1 = ReadVec4(br);
                    spec.PanMask2Turb = ReadVec4(br);
                    spec.MatHdrColor = ReadVec4(br);
                    spec.TurbPower = br.ReadSingle();
                    spec.VfxFlags = br.ReadSingle();
                    spec.FresnelPower = br.ReadSingle();
                    spec.MaskPower = br.ReadSingle();
                    spec.AlphaMode = br.ReadSingle();
                    spec.UseSize3D = br.ReadByte() != 0;
                    spec.Size3D = ReadVec3(br);
                    spec.UseRot3D = br.ReadByte() != 0;
                    spec.Rot3D = ReadVec3(br);
                    if (isV6)
                    {
                        spec.IsV6 = true;
                        spec.LengthScale = br.ReadSingle();
                        spec.VelocityScale = br.ReadSingle();
                        if (isV7)
                        {
                            spec.IsV7 = true;
                            spec.MaxParticleSize = br.ReadSingle();
                            spec.ShapeRadiusThickness = br.ReadSingle();
                            if (isV8)
                            {
                                spec.IsV8 = true;
                                // 1. Material Dissolve + Decompiled Shader Params
                                _ = ReadStr(br);
                                _ = ReadVec4(br); _ = ReadVec4(br); _ = ReadVec4(br); _ = ReadVec4(br);
                                // 2. Pivot + StartColorMin
                                spec.Pivot = ReadVec3(br);
                                _ = br.ReadByte();
                                _ = ReadVec4(br);
                                // 3. ColorOverLifetime gradient
                                byte cEn = br.ReadByte();
                                byte nRgb = br.ReadByte();
                                byte nAlp = br.ReadByte();
                                _ = cEn;
                                for (int k = 0; k < nRgb; k++) _ = ReadVec4(br);
                                for (int k = 0; k < nAlp; k++) { _ = br.ReadSingle(); _ = br.ReadSingle(); }
                                // 4. SizeOverLifetime curves
                                byte sMode = br.ReadByte();
                                if (sMode == 1)
                                {
                                    byte nPts = br.ReadByte();
                                    for (int k = 0; k < nPts; k++) { _ = br.ReadSingle(); _ = br.ReadSingle(); }
                                }
                                else if (sMode == 2)
                                {
                                    for (int ax = 0; ax < 3; ax++)
                                    {
                                        byte nPts = br.ReadByte();
                                        for (int k = 0; k < nPts; k++) { _ = br.ReadSingle(); _ = br.ReadSingle(); }
                                    }
                                }
                                // 5. VelocityOverLifetime extra
                                byte vf = br.ReadByte();
                                if ((vf & 1) != 0) _ = ReadVec3(br);
                                if ((vf & 2) != 0) { _ = ReadVec3(br); _ = ReadVec3(br); }
                                if ((vf & 4) != 0) { _ = br.ReadSingle(); _ = br.ReadSingle(); }
                                if ((vf & 8) != 0) { _ = br.ReadSingle(); _ = br.ReadSingle(); }
                                // 6. ForceOverLifetime
                                byte fEn = br.ReadByte();
                                if (fEn != 0) { _ = br.ReadByte(); _ = ReadVec3(br); _ = ReadVec3(br); }
                                // 7. NoiseModule
                                byte nEn = br.ReadByte();
                                if (nEn != 0)
                                {
                                    spec.NoiseEnabled = true;
                                    spec.NoiseParams = ReadVec4(br);
                                    spec.NoisePosAmt = br.ReadSingle();
                                }
                                // 8. ClampVelocityModule
                                byte clEn = br.ReadByte();
                                if (clEn != 0) { _ = br.ReadSingle(); _ = br.ReadSingle(); }
                                // 9. UVModule
                                byte uEn = br.ReadByte();
                                if (uEn != 0)
                                {
                                    _ = br.ReadByte(); _ = br.ReadByte();
                                    for (int k = 0; k < 5; k++) _ = br.ReadSingle();
                                }
                                // 10. CustomDataModule
                                byte cdM = br.ReadByte();
                                for (int bit = 1; bit <= 2; bit <<= 1)
                                {
                                    if ((cdM & bit) != 0)
                                    {
                                        for (int comp = 0; comp < 4; comp++)
                                        {
                                            byte cmode = br.ReadByte();
                                            if (cmode == 0) _ = br.ReadSingle();
                                            else if (cmode == 2) { _ = br.ReadSingle(); _ = br.ReadSingle(); }
                                            else
                                            {
                                                byte nPts = br.ReadByte();
                                                for (int k = 0; k < nPts; k++) { _ = br.ReadSingle(); _ = br.ReadSingle(); }
                                            }
                                        }
                                    }
                                }
                                // 11. TrailModule
                                byte trEn = br.ReadByte();
                                if (trEn != 0)
                                {
                                    _ = br.ReadByte();
                                    for (int k = 0; k < 5; k++) _ = br.ReadSingle();
                                    _ = br.ReadByte();
                                    _ = ReadStr(br);
                                    _ = ReadVec4(br);
                                }
                                // 12. ShapeModule extra
                                spec.ShapePos = ReadVec3(br);
                                spec.ShapeRot = ReadVec3(br);
                                spec.ShapeRandDir = br.ReadSingle();
                                spec.ShapeSphDir = br.ReadSingle();
                            }
                        }
                    }
                }
                else
                {
                    spec.PanMainMask1 = new Vector4(spec.UvScrollU, spec.UvScrollV, 0f, 0f);
                }
                list.Add(spec);
            }
            return list;
        }

        public static ParticleSystem SpawnVfx(
            Transform parent,
            BridgeVfxSpec spec,
            Mesh[] meshes,
            Func<string, Texture2D> texLoader,
            Texture2D softDotFallback,
            Texture2D whiteTex,
            Texture2D midGreyTex,
            Shader vfxAddShader,
            Shader vfxAlphaShader,
            List<Material> matOwner,
            Vector3 stageOrigin)
        {
            if (spec == null) return null;
            Shader sh = spec.Additive ? (vfxAddShader ?? vfxAlphaShader) : (vfxAlphaShader ?? vfxAddShader);
            if (sh == null) return null;

            var go = new GameObject("VFX_" + (spec.Name ?? "Particle"));
            go.layer = BridgeSceneStage.BridgeLayer;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = spec.Pos;
            go.transform.localRotation = spec.Rot;
            go.transform.localScale = new Vector3(
                (spec.Scale.x < 0f ? -1f : 1f) * Mathf.Clamp(Mathf.Abs(spec.Scale.x), 0.005f, 1500f),
                (spec.Scale.y < 0f ? -1f : 1f) * Mathf.Clamp(Mathf.Abs(spec.Scale.y), 0.005f, 1500f),
                (spec.Scale.z < 0f ? -1f : 1f) * Mathf.Clamp(Mathf.Abs(spec.Scale.z), 0.005f, 1500f));

            int rawFlags = Mathf.RoundToInt(spec.VfxFlags);
            // Strictly mask off bit 7 (128 = Lounge Interior-Hull Exclusion) so Command Bridge interior VFX never clip!
            int shaderFlags = rawFlags & 127;
            bool flipX = (rawFlags & 256) != 0;
            bool flipY = (rawFlags & 512) != 0;
            bool flipZ = (rawFlags & 1024) != 0;
            int renderAlign = (rawFlags >> 11) & 7;
            bool shapeEnabled = !spec.IsV6 || (rawFlags & 16384) != 0;
            bool velWorldSpace = spec.IsV6 && (rawFlags & 32768) != 0;
            int shapeArcByte = (rawFlags >> 16) & 255;
            bool isLocalCard = (spec.RenderMode == 0 && renderAlign == 2);

            bool isPersistentMesh = (spec.RenderMode == 4 && spec.Rate <= 0.001f && spec.Burst > 0f)
                                    || (spec.RenderMode == 4 && spec.MaxParticles <= 2 && Mathf.Abs(spec.SpeedMin) < 0.001f && Mathf.Abs(spec.SpeedMax) < 0.001f && (spec.Burst > 0f || spec.Rate >= 10f))
                                    || (isLocalCard && spec.Rate <= 0.001f && spec.Burst > 0f)
                                    || (isLocalCard && spec.MaxParticles <= 2 && Mathf.Abs(spec.SpeedMin) < 0.001f && Mathf.Abs(spec.SpeedMax) < 0.001f && (spec.Burst > 0f || spec.Rate >= 10f))
                                    || (spec.LifeMin >= 30f && spec.Rate <= 0.001f && spec.Burst > 0f);
            bool hasValidMesh = spec.RenderMode == 4 && meshes != null && spec.MeshIdx >= 0 && spec.MeshIdx < meshes.Length && meshes[spec.MeshIdx] != null;
            bool isStationaryStaticMesh = isPersistentMesh && (hasValidMesh || isLocalCard)
                                          && Mathf.Abs(spec.SpeedMin) < 0.001f && Mathf.Abs(spec.SpeedMax) < 0.001f
                                          && spec.VelLinear.sqrMagnitude < 0.0001f
                                          && Mathf.Abs(spec.Gravity) < 0.001f
                                          && Mathf.Abs(spec.RotSpeed) < 0.1f;

            Color sc = spec.StartColor;
            sc.r = Mathf.Clamp01(sc.r);
            sc.g = Mathf.Clamp01(sc.g);
            sc.b = Mathf.Clamp01(sc.b);
            sc.a = Mathf.Clamp(sc.a, 0.005f, 1.0f);

            Texture2D mainTex = !string.IsNullOrEmpty(spec.TexName) ? texLoader?.Invoke(spec.TexName) : null;
            Texture2D maskTex = !string.IsNullOrEmpty(spec.MaskTex) ? texLoader?.Invoke(spec.MaskTex) : null;
            Texture2D mask2Tex = !string.IsNullOrEmpty(spec.Mask2Tex) ? texLoader?.Invoke(spec.Mask2Tex) : null;
            Texture2D turbTex = !string.IsNullOrEmpty(spec.TurbTex) ? texLoader?.Invoke(spec.TurbTex) : null;

            Texture2D fallbackMain = (maskTex != null || mask2Tex != null) ? whiteTex : softDotFallback;

            var mat = new Material(sh) { name = "Gfl2BridgeVfxMat_" + (spec.Name ?? "Part") };
            if ((spec.Name ?? "").StartsWith("light_CM", StringComparison.OrdinalIgnoreCase))
                mat.renderQueue = 3025;
            mat.SetTexture(BaseMapId, mainTex != null ? mainTex : fallbackMain);
            mat.SetTexture(BumpMapId, maskTex != null ? maskTex : whiteTex);
            mat.SetTexture(RmoTexId, mask2Tex != null ? mask2Tex : whiteTex);
            mat.SetTexture(DissolveTexId, turbTex != null ? turbTex : midGreyTex);

            mat.SetVector(BaseMapStId, spec.MainSt);
            mat.SetVector(BumpMapStId, spec.MaskSt);
            mat.SetVector(RmoTexStId, spec.Mask2St);
            mat.SetVector(DissolveTexStId, spec.TurbSt);
            mat.SetVector(FinalTintId, spec.PanMainMask1);
            mat.SetVector(AoeSelectColorId, spec.PanMask2Turb);
            mat.SetFloat(EmissiveIntensityId, Mathf.Clamp(spec.EmBoost, 0.1f, 3.0f));
            mat.SetFloat(DissolveIntensityId, spec.TurbPower);
            mat.SetFloat(EnableHoloScanId, (float)shaderFlags);
            mat.SetFloat(HoloIntensityId, spec.FresnelPower);
            mat.SetFloat(HoloWidthId, spec.MaskPower > 0.05f ? spec.MaskPower : 1f);
            mat.SetFloat(UseRampMapId, spec.AlphaMode);
            mat.SetVector(TutorialColorId, new Vector4(stageOrigin.x, stageOrigin.y, stageOrigin.z, 0f));

            if (isStationaryStaticMesh)
            {
                Vector4 hdrWithAlpha = spec.MatHdrColor;
                hdrWithAlpha.w = Mathf.Clamp01(hdrWithAlpha.w * sc.a);
                mat.SetVector(BaseColorId, hdrWithAlpha);
                mat.SetVector(HoloColorId, new Vector4(sc.r, sc.g, sc.b, 1f));
                matOwner?.Add(mat);

                var meshGo = new GameObject("VFXMesh_" + (spec.Name ?? "Static"));
                meshGo.layer = BridgeSceneStage.BridgeLayer;
                meshGo.transform.SetParent(go.transform, false);
                meshGo.transform.localPosition = Vector3.zero;
                if (spec.UseRot3D)
                    meshGo.transform.localRotation = Quaternion.Euler(spec.Rot3D);
                else if (Mathf.Abs(spec.Rot3D.z) > 0.1f)
                    meshGo.transform.localRotation = Quaternion.Euler(0f, 0f, spec.Rot3D.z);
                else
                    meshGo.transform.localRotation = Quaternion.identity;

                float fxSign = flipX ? -1f : 1f;
                float fySign = flipY ? -1f : 1f;
                float fzSign = flipZ ? -1f : 1f;
                if (spec.UseSize3D)
                {
                    meshGo.transform.localScale = new Vector3(
                        fxSign * Mathf.Clamp(Mathf.Abs(spec.Size3D.x), 0.005f, 250f),
                        fySign * Mathf.Clamp(Mathf.Abs(spec.Size3D.y), 0.005f, 250f),
                        fzSign * Mathf.Clamp(Mathf.Abs(spec.Size3D.z), 0.005f, 250f));
                }
                else
                {
                    float sz = Mathf.Clamp(spec.SizeMin, 0.005f, 250f);
                    meshGo.transform.localScale = new Vector3(fxSign * sz, fySign * sz, fzSign * sz);
                }

                var mf = meshGo.AddComponent<MeshFilter>();
                mf.sharedMesh = hasValidMesh ? meshes[spec.MeshIdx] : GetOrCreateLocalCardQuad();
                var mr = meshGo.AddComponent<MeshRenderer>();
                mr.sharedMaterial = mat;
                mr.shadowCastingMode = ShadowCastingMode.Off;
                mr.receiveShadows = false;
                mr.lightProbeUsage = LightProbeUsage.Off;
                mr.reflectionProbeUsage = ReflectionProbeUsage.Off;
                return null;
            }

            mat.SetVector(BaseColorId, spec.MatHdrColor);
            mat.SetVector(HoloColorId, Vector4.one);
            matOwner?.Add(mat);

            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            var main = ps.main;
            main.playOnAwake = false;
            main.loop = isPersistentMesh || spec.Looping;
            main.duration = isPersistentMesh ? 999f : Mathf.Clamp(spec.Duration, 0.25f, 999f);
            main.startDelay = isPersistentMesh ? 0f : Mathf.Clamp(spec.StartDelay, 0f, 3f);
            main.startLifetime = isPersistentMesh
                ? new ParticleSystem.MinMaxCurve(1000f, 1000f)
                : new ParticleSystem.MinMaxCurve(
                    Mathf.Clamp(spec.LifeMin, 0.15f, 999f),
                    Mathf.Clamp(Mathf.Max(spec.LifeMin, spec.LifeMax), 0.15f, 999f));
            main.startSpeed = new ParticleSystem.MinMaxCurve(
                Mathf.Clamp(spec.SpeedMin, -20f, 20f),
                Mathf.Clamp(Mathf.Max(spec.SpeedMin, spec.SpeedMax), -20f, 20f));

            if (spec.UseSize3D)
            {
                main.startSize3D = true;
                main.startSizeX = Mathf.Clamp(Mathf.Abs(spec.Size3D.x), 0.005f, 250f);
                main.startSizeY = Mathf.Clamp(Mathf.Abs(spec.Size3D.y), 0.005f, 250f);
                main.startSizeZ = Mathf.Clamp(Mathf.Abs(spec.Size3D.z), 0.005f, 250f);
            }
            else
            {
                main.startSize = new ParticleSystem.MinMaxCurve(
                    Mathf.Clamp(spec.SizeMin, 0.005f, 250f),
                    Mathf.Clamp(Mathf.Max(spec.SizeMin, spec.SizeMax), 0.005f, 250f));
            }

            if (spec.UseRot3D)
            {
                main.startRotation3D = true;
                main.startRotationX = spec.Rot3D.x * Mathf.Deg2Rad;
                main.startRotationY = spec.Rot3D.y * Mathf.Deg2Rad;
                main.startRotationZ = spec.Rot3D.z * Mathf.Deg2Rad;
            }
            else if (Mathf.Abs(spec.Rot3D.z) > 0.1f)
            {
                main.startRotation = spec.Rot3D.z * Mathf.Deg2Rad;
            }

            main.gravityModifier = Mathf.Clamp(spec.Gravity, -5f, 5f);
            main.maxParticles = Mathf.Clamp(spec.MaxParticles, 1, 200);
            main.simulationSpace = (spec.SimSpace == 1 && !isPersistentMesh)
                ? ParticleSystemSimulationSpace.World
                : ParticleSystemSimulationSpace.Local;
            main.scalingMode = ParticleSystemScalingMode.Local;
            main.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;
            main.prewarm = !isPersistentMesh && spec.Looping && spec.Duration <= 20f;
            main.startColor = sc;

            var em = ps.emission;
            em.enabled = true;
            em.rateOverTime = Mathf.Clamp(spec.Rate, 0f, 220f);
            if (spec.Burst > 0.5f)
            {
                short cnt = (short)Mathf.Clamp(Mathf.RoundToInt(spec.Burst), 1, 32);
                em.burstCount = 1;
                em.SetBurst(0, new ParticleSystem.Burst(0f, cnt));
            }

            bool doShape = !isPersistentMesh && shapeEnabled;
            ParticleSystemShapeType st;
            switch (spec.ShapeType)
            {
                case 0: st = ParticleSystemShapeType.Sphere; break;
                case 2: st = ParticleSystemShapeType.Hemisphere; break;
                case 5: st = ParticleSystemShapeType.Box; break;
                case 8: st = ParticleSystemShapeType.ConeVolume; break;
                case 10: st = ParticleSystemShapeType.Circle; break;
                case 17: st = ParticleSystemShapeType.Donut; break;
                default: st = ParticleSystemShapeType.Cone; break;
            }
            Il2CppParticleCompat.ConfigureShape(
                ps, doShape, st,
                Mathf.Clamp(spec.ShapeRadius, 0.001f, 600f),
                spec.IsV7, Mathf.Clamp01(spec.ShapeRadiusThickness),
                Mathf.Clamp(spec.ShapeAngle, 0f, 85f),
                shapeArcByte > 0 && shapeArcByte < 255, Mathf.Clamp(shapeArcByte * (360f / 255f), 1f, 360f),
                new Vector3(Mathf.Clamp(spec.ShapeScale.x, 0.005f, 200f), Mathf.Clamp(spec.ShapeScale.y, 0.005f, 200f), Mathf.Clamp(spec.ShapeScale.z, 0.005f, 200f)),
                spec.IsV8, spec.ShapePos, spec.ShapeRot, Mathf.Clamp01(spec.ShapeRandDir), Mathf.Clamp01(spec.ShapeSphDir));

            if (spec.IsV8 && spec.NoiseEnabled && !isPersistentMesh)
            {
                Il2CppParticleCompat.ConfigureNoise(ps, true,
                    Mathf.Clamp(spec.NoiseParams.x, 0f, 5f),
                    Mathf.Clamp(spec.NoiseParams.y, 0.01f, 20f),
                    Mathf.Clamp(spec.NoiseParams.z, 0f, 10f),
                    Mathf.Clamp(spec.NoisePosAmt, 0f, 3f));
            }

            if (!isPersistentMesh && spec.LifeMin < 30f)
            {
                var grad = new Gradient();
                Color ec = spec.EndColor;
                ec.r = Mathf.Clamp01(ec.r);
                ec.g = Mathf.Clamp01(ec.g);
                ec.b = Mathf.Clamp01(ec.b);
                grad.SetKeys(
                    new[]
                    {
                        new GradientColorKey(Color.white, 0f),
                        new GradientColorKey(new Color(
                            sc.r > 0.01f ? Mathf.Clamp01(ec.r / sc.r) : 1f,
                            sc.g > 0.01f ? Mathf.Clamp01(ec.g / sc.g) : 1f,
                            sc.b > 0.01f ? Mathf.Clamp01(ec.b / sc.b) : 1f), 1f)
                    },
                    new[]
                    {
                        new GradientAlphaKey(0f, 0f),
                        new GradientAlphaKey(1f, 0.14f),
                        new GradientAlphaKey(0.84f, 0.74f),
                        new GradientAlphaKey(0f, 1f)
                    });
                Il2CppParticleCompat.ConfigureColorOverLifetime(ps, grad, sc);
            }
            else
            {
                Il2CppParticleCompat.ConfigureColorOverLifetime(ps, null, sc);
            }

            if (!isPersistentMesh && Mathf.Abs(spec.SizeEnd - 1f) > 0.05f)
            {
                Il2CppParticleCompat.ConfigureSizeOverLifetime(ps, true,
                    new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, Mathf.Clamp(spec.SizeEnd, 0.05f, 2.5f))));
            }

            if (spec.VelLinear.sqrMagnitude > 0.0001f)
            {
                Il2CppParticleCompat.ConfigureVelocityOverLifetime(ps, true,
                    velWorldSpace ? ParticleSystemSimulationSpace.World : ParticleSystemSimulationSpace.Local,
                    new Vector3(Mathf.Clamp(spec.VelLinear.x, -120f, 120f), Mathf.Clamp(spec.VelLinear.y, -120f, 120f), Mathf.Clamp(spec.VelLinear.z, -120f, 120f)));
            }

            if (Mathf.Abs(spec.RotSpeed) > 1f)
            {
                var rotMod = ps.rotationOverLifetime;
                rotMod.enabled = true;
                rotMod.z = Mathf.Deg2Rad * Mathf.Clamp(spec.RotSpeed, -360f, 360f);
            }

            if (spec.TilesX > 1 || spec.TilesY > 1)
            {
                Il2CppParticleCompat.ConfigureTextureSheet(ps, true,
                    Mathf.Clamp(spec.TilesX, 1, 16), Mathf.Clamp(spec.TilesY, 1, 16), 1);
            }

            var psr = go.GetComponent<ParticleSystemRenderer>();
            psr.shadowCastingMode = ShadowCastingMode.Off;
            psr.receiveShadows = false;
            psr.lightProbeUsage = LightProbeUsage.Off;
            psr.reflectionProbeUsage = ReflectionProbeUsage.Off;

            switch (spec.RenderMode)
            {
                case 1:
                    psr.renderMode = ParticleSystemRenderMode.Stretch;
                    psr.velocityScale = spec.IsV6 ? Mathf.Clamp(spec.VelocityScale, 0f, 2f) : 0.06f;
                    psr.lengthScale = spec.IsV6 ? Mathf.Clamp(spec.LengthScale, -12f, 12f) : 1.6f;
                    break;
                case 2: psr.renderMode = ParticleSystemRenderMode.HorizontalBillboard; break;
                case 3: psr.renderMode = ParticleSystemRenderMode.VerticalBillboard; break;
                case 4:
                    if (hasValidMesh)
                    {
                        psr.renderMode = ParticleSystemRenderMode.Mesh;
                        psr.mesh = meshes[spec.MeshIdx];
                        psr.alignment = ParticleSystemRenderSpace.Local;
                    }
                    else
                    {
                        psr.renderMode = ParticleSystemRenderMode.Billboard;
                    }
                    break;
                default:
                    psr.renderMode = ParticleSystemRenderMode.Billboard;
                    psr.alignment = (ParticleSystemRenderSpace)Mathf.Clamp(renderAlign, 0, 4);
                    break;
            }

            if (flipX || flipY || flipZ)
                psr.flip = new Vector3(flipX ? 1f : 0f, flipY ? 1f : 0f, flipZ ? 1f : 0f);

            psr.maxParticleSize = spec.IsV7 ? Mathf.Clamp(spec.MaxParticleSize, 0.02f, 200f) : 15f;
            psr.sharedMaterial = mat;
            ps.Play(true);
            return ps;
        }

        public static Texture2D BuildSoftParticleDotTexture()
        {
            const int sz = 64;
            var tex = new Texture2D(sz, sz, TextureFormat.RGBA32, false, false)
            {
                name = "ElmoBridge_SoftParticleDot",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            float half = (sz - 1) * 0.5f;
            for (int y = 0; y < sz; y++)
            {
                float dy = (y - half) / half;
                for (int x = 0; x < sz; x++)
                {
                    float dx = (x - half) / half;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    float a = Mathf.Pow(Mathf.Clamp01(1f - r), 2.1f);
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
                }
            }
            tex.Apply(false, true);
            return tex;
        }

        private static string ReadStr(BinaryReader br)
        {
            ushort len = br.ReadUInt16();
            return len == 0 ? "" : Encoding.UTF8.GetString(br.ReadBytes(len));
        }

        private static Vector3 ReadVec3(BinaryReader br) =>
            new Vector3(br.ReadSingle(), br.ReadSingle(), br.ReadSingle());

        private static Vector4 ReadVec4(BinaryReader br) =>
            new Vector4(br.ReadSingle(), br.ReadSingle(), br.ReadSingle(), br.ReadSingle());
    }

    internal struct BridgeFloorMaterialEntry
    {
        public Material Mat;
        public float Weight;
    }

    /// <summary>
    /// Dedicated real-time mirrored 1F deck planar floor reflection for 02Aimo_Command_Room_GFPC (Y_local = -0.955).
    /// Driven directly by BridgeCameraLightingGuard.OnPreCull() right after global light registers are uploaded.
    /// </summary>
    internal sealed partial class BridgePlanarReflection : MonoBehaviour
    {
        public BridgePlanarReflection(IntPtr ptr) : base(ptr) { }
        private static readonly int DissolveTexId = Shader.PropertyToID("_DissolveTex");
        private static readonly int DissolveTexStId = Shader.PropertyToID("_DissolveTex_ST");
        private static readonly int DissolveIntensityId = Shader.PropertyToID("_DissolveIntensity");

        private Transform _stageRoot;
        private float _planarFloorLocalY = -0.955f;
        private MeshRenderer _skyDomeRenderer;
        private readonly List<BridgeFloorMaterialEntry> _floorMaterials = new List<BridgeFloorMaterialEntry>();
        private Camera _reflCam;
        private RenderTexture _rt;
        private int _rtW;
        private int _rtH;
        private bool _isRendering;
        private bool _hasRendered;

        public void Init(Transform stageRoot, float planarFloorLocalY, List<BridgeFloorMaterialEntry> floorMaterials, MeshRenderer skyDomeRenderer)
        {
            _stageRoot = stageRoot;
            _planarFloorLocalY = planarFloorLocalY;
            _skyDomeRenderer = skyDomeRenderer;
            _floorMaterials.Clear();
            if (floorMaterials != null)
                _floorMaterials.AddRange(floorMaterials);

            var camGo = new GameObject("ElmoBridgePlanarReflCam");
            camGo.layer = BridgeSceneStage.BridgeLayer;
            camGo.transform.SetParent(transform, false);
            _reflCam = camGo.AddComponent<Camera>();
            _reflCam.enabled = false;
            _reflCam.renderingPath = RenderingPath.Forward;
            _reflCam.allowHDR = false;
            _reflCam.allowMSAA = true;
            _reflCam.useOcclusionCulling = false;
            _reflCam.clearFlags = CameraClearFlags.SolidColor;
            _reflCam.backgroundColor = new Color(0.06f, 0.08f, 0.10f, 1f);
            _reflCam.cullingMask = 1 << BridgeSceneStage.BridgeLayer;
        }

        public void RenderForStageCamera(Camera srcCam)
        {
            if (_isRendering || srcCam == null || _reflCam == null || _stageRoot == null || _floorMaterials.Count == 0)
                return;
            if (!gameObject.activeInHierarchy)
                return;

            float planeWorldY = _stageRoot.position.y + _planarFloorLocalY;
            if (!enabled || srcCam.transform.position.y <= planeWorldY + 0.08f || srcCam.transform.forward.y > 0.38f)
            {
                SetFloorPlanarState(0f, planeWorldY);
                return;
            }

            _isRendering = true;
            bool prevInvert = GL.invertCulling;
            bool prevSkyEnabled = _skyDomeRenderer != null && _skyDomeRenderer.enabled;
            try
            {
                EnsureRT(srcCam);
                SetFloorPlanarState(0f, planeWorldY);
                if (prevSkyEnabled) _skyDomeRenderer.enabled = false;

                _reflCam.fieldOfView = srcCam.fieldOfView;
                _reflCam.aspect = srcCam.aspect > 0.1f ? srcCam.aspect : (16f / 9f);
                _reflCam.nearClipPlane = Mathf.Max(0.10f, srcCam.nearClipPlane * 0.5f);
                _reflCam.farClipPlane = Mathf.Min(36f, srcCam.farClipPlane);
                _reflCam.targetTexture = _rt;

                Vector3 pos = new Vector3(0f, planeWorldY, 0f);
                Vector3 normal = Vector3.up;
                float d = -Vector3.Dot(normal, pos);
                Vector4 reflPlane = new Vector4(normal.x, normal.y, normal.z, d);
                Matrix4x4 reflMat = CalculateReflectionMatrix(reflPlane);

                _reflCam.transform.position = reflMat.MultiplyPoint(srcCam.transform.position);
                _reflCam.worldToCameraMatrix = srcCam.worldToCameraMatrix * reflMat;

                Vector4 clipPlane = CameraSpacePlane(_reflCam, pos, normal, 1.0f, 0.03f);
                _reflCam.projectionMatrix = srcCam.CalculateObliqueMatrix(clipPlane);

                GL.invertCulling = true;
                _reflCam.Render();
                _hasRendered = true;
                RenderGlazing(srcCam);
            }
            catch
            {
            }
            finally
            {
                if (prevSkyEnabled && _skyDomeRenderer != null) _skyDomeRenderer.enabled = true;
                GL.invertCulling = prevInvert;
                if (_reflCam != null) _reflCam.targetTexture = null;
                SetFloorPlanarState((_rt != null && _hasRendered) ? 1.0f : 0f, planeWorldY);
                _isRendering = false;
            }
        }

        private void EnsureRT(Camera srcCam)
        {
            float aspect = srcCam.aspect > 0.1f ? srcCam.aspect : (16f / 9f);
            int targetW = Mathf.Clamp(srcCam.pixelWidth, 640, 1920);
            int targetH = Mathf.Clamp(Mathf.RoundToInt(targetW / aspect), 360, 1440);
            if (_rt != null && _rtW == targetW && _rtH == targetH && _rt.antiAliasing == 1 && _rt.IsCreated())
                return;

            ReleaseRT();
            _rtW = targetW;
            _rtH = targetH;
            _rt = new RenderTexture(_rtW, _rtH, 16, RenderTextureFormat.Default, RenderTextureReadWrite.sRGB)
            {
                name = "ElmoBridge_PlanarReflRT",
                antiAliasing = 1,
                useMipMap = true,
                autoGenerateMips = true,
                filterMode = FilterMode.Trilinear,
                wrapMode = TextureWrapMode.Clamp,
                anisoLevel = 4
            };
            _rt.Create();
        }

        private void SetFloorPlanarState(float opacity, float planeWorldY)
        {
            for (int i = 0; i < _floorMaterials.Count; i++)
            {
                var entry = _floorMaterials[i];
                if (entry.Mat == null) continue;
                entry.Mat.SetFloat(DissolveIntensityId, opacity);
                if (opacity > 0.005f && _rt != null)
                {
                    entry.Mat.SetTexture(DissolveTexId, _rt);
                    entry.Mat.SetVector(DissolveTexStId, new Vector4(entry.Weight, planeWorldY, 0.36f, 1.0f));
                }
            }
        }

        // A hidden stage keeps this camera alive. Its wardrobe buffers have a
        // separate lifetime from the floor and glass textures below.
        internal Camera IdleCamera => _isRendering ? null : _reflCam;

        internal void ReleaseHiddenTargets()
        {
            SetFloorPlanarState(0f, 0f);
            _hasRendered = false;
            ReleaseRT();
            ReleaseGlazingTargets();
        }

        private void ReleaseRT()
        {
            _hasRendered = false;
            if (_rt != null)
            {
                foreach (var entry in _floorMaterials)
                    if (entry.Mat != null && entry.Mat.GetTexture(DissolveTexId) == _rt)
                        entry.Mat.SetTexture(DissolveTexId, null);
                _rt.Release();
                Destroy(_rt);
                _rt = null;
            }
            _rtW = 0;
            _rtH = 0;
        }

        private static Matrix4x4 CalculateReflectionMatrix(Vector4 plane)
        {
            Matrix4x4 m = Matrix4x4.identity;
            m.m00 = 1f - 2f * plane.x * plane.x;
            m.m01 = -2f * plane.x * plane.y;
            m.m02 = -2f * plane.x * plane.z;
            m.m03 = -2f * plane.w * plane.x;

            m.m10 = -2f * plane.y * plane.x;
            m.m11 = 1f - 2f * plane.y * plane.y;
            m.m12 = -2f * plane.y * plane.z;
            m.m13 = -2f * plane.w * plane.y;

            m.m20 = -2f * plane.z * plane.x;
            m.m21 = -2f * plane.z * plane.y;
            m.m22 = 1f - 2f * plane.z * plane.z;
            m.m23 = -2f * plane.w * plane.z;

            m.m30 = 0f;
            m.m31 = 0f;
            m.m32 = 0f;
            m.m33 = 1f;
            return m;
        }

        private static Vector4 CameraSpacePlane(Camera cam, Vector3 pos, Vector3 normal, float sideSign, float clipOffset)
        {
            Vector3 offsetPos = pos + normal * clipOffset;
            Matrix4x4 m = cam.worldToCameraMatrix;
            Vector3 cPos = m.MultiplyPoint(offsetPos);
            Vector3 cNormal = m.MultiplyVector(normal).normalized * sideSign;
            return new Vector4(cNormal.x, cNormal.y, cNormal.z, -Vector3.Dot(cPos, cNormal));
        }

        private void OnDestroy()
        {
            SetFloorPlanarState(0f, 0f);
            ReleaseGlazing();
            ReleaseRT();
            _floorMaterials.Clear();
            if (_reflCam != null)
            {
                Destroy(_reflCam.gameObject);
                _reflCam = null;
            }
        }
    }
}
