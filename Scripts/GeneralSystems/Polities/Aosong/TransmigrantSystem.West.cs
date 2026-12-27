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

// 落在西方的另一条路(用户 2026-12-27 认可的设想；数见 AosongRules)。没有朝廷可以伪装，也不打大宋旗号：
//   · 特许状：花钱向附近一国的君主买特许状，每年交钱。有特许状时两国互不开战，疑心也压得住；疑心重了改投不奉教廷的君主；
//   · 疑心：来历不明，每年自己涨；占城、打信教的国家也涨。外派站请教士作保往下压；宗主不奉教廷的只涨一半；
//   · 军火：对正在打仗的国家两边都卖，赚钱，买主战力略涨，技术也更容易漏出去；
//   · 难民：战争难民、受宗教迫害的人来得更多；
//   · 列强讨伐：疑心过了 coalition_from，附近几国会联手来打；疑心满了必来，特许状作废。打退一回，疑心大落；
//   · 宣布共和：打退过列强或城够多了，不再奉任何君主；此后邻近的小邦陆续来投，最后改称联合共和国。
public static partial class TransmigrantSystem
{
    private const string WestSuffix = "_west";

    private static bool InWest => Of(Active())?.western == true;

    // 落在西方时有另一套说法的字，用那一套
    public static string Say(string key) => InWest && LM.Has(key + WestSuffix) ? LM.Get(key + WestSuffix) : LM.Get(key);

    // 盯着穿越者的国家：西方各国，或信教会的国家
    private static bool Watchful(Kingdom kingdom) =>
        kingdom?.data != null && !kingdom.isRekt() && !kingdom.wild && (WesternTerms.Western(kingdom) || Papal(kingdom));

    private static bool Papal(Kingdom kingdom) => kingdom.religion != null && ReligionFaith.IsPapal(kingdom.religion);

    // 世上有教廷就叫教廷的疑心，没有就叫列国的戒心
    public static string SuspicionTitle(TransmigrantState state) => LM.Get(!state.western ? "senate_suspicion"
        : World.world.religions.list.Any(PapacySystem.HasSee) ? "senate_suspicion_see" : "senate_suspicion_powers");

    #region 特许状

    // 发特许状的君主；开战、亡国、宣布共和后就没有了
    public static Kingdom Patron(Kingdom kingdom)
    {
        TransmigrantState state = Of(kingdom);
        if (state == null || !state.western || state.patron_id < 0) return null;
        Kingdom patron = World.world.kingdoms.get(state.patron_id);
        return patron?.data != null && !patron.isRekt() && !patron.isEnemy(kingdom) ? patron : null;
    }

    private static void Charter(Kingdom kingdom, TransmigrantState state)
    {
        if (state.revealed) return;
        AosongRules rules = AosongRules.Config;
        if (Patron(kingdom) is Kingdom patron)
        {
            bool broke = kingdom.GetMoney() < rules.charter_due;
            if (!broke && !Exposed(state))
            {
                kingdom.SubMoney(rules.charter_due, TreasuryCategory.Diplomacy);
                patron.AddMoney(rules.charter_due, TreasuryCategory.Diplomacy);
                return;
            }
            state.patron_id = -1L;
            TranslateHelper.LogMajor(string.Format(LM.Get(broke ? "transmigrant_charter_lapsed_history" : "transmigrant_charter_revoked_history"),
                kingdom.GetKingdomFullName(), patron.GetKingdomFullName()), kingdom);
            return;
        }
        state.patron_id = -1L;
        if (Exposed(state) || kingdom.GetMoney() < rules.charter_cost * 2) return;
        // 疑心重了，先找不奉教廷的君主
        bool wary = state.suspicion >= rules.coalition_from;
        Kingdom host = Around(kingdom, rules.lord_reach).Where(entry => Watchful(entry.realm) && !entry.realm.isEnemy(kingdom))
            .OrderByDescending(entry => wary && !Papal(entry.realm)).ThenBy(entry => entry.distance).ThenBy(entry => entry.realm.id)
            .Select(entry => entry.realm).FirstOrDefault();
        if (host == null) return;
        kingdom.SubMoney(rules.charter_cost, TreasuryCategory.Diplomacy);
        host.AddMoney(rules.charter_cost, TreasuryCategory.Diplomacy);
        state.patron_id = host.id;
        // 门户里不能有这位君主的城，重新挑
        state.gateways = null;
        TranslateHelper.LogMajor(string.Format(LM.Get("transmigrant_charter_history"), kingdom.GetKingdomFullName(), host.GetKingdomFullName()), kingdom);
    }

