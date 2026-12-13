using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Windows;

// 市场物资·市集(参考稿 f07)：一样物资一个摊，棚子颜色分粮料、日用、制造、奢侈，货堆多少看供需，大缺的空摊挂红牌；
// 右边是点着的那一摊：价钱、产地、谁在用
public partial class MarketWindow
{
    private const int StallColumns = 5, StallRows = 3;
    private bool _listed;

    private void Show(bool listed)
    {
        _listed = listed;
        _turn = 0;
        Refresh();
    }

    private static (Color32 dark, Color32 light) Awning(string tier) => tier switch
    {
        "basic" => (ShellColors.Hex(0x8A7434), ShellColors.Hex(0xD8C896)), "raw" => (ShellColors.Hex(0x5F6B74), ShellColors.Hex(0xC4CAC8)),
        "manufactured" => (ShellColors.Hex(0x8D3526), ShellColors.Hex(0xD8BFA0)), "luxury" => (ShellColors.Hex(0x6D4A7C), ShellColors.Hex(0xD2C2D8)),
        _ => (ShellColors.Hex(0x3F6F66), ShellColors.Hex(0xCFD8C4))
    };

    // 摊上摆几件：产出抵得上需求几成
    private int Pile(string good)
    {
        float made = Of(_market.supply, good) + Of(_market.imports, good), wanted = Of(_market.demand, good);
        float share = wanted <= 0f ? 2f : made / wanted;
        return share < 0.35f ? 0 : share < 0.6f ? 1 : share < 0.95f ? 2 : share < 1.3f ? 4 : share < 2f ? 6 : 8;
    }

    private void DrawBazaar(Pane page, float top, List<CommodityConfig> goods)
    {
        const int size = StallColumns * StallRows;
        float tall = page.H - top, side = page.W - SceneParts.SideLeft;
        _turn = Mathf.Clamp(_turn, 0, Pages(goods.Count, size) - 1);
        List<CommodityConfig> here = goods.Skip(_turn * size).Take(size).ToList();
        CommodityConfig chosen = here.FirstOrDefault(good => good.id == _goodId) ?? here.OrderByDescending(good => Of(_market.shortage, good.id)).FirstOrDefault();

        var canvas = new SceneCanvas(SceneParts.StageWidth, tall, SceneCanvas.Rgb(64, 58, 46));
        int bottom = canvas.H - 1;
        canvas.Bricks(0, 0, canvas.W, bottom, SceneCanvas.Rgb(70, 64, 50), 22, 10);
        Color32 post = SceneCanvas.Rgb(104, 70, 42), table = SceneCanvas.Rgb(112, 74, 42);
        for (int row = 0; row < StallRows; row++)
        {
            int y = 14 + row * 110;
            canvas.Bricks(0, y + 89, canvas.W, y + 107, SceneCanvas.Rgb(92, 86, 70), 14, 5);
            for (int column = 0; column < StallColumns; column++)
            {
                int index = row * StallColumns + column, x = 6 + column * 65;
                if (index >= here.Count) continue;
                (Color32 dark, Color32 light) = Awning(here[index].tier);
                if (here[index] == chosen) canvas.Glow(x + 29f, y + 44f, 60f, SceneCanvas.Picked, 110);
                canvas.Box(x + 4, y + 18, x + 54, y + 66, SceneCanvas.Rgb(34, 27, 20));
                canvas.Box(x + 2, y + 14, x + 4, y + 88, post);
                canvas.Box(x + 54, y + 14, x + 56, y + 88, post);
                canvas.Box(x, y + 64, x + 58, y + 86, table);
                canvas.Box(x, y + 64, x + 58, y + 66, SceneCanvas.Rgb(160, 112, 66));
                for (int plank = x + 9; plank < x + 58; plank += 10) canvas.Down(plank, y + 67, y + 85, SceneCanvas.Rgb(84, 54, 30));
                canvas.Box(x, y + 85, x + 58, y + 87, SceneCanvas.Rgb(50, 32, 18));
                // 条纹棚，下沿一排花边
                for (int stripe = 0; stripe < 9; stripe++)
                {
                    Color32 cloth = stripe % 2 == 0 ? dark : light;
                    int at = x - 2 + stripe * 7;
                    for (int line = 0; line < 16; line++) canvas.Across(at + 2 - line / 8, at + 8 - line / 8, y + line, SceneCanvas.Shade(cloth, 1.05f - line * 0.012f));
                    canvas.Box(at, y + 16, at + 6, y + 19, SceneCanvas.Shade(cloth, 0.8f));
                    canvas.Dot(at + 3, y + 20, SceneCanvas.Shade(cloth, 0.8f));
                }
                canvas.Across(x, x + 60, y, SceneCanvas.Shade(dark, 1.4f));
                if (here[index] == chosen) canvas.Frame(x - 4, y - 3, x + 63, y + 90, SceneCanvas.Picked);
            }
            for (int walker = 0; walker < 5; walker++) canvas.Walker((row * 41 + walker * 67 + 23) % 320 + 4, y + 103 + walker % 2 * 3, row * 5 + walker);
        }

        Pane stage = canvas.Place(page, 0f, top, SceneParts.StageWidth, tall);
        stage.Pager(SceneParts.StageWidth - 6f, 1f, _turn, Pages(goods.Count, size), Turn);
        for (int i = 0; i < here.Count; i++) DrawStall(stage, here[i], 12f + i % StallColumns * 130f, 28f + i / StallColumns * 220f, here[i] == chosen);
        if (chosen == null)
        {
            stage.Plate(SceneParts.StageWidth / 2f, 300f, 400f, LM.Get(_tab == 1 ? "market_no_short" : _tab == 2 ? "market_no_surplus" : "label_none"), size: 18f);
            page.Card(SceneParts.SideLeft, top, side, tall).Empty("salt_pile", LM.Get("label_none"));
            return;
        }
        DrawWares(page, top, tall, side, chosen);
    }

