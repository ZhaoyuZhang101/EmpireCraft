using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 东罗马(握着罗马名号的东边帝国，见 WesternSpheres.EastRome)的军区与圣像之争。
//   · 军区：边城授田养兵，越久越深，多出兵、省军饷、守得住；太平久了大地主吞军田，军区就衰；
//   · 盛过又衰了，改雇外兵，饷更贵；
//   · 军区将军坐大，趁幼主、积年起兵夺位，打赢了自己登基；
//   · 圣像：缺钱又打着仗的皇帝更爱下令毁像，没收教产；教士不服，与西边教会交恶，教会更容易分家；换了皇帝多半又恢复。
public static class ThemeSystem
{
    private static ThemeRules Rules => ThemeRules.Config;
    private static double Now => World.world.getCurWorldTime();
    private static float Roll => UnityEngine.Random.value;
    private static bool Alive(Kingdom kingdom) => kingdom?.data != null && !kingdom.isRekt() && !kingdom.wild;
    private static bool Alive(City city) => city?.data != null && !city.isRekt();
    private static int Since(double time) => time < 0d ? 1000 : Date.getYearsSince(time);

    // 只问帝国的核心国
    public static bool Applies(Kingdom core) => Rules.enabled && Alive(core) && core.capital != null && core.GetEmpire() is { } empire && empire.CoreKingdom == core &&
        East(empire) && MilitaryCoupSystem.Applies(empire);

    // 握着罗马名号的；名号还没登记、亡而复立的希腊帝国，奉了一神教的也算
    private static bool East(Empire empire) => WesternSpheres.EastRome(empire) ||
        CultureService.GetRealmCulture(empire.CoreKingdom) == "Hellenic" && empire.CoreKingdom.hasReligion() && ReligionFaith.IsExclusive(empire.CoreKingdom.religion) && !WesternTitles.StyledAsKingdom(empire);

    public static ThemeState Of(Kingdom kingdom) => Alive(kingdom) ? CivicSystem.Root(kingdom).GetOrCreate().themes : null;

    private static float Depth(City city) => city?.data == null ? 0f : city.GetOrCreate().theme;

    // 征兵几成(CityPopulationSystem.LevyBackground)、守城几成(FrontSystem 围城)
    public static float LevyFactor(City city) => Depth(city) is var depth and > 0f ? Rules.Levy(depth) : 1f;
    public static float DefenceFactor(City city) => Depth(city) is var depth and > 0f ? Rules.Defence(depth) : 1f;

    // 领几成饷(FormationSystem.UpkeepFactor)：驻在军区的种地自养，改雇外兵以后全军更贵
    public static float PayFactor(CorpsData corps) => Of(World.world?.kingdoms?.get(corps.kingdom_id)) is { } state
        ? Rules.Pay(Depth(CorpsSystem.Home(corps)), state.hired) : 1f;

    // 城里安定度加减几分(CityStabilitySystem.LocalPressures)
    public static float StabilityShift(City city) => Of(city?.kingdom) is { strain: > 0f } state ? Rules.Calm(state.strain) : 0f;

    // 禁着圣像的东边与西边奉教宗的各国(好感，见 EmpireCraftOpinionAddition)
    public static int Opinion(Kingdom main, Kingdom target) => Offends(main, target) || Offends(target, main) ? -Rules.opinion : 0;
    private static bool Offends(Kingdom east, Kingdom west) => Of(east) is { banned: true } && Of(west) == null && west.hasReligion() && ReligionFaith.IsPapal(west.religion);

    // 禁着圣像时教会更容易分家(见 ReligionSchismSystem)
    public static float SchismFactor(Kingdom core) => Of(core) is { banned: true } ? Rules.schism : 1f;

    private static bool Border(City city) => city.neighbours_cities != null && city.neighbours_cities.Any(near => Alive(near) && Alive(near.kingdom) && near.kingdom != city.kingdom &&
        CivicSystem.Root(near.kingdom) != CivicSystem.Root(city.kingdom));

    private static List<City> Themes(Kingdom root) => CivicSystem.Cities(root).Where(city => Depth(city) >= 1f).ToList();
    private static float Average(List<City> themes) => themes.Count == 0 ? 0f : themes.Average(Depth);

    #region 每年

