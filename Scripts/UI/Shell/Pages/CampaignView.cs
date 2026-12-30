using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Windows;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Shell;

// 战役与战史两页(参考稿 Tasks/ui-mockups/build_war_annals.py，用户 2026-12-30 定)：战争窗口看眼下这一场，天下藏书看打完的。
// 红、蓝一律是全战的攻方、守方；一役里换了边打的，条上照旧按全战的两边排
public sealed partial class CampaignView
{
    private const float Top = 38f, Gap = 8f, RowTall = 98f;
    private static readonly Color32 RedTone = new(141, 53, 38, 255), BlueTone = new(63, 90, 134, 255), OpenTone = new(178, 140, 62, 255), EvenTone = new(92, 97, 87, 255);
    private static readonly Color32 RedInk = Ink(WarDisplay.AttackText), BlueInk = Ink(WarDisplay.DefendText);

    // 重画；点「写本役」「看这一役」时换到哪一页(true = 战史)
    public Action Redraw;
    public Action<bool> Turn;

    private long _war = -1L;
    // 0 全部、1 攻城、2 野战、3 以少胜多
    private int _filter;
    private int _picked = -1;
    private bool _open;
    // 战史翻到哪一篇：0 = 始末
    private int _chapter;
    private readonly ScribeDesk _desk = new();

    private static Color32 Ink(string hex) => ColorUtility.TryParseHtmlString(hex, out Color color) ? (Color32)color : ShellColors.Text;
    private static string Say(string key, params object[] parts) => string.Format(LM.Get(key), parts);
    private static string N(int men) => men.ToString("#,0");

    private void Use(CampaignWar war)
    {
        if (_war == war.war) return;
        _war = war.war;
        _filter = _chapter = 0;
        _picked = -1;
        _open = false;
    }

    private void Set(Action change)
    {
        change();
        Redraw();
    }

    // ───────── 两边 ─────────
    private static int Peak(Campaign battle, bool red) => battle.forward == red ? battle.peak_attack : battle.peak_defend;
    private static int Lost(Campaign battle, bool red) => battle.forward == red ? battle.lost_attack : battle.lost_defend;

    // 全战哪一边赢了这一役：1 红、-1 蓝、0 没分出来
    private static int Winner(Campaign battle) => battle.end < 0d ? 0 : battle.forward ? CampaignRules.Result(battle) : -CampaignRules.Result(battle);

    private static Color32 Tone(Campaign battle) => battle.end < 0d ? OpenTone : Winner(battle) switch { > 0 => RedTone, < 0 => BlueTone, _ => EvenTone };
    private static Color32 Edge(Campaign battle) => battle.end < 0d ? ShellColors.Gold : Winner(battle) switch { > 0 => ShellColors.Hex(0xC8503A), < 0 => ShellColors.Hex(0x5F88C8), _ => ShellColors.Muted };
    private static Color32 OutcomeInk(Campaign battle) => battle.end < 0d || WarCampaigns.Upset(battle) ? ShellColors.Gold : battle.taken ? ShellColors.Red : ShellColors.Muted;

    private static Kingdom Realm(long id)
    {
        Kingdom kingdom = World.world.kingdoms.get(id);
        return kingdom?.data == null || kingdom.isRekt() ? null : kingdom;
    }

    // 国还在的画旗，亡了的画一面素旗
    private static void Flag(Pane pane, long realm, float x, float y, float width)
    {
        if (Realm(realm) is { } kingdom) pane.Flag(kingdom, x, y, width);
        else pane.Icon("flag", x + (width - 28f) / 2f, y);
    }

    private static string Legend(CampaignWar war) => war.attacker_name.ColorString(WarDisplay.AttackText) + "   " + war.defender_name.ColorString(WarDisplay.DefendText) + "   " +
                                                     LM.Get("campaign_end_open").ColorString("#E8BC55");

