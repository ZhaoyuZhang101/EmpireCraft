namespace EmpireCraft.Scripts.Data;

// 被俘待赎的贵族(见 ChivalrySystem)，存在本国的 KingdomExtraData.noble_captives
public sealed class NobleCaptive
{
    // 谁(族谱身份)、名字、在哪国手里、关在哪座城、擒他的是谁(族谱身份)、他自己的城(没有为 -1)
    public long person = -1L, holder = -1L, held_at = -1L, victor = -1L, home = -1L;
    public string name = "";
    public double since = -1d;
    // 赎金应付、已付；久赎不回，家里已经另立了当家人
    public long due, paid;
    public bool replaced;
}
