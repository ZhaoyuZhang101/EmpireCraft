using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Shell;

// 战役的号牌：一格框、里头是第几役，一座城打过几回的几格连着。画成小图存着用
public static class CampaignBadge
{
    private const int Side = 13, Step = 14;
    // 三乘五的数字，一行三位
    private static readonly int[] Digits = { 0x7B6F, 0x2C97, 0x73E7, 0x73CF, 0x5BC9, 0x79CF, 0x79EF, 0x7249, 0x7BEF, 0x7BCF };
    private static readonly Dictionary<string, Sprite> Made = new();

    // 画布上几格宽 → 参考稿像素
    public static float Width(int count) => (count * Step - 1) * 2f;

    public static Sprite Of(params (int no, Color32 color, bool on)[] items)
    {
        string key = string.Join("|", items.Select(item => $"{item.no},{item.color.r},{item.color.g},{item.color.b},{item.on}"));
        if (Made.TryGetValue(key, out Sprite sprite) && sprite != null) return sprite;
        if (Made.Count > 400) Made.Clear();
        int width = items.Length * Step - 1;
        var cells = new Color32[width * Side];
        void Dot(int x, int y, Color32 color)
        {
            if (x >= 0 && y >= 0 && x < width && y < Side) cells[(Side - 1 - y) * width + x] = color;
        }
        for (int i = 0; i < items.Length; i++)
        {
            int left = i * Step;
            for (int y = 0; y < Side; y++)
            for (int x = 0; x < Side; x++)
                Dot(left + x, y, x == 0 || y == 0 || x == Side - 1 || y == Side - 1 ? items[i].color : items[i].on ? ShellColors.Hex(0x4A3A16) : ShellColors.Cell);
            string text = items[i].no.ToString();
            int at = left + (Side - (text.Length * 4 - 1)) / 2;
            foreach (char digit in text)
            {
                int bits = Digits[digit - '0'];
                for (int bit = 0; bit < 15; bit++)
                    if ((bits >> (14 - bit) & 1) == 1) Dot(at + bit % 3, 4 + bit / 3, items[i].on ? ShellColors.Cream : ShellColors.Text);
                at += 4;
            }
        }
        var texture = new Texture2D(width, Side, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
        texture.SetPixels32(cells);
        texture.Apply(false, true);
        return Made[key] = Sprite.Create(texture, new Rect(0, 0, width, Side), new Vector2(0.5f, 0.5f));
    }
}