    public static void Yearly(Kingdom kingdom)
    {
        KingdomExtension.KingdomExtraData data = kingdom.GetOrCreate();
        if (!Applies(kingdom))
        {
            // 不在东罗马治下的城，军田没人管了
            if (Of(kingdom) == null)
                foreach (City city in kingdom.cities)
                    if (Depth(city) > 0f) city.GetOrCreate().theme = Math.Max(0f, Depth(city) - Rules.fade);
            if (data.themes is { war: < 0L }) data.themes = null;
            return;
        }
        ThemeState state = data.themes ??= new ThemeState();
        if (!kingdom.HasRulerPerson()) return;
        bool war = EstatesSystem.Fighting(kingdom), wise = RulerQualitySystem.Of(kingdom) == RulerQualitySystem.Grade.Wise;
        List<City> cities = CivicSystem.Cities(kingdom);
        state.estate = Rules.Estate(state.estate, war, wise);
        if (!state.founded && Roll < Rules.found && cities.Any(Border))
        {
            state.founded = true;
            Tell(kingdom, kingdom.RulerPerson(), "theme_founded", kingdom.GetKingdomName());
        }
        if (state.founded) Till(kingdom, state, cities, war, wise);
        if (state.war < 0L && state.founded) Revolt(kingdom, state);
        Icons(kingdom, state, cities, war, wise);
    }

    private static void Till(Kingdom kingdom, ThemeState state, List<City> cities, bool war, bool wise)
    {
        foreach (City city in cities)
        {
            bool border = city != kingdom.capital && Border(city);
            if (border || Depth(city) > 0f) city.GetOrCreate().theme = Rules.Grow(Depth(city), border, war, wise, state.estate);
        }
        float average = Average(Themes(kingdom));
        if (average >= Rules.strong) state.peaked = true;
        bool hired = Rules.Hired(state.hired, average, state.peaked);
        if (hired == state.hired) return;
        state.hired = hired;
        if (!hired) state.peaked = true;
        Tell(kingdom, default, hired ? "theme_hired" : "theme_restored", kingdom.GetKingdomName());
    }

    #endregion

    #region 军区将军起兵

    private static void Revolt(Kingdom root, ThemeState state)
    {
        // 有将军坐镇的军区里最深的那一处
        bool minor = RulerQualitySystem.IsMinor(root.RulerPerson());
        City seat = Themes(root).Where(city => city != city.kingdom.capital && city.kingdom.cities.Count > 1).OrderByDescending(city => city.LeaderPerson().Alive)
            .ThenByDescending(Depth).ThenBy(city => city.id).FirstOrDefault();
        if (seat == null || Roll >= Rules.Revolt(Depth(seat), minor, Since(state.revolt_at))) return;
        Rise(root, state, seat);
    }

    private static bool Rise(Kingdom root, ThemeState state, City seat)
    {
        if (DiplomacyLaws.WarBlocked || SecessionGate.Forbids()) return false;
        if (!seat.HasLeaderPerson()) CityPopulationSystem.EnsureLeader(seat);
        PersonView leader = seat.LeaderPerson();
        if (!leader.Alive || leader.Identity == null || leader.IsKing) return false;
        Kingdom crown = seat.kingdom;
        string name = leader.Name, place = seat.GetCityName();
        // 挨着的军区跟着他走
        List<City> joined = crown.cities.Where(city => city == seat || Depth(city) >= Rules.weak && seat.neighbours_cities?.Contains(city) == true).ToList();
        if (!InnerWar.Rise(state, crown, seat, leader, joined, EmpireWarType.贵族起兵, string.Format(LM.Get("theme_war_name"), place))) return false;
        state.crown = crown.id;
        state.general = leader.Identity.id;
        state.revolts++;
        state.revolt_at = Now;
        // 起兵的在行省，中央来平
        if (crown != root && InnerWar.Of(state.war) is { } war && !war.isInWarWith(root, World.world.kingdoms.get(state.realm))) war.joinDefenders(root);
        Tell(root, leader, "theme_risen", place, name);
        return true;
    }

    // 战争收场(WarPatch.end_war)：城的归属这时不好动，记下胜负，由每月推进收场
    public static void OnWarEnded(War war, WarWinner winner)
    {
        if (war?.data != null && Of(war.getMainDefender()) is { } state && state.war == war.data.id) state.verdict = (int)winner;
    }

    public static void Monthly()
    {
        foreach (Kingdom kingdom in World.world.kingdoms.list.ToList())
        {
            if (!Alive(kingdom) || kingdom.GetOrCreate().themes is not { war: >= 0L } state) continue;
            try
            {
                if (InnerWar.Decided(state, out Kingdom realm, out WarWinner winner)) Settle(kingdom, state, realm, winner);
            }
            catch (Exception exception)
            {
                kingdom.GetOrCreate().themes = null;
                LogService.LogWarning($"[EmpireCraft][军区] {kingdom.data?.name} 结算失败: {exception}");
            }
        }
    }