    private static readonly (float x, int layer)[] Places = { (6f, 0), (22f, 0), (38f, 0), (14f, 1), (30f, 1), (6f, 1), (38f, 1), (22f, 2) };

    private void DrawStall(Pane stage, CommodityConfig good, float x, float y, bool on)
    {
        Sprite icon = GoodIcon(good.id);
        int pile = Pile(good.id);
        for (int i = 0; i < pile; i++) stage.Picture(icon, x + Places[i].x * 2f - 1f, y + 100f - Places[i].layer * 17f, 28f, 28f);
        float spare = Surplus(good.id), lack = Of(_market.shortage, good.id);
        if (pile == 0)
        {
            Pane sign = stage.Sub(x + 18f, y + 62f, 80f, 28f, "Sign");
            sign.Fill(0f, 0f, 80f, 28f, ShellColors.Hex(0xD8A060));
            sign.Fill(3f, 3f, 74f, 22f, ShellColors.Hex(0x7A1F14));
            sign.Text($"{LM.Get("scene_lack")} {Percent(lack)}", 3f, 0f, 74f, 28f, ShellColors.Hex(0xFFE9B8), 15f, TextAnchor.MiddleCenter);
        }
        string name = DiplomacyLedger.GoodName(good), gap = (spare >= 0f ? "+" : "-") + Amount(Mathf.Abs(spare));
        float right = Pane.TextWidth(gap, 14f) + 2f, left = Mathf.Min(112f - right, Pane.TextWidth(name) + 2f), start = x + (116f - left - right - 5f) / 2f;
        stage.Text(name, start, y + 134f, left, 34f, on ? ShellColors.Gold : ShellColors.Text);
        stage.Text(gap, start + left + 5f, y + 134f, right, 34f, spare >= 0f ? ShellColors.Hex(0xB6E8A2) : ShellColors.Hex(0xFFB19C), 14f);
        stage.Hit(x - 4f, y - 2f, 124f, 178f, () =>
        {
            _goodId = good.id;
            Refresh();
        }, name, string.Join("\n", $"{LM.Get("diplomacy_goods_made")} {Amount(Of(_market.supply, good.id))}", $"{LM.Get("diplomacy_goods_wanted")} {Amount(Of(_market.demand, good.id))}",
            $"{LM.Get("diplomacy_goods_price")} {PriceOf(good):0.0}", $"{LM.Get("diplomacy_goods_short")} {Percent(lack)}",
            $"{LM.Get("diplomacy_goods_import")} {Amount(Of(_market.imports, good.id))}", $"{LM.Get("diplomacy_goods_export")} {Amount(Of(_market.exports, good.id))}"));
    }

