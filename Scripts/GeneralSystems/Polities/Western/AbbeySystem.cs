using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GamePatches;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.HelperFunc;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 修道院与大学(用户 2026-12-28 选定，图与表 12-30 认可；数值见 AbbeyRules.json)：
//   · 修道院：奉普世教会的西方封建国家，君主、领主捐地捐钱而建，年头久了扩成大修道院；替城里垦荒(收成多)、藏书(研究点多)，
//     占的地免税；王权高而国库空的国王会没收，改作王室庄园；改了新教的国家不再建，旧有的陆续解散；维京人专抢它；
//   · 大学：受过特许的大城办，常出学者候补做官，研究点多；议论也多，城里人守旧教的惯性弱，别的教派容易传进来。
// 一城至多一座修道院、一所大学。每月一次，只在主线程；各城错开月份，一年轮一回
public static class AbbeySystem
{
    private static readonly Dictionary<int, AbbeyData> All = new();
    private static Dictionary<long, List<AbbeyData>> _byCity;
    private static readonly List<AbbeyData> Empty = new();
    private static int _nextId = 1, _months;
    private static bool _seeded;

    public static bool Seeded => _seeded;
    private static AbbeyRules Rules => AbbeyRules.Config;
    private static double Now => World.world.getCurWorldTime();

    #region 存取

    public static void ResetWorldState()
    {
        All.Clear();
        _byCity = null;
        _nextId = 1;
        _months = 0;
        _seeded = false;
    }

    public static List<AbbeyData> Save() => All.Values.ToList();

    public static void Load(List<AbbeyData> saved, bool seeded)
    {
        ResetWorldState();
        _seeded = seeded;
        foreach (AbbeyData site in saved ?? new List<AbbeyData>())
        {
            if (site == null || All.ContainsKey(site.id)) continue;
            All[site.id] = site;
            _nextId = Math.Max(_nextId, site.id + 1);
        }
    }

    public static List<AbbeyData> InCity(City city)
    {
        if (city?.data == null || All.Count == 0) return Empty;
        if (_byCity == null)
        {
            _byCity = new Dictionary<long, List<AbbeyData>>();
            foreach (AbbeyData site in All.Values)
            {
                if (!_byCity.TryGetValue(site.city_id, out List<AbbeyData> list)) _byCity[site.city_id] = list = new List<AbbeyData>();
                list.Add(site);
            }
        }
        return _byCity.TryGetValue(city.data.id, out List<AbbeyData> found) ? found : Empty;
    }

    #endregion

    #region 别处来问

    // 城里还在的修道院、大学
    public static AbbeyData In(City city)
    {
        foreach (AbbeyData site in InCity(city))
            if (site.kind != AbbeyData.School && site.seized_at < 0d) return site;
        return null;
    }

    public static AbbeyData School(City city)
    {
        foreach (AbbeyData site in InCity(city))
            if (site.kind == AbbeyData.School) return site;
        return null;
    }

    // 占地的半边长(格)
    public static int Reach(AbbeyData site) => Reach(site.kind);
    private static int Reach(int kind) => kind == AbbeyData.Small ? 4 : kind == AbbeyData.Great ? 6 : 5;
    // 房屋占的那一块得是平地；外头的田碰上水和山就缺一角(画的时候自己让开)
    private static int Ground(int kind) => kind == AbbeyData.Small ? 2 : kind == AbbeyData.Great ? 5 : 4;

    public static bool Near(int x, int y, int room)
    {
        foreach (AbbeyData site in All.Values)
            if (Math.Max(Math.Abs(site.x - x), Math.Abs(site.y - y)) <= Reach(site) + room) return true;
        return false;
    }

    public static string Name(AbbeyData site) => string.Format(LM.Get(site.kind == AbbeyData.School ? "abbey_school_name" : site.seized_at >= 0d ? "abbey_manor_name" : "abbey_name"),
        World.world.cities.get(site.city_id)?.GetCityName() ?? "");

    private static bool Plundered(AbbeyData site, double now) => site.plundered_at >= 0d && now >= site.plundered_at && Date.getMonthsSince(site.plundered_at) < Rules.plunder_months;

    private static AbbeyData Working(City city) => In(city) is { } site && !Plundered(site, Now) ? site : null;

    public static float HarvestFactor(City city) => All.Count > 0 && Working(city) is { } site ? Rules.Harvest(true, site.kind == AbbeyData.Great) : 1f;
    public static float TaxFactor(City city) => All.Count > 0 && In(city) is { } site ? Rules.Tax(true, site.kind == AbbeyData.Great) : 1f;
    // 城里人守旧教的惯性(BackgroundReligionSystem.Pressure)
    public static float DoubtFactor(City city) => All.Count > 0 && School(city) != null ? Rules.doubt : 1f;
    public static float ResearchBonus(List<City> cities) => All.Count == 0 ? 0f
        : Rules.Research(cities.Count(city => Working(city)?.kind == AbbeyData.Great), cities.Count(city => School(city) != null), cities.Count);

