using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GeneralSystems;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;
using static EmpireCraft.Scripts.UI.Shell.LedgerParts;

namespace EmpireCraft.Scripts.UI.Shell.Pages;

// 理念坐标(总览「理念」页，参考稿 Tasks/ui-mockups/build_ideology_axes.py，用户 2026-12-21 认可)：
// 左边一张坐标图，横纵各选一根轴；右边每根轴一条，人口疏密、各党站哪、政府站哪一眼看全；「六格」把各轴两两配对一起摆出来。
// 底色按离哪个地名近分区(只看选中的两根轴)，点是人，照各人真正的理念上色。没长出的轴灰着，选不了。
// 只管画，数由 Model 给(见 IdeologyBoard.Model.cs)。
public sealed partial class IdeologyBoard
{
    // 一个党(朝中一派)在坐标上的位置；几派同一立场的并成一个
    public sealed class Mark
    {
        public PartyIdeology Creed;
        public IdeologyPoint Point;
        public Sprite Emblem;
        public string Name = "", Share = "";
        public bool Governing;
        public UnityAction Open;
    }

    public sealed class Model
    {
        public IdeologySurvey Survey;
        public string Culture;
        public bool Parties;
        public List<Mark> Marks = new();
        // 坐标图上分区写名的：流传着的，加上有人信、有党主张的(建国之初百姓里还没人信执政党那一套，也得有它的地方)
        public List<PartyIdeology> Places = new();
        public IdeologyClimate.Seat? Seat;
        public string SeatName = "";
        public IdeologyYear Past;
        public List<IdeologyPull> Pulls = new();
        public UnityAction<PartyIdeology> Open;
        // 没长出的轴等哪一项科技
        public Func<int, string> Wants = _ => "";
    }

    private const int Cell = 4;
    private static readonly Color32 Ground = ShellColors.Hex(0x1E201A), Border = ShellColors.Hex(0x161713), Cross = ShellColors.Hex(0x8C8264), Pale = ShellColors.Hex(0xFFF0C8),
        Label = ShellColors.Hex(0xE8DCC0), Well = ShellColors.Hex(0x1B1D17);

    private readonly Action _redraw;
    private int _x = -1, _y = -1;
    // 开着哪个选轴单子：0 没有、1 横、2 纵
    private int _menu;
    private bool _grid, _ancient;
    private float _acrossAt, _uprightAt, _pickWide;
    private PartyIdeology? _shown;
    private Pane _peek;

    public IdeologyBoard(Action redraw) => _redraw = redraw;

    // 各理念在坐标图上的底色：左翼红、自由派金与蓝、保守派深蓝、威权灰；诸子百家随徽章
    private static readonly Dictionary<PartyIdeology, Color32> Tones = new()
    {
        [PartyIdeology.Anarchism] = ShellColors.Hex(0x4A4A46), [PartyIdeology.Communism] = ShellColors.Hex(0x9C2A20), [PartyIdeology.Socialism] = ShellColors.Hex(0xA8452F),
        [PartyIdeology.SocialDemocracy] = ShellColors.Hex(0xB0604A), [PartyIdeology.SocialLiberalism] = ShellColors.Hex(0xC08A3A), [PartyIdeology.Libertarianism] = ShellColors.Hex(0xB0A040),
        [PartyIdeology.Capitalism] = ShellColors.Hex(0x3D6FA0), [PartyIdeology.ConservativeLiberalism] = ShellColors.Hex(0x4A78B0), [PartyIdeology.Centrism] = ShellColors.Hex(0x7A7A68),
        [PartyIdeology.Conservatism] = ShellColors.Hex(0x3D5590), [PartyIdeology.ReligiousDemocracy] = ShellColors.Hex(0x6D4A7C), [PartyIdeology.Authoritarianism] = ShellColors.Hex(0x5B5F6A),
        [PartyIdeology.Fascism] = ShellColors.Hex(0x5E4630), [PartyIdeology.Confucianism] = ShellColors.Hex(0x3D5590), [PartyIdeology.Legalism] = ShellColors.Hex(0x626A74),
        [PartyIdeology.HuangLao] = ShellColors.Hex(0x4C7A55), [PartyIdeology.Mohism] = ShellColors.Hex(0x8A7434), [PartyIdeology.Agrarianism] = ShellColors.Hex(0x8A6238),
        [PartyIdeology.Strategists] = ShellColors.Hex(0x9C3328), [PartyIdeology.Diplomatists] = ShellColors.Hex(0x4A7F86), [PartyIdeology.YinYang] = ShellColors.Hex(0x6D4A7C),
        [PartyIdeology.ImperialPower] = ShellColors.Hex(0xB08A3E), [PartyIdeology.GreatClans] = ShellColors.Hex(0x2F6A6C), [PartyIdeology.ConsortKin] = ShellColors.Hex(0xA0506A),
        [PartyIdeology.Eunuchs] = ShellColors.Hex(0x5A3F6E), [PartyIdeology.Animism] = ShellColors.Hex(0x66722E), [PartyIdeology.RoyalKin] = ShellColors.Hex(0x9A6A2A),
        [PartyIdeology.MilitaryMerit] = ShellColors.Hex(0x7E4A2A)
    };

    public static Color32 Tone(PartyIdeology ideology) => Tones.TryGetValue(ideology, out Color32 tone) ? tone : ShellColors.Neutral;

