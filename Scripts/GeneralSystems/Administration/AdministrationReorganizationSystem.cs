using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Compatibility;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using EmpireCraft.Scripts.AI.KingdomAI;
using NeoModLoader.General;

namespace EmpireCraft.Scripts.GeneralSystems;

// 改划仅操作本帝国城市。每帧最多处理一个城市，所有易主操作留在主线程。
public static class AdministrationReorganizationSystem
{
    private sealed class Region
    {
        // 打头的法理(省名照它)；拼进这个省的法理都在 Titles 里
        public KingdomTitle Title;
        public HashSet<KingdomTitle> Titles;
        public List<City> Cities;
        public Kingdom Target;
        public int Cursor;
        // 法理里隔着长城另设的那片(见 FrontierWalls)：设封国时不带法理
        public bool Detached;
    }
    private sealed class Work
    {
        public Empire Empire;
        public Queue<Region> Regions;
        public HashSet<long> Protected;
        public Kingdom Core;
        public City Capital;
        public KingdomTitle MainTitle, CapitalTitle;
    }
    private static readonly Queue<Work> Pending = new();
    private static readonly HashSet<long> Active = new();
    public static bool IsRunning(Empire empire) => empire != null && Active.Contains(empire.id);
    public static void ResetWorldState() { Pending.Clear(); Active.Clear(); }

    // 皇帝按人认(纯数据君主落成的实体 isKing 是假、Empire.Emperor 是空，见 KingdomRulers)
    public static bool CanPropose(Actor actor) => actor != null && !actor.isRekt() &&
        KingdomRulers.RealmOf(actor) is Kingdom realm && CanPropose(realm);

    // 按国判(皇帝多半没有实体)：帝国核心国、皇帝在位
    public static bool CanPropose(Kingdom kingdom) => kingdom?.GetEmpire() is Empire empire && empire.CoreKingdom == kingdom &&
        empire.EmperorPerson.Alive &&
        CanContinue(empire) && !empire.data.administrative_reorganization_pending;

    public static bool ShouldPropose(Actor actor) => KingdomRulers.RealmOf(actor) is Kingdom realm && ShouldPropose(realm);

    public static bool ShouldPropose(Kingdom kingdom) => CanPropose(kingdom) &&
        // 剧本里还照开局样子的国家不自动改；换了朝代的先沿用前朝的省，省数离谱了才改划(见 ProvinceLayoutSystem.NeedsRedraw)。
        // 玩家仍可通过 CanPropose 明确发动重组
        (kingdom.GetEmpire().data.last_administrative_reorganization_timestamp < 0 ||
         Date.getYearsSince(kingdom.GetEmpire().data.last_administrative_reorganization_timestamp) >= RedrawYears) &&
        ProvinceLayoutSystem.NeedsRedraw(kingdom.GetEmpire()) &&
        !WorldMap.WorldMapWilderness.HasPreservedAdministration(kingdom.GetEmpire());

    private const int RedrawYears = 20;

    public static bool CanContinue(Empire empire) => empire?.data != null && !empire.isRekt() &&
        !empire.IsArchived() && empire.CoreKingdom != null && !empire.CoreKingdom.isRekt() &&
        empire.Legitimacy > 80 && !empire.HasTerritorialWar() && !ZhouEraSystem.RoyalReclaimBlocked(empire) &&
        !AncientWarfareCompatibility.Owns(empire.CoreKingdom);

    public static bool Begin(Actor actor)
    {
        if (!CanPropose(actor)) return false;
        return Begin(KingdomRulers.RealmOf(actor));
    }

    // 按国发起(君主大政、谋划都可以不落成皇帝)
    public static bool Begin(Kingdom kingdom)
    {
        if (!CanPropose(kingdom)) return false;
        Empire empire = kingdom.GetEmpire();
        empire.data.administrative_reorganization_pending = true;
        empire.data.administrative_reorganization_explicit = true;
        Resume(empire);
        if (!Active.Contains(empire.id)) { empire.data.administrative_reorganization_pending = false; return false; }
        empire.data.last_administrative_reorganization_timestamp = World.world.getCurWorldTime();
        return true;
    }

