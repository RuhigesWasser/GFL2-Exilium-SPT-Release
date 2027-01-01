using System.Collections.Generic;
using UnityEngine;

namespace Gfl2.MainMenu
{
    internal sealed partial class BridgeSceneStage
    {
        // LookAtIK weights from the model prefabs. Joint axes are measured
        // from this instance's iris geometry, not copied between head rigs.
        private static readonly Dictionary<string, Vector3> LookWeights = new Dictionary<string, Vector3>
        {
            {"AgentSSR01", new Vector3(0.17f, 0.8f, 0.15f)},
            {"AgentSSR0101", new Vector3(0.17f, 0.8f, 0.15f)},
            {"AlvaSSR01", new Vector3(0.5f, 0.5f, 0.15f)},
            {"AlvaSSR0101", new Vector3(0.5f, 0.5f, 0.15f)},
            {"AlvaSSR0102", new Vector3(0.5f, 0.5f, 0.15f)},
            {"AndorisSSR01", new Vector3(0.4f, 0.6f, 0.1f)},
            {"AndorisSSR0101", new Vector3(0.4f, 0.6f, 0.1f)},
            {"AsteriaSSR01", new Vector3(0.17f, 0.8f, 0.15f)},
            {"AsteriaSSR0101", new Vector3(0.17f, 0.8f, 0.15f)},
            {"BalthildeSSR01", new Vector3(0.5f, 0.5f, 0.15f)},
            {"BastiSSR01", new Vector3(0.5f, 0.5f, 0.15f)},
            {"BastiSSR0101", new Vector3(0.17f, 0.6f, 0.1f)},
            {"BiyocaSSR01", new Vector3(0.3f, 0.6f, 0.13f)},
            {"BiyocaSSR0101", new Vector3(0.3f, 0.6f, 0.13f)},
            {"CeciliaSSR01", new Vector3(0.17f, 0.8f, 0.15f)},
            {"CeciliaSSR0101", new Vector3(0.17f, 0.8f, 0.15f)},
            {"CentaureissiSSR01", new Vector3(0.452f, 0.65f, 0.14f)},
            {"CentaureissiSSR0101", new Vector3(0.452f, 0.65f, 0.14f)},
            {"CentaureissiSSR0102", new Vector3(0.452f, 0.65f, 0.14f)},
            {"CharolicSR01", new Vector3(0.53f, 0.7f, 0.1f)},
            {"CharolicSR0101", new Vector3(0.53f, 0.7f, 0.1f)},
            {"CharolicSR0103", new Vector3(0.53f, 0.7f, 0.1f)},
            {"CheetaSR01", new Vector3(0.452f, 0.468f, 0.1f)},
            {"CheetaSR0101", new Vector3(0.452f, 0.468f, 0.1f)},
            {"CheyanneSSR01", new Vector3(0.5f, 0.5f, 0.15f)},
            {"CheyanneSSR0101", new Vector3(0.5f, 0.5f, 0.15f)},
            {"ClukaySSR01", new Vector3(0.35f, 0.7f, 0.15f)},
            {"ClukaySSR0101", new Vector3(0.35f, 0.7f, 0.15f)},
            {"ClukaySSR0102", new Vector3(0.35f, 0.7f, 0.15f)},
            {"ClukaySSR0103", new Vector3(0.35f, 0.7f, 0.15f)},
            {"ClukaySSR0104", new Vector3(0.35f, 0.7f, 0.15f)},
            {"ClukaySSR0105", new Vector3(0.35f, 0.7f, 0.15f)},
            {"ColphneDoppelgaengerSSR01", new Vector3(0.55f, 0.66f, 0.15f)},
            {"ColphneSR01", new Vector3(0.55f, 0.66f, 0.15f)},
            {"ColphneSR0101", new Vector3(0.55f, 0.66f, 0.15f)},
            {"ColphneSR0103", new Vector3(0.55f, 0.66f, 0.15f)},
            {"DaiyanSSR01", new Vector3(0.452f, 0.65f, 0.1f)},
            {"DaiyanSSR0103", new Vector3(0.452f, 0.65f, 0.1f)},
            {"DestroyerSSR01", new Vector3(0.17f, 0.5f, 0.15f)},
            {"DestroyerSSR0101", new Vector3(0.17f, 0.5f, 0.15f)},
            {"DusevnyjSSR01", new Vector3(0.6f, 0.65f, 0.1f)},
            {"DusevnyjSSR0101", new Vector3(0.6f, 0.65f, 0.1f)},
            {"EaglettaSSR01", new Vector3(0.17f, 0.8f, 0.15f)},
            {"EaglettaSSR0101", new Vector3(0.17f, 0.8f, 0.15f)},
            {"FaelynnSSR01", new Vector3(0.197f, 0.803f, 0.15f)},
            {"FaelynnSSR0101", new Vector3(0.197f, 0.803f, 0.15f)},
            {"FayeSSR01", new Vector3(0.5f, 0.6f, 0.12f)},
            {"FayeSSR0101", new Vector3(0.5f, 0.6f, 0.12f)},
            {"FlorenceSSR01", new Vector3(0.5f, 0.7f, 0.15f)},
            {"FlorenceSSR0101", new Vector3(0.5f, 0.7f, 0.15f)},
            {"FlorenceSSR0102", new Vector3(0.5f, 0.7f, 0.15f)},
            {"GrozaSR01", new Vector3(0.18f, 0.68f, 0.08f)},
            {"GrozaSR0101", new Vector3(0.18f, 0.68f, 0.08f)},
            {"GrozaSR0103", new Vector3(0.18f, 0.68f, 0.08f)},
            {"GrozaSR0105", new Vector3(0.18f, 0.68f, 0.08f)},
            {"HarpsySSR01", new Vector3(0.1f, 0.15f, 0.15f)},
            {"HelenSSR01", new Vector3(0.5f, 0.5f, 0.15f)},
            {"HelenSSR0101", new Vector3(0.5f, 0.5f, 0.15f)},
            {"HelenSSR0102", new Vector3(0.5f, 0.5f, 0.15f)},
            {"IglaSSR01", new Vector3(0.17f, 0.8f, 0.15f)},
            {"IglaSSR0101", new Vector3(0.17f, 0.8f, 0.15f)},
            {"JiangyuSSR01", new Vector3(0.55f, 0.7f, 0.15f)},
            {"JiangyuSSR0101", new Vector3(0.55f, 0.7f, 0.15f)},
            {"KoledaSSR01", new Vector3(0.17f, 0.8f, 0.15f)},
            {"KoledaSSR0101", new Vector3(0.17f, 0.8f, 0.15f)},
            {"KseniaSR01", new Vector3(0.58f, 0.5f, 0.1f)},
            {"LeneSSR01", new Vector3(0.4f, 0.6f, 0.15f)},
            {"LeneSSR0101", new Vector3(0.4f, 0.6f, 0.15f)},
            {"LennaSSR01", new Vector3(0.5f, 0.5f, 0.12f)},
            {"LennaSSR0101", new Vector3(0.5f, 0.5f, 0.12f)},
            {"LennaSSR0105", new Vector3(0.5f, 0.5f, 0.12f)},
            {"LevaSSR01", new Vector3(0.5f, 0.5f, 0.07f)},
            {"LevaSSR0101", new Vector3(0.5f, 0.5f, 0.07f)},
            {"LevaSSR0102", new Vector3(0.5f, 0.5f, 0.07f)},
            {"LevaSSR0103", new Vector3(0.5f, 0.5f, 0.07f)},
            {"LewisSSR01", new Vector3(0.5f, 0.5f, 0.15f)},
            {"LewisSSR0101", new Vector3(0.5f, 0.5f, 0.15f)},
            {"LewisSSR0102", new Vector3(0.5f, 0.5f, 0.15f)},
            {"LindSSR01", new Vector3(0.59f, 0.45f, 0.18f)},
            {"LindSSR0101", new Vector3(0.59f, 0.45f, 0.18f)},
            {"LittaraSR01", new Vector3(0.5f, 0.55f, 0.15f)},
            {"LiushihSSR01", new Vector3(0.13f, 0.65f, 0.15f)},
            {"LiushihSSR0101", new Vector3(0.139f, 0.656f, 0.15f)},
            {"LoreleySSR01", new Vector3(0.3f, 0.7f, 0.15f)},
            {"LoreleySSR0101", new Vector3(0.5f, 0.5f, 0.15f)},
            {"LottaSR01", new Vector3(0.5f, 0.6f, 0.12f)},
            {"LottaSR0101", new Vector3(0.5f, 0.6f, 0.12f)},
            {"MacqiatoSSR01", new Vector3(0.6f, 0.571f, 0.127f)},
            {"MacqiatoSSR0101", new Vector3(0.6f, 0.571f, 0.127f)},
            {"MacqiatoSSR0102", new Vector3(0.6f, 0.571f, 0.127f)},
            {"MacqiatoSSR0103", new Vector3(0.6f, 0.571f, 0.127f)},
            {"MishtySSR01", new Vector3(0.65f, 0.55f, 0.15f)},
            {"MitylSSR01", new Vector3(0.2f, 0.8f, 0.1f)},
            {"MitylSSR0101", new Vector3(0.2f, 0.8f, 0.1f)},
            {"MosinnagantSSR01", new Vector3(0.5f, 0.55f, 0.129f)},
            {"MosinnagantSSR0101", new Vector3(0.5f, 0.55f, 0.129f)},
            {"NagantSR01", new Vector3(0.452f, 0.6f, 0.1f)},
            {"NagantSR0101", new Vector3(0.452f, 0.6f, 0.1f)},
            {"NemesisGnosisSSR01", new Vector3(0.452f, 0.6f, 0.113f)},
            {"NemesisSR01", new Vector3(0.452f, 0.6f, 0.113f)},
            {"NemesisSR0103", new Vector3(0.452f, 0.6f, 0.113f)},
            {"NemesisSR0104", new Vector3(0.452f, 0.6f, 0.113f)},
            {"NemesisSR0105", new Vector3(0.452f, 0.6f, 0.113f)},
            {"NikketaSSR01", new Vector3(0.35f, 0.8f, 0.1f)},
            {"NikketaSSR0101", new Vector3(0.35f, 0.8f, 0.1f)},
            {"NikketaSSR0102", new Vector3(0.35f, 0.8f, 0.1f)},
            {"NikketaSSR0103", new Vector3(0.35f, 0.8f, 0.1f)},
            {"OTs14SSR01", new Vector3(0.137f, 0.877f, 0.1f)},
            {"OTs14SSR0101", new Vector3(0.3f, 0.6f, 0.1f)},
            {"OTs14SSR0102", new Vector3(0.137f, 0.7f, 0.1f)},
            {"PapashaSSR01", new Vector3(0.38f, 0.7f, 0.11f)},
            {"PeriSSR01", new Vector3(0.45f, 0.75f, 0.13f)},
            {"PeriSSR0101", new Vector3(0.45f, 0.75f, 0.13f)},
            {"PerityaSSR01", new Vector3(0.5f, 0.53f, 0.11f)},
            {"PerityaSSR0101", new Vector3(0.5f, 0.53f, 0.11f)},
            {"PerityaSSR0102", new Vector3(0.5f, 0.53f, 0.11f)},
            {"PhaetusaSSR01", new Vector3(0.5f, 0.5f, 0.15f)},
            {"PhaetusaSSR0101", new Vector3(0.5f, 0.5f, 0.15f)},
            {"QiongjiuSSR01", new Vector3(0.2f, 0.7f, 0.1f)},
            {"QiongjiuSSR0101", new Vector3(0.2f, 0.7f, 0.1f)},
            {"QiuhuaSSR01", new Vector3(0.5f, 0.72f, 0.1f)},
            {"QiuhuaSSR0101", new Vector3(0.5f, 0.72f, 0.1f)},
            {"QiuhuaSSR0102", new Vector3(0.5f, 0.72f, 0.1f)},
            {"QiuhuaSSR0103", new Vector3(0.5f, 0.72f, 0.1f)},
            {"RobellaSSR01", new Vector3(0.7f, 0.4f, 0.1f)},
            {"RobellaSSR0101", new Vector3(0.7f, 0.4f, 0.1f)},
            {"RobellaSSR0102", new Vector3(0.4f, 0.6f, 0.1f)},
            {"SabrinaSSR01", new Vector3(0.452f, 0.6f, 0.1f)},
            {"SabrinaSSR0101", new Vector3(0.452f, 0.6f, 0.1f)},
            {"SakuraSSR01", new Vector3(0.5f, 0.5f, 0.15f)},
            {"SakuraSSR0101", new Vector3(0.5f, 0.5f, 0.15f)},
            {"SextansSSR01", new Vector3(0.1f, 0.85f, 0.1f)},
            {"SextansSSR0101", new Vector3(0.1f, 0.85f, 0.1f)},
            {"SharkrySR01", new Vector3(0.452f, 0.6f, 0.14f)},
            {"SharkrySR0101", new Vector3(0.452f, 0.6f, 0.14f)},
            {"SharkrySR0102", new Vector3(0.452f, 0.6f, 0.14f)},
            {"SoppoSSR01", new Vector3(0.2f, 0.8f, 0.1f)},
            {"SoppoSSR0101", new Vector3(0.2f, 0.8f, 0.1f)},
            {"SpringfieldSSR01", new Vector3(0.3f, 0.8f, 0.07f)},
            {"SpringfieldSSR0101", new Vector3(0.3f, 0.8f, 0.07f)},
            {"SpringfieldSSR0102", new Vector3(0.3f, 0.8f, 0.07f)},
            {"SpringfieldSSR0103", new Vector3(0.3f, 0.8f, 0.07f)},
            {"SuomiSSR01", new Vector3(0.5f, 0.6f, 0.1f)},
            {"SuomiSSR0101", new Vector3(0.5f, 0.6f, 0.1f)},
            {"SuomiSSR0102", new Vector3(0.5f, 0.6f, 0.1f)},
            {"TololoSSR01", new Vector3(0.4f, 0.424f, 0.1f)},
            {"TololoSSR0101", new Vector3(0.4f, 0.424f, 0.1f)},
            {"TololoSSR0102", new Vector3(0.4f, 0.424f, 0.1f)},
            {"UllridSSR01", new Vector3(0.46f, 0.62f, 0.13f)},
            {"VectorSSR01", new Vector3(0.3f, 0.8f, 0.15f)},
            {"VectorSSR0101", new Vector3(0.3f, 0.8f, 0.15f)},
            {"VectorSSR0102", new Vector3(0.3f, 0.8f, 0.15f)},
            {"VepleySSR01", new Vector3(0.452f, 0.6f, 0.09f)},
            {"VepleySSR0101", new Vector3(0.452f, 0.6f, 0.09f)},
            {"VepleySSR0102", new Vector3(0.452f, 0.6f, 0.09f)},
            {"VoymastinaSSR01", new Vector3(0.4f, 0.6f, 0.15f)},
            {"VoymastinaSSR0101", new Vector3(0.4f, 0.6f, 0.15f)},
            {"VoymastinaSSR0102", new Vector3(0.4f, 0.6f, 0.15f)},
            {"WelrodSSR01", new Vector3(0.5f, 0.5f, 0.15f)},
            {"WelrodSSR0101", new Vector3(0.5f, 0.5f, 0.15f)},
            {"YooHeeSSR01", new Vector3(0.85f, 0.5f, 0.1f)},
            {"YooHeeSSR0101", new Vector3(0.85f, 0.5f, 0.1f)},
            {"ZhaohuiSSR01", new Vector3(0.55f, 0.5f, 0.08f)},
            {"ZhaohuiSSR0101", new Vector3(0.55f, 0.5f, 0.08f)},
        };