    private static string L(string key) => LM.Get(key);
    private static string F(string key, params object[] args) => string.Format(LM.Get(key), args);
    private static string Percent(float share) => share > 0f && share < 0.01f ? "<1%" : Mathf.RoundToInt(share * 100f) + "%";

    private static readonly string[] AxisIcons = { "coins", "imperial_seal", "tablet", "flag" };

    // ───────── 整页 ─────────
    public void Draw(Pane page, float top, Model model)
    {
        IdeologySurvey survey = model.Survey;
        List<int> axes = Enumerable.Range(0, IdeologyAxes.Count).Where(axis => IdeologyAxes.Unlocked(survey.Mask, axis)).ToList();
        if (!axes.Contains(_x) || !axes.Contains(_y) || _x == _y)
        {
            _x = axes.Count > 1 ? axes[0] : -1;
            _y = axes.Count > 1 ? axes[1] : -1;
            _menu = 0;
        }
        if (axes.Count < 3) _grid = false;
        _ancient = survey.Ancient;
        _peek = null;
        _shown = null;
        float y = page.Kpis(top, Figures(model)), height = page.H - y - 22f;
        if (_grid)
        {
            DrawGrid(page, y, height, model, axes);
            page.Hint(L("ideology_grid_hint"));
        }
        else
        {
            const float left = 520f;
            DrawMap(page, y, left, height, model, axes);
            DrawAxes(page, left + Gap, y, page.W - left - Gap, height, model, axes);
            page.Hint(axes.Count < 2 ? L("ideology_board_empty") : L(model.Parties ? "ideology_board_hint" : "ideology_board_hint_factions"));
        }
        if (_menu != 0) DrawMenu(page, y, model, axes);
    }

    private void Change(Action change)
    {
        change();
        _redraw();
    }

    // 选了另一头正用着的轴：两头对调
    private void Pick(bool across, int axis) => Change(() =>
    {
        if (across)
        {
            if (axis == _y) _y = _x;
            _x = axis;
        }
        else
        {
            if (axis == _x) _x = _y;
            _y = axis;
        }
        _menu = 0;
    });

    // ───────── 页首四个数 ─────────
    private Kpi[] Figures(Model model)
    {
        IdeologySurvey survey = model.Survey;
        PartyIdeology leading = survey.Leading;
        IdeologyPoint seat = model.Seat?.Point ?? default;
        (PartyIdeology a, PartyIdeology b)? camps = survey.Division == 0 ? null : survey.Camps();
        (int axis, float change)? drift = model.Past == null ? null : survey.Drift(IdeologyPoint.From(model.Past.axes));
        // 十年里走的那一头，眼下哪股劲也往那头拉，就写它
        string cause = "";
        if (drift.HasValue)
            foreach (IdeologyPull pull in model.Pulls)
                if (pull.Axis == drift.Value.axis && pull.Positive == drift.Value.change > 0f)
                {
                    cause = Fit(PullText(pull, model), PullText(pull, model, true));
                    break;
                }
        return new[]
        {
            K(ShellArt.Emblem(leading, model.Culture), L("ideology_kpi_leading"), Name(leading, model), ShellColors.Gold, F("ideology_people_share", Percent(survey.Share(leading))), true, null,
                () => model.Open?.Invoke(leading)),
            K("seal", L(survey.Ancient ? "ideology_kpi_court" : "ideology_kpi_government"), model.Seat.HasValue ? model.SeatName : "—", null,
                model.Seat.HasValue ? Fit(IdeologyAxes.Describe(seat, survey.Mask, survey.Ancient), IdeologyAxes.Describe(seat, survey.Mask, survey.Ancient, 2, true)) : "", false, L(survey.Ancient ? "ideology_kpi_court_tip" : "ideology_kpi_government_tip")),
            K("scales", L("ideology_kpi_division"), L("ideology_division_" + survey.Division), survey.Division == 0 ? ShellColors.Green : survey.Division == 1 ? ShellColors.Orange : ShellColors.Red,
                camps.HasValue ? F("ideology_division_camps", Short(camps.Value.a, model), Short(camps.Value.b, model)) : L(survey.Division == 0 ? "ideology_division_close" : "ideology_division_mixed"),
                false, L("ideology_kpi_division_tip")),
            K("stock_chart", L("ideology_kpi_drift"), model.Past == null ? "—" : drift.HasValue ? Way(drift.Value.axis, drift.Value.change > 0f, survey.Ancient) : L("ideology_drift_still"),
                drift.HasValue ? ShellColors.Cyan : null, model.Past == null ? L("ideology_drift_short") : cause, false, L("ideology_kpi_drift_tip"))
        };
    }

    // 页首小字放不下就用短的
    private static string Fit(string text, string brief) => Pane.TextWidth(text, 13f) > 164f ? brief : text;

    // 往哪头：箭头照坐标图上的方向，没上图的轴照轴条左右
    private string Way(int axis, bool positive, bool ancient) =>
        (axis == _y ? positive ? "↑ " : "↓ " : positive ? "→ " : "← ") + IdeologyAxes.EndName(axis, positive, ancient);

    private static string Name(PartyIdeology ideology, Model model) => PartySystem.GetIdeologyName(ideology, model.Culture);

