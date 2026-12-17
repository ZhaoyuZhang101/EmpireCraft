using System;
using System.Linq;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.UI.Shell;
using EmpireCraft.Scripts.UI.Shell.Pages;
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
        // 能调思考深浅的接口多一行，文风那几行收紧些
        bool thinks = settings.Provider.plain != null;
        float y = 0f, row = thinks ? 34f : 44f, step = thinks ? 55f : 62f;
        foreach (string id in ScribeDesk.Styles)
        {
            bool on = settings.style == id;
            Pane cell = style.Cell(0f, y, style.W, row, on);
            cell.Text(ScribeDesk.StyleName(id), 12f, 0f, 90f, row, on ? ShellColors.Gold : ShellColors.Text);
            cell.Text(LM.Get("scribe_style_" + id + "_tip"), 104f, 0f, style.W - 112f, row, ShellColors.Muted, 14f);
            cell.Hit(0f, 0f, style.W, row, () => Change(() => settings.style = id));
            y += row + (thinks ? 3f : 5f);
        }
        Choices(style, y + 4f, "scribe_set_length", new[] { "short", "middle", "long" }, settings.length, value => settings.length = value);
        Choices(style, y + 4f + step, "scribe_set_language", new[] { "auto", "cz", "ch", "en" }, settings.language, value => settings.language = value);
        if (thinks)
        {
            Choices(style, y + 4f + 2f * step, "scribe_set_think", new[] { "auto", "off", "low", "high" }, settings.think, value => settings.think = value);
            style.Hit(0f, y + 4f + 2f * step, style.W, 22f, null, LM.Get("scribe_set_think"), LM.Get("scribe_set_think_tip"));
        }

        Pane used = body.Card(width + gap, 380f, side, body.H - 380f, LM.Get("scribe_set_used"), "cash_coins");
        // 自己配置的另有总额度与账上余额两行
        ScribeProvider provider = settings.Provider;
        bool tells = !provider.relay && AiLedger.Checks(provider);
        float foot = provider.relay ? 0f : tells ? 72f : 36f;
        DrawUses(used, 0f, used.H - foot, settings);
        if (!provider.relay)
        {
            string wan = LM.Get("scribe_wan");
            float at = used.H - foot + 4f;
            used.Line(0f, at, used.W, "imperial_seal", LM.Get("ai_ruler_budget"), settings.PriceOf(provider) != null
                ? $"{AiRulerPage.Yuan(settings.ai_spent)} / {string.Format(LM.Get("ai_ruler_yuan"), settings.ai_budget.ToString("0.#"))}"
                : $"{ScribeRules.Count(settings.ai_tokens, wan)} / {ScribeRules.Count(settings.ai_token_budget, wan)}", ShellColors.Text);
            // 账上的真余额：只有给了查询地址的那几家有。翻到这页查一回，一分钟里不重复；点了马上再查
            if (tells)
            {
                at += 34f;
                if (settings.Ready) AiLedger.Refresh(provider, 60);
                string found = AiLedger.Shown(provider);
                used.IconText("money_bag", LM.Get("scribe_balance"), 0f, at);
                string left = !string.IsNullOrEmpty(found) ? found : AiLedger.Busy ? "…" : LM.Get(found == null ? "scribe_balance_ask" : "scribe_balance_none");
                used.Button(left, used.W - 120f, at - 1f, 120f, 30f, () => AiLedger.Refresh(provider), true, settings.Ready && !AiLedger.Busy);
            }
        }
        ScribeWatch.Attach(body, Refresh);
        AiRulerWatch.Attach(body, Refresh);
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
        AiLedger.Forget(ScribeSettings.Current.Provider);
        Change(action);
    }

    private void DrawScribeAccount(Pane card, ScribeSettings settings)
    {
        float top = DrawWays(card, settings);
        if (RelayShown(settings))
        {
            DrawRelay(card, top, settings);
            return;
        }
        const int columns = 4;
        const float row = 42f, gap = 6f, label = 70f;
        float wide = (card.W - (columns - 1) * gap) / columns;
        int index = 0;
        foreach (ScribeProvider provider in ScribeArchive.Rules.providers)
        {
            if (provider.relay) continue;
            bool on = settings.Provider.id == provider.id;
            Pane cell = card.Cell(index % columns * (wide + gap), top + index / columns * (row + gap), wide, row, on);
            cell.Text(provider.name.Length > 0 ? provider.name : LM.Get("scribe_provider_" + provider.id), 4f, 0f, wide - 8f, row, on ? ShellColors.Gold : ShellColors.Text, 16f,
                TextAnchor.MiddleCenter);
            string id = provider.id;
            cell.Hit(0f, 0f, wide, row, () => ChangeAccount(() => settings.provider = id), provider.name, provider.local ? LM.Get("scribe_provider_local") : provider.url);
            index++;
        }
        ScribeAccount account = settings.Account;
        float y = top + Mathf.Ceil(index / (float)columns) * (row + gap) + 10f, left = label + 6f, room = card.W - left;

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

        // 单价：每百万 token 多少元，发出 / 写回。预设的有底数，改了模型、自填接口的自己填；不填就按 token 限
        if (!settings.Provider.local)
        {
            (double sent, double received)? price = settings.PriceOf(settings.Provider);
            card.Text(LM.Get("scribe_set_price"), 0f, y, label, 34f, ShellColors.Muted);
            float half = (room - gap) / 2f;
            void Price(float x, double? now, string hint, Action<float> set) => card.Input(x, y, half, 34f,
                now is { } known ? known.ToString("0.###", global::System.Globalization.CultureInfo.InvariantCulture) : "", LM.Get(hint), text =>
                {
                    text = (text ?? "").Trim();
                    bool read = float.TryParse(text, global::System.Globalization.NumberStyles.Float, global::System.Globalization.CultureInfo.InvariantCulture, out float value) &&
                                value is >= 0f and < 100000f;
                    if (!read && text.Length > 0) return;
                    set(read ? value : -1f);
                    ScribeSettings.Save();
                    if (gameObject.activeInHierarchy) StartCoroutine(RefreshNextFrame());
                }, 12);
            // 只填了一头的先记着，两头都有了才算数
            Price(left, account.price_in >= 0f ? account.price_in : price?.sent, "scribe_set_price_in", value =>
            {
                if (account.price_out < 0f && price != null) account.price_out = (float)price.Value.received;
                account.price_in = value;
            });
            Price(left + half + gap, account.price_out >= 0f ? account.price_out : price?.received, "scribe_set_price_out", value =>
            {
                if (account.price_in < 0f && price != null) account.price_in = (float)price.Value.sent;
                account.price_out = value;
            });
            card.Hit(0f, y, label, 34f, null, LM.Get("scribe_set_price"), LM.Get("scribe_set_price_tip"));
            y += 44f;
        }

        // 密钥：只显示头尾；没填过的可以打字，也可以从剪贴板贴
        card.Text(LM.Get("scribe_set_key"), 0f, y, label, 34f, ShellColors.Muted);
        bool kept = !string.IsNullOrEmpty(account.key);
        const float button = 72f;
        // 没填过的多一个按钮，直接打开这家申请密钥的网页
        string keys = settings.Provider.keys;
        float apply = !kept && keys.StartsWith("https://", StringComparison.Ordinal) ? button + gap : 0f;
        if (apply > 0f)
            card.Button(LM.Get("scribe_set_apply"), card.W - button - apply, y, button, 34f, () => Application.OpenURL(keys), false, true, LM.Get("scribe_set_apply"), LM.Get("scribe_set_apply_tip"));
        if (kept) card.Cell(left, y, room - button - gap, 34f).Text(ScribeRules.Mask(account.key), 10f, 0f, room - button - gap - 20f, 34f);
        else
            card.Input(left, y, room - button - gap - apply, 34f, "", LM.Get(settings.Provider.local ? "scribe_set_key_local" : "scribe_set_key_hint"), text =>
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

        bool ready = settings.Ready && !HistoryScribe.Testing;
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
            (string why, int status) = HistoryScribe.FailureOf(HistoryScribe.TestKey) ?? ("network", 0);
            state = LM.Get("scribe_failed_" + why);
            if (status > 0) state += " " + status;
            tone = ShellColors.Red;
        }
        if (state != null) card.Text(state, left + 170f, y, card.W - left - 170f, 36f, tone);
        y += 54f;
        // 把发出去的是什么说清楚
        card.Fill(0f, y - 8f, card.W, 2f, ShellColors.Rule);
        card.Paragraph(0f, y, card.W, LM.Get("scribe_set_about"), ShellColors.Muted, 14f);
    }
}
