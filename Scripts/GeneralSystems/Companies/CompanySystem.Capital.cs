using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 公司的钱与人(用户 2026-11-29 "目前公司真的作用不大, 能不能再完善下玩法"，问答四项都要)：
//   · 钱是真钱(纯净地图的民间现金账，见 EnterpriseSystem)：私企的盈利从厂子所在城的民间现金里留存进公司，
//     花出去再回到城里——出钱建厂付给本城工匠(交工资税)，分红回东家那座城，商税进国库，借给国家的照国债记；
//     别的模式没有民间现金账，照旧记账。
//   · 出钱建厂：资本够的私企每年有机会在自家厂区添厂、升级、扩建，资本厚的去本国别的城开一片新厂区(分厂)；
//     城里自己添厂、升级、扩建私营厂区时，经营它的公司出得起就由公司出(见 FactorySystem.FundSite)。
//   · 交税：盈利按本国税率交商税；皇商交特许费，不另交。资本超过几年盈利的部分分红给东家。
//   · 借给国家：国家举债时公司资本的几成同百姓的闲钱一起借，利息、本金还回公司(见 StateDebtSystem)；废债时一起折。
//   · 军需：打仗时军工行业接官府订单(国库出、记战争开支)，订单供得足的国家火力高、补员快(见 FrontSystem.Firepower、
//     CorpsSystem 补员)；开战时没收敌国在本国的公司，改为国营。
//   · 东家是真人：东家宗族里在世的成年族人当东家，过世由子女接掌，创办、接掌、捐纳、攀亲、被抄都记进他的生平。
//     商号的年代：国库吃紧或打仗时最富的商号捐纳助饷，东家补中枢空缺的官或得虚衔；国库亏空时有机会抄没巨商
//     (昏君暴君更甚)，厂子改官办，东家与君主结仇，别的商号人人自危；帝国里最富的几家攀亲朝中大臣，
//     有靠山的抄不得、皇商先给它。
// 数值都在 CompanyRules.json 的 capital 一节(政体编辑器「杂项配置 → 公司与商号」可改)。
public static partial class CompanySystem
{
    private static CapitalNumbers K => CompanyRules.Capital;

    private static bool RealMoney => CityPopulationSystem.AbstractPopulationEnabled;

    // 军工：打仗时接官府订单的行业
    public static readonly HashSet<string> Arms = new()
    {
        "iron_foundry", "gunpowder_mill", "wooden_shipyard", "steel_mill", "heavy_factory", "light_shipyard", "heavy_shipyard",
        "light_aircraft_factory", "heavy_aircraft_factory", "chemical_plant", "motor_works", "arsenal"
    };

    // 各国(王国编号)的军需供应 0~1：每年随订单重算，不进存档(读档后头一年按没有算)
    private static readonly Dictionary<long, float> Munitions = new();

    #region 钱从哪来、到哪去

    // 盈利留存：按各厂区的产值从所在城的民间现金里拿(每城至多拿可纳税的那份闲钱)，返回实拿到的
    private static float Retain(List<FactorySite> sites, float amount)
    {
        if (!RealMoney || amount <= 0f || sites == null || sites.Count == 0) return amount;
        float total = sites.Sum(ValueOf);
        long kept = 0L;
        foreach (IGrouping<City, FactorySite> group in sites.GroupBy(FactorySystem.CityOf))
        {
            City city = group.Key;
            if (city?.data == null || city.isRekt()) continue;
            CityPopulationData data = CityPopulationSystem.Get(city);
            if (data == null) continue;
            float share = total > 0f ? group.Sum(ValueOf) / total : 1f / sites.Count;
            long want = (long)Mathf.Round(amount * share);
            if (want > 0L) kept += EnterpriseSystem.TakeCash(data, Math.Min(want, EnterpriseSystem.TaxableCash(city, data)));
        }
        return kept;
    }

    // 付给某城：工钱(建厂)交工资税后进民间现金；分红、货款直接进民间现金
    private static void PayCity(City city, float amount, bool wages)
    {
        int whole = Mathf.FloorToInt(amount);
        if (!RealMoney || whole <= 0 || city?.data == null || city.isRekt()) return;
        if (wages) EnterpriseSystem.ReturnToLocal(city, whole);
        else EnterpriseSystem.CashIn(CityPopulationSystem.Get(city), whole);
    }

    // 从公司资本里拿出一笔付给某城(资本只有正的部分是现钱)
    private static void Release(CompanyData company, City city, float amount, bool wages)
    {
        if (company == null || amount <= 0f) return;
        float cash = Mathf.Min(amount, Mathf.Max(0f, company.capital));
        company.capital -= amount;
        PayCity(city, cash, wages);
    }

    // 年账之后：商税、分红(私企)
    private static void Settle(CompanyRealm realm, CompanyData company)
    {
        company.tax_paid = 0f;
        company.dividend = 0f;
        if (company.state || IsCharter(company)) return;
        Kingdom core = realm.Core;
        if (core != null)
        {
            int tax = CompanyMoneyRules.Tax(company.profit, company.capital, Licensed(company), K.tax_rate, (float)core.GetTaxRate(), K.tax_reference);
            if (tax > 0)
            {
                core.AddMoney(tax, TreasuryCategory.CommercialTax);
                company.capital -= tax;
                company.tax_paid = tax;
            }
        }
        // 外资的子公司把利润汇回母公司，不在本地分红
        if (company.foreign_company_id > 0) return;
        float pay = CompanyMoneyRules.Dividend(company.capital, company.profit, K.dividend_floor, K.dividend_years, K.dividend_share);
        if (pay <= 0f) return;
        // 东家是大家族的：分红的一半拿回郡望买田，钱付给卖地的百姓(见 GentrySystem.BuyLandWith)
        float land = Mathf.Min(pay, Mathf.Max(0f, company.capital), GentrySystem.BuyLandWith(company.clan_id, pay));
        company.capital -= land;
        Release(company, Home(company), pay - land, wages: false);
        company.dividend = pay;
    }

