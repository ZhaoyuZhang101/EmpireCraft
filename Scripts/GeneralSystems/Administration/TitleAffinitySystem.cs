using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 法理亲疏(用户 2026-12-13 "要不给法理加一个相近关系的数值"、"玩家可以固定亲疏值 这样就不用调法理了 只需要一套法理就可以模拟整个历史时代")：
// 相邻两块王国法理 0~100 分，分省、改划、新得的地归哪个省都看它(见 ProvinceLayoutSystem)，法理自己的范围、归属不动。
//   · 地理 0~40：接壤越长越亲，走大河、山地的那截折价，隔着高原外缘的减半，隔着长城的算 0；
//   · 文化 0~15：法理文化相同给满，同一族类给一半；
//   · 帝国法理 0~15：主属同一个给满，兼属沾边给一半；
//   · 同省之谊 0~30：在同一个省里每十年加 3，分开后每二十年减 1。剧本开局就同省的直接给满。
// 界面不写分数，只写它管出来的结果(用户 2026-12-14 转群友"根本不知道什么对应什么")：同系、可同省、不相干三档，见 Bond。
// 固定了的照固定的数算，不随别的变。同省之谊、固定值存在编号小的那块法理上(见 KingdomTitleData)
public static class TitleAffinitySystem
{
    public const float MaxGeography = 40f, MaxCulture = 15f, MaxCore = 15f, MaxHistory = 30f;
    private const float FullContact = 0.25f, BarrierCut = 0.6f, PlateauCut = 0.5f;
    private const float BondPerYear = 0.3f, FadePerYear = 0.05f;
    // 一块法理在本省的城占它全部城的三成以上，才算这个省的
    private const float InProvince = 0.3f;

    public struct Parts
    {
        public float geography, culture, core, history, total;
        public bool pinned, adjacent;
    }

    // 两块法理交界几段、其中几段隔着大河山地；各法理与别的法理的交界共几段
    private static Dictionary<(long, long), (int edges, int blocked)> Contacts = new();
    private static Dictionary<long, int> Borders = new();
    private static readonly Dictionary<(long, long), Parts> Cache = new();
    private static double _builtAt = -1d, _lastScan = -1d;
    // 法理的城、所属帝国法理、兼属、文化或暂停时的城界变过几回；算交界那时是几回、无人区是第几版
    private static int _changes, _builtChanges, _builtWild;
    private static float _builtReal;
    // 没人看着时，变了也至多隔这么久(真实秒)才重算，免得世界里法理一动就扫全图
    private const float QuietSeconds = 5f;

    public static void ResetWorldState()
    {
        _cursor = -1;
        Contacts.Clear();
        Borders.Clear();
        Cache.Clear();
        _builtAt = _lastScan = -1d;
        TitleImportanceSystem.Clear();
    }

    private static (long, long) Key(long a, long b) => a < b ? (a, b) : (b, a);
    private static bool Usable(KingdomTitle title) => title?.data != null && !title.isRekt();

    // 法理变了(见 CityExtension.SetTitle、EmpireCore.AddTitle、DeJureShareSystem、CultureService)。以前满一年才重算，
    // 新建、改划的法理当年看不到亲疏，暂停着设计法理时一直不变(用户 2026-12-14 转群友)
    public static void Touch() => _changes++;

    private static bool Stale => _changes != _builtChanges || WildernessSystem.Version != _builtWild;

    // 界面读之前调：变过就当场重算，暂停着也一样
    public static void Fresh()
    {
        if (Stale) _builtAt = -1d;
    }

    // 交界表过期了：平时先照旧表答，新表在后台每帧摊一点重算(见 Tick)，算完整张换上——以前谁先问到谁当场把全图
    // 两万来块地扫一遍，一次 16~33 毫秒，法理、无人区一有变动隔五秒就来一回。头一回建表、界面催着要、暂停着的当场算
    internal static void Ensure()
    {
        double now = World.world.getCurWorldTime();
        bool usable = _builtAt >= 0d && now >= _builtAt;
        if (usable && Date.getYearsSince(_builtAt) < 1 &&
            !(Stale && Mathf.Abs(Time.realtimeSinceStartup - _builtReal) >= QuietSeconds)) return;
        if (usable && !Config.paused)
        {
            if (_cursor < 0) Begin();
            return;
        }
        Begin();
        Scan(double.PositiveInfinity);
    }

