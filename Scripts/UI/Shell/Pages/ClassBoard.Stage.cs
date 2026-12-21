using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;
using UnityEngine;
using static EmpireCraft.Scripts.UI.Shell.LedgerParts;

namespace EmpireCraft.Scripts.UI.Shell.Pages;

// "一国之台"怎么画：一张半尺寸的底图画台子、火、石板，上面叠一张三分之一尺寸的画小人(画素大一号)，再往上摆字与可点的格子
public sealed partial class ClassBoard
{
    // 台下留给图标、名字、归附、联手线的高；最底下一行图例的高；最矮的台子高、最高的台子至多再高多少
    private const float Under = 84f, LegendTall = 28f, Lowest = 26f, Tallest = 300f;
    private static readonly Color32 Clear = new(0, 0, 0, 0), Ink = new(18, 19, 16, 255), Ground = new(90, 85, 64, 255), Tie = new(208, 96, 76, 255);

    private void DrawStage(Pane card, Model model)
    {
        float wide = card.W, tall = card.H, foot = tall - LegendTall - Under;
        var back = new SceneCanvas(wide, tall, ShellColors.Hex(0x1D211C));
        var crowd = new SceneCanvas(wide * 2f / 3f, tall * 2f / 3f, Clear);
        int count = model.Blocks.Count, ground = Half(foot);
        back.Fade(0, 0, back.W - 1, back.H - 1, ShellColors.Hex(0x1D211C), ShellColors.Hex(0x262A22));
        float step = wide / count, most = Mathf.Max(0.01f, model.Blocks.Max(block => block.Power)), body = Mathf.Min(step - 12f, 96f);
        // 点中的那一列底下亮一条
        for (int i = 0; i < count; i++)
            if (model.Blocks[i].Class == _pick) back.Box(Half(i * step) + 1, 1, Half((i + 1) * step) - 1, ground + Half(Under) - 1, new Color32(232, 188, 85, 30));
        back.Box(0, ground, back.W, ground + 1, Ground);
        back.Across(0, back.W, ground + 2, Ink);
        // 台子放多高：连人带火、石板、签子都不顶破天花板
        float rise = Tallest;
        foreach (Block block in model.Blocks) rise = Mathf.Min(rise, (foot - Lowest - Overhead(block) - 38f) / Mathf.Max(0.05f, block.Power / most));
        var tops = new float[count];
        var lids = new float[count];
        for (int i = 0; i < count; i++)
        {
            Block block = model.Blocks[i];
            float middle = (i + 0.5f) * step, top = tops[i] = foot - Mathf.Round(Lowest + block.Power / most * rise);
            int x0 = Half(middle - body / 2f), x1 = Half(middle + body / 2f) - 1;
            int men = Men(block.People);
            float flame = FlameTall(block);
            // 火在人群背后
            if (flame > 0f)
            {
                float[] at = block.Anger >= 60f ? new[] { -23f, 0f, 21f } : block.Anger >= 40f ? new[] { -15f, 15f } : new[] { 11f };
                foreach (float shift in at) Flame(back, Half(middle + shift), Half(top) - 1, Half(shift == 0f || at.Length == 1 ? flame : flame - 8f), i * 7 + (int)shift);
            }
            Pedestal(back, x0, Half(top), x1, ground - 1, ClassMap.Tone(block.Class), block.Ruling);
            lids[i] = top - Overhead(block);
            Slab(back, x0, x1, Half(lids[i]), Half(SlabTall(block)), block.Free);
            Crowd(crowd, block.Class, middle, top, men);
        }
        Links(back, model, step, Half(foot + Under - 8f));
        LegendArt(back, Half(tall - LegendTall));
        Pane stage = crowd.Place(back.Place(card, 0f, 0f, wide, tall), 0f, 0f, wide, tall, false);
        for (int i = 0; i < count; i++) Labels(stage, model.Blocks[i], i * step, step, foot, tops[i], lids[i], model.Seat);
        LegendText(stage, tall - LegendTall);
    }

