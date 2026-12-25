using System;
using System.IO;
using EFT.UI;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace Gfl2.Destroyer
{
    public sealed partial class DestroyerAppearance
    {
        [HarmonyPatch(typeof(TradingPlayerPanel), "Set")]
        private static class TraderPlayerPortrait
        {
            private static readonly System.Reflection.FieldInfo Preview =
                AccessTools.Field(typeof(global::PlayerIcons.PlayerIconImage), "_pmcPreview");

            [HarmonyPostfix]
            private static void Postfix(global::PlayerIcons.PlayerIconImage ____playerIconImage)
            {
                var plugin = Instance;
                if (plugin == null) return;
                try
                {
                    var image = ____playerIconImage == null ? null : Preview.GetValue(____playerIconImage) as Image;
                    plugin.RefreshTraderPortrait(image);
                }
                catch (Exception ex)
                {
                    plugin.Logger.LogWarning("[TraderPortrait] " + ex.Message);
                }
            }
        }

        private Image traderImage;
        private Sprite traderSprite;
        private Texture2D traderTexture;
        private string traderCard;

        internal static string TraderPortraitPath(WardrobeCatalog source, string choiceId, bool enabled)
        {
            var choice = enabled ? source?.FindPlayable(choiceId) : null;
            if (choice == null) return null;
            var file = Path.Combine(source.Root, "WardrobeUI", "Cards", choice.Character.id + "." + choice.Skin.id + ".png");
            return File.Exists(file) ? file : null;
        }

        private void TraderAppearanceChanged(object sender, EventArgs args)
        {
            if (traderImage != null) RefreshTraderPortrait(traderImage);
            else ReleaseTraderPortrait();
        }

        private void RefreshTraderPortrait(Image image)
        {
            try
            {
                string path = image == null ? null : TraderPortraitPath(catalog, ChoiceId, AppearanceEnabled);
                if (image != traderImage || path != traderCard || traderSprite == null)
                {
                    ReleaseTraderPortrait();
                    traderImage = image;
                    if (path == null) return;
                    traderTexture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                    if (!traderTexture.LoadImage(File.ReadAllBytes(path), true))
                        throw new InvalidDataException("Invalid portrait " + path);
                    traderTexture.wrapMode = TextureWrapMode.Clamp;
                    traderTexture.filterMode = FilterMode.Bilinear;
                    traderSprite = Sprite.Create(traderTexture, new Rect(0, 0, traderTexture.width, traderTexture.height),
                        new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect);
                    traderCard = path;
                    Logger.LogInfo("[TraderPortrait] " + Path.GetFileName(path));
                }
                // EFT asynchronously updates Image.sprite. Keep its original for instant fallback.
                image.overrideSprite = traderSprite;
            }
            catch (Exception ex)
            {
                ReleaseTraderPortrait();
                traderImage = image;
                Logger.LogWarning("[TraderPortrait] Using EFT portrait: " + ex.Message);
            }
        }

        private void ReleaseTraderPortrait()
        {
            if (traderImage != null && traderSprite != null && traderImage.overrideSprite == traderSprite)
                traderImage.overrideSprite = null;
            if (traderSprite != null) UnityEngine.Object.Destroy(traderSprite);
            if (traderTexture != null) UnityEngine.Object.Destroy(traderTexture);
            traderSprite = null;
            traderTexture = null;
            traderCard = null;
            traderImage = null;
        }
    }
}
