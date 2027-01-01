namespace EmpireCraft.Scripts.Data;

// 一国两派教会的对立(见 ConfessionSystem)，存在 KingdomExtraData.confession
public sealed class ConfessionState : InnerRising
{
    // 另一派是哪支教会；对立几分(0～100)
    public long faith = -1L;
    public float heat;
    // 打过几回、上回何时收场
    public int wars;
    public double ended = -1d;
    // 上回看时是不是宽容的(变了就是下令或撤令)；领头的是谁(族谱身份)
    public bool tolerant;
    public long leader = -1L;
}
