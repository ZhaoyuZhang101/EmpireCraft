using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Windows;

// 公司格局·商街(参考稿 f08)：一个行业一座楼，楼高看岁产，楼层颜色是各家份额(头一家挨着铺面)，招牌写头一家；
// 古代是矮些的木楼瓦檐、行会年代的铺子，近代才是高楼。右边是点着的行业与头几家
public partial class CompanyWindow
{
    private const int Buildings = 7, ShopHeight = 34;
    private bool _listed;

    private void Street(bool listed)
    {
        _listed = listed;
        Tab(0);
    }

    private void DrawStreet(Pane page, float top, float height, Trade chosen)
    {
        int pages = Pages(_trades.Count, Buildings);
        _turn = Clamp(_turn, _trades.Count, Buildings);
        List<Trade> here = _trades.Skip(_turn * Buildings).Take(Buildings).ToList();
        if (!here.Contains(chosen)) chosen = here[0];
        bool old = ShopEra;
        SceneRoof roof = SceneCanvas.RoofOf(_realm.Core);
        var canvas = new SceneCanvas(SceneParts.StageWidth, height, SceneCanvas.Rgb(40, 46, 54));
        int bottom = canvas.H - 1, ground = bottom - 38;
        canvas.Fade(0, 0, canvas.W, ground, SceneCanvas.Rgb(38, 44, 58), SceneCanvas.Rgb(80, 77, 82));
        // 远处的楼影
        for (int x = 0, i = 0; x < canvas.W; x += 22, i++)
        {
            int far = old ? 26 + i * 17 % 30 : 60 + i * 53 % 130;
            canvas.Box(x, ground - far, x + 19, ground, SceneCanvas.Rgb(52, 58, 66));
            if (!old)
                for (int a = x + 3; a < x + 18; a += 5)
                    for (int b = ground - far + 4; b < ground - 4; b += 8)
                        if ((a * 7 + b * 13) % 10 < 3) canvas.Dot(a, b, SceneCanvas.Rgb(120, 108, 70));
        }
        canvas.Bricks(0, ground, canvas.W, ground + 8, SceneCanvas.Rgb(118, 112, 96), 16, 4);
        canvas.Bricks(0, ground + 9, canvas.W, bottom, SceneCanvas.Rgb(66, 62, 54), 24, 10);

        const int width = 41, step = 46;
        float most = Mathf.Max(1f, _trades.Max(trade => trade.value));
        var tops = new int[here.Count];
        for (int i = 0; i < here.Count; i++)
        {
            Trade trade = here[i];
            int x = 5 + i * step, tall = ShopHeight + 14 + Mathf.RoundToInt(Mathf.Sqrt(trade.value / most) * (old ? 130f : 172f)), y = ground - tall;
            tops[i] = y;
            if (trade == chosen) canvas.Glow(x + 20f, y + tall / 2f, 110f, SceneCanvas.Picked, 60);
            List<(float share, Color32 color)> floors = Slices(trade.firms.Select(firm => firm.scale / (float)trade.total), 3).Select(part => (part.Item1, part.Item2)).Reverse().ToList();
            int at = y, room = tall - ShopHeight;
            for (int part = 0; part < floors.Count; part++)
            {
                int end = part == floors.Count - 1 ? ground - ShopHeight : Mathf.Min(ground - ShopHeight, at + Mathf.Max(5, Mathf.RoundToInt(room * floors[part].share)));
                Floor(canvas, x, at, x + width, end, floors[part].color, old, roof, i);
                at = end;
            }
            canvas.Roof(roof, x, x + width, y - 9, i % 2 == 0 ? SceneCanvas.RoofColor(roof) : SceneCanvas.Rgb(84, 62, 46), 8, 4);
            // 铺面
            int shop = ground - ShopHeight;
            canvas.Box(x, shop, x + width, ground, SceneCanvas.Rgb(84, 54, 32));
            canvas.Box(x + 4, ground - 18, x + width - 4, ground, SceneCanvas.Rgb(250, 206, 120));
            canvas.Box(x + 4, ground - 18, x + width - 4, ground - 16, SceneCanvas.Rgb(150, 96, 40));
            canvas.Box(x + 18, ground - 14, x + 24, ground, SceneCanvas.Rgb(60, 36, 20));
            foreach (int bar in new[] { x + 11, x + 31 }) canvas.Down(bar, ground - 16, ground, SceneCanvas.Rgb(150, 96, 40));
            if (trade == chosen) canvas.Frame(x - 2, y - 12, x + width + 2, ground + 1, SceneCanvas.Picked);
        }
        for (int i = 0; i < 9; i++) canvas.Walker((i * 83 + 17) % 320 + 4, ground + 24 + i % 3 * 5, i + _turn);

        Pane stage = canvas.Place(page, 0f, top, SceneParts.StageWidth, height);
        stage.Pager(SceneParts.StageWidth - 8f, 8f, _turn, pages, Turn);
        for (int i = 0; i < here.Count; i++)
        {
            Trade trade = here[i];
            float x = (5 + i * step) * 2f, y = tops[i] * 2f, shop = (ground - ShopHeight) * 2f;
            const float wide = width * 2f + 2f;
            string name = CompanyNaming.SectorName(trade.sector);
            stage.Picture(TradeIcon(trade.sector), x + wide / 2f - 16f, y - 80f, 32f, 32f);
            stage.Plate(x + wide / 2f, y - 46f, wide + 6f, name, on: trade == chosen);
            stage.Plate(x + wide / 2f, shop - 28f, wide, Pct(trade.firms[0].scale / (float)trade.total), size: 17f);
            Pane sign = stage.Sub(x, shop + 3f, wide, 28f, "Sign");
            sign.Fill(0f, 0f, wide, 28f, ShellColors.RingOn);
            sign.Fill(2f, 2f, wide - 4f, 24f, ShellColors.Hex(0x1D1A14));
            sign.Text(trade.firms[0].short_name, 3f, 0f, wide - 6f, 28f, ShellColors.Hex(0xF3D588), 14f, TextAnchor.MiddleCenter);
            (string text, Color32 color) tag = Concentration(trade);
            stage.Plate(x + wide / 2f, ground * 2f + 22f, wide + 8f, tag.text, size: 14f);
            stage.Hit(x - 4f, y - 80f, wide + 8f, ground * 2f + 46f - y + 80f, () =>
            {
                _sector = trade.sector;
                Refresh();
            }, name + " · " + tag.text, string.Join("\n", trade.firms.Take(6).Select(firm => $"{FirmName(firm)}  {Pct(firm.scale / (float)trade.total)}")));
        }
        DrawStreetSide(page, top, height, chosen);
    }