    public static void Plundered(AbbeyData site)
    {
        if (site != null) site.plundered_at = Now;
    }

    #endregion

    #region 每月

    // 奉普世教会的西方封建国家
    private static bool Applies(Kingdom kingdom) => Merchants.Western(kingdom) && kingdom.hasReligion() && ReligionFaith.IsPapal(kingdom.religion);

    // 改了新教(宗教改革分出的教会，含国教会)：不设修道院，大学照办
    private static bool Reformed(Kingdom kingdom) => PapacySystem.IsProtestant(kingdom.religion);

    public static void Monthly()
    {
        if (!Rules.enabled || World.world == null || !CityPopulationSystem.AbstractPopulationEnabled) return;
        _months++;
        try
        {
            Follow();
            if (!_seeded)
            {
                Seed();
                return;
            }
            foreach (Kingdom kingdom in World.world.kingdoms.list.ToList())
            {
                if (!Merchants.Alive(kingdom) || kingdom.cities == null) continue;
                bool applies = Applies(kingdom);
                foreach (City city in kingdom.cities.ToList())
                    if (Merchants.Alive(city) && (city.id + _months) % 12 == 0) Yearly(kingdom, city, applies);
            }
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][修道院] 每月结算失败: {exception}");
        }
    }

    // 城没了、地划给了别的城：跟着那块地走，没人管的就没了
    private static void Follow()
    {
        foreach (AbbeyData site in All.Values.ToList())
        {
            City ground = World.world.GetTile(site.x, site.y)?.zone?.city;
            if (ground?.data != null && ground.data.id == site.city_id) continue;
            City old = World.world.cities.get(site.city_id);
            if (Merchants.Alive(old) && ground == null) continue;
            if (Merchants.Alive(ground)) site.city_id = ground.data.id;
            else All.Remove(site.id);
            _byCity = null;
            PureMapPatch.Redraw(old);
            PureMapPatch.Redraw(ground);
        }
    }

    private static void Seed()
    {
        bool any = false;
        int made = 0, realms = 0, cities = 0, wanted = 0;
        foreach (Kingdom kingdom in World.world.kingdoms.list.ToList())
        {
            if (!Applies(kingdom)) continue;
            any = true;
            realms++;
            if (Reformed(kingdom)) continue;
            foreach (City city in kingdom.cities.ToList())
            {
                if (!Merchants.Alive(city)) continue;
                cities++;
                if (UnityEngine.Random.value >= Rules.seed_chance) continue;
                wanted++;
                // 放不下大的就建小的
                if (UnityEngine.Random.value < Rules.seed_great && Found(city, AbbeyData.Great) || Found(city, AbbeyData.Small)) made++;
            }
        }
        if (!any) return;
        _seeded = true;
        LogService.LogInfo($"[EmpireCraft][修道院] 头一回铺开 {made} 座，{realms} 国 {cities} 城，想建的 {wanted}");
    }

    private static void Yearly(Kingdom kingdom, City city, bool applies)
    {
        AbbeyData site = In(city), school = School(city);
        if (school != null && UnityEngine.Random.value < Rules.graduate_chance * HeresySystem.ScholarFactor(city))
        {
            PersonView scholar = OfficePeople.Recruit(city, PersonRecruit.Kind.Scholar, UnityEngine.Random.Range(Rules.graduate_least, Rules.graduate_most + 1));
            if (scholar.Exists) scholar.Note(string.Format(LM.Get("abbey_graduate_bio"), Name(school)));
        }
        if (!applies || kingdom.hasEnemies()) return;
        bool reformed = Reformed(kingdom);
        if (site == null)
        {
            if (!reformed && InCity(city).All(other => other.kind == AbbeyData.School) && UnityEngine.Random.value < Rules.found_chance && Fund(kingdom, city, Rules.cost) && Found(city, AbbeyData.Small))
            {
                Spend(kingdom, city, Rules.cost);
                Tell(kingdom, "abbey_founded_log", city.GetCityName(), Name(In(city)));
            }
        }
        else if (Rules.Dissolves(reformed, UnityEngine.Random.value)) Seize(kingdom, city, site);
        else if (!reformed && Rules.Seizes(RoyalPower.Applies(kingdom) ? RoyalPower.Of(kingdom) : 0f, kingdom.GetMoney(), UnityEngine.Random.value)) Seize(kingdom, city, site);
        else if (!reformed && site.kind == AbbeyData.Small && Date.getYearsSince(site.built_at) >= Rules.grow_years && UnityEngine.Random.value < Rules.grow_chance &&
                 Fund(kingdom, city, Rules.grow_cost) && Open(World.world.GetTile(site.x, site.y), Ground(AbbeyData.Great)))
        {
            Spend(kingdom, city, Rules.grow_cost);
            site.kind = AbbeyData.Great;
            PureMapPatch.Redraw(city);
        }
        if (school == null && Rules.Opens(TownCharterSystem.Charter(city) > MerchantRules.None, city.getPopulationPeople(), kingdom.cities.Count(other => School(other) != null), kingdom.cities.Count, UnityEngine.Random.value) &&
            Fund(kingdom, city, Rules.school_cost) && Found(city, AbbeyData.School))
        {
            Spend(kingdom, city, Rules.school_cost);
            Tell(kingdom, "abbey_school_log", city.GetCityName(), Name(School(city)));
        }
    }

    // 城主掏得起就城主掏，不然国王捐
    private static bool Fund(Kingdom kingdom, City city, int cost) => city.GetMoney() >= cost || kingdom.GetMoney() >= cost * 3;

    private static void Spend(Kingdom kingdom, City city, int cost)
    {
        if (city.GetMoney() >= cost) city.SubMoney(cost, TreasuryCategory.Construction);
        else kingdom.SubMoney(cost, TreasuryCategory.Construction);
    }

    private static void Seize(Kingdom kingdom, City city, AbbeyData site)
    {
        Tell(kingdom, "abbey_seized_log", kingdom.GetKingdomName(), Name(site));
        site.seized_at = Now;
        kingdom.AddMoney(Rules.seize_gain * (site.kind == AbbeyData.Great ? 2 : 1), TreasuryCategory.Other);
        if (PapacySystem.Papacy(kingdom.religion) != null) PapacySystem.AddAuthority(kingdom.religion, -Rules.authority_loss);
        PureMapPatch.Redraw(city);
    }

    #endregion

    #region 选址

    private static bool Found(City city, int kind)
    {
        if (Site(city, kind) is not { } tile) return false;
        var site = new AbbeyData { id = _nextId++, x = tile.x, y = tile.y, kind = kind, city_id = city.data.id, built_at = Now };
        All[site.id] = site;
        _byCity = null;
        PureMapPatch.Redraw(city);
        return true;
    }

    private static bool Open(WorldTile tile, int reach) => CastleSystem.Clear(tile, reach);

    // 修道院在城外 9~26 格，挨着水、不在边境；大学尽量在城区里，离城心近、不压衙署
    // 大学先找整块平地，没有再将就小一点的
    private static WorldTile Site(City city, int kind) => Site(city, kind, Ground(kind)) ?? (kind == AbbeyData.School ? Site(city, kind, 2) : null);

    private static WorldTile Site(City city, int kind, int ground)
    {
        WorldTile center = city.getTile();
        if (center == null || city.zones == null) return null;
        bool school = kind == AbbeyData.School;
        int reach = Reach(kind);
        HashSet<int> built = PureMapPatch.BuiltZones(city);
        WorldTile best = null;
        float bestScore = float.MinValue;
        foreach (TileZone zone in city.zones)
        {
            WorldTile middle = zone?.centerTile;
            if (middle == null || zone.city != city || zone == center.zone) continue;
            bool inside = built != null && built.Contains(zone.id);
            if (inside && !school) continue;
            for (int dx = -2; dx <= 2; dx += 2)
            for (int dy = -2; dy <= 2; dy += 2)
            {
                WorldTile tile = World.world.GetTile(middle.x + dx, middle.y + dy);
                if (tile == null) continue;
                float far = Mathf.Sqrt((tile.x - center.x) * (tile.x - center.x) + (tile.y - center.y) * (tile.y - center.y));
                if (school ? far is < 7f or > 20f : far is < 9f or > 26f) continue;
                if (!Open(tile, ground) || Near(tile.x, tile.y, reach + (school ? 1 : 3)) || CastleSystem.Near(tile.x, tile.y, reach + (school ? 1 : 3))) continue;
                bool water = !school && zone.neighbours_all != null && zone.neighbours_all.Any(next => next != null && next.tiles_with_liquid > 0);
                float score = (water ? 1.5f : 0f) + (school && inside ? 3f : 0f) - far * (school ? 0.2f : 0.03f) + UnityEngine.Random.value * 2f;
                if (score <= bestScore || FactorySystem.Near(tile.x, tile.y, reach + 1) || CastleSystem.Crowded(tile)) continue;
                bestScore = score;
                best = tile;
            }
        }
        return best;
    }

    #endregion

    private static void Tell(Kingdom realm, string key, params object[] args)
    {
        string text = string.Format(LM.Get(key), args);
        TranslateHelper.LogEventMessage(text, realm);
        LogService.LogInfo($"[EmpireCraft][修道院] {text}");
    }
}
