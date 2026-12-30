using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;

namespace EmpireCraft.Scripts.GeneralSystems;

// 外来的人落脚多年以后随了当地(维京、迁来的蛮族共用)：先改奉当地的教，再随当地文化
public static class SettledFolk
{
    // 归化完了返回 true；blended：眼下随了哪一种文化，没随为 null
    public static bool Blend(Kingdom kingdom, string culture, Func<bool> converts, Func<bool> blends, out string blended)
    {
        blended = null;
        if (CultureService.GetRealmCulture(kingdom) != culture) return true;
        Religion local = LocalFaith(kingdom);
        if (local != null && local != kingdom.religion)
        {
            if (converts()) ReligionConversionSystem.Convert(kingdom, local, kingdom.religion);
            return false;
        }
        if (!blends()) return false;
        string around = CultureService.GetMainCulture(kingdom.capital, initialize: false);
        if (!CultureService.IsValidCulture(around) || around == culture || !CultureService.SetRealmCulture(kingdom, around, updatePoliticalSystem: true)) return false;
        blended = around;
        return true;
    }

    // 四邻与本国各城里奉得最多的教
    private static Religion LocalFaith(Kingdom kingdom) => kingdom.cities.Concat(kingdom.cities.SelectMany(city => city.neighbours_cities ?? Enumerable.Empty<City>()))
        .Where(city => Merchants.Alive(city) && city != kingdom.capital && city.religion?.data != null).GroupBy(city => city.religion)
        .OrderByDescending(group => group.Count()).FirstOrDefault()?.Key;
}
