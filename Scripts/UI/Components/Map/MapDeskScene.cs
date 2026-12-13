using System.Collections.Generic;
using System.Threading.Tasks;
using EmpireCraft.Scripts.GeneralSystems;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Components;

// 图外场景：地图外不再是一片空底色，而是把地图裱起来摆在案上(用户 2026-12-14 选的"案上舆图"，陈设随时代换)。
//   · 时代看全世界城市科技时代的中位数：石器以前是绷在木架上的兽皮，古代木案卷轴，近代绿呢台面的海图，现代作战室的玻璃板；
//   · 镜头最远收到刚好看得全整张图和两边的陈设(见 MapZoomLimit)，图边照旧能拖到屏幕正中；
//   · 整幅合成一张贴图，只在换图、换时代、窗口比例变了时重画；像素在后台线程算，算好了主线程贴上
public static class MapDeskScene
{
    private const float CheckSeconds = 1f, EraSeconds = 5f;

    private static bool _enabled = true;
    private static GameObject _object;
    private static SpriteRenderer _renderer;
    private static Texture2D _texture;
    private static Sprite _sprite;
    private static object _world;
    private static MapDeskComposer.Plan _plan;
    private static string _era, _pending, _shown;
    private static Task<Color32[]> _job;
    private static float _checkAt, _eraAt;
    private static readonly List<int> Tiers = new();

    public static void Set(bool on)
    {
        _enabled = on;
        _checkAt = 0f;
        if (on) return;
        Hide();
        MapZoomLimit.Apply(0f);
    }

    public static void Update()
    {
        if (!_enabled || World.world == null || MapBox.width <= 0 || MapBox.height <= 0) return;
        float now = Time.unscaledTime;
        SpriteRenderer ground = World.world.world_layer?.sprRnd;
        if (ground?.sprite == null) return;
        bool changed = !ReferenceEquals(_world, ground.sprite);
        if (!changed && _job is { IsCompleted: true } && !Finish(ground)) return;
        if (!changed && now < _checkAt)
        {
            // 原版换图、重置镜头时会把上限改回去
            if (_shown != null) MapZoomLimit.Apply(_plan.Zoom);
            return;
        }
        _checkAt = now + CheckSeconds;
        if (changed) _era = _pending = null;
        if (_era == null || now >= _eraAt)
        {
            _eraAt = now + EraSeconds;
            string era = EraName();
            // 换时代要连着两回都这么算，免得城一多一少来回换
            if (_era == null || era == _pending) _era = era;
            _pending = era;
        }
        float aspect = Screen.height > 0 ? Mathf.Round(Screen.width * 50f / Screen.height) / 50f : 1.78f;
        string key = $"{MapBox.width}x{MapBox.height}|{aspect}|{_era}";
        if (changed || key != _shown)
        {
            _world = ground.sprite;
            _shown = key;
            // 小地图也要拉得进原版的小地图模式，图层才看得见
            float least = Mathf.Min(MapZoomLimit.Full, World.world.quality_changer.getZoomRateBoundLow() + 10f);
            _plan = MapDeskComposer.Arrange(MapBox.width, MapBox.height, aspect, least);
            // 换了图，上一张的案面先收起来
            if (changed && _object != null) _object.SetActive(false);
            Begin();
        }
        MapZoomLimit.Apply(_plan.Zoom);
    }

    // 没有城(刚开天辟地)按最早的算
    private static string EraName()
    {
        Tiers.Clear();
        foreach (City city in World.world.cities)
            if (city?.data != null && !city.isRekt() && city.kingdom != null && !city.kingdom.isNeutral()) Tiers.Add(FactorySystem.EraOf(city));
        if (Tiers.Count == 0) return "tribal";
        Tiers.Sort();
        int tier = Tiers[Tiers.Count / 2];
        return tier >= 9 ? "modern" : tier >= FactorySystem.IndustrialEra ? "industrial" : tier >= 3 ? "classic" : "tribal";
    }

    // 图块在主线程读好，合成交给后台；前一份还没算完的作废(只认最后这份)
    private static void Begin()
    {
        var pictures = new Dictionary<string, MapDeskComposer.Picture> { ["desk"] = Load("desk"), ["frame"] = Load("frame") };
        foreach (MapDeskComposer.Prop prop in MapDeskComposer.Layouts[_era]) pictures["prop_" + prop.Name] = Load("prop_" + prop.Name);
        MapDeskComposer.Plan plan = _plan;
        string era = _era;
        _job = Task.Run(() => MapDeskComposer.Compose(plan, era, name => pictures.TryGetValue(name, out MapDeskComposer.Picture picture) ? picture : null));
    }

    // 图块读不到、合成出错就不画了，镜头也照原版
    private static bool Finish(SpriteRenderer ground)
    {
        Task<Color32[]> job = _job;
        _job = null;
        Color32[] pixels = job.IsFaulted ? null : job.Result;
        if (pixels != null)
        {
            Draw(ground, pixels);
            return true;
        }
        LogService.LogWarning($"[EmpireCraft][图外场景] 画不出来({_era})：{job.Exception?.GetBaseException().Message ?? "缺图块"}");
        Set(false);
        return false;
    }

    private static void Draw(SpriteRenderer ground, Color32[] pixels)
    {
        if (_object == null)
        {
            _object = new GameObject("EmpireCraftMapDesk");
            _renderer = _object.AddComponent<SpriteRenderer>();
        }
        if (_sprite != null) Object.Destroy(_sprite);
        if (_texture == null || _texture.width != _plan.Width || _texture.height != _plan.Height)
        {
            if (_texture != null) Object.Destroy(_texture);
            _texture = new Texture2D(_plan.Width, _plan.Height, TextureFormat.RGBA32, false)
                { name = "EmpireCraftMapDesk", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
        }
        _texture.SetPixels32(pixels);
        _texture.Apply(false);
        _sprite = Sprite.Create(_texture, new Rect(0f, 0f, _plan.Width, _plan.Height), new Vector2(0.5f, 0.5f), 1f / _plan.Unit, 0,
            SpriteMeshType.FullRect);
        _renderer.sprite = _sprite;
        // 最底的一层：地图上的东西(云、名牌、军队)探出图边时盖在案面上
        _renderer.sortingLayerID = SortingLayer.NameToID("Default");
        _renderer.sortingOrder = -30000;
        _object.layer = ground.gameObject.layer;
        Bounds bounds = ground.sprite.bounds;
        Vector3 center = ground.transform.TransformPoint(bounds.center);
        _object.transform.position = new Vector3(center.x, center.y, 1f);
        _object.SetActive(true);
    }

    private static void Hide()
    {
        _shown = null;
        _world = null;
        _job = null;
        if (_object != null) _object.SetActive(false);
        if (_renderer != null) _renderer.sprite = null;
        if (_sprite != null) Object.Destroy(_sprite);
        if (_texture != null) Object.Destroy(_texture);
        _sprite = null;
        _texture = null;
    }

    private static MapDeskComposer.Picture Load(string name)
    {
        Sprite sprite = SpriteTextureLoader.getSprite($"ui/mapscene/{_era}/{name}");
        Texture2D texture = sprite?.texture;
        if (texture == null || !texture.isReadable) return null;
        return new MapDeskComposer.Picture { Width = texture.width, Height = texture.height, Pixels = texture.GetPixels32() };
    }
}
