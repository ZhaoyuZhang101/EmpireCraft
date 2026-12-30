using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 会战(用户 2026-12-18 "接战的时候别乱走加入到一场战役中来""像 CK3 一样""后面赶来的就加进去")：
//   · 两边的军在一座城下碰上就开一场会战，一城一场。参战的军站定了打，每月分派不再动它们；
//   · 近处腾得出手的军都赶来(见 BattleRules.join_zones)，到了就在这一仗里；奉手令的、正守着别处受攻之城的不抽；
//   · 打着的时候战线不动，打到一边撑不住为止：败的一边溃退，胜的一边放开，由它往前推、收复；
//   · 战力看人数、组织度、老兵、兵种、补给、统领与统帅(见 ResolveCity)；
//   · 打到城池跟前，守方有城防，攻方看胜算、城中存粮、自己的补给与火炮，每月定强攻还是围困(见 SiegeRules.Choose)。
// 不存档：读档后各军的任务、位置都在，下一次月结照样接上
public static partial class FrontSystem
{
    private sealed class Engagement
    {
        public long City, Owner;
        public int Zone, Months;
        // 强攻了几个月(围困的月份不算)
        public int Storming;
        // 退守城里的军(见 FrontSystem.Garrison)
        public readonly HashSet<long> Shut = new();
        public double Fought;
        // 开打以来两边各折了多少人(战报用)
        public float LostAttack, LostDefend;
        // 参战的、正赶来的：军团 → 是不是攻方
        public readonly Dictionary<long, bool> Members = new();
    }

    private static readonly Dictionary<long, Engagement> Engagements = new();
    private static readonly Dictionary<long, Engagement> EngagementOf = new();
    // 打到城下的各城眼下是不是围困(没有这一条就是没打到城下)
    private static readonly Dictionary<long, bool> Investing = new();
    // 守军上回派到那座城是哪个月
    private static readonly Dictionary<long, double> PostedAt = new();

    // 各军眼下这一路攻势是哪个月开始的
    private static readonly Dictionary<long, double> AttackSince = new();

    // 攻方刚打赢会战的城：赢的是哪一家、哪个月赢的(趁胜追击，见 PursuitPace)
    private static readonly Dictionary<long, (long winner, double at)> Pursuits = new();

    // 眼下没有军队守着的、正在被攻的城
    private static readonly HashSet<long> Undefended = new();

    private static void ResetEngagements()
    {
        LogisticsSystem.ResetRoutes();
        Undefended.Clear();
        ResetResolve();
        Pursuits.Clear();
        AttackSince.Clear();
        Engagements.Clear();
        EngagementOf.Clear();
        Investing.Clear();
        PostedAt.Clear();
    }

    // 这支军在一场会战里(连赶去的路上)
    public static bool InEngagement(CorpsData corps) => corps != null && EngagementOf.ContainsKey(corps.id);

    private static bool Stands(CorpsData corps) => corps.org > RetreatOrg && corps.strength >= 1f;

    private static void Leave(long corps)
    {
        if (EngagementOf.TryGetValue(corps, out Engagement battle)) battle.Members.Remove(corps);
        EngagementOf.Remove(corps);
    }

    // 换了东家的军(投敌、被收编、拥兵自立)：不再算原来那一边的
    internal static void LeaveEngagement(CorpsData corps)
    {
        if (corps != null) Leave(corps.id);
    }

    // 派到这座城、还没到城下的军(提示框列"在途")：上回结算没算进兵力，就是地图上围在附近的那些兵牌。
    // 会战里赶来的也算；攻守按会战里记的，没记的按与城主敌友。提示框每帧都问，半秒(真实时间)重算一次
    private static (long city, float at, EnRouteView view) _enRoute = (-1L, -1f, default);

    public struct EnRouteView
    {
        public int AttackCorps, DefendCorps;
        public float AttackMen, DefendMen;
        // 最先到的还要几个月(渡海、走不动的看不出来，0)
        public int AttackEta, DefendEta;
    }

