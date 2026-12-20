using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Windows;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.UI;

namespace EmpireCraft.Scripts.UI.Shell.Pages;

// 召见问对几处公用的部件(参考稿 y01~y05)：殿上的景、说话的框、真假记号、问句与输入、处置，还有没填接口、正在思量、不肯说、没有回话四样牌子
public static class AudienceParts
{
    // ───────── 殿上 ─────────
    // 御座在正中，丹陛三级、红毯到底；瓦檐一系红柱彩梁，别系照本地的墙柱。君主坐着，站着的人由页面摆
    public static Pane Hall(Pane page, Kingdom host, float x, float y, float width, float height)
    {
        var art = new SceneCanvas(width, height, SceneCanvas.Rgb(34, 31, 25));
        SceneRoof roof = SceneCanvas.RoofOf(host);
        Color32 nation = SceneCanvas.Shade(ShellArt.Nation(host), 0.78f), deep = SceneCanvas.Shade(nation, 0.66f), wall = SceneCanvas.WallColor(roof), post = SceneCanvas.PostColor(roof),
            gilt = SceneCanvas.Rgb(184, 142, 66);
        int middle = art.W / 2;
        const int floor = 62;
        art.Box(0, 0, art.W, floor, wall);
        for (int at = 0; at < art.W; at += 8) art.Down(at, 0, floor, SceneCanvas.Shade(wall, 0.86f));
        art.Bricks(0, floor, art.W, art.H, SceneCanvas.Rgb(43, 40, 32), 28, 14);
        art.Beam(0, 6);
        foreach (int at in new[] { 14, 74, art.W - 88, art.W - 28 })
        {
            art.Pillar(at, 9, floor + 6, 14, post);
            art.Box(at - 1, 9, at + 14, 13, SceneCanvas.Brass);
            art.Box(at - 2, floor + 3, at + 15, floor + 9, SceneCanvas.Ink);
            art.Box(at - 1, floor + 4, at + 14, floor + 8, SceneCanvas.Stone);
        }
        for (int i = 0; i < 3; i++)
        {
            int half = 66 + i * 16, top = floor - 2 + i * 9;
            Color32 step = SceneCanvas.Rgb(118 - i * 12, 112 - i * 12, 96 - i * 11);
            art.Box(middle - half, top, middle + half, top + 9, step);
            art.Across(middle - half, middle + half, top, SceneCanvas.Rgb(160, 152, 130));
            art.Across(middle - half, middle + half, top + 9, SceneCanvas.Ink);
        }
        art.Box(middle - 21, floor - 2, middle + 21, art.H, nation);
        art.Box(middle - 21, floor - 2, middle - 20, art.H, gilt);
        art.Box(middle + 20, floor - 2, middle + 21, art.H, gilt);
        for (int at = floor + 28; at < art.H; at += 22)
        {
            art.Line(middle, at, middle + 6, at + 6, deep);
            art.Line(middle + 6, at + 6, middle, at + 12, deep);
            art.Line(middle, at + 12, middle - 6, at + 6, deep);
            art.Line(middle - 6, at + 6, middle, at, deep);
        }
        // 御屏与御座
        art.Box(middle - 30, 12, middle + 30, floor - 2, deep);
        art.Frame(middle - 30, 12, middle + 30, floor - 2, gilt);
        art.Box(middle - 26, 15, middle + 26, floor - 3, nation);
        art.Oval(middle, 29f, 13f, 13f, SceneCanvas.Rgb(212, 168, 76));
        art.Box(middle - 19, 40, middle + 19, floor - 2, SceneCanvas.Rgb(150, 108, 44));
        art.Frame(middle - 19, 40, middle + 19, floor - 2, SceneCanvas.Rgb(58, 38, 16));
        art.Box(middle - 15, 44, middle + 15, floor - 6, gilt);
        Pane stage = art.Place(page, x, y, width, height);
        stage.Figure(host.RulerPerson(), width / 2f, (floor - 5) * 2f, 4f, null, null, host);
        return stage;
    }

