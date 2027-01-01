namespace EmpireCraft.Scripts.Data;

// 一国通行的法典(见 JusticeSystem)，存在 KingdomExtraData.law_code
public sealed class LawCode
{
    // 谁编的(族谱身份、名字)、何时编成；从哪国抄来的(-1 = 自己编的)
    public long maker = -1L;
    public string maker_name = "";
    public double since = -1d;
    public long from = -1L;
}

// 正在编的
public sealed class LawDraft
{
    public long ruler = -1L;
    public double since = -1d;
}
