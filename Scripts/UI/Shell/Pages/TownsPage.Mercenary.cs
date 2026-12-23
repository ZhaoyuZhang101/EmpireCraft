using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.UI.Components;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Shell.Pages;

// 佣兵：待雇的几团、已雇的合约、欠饷的下场
public sealed partial class TownsPage
{
    private static readonly Color32[] Banners = { ShellColors.Hex(0xA5623E), ShellColors.Hex(0x4F8A8B), ShellColors.Hex(0x6D4A7C) };
    private long _company = -1L;

    private void DrawHired(Pane page, float top)
    {
        List<MercenaryCompany> idle = MercenarySystem.Idle().OrderByDescending(company => company.men).ToList(), hired = MercenarySystem.HiredBy(_realm);
        const float upper = 306f, right = 372f;
        int room = Mathf.Max(0, MerchantRules.Config.company_each - hired.Count);
        DrawMarket(page.Card(0f, top, page.W, upper, L("market"), "great_helm", F("market_room", room)), idle, hired);
        top += upper + Gap;
        MercenaryCompany picked = hired.FirstOrDefault(company => company.id == _company) ?? hired.FirstOrDefault();
        string title = picked == null ? L("contract") : F("contract_of", picked.name);
        DrawContract(page.Card(0f, top, page.W - right - Gap, page.H - top, title, "edict", picked == null ? null : L("contract_note")), picked, hired);
        DrawArrears(page.Card(page.W - right, top, right, page.H - top, L("arrears"), "broken_chain"), picked);
    }

    private void Fame(Pane pane, float right, float y, int fame)
    {
        for (int i = 0; i < 5; i++) pane.Fill(right - (5 - i) * 13f, y, 11f, 11f, i < fame ? ShellColors.Gold : ShellColors.Trough);
    }

    private void DrawMarket(Pane card, List<MercenaryCompany> idle, List<MercenaryCompany> hired)
    {
        if (idle.Count == 0)
        {
            card.Empty("great_helm", L("market_none"));
            return;
        }
        const int columns = 3;
        float width = (card.W - 8f * (columns - 1)) / columns, rows = Mathf.Ceil(idle.Count / (float)columns);
        Pane list = rows > 1f ? card.Scroll(0f, 0f, card.W, card.H, rows * (card.H + 8f) - 8f, "towns_market") : card;
        bool able = MercenarySystem.CanHire(_realm);
        long balance = _realm.GetTreasuryBalance();
        for (int i = 0; i < idle.Count; i++)
        {
            MercenaryCompany company = idle[i];
            PersonView captain = MercenarySystem.Captain(company);
            bool contested = company.bids.Any(bid => bid.realm != _realm.id);
            Pane cell = list.Cell(i % columns * (width + 8f), i / columns * (card.H + 8f), width, card.H, contested);
            cell.Fill(0f, 0f, width, 4f, Banners[i % Banners.Length]);
            cell.Avatar(captain, 10f, 12f, 48f, null, captain.Exists ? () => ShellPeople.Open(captain) : null);
            string mood = L(contested ? "contested" : company.fame >= MerchantRules.Config.loyal_fame ? "steadfast" : company.fame <= 2 ? "shaky" : "ordinary");
            float said = Pane.TextWidth(mood, 14f) + 4f;
            cell.Text(company.name, 68f, 11f, width - 80f - said, 24f, ShellColors.Gold, 16f);
            cell.Text(mood, width - said - 10f, 11f, said, 24f, contested ? ShellColors.Red : company.fame >= MerchantRules.Config.loyal_fame ? ShellColors.Green : ShellColors.Orange, 14f, TextAnchor.MiddleRight);
            cell.Text(F("captain", captain.Exists ? captain.Name : L("nobody")), 68f, 35f, width - 78f, 20f, ShellColors.Muted, 14f);
            cell.Line(10f, 66f, width - 20f, "great_helm", L("men"), Count(company.men));
            cell.Line(10f, 96f, width - 20f, "military", L("skill"), CorpsArmSystem.Name((CorpsArmSystem.Arm)company.arm));
            cell.Line(10f, 126f, width - 20f, "tablet", L("fame"), "", null, L("fame_tip"));
            Fame(cell, width - 10f, 134f, company.fame);
            cell.Fill(10f, 160f, width - 20f, 2f, ShellColors.Rule);
            long price = MercenarySystem.Outbid(company);
            cell.Line(10f, 166f, width - 20f, "cash_coins", L("monthly"), Money(price), balance >= price ? ShellColors.Gold : ShellColors.Red, L(contested ? "monthly_bid_tip" : "monthly_tip"));
            float half = (width - 26f) / 2f, foot = card.H - 42f;
            bool can = able && balance >= price;
            string why = L(!able ? hired.Count >= MerchantRules.Config.company_each ? "hire_full" : "hire_standing" : can ? "hire_tip" : "hire_poor");
            cell.Button(L(contested ? "act_outbid" : "act_hire_year"), 10f, foot, half, 34f, () => Act(() => MercenarySystem.Hire(company, _realm, 12, price)), false, can, L(contested ? "act_outbid" : "act_hire_year"), why);
            cell.Button(L("act_hire_half"), 16f + half, foot, half, 34f, () => Act(() => MercenarySystem.Hire(company, _realm, 6, price)), true, can, L("act_hire_half"), why);
        }
    }