    private static int Half(float value) => Mathf.RoundToInt(value / 2f);

    private static float SlabTall(Block block) => 8f + Mathf.Clamp01(block.Held) * 62f;

    // 火高；人站两排的火也高一截，不叫人挡住
    private static float FlameTall(Block block) => block.Anger < ClassMap.Restless ? 0f : 34f + block.Anger * 0.42f + (Men(block.People) > 3 ? 16f : 0f);

    // 台面往上到石板顶多高
    private static float Overhead(Block block) =>
        Mathf.Max(Men(block.People) > 3 ? 52f : 40f, FlameTall(block)) + 6f + SlabTall(block) + (block.Free ? 8f : 0f);

    // 台上站几个人：按人口几成
    private static int Men(float share) => share < 0.04f ? 1 : share < 0.09f ? 2 : share < 0.16f ? 3 : share < 0.28f ? 4 : share < 0.45f ? 5 : 6;

    private void Labels(Pane stage, Block block, float x, float step, float foot, float top, float lid, Kingdom seat)
    {
        float middle = x + step / 2f;
        string power = Percent(block.Power) + "%";
        stage.Text(power, middle - 29f, top + 8f, 60f, 18f, Ink, 15f, TextAnchor.MiddleCenter);
        stage.Text(power, middle - 30f, top + 7f, 60f, 18f, block.Ruling ? ShellColors.Gold : ShellColors.Cream, 15f, TextAnchor.MiddleCenter);
        string mark = block.Ruling ? L("class_kpi_ruler") : block.Free ? L("class_press_broken") : null;
        if (mark != null)
        {
            float wide = Pane.TextWidth(mark, 13f) + 14f;
            stage.Tag(Mathf.Clamp(middle - wide / 2f, 2f, stage.W - wide - 2f), Mathf.Max(2f, lid - 27f), mark, block.Ruling ? TagGold : TagRed);
        }
        stage.Picture(Face(block.Class), middle - 12f, foot + 6f, 24f, 24f);
        float fit = Mathf.Min(14f, 14f * (step - 4f) / Mathf.Max(1f, Pane.TextWidth(block.Name, 14f)));
        stage.Text(block.Name, x + 1f, foot + 30f, step - 2f, 18f, block.Ruling ? ShellColors.Gold : ShellColors.Text, Mathf.Max(10f, fit), TextAnchor.MiddleCenter);
        if (block.Sides.Count > 0)
        {
            string support = $"{block.Sides[0].support:0}%";
            float wide = 20f + Pane.TextWidth(support, 13f);
            stage.Picture(ShellArt.Emblem(block.Sides[0].faction, seat), middle - wide / 2f, foot + 49f, 18f, 18f);
            stage.Text(support, middle - wide / 2f + 20f, foot + 49f, wide - 18f, 18f, ShellColors.Muted, 13f);
        }
        SocialClass social = block.Class;
        stage.Hit(x, 0f, step, foot + Under, () => Change(() => _pick = _pick == social ? null : social), block.Name, Tip(block));
    }

    private static string Tip(Block block)
    {
        var lines = new List<string> { string.Format(L("class_tip_power"), Percent(block.Power), Percent(block.People)) };
        lines.Add(string.Format(L("class_tip_anger"), Mathf.RoundToInt(block.Anger)) +
                  (block.Anger >= ClassMap.Restless && block.Cause.Length > 0 ? L("punct_colon") + block.Cause : ""));
        if (block.Pressers.Count > 0) lines.Add(string.Format(L("class_tip_held"), ClassMovementSystem.Names(block.Pressers)));
        lines.Add(L(block.Leads ? "class_lead_yes" : block.Power < ClassRules.Config.lead_power ? "class_lead_weak" : "class_lead_no"));
        if (block.Sides.Count > 0)
            lines.Add(L("class_pick_side") + L("punct_colon") + string.Join(L("list_separator"), block.Sides.Take(3).Select(side => $"{side.faction.Name} {side.support:0}%")));
        return string.Join("\n", lines);
    }

