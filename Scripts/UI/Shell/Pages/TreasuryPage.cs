using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Windows;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Shell.Pages;

// 国库：收支(近十二月、收支两张饼、税率、各国上供)、征税(应征实收与流失、全境合计、对账)、国债、工商(物资、市场、公司)、
// 市场(近代主权国家：经济制度、景气、制裁，见 TreasuryPage.Market.cs)、币制(央行、通胀、外债、银行，见 TreasuryPage.Currency.cs)、
// 预算(工业时代起：三份比重、五年计划、战后、军需，见 TreasuryPage.Budget.cs)
public sealed partial class TreasuryPage
{
    private const int Flow = 0, Tax = 1, Debt = 2, Trade = 3;

    // 账目类别的颜色：饼与图例同色；多出来的几类归进「其他」
    private static readonly int[] Tones = { 0x8A7434, 0x3D5590, 0x9C3328, 0x626A74, 0x6D4A7C, 0x4C7A55, 0xC07038 };

    private readonly Action _redraw;
    private readonly Action<string> _open;
    private Kingdom _core;
    private Empire _empire;
    private int _tab, _bondPage;
    // 页首国库数字旁的笔点开了
    private bool _edit;

    public TreasuryPage(Action redraw, Action<string> open)
    {
        _redraw = redraw;
        _open = open;
    }

    public void Reset()
    {
        _tab = Flow;
        _bondPage = 0;
        _edit = false;
    }

    private void Turn(int tab)
    {
        _tab = tab;
        _redraw();
    }

    public void Draw(RealmShell shell, Kingdom realm)
    {
        _core = realm;
        _empire = realm.GetEmpire();
        Pane page = shell.OpenPage();
        // 没有国库账(清空模式)：只有物资与市场可看
        if (!TreasurySystem.Enabled(_core))
        {
            DrawTrade(page, RealmShell.Head(page, new[] { (LM.Get("empire_company_card"), true, (UnityEngine.Events.UnityAction)(() => { })) }));
            return;
        }
        PersonView ruler = realm.RulerPerson();
        if (_tab == Market && !HasMarket) _tab = Flow;
        if (_tab == Currency && !HasMarket || _tab == Budget && !HasBudget) _tab = Flow;
        var tabs = new List<(string, bool, UnityEngine.Events.UnityAction)>
        {
            (LM.Get("treasury_tab_flow"), _tab == Flow, () => Turn(Flow)),
            (LM.Get("treasury_tab_tax"), _tab == Tax, () => Turn(Tax)),
            (LM.Get("state_debt"), _tab == Debt, () => Turn(Debt)),
            (LM.Get("empire_company_card"), _tab == Trade, () => Turn(Trade))
        };
        if (HasMarket) tabs.Add((LM.Get("treasury_tab_market"), _tab == Market, () => Turn(Market)));
        if (HasMarket) tabs.Add((LM.Get("treasury_tab_currency"), _tab == Currency, () => Turn(Currency)));
        if (HasBudget) tabs.Add((LM.Get("treasury_tab_budget"), _tab == Budget, () => Turn(Budget)));
        // 国库数字后面留出一支笔的地方
        string held = MoneyDisplay.Format(_core.GetTreasuryBalance()), purse = ruler.Alive ? MoneyDisplay.Format(ruler.Money) : "—";
        float pen = page.W - (31f + Pane.TextWidth(purse) + 2f) - 12f - 22f;
        string gap = " ";
        while (Pane.TextWidth(held + gap) < Pane.TextWidth(held) + 24f && gap.Length < 12) gap += " ";
        float top = RealmShell.Head(page, tabs.ToArray(),
            ("cash_coins", held + gap, ShellColors.Gold, $"{LM.Get("label_national_treasury")}\n" +
                $"{LM.Get("fiscal_available")} {MoneyDisplay.Format(StateSettlementSystem.DiscretionaryBalance(_core))}\n" +
                $"{LM.Get("fiscal_safety_reserve")} {MoneyDisplay.Format(TreasurySystem.SafetyReserve(_core))}"),
            ("money_bag", purse, ShellColors.Text, LM.Get("purse_title")));
        page.Icon("brush", pen, 4f, 22f);
        page.Hit(pen - 4f - Pane.TextWidth(held), 0f, Pane.TextWidth(held) + 28f, 30f, () =>
        {
            _edit = !_edit;
            _redraw();
        }, LM.Get("treasury_edit"), LM.Get("treasury_edit_tip"));
        if (_edit) top = DrawEdit(page, top);
        if (_tab == Tax) DrawTax(page, top);
        else if (_tab == Debt) DrawDebt(page, top);
        else if (_tab == Trade) DrawTrade(page, top);
        else if (_tab == Market) DrawMarket(page, top);
        else if (_tab == Currency) DrawCurrency(page, top);
        else if (_tab == Budget) DrawBudget(page, top);
        else DrawFlow(page, top);
    }

