using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using NeoModLoader.General;

namespace EmpireCraft.Scripts.GeneralSystems;

// 志里的整幅图：地理志的分省图、兵志的胜负与城数消长、邦交志的往来图
public sealed partial class BookPlates
{
    private const float ChartWide = 560f;
    private const string Loss = "#6d7f8c", Rising = "#c79a3e";

    // 旗徽另存一份 PNG，返回文件名；同一面只存一回
    public string Keep(PlateImage image)
    {
        if (_stored.TryGetValue(image, out string file)) return file;
        _stored[image] = file = $"arms-{_stored.Count + 1}.png";
        Images.Add((file, image.Png));
        return file;
    }

    public string Lead(BookSheet sheet, BookPlateData data) => data == null ? "" : sheet.Lead switch
    {
        BookLead.Provinces => Provinces(data),
        BookLead.Campaign => Campaign(data),
        BookLead.Web => Web(data, sheet.Grids.FirstOrDefault(grid => grid.Look == BookLook.Spans)),
        _ => ""
    } ?? "";

    private void Card(float tall, string title)
    {
        Open("ti", ChartWide, tall, "mp");
        Box(5f, 5f, ChartWide - 10f, tall - 10f, _style.Card, Ink, 1.6f);
        Text(title, ChartWide / 2f, 34f, 20f, Red, 500f, "middle", "k");
    }

    // ───────── 分省图 ─────────
    private string Provinces(BookPlateData data)
    {
        if (data.Atlas == null || data.ProvinceAtlas == null || data.Provinces.Count < 2) return null;
        const float x0 = 16f, y0 = 46f, w = ChartWide - 2f * x0;
        BookAtlas.View view = Near(data.Atlas, data.Self);
        float scale = w / view.Width, h = view.Height * scale;
        Card(y0 + h + 16f, LM.Get("epub_places_map"));
        const string image = "map-provinces.png";
        BookAtlas atlas = data.ProvinceAtlas;
        Layers.Add((image, Task.Run(() => atlas.Paint(view, (int)(w * 1.4f), 1.4f, NoSelf, data.Provinces.Count, false, _style))));
        _svg.Append($"<image x=\"{F(x0)}\" y=\"{F(y0)}\" width=\"{F(w)}\" height=\"{F(h)}\" preserveAspectRatio=\"none\" xlink:href=\"{image}\"/>");
        Box(x0, y0, w, h, "none", Ink, 1.2f);
        var taken = new List<(float x0, float y0, float x1, float y1)>();
        (float x, float y) At(float x, float y) => (x0 + (x - view.Left) * scale, y0 + (view.Top - y) * scale);
        foreach ((int i, (int count, float x, float y) seat) in Enumerable.Range(0, data.Provinces.Count).Select(i => (i, atlas.Seat(i, view))).Where(item => item.Item2.count > 0).OrderByDescending(item => item.Item2.count))
            Realmmark(data.Provinces[i].Name, At(seat.x, seat.y), Math.Min(24f, 12f + (float)Math.Sqrt(seat.count) * 0.7f), i == 0 ? Red : Ink, (x0, y0, w, h), taken);
        MarkTowns(data.Provinces.Select(province => province.Seat).Where(town => town != null), data.Provinces.Count, At, (x0, y0, w, h), taken);
        return Close();
    }

    // 没有"本国"：-1 是无主地，不能用
    private const int NoSelf = -2;

    // ───────── 胜负与城数 ─────────
    private const int ReignsPerChart = 14;

    private string Campaign(BookPlateData data)
    {
        List<PlateReign> all = data.Reigns.Where(reign => reign.Growth.Count > 1 || reign.Won + reign.Lost + reign.Rebellions > 0 && reign.Won >= 0).ToList();
        if (all.Count == 0) return null;
        int peak = Math.Max(1, all.SelectMany(reign => reign.Growth).Select(point => point.cities).DefaultIfEmpty(1).Max());
        int most = Math.Max(1, all.Max(reign => Math.Max(reign.Won, Math.Max(reign.Lost, reign.Rebellions))));
        var html = new StringBuilder();
        for (int from = 0; from < all.Count; from += ReignsPerChart) html.Append(Campaign(all.Skip(from).Take(ReignsPerChart).ToList(), peak, most));
        return html.ToString();
    }

