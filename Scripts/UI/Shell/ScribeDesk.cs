using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.UI.Windows;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Shell;

// 盯着史官：开写、写完、没写成时叫页面重画；在写时把新写的字续到纸上
public sealed class ScribeWatch : MonoBehaviour
{
    private Action _redraw, _live;
    private int _scribe, _archive;
    private float _next;

    public static void Attach(Pane pane, Action redraw, Action live = null)
    {
        var watch = pane.Object.AddComponent<ScribeWatch>();
        watch._redraw = redraw;
        watch._live = live;
        watch._scribe = HistoryScribe.Revision;
        watch._archive = ScribeArchive.Revision;
    }

    private void Update()
    {
        if (_scribe != HistoryScribe.Revision || _archive != ScribeArchive.Revision)
        {
            // 重画会拆掉这块面板，只叫一次
            enabled = false;
            _redraw?.Invoke();
            return;
        }
        if (_live == null || Time.unscaledTime < _next) return;
        _next = Time.unscaledTime + 0.15f;
        _live();
    }
}

// 史官的案头(参考稿 w01、w02、w04)：国史的史书、人物的列传共用。一篇稿子不外四种样子——
// 没写过、正在写、没写成、写好了；各配各的钮
public sealed class ScribeDesk
{
    public const float Foot = 38f;
    private const float Bar = 32f;
    public static readonly string[] Styles = { "classical", "plain", "storyteller", "encyclopedia" };

    // 稿子的编号与题目、史料几条
    public string Key, Title, Spine;
    public int Facts;
    public Func<ScribeSource> Source;
    // 成书；已入藏的那部
    public Func<Book> Publish;
    public string Subject;
    // 哪种文化的书(导出时的书籍样式)；没有的用华夏的
    public string Culture;
    // 没填接口时那句话
    public string Fallback;
    // 重写那一钮换个叫法(仗还在打的叫续写)：语言键，空 = 重写
    public string Again;
    public Action Redraw;

    private int _page;
    private string _shown;

    // 在 pane 里从 top 起占满
    public void Draw(Pane pane, float top)
    {
        if (_shown != Key)
        {
            _shown = Key;
            _page = 0;
        }
        ScribeDraft draft = ScribeArchive.Get(Key);
        float height = pane.H - top - Foot, y = pane.H - Bar;
        Action live = null;
        if (HistoryScribe.Writing(Key)) live = DrawWriting(pane, top, height, y);
        else if (HistoryScribe.FailureOf(Key) is { } failure) DrawFailed(pane, top, height, y, failure.why, failure.status, draft != null);
        else if (draft != null) DrawDraft(pane, top, height, y, draft);
        else DrawEmpty(pane, top, height, y);
        live?.Invoke();
        ScribeWatch.Attach(pane, Redraw, live);
    }

    public static string StyleName(string style) => LM.Get("scribe_style_" + style);

    // 四种文体连着的一排，返回占的宽
    public static float StyleChips(Pane pane, float x, float y, Action redraw) => pane.Chips(x, y, Styles.Select(style =>
        (StyleName(style), ScribeSettings.Current.style == style, (UnityAction)(() =>
        {
            ScribeSettings.Current.style = style;
            ScribeSettings.Save();
            redraw();
        }))).ToArray());

    // 一张纸中间：大图标、一句话、一句小字；返回图标
    private static UnityEngine.UI.Image Note(Pane pane, float top, float height, string icon, string title, string line, bool red = false)
    {
        Pane sheet = pane.Blank(0f, top, pane.W, height);
        float y = sheet.H / 2f - 82f;
        var picture = sheet.Icon(icon, sheet.W / 2f - 42f, y, 84f);
        sheet.Text(title, 0f, y + 98f, sheet.W, 30f, red ? BookPage.Red : BookPage.Ink, 21f, TextAnchor.MiddleCenter);
        sheet.Text(line, 0f, y + 134f, sheet.W, 26f, BookPage.Faint, 16f, TextAnchor.MiddleCenter);
        return picture;
    }

