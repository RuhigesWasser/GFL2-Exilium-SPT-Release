#if !CHECK_ONLY
#error Replace this compile-only contract with the corresponding generated table.
#endif
using System;
using System.Collections.Generic;
using UnityEngine;

namespace Gfl2.Destroyer
{
    internal sealed partial class CommanderReverseGearMapper
    {
        private const float TorsoYMin = default;
        private const float TorsoYMax = default;
        private const float TorsoCenterZ = default;
        private const float TorsoShoulderLiftY = default;
        private const float SleeveBandT0 = default;
        private const float SleeveBandT1 = default;

        private static readonly Vector3 EftHeadRestPos = default;
        private static readonly Vector3 EftLeftUpperArmPos = default;
        private static readonly Vector3 EftLeftForearmPos = default;
        private static readonly Vector3 EftRightUpperArmPos = default;

        private const float BalaGridMinY = default;
        private const float BalaGridMaxY = default;
        private static readonly float[] HelmetKnotsB = System.Array.Empty<float>();
        private static readonly float[] HelmetKnotsC = System.Array.Empty<float>();
        private static readonly float[] HelmetFzOff = System.Array.Empty<float>();

        private const float ZUpOffset = default;
        private static readonly Dictionary<string, string> EftToCommanderBoneName = new(StringComparer.Ordinal);
        private static readonly float[] TorsoDeltaR = Array.Empty<float>();

        private static void HeadKnots(out float[] kb, out float[] kycFace, out float[] kycBack,
            out float[] kzb, out float[] kzc, out float[] kxs)
        {
            kb = kycFace = kycBack = kzb = kzc = kxs = Array.Empty<float>();
        }

        private static void CommanderRestPose(out Vector3 cmdHeadRestPos, out Vector3 cmdLeftShoulderPos,
            out Vector3 cmdLeftElbowPos, out Vector3 cmdRightShoulderPos, out Vector3 cmdRightElbowPos)
        {
            cmdHeadRestPos = cmdLeftShoulderPos = cmdLeftElbowPos = default;
            cmdRightShoulderPos = cmdRightElbowPos = default;
        }

        private static void LoadBoneRestMatrices() { }
    }
}
