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

// 商盟：盟城与航路、入盟的好处与各处商站、禁运、市中钱庄
public sealed partial class TownsPage
{
    private static readonly Color32 Sailing = ShellColors.Hex(0xF0CC70), Barred = ShellColors.Hex(0xA5432F), Quay = ShellColors.Hex(0x3E5A6B), Inland = ShellColors.Hex(0x4A4F42);

    private void DrawLeague(Pane page, float top)
    {
        TradeLeague league = TradeLeagueSystem.Near(_realm);
        if (league == null)
        {
            Pane none = page.Card(0f, top, page.W, page.H - top, L("tab_league"), "sailboat");
            none.Empty("sailboat", L("league_none"));
            none.Text(F("league_none_hint", MerchantRules.Config.league_min), 0f, none.H / 2f + 46f, none.W, 24f, ShellColors.Muted, 14f, TextAnchor.MiddleCenter);
            return;
        }
        List<City> members = TradeLeagueSystem.Members(league);
        const float lower = 232f, right = 364f;
        float upper = page.H - top - lower - Gap, half = (page.W - Gap) / 2f;
        DrawLanes(page.Card(0f, top, page.W - right - Gap, upper, league.name, "sailboat", F("league_facts", members.Count, PageBits.Ago(league.since))), league, members);
        DrawGains(page.Card(page.W - right, top, right, upper, L("gains"), "shop_sign"), members);
        top += upper + Gap;
        DrawBan(page, top, half, lower, league);
        DrawBank(page.Card(half + Gap, top, half, lower, L("bank"), "cash_coins", L("bank_note")), league);
    }

    private void DrawLanes(Pane card, TradeLeague league, List<City> members)
    {
        var inside = new HashSet<City>(members);
        var banned = new HashSet<long>(league.bans.Select(ban => ban.realm));
        ShellMap.Cities(card, 0f, 0f, card.W, card.H - 26f, "towns_league", members.Select(city => city.kingdom).Append(_realm).Distinct(), L("map_hint"),
            city => banned.Contains(city.kingdom.id) ? Rising : inside.Contains(city) ? Granted : city.kingdom == _realm ? Quay : Inland, null, inside.Contains,
            city => inside.Contains(city) ? ShellArt.Icon(city.id == league.head ? "cash_coins" : "money_bag") : null,
            city => city.GetCityName() + LM.Get("punct_colon") + (inside.Contains(city) ? L(city.id == league.head ? "league_head" : "league_member") : city.kingdom.GetKingdomName()),
            city => EmpireCraft.Scripts.UI.Windows.KingdomOverviewWindow.Open(city.kingdom),
            (map, pixels, at) => PaintLanes(map, pixels, at, league, members, banned));
        (string text, Color32 color)[] legend = { (L("league_member"), Granted), (L("lane"), Sailing), (L("lane_barred"), Barred) };
        float share = card.W / 4f, y = card.H - 22f;
        card.IconText("cash_coins", L("league_head"), 0f, y - 4f, ShellColors.Text, 14f, share);
        for (int i = 0; i < legend.Length; i++)
        {
            card.Fill((i + 1) * share, y + 4f, 10f, 10f, legend[i].color);
            card.Text(legend[i].text, (i + 1) * share + 15f, y - 2f, share - 18f, 22f, ShellColors.Text, 14f);
        }
    }

    // 盟首到各盟城画航路，到被禁之国最近的一港画断开的红线；都只走水面，绕不过去的不画
    private static void PaintLanes(RealmMiniMap.MapData map, Color32[] pixels, Dictionary<City, Vector2> at, TradeLeague league, List<City> members, HashSet<long> banned)
    {
        City head = members.FirstOrDefault(city => city.id == league.head);
        if (head == null || !at.ContainsKey(head)) return;
        int[] back = Flood(map, Shore(map, at[head]));
        if (back == null) return;
        var ends = members.Where(city => city != head && !banned.Contains(city.kingdom.id)).Select(city => (city, false)).ToList();
        foreach (long realm in banned)
            if (at.Keys.Where(city => city.kingdom.id == realm && NavySystem.IsPort(city)).OrderBy(city => (at[city] - at[head]).sqrMagnitude).FirstOrDefault() is { } port) ends.Add((port, true));
        foreach ((City city, bool barred) in ends)
        {
            if (!at.TryGetValue(city, out Vector2 spot)) continue;
            int cell = Shore(map, spot), step = 0;
            while (cell >= 0 && back[cell] >= 0)
            {
                if (!barred || step / 4 % 2 == 0) pixels[cell] = barred ? Barred : Sailing;
                step++;
                if (back[cell] == cell) break;
                cell = back[cell];
            }
        }
    }

