using System;
using System.Collections.Generic;
using System.IO;
using NeoModLoader.services;
using Newtonsoft.Json;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 地图的一种风格(根目录 MapStyleRules.json，设置里的「地图风格」照先后选)。没写的项按这里的默认值，
// 默认值就是头一种「沉墨」：2026-12-13 起一直用的墨底、铜线、压暗国色。只认数，不碰世界对象
public sealed class MapStyle
{
    public string id = "";

    // 垫在地形与色块之间的颜色与浓淡(见 UI.Components.MapInkWash、MapReliefOverlay)
    public string wash = "#1A2222";
    public byte wash_alpha = 168;

    // 国色：明度 = floor + span·原来的明度，夹在 low~high；饱和度打折、封顶；色块多不透明
    public float floor = 0.3f, span = 0.34f, saturation = 0.85f, saturation_cap = 0.66f, low = 0.2f, high = 0.78f;
    public byte fill_alpha = 214;
    // 国境深处的国色剩几成(1 = 处处一样浓；小于 1 = 国色只在边界一带晕开)；挨着国界加深多少(1 = 原样)
    public float core = 1f, glow = 1f;

    // 城市：明度按 v·(city_gain − city_bend·v)
    public float city_gain = 0.92f, city_bend = 0.2f, city_saturation = 0.85f, city_warm = 0.14f;

    // 界线：国界的墨线、帝国外圈、藩国朝堂、战线两侧
    public string ink = "#1A1611", gold = "#C4A25C", copper = "#C66E3A", front = "#D6624E", front_dark = "#6E2219";
    // 道路往这个颜色靠几成(纸底上浅黄的路看不见)；国名用深色字
    public string road = "";
    public float road_share;
    public bool dark_names;

    // 水面：近岸、远海、浓淡、岸线；不写 water 就由墨色垫着
    public string water = "", water_deep = "", shore = "";
    public byte water_alpha = 255;

    // 纸底(写了就盖住原来的地形)与纸纹
    public string paper = "";
    public float paper_grain;

    // 地形起伏：背光、受光的浓淡，高处往哪个颜色偏多少；山怎么画(green 青绿、ink 水墨、hatch 斜线)；海上水纹、沿岸水线
    public float slope_shade, slope_light, highland_alpha;
    public string highland = "#28221C", peaks = "";
    public bool waves, rings;

    [JsonIgnore] public bool HasPaper => !string.IsNullOrEmpty(paper);
    // 底图要逐格画(水面、纸、山)；不要的只垫一层墨色
    [JsonIgnore] public bool HasSheet => HasPaper || !string.IsNullOrEmpty(water);
    [JsonIgnore] public bool HasRelief => slope_shade > 0f || slope_light > 0f || highland_alpha > 0f || !string.IsNullOrEmpty(peaks);

    // "#RRGGBB"；写错了用 fallback
    public static Color32 Hex(string text, Color32 fallback, byte alpha = 255)
    {
        if (text == null || text.Length != 7 || text[0] != '#' ||
            !int.TryParse(text.Substring(1), global::System.Globalization.NumberStyles.HexNumber, global::System.Globalization.CultureInfo.InvariantCulture, out int rgb))
            return fallback;
        return new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, alpha);
    }
}

public sealed class MapStyleRules
{
    public List<MapStyle> styles = new();

    public const string FileName = "MapStyleRules.json";
    // 设置里没有「地图风格」时用第二种(用户 2026-12-30 定：沉墨提亮加起伏)
    public const int Default = 1;
    private static MapStyleRules _config;

    public static MapStyleRules Config
    {
        get
        {
            if (_config != null) return _config;
            try
            {
                string path = Path.Combine(ModClass._declare.FolderPath, FileName);
                if (File.Exists(path)) _config = JsonConvert.DeserializeObject<MapStyleRules>(File.ReadAllText(path));
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][地图] {FileName} 读取失败，按沉墨画：{exception.Message}");
            }
            _config ??= new MapStyleRules();
            _config.styles ??= new List<MapStyle>();
            _config.styles.RemoveAll(style => style == null);
            if (_config.styles.Count == 0) _config.styles.Add(new MapStyle());
            return _config;
        }
    }

    public MapStyle At(int index) => styles[Mathf.Clamp(index, 0, styles.Count - 1)];
}
