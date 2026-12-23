namespace EmpireCraft.Scripts.Data;

// 一统之功今年记了多少(见 UnifyMerit)：哪一年、会战与破城已消的积弊、已加的正统；carry 是不满一点的正统零头
public sealed class UnifyMeritState
{
    public int year = -1;
    public float strain, mandate, carry;
    // 转移矛盾(见 UnificationSystem.Diversion)：上次为此定策的时间、打的是哪一国
    public double divert_at = -1d;
    public long divert_target = -1L;
}
