using System.Collections.Generic;

namespace EmpireCraft.Scripts.Data;

// 国旗(见 KingdomFlagSystem、Scripts/GeneralSystems/Flags)：每国一份，存在 KingdomExtraData.flag_state 里，随存档保存；
// 没有国旗的国家为空，第一次挂旗时补出来
public sealed class FlagState
{
    // 当前王朝(王族编号)：换了王朝古代旗整面重抽、五德相生推一位；-1 = 还没记
    public long dynasty = -1L;
    // 君主改纯数据的国里认改朝用的本国宗族编号(原版不再记王族，见 KingdomFlagSystem.SpecOf)；-1 = 还没按宗族记过
    public long house = -1L;
    // 五德：0 木 1 火 2 土 3 金 4 水；-1 = 还没定(立国按国定)
    public int virtue = -1;
    // 与同文化别国的旗撞了时往后错开的号(本王朝定下就不再变)
    public int shift;
    // 旗帜沿革(国史条目里列)：每换一面旗记一条，至多留 FlagHistoryCap 条
    public List<FlagEntry> history;
}

// 一面旗：按这组参数能重画出同一面旗(见 FlagSpec)，外加何时挂上、因何而换
public sealed class FlagEntry
{
    public double at = -1d;
    public string reason = "";   // founded dynasty transition modern ideology rename
    public string civ = "";
    public int stage;
    public long realm, dynasty;
    public string name = "", ideology = "";
    public int virtue, shift;
}
