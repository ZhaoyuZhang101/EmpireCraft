using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using NeoModLoader.General;

namespace EmpireCraft.Scripts.GeneralSystems;

// 各志各表的图示(用户 2026-12-25 "多用点图啊""别都是字")：条形、名牌、时间轴、起讫条、旗帜。
// 字仍是页面上的字(人名地名可点、字号随阅读器)，条与图标是小图；整幅的分省图、胜负图、往来图见 BookPlates.Charts。纯计算
public sealed class BookFigures
{
    private readonly BookPlates _plates;
    private readonly BookIndex _index;
    private readonly string _file;
    private readonly Func<long, string> _whose;
    private readonly Func<string, string> _digits;
    private readonly HashSet<string> _seen = new();

    // whose：这个人的卷(没有的为空)；digits：纪年里的数字照书的写法
    public BookFigures(BookPlates plates, BookIndex index, string file, Func<long, string> whose, Func<string, string> digits)
    {
        _plates = plates;
        _index = index;
        _file = file;
        _whose = whose;
        _digits = digits;
    }

    // 不画成图的(Table)返回空
    public string Draw(BookGrid grid, int g) => grid.Look switch
    {
        BookLook.Bars => Bars(grid, g),
        BookLook.Cards => Cards(grid, "ka"),
        BookLook.Volumes => Cards(grid, "ka vo"),
        BookLook.Family => Family(grid),
        BookLook.Moments => Moments(grid),
        BookLook.Tags => Tags(grid),
        BookLook.Spans => Spans(grid, g),
        BookLook.Banners => Banners(grid),
        _ => null
    };

    // ───────── 图标 ─────────
    // 各类事的颜色；朱、绿、赭固定，不随文化的点色变，免得交战与朝贡同色
    private static readonly Dictionary<string, string> Colors = new()
    {
        [NationAnnals.Throne] = "#b98a2f", [NationAnnals.War] = "#b0332a", [NationAnnals.Land] = "#4f7d5a", [NationAnnals.Diplomacy] = "#3f6f8c", [NationAnnals.Institution] = "#7a5c8c", [NationAnnals.Person] = "#7a6a55",
        ["tribute"] = "#3f7f6c", ["vassal"] = "#b98a2f", ["puppet"] = "#8a6a9c", ["colony"] = "#3f6f8c"
    };

    public static string ColorOf(string kind) => kind != null && Colors.TryGetValue(kind, out string color) ? color : "#7a6a55";

    private static string Icon(string kind)
    {
        string color = ColorOf(kind), path = kind switch
        {
            NationAnnals.Throne => "<path d=\"M3 16V6l4 4 3-6 3 6 4-4v10z\" fill=\"{0}\"/>",
            NationAnnals.War => "<path d=\"M4 3l12 13M16 3L4 16M3 12l5 5M17 12l-5 5\" fill=\"none\" stroke=\"{0}\" stroke-width=\"2.2\"/>",
            NationAnnals.Land => "<path d=\"M5 18V3h11l-3 4 3 4H5\" fill=\"{0}\" stroke=\"{0}\" stroke-width=\"1.6\"/>",
            NationAnnals.Diplomacy => "<path d=\"M3 10h14M7 5l-5 5 5 5M13 5l5 5-5 5\" fill=\"none\" stroke=\"{0}\" stroke-width=\"2.2\"/>",
            NationAnnals.Institution => "<path d=\"M4 3h12v14H4zM7 7h6M7 10h6M7 13h4\" fill=\"none\" stroke=\"{0}\" stroke-width=\"1.8\"/>",
            "capital" => "<path d=\"M3 17V9l7-6 7 6v8z\" fill=\"#b0332a\"/>",
            _ => "<circle cx=\"10\" cy=\"6.5\" r=\"3.8\" fill=\"{0}\"/><path d=\"M3 18c0-9 14-9 14 0z\" fill=\"{0}\"/>"
        };
        return $"<svg xmlns=\"http://www.w3.org/2000/svg\" class=\"ic\" viewBox=\"0 0 20 20\">{path.Replace("{0}", color)}</svg>";
    }

