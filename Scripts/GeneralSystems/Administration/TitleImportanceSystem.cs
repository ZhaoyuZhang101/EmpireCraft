using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 法理重要度与同系法理(用户 2026-12-13 "亲疏意味着国王能去攻打另一个亲近法理的国家, 然后称帝的时候选的国号也是按照同系法理里面
// 最核心的一个法理来""多个亲近的法理之中存在法理优先级 或者说重要度")。
// 重要度 0~100，会变(用户 2026-12-13 "这个重要度可以变化的, 也可以有固定开关 但是你得帮我想想怎么变")。现况三样随时势走，底蕴一年年攒：
//   · 人口 0~30：跟全图各法理的平均人口比，两倍给满——战乱、灾荒、迁徙把人口掏空了就跌；
//   · 帝都 0~20：帝国法理的首府在这里；
//   · 居中 0~20：同系的邻居多(四个给满)，大家都跟它亲；
//   · 底蕴 0~30：做帝国的京师每年加 0.3，正有帝国以它为国号每年加 0.2，做独立之国的国都每年加 0.1；一样都不占的每年减 0.1，
//     攒满的旧都三百年淡尽。剧本开局的京师、国号所出、国都先给一截。
// 地区中心(用户 2026-12-14 转群友"改成地区中心开关，打开以后就一定会围绕这个法理建立省份")：开着的重要度算 100，省名、国号都先取它，
// 两个中心不拼进同一个省(见 ProvinceLayoutSystem.Clash)；省界等下次改划才变。
// 固定：单独一块(importance_pin，只剩地区中心在用，旧存档里手动定的别的数照旧算)，或整个世界(世界法则「法理亲疏固定」：开着时各块停在开的那一刻，同省之谊也不再增减)。
// 同系：亲疏到 Kin 的两块。一国起家的那块(主法理，没有就看国都所在)同系的各块，它可以宣称(见 ClaimsKin)；
// 称帝取号先帝国法理、再起家那块，起家那块是地名或撞名才轮到手里同系法理中最重要的(见 RealmNamingSystem.OwnTitleName)；几块法理拼成的省也由最重要的打头(见 AdministrationReorganizationSystem)
public static class TitleImportanceSystem
{
    public const float Kin = 55f;
    private const float MaxSize = 30f, SeatScore = 20f, MaxCentre = 20f, MaxPrestige = 30f;
    private const float CapitalPerYear = 0.3f, NamePerYear = 0.2f, SeatPerYear = 0.1f, FadePerYear = 0.1f;
    private const float StartCapital = 15f, StartName = 10f, StartSeat = 8f;

    public static bool Fixed => GameLibrary.EmpireCraftWorldLawLibrary.empirecraft_law_fixed_title_weight?.isEnabled() == true;

    public struct Parts
    {
        public float size, seat, centre, prestige, total;
        public bool pinned;
    }

    private static readonly Dictionary<long, Parts> Cache = new();
    private static double _cachedAt = -1d;

    public static void Clear()
    {
        Cache.Clear();
        _cachedAt = -1d;
    }

    public static float Of(KingdomTitle title) => Explain(title).total;

    public static Parts Explain(KingdomTitle title)
    {
        if (title?.data == null || title.isRekt() || World.world == null) return default;
        // 法理变过的先把交界重算，重要度跟着清(见 TitleAffinitySystem.Ensure)
        TitleAffinitySystem.Ensure();
        double now = World.world.getCurWorldTime();
        if (_cachedAt < 0d || now < _cachedAt || Date.getYearsSince(_cachedAt) >= 1)
        {
            Cache.Clear();
            _cachedAt = now;
        }
        if (Cache.TryGetValue(title.id, out Parts parts)) return parts;
        parts.size = MaxSize * Mathf.Clamp01(People(title) / (AveragePeople() * 2f));
        EmpireCore core = EmpireCoreManager.LawfulCoreOf(title);
        if (core != null && EmpireCoreManager.GetRepresentativeCity(core)?.GetTitle() == title) parts.seat = SeatScore;
        parts.centre = MaxCentre * Mathf.Clamp01(TitleAffinitySystem.Neighbours(title).Count(entry => entry.parts.total >= Kin) / 4f);
        parts.prestige = title.data.prestige;
        parts.total = parts.size + parts.seat + parts.centre + parts.prestige;
        if (title.data.importance_pin is float pin)
        {
            parts.pinned = true;
            parts.total = pin;
        }
        else if (Fixed) parts.total = title.data.importance_frozen ??= parts.total;
        else title.data.importance_frozen = null;
        return Cache[title.id] = parts;
    }

    // 各块法理平均人口：一帧里只数一遍(年结一口气算几百块，以前每块都把全图的城重数一遍)
    private static float _average;
    private static int _averageFrame = -1;
    private static object _averageWorld;

    private static float AveragePeople()
    {
        if (_averageFrame == Time.frameCount && ReferenceEquals(_averageWorld, World.world)) return _average;
        _averageFrame = Time.frameCount;
        _averageWorld = World.world;
        List<KingdomTitle> all = ModClass.KINGDOM_TITLE_MANAGER.list.Where(item => item?.data != null && !item.isRekt()).ToList();
        return _average = all.Count == 0 ? 1f : Mathf.Max(1f, all.Average(People));
    }

    private static float People(KingdomTitle title) => title.city_list.Where(city => city?.data != null && !city.isRekt())
        .Sum(city => (float)CityPopulationSystem.GetTotal(city));

    public static void Pin(KingdomTitle title, float? value)
    {
        if (title?.data == null) return;
        title.data.importance_pin = value is float number ? Mathf.Clamp(number, 0f, 100f) : null;
        Cache.Remove(title.id);
    }

    // 它与同系各块按重要度排，头一名打头：拼成的省、称帝的国号先取它(界面只写名次，不写分数)
    public static List<KingdomTitle> Rank(KingdomTitle title) => title?.data == null || title.isRekt() ? new List<KingdomTitle>()
        : TitleAffinitySystem.Neighbours(title).Where(entry => entry.parts.total >= Kin).Select(entry => entry.title).Prepend(title)
            .OrderByDescending(Of).ThenBy(item => item.id).ToList();

    // 「同系 4 块里第 2」
    public static string PlaceText(int count, int place) =>
        count <= 1 ? LM.Get("title_rank_alone") : string.Format(LM.Get("title_rank"), count, place);

    public const float CentreScore = 100f;

    public static bool IsCentre(KingdomTitle title) => title?.data?.importance_pin >= CentreScore;

    public static void SetCentre(KingdomTitle title, bool on) => Pin(title, on ? CentreScore : null);

    // 一国起家的那块法理：主法理，没有就看国都所在
    public static KingdomTitle Origin(Kingdom kingdom)
    {
        if (kingdom?.data == null || kingdom.isRekt()) return null;
        KingdomTitle title = kingdom.GetMainTitle();
        if (title == null || title.isRekt()) title = kingdom.capital?.GetTitle();
        return title?.data == null || title.isRekt() ? null : title;
    }

    // 据有起家的那块，就可以宣称跟它同系的。西方之国的宣称只认血缘、旧领地，不走这里(见 WesternRealm)
    public static bool ClaimsKin(Kingdom realm, KingdomTitle title)
    {
        if (title?.data == null || title.isRekt() || WesternRealm.Applies(realm)) return false;
        KingdomTitle origin = Origin(realm);
        // 先收自家：起家的那块还没据有(握首府或占过半)就谈不上同系的；自家那块照原来的规矩争(见 TitleClaims)
        if (origin == null || origin == title || !WarGoalSystem.HoldsTitle(realm, origin)) return false;
        return TitleAffinitySystem.Of(origin, title) >= Kin;
    }

    // 手里的同系法理，最重要的在前(起家的那块总在里面)
    public static List<KingdomTitle> HeldKin(Kingdom kingdom)
    {
        KingdomTitle origin = Origin(kingdom);
        if (origin == null) return new List<KingdomTitle>();
        Kingdom realm = FrontSystem.Realm(kingdom) ?? kingdom;
        return TitleAffinitySystem.Neighbours(origin).Where(entry => entry.parts.total >= Kin && WarGoalSystem.HoldsTitle(realm, entry.title))
            .Select(entry => entry.title).Prepend(origin).OrderByDescending(Of).ToList();
    }

    // 年结(见 TitleAffinitySystem.TryYearlyScan)：京师、国都所在的长底蕴
    public static void Yearly(int years)
    {
        (HashSet<KingdomTitle> capitals, HashSet<KingdomTitle> seats, HashSet<KingdomTitle> names) = Seats();
        foreach (KingdomTitle title in ModClass.KINGDOM_TITLE_MANAGER.list.ToList())
        {
            if (title?.data == null || title.isRekt()) continue;
            float change = (capitals.Contains(title) ? CapitalPerYear : seats.Contains(title) ? SeatPerYear : 0f) +
                           (names.Contains(title) ? NamePerYear : 0f);
            if (change <= 0f) change = -FadePerYear;
            title.data.prestige = Mathf.Clamp(title.data.prestige + change * years, 0f, MaxPrestige);
        }
        Clear();
    }

    // 剧本开局
    public static void Seed()
    {
        (HashSet<KingdomTitle> capitals, HashSet<KingdomTitle> seats, HashSet<KingdomTitle> names) = Seats();
        foreach (KingdomTitle title in seats) title.data.prestige = Mathf.Max(title.data.prestige, StartSeat);
        foreach (KingdomTitle title in capitals) title.data.prestige = Mathf.Max(title.data.prestige, StartCapital);
        foreach (KingdomTitle title in names) title.data.prestige = Mathf.Min(MaxPrestige, title.data.prestige + StartName);
        Clear();
    }

    // 各帝国的京师、独立之国的国都、正被用作国号的各块
    private static (HashSet<KingdomTitle> capitals, HashSet<KingdomTitle> seats, HashSet<KingdomTitle> names) Seats()
    {
        var names = new HashSet<KingdomTitle>();
        var capitals = new HashSet<KingdomTitle>();
        var seats = new HashSet<KingdomTitle>();
        foreach (Kingdom kingdom in World.world.kingdoms.list)
        {
            if (kingdom?.data == null || kingdom.isRekt() || kingdom.wild) continue;
            if (kingdom.capital?.GetTitle() is not { } title || title.isRekt()) continue;
            if (kingdom.IsEmpire())
            {
                capitals.Add(title);
                string name = EmpireCoreManager.NormalizeCoreName(kingdom.GetEmpire()?.GetEmpireName());
                if (string.IsNullOrWhiteSpace(name)) continue;
                // 同名的法理不止一块(外邦碰巧同名)时只认近的
                KingdomTitle named = ModClass.KINGDOM_TITLE_MANAGER.list
                    .Where(item => item?.data != null && !item.isRekt() && EmpireCoreManager.NormalizeCoreName(item.data.name) == name && item.title_capital != null)
                    .OrderBy(item => Toolbox.DistVec2Float(item.title_capital.city_center, kingdom.capital.city_center)).FirstOrDefault();
                if (named != null) names.Add(named);
            }
            else if (FrontSystem.Realm(kingdom) == kingdom) seats.Add(title);
        }
        return (capitals, seats, names);
    }
}
