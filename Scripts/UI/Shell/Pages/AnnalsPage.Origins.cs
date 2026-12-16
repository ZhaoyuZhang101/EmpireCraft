using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.System;
using EmpireCraft.Scripts.UI.Windows;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Shell.Pages;

// 国史·源流(参考稿 z01，用户 2026-12-16 认可)：一国一条按年份往右长，线从母国引出，线头的图标是缘由；
// 往上看它从哪一国来，往下看它之后的各国怎么来的。右边是点着的那一国：从何而来、开国之君、承前朝之地、大事。账见 RealmLedger
public sealed partial class AnnalsPage
{
    private const float TreeWide = 722f, BranchStep = 58f, BarHeight = 44f;
    // 往上数几代母国、图上至多几行、存国不到几年又没有后继的不画
    private const int ElderRealms = 3, TreeRows = 60;
    private const double PassingYears = 3d;

    // 源流里点着的国(RealmEntry.n)；0 = 本国
    private int _realm;

    private static readonly Dictionary<string, string> CauseIcons = new()
    {
        ["dynasty"] = "seal", ["enfeoff"] = "chain", ["revolt"] = "heat_flag", ["split"] = "broken_chain", ["warlord"] = "military", ["royal"] = "tablet",
        ["gentry"] = "gentry", ["revolution"] = "heat_flag", ["faith"] = "temple", ["tribe"] = "banners", ["citystate"] = "city", ["puppet"] = "staff",
        ["colony"] = "sailboat", ["inherit"] = "phoenix", ["settle"] = "houses", ["founded"] = "crown"
    };

    private static string CauseIcon(string cause) => CauseIcons.TryGetValue(cause ?? "", out string icon) ? icon : "banners";

    private static string CauseText(string cause) => LM.Get("realm_cause_" + (string.IsNullOrEmpty(cause) ? "unknown" : cause));

    private static string YearOf(double time) => string.Format(LM.Get("clan_lineage_year"), Date.getYear(Math.Max(0d, time)));

    private static double Now => World.world.getCurWorldTime();

    // 这一国(帝国的各朝都算)在账上的几条；同一国改过朝代的连着算
    private HashSet<int> OwnRealms()
    {
        var own = new HashSet<int>();
        foreach (RealmEntry entry in RealmLedger.Realms)
            if (_annals.EmpireId >= 0 && entry.empires?.Contains(_annals.EmpireId) == true) own.Add(entry.n);
        RealmEntry at = RealmLedger.Of(_annals.Kingdom);
        for (int guard = 0; at != null && guard < 64; guard++)
        {
            own.Add(at.n);
            at = at.cause == "dynasty" ? RealmLedger.Get(at.mother) : null;
        }
        return own;
    }

    private static Color32 RealmColor(RealmEntry entry) => entry.flag != null ? ShellArt.Nation(entry.flag) : ShellArt.Nation(LivingRealm(entry));

    private static Kingdom LivingRealm(RealmEntry entry)
    {
        if (entry == null || entry.to >= 0d || entry.realm <= 0) return null;
        Kingdom kingdom = World.world.kingdoms.get(entry.realm);
        return kingdom?.data == null || kingdom.isRekt() ? null : kingdom;
    }

    private static void RealmFlag(Pane pane, RealmEntry entry, float x, float y, float width)
    {
        Sprite flag = entry.flag != null ? KingdomFlagSystem.PictureOf(entry.flag, false) : null;
        Kingdom alive = LivingRealm(entry);
        float height = width * 86f / 120f;
        if (flag != null) pane.Picture(flag, x, y, width, height);
        else if (alive != null) pane.Flag(alive, x, y, width);
        else pane.Icon("banners", x + (width - 28f) / 2f, y + (height - 28f) / 2f, 28f, true);
    }

    private static string EndText(RealmEntry entry)
    {
        if (entry.to < 0d) return "";
        string by = RealmLedger.Get(entry.ender)?.name ?? entry.ender_name ?? "";
        if (by.Length == 0) return LM.Get("realm_end_vanished");
        return string.Format(LM.Get("realm_end_" + (entry.end is "dynasty" or "conquered" ? entry.end : "annexed")), by);
    }

