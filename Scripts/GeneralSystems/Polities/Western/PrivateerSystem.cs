using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 西方各国的私掠与海上争霸(远洋航海以后，到近代化为止；按国记账，帝国只记中央)：
//   · 打着仗发私掠状：港口商人自己凑船去抢敌国的港口与商路，抢来的国库分一份，其余归本国港口；对方战船多就折船；
//   · 被抢的港口一年里商路少赚，敌国的水师封锁照旧断商路(见 NavySystem)；
//   · 议和后有的不肯收手，成了海盗，谁的商船都抢，慢慢被水师剿散；被抢的国记恨；
//   · 两国的港口都靠同一国做买卖，年年争，争得凶了水师强的一方为通商开战。
public static class PrivateerSystem
{
    private const string Tech = "ocean_navigation";

    private static PrivateerRules Rules => PrivateerRules.Config;
    private static double Now => World.world.getCurWorldTime();
    private static float Roll => UnityEngine.Random.value;
    private static bool Alive(Kingdom kingdom) => kingdom?.data != null && !kingdom.isRekt() && !kingdom.wild;
    private static int Since(double time) => time < 0d ? 1000 : Date.getYearsSince(time);
    private static int _months;

    public static void ResetWorldState() => _months = 0;

    // 自己做主的西方海上国家：帝国的成员听中央的，不单算
    public static bool Applies(Kingdom kingdom) => Rules.enabled && CityPopulationSystem.AbstractPopulationEnabled && CorpsSystem.Enabled && Alive(kingdom) && kingdom.capital != null &&
        (!kingdom.IsInEmpire() || kingdom.IsEmpire()) && !ColonySystem.IsColony(kingdom) && WesternRealm.Applies(kingdom) && !StateModernization.IsModernPower(kingdom) && TechnologySystem.RealmHasTech(kingdom, Tech);

    public static PrivateerState Of(Kingdom kingdom) => Alive(kingdom) ? kingdom.GetOrCreate().privateers : null;

    // 本国连同听中央的各国、各殖民地的港口
    private static List<City> Ports(Kingdom kingdom) => NavySystem.Sides(kingdom).Concat(ColonySystem.ColoniesOf(kingdom)).SelectMany(NavySystem.Ports).Distinct().ToList();

    // 值得下手的港口：离本国的港口够近、抢得到钱
    private static List<City> Targets(List<City> home, IEnumerable<City> ports, float ships)
    {
        float range = MapBox.width * Rules.raid_range;
        return ports.Where(port => Merchants.Alive(port) && Rules.Loot(Merchants.Cash(port), ships) >= Rules.least_loot && port.getTile() is { } tile &&
            home.Any(own => own.getTile() is { } from && Toolbox.SquaredDistTile(from, tile) <= range * range)).ToList();
    }

    // 刚被抢过的港口，商路少赚(见 TradeRouteSystem.Settle)
    public static float TradeFactor(City city) => city?.data != null && city.GetOrCreate().privateer_raided_at is var at and >= 0d && Now >= at && Date.getMonthsSince(at) < Rules.raided_months ? Rules.raided_trade : 1f;

    // 各港口在哪里做买卖：有商路的是商路那头；没有码头、走不了商路的(纯净地图没人盖)，是附近最富的外国港口
    private static List<City> Markets(Kingdom kingdom, List<City> ports)
    {
        float range = MapBox.width * Rules.raid_range;
        List<City> abroad = null;
        var markets = new List<City>();
        foreach (City port in ports)
        {
            City market = World.world.cities.get(TradeRouteSystem.PartnerOf(port));
            if (!Merchants.Alive(market) && port.getTile() is { } from)
            {
                abroad ??= World.world.cities.list.Where(city => Merchants.Alive(city) && !city.kingdom.wild && Top(city.kingdom) != Top(kingdom) && NavySystem.IsPort(city))
                    .OrderByDescending(Merchants.Cash).ThenBy(city => city.id).ToList();
                market = abroad.FirstOrDefault(city => city.getTile() is { } tile && Toolbox.SquaredDistTile(from, tile) <= range * range);
            }
            if (Merchants.Alive(market)) markets.Add(market);
        }
        return markets;
    }

