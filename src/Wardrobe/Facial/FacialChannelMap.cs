using System;
using System.Collections.Generic;
using UnityEngine;

namespace Gfl2.Destroyer
{
    /// <summary>
    /// Maps all 3 verified Mica Team BlendShape naming dialects across 173/173 playable skins
    /// (Standard Emotion: 146, Vowel-Viseme: 25, Phaetusa Underscore: 2, plus CommanderMale)
    /// into fast O(1) integer indices per <see cref="FacialSlot"/>.
    /// Also records baked smile channels so negative/tense expressions suppress idle smile noise cleanly.
    /// </summary>
    internal sealed class FacialChannelMap
    {
        internal const int SlotCount = (int)FacialSlot.Count;

        internal readonly int[] SlotToShape = new int[SlotCount];
        internal readonly bool[] IsSmileChannel;
        internal readonly bool[] IsEyelidChannel;
        internal readonly bool[] IsMouthChannel;
        internal readonly bool HasAnyExpressionSlots;
        internal readonly FacialArchetype Archetype;
        internal readonly float SafeMaxBlinkWeight;
        internal string[] NativeShapeNames { get; private set; }

        private FacialChannelMap(int shapeCount, FacialArchetype archetype, float safeBlink)
        {
            for (int i = 0; i < SlotCount; i++) SlotToShape[i] = -1;
            IsSmileChannel = new bool[shapeCount];
            IsEyelidChannel = new bool[shapeCount];
            IsMouthChannel = new bool[shapeCount];
            Archetype = archetype;
            SafeMaxBlinkWeight = Mathf.Clamp(safeBlink > 1f ? safeBlink : 100f, 35f, 100f);
        }

        private FacialChannelMap(
            int[] slotToShape,
            bool[] isSmile,
            bool[] isEyelid,
            bool[] isMouth,
            bool hasAny,
            FacialArchetype archetype,
            float safeBlink)
        {
            SlotToShape = slotToShape;
            IsSmileChannel = isSmile;
            IsEyelidChannel = isEyelid;
            IsMouthChannel = isMouth;
            HasAnyExpressionSlots = hasAny;
            Archetype = archetype;
            SafeMaxBlinkWeight = Mathf.Clamp(safeBlink > 1f ? safeBlink : 100f, 35f, 100f);
        }