    private const double SliceMs = 1d;
    private const int CheckEvery = 32;
    private static Dictionary<(long, long), (int edges, int blocked)> _nextContacts = new();
    private static Dictionary<long, int> _nextBorders = new();
    // 扫到第几块地，-1 为没在重算
    private static int _cursor = -1, _beginChanges, _beginWild;

    public static bool Rebuilding => _cursor >= 0;

    // 每帧一小片(见 ModClass.Update)
    public static void Tick()
    {
        if (_cursor >= 0 && World.world?.zone_calculator?.zones != null) Scan(SliceMs);
    }

    private static void Begin()
    {
        _cursor = 0;
        _beginChanges = _changes;
        _beginWild = WildernessSystem.Version;
        _nextContacts.Clear();
        _nextBorders.Clear();
    }

    private static void Scan(double budget)
    {
        var watch = global::System.Diagnostics.Stopwatch.StartNew();
        var zones = World.world.zone_calculator.zones;
        for (; _cursor < zones.Count; _cursor++)
        {
            if (_cursor % CheckEvery == CheckEvery - 1 && watch.Elapsed.TotalMilliseconds >= budget)
            {
                Count(zones[_cursor++]);
                return;
            }
            Count(zones[_cursor]);
        }
        _cursor = -1;
        (Contacts, _nextContacts) = (_nextContacts, Contacts);
        (Borders, _nextBorders) = (_nextBorders, Borders);
        Cache.Clear();
        TitleImportanceSystem.Clear();
        _builtAt = World.world.getCurWorldTime();
        _builtReal = Time.realtimeSinceStartup;
        // 记开扫时的版本：扫的途中又变了的，过几秒再来一遍
        _builtChanges = _beginChanges;
        _builtWild = _beginWild;
    }

    private static void Count(TileZone zone)
    {
        KingdomTitle own = TitleAt(zone);
        if (own == null || zone.neighbours == null) return;
        foreach (TileZone next in zone.neighbours)
        {
            if (next == null || next.id <= zone.id) continue;
            KingdomTitle other = TitleAt(next);
            if (other == null || other == own) continue;
            bool blocked = TerrainSystem.RiverZone(zone) || TerrainSystem.RiverZone(next) || TerrainSystem.Mountainous(zone) ||
                           TerrainSystem.Mountainous(next) || !TerrainSystem.Crossable(zone, next);
            (long, long) key = Key(own.id, other.id);
            _nextContacts.TryGetValue(key, out (int edges, int blocked) contact);
            _nextContacts[key] = (contact.edges + 1, contact.blocked + (blocked ? 1 : 0));
            _nextBorders[own.id] = (_nextBorders.TryGetValue(own.id, out int mine) ? mine : 0) + 1;
            _nextBorders[other.id] = (_nextBorders.TryGetValue(other.id, out int theirs) ? theirs : 0) + 1;
        }
    }

    // 这块地(连同无人区)属于哪块王国法理
    public static KingdomTitle TitleAt(TileZone zone)
    {
        if (zone == null) return null;
        KingdomTitle title = zone.city != null ? zone.city.GetTitle() : WildernessSystem.TitleOf(zone);
        return Usable(title) ? title : null;
    }

    public static float Of(KingdomTitle a, KingdomTitle b) => a == b ? 100f : Explain(a, b).total;