        // Only chains that interfere with a posed arm in the measured deck
        // clips. Constant offsets are in degrees in the shoulder frame.
        private static readonly Dictionary<string, StrandFit[]> StrandFits = new Dictionary<string, StrandFit[]>
        {
            {"AsteriaSSR01", new[] {
                new StrandFit("Hair_RB01", "Hair_RB03", 0.0f, 0.0f),
            }},
            {"AsteriaSSR0101", new[] {
                new StrandFit("Hair_MB06", "Hair_MB08", 0.0f, 0.0f, 0.55f),
            }},
            {"BiyocaSSR0101", new[] {
                new StrandFit("Hair_Jnt22", "Hair_Jnt24", 0.0f, 0.0f),
                new StrandFit("Hair_Jnt26", "Hair_Jnt28", 0.0f, 0.0f),
            }},
            {"CeciliaSSR01", new[] {
                new StrandFit("Hair_R011", "Hair_R015", 0.0f, 0.0f),
            }},
            {"CeciliaSSR0101", new[] {
                new StrandFit("Hair_R011", "Hair_R015", 0.0f, 0.0f),
            }},
            {"CentaureissiSSR01", new[] {
                new StrandFit("Rt_hair_Jnt9", "Rt_hair_Jnt11", 3.5f, 0.0f, 0.95f),
            }},
            {"CentaureissiSSR0102", new[] {
                new StrandFit("Lf_hair_Jnt12", "Lf_hair_Jnt14", 0.0f, 0.0f),
            }},
            {"CharolicSR01", new[] {
                new StrandFit("Charolic_Lf_hair_Jnt7", "Charolic_Lf_hair_Jnt11", 8.0f, 0.0f),
                new StrandFit("Charolic_Rt_hair_Jnt7", "Charolic_Rt_hair_Jnt11", 8.0f, 0.0f),
                new StrandFit("Charolic_Rt_hair_Jnt1", "Charolic_Rt_hair_Jnt5", 0.0f, 0.0f),
            }},
            {"CharolicSR0101", new[] {
                new StrandFit("Charolic_Lf_hair_Jnt7", "Charolic_Lf_hair_Jnt11", 0.0f, 0.0f),
                new StrandFit("Charolic_Rt_hair_Jnt7", "Charolic_Rt_hair_Jnt11", 0.0f, 0.0f),
            }},
            {"CharolicSR0103", new[] {
                new StrandFit("Charolic_Rt_hair_Jnt7", "Charolic_Rt_hair_Jnt11", 0.0f, 0.0f),
                new StrandFit("Charolic_Lf_hair_Jnt7", "Charolic_Lf_hair_Jnt11", 0.0f, 0.0f),
            }},
            {"ClukaySSR0101", new[] {
                new StrandFit("Hair_M01", "Hair_MR04", 1.5f, 0.0f),
            }},
            {"ClukaySSR0102", new[] {
                new StrandFit("Hair_M01", "Hair_MR04", 0.0f, 0.0f),
            }},
            {"ClukaySSR0103", new[] {
                new StrandFit("Hair_M01", "Hair_MR04", 0.5f, 0.0f),
            }},
            {"ClukaySSR0104", new[] {
                new StrandFit("Hair_LB01", "Hair_LB05", 0.0f, 0.0f),
            }},
            {"DaiyanSSR01", new[] {
                new StrandFit("Daiyan_Mid_hair_Jnt1", "Daiyan_Mid_hair_Jnt4", 5.0f, 0.0f, 0.85f),
                new StrandFit("Daiyan_Lf_hair_Jnt1", "Daiyan_Lf_hair_Jnt4", 5.0f, 0.0f, 0.85f),
                new StrandFit("Daiyan_Rt_hair_Jnt1", "Daiyan_Rt_hair_Jnt4", 5.0f, 0.0f, 0.85f),
            }},
            {"DaiyanSSR0103", new[] {
                new StrandFit("Hair_L", "Hair_L3", 0.0f, 0.0f),
                new StrandFit("Hair_M", "Hair_M3", 0.0f, 0.0f),
            }},
            {"DestroyerSSR01", new[] {
                new StrandFit("Hair_LB01", "Hair_LB04", 0.0f, 0.0f),
                new StrandFit("Hair_RB01", "Hair_RB04", 0.0f, 0.0f),
            }},
            {"DestroyerSSR0101", new[] {
                new StrandFit("Hair_RB01", "Hair_RB04", 0.0f, 0.0f),
                new StrandFit("Hair_LB01", "Hair_LB04", 0.0f, 0.0f),
            }},
            {"FlorenceSSR01", new[] {
                new StrandFit("Hair_RF01", "Hair_RF04", 0.0f, 0.0f),
            }},
            {"FlorenceSSR0101", new[] {
                new StrandFit("Hair_RF01", "Hair_RF04", 0.0f, 0.0f),
                new StrandFit("Hair_LF01", "Hair_LF04", 0.0f, 0.0f),
            }},
            {"FlorenceSSR0102", new[] {
                new StrandFit("Hair_LB07", "Hair_LB010", 0.0f, 0.0f),
                new StrandFit("Hair_RB07", "Hair_RB010", 0.0f, 0.0f),
            }},
            {"GrozaSR0105", new[] {
                new StrandFit("HairB_R", "HairB_R3", 1.5f, 0.0f),
                new StrandFit("HairB_L", "HairB_L3", 1.5f, 0.0f),
                new StrandFit("HairF_R", "HairF_R3", 0.0f, 0.0f),
            }},
            {"HarpsySSR01", new[] {
                new StrandFit("Hair_LB01", "Hair_LB04", 0.0f, 0.0f),
                new StrandFit("Hair_RB01", "Hair_RB04", 1.0f, 0.0f),
            }},
            {"IglaSSR01", new[] {
                new StrandFit("Hair_MB01", "Hair_MB06", 0.0f, 0.0f),
            }},
            {"IglaSSR0101", new[] {
                new StrandFit("Hair_MB01", "Hair_MB06", 0.0f, 0.0f),
            }},
            {"JiangyuSSR01", new[] {
                new StrandFit("Rt_hair_Jnt1", "Rt_hair_Jnt5", 0.0f, 0.0f),
            }},
            {"JiangyuSSR0101", new[] {
                new StrandFit("Hair_R09", "Hair_R013", 1.0f, 0.0f),
            }},
            {"KoledaSSR01", new[] {
                new StrandFit("Hair_LB01", "Hair_LB05", 0.0f, 0.0f),
            }},
            {"KoledaSSR0101", new[] {
                new StrandFit("Hair_RB07", "Hair_RB011", 0.0f, 0.0f),
            }},
            {"LeneSSR01", new[] {
                new StrandFit("Hair_LF06", "Hair_LF09", 0.0f, 0.0f),
                new StrandFit("Hair_LF01", "Hair_LF04", 0.0f, 0.0f),
            }},
            {"LeneSSR0101", new[] {
                new StrandFit("Hair_LF01", "Hair_LF04", 0.0f, 0.0f),
                new StrandFit("Hair_LF06", "Hair_LF09", 1.0f, 0.0f),
            }},
            {"LennaSSR01", new[] {
                new StrandFit("Hair_L_A_Jnt", "Hair_L_A_Jnt5", 0.0f, 0.0f),
            }},
            {"LennaSSR0101", new[] {
                new StrandFit("Hair_R_A_Jnt", "Hair_R_A_Jnt5", 0.0f, 0.0f),
            }},
            {"LennaSSR0105", new[] {
                new StrandFit("Hair_L_A_Jnt", "Hair_L_A_Jnt5", 0.0f, 0.0f),
                new StrandFit("Hair_R_A_Jnt", "Hair_R_A_Jnt5", 0.0f, 0.0f),
            }},
            {"LevaSSR01", new[] {
                new StrandFit("Hair_LB01", "Hair_LB05", 0.0f, 0.0f, 0.45f),
            }},
            {"LevaSSR0102", new[] {
                new StrandFit("Hair_LB01", "Hair_LB05", 0.0f, 0.0f, 0.45f),
            }},
            {"LevaSSR0103", new[] {
                new StrandFit("Hair_LB01", "Hair_LB05", 0.0f, 0.0f, 0.45f),
            }},
            {"LewisSSR0102", new[] {
                new StrandFit("Hair_LB03", "Hair_LB06", 0.0f, 0.0f),
            }},
            {"LiushihSSR0101", new[] {
                new StrandFit("Hair_M01", "Hair_M06", 0.0f, 0.0f),
            }},
            {"LoreleySSR0101", new[] {
                new StrandFit("Hair_MB01", "Hair_MB27", 0.0f, 0.0f),
            }},
            {"LottaSR01", new[] {
                new StrandFit("Hair_Lf_Jnt1", "Hair_Lf_Jnt6", 0.0f, 0.0f, 0.65f),
                new StrandFit("Hair_Rt_Jnt1", "Hair_Rt_Jnt6", 0.0f, 0.0f, 0.65f),
            }},
            {"LottaSR0101", new[] {
                new StrandFit("Hair_Lf_Jnt1", "Hair_Lf_Jnt6", 0.0f, 0.0f, 0.45f),
            }},
            {"MacqiatoSSR0101", new[] {
                new StrandFit("Hair_L", "Hair_L3", 0.0f, 0.0f),
            }},
            {"MacqiatoSSR0102", new[] {
                new StrandFit("Hair_L_Bnd", "Hair_L_Bnd3", 0.0f, 0.0f),
            }},
            {"NemesisGnosisSSR01", new[] {
                new StrandFit("Hair_LB01", "Hair_LB06", 0.0f, 0.0f),
            }},
            {"NemesisSR0105", new[] {
                new StrandFit("Nemesis_hair_Jnt7", "Nemesis_hair_Jnt10", 0.0f, 0.0f),
            }},
            {"OTs14SSR01", new[] {
                new StrandFit("BackHair_L01", "BackHair_L05", 0.0f, 0.0f),
            }},
            {"OTs14SSR0101", new[] {
                new StrandFit("Hair_RB01", "Hair_RB05", 0.0f, 0.0f),
            }},
            {"OTs14SSR0102", new[] {
                new StrandFit("Hair_RB01", "Hair_RB05", 1.5f, 0.0f),
                new StrandFit("Hair_LB01", "Hair_LB05", 1.5f, 0.0f),
            }},
            {"PapashaSSR01", new[] {
                new StrandFit("Hair16", "Hair19", 5.0f, 0.0f, 0.95f),
                new StrandFit("Hair11", "Hair14", 5.0f, 0.0f, 0.95f),
            }},
            {"PhaetusaSSR01", new[] {
                new StrandFit("HairFight_LB01", "HairFight_LB05", 0.0f, -11.0f),
            }},
            {"PhaetusaSSR0101", new[] {
                new StrandFit("HairDorm_RB05", "HairDorm_RB08", 0.0f, 0.0f),
                new StrandFit("HairDorm_LB05", "HairDorm_LB08", 1.0f, 0.0f),
            }},
            {"QiongjiuSSR01", new[] {
                new StrandFit("Charolic_Rt_hair_Jnt1", "Charolic_Rt_hair_Jnt4", 0.0f, 0.0f, 0.65f),
                new StrandFit("Charolic_Rt_hair_Jnt7", "Charolic_Rt_hair_Jnt10", 0.0f, 0.0f, 0.65f),
                new StrandFit("Charolic_Lf_hair_Jnt1", "Charolic_Lf_hair_Jnt4", 0.0f, 0.0f, 0.65f),
                new StrandFit("Qiongjiu_Rt_hair_loft_001_jnt_skin", "Qiongjiu_Rt_hair_loft_005_jnt_skin", 0.0f, 0.0f, 0.65f),
                new StrandFit("Charolic_Lf_hair_Jnt7", "Charolic_Lf_hair_Jnt10", 0.0f, 0.0f, 0.65f),
            }},
            {"QiongjiuSSR0101", new[] {
                new StrandFit("Hair_RB01", "Hair_RB04", 0.0f, 0.0f),
            }},
            {"RobellaSSR0101", new[] {
                new StrandFit("Hair_LB01", "Hair_LB07", 0.0f, 0.0f),
            }},
            {"SakuraSSR01", new[] {
                new StrandFit("Bangs_LB01", "Bangs_LB04", 0.0f, 0.0f),
            }},
            {"SakuraSSR0101", new[] {
                new StrandFit("Bangs_RB06", "Bangs_RB09", 0.0f, 0.0f),
                new StrandFit("Bangs_LB01", "Bangs_LB04", 0.0f, 0.0f),
            }},
            {"SharkrySR01", new[] {
                new StrandFit("Sharkry_hair_Jnt24", "Sharkry_hair_Jnt29", 0.0f, 0.0f),
            }},
            {"SharkrySR0101", new[] {
                new StrandFit("hair_Jnt24", "hair_Jnt29", 0.0f, 0.0f),
            }},
            {"SpringfieldSSR01", new[] {
                new StrandFit("Hair_RB01", "Hair_RB05", 0.0f, 0.0f),
            }},
            {"SpringfieldSSR0102", new[] {
                new StrandFit("Hair_LB01", "Hair_LB05", 0.0f, 0.0f),
            }},
            {"SuomiSSR01", new[] {
                new StrandFit("Hair_RB01", "Hair_RB04", 0.0f, 0.0f),
            }},
            {"TololoSSR01", new[] {
                new StrandFit("Charolic_Lf_hair_Jnt7", "Charolic_Lf_hair_Jnt10", 0.0f, 0.0f),
            }},
            {"TololoSSR0101", new[] {
                new StrandFit("Charolic_Lf_hair_Jnt7", "Charolic_Lf_hair_Jnt10", 0.0f, 0.0f, 1.0f),
                new StrandFit("Charolic_Rt_hair_Jnt7", "Charolic_Rt_hair_Jnt10", 0.0f, 0.0f, 1.0f),
                new StrandFit("Charolic_Rt_hair_Jnt1", "Charolic_Rt_hair_Jnt4", 0.0f, 0.0f, 1.0f),
                new StrandFit("Charolic_Lf_hair_Jnt1", "Charolic_Lf_hair_Jnt4", 0.0f, 0.0f, 1.0f),
            }},
            {"VoymastinaSSR0102", new[] {
                new StrandFit("Hair_MB01", "Hair_LB04", 0.0f, 0.0f),
            }},
            {"YooHeeSSR01", new[] {
                new StrandFit("Hair_L_001", "Hair_L_004", 0.0f, 0.0f),
            }},
            {"YooHeeSSR0101", new[] {
                new StrandFit("Hair_L_001", "Hair_L_004", 0.0f, 0.0f),
                new StrandFit("Hair_L", "Hair_L4", 0.0f, 0.0f),
                new StrandFit("Hair_R", "Hair_R4", 0.0f, 0.0f),
                new StrandFit("Hair_R_001", "Hair_R_004", 0.0f, 0.0f),
            }},
        };
    }
}
