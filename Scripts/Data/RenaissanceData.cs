using System.Collections.Generic;

namespace EmpireCraft.Scripts.Data;

// 文艺复兴与赞助(见 RenaissanceSystem)，随存档；旧档没有就是还没起
public sealed class RenaissanceWorld
{
    // 何时、从哪座城起的(-1 = 还没起)；古典之都陷落、学者西奔是何时
    public double began_at = -1d, exile_at = -1d;
    public long city_id = -1L;
    public long next_id;
    // 各城的文风，0 到 1
    public Dictionary<long, float> cities = new();
    public List<ArtMaster> masters = new();
    public List<ArtWork> works = new();
}

// 受供养的名家：人在族谱里，这里只记他在哪座城、做哪一行
public sealed class ArtMaster
{
    public const int Painter = 0, Sculptor = 1, Architect = 2, Scholar = 3, Poet = 4, Kinds = 5;

    public long person_id = -1L, city_id = -1L;
    public int kind;
    public double since = -1d;
}

public sealed class ArtWork
{
    public long id;
    public int kind;
    public bool great;
    public string name = "", author = "", patron = "";
    // 同一行当三种样式里的哪一种、作者与出资人(族谱编号；市政会、富室出钱的没有)；-1 = 早先的存档没记，样式按名字认(见 RenaissanceSystem.FormOf)
    public int form = -1;
    public long author_id = -1L, patron_id = -1L;
    // 现藏哪座城；从哪座城掳来的(-1 = 本地所作)
    public long city_id = -1L, from_city = -1L;
    public double at = -1d;

    // 房子搬不走
    [Newtonsoft.Json.JsonIgnore] public bool Movable => kind != ArtMaster.Architect;
}
