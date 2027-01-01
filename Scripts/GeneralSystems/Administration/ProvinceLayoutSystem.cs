using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 分省(用户 2026-12-13 "之后的省份又该如何调整呢""完全按照法理来好像也怪怪的"，选"省、法理各管各的"，再定按法理亲疏拼省)：
// 以前一块王国法理一个省。现在省由几块法理的州府拼成，拼谁看法理亲疏(见 TitleAffinitySystem)：
//   · 改朝换代、占来的地先归现成的省(HostFor)：跟它最亲的那个，够不上 MinHost 或那个省满了才另设；
//   · 改划(AdministrationReorganizationSystem)：从最亲的拼起，拼到该有的省数；
//   · 该有几个省 = 城数开方(三百城十七省、百城十省、三十城五六省)，生产力早的管不宽、多分几个。
// 分封的国家照旧按法理封国，不走这里。王国法理本身不随省变
public static class ProvinceLayoutSystem
{
    public const float MinHost = 35f, MinMerge = 30f;
    // 固定到这么高的两块一定同省，固定到这么低的一定不直接拼
    public const float PinTogether = 80f, PinApart = 10f;
    private const float CapFactor = 2f, SmallShare = 0.3f, SmallBonus = 25f;
    private const int MinCap = 6;

    public sealed class Unit
    {
        public KingdomTitle Title;
        public List<City> Cities;
        public bool Detached;
    }

    // 设得了行政区的国家(与 Empire.EstablishTerritorialDivision 的判定一致)
    public static bool Applies(Empire empire) => empire?.CoreKingdom?.GetRegime() is { } regime &&
        (empire.SupportsAdministration() || regime.type is RegimeType.Modern or RegimeType.Republic);

    // 这个省归这套管：没有自己法理的行政区。直隶、都护府、剧本的地方实力派不算
    public static bool IsProvince(Empire empire, Kingdom kingdom) =>
        kingdom?.data != null && !kingdom.isRekt() && kingdom != empire.CoreKingdom && kingdom.GetEmpire() == empire &&
        kingdom.cities?.Count > 0 && kingdom.capital != null && !kingdom.capital.isRekt() && kingdom.IsAdministrativeKingdomType() &&
        kingdom.GetMainTitle() == null && kingdom.GetKingdomType() != KingdomType.LvLing_duhufu &&
        !MultiCapitalSystem.IsZhili(kingdom) && !kingdom.GetOrCreate().scenario_autonomy;

    public static int Target(Empire empire, int cities)
    {
        int tier = TechnologySystem.GetEraTier(TechnologySystem.GetCultureOf(empire.CoreKingdom));
        float span = tier <= 1 ? 1.5f : tier == 2 ? 1.25f : 1f;
        return Mathf.Max(1, Mathf.RoundToInt(Mathf.Sqrt(Mathf.Max(1, cities)) * span));
    }

    // 隔着长城的不同省；隔着高原外缘的也不同省，除非早就同省多年(关中与陇右)，或固定成亲的
    private const float OldProvince = 15f;

    private static bool Divided(KingdomTitle a, City cityA, KingdomTitle b, City cityB)
    {
        if (WorldMap.FrontierWalls.Separates(cityA, cityB, false)) return true;
        if (!WorldMap.FrontierWalls.Separates(cityA, cityB)) return false;
        TitleAffinitySystem.Parts parts = TitleAffinitySystem.Explain(a, b);
        return parts.history < OldProvince && !(parts.pinned && parts.total >= PinTogether);
    }

    private static int Cap(int cities, int target) => Mathf.Max(MinCap, Mathf.CeilToInt(CapFactor * cities / Mathf.Max(1, target)));