    // 直接改国库：加减、照数填(认 万、亿、K、M)；不进收支账
    private float DrawEdit(Pane page, float top)
    {
        const float height = 54f;
        Pane card = page.Card(0f, top, page.W, height, on: true);
        double balance = _core.GetTreasuryBalance(), step = AmountInput.Step(balance, 100d);
        void Set(double value)
        {
            TreasurySystem.SetBalance(_core, value);
            _redraw();
        }
        card.Icon("cash_coins", 0f, 4f);
        card.NumberField(40f, 1f, 270f, balance.ToString("0"), () => Set(balance - step), () => Set(balance + step), Set);
        card.Text(LM.Get("treasury_edit_hint"), 322f, 0f, 250f, 36f, ShellColors.Muted, 14f);
        TreasuryReport report = TreasurySystem.Report(_core);
        float right = card.W - 34f;
        page.Square(page.W - 37f, top + 14f, "×", () =>
        {
            _edit = false;
            _redraw();
        });
        void Fact(string icon, long value, string sign, Color32 color, string key)
        {
            string text = sign + MoneyDisplay.Format(value);
            float width = 31f + Pane.TextWidth(text) + 2f;
            right -= width;
            card.IconText(icon, text, right, 4f, color);
            card.Hit(right, 4f, width, 28f, null, LM.Get(key));
            right -= 14f;
        }
        Fact("helmet", report.expense, "−", ShellColors.Red, "fiscal_expense_breakdown");
        Fact("ingots", report.income, "+", ShellColors.Green, "fiscal_income_breakdown");
        return top + height + 8f;
    }

    // ───────── 收支 ─────────
    private void DrawFlow(Pane page, float top)
    {
        const float upper = 290f, side = 290f;
        TreasuryReport report = TreasurySystem.Report(_core);
        DrawMonths(page.Card(0f, top, page.W, upper, LM.Get("fiscal_chart_title"), "cash_coins"), report);
        float y = top + upper + 8f, height = page.H - y, half = (page.W - side - 16f) / 2f;
        // 构成里列了央地拨款，标题的合计也算上它，和下面的条目对得上
        DrawSources(page.Card(0f, y, half, height, LM.Get("fiscal_income_breakdown"), "ingots", MoneyDisplay.Format(report.income + report.transfer_in)),
            TreasuryRules.SplitTaxTransfers(report.income_sources, report.tax_transfer_sources), "ingots",
            ("open_book", "fiscal_reconcile_opening", MoneyDisplay.Format(_core.GetTreasuryBalance() - report.cash_balance), ShellColors.Text));
        DrawSources(page.Card(half + 8f, y, half, height, LM.Get("fiscal_expense_breakdown"), "helmet", MoneyDisplay.Format(report.expense + report.transfer_out)),
            report.expense_sources, "cash_coins",
            ("open_book", "fiscal_reconcile_closing", MoneyDisplay.Format(_core.GetTreasuryBalance()), ShellColors.Gold));
        float x = page.W - side;
        DrawRate(page.Card(x, y, side, 122f, LM.Get("terminal_policy_tax"), "staff", null, true));
        DrawTributes(page, x, y + 130f, side, height - 130f);
    }