    // 离自家的城 reach 地块以内有城的外国，和最近的距离
    private static List<(Kingdom realm, int distance)> Around(Kingdom kingdom, int reach)
    {
        List<City> homes = NavalRealm(kingdom).SelectMany(realm => realm.cities).Where(city => city?.data != null && !city.isRekt()).ToList();
        var near = new Dictionary<Kingdom, int>();
        foreach (City city in World.world.cities.list)
        {
            Kingdom other = city?.kingdom;
            if (city?.data == null || city.isRekt() || other?.data == null || other.isRekt() || other == kingdom ||
                other.IsInSameEmpire(kingdom) || ColonySystem.Bound(kingdom, other)) continue;
            if (Nearest(homes, city, out int distance) == null || distance > reach) continue;
            if (!near.TryGetValue(other, out int had) || distance < had) near[other] = distance;
        }
        return near.Select(entry => (entry.Key, entry.Value)).ToList();
    }

    #endregion

    #region 军火与难民

    private static void SellArms(Kingdom kingdom, TransmigrantState state)
    {
        state.arms_clients = new List<long>();
        if (state.stage < 2) return;
        AosongRules rules = AosongRules.Config;
        int earned = 0;
        foreach (Kingdom buyer in SeaTradePartners(kingdom).Where(other => other.hasEnemies() && !other.isEnemy(kingdom))
                     .OrderByDescending(other => other.GetMoney()).ThenBy(other => other.id).Take(rules.arms_clients_max).ToList())
        {
            int paid = Mathf.FloorToInt(rules.ArmsSale(buyer.GetMoney()));
            if (paid <= 0) continue;
            buyer.SubMoney(paid, TreasuryCategory.Military);
            kingdom.AddMoney(paid, TreasuryCategory.PublicTrade);
            state.arms_clients.Add(buyer.id);
            earned += paid;
        }
        if (state.arms_clients.Count > 0)
            TranslateHelper.LogEventOnly(string.Format(LM.Get("transmigrant_arms_history"), kingdom.GetKingdomFullName(), state.arms_clients.Count, earned), kingdom);
    }

    private static bool BoughtArms(Kingdom kingdom) =>
        kingdom != null && Of(Active()) is { western: true, arms_clients: { Count: > 0 } clients } && clients.Contains(kingdom.id);

    // 战争难民、受宗教迫害的人来得更多
    private static float Haven(TransmigrantState state, City from)
    {
        if (!state.western) return 1f;
        float factor = from.kingdom.hasEnemies() ? AosongRules.Config.haven_war : 1f;
        return ReligiousPersecution.StabilityLoss(from) > 0f ? factor * AosongRules.Config.haven_faith : factor;
    }

    #endregion

    #region 列强讨伐

    private static void Coalition(Kingdom kingdom, TransmigrantState state, int year)
    {
        AosongRules rules = AosongRules.Config;
        // 疑心满了，正打着别的仗也来：西方各国常年有战事，等都闲下来就永远来不了
        bool certain = Exposed(state);
        if (state.stage < 2 || !certain && kingdom.hasEnemies() || state.suspicion < rules.coalition_from ||
            state.siege_year > 0 && year - state.siege_year < rules.siege_gap) return;
        if (!certain && Random.value >= rules.SiegeChance(state.suspicion, false)) return;
        // 发特许状的君主有互不开战的约，自然不在内
        List<Kingdom> powers = Around(kingdom, rules.coalition_reach).Where(entry => Watchful(entry.realm) &&
                (certain ? !entry.realm.isEnemy(kingdom) : !entry.realm.hasEnemies()) && !Terminal.TerminalHost.Governs(entry.realm) && !CorpsSystem.CannotFundWar(entry.realm) &&
                ArmyOf(entry.realm) >= rules.siege_min_army && !WarGate.Forbidden(entry.realm, kingdom))
            .OrderBy(entry => entry.distance).ThenBy(entry => entry.realm.id).Select(entry => entry.realm).ToList();
        Kingdom leader = powers.FirstOrDefault(power => WarReach.MayDeclare(power, kingdom, WarTypeLibrary.normal));
        if (leader == null) return;
        War war = World.world.diplomacy.startWar(leader, kingdom, WarTypeLibrary.normal);
        if (war?.data == null) return;
        WarGoalSystem.Preset(war, WarGoal.赔款);
        state.siege_war_id = war.data.id;
        state.siege_year = year;
        var names = new List<string> { leader.GetKingdomName() };
        float ours = TheatreMight(kingdom, null), theirs = TheatreMight(leader, null);
        foreach (Kingdom power in powers)
        {
            if (names.Count >= rules.coalition_max || theirs >= ours * rules.coalition_odds) break;
            if (power == leader || war.hasKingdom(power)) continue;
            war.joinAttackers(power);
            if (!war.hasKingdom(power)) continue;
            theirs += TheatreMight(power, null);
            names.Add(power.GetKingdomName());
        }
        TranslateHelper.LogMajor(string.Format(LM.Get("transmigrant_coalition_history"), string.Join(LM.Get("list_separator"), names),
            kingdom.GetKingdomFullName()), kingdom);
    }

