using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GameLibrary;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Windows;

// 国史条目(仿百科条目)：条目内容由 NationWiki 归纳，这里只画。
//   · 左栏：国旗、国名、存亡 → 目录(概述、各节、旗帜沿革，一节一页) → 参见(国史、国情、前朝、后继)；
//   · 概述页：导言、疆域图(亡了的换成灭亡一节)，右边国旗国徽与要览；各节页：段落、君主表、编年摘录
public class NationWikiWindow : ShellWindow<NationWikiWindow>, IShellRealm
{
    private const string Overview = "overview", Flags = "flags";
    private static NationLink _pending;
    private NationLink _subject;
    private NationArticle _article;
    private string _section = Overview;
    // 这一国挂过的旗(早的在前)；没有生成旗的国家为空(只读字段不进返回状态，每次重画重取)
    private readonly List<FlagEntry> _flags = new();

    public Kingdom ShellRealm => _article?.Alive == true ? _article.Kingdom : null;

    public static void Open(Kingdom kingdom)
    {
        if (kingdom?.data == null || kingdom.isRekt()) return;
        Show(new NationLink { Kingdom = kingdom });
    }

    public static void Open(Empire empire)
    {
        if (empire?.data == null || empire.isRekt()) return;
        Show(new NationLink { Empire = empire });
    }

    public static void Open(FallenEmpireRecord record)
    {
        if (record == null) return;
        Show(new NationLink { Fallen = record, Name = record.name });
    }

    private static void Show(NationLink link)
    {
        _pending = link;
        ScrollWindow.showWindow(nameof(NationWikiWindow));
    }

    protected override void OnOpen()
    {
        _subject = _pending;
        _section = Overview;
        _pending = null;
    }

    private void Prepare()
    {
        try
        {
            _article = NationWiki.For(_subject);
        }
        catch (Exception exception)
        {
            _article = null;
            LogService.LogError($"国史条目归纳失败: {exception}");
        }
        _flags.Clear();
        _flags.AddRange(FlagsOf(_article));
        if (_article == null || _section == Overview || _section == Flags && _flags.Count > 0 || Visible(_article).Any(section => section.Key == _section)) return;
        _section = Overview;
    }

    // 活着的国按中央国现记的沿革，亡了的按名录里抄下的
    private static List<FlagEntry> FlagsOf(NationArticle article)
    {
        if (article == null) return new List<FlagEntry>();
        try
        {
            if (article.Alive) return KingdomFlagSystem.History(article.Kingdom).ToList();
            return article.Fallen?.flags?.Where(entry => entry != null).ToList() ?? new List<FlagEntry>();
        }
        catch (Exception)
        {
            return new List<FlagEntry>();
        }
    }

    private static IEnumerable<NationSection> Visible(NationArticle article) => article.Sections.Where(section => !section.Empty);

    private static string IconOf(string section) => section switch
    {
        NationWiki.Founding => "imperial_seal",
        NationWiki.Rulers => "crown",
        NationWiki.Territory => "title",
        NationWiki.Wars => "swords",
        NationWiki.Institutions => "governance",
        NationWiki.Diplomacy => "envoy",
        NationWiki.Fall => "broken_chain",
        Flags => "banners",
        _ => "book"
    };

    // ───────── 左栏 ─────────
    protected override void DrawRail()
    {
        Prepare();
        NationArticle article = _article;
        if (article == null)
        {
            Shell.DrawRail(new RealmShell.RailHead { Centered = true, Icon = ShellArt.Icon("book"), Nation = ShellArt.DefaultNation, Name = LM.Get("nation_wiki_open") },
                null, Array.Empty<RailNavItem>());
            return;
        }
        (Sprite flag, Sprite _) = Pictures(article);
        var foot = new List<(Sprite, string, UnityAction, string)> { (ShellArt.Icon("tablet"), LM.Get("annals_title"), () => OpenAnnals(article), null) };
        if (article.Alive)
        {
            Kingdom kingdom = article.Kingdom;
            foot.Add((ShellArt.Icon("governance"), LM.Get("KingdomOverviewWindow Title"), () => KingdomOverviewWindow.Open(kingdom), null));
        }
        AddNation(foot, "nation_wiki_fact_predecessor", article.Predecessor);
        AddNation(foot, "nation_wiki_fact_successor", article.Successor);

        RailNavItem Item(string key, string label, int count) => new()
        {
            Id = key, Label = label, Icon = ShellArt.Icon(IconOf(key)), Count = count > 0 ? count.ToString() : null, Open = () =>
            {
                _section = key;
                Refresh();
            }
        };
        var items = new List<RailNavItem> { Item(Overview, LM.Get("nation_wiki_sec_overview"), 0) };
        items.AddRange(Visible(article).Select(section => Item(section.Key, section.Title, section.Rows.Count > 0 ? section.Rows.Count
            : section.Events.Count > 0 ? section.Events.Count + section.More : 0)));
        if (_flags.Count > 0) items.Add(Item(Flags, LM.Get("nation_wiki_sec_flags"), _flags.Count));
        Shell.DrawRail(new RealmShell.RailHead
        {
            Centered = true, Flag = flag, Icon = flag == null ? ShellArt.Icon("book") : null, Nation = NationOf(article), Name = article.Title,
            Line = $"{article.Kind} · {article.Status}", Title = article.Title, Facts = article.Span, Foot = foot
        }, _section, items);
    }

