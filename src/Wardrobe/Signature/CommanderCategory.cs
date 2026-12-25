using EFT.InventoryLogic;

namespace Gfl2.Destroyer
{
    // Virtual item category -> SignatureBook type. Zero keeps the host appearance.
    // Never infer a skin family from a localized name, model path, or template ID.
    internal static class CommanderCategory
    {
        internal static int Resolve(Item item)
        {
            if (Gfl2Cast.Is<Knife>(item) && Gfl2Cast.Is<KnifeTemplate>(item.Template)) return 7;
            return Gfl2Cast.Is<Weapon>(item) && Gfl2Cast.Is<WeaponTemplate>(item.Template, out var template)
                ? FromClass(template.weapClass)
                : 0;
        }

        internal static int FromClass(string value)
        {
            switch (value)
            {
                case "pistol": return 1;
                case "smg": return 2;
                case "marksmanRifle":
                case "sniperRifle": return 3;
                case "assaultCarbine":
                case "assaultRifle": return 4;
                case "machinegun": return 5;
                case "shotgun": return 6;
                default: return 0;
            }
        }
    }
}
