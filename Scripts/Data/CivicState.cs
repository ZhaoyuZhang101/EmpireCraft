namespace EmpireCraft.Scripts.Data;

// 罗马一系的公民权、凯旋与竞技(见 CivicSystem)，记在帝国核心国(没有帝国的记在本国)的 KingdomExtraData.civic
public sealed class CivicState : InnerRising
{
    // 盟友等公民权等出来的怨气(0～100)；打过几回同盟战争；在打的是跟哪一国(核心国或行省)
    public float anger;
    public int wars;
    public long crown = -1L;
    // 都城的欢悦(0～100，凯旋、竞技)；上回办凯旋的将军(族谱身份)、何时
    public float joy;
    public long triumphator = -1L;
    public double triumph_at = -1d;
}

// 一座城的公民权
public sealed class CivicTown
{
    // 归哪一国管时定的(换了主人重定)；几等(见 CivicRules)；到这一等是何时
    public long realm = -1L;
    public int rank;
    public double since = -1d;
}
