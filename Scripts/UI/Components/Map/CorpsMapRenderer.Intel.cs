using System.Collections.Generic;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.UI;

namespace EmpireCraft.Scripts.UI.Components;

// 地图上的军情：谁的粮道吃紧、断在哪里，哪座城被围、缺口在哪边，赶路的军几月后到，一仗谁占优、因为什么。
//   · 粮道从起运的城画到军：吃紧黄、断了红(断处往后灰)；通畅的平时不画，鼠标移到那支军上才画绿的；
//   · 围城画一圈红，围得不紧时朝守方那边留缺口；
//   · 短签压在兵牌下、交战牌子下。
// 都画在兵牌底下的一层，拉远了收起。随兵牌一起重排(见 Render)，两次重排之间只跟着整层平移
public static partial class CorpsMapRenderer
{
    // 拉远到几成就不画(见 FarFactor)
    private const float IntelFar = 0.55f;
    private const int MostRouteDashes = 420, MostRoutes = 24, RouteSearches = 2;
    private const float IntelDash = 8f, IntelGap = 5f, IntelWidth = 3f, ChipHeight = 15f, ChipGap = 3f;

    private static readonly Color SupplyOpen = new Color32(123, 196, 98, 255), SupplyTight = new Color32(232, 188, 85, 255),
        SupplyBroken = new Color32(226, 86, 62, 255), SupplyLost = new Color32(112, 106, 96, 255), IntelInk = new Color32(15, 13, 10, 215);

    private sealed class Chip
    {
        public RectTransform Root;
        public Image Frame;
        public Text Label;
        public string Shown;
        // 跟着哪块兵牌走、离它多远
        public PlateView View;
        public Vector3 Offset;
    }

    private static RectTransform _intel;
    private static readonly List<Image> Dashes = new();
    private static readonly List<Chip> Chips = new();
    private static readonly HashSet<(long kingdom, int zone)> RoutesDrawn = new();
    private static int _dashCount, _chipCount, _routeCount, _searches;

