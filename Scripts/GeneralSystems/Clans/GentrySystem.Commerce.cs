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

// 大家族的官·田·商三足与兴衰、天下(用户 2026-11-29 "世家和他们的商业和官场势力都要连接在一起""不然世家为什么是世家"
// "世家为什么会衰落和强盛以及他们对国家的影响和世界格局的影响都可以作为玩法的一部分"，问答四项都要、近代转财阀政治世家、各文明各有一套)：
//   · 三足：官(在朝官爵 + 先世)、田(郡望田产)、商(本族商号公司的身价，新加的「家资」一项)。商号的东家多是郡望在本城的大家族
//     (见 CompanySystem.PickOwner)，本族有人在中枢做官的商号有靠山(见 CompanySystem.InCourt)；商号分红的一半拿回郡望买田，
//     官→田→商互相输血；
//   · 兴衰缘由：每年比较门第分项，涨落最多的一项记进宗族大事记(子弟入仕、田产流失、商号兴旺……)；分家析产、商号被抄、
//     商号倒闭、郡望遭兵、中第、从龙、附逆这些事当场记；
//   · 左右天下：郡望陷于外族，门第高的携族众家资投奔本朝都城寄居(衣冠南渡)，本朝得法统与钱；起兵时郡望在起兵之地的
//     大家族出钱扶持，扶持的一方立了帝国有从龙之功、败亡了受累；最富的几家跨国联姻、商号跨境开分号，两国好感跟着涨；
//   · 近代：田产折半、家资加重，有实业的改组为财阀(见 ConglomerateSystem)，甲乙等算政治世家。
public static partial class GentrySystem
{
    public const int PartOffice = 0, PartAncestry = 1, PartLand = 2, PartRenown = 3, PartSize = 4, PartAge = 5, PartMarriage = 6,
        PartWealth = 7, Parts = 8;
    public static readonly string[] PartIds = { "office", "ancestry", "land", "renown", "size", "age", "marriage", "wealth" };
    private const float CauseThreshold = 2f, LandShareOfDividend = 0.5f, MaxLandPerYear = 1.5f, SeatKinLoss = 0.15f;
    private const float IntermarryChance = 0.15f, ShopBranchChance = 0.1f;

    public static float Part(SpecificClan clan, int part) =>
        clan?.gentry_parts != null && part >= 0 && part < clan.gentry_parts.Count ? clan.gentry_parts[part] : 0f;

    // 三足：官(官爵 + 先世)、田、商
    public static (float office, float land, float wealth) Legs(SpecificClan clan) =>
        (Part(clan, PartOffice) + Part(clan, PartAncestry), Part(clan, PartLand), Part(clan, PartWealth));

    // 近代：郡望所在文化到了工业时代
    private static bool Modern(City seat)
    {
        if (seat == null) return false;
        try
        {
            return TechnologySystem.GetEraTier(CultureService.GetMainCulture(seat, initialize: false)) >= ModernEra;
        }
        catch
        {
            return false;
        }
    }

    // 南渡寄居之城(城没了就作罢)
    private static City Exile(SpecificClan clan)
    {
        if (clan == null || clan.gentry_exile_city_id < 0) return null;
        City city = World.world.cities.get(clan.gentry_exile_city_id);
        if (city?.data != null && !city.isRekt()) return city;
        clan.gentry_exile_city_id = -1L;
        clan.gentry_exile_at = -1d;
        return null;
    }

    #region 兴衰缘由

    // 分项比上一年涨落最多的一项(至少 2 分)记进宗族大事记
    private static void NoteCause(SpecificClan clan, float[] parts)
    {
        List<float> old = clan.gentry_parts;
        clan.gentry_parts = parts.ToList();
        Settle(clan);
        if (old == null || old.Count != Parts || !clan.gentry && clan.gentry_pedigree < TrendFloor) return;
        int pick = GentryRules.CausePart(old, parts, PartAge, CauseThreshold);
        if (pick < 0) return;
        float delta = parts[pick] - old[pick];
        bool up = delta > 0f;
        string cause = !up && pick == PartLand && clan.gentry_split_at >= 0d && Date.getYearsSince(clan.gentry_split_at) < 2
            ? "gentry_cause_split"
            : $"gentry_cause_{PartIds[pick]}_{(up ? "up" : "down")}";
        NoteCauseLine(clan, LM.Get(cause), Term("gentry_part_" + PartIds[pick], clan), delta);
    }

