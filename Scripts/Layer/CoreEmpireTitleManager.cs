using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using NeoModLoader.General;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.Data;

namespace EmpireCraft.Scripts.Layer;

public static class EmpireCoreManager
{
    public static Dictionary<long, EmpireCore> EmpireCores = new Dictionary<long, EmpireCore>();

    public static void SyncCitiesFromTitles(EmpireCore core, bool preserveOccupiedCore = false)
    {
        if (core == null) return;
        // 只按本来的法理(兼属进来的城各有本来的核心，不能抢过来，见 DeJureShareSystem)
        HashSet<City> targetCities = EnumerateOwnCities(core).Where(c => c != null && !c.isRekt()).ToHashSet();

        foreach (var city in World.world.cities.list)
        {
            if (city == null || city.isRekt()) continue;
            if (targetCities.Contains(city))
            {
                if (preserveOccupiedCore || core.false_core_against_empire_id > 0)
                {
                    EmpireCore current = city.GetEmpireCore();
                    if (current != null && current != core &&
                        GetEmpires(current).Any(empire => !empire.IsArchived())) continue;
                }
                city.SetEmpireCore(core);
            }
            else if (city.GetEmpireCoreID() == core.id)
            {
                city.SetEmpireCore(null);
            }
        }
        RestoreParentCities(core);
    }

    // 军阀时期另立政府的临时子核心(warlord_parent_core_id)只是技术记录：建立时登记了政府控制的全部法理，
    // 却没从原核心里移走，两边共用同一批法理。城市只能记一个核心，谁最后同步就归谁——
    // 子核心一同步(吸收法理、读档修复……)就会把这些城市从原核心抢走，地图上原核心被割得七零八落。
    // 凡是法理同属上级核心的城市，一律归还上级核心。
    public static void RestoreParentCities(EmpireCore child)
    {
        EmpireCore parent = child?.warlord_parent_core_id > 0 ? Get(child.warlord_parent_core_id) : null;
        if (parent == null || parent == child || World.world?.cities == null) return;
        foreach (City city in World.world.cities.list)
        {
            if (city == null || city.isRekt() || city.GetEmpireCoreID() != child.id) continue;
            if (ContainsTitle(parent, city.GetTitle())) city.SetEmpireCore(parent);
        }
    }

    // 军阀时期的核心"有主"：除了直接绑定它的帝国，挂在它下面的临时子核心政府、它记录的中央政府也算。
    // 否则各政府都挂在子核心上时原核心看似无主，外人称帝就会把整个原核心拿走。
    public static bool IsClaimedByContest(EmpireCore core, Empire except = null)
    {
        if (core == null || ModClass.EMPIRE_MANAGER == null) return false;
        // 军阀时期以天下为单位，中央记在天下的主核心上(见 WarlordEraSystem)
        EmpireCore lead = EmpireCraft.Scripts.GeneralSystems.TianxiaSystem.Lead(core) ?? core;
        long centralId = lead.central_empire_id > 0 ? lead.central_empire_id : core.central_empire_id;
        Empire central = centralId > 0 ? ModClass.EMPIRE_MANAGER.get(centralId) : null;
        if (central != null && central != except && !central.isRekt() && !central.IsArchived()) return true;
        return ModClass.EMPIRE_MANAGER.Any(empire => empire != null && empire != except && !empire.isRekt() &&
                                                     !empire.IsArchived() &&
                                                     Get(empire)?.warlord_parent_core_id == core.id);
    }

    // 读档修复：原核心被外来帝国占着(见 IsClaimedByContest)，而它记录的中央政府仍在、且挂在它下面时，
    // 把原核心还给中央政府；外来帝国另立核心，只保留它自己实际控制的法理。
    public static int RepairContestedCoreOwners()
    {
        if (EmpireCores == null || ModClass.EMPIRE_MANAGER == null) return 0;
        int repaired = 0;
        foreach (EmpireCore core in EmpireCores.Values.ToList())
        {
            if (core == null || core.warlord_parent_core_id > 0 || core.central_empire_id <= 0) continue;
            Empire central = ModClass.EMPIRE_MANAGER.get(core.central_empire_id);
            if (central == null || central.isRekt() || central.IsArchived() || central.CoreKingdom == null) continue;
            EmpireCore centralCore = Get(central);
            if (centralCore == core || centralCore?.warlord_parent_core_id != core.id) continue;
            Empire intruder = core.empire_id > 0 ? ModClass.EMPIRE_MANAGER.get(core.empire_id) : null;
            if (intruder == null || intruder == central || intruder.isRekt() || intruder.IsArchived() ||
                intruder.CoreKingdom == null) continue;
            // 外来帝国另立核心：它实际控制的法理从原核心移过去；冻结法理时法理留在原核心，它只记无主的法理(见 TitlesForNewCore)
            if (!ModClass.KINGDOM_TITLE_FREEZE)
            {
                List<KingdomTitle> owned = intruder.CoreKingdom.GetControlledTitles()
                    .Where(title => title != null && !title.isRekt()).ToList();
                foreach (KingdomTitle title in owned)
                {
                    CultureService.PinTitleCultureIfFixed(title);
                    core.RemoveTitle(title);
                }
            }
            intruder.data.empire_core_id = -1L;
            newEmpireCore(intruder);
            // 中央政府接管原核心，撤销它的临时子核心
            RebindEmpire(central, core);
            DestroyEmpireCore(centralCore);
            SyncCitiesFromTitles(core);
            repaired++;
            NeoModLoader.services.LogService.LogInfo($"[EmpireCraft] 读档修复：{core.name} 核心归还中央政府 {central.GetEmpireName()}，" +
                               $"{intruder.GetEmpireName()} 另立核心");
        }
        return repaired;
    }

