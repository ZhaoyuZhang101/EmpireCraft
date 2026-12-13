using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GeneralSystems;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace EmpireCraft.Scripts.UI.Shell;

// 元老院议事厅的席位：扇形阶梯上一格一席，前排按原著分组一片一片坐，后排是没有分组的。
// 底图是 ui/shell/hall_senate(Tools/IconForge/shell_forge.py 的 senate，圆心、排距、过道两边一致)，坐标是底图像素(界面上放大一倍)
public sealed class SenateChart
{
    public const int Width = 330, Height = 236;
    private const float CentreX = 165f, CentreY = 74f, FirstRow = 58f, RowStep = 9.4f, AisleHalf = 5.6f;
    private const int Rows = 11;
    private const float From = 7f * Mathf.Deg2Rad, To = 173f * Mathf.Deg2Rad;
    private static readonly float[] Aisles = { 40f * Mathf.Deg2Rad, 90f * Mathf.Deg2Rad, 140f * Mathf.Deg2Rad };
    private static readonly Color32 Plain = ShellColors.Hex(0x5C5A50);

    // 名目是名册(Senators.csv)里的分组
    private static readonly Dictionary<string, (string icon, Color32 color)> Looks = new()
    {
        ["陆军"] = ("rifle_shells", ShellColors.Hex(0x6F7A4A)), ["工业"] = ("factory", ShellColors.Hex(0x8D5A3A)), ["内务情报"] = ("lock", ShellColors.Hex(0x54506E)),
        ["外交商务民族宗教"] = ("token", ShellColors.Hex(0x3F7F86)), ["民政"] = ("houses", ShellColors.Hex(0xA8643A)), ["文教宣传"] = ("open_book", ShellColors.Hex(0x4F78B0)),
        ["卫生"] = ("flask", ShellColors.Hex(0x5FA089)), ["海军"] = ("anchor", ShellColors.Hex(0x34547F)), ["建筑"] = ("wall", ShellColors.Hex(0x8B8672)),
        ["农业"] = ("wheat", ShellColors.Hex(0xB09A3E)), ["行政后勤"] = ("edict", ShellColors.Hex(0xA5432F)), ["交通勘探"] = ("compass", ShellColors.Hex(0x6D8F50)),
        ["IT通信"] = ("bulb", ShellColors.Hex(0x7C4E86)), ["其它"] = ("people", ShellColors.Hex(0x70756A)), ["财经"] = ("cash_coins", ShellColors.Hex(0xC9A040)),
        ["计划咨询"] = ("list", ShellColors.Hex(0x5A8F9E)), ["立法司法监察审计"] = ("sentencing", ShellColors.Hex(0x9C5A6E)), ["地方政权"] = ("city", ShellColors.Hex(0xB5794F))
    };

    public static string IconOf(string group) => Looks.TryGetValue(group ?? "", out (string icon, Color32 color) look) ? look.icon : "people";
    public static Color32 ColorOf(string group) => Looks.TryGetValue(group ?? "", out (string icon, Color32 color) look) ? look.color : Plain;

    public sealed class Spot
    {
        public SenatorSeat Seat;
        public string Group = "";
        public float X, Y, Angle;
        public int Row;
    }

    private readonly List<Spot> _spots = new();
    // 各组那一片的正中(徽号摆这里)
    public readonly List<(string group, int count, float x, float y)> Emblems = new();

    public SenateChart(IReadOnlyList<SenatorSeat> seats)
    {
        Place(seats.Count);
        // 有分组的占前排：坐满整排，最后一排往正中收
        List<IGrouping<string, SenatorSeat>> groups = seats.Where(seat => TransmigrantSystem.GroupOf(seat).Length > 0).OrderBy(seat => seat.seat)
            .GroupBy(TransmigrantSystem.GroupOf).OrderByDescending(group => group.Count()).ThenBy(group => group.Key, StringComparer.Ordinal).ToList();
        int grouped = groups.Sum(group => group.Count()), at = 0;
        List<Spot> order = _spots.OrderBy(spot => spot.Row).ThenBy(spot => Mathf.Abs(spot.Angle - Mathf.PI / 2f)).ToList();
        List<Spot> front = order.Take(grouped).OrderByDescending(spot => spot.Angle).ToList();
        const float reach = FirstRow + 2.8f * RowStep;
        float last = float.MaxValue;
        foreach (IGrouping<string, SenatorSeat> group in groups)
        {
            List<SenatorSeat> members = group.ToList();
            // 一片里靠前排的给席次靠前的
            List<Spot> wedge = front.GetRange(at, members.Count).OrderBy(spot => spot.Row).ThenByDescending(spot => spot.Angle).ToList();
            at += members.Count;
            float turn = 0f;
            for (int i = 0; i < wedge.Count; i++)
            {
                wedge[i].Seat = members[i];
                wedge[i].Group = group.Key;
                turn += wedge[i].Angle / wedge.Count;
            }
            // 小组那一片太窄，徽号会压住邻组，就不摆
            if (last - turn < 18f / reach) continue;
            last = turn;
            Emblems.Add((group.Key, members.Count, CentreX + Mathf.Cos(turn) * reach, CentreY + Mathf.Sin(turn) * reach));
        }
        foreach (SenatorSeat seat in seats.Where(seat => TransmigrantSystem.GroupOf(seat).Length == 0).OrderBy(seat => seat.seat)) order[at++].Seat = seat;
    }

