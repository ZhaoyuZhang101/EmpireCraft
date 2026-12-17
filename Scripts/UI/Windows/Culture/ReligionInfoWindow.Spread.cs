using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Shell;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Windows;

// 宗教窗口的分布、源流、圣战、编年四页
public partial class ReligionInfoWindow
{
    // ───────── 分布 ─────────
    private void DrawDistribution(Pane page)
    {
        Religion religion = _religion;
        int own = _cities.Count(city => city.kingdom?.religion == religion);
        (string, bool, UnityAction) Filter(string key, int filter) => (L(key), _distributionFilter == filter, () =>
        {
            _distributionFilter = filter;
            Refresh();
        });
        float top = RealmShell.Head(page, new[] { Filter("religion_filter_all", 0), Filter("religion_filter_state", 1), Filter("religion_filter_minority", 2) },
            ("people", Share(), ShellColors.Text, L("religion_kpi_share")), ("city", _cities.Count.ToString(), ShellColors.Text, L("religion_kpi_cities")),
            ("temple", own.ToString(), ShellColors.Gold, L("religion_kpi_state_cities")), ("houses", (_cities.Count - own).ToString(), ShellColors.Orange, L("religion_kpi_minority_cities")));
        const float left = 600f, foot = 206f;
        Pane map = page.Card(0f, top, left, page.H - top - foot - Gap, L("religion_page_distribution"), "title", L("religion_map_hint"));
        DrawMap(map, 0f, 0f, map.W, map.H);

        // 本教为国教的国家里的异教城：三种处置各几城、十年内遭过迫害的几城
        List<City> heterodox = _states.SelectMany(kingdom => kingdom.cities).Where(ReligiousTension.IsHeterodox).ToList();
        Pane tension = page.Card(0f, page.H - foot, left, foot, L("religion_card_heterodox"), "chain", heterodox.Count.ToString());
        void Row(int at, string icon, string label, string detail, int count, Color32 color) =>
            tension.Meter(0f, at * 37f + 2f, tension.W, icon, label, count / (float)Mathf.Max(1, heterodox.Count), color, count.ToString(), 120f, 44f, string.Format(detail, count));
        void PolicyRow(int at, ReligiousTension.Policy policy, string icon, Color32 color) =>
            Row(at, icon, L("religion_policy_" + policy), L("religion_heterodox_" + policy), heterodox.Count(city => ReligiousTension.PolicyOf(city.kingdom) == policy), color);
        PolicyRow(0, ReligiousTension.Policy.Intolerant, "sentencing", ShellColors.Red);
        PolicyRow(1, ReligiousTension.Policy.PollTax, "cash_coins", ShellColors.Orange);
        PolicyRow(2, ReligiousTension.Policy.Tolerant, "whiteflag", ShellColors.Green);
        Row(3, "broken_chain", L("stability_persecution_detail"), L("religion_heterodox_persecuted"), heterodox.Count(city => ReligiousPersecution.StabilityLoss(city) > 0f), ShellColors.Red);

        var holders = _cities.Where(city => city.kingdom != null).Where(city => _distributionFilter == 0 || _distributionFilter == 1 == (city.kingdom.religion == religion))
            .GroupBy(city => city.kingdom).OrderByDescending(group => group.Count()).ToList();
        Pane card = page.Card(left + Gap, top, page.W - left - Gap, page.H - top, L("religion_card_holders"), "banners", holders.Count.ToString());
        if (holders.Count == 0)
        {
            card.Empty("banners", L("religion_holders_none"));
            return;
        }
        const float row = 56f;
        Pane list = card.Scroll(0f, 0f, card.W, card.H, holders.Count * row, "religion:holders");
        for (int i = 0; i < holders.Count; i++)
        {
            Kingdom kingdom = holders[i].Key;
            int count = holders[i].Count();
            bool state = kingdom.religion == religion;
            string detail = state ? F("religion_holder_state", count) : F("religion_holder_minority", count, L("religion_policy_" + ReligiousTension.PolicyOf(kingdom)));
            Pane cell = list.Cell(0f, i * row, list.W, row - 6f);
            cell.Flag(kingdom, 8f, 5f, 56f);
            cell.Text(kingdom.GetKingdomName(), 74f, 3f, cell.W - 140f, 22f, state ? ShellColors.Gold : ShellColors.Text, 15f);
            cell.Text($"{ShareOf(kingdom):P0}", cell.W - 60f, 3f, 52f, 22f, ShellColors.Text, 15f, TextAnchor.MiddleRight);
            cell.Bar(74f, 33f, cell.W - 82f, 8f, (ShareOf(kingdom), state ? ShellColors.Gold : ShellColors.Orange));
            cell.Hit(0f, 0f, cell.W, row - 6f, () => OpenKingdom(kingdom), kingdom.GetKingdomFullName(), detail);
        }
    }

