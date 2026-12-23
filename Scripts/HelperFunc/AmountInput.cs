using System;
using System.Globalization;

namespace EmpireCraft.Scripts.HelperFunc;

// 手填的数目：认逗号、空格和各语言的数量单位("35万"、"1.2億"、"3억"、"1.5M")，百分号略去。界面写数见 MoneyDisplay
public static class AmountInput
{
    private static readonly (string unit, double scale)[] Units =
    {
        ("万亿", 1e12), ("萬億", 1e12), ("亿", 1e8), ("億", 1e8), ("억", 1e8), ("万", 1e4), ("萬", 1e4), ("만", 1e4), ("千", 1e3), ("천", 1e3),
        ("B", 1e9), ("M", 1e6), ("K", 1e3)
    };

    public static bool TryParse(string typed, out double value)
    {
        value = 0d;
        if (string.IsNullOrWhiteSpace(typed)) return false;
        string text = typed.Replace(",", "").Replace("，", "").Replace("%", "").Replace("％", "").Replace("＋", "+").Replace("−", "-").Replace("－", "-")
            .Replace(" ", "").Replace("\u3000", "");
        double scale = 1d;
        foreach ((string unit, double size) in Units)
        {
            if (!text.EndsWith(unit, StringComparison.OrdinalIgnoreCase)) continue;
            text = text.Substring(0, text.Length - unit.Length);
            scale = size;
            break;
        }
        if (!double.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double number)) return false;
        value = number * scale;
        return !double.IsNaN(value) && !double.IsInfinity(value);
    }

    // 加减钮一按动多少：比现有的数小一位(35万 → 1万)，至少 least
    public static double Step(double value, double least = 1d)
    {
        double size = Math.Abs(value);
        return size < 10d ? least : Math.Max(least, Math.Pow(10d, Math.Floor(Math.Log10(size)) - 1d));
    }
}
