namespace EmpireCraft.Scripts.Data;

// 代代相传的爵位共有的几样。世家的世爵(HousePeerage)记在宗族上，以城为食邑的爵位(CityPeerage)记在城上
public abstract class HeldPeerage
{
    // 封号里的地名(初封时定下，城改了名也不跟着改)
    public string place = "";
    // 自创的封号全名("武安君")，照写不再接爵称；空 = 地名接爵称
    public string style = "";
    // 封号认的是哪块王国法理(封晋王认晋)，与实际给的地无关；-1 没有
    public long title_id = -1L;
    public long empire_id = -1L;
    public double granted_at = -1d;
    // 传到第几代(初封 1)
    public int generation = 1;
}