    public static EnRouteView EnRoute(City city)
    {
        if (city?.data == null || city.kingdom == null) return default;
        float now = Time.unscaledTime;
        if (_enRoute.city == city.id && now >= _enRoute.at && now - _enRoute.at < 0.5f) return _enRoute.view;
        var view = new EnRouteView();
        foreach ((Kingdom _, CorpsData corps, bool attacking) in Coming(city))
        {
            int eta = CorpsSystem.EtaMonths(corps);
            if (attacking)
            {
                if (eta > 0 && (view.AttackEta == 0 || eta < view.AttackEta)) view.AttackEta = eta;
                view.AttackCorps++;
                view.AttackMen += corps.strength;
            }
            else
            {
                if (eta > 0 && (view.DefendEta == 0 || eta < view.DefendEta)) view.DefendEta = eta;
                view.DefendCorps++;
                view.DefendMen += corps.strength;
            }
        }
        _enRoute = (city.id, now, view);
        return view;
    }

    // 在途的各支军(同上)，攻守各算哪一边
    public static IEnumerable<(Kingdom kingdom, CorpsData corps, bool attacking)> Coming(City city)
    {
        if (city?.data == null || city.kingdom == null) yield break;
        Engagements.TryGetValue(city.id, out Engagement battle);
        foreach ((Kingdom kingdom, CorpsData corps) in CorpsSystem.All())
        {
            bool member = false, attacking = false;
            if (battle != null && battle.Members.TryGetValue(corps.id, out attacking)) member = true;
            else if (corps.sector_city_id == city.id && corps.task is "attack" or "defend") attacking = Hostile(kingdom, city.kingdom);
            else continue;
            if (corps.strength < 1f || !corps.embarked && Arrived(corps) && (member || corps.sector_city_id == city.id)) continue;
            yield return (kingdom, corps, attacking);
        }
    }

    private static void Close(Engagement battle)
    {
        foreach (long id in battle.Members.Keys.ToList()) EngagementOf.Remove(id);
        battle.Members.Clear();
        Engagements.Remove(battle.City);
    }

    private static void Enlist(Engagement battle, CorpsData corps, bool attacking)
    {
        if (EngagementOf.TryGetValue(corps.id, out Engagement other) && other != battle) other.Members.Remove(corps.id);
        battle.Members[corps.id] = attacking;
        EngagementOf[corps.id] = battle;
    }

    // 月初：城没了、易了主、停了战、一个多月没打起来的会战散了；撑不住的、被围的、上了船的、另有手令的军离开
    private static void PruneEngagements(double now)
    {
        if (Investing.Count > 0)
            foreach (long id in Investing.Keys.Where(id => !Battles.ContainsKey(id)).ToList()) Investing.Remove(id);
        if (PostedAt.Count > 4096) PostedAt.Clear();
        if (AttackSince.Count > 4096) AttackSince.Clear();
        Undefended.RemoveWhere(id => !Battles.ContainsKey(id));
        if (Pursuits.Count > 0)
            foreach (long id in Pursuits.Where(pair => !Pursuing(pair.Value.at)).Select(pair => pair.Key).ToList()) Pursuits.Remove(id);
        if (Engagements.Count == 0) return;
        var all = new Dictionary<long, (Kingdom kingdom, CorpsData corps)>();
        foreach ((Kingdom kingdom, CorpsData corps) in CorpsSystem.All()) all[corps.id] = (kingdom, corps);
        foreach (Engagement battle in Engagements.Values.ToList())
        {
            City city = World.world.cities.get(battle.City);
            Kingdom owner = city?.data == null || city.isRekt() ? null : city.kingdom;
            if (owner == null || owner.id != battle.Owner || now < battle.Fought || WarMonthsSince(battle.Fought) > 2)
            {
                Close(battle);
                continue;
            }
            bool attackers = false, holders = false;
            foreach (KeyValuePair<long, bool> member in battle.Members.ToList())
            {
                if (!all.TryGetValue(member.Key, out var entry) || !Stays(entry.kingdom, entry.corps, city, member.Value))
                {
                    Leave(member.Key);
                    continue;
                }
                if (member.Value) attackers = true;
                else holders = true;
            }
            if (!attackers || !holders) Close(battle);
        }
    }

