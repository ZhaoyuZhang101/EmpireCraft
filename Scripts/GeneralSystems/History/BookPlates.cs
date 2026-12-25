using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using EmpireCraft.Scripts.HelperFunc;
using NeoModLoader.General;

namespace EmpireCraft.Scripts.GeneralSystems;

// 图页要用的材料，由 BookPlateSource 从世界里抄来(字已去掉标签、窄空格)。没有的留空，那一页、那一栏就不出
public sealed class BookPlateData
{
    // 国号全称、单字朝名、皇室的姓、都城、朝廷纪年(咸宝五年)、当朝年号
    public string Realm = "", Short = "", House = "", Capital = "", Date = "", Era = "";
    // 国祚，与界面上同一个数；各位在位年数头尾都算一年，加起来会多
    public int Age;
    public bool Fallen;
    public int Cities = -1, Peak = -1;
    // 国旗(已裁边的 PNG 与尺寸)、国徽(PNG，另留像素给封面压印)
    public PlateImage Flag, Badge;
    public byte[] BadgePixels;
    public int BadgeSize;
    // 舆图与各国、本国的城；Self 是本国在 Polities 里的位置
    public BookAtlas Atlas;
    public int Self = -1;
    public readonly List<PlatePolity> Polities = new();
    public readonly List<PlateTown> Towns = new();
    // 本国各省(行省、藩镇、属国)，京畿打头；归属图里按这个次序编号
    public BookAtlas ProvinceAtlas;
    public readonly List<PlateProvince> Provinces = new();
    // 历代君主，次序同国史
    public readonly List<PlateReign> Reigns = new();
    // 历朝疆域图同一个取景，前后好对照
    public BookAtlas.View LandView;
    // 人物图：居中的君主与四周的人
    public string Center = "", CenterTitle = "", CenterNote = "";
    public readonly List<PlateKin> Kin = new();
}

public sealed class PlateImage
{
    public byte[] Png;
    public int Width, Height;
}

public sealed class PlatePolity
{
    public string Name = "";
    public int Cities;
    public PlateImage Badge;
}

public sealed class PlateTown
{
    public string Name = "";
    public float X, Y;
    public bool Capital;
}

public sealed class PlateProvince
{
    public string Name = "";
    public PlateTown Seat;
}

public sealed class PlateReign
{
    public string Title = "", Name = "", Era = "", Relation = "", Dynasty = "";
    public int Years, Won = -1, Lost = -1, Rebellions = -1, StartCities = -1, EndCities = -1;
    public bool Republic, Current;
    public PlateImage Flag;
    // 在位末了(在位的到今天)的疆域；城单对不上今天的城的没有
    public PlateLand Land;
    // 在位期间的城数：时间(0～1)、城数
    public readonly List<(float at, int cities)> Growth = new();
}

// 一朝的疆域：归属 0 仍有、1 在位时新得、2 在位时失去
public sealed class PlateLand
{
    public BookAtlas Atlas;
    public int Kept, Gained, Lost;
    public readonly List<PlateTown> Towns = new();
}

public sealed class PlateKin
{
    public enum Side { Above, Beside, Below, Across }
    public enum Bond { Blood, Marriage, Favour, Feud }
    public string Name = "", Note = "";
    public Side Place;
    public Bond Tie;
}

// 书册的图页(用户 2026-12-24 看过样页后定)：国号、疆域、天下、人物、帝系五种，外加内封与本纪卷首的题额。
// 一页一张 SVG，逐字摆位，不靠阅读器排版。纸色、点色按文化(见 BookStyle)：线装的(华夏、日本)双线版框、右边书口
// (书名、鱼尾、篇名、图次)、左上签，汉字、韩文竖着题；别的文化单线框、上头一行书眉，一律横题。底图、行书大字、旗徽另存 PNG 由 SVG 引用。纯计算，不碰 Unity
public sealed partial class BookPlates
{
    public const float Width = 600f, Height = 840f;
    private const string Brown = "#5a4632", Feud = "#a5291f";
    private readonly BookStyle _style;
    private string Ink => _style.Ink;
    private string Red => _style.Accent;
    private string Muted => _style.Muted;
    private string Leaf => _style.Paper;
    private string Cream => _style.OnAccent;
    private string Rule => _style.Rule;
    private string Ground => BookStyle.Hex(_style.Own);
    private string Edge => BookStyle.Hex(_style.OwnEdge);
    // 有没有书口(线装的样式)
    private bool Bound => _style.Upright;
    private bool _shifted;
    // 一页年表至多几位君主
    private const int ReignsPerPage = 22;

    private readonly string _title;
    private readonly bool _upright;
    private readonly Func<int, string> _number;
    private readonly Dictionary<PlateImage, string> _stored = new();
    private StringBuilder _svg;
    // 这一页的字，画成图盖在上头(有的阅读器不显示 SVG 里的字)
    private BookLetters _letters;
    private int _layers;
    private const string Unseen = " opacity=\"0\"";
    private int _brushes;

    // 图页引用的图片(文件名、内容)，装订时一并放进书里
    public readonly List<(string file, byte[] png)> Images = new();

    // 各页的字，另开线程画着
    public readonly List<(string file, Task<byte[]> png)> Layers = new();

    public sealed class Plate
    {
        public string Title, Svg;
    }

    public BookPlates(string title, BookStyle style, bool upright, Func<int, string> number)
    {
        _title = title ?? "";
        _style = style;
        _upright = upright && style.Upright;
        _number = number;
    }

    // 卷首的几幅，按先后；没有材料的不出
    public List<Plate> Front(BookPlateData data)
    {
        var plates = new List<Plate>();
        void Add(string key, string svg)
        {
            if (svg != null) plates.Add(new Plate { Title = LM.Get(key), Svg = svg });
        }
        int order = 0;
        string Next() => _number(++order);
        Add("epub_plate_realm", Realm(data));
        if (data.Atlas != null && data.Self >= 0)
        {
            // 两张底图各用一条线程画(只算像素)
            BookAtlas atlas = data.Atlas;
            BookAtlas.View near = Near(atlas, data.Self);
            Task<byte[]> close = Task.Run(() => atlas.Paint(near, Dots(MapScale(near, MapTall) * near.Width), DotsPerUnit, data.Self, data.Polities.Count, true, _style));
            _world = Task.Run(() => atlas.Paint(atlas.Whole, Dots(MapScale(atlas.Whole, WorldTall) * atlas.Whole.Width), DotsPerUnit, data.Self, data.Polities.Count, false, _style));
            _realm = close;
            Add("epub_plate_map", Territory(data, Next()));
            Add("epub_plate_world", World(data, Next()));
        }
        if (data.Kin.Count > 0) Add("epub_plate_people", People(data, Next()));
        for (int from = 0; from < data.Reigns.Count; from += ReignsPerPage) Add("epub_plate_reigns", Reigns(data, from, Next()));
        return plates;
    }