    // 坐标图上写短名(近代那些带「主义」的太长)
    private static string Short(PartyIdeology ideology, Model model)
    {
        string key = "ideology_place_" + ideology;
        return LM.Has(key) ? LM.Get(key) : Name(ideology, model);
    }

    // ───────── 坐标图 ─────────
    private void DrawMap(Pane page, float y, float width, float height, Model model, List<int> axes)
    {
        IdeologySurvey survey = model.Survey;
        if (axes.Count < 2)
        {
            page.Card(0f, y, width, height, L("ideology_card_where"), "compass").Empty("compass", L("ideology_board_empty"));
            return;
        }
        Pane card = page.TagCard(0f, y, width, height, L("ideology_card_where"), "compass", LeanTag(_x, survey), LeanTag(_y, survey));
        DrawSelector(card, axes);
        string low = IdeologyAxes.EndName(_x, false, survey.Ancient), high = IdeologyAxes.EndName(_x, true, survey.Ancient);
        float side = Mathf.Max(38f, Mathf.Max(Pane.TextWidth(low, 13f), Pane.TextWidth(high, 13f)) + 8f), room = card.H - 36f;
        float size = Mathf.Floor(Mathf.Min(card.W - 2f * side, room - 40f) / Cell) * Cell;
        float left = (card.W - size) / 2f, up = 36f + (room - size) / 2f;
        Pane over = Paint(card, left, up, size, model, _x, _y, 3);
        card.Text(IdeologyAxes.EndName(_y, true, survey.Ancient), left, up - 20f, size, 18f, ShellColors.Muted, 13f, TextAnchor.MiddleCenter);
        card.Text(IdeologyAxes.EndName(_y, false, survey.Ancient), left, up + size + 2f, size, 18f, ShellColors.Muted, 13f, TextAnchor.MiddleCenter);
        card.Text(low, left - side, up + size / 2f - 9f, side - 6f, 18f, ShellColors.Muted, 13f, TextAnchor.MiddleRight);
        card.Text(high, left + size + 6f, up + size / 2f - 9f, side - 6f, 18f, ShellColors.Muted, 13f);

        List<Mark> marks = Shown(model);
        Vector2[] spots = Apart(marks.Select(mark => Spot(mark.Point, _x, _y, size)).ToArray(), 30f, size);
        int cells = Mathf.RoundToInt(size / Cell);
        int[] own = Regions(model.Places, _x, _y, cells);
        DrawLabels(over, size, model, own, cells, _x, _y, spots);
        // 分区的指与点压在字上、党徽下：指着党徽出党的说明，指着别处出这一片的
        PlotInput.Attach(over.Sub(0f, 0f, size, size, "Regions"), (px, py) =>
        {
            int column = Mathf.FloorToInt(px * cells), row = Mathf.FloorToInt(py * cells);
            return column < 0 || row < 0 || column >= cells || row >= cells ? null : (object)model.Places[own[row * cells + column]];
        }, spot =>
        {
            // 手机上没有悬停，点了才出(见下)，挪开不收
            if (!TallLayout.On) Peek(page, spot as PartyIdeology?, left + Pane.CardPadX, y + 45f + up, size, model);
        }, spot =>
        {
            var place = (PartyIdeology)spot;
            if (TallLayout.On && _shown != place) Peek(page, place, left + Pane.CardPadX, y + 45f + up, size, model);
            else model.Open?.Invoke(place);
        });
        for (int i = 0; i < marks.Count; i++) DrawMark(over, spots[i], marks[i], 28f, true);
    }

    // 某一头写成签：偏得明显的金底
    private static (string text, Color32 tone) LeanTag(int axis, IdeologySurvey survey) =>
        (IdeologyAxes.Lean(axis, survey.Mean[axis], survey.Ancient), Mathf.Abs(survey.Mean[axis]) >= IdeologyAxes.LeanFrom ? TagGold : TagPlain);

    // 各党，加上没有哪个党能代表的朝廷(独尊的那一家、君主本人)
    private static List<Mark> Shown(Model model)
    {
        List<Mark> marks = model.Marks.ToList();
        if (model.Seat is { } seat && !marks.Any(mark => mark.Governing))
            marks.Add(new Mark { Creed = seat.Creed, Point = seat.Point, Emblem = ShellArt.Icon("seal"), Name = model.SeatName, Governing = true });
        return marks;
    }

    private static Vector2 Spot(IdeologyPoint point, int x, int y, float size) => new((point[x] + 100f) / 200f * size, (100f - point[y]) / 200f * size);

    // 挨得太近的互相推开，别叠在一起；推不出框
    private static Vector2[] Apart(Vector2[] spots, float gap, float size)
    {
        float edge = gap / 2f;
        for (int round = 0; round < 60; round++)
        {
            bool moved = false;
            for (int i = 0; i < spots.Length; i++)
                for (int j = i + 1; j < spots.Length; j++)
                {
                    Vector2 way = spots[j] - spots[i];
                    float far = way.magnitude;
                    if (far >= gap - 0.5f) continue;
                    if (far < 0.01f) way = new Vector2(Mathf.Cos(i * 2.4f + j), Mathf.Sin(i * 2.4f + j));
                    else way /= far;
                    spots[i] -= way * (gap - far) / 2f;
                    spots[j] += way * (gap - far) / 2f;
                    moved = true;
                }
            for (int i = 0; i < spots.Length; i++) spots[i] = new Vector2(Mathf.Clamp(spots[i].x, edge, size - edge), Mathf.Clamp(spots[i].y, edge, size - edge));
            if (!moved) break;
        }
        return spots;
    }

