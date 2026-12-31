namespace Gfl2.Destroyer {
    internal static class DemoRoles {
        internal static EchelonRole Resolve(EchelonMemberState member) {
            switch (member?.CharacterSlug) {
                case "agent": return EchelonOrders.RoleFromProfile("firepower");
                case "alva": return EchelonOrders.RoleFromProfile("bulwark");
                case "andoris": return EchelonOrders.RoleFromProfile("bulwark");
                case "asteria": return EchelonOrders.RoleFromProfile("firepower");
                case "balthilde": return EchelonOrders.RoleFromProfile("support_medic");
                case "basti": return EchelonOrders.RoleFromProfile("support_medic");
                case "biyoca": return EchelonOrders.RoleFromProfile("firepower");
                case "cecilia": return EchelonOrders.RoleFromProfile("bulwark");
                case "centaureissi": return EchelonOrders.RoleFromProfile("support_medic");
                case "krolik":
                case "charolic": return EchelonOrders.RoleFromProfile("vanguard_melee");
                case "cheeta": return EchelonOrders.RoleFromProfile("support_medic");
                case "cheyanne": return EchelonOrders.RoleFromProfile("sniper");
                case "clukay": return EchelonOrders.RoleFromProfile("firepower");
                case "colphne": return EchelonOrders.RoleFromProfile("support_medic");
                case "colphnedoppelgaenger": return EchelonOrders.RoleFromProfile("bulwark");
                case "daiyan": return EchelonOrders.RoleFromProfile("vanguard_assault");
                case "destroyer": return EchelonOrders.RoleFromProfile("firepower");
                case "dusevnyj": return EchelonOrders.RoleFromProfile("sniper");
                case "eagletta": return EchelonOrders.RoleFromProfile("bulwark");
                case "faelynn": return EchelonOrders.RoleFromProfile("firepower");
                case "faye": return EchelonOrders.RoleFromProfile("bulwark");
                case "florence": return EchelonOrders.RoleFromProfile("support_medic");
                case "groza": return EchelonOrders.RoleFromProfile("bulwark");
                case "harpsy": return EchelonOrders.RoleFromProfile("vanguard_assault");
                case "helen": return EchelonOrders.RoleFromProfile("bulwark");
                case "igla": return EchelonOrders.RoleFromProfile("vanguard_melee");
                case "jiangyu": return EchelonOrders.RoleFromProfile("vanguard_assault");
                case "koleda": return EchelonOrders.RoleFromProfile("firepower");
                case "ksenia": return EchelonOrders.RoleFromProfile("support_medic");
                case "lene": return EchelonOrders.RoleFromProfile("vanguard_assault");
                case "lenna": return EchelonOrders.RoleFromProfile("vanguard_assault");
                case "leva": return EchelonOrders.RoleFromProfile("vanguard_assault");
                case "lewis": return EchelonOrders.RoleFromProfile("firepower");
                case "lind": return EchelonOrders.RoleFromProfile("vanguard_assault");
                case "littara": return EchelonOrders.RoleFromProfile("firepower");
                case "liushih": return EchelonOrders.RoleFromProfile("sniper");
                case "loreley": return EchelonOrders.RoleFromProfile("support_medic");
                case "lotta": return EchelonOrders.RoleFromProfile("firepower");
                case "macqiato": return EchelonOrders.RoleFromProfile("sniper");
                case "mishty": return EchelonOrders.RoleFromProfile("firepower");
                case "mityl": return EchelonOrders.RoleFromProfile("vanguard_assault");
                case "mosinnagant": return EchelonOrders.RoleFromProfile("sniper");
                case "nagant": return EchelonOrders.RoleFromProfile("support_medic");
                case "nemesis": return EchelonOrders.RoleFromProfile("sniper");
                case "nemesisgnosis": return EchelonOrders.RoleFromProfile("sniper");
                case "nikketa": return EchelonOrders.RoleFromProfile("sniper");
                case "ots14": return EchelonOrders.RoleFromProfile("firepower");
                case "papasha": return EchelonOrders.RoleFromProfile("firepower");
                case "peri": return EchelonOrders.RoleFromProfile("bulwark");
                case "peritya": return EchelonOrders.RoleFromProfile("firepower");
                case "phaetusa": return EchelonOrders.RoleFromProfile("vanguard_melee");
                case "qiongjiu": return EchelonOrders.RoleFromProfile("firepower");
                case "qiuhua": return EchelonOrders.RoleFromProfile("vanguard_assault");
                case "robella": return EchelonOrders.RoleFromProfile("vanguard_assault");
                case "sabrina": return EchelonOrders.RoleFromProfile("bulwark");
                case "sakura": return EchelonOrders.RoleFromProfile("vanguard_assault");
                case "sextans": return EchelonOrders.RoleFromProfile("vanguard_melee");
                case "sharkry": return EchelonOrders.RoleFromProfile("firepower");
                case "soppo": return EchelonOrders.RoleFromProfile("firepower");
                case "springfield": return EchelonOrders.RoleFromProfile("support_medic");
                case "suomi": return EchelonOrders.RoleFromProfile("support_medic");
                case "tololo": return EchelonOrders.RoleFromProfile("firepower");
                case "ullrid": return EchelonOrders.RoleFromProfile("vanguard_melee");
                case "vector": return EchelonOrders.RoleFromProfile("vanguard_assault");
                case "vepley": return EchelonOrders.RoleFromProfile("vanguard_assault");
                case "voymastina": return EchelonOrders.RoleFromProfile("firepower");
                case "welrod": return EchelonOrders.RoleFromProfile("bulwark");
                case "yoohee": return EchelonOrders.RoleFromProfile("support_medic");
                case "zhaohui": return EchelonOrders.RoleFromProfile("vanguard_assault");
                default: return EchelonRole.Unknown;
            }
        }
    }
}
