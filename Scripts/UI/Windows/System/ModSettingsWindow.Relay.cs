using System;
using System.Collections;
using System.Globalization;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.UI.Shell;
using EmpireCraft.Scripts.UI.Shell.Pages;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Windows;

// 设置·史官里充值这一路(参考稿 dh01~dh03)：充值、贴订单号开通、看余额。不会填接口的走这里，会填的走「自己配置」
public partial class ModSettingsWindow
{
    private const float WaysHeight = 82f;
    // 已开通，点了「换订单号」
    private bool _reorder;
    // 贴单号那会儿开通过几回(ScribeRelay.Claims)：变了就是办成了
    private int _claims;
    // 眼下翻在哪一路；空 = 正用着的那一路。没开通过就是自己配置，点了才翻到充值
    private bool? _relayShown;

    private bool RelayShown(ScribeSettings settings) => ScribeRelay.Open && (_relayShown ?? settings.Provider.relay);

    // 翻过去；真用上哪一路：自己配置的当即换，充值的要开通过才换，只翻开看不动原来的接口
    private void ShowWay(ScribeSettings settings, bool relay)
    {
        _relayShown = relay;
        bool opened = !string.IsNullOrWhiteSpace(ScribeRelay.Account.key);
        if (relay == settings.Provider.relay || relay && !opened)
        {
            Refresh();
            return;
        }
        ChangeAccount(() =>
        {
            if (relay) settings.own_provider = settings.Provider.id;
            settings.provider = relay ? ScribeRelay.Provider.id : settings.Own.id;
        });
    }

    // 两条路并排；返回占的高。充值没开张就只有自己配置，不画
    private float DrawWays(Pane card, ScribeSettings settings)
    {
        if (!ScribeRelay.Open) return 0f;
        const float gap = 8f, tall = 66f;
        float wide = (card.W - gap) / 2f;
        bool relay = RelayShown(settings);
        void Way(float x, string icon, string key, bool on, bool to)
        {
            Pane cell = card.Cell(x, 0f, wide, tall, on);
            cell.Icon(icon, 16f, 11f, 44f);
            cell.Text(LM.Get(key), 74f, 9f, wide - 80f, 26f, on ? ShellColors.Gold : ShellColors.Text, 20f);
            cell.Text(LM.Get(key + "_tip"), 74f, 36f, wide - 80f, 20f, ShellColors.Muted, 14f);
            if (!on) cell.Hit(0f, 0f, wide, tall, () => ShowWay(settings, to));
        }
        Way(0f, "keys", "scribe_way_own", !relay, false);
        Way(wide + gap, "cash_coins", "scribe_way_relay", relay, true);
        card.Fill(0f, tall + 6f, card.W, 2f, ShellColors.Rule);
        return WaysHeight;
    }

    private void DrawRelay(Pane card, float top, ScribeSettings settings)
    {
        bool opened = !string.IsNullOrWhiteSpace(ScribeRelay.Account.key);
        if (_reorder && ScribeRelay.Claims != _claims) _reorder = false;
        if (opened && !_reorder)
        {
            // 翻到这页就对一次账，一分钟里不重复
            ScribeRelay.Refresh(60);
            DrawBalance(card, top, settings);
        }
        else DrawOrder(card, top, opened);
    }

    private static string Yuan(double value) => "¥" + AiRulerPage.Yuan(value);

    private static void Shop(Pane card, float x, float y, float width, float height, bool quiet)
    {
        string shop = ScribeRelay.Rules.shop;
        bool ready = shop.StartsWith("https://", StringComparison.Ordinal);
        card.Button(LM.Get("relay_shop"), x, y, width, height, () => Application.OpenURL(shop), quiet, ready, LM.Get("relay_shop"), LM.Get(ready ? "relay_shop_tip" : "relay_shop_none"));
    }