    // ───────── 底图 ─────────
    private static void Pedestal(SceneCanvas art, int x0, int y0, int x1, int y1, Color32 tone, bool gold)
    {
        Color32 seam = ShellColors.Shade(tone, 0.45f);
        art.Box(x0, y0, x1, y1, ShellColors.Shade(tone, 0.62f));
        for (int y = y0 + 9, row = 0; y < y1; y += 7, row++)
        {
            art.Across(x0 + 1, x1 - 1, y, seam);
            for (int x = x0 + (row % 2 == 0 ? 11 : 5); x < x1 - 1; x += 12) art.Down(x, y + 1, Mathf.Min(y1 - 1, y + 6), seam);
        }
        art.Box(x0, y0, x1, y0 + 4, ShellColors.Shade(tone, 1.05f));
        art.Across(x0 + 1, x1 - 1, y0 + 1, gold ? ShellColors.Gold : ShellColors.Shade(tone, 1.45f));
        art.Frame(x0, y0, x1, y0 + 4, Ink);
        art.Frame(x0, y0, x1, y1, Ink);
    }

    // 一簇火：middle 正中，y 是火脚；下宽上尖，里黄外红
    private static void Flame(SceneCanvas art, int middle, int y, int tall, int seed)
    {
        tall = Mathf.Max(5, tall);
        for (int i = 0; i < tall; i++)
        {
            float t = 1f - i / (float)(tall - 1), half = 5.5f * Mathf.Pow(1f - t, 0.75f) * (t > 0.12f ? 1f : 0.85f), lean = Mathf.Sin(i * 1.1f + seed) * t * 1.3f;
            for (int x = -6; x <= 6; x++)
            {
                float far = Mathf.Abs(x + lean);
                if (far > half) continue;
                float r = far / Mathf.Max(0.6f, half);
                art.Dot(middle + x, y - tall + 1 + i, r < 0.35f && t < 0.55f ? new Color32(255, 226, 120, 255) : r < 0.7f ? new Color32(240, 140, 48, 255) : new Color32(190, 58, 34, 255));
            }
        }
    }

    // 头顶一块石板；挣得开的顶歪了、裂开
    private static void Slab(SceneCanvas art, int x0, int x1, int y, int tall, bool broken)
    {
        tall = Mathf.Max(4, tall);
        float middle = (x0 + x1) / 2f;
        for (int x = x0; x <= x1; x++)
        {
            int top = y - (broken ? Mathf.RoundToInt((x - middle) * 0.123f) : 0);
            bool edge = x == x0 || x == x1;
            art.Down(x, top, top + tall - 1, edge ? Ink : (x - x0) % 13 == 8 ? new Color32(84, 84, 77, 255) : new Color32(112, 112, 104, 255));
            art.Dot(x, top, Ink);
            art.Dot(x, top + tall - 1, Ink);
            if (edge) continue;
            art.Dot(x, top + 1, new Color32(158, 157, 144, 255));
            art.Dot(x, top + tall - 2, new Color32(72, 72, 66, 255));
        }
        if (!broken) return;
        int crack = Mathf.RoundToInt(middle);
        for (int i = 0; i < tall; i++)
        {
            art.Box(crack, y + i, crack + 1, y + i, Ink);
            crack += i % 3 == 0 ? -2 : 1;
        }
    }

