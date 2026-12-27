namespace EmpireCraft.Scripts.Data;

// 近代帝国(见 ModernEmpires)：哪一种、何时称帝、旧王室、二元的另一国。旧档没有这一份，照空的读
public class ModernEmpireState
{
    // 0 不是、1 公民投票称帝、2 诸邦推举、3 王朝帝国(二元)
    public int kind;
    public double since = -1d;
    // 称帝时的都城：丢了就退位
    public long seat_city = -1L;
    // 称帝以前被废的王室；二元帝国的皇室
    public long old_house = -1L;
    public long house = -1L;
    // 二元的另一国(平起平坐的王国)
    public long partner = -1L;
    // 称帝后大败过几回、处理过的最近一回大败
    public int defeats;
    public double defeat_seen = -1d;
    // 上回公民投票没通过的时间
    public double vote_failed_at = -1d;
    // 同一国从前称过几回帝、已经亡了；最近那一回的国号(代数用，见 Empire.AssignWesternOrdinal)
    public int past_reigns;
    public string past_name = "";
    public bool ended;
}