    // 读档修复(只在冻结法理开着时)：以前新立核心不看冻结，同一法理记进两个正式帝国法理，城被后记的拿走，法理图层上法理首都被踢出原帝国法理。
    // 保留先记的，后记的去掉，城改回去；城被军阀临时法理、伪法理拿走的也还给正式帝国法理(那两种的记录照旧留着，见 EnumerateOwnCities)
    public static int RepairFrozenTitleRecords()
    {
        if (!ModClass.KINGDOM_TITLE_FREEZE || EmpireCores == null || World.world?.cities == null ||
            ModClass.KINGDOM_TITLE_MANAGER == null) return 0;
        var keeper = new Dictionary<long, EmpireCore>();
        var keptAt = new Dictionary<long, double>();
        foreach (EmpireCore core in EmpireCores.Values)
        {
            if (!IsFormalCore(core)) continue;
            foreach (var record in core.titlesRecord)
            {
                if (keptAt.TryGetValue(record.titleId, out double at) && at <= record.time) continue;
                keeper[record.titleId] = core;
                keptAt[record.titleId] = record.time;
            }
        }
        var lost = new HashSet<(long coreId, long titleId)>();
        foreach (EmpireCore core in EmpireCores.Values)
        {
            if (!IsFormalCore(core)) continue;
            foreach (KingdomTitle title in GetTitles(core))
            {
                if (keeper[title.id] == core) continue;
                CultureService.PinTitleCultureIfFixed(title);
                core.RemoveTitle(title);
                lost.Add((core.id, title.id));
            }
        }
        int moved = 0;
        foreach (City city in World.world.cities.list)
        {
            if (city?.data == null || city.isRekt()) continue;
            KingdomTitle title = city.GetTitle();
            if (title == null || !keeper.TryGetValue(title.id, out EmpireCore lawful)) continue;
            EmpireCore current = city.GetEmpireCore();
            if (current == null || current == lawful) continue;
            if (IsFormalCore(current) && !lost.Contains((current.id, title.id))) continue;
            city.SetEmpireCore(lawful);
            moved++;
        }
        if (lost.Count > 0 || moved > 0)
            NeoModLoader.services.LogService.LogInfo($"[EmpireCraft][法理] 冻结法理：去掉重复记录的法理 {lost.Count} 条，城改回原帝国法理 {moved} 座");
        return lost.Count;
    }

    // 军阀临时法理转正(承认分治、原核心没了)之前：冻结法理时去掉已记在正式帝国法理里的法理，城还给那个帝国法理，
    // 免得转正后同一法理记在两个正式帝国法理里
    public static void DropRecordsHeldElsewhere(EmpireCore core)
    {
        if (!ModClass.KINGDOM_TITLE_FREEZE || core?.titlesRecord == null) return;
        foreach (KingdomTitle title in GetTitles(core))
        {
            EmpireCore lawful = LawfulCoreOf(title);
            if (lawful == null || lawful == core) continue;
            core.RemoveTitle(title);
            foreach (City city in title.getCities())
                if (city != null && !city.isRekt() && city.GetEmpireCoreID() == core.id) city.SetEmpireCore(lawful);
        }
    }

    private static bool IsFormalCore(EmpireCore core) =>
        core?.titlesRecord != null && core.false_core_against_empire_id <= 0 && core.warlord_parent_core_id <= 0;

    public static void RestoreAllParentCities()
    {
        if (EmpireCores == null) return;
        foreach (EmpireCore core in EmpireCores.Values.ToList())
            if (core?.warlord_parent_core_id > 0) RestoreParentCities(core);
    }

