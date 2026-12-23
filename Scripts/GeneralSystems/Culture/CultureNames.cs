using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems.WorldMap;
using EmpireCraft.Scripts.Layer;

namespace EmpireCraft.Scripts.GeneralSystems;

// 法理在各文化里的名字：王国法理、帝国法理都能给每种文化各配一个名，眼下是什么文化就用什么名
// (用户 2026-12-23 "金的法理，漢名是金，游牧名是女真""配置好了什么文化就用什么名字")；没配的照旧。
// 王国法理的名记在 title_name_history，帝国法理的记在 name_history。外族王朝改用汉制定国号也先看这里(见 CompositeEmpireService)。
// 世界地图各地区、帝国法理的名写在 WorldMaps/cities.json 与时代文件的 names 里；旧存档读档时照眼下的名字对上补一遍
public static class CultureNames
{
    private static Dictionary<string, string> Book(object group) => group switch
    {
        KingdomTitle title => title.data?.title_name_history,
        EmpireCore core => core.name_history,
        _ => null
    };

    public static string CultureOf(object group) => group switch
    {
        KingdomTitle title => CultureService.GetEffectiveTitleCulture(title),
        EmpireCore core => core.default_culture,
        _ => null
    };

    private static string NameOf(object group) => group switch
    {
        KingdomTitle title => title.data?.name,
        EmpireCore core => EmpireCoreManager.NormalizeCoreName(core.name),
        _ => null
    };

    // 给这种文化配的名字；没配为 null
    public static string Of(object group, string culture) =>
        CultureService.IsValidCulture(culture) && Book(group) is { } book && book.TryGetValue(culture, out string name) && !string.IsNullOrWhiteSpace(name)
            ? name.Trim() : null;

    private static void Note(object group, string culture, string name)
    {
        if (!CultureService.IsValidCulture(culture) || string.IsNullOrWhiteSpace(name)) return;
        if (group is KingdomTitle title) CultureService.RecordTitleCulturalName(title, culture, name.Trim());
        else if (group is EmpireCore core) (core.name_history ??= new Dictionary<string, string>())[culture] = name.Trim();
    }

    // 配一个名(空着就是不配)；配的正是眼下这种文化时名字当场跟着改，眼下这种文化的不能清空
    public static bool Set(object group, string culture, string name)
    {
        name = name?.Trim() ?? "";
        if (!CultureService.IsValidCulture(culture) || group is not (KingdomTitle or EmpireCore)) return false;
        bool current = culture == CultureOf(group);
        if (name.Length == 0)
        {
            if (current) return false;
            Book(group)?.Remove(culture);
            return true;
        }
        Note(group, culture, name);
        if (current) Use(group, culture);
        return true;
    }

    // 换成给这种文化配的名字；没配的不动
    private static void Use(object group, string culture)
    {
        string name = Of(group, culture);
        if (name == null || name == NameOf(group)) return;
        if (group is KingdomTitle title)
        {
            title.data.name = name;
            title.data.place_name = false;
        }
        else if (group is EmpireCore core) core.name = name;
    }

    // 帝国法理换文化：原来的名字记在原文化名下，换成给新文化配的名字；没单独定文化的王国法理随它走，名字一起换
    public static void SetCoreCulture(EmpireCore core, string culture)
    {
        if (core == null || core.default_culture == culture) return;
        string old = core.default_culture;
        bool known = CultureService.IsValidCulture(old);
        List<(KingdomTitle title, string culture)> inheriting = !known ? new() : EmpireCoreManager.GetTitles(core)
            .Where(title => title?.data != null && !title.isRekt() && CultureService.IsInheritingEmpireCulture(title))
            .Select(title => (title, CultureService.GetEffectiveTitleCulture(title))).ToList();
        if (known) Remember(core, old);
        core.default_culture = culture;
        Use(core, culture);
        foreach ((KingdomTitle title, string before) in inheriting)
        {
            string now = CultureService.GetEffectiveTitleCulture(title);
            if (now == before) continue;
            Remember(title, before);
            Use(title, now);
        }
    }

    // 眼下的名字还没记在哪种文化名下的，记给 culture
    private static void Remember(object group, string culture)
    {
        string name = NameOf(group);
        if (Of(group, culture) == null && Book(group)?.ContainsValue(name) != true) Note(group, culture, name);
    }

    // 王国法理直接改定文化(法理窗口)之后：名字换成给新文化配的
    public static void AfterTitleCulture(KingdomTitle title, string before)
    {
        string now = CultureOf(title);
        if (title?.data == null || now == before) return;
        Remember(title, before);
        Use(title, now);
    }

    // —— 国号 ——

    // 这一国主法理(没有的看都城所在的)、所在帝国法理给这种文化配的名字，先主法理后帝国法理
    public static string Configured(Empire empire, string culture)
    {
        foreach (object group in Own(empire))
            if (Of(group, culture) is string name) return name;
        return null;
    }

