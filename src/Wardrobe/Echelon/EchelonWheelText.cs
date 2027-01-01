namespace Gfl2.Destroyer;

// Translate only when drawing or announcing an order. Preserve the original labels and action IDs.
internal static class EchelonWheelText
{
    // Display names are presentation-only. The raw nickname is still used for
    // orders, voice routing, revival matching and persistence.
    internal static string Member(EchelonMemberState member, string name = null)
    {
        string raw = string.IsNullOrWhiteSpace(name) ? member.Nickname : name;
        if (string.IsNullOrWhiteSpace(raw) || raw.StartsWith("gfl2.", System.StringComparison.OrdinalIgnoreCase))
            raw = ExiliumLanguage.Choice("战术人形 #", "Doll #") + member.Seat;
        if (!ExiliumLanguage.Active) return raw;
        string label = ExiliumLanguage.Display(raw);
        if (label != raw) return label;
        if (raw.StartsWith("战术人形 #", System.StringComparison.Ordinal)) raw = "Doll #" + member.Seat;
        return string.IsNullOrEmpty(member.DollId) ? raw : ExiliumLanguage.Term("doll/" + member.DollId, raw);
    }

    internal static string Label(string source)
    {
        if (!ExiliumLanguage.Active) return source;
        if (source == "呼叫急救") return "Call Medic";
        return source switch
        {
            "常规全队" => "Squad",
            "尖兵" => "Vanguard",
            "特种" => "Specialists",
            "强制全员" => "All (Override)",
            "防卫" => "Defenders",
            "医疗" => "Medics",
            "跟随 / 集结" => "Regroup",
            "原地驻守" => "Hold Here",
            "定点驻守" => "Hold at Point",
            "突击" => "Assault",
            "集火 / 压制" => "Focus / Suppress",
            "破门 / 投雷" => "Breach / Grenade",
            "周边清理" => "Sweep Nearby",
            "定点清理" => "Sweep Area",
            "呼叫补给" => "Request Supplies",
            "停火" => "Hold Fire",
            "受击还击" => "Return Fire",
            "自由开火" => "Weapons Free",
            "指定架枪点" => "Set Overwatch",
            "护卫架枪队员" => "Guard Sniper",
            "定点优先攻击" => "Priority Zone",
            "狙击优先攻击" => "Sniper Priority",
            "拉烟掩护" => "Smoke Screen",
            "定点架枪" => "Overwatch",
            _ => source
        };
    }
}