    private void DrawWares(Pane page, float top, float tall, float wide, CommodityConfig good)
    {
        float price = PriceOf(good), lack = Of(_market.shortage, good.id), spare = Surplus(good.id), most = Mathf.Max(price, good.price) * 1.1f;
        const float upper = 340f, origins = 178f;
        string id = good.id;
        string state = spare >= 0f ? $"{LM.Get("market_surplus_title")} {Amount(spare)}" : $"{LM.Get("diplomacy_goods_short")} {Percent(lack)}";
        (Pane hero, float at) = page.Hero(SceneParts.SideLeft, top, wide, upper, new SceneParts.HeroHead
        {
            Ground = ShellColors.Shade(Awning(good.tier).dark, 0.62f), Icon = GoodIcon(good.id), Name = DiplomacyLedger.GoodName(good), Role = state,
            RoleColor = spare >= 0f ? ShellColors.Green : ShortColor(lack), Line = LM.Get("market_tier_" + good.tier),
            Note = good.price <= 0f ? null : (price >= good.price ? "▲ " : "▼ ") + Mathf.RoundToInt(Mathf.Abs(price / good.price - 1f) * 100f) + "%"
        });
        hero.Meter(13f, at, wide - 26f, "cash_coins", LM.Get("diplomacy_goods_price"), price / most, PriceColor(good, price), price.ToString("0.0"));
        hero.Meter(13f, at + 30f, wide - 26f, "ingots", LM.Get("market_ui_base"), good.price / most, ShellColors.RingOn, good.price.ToString("0.0"));
        hero.Buttons(13f, upper - 43f, wide - 26f, 32f, (LM.Get("market_ui_map"), () => MarketMap.ShowGood(id), true, true, LM.Get("market_good_show_map")),
            (LM.Get("company_charter_open"), () => ShowGood(id), false, true, null));
        DrawOrigins(page.Card(SceneParts.SideLeft, top + upper + 8f, wide, origins, LM.Get("market_good_makers"), "title"), good);
        float below = top + upper + origins + 16f;
        Pane use = page.Card(SceneParts.SideLeft, below, wide, top + tall - below, LM.Get("market_good_demand"), "people", Amount(Of(_market.demand, good.id)));
        List<(string name, Sprite icon, float amount, Color32 color)> uses = Uses(good).OrderByDescending(item => item.amount).ToList();
        if (uses.Count == 0)
        {
            use.Text(LM.Get("market_good_no_demand"), 0f, 0f, use.W, use.H, ShellColors.Muted, 15f, TextAnchor.MiddleCenter);
            return;
        }
        float step = Mathf.Min(34f, use.H / uses.Count), total = uses.Sum(item => item.amount);
        for (int i = 0; i < uses.Count; i++)
            use.Meter(0f, i * step + (step - 28f) / 2f, use.W, uses[i].icon, uses[i].name, uses[i].amount / total, uses[i].color, Percent(uses[i].amount / total), 60f, 44f, Amount(uses[i].amount));
    }
}
