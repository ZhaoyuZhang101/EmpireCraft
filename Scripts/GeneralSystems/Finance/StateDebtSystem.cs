using System;
using System.Collections.Generic;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 国债(无小人模式；参考维多利亚3“有偿债能力的借贷”)：
//   借：国库不到安全储备的四分之一，或正对一般地方限额拨款(FiscalBudgetPlanner)时，向本国各城百姓的民间现金借钱——
//       只借每户日用底线以上的部分，每城最多借出一半；借款不超过缺口，总债务不超过年经常收入的 2 倍
//       (举债看的年收不算城库余钱上缴这类一次性划拨，账目不满一年保守折年，见 BorrowingIncome)。
//       没掌握“数学”的文明不会举债；一年内违约过的，没人肯借。借来的是真钱(百姓现金 → 国库)，记“举债所得”，不算经常收入。
//   息：年利率 4%，未掌握“银行”+3%，正统越低越贵(最多 +4%)，有欠饷 +2%，限 3%~12%；每月付给债权城的民间现金。
//       付不起就把利息滚进本金，记一次违约。
//   废债：债务超过年经常收入的 3 倍(多是利息滚进本金滚出来的)，各笔按比例削到合计 1 年收入，记一次违约。
//       以前没有这一步，旧档里有欠到几万亿、每月把国库全付了利息的国家
//   还：国库宽裕(可用资金为正)且没有限额拨款时，先还最早的一笔，最多拿出可用资金的一半。工业国打仗期间不还(战时公债)。
//   战时公债：工业国打仗时，还能借的钱按两年摊进军费预算，兵多养了、花超的照上面借进国库(见 WarBondBudget)。
//   债权城被毁：这笔债无人可还，作废并记违约。城易主仍照付(债权人是那里的百姓)。
//   公司也借(用户 2026-11-29 公司"交税与借贷")：本国私企资本的几成同百姓的闲钱一起算、一起借，利息本金还进公司；
//   公司没了的那笔作废、记违约；废债时一起按比例折(见 CompanySystem.Lenders)。
//   正统：债务超过年经常收入、或一年内违约过，都损正统(见 MonarchyLegitimacy)。
//   近代金融(用户 2026-12-20 "金融体系央行")：帝国本国的年息另加信用、金本位、央行利率那一截；百姓借不够时向外国借(外债，
//   利息还给对方国库)；还差的，信用货币的央行垫钱(印钞，推高通胀)；废债、拖欠利息扣信用(见 MonetarySystem)。
public static class StateDebtSystem
{
    private const int CashReservePerHousehold = 2;
    private const int MinimumLoan = 10;
    private static double _lastScan = -1d;

    private static bool Active => CityPopulationSystem.AbstractPopulationEnabled;

    public static List<StateBond> Bonds(Kingdom kingdom) => kingdom?.data == null ? null : kingdom.GetOrCreate().state_bonds;

    public static long Outstanding(Kingdom kingdom)
    {
        long total = 0L;
        List<StateBond> bonds = Bonds(kingdom);
        if (bonds != null) foreach (StateBond bond in bonds) total += Math.Max(0L, bond.principal);
        return total;
    }

    public static float AverageRate(Kingdom kingdom)
    {
        double weighted = 0d, total = 0d;
        List<StateBond> bonds = Bonds(kingdom);
        if (bonds != null)
            foreach (StateBond bond in bonds) { weighted += bond.principal * (double)bond.rate; total += bond.principal; }
        return total > 0d ? (float)(weighted / total) : 0f;
    }

    // 年经常收入(近十二个月的税款、央地拨款、贡金、公共贸易、官营产业)。账目不满一年时按月账保守折年(见 StateDebtRules.Annualize)：
    // 以前 合计 × 12 / 月数，新立的国家头一两个月城库余钱上缴之类的大笔进账被放大成十几倍的年收，凭它借满两年收入的债，
    // 几个月后年收回落，又月月废债重组(玩家日志 2026-10-20 自由城市年收 29→7→2→0)。满一年的照旧按合计
    public static long AnnualStableIncome(Kingdom kingdom) => AnnualIncome(kingdom, recurringOnly: false);

    // 举债看的年收：再去掉一次性划拨——央地拨款里只算记明是税款分成的，城库余钱上缴、城毁交回国库这类不算
    // (官营产业利润经城库分成上来的那份没有记明来源，也不算，宁可少借)
    public static long BorrowingIncome(Kingdom kingdom) => AnnualIncome(kingdom, recurringOnly: true);

