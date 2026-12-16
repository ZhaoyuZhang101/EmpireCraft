using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GeneralSystems.Flags;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Components;

// 自制国旗写字用的字体：列出本机有哪些，把一个字取成 64×64 的一位遮罩(存进存档，见 FlagGlyphs)。只在主线程用
public static class FlagGlyphCapture
{
    private static readonly Dictionary<string, Font> Fonts = new();

    // 可挑的字体(字体名、显示的叫法)：空名是小篆(随模组带)；传统书体在前，其余在后
    public static List<(string name, string label)> Choices()
    {
        List<(string, string)> list = new() { ("", LM.Get("font_style_seal_small")) };
        foreach ((string name, string styleKey) in TerritoryFontSettings.TraditionalFonts())
            if (name != BundledTerritoryFonts.ShuoWen) list.Add((name, LM.Get(styleKey)));
        foreach (string name in TerritoryFontSettings.OtherFonts()) list.Add((name, name));
        return list;
    }

    public static bool[] Capture(string fontName, char ch)
    {
        // 小篆字库没收的字：用铭牌选定的那款字体补
        if (string.IsNullOrEmpty(fontName)) fontName = TerritoryFontSettings.ResolveFontName() ?? TerritoryFontSettings.TraditionalFonts().Select(item => item.name).FirstOrDefault() ?? "SimSun";
        BundledFont bundled = BundledTerritoryFonts.Find(fontName);
        if (bundled != null)
        {
            if (bundled.Load() == null || !bundled.TryAdapt(ch.ToString(), false, out string shown)) return null;
            ch = shown[0];
            if (bundled.Baked is { } baked)
            {
                if (!baked.TryGlyph(ch, out BakedGlyphFont.Glyph glyph)) return null;
                baked.Flush();
                Rect uv = glyph.Uv;
                return Lay(baked.Atlas, new Vector2(uv.xMin, uv.yMin), new Vector2(uv.xMax, uv.yMin), new Vector2(uv.xMin, uv.yMax),
                    glyph.Width, glyph.Height, glyph.Top, ch);
            }
        }
        Font font = bundled != null ? bundled.Font : OsFont(fontName);
        if (font == null) return null;
        const int size = 64;
        font.RequestCharactersInTexture(ch.ToString(), size, FontStyle.Normal);
        if (!font.GetCharacterInfo(ch, out CharacterInfo info, size, FontStyle.Normal) || info.glyphWidth <= 0 || info.glyphHeight <= 0) return null;
        return Lay(font.material == null ? null : font.material.mainTexture, info.uvBottomLeft, info.uvBottomRight, info.uvTopLeft,
            info.glyphWidth / (float)size, info.glyphHeight / (float)size, info.maxY / (float)size, ch);
    }

    private static Font OsFont(string name)
    {
        if (Fonts.TryGetValue(name, out Font known) && known != null) return known;
        // 翻字体页会一款款建：留三十来款，多了清掉重来
        if (Fonts.Count > 32)
        {
            foreach (Font old in Fonts.Values)
                if (old != null) UnityEngine.Object.Destroy(old);
            Fonts.Clear();
        }
        return Fonts[name] = Font.CreateDynamicFontFromOSFont(name, 64);
    }

    // 字形(宽、高、顶离基线，按字号为 1)摆进 64 见方：汉字居中，别的文字落在同一条底线上
    private static bool[] Lay(Texture atlas, Vector2 origin, Vector2 right, Vector2 up, float width, float height, float top, char ch)
    {
        if (atlas == null || width <= 0f || height <= 0f) return null;
        const int cell = FlagGlyphs.Size;
        bool wide = FlagItem(ch);
        float em = wide ? Mathf.Min(62f, 62f / Mathf.Max(width, height)) : Mathf.Min(54f, 62f / width);
        int w = Mathf.Clamp(Mathf.RoundToInt(width * em), 1, cell), h = Mathf.Clamp(Mathf.RoundToInt(height * em), 1, cell);
        int left = (cell - w) / 2, above = wide ? (cell - h) / 2 : Mathf.Clamp(Mathf.RoundToInt(50f - top * em), 0, cell - h);
        Vector2 across = right - origin, rise = up - origin;
        Vector2 low = Vector2.Min(Vector2.Min(origin, right), Vector2.Min(up, right + rise));
        Vector2 high = Vector2.Max(Vector2.Max(origin, right), Vector2.Max(up, right + rise));
        int pw = Mathf.Max(1, Mathf.RoundToInt((high.x - low.x) * atlas.width)), ph = Mathf.Max(1, Mathf.RoundToInt((high.y - low.y) * atlas.height));
        Color32[] pixels = Read(atlas, low, high - low, pw, ph);
        bool[] mask = new bool[cell * cell];
        bool any = false;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int sum = 0;
                for (int j = 0; j < 2; j++)
                    for (int i = 0; i < 2; i++)
                    {
                        Vector2 spot = origin + across * ((x + 0.25f + i * 0.5f) / w) + rise * (1f - (y + 0.25f + j * 0.5f) / h) - low;
                        int px = Mathf.Clamp((int)(spot.x / (high.x - low.x) * pw), 0, pw - 1), py = Mathf.Clamp((int)(spot.y / (high.y - low.y) * ph), 0, ph - 1);
                        sum += pixels[py * pw + px].a;
                    }
                if (sum < 440) continue;
                mask[(above + y) * cell + left + x] = true;
                any = true;
            }
        return any ? mask : null;
    }

    private static bool FlagItem(char ch) => Data.FlagItem.Wide(ch);

    // 字体贴图不可读：只把这个字那一小块拷到渲染贴图上再读回
    private static Color32[] Read(Texture atlas, Vector2 at, Vector2 span, int width, int height)
    {
        RenderTexture target = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear), before = RenderTexture.active;
        Texture2D copy = new(width, height, TextureFormat.RGBA32, false);
        try
        {
            Graphics.Blit(atlas, target, span, at);
            RenderTexture.active = target;
            copy.ReadPixels(new Rect(0, 0, width, height), 0, 0);
            copy.Apply(false);
            return copy.GetPixels32();
        }
        finally
        {
            RenderTexture.active = before;
            RenderTexture.ReleaseTemporary(target);
            UnityEngine.Object.Destroy(copy);
        }
    }
}
