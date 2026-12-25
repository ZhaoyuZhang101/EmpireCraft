using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Guide;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Windows;

// 教程(参考稿 Tasks/ui-mockups/full/guide01～03.png)：总目录，一章几题，一题一页——上面图、下面照着做与容易弄错的地方。
// 章题结构与配图在 Guide.json(见 GuideBook、GuideArt)，"打开"的去处见 GuideDoor。看过两秒翻走的记作读过
public class GuideWindow : ShellWindow<GuideWindow>
{
    private const string ContentsPage = "contents";
    private const float Gap = 8f, FootHeight = 36f, Top = 38f, ReadSeconds = 2f;

    // 角标的意思 → 用它的几个按钮(画法见 Tools/IconForge/imperial_forge.py 的 BADGES)
    private static readonly Dictionary<string, string[]> Badges = new()
    {
        ["new"] = new[] { "ui/icons/iconToolTitleCreate", "ui/icons/godpowers/place_city", "ui/icons/godpowers/place_village" },
        ["join"] = new[] { "ui/icons/iconToolTitleAdd", "ui/icons/iconToolCoreAddTitle", "ui/icons/godpowers/create_empire" },
        ["leave"] = new[] { "ui/icons/iconToolTitleRemove", "ui/icons/iconToolTianxiaLeave", "ui/icons/godpowers/remove_empire" },
        ["undo"] = new[] { "ui/icons/iconToolCoreDestroy", "ui/icons/godpowers/raze_settlement" },
        ["up"] = new[] { "ui/icons/godpowers/empire_form", "ui/icons/godpowers/build_palace" },
        ["share"] = new[] { "ui/icons/iconToolTitleShare", "ui/icons/iconToolCoreShare", "ui/icons/iconToolTianxiaShare" }
    };

    // 停在哪一题；空的是总目录
    private string _question = "";
    private string _query = "";
    private float _since;

    private GuideQuestion Shown => GuideBook.Find(_question);

    protected override void OnOpen()
    {
        _question = _query = "";
    }

    private void Go(string question)
    {
        MarkSeen();
        _question = question ?? "";
        _query = "";
        _since = Time.unscaledTime;
        GuideBook.Remember(Shown);
        Refresh();
    }

    // 停够了才算读过
    private void MarkSeen()
    {
        if (Shown != null && Time.unscaledTime - _since >= ReadSeconds) GuideBook.MarkRead(Shown);
    }

    public override void OnNormalEnable()
    {
        _since = Time.unscaledTime;
        base.OnNormalEnable();
    }

    public override void OnNormalDisable()
    {
        MarkSeen();
        base.OnNormalDisable();
    }

    protected override void DrawRail()
    {
        var items = new List<RailNavItem> { Item(ContentsPage, LM.Get("guide_contents"), "staff", () => Go("")) };
        // 进一章，从头一道没读的看起
        foreach (GuideChapter chapter in GuideBook.Chapters)
            items.Add(Item(chapter.id, chapter.Name, chapter.icon, () => Go(StartOf(chapter))));
        Shell.DrawRail(new RealmShell.RailHead
        {
            Centered = true, Icon = ShellArt.Icon("compass"), Nation = ShellArt.DefaultNation, Name = LM.Get("guide_button"),
            Line = string.Format(LM.Get("guide_progress"), GuideBook.ReadCount, GuideBook.All.Count),
            Title = LM.Get("guide_mod_name"), Facts = LM.Get("guide_mod_motto")
        }, Shown?.Chapter.id ?? ContentsPage, items);
    }

    private static RailNavItem Item(string id, string label, string icon, UnityAction open) =>
        new() { Id = id, Label = label, Icon = ShellArt.Icon(icon), Open = open };

    private static string StartOf(GuideChapter chapter) =>
        (chapter.questions.FirstOrDefault(question => !question.Read) ?? chapter.questions.FirstOrDefault())?.id;

    protected override void DrawPage(Pane page)
    {
        if (Shown is { } question) DrawQuestion(page, question);
        else DrawContents(page);
    }

