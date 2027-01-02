using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GamePatches;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.UI.Windows;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;
using UnityEngine.UI;

namespace EmpireCraft.Scripts.UI.Components;

// 地图上的牙帐与转场(见 NomadCampSystem，照 2026-12-30 认可的参考图)：牙帐插本国颜色的旗，四周散着牛羊，外面一圈细点是牙帐管得到的地方，
// 只点在本国地上；转场、西迁时换成牛拉帐车，走一条虚线；走空的冬营留一片踩过的地，迁走的旧地留废营；刚遭袭的着火。
// 蛮族迁徙(见 WandererSystem)走在路上的也用这套车队。点牙帐开汗国总览。图集由 Tools/IconForge/nomad_camp_forge.py 生成
public static class NomadCampMarkers
{
    private const string Picture = "ui/citymap/nomad_camp", Tip = "empirecraft_nomad_camp";
    private const float CellW = 80f, CellH = 70f;
    // 流军(见 StrayArmies)：走在陆上的一队人、渡海的船，各带一面旗
    private const int Band = 9, BandFlag = 10, Boat = 11, BoatFlag = 12;
    private const int Cells = 13, Court = 0, CourtFlag = 1, Wagon = 2, WagonFlag = 3, Cart = 4, Herd = 5, Ruin = 6, Winter = 7, Fire = 8;
    // 拉得多近才画牛羊、空冬营这些小的；多近才画牙帐
    private const float Small = 1.6f, Least = 0.5f;

    private sealed class View
    {
        public Image Icon, Cloth;
        public Text Label;
    }

    private static readonly Sprite[] Sprites = new Sprite[Cells];
    private static readonly List<View> Views = new();
    private static readonly List<(NomadCamp camp, Rect area)> Shown = new();
    // 每座牙帐那一圈细点(世界坐标)，牙帐挪了、过了月才重算
    private static readonly Dictionary<long, (int zone, int revision, List<Vector2> dots)> Rings = new();
    private static readonly object Owner = new();
    private static RectTransform _root;
    private static MapTrails _lanes;
    private static NomadCamp _hover;
    private static int _used;
    private static float _tipAt;
    private static bool _loaded, _reported;

    public static string TooltipType => Tip;
    public static bool Hovering => _hover != null;

    public static void Update()
    {
        try
        {
            Camera camera = World.world?.camera;
            NomadCampWorld book = NomadCampSystem.Book;
            if (camera == null || book.camps.Count == 0 && book.ruins.Count == 0 && !WandererSystem.Marches.Any() && StrayArmies.Book.armies.Count == 0 || MapZoomTier.Current < Least ||
                SmoothBorders.FlagLabelsHidden || !Load() || !Ensure())
            {
                Hide();
                return;
            }
            if (!_root.gameObject.activeSelf) _root.gameObject.SetActive(true);
            MapOverlayCanvas.Sync();
            Draw(camera, book);
            Hover();
        }
        catch (Exception error)
        {
            if (!_reported) LogService.LogError($"[EmpireCraft][牙帐] {error}");
            _reported = true;
            Hide();
        }
    }

