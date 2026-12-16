using System;
using System.Collections.Generic;
using EmpireCraft.Scripts.Data;

namespace EmpireCraft.Scripts.GeneralSystems.Flags;

// 自制国旗上的字形：小篆用随模组带的字库(FlagKit)；别的字体由游戏端(Capture，见 FlagGlyphCapture)从本机字体取成 64×64 的一位遮罩，
// 存进那一件的 glyphs 里随存档走，服务器、手机、没装这款字体的电脑都照遮罩画。纯 C#
public static class FlagGlyphs
{
    public const int Size = 64;
    // 取一个字的字形(字体名、字)：主线程调，取不到给 null。没有界面的服务器不填
#if EC_SERVER
    public static Func<string, char, bool[]> Capture;
#else
    public static Func<string, char, bool[]> Capture = UI.Components.FlagGlyphCapture.Capture;
#endif
    private static readonly HashSet<string> Failed = new();

    // 这一件里某个字的遮罩、宽高、一个字框合多少像素
    public static (bool[] mask, int w, int h, int em) Find(FlagItem item, char ch)
    {
        if (item.glyphs != null && item.glyphs.TryGetValue(ch.ToString(), out string packed) && Unpack(packed) is { } mask) return Tight(mask, FlagItem.Wide(ch));
        FlagMask seal = FlagKit.HasSeal(ch) ? FlagKit.Get("seal:" + ch) : null;
        return seal == null ? (null, 0, 0, 0) : (seal.Sil, seal.Width, seal.Height, (int)(FlagKit.GlyphPx * 0.95));
    }

    // 汉字照整个字框摆；别的文字宽窄不一，左右空白去掉(上下留着，各字底线才对得齐)
    private static (bool[], int, int, int) Tight(bool[] mask, bool wide)
    {
        if (wide) return (mask, Size, Size, Size);
        int x0 = Size, x1 = -1;
        for (int i = 0; i < mask.Length; i++)
            if (mask[i])
            {
                x0 = Math.Min(x0, i % Size);
                x1 = Math.Max(x1, i % Size);
            }
        if (x1 < x0) return (null, 0, 0, 0);
        int w = x1 - x0 + 1;
        bool[] cut = new bool[w * Size];
        for (int y = 0; y < Size; y++) Array.Copy(mask, y * Size + x0, cut, y * w, w);
        return (cut, w, Size, Size);
    }

    // 缺的字形补上(改了字、换了字体、国号变了)：不缺照原样返回同一个对象；补了返回新的一份
    public static FlagDesign Fill(FlagDesign design, string name)
    {
        if (design?.items == null || Capture == null) return design;
        FlagDesign filled = null;
        for (int i = 0; i < design.items.Count; i++)
        {
            if (design.items[i] is not { kind: FlagItem.Text } item) continue;
            string font = item.font ?? "";
            foreach (char ch in item.Words(name))
            {
                if (font.Length == 0 && FlagKit.HasSeal(ch)) continue;
                FlagItem now = (filled ?? design).items[i];
                string key = ch.ToString();
                if (now.glyphs != null && now.glyphs.ContainsKey(key) || Failed.Contains(font + "|" + key)) continue;
                bool[] mask = null;
                try
                {
                    mask = Capture(font, ch);
                }
                catch (Exception)
                {
                    // 这款字体取不出这个字：照小篆画，小篆也没有就空着
                }
                if (mask == null)
                {
                    Failed.Add(font + "|" + key);
                    continue;
                }
                filled ??= design.Copy();
                (filled.items[i].glyphs ??= new Dictionary<string, string>())[key] = Pack(mask);
            }
        }
        return filled ?? design;
    }

    public static string Pack(bool[] mask)
    {
        byte[] bits = new byte[Size * Size / 8];
        for (int i = 0; i < Size * Size; i++)
            if (mask[i]) bits[i >> 3] |= (byte)(1 << (i & 7));
        return Convert.ToBase64String(bits);
    }

    public static bool[] Unpack(string packed)
    {
        if (string.IsNullOrEmpty(packed)) return null;
        byte[] bits;
        try
        {
            bits = Convert.FromBase64String(packed);
        }
        catch (FormatException)
        {
            return null;
        }
        if (bits.Length != Size * Size / 8) return null;
        bool[] mask = new bool[Size * Size];
        for (int i = 0; i < mask.Length; i++) mask[i] = (bits[i >> 3] & (1 << (i & 7))) != 0;
        return mask;
    }
}