    private Color32 NationOf(NationArticle article) => article.Alive ? ShellArt.Nation(article.Kingdom)
        : _flags.Count > 0 ? ShellArt.Nation(_flags[_flags.Count - 1]) : ShellArt.DefaultNation;

    private void AddNation(List<(Sprite, string, UnityAction, string)> foot, string key, NationLink link)
    {
        if (link == null || string.IsNullOrWhiteSpace(link.Name)) return;
        foot.Add((ShellArt.Icon("book"), link.Name, () =>
        {
            _subject = link;
            _section = Overview;
            Refresh();
        }, LM.Get(key)));
    }

    // 现在的旗与徽；亡了的取最后挂的那面
    private (Sprite flag, Sprite badge) Pictures(NationArticle article)
    {
        if (article.Alive) return (KingdomFlagSystem.FlagPicture(article.Kingdom), KingdomFlagSystem.BadgePicture(article.Kingdom));
        if (_flags.Count == 0) return (null, null);
        FlagEntry last = _flags[_flags.Count - 1];
        return (KingdomFlagSystem.PictureOf(last, false), KingdomFlagSystem.PictureOf(last, true));
    }

    // 国史页：在世的按国家，已亡的按名录
    private static void OpenAnnals(NationArticle article)
    {
        if (article.Fallen != null) EmpireHistoryWindow.Open(article.Fallen);
        else if (article.Empire != null) EmpireHistoryWindow.Open(article.Empire);
        else EmpireHistoryWindow.Open(article.Kingdom);
    }

    // ───────── 右边 ─────────
    private const float Gap = 8f;

    protected override void DrawPage(Pane page)
    {
        NationArticle article = _article;
        if (article == null)
        {
            page.Card(0f, 0f, page.W, page.H, LM.Get("nation_wiki_open"), "book").Empty("book", LM.Get("nation_wiki_gone"));
            return;
        }
        if (_section == Overview) DrawOverview(page, article);
        else if (_section == Flags) DrawFlags(page.Card(0f, 0f, page.W, page.H, LM.Get("nation_wiki_sec_flags"), "banners", _flags.Count.ToString()), article);
        else DrawSection(page, 0f, 0f, page.W, page.H, Visible(article).First(section => section.Key == _section));
    }

    private void DrawOverview(Pane page, NationArticle article)
    {
        const float side = 340f, foot = 26f;
        float width = page.W - side - Gap, height = page.H - foot;
        page.Text(LM.Get("nation_wiki_footnote"), 4f, height + 4f, page.W - 8f, 20f, ShellColors.Muted, 13f);

        // 导言
        bool told = !string.IsNullOrWhiteSpace(article.Lead);
        string lead = told ? article.Lead : LM.Get("nation_wiki_none");
        float wide = width - 2f * Pane.CardPadX - 14f, need = 56f + ShellText.HeightOf(lead, wide, 17f), tall = Mathf.Clamp(need, 120f, 290f);
        NationSection fall = article.Alive ? null : Visible(article).LastOrDefault(section => section.Key == NationWiki.Fall) ?? Visible(article).LastOrDefault();
        if (!article.Alive && fall == null) tall = height;
        Pane about = page.Card(0f, 0f, width, tall, article.Title, "book", article.Span, true);
        about.Scroll(0f, 0f, about.W, about.H, need - 56f, "nation_wiki_lead").Paragraph(0f, 0f, wide, lead, told ? ShellColors.Text : ShellColors.Muted, 17f);

        // 在世的看疆域，亡了的看怎么亡的
        if (article.Alive)
        {
            Pane map = page.Card(0f, tall + Gap, width, height - tall - Gap, LM.Get("nation_wiki_sec_territory"), "title");
            ICollection<Kingdom> own = article.Empire?.data != null && !article.Empire.isRekt()
                ? article.Empire.kingdoms_hashset.Append(article.Kingdom).Distinct().ToList() : new[] { article.Kingdom };
            ShellMap.Realms(map, 0f, 0f, map.W, map.H, "nation_wiki", own, "", kingdom => kingdom.GetKingdomFullName(), Open);
        }
        else if (fall != null) DrawSection(page, 0f, tall + Gap, width, height - tall - Gap, fall);

        // 要览：旗、徽、一行一件
        Pane facts = page.Card(width + Gap, 0f, side, height, LM.Get("nation_wiki_infobox"), "list");
        (Sprite flag, Sprite badge) = Pictures(article);
        float top = 0f;
        if (flag != null || badge != null)
        {
            facts.Picture(flag, 6f, 4f, 180f, 129f);
            facts.Picture(badge, 204f, 18f, 100f, 100f);
            facts.Hit(6f, 4f, 180f, 129f, null, LM.Get("nation_wiki_flag"));
            facts.Hit(204f, 18f, 100f, 100f, null, LM.Get("nation_wiki_badge"));
            top = 144f;
        }
        Pane list = facts.Scroll(0f, top, facts.W, facts.H - top, article.Facts.Count * 34f);
        for (int i = 0; i < article.Facts.Count; i++)
        {
            (string label, string value) = article.Facts[i];
            list.Text(label, 4f, i * 34f, 84f, 32f, ShellColors.Muted, 15f);
            list.Text(value, 92f, i * 34f, list.W - 96f, 32f, ShellColors.Text, 15f, TextAnchor.MiddleRight);
            list.Fill(0f, i * 34f + 32f, list.W, 2f, ShellColors.Rule);
        }
    }