    // ───────── 还没开通 ─────────
    private void DrawOrder(Pane card, float top, bool opened)
    {
        const float gap = 26f, step = 88f;
        float wide = (card.W - 2f * gap) / 3f, y = top;
        (string icon, string key)[] steps = { ("cash_coins", "relay_step_pay"), ("bamboo", "relay_step_copy"), ("brush", "relay_step_paste") };
        for (int i = 0; i < steps.Length; i++)
        {
            float x = i * (wide + gap);
            Pane cell = card.Cell(x, y, wide, step);
            cell.Icon(steps[i].icon, wide / 2f - 22f, 9f, 44f);
            cell.Text(LM.Get(steps[i].key), 2f, 56f, wide - 4f, 28f, ShellColors.Text, 18f, TextAnchor.MiddleCenter);
            // 哪个号码才是订单号，悬停说明
            if (steps[i].key == "relay_step_copy") cell.Hit(0f, 0f, wide, step, null, LM.Get("relay_step_copy"), LM.Get("relay_step_copy_tip"));
            if (i > 0) card.Text("›", x - gap, y, gap, step, ShellColors.Gold, 22f, TextAnchor.MiddleCenter);
        }
        y += step + 10f;
        y += DrawSupport(card, y) + 8f;
        y += DrawOwnHint(card, y) + 8f;

        const float button = 72f;
        // 等中转回话时不收第二个
        if (ScribeRelay.Redeeming)
        {
            IconMotion.Attach(card.Icon("brush", 4f, y + 4f), IconMotion.Kind.Write);
            card.Text(LM.Get("relay_checking"), 42f, y, card.W - 42f, 36f, ShellColors.Cyan);
        }
        else
        {
            card.Input(0f, y, card.W - button - 8f, 36f, "", LM.Get("relay_order_hint"), text =>
            {
                if (string.IsNullOrWhiteSpace(text)) return;
                // 输入框的事件里不拆它自己
                if (gameObject.activeInHierarchy) StartCoroutine(RedeemNextFrame(text));
            }, 60);
            card.Button(LM.Get("scribe_set_paste"), card.W - button, y, button, 36f, () => Redeem(Clipboard()), true, !ScribeRelay.Busy);
        }
        y += 46f;
        if (ScribeRelay.Failed != null || ScribeRelay.Waiting)
        {
            string failed = FailedWords();
            // 爱发电还没入账、等着自动再查的不算出错
            if (ScribeRelay.Waiting) IconMotion.Attach(card.Icon("brush", 0f, y), IconMotion.Kind.Write);
            else card.Icon("broken_chain", 0f, y);
            card.Text(LM.Get(failed), 34f, y, card.W - 34f, 28f, ScribeRelay.Waiting ? ShellColors.Cyan : ShellColors.Red);
            // 订单号不对的：悬停说该贴哪个号码、怎么办
            if (ScribeRelay.OrderFailed || ScribeRelay.Waiting) card.Hit(0f, y, card.W, 28f, null, LM.Get(failed), LM.Get(failed + "_tip"));
        }

        float foot = card.H - 38f;
        card.IconText("envoy", LM.Get("relay_about"), 0f, foot - 64f, ShellColors.Muted, 14f, card.W - 34f);
        card.IconText("lock", LM.Get("relay_kept"), 0f, foot - 35f, ShellColors.Muted, 14f, card.W - 34f);
        Shop(card, 0f, foot, 130f, 36f, false);
        if (opened)
            card.Button(LM.Get("relay_back"), card.W - 110f, foot, 110f, 36f, () =>
            {
                _reorder = false;
                ScribeRelay.Forget();
                Refresh();
            }, true);
    }

    // 充进来的钱怎么分：用量、赞助模组开发者、爱发电抽成，各占多少、是多少钱；返回占的高
    private const float SupportTall = 144f;

