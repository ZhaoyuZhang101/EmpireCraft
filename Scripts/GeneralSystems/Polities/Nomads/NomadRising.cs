using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 内迁起兵(五胡；用户 2026-12-22 选"中原大乱时就地起兵")：定居帝国正统跌破 rise_legit(50)或诸王内战时，
// 帝国里归附满 rise_settled_years(20)年、还没同化的游牧之城(见 ForeignLandSystem.IsForeign)每年有机会就地起兵：
//   · 一家帝国一年至多起一回，起过 rise_cooldown_years(15)年内不再起；世界法则禁叛时不起(开国气象不另拦，看的是正统和内战)；
//   · 机会 = rise_base + 有隙 × rise_gap(见 SteppeSouthRules.RiseChance)；剧本开局的老王朝治下的城，归附年数按国祚接着算；
//   · 有内附之部(游牧的成员国)时由最强的一家举兵：离开帝国、与中央开战(见 RiseTribe)；
//   · 没有内附之部，起头的是同族内迁之城最多那一族里人口最多的非都城，起兵立国(民族叛乱之战，打它原来的主国)；
//     相连的同族内迁之城跟着走，至多 rise_most 座；同族的游牧成员国(内附之部)离开帝国，随起兵一方参战；
//   · 首领下个月称汗建国、为雄主，响应的各部并入为兀鲁思(见 NomadRaidSystem.QueueHero)——雄主的游牧扩张接着南下，
//     中原衰到底时连中央直辖的城也打(见 NomadSouth.SouthTarget)。
// 不再等"满三代(90 年)未同化、正统 < 50 才和平自立"(ForeignLandSystem)，那一条照旧留着。诊断日志 [EmpireCraft][游牧南下]。
public static class NomadRising
{
    private static SteppeSouthRules Rules => SteppeSouthRules.Config;

    private static object _world;
    private static double _lastYear = -1d;
    // 这一年还没看的帝国(一回看一家)
    private static readonly List<Empire> Pending = new();

    private static bool Alive(Kingdom kingdom) => kingdom?.data != null && !kingdom.isRekt() && kingdom.cities?.Count > 0;