    // ───────── 零碎 ─────────
    private static string F(float value) => value.ToString("0.#", CultureInfo.InvariantCulture);
    private static string Esc(string text) => BookEpub.Esc(text);

    internal string Names(BookCell cell, bool weave = true) => cell == null ? "" : string.Join(Esc(LM.Get("list_separator")), cell.Parts.Select(part => Name(part, cell, weave)));

    private string Name((string text, long person) part, BookCell cell, bool weave = true)
    {
        string href = part.person > 0 ? _whose(part.person) : null, text = cell.Raw ? part.text : _digits(part.text);
        return href != null ? $"<a href=\"{href}\">{Esc(part.text)}</a>" : cell.Place != null || cell.Raw || !weave ? Esc(text) : _index.Weave(text, _file, _seen);
    }

    private string Image(BookCell cell, string kind) => cell?.Image == null ? "" : $"<img class=\"{kind}\" src=\"{_plates.Keep(cell.Image)}\" alt=\"\"/>";

    private static BookCell At(BookCell[] row, int i) => i < row.Length ? row[i] : null;

    private string Label(BookCell cell) =>
        Image(cell, "hu") + (cell.Mark.Length > 0 ? Icon(cell.Mark) : "") + Names(cell) + (cell.Note.Length > 0 ? $"<small>{_index.Weave(_digits(cell.Note), _file, _seen)}</small>" : "");

    // 图例：一色一项
    private static string Legend(IEnumerable<(string color, string word)> items) =>
        "<p class=\"note\">" + string.Join("　", items.Select(item => $"<span class=\"le\" style=\"background:{item.color}\"></span> {Esc(item.word)}")) + "</p>";

    // ───────── 各样 ─────────
    // 条形：头格是名目，次格的 Value 是长短、字写在条后
    private string Bars(BookGrid grid, int g)
    {
        float full = Math.Max(grid.Full, Math.Max(0.0001f, grid.Rows.Max(row => At(row, 1)?.Value ?? 0f)));
        var html = new StringBuilder("<table class=\"ba\">");
        for (int r = 0; r < grid.Rows.Count; r++)
        {
            BookCell[] row = grid.Rows[r];
            float share = Math.Max(0f, Math.Min(100f, 100f * row[1].Value / full));
            html.Append($"<tr id=\"g{g}r{r}\"><td class=\"bl\">{Label(row[0])}</td><td class=\"bt\"><div class=\"bb\" style=\"width:{F(Math.Max(1f, share))}%\"></div></td><td class=\"bv\">{Names(row[1], false)}</td></tr>");
        }
        return html.Append("</table>").ToString();
    }

    // 名牌：上写职名、封号、书名，下写人
    private string Cards(BookGrid grid, string look)
    {
        var html = new StringBuilder("<div class=\"kas\">");
        foreach (BookCell[] row in grid.Rows)
            html.Append($"<div class=\"{look}{(row[1].Faint ? " no" : "")}\">{Image(row[0], "hu")}<b>{Names(row[0], false)}</b><span>{Names(row[1])}</span></div>");
        return html.Append("</div>").ToString();
    }

    private static readonly string[] Sides = { "", "fw", "fs", "fd" };
    private static readonly string[] SideColors = { "", "#8a4f7d", "#5a4632", "#c07a6a" };

    // 一位君主一行：后妃、子、女各一色的名牌
    private string Family(BookGrid grid)
    {
        List<int> sides = Enumerable.Range(1, 3).Where(i => grid.Rows.Any(row => At(row, i)?.Parts.Count > 0)).ToList();
        var html = new StringBuilder(Legend(sides.Select(i => (SideColors[i], grid.Heads[i])))).Append("<table class=\"fa\">");
        foreach (BookCell[] row in grid.Rows)
        {
            html.Append($"<tr><td class=\"fr\">{Names(row[0], false)}</td><td>");
            foreach (int i in sides)
                foreach ((string text, long person) part in At(row, i)?.Parts ?? new List<(string text, long person)>()) html.Append($"<span class=\"ch {Sides[i]}\">{Name(part, row[i], false)}</span> ");
            html.Append("</td></tr>");
        }
        return html.Append("</table>").ToString();
    }

