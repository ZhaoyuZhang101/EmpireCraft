using System.Collections.Generic;
using EmpireCraft.Scripts.GameLibrary;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.UI.Components;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Shell;

// 新界面的图：一套图标(ui/shell/*，Tools/IconForge/shell_forge.py 导出)、灰掉的图标、像素饼图与表盘、国旗色
public static class ShellArt
{
    public static readonly Color32 DefaultNation = ShellColors.Hex(0x6B2A20);

    private static readonly Dictionary<string, Sprite> Dimmed = new();
    private static readonly Dictionary<string, Sprite> Discs = new();

    // 名字不带斜杠的取 ui/shell 里的一套；带斜杠或别处的照原路径取
    public static Sprite Icon(string name)
    {
        if (string.IsNullOrEmpty(name)) return null;
        Sprite sprite = name.IndexOf('/') < 0 ? SpriteTextureLoader.getSprite("ui/shell/" + name) : null;
        IconReel.Know(name, sprite);
        return sprite != null ? sprite : SpriteTextureLoader.getSprite(name);
    }

    public static Sprite Emblem(PartyIdeology ideology, string culture = null) =>
        SpriteTextureLoader.getSprite(IdeologyTraitIcons.Path(ideology, culture));

    // 政党：旗库里有挂了这个理念的旗，党徽用它的圆徽(见 KingdomFlagSystem.PartyBadge)
    public static Sprite Emblem(FixedFaction faction, Kingdom realm = null) => faction == null ? null
        : faction.IsParty && realm != null && KingdomFlagSystem.PartyBadge(realm, PartySystem.LeaningOf(faction)) is { } badge ? badge
        : Emblem(PartySystem.LeaningOf(faction), realm == null ? null : FactionEditor.CultureOf(realm));

    public static Color32 ColorOf(FixedFaction faction) =>
        faction == null ? ShellColors.Blank : (Color32)UIHelper.IdeologyColor(PartySystem.LeaningOf(faction));

    // 国旗底色：挂生成旗的取旗面底色，别的取国色；太亮太暗的收一收，字才压得住
    public static Color32 Nation(Kingdom kingdom)
    {
        if (kingdom?.data == null) return DefaultNation;
        return Tone(KingdomFlagSystem.PixelsOf(kingdom)?.Ground ?? (Color32)(kingdom.getColor()?.getColorMain() ?? (Color)DefaultNation));
    }

    // 沿革里那面旗的国色
    public static Color32 Nation(EmpireCraft.Scripts.Data.FlagEntry flag) =>
        KingdomFlagSystem.PixelsOf(flag)?.Ground is Color32 ground ? Tone(ground) : DefaultNation;

    private static Color32 Tone(Color32 color)
    {
        Color.RGBToHSV(color, out float hue, out float saturation, out float value);
        return Color.HSVToRGB(hue, Mathf.Min(saturation, 0.78f), Mathf.Clamp(value, 0.28f, 0.5f));
    }

    // 灰掉的图标：去色八成半、亮度减半(参考稿的 grayscale(.85) brightness(.5))；贴图读不出像素的用原图(调用方自己压暗)
    public static Sprite Dim(Sprite source)
    {
        if (source == null) return null;
        string key = source.name + source.GetInstanceID();
        if (Dimmed.TryGetValue(key, out Sprite made) && made != null) return made;
        Texture2D from = source.texture;
        if (from == null || !from.isReadable) return null;
        Rect area = source.rect;
        int width = (int)area.width, height = (int)area.height;
        Color[] pixels = from.GetPixels((int)area.x, (int)area.y, width, height);
        for (int i = 0; i < pixels.Length; i++)
        {
            Color pixel = pixels[i];
            float grey = pixel.r * 0.3f + pixel.g * 0.59f + pixel.b * 0.11f;
            pixels[i] = new Color(Mathf.Lerp(pixel.r, grey, 0.85f) * 0.5f, Mathf.Lerp(pixel.g, grey, 0.85f) * 0.5f,
                Mathf.Lerp(pixel.b, grey, 0.85f) * 0.5f, pixel.a);
        }
        return Dimmed[key] = MakeSprite(pixels, width, height);
    }