    // coreName：新法理另起的名字(国号取自别的帝国法理时，见 RealmNamingSystem.FreshCoreName)；空 = 照国号
    public static EmpireCore newEmpireCore(Empire empire, string coreName = null)
    {
        List<KingdomTitle> titles = TitlesForNewCore(empire.CoreKingdom.GetControlledTitles());
        foreach (KingdomTitle title in titles)
            CultureService.PinTitleCultureIfFixed(title);
        var empireCore = new EmpireCore()
        {
            id = OverallHelperFunc.IdGenerator.NextId(),
            empire_id = empire.id,
            culture = empire.CoreKingdom.culture.id,
            default_culture = CultureService.GetRealmCulture(empire.CoreKingdom),
            name = NormalizeCoreName(string.IsNullOrWhiteSpace(coreName) ? empire.GetEmpireName() : coreName),
            create_timestamp = empire.data.created_time,
            titlesRecord = titles.Select(t=>(World.world.getCurWorldTime(), t.id)).ToList(),
            empire_history_ids = new List<long>(),
            CoreCapital = empire.CoreKingdom.capital?.id ?? -1L
        };
        EmpireCores[empireCore.id] = empireCore;
        empire.data.empire_core_id = empireCore.id;
        RegisterEmpireHistory(empireCore, empire.id);
        SyncCitiesFromTitles(empireCore, preserveOccupiedCore: true);
        return empireCore;
    }

    // 冻结法理(模组设置)：新立的帝国法理只记无主的法理。已记在别的帝国法理里的不另记一份——城只能记一个核心，
    // 记了两份，城跟谁走看谁最后同步，原帝国法理空着时法理连同法理首都就被新核心拿走了
    private static List<KingdomTitle> TitlesForNewCore(List<KingdomTitle> controlled)
    {
        if (!ModClass.KINGDOM_TITLE_FREEZE) return controlled;
        return controlled.Where(title => !EmpireCores.Values.Any(core => ContainsTitle(core, title))).ToList();
    }

    public static EmpireCore Get(long id)
    {
        return id <= 0 ? null : (EmpireCores.TryGetValue(id, out var core) ? core : null);
    }

    public static EmpireCore Get(Empire empire)
    {
        return empire == null ? null : Get(empire.data?.empire_core_id ?? -1L);
    }

    public static List<City> GetCities(EmpireCore core)
    {
        // 查重用集合(以前用列表 Contains，城一多就是平方级；天下自动并分、天下窗口每个核心都要取一次)
        List<City> cities = new();
        var seen = new HashSet<City>();
        foreach (City city in EnumerateCities(core))
            if (seen.Add(city)) cities.Add(city);
        return cities;
    }

    // 帝国法理的城：本来的法理的城，连同兼属进来的(见 DeJureShareSystem：兼属本法理各王国法理的城、兼属本法理的王国法理的城)
    public static IEnumerable<City> EnumerateCities(EmpireCore core)
    {
        foreach (City city in EnumerateOwnCities(core)) yield return city;
        if (core?.titlesRecord == null || core.false_core_against_empire_id > 0 || core.warlord_parent_core_id > 0 ||
            !DeJureShareSystem.Any) yield break;
        foreach (var record in core.titlesRecord.ToList())
        {
            KingdomTitle title = ModClass.KINGDOM_TITLE_MANAGER.get(record.titleId);
            if (title == null || title.isRekt()) continue;
            foreach (City city in DeJureShareSystem.SharedCities(title)) yield return city;
        }
        foreach (KingdomTitle title in DeJureShareSystem.SharedTitles(core))
            foreach (City city in DeJureShareSystem.AllCities(title))
                if (city != null && !city.isRekt()) yield return city;
    }

    // 只是本来的法理的城(不含兼属进来的)
    public static IEnumerable<City> EnumerateOwnCities(EmpireCore core)
    {
        if (core?.titlesRecord == null) yield break;
        bool provisional = core.false_core_against_empire_id > 0 || core.warlord_parent_core_id > 0;
        foreach (var record in core.titlesRecord)
        {
            KingdomTitle title = ModClass.KINGDOM_TITLE_MANAGER.get(record.titleId);
            if (title == null || title.isRekt()) continue;
            foreach (City city in title.getCities())
            {
                if (city == null || city.isRekt()) continue;
                // Claimant/provisional cores may reference the same kingdom title as the lawful
                // core. Only draw territory actually assigned to the provisional core, otherwise
                // its plate and colour cover the original de jure region.
                if (provisional)
                {
                    EmpireCore assigned = city.GetEmpireCore();
                    if (assigned != null && assigned != core) continue;
                }
                yield return city;
            }
        }
    }

