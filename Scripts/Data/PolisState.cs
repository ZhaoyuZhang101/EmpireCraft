namespace EmpireCraft.Scripts.Data;

// 一个希腊城邦(见 PolisSystem)，存在 KingdomExtraData.polis
public sealed class PolisState
{
    // 盟主：抽盟邦几成(-1 = 没定过)；盟邦：对盟主的怨气(0～100)
    public float tribute = -1f, resent;
    // 谁当家(见 PolisRules)、从何时起、内争几分(0～100)
    public int form;
    public double since = -1d;
    public float strife;
    // 母邦、何时分出来的；上回送人出海建城是何时
    public long mother = -1L;
    public double born = -1d, sailed = -1d;
    // 上回在赛会夺冠
    public double glory = -1d;
}

// 赛会之地，存在那座城的 CityExtraData.festival：办过几届、上回何时、上回谁夺冠、冠军出自哪邦
public sealed class FestivalState
{
    public int count;
    public double last = -1d;
    public string winner = "", home = "";
}
