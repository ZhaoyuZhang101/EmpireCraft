using System.Collections.Generic;

namespace EmpireCraft.Scripts.Data;

// 国旗(见 KingdomFlagSystem、Scripts/GeneralSystems/Flags)：每国一份，存在 KingdomExtraData.flag_state 里，随存档保存；
// 没有国旗的国家为空，第一次挂旗时补出来
public sealed class FlagState
{
    // 旗帜的王朝种子，已有存档保留旧编号。确认改朝后才更新。
    public long dynasty = -1L;
    // 执政世系的始祖宗族编号；旧档也可能直接保存了支派编号。
    public long house = -1L;
    // 五德：0 木 1 火 2 土 3 金 4 水；-1 = 还没定(立国按国定)
    public int virtue = -1;
    // 与同文化别国的旗撞了时往后错开的号(本王朝定下就不再变)
    public int shift;
    // 亲手改过的(旗帜与颜色窗口，见 FlagSpec)：纹样种子、旗面三色；-1 = 照抽出来的。旧档没有这几项，读进来就是 -1
    public long charge = -1L;
    public int colorA = -1, colorB = -1, colorC = -1, colorD = -1;
    public bool ShouldSerializecharge() => charge >= 0;
    public bool ShouldSerializecolorA() => colorA >= 0;
    public bool ShouldSerializecolorB() => colorB >= 0;
    public bool ShouldSerializecolorC() => colorC >= 0;
    public bool ShouldSerializecolorD() => colorD >= 0;
    // 自制的旗(见 FlagDesign)：有就挂它，上面几项规则参数先搁着；空 = 照规则
    public FlagDesign custom;
    public bool ShouldSerializecustom() => custom != null;
    // 从旗库里挂出来的(见 FlagShelf.Issue)：issued_ideology 空 = 按文化挂的，不空 = 这个理念执政才挂；issued_for 上回判时的执政理念，空引用 = 还没判过
    public FlagDesign issued;
    public string issued_ideology = "", issued_for;
    // 给执政理念的旗让位的那面亲手做的旗，下台换回来
    public FlagDesign kept;
    // 亲手选了「照规则」：有 issued 也不挂
    public bool plain;
    public bool ShouldSerializeissued() => issued != null;
    public bool ShouldSerializeissued_ideology() => !string.IsNullOrEmpty(issued_ideology);
    public bool ShouldSerializeissued_for() => issued_for != null;
    public bool ShouldSerializekept() => kept != null;
    public bool ShouldSerializeplain() => plain;

    // 眼下挂的自制旗：亲手做的在先，其次旗库挂出来的；空 = 照规则
    [Newtonsoft.Json.JsonIgnore] public FlagDesign Own => custom ?? (plain ? null : issued);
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
    public long charge = -1L;
    public int colorA = -1, colorB = -1, colorC = -1, colorD = -1;
    public bool ShouldSerializecharge() => charge >= 0;
    public bool ShouldSerializecolorA() => colorA >= 0;
    public bool ShouldSerializecolorB() => colorB >= 0;
    public bool ShouldSerializecolorC() => colorC >= 0;
    public bool ShouldSerializecolorD() => colorD >= 0;
    // 那时挂的是自制的旗
    public FlagDesign custom;
    public bool ShouldSerializecustom() => custom != null;

    public FlagEntry Copy() => (FlagEntry)MemberwiseClone();
}

// 某年起有几座城(王国的历年城数，见 NationAnnals.YearlyMarks)
public sealed class CityMark
{
    public double at;
    public int n;
}
