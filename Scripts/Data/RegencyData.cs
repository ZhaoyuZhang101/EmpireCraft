using System.Collections.Generic;

namespace EmpireCraft.Scripts.Data;

// 西方王国的摄政(见 RegencySystem)，存在 KingdomExtraData.regency
public sealed class RegencyState
{
    public const int Mother = 0, Kin = 1, Lord = 2;
    // 幼主、摄政(都是族谱身份)，摄政是谁家的人
    public long ruler = -1L, regent = -1L;
    public int kind;
    public double since = -1d;
    // 摄政的势力(0～100)；幼主成年以后摄政仍不还政，从何时起(-1 = 没有)
    public float grip;
    public double overdue = -1d;
    // 摄政起兵：自立的那一国、哪场仗、分出的胜负(-1 = 没分)、开打时本国的城、都城、开头占几成
    public long realm = -1L, war = -1L, capital = -1L;
    public int verdict = -1;
    public float start_held;
    public List<long> cities;
}