    private string Campaign(List<PlateReign> reigns, int peak, int most)
    {
        const float left = 24f, room = ChartWide - 48f, ground = 214f, tall = 140f, floor = 330f, bar = 84f;
        Card(400f, LM.Get("epub_wars_tally"));
        // 宽窄按在位年数，短的保底
        float least = Math.Min(30f, room / reigns.Count), spare = room - least * reigns.Count, years = Math.Max(1f, reigns.Sum(reign => Math.Max(1, reign.Years)));
        float x = left;
        var points = new List<(float x, float y)>();
        for (int i = 0; i < reigns.Count; i++)
        {
            PlateReign reign = reigns[i];
            float w = least + spare * Math.Max(1, reign.Years) / years, mid = x + w / 2f;
            if (i % 2 == 0) Box(x, 62f, w, floor - 62f, Leaf, "none", 0f);
            foreach ((float at, int cities) in reign.Growth) points.Add((x + w * at, ground - tall * cities / peak));
            // 胜、负、民变三根
            float each = Math.Min(20f, (w - 6f) / 3f);
            (int count, string color)[] marks = { (reign.Won, Feud), (reign.Lost, Loss), (reign.Rebellions, Rising) };
            for (int n = 0; n < marks.Length; n++)
            {
                if (marks[n].count <= 0) continue;
                float h = Math.Max(3f, (bar - 14f) * marks[n].count / most), bx = mid + (n - 1.5f) * each;
                Box(bx + 1f, floor - h, each - 2f, h, marks[n].color, "none", 0f);
                Text(marks[n].count.ToString(), bx + each / 2f, floor - h - 4f, 12f, Ink, each + 6f);
            }
            Text(reign.Title.Length > 0 && !reign.Current ? reign.Title : reign.Name, mid, floor + 19f, 14f, Red, w - 2f, "middle", "k");
            x += w;
        }
        if (points.Count > 1)
        {
            string trail = string.Join("L", points.Select(point => F(point.x) + " " + F(point.y)));
            _svg.Append($"<path d=\"M{F(points[0].x)} {F(ground)}L{trail}L{F(points[points.Count - 1].x)} {F(ground)}Z\" fill=\"{Ground}\" fill-opacity=\".6\"/>");
            Line("M" + trail, Red, 2.2f);
            int start = reigns.First(reign => reign.Growth.Count > 0).Growth[0].cities, end = reigns.Last(reign => reign.Growth.Count > 0).Growth.Last().cities;
            Text(start.ToString(), points[0].x + 4f, Math.Max(74f, points[0].y - 6f), 14f, Ink, 60f, "start");
            Text(end.ToString(), points[points.Count - 1].x - 4f, Math.Max(74f, points[points.Count - 1].y - 6f), 14f, Ink, 60f, "end");
        }
        Line($"M{F(left)} {F(ground)}H{F(left + room)}M{F(left)} {F(floor)}H{F(left + room)}", Ink, 1f);
        Keys(376f, ("epub_col_cities", Ground), ("epub_col_won", Feud), ("epub_col_lost", Loss), ("epub_stat_risings", Rising));
        return Close();
    }

    private void Keys(float y, params (string key, string color)[] items)
    {
        List<(string word, string color)> shown = items.Select(item => (LM.Get(item.key), item.color)).ToList();
        float x = ChartWide / 2f - (shown.Sum(item => Measure(item.word, 14f) + 22f) + 20f * (shown.Count - 1)) / 2f;
        foreach ((string word, string color) in shown)
        {
            Box(x, y - 11f, 16f, 12f, color, "none", 0f);
            Text(word, x + 22f, y, 14f, Ink, 140f, "start", "k");
            x += Measure(word, 14f) + 42f;
        }
    }

