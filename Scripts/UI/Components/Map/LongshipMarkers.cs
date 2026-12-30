using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GamePatches;
using EmpireCraft.Scripts.GeneralSystems;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;
using UnityEngine.UI;

namespace EmpireCraft.Scripts.UI.Components;

// 地图上的维京长船(见 VikingSystem，照 2026-12-30 定的参考图)：远近都画，帆上条纹是本国颜色；去程一条虚线航路，满载的船舷堆着财货，
// 越冬的画成河口的营；正遭劫的城着火；光标移到交钱买平安的国家的城上，画两枚金币。图集由 Tools/IconForge/longship_marker_forge.py 生成
public static class LongshipMarkers
{
    private const string Picture = "ui/citymap/longships";
    private const string Tip = "empirecraft_longship";
    private const float CellW = 80f, CellH = 70f;
    private const int Cells = 7, Ship = 0, Stripes = 1, Laden = 2, Camp = 3, CampFlag = 4, Fire = 5, Coins = 6;

    private sealed class View
    {
        public Image Icon, Cloth;
        public Text Label;
    }

    private static readonly Sprite[] Sprites = new Sprite[Cells];
    private static readonly List<View> Views = new();
    private static readonly List<(LongshipFleet fleet, Rect area)> Shown = new();
    private static readonly List<City> Fires = new();
    private static readonly object Owner = new();
    private static RectTransform _root;
    private static MapTrails _lanes;
    private static LongshipFleet _hover;
    private static VikingWorld _book;
    private static int _revision = -1;
    private static float _tipAt;
    private static bool _loaded, _reported;

    public static string TooltipType => Tip;

    public static void Update()
    {
        try
        {
            Camera camera = World.world?.camera;
            VikingWorld book = VikingSystem.Book;
            if (camera == null || book.fleets.Count == 0 && book.sacks.Count == 0 && book.victims.Count == 0 || SmoothBorders.FlagLabelsHidden || !Load() || !Ensure())
            {
                Hide();
                return;
            }
            if (!_root.gameObject.activeSelf) _root.gameObject.SetActive(true);
            MapOverlayCanvas.Sync();
            if (_revision != VikingSystem.Revision || _book != book)
            {
                _revision = VikingSystem.Revision;
                _book = book;
                Fires.Clear();
                foreach (long id in book.sacks.Select(sack => sack.city_id).Distinct())
                    if (World.world.cities.get(id) is { } city && VikingSystem.Burning(city)) Fires.Add(city);
            }
            Draw(camera, book);
            Hover();
        }
        catch (Exception error)
        {
            if (!_reported) LogService.LogError($"[EmpireCraft][长船] {error}");
            _reported = true;
            Hide();
        }
    }

    private static void Draw(Camera camera, VikingWorld book)
    {
        float scale = Mathf.Max(0.01f, MapOverlayCanvas.Current.scaleFactor), icon = CityMarkers.Zoom;
        int used = 0;
        Shown.Clear();
        _lanes.Begin();
        foreach (LongshipFleet fleet in book.fleets)
        {
            Kingdom kingdom = World.world.kingdoms.get(fleet.kingdom_id);
            if (kingdom?.data == null || fleet.path.Count < 2) continue;
            Vector2 at = VikingSystem.Position(fleet, out bool left);
            Vector3 screen = camera.WorldToScreenPoint(at);
            bool winter = fleet.state == LongshipFleet.Winter, laden = fleet.state == LongshipFleet.Home && fleet.money + fleet.food > 0;
            if (fleet.state == LongshipFleet.Out)
                for (int i = 0; i < fleet.path.Count / 2; i++) _lanes.Add((Vector2)camera.WorldToScreenPoint(VikingSystem.Point(fleet, i)) / scale, i > 0);
            if (_lanes.Open) _lanes.End();
            if (screen.x < -80f || screen.y < -80f || screen.x > Screen.width + 80f || screen.y > Screen.height + 80f) continue;
            string name = winter ? LM.Get("viking_mark_winter") : string.Format(LM.Get(laden ? "viking_mark_laden" : "viking_mark_out"), fleet.ships);
            Rect area = Put(used++, screen, icon, scale, winter ? Camp : laden ? Laden : Ship, winter ? CampFlag : Stripes, PureMapPatch.FlagColor(kingdom), left && !winter, name);
            Shown.Add((fleet, area));
        }
        foreach (City city in Fires)
        {
            if (city?.data == null || city.isRekt()) continue;
            Vector3 screen = camera.WorldToScreenPoint(city.city_center);
            Put(used++, screen + new Vector3(0f, 36f * icon, 0f), icon, scale, Fire, -1, Color.white, false, null);
        }
        if (CityMarkers.Hit(Input.mousePosition) is { } peek && VikingSystem.Toll(peek.kingdom) is { taker: not null } toll)
            Put(used++, camera.WorldToScreenPoint(peek.city_center) + new Vector3(44f * icon, 22f * icon, 0f), icon, scale, Coins, -1, Color.white, false,
                string.Format(LM.Get("viking_mark_toll"), toll.toll, toll.taker.GetKingdomName()));
        for (int i = used; i < Views.Count; i++)
            if (Views[i].Icon.gameObject.activeSelf) Views[i].Icon.gameObject.SetActive(false);
        _lanes.Commit(scale);
    }