    // 法理所属的正式核心(不含军阀临时子核心、争正统的伪核心)；同一法理误记在两个正式核心里时取后收进来的那个
    public static EmpireCore LawfulCoreOf(KingdomTitle title)
    {
        if (title == null || title.isRekt() || EmpireCores == null) return null;
        EmpireCore best = null;
        double bestAt = double.MinValue;
        foreach (EmpireCore core in EmpireCores.Values)
        {
            if (core?.titlesRecord == null || core.warlord_parent_core_id > 0 || core.false_core_against_empire_id > 0) continue;
            foreach (var record in core.titlesRecord)
            {
                if (record.titleId != title.id || record.time < bestAt) continue;
                best = core;
                bestAt = record.time;
            }
        }
        return best;
    }

    // 城记的核心与法理对不上时按法理改正(读档时、每年一次，见 UnificationSystem.Yearly)。
    // 玩家反馈 2026-10-19 "这两个城市死活算不进天下里面"：天下、天下图层都按城自己记的核心认城，而这个记号只在
    // 法理收进核心、城并入法理时顺手写——并入时看的是法理都城记的核心，都城自己没记上(换过都城、读旧档)，
    // 新并进来的城也就没记上，法理明明在核心里，城却成了无主。只改没记核心、或记着已没有帝国且不含本城法理的核心的城；
    // 被占领(记着占领者核心)、军阀临时核心的城照旧
    public static int ReconcileCityCores()
    {
        if (EmpireCores == null || World.world?.cities == null || ModClass.KINGDOM_TITLE_MANAGER == null) return 0;
        var lawful = new Dictionary<long, EmpireCore>();
        var recordedAt = new Dictionary<long, double>();
        foreach (EmpireCore core in EmpireCores.Values)
        {
            if (core?.titlesRecord == null || core.warlord_parent_core_id > 0 || core.false_core_against_empire_id > 0) continue;
            foreach (var record in core.titlesRecord)
            {
                if (recordedAt.TryGetValue(record.titleId, out double at) && at > record.time) continue;
                lawful[record.titleId] = core;
                recordedAt[record.titleId] = record.time;
            }
        }
        var alive = new Dictionary<long, bool>();
        int fixedCount = 0;
        foreach (City city in World.world.cities.list)
        {
            if (city?.data == null || city.isRekt()) continue;
            KingdomTitle title = city.GetTitle();
            EmpireCore expected = title != null && !title.isRekt() && lawful.TryGetValue(title.id, out EmpireCore found) ? found : null;
            EmpireCore current = city.GetEmpireCore();
            if (current == expected) continue;
            if (current != null)
            {
                if (current.warlord_parent_core_id > 0 || current.false_core_against_empire_id > 0 || ContainsTitle(current, title))
                    continue;
                if (!alive.TryGetValue(current.id, out bool held)) alive[current.id] = held = GetEmpires(current).Any(empire => !empire.IsArchived());
                if (held) continue;
            }
            if (expected == null && current == null) continue;
            city.SetEmpireCore(expected);
            fixedCount++;
        }
        if (fixedCount > 0) NeoModLoader.services.LogService.LogInfo($"[EmpireCraft][法理] 城市所属核心与法理不符，已改正 {fixedCount} 座");
        return fixedCount;
    }

    // 读档修复：0.4.7Beta1 称帝前补立的首府法理只收了都城，帝国法理、天下都只剩一块地。
    // 现存帝国本国还没有法理的城并进主法理(主法理须在本帝国法理里)，只动无法理的城，不改既有法理
    public static int RepairUntitledCoreCities()
    {
        if (ModClass.EMPIRE_MANAGER == null || ModClass.KINGDOM_TITLE_MANAGER == null) return 0;
        int added = 0;
        foreach (Empire empire in ModClass.EMPIRE_MANAGER.ToList())
        {
            if (empire == null || empire.isRekt() || empire.IsArchived()) continue;
            Kingdom kingdom = empire.CoreKingdom;
            if (kingdom == null || kingdom.isRekt() ||
                EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.Owns(kingdom)) continue;
            KingdomTitle title = kingdom.GetMainTitle();
            if (title == null || !ContainsTitle(Get(empire), title)) continue;
            added += KingdomTitleManager.AddUntitledCities(title, kingdom, log: false);
        }
        if (added > 0) NeoModLoader.services.LogService.LogInfo($"[EmpireCraft][法理] 帝国本国无法理的城已并入主法理 {added} 座");
        return added;
    }

    public static List<Empire> GetEmpires(EmpireCore core)
    {
        if (core == null) return new List<Empire>();
        return ModClass.EMPIRE_MANAGER.ToList()
            .Where(e => e != null && !e.isRekt() && e.data?.empire_core_id == core.id &&
                e.CoreKingdom != null && !e.CoreKingdom.isRekt() &&
                !EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.Owns(e.CoreKingdom))
            .ToList();
    }

    public static int GetActiveEmpireCount(EmpireCore core)
    {
        return GetEmpires(core).Count;
    }