    private void DrawContract(Pane card, MercenaryCompany company, List<MercenaryCompany> hired)
    {
        if (company == null)
        {
            card.Empty("edict", L("contract_none"));
            return;
        }
        PersonView captain = MercenarySystem.Captain(company);
        City station = MercenarySystem.Station(company);
        card.Avatar(captain, 0f, 0f, 48f, null, captain.Exists ? () => ShellPeople.Open(captain) : null, _realm);
        int left = Mathf.Max(0, Mathf.CeilToInt((float)((company.until - World.world.getCurWorldTime()) / 5d)));
        string rest = F("months_left", left);
        float said = Pane.TextWidth(rest, 14f) + 4f;
        card.Text(F("captain", captain.Exists ? captain.Name : L("nobody")), 58f, 1f, card.W - 62f - said, 24f, ShellColors.Gold, 16f);
        card.Text(rest, card.W - said, 1f, said, 24f, ShellColors.Orange, 14f, TextAnchor.MiddleRight);
        card.Text(F("station", Count(company.men), station?.GetCityName() ?? ""), 58f, 25f, card.W - 58f, 20f, ShellColors.Muted, 14f);
        // 两团都雇着：换着看
        if (hired.Count > 1)
        {
            MercenaryCompany other = hired[(hired.IndexOf(company) + 1) % hired.Count];
            card.Button(other.name, card.W - 130f, 26f, 130f, 26f, () =>
            {
                _company = other.id;
                _redraw();
            }, true);
        }
        card.Text(L("pays"), 0f, 58f, 100f, 24f, ShellColors.Text, 15f);
        for (int i = 0; i < 12; i++)
            card.Fill(card.W - (12 - i) * 20f, 62f, 16f, 16f, i >= company.pays.Count ? ShellColors.Trough : company.pays[i] == 1 ? ShellColors.For : ShellColors.Against);
        int loyalty = MerchantRules.Loyalty(company.owed, company.fame);
        card.Meter(0f, 84f, card.W, (Sprite)null, L("loyalty"), loyalty / 100f, loyalty >= 60 ? ShellColors.For : loyalty >= 30 ? Rich : ShellColors.Against, loyalty.ToString(), 60f, 44f, L("loyalty_tip"));
        card.Fill(0f, 114f, card.W, 2f, ShellColors.Rule);
        float ours = CorpsSystem.Of(_realm).Where(corps => corps.company_id < 0L && !corps.militia).Sum(corps => Mathf.Max(0f, corps.strength)), theirs = hired.Sum(item => item.men);
        float all = Mathf.Max(1f, ours + theirs);
        string mix = F("mix_line", Count(ours), Count(theirs));
        float mixed = Pane.TextWidth(mix, 14f) + 6f;
        card.Text(L("mix"), 0f, 118f, 60f, 26f, ShellColors.Text, 15f);
        card.Bar(66f, 125f, card.W - 72f - mixed, 12f, (ours / all, ShellColors.Hex(0x3F5A86)), (theirs / all, Barred));
        card.Text(mix, card.W - mixed, 118f, mixed, 26f, ShellColors.Text, 14f, TextAnchor.MiddleRight);
        card.Line(0f, 146f, card.W, "tablet", L("deeds"), F("deeds_line", company.fought, Count(company.lost)));
        (Kingdom foe, long offer) = MercenarySystem.Tempter(company);
        card.Line(0f, 176f, card.W, "embassy", foe == null ? L("tempter_none") : F("tempter", foe.GetKingdomName()), foe == null ? "" : F("per_month", Money(offer)), ShellColors.Red, L("tempter_tip"));
        float third = (card.W - 12f) / 3f, foot = card.H - 34f;
        long arrears = MercenarySystem.Arrears(company), balance = _realm.GetTreasuryBalance();
        card.Button(company.owed > 0 ? F("act_pay_sum", Money(arrears)) : L("act_pay"), 0f, foot, third, 34f, () => Act(() => MercenarySystem.PayArrears(company)), false, company.owed > 0 && balance >= arrears,
            L("act_pay"), L(company.owed == 0 ? "act_pay_none" : balance >= arrears ? "act_pay_tip" : "hire_poor"));
        card.Button(L("act_renew"), third + 6f, foot, third, 34f, () => Act(() => MercenarySystem.Renew(company)), true, company.owed == 0, L("act_renew"), F("act_renew_tip", Money(MercenarySystem.Price(company))));
        card.Button(L("act_dismiss"), (third + 6f) * 2f, foot, third, 34f, () => Act(() => MercenarySystem.Dismiss(company)), true, true, L("act_dismiss"), L("act_dismiss_tip"));
    }

    // 欠饷的下场：到了哪一步亮哪一步；名声好的第三步是散伙走人
    private void DrawArrears(Pane card, MercenaryCompany company)
    {
        string[] icons = { "military", "money_bag", "embassy", "west_crown" };
        bool loyal = company != null && company.fame >= MerchantRules.Config.loyal_fame;
        int owed = company?.owed ?? 0;
        float height = (card.H - 18f) / 4f;
        for (int i = 0; i < 4; i++)
        {
            bool on = owed > i, never = loyal && i == 3;
            string key = loyal && i == 2 ? "step_leave" : "step_" + (i + 1);
            Pane cell = card.Cell(0f, i * (height + 6f), card.W, height, on);
            cell.Fill(0f, 0f, 3f, height, on ? i == 0 ? ShellColors.Gold : ShellColors.Red : ShellColors.Rule);
            cell.Icon(icons[i], 12f, height / 2f - 14f, 28f, !on);
            cell.Text(L(key), 50f, height / 2f - 24f, card.W - 56f, 24f, never ? ShellColors.Locked : on ? i == 0 ? ShellColors.Gold : ShellColors.Red : ShellColors.Muted, 16f);
            cell.Text(never ? L("step_never") : L(key + "_note"), 50f, height / 2f, card.W - 56f, 20f, on ? ShellColors.Text : ShellColors.Locked, 14f);
        }
    }
}
