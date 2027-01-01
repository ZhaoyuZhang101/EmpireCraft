namespace EmpireCraft.Scripts.Data;

// 一国的私掠船与海上对手(见 PrivateerSystem)，记在 KingdomExtraData.privateers
public sealed class PrivateerState
{
    // 眼下发着私掠状没有；船几条；和平后不肯收手、当了海盗没有
    public bool licensed, pirates;
    public float ships;
    // 前后抢来多少、上回得罪的是哪一国、何时
    public long haul, victim = -1L;
    public double victim_at = -1d;
    // 争同一处商路的对手、争到几分(0～100)、上回为此开战何时
    public long rival = -1L;
    public float rivalry;
    public double war_at = -1d;
}