    // ───────── 国号 ─────────
    private string Realm(BookPlateData data)
    {
        // 本朝：末了连着同一朝名的几位
        List<PlateReign> own = data.Reigns.AsEnumerable().Reverse().TakeWhile(reign => reign.Dynasty == data.Reigns[data.Reigns.Count - 1].Dynasty).Reverse().ToList();
        var facts = new List<(string label, string value)>();
        void Fact(string key, string value)
        {
            if (!string.IsNullOrWhiteSpace(value)) facts.Add((LM.Get(key), value.Trim()));
        }
        Fact("epub_fact_house", data.House);
        Fact("epub_fact_capital", data.Capital);
        if (own.Count > 0)
        {
            Fact("epub_fact_founder", own[0].Republic ? own[0].Name : own.Count == 1 ? own[0].Name : own[0].Title);
            Fact("epub_fact_reigns", string.Format(LM.Get("epub_n_reigns"), _number(own.Count)));
            Fact("epub_fact_years", string.Format(LM.Get("epub_years"), _number(data.Age > 0 ? data.Age : Math.Max(1, own.Sum(reign => reign.Years)))));
        }
        if (data.Fallen && data.Peak > 0) Fact("epub_fact_peak", string.Format(LM.Get("epub_n_cities"), _number(data.Peak)));
        else if (data.Cities > 0) Fact("epub_fact_cities", string.Format(LM.Get("epub_n_cities"), _number(data.Cities)));
        if (facts.Count == 0) return null;

        Open("plate");
        Frame(LM.Get("epub_plate_realm"), "", LM.Get("epub_plate_realm"), data.Era, 10f);
        if (data.Flag != null)
        {
            // 旗杆、旗面
            float room = 384f, tall = room * data.Flag.Height / data.Flag.Width;
            if (tall > 268f)
            {
                room *= 268f / tall;
                tall = 268f;
            }
            Line("M112 100V474", "#6b4a2c", 7f);
            Line("M112 100V474", "#b08a56", 2f);
            _svg.Append("<circle cx=\"112\" cy=\"94\" r=\"9\" fill=\"#c79a3e\" stroke=\"#6b4a2c\" stroke-width=\"2\"/>");
            Picture(data.Flag, 117f, 116f, room, tall, true);
        }
        Big(data.Realm, data.Flag != null ? 312f : 290f, data.Flag != null ? 412f : 230f, 76f, data.Flag != null ? 370f : 440f);
        Line("M70 516H510", Ink, 2f);
        Line("M70 521H510", Ink, 0.7f);
        if (_upright)
        {
            float step = Math.Min(86f, 440f / facts.Count), x = 290f + step * (facts.Count - 1) / 2f;
            for (int i = 0; i < facts.Count; i++, x -= step)
            {
                if (i > 0) Line($"M{F(x + step / 2f)} 536V788", "#b9a888", 0.8f);
                _svg.Append($"<circle cx=\"{F(x)}\" cy=\"560\" r=\"22\" fill=\"{Red}\"/>");
                Down(facts[i].label, x, 541f, 15f, Cream, 38f, "k", 1.14f);
                Down(facts[i].value, x, 600f, 29f, Ink, 188f, "k", 1.2f);
            }
        }
        else
        {
            float y = 556f;
            foreach ((string label, string value) in facts)
            {
                Text(label, 84f, y, 17f, Red, 180f, "start");
                Text(value, 496f, y, 21f, Ink, 220f, "end");
                Line($"M84 {F(y + 11f)}H496", Rule, 0.8f);
                y += 40f;
            }
        }
        return Close();
    }

    // ───────── 疆域 ─────────
    private const float MapRoom = 490f, MapTall = 540f, WorldTall = 424f, DotsPerUnit = 2f;
    private Task<byte[]> _realm, _world;

    private static BookAtlas.View Near(BookAtlas atlas, int self) => atlas.Around(self, 0.62f, MapTall / MapRoom);
    private static float MapScale(BookAtlas.View view, float tall) => Math.Min(MapRoom / view.Width, tall / view.Height);
    private static int Dots(float units) => (int)Math.Round(units * DotsPerUnit);

    private string Territory(BookPlateData data, string order)
    {
        const float left = 36f, room = MapRoom, top = 184f, most = MapTall;
        BookAtlas.View view = Near(data.Atlas, data.Self);
        float scale = MapScale(view, most), w = view.Width * scale, h = view.Height * scale, x0 = left + (room - w) / 2f, y0 = top + (most - h) / 2f;
        Open("plate");
        Frame(LM.Get("epub_plate_map"), order, LM.Get("epub_plate_map"), data.Era);
        Heading(string.Format(LM.Get("epub_map_title"), data.Realm), string.Join(" · ", new[] { data.Date, string.Format(LM.Get("epub_n_cities"), data.Cities) }.Where(part => part.Length > 0)));
        Chart(data, view, x0, y0, w, h, scale, true);

        var taken = new List<(float x0, float y0, float x1, float y1)>();
        (float x, float y) At(float x, float y) => (x0 + (x - view.Left) * scale, y0 + (view.Top - y) * scale);
        MarkTowns(data.Towns, 16, At, (x0, y0, w, h), taken);
        // 邻国
        for (int i = 0; i < data.Polities.Count; i++)
        {
            if (i == data.Self) continue;
            (int count, float zx, float zy) = data.Atlas.Seat(i, view);
            if (count < 4) continue;
            Realmmark(data.Polities[i].Name, At(zx, zy), Math.Min(26f, 11f + (float)Math.Sqrt(count) * 0.9f), "#5b4a36", (x0, y0, w, h), taken);
        }
        Legend();
        return Close();
    }

    // 标城：京师在前，其余照给的先后，挤不下的不标
    private void MarkTowns(IEnumerable<PlateTown> towns, int most, Func<float, float, (float x, float y)> At, (float x, float y, float w, float h) map, List<(float x0, float y0, float x1, float y1)> taken)
    {
        (float x0, float y0, float w, float h) = map;
        int named = 0;
        foreach (PlateTown town in towns.OrderByDescending(town => town.Capital))
        {
            if (named >= most) break;
            (float x, float y) = At(town.X, town.Y);
            if (x < x0 + 8f || x > x0 + w - 8f || y < y0 + 8f || y > y0 + h - 8f) continue;
            float size = town.Capital ? 19f : 14f, wide = Measure(town.Name, size), mark = town.Capital ? 7f : 4.5f;
            // 四面找空处：上、下、右、左
            var tries = new[] { (x, y - mark - 4f), (x, y + mark + size), (x + mark + 4f + wide / 2f, y + size * 0.35f), (x - mark - 4f - wide / 2f, y + size * 0.35f) };
            foreach ((float cx, float baseline) in tries)
            {
                var box = (x0: cx - wide / 2f - 3f, y0: baseline - size, x1: cx + wide / 2f + 3f, y1: baseline + size * 0.25f);
                if (box.x0 < x0 + 3f || box.x1 > x0 + w - 3f || box.y0 < y0 + 3f || box.y1 > y0 + h - 3f || Meets(taken, box) || Meets(taken, (x - mark, y - mark, x + mark, y + mark))) continue;
                taken.Add(box);
                taken.Add((x - mark, y - mark, x + mark, y + mark));
                TownMark(x, y, town.Capital);
                Halo(town.Name, cx, baseline, size, town.Capital ? Red : Ink);
                named++;
                break;
            }
        }
    }

    // ───────── 一朝的疆域 ─────────
    // 放在本纪题额后头：仍有的朱、新得的绿、失去的灰，图下写各多少城
    private static readonly float[] Won = { 122f, 160f, 118f }, Gone = { 168f, 160f, 150f };