    // 国家举债时借得出钱的公司(见 StateDebtSystem)：总部在这几国里的私企，资本的几成
    public static List<(CompanyData company, long amount)> Lenders(ICollection<Kingdom> kingdoms)
    {
        var list = new List<(CompanyData, long)>();
        if (!RealMoney || kingdoms == null || kingdoms.Count == 0 || _book.companies.Count == 0) return list;
        foreach (CompanyData company in _book.companies)
        {
            if (company.state || IsCharter(company) || company.capital <= 0f) continue;
            Kingdom seat = Home(company)?.kingdom;
            if (seat == null || !kingdoms.Contains(seat)) continue;
            long amount = CompanyMoneyRules.Lendable(company.capital, K.lend_share);
            if (amount > 0L) list.Add((company, amount));
        }
        return list;
    }

    // 各宗族名下商号、公司的身价(东家与财阀旗下，国营的不算；一年一算，见 GentrySystem 家资)
    private static readonly Dictionary<long, float> WealthByClan = new();
    private static int _wealthYear = int.MinValue;

    public static float ClanWealth(long clanId)
    {
        if (clanId < 0) return 0f;
        int year = Date.getCurrentYear();
        if (_wealthYear != year)
        {
            _wealthYear = year;
            WealthByClan.Clear();
            foreach (CompanyData company in _book.companies)
            {
                if (company.state || IsCharter(company)) continue;
                long owner = company.group_clan_id >= 0 ? company.group_clan_id : company.clan_id;
                if (owner < 0) continue;
                WealthByClan.TryGetValue(owner, out float sum);
                WealthByClan[owner] = sum + Worth(company);
            }
        }
        return WealthByClan.TryGetValue(clanId, out float worth) ? worth : 0f;
    }

    // 每年(商号的年代)：大家族的商号有机会去通商的邻国开分号——分号归本族，利润四成汇回总号；两国好感跟着涨(见 GentrySystem.OpinionOf)
    private static void ShopBranches(CompanyRealm realm, List<CompanyData> own, double now)
    {
        if (!PureMapMode.Enabled || !RealmForm(realm).guild || UnityEngine.Random.value >= GentryBranchChance) return;
        Kingdom core = realm.Core;
        CompanyData merchant = own.Where(company => !company.state && company.foreign_empire_id < 0 && company.foreign_company_id <= 0 &&
                                                    GentrySystem.IsLanded(SpecificClanManager.Get(company.clan_id)) &&
                                                    company.capital >= GentryBranchCost * K.invest_cover)
            .OrderByDescending(company => company.capital).FirstOrDefault();
        CommodityMarketSystem.Market market = core == null ? null : CommodityMarketSystem.MarketOf(core);
        if (merchant == null || market == null) return;
        var hosts = new List<Kingdom>();
        foreach (Kingdom member in market.members)
            if (member?.data != null && !member.isRekt() && CompanyRealm.Of(member) is { } other && other != realm && !core.isEnemy(member)) hosts.Add(member);
        foreach (City city in hosts.SelectMany(kingdom => kingdom.cities ?? new List<City>()).OrderByDescending(FactorySystem.Units).Take(6).ToList())
        {
            FactorySite site = FactorySystem.FoundBranch(city, merchant.sector);
            if (site == null) continue;
            Release(merchant, city, GentryBranchCost, wages: true);
            var branch = new CompanyData
            {
                id = _book.next_id++, sector = merchant.sector, culture = merchant.culture, city_id = city.id, founded = now,
                clan_id = merchant.clan_id, owner = merchant.owner, owner_person_id = merchant.owner_person_id, owner_name = merchant.owner_name,
                foreign_company_id = merchant.id, reputation = Mathf.Max(StartReputation, merchant.reputation * 0.7f),
                form = merchant.form
            };
            (branch.name, branch.short_name) = CompanyNaming.Branch(merchant.culture, merchant.short_name, city.GetCityName());
            _book.companies.Add(branch);
            Index[branch.id] = branch;
            site.company_id = branch.id;
            RelabelCity(city.id);
            string text = string.Format(LM.Get("company_shop_branch_history"), merchant.name, realm.Name, city.GetCityName(),
                city.kingdom.GetKingdomName(), branch.name);
            Note(merchant, text);
            Note(branch, text);
            realm.Record(text);
            return;
        }
    }

    // 投献：本城有大家族(本族有人在中枢做官，或门第乙等以上)的，没靠山的小商号每年有机会投到它名下求个庇护——
    // 东家换成那一族，原东家留作掌柜(东家其人照旧)，商号从此有了靠山；一国一年至多两家
    private static void Commendations(CompanyRealm realm, List<CompanyData> own)
    {
        int left = MaxCommendations;
        HashSet<long> court = realm.Empire != null ? CourtClans(realm.Empire) : new HashSet<long>();
        List<SpecificClan> courtGentry = null;
        List<CompanyData> candidates = own.Where(company => !company.state && company.foreign_empire_id < 0 && company.foreign_company_id <= 0 &&
                                                            company.group_clan_id < 0 && !Protected(company) &&
                                                            !GentrySystem.IsLanded(SpecificClanManager.Get(company.clan_id)))
            .OrderBy(company => company.scale).ToList();
        Dictionary<long, List<SpecificClan>> seated = null;
        foreach (CompanyData company in candidates)
        {
            if (left <= 0) break;
            City home = Home(company);
            seated ??= SeatedBy(candidates.Select(Home));
            // 本城郡望的大家族优先；没有就投本国在中枢做官的大家族(近水楼台，不必同城)
            SpecificClan patron = Seated(seated, home).Where(clan => court.Contains(clan.id) || clan.gentry_pedigree >= CommendPedigree)
                .OrderByDescending(clan => clan.gentry_pedigree).FirstOrDefault() ?? (courtGentry ??= realm.Empire == null ? new List<SpecificClan>()
                    : GentrySystem.Of(realm.Empire).Where(clan => court.Contains(clan.id)).ToList()).FirstOrDefault();
            if (patron == null || UnityEngine.Random.value >= CommendChance * patron.gentry_pedigree / 100f) continue;
            left--;
            string formerOwner = company.owner;
            company.clan_id = patron.id;
            company.owner = Surname(patron);
            string text = string.Format(LM.Get("company_commended_history"), company.name, GentrySystem.JunWang(patron),
                string.IsNullOrEmpty(formerOwner) ? company.owner_name : formerOwner);
            Note(company, text);
            realm.Record(text);
        }
    }