    private void DrawMonths(Pane card, TreasuryReport report)
    {
        List<TreasuryMonth> months = TreasurySystem.MonthlyFlows(_core);
        const float stats = 342f, label = 20f;
        float width = card.W - stats - 14f, height = card.H - label;
        double most = Math.Max(1d, months.Select(month => (double)Math.Max(month.In, month.Out)).DefaultIfEmpty(1d).Max());
        // 上收下支，零线按收支两边的最高各分一半地方
        float middle = Mathf.Round(height * 0.52f), step = width / Mathf.Max(1, months.Count);
        for (int i = 0; i < months.Count; i++)
        {
            TreasuryMonth month = months[i];
            float x = Mathf.Round(i * step) + 3f, bar = Mathf.Round(step) - 7f;
            float up = Mathf.Round((float)(month.In / most) * (middle - 6f) / 2f) * 2f, down = Mathf.Round((float)(month.Out / most) * (height - middle - 6f) / 2f) * 2f;
            if (up > 0f)
            {
                card.Fill(x, middle - up, bar, up, ShellColors.For);
                card.Fill(x, middle - up, bar, 2f, ShellColors.Shade(ShellColors.For, 1.4f));
            }
            if (down > 0f) card.Fill(x, middle + 2f, bar, down, ShellColors.Against);
            string name = month.months_ago == 0 ? LM.Get("fiscal_chart_current") : string.Format(LM.Get("fiscal_chart_month"), month.month);
            card.Text(name, x - 4f, height, bar + 8f, label, month.months_ago == 0 ? ShellColors.Gold : ShellColors.Muted, 13f, TextAnchor.MiddleCenter);
            long net = month.In - month.Out;
            card.Hit(Mathf.Round(i * step), 0f, step, height + label, null, name, !month.has_data ? LM.Get("fiscal_chart_no_record")
                : $"{LM.Get("fiscal_chart_in")} {MoneyDisplay.Format(month.In)}".ColorString(ShellColors.Tag(ShellColors.Green)) + "\n" + Flows(month.inflow) +
                  $"{LM.Get("fiscal_chart_out")} {MoneyDisplay.Format(month.Out)}".ColorString(ShellColors.Tag(ShellColors.Orange)) + "\n" + Flows(month.outflow) +
                  $"{LM.Get("fiscal_chart_net")} {PageBits.Signed(net)}".ColorString(ShellColors.Tag(net < 0L ? ShellColors.Red : ShellColors.Gold)));
        }
        card.Fill(0f, middle, width, 2f, ShellColors.Rule);
        float at = card.W - stats, tall = (card.H - 16f) / 3f;
        List<TreasuryMonth> recorded = months.Where(month => month.has_data).ToList();
        string span = string.Format(LM.Get("fiscal_chip_months"), report.months) + "\n" + LM.Get("fiscal_account_hint");
        card.Stat(at, 0f, stats, tall, "ingots", LM.Get("treasury_year_in"), "+" + MoneyDisplay.Format(report.income + report.transfer_in), ShellColors.Green, span);
        card.Stat(at, tall + 8f, stats, tall, "helmet", LM.Get("treasury_year_out"), "−" + MoneyDisplay.Format(report.expense + report.transfer_out), ShellColors.Red, span);
        card.Stat(at, 2f * (tall + 8f), stats, tall, "cash_coins", LM.Get("fiscal_chart_net"), PageBits.Signed(report.cash_balance),
            report.cash_balance < 0L ? ShellColors.Red : ShellColors.Gold, $"{LM.Get("fiscal_operating_balance")} {PageBits.Signed(report.operating_balance)}\n" +
            (recorded.Count == 0 ? "" : string.Format(LM.Get("fiscal_chart_avg"), PageBits.Signed(recorded.Sum(month => month.In - month.Out) / recorded.Count))));
    }

    private static string SourceName(string key) => UIHelper.LocalizeOrRaw("fiscal_source_" + key);

    private static string Flows(Dictionary<string, long> flows) => string.Concat(flows.Where(pair => pair.Value > 0L).OrderByDescending(pair => pair.Value)
        .Select(pair => $"  {SourceName(pair.Key)} {MoneyDisplay.Format(pair.Value)}\n"));