    private static float DrawSupport(Pane card, float y)
    {
        const float line = 24f, tall = SupportTall;
        RelayRules rules = ScribeRelay.Rules;
        Pane cell = card.Cell(0f, y, card.W, tall);
        float wide = cell.W - 28f, support = Mathf.Clamp01(rules.support), channel = Mathf.Clamp(rules.channel, 0f, 1f - support), use = 1f - support - channel;
        string Share(float part) => (part * 100f).ToString("0.#", CultureInfo.InvariantCulture) + "%";
        string gift = string.Format(LM.Get("relay_support"), Share(support));
        float right = Mathf.Min(Pane.TextWidth(gift, 15f) + 4f, wide * 0.6f);
        cell.Text(string.Format(LM.Get("relay_sample"), "¥" + rules.sample.ToString("0.##", CultureInfo.InvariantCulture)), 14f, 7f, wide - right - 8f, 28f, ShellColors.Text, 18f);
        cell.Text(gift, 14f + wide - right, 7f, right, 28f, ShellColors.Gold, 15f, TextAnchor.MiddleRight);
        Color32 plain = ShellColors.Hex(0x6B7068), brass = ShellColors.Hex(0xB08A3E);
        cell.Bar(14f, 39f, wide, 18f, (use, ShellColors.For), (support, brass), (channel, plain));
        float at = 63f;
        void Part(string key, float part, Color32 color, Color32 ink)
        {
            cell.Fill(14f, at + 7f, 10f, 10f, color);
            cell.Text(LM.Get(key), 31f, at, wide - 157f, line, ink, 16f);
            cell.Text(Share(part), 14f + wide - 136f, at, 56f, line, ink, 16f, TextAnchor.MiddleRight);
            cell.Text(Yuan(part * rules.sample), 14f + wide - 76f, at, 76f, line, ink, 16f, TextAnchor.MiddleRight);
            at += line;
        }
        Part("relay_part_use", use, ShellColors.For, ShellColors.Text);
        Part("relay_part_support", support, brass, ShellColors.Gold);
        Part("relay_part_channel", channel, plain, ShellColors.Muted);
        cell.Hit(0f, 0f, cell.W, tall, null, gift, LM.Get("relay_support_tip"));
        return tall;
    }

    // 有密钥的不必充值：领去自己配置
    private float DrawOwnHint(Pane card, float y)
    {
        const float tall = 40f, button = 104f;
        Pane cell = card.Cell(0f, y, card.W, tall);
        cell.IconText("keys", LM.Get("relay_own_hint"), 10f, 6f, ShellColors.Text, 15f, cell.W - button - 60f);
        ScribeSettings settings = ScribeSettings.Current;
        cell.Button(LM.Get("scribe_way_own"), cell.W - button - 5f, 5f, button, 30f, () => ShowWay(settings, false), true, true,
            LM.Get("scribe_way_own"), LM.Get("relay_own_tip"));
        return tall;
    }

    private IEnumerator RedeemNextFrame(string text)
    {
        yield return null;
        Redeem(text);
    }

    private void Redeem(string text)
    {
        // 核对时留在这一面，没办成的缘由写在输入框下；办成了(Claims 变了)才翻到余额那一面
        _claims = ScribeRelay.Claims;
        _reorder = !string.IsNullOrWhiteSpace(ScribeRelay.Account.key);
        ScribeRelay.Redeem(text);
        Refresh();
    }

    // 没办成的说法：订单号不对的各有一句(relay_failed_*)，其余与自己配置的同一套
    private static string FailedWords() => ScribeRelay.Waiting ? "relay_failed_order_pending" : (ScribeRelay.OrderFailed ? "relay_failed_" : "scribe_failed_") + ScribeRelay.Failed;