    public string Domain(PlateReign reign, BookAtlas.View view, string file, bool vertical)
    {
        if (reign?.Land == null) return null;
        const float width = 560f, x0 = 16f, y0 = 46f, w = width - 2f * x0;
        float scale = w / view.Width, h = view.Height * scale, bottom = y0 + h;
        Open("ti", width, bottom + 44f, vertical ? "mp upmp" : "mp");
        Box(5f, 5f, width - 10f, bottom + 34f, _style.Card, Ink, 1.6f);
        Text(string.Format(LM.Get(reign.Current ? "epub_land_now" : "epub_land_end"), reign.Title.Length > 0 ? reign.Title : reign.Name), width / 2f, 34f, 20f, Red, 500f, "middle", "k");
        string image = "land-" + file.Replace(".xhtml", ".png");
        BookAtlas atlas = reign.Land.Atlas;
        float[][] colors = { new float[] { _style.Own[0], _style.Own[1], _style.Own[2] }, Won, Gone };
        Layers.Add((image, Task.Run(() => atlas.Paint(view, (int)(w * 1.4f), 1.4f, 0, 3, false, _style, colors))));
        _svg.Append($"<image x=\"{F(x0)}\" y=\"{F(y0)}\" width=\"{F(w)}\" height=\"{F(h)}\" preserveAspectRatio=\"none\" xlink:href=\"{image}\"/>");
        Box(x0, y0, w, h, "none", Ink, 1.2f);
        MarkTowns(reign.Land.Towns, 12, (x, y) => (x0 + (x - view.Left) * scale, y0 + (view.Top - y) * scale), (x0, y0, w, h), new List<(float x0, float y0, float x1, float y1)>());
        var marks = new (string key, int count, string color)[]
        {
            ("epub_land_kept", reign.Land.Kept, Ground), ("epub_land_won", reign.Land.Gained, "#7aa076"), ("epub_land_lost", reign.Land.Lost, "#a8a096")
        };
        List<(string text, string color)> shown = marks.Where(mark => mark.count > 0).Select(mark => (LM.Get(mark.key) + " " + string.Format(LM.Get("epub_n_cities"), mark.count), mark.color)).ToList();
        float at = width / 2f - (shown.Sum(mark => Measure(mark.text, 15f) + 28f) + 22f * (shown.Count - 1)) / 2f;
        foreach ((string text, string color) in shown)
        {
            Box(at, bottom + 12f, 20f, 13f, color, Ink, 0.8f);
            Text(text, at + 28f, bottom + 24f, 15f, Ink, 200f, "start", "k");
            at += Measure(text, 15f) + 50f;
        }
        return Close();
    }

    private void TownMark(float x, float y, bool capital)
    {
        if (capital)
        {
            Box(x - 6f, y - 6f, 12f, 12f, Red, "#fbf3e0", 1.5f);
            Box(x - 2.5f, y - 2.5f, 5f, 5f, "#fbf3e0", "none", 0f);
        }
        else Box(x - 3.2f, y - 3.2f, 6.4f, 6.4f, "#fbf3e0", Ink, 1.5f);
    }

    private void Legend()
    {
        const float y = 768f;
        string[] keys = { "epub_fact_capital", "epub_legend_city", "epub_legend_realm", "epub_legend_province", "epub_legend_river" };
        float[] marks = { 14f, 12f, 24f, 26f, 26f };
        List<string> words = keys.Select(LM.Get).ToList();
        float size = 15f, total;
        do total = words.Sum(word => Measure(word, size)) + marks.Sum() + 5 * 7f + 4 * 16f;
        while (total > 480f && (size -= 0.5f) > 8f);
        float x = 281f - total / 2f;
        for (int i = 0; i < keys.Length; i++)
        {
            switch (i)
            {
                case 0: TownMark(x + 7f, y - 5f, true); break;
                case 1: TownMark(x + 6f, y - 5f, false); break;
                case 2: Box(x, y - 12f, 22f, 14f, Ground, Edge, 2f); break;
                case 3: Line($"M{F(x)} {F(y - 5f)}h24", "#a8705c", 1.4f); break;
                default: Line($"M{F(x)} {F(y - 5f)}h24", "#809ca4", 3f); break;
            }
            x += marks[i] + 7f;
            Text(words[i], x, y, size, Ink, 200f, "start");
            x += Measure(words[i], size) + 16f;
        }
    }

    // ───────── 天下 ─────────
    private string World(BookPlateData data, string order)
    {
        const float left = 36f, room = MapRoom, top = 184f, most = WorldTall;
        BookAtlas.View view = data.Atlas.Whole;
        float scale = MapScale(view, most), w = view.Width * scale, h = view.Height * scale, x0 = left + (room - w) / 2f;
        Open("plate");
        Frame(LM.Get("epub_plate_world"), order, LM.Get("epub_plate_world"), data.Era);
        int all = Math.Max(1, data.Polities.Sum(polity => polity.Cities));
        Heading(LM.Get("epub_world_title"), string.Format(LM.Get("epub_world_note"), data.Polities[data.Self].Name, (int)Math.Round(100f * data.Polities[data.Self].Cities / all)));
        Chart(data, view, x0, top, w, h, scale, false);
        var taken = new List<(float x0, float y0, float x1, float y1)>();
        var seats = Enumerable.Range(0, data.Polities.Count).Select(i => (i, seat: data.Atlas.Seat(i, view))).Where(item => item.seat.count > 0)
            .OrderByDescending(item => item.i == data.Self).ThenByDescending(item => item.seat.count).ToList();
        foreach ((int i, (int count, float x, float y) seat) in seats.Take(22))
        {
            bool own = i == data.Self;
            float size = Math.Min(own ? 48f : 26f, (own ? 14f : 10f) + (float)Math.Sqrt(seat.count) * (own ? 0.7f : 0.5f) * (490f / view.Width * 2.6f));
            Realmmark(data.Polities[i].Name, (x0 + (seat.x - view.Left) * scale, top + (view.Top - seat.y) * scale), size, own ? Red : "#4a3b2a", (x0, top, w, h), taken);
        }
        // 八国城数
        List<PlatePolity> powers = data.Polities.OrderByDescending(polity => polity.Cities).Take(8).ToList();
        if (!powers.Contains(data.Polities[data.Self])) powers[powers.Count - 1] = data.Polities[data.Self];
        int peak = Math.Max(1, powers.Max(polity => polity.Cities)), rows = (powers.Count + 1) / 2;
        float y = top + h + 18f, step = Math.Min(46f, (796f - y) / Math.Max(1, rows));
        for (int i = 0; i < powers.Count; i++)
        {
            PlatePolity polity = powers[i];
            float x = 44f + i / rows * 246f, at = y + i % rows * step;
            if (polity.Badge != null) Picture(polity.Badge, x, at, 32f, 32f, true);
            string count = string.Format(LM.Get("epub_n_cities"), polity.Cities);
            float side = Measure(count, 14f);
            Text(polity.Name, x + 42f, at + 15f, 17f, Ink, 178f - side, "start", "k");
            Text(count, x + 226f, at + 15f, 14f, Muted, 90f, "end");
            Box(x + 42f, at + 22f, 184f, 6f, "#e2d5b6", "none", 0f);
            Box(x + 42f, at + 22f, Math.Max(3f, 184f * polity.Cities / peak), 6f, polity == data.Polities[data.Self] ? Red : "#6d7f8c", "none", 0f);
        }
        return Close();
    }

    // 舆图底图与山形、图框
    private void Chart(BookPlateData data, BookAtlas.View view, float x, float y, float w, float h, float scale, bool provinces)
    {
        string file = (provinces ? "map-realm" : "map-world") + ".png";
        Images.Add((file, (provinces ? _realm : _world).Result));
        _svg.Append($"<image x=\"{F(x)}\" y=\"{F(y)}\" width=\"{F(w)}\" height=\"{F(h)}\" preserveAspectRatio=\"none\" xlink:href=\"{file}\"/>");
        string peaks = data.Atlas.Peaks(view, x, y, scale);
        if (peaks.Length > 0) _svg.Append($"<path d=\"{peaks}\" fill=\"#f6eed8\" fill-opacity=\".5\" stroke=\"#5c4e3c\" stroke-width=\".7\" stroke-linejoin=\"round\"/>");
        Box(x, y, w, h, "none", Ink, 1.4f);
    }

    // 国名写在本国地面上；放不下先缩、再不行不写
    private void Realmmark(string name, (float x, float y) at, float size, string color, (float x, float y, float w, float h) map, List<(float x0, float y0, float x1, float y1)> taken)
    {
        for (; size >= 10f; size -= 3f)
        {
            float wide = Measure(name, size) / 2f, x = Math.Max(map.x + wide + 5f, Math.Min(map.x + map.w - wide - 5f, at.x)), y = Math.Max(map.y + size + 4f, Math.Min(map.y + map.h - 6f, at.y + size * 0.35f));
            var box = (x - wide - 2f, y - size * 0.95f, x + wide + 2f, y + size * 0.22f);
            if (wide * 2f > map.w * 0.6f || Meets(taken, box)) continue;
            taken.Add(box);
            Halo(name, x, y, size, color);
            return;
        }
    }