    // 全世界扫描(见 WorldYearlyScans)：每年排一遍定居帝国，之后一回看一家
    public static void TryScan()
    {
        if (World.world?.kingdoms == null || ModClass.EMPIRE_MANAGER == null || ModClass.IS_CLEAR) return;
        if (!ReferenceEquals(_world, World.world))
        {
            _world = World.world;
            _lastYear = -1d;
            Pending.Clear();
        }
        double now = World.world.getCurWorldTime();
        if (Pending.Count > 0)
        {
            Empire empire = Pending[Pending.Count - 1];
            Pending.RemoveAt(Pending.Count - 1);
            try
            {
                using (FrameProfiler.Measure("游牧南下·内迁起兵")) Consider(empire, now);
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"{NomadSouth.LogTag} {empire?.GetEmpireName()} 内迁起兵结算失败: {exception.Message}");
            }
            return;
        }
        if (_lastYear >= 0d && now >= _lastYear && Date.getYearsSince(_lastYear) < 1) return;
        bool first = _lastYear < 0d;
        _lastYear = now;
        // 读档后头一年只记起点
        if (first) return;
        foreach (Empire empire in ModClass.EMPIRE_MANAGER)
            if (NomadSouth.Settled(empire)) Pending.Add(empire);
    }

    private static void Consider(Empire empire, double now)
    {
        if (!NomadSouth.Settled(empire) || RebellionSystem.RebellionsBanned()) return;
        bool civil = NomadSouth.InCivilWar(empire);
        if (!Rules.RiseOpen(empire.Legitimacy, civil)) return;
        double last = empire.data.nomad_rising_at;
        if (last >= 0d && now >= last && Date.getYearsSince(last) < Rules.rise_cooldown_years) return;
        var uprooted = new List<City>();
        var tribes = new List<Kingdom>();
        foreach (Kingdom member in empire.kingdoms_list.ToList())
        {
            if (!Alive(member) || !RebellionSystem.CanAttempt(member)) continue;
            if (Tribe(member, empire, now)) tribes.Add(member);
            foreach (City city in member.cities)
                if (Uprooted(city, member, empire, now)) uprooted.Add(city);
        }
        if (uprooted.Count == 0 && tribes.Count == 0) return;
        float gap = NomadSouth.EmpireGap(empire);
        float chance = Rules.RiseChance(gap);
        if (UnityEngine.Random.value >= chance)
        {
            LogService.LogInfo($"{NomadSouth.LogTag} {empire.GetEmpireName()} 正统{empire.Legitimacy}{(civil ? " 内战" : "")}，" +
                               $"内附之部{tribes.Count}家、内迁游牧之城{uprooted.Count}座，起兵机会{chance:0.00}，这年没起");
            return;
        }
        // 内附之部有主有兵，先由它举兵(五胡起兵多是内附之部，如匈奴五部)；试跑里内迁之城多是这些部的都城，
        // 只由散居的城起事，回回孤城一座、兵力个位数，称了雄主也打不动。没有内附之部才由散居的内迁之城起事
        if (tribes.Count > 0) RiseTribe(empire, tribes, now);
        else Rise(empire, uprooted, now);
    }

    // 内附之部：帝国里游牧的成员国(不是中央)，入帝国满 rise_settled_years 年(剧本开局的按国祚接着算)，有主、没在闹事
    private static bool Tribe(Kingdom member, Empire empire, double now)
    {
        if (member == empire.CoreKingdom || !FrontierRelations.IsNomadRealm(member) || !member.HasRulerPerson() ||
            member.IsFactionRebelling() || member.IsLocalRebelling()) return false;
        double joined = member.GetTimestampEmpire();
        return joined >= 0d && now >= joined && Date.getYearsSince(joined) + InheritedYears(empire, joined) >= Rules.rise_settled_years;
    }

    // 内附之部举兵：最强的一家离开帝国、与中央开战，接壤的同族之部随之；首领下个月称汗、为雄主
    private static void RiseTribe(Empire empire, List<Kingdom> tribes, double now)
    {
        Kingdom head = tribes.OrderByDescending(kingdom => kingdom.GetNationalPower()).First();
        Kingdom core = empire.CoreKingdom;
        PersonView leader = head.RulerPerson();
        if (!Alive(core) || head.capital == null || !leader.Exists) return;
        RebellionCauseData cause = RebellionSystem.Capture(head, head.capital, "nomad_rising_cause",
            string.Format(LM.Get("nomad_rising_cause_detail"), empire.Legitimacy));
        // 走叛离(同同族之部来投)，过得了自立之闸
        empire.leave(head, true, true);
        if (head.GetEmpire() == empire) return;
        War war = DiplomacyHelpers.wars.newWar(head, core, WarTypeLibrary.normal);
        if (war == null) return;
        war.SetEmpireWarType(EmpireWarType.民族叛乱);
        RebellionSystem.Record(head, war, cause);
        List<Kingdom> joined = JoinKin(empire, head, war);
        WarCatalog.ApplyName(war);
        NomadRaidSystem.QueueHero(head, joined, NomadRaidSystem.HeroCauseRising);
        empire.data.nomad_rising_at = now;
        string text = string.Format(LM.Get("nomad_rising_tribe_history"), leader.Name, head.GetKingdomName(), empire.GetEmpireName());
        if (joined.Count > 0)
            text += string.Format(LM.Get("nomad_rising_joined"), string.Join(LM.Get("list_separator"), joined.Select(k => k.GetKingdomName())));
        EventRecorder.Record(empire, text, leader, head);
        TranslateHelper.LogMajor(text, head);
        LogService.LogInfo($"{NomadSouth.LogTag} 内附之部举兵：{leader.Name} 率{head.GetKingdomName()}({head.cities.Count}城 兵力{head.GetNationalPower():0})离{empire.GetEmpireName()}，" +
                           $"{joined.Count}部随之；正统{empire.Legitimacy} 有隙{NomadSouth.EmpireGap(empire):0.00}");
    }

    // 同族的游牧成员国(内附之部)与起兵一方接壤的：离开帝国，随起兵一方参战
    private static List<Kingdom> JoinKin(Empire empire, Kingdom rebel, War war)
    {
        string culture = CultureService.GetRealmCulture(rebel);
        var joined = new List<Kingdom>();
        foreach (Kingdom member in empire.kingdoms_list.ToList())
        {
            if (!Alive(member) || member == empire.CoreKingdom || !FrontierRelations.IsNomadRealm(member) ||
                !CultureService.SameKin(culture, CultureService.GetRealmCulture(member)) || !member.IsNeighbourWith(rebel) ||
                member.IsFactionRebelling() || member.IsLocalRebelling() || !RebellionSystem.CanAttempt(member)) continue;
            empire.leave(member, true, true);
            if (member.GetEmpire() == empire) continue;
            war.joinAttackers(member);
            joined.Add(member);
        }
        return joined;
    }

    // 内迁之城：不是都城，主流文化游牧、对本帝国是异族之地，归附满 rise_settled_years 年
    private static bool Uprooted(City city, Kingdom member, Empire empire, double now)
    {
        if (city?.data == null || city.isRekt() || city == member.capital) return false;
        if (!CultureService.GetMainCulture(city, initialize: false).IsNomadCulture() || !ForeignLandSystem.IsForeign(city, empire)) return false;
        double since = city.GetOrCreate().foreign_since;
        return since >= 0d && now >= since && Date.getYearsSince(since) + InheritedYears(empire, since) >= Rules.rise_settled_years;
    }

    // 剧本开局的老王朝(国祚按史实接着算，见 Empire.InFoundingGrace)：开局就在治下的异族之城，归附年数也接着算；
    // 开局以后才归附的照旧从归附时起算
    private static int InheritedYears(Empire empire, double since)
    {
        int offset = Math.Max(0, empire.data.constitutional_economy?.dynastic_age_offset ?? 0);
        // 剧本开局的帝国 created_time 可能就是 0(开局那一刻)
        double start = Math.Max(0d, empire.data.created_time);
        if (offset <= 0 || since < start) return 0;
        return Date.getYearsSince(start) - Date.getYearsSince(since) <= StartSlackYears ? offset : 0;
    }

    // 开局后头几年第一次记下的异族之城，算开局就在的
    private const int StartSlackYears = 2;

    private static void Rise(Empire empire, List<City> uprooted, double now)
    {
        // 同族内迁之城最多的那一族，挑人口最多的一座起头
        IGrouping<string, City> kin = uprooted.GroupBy(city => CultureService.GetMainCulture(city, initialize: false))
            .OrderByDescending(group => group.Count()).First();
        City seat = kin.OrderByDescending(city => city.getPopulationPeople()).First();
        Kingdom origin = seat.kingdom;
        PersonView leader = RoleRecruit.Rebel(seat);
        if (!leader.Exists)
            leader = PersonView.Of(seat.units?.Where(actor => actor != null && !actor.isRekt() && actor.isAlive() && actor.isAdult() &&
                                                  !actor.IsRulerPerson() && actor.CanFoundCivKingdom())
                .OrderByDescending(actor => actor.data?.renown ?? 0).FirstOrDefault());
        if (!leader.Exists) return;
        string originName = origin.GetKingdomName();
        RebellionCauseData cause = RebellionSystem.Capture(origin, seat, "nomad_rising_cause",
            string.Format(LM.Get("nomad_rising_cause_detail"), empire.Legitimacy));
        Kingdom rebel = KingdomFounding.Found(seat, leader, rebellion: true);
        if (rebel == null) return;
        if (!rebel.StartLocalRebelling(EmpireWarType.民族叛乱))
        {
            RebellionStartupService.RollbackCitySplit(seat, origin, rebel);
            return;
        }
        War war = World.world.diplomacy.startWar(rebel, origin, WarTypeLibrary.rebellion);
        if (war == null)
        {
            RebellionStartupService.RollbackCitySplit(seat, origin, rebel);
            return;
        }
        war.SetEmpireWarType(EmpireWarType.民族叛乱);
        RebellionSystem.Record(rebel, war, cause);
        // 相连的同族内迁之城跟着走
        var kinCities = new HashSet<City>(kin);
        var queue = new Queue<City>(rebel.cities.ToList());
        var reached = new HashSet<City>(rebel.cities);
        int followed = 0;
        while (queue.Count > 0 && rebel.cities.Count < Rules.rise_most)
        {
            City from = queue.Dequeue();
            foreach (City next in from.neighbours_cities.ToList())
            {
                if (rebel.cities.Count >= Rules.rise_most) break;
                if (!reached.Add(next) || !kinCities.Contains(next) || next.isRekt() || next.kingdom == rebel ||
                    next.kingdom?.GetEmpire() != empire || next == next.kingdom.capital) continue;
                next.joinAnotherKingdom(rebel, pRebellion: true);
                if (next.kingdom != rebel) continue;
                followed++;
                queue.Enqueue(next);
            }
        }
        RebellionStartupService.RaiseUprisingMilitia(rebel, 0.6f);
        List<Kingdom> joined = JoinKin(empire, rebel, war);
        WarCatalog.ApplyName(war);
        // 首领称汗建国、为雄主(下个月办)
        NomadRaidSystem.QueueHero(rebel, joined, NomadRaidSystem.HeroCauseRising);
        empire.data.nomad_rising_at = now;
        string text = string.Format(LM.Get("nomad_rising_history"), leader.Name, originName, rebel.GetKingdomName(),
            empire.GetEmpireName());
        if (joined.Count > 0)
            text += string.Format(LM.Get("nomad_rising_joined"), string.Join(LM.Get("list_separator"), joined.Select(k => k.GetKingdomName())));
        EventRecorder.Record(empire, text, leader, origin);
        TranslateHelper.LogMajor(text, rebel);
        LogService.LogInfo($"{NomadSouth.LogTag} 内迁起兵：{leader.Name} 在{seat.GetCityName()}({originName})起兵立{rebel.GetKingdomName()}，" +
                           $"随之{followed}城，{joined.Count}部离{empire.GetEmpireName()}来投；正统{empire.Legitimacy} 有隙{NomadSouth.EmpireGap(empire):0.00}");
    }
}
