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

    // 拉远后的小城标(见 UI.Components.CityMarkers)：一格占的屏幕像素到这个数才画首府、都会、大城，再到下一个数才全画。
    // 地图大小差得远，按看全整张图时的几倍定，夹在上下限之间；小地图看全图时也全画得下
    public float marker_major_whole = 1.2f, marker_major_min = 1f, marker_major_max = 1.6f;
    public float marker_all_whole = 2f, marker_all_min = 1.6f, marker_all_max = 2.4f;

    // 城标画多大(1 = 图集原样)：首府与兵牌的圆徽差不多大，不盖住兵牌和国名
    public float marker_scale = 0.55f;

    // 0 只画首都，1 加首府、都会、大城，2 全画。whole 是看全整张图时一格占的像素
    public int MarkerLevel(float pixelsPerTile, float whole)
    {
        float major = Math.Max(marker_major_min, Math.Min(marker_major_max, whole * marker_major_whole));
        float all = Math.Max(marker_all_min, Math.Min(marker_all_max, whole * marker_all_whole));
        return pixelsPerTile >= all ? 2 : pixelsPerTile >= major ? 1 : 0;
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