    private static bool Meets(List<(float x0, float y0, float x1, float y1)> taken, (float x0, float y0, float x1, float y1) box) =>
        taken.Any(other => box.x0 < other.x1 && box.x1 > other.x0 && box.y0 < other.y1 && box.y1 > other.y0);

    // ───────── 人物 ─────────
    private string People(BookPlateData data, string order)
    {
        const float cx = 281f, cy = 428f;
        Open("plate");
        Frame(LM.Get("epub_plate_people"), order, LM.Get("epub_plate_people"), data.Era);
        Heading((_upright ? data.CenterTitle + data.Center : (data.CenterTitle + " " + data.Center).Trim()), LM.Get("epub_people_note"));
        var lines = new StringBuilder();
        StringBuilder page = _svg, plates = new();
        foreach (IGrouping<PlateKin.Side, PlateKin> side in data.Kin.GroupBy(kin => kin.Place))
        {
            List<PlateKin> people = side.ToList();
            for (int i = 0; i < people.Count; i++)
            {
                float even = people.Count == 1 ? 0f : i / (people.Count - 1f) - 0.5f, x, y;
                // 横排的牌子宽，上下两边错开两排
                float stagger = !_upright && people.Count > 3 && i % 2 == 1 ? 52f : 0f;
                switch (side.Key)
                {
                    case PlateKin.Side.Above:
                        x = cx + even * (_upright ? 110f : 170f) * Math.Min(2, people.Count - 1);
                        y = 236f;
                        break;
                    case PlateKin.Side.Below:
                        x = cx + even * (_upright ? Math.Min(250f, 100f * (people.Count - 1)) : Math.Min(330f, 130f * (people.Count - 1)));
                        y = 642f + stagger;
                        break;
                    case PlateKin.Side.Beside:
                        x = 474f + (people.Count > 2 && i > 0 && i < people.Count - 1 ? 8f : 0f) - (_upright ? 0f : 20f);
                        y = cy + even * Math.Min(300f, 134f * (people.Count - 1));
                        break;
                    default:
                        x = 90f - (people.Count > 2 && i > 0 && i < people.Count - 1 ? 8f : 0f) + (_upright ? 0f : 20f);
                        y = cy + even * Math.Min(300f, 134f * (people.Count - 1));
                        break;
                }
                _svg = lines;
                Thread(people[i].Tie, cx, cy, x, y);
                _svg = plates;
                Plaque(people[i], x, y);
            }
        }
        _svg = page;
        _svg.Append(lines).Append(plates);
        _svg.Append($"<circle cx=\"{F(cx)}\" cy=\"{F(cy)}\" r=\"66\" fill=\"{Leaf}\" stroke=\"{Ink}\" stroke-width=\"3\"/><circle cx=\"{F(cx)}\" cy=\"{F(cy)}\" r=\"60\" fill=\"{Red}\"/>" +
                    $"<circle cx=\"{F(cx)}\" cy=\"{F(cy)}\" r=\"54\" fill=\"none\" stroke=\"#f3d9c4\" stroke-width=\"1\"/>");
        string[] words = data.Center.Split(' ');
        if (_upright || words.Length < 2) Big(data.Center, cx, cy - 34f, 42f, 98f, BookStyle.Rgb(Cream));
        else
        {
            // 西文姓名折两行
            Text(string.Join(" ", words.Take(words.Length - 1)), cx, cy - 14f, 22f, Cream, 92f, "middle", "k");
            Text(words[words.Length - 1], cx, cy + 9f, 22f, Cream, 100f, "middle", "k");
        }
        Text(data.CenterNote, cx, cy + 30f, 15f, "#f3d9c4", 80f);
        // 图例
        string[] keys = { "epub_tie_kin", "epub_tie_love", "epub_tie_favour", "epub_tie_feud" };
        for (int i = 0; i < keys.Length; i++)
        {
            float x = 62f + i * 118f;
            switch (i)
            {
                case 0: Line($"M{F(x)} 768h30", Brown, 2.4f); break;
                case 1: Line($"M{F(x)} 765h30M{F(x)} 771h30", "#8a4f7d", 1.4f); break;
                case 2: Line($"M{F(x)} 768h30", "#2f6f62", 2.4f, "8 5"); break;
                default: Line($"M{F(x)} 768l5 -5l6 10l6 -10l6 10l7 -5", Feud, 2.4f); break;
            }
            Text(LM.Get(keys[i]), x + 37f, 774f, 16f, Ink, 74f, "start", "k");
        }
        return Close();
    }

    private void Thread(PlateKin.Bond bond, float x0, float y0, float x1, float y1)
    {
        float dx = x1 - x0, dy = y1 - y0, length = Math.Max(1f, (float)Math.Sqrt(dx * dx + dy * dy)), nx = -dy / length, ny = dx / length;
        switch (bond)
        {
            case PlateKin.Bond.Marriage:
                Line($"M{F(x0 + nx * 2.6f)} {F(y0 + ny * 2.6f)}L{F(x1 + nx * 2.6f)} {F(y1 + ny * 2.6f)}M{F(x0 - nx * 2.6f)} {F(y0 - ny * 2.6f)}L{F(x1 - nx * 2.6f)} {F(y1 - ny * 2.6f)}", "#8a4f7d", 1.4f);
                break;
            case PlateKin.Bond.Favour:
                Line($"M{F(x0)} {F(y0)}L{F(x1)} {F(y1)}", "#2f6f62", 2.4f, "8 5");
                break;
            case PlateKin.Bond.Feud:
                int teeth = Math.Max(2, (int)(length / 11f));
                var path = new StringBuilder();
                for (int i = 0; i <= teeth; i++)
                {
                    float t = i / (float)teeth, off = i == 0 || i == teeth ? 0f : i % 2 == 1 ? 3.6f : -3.6f;
                    path.Append(i == 0 ? 'M' : 'L').Append(F(x0 + dx * t + nx * off)).Append(' ').Append(F(y0 + dy * t + ny * off));
                }
                Line(path.ToString(), Feud, 2.4f);
                break;
            default:
                Line($"M{F(x0)} {F(y0)}L{F(x1)} {F(y1)}", Brown, 2.2f);
                break;
        }
    }

    // 人名牌：竖题的名在左、身份在右；横题的名上身份下
    private void Plaque(PlateKin kin, float x, float y)
    {
        string color = kin.Tie switch { PlateKin.Bond.Marriage => "#8a4f7d", PlateKin.Bond.Favour => "#2f6f62", PlateKin.Bond.Feud => Feud, _ => Brown };
        bool note = kin.Note.Length > 0;
        if (_upright)
        {
            // 上边的牌子离标题近，长名多缩一点
            float most = kin.Place == PlateKin.Side.Above ? 92f : 118f;
            float name = Math.Min(20f, most / (Cells(kin.Name) * 1.14f)), small = note ? Math.Min(14f, most / (Cells(kin.Note) * 1.2f)) : 0f;
            float w = note ? 54f : 36f, h = Math.Max(Cells(kin.Name) * name * 1.14f, note ? Cells(kin.Note) * small * 1.2f : 0f) + 18f;
            Box(x - w / 2f, y - h / 2f, w, h, "#fbf5e6", color, 1.6f);
            Down(kin.Name, x - (note ? 9f : 0f), y - h / 2f + 9f, name, Ink, most, "k", 1.14f);
            if (note) Down(kin.Note, x + 14f, y - h / 2f + 9f, small, color, most, "k", 1.2f);
        }
        else
        {
            float w = Math.Min(118f, Math.Max(Measure(kin.Name, 14f), Measure(kin.Note, 11f)) + 16f), h = note ? 40f : 26f;
            Box(x - w / 2f, y - h / 2f, w, h, "#fbf5e6", color, 1.6f);
            Text(kin.Name, x, y + (note ? -3f : 5f), 14f, Ink, w - 10f);
            if (note) Text(kin.Note, x, y + 13f, 11f, color, w - 8f);
        }
    }