    public static void RegisterEmpireHistory(EmpireCore core, long empireId)
    {
        if (core == null || empireId <= 0) return;
        core.empire_history_ids ??= new List<long>();
        if (!core.empire_history_ids.Contains(empireId))
        {
            core.empire_history_ids.Add(empireId);
        }
    }

    public static City GetRepresentativeCity(EmpireCore core)
    {
        if (core == null) return null;
        var city = core.GetCoreCapital();
        if (city == null)
        {
            KingdomTitle firstTitle = GetFirstLivingTitleWithCapital(core);
            if (firstTitle == null) return null;
            bool unseated = core.capital_unseated;
            core.SetCoreCapital(firstTitle.title_capital);
            core.capital_unseated = unseated;
        }
        city = core.GetCoreCapital();
        return city;
    }

    // 本地首府：首府落在兼收地区的(蜀都西安，楚、越都南京，见 cities.json 的 cores)，取打头那块王国法理的首府(成都、江陵、广州)；
    // 首府就在自己法理里的是同一座。国号凭据、名色认它——几家共一座古都，占了西安不能就号蜀；迁都、多京认 GetCoreCapital
    public static City GetHomeCity(EmpireCore core)
    {
        City seat = GetRepresentativeCity(core);
        if (seat == null || ContainsTitle(core, seat.GetTitle())) return seat;
        return GetFirstLivingTitleWithCapital(core)?.title_capital ?? seat;
    }

    public static KingdomTitle GetColorTitle(EmpireCore core)
    {
        if (core == null) return null;
        KingdomTitle capitalTitle = GetRepresentativeCity(core)?.GetTitle();
        if (capitalTitle != null && !capitalTitle.isRekt() && ContainsTitle(core, capitalTitle))
        {
            return capitalTitle;
        }

        if (core.titlesRecord == null) return null;
        foreach (var record in core.titlesRecord)
        {
            KingdomTitle title = ModClass.KINGDOM_TITLE_MANAGER.get(record.titleId);
            if (title != null && !title.isRekt()) return title;
        }
        return null;
    }

    public static bool GenerateColor(EmpireCore core)
    {
        KingdomTitle colorTitle = GetColorTitle(core);
        if (colorTitle == null) return false;
        colorTitle.generateColor();
        return true;
    }

    public static string GetCultureDisplayName(EmpireCore core)
    {
        if (core == null) return "";
        if (CultureService.IsValidCulture(core.default_culture))
        {
            return core.default_culture.GetCultureTranslate();
        }
        Culture culture = World.world.cultures.get(core.culture);
        if (culture != null && !string.IsNullOrWhiteSpace(culture.data?.name))
        {
            return culture.data.name;
        }

        City city = GetRepresentativeCity(core);
        return city?.kingdom?.GetEmpireCraftCulture(true) ?? "";
    }

    public static string GetDisplayName(EmpireCore core)
    {
        if (core == null) return "";
        if (!string.IsNullOrWhiteSpace(core.name))
        {
            string normalized = NormalizeCoreName(core.name);
            if (!string.Equals(core.name, normalized, StringComparison.Ordinal)) core.name = normalized;
            return normalized;
        }

        string cultureName = GetCultureDisplayName(core);
        if (!string.IsNullOrWhiteSpace(cultureName))
        {
            return cultureName[0].ToString();
        }

        return "";
    }

    public static string NormalizeCoreName(string name)
    {
        string normalized = name?.Trim() ?? "";
        string[] suffixes = { LM.Get("EmpireText"), "帝国", "帝國", "Empire" };
        foreach (string suffix in suffixes.Where(value => !string.IsNullOrWhiteSpace(value)).Distinct())
        {
            if (!normalized.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) continue;
            normalized = normalized.Substring(0, normalized.Length - suffix.Length);
            break;
        }
        return normalized.Trim().Trim(ModClass.NARROW_SPACE.ToCharArray()).Trim();
    }

    public static Empire GetLegitimateEmpire(EmpireCore core)
    {
        if (core == null || core.false_core_against_empire_id <= 0) return null;
        Empire empire = ModClass.EMPIRE_MANAGER?.get(core.false_core_against_empire_id);
        return empire != null && !empire.isRekt() && !empire.IsArchived() ? empire : null;
    }

    public static string GetStatusDisplayName(EmpireCore core)
    {
        string name = GetDisplayName(core);
        // 伪核心不会仅因原正统国家灭亡、解除对手关系或关闭法理冻结而转正：胜利者取得正统时，
        // 或正统国家已亡而僭越者据有正规核心过半时(ImperialLegitimacyChallengeService.TryLegitimizeFalseCore)，
        // 会销毁该对象并改绑到已有正规核心。
        return core?.false_core_against_empire_id > 0
            ? $"{name} ({LM.Get("empire_core_false")})"
            : name;
    }

