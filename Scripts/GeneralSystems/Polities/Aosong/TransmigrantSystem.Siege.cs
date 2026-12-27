using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 官军围剿与瞒报(原著第二次反围剿：何如宾领兵来剿，大败之后地方官压下不报，私下讲和；数见 AosongRules)。只在伪装期间：
//   · 附近的省会自己发兵来剿，朝廷和别的省不掺和；共同纲领以后还没打过反围剿的，来得更勤；
//   · 打败了瞒报议和，私下赔一笔银子；朝廷的疑心涨一点。打输了朝廷以为平定，疑心回落；
//   · 打省、占宗主名下的城，疑心也涨；外派站花钱打点往下压。疑心满了朝廷察觉，伪装到头(见 Reveal)。
// 来剿的仗只求赔款，不夺城。
public static partial class TransmigrantSystem
{
    // 正要发兵来剿的省：只有它这一回过得了伪装那道闸(见 DisguiseForbids)
    private static Kingdom _besieger;

    private static void ShiftSuspicion(TransmigrantState state, float change) =>
        state.suspicion = AosongRules.Config.Suspect(state.suspicion, change);

    private static bool Exposed(TransmigrantState state) => state.suspicion >= AosongRules.Config.suspicion_max;

    // 这处外派站打点得了宗主名下的官
    public static bool StationBribes(Kingdom kingdom, AosongStation station) =>
        Of(kingdom)?.western == true ? Watchful(StationCity(station)?.kingdom) : DisguiseLord(kingdom) is Empire lord && LordSide(lord, StationCity(station)?.kingdom);

    // 占着宗主名下的几座城
    private static int TakenCities(Kingdom kingdom, TransmigrantState state) => Mathf.Max(0, kingdom.cities.Count - 1 - state.towns_founded);

    // 疑心一年涨落的各项(窗口用；打点只算国库够打点的几处)
    public static List<(string icon, string key, float value)> SuspicionDrift(Kingdom kingdom, TransmigrantState state)
    {
        AosongRules rules = AosongRules.Config;
        int stations = (state.stations ?? new List<AosongStation>()).Count(station => StationBribes(kingdom, station));
        int afford = Mathf.Max(0, Mathf.FloorToInt(kingdom.GetMoney() / Mathf.Max(1f, rules.bribe_cost)) - 1);
        float bribed = -Mathf.Min(stations, afford) * (state.western ? rules.vouch_relief : rules.bribe_relief), taken = TakenCities(kingdom, state) * rules.suspicion_per_city;
        if (!state.western)
            return new List<(string, string, float)> { ("city", "senate_suspicion_taken", taken), ("hands", "senate_suspicion_bribe", bribed), ("calendar", "senate_suspicion_fade", rules.suspicion_fade) };
        Kingdom patron = Patron(kingdom);
        float share = rules.Wariness(patron != null && !Papal(patron));
        return new List<(string, string, float)>
        {
            ("city", "senate_suspicion_taken_west", taken * share), ("eye", "senate_suspicion_heresy", rules.heresy_yearly * share + rules.suspicion_fade), ("hands", "senate_suspicion_vouch", bribed),
            ("edict", "senate_suspicion_charter", patron == null ? 0f : -rules.charter_relief)
        };
    }

    private static void Suspicion(Kingdom kingdom, TransmigrantState state)
    {
        if (!state.western && DisguiseLord(kingdom) == null) return;
        AosongRules rules = AosongRules.Config;
        int bribed = 0;
        foreach (AosongStation station in state.stations ?? new List<AosongStation>())
        {
            if (!StationBribes(kingdom, station) || state.suspicion <= 0f || kingdom.GetMoney() < rules.bribe_cost * 2f) continue;
            kingdom.SubMoney(Mathf.CeilToInt(rules.bribe_cost), TreasuryCategory.Diplomacy);
            bribed++;
        }
        Kingdom patron = Patron(kingdom);
        ShiftSuspicion(state, state.western
            ? rules.WestSuspicion(TakenCities(kingdom, state), bribed, patron != null, patron != null && !Papal(patron))
            : rules.YearlySuspicion(TakenCities(kingdom, state), bribed));
    }