    // ───────── 帝系 ─────────
    private string Reigns(BookPlateData data, int from, string order)
    {
        const float top = 164f, room = 620f, axis = 312f, reach = 200f, least = 26f;
        List<PlateReign> reigns = data.Reigns.Skip(from).Take(ReignsPerPage).ToList();
        Open("plate");
        Frame(LM.Get("epub_plate_reigns"), order, LM.Get("epub_plate_reigns"), data.Era);
        Big(LM.Get("epub_reigns_title"), Bound ? 300f : 281f, 88f, 38f, 400f);
        // 行高按在位年数，短的保底
        float[] tall = new float[reigns.Count];
        bool[] low = new bool[reigns.Count];
        for (int round = 0; round < reigns.Count; round++)
        {
            float years = 0f, left = room;
            for (int i = 0; i < reigns.Count; i++)
                if (low[i]) left -= least;
                else years += Math.Max(1, reigns[i].Years);
            bool again = false;
            for (int i = 0; i < reigns.Count; i++)
            {
                tall[i] = low[i] ? least : left * Math.Max(1, reigns[i].Years) / years;
                if (tall[i] >= least || low[i]) continue;
                low[i] = again = true;
            }
            if (!again) break;
        }
        // 一两位君主不撑满一页
        for (int i = 0; i < tall.Length; i++) tall[i] = Math.Min(tall[i], 210f);
        float total = tall.Sum(), y = top;
        bool curve = data.Reigns.Any(reign => reign.Growth.Count > 0);
        int peak = Math.Max(1, data.Reigns.SelectMany(reign => reign.Growth).Select(point => point.cities).DefaultIfEmpty(1).Max());
        float X(int cities) => axis + reach * cities / peak;
        var points = new List<(float x, float y)>();
        for (int i = 0; i < reigns.Count; i++)
        {
            PlateReign reign = reigns[i];
            float h = tall[i], mid = y + h / 2f;
            if (i % 2 == 0) Box(44f, y, 480f, h, _style.Card, "none", 0f);
            foreach ((float at, int cities) in reign.Growth) points.Add((X(cities), y + h * at));
            bool roomy = h > 42f;
            string term = string.Format(LM.Get("epub_years"), reign.Years);
            float side = Measure(term, 14f);
            if (roomy && _upright && reign.Title.Length is > 0 and < 5) Big(reign.Title, 92f, mid - 16f, 26f, 88f, BookStyle.Rgb(Red));
            else Text(reign.Title, 92f, mid + 6f, roomy ? 20f : 16f, Red, 90f, "middle", "k");
            Text(term, 300f, mid + 6f, 14f, Muted, 60f, "end", "k");
            float span = 300f - 142f - side - 8f;
            if (roomy)
            {
                Text(reign.Name, 142f, mid + (reign.Era.Length > 0 ? 0f : 6f), 18f, Ink, span, "start", "k");
                if (reign.Era.Length > 0) Text(reign.Era, 142f, mid + 19f, 13f, Muted, span, "start", "k");
            }
            else
            {
                float name = reign.Era.Length > 0 ? Math.Min(span * 0.6f, Measure(reign.Name, 15f)) : span;
                Text(reign.Name, 142f, mid + 5f, 15f, Ink, name, "start", "k");
                if (reign.Era.Length > 0) Text(reign.Era, 142f + name + 7f, mid + 5f, 13f, Muted, span - name - 7f, "start", "k");
            }
            y += h;
        }
        if (curve && points.Count > 1)
        {
            string trail = string.Join("L", points.Select(point => F(point.x) + " " + F(point.y)));
            _svg.Append($"<path d=\"M{F(axis)} {F(points[0].y)}L{trail}L{F(axis)} {F(points[points.Count - 1].y)}Z\" fill=\"{Ground}\" fill-opacity=\".7\"/>");
            Line("M" + trail, Red, 2.4f);
        }
        Line($"M{F(axis)} {F(top)}V{F(top + total)}", Ink, 1.2f);
        // 改朝：每一朝一枚签，挂在它头一行里(一行最矮 26，签高 21，挨着改朝也不相盖)
        y = top;
        bool changed = reigns.Any(reign => reign.Dynasty != reigns[0].Dynasty);
        for (int i = 0; i < reigns.Count; i++)
        {
            bool first = i == 0 || reigns[i].Dynasty != reigns[i - 1].Dynasty;
            if (i > 0 && first) Line($"M44 {F(y)}H524", Ink, 1.6f);
            if (changed && first && !string.IsNullOrEmpty(reigns[i].Dynasty)) Tag(string.Format(LM.Get("epub_since"), reigns[i].Dynasty), y + 3f);
            y += tall[i];
        }
        // 几处城数：头、尾与隔得够远的极值
        if (curve && points.Count > 1)
        {
            var told = new List<float>();
            y = top;
            for (int i = 0; i < reigns.Count; i++)
            {
                PlateReign reign = reigns[i];
                float h = tall[i];
                y += h;
                // 亡国时的零城不写；头一行矮的让给朝代签
                if (reign.Growth.Count == 0 || reign.Growth[reign.Growth.Count - 1].cities <= 0) continue;
                if (changed && h < 44f && (i == 0 || reigns[i - 1].Dynasty != reign.Dynasty)) continue;
                float at = y - 6f, x = X(reign.Growth[reign.Growth.Count - 1].cities);
                if (told.Any(other => Math.Abs(other - at) < 84f)) continue;
                told.Add(at);
                string count = string.Format(LM.Get("epub_n_cities"), reign.Growth[reign.Growth.Count - 1].cities);
                // 字的那一截高里线最靠左处：字写在它左边，不压线
                (float at, int cities) tip = reign.Growth[reign.Growth.Count - 1], before = reign.Growth.Count > 1 ? reign.Growth[reign.Growth.Count - 2] : tip;
                float rise = (tip.at - before.at) * h, edge = rise > 0f ? X(tip.cities) + (X(before.cities) - X(tip.cities)) * Math.Min(1f, 22f / rise) : x;
                if (Math.Min(x, edge) > axis + 72f) Text(count, Math.Min(x, edge) - 8f, at, 14f, Edge, 100f, "end", "k");
                else Text(count, x + 8f, at, 14f, Edge, 100f, "start", "k");
            }
        }
        return Close();

        void Tag(string text, float at)
        {
            float w = Math.Min(130f, Measure(text, 14f) + 14f);
            Box(520f - w, at, w, 21f, Red, "none", 1f);
            Text(text, 520f - w / 2f, at + 15.5f, 14f, Cream, w - 8f, "middle", "k");
        }
    }

