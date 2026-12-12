using System.Collections;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameLibrary;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.UI.Components;
using NeoModLoader.General;
using NeoModLoader.General.UI.Window.Layout;
using UnityEngine;
using UnityEngine.UI;

namespace EmpireCraft.Scripts.UI.Windows;

// 国史条目窗口(「卷册」宽窗口，仿百科条目)：条目内容由 NationWiki 归纳，这里只画。
//   · 左栏：国名、类别与存亡 → 目录(概述与各节，点了跳到那一节) → 参见(史书原文、世系图、国情、前朝、后继)；
//   · 右栏：页头(国名、起讫) → 概述(导言) → 信息框(上头整面国旗与圆徽) → 各节(段落、君主表、编年摘录) → 旗帜沿革(挂过的每面旗)。
public class NationWikiWindow : WideScrollWindow<NationWikiWindow>
{
    private static NationLink _pending;
    private NationLink _subject;
    private NationArticle _article;
    // 目录跳转用：各节卡片(只读字段不进返回状态，每次重画重记)
    private readonly Dictionary<string, RectTransform> _anchors = new();
    private const string Overview = "overview", Flags = "flags";
    // 这一国挂过的旗(早的在前)；没有生成旗的国家为空(只读字段不进返回状态，每次重画重取)
    private readonly List<FlagEntry> _flags = new();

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
        _pending = null;
    }

    protected override void Prepare()
    {
        _anchors.Clear();
        try
        {
            _article = NationWiki.For(_subject);
        }
        catch (global::System.Exception exception)
        {
            _article = null;
            NeoModLoader.services.LogService.LogError($"国史条目归纳失败: {exception}");
        }
        _flags.Clear();
        _flags.AddRange(FlagsOf(_article));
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
        catch (global::System.Exception)
        {
            return new List<FlagEntry>();
        }
    }

    // ───────── 左栏 ─────────
    protected override void DrawRail(AutoVertLayoutGroup rail)
    {
        NationArticle article = _article;
        if (article == null) return;
        rail.AddRailTitle(article.Title, $"{article.Kind} · {article.Status}");

        var contents = rail.BeginRailMenu(LM.Get("nation_wiki_contents"));
        int index = 0;
        contents.AddRailOption(null, LM.Get("nation_wiki_sec_overview"), null, false, () => JumpTo(Overview), index++);
        string[] numerals = LM.Get("nation_wiki_numerals").Split(',');
        int number = 0;
        foreach (NationSection section in Visible(article))
        {
            string key = section.Key;
            string numeral = number < numerals.Length ? numerals[number] : (number + 1).ToString();
            number++;
            string count = section.Rows.Count > 0 ? section.Rows.Count.ToString() : section.Events.Count > 0 ? (section.Events.Count + section.More).ToString() : null;
            contents.AddRailOption(null, $"{numeral} {section.Title}", count, false, () => JumpTo(key), index++);
        }
        if (_flags.Count > 0)
            contents.AddRailOption(null, LM.Get("nation_wiki_sec_flags"), _flags.Count.ToString(), false, () => JumpTo(Flags), index);

        var links = rail.BeginRailMenu(LM.Get("nation_wiki_sec_see_also"));
        Empire empire = article.Empire;
        if (empire != null || article.Fallen != null)
            links.AddRailLink(SpriteTextureLoader.getSprite("ui/icons/iconClock"), LM.Get("EmpireHistoryWindow Title"), () => OpenAnnals(article));
        if (empire != null)
            links.AddRailLink(SpriteTextureLoader.getSprite("ui/icons/iconFamily"), LM.Get("DynastyLineageWindow Title"),
                () => DynastyLineageWindow.Open(empire));
        if (article.Alive)
        {
            Kingdom kingdom = article.Kingdom;
            links.AddRailLink(SpriteTextureLoader.getSprite("ui/icons/iconKingdom"), LM.Get("KingdomOverviewWindow Title"),
                () => KingdomOverviewWindow.Open(kingdom));
        }
        AddNationLink(links, "nation_wiki_fact_predecessor", article.Predecessor);
        AddNationLink(links, "nation_wiki_fact_successor", article.Successor);
    }

    private void AddNationLink(AutoVertLayoutGroup links, string key, NationLink link)
    {
        if (link == null || string.IsNullOrWhiteSpace(link.Name)) return;
        links.AddRailLink(SpriteTextureLoader.getSprite("ui/icons/iconBooks"), $"{LM.Get(key)}：{link.Name}", () =>
        {
            _subject = link;
            Refresh(resetScroll: true);
        });
    }

    // 史书原文：活着的帝国按帝国打开，已亡的按名录(旧档还在管理器里的照旧按帝国)
    private static void OpenAnnals(NationArticle article)
    {
        Empire empire = article.Empire;
        if (empire == null && article.Fallen != null)
        {
            Empire legacy = ModClass.EMPIRE_MANAGER.get(article.Fallen.id);
            if (legacy?.data == null)
            {
                EmpireHistoryWindow.ShowArchived(article.Fallen.name, FallenEmpireRecords.Histories(article.Fallen));
                return;
            }
            empire = legacy;
        }
        if (empire?.data == null) return;
        if (empire.CoreKingdom != null) SelectedMetas.selected_kingdom = empire.CoreKingdom;
        EmpireCraftMetaTypeLibrary.selected_empire = empire;
        ConfigData.CURRENT_SELECTED_HISTORY = empire.data.currentHistory ?? empire.data.history?.LastOrDefault();
        ScrollWindow.showWindow(nameof(EmpireHistoryWindow));
    }

    // ───────── 右栏 ─────────
    protected override void DrawPage(AutoVertLayoutGroup page)
    {
        NationArticle article = _article;
        if (article == null)
        {
            page.AddEmptyCard(PageWidth, "nation_wiki_gone");
            return;
        }
        page.AddPageHeader(PageWidth, article.Title, article.Span);

        var lead = page.BeginCard(PageWidth, "nation_wiki_sec_overview");
        _anchors[Overview] = lead.GetComponent<RectTransform>();
        if (!string.IsNullOrWhiteSpace(article.Lead)) lead.AddParagraph(PageWidth, article.Lead);
        else lead.AddParagraph(PageWidth, LM.Get("nation_wiki_none"), hex: WideKit.Muted);

        Sprite flag = null, badge = null;
        if (article.Alive)
        {
            flag = KingdomFlagSystem.FlagPicture(article.Kingdom);
            badge = KingdomFlagSystem.BadgePicture(article.Kingdom);
        }
        else if (_flags.Count > 0)
        {
            flag = KingdomFlagSystem.PictureOf(_flags[_flags.Count - 1], false);
            badge = KingdomFlagSystem.PictureOf(_flags[_flags.Count - 1], true);
        }
        if (article.Facts.Count > 0 || flag != null || badge != null)
        {
            var facts = page.BeginCard(PageWidth, "nation_wiki_infobox");
            facts.AddFlagPair(PageWidth, flag, badge, LM.Get("nation_wiki_flag"), LM.Get("nation_wiki_badge"));
            for (int i = 0; i < article.Facts.Count; i++)
                facts.AddValueRow(PageWidth, i, article.Facts[i].label, article.Facts[i].value);
        }

        string[] numerals = LM.Get("nation_wiki_numerals").Split(',');
        int number = 0;
        foreach (NationSection section in Visible(article))
        {
            string numeral = number < numerals.Length ? numerals[number] : (number + 1).ToString();
            number++;
            var card = page.BeginCard(PageWidth, $"{numeral} {section.Title}");
            _anchors[section.Key] = card.GetComponent<RectTransform>();
            DrawSection(card, section);
        }
        if (_flags.Count > 0)
        {
            var card = page.BeginCard(PageWidth, LM.Get("nation_wiki_sec_flags"));
            _anchors[Flags] = card.GetComponent<RectTransform>();
            for (int i = 0; i < _flags.Count; i++)
            {
                FlagEntry entry = _flags[i];
                string year = entry.at >= 0d ? HistoryDateFormatter.GetYear(entry.at) : "";
                card.AddFlagHistoryRow(PageWidth, i, KingdomFlagSystem.PictureOf(entry, false), year, KingdomFlagSystem.Describe(entry),
                    i == _flags.Count - 1 && article.Alive);
            }
        }
        page.AddParagraph(PageWidth, LM.Get("nation_wiki_footnote"), 6, WideKit.Muted);
    }

    private static void DrawSection(AutoVertLayoutGroup card, NationSection section)
    {
        foreach (string paragraph in section.Paragraphs) card.AddParagraph(PageWidth, paragraph);
        if (section.Rows.Count > 0)
        {
            const float titleWidth = 64f;
            card.AddTableRow(PageWidth, -1, null, LM.Get("nation_wiki_col_title"), titleWidth,
                (LM.Get("nation_wiki_col_name"), null), (LM.Get("nation_wiki_col_reign"), null), (LM.Get("nation_wiki_col_note"), null));
            for (int i = 0; i < section.Rows.Count; i++)
            {
                NationRow row = section.Rows[i];
                card.AddTableRow(PageWidth, i, null, string.IsNullOrWhiteSpace(row.Title) ? "—" : row.Title, titleWidth,
                    (row.Name, row.Current ? WideKit.Gold : null), (row.Reign, WideKit.Cyan), (row.Note, "#E0705A"));
            }
        }
        for (int i = 0; i < section.Events.Count; i++)
            card.AddTimelineRow(PageWidth, i, section.Events[i].date, section.Events[i].text, dateWidth: 50f);
        if (section.More > 0)
            card.AddParagraph(PageWidth, string.Format(LM.Get("nation_wiki_more"), section.More), 6, WideKit.Muted);
    }

    private static IEnumerable<NationSection> Visible(NationArticle article) => article.Sections.Where(section => !section.Empty);

    // ───────── 目录跳转 ─────────
    private void JumpTo(string key)
    {
        if (!_anchors.TryGetValue(key, out RectTransform target) || target == null || !gameObject.activeInHierarchy) return;
        StartCoroutine(ScrollTo(target));
    }

    // 把那一节的卡片顶边移到可视区顶边(滚动范围内)
    private IEnumerator ScrollTo(RectTransform target)
    {
        yield return CoroutineHelper.wait_for_next_frame;
        ScrollWindow window = GetComponent<ScrollWindow>();
        RectTransform content = window?.transform_content as RectTransform;
        RectTransform viewport = window?.scrollRect?.viewport ?? content?.parent as RectTransform;
        if (target == null || content == null || viewport == null) yield break;
        LayoutRebuilder.ForceRebuildLayoutImmediate(content);
        Vector3 targetTop = target.TransformPoint(new Vector3(0f, target.rect.yMax, 0f));
        Vector3 viewTop = viewport.TransformPoint(new Vector3(0f, viewport.rect.yMax, 0f));
        float shift = content.parent.InverseTransformVector(viewTop - targetTop).y;
        Vector3 position = content.localPosition;
        // localPosition.y 加大即往下翻；翻过头的按滚动范围收回
        content.localPosition = new Vector3(position.x, position.y + shift + 2f, position.z);
        if (window.scrollRect != null)
        {
            window.scrollRect.verticalNormalizedPosition = Mathf.Clamp01(window.scrollRect.verticalNormalizedPosition);
            window.scrollRect.StopMovement();
        }
    }
}