    // 说话的框：左上名牌、右上神色、当中话。返回框顶，好让人站在框上头
    public static float Speech(Pane stage, string name, string mood, string words, Color32? moodColor = null)
    {
        const float side = 14f, size = 18f;
        string quoted = string.Format(LM.Get("audience_quote"), words);
        float wide = stage.W - side * 2f, body = Mathf.Max(48f, ShellText.HeightOf(quoted, wide - 32f, size)), tall = body + 40f, top = stage.H - tall - 14f;
        Pane box = stage.Sub(side, top, wide, tall, "Speech");
        box.Fill(0f, 0f, wide, tall, ShellColors.Alpha(ShellColors.Hex(0x1A1813), 0.95f));
        box.Outline(0f, 0f, wide, tall, ShellColors.Edge, 4f);
        box.Outline(4f, 4f, wide - 8f, tall - 8f, ShellColors.Trim);
        box.Paragraph(16f, 24f, wide - 32f, quoted, ShellColors.Text, size);
        float plate = Mathf.Min(wide * 0.6f, Pane.TextWidth(name) + 24f);
        Pane tag = box.Sub(12f, -14f, plate, 30f, "Name");
        tag.Fill(0f, 0f, plate, 30f, ShellColors.Edge);
        tag.Fill(2f, 2f, plate - 4f, 26f, ShellColors.Hex(0x7A2A20));
        tag.Text(name, 8f, 0f, plate - 12f, 30f, ShellColors.Cream, 16f, TextAnchor.MiddleCenter);
        if (string.IsNullOrEmpty(mood)) return top - 14f;
        float look = Mathf.Min(wide * 0.3f, Pane.TextWidth(mood, 15f) + 22f);
        Pane face = box.Sub(wide - look - 12f, -14f, look, 28f, "Mood");
        face.Fill(0f, 0f, look, 28f, ShellColors.Edge);
        face.Fill(2f, 2f, look - 4f, 24f, ShellColors.Cell);
        face.Text(mood, 6f, 0f, look - 12f, 28f, moodColor ?? ShellColors.Muted, 15f, TextAnchor.MiddleCenter);
        return top - 14f;
    }

    // ───────── 真假 ─────────
    private static readonly string[][] Shapes =
    {
        new[] { "#.....#", ".#...#.", "..#.#..", "...#...", "..#.#..", ".#...#.", "#.....#" },
        new[] { "......#", "......#", ".....#.", ".....#.", "#...#..", ".#.#...", "..#...." },
        new[] { ".###...", "#...#..", "....#..", "...#...", "..#....", ".......", "..#...." }
    };

    private static readonly Color32[] Tones = { ShellColors.Red, ShellColors.Green, ShellColors.Gold };

    public static void Verdict(Pane pane, float x, float y, int verdict)
    {
        // 谈不成的同"不实"一样打叉
        if (verdict == AudienceMark.Barred) verdict = AudienceMark.False;
        string[] shape = Shapes[Mathf.Clamp(verdict, 0, 2)];
        for (int row = 0; row < shape.Length; row++)
            for (int column = 0; column < shape[row].Length; column++)
                if (shape[row][column] == '#') pane.Fill(x + column * 2f, y + row * 2f, 2f, 2f, Tones[Mathf.Clamp(verdict, 0, 2)]);
    }

    // 他的说法一行、实情一行、右边记号
    public static void Mark(Pane pane, float x, float y, float width, AudienceMark mark)
    {
        Pane cell = pane.Cell(x, y, width, 62f);
        cell.Icon(mark.icon, 10f, 16f);
        cell.Text(mark.says, 48f, 7f, width - 78f, 24f, ShellColors.Text, 17f);
        cell.Text(mark.real, 48f, 32f, width - 60f, 22f, ShellColors.Muted, 14f);
        Verdict(cell, width - 26f, 12f, mark.verdict);
    }

    public static void Legend(Pane pane, float x, float y)
    {
        foreach ((int verdict, string key) in new[] { (AudienceMark.True, "audience_true"), (AudienceMark.False, "audience_false"), (AudienceMark.Hidden, "audience_hidden") })
        {
            Verdict(pane, x, y + 4f, verdict);
            string text = LM.Get(key);
            pane.Text(text, x + 20f, y, Pane.TextWidth(text, 14f) + 4f, 22f, Tones[verdict], 14f);
            x += Pane.TextWidth(text, 14f) + 40f;
        }
    }

    // ───────── 问与处置 ─────────
    public static string BusyTip => Audience.Ask == null ? null : string.Format(LM.Get("audience_busy"), Audience.Ask.Guest.Who.Name);

    // 几个现成的问句，一排等宽
    public static void Questions(Pane page, float x, float y, float width, IReadOnlyList<(string icon, string text, Action ask)> questions)
    {
        if (questions.Count == 0) return;
        const float gap = 6f;
        float wide = (width - gap * (questions.Count - 1)) / questions.Count;
        bool free = Audience.Ask == null;
        for (int i = 0; i < questions.Count; i++)
        {
            (string icon, string text, Action ask) = questions[i];
            Pane cell = page.Cell(x + i * (wide + gap), y, wide, 38f);
            float room = Mathf.Min(wide - 44f, Pane.TextWidth(text) + 2f), left = (wide - room - 33f) / 2f;
            cell.Icon(icon, left, 5f, 28f, !free);
            cell.Text(text, left + 33f, 0f, room, 38f, free ? ShellColors.Text : ShellColors.Locked);
            cell.Hit(0f, 0f, wide, 38f, free ? () => ask() : null, text, free ? LM.Get("audience_cost") : BusyTip);
        }
    }