    // 离这一点最近的水面
    private static int Shore(RealmMiniMap.MapData map, Vector2 at)
    {
        int best = -1;
        float near = float.MaxValue;
        for (int cell = 0; cell < map.Owner.Length; cell++)
        {
            if (map.Owner[cell] != -2) continue;
            float distance = (new Vector2(cell % map.Width, cell / map.Width) - at).sqrMagnitude;
            if (distance >= near) continue;
            near = distance;
            best = cell;
        }
        return best;
    }

    // 从 from 沿水面铺开，每格记着来路(自己 = 起点，-1 = 到不了)
    private static int[] Flood(RealmMiniMap.MapData map, int from)
    {
        if (from < 0) return null;
        int[] back = Enumerable.Repeat(-1, map.Owner.Length).ToArray();
        var queue = new Queue<int>();
        back[from] = from;
        queue.Enqueue(from);
        while (queue.Count > 0)
        {
            int cell = queue.Dequeue(), x = cell % map.Width;
            for (int side = 0; side < 4; side++)
            {
                int next = side == 0 ? x > 0 ? cell - 1 : -1 : side == 1 ? x < map.Width - 1 ? cell + 1 : -1 : side == 2 ? cell - map.Width : cell + map.Width;
                if (next < 0 || next >= back.Length || back[next] >= 0 || map.Owner[next] != -2) continue;
                back[next] = cell;
                queue.Enqueue(next);
            }
        }
        return back;
    }

    private void DrawGains(Pane card, List<City> members)
    {
        MerchantRules rules = MerchantRules.Config;
        card.Line(0f, 0f, card.W, "cash_coins", L("gain_trade"), F("gain_trade_value", Mathf.RoundToInt((rules.league_gain - 1f) * 100f)), ShellColors.Green, L("gain_trade_tip"));
        card.Line(0f, 32f, card.W, "great_helm", L("gain_guard"), L("gain_guard_value"), ShellColors.Green, L("gain_guard_tip"));
        card.Line(0f, 64f, card.W, "shield", L("gain_defend"), L("gain_defend_value"), ShellColors.Green, L("gain_defend_tip"));
        card.Fill(0f, 98f, card.W, 2f, ShellColors.Rule);
        card.Text(L("posts"), 0f, 102f, card.W, 22f, ShellColors.Muted, 14f);
        int own = members.Count(city => city.kingdom == _realm);
        float foot = card.H - 30f, room = foot - 6f - 126f;
        Pane list = card.Scroll(0f, 126f, card.W, room, members.Count * 32f, "towns_posts");
        List<City> sorted = members.OrderByDescending(city => city.kingdom == _realm).ThenByDescending(Merchants.Cash).ToList();
        for (int i = 0; i < sorted.Count; i++)
        {
            City city = sorted[i];
            list.Line(0f, i * 32f, card.W - 10f, "shop_sign", city.GetCityName(), city.kingdom.GetKingdomName(), city.kingdom == _realm ? ShellColors.Text : ShellColors.Muted, null,
                () => EmpireCraft.Scripts.UI.Windows.KingdomOverviewWindow.Open(city.kingdom));
        }
        card.Fill(0f, foot - 3f, card.W, 2f, ShellColors.Rule);
        card.Line(0f, foot, card.W, "flag", L("own_members"), $"{own} / {members.Count}", own > 0 ? ShellColors.Orange : ShellColors.Muted);
    }