    // ───────── 卷首题额 ─────────
    // 本纪每卷开头：庙号大字、名讳、第几世、国旗、在位战绩、城池消长。vertical：正文竖排的做成窄长一条，横排的做成横额
    public string Opening(PlateReign reign, int nth, string file, bool vertical)
    {
        if (reign == null) return null;
        var rows = new List<(string label, string value)>();
        if (reign.Era.Length > 0) rows.Add((LM.Get("epub_th_era"), reign.Era));
        rows.Add((LM.Get("epub_th_years"), string.Format(LM.Get("epub_years"), _number(reign.Years))));
        if (reign.Won >= 0 && reign.Won + reign.Lost > 0) rows.Add((LM.Get("epub_stat_wars"), string.Format(LM.Get("epub_wars"), _number(reign.Won), _number(Math.Max(0, reign.Lost)))));
        if (reign.Rebellions > 0) rows.Add((LM.Get("epub_stat_risings"), _number(reign.Rebellions)));
        string rank = string.Format(LM.Get("epub_nth"), reign.Dynasty, _number(nth));
        bool grown = reign.Growth.Count > 1;
        if (vertical)
        {
            // 上半照最长的一列收放
            string large = reign.Title.Length > 0 ? reign.Title : reign.Name;
            float upper = Math.Max(250f, Math.Min(392f, Math.Max(large.Length * 92f, Math.Max(Cells(reign.Name) * 37f, Cells(rank) * 21f)) + 46f));
            float bottom = upper + 28f + (reign.Flag != null ? 122f : 0f) + rows.Count * 28f + (grown ? 160f : 0f);
            Open("ti", 250f, bottom + 14f, "op up");
            Box(5f, 5f, 240f, bottom + 4f, _style.Card, Ink, 2.6f);
            Box(11f, 11f, 228f, bottom - 8f, "none", Ink, 0.8f);
            Big(large, 180f, 30f, 92f, upper - 32f, null, true);
            Line($"M122 28V{F(upper)}", "#b9a888", 0.9f);
            Down(reign.Name, 94f, 34f, 32f, Ink, upper - 40f, "k", 1.16f);
            Down(rank, 46f, 38f, 18f, Muted, upper - 44f, "k", 1.16f);
            Line($"M11 {F(upper + 16f)}H239", Ink, 1.6f);
            float y = upper + 32f;
            if (reign.Flag != null)
            {
                float w = Math.Min(150f, 104f * reign.Flag.Width / reign.Flag.Height), h = w * reign.Flag.Height / reign.Flag.Width;
                Picture(reign.Flag, 125f - w / 2f, y + (104f - h) / 2f, w, h, true);
                y += 122f;
            }
            Rows(rows, 32f, 218f, y + 14f);
            y += rows.Count * 28f;
            if (grown) Growth(reign, 32f, 218f, y + 34f, 84f);
        }
        else
        {
            Open("ti", 560f, 244f, "op");
            Box(5f, 5f, 550f, 234f, _style.Card, Ink, 2.6f);
            if (Bound) Box(11f, 11f, 538f, 222f, "none", Ink, 0.8f);
            if (_upright)
            {
                Big(reign.Title.Length > 0 ? reign.Title : reign.Name, 496f, 24f, 88f, 196f, null, true);
                Line("M440 24V220", "#b9a888", 0.9f);
                Down(reign.Name, 412f, 28f, 32f, Ink, 188f, "k", 1.16f);
                Down(rank, 374f, 32f, 17f, Muted, 184f, "k", 1.16f);
            }
            else
            {
                Text(reign.Title.Length > 0 ? reign.Title : reign.Name, 444f, 84f, 34f, Ink, 188f);
                Text(reign.Title.Length > 0 ? reign.Name : "", 444f, 122f, 21f, Red, 188f);
                Text(rank, 444f, 152f, 14f, Muted, 188f);
            }
            float left = _upright ? 224f : 218f, right = _upright ? 346f : 338f, y = 30f;
            if (reign.Flag != null)
            {
                float w = Math.Min(right - left, 78f * reign.Flag.Width / reign.Flag.Height), h = w * reign.Flag.Height / reign.Flag.Width;
                Picture(reign.Flag, (left + right) / 2f - w / 2f, y, w, h, true);
                y += 92f;
            }
            Rows(rows, left, right, y + 14f);
            if (grown) Growth(reign, 32f, 188f, 48f, 142f);
        }
        return Close();

        void Rows(List<(string label, string value)> list, float left, float right, float y)
        {
            foreach ((string label, string value) in list)
            {
                float side = Math.Min(Measure(label, 15f), (right - left) * 0.48f);
                Text(label, left, y, 15f, Red, side, "start", "k");
                Text(value, right, y, 16f, Ink, right - left - side - 6f, "end", "k");
                Line($"M{F(left)} {F(y + 7f)}H{F(right)}", Rule, 0.8f);
                y += 28f;
            }
        }

        void Growth(PlateReign item, float left, float right, float y, float tall)
        {
            Text(LM.Get("epub_growth"), (left + right) / 2f, y - 8f, 15f, Red, right - left, "middle", "k");
            int peak = Math.Max(1, item.Growth.Max(point => point.cities));
            float ground = y + tall;
            string trail = string.Join("L", item.Growth.Select(point => F(left + 6f + (right - left - 12f) * point.at) + " " + F(ground - (tall - 10f) * point.cities / peak)));
            _svg.Append($"<path d=\"M{F(left + 6f)} {F(ground)}L{trail}L{F(right - 6f)} {F(ground)}Z\" fill=\"{Ground}\" fill-opacity=\".6\"/>");
            Line("M" + trail, Red, 2.2f);
            Line($"M{F(left)} {F(ground)}H{F(right)}", Ink, 1f);
            Text(_number(item.Growth[0].cities), left + 6f, ground + 18f, 14f, Muted, 70f, "start");
            Text(_number(item.Growth[item.Growth.Count - 1].cities), right - 6f, ground + 18f, 14f, Muted, 70f, "end");
        }
    }

    // ───────── 内封 ─────────
    // 线装的是牌记(华夏黄纸、日本素纸)：上横刊年，右撰者与卷数，中行书大字书名，左藏板、印、注明 AI 撰写。整页一张图：阅读器分页时散不了
    public string TitleLeaf(string right, string count, string left, string printed, string mark, bool seal, PlateImage badge = null)
    {
        if (!Bound) return Imprint(right, count, left, printed, mark, badge);
        Open("fei", Width, Height, "fei", _style.TitlePaper);
        Box(28f, 26f, 544f, 788f, "none", Ink, 5f);
        Box(38f, 36f, 524f, 768f, "none", Ink, 1.2f);
        bool band = printed.Length > 0;
        float top = band ? 112f : 36f;
        if (band)
        {
            Line("M38 112H562", Ink, 1.2f);
            Spread(printed, 300f, 88f, 34f, 480f);
        }
        if (_upright)
        {
            Line($"M176 {F(top)}V804M424 {F(top)}V804", Ink, 1.2f);
            Big(_title, 300f, top + 34f + Math.Max(0f, 804f - top - 60f - _title.Length * 176f) * 0.2f, 176f, 804f - top - 60f, null, true);
            float used = count.Length > 0 ? 190f : 0f;
            Down(right, 493f, top + 38f, 36f, Ink, 804f - top - 80f - used, "k", 1.24f);
            if (count.Length > 0) Rise(count, 493f, 780f, 25f, "#4a3620", used - 20f, "k", 1.24f);
            float foot = 786f - (mark.Length > 0 ? 28f : 0f) - (seal ? 100f : 0f);
            Down(left, 107f, top + 38f, 36f, Ink, foot - top - 70f, "k", 1.24f);
            if (seal) _svg.Append($"<image x=\"61\" y=\"{F(foot)}\" width=\"92\" height=\"92\" xlink:href=\"seal.png\"/>");
            if (mark.Length > 0) Text(mark, 107f, 788f, 15f, "#5a4220", 120f);
        }
        else
        {
            Wrap(_title, 300f, 330f, 52f, 440f);
            Line("M210 470H390", Red, 1.6f);
            Text(right, 300f, 520f, 21f, Ink, 460f);
            Text(count, 300f, 554f, 17f, "#4a3620", 460f);
            Text(left, 300f, 720f, 19f, Ink, 460f);
            if (seal) _svg.Append("<image x=\"254\" y=\"590\" width=\"92\" height=\"92\" xlink:href=\"seal.png\"/>");
            if (mark.Length > 0) Text(mark, 300f, 762f, 14f, "#5a4220", 440f);
        }
        return Close();
    }