    private static string Span(RealmEntry entry) =>
        entry.to < 0d ? string.Format(LM.Get("realm_since"), YearOf(entry.from)) : $"{YearOf(entry.from)} — {YearOf(entry.to)}";

    private void PickRealm(int n)
    {
        if (_realm == n) return;
        _realm = n;
        _redraw();
    }

    private void DrawOrigins(Pane page, float top)
    {
        HashSet<int> own = OwnRealms();
        float height = page.H - top;
        List<RealmLedgerRules.Branch> rows = RealmLedgerRules.Tree(RealmLedger.Realms, own, ElderRealms, TreeRows, PassingYears * 60d, out int hidden);
        if (rows.Count == 0)
        {
            page.Card(0f, top, page.W, height, LM.Get("annals_origins"), "tablet").Empty("tablet", LM.Get("annals_origins_none"));
            return;
        }
        RealmEntry picked = rows.FirstOrDefault(row => row.Realm.n == _realm)?.Realm ?? rows.Last(row => row.Own).Realm;
        DrawBranches(page.Card(0f, top, TreeWide, height, LM.Get("annals_origins"), "tablet",
            hidden > 0 ? string.Format(LM.Get("annals_origins_hidden"), hidden) : null), rows, picked);
        DrawRealm(page.Card(TreeWide + 8f, top, page.W - TreeWide - 8f, height, picked.name, "banners", null, true), picked, own);
    }

    private void DrawBranches(Pane card, List<RealmLedgerRules.Branch> rows, RealmEntry picked)
    {
        double from = rows.Min(row => row.Realm.from), to = Math.Max(from + 60d, rows.Max(row => row.Realm.to < 0d ? Now : row.Realm.to));
        float content = rows.Count * BranchStep + 8f, wide = card.W - 16f;
        float X(double time) => (float)((time - from) / (to - from)) * wide;
        // 年份刻度：五六条，取整
        double step = Step((to - from) / 360d);
        Pane rule = card.Sub(0f, 0f, card.W, 22f, "Rule");
        Pane chart = card.Scroll(0f, 24f, card.W, card.H - 24f, content, "annals_origins");
        for (double year = Math.Ceiling(from / 60d / step) * step; year * 60d < to; year += step)
        {
            float x = X(year * 60d);
            chart.Fill(x, 0f, 2f, Mathf.Max(content, card.H - 24f), ShellColors.Rule);
            if (x < wide - 64f) rule.Text(YearOf(year * 60d), x + 4f, 0f, 70f, 20f, ShellColors.Muted, 13f);
        }
        var at = rows.ToDictionary(row => row.Realm.n);
        // 先画线，条压在上面
        foreach (RealmLedgerRules.Branch row in rows)
            if (row.Realm.mother > 0 && at.TryGetValue(row.Realm.mother, out RealmLedgerRules.Branch mother) && mother.Row < row.Row)
            {
                float start = mother.Row * BranchStep + BarHeight;
                chart.Fill(Mathf.Min(X(row.Realm.from), wide - 10f) + 8f, start, 3f, row.Row * BranchStep - start + 6f, RealmColor(mother.Realm));
            }
        foreach (RealmLedgerRules.Branch row in rows)
        {
            RealmEntry entry = row.Realm;
            bool linked = entry.mother > 0 && at.ContainsKey(entry.mother);
            float left = Mathf.Min(X(entry.from), wide - 10f), right = X(entry.to < 0d ? to : entry.to), y = row.Row * BranchStep, lead = linked ? 28f : 6f;
            float width = Mathf.Max(10f, right - left - 2f), name = Pane.TextWidth(entry.name);
            Color32 color = RealmColor(entry);
            Pane bar = chart.Sub(left, y, width, BarHeight, "Realm");
            bar.Fill(0f, 0f, width, BarHeight, entry == picked ? ShellColors.Gold : row.Own ? ShellColors.Brass : ShellColors.Edge);
            bar.Fade(2f, 2f, width - 4f, BarHeight - 4f, ShellColors.Shade(color, 1.2f), ShellColors.Shade(color, 0.8f), false);
            bool inside = width > lead + 54f + name;
            if (width > lead + 46f) RealmFlag(bar, entry, lead, 8f, 40f);
            if (inside) bar.Text(entry.name, lead + 48f, 0f, name + 4f, BarHeight, ShellColors.Hex(0xFFEFC4));
            if (linked)
            {
                chart.Fill(left - 8f, y + 6f, 32f, 32f, ShellColors.Trim);
                chart.Fill(left - 6f, y + 8f, 28f, 28f, ShellColors.Trough);
                chart.Icon(CauseIcon(entry.cause), left - 6f, y + 8f);
            }
            // 条外头：写不下的国名、怎么没的；右边放不下就不写，悬停里有
            string tail = (inside ? "" : entry.name) + (entry.to >= 0d ? (inside ? "" : " · ") + EndText(entry) : "");
            float gap = linked && width < 26f ? 30f : width + 6f, measure = Pane.TextWidth(tail, 14f) + 4f;
            if (tail.Length > 0 && left + gap + measure <= wide) chart.Text(tail, left + gap, y, measure, BarHeight, ShellColors.Muted, 14f);
            int n = entry.n;
            RealmEntry elder = RealmLedger.Get(entry.mother);
            chart.Hit(left - (linked ? 8f : 0f), y, Mathf.Max(34f, width + 8f), BarHeight, () => PickRealm(n), entry.name,
                Span(entry) + "\n" + (elder != null ? elder.name + " · " : "") + CauseText(entry.cause) + (entry.to >= 0d ? "\n" + EndText(entry) : ""));
        }
    }