    // 自己写一句：回车或点「问」。写了一半的话重画后还在
    public static void AskBox(Pane page, float x, float y, float width, string hint, Func<string> draft, Action<string> keep, Action<string> ask)
    {
        const float button = 72f;
        void Send()
        {
            string words = (draft() ?? "").Trim();
            if (words.Length == 0 || Audience.Ask != null) return;
            keep("");
            ask(words);
        }
        InputField field = page.Input(x, y, width - button - 8f, 38f, draft(), hint, typed =>
        {
            keep(typed);
            if (Input.GetKey(KeyCode.Return) || Input.GetKey(KeyCode.KeypadEnter)) Send();
        }, AudienceBook.Rules.ask_chars * (ScribeSettings.Current.Language == "en" ? 3 : ScribeSettings.Current.Language == "ko" ? 2 : 1));
        field.onValueChanged.AddListener(typed => keep(typed));
        page.Button(LM.Get("audience_ask"), x + width - button, y, button, 38f, Send, false, Audience.Ask == null, LM.Get("audience_ask"), BusyTip ?? LM.Get("audience_cost"), 18f);
    }

    public static void Deeds(Pane page, float x, float y, float width, List<AudienceDeed> deeds, params AudienceGuest[] guests)
    {
        if (deeds.Count == 0) return;
        const float gap = 6f, height = 50f;
        float wide = (width - gap * (deeds.Count - 1)) / deeds.Count;
        for (int i = 0; i < deeds.Count; i++)
        {
            AudienceDeed deed = deeds[i];
            // 还在说话时不处置，免得话没听完就定了
            bool can = deed.Why == null && Audience.Ask == null;
            Pane cell = page.Cell(x + i * (wide + gap), y, wide, height);
            cell.Icon(deed.Icon, 10f, 11f, 28f, !can);
            cell.Text(deed.Name, 46f, 4f, wide - 50f, 22f, can ? ShellColors.Text : ShellColors.Locked);
            cell.Text(deed.Why == null ? deed.Effect : LM.Get(deed.Why), 46f, 25f, wide - 50f, 20f,
                !can ? ShellColors.Locked : deed.Tone > 0 ? ShellColors.Green : deed.Tone < 0 ? ShellColors.Red : ShellColors.Cyan, 14f);
            cell.Hit(0f, 0f, wide, height, can ? () => AudienceActs.Do(deed, guests) : null, deed.Name, deed.Why == null ? deed.Effect : LM.Get(deed.Why));
        }
    }

    // ───────── 用哪一家 ─────────
    // 殿左一竖排小徽：随设置、填好了的各家。点哪个，往后的答话就用哪个
    public static void Providers(Pane stage)
    {
        const float size = 36f, step = 40f;
        ScribeSettings settings = ScribeSettings.Current;
        string Name(ScribeProvider provider) => provider.name.Length > 0 ? provider.name : LM.Get("scribe_provider_" + provider.id);
        List<ScribeProvider> ready = ScribeArchive.Rules.providers.Where(settings.ReadyOf).ToList();
        ScribeProvider own = ready.Find(provider => provider.id == settings.audience_provider), follow = settings.Chosen;
        Pane first = stage.Cell(8f, 8f, size, size, own == null);
        first.Icon("governance", 4f, 4f);
        first.Hit(0f, 0f, size, size, () => Audience.Choose(""), LM.Get("audience_model_follow"),
            follow == null ? LM.Get("scribe_unset") : string.Format(LM.Get("audience_model_follow_tip"), Name(follow)));
        for (int i = 0; i < ready.Count; i++)
        {
            ScribeProvider provider = ready[i];
            Pane cell = stage.Cell(8f, 8f + (i + 1) * step, size, size, provider == own);
            cell.Picture(AiRulerBadge.Picture(provider.id, "on"), 4f, 4f, 28f, 28f);
            cell.Hit(0f, 0f, size, size, () => Audience.Choose(provider.id), string.Format(LM.Get("audience_model_only"), Name(provider)),
                settings.AccountOf(provider).model + (provider.local ? "\n" + LM.Get("scribe_provider_local") : ""));
        }
    }

    // ───────── 四样牌子 ─────────
    private static Pane Board(Pane stage, string title, bool on = false)
    {
        const float wide = 420f, tall = 270f;
        Pane card = stage.Card((stage.W - wide) / 2f, Mathf.Max(8f, (stage.H - tall) / 2f), wide, Mathf.Min(tall, stage.H - 16f), title, (string)null, null, on);
        return card;
    }

    private static void Lines(Pane card, string big, Color32 color, string small)
    {
        float y = card.H - 110f;
        card.Text(big, 0f, y, card.W, 28f, color, 19f, TextAnchor.MiddleCenter);
        card.Text(small, 0f, y + 30f, card.W, 22f, ShellColors.Muted, 15f, TextAnchor.MiddleCenter);
    }