    // 每一格离哪个地名近：只看这两根轴
    private static int[] Regions(IReadOnlyList<PartyIdeology> places, int x, int y, int cells)
    {
        var own = new int[cells * cells];
        for (int row = 0; row < cells; row++)
            for (int column = 0; column < cells; column++)
            {
                float across = -100f + 200f * (column + 0.5f) / cells, upright = 100f - 200f * (row + 0.5f) / cells, least = float.MaxValue;
                for (int i = 0; i < places.Count; i++)
                {
                    IdeologyPoint anchor = IdeologyAxes.Anchor(places[i]);
                    float far = (anchor[x] - across) * (anchor[x] - across) + (anchor[y] - upright) * (anchor[y] - upright);
                    if (far >= least) continue;
                    least = far;
                    own[row * cells + column] = i;
                }
            }
        return own;
    }

    // 像素坐标图：分区底色、界线、正中十字、人
    private static Pane Paint(Pane card, float left, float up, float size, Model model, int x, int y, int dot)
    {
        IdeologySurvey survey = model.Survey;
        int side = Mathf.RoundToInt(size), cells = side / Cell;
        var canvas = new SceneCanvas(2f * side, 2f * side, Ground);
        if (model.Places.Count > 0)
        {
            int[] own = Regions(model.Places, x, y, cells);
            Color32[] tones = model.Places.Select(place => Color32.Lerp(Ground, Tone(place), 0.3f)).ToArray();
            for (int row = 0; row < cells; row++)
                for (int column = 0; column < cells; column++)
                {
                    int here = own[row * cells + column];
                    bool edge = column + 1 < cells && own[row * cells + column + 1] != here || row + 1 < cells && own[(row + 1) * cells + column] != here;
                    Color32 tone = edge ? Border : tones[here];
                    if (column == cells / 2 || row == cells / 2) tone = Color32.Lerp(tone, Cross, 0.45f);
                    canvas.Box(column * Cell, row * Cell, column * Cell + Cell - 1, row * Cell + Cell - 1, tone);
                }
        }
        foreach ((IdeologyPoint point, PartyIdeology label) in survey.Dots)
        {
            Vector2 at = Spot(point, x, y, side - 1);
            Color32 ink = ShellColors.Alpha(Color32.Lerp(Tone(label), Pale, 0.35f), 0.92f);
            int px = Mathf.RoundToInt(at.x) - dot / 2, py = Mathf.RoundToInt(at.y) - dot / 2;
            canvas.Box(px, py, px + dot - 1, py + dot - 1, ink);
        }
        return canvas.Place(card, left, up, size, size);
    }

    // 地名：写在自己那一片里，让开党徽和别的地名；摆不下的不写(指着看得到)
    private static void DrawLabels(Pane over, float size, Model model, int[] own, int cells, int x, int y, Vector2[] marks)
    {
        const float tall = 17f;
        List<PartyIdeology> places = model.Places;
        var taken = new List<Rect>();
        foreach (Vector2 mark in marks) taken.Add(new Rect(mark.x - 16f, mark.y - 16f, 32f, 32f));
        foreach (int index in Enumerable.Range(0, places.Count).OrderByDescending(index => model.Survey.Share(places[index])).ThenBy(index => index))
        {
            string text = Short(places[index], model);
            float wide = Pane.TextWidth(text, 13f) + 4f;
            Vector2 anchor = Spot(IdeologyAxes.Anchor(places[index]), x, y, size);
            Rect? best = null;
            float least = float.MaxValue;
            // 在这一片的格子里挑离地名本身最近、又谁也不压的一处
            for (int row = 1; row < cells - 1; row += 2)
                for (int column = 1; column < cells - 1; column += 2)
                {
                    if (own[row * cells + column] != index) continue;
                    var middle = new Vector2(Mathf.Clamp((column + 0.5f) * Cell, wide / 2f + 3f, size - wide / 2f - 3f), Mathf.Clamp((row + 0.5f) * Cell, tall / 2f + 3f, size - tall / 2f - 3f));
                    float far = (middle - anchor).sqrMagnitude;
                    if (far >= least) continue;
                    var box = new Rect(middle.x - wide / 2f, middle.y - tall / 2f, wide, tall);
                    if (taken.Any(other => other.Overlaps(box))) continue;
                    least = far;
                    best = box;
                }
            if (!best.HasValue) continue;
            taken.Add(best.Value);
            // 字底下垫一层暗的，人再密也看得清
            over.Fill(best.Value.x - 2f, best.Value.y, wide + 4f, tall, ShellColors.Alpha(ShellColors.Edge, 0.55f));
            over.Text(text, best.Value.x, best.Value.y, wide, tall, Label, 13f, TextAnchor.MiddleCenter);
        }
    }