    private static Sprite MakeSprite(Color[] pixels, int width, int height)
    {
        var texture = new Texture2D(width, height, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
        texture.SetPixels(pixels);
        texture.Apply();
        return Sprite.Create(texture, new Rect(0, 0, width, height), new Vector2(0.5f, 0.5f));
    }

    // 像素饼图(hole > 0 是环)：逐格判角度，外圈深描边，上沿提亮、下沿压暗，扇区之间压一道暗线。边长 2r+6 格
    public static Sprite Pie(IReadOnlyList<(float share, Color32 color)> parts, int radius, int hole = 0)
    {
        float total = 0f;
        var key = new global::System.Text.StringBuilder("p").Append(radius).Append('|').Append(hole);
        foreach ((float share, Color32 color) in parts) total += Mathf.Max(0f, share);
        if (total <= 0f) return null;
        var edges = new float[parts.Count + 1];
        for (int i = 0; i < parts.Count; i++)
        {
            edges[i + 1] = edges[i] + Mathf.Max(0f, parts[i].share) / total;
            key.Append('|').Append(Mathf.RoundToInt(edges[i + 1] * 720f)).Append(ColorUtility.ToHtmlStringRGB(parts[i].color));
        }
        edges[parts.Count] = 1f;
        return Disc(key.ToString(), 2 * radius + 6, (x, y, size) =>
        {
            float centre = (size - 1) / 2f, distance = Mathf.Sqrt((x - centre) * (x - centre) + (y - centre) * (y - centre));
            if (distance > radius + 1.5f || hole > 0 && distance < hole - 1.5f) return Color.clear;
            if (distance > radius || hole > 0 && distance < hole) return new Color32(16, 14, 11, 255);
            float turn = Mathf.Repeat(Mathf.Atan2(x - centre, centre - y) / (2f * Mathf.PI), 1f);
            int at = 0;
            while (at < parts.Count - 1 && turn >= edges[at + 1]) at++;
            float seam = Mathf.Min(turn - edges[at], edges[at + 1] - turn) * 2f * Mathf.PI * distance;
            float scale = parts.Count > 1 && seam < 0.75f ? 0.45f : distance > radius - 2f ? y < centre ? 1.16f : 0.8f : 1f;
            return ShellColors.Shade(parts[at].color, scale);
        });
    }

    // 半圆表盘：五段从绿到红，指针指 value(0 宽 ~ 1 严)
    public static Sprite Gauge(float value)
    {
        int step = Mathf.RoundToInt(Mathf.Clamp01(value) * 60f);
        Color32[] scale = { ShellColors.Hex(0x5F8F50), ShellColors.Hex(0x8C9A4C), ShellColors.Hex(0xB08A3E), ShellColors.Hex(0xB96A35), ShellColors.Hex(0xA5432F) };
        float angle = Mathf.PI * (1f - step / 60f);
        return Disc("g" + step, 92, (x, y, _) =>
        {
            float dx = x - 45.5f, dy = 47f - y, distance = Mathf.Sqrt(dx * dx + dy * dy);
            if (y >= 52) return Color.clear;
            if (distance < 4.5f) return distance > 3.5f ? new Color32(16, 14, 11, 255) : ShellColors.RingOn;
            float along = dx * Mathf.Cos(angle) + dy * Mathf.Sin(angle), off = Mathf.Abs(dx * Mathf.Sin(angle) - dy * Mathf.Cos(angle));
            if (along > 0f && along < 36f && off < 1f) return ShellColors.Text;
            if (distance < 28f || distance > 44f || dy < 0f) return Color.clear;
            float share = 1f - Mathf.Atan2(dy, dx) / Mathf.PI;
            float seam = Mathf.Abs(share * 5f - Mathf.Round(share * 5f)) * distance * Mathf.PI / 5f;
            if (distance > 43f || distance < 29f || seam < 0.7f && share > 0.05f && share < 0.95f) return new Color32(16, 14, 11, 255);
            return scale[Mathf.Clamp((int)(share * 5f), 0, 4)];
        });
    }

    // 逐格画一张方图(y 向下)，按键缓存
    private static Sprite Disc(string key, int size, global::System.Func<int, int, int, Color32> paint)
    {
        if (Discs.TryGetValue(key, out Sprite made) && made != null) return made;
        if (Discs.Count > 160)
        {
            foreach (Sprite old in Discs.Values)
                if (old != null) Object.Destroy(old.texture);
            Discs.Clear();
        }
        var pixels = new Color[size * size];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
                pixels[(size - 1 - y) * size + x] = paint(x, y, size);
        return Discs[key] = MakeSprite(pixels, size, size);
    }
}