    // 各排按长短分席，过道让开
    private void Place(int count)
    {
        static float Radius(int row) => FirstRow + row * RowStep;
        static float Room(int row) => To - From - Aisles.Length * 2f * AisleHalf / Radius(row);
        float total = 0f, seen = 0f;
        for (int row = 0; row < Rows; row++) total += Room(row) * Radius(row);
        int placed = 0;
        for (int row = 0; row < Rows; row++)
        {
            float radius = Radius(row), gap = AisleHalf / radius;
            seen += Room(row) * radius;
            int upTo = row == Rows - 1 ? count : Mathf.RoundToInt(count * seen / total), here = upTo - placed;
            placed = upTo;
            for (int i = 0; i < here; i++)
            {
                float angle = From + Room(row) * (i + 0.5f) / here;
                foreach (float aisle in Aisles)
                    if (angle > aisle - gap) angle += 2f * gap;
                _spots.Add(new Spot
                {
                    Row = row, Angle = angle, X = Mathf.Round(CentreX + Mathf.Cos(angle) * radius), Y = Mathf.Round(CentreY + Mathf.Sin(angle) * radius)
                });
            }
        }
    }

    public Spot Nearest(float x, float y)
    {
        Spot best = null;
        float least = 30f;
        foreach (Spot spot in _spots)
        {
            float far = (spot.X - x) * (spot.X - x) + (spot.Y - y) * (spot.Y - y);
            if (far >= least) continue;
            least = far;
            best = spot;
        }
        return best;
    }

    private static Texture2D _texture;
    private static Sprite _sprite;

    // 席位那一层(一张图重画着用)：组色小椅；点着的组描金，点着的人亮白，主席金
    public Sprite Draw(string group, int picked, int chair)
    {
        if (_sprite == null || _texture == null)
        {
            _texture = new Texture2D(Width, Height, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            _sprite = Sprite.Create(_texture, new Rect(0, 0, Width, Height), new Vector2(0.5f, 0.5f));
        }
        var buffer = new Color32[Width * Height];
        void Box(int left, int top, int right, int bottom, Color32 color)
        {
            for (int y = Mathf.Max(0, top); y <= Mathf.Min(Height - 1, bottom); y++)
                for (int x = Mathf.Max(0, left); x <= Mathf.Min(Width - 1, right); x++)
                    buffer[(Height - 1 - y) * Width + x] = color;
        }
        foreach (Spot spot in _spots)
        {
            if (spot.Seat == null) continue;
            int x = (int)spot.X, y = (int)spot.Y, number = spot.Seat.seat;
            bool on = spot.Group.Length > 0 && spot.Group == group;
            Color32 color = number == picked ? ShellColors.Cream : number == chair ? ShellColors.Gold
                : ShellColors.Shade(ColorOf(spot.Group), on || spot.Group.Length == 0 ? 1f : 0.84f);
            if (on || number == picked) Box(x - 3, y - 3, x + 2, y + 2, ShellColors.Hex(0xF0C864));
            else Box(x - 2, y - 2, x + 2, y + 2, ShellColors.Shade(color, 0.5f));
            Box(x - 2, y - 2, x + 1, y + 1, color);
            Box(x - 1, y - 2, x, y - 1, ShellColors.Shade(color, 1.45f));
        }
        _texture.SetPixels32(buffer);
        _texture.Apply();
        return _sprite;
    }
}

// 席位图上点哪一席、指着哪一席：五百来席共用一块点击区
public sealed class SenateChartInput : MonoBehaviour, IPointerClickHandler, IPointerEnterHandler, IPointerExitHandler
{
    private SenateChart _chart;
    private Action<SenateChart.Spot> _pick, _point;
    private Camera _camera;
    private bool _inside;
    private SenateChart.Spot _over;

    public static void Attach(Pane pane, SenateChart chart, Action<SenateChart.Spot> pick, Action<SenateChart.Spot> point)
    {
        pane.Object.AddComponent<Image>().color = Color.clear;
        var input = pane.Object.AddComponent<SenateChartInput>();
        input._chart = chart;
        input._pick = pick;
        input._point = point;
    }

    private SenateChart.Spot At(Vector2 screen)
    {
        var rect = (RectTransform)transform;
        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(rect, screen, _camera, out Vector2 local)) return null;
        Rect area = rect.rect;
        return _chart.Nearest((local.x - area.xMin) / area.width * SenateChart.Width, (area.yMax - local.y) / area.height * SenateChart.Height);
    }

    public void OnPointerClick(PointerEventData data)
    {
        _camera = data.pressEventCamera;
        SenateChart.Spot spot = At(data.position);
        if (spot?.Seat != null) _pick(spot);
    }

    public void OnPointerEnter(PointerEventData data)
    {
        _camera = data.enterEventCamera;
        _inside = true;
    }

    public void OnPointerExit(PointerEventData data)
    {
        _inside = false;
        if (_over != null) _point(_over = null);
    }

    private void Update()
    {
        if (!_inside) return;
        SenateChart.Spot spot = At(Input.mousePosition);
        if (spot != _over) _point(_over = spot);
    }
}