    private static float PictureTop(Pane card) => Mathf.Max(0f, (card.H - 110f - 64f) / 2f);

    // 没填接口
    public static void Unset(Pane stage)
    {
        Pane card = Board(stage, LM.Get("audience_unset"));
        card.Icon("keys", card.W / 2f - 32f, PictureTop(card), 64f);
        Lines(card, LM.Get("ai_ruler_unset"), ShellColors.Text, LM.Get("audience_unset_tip"));
        card.Button(LM.Get("ai_ruler_go_set"), card.W - 100f, card.H - 36f, 100f, 34f, ModSettingsWindow.OpenScribe);
    }

    // 正在思量；返回要跳秒的那行字
    public static PixelLabel Thinking(Pane stage)
    {
        AudienceAsk ask = Audience.Ask;
        Pane card = Board(stage, LM.Get("audience_thinking"), true);
        card.Avatar(ask.Guest.Who, card.W / 2f - 36f, PictureTop(card) - 6f, 72f, null, null, ask.Guest.From ?? ask.Guest.Host);
        Lines(card, string.Format(LM.Get("audience_thinking_who"), ask.Guest.Who.Name), ShellColors.Cyan, LM.Get("audience_thinking_tip"));
        IconMotion.Attach(card.Icon("brush", 0f, card.H - 34f), IconMotion.Kind.Write);
        PixelLabel clock = card.Text(Seconds(), 34f, card.H - 34f, 120f, 28f, ShellColors.Cyan);
        card.Button(LM.Get("audience_drop"), card.W - 72f, card.H - 36f, 72f, 34f, Audience.Drop, true);
        return clock;
    }

    public static string Seconds() => string.Format(LM.Get("ai_ruler_seconds"), (int)(Audience.Ask?.Seconds ?? 0d));

    // 没有回话：额度、接口没弄好的去设置，别的再问
    public static void NoReply(Pane stage)
    {
        AudienceTrouble trouble = Audience.Trouble;
        bool setup = trouble.Why is "budget" or "unset" or "unsafe";
        string why = LM.Get(trouble.Why == "budget" ? "audience_failed_budget" : trouble.Why is "garbled" or "unset" ? "ai_ruler_failed_" + trouble.Why : "scribe_failed_" + trouble.Why);
        if (trouble.Status > 0) why += " " + trouble.Status;
        Pane card = Board(stage, LM.Get("audience_no_reply"));
        card.Icon("broken_chain", card.W / 2f - 32f, PictureTop(card), 64f);
        Lines(card, why, ShellColors.Red, LM.Get("audience_no_reply_tip"));
        card.Button(LM.Get("audience_drop"), 0f, card.H - 36f, 72f, 34f, Audience.Drop, true);
        if (setup) card.Button(LM.Get("ai_ruler_go_set"), card.W - 100f, card.H - 36f, 100f, 34f, ModSettingsWindow.OpenScribe);
        // 没弄好的也能再问：换一家就成
        card.Button(LM.Get("audience_again"), card.W - (setup ? 190f : 84f), card.H - 36f, 84f, 34f, Audience.Again, setup);
    }

    // 不肯说：换个问法，或严词追问(掉圣眷)；追问过了还不说的就只能换问法
    public static void Silent(Pane stage, AudienceGuest guest, AudienceTurn turn, Action soft)
    {
        Pane card = Board(stage, LM.Get("audience_silent"));
        card.Icon("lock", card.W / 2f - 32f, PictureTop(card), 64f);
        float y = card.H - 110f, tall = ShellText.HeightOf(turn.say, card.W, 17f);
        card.Paragraph(0f, Mathf.Max(0f, y - Mathf.Max(0f, tall - 28f)), card.W, string.Format(LM.Get("audience_quote"), turn.say), ShellColors.Gold, 17f);
        card.Text(LM.Get("audience_silent_tip"), 0f, y + 34f, card.W, 22f, ShellColors.Muted, 15f, TextAnchor.MiddleCenter);
        float right = card.W;
        if (!turn.pressed)
        {
            card.Button(LM.Get("audience_press"), right - 100f, card.H - 36f, 100f, 34f, () => Audience.Speak(guest, turn.ask, pressed: true), false, Audience.Ask == null,
                LM.Get("audience_press"), guest.Faction == null ? null : string.Format(LM.Get("audience_fx_favor"), AudienceBook.Rules.press_favor));
            right -= 106f;
        }
        card.Button(LM.Get("audience_rephrase"), right - 100f, card.H - 36f, 100f, 34f, () => soft(), true);
    }

    public static AudienceTurn Last(AudienceGuest guest) => AudienceBook.Of(guest.Who.Identity.id)?.turns.LastOrDefault();
}
