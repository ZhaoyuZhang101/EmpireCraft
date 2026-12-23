using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.System;

namespace EmpireCraft.Scripts.GeneralSystems;

// 王朝出身：立国那一家是哪一族。只在立国、外姓篡位时记，之后改俗、融合、换国家文化都不改它
// (统治文化、开国文化会随融合改写，认不出"入主起家、后来同化了"的)。存 EmpireData.dynasty_origin_culture。
// 用处：异族入主的王朝没有"名奉天子"的底子，垮了直接解体，不成霸府时局(见 HegemonCourt.Reigns、ForeignCollapse)
public static class DynastyOrigin
{
    private const string Huaxia = "Huaxia";

    private static bool Alive(City city) => city?.data != null && !city.isRekt();

    // 立国；continuing 不为空是同一帝国换了中央接续
    public static void OnFounded(Empire empire, string culture, Empire continuing)
    {
        if (empire?.data == null) return;
        if (continuing?.data != null) Copy(continuing, empire);
        else empire.data.dynasty_origin_culture = CultureService.IsValidCulture(culture) ? culture : "";
    }

    public static void Copy(Empire from, Empire to)
    {
        to.data.dynasty_origin_culture = from.data.dynasty_origin_culture;
        to.data.dynasty_origin_foreign = from.data.dynasty_origin_foreign;
    }

    // 外姓篡位：换了一家，照新君那一族重记
    public static void OnUsurped(Empire empire, SpecificClan former, Actor usurper)
    {
        if (empire?.data == null) return;
        Remember(empire, former);
        string culture = CultureService.GetPersonCulture(PersonView.Of(usurper));
        if (CultureService.IsValidCulture(culture)) empire.data.dynasty_origin_culture = culture;
        empire.data.dynasty_origin_foreign = false;
    }

    // 亡国、失国的那一族是不是异族，记在宗族上：遗民打前朝旗号时跳过它(见 RealmNamingSystem.FormerDynasty)
    public static void Remember(Empire empire, SpecificClan clan)
    {
        if (clan != null && Foreign(empire)) clan.foreign_house = true;
    }

    // 旧档没有记录：统治文化还在的照它；已融合完的(统治文化就是制度文化)认不出原来是哪一族，只记是异族
    public static void Infer(EmpireData data)
    {
        if (data == null || !string.IsNullOrEmpty(data.dynasty_origin_culture)) return;
        data.dynasty_origin_culture = !string.IsNullOrEmpty(data.conquest_founder_culture) ? data.conquest_founder_culture : data.ruling_culture ?? "";
        data.dynasty_origin_foreign = data.composite_identity_adopted_timestamp >= 0d && !string.IsNullOrEmpty(data.institutional_culture) &&
                                      data.ruling_culture == data.institutional_culture;
    }

    // 异族王朝：治下最多的是华夏一线的城，王朝却不是那一族起家的。同化了也算
    public static bool Foreign(Empire empire)
    {
        if (empire?.data == null) return false;
        string native = NativeCulture(empire);
        if (InstitutionSystem.GetCultureLine(native) != Huaxia) return false;
        if (empire.data.dynasty_origin_foreign) return true;
        string origin = empire.data.dynasty_origin_culture;
        return CultureService.IsValidCulture(origin) && !CultureService.SameKin(origin, native);
    }

    // 治下占城最多的文化
    public static string NativeCulture(Empire empire)
    {
        var counts = new Dictionary<string, int>();
        foreach (City city in EmpireMembershipService.EnumerateCities(empire))
        {
            string culture = CultureService.GetMainCulture(city, initialize: false);
            if (!CultureService.IsValidCulture(culture)) continue;
            counts.TryGetValue(culture, out int count);
            counts[culture] = count + 1;
        }
        return counts.Count == 0 ? "" : counts.OrderByDescending(pair => pair.Value).ThenBy(pair => pair.Key, StringComparer.Ordinal).First().Key;
    }

    // 这座城是王朝本族的
    public static bool OwnPeople(City city, Empire empire, string native)
    {
        string culture = Alive(city) ? CultureService.GetMainCulture(city, initialize: false) : "";
        if (!CultureService.IsValidCulture(culture)) return true;
        return empire.data.dynasty_origin_foreign ? !CultureService.SameKin(culture, native)
            : CultureService.SameKin(culture, empire.data.dynasty_origin_culture);
    }
}
