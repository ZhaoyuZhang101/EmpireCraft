using System.Collections.Generic;

namespace EmpireCraft.Scripts.Data;

// 异端与宗教裁判(见 HeresySystem)，随存档；旧档没有就是空的
public sealed class HeresyWorld
{
    public long next_id;
    public List<HeresyMovement> movements = new();
    // 各国(帝国按中央)拿什么主意，键是国
    public Dictionary<long, HeresyRealm> realms = new();
}

// 一支异端：不另立教会，只记各城信众占几成
public sealed class HeresyMovement
{
    public const int Active = 0, Stamped = 1, Reformed = 2;

    public long id;
    public string name = "";
    // 从哪个教会里生出来、起于哪座城
    public long religion_id = -1L, city_id = -1L;
    public double began_at = -1d, ended_at = -1d;
    public int end;
    public Dictionary<long, float> cities = new();
}

public sealed class HeresyRealm
{
    public const int None = 0, Trial = 1, Shelter = 2;

    public int stance;
    public double since = -1d;
    // 境内最后一年还有异端是什么时候；下旨定的，若干年内不自行更改
    public double seen_at = -1d, decreed_at = -1d;
}
