namespace EmpireCraft.Scripts.Data;

// 大教堂供的圣物(见 RelicSystem)，存在城上
public sealed class RelicState
{
    // 哪一种(文案 relic_kind_N)、名声 0～100、何时到的
    public int kind;
    public float fame;
    public double since = -1d;
    // 其实是假的；被揭穿了
    public bool fake, exposed;
}

// 国王去朝圣(存在国上)：谁、去哪座城、何时动身、来回几个月
public sealed class PilgrimTrip
{
    public long ruler = -1L, city = -1L;
    public double since = -1d;
    public int months;
    // 去的是圣地
    public bool holy;
}

// 市镇里的行会(存在 TownState.guild，见 GuildSystem)
public sealed class GuildState
{
    public const int None = 0, Merchants = 1, Crafts = 2;

    // 商人行会占几分(余下归手艺行会)、哪一边主持市政、学徒的怨气
    public float merchants = 50f, unrest;
    public int council;
    // 哪一家在坐大(宗族编号)、几分、把市镇握在手里没有
    public long house = -1L;
    public float hold;
    public bool ruled;
}