    // 两组法理的亲疏：两两按城数加权平均；一处都不挨着的不算，有固定死的照固定的
    private static float Link(List<(KingdomTitle title, int cities)> a, List<(KingdomTitle title, int cities)> b)
    {
        float sum = 0f, weight = 0f, pin = -1f;
        bool touching = false;
        foreach ((KingdomTitle left, int leftCities) in a)
        foreach ((KingdomTitle right, int rightCities) in b)
        {
            float w = leftCities * rightCities;
            if (left == right)
            {
                touching = true;
                sum += 100f * w;
                weight += w;
                continue;
            }
            TitleAffinitySystem.Parts parts = TitleAffinitySystem.Explain(left, right);
            if (parts.pinned && parts.total <= PinApart) return -1f;
            if (parts.pinned && parts.total >= PinTogether) pin = Mathf.Max(pin, parts.total);
            touching |= parts.adjacent;
            sum += parts.total * w;
            weight += w;
        }
        if (pin >= 0f) return pin;
        return touching && weight > 0f ? sum / weight : -1f;
    }

    // 这些城据着这块法理：握着首府，或占着过半的城
    private static bool Seated(KingdomTitle title, ICollection<City> cities) =>
        cities.Contains(title.title_capital) || cities.Count(city => city?.GetTitle() == title) * 2 > title.city_list.Count;

    // 据着的地区中心(见 TitleImportanceSystem.IsCentre)
    private static List<KingdomTitle> Centres(ICollection<City> cities) => cities.Where(city => city?.data != null && !city.isRekt())
        .Select(city => city.GetTitle()).Where(title => title?.isRekt() == false).Distinct()
        .Where(title => TitleImportanceSystem.IsCentre(title) && Seated(title, cities)).ToList();

    private static bool Bound(KingdomTitle a, KingdomTitle b) => a != b && TitleAffinitySystem.Explain(a, b) is { pinned: true, total: >= PinTogether };

    // 两块一定拼不到一起：隔着墙、固定成不相干、各是地区中心
    private static bool Barred(KingdomTitle a, KingdomTitle b) => Divided(a, a.title_capital, b, b.title_capital) ||
        TitleImportanceSystem.IsCentre(a) && TitleImportanceSystem.IsCentre(b) ||
        TitleAffinitySystem.Explain(a, b) is { pinned: true, total: <= PinApart };

    // 跟京畿(开国法理、都城法理)固定成同系的各块，一块连一块：也归京畿直辖(见 Empire.GetProtectedDirectCityIds)。
    // 隔着墙的、自己是地区中心的不归；近代的京城只管一城，照常拼省
    public static List<KingdomTitle> PinnedDomain(Empire empire, IEnumerable<KingdomTitle> seats)
    {
        var domain = new List<KingdomTitle>();
        if (!Applies(empire) || empire.CoreKingdom.GetRegime().type == RegimeType.Modern) return domain;
        List<KingdomTitle> all = ModClass.KINGDOM_TITLE_MANAGER.list.Where(title => title?.data != null && !title.isRekt()).ToList();
        if (!all.Any(title => title.data.affinity_pins?.Values.Any(value => value >= PinTogether) == true)) return domain;
        List<KingdomTitle> chain = seats.Where(title => title?.data != null && !title.isRekt()).Distinct().ToList();
        int own = chain.Count;
        for (int i = 0; i < chain.Count; i++)
            foreach (KingdomTitle next in all)
                if (!chain.Contains(next) && !TitleImportanceSystem.IsCentre(next) && Bound(chain[i], next) && !chain.Any(title => Barred(title, next)))
                    chain.Add(next);
        domain.AddRange(chain.Skip(own));
        return domain;
    }