    // 别的文化的内封：单线框，自上而下撰者、书名、卷数、国徽、藏处与年份
    private string Imprint(string by, string count, string kept, string printed, string mark, PlateImage badge)
    {
        Open("fei", Width, Height, "fei", _style.TitlePaper);
        Box(36f, 36f, 528f, 768f, "none", Red, 2.4f);
        Text(by, 300f, 132f, 21f, Ink, 440f);
        Wrap(_title, 300f, 236f, 58f, 440f, Red);
        Text(count, 300f, 338f, 20f, Muted, 440f);
        Line("M150 372H450", Red, 1.4f);
        if (badge != null)
        {
            float h = 150f, w = h * badge.Width / badge.Height;
            Picture(badge, 300f - w / 2f, 424f, w, h, true);
        }
        Line("M150 640H450", Red, 1.4f);
        Text(kept, 300f, 690f, 22f, Ink, 440f);
        Text(printed, 300f, 724f, 18f, Red, 440f);
        Text(mark, 300f, 774f, 14f, Muted, 440f);
        return Close();
    }

    // 封面页：字形包写不出的书名(韩文等)补在图上
    public string CoverLeaf()
    {
        Open("cover", BookCover.Width / 2f, BookCover.Height / 2f, "cov", BookStyle.Hex(_style.Base));
        _svg.Append($"<image x=\"0\" y=\"0\" width=\"{F(BookCover.Width / 2f)}\" height=\"{F(BookCover.Height / 2f)}\" xlink:href=\"cover.png\"/>");
        (float x, float y, float w, float _) = BookCover.TitleRoom(_style);
        Wrap(_title, x, y + 18f, 52f, w, Bound ? Ink : BookStyle.Hex(_style.Metal));
        return Close();
    }

    // ───────── 版框 ─────────
    private void Open(string id, float width = Width, float height = Height, string style = "plate", string paper = null)
    {
        _svg = new StringBuilder($"<svg xmlns=\"http://www.w3.org/2000/svg\" xmlns:xlink=\"http://www.w3.org/1999/xlink\" viewBox=\"0 0 {F(width)} {F(height)}\" class=\"{style}\">");
        _svg.Append($"<style>.{id} .s{{font-family:{Latin}\"Songti TC\",\"Songti SC\",\"STSong\",\"SimSun\",\"Noto Serif CJK TC\",\"Noto Serif CJK SC\",\"Batang\",serif}}" +
                    $".{id} .b{{font-family:{Latin}\"Songti TC\",\"Songti SC\",\"STSong\",\"SimSun\",\"Noto Serif CJK SC\",\"Batang\",serif;font-weight:bold}}" +
                    $".{id} .k{{font-family:{Latin}\"Kaiti TC\",\"Kaiti SC\",\"STKaiti\",\"KaiTi\",\"BiauKai\",\"Noto Serif CJK SC\",\"Batang\",serif}}</style><g class=\"{id}\">");
        _letters = new BookLetters(0f, width, height);
        if (paper != null) Box(0f, 0f, width, height, paper, "none", 0f);
        else if (style == "plate") Box(0f, 0f, width, height, Leaf, "none", 0f);
    }

    // 西文界面先用西文衬线字，宋体里的西文字母不好看
    private static string Latin => OverallHelperFunc.IsEnglishLanguage() ? "Georgia,\"Times New Roman\"," : "";

    private string Close()
    {
        _svg.Append(_shifted ? "</g></g>" : "</g>");
        if (!_letters.Empty)
        {
            string file = $"letters-{++_layers}.png";
            Layers.Add((file, _letters.Start()));
            _svg.Append(_letters.Overlay(file));
        }
        string made = _svg.Append("</svg>").ToString();
        _letters = null;
        _shifted = false;
        _svg = null;
        return made;
    }

    // 没有书口的样式，正文整体右移 shift，居中在框里
    private void Frame(string section, string order, string slip, string era, float shift = 19f)
    {
        string number = order.Length > 0 ? string.Format(LM.Get("epub_plate_no"), order) : "";
        if (!Bound)
        {
            Box(28f, 28f, 544f, 784f, "none", Red, 2.4f);
            Text(_title, 46f, 52f, 14f, Muted, 250f, "start");
            Text(section, 554f, 52f, 14f, Red, 220f, "end");
            Line("M46 62H554", Rule, 1f);
            if (number.Length > 0)
            {
                float wide = Measure(number, 14f) + 20f;
                Box(300f - wide / 2f, 806f, wide, 12f, Leaf, "none", 0f);
                Text(number, 300f, 817f, 14f, Red, 120f);
            }
            _svg.Append($"<g transform=\"translate({F(shift)} 0)\">");
            _shifted = true;
            _letters.Shift = shift;
            return;
        }
        Box(22f, 22f, 556f, 796f, "none", Ink, 3.2f);
        Box(28f, 28f, 544f, 784f, "none", Ink, 0.9f);
        Line("M534 28V812M534 104H572M534 736H572", Ink, 0.9f);
        // 鱼尾(华夏)
        if (_style.Set == "huaxia") _svg.Append($"<path d=\"M534 104H572V129L553 118L534 129ZM534 736H572V711L553 722L534 711Z\" fill=\"{Ink}\"/>");
        if (_upright)
        {
            Down(_title, 553f, 36f, 18f, Ink, 62f, "k", 1.1f);
            Down(section, 553f, 146f, 17f, Ink, 200f, "s", 1.16f);
            Rise(number, 553f, 700f, 15f, Muted, 120f, "s", 1.16f);
            Down(era, 553f, 748f, 14f, Muted, 58f, "s", 1.1f);
            float size = Math.Min(24f, 150f / Math.Max(1, slip.Length)), h = slip.Length * size * 1.25f + 14f;
            Box(44f, 46f, 34f, h, Red, "none", 0f);
            Box(47f, 49f, 28f, h - 6f, "none", "#f3d9c4", 0.8f);
            Down(slip, 61f, 54f, size, Cream, 400f, "k", 1.25f);
        }
        else
        {
            _svg.Append("<g transform=\"translate(548 0) rotate(90)\">");
            _letters.Turned = true;
            _letters.Pivot = 548f;
            Text(_title, 66f, 0f, 13f, Ink, 66f);
            Text(section, 146f, 0f, 15f, Ink, 300f, "start");
            Text(number, 700f, 0f, 13f, Muted, 200f, "end");
            Text(era, 774f, 0f, 11f, Muted, 66f);
            _letters.Turned = false;
            _svg.Append("</g>");
            float w = Math.Min(220f, Measure(slip, 16f) + 24f);
            Box(44f, 40f, w, 28f, Red, "none", 0f);
            Box(47f, 43f, w - 6f, 22f, "none", "#f3d9c4", 0.8f);
            Text(slip, 44f + w / 2f, 59.5f, 16f, Cream, w - 14f);
        }
    }

    // 图题、小注、朱线
    private void Heading(string title, string note)
    {
        float x = Bound ? 296f : 281f;
        Big(title, x, 74f, 42f, 400f);
        Text(note, x, 146f, 17f, Muted, 440f);
        Line($"M{F(x - 106f)} 164H{F(x + 106f)}", Red, 1.2f);
        if (Bound) _svg.Append($"<circle cx=\"296\" cy=\"164\" r=\"3.5\" fill=\"{Red}\"/>");
    }

    // ───────── 写字 ─────────
    // 行书大字(图片)；写不出的改用字体。(x, top)：横写时是中线与字顶，竖写同
    private void Big(string text, float x, float top, float size, float limit, byte[] color = null, bool vertical = false)
    {
        text = (text ?? "").Trim();
        if (text.Length == 0) return;
        string plain = new(text.Where(character => !char.IsWhiteSpace(character)).ToArray());
        color ??= BookStyle.Rgb(Ink);
        string hex = "#" + string.Concat(color.Select(part => part.ToString("x2")));
        float fit = Math.Min(size, limit / plain.Length);
        const float dots = 2.4f;
        if (_upright && BookCover.Brush(plain, vertical, Math.Max(16, (int)Math.Round(fit * dots)), color, out int w, out int h) is { } png)
        {
            string file = $"brush-{++_brushes}.png";
            Images.Add((file, png));
            float edge = (int)Math.Round(fit * dots) / 8 / dots;
            _svg.Append($"<image x=\"{F(x - w / dots / 2f)}\" y=\"{F(top - edge + (vertical ? 0f : (size - fit) / 2f))}\" width=\"{F(w / dots)}\" height=\"{F(h / dots)}\" xlink:href=\"{file}\"><title>{BookEpub.Esc(text)}</title></image>");
        }
        else if (vertical && _upright) Down(plain, x, top, size, hex, limit, "k", 1.1f);
        else Text(text, x, top + size * 0.86f, size * 0.9f, hex, limit, "middle", Bound ? "k" : "b");
    }

