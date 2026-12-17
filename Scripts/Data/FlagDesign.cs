using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace EmpireCraft.Scripts.Data;

// 自制国旗(旗帜与颜色窗口「自制」一档)：旗面怎么分、什么旗形花边、上头摆哪些图案与文字，随存档保存。
// 挂上以后当不变的用：改动一律先 Copy 再改、改完整个换掉(画好的图按 Signature 缓存，后台写存档也不会读到改了一半的)
public sealed class FlagDesign
{
    public const int MostItems = 14;

    public string layout = "plain";   // 旗面分割(见 FlagArt.DivisionNames)；"origin" = 起手那面旗去掉主纹
    public int a, b, c;               // 底色、第二色、第三色(0xRRGGBB)
    public string shape = "Plain";    // 旗形(见 FlagFinish.Shape)
    public string trim = "none";      // 花边：none border double meander clouds zigzag
    public int trimColor;
    // 从哪面旗起手的(照规则生成的那一面)：旗面、主纹都还能照着取；没有为空
    public FlagEntry origin;
    public List<FlagItem> items = new();   // 从下到上
    public bool ShouldSerializeorigin() => origin != null;

    private string _signature;

    public FlagDesign Copy()
    {
        FlagDesign copy = (FlagDesign)MemberwiseClone();
        copy._signature = null;
        copy.origin = origin?.Copy();
        copy.items = new List<FlagItem>();
        if (items != null)
            foreach (FlagItem item in items)
                if (item != null) copy.items.Add(item.Copy());
        return copy;
    }

    // 有没有跟着国号走的字
    public bool Live()
    {
        if (items != null)
            foreach (FlagItem item in items)
                if (item is { live: true, kind: FlagItem.Text }) return true;
        return false;
    }

    // 同一面旗同一个键(国号另算)
    public string Signature()
    {
        if (_signature != null) return _signature;
        StringBuilder all = new();
        all.Append(layout).Append('|').Append(a).Append('|').Append(b).Append('|').Append(c).Append('|').Append(shape).Append('|').Append(trim).Append('|').Append(trimColor);
        if (origin != null)
            all.Append("|o").Append(origin.civ).Append(',').Append(origin.stage).Append(',').Append(origin.realm).Append(',').Append(origin.dynasty).Append(',')
                .Append(origin.name).Append(',').Append(origin.ideology).Append(',').Append(origin.virtue).Append(',').Append(origin.shift).Append(',')
                .Append(origin.charge).Append(',').Append(origin.colorA).Append(',').Append(origin.colorB).Append(',').Append(origin.colorC).Append(',').Append(origin.colorD);
        if (items != null)
            foreach (FlagItem item in items)
                item?.Sign(all);
        ulong hash = 14695981039346656037UL, other = 7809847782465536322UL;
        for (int i = 0; i < all.Length; i++)
            unchecked
            {
                hash = (hash ^ all[i]) * 1099511628211UL;
                other = (other + all[i]) * 6364136223846793005UL + 1442695040888963407UL;
            }
        return _signature = hash.ToString("x16") + other.ToString("x16");
    }
}

// 旗上摆的一件：图案或文字。坐标、大小按 60×40 的旗面格
public sealed class FlagItem
{
    public const string Text = "text", Origin = "origin";

    public string kind = "";         // 图案名(见 FlagCharges)、"text" 文字、"origin" 起手那面旗的主纹
    public float x = 30f, y = 20f, size = 26f, turn;
    public bool flip, flop;         // 左右翻、上下翻
    public float stretch = 1f;       // 宽高比：2 = 拉宽一倍，0.5 = 拉高一倍；size 管短的那边
    public int color;                // -1 = 原色(只有 origin 有)
    public string holder = "none";   // 底托：none disc ring square shield
    public int back;                 // 底托的颜色
    // 文字：live 跟着国号走，不然写 text；font 空 = 小篆；glyphs 是取好的字形(64×64 一位遮罩，base64)，别的设备没有这款字体也画得出
    public bool live, vertical;
    public string text = "", font = "";
    public Dictionary<string, string> glyphs;

    public bool ShouldSerializeturn() => turn != 0f;
    public bool ShouldSerializeflip() => flip;
    public bool ShouldSerializeflop() => flop;
    public bool ShouldSerializestretch() => stretch != 1f;
    public bool ShouldSerializeback() => holder != "none";
    public bool ShouldSerializelive() => live;
    public bool ShouldSerializevertical() => vertical;
    public bool ShouldSerializetext() => !string.IsNullOrEmpty(text);
    public bool ShouldSerializefont() => !string.IsNullOrEmpty(font);
    public bool ShouldSerializeglyphs() => glyphs is { Count: > 0 };

    public FlagItem Copy()
    {
        FlagItem copy = (FlagItem)MemberwiseClone();
        if (glyphs != null) copy.glyphs = new Dictionary<string, string>(glyphs);
        return copy;
    }

    // 写出来的字：汉字至多四个，别的文字至多八个
    public string Words(string name) => Trim(live ? name : text);

    public static string Trim(string words)
    {
        if (string.IsNullOrEmpty(words)) return "";
        StringBuilder kept = new();
        bool wide = false;
        foreach (char ch in words)
        {
            if (char.IsWhiteSpace(ch) || char.IsControl(ch) || char.IsSurrogate(ch)) continue;
            wide |= Wide(ch);
            kept.Append(ch);
        }
        int most = wide ? 4 : 8;
        return kept.Length > most ? kept.ToString(0, most) : kept.ToString();
    }

    public static bool Wide(char ch) => ch >= 0x2E80;

    internal void Sign(StringBuilder all)
    {
        string F(float value) => value.ToString("0.##", CultureInfo.InvariantCulture);
        all.Append("|i").Append(kind).Append(',').Append(F(x)).Append(',').Append(F(y)).Append(',').Append(F(size)).Append(',').Append(F(turn)).Append(',')
            .Append(flip).Append(',').Append(color).Append(',').Append(holder).Append(',').Append(back);
        // 没拉没翻的不写，从前的旗键不变
        if (flop) all.Append(",v");
        if (stretch != 1f) all.Append(",s").Append(stretch.ToString("0.####", CultureInfo.InvariantCulture));
        if (kind != Text) return;
        all.Append(',').Append(live).Append(',').Append(vertical).Append(',').Append(text).Append(',').Append(font);
        if (glyphs == null) return;
        foreach (KeyValuePair<string, string> glyph in glyphs) all.Append(',').Append(glyph.Key).Append('=').Append(glyph.Value);
    }
}
