// 4.1.6 & 5.0 Footsteps R2: Re-measured after R2 master cleanup, crisp Snow remake,
// dry Asphalt/WholeGlass mapping fixes, Swamp sprint fix, and profile-based footwear decoupling.
using System;
using Comfort.Common;
using EFT;
using UnityEngine;

namespace Gfl2.Destroyer
{
    internal sealed partial class CharacterAudio
    {
        private static bool IsFirstPersonStep(Player player)
        {
            if (player == null || !player.IsYourPlayer || !player.FirstPersonPointOfView) return false;
            var world = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null;
            return world != null && !Gfl2Cast.Is<HideoutGameWorld>(world) && Gfl2Ref.Same(world.MainPlayer, player);
        }

        private static string LandingMaterial(string ground)
        {
            // The archive has seven landing sets, and no jump sets. Leave
            // unmatched impacts on their authored EFT surface, never a sprint.
            switch (ground)
            {
                case "Concrete": return "Tiles";
                case "Tile": return "Tiles";
                case "Metal": return "MetalSolid";
                case "MetalThin": return "Metal";
                case "GarbageMetal": return "MetalRust";
                case "Soil": return "Dirt";
                case "Gravel": return "StoneSmall";
                case "Snow": return "Snow";
                default: return null;
            }
        }

        private static int ResolvePersonalStyleIndex(string footwear)
        {
            if (string.IsNullOrEmpty(footwear)) return -1;
            string style = active != null ? active.ResolvePersonalStyleName(footwear) : footwear;
            switch (style)
            {
                case "Boots": return 0;
                case "Heels": return 1;
                case "Boots_Heavy": return 2;
                case "Bare": return 3;
                case "Ceramics": return 4;
                default: return 0; // Safe fallback to Boots for any future custom profile
            }
        }

        // SoundBank.Play receives the movement blend, not necessarily raw
        // walking speed (EFT applies the covert movement multiplier first).
        // Return a reduction in hundredths of a dB, or -1 for a native cue.
        private static float PersonalStepCut(string ground, string shoe, SurfaceSet set, SoundBank bank, float blend, bool isSprintAction, out bool brisk)
        {
            brisk = false;
            if (float.IsNaN(blend) || float.IsInfinity(blend)) return -1f;
            int material;
            switch (ground)
            {
                case "Concrete": material = 0; break;
                case "Metal": material = 1; break;
                case "Wood": material = 2; break;
                case "Soil": material = 3; break;
                case "Grass": material = 4; break;
                case "Asphalt": material = 5; break;
                case "Glass": material = 6; break;
                case "Gravel": material = 7; break;
                case "MetalThin": material = 8; break;
                case "Puddle": material = 9; break;
                case "Slate": material = 10; break;
                case "Tile": material = 11; break;
                case "WoodThick": material = 12; break;
                case "Swamp": material = 13; break;
                case "Garbage": material = 14; break;
                case "GarbageMetal": material = 15; break;
                case "Plastic": material = 16; break;
                case "WholeGlass": material = 17; break;
                case "WoodThin": material = 18; break;
                case "Snow": material = 19; break;
                default: return -1f;
            }
            int style = ResolvePersonalStyleIndex(shoe);
            if (style < 0) return -1f;

            int row = material * 5 + style;
            // Swamp reuses the exact same SoundBank for Run and Sprint; check explicit sprint FIRST!
            if (isSprintAction && bank == set.SprintSoundBank)
                return PersonalCuts[row, 1];
            if (bank == set.RunSoundBank)
            {
                var options = bank.BlendOptions;
                var limits = options != null ? options.Values : null;
                if (limits == null) return PersonalCuts[row, 5]; // Swamp has a single layer.
                if (limits.Length != 4) return -1f;
                float start = limits[2], end = limits[3];
                if (!(end > start) || float.IsInfinity(end) || float.IsInfinity(start)) return -1f;
                float x = (blend - start) * (16f / (end - start));
                x = Mathf.Clamp(x, 0f, 16f);
                int i = Math.Min((int)x, 15);
                float left = PersonalCuts[row, 5 + i];
                float cut = left + (PersonalCuts[row, 6 + i] - left) * (x - i);
                // Solid and scrap metal need the stronger material take at
                // higher speeds. Both sides share the same target curve.
                int offset = BriskTakeOffset[row];
                brisk = offset > 0 && x >= 4f;
                return brisk ? cut : Mathf.Max(0f, cut - offset);
            }
            if (bank == set.DuckSoundBank) return PersonalCuts[row, 0];
            if (bank == set.SprintSoundBank) return PersonalCuts[row, 1];
            if (bank == set.StopSoundBank) return PersonalCuts[row, 2];
            if (bank == set.TurnSoundBank) return PersonalCuts[row, 3];
            if (bank == set.LandingSoundBank)
            {
                // 5.0's FallLand blends the ordinary contact into two heavy
                // impacts. Only the light layer has a matching wardrobe take.
                var options = bank.BlendOptions;
                if (options != null)
                {
                    var limits = options.Values;
                    if (limits == null || limits.Length != 4 || !(limits[1] > limits[0]) ||
                        blend >= limits[1]) return -1f;
                }
                return PersonalCuts[row, 4];
            }
            return -1f;
        }