    private static Rect Put(int index, Vector3 screen, float icon, float scale, int cell, int cloth, Color color, bool flip, string name)
    {
        View view = index < Views.Count ? Views[index] : Add();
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
        if (name != null)
        {
            CityMarkers.Write(view.Label, name, new Color32(244, 238, 222, 255), new Vector2(0f, 10f * icon));
            // 船翻过去时字不跟着翻
            if (flip) view.Label.rectTransform.localScale = Vector3.Scale(view.Label.rectTransform.localScale, new Vector3(-1f, 1f, 1f));
        }
        // 点得中的只有图形那一块
        return new Rect(screen.x - 28f * icon, screen.y - 24f * icon, 56f * icon, 48f * icon);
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
        Image icon = Part("Longship", _root);
        icon.rectTransform.anchorMin = icon.rectTransform.anchorMax = Vector2.zero;
        Image cloth = Part("Cloth", icon.transform);
        cloth.rectTransform.anchorMin = cloth.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
        var view = new View { Icon = icon, Cloth = cloth, Label = CityMarkers.Label(icon.transform) };
        Views.Add(view);
        return view;
    }

    private static void Hover()
    {
        LongshipFleet found = null;
        if (!WildernessOverlay.OverPanels() && !ScrollWindow.isWindowActive() && !World.world.isOverUI())
            foreach ((LongshipFleet fleet, Rect area) in Shown)
                if (area.Contains(Input.mousePosition)) found = fleet;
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

    public static void ShowTooltip(Tooltip tooltip, string type, TooltipData data)
    {
        if (_hover is not { } fleet) return;
        Kingdom kingdom = World.world.kingdoms.get(fleet.kingdom_id);
        City target = World.world.cities.get(fleet.target_id);
        tooltip.clear();
        tooltip.setTitle(LM.Get(fleet.state == LongshipFleet.Winter ? "viking_mark_winter" : "viking_tip_title"), "", "#E8BC55");
        void Line(string key, string value, string hex = "#F0E8D2") => tooltip.addLineText(LM.Get(key), value, hex, pPercent: false, pLocalize: false, pLimitValue: 40);
        Line("viking_tip_from", kingdom?.GetKingdomName() ?? "?", kingdom?.getColor()?.color_text ?? "#F0E8D2");
        Line("viking_tip_ships", fleet.ships.ToString());
        Line("viking_tip_men", Mathf.RoundToInt(fleet.men).ToString());
        if (target?.data != null) Line(fleet.state == LongshipFleet.Home ? "viking_tip_left" : "viking_tip_target", target.GetCityName(), "#E07A5A");
        if (fleet.money > 0) Line("viking_tip_money", fleet.money.ToString(), "#D6AA48");
        if (fleet.food > 0) Line("viking_tip_food", fleet.food.ToString());
    }

    private static void Leave()
    {
        if (_hover == null) return;
        _hover = null;
        Tooltip.hideTooltip(null, true, string.Empty);
    }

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
            LogService.LogWarning($"[EmpireCraft][长船] 没有读到 {Picture}，长船不画图标");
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
        var root = new GameObject("EmpireCraftLongships", typeof(RectTransform), typeof(CanvasGroup));
        root.layer = canvas.gameObject.layer;
        _root = (RectTransform)root.transform;
        _root.SetParent(canvas.transform, false);
        _root.SetAsFirstSibling();
        _root.anchorMin = _root.anchorMax = _root.pivot = Vector2.zero;
        _root.sizeDelta = Vector2.zero;
        CanvasGroup group = root.GetComponent<CanvasGroup>();
        group.blocksRaycasts = false;
        group.interactable = false;
        _lanes = new GameObject("Lanes", typeof(RectTransform), typeof(CanvasRenderer), typeof(MapTrails)).GetComponent<MapTrails>();
        _lanes.gameObject.layer = root.layer;
        _lanes.transform.SetParent(_root, false);
        _lanes.raycastTarget = false;
        _lanes.rectTransform.anchorMin = _lanes.rectTransform.anchorMax = _lanes.rectTransform.pivot = Vector2.zero;
        _lanes.rectTransform.sizeDelta = Vector2.zero;
        return true;
    }
}