    private static string SourceIcon(string key) => key switch
    {
        "LandTax" or "SharedLandTax" => "farmland",
        "ResidentTax" or "SharedResidentTax" => "people",
        "CommercialTax" or "SharedCommercialTax" or "PublicTrade" => "market",
        "IndustrialTax" or "SharedIndustrialTax" or "PublicEnterprise" => "factory",
        "InternalTransfer" or "ImperialLevy" => "banners",
        "Tribute" or "Diplomacy" or "Gift" or "Reparations" => "envoy",
        "Military" or "MilitaryArrears" => "helmet",
        "War" => "swords",
        "Garrison" or "GarrisonArrears" => "shield",
        "Administration" => "hu",
        "Governance" or "GovernanceArrears" => "governance",
        "Welfare" => "wheat",
        "Maintenance" => "chain",
        "Research" => "bulb",
        "Construction" => "brush",
        "Corruption" => "money_bag",
        "Policy" => "edict",
        "Palace" => "palace",
        "Tithe" or "Rites" => "temple",
        "Customs" => "anchor",
        "Borrowing" or "DebtInterest" or "DebtPrincipal" => "seal",
        "RecoveredFunds" => "keys",
        _ => "cash_coins"
    };

    // 一张饼带图例，底下一行账目
    private static void DrawSources(Pane card, Dictionary<string, long> sources, string middle, (string icon, string key, string value, Color32 color) foot)
    {
        card.Fill(0f, card.H - 36f, card.W, 2f, ShellColors.Rule);
        card.Line(0f, card.H - 30f, card.W, foot.icon, LM.Get(foot.key), foot.value, foot.color);
        List<KeyValuePair<string, long>> items = (sources ?? new Dictionary<string, long>()).Where(pair => pair.Value > 0L).OrderByDescending(pair => pair.Value).ToList();
        if (items.Count == 0)
        {
            card.Text(LM.Get("label_none"), 0f, 0f, card.W, card.H - 40f, ShellColors.Muted, 16f, TextAnchor.MiddleCenter);
            return;
        }
        double total = items.Sum(pair => (double)pair.Value);
        const int most = 7;
        var shown = items.Take(items.Count > most ? most - 1 : most).Select(pair => (icon: SourceIcon(pair.Key), name: SourceName(pair.Key), pair.Value, tip: (string)null)).ToList();
        if (items.Count > most)
        {
            List<KeyValuePair<string, long>> rest = items.Skip(most - 1).ToList();
            shown.Add(("list", LM.Get("fiscal_chart_other"), rest.Sum(pair => pair.Value),
                string.Join("\n", rest.Select(pair => $"{SourceName(pair.Key)} {MoneyDisplay.Format(pair.Value)}"))));
        }
        const int radius = 37;
        float room = card.H - 44f, side = (2 * radius + 6) * 2f, y = Mathf.Max(0f, (room - side) / 2f);
        card.Pie(shown.Select((item, i) => ((float)(item.Value / total), ShellColors.Hex(Tones[i]), (Sprite)null)).ToList(), 0f, y, radius, 19, ShellArt.Icon(middle));
        float row = Mathf.Min(38f, room / shown.Count), at = (room - row * shown.Count) / 2f, x = side + 8f, width = card.W - x;
        for (int i = 0; i < shown.Count; i++)
        {
            var item = shown[i];
            float line = at + i * row;
            card.Fill(x, line, 3f, row, ShellColors.Hex(Tones[i]));
            card.Icon(item.icon, x + 7f, line + (row - 26f) / 2f, 26f);
            card.Text(item.name, x + 37f, line, width - 37f - 42f, row, ShellColors.Text, 14f);
            card.Text($"{item.Value / total:P0}", card.W - 42f, line, 42f, row, ShellColors.Text, 14f, TextAnchor.MiddleRight);
            card.Hit(x, line, width, row, null, $"{item.name}  {MoneyDisplay.Format(item.Value)}", item.tip);
        }
    }

    // 税率：一档一个百分点；加减 5、10 在「征税」里
    private void DrawRate(Pane card)
    {
        bool allowed = _empire != null && ConstitutionalEconomySystem.CanChangeTax(_empire);
        string tip = LM.Get(allowed ? "fiscal_tax_step_note" : "fiscal_tax_locked");
        float rate = _empire?.data.TaxRate ?? 0f;
        card.Stepper(0f, 2f, 116f, $"{Mathf.RoundToInt(rate * 100f)}%", CanTax(-1) ? () => ChangeTax(-1) : null, CanTax(1) ? () => ChangeTax(1) : null, tip);
        card.Text(allowed ? LM.Get("fiscal_lever_title") : "", 126f, 0f, card.W - 126f, 30f, ShellColors.Cyan, 14f, TextAnchor.MiddleRight);
        if (allowed) card.Hit(126f, 0f, card.W - 126f, 30f, () => Turn(Tax), LM.Get("fiscal_lever_title"), tip);
        float burden = HarshRuleSystem.GetBurden(_empire);
        card.Meter(0f, 34f, card.W, "people", LM.Get("label_harsh_rule"), burden / 100f, PageBits.WorryBar(burden), $"{burden:0}", 64f, 30f, FiscalAdjustment.RateLabel(_empire));
    }

