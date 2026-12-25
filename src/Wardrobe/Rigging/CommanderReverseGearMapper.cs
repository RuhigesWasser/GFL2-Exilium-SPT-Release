using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Gfl2.Destroyer
{
    /// <summary>
    /// Reverse Bear-to-Commander 3D Anatomical Gear Mapper:
    /// Keeps Male Commander's own hair, shoulders, jacket, and pants 100% pristine (zero hair-denting,
    /// zero shoulder cliffs, zero hip splits) while smoothly mapping all vanilla EFT rigid & skinned gear
    /// from BSG's authored Bear_Head_0 / Bear_Body reference surfaces onto Commander's exact surface & proxy rig.
    /// </summary>
    internal sealed partial class CommanderReverseGearMapper : IDisposable
    {
        internal enum RigidGearWarpMode : byte
        {
            None = 0,
            HelmetChinstrap = 1,
            StandaloneHeadset = 2,
            RigidMaskFullForehead = 3,
            RigidMaskOpenForehead = 4,
            RigidMaskUnderHelmet = 5
        }

        internal enum SkinnedGearWarpMode : byte
        {
            TorsoGear = 1,
            ArmBand = 2,
            HeadHoodOrBalaclava = 3
        }

        private const int PolarAzBins = 72;
        private const int PolarElBins = 36;
        private const int TorsoNy = 28;
        private const int TorsoNa = 36;
        private const float TorsoYMin = 0.96f;
        private const float TorsoYMax = 1.54f;
        private const float TorsoCenterZ = 0.015f;
        private const float TorsoShoulderLiftY = 0.01282f;

        private const int SleeveBandNt = 16;
        private const int SleeveBandNa = 48;
        private const float SleeveBandT0 = 0.456f;
        private const float SleeveBandT1 = 0.648f;

        private static readonly Vector3 EftHeadRestPos = new Vector3(0.000630f, 1.631241f, -0.020762f);
        private static readonly Vector3 EftLeftUpperArmPos = new Vector3(-0.161920f, 1.449090f, -0.044700f);
        private static readonly Vector3 EftLeftForearmPos = new Vector3(-0.347600f, 1.368100f, 0.171800f);
        private static readonly Vector3 EftRightUpperArmPos = new Vector3(0.163300f, 1.449090f, -0.044700f);

        private static readonly float[] BalaclavaCurveYf;
        private static readonly float[] BalaclavaCurveYb;
        private static readonly float[] BalaclavaCurveZb;
        private static readonly float[] BalaclavaCurveZc;
        private static readonly float[] BalaclavaCurveXs;
        private const float BalaGridMinY = -0.16f;
        private const float BalaGridMaxY = +0.21f;
        private const int BalaGridN = 149;

        private static readonly float[] HelmetKnotsB = { -0.135f, -0.105f, -0.075f, -0.050f, -0.015f, +0.030f };
        private static readonly float[] HelmetKnotsC = { -0.063f, -0.059f, -0.055f, -0.042f, -0.010f, +0.0439f };
        private static readonly float[] HelmetFzOff  = { -0.020f, -0.018f, -0.030f, -0.035f, -0.033f, -0.0330f };

        private static readonly Dictionary<string, Matrix4x4> EftBoneRestWorld =
            new Dictionary<string, Matrix4x4>(48, StringComparer.Ordinal);
        private static readonly Dictionary<string, string> EftToCommanderBoneName =
            new Dictionary<string, string>(48, StringComparer.Ordinal)
            {
                { "Base HumanPelvis", "Root_M" },
                { "Base HumanSpine1", "Spine1_M" },
                { "Base HumanSpine2", "Spine2_M" },
                { "Base HumanSpine3", "Chest_M" },
                { "Base HumanRibcage", "Chest_M" },
                { "Base HumanBackpack", "Chest_M" },
                { "Base HumanGear1", "Spine1_M" },
                { "Base HumanGear2", "Spine1_M" },
                { "Base HumanGear3", "Spine1_M" },
                { "Base HumanGear4", "Spine1_M" },
                { "Base HumanGear4_1", "Spine1_M" },
                { "Base HumanGear5", "Spine1_M" },
                { "Base HumanNeck", "Neck_M" },
                { "Base HumanHead", "Head_M" },
                { "Base HumanLCollarbone", "Scapula_L" },
                { "Base HumanRCollarbone", "Scapula_R" },
                { "LCollarbone_anim", "Scapula_L" },
                { "RCollarbone_anim", "Scapula_R" },
                { "Base HumanLUpperarm", "Shoulder_L" },
                { "Base HumanRUpperarm", "Shoulder_R" },
                { "Base HumanLForearm1", "Elbow_L" },
                { "Base HumanLForearm2", "Elbow_L" },
                { "Base HumanLForearm3", "Wrist_L" },
                { "Base HumanLPalm", "Wrist_L" },
                { "Base HumanRForearm1", "Elbow_R" },
                { "Base HumanRForearm2", "Elbow_R" },
                { "Base HumanRForearm3", "Wrist_R" },
                { "Base HumanRPalm", "Wrist_R" },
                { "Base HumanLThigh1", "Hip_L" },
                { "Base HumanLThigh2", "Hip_L" },
                { "Base HumanLCalf", "Knee_L" },
                { "Base HumanRThigh1", "Hip_R" },
                { "Base HumanRThigh2", "Hip_R" },
                { "Base HumanRCalf", "Knee_R" }
            };

        static CommanderReverseGearMapper()
        {
            // 11-knot 3D anatomical Bear_Head_0 -> Commander Head_M diffeomorphism:
            // Accounts for Base HumanHead (z=-0.0208, y=1.6312) vs Head_M (z=+0.0275, y=1.6413) +48.2mm pivot delta,
            // Bear Menton (-0.124m) vs Commander Menton (-0.0566m), and V-shaped anime jaw taper (half_x 0.048m vs 0.070m).
            float[] kb      = { -0.145f, -0.124f, -0.085f, -0.065f, -0.038f, -0.012f, +0.025f, +0.050f, +0.085f, +0.130f, +0.185f };
            float[] kycFace = { -0.075f, -0.064f, -0.0585f,-0.043f, -0.021f, -0.005f, +0.016f, +0.046f, +0.078f, +0.124f, +0.188f };
            float[] kycBack = { -0.072f, -0.060f, -0.038f, -0.027f, -0.010f, +0.008f, +0.034f, +0.052f, +0.086f, +0.132f, +0.190f };
            float[] kzb     = { +0.045f, +0.056f, +0.115f, +0.133f, +0.138f, +0.141f, +0.153f, +0.142f, +0.132f, +0.120f, +0.060f };
            float[] kzc     = { +0.022f, +0.035f, +0.068f, +0.079f, +0.082f, +0.094f, +0.106f, +0.095f, +0.094f, +0.090f, +0.036f };
            float[] kxs     = {  0.700f,  0.700f,  0.715f,  0.740f,  0.765f,  0.795f,  0.855f,  0.865f,  0.875f,  0.900f,  0.955f };

            BalaclavaCurveYf = new float[BalaGridN];
            BalaclavaCurveYb = new float[BalaGridN];
            BalaclavaCurveZb = new float[BalaGridN];
            BalaclavaCurveZc = new float[BalaGridN];
            BalaclavaCurveXs = new float[BalaGridN];
            for (int i = 0; i < BalaGridN; i++)
            {
                float y = Mathf.Lerp(BalaGridMinY, BalaGridMaxY, i / (float)(BalaGridN - 1));
                BalaclavaCurveYf[i] = InterpPiecewise(y, kb, kycFace);
                BalaclavaCurveYb[i] = InterpPiecewise(y, kb, kycBack);
                BalaclavaCurveZb[i] = InterpPiecewise(y, kb, kzb);
                BalaclavaCurveZc[i] = InterpPiecewise(y, kb, kzc);
                BalaclavaCurveXs[i] = InterpPiecewise(y, kb, kxs);
            }
            SmoothCurve1D(BalaclavaCurveYf, 2);
            SmoothCurve1D(BalaclavaCurveYb, 2);
            SmoothCurve1D(BalaclavaCurveZb, 2);
            SmoothCurve1D(BalaclavaCurveZc, 2);
            SmoothCurve1D(BalaclavaCurveXs, 2);

            AddEftBone("Base HumanPelvis", -0.000000f, -0.000000f, -1.000000f, 0.000000f, -0.999994f, 0.003489f, -0.000000f, 0.928000f, 0.003489f, 0.999994f, -0.000000f, -0.015220f, 0.000000f, 0.000000f, 0.000000f, 1.000000f);
            AddEftBone("Base HumanSpine1", -0.000015f, 0.000784f, -1.000000f, 0.000000f, -0.983882f, 0.178823f, 0.000155f, 0.975173f, 0.178823f, 0.983882f, 0.000769f, -0.018995f, 0.000000f, 0.000000f, 0.000000f, 1.000000f);
            AddEftBone("Base HumanSpine2", -0.011339f, -0.023101f, -0.999669f, 0.000002f, -0.976680f, 0.214616f, 0.006119f, 1.134963f, 0.214404f, 0.976426f, -0.024996f, -0.048037f, 0.000000f, 0.000000f, 0.000000f, 1.000000f);
            AddEftBone("Base HumanSpine3", 0.006837f, 0.012460f, -0.999899f, 0.002113f, -0.987496f, -0.157412f, -0.008714f, 1.316754f, -0.157505f, 0.987455f, 0.011228f, -0.087945f, 0.000000f, 0.000000f, 0.000000f, 1.000000f);
            AddEftBone("Base HumanRibcage", -0.168431f, 0.634206f, -0.754595f, 0.000683f, -0.887169f, -0.431179f, -0.164366f, 1.523310f, -0.429607f, 0.641769f, 0.635273f, -0.054999f, 0.000000f, 0.000000f, 0.000000f, 1.000000f);
            AddEftBone("Base HumanBackpack", 0.008799f, 0.011161f, -0.999899f, 0.000683f, -0.999933f, 0.007685f, -0.008713f, 1.189906f, 0.007587f, 0.999909f, 0.011228f, -0.167130f, 0.000000f, 0.000000f, 0.000000f, 1.000000f);
            AddEftBone("Base HumanGear1", -0.023261f, 0.092010f, 0.995487f, 0.160687f, 0.239365f, -0.966281f, 0.094904f, 1.170653f, 0.970652f, 0.240492f, 0.000453f, -0.001977f, 0.000000f, 0.000000f, 0.000000f, 1.000000f);
            AddEftBone("Base HumanGear2", -0.999529f, 0.004957f, 0.030285f, 0.000053f, -0.004207f, -0.999685f, 0.024764f, 1.164938f, 0.030398f, 0.024625f, 0.999235f, 0.145279f, 0.000000f, 0.000000f, 0.000000f, 1.000000f);
            AddEftBone("Base HumanGear3", -0.070283f, -0.061688f, -0.995618f, -0.154516f, -0.273156f, -0.958747f, 0.078686f, 1.173018f, -0.959399f, 0.277489f, 0.050533f, -0.002688f, 0.000000f, 0.000000f, 0.000000f, 1.000000f);
            AddEftBone("Base HumanGear4", 0.017070f, 0.005453f, 0.999840f, -0.191108f, 0.999625f, -0.021528f, -0.016949f, 1.221209f, 0.021432f, 0.999754f, -0.005818f, 0.047031f, 0.000000f, 0.000000f, 0.000000f, 1.000000f);
            AddEftBone("Base HumanGear4_1", 0.017070f, 0.005453f, 0.999840f, -0.194417f, 0.999625f, -0.021528f, -0.016949f, 1.095846f, 0.021432f, 0.999754f, -0.005818f, 0.045833f, 0.000000f, 0.000000f, 0.000000f, 1.000000f);
            AddEftBone("Base HumanGear5", -0.000156f, 0.000769f, -1.000000f, 0.000216f, -0.999999f, -0.001653f, 0.000155f, 1.053887f, -0.001652f, 0.999999f, 0.000769f, 0.177465f, 0.000000f, 0.000000f, 0.000000f, 1.000000f);
            AddEftBone("Base HumanNeck", 0.000482f, 0.003489f, -0.999993f, 0.000683f, -0.942870f, -0.333159f, -0.001617f, 1.524130f, -0.333162f, 0.942865f, 0.003130f, -0.058609f, 0.000000f, 0.000000f, 0.000000f, 1.000000f);
            AddEftBone("Base HumanHead", 0.000000f, 0.000049f, -0.999999f, 0.000628f, -1.000001f, -0.000000f, -0.000000f, 1.631241f, 0.000000f, 1.000001f, 0.000049f, -0.020762f, 0.000000f, 0.000000f, 0.000000f, 1.000000f);
            AddEftBone("Base HumanLCollarbone", 0.844205f, -0.419506f, 0.333667f, -0.049318f, 0.380450f, 0.030439f, -0.924301f, 1.499830f, 0.377592f, 0.907243f, 0.185298f, 0.005651f, 0.000000f, 0.000000f, 0.000000f, 1.000000f);
            AddEftBone("LCollarbone_anim", 0.844205f, -0.419506f, 0.333667f, -0.049318f, 0.380450f, 0.030439f, -0.924301f, 1.499830f, 0.377592f, 0.907243f, 0.185298f, 0.005651f, 0.000000f, 0.000000f, 0.000000f, 1.000000f);
            AddEftBone("Base HumanLUpperarm", 0.626367f, 0.518308f, 0.582256f, -0.161919f, 0.273161f, 0.553634f, -0.786684f, 1.449088f, -0.730102f, 0.651802f, 0.205196f, -0.044696f, 0.000000f, 0.000000f, 0.000000f, 1.000000f);
            AddEftBone("Base HumanLForearm1", 0.150917f, 0.807242f, 0.570600f, -0.347643f, -0.073803f, 0.584801f, -0.807813f, 1.368092f, -0.985788f, 0.079800f, 0.147833f, 0.171787f, 0.000000f, 0.000000f, 0.000000f, 1.000000f);
            AddEftBone("Base HumanLForearm2", 0.150917f, 0.768337f, 0.621999f, -0.360268f, -0.073803f, 0.636207f, -0.767981f, 1.374266f, -0.985788f, 0.069995f, 0.152720f, 0.254250f, 0.000000f, 0.000000f, 0.000000f, 1.000000f);
            AddEftBone("Base HumanLForearm3", 0.150917f, 0.687619f, 0.710214f, -0.372892f, -0.073803f, 0.724276f, -0.685550f, 1.380440f, -0.985788f, 0.051044f, 0.160054f, 0.336712f, 0.000000f, 0.000000f, 0.000000f, 1.000000f);
            AddEftBone("Base HumanLPalm", 0.095126f, -0.761617f, 0.641005f, -0.385516f, -0.039023f, 0.640565f, 0.766914f, 1.386613f, -0.994702f, -0.097965f, 0.031213f, 0.419175f, 0.000000f, 0.000000f, 0.000000f, 1.000000f);
            AddEftBone("Base HumanRCollarbone", -0.954662f, -0.013300f, 0.297394f, 0.050683f, 0.287868f, 0.213264f, 0.933623f, 1.499831f, -0.075840f, 0.976904f, -0.199767f, 0.005648f, 0.000000f, 0.000000f, 0.000000f, 1.000000f);
            AddEftBone("RCollarbone_anim", -0.954662f, -0.013300f, 0.297394f, 0.050683f, 0.287868f, 0.213264f, 0.933623f, 1.499831f, -0.075840f, 0.976904f, -0.199767f, 0.005648f, 0.000000f, 0.000000f, 0.000000f, 1.000000f);
            AddEftBone("Base HumanRUpperarm", -0.628594f, -0.518639f, 0.579554f, 0.163286f, 0.272225f, 0.551320f, 0.788633f, 1.449088f, -0.728534f, 0.653499f, -0.205371f, -0.044712f, 0.000000f, 0.000000f, 0.000000f, 1.000000f);
            AddEftBone("Base HumanRForearm1", -0.150829f, -0.809115f, 0.567965f, 0.349671f, -0.074187f, 0.582182f, 0.809668f, 1.368370f, -0.985773f, 0.079986f, -0.147837f, 0.171305f, 0.000000f, 0.000000f, 0.000000f, 1.000000f);
            AddEftBone("Base HumanRForearm2", -0.150829f, -0.769963f, 0.620007f, 0.362288f, -0.074188f, 0.634229f, 0.769579f, 1.374576f, -0.985773f, 0.070078f, -0.152783f, 0.253767f, 0.000000f, 0.000000f, 0.000000f, 1.000000f);
            AddEftBone("Base HumanRForearm3", -0.150828f, -0.688298f, 0.709576f, 0.374905f, -0.074190f, 0.723644f, 0.686175f, 1.380782f, -0.985772f, 0.050851f, -0.160212f, 0.336229f, 0.000000f, 0.000000f, 0.000000f, 1.000000f);
            AddEftBone("Base HumanRPalm", -0.095220f, 0.761606f, 0.641003f, 0.387523f, -0.039021f, 0.640567f, -0.766913f, 1.386988f, -0.994693f, -0.098037f, -0.031278f, 0.418691f, 0.000000f, 0.000000f, 0.000000f, 1.000000f);
            AddEftBone("Base HumanLThigh1", 0.123937f, -0.045343f, 0.991254f, -0.090906f, 0.969698f, 0.217483f, -0.111294f, 0.935374f, -0.210534f, 0.975010f, 0.070923f, 0.005560f, 0.000000f, 0.000000f, 0.000000f, 1.000000f);
            AddEftBone("Base HumanLThigh2", 0.123937f, -0.050709f, 0.990994f, -0.119178f, 0.969698f, 0.218082f, -0.110115f, 0.714171f, -0.210534f, 0.974612f, 0.076201f, 0.053586f, 0.000000f, 0.000000f, 0.000000f, 1.000000f);
            AddEftBone("Base HumanLCalf", 0.108557f, -0.122966f, 0.986457f, -0.147450f, 0.933384f, -0.328852f, -0.143709f, 0.492968f, 0.342069f, 0.936343f, 0.079075f, 0.101613f, 0.000000f, 0.000000f, 0.000000f, 1.000000f);
            AddEftBone("Base HumanRThigh1", -0.123937f, 0.045343f, 0.991254f, 0.090906f, 0.969699f, 0.217480f, 0.111294f, 0.935374f, -0.210531f, 0.975011f, -0.070923f, 0.005560f, 0.000000f, 0.000000f, 0.000000f, 1.000000f);
            AddEftBone("Base HumanRThigh2", -0.123937f, 0.050738f, 0.990992f, 0.119178f, 0.969699f, 0.218082f, 0.110109f, 0.714171f, -0.210531f, 0.974611f, -0.076230f, 0.053586f, 0.000000f, 0.000000f, 0.000000f, 1.000000f);
            AddEftBone("Base HumanRCalf", -0.108070f, 0.122935f, 0.986513f, 0.147450f, 0.933439f, -0.328898f, 0.143242f, 0.492968f, 0.342071f, 0.936330f, -0.079208f, 0.101611f, 0.000000f, 0.000000f, 0.000000f, 1.000000f);
        }

        private static void SmoothCurve1D(float[] arr, int passes)
        {
            var tmp = new float[arr.Length];
            for (int pass = 0; pass < passes; pass++)
            {
                Array.Copy(arr, tmp, arr.Length);
                for (int i = 1; i < arr.Length - 1; i++)
                    arr[i] = 0.25f * tmp[i - 1] + 0.50f * tmp[i] + 0.25f * tmp[i + 1];
            }
        }

        private static void AddEftBone(
            string name,
            float m00, float m01, float m02, float m03,
            float m10, float m11, float m12, float m13,
            float m20, float m21, float m22, float m23,
            float m30, float m31, float m32, float m33)
        {
            var m = new Matrix4x4();
            m.m00 = m00; m.m01 = m01; m.m02 = m02; m.m03 = m03;
            m.m10 = m10; m.m11 = m11; m.m12 = m12; m.m13 = m13;
            m.m20 = m20; m.m21 = m21; m.m22 = m22; m.m23 = m23;
            m.m30 = m30; m.m31 = m31; m.m32 = m32; m.m33 = m33;
            EftBoneRestWorld[name] = m;
        }

        private static float Smooth01(float e0, float e1, float x)
        {
            float t = Mathf.Clamp01((x - e0) / Mathf.Max(0.00001f, e1 - e0));
            return t * t * (3f - 2f * t);
        }

        private static float Quintic01(float e0, float e1, float x)
        {
            float t = Mathf.Clamp01((x - e0) / Mathf.Max(0.00001f, e1 - e0));
            return t * t * t * (t * (t * 6f - 15f) + 10f);
        }

        private static float InterpPiecewise(float x, float[] xs, float[] ys)
        {
            if (x <= xs[0]) return ys[0];
            int last = xs.Length - 1;
            if (x >= xs[last]) return ys[last];
            for (int i = 0; i < last; i++)
            {
                if (x <= xs[i + 1])
                {
                    float t = (x - xs[i]) / Mathf.Max(0.00001f, xs[i + 1] - xs[i]);
                    return Mathf.Lerp(ys[i], ys[i + 1], t);
                }
            }
            return ys[last];
        }

        private static void SampleBalaCurve(
            float yB,
            out float yFace,
            out float yBack,
            out float zRefB,
            out float zRefC,
            out float xScaleFace)
        {
            float f = Mathf.Clamp((yB - BalaGridMinY) / (BalaGridMaxY - BalaGridMinY) * (BalaGridN - 1), 0f, BalaGridN - 1.001f);
            int i0 = Mathf.FloorToInt(f);
            int i1 = Mathf.Min(i0 + 1, BalaGridN - 1);
            float t = f - i0;
            yFace = Mathf.Lerp(BalaclavaCurveYf[i0], BalaclavaCurveYf[i1], t);
            yBack = Mathf.Lerp(BalaclavaCurveYb[i0], BalaclavaCurveYb[i1], t);
            zRefB = Mathf.Lerp(BalaclavaCurveZb[i0], BalaclavaCurveZb[i1], t);
            zRefC = Mathf.Lerp(BalaclavaCurveZc[i0], BalaclavaCurveZc[i1], t);
            xScaleFace = Mathf.Lerp(BalaclavaCurveXs[i0], BalaclavaCurveXs[i1], t);
        }

        private readonly Vector3 cmdHeadRestPos;
        private readonly Vector3 cmdLeftShoulderPos;
        private readonly Vector3 cmdLeftElbowPos;
        private readonly Vector3 cmdRightShoulderPos;
        private readonly Vector3 cmdRightElbowPos;
        private readonly Quaternion armRotL;
        private readonly Quaternion armRotR;
        private readonly Vector3 cranialCenterRel;
        private readonly float[] fullHairShell;
        private readonly float[] tier1HairShell;
        private readonly float[] leftSleeveBandGrid = new float[SleeveBandNt * SleeveBandNa];
        private readonly Dictionary<string, Matrix4x4> cmdBoneBindByName =
            new Dictionary<string, Matrix4x4>(64, StringComparer.Ordinal);
        private readonly Dictionary<long, Mesh> adaptedMeshCache = new Dictionary<long, Mesh>(128);
        private readonly Dictionary<long, byte> headInspectionCache = new Dictionary<long, byte>(64);

        internal CommanderReverseGearMapper(
            Mesh slot0Mesh,
            int[] slot0Palette,
            int[] slot0MatIds,
            Mesh slot2Mesh,
            int[] slot2MatIds,
            string[] matNames,
            Vector3[] tier1HeadPos,
            SourceBone[] sourceBones)
        {
            cmdHeadRestPos = new Vector3(0f, 1.641323f, 0.027459f);
            cmdLeftShoulderPos = new Vector3(-0.1715f, 1.4870f, -0.0216f);
            cmdLeftElbowPos = new Vector3(-0.3356f, 1.3088f, -0.0252f);
            cmdRightShoulderPos = new Vector3(+0.1715f, 1.4870f, -0.0216f);
            cmdRightElbowPos = new Vector3(+0.3356f, 1.3088f, -0.0252f);

            Quaternion cmdRestRotL = Quaternion.identity, cmdCorrL = Quaternion.identity;
            Quaternion cmdRestRotR = Quaternion.identity, cmdCorrR = Quaternion.identity;
            bool hasL = false, hasR = false;

            if (sourceBones != null)
            {
                for (int i = 0; i < sourceBones.Length; i++)
                {
                    string bn = sourceBones[i].Name;
                    if (string.IsNullOrEmpty(bn)) continue;
                    cmdBoneBindByName[bn] = sourceBones[i].Bind;
                    Vector3 rp = sourceBones[i].Rest.GetColumn(3);
                    if (bn == "Head_M") cmdHeadRestPos = rp;
                    else if (bn == "Shoulder_L")
                    {
                        cmdLeftShoulderPos = rp;
                        cmdRestRotL = sourceBones[i].Rest.rotation;
                        cmdCorrL = sourceBones[i].Correction;
                        hasL = true;
                    }
                    else if (bn == "Elbow_L") cmdLeftElbowPos = rp;
                    else if (bn == "Shoulder_R")
                    {
                        cmdRightShoulderPos = rp;
                        cmdRestRotR = sourceBones[i].Rest.rotation;
                        cmdCorrR = sourceBones[i].Correction;
                        hasR = true;
                    }
                    else if (bn == "Elbow_R") cmdRightElbowPos = rp;
                }
            }

            if (hasL && EftBoneRestWorld.TryGetValue("Base HumanLUpperarm", out Matrix4x4 eftUL))
                armRotL = cmdRestRotL * Quaternion.Inverse(eftUL.rotation * cmdCorrL);
            else
                armRotL = Quaternion.FromToRotation(
                    (EftLeftForearmPos - EftLeftUpperArmPos).normalized,
                    (cmdLeftElbowPos - cmdLeftShoulderPos).normalized);

            if (hasR && EftBoneRestWorld.TryGetValue("Base HumanRUpperarm", out Matrix4x4 eftUR))
                armRotR = cmdRestRotR * Quaternion.Inverse(eftUR.rotation * cmdCorrR);
            else
                armRotR = Quaternion.identity;

            cranialCenterRel = new Vector3(0f, 1.705f, 0.012f) - cmdHeadRestPos;
            fullHairShell = BuildCranialHairShell(slot2Mesh, slot2MatIds, matNames, null);
            tier1HairShell = BuildCranialHairShell(slot2Mesh, slot2MatIds, matNames, tier1HeadPos);
            BuildLeftSleeveBandGrid(slot0Mesh, slot0Palette, slot0MatIds, matNames, sourceBones);
        }

        internal void InspectHeadGearOriginalMesh(
            Mesh origMesh,
            bool isSkinned,
            Matrix4x4 mfToModelRoot,
            Vector3 savedUprightOff,
            out bool isFullHood,
            out bool coversForehead,
            out bool coversEyes)
        {
            isFullHood = false;
            coversForehead = false;
            coversEyes = false;
            if (origMesh == null) return;

            long cacheKey = (((long)origMesh.GetInstanceID() & 0xFFFFFFFFL) << 2) | (isSkinned ? 1L : 0L);
            if (headInspectionCache.TryGetValue(cacheKey, out byte flags))
            {
                isFullHood = (flags & 1) != 0;
                coversForehead = (flags & 2) != 0;
                coversEyes = (flags & 4) != 0;
                return;
            }

            if (!TryReadMeshPositions(origMesh, out var rawVerts) || rawVerts.Length < 12)
                return;

            Matrix4x4 skinM0 = Matrix4x4.identity;
            if (isSkinned)
            {
                var bps = origMesh.bindposes;
                if (bps != null && bps.Length > 0 && EftBoneRestWorld.TryGetValue("Base HumanHead", out Matrix4x4 eftHead) &&
                    bps.Length <= 8)
                {
                    // Check if rawVerts are in 3ds Max Z-up space (max Z > 0.7m)
                    float maxZ = float.MinValue;
                    for (int i = 0; i < rawVerts.Length; i += Mathf.Max(1, rawVerts.Length / 64))
                        if (rawVerts[i].z > maxZ) maxZ = rawVerts[i].z;
                    if (maxZ > 0.7f)
                    {
                        skinM0.m11 = 0f; skinM0.m12 = 1f; skinM0.m13 = -0.0268f;
                        skinM0.m21 = -1f; skinM0.m22 = 0f;
                    }
                    else
                    {
                        skinM0 = eftHead * bps[0];
                    }
                }
                else
                {
                    skinM0.m11 = 0f; skinM0.m12 = 1f; skinM0.m13 = -0.0268f;
                    skinM0.m21 = -1f; skinM0.m22 = 0f;
                }
            }

            int eyeHits = 0, foreheadHits = 0, crownHits = 0, rearHits = 0;
            const int AzN = 16, ElN = 8;
            var domeBins = new bool[AzN * ElN];
            int domeFilled = 0, domeTotal = 0;
            // Count upper/rear hemisphere target bins (el >= 3, i.e., above ear plane, excluding front face opening)
            for (int e = 3; e < ElN; e++)
            {
                for (int a = 0; a < AzN; a++)
                {
                    float ang = (a + 0.5f) / AzN * (2f * Mathf.PI) - Mathf.PI;
                    // Azimuth uses Atan2(dz, dx); front is dz > 0 (ang in (0, PI)), rear/sides include ang <= 0.35*PI or >= 0.65*PI
                    if (Mathf.Sin(ang) < 0.70f || e >= 6) domeTotal++;
                }
            }

            Vector3 domeCtr = new Vector3(0f, 0.060f, -0.005f);
            for (int i = 0; i < rawVerts.Length; i++)
            {
                Vector3 pB = isSkinned
                    ? (skinM0.MultiplyPoint3x4(rawVerts[i]) - EftHeadRestPos)
                    : (mfToModelRoot.MultiplyPoint3x4(rawVerts[i]) + savedUprightOff);

                if (pB.z > 0.072f && Mathf.Abs(pB.x) < 0.048f && pB.y >= 0.036f && pB.y <= 0.068f)
                    eyeHits++;
                if (pB.z > 0.064f && Mathf.Abs(pB.x) < 0.052f && pB.y >= 0.100f && pB.y <= 0.155f)
                    foreheadHits++;
                if (pB.y >= 0.118f)
                    crownHits++;
                if (pB.z <= -0.045f && pB.y >= 0.020f && pB.y <= 0.135f)
                    rearHits++;

                Vector3 d = pB - domeCtr;
                float r = d.magnitude;
                if (r > 0.045f && r < 0.22f)
                {
                    int az = ((int)((Mathf.Atan2(d.z, d.x) + Mathf.PI) / (2f * Mathf.PI) * AzN)) % AzN;
                    if (az < 0) az += AzN;
                    int el = Mathf.Clamp((int)((Mathf.Asin(Mathf.Clamp(d.y / r, -1f, 1f)) + Mathf.PI * 0.5f) / Mathf.PI * ElN), 0, ElN - 1);
                    if (el >= 3)
                    {
                        float ang = (az + 0.5f) / AzN * (2f * Mathf.PI) - Mathf.PI;
                        if ((Mathf.Sin(ang) < 0.70f || el >= 6) && !domeBins[el * AzN + az])
                        {
                            domeBins[el * AzN + az] = true;
                            domeFilled++;
                        }
                    }
                }
            }

            coversEyes = eyeHits >= 6;
            coversForehead = foreheadHits >= 8;
            float domeCoverage = domeTotal > 0 ? (domeFilled / (float)domeTotal) : 0f;
            if (isSkinned)
            {
                // Skinned balaclavas, momex, coldgear, ghost, shemagh, smoke all cover crown & rear skull;
                // lower-face bandanas / half-masks stay below y_B < 0.08m (crownHits == 0).
                isFullHood = crownHits >= 12 && rearHits >= 12 && domeCoverage >= 0.55f;
            }
            else
            {
                // Rigid items: only full-enclosure helmets/hoods (Ronin, Jack-o'-lantern, GP-5) cover >= 80% of upper/rear dome
                // AND cover eyes + forehead; open-back face masks with thin straps (CQCM, Shattered, Death Shadow) stay false!
                isFullHood = coversEyes && coversForehead && crownHits >= 16 && rearHits >= 16 && domeCoverage >= 0.80f;
            }

            byte outFlags = (byte)((isFullHood ? 1 : 0) | (coversForehead ? 2 : 0) | (coversEyes ? 4 : 0));
            if (headInspectionCache.Count >= 128) headInspectionCache.Clear();
            headInspectionCache[cacheKey] = outFlags;
        }

        private float[] BuildCranialHairShell(Mesh slot2Mesh, int[] matIds, string[] matNames, Vector3[] overridePos)
        {
            var grid = new float[PolarElBins * PolarAzBins];
            if (slot2Mesh == null) return grid;
            Vector3[] pos = overridePos ?? slot2Mesh.vertices;
            if (pos == null || pos.Length == 0) return grid;

            var bins = new List<float>[PolarElBins * PolarAzBins];
            var seen = new bool[pos.Length];
            int subCount = Mathf.Min(slot2Mesh.subMeshCount, matIds != null ? matIds.Length : 0);
            for (int s = 0; s < subCount; s++)
            {
                int mid = matIds[s];
                string mn = (matNames != null && mid >= 0 && mid < matNames.Length) ? (matNames[mid] ?? string.Empty) : string.Empty;
                bool isHair = mn.EndsWith("_hairuber", StringComparison.OrdinalIgnoreCase) ||
                              mn.EndsWith("_fringeuber", StringComparison.OrdinalIgnoreCase);
                bool isSkin = mn.EndsWith("_faceuber", StringComparison.OrdinalIgnoreCase) ||
                              mn.EndsWith("_skinuber", StringComparison.OrdinalIgnoreCase);
                if (!isHair && !isSkin) continue;

                Array.Clear(seen, 0, seen.Length);
                int[] tris = slot2Mesh.GetTriangles(s);
                if (tris == null) continue;
                for (int t = 0; t < tris.Length; t++)
                {
                    int vi = tris[t];
                    if ((uint)vi >= (uint)pos.Length || seen[vi]) continue;
                    seen[vi] = true;
                    Vector3 rel = pos[vi] - cmdHeadRestPos;
                    // Exclude low ponytail & nape spikes behind neck so rear straps sit snug along occipital curve
                    if (isHair && rel.y < 0.028f && rel.z < -0.050f) continue;

                    Vector3 d = rel - cranialCenterRel;
                    float r = d.magnitude;
                    if (r < 1e-4f) continue;
                    int az = ((int)((Mathf.Atan2(d.z, d.x) + Mathf.PI) / (2f * Mathf.PI) * PolarAzBins)) % PolarAzBins;
                    if (az < 0) az += PolarAzBins;
                    int el = Mathf.Clamp((int)((Mathf.Asin(Mathf.Clamp(d.y / r, -1f, 1f)) + Mathf.PI * 0.5f) / Mathf.PI * PolarElBins), 0, PolarElBins - 1);
                    int idx = el * PolarAzBins + az;
                    if (bins[idx] == null) bins[idx] = new List<float>(8);
                    bins[idx].Add(r);
                }
            }

            for (int e = 0; e < PolarElBins; e++)
            {
                for (int a = 0; a < PolarAzBins; a++)
                {
                    int idx = e * PolarAzBins + a;
                    var list = bins[idx];
                    if (list == null || list.Count == 0) continue;
                    list.Sort();
                    float ang = (a + 0.5f) / PolarAzBins * (2f * Mathf.PI) - Mathf.PI;
                    float pct = (Mathf.Sin(ang) < -0.25f && e < 22) ? 0.85f : 0.98f;
                    int pick = Mathf.Clamp((int)(list.Count * pct), 0, list.Count - 1);
                    grid[idx] = list[pick];
                }
            }

            var tmp = new float[grid.Length];
            for (int e = 0; e < PolarElBins; e++)
            {
                for (int a = 0; a < PolarAzBins; a++)
                {
                    float best = grid[e * PolarAzBins + a];
                    for (int de = -1; de <= 1; de++)
                    {
                        int ee = Mathf.Clamp(e + de, 0, PolarElBins - 1);
                        for (int da = -1; da <= 1; da++)
                        {
                            int aa = (a + da + PolarAzBins) % PolarAzBins;
                            float v = grid[ee * PolarAzBins + aa];
                            if (v > best) best = v;
                        }
                    }
                    tmp[e * PolarAzBins + a] = best;
                }
            }
            Array.Copy(tmp, grid, grid.Length);
            var upperCap = (float[])grid.Clone();

            for (int it = 0; it < 4; it++)
            {
                for (int e = 0; e < PolarElBins; e++)
                {
                    for (int a = 0; a < PolarAzBins; a++)
                    {
                        float sum = 0f;
                        for (int de = -1; de <= 1; de++)
                        {
                            int ee = Mathf.Clamp(e + de, 0, PolarElBins - 1);
                            for (int da = -1; da <= 1; da++)
                            {
                                int aa = (a + da + PolarAzBins) % PolarAzBins;
                                sum += grid[ee * PolarAzBins + aa];
                            }
                        }
                        tmp[e * PolarAzBins + a] = sum * (1f / 9f);
                    }
                }
                Array.Copy(tmp, grid, grid.Length);
            }

            for (int e = 21; e < PolarElBins; e++)
            {
                int row = e * PolarAzBins;
                for (int a = 0; a < PolarAzBins; a++)
                    if (upperCap[row + a] > grid[row + a]) grid[row + a] = upperCap[row + a];
            }
            return grid;
        }

        private static float SamplePolarShell(float[] shell, Vector3 ptRel, Vector3 centerRel)
        {
            Vector3 d = ptRel - centerRel;
            float r = Mathf.Max(d.magnitude, 1e-5f);
            float azF = ((Mathf.Atan2(d.z, d.x) + Mathf.PI) / (2f * Mathf.PI) * PolarAzBins) % PolarAzBins;
            if (azF < 0f) azF += PolarAzBins;
            float elF = Mathf.Clamp((Mathf.Asin(Mathf.Clamp(d.y / r, -1f, 1f)) + Mathf.PI * 0.5f) / Mathf.PI * PolarElBins - 0.5f, 0f, PolarElBins - 1.001f);

            int a0 = Mathf.FloorToInt(azF) % PolarAzBins;
            int a1 = (a0 + 1) % PolarAzBins;
            float ta = azF - Mathf.Floor(azF);
            int e0 = Mathf.FloorToInt(elF);
            int e1 = Mathf.Min(e0 + 1, PolarElBins - 1);
            float te = elF - e0;

            float v00 = shell[e0 * PolarAzBins + a0];
            float v10 = shell[e0 * PolarAzBins + a1];
            float v01 = shell[e1 * PolarAzBins + a0];
            float v11 = shell[e1 * PolarAzBins + a1];
            return Mathf.Lerp(Mathf.Lerp(v00, v10, ta), Mathf.Lerp(v01, v11, ta), te);
        }

        /// <summary>
        /// Local 2-pass crack-free sleeve subdivision (`~6mm` axial ring resolution strictly in `t in [0.40, 0.71]`)
        /// + centered flush elastic-band tuck (`t in [0.430, 0.674]`, flat bed `[0.460, 0.644]` with crisp `7.3mm` C2
        /// rim gathers and `0.000mm` displacement outside `[0.430, 0.674]`) around Commander's true sleeve centerline
        /// (`shL - 30mm*n1 + 10mm*n2`, max main-sleeve tuck `<= 9.9mm`, zero mountain-peak slope!).
        /// </summary>
        internal static bool BuildSubdividedCinchedSleeveData(
            Mesh mesh,
            int[] slot0Palette,
            int[] slot0MatIds,
            string[] matNames,
            SourceBone[] sourceBones,
            bool applyToMesh,
            out Vector3[] outCinchedPos,
            out int[][] outSubTris,
            out float[] outArmSubtreeWeight,
            out float[] outBagWeight,
            out bool[] outSkinVert)
        {
            outCinchedPos = null;
            outSubTris = null;
            outArmSubtreeWeight = null;
            outBagWeight = null;
            outSkinVert = null;
            if (mesh == null || slot0Palette == null || sourceBones == null) return false;

            Vector3[] initPos = mesh.vertices;
            BoneWeight[] initBws = mesh.boneWeights;
            if (initPos == null || initBws == null || initPos.Length == 0 || initPos.Length != initBws.Length)
                return false;

            int boneCount = sourceBones.Length;
            int shIdx = -1, elIdx = -1;
            var isBagBone = new bool[boneCount];
            for (int i = 0; i < boneCount; i++)
            {
                string bn = sourceBones[i].Name ?? string.Empty;
                if (bn == "Shoulder_L") shIdx = i;
                else if (bn == "Elbow_L") elIdx = i;
                if (bn.StartsWith("Bag_", StringComparison.Ordinal)) isBagBone[i] = true;
            }
            if (shIdx < 0 || elIdx < 0) return false;

            var inArmSubtreeL = new bool[boneCount];
            inArmSubtreeL[shIdx] = true;
            bool added = true;
            while (added)
            {
                added = false;
                for (int i = 0; i < boneCount; i++)
                {
                    int par = sourceBones[i].Parent;
                    if (!inArmSubtreeL[i] && par >= 0 && par < boneCount && inArmSubtreeL[par])
                    {
                        inArmSubtreeL[i] = true;
                        added = true;
                    }
                }
            }

            Vector3 shL = sourceBones[shIdx].Rest.GetColumn(3);
            Vector3 elL = sourceBones[elIdx].Rest.GetColumn(3);
            Vector3 uCmd = elL - shL;
            float lenCmd = Mathf.Max(0.05f, uCmd.magnitude);
            Vector3 axCmd = uCmd / lenCmd;
            Vector3 n1Cmd = Vector3.Cross(axCmd, Vector3.forward).normalized;
            Vector3 n2Cmd = Vector3.Cross(axCmd, n1Cmd);
            Vector3 sleeveOrigin = shL - n1Cmd * 0.030f + n2Cmd * 0.010f;

            int v0Count = initPos.Length;
            int subCount = mesh.subMeshCount;
            var subTris = new int[subCount][];
            var initSkin = new bool[v0Count];
            for (int g = 0; g < subCount; g++)
            {
                subTris[g] = mesh.GetTriangles(g) ?? Array.Empty<int>();
                if (slot0MatIds != null && matNames != null && g < slot0MatIds.Length)
                {
                    int mid = slot0MatIds[g];
                    if ((uint)mid < (uint)matNames.Length)
                    {
                        string mn = matNames[mid] ?? string.Empty;
                        if (mn.IndexOf("skin", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            int[] tr = subTris[g];
                            for (int t = 0; t < tr.Length; t++)
                            {
                                int vi = tr[t];
                                if ((uint)vi < (uint)v0Count) initSkin[vi] = true;
                            }
                        }
                    }
                }
            }

            var posList = new List<Vector3>(v0Count + 1400);
            posList.AddRange(initPos);
            var wArmList = new List<float>(v0Count + 1400);
            var wBagList = new List<float>(v0Count + 1400);
            var skinList = new List<bool>(v0Count + 1400);

            int palLen = slot0Palette.Length;
            for (int v = 0; v < v0Count; v++)
            {
                BoneWeight bw = initBws[v];
                float wa = 0f, wb = 0f;
                int i0 = bw.boneIndex0, i1 = bw.boneIndex1, i2 = bw.boneIndex2, i3 = bw.boneIndex3;
                if ((uint)i0 < (uint)palLen && (uint)slot0Palette[i0] < (uint)boneCount)
                {
                    if (inArmSubtreeL[slot0Palette[i0]]) wa += bw.weight0;
                    if (isBagBone[slot0Palette[i0]]) wb += bw.weight0;
                }
                if ((uint)i1 < (uint)palLen && (uint)slot0Palette[i1] < (uint)boneCount)
                {
                    if (inArmSubtreeL[slot0Palette[i1]]) wa += bw.weight1;
                    if (isBagBone[slot0Palette[i1]]) wb += bw.weight1;
                }
                if ((uint)i2 < (uint)palLen && (uint)slot0Palette[i2] < (uint)boneCount)
                {
                    if (inArmSubtreeL[slot0Palette[i2]]) wa += bw.weight2;
                    if (isBagBone[slot0Palette[i2]]) wb += bw.weight2;
                }
                if ((uint)i3 < (uint)palLen && (uint)slot0Palette[i3] < (uint)boneCount)
                {
                    if (inArmSubtreeL[slot0Palette[i3]]) wa += bw.weight3;
                    if (isBagBone[slot0Palette[i3]]) wb += bw.weight3;
                }
                wArmList.Add(wa);
                wBagList.Add(wb);
                skinList.Add(initSkin[v]);
            }

            List<Vector3> nrmList = null;
            List<Vector4> tanList = null;
            List<Vector2> uvList = null;
            List<Vector2> uv2List = null;
            List<Color> colList = null;
            List<BoneWeight> bwList = null;

            if (applyToMesh)
            {
                var initNrm = mesh.normals;
                if (initNrm != null && initNrm.Length == v0Count) { nrmList = new List<Vector3>(v0Count + 1400); nrmList.AddRange(initNrm); }
                var initTan = mesh.tangents;
                if (initTan != null && initTan.Length == v0Count) { tanList = new List<Vector4>(v0Count + 1400); tanList.AddRange(initTan); }
                var initUv = mesh.uv;
                if (initUv != null && initUv.Length == v0Count) { uvList = new List<Vector2>(v0Count + 1400); uvList.AddRange(initUv); }
                var initUv2 = mesh.uv2;
                if (initUv2 != null && initUv2.Length == v0Count) { uv2List = new List<Vector2>(v0Count + 1400); uv2List.AddRange(initUv2); }
                var initCol = mesh.colors;
                if (initCol != null && initCol.Length == v0Count) { colList = new List<Color>(v0Count + 1400); colList.AddRange(initCol); }
                bwList = new List<BoneWeight>(v0Count + 1400);
                bwList.AddRange(initBws);
            }

            var edgeMid = new Dictionary<long, int>(1024);
            for (int subPass = 0; subPass < 2; subPass++)
            {
                float maxEdgeLen = subPass == 0 ? 0.0140f : 0.0080f;
                float maxEdgeSq = maxEdgeLen * maxEdgeLen;
                edgeMid.Clear();

                bool ShouldSplit(int u, int v)
                {
                    if (skinList[u] || skinList[v]) return false;
                    if (wBagList[u] > 0.05f || wBagList[v] > 0.05f) return false;
                    if (Mathf.Max(wArmList[u], wArmList[v]) < 0.35f) return false;
                    Vector3 pu = posList[u], pv = posList[v];
                    if (pu.x > -0.135f && pv.x > -0.135f) return false;
                    float tu = Vector3.Dot(pu - sleeveOrigin, axCmd) / lenCmd;
                    float tv = Vector3.Dot(pv - sleeveOrigin, axCmd) / lenCmd;
                    if (Mathf.Max(tu, tv) < 0.40f || Mathf.Min(tu, tv) > 0.71f) return false;
                    return (pu - pv).sqrMagnitude > maxEdgeSq;
                }

                int GetMid(int u, int v)
                {
                    long key = u < v ? (((long)u << 32) | (uint)v) : (((long)v << 32) | (uint)u);
                    if (edgeMid.TryGetValue(key, out int midIdx)) return midIdx;
                    midIdx = posList.Count;
                    edgeMid[key] = midIdx;

                    posList.Add((posList[u] + posList[v]) * 0.5f);
                    wArmList.Add((wArmList[u] + wArmList[v]) * 0.5f);
                    wBagList.Add((wBagList[u] + wBagList[v]) * 0.5f);
                    skinList.Add(skinList[u] || skinList[v]);

                    if (applyToMesh)
                    {
                        if (nrmList != null)
                        {
                            Vector3 ns = nrmList[u] + nrmList[v];
                            nrmList.Add(ns.sqrMagnitude > 1e-10f ? ns.normalized : nrmList[u]);
                        }
                        if (tanList != null)
                        {
                            Vector4 tu4 = tanList[u], tv4 = tanList[v];
                            Vector3 ts = new Vector3(tu4.x + tv4.x, tu4.y + tv4.y, tu4.z + tv4.z);
                            if (ts.sqrMagnitude > 1e-10f) ts.Normalize();
                            else ts = new Vector3(tu4.x, tu4.y, tu4.z);
                            tanList.Add(new Vector4(ts.x, ts.y, ts.z, tu4.w));
                        }
                        if (uvList != null) uvList.Add((uvList[u] + uvList[v]) * 0.5f);
                        if (uv2List != null) uv2List.Add((uv2List[u] + uv2List[v]) * 0.5f);
                        if (colList != null) colList.Add((colList[u] + colList[v]) * 0.5f);
                        if (bwList != null) bwList.Add(InterpolateBoneWeightMidpoint(bwList[u], bwList[v]));
                    }
                    return midIdx;
                }

                for (int g = 0; g < subCount; g++)
                {
                    int[] tris = subTris[g];
                    if (tris == null || tris.Length < 3) continue;
                    var outT = new List<int>(tris.Length + 512);
                    bool anySplitInGroup = false;
                    for (int t = 0; t + 2 < tris.Length; t += 3)
                    {
                        int a = tris[t], b = tris[t + 1], c = tris[t + 2];
                        bool sab = ShouldSplit(a, b);
                        bool sbc = ShouldSplit(b, c);
                        bool sca = ShouldSplit(c, a);
                        int cnt = (sab ? 1 : 0) + (sbc ? 1 : 0) + (sca ? 1 : 0);
                        if (cnt == 0)
                        {
                            outT.Add(a); outT.Add(b); outT.Add(c);
                        }
                        else
                        {
                            anySplitInGroup = true;
                            if (cnt == 1)
                            {
                                if (sab)
                                {
                                    int mab = GetMid(a, b);
                                    outT.Add(a); outT.Add(mab); outT.Add(c);
                                    outT.Add(mab); outT.Add(b); outT.Add(c);
                                }
                                else if (sbc)
                                {
                                    int mbc = GetMid(b, c);
                                    outT.Add(a); outT.Add(b); outT.Add(mbc);
                                    outT.Add(a); outT.Add(mbc); outT.Add(c);
                                }
                                else
                                {
                                    int mca = GetMid(c, a);
                                    outT.Add(a); outT.Add(b); outT.Add(mca);
                                    outT.Add(mca); outT.Add(b); outT.Add(c);
                                }
                            }
                            else if (cnt == 2)
                            {
                                if (!sca)
                                {
                                    int mab = GetMid(a, b), mbc = GetMid(b, c);
                                    outT.Add(a); outT.Add(mab); outT.Add(c);
                                    outT.Add(mab); outT.Add(mbc); outT.Add(c);
                                    outT.Add(mab); outT.Add(b); outT.Add(mbc);
                                }
                                else if (!sab)
                                {
                                    int mbc = GetMid(b, c), mca = GetMid(c, a);
                                    outT.Add(b); outT.Add(mbc); outT.Add(a);
                                    outT.Add(mbc); outT.Add(mca); outT.Add(a);
                                    outT.Add(mbc); outT.Add(c); outT.Add(mca);
                                }
                                else
                                {
                                    int mca = GetMid(c, a), mab = GetMid(a, b);
                                    outT.Add(c); outT.Add(mca); outT.Add(b);
                                    outT.Add(mca); outT.Add(mab); outT.Add(b);
                                    outT.Add(mca); outT.Add(a); outT.Add(mab);
                                }
                            }
                            else
                            {
                                int mab = GetMid(a, b), mbc = GetMid(b, c), mca = GetMid(c, a);
                                outT.Add(a); outT.Add(mab); outT.Add(mca);
                                outT.Add(mab); outT.Add(b); outT.Add(mbc);
                                outT.Add(mca); outT.Add(mbc); outT.Add(c);
                                outT.Add(mab); outT.Add(mbc); outT.Add(mca);
                            }
                        }
                    }
                    if (anySplitInGroup) subTris[g] = outT.ToArray();
                }
            }

            int vCount = posList.Count;
            Vector3[] preCinchPos = posList.ToArray();
            var cinched = (Vector3[])preCinchPos.Clone();
            var mod = new bool[vCount];
            float[] wArmArr = wArmList.ToArray();
            float[] wBagArr = wBagList.ToArray();
            bool[] skinArr = skinList.ToArray();

            for (int v = 0; v < vCount; v++)
            {
                if (wBagArr[v] > 0.05f || skinArr[v]) continue;
                float wa = wArmArr[v];
                if (wa < 0.30f || preCinchPos[v].x > -0.140f) continue;

                Vector3 rel = preCinchPos[v] - sleeveOrigin;
                float t = Vector3.Dot(rel, axCmd) / lenCmd;
                // Strictly localized [0.430, 0.674] footprint: flat bed [0.460, 0.644] + crisp 7.3mm C2 rim gathers!
                if (t <= 0.430f || t >= 0.674f) continue;

                float c1 = Vector3.Dot(rel, n1Cmd);
                float c2 = Vector3.Dot(rel, n2Cmd);
                float r = Mathf.Sqrt(c1 * c1 + c2 * c2);
                if (r < 1e-4f || r > 0.112f) continue;

                float rBed = Mathf.Min(0.0765f, Mathf.Max(0.0710f, r * 0.885f));
                float wT = t < 0.460f
                    ? Quintic01(0.430f, 0.460f, t)
                    : (t <= 0.644f ? 1f : (1f - Quintic01(0.644f, 0.674f, t)));
                float wBone = Smooth01(0.30f, 0.58f, wa);
                float w = wT * wBone;

                if (r > rBed && w > 0.001f)
                {
                    float rTarget = r + (rBed - r) * w;
                    Vector3 radial = n1Cmd * c1 + n2Cmd * c2;
                    cinched[v] = sleeveOrigin + axCmd * (t * lenCmd) + radial * (rTarget / r);
                    mod[v] = true;
                }
            }

            // Weld 0.2mm UV-seam duplicate vertices across the sleeve so material/UV borders stay 100% watertight
            var seamMap = new Dictionary<long, List<int>>(512);
            for (int v = 0; v < vCount; v++)
            {
                if (wBagArr[v] > 0.05f || preCinchPos[v].x > -0.13f) continue;
                Vector3 p = preCinchPos[v];
                long qx = (long)Mathf.RoundToInt(p.x * 5000f) & 0xFFFFFL;
                long qy = (long)Mathf.RoundToInt(p.y * 5000f) & 0xFFFFFL;
                long qz = (long)Mathf.RoundToInt(p.z * 5000f) & 0xFFFFFL;
                long qKey = (qx << 40) | (qy << 20) | qz;
                if (!seamMap.TryGetValue(qKey, out var grp))
                {
                    grp = new List<int>(2);
                    seamMap[qKey] = grp;
                }
                grp.Add(v);
            }
            foreach (var kv in seamMap)
            {
                var grp = kv.Value;
                if (grp.Count <= 1) continue;
                bool anyMod = false;
                Vector3 sum = Vector3.zero;
                for (int k = 0; k < grp.Count; k++)
                {
                    if (mod[grp[k]]) anyMod = true;
                    sum += cinched[grp[k]];
                }
                if (!anyMod) continue;
                Vector3 avg = sum / grp.Count;
                for (int k = 0; k < grp.Count; k++)
                {
                    cinched[grp[k]] = avg;
                    mod[grp[k]] = true;
                }
            }

            if (applyToMesh)
            {
                if (vCount > 65535) mesh.indexFormat = IndexFormat.UInt32;
                mesh.vertices = cinched;
                if (uvList != null) mesh.uv = uvList.ToArray();
                if (uv2List != null) mesh.uv2 = uv2List.ToArray();
                if (colList != null) mesh.colors = colList.ToArray();
                if (bwList != null) mesh.boneWeights = bwList.ToArray();

                for (int g = 0; g < subCount; g++)
                    mesh.SetTriangles(subTris[g], g, false);

                if (nrmList != null)
                {
                    Vector3[] origNrm = nrmList.ToArray();
                    Vector3[] outNrm = (Vector3[])origNrm.Clone();
                    var accumNrm = new Vector3[vCount];
                    for (int g = 0; g < subCount; g++)
                    {
                        int[] tris = subTris[g];
                        for (int t = 0; t + 2 < tris.Length; t += 3)
                        {
                            int i0 = tris[t], i1 = tris[t + 1], i2 = tris[t + 2];
                            if (!mod[i0] && !mod[i1] && !mod[i2]) continue;
                            Vector3 fn = Vector3.Cross(cinched[i1] - cinched[i0], cinched[i2] - cinched[i0]);
                            if (mod[i0]) accumNrm[i0] += fn;
                            if (mod[i1]) accumNrm[i1] += fn;
                            if (mod[i2]) accumNrm[i2] += fn;
                        }
                    }

                    foreach (var kv in seamMap)
                    {
                        var grp = kv.Value;
                        bool anyGrpMod = false;
                        Vector3 sum = Vector3.zero;
                        for (int k = 0; k < grp.Count; k++)
                        {
                            int vi = grp[k];
                            if (mod[vi]) { anyGrpMod = true; sum += accumNrm[vi]; }
                        }
                        if (anyGrpMod && sum.sqrMagnitude > 1e-12f)
                        {
                            Vector3 unit = sum.normalized;
                            for (int k = 0; k < grp.Count; k++)
                            {
                                int vi = grp[k];
                                float disp = (cinched[vi] - preCinchPos[vi]).magnitude;
                                float wNrm = Mathf.Clamp01(disp / 0.0030f);
                                outNrm[vi] = Vector3.Slerp(origNrm[vi], unit, wNrm).normalized;
                            }
                        }
                    }
                    mesh.normals = outNrm;

                    if (tanList != null)
                    {
                        Vector4[] outTan = tanList.ToArray();
                        for (int v = 0; v < vCount; v++)
                        {
                            if (!mod[v]) continue;
                            Vector4 t4 = outTan[v];
                            Vector3 tv = new Vector3(t4.x, t4.y, t4.z);
                            Vector3 nv = outNrm[v];
                            Vector3 ortho = tv - nv * Vector3.Dot(tv, nv);
                            if (ortho.sqrMagnitude > 1e-8f)
                            {
                                ortho.Normalize();
                                outTan[v] = new Vector4(ortho.x, ortho.y, ortho.z, t4.w);
                            }
                        }
                        mesh.tangents = outTan;
                    }
                }
            }

            outCinchedPos = cinched;
            outSubTris = subTris;
            outArmSubtreeWeight = wArmArr;
            outBagWeight = wBagArr;
            outSkinVert = skinArr;
            return true;
        }

        private static BoneWeight InterpolateBoneWeightMidpoint(BoneWeight a, BoneWeight b)
        {
            int[] idxs = new int[8];
            float[] wgts = new float[8];
            int cnt = 0;

            void Add(int bi, float w)
            {
                if (w <= 1e-5f) return;
                for (int k = 0; k < cnt; k++)
                {
                    if (idxs[k] == bi) { wgts[k] += w; return; }
                }
                idxs[cnt] = bi;
                wgts[cnt] = w;
                cnt++;
            }

            Add(a.boneIndex0, a.weight0 * 0.5f);
            Add(a.boneIndex1, a.weight1 * 0.5f);
            Add(a.boneIndex2, a.weight2 * 0.5f);
            Add(a.boneIndex3, a.weight3 * 0.5f);
            Add(b.boneIndex0, b.weight0 * 0.5f);
            Add(b.boneIndex1, b.weight1 * 0.5f);
            Add(b.boneIndex2, b.weight2 * 0.5f);
            Add(b.boneIndex3, b.weight3 * 0.5f);

            for (int i = 0; i < cnt - 1; i++)
            {
                for (int j = i + 1; j < cnt; j++)
                {
                    if (wgts[j] > wgts[i])
                    {
                        float tw = wgts[i]; wgts[i] = wgts[j]; wgts[j] = tw;
                        int ti = idxs[i]; idxs[i] = idxs[j]; idxs[j] = ti;
                    }
                }
            }

            int take = Mathf.Min(cnt, 4);
            float sum = 0f;
            for (int i = 0; i < take; i++) sum += wgts[i];
            if (sum <= 1e-6f) return a;
            float inv = 1f / sum;
            return new BoneWeight
            {
                boneIndex0 = take > 0 ? idxs[0] : 0, weight0 = take > 0 ? wgts[0] * inv : 0f,
                boneIndex1 = take > 1 ? idxs[1] : 0, weight1 = take > 1 ? wgts[1] * inv : 0f,
                boneIndex2 = take > 2 ? idxs[2] : 0, weight2 = take > 2 ? wgts[2] * inv : 0f,
                boneIndex3 = take > 3 ? idxs[3] : 0, weight3 = take > 3 ? wgts[3] * inv : 0f
            };
        }

        private void BuildLeftSleeveBandGrid(
            Mesh slot0Mesh,
            int[] slot0Palette,
            int[] slot0MatIds,
            string[] matNames,
            SourceBone[] sourceBones)
        {
            for (int i = 0; i < leftSleeveBandGrid.Length; i++) leftSleeveBandGrid[i] = 0.071f;
            if (!BuildSubdividedCinchedSleeveData(
                slot0Mesh, slot0Palette, slot0MatIds, matNames, sourceBones, false,
                out Vector3[] cinchedPos, out int[][] subTris, out float[] wArmL, out float[] wBag, out bool[] skinV))
            {
                return;
            }

            Vector3 uCmd = cmdLeftElbowPos - cmdLeftShoulderPos;
            float lenCmd = Mathf.Max(0.05f, uCmd.magnitude);
            Vector3 axCmd = uCmd / lenCmd;
            Vector3 n1Cmd = Vector3.Cross(axCmd, Vector3.forward).normalized;
            Vector3 n2Cmd = Vector3.Cross(axCmd, n1Cmd);
            Vector3 sleeveOrigin = cmdLeftShoulderPos - n1Cmd * 0.030f + n2Cmd * 0.010f;

            for (int s = 0; s < subTris.Length; s++)
            {
                int[] tris = subTris[s];
                if (tris == null) continue;
                for (int t = 0; t + 2 < tris.Length; t += 3)
                {
                    int a = tris[t], b = tris[t + 1], c = tris[t + 2];
                    if (skinV[a] || skinV[b] || skinV[c]) continue;
                    if (wBag[a] > 0.05f || wBag[b] > 0.05f || wBag[c] > 0.05f) continue;
                    if (wArmL[a] < 0.55f || wArmL[b] < 0.55f || wArmL[c] < 0.55f) continue;

                    Vector3 pa = cinchedPos[a], pb = cinchedPos[b], pc = cinchedPos[c];
                    for (int ui = 0; ui <= 3; ui++)
                    {
                        float us = ui * (1f / 3f);
                        for (int vi = 0; ui + vi <= 3; vi++)
                        {
                            float vs = vi * (1f / 3f);
                            Vector3 pt = pa * us + pb * vs + pc * (1f - us - vs);
                            Vector3 rel = pt - sleeveOrigin;
                            float tVal = Vector3.Dot(rel, axCmd) / lenCmd;
                            if (tVal < SleeveBandT0 || tVal > SleeveBandT1) continue;
                            float c1 = Vector3.Dot(rel, n1Cmd);
                            float c2 = Vector3.Dot(rel, n2Cmd);
                            float r = Mathf.Sqrt(c1 * c1 + c2 * c2);
                            if (r > 0.095f) continue;

                            int ti = Mathf.Clamp((int)((tVal - SleeveBandT0) / (SleeveBandT1 - SleeveBandT0) * SleeveBandNt), 0, SleeveBandNt - 1);
                            int ai = ((int)((Mathf.Atan2(c2, c1) + Mathf.PI) / (2f * Mathf.PI) * SleeveBandNa)) % SleeveBandNa;
                            if (ai < 0) ai += SleeveBandNa;
                            int idx = ti * SleeveBandNa + ai;
                            if (r > leftSleeveBandGrid[idx]) leftSleeveBandGrid[idx] = r;
                        }
                    }
                }
            }

            var rawCap = (float[])leftSleeveBandGrid.Clone();
            var dilated = (float[])leftSleeveBandGrid.Clone();
            for (int ti = 0; ti < SleeveBandNt; ti++)
            {
                for (int ai = 0; ai < SleeveBandNa; ai++)
                {
                    float best = leftSleeveBandGrid[ti * SleeveBandNa + ai];
                    for (int dt = -1; dt <= 1; dt++)
                    {
                        int tt = Mathf.Clamp(ti + dt, 0, SleeveBandNt - 1);
                        for (int da = -1; da <= 1; da++)
                        {
                            int aa = (ai + da + SleeveBandNa) % SleeveBandNa;
                            float v = leftSleeveBandGrid[tt * SleeveBandNa + aa];
                            if (v > best) best = v;
                        }
                    }
                    dilated[ti * SleeveBandNa + ai] = best;
                }
            }
            // Gentle 2-pass azimuthal smoothing while strictly staying >= rawCap so arm-pouch corners wrap cleanly
            var sm = new float[dilated.Length];
            for (int it = 0; it < 2; it++)
            {
                for (int ti = 0; ti < SleeveBandNt; ti++)
                {
                    int row = ti * SleeveBandNa;
                    for (int ai = 0; ai < SleeveBandNa; ai++)
                    {
                        float avg = 0.25f * dilated[row + (ai + SleeveBandNa - 1) % SleeveBandNa] +
                                    0.50f * dilated[row + ai] +
                                    0.25f * dilated[row + (ai + 1) % SleeveBandNa];
                        sm[row + ai] = Mathf.Max(avg, rawCap[row + ai]);
                    }
                }
                Array.Copy(sm, dilated, dilated.Length);
            }
            Array.Copy(dilated, leftSleeveBandGrid, leftSleeveBandGrid.Length);
        }

        private float SampleSleeveBandGrid(float tVal, float ang)
        {
            float tf = Mathf.Clamp((tVal - SleeveBandT0) / (SleeveBandT1 - SleeveBandT0) * SleeveBandNt - 0.5f, 0f, SleeveBandNt - 1.001f);
            float af = ((ang + Mathf.PI) / (2f * Mathf.PI) * SleeveBandNa) % SleeveBandNa;
            if (af < 0f) af += SleeveBandNa;

            int t0 = Mathf.FloorToInt(tf);
            int t1 = Mathf.Min(t0 + 1, SleeveBandNt - 1);
            float tt = tf - t0;
            int a0 = Mathf.FloorToInt(af) % SleeveBandNa;
            int a1 = (a0 + 1) % SleeveBandNa;
            float ta = af - Mathf.Floor(af);

            float r0 = Mathf.Lerp(leftSleeveBandGrid[t0 * SleeveBandNa + a0], leftSleeveBandGrid[t0 * SleeveBandNa + a1], ta);
            float r1 = Mathf.Lerp(leftSleeveBandGrid[t1 * SleeveBandNa + a0], leftSleeveBandGrid[t1 * SleeveBandNa + a1], ta);
            return Mathf.Lerp(r0, r1, tt);
        }

        // =====================================================================================
        // 1. RIGID HEADGEAR MESH DEFORMATION (Helmets w/ Chinstrap, Headsets, Rigid Masks)
        // =====================================================================================
        internal Mesh ResolveOrAdaptRigidHeadMesh(
            Mesh srcMesh,
            Matrix4x4 mfToModelRoot,
            Vector3 savedUprightOff,
            RigidGearWarpMode mode)
        {
            if (srcMesh == null || mode == RigidGearWarpMode.None) return srcMesh;

            int qMatHash = Mathf.RoundToInt(mfToModelRoot.m00 * 20f) ^
                           (Mathf.RoundToInt(mfToModelRoot.m12 * 20f) << 4) ^
                           (Mathf.RoundToInt(mfToModelRoot.m13 * 500f) << 8) ^
                           (Mathf.RoundToInt(savedUprightOff.y * 500f) << 16);
            long cacheKey = (((long)srcMesh.GetInstanceID() & 0xFFFFFFFFL) << 16) ^ ((long)mode << 8) ^ (qMatHash & 0xFFFFL);
            if (adaptedMeshCache.TryGetValue(cacheKey, out var cached) && cached != null)
                return cached;

            if (!TryReadMeshPositions(srcMesh, out var rawVerts))
                return srcMesh;

            Matrix4x4 modelRootToMf = mfToModelRoot.inverse;
            Vector3 helmScale = OriginalRig.CommanderHeadGearScale;
            Vector3 helmOff = OriginalRig.CommanderHeadGearOffsetVal;
            var newVerts = new Vector3[rawVerts.Length];
            bool anyChanged = false;

            for (int i = 0; i < rawVerts.Length; i++)
            {
                Vector3 pB = mfToModelRoot.MultiplyPoint3x4(rawVerts[i]) + savedUprightOff;
                Vector3 pModelTarget;

                if (mode == RigidGearWarpMode.HelmetChinstrap)
                {
                    if (pB.y >= 0.030f)
                    {
                        newVerts[i] = rawVerts[i];
                        continue;
                    }
                    Vector3 pCmdRel = WarpHelmetChinstrapPoint(pB, helmScale, helmOff);
                    // Invert rigid helmet cage `(helmOff + scaledExtra) + helmScale * v_root` so upper dome stays 100% rigid!
                    Vector3 scaledExtra = Vector3.Scale(savedUprightOff, helmScale);
                    Vector3 vRoot = new Vector3(
                        (pCmdRel.x - helmOff.x - scaledExtra.x) / helmScale.x,
                        (pCmdRel.y - helmOff.y - scaledExtra.y) / helmScale.y,
                        (pCmdRel.z - helmOff.z - scaledExtra.z) / helmScale.z);
                    pModelTarget = vRoot;
                    anyChanged = true;
                }
                else if (mode == RigidGearWarpMode.StandaloneHeadset)
                {
                    pModelTarget = WarpHeadsetPoint(pB);
                    anyChanged = true;
                }
                else
                {
                    float[] activeShell = (mode == RigidGearWarpMode.RigidMaskFullForehead || mode == RigidGearWarpMode.RigidMaskUnderHelmet)
                        ? tier1HairShell
                        : fullHairShell;
                    bool openCrown = mode == RigidGearWarpMode.RigidMaskOpenForehead;
                    pModelTarget = WarpRigidMaskPoint(pB, activeShell, openCrown);
                    anyChanged = true;
                }

                newVerts[i] = modelRootToMf.MultiplyPoint3x4(pModelTarget);
            }

            if (!anyChanged)
            {
                adaptedMeshCache[cacheKey] = srcMesh;
                return srcMesh;
            }

            Mesh cloned = CloneMeshWithReplacedPositions(srcMesh, newVerts, null);
            if (cloned == null) return srcMesh;
            adaptedMeshCache[cacheKey] = cloned;
            return cloned;
        }

        private static Vector3 WarpHelmetChinstrapPoint(Vector3 pB, Vector3 helmScale, Vector3 helmOff)
        {
            Vector3 pRigid = helmOff + Vector3.Scale(pB, helmScale);

            float yLow = InterpPiecewise(pB.y, HelmetKnotsB, HelmetKnotsC);
            float fzOff = InterpPiecewise(pB.y, HelmetKnotsB, HelmetFzOff);
            float frontW = Smooth01(-0.010f, +0.065f, pB.z);
            float zLow = pB.z * 0.84f + Mathf.Lerp(helmOff.z, fzOff, frontW);
            float jawNarrow = 1f - 0.22f * (1f - Smooth01(-0.065f, +0.025f, pB.y));
            float xLow = helmOff.x + pB.x * (helmScale.x * jawNarrow);

            float wChin = 1f - Smooth01(-0.012f, +0.030f, pB.y);
            return Vector3.Lerp(pRigid, new Vector3(xLow, yLow, zLow), wChin);
        }

        private Vector3 WarpHeadsetPoint(Vector3 pB)
        {
            Vector3 basePt = new Vector3(
                0.0005f + pB.x * 0.88f,
                -0.0020f + pB.y * 0.95f,
                -0.0100f + pB.z * 0.88f);

            float inEarcup = Smooth01(0.065f, 0.082f, Mathf.Abs(pB.x)) *
                             (1f - Smooth01(0.062f, 0.088f, pB.y)) *
                             (1f - Smooth01(0.036f, 0.058f, Mathf.Abs(pB.z)));
            float aboveNape = Smooth01(0.010f, 0.038f, pB.y);
            float wStrap = (1f - inEarcup) * aboveNape;
            if (wStrap <= 0.0001f) return basePt;

            Vector3 d = basePt - cranialCenterRel;
            float r = Mathf.Max(d.magnitude, 1e-5f);
            float rHair = SamplePolarShell(fullHairShell, basePt, cranialCenterRel);
            float wantR = Mathf.Max(r, rHair + 0.0028f);
            return cranialCenterRel + d * ((r + wStrap * (wantR - r)) / r);
        }

        private static Vector3 WarpBalaclavaPoint(Vector3 pB)
        {
            SampleBalaCurve(pB.y, out float yFace, out float yBack, out float zRefB, out float zRefC, out float xScaleFace);
            float frontW = Smooth01(-0.015f, +0.045f, pB.z);
            float yC = Mathf.Lerp(yBack, yFace, frontW);

            float zFront = zRefC + (pB.z - zRefB) * 0.86f + 0.0022f;
            float zBack = -0.011f + pB.z * 0.86f;
            float zC = Mathf.Lerp(zBack, zFront, frontW);

            float xScaleBack = 0.85f + 0.11f * Smooth01(0.02f, 0.09f, pB.y);
            float xC = pB.x * Mathf.Lerp(xScaleBack, xScaleFace, frontW);
            return new Vector3(xC, yC, zC);
        }

        private Vector3 WarpRigidMaskPoint(Vector3 pB, float[] activeHairShell, bool openCrown)
        {
            Vector3 pBase = WarpBalaclavaPoint(pB);
            float frontPlate = Smooth01(+0.025f, +0.080f, pB.z);
            pBase.z += 0.0018f * frontPlate;

            float wRearStrap = (1f - Smooth01(+0.005f, +0.042f, pB.z)) * Smooth01(0.012f, 0.038f, pB.y);
            float wCrownStrap = openCrown ? Smooth01(0.092f, 0.118f, pB.y) : 0f;
            float wStrap = Mathf.Max(wRearStrap, wCrownStrap);
            if (wStrap <= 0.0001f) return pBase;

            Vector3 d = pBase - cranialCenterRel;
            float r = Mathf.Max(d.magnitude, 1e-5f);
            float rSurf = SamplePolarShell(activeHairShell, pBase, cranialCenterRel);
            float wantR = Mathf.Max(r, rSurf + 0.0022f);
            return cranialCenterRel + d * ((r + wStrap * (wantR - r)) / r);
        }

        // =====================================================================================
        // 2. SKINNED GEAR DEFORMATION + PROXY BONE REBINDING (Balaclava, ArmBand, Backpack, Rig, Armor)
        // =====================================================================================
        internal bool TryAdaptSkinnedGear(
            SkinnedMeshRenderer smr,
            Mesh origMesh,
            Transform[] origBones,
            OriginalRig gearRig,
            SkinnedGearWarpMode mode,
            out Mesh adaptedMesh,
            out Transform[] reboundBones,
            out Transform reboundRootBone)
        {
            adaptedMesh = null;
            reboundBones = null;
            reboundRootBone = null;
            if (smr == null || origMesh == null || origBones == null || origBones.Length == 0 || gearRig == null)
                return false;

            var origBps = origMesh.bindposes;
            if (origBps == null || origBps.Length != origBones.Length)
                return false;

            int bCount = origBones.Length;
            var mappedCmdBoneNames = new string[bCount];
            reboundBones = new Transform[bCount];
            var skinToEftWorld = new Matrix4x4[bCount];
            var hasSkinMat = new bool[bCount];
            var isLeftUpperArm = new bool[bCount];
            var isRightUpperArm = new bool[bCount];

            Matrix4x4 primaryM0 = Matrix4x4.identity;
            bool foundM0 = false;
            int armBandM0Priority = -1;
            string fallbackCmdBone = mode == SkinnedGearWarpMode.HeadHoodOrBalaclava
                ? "Head_M"
                : (mode == SkinnedGearWarpMode.ArmBand ? "Shoulder_L" : "Chest_M");

            for (int b = 0; b < bCount; b++)
            {
                Transform cur = origBones[b];
                string resolvedCmdName = null;
                if (mode == SkinnedGearWarpMode.ArmBand)
                {
                    // Bind 100% of ArmBand bones rigidly to Shoulder_L so elbow bends never shear the upper-arm band!
                    if (gearRig.TryGetProxyBoneByName("Shoulder_L", out Transform shTr) && shTr != null)
                    {
                        resolvedCmdName = "Shoulder_L";
                        reboundBones[b] = shTr;
                    }
                }
                else
                {
                    while (cur != null)
                    {
                        string cn = cur.name ?? string.Empty;
                        if (cn == "Base HumanLUpperarm" || cn.StartsWith("Base HumanLForearm", StringComparison.Ordinal))
                            isLeftUpperArm[b] = true;
                        else if (cn == "Base HumanRUpperarm" || cn.StartsWith("Base HumanRForearm", StringComparison.Ordinal))
                            isRightUpperArm[b] = true;

                        if (EftToCommanderBoneName.TryGetValue(cn, out string mapped))
                        {
                            // Keep upper-arm armor pauldrons unified on Shoulder_L/R rather than splitting onto Elbow_L/R
                            if (mode == SkinnedGearWarpMode.TorsoGear)
                            {
                                if (mapped == "Elbow_L" || mapped == "Wrist_L") mapped = "Shoulder_L";
                                else if (mapped == "Elbow_R" || mapped == "Wrist_R") mapped = "Shoulder_R";
                            }
                            if (gearRig.TryGetProxyBoneByName(mapped, out Transform pTr) && pTr != null)
                            {
                                resolvedCmdName = mapped;
                                reboundBones[b] = pTr;
                                break;
                            }
                        }
                        cur = cur.parent;
                    }
                }

                if (resolvedCmdName == null)
                {
                    resolvedCmdName = fallbackCmdBone;
                    gearRig.TryGetProxyBoneByName(resolvedCmdName, out reboundBones[b]);
                }
                if (reboundBones[b] == null)
                    return false;

                mappedCmdBoneNames[b] = resolvedCmdName;
                if (reboundRootBone == null && resolvedCmdName == fallbackCmdBone)
                    reboundRootBone = reboundBones[b];

                string rawBoneName = origBones[b] != null ? (origBones[b].name ?? string.Empty) : string.Empty;
                if (EftBoneRestWorld.TryGetValue(rawBoneName, out Matrix4x4 eftRest))
                {
                    Matrix4x4 m0 = eftRest * origBps[b];
                    skinToEftWorld[b] = m0;
                    hasSkinMat[b] = true;
                    if (mode == SkinnedGearWarpMode.ArmBand)
                    {
                        // Prefer twist-free torso/collarbone/upperarm bindpose over LForearm1 FBX twist!
                        int prio = rawBoneName == "Base HumanSpine3" ? 4
                            : ((rawBoneName == "Base HumanLCollarbone" || rawBoneName == "LCollarbone_anim") ? 3
                            : (rawBoneName == "Base HumanLUpperarm" ? 2 : 1));
                        if (prio > armBandM0Priority)
                        {
                            armBandM0Priority = prio;
                            primaryM0 = m0;
                            foundM0 = true;
                        }
                    }
                    else if (!foundM0)
                    {
                        primaryM0 = m0;
                        foundM0 = true;
                    }
                }
            }

            if (!foundM0)
            {
                // Standard 3ds Max Z-up -> EFT Unity Y-up fallback `(x, z - 0.0268, -y)`
                primaryM0 = Matrix4x4.identity;
                primaryM0.m11 = 0f; primaryM0.m12 = 1f; primaryM0.m13 = -0.0268f;
                primaryM0.m21 = -1f; primaryM0.m22 = 0f;
            }
            if (reboundRootBone == null) reboundRootBone = reboundBones[0];

            long meshKey = (((long)origMesh.GetInstanceID() & 0xFFFFFFFFL) << 8) ^ (long)mode;
            if (adaptedMeshCache.TryGetValue(meshKey, out adaptedMesh) && adaptedMesh != null)
                return true;

            if (!TryReadMeshPositions(origMesh, out var rawVerts))
                return false;

            TryReadBoneWeights4(origMesh, rawVerts.Length, out var bi4, out var bw4);

            int vCount = rawVerts.Length;
            var eftPts = new Vector3[vCount];
            if (mode == SkinnedGearWarpMode.ArmBand)
            {
                // Rigidly evaluate all armband vertices through twist-free primaryM0 (Spine3 / LCollarbone / LUpperarm)
                // so LForearm1 FBX bindpose twist never shears lower armband vertices across all 55 EFT shirt variants!
                Vector3 sampleMean = Vector3.zero;
                int sCnt = 0;
                int step = Mathf.Max(1, vCount / 16);
                for (int i = 0; i < vCount; i += step)
                {
                    sampleMean += primaryM0.MultiplyPoint3x4(rawVerts[i]);
                    sCnt++;
                }
                if (sCnt > 0) sampleMean /= sCnt;
                if (sampleMean.x > -0.10f || sampleMean.x < -0.45f || sampleMean.y < 1.22f || sampleMean.y > 1.58f)
                {
                    // Fallback check: pick whichever bone's M0 lands cleanly on EFT's left upper arm
                    for (int b = 0; b < bCount; b++)
                    {
                        if (!hasSkinMat[b]) continue;
                        Vector3 tp = skinToEftWorld[b].MultiplyPoint3x4(rawVerts[0]);
                        if (tp.x >= -0.42f && tp.x <= -0.14f && tp.y >= 1.25f && tp.y <= 1.56f)
                        {
                            primaryM0 = skinToEftWorld[b];
                            break;
                        }
                    }
                }
                for (int v = 0; v < vCount; v++)
                    eftPts[v] = primaryM0.MultiplyPoint3x4(rawVerts[v]);
            }
            else
            {
                for (int v = 0; v < vCount; v++)
                {
                    if (bi4 != null && bw4 != null)
                    {
                        Vector3 acc = Vector3.zero;
                        float wSum = 0f;
                        int baseIdx = v * 4;
                        for (int k = 0; k < 4; k++)
                        {
                            float w = bw4[baseIdx + k];
                            int bi = bi4[baseIdx + k];
                            if (w > 0.0001f && (uint)bi < (uint)bCount)
                            {
                                Matrix4x4 m = hasSkinMat[bi] ? skinToEftWorld[bi] : primaryM0;
                                acc += m.MultiplyPoint3x4(rawVerts[v]) * w;
                                wSum += w;
                            }
                        }
                        eftPts[v] = wSum > 0.001f ? (acc / wSum) : primaryM0.MultiplyPoint3x4(rawVerts[v]);
                    }
                    else
                    {
                        eftPts[v] = primaryM0.MultiplyPoint3x4(rawVerts[v]);
                    }
                }
            }

            var cmdPts = new Vector3[vCount];
            if (mode == SkinnedGearWarpMode.HeadHoodOrBalaclava)
            {
                for (int v = 0; v < vCount; v++)
                    cmdPts[v] = cmdHeadRestPos + WarpBalaclavaPoint(eftPts[v] - EftHeadRestPos);
            }
            else if (mode == SkinnedGearWarpMode.ArmBand)
            {
                WarpArmBandPoints(eftPts, cmdPts);
            }
            else
            {
                Vector3 axCmdL = (cmdLeftElbowPos - cmdLeftShoulderPos).normalized;
                Vector3 axCmdR = (cmdRightElbowPos - cmdRightShoulderPos).normalized;
                for (int v = 0; v < vCount; v++)
                {
                    float wArmL = 0f, wArmR = 0f;
                    if (bi4 != null && bw4 != null)
                    {
                        int o = v * 4;
                        for (int k = 0; k < 4; k++)
                        {
                            int bi = bi4[o + k];
                            if ((uint)bi < (uint)bCount)
                            {
                                if (isLeftUpperArm[bi]) wArmL += bw4[o + k];
                                else if (isRightUpperArm[bi]) wArmR += bw4[o + k];
                            }
                        }
                    }
                    float wTorso = Mathf.Clamp01(1f - (wArmL + wArmR));
                    Vector3 torsoPt = WarpTorsoGearPoint(eftPts[v]);
                    Vector3 armPtL = wArmL > 0.0001f
                        ? MapUpperArmPoint(eftPts[v], EftLeftUpperArmPos, cmdLeftShoulderPos, armRotL, axCmdL)
                        : Vector3.zero;
                    Vector3 armPtR = wArmR > 0.0001f
                        ? MapUpperArmPoint(eftPts[v], EftRightUpperArmPos, cmdRightShoulderPos, armRotR, axCmdR)
                        : Vector3.zero;
                    cmdPts[v] = torsoPt * wTorso + armPtL * wArmL + armPtR * wArmR;
                }
            }

            // Transform cmdPts back via `basisM0^-1` and set `bindposes[b] = cmdBind[b] * basisM0` so 100% of compressed
            // Normal & Tangent streams retain exact PBR shading orientation without modifying normal/tangent bytes!
            Matrix4x4 basisM0 = mode == SkinnedGearWarpMode.ArmBand
                ? (Matrix4x4.Rotate(armRotL) * primaryM0)
                : primaryM0;
            Matrix4x4 invM0 = basisM0.inverse;
            var newMeshVerts = new Vector3[vCount];
            for (int v = 0; v < vCount; v++)
                newMeshVerts[v] = invM0.MultiplyPoint3x4(cmdPts[v]);

            var newBindposes = new Matrix4x4[bCount];
            for (int b = 0; b < bCount; b++)
            {
                if (!cmdBoneBindByName.TryGetValue(mappedCmdBoneNames[b], out Matrix4x4 cmdBind))
                    cmdBind = Matrix4x4.identity;
                newBindposes[b] = cmdBind * basisM0;
            }

            adaptedMesh = CloneMeshWithReplacedPositions(origMesh, newMeshVerts, newBindposes);
            if (adaptedMesh == null) return false;
            adaptedMeshCache[meshKey] = adaptedMesh;
            return true;
        }

        private static Vector3 MapUpperArmPoint(
            Vector3 eftPt,
            Vector3 eftShoulderPos,
            Vector3 cmdShoulderPos,
            Quaternion eftToCmdArmRot,
            Vector3 cmdArmAxis)
        {
            Vector3 rotRel = eftToCmdArmRot * (eftPt - eftShoulderPos);
            float along = Vector3.Dot(rotRel, cmdArmAxis);
            Vector3 radial = rotRel - cmdArmAxis * along;
            float r = radial.magnitude;
            if (r > 1e-4f)
                radial *= (r + 0.003f) / r;
            return cmdShoulderPos + cmdArmAxis * along + radial;
        }

        private void WarpArmBandPoints(Vector3[] eftPts, Vector3[] outCmdPts)
        {
            int n = eftPts.Length;
            Vector3 uEft = EftLeftForearmPos - EftLeftUpperArmPos;
            float lenEft = Mathf.Max(0.05f, uEft.magnitude);
            Vector3 axEft = uEft / lenEft;
            Vector3 n1Eft = Vector3.Cross(axEft, Vector3.forward).normalized;
            Vector3 n2Eft = Vector3.Cross(axEft, n1Eft);

            Vector3 uCmd = cmdLeftElbowPos - cmdLeftShoulderPos;
            float lenCmd = Mathf.Max(0.05f, uCmd.magnitude);
            Vector3 axCmd = uCmd / lenCmd;
            Vector3 n1Cmd = Vector3.Cross(axCmd, Vector3.forward).normalized;
            Vector3 n2Cmd = Vector3.Cross(axCmd, n1Cmd);

            const int AzSectors = 18;
            var ts = new float[n];
            var rs = new float[n];
            var angs = new float[n];
            var sortedR = new float[n];
            var sectorLists = new List<float>[AzSectors];
            float tMin = float.MaxValue, tMax = float.MinValue;

            for (int i = 0; i < n; i++)
            {
                Vector3 rel = eftPts[i] - EftLeftUpperArmPos;
                float t = Vector3.Dot(rel, axEft) / lenEft;
                float c1 = Vector3.Dot(rel, n1Eft);
                float c2 = Vector3.Dot(rel, n2Eft);
                float r = Mathf.Sqrt(c1 * c1 + c2 * c2);
                float ang = Mathf.Atan2(c2, c1);
                ts[i] = t;
                rs[i] = r;
                sortedR[i] = r;
                angs[i] = ang;
                if (t < tMin) tMin = t;
                if (t > tMax) tMax = t;

                int sk = ((int)((ang + Mathf.PI) / (2f * Mathf.PI) * AzSectors)) % AzSectors;
                if (sk < 0) sk += AzSectors;
                if (sectorLists[sk] == null) sectorLists[sk] = new List<float>(16);
                sectorLists[sk].Add(r);
            }

            Array.Sort(sortedR);
            float globalInner = sortedR[Mathf.Clamp((int)(n * 0.12f), 0, n - 1)];
            var azInner = new float[AzSectors];
            for (int s = 0; s < AzSectors; s++)
            {
                var sl = sectorLists[s];
                if (sl != null && sl.Count > 0)
                {
                    sl.Sort();
                    azInner[s] = sl[Mathf.Clamp((int)(sl.Count * 0.12f), 0, sl.Count - 1)];
                }
                else
                {
                    azInner[s] = globalInner;
                }
            }
            var smoothInner = new float[AzSectors];
            for (int s = 0; s < AzSectors; s++)
            {
                smoothInner[s] = 0.25f * azInner[(s + AzSectors - 1) % AzSectors] +
                                 0.50f * azInner[s] +
                                 0.25f * azInner[(s + 1) % AzSectors];
            }

            Vector3 sleeveOrigin = cmdLeftShoulderPos - n1Cmd * 0.030f + n2Cmd * 0.010f;
            float tSpan = Mathf.Max(0.001f, tMax - tMin);
            for (int i = 0; i < n; i++)
            {
                float tMapped = 0.460f + ((ts[i] - tMin) / tSpan) * 0.184f;
                float ang = angs[i];
                int sk = ((int)((ang + Mathf.PI) / (2f * Mathf.PI) * AzSectors)) % AzSectors;
                if (sk < 0) sk += AzSectors;

                float rSleeve = SampleSleeveBandGrid(tMapped, ang);
                float thick = Mathf.Clamp(rs[i] - smoothInner[sk], 0f, 0.014f);
                float rNew = rSleeve + 0.0016f + thick * 0.85f;
                outCmdPts[i] = sleeveOrigin + axCmd * (tMapped * lenCmd) +
                               (n1Cmd * Mathf.Cos(ang) + n2Cmd * Mathf.Sin(ang)) * rNew;
            }
        }

        private static Vector3 WarpTorsoGearPoint(Vector3 p)
        {
            float dx = p.x;
            float dz = p.z - TorsoCenterZ;
            float r = Mathf.Sqrt(dx * dx + dz * dz);
            float safeR = Mathf.Max(r, 1e-5f);

            float yf = Mathf.Clamp((p.y - TorsoYMin) / (TorsoYMax - TorsoYMin) * TorsoNy - 0.5f, 0f, TorsoNy - 1.001f);
            float af = ((Mathf.Atan2(dz, dx) + Mathf.PI) / (2f * Mathf.PI) * TorsoNa) % TorsoNa;
            if (af < 0f) af += TorsoNa;

            int y0 = Mathf.FloorToInt(yf);
            int y1 = Mathf.Min(y0 + 1, TorsoNy - 1);
            float ty = yf - y0;
            int a0 = Mathf.FloorToInt(af) % TorsoNa;
            int a1 = (a0 + 1) % TorsoNa;
            float ta = af - Mathf.Floor(af);

            float dr0 = Mathf.Lerp(TorsoDeltaR[y0 * TorsoNa + a0], TorsoDeltaR[y0 * TorsoNa + a1], ta);
            float dr1 = Mathf.Lerp(TorsoDeltaR[y1 * TorsoNa + a0], TorsoDeltaR[y1 * TorsoNa + a1], ta);
            float dr = Mathf.Lerp(dr0, dr1, ty);

            float wRad = Smooth01(0.93f, 1.00f, p.y) *
                         (1f - Smooth01(1.54f, 1.61f, p.y)) *
                         (1f - 0.55f * Smooth01(0.18f, 0.30f, r));
            float rNew = r + dr * wRad;

            float wCollarClear = Smooth01(1.43f, 1.49f, p.y) *
                                 (1f - Smooth01(1.58f, 1.63f, p.y)) *
                                 Smooth01(0.035f, 0.065f, Mathf.Abs(dx)) *
                                 (1f - Smooth01(0.115f, 0.165f, Mathf.Abs(dx))) *
                                 (1f - Smooth01(0.10f, 0.16f, Mathf.Abs(dz)));

            float scaleXZ = rNew / safeR;
            float signX = dx >= 0f ? 1f : -1f;
            float newX = dx * scaleXZ + signX * (0.0095f * wCollarClear);
            float newZ = TorsoCenterZ + dz * scaleXZ;

            float wSh = Smooth01(1.38f, 1.46f, p.y) *
                        (1f - Smooth01(1.57f, 1.64f, p.y)) *
                        (1f - Smooth01(0.17f, 0.23f, Mathf.Abs(p.x)));
            float newY = p.y + TorsoShoulderLiftY * wSh;
            return new Vector3(newX, newY, newZ);
        }

        // =====================================================================================
        // 3. LOSSLESS RAW GPU/CPU MESH STREAM READER & CLONER (Unity 2022.3 D3D11)
        // =====================================================================================
        private static bool TryReadMeshPositions(Mesh mesh, out Vector3[] positions)
        {
            positions = null;
            if (mesh == null || mesh.vertexCount <= 0) return false;
            if (mesh.isReadable)
            {
                try
                {
                    var v = mesh.vertices;
                    if (v != null && v.Length == mesh.vertexCount)
                    {
                        positions = v;
                        return true;
                    }
                }
                catch { }
            }

            if (!mesh.HasVertexAttribute(VertexAttribute.Position)) return false;
            int stream = mesh.GetVertexAttributeStream(VertexAttribute.Position);
            int offset = mesh.GetVertexAttributeOffset(VertexAttribute.Position);
            var fmt = mesh.GetVertexAttributeFormat(VertexAttribute.Position);
            if (fmt != VertexAttributeFormat.Float32 && fmt != VertexAttributeFormat.Float16) return false;

            if (!TryReadRawVertexStream(mesh, stream, out byte[] raw, out int stride)) return false;
            int count = mesh.vertexCount;
            int elemBytes = fmt == VertexAttributeFormat.Float32 ? 12 : 6;
            var outPos = new Vector3[count];
            for (int i = 0; i < count; i++)
            {
                int o = i * stride + offset;
                if (o + elemBytes > raw.Length) return false;
                outPos[i] = fmt == VertexAttributeFormat.Float32
                    ? new Vector3(BitConverter.ToSingle(raw, o), BitConverter.ToSingle(raw, o + 4), BitConverter.ToSingle(raw, o + 8))
                    : new Vector3(
                        Mathf.HalfToFloat(BitConverter.ToUInt16(raw, o)),
                        Mathf.HalfToFloat(BitConverter.ToUInt16(raw, o + 2)),
                        Mathf.HalfToFloat(BitConverter.ToUInt16(raw, o + 4)));
            }
            positions = outPos;
            return true;
        }

        private static void TryReadBoneWeights4(Mesh mesh, int vCount, out int[] bi4, out float[] bw4)
        {
            bi4 = null;
            bw4 = null;
            if (mesh == null || vCount <= 0) return;
            if (mesh.isReadable)
            {
                try
                {
                    var bws = mesh.boneWeights;
                    if (bws != null && bws.Length == vCount)
                    {
                        bi4 = new int[vCount * 4];
                        bw4 = new float[vCount * 4];
                        for (int i = 0; i < vCount; i++)
                        {
                            int o = i * 4;
                            bi4[o] = bws[i].boneIndex0; bw4[o] = bws[i].weight0;
                            bi4[o + 1] = bws[i].boneIndex1; bw4[o + 1] = bws[i].weight1;
                            bi4[o + 2] = bws[i].boneIndex2; bw4[o + 2] = bws[i].weight2;
                            bi4[o + 3] = bws[i].boneIndex3; bw4[o + 3] = bws[i].weight3;
                        }
                        return;
                    }
                }
                catch { }
            }

            if (!mesh.HasVertexAttribute(VertexAttribute.BlendIndices) ||
                !mesh.HasVertexAttribute(VertexAttribute.BlendWeight))
                return;

            int iStream = mesh.GetVertexAttributeStream(VertexAttribute.BlendIndices);
            int wStream = mesh.GetVertexAttributeStream(VertexAttribute.BlendWeight);
            int iOff = mesh.GetVertexAttributeOffset(VertexAttribute.BlendIndices);
            int wOff = mesh.GetVertexAttributeOffset(VertexAttribute.BlendWeight);
            var iFmt = mesh.GetVertexAttributeFormat(VertexAttribute.BlendIndices);
            var wFmt = mesh.GetVertexAttributeFormat(VertexAttribute.BlendWeight);
            int dims = Mathf.Min(Mathf.Min(mesh.GetVertexAttributeDimension(VertexAttribute.BlendIndices),
                                           mesh.GetVertexAttributeDimension(VertexAttribute.BlendWeight)), 4);
            if (dims <= 0) return;

            if (!TryReadRawVertexStream(mesh, iStream, out byte[] iRaw, out int iStride)) return;
            byte[] wRaw = iRaw;
            int wStride = iStride;
            if (wStream != iStream && !TryReadRawVertexStream(mesh, wStream, out wRaw, out wStride)) return;

            int iElem = iFmt == VertexAttributeFormat.UInt8 ? 1 : (iFmt == VertexAttributeFormat.UInt16 ? 2 : 4);
            int wElem = wFmt == VertexAttributeFormat.UNorm8 ? 1 : ((wFmt == VertexAttributeFormat.Float16 || wFmt == VertexAttributeFormat.UNorm16) ? 2 : 4);

            bi4 = new int[vCount * 4];
            bw4 = new float[vCount * 4];
            for (int v = 0; v < vCount; v++)
            {
                int io = v * iStride + iOff;
                int wo = v * wStride + wOff;
                if (io + dims * iElem > iRaw.Length || wo + dims * wElem > wRaw.Length) { bi4 = null; bw4 = null; return; }
                for (int c = 0; c < dims; c++)
                {
                    int ic = io + c * iElem;
                    int idx = iElem == 1 ? iRaw[ic] : (iElem == 2 ? BitConverter.ToUInt16(iRaw, ic) : BitConverter.ToInt32(iRaw, ic));
                    int wc = wo + c * wElem;
                    float w = wFmt == VertexAttributeFormat.Float32 ? BitConverter.ToSingle(wRaw, wc) :
                              (wFmt == VertexAttributeFormat.Float16 ? Mathf.HalfToFloat(BitConverter.ToUInt16(wRaw, wc)) :
                              (wFmt == VertexAttributeFormat.UNorm16 ? BitConverter.ToUInt16(wRaw, wc) * (1f / 65535f) : wRaw[wc] * (1f / 255f)));
                    bi4[v * 4 + c] = idx;
                    bw4[v * 4 + c] = w;
                }
            }
        }

        private static bool TryReadRawVertexStream(Mesh mesh, int stream, out byte[] raw, out int stride)
        {
            raw = null;
            stride = 0;
            for (int attempt = 0; attempt < 2; attempt++)
            {
                try
                {
                    using (var gb = WardrobeIl2CppCompat.GetMeshVertexBuffer(mesh, stream))
                    {
                        if (gb == null || !gb.IsValid()) return false;
                        stride = gb.stride;
                        int count = gb.count;
                        if (stride <= 0 || count <= 0) return false;
                        raw = new byte[count * stride];
                        if (!WardrobeIl2CppCompat.GetBufferData(gb, raw)) { raw = null; return false; }
                    }
                    return raw != null && stride > 0;
                }
                catch
                {
                    raw = null;
                    if (attempt == 0)
                    {
                        try { mesh.vertexBufferTarget |= GraphicsBuffer.Target.Raw; }
                        catch { return false; }
                    }
                }
            }
            return false;
        }

        private static bool TryReadRawIndexBuffer(Mesh mesh, out byte[] rawIdx, out int totalIndices)
        {
            rawIdx = null;
            totalIndices = 0;
            for (int attempt = 0; attempt < 2; attempt++)
            {
                try
                {
                    using (var ib = WardrobeIl2CppCompat.GetMeshIndexBuffer(mesh))
                    {
                        if (ib == null || !ib.IsValid()) return false;
                        totalIndices = ib.count;
                        int isStride = ib.stride;
                        if (totalIndices <= 0 || isStride <= 0) return false;
                        rawIdx = new byte[totalIndices * isStride];
                        if (!WardrobeIl2CppCompat.GetBufferData(ib, rawIdx)) { rawIdx = null; return false; }
                    }
                    return rawIdx != null && rawIdx.Length > 0;
                }
                catch
                {
                    rawIdx = null;
                    if (attempt == 0)
                    {
                        try { mesh.indexBufferTarget |= GraphicsBuffer.Target.Raw; }
                        catch { return false; }
                    }
                }
            }
            return false;
        }

        private static void WriteFloat32Le(byte[] dst, int offset, float val)
        {
            byte[] b = BitConverter.GetBytes(val);
            dst[offset] = b[0]; dst[offset + 1] = b[1]; dst[offset + 2] = b[2]; dst[offset + 3] = b[3];
        }

        private static void WriteUInt16Le(byte[] dst, int offset, ushort val)
        {
            dst[offset] = (byte)(val & 0xFF);
            dst[offset + 1] = (byte)((val >> 8) & 0xFF);
        }

        private static Mesh CloneMeshWithReplacedPositions(Mesh srcMesh, Vector3[] newPositions, Matrix4x4[] overrideBindposes)
        {
            if (srcMesh == null || newPositions == null || newPositions.Length != srcMesh.vertexCount)
                return null;

            var attrs = srcMesh.GetVertexAttributes();
            if (attrs == null || attrs.Length == 0) return null;

            int maxStream = 0;
            int posStream = -1, posOffset = 0;
            VertexAttributeFormat posFmt = VertexAttributeFormat.Float32;
            for (int i = 0; i < attrs.Length; i++)
            {
                if (attrs[i].stream > maxStream) maxStream = attrs[i].stream;
                if (attrs[i].attribute == VertexAttribute.Position)
                {
                    posStream = attrs[i].stream;
                    posOffset = srcMesh.GetVertexAttributeOffset(VertexAttribute.Position);
                    posFmt = attrs[i].format;
                }
            }
            if (posStream < 0 || (posFmt != VertexAttributeFormat.Float32 && posFmt != VertexAttributeFormat.Float16))
                return null;

            int streamCount = maxStream + 1;
            var streams = new byte[streamCount][];
            var strides = new int[streamCount];
            for (int s = 0; s < streamCount; s++)
            {
                bool used = false;
                for (int a = 0; a < attrs.Length; a++) if (attrs[a].stream == s) { used = true; break; }
                if (!used) continue;
                if (!TryReadRawVertexStream(srcMesh, s, out streams[s], out strides[s]))
                    return null;
            }

            if (!TryReadRawIndexBuffer(srcMesh, out byte[] rawIdx, out int indexCount))
                return null;

            byte[] pBuf = streams[posStream];
            int pStride = strides[posStream];
            int vCount = newPositions.Length;
            Vector3 bMin = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            Vector3 bMax = new Vector3(float.MinValue, float.MinValue, float.MinValue);

            for (int i = 0; i < vCount; i++)
            {
                Vector3 p = newPositions[i];
                if (p.x < bMin.x) bMin.x = p.x; if (p.y < bMin.y) bMin.y = p.y; if (p.z < bMin.z) bMin.z = p.z;
                if (p.x > bMax.x) bMax.x = p.x; if (p.y > bMax.y) bMax.y = p.y; if (p.z > bMax.z) bMax.z = p.z;

                int o = i * pStride + posOffset;
                if (posFmt == VertexAttributeFormat.Float32)
                {
                    WriteFloat32Le(pBuf, o, p.x);
                    WriteFloat32Le(pBuf, o + 4, p.y);
                    WriteFloat32Le(pBuf, o + 8, p.z);
                }
                else
                {
                    WriteUInt16Le(pBuf, o, Mathf.FloatToHalf(p.x));
                    WriteUInt16Le(pBuf, o + 2, Mathf.FloatToHalf(p.y));
                    WriteUInt16Le(pBuf, o + 4, Mathf.FloatToHalf(p.z));
                }
            }

            const MeshUpdateFlags NoRecalc = MeshUpdateFlags.DontValidateIndices |
                                             MeshUpdateFlags.DontResetBoneBounds |
                                             MeshUpdateFlags.DontNotifyMeshUsers |
                                             MeshUpdateFlags.DontRecalculateBounds;

            var dst = new Mesh { name = srcMesh.name + "_CmdAdapted" };
            dst.hideFlags = HideFlags.DontUnloadUnusedAsset;
            dst.SetVertexBufferParams(vCount, attrs);
            for (int s = 0; s < streamCount; s++)
            {
                if (streams[s] != null)
                    dst.SetVertexBufferData<byte>(new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<byte>(streams[s]), 0, 0, streams[s].Length, s, NoRecalc);
            }
            dst.SetIndexBufferParams(indexCount, srcMesh.indexFormat);
            dst.SetIndexBufferData<byte>(new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<byte>(rawIdx), 0, 0, rawIdx.Length, NoRecalc);

            int subCount = srcMesh.subMeshCount;
            dst.subMeshCount = subCount;
            for (int s = 0; s < subCount; s++)
            {
                var desc = srcMesh.GetSubMesh(s);
                dst.SetSubMesh(s, desc, NoRecalc);
            }

            var finalBps = overrideBindposes ?? srcMesh.bindposes;
            if (finalBps != null && finalBps.Length > 0)
                dst.bindposes = finalBps;

            Vector3 center = 0.5f * (bMin + bMax);
            Vector3 size = (bMax - bMin) + new Vector3(0.25f, 0.25f, 0.25f);
            dst.bounds = new Bounds(center, size);
            dst.UploadMeshData(true);
            return dst;
        }

        public void Dispose()
        {
            foreach (var kv in adaptedMeshCache)
            {
                if (kv.Value != null && kv.Value.name != null && kv.Value.name.EndsWith("_CmdAdapted", StringComparison.Ordinal))
                    UnityEngine.Object.Destroy(kv.Value);
            }
            adaptedMeshCache.Clear();
        }
    }
}