    public static void Resume(Empire empire)
    {
        if (empire?.data?.administrative_reorganization_pending != true || Active.Contains(empire.id) ||
            Pending.Count >= 8 || !CanContinue(empire)) return;
        if (!Requested(empire))
        {
            empire.data.administrative_reorganization_pending = false;
            return;
        }
        var work = new Work { Empire = empire };
        RefreshProtected(work);
        // 长城作行政区的天然界线(见 FrontierWalls)：一个法理里隔着长城的城分成几片，各设各的行政区(共用这个法理)，法理首府那片在前
        var units = empire.kingdoms_list.Where(kingdom => Eligible(empire, kingdom))
            .SelectMany(kingdom => kingdom.cities ?? new List<City>())
            .Where(city => city != null && !city.isRekt() && city.hasTitle() && city.GetTitle()?.isRekt() == false)
            .Distinct().GroupBy(city => city.GetTitle()).OrderBy(group => group.Key.id)
            .SelectMany(group => WorldMap.FrontierWalls.Split(group.OrderBy(city => city == group.Key.title_capital ? 0 : 1).ThenBy(city => city.id))
                .Select((cities, part) => new ProvinceLayoutSystem.Unit { Title = group.Key, Cities = cities, Detached = part > 0 })).ToList();
        work.Regions = new Queue<Region>(Layout(work, units));
        Pending.Enqueue(work);
        Active.Add(empire.id);
    }

    // 设行政区的国家把几块法理拼成一个省(见 ProvinceLayoutSystem)；王畿、封了国的法理、分封的国家照旧一块法理一片
    private static List<Region> Layout(Work work, List<ProvinceLayoutSystem.Unit> units)
    {
        Region Single(ProvinceLayoutSystem.Unit unit) => new()
            { Title = unit.Title, Titles = new HashSet<KingdomTitle> { unit.Title }, Cities = unit.Cities, Detached = unit.Detached };
        Empire empire = work.Empire;
        if (!ProvinceLayoutSystem.Applies(empire)) return units.Select(Single).ToList();
        bool modern = empire.CoreKingdom.GetRegime()?.type == RegimeType.Modern;
        bool Apart(ProvinceLayoutSystem.Unit unit) =>
            !modern && (unit.Title == work.MainTitle || unit.Title == work.CapitalTitle || unit.Cities.All(city => work.Protected.Contains(city.id))) ||
            unit.Cities.Any(city => city.kingdom != empire.CoreKingdom && city.kingdom?.GetMainTitle() == unit.Title &&
                                    !city.kingdom.IsAdministrativeKingdomType());
        List<Region> regions = units.Where(Apart).Select(Single).ToList();
        foreach (List<ProvinceLayoutSystem.Unit> group in ProvinceLayoutSystem.Group(empire, units.Where(unit => !Apart(unit)).ToList()))
        {
            // 打头的法理：最重要的那块(见 TitleImportanceSystem)
            ProvinceLayoutSystem.Unit lead = ProvinceLayoutSystem.Lead(group);
            regions.Add(new Region
            {
                Title = lead.Title, Titles = group.Select(unit => unit.Title).ToHashSet(), Detached = lead.Detached,
                Cities = lead.Cities.Concat(group.Where(unit => unit != lead).SelectMany(unit => unit.Cities)).ToList()
            });
        }
        return regions;
    }

    // 治所在这一片里的，拼省时已经看过高原(固定成同系的可以跨，见 ProvinceLayoutSystem.Divided)，落地只看长城
    private static bool Walled(Region region, City city, City seat) =>
        WorldMap.FrontierWalls.Separates(city, seat, !region.Cities.Contains(seat));

    private static bool Requested(Empire empire) =>
        !WorldMap.WorldMapWilderness.FixedLayout || empire.data.administrative_reorganization_explicit;

    // 剧本的地方实力派(晋绥、桂系……)自成一块，不拿来改划(见 ScenarioModernPolitics.MakeWarlordMember)
    private static bool Eligible(Empire empire, Kingdom kingdom) => kingdom != null && !kingdom.isRekt() &&
        kingdom.GetEmpire() == empire && kingdom.cities?.Count > 0 && !AncientWarfareCompatibility.Owns(kingdom) &&
        !kingdom.GetOrCreate().scenario_autonomy;

    private static void RefreshProtected(Work work)
    {
        Kingdom core = work.Empire.CoreKingdom;
        City capital = core.capital;
        KingdomTitle mainTitle = CompositeEmpireService.DirectMainTitle(work.Empire), capitalTitle = capital?.GetTitle();
        if (work.Protected != null && work.Core == core && work.Capital == capital &&
            work.MainTitle == mainTitle && work.CapitalTitle == capitalTitle) return;
        work.Core = core; work.Capital = capital;
        work.MainTitle = mainTitle; work.CapitalTitle = capitalTitle;
        work.Protected = work.Empire.GetProtectedDirectCityIds();
    }