    private bool CanTax(int steps) => _empire != null && KingdomTax.CanStep(_empire.CoreKingdom, steps);

    private void ChangeTax(int steps)
    {
        KingdomTax.Step(_empire.CoreKingdom, steps);
        _redraw();
    }

    // 各成员国这一年上缴中央多少(见 TreasurySystem 的央地划拨)
    private void DrawTributes(Pane page, float x, float y, float width, float height)
    {
        List<(Kingdom member, long paid)> members = _empire == null ? new List<(Kingdom member, long paid)>()
            : _empire.kingdoms_list.Where(member => PageBits.Alive(member) && member != _core && TreasurySystem.Enabled(member))
                .Select(member => (member, TreasurySystem.Report(member).transfer_out)).OrderByDescending(item => item.Item2).ToList();
        Pane card = page.Card(x, y, width, height, LM.Get("treasury_tributes"), "banners", MoneyDisplay.Format(members.Sum(item => item.paid)));
        if (members.Count == 0)
        {
            card.Empty("banners", LM.Get("label_none"));
            return;
        }
        const float row = 39f;
        float most = Mathf.Max(1f, members.Max(item => item.paid));
        Pane list = card.Scroll(0f, 0f, card.W, card.H, members.Count * row, "treasury_tributes");
        for (int i = 0; i < members.Count; i++)
        {
            (Kingdom member, long paid) = members[i];
            float at = i * row;
            list.Flag(member, 0f, at + 5f, 38f);
            list.Text(member.GetKingdomName(), 46f, at, 62f, row - 2f, ShellColors.Text, 15f);
            string value = MoneyDisplay.Format(paid);
            float wide = Mathf.Max(34f, Pane.TextWidth(value, 15f) + 4f);
            list.Bar(112f, at + 14f, list.W - 112f - wide - 6f, 9f, (paid / most, ShellColors.Gold));
            list.Text(value, list.W - wide, at, wide, row - 2f, ShellColors.Text, 15f, TextAnchor.MiddleRight);
            list.Hit(0f, at, list.W, row, () => KingdomOverviewWindow.Open(member), member.GetKingdomName(), TreasurySystem.TaxSharingText(member));
        }
    }

