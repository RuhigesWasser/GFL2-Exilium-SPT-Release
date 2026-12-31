using Gfl2.ExiliumProgression.Client;
using UnityEngine;
using UnityEngine.UI;
using static Gfl2.Destroyer.LockerDraw;

namespace Gfl2.Destroyer
{
    internal sealed partial class WardrobePage
    {
        // The selector belongs to the squad header, independent of seat assignment and deployment flags.
        private void BuildDemoTierSelector(RectTransform header)
        {
            var root = Box(header, "DemoSquadTier", 320f, 0f, 226f, 26f);
            V5Label(root, "Label", ExiliumLanguage.Choice("全队等级", "Squad level"), 0f, 0f, 94f, 26f, 12, C(194, 210, 228), TextAnchor.MiddleRight, true);
            var low = MakeTab(3, 104f);
            var high = MakeTab(5, 166f);
            low.Hit.onClick.AddListener(() => SelectTier(3));
            high.Hit.onClick.AddListener(() => SelectTier(5));
            Refresh();

            (Image Panel, Text Label, Button Hit) MakeTab(int tier, float x)
            {
                var tab = Box(root, "Preset" + tier, x, 0f, 60f, 26f);
                var panel = Image(tab, "Plate", 0f, 1f, 60f, 24f, Color.clear);
                var caption = V5Label(tab, "Tier", "Lv." + tier, 1f, 0f, 58f, 26f, 13, Color.white,
                    TextAnchor.MiddleCenter, true, tech: true);
                return (panel, caption, HitButton(tab));
            }

            void Paint((Image Panel, Text Label, Button Hit) tab, bool active)
            {
                tab.Panel.color = active ? AccentBright : C(39, 53, 72);
                tab.Label.color = active ? C(21, 27, 36) : C(203, 217, 235);
            }

            void Refresh()
            {
                bool isHigh = DemoFrame.NormalizeTier(EchelonSettings.Current.DemoTier) == 5;
                Paint(low, !isHigh);
                Paint(high, isHigh);
            }

            void SelectTier(int tier)
            {
                var config = EchelonSettings.Current;
                if (config.DemoTier == tier) return;
                config.DemoTier = tier;
                EchelonSettings.Save();
                Refresh();
                PlayUiSfx(ElmoSfx.PickerTick, .68f);
                EnqueueSystemToast(ExiliumLanguage.Choice("全队等级", "Squad level"), "Lv." + tier + "  /  " + ExiliumLanguage.Choice("下次出击生效", "Next deployment"),
                    ExiliumLanguage.Choice("素体、职业与专武同步切换", "Frames, roles and signature weapons"), "ok");
            }
        }
    }
}
