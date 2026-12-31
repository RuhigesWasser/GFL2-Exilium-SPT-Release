namespace Gfl2.Destroyer
{
    using System;
    using System.Reflection;
    using UnityEngine;

    // SourcePeekSpot probes one short ray. It cannot set a bot's target, stance
    // or movement. A returned position is only a candidate for our normal checks.
    internal static class EchelonSainPeek501
    {
        private delegate void Search(Vector3 from, Vector3 dir, float max, float gunUp, Vector3 aim,
            int mask, ref Vector3? best, ref float bestStep, float penalty);

        private static Search Bind()
        {
            try
            {
                var type = EchelonSainCompatibility501.Find("SAIN", "SAIN.SAINComponent.Classes.Tactics.SourcePeekSpot");
                if (type == null || type.Module.ModuleVersionId != new Guid("94467463-e4ba-472c-83e7-2b1f13154adb"))
                    return null;
                var method = type.GetMethod("Search", BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly);
                return method?.MetadataToken == 0x06001226 ? (Search)method.CreateDelegate(typeof(Search)) : null;
            }
            catch { return null; }
        }

        private static Search search = Bind();
        internal static bool Try(EchelonMemberState member, Vector3 from, Vector3 dir, Vector3 bearing, out Vector3 point)
        {
            point = default;
            if (search == null || EchelonSainTactics501.Active?.Available != true) return false;
            try
            {
                Vector3? best = null;
                float cost = float.PositiveInfinity;
                EchelonContactStats.Note(member, "sainPeekCheck");
                search(from, dir, 1.5f, 1.35f, bearing, EchelonTacticalSight.SolidMask, ref best, ref cost, 0f);
                if (!best.HasValue || !float.IsFinite(best.Value.sqrMagnitude) ||
                    !((best.Value - from).sqrMagnitude <= 2.2f * 2.2f)) return false;
                point = best.Value;
                return true;
            }
            catch { search = null; return false; }
        }
    }
}
