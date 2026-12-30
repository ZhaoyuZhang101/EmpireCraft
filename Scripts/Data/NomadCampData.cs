using System.Collections.Generic;

namespace EmpireCraft.Scripts.Data;

// 游牧转场(见 NomadCampSystem)：牙帐、草场消耗、旧营，随存档保存；旧档没有这一项，读档后各汗国下个月自己立起牙帐
public sealed class NomadCampWorld
{
    public Dictionary<long, NomadCamp> camps = new();
    // 地块 → 啃掉几成(1~100)；没啃过的不记
    public Dictionary<int, int> wear = new();
    public List<NomadRuin> ruins = new();
    // 留部：国 → 哪年留下的(见 NomadCampSystem.Remnant)；旧档没有
    public Dictionary<long, NomadRemnant> remnants = new();
}

// 一国的牙帐
public sealed class NomadCamp
{
    public long kingdom_id = -1L;
    // 冬营、夏营、牙帐现在所在(地块编号)
    public int winter = -1, summer = -1, zone = -1;
    // 牙帐管得到几块远(按国土大小，每月算)
    public float circle;
    // 正按哪一季扎营：0 = 还没定，1 = 冬，2 = 夏
    public int season;
    // 转场、西迁走的路(一串地块)与走到第几块、那是什么时候；停着时路是空的
    public List<int> path = new();
    public float at;
    public double at_time = -1d;
    // 散在牙帐四周放牧的几群
    public List<int> flocks = new();
    // 上回牙帐遭袭：时间、谁干的；-1 = 没有
    public double struck_at = -1d;
    public long struck_by = -1L;
    // 压力大、又打不过邻国，熬了几年
    public float strain;
    // 上回举国迁走的时间；-1 = 没有
    public double trek_at = -1d;
    public NomadTrek trek;
}

// 举国迁徙的一程
public sealed class NomadTrek
{
    // 去夺的城；-1 = 去空地立新城，那块地记在 zone_id
    public long city_id = -1L;
    public int zone_id = -1;
    public float men;
    public int tries;
    // 一个月走几块；0 = 按游牧的走法(见 NomadCampRules.trek_speed)
    public float speed;
    // 逼走他们的那一国
    public long rival_id = -1L;
}

// 留部：举国迁走以后，没走的老弱守着旧地自成的一部
public sealed class NomadRemnant
{
    public double at;
    // 留下时起的国名；几十年后缓过来，还叫这个名字的改回本地叫法
    public string name = "";
}

// 废营：迁走以后旧地上留的痕迹
public sealed class NomadRuin
{
    public int zone = -1;
    public double at;
    public string name = "";
}