    // ───────── 总目录 ─────────
    private void DrawContents(Pane page)
    {
        const float search = 270f;
        page.Search(page.W - search, 0f, search, _query, LM.Get("guide_search_hint"), typed =>
        {
            _query = typed;
            Refresh();
        });
        float at = 0f;
        void Quiet(string key, UnityAction act, string tip = null)
        {
            string text = LM.Get(key);
            float width = Pane.TextWidth(text, 15f) + 28f;
            page.Button(text, at, 0f, width, 30f, act, true, true, tip == null ? null : text, tip, 15f);
            at += width + 6f;
        }
        Quiet("mod_settings_button", () => ScrollWindow.showWindow(nameof(ModSettingsWindow)));
        Quiet("bug_report_button", () => ScrollWindow.showWindow(nameof(BugReportWindow)));
        if (GuideSteps.Hidden)
            Quiet("guide_restart", () =>
            {
                GuideSteps.Restart();
                Refresh();
            }, LM.Get("guide_restart_hint"));
        else
            Quiet("guide_card_never", () =>
            {
                GuideSteps.Hidden = true;
                Refresh();
            }, LM.Get("guide_restart_hint"));
        if (!string.IsNullOrWhiteSpace(_query))
        {
            DrawFound(page);
            return;
        }

        const float resume = 80f, asked = 104f;
        GuideQuestion next = GuideBook.Resume;
        Pane card = page.Sub(0f, Top, page.W, resume, "Resume").Style(ShellStyle.CellOn);
        card.Icon(next?.Chapter.icon ?? "compass", 20f, 12f, 56f);
        card.Text(LM.Get(next == null ? "guide_all_read" : GuideBook.ReadCount == 0 ? "guide_begin" : "guide_resume"), 90f, 12f, 600f, 24f, ShellColors.Muted, 15f);
        card.Text(next?.Title ?? LM.Get("guide_all_read_text"), 90f, 38f, page.W - 230f, 28f, ShellColors.Gold, 19f);
        if (next != null) card.Button(LM.Get("guide_open"), page.W - 124f, 22f, 108f, 36f, () => Go(next.id));

        float top = Top + resume + Gap, height = page.H - top - asked - Gap;
        GuideChapter[] chapters = GuideBook.Chapters;
        Pane all = page.Card(0f, top, page.W, height, LM.Get("guide_chapters"), "staff",
            string.Format(LM.Get("guide_count"), chapters.Length, GuideBook.All.Count));
        float width = (all.W - 2f * Gap) / 3f, step = (all.H + Gap) / 5f;
        for (int i = 0; i < chapters.Length; i++)
        {
            GuideChapter chapter = chapters[i];
            int read = chapter.ReadCount, total = chapter.questions.Length;
            bool now = next?.Chapter == chapter;
            Pane cell = all.Cell(i % 3 * (width + Gap), i / 3 * step, width, step - Gap, now);
            cell.Icon(chapter.icon, 12f, (cell.H - 56f) / 2f, 56f);
            cell.Text(chapter.Name, 80f, 8f, width - 146f, 24f, read > 0 ? ShellColors.Gold : ShellColors.Text, 17f);
            cell.Text($"{read} / {total}", width - 66f, 8f, 54f, 24f, ShellColors.Muted, 14f, TextAnchor.MiddleRight);
            cell.Text(chapter.Ask, 80f, 33f, width - 92f, 22f, ShellColors.Muted, 14f);
            cell.Bar(80f, cell.H - 15f, width - 92f, 6f, (read / (float)Mathf.Max(1, total), ShellColors.Green));
            cell.Hit(0f, 0f, width, cell.H, () => Go(StartOf(chapter)));
        }

        Pane often = page.Card(0f, page.H - asked, page.W, asked, LM.Get("guide_asked"), "people");
        List<GuideQuestion> questions = GuideBook.Asked.ToList();
        float each = (often.W - (questions.Count - 1) * Gap) / Mathf.Max(1, questions.Count);
        for (int i = 0; i < questions.Count; i++)
        {
            GuideQuestion question = questions[i];
            Pane cell = often.Cell(i * (each + Gap), 0f, each, often.H);
            cell.Icon(question.Chapter.icon, 10f, (often.H - 28f) / 2f);
            cell.Text(LM.Get("guide_ask_" + question.id), 44f, 0f, each - 66f, often.H, ShellColors.Text, 15f, TextAnchor.MiddleLeft, true);
            cell.Text("›", each - 22f, 0f, 14f, often.H, ShellColors.Muted, 16f, TextAnchor.MiddleCenter);
            cell.Hit(0f, 0f, each, often.H, () => Go(question.id));
        }
    }