    private static long AnnualIncome(Kingdom kingdom, bool recurringOnly)
    {
        TreasuryReport report = TreasurySystem.Report(kingdom);
        if (report == null || report.months <= 0) return 0L;
        if (report.months >= 12 && !recurringOnly) return report.stable_income;
        // Report 已按十二个月修剪过账目
        List<TreasuryPeriod> periods = kingdom.GetOrCreate().treasury?.periods;
        var monthly = new List<long>();
        if (periods != null)
            foreach (TreasuryPeriod period in periods)
                if (period != null) monthly.Add(StableIncomeOf(period, recurringOnly));
        return StateDebtRules.Annualize(monthly, report.months);
    }

    private static long StableIncomeOf(TreasuryPeriod period, bool recurringOnly)
    {
        if (period.income == null) return 0L;
        long total = 0L;
        foreach (KeyValuePair<string, long> pair in period.income)
        {
            if (!TreasuryRules.StableIncomeKey(pair.Key)) continue;
            long value = Math.Max(0L, pair.Value);
            if (recurringOnly && pair.Key == nameof(TreasuryCategory.InternalTransfer))
            {
                long shared = 0L;
                if (period.tax_transfer_income != null)
                    foreach (long amount in period.tax_transfer_income.Values) shared += Math.Max(0L, amount);
                value = Math.Min(value, shared);
            }
            total += value;
        }
        return total;
    }

    public static bool DefaultedRecently(Kingdom kingdom)
    {
        double at = kingdom?.data == null ? -1d : kingdom.GetOrCreate().state_debt_default_at;
        return at >= 0d && Date.getYearsSince(at) < 1;
    }