    private const int MaxCommendations = 2;

    // 郡望在这几座城的大家族：全部宗族扫一遍按城分好，同 GentrySystem.SeatedIn(次序一样)。
    // 举荐、承包以前每家公司各扫一遍全部宗族(后期四万)，一国几十家公司，一次十几到上百毫秒
    private static Dictionary<long, List<SpecificClan>> SeatedBy(IEnumerable<City> cities)
    {
        var seated = new Dictionary<long, List<SpecificClan>>();
        foreach (City city in cities)
            if (city?.data != null && !seated.ContainsKey(city.data.id)) seated[city.data.id] = new List<SpecificClan>();
        if (seated.Count == 0) return seated;
        foreach (SpecificClan clan in SpecificClanManager._specificClans)
            if (GentrySystem.IsLanded(clan) && clan.Count > 0 && seated.TryGetValue(clan.gentry_seat_city_id, out List<SpecificClan> list))
                list.Add(clan);
        return seated;
    }

    private static List<SpecificClan> Seated(Dictionary<long, List<SpecificClan>> seated, City city) =>
        city?.data != null && seated.TryGetValue(city.data.id, out List<SpecificClan> list) ? list : new List<SpecificClan>();

    // 大家族在郡望自家的作坊、商号几处(东家是本族、总部在这座城)
    public static int EstateFirms(long clanId, City city) =>
        city?.data == null ? 0 : _book.companies.Count(company => company.clan_id == clanId && !company.state && company.city_id == city.data.id);

    // 大家族拿庄园积蓄在郡望开一处自家的作坊、商号(见 GentrySystem.Estate)：钱付给本城工匠，商号挂本族名下；返回花了多少(0 = 没开成)
    public static int FoundEstate(SpecificClan clan, City city, float budget)
    {
        CompanyRealm realm = CompanyRealm.Of(city);
        if (clan == null || realm == null || !Commercial(realm)) return 0;
        FactorySite site = FactorySystem.FoundEstate(city, budget, out int cost);
        if (site == null || cost <= 0) return 0;
        EnterpriseSystem.ReturnToLocal(city, cost);
        double now = World.world.getCurWorldTime();
        var used = new HashSet<string>(_book.companies.Where(company => HostOf(company) == realm).Select(company => company.short_name));
        long seed = site.id * 7919L + city.id;
        var company = new CompanyData
        {
            id = _book.next_id++, sector = MainSector(site), culture = CultureService.GetMainCulture(city) ?? "", state = false, city_id = city.id,
            founded = now, reputation = StartReputation + 10f, form = CompanyRules.Form(CompanyRules.FormFor(realm.Era, ScaleOf(site))).id,
            clan_id = clan.id, owner = Surname(clan)
        };
        CompanyNaming.Name(company, city.GetCityName(), realm.Crowned, used, seed);
        _book.companies.Add(company);
        Index[company.id] = company;
        site.company_id = company.id;
        RelabelCity(city.id);
        EnsureOwner(company, city, founding: true);
        string text = string.Format(LM.Get("company_estate_history"), GentrySystem.JunWang(clan), city.GetCityName(), company.name);
        Note(company, text);
        realm.Record(text);
        return cost;
    }

    // 承办官办厂(官督商办，商号的年代)：没人承办的官办厂，郡望在本城、丙等以上的大家族按门第有机会接手；
    // 承办的每年从国库拿盈利的三成进庄园积蓄；不是商号的年代了、承办的不再是大家族，收回
    private static void Contracts(CompanyRealm realm, List<CompanyData> own)
    {
        bool shop = RealmForm(realm).guild;
        Kingdom core = realm.Core;
        Dictionary<long, List<SpecificClan>> seated = null;
        foreach (CompanyData company in own)
        {
            company.contract_paid = 0f;
            if (!company.state)
            {
                company.contractor_clan_id = -1L;
                continue;
            }
            SpecificClan holder = company.contractor_clan_id >= 0 ? SpecificClanManager.Get(company.contractor_clan_id) : null;
            if (company.contractor_clan_id >= 0 && (!shop || !GentrySystem.IsLanded(holder)))
            {
                if (holder != null) Note(company, string.Format(LM.Get("company_contract_ended_note"), GentrySystem.JunWang(holder)));
                company.contractor_clan_id = -1L;
                holder = null;
            }
            if (holder == null && shop)
            {
                seated ??= SeatedBy(own.Where(other => other.state).Select(Home));
                SpecificClan pick = Seated(seated, Home(company)).Where(clan => GentrySystem.Grade(clan.gentry_pedigree) <= 3)
                    .OrderByDescending(clan => clan.gentry_pedigree).FirstOrDefault();
                if (pick != null && UnityEngine.Random.value < GentryRules.ContractChance(pick.gentry_pedigree))
                {
                    company.contractor_clan_id = pick.id;
                    company.contract_since = World.world.getCurWorldTime();
                    string text = string.Format(LM.Get("company_contract_history"), company.name, GentrySystem.JunWang(pick));
                    Note(company, text);
                    realm.Record(text);
                    holder = pick;
                }
            }
            if (holder == null || core == null) continue;
            int pay = GentryRules.ContractPay(company.profit, core.GetTreasuryBalance());
            if (pay <= 0) continue;
            core.SubMoney(pay, TreasuryCategory.Other);
            holder.gentry_purse += pay;
            company.contract_paid = pay;
        }
    }