    private static bool Stays(Kingdom kingdom, CorpsData corps, City city, bool attacking)
    {
        if (corps.strength < 1f || corps.embarked || corps.pocket_months > 0 || corps.task == "retreat" || CorpsAttachment.Attached(corps) ||
            corps.sector_city_id != city.id || (attacking ? !Hostile(kingdom, city.kingdom) : !Friendly(kingdom, city.kingdom))) return false;
        if (corps.org <= RetreatOrg && !CorpsSystem.Insurgent(kingdom))
        {
            Retreat(kingdom, corps);
            return false;
        }
        City ordered = CorpsDirectOrders.Target(kingdom, corps);
        return ordered == null || ordered == city;
    }

    // 近处腾得出手的军赶来(每国分派之前)
    private static void JoinEngagements(Kingdom kingdom, List<CorpsData> list)
    {
        if (Engagements.Count == 0) return;
        bool insurgent = CorpsSystem.Insurgent(kingdom);
        City hold = CorpsCommandSystem.HoldCity(kingdom);
        float reach = BattleRules.Config.join_zones;
        foreach (CorpsData corps in list)
        {
            if (InEngagement(corps) || CorpsAttachment.Attached(corps) || corps.embarked || corps.pocket_months > 0 || corps.strength < 1f ||
                corps.org < ReadyOrg && !insurgent || corps.task == "retreat" && !insurgent || PalaceArmySystem.Refuses(corps) ||
                CorpsDirectOrders.Has(corps)) continue;
            // 正守着受攻的另一座城、奉命固守的不抽
            if (corps.task == "defend" && (hold != null && corps.sector_city_id == hold.id ||
                                           MonthPressure.ContainsKey(corps.sector_city_id) && !Engagements.ContainsKey(corps.sector_city_id))) continue;
            TileZone at = CorpsSystem.Zone(corps);
            if (at == null) continue;
            Engagement best = null;
            City bestCity = null;
            bool attacking = false;
            float nearest = float.MaxValue;
            foreach (Engagement battle in Engagements.Values)
            {
                City city = World.world.cities.get(battle.City);
                TileZone site = CorpsSystem.ZoneById(battle.Zone);
                if (city?.kingdom == null || site == null) continue;
                bool hostile = Hostile(kingdom, city.kingdom);
                if (!hostile && !Friendly(kingdom, city.kingdom)) continue;
                float distance = CorpsSystem.ZoneDistance(at, site);
                // 本来就往这里来的不论远近
                if (corps.sector_city_id == city.id && corps.task == (hostile ? "attack" : "defend")) distance = Mathf.Min(distance, reach) - reach;
                if (distance > reach || distance >= nearest || !FormationSystem.WithinReach(corps, city) ||
                    hostile && MusterSystem.Mustering(kingdom, city.kingdom) || SuppressionSystem.BarsBattle(kingdom, corps, city, site, hostile) || !CorpsSystem.SameLand(at, site) || !Walkable(kingdom, corps, site)) continue;
                best = battle;
                bestCity = city;
                attacking = hostile;
                nearest = distance;
            }
            if (best == null) continue;
            string task = attacking ? "attack" : "defend";
            if (corps.task != task || corps.sector_city_id != bestCity.id)
            {
                corps.entrench = 0f;
                corps.task = task;
                corps.sector_city_id = bestCity.id;
                corps.target_zone_id = Muster(kingdom, corps, best, bestCity, attacking);
            }
            Enlist(best, corps, attacking);
        }
    }

