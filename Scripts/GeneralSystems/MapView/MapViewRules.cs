using System;
using System.IO;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.GeneralSystems;

// 地图显示的数值(根目录 MapViewRules.json)。只认数，不碰世界对象。
public sealed class MapViewRules
{
    // 路网随远近变淡(见 UI.Components.RoadOverlay；用户 2026-12-19 "缩放得越广道路越淡"，问答定"拉到最远完全消失")：
    // 一格占屏幕像素不少于 road_fade_full 时照原样画，到 road_fade_gone 及以下不画，中间按比例变淡
    public float road_fade_full = 2f, road_fade_gone = 0.7f;

    // 0~1：一格占 pixelsPerTile 个屏幕像素时路网的浓淡
    public float RoadFade(float pixelsPerTile)
    {
        if (road_fade_full <= road_fade_gone) return pixelsPerTile >= road_fade_full ? 1f : 0f;
        return Math.Max(0f, Math.Min(1f, (pixelsPerTile - road_fade_gone) / (road_fade_full - road_fade_gone)));
    }

    public const string FileName = "MapViewRules.json";
    private static MapViewRules _config;

    public static MapViewRules Config
    {
        get
        {
            if (_config != null) return _config;
            try
            {
                string path = Path.Combine(ModClass._declare.FolderPath, FileName);
                if (File.Exists(path)) _config = JsonConvert.DeserializeObject<MapViewRules>(File.ReadAllText(path));
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][地图] {FileName} 读取失败，按默认数值：{exception.Message}");
            }
            return _config ??= new MapViewRules();
        }
    }
}
