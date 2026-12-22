using System;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 失都改称(模拟宋室南渡称"南宋"、晋室东迁称"东晋")：
//   统一王朝(有帝国核心)的核心首都落到别国手里满 LostYears 年，始终没能夺回，
//   国号前加方位——按现今都城在旧都的哪个方向：在南称"南"、在东称"东"……；
//   原来的前缀(如"大")先记下，日后收复旧都就去掉方位、恢复原称。每年检查一次(见 WorldYearlyScans)。
// 西方封建帝国不加方位，按现都城所在的法理称呼(用户 2026-12-08 "西方封建丢失了法理土地就只能按照当前首都的法理来称呼"，
//   取代 12-07 的"失称帝法理首府满十年降为王国")：丢了称帝法理(本土)——都城不在里面(兼属的城也算里面)、也没占着过半的城
//   (见 RealmNameRules.HomelandLost)——国号改用都城所在的帝国法理名；那个名已有别国在用、或都城不在任何正式帝国法理里，
//   用都城所在的王国法理名。只改国号，称帝法理不改绑。都城搬回称帝法理、或又据有本土，就改回原号。
//   以前只看都城在不在称帝法理里，迁了都就改，查理曼都亚琛开局即成德意志帝国(用户 2026-12-19 转群友反馈)。
//   持普世之名的(名号随天下，见 RealmNamingSystem.Universal)、剧本定的、玩家自定国名的不动。
public static class CapitalLossNamingSystem
{
    private const int LostYears = 50;
    private static double _lastScan = -1d;

    private static readonly string[] Directions = { "Eastern", "Western", "Southern", "Northern" };