    // 这一族承办的官办厂，分成按身价折进家资(见 GentrySystem.Wealth)
    public static float ContractWealth(long clanId) => clanId < 0 ? 0f
        : _book.companies.Where(company => company.state && company.contractor_clan_id == clanId).Sum(company => Worth(company)) * GentryRules.ContractShare;

    // 抄没、抑豪强：这一族承办的官办厂一并收回
    public static void RevokeContracts(long clanId)
    {
        if (clanId < 0) return;
        foreach (CompanyData company in _book.companies)
            if (company.contractor_clan_id == clanId) company.contractor_clan_id = -1L;
    }
    private const float CommendChance = 0.25f, CommendPedigree = 55f;

    private const float GentryBranchChance = 0.1f;
    private const int GentryBranchCost = 160;

    // 这家公司眼下借给本国(连同帝国成员)的国债本金
    public static long Lent(CompanyData company)
    {
        if (company == null || HostOf(company) is not { } realm) return 0L;
        long total = 0L;
        foreach (Kingdom kingdom in Members(realm))
            foreach (StateBond bond in StateDebtSystem.Bonds(kingdom) ?? new List<StateBond>())
                if (bond.company_id == company.id) total += Math.Max(0L, bond.principal);
        return total;
    }

    // 国家废债：借给它的公司折了本，声誉受损
    public static void OnBondCut(int companyId, Kingdom debtor, long lost)
    {
        CompanyData company = ById(companyId);
        if (company == null || lost <= 0L) return;
        company.reputation = Mathf.Max(5f, company.reputation - 5f);
        Note(company, string.Format(LM.Get("company_note_bond_cut"), debtor?.GetKingdomName() ?? "", lost));
    }

    #endregion

    #region 出钱建厂

    // 每年：资本够的私企动手扩产(一国一年至多 invests_per_realm 家)
    private static void Invest(CompanyRealm realm, List<CompanyData> own, Dictionary<int, List<FactorySite>> sites)
    {
        if (!PureMapMode.Enabled) return;
        int left = K.invests_per_realm;
        List<City> cities = null;
        foreach (CompanyData company in own.Where(company => !company.state && company.capital > 0f && sites.ContainsKey(company.id))
                     .OrderByDescending(company => company.capital).ToList())
        {
            if (left <= 0) break;
            if (UnityEngine.Random.value >= K.invest_chance) continue;
            cities ??= realm.Cities.ToList();
            List<FactorySite> held = sites[company.id];
            int cost = FactorySystem.CompanyInvest(company.sector, held, cities, CompanyMoneyRules.InvestBudget(company.capital, K.invest_cover),
                K.branch_chance, out FactorySite site, out bool founded);
            if (cost <= 0 || site == null) continue;
            left--;
            City city = FactorySystem.CityOf(site);
            Release(company, city, cost, wages: true);
            if (founded)
            {
                site.company_id = company.id;
                held.Add(site);
                if (city != null) RelabelCity(city.id);
            }
            string text = string.Format(LM.Get(founded ? "company_invest_branch_history" : "company_invest_history"), company.name,
                city?.GetCityName() ?? "", CompanyNaming.SectorName(company.sector));
            Note(company, text);
            if (founded) realm.Record(text);
        }
    }

    // 城里自己扩建私营厂区时，经营它的公司出得起就由公司出(见 FactorySystem.FundSite)；出了返回 true
    public static bool FundSite(City city, FactorySite site, int cost)
    {
        if (site == null || site.state || cost <= 0 || !(Of(site) is { } company) || company.state) return false;
        if (!CompanyMoneyRules.CanFund(company.capital, cost, K.invest_cover)) return false;
        Release(company, city, cost, wages: true);
        return true;
    }

    #endregion

    #region 军需与战争

    // 每年：打仗的国家给军工行业下订单，算出下一年的军需供应
    private static void WarOrders(CompanyRealm realm, List<CompanyData> own)
    {
        foreach (CompanyData company in own) company.war_orders = 0f;
        Kingdom core = realm.Core;
        float covered = 0f;
        if (core != null && CorpsSystem.IsAtWar(core))
        {
            List<CompanyData> arms = own.Where(company => Arms.Contains(company.sector) && company.value > 0f).ToList();
            float made = arms.Sum(company => company.value);
            float soldiers = Members(realm).Sum(kingdom => CorpsSystem.Of(kingdom).Sum(corps => Mathf.Max(0f, corps.strength)));
            long purse = StateSettlementSystem.DiscretionaryBalance(core);
            int order = CompanyMoneyRules.WarOrder(made, purse, K.war_order_share, K.war_order_budget);
            if (order > 0 && soldiers > 0f)
            {
                core.SubMoney(order, TreasuryCategory.War);
                foreach (CompanyData company in arms)
                {
                    float part = order * company.value / made;
                    company.capital += part;
                    company.war_orders = part;
                    company.reputation = Mathf.Min(100f, company.reputation + 2f);
                }
                covered = CompanyMoneyRules.Munitions(order, soldiers, K.war_need_per_soldier);
            }
        }
        foreach (Kingdom kingdom in Members(realm))
            if (covered > 0f) Munitions[kingdom.id] = covered;
            else Munitions.Remove(kingdom.id);
    }

    // 政权里的国：帝国是中央连同成员，王国是它自己
    private static IEnumerable<Kingdom> Members(CompanyRealm realm)
    {
        if (realm.Empire == null) return realm.Kingdom == null ? Array.Empty<Kingdom>() : new[] { realm.Kingdom };
        return (realm.Empire.kingdoms_list ?? new List<Kingdom>()).Where(kingdom => kingdom?.data != null && !kingdom.isRekt())
            .Concat(new[] { realm.Empire.CoreKingdom }).Where(kingdom => kingdom != null).Distinct();
    }

