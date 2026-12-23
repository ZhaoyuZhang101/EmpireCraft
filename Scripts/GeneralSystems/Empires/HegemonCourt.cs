using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.AI.KingdomAI;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems.Decisions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 霸府时局(用户 2026-12-16 "唐朝末年或者东汉末年的情况, 能不能变成大家都是军府, 但是中央彻底失去掌控力, 谁掌握天子谁就可以
// 号令诸侯"，定的六条加"篡位会被群攻""有人扶持幼帝""多镇节度使也适配")。只管律令制的华夏王朝，数值在根目录 HegemonRules.json：
//   · 成局：土崩瓦解破局时各省不再各自立国，一律改世袭军府、名义仍奉天子(见 ProvincialCollapseSystem.BeginRising)；
//     世袭军府已占多半、国力压过朝廷、正统又低的，不等瓦解也成局。朝廷只剩京畿，军府不打京畿。
//     正统崩坏、中央够不着各省时同样成局(见 HoldsTogether；用户 2026-12-17 "节度使机制似乎一直没触发"：以前这时各省一年里
//     全部独立，还记下十五年大分裂冷却，土崩瓦解轮不到，唐、明、吴、金都是这么散的)；
//   · 坐大：正统衰微时，离心的道一步步要到自主外交(成节度使)、世袭、不养中央军，边镇走得早(见 Entrench)；
//   · 挟天子：无人挟制时挨着京畿的强镇率兵入京，掌禁军的也会在宫里挟制他；已有人挟制的，够强的别镇起兵争奉天子，打赢了换他；
//     天子也会出奔去投更强的一镇。都要看路走不走得到，天子沿路走，半路可能被截(见 HegemonCourt.Journey.cs)。
//     当权者就是本朝权臣(powerful_minister_*)，他死了由本镇新君接着挟制；
//   · 号令：奉诏讨伐邻镇，弱小亲附的随征、受赏，极弱的归附(编进他兼领的镇，满了就并入本镇)，强镇不奉诏、出兵相救；
//   · 不马上篡位：攒权威，够数封国公，满了加九锡、进爵为王，再压得住别的节度使才受禅(见 HegemonCourt.Authority.cs)。
//     智谋短浅的等不及，也得有别镇合计的几成。篡位时交好又不强的镇改奉新朝，其余推最强的一家拥立前朝宗室、另立朝廷，
//     那一家做那边的当权者。还没篡位时，不服的强镇也可能另立宗室；
//   · 天子住权臣的都城，不割城，朝廷没了城也不亡(见 HegemonCourt.Lodging.cs)，靠诸镇供奉过日子(见 HegemonCourt.Upkeep.cs)；诸镇同朝相救、法理须请封(见 HegemonCourt.Guard.cs)；
//   · 兼镇(见 CommandAreaSystem)：一人领的几镇算一方，国力合计、同进同退、不互攻；时局里强镇可自领邻近弱镇；
//   · 爵命(用户 2026-12-17 "称王要获得天子的授予，没有授予只能是节度使""一般只能赐予国公""加九锡的才是王")：军府不自己称王。
//     有人挟制天子的，封赏都由他代天子下：亲附的镇至多封国公，加了九锡的(只有当权者自己)才进爵为王。爵随镇传；
//     受了封就改军为国，不再是节度使(用户 2026-12-18 "都封国公了为什么还是节度使")；
//   · 地图(同日"节度使也不再帝国图层，只不过是一个色系，像战国那样成诸侯")：帝国图层上诸镇各画各的，与朝廷同一色系，
//     整个势力外圈描金(见 EmpireMembershipService.MapEmpire、SphereOf)；
//   · 够不着的远方强镇，下诏让它的邻镇去打；节度使换了人，朝廷借授节令他割地(见 HegemonCourt.Decree.cs)；
//   · 收场：受禅；诸镇平尽；或天子诛了权臣、逐镇收回。
// 状态存 EmpireData.warlord_era_at、hegemon_*。军府互攻、配色、不奉诏复用南明诸镇那一套(见 SouthernGarrisonSystem)。
public static partial class HegemonCourt
{
    private const string Tag = "[EmpireCraft][霸府]";
    // 节度使、都护的官职类别(见 LvLing/SystemConfig.json)
    private const int GarrisonOffice = 6;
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
        // 立了自己朝堂的国公照旧是诸镇之一(见 Serving)
        ServedBy(kingdom) != null || Alive(kingdom) && kingdom.GetEmpire() is Empire empire && Active(empire) && kingdom != empire.CoreKingdom &&
        EmpireCraftKingdomBehCheckKingdomType.IsHereditaryGarrison(kingdom, kingdom.GetRegime());

    // 挟制天子的那一镇；没有为空
    public static Kingdom HolderOf(Empire empire)
    {
        if (!Active(empire) || empire.data.hegemon_kingdom_id < 0) return null;
        Kingdom holder = World.world?.kingdoms?.get(empire.data.hegemon_kingdom_id);
        return IsLord(holder) && CourtOf(holder) == empire && holder.HasRulerPerson() ? holder : null;
    }

    public static bool Held(Empire empire) => HolderOf(empire) != null;

    // 记着有人挟制天子；那一镇君位一时空着也算
    public static bool Seized(Empire empire) => Active(empire) && empire.data.hegemon_kingdom_id >= 0;

    // 同奉一位天子的这一圈(地图描金)：朝廷、诸镇都算；不在时局里为空
    public static Empire SphereOf(Kingdom kingdom) =>
        kingdom != null && kingdom.IsInEmpire() && CourtOf(kingdom) is Empire empire && (Active(empire) || RighteousEmperor.Active(empire)) ? empire : null;

    // 铭牌国名上方的小字：诸镇奉哪个朝廷的正朔，只写国号，朝廷带方位的一并写上(用户 2026-12-18
    // "把唐这个字放在铭牌上方, 就单字一个唐, 有方位就加方位")
    public static string PlateTag(Kingdom kingdom)
    {
        // 奉义帝的各国同样标出所奉的国号(见 RighteousEmperor)
        if (!IsLord(kingdom) && !RighteousEmperor.IsLord(kingdom)) return null;
        Empire empire = CourtOf(kingdom);
        return OverallHelperFunc.JoinNameParts(OverallHelperFunc.LocalizeDirectPrefix(empire.data), empire.GetEmpireName());
    }

    // 天子(或代天子的当权者)给的爵：HegemonRules.StageDuke 国公、StageKing 王；没有为 0
    public static int RankOf(Kingdom kingdom) => IsLord(kingdom) ? kingdom.GetOrCreate().hegemon_rank : 0;

    public static bool IsHolder(Kingdom kingdom) => Alive(kingdom) && HolderOf(CourtOf(kingdom)) == kingdom;

    private static List<Kingdom> Lords(Empire empire) => Realm(empire).Where(IsLord).ToList();

    // 一方势力：一镇连同它兼领的各镇、同一位君主名下的各镇。主镇在前
    private static List<Kingdom> Bloc(Empire empire, Kingdom kingdom)
    {
        Kingdom seat = CommandAreaSystem.MapSeat(kingdom);
        // 主镇已不是军府(收回改了州郡)的，各算各的
        if (!IsLord(seat)) seat = kingdom;
        var bloc = new List<Kingdom> { seat };
        foreach (Kingdom other in Realm(empire))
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

    private static double Power(IEnumerable<Kingdom> bloc) => bloc.Where(Alive).Sum(PowerOf);

    private static int YearsSince(double at) =>
        at < 0d || World.world.getCurWorldTime() < at ? 0 : Date.getYearsSince(at);

    private static bool Borders(List<Kingdom> bloc, Kingdom other) => bloc.Any(member => member.IsNeighbourWith(other));

    // 抽不出身：自己是一仗的主将，或正与同朝的人打。随朝廷、随别镇出征助阵的不算——
    // 朝廷与外国的一场旧仗拖着不完，诸镇都在里头，按"有仗就算忙"谁都不争天子、不奉诏、不救邻镇
    private static bool Busy(IEnumerable<Kingdom> bloc) => bloc.Any(member => member.getWars().Any(war => Committed(war, member)));

    private static bool Committed(War war, Kingdom member)
    {
        if (war?.data == null || war.hasEnded()) return false;
        if (war.main_attacker == member || war.main_defender == member) return true;
        Empire empire = CourtOf(member);
        foreach (Kingdom foe in war.isAttacker(member) ? war.getDefenders() : war.getAttackers())
            if (foe?.data != null && empire != null && CourtOf(foe) == empire) return true;
        return false;
    }

    // 占天下几成；alone：同一天下里再没有别国。没有帝国法理的天下只看有没有同文化圈的别国
    private static float Share(Empire empire, out bool alone)
    {
        Kingdom core = empire.CoreKingdom;
        EmpireCore lead = TianxiaSystem.LeadOf(SeatOf(empire));
        List<City> cities = lead == null ? new List<City>() : TianxiaSystem.Cities(lead);
        if (cities.Count == 0)
        {
            alone = !World.world.kingdoms.Any(kingdom => Alive(kingdom) && !kingdom.wild && kingdom.cities?.Count > 0 &&
                                                        CourtOf(kingdom) != empire && UnificationSystem.SameSphere(kingdom, core));
            return alone ? 1f : 0f;
        }
        int held = cities.Count(city => city?.kingdom != null && CourtOf(city.kingdom) == empire);
        alone = cities.All(city => city?.kingdom == null || city.kingdom.wild || city.kingdom.isNeutral() || CourtOf(city.kingdom) == empire);
        return held / (float)cities.Count;
    }

    #endregion

    #region 成局

    private static bool Fits(Empire empire) => FitsRealm(empire) && empire.HasEmperorPerson();

    // 为什么不成时局(日志用)
    private static string Unfit(Empire empire)
    {
        Kingdom core = empire?.CoreKingdom;
        return !Alive(core) ? "没有朝廷" : !empire.HasEmperorPerson() ? "没有皇帝" : core.capital == null && !(core.cities?.Count > 0) ? "朝廷没城，也没有能寄居的镇"
            : core.GetRegime()?.type != RegimeType.LvLing ? "政体改了" : "文化或制度改了";
    }

    private static bool FitsRealm(Empire empire)
    {
        Kingdom core = empire?.CoreKingdom;
        return empire?.data != null && !empire.isRekt() && !empire.IsArchived() && Alive(core) && (core.capital != null || core.cities?.Count > 0 || Lodged(empire)) &&
               core.GetRegime()?.type == RegimeType.LvLing &&
               InstitutionSystem.GetCultureLine(CultureService.GetRealmCulture(core)) == "Huaxia" &&
               !RepublicSystem.IsRepublic(empire) && !ParliamentSystem.HasParliament(empire) &&
               !ConstitutionSystem.HasConstitution(empire) && !StateModernization.IsModernPower(core);
    }

    // 这朝会不会走到藩镇割据(称帝门槛用，见 EmpireFormationService.StandingCourt)
    public static bool CanSplit(Empire empire) => Rules.enabled && FitsRealm(empire) && !DynastyOrigin.Foreign(empire);

    // 天子只剩名号的两种朝廷：霸府时局、义帝(见 RighteousEmperor)。分治、破产、迁都、加授统帅都不问它们
    public static bool Figurehead(Empire empire) => Active(empire) || RighteousEmperor.Active(empire);

    // 藩镇割据只出在天下共主的王朝(用户 2026-12-20 "另外藩镇割据只有天下共主才能触发")：朝廷眼下受着天下的天命。
    // 割据的天下一方、偏安的小朝廷崩了照旧各自立国。只管成局，已成的局不因天命后来失了就散
    // 异族入主的王朝没有这个底子，同化了也一样，垮了直接解体(见 DynastyOrigin、ForeignCollapse)
    private static bool Reigns(Empire empire) => TianxiaSystem.MandateOf(empire?.CoreKingdom) != null && !DynastyOrigin.Foreign(empire);

    // 能改军府的成员(同 SouthernGarrisonSystem.Enfeoff)
    private static List<Kingdom> Candidates(Empire empire) => empire.kingdoms_list.Where(member =>
        Alive(member) && member != empire.CoreKingdom && member.cities?.Count > 0 && !member.IsFactionRebelling() && !member.IsLocalRebelling() &&
        member.GetOrCreate().jimi_mode == 0 && member.GetKingdomType() != KingdomType.LvLing_zhili &&
        member.GetRegime()?.type == RegimeType.LvLing).ToList();

    // 土崩瓦解破局时问：成霸府时局，不各自立国
    public static bool TryBegin(Empire empire, string why)
    {
        if (!Rules.enabled || Active(empire) || !Fits(empire) || !Reigns(empire) || Candidates(empire).Count < Rules.min_lords) return false;
        Begin(empire, why);
        return true;
    }

    // 正统崩坏、中央够不着各省时问(见 ExclaveMaintenanceSystem)：各省不各自立国，就地成局。
    // 皇位一时空着、争位之战正打着的先维持原样，明年再看
    public static bool HoldsTogether(Empire empire)
    {
        if (Active(empire)) return true;
        if (!Rules.enabled || !FitsRealm(empire) || !Reigns(empire) || Candidates(empire).Count < Rules.min_lords) return false;
        if (!empire.HasEmperorPerson() || SchismSystem.StageOf(empire) == SchismSystem.Contest) return true;
        if (!TryBegin(empire, "正统崩坏")) return false;
        SchismSystem.Absorb(empire);
        UpheavalGuard.Mark(empire, "霸府时局");
        return true;
    }

    // 成员向朝廷要权的那几步(见 EmpireCraftPlotsAddition 的自主外交、世袭、自养军)算不算离心：律令制看去掉名分的向背——
    // 同帝国、受封两项名分 +200 压着，看整个好感永远是好的；其余政体照旧看整个好感
    public static bool Estranged(Kingdom member, Empire empire)
    {
        Kingdom core = empire?.CoreKingdom;
        if (!Alive(member) || core == null) return false;
        return core.GetRegime()?.type == RegimeType.LvLing
            ? Rules.Estranged(RebellionSystem.SecessionAllegiance(member, empire), member.IsBorder())
            : !member.isOpinionTowardsKingdomGood(core);
    }

    // 迈一步后歇几年：律令制的藩镇快些
    public static int StepYears(Empire empire) => empire?.CoreKingdom?.GetRegime()?.type == RegimeType.LvLing ? Rules.step_years : 10;

    // 坐大的几步，前一步成了才问后一步(条件在各谋划自己的定义里)
    private static readonly string[] Steps =
        { "kingdom_allow_army", "kingdom_allow_diplomacy", "kingdom_allow_succession", "kingdom_allow_self_army" };

    // 藩镇坐大：正统衰微时离心的道各自谋划下一步。以前只靠决议天平自己挑，这几项不急，打仗时更排不上，从没人发起
    private static void Entrench(Empire empire)
    {
        if (!Rules.enabled || empire.Legitimacy > Rules.entrench_legitimacy || !Fits(empire) || !Reigns(empire) || SouthernGarrisonSystem.Active(empire) ||
            UnificationSystem.InGrace(empire.CoreKingdom) || !RebellionSystem.CanAttempt(empire.CoreKingdom)) return;
        int started = 0;
        foreach (Kingdom member in Candidates(empire).Where(member => member.GetKingdomType() != KingdomType.LvLing_jimizhou)
                     .OrderByDescending(member => member.IsBorder()).ThenByDescending(member => member.GetNationalPower()).ToList())
        {
            if (started >= Rules.entrench_per_year) return;
            PersonView ruler = member.RulerPerson();
            if (!ruler.Alive || !ruler.Adult || member.IsCountingSelfPlot() || !Estranged(member, empire) ||
                UnityEngine.Random.value >= Rules.entrench_chance) continue;
            foreach (string step in Steps)
            {
                if (DecisionSystem.Start(ruler, step, forced: false, check: true) == null) continue;
                started++;
                LogService.LogInfo($"{Tag} {empire.GetEmpireName()}(正统{empire.Legitimacy}) 藩镇坐大：{member.GetKingdomName()} 谋 {step}");
                break;
            }
        }
    }

    private static void Begin(Empire empire, string why)
    {
        empire.data.warlord_era_at = World.world.getCurWorldTime();
        empire.data.hegemon_kingdom_id = empire.data.hegemon_host_id = empire.data.hegemon_fled_id = empire.data.hegemon_seat_city = -1L;
        empire.data.hegemon_throne = HegemonRules.Clamp(empire.Legitimacy * Rules.throne_start);
        foreach (Kingdom member in empire.kingdoms_list)
            // 早先就受封为国、有自己王国法理的(藩王)照旧是国；别的军府都还没受封
            if (Alive(member))
                member.GetOrCreate().hegemon_rank = member != empire.CoreKingdom && member.GetKingdomType() == KingdomType.LvLing_kingdom && member.HasMainTitle()
                    ? HegemonRules.StageKing : 0;
        SouthernGarrisonSystem.Enfeoff(empire);
        Entrust(empire);
        Provision(empire, null);
        World.world.zone_calculator?.dirtyAndClear();
        Say(empire, empire.EmperorPerson, empire.CoreKingdom, "hegemon_begin_history", true, empire.GetEmpireFullName());
        LogService.LogInfo($"{Tag} {empire.GetEmpireFullName()} 成局({why})：军府 {Lords(empire).Count} 家");
    }

    // 世袭军府自己坐大，朝廷已压不住
    private static void Drift(Empire empire)
    {
        if (!Rules.enabled || !Fits(empire) || !Reigns(empire) || SouthernGarrisonSystem.Active(empire) || SchismSystem.Active(empire) ||
            ProvincialCollapseSystem.Active(empire) || UnificationSystem.InGrace(empire.CoreKingdom)) return;
        List<Kingdom> lords = empire.kingdoms_list.Where(kingdom => kingdom != empire.CoreKingdom && Alive(kingdom) &&
            EmpireCraftKingdomBehCheckKingdomType.IsHereditaryGarrison(kingdom, kingdom.GetRegime())).ToList();
        if (lords.Count < Rules.min_lords) return;
        // 羁縻的不算在内：朝廷本就管不着它们
        int members = Candidates(empire).Count(kingdom => kingdom.GetKingdomType() != KingdomType.LvLing_jimizhou);
        if (Rules.Drifts(lords.Count, members, Power(lords), empire.CoreKingdom.GetNationalPower(), empire.Legitimacy))
            Begin(empire, $"藩镇坐大 {lords.Count}/{members}");
    }

    private static void End(Empire empire, string key, string why = null)
    {
        if (empire?.data == null) return;
        RecallAll(empire);
        if (empire.data.hegemon_kingdom_id >= 0) Release(empire);
        empire.data.hegemon_host_id = -1L;
        // 天子还在外头的，走回自己的都城(时局散了照样走完，见 EmperorTourSystem.Journey)
        if (Usable(empire.CoreKingdom?.capital)) Escort(empire);
        empire.data.warlord_era_at = -1d;
        empire.data.hegemon_seat_city = empire.data.hegemon_fled_id = -1L;
        empire.data.hegemon_war_id = empire.data.hegemon_edict_war_id = empire.data.hegemon_call_war_id = empire.data.hegemon_call_foe_id = -1L;
        empire.data.hegemon_throne = -1f;
        World.world.zone_calculator?.dirtyAndClear();
        if (key != null) Say(empire, empire.EmperorPerson, empire.CoreKingdom, key, true, empire.GetEmpireFullName());
        LogService.LogInfo($"{Tag} {empire.GetEmpireFullName()} 收场({key ?? why ?? "不再适用"})");
    }

    #endregion

    #region 每月、每年

    public static void ResetWorldState()
    {
        Months.Clear();
        Asked.Clear();
        Met.Clear();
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
            Asked.Clear();
            Met.Clear();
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
                if (due)
                {
                    Entrench(empire);
                    Drift(empire);
                }
                return;
            }
            // 皇位正空着：等新君即位再说
            if (!empire.HasEmperorPerson()) return;
            if (!Rules.enabled || !Fits(empire))
            {
                End(empire, null, Unfit(empire));
                return;
            }
            Fill(empire);
            if (data.hegemon_kingdom_id >= 0) Sync(empire);
            // 投奔的那一镇半路没了：另找，或者回京
            if (data.hegemon_host_id >= 0 && HostOf(empire) == null) data.hegemon_host_id = -1L;
            Captured(empire, HolderOf(empire));
            // 朝廷没了城、挟制天子的又没了：去投别的一镇；一镇都没有就散了
            if (!Shelter(empire))
            {
                End(empire, null, "朝廷没城，也没有能寄居的镇");
                return;
            }
            Escort(empire);
            if (due) Year(empire);
            if (Active(empire)) Guard(empire, Blocs(empire));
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
        // 旧档里封过国公还称军、封了王还叫节度使的，补上
        foreach (Kingdom lord in Lords(empire))
            if (RankOf(lord) >= HegemonRules.StageDuke && (lord.GetKingdomType() != KingdomType.LvLing_kingdom || lord.GetOffice()?.officeType == GarrisonOffice))
                Bestow(empire, lord, RankOf(lord));
        Entrust(empire);
        SouthernGarrisonSystem.Recolor(empire);
        Wax(empire, holder, blocs);
        Adopt(empire, blocs);
        blocs = Blocs(empire);
        // 天子还在路上：朝廷的事都等他到了再说，只有诸镇各打各的
        bool road = EmperorTourSystem.OnRoad(empire);
        // 换了节度使的请朝廷授节
        if (!road && Invest(empire, holder, blocs)) blocs = Blocs(empire);
        if (road) LogService.LogInfo($"{Tag} {empire.EmperorPerson.Name} 还在路上，约 {EmperorTourSystem.MonthsLeft(empire)} 月到");
        else if (holder == null)
        {
            if (!Enter(empire, blocs) && !Proclaim(empire, null, blocs))
            {
                if (!Palace(empire) && !Decree(empire, null, blocs)) Reclaim(empire, blocs);
                Ennoble(empire, null, blocs);
            }
        }
        else if (!Throne(empire, holder, blocs) && !Proclaim(empire, holder, blocs) && !Plot(empire, holder) && !Flee(empire, holder, blocs) &&
                 !Rival(empire, holder, blocs) && !Gambit(empire, holder, blocs))
        {
            Contest(empire, holder, blocs);
            Advance(empire, holder, blocs);
            Restore(empire, holder);
            if (!Crusade(empire, holder, blocs) && !Edict(empire, holder, blocs)) Decree(empire, holder, blocs);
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
            if (IsLord(gone) && CourtOf(gone) == empire && Date.getMonthsSince(data.hegemon_seen_at) < 12) return;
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
        {
            // 威望是先人挣下的，新君只承几成
            data.hegemon_authority = Rules.Inherited(data.hegemon_authority);
            Say(empire, ruler, holder, "hegemon_inherit_history", false, ruler.Name, data.hegemon_name, emperor.Name);
        }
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

    private static void Seize(Empire empire, Kingdom holder, float authority)
    {
        EmpireData data = empire.data;
        empire.ResetPowerfulMinister();
        data.hegemon_kingdom_id = holder.id;
        data.hegemon_since = data.hegemon_seen_at = World.world.getCurWorldTime();
        data.hegemon_ruler_id = -1L;
        data.hegemon_war_id = -1L;
        data.hegemon_authority = authority;
        data.hegemon_king_at = -1d;
        data.hegemon_restored = false;
        data.hegemon_refused_at = -1d;
        data.hegemon_host_id = data.hegemon_fled_id = -1L;
        Sync(empire);
        // 天子起驾，沿路去他的都城
        Escort(empire);
        EmpireCraftKingdomBehCheckKingdomType.SyncKingdomStatus(holder);
        // 天子住进来就由他供养
        Provision(empire, holder);
    }

    private static void Release(Empire empire)
    {
        empire.data.hegemon_kingdom_id = empire.data.hegemon_ruler_id = empire.data.hegemon_war_id = -1L;
        empire.data.hegemon_host_id = empire.data.hegemon_fled_id = -1L;
        empire.data.hegemon_since = empire.data.hegemon_king_at = -1d;
        empire.data.hegemon_authority = -1f;
        empire.data.hegemon_restored = false;
        empire.ResetPowerfulMinister();
    }

    // 入京：挨着京畿、压得住朝廷，又有路把天子接回自己都城的；近而强的在先
    private static bool Enter(Empire empire, List<(Kingdom seat, List<Kingdom> bloc, double power)> blocs)
    {
        // 御驾亲征、出巡在外的，入京也扑个空
        if (EmperorTourSystem.Away(empire) != null) return false;
        double court = empire.CoreKingdom.GetNationalPower(), most = 0d;
        int years = YearsSince(empire.data.warlord_era_at);
        Kingdom seat = null;
        foreach (var entry in blocs)
        {
            if (!Rules.MayEnter(entry.power, court, years) || !entry.seat.RulerPerson().Adult || !Borders(entry.bloc, empire.CoreKingdom)) continue;
            float months = MonthsTo(empire, entry.seat, entry.bloc);
            double reach = months > Rules.enter_months ? 0d : Rules.Reach(entry.power, months);
            if (reach <= most) continue;
            most = reach;
            seat = entry.seat;
        }
        if (seat == null || UnityEngine.Random.value >= Rules.enter_chance) return false;
        PersonView ruler = seat.RulerPerson();
        Seize(empire, seat, Rules.authority_enter);
        Say(empire, ruler, seat, "hegemon_enter_history", true, ruler.Name, seat.GetKingdomName(), empire.EmperorPerson.Name, seat.capital.GetCityName());
        ruler.Note(Text("hegemon_enter_history", ruler.Name, seat.GetKingdomName(), empire.EmperorPerson.Name, seat.capital.GetCityName()), major: true);
        return true;
    }

    // 掌禁军的在宫里挟制天子：没有军府挟制、朝中也没人把持时。天子不离京，他就做朝中的权臣，往后照朝中权臣那一套
    // (见 Empire.UpdatePowerfulMinister：天子有为、朝臣不附的会一点点失势)
    private static bool Palace(Empire empire)
    {
        EmpireData data = empire.data;
        Kingdom core = empire.CoreKingdom;
        if (data.is_been_controlled || EmperorTourSystem.Away(empire) != null || !(core.cities?.Count > 0) || CourtCity(empire)?.kingdom != core) return false;
        CorpsData guard = PalaceArmySystem.Palace(core).OrderByDescending(corps => corps.strength).FirstOrDefault();
        PersonView general = guard == null ? default : CorpsSystem.GeneralView(guard), emperor = empire.EmperorPerson;
        if (!general.Alive || !general.Adult || KingdomRulers.IsRuler(general) || UnityEngine.Random.value >=
            Rules.PalaceChance(guard.loyalty, !emperor.Adult || Grade(emperor) < 0, YearsSince(guard.commander_since))) return false;
        double now = World.world.getCurWorldTime();
        empire.ResetPowerfulMinister();
        data.powerful_minister_id = general.Id;
        data.powerful_minister_identity_id = general.Identity?.id ?? -1L;
        data.powerful_minister_progress = 100;
        data.powerful_minister_is_regent = RulerQualitySystem.IsMinor(emperor);
        data.powerful_minister_emperor_id = emperor.Id;
        data.powerful_minister_stage = HegemonRules.StageDominant;
        data.powerful_minister_stage_timestamp = data.last_powerful_minister_timestamp = now;
        data.is_been_controlled = true;
        AddThrone(empire, -Rules.decree_gain);
        Say(empire, general, core, "hegemon_palace_history", true, general.Name, emperor.Name);
        general.Note(Text("hegemon_palace_history", general.Name, emperor.Name), major: true);
        return true;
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
            foreach (Empire empire in ModClass.EMPIRE_MANAGER.ToList())
            {
                if (!Active(empire)) continue;
                if (empire.data.hegemon_war_id != id)
                {
                    if (CourtOf(war.main_attacker) == empire || CourtOf(war.main_defender) == empire ||
                        empire.data.hegemon_call_war_id == id || empire.data.hegemon_edict_war_id == id) Settle(empire, war, winner);
                    continue;
                }
                empire.data.hegemon_war_id = -1L;
                Kingdom victor = war.main_attacker;
                // 争天子的败了，当权的更稳
                if (winner == WarWinner.Defenders) AddAuthority(empire, Rules.authority_edict);
                if (winner != WarWinner.Attackers || !Active(empire) || !IsLord(victor) || CourtOf(victor) != empire || !victor.HasRulerPerson() ||
                    !empire.HasEmperorPerson()) return;
                string former = empire.data.hegemon_name;
                PersonView ruler = victor.RulerPerson();
                // 打赢了，天子却还在别处、中间隔着别家：迎不回来，天子照旧在原处，当权的只折了威风
                if (!WonOver(empire, victor, war.main_defender))
                {
                    if (Held(empire)) AddAuthority(empire, -Rules.authority_loss);
                    Say(empire, ruler, victor, "hegemon_contest_far_history", false, ruler.Name, former, empire.EmperorPerson.Name);
                    return;
                }
                Seize(empire, victor, Rules.authority_contest);
                Say(empire, ruler, victor, "hegemon_contest_won_history", true, ruler.Name, former, empire.EmperorPerson.Name);
                return;
            }
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"{Tag} 战后易手出错：{exception.Message}");
        }
    }

    // 天子出奔：当权者势衰，另有走得到的一方强得多，天子去投他。上路以后没人挟制，走到了才归他(见 Arrived)
    private static bool Flee(Empire empire, Kingdom holder, List<(Kingdom seat, List<Kingdom> bloc, double power)> blocs)
    {
        double power = Power(Bloc(empire, holder));
        var choices = blocs.Where(entry => !entry.bloc.Contains(holder) && Rules.MayFlee(entry.power, power) && entry.seat.RulerPerson().Adult).ToList();
        if (choices.Count == 0 || UnityEngine.Random.value >= Rules.flee_chance || Refuge(empire, choices) is not Kingdom host) return false;
        string former = empire.data.hegemon_name;
        PersonView ruler = host.RulerPerson();
        long fled = holder.id;
        Release(empire);
        Fly(empire, host, fled);
        Say(empire, ruler, host, "hegemon_flee_history", true, empire.EmperorPerson.Name, former, ruler.Name, host.GetKingdomName());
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
            AddThrone(empire, Rules.throne_gain * 2f);
            Say(empire, emperor, empire.CoreKingdom, "hegemon_slain_history", true, emperor.Name, name);
            // 天子回自己的都城；没有城的下个月另找一镇(见 Shelter)
            if (Usable(empire.CoreKingdom.capital)) Escort(empire);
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
            // 收回受过封的，法理一并交还
            if (lord.GetOrCreate().hegemon_rank >= HegemonRules.StageDuke) Yield(empire, lord);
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

    // 奉诏讨伐、招抚邻镇。开了仗、抽不出身的返回 true
    private static bool Edict(Empire empire, Kingdom holder, List<(Kingdom seat, List<Kingdom> bloc, double power)> blocs)
    {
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
            AddAuthority(empire, Rules.authority_submit);
            Say(empire, lord, ours[0], "hegemon_submit_history", false, name, holder.RulerPerson().Name);
            break;
        }
        if (Busy(ours)) return true;
        if (UnityEngine.Random.value >= Rules.edict_chance) return false;
        // 先讨够得着、打得过的最强一方：留着它迟早要来争
        others = Blocs(empire).Where(entry => !entry.bloc.Contains(holder)).ToList();
        var target = others.FirstOrDefault(entry => power >= entry.power * Rules.edict_ratio && !Busy(entry.bloc) &&
                                                    ours.Any(member => Borders(entry.bloc, member)));
        if (target.seat == null)
        {
            if (others.Count == 0) Beyond(empire, holder, ours, power);
            return false;
        }
        Kingdom front = ours.First(member => Borders(target.bloc, member));
        War war = Attack(empire, front == ours[0] || Borders(target.bloc, ours[0]) ? ours[0] : front, target.seat, ours, target.bloc);
        if (war == null) return false;
        empire.data.hegemon_edict_war_id = war.data.id;
        Say(empire, holder.RulerPerson(), holder, "hegemon_edict_history", true, holder.RulerPerson().Name, target.seat.GetKingdomName());
        var rewarded = new List<string>();
        foreach (var entry in others)
        {
            if (entry.seat == target.seat || Busy(entry.bloc)) continue;
            bool near = target.bloc.Any(member => Borders(entry.bloc, member));
            if (Rules.Follows(entry.power, power))
            {
                // 亲附的随征：挨着对方、对当权者有好感
                if (!near || !Friendly(entry.seat, holder)) continue;
                foreach (Kingdom member in entry.bloc) ZhouEraSystem.JoinSide(war, member, true);
                entry.seat.RulerPerson().AddRenown(Rules.reward_renown);
                rewarded.Add(entry.seat.GetKingdomName());
            }
            else if (near && Rules.Defies(entry.power, power) && UnityEngine.Random.value < Rules.defy_chance)
            {
                foreach (Kingdom member in entry.bloc) ZhouEraSystem.JoinSide(war, member, false);
                AddAuthority(empire, -Rules.authority_defied);
                Say(empire, entry.seat.RulerPerson(), entry.seat, "hegemon_defy_history", false, entry.seat.GetKingdomName(), target.seat.GetKingdomName());
            }
        }
        if (rewarded.Count > 0) Say(empire, holder.RulerPerson(), holder, "hegemon_reward_history", false, Join(rewarded));
        return true;
    }

    // 境内诸镇已平：奉诏讨伐天下里还自立的别国
    private static void Beyond(Empire empire, Kingdom holder, List<Kingdom> ours, double power)
    {
        Kingdom target = World.world.kingdoms.Where(kingdom => Alive(kingdom) && !kingdom.wild && kingdom.capital != null &&
                CourtOf(kingdom) != empire && UnificationSystem.SameRealm(kingdom, holder) && Borders(ours, kingdom) &&
                !ours.Any(member => member.isInWarWith(kingdom)))
            .OrderBy(kingdom => kingdom.GetNationalPower()).FirstOrDefault();
        if (target == null || power < WarSituation.Power(FrontSystem.Realm(target) ?? target) * Rules.edict_ratio) return;
        Kingdom front = ours.First(member => member.IsNeighbourWith(target));
        War war = World.world.diplomacy.startWar(front, target, WarTypeLibrary.normal);
        if (war?.data == null) return;
        WarGoalSystem.Preset(war, WarGoal.夺城, target.capital);
        foreach (Kingdom member in ours) ZhouEraSystem.JoinSide(war, member, true);
        empire.data.hegemon_edict_war_id = war.data.id;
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
        WarGoalSystem.Preset(war, WarGoal.夺城, target.capital);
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

    // 权威够了封国公，满了加九锡、进爵为王
    private static void Advance(Empire empire, Kingdom holder, List<(Kingdom seat, List<Kingdom> bloc, double power)> blocs)
    {
        EmpireData data = empire.data;
        int rivals = blocs.Count(entry => !entry.bloc.Contains(holder));
        bool alone = false;
        float share = rivals > 0 ? 0f : Share(empire, out alone);
        int next = Rules.Stage(data.powerful_minister_stage, data.hegemon_authority, Rules.Unified(rivals, share, alone));
        if (next <= data.powerful_minister_stage) return;
        // 封国公要有封土：他的地盘里一块可赐的王国法理都没有，先等着
        KingdomTitle fief = holder.GetMainTitle() ?? FiefOf(empire, holder, wide: true);
        if (fief == null) return;
        data.powerful_minister_stage = next;
        data.powerful_minister_stage_timestamp = World.world.getCurWorldTime();
        if (next >= HegemonRules.StageKing) data.hegemon_king_at = World.world.getCurWorldTime();
        AddThrone(empire, -Rules.throne_drop);
        PersonView ruler = holder.RulerPerson();
        Bestow(empire, holder, next);
        string key = next >= HegemonRules.StageKing ? "hegemon_king_history" : "hegemon_duke_history";
        Say(empire, ruler, holder, key, true, ruler.Name, FiefName(fief));
        ruler.Note(Text(key, ruler.Name, FiefName(fief)), major: true);
        if (next < HegemonRules.StageKing) return;
        // 加九锡，据有首府的几块一并加封
        List<KingdomTitle> more = MoreFiefs(empire, holder);
        foreach (KingdomTitle title in more) Endow(holder, title);
        if (more.Count > 0)
            Say(empire, ruler, holder, "hegemon_endow_for_history", false, ruler.Name, holder.GetKingdomName(), ruler.Name, Join(more.Select(FiefName).ToList()));
    }

    // 请封：亲附当权者(没人挟制时是亲附朝廷)的一镇遣使来请，封国公，强的在前
    private static void Ennoble(Empire empire, Kingdom holder, List<(Kingdom seat, List<Kingdom> bloc, double power)> blocs)
    {
        if (UnityEngine.Random.value >= Rules.ennoble_chance) return;
        Kingdom giver = holder ?? empire.CoreKingdom;
        foreach (Kingdom lord in blocs.Where(entry => Alive(entry.seat) && !entry.bloc.Contains(holder) && IsLord(entry.seat) && entry.seat.HasRulerPerson() &&
                     !entry.seat.isInWarWith(giver) && Friendly(entry.seat, giver)).Select(entry => entry.seat))
        {
            PersonView ruler = lord.RulerPerson();
            // 没受封的赐他代管的那块、封国公；受过封的加封他据有首府的另一块。没有可赐的轮下一镇
            bool first = RankOf(lord) < HegemonRules.StageDuke;
            KingdomTitle fief = first ? FiefOf(empire, lord, wide: false) : MoreFiefs(empire, lord).FirstOrDefault();
            if (fief == null) continue;
            // 史文写受封前的镇名
            string key = first ? "hegemon_ennoble" : "hegemon_endow", text = holder == null
                ? Text(key + "_history", empire.EmperorPerson.Name, lord.GetKingdomName(), ruler.Name, FiefName(fief))
                : Text(key + "_for_history", holder.RulerPerson().Name, lord.GetKingdomName(), ruler.Name, FiefName(fief));
            if (first) Bestow(empire, lord, HegemonRules.StageDuke);
            else Endow(lord, fief);
            // 来请封就是认他的号令
            if (holder != null) AddAuthority(empire, Rules.authority_submit);
            else AddThrone(empire, Rules.throne_gain * 0.5f);
            EventRecorder.Record(empire, text, ruler, lord);
            ruler.Note(text);
            LogService.LogInfo($"{Tag} {text}");
            return;
        }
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
        EmpireData data = empire.data;
        int rivals = blocs.Count(entry => !entry.bloc.Contains(holder));
        bool alone = false;
        float share = rivals > 0 ? 0f : Share(empire, out alone);
        double power = Power(Bloc(empire, holder));
        HegemonRules.Throne wish = Rules.WantsThrone(Rules.Unified(rivals, share, alone), data.powerful_minister_stage, data.hegemon_authority,
            YearsSince(data.hegemon_king_at), power, blocs.Where(entry => Resists(entry, holder, power)).Sum(entry => entry.power),
            ruler.Stat("intelligence"), YearsSince(data.hegemon_since), out float chance);
        if (wish == HegemonRules.Throne.Wait) return false;
        bool rash = wish == HegemonRules.Throne.Rash;
        // 越强越等不及(用户 2026-12-20 "越强篡位或者独立的概率越大")
        if (UnityEngine.Random.value >= chance) return false;
        return Usurp(empire, holder, blocs.Where(entry => Resists(entry, holder, power)).ToList(), rash);
    }

    // 他称了帝，这一镇会不会起兵：不服他的、自恃兵强的会；亲附又弱的改奉新朝。没加九锡就称帝，名分不正，反对的更多
    private static bool Resists((Kingdom seat, List<Kingdom> bloc, double power) entry, Kingdom holder, double power) =>
        !entry.bloc.Contains(holder) && (entry.power >= power * Rules.defy_ratio ||
                                         Regard(entry.seat, holder) < (RankOf(holder) >= HegemonRules.StageKing ? 0f : Rules.regard_name));

    private static bool Usurp(Empire empire, Kingdom holder, List<(Kingdom seat, List<Kingdom> bloc, double power)> foes, bool rash)
    {
        Kingdom court = empire.CoreKingdom;
        if (!holder.hasCapital() || !holder.HasRulerPerson() || CourtOf(holder) != empire) return false;
        // 不许自立(见 SecessionGate)：别镇起不了兵，就不提前称帝
        if (foes.Count > 0 && SecessionGate.Forbids("篡位群攻", empire.GetEmpireFullName())) return false;
        // 各国公先撤朝堂并回来，下面照诸镇受禅、群起的老路走(见 Serving)
        RecallAll(empire);
        if (holder.GetEmpire() != empire) return false;
        PersonView ruler = holder.RulerPerson();
        string oldName = empire.GetEmpireFullName(), rulerName = ruler.Name;
        List<Kingdom> ours = Bloc(empire, holder);
        double power = Power(ours);
        // 余下的各镇到这一刻各自掂量：远在一方的、据有一方的更不肯奉新朝(见 HegemonRules.RefuseChance)
        var regions = new HashSet<Kingdom>();
        foreach (var entry in Blocs(empire))
        {
            if (entry.bloc.Contains(holder)) continue;
            (float held, float within) = KinHold(entry.bloc);
            bool region = Rules.Region(held, within);
            if (region) regions.Add(entry.seat);
            if (foes.Any(foe => foe.seat == entry.seat)) continue;
            bool far = !entry.bloc.Any(member => Borders(ours, member));
            if (UnityEngine.Random.value >= Rules.RefuseChance(far, region, Friendly(entry.seat, holder), empire.data.hegemon_throne)) continue;
            foes.Add(entry);
            LogService.LogInfo($"{Tag} {entry.seat.GetKingdomName()} 不奉 {rulerName}({(far ? "远在一方" : "接壤")}{(region ? "、据有一方" : "")})");
        }
        // 不服的几镇合起来也不成气候：都改奉新朝，远在一方又据有一方的照旧不奉
        if (foes.Sum(entry => entry.power) < power * Rules.patron_ratio)
            foes = foes.Where(entry => regions.Contains(entry.seat) && !entry.bloc.Any(member => Borders(ours, member))).ToList();
        // 前朝还在位时先挑好宗室：别镇里最强的一方拥立幼主，不奉新朝的都跟过去，不各自立国
        Empire loyal = null;
        Kingdom patron = null;
        Actor royal = null;
        foreach (var entry in foes)
        {
            loyal = EmpirePartitionSystem.RaiseRoyal(empire, entry.seat, foes.SelectMany(other => other.bloc).ToList(), renameSource: false, out royal);
            if (loyal == null) continue;
            patron = entry.seat;
            break;
        }
        // 受禅：当权者的镇接任中央，京畿并进去(见 Empire.TransferCoreTo；settledContest 不走宗室集体出走那一套，由下面的群起讨伐代替)
        PersonView previous = empire.EmperorPerson;
        Release(empire);
        empire.data.warlord_era_at = -1d;
        // 名分：加了九锡受禅，旧君封王奉祀；没加就称帝是篡弑，当场弑君、诛在京宗室(见 FallenDynastySystem)
        if (!FallenDynastySystem.Expect(empire, rash ? FallenDynastySystem.Mode.Seizure : FallenDynastySystem.Mode.Abdication,
                () => empire.TransferCoreTo(holder, settledContest: true)))
        {
            LogService.LogWarning($"{Tag} {rulerName} 接任中央失败，{oldName} 照旧");
            empire.data.warlord_era_at = World.world.getCurWorldTime();
            if (loyal == null) return false;
            Enthrone(loyal, patron);
            ImperialLegitimacyChallengeService.DeclareDynasticRivals(loyal, empire, war: true);
            return true;
        }
        // 法理跟着皇位走
        foreach (long id in TitleHolders.Titles(previous).ToList())
            if (ModClass.KINGDOM_TITLE_MANAGER.get(id) is { } title && (title.FindMainTitleKingdom() ?? holder) == holder) GiveTo(empire.EmperorPerson, title);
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
                SeatOf(loyal)?.GetCityName() ?? "", loyal.GetEmpireFullName());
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
        // 前朝已亡、没有宗室可奉的：据有一方的就地称帝(区域霸主称帝)
        if (loyal != null) return;
        foreach (Kingdom lord in risen)
        {
            if (!Alive(lord) || lord.IsEmpire() || lord.IsInEmpire()) continue;
            (float held, float within) = KinHold(new List<Kingdom> { lord });
            if (!Rules.ProclaimsAfter(lord.cities?.Count ?? 0, held, within) || UnityEngine.Random.value >= Rules.proclaim_after) continue;
            string before = called.TryGetValue(lord, out string name) ? name : lord.GetKingdomName();
            Crown(empire, lord, before, held, "篡位后不奉新朝");
        }
    }

    // 一方势力脱离帝国自成一方：兼镇到了帝国外头没有都督可言，各镇并进主镇。没封过王的仍称军(见 CalcKingdomType)。没走成为空
    private static Kingdom Found(Empire empire, List<Kingdom> bloc)
    {
        foreach (Kingdom member in bloc) Recall(member);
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
        // 宗室就在拥立者那里登基，不走路
        if (Usable(patron?.capital)) twin.data.hegemon_seat_city = patron.capital.data.id;
        SouthernGarrisonSystem.Enfeoff(twin);
        Entrust(twin);
        if (IsLord(patron) && CourtOf(patron) == twin) Seize(twin, patron, Rules.authority_contest);
        else LogService.LogWarning($"{Tag} {twin.GetEmpireFullName()} 立起来了，{patron?.name} 没能当权");
    }

    // 还没篡位：不服当权者的强镇在自己地盘另立宗室
    private static bool Rival(Empire empire, Kingdom holder, List<(Kingdom seat, List<Kingdom> bloc, double power)> blocs)
    {
        if (YearsSince(empire.data.hegemon_since) < Rules.rival_grace_years || SecessionGate.Forbids()) return false;
        double power = Power(Bloc(empire, holder));
        foreach (var entry in blocs)
        {
            if (entry.bloc.Contains(holder) || entry.power < power * Rules.rival_ratio || Friendly(entry.seat, holder) ||
                UnityEngine.Random.value >= Rules.rival_chance) continue;
            string hegemon = holder.RulerPerson().Name;
            foreach (Kingdom member in entry.bloc) Recall(member);
            Empire twin = EmpirePartitionSystem.RaiseRoyal(empire, entry.seat, entry.bloc, renameSource: true, out Actor royal);
            if (twin == null) continue;
            Enthrone(twin, entry.seat);
            Say(twin, entry.seat.RulerPerson(), twin.CoreKingdom, "hegemon_rival_history", true, entry.seat.RulerPerson().Name, hegemon, royal.getName(),
                SeatOf(twin)?.GetCityName() ?? "");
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
                YearsSince(empire.data.hegemon_since), Math.Round(Math.Max(0f, empire.data.hegemon_authority)));
    }

    // 地图上权臣标记(见 EmperorMarkerRenderer.Hegemon)：权威攒到几成(0~1)
    public static float AuthorityShare(Empire empire) => Math.Max(0f, Math.Min(1f, empire.data.hegemon_authority / Rules.king_authority));

    // 官称：剑南军节度使、魏国公
    public static string TitleOf(Kingdom lord)
    {
        OfficeObject office = lord.GetOffice();
        string name = CommandAreaSystem.MapName(lord);
        return office == null ? name : OverallHelperFunc.JoinNameParts(name, LM.Get(DynastyNaming.RankKey(office.regimeType, office.officeType, lord)));
    }

    // 下一步要什么
    public static string NextText(Empire empire) => empire.data.powerful_minister_stage switch
    {
        >= HegemonRules.StageKing => LM.Get("hegemon_mark_next_3"),
        HegemonRules.StageDuke => Text("hegemon_mark_next_2", Rules.king_authority),
        _ => Text("hegemon_mark_next_1", Rules.duke_authority)
    };

    // 国家窗口、悬停提示：这一国在时局里的处境；不在时局里为空
    public static string StatusText(Kingdom kingdom)
    {
        Empire empire = CourtOf(kingdom);
        if (!Alive(kingdom) || !Active(empire)) return null;
        Kingdom holder = HolderOf(empire);
        if (kingdom == empire.CoreKingdom)
            return (holder == null ? LM.Get("hegemon_status_court") : Text("hegemon_status_puppet", holder.RulerPerson().Name, holder.GetKingdomName())) +
                   " · " + Text("hegemon_status_throne", Math.Round(Math.Max(0f, empire.data.hegemon_throne))) +
                   " · " + TributeText(empire);
        if (!IsLord(kingdom)) return null;
        if (kingdom == holder) return MinisterText(empire);
        Kingdom seat = CommandAreaSystem.MapSeat(kingdom);
        if (seat != kingdom) return Text("hegemon_status_vassal", CommandAreaSystem.MapName(seat));
        string state = LM.Get("hegemon_status_lord"), tenure = TenureText(kingdom);
        if (tenure != null) state = $"{tenure} · {state}";
        int rank = RankOf(kingdom);
        return rank < HegemonRules.StageDuke ? state
            : $"{LM.Get(rank >= HegemonRules.StageKing ? "hegemon_rank_king" : "hegemon_stage_2")} · {state}";
    }

    #endregion
}