    public static Parts Explain(KingdomTitle a, KingdomTitle b)
    {
        if (!Usable(a) || !Usable(b) || a == b || World.world == null) return default;
        Ensure();
        (long, long) key = Key(a.id, b.id);
        if (Cache.TryGetValue(key, out Parts parts)) return parts;
        if (Contacts.TryGetValue(key, out (int edges, int blocked) contact) &&
            !WorldMap.FrontierWalls.Separates(a.title_capital, b.title_capital, false))
        {
            parts.adjacent = true;
            float shorter = Mathf.Max(1, Mathf.Min(Borders[a.id], Borders[b.id]));
            parts.geography = MaxGeography * Mathf.Clamp01(contact.edges / (shorter * FullContact)) *
                              (1f - BarrierCut * contact.blocked / contact.edges) *
                              (WorldMap.FrontierWalls.Separates(a.title_capital, b.title_capital) ? PlateauCut : 1f);
        }
        string mine = CultureService.GetEffectiveTitleCulture(a), theirs = CultureService.GetEffectiveTitleCulture(b);
        if (CultureService.IsValidCulture(mine) && CultureService.IsValidCulture(theirs))
            parts.culture = string.Equals(mine, theirs, StringComparison.Ordinal) ? MaxCulture
                : CultureService.SameKin(mine, theirs) ? MaxCulture / 2f : 0f;
        EmpireCore coreA = EmpireCoreManager.LawfulCoreOf(a), coreB = EmpireCoreManager.LawfulCoreOf(b);
        if (coreA != null && coreA == coreB) parts.core = MaxCore;
        else
        {
            var all = new HashSet<EmpireCore>(DeJureShareSystem.SharedCores(a));
            if (coreA != null) all.Add(coreA);
            if (coreB != null && all.Contains(coreB) || DeJureShareSystem.SharedCores(b).Any(all.Contains)) parts.core = MaxCore / 2f;
        }
        (KingdomTitle keeper, long other) = Keeper(a, b);
        if (keeper.data.province_bonds != null && keeper.data.province_bonds.TryGetValue(other, out float bond)) parts.history = bond;
        parts.total = parts.geography + parts.culture + parts.core + parts.history;
        if (keeper.data.affinity_pins != null && keeper.data.affinity_pins.TryGetValue(other, out float pin))
        {
            parts.pinned = true;
            parts.total = pin;
        }
        return Cache[key] = parts;
    }

    // 两块能不能直接拼进一个省(与 ProvinceLayoutSystem.Link 一致)：够亲，还得挨着；固定死要同省的不管挨不挨着
    public static bool CanMerge(Parts parts) =>
        parts.total >= ProvinceLayoutSystem.MinMerge && (parts.adjacent || parts.pinned && parts.total >= ProvinceLayoutSystem.PinTogether);

    public static TitleBond Bond(Parts parts) => parts.total >= TitleImportanceSystem.Kin ? TitleBond.Kin : CanMerge(parts) ? TitleBond.Province : TitleBond.Apart;

    // 固定成哪一档用的数：同系的一定同省，不相干的一定不直接拼，可同省的取中间
    public static float PinOf(TitleBond bond) => bond switch
    {
        TitleBond.Kin => ProvinceLayoutSystem.PinTogether,
        TitleBond.Province => Mathf.Round((ProvinceLayoutSystem.MinMerge + TitleImportanceSystem.Kin) / 2f),
        _ => ProvinceLayoutSystem.PinApart
    };

    private static (KingdomTitle keeper, long other) Keeper(KingdomTitle a, KingdomTitle b) => a.id < b.id ? (a, b.id) : (b, a.id);

    // 固定成这个数；value 不给就恢复自己算
    public static void Pin(KingdomTitle a, KingdomTitle b, float? value)
    {
        if (!Usable(a) || !Usable(b) || a == b) return;
        (KingdomTitle keeper, long other) = Keeper(a, b);
        if (value == null) keeper.data.affinity_pins?.Remove(other);
        else (keeper.data.affinity_pins ??= new Dictionary<long, float>())[other] = Mathf.Clamp(value.Value, 0f, 100f);
        Cache.Remove(Key(a.id, b.id));
        TitleImportanceSystem.Clear();
    }

    // 与它相邻的法理(连同固定过数的)，亲的在前
    public static List<(KingdomTitle title, Parts parts)> Neighbours(KingdomTitle title)
    {
        var result = new List<(KingdomTitle title, Parts parts)>();
        if (!Usable(title) || World.world == null) return result;
        Ensure();
        foreach (KingdomTitle other in ModClass.KINGDOM_TITLE_MANAGER.list.ToList())
        {
            if (!Usable(other) || other == title) continue;
            // 不挨着、也没固定过的不用算亲疏(相邻的必在交界表里)
            (KingdomTitle keeper, long entry) = Keeper(title, other);
            if (!Contacts.ContainsKey(Key(title.id, other.id)) && keeper.data.affinity_pins?.ContainsKey(entry) != true) continue;
            Parts parts = Explain(title, other);
            if (parts.adjacent || parts.pinned || Contacts.ContainsKey(Key(title.id, other.id))) result.Add((other, parts));
        }
        return result.OrderByDescending(entry => entry.parts.total).ThenBy(entry => entry.title.id).ToList();
    }

