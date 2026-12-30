using System.Collections.Generic;

namespace EmpireCraft.Scripts.Data;

// 一支军打过的一场大仗(见 CorpsSystem.Feats)
public sealed class CorpsFeat
{
    // took 破城、held 守住、won 野战得胜、broke 突围
    public string kind = "";
    public string place = "", foe = "";
    public double at;
    // 本方、对面到场多少人；这一仗的分量
    public int men, foes;
    public float score;
}

// 关押着的一批降兵(见 CorpsSystem.Prisoners)，记在关押的那一国上
public sealed class PrisonerLot
{
    // 原属哪国
    public long owner = -1L;
    public string owner_name = "";
    public float men;
    public double since;
    // ransom 等着赎回、labour 充劳役
    public string fate = "";
    public List<LegionPopulationContribution> origins = new List<LegionPopulationContribution>();
}