    // 联手的一伙：台下一道红线串起来
    private static void Links(SceneCanvas art, Model model, float step, int y)
    {
        List<int> at = Enumerable.Range(0, model.Blocks.Count).Where(i => model.Blocks[i].Allied).Select(i => Half((i + 0.5f) * step)).ToList();
        if (at.Count < 2) return;
        art.Box(at[0], y - 1, at[at.Count - 1], y + 2, Ink);
        foreach (int x in at) art.Box(x - 3, y - 4, x + 2, y + 3, Ink);
        art.Box(at[0], y, at[at.Count - 1], y + 1, Tie);
        foreach (int x in at) art.Box(x - 2, y - 3, x + 1, y + 2, Tie);
    }

    // ───────── 图例 ─────────
    private static readonly string[] LegendKeys = { "class_legend_power", "class_legend_people", "class_legend_anger", "class_legend_held", "class_legend_side", "class_legend_ally" };

    private static float LegendSpan(string key) => 30f + Pane.TextWidth(L(key), 13f) + 14f;

    private static IEnumerable<(string key, float x)> LegendAt(float wide)
    {
        float at = Mathf.Max(6f, (wide - LegendKeys.Sum(LegendSpan)) / 2f);
        foreach (string key in LegendKeys)
        {
            yield return (key, at);
            at += LegendSpan(key);
        }
    }

    private static void LegendArt(SceneCanvas art, int y)
    {
        art.Box(0, y, art.W, art.H, ShellColors.Hex(0x171914));
        art.Across(0, art.W, y, Ink);
        foreach ((string key, float x) in LegendAt(art.W * 2f))
        {
            int at = Half(x);
            switch (key)
            {
                case "class_legend_power": Pedestal(art, at + 2, y + 2, at + 11, y + 12, ClassMap.Tone(SocialClass.Peasant), false); break;
                case "class_legend_people": art.Walker(at + 6, y + 13, 0); break;
                case "class_legend_anger": Flame(art, at + 6, y + 12, 10, 1); break;
                case "class_legend_held": Slab(art, at, at + 12, y + 4, 7, false); break;
                case "class_legend_ally":
                    art.Box(at, y + 7, at + 12, y + 8, Tie);
                    art.Box(at, y + 5, at + 2, y + 10, Tie);
                    art.Box(at + 10, y + 5, at + 12, y + 10, Tie);
                    break;
            }
        }
    }

    private static void LegendText(Pane stage, float y)
    {
        foreach ((string key, float x) in LegendAt(stage.W))
        {
            if (key == "class_legend_side") stage.Icon("party_affairs", x + 4f, y + 5f, 20f);
            stage.Text(L(key), x + 30f, y + 1f, Pane.TextWidth(L(key), 13f) + 4f, LegendTall - 2f, ShellColors.Muted, 13f);
        }
    }

    // ───────── 小人 ─────────
    // 身子：s 皮肤 e 眼 c 衣 C 衣亮 d D 衣暗 b 腰带 t 裤脚；头上三行按阶级换(见 Hats)
    private static readonly string[] Figure = { ".sesses.", ".ssssss.", "..cccc..", ".CccccD.", "sCccccDs", "sCbbbbDs", ".CccccD.", ".cc..dd.", ".tt..tt." };

    // 帽子：y 草 k 乌 r 朱 g 金 i 铁 h 发 w 白 f 皮毛 c 衣 C 衣亮
    private static readonly Dictionary<SocialClass, string[]> Hats = new()
    {
        [SocialClass.Peasant] = new[] { "...yy...", "..yyyy..", "yyyyyyyy" },
        [SocialClass.Labour] = new[] { "........", "..CCCC..", ".cccccc." },
        [SocialClass.Merchant] = new[] { "..kkkk..", "..kkkk..", ".gggggg." },
        [SocialClass.Army] = new[] { "...rr...", "..iiii..", ".iiiiii." },
        [SocialClass.Officer] = new[] { "..kkkk..", "..kkkk..", "kkkkkkkk" },
        [SocialClass.Noble] = new[] { ".g.gg.g.", ".gggggg.", ".hhhhhh." },
        [SocialClass.Landlord] = new[] { "...rr...", "..kkkk..", ".kkkkkk." },
        [SocialClass.Citizen] = new[] { "........", "..hhhh..", ".hhhhhh." },
        [SocialClass.Capitalist] = new[] { "..kkkk..", "..rrrr..", ".kkkkkk." },
        [SocialClass.Intellectual] = new[] { ".kkkkkk.", "..kkkk..", ".hhhhhh." },
        [SocialClass.Slave] = new[] { "........", "..hhhh..", ".hhhhhh." },
        [SocialClass.SlaveOwner] = new[] { "..wwww..", ".wwggww.", ".wwwwww." },
        [SocialClass.Guoren] = new[] { "...hh...", "..hhhh..", ".gggggg." },
        [SocialClass.Yeren] = new[] { ".f.ff.f.", ".ffffff.", ".ffffff." },
        [SocialClass.Banner] = new[] { "...rr...", "..rrrr..", ".kkkkkk." }
    };

