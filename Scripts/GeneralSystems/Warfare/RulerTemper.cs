using System.Collections.Generic;
using EmpireCraft.Scripts.GameClassExtensions;

namespace EmpireCraft.Scripts.GeneralSystems;

// 君主的性子怎么影响用兵：敢冒多大的险(底线)、看走眼多少(见 GeneralshipRules)。一国一月算一次，换了君主下个月就变
public static class RulerTemper
{
    private static readonly Dictionary<long, (double at, float floor, float error)> Cache = new();

    public static void Reset() => Cache.Clear();

    public static string GradeOf(Kingdom kingdom, PersonView ruler) =>
        RulerTraitSystem.HeroicReign(kingdom) ? "Hero" : RulerQualitySystem.Of(ruler).ToString();

    private static (double at, float floor, float error) Of(Kingdom kingdom)
    {
        double now = World.world.getCurWorldTime();
        if (Cache.TryGetValue(kingdom.id, out var known) && now >= known.at && now - known.at < 5d) return known;
        GeneralshipRules rules = GeneralshipRules.Config;
        PersonView ruler = kingdom.RulerPerson();
        string grade = ruler.Alive ? GradeOf(kingdom, ruler) : "Average";
        bool Has(string trait) => ruler.Alive && ruler.HasTrait(trait);
        // 同一位君主同一年看法不变
        uint mix = unchecked((uint)(ruler.Id * 2654435761L) ^ (uint)Date.getCurrentYear() * 40503u);
        mix ^= mix >> 15;
        mix = unchecked(mix * 2246822519u);
        mix ^= mix >> 13;
        float roll = (mix & 0xFFFF) / 65536f;
        if (Cache.Count > 4096) Cache.Clear();
        return Cache[kingdom.id] = (now, rules.Floor(grade, Has), rules.Misjudge(grade, Has, roll));
    }

    public static float Floor(Kingdom kingdom) => kingdom?.data == null ? GeneralshipRules.Config.floor : Of(kingdom).floor;

    // 他眼里的胜算
    public static float Reads(Kingdom kingdom, float share) => kingdom?.data == null ? share : share + Of(kingdom).error;

    // 觉得打得过。margin：再低这么多才算打不过
    public static bool Dares(Kingdom kingdom, float share, float margin = 0f) => Reads(kingdom, share) >= Floor(kingdom) - margin;
}