    private static void BeginIntel()
    {
        if (_intel == null)
        {
            Dashes.Clear();
            Chips.Clear();
            _intel = new GameObject("Intel", typeof(RectTransform)).GetComponent<RectTransform>();
            _intel.SetParent(_root, false);
            Place(_intel, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            _intel.SetAsFirstSibling();
        }
        _dashCount = _chipCount = _routeCount = _searches = 0;
        RoutesDrawn.Clear();
    }

    private static void EndIntel()
    {
        for (int i = _dashCount; i < Dashes.Count; i++)
            if (Dashes[i] != null && Dashes[i].gameObject.activeSelf) Dashes[i].gameObject.SetActive(false);
        for (int i = _chipCount; i < Chips.Count; i++)
        {
            Chips[i].View = null;
            if (Chips[i].Root != null && Chips[i].Root.gameObject.activeSelf) Chips[i].Root.gameObject.SetActive(false);
        }
    }

    private static void HideIntel()
    {
        if (_intel == null) return;
        _dashCount = _chipCount = 0;
        EndIntel();
    }

    private static void DrawIntel(Camera camera, float far, float zoom, float scale)
    {
        if (far >= IntelFar) return;
        foreach (FrontSystem.BattleView battle in FrontSystem.Battles.Values)
            if (battle.invest || battle.storm) DrawSiege(camera, battle, zoom, scale);
        DrawRoutes(camera, scale);
        foreach (PlateView view in Views)
        {
            if (view.Leaving || view.Hit < 0 || view.Corps?.Lead is not { } lead || view.Corps.Embarked || lead.task is not ("attack" or "defend" or "march")) continue;
            int eta = CorpsSystem.EtaMonths(lead);
            if (eta <= 0 || FrontSystem.EngagedLastMonth(lead)) continue;
            Chip chip = PutChip(string.Format(LM.Get("map_arrive"), eta), "plate_bronze", view.Counter.Root.position - new Vector3(0f, (SealHalf + ChipGap + ChipHeight * 0.5f) * zoom));
            chip.View = view;
            chip.Offset = chip.Root.position - view.Counter.Root.position;
        }
    }

    // 交战牌子下的短签：谁占优、头一条原因；围着城的写城中粮
    private static void BattleChip(FrontSystem.BattleView battle, City city, Vector3 under, float zoom)
    {
        if (city?.data == null) return;
        string text = BattleText.State(battle).ColorString(BattleText.StateHex(battle));
        string more = battle.invest ? BattleText.CityFood(battle, city) : null;
        if (more == null && BattleText.Reasons(battle, 1) is { Count: > 0 } reasons) more = reasons[0];
        PutChip(more == null ? text : text + " " + more, BattleText.Leader(battle) < 0 ? "plate_azure" : "plate_lacquer", under - new Vector3(0f, (ChipGap + ChipHeight * 0.5f) * zoom));
    }

    private static void FollowIntel()
    {
        for (int i = 0; i < _chipCount && i < Chips.Count; i++)
            if (Chips[i].View is { Leaving: false } view && Chips[i].Root != null) Chips[i].Root.position = view.Counter.Root.position + Chips[i].Offset;
    }

    private static void DrawRoutes(Camera camera, float scale)
    {
        // 鼠标指着的那块兵牌：通畅的也画
        List<long> pointed = _hoverKind == HoverCounter ? HoverMembers() : null;
        if (pointed != null)
            foreach ((Kingdom kingdom, CorpsData corps) in CorpsSystem.All())
                if (pointed.Contains(corps.id)) DrawRoute(camera, kingdom, corps, true, scale);
        foreach ((Kingdom kingdom, CorpsData corps) in CorpsSystem.All())
        {
            if (_routeCount >= MostRoutes || _dashCount >= MostRouteDashes) return;
            if (corps.embarked || corps.supply >= BattleText.SupplyGood || !ShowsCorps(kingdom, corps)) continue;
            TileZone zone = CorpsSystem.Zone(corps);
            if (zone?.centerTile == null || !OnScreen(camera.WorldToScreenPoint(zone.centerTile.posV), ArrangeShift)) continue;
            DrawRoute(camera, kingdom, corps, false, scale);
        }
    }

    private static void DrawRoute(Camera camera, Kingdom kingdom, CorpsData corps, bool pointed, float scale)
    {
        // 同一块地上同一国的军走同一条粮道，画一次
        if (RoutesDrawn.Contains((kingdom.id, corps.zone_id))) return;
        // 找路每回至多几条，余下的下一回再找
        LogisticsSystem.SupplyRoute route = LogisticsSystem.Route(kingdom, corps, _searches < RouteSearches, out bool searched);
        if (searched) _searches++;
        if (route == null) return;
        RoutesDrawn.Add((kingdom.id, corps.zone_id));
        _routeCount++;
        List<Vector2> line = RoadNetwork.Smooth(route.Zones, route.Zones[0].centerTile, route.Zones[route.Zones.Count - 1].centerTile);
        if (line.Count < 2) return;
        bool cut = route.CutAt >= 0;
        // 断处：平滑后的折线上离那块地最近的一点
        int split = line.Count - 1;
        if (cut)
        {
            Vector2 at = route.Zones[route.CutAt].centerTile.posV;
            float near = float.MaxValue;
            for (int i = 0; i < line.Count; i++)
                if ((line[i] - at).sqrMagnitude is var gap && gap < near)
                {
                    near = gap;
                    split = i;
                }
        }
        Color color = cut ? SupplyBroken : corps.supply >= BattleText.SupplyGood ? SupplyOpen : SupplyTight;
        float phase = 0f;
        for (int i = 0; i + 1 < line.Count; i++)
            Dash(camera.WorldToScreenPoint(line[i]), camera.WorldToScreenPoint(line[i + 1]), cut && i >= split ? SupplyLost : color, ref phase, scale);
        Vector3 label = camera.WorldToScreenPoint(line[cut ? split : line.Count / 2]);
        if (OnScreen(label, 0f) && (cut || pointed || line.Count > 3))
            PutChip(cut ? LM.Get("map_supply_cut") : BattleText.Percent(corps.supply) + "%", cut ? "plate_lacquer" : "plate_bronze", label);
    }

    private static void DrawSiege(Camera camera, FrontSystem.BattleView battle, float zoom, float scale)
    {
        City city = World.world.cities.get(battle.city_id);
        WorldTile seat = city?.data == null || city.isRekt() ? null : city.getTile();
        if (seat == null) return;
        Vector3 center = camera.WorldToScreenPoint(seat.posV);
        // 圈住城区：随镜头放大，至少让得开城标
        float zone = Mathf.Abs(camera.WorldToScreenPoint(seat.posV + new Vector3(Config.CITY_ZONE_SIZE, 0f)).x - center.x);
        float wide = Mathf.Max(34f * zoom, zone * 1.15f), high = wide * 0.72f;
        if (!OnScreen(center, wide + ArrangeShift)) return;
        // 缺口朝着守方最近的城
        float open = (1f - FrontSystem.SiegeGrip(city)) * 150f, facing = 90f, nearest = float.MaxValue;
        if (city.neighbours_cities != null)
            foreach (City next in city.neighbours_cities)
            {
                if (next?.data == null || next.isRekt() || !FrontSystem.Friendly(city.kingdom, next.kingdom) || next.getTile() is not { } there) continue;
                Vector2 way = there.posV - seat.posV;
                if (way.sqrMagnitude >= nearest) continue;
                nearest = way.sqrMagnitude;
                facing = Mathf.Atan2(way.y, way.x) * Mathf.Rad2Deg;
            }
        const int steps = 40;
        float from = facing + open * 0.5f, span = 360f - open, phase = 0f;
        Vector3 At(int i)
        {
            float turn = (from + span * i / steps) * Mathf.Deg2Rad;
            return center + new Vector3(Mathf.Cos(turn) * wide, Mathf.Sin(turn) * high);
        }
        for (int i = 0; i < steps; i++) Dash(At(i), At(i + 1), SupplyBroken, ref phase, scale);
    }

    // 屏幕上一段虚线：深色底上压一道彩色；phase 跨段接着算
    private static void Dash(Vector3 from, Vector3 to, Color color, ref float phase, float scale)
    {
        const float cycle = IntelDash + IntelGap;
        Vector2 delta = to - from;
        float length = delta.magnitude;
        if (length < 0.01f) return;
        bool visible = OnScreen(from, 160f) || OnScreen(to, 160f);
        // 整段在屏幕外的只推进节拍，不逐截走
        if (!visible)
        {
            phase = (phase + length) % cycle;
            return;
        }
        Vector2 way = delta / length;
        Quaternion turn = Quaternion.Euler(0f, 0f, Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg);
        for (float gone = 0f; gone < length - 0.01f && _dashCount < MostRouteDashes * 2;)
        {
            bool on = phase < IntelDash;
            float piece = Mathf.Min((on ? IntelDash : cycle) - phase, length - gone);
            if (piece <= 0.001f)
            {
                phase = on ? IntelDash : 0f;
                continue;
            }
            if (on)
            {
                Vector3 middle = from + (Vector3)(way * (gone + piece * 0.5f));
                Stroke(middle, piece + 2f, IntelWidth + 2f, turn, IntelInk, scale);
                Stroke(middle, piece, IntelWidth, turn, color, scale);
            }
            gone += piece;
            phase = phase + piece >= cycle - 0.001f ? 0f : phase + piece;
        }
    }

    private static void Stroke(Vector3 middle, float length, float width, Quaternion turn, Color color, float scale)
    {
        while (Dashes.Count <= _dashCount) Dashes.Add(NewImage(_intel, "Dash", color));
        Image dash = Dashes[_dashCount++];
        if (!dash.gameObject.activeSelf) dash.gameObject.SetActive(true);
        dash.color = color;
        dash.rectTransform.position = middle;
        dash.rectTransform.sizeDelta = new Vector2(length / scale, width / scale);
        dash.rectTransform.localRotation = turn;
    }

    private static Chip PutChip(string text, string frame, Vector3 at)
    {
        while (Chips.Count <= _chipCount)
        {
            var root = new GameObject("Chip", typeof(RectTransform)).GetComponent<RectTransform>();
            root.SetParent(_intel, false);
            var made = new Chip { Root = root, Frame = NewFrame(root, Cut("plate_bronze")), Label = NewText(root, 9) };
            Place(made.Label.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            made.Label.alignment = TextAnchor.MiddleCenter;
            Chips.Add(made);
        }
        Chip chip = Chips[_chipCount++];
        chip.View = null;
        if (!chip.Root.gameObject.activeSelf) chip.Root.gameObject.SetActive(true);
        chip.Root.SetAsLastSibling();
        text = NameGap.Hide(text);
        if (chip.Shown != text)
        {
            chip.Shown = chip.Label.text = text;
            chip.Root.sizeDelta = new Vector2(Mathf.Ceil(chip.Label.preferredWidth) + 10f, ChipHeight);
        }
        SetFrame(chip.Frame, Cut(frame));
        chip.Root.localScale = _pixelScale;
        chip.Root.position = at;
        return chip;
    }
}