    private static void NoteCauseLine(SpecificClan clan, string cause, string part, float delta) =>
        NoteClan(clan, TrendKey, string.Format(LM.Get("gentry_cause_line"), JunWang(clan), cause, part,
            (delta >= 0f ? "+" : "−") + Mathf.Abs(delta).ToString("0")), routine: true);

    // 当场的事：门第直接涨落一截，记缘由
    private static void Jolt(SpecificClan clan, string causeKey, float delta, params object[] args)
    {
        if (clan == null) return;
        clan.gentry_pedigree = Mathf.Clamp(clan.gentry_pedigree + delta, 0f, 100f);
        // 门第大跌牵连所依附的派系(见 GentrySystem.Politics)
        if (delta <= -5f) Implicate(clan);
        NoteClan(clan, causeKey, string.Format(LM.Get("gentry_event_line"), JunWang(clan),
            string.Format(LM.Get(causeKey), args), (delta >= 0f ? "+" : "−") + Mathf.Abs(delta).ToString("0")));
    }

    // 分家析产(见 ClanBranchSystem.Split)：记下时间，那一年田产少了记作分家
    public static void OnSplit(SpecificClan parent)
    {
        if (parent != null) parent.gentry_split_at = World.world.getCurWorldTime();
    }

    // 子弟中第(见 ExamSystem)：本族是大家族的记一笔
    public static void OnExamPassed(Actor actor, bool jinshi)
    {
        SpecificClan clan = actor?.GetSpecificClan();
        if (!IsLanded(clan)) return;
        Jolt(clan, jinshi ? "gentry_cause_jinshi" : "gentry_cause_juren", jinshi ? 2f : 1f, actor.getName());
    }

    // 按人(纯净地图下中式的数据考生，见 ExamSystem)：同上，宗族按族谱认
    public static void OnExamPassed(PersonView person, bool jinshi)
    {
        if (person.Body != null)
        {
            OnExamPassed(person.Body, jinshi);
            return;
        }
        SpecificClan clan = person.Identity?._specificClan;
        if (!IsLanded(clan)) return;
        Jolt(clan, jinshi ? "gentry_cause_jinshi" : "gentry_cause_juren", jinshi ? 2f : 1f, person.Name);
    }

    // 本族商号被抄没(见 CompanySystem.Confiscate)：承办的官办厂一并收回
    public static void OnFortuneSeized(long clanId, string company, int seized)
    {
        SpecificClan clan = SpecificClanManager.Get(clanId);
        if (!IsLanded(clan)) return;
        CompanySystem.RevokeContracts(clanId);
        Jolt(clan, "gentry_cause_seized", -Mathf.Min(10f, 3f + seized / 200f), company);
    }

    // 本族商号倒闭易主(见 CompanySystem.Reorganize)
    public static void OnFirmLost(long clanId, string company)
    {
        SpecificClan clan = SpecificClanManager.Get(clanId);
        if (!IsLanded(clan)) return;
        Jolt(clan, "gentry_cause_bankrupt", -2f, company);
    }

    #endregion

    #region 商：家资、分红买田

    // 商号分红：大家族拿一半回郡望买田(钱付给卖地的百姓)，返回花掉的钱(见 CompanySystem.Settle)
    public static float BuyLandWith(long clanId, float money)
    {
        SpecificClan clan = SpecificClanManager.Get(clanId);
        if (!IsLanded(clan) || money <= 0f || !CityPopulationSystem.AbstractPopulationEnabled) return 0f;
        City seat = Seat(clan);
        if (seat == null) return 0f;
        float price = LandEconomySystem.LandPrice(1f);
        float points = GentryRules.LandPoints(money * LandShareOfDividend, price, MaxLandPerYear);
        if (points < 0.01f) return 0f;
        float got = LandEconomySystem.AnnexForClan(seat, clan, points);
        if (got <= 0f) return 0f;
        float paid = LandEconomySystem.LandPrice(got);
        LandEconomySystem.PaySellers(seat, paid);
        return paid;
    }

