using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;

namespace EmpireCraft.Scripts.GeneralSystems;

// 西方王国自家人打的仗(王位之争、贵族起兵)共用的几步：开战、看占了几成城、收场时把城收回本国
internal static class InnerWar
{
    // 正在开这种仗(HolyRomanSystem.ContainedWar：不拉姻亲、不扩附庸、不升级；帮谁的邻国由各系统自己拉进来)
    public static bool Declaring { get; private set; }

    private static bool Alive(City city) => city?.data != null && !city.isRekt();
    private static IEnumerable<City> Cities(IEnumerable<long> ids) => ids.Select(id => id < 0L ? null : World.world.cities.get(id)).Where(Alive);

    // 还在打的那一场；没有、打完了都是空
    public static War Of(long id) => id < 0L ? null : World.world.wars.get(id) is { } war && war.data != null && !war.hasEnded() ? war : null;

    public static War Start(Kingdom rebel, Kingdom crown, EmpireWarType type, string name)
    {
        War war;
        Declaring = true;
        try
        {
            war = World.world.diplomacy.startWar(rebel, crown, WarTypeLibrary.normal);
            if (war?.data != null) war.SetEmpireWarType(type);
        }
        finally
        {
            Declaring = false;
        }
        if (war?.data == null) return null;
        war.data.name = name;
        return war;
    }

    // 起兵的一边握着开头时本国几成的城
    public static float Held(ICollection<long> cities, Kingdom realm, War war) => cities.Count == 0 ? 0f :
        Cities(cities).Count(city => city.kingdom == realm || war != null && war._list_attackers.Contains(city.kingdom)) / (float)cities.Count;

    // 开头时是本国的城、眼下在他那边手里的，收回本国；own：那一国是起兵时自立的，整个并回来
    public static void Return(IEnumerable<long> cities, Kingdom crown, Kingdom realm, War war, bool own)
    {
        var side = new HashSet<Kingdom>();
        if (realm != null) side.Add(realm);
        if (war?.data != null) side.UnionWith(war._list_attackers.Where(member => member != null));
        side.Remove(crown);
        foreach (City city in Cities(cities).ToList())
            if (side.Contains(city.kingdom)) city.joinAnotherKingdom(crown);
        if (!own || realm == null) return;
        foreach (City city in realm.cities.ToList())
            if (Alive(city) && city.kingdom == realm) city.joinAnotherKingdom(crown);
    }
}
