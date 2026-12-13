using System;
using System.Collections.Generic;
using EmpireCraft.Scripts.GeneralSystems;
using NeoModLoader.services;
using EmpireCraft.Scripts.UI.Shell;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Windows;

// 宗教的徽章：原版宗教旗的底与纹按本教的颜色上色、叠成一张(原版是两张图分别着色)；取不出像素的用类型的图标
public static class ReligionBadge
{
    private static readonly Dictionary<string, Sprite> Made = new();

    public static Sprite Of(Religion religion)
    {
        if (religion?.data == null) return ShellArt.Icon("temple");
        ColorAsset color = religion.getColor();
        Sprite ground = religion.getBackgroundSprite(), mark = religion.getIconSprite();
        if (color == null || ground == null || mark == null) return OfType(ReligionFaith.Of(religion));
        Color back = color.getColorMainSecond(), front = color.getColorBanner();
        string key = $"{ground.GetInstanceID()}|{mark.GetInstanceID()}|{ColorUtility.ToHtmlStringRGB(back)}|{ColorUtility.ToHtmlStringRGB(front)}";
        if (Made.TryGetValue(key, out Sprite made) && made != null) return made;
        try
        {
            made = Compose(ground, back, mark, front);
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][宗教徽章] 没叠成: {exception.Message}");
            made = OfType(ReligionFaith.Of(religion));
        }
        return Made[key] = made;
    }

    public static Sprite OfType(FaithType type) => ShellArt.Icon(type switch
    {
        FaithType.Church => "staff", FaithType.Islam => "tower", FaithType.Judaism => "book", FaithType.Dharmic => "water_wheel", FaithType.Sanjiao => "ding",
        FaithType.Shinto => "gentry", FaithType.Tengri => "sun", _ => "tablet"
    });

    private static Sprite Compose(Sprite ground, Color back, Sprite mark, Color front)
    {
        int width = Mathf.Max((int)ground.rect.width, (int)mark.rect.width), height = Mathf.Max((int)ground.rect.height, (int)mark.rect.height);
        var pixels = new Color[width * height];
        Lay(pixels, width, height, ground, back);
        Lay(pixels, width, height, mark, front);
        var texture = new Texture2D(width, height, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
        texture.SetPixels(pixels);
        texture.Apply();
        return Sprite.Create(texture, new Rect(0, 0, width, height), new Vector2(0.5f, 0.5f));
    }

    private static void Lay(Color[] into, int width, int height, Sprite sprite, Color tint)
    {
        Rect area = sprite.textureRect;
        int wide = (int)area.width, tall = (int)area.height;
        int left = (width - (int)sprite.rect.width) / 2 + (int)sprite.textureRectOffset.x, low = (height - (int)sprite.rect.height) / 2 + (int)sprite.textureRectOffset.y;
        Color[] from = Read(sprite.texture, area);
        for (int y = 0; y < tall; y++)
            for (int x = 0; x < wide; x++)
            {
                int px = left + x, py = low + y;
                if (px < 0 || py < 0 || px >= width || py >= height) continue;
                Color over = from[y * wide + x] * tint, under = into[py * width + px];
                float alpha = over.a + under.a * (1f - over.a);
                if (alpha <= 0f) continue;
                Color mixed = (over * over.a + under * (under.a * (1f - over.a))) / alpha;
                mixed.a = alpha;
                into[py * width + px] = mixed;
            }
    }

    // 原版图集多半不让直接读像素：先画到一张临时图上再读
    private static Color[] Read(Texture2D texture, Rect area)
    {
        if (texture.isReadable) return texture.GetPixels((int)area.x, (int)area.y, (int)area.width, (int)area.height);
        RenderTexture canvas = RenderTexture.GetTemporary(texture.width, texture.height, 0, RenderTextureFormat.ARGB32), before = RenderTexture.active;
        var copy = new Texture2D((int)area.width, (int)area.height, TextureFormat.RGBA32, false);
        try
        {
            Graphics.Blit(texture, canvas);
            RenderTexture.active = canvas;
            copy.ReadPixels(area, 0, 0);
            copy.Apply();
            return copy.GetPixels();
        }
        finally
        {
            RenderTexture.active = before;
            RenderTexture.ReleaseTemporary(canvas);
            UnityEngine.Object.Destroy(copy);
        }
    }
}