    // 固定过亲疏、省界还没跟上的：固定成不相干的挤在一个省，固定成同省的分在几个省。
    // 一串固定成同省的里有两块拼不到一起的不算，改划也办不到，免得反复改划
    private static bool Unsettled(List<Kingdom> provinces)
    {
        var home = new Dictionary<KingdomTitle, Kingdom>();
        foreach (Kingdom province in provinces)
        foreach ((KingdomTitle title, _) in Holdings(province))
            if (!home.ContainsKey(title) && Seated(title, province.cities)) home[title] = province;
        List<KingdomTitle> pinned = home.Keys.Where(title => home.Keys.Any(other => other != title && TitleAffinitySystem.Explain(title, other).pinned)).ToList();
        if (pinned.Any(a => pinned.Any(b => a != b && home[a] == home[b] && TitleAffinitySystem.Explain(a, b) is { pinned: true, total: <= PinApart }))) return true;
        var left = new HashSet<KingdomTitle>(pinned);
        while (left.Count > 0)
        {
            var chain = new List<KingdomTitle> { left.First() };
            left.Remove(chain[0]);
            for (int i = 0; i < chain.Count; i++)
                foreach (KingdomTitle next in left.Where(title => Bound(chain[i], title)).ToList())
                {
                    left.Remove(next);
                    chain.Add(next);
                }
            if (chain.Select(title => home[title]).Distinct().Count() > 1 && !chain.Any(a => chain.Any(b => a != b && Barred(a, b)))) return true;
        }
        return false;
    }

    // 各有各的地区中心，不拼进同一个省；固定成同系的也不拼
    private static bool Clash(ICollection<City> a, ICollection<City> b)
    {
        List<KingdomTitle> left = Centres(a);
        return left.Count > 0 && Centres(b).Any(title => !left.Contains(title) || left.Count > 1);
    }

    // 几块法理拼成的省由哪块打头：据着的里最重要的
    public static Unit Lead(List<Unit> group) => group.OrderByDescending(unit => Seated(unit.Title, unit.Cities))
        .ThenByDescending(unit => TitleImportanceSystem.Of(unit.Title)).ThenBy(unit => unit.Title.id).First();

    private static List<(KingdomTitle title, int cities)> Holdings(Kingdom kingdom) => kingdom.cities
        .Where(city => city != null && !city.isRekt() && city.GetTitle()?.isRekt() == false)
        .GroupBy(city => city.GetTitle()).Select(group => (group.Key, group.Count())).ToList();

    // 省名照哪块法理(用户 2026-12-13 "省份名称也是取核心的")：省里握着首府、或占着过半城的各块里最重要的那块(见 TitleImportanceSystem)；
    // 现在照着的那块还差不多重要的不换，免得年年改名
    private const float RenameMargin = 5f;

    public static void RefreshLead(Empire empire, Kingdom province)
    {
        if (!IsProvince(empire, province)) return;
        KingdomTitle lead = province.cities.Where(city => city != null && !city.isRekt() && city.GetTitle()?.isRekt() == false)
            .GroupBy(city => city.GetTitle())
            .Where(group => group.Key.title_capital?.kingdom == province || group.Count() * 2 > group.Key.city_list.Count)
            .Select(group => group.Key).OrderByDescending(TitleImportanceSystem.Of).ThenBy(title => title.id).FirstOrDefault();
        KingdomTitle current = province.GetAdministrativeTitle();
        if (lead == null || lead == current) return;
        bool kept = current != null && (current.title_capital?.kingdom == province ||
                                        province.cities.Count(city => city?.GetTitle() == current) * 2 > current.city_list.Count);
        // 地区中心当即换上
        bool centre = TitleImportanceSystem.IsCentre(lead) && !TitleImportanceSystem.IsCentre(current);
        if (kept && !centre && TitleImportanceSystem.Of(lead) < TitleImportanceSystem.Of(current) + RenameMargin) return;
        province.SetAdministrativeTitle(lead);
    }

    // 插花地：省里跟治所隔断、却挨着本国别的省的那片(出征打下来归了远处的省)，按法理归最亲的省；没有合适的、又够大的交还中央另设。
    // 剧本开局原样的、海岛一类谁都不挨着的、前线的不动。每个帝国一年至多理一片
    private const int NewProvinceCities = 4;

    public static void SettleExclaves()
    {
        foreach (Empire empire in ModClass.EMPIRE_MANAGER.ToList())
        {
            if (empire?.data == null || empire.isRekt() || empire.IsArchived() || !Applies(empire) ||
                AdministrationReorganizationSystem.IsRunning(empire)) continue;
            foreach (Kingdom province in empire.kingdoms_list.ToArray())
                if (IsProvince(empire, province) && SettleExclave(empire, province)) break;
        }
    }

