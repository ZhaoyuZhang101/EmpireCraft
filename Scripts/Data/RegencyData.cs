namespace EmpireCraft.Scripts.Data;

// 西方王国的摄政(见 RegencySystem)，存在 KingdomExtraData.regency
public sealed class RegencyState : InnerRising
{
    public const int Mother = 0, Kin = 1, Lord = 2;
    // 幼主、摄政(都是族谱身份)，摄政是谁家的人
    public long ruler = -1L, regent = -1L;
    public int kind;
    public double since = -1d;
    // 摄政的势力(0～100)；幼主成年以后摄政仍不还政，从何时起(-1 = 没有)
    public float grip;
    public double overdue = -1d;
}