    private static double Step(double raw)
    {
        foreach (double next in new[] { 1d, 2d, 5d, 10d, 20d, 50d, 100d, 200d, 500d, 1000d })
            if (next >= raw) return next;
        return 2000d;
    }

    // ───────── 点着的一国 ─────────
    private void DrawRealm(Pane card, RealmEntry entry, HashSet<int> own)
    {
        RealmFlag(card, entry, 0f, 0f, 76f);
        card.Text(Span(entry), 88f, 2f, card.W - 88f, 24f, ShellColors.Text, 15f);
        card.Text(entry.to >= 0d ? EndText(entry) : string.Format(LM.Get("annals_peak"), entry.peak), 88f, 28f, card.W - 88f, 22f, ShellColors.Muted, 14f);
        float y = 64f;
        card.Text(LM.Get("realm_whence"), 0f, y, card.W, 22f, ShellColors.Gold, 14f);
        y += 24f;
        RealmEntry mother = RealmLedger.Get(entry.mother);
        Pane source = card.Cell(0f, y, card.W, 48f);
        if (mother != null) RealmFlag(source, mother, 8f, 10f, 40f);
        else source.Icon("banners", 10f, 10f, 28f, true);
        source.Text(mother?.name ?? CauseText(entry.cause), 56f, mother != null ? 3f : 13f, card.W - 98f, 22f, mother != null ? ShellColors.Text : ShellColors.Muted, 15f);
        if (mother != null)
        {
            source.Text(CauseText(entry.cause), 56f, 24f, card.W - 98f, 20f, ShellColors.Muted, 14f);
            source.Icon(CauseIcon(entry.cause), card.W - 38f, 10f);
            source.Hit(0f, 0f, card.W, 48f, () => PickRealm(mother.n), mother.name, Span(mother));
        }
        y += 56f;

        PersonalClanIdentity founder = SpecificClanManager.getPerson(entry.founder);
        if (founder != null || !string.IsNullOrEmpty(entry.founder_name))
        {
            PersonalClanIdentity father = founder == null ? null : SpecificClanManager.getPerson(founder.father);
            card.Avatar(founder != null ? PersonView.Of(founder) : default, 0f, y, 52f, null, founder == null ? null : () => ShellPeople.Open(PersonView.Of(founder)));
            card.Text(founder?.name ?? entry.founder_name, 62f, y + 3f, card.W - 62f, 24f, ShellColors.Gold);
            card.Text(father != null ? string.Format(LM.Get("realm_founder_son"), father.name) : LM.Get("realm_founder"), 62f, y + 27f, card.W - 62f, 22f,
                ShellColors.Muted, 14f);
            y += 62f;
        }
        // 承前朝之地：母国极盛时的城，亡时有几座归它
        int held = mother?.heirs?.FirstOrDefault(share => share.n == entry.n)?.cities ?? 0, whole = Math.Max(held, mother?.land?.Count ?? 0);
        if (held > 0)
        {
            card.Text(string.Format(LM.Get("realm_heir_land"), mother.name), 0f, y, card.W, 22f, ShellColors.Gold, 14f);
            card.IconText("city", $"{held} / {whole}", 0f, y + 23f, ShellColors.Green);
            card.Bar(112f, y + 33f, card.W - 112f, 9f, (held / (float)whole, ShellColors.For));
            y += 58f;
        }
        List<(double at, string icon, string text)> deeds = RealmDeeds(entry);
        float end = card.H - 42f;
        if (end - y > 40f)
        {
            Pane list = card.Scroll(0f, y, card.W, end - y, deeds.Count * 32f, "annals_realm_" + entry.n);
            for (int i = 0; i < deeds.Count; i++)
            {
                list.Icon(deeds[i].icon, 0f, i * 32f + 2f);
                string year = YearOf(deeds[i].at);
                float date = Pane.TextWidth(year, 13f) + 4f;
                list.Text(deeds[i].text, 34f, i * 32f, list.W - 40f - date, 32f, ShellColors.Text, 14f);
                list.Text(year, list.W - date, i * 32f, date, 32f, ShellColors.Muted, 13f, TextAnchor.MiddleRight);
                list.Hit(0f, i * 32f, list.W, 32f, null, year, deeds[i].text);
            }
        }
        bool here = own.Contains(entry.n);
        Action open = here ? () => SetTab(Lineage) : OpenAnnals(entry);
        card.Buttons(0f, card.H - 34f, card.W, 34f, (LM.Get("realm_open_annals"), () => open?.Invoke(), false, open != null, null),
            (LM.Get("realm_founder"), () => SpecificClanWindow.ShowFor(founder, SpecificClanWindow.Page.Descent), true, founder != null, null));
    }