    // 一节：段落在上，下面是君主表或编年摘录；整节一起滚
    private static void DrawSection(Pane page, float x, float y, float width, float height, NationSection section)
    {
        int count = section.Rows.Count > 0 ? section.Rows.Count : section.Events.Count + section.More;
        Pane card = page.Card(x, y, width, height, section.Title, IconOf(section.Key), count > 0 ? count.ToString() : null);
        float wide = card.W - 14f;
        const float row = 40f, date = 130f;
        float total = section.Paragraphs.Sum(text => ShellText.HeightOf(text, wide, 16f) + 8f) + (section.Rows.Count > 0 ? 34f + section.Rows.Count * row : 0f) +
                      section.Events.Sum(item => Tall(item.text)) + (section.More > 0 ? 30f : 0f);
        float Tall(string text) => ShellText.HeightOf(text, wide - date - 20f) + 18f;
        Pane list = card.Scroll(0f, 0f, card.W, card.H, total, "nation_wiki_" + section.Key);
        float at = 0f;
        foreach (string paragraph in section.Paragraphs) at += list.Paragraph(0f, at, wide, paragraph, null, 16f) + 8f;
        if (section.Rows.Count > 0)
        {
            float title = wide * 0.24f, name = wide * 0.3f, reign = wide * 0.24f, note = wide - title - name - reign - 12f;
            void Line(string a, string b, string c, string d, Color32 first, Color32 second, Color32 third, Color32 fourth, float tall)
            {
                list.Text(a, 10f, at, title - 10f, tall, first, 15f);
                list.Text(b, title, at, name - 6f, tall, second, 15f);
                list.Text(c, title + name, at, reign - 6f, tall, third, 15f);
                list.Text(d, title + name + reign, at, note, tall, fourth, 15f);
            }
            Line(LM.Get("nation_wiki_col_title"), LM.Get("nation_wiki_col_name"), LM.Get("nation_wiki_col_reign"), LM.Get("nation_wiki_col_note"),
                ShellColors.Muted, ShellColors.Muted, ShellColors.Muted, ShellColors.Muted, 30f);
            at += 34f;
            foreach (NationRow item in section.Rows)
            {
                list.Cell(0f, at, wide, row - 4f, item.Current);
                Line(string.IsNullOrWhiteSpace(item.Title) ? "—" : item.Title, item.Name, item.Reign, item.Note, ShellColors.Gold,
                    item.Current ? ShellColors.Gold : ShellColors.Text, ShellColors.Cyan, ShellColors.Orange, row - 4f);
                at += row;
            }
        }
        foreach ((string when, string text) in section.Events)
        {
            float tall = Tall(text);
            Pane cell = list.Cell(0f, at, wide, tall - 5f);
            cell.Text(when, 10f, 6f, date - 14f, 20f, ShellColors.Cyan, 14f);
            cell.Paragraph(date, 6f, wide - date - 20f, text);
            at += tall;
        }
        if (section.More > 0) list.Text(string.Format(LM.Get("nation_wiki_more"), section.More), 0f, at, wide, 26f, ShellColors.Muted, 14f);
    }

    // 挂过的每一面旗，从早到晚一格一面
    private void DrawFlags(Pane card, NationArticle article)
    {
        const int columns = 4;
        const float gap = 8f, height = 208f;
        float width = (card.W - 14f - (columns - 1) * gap) / columns;
        int rows = (_flags.Count + columns - 1) / columns;
        Pane list = card.Scroll(0f, 0f, card.W, card.H, rows * (height + gap) - gap, "nation_wiki_flags");
        for (int i = 0; i < _flags.Count; i++)
        {
            FlagEntry entry = _flags[i];
            bool now = i == _flags.Count - 1 && article.Alive;
            string year = entry.at >= 0d ? HistoryDateFormatter.GetYear(entry.at) : "", told = KingdomFlagSystem.Describe(entry);
            Pane cell = list.Cell(i % columns * (width + gap), i / columns * (height + gap), width, height, now);
            cell.Picture(KingdomFlagSystem.PictureOf(entry, false), 14f, 12f, width - 28f, 136f);
            cell.Text(year, 6f, 154f, width - 12f, 22f, ShellColors.Cyan, 15f, TextAnchor.MiddleCenter);
            cell.Text(told, 6f, 178f, width - 12f, 22f, now ? ShellColors.Gold : ShellColors.Text, 14f, TextAnchor.MiddleCenter);
            cell.Hit(0f, 0f, width, height, null, year.Length > 0 ? year : LM.Get("nation_wiki_flag"), told);
        }
    }
}