    // 国号就是自家法理的本族名(蒙古、女真)：主法理或帝国法理里记在别的文明线名下的名字
    public static bool Tribal(Empire empire, string name, string culture)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        name = name.Trim();
        string line = InstitutionSystem.GetCultureLine(culture);
        foreach (object group in Own(empire))
        {
            if (Book(group) is { } book && book.Any(pair => pair.Value?.Trim() == name && InstitutionSystem.GetCultureLine(pair.Key) == line)) return false;
            if (Book(group) is { } names && names.Any(pair => pair.Value?.Trim() == name)) return true;
            if (NameOf(group) == name && InstitutionSystem.GetCultureLine(CultureOf(group)) != line) return true;
        }
        return false;
    }

    private static IEnumerable<object> Own(Empire empire)
    {
        Kingdom realm = empire?.CoreKingdom;
        if (realm?.data == null) yield break;
        KingdomTitle main = realm.GetMainTitle();
        if (main?.data == null || main.isRekt()) main = realm.capital?.GetTitle();
        if (main?.data != null && !main.isRekt()) yield return main;
        if (EmpireCoreManager.Get(empire) is EmpireCore core) yield return core;
    }

    // —— 剧本与旧存档 ——

    // 剧本立法理时：把写好的各文化名记上，名字按眼下的文化取。keep 为真的(法理叫剧本国名)不改名，只把现名记给眼下的文化
    public static void Seed(object group, string ownCulture, string ownName, Dictionary<string, string> names, bool keep = false)
    {
        foreach (var pair in names) Note(group, pair.Key, pair.Value);
        if (names.Count > 0 && !names.ContainsKey(ownCulture ?? "")) Note(group, ownCulture, ownName);
        if (keep) Note(group, CultureOf(group), NameOf(group));
        else Use(group, CultureOf(group));
        Seeded(group, true);
    }

    private static bool Seeded(object group, bool set)
    {
        if (group is KingdomTitle title) return set ? title.data.names_seeded = true : title.data.names_seeded;
        return group is EmpireCore core && (set ? core.names_seeded = true : core.names_seeded);
    }

    // 旧存档(法理还没记过各文化的名)：眼下的名字与世界地图某地区、某帝国法理某个年代的名字对得上，就照那个年代补上，只补一次。
    // 自己改过名、另起过名的对不上，不动
    public static int Backfill()
    {
        int filled = 0;
        List<KingdomTitle> titles = ModClass.KINGDOM_TITLE_MANAGER?.Where(title => title?.data != null && !title.isRekt() && !title.data.names_seeded).ToList() ?? new();
        List<EmpireCore> cores = EmpireCoreManager.EmpireCores.Values.Where(core => core != null && !core.names_seeded).ToList();
        if (titles.Count + cores.Count == 0 || !WorldMapData.EnsureLoaded()) return 0;
        List<WorldMapRegion> regions = WorldMapData.BuiltinRegions.Where(region => region.names is { Count: > 0 }).ToList();
        List<WorldMapCore> written = WorldMapData.BuiltinCores.Concat(WorldMapData.Eras.Where(era => era?.cores != null).SelectMany(era => era.cores))
            .Where(core => core?.names is { Count: > 0 }).ToList();
        foreach (KingdomTitle title in titles)
        {
            Seeded(title, true);
            foreach (WorldMapRegion region in regions)
                if (title.data.province_name == region.Name && Fill(title, region.culture, region.alt, region.title, region.names)) { filled++; break; }
        }
        foreach (EmpireCore core in cores)
        {
            Seeded(core, true);
            foreach (WorldMapCore data in written)
                if (Fill(core, data.culture, data.alt, $"{data.zh}|{data.en}|{data.tw}|{data.es}|{data.ko}", data.names)) { filled++; break; }
        }
        return filled;
    }

    private static bool Fill(object group, string ownCulture, List<string> alt, string plain, Dictionary<string, List<string>> names)
    {
        string now = NameOf(group);
        if (string.IsNullOrWhiteSpace(now)) return false;
        int? year = null;
        foreach (string entry in alt ?? new List<string>())
        {
            string[] parts = entry.Split('|');
            if (parts.Length < 3 || !int.TryParse(parts[0], out int until) || !parts.Skip(1).Contains(now)) continue;
            year = until;
            break;
        }
        if (year == null && (plain ?? "").Split('|').Contains(now)) year = int.MaxValue;
        if (year == null) return false;
        foreach (var pair in WorldMapData.CultureNamesIn(names, year.Value))
            if (Of(group, pair.Key) == null) Note(group, pair.Key, pair.Value);
        if (Of(group, ownCulture) == null) Note(group, ownCulture, now);
        Use(group, CultureOf(group));
        return true;
    }
}