    // 从本族商号的资本、庄园积蓄里拿出几成(南渡携走、扶持起兵)：返回拿到的整数
    private static int TakeWealth(SpecificClan clan, float share)
    {
        float taken = Mathf.Max(0f, clan.gentry_purse) * Mathf.Clamp01(share);
        clan.gentry_purse -= taken;
        foreach (CompanyData company in CompanySystem.All.Where(company => company.clan_id == clan.id && !company.state && company.capital > 0f).ToList())
        {
            float part = company.capital * Mathf.Clamp01(share);
            company.capital -= part;
            taken += part;
        }
        return Mathf.FloorToInt(taken);
    }

    // 本族各城田产合计(上一轮结算时算)
    public static float LandShare(SpecificClan clan) => clan != null && Land.TryGetValue(clan.id, out var held) ? held.share : 0f;

    // 家资合计：本族商号、公司的身价 + 庄园积蓄 + 庄园作价(田产按地价三成) + 承办官办厂的分成作价
    public static float Wealth(SpecificClan clan) => clan == null ? 0f
        : CompanySystem.ClanWealth(clan.id) + Mathf.Max(0f, clan.gentry_purse) +
          GentryRules.EstateWorth(LandShare(clan), LandEconomySystem.LandPrice(1f)) + CompanySystem.ContractWealth(clan.id);

    private const float EstateChance = 0.35f, PurseLandFloor = 150f;