    // 一行字；超过 limit 缩小，缩到底仍放不下的截断
    private void Text(string text, float x, float y, float size, string color, float limit, string anchor = "middle", string face = "s")
    {
        text = (text ?? "").Trim();
        if (text.Length == 0 || limit <= 0f) return;
        text = Fit(text, ref size, limit);
        string unseen = _letters.Write(text, x, y, size, color, anchor, limit) ? Unseen : "";
        _svg.Append($"<text x=\"{F(x)}\" y=\"{F(y)}\" font-size=\"{F(size)}\" fill=\"{color}\" text-anchor=\"{anchor}\" class=\"{face}\"{unseen}>{BookEpub.Esc(text)}</text>");
    }

    internal static string Fit(string text, ref float size, float limit)
    {
        float wide = Measure(text, size), least = Math.Min(size, Math.Max(9f, size * 0.55f));
        if (wide <= limit) return text;
        size = Math.Max(least, size * limit / wide);
        if (Measure(text, size) <= limit + 0.5f) return text;
        while (text.Length > 1 && Measure(text + "…", size) > limit) text = text.Substring(0, text.Length - 1).TrimEnd();
        return text + "…";
    }

    // 压在图上的字：先描一圈纸色再写(不用 paint-order：老阅读器不认，会只剩描边)
    private void Halo(string text, float x, float y, float size, string color)
    {
        string at = $"<text x=\"{F(x)}\" y=\"{F(y)}\" font-size=\"{F(size)}\" text-anchor=\"middle\" class=\"k\"", body = BookEpub.Esc(text);
        if (_letters.Write(text, x, y, size, color, "middle", float.MaxValue, true))
        {
            _svg.Append($"{at} fill=\"{color}\"{Unseen}>{body}</text>");
            return;
        }
        _svg.Append($"{at} fill=\"#fbf3e0\" stroke=\"#fbf3e0\" stroke-width=\"3.4\" stroke-linejoin=\"round\" aria-hidden=\"true\">{body}</text>{at} fill=\"{color}\">{body}</text>");
    }

    private static float Cells(string text) => Math.Max(0.5f, Units(text).Sum(unit => char.IsWhiteSpace(unit[0]) ? 0.5f : 1f));

    // 竖写时一格一个：两三位的数字并在一格里
    private static List<string> Units(string text)
    {
        var units = new List<string>();
        for (int i = 0; i < (text ?? "").Length;)
        {
            int n = 0;
            while (i + n < text.Length && text[i + n] is >= '0' and <= '9') n++;
            n = n is 2 or 3 ? n : 1;
            units.Add(text.Substring(i, n));
            i += n;
        }
        return units;
    }

    // 一列字自上而下逐字写(不靠阅读器支持竖排)；写不下的整列缩小
    private void Down(string text, float x, float top, float size, string color, float limit, string face = "s", float leading = 1.16f)
    {
        text = (text ?? "").Trim();
        if (text.Length == 0) return;
        size = Math.Min(size, limit / (Cells(text) * leading));
        foreach (string unit in Units(text))
        {
            bool blank = char.IsWhiteSpace(unit[0]);
            if (!blank)
            {
                float tall = unit.Length > 2 ? size * 0.7f : size;
                string unseen = _letters.Write(unit, x, top + size * 0.88f, tall, color, "middle") ? Unseen : "";
                _svg.Append($"<text x=\"{F(x)}\" y=\"{F(top + size * 0.88f)}\" font-size=\"{F(tall)}\" fill=\"{color}\" text-anchor=\"middle\" class=\"{face}\"{unseen}>{BookEpub.Esc(unit)}</text>");
            }
            top += size * leading * (blank ? 0.5f : 1f);
        }
    }

    // 同上，底边对齐
    private void Rise(string text, float x, float bottom, float size, string color, float limit, string face, float leading)
    {
        text = (text ?? "").Trim();
        if (text.Length == 0) return;
        size = Math.Min(size, limit / (Cells(text) * leading));
        Down(text, x, bottom - Cells(text) * size * leading, size, color, limit + 1f, face, leading);
    }

    // 横批：汉字拉开匀排
    private void Spread(string text, float x, float y, float size, float limit)
    {
        if (!_upright || text.Length < 2)
        {
            Text(text, x, y, size * 0.8f, Ink, limit, "middle", "k");
            return;
        }
        float step = Math.Min(size * 1.85f, limit / text.Length), start = x - step * (text.Length - 1) / 2f;
        size = Math.Min(size, step * 0.95f);
        for (int i = 0; i < text.Length; i++) Text(text[i].ToString(), start + step * i, y, size, Ink, size * 2f, "middle", "k");
    }

    // 长书名折成几行居中：西文按词，汉字对半折；中线在 y，三行以上缩小
    private void Wrap(string text, float x, float y, float size, float limit, string color = null)
    {
        List<string> lines;
        while (true)
        {
            lines = new List<string>();
            if (text.Contains(' '))
                foreach (string word in text.Split(' '))
                    if (lines.Count > 0 && Measure(lines[lines.Count - 1] + " " + word, size) <= limit) lines[lines.Count - 1] += " " + word;
                    else lines.Add(word);
            else if (Measure(text, size) > limit && Measure(text, size * 0.75f) > limit)
            {
                lines.Add(text.Substring(0, (text.Length + 1) / 2));
                lines.Add(text.Substring((text.Length + 1) / 2));
            }
            else lines.Add(text);
            if (lines.Count <= 2 || size < 30f) break;
            size *= 0.9f;
        }
        y -= (lines.Count - 1) * size * 0.6f;
        foreach (string line in lines.Take(5))
        {
            Text(line, x, y, size, color ?? Ink, limit, "middle", Bound ? "k" : "b");
            y += size * 1.2f;
        }
    }

    private static float Measure(string text, float size)
    {
        float cells = 0f;
        foreach (char character in text ?? "")
            cells += character >= 0x1100 ? 1f : char.IsWhiteSpace(character) || character is '.' or ',' or 'i' or 'l' or 'I' or '\'' ? 0.3f : char.IsUpper(character) || character is 'm' or 'w' ? 0.7f : 0.52f;
        return cells * size;
    }

    // ───────── 零碎 ─────────
    private void Box(float x, float y, float w, float h, string fill, string stroke, float width) =>
        _svg.Append($"<rect x=\"{F(x)}\" y=\"{F(y)}\" width=\"{F(w)}\" height=\"{F(h)}\" fill=\"{fill}\"" + (stroke == "none" ? "" : $" stroke=\"{stroke}\" stroke-width=\"{F(width)}\"") + "/>");

    private void Line(string path, string color, float width, string dash = null) =>
        _svg.Append($"<path d=\"{path}\" fill=\"none\" stroke=\"{color}\" stroke-width=\"{F(width)}\"" + (dash == null ? "" : $" stroke-dasharray=\"{dash}\"") + "/>");

    // 旗、徽：同一面只存一份；像素画不磨边
    private void Picture(PlateImage image, float x, float y, float w, float h, bool crisp)
    {
        if (image?.Png == null) return;
        string file = Keep(image);
        _svg.Append($"<image x=\"{F(x)}\" y=\"{F(y)}\" width=\"{F(w)}\" height=\"{F(h)}\" xlink:href=\"{file}\"" + (crisp ? " style=\"image-rendering:pixelated\"" : "") + "/>");
    }

    private static string F(float value) => value.ToString("0.#", CultureInfo.InvariantCulture);
}