    private static void Besiege(Kingdom kingdom, TransmigrantState state, int year)
    {
        AosongRules rules = AosongRules.Config;
        Empire lord = DisguiseLord(kingdom);
        if (lord == null || state.stage < 2 || kingdom.hasEnemies() || year - state.landed_year < rules.siege_from_year ||
            state.siege_year > 0 && year - state.siege_year < rules.siege_gap) return;
        bool due = state.stage >= 3 && !Settled(state, "second_encirclement");
        if (Random.value >= rules.SiegeChance(state.suspicion, due)) return;
        List<City> homes = kingdom.cities.Where(city => city?.data != null && !city.isRekt()).ToList();
        Kingdom from = null;
        City aim = null;
        int best = rules.siege_reach + 1;
        foreach (Kingdom province in lord.kingdoms_list.ToList())
        {
            if (province?.data == null || province.isRekt() || province == lord.CoreKingdom || province == kingdom || province.hasEnemies() ||
                CorpsSystem.CannotFundWar(province) || ArmyOf(province) < rules.siege_min_army) continue;
            foreach (City city in province.cities)
            {
                City near = Nearest(homes, city, out int distance);
                if (near == null || distance >= best) continue;
                best = distance;
                from = province;
                aim = near;
            }
        }
        if (from == null) return;
        War war;
        _besieger = from;
        try
        {
            if (WarGate.Forbidden(from, kingdom) || !WarReach.MayDeclare(from, kingdom, WarTypeLibrary.normal)) return;
            war = World.world.diplomacy.startWar(from, kingdom, WarTypeLibrary.normal);
        }
        finally
        {
            _besieger = null;
        }
        if (war?.data == null) return;
        WarGoalSystem.Preset(war, WarGoal.赔款);
        state.siege_war_id = war.data.id;
        state.siege_year = year;
        TranslateHelper.LogMajor(string.Format(LM.Get("transmigrant_siege_history"), from.GetKingdomFullName(), aim.GetCityName()), kingdom);
    }

    // 来剿的仗收场(见 OnWarEnded)。平局也算压下去了
    private static void SiegeEnded(War war, WarWinner winner)
    {
        Kingdom ours = war.main_defender, province = war.main_attacker;
        TransmigrantState state = Of(ours);
        if (state == null || state.siege_war_id != war.data.id) return;
        state.siege_war_id = -1L;
        if (state.western) CoalitionEnded(ours, state, province, winner);
        else if (DisguiseLord(ours) == null) return;
        AosongRules rules = AosongRules.Config;
        if (winner == WarWinner.Attackers)
        {
            if (!state.western) ShiftSuspicion(state, rules.suspicion_lost);
            return;
        }
        if (!state.western) ShiftSuspicion(state, rules.suspicion_hushed);
        if (winner != WarWinner.Defenders || province?.data == null || province.isRekt()) return;
        int silver = Mathf.FloorToInt(rules.Silver(province.GetMoney()));
        if (silver > 0)
        {
            province.SubMoney(silver, TreasuryCategory.Reparations);
            ours.AddMoney(silver, TreasuryCategory.Reparations);
        }
        if (!state.western) TranslateHelper.LogMajor(string.Format(LM.Get("transmigrant_hushed_history"), province.GetKingdomFullName(), ours.GetKingdomFullName(), silver), ours);
    }

    // 打退官军才算反围剿：别人来打的，或撕破脸后跟宗主一边打的；没有宗主可剿的世界，打赢哪一场都算
    private static bool RepelledSiege(TransmigrantState state, Kingdom ours, Kingdom enemy, War war)
    {
        if (war.main_defender == ours || state.disguise_lord_id < 0) return true;
        return state.revealed && ModClass.EMPIRE_MANAGER?.get(state.disguise_lord_id) is Empire lord && LordSide(lord, enemy);
    }
}