    // ───────── 战役 ─────────
    public void Draw(Pane page, CampaignWar war)
    {
        if (war == null || war.battles.Count == 0)
        {
            page.Card(0f, 0f, page.W, page.H, LM.Get("war_page_campaigns"), "tower").Empty("tower", LM.Get("campaign_none"));
            return;
        }
        Use(war);
        CampaignWatch.Attach(page, Redraw);
        Campaign picked = war.battles.Find(battle => battle.no == _picked);
        if (_open && picked != null)
        {
            DrawOne(page, war, picked);
            return;
        }
        _open = false;
        (string text, bool on, UnityAction action) Filter(int id, string key) => (LM.Get(key), _filter == id, () => Set(() => _filter = id));
        RealmShell.Head(page, new[] { Filter(0, "campaign_all"), Filter(1, "campaign_sieges"), Filter(2, "campaign_fields"), Filter(3, "campaign_end_upset") },
            ("tower", Say("campaign_count", war.battles.Count), ShellColors.Text, null),
            ("tablet", N(WarAnnals.Lost(war, true)) + " / " + N(WarAnnals.Lost(war, false)), ShellColors.Orange, LM.Get("campaign_losses")));
        List<Campaign> shown = war.battles.Where(battle => _filter switch { 1 => battle.siege || battle.taken, 2 => !battle.siege && !battle.taken, 3 => WarCampaigns.Upset(battle), _ => true })
            .OrderByDescending(battle => battle.no).ToList();
        picked = shown.Find(battle => battle.no == _picked) ?? shown.FirstOrDefault();
        float left = Mathf.Min(586f, page.W * 0.59f), line = Mathf.Min(205f, (page.H - Top) * 0.32f), y = page.H - line;
        DrawMap(page.Card(0f, Top, left, y - Gap - Top, LM.Get("war_card_field"), "title", Legend(war)), war, shown, picked);
        DrawLine(page.Card(0f, y, left, line, LM.Get("campaign_order"), "book", LM.Get("campaign_order_tip")), war, shown, picked);
        DrawRows(page.Card(left + Gap, Top, page.W - left - Gap, page.H - Top, LM.Get("campaign_each"), "swords", LM.Get("campaign_peak")), war, shown, picked);
    }

    // 点一下选中，再点一下翻开
    private void Pick(Campaign battle, Campaign picked) => Set(() =>
    {
        _open = battle == picked;
        _picked = battle.no;
    });

    private void DrawMap(Pane card, CampaignWar war, List<Campaign> shown, Campaign picked)
    {
        Kingdom red = Realm(war.attacker), blue = Realm(war.defender);
        Kingdom redHead = red == null ? null : FrontSystem.Realm(red) ?? red, blueHead = blue == null ? null : FrontSystem.Realm(blue) ?? blue;
        var marks = new List<WarMap.Mark>();
        foreach (IGrouping<long, Campaign> place in shown.GroupBy(battle => battle.city))
        {
            // 一座城的几役连成一块牌，太多的只摆最近几役
            List<Campaign> here = place.OrderBy(battle => battle.no).ToList(), late = here.Skip(Mathf.Max(0, here.Count - 5)).ToList();
            Sprite badge = CampaignBadge.Of(late.Select(battle => (battle.no, Edge(battle), battle == picked)).ToArray());
            marks.Add(new WarMap.Mark
            {
                Tile = new Vector2(here[0].x, here[0].y), Picture = badge, Size = Mathf.Max(CampaignBadge.Width(late.Count), 37f), Label = here[here.Count - 1].city_name,
                Text = string.Join("   ", late.Select(battle => battle.no + " " + WarAnnals.OutcomeLine(battle))),
                // 选中的在这里就看下一役
                Action = () => Set(() => _picked = here[(here.IndexOf(picked) + 1) % here.Count].no)
            });
        }
        WarMap.Draw(card, 0f, 0f, card.W, card.H, "campaigns:" + war.war, new WarMap.Look
        {
            Focus = new[] { red, blue }.Where(kingdom => kingdom != null).ToList(), Marks = marks, CityLines = true,
            Near = red == null && blue == null && shown.Count > 0 ? new Vector2(shown[0].x, shown[0].y) : (Vector2?)null, Span = 120,
            Tone = kingdom =>
            {
                Kingdom head = FrontSystem.Realm(kingdom) ?? kingdom;
                return head == redHead ? RedTone : head == blueHead ? BlueTone : (Color32?)null;
            },
            Tell = (kingdom, city) => kingdom.GetKingdomName() + (city?.data == null ? "" : "  " + city.GetCityName())
        });
    }