    // ───────── 征税 ─────────
    private void DrawTax(Pane page, float top)
    {
        const float left = 560f, upper = 330f;
        DrawCollection(page, top, left, upper);
        float x = left + 8f, right = page.W - x;
        Pane rate = page.Card(x, top, right, upper, LM.Get("terminal_policy_tax"), "staff", null, true);
        if (_empire != null)
        {
            bool allowed = ConstitutionalEconomySystem.CanChangeTax(_empire);
            rate.Text($"{Mathf.RoundToInt(_empire.data.TaxRate * 100f)}%", 0f, 0f, rate.W, 44f, ShellColors.Gold, 32f, TextAnchor.MiddleCenter);
            rate.Text(FiscalAdjustment.RateLabel(_empire), 0f, 46f, rate.W, 22f, ShellColors.Muted, 14f, TextAnchor.MiddleCenter);
            int[] steps = { -10, -5, -1, 1, 5, 10 };
            float cell = (rate.W - 5f * 5f) / 6f;
            for (int i = 0; i < steps.Length; i++)
            {
                int step = steps[i];
                rate.Button((step > 0 ? "+" : "−") + Math.Abs(step), i * (cell + 5f), 76f, cell, 32f, () => ChangeTax(step), true, CanTax(step),
                    LM.Get(step > 0 ? "fiscal_tax_up" : "fiscal_tax_down"), LM.Get(allowed ? "fiscal_tax_step_note" : "fiscal_tax_locked"));
            }
            float burden = HarshRuleSystem.GetBurden(_empire);
            rate.Meter(0f, 122f, rate.W, "people", LM.Get("label_harsh_rule"), burden / 100f, PageBits.WorryBar(burden), $"{burden:0}", 76f, 30f);
            rate.Line(0f, 154f, rate.W, "sun", LM.Get("zhou_kpi_mandate"), _empire.Mandate.ToString(), PageBits.Worry(100f - _empire.Mandate), LM.Get("fiscal_tax_step_note"));
            // 裁军、内帑、卖官都在内政
            rate.Button(LM.Get("fiscal_disband_title"), 0f, rate.H - 36f, rate.W, 34f, () => _open("affairs_page"), true);
        }
        float y = top + upper + 8f, height = page.H - y;
        TreasuryReport report = TreasurySystem.Report(_core), realm = TreasurySystem.Consolidated(_core);
        // 国库对账：账期初的国库 + 其间全部收入(含央地拨款、举债) − 全部支出(含还本付息) = 现在的国库
        Pane account = page.Card(0f, y, left, height, LM.Get("fiscal_reconcile_title"), "open_book", string.Format(LM.Get("fiscal_chip_months"), report.months));
        long balance = _core.GetTreasuryBalance();
        account.Facts(new List<(string, string, string, Color32, string)>
        {
            ("houses", LM.Get("fiscal_reconcile_opening"), MoneyDisplay.Format(balance - report.cash_balance), ShellColors.Text, null),
            ("ingots", LM.Get("fiscal_reconcile_in"), "+" + MoneyDisplay.Format(report.income + report.transfer_in), ShellColors.Green, null),
            ("helmet", LM.Get("fiscal_reconcile_out"), "−" + MoneyDisplay.Format(report.expense + report.transfer_out), ShellColors.Red, null),
            ("cash_coins", LM.Get("fiscal_reconcile_closing"), MoneyDisplay.Format(balance), ShellColors.Gold, null),
            ("keys", LM.Get("fiscal_available"), MoneyDisplay.Format(StateSettlementSystem.DiscretionaryBalance(_core)), ShellColors.Text, null),
            ("lock", LM.Get("fiscal_safety_reserve"), MoneyDisplay.Format(TreasurySystem.SafetyReserve(_core)), ShellColors.Text, null),
            ("banners", LM.Get("fiscal_transfers"), TreasurySystem.TransferText(report), ShellColors.Text, LM.Get("fiscal_account_hint"))
        }, "treasury_account");
        Pane all = page.Card(x, y, right, height, LM.Get("fiscal_section_realm"), "compass", LM.Get("fiscal_realm_scope"));
        all.Facts(new List<(string, string, string, Color32, string)>
        {
            ("ingots", LM.Get("fiscal_income"), MoneyDisplay.Format(realm.income), ShellColors.Green, null),
            ("helmet", LM.Get("fiscal_expense"), MoneyDisplay.Format(realm.expense), ShellColors.Red, null),
            ("cash_coins", LM.Get("fiscal_realm_cash_balance"), PageBits.Signed(realm.cash_balance), realm.cash_balance < 0L ? ShellColors.Red : ShellColors.Green, null),
            ("calendar", LM.Get("fiscal_realm_operating_balance"), PageBits.Signed(realm.operating_balance), realm.operating_balance < 0L ? ShellColors.Red : ShellColors.Green, null),
            ("seal", LM.Get("fiscal_realm_debt_repayment"), MoneyDisplay.Format(realm.debt_repayment), ShellColors.Orange, null),
            // 全境的战争开支(各省自付的也算，见 TreasuryCategory.War)
            ("swords", LM.Get("fiscal_source_War"), MoneyDisplay.Format(realm.war), realm.war > 0L ? ShellColors.Red : ShellColors.Muted, null)
        }, "treasury_realm");
    }

