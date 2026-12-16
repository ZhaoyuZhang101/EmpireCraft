using System;
using System.Linq;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Windows;

// 设置·史官(参考稿 w03)：修史立传用哪家写作接口、怎么写、用了多少。
// 密钥只显示头尾，存在本机单独一个文件里(见 ScribeSettings)；不填就没有 AI 修史，别的照旧
public partial class ModSettingsWindow
{
    private const string ScribeCategory = "mod_settings_cat_scribe";
    // 别处点「去设置」进来的：打开就翻到这一类
    private static bool _toScribe;

    public static void OpenScribe()
    {
        if (Instance == null) return;
        _toScribe = true;
        ScrollWindow.showWindow(WindowId);
    }

    private void DrawScribe(Pane body)
    {
        const float gap = 8f, side = 330f;
        ScribeSettings settings = ScribeSettings.Current;
        float width = body.W - side - gap;
        DrawScribeAccount(body.Card(0f, 0f, width, body.H, LM.Get("scribe_set_account"), "keys", null, settings.Ready), settings);
        Pane style = body.Card(width + gap, 0f, side, 372f, LM.Get("scribe_set_writing"), "brush");
        float y = 0f;
        foreach (string id in ScribeDesk.Styles)
        {
            bool on = settings.style == id;
            Pane cell = style.Cell(0f, y, style.W, 44f, on);
            cell.Text(ScribeDesk.StyleName(id), 12f, 0f, 90f, 44f, on ? ShellColors.Gold : ShellColors.Text);
            cell.Text(LM.Get("scribe_style_" + id + "_tip"), 104f, 0f, style.W - 112f, 44f, ShellColors.Muted, 14f);
            cell.Hit(0f, 0f, style.W, 44f, () => Change(() => settings.style = id));
            y += 49f;
        }
        Choices(style, y + 4f, "scribe_set_length", new[] { "short", "middle", "long" }, settings.length, value => settings.length = value);
        Choices(style, y + 66f, "scribe_set_language", new[] { "auto", "cz", "ch", "en" }, settings.language, value => settings.language = value);

        Pane used = body.Card(width + gap, 380f, side, body.H - 380f, LM.Get("scribe_set_used"), "cash_coins");
        string wan = LM.Get("scribe_wan");
        float at = 0f;
        void Row(string icon, string key, string value)
        {
            used.Line(0f, at, used.W, icon, LM.Get(key), value, ShellColors.Text);
            at += 32f;
        }
        Row("tablet", "scribe_used_annals", settings.annals.ToString());
        Row("minister", "scribe_used_lives", settings.lives.ToString());
        Row("envoy", "scribe_used_sent", ScribeRules.Count(settings.sent, wan));
        Row("brush", "scribe_used_received", ScribeRules.Count(settings.received, wan));
        used.Paragraph(0f, at + 8f, used.W, LM.Get("scribe_used_tip"), ShellColors.Muted, 14f);
        ScribeWatch.Attach(body, Refresh);
    }

    private void Choices(Pane pane, float y, string title, string[] options, string current, Action<string> set)
    {
        pane.Text(LM.Get(title), 0f, y, pane.W, 22f, ShellColors.Muted, 14f);
        pane.Chips(0f, y + 24f, options.Select(option => (LM.Get(title + "_" + option), option == current, (UnityEngine.Events.UnityAction)(() => Change(() => set(option))))).ToArray());
    }

    // 剪贴板在界面模块的程序集里，手机上编译源码时未必引用得到：按名字取
    private static string Clipboard() =>
        Type.GetType("UnityEngine.GUIUtility, UnityEngine.IMGUIModule")?.GetProperty("systemCopyBuffer")?.GetValue(null) as string ?? "";

    private void Change(Action action)
    {
        action();
        ScribeSettings.Save();
        Refresh();
    }

    // 接口、地址、模型、密钥改了：上回试的不作数
    private void ChangeAccount(Action action)
    {
        HistoryScribe.ForgetTest();
        Change(action);
    }