    public static string GetPlateName(EmpireCore core)
    {
        return GetDisplayName(core);
    }

    public static List<string> GetCurrentEmpireNames(EmpireCore core)
    {
        return GetEmpires(core)
            .Where(e => e != null)
            .Select(e => e.GetEmpireName())
            .Distinct()
            .ToList();
    }

    public static string GetFoundingEmpireName(EmpireCore core)
    {
        if (core == null) return "";
        foreach (long empireId in core.empire_history_ids ?? new List<long>())
        {
            Empire activeEmpire = ModClass.EMPIRE_MANAGER.get(empireId);
            if (activeEmpire != null && !activeEmpire.isRekt())
            {
                return activeEmpire.GetEmpireName();
            }

            if (ModClass.ALL_HISTORY_DATA.TryGetValue(empireId, out var histories) && histories != null && histories.Count > 0)
            {
                return histories[0].empire_name;
            }
        }
        return "";
    }

    public static List<EmpireCraftHistory> GetAllHistories(EmpireCore core)
    {
        List<EmpireCraftHistory> histories = new();
        if (core == null) return histories;
        HashSet<long> historyIds = new();

        foreach (long empireId in core.empire_history_ids ?? new List<long>())
        {
            Empire activeEmpire = ModClass.EMPIRE_MANAGER.get(empireId);
            if (activeEmpire != null && !activeEmpire.isRekt() && activeEmpire.data?.history != null)
            {
                foreach (var history in activeEmpire.data.history)
                {
                    if (history == null) continue;
                    if (historyIds.Add(history.id))
                    {
                        histories.Add(history);
                    }
                }
            }

            if (ModClass.ALL_HISTORY_DATA.TryGetValue(empireId, out var oldHistories) && oldHistories != null)
            {
                foreach (var history in oldHistories)
                {
                    if (history == null) continue;
                    if (historyIds.Add(history.id))
                    {
                        histories.Add(history);
                    }
                }
            }
        }

        return histories
            .OrderBy(h => h?.descriptions?.FirstOrDefault()?.time ?? "")
            .ToList();
    }

    public static List<KingdomTitle> GetTitles(EmpireCore core)
    {
        List<KingdomTitle> titles = new();
        if (core?.titlesRecord == null) return titles;
        foreach (var record in core.titlesRecord)
        {
            KingdomTitle title = ModClass.KINGDOM_TITLE_MANAGER.get(record.titleId);
            if (title == null || title.isRekt()) continue;
            if (!titles.Contains(title))
            {
                titles.Add(title);
            }
        }
        return titles;
    }

    public static bool ContainsTitle(EmpireCore core, KingdomTitle title)
    {
        if (core == null || title == null || title.isRekt()) return false;
        if (core.titlesRecord == null) return false;
        long titleId = title.id;
        for (int i = 0; i < core.titlesRecord.Count; i++)
        {
            if (core.titlesRecord[i].titleId == titleId) return true;
        }
        return false;
    }

    private static KingdomTitle GetFirstLivingTitleWithCapital(EmpireCore core)
    {
        if (core?.titlesRecord == null) return null;
        foreach (var record in core.titlesRecord)
        {
            KingdomTitle title = ModClass.KINGDOM_TITLE_MANAGER.get(record.titleId);
            if (title?.title_capital != null && !title.isRekt() && !title.title_capital.isRekt()) return title;
        }
        return null;
    }

    public static EmpireCore GetRiseCandidateCore(Kingdom kingdom)
    {
        if (kingdom == null) return null;
        KingdomTitle mainTitle = kingdom.GetMainTitle();
        if (mainTitle?.title_capital != null)
        {
            EmpireCore mainCore = mainTitle.title_capital.GetEmpireCore();
            if (mainCore != null) return mainCore;
        }

        if (kingdom.capital != null)
        {
            EmpireCore capitalCore = kingdom.capital.GetEmpireCore();
            if (capitalCore != null) return capitalCore;
        }

        foreach (var title in kingdom.GetControlledTitle())
        {
            if (title?.title_capital == null) continue;
            EmpireCore core = title.title_capital.GetEmpireCore();
            if (core != null) return core;
        }

        return null;
    }

    public static int GetControlledCoreTitleCount(EmpireCore core, Kingdom kingdom)
    {
        if (core == null || kingdom == null) return 0;
        HashSet<KingdomTitle> controlledTitles = kingdom.GetControlledTitle().Where(t => t != null && !t.isRekt()).ToHashSet();
        return GetTitles(core).Count(t => controlledTitles.Contains(t));
    }