    // 时间轴：换了君主立一道横牌；同一年只写一回
    private string Moments(BookGrid grid)
    {
        var html = new StringBuilder("<table class=\"tl\">");
        string ruler = null, year = null;
        foreach (BookCell[] row in grid.Rows)
        {
            string who = Names(row[1], false), when = Names(row[0], false);
            if (who.Length > 0 && who != ruler)
            {
                html.Append($"<tr><td colspan=\"3\" class=\"tr\">{who}</td></tr>");
                year = null;
            }
            if (who.Length > 0) ruler = who;
            html.Append($"<tr><td class=\"ty\">{(when == year ? "" : when)}</td><td class=\"ti\">{Icon(row[0].Mark)}</td><td class=\"tx\">{Weave(row[2])}</td></tr>");
            year = when;
        }
        return html.Append("</table>").ToString();
    }

    // 叙事的字照原样，不把数字换成汉字
    internal string Weave(BookCell cell) => string.Concat(cell.Parts.Select(part => _index.Weave(part.text, _file, _seen)));

    private string Tags(BookGrid grid)
    {
        var html = new StringBuilder("<table class=\"tl\">");
        foreach (BookCell[] row in grid.Rows)
            html.Append($"<tr><td class=\"ty\">{Names(row[0], false)}</td><td class=\"ti\">{Icon(row[0].Mark)}</td><td class=\"tx\">")
                .Append(string.Join(" ", row[1].Parts.Select(part => $"<span class=\"ch\">{Name(part, row[1], false)}</span>"))).Append("</td></tr>");
        return html.Append("</table>").ToString();
    }

    // 起讫条：一国一行，各段名分、战事按年月落在同一条时间上
    private string Spans(BookGrid grid, int g)
    {
        List<string> kinds = grid.Rows.SelectMany(row => row[0].Spans).Select(span => span.Kind).Distinct().ToList();
        var html = new StringBuilder(Legend(kinds.Select(kind => (ColorOf(kind), LM.Get("realm_tie_" + kind)))));
        html.Append($"<table class=\"ba sp\"><tr><td class=\"bl\"></td><td class=\"bt\"><span class=\"sa\">{Esc(_digits(grid.From))}</span><span class=\"sz\">{Esc(_digits(grid.To))}</span></td></tr>");
        for (int r = 0; r < grid.Rows.Count; r++)
        {
            BookCell head = grid.Rows[r][0];
            html.Append($"<tr id=\"g{g}r{r}\"><td class=\"bl\">{Label(head)}</td><td class=\"bt\"><svg xmlns=\"http://www.w3.org/2000/svg\" class=\"st\" viewBox=\"0 0 1000 20\" preserveAspectRatio=\"none\"><rect x=\"0\" y=\"9\" width=\"1000\" height=\"2\" fill=\"#cbbb98\"/>");
            // 战事压在名分上头
            foreach (BookSpan span in head.Spans.OrderBy(span => span.Kind == RealmLedgerRules.War))
            {
                bool war = span.Kind == RealmLedgerRules.War;
                float from = Math.Max(0f, Math.Min(0.99f, span.From)), wide = Math.Max(0.008f, Math.Min(1f, span.To) - from);
                html.Append($"<rect x=\"{F(from * 1000f)}\" y=\"{(war ? 1 : 5)}\" width=\"{F(Math.Min(wide, 1f - from) * 1000f)}\" height=\"{(war ? 18 : 10)}\" fill=\"{ColorOf(span.Kind)}\"/>");
            }
            html.Append("</svg></td></tr>");
        }
        return html.Append("</table>").ToString();
    }

