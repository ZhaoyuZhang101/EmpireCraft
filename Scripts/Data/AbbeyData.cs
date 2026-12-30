namespace EmpireCraft.Scripts.Data;

// 修道院与大学(见 AbbeySystem)：钉在地图上的一格，随所在的城易主
public sealed class AbbeyData
{
    public const int Small = 1, Great = 2, School = 3;

    public int id;
    public int x, y;
    public int kind = Small;
    public long city_id = -1L;
    public double built_at = -1d;
    // 被王室没收改作庄园的时间、上回遭劫的时间(-1 = 没有)
    public double seized_at = -1d, plundered_at = -1d;

    public bool ShouldSerializeseized_at() => seized_at >= 0d;
    public bool ShouldSerializeplundered_at() => plundered_at >= 0d;
}
