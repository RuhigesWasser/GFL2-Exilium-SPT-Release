namespace Gfl2.Destroyer
{
    // Translate only when drawing or announcing an order. Preserve the original labels and action IDs.
    internal static class EchelonWheelText
    {
        internal static string Label(string source)
        {
            if (!ExiliumLanguage.Active) return source;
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
                "呼叫急救" => "Request Aid",
                _ => ExiliumLanguage.Display(source)
            };
        }
    }
}