    private static bool SettleExclave(Empire empire, Kingdom province)
    {
        bool atWar = empire.HasTerritorialWar();
        var rest = province.cities.Where(city => city?.data != null && !city.isRekt()).ToHashSet();
        List<City> Part(City from)
        {
            var part = new List<City>();
            var queue = new Queue<City>();
            queue.Enqueue(from);
            rest.Remove(from);
            while (queue.Count > 0)
            {
                City city = queue.Dequeue();
                part.Add(city);
                foreach (City next in city.neighbours_cities)
                    if (next != null && rest.Remove(next)) queue.Enqueue(next);
            }
            return part;
        }
        Part(province.capital);
        while (rest.Count > 0)
        {
            List<City> part = Part(rest.First());
            if (part.Any(city => WorldMap.WorldMapWilderness.PreservesAdministration(city) || WartimeCustodySystem.InCustody(city) ||
                                 EnfeoffmentHelper.DeferCity(city, empire.CoreKingdom, atWar)) ||
                !part.Any(city => city.neighbours_cities.Any(next => next?.kingdom != null && next.kingdom != province && next.kingdom.GetEmpire() == empire)))
                continue;
            bool moved = false;
            foreach (IGrouping<KingdomTitle, City> group in part.GroupBy(city => city.GetTitle()).ToList())
            {
                if (group.Key == null || group.Key.isRekt()) continue;
                Kingdom target = HostFor(empire, group.ToList(), group.Key, atWar, province) ??
                                 (part.Count >= NewProvinceCities ? empire.CoreKingdom : null);
                if (target == null) continue;
                foreach (City city in group)
                {
                    city.joinAnotherKingdom(target);
                    moved |= city.kingdom == target;
                }
                RefreshLead(empire, target);
            }
            if (moved) return true;
        }
        return false;
    }

    public static void RefreshLeads()
    {
        foreach (Empire empire in ModClass.EMPIRE_MANAGER.ToList())
        {
            if (empire?.data == null || empire.isRekt() || empire.IsArchived() || !Applies(empire)) continue;
            foreach (Kingdom province in empire.kingdoms_list.ToArray()) RefreshLead(empire, province);
        }
    }

    // 新得的这片地归哪个现成的省(没有合适的返回 null，另设一省)
    public static Kingdom HostFor(Empire empire, List<City> region, KingdomTitle title, bool atWar, Kingdom except = null)
    {
        if (title == null || region == null || region.Count == 0 || !Applies(empire)) return null;
        // 地区中心自成一省，不并进别的省；已有它的城的那个省还可以归(见下)
        bool centre = TitleImportanceSystem.IsCentre(title) && Seated(title, region);
        var own = new List<(KingdomTitle title, int cities)> { (title, region.Count) };
        List<Kingdom> provinces = empire.kingdoms_list.Where(kingdom => kingdom != except && IsProvince(empire, kingdom) &&
            !(atWar && EnfeoffmentHelper.Contested(kingdom, empire.CoreKingdom))).ToList();
        if (provinces.Count == 0) return null;
        int cities = provinces.Sum(kingdom => kingdom.cities.Count) + region.Count;
        int cap = Cap(cities, Target(empire, cities));
        Kingdom best = null;
        float bestLink = MinHost;
        foreach (Kingdom province in provinces)
        {
            List<(KingdomTitle title, int cities)> holdings = Holdings(province);
            int same = holdings.Where(entry => entry.title == title).Sum(entry => entry.cities);
            // 这块法理本来就有城在那个省的，不管满没满
            // 固定成同省的不管满没满
            bool bound = holdings.Any(entry => Bound(title, entry.title));
            if (same == 0 && (centre || !bound && province.cities.Count + region.Count > cap)) continue;
            if (centre && Clash(region, province.cities)) continue;
            if (region.Any(city => Divided(title, city, province.capital?.GetTitle(), province.capital))) continue;
            float link = same > 0 ? 100f + same : Link(own, holdings);
            if (link < bestLink || link == bestLink && best != null) continue;
            best = province;
            bestLink = link;
        }
        return best;
    }

