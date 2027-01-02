using System.Collections.Generic;

namespace EmpireCraft.Scripts.Data;

// 没有地盘的流军(见 StrayArmies)，随存档；旧档没有就是空的
public sealed class StrayWorld
{
    public List<StrayArmy> armies = new();
}

public sealed class StrayArmy
{
    public long id = -1L;
    // 离营时的军号；整支军(兵员来源、操练、老兵)照原样留着，不归任何国家
    public string name = "";
    public CorpsData corps;
    // 首领的族谱身份
    public long leader = -1L;
    // 原属哪一国、那国的文化；哗变出走的，还是国亡以后不肯降的
    public long former_id = -1L;
    public string former = "", culture;
    public bool mutiny;
    // 首领打的主意(StrayArmyRules.Goal)；灭了故国的是谁、故国的核心国号与王族(图复国的用)
    public int goal;
    public long captor_id = -1L, house = -1L;
    public string former_core = "";
    public double since;
    // 在哪、往哪走(停着时 path 是空的，去处记在 trek)；从第几块起走海路，-1 = 不下海
    public NomadCamp march = new();
    public int sea_from = -1;
    public long purse;
    // 连着几个月没钱粮；上回抢过的城
    public int hungry;
    public long last_city = -1L;
}