    private void DrawEmpty(Pane pane, float top, float height, float y)
    {
        if (!ScribeSettings.Current.Ready)
        {
            Note(pane, top, height, "keys", LM.Get("scribe_unset"), Fallback);
            pane.Button(LM.Get("scribe_go_settings"), pane.W - 110f, y, 110f, Bar, ModSettingsWindow.OpenScribe);
            return;
        }
        Note(pane, top, height, "brush", Title, string.Format(LM.Get("scribe_facts"), Facts));
        StyleChips(pane, 0f, y + 1f, Redraw);
        string why = Facts > 0 ? HistoryScribe.WhyNot(Key) : "scribe_no_facts";
        pane.Button(LM.Get("scribe_write"), pane.W - 110f, y, 110f, Bar, Write, false, why == null, LM.Get("scribe_write"), LM.Get(why ?? "scribe_write_tip"));
    }

    private void Write()
    {
        _page = 0;
        HistoryScribe.Write(Source(), Title);
    }

    // 纸上逐字续写，笔在末尾走
    private Action DrawWriting(Pane pane, float top, float height, float y)
    {
        Pane sheet = pane.Blank(0f, top, pane.W, height);
        sheet.Text(Title, 0f, 4f, sheet.W, 30f, BookPage.Red, 21f);
        const float size = 17f, from = 44f;
        float room = sheet.H - from - 92f;
        PixelLabel label = sheet.Text("", 0f, from, sheet.W, room, BookPage.Ink, size, TextAnchor.UpperLeft, true);
        Pane hand = sheet.Sub(0f, sheet.H - 84f, sheet.W, 84f, "Hand");
        // 还没写到的几行
        for (int i = 0; i < 3; i++) hand.Fill(64f, 22f + i * 18f, hand.W * (0.62f - i * 0.09f), 4f, ShellColors.Hex(0xA8935F));
        IconMotion.Attach(hand.Icon("brush", 4f, 8f, 56f), IconMotion.Kind.Write);
        Pane dot = pane.Sub(0f, y + 10f, 12f, 12f, "Dot");
        dot.Object.AddComponent<UnityEngine.UI.Image>().color = ShellColors.Cyan;
        IconMotion.Attach(dot.Rect, IconMotion.Kind.Glow);
        PixelLabel clock = pane.Text("", 20f, y, pane.W - 150f, Bar, ShellColors.Cyan);
        pane.Button(LM.Get("scribe_stop"), pane.W - 92f, y, 92f, Bar, () => HistoryScribe.Stop(Key), true);
        int length = -1;
        string key = Key;
        return () =>
        {
            ScribeJob job = HistoryScribe.JobOf(key);
            if (job == null || label == null) return;
            clock.Text = string.Format(LM.Get("scribe_writing"), (int)job.Seconds);
            string text = job.Text;
            if (text.Length == length) return;
            length = text.Length;
            text = ScribeRules.Clean(text);
            // 纸上放不下了：只留末尾几行
            while (text.Length > 40 && ShellText.HeightOf(text, sheet.W, size) > room) text = text.Substring(Mathf.Max(1, text.Length / 12));
            label.Text = text;
        };
    }

    private void DrawFailed(Pane pane, float top, float height, float y, string why, int status, bool draft)
    {
        string line = status > 0 ? string.Format(LM.Get("scribe_failed_status"), status) : LM.Get("scribe_failed_no_answer");
        if (why is "empty" or "unsafe") line = LM.Get("scribe_failed_" + why + "_tip");
        if (draft) line += LM.Get("scribe_failed_kept");
        Note(pane, top, height, why == "key" ? "keys" : "broken_chain", LM.Get("scribe_failed_" + why), line, true);
        if (draft)
            pane.Button(LM.Get("scribe_see_old"), 0f, y, 92f, Bar, () =>
            {
                HistoryScribe.ClearFailure(Key);
                Redraw();
            }, true);
        pane.Button(LM.Get("scribe_go_settings"), pane.W - 196f, y, 92f, Bar, ModSettingsWindow.OpenScribe, true);
        pane.Button(LM.Get("scribe_retry"), pane.W - 98f, y, 98f, Bar, Write, false, HistoryScribe.WhyNot(Key) == null);
    }