    // ───────── 源流 ─────────
    // 第四层往后不再往右伸，接着往下排
    private const int LastColumn = 3;

    private sealed class Branch
    {
        public Religion Religion;
        public int Column;
        public float Row;
        public Branch Parent;
    }

    // 排一支和它的后代，返回用到第几行；母教摆在各支的正中
    private static float Grow(Religion religion, Branch parent, int depth, float row, List<Branch> into, HashSet<Religion> seen)
    {
        if (!seen.Add(religion)) return row;
        var own = new Branch { Religion = religion, Column = Mathf.Min(depth, LastColumn), Parent = parent };
        into.Add(own);
        float from = row;
        if (depth >= LastColumn) row += 1f;
        foreach (Religion child in ReligionDisplay.Children(religion)) row = Grow(child, own, depth + 1, row, into, seen);
        if (row <= from) row = from + 1f;
        own.Row = depth >= LastColumn ? from : (from + row - 1f) / 2f;
        return row;
    }

    private void DrawLineage(Pane page)
    {
        Religion religion = _religion, root = religion;
        for (int depth = 0; depth < 8 && ReligionDisplay.Parent(root) is Religion parent; depth++) root = parent;
        var branches = new List<Branch>();
        float rows = Grow(root, null, 0, 0f, branches, new HashSet<Religion>());
        var absorbed = root.GetOrCreate().Absorbed ?? new List<ReligionExtension.ReligionEventData>();
        if (!ReligionDisplay.Alive(_branch) || branches.All(branch => branch.Religion != _branch)) _branch = religion;
        float top = RealmShell.Head(page, Array.Empty<(string, bool, UnityAction)>(), ("tablet", (branches.Count - 1).ToString(), ShellColors.Text, L("religion_row_children")),
            ("chain", absorbed.Count.ToString(), ShellColors.Text, L("religion_card_absorbed")));

        const float side = 280f, merged = 160f, step = 84f, height = 66f, link = 34f;
        float left = page.W - side - Gap, tall = page.H - top - (absorbed.Count > 0 ? merged + Gap : 0f), need = rows * step;
        Pane tree = page.Card(0f, top, left, tall, L("religion_page_lineage"), "tablet", F("religion_lineage_summary", branches.Count - 1, absorbed.Count));
        Pane board = tree.Scroll(0f, 0f, tree.W, tree.H, need, "religion:tree");
        int columns = branches.Max(branch => branch.Column) + 1;
        float width = Mathf.Min(200f, (board.W - link * (columns - 1)) / columns), x0 = (board.W - columns * width - (columns - 1) * link) / 2f,
            y0 = Mathf.Max(0f, (board.H - need) / 2f) + (step - height) / 2f;
        float X(Branch branch) => x0 + branch.Column * (width + link);
        float Y(Branch branch) => y0 + branch.Row * step;
        foreach (Branch branch in branches)
        {
            if (branch.Parent == null) continue;
            float middle = X(branch) - link / 2f, b = Y(branch) + height / 2f, a = Y(branch.Parent) + height / 2f;
            if (branch.Column != branch.Parent.Column)
            {
                float from = X(branch.Parent) + width;
                board.Fill(from, a, middle - from, 2f, ShellColors.Muted);
            }
            board.Fill(middle, Mathf.Min(a, b), 2f, Mathf.Abs(a - b) + 2f, ShellColors.Muted);
            board.Fill(middle, b, X(branch) - middle, 2f, ShellColors.Muted);
        }
        foreach (Branch branch in branches)
        {
            Religion item = branch.Religion;
            Pane cell = board.Cell(X(branch), Y(branch), width, height, item == _branch);
            cell.Fill(2f, 2f, 5f, height - 4f, ReligionDisplay.MainColor(item));
            cell.Picture(ReligionBadge.Of(item), 13f, (height - 36f) / 2f, 36f, 36f);
            cell.Text(item.name, 55f, 10f, width - 61f, 24f, item == religion ? ShellColors.Gold : ShellColors.Text, 15f);
            cell.Text($"{HistoryDateFormatter.GetYear(BornAt(item))} · {F("religion_state_cities", item.cities?.Count ?? 0)}", 55f, 34f, width - 61f, 20f, ShellColors.Muted, 13f);
            cell.Hit(0f, 0f, width, height, () =>
            {
                _branch = item;
                Refresh();
            }, item.name, TreeDetail(item));
        }
        if (absorbed.Count > 0)
        {
            Pane card = page.Card(0f, page.H - merged, left, merged, L("religion_card_absorbed"), "chain", absorbed.Count.ToString());
            Pane list = card.Scroll(0f, 0f, card.W, card.H, (absorbed.Count + 1) / 2 * 30f, "religion:absorbed");
            int at = 0;
            foreach (ReligionExtension.ReligionEventData entry in Enumerable.Reverse(absorbed))
            {
                list.Line(at % 2 * (list.W / 2f + 4f), at / 2 * 30f, list.W / 2f - 8f, "tablet", entry.text, F("religion_absorbed_at", HistoryDateFormatter.GetYear(entry.at)),
                    ShellColors.Muted, entry.text);
                at++;
            }
        }
        DrawBranch(page.Card(left + Gap, top, side, page.H - top, _branch.name, ReligionBadge.Of(_branch), _branch == religion ? L("religion_this") : null, true), _branch);
    }