    // 每月一次(挂在 CityPatch 的世界扫描轮转上)
    public static void TryMonthlyScan()
    {
        if (World.world?.kingdoms == null || ModClass.IS_CLEAR) return;
        double now = World.world.getCurWorldTime();
        if (_lastScan >= 0d && now >= _lastScan && Date.getMonthsSince(_lastScan) < 1) return;
        _lastScan = now;
        // 逐国分帧做(以前月初那一帧做完，单次峰值近三百毫秒)；下个月到了还没做完的先补完(见 YearlySlices.Start)
        Monthly.StartEach(() => new List<Kingdom>(World.world.kingdoms), kingdom =>
        {
            if (kingdom == null || kingdom.isRekt() || !TreasurySystem.Enabled(kingdom)) return;
            try
            {
                Service(kingdom);
                if (Active) TryBorrow(kingdom);
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][国债] {kingdom.name} 结算失败: {exception.Message}");
            }
        }, batch: 12);
    }

    private static readonly YearlySlices Monthly = new("年度扫描·国债·分帧");

    private static float RateFor(Kingdom kingdom) => Mathf.Clamp(StateDebtRules.AnnualRate(
        TechnologySystem.HasTech(TechnologySystem.GetCultureOf(kingdom), "banking"),
        kingdom.GetEmpire()?.Legitimacy ?? 50, CityStabilitySystem.HasArrears(kingdom)) + MonetarySystem.BondPremium(kingdom), 0.01f, 0.25f);

    private static bool CanBorrow(Kingdom kingdom) =>
        TechnologySystem.HasTech(TechnologySystem.GetCultureOf(kingdom), "mathematics") && !DefaultedRecently(kingdom) &&
        !TransmigrantSystem.IssuesScrip(kingdom);

    // 战时公债(用户 2026-11-28 选"加战时公债")：工业国(见 CorpsSystem.TotalWar)打仗时，还能借的钱(举债上限余额与百姓
    // 借得出的取小)按 WarBondYears 年摊进每年的军费预算(见 CorpsSystem.BudgetFactor)，每月照这个数借进国库(见 TryBorrow)，
    // 总体战期间不提前还本(见 Service)。债越借越满，这一份就越来越少；违约过、不会举债的一文没有。
    // 帝国由中央替全帝国发(见 BondRealm)：额度按中央连同听调遣成员的收入合算、向全帝国百姓借，借来的钱经中央余钱替各省发饷
    // (见 CorpsSystem.PayUpkeep)；听调遣的成员不另发。以前国债各借各的：日本的税几乎全进中央，中央只直辖两城、百姓借不出几个钱，
    // 九州、畿内这些行政区收入少、平日赤字早借满了，公债一文借不到，各行政区军费系数仍只有两成多，中央国库却闲着八千多
    public const double WarBondYears = 2d;
    private static readonly Dictionary<long, (double at, long amount)> LendableCache = new();

    public static double WarBondBudget(Kingdom kingdom)
    {
        if (!Active || kingdom?.data == null || kingdom.isRekt() || !CanBorrow(kingdom)) return 0d;
        float total = CorpsSystem.TotalWar(kingdom);
        if (total <= 0f || ObeysBondIssuer(kingdom)) return 0d;
        return WarBondRoom(kingdom) * (double)total / WarBondYears;
    }

    private static long WarBondRoom(Kingdom kingdom)
    {
        List<Kingdom> realm = BondRealm(kingdom);
        long income = 0L, outstanding = 0L;
        foreach (Kingdom member in realm)
        {
            income += BorrowingIncome(member);
            outstanding += Outstanding(member);
        }
        return Math.Min(StateDebtRules.BorrowRoom(income, outstanding), LendableOf(kingdom, realm));
    }

    private static bool InTotalWar(Kingdom kingdom) => CorpsSystem.IsAtWar(kingdom) && CorpsSystem.TotalWar(kingdom) > 0f;

    // 替全帝国发债、算债的那一方：帝国中央连同听调遣、国库开着的成员；不是帝国中央的只有自己
    private static List<Kingdom> BondRealm(Kingdom kingdom)
    {
        var realm = new List<Kingdom> { kingdom };
        var empire = kingdom.GetEmpire();
        if (empire?.CoreKingdom != kingdom || empire.kingdoms_list == null) return realm;
        foreach (Kingdom member in empire.kingdoms_list)
            if (member?.data != null && !member.isRekt() && member != kingdom && TreasurySystem.Enabled(member) &&
                GamePatches.EmpirePeacePatch.Obeys(empire, member)) realm.Add(member);
        return realm;
    }

    // 听调遣的帝国成员，中央在打总体战：公债由中央发
    private static bool ObeysBondIssuer(Kingdom kingdom)
    {
        var empire = kingdom.GetEmpire();
        Kingdom core = empire?.CoreKingdom;
        return core != null && core != kingdom && core.data != null && !core.isRekt() && TreasurySystem.Enabled(core) &&
               CorpsSystem.TotalWar(core) > 0f && GamePatches.EmpirePeacePatch.Obeys(empire, kingdom);
    }

    // 百姓借得出多少(每月算一次)
    private static long LendableOf(Kingdom kingdom, List<Kingdom> realm)
    {
        double now = World.world.getCurWorldTime();
        if (LendableCache.TryGetValue(kingdom.data.id, out var cached) && now >= cached.at && Date.getMonthsSince(cached.at) < 1)
            return cached.amount;
        long total = 0L;
        foreach (Kingdom member in realm)
            foreach (City city in member.cities ?? new List<City>())
                if (city?.data != null && !city.isRekt()) total += CityLendable(city);
        foreach (var (_, amount) in CompanySystem.Lenders(realm)) total += amount;
        if (LendableCache.Count > 2048) LendableCache.Clear();
        LendableCache[kingdom.data.id] = (now, total);
        return total;
    }

    // 一座城可借：民间现金超出每户底线部分的一半，加投资池的一半(民间投资池也可以买国债，参考维多利亚3)
    private static long CityLendable(City city)
    {
        CityPopulationData data = CityPopulationSystem.Get(city);
        return StateDebtRules.Lendable(EnterpriseSystem.Cash(data),
            (long)CityPopulationSystem.BackgroundHouseholds(city) * CashReservePerHousehold,
            (long)Math.Max(0f, data?.investment_pool ?? 0f));
    }

    private static void TryBorrow(Kingdom kingdom)
    {
        bool can = CanBorrow(kingdom);
        if (!can && !MonetarySystem.CanPrint(kingdom)) return;
        long need = StateDebtRules.BorrowNeed(kingdom.GetTreasuryBalance(), TreasurySystem.SafetyReserve(kingdom),
            FiscalBudgetPlanner.NormalRatio(kingdom) < 0.999d);
        // 战时公债：总体战中每月按军费里摊的那份借(见 WarBondBudget)，额度、借主按全帝国算
        double bond = can && InTotalWar(kingdom) ? WarBondBudget(kingdom) : 0d;
        if (bond > 0d) need = Math.Max(need, (long)(bond / 12d));
        if (need <= 0L) return;
        long borrowed = 0L;
        if (can)
        {
            List<Kingdom> realm = bond > 0d ? BondRealm(kingdom) : new List<Kingdom> { kingdom };
            long room = bond > 0d ? WarBondRoom(kingdom) : StateDebtRules.BorrowRoom(BorrowingIncome(kingdom), Outstanding(kingdom));
            long target = Math.Min(need, room);
            if (target >= MinimumLoan)
            {
                borrowed = BorrowFromPeople(kingdom, realm, target);
                if (borrowed < target) borrowed += BorrowAbroad(kingdom, target - borrowed);
            }
        }
        // 还差的：信用货币的央行垫钱(印钞，见 MonetarySystem.Print)
        long rest = need - borrowed;
        if (rest < MinimumLoan) return;
        long printed = MonetarySystem.Print(kingdom, rest);
        if (printed <= 0L) return;
        AddKingdomMoney(kingdom, printed, TreasuryCategory.Seigniorage);
        FiscalDiagnostics.Count("央行垫款");
    }

    // 外债：百姓借不够时向外国借(见 MonetarySystem.ForeignLender)，利息、本金还进对方国库
    private static long BorrowAbroad(Kingdom kingdom, long want)
    {
        if (want < MinimumLoan) return 0L;
        (Kingdom lender, long amount) = MonetarySystem.ForeignLender(kingdom, want);
        if (lender == null || amount < MinimumLoan) return 0L;
        int take = (int)Math.Min(int.MaxValue, amount);
        lender.SubMoney(take, TreasuryCategory.Lending);
        var bonds = kingdom.GetOrCreate().state_bonds ??= new List<StateBond>();
        float rate = MonetarySystem.ForeignRate(RateFor(kingdom));
        StateBond existing = bonds.Find(bond => bond.lender_kingdom_id == lender.id);
        if (existing != null)
        {
            existing.rate = StateDebtRules.MergedRate(existing.principal, existing.rate, take, rate);
            existing.principal += take;
        }
        else bonds.Add(new StateBond { lender_kingdom_id = lender.id, principal = take, rate = rate, since = World.world.getCurWorldTime() });
        AddKingdomMoney(kingdom, take, TreasuryCategory.Borrowing);
        FiscalDiagnostics.Count("借外债");
        return take;
    }

    // 向本国百姓与公司借，返回借到多少
    private static long BorrowFromPeople(Kingdom kingdom, List<Kingdom> realm, long target)
    {
        // 各城可借：民间现金超出每户底线部分的一半
        var lenders = new List<(City city, long amount)>();
        long lendable = 0L;
        foreach (Kingdom member in realm)
            foreach (City city in member.cities ?? new List<City>())
            {
                if (city?.data == null || city.isRekt()) continue;
                long amount = CityLendable(city);
                if (amount <= 0L) continue;
                lenders.Add((city, amount));
                lendable += amount;
            }
        // 本国的公司(资本的几成，见 CompanySystem.Lenders)
        List<(CompanyData company, long amount)> firms = CompanySystem.Lenders(realm);
        foreach (var (_, amount) in firms) lendable += amount;
        if (lendable < MinimumLoan) return 0L;
        double share = Math.Min(1d, target / (double)lendable);
        float rate = RateFor(kingdom);
        long borrowed = 0L;
        var bonds = kingdom.GetOrCreate().state_bonds ??= new List<StateBond>();
        foreach ((City city, long amount) in lenders)
        {
            long take = (long)Math.Floor(amount * share);
            if (take <= 0L) continue;
            CityPopulationData data = CityPopulationSystem.Get(city);
            if (data == null) continue;
            // 先借投资池，再借现金
            long fromPool = (long)Math.Min(take, Math.Floor(Math.Max(0f, data.investment_pool)));
            long fromCash = take - fromPool;
            if (fromCash > EnterpriseSystem.Cash(data)) continue;
            data.investment_pool -= fromPool;
            EnterpriseSystem.TakeCash(data, fromCash);
            // 同一座城只记一笔：新借的并进去，利率按金额加权
            StateBond existing = bonds.Find(bond => bond.city_id == city.data.id);
            if (existing != null)
            {
                existing.rate = StateDebtRules.MergedRate(existing.principal, existing.rate, take, rate);
                existing.principal += take;
            }
            else bonds.Add(new StateBond { city_id = city.data.id, principal = take, rate = rate, since = World.world.getCurWorldTime() });
            borrowed += take;
        }
        foreach ((CompanyData company, long amount) in firms)
        {
            long take = (long)Math.Floor(amount * share);
            if (take <= 0L || company.capital < take) continue;
            company.capital -= take;
            StateBond existing = bonds.Find(bond => bond.company_id == company.id);
            if (existing != null)
            {
                existing.rate = StateDebtRules.MergedRate(existing.principal, existing.rate, take, rate);
                existing.principal += take;
            }
            else bonds.Add(new StateBond { city_id = company.city_id, company_id = company.id, principal = take, rate = rate,
                since = World.world.getCurWorldTime() });
            borrowed += take;
        }
        if (borrowed <= 0L) return 0L;
        AddKingdomMoney(kingdom, borrowed, TreasuryCategory.Borrowing);
        // 向百姓举债是例行的事，不报世界提示(国债见国家窗口)
        FiscalDiagnostics.Count("国家举债");
        return borrowed;
    }

    private static void Service(Kingdom kingdom)
    {
        List<StateBond> bonds = Bonds(kingdom);
        if (bonds == null || bonds.Count == 0) return;
        // 先勾掉债主已经不在的，再看还不还得起，免得拿没人讨的旧债去折别家的
        bool defaulted = DropDead(bonds);
        defaulted |= Restructure(kingdom, bonds);
        bool missed = false;
        for (int i = bonds.Count - 1; i >= 0; i--)
        {
            StateBond bond = bonds[i];
            // 外债：利息付进对方国库
            if (bond.lender_kingdom_id >= 0L)
            {
                Kingdom abroad = World.world.kingdoms.get(bond.lender_kingdom_id);
                double accrued = bond.interest_carry;
                int owe = StateDebtRules.MonthlyInterest(bond.principal, bond.rate, ref accrued);
                bond.interest_carry = accrued;
                if (owe <= 0) continue;
                int sent = (int)Math.Min(owe, Math.Max(0L, kingdom.GetTreasuryBalance()));
                if (sent > 0)
                {
                    kingdom.SubMoney(sent, TreasuryCategory.DebtInterest);
                    abroad.AddMoney(sent, TreasuryCategory.LoanReturns);
                }
                if (sent < owe)
                {
                    bond.principal += owe - sent;
                    defaulted = missed = true;
                }
                continue;
            }
            // 借主是公司：利息还进公司
            if (bond.company_id > 0)
            {
                CompanyData lender = CompanySystem.ById(bond.company_id);
                double owed = bond.interest_carry;
                int interest = StateDebtRules.MonthlyInterest(bond.principal, bond.rate, ref owed);
                bond.interest_carry = owed;
                if (interest <= 0) continue;
                int given = (int)Math.Min(interest, Math.Max(0L, kingdom.GetTreasuryBalance()));
                if (given > 0)
                {
                    kingdom.SubMoney(given, TreasuryCategory.DebtInterest);
                    lender.capital += given;
                }
                if (given < interest)
                {
                    bond.principal += interest - given;
                    defaulted = missed = true;
                }
                continue;
            }
            City creditor = World.world.cities.get(bond.city_id);
            double carry = bond.interest_carry;
            int due = StateDebtRules.MonthlyInterest(bond.principal, bond.rate, ref carry);
            bond.interest_carry = carry;
            if (due <= 0) continue;
            int paid = (int)Math.Min(due, Math.Max(0L, kingdom.GetTreasuryBalance()));
            if (paid > 0)
            {
                kingdom.SubMoney(paid, TreasuryCategory.DebtInterest);
                EnterpriseSystem.CashIn(CityPopulationSystem.Get(creditor), paid);
            }
            if (paid < due)
            {
                bond.principal += due - paid;
                defaulted = missed = true;
            }
        }
        if (missed) MonetarySystem.OnMissedPayment(kingdom);
        if (defaulted)
        {
            FiscalDiagnostics.Count("国债违约");
            kingdom.GetOrCreate().state_debt_default_at = World.world.getCurWorldTime();
            return;
        }
        // 宽裕时还本：最早的一笔先还，最多拿出可用资金的一半。总体战期间不还(战时公债，见 WarBondBudget)
        if (FiscalBudgetPlanner.NormalRatio(kingdom) < 0.999d || InTotalWar(kingdom)) return;
        Repay(kingdom, bonds, StateSettlementSystem.DiscretionaryBalance(kingdom) / 2);
    }

    // 债主还在不在：外国、公司、债权城
    private static bool CreditorAlive(StateBond bond)
    {
        if (bond.lender_kingdom_id >= 0L)
            return World.world.kingdoms.get(bond.lender_kingdom_id) is { data: not null } abroad && !abroad.isRekt();
        if (bond.company_id > 0) return CompanySystem.ById(bond.company_id) != null;
        return World.world.cities.get(bond.city_id) is { data: not null } city && !city.isRekt();
    }

    // 还清的、债主没了的勾掉。外国亡了没人来讨，不算违约；公司、债权城没了算违约。返回有没有违约
    private static bool DropDead(List<StateBond> bonds)
    {
        bool defaulted = false;
        bonds.RemoveAll(bond =>
        {
            if (bond.principal <= 0L) return true;
            if (CreditorAlive(bond)) return false;
            defaulted |= bond.lender_kingdom_id < 0L;
            return true;
        });
        return defaulted;
    }

    // 战后紧缩还债(见 PostwarSystem)：从国库拿出至多 amount 还最早的几笔，返回还了多少
    public static long PayDown(Kingdom kingdom, long amount)
    {
        List<StateBond> bonds = Bonds(kingdom);
        if (bonds == null || bonds.Count == 0 || amount <= 0L) return 0L;
        return Repay(kingdom, bonds, Math.Min(amount, Math.Max(0L, kingdom.GetTreasuryBalance())));
    }

    // 最早的一笔先还
    private static long Repay(Kingdom kingdom, List<StateBond> bonds, long spare)
    {
        long repaid = 0L;
        for (int i = 0; i < bonds.Count && spare > 0L; i++)
        {
            StateBond bond = bonds[i];
            City creditor = World.world.cities.get(bond.city_id);
            CompanyData lender = bond.company_id > 0 ? CompanySystem.ById(bond.company_id) : null;
            Kingdom abroad = bond.lender_kingdom_id >= 0L ? World.world.kingdoms.get(bond.lender_kingdom_id) : null;
            if (!CreditorAlive(bond)) continue;
            int repay = (int)Math.Min(int.MaxValue, Math.Min(spare, bond.principal));
            if (repay <= 0) break;
            kingdom.SubMoney(repay, TreasuryCategory.DebtPrincipal);
            if (abroad != null) abroad.AddMoney(repay, TreasuryCategory.RecoveredFunds);
            else if (lender != null) lender.capital += repay;
            else EnterpriseSystem.CashIn(CityPopulationSystem.Get(creditor), repay);
            bond.principal -= repay;
            spare -= repay;
            repaid += repay;
        }
        bonds.RemoveAll(bond => bond.principal <= 0L);
        return repaid;
    }

    private static bool Restructure(Kingdom kingdom, List<StateBond> bonds)
    {
        if (TreasurySystem.Report(kingdom).months < 3) return false;
        long outstanding = Outstanding(kingdom);
        // 帝国中央替全帝国借的(战时公债)，按全帝国的收入看还不还得起
        long income = 0L;
        foreach (Kingdom member in BondRealm(kingdom)) income += AnnualStableIncome(member);
        double keep = StateDebtRules.RestructureKeep(income, outstanding);
        if (keep >= 1d) return false;
        var foreign = new List<(long lender, long cut)>();
        foreach (StateBond bond in bonds)
        {
            long before = bond.principal;
            bond.principal = (long)Math.Floor(bond.principal * keep);
            bond.interest_carry = 0d;
            if (bond.company_id > 0) CompanySystem.OnBondCut(bond.company_id, kingdom, before - bond.principal);
            if (bond.lender_kingdom_id >= 0L) foreign.Add((bond.lender_kingdom_id, before - bond.principal));
        }
        bonds.RemoveAll(bond => bond.principal <= 0L);
        MonetarySystem.OnRestructure(kingdom, outstanding, Outstanding(kingdom), foreign);
        FiscalDiagnostics.Count("国债废债重组");
        LogService.LogInfo($"[EmpireCraft][国债] {kingdom.name} 债务 {outstanding} 超过年经常收入 {income} 的 " +
                           $"{StateDebtRules.MaxDebtYears} 倍，废债重组为 {Outstanding(kingdom)}");
        return true;
    }

    private static void AddKingdomMoney(Kingdom kingdom, long amount, TreasuryCategory category)
    {
        while (amount > 0L)
        {
            int chunk = (int)Math.Min(int.MaxValue, amount);
            kingdom.AddMoney(chunk, category);
            amount -= chunk;
        }
    }
}