    public static void TryYearlyScan()
    {
        if (World.world == null || ModClass.EMPIRE_MANAGER == null) return;
        double now = World.world.getCurWorldTime();
        if (_lastScan >= 0d && now >= _lastScan && Date.getYearsSince(_lastScan) < 1) return;
        _lastScan = now;
        // 先补记地名，再查国号是不是地名(见 RealmNamingSystem.TryRetitlePlaceName)
        try { RealmNamingSystem.MarkPlaceTitles(); }
        catch (Exception exception) { LogService.LogWarning($"[EmpireCraft] 补记地名失败: {exception.Message}"); }
        foreach (Empire empire in ModClass.EMPIRE_MANAGER)
        {
            try
            {
                Check(empire, now);
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft] 失都改称检查失败: {exception.Message}");
            }
        }
    }

    private static void Check(Empire empire, double now)
    {
        if (empire?.data == null || empire.isRekt() || empire.IsArchived()) return;
        Kingdom core = empire.CoreKingdom;
        if (core == null || core.isRekt() || core.capital == null) return;
        if (WesternFeudal(empire))
        {
            CheckWesternCapital(empire, core);
            return;
        }
        if (core.HasCustomCountryNaming()) return;
        // 国号是城名、州名的，改国号(见 RealmNamingSystem.TryRetitlePlaceName)
        // 立国后攀附同姓前代改号(李寿改成为汉、刘䶮改越为汉，见 RealmNamingSystem.TryAncestralRename)
        if (!RealmNamingSystem.TryRetitlePlaceName(empire)) RealmNamingSystem.TryAncestralRename(empire);
        // 没有哪朝坐过的法理首府不算旧都
        City oldCapital = EmpireCoreManager.Get(empire)?.GetSeatedCapital();
        if (oldCapital == null || oldCapital.isRekt()) return;
        EmpireData data = empire.data;
        bool lost = oldCapital.kingdom == null || oldCapital.kingdom.GetEmpire() != empire;
        if (!lost)
        {
            data.core_capital_lost_since = -1d;
            if (!data.capital_loss_prefix_applied) return;
            // 还于旧都：去掉方位，恢复原称
            string southern = empire.GetEmpireFullName();
            data.directPre = data.capital_loss_previous_prefix ?? "";
            data.capital_loss_prefix_applied = false;
            data.capital_loss_previous_prefix = "";
            TranslateHelper.LogEventMessage(string.Format(LM.Get("capital_loss_restored"), southern,
                oldCapital.GetCityName(), empire.GetEmpireFullName()), core);
            return;
        }
        if (data.core_capital_lost_since < 0d || now < data.core_capital_lost_since)
        {
            data.core_capital_lost_since = now;
            return;
        }
        if (data.capital_loss_prefix_applied || Date.getYearsSince(data.core_capital_lost_since) < LostYears) return;
        if (core.capital == null || core.capital == oldCapital) return;
        // 教宗授的"神圣"不是方位，失都也不拿方位顶掉它
        if (OverallHelperFunc.IsHolyPrefix(data)) return;
        // 复国称帝时定下的方位是本朝国号的一部分，失都不改(只显示行在，见 RealmNamingSystem)
        if (RealmNamingSystem.KeepsFoundingPrefix(empire)) return;
        string before = empire.GetEmpireFullName();
        data.capital_loss_previous_prefix = Array.IndexOf(Directions, data.directPre) >= 0 ? "" : data.directPre ?? "";
        data.directPre = DirectionFrom(oldCapital.city_center, core.capital.city_center);
        data.capital_loss_prefix_applied = true;
        FiscalDiagnostics.Count("失都改称");
        TranslateHelper.LogEventMessage(string.Format(LM.Get("capital_loss_renamed"), before, oldCapital.GetCityName(),
            LostYears, empire.GetEmpireFullName()), core);
    }

    // 西方的封建制帝国(核心国是封建制)
    private static bool WesternFeudal(Empire empire) =>
        RealmNamingSystem.IsWestern(empire) && empire.CoreKingdom.GetRegime()?.type == EmpireCraft.Scripts.Regimes.RegimeType.Feudalism;

    // 按现都城所在的法理称呼(见文件头)
    private static void CheckWesternCapital(Empire empire, Kingdom core)
    {
        EmpireData data = empire.data;
        if (core.HasCustomCountryNaming() || RealmNamingSystem.HoldsUniversal(empire)) return;
        EmpireCore bound = EmpireCoreManager.Get(empire);
        City capital = core.capital;
        if (bound == null || capital == null || capital.isRekt()) return;
        string current = empire.GetEmpireName();
        // 剧本定的国号不按都城改；旧档里照旧规矩改掉了的，悄悄改回剧本的号
        if (data.name_source == RealmNamingSystem.SourceScenario)
        {
            if (string.IsNullOrWhiteSpace(data.capital_named_before)) return;
            string scripted = data.capital_named_before;
            data.capital_named_before = "";
            if (string.Equals(scripted, current, StringComparison.Ordinal)) return;
            string before = empire.GetEmpireFullName();
            empire.SetEmpireName(scripted, preserveEmpireType: true);
            LogService.LogInfo($"[EmpireCraft][都城改号] 剧本国号不随都城改，{before} 复称 {empire.GetEmpireFullName()}");
            return;
        }
        EmpireCore capitalCore = capital.GetEmpireCore();
        // 兼属进本土的城也算本土(查理曼的亚琛本属德意志，兼属纽斯特里亚，见 DeJureShareSystem)
        bool inside = capitalCore == bound || EmpireCoreManager.EnumerateCities(bound).Any(city => city == capital);
        (int held, int total) = RealmNamingSystem.Holding(bound, core);
        if (!RealmNameRules.HomelandLost(inside, held, total))
        {
            if (string.IsNullOrWhiteSpace(data.capital_named_before)) return;
            string restore = data.capital_named_before;
            data.capital_named_before = "";
            if (string.Equals(restore, current, StringComparison.Ordinal)) return;
            Rename(empire, core, restore, inside ? "western_capital_name_restored" : "western_capital_name_homeland", capital);
            return;
        }
        string target = null;
        if (capitalCore != null && RealmNamingSystem.IsFormalCore(capitalCore))
        {
            string coreName = RealmNamingSystem.CoreName(capitalCore);
            Empire holder = RealmNamingSystem.HolderOf(capitalCore, empire);
            if (!string.IsNullOrWhiteSpace(coreName) && holder == null && !NameTaken(coreName, empire)) target = coreName;
        }
        if (target == null)
        {
            string titleName = EmpireCoreManager.NormalizeCoreName(capital.GetTitle()?.data?.name);
            if (!string.IsNullOrWhiteSpace(titleName) && !NameTaken(titleName, empire)) target = titleName;
        }
        if (string.IsNullOrWhiteSpace(target) || string.Equals(target, current, StringComparison.Ordinal)) return;
        if (string.IsNullOrWhiteSpace(data.capital_named_before)) data.capital_named_before = current;
        Rename(empire, core, target, "western_capital_name_changed", capital);
    }

    // 别的现存帝国已用这个国号
    private static bool NameTaken(string name, Empire except) =>
        ModClass.EMPIRE_MANAGER.Any(other => other?.data != null && other != except && !other.isRekt() && !other.IsArchived() &&
                                             string.Equals(other.GetEmpireName(), name, StringComparison.Ordinal));

    private static void Rename(Empire empire, Kingdom core, string name, string key, City capital)
    {
        string before = empire.GetEmpireFullName();
        empire.SetEmpireName(name, preserveEmpireType: true);
        string after = empire.GetEmpireFullName();
        if (string.Equals(before, after, StringComparison.Ordinal)) return;
        string text = string.Format(LM.Get(key), before, capital.GetCityName(), after);
        empire.RecordHistory(directContent: text, actorId: empire.EmperorPerson.Id, kingdomId: core.id);
        TranslateHelper.LogMajor(text, core);
        FiscalDiagnostics.Count("西方都城改号");
        LogService.LogInfo($"[EmpireCraft][都城改号] {before} → {after}(都城 {capital.GetCityName()})");
    }

    // 南明结成(见 SouthernRetreatSystem)：京师已失、朝廷在别处，不等五十年当场冠方位；收复京师照旧去掉(见 Check)
    public static bool ApplyNow(Empire empire)
    {
        if (empire?.data == null || empire.isRekt() || empire.IsArchived()) return false;
        Kingdom core = empire.CoreKingdom;
        if (core == null || core.isRekt() || core.capital == null || core.HasCustomCountryNaming()) return false;
        City oldCapital = EmpireCoreManager.Get(empire)?.GetSeatedCapital();
        if (oldCapital == null || oldCapital.isRekt() || core.capital == oldCapital) return false;
        if (oldCapital.kingdom != null && oldCapital.kingdom.GetEmpire() == empire) return false;
        EmpireData data = empire.data;
        if (data.capital_loss_prefix_applied || OverallHelperFunc.IsHolyPrefix(data) || RealmNamingSystem.KeepsFoundingPrefix(empire))
            return false;
        if (data.core_capital_lost_since < 0d) data.core_capital_lost_since = World.world.getCurWorldTime();
        data.capital_loss_previous_prefix = Array.IndexOf(Directions, data.directPre) >= 0 ? "" : data.directPre ?? "";
        data.directPre = DirectionFrom(oldCapital.city_center, core.capital.city_center);
        data.capital_loss_prefix_applied = true;
        return true;
    }

    // 行在：华夏王朝的核心王国(直隶)在核心首都失陷期间(不必满五十年)，类别改称"行在"
    public static bool IsTemporaryCapital(Kingdom kingdom)
    {
        if (kingdom?.data == null || kingdom.isRekt() || !kingdom.isCiv()) return false;
        Empire empire = kingdom.GetEmpire();
        if (empire?.data == null || empire.CoreKingdom != kingdom || empire.IsArchived()) return false;
        if (!kingdom.GetKingdomType().ToString().EndsWith("_centre", StringComparison.Ordinal)) return false;
        City oldCapital = EmpireCoreManager.Get(empire)?.GetSeatedCapital();
        if (oldCapital == null || oldCapital.isRekt() || kingdom.capital == oldCapital) return false;
        if (oldCapital.kingdom != null && oldCapital.kingdom.GetEmpire() == empire) return false;
        return InstitutionSystem.GetCultureLine(CultureService.GetRealmCulture(kingdom)) == "Huaxia";
    }

    // 新都在旧都的哪个方向(地图 y 轴朝北)
    private static string DirectionFrom(Vector2 oldPos, Vector2 newPos)
    {
        float dx = newPos.x - oldPos.x, dy = newPos.y - oldPos.y;
        if (Mathf.Abs(dx) > Mathf.Abs(dy)) return dx > 0f ? "Eastern" : "Western";
        return dy > 0f ? "Northern" : "Southern";
    }
}