    private static double BornAt(Religion religion)
    {
        var data = religion.GetOrCreate();
        return data.ParentReligionId >= 0 ? data.SplitAt : religion.data.created_time;
    }

    private static string TreeDetail(Religion religion)
    {
        int cities = religion.cities?.Count ?? 0;
        string year = HistoryDateFormatter.GetYear(BornAt(religion));
        return religion.GetOrCreate().ParentReligionId >= 0 ? F("religion_tree_split", ReligionDisplay.SplitCause(religion), year, cities) : F("religion_tree_native", year, cities);
    }

    // 点中的那一支：何时分出、城与信众与国、与母教还打不打、缘由与发端、它自己分出几支宗教改革
    private void DrawBranch(Pane card, Religion branch)
    {
        Religion parent = ReligionDisplay.Parent(branch);
        float people = 0f;
        foreach (City city in World.world.cities.list)
            if (city?.data != null && !city.isRekt() && city.religion == branch) people += city.CountLivingPopulation();
        int states = World.world.kingdoms.list.Count(kingdom => kingdom?.data != null && !kingdom.isRekt() && !kingdom.wild && kingdom.religion == branch);
        card.Picture(ReligionBadge.Of(branch), (card.W - 84f) / 2f, 2f, 84f, 84f);
        float y = 100f;
        void Row(string icon, string label, string value, Color32? color = null)
        {
            card.Line(0f, y, card.W, icon, label, value, color, value);
            y += 30f;
        }
        void Say(string text)
        {
            if (string.IsNullOrEmpty(text) || y + ShellText.HeightOf(text, card.W, 14f) > card.H - 40f) return;
            y += card.Paragraph(0f, y, card.W, text, ShellColors.Muted, 14f) + 6f;
        }
        card.Fill(0f, y - 6f, card.W, 2f, ShellColors.Rule);
        Row("calendar", L(parent != null ? "religion_tip_children" : "religion_event_kind_0"), HistoryDateFormatter.GetYear(BornAt(branch)));
        Row("city", L("religion_kpi_cities"), (branch.cities?.Count ?? 0).ToString());
        Row("people", L("world_religions_people"), UIHelper.ShortCount(people));
        Row("banners", L("religion_kpi_states"), states.ToString());
        Row("compass", L("religion_tip_type"), ReligionDisplay.FaithName(branch));
        if (parent != null)
        {
            bool heretic = ReligionDisplay.Heretic(branch, out string until);
            Row("swords", parent.name, heretic ? F("religion_branch_heretic", until) : L("religion_branch_peace"), heretic ? ShellColors.Red : ShellColors.Green);
            card.Fill(0f, y + 2f, card.W, 2f, ShellColors.Rule);
            y += 10f;
            Row("broken_chain", L("religion_row_split_cause"), ReligionDisplay.SplitCause(branch), ShellColors.Purple);
            Say(ReligionDisplay.OriginText(branch));
            if (ReligionFaith.IsPapal(parent) && PapacySystem.Reformations(parent).Contains(branch)) Say(ReligionDisplay.ReformationDetail(branch));
        }
        if (ReligionFaith.IsPapal(branch))
        {
            List<Religion> reforms = PapacySystem.Reformations(branch);
            Row("book", L("religion_card_reformation"), reforms.Count.ToString(), ShellColors.Purple);
            if (reforms.Count == 0) Say(L("religion_reformation_none"));
        }
        if (branch != _religion) card.Button(L("religion_view_this"), 0f, card.H - 34f, card.W, 34f, () => Open(branch, Page.Lineage));
    }

