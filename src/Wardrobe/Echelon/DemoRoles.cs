namespace Gfl2.Destroyer
{
    internal static class DemoRoles
    {
        internal static EchelonRole Resolve(EchelonMemberState member) =>
            EchelonOrders.RoleFromProfile(Lookup(member?.CharacterSlug).TacticalClass);

        // Keep the weapon family separate from the role. Rifle medics stay medics.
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
            "krolik" or "charolic" or "igla" or "phaetusa" or "sextans" or "ullrid" => ("vanguard_melee", "BLADE"),
            _ => default
        };
    }
}
