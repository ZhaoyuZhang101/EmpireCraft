using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 掂量胜算(用户 2026-12-24 "三条一起改"，"也要依据国王的性格")：
//   · 挑进攻的城：附近能合力的军加起来也打不过的，不去(Hopeless)；
//   · 到了跟前：这个月真要开打，胜算低过底线就退开，不白送(Declines)；打着的仗越打越没指望也抽身；
//   · 守方野战没指望又有城可守：退进城里，装不下的退到就近的险要之城(FallsBack)。
// 底线随君主的性子(见 RulerTemper)。起义军、死战到底的、奉手令军令的、渡海上了岸的、被围走不脱的不退
public static partial class FrontSystem
{
    // 碰过壁的城：哪一国、哪个月、那时有多少战力
    private static readonly Dictionary<(long city, long kingdom), (double at, float power)> Shunned = new();

    private static void ResetPrudence()
    {
        Shunned.Clear();
        PlanRest.Clear();
        RulerTemper.Reset();
    }

    // 不讲胜算、只管打的
    private static bool Desperate(Kingdom kingdom) => CorpsSystem.Insurgent(kingdom) || SurrenderSystem.Standing(kingdom);

    private static float FieldPower(CorpsData corps) => Effective(corps) * GeneralFactor(corps) * LogisticsSystem.AttackFactor(corps);

    // 没指望的几段：本国附近腾得出手的军全去、连同已经在打的和友邦的，也不够底线
    private static HashSet<Sector> Hopeless(Kingdom kingdom, List<Sector> sectors, IEnumerable<CorpsData> free, Dictionary<Sector, float> attackOn)
    {
        var result = new HashSet<Sector>();
        GeneralshipRules rules = GeneralshipRules.Config;
        if (!rules.use_prudence || sectors.Count == 0 || Desperate(kingdom)) return result;
        List<(CorpsData corps, TileZone at, float power, int warfare)> troops = free.Select(corps => (corps, CorpsSystem.Zone(corps), FieldPower(corps),
            CorpsSystem.GeneralView(corps) is { Alive: true } general ? general.Stat("warfare") : 0)).ToList();
        foreach (Sector sector in sectors)
        {
            City city = sector.City;
            // 渡海的另有门槛(见 CommitLandings)；收复友方的城不拦
            if (city?.kingdom == null || sector.Landing && !sector.Overland || Friendly(kingdom, city.kingdom)) continue;
            TileZone at = sector.Targets.Count > 0 ? sector.Targets[0] : city.getTile()?.zone;
            if (at == null) continue;
            attackOn.TryGetValue(sector, out float power);
            int brain = 0;
            foreach (var entry in troops)
            {
                if (!(entry.corps.sector_city_id == city.id && entry.corps.task == "attack") &&
                    CorpsSystem.ZoneDistance(entry.at, at) > rules.gather_zones) continue;
                power += entry.power;
                brain = Mathf.Max(brain, entry.warfare);
            }
            if (MonthPressure.TryGetValue(city.id, out var others))
                foreach (var other in others)
                    if (other.attacker != kingdom && Friendly(kingdom, other.attacker)) power += other.strength;
            bool burnt = Shunned.TryGetValue((city.id, kingdom.id), out var last) && _monthNow >= last.at &&
                         rules.Shuns(Date.getMonthsSince(last.at), last.power, power);
            // 良将带兵，兵少也敢去
            float defense = DefenseOf(kingdom, sector), hope = brain < rules.plan_warfare ? 1f : rules.Promise(true, power, defense, brain, TerrainSystem.Of(at).ToString());
            if (burnt || !RulerTemper.Dares(kingdom, GeneralshipRules.Share(power * hope, defense))) result.Add(sector);
        }
        return result;
    }

    // 攻方到了跟前一掂量：打不过，退开。真退了返回 true。hope：手里有计可用，胜算往上抬多少(见 Hope)
    private static bool Declines(City city, Kingdom attacker, List<(Kingdom kingdom, CorpsData corps)> attackers, List<(Kingdom kingdom, CorpsData corps)> holders,
        float attack, float defend, float hope, bool landing, string field)
    {
        GeneralshipRules rules = GeneralshipRules.Config;
        if (!rules.use_prudence || landing || holders.Count == 0 || FocusSector(attacker) == city.id ||
            attackers.Any(entry => Desperate(entry.kingdom) || entry.corps.pocket_months > 0 || CorpsDirectOrders.Has(entry.corps))) return false;
        bool fighting = Engagements.TryGetValue(city.id, out Engagement battle);
        if (RulerTemper.Dares(attacker, GeneralshipRules.Share(attack * hope, defend), fighting ? rules.leave_margin : 0f)) return false;
        double now = World.world.getCurWorldTime();
        if (Shunned.Count > 4096) Shunned.Clear();
        foreach (var side in attackers.GroupBy(entry => entry.kingdom))
            Shunned[(city.id, side.Key.id)] = (now, attackers.Sum(entry => FieldPower(entry.corps)));
        // 打着的仗抽身，会被咬住尾巴
        if (fighting)
        {
            Chased(holders, attackers, field, rules.leave_chase);
            Close(battle);
        }
        foreach (var entry in attackers)
        {
            // 附编的跟着大军走
            if (CorpsAttachment.Attached(entry.corps)) continue;
            Leave(entry.corps.id);
            StandOff(entry.kingdom, entry.corps);
        }
        Declined++;
        string text = string.Format(LM.Get(fighting ? "corps_log_break_off" : "corps_log_decline"), attacker.GetKingdomName(), city.GetCityName());
        Log(attacker, text);
        Log(city.kingdom, text);
        return true;
    }