    // 把各块法理的州府拼成省：先拼最亲的，小的优先并掉，拼到该有的省数；拼不上的(海岛、隔着长城)自成一省
    public static List<List<Unit>> Group(Empire empire, List<Unit> units)
    {
        List<List<Unit>> groups = units.Select(unit => new List<Unit> { unit }).ToList();
        int cities = units.Sum(unit => unit.Cities.Count), target = Target(empire, cities), cap = Cap(cities, target);
        int small = Mathf.CeilToInt(SmallShare * cities / Mathf.Max(1, target));
        int Size(List<Unit> group) => group.Sum(unit => unit.Cities.Count);
        float Between(List<Unit> a, List<Unit> b)
        {
            if (Clash(a.SelectMany(unit => unit.Cities).ToList(), b.SelectMany(unit => unit.Cities).ToList())) return -1f;
            foreach (Unit left in a)
            foreach (Unit right in b)
                if (Divided(left.Title, left.Cities[0], right.Title, right.Cities[0])) return -1f;
            return Link(a.Select(unit => (unit.Title, unit.Cities.Count)).ToList(), b.Select(unit => (unit.Title, unit.Cities.Count)).ToList());
        }
        // 两两的亲疏记着，拼过的那组重算
        var links = new Dictionary<(List<Unit>, List<Unit>), float>();
        for (int i = 0; i < groups.Count; i++)
        for (int j = i + 1; j < groups.Count; j++)
            links[(groups[i], groups[j])] = Between(groups[i], groups[j]);
        while (groups.Count > 1)
        {
            List<Unit> first = null, second = null;
            float best = float.MinValue;
            for (int i = 0; i < groups.Count; i++)
            for (int j = i + 1; j < groups.Count; j++)
            {
                float link = links[(groups[i], groups[j])];
                if (link < MinMerge) continue;
                int left = Size(groups[i]), right = Size(groups[j]);
                // 固定死要同省的不管省数、大小
                bool pinned = groups[i].Any(a => groups[j].Any(b => Bound(a.Title, b.Title)));
                if (!pinned && left + right > cap) continue;
                if (!pinned && groups.Count <= target && Mathf.Min(left, right) > small) continue;
                float score = link + (pinned ? 1000f : SmallBonus * (1f - (left + right) / (float)cap));
                if (score <= best) continue;
                best = score;
                first = groups[i];
                second = groups[j];
            }
            if (first == null) break;
            groups.Remove(first);
            groups.Remove(second);
            List<Unit> merged = first.Concat(second).ToList();
            foreach (List<Unit> other in groups) links[(other, merged)] = Between(other, merged);
            groups.Add(merged);
        }
        return groups;
    }

    // 省界到了该改划的地步：省数离该有的差得远，有两个地区中心挤在一个省里，固定过的亲疏还没照办，或有拼起来的省大得管不过来。刚换朝代、占了地的照旧沿用前朝的省
    public static bool NeedsRedraw(Empire empire)
    {
        if (!Applies(empire)) return false;
        List<Kingdom> provinces = empire.kingdoms_list.Where(kingdom => IsProvince(empire, kingdom)).ToList();
        int cities = provinces.Sum(kingdom => kingdom.cities.Count);
        if (cities == 0) return false;
        int target = Target(empire, cities), cap = Cap(cities, target);
        if (provinces.Count > target * 1.6f + 1f || provinces.Count < target * 0.5f) return true;
        if (provinces.Any(kingdom => Centres(kingdom.cities).Count > 1) || Unsettled(provinces)) return true;
        // 固定了归京畿的还在省里
        List<KingdomTitle> domain = PinnedDomain(empire, new[] { CompositeEmpireService.DirectMainTitle(empire), empire.CoreKingdom.capital?.GetTitle() });
        if (domain.Count > 0 && provinces.Any(kingdom => domain.Any(title => Seated(title, kingdom.cities)))) return true;
        return provinces.Any(kingdom => kingdom.cities.Count > cap * 1.5f && Holdings(kingdom).Count > 1);
    }
}