    private static void Draw(Camera camera, NomadCampWorld book)
    {
        float scale = Mathf.Max(0.01f, MapOverlayCanvas.Current.scaleFactor), icon = CityMarkers.IconScale;
        bool near = MapZoomTier.Current >= Small;
        _used = 0;
        Shown.Clear();
        _lanes.Begin();
        void Mark(Vector2 at, int cell, float size, int cloth = -1, Color color = default, bool flip = false, string name = null) =>
            Put(camera.WorldToScreenPoint(at), icon * size, scale, cell, cloth, color, flip, name);
        if (near)
            foreach (NomadRuin ruin in book.ruins) Mark(NomadCampSystem.Point(ruin.zone), Ruin, 0.8f);
        foreach (NomadCamp camp in book.camps.Values.Concat(WandererSystem.Marches))
        {
            Kingdom kingdom = World.world.kingdoms.get(camp.kingdom_id);
            if (kingdom?.data == null || kingdom.isRekt() || camp.zone < 0) continue;
            bool moving = NomadCampSystem.Moving(camp), left = false;
            Vector2 at = moving ? NomadCampSystem.Position(camp, out left) : NomadCampSystem.Point(camp.zone);
            if (moving)
            {
                Vector2 last = camera.WorldToScreenPoint(at) / scale;
                _lanes.Add(last, false);
                for (int i = Mathf.CeilToInt(camp.at + 0.5f); i < camp.path.Count; i++) _lanes.Add((Vector2)camera.WorldToScreenPoint(NomadCampSystem.Point(camp.path[i])) / scale, true);
                _lanes.End();
                if (near)
                    for (int i = 2; i >= 1; i--)
                    {
                        // 落在后面的车离得不够远就不画，免得叠在大车上
                        Vector2 behind = NomadCampSystem.Position(camp, out bool back, i * 60f * icon / Mathf.Max(0.1f, MapZoomTier.Current) / Config.CITY_ZONE_SIZE);
                        if (((Vector2)camera.WorldToScreenPoint(behind) - (Vector2)camera.WorldToScreenPoint(at)).magnitude >= i * 40f * icon) Mark(behind, Cart, 0.85f, flip: back);
                    }
            }
            else if (near)
            {
                foreach (Vector2 dot in Ring(kingdom, camp))
                {
                    // 一个点就是一小截短划
                    Vector2 spot = camera.WorldToScreenPoint(dot) / scale;
                    _lanes.Add(spot, false);
                    _lanes.Add(spot + new Vector2(2.6f / scale, 0f), true);
                    _lanes.End();
                }
                for (int i = 0; i < camp.flocks.Count; i++) Mark(NomadCampSystem.Point(camp.flocks[i]), Herd, 0.8f, flip: i % 2 == 1);
            }
            if (near && camp.trek == null && camp.season == NomadCampRules.Summer && camp.winter >= 0 && camp.winter != camp.zone) Mark(NomadCampSystem.Point(camp.winter), Winter, 0.8f);
            string name = !near ? null : string.Format(LM.Get(camp.trek != null ? "nomad_mark_trek" : moving ? "nomad_mark_move" : "nomad_mark_court"), kingdom.GetKingdomName());
            Vector3 screen = camera.WorldToScreenPoint(at);
            float big = near ? 1f : 0.7f;
            Put(screen, icon * big, scale, moving ? Wagon : Court, moving ? WagonFlag : CourtFlag, PureMapPatch.FlagColor(kingdom), left, name);
            Shown.Add((camp, new Rect(screen.x - 29f * icon * big, screen.y - 24f * icon * big, 58f * icon * big, 48f * icon * big)));
            if (NomadCampSystem.Burning(camp)) Put(screen + new Vector3(-3f * icon * big, 13f * icon * big, 0f), icon * big * 0.8f, scale, Fire, -1, default, false, null);
        }
        foreach (StrayArmy army in StrayArmies.Book.armies) Stray(camera, army, icon, scale, near);
        for (int i = _used; i < Views.Count; i++)
            if (Views[i].Icon.gameObject.activeSelf) Views[i].Icon.gameObject.SetActive(false);
        _lanes.Commit(scale);
    }

    // 没有地盘的流军：旗是灰的
    private static void Stray(Camera camera, StrayArmy army, float icon, float scale, bool near)
    {
        NomadCamp march = army.march;
        if (march.zone < 0) return;
        Vector2 at = NomadCampSystem.Position(march, out bool left);
        if (NomadCampSystem.Moving(march))
        {
            _lanes.Add((Vector2)camera.WorldToScreenPoint(at) / scale, false);
            for (int i = Mathf.CeilToInt(march.at + 0.5f); i < march.path.Count; i++) _lanes.Add((Vector2)camera.WorldToScreenPoint(NomadCampSystem.Point(march.path[i])) / scale, true);
            _lanes.End();
        }
        bool sea = StrayArmies.AtSea(army);
        Vector3 screen = camera.WorldToScreenPoint(at);
        float big = near ? 1f : 0.7f;
        Put(screen, icon * big, scale, sea ? Boat : Band, sea ? BoatFlag : BandFlag, new Color(0.55f, 0.52f, 0.47f), left, near ? army.name : null);
        Shown.Add((march, new Rect(screen.x - 29f * icon * big, screen.y - 24f * icon * big, 58f * icon * big, 48f * icon * big)));
    }

    private static void StrayTip(Tooltip tooltip, StrayArmy army)
    {
        tooltip.clear();
        tooltip.setTitle(army.name, "", "#E8BC55");
        void Line(string key, string value, string hex = "#F0E8D2") => tooltip.addLineText(LM.Get(key), value, hex, pPercent: false, pLocalize: false, pLimitValue: 60);
        Line("nomad_tip_state", LM.Get(StrayArmies.AtSea(army) ? "stray_state_sea" : army.march.trek != null ? "stray_state_march" : "stray_state_halt"));
        Line("stray_tip_from", string.Format(LM.Get(army.mutiny ? "stray_from_mutiny" : "stray_from_fall"), army.former));
        if (StrayArmies.Leader(army) is { Exists: true } leader) Line("stray_tip_leader", leader.Name);
        Line("stray_tip_goal", LM.Get("stray_goal_" + StrayArmies.GoalOf(army).ToString().ToLowerInvariant()));
        Line("trek_tip_men", CorpsSystem.ShortStrength(army.corps.strength));
        Line("army_tip_grade", RegularArmy.Line(army.corps));
        if (army.march.trek != null && Merchants.CityOf(army.march.trek.city_id) is { } goal) Line("trek_tip_goal", goal.GetCityName());
        if (army.hungry > 0) Line("stray_tip_hungry", string.Format(LM.Get("stray_tip_hungry_value"), army.hungry), "#E07A5A");
    }