    private void DrawDraft(Pane pane, float top, float height, float y, ScribeDraft draft)
    {
        int pages = pane.Draw(0f, top, pane.W, height, Title, draft.text, _page, to =>
        {
            _page = to;
            Redraw();
        }, Spine, "scribe:" + Key);
        _page = Mathf.Clamp(_page, 0, pages - 1);
        bool wide = pane.W >= 640f;
        float x = wide ? StyleChips(pane, 0f, y + 1f, Redraw) + 10f : 0f;
        // 汉字多的稿子可换竖排、横排(放不下就略去，书库里也能换)
        if (VerticalLayout.Suits(draft.text) && x + 93f <= pane.W - 260f) x += BookPage.LayoutChips(pane, x, y + 1f, Redraw) + 10f;
        if (pages > 1)
        {
            float width = Pane.TextWidth($"{_page + 1} / {pages}", 14f) + 64f;
            pane.Pager(x + width, y + 3f, _page, pages, to =>
            {
                _page = to;
                Redraw();
            });
            x += width + 10f;
        }
        Book kept = LibrarySystem.About(Subject);
        bool stale = kept?.Peek()?.volumes?.Find(volume => volume.key == Key)?.text != draft.text;
        float right = pane.W - 106f;
        // 入藏了就变成去书库看；又有新写的可以再编一次
        if (kept != null && !stale) pane.Button(LM.Get("library_open_book"), right, y, 106f, Bar, () => CultureBooksWindow.Read(kept.id));
        else
            pane.Button(LM.Get(kept == null ? "scribe_publish" : "scribe_republish"), right, y, 106f, Bar, () =>
            {
                if (Publish() == null) WorldTip.showNow(LM.Get("scribe_publish_failed"), false, "top", 3f);
                Redraw();
            }, false, true, LM.Get("scribe_publish"), LM.Get("scribe_publish_tip"));
        // 入藏过的导出整部书册，没入藏的只这一篇
        pane.Button(LM.Get("scribe_export"), right - 74f, y, 68f, Bar, () => Export(Title, draft.text, () =>
        {
            bool vertical = !BookPage.Across && VerticalLayout.Suits(draft.text);
            return kept != null ? BookEpub.Build(kept, vertical) : BookEpub.Draft(Title, draft.text, vertical, Culture);
        }), true, true, LM.Get("scribe_export"), LM.Get("scribe_export_tip"));
        string why = HistoryScribe.WhyNot(Key);
        string again = Again ?? "scribe_rewrite";
        pane.Button(LM.Get(again), right - 148f, y, 68f, Bar, Write, true, why == null, LM.Get(again), LM.Get(why ?? again + "_tip"));
        string facts = string.Format(LM.Get("scribe_facts"), draft.facts);
        float space = right - 154f - x;
        if (space > Pane.TextWidth(facts, 14f) + 32f) pane.IconText("bamboo", facts, x, y + 2f, ShellColors.Muted, 14f);
    }

    // 「AI 撰写」的小签，右缘对齐 right，返回占的宽
    public static float Mark(Pane pane, float right, float y)
    {
        string text = LM.Get("scribe_mark");
        float width = Pane.TextWidth(text, 14f) + 16f;
        pane.Sub(right - width, y, width, 24f, "Mark").Style(ShellStyle.Chip).Text(text, 0f, 0f, width, 24f, ShellColors.Cyan, 14f, TextAnchor.MiddleCenter);
        pane.Hit(right - width, y, width, 24f, null, text, LM.Get("scribe_mark_tip"));
        return width;
    }

    // 存成文本文件，打开所在的文件夹
    // epub：再装订一份书册(用户 2026-12-18)；装订失败只存文本
    public static void Export(string title, string text, Func<byte[]> epub = null)
    {
        try
        {
            string folder = Path.Combine(Application.persistentDataPath, "EmpireCraft_Books");
            Directory.CreateDirectory(folder);
            string name = new string(title.Select(character => Path.GetInvalidFileNameChars().Contains(character) ? '_' : character).ToArray()).Trim();
            if (name.Length == 0) name = "book";
            File.WriteAllText(Path.Combine(folder, name + ".txt"), title + "\n\n" + text + "\n\n" + LM.Get("scribe_mark"));
            if (epub != null)
            {
                try
                {
                    byte[] bytes = epub();
                    if (bytes != null) File.WriteAllBytes(Path.Combine(folder, name + ".epub"), bytes);
                }
                catch (Exception exception)
                {
                    LogService.LogWarning($"[EmpireCraft][史官] 书册没装订成: {exception}");
                }
            }
            WorldTip.showNow(string.Format(LM.Get("scribe_exported"), folder), false, "top", 4f);
            Application.OpenURL("file:///" + folder.Replace('\\', '/'));
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][史官] 没导出成: {exception.Message}");
            WorldTip.showNow(LM.Get("scribe_export_failed"), false, "top", 3f);
        }
    }
}