    // 赶来的军落在哪块地：自己这一边已经在打的几块里军最少的一块
    private static int Muster(Kingdom kingdom, CorpsData corps, Engagement battle, City city, bool attacking)
    {
        var load = new Dictionary<int, int>();
        var zones = new List<TileZone>();
        foreach (KeyValuePair<long, bool> member in battle.Members)
        {
            if (member.Value != attacking || !JoinIndex.TryGetValue(member.Key, out CorpsData ally) || CorpsSystem.ZoneById(ally.target_zone_id) is not { } zone) continue;
            if (load.TryGetValue(zone.id, out int count)) load[zone.id] = count + 1;
            else
            {
                load[zone.id] = 1;
                zones.Add(zone);
            }
        }
        TileZone goal = zones.Count > 0 ? Spread(corps, zones, load) : attacking ? CorpsSystem.ZoneById(battle.Zone) : DefenseZone(kingdom, city);
        return goal?.id ?? battle.Zone;
    }

    private static readonly Dictionary<long, CorpsData> JoinIndex = new();

    private static void IndexJoin()
    {
        JoinIndex.Clear();
        if (Engagements.Count == 0) return;
        foreach ((Kingdom _, CorpsData corps) in CorpsSystem.All()) JoinIndex[corps.id] = corps;
    }

    // 本国已经在这座城的会战里守着的兵力
    private static float EngagedDefenders(Kingdom kingdom, City city) => EngagedStrength(kingdom, city, false);

    private static float EngagedStrength(Kingdom kingdom, City city, bool attacking)
    {
        if (city?.data == null || !Engagements.TryGetValue(city.id, out Engagement battle)) return 0f;
        float strength = 0f;
        foreach (CorpsData corps in CorpsSystem.Of(kingdom))
            if (battle.Members.TryGetValue(corps.id, out bool side) && side == attacking) strength += corps.strength;
        return strength;
    }

    // 这个月两边都有站得住的军：接着打那一场，没有就开一场，在场的都算进去
    private static Engagement Engage(City city, TileZone zone, List<(Kingdom kingdom, CorpsData corps)> attackers,
        List<(Kingdom kingdom, CorpsData corps)> holders, double now)
    {
        if (!attackers.Any(entry => Stands(entry.corps)) || !holders.Any(entry => Stands(entry.corps)))
        {
            if (Engagements.TryGetValue(city.id, out Engagement over)) Close(over);
            return null;
        }
        if (!Engagements.TryGetValue(city.id, out Engagement battle))
            Engagements[city.id] = battle = new Engagement { City = city.id, Owner = city.kingdom.id, Zone = zone?.id ?? city.getTile()?.zone?.id ?? -1 };
        battle.Fought = now;
        battle.Months++;
        foreach (var entry in attackers) EnlistPresent(battle, entry.corps, true);
        foreach (var entry in holders) EnlistPresent(battle, entry.corps, false);
        return battle;
    }

    private static void EnlistPresent(Engagement battle, CorpsData corps, bool attacking)
    {
        if (!CorpsAttachment.Attached(corps) && corps.pocket_months <= 0) Enlist(battle, corps, attacking);
    }

    private static bool Pursuing(double at)
    {
        double now = World.world.getCurWorldTime();
        return now >= at && Date.getMonthsSince(at) < BattleRules.Config.pursuit_months;
    }

    // 趁胜追击：攻方打赢会战后的几个月，它和友军在那座城推进更快；没有军队守着的城也快
    private static float PursuitPace(long city, Kingdom side) =>
        Mathf.Max(Undefended.Contains(city) ? BattleRules.Config.open_pace : 1f, Pursuits.TryGetValue(city, out var won) && Pursuing(won.at) &&
        (won.winner == side.id || Friendly(side, World.world.kingdoms.get(won.winner))) ? BattleRules.Config.pursuit_pace : 1f);