    private static List<Vector2> Ring(Kingdom kingdom, NomadCamp camp)
    {
        if (Rings.TryGetValue(camp.kingdom_id, out var ring) && ring.zone == camp.zone && ring.revision == NomadCampSystem.Revision) return ring.dots;
        var dots = new List<Vector2>();
        Vector2 center = NomadCampSystem.Point(camp.zone);
        float radius = camp.circle * Config.CITY_ZONE_SIZE;
        Kingdom realm = FrontSystem.Realm(kingdom);
        for (int i = 0; i < 72; i++)
        {
            Vector2 at = center + new Vector2(Mathf.Cos(i * Mathf.PI / 36f), Mathf.Sin(i * Mathf.PI / 36f)) * radius;
            if (World.world.GetTile((int)at.x, (int)at.y)?.zone?.city?.kingdom is { } owner && FrontSystem.Realm(owner) == realm) dots.Add(at);
        }
        Rings[camp.kingdom_id] = (camp.zone, NomadCampSystem.Revision, dots);
        return dots;
    }

    private static void Put(Vector3 screen, float icon, float scale, int cell, int cloth, Color color, bool flip, string name)
    {
        if (screen.x < -90f || screen.y < -90f || screen.x > Screen.width + 90f || screen.y > Screen.height + 90f) return;
        View view = _used < Views.Count ? Views[_used] : Add();
        _used++;
        if (!view.Icon.gameObject.activeSelf) view.Icon.gameObject.SetActive(true);
        view.Icon.sprite = Sprites[cell];
        view.Icon.rectTransform.sizeDelta = view.Cloth.rectTransform.sizeDelta = new Vector2(CellW, CellH) * icon / scale;
        view.Icon.rectTransform.anchoredPosition = new Vector2(screen.x, screen.y) / scale;
        view.Icon.rectTransform.localScale = new Vector3(flip ? -1f : 1f, 1f, 1f);
        view.Cloth.enabled = cloth >= 0;
        if (cloth >= 0)
        {
            view.Cloth.sprite = Sprites[cloth];
            view.Cloth.color = color;
        }
        view.Label.enabled = name != null;
        if (name == null) return;
        CityMarkers.Write(view.Label, name, new Color32(255, 227, 154, 255), new Vector2(0f, -26f * icon));
        // 车翻过去时字不跟着翻
        if (flip) view.Label.rectTransform.localScale = Vector3.Scale(view.Label.rectTransform.localScale, new Vector3(-1f, 1f, 1f));
    }