    private string Banners(BookGrid grid)
    {
        var html = new StringBuilder("<div class=\"kas\">");
        foreach (BookCell[] row in grid.Rows) html.Append($"<div class=\"ka fl\">{Image(row[0], "qi")}<b>{Names(row[0], false)}</b><span>{Names(row[1], false)}</span></div>");
        return html.Append("</div>").ToString();
    }

    public const string Style =
        ".tb svg.ic{display:inline-block;width:1.05em;height:1.05em;vertical-align:-.15em;margin:0 .25em 0 0}\n" +
        "img.hu{width:1.5em;height:1.5em;vertical-align:-.4em;margin-right:.35em}\n" +
        "img.qi{display:block;height:3.6em;width:auto;margin:0 auto .3em}\n" +
        "span.le{display:inline-block;width:.9em;height:.7em}\n" +
        "table.ba,table.tl,table.fa{border-collapse:collapse;width:100%;margin:.5em 0;font-size:.9em}\n" +
        "table.ba td,table.tl td,table.fa td{padding:.22em .3em;vertical-align:middle;text-align:left}\n" +
        "table.ba tr,table.tl tr,table.fa tr{page-break-inside:avoid;break-inside:avoid}\n" +
        "table.ba td.bl{width:38%}\n" +
        "table.ba td.bv{width:18%;white-space:nowrap}\n" +
        "table.ba small{display:block;color:#7a6a55;font-size:.8em;line-height:1.4}\n" +
        "div.bb{height:.8em;background:#8a2a1c}\n" +
        "div.yr{height:.3em}\n" +
        ".tb svg.st{display:block;width:100%;height:1.1em;margin:0}\n" +
        ".tb svg.mp{margin:.4em auto 1em}\n" +
        "table.sp td.bl{width:44%}\n" +
        "span.sa{float:left;color:#7a6a55;font-size:.85em}\n" +
        "span.sz{float:right;color:#7a6a55;font-size:.85em}\n" +
        "table.tl td.ty{width:7.5em;white-space:nowrap;text-align:right;color:#8a2a1c}\n" +
        "table.tl td.ti{width:1.3em;text-align:center}\n" +
        "table.tl td.tx{border-left:2px solid #cbbb98;padding-left:.7em}\n" +
        "table.tl td.tr{background:#e8dcc0;color:#8a2a1c;text-align:center;border-top:1px solid #9b8a6c}\n" +
        "table.fa tr{border-bottom:1px solid #cbbb98}\n" +
        "table.fa td.fr{width:5em;text-align:center;color:#8a2a1c;font-size:1.1em}\n" +
        "span.ch{display:inline-block;border:1px solid #9b8a6c;background:#e8dcc0;padding:.05em .5em;margin:.15em 0}\n" +
        "span.fw{border-color:#8a4f7d;border-left:.3em solid #8a4f7d}\n" +
        "span.fs{border-color:#5a4632;border-left:.3em solid #5a4632}\n" +
        "span.fd{border-color:#c07a6a;border-left:.3em solid #c07a6a}\n" +
        "div.kas{text-align:center;margin:.5em 0}\n" +
        "div.ka{display:inline-block;vertical-align:top;width:8.4em;margin:.25em;padding:.4em .3em;border:1px solid #9b8a6c;border-top:.25em solid #8a2a1c;background:#e8dcc0;font-size:.9em;page-break-inside:avoid;break-inside:avoid}\n" +
        "div.ka b{display:block;font-weight:normal;color:#8a2a1c;font-size:.9em}\n" +
        "div.ka span{display:block}\n" +
        "div.vo{border-top:1px solid #9b8a6c;border-left:.5em solid #1f2b3c;min-height:4em}\n" +
        "div.fl{width:10em;border-top:1px solid #9b8a6c}\n" +
        "div.no{border-style:dashed;color:#7a6a55}\n" +
        "table.ba a,table.tl a,table.fa a,div.ka a{color:#1d1a16;text-decoration:none;border-bottom:1px solid #b9a888}\n";
}