    // 每年(评门第时，列为世家的)：庄园收租进积蓄、积蓄多了花在本地，凑够了在郡望开自家作坊商号，余钱置田
    private static void Estate(SpecificClan clan, City seat)
    {
        if (!CityPopulationSystem.AbstractPopulationEnabled || seat == null) return;
        try
        {
            CityPopulationData data = CityPopulationSystem.Get(seat);
            if (data == null) return;
            // 田租：佃户交的(本城民间现金，至多可纳税的那份闲钱)
            long rent = (long)GentryRules.Rent(LandShare(clan), clan.gentry_kin);
            if (rent > 0L) clan.gentry_purse += EnterpriseSystem.TakeCash(data, Math.Min(rent, EnterpriseSystem.TaxableCash(seat, data)));
            // 宴饮、园林、门客：钱回到城里
            float luxury = GentryRules.Luxury(clan.gentry_purse);
            if (luxury >= 1f)
            {
                clan.gentry_purse -= Mathf.Floor(luxury);
                EnterpriseSystem.CashIn(data, (long)luxury);
            }
            // 自家的作坊、商号不到定数：碰上机会就拿积蓄开一处
            if (CompanySystem.EstateFirms(clan.id, seat) < GentryRules.EstateTarget(Grade(clan.gentry_pedigree)) &&
                UnityEngine.Random.value < EstateChance)
                clan.gentry_purse -= CompanySystem.FoundEstate(clan, seat, clan.gentry_purse);
            // 余钱置田(一半拿去买，同商号分红)
            if (clan.gentry_purse > PurseLandFloor) clan.gentry_purse -= BuyLandWith(clan.id, clan.gentry_purse - PurseLandFloor);
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][世家] 庄园结算失败: {exception.Message}");
        }
    }

    #endregion

    #region 天下

    // 城破(见 ScorchedEarthSystem.OnCityCaptured)：郡望在这座城的大家族遭兵，族众折损、门第受挫；
    // 落入外族(文明系不同)之手而本朝还有都城：门第高的携族众家资投奔本朝都城寄居(衣冠南渡)，本朝得法统与钱
    public static void OnSeatCaptured(City city, Kingdom old, Kingdom conqueror)
    {
        // 只算交战中攻下的(和议割让、归附、继承不算遭兵)
        if (city?.data == null || old?.data == null || conqueror?.data == null || old == conqueror || !old.isEnemy(conqueror)) return;
        List<SpecificClan> seated = SeatedIn(city);
        if (seated.Count == 0) return;
        try
        {
            Empire home = old.GetEmpire();
            Kingdom court = home?.CoreKingdom ?? old;
            City refuge = court?.capital;
            if (refuge?.data == null || refuge.isRekt() || refuge == city || refuge.kingdom != court) refuge = null;
            string seatLine = LineOf(city);
            string conquerorLine = InstitutionSystem.GetCultureLine(CultureService.GetInstitutionCulture(conqueror)) ?? "";
            bool foreign = !string.IsNullOrEmpty(conquerorLine) && conquerorLine != seatLine;
            var fled = new List<SpecificClan>();
            int brought = 0;
            foreach (SpecificClan clan in seated)
            {
                clan.gentry_kin *= 1f - SeatKinLoss;
                Jolt(clan, "gentry_cause_seat_fell", -GentryRules.SeatFall, city.GetCityName(), conqueror.GetKingdomName());
                int grade = Grade(clan.gentry_pedigree);
                // 举族南渡的是世家，地方豪族留在本地
                // 衍圣公一家去留另有章程(见 GentrySystem.Sage)
                if (!clan.gentry || !foreign || refuge == null || IsSageHouse(clan) || UnityEngine.Random.value >= GentryRules.ExileChance(grade)) continue;
                brought += TakeWealth(clan, GentryRules.ExileShare(grade));
                clan.gentry_exile_city_id = refuge.data.id;
                clan.gentry_exile_at = World.world.getCurWorldTime();
                clan.gentry_patron_empire_id = home?.data?.id ?? -1L;
                Mark(clan, home, "exile");
                NoteClan(clan, "gentry_cause_exile", string.Format(LM.Get("gentry_exile_clan"), JunWang(clan), refuge.GetCityName()));
                fled.Add(clan);
            }
            if (fled.Count == 0) return;
            if (brought > 0) court.AddMoney(brought, TreasuryCategory.Other);
            home?.AddMandate(GentryRules.ExileMandate(fled.Count));
            string names = string.Join(LM.Get("list_separator"), fled.Take(3).Select(JunWang));
            Record(refuge, string.Format(Term("gentry_exile_history", seatLine), names, fled.Count, home?.GetEmpireFullName() ?? court.GetKingdomFullName(),
                refuge.GetCityName(), brought), force: true, clan: fled[0]);
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][世家] 郡望陷落结算失败: {exception.Message}");
        }
    }

    // 起兵(见 RebellionSystem.Record)：郡望在起兵各城的大家族，丙等以上有机会出钱扶持
    public static void OnRebellion(Kingdom rebel)
    {
        if (rebel?.data == null || rebel.cities == null) return;
        try
        {
            foreach (City city in rebel.cities.ToList())
                foreach (SpecificClan clan in SeatedIn(city))
                {
                    int grade = Grade(clan.gentry_pedigree);
                    // 起兵所反的那一朝：离心的更肯出钱，亲附的少出
                    CompanyRealm crown = RealmOf(CurrentBond(clan));
                    if (crown?.Core == rebel) crown = null;
                    float lean = crown == null ? 1f : GentryBondRules.RevoltFactor(Stance(clan, crown));
                    if (UnityEngine.Random.value >= GentryRules.BackChance(grade) * lean) continue;
                    int money = TakeWealth(clan, GentryRules.BackShare(grade));
                    if (money > 0) rebel.AddMoney(money, TreasuryCategory.Other);
                    clan.gentry_backed_kingdom_id = rebel.data.id;
                    string text = string.Format(Term("gentry_back_history", clan), JunWang(clan), rebel.GetKingdomName(), money);
                    Mark(clan, crown, "backed_rebel");
                    NoteClan(clan, "gentry_cause_backed", text);
                    // 城已随起兵的一方去了：世家的上屏并进原朝史书，豪族的照旧
                    if (clan.gentry && crown?.Core != null) Herald(clan, crown.Core, text);
                    else Record(city, text);
                }
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][世家] 扶持起兵结算失败: {exception.Message}");
        }
    }

    // 每年(门第结算时)：扶持的一方立了帝国有从龙之功，败亡了受累
    private static void Settle(SpecificClan clan)
    {
        if (clan.gentry_backed_kingdom_id < 0) return;
        Kingdom backed = World.world.kingdoms?.get(clan.gentry_backed_kingdom_id);
        if (backed?.data != null && !backed.isRekt())
        {
            if (!backed.IsEmpire()) return;
            Mark(clan, backed.GetEmpire(), "founding");
            Jolt(clan, "gentry_cause_backed_won", GentryRules.BackedWin, backed.GetKingdomName());
        }
        else Jolt(clan, "gentry_cause_backed_lost", -GentryRules.BackedLoss, "");
        clan.gentry_backed_kingdom_id = -1L;
    }

    // 每年一回(门第结算开始时，见 Tick)：天下最富的几家大家族跨国联姻
    private static void Intermarry()
    {
        if (UnityEngine.Random.value >= IntermarryChance) return;
        try
        {
            List<SpecificClan> top = SpecificClanManager._specificClans.Where(clan => clan != null && clan.gentry && clan.Count > 0 && Seat(clan) != null)
                .OrderByDescending(clan => clan.gentry_pedigree + Part(clan, PartWealth)).Take(24).ToList();
            if (top.Count < 2) return;
            SpecificClan a = top[UnityEngine.Random.Range(0, top.Count)];
            Kingdom ka = Seat(a).kingdom;
            CompanyRealm ra = CompanyRealm.Of(ka);
            SpecificClan b = top.Where(clan => clan != a && CompanyRealm.Of(Seat(clan).kingdom) is { } rb && rb != ra &&
                                               Seat(clan).kingdom is { } kb && !ka.isEnemy(kb))
                .OrderBy(_ => UnityEngine.Random.value).FirstOrDefault();
            if (b == null) return;
            PersonalClanIdentity groomPerson = MarriageCandidate(a, male: true), bridePerson = MarriageCandidate(b, male: false);
            // 近亲按族谱先判，免得落成了又结不成
            if (groomPerson == null || bridePerson == null || KinshipRules.AreCloseKin(bridePerson, groomPerson) ||
                !groomPerson.IsFreeToMarry(-2L)) return;
            string groomName, brideName;
            if (KinRoster.Virtual(groomPerson) && KinRoster.Virtual(bridePerson))
            {
                // 两边都没有实体：按族谱结亲(本宗承嗣的一方为主)，不落成；新娘记到新郎所在的城
                PersonalClanIdentity head = groomPerson.IsHeirPriority() || !bridePerson.IsHeirPriority() ? groomPerson : bridePerson;
                if (!VirtualGenealogySystem.Wed(head, head == groomPerson ? bridePerson : groomPerson)) return;
                PersonView groomView = PersonView.Of(groomPerson), brideView = PersonView.Of(bridePerson);
                // 新娘是纯数据城主(纯净地图，见 CityLeaders)：同实体城主出嫁，先卸城主之位
                CityLeaders.CityOf(brideView)?.removeLeader();
                if (groomView.City != null) brideView.MoveTo(groomView.City);
                groomName = groomView.Name;
                brideName = brideView.Name;
            }
            else
            {
                // 有一边在地图上：另一边这就落成成婚；结不成的，为这门亲事刚落成的当场并回人口
                bool groomFresh = KinRoster.Virtual(groomPerson), brideFresh = KinRoster.Virtual(bridePerson);
                Actor groom = Present(groomPerson), bride = groom == null ? null : Present(bridePerson);
                PersonalClanIdentity head = groom?.GetPersonalIdentity();
                bool married = false;
                if (head != null && bride != null && !KinshipRules.AreCloseKin(bride, groom))
                {
                    if (head.hasLover() && head.IsFreeToMarry(-2L)) head.lover = (-1L, -1L);
                    head.setLover(bride);
                    married = head.hasLover();
                }
                if (!married)
                {
                    if (groomFresh) VirtualGenealogySystem.Unrealize(groom);
                    if (brideFresh) VirtualGenealogySystem.Unrealize(bride);
                    return;
                }
                groom.setLover(bride);
                bride.setLover(groom);
                // 新娘是城主(纯净地图下落成的纯数据城主也认，见 CityLeaders)：先卸城主之位
                CityLeaders.CityOf(bride)?.removeLeader();
                if (groom.kingdom != null && bride.kingdom != groom.kingdom) bride.joinKingdom(groom.kingdom);
                if (groom.city != null && bride.city != groom.city) bride.joinCity(groom.city);
                groomName = groom.getName();
                brideName = bride.getName();
            }
            string text = string.Format(LM.Get("gentry_intermarry_history"), JunWang(a), groomName, JunWang(b), brideName);
            NoteClan(a, "gentry_cause_intermarry", text);
            NoteClan(b, "gentry_cause_intermarry", text);
            Record(Seat(a), text);
            TiesYear = int.MinValue;
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][世家] 跨国联姻失败: {exception.Message}");
        }
    }

    // 族中可婚的成年人(实体优先)：只挑人、不落成(见 Intermarry)
    private static PersonalClanIdentity MarriageCandidate(SpecificClan clan, bool male) =>
        clan.LivingPeople.Where(person => person.sex == (male ? ActorSex.Male : ActorSex.Female) &&
                                          person.age >= 16 && person.age <= (male ? 45 : 30) &&
                                          !person.is_concubine && person.IsFreeToMarry(-2L) &&
                                          (KinRoster.OnMap(person) || KinRoster.Virtual(person)))
            .OrderBy(person => person.is_virtual ? 1 : 0).FirstOrDefault();

    // 地图上的直接取；没有实体的这就落成(成婚用)
    private static Actor Present(PersonalClanIdentity person) =>
        KinRoster.OnMap(person) ? person._actor : KinRoster.RealizeFirst(new[] { person }, actor => actor.isAlive(), 1);

    // 两国之间大家族的联姻、跨境分号(一年一算，见 OpinionOf)
    private static readonly Dictionary<(long, long), (int marriages, int branches)> Ties = new();
    private static int TiesYear = int.MinValue;

    private static void BuildTies()
    {
        int year = Date.getCurrentYear();
        if (TiesYear == year) return;
        TiesYear = year;
        Ties.Clear();
        foreach (SpecificClan clan in SpecificClanManager._specificClans)
        {
            if (clan == null || !clan.gentry || clan.Count <= 0 || !(CompanyRealm.Of(Seat(clan)) is { } home)) continue;
            foreach (PersonalClanIdentity person in clan.LivingPeople)
            {
                SpecificClan spouse = person.lover.identity > 0 ? SpecificClanManager.getPerson(person.lover.identity)?._specificClan : null;
                if (spouse == null || spouse == clan || !spouse.gentry || !(CompanyRealm.Of(Seat(spouse)) is { } other) || other == home) continue;
                Add(home.Key, other.Key, marriage: true);
            }
        }
        foreach (CompanyData company in CompanySystem.All)
        {
            if (company.state || company.clan_id < 0 || CompanySystem.IsCharter(company)) continue;
            SpecificClan owner = SpecificClanManager.Get(company.clan_id);
            if (owner == null || !owner.gentry || !(CompanyRealm.Of(Seat(owner)) is { } home) ||
                !(CompanySystem.HostOf(company) is { } host) || host == home) continue;
            Add(home.Key, host.Key, marriage: false);
        }
    }

    private static void Add(long a, long b, bool marriage)
    {
        (long, long) key = a < b ? (a, b) : (b, a);
        Ties.TryGetValue(key, out var tie);
        Ties[key] = marriage ? (tie.marriages + 1, tie.branches) : (tie.marriages, tie.branches + 1);
    }

    // 好感(见 EmpireCraftOpinionAddition)：两国大家族联姻、互开分号
    public static int OpinionOf(Kingdom main, Kingdom target)
    {
        if (main == null || target == null || main == target) return 0;
        BuildTies();
        if (Ties.Count == 0 || !(CompanyRealm.Of(main) is { } a) || !(CompanyRealm.Of(target) is { } b) || a == b) return 0;
        (long, long) key = a.Key < b.Key ? (a.Key, b.Key) : (b.Key, a.Key);
        return Ties.TryGetValue(key, out var tie) ? GentryRules.TieOpinion(tie.marriages, tie.branches) : 0;
    }

    #endregion
}