    // ───────── 已开通 ─────────
    private void DrawBalance(Pane card, float top, ScribeSettings settings)
    {
        RelayRules rules = ScribeRelay.Rules;
        bool known = settings.relay_left >= 0d, expired = new RelayBalance { Until = settings.relay_until }.Expired;
        bool spent = known && settings.relay_left < 0.01d || expired, low = known && !spent && settings.relay_left < rules.low;
        const float tall = 176f, stub = 132f;
        DrawTicket(card.Sub(0f, top, card.W, tall), stub, settings, known, spent, expired ? "relay_stamp_expired" : spent ? "relay_stamp_spent" : low ? "relay_stamp_low" : "relay_stamp_open");

        float y = top + tall + 8f, foot = card.H - 38f;
        card.Text(LM.Get("relay_can"), 0f, y, card.W, 26f, ShellColors.Gold);
        card.Hit(0f, y, card.W, 26f, null, LM.Get("relay_can"), LM.Get("relay_can_tip"));
        y += 28f;
        const float gap = 8f;
        float wide = (card.W - 2f * gap) / 3f, room = foot - 42f - y, box = Mathf.Min(150f, room - SupportTall - gap);
        // 钱怎么分也写在这页；窗口矮了放不下就只留还能用多少
        bool split = box >= 92f;
        if (!split) box = Mathf.Min(150f, room);
        double left = spent ? 0d : settings.relay_left;
        void Can(int at, string icon, string key, double each, string unit)
        {
            Pane cell = card.Cell(at * (wide + gap), y, wide, box);
            float size = Mathf.Clamp(box - 66f, 28f, 72f);
            cell.Icon(icon, wide / 2f - size / 2f, 8f, size, spent);
            cell.Text(LM.Get(key), 0f, box - 56f, wide, 22f, ShellColors.Muted, 14f, TextAnchor.MiddleCenter);
            cell.Text(known ? string.Format(LM.Get(unit), RelayRules.Times(left, each)) : "—", 0f, box - 34f, wide, 28f, spent ? ShellColors.Muted : ShellColors.Gold, 19f, TextAnchor.MiddleCenter);
        }
        Can(0, "tablet", "relay_use_scribe", rules.per_scribe, "relay_about_pieces");
        Can(1, "imperial_seal", "relay_use_ruler", rules.per_ruler, "relay_about_times");
        Can(2, "minister", "relay_use_audience", rules.per_audience, "relay_about_times");
        if (split) DrawSupport(card, y + box + gap);

        string state = ScribeRelay.Busy ? LM.Get("relay_checking") : ScribeRelay.Failed != null || ScribeRelay.Waiting ? LM.Get(FailedWords())
            : expired ? LM.Get("relay_state_expired") : spent ? LM.Get("relay_state_spent") : "● " + LM.Get("relay_state_open");
        Color32 tone = ScribeRelay.Busy || ScribeRelay.Waiting ? ShellColors.Cyan : ScribeRelay.Failed != null || spent ? ShellColors.Red : ShellColors.Green;
        card.Text(state, 0f, foot - 36f, card.W, 28f, tone, 15f);
        float third = (card.W - 2f * gap) / 3f;
        card.Button(LM.Get("relay_refresh"), 0f, foot, third, 36f, () => ScribeRelay.Refresh(), true, !ScribeRelay.Busy);
        card.Button(LM.Get("relay_reorder"), third + gap, foot, third, 36f, () =>
        {
            _reorder = true;
            ScribeRelay.Forget();
            Refresh();
        }, true, !ScribeRelay.Busy, LM.Get("relay_reorder"), LM.Get("relay_reorder_tip"));
        Shop(card, 2f * (third + gap), foot, third, 36f, false);
    }

