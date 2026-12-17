using System;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;

namespace EmpireCraft.Scripts.GeneralSystems;

// 州名(用户 2026-12-17 转群友"这个州名还是用地名的头一个字吧，现在为了凹这个国号真的很难搞")：
// 以前州名直接用王国法理名，国号也取自它，改了国号州名就跟着变。现在两边分开——
//   · 手填了州名的照填的；
//   · 没填的取法理首府城名头一个字(洛阳→洛州、徐州→徐州)；不是汉字的城名用整个；
//   · 同文化的法理撞了同一个字：已经叫着的照旧，都还没定的大城先用，另一块退回法理名，再撞用整个城名。
// 起好就记在法理上，首府换了或改了名才重起，免得人口涨落名字来回变。
public static class PrefectureNaming
{
    public static string NameOf(KingdomTitle title)
    {
        if (title?.data == null) return null;
        return string.IsNullOrWhiteSpace(title.data.prefecture_name) ? AutoName(title) : title.data.prefecture_name;
    }

    // 不看手填的，自动起的是什么(界面上空着时的底字)
    public static string AutoName(KingdomTitle title)
    {
        KingdomTitleData data = title?.data;
        if (data == null) return null;
        City seat = title.title_capital;
        string town = seat != null && !seat.isRekt() ? seat.GetCityName()?.Trim() : null;
        if (string.IsNullOrEmpty(town)) return data.name;
        if (!string.Equals(data.prefecture_from, town, StringComparison.Ordinal))
        {
            data.prefecture_auto = Choose(title, town);
            data.prefecture_from = town;
        }
        return string.IsNullOrEmpty(data.prefecture_auto) ? data.name : data.prefecture_auto;
    }

    // 空着交还自动；后缀的"州"自己会加，填了也去掉
    public static void Set(KingdomTitle title, string name)
    {
        if (title?.data == null) return;
        name = name?.Trim() ?? "";
        if (name.Length > 1 && name.EndsWith("州", StringComparison.Ordinal)) name = name.Substring(0, name.Length - 1);
        title.data.prefecture_name = name;
        title.RefreshAdministrativeDivisionNames();
    }

    public static string Short(string town) =>
        !string.IsNullOrEmpty(town) && town[0] >= 0x4E00 && town[0] <= 0x9FFF ? town.Substring(0, 1) : town;

    // 返回空串：退回法理名
    private static string Choose(KingdomTitle title, string town)
    {
        string first = Short(town);
        if (!Contested(title, first, true)) return first;
        return string.IsNullOrWhiteSpace(title.data.name) || Contested(title, title.data.name, false) ? town : "";
    }

    private static bool Contested(KingdomTitle title, string name, bool bySize)
    {
        if (ModClass.KINGDOM_TITLE_MANAGER == null) return false;
        string culture = CultureService.GetEffectiveTitleCulture(title);
        int size = title.title_capital.getPopulationPeople();
        return ModClass.KINGDOM_TITLE_MANAGER.Any(other =>
        {
            if (other?.data == null || other == title || other.isRekt()) return false;
            City seat = other.title_capital;
            if (seat == null || seat.isRekt()) return false;
            string town = seat.GetCityName()?.Trim();
            bool manual = !string.IsNullOrWhiteSpace(other.data.prefecture_name);
            bool settled = manual || string.Equals(other.data.prefecture_from, town, StringComparison.Ordinal);
            string taken = manual ? other.data.prefecture_name
                : !settled ? Short(town)
                : string.IsNullOrEmpty(other.data.prefecture_auto) ? other.data.name : other.data.prefecture_auto;
            if (!string.Equals(taken, name, StringComparison.Ordinal)) return false;
            if (!settled && bySize)
            {
                int rival = seat.getPopulationPeople();
                if (rival < size || rival == size && other.id > title.id) return false;
            }
            return CultureService.GetEffectiveTitleCulture(other) == culture;
        });
    }
}