    // ───────── 圣战与骑士团 ─────────
    private void DrawHolyWar(Pane page)
    {
        Religion religion = _religion;
        if (!ReligionFaith.WagesHolyWar(religion))
        {
            page.Empty("swords", L("religion_no_holywar_hint"));
            return;
        }
        var data = religion.GetOrCreate();
        War active = PapacySystem.ActiveCrusade(religion);
        List<KnightOrderData> orders = PapacySystem.Orders(religion).ToList();
        City target = PapacySystem.CallsHolyWar(religion) ? PapacySystem.CrusadeCity(religion) : null;
        float top = RealmShell.Head(page, Array.Empty<(string, bool, UnityAction)>(), ("swords", ReligionDisplay.HolyWarName(religion), ShellColors.Gold, null),
            ("calendar", data.CrusadeCount.ToString(), ShellColors.Text, L("religion_kpi_crusades")),
            ("whiteflag", data.CrusadeLosses.ToString(), data.CrusadeLosses > 0 ? ShellColors.Red : ShellColors.Green, L("religion_kpi_crusade_losses")),
            ("helmet", orders.Count.ToString(), ShellColors.Cyan, L("papacy_orders_title")));
        const float left = 520f;
        Pane card = page.Card(0f, top, left, page.H - top, L("religion_card_crusade"), "swords", active?.data.name, active != null);
        var focus = new HashSet<Kingdom>();
        float y;
        if (active != null)
        {
            void Side(Kingdom kingdom, int count, float x)
            {
                if (kingdom == null) return;
                card.Flag(kingdom, x + 20f, 0f, 120f, () => OpenKingdom(kingdom));
                card.Text(kingdom.GetKingdomName(), x, 90f, 160f, 24f, ShellColors.Text, 15f, TextAnchor.MiddleCenter);
                card.Text(F("religion_side_realms", count), x, 112f, 160f, 20f, ShellColors.Muted, 13f, TextAnchor.MiddleCenter);
            }
            Side(active.main_attacker, active._list_attackers.Count, 0f);
            Side(active.main_defender, active._list_defenders.Count, card.W - 160f);
            card.Icon("swords", (card.W - 56f) / 2f, 16f, 56f);
            card.Hit(160f, 0f, card.W - 320f, 132f, null, active.data.name, F("religion_crusade_sides_value", active.main_attacker?.GetKingdomName() ?? "—", active._list_attackers.Count,
                active.main_defender?.GetKingdomName() ?? "—", active._list_defenders.Count));
            foreach (Kingdom side in active._list_attackers.Concat(active._list_defenders))
                if (side != null) focus.Add(side);
            y = 144f;
        }
        else
        {
            double ready = PapacySystem.CrusadeReadyAt(religion);
            card.Icon("swords", (card.W - 56f) / 2f, 4f, 56f, true);
            card.Text(World.world.getCurWorldTime() < ready ? F("religion_crusade_cooldown", HistoryDateFormatter.GetYear(ready)) : L("papacy_crusade_idle"),
                0f, 66f, card.W, 26f, ShellColors.Muted, 15f, TextAnchor.MiddleCenter);
            focus.UnionWith(_states);
            y = 102f;
        }
        if (target != null)
        {
            card.Line(0f, y, card.W, "sun", L("religion_crusade_city"), target.kingdom != null ? $"{target.name} · {target.kingdom.GetKingdomName()}" : target.name, ShellColors.Red, null,
                () => CultureNav.OpenCity(target));
            y += 36f;
        }
        ShellMap.Realms(card, 0f, y, card.W, card.H - y, "religion:war:" + religion.id, focus, L("mini_map_zoom_hint"), kingdom => kingdom.GetKingdomFullName(), OpenKingdom);

        Pane board = page.Card(left + Gap, top, page.W - left - Gap, page.H - top, L("papacy_orders_title"), "helmet", orders.Count.ToString());
        if (orders.Count == 0)
        {
            board.Empty("helmet", L("papacy_orders_hint"));
            return;
        }
        const float row = 96f;
        Pane list = board.Scroll(0f, 0f, board.W, board.H, orders.Count * row, "religion:orders");
        for (int i = 0; i < orders.Count; i++)
        {
            KnightOrderData order = orders[i];
            List<CorpsData> corps = PapacySystem.OrderCorps(order);
            Kingdom host = PapacySystem.Host(order);
            string men = UIHelper.ShortCount(corps.Sum(item => item.strength)), master = PapacySystem.GrandMasterName(order);
            Pane cell = list.Cell(0f, i * row, list.W, row - 6f);
            cell.Icon("helmet", 10f, 24f, 42f);
            cell.Text(order.name, 64f, 6f, cell.W - 150f, 24f, ShellColors.Gold);
            cell.Text($"{master} · {host?.GetKingdomName() ?? L("label_none")}", 64f, 30f, cell.W - 150f, 22f, ShellColors.Muted, 14f);
            cell.IconText("flag", corps.Count.ToString(), 62f, 56f, ShellColors.Text, 15f, 40f);
            cell.IconText("people", men, 144f, 56f, ShellColors.Text, 15f, 60f);
            cell.IconText("ingots", MoneyDisplay.Format(order.treasury), 246f, 56f, ShellColors.Text, 15f, 100f);
            if (host != null) cell.Flag(host, cell.W - 74f, 22f, 62f);
            cell.Hit(0f, 0f, cell.W, row - 6f, host != null ? () => OpenKingdom(host) : null, order.name,
                F("papacy_order_detail", master, host?.GetKingdomName() ?? L("label_none"), corps.Count, men, MoneyDisplay.Format(order.treasury)));
        }
    }