    // 一个党徽；执政的(朝廷)外面一道金框
    private static void DrawMark(Pane over, Vector2 spot, Mark mark, float size, bool live)
    {
        float half = size / 2f + 4f;
        Pane box = over.Sub(spot.x - half, spot.y - half, 2f * half, 2f * half, "Mark");
        if (mark.Governing)
        {
            box.Fill(0f, 0f, 2f * half, 2f * half, ShellColors.Edge);
            box.Fill(1f, 1f, 2f * half - 2f, 2f * half - 2f, ShellColors.Gold);
            box.Fill(3f, 3f, 2f * half - 6f, 2f * half - 6f, ShellColors.CellOn);
        }
        box.Picture(mark.Emblem, 4f, 4f, size, size);
        if (live) box.Hit(0f, 0f, 2f * half, 2f * half, mark.Open, mark.Name, mark.Share);
    }

    // ───────── 选轴 ─────────
    private static string Ends(int axis, bool ancient) => IdeologyAxes.EndName(axis, false, ancient) + "·" + IdeologyAxes.EndName(axis, true, ancient);

    private void DrawSelector(Pane card, List<int> axes)
    {
        float chips = 0f;
        if (axes.Count > 2)
            chips = card.Choice(card.W, 0f, (L("ideology_view_pair"), !_grid, () => Change(() => _grid = false)),
                (L(axes.Count > 3 ? "ideology_view_six" : "ideology_view_three"), _grid, () => Change(() =>
                {
                    _grid = true;
                    _menu = 0;
                })));
        if (_grid) return;
        string across = L("ideology_across"), upright = L("ideology_upright");
        float first = Pane.TextWidth(across, 13f) + 6f, second = Pane.TextWidth(upright, 13f) + 6f;
        float room = (card.W - chips - first - second - 22f) / 2f;
        _pickWide = Mathf.Min(room, Mathf.Max(Pane.TextWidth(Ends(_x, _ancient), 14f), Pane.TextWidth(Ends(_y, _ancient), 14f)) + 60f);
        _acrossAt = first;
        _uprightAt = first + _pickWide + 10f + second;
        card.Text(across, 0f, 0f, first, 30f, ShellColors.Muted, 13f);
        DrawPick(card, _acrossAt, _x, 1);
        card.Text(upright, _uprightAt - second, 0f, second, 30f, ShellColors.Muted, 13f);
        DrawPick(card, _uprightAt, _y, 2);
    }

    private void DrawPick(Pane card, float x, int axis, int menu)
    {
        Pane box = card.Cell(x, 0f, _pickWide, 30f, true);
        box.Icon(AxisIcons[axis], 6f, 3f, 24f);
        string ends = Ends(axis, _ancient);
        // 两头的叫法写不下(外文)就写轴名
        box.Text(Pane.TextWidth(ends, 14f) > _pickWide - 56f ? AxisName(axis) : ends, 34f, 0f, _pickWide - 54f, 30f, ShellColors.Text, 14f);
        box.Text("▾", _pickWide - 20f, 0f, 16f, 30f, ShellColors.Gold, 14f, TextAnchor.MiddleCenter);
        box.Hit(0f, 0f, _pickWide, 30f, () => Change(() => _menu = _menu == menu ? 0 : menu), AxisName(axis));
    }

    public static string AxisName(int axis) => L("ideology_axis_" + IdeologyAxes.AxisId(axis));

    // 单子开在页面最上层；点别处收起
    private void DrawMenu(Pane page, float y, Model model, List<int> axes)
    {
        const float row = 32f;
        page.Hit(0f, 0f, page.W, page.H, () => Change(() => _menu = 0));
        float wide = Mathf.Max(_pickWide, Enumerable.Range(0, IdeologyAxes.Count).Max(axis => Pane.TextWidth(Ends(axis, _ancient), 14f)) + 72f);
        Pane list = page.Floating(Pane.CardPadX + (_menu == 1 ? _acrossAt : _uprightAt), y + 45f + 32f, wide, IdeologyAxes.Count * row + 12f, true);
        bool across = _menu == 1;
        for (int axis = 0; axis < IdeologyAxes.Count; axis++)
        {
            int picked = axis;
            float at = 6f + axis * row;
            bool open = axes.Contains(axis), on = axis == (across ? _x : _y);
            if (on) list.Fill(6f, at, wide - 12f, row, ShellColors.CellOn);
            list.Icon(AxisIcons[axis], 12f, at + 4f, 24f, !open);
            list.Text(Ends(axis, _ancient), 42f, at, wide - 72f, row, on ? ShellColors.Gold : open ? ShellColors.Text : ShellColors.Locked, 14f);
            if (!open) list.Icon("lock", wide - 32f, at + 6f, 20f);
            list.Hit(6f, at, wide - 12f, row, open ? () => Pick(across, picked) : null, AxisName(axis), open ? null : F("ideology_axis_locked", model.Wants(axis)));
        }
    }

