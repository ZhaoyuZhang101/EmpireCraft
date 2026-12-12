using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.System;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 华夏之国的宣称(用户 2026-12-13 "法理宣称界面华夏也要有，但逻辑和西方的不大一样，至少血缘的影响力没那么大")。
// 握着法理都城、占着过半之外(WarGoalSystem.HoldsTitle)，再认四样来由：
//   · 故土 homeland：这一方握过的王国法理，失掉不满 HomelandYears 年；
//   · 前朝旧疆 former：承同一块帝国法理的前朝握过、本朝没握过的王国法理，前朝失掉不满 FormerYears 年；
//   · 宗藩 clan：朝廷对帝国之外、与皇族同出一系的非帝之国——宗室之国叛离、自立，朝廷可据此收回；
//     独立之国彼此的血亲、姻亲一概不给宣称；
//   · 一统 unity：称了帝的一方，对本帝国法理之内的各块王国法理都有宣称。
// 握过哪些法理每年记一次账(KingdomExtraData.held_titles 记这一方的，EmpireCore.held_titles 记历朝的)。
public static class HuaxiaClaims
{
    public const int HomelandYears = 50, FormerYears = 150;

    public static bool Applies(Kingdom kingdom)
    {
        if (kingdom?.data == null || kingdom.isRekt() || WesternRealm.Applies(kingdom)) return false;
        try
        {
            return InstitutionSystem.GetCultureLine(CultureService.GetRealmCulture(kingdom)) == "Huaxia";
        }
        catch
        {
            return false;
        }
    }

    // 查过的记一个月(挑开战目标、定收复之地逐城问同一块法理，见 WarGoalSystem.Claimed)；每月、换世界清掉
    private static readonly Dictionary<(long realm, long title), (string source, float years)> Cache = new();
    public static void ClearCache() => Cache.Clear();

    // 这一方对这块王国法理的来由(没有为 null)；years：故土、前朝旧疆还剩几年(别的为 -1)
    public static string Source(Kingdom realm, KingdomTitle title, out float years)
    {
        years = -1f;
        if (title == null || title.isRekt() || realm?.data == null) return null;
        if (Cache.TryGetValue((realm.id, title.id), out var cached))
        {
            years = cached.years;
            return cached.source;
        }
        string source = Compute(realm, title, out years);
        Cache[(realm.id, title.id)] = (source, years);
        return source;
    }

    private static string Compute(Kingdom realm, KingdomTitle title, out float years)
    {
        years = -1f;
        if (!Applies(realm)) return null;
        Dictionary<long, double> own = realm.GetOrCreate().held_titles;
        if (own != null && own.TryGetValue(title.id, out double lost))
        {
            float since = Date.getYearsSince(lost);
            if (since < HomelandYears)
            {
                years = HomelandYears - since;
                return "homeland";
            }
        }
        Empire empire = realm.IsEmpire() ? realm.GetEmpire() : null;
        if (empire == null || empire.isRekt() || empire.CoreKingdom != realm) return null;
        EmpireCore core = EmpireCoreManager.Get(empire);
        if (core?.held_titles != null && core.held_titles.TryGetValue(title.id, out double past) &&
            (own == null || !own.ContainsKey(title.id)))
        {
            float since = Date.getYearsSince(past);
            if (since < FormerYears)
            {
                years = FormerYears - since;
                return "former";
            }
        }
        SpecificClan royal = empire.EmpireSpecificClan;
        bool unity = false;
        foreach (City city in title.getCities())
        {
            if (city?.data == null || city.isRekt()) continue;
            Kingdom owner = city.kingdom;
            if (royal != null && owner?.data != null && !owner.isRekt() && !owner.IsEmpire() && FrontSystem.Realm(owner) != realm &&
                KingdomRulers.HouseOf(owner) is { } house && SpecificClanManager.SameLineage(house, royal)) return "clan";
            if (!unity && core != null && DeJureShareSystem.CoresOf(city).Contains(core)) unity = true;
        }
        return unity ? "unity" : null;
    }

    public static bool Claims(Kingdom realm, KingdomTitle title) => Source(realm, title, out _) != null;

    // 每年记账(WesternRealm.Monthly 调)：各块王国法理眼下握在谁手里(握都城或占过半)，记到那一方与它的帝国法理名下
    public static void Yearly()
    {
        if (ModClass.KINGDOM_TITLE_MANAGER == null || World.world?.kingdoms == null) return;
        try
        {
            double now = World.world.getCurWorldTime();
            var counts = new Dictionary<Kingdom, int>();
            foreach (KingdomTitle title in ModClass.KINGDOM_TITLE_MANAGER)
            {
                if (title == null || title.isRekt()) continue;
                counts.Clear();
                int total = 0;
                Kingdom seat = null;
                foreach (City city in title.getCities())
                {
                    if (city?.data == null || city.isRekt()) continue;
                    total++;
                    Kingdom realm = city.kingdom == null ? null : FrontSystem.Realm(city.kingdom);
                    if (realm?.data == null || realm.isRekt()) continue;
                    counts[realm] = counts.TryGetValue(realm, out int count) ? count + 1 : 1;
                    if (city == title.title_capital) seat = realm;
                }
                foreach (KeyValuePair<Kingdom, int> pair in counts)
                {
                    Kingdom realm = pair.Key;
                    if (realm != seat && pair.Value * 2 <= total || !Applies(realm)) continue;
                    var data = realm.GetOrCreate();
                    (data.held_titles ??= new Dictionary<long, double>())[title.id] = now;
                    if (realm.IsEmpire() && realm.GetEmpire() is { } empire && !empire.isRekt() && empire.CoreKingdom == realm &&
                        EmpireCoreManager.Get(empire) is { } core)
                        (core.held_titles ??= new Dictionary<long, double>())[title.id] = now;
                }
            }
            // 过期的划掉
            foreach (Kingdom kingdom in World.world.kingdoms.list)
            {
                Dictionary<long, double> held = kingdom?.data == null ? null : kingdom.GetOrCreate().held_titles;
                if (held == null) continue;
                foreach (long id in held.Where(pair => Date.getYearsSince(pair.Value) >= HomelandYears).Select(pair => pair.Key).ToList())
                    held.Remove(id);
            }
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][宣称] 华夏法理记账失败: {exception.Message}");
        }
    }
}
