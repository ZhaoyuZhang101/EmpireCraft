namespace EmpireCraft.Scripts.UI.Shell;

// 更新说明每条配个图标：说明是随发布来的纯文本，按里头的字眼认，先写的先认，认不出的用书卷
public static class NoteArt
{
    private static readonly (string icon, string[] words)[] Rules =
    {
        ("locomotive", new[] { "卡顿", "帧", "性能", "流畅", "更顺", "lag", "fps", "performance", "stutter" }),
        ("heat_flag", new[] { "崩溃", "闪退", "报错", "crash" }),
        ("palace", new[] { "界面", "窗口", "按钮", "window", "interface", " ui" }),
        ("tablet", new[] { "国史", "世系", "族谱", "年号", "history", "lineage", "era name" }),
        ("swords", new[] { "战争", "开战", "攻城", "军团", "军队", "war", "army", "corps", "siege" }),
        ("envoy", new[] { "外交", "议和", "朝贡", "附庸", "diplomacy", "vassal", "peace" }),
        ("title", new[] { "法理", "宣称", "疆域", "地图", "claim", "title", "map" }),
        ("gentry", new[] { "世家", "宗族", "豪族", "联姻", "clan", "gentry", "marriage" }),
        ("seal", new[] { "谋划", "决议", "诏", "推恩", "decision", "scheme", "edict" }),
        ("hu", new[] { "官", "朝堂", "朝会", "奏", "court", "office" }),
        ("party_affairs", new[] { "派系", "政党", "诉求", "faction", "party" }),
        ("sentencing", new[] { "律法", "量刑", "law" }),
        ("temple", new[] { "宗教", "教廷", "信仰", "religion", "church", "faith" }),
        ("market", new[] { "公司", "商", "市场", "贸易", "company", "market", "trade" }),
        ("cash_coins", new[] { "国库", "税", "财政", "treasury", "tax" }),
        ("flask", new[] { "科技", "tech" }),
        ("city", new[] { "城", "村镇", "建筑", "道路", "city", "cities", "building", "road" }),
        ("crown", new[] { "君主", "皇帝", "继承", "帝国", "ruler", "emperor", "heir", "empire" }),
        ("people", new[] { "人物", "人口", "people", "character" }),
        ("envoy", new[] { "手机", "终端", "phone", "terminal" }),
        ("compass", new[] { "剧本", "编辑器", "scenario", "editor" })
    };

    public static string Icon(string text)
    {
        string lower = (text ?? "").ToLowerInvariant();
        foreach ((string icon, string[] words) in Rules)
        foreach (string word in words)
            if (lower.Contains(word)) return icon;
        return "book";
    }
}