    private void DrawFound(Pane page)
    {
        List<(GuideQuestion question, string line)> found = GuideBook.Search(_query);
        Pane card = page.Card(0f, Top, page.W, page.H - Top, string.Format(LM.Get("guide_found"), _query.Trim()), "eye", found.Count.ToString());
        if (found.Count == 0)
        {
            card.Empty("eye", LM.Get("guide_found_none"));
            return;
        }
        const float row = 62f;
        Pane list = card.Scroll(0f, 0f, card.W, card.H, found.Count * (row + 6f) - 6f, "guide_found");
        for (int i = 0; i < found.Count; i++)
        {
            (GuideQuestion question, string line) = found[i];
            Pane cell = list.Cell(0f, i * (row + 6f), list.W, row);
            cell.Icon(question.Chapter.icon, 14f, 11f, 40f);
            cell.Text(question.Title, 68f, 8f, list.W - 230f, 24f, question.Read ? ShellColors.Gold : ShellColors.Text, 17f);
            cell.Text(line, 68f, 33f, list.W - 100f, 22f, ShellColors.Muted, 14f);
            cell.Text(question.Chapter.Name, list.W - 160f, 8f, 148f, 24f, ShellColors.Muted, 14f, TextAnchor.MiddleRight);
            cell.Hit(0f, 0f, list.W, row, () => Go(question.id));
        }
    }

    // ───────── 一题 ─────────
    private void DrawQuestion(Pane page, GuideQuestion question)
    {
        DrawTabs(page, question);
        float room = page.H - Top - FootHeight - Gap;
        switch (question.layout)
        {
            case "hands": DrawHands(page, question, room); break;
            case "terms": DrawTerms(page, question, room); break;
            case "badges": DrawBadges(page, question, room); break;
            default: DrawWide(page, question, room); break;
        }
        float foot = page.H - FootHeight;
        if (GuideBook.Next(question, -1) is { } before) Turn(page, before, "‹ " + NameFrom(question, before), true, foot);
        page.Text(LM.Get(question.Read ? "guide_read" : "guide_auto_read"), 260f, foot, page.W - 520f, FootHeight,
            question.Read ? ShellColors.Green : ShellColors.Muted, 14f, TextAnchor.MiddleCenter);
        if (GuideBook.Next(question, 1) is { } after) Turn(page, after, NameFrom(question, after) + " ›", false, foot);
    }

    private void Turn(Pane page, GuideQuestion target, string text, bool left, float y)
    {
        float width = Mathf.Min(250f, Pane.TextWidth(text) + 40f);
        page.Button(text, left ? 0f : page.W - width, y, width, FootHeight, () => Go(target.id), left);
    }

    // 翻到别的一章时写章名
    private static string NameFrom(GuideQuestion from, GuideQuestion to) => from.Chapter == to.Chapter ? to.Label : to.Chapter.Name;

    // 这一章的几题排一排；字长的语言排不下时各签一样窄
    private void DrawTabs(Pane page, GuideQuestion shown)
    {
        GuideQuestion[] questions = shown.Chapter.questions;
        const float gap = 5f, right = 92f;
        float[] widths = questions.Select(question => Pane.TextWidth(question.Label, 15f) + 24f).ToArray();
        float room = page.W - right - gap * (questions.Length - 1), total = widths.Sum(), pad = 0f;
        // 先收两边的空
        if (total > room) pad = Mathf.Min(16f, (total - room) / questions.Length);
        float scale = total - pad * questions.Length > room ? room / (total - pad * questions.Length) : 1f, x = 0f;
        for (int i = 0; i < questions.Length; i++)
        {
            GuideQuestion question = questions[i];
            bool on = question == shown;
            float width = (widths[i] - pad) * scale;
            Pane chip = page.Sub(x, 0f, width, 30f, "Chip").Style(on ? ShellStyle.ChipOn : ShellStyle.Chip);
            chip.Text(question.Label, 2f, 0f, width - 4f, 30f, on ? ShellColors.TabOn : ShellColors.Tab, 15f, TextAnchor.MiddleCenter);
            chip.Hit(0f, 0f, width, 30f, () => Go(question.id), question.Title);
            x += width + gap;
        }
        string read = $"{shown.Chapter.ReadCount} / {questions.Length}";
        float wide = 31f + Pane.TextWidth(read) + 2f;
        page.IconText(shown.Chapter.icon, read, page.W - wide, 1f);
    }

