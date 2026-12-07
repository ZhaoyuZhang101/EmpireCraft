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
//   原来的前缀(如"大")先记下，日后收复旧都就去掉方位、恢复原称。每年检查一次(见 CityPatch 的年度扫描)。
// 西方封建帝国不加方位(用户 2026-12-07 选"降为王国"：波兰帝国丢了波兰、都城迁到伏尔加还叫波兰帝国、还称神圣罗马)：
//   称帝法理的首府落到帝国之外满 WesternLostYears 年没收回，帝号不保，帝国解散、核心国退回王国，成员各自独立，
//   十年内不再称帝(沿用称帝失败的冷却)；之后够格再照常称帝。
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
            CheckWesternLoss(empire, core, now);
            return;
        }
        if (core.HasCustomCountryNaming()) return;
        City oldCapital = EmpireCoreManager.Get(empire)?.GetCoreCapital();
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
        if (core.capital == oldCapital) return;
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

    public const int WesternLostYears = 10;

    // 西方的封建制帝国(核心国是封建制)
    private static bool WesternFeudal(Empire empire) =>
        RealmNamingSystem.IsWestern(empire) && empire.CoreKingdom.GetRegime()?.type == EmpireCraft.Scripts.Regimes.RegimeType.Feudalism;

    // 西方封建帝国失称帝法理首府满 WesternLostYears 年：降为王国(见文件头)
    private static void CheckWesternLoss(Empire empire, Kingdom core, double now)
    {
        City oldCapital = EmpireCoreManager.Get(empire)?.GetCoreCapital();
        if (oldCapital == null || oldCapital.isRekt()) return;
        EmpireData data = empire.data;
        if (oldCapital.kingdom != null && oldCapital.kingdom.GetEmpire() == empire)
        {
            data.core_capital_lost_since = -1d;
            return;
        }
        if (data.core_capital_lost_since < 0d || now < data.core_capital_lost_since)
        {
            data.core_capital_lost_since = now;
            return;
        }
        int years = Date.getYearsSince(data.core_capital_lost_since);
        if (years < WesternLostYears) return;
        string text = string.Format(LM.Get("western_core_lost_downgrade"), empire.GetEmpireFullName(), oldCapital.GetCityName(),
            years, core.GetKingdomName());
        empire.RecordHistory(directContent: text, actorId: empire.EmperorPerson.Id, kingdomId: core.id);
        TranslateHelper.LogMajor(text, core);
        if (empire.EmperorPerson.Exists) empire.EmperorPerson.Note(text);
        foreach (Kingdom member in empire.kingdoms_hashset.ToList())
        {
            if (member == null || member == core || member.isRekt()) continue;
            var regime = member.GetRegime();
            regime?.SetAllowDiplomacy(true);
            regime?.SetAllowSupportCenterArmy(false);
        }
        core.GetOrCreate().empire_formation_failed_timestamp = World.world.getCurWorldTime();
        FiscalDiagnostics.Count("西方失法理降王国");
        LogService.LogInfo($"[EmpireCraft][失都] {empire.GetEmpireFullName()} 失 {oldCapital.GetCityName()} {years} 年，降为王国 {core.GetKingdomName()}");
        ModClass.EMPIRE_MANAGER.dissolveEmpire(empire);
    }

    // 南明结成(见 SouthernRetreatSystem)：京师已失、朝廷在别处，不等五十年当场冠方位；收复京师照旧去掉(见 Check)
    public static bool ApplyNow(Empire empire)
    {
        if (empire?.data == null || empire.isRekt() || empire.IsArchived()) return false;
        Kingdom core = empire.CoreKingdom;
        if (core == null || core.isRekt() || core.capital == null || core.HasCustomCountryNaming()) return false;
        City oldCapital = EmpireCoreManager.Get(empire)?.GetCoreCapital();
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
        City oldCapital = EmpireCoreManager.Get(empire)?.GetCoreCapital();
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