    public static float Munition(Kingdom kingdom) =>
        kingdom != null && Munitions.TryGetValue(kingdom.id, out float covered) ? covered : 0f;

    // 军需供得足：火力、补员加成(见 FrontSystem.Firepower、CorpsSystem 补员)
    public static float MunitionsFirepower(Kingdom kingdom) => 1f + K.war_firepower * Munition(kingdom);
    public static float MunitionsReinforce(Kingdom kingdom) => 1f + K.war_reinforce * Munition(kingdom);

    // 开战(见 WarPatch.new_war)：两边各自没收对方在本国的公司
    public static void OnWarStarted(War war)
    {
        if (war == null || _book.companies.Count == 0) return;
        Empire a = war.main_attacker?.GetEmpire(), b = war.main_defender?.GetEmpire();
        if (a == null || b == null || a == b) return;
        SeizeEnemy(a, b);
        SeizeEnemy(b, a);
    }

    // 年账里补一遍(读档、独立核心没有开战事件时)：正跟控股国打仗的外资公司
    private static void SeizeEnemies(CompanyRealm realm, List<CompanyData> own)
    {
        if (realm.Empire?.CoreKingdom == null) return;
        foreach (long enemy in own.Where(company => company.foreign_empire_id >= 0).Select(company => company.foreign_empire_id).Distinct().ToList())
            if (Living(enemy) is { } foe && foe.CoreKingdom != null && realm.Empire.CoreKingdom.isEnemy(foe.CoreKingdom))
                SeizeEnemy(realm.Empire, foe);
    }

    private static void SeizeEnemy(Empire host, Empire enemy)
    {
        ConstitutionalEconomyState state = host?.data?.constitutional_economy;
        CompanyRealm realm = CompanyRealm.Of(host);
        if (state == null || realm == null || enemy == null) return;
        double now = World.world.getCurWorldTime();
        foreach (CompanyData company in _book.companies.Where(company => company.foreign_empire_id == enemy.id && !IsCharter(company) &&
                                                                          HostOf(company) == realm).ToList())
        {
            int seized = Mathf.FloorToInt(Mathf.Max(0f, company.capital));
            if (seized > 0) host.CoreKingdom.AddMoney(seized, TreasuryCategory.RecoveredFunds);
            company.capital = 0f;
            company.foreign_empire_id = -1L;
            company.foreign_company_id = 0;
            company.state_share = 0f;
            MakeState(company);
            state.seizures ??= new Dictionary<long, double>();
            state.seizures[enemy.id] = now;
            state.foreign_control?.Remove(enemy.id);
            string text = string.Format(LM.Get("company_war_seized_history"), host.GetEmpireFullName(), enemy.GetEmpireFullName(), company.name);
            Note(company, text);
            WorldOrderSystem.Record(text, host, new[] { enemy });
        }
    }

    // 改为国营、官办：厂区一并改官营，东家不再有
    private static void MakeState(CompanyData company)
    {
        company.state = true;
        company.licensed_at = -1d;
        company.group_clan_id = -1L;
        company.clan_id = -1L;
        company.owner = "";
        company.owner_person_id = -1L;
        company.owner_name = "";
        company.patron_id = -1L;
        company.patron_name = "";
        company.patron_since = -1d;
        foreach (FactorySite site in Sites(company)) site.state = true;
    }

    #endregion

    #region 东家

    // 东家其人(在世的才算)
    public static PersonalClanIdentity Owner(CompanyData company)
    {
        if (company == null || company.owner_person_id < 0) return null;
        PersonalClanIdentity person = SpecificClanManager.getPerson(company.owner_person_id);
        return person != null && person.is_alive ? person : null;
    }

    // 定东家：在世的成年族人，上一任的子女先接，实体的、年长的优先
    private static void EnsureOwner(CompanyData company, City city, bool founding)
    {
        if (company.state || IsCharter(company) || company.clan_id < 0) return;
        PersonalClanIdentity current = Owner(company);
        if (current != null && current.specific_clan_id == company.clan_id) return;
        SpecificClan clan = SpecificClanManager.Get(company.clan_id);
        if (clan == null) return;
        PersonalClanIdentity previous = company.owner_person_id >= 0 ? SpecificClanManager.getPerson(company.owner_person_id) : null;
        List<PersonalClanIdentity> living = clan.LivingPeople.Where(person => person != null && person.age >= 16 && !person.is_concubine).ToList();
        if (living.Count == 0) return;
        PersonalClanIdentity heir = (previous?.children != null
                                        ? living.Where(person => previous.children.Contains(person.id)).OrderByDescending(person => person.age).FirstOrDefault()
                                        : null) ??
                                    living.OrderBy(person => person.is_virtual ? 1 : 0).ThenByDescending(person => person.age).First();
        company.owner_person_id = heir.id;
        company.owner_name = heir.name ?? "";
        if (founding) Bio(heir, "company_bio_founded", city?.GetCityName() ?? "", company.name);
        else if (previous != null && previous.specific_clan_id == company.clan_id)
        {
            Bio(heir, "company_bio_inherited", previous.name ?? "", company.name);
            Note(company, string.Format(LM.Get("company_note_inherited"), previous.name ?? "", heir.name ?? ""));
        }
        else Bio(heir, "company_bio_took_over", company.name);
    }

    // 记进东家的生平(实体人记在人身上，虚拟族人记在族谱里)
    private static void Bio(PersonalClanIdentity person, string key, params object[] args)
    {
        if (person == null) return;
        string text = string.Format(LM.Get(key), args);
        Actor actor = person.is_virtual ? null : person._actor;
        if (actor?.data != null && !actor.isRekt() && actor.isAlive()) actor.RecordPersonalHistory(text, major: true);
        else person.RecordPersonalHistory(text, major: true);
    }