    private void DrawBan(Pane page, float y, float width, float height, TradeLeague league)
    {
        LeagueBan ban = TradeLeagueSystem.Ban(league, _realm) ?? league.bans.FirstOrDefault();
        Kingdom target = ban == null ? null : Merchants.Realm(ban.realm);
        Pane card = page.Card(0f, y, width, height, target == null ? L("ban") : F("ban_of", target.GetKingdomName()), "broken_chain");
        float half = (card.W - 6f) / 2f, foot = card.H - 34f;
        if (target == null)
        {
            card.Text(L("ban_none"), 0f, 0f, card.W, foot - 6f, ShellColors.Muted, 15f, TextAnchor.MiddleCenter);
            bool able = TradeLeagueSystem.CanSeize(league, _realm);
            card.Button(L("act_seize"), 0f, foot, card.W, 34f, () => Act(() => TradeLeagueSystem.Seize(league, _realm)), true, able, L("act_seize"), L(able ? "act_seize_tip" : "act_seize_none"));
            return;
        }
        card.Flag(target, 0f, 2f, 62f, () => EmpireCraft.Scripts.UI.Windows.KingdomOverviewWindow.Open(target));
        card.Text(LM.Get("league_cause_" + ban.cause), 74f, 0f, 124f, 24f, ShellColors.Red, 15f);
        card.Text(F("ban_month", Date.getMonthsSince(ban.since) + 1), 74f, 24f, 124f, 20f, ShellColors.Muted, 14f);
        double most = Mathf.Max(1f, (float)global::System.Math.Max(ban.lost_league, ban.lost_realm));
        void Loss(float at, string label, double lost, Color32 tone)
        {
            card.Text(label, 204f, at, 76f, 24f, ShellColors.Text, 14f);
            card.Bar(284f, at + 7f, card.W - 284f - 70f, 10f, ((float)(lost / most), tone), ((float)(1d - lost / most), ShellColors.Trough));
            card.Text("-" + Money((long)lost), card.W - 66f, at, 66f, 24f, ShellColors.Orange, 14f, TextAnchor.MiddleRight);
        }
        Loss(0f, L("lost_realm"), ban.lost_realm, Barred);
        Loss(24f, L("lost_league"), ban.lost_league, Rich);
        card.Line(0f, 58f, card.W, "embassy", L("ban_allies"), ban.allies.Count == 0 ? L("nobody") : F("realms", ban.allies.Count), ShellColors.Text);
        card.Line(0f, 90f, card.W, "edict", L("ban_price"), F("ban_claim", Money(ban.claim)), ShellColors.Orange, L("ban_price_tip"));
        if (target == _realm)
        {
            bool can = TradeLeagueSystem.CanSettle(league, _realm);
            card.Button(L("act_settle"), 0f, foot, card.W, 34f, () => Act(() => TradeLeagueSystem.Settle(league, _realm)), false, can, L("act_settle"), L(can ? "act_settle_tip" : "act_settle_none"));
            return;
        }
        card.Button(L("act_mediate"), 0f, foot, half, 34f, () => Act(() => TradeLeagueSystem.Mediate(league, ban)), false, !ban.mediated, L("act_mediate"), L(ban.mediated ? "act_mediated" : "act_mediate_tip"));
        bool with = ban.allies.Contains(_realm.id);
        card.Button(L(with ? "act_unfollow" : "act_follow"), half + 6f, foot, half, 34f, () => Act(() => TradeLeagueSystem.Follow(ban, _realm)), true, true, L(with ? "act_unfollow" : "act_follow"), L("act_follow_tip"));
    }

    private void DrawBank(Pane card, TradeLeague league)
    {
        City head = Merchants.CityOf(league.head);
        PersonView banker = head?.LeaderPerson() ?? default;
        CityLoan loan = TradeLeagueSystem.Loan(_realm);
        long room = TradeLeagueSystem.Room(league, _realm);
        bool shunned = TradeLeagueSystem.Shunned(_realm), closed = league.bank_closed >= 0d && World.world.getCurWorldTime() < league.bank_closed;
        card.Avatar(banker, 0f, 0f, 48f, null, banker.Exists ? () => ShellPeople.Open(banker) : null, head?.kingdom);
        string credit = L(shunned ? "credit_none" : RoyalPower.Of(_realm) >= 55f ? "credit_good" : "credit_fair");
        float said = Pane.TextWidth(credit, 14f) + 4f;
        card.Text(closed ? L("bank_closed") : F("bank_room", Money(room)), 58f, 0f, card.W - 62f - said, 24f, closed ? ShellColors.Red : ShellColors.Gold, 16f);
        card.Text(F("bank_terms", Mathf.RoundToInt(MerchantRules.Config.loan_rate * 100f), MerchantRules.Config.loan_years), 58f, 25f, card.W - 58f, 20f, ShellColors.Muted, 14f);
        card.Text(credit, card.W - said, 0f, said, 24f, shunned ? ShellColors.Red : ShellColors.Green, 14f, TextAnchor.MiddleRight);
        card.Line(0f, 58f, card.W, "edict", L("debt"), loan == null ? L("debt_none")
            : F("debt_line", Money(TradeLeagueSystem.Owed(loan)), Mathf.Max(0, Mathf.CeilToInt((float)((loan.until - World.world.getCurWorldTime()) / 60d)))), loan == null ? ShellColors.Muted : ShellColors.Orange);
        MercenaryCompany idle = MercenarySystem.Idle().OrderByDescending(company => company.men).FirstOrDefault();
        if (idle != null && room > 0L)
            card.Line(0f, 90f, card.W, "great_helm", L("loan_buys"), F("loan_buys_line", idle.name, room / global::System.Math.Max(1L, MercenarySystem.Outbid(idle))), ShellColors.Text);
        float half = (card.W - 6f) / 2f, foot = card.H - 34f;
        if (loan == null)
        {
            card.Button(L("act_borrow"), 0f, foot, card.W, 34f, () => Act(() => TradeLeagueSystem.Borrow(league, _realm)), false, room > 0L, L("act_borrow"), L(room > 0L ? "act_borrow_tip" : "act_borrow_none"));
            return;
        }
        card.Button(L("act_repay"), 0f, foot, half, 34f, () => Act(() => TradeLeagueSystem.Repay(_realm)), false, TradeLeagueSystem.CanRepay(_realm), L("act_repay"), L("act_repay_tip"));
        card.Button(L("act_default"), half + 6f, foot, half, 34f, () => Act(() => TradeLeagueSystem.Default(_realm)), true, true, L("act_default"), F("act_default_tip", MerchantRules.Config.shun_years));
    }
}