    // ───────── 单轴条 ─────────
    private void DrawAxes(Pane page, float x, float y, float width, float height, Model model, List<int> axes)
    {
        const float open = 94f, shut = 64f, gap = 4f;
        IdeologySurvey survey = model.Survey;
        Pane card = page.TagCard(x, y, width, height, L("ideology_axes_" + axes.Count), "list_rows",
            (axes.Count < IdeologyAxes.Count ? F("ideology_axes_shut", IdeologyAxes.Count - axes.Count) : null, TagPlain));
        float at = 0f;
        foreach (int axis in axes)
        {
            DrawStrip(card.Cell(0f, at, card.W, open, axis == _x || axis == _y), axis, model, axes.Count > 1);
            at += open + gap;
        }
        for (int axis = 0; axis < IdeologyAxes.Count; axis++)
        {
            if (axes.Contains(axis)) continue;
            Pane cell = card.Cell(0f, at, card.W, shut);
            cell.Icon(AxisIcons[axis], 8f, 4f, 24f, true);
            cell.Text(IdeologyAxes.EndName(axis, false, survey.Ancient) + " ↔ " + IdeologyAxes.EndName(axis, true, survey.Ancient), 38f, 3f, cell.W - 80f, 26f, ShellColors.Locked, 15f);
            cell.Icon("lock", cell.W - 32f, 6f, 20f);
            cell.Fill(8f, 32f, cell.W - 16f, 24f, Well);
            cell.Text(F("ideology_axis_locked", model.Wants(axis)), 8f, 32f, cell.W - 16f, 24f, ShellColors.Muted, 13f, TextAnchor.MiddleCenter);
            at += shut + gap;
        }
        at += DrawLegend(card, at, model) + 4f;
        DrawPulls(card, at, card.H - at, model);
    }

    private void DrawStrip(Pane cell, int axis, Model model, bool pick)
    {
        const float wide = 10f, tall = 32f, floor = 84f;
        IdeologySurvey survey = model.Survey;
        string low = IdeologyAxes.EndName(axis, false, survey.Ancient), high = IdeologyAxes.EndName(axis, true, survey.Ancient);
        float span = IdeologySurvey.Bins * wide, left = Mathf.Floor((cell.W - span) / 2f);
        cell.Icon(AxisIcons[axis], 8f, 3f, 24f);
        cell.Text(low, 38f, 2f, 200f, 26f, ShellColors.Text, 15f);
        float next = 38f + Pane.TextWidth(low, 15f) + 6f;
        cell.Text("↔", next, 2f, 20f, 26f, ShellColors.Muted, 15f);
        cell.Text(high, next + 22f, 2f, 200f, 26f, ShellColors.Text, 15f);
        (float few, float middle, float many) = survey.Sides(axis);
        cell.Hit(0f, 0f, cell.W, cell.H, null, AxisName(axis) + LM.Get("punct_colon") + IdeologyAxes.Lean(axis, survey.Mean[axis], survey.Ancient),
            $"{low} {Percent(few)} · {L("ideology_axis_between")} {Percent(middle)} · {high} {Percent(many)}");
        if (pick)
        {
            float right = cell.W - 8f;
            foreach ((string mark, bool across, bool on) in new[] { ("Y", false, axis == _y), ("X", true, axis == _x) })
            {
                float tag = Pane.TextWidth(mark, 13f) + 14f;
                right -= tag;
                cell.Tag(right, 5f, mark, on ? TagGold : TagPlain);
                cell.Hit(right - 3f, 0f, tag + 6f, 30f, on ? null : () => Pick(across, axis), L(across ? "ideology_axis_as_x" : "ideology_axis_as_y"));
                right -= 6f;
            }
        }
        // 民众疏密：一段一根柱，颜色是那一段里最多的理念
        cell.Fill(left - 2f, floor - tall - 2f, span + 4f, tall + 4f, ShellColors.CardEdge);
        cell.Fill(left, floor - tall, span, tall, Well);
        int most = Mathf.Max(1, survey.Counts[axis]?.Max() ?? 1);
        for (int bin = 0; bin < IdeologySurvey.Bins; bin++)
        {
            int count = survey.Counts[axis]?[bin] ?? 0;
            if (count <= 0) continue;
            float rise = Mathf.Max(1f, Mathf.Round(count / (float)most * (tall - 4f)));
            cell.Fill(left + bin * wide, floor - rise, wide - 2f, rise, Color32.Lerp(Tone(survey.Tones[axis][bin]), Pale, 0.22f));
        }
        cell.Fill(left + span / 2f - 1f, floor - tall, 2f, tall, ShellColors.Hex(0x6E6854));
        // 各党排在柱子上头，挨得近的往两边让；底下一小道是它真正站的地方
        List<Mark> marks = model.Marks.OrderBy(mark => mark.Point[axis]).ToList();
        Vector2[] spots = Apart(marks.Select(mark => new Vector2((mark.Point[axis] + 100f) / 200f * span, 0f)).ToArray(), 20f, span);
        if (model.Seat is { } seat)
        {
            float at = left + (seat.Point[axis] + 100f) / 200f * span;
            cell.Fill(Mathf.Clamp(at - 2.5f, left, left + span - 5f), floor - tall - 6f, 5f, tall + 8f, ShellColors.Edge);
            cell.Fill(Mathf.Clamp(at - 1.5f, left + 1f, left + span - 4f), floor - tall - 5f, 3f, tall + 6f, ShellColors.Gold);
        }
        for (int i = 0; i < marks.Count; i++)
        {
            cell.Fill(left + (marks[i].Point[axis] + 100f) / 200f * span - 1f, floor - tall, 2f, 4f, ShellColors.Cream);
            cell.Picture(marks[i].Emblem, left + spots[i].x - 9f, floor - tall - 20f, 18f, 18f);
            cell.Hit(left + spots[i].x - 9f, floor - tall - 20f, 18f, 18f, marks[i].Open, marks[i].Name, IdeologyAxes.Lean(axis, marks[i].Point[axis], survey.Ancient));
        }
    }