    private static void Settle(Kingdom root, ThemeState state, Kingdom realm, WarWinner winner)
    {
        PersonalClanIdentity leader = SpecificClanManager.getPerson(state.general);
        string name = leader?.name ?? "";
        List<City> risen = realm?.cities.Where(Alive).ToList() ?? new List<City>();
        Kingdom crown = World.world.kingdoms.get(state.crown);
        if (realm != null && KingdomRulers.IsRulerOf(PersonView.Of(leader), realm)) KingdomRulers.Vacate(realm);
        InnerWar.Return(state.cities, Alive(crown) ? crown : root, realm, World.world.wars.get(state.war), true);
        state.war = state.realm = state.capital = state.crown = state.general = -1L;
        state.verdict = -1;
        state.cities = null;
        if (winner == WarWinner.Attackers && Enthrone(root, leader))
        {
            Tell(root, root.RulerPerson(), "theme_enthroned", name);
            return;
        }
        // 没成：军区拆小，那几城的军田收回大半
        foreach (City city in risen)
            if (Alive(city)) city.GetOrCreate().theme = Math.Max(0f, Depth(city) - Rules.rebel_cut);
        Tell(root, default, winner == WarWinner.Defenders ? "theme_crushed" : "theme_truce", root.GetKingdomName(), name);
    }

    // 进京登基：照兵变易姓
    private static bool Enthrone(Kingdom root, PersonalClanIdentity leader)
    {
        PersonView general = PersonView.Of(leader);
        if (!general.Alive || root.GetEmpire() is not { } empire) return false;
        general.MoveTo(root.capital);
        general = PersonView.Of(leader);
        MilitaryCoupSystem.PalaceSeize(empire, empire.data.constitutional_economy, general, root.capital);
        return root.RulerPerson().Identity?.id == leader.id;
    }

    #endregion

    #region 圣像

    private static void Icons(Kingdom kingdom, ThemeState state, List<City> cities, bool war, bool wise)
    {
        long ruler = kingdom.RulerPerson().Identity?.id ?? -1L;
        state.strain = Rules.Strain(state.strain, state.banned, wise);
        if (!kingdom.hasReligion() || !ReligionFaith.IsExclusive(kingdom.religion) || Terminal.TerminalHost.Governs(kingdom)) return;
        if (state.banned)
        {
            if (Roll < Rules.Restore(state.strain, ruler != state.decree_by)) Restore(kingdom, state, ruler);
        }
        else if (Roll < Rules.Ban(kingdom.GetTreasuryBalance() <= TreasurySystem.SafetyReserve(kingdom), war, Since(state.decree_at))) Ban(kingdom, state, cities, ruler);
    }

    private static void Ban(Kingdom kingdom, ThemeState state, List<City> cities, long ruler)
    {
        state.banned = true;
        state.decree_at = Now;
        state.decree_by = ruler;
        state.strain = Math.Max(state.strain, Rules.strain_start);
        long seized = cities.Sum(city => Merchants.Take(city, (long)(Merchants.Cash(city) * (double)Rules.seize)));
        kingdom.AddMoney(Merchants.Int(seized), TreasuryCategory.RecoveredFunds);
        Tell(kingdom, kingdom.RulerPerson(), "theme_icons_banned", kingdom.RulerPerson().Name, MoneyDisplay.Format(seized));
    }

    private static void Restore(Kingdom kingdom, ThemeState state, long ruler)
    {
        state.banned = false;
        state.decree_at = Now;
        state.decree_by = ruler;
        state.strain = Math.Max(0f, state.strain - Rules.restore_calm);
        Tell(kingdom, kingdom.RulerPerson(), "theme_icons_restored", kingdom.RulerPerson().Name);
    }

    #endregion

    // 国家悬停
    public static string Text(Kingdom kingdom)
    {
        if (!Alive(kingdom) || !Applies(CivicSystem.Root(kingdom)) || Of(kingdom) is not { } state) return null;
        var parts = new List<string>();
        if (state.founded)
        {
            List<City> themes = Themes(CivicSystem.Root(kingdom));
            parts.Add(string.Format(LM.Get("theme_text"), themes.Count, Average(themes).ToString("0")));
            parts.Add(string.Format(LM.Get("theme_text_estate"), state.estate.ToString("0")));
        }
        if (state.hired) parts.Add(LM.Get("theme_text_hired"));
        if (state.war >= 0L) parts.Add(LM.Get("theme_text_war"));
        if (state.banned) parts.Add(string.Format(LM.Get("theme_text_icons"), state.strain.ToString("0")));
        return parts.Count == 0 ? null : string.Join(LM.Get("list_separator"), parts);
    }

    private static void Tell(Kingdom kingdom, PersonView person, string key, params object[] args)
    {
        string text = string.Format(LM.Get(key), args);
        TranslateHelper.LogEventMessage(text, kingdom);
        if (person.Exists) person.Note(text);
        LogService.LogInfo($"[EmpireCraft][军区] {kingdom.GetKingdomName()}：{text}");
    }
}
