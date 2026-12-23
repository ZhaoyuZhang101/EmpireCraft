using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 分封制的王室失都(用户 2026-12-14："就这么改朝代了其他诸侯国就没有不满吗""就算占了人周室就不能迁都吗"
// "其他诸侯国就不能推举周室的族人担任新的周王吗""这反而应该是战国时代的开始")：
// 诸侯奉的是王室，不是都城。以前叛臣攻下都城即接管整个帝国，诸侯原样转到他名下。现在战国以前：
//   · 迁都：王室还有别的城就迁过去；一座都不剩，由尊王的诸侯就近献一座城迎王；
//   · 推举：王位空缺、在位的是昏暴之君，或诸侯另有主张，从王室族人里推一位即位(见 ZhouSuccession.SettleKing)；
//   · 献不出城的，由同姓诸侯承王统；连同姓诸侯都没有，王室才亡，诸侯各自为政，也不归篡逆者；
//   · 臣下逐君，时代随之下移：西周入春秋(要有青铜铸造)，春秋入战国(不等冶铁)；
//   · 王室虽弱犹为共主：失都后若干年内、以及还没称王的诸侯，战国时也不来攻王畿(见 Shielded)；
//   · 王室的城都丢光了：取而代之或同姓承统，不再当场解散得无声无息(见 Extinct)；
//   · 勤王：同姓、受胙、霸主，或亲王室过于篡逆者的诸侯合兵讨之，以收复旧都为限。
// 另记王畿有哪些城(royal_domain)：被叛军占去又打回来的照旧归王室，不就地另立诸侯(见 FeudalConquestService)。
// 数值在根目录 ZhouRules.json。
public static class ZhouAllegiance
{
    private static bool Alive(Kingdom kingdom) => kingdom?.data != null && !kingdom.isRekt();
    private static bool Alive(City city) => city?.data != null && !city.isRekt();

    // 眼下归这一国的城：国家的城表要到下一帧才重排，易主当场按城认
    private static List<City> Owned(Kingdom kingdom) =>
        World.world.cities.Where(city => Alive(city) && city.kingdom == kingdom).ToList();

    // 同姓之国：同一世系，或与王室同姓(剧本里姬姓诸侯各立宗族，族谱上连不到一起)
    private static bool Kin(Empire empire, Kingdom kingdom)
    {
        SpecificClan royal = empire?.EmpireSpecificClan, other = kingdom?.GetSpecificClan();
        if (royal == null || other == null) return false;
        if (SpecificClanManager.SameLineage(royal, other)) return true;
        string surname = royal.SurnameRoot()?.name;
        return !string.IsNullOrEmpty(surname) && surname == other.SurnameRoot()?.name &&
               CultureService.SameKin(CultureService.GetRealmCulture(kingdom), CultureService.GetEmpireDefaultCulture(empire));
    }

    // 列国不攻王畿(战国，见 WarReach.MayDeclare)：失都之后若干年内谁也不动；此外只有自己称了王的才敢
    public static bool Shielded(Kingdom attacker, Kingdom defender)
    {
        Empire empire = ZhouEraSystem.SphereOf(defender);
        if (empire == null || empire.CoreKingdom != defender || ZhouEraSystem.Era(empire) < ZhouEraSystem.Warring ||
            attacker.GetEmpire() is Empire own && own.CoreKingdom != attacker || ZhouEraSystem.SphereOf(attacker) != empire) return false;
        ZhouEraState state = ZhouEraSystem.State(empire);
        return !state.kings.Contains(attacker.id) ||
               state.usurped_at >= 0d && Date.getYearsSince(state.usurped_at) < ZhouRules.Config.royal_respite_years;
    }

    private static float Distance(City a, City b) =>
        a == null || b == null ? 0f : Vector2.Distance(a.city_center, b.city_center);

    // 反叛王室的(起兵即被请出帝国，不再算诸侯)：照样由霸主与诸侯共讨
    public static bool Rebel(Empire empire, Kingdom kingdom) =>
        Alive(kingdom) && empire != null && kingdom != empire.CoreKingdom && kingdom.HasRebelledAgainst(empire) &&
        (kingdom.IsFactionRebelling() || ZhouEraSystem.State(empire).usurper_id == kingdom.id);

    #region 王畿

    public static void RecordDomain(Empire empire, ZhouEraState state)
    {
        state.royal_domain ??= new List<long>();
        var domain = new HashSet<long>(Owned(empire.CoreKingdom).Select(city => city.id));
        // 落在叛军、外国手里的还算；封给诸侯的不算了
        foreach (long id in state.royal_domain)
            if (World.world.cities.get(id) is City city && Alive(city) && ZhouEraSystem.SphereOf(city.kingdom) != empire) domain.Add(id);
        state.royal_domain = domain.ToList();
    }

    public static bool RoyalDomain(Empire empire, City city) =>
        ZhouEraSystem.Applies(empire) && city != null && ZhouEraSystem.State(empire).royal_domain?.Contains(city.id) == true;

    #endregion

    #region 失都

    // 都城易主的当场(见 ZhouEraSystem.QueueCapitalTaken)：一座城都不剩就当场迎王，免得王室没了城、下一帧就亡
    public static bool CapitalLost(Empire empire, City capital, Kingdom winner)
    {
        try { return Reseat(empire, capital, winner); }
        catch (Exception exception) { LogService.LogWarning($"[EmpireCraft][春秋战国] 王室迁都失败: {exception}"); }
        return false;
    }

    // 叛臣打赢了(派系叛乱、夺取帝国，见 WarPatch)。返回 true：王统还在，不归攻下都城的人
    public static bool Survives(Empire empire, Kingdom winner)
    {
        if (!ZhouEraSystem.Applies(empire) || ZhouEraSystem.Era(empire) >= ZhouEraSystem.Warring || !Alive(winner) ||
            winner == empire.CoreKingdom) return false;
        // 同姓宗室得位：王室内的事，诸侯照旧奉之
        if (SpecificClanManager.SameLineage(winner.GetSpecificClan(), empire.EmpireSpecificClan)) return false;
        ZhouEraState state = ZhouEraSystem.State(empire);
        Kingdom core = empire.CoreKingdom;
        // 都城易主时已经迁过的，那时记下了；只占了过半地块的，和约里才割走，这时迁
        bool seated = state.usurper_id == winner.id && Owned(core).Any(city => city.id != state.lost_capital_id);
        City lost = World.world.cities.get(state.royal_capital_id) ?? core.capital;
        if (!seated && !Reseat(empire, lost, winner, ceding: true))
        {
            if (PassToKin(empire, state, winner, lost)) return true;
            // 王室无人可继：诸侯各自为政，篡逆者只得王畿之地(时代由 ZhouEraSystem.CarryOver 接过去)
            LogService.LogInfo($"[EmpireCraft][春秋战国] {empire.GetEmpireName()} 失都，无城可迁、无同姓可继");
            ZhouEraSystem.EnterWarring(empire, state);
            return false;
        }
        if (winner.GetEmpire() == empire) empire.leave(winner, isLeave: true);
        return true;
    }

    // 同姓诸侯里最强的承王统
    private static bool PassToKin(Empire empire, ZhouEraState state, Kingdom winner, City lost)
    {
        Kingdom core = empire.CoreKingdom;
        Kingdom kin = ZhouEraSystem.Vassals(empire).Where(lord => lord != winner && lord != core && Owned(lord).Count > 0 && lord.hasCapital() &&
                                                                  lord.HasRulerPerson() && !lord.isInWarWith(core) && Kin(empire, lord))
            .OrderByDescending(ZhouEraSystem.Power).FirstOrDefault();
        if (kin == null) return false;
        string royal = empire.GetEmpireName(), from = lost?.GetCityName() ?? royal, by = winner?.GetKingdomName() ?? "";
        if (Alive(winner)) Blame(state, winner, lost, vassal: winner.HasRebelledAgainst(empire) || ZhouEraSystem.SphereOf(winner) == empire);
        if (!empire.ReplaceEmpire(kin)) return false;
        ZhouEraSystem.Announce(kin.GetEmpire() ?? empire, by.Length > 0
            ? string.Format(LM.Get("zhou_log_acclaim"), from, by, kin.GetKingdomName())
            : string.Format(LM.Get("zhou_log_acclaim_lost"), royal, kin.GetKingdomName()), kin, history: true);
        LogService.LogInfo($"[EmpireCraft][春秋战国] {royal} 失国，同姓诸侯 {kin.GetKingdomName()} 承王统");
        return true;
    }

    // 王室一座城都不剩、核心国将亡(见 KingdomPatch.RepairBeforeRemoval)：以前帝国在这一步当场解散，城破的账还没轮到结算，
    // 王朝就无声无息地没了。战国由攻下末城的诸侯取而代之；别的由同姓诸侯承统
    public static void Extinct(Kingdom royal)
    {
        if (ModClass.IS_CLEAR || royal?.data == null) return;
        try { Extinct(royal.GetEmpire(), royal); }
        catch (Exception exception) { LogService.LogWarning($"[EmpireCraft][春秋战国] 王室接续失败: {exception}"); }
    }

    private static bool Extinct(Empire empire, Kingdom royal)
    {
        if (royal?.data == null || empire?.data?.zhou == null || empire.CoreKingdom != royal ||
            !ZhouEraSystem.Applies(empire) || Owned(royal).Count > 0) return false;
        ZhouEraState state = ZhouEraSystem.State(empire);
        (City lost, Kingdom winner) = ZhouEraSystem.TakeFall(royal);
        // 末城不是攻城易主的(和约割走、城里起事、饿空)：按王都眼下归谁认
        lost ??= World.world.cities.get(state.royal_capital_id);
        if (!Alive(winner)) winner = Alive(lost) && Alive(lost.kingdom) && lost.kingdom != royal ? lost.kingdom : null;
        if (winner != null && state.era == ZhouEraSystem.Warring && ZhouEraSystem.SphereOf(winner) == empire &&
            ZhouEraSystem.Succeed(empire, winner)) return true;
        if (state.era < ZhouEraSystem.Unified && PassToKin(empire, state, winner, lost)) return true;
        LogService.LogInfo($"[EmpireCraft][春秋战国] {empire.GetEmpireName()} 失国，无人承统：末城 {lost?.GetCityName()} 归 {winner?.GetKingdomName()}，" +
                           $"时代 {state.era}，诸侯 {ZhouEraSystem.Vassals(empire).Count()}");
        // 别无同姓，攻者又是反叛的诸侯：进入战国，诸侯各自为政
        if (winner == null || state.era >= ZhouEraSystem.Unified || !winner.HasRebelledAgainst(empire)) return false;
        if (state.era < ZhouEraSystem.Warring) ZhouEraSystem.EnterWarring(empire, state);
        return ZhouEraSystem.Succeed(empire, winner);
    }

    private static void Blame(ZhouEraState state, Kingdom winner, City lost, bool vassal)
    {
        state.usurper_id = winner.id;
        state.usurper_vassal = vassal;
        state.usurped_at = World.world.getCurWorldTime();
        state.rallied_at = -1d;
        state.lost_capital_id = lost?.id ?? -1L;
    }

    // 王室另立都城：自己剩下的城 → 诸侯献的城。ceding：都城还在名下，但和约要割走
    private static bool Reseat(Empire empire, City lost, Kingdom winner, bool ceding = false)
    {
        Kingdom core = empire.CoreKingdom;
        ZhouEraState state = ZhouEraSystem.State(empire);
        double now = World.world.getCurWorldTime();
        bool vassal = winner.IsFactionRebelling() || ZhouEraSystem.SphereOf(winner) == empire;
        City seat = Owned(core).Where(city => city != lost).OrderByDescending(city => city.getPopulationPeople()).FirstOrDefault();
        Kingdom host = null;
        if (seat == null)
        {
            if (state.refuge_at >= 0d && now >= state.refuge_at &&
                Date.getYearsSince(state.refuge_at) < ZhouRules.Config.refuge_cooldown_years) return false;
            foreach ((Kingdom lord, City city) in Hosts(empire, state, lost, winner))
            {
                city.ClearOccupiedStatus();
                city.joinAnotherKingdom(core);
                if (city.kingdom != core) continue;
                if (!core.cities.Contains(city)) core.cities.Add(city);
                host = lord;
                seat = city;
                state.refuge_at = now;
                // 迎王之功：受胙
                state.zuo[lord.id] = now;
                break;
            }
            if (seat == null) return false;
        }
        // 丢了都城、还有别的城，又不是臣下逐君：西周照旧走原来的东迁(见 ZhouEraSystem.EastwardMove)
        else if (!ceding && !vassal && state.era == ZhouEraSystem.WesternZhou) return true;
        core.setCapital(seat);
        state.royal_capital_id = seat.id;
        state.eastward_at = now;
        if (state.regent_kingdom == winner.id)
        {
            state.regent_kingdom = state.regent_king = -1L;
            state.regent_since = -1d;
        }
        empire.AddMandate(-ZhouRules.Config.mandate_loss);
        Blame(state, winner, lost, vassal);
        string from = lost?.GetCityName() ?? "", to = seat.GetCityName();
        ZhouEraSystem.Announce(empire, host != null
            ? string.Format(LM.Get("zhou_log_refuge"), from, winner.GetKingdomName(), host.GetKingdomName(), to)
            : string.Format(LM.Get("zhou_log_relocate"), from, winner.GetKingdomName(), to), core, history: true);
        LogService.LogInfo($"[EmpireCraft][春秋战国] {empire.GetEmpireName()} {from} 陷于 {winner.GetKingdomName()}，迁都 {to}" +
                           $"{(host != null ? $"({host.GetKingdomName()} 献城)" : "")}");
        ZhouSuccession.SettleKing(empire, state, core, winner, seat);
        return true;
    }

    // 献城的诸侯与城：同姓、霸主、受胙的在先，其次离旧都近的；只献都城以外、没被敌军占着的城
    private static List<(Kingdom lord, City city)> Hosts(Empire empire, ZhouEraState state, City lost, Kingdom winner)
    {
        var offers = new List<(Kingdom lord, City city, bool devoted, float distance)>();
        foreach (Kingdom lord in ZhouEraSystem.Vassals(empire).ToList())
        {
            if (!Alive(lord) || lord == winner || lord.isInWarWith(empire.CoreKingdom) || state.kings.Contains(lord.id)) continue;
            List<City> cities = Owned(lord);
            if (cities.Count < ZhouRules.Config.refuge_min_cities) continue;
            City city = cities.Where(one => one != lord.capital && (one.GetOrCreate().OccupiedStatus?.Count ?? 0) == 0)
                .OrderBy(one => Distance(one, lost)).FirstOrDefault();
            if (city != null) offers.Add((lord, city, Devoted(empire, state, lord), Distance(city, lost)));
        }
        return offers.OrderByDescending(offer => offer.devoted).ThenBy(offer => offer.distance)
            .Select(offer => (offer.lord, offer.city)).ToList();
    }

    private static bool Devoted(Empire empire, ZhouEraState state, Kingdom lord) =>
        lord.id == state.hegemon_id || ZhouEraSystem.HasZuo(state, lord) || Kin(empire, lord);

    #endregion

    #region 时代下移、勤王

    // 每月(见 ZhouEraSystem.Monthly)：不在城破、停战的当场改时代、开战
    public static void Monthly(Empire empire, ZhouEraState state)
    {
        if (state.usurper_id < 0) return;
        Kingdom usurper = World.world.kingdoms.get(state.usurper_id);
        City lost = World.world.cities.get(state.lost_capital_id);
        if (state.usurper_vassal)
        {
            state.usurper_vassal = false;
            bool western = state.era == ZhouEraSystem.WesternZhou;
            if (state.era < ZhouEraSystem.Warring && (!western || ZhouEraSystem.TechReady(empire, ZhouEraSystem.WesternZhou)))
            {
                ZhouEraSystem.Announce(empire, string.Format(LM.Get("zhou_log_order_broken"),
                    Alive(usurper) ? usurper.GetKingdomName() : lost?.GetCityName() ?? ""), history: true);
                if (western) ZhouEraSystem.EnterSpring(empire, state);
                else ZhouEraSystem.EnterWarring(empire, state);
            }
            // 战国时他也是列国之一
            if (state.era == ZhouEraSystem.Warring && Alive(usurper) && usurper.GetEmpire() == null)
                usurper.GetOrCreate().zhou_sphere_id = empire.id;
        }
        // 和约里的割让要过几帧才落定
        if (Alive(lost) && lost.kingdom == empire.CoreKingdom && Date.getMonthsSince(state.usurped_at) < 3) return;
        ZhouRules rules = ZhouRules.Config;
        if (!Alive(usurper) || !Alive(lost) || lost.kingdom != usurper || Date.getYearsSince(state.usurped_at) >= rules.rally_years ||
            state.era < ZhouEraSystem.Warring && ZhouEraSystem.SphereOf(usurper) == empire)
        {
            state.usurper_id = state.lost_capital_id = -1L;
            return;
        }
        if (usurper.isInWarWith(empire.CoreKingdom) ||
            state.rallied_at >= 0d && Date.getYearsSince(state.rallied_at) < rules.rally_retry_years) return;
        state.rallied_at = World.world.getCurWorldTime();
        Rally(empire, state, usurper, lost, rules);
    }

    private static void Rally(Empire empire, ZhouEraState state, Kingdom usurper, City lost, ZhouRules rules)
    {
        Kingdom core = empire.CoreKingdom;
        int Regard(Kingdom lord, Kingdom other) => World.world.diplomacy?.getOpinion(lord, other)?.total ?? 0;
        List<Kingdom> lords = ZhouEraSystem.Loyalists(empire, state, usurper)
            .Where(lord => Devoted(empire, state, lord) || Regard(lord, core) > Regard(lord, usurper))
            .Take(Math.Max(0, rules.rally_max)).ToList();
        if (lords.Count == 0 ||
            ZhouEraSystem.Power(core) + lords.Sum(ZhouEraSystem.Power) < ZhouEraSystem.Power(usurper) * rules.rally_power) return;
        // 王室够不着就由够得着的诸侯领兵(打下旧都归领兵的)
        Kingdom leader = null;
        War war = null;
        foreach (Kingdom side in new[] { core }.Concat(lords))
        {
            war = World.world.diplomacy.startWar(side, usurper, WarTypeLibrary.normal);
            if (war?.data == null) continue;
            leader = side;
            break;
        }
        if (leader == null) return;
        WarObjective.Aim(war, lost);
        foreach (Kingdom lord in lords.Append(core))
            if (lord != leader) ZhouEraSystem.JoinSide(war, lord, attackerSide: true);
        string names = string.Join(LM.Get("list_separator"), lords.Where(war.isAttacker).Select(lord => lord.GetKingdomName()));
        ZhouEraSystem.Announce(empire, string.Format(LM.Get("zhou_log_avenge"), names.Length > 0 ? names : leader.GetKingdomName(),
            usurper.GetKingdomName(), lost.GetCityName()), core, history: true);
        LogService.LogInfo($"[EmpireCraft][春秋战国] 勤王：{leader.GetKingdomName()} 领兵(诸侯 {names})讨 {usurper.GetKingdomName()}，收复 {lost.GetCityName()}");
    }

    #endregion
}
