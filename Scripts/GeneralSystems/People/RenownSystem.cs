using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems.EmpireLaw;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 名望年结(用户 2026-11-10 "民望系统校准下，因为民望还是照着原版来的""希望能更贴合新的模组系统"，
// 问答选"身份年入，原版压低""每年衰减一成")。名望在本模组里既是威望(推举次序、难动与否、量刑天平的影响力)，
// 又是影响力货币(推诉求、同化、请封、计谋要花)：
//   · 每年过生日先去一成(人走茶凉，至少 1)，再按身份记年入，名望稳在"年入 × 10"上下，反映眼下的分量；
//   · 年入：君主按本国城数(皇帝另按帝国城数与天命)；皇室(储君、近支、宗室)；官员按官品(一品最多，往下递减)；
//     爵位(公以上、侯伯与封号)；名将名臣；世家子弟按门第；
//   · 名册上没有实体的人(2026-12-02 朝堂人物纯数据化 7.3，问答定"名望年结只给名册上的人")：任上的数据官员、派系成员、
//     挂名统领、名将名臣、储君与宗室近支(远支不收)、有爵者、世家族人，每年按同一套口径记年入(Income(人物视图)，年结见 TryYearlyScan)；
//     不在任的不拿官品(族谱里当过官的人太多)，封号只认眼下持有的。去一成不另扣——虚拟名望本就按并回人口以来的整年数每年去一成
//     (VirtualGenealogySystem.VirtualRenown)，年入记进它的底数(PersonView.AddRenown)，稳态同样是年入 × 10 上下。
//     其余族谱人照旧只衰减；
//   · 同一人一年只记一回：记过的年份与数目存在族谱身份上(随存档)，这一年里来回落成、并回的只补差额(见 Unclaimed)；
//   · 军团打赢一仗：统领与战争统帅按战功记名望(见 FamousTalentSystem.OnBattle)；
//   · 原版杀人、打仗胜负、城主逐年所得只留 VanillaShare(见 RenownPatch)。
// 花名望的开销(推诉求每年 50、请封 300……)不动
public static class RenownSystem
{
    public const float Decay = 0.1f;
    public const float VanillaShare = 0.2f;

    // 君主：基数 + 每城；皇帝另加帝国每城两点与天命的一半(按两份存档估，皇帝稳态中位八九百，明显高过一品大员的五百上下)
    public const int RulerBase = 20, RulerPerCity = 2, RulerMaxCities = 40;
    public const int EmperorPerCity = 2, EmperorMaxCities = 100, EmperorMandateDivisor = 2;
    // 皇室
    public const int RoyalHeir = 40, RoyalClose = 20, RoyalKin = 8;
    // 爵位：公以上；侯伯与封号
    public const int PeerHigh = 15, PeerLow = 6;
    // 名将名臣
    public const int Famous = 20;

    // 官品年入：tier 0(一品)~8(九品)，6 + 0.75 × (8 - tier)²：一品 54、三品 33、五品 18、七品 9、九品 6
    public static int OfficeIncome(int tier)
    {
        int steps = 8 - Math.Max(0, Math.Min(8, tier));
        return 6 + (int)(0.75f * steps * steps);
    }

    // 世家门第(一等最高)：一等 5 … 四等 2
    public static int GentryIncome(int grade) => Math.Max(0, 6 - Math.Max(1, grade));

    // 爵位年入：公以上 PeerHigh；侯伯、或有封号 PeerLow
    public static int PeerageIncome(int peerage, bool hasTitle) =>
        peerage >= (int)PeeragesLevel.peerages_3 && peerage < (int)PeeragesLevel.peerages_0 ? PeerHigh
        : peerage > (int)PeeragesLevel.peerages_6 && peerage < (int)PeeragesLevel.peerages_0 || hasTitle ? PeerLow : 0;

    // 这人一年的名望年入；parts 给界面列出各项(本地化键、数目)
    public static int Income(Actor actor, List<(string key, int value)> parts = null)
    {
        if (actor?.data == null || actor.isRekt() || !actor.isAlive() || !actor.isAdult() || actor.IsWarMachine()) return 0;
        int total = 0;
        void Add(string key, int value)
        {
            if (value <= 0) return;
            total += value;
            parts?.Add((key, value));
        }

        Kingdom kingdom = actor.kingdom;
        bool hasKingdom = kingdom?.data != null && !kingdom.isRekt();
        if (hasKingdom && actor.IsRulerPerson())
        {
            Add("renown_income_ruler", RulerBase + RulerPerCity * Math.Min(RulerMaxCities, kingdom.cities?.Count ?? 0));
            Empire empire = kingdom.IsEmpire() ? kingdom.GetEmpire() : null;
            if (empire?.data != null && !empire.isRekt() && empire.CoreKingdom == kingdom)
                Add(VassalCourt.StyledAsKing(kingdom) ? "sub_tianxia_king_title" : "renown_income_emperor", EmperorPerCity * Math.Min(EmperorMaxCities, empire.countCities()) +
                                             empire.data.Mandate / EmperorMandateDivisor);
        }
        if (hasKingdom)
        {
            switch (EmpireLawSystem.RoyalStanding(actor, kingdom))
            {
                case 3: Add("renown_income_heir", RoyalHeir); break;
                case 2: Add("renown_income_royal_close", RoyalClose); break;
                case 1: Add("renown_income_royal_kin", RoyalKin); break;
            }
            OfficialRank rank = OfficialRankSystem.Of(actor);
            if (rank.Shown) Add("renown_income_office", OfficeIncome(rank.Tier));
        }
        Add("renown_income_peerage", PeerageIncome((int)actor.GetPeeragesLevel(), actor.HasTitle()));
        if (FamousTalentSystem.OfActorId(actor.id) != null) Add("renown_income_famous", Famous);
        SpecificClan clan = actor.GetSpecificClan();
        if (GentrySystem.OfHouse(clan)) Add("renown_income_gentry", GentryIncome(GentrySystem.Grade(GentrySystem.Pedigree(clan))));
        return total;
    }

    // 按人：有实体的同上；没有实体的(纯净地图下的数据官员、挂名统领、没有实体的储君……)从族谱、扩展数据、人物视图取，口径同实体——
    //   · 君主、皇帝：君主改纯数据的国里按国官职认(KingdomRulers.RealmOf)，同实体两项；
    //   · 皇室：储君看是不是论处主体(独立王国或帝国核心)的储君，不论人在哪城(立储不落成)；宗室、近支照族谱，按所在城的国判
    //     (同 EmpireLawSystem 量刑天平的 VirtualRoyalRank)；
    //   · 官品：只给在任的(任上的数据官员、挂名统领，OfficialRankSystem.Of(人物视图))，退职的人官身里留着品级，不在任不拿；
    //   · 爵位：扩展数据，没有的看族谱快照(EmpireLawSystem.VirtualPeerage)；封号只认眼下持有的(见 HoldsTitle)；
    //   · 名将名臣按名册(编号换过的按族谱身份认)；世家按族谱的宗族
    public static int Income(PersonView person, List<(string key, int value)> parts = null)
    {
        if (person.Body != null) return Income(person.Body, parts);
        return VirtualIncome(person, parts, VirtualHeirRealm(person.Identity), FamousTalentSystem.IsFamous(person), false);
    }

    // pass：名册年结里算(宗室判定用开轮时备好的君主与始祖宗族，见 PassRuler)
    private static int VirtualIncome(PersonView person, List<(string key, int value)> parts, Kingdom heirRealm, bool famous, bool pass)
    {
        PersonalClanIdentity identity = person.Identity;
        if (identity == null || !person.Virtual || !person.Adult) return 0;
        int total = 0;
        void Add(string key, int value)
        {
            if (value <= 0) return;
            total += value;
            parts?.Add((key, value));
        }

        Kingdom kingdom = person.Kingdom;
        bool hasKingdom = kingdom?.data != null && !kingdom.isRekt();
        // 君主、皇帝两项(君主改纯数据的国里君主没有实体，见 KingdomRulers)：同实体的算法，按他君临的国算
        Kingdom throne = KingdomRulers.RealmOf(person);
        if (throne != null)
        {
            Add("renown_income_ruler", RulerBase + RulerPerCity * Math.Min(RulerMaxCities, throne.cities?.Count ?? 0));
            Empire empire = throne.IsEmpire() ? throne.GetEmpire() : null;
            if (empire?.data != null && !empire.isRekt() && empire.CoreKingdom == throne)
                Add(VassalCourt.StyledAsKing(throne) ? "sub_tianxia_king_title" : "renown_income_emperor", EmperorPerCity * Math.Min(EmperorMaxCities, empire.countCities()) +
                                             empire.data.Mandate / EmperorMandateDivisor);
        }
        switch (VirtualRoyalStanding(person, hasKingdom ? kingdom : null, heirRealm, pass))
        {
            case 3: Add("renown_income_heir", RoyalHeir); break;
            case 2: Add("renown_income_royal_close", RoyalClose); break;
            case 1: Add("renown_income_royal_kin", RoyalKin); break;
        }
        if (hasKingdom && (person.CurrentOffice != null || CorpsSystem.IsNamedGeneral(identity.id)))
        {
            OfficialRank rank = OfficialRankSystem.Of(person);
            if (rank.Shown) Add("renown_income_office", OfficeIncome(rank.Tier));
        }
        Add("renown_income_peerage", PeerageIncome((int)EmpireLawSystem.VirtualPeerage(identity),
            HoldsTitle(identity) || (throne != null && TitleHolders.HasAny(person))));
        if (famous) Add("renown_income_famous", Famous);
        SpecificClan clan = identity._specificClan;
        if (GentrySystem.OfHouse(clan)) Add("renown_income_gentry", GentryIncome(GentrySystem.Grade(GentrySystem.Pedigree(clan))));
        return total;
    }

    // 没有实体的人的皇室身份：0 不是、1 宗室、2 近支、3 储君。宗人府废为庶人的不算
    private static int VirtualRoyalStanding(PersonView person, Kingdom kingdom, Kingdom heirRealm, bool pass)
    {
        PersonalClanIdentity own = person.Identity;
        if (own == null || own.stripped_royal) return 0;
        if (heirRealm != null) return 3;
        if (kingdom == null) return 0;
        if (!pass)
        {
            if (!EmpireLawSystem.IsRoyalKin(person, kingdom)) return 0;
            return CloseKin(own, EmpireLawSystem.RealmRulerIdentity(kingdom)) ? 2 : 1;
        }
        // 名册年结：同 EmpireLawSystem.IsRoyalKin(与本朝君主同出一个始祖宗族)，始祖宗族按开轮时的缓存比
        // (IsRoyalKin 每回取始祖宗族都新建集合，名册上的人多)
        (bool has, PersonalClanIdentity ruler, long root) = PassRuler(kingdom);
        if (!has || root < 0 || ruler?.id == own.id) return 0;
        SpecificClan clan = own._specificClan;
        if (clan == null || RootOf(clan) != root) return 0;
        return CloseKin(own, ruler) ? 2 : 1;
    }

    // 近支：君主的子女、父母，同父或同母的兄弟(按族谱父母，死了的也认；同 EmpireLawSystem 量刑天平)
    private static bool CloseKin(PersonalClanIdentity own, PersonalClanIdentity ruler) =>
        own != null && ruler != null &&
        (own.father == ruler.id || own.mother == ruler.id || ruler.father == own.id || ruler.mother == own.id ||
         own.father >= 0 && own.father == ruler.father || own.mother >= 0 && own.mother == ruler.mother);

    // 族谱人是哪个论处主体(独立王国或帝国核心)的储君(同实体储君的口径，见 EmpireLawSystem.RoyalStanding)；不是为空
    private static Kingdom VirtualHeirRealm(PersonalClanIdentity identity)
    {
        Kingdom kingdom = RealisticAgeSystem.HeirKingdomOf(identity);
        return kingdom != null && EmpireLawSystem.RealmKingdom(kingdom) == kingdom ? kingdom : null;
    }

    // 封号只认眼下持有的(扩展数据里的封号)：族谱快照里的封号名(ownedTitleNames)并回人口交出封号以后还留着，连快照一起认
    // (EmpireLawSystem.VirtualHasTitle)的话这些人永远在名册上、每年 +6。封号表的主人只记地图上的实体(KingdomTitle.owner)，
    // 没有实体的人只看扩展数据
    private static bool HoldsTitle(PersonalClanIdentity identity) =>
        HoldsTitle(identity.actor_id > 0 ? PersonExtras.Get(identity.actor_id) : null);

    private static bool HoldsTitle(ActorExtension.ActorExtraData data)
    {
        if (data?.owned_title == null) return false;
        foreach (long title in data.owned_title)
            if (title > 0) return true;
        return false;
    }

    // 过生日(ActorPatch.UpdateAge)：先去一成，再记年入
    public static void Yearly(Actor actor)
    {
        if (actor?.data == null || actor.isRekt() || !actor.isAlive() || actor.IsWarMachine()) return;
        int renown = Math.Max(0, actor.data.renown);
        int decay = renown > 0 ? Math.Max(1, (int)Math.Ceiling(renown * Decay)) : 0;
        int income = Income(actor);
        if (income > 0)
        {
            // 同一人一年只记一回：这一年里没有实体时已记过的(名册年结、储君)只补差额
            PersonalClanIdentity identity = actor.GetPersonalIdentity();
            int year = Date.getCurrentYear();
            int due = Unclaimed(identity, income, year);
            Claim(identity, income, year);
            income = due;
        }
        actor.data.renown = renown - decay + income;
    }

    // 没有实体的储君(2026-12-01 立储不落成；储君所在国每年 RoyalHouseSystem.RoyalFamily 调)：记这一年的年入，同名册年结一套口径
    // (Income(人物视图)，储君一项同实体储君同额)。今年已记过的(名册年结、实体生日)不再记，差额归名册年结补。地图上的储君照旧在生日结算(Yearly)
    public static void YearlyVirtualHeir(Kingdom kingdom)
    {
        if (kingdom?.data == null || kingdom.isRekt() || EmpireLawSystem.RealmKingdom(kingdom) != kingdom) return;
        PersonView heir = kingdom.GetHeirPerson();
        if (!heir.Virtual || heir.Identity == null || !heir.Adult) return;
        int year = Date.getCurrentYear();
        if (heir.Identity.renown_year == year) return;
        CreditVirtual(heir, VirtualIncome(heir, null, kingdom, FamousTalentSystem.IsFamous(heir), false), year, false);
    }

    // 打赢一仗：按战功记名望(统领满额、战争统帅一半，见 FamousTalentSystem.OnBattle)
    public static void OnBattle(Actor actor, float fame)
    {
        if (actor?.data == null || actor.isRekt() || !actor.isAlive() || fame <= 0f) return;
        actor.data.renown += Mathf.RoundToInt(fame);
    }

    // 原版加的名望只留 VanillaShare(余数按机会进位，平均不差)；减名望的不管(见 RenownPatch)
    public static void ScaleVanilla(Actor actor, int before)
    {
        if (actor?.data == null) return;
        int gained = actor.data.renown - before;
        if (gained <= 0) return;
        float kept = gained * VanillaShare;
        int whole = (int)kept;
        if (UnityEngine.Random.value < kept - whole) whole++;
        actor.data.renown = before + whole;
    }

    #region 一年只记一回

    // 名望年入记在哪一年、记了多少存在族谱身份上(renown_year、renown_year_income，随存档；读档后同一年不重记)：实体生日、
    // 名册年结、没有实体的储君三处都按它判。这一年里已记过一笔的只补差额(没有实体时记了储君那一份，同年落成即位，生日补足君主年入)。
    // 没有族谱身份的实体照旧整笔记
    private static int Unclaimed(PersonalClanIdentity identity, int income, int year) =>
        identity == null || identity.renown_year != year ? income : Math.Max(0, income - identity.renown_year_income);

    private static void Claim(PersonalClanIdentity identity, int income, int year)
    {
        if (identity == null || income <= 0) return;
        if (identity.renown_year == year)
        {
            identity.renown_year_income = Math.Max(identity.renown_year_income, income);
            return;
        }
        identity.renown_year = year;
        identity.renown_year_income = income;
    }

    // 名册年结这一轮比上一轮晚了几年(轮子被别的结算挤着)：上一轮记过的人补上没轮到的年份，每年照衰减折算(同惰性衰减)，
    // 至多补到 MaxCatchUpYears 年；上一轮没记过的(新进名册)只记今年
    private const int MaxCatchUpYears = 3;

    // 没有实体的人记年入：记进虚拟名望的底数(PersonView.AddRenown 按并回人口以来的整年数折回底数，衰减后正好是加过的数)，
    // 惰性衰减照旧、不另扣一成。返回记了多少
    private static int CreditVirtual(PersonView person, int income, int year, bool catchUp)
    {
        PersonalClanIdentity identity = person.Identity;
        // 没记并回时刻的(旧档)虚拟名望不衰减：记了年入只增不减，不记
        if (income <= 0 || identity == null || identity.virtual_since < 0d) return 0;
        int due = Unclaimed(identity, income, year);
        int last = identity.renown_year;
        if (catchUp && _prevPassYear >= 0 && last >= _prevPassYear && last < year - 1)
        {
            int years = Math.Min(MaxCatchUpYears, year - last);
            due = (int)Math.Round(income * (1d - Math.Pow(1d - Decay, years)) / Decay);
        }
        Claim(identity, income, year);
        if (due > 0) person.AddRenown(due);
        return due;
    }

    #endregion

    #region 名册年结(没有实体的人)

    // 每个世界年开一轮(读档后马上开一轮：记过的年份存在族谱身份上，今年记过的不重记)，把族谱排成队，开轮后每帧推进
    // (WorldYearlyScans.Tick 每帧调，不跟全图年度扫描轮流：那边轮一圈三十多帧，一轮常跨年、少记)，每帧至多 ScanBudgetMs 毫秒。
    // 逐人先粗筛(只查表、读字段)，可能在名册上的才细算。名册：任上的数据官员(官职表挂的是他，同 OfficeObject.GetHolder)、
    // 派系成员(各朝派系名单)、挂名统领、名将名臣、储君与宗室近支(君主的子女、父母、同父同母的兄弟；远支不收)、有爵者、世家族人
    private const double ScanBudgetMs = 1.5d;
    private static readonly FrameBudgetQueue<PersonalClanIdentity> RosterQueue = new(ScanBudgetMs, Visit, "名册名望年结");
    private static int _passYear = -1, _prevPassYear = -1, _passPeople, _passTotal;
    private static object _worldToken;

    // 开轮时备好的表(轮内只查表)：族谱身份 → 立他为储的论处主体；名将名臣(族谱身份)；派系成员(人物编号)；
    // 各论处主体君主的族谱身份与父、母(近支粗筛)；国 → 本朝君主与其始祖宗族(宗室判定)；宗族 → 始祖宗族
    private static readonly Dictionary<long, Kingdom> PassHeirs = new();
    private static readonly HashSet<long> PassFamous = new();
    private static readonly HashSet<long> PassFactionMembers = new();
    private static readonly HashSet<long> PassRulerIds = new(), PassRulerFathers = new(), PassRulerMothers = new();
    private static readonly Dictionary<long, (bool has, PersonalClanIdentity ruler, long root)> PassRulers = new();
    private static readonly Dictionary<long, long> RootCache = new();
    private static readonly List<(string key, int value)> Parts = new();

    // 算名册上的几项(宗室远支、只有退职品级的不算)
    private static readonly HashSet<string> RosterParts = new(StringComparer.Ordinal)
    {
        "renown_income_heir", "renown_income_royal_close", "renown_income_peerage", "renown_income_famous", "renown_income_gentry"
    };

    // 换世界、读档：读档时世界对象不换，帝国管理器换新的(见 SaveManagerPatch.ClearPersistentWorldState)，拿它认
    private static void EnsureWorld()
    {
        if (ReferenceEquals(_worldToken, ModClass.EMPIRE_MANAGER)) return;
        _worldToken = ModClass.EMPIRE_MANAGER;
        RosterQueue.Cancel();
        _passYear = _prevPassYear = -1;
        ClearPass();
    }

    public static void TryYearlyScan()
    {
        if (World.world == null || ModClass.IS_CLEAR) return;
        EnsureWorld();
        if (!RosterQueue.Active)
        {
            int year = Date.getCurrentYear();
            if (year == _passYear || SpecificClanManager._globalPersonLookup.Count == 0) return;
            _prevPassYear = _passYear;
            _passYear = year;
            BeginPass();
            RosterQueue.Start(SpecificClanManager._globalPersonLookup.Values);
        }
        if (RosterQueue.Tick()) EndPass();
    }

    private static void BeginPass()
    {
        ClearPass();
        _passPeople = _passTotal = 0;
        foreach (Kingdom kingdom in World.world.kingdoms)
        {
            if (kingdom?.data == null || kingdom.isRekt() || kingdom.wild || EmpireLawSystem.RealmKingdom(kingdom) != kingdom) continue;
            PersonView heir = kingdom.GetHeirPerson();
            if (heir.Virtual && heir.Identity != null) PassHeirs[heir.Identity.id] = kingdom;
            PersonalClanIdentity ruler = EmpireLawSystem.RealmRulerIdentity(kingdom);
            if (ruler == null) continue;
            PassRulerIds.Add(ruler.id);
            if (ruler.father >= 0) PassRulerFathers.Add(ruler.father);
            if (ruler.mother >= 0) PassRulerMothers.Add(ruler.mother);
        }
        foreach (TalentRecord record in FamousTalentSystem.Alive().ToList())
        {
            PersonView person = FamousTalentSystem.ViewOf(record);
            if (person.Virtual && person.Identity != null) PassFamous.Add(person.Identity.id);
        }
        if (ModClass.EMPIRE_MANAGER == null) return;
        foreach (Empire empire in ModClass.EMPIRE_MANAGER)
        {
            if (empire == null || empire.IsArchived()) continue;
            // 只读已有的派系(PlayerFactions)，不替没有派系的政体新建
            List<FixedFaction> factions = empire.CoreKingdom?.GetRegime()?.PlayerFactions;
            if (factions == null) continue;
            foreach (FixedFaction faction in factions)
            {
                if (faction?.Members == null) continue;
                foreach (long id in faction.Members)
                    if (id > 0) PassFactionMembers.Add(id);
            }
        }
    }

    private static void EndPass()
    {
        if (_passPeople > 0)
            LogService.LogInfo($"[EmpireCraft][名望] {_passYear} 年名册年入(没有实体的人)：{_passPeople} 人，共 {_passTotal}");
        ClearPass();
    }

    private static void ClearPass()
    {
        PassHeirs.Clear();
        PassFamous.Clear();
        PassFactionMembers.Clear();
        PassRulerIds.Clear();
        PassRulerFathers.Clear();
        PassRulerMothers.Clear();
        PassRulers.Clear();
        RootCache.Clear();
        Parts.Clear();
    }

    private static void Visit(PersonalClanIdentity person)
    {
        if (person == null || !person.is_alive || !person.is_virtual || person.virtual_since < 0d) return;
        if (!MaybeOnRoster(person) || !KinRoster.Virtual(person)) return;
        PersonView view = PersonView.Of(person);
        if (!view.Virtual || !view.Adult) return;
        PassHeirs.TryGetValue(person.id, out Kingdom heirRealm);
        Parts.Clear();
        int income = VirtualIncome(view, Parts, heirRealm, PassFamous.Contains(person.id), true);
        if (income <= 0 || !OnRoster(view, person)) return;
        int credited = CreditVirtual(view, income, Date.getCurrentYear(), true);
        if (credited <= 0) return;
        _passPeople++;
        _passTotal += credited;
    }

    // 粗筛：只查表、读字段，可能在名册上的才细算(统治世系、世家的族人很多，宗室只放近支进来)
    private static bool MaybeOnRoster(PersonalClanIdentity person)
    {
        if (PassHeirs.ContainsKey(person.id) || PassFamous.Contains(person.id) || CloseKinOfRuler(person)) return true;
        ActorExtension.ActorExtraData data = null;
        if (person.actor_id > 0)
        {
            if (PassFactionMembers.Contains(person.actor_id)) return true;
            data = PersonExtras.Get(person.actor_id);
            // 在任，或扩展数据里有爵位、封号
            if (data != null && (data.is_on_office || data.peeragesLevel != PeeragesLevel.peerages_6 || HoldsTitle(data))) return true;
        }
        // 没有扩展数据的看族谱快照的爵位("文化_peerages_N"，无爵是 peerages_6)
        if (data == null && !string.IsNullOrEmpty(person.PeeragesLevel) &&
            !person.PeeragesLevel.EndsWith(nameof(PeeragesLevel.peerages_6), StringComparison.Ordinal)) return true;
        if (CorpsSystem.IsNamedGeneral(person.id)) return true;
        return GentrySystem.OfHouse(person._specificClan);
    }

    // 某位本朝君主的子女、父母、同父或同母的兄弟(同 CloseKin，按开轮时记下的各国君主)
    private static bool CloseKinOfRuler(PersonalClanIdentity person) =>
        PassRulerIds.Count > 0 &&
        (person.father >= 0 && (PassRulerIds.Contains(person.father) || PassRulerFathers.Contains(person.father)) ||
         person.mother >= 0 && (PassRulerIds.Contains(person.mother) || PassRulerMothers.Contains(person.mother)) ||
         PassRulerFathers.Contains(person.id) || PassRulerMothers.Contains(person.id));

    // 名册上的：任上的官员、派系成员、挂名统领，或有储君、近支、爵位封号、名将名臣、世家任一项年入(Parts 是刚算的各项)
    private static bool OnRoster(PersonView person, PersonalClanIdentity identity)
    {
        if (person.CurrentOffice != null || CorpsSystem.IsNamedGeneral(identity.id) || PassFactionMembers.Contains(person.Id)) return true;
        foreach ((string key, int value) part in Parts)
            if (RosterParts.Contains(part.key)) return true;
        return false;
    }

    // 国 → 本朝君主(帝国之内是天子，同 EmpireLawSystem.RealmRuler)与其始祖宗族，一轮里每国只取一次
    private static (bool has, PersonalClanIdentity ruler, long root) PassRuler(Kingdom kingdom)
    {
        if (PassRulers.TryGetValue(kingdom.id, out (bool has, PersonalClanIdentity ruler, long root) info)) return info;
        // 本朝君主按人认(没有实体的君主照族谱身份)
        PersonView ruler = EmpireLawSystem.RealmRulerPerson(kingdom);
        SpecificClan clan = FactionPeople.ClanOf(ruler);
        info = (ruler.Alive, ruler.Identity ?? ruler.Body?.GetPersonalIdentity(), clan == null ? -1L : RootOf(clan));
        PassRulers[kingdom.id] = info;
        return info;
    }

    private static long RootOf(SpecificClan clan)
    {
        if (RootCache.TryGetValue(clan.id, out long root)) return root;
        root = clan.GetRootClan()?.id ?? clan.id;
        RootCache[clan.id] = root;
        return root;
    }

    #endregion
}