    private static float DrawLegend(Pane card, float y, Model model)
    {
        float x = 0f;
        if (model.Marks.Count > 0)
        {
            card.Picture(model.Marks[0].Emblem, x, y + 1f, 18f, 18f);
            string parties = L(model.Parties ? "ideology_legend_parties" : "ideology_legend_factions");
            float wide = Pane.TextWidth(parties, 13f) + 4f;
            card.Text(parties, x + 23f, y, wide, 20f, ShellColors.Muted, 13f);
            x += 23f + wide + 12f;
        }
        foreach ((string key, Color32 color, bool on) in new[]
                 {
                     (model.Survey.Ancient ? "ideology_legend_court" : "ideology_legend_government", ShellColors.Gold, model.Seat.HasValue), ("ideology_legend_people", ShellColors.Hex(0x8A8470), true)
                 })
        {
            if (!on) continue;
            float wide = Pane.TextWidth(L(key), 13f) + 4f;
            card.Fill(x + 3f, y + 3f, 4f, 14f, color);
            card.Text(L(key), x + 13f, y, wide, 20f, ShellColors.Muted, 13f);
            x += 13f + wide + 12f;
        }
        return 20f;
    }

    // ───────── 这几年往哪拉 ─────────
    private void DrawPulls(Pane card, float y, float height, Model model)
    {
        int rows = Mathf.Min(model.Pulls.Count, Mathf.FloorToInt((height - 20f - 6f) / RowHeight));
        if (height < 46f) return;
        card.Text(L("ideology_pulls_title"), 0f, y, card.W, 18f, ShellColors.Muted, 13f);
        if (rows <= 0)
        {
            card.Text(L("ideology_pulls_none"), 0f, y + 20f, card.W, 22f, ShellColors.Text, 14f);
            return;
        }
        card.Block(0f, y + 20f, card.W, model.Pulls.Take(rows).Select(pull =>
        {
            Sprite icon = pull.Ideology.HasValue ? ShellArt.Emblem(pull.Ideology.Value, model.Culture) : ShellArt.Icon(pull.Kind switch
            {
                IdeologyPullKind.Prosperity => "market", IdeologyPullKind.Industry => "factory", IdeologyPullKind.Landless => "farmland", IdeologyPullKind.Settled => "wheat",
                IdeologyPullKind.Mood => MoodIcon(pull.Mood),
                _ => IssueArt.Icon(pull.Class)
            });
            return R(icon, PullText(pull, model), Way(pull.Axis, pull.Positive, model.Survey.Ancient), pull.Kind switch
            {
                IdeologyPullKind.School or IdeologyPullKind.Orthodox => ShellColors.Gold, IdeologyPullKind.Prosperity or IdeologyPullKind.Settled => ShellColors.Green,
                IdeologyPullKind.Landless or IdeologyPullKind.Class => ShellColors.Orange, IdeologyPullKind.Mood => ShellColors.Red, _ => ShellColors.Cyan
            }, L(PullKey(pull) + "_tip"));
        }).ToList());
    }

    private static string PullKey(IdeologyPull pull) => "ideology_pull_" + pull.Kind.ToString().ToLowerInvariant() + (pull.Kind == IdeologyPullKind.Mood ? "_" + pull.Mood : "");

    private static string MoodIcon(string mood) => mood switch
    {
        IdeologyMoodSystem.War => "swords", IdeologyMoodSystem.Weary => "whiteflag", IdeologyMoodSystem.Defeat => "broken_chain", IdeologyMoodSystem.Triumph => "banners",
        IdeologyMoodSystem.Invaded => "shield", IdeologyMoodSystem.Slump => "money_bag", IdeologyMoodSystem.Boom => "ingots", IdeologyMoodSystem.Peace => "sun",
        IdeologyMoodSystem.Oppression => "lock", IdeologyMoodSystem.Unrest => "fire", IdeologyMoodSystem.Gap => "scales", _ => "water_wheel"
    };

    private static string PullText(IdeologyPull pull, Model model, bool brief = false)
    {
        string key = PullKey(pull);
        return pull.Ideology.HasValue ? F(key, brief ? Short(pull.Ideology.Value, model) : Name(pull.Ideology.Value, model)) : pull.Kind == IdeologyPullKind.Class ? F(key, pull.Class.ToTranslate()) : L(key);
    }