    private void DrawWide(Pane page, GuideQuestion question, float room)
    {
        const float upper = 296f;
        Pane card = page.Card(0f, Top, page.W, upper, question.Title, question.Chapter.icon);
        DrawPictures(card, question);
        float top = Top + upper + Gap, height = room - upper - Gap, left = (page.W - Gap) / 2f;
        Pane steps = page.Card(0f, top, left, height, LM.Get("guide_do"), "brush");
        DrawSteps(steps, question);
        List<(string name, string text)> notes = question.Notes;
        Pane heed = page.Card(left + Gap, top, page.W - left - Gap, height, LM.Get("guide_heed"), "scales");
        float each = (heed.H - (notes.Count - 1) * Gap) / Mathf.Max(1, notes.Count);
        for (int i = 0; i < notes.Count; i++)
        {
            Pane cell = heed.Cell(0f, i * (each + Gap), heed.W, each);
            cell.Fill(2f, 2f, 4f, each - 4f, ShellColors.Orange);
            Lines(cell, notes[i], 16f, heed.W - 26f);
        }
    }

    // 一排图，图下名字与一两句话；一步接一步的，中间画 ›
    private static void DrawPictures(Pane card, GuideQuestion question)
    {
        List<(string name, string text)> lines = question.Pictures;
        int count = Mathf.Min(lines.Count, question.pics.Length);
        float gap = question.chain ? 26f : 12f, width = (card.W - gap * (count - 1)) / Mathf.Max(1, count);
        float picture = count > 4 ? 118f : 144f;
        for (int i = 0; i < count; i++)
        {
            float x = i * (width + gap);
            GuideArt.Draw(card, question.pics[i], x, 0f, width, picture);
            if (question.chain && i > 0) card.Text("›", x - gap, 0f, gap, picture, ShellColors.Gold, 22f, TextAnchor.MiddleCenter);
            (string name, string text) = lines[i];
            // 名字放不下就折行，说明跟着往下让
            float head = Mathf.Min(44f, ShellText.HeightOf(name, width, 17f));
            card.Text(name, x, picture + 8f, width, head, ShellColors.Gold, 17f, TextAnchor.UpperLeft, true);
            float rest = card.H - picture - 12f - head;
            Fit(card, text, x, picture + 12f + head, width, rest, ShellColors.Text, 15f, TextAnchor.UpperLeft);
        }
    }

    private static void DrawSteps(Pane card, GuideQuestion question)
    {
        List<(string name, string text)> steps = question.Steps;
        float each = (card.H - (steps.Count - 1) * Gap) / Mathf.Max(1, steps.Count);
        for (int i = 0; i < steps.Count; i++)
        {
            Pane cell = card.Cell(0f, i * (each + Gap), card.W, each);
            cell.Text((i + 1).ToString(), 6f, 0f, 34f, each, ShellColors.Gold, 24f, TextAnchor.MiddleCenter);
            float room = card.W - 56f;
            if (i < question.open.Length && GuideDoor.Find(question.open[i], out string label, out UnityAction act))
            {
                float width = Pane.TextWidth(label) + 30f;
                cell.Button(label, card.W - width - 12f, (each - 34f) / 2f, width, 34f, act, false, act != null,
                    act == null ? label : null, act == null ? LM.Get("guide_open_none") : null);
                room -= width + 18f;
            }
            Lines(cell, steps[i], 46f, room);
        }
    }

    // 一格里的标题与说明，上下居中
    private static void Lines(Pane cell, (string name, string text) line, float x, float width)
    {
        float big = 16f, small = 14f, head = 0f, body = 0f;
        // 放不下时字号小一档再试
        for (; big >= 13f; big -= 1f, small -= 1f)
        {
            head = ShellText.HeightOf(line.name, width, big);
            body = line.text.Length == 0 ? 0f : ShellText.HeightOf(line.text, width, small) + 2f;
            if (head + body <= cell.H - 6f) break;
        }
        big = Mathf.Max(big, 13f);
        small = Mathf.Max(small, 11f);
        float y = Mathf.Max(2f, (cell.H - head - body) / 2f);
        cell.Text(line.name, x, y, width, head, ShellColors.Text, big, TextAnchor.UpperLeft, true);
        if (body > 0f) cell.Text(line.text, x, y + head + 2f, width, Mathf.Min(body, cell.H - y - head - 2f), ShellColors.Muted, small, TextAnchor.UpperLeft, true);
    }