    // ───────── 编年 ─────────
    private void DrawChronicle(Pane page)
    {
        List<ReligionExtension.ReligionEventData> events = ReligionChronicle.Events(_religion);
        (string, bool, UnityAction) Filter(int kind) => (kind < 0 ? L("religion_filter_all") : ReligionDisplay.KindName(kind), _chronicleKind == kind, () =>
        {
            _chronicleKind = kind;
            Refresh();
        });
        float top = RealmShell.Head(page, new[]
        {
            Filter(-1), Filter(ReligionChronicle.KindPapacy), Filter(ReligionChronicle.KindHolyWar), Filter(ReligionChronicle.KindSchism), Filter(ReligionChronicle.KindConversion),
            Filter(ReligionChronicle.KindSyncretism)
        }, ("book", F("religion_chronicle_count", events.Count), ShellColors.Text, null));
        List<ReligionExtension.ReligionEventData> shown = Enumerable.Reverse(events).Where(entry => _chronicleKind < 0 || entry.kind == _chronicleKind).ToList();
        Pane card = page.Card(0f, top, page.W, page.H - top, L("religion_card_chronicle"), "book", shown.Count.ToString());
        if (shown.Count == 0)
        {
            card.Empty("book", L("religion_chronicle_none"));
            return;
        }
        const float row = 36f;
        Pane list = card.Scroll(0f, 0f, card.W, card.H, shown.Count * row, "religion:chronicle:" + _chronicleKind);
        // 左边一条年线，一件事一个图标
        list.Fill(143f, 14f, 2f, (shown.Count - 1) * row, ShellColors.Rule);
        for (int i = 0; i < shown.Count; i++)
        {
            ReligionExtension.ReligionEventData entry = shown[i];
            string year = HistoryDateFormatter.GetYear(entry.at);
            list.Text(year, 0f, i * row, 122f, 28f, ShellColors.Muted, 14f, TextAnchor.MiddleRight);
            list.Icon(KindIcon(entry.kind), 130f, i * row);
            list.Text(entry.text, 170f, i * row, list.W - 176f, 28f, Ink(ReligionDisplay.KindHex(entry.kind)), 15f);
            list.Hit(0f, i * row, list.W, 28f, null, $"{year} · {ReligionDisplay.KindName(entry.kind)}", entry.text);
        }
    }
}