    private static Actor LivingActor(PersonalClanIdentity person)
    {
        Actor actor = person == null || person.is_virtual ? null : person._actor;
        return actor?.data != null && !actor.isRekt() && actor.isAlive() ? actor : null;
    }

    // 靠山落成换了编号(见 PersonExtras.Remap)：各公司记的靠山改记新编号，不然并回再落成一回就认不出人、提前失了靠山
    public static void RemapPatron(long previousId, long nowId)
    {
        if (previousId < 0 || previousId == nowId || _book?.companies == null) return;
        foreach (CompanyData company in _book.companies)
            if (company != null && company.patron_id == previousId) company.patron_id = nowId;
    }

    // 有靠山：攀上亲的大臣还在世、没过期，或者东家本族有人在本国中枢做官(朝中有人，见 CourtClans)
    public static bool Protected(CompanyData company)
    {
        if (company == null) return false;
        if (InCourt(company)) return true;
        if (company.patron_id < 0) return false;
        if (company.patron_since >= 0d && Date.getYearsSince(company.patron_since) >= K.patron_years) return false;
        // 靠山按人认(纯净地图下官员多半没有实体，并回人口不是失势，见 CourtBodies)
        PersonView patron = PersonView.Of(company.patron_id, -1L);
        return patron.Exists && patron.Alive;
    }

    // 东家本族有人在本国中枢做官
    public static bool InCourt(CompanyData company) =>
        company != null && company.clan_id >= 0 && !company.state && HostOf(company)?.Empire is { } empire && CourtClans(empire).Contains(company.clan_id);

    // 各帝国中枢在任官员的宗族(一年一更)
    private static readonly Dictionary<long, (int year, HashSet<long> clans)> CourtCache = new();

