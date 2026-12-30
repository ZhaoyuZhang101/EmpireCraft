using System;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 直接改军团(军事页，用户 2026-12-23 定)：补员、补给、士气一键补满，兵数、战力增益随意填，凭空增派一支军。不花国库，不抽人口。
//   · 改过兵数的、增派的军记 fixed_size：满编就是填的数，不随军制兵额增减、不因人口养不起放归，照手动组建的军可以解散；
//   · 改的原是军制里的军：它占着的军镇兵额记在 held_legions 上，军镇不另征一支补它的缺(见 Mobilize)；
//   · 凭空来的兵不记来源：退伍不还人口，也不算进"人口养得出多少兵"(见 FromPeople)；军饷照发。
public static partial class CorpsSystem
{
    public const float FreeMenMost = 5000000f;
    // 战力增益(成数)：-0.9 ~ +9
    public const float MightLeast = -0.9f, MightMost = 9f;

    // 战力增益的倍数(见 FrontSystem.Effective)
    public static float MightFactor(CorpsData corps) => 1f + (corps?.might ?? 0f);

    // 算人口养得出多少兵时，这支军有多少人是从人口里征的
    private static float FromPeople(CorpsData corps) => !corps.fixed_size ? Mathf.Max(0f, corps.strength)
        : Mathf.Min(Mathf.Max(0f, corps.strength), LegionPopulationRules.Total(corps.population));

    // 补满：缺多少补多少，分出去的先遣军算在本军名下
    public static bool FillMen(Kingdom kingdom, CorpsData corps)
    {
        float missing = Deficit(kingdom, corps);
        if (missing < 1f) return false;
        corps.strength += missing;
        NoteRefill(corps);
        CityPopulationSystem.InvalidateHouseholdCaches();
        return true;
    }

    public static void FillSupply(CorpsData corps)
    {
        corps.supply = 1f;
        corps.rations = 1f;
        corps.larder = RationRules.Config.larder_months;
    }

    public static void FillMorale(CorpsData corps) => corps.org = 100f;

    // 改兵数：满编、现有兵力都定成这个数。减下来的照退伍办(有来源的还回人口)
    public static bool SetMen(Kingdom kingdom, CorpsData corps, double men)
    {
        if (kingdom?.data == null || corps == null || men < 1d) return false;
        float wanted = Mathf.Min(FreeMenMost, Mathf.Round((float)Math.Min(men, FreeMenMost)));
        if (corps.strength > wanted) Demobilize(kingdom, corps, corps.strength - wanted);
        corps.strength = corps.full = wanted;
        // 义军打完就散、骑士团与佣兵自己养、先遣军要并回原军：只改数，不改它们的规矩
        if (!corps.militia && corps.order_id < 0 && corps.parent_id < 0) Fix(corps);
        CityPopulationSystem.InvalidateHouseholdCaches();
        return true;
    }

    private static void Fix(CorpsData corps)
    {
        if (!corps.manual) corps.held_legions = Mathf.Max(0, corps.legions);
        corps.manual = true;
        corps.fixed_size = true;
    }

    // percent：连老兵经验在内一共加几成，+50 就是战力加五成(老兵经验照旧涨落)
    public static void SetMight(CorpsData corps, double percent)
    {
        if (corps != null) corps.might = Mathf.Clamp((1f + (float)(percent / 100d)) / CorpsVeterancy.CombatFactor(corps) - 1f, MightLeast, MightMost);
    }

    // 增派：在这座城当场成军，不花钱、不抽人口、不占手动组建的名额
    public static CorpsData Reinforcements(Kingdom kingdom, City home, double men, double mightPercent)
    {
        if (!Enabled || kingdom?.data == null || kingdom.isRekt() || home?.data == null || home.isRekt() || home.kingdom != kingdom || men < 1d) return null;
        float people = Mathf.Min(FreeMenMost, Mathf.Round((float)Math.Min(men, FreeMenMost)));
        CorpsData corps = Assemble(kingdom, home, Mathf.Clamp(Mathf.RoundToInt(people / CityPopulationSystem.PeoplePerLegion), 1, LegionsPerCorps), people,
            World.world.getCurWorldTime(), manual: true);
        corps.fixed_size = true;
        corps.strength = people;
        SetMight(corps, mightPercent);
        Enroll(kingdom, corps);
        CityPopulationSystem.InvalidateHouseholdCaches();
        FrontSystem.Log(kingdom, string.Format(LM.Get("corps_log_manual_raised"), Name(corps), home.GetCityName(), ShortStrength(corps.strength)));
        return corps;
    }

    // 两支并成一支：增益按人头摊，有一支兵数是定死的就还是定死的，占着的军镇兵额也并过去(见 Rejoin)
    private static void BlendFree(CorpsData into, CorpsData part)
    {
        float total = into.strength + part.strength;
        if (total > 0f) into.might = (into.might * into.strength + part.might * part.strength) / total;
        if (!part.fixed_size || !into.manual) return;
        into.fixed_size = true;
        into.held_legions += part.held_legions;
    }

    // 改过兵数的军还占着军镇的兵额：从各军镇的兵额里扣掉
    private static void DeductHeld(global::System.Collections.Generic.List<CorpsData> list, global::System.Collections.Generic.Dictionary<City, int> posts)
    {
        foreach (CorpsData corps in list.Where(corps => corps.held_legions > 0))
            if (World.world.cities.get(corps.home_city_id) is City home && posts.TryGetValue(home, out int slots))
                posts[home] = Mathf.Max(0, slots - corps.held_legions);
    }
}
