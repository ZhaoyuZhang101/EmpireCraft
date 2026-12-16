using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Shell.Pages;

// 国史·往来(参考稿 z02，用户 2026-12-16 认可)：上面一排历代君主，下面一国一行，颜色是那些年与本国的名分，尽头写怎么断的；
// 点一国，底下一张张列出两国的始末。名分的颜色图标与属国页一致。账见 RealmLedger
public sealed partial class AnnalsPage
{
    private const float NameWide = 158f, TieRow = 46f, StoryHeight = 188f;
    private const int StoryCards = 6;

    // 只看哪一种名分；点着哪一国；始末翻到第几页(-1 = 最后一页)
    private string _bond;
    private int _other, _storyPage = -1;

    private static (string icon, Color32 color) BondOf(string kind) => kind switch
    {
        RealmLedgerRules.Member => ("crown", ShellColors.Hex(0xA5432F)),
        RealmLedgerRules.Puppet => ("staff", ShellColors.Hex(0xA25468)),
        RealmLedgerRules.Colony => ("sailboat", ShellColors.Hex(0x6D4A7C)),
        RealmLedgerRules.Tribute => ("envoy", ShellColors.Hex(0xB08A3E)),
        RealmLedgerRules.War => ("swords", ShellColors.Hex(0x7C2018)),
        _ => ("chain", ShellColors.Hex(0x4A7F86))
    };

    // 怎么断的：图标；罢兵、换了名分的不标在行尾
    private static string EndIcon(string end) => end switch
    {
        "destroyed" or "lost" => "swords", "merged" => "city", "revolt" or "seceded" or "lapsed" or "free" or "lordless" => "broken_chain", _ => null
    };

    // 亡于第三国的写亡于谁(行的这一国亡了写它的，不然写对方的)
    private static string TieEnd(RealmTie tie, RealmEntry other)
    {
        if (tie.end == "lost")
        {
            RealmEntry gone = other.to >= 0d ? other : RealmLedger.Get(tie.a == other.n ? tie.b : tie.a);
            return gone == null ? "" : EndText(gone);
        }
        return tie.end is null or "turned" ? "" : LM.Get("realm_tie_end_" + tie.end);
    }

    private void SiftBond(string kind)
    {
        _bond = _bond == kind ? null : kind;
        _redraw();
    }

    private double EndOfTime => _annals.Fallen is { fallen_at: >= 0d } ? _annals.Fallen.fallen_at : Now;