        // Compute calibrated attenuation in hundredths of a dB for both 1P and non-1P (AI/Enemy/3P),
        // preserving deliberate enemy footwear weight biases (e.g. Heavy Mechs +2.0 dB) while eliminating
        // the old +7..+18.5 dB non-1P crouch/walk overshoot.
        private static float ComputeStepCut(string ground, string shoe, SurfaceSet set, SoundBank bank, float blend, bool isSprintAction, bool personal, out bool brisk)
        {
            float cut = PersonalStepCut(ground, shoe, set, bank, blend, isSprintAction, out brisk);
            if (cut < 0f) return cut;
            if (!personal && active != null)
            {
                float biasDb = active.GetEnemyBiasDb(shoe);
                // Positive biasDb = louder enemy (less attenuation), negative = quieter (more attenuation)
                cut = Mathf.Max(0f, cut - biasDb * 100f);
            }
            return cut;
        }

        // Reductions in hundredths of a dB, calibrated against vanilla EFT movement/sounds.bundle
        // after R2 master cleanup, high-crispness Snow remake, and dry Asphalt/WholeGlass mapping fixes.
        // Each five-row group is Boots, Heels, Boots_Heavy, Bare, Ceramics.
        // Columns 0..4: crouch, sprint, stop, turn, landing. Columns 5..21: walking speed blend nodes.
        private static readonly ushort[,] PersonalCuts = new ushort[,]
        {
            // Concrete
            { 1862, 1143,    0,  960,   46, 1862, 1890, 1805, 1687, 1612, 1487, 1366, 1238, 1126, 1026,  936,  854,  779,  710,  646,  586,  530 },
            { 1755, 1061,    0,  677,   46, 1755, 1783, 1698, 1580, 1505, 1380, 1259, 1131, 1019,  919,  829,  747,  672,  603,  539,  479,  423 },
            { 1788,  964,    0, 1031,   46, 1788, 1819, 1737, 1622, 1550, 1428, 1310, 1186, 1077,  980,  893,  814,  743,  677,  616,  559,  506 },
            { 1686,  730,    0,  749,   46, 1686, 1714, 1629, 1511, 1436, 1311, 1190, 1062,  950,  850,  760,  678,  603,  534,  470,  410,  354 },
            { 1943, 1124,    0,  680,   46, 1943, 1971, 1886, 1768, 1693, 1568, 1447, 1319, 1207, 1107, 1017,  935,  860,  791,  727,  667,  611 },
            // Metal
            { 1177,    0,  288,  903,  132, 2121, 1991, 1677, 1400, 1174,  986,  826,  687,  563,  452,  351,  258,  173,   93,   19,    0,    0 },
            { 1592,  282,  347, 1032,  132, 2388, 2268, 1964, 1697, 1482, 1303, 1153, 1025,  910,  809,  718,  636,  560,  491,  427,  367,  311 },
            { 1512,    0,  678, 1364,  132, 2102, 1979, 1673, 1403, 1185, 1004,  850,  719,  602,  498,  405,  320,  241,  169,  102,   39,    0 },
            { 1387,   55,  312,  998,  132, 2161, 2041, 1738, 1471, 1255, 1077,  926,  798,  684,  583,  492,  409,  334,  264,  200,  140,   85 },
            { 1525,  227,  240,  924,  132, 2334, 2214, 1910, 1643, 1428, 1250, 1099,  971,  857,  755,  664,  582,  507,  437,  373,  313,  257 },
            // Wood
            {  469,  319,  154,  205,    0,  469,  523,  571,  607,  628,  635,  626,  596,  550,  487,  440,  398,  341,  278,  218,  157,  103 },
            {  420,  411,   81,  132,    0,  420,  475,  522,  558,  579,  586,  577,  547,  502,  439,  392,  350,  292,  230,  170,  109,   55 },
            {  164,  231,  243,  230,    0,  164,  218,  266,  302,  323,  330,  321,  291,  245,  182,  135,   93,   36,    0,    0,    0,    0 },
            {    0,  199,   44,   95,    0,    0,   33,   81,  117,  138,  145,  136,  106,   60,    0,    0,    0,    0,    0,    0,    0,    0 },
            {  457,  243,    0,    0,    0,  457,  512,  559,  595,  616,  623,  614,  584,  539,  476,  429,  387,  329,  267,  207,  146,   92 },
            // Soil
            { 1714,  972,  281, 1115,  532, 1714, 1773, 1764, 1788, 1704, 1759, 1644, 1582, 1534, 1447, 1365, 1289, 1218, 1152, 1091, 1034,  980 },
            { 1635,  878,  150,  983,  532, 1635, 1692, 1681, 1703, 1617, 1671, 1553, 1489, 1439, 1350, 1266, 1188, 1115, 1047,  984,  925,  869 },
            { 1826, 1088,  503, 1337,  532, 1826, 1883, 1872, 1894, 1808, 1862, 1744, 1680, 1630, 1541, 1457, 1379, 1306, 1238, 1175, 1116, 1060 },
            { 1252,  658,   93,  927,  532, 1252, 1301, 1283, 1297, 1204, 1249, 1125, 1053,  995,  898,  807,  721,  641,  566,  495,  428,  364 },
            { 1606,  688,   15,  849,  532, 1606, 1663, 1652, 1674, 1588, 1642, 1524, 1460, 1410, 1321, 1237, 1159, 1086, 1018,  955,  896,  840 },
            // Grass
            { 1617, 1078,    0,    0,    0, 1617, 1671, 1722, 1765, 1741, 1707, 1673, 1609, 1515, 1445, 1371, 1296, 1235, 1170, 1108, 1049,  993 },
            { 1602, 1151,    0,    0,    0, 1602, 1658, 1711, 1757, 1735, 1704, 1671, 1610, 1519, 1450, 1379, 1307, 1248, 1185, 1126, 1069, 1015 },
            { 1584,  997,    0,    0,    0, 1584, 1631, 1675, 1711, 1680, 1640, 1599, 1529, 1428, 1350, 1270, 1188, 1120, 1049,  980,  914,  851 },
            { 1367,  978,    0,    0,    0, 1367, 1422, 1473, 1516, 1492, 1459, 1425, 1362, 1269, 1199, 1125, 1051,  990,  926,  865,  806,  750 },
            { 1683, 1223,    0,    0,    0, 1683, 1737, 1788, 1831, 1807, 1773, 1739, 1675, 1582, 1511, 1437, 1362, 1301, 1236, 1175, 1115, 1059 },
            // Asphalt
            { 1784, 1135,    0, 1044,    0, 1784, 1839, 1882, 1867, 1878, 1761, 1653, 1551, 1447, 1367, 1283, 1236, 1188, 1120, 1057,  998,  942 },
            { 1677, 1053,    0,  761,    0, 1677, 1732, 1775, 1760, 1771, 1654, 1546, 1444, 1340, 1260, 1176, 1129, 1081, 1013,  950,  891,  835 },
            { 1836,  957,    0, 1115,    0, 1836, 1878, 1908, 1880, 1878, 1748, 1627, 1513, 1395, 1303, 1205, 1145, 1085, 1004,  927,  855,  787 },
            { 1608,  723,    0,  833,    0, 1608, 1663, 1706, 1691, 1702, 1585, 1477, 1375, 1271, 1191, 1107, 1060, 1012,  944,  881,  822,  766 },
            { 1865, 1116,    0,  764,    0, 1865, 1920, 1963, 1948, 1959, 1842, 1734, 1632, 1528, 1448, 1364, 1317, 1269, 1201, 1138, 1079, 1023 },
            // Glass
            {  174,  306,    0,    0,    0,  134,  120,  234,  290,  351,  419,  444,  360,  250,  183,   90,    0,    0,    0,    0,    0,    0 },
            {  374,  440,    0,  197,    0,  293,  349,  409,  473,  543,  619,  652,  576,  474,  415,  334,  258,  187,  120,   57,    0,    0 },
            {  578,  494,  189,  453,    0,  497,  553,  613,  677,  747,  822,  856,  780,  678,  619,  538,  462,  391,  324,  261,  203,  147 },
            {  126,  281,    0,    0,    0,   45,  101,  161,  225,  295,  370,  404,  328,  226,  167,   86,   10,    0,    0,    0,    0,    0 },
            {  237,  442,    0,  150,    0,  156,  212,  272,  336,  406,  482,  515,  439,  337,  278,  197,  121,   50,    0,    0,    0,    0 },
            // Gravel
            { 1227,  421,    0,  219,    0, 1070, 1126, 1183, 1220, 1217, 1228, 1071, 1013, 1078,  983,  894,  812,  736,  678,  619,  564,  511 },
            { 1223,   91,    0,  171,    0, 1066, 1122, 1179, 1216, 1213, 1224, 1067, 1008, 1074,  978,  889,  808,  732,  674,  615,  560,  507 },
            { 1471,  297,    0,  387,    0, 1314, 1370, 1427, 1464, 1461, 1472, 1315, 1257, 1322, 1227, 1138, 1056,  980,  922,  863,  808,  755 },
            {  907,  295,    0,    0,    0,  751,  807,  864,  901,  898,  909,  752,  693,  759,  663,  574,  492,  417,  359,  300,  244,  191 },
            { 1122,  118,    0,  116,    0,  965, 1021, 1078, 1115, 1112, 1123,  966,  908,  973,  878,  789,  707,  631,  573,  515,  459,  406 },
            // MetalThin
            { 1311,  104,    0,   29,    0, 1311, 1337, 1358, 1220, 1040,  895,  747,  630,  520,  419,  328,  246,  170,  101,   37,    0,    0 },
            { 1316,    0,    0,    0,    0, 1316, 1342, 1363, 1225, 1045,  900,  752,  635,  525,  424,  333,  250,  175,  106,   41,    0,    0 },
            { 1405,    0,    0,  193,    0, 1405, 1431, 1452, 1315, 1135,  989,  841,  724,  614,  513,  422,  340,  265,  195,  131,   71,   15 },
            { 1218,    0,    0,    0,    0, 1218, 1244, 1265, 1128,  948,  802,  654,  537,  427,  326,  235,  153,   78,    8,    0,    0,    0 },
            { 1356,   27,    0,    0,    0, 1356, 1382, 1403, 1265, 1085,  940,  792,  675,  565,  464,  373,  291,  215,  146,   82,   22,    0 },
            // Puddle
            {  405,  445,  159,    0,    0,  405,  457,  506,  544,  575,  596,  532,  560,  568,  565,  499,  441,  373,  305,  242,  183,  127 },
            {  359,  261,   92,    0,    0,  359,  411,  459,  498,  529,  550,  486,  513,  522,  519,  453,  395,  327,  259,  196,  137,   81 },
            {  533,  357,  291,   95,    0,  533,  585,  633,  672,  703,  724,  660,  687,  696,  693,  627,  569,  501,  433,  370,  311,  255 },
            {  236,  335,    0,    0,    0,  236,  288,  337,  375,  406,  427,  363,  391,  399,  396,  330,  272,  204,  136,   73,   14,    0 },
            {  391,  283,   65,    0,    0,  391,  443,  491,  530,  561,  582,  518,  545,  554,  551,  485,  427,  359,  291,  228,  169,  113 },
            // Slate
            {  652,  831,  372,  949,    0,  652,  706,  748,  783,  807,  813,  792,  747,  679,  602,  556,  502,  432,  365,  303,  244,  189 },
            {  545,  749,   90,  667,    0,  545,  599,  641,  676,  700,  705,  685,  640,  572,  495,  449,  395,  325,  258,  196,  137,   82 },
            {  604,  652,  443, 1020,    0,  604,  658,  701,  737,  762,  768,  749,  705,  637,  562,  516,  463,  393,  328,  266,  178,  154 },
            {  476,  418,  162,  739,    0,  476,  530,  572,  607,  630,  636,  616,  571,  502,  426,  380,  326,  255,  189,  127,   68,   12 },
            {  733,  812,   93,  670,    0,  733,  787,  829,  864,  888,  893,  873,  828,  760,  683,  637,  583,  513,  446,  384,  325,  270 },
            // Tile
            {  462,   43,    0,    0,    0,  462,  498,  480,  364,  330,  245,  120,    0,    0,    0,    0,    0,    0,    0,    0,    0,    0 },
            {  355,    0,    0,    0,    0,  355,  391,  373,  257,  223,  138,   13,    0,    0,    0,    0,    0,    0,    0,    0,    0,    0 },
            {  499,    0,    0,    0,    0,  499,  523,  493,  365,  319,  179,    0,    0,    0,    0,    0,    0,    0,    0,    0,    0,    0 },
            {  412,    0,    0,    0,    0,  412,  440,  414,  291,  248,  137,    0,    0,    0,    0,    0,    0,    0,    0,    0,    0,    0 },
            {  543,   24,    0,    0,    0,  543,  579,  561,  445,  411,  326,  201,   68,    0,    0,    0,    0,    0,    0,    0,    0,    0 },
            // WoodThick
            {  735,  314,  154,  205,    0,  469,  523,  571,  607,  628,  635,  626,  596,  550,  487,  440,  398,  341,  278,  218,  157,  103 },
            {  686,  406,   81,  132,    0,  420,  475,  522,  558,  579,  586,  577,  547,  502,  439,  392,  350,  292,  230,  170,  109,   55 },
            {  430,  226,  243,  230,    0,  164,  218,  266,  302,  323,  330,  321,  291,  245,  182,  135,   93,   36,    0,    0,    0,    0 },
            {  245,  194,   44,   95,    0,    0,   33,   81,  117,  138,  145,  136,  106,   60,    0,    0,    0,    0,    0,    0,    0,    0 },
            {  723,  237,    0,    0,    0,  457,  512,  559,  595,  616,  623,  614,  584,  539,  476,  429,  387,  329,  267,  207,  146,   92 },
            // Swamp
            {  774, 1368,  886,  485,    0,  774,  774,  774,  774,  774,  774,  774,  774,  774,  774,  774,  774,  774,  774,  774,  774,  774 },
            {  728, 1184,  819,  419,    0,  728,  728,  728,  728,  728,  728,  728,  728,  728,  728,  728,  728,  728,  728,  728,  728,  728 },
            {  902, 1280, 1018,  618,    0,  902,  902,  902,  902,  902,  902,  902,  902,  902,  902,  902,  902,  902,  902,  902,  902,  902 },
            {  605, 1258,  650,  249,    0,  605,  605,  605,  605,  605,  605,  605,  605,  605,  605,  605,  605,  605,  605,  605,  605,  605 },
            {  760, 1206,  792,  391,    0,  760,  760,  760,  760,  760,  760,  760,  760,  760,  760,  760,  760,  760,  760,  760,  760,  760 },
            // Garbage
            {  662,    0,    0,  278,    0,  662,  710,  742,  705,  565,  392,  262,  143,   37,    0,    0,    0,    0,    0,    0,    0,    0 },
            {  658,    0,    0,  230,    0,  658,  706,  738,  701,  560,  388,  258,  138,   33,    0,    0,    0,    0,    0,    0,    0,    0 },
            {  906,    0,    0,  446,    0,  906,  954,  986,  949,  809,  636,  506,  387,  281,  185,   97,   16,    0,    0,    0,    0,    0 },
            {  557,    0,    0,   23,    0,  557,  591,  610,  559,  406,  145,    0,    0,    0,    0,    0,    0,    0,    0,    0,    0,    0 },
            {  557,    0,    0,  174,    0,  557,  605,  638,  600,  460,  287,  157,   38,    0,    0,    0,    0,    0,    0,    0,    0,    0 },
            // GarbageMetal
            {    0,   77,    0,    0,    0,  910,  958, 1001, 1040, 1051, 1025, 1008,  975,  911,  871,  814,  750,  696,  636,  574,  515,  460 },
            {  161,  171,    0,    0,    0, 1002, 1053, 1097, 1136, 1146, 1120, 1103, 1070, 1006,  966,  909,  845,  792,  731,  669,  610,  555 },
            {   88,  186,    0,    0,    0, 1081, 1128, 1167, 1202, 1209, 1179, 1157, 1120, 1053, 1008,  948,  879,  822,  757,  691,  628,  569 },
            {    0,  121,    0,    0,    0,  967, 1003, 1046, 1085, 1096, 1070, 1053, 1020,  956,  915,  859,  795,  741,  681,  619,  560,  505 },
            {  118,  214,    0,    0,    0, 1044, 1095, 1139, 1178, 1188, 1162, 1145, 1112, 1048, 1008,  951,  887,  833,  773,  711,  652,  597 },
            // Plastic
            { 2042, 1429,    0,  806,    0, 2042, 2091, 2120, 2105, 2057, 1994, 1900, 1842, 1780, 1714, 1647, 1570, 1499, 1430, 1365, 1304, 1247 },
            { 1935, 1346,    0,  523,    0, 1935, 1984, 2013, 1998, 1950, 1887, 1793, 1735, 1673, 1607, 1540, 1463, 1392, 1323, 1258, 1197, 1140 },
            { 1887, 1250,   66,  877,    0, 1887, 1936, 1965, 1950, 1902, 1839, 1745, 1687, 1625, 1559, 1492, 1415, 1344, 1275, 1210, 1149, 1092 },
            { 1866, 1016,    0,  596,    0, 1866, 1915, 1944, 1929, 1881, 1818, 1724, 1666, 1604, 1538, 1471, 1394, 1323, 1254, 1189, 1128, 1071 },
            { 2123, 1410,    0,  527,    0, 2123, 2172, 2201, 2186, 2138, 2075, 1981, 1923, 1861, 1795, 1728, 1651, 1580, 1511, 1446, 1385, 1328 },
            // WholeGlass
            { 1711,  311,  112,  426,    0, 1711, 1708, 1579, 1410, 1247, 1106,  965,  846,  745,  651,  563,  483,  409,  340,  275,  215,  158 },
            { 1604,  229,    0,  143,    0, 1604, 1601, 1472, 1303, 1140,  999,  858,  739,  638,  544,  456,  376,  302,  233,  168,  108,   51 },
            { 1555,  194,  182,  496,    0, 1555, 1552, 1424, 1254, 1092,  950,  810,  691,  589,  496,  408,  327,  254,  185,  120,   60,    3 },
            { 1534,    0,    0,  215,    0, 1534, 1531, 1403, 1233, 1071,  929,  789,  670,  568,  475,  387,  306,  232,  164,   99,   39,    0 },
            { 1791,  292,    0,  146,    0, 1791, 1788, 1660, 1490, 1328, 1186, 1046,  927,  825,  732,  644,  563,  490,  421,  356,  296,  239 },
            // WoodThin
            {  634,    0,    0,    0,    0,  634,  677,  698,  707,  713,  680,  648,  607,  583,  551,  506,  452,  395,  339,  283,  228,  174 },
            {  586,    0,    0,    0,    0,  586,  629,  649,  659,  664,  632,  600,  558,  535,  503,  457,  404,  346,  290,  235,  180,  125 },
            {  462,    0,    0,    0,    0,  462,  496,  509,  510,  507,  466,  426,  376,  344,  304,  250,  189,  123,   58,    0,    0,    0 },
            {  145,    0,    0,    0,    0,  145,  187,  208,  218,  223,  190,  159,  117,   93,   61,   16,    0,    0,    0,    0,    0,    0 },
            {  623,    0,    0,    0,    0,  623,  666,  686,  696,  701,  668,  637,  595,  572,  540,  494,  441,  383,  327,  272,  217,  162 },
            // Snow
            {  454,  348,    0,   57,    0,  405,  458,  511,  563,  617,  654,  624,  587,  539,  468,  398,  327,  258,  194,  131,   73,   17 },
            {  361,  263,    0,    0,    0,  312,  365,  418,  470,  524,  561,  531,  493,  446,  375,  304,  234,  165,  100,   38,    0,    0 },
            {  698,  562,  196,  296,    0,  649,  702,  755,  807,  861,  898,  868,  831,  783,  712,  642,  571,  502,  438,  375,  317,  261 },
            {  245,  150,    0,    0,    0,  195,  248,  301,  353,  407,  445,  414,  377,  329,  259,  188,  117,   49,    0,    0,    0,    0 },
            {  359,  267,    0,    0,    0,  310,  363,  416,  468,  522,  559,  529,  491,  444,  373,  302,  232,  163,   98,   36,    0,    0 },
        };

        // Difference between the selected brisk and light takes in centi-dB.
        private static readonly ushort[] BriskTakeOffset = new ushort[]
        {
              0,   0,   0,   0,   0, // Concrete
            944, 796, 590, 774, 809, // Metal
              0,   0,   0,   0,   0, // Wood
              0,   0,   0,   0,   0, // Soil
              0,   0,   0,   0,   0, // Grass
              0,   0,   0,   0,   0, // Asphalt
              0,   0,   0,   0,   0, // Glass
              0,   0,   0,   0,   0, // Gravel
              0,   0,   0,   0,   0, // MetalThin
              0,   0,   0,   0,   0, // Puddle
              0,   0,   0,   0,   0, // Slate
              0,   0,   0,   0,   0, // Tile
              0,   0,   0,   0,   0, // WoodThick
              0,   0,   0,   0,   0, // Swamp
              0,   0,   0,   0,   0, // Garbage
            910, 841, 993, 967, 926, // GarbageMetal
              0,   0,   0,   0,   0, // Plastic
              0,   0,   0,   0,   0, // WholeGlass
              0,   0,   0,   0,   0, // WoodThin
              0,   0,   0,   0,   0, // Snow
        };
    }
}