    // 时间带：开战起到最近一役，柱高是到场最多时的兵力
    private void DrawLine(Pane card, CampaignWar war, List<Campaign> shown, Campaign picked)
    {
        if (shown.Count == 0) return;
        const float foot = 24f;
        float high = card.H - foot - 4f;
        double month = WorldPace.MonthSeconds, from = war.start, to = Math.Max(war.battles.Max(battle => battle.last) + month, from + 12d * month);
        float X(double at) => (float)((at - from) / (to - from)) * card.W;
        int months = Mathf.Max(1, (int)((to - from) / month)), every = new[] { 3, 6, 12, 24, 60, 120, 240 }.First(step => months / step <= 6 || step == 240);
        for (int at = 0; at <= months; at += every)
        {
            float x = X(from + at * month);
            card.Fill(x, 0f, 2f, high, ShellColors.CardRing);
            if (x < card.W - 70f) card.Text(at == 0 ? LM.Get("campaign_from") : Say("campaign_month_n", at), x + 2f, high + 4f, 90f, 20f, ShellColors.Muted, 13f);
        }
        card.Fill(0f, high, card.W, 2f, ShellColors.Brass);
        float most = Mathf.Max(1f, shown.Max(battle => battle.peak_attack + battle.peak_defend));
        foreach (Campaign battle in shown.OrderBy(battle => battle == picked ? 1 : 0).ThenBy(battle => battle.no))
        {
            float x = X(battle.start), wide = Mathf.Max(20f, X(battle.last + month) - x - 3f), tall = Mathf.Max(20f, (battle.peak_attack + battle.peak_defend) / most * (high - 14f));
            x = Mathf.Min(x, card.W - wide);
            Pane bar = card.Sub(x, high - tall, wide, tall, "Bar");
            bar.Fill(0f, 0f, wide, tall, Tone(battle));
            bar.Fill(0f, 0f, wide, 2f, Edge(battle));
            if (battle == picked) bar.Outline(0f, 0f, wide, tall, ShellColors.Gold);
            bar.Text(battle.no.ToString(), 0f, 2f, wide, 18f, ShellColors.Cream, 14f, TextAnchor.MiddleCenter);
            bar.Hit(0f, 0f, wide, tall, () => Pick(battle, picked), WarAnnals.TitleOf(war, battle), Brief(battle));
        }
    }

    private static string Brief(Campaign battle) => WarAnnals.Month(battle.start) + " – " + WarAnnals.Month(battle.last) + "\n" + WarAnnals.OutcomeLine(battle) + "\n" +
        Say("campaign_brief", battle.attacker_name, N(battle.peak_attack), N(battle.lost_attack)) + "\n" + Say("campaign_brief", battle.defender_name, N(battle.peak_defend), N(battle.lost_defend));

    private void DrawRows(Pane card, CampaignWar war, List<Campaign> shown, Campaign picked)
    {
        if (shown.Count == 0)
        {
            card.Empty("swords", LM.Get("campaign_none_kind"));
            return;
        }
        float most = Mathf.Max(1f, shown.Max(battle => Mathf.Max(battle.peak_attack, battle.peak_defend)));
        Pane list = card.Scroll(0f, 0f, card.W, card.H, shown.Count * (RowTall + 6f) - 6f, "campaign_rows");
        for (int i = 0; i < shown.Count; i++)
        {
            Campaign battle = shown[i];
            Pane row = list.Cell(0f, i * (RowTall + 6f), list.W, RowTall, battle == picked);
            const float names = 108f, figure = 60f, end = 82f;
            float bars = list.W - names - figure - end - 16f;
            row.Picture(CampaignBadge.Of((battle.no, Edge(battle), battle == picked)), 10f, (RowTall - 26f) / 2f, 26f, 26f);
            row.Text(battle.city_name, 44f, 24f, names - 46f, 26f, ShellColors.Text, 18f);
            row.Text(Say("campaign_months", battle.months), 44f, 50f, names - 46f, 20f, ShellColors.Muted, 14f);
            for (int side = 0; side < 2; side++)
            {
                bool red = side == 0;
                float y = 28f + side * 24f;
                row.Bar(names, y + 5f, bars, 11f, (Peak(battle, red) / most, red ? RedTone : BlueTone));
                row.Text(N(Peak(battle, red)), names + bars + 2f, y, figure, 20f, ShellColors.Text, 14f, TextAnchor.MiddleRight);
            }
            float right = list.W - end - 4f;
            int winner = Winner(battle);
            if (winner == 0) row.Icon(battle.end < 0d ? "swords" : "whiteflag", right + end / 2f - 14f, 20f);
            else Flag(row, CampaignRules.Result(battle) > 0 ? battle.attacker : battle.defender, right + end / 2f - 18f, 22f, 36f);
            row.Text(WarAnnals.Outcome(battle), right, 52f, end, 20f, OutcomeInk(battle), 14f, TextAnchor.MiddleCenter);
            row.Hit(0f, 0f, list.W, RowTall, () => Pick(battle, picked), WarAnnals.TitleOf(war, battle), Brief(battle));
        }
    }

