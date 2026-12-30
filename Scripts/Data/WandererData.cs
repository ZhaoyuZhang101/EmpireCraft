using System.Collections.Generic;

namespace EmpireCraft.Scripts.Data;

// 蛮族迁徙与同盟军(见 WandererSystem)，随存档；旧档没有就是空的
public sealed class WandererWorld
{
    public Dictionary<long, WandererPeople> peoples = new();
}

// 一个部族：在旧地熬着、走在路上、受安置当同盟军、自成一国
public sealed class WandererPeople
{
    public const int Home = 0, March = 1, Federate = 2, Free = 3;

    public long kingdom_id = -1L;
    public int state;
    // 熬了多少；上回动身或分出来的时候，-1 = 没有
    public float strain;
    public double moved_at = -1d;
    // 走在路上：与游牧西迁同一种路线(见 NomadCampSystem.Position)
    public NomadCamp march;
    // 受哪家安置(核心王国)、何时起；积了多少怨、饷欠了几年、上回要地的时候
    public long host_id = -1L;
    public double settled_at = -1d;
    public float grudge;
    public int unpaid;
    public double asked_at = -1d;
    // 迁来以前叫什么文化，随了当地就算完
    public string culture = "";

    public bool ShouldSerializemarch() => march != null;
}
