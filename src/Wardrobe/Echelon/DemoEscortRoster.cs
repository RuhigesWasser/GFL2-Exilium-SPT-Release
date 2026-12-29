namespace Gfl2.Destroyer
{
    // The raid controller and equipment builder use the same playable roster.
    internal static class DemoEscortRoster
    {
        internal const int DefaultTier = 3;

        // One preset per sortie. Absent fields in older clients and out-of-range values use the original preset.
        internal static int NormalizeTier(int tier) => tier == 5 ? 5 : DefaultTier;

        internal static (string TacticalClass, string WeaponClass) Lookup(string slug) => slug switch
        {
            "alva" or "andoris" or "cecilia" or "groza" => ("bulwark", "AR"),
            "colphnedoppelgaenger" or "eagletta" or "faye" or "welrod" => ("bulwark", "HG"),
            "helen" or "sabrina" => ("bulwark", "SG"),
            "peri" => ("bulwark", "SMG"),
            "asteria" or "biyoca" or "clukay" or "faelynn" or "koleda" or "mishty" or
            "ots14" or "qiongjiu" or "sharkry" or "soppo" or "tololo" or "voymastina" => ("firepower", "AR"),
            "agent" or "lewis" or "littara" or "peritya" => ("firepower", "MG"),
            "destroyer" or "lotta" => ("firepower", "SG"),
            "papasha" => ("firepower", "SMG"),
            "cheyanne" or "dusevnyj" or "liushih" or "macqiato" or "mosinnagant" or "nemesis" or
            "nemesisgnosis" or "nikketa" => ("sniper", "RF"),
            "centaureissi" or "yoohee" => ("support_medic", "AR"),
            "basti" or "colphne" or "florence" or "ksenia" or "nagant" => ("support_medic", "HG"),
            "balthilde" => ("support_medic", "MG"),
            "loreley" or "springfield" => ("support_medic", "RF"),
            "cheeta" or "suomi" => ("support_medic", "SMG"),
            "daiyan" or "jiangyu" => ("vanguard_assault", "AR"),
            "lind" or "qiuhua" or "vepley" => ("vanguard_assault", "SG"),
            "harpsy" or "lene" or "lenna" or "leva" or "mityl" or "robella" or
            "sakura" or "vector" or "zhaohui" => ("vanguard_assault", "SMG"),
            "charolic" or "igla" or "phaetusa" or "sextans" or "ullrid" => ("vanguard_melee", "BLADE"),
            _ => default
        };
    }
}