    // ───────── 往来图 ─────────
    // 本朝居中，跟它打过交道的大国环在四周：朱齿线交过战，绿虚线有过名分
    private const int Around = 10;

    private string Web(BookPlateData data, BookGrid grid)
    {
        if (grid == null || grid.Rows.Count == 0) return null;
        const float cx = ChartWide / 2f, cy = 250f, rx = 204f, ry = 158f;
        List<BookCell> realms = grid.Rows.Take(Around).Select(row => row[0]).ToList();
        Card(500f, LM.Get("epub_realms_peers"));
        var spots = new List<(BookCell realm, float x, float y)>();
        for (int i = 0; i < realms.Count; i++)
        {
            // 只有一两国的摆在两侧，不压着图题
            double turn = (realms.Count < 3 ? Math.PI : -Math.PI / 2d) + 2d * Math.PI * i / realms.Count;
            spots.Add((realms[i], cx + rx * (float)Math.Cos(turn), cy + ry * (float)Math.Sin(turn)));
        }
        bool war = false, bond = false;
        foreach ((BookCell realm, float x, float y) in spots)
        {
            bool fought = realm.Spans.Any(span => span.Kind == RealmLedgerRules.War), tied = realm.Spans.Any(span => span.Kind != RealmLedgerRules.War);
            float nx = -(y - cy) / 40f, ny = (x - cx) / 40f;
            // 两样都有的并排两条
            float side = fought && tied ? 1f : 0f;
            if (fought) Thread(PlateKin.Bond.Feud, cx + nx * side, cy + ny * side, x + nx * side, y + ny * side);
            if (tied) Thread(PlateKin.Bond.Favour, cx - nx * side, cy - ny * side, x - nx * side, y - ny * side);
            war |= fought;
            bond |= tied;
        }
        foreach ((BookCell realm, float x, float y) in spots)
        {
            string name = string.Concat(realm.Parts.Select(part => part.text)), size = realm.Value > 0f ? string.Format(LM.Get("epub_n_cities"), (int)realm.Value) : "";
            float w = Math.Min(118f, Math.Max(62f, Measure(name, 15f) + 12f)), h = realm.Image != null ? 78f : 40f, top = y - h / 2f;
            Box(x - w / 2f, top, w, h, Leaf, realm.Faint ? Muted : Ink, realm.Faint ? 0.8f : 1.4f);
            if (realm.Image != null) Picture(realm.Image, x - 19f, top + 4f, 38f, 38f, true);
            float line = top + h - 21f;
            Text(name, x, line, 15f, realm.Faint ? Muted : Ink, w - 6f, "middle", "k");
            Text(size, x, line + 15f, 12f, Muted, w - 6f);
        }
        _svg.Append($"<circle cx=\"{F(cx)}\" cy=\"{F(cy)}\" r=\"52\" fill=\"{Red}\" stroke=\"{Leaf}\" stroke-width=\"4\"/>");
        if (data.Badge != null) Picture(data.Badge, cx - 23f, cy - 40f, 46f, 46f, true);
        Text(data.Realm, cx, cy + (data.Badge != null ? 27f : 6f), 17f, Cream, 88f, "middle", "k");
        // 图例
        float at = 150f;
        if (war)
        {
            Thread(PlateKin.Bond.Feud, at, 474f, at + 36f, 474f);
            Text(LM.Get("realm_tie_war"), at + 44f, 479f, 15f, Ink, 90f, "start", "k");
            at += 140f;
        }
        if (bond)
        {
            Thread(PlateKin.Bond.Favour, at, 474f, at + 36f, 474f);
            string words = string.Join(LM.Get("list_separator"), grid.Rows.SelectMany(row => row[0].Spans).Select(span => span.Kind).Where(kind => kind != RealmLedgerRules.War).Distinct().Select(kind => LM.Get("realm_tie_" + kind)));
            Text(words, at + 44f, 479f, 15f, Ink, 190f, "start", "k");
        }
        return Close();
    }
}
