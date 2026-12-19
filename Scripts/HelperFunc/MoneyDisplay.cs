using System;
using System.Globalization;
using NeoModLoader.General;

namespace EmpireCraft.Scripts.HelperFunc;

public static class MoneyDisplay
{
    // 非中文一律按英文(别的语言加载器退回英文文字)
    public static string Format(double amount) => Format(amount, OverallHelperFunc.IsEnglishLanguage());

    public static string Format(double amount, bool english)
    {
        if (double.IsNaN(amount) || double.IsInfinity(amount)) return "0";
        double absolute = Math.Abs(amount), scale = 1d;
        string suffix = "";
        if (english)
        {
            if (absolute >= 1e9) { scale = 1e9; suffix = "B"; }
            else if (absolute >= 1e6) { scale = 1e6; suffix = "M"; }
            else if (absolute >= 1e3) { scale = 1e3; suffix = "K"; }
        }
        else
        {
            if (absolute >= 1e8) { scale = 1e8; suffix = LM.Get("money_unit_hundred_million"); }
            else if (absolute >= 1e4) { scale = 1e4; suffix = LM.Get("money_unit_ten_thousand"); }
        }
        return (amount / scale).ToString("0.##", CultureInfo.InvariantCulture) + suffix;
    }
}