        internal static FacialChannelMap Build(
            string[] shapeNames,
            HashSet<int> nativeEyelids,
            string sourceModel,
            float safeBlinkWeight)
        {
            int n = shapeNames != null ? shapeNames.Length : 0;
            bool isMale = !string.IsNullOrEmpty(sourceModel) &&
                          (sourceModel.IndexOf("CommanderMale", StringComparison.OrdinalIgnoreCase) >= 0 ||
                           sourceModel.IndexOf("Male", StringComparison.OrdinalIgnoreCase) >= 0 &&
                           sourceModel.IndexOf("Female", StringComparison.OrdinalIgnoreCase) < 0);
            FacialArchetype arch = isMale ? FacialArchetype.MaleCommander : FacialArchetype.FemaleDoll;
            if (n <= 0) return new FacialChannelMap(0, arch, safeBlinkWeight);

            var exact = new Dictionary<string, int>(n, StringComparer.Ordinal);
            var ci = new Dictionary<string, int>(n, StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < n; i++)
            {
                string nm = shapeNames[i];
                if (string.IsNullOrEmpty(nm)) continue;
                if (!exact.ContainsKey(nm)) exact.Add(nm, i);
                if (!ci.ContainsKey(nm)) ci.Add(nm, i);
            }

            int Pick(params string[] candidates)
            {
                for (int i = 0; i < candidates.Length; i++)
                {
                    if (exact.TryGetValue(candidates[i], out int idx)) return idx;
                }
                for (int i = 0; i < candidates.Length; i++)
                {
                    if (ci.TryGetValue(candidates[i], out int idx)) return idx;
                }
                return -1;
            }

            int[] slots = new int[SlotCount];
            for (int i = 0; i < SlotCount; i++) slots[i] = -1;

            // --- Brows ---
            slots[(int)FacialSlot.BrowInDownL] = Pick("Brow_In_Down_Left", "Brow_In_Down_L", "Brow_Ang_Left", "Brow_Down_Left", "Brow_Ang");
            slots[(int)FacialSlot.BrowInDownR] = Pick("Brow_In_Down_Right", "Brow_In_Down_R", "Brow_Ang_Right", "Brow_Down_Right", "Brow_Ang");
            slots[(int)FacialSlot.BrowOutDownL] = Pick("Brow_Out_Down_Left", "Brow_Out_Down_L", "Brow_Sad_Left", "Brow_Down_Left", "Brow_Sad");
            slots[(int)FacialSlot.BrowOutDownR] = Pick("Brow_Out_Down_Right", "Brow_Out_Down_R", "Brow_Sad_Right", "Brow_Down_Right", "Brow_Sad");
            slots[(int)FacialSlot.BrowUpL] = Pick("Brow_Up_Left", "Brow_Up_L", "Brow_Surprise_Left", "Brow_Up");
            slots[(int)FacialSlot.BrowUpR] = Pick("Brow_Up_Right", "Brow_Up_R", "Brow_Surprise_Right", "Brow_Up");
            slots[(int)FacialSlot.BrowDownL] = Pick("Brow_Down_Left", "Brow_Down_L", "Brow_Down");
            slots[(int)FacialSlot.BrowDownR] = Pick("Brow_Down_Right", "Brow_Down_R", "Brow_Down");

            // --- Eyes (exact verified Mica Team spellings including official "Suprise" typo & In_Down/Low_Up) ---
            slots[(int)FacialSlot.EyeCloseDownL] = Pick("Eyes_Close_Down_Left", "Eyes_Close_Down_L", "Eyes_Close_Left", "Eye_Close_L", "L_Eye_close_Spcl_Ty_neg_1");
            slots[(int)FacialSlot.EyeCloseDownR] = Pick("Eyes_Close_Down_Right", "Eyes_Close_Down_R", "Eyes_Close_Right", "Eye_Close_R", "R_Eye_close_Spcl_Ty_neg_1");
            slots[(int)FacialSlot.EyeCloseUpL] = Pick("Eyes_Close_Up_Left", "Eyes_Close_Up_L", "Eyes_Close_Up_Add_Left", "Eyes_Smile_Left", "Eyes_Happy_Left");
            slots[(int)FacialSlot.EyeCloseUpR] = Pick("Eyes_Close_Up_Right", "Eyes_Close_Up_R", "Eyes_Close_Up_Add_Right", "Eyes_Smile_Right", "Eyes_Happy_Right");
            slots[(int)FacialSlot.EyeSmallL] = Pick("Eyes_Suprise", "Eyes_Suprise01", "Eyes_Suprise2", "Eyes_Small_Left", "Eyes_Small_L", "Eyes_Shock_Left");
            slots[(int)FacialSlot.EyeSmallR] = Pick("Eyes_Suprise", "Eyes_Suprise01", "Eyes_Suprise2", "Eyes_Small_Right", "Eyes_Small_R", "Eyes_Shock_Right");
            slots[(int)FacialSlot.EyeGlareL] = Pick("Eyes_In_Down", "Eyes_In_Down2", "Eyes_Ang_Left", "Eyes_Anger", "Eyes_Angry", "Eyes_Glare_Left", "Eyes_Ang");
            slots[(int)FacialSlot.EyeGlareR] = Pick("Eyes_In_Down", "Eyes_In_Down2", "Eyes_Ang_Right", "Eyes_Anger", "Eyes_Angry", "Eyes_Glare_Right", "Eyes_Ang");
            slots[(int)FacialSlot.EyeSquintL] = Pick("Eyes_Low_Up", "Eyes_Squint_Left", "Eyes_Squint_L", "Eyes_Focus_Left");
            slots[(int)FacialSlot.EyeSquintR] = Pick("Eyes_Low_Up", "Eyes_Squint_Right", "Eyes_Squint_R", "Eyes_Focus_Right");

            // --- Mouth (covers Standard Emotion, Vowel-Viseme, Phaetusa Underscore, and CommanderMale) ---
            slots[(int)FacialSlot.MouthHappy] = Pick(
                "Mouth_Happy", "Mouth_HappyA", "Mouth_Happy_A_", "Mouth_Teeth_Smile", "Mouth_Teeth_Smile01",
                "Mouth_Confidence_Big_Left", "Mouth_Confidence_Big_Right", "Mouth_Smile", "Mouth_SmileI", "Mouth_Smile_I_");

            slots[(int)FacialSlot.MouthSmile] = Pick(
                "Mouth_Smile", "Mouth_SmileI", "Mouth_Smile_I_", "Mouth_Teeth_Smile",
                "Mouth_Confidence_Small_Left", "Mouth_Confidence_Big_Left", "Mouth_Happy", "Mouth_HappyA", "Mouth_Happy_A_");

            slots[(int)FacialSlot.MouthSurprise] = Pick(
                "Mouth_Suprise", "Mouth_Surprise", "Mouth_SurpriseE", "Mouth_SupriseE", "Mouth_Surprise_E_",
                "Mouth_Suprise2", "Mouth_Gasp", "Mouth_O", "Mouth_MuaU", "Mouth_Mua_U_", "Mouth_Mua",
                "Mouth_AngerO", "Mouth_Anger_O_", "Mouth_Anger", "Mouth_Angry");

            slots[(int)FacialSlot.MouthAnger] = Pick(
                "Mouth_Anger", "Mouth_Angry", "Mouth_AngerO", "Mouth_Anger_O_", "Mouth_Anger_Add",
                "Mouth_Teeth_Anger", "Mouth_Teeth_Angry", "Mouth_Down", "Mouth_Down_", "Mouth_Sad");

            slots[(int)FacialSlot.MouthSad] = Pick(
                "Mouth_Sad", "Mouth_Sad2", "Mouth_Down", "Mouth_Down_",
                "Mouth_Sleep", "Mouth_Anger", "Mouth_Angry", "Mouth_AngerO", "Mouth_Anger_O_");

            slots[(int)FacialSlot.MouthOpen] = Pick(
                "Mouth_HappyA", "Mouth_Happy_A_", "Mouth_MuaU", "Mouth_Mua_U_",
                "Mouth_Suprise", "Mouth_Surprise", "Mouth_SurpriseE", "Mouth_SupriseE", "Mouth_Surprise_E_",
                "Mouth_Happy", "Mouth_BigMouth", "Mouth_Up", "Mouth_Up_",
                "Mouth_Confidence_Big_Left", "Mouth_Anger", "Mouth_Angry");

            slots[(int)FacialSlot.MouthOpenSmall] = Pick(
                "Mouth_Up", "Mouth_Up_", "Mouth_SmileI", "Mouth_Smile_I_",
                "Mouth_MuaU", "Mouth_Mua_U_", "Mouth_Mua", "Mouth_Happy",
                "Mouth_Suprise", "Mouth_Surprise", "Mouth_Confidence_Small_Left", "Mouth_Anger");

            slots[(int)FacialSlot.MouthTeethAnger] = Pick(
                "Mouth_Teeth_Anger", "Mouth_Teeth_Angry", "Mouth_Teeth_Gnash", "Mouth_Showteeth", "Mouth_Anger");

            slots[(int)FacialSlot.MouthConfidence] = Pick(
                "Mouth_Confidence_Big_Right", "Mouth_Confidence_Big_Left", "Mouth_Confidence_Small_Right",
                "Mouth_Confidence_Small_Left", "Mouth_Smile", "Mouth_Happy");

            bool[] isSmile = new bool[n];
            bool[] isEyelid = new bool[n];
            bool[] isMouth = new bool[n];
            for (int i = 0; i < n; i++)
            {
                string nm = shapeNames[i] ?? "";
                if (nativeEyelids != null && nativeEyelids.Contains(i))
                    isEyelid[i] = true;
                if (nm.StartsWith("Eyes_Close_", StringComparison.OrdinalIgnoreCase) ||
                    nm.IndexOf("Eye_close", StringComparison.OrdinalIgnoreCase) >= 0)
                    isEyelid[i] = true;
                if (nm.StartsWith("Mouth_", StringComparison.OrdinalIgnoreCase) ||
                    nm.StartsWith("Viseme_", StringComparison.OrdinalIgnoreCase))
                    isMouth[i] = true;

                // Flag all smile/cheerful mouth + crescent smile eye channels so negative/tense states suppress baked smile noise!
                if (nm.IndexOf("Smile", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    nm.IndexOf("Happy", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    nm.IndexOf("Confidence", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    nm.StartsWith("Eyes_Close_Up_", StringComparison.OrdinalIgnoreCase))
                {
                    isSmile[i] = true;
                }
            }

            bool hasAny = false;
            for (int i = 0; i < 18; i++)
            {
                if (slots[i] >= 0) { hasAny = true; break; }
            }

            return new FacialChannelMap(slots, isSmile, isEyelid, isMouth, hasAny, arch, safeBlinkWeight)
                { NativeShapeNames = shapeNames };
        }

        internal int Resolve(FacialSlot slot)
        {
            int idx = (int)slot;
            return idx >= 0 && idx < SlotCount ? SlotToShape[idx] : -1;
        }
    }
}