    // 一段楼层：本色墙面、成排的窗；古代隔几层压一道檐
    private static void Floor(SceneCanvas canvas, int x0, int y0, int x1, int y1, Color32 color, bool old, SceneRoof roof, int seed)
    {
        if (y1 <= y0) return;
        Color32 wall = SceneCanvas.Shade(color, old ? 0.66f : 0.78f), lamp = SceneCanvas.Rgb(250, 214, 130);
        canvas.Box(x0, y0, x1, y1, wall);
        canvas.Box(x0, y0, x0 + 1, y1, SceneCanvas.Shade(color, 1.15f));
        canvas.Box(x1 - 2, y0, x1, y1, SceneCanvas.Shade(color, 0.5f));
        int gap = old ? 16 : 12;
        for (int y = y0 + 4; y + 6 < y1; y += gap)
        {
            for (int x = x0 + 4; x < x1 - 6; x += 9)
            {
                bool lit = (x * 5 + y * 11 + seed * 17) % 10 < 6;
                canvas.Box(x, y, x + 5, y + 6, lit ? lamp : SceneCanvas.Shade(color, 0.35f));
                canvas.Down(x + 2, y, y + 6, SceneCanvas.Shade(color, 0.6f));
                if (old) canvas.Across(x, x + 5, y + 3, SceneCanvas.Shade(color, 0.6f));
            }
            if (old && y + gap < y1 && roof == SceneRoof.Eave)
            {
                canvas.Box(x0 - 2, y + 9, x1 + 2, y + 10, SceneCanvas.EaveGreen);
                canvas.Across(x0 - 3, x1 + 3, y + 11, SceneCanvas.Ink);
            }
        }
        canvas.Box(x0, y1 - 1, x1, y1, SceneCanvas.Shade(color, 0.42f));
    }