    // 分出胜负：败的一边溃退(被围的退不出去，就地溃散)，胜的一边放开
    // 返回败方溃退时又被追杀了多少人
    private static float Settle(Engagement battle, City city, Kingdom winner, Kingdom loser, List<(Kingdom kingdom, CorpsData corps)> beaten,
        List<(Kingdom kingdom, CorpsData corps)> won, BattleAccount account, bool attackersWon, bool storm, string terrain)
    {
        foreach (var entry in won)
            if (Stands(entry.corps)) entry.corps.org = Mathf.Min(100f, entry.corps.org + BattleRules.Config.win_org);
        // 城外打输了，站得住的退进城里守着；破了城的无处可退
        HashSet<long> inside = attackersWon && !storm ? Withdraw(battle, city, beaten) : null;
        List<(Kingdom kingdom, CorpsData corps)> routed = inside == null || inside.Count == 0 ? beaten : beaten.Where(entry => !inside.Contains(entry.corps.id)).ToList();
        // 各军的战功(见 CorpsSystem.Feats)：两边到场多少人，连打下来折掉的一起算
        float lostWon = attackersWon ? battle.LostAttack : battle.LostDefend, lostBeaten = attackersWon ? battle.LostDefend : battle.LostAttack;
        CorpsSystem.BattleFeats(won, attackersWon ? storm ? "took" : "won" : "held", city, loser, won.Sum(entry => entry.corps.strength) + lostWon,
            beaten.Sum(entry => entry.corps.strength) + lostBeaten);
        float chased = Pursue(won, routed, terrain, out float scattered);
        Stragglers(city, scattered);
        if (attackersWon) battle.LostDefend += chased;
        else battle.LostAttack += chased;
        if (attackersWon && !storm && battle.Shut.Count > 0)
        {
            // 城里还守着：这一场接着打，攻方转去收城外的地、攻城
            battle.Months = battle.Storming = 0;
            foreach (var entry in routed) Leave(entry.corps.id);
        }
        else Close(battle);
        if (loser == city.kingdom) Pursuits[city.id] = (winner.id, World.world.getCurWorldTime());
        else Pursuits.Remove(city.id);
        foreach (var entry in routed)
        {
            entry.corps.org = Mathf.Min(entry.corps.org, RetreatOrg);
            if (entry.corps.pocket_months <= 0 && !CorpsAttachment.Attached(entry.corps)) Retreat(entry.kingdom, entry.corps);
        }
        string text = string.Format(LM.Get("corps_log_battle_won"), winner.GetKingdomName(), city.GetCityName(), loser.GetKingdomName()) +
                      WonBecause(account, attackersWon, winner, loser, attackersWon ? battle.LostAttack : battle.LostDefend, attackersWon ? battle.LostDefend : battle.LostAttack);
        Log(winner, text);
        Log(loser, text);
        return chased;
    }

    // 打到城下，这个月强攻还是围困。没有城中存粮账的模式只有强攻
    private static bool Invests(City city, Kingdom attacker, float stormRatio, float fieldRatio, bool breach, List<CorpsData> troops,
        List<(Kingdom kingdom, CorpsData corps)> holders)
    {
        bool known = Investing.TryGetValue(city.id, out bool before);
        CityPopulationData data = CityPopulationSystem.AbstractPopulationEnabled ? CityPopulationSystem.Get(city) : null;
        bool invest = false;
        _cityFood = -1f;
        if (data != null)
        {
            SiegeRules rules = SiegeRules.Config;
            float burn = rules.Burn(Mathf.Max(rules.invest_tightness, SiegeTightness(city)), holders.Sum(entry => entry.corps.strength),
                CityPopulationSystem.GetBackgroundTotal(city));
            _cityFood = data.siege_stores / Mathf.Max(0.01f, burn);
            float men = troops.Sum(corps => corps.strength), supply = men <= 0f ? 1f : troops.Sum(corps => corps.strength * corps.supply) / men;
            invest = rules.Choose(stormRatio, fieldRatio, data.siege_stores / Mathf.Max(0.01f, burn), supply, breach, known && !before);
        }
        Investing[city.id] = invest;
        if (!known || before != invest)
        {
            string text = string.Format(LM.Get(invest ? "corps_log_siege_invest" : "corps_log_siege_storm"), attacker.GetKingdomName(), city.GetCityName());
            Log(attacker, text);
            Log(city.kingdom, text);
        }
        return invest;
    }