    public static int GetRequiredRiseTitleCount(EmpireCore core)
    {
        //todo: 称帝条件,暂时设定为获取最多三个帝国下法理就称能帝
        int total = GetTitles(core).Count;
        // if (total <= 0) return int.MaxValue;
        // return (int)Math.Ceiling(total / 2.0);
        return Math.Min(total, 3);
    }

    public static int GetAssimilationCost(Empire empire, KingdomTitle title)
    {
        if (empire?.CoreKingdom == null || title?.title_capital?.kingdom == null) return int.MaxValue;
        Kingdom source = title.title_capital.kingdom;
        // 越亲近越好收：异文化最贵、异种其次、同种同文化最便宜(以前反过来，同文化要一万，几乎收不进来)
        if (source.GetEmpireCraftCulture() != empire.CoreKingdom.GetEmpireCraftCulture()) return 10000;
        if (source.getSpecies() != empire.CoreKingdom.getSpecies()) return 3000;
        return 1500;
    }

    public static bool TryAbsorbTitle(Empire empire, KingdomTitle title)
    {
        if (empire?.CoreKingdom == null || title == null || title.isRekt()) return false;
        // 固定法理(模组设置)：帝国法理也一并固定，不再自动吸收王国法理(玩家用神力照常可改)
        if (ModClass.KINGDOM_TITLE_FREEZE) return false;
        EmpireCore core = Get(empire) ?? newEmpireCore(empire);
        if (ContainsTitle(core, title)) return false;
        // 已在别的帝国法理里的不收；部落时代、宗法分封之初放开(用户 2026-10-26 选"法理随共事转移")：部落联盟、周室收共事部落、
        // 旧部落帝国留下的法理(那个帝国法理已没有现存帝国、或只有部落联盟用着，见 TribalFissionService.YieldsTitle)，
        // 收空了的帝国法理随即销毁。以前每个部落自立时各建了一个帝国法理，诸侯的法理永远进不了周室
        EmpireCore yielding = EmpireCores.Values.FirstOrDefault(other => other != null && other.id != core.id && ContainsTitle(other, title));
        if (yielding != null && (!TribalFissionService.YieldsTitle(yielding, empire) ||
                                 EmpireCores.Values.Any(other => other != null && other.id != core.id && other != yielding &&
                                                                 ContainsTitle(other, title)))) return false;
        if (!empire.kingdoms_hashset.Any(k => k != null && !k.isRekt() && title.getCities().Any(c => c != null && !c.isRekt() && c.kingdom == k))) return false;
        // 帝国核心法理可以自由扩张(不受王国法理的城市上限约束)，但只能扩张到同文化的法理，异族文化的法理吸收不进来
        string empireCulture = CultureService.GetEmpireDefaultCulture(empire);
        string titleCulture = CultureService.GetEffectiveTitleCulture(title);
        if (CultureService.IsValidCulture(empireCulture) && CultureService.IsValidCulture(titleCulture) &&
            !string.Equals(empireCulture, titleCulture, StringComparison.Ordinal)) return false;
        // 不跨大陆(用户 2026-10-17："哪怕我不开固定，也不应该形成横跨好几个大陆好几个文化和核心的超级大国")：
        // 王国法理的治所要和帝国法理的治所在同一块陆地上(标了天下标识的文化也不跨海)；
        // 列岛文化(文化配置标了 archipelago，用户 2026-10-21 选"列岛天下")隔着海峡、有城在本帝国水师辐射里的法理也收(见 StraitReach)
        object home = core.GetCoreCapital()?.getTile()?.region?.island ?? empire.CoreKingdom.capital?.getTile()?.region?.island;
        object there = title.title_capital?.getTile()?.region?.island;
        if (home != null && there != null && !ReferenceEquals(home, there) &&
            !(TianxiaSystem.IsArchipelago(empireCulture) && AcrossStrait(empire, title))) return false;
        int cost = GetAssimilationCost(empire, title);
        if (!TreasurySystem.TrySpend(empire.CoreKingdom, cost, TreasuryCategory.Policy)) return false;
        bool result = AddTitleToCore(core, title);
        if (!result) empire.CoreKingdom.AddMoney(cost, TreasuryCategory.Policy);
        if (result)
        {
            TranslateHelper.LogEmpireCoreAbsorbTitle(empire, title, core);
            TribalFissionService.DropEmptyCore(yielding);
        }
        return result;
    }

    // 这块法理有城在本帝国(连同各成员)水师的辐射里(隔海相望，见 StraitReach)
    private static bool AcrossStrait(Empire empire, KingdomTitle title) =>
        title.getCities().Any(city => city != null && !city.isRekt() && StraitReach.Reaches(empire.CoreKingdom, city));