    private void DrawTies(Pane page, float top)
    {
        HashSet<int> own = OwnRealms();
        int Foreign(RealmTie tie) => own.Contains(tie.a) ? tie.b : tie.a;
        // 先按往来的年头(只打过仗的打三折)，眼下还有名分的在前
        double Weight(RealmTie tie) => ((tie.to < 0d ? Now : tie.to) - tie.from) * (tie.kind == RealmLedgerRules.War ? 0.3d : 1d);
        List<RealmTie> all = RealmLedger.Ties.Where(tie => own.Contains(tie.a) != own.Contains(tie.b)).ToList();
        var groups = all.GroupBy(Foreign).Select(group => (realm: RealmLedger.Get(group.Key), ties: group.OrderBy(tie => tie.from).ToList()))
            .Where(group => group.realm != null && (_bond == null || group.ties.Any(tie => tie.kind == _bond)))
            .OrderByDescending(group => group.ties.Any(tie => tie.to < 0d)).ThenByDescending(group => group.ties.Sum(Weight)).ToList();
        if (groups.Count == 0)
        {
            page.Card(0f, top, page.W, page.H - top, LM.Get("annals_ties"), "envoy").Empty("envoy", LM.Get("annals_ties_none"));
            return;
        }
        int chosen = Math.Max(0, groups.FindIndex(group => group.realm.n == _other));

        Pane card = page.Card(0f, top, page.W, page.H - top - StoryHeight - 8f, LM.Get("annals_ties"), "envoy");
        // 图例在卡头右边
        float right = page.W - Pane.CardPadX;
        foreach (string kind in RealmLedgerRules.Kinds.Where(kind => all.Any(tie => tie.kind == kind)).Reverse())
        {
            string label = LM.Get("realm_tie_" + kind);
            float wide = Pane.TextWidth(label, 14f) + 4f;
            page.Text(label, right - wide, top + 6f, wide, 24f, ShellColors.Text, 14f);
            page.Fill(right - wide - 24f, top + 12f, 18f, 12f, BondOf(kind).color);
            right -= wide + 37f;
        }

        double to = EndOfTime, from = all.Min(tie => tie.from);
        foreach (RealmEntry entry in RealmLedger.Realms)
            if (own.Contains(entry.n)) from = Math.Min(from, entry.from);
        to = Math.Max(to, from + 60d);
        float track = card.W - NameWide - 18f;
        float X(double time) => NameWide + Mathf.Clamp01((float)((time - from) / (to - from))) * track;
        DrawReignBand(card, from, to, X);
        Pane list = card.Scroll(0f, 36f, card.W, card.H - 36f, groups.Count * (TieRow + 4f), "annals_ties");
        for (int i = 0; i < groups.Count; i++)
        {
            (RealmEntry realm, List<RealmTie> ties) = groups[i];
            Pane row = list.Cell(0f, i * (TieRow + 4f), list.W, TieRow, i == chosen);
            RealmFlag(row, realm, 8f, 9f, 40f);
            row.Text(realm.name, 54f, 0f, NameWide - 58f, TieRow, realm.to < 0d ? ShellColors.Text : ShellColors.Muted, 15f);
            foreach (RealmTie tie in ties.OrderBy(tie => tie.kind == RealmLedgerRules.War)) DrawTie(row, tie, X, to, own.Contains(tie.b));
            RealmTie last = ties.OrderBy(tie => tie.to).Last();
            if (ties.All(tie => tie.to >= 0d) && EndIcon(last.end) is string mark)
            {
                string text = TieEnd(last, realm);
                float wide = Pane.TextWidth(text, 14f) + 4f, x = X(last.to) + 4f;
                if (x + 32f + wide <= row.W - 4f)
                {
                    row.Icon(mark, x, 9f);
                    row.Text(text, x + 32f, 0f, wide, TieRow, ShellColors.Muted, 14f);
                }
            }
            int n = realm.n;
            row.Hit(0f, 0f, row.W, TieRow, () =>
            {
                if (_other == n) return;
                _other = n;
                _storyPage = -1;
                _redraw();
            }, realm.name, string.Join("\n", ties.Skip(Math.Max(0, ties.Count - 10)).Select(tie => Told(tie, realm))));
        }
        DrawStory(page, page.H - StoryHeight, groups[chosen].realm, groups[chosen].ties, own);
    }

    private static string Told(RealmTie tie, RealmEntry other)
    {
        string end = TieEnd(tie, other);
        return $"{YearOf(tie.from)} — {(tie.to < 0d ? "" : YearOf(tie.to))}  {LM.Get("realm_tie_" + tie.kind)}" + (end.Length > 0 ? " · " + end : "");
    }

    // 一段名分：交战的窄一条压在上面；本国在下的镶金边
    private static void DrawTie(Pane row, RealmTie tie, Func<double, float> x, double to, bool below)
    {
        bool war = tie.kind == RealmLedgerRules.War, under = below && !war;
        float left = x(tie.from), width = Mathf.Max(3f, x(tie.to < 0d ? to : tie.to) - left - 1f), y = war ? 15f : 10f, tall = war ? 16f : 26f;
        (string icon, Color32 color) = BondOf(tie.kind);
        if (under) row.Fill(left - 2f, y - 2f, width + 4f, tall + 4f, ShellColors.Gold);
        row.Fade(left, y, width, tall, ShellColors.Shade(color, 1.2f), ShellColors.Shade(color, 0.85f), false);
        if (war || width <= 34f) return;
        row.Icon(icon, left + 3f, y - 1f);
        string label = LM.Get(under ? "realm_tie_under" : "realm_tie_" + tie.kind);
        if (width > 40f + Pane.TextWidth(label, 14f)) row.Text(label, left + 34f, y, width - 36f, tall, ShellColors.Hex(0xFFEFC4), 14f);
    }

