namespace EmpireCraft.Scripts.Data;

// 城堡(见 CastleSystem)：钉在地图上的一格，随所在的城易主；城丢了照样守
public sealed class CastleData
{
    public int id;
    public int x, y;
    // 1 木堡、2 石堡、3 大堡
    public int level = 1;
    // 筑在哪座城的地上；上回看时那座城归谁
    public long city_id = -1L, owner_id = -1L;
    // 立在山头上(名字、画法用)；没得国王准许私筑的；同城第几座
    public bool hill, unlicensed;
    public int order;
    public double built_at = -1d;
    // 拆毁的时间(-1 = 完好)
    public double ruined_at = -1d;

    // 城已失守、堡还在守：还守着的一国(-1 = 没有这回事)，剩多少守军、多少个月的粮
    public long holder_id = -1L;
    public float garrison, stores;
    // 守将：平时跟着城主换，城丢了就停在那位
    public string keeper = "";
    // 对方留在堡外的兵：哪一国、从哪支军分出来的、多少人、围了几个月
    public long watcher_id = -1L, watch_corps = -1L;
    public float watch;
    public int siege_months;

    public bool ShouldSerializeholder_id() => holder_id >= 0;
    public bool ShouldSerializegarrison() => holder_id >= 0;
    public bool ShouldSerializestores() => holder_id >= 0;
    public bool ShouldSerializewatcher_id() => watcher_id >= 0;
    public bool ShouldSerializewatch_corps() => watch_corps >= 0;
    public bool ShouldSerializewatch() => watch > 0f;
    public bool ShouldSerializesiege_months() => siege_months > 0;
}