    private static Action OpenAnnals(RealmEntry entry)
    {
        if (LivingRealm(entry) is Kingdom alive) return () => EmpireHistoryWindow.Open(alive);
        long empire = entry.empires is { Count: > 0 } ? entry.empires[entry.empires.Count - 1] : -1L;
        bool known = empire >= 0 && (EmpireCraft.Scripts.Layer.FallenEmpireRecords.Records.Exists(record => record?.id == empire) ||
                                     ModClass.ALL_HISTORY_DATA?.ContainsKey(empire) == true);
        return known ? () => EmpireHistoryWindow.Open(empire) : null;
    }

    // 大事全照账：立国、称帝、称臣、灭国并国、分出的国、自己怎么没的
    private static List<(double at, string icon, string text)> RealmDeeds(RealmEntry entry)
    {
        var deeds = new List<(double at, string icon, string text)> { (entry.from, CauseIcon(entry.cause), CauseText(entry.cause)) };
        if (entry.empire_at > entry.from + 1d) deeds.Add((entry.empire_at, "crown", LM.Get("realm_deed_empire")));
        foreach (RealmEntry other in RealmLedger.Realms)
        {
            if (other.n == entry.n) continue;
            if (other.ender == entry.n && other.end is "conquered" or "annexed" && other.ender == entry.n)
            {
                bool war = other.end == "conquered";
                deeds.Add((other.to, war ? "swords" : "city", string.Format(LM.Get(war ? "realm_deed_conquer" : "realm_deed_annex"), other.name)));
            }
            if (other.mother == entry.n && other.cause != "dynasty") deeds.Add((other.from, CauseIcon(other.cause), $"{other.name} · {CauseText(other.cause)}"));
        }
        foreach (RealmTie tie in RealmLedger.Ties)
            if (tie.b == entry.n && tie.kind != RealmLedgerRules.War && RealmLedger.Get(tie.a) is RealmEntry lord)
                deeds.Add((tie.from, BondOf(tie.kind).icon, $"{lord.name} · {LM.Get("realm_tie_" + tie.kind)}"));
        if (entry.to >= 0d) deeds.Add((entry.to, entry.end == "dynasty" ? "seal" : "broken_chain", EndText(entry)));
        return deeds.OrderBy(deed => deed.at).ToList();
    }
}