    // 历代君主：国史的轴是按在位年数接起来的，末尾对齐到眼下(或亡国那年)
    private void DrawReignBand(Pane card, double from, double to, Func<double, float> x)
    {
        card.Text(LM.Get("annals_reigning"), 8f, 0f, NameWide - 12f, 28f, ShellColors.Muted, 14f);
        double end = _annals.Reigns[_annals.Reigns.Count - 1].To;
        foreach (AnnalsReign reign in _annals.Reigns)
        {
            double start = to - (end - reign.From) * 60d, stop = to - (end - reign.To) * 60d;
            if (stop <= from) continue;
            float left = x(start), width = Mathf.Max(3f, x(stop) - left - 2f);
            Pane band = card.Sub(left, 0f, width, 28f, "Band").Style(ShellStyle.Cell);
            band.Fill(0f, 25f, width, 3f, ColorOf(reign));
            if (width >= Pane.TextWidth(reign.Title, 14f) + 8f) band.Text(reign.Title, 2f, 0f, width - 4f, 25f, ShellColors.Gold, 14f, TextAnchor.MiddleCenter);
            band.Hit(0f, 0f, width, 28f, null, $"{FullTitle(reign)} {reign.Name}", Brief(reign));
        }
    }

    // ───────── 两国始末 ─────────
    private void DrawStory(Pane page, float top, RealmEntry other, List<RealmTie> ties, HashSet<int> own)
    {
        // 每段名分一头一尾两张；只是换了名分的不写尾
        var steps = new List<(double at, string icon, string title, string line, bool bad)>();
        foreach (RealmTie tie in ties)
        {
            bool war = tie.kind == RealmLedgerRules.War, under = !war && own.Contains(tie.b);
            string bond = LM.Get("realm_tie_" + tie.kind);
            steps.Add((tie.from, BondOf(tie.kind).icon, under ? LM.Get("realm_tie_under") : bond, LM.Get("realm_tie_start_" + (under ? "under" : tie.kind)), war));
            if (tie.to >= 0d && tie.end != "turned")
                steps.Add((tie.to, EndIcon(tie.end) ?? "hu", TieEnd(tie, other), string.Format(LM.Get("realm_tie_lasted"), Math.Max(1, (int)((tie.to - tie.from) / 60d)), bond),
                    tie.end is not ("peace" or "merged")));
        }
        steps = steps.OrderBy(step => step.at).ToList();
        int pages = Mathf.Max(1, Mathf.CeilToInt(steps.Count / (float)StoryCards));
        _storyPage = _storyPage < 0 ? pages - 1 : Mathf.Min(_storyPage, pages - 1);
        Pane card = page.Card(0f, top, page.W, StoryHeight, $"{_annals.Name} · {other.name}", "book", null, true);
        page.Pager(page.W - Pane.CardPadX, top + 7f, _storyPage, pages, to =>
        {
            _storyPage = to;
            _redraw();
        });
        float wide = (card.W - 6f * (StoryCards - 1)) / StoryCards;
        for (int i = 0; i < StoryCards && _storyPage * StoryCards + i < steps.Count; i++)
        {
            (double at, string icon, string title, string line, bool bad) = steps[_storyPage * StoryCards + i];
            Pane cell = card.Cell(i * (wide + 6f), 0f, wide, card.H);
            cell.Icon(icon, 7f, 6f);
            cell.Text(YearOf(at), 40f, 6f, wide - 48f, 28f, ShellColors.Cyan, 14f, TextAnchor.MiddleRight);
            cell.Text(title, 9f, 36f, wide - 14f, 24f, bad ? ShellColors.Red : ShellColors.Gold, 15f);
            cell.Text(line, 9f, 60f, wide - 14f, 20f, ShellColors.Muted, 13f);
            cell.Hit(0f, 0f, wide, card.H, null, $"{YearOf(at)} {title}", line);
            AnnalsReign reign = ReignAt(at);
            RealmFlag(cell, other, wide - 48f, cell.H - 38f, 40f);
            if (reign == null) continue;
            cell.Avatar(reign.Person, 8f, cell.H - 44f, 38f);
            cell.Text("›", 48f, cell.H - 44f, wide - 98f, 38f, ShellColors.Muted, 16f, TextAnchor.MiddleCenter);
        }
    }

    private AnnalsReign ReignAt(double time)
    {
        AnnalsReign last = _annals.Reigns[_annals.Reigns.Count - 1];
        double at = last.To - (EndOfTime - time) / 60d;
        return _annals.Reigns.FirstOrDefault(reign => reign.From <= at && at < reign.To) ?? (at >= last.To ? last : null);
    }
}
