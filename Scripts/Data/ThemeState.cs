namespace EmpireCraft.Scripts.Data;

// 东罗马的军区与圣像之争(见 ThemeSystem)，记在帝国核心国的 KingdomExtraData.themes；各城的军区深浅记在 CityExtraData.theme
public sealed class ThemeState : InnerRising
{
    // 大地主占几分(0～100)
    public float estate;
    // 设过军区没有；盛过没有；军区衰败，改雇外兵
    public bool founded, peaked, hired;
    // 军区起兵：打的是跟哪一国(核心国或行省)、领头的将军(族谱身份)、几回、上回何时
    public long crown = -1L, general = -1L;
    public int revolts;
    public double revolt_at = -1d;
    // 圣像：眼下禁着没有、禁像惹出的紧张(0～100)、上回下令何时、下令时在位的人
    public bool banned;
    public float strain;
    public double decree_at = -1d;
    public long decree_by = -1L;
}