    // ───────── 战史 ─────────
    public void DrawAnnals(Pane page, CampaignWar war)
    {
        if (war == null || war.battles.Count == 0)
        {
            page.Card(0f, 0f, page.W, page.H, LM.Get("war_page_annals"), "brush").Empty("brush", LM.Get("campaign_none"));
            return;
        }
        Use(war);
        Campaign battle = war.battles.Find(item => item.no == _chapter);
        if (battle == null) _chapter = 0;
        ScribeSource source = WarAnnals.Of(war, battle);
        const float side = 204f;
        List<Campaign> all = war.battles.OrderBy(item => item.no).ToList();
        int written = (ScribeArchive.Get(WarAnnals.KeyOf(war, null)) != null ? 1 : 0) + all.Count(item => ScribeArchive.Get(WarAnnals.KeyOf(war, item)) != null);
        Pane index = page.Card(0f, 0f, side, page.H, LM.Get("campaign_index"), "list", written + " / " + (all.Count + 1));
        const float row = 58f, step = 62f;
        Pane list = index.Scroll(0f, 0f, index.W, index.H, (all.Count + 1) * step - 4f, "campaign_index");
        for (int i = 0; i <= all.Count; i++)
        {
            Campaign item = i == 0 ? null : all[i - 1];
            int no = item?.no ?? 0;
            Pane cell = list.Cell(0f, i * step, list.W, row, no == _chapter);
            if (item == null) cell.Icon("swords", 8f, 15f);
            else cell.Picture(CampaignBadge.Of((item.no, Edge(item), no == _chapter)), 9f, 16f, 26f, 26f);
            bool done = ScribeArchive.Get(WarAnnals.KeyOf(war, item)) != null;
            cell.Text(item == null ? LM.Get("campaign_all_of") : WarAnnals.TitleOf(war, item), 44f, 8f, list.W - 68f, 22f, no == _chapter ? ShellColors.Gold : ShellColors.Text, 15f);
            cell.Text(item != null ? WarAnnals.Outcome(item) : LM.Get(war.end < 0d ? "campaign_unfinished" : "campaign_finished"), 44f, 30f, list.W - 68f, 18f, ShellColors.Muted, 13f);
            cell.Fill(list.W - 18f, row / 2f - 4f, 8f, 8f, done ? ShellColors.Green : ShellColors.Blank);
            cell.Hit(0f, 0f, list.W, row, () => Set(() => _chapter = no), item == null ? WarAnnals.ChapterTitle(war, null) : WarAnnals.TitleOf(war, item), item == null ? null : Brief(item));
        }
        string title = WarAnnals.ChapterTitle(war, battle);
        Pane card = page.WholeCard(side + Gap, 0f, page.W - side - Gap, page.H, title, "brush", null, true);
        if (ScribeArchive.Get(source.Key) != null) ScribeDesk.Mark(card, card.W - Pane.CardPadX, 8f);
        _desk.Key = source.Key;
        _desk.Title = title;
        _desk.Spine = WarAnnals.BookTitle(war);
        _desk.Facts = source.Facts.Count;
        _desk.Source = () => WarAnnals.Of(war, battle);
        _desk.Subject = WarAnnals.KeyOf(war);
        _desk.Publish = () => WarAnnals.Publish(war);
        _desk.Fallback = LM.Get("campaign_unset");
        _desk.Again = (battle?.end ?? war.end) < 0d ? "campaign_continue" : null;
        _desk.Redraw = Redraw;
        _desk.Draw(card.Sub(Pane.CardPadX, 45f, card.W - 2f * Pane.CardPadX, card.H - 45f - Pane.CardPadY, "Desk"), 0f);
    }
}

// 盯着战役档案：又打了一个月、收了场就重画
public sealed class CampaignWatch : MonoBehaviour
{
    private Action _redraw;
    private int _seen;
    private float _next;

    public static void Attach(Pane pane, Action redraw)
    {
        var watch = pane.Object.AddComponent<CampaignWatch>();
        watch._redraw = redraw;
        watch._seen = WarCampaigns.Revision;
        watch._next = Time.unscaledTime + 2f;
    }

    // 至多两秒重画一次：战事多的时候每月几十城都在记
    private void Update()
    {
        if (_seen == WarCampaigns.Revision || Time.unscaledTime < _next) return;
        enabled = false;
        _redraw?.Invoke();
    }
}