    private static void Chased(List<(Kingdom kingdom, CorpsData corps)> won, List<(Kingdom kingdom, CorpsData corps)> gone, string field, float share)
    {
        float riders = won.Where(entry => CorpsArmSystem.Kind(entry.corps) == "mounted").Sum(entry => entry.corps.strength);
        float cover = gone.Where(entry => CorpsArmSystem.Kind(entry.corps) == "mounted").Sum(entry => entry.corps.strength);
        float lost = BattleRules.Config.Chase(riders, cover, gone.Sum(entry => entry.corps.strength), field) * share;
        if (lost <= 0f) return;
        foreach (var entry in gone)
            if (entry.corps.pocket_months <= 0) CorpsSystem.BattleLosses(entry.kingdom, entry.corps, entry.corps.strength * lost, 0f, chased: true);
    }

    // 退开后在哪落脚：脚下是自己人的地就地待命，不然退到就近的险要之城
    private static void StandOff(Kingdom kingdom, CorpsData corps)
    {
        TileZone here = CorpsSystem.Zone(corps);
        corps.task = "reserve";
        corps.sector_city_id = -1L;
        corps.target_zone_id = here != null && Friendly(kingdom, Controller(here)) ? here.id
            : StrongPoint(kingdom, corps, null)?.getTile()?.zone?.id ?? HomeZone(corps);
        PostedAt[corps.id] = _monthNow;
    }

    // 就近好守的城：地势险、是都城的加分；正受攻的、except 不算
    private static City StrongPoint(Kingdom kingdom, CorpsData corps, City except)
    {
        TileZone at = CorpsSystem.Zone(corps);
        if (at == null || kingdom?.cities == null) return null;
        GeneralshipRules rules = GeneralshipRules.Config;
        City best = null;
        float nearest = float.MaxValue;
        foreach (City city in kingdom.cities)
        {
            TileZone seat = city?.data == null || city.isRekt() || city == except ? null : city.getTile()?.zone;
            if (seat == null || city.HasOccupiedZones() || Battles.ContainsKey(city.id)) continue;
            float distance = CorpsSystem.ZoneDistance(at, seat);
            if (distance > rules.strong_zones) continue;
            if (rules.strong_ground.TryGetValue(TerrainSystem.Of(seat).ToString(), out float strong)) distance -= strong;
            if (kingdom.capital == city) distance -= rules.strong_capital;
            if (distance >= nearest || !Walkable(kingdom, corps, seat)) continue;
            nearest = distance;
            best = city;
        }
        return best;
    }

    // 守方野战没指望：不等打垮，先退进城；装不下的退守险地。全退了返回 true(这个月没有仗打)
    private static bool FallsBack(City city, Engagement battle, List<(Kingdom kingdom, CorpsData corps)> holders, float ratio, float hope, bool relief)
    {
        GeneralshipRules rules = GeneralshipRules.Config;
        if (!rules.use_prudence || !rules.use_fall_back || battle == null || relief || holders.Count == 0 ||
            holders.Any(entry => Desperate(entry.kingdom) || entry.corps.pocket_months > 0 || CorpsDirectOrders.Has(entry.corps))) return false;
        Kingdom lead = holders.OrderByDescending(entry => entry.corps.strength).First().kingdom;
        float share = GeneralshipRules.Share((1f - ratio) * hope, ratio);
        if (RulerTemper.Dares(lead, share, battle.Months > 1 ? rules.leave_margin : 0f)) return false;
        // 只有一块地的小城没有城外可弃；进不了城的照旧打
        HashSet<long> inside = Withdraw(battle, city, holders);
        if (inside == null || inside.Count == 0) return false;
        foreach (var entry in holders)
        {
            if (inside.Contains(entry.corps.id) || CorpsAttachment.Attached(entry.corps)) continue;
            Leave(entry.corps.id);
            City strong = StrongPoint(entry.kingdom, entry.corps, city);
            if (strong == null)
            {
                Retreat(entry.kingdom, entry.corps);
                continue;
            }
            entry.corps.task = "defend";
            entry.corps.sector_city_id = strong.id;
            entry.corps.target_zone_id = DefenseZone(entry.kingdom, strong)?.id ?? HomeZone(entry.corps);
            entry.corps.entrench = 0f;
            PostedAt[entry.corps.id] = _monthNow;
        }
        battle.Months = battle.Storming = 0;
        FellBack++;
        string text = string.Format(LM.Get("corps_log_fall_back"), lead.GetKingdomName(), city.GetCityName());
        Log(lead, text);
        return true;
    }

    // 诊断：开局以来避战、退守、用计成败各几回，以少胜多几回
    internal static int Declined, FellBack, PlansWon, PlansLost, Upsets;
}
