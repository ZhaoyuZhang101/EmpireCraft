using System;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;

namespace EmpireCraft.Scripts.GeneralSystems;

// 帝国号不用地名(用户 2026-11-08 截图"岭西朝"："为什么华夏会出现省份或者城市名为帝国名的情况""这种应该是绝对避免的"，
// "国号应当和法理绑死，帝国号也是，除了美号")：
//   · 帝国号只能是所绑帝国法理的名字、自家发家的王国法理名，或美号；城名、行政区(道、省、路)名一律不当帝国号；
//   · 王国法理照旧可以叫地名(汉代有济南国、河间国)，王国国号跟着法理走，只是称帝时不拿它当帝国号；
//   · 王国法理生成时名字取自城名、或当时所属行政区的名字，记下 place_name，那个行政区没了也认得出来。
public static partial class RealmNamingSystem
{
    // 单字的汉名是古国名(吴、蜀、魏)，哪座城、哪个州恰好也叫这个也不算地名
    private static bool StateName(string plain) => plain.Length == 1 && plain[0] >= 0x4E00 && plain[0] <= 0x9FFF;

    // 这个名字是不是地名：现存的城名、现存行政区的名字、照地名起的王国法理名
    public static bool IsPlaceName(string name)
    {
        string plain = EmpireCoreManager.NormalizeCoreName(name);
        if (string.IsNullOrWhiteSpace(plain) || World.world == null || StateName(plain)) return false;
        if (LivePlaceNames().Contains(plain)) return true;
        return ModClass.KINGDOM_TITLE_MANAGER != null &&
               ModClass.KINGDOM_TITLE_MANAGER.Any(title => title?.data != null && title.data.place_name &&
                                                          string.Equals(EmpireCoreManager.NormalizeCoreName(title.data.name), plain, StringComparison.Ordinal));
    }

    // 现存的城名、行政区名(IsPlaceName 与 MarkPlaceTitles 共用)
    private static global::System.Collections.Generic.HashSet<string> LivePlaceNames()
    {
        var names = new global::System.Collections.Generic.HashSet<string>(StringComparer.Ordinal);
        if (World.world == null) return names;
        foreach (City city in World.world.cities?.list ?? Enumerable.Empty<City>())
            if (city?.data != null && !city.isRekt())
                names.Add(EmpireCoreManager.NormalizeCoreName(city.GetCityName()));
        foreach (Kingdom kingdom in World.world.kingdoms?.list ?? Enumerable.Empty<Kingdom>())
            if (kingdom?.data != null && !kingdom.isRekt() && kingdom.IsAdministrativeKingdomType() &&
                // 汉制的州名取自王国法理(见 KingdomExtension.ProvinceFront)，是州随国名，不是国随地名
                !kingdom.NamedByTitle())
                names.Add(EmpireCoreManager.NormalizeCoreName(kingdom.EnsureKingdomCoreName()));
        names.Remove("");
        return names;
    }

    // 补记地名(用户 2026-12-12 "而是用的城市名称")：王国法理生成时只认得当时现存的行政区名；行政区后来才起这个名(设某路)、
    // 或后来改了名(淮南路分成淮南东路、西路)，法理上的"淮南"就当成了古国名，篡位定号、裂土称帝拿它当了国号。
    // 每年一检(见 CapitalLossNamingSystem.TryYearlyScan)，规则同法理生成、改名时(见 KingdomTitle：首府没有古国名、名字是地名)
    public static void MarkPlaceTitles()
    {
        if (World.world == null || ModClass.KINGDOM_TITLE_MANAGER == null) return;
        var names = LivePlaceNames();
        foreach (KingdomTitle title in ModClass.KINGDOM_TITLE_MANAGER)
        {
            if (title?.data == null || title.data.place_name || title.title_capital?.HasKingdomName() == true) continue;
            string plain = EmpireCoreManager.NormalizeCoreName(title.data.name);
            if (!StateName(plain) && names.Contains(plain)) title.data.place_name = true;
        }
    }

    // 王国法理名能不能当帝国号
    public static bool PlaceTitle(KingdomTitle title) =>
        title?.data != null && (title.data.place_name || IsPlaceName(title.data.name));
}