    private static void CoalitionEnded(Kingdom ours, TransmigrantState state, Kingdom leader, WarWinner winner)
    {
        AosongRules rules = AosongRules.Config;
        ShiftSuspicion(state, winner == WarWinner.Defenders ? rules.coalition_won : rules.suspicion_lost);
        if (winner != WarWinner.Defenders) return;
        state.powers_repelled = true;
        TranslateHelper.LogMajor(string.Format(LM.Get("transmigrant_coalition_won_history"), ours.GetKingdomFullName(),
            leader?.data == null ? "" : leader.GetKingdomName()), ours);
    }

    #endregion

    #region 共和与联合

    private static int RealmCities(Kingdom kingdom) => NavalRealm(kingdom).Sum(realm => realm.cities.Count);

    // 打退过列强，或城够多了：不再奉任何君主。大事在 Stage 里记
    private static void Proclaim(Kingdom kingdom, TransmigrantState state)
    {
        if (state.revealed || state.stage < 3 || !state.powers_repelled && RealmCities(kingdom) < AosongRules.Config.republic_cities) return;
        state.revealed = true;
        state.patron_id = -1L;
        // 没有君主的国家，惊动了各国君主
        ShiftSuspicion(state, AosongRules.Config.republic_alarm);
        Milestones(kingdom, state, Date.getCurrentYear());
    }

    // 联合共和国的条件：打退过列强，城也够多
    private static bool UnionReady(TransmigrantState state) =>
        state.powers_repelled && Active() is Kingdom ours && RealmCities(ours) >= AosongRules.Config.union_cities;

    // 宣布共和以后，每年至多一个邻近小邦来投
    private static void WelcomeStates(Kingdom kingdom, TransmigrantState state)
    {
        AosongRules rules = AosongRules.Config;
        if (!state.revealed || kingdom.hasEnemies() || Random.value >= rules.union_chance) return;
        Empire union = kingdom.GetEmpire();
        if (union?.CoreKingdom != kingdom) return;
        float might = TheatreMight(kingdom, null);
        Kingdom small = Around(kingdom, rules.union_reach).Where(entry => WesternTerms.Western(entry.realm) && !entry.realm.wild &&
                !entry.realm.IsInEmpire() && !entry.realm.hasEnemies() && ColonySystem.MetropoleOf(entry.realm) == null &&
                entry.realm.cities.Count > 0 && entry.realm.cities.Count <= rules.union_size && !Terminal.TerminalHost.Governs(entry.realm) &&
                (entry.realm.religion == null || PapacySystem.Papacy(entry.realm.religion) != entry.realm) &&
                TheatreMight(entry.realm, null) * rules.union_odds <= might)
            .OrderBy(entry => entry.distance).ThenBy(entry => entry.realm.id).Select(entry => entry.realm).FirstOrDefault();
        if (small == null) return;
        string name = small.GetKingdomFullName();
        union.join(small, true, true);
        if (small.GetEmpire() == union)
            TranslateHelper.LogMajor(string.Format(LM.Get("transmigrant_union_join_history"), name, kingdom.GetKingdomFullName()), kingdom);
    }

    #endregion

    #region 地名

    // 离这块地最近的外国城(lord_reach 地块以内)
    private static City LocalCity(TileZone zone, Kingdom except = null)
    {
        City near = null;
        int best = AosongRules.Config.lord_reach + 1;
        foreach (City city in World.world.cities.list)
        {
            TileZone at = city?.data == null || city.isRekt() || except != null && city.kingdom == except ? null : city.getTile()?.zone;
            if (at == null) continue;
            int distance = Mathf.Abs(at.x - zone.x) + Mathf.Abs(at.y - zone.y);
            if (distance >= best) continue;
            best = distance;
            near = city;
        }
        return near;
    }

    // 新城用当地原有村镇的名字(同地图上写的，镇在先，再取近的)；开局还没有村镇，就照当地村镇的起法起一个
    private static string LocalName(City city, TileZone zone, City local)
    {
        if (local != null)
        {
            RuralSettlement place = RuralSettlementSystem.InCity(local).Concat(RuralSettlementSystem.InCity(city))
                .Where(settlement => settlement != null && !settlement.fort && !settlement.cleared && settlement.ruined_at < 0d)
                .OrderByDescending(settlement => settlement.town)
                .ThenBy(settlement => Mathf.Abs(settlement.x - zone.centerTile.x) + Mathf.Abs(settlement.y - zone.centerTile.y)).FirstOrDefault();
            string name = SettlementNaming.Name(place, local, place?.town ?? true, null, place == null ? city.id : 0L);
            if (!string.IsNullOrWhiteSpace(name)) return name;
        }
        string culture = local == null ? null : CultureService.GetMainCulture(local, false);
        return CultureService.ResolveCulturalCityName(city, null, CultureService.IsValidCulture(culture) ? culture : Culture, out string made, out _) ? made : null;
    }

    #endregion
}