    // 一张票据：左边余额与余额条，右边存根盖印；用尽了褪色
    private static void DrawTicket(Pane ticket, float stub, ScribeSettings settings, bool known, bool spent, string stamp)
    {
        Color32 Tone(int rgb)
        {
            Color32 color = ShellColors.Hex(rgb);
            if (!spent) return color;
            byte grey = (byte)((color.r * 0.3f + color.g * 0.59f + color.b * 0.11f) * 0.75f);
            return new Color32(grey, grey, grey, 255);
        }
        Color32 paper = Tone(0xCFBD90), dark = Tone(0x8A7748), ink = Tone(0x6B5536), red = Tone(0x8A2A1C), edge = ShellColors.Hex(0x12130F);
        float main = ticket.W - stub;
        ticket.Fill(0f, 0f, ticket.W, ticket.H, edge);
        ticket.Fill(2f, 2f, ticket.W - 4f, ticket.H - 4f, paper);
        ticket.Fill(2f, 2f, ticket.W - 4f, 2f, Tone(0xE6D7AE));
        ticket.Fill(2f, ticket.H - 5f, ticket.W - 4f, 3f, Tone(0xA8935F));
        for (float at = 16f; at < ticket.H - 20f; at += 12f) ticket.Fill(main - 2f, at, 4f, 7f, dark);
        // 上下两个缺口
        foreach (float at in new[] { 0f, ticket.H - 10f }) ticket.Fill(main - 11f, at, 22f, 10f, edge);

        float wide = main - 40f;
        ticket.Text(LM.Get("relay_left"), 20f, 12f, 120f, 26f, ink);
        string until = ScribeRelay.Until(settings.relay_until);
        if (until.Length > 0) ticket.Text(string.Format(LM.Get("relay_until"), until), 20f, 12f, wide, 26f, ink, 14f, TextAnchor.MiddleRight);
        string left = known ? Yuan(RelayRules.Shown(settings.relay_left)) : "¥ …";
        float big = Pane.TextWidth(left, 38f) + 4f;
        ticket.Text(left, 20f, 56f, big, 50f, red, 38f);
        if (known && settings.relay_total > 0d) ticket.Text("/ " + AiRulerPage.Yuan(settings.relay_total), 28f + big, 68f, wide - big - 8f, 30f, ink, 17f);
        float share = known && settings.relay_total > 0d ? Mathf.Clamp01((float)(settings.relay_left / settings.relay_total)) : 0f;
        ticket.Fill(20f, ticket.H - 38f, wide, 16f, Tone(0x4A3A1C));
        ticket.Fill(22f, ticket.H - 36f, wide - 4f, 12f, dark);
        ticket.Fill(22f, ticket.H - 36f, (wide - 4f) * share, 12f, red);

        ticket.Icon("imperial_seal", main + stub / 2f - 24f, 20f, 48f, spent);
        string text = LM.Get(stamp);
        float box = Mathf.Min(stub - 16f, Pane.TextWidth(text, 17f) + 20f), from = main + (stub - box) / 2f;
        ticket.Outline(from, 80f, box, 34f, red, 3f);
        ticket.Text(text, from + 2f, 80f, box - 4f, 34f, red, 17f, TextAnchor.MiddleCenter);
        if (settings.relay_tail.Length > 0)
            ticket.Text(string.Format(LM.Get("relay_tail"), settings.relay_tail), main + 4f, 124f, stub - 8f, 24f, ink, 14f, TextAnchor.MiddleCenter);
    }

    // ───────── 用量：三样各做了多少、花了多少 ─────────
    private static void DrawUses(Pane used, float top, float height, ScribeSettings settings)
    {
        string wan = LM.Get("scribe_wan");
        const float gap = 6f;
        float tall = (height - 2f * gap) / 3f;
        void Use(int at, string icon, string key, string count, double cost, string tip = null)
        {
            Pane cell = used.Cell(0f, top + at * (tall + gap), used.W, tall);
            float size = Mathf.Min(44f, tall - 6f);
            cell.Icon(icon, 12f, (tall - size) / 2f, size);
            cell.Text(LM.Get(key), 24f + size, 0f, 130f, tall, ShellColors.Text, 17f);
            bool two = tall >= 50f;
            cell.Text(count, cell.W - 164f, two ? tall / 2f - 24f : 0f, two ? 152f : 78f, two ? 26f : tall, ShellColors.Text, 17f, TextAnchor.MiddleRight);
            // 先照单价记，隔一阵拿真余额改准(见 AiLedger)
            cell.Text(cost > 0d ? "~" + Yuan(cost) : "", cell.W - 84f, two ? tall / 2f + 2f : 0f, 72f, two ? 20f : tall, ShellColors.Muted, 14f, TextAnchor.MiddleRight);
            if (tip != null) cell.Hit(0f, 0f, cell.W, tall, null, LM.Get(key), tip);
        }
        Use(0, "tablet", "relay_use_scribe", string.Format(LM.Get("relay_pieces"), settings.annals + settings.lives), settings.scribe_cost,
            $"{LM.Get("scribe_used_annals")} {settings.annals}\n{LM.Get("scribe_used_lives")} {settings.lives}\n{LM.Get("scribe_used_sent")} {ScribeRules.Count(settings.sent, wan)}\n{LM.Get("scribe_used_received")} {ScribeRules.Count(settings.received, wan)}");
        Use(1, "imperial_seal", "relay_use_ruler", string.Format(LM.Get("ai_ruler_times"), Mathf.Max(0, settings.ai_asks - settings.audience_asks)),
            Math.Max(0d, settings.ai_cost - settings.audience_cost));
        Use(2, "minister", "relay_use_audience", string.Format(LM.Get("ai_ruler_times"), settings.audience_asks), settings.audience_cost);
    }
}