    // ───────── 六格 ─────────
    private void DrawGrid(Pane page, float y, float height, Model model, List<int> axes)
    {
        const float gap = 6f;
        bool ancient = model.Survey.Ancient;
        var pairs = new List<(int x, int y)>();
        for (int i = 0; i < axes.Count; i++)
            for (int j = i + 1; j < axes.Count; j++) pairs.Add((axes[i], axes[j]));
        Pane card = page.TagCard(0f, y, page.W, height, L(pairs.Count > 3 ? "ideology_grid_six" : "ideology_grid_three"), "compass", (L("ideology_grid_tag"), TagCyan));
        DrawSelector(card, axes);
        int lines = Mathf.CeilToInt(pairs.Count / 3f);
        float wide = (card.W - 2f * gap) / 3f, tall = Mathf.Min(248f, (card.H - 36f - gap * (lines - 1)) / lines), top = 36f + (card.H - 36f - lines * tall - gap * (lines - 1)) / 2f;
        // 两边留得下轴名
        float ends = axes.Max(axis => Mathf.Max(Pane.TextWidth(IdeologyAxes.EndName(axis, false, ancient), 13f), Pane.TextWidth(IdeologyAxes.EndName(axis, true, ancient), 13f)));
        float size = Mathf.Min(200f, Mathf.Floor((wide - 2f * ends - 20f) / Cell) * Cell);
        List<Mark> marks = Shown(model);
        for (int i = 0; i < pairs.Count; i++)
        {
            (int x, int up) = pairs[i];
            bool on = x == _x && up == _y || x == _y && up == _x;
            Pane tile = card.Cell(i % 3 * (wide + gap), top + i / 3 * (tall + gap), wide, tall, on);
            float left = (wide - size) / 2f, at = (tall - size - 20f) / 2f;
            Pane over = Paint(tile, left, at, size, model, x, up, 2);
            Vector2[] spots = Apart(marks.Select(mark => Spot(mark.Point, x, up, size)).ToArray(), 21f, size);
            for (int j = 0; j < marks.Count; j++) DrawMark(over, spots[j], marks[j], 18f, false);
            tile.Text(IdeologyAxes.EndName(x, false, ancient), 2f, at + size / 2f - 9f, left - 8f, 18f, ShellColors.Muted, 13f, TextAnchor.MiddleRight);
            tile.Text(IdeologyAxes.EndName(x, true, ancient), left + size + 6f, at + size / 2f - 9f, left - 8f, 18f, ShellColors.Muted, 13f);
            string title = Ends(x, ancient) + " × " + Ends(up, ancient);
            tile.Text(Pane.TextWidth(title, 13f) > wide - 8f ? AxisName(x) + " × " + AxisName(up) : title, 4f, at + size + 2f, wide - 8f, 20f, on ? ShellColors.Gold : ShellColors.Muted, 13f,
                TextAnchor.MiddleCenter);
            tile.Hit(0f, 0f, wide, tall, () => Change(() =>
            {
                _x = x;
                _y = up;
                _grid = false;
            }), title, L("ideology_grid_open"));
        }
    }

    // ───────── 指着一片 ─────────
    // 叫什么、几成民众、哪些党在这里、十年里多了少了、哪些人多；left、up 是坐标图在页面上的位置
    private void Peek(Pane page, PartyIdeology? place, float left, float up, float size, Model model)
    {
        if (_peek != null && _peek.Rect != null) UnityEngine.Object.Destroy(_peek.Object);
        _peek = null;
        _shown = place;
        if (!place.HasValue) return;
        PartyIdeology here = place.Value;
        IdeologySurvey survey = model.Survey;
        List<Mark> marks = model.Marks.Where(mark => mark.Creed == here).ToList();
        var rows = new List<Row> { R("people", L("ideology_region_people"), Percent(survey.Share(here))) };
        rows.AddRange(marks.Take(3).Select(mark => R(mark.Emblem, mark.Name, mark.Share)));
        if (model.Past != null)
        {
            float before = model.Past.shares != null && model.Past.shares.TryGetValue(here.ToString(), out float share) ? share : 0f;
            int change = Mathf.RoundToInt((survey.Share(here) - before) * 100f);
            rows.Add(R("stock_chart", L("ideology_region_decade"), change == 0 ? L("ideology_drift_still") : $"{change:+0;-0}%", change > 0 ? ShellColors.Green : change < 0 ? ShellColors.Red : ShellColors.Muted));
        }
        string crowd = survey.Crowded.TryGetValue(here, out List<SocialClass> classes) && classes.Count > 0
            ? F("ideology_region_classes", string.Join(LM.Get("list_separator"), classes.Select(social => social.ToTranslate()))) : "";
        string name = Name(here, model);
        float width = Mathf.Clamp(Mathf.Max(Pane.TextWidth(name) + 60f, Pane.TextWidth(crowd, 13f) + 28f, marks.Take(3).Select(mark => Pane.TextWidth(mark.Name + mark.Share) + 86f).DefaultIfEmpty(0f).Max()), 210f, 300f), height = 50f + BlockHeight(rows.Count) + (crowd.Length > 0 ? 24f : 0f) + 10f;
        Vector2 at = Spot(IdeologyAxes.Anchor(here), _x, _y, size);
        // 摆在这一片的右边，右边不够摆左边
        float x = left + at.x + 40f;
        if (at.x > size * 0.55f) x = left + at.x - 40f - width;
        Pane tip = page.Floating(Mathf.Clamp(x, 4f, page.W - width - 4f), Mathf.Clamp(up + at.y - height / 2f, 4f, page.H - height - 4f), width, height);
        tip.Picture(ShellArt.Emblem(here, model.Culture), 12f, 12f, 28f, 28f);
        tip.Text(name, 48f, 12f, width - 60f, 28f, ShellColors.Gold);
        tip.Block(12f, 46f, width - 24f, rows);
        if (crowd.Length > 0) tip.Text(crowd, 12f, 46f + BlockHeight(rows.Count) + 4f, width - 24f, 20f, ShellColors.Muted, 13f);
        _peek = tip;
    }
}