    // 台上的人：前排三个，多的站后排、高出一头。坐标换成三分之一尺寸
    private static void Crowd(SceneCanvas art, SocialClass social, float middle, float top, int men)
    {
        int feet = Mathf.RoundToInt(top / 3f), front = Mathf.Min(3, men), behind = men - front;
        void Rank(int number, int lift, int seed)
        {
            float left = middle / 3f - number * 7f / 2f;
            for (int j = 0; j < number; j++) Man(art, social, Mathf.RoundToInt(left + j * 7f - 0.5f), feet - lift, seed + j);
        }
        if (behind > 0) Rank(behind, 4, 3);
        Rank(front, 0, 0);
    }

    // 一个人：x 是左边第一格，feet 是脚下那一行(不含)。先描一圈黑边再上色
    private static void Man(SceneCanvas art, SocialClass social, int x, int feet, int seed)
    {
        string[] hat = Hats.TryGetValue(social, out string[] found) ? found : Hats[SocialClass.Citizen];
        List<string> rows = hat.Concat(Figure).ToList();
        int top = feet - rows.Count;
        Color32 tone = ClassMap.Tone(social), skin = seed % 3 == 1 ? new Color32(206, 156, 116, 255) : new Color32(226, 178, 134, 255);
        // 奴隶光着膀子
        bool bare = social == SocialClass.Slave;
        Color32 Paint(char mark) => mark switch
        {
            's' => skin,
            'e' => new Color32(40, 32, 28, 255),
            'c' => bare ? ShellColors.Shade(skin, 0.94f) : ShellColors.Shade(tone, 1.12f),
            'C' => bare ? skin : ShellColors.Shade(tone, 1.42f),
            'd' => ShellColors.Shade(tone, 0.8f),
            'D' => ShellColors.Shade(bare ? skin : tone, 0.8f),
            'b' => bare ? ShellColors.Shade(tone, 0.8f) : SceneCanvas.Brass,
            't' => new Color32(58, 48, 40, 255),
            'y' => new Color32(222, 186, 98, 255),
            'k' => new Color32(52, 48, 52, 255),
            'r' => new Color32(196, 58, 44, 255),
            'g' => new Color32(240, 200, 100, 255),
            'i' => new Color32(150, 154, 156, 255),
            'h' => new Color32(74, 54, 40, 255),
            'w' => new Color32(226, 220, 204, 255),
            'f' => new Color32(140, 108, 74, 255),
            _ => Clear
        };
        for (int y = 0; y < rows.Count; y++)
            for (int i = 0; i < rows[y].Length; i++)
                if (rows[y][i] != '.')
                {
                    art.Box(x + i - 1, top + y, x + i + 1, top + y, Ink);
                    art.Box(x + i, top + y - 1, x + i, top + y + 1, Ink);
                }
        for (int y = 0; y < rows.Count; y++)
            for (int i = 0; i < rows[y].Length; i++)
                if (rows[y][i] != '.') art.Dot(x + i, top + y, Paint(rows[y][i]));
    }
}