    public static HashSet<long> CourtClans(Empire empire)
    {
        int year = Date.getCurrentYear();
        if (empire?.data == null) return new HashSet<long>();
        if (CourtCache.TryGetValue(empire.data.id, out var cached) && cached.year == year) return cached.clans;
        var clans = new HashSet<long>();
        try
        {
            // 任上的人按人认(纯净地图下官员、城主多是纯数据人，GetActor 认不出，见 OfficeObject.GetHolder)
            foreach (OfficeObject office in empire.data.centerOffice?.GetAllOffices(empire) ?? new List<OfficeObject>())
            {
                PersonView holder = office != null ? office.GetHolder() : default;
                if (holder.Alive && FactionPeople.ClanOf(holder) is { } clan) clans.Add(clan.id);
            }
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][公司] 中枢官员宗族统计失败: {exception.Message}");
        }
        if (CourtCache.Count > 512) CourtCache.Clear();
        CourtCache[empire.data.id] = (year, clans);
        return clans;
    }

    // 君主按人认(纯数据君主没有实体，见 KingdomRulers)
    private static PersonView Ruler(CompanyRealm realm) =>
        realm.Empire != null ? RepublicSystem.IsRepublic(realm.Empire) ? default : realm.Empire.EmperorPerson : realm.Kingdom.RulerPerson();

    // 每年(商号的年代)：捐纳助饷
    private static void Donations(CompanyRealm realm, List<CompanyData> own, double now)
    {
        Kingdom core = realm.Core;
        if (core == null || !RealmForm(realm).guild) return;
        bool strained = core.GetTreasuryBalance() < TreasurySystem.SafetyReserve(core) || CorpsSystem.IsAtWar(core);
        if (!strained || UnityEngine.Random.value >= K.donate_chance) return;
        CompanyData giver = own.Where(company => !company.state && company.foreign_empire_id < 0 && company.capital >= K.donate_min &&
                                                 (company.donated_at < 0d || Date.getYearsSince(company.donated_at) >= K.donate_years))
            .OrderByDescending(company => company.capital).FirstOrDefault();
        if (giver != null) Donate(realm, giver, now);
    }

    // 捐纳助饷(界面按钮也走这里)：捐出资本的几成进国库，东家补中枢空着的官，补不上的得虚衔
    public static string Donate(CompanyData company)
    {
        CompanyRealm realm = HostOf(company);
        if (company == null || realm?.Core == null || company.state || IsCharter(company) || company.foreign_empire_id >= 0)
            return "diplomacy_reason_invalid";
        if (company.capital < K.donate_min) return "company_donate_poor";
        Donate(realm, company, World.world.getCurWorldTime());
        return null;
    }

    private static void Donate(CompanyRealm realm, CompanyData company, double now)
    {
        int gift = Mathf.FloorToInt(Mathf.Max(0f, company.capital) * K.donate_share);
        if (gift <= 0) return;
        company.capital -= gift;
        company.donated_at = now;
        company.reputation = Mathf.Min(100f, company.reputation + 5f);
        realm.Core.AddMoney(gift, TreasuryCategory.Other);
        PersonalClanIdentity owner = Owner(company);
        string office = GrantOffice(realm, LivingActor(owner));
        string who = owner?.name ?? company.owner_name;
        string text = office != null
            ? string.Format(LM.Get("company_donated_office_history"), company.name, who, gift, office)
            : string.Format(LM.Get("company_donated_history"), company.name, who, gift);
        Note(company, text);
        realm.Record(text);
        Bio(owner, office != null ? "company_bio_donated_office" : "company_bio_donated", gift, office ?? "");
    }

    // 中枢空着的官补给这位东家(同卖官鬻爵，见 PrivyPurse.SellOffice)：返回官名，补不上返回空
    private static string GrantOffice(CompanyRealm realm, Actor actor)
    {
        Empire empire = realm.Empire;
        if (empire == null || actor == null || !actor.isAdult()) return null;
        try
        {
            foreach (var (_, office) in PrivyPurse.VacantOffices(empire))
            {
                if (office == null || !office.Accepts(actor)) continue;
                office.SetActor(actor);
                if (office.GetActor() != actor) continue;
                empire.CoreKingdom?.AddCorruptionRate(0.01d);
                return office.GetName();
            }
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][公司] 捐纳授官失败: {exception.Message}");
        }
        return null;
    }

    // 每年(商号的年代)：国库亏空、欠饷时有机会抄没巨商
    private static void Confiscations(CompanyRealm realm, List<CompanyData> own)
    {
        Kingdom core = realm.Core;
        if (core == null || !RealmForm(realm).guild) return;
        if (core.GetTreasuryBalance() > 0L && !CityStabilitySystem.HasArrears(core)) return;
        PersonView ruler = Ruler(realm);
        float chance = K.confiscate_chance * (RulerQualitySystem.IsBad(ruler) ? 2f : 1f);
        if (UnityEngine.Random.value >= chance) return;
        CompanyData target = own.Where(company => !company.state && company.foreign_empire_id < 0 && company.capital > 0f && !Protected(company))
            .OrderByDescending(company => company.capital).FirstOrDefault();
        if (target != null) Confiscate(realm, target, ruler, own);
    }

    // 收归宗族(AI 执政用，2026-12-20 群友"夺民间的商号…壮大宗族")：家资不动，东家换成君主本家一人；条件同抄没。
    // 原东家家道受挫、记仇，别的商号人人自危，跟抄没一样；只是钱不进国库，落在宗室手里
    public static string Annex(CompanyData company, SpecificClan clan, PersonalClanIdentity owner, PersonView ruler)
    {
        CompanyRealm realm = HostOf(company);
        if (company == null || clan == null || owner == null || realm?.Core == null || company.state || IsCharter(company) || company.foreign_empire_id >= 0 || company.clan_id == clan.id)
            return "diplomacy_reason_invalid";
        if (!CompanyRules.FormOf(company).guild) return "company_confiscate_era";
        if (Protected(company)) return "company_confiscate_patron";
        PersonalClanIdentity former = Owner(company);
        string who = former?.name ?? company.owner_name;
        GentrySystem.OnFortuneSeized(company.clan_id, company.name, Mathf.FloorToInt(Mathf.Max(0f, company.capital)));
        Bio(former, "company_bio_annexed", company.name, owner.name);
        if (LivingActor(former) is { } victim && ruler.Alive) PersonalTieSystem.MakeRivals(PersonView.Of(victim), ruler, "confiscated");
        company.clan_id = clan.id;
        company.group_clan_id = -1L;
        company.owner = Surname(clan);
        company.owner_person_id = owner.id;
        company.owner_name = owner.name;
        string text = string.Format(LM.Get("company_annexed_history"), realm.Name, company.name, who, owner.name);
        Note(company, text);
        realm.Record(text);
        foreach (CompanyData other in _book.companies.Where(other => other != company && !other.state && !IsCharter(other) && HostOf(other) == realm))
            other.reputation = Mathf.Max(5f, other.reputation - K.confiscate_fear);
        return null;
    }

    // 抄没(界面按钮也走这里)：只有商号的年代、本国的私家商号；有靠山的抄不得
    public static string Confiscate(CompanyData company)
    {
        CompanyRealm realm = HostOf(company);
        if (company == null || realm?.Core == null || company.state || IsCharter(company) || company.foreign_empire_id >= 0)
            return "diplomacy_reason_invalid";
        if (!CompanyRules.FormOf(company).guild) return "company_confiscate_era";
        if (Protected(company)) return "company_confiscate_patron";
        Confiscate(realm, company, Ruler(realm), _book.companies.Where(other => !IsCharter(other) && HostOf(other) == realm).ToList());
        return null;
    }

    private static void Confiscate(CompanyRealm realm, CompanyData company, PersonView ruler, List<CompanyData> own)
    {
        int seized = Mathf.FloorToInt(Mathf.Max(0f, company.capital));
        // 东家本族是大家族的，门第受挫(见 GentrySystem.OnFortuneSeized)
        GentrySystem.OnFortuneSeized(company.clan_id, company.name, seized);
        if (seized > 0) realm.Core.AddMoney(seized, TreasuryCategory.RecoveredFunds);
        PersonalClanIdentity owner = Owner(company);
        string who = owner?.name ?? company.owner_name;
        string text = string.Format(LM.Get("company_confiscated_history"), realm.Name, company.name, who, seized);
        Bio(owner, "company_bio_confiscated", company.name, seized);
        if (LivingActor(owner) is { } victim && ruler.Alive)
            PersonalTieSystem.MakeRivals(PersonView.Of(victim), ruler, "confiscated");
        company.capital = 0f;
        company.reputation = 10f;
        company.listed = false;
        MakeState(company);
        Note(company, text);
        realm.Record(text);
        // 别的商号人人自危
        foreach (CompanyData other in own)
            if (other != company && !other.state) other.reputation = Mathf.Max(5f, other.reputation - K.confiscate_fear);
    }

    // 每年(帝国)：最富的几家攀亲朝中大臣
    private static void Matches(CompanyRealm realm, List<CompanyData> own, double now)
    {
        Empire empire = realm.Empire;
        if (empire?.CoreKingdom == null || UnityEngine.Random.value >= K.marry_chance) return;
        CompanyData family = own.Where(company => !company.state && company.foreign_empire_id < 0 && company.clan_id >= 0 && !Protected(company))
            .OrderByDescending(Worth).Take(3).OrderBy(_ => UnityEngine.Random.value).FirstOrDefault();
        SpecificClan clan = family == null ? null : SpecificClanManager.Get(family.clan_id);
        if (clan == null) return;
        List<OfficeObject> offices = empire.data?.centerOffice?.GetAllOffices(empire);
        if (offices == null) return;
        // 新郎池按人认(纯净地图下中枢大臣多是没有实体的纯数据人，以前只认地图上的实体，基本挑不出人)
        foreach (PersonView suitor in offices.Where(office => office != null).Select(office => office.GetHolder())
                     .Where(person => person.Alive && person.Adult && person.Male && person.Identity?._specificClan?.id != clan.id &&
                                      (person.Body == null || person.Body.GetSpecificClan()?.id != clan.id))
                     .OrderBy(_ => UnityEngine.Random.value).Take(4).ToList())
        {
            if (suitor.Body == null)
            {
                if (WedByPerson(realm, family, clan, suitor, now)) return;
                continue;
            }
            Actor groom = suitor.Body;
            PersonalClanIdentity head = groom.GetPersonalIdentity();
            if (head == null || !head.IsFreeToMarry(-2L)) continue;
            PersonalClanIdentity candidate = clan.LivingPeople.FirstOrDefault(person => person.sex == ActorSex.Female && person.age >= 16 &&
                                                                                       person.age <= 30 && !person.is_concubine &&
                                                                                       person.IsFreeToMarry(-2L));
            if (candidate == null) return;
            // 新郎是在任的大臣(地图上的实体)，按族谱结亲(VirtualGenealogySystem.Wed，两边都没有实体才用)用不上：
            // 近亲按族谱先判，免得落成了又结不成；新娘是虚拟族人的这才落成复核，亲事没成的当场并回人口(2026-12-01 第 5 期)
            if (KinshipRules.AreCloseKin(candidate, head)) continue;
            Actor bride = PersonRef.Take(candidate, actor => actor?.data != null && !actor.isRekt() && actor.isAlive() &&
                                                             !KinshipRules.AreCloseKin(actor, groom), out bool fresh);
            if (bride == null) continue;
            // 鳏居的先清掉已故正室的记录(同 GentrySystem.Wed)
            if (head.hasLover() && head.IsFreeToMarry(-2L)) head.lover = (-1L, -1L);
            head.setLover(bride);
            if (!head.hasLover())
            {
                PersonRef.Release(bride, fresh);
                continue;
            }
            groom.setLover(bride);
            bride.setLover(groom);
            // 新娘是城主(纯净地图下落成的纯数据城主也认，见 CityLeaders)：先卸城主之位
            CityLeaders.CityOf(bride)?.removeLeader();
            if (groom.kingdom != null && bride.kingdom != groom.kingdom) bride.joinKingdom(groom.kingdom);
            if (groom.city != null && bride.city != groom.city) bride.joinCity(groom.city);
            family.patron_id = groom.data.id;
            family.patron_name = groom.getName();
            family.patron_since = now;
            PersonalClanIdentity owner = Owner(family);
            string text = string.Format(LM.Get("company_married_history"), family.name, owner?.name ?? family.owner_name, bride.getName(),
                groom.getName());
            Note(family, text);
            realm.Record(text);
            Bio(owner, "company_bio_married", bride.getName(), groom.getName());
            if (LivingActor(owner) is { } merchant) PersonalTieSystem.MakePatron(merchant, groom, "marriage");
            return;
        }
    }

    // 新郎是没有实体的大臣(纯净地图)：按族谱结亲(VirtualGenealogySystem.Wed)，谁都不落成；新娘有实体的照样按族谱记。
    // 新娘是城主的先卸城主之位，族谱记的城改到新郎所在的城(有实体的入城)。结成了返回真
    private static bool WedByPerson(CompanyRealm realm, CompanyData family, SpecificClan clan, PersonView groom, double now)
    {
        PersonalClanIdentity head = groom.Identity;
        if (head == null || !head.IsFreeToMarry(-2L)) return false;
        PersonalClanIdentity candidate = clan.LivingPeople.FirstOrDefault(person => person.sex == ActorSex.Female && person.age >= 16 &&
                                                                                   person.age <= 30 && !person.is_concubine &&
                                                                                   person.IsFreeToMarry(-2L));
        if (candidate == null || KinshipRules.AreCloseKin(candidate, head)) return false;
        // 鳏居的先清掉已故正室的记录(同 GentrySystem.Wed)
        if (head.hasLover() && head.IsFreeToMarry(-2L)) head.lover = (-1L, -1L);
        if (!VirtualGenealogySystem.Wed(head, candidate)) return false;
        PersonView bride = PersonView.Of(candidate);
        CityLeaders.CityOf(bride)?.removeLeader();
        City home = groom.City;
        if (home != null) bride.MoveTo(home);
        family.patron_id = groom.Id;
        family.patron_name = groom.Name;
        family.patron_since = now;
        PersonalClanIdentity owner = Owner(family);
        string text = string.Format(LM.Get("company_married_history"), family.name, owner?.name ?? family.owner_name, bride.Name, groom.Name);
        Note(family, text);
        realm.Record(text);
        Bio(owner, "company_bio_married", bride.Name, groom.Name);
        if (owner != null) PersonalTieSystem.MakePatron(PersonView.Of(owner), groom, "marriage");
        return true;
    }

    #endregion

    // 年账里的这一段(见 Update)：东家、商税分红、出钱建厂、军需订单、没收敌产、捐纳、抄没、攀亲
    private static void Capital(CompanyRealm realm, List<CompanyData> own, Dictionary<int, List<FactorySite>> sites, double now)
    {
        try
        {
            foreach (CompanyData company in own) EnsureOwner(company, Home(company), founding: false);
            Invest(realm, own, sites);
            WarOrders(realm, own);
            SeizeEnemies(realm, own);
            Donations(realm, own, now);
            ShopBranches(realm, own, now);
            Commendations(realm, own);
            Contracts(realm, own);
            Confiscations(realm, own);
            Matches(realm, own, now);
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][公司] {realm.Name} 资金与东家结算失败: {exception.Message}");
        }
    }
}