    // 税赋征收(见 TaxErosionSystem)：上一年应征、实收、征收率，各环节的流失
    private void DrawCollection(Pane page, float top, float width, float height)
    {
        var (assessed, hidden, fraud, stolen, withheld) = _empire == null ? default : TaxErosionSystem.Ledger(_empire);
        long collected = Math.Max(0L, assessed - hidden - fraud - stolen);
        float rate = assessed <= 0L ? 0f : collected / (float)assessed;
        Pane card = page.Card(0f, top, width, height, LM.Get("fiscal_collection_title"), "wheat", assessed <= 0L ? null : string.Format(LM.Get("fiscal_collection_rate"), rate.ToString("P0")));
        page.Hit(0f, top, width, 40f, null, LM.Get("fiscal_collection_title"), LM.Get("fiscal_collection_scope"));
        if (assessed <= 0L)
        {
            card.Empty("wheat", LM.Get("fiscal_chart_no_record"));
            return;
        }
        var parts = new (string key, string icon, long value, Color32 color)[]
        {
            ("fiscal_collection_collected", "ingots", collected, ShellColors.For), ("fiscal_collection_hidden", "houses", hidden, ShellColors.Hex(0x8A7434)),
            ("fiscal_collection_fraud", "hu", fraud, ShellColors.Hex(0xC07038)), ("fiscal_collection_stolen", "money_bag", stolen, ShellColors.Against)
        };
        float side = card.Pie(parts.Where(part => part.value > 0L).Select(part => ((float)part.value / assessed, part.color, (Sprite)null)).ToList(), 0f,
            (card.H - 236f) / 2f, 56, 26, ShellArt.Icon("wheat"));
        float x = side + 18f, row = 44f, y = (card.H - 6f * row) / 2f;
        card.Line(x, y + 8f, card.W - x, "list", LM.Get("fiscal_collection_assessed"), MoneyDisplay.Format(assessed), ShellColors.Text);
        for (int i = 0; i < parts.Length; i++)
        {
            float at = y + (i + 1) * row;
            card.Fill(x - 8f, at + 4f, 4f, row - 8f, parts[i].color);
            card.Line(x, at + 8f, card.W - x, parts[i].icon, LM.Get(parts[i].key), $"{MoneyDisplay.Format(parts[i].value)}  {parts[i].value / (float)assessed:P0}",
                i == 0 ? rate >= 0.85f ? ShellColors.Green : rate >= 0.6f ? ShellColors.Gold : ShellColors.Red : parts[i].value > 0L ? ShellColors.Orange : ShellColors.Muted);
        }
        card.Line(x, y + 5f * row + 8f, card.W - x, "lock", LM.Get("fiscal_collection_withheld"), MoneyDisplay.Format(withheld), withheld > 0L ? ShellColors.Orange : ShellColors.Muted);
    }