    private void DrawStreetSide(Pane page, float top, float height, Trade trade)
    {
        float wide = page.W - SceneParts.SideLeft;
        const float upper = 400f;
        List<FactorySite> sites = trade.firms.SelectMany(CompanySystem.Sites).ToList();
        int jobs = sites.Sum(site => site.units.Sum(FactorySystem.JobsOf));
        CompanyData lead = trade.firms[0];
        (string text, Color32 color) tag = Concentration(trade), mood = Mood(trade);
        (Pane hero, float at) = page.Hero(SceneParts.SideLeft, top, wide, upper, new SceneParts.HeroHead
        {
            Ground = ShellColors.Shade(Palette[0], 0.5f), Icon = TradeIcon(trade.sector), Name = CompanyNaming.SectorName(trade.sector), Note = tag.text, Role = FirmName(lead),
            Line = $"{Unit("company_unit_sites", sites.Count)} · {LM.Get("company_col_jobs")} {jobs:N0}"
        });
        float most = Mathf.Max(1f, _trades.Max(other => other.value)), inner = wide - 26f;
        hero.Meter(13f, at, inner, "factory", LM.Get("company_col_output"), trade.value / most, ShellColors.RingOn, Money(trade.value), 60f, 56f);
        hero.Line(13f, at += 30f, inner, "market", LM.Get("terminal_modern_phase"), mood.text ?? LM.Get("company_mood_flat"), mood.text == null ? ShellColors.Muted : mood.color);
        float orders = trade.firms.Sum(company => company.war_orders);
        (string brief, string full) foreign = ForeignNote(trade);
        if (foreign.brief != null) hero.Line(13f, at += 30f, inner, "whiteflag", LM.Get("company_tag_foreign"), foreign.brief, ShellColors.Orange, foreign.full);
        else if (orders > 0f) hero.Line(13f, at += 30f, inner, "rifle_shells", LM.Get("company_money_orders"), Money(orders), ShellColors.Red);
        else hero.Line(13f, at += 30f, inner, "seal", Word("company_kpi_state"), Pct(trade.firms.Where(firm => firm.state).Sum(firm => firm.scale) / (float)trade.total));
        int id = lead.id;
        hero.Buttons(13f, upper - 43f, inner, 32f, (LM.Get("company_nav_directory") + " " + trade.firms.Count, () => ShowTrade(trade.sector), true, true, null),
            (LM.Get(lead.state ? "enterprise_to_private" : "enterprise_to_state"), () => ToggleState(id), false, true, LM.Get("company_nationalize_tip")));

        Pane card = page.Card(SceneParts.SideLeft, top + upper + 8f, wide, height - upper - 8f, LM.Get("company_card_whose"), "money_bag");
        // 全国工业各种东家占几成：一条分段，底下点名
        var shares = Enumerable.Range(0, Kinds.Length).Select(kind => (kind, share: ShareOf(company => KindOf(company) == kind))).Where(item => item.share > 0f).ToList();
        card.Bar(0f, 0f, card.W, 10f, shares.Select(item => (item.share, KindColors[item.kind])).ToArray());
        float from = 0f;
        foreach ((int kind, float share) in shares)
        {
            int target = kind;
            card.Hit(from, -4f, share * card.W, 18f, () => ShowKind(target), KindName(kind), Pct(share));
            from += share * card.W;
        }
        const float first = 18f;
        float each = (card.H - first - 12f) / 3f;
        for (int i = 0; i < Mathf.Min(3, trade.firms.Count); i++)
            DrawFirmRow(card, first + i * (each + 6f), each, trade.firms[i], Palette[i], Pct(trade.firms[i].scale / (float)trade.total));
    }
}