    public static void Tick()
    {
        if (Pending.Count == 0 || !SimulationFrameBudget.HasTime) return;
        Work work = Pending.Dequeue();
        Empire empire = work.Empire;
        if (!CanContinue(empire))
        {
            // 战争和正统不足时暂停；存档中的标记在条件恢复后重新规划。
            Active.Remove(empire.id);
            return;
        }
        RefreshProtected(work);
        if (work.Regions.Count == 0)
        {
            empire.data.administrative_reorganization_pending = false;
            empire.data.administrative_reorganization_explicit = false;
            Active.Remove(empire.id);
            empire.RecordHistory(directContent: LM.Get("administration_reorganization_completed"));
            return;
        }
        Region region = work.Regions.Peek();
        if (region.Title == null || region.Title.isRekt() || region.Cursor >= region.Cities.Count)
        {
            if (Eligible(empire, region.Target))
            {
                if (region.Target.IsAdministrativeKingdomType()) region.Target.SetAdministrativeTitle(region.Title);
                empire.SynchronizeLandedLegalTitles(region.Target);
                EmpireCraftKingdomBehCheckKingdomType.SyncKingdomStatus(region.Target);
            }
            region.Title?.RefreshAdministrativeDivisionNames();
            work.Regions.Dequeue();
            Pending.Enqueue(work);
            return;
        }
        City city = region.Cities[region.Cursor++];
        if (city == null || city.isRekt() || !region.Titles.Contains(city.GetTitle()) || !Eligible(empire, city.kingdom))
        { Pending.Enqueue(work); return; }

        // 王畿、开国法理和现首都法理归核心直辖，核心首都始终不会被转出。
        // Revalidate capital/title changes while the work is spread over frames.
        // Keep saved title-list protections even if old city/title pointers disagree.
        City capital = empire.CoreKingdom.capital;
        // 现代政体：直辖市只留首都一城，王畿/开国法理等原直辖区照法理划成正常行政区；
        // 古代照旧：王畿、开国法理和现首都法理归核心直辖
        bool modern = empire.CoreKingdom.GetRegime()?.type == RegimeType.Modern;
        bool protectedCity = modern
            ? city == capital
            : work.Protected.Contains(city.id) || city == capital || city.GetTitle() == work.MainTitle ||
              city.GetTitle() == capital?.GetTitle();
        if (protectedCity) region.Target = empire.CoreKingdom;
        else
        {
            if (region.Target == empire.CoreKingdom) region.Target = null;
            // 治所在长城那边的行政区不归(这一片里的城本就互不隔墙，治所可能是别片的城)
            if (Eligible(empire, region.Target) && Walled(region, city, region.Target.capital)) region.Target = null;
            if (!Eligible(empire, region.Target))
            {
                region.Target = empire.kingdoms_list.Where(kingdom => Eligible(empire, kingdom) &&
                    kingdom != empire.CoreKingdom && kingdom.capital?.kingdom == kingdom &&
                    (kingdom.capital.GetTitle() == region.Title || region.Titles.Count > 1 && region.Cities.Contains(kingdom.capital)) && !Walled(region, city, kingdom.capital))
                    .OrderBy(kingdom => kingdom.GetMainTitle() == region.Title ? 0 : kingdom.capital.GetTitle() == region.Title ? 1 : 2).ThenBy(kingdom => kingdom.id)
                    .FirstOrDefault();
                if (region.Target == null)
                {
                    if (city.kingdom != empire.CoreKingdom) city.joinAnotherKingdom(empire.CoreKingdom);
                    // 行政区要有人主政：无小人模式下城里多半只有背景人口，先补城主(同 WorldMapScenario.Divide)——以前设不成，
                    // 唐的河西诸州重组时从陇右道划出来就一直留在京畿道直辖。纯净地图下补的是纯数据城主，主政那一刻才落成(见 Empire.FindPartitionGovernor)
                    CityPopulationSystem.EnsureLeader(city);
                    region.Target = empire.EstablishTerritorialDivision(new List<City> { city }, region.Title, region.Detached);
                    // 尚无合格长官时留下待办，下一轮战略检查可重新尝试。
                    if (region.Target == null) { Active.Remove(empire.id); return; }
                }
            }
        }
        if (city.kingdom != region.Target && city != empire.CoreKingdom.capital && !WartimeCustodySystem.InCustody(city))
            city.joinAnotherKingdom(region.Target);
        Pending.Enqueue(work);
    }
}