    // 敌军刚退，守军在原处再守几个月
    private static bool Lingers(Kingdom kingdom, CorpsData corps)
    {
        if (corps.task != "defend" || !PostedAt.TryGetValue(corps.id, out double at) || _monthNow < at ||
            RoundMonthsSince(at) >= BattleRules.Config.post_months) return false;
        City city = World.world.cities.get(corps.sector_city_id);
        return city?.data != null && !city.isRekt() && Friendly(kingdom, city.kingdom) && CorpsSystem.ZoneById(corps.target_zone_id) is { } zone &&
               Friendly(kingdom, Controller(zone));
    }

    // 守城先抽闲着的军，正在进攻的排在后头(折成多远的路)：以前谁近抽谁，攻着的军这个月拉回来守、下个月又派出去
    private static float CommittedPenalty(CorpsData corps) => corps.task == "attack" ? BattleRules.Config.committed_zones : 0f;

    // 有要打的城守备军都去不了：要渡海，或离它们的驻地太远
    private static bool FieldOnly(List<CorpsData> ready, List<Sector> sectors)
    {
        List<CorpsData> locals = ready.Where(corps => !FormationSystem.MayEmbark(corps)).ToList();
        return locals.Count > 0 && sectors.Any(sector => sector.Landing && !sector.Overland || locals.All(corps => !FormationSystem.WithinReach(corps, sector.City)));
    }

    // 这时野战军守城排在后头：以前几百人来袭扰一座城，就把全国唯一能远征的军拴在本土，去不了的守备军反倒闲着，远处的仗打不出去
    private static float FieldPenalty(CorpsData corps, bool fieldOnly) =>
        fieldOnly && FormationSystem.MayEmbark(corps) ? BattleRules.Config.committed_zones : 0f;

    // 这一路攻势刚开头，没打满 post_months 个月
    private static bool Committed(CorpsData corps) =>
        corps.task == "attack" && AttackSince.TryGetValue(corps.id, out double at) && _monthNow >= at &&
        RoundMonthsSince(at) < BattleRules.Config.post_months;

    // 刚打完、没处可攻的军就地待命(还记着上回打仗的月份，满了 post_months 才回驻地)
    private static bool Waits(Kingdom kingdom, CorpsData corps)
    {
        if (corps.embarked || corps.task is not ("attack" or "reserve") || !PostedAt.TryGetValue(corps.id, out double at) || _monthNow < at ||
            RoundMonthsSince(at) >= BattleRules.Config.post_months) return false;
        TileZone zone = CorpsSystem.Zone(corps);
        if (zone == null || SeaRegionSystem.IsSea(zone) || !Friendly(kingdom, Controller(zone))) return false;
        corps.task = "reserve";
        corps.sector_city_id = -1L;
        corps.target_zone_id = zone.id;
        return true;
    }

    // 统领的才能(见 BattleRules.General)；没有统领的不加
    private static float GeneralFactor(CorpsData corps)
    {
        PersonView general = CorpsSystem.GeneralView(corps);
        // 编在大军里的另乘主将的加成(见 HostCommand)；与这支军相习多深也算(见 CorpsSystem.Bond)
        return (general.Alive ? BattleRules.Config.General(general.Stat("warfare")) * CorpsSystem.BondFactor(corps) : 1f) * HostCommand.Factor(corps);
    }
}
