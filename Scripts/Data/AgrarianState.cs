namespace EmpireCraft.Scripts.Data;

// 罗马一系的土地之争(见 AgrarianSystem)，记在帝国核心国(没有帝国的记在本国)的 KingdomExtraData.agrarian
public sealed class AgrarianState
{
    // 大地产占几分、平民怨气(0～100)；是不是已改募无地者当兵
    public float estate, anger;
    public bool enlisted;
    // 上回有人提公地改革是何时；为此丧命的几人
    public double reform_at = -1d;
    public int martyrs;
    // 老兵等授田从何时起(-1 = 没有)；替朝廷给了田的将军(族谱身份)、何时
    public double due = -1d, patron_at = -1d;
    public long patron = -1L;
    // 奴隶起义：上回何时、正打的那一场、一共几回
    public double slave_at = -1d;
    public long slave_war = -1L;
    public int slave_wars;
}