    // 被抢的记恨，争商路的不和(好感，见 EmpireCraftOpinionAddition)
    public static int Opinion(Kingdom main, Kingdom target) => Math.Min(Grudge(main, target), Grudge(target, main));

    private static int Grudge(Kingdom raider, Kingdom other)
    {
        if (Of(raider) is not { } state) return 0;
        return (state.victim == other.id && Since(state.victim_at) < Rules.opinion_years ? -Rules.opinion : 0) + (state.rival == other.id && state.rivalry >= Rules.rival_at * 0.5f ? -Rules.rival_opinion : 0);
    }

    #region 每月

    public static void Monthly()
    {
        int gap = Math.Max(1, Rules.raid_months);
        _months++;
        foreach (Kingdom kingdom in World.world.kingdoms.list.ToList())
        {
            if (!Alive(kingdom) || (_months + kingdom.id) % gap != 0) continue;
            try
            {
                if (Applies(kingdom)) Season(kingdom);
                else if (Of(kingdom) != null) kingdom.GetOrCreate().privateers = null;
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][私掠] {kingdom.data?.name} 结算失败: {exception}");
            }
        }
    }

    // 正在打的有海港的敌国；起兵造反的不算
    private static List<Kingdom> Foes(Kingdom kingdom) => kingdom.getWars().Where(war => war?.data != null && !war.hasEnded())
        .SelectMany(war => war._list_attackers.Contains(kingdom) ? war._list_defenders : war._list_attackers)
        .Where(foe => Alive(foe) && foe != kingdom && !CorpsSystem.Insurgent(foe) && NavySystem.Ports(foe).Any()).Distinct().ToList();

    private static void Season(Kingdom kingdom)
    {
        List<Kingdom> foes = Foes(kingdom);
        PrivateerState state = Of(kingdom);
        if (foes.Count > 0 && state is not { licensed: true })
        {
            List<City> ports = Ports(kingdom);
            if (ports.Count == 0 || Targets(ports, foes.SelectMany(NavySystem.Ports), Rules.Ships(ports.Count)).Count == 0 || Roll >= Rules.Licence(NavySystem.Warships(kingdom), foes.Max(NavySystem.Warships))) return;
            state = kingdom.GetOrCreate().privateers ??= new PrivateerState();
            Outfit(kingdom, state, ports);
            return;
        }
        if (state == null) return;
        if (foes.Count == 0 && state.licensed) Recall(kingdom, state);
        if (state.licensed) Raid(kingdom, state, foes.SelectMany(NavySystem.Ports));
        else if (state.pirates)
        {
            // 海盗谁都抢，自己人也抢；水师在剿
            Raid(kingdom, state, Prey(kingdom));
            state.ships = Rules.Fade(state.ships, NavySystem.Warships(kingdom));
            if (state.ships >= 1f) return;
            state.pirates = false;
            state.ships = 0f;
            Tell(kingdom, "privateer_hunted", kingdom.GetKingdomName());
        }
    }

    // 发私掠状：商人凑钱装船
    private static void Outfit(Kingdom kingdom, PrivateerState state, List<City> ports)
    {
        float want = Math.Max(0f, Rules.Ships(ports.Count) - (state.pirates ? state.ships : 0f));
        foreach (City port in ports.OrderByDescending(Merchants.Cash).ThenBy(port => port.id))
        {
            if (want < 1f) break;
            int built = (int)Math.Min(Math.Min(want, Rules.ships_per_port), Merchants.Cash(port) / Math.Max(1, Rules.outfit));
            if (built <= 0) continue;
            Merchants.Take(port, built * (long)Rules.outfit);
            state.ships += built;
            want -= built;
        }
        if (state.ships < 1f) return;
        state.licensed = true;
        state.pirates = false;
        Tell(kingdom, "privateer_licensed", kingdom.GetKingdomName(), (int)state.ships);
    }

    // 仗打完了：收回私掠状；有的不肯收手
    private static void Recall(Kingdom kingdom, PrivateerState state)
    {
        state.licensed = false;
        if (state.ships >= Rules.pirate_least && Roll < Rules.stay)
        {
            state.pirates = true;
            state.ships *= 0.6f;
            Tell(kingdom, "privateer_pirates", kingdom.GetKingdomName());
            return;
        }
        state.ships = 0f;
    }

    // 海盗下手的地方：本国港口的商路对面，没有就是本国港口
    private static IEnumerable<City> Prey(Kingdom kingdom)
    {
        List<City> ports = Ports(kingdom), far = Markets(kingdom, ports).Distinct().ToList();
        return far.Count > 0 ? far : ports;
    }

    private static void Raid(Kingdom kingdom, PrivateerState state, IEnumerable<City> ports)
    {
        if (state.ships < 1f) return;
        // 先挑钱多的下手
        List<City> home = Ports(kingdom);
        List<City> rich = Targets(home, ports, state.ships).OrderByDescending(Merchants.Cash).ThenBy(port => port.id).Take(3).ToList();
        if (rich.Count == 0) return;
        City target = rich[UnityEngine.Random.Range(0, rich.Count)];
        int guards = PirateSystem.Warships(PirateSystem.Navies(target.kingdom), PirateSystem.Waters(target));
        if (Roll >= Rules.Odds(state.ships, guards))
        {
            if (guards > 0) state.ships = Rules.Lost(state.ships);
            return;
        }
        long loot = Merchants.Take(target, Rules.Loot(Merchants.Cash(target), state.ships));
        if (loot <= 0L) return;
        target.GetOrCreate().privateer_raided_at = Now;
        if (target.kingdom != kingdom)
        {
            bool fresh = state.victim != target.kingdom.id || Since(state.victim_at) >= 1;
            state.victim = target.kingdom.id;
            state.victim_at = Now;
            if (fresh) Tell(kingdom, state.licensed ? "privateer_raid" : "privateer_pirate_raid", kingdom.GetKingdomName(), target.GetCityName(), MoneyDisplay.Format(loot));
        }
        state.haul += loot;
        // 海盗抢的不交国库
        long crown = state.licensed || home.Count == 0 ? (long)(loot * (double)(home.Count == 0 ? 1f : Rules.crown_share)) : 0L;
        if (crown > 0L) kingdom.AddMoney(Merchants.Int(crown), TreasuryCategory.Prize);
        if (home.Count > 0) Merchants.Give(home[UnityEngine.Random.Range(0, home.Count)], loot - crown);
    }

    #endregion

    #region 争商路

    // 每年：两国的港口都往同一国跑的结成对手(RoyalHouseSystem.YearStages)
    public static void Rivalries()
    {
        if (!Rules.enabled) return;
        // 各海上国家：靠哪几国做买卖、几条商路
        var trades = new Dictionary<Kingdom, Dictionary<long, int>>();
        foreach (Kingdom kingdom in World.world.kingdoms.list)
            if (Applies(kingdom) && NavySystem.Warships(kingdom) >= Rules.rival_warships)
                trades[kingdom] = Markets(kingdom, Ports(kingdom))
                    .GroupBy(city => Top(city.kingdom).id).Where(group => group.Key != kingdom.id).ToDictionary(group => group.Key, group => group.Count());
        foreach (Kingdom kingdom in World.world.kingdoms.list.ToList())
        {
            if (!Alive(kingdom)) continue;
            trades.TryGetValue(kingdom, out Dictionary<long, int> mine);
            // 争得最凶的那一国：同一处市场上两家商路合计最多；结了盟的不争
            Kingdom rival = mine == null ? null : trades.Where(pair => pair.Key != kingdom && Rules.Peers(NavySystem.Warships(kingdom), NavySystem.Warships(pair.Key)) && !DiplomacyLedger.Allied(kingdom, pair.Key) && pair.Value.Keys.Any(mine.ContainsKey))
                .OrderByDescending(pair => pair.Value.Where(item => mine.ContainsKey(item.Key)).Sum(item => item.Value + mine[item.Key])).ThenBy(pair => pair.Key.id).Select(pair => pair.Key).FirstOrDefault();
            PrivateerState state = Of(kingdom);
            if (rival == null && state == null) continue;
            state ??= kingdom.GetOrCreate().privateers = new PrivateerState();
            if (rival != null && state.rival != rival.id && state.rivalry <= Rules.rival_fade)
            {
                state.rival = rival.id;
                state.rivalry = 0f;
            }
            Kingdom foe = World.world.kingdoms.get(state.rival);
            bool same = Alive(foe) && mine != null && trades.TryGetValue(foe, out Dictionary<long, int> theirs) && theirs.Keys.Any(mine.ContainsKey);
            float before = state.rivalry;
            state.rivalry = Rules.Rivalry(before, same);
            if (!same) continue;
            if (before < Rules.rival_at && state.rivalry >= Rules.rival_at) Tell(kingdom, "privateer_rivals", kingdom.GetKingdomName(), foe.GetKingdomName());
            if (!Terminal.TerminalHost.Governs(kingdom)) Contest(kingdom, state, foe);
        }
    }

    private static Kingdom Top(Kingdom kingdom) => kingdom.GetEmpire()?.CoreKingdom is { } core && Alive(core) ? core : kingdom;

    // 水师强的一方为商路开战，所求是对方开港通商。比的是水师，不看有没有宣称
    private static void Contest(Kingdom kingdom, PrivateerState state, Kingdom foe)
    {
        if (EstatesSystem.Fighting(kingdom) || Roll >= Rules.RivalWar(state.rivalry, NavySystem.Warships(kingdom), NavySystem.Warships(foe), Since(state.war_at)) ||
            CorpsSystem.Unpaid(kingdom) || EstatesSystem.RefusesWar(kingdom) || !WarGate.CanDeclare(kingdom, foe, powerChecked: true) || !WarReach.Reachable(kingdom, foe)) return;
        state.war_at = Now;
        if (!WarMuster.Declare(kingdom, foe, EmpireWarType.None, WarGoal.通商, locked: true, gate: WarMuster.Gate.PowerChecked)) return;
        state.rivalry = Rules.rival_at * 0.5f;
        Tell(kingdom, "privateer_trade_war", kingdom.GetKingdomName(), foe.GetKingdomName());
    }

    #endregion

    // 国家悬停
    public static string Text(Kingdom kingdom)
    {
        if (Of(kingdom) is not { } state || !Rules.enabled) return null;
        var parts = new List<string>();
        if (state.licensed) parts.Add(string.Format(LM.Get("privateer_text"), (int)state.ships));
        else if (state.pirates) parts.Add(string.Format(LM.Get("privateer_text_pirates"), (int)state.ships));
        if (state.haul > 0L) parts.Add(string.Format(LM.Get("privateer_text_haul"), MoneyDisplay.Format(state.haul)));
        if (state.rivalry >= Rules.rival_at * 0.5f && World.world.kingdoms.get(state.rival) is { } rival && Alive(rival))
            parts.Add(string.Format(LM.Get("privateer_text_rival"), rival.GetKingdomName(), state.rivalry.ToString("0")));
        return parts.Count == 0 ? null : string.Join(LM.Get("list_separator"), parts);
    }

    private static void Tell(Kingdom kingdom, string key, params object[] args)
    {
        string text = string.Format(LM.Get(key), args);
        TranslateHelper.LogEventMessage(text, kingdom);
        LogService.LogInfo($"[EmpireCraft][私掠] {text}");
    }
}