    private static View Add()
    {
        Image Part(string name, Transform parent)
        {
            var image = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image)).GetComponent<Image>();
            image.gameObject.layer = _root.gameObject.layer;
            image.transform.SetParent(parent, false);
            image.raycastTarget = false;
            return image;
        }
        Image icon = Part("Camp", _root);
        icon.rectTransform.anchorMin = icon.rectTransform.anchorMax = Vector2.zero;
        Image cloth = Part("Cloth", icon.transform);
        cloth.rectTransform.anchorMin = cloth.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
        Text label = CityMarkers.Label(icon.transform);
        label.rectTransform.anchorMin = label.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
        var view = new View { Icon = icon, Cloth = cloth, Label = label };
        Views.Add(view);
        return view;
    }

    #region 悬停与点选

    private static void Hover()
    {
        NomadCamp found = null;
        if (!WildernessOverlay.OverPanels() && !ScrollWindow.isWindowActive() && !World.world.isOverUI())
            foreach ((NomadCamp camp, Rect area) in Shown)
                if (area.Contains(Input.mousePosition)) found = camp;
        if (found != _hover)
        {
            if (found == null) Leave();
            _hover = found;
            _tipAt = float.NegativeInfinity;
        }
        if (_hover == null || Input.GetMouseButton(0) || Time.unscaledTime - _tipAt < 1f) return;
        _tipAt = Time.unscaledTime;
        Tooltip.show(Owner, Tip, new TooltipData { tooltip_scale = 0.7f, is_sim_tooltip = true, sound_allowed = false });
    }

    public static bool TryClick()
    {
        Kingdom kingdom = _hover == null ? null : World.world.kingdoms.get(_hover.kingdom_id);
        if (kingdom?.data == null || kingdom.isRekt()) return false;
        Leave();
        KingdomOverviewWindow.Open(kingdom);
        return true;
    }

    public static void ShowTooltip(Tooltip tooltip, string type, TooltipData data)
    {
        if (_hover != null && StrayArmies.Of(_hover) is { } army)
        {
            StrayTip(tooltip, army);
            return;
        }
        if (_hover is not { } camp || World.world.kingdoms.get(camp.kingdom_id) is not { data: not null } kingdom) return;
        tooltip.clear();
        tooltip.setTitle(string.Format(LM.Get(camp.trek != null ? "nomad_mark_trek" : "nomad_mark_court"), kingdom.GetKingdomName()), "", "#E8BC55");
        void Line(string key, string value, string hex = "#F0E8D2") => tooltip.addLineText(LM.Get(key), value, hex, pPercent: false, pLocalize: false, pLimitValue: 40);
        Line("nomad_tip_state", LM.Get(StateKey(camp)));
        if (camp.trek != null)
        {
            if (Merchants.CityOf(camp.trek.city_id) is { } goal) Line("trek_tip_goal", goal.GetCityName());
            Line("trek_tip_men", CorpsSystem.ShortStrength(camp.trek.men));
        }
        // 蛮族不靠草场
        if (!NomadCampSystem.Book.camps.ContainsValue(camp)) return;
        float grass = NomadCampSystem.Grass(camp);
        Line("nomad_tip_grass", $"{grass * 100f:0}%", grass < 0.6f ? "#E07A5A" : "#9CCB7A");
        if (camp.struck_at >= 0d && NomadCampSystem.StruckLoss(kingdom.capital) > 0f)
            Line("nomad_tip_struck", string.Format(LM.Get("nomad_tip_struck_value"), Date.getYearsSince(camp.struck_at)), "#E07A5A");
        if (camp.trek == null && camp.strain > 0f) Line("nomad_tip_strain", string.Format(LM.Get("nomad_tip_strain_value"), Mathf.CeilToInt(camp.strain)), "#E0A85A");
    }

    // 眼下在做什么(国家总览的草原形势也用)
    public static string StateKey(NomadCamp camp) => camp.trek != null ? "nomad_state_trek" : NomadCampSystem.Moving(camp) ? "nomad_state_move"
        : camp.season == NomadCampRules.Winter ? "nomad_state_winter" : "nomad_state_summer";

    private static void Leave()
    {
        if (_hover == null) return;
        _hover = null;
        Tooltip.hideTooltip(null, true, string.Empty);
    }

    #endregion

    private static void Hide()
    {
        Leave();
        Shown.Clear();
        if (_root != null && _root.gameObject.activeSelf) _root.gameObject.SetActive(false);
    }

    private static bool Load()
    {
        if (_loaded) return Sprites[0] != null;
        _loaded = true;
        Sprite sheet = SpriteTextureLoader.getSprite(Picture);
        if (sheet == null)
        {
            LogService.LogWarning($"[EmpireCraft][牙帐] 没有读到 {Picture}，牙帐不画图标");
            return false;
        }
        sheet.texture.filterMode = FilterMode.Bilinear;
        for (int i = 0; i < Cells; i++)
            Sprites[i] = Sprite.Create(sheet.texture, new Rect(sheet.rect.x + i * CellW, sheet.rect.y, CellW, CellH), new Vector2(0.5f, 0.5f), sheet.pixelsPerUnit, 0, SpriteMeshType.FullRect);
        return true;
    }

    private static bool Ensure()
    {
        Canvas canvas = MapOverlayCanvas.Ensure();
        if (canvas == null) return false;
        if (_root != null) return true;
        Views.Clear();
        var root = new GameObject("EmpireCraftNomadCamps", typeof(RectTransform), typeof(CanvasGroup));
        root.layer = canvas.gameObject.layer;
        _root = (RectTransform)root.transform;
        _root.SetParent(canvas.transform, false);
        _root.SetAsFirstSibling();
        _root.anchorMin = _root.anchorMax = _root.pivot = Vector2.zero;
        _root.sizeDelta = Vector2.zero;
        CanvasGroup group = root.GetComponent<CanvasGroup>();
        group.blocksRaycasts = false;
        group.interactable = false;
        _lanes = new GameObject("Trails", typeof(RectTransform), typeof(CanvasRenderer), typeof(MapTrails)).GetComponent<MapTrails>();
        _lanes.gameObject.layer = root.layer;
        _lanes.transform.SetParent(_root, false);
        _lanes.raycastTarget = false;
        _lanes.rectTransform.anchorMin = _lanes.rectTransform.anchorMax = _lanes.rectTransform.pivot = Vector2.zero;
        _lanes.rectTransform.sizeDelta = Vector2.zero;
        return true;
    }
}