    private void DrawScribeAccount(Pane card, ScribeSettings settings)
    {
        const float row = 46f, gap = 6f, label = 70f;
        float wide = (card.W - 2f * gap) / 3f;
        int index = 0;
        foreach (ScribeProvider provider in ScribeArchive.Rules.providers)
        {
            bool on = settings.Provider.id == provider.id;
            Pane cell = card.Cell(index % 3 * (wide + gap), index / 3 * (row + gap), wide, row, on);
            cell.Text(provider.name.Length > 0 ? provider.name : LM.Get("scribe_provider_" + provider.id), 4f, 0f, wide - 8f, row, on ? ShellColors.Gold : ShellColors.Text, 16f,
                TextAnchor.MiddleCenter);
            string id = provider.id;
            cell.Hit(0f, 0f, wide, row, () => ChangeAccount(() => settings.provider = id), provider.name, provider.local ? LM.Get("scribe_provider_local") : provider.url);
            index++;
        }
        ScribeAccount account = settings.Account;
        float y = Mathf.Ceil(index / 3f) * (row + gap) + 10f, left = label + 6f, room = card.W - left;

        // 输入框回车或失焦时改值，重画放到下一帧，不在输入框自己的事件里拆掉它
        void Field(string key, string value, string hint, Action<string> set)
        {
            card.Text(LM.Get(key), 0f, y, label, 34f, ShellColors.Muted);
            card.Input(left, y, room, 34f, value, hint, text =>
            {
                text = (text ?? "").Trim();
                if (text == value) return;
                HistoryScribe.ForgetTest();
                set(text);
                ScribeSettings.Save();
                if (gameObject.activeInHierarchy) StartCoroutine(RefreshNextFrame());
            }, 400);
            y += 44f;
        }
        Field("scribe_set_url", account.url, "https://", text => account.url = text);
        Field("scribe_set_model", account.model, LM.Get("scribe_set_model"), text => account.model = text);

        // 密钥：只显示头尾；没填过的可以打字，也可以从剪贴板贴
        card.Text(LM.Get("scribe_set_key"), 0f, y, label, 34f, ShellColors.Muted);
        bool kept = !string.IsNullOrEmpty(account.key);
        const float button = 72f;
        if (kept) card.Cell(left, y, room - button - gap, 34f).Text(ScribeRules.Mask(account.key), 10f, 0f, room - button - gap - 20f, 34f);
        else
            card.Input(left, y, room - button - gap, 34f, "", LM.Get(settings.Provider.local ? "scribe_set_key_local" : "scribe_set_key_hint"), text =>
            {
                text = (text ?? "").Trim();
                if (text.Length == 0) return;
                HistoryScribe.ForgetTest();
                account.key = text;
                ScribeSettings.Save();
                if (gameObject.activeInHierarchy) StartCoroutine(RefreshNextFrame());
            }, 400);
        if (kept) card.Button(LM.Get("scribe_set_clear"), card.W - button, y, button, 34f, () => ChangeAccount(() => account.key = ""), true);
        else
            card.Button(LM.Get("scribe_set_paste"), card.W - button, y, button, 34f, () =>
            {
                string text = Clipboard().Trim();
                // 一眼不像密钥的不收(整段文字、换了行的)
                if (text.Length is 0 or > 400 || text.Any(char.IsWhiteSpace)) WorldTip.showNow(LM.Get("scribe_set_paste_bad"), false, "top", 3f);
                else ChangeAccount(() => account.key = text);
            }, true);
        y += 42f;
        y += card.Paragraph(left, y, room, LM.Get("scribe_set_key_tip"), ShellColors.Muted, 14f) + 12f;

        bool ready = settings.Ready && !HistoryScribe.Busy;
        card.Button(LM.Get("scribe_set_test"), left, y, 110f, 36f, HistoryScribe.Test, false, ready, LM.Get("scribe_set_test"), LM.Get("scribe_set_test_tip"));
        string state = null;
        Color32 tone = ShellColors.Muted;
        if (HistoryScribe.Testing)
        {
            IconMotion.Attach(card.Icon("brush", left + 122f, y + 4f), IconMotion.Kind.Write);
            state = LM.Get("scribe_set_testing");
            tone = ShellColors.Cyan;
        }
        else if (HistoryScribe.TestPassed == true)
        {
            card.Text("✓", left + 122f, y, 28f, 36f, ShellColors.Green, 20f, TextAnchor.MiddleCenter);
            state = string.Format(LM.Get("scribe_set_passed"), HistoryScribe.TestSeconds.ToString("0.0"));
            tone = ShellColors.Green;
        }
        else if (HistoryScribe.TestPassed == false)
        {
            card.Icon("broken_chain", left + 122f, y + 4f);
            state = LM.Get("scribe_failed_" + (HistoryScribe.FailedWhy ?? "network"));
            if (HistoryScribe.FailedStatus > 0) state += " " + HistoryScribe.FailedStatus;
            tone = ShellColors.Red;
        }
        if (state != null) card.Text(state, left + 170f, y, card.W - left - 170f, 36f, tone);
        y += 54f;
        // 把发出去的是什么说清楚
        card.Fill(0f, y - 8f, card.W, 2f, ShellColors.Rule);
        card.Paragraph(0f, y, card.W, LM.Get("scribe_set_about"), ShellColors.Muted, 14f);
    }
}
