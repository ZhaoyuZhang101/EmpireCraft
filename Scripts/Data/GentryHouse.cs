using System.Collections.Generic;
using EmpireCraft.Scripts.GeneralSystems.Succession;

namespace EmpireCraft.Scripts.Data;

// 一家世家的家事(见 GentrySystem.House)：历代宗子与世爵。同源各支共一份，记在挂世家之名的那一支，换了支整份移交
public sealed class GentryHouse
{
    public List<HouseHead> heads = new();
    public HousePeerage peerage;
}

// 一代宗子(世系表上的一格)
public sealed class HouseHead
{
    // 族谱身份与名字(谱上的人清掉以后还能写出名字)
    public long identity = -1L;
    public string name = "";
    public HeirWay way = HeirWay.Founder;
    // 哪年当上宗子(-1 = 立谱以前的先人，照族谱补的)
    public double since = -1d;
    // 所持世爵("清河侯"；没有为空)
    public string peerage = "";
}

// 世爵：一家一爵，由当代宗子持有
public sealed class HousePeerage : HeldPeerage
{
    // 等次：公、侯、伯各分上下，1 ~ 6(见 GentryHouseRules)；初封的等次
    public int step = 6;
    public int first_step = 6;
    // 独立王国所封的(empire_id 为 -1)；那一国称了帝就转记到帝国名下
    public long kingdom_id = -1L;
    // 王爵：在公之上，承袭不降等(step 记 1，降一等就是公)
    public bool king;
    // 特旨封的(见 GentrySystem.Decree)：封号、爵级、法理以这份为准，有没有地都一样
    public bool decreed;
    // 国公的封号用国名，原来的地名记在这里，降到侯伯换回去；空 = 封号就是地名(见 GentrySystem.FitPlace)
    public string county = "";
    // 世袭罔替：承袭不降等
    public bool perpetual;
    // 衍圣公(先师之后奉祀，见 GentrySystem.Sage)：世袭罔替，易代不降封、异族入主照封、不论罪夺爵
    public bool sage;
    // 宗子不受异族之封，那一朝从族中另立的衍圣公(见 GentrySystem.Sage)
    public bool puppet;
    // 受的是哪一家皇族之封(同一帝国换了皇族也要重新册封)；上回祭先师的时刻
    public long royal_clan = -1L;
    public double last_rite = -1d;
    // 已除的爵：除爵的时间与缘由(extinct 绝嗣、faded 降尽、crime 夺爵、dynasty 改朝)；空 = 现行
    public double ended_at = -1d;
    public string ended_reason = "";
}
