using System.Collections.Generic;

namespace EmpireCraft.Scripts.Data;

// 一家大族与一朝的往来(见 GentrySystem.Bonds)：哪年归属、哪年离开，历任中枢、后妃、抄没，和记着的恩怨。
// 朝代按帝国(或独立王国)与皇族认：同一个帝国换了皇族另算一朝，王国换了君主家不另算。离开以后又回来的接着记；王国称了帝，原来那一份接着记
public sealed class GentryBond
{
    public long empire_id = -1L;
    // 独立王国治下的往来(称帝以后 empire_id 也填上)
    public long kingdom_id = -1L;
    // 皇族的始祖宗族(共和、现代国家不分，为 -1)
    public long ruling_clan = -1L;
    // 国名(国亡了还能写出来)
    public string name = "";
    public double since = -1d;
    // 离开或国亡的时间；-1 = 至今
    public double until = -1d;
    // 在中枢任过职的族人(族谱身份)
    public List<long> court = new();
    public int consorts;
    public int seizures;
    // 本朝所封的世爵("清河侯")
    public string peerage = "";
    public List<BondMark> marks = new();

    [Newtonsoft.Json.JsonIgnore]
    public bool Active => until < 0d;
}

// 一笔恩怨：缘由、当时的分量、哪年的。分量随年月淡去(见 GentryBondRules.Fade)
public sealed class BondMark
{
    public string key = "";
    public float value;
    public double at = -1d;
}