    // ───────── 国债 ─────────
    // 本金、平均年息、一年的利息、相当于几年经常收入；一年内违约过标红；下面一笔一笔列谁借的
    private void DrawDebt(Pane page, float top)
    {
        float height = page.H - top;
        long debt = StateDebtSystem.Outstanding(_core), income = StateDebtSystem.AnnualStableIncome(_core);
        bool defaulted = StateDebtSystem.DefaultedRecently(_core);
        if (debt <= 0L)
        {
            Pane none = page.Card(0f, top, page.W, height, LM.Get("state_debt"), "seal", defaulted ? LM.Get("fiscal_debt_defaulted") : null);
            none.Empty("seal", LM.Get("label_none"));
            none.Hit(0f, 0f, none.W, none.H, null, LM.Get("state_debt"), LM.Get("fiscal_debt_hint"));
            return;
        }
        float rate = StateDebtSystem.AverageRate(_core);
        const float left = 340f;
        Pane card = page.Card(0f, top, left, height, LM.Get("state_debt"), "seal", LM.Get(defaulted ? "fiscal_debt_defaulted" : "fiscal_debt_servicing"), true);
        double years = income > 0L ? debt / (double)income : 0d;
        // 超过三年经常收入就要废债重组，半环满格是三年
        card.Picture(ShellArt.Gauge((float)Math.Min(1d, years / 3d)), (card.W - 200f) / 2f, 4f, 200f, 110f);
        card.Text(income > 0L ? years.ToString("0.0") : "—", 0f, 70f, card.W, 40f, years > 2d ? ShellColors.Red : ShellColors.Text, 28f, TextAnchor.MiddleCenter);
        card.Text(LM.Get("fiscal_debt_years"), 0f, 114f, card.W, 24f, ShellColors.Muted, 14f, TextAnchor.MiddleCenter);
        card.Hit(0f, 0f, card.W, 140f, null, LM.Get("fiscal_debt_years"), LM.Get("fiscal_debt_hint"));
        card.Stat(0f, 152f, card.W, 60f, "seal", LM.Get("fiscal_debt_principal"), MoneyDisplay.Format(debt), ShellColors.Orange);
        card.Stat(0f, 220f, card.W, 60f, "staff", LM.Get("fiscal_debt_rate"), rate.ToString("0.0%"));
        card.Stat(0f, 288f, card.W, 60f, "calendar", LM.Get("fiscal_debt_interest"), MoneyDisplay.Format((long)(debt * (double)rate)), ShellColors.Orange);

        List<StateBond> bonds = (StateDebtSystem.Bonds(_core) ?? new List<StateBond>()).Where(bond => bond.principal > 0L).OrderByDescending(bond => bond.principal).ToList();
        Pane list = page.Card(left + 8f, top, page.W - left - 8f, height, LM.Get("treasury_lenders"), "list");
        const float row = 40f;
        int size = Mathf.Max(1, Mathf.FloorToInt((list.H - 36f) / (row + 4f))), pages = Mathf.Max(1, Mathf.CeilToInt(bonds.Count / (float)size));
        _bondPage = Mathf.Clamp(_bondPage, 0, pages - 1);
        float most = Mathf.Max(1f, bonds.Select(bond => (float)bond.principal).DefaultIfEmpty(1f).Max());
        for (int i = 0; i < size && _bondPage * size + i < bonds.Count; i++)
        {
            StateBond bond = bonds[_bondPage * size + i];
            CompanyData company = bond.company_id > 0 ? CompanySystem.All.FirstOrDefault(item => item.id == bond.company_id) : null;
            string lender = company?.name ?? (bond.lender_kingdom_id >= 0L ? World.world.kingdoms.get(bond.lender_kingdom_id)?.name : null) ??
                World.world.cities.get(bond.city_id)?.GetCityName() ?? LM.Get("label_none");
            Pane line = list.Cell(0f, i * (row + 4f), list.W, row);
            line.Icon(bond.company_id > 0 ? "factory" : "city", 8f, 6f);
            line.Text(lender, 44f, 0f, 170f, row);
            line.Bar(222f, 15f, line.W - 222f - 250f, 10f, (bond.principal / most, ShellColors.Gold));
            line.Text(MoneyDisplay.Format(bond.principal), line.W - 244f, 0f, 90f, row, ShellColors.Orange, 16f, TextAnchor.MiddleRight);
            line.Text(bond.rate.ToString("0.0%"), line.W - 146f, 0f, 60f, row, ShellColors.Muted, 15f, TextAnchor.MiddleRight);
            line.Text(bond.since < 0d ? "—" : PageBits.Ago(bond.since), line.W - 80f, 0f, 72f, row, ShellColors.Muted, 14f, TextAnchor.MiddleRight);
        }
        if (pages > 1)
            list.Pager(list.W, list.H - 28f, _bondPage, pages, turn =>
            {
                _bondPage = turn;
                _redraw();
            });
    }

    // ───────── 工商 ─────────
    private void DrawTrade(Pane page, float top)
    {
        float height = page.H - top;
        List<Kingdom> members = _empire?.kingdoms_list?.Where(PageBits.Alive).ToList() ?? new List<Kingdom> { _core };
        List<City> cities = members.SelectMany(member => member.cities).ToList();
        const float left = 600f;
        (string food, Color32 _) = GoodsBoard.FoodState(cities);
        GoodsBoard.Goods(page.Card(0f, top, left, height, LM.Get("goods_title"), "wheat", food), cities, members.Sum(member => GranarySystem.Stock(member)), "treasury_goods");
        CompanyRealm realm = _empire == null ? CompanyRealm.Of(_core) : CompanyRealm.Of(_empire);
        bool companies = GoodsBoard.HasCompanies(realm);
        const float firm = 252f;
        float x = left + 8f, right = page.W - x;
        GoodsBoard.Market(page, x, top, right, companies ? height - firm - 8f : height, _core, members);
        if (companies)
            GoodsBoard.Companies(page, x, page.H - firm, right, firm, realm, _core, target =>
            {
                if (_empire != null) CompanyWindow.OpenRealm(_empire, target);
                else CompanyWindow.OpenRealm(_core, target);
            });
    }
}