    public static void RebindEmpire(Empire empire, EmpireCore core)
    {
        if (empire == null || core == null) return;
        long previousEmpireId = core.empire_id;
        core.empire_id = empire.id;
        empire.data.empire_core_id = core.id;
        RegisterEmpireHistory(core, empire.id);
        SyncCitiesFromTitles(core);
        if (previousEmpireId > 0 && previousEmpireId != empire.id)
        {
            if (ModClass.ALL_HISTORY_DATA.TryGetValue(previousEmpireId, out var oldHistory) && oldHistory != null && oldHistory.Count > 0)
            {
                empire.data.history ??= new List<EmpireCraftHistory>();
                if (empire.data.history.Count == 0)
                {
                    empire.data.history = new List<EmpireCraftHistory>(oldHistory);
                }
            }
        }
    }

    public static EmpireCore CreateCoreFromTitle(KingdomTitle title)
    {
        if (title == null || title.isRekt() || title.title_capital == null || title.title_capital.isRekt())
        {
            return null;
        }

        EmpireCore existing = title.title_capital.GetEmpireCore();
        if (existing != null)
        {
            return existing;
        }

        City capital = title.title_capital;
        Kingdom kingdom = capital.kingdom;
        EmpireCore core = new EmpireCore
        {
            id = OverallHelperFunc.IdGenerator.NextId(),
            empire_id = -1L,
            culture = kingdom?.culture?.id ?? -1L,
            default_culture = CultureService.GetRealmCulture(kingdom),
            name = NormalizeCoreName(string.IsNullOrWhiteSpace(title.data?.name)
                ? (kingdom?.name ?? capital.GetCityName())
                : title.data.name),
            create_timestamp = World.world.getCurWorldTime(),
            titlesRecord = new List<(double time, long titleId)>()
        };
        EmpireCores[core.id] = core;
        AddTitleToCore(core, title);
        return core;
    }

    public static bool AddTitleToCore(EmpireCore core, KingdomTitle title)
    {
        if (core == null || title == null || title.isRekt()) return false;
        bool changed = false;
        if (!ContainsTitle(core, title)) CultureService.PinTitleCultureIfFixed(title);

        // 都城没记核心时按法理记录找(以前只看都城记的，都城没记上就不从旧核心移出，同一法理挂在两个核心里)
        EmpireCore previousCore = title.title_capital?.GetEmpireCore();
        if (previousCore == null || !ContainsTitle(previousCore, title)) previousCore = LawfulCoreOf(title);
        if (previousCore != null && previousCore.id != core.id)
        {
            RemoveTitleFromCore(previousCore, title);
        }

        if (core.AddTitle(title))
        {
            changed = true;
            foreach (Empire empire in GetEmpires(core))
            {
                empire.data.last_legal_peerage_timestamp = -1L;
            }
        }

        SyncCitiesFromTitles(core);
        return changed;
    }

    public static bool RemoveTitleFromCore(EmpireCore core, KingdomTitle title)
    {
        if (core == null || title == null || title.isRekt()) return false;
        if (ContainsTitle(core, title)) CultureService.PinTitleCultureIfFixed(title);
        bool changed = core.RemoveTitle(title);
        SyncCitiesFromTitles(core);
        return changed;
    }

    // force：玩家神力、旧档部落帝国的静默撤去。其余是政权更替时顺手销毁(军阀、法统之争、现代国家……)：
    // 冻结法理时有法理的正式帝国法理留着，只解除绑定，空着等后来者；伪法理、军阀临时法理、没有法理的照旧销毁
    public static bool DestroyEmpireCore(EmpireCore core, bool force = false)
    {
        if (core == null) return false;
        if (!force && ModClass.KINGDOM_TITLE_FREEZE && IsFormalCore(core) && GetTitles(core).Count > 0)
        {
            foreach (var bound in ModClass.EMPIRE_MANAGER.ToList())
                if (bound?.data?.empire_core_id == core.id) bound.data.empire_core_id = -1L;
            core.empire_id = -1L;
            return false;
        }
        foreach (KingdomTitle title in GetTitles(core).ToList())
            CultureService.PinTitleCultureIfFixed(title);
        // 它作主的天下交给别的成员(见 TianxiaSystem.OnCoreDestroyed)
        EmpireCraft.Scripts.GeneralSystems.TianxiaSystem.OnCoreDestroyed(core);
        foreach (var city in World.world.cities.list)
        {
            if (city == null || city.isRekt()) continue;
            if (city.GetEmpireCoreID() == core.id)
            {
                city.SetEmpireCore(null);
            }
        }

        foreach (var empire in ModClass.EMPIRE_MANAGER.ToList())
        {
            if (empire == null || empire.IsArchived()) continue;
            if (empire.data?.empire_core_id == core.id)
            {
                empire.data.empire_core_id = -1L;
            }
        }

        EmpireCraft.Scripts.GeneralSystems.TitleAffinitySystem.Touch();
        return EmpireCores.Remove(core.id);
    }
}
