using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.AI.KingdomAI;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 霸府时局(用户 2026-12-16 "唐朝末年或者东汉末年的情况, 能不能变成大家都是军府, 但是中央彻底失去掌控力, 谁掌握天子谁就可以
// 号令诸侯"，定的六条加"篡位会被群攻""有人扶持幼帝""多镇节度使也适配")。只管律令制的华夏王朝，数值在根目录 HegemonRules.json：
//   · 成局：土崩瓦解破局时各省不再各自立国，一律改世袭军府、名义仍奉天子(见 ProvincialCollapseSystem.BeginRising)；
//     世袭军府已占多半、国力压过朝廷、正统又低的，不等瓦解也成局。朝廷只剩京畿，军府不打京畿；
//   · 挟天子：无人挟制时强镇率兵入京；已有人挟制的，够强的别镇起兵争奉天子，打赢了换他；天子也会出奔去投更强的一镇。
//     当权者就是本朝权臣(powerful_minister_*)，他死了由本镇新君接着挟制；
//   · 号令：奉诏讨伐邻镇，弱小亲附的随征、受赏，极弱的归附(编进他兼领的镇，满了就并入本镇)，强镇不奉诏、出兵相救；
//   · 不马上篡位：天下没归一前只专权、封国公、加九锡；归一后才受禅。智谋短浅的会提前称帝。凡篡位，别的军府一律起兵，
//     其中最强的一家拥立前朝宗室、另立朝廷，自己做那边的当权者。还没篡位时，不服的强镇也可能另立宗室；
//   · 兼镇(见 CommandAreaSystem)：一人领的几镇算一方，国力合计、同进同退、不互攻；时局里强镇可自领邻近弱镇；
//   · 爵命(用户 2026-12-17 "称王要获得天子的授予，没有授予只能是节度使""一般只能赐予国公""加九锡的才是王")：军府不自己称王。
//     有人挟制天子的，封赏都由他代天子下：亲附的镇至多封国公，加了九锡的(只有当权者自己)才进爵为王、改军为国。爵随镇传；
//   · 地图(同日"节度使也不再帝国图层，只不过是一个色系，像战国那样成诸侯")：帝国图层上诸镇各画各的，与朝廷同一色系，
//     整个势力外圈描金(见 EmpireMembershipService.MapEmpire、SphereOf)；
//   · 收场：受禅；诸镇平尽；或天子诛了权臣、逐镇收回。
// 状态存 EmpireData.warlord_era_at、hegemon_*。军府互攻、配色、不奉诏复用南明诸镇那一套(见 SouthernGarrisonSystem)。
public static class HegemonCourt
{
    private const string Tag = "[EmpireCraft][霸府]";
    private const int NamesShown = 4;
    private static readonly Dictionary<long, double> Months = new();
    private static object _world;

    private static HegemonRules Rules => HegemonRules.Config;
    private static bool Alive(Kingdom kingdom) => kingdom?.data != null && !kingdom.isRekt();

    #region 读

    public static bool Active(Empire empire) =>
        empire?.data != null && empire.data.warlord_era_at >= 0d && !empire.isRekt() && !empire.IsArchived();

    // 时局里的军府(京畿以外的世袭军府)
    public static bool IsLord(Kingdom kingdom) =>
        Alive(kingdom) && kingdom.GetEmpire() is Empire empire && Active(empire) && kingdom != empire.CoreKingdom &&
        EmpireCraftKingdomBehCheckKingdomType.IsHereditaryGarrison(kingdom, kingdom.GetRegime());

    // 挟制天子的那一镇；没有为空
    public static Kingdom HolderOf(Empire empire)
    {
        if (!Active(empire) || empire.data.hegemon_kingdom_id < 0) return null;
        Kingdom holder = World.world?.kingdoms?.get(empire.data.hegemon_kingdom_id);
        return IsLord(holder) && holder.GetEmpire() == empire && holder.HasRulerPerson() ? holder : null;
    }

    public static bool Held(Empire empire) => HolderOf(empire) != null;

    // 记着有人挟制天子；那一镇君位一时空着也算
    public static bool Seized(Empire empire) => Active(empire) && empire.data.hegemon_kingdom_id >= 0;

    // 同奉一位天子的这一圈(地图描金)：朝廷、诸镇都算；不在时局里为空
    public static Empire SphereOf(Kingdom kingdom) =>
        kingdom != null && kingdom.IsInEmpire() && kingdom.GetEmpire() is Empire empire && Active(empire) ? empire : null;

    // 天子(或代天子的当权者)给的爵：HegemonRules.StageDuke 国公、StageKing 王；没有为 0
    public static int RankOf(Kingdom kingdom) => IsLord(kingdom) ? kingdom.GetOrCreate().hegemon_rank : 0;

    public static bool IsHolder(Kingdom kingdom) => Alive(kingdom) && HolderOf(kingdom.GetEmpire()) == kingdom;

    private static List<Kingdom> Lords(Empire empire) => empire.kingdoms_list.Where(IsLord).ToList();

    // 一方势力：一镇连同它兼领的各镇、同一位君主名下的各镇。主镇在前
    private static List<Kingdom> Bloc(Empire empire, Kingdom kingdom)
    {
        Kingdom seat = CommandAreaSystem.MapSeat(kingdom);
        // 主镇已不是军府(收回改了州郡)的，各算各的
        if (!IsLord(seat)) seat = kingdom;
        var bloc = new List<Kingdom> { seat };
        foreach (Kingdom other in empire.kingdoms_list)
            if (other != seat && IsLord(other) && (CommandAreaSystem.MapSeat(other) == seat ||
                                                  other.HasRulerPerson() && seat.HasRulerPerson() && RulerPersonText.SameRuler(other, seat)))
                bloc.Add(other);
        return bloc;
    }

    // 各方，国力大的在前
    private static List<(Kingdom seat, List<Kingdom> bloc, double power)> Blocs(Empire empire)
    {
        var seen = new HashSet<Kingdom>();
        var result = new List<(Kingdom seat, List<Kingdom> bloc, double power)>();
        foreach (Kingdom lord in Lords(empire))
        {
            if (seen.Contains(lord)) continue;
            List<Kingdom> bloc = Bloc(empire, lord);
            foreach (Kingdom member in bloc) seen.Add(member);
            if (bloc[0].HasRulerPerson() && bloc[0].capital != null) result.Add((bloc[0], bloc, Power(bloc)));
        }
        return result.OrderByDescending(entry => entry.power).ToList();
    }

    private static double Power(IEnumerable<Kingdom> bloc) => bloc.Where(Alive).Sum(kingdom => kingdom.GetNationalPower());

    private static int YearsSince(double at) =>
        at < 0d || World.world.getCurWorldTime() < at ? 0 : Date.getYearsSince(at);

    private static bool Borders(List<Kingdom> bloc, Kingdom other) => bloc.Any(member => member.IsNeighbourWith(other));

    private static bool Busy(IEnumerable<Kingdom> bloc) =>
        bloc.Any(member => member.getWars().Any(war => war?.data != null && !war.hasEnded()));

    // 占天下几成；alone：同一天下里再没有别国。没有帝国法理的天下只看有没有同文化圈的别国
    private static float Share(Empire empire, out bool alone)
    {
        Kingdom core = empire.CoreKingdom;
        EmpireCore lead = TianxiaSystem.LeadOf(core.capital);
        List<City> cities = lead == null ? new List<City>() : TianxiaSystem.Cities(lead);
        if (cities.Count == 0)
        {
            alone = !World.world.kingdoms.Any(kingdom => Alive(kingdom) && !kingdom.wild && kingdom.cities?.Count > 0 &&
                                                        kingdom.GetEmpire() != empire && UnificationSystem.SameSphere(kingdom, core));
            return alone ? 1f : 0f;
        }
        int held = cities.Count(city => city?.kingdom != null && city.kingdom.GetEmpire() == empire);
        alone = cities.All(city => city?.kingdom == null || city.kingdom.wild || city.kingdom.isNeutral() || city.kingdom.GetEmpire() == empire);
        return held / (float)cities.Count;
    }

    #endregion

    #region 成局

    private static bool Fits(Empire empire)
    {
        Kingdom core = empire?.CoreKingdom;
        return empire?.data != null && !empire.isRekt() && !empire.IsArchived() && Alive(core) && core.capital != null &&
               core.GetRegime()?.type == RegimeType.LvLing && empire.HasEmperorPerson() &&
               InstitutionSystem.GetCultureLine(CultureService.GetRealmCulture(core)) == "Huaxia" &&
               !RepublicSystem.IsRepublic(empire) && !ParliamentSystem.HasParliament(empire) &&
               !ConstitutionSystem.HasConstitution(empire) && !StateModernization.IsModernPower(core);
    }

    // 能改军府的成员(同 SouthernGarrisonSystem.Enfeoff)
    private static List<Kingdom> Candidates(Empire empire) => empire.kingdoms_list.Where(member =>
        Alive(member) && member != empire.CoreKingdom && member.cities?.Count > 0 && !member.IsFactionRebelling() && !member.IsLocalRebelling() &&
        member.GetOrCreate().jimi_mode == 0 && member.GetKingdomType() != KingdomType.LvLing_zhili &&
        member.GetRegime()?.type == RegimeType.LvLing).ToList();

    // 土崩瓦解破局时问：成霸府时局，不各自立国
    public static bool TryBegin(Empire empire, string why)
    {
        if (!Rules.enabled || Active(empire) || !Fits(empire) || Candidates(empire).Count < Rules.min_lords) return false;
        Begin(empire, why);
        return true;
    }

    private static void Begin(Empire empire, string why)
    {
        empire.data.warlord_era_at = World.world.getCurWorldTime();
        empire.data.hegemon_kingdom_id = -1L;
        foreach (Kingdom member in empire.kingdoms_list)
            if (Alive(member)) member.GetOrCreate().hegemon_rank = 0;
        SouthernGarrisonSystem.Enfeoff(empire);
        World.world.zone_calculator?.dirtyAndClear();
        Say(empire, empire.EmperorPerson, empire.CoreKingdom, "hegemon_begin_history", true, empire.GetEmpireFullName());
        LogService.LogInfo($"{Tag} {empire.GetEmpireFullName()} 成局({why})：军府 {Lords(empire).Count} 家");
    }

    // 世袭军府自己坐大，朝廷已压不住
    private static void Drift(Empire empire)
    {
        if (!Rules.enabled || !Fits(empire) || SouthernGarrisonSystem.Active(empire) || SchismSystem.Active(empire) ||
            ProvincialCollapseSystem.Active(empire) || UnificationSystem.InGrace(empire.CoreKingdom)) return;
        List<Kingdom> lords = empire.kingdoms_list.Where(kingdom => kingdom != empire.CoreKingdom && Alive(kingdom) &&
            EmpireCraftKingdomBehCheckKingdomType.IsHereditaryGarrison(kingdom, kingdom.GetRegime())).ToList();
        if (lords.Count < Rules.min_lords) return;
        int members = empire.kingdoms_list.Count(kingdom => kingdom != empire.CoreKingdom && Alive(kingdom));
        if (Rules.Drifts(lords.Count, members, Power(lords), empire.CoreKingdom.GetNationalPower(), empire.Legitimacy))
            Begin(empire, $"藩镇坐大 {lords.Count}/{members}");
    }

    private static void End(Empire empire, string key)
    {
        if (empire?.data == null) return;
        if (empire.data.hegemon_kingdom_id >= 0) Release(empire);
        empire.data.warlord_era_at = -1d;
        empire.data.hegemon_war_id = -1L;
        World.world.zone_calculator?.dirtyAndClear();
        if (key != null) Say(empire, empire.EmperorPerson, empire.CoreKingdom, key, true, empire.GetEmpireFullName());
        LogService.LogInfo($"{Tag} {empire.GetEmpireFullName()} 收场({key ?? "不再适用"})");
    }

    #endregion

    #region 每月、每年

    public static void ResetWorldState()
    {
        Months.Clear();
        _world = null;
    }

    // 每月(见 Empire.update)：权臣跟着当权者走；一年推一次时局
    public static void Update(Empire empire)
    {
        if (empire?.data == null || World.world == null || empire.isRekt() || empire.IsArchived()) return;
        if (!ReferenceEquals(_world, World.world))
        {
            _world = World.world;
            Months.Clear();
        }
        double now = World.world.getCurWorldTime();
        if (Months.TryGetValue(empire.id, out double last) && now >= last && Date.getMonthsSince(last) < 1) return;
        Months[empire.id] = now;
        try
        {
            EmpireData data = empire.data;
            bool due = data.hegemon_year_at < 0d || now < data.hegemon_year_at || Date.getYearsSince(data.hegemon_year_at) >= 1;
            if (due) data.hegemon_year_at = now;
            if (!Active(empire))
            {
                if (due) Drift(empire);
                return;
            }
            // 皇位正空着：等新君即位再说
            if (!empire.HasEmperorPerson()) return;
            if (!Rules.enabled || !Fits(empire))
            {
                End(empire, null);
                return;
            }
            if (data.hegemon_kingdom_id >= 0) Sync(empire);
            if (due) Year(empire);
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"{Tag} {empire.GetEmpireName()} 出错：{exception}");
        }
    }

    private static void Year(Empire empire)
    {
        var blocs = Blocs(empire);
        if (blocs.Count == 0)
        {
            End(empire, "hegemon_end_history");
            return;
        }
        Kingdom holder = HolderOf(empire);
        SouthernGarrisonSystem.Recolor(empire);
        Adopt(empire, blocs);
        blocs = Blocs(empire);
        if (holder == null)
        {
            if (!Enter(empire, blocs))
            {
                Reclaim(empire, blocs);
                Ennoble(empire, null, blocs);
            }
        }
        else if (!Throne(empire, holder, blocs) && !Plot(empire, holder) && !Flee(empire, holder, blocs) && !Rival(empire, holder, blocs))
        {
            Contest(empire, holder, blocs);
            Edict(empire, holder, blocs);
            Ennoble(empire, holder, blocs);
        }
        if (Active(empire)) SouthernGarrisonSystem.Feuds(empire, Rules.feud_chance, Rules.feuds_per_year);
    }

    #endregion

    #region 挟天子

    // 权臣一栏就是当权者：换了君主(承袭)的由新君接着挟制；那一镇没了、离了帝国的天子脱身
    private static void Sync(Empire empire)
    {
        Kingdom holder = HolderOf(empire);
        EmpireData data = empire.data;
        if (holder == null)
        {
            Kingdom gone = World.world.kingdoms.get(data.hegemon_kingdom_id);
            // 君位一时空着的等下个月
            if (IsLord(gone) && gone.GetEmpire() == empire && Date.getMonthsSince(data.hegemon_seen_at) < 12) return;
            string name = data.hegemon_name;
            Release(empire);
            Say(empire, empire.EmperorPerson, empire.CoreKingdom, "hegemon_lost_history", true, name, empire.EmperorPerson.Name);
            return;
        }
        // 兼镇的主镇换了人接掌、主镇并进别镇的，天子随主镇走
        PersonView ruler = holder.RulerPerson(), emperor = empire.EmperorPerson;
        double now = World.world.getCurWorldTime();
        data.hegemon_seen_at = now;
        if (data.hegemon_ruler_id > 0 && ruler.Identity != null && data.hegemon_ruler_id != ruler.Identity.id)
            Say(empire, ruler, holder, "hegemon_inherit_history", false, ruler.Name, data.hegemon_name, emperor.Name);
        if (ruler.Identity != null) data.hegemon_ruler_id = ruler.Identity.id;
        data.hegemon_name = ruler.Name;
        data.powerful_minister_id = ruler.Id;
        data.powerful_minister_identity_id = ruler.Identity?.id ?? -1L;
        data.powerful_minister_progress = 100;
        data.powerful_minister_is_regent = data.powerful_minister_is_empress_dowager = false;
        data.powerful_minister_is_former_empress = data.powerful_minister_is_consort_kin = false;
        data.powerful_minister_emperor_id = emperor.Id;
        data.powerful_minister_title_id = -1L;
        data.last_powerful_minister_timestamp = now;
        if (data.powerful_minister_stage_timestamp < 0d) data.powerful_minister_stage_timestamp = now;
        data.powerful_minister_stage = Math.Max(Math.Max(data.powerful_minister_stage, HegemonRules.StageDominant),
            holder.GetOrCreate().hegemon_rank);
        data.is_been_controlled = true;
    }

    private static void Seize(Empire empire, Kingdom holder)
    {
        EmpireData data = empire.data;
        empire.ResetPowerfulMinister();
        data.hegemon_kingdom_id = holder.id;
        data.hegemon_since = data.hegemon_seen_at = World.world.getCurWorldTime();
        data.hegemon_ruler_id = -1L;
        data.hegemon_war_id = -1L;
        Sync(empire);
        EmpireCraftKingdomBehCheckKingdomType.SyncKingdomStatus(holder);
    }

    private static void Release(Empire empire)
    {
        empire.data.hegemon_kingdom_id = empire.data.hegemon_ruler_id = empire.data.hegemon_war_id = -1L;
        empire.data.hegemon_since = -1d;
        empire.ResetPowerfulMinister();
    }

    // 入京：挨着京畿、压得住朝廷的最强一方
    private static bool Enter(Empire empire, List<(Kingdom seat, List<Kingdom> bloc, double power)> blocs)
    {
        double court = empire.CoreKingdom.GetNationalPower();
        foreach (var (seat, bloc, power) in blocs)
        {
            if (!Rules.MayEnter(power, court) || !seat.RulerPerson().Adult || !Borders(bloc, empire.CoreKingdom)) continue;
            if (UnityEngine.Random.value >= Rules.enter_chance) return false;
            PersonView ruler = seat.RulerPerson();
            Seize(empire, seat);
            Say(empire, ruler, seat, "hegemon_enter_history", true, ruler.Name, seat.GetKingdomName(), empire.EmperorPerson.Name);
            ruler.Note(Text("hegemon_enter_history", ruler.Name, seat.GetKingdomName(), empire.EmperorPerson.Name), major: true);
            return true;
        }
        return false;
    }

    // 争奉天子：够强的一方起兵打当权者，打赢了天子归他(见 OnWarEnded)
    private static void Contest(Empire empire, Kingdom holder, List<(Kingdom seat, List<Kingdom> bloc, double power)> blocs)
    {
        War pending = empire.data.hegemon_war_id < 0 ? null : World.world.wars.get(empire.data.hegemon_war_id);
        if (pending?.data != null && !pending.hasEnded()) return;
        empire.data.hegemon_war_id = -1L;
        List<Kingdom> ours = Bloc(empire, holder);
        double power = Power(ours);
        int years = YearsSince(empire.data.hegemon_since);
        foreach (var entry in blocs)
        {
            if (entry.seat == ours[0] || !Rules.MayContest(entry.power, power, years) || !entry.seat.RulerPerson().Adult ||
                Busy(entry.bloc) || !ours.Any(member => Borders(entry.bloc, member)) && !Borders(entry.bloc, empire.CoreKingdom)) continue;
            if (UnityEngine.Random.value >= Rules.contest_chance) continue;
            War war = Attack(empire, entry.seat, holder, entry.bloc, ours);
            if (war == null) continue;
            empire.data.hegemon_war_id = war.data.id;
            PersonView challenger = entry.seat.RulerPerson();
            Say(empire, challenger, entry.seat, "hegemon_contest_history", true, challenger.Name, entry.seat.GetKingdomName(),
                holder.RulerPerson().Name);
            return;
        }
    }

    // 仗打完(见 WarPatch)：争奉天子的攻方胜了，天子易手
    public static void OnWarEnded(War war, WarWinner winner)
    {
        try
        {
            if (war?.data == null || ModClass.EMPIRE_MANAGER == null || World.world == null) return;
            long id = war.data.id;
            foreach (Empire empire in ModClass.EMPIRE_MANAGER)
            {
                if (empire?.data == null || empire.data.hegemon_war_id != id) continue;
                empire.data.hegemon_war_id = -1L;
                Kingdom victor = war.main_attacker;
                if (winner != WarWinner.Attackers || !Active(empire) || !IsLord(victor) || victor.GetEmpire() != empire || !victor.HasRulerPerson() ||
                    !empire.HasEmperorPerson()) return;
                string former = empire.data.hegemon_name;
                PersonView ruler = victor.RulerPerson();
                Seize(empire, victor);
                Say(empire, ruler, victor, "hegemon_contest_won_history", true, ruler.Name, former, empire.EmperorPerson.Name);
                return;
            }
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"{Tag} 战后易手出错：{exception.Message}");
        }
    }

    // 天子出奔：当权者势衰，另有一方强得多，天子去投他
    private static bool Flee(Empire empire, Kingdom holder, List<(Kingdom seat, List<Kingdom> bloc, double power)> blocs)
    {
        double power = Power(Bloc(empire, holder));
        var host = blocs.FirstOrDefault(entry => !entry.bloc.Contains(holder) && entry.seat.RulerPerson().Adult);
        if (host.seat == null || !Rules.MayFlee(host.power, power) || UnityEngine.Random.value >= Rules.flee_chance) return false;
        string former = empire.data.hegemon_name;
        PersonView ruler = host.seat.RulerPerson();
        Seize(empire, host.seat);
        Say(empire, ruler, host.seat, "hegemon_flee_history", true, empire.EmperorPerson.Name, former, ruler.Name, host.seat.GetKingdomName());
        return true;
    }

    // 明君谋诛当权者：成了亲政，败了被废、另立幼主
    private static bool Plot(Empire empire, Kingdom holder)
    {
        PersonView emperor = empire.EmperorPerson, hegemon = holder.RulerPerson();
        if (!emperor.Adult || RulerQualitySystem.Of(emperor) != RulerQualitySystem.Grade.Wise ||
            UnityEngine.Random.value >= Rules.plot_chance) return false;
        if (UnityEngine.Random.value < Rules.plot_success)
        {
            string name = hegemon.Name;
            Release(empire);
            empire.AddMandate(5);
            Say(empire, emperor, empire.CoreKingdom, "hegemon_slain_history", true, emperor.Name, name);
            FactionPeople.Execute(hegemon, BiographySystem.Format("death_cause_executed_by", emperor.Name), emperor, destroy: true, countDeath: false);
        }
        else
        {
            EmpirePartitionSystem.DeposeFor(empire, hegemon);
            if (Held(empire) && empire.HasEmperorPerson()) Sync(empire);
        }
        return true;
    }

    // 无人挟制：天子趁机收回最弱、挨着京畿的一镇
    private static void Reclaim(Empire empire, List<(Kingdom seat, List<Kingdom> bloc, double power)> blocs)
    {
        PersonView emperor = empire.EmperorPerson;
        double court = empire.CoreKingdom.GetNationalPower();
        if (!emperor.Adult || RulerQualitySystem.Of(emperor) is not (RulerQualitySystem.Grade.Wise or RulerQualitySystem.Grade.Average) ||
            UnityEngine.Random.value >= Rules.reclaim_chance) return;
        for (int index = blocs.Count - 1; index >= 0; index--)
        {
            var entry = blocs[index];
            if (entry.power >= court || !Borders(entry.bloc, empire.CoreKingdom) || Busy(entry.bloc)) continue;
            Kingdom lord = entry.seat;
            string name = lord.GetKingdomName();
            CommandAreaSystem.Detach(empire, lord);
            lord.GetOrCreate().hegemon_rank = 0;
            // 同撤销军府(见 TempFac_撤销军府)：改回州郡
            Regime regime = lord.GetRegime();
            regime.SetAllowDiplomacy(false);
            regime.SetLeaderSelectMethod(LeaderSelectMethod.Exam);
            regime.SetAllowSupportCenterArmy(true);
            if (regime.GetTaxLevel() == TaxLevel.None) regime.SetTaxLevel(TaxLevel.Low);
            EmpireCraftKingdomBehCheckKingdomType.SyncKingdomStatus(lord);
            Say(empire, emperor, empire.CoreKingdom, "hegemon_reclaim_history", false, emperor.Name, name);
            return;
        }
    }

    #endregion

    #region 号令

    // 奉诏讨伐、招抚邻镇；进位
    private static void Edict(Empire empire, Kingdom holder, List<(Kingdom seat, List<Kingdom> bloc, double power)> blocs)
    {
        Advance(empire, holder);
        List<Kingdom> ours = Bloc(empire, holder);
        double power = Power(ours);
        var others = blocs.Where(entry => !entry.bloc.Contains(holder)).ToList();
        // 极弱的邻镇望风归附
        foreach (var weak in others.Where(entry => Rules.Submits(entry.power, power) && !Busy(entry.bloc) && ours.Any(member => Borders(entry.bloc, member)))
                     .OrderBy(entry => entry.power).ToList())
        {
            if (UnityEngine.Random.value >= Rules.submit_chance) continue;
            string name = weak.seat.GetKingdomName();
            PersonView lord = weak.seat.RulerPerson();
            foreach (Kingdom member in weak.bloc.ToList())
                if (!CommandAreaSystem.Enlist(empire, ours[0], member, Rules.area_max_members)) CommandAreaSystem.Merge(member, ours[0]);
            Say(empire, lord, ours[0], "hegemon_submit_history", false, name, holder.RulerPerson().Name);
            break;
        }
        if (Busy(ours) || UnityEngine.Random.value >= Rules.edict_chance) return;
        // 先讨够得着、打得过的最强一方：留着它迟早要来争
        others = Blocs(empire).Where(entry => !entry.bloc.Contains(holder)).ToList();
        var target = others.FirstOrDefault(entry => power >= entry.power * Rules.edict_ratio && !Busy(entry.bloc) &&
                                                    ours.Any(member => Borders(entry.bloc, member)));
        if (target.seat == null)
        {
            if (others.Count == 0) Beyond(empire, holder, ours, power);
            return;
        }
        Kingdom front = ours.First(member => Borders(target.bloc, member));
        War war = Attack(empire, front == ours[0] || Borders(target.bloc, ours[0]) ? ours[0] : front, target.seat, ours, target.bloc);
        if (war == null) return;
        Say(empire, holder.RulerPerson(), holder, "hegemon_edict_history", true, holder.RulerPerson().Name, target.seat.GetKingdomName());
        var rewarded = new List<string>();
        foreach (var entry in others)
        {
            if (entry.seat == target.seat || Busy(entry.bloc)) continue;
            bool near = target.bloc.Any(member => Borders(entry.bloc, member));
            if (Rules.Follows(entry.power, power))
            {
                // 亲附的随征：挨着对方、对当权者有好感
                if (!near || !entry.seat.isOpinionTowardsKingdomGood(holder)) continue;
                foreach (Kingdom member in entry.bloc) ZhouEraSystem.JoinSide(war, member, true);
                entry.seat.RulerPerson().AddRenown(Rules.reward_renown);
                rewarded.Add(entry.seat.GetKingdomName());
            }
            else if (near && Rules.Defies(entry.power, power) && UnityEngine.Random.value < Rules.defy_chance)
            {
                foreach (Kingdom member in entry.bloc) ZhouEraSystem.JoinSide(war, member, false);
                Say(empire, entry.seat.RulerPerson(), entry.seat, "hegemon_defy_history", false, entry.seat.GetKingdomName(), target.seat.GetKingdomName());
            }
        }
        if (rewarded.Count > 0) Say(empire, holder.RulerPerson(), holder, "hegemon_reward_history", false, Join(rewarded));
    }

    // 境内诸镇已平：奉诏讨伐天下里还自立的别国
    private static void Beyond(Empire empire, Kingdom holder, List<Kingdom> ours, double power)
    {
        Kingdom target = World.world.kingdoms.Where(kingdom => Alive(kingdom) && !kingdom.wild && kingdom.capital != null &&
                kingdom.GetEmpire() != empire && UnificationSystem.SameRealm(kingdom, empire.CoreKingdom) && Borders(ours, kingdom) &&
                !ours.Any(member => member.isInWarWith(kingdom)))
            .OrderBy(kingdom => kingdom.GetNationalPower()).FirstOrDefault();
        if (target == null || power < WarSituation.Power(FrontSystem.Realm(target) ?? target) * Rules.edict_ratio) return;
        Kingdom front = ours.First(member => member.IsNeighbourWith(target));
        War war = World.world.diplomacy.startWar(front, target, WarTypeLibrary.normal);
        if (war?.data == null) return;
        WarGoalSystem.Preset(war, WarGoal.夺城);
        WarObjective.Aim(war, target.capital);
        foreach (Kingdom member in ours) ZhouEraSystem.JoinSide(war, member, true);
        Say(empire, holder.RulerPerson(), holder, "hegemon_edict_history", true, holder.RulerPerson().Name, target.GetKingdomName());
    }

    // 一方打一方：主攻打主守的都城，两边的属镇随主帅参战；别人不拉进来(见 HolyRomanSystem.ContainedWar)
    private static War Attack(Empire empire, Kingdom attacker, Kingdom target, List<Kingdom> ours, List<Kingdom> theirs)
    {
        if (!Alive(attacker) || !Alive(target) || target.capital == null || attacker.isInWarWith(target)) return null;
        War war;
        SouthernGarrisonSystem.Declaring = true;
        try
        {
            war = World.world.diplomacy.startWar(attacker, target, WarTypeLibrary.normal);
        }
        finally
        {
            SouthernGarrisonSystem.Declaring = false;
        }
        if (war?.data == null) return null;
        WarGoalSystem.Preset(war, WarGoal.夺城);
        WarObjective.Aim(war, target.capital);
        foreach (Kingdom member in ours) ZhouEraSystem.JoinSide(war, member, true);
        foreach (Kingdom member in theirs) ZhouEraSystem.JoinSide(war, member, false);
        return war;
    }

    // 诸镇火并开打以后：双方的属镇随主帅参战(见 SouthernGarrisonSystem.Feuds)
    public static void RallyBlocs(Empire empire, War war, Kingdom attacker, Kingdom target)
    {
        if (!Active(empire)) return;
        foreach (Kingdom member in Bloc(empire, attacker)) ZhouEraSystem.JoinSide(war, member, true);
        foreach (Kingdom member in Bloc(empire, target)) ZhouEraSystem.JoinSide(war, member, false);
    }

    // 封国公、加九锡
    private static void Advance(Empire empire, Kingdom holder)
    {
        EmpireData data = empire.data;
        int next = Rules.Stage(data.powerful_minister_stage, YearsSince(data.hegemon_since));
        if (next <= data.powerful_minister_stage) return;
        data.powerful_minister_stage = next;
        data.powerful_minister_stage_timestamp = World.world.getCurWorldTime();
        PersonView ruler = holder.RulerPerson();
        Bestow(holder, next);
        string key = next >= HegemonRules.StageKing ? "hegemon_king_history" : "hegemon_duke_history";
        Say(empire, ruler, holder, key, true, ruler.Name);
        ruler.Note(Text(key, ruler.Name), major: true);
    }

    // 受爵。封王的改军为国：都城所在的王国法理归他(天子自己用着的不动)
    private static void Bestow(Kingdom lord, int rank)
    {
        var data = lord.GetOrCreate();
        data.hegemon_rank = Math.Max(data.hegemon_rank, rank);
        if (data.hegemon_rank < HegemonRules.StageKing) return;
        KingdomTitle title = lord.capital?.GetTitle();
        if (!lord.HasMainTitle() && title != null && !title.isRekt() && title.main_kingdom != lord.GetEmpire()?.CoreKingdom)
            lord.SetMainTitle(title);
        lord.SetKingdomType(KingdomType.LvLing_kingdom);
        EmpireCraftKingdomBehCheckKingdomType.SyncKingdomStatus(lord);
        World.world.zone_calculator?.dirtyAndClear();
    }

    // 封国公：亲附当权者(没人挟制时是亲附朝廷)的一镇，强的在前
    private static void Ennoble(Empire empire, Kingdom holder, List<(Kingdom seat, List<Kingdom> bloc, double power)> blocs)
    {
        if (UnityEngine.Random.value >= Rules.ennoble_chance) return;
        Kingdom giver = holder ?? empire.CoreKingdom;
        Kingdom lord = blocs.Where(entry => Alive(entry.seat) && !entry.bloc.Contains(holder) && IsLord(entry.seat) && entry.seat.HasRulerPerson() &&
                RankOf(entry.seat) < HegemonRules.StageDuke && !entry.seat.isInWarWith(giver) && entry.seat.isOpinionTowardsKingdomGood(giver))
            .Select(entry => entry.seat).FirstOrDefault();
        if (lord == null) return;
        Bestow(lord, HegemonRules.StageDuke);
        PersonView ruler = lord.RulerPerson();
        string text = holder == null
            ? Text("hegemon_ennoble_history", empire.EmperorPerson.Name, lord.GetKingdomName(), ruler.Name)
            : Text("hegemon_ennoble_for_history", holder.RulerPerson().Name, lord.GetKingdomName(), ruler.Name);
        EventRecorder.Record(empire, text, ruler, lord);
        ruler.Note(text);
        LogService.LogInfo($"{Tag} {text}");
    }

    // 强镇自领邻近弱镇(多镇节度使)
    private static void Adopt(Empire empire, List<(Kingdom seat, List<Kingdom> bloc, double power)> blocs)
    {
        var taken = new HashSet<Kingdom>();
        foreach (var strong in blocs)
        {
            if (taken.Contains(strong.seat) || strong.bloc.Count >= Rules.area_max_members || Busy(strong.bloc) ||
                UnityEngine.Random.value >= Rules.adopt_chance) continue;
            var weak = blocs.Where(entry => entry.bloc.Count == 1 && entry.seat != strong.seat && !taken.Contains(entry.seat) &&
                                            !IsHolder(entry.seat) && entry.power < strong.seat.GetNationalPower() * Rules.adopt_ratio &&
                                            !Busy(entry.bloc) && Borders(strong.bloc, entry.seat))
                .OrderBy(entry => entry.power).FirstOrDefault();
            if (weak.seat == null || !CommandAreaSystem.Enlist(empire, strong.seat, weak.seat, Rules.area_max_members)) continue;
            taken.Add(weak.seat);
            taken.Add(strong.seat);
        }
    }

    #endregion

    #region 篡位、群起讨伐、另立宗室

    private static bool Throne(Empire empire, Kingdom holder, List<(Kingdom seat, List<Kingdom> bloc, double power)> blocs)
    {
        PersonView ruler = holder.RulerPerson();
        if (!ruler.Adult) return false;
        int rivals = blocs.Count(entry => !entry.bloc.Contains(holder));
        bool alone = false;
        float share = rivals > 0 ? 0f : Share(empire, out alone);
        HegemonRules.Throne wish = Rules.WantsThrone(rivals, share, alone, empire.data.powerful_minister_stage, ruler.Stat("intelligence"),
            YearsSince(empire.data.hegemon_since));
        if (wish == HegemonRules.Throne.Wait) return false;
        bool rash = wish == HegemonRules.Throne.Rash;
        if (UnityEngine.Random.value >= (rash ? Rules.rash_chance : Rules.accept_chance)) return false;
        return Usurp(empire, holder, blocs.Where(entry => !entry.bloc.Contains(holder)).ToList(), rash);
    }

    private static bool Usurp(Empire empire, Kingdom holder, List<(Kingdom seat, List<Kingdom> bloc, double power)> foes, bool rash)
    {
        Kingdom court = empire.CoreKingdom;
        if (!holder.hasCapital() || !holder.HasRulerPerson() || holder.GetEmpire() != empire) return false;
        // 不许自立(见 SecessionGate)：别镇起不了兵，就不提前称帝
        if (foes.Count > 0 && SecessionGate.Forbids("篡位群攻", empire.GetEmpireFullName())) return false;
        PersonView ruler = holder.RulerPerson();
        string oldName = empire.GetEmpireFullName(), rulerName = ruler.Name;
        double power = Power(Bloc(empire, holder));
        // 前朝还在位时先挑好宗室：别镇里最强的一方拥立幼主，肯附从的跟过去
        Empire loyal = null;
        Kingdom patron = null;
        Actor royal = null;
        foreach (var entry in foes)
        {
            if (entry.power < power * Rules.patron_ratio) break;
            List<Kingdom> attached = foes.Where(other => other.seat != entry.seat && other.power < entry.power * Rules.attach_ratio &&
                                                         UnityEngine.Random.value < Rules.attach_chance).SelectMany(other => other.bloc).ToList();
            loyal = EmpirePartitionSystem.RaiseRoyal(empire, entry.seat, entry.bloc.Concat(attached).ToList(), renameSource: false, out royal);
            if (loyal == null) continue;
            patron = entry.seat;
            break;
        }
        // 受禅：当权者的镇接任中央，京畿并进去(见 Empire.TransferCoreTo；settledContest 不走宗室集体出走那一套，由下面的群起讨伐代替)
        PersonView previous = empire.EmperorPerson;
        Release(empire);
        empire.data.warlord_era_at = -1d;
        if (!empire.TransferCoreTo(holder, settledContest: true))
        {
            LogService.LogWarning($"{Tag} {rulerName} 接任中央失败，{oldName} 照旧");
            empire.data.warlord_era_at = World.world.getCurWorldTime();
            if (loyal == null) return false;
            Enthrone(loyal, patron);
            ImperialLegitimacyChallengeService.DeclareDynasticRivals(loyal, empire, war: true);
            return true;
        }
        previous.Note(string.Format(LM.Get("personal_history_deposed_by_powerful_minister"), rulerName), relatedActorId: empire.EmperorPerson.Id);
        EmpireCraftKingdomBehCheckKingdomType.SyncKingdomStatus(holder);
        empire.data.minister_usurper_id = empire.EmperorPerson.Id;
        if (Alive(court) && court != holder) CommandAreaSystem.Merge(court, holder);
        string newName = empire.GetEmpireFullName();
        Say(empire, empire.EmperorPerson, holder, rash ? "hegemon_usurp_history" : "hegemon_accept_history", true, rulerName, oldName, newName);
        LogService.LogInfo($"{Tag} {rulerName} {(rash ? "未统一即称帝" : "受禅")}：{oldName} → {newName}，别镇 {foes.Count} 方");
        if (loyal != null)
        {
            Enthrone(loyal, patron);
            Say(loyal, patron.RulerPerson(), loyal.CoreKingdom, "hegemon_raise_history", true, patron.RulerPerson().Name, royal.getName(),
                loyal.CoreKingdom.capital.GetCityName(), loyal.GetEmpireFullName());
            ImperialLegitimacyChallengeService.DeclareDynasticRivals(loyal, empire, war: true);
        }
        Rise(empire, holder, loyal, foes.Select(entry => entry.bloc).ToList(), newName);
        if (foes.Count > 0) UpheavalGuard.Mark(empire, "篡位群攻", detail: $"别镇 {foes.Count} 方");
        World.world.zone_calculator?.dirtyAndClear();
        return true;
    }

    // 不奉新朝的军府脱离帝国，一齐开战；前朝另立了朝廷的加入那一场
    private static void Rise(Empire empire, Kingdom usurper, Empire loyal, List<List<Kingdom>> foes, string newName)
    {
        // 脱离后改叫都城所在的法理名，几镇会重名：史文写脱离前的镇名
        Dictionary<Kingdom, string> called = foes.SelectMany(bloc => bloc).Where(Alive).Distinct().ToDictionary(lord => lord, lord => lord.GetKingdomName());
        List<Kingdom> risen = foes.Select(bloc => Found(empire, bloc)).Where(lord => lord != null).ToList();
        if (risen.Count == 0 && loyal == null) return;
        Kingdom leader = loyal?.CoreKingdom;
        War war = leader == null ? null
            : leader.getWars().FirstOrDefault(entry => entry?.data != null && !entry.hasEnded() && entry.isInWarWith(leader, usurper));
        if (war == null && risen.Count > 0)
        {
            leader = risen.OrderByDescending(lord => lord.GetNationalPower()).First();
            war = DiplomacyHelpers.wars.newWar(leader, usurper, WarTypeLibrary.normal);
            war?.SetEmpireWarType(EmpireWarType.地方独立);
        }
        if (war != null)
            foreach (Kingdom lord in risen) ZhouEraSystem.JoinSide(war, lord, war.isAttacker(leader));
        if (risen.Count == 0) return;
        List<string> names = risen.Select(lord => called.TryGetValue(lord, out string name) ? name : lord.GetKingdomName()).ToList();
        Say(empire, risen[0].RulerPerson(), risen[0], "hegemon_coalition_history", true, Join(names), newName);
    }

    // 一方势力脱离帝国自成一方：兼镇到了帝国外头没有都督可言，各镇并进主镇。没封过王的仍称军(见 CalcKingdomType)。没走成为空
    private static Kingdom Found(Empire empire, List<Kingdom> bloc)
    {
        List<Kingdom> inside = bloc.Where(member => Alive(member) && member.GetEmpire() == empire && !member.IsEmpire()).ToList();
        Kingdom lord = inside.FirstOrDefault();
        if (lord == null) return null;
        foreach (Kingdom member in inside.Skip(1)) CommandAreaSystem.Merge(member, lord);
        lord.GetOrCreate().hegemon_exile = true;
        empire.leave(lord, true, true);
        if (lord.GetEmpire() == empire)
        {
            lord.GetOrCreate().hegemon_exile = false;
            return null;
        }
        lord.ClearAdministrativeTitle();
        Regime regime = lord.GetRegime();
        regime?.SetAllowDiplomacy(true);
        regime?.SetAllowArmy(true);
        regime?.SetAllowSupportCenterArmy(false);
        EmpireCraftKingdomBehCheckKingdomType.SyncKingdomStatus(lord, afterIndependence: true);
        return lord;
    }

    // 另立的朝廷接着是霸府时局，拥立的那一镇当权
    private static void Enthrone(Empire twin, Kingdom patron)
    {
        twin.data.warlord_era_at = World.world.getCurWorldTime();
        twin.data.hegemon_year_at = World.world.getCurWorldTime();
        SouthernGarrisonSystem.Enfeoff(twin);
        if (IsLord(patron) && patron.GetEmpire() == twin) Seize(twin, patron);
        else LogService.LogWarning($"{Tag} {twin.GetEmpireFullName()} 立起来了，{patron?.name} 没能当权");
    }

    // 还没篡位：不服当权者的强镇在自己地盘另立宗室
    private static bool Rival(Empire empire, Kingdom holder, List<(Kingdom seat, List<Kingdom> bloc, double power)> blocs)
    {
        if (YearsSince(empire.data.hegemon_since) < Rules.rival_grace_years || SecessionGate.Forbids()) return false;
        double power = Power(Bloc(empire, holder));
        foreach (var entry in blocs)
        {
            if (entry.bloc.Contains(holder) || entry.power < power * Rules.rival_ratio || entry.seat.isOpinionTowardsKingdomGood(holder) ||
                UnityEngine.Random.value >= Rules.rival_chance) continue;
            string hegemon = holder.RulerPerson().Name;
            Empire twin = EmpirePartitionSystem.RaiseRoyal(empire, entry.seat, entry.bloc, renameSource: true, out Actor royal);
            if (twin == null) continue;
            Enthrone(twin, entry.seat);
            Say(twin, entry.seat.RulerPerson(), twin.CoreKingdom, "hegemon_rival_history", true, entry.seat.RulerPerson().Name, hegemon, royal.getName(),
                twin.CoreKingdom.capital.GetCityName());
            ImperialLegitimacyChallengeService.DeclareDynasticRivals(twin, empire, war: true);
            UpheavalGuard.Mark(empire, "强镇另立宗室", detail: entry.seat.GetKingdomName());
            return true;
        }
        return false;
    }

    #endregion

    #region 文字

    private static string Text(string key, params object[] args) => string.Format(LM.Get(key), args);

    private static string Join(List<string> names) =>
        string.Join(LM.Get("command_list_separator"), names.Take(NamesShown)) +
        (names.Count > NamesShown ? string.Format(LM.Get("hegemon_names_more"), names.Count) : "");

    // 入史；announce 的再上屏
    private static void Say(Empire empire, PersonView person, Kingdom realm, string key, bool announce, params object[] args)
    {
        string text = Text(key, args);
        EventRecorder.Record(empire, text, person, realm);
        if (announce) TranslateHelper.LogEventMessage(text, realm);
        LogService.LogInfo($"{Tag} {text}");
    }

    // 权臣一栏(见 Empire.GetPowerfulMinisterStatusText)：封号、掌朝几年；不是霸府为空
    public static string MinisterText(Empire empire)
    {
        Kingdom holder = HolderOf(empire);
        return holder == null ? null
            : Text("hegemon_status_minister", LM.Get("hegemon_stage_" + UnityEngine.Mathf.Clamp(empire.data.powerful_minister_stage, 1, 3)),
                YearsSince(empire.data.hegemon_since));
    }

    // 国家窗口、悬停提示：这一国在时局里的处境；不在时局里为空
    public static string StatusText(Kingdom kingdom)
    {
        Empire empire = kingdom?.GetEmpire();
        if (!Alive(kingdom) || !Active(empire)) return null;
        Kingdom holder = HolderOf(empire);
        if (kingdom == empire.CoreKingdom)
            return holder == null ? LM.Get("hegemon_status_court") : Text("hegemon_status_puppet", holder.RulerPerson().Name, holder.GetKingdomName());
        if (!IsLord(kingdom)) return null;
        if (kingdom == holder) return MinisterText(empire);
        Kingdom seat = CommandAreaSystem.MapSeat(kingdom);
        if (seat != kingdom) return Text("hegemon_status_vassal", CommandAreaSystem.MapName(seat));
        string state = LM.Get("hegemon_status_lord");
        int rank = RankOf(kingdom);
        return rank < HegemonRules.StageDuke ? state
            : $"{LM.Get(rank >= HegemonRules.StageKing ? "hegemon_rank_king" : "hegemon_stage_2")} · {state}";
    }

    #endregion
}