    #region 同省之谊

    // 现在各省各管着哪几块法理
    private static IEnumerable<List<KingdomTitle>> Provinces()
    {
        foreach (Empire empire in ModClass.EMPIRE_MANAGER)
        {
            if (empire?.data == null || empire.isRekt() || empire.IsArchived()) continue;
            foreach (Kingdom member in empire.kingdoms_list.ToArray())
            {
                if (member?.cities == null || member.isRekt() || member == empire.CoreKingdom || !member.IsAdministrativeKingdomType()) continue;
                yield return member.cities.Where(city => city != null && !city.isRekt()).GroupBy(city => city.GetTitle())
                    .Where(group => Usable(group.Key) && group.Count() >= InProvince * Mathf.Max(1, group.Key.city_list.Count))
                    .Select(group => group.Key).ToList();
            }
        }
    }

    private static HashSet<(long, long)> Together()
    {
        var pairs = new HashSet<(long, long)>();
        foreach (List<KingdomTitle> titles in Provinces())
            for (int i = 0; i < titles.Count; i++)
            for (int j = i + 1; j < titles.Count; j++)
                pairs.Add(Key(titles[i].id, titles[j].id));
        return pairs;
    }

    public static void TryYearlyScan()
    {
        if (World.world == null || ModClass.KINGDOM_TITLE_MANAGER == null || ModClass.EMPIRE_MANAGER == null || ModClass.IS_CLEAR) return;
        double now = World.world.getCurWorldTime();
        if (_lastScan < 0d || now < _lastScan)
        {
            _lastScan = now;
            return;
        }
        int years = Date.getYearsSince(_lastScan);
        if (years < 1) return;
        _lastScan = now;
        ProvinceLayoutSystem.SettleExclaves();
        // 法理亲疏固定：同省之谊、底蕴都停在原处(省名照旧跟着最重要的那块)
        if (TitleImportanceSystem.Fixed)
        {
            Cache.Clear();
            TitleImportanceSystem.Clear();
            ProvinceLayoutSystem.RefreshLeads();
            return;
        }
        HashSet<(long, long)> together = Together();
        foreach ((long low, long high) in together) Add(low, high, BondPerYear * years);
        foreach (KingdomTitle title in ModClass.KINGDOM_TITLE_MANAGER.list.ToList())
        {
            if (!Usable(title)) continue;
            Drop(title.data.affinity_pins);
            if (title.data.province_bonds == null) continue;
            Drop(title.data.province_bonds);
            foreach (long other in title.data.province_bonds.Keys.ToList())
            {
                if (together.Contains((title.id, other))) continue;
                float left = title.data.province_bonds[other] - FadePerYear * years;
                if (left > 0f) title.data.province_bonds[other] = left;
                else title.data.province_bonds.Remove(other);
            }
        }
        Cache.Clear();
        TitleImportanceSystem.Yearly(years);
        ProvinceLayoutSystem.RefreshLeads();
    }

    // 那头的法理没了的去掉
    private static void Drop(Dictionary<long, float> entries)
    {
        if (entries == null || entries.Count == 0) return;
        foreach (long id in entries.Keys.ToList())
            if (!Usable(ModClass.KINGDOM_TITLE_MANAGER.get(id))) entries.Remove(id);
    }

    private static void Add(long low, long high, float amount)
    {
        KingdomTitle keeper = ModClass.KINGDOM_TITLE_MANAGER.get(low);
        if (!Usable(keeper)) return;
        keeper.data.province_bonds ??= new Dictionary<long, float>();
        keeper.data.province_bonds.TryGetValue(high, out float bond);
        keeper.data.province_bonds[high] = Mathf.Min(MaxHistory, bond + amount);
    }

    // 剧本开局：已在同一个省里的，同省之谊给满(开局的省照史料分，不是刚拼起来的)
    public static void SeedProvinces()
    {
        foreach ((long low, long high) in Together()) Add(low, high, MaxHistory);
        Cache.Clear();
        TitleImportanceSystem.Seed();
    }

    #endregion
}

public enum TitleBond
{
    // 不直接拼进同一个省 / 可以拼进同一个省 / 同系：还可以宣称(西方之国只认血缘、旧领地)
    Apart, Province, Kin
}