    private static void Fit(Pane pane, string text, float x, float y, float width, float height, Color32 color, float size, TextAnchor anchor)
    {
        if (string.IsNullOrEmpty(text)) return;
        while (size > 12f && ShellText.HeightOf(text, width, size) > height) size -= 1f;
        pane.Text(text, x, y, width, height, color, size, anchor, true);
    }

    // 左边一张大图带图例，右边照着做，下面几格讲会有什么变化
    private void DrawHands(Pane page, GuideQuestion question, float room)
    {
        const float upper = 356f, left = 474f;
        Pane card = page.Card(0f, Top, left, upper, question.Title, question.Chapter.icon);
        List<(string name, string text)> marks = question.Pictures;
        int rows = (marks.Count + 1) / 2;
        float map = card.H - rows * 28f - 6f, half = card.W / 2f;
        GuideArt.Draw(card, question.map, 0f, 0f, card.W, map);
        for (int i = 0; i < marks.Count && i < question.pics.Length; i++)
        {
            float x = i % 2 * half, y = map + 10f + i / 2 * 28f;
            GuideArt.Legend(card, question.pics[i], x, y);
            (string name, string text) = marks[i];
            Fit(card, text.Length == 0 ? name : name + LM.Get("punct_colon") + text, x + 28f, y, half - 34f, 22f, ShellColors.Text, 15f, TextAnchor.MiddleLeft);
        }
        DrawSteps(page.Card(left + Gap, Top, page.W - left - Gap, upper, LM.Get("guide_do"), "brush"), question);

        float top = Top + upper + Gap;
        Pane changes = page.Card(0f, top, page.W, room - upper - Gap, LM.Get("guide_changes"), "scales");
        List<(string name, string text)> notes = question.Notes;
        float width = (changes.W - 2f * Gap) / 3f, height = (changes.H - Gap) / 2f;
        for (int i = 0; i < notes.Count; i++)
        {
            Pane cell = changes.Cell(i % 3 * (width + Gap), i / 3 * (height + Gap), width, height);
            if (i < question.notes.Length) cell.Icon(question.notes[i], 12f, (height - 28f) / 2f);
            Lines(cell, notes[i], 50f, width - 60f);
        }
    }

    private static void DrawTerms(Pane page, GuideQuestion question, float room)
    {
        List<(string name, string text)> terms = question.Pictures;
        Pane card = page.Card(0f, Top, page.W, room, question.Title, question.Chapter.icon, terms.Count.ToString());
        int rows = (terms.Count + 2) / 3;
        float width = (card.W - 2f * Gap) / 3f, height = (card.H - (rows - 1) * Gap) / rows;
        for (int i = 0; i < terms.Count; i++)
        {
            Pane cell = card.Cell(i % 3 * (width + Gap), i / 3 * (height + Gap), width, height);
            if (i < question.pics.Length) cell.Icon(question.pics[i], 12f, (height - 42f) / 2f, 42f);
            Lines(cell, terms[i], 66f, width - 76f);
        }
    }

    private static void DrawBadges(Pane page, GuideQuestion question, float room)
    {
        List<(string name, string text)> badges = question.Pictures;
        Pane card = page.Card(0f, Top, page.W, room, question.Title, question.Chapter.icon);
        float width = (card.W - Gap) / 2f, height = (card.H - 2f * Gap) / 3f;
        for (int i = 0; i < badges.Count && i < question.pics.Length; i++)
        {
            string[] icons = Badges[question.pics[i]];
            Pane cell = card.Cell(i % 2 * (width + Gap), i / 2 * (height + Gap), width, height);
            float start = (width - icons.Length * 70f + 14f) / 2f;
            for (int n = 0; n < icons.Length; n++) cell.Picture(RailNav.Icon(icons[n]), start + n * 70f, height / 2f - 70f, 56f, 56f);
            cell.Text(badges[i].name, 10f, height / 2f, width - 20f, 26f, ShellColors.Gold, 18f, TextAnchor.MiddleCenter);
            Fit(cell, badges[i].text, 10f, height / 2f + 28f, width - 20f, 42f, ShellColors.Text, 15f, TextAnchor.UpperCenter);
        }
    }
}
