using System;
using System.Collections.Generic;
using EmpireCraft.Scripts.GameClassExtensions;
using System.Linq;

namespace EmpireCraft.Scripts.Layer;

// 已亡帝国名录：帝国解散时就从帝国管理器里移除(见 EmpireManager.dissolveEmpire)，帝国列表的"已亡"一栏
// 以前按管理器里标了已亡的帝国显示，于是正常灭亡的帝国直接从列表消失。改按这份名录显示；史书按帝国编号存在 ALL_HISTORY_DATA。
// 皇族王国接续(见 Empire.ReplaceEmpire)是同一帝国的延续，不记
public class FallenEmpireRecord
{
    public long id { get; set; } = -1L;
    public string name { get; set; } = "";
    public string culture { get; set; } = "";
    public double established_at { get; set; } = -1d;
    // 灭亡时间；-1 = 旧档补记，不知道何时灭亡
    public double fallen_at { get; set; } = -1d;
    public int years { get; set; }
    public string last_ruler { get; set; } = "";
    // 国史条目用(见 NationWiki)：帝国法理(找前朝后继)、末都、亡于谁(末都落入之国)、余部(中央国还在、退为王国)；旧档没有
    public long core_id { get; set; } = -1L;
    public string capital { get; set; } = "";
    public string fallen_by { get; set; } = "";
    public string remnant { get; set; } = "";
    // 旗帜沿革(中央国挂过的旗，见 KingdomFlagSystem)；旧档、没有生成旗的为空
    public List<EmpireCraft.Scripts.Data.FlagEntry> flags { get; set; }
    // 西方封建制只称王、不称帝(见 WesternTitles)：国史条目写王国、称王；旧档没有，按帝国
    public bool styled_king { get; set; }
    // 史称第几帝国(见 Empire.AssignWesternOrdinal)；0 = 没有后继，不写
    public int ordinal { get; set; }
}

public static class FallenEmpireRecords
{
    public static List<FallenEmpireRecord> Records = new();

    public static void ResetWorldState() => Records = new List<FallenEmpireRecord>();

    public static void Load(List<FallenEmpireRecord> records) =>
        Records = records?.Where(record => record != null).ToList() ?? new List<FallenEmpireRecord>();

    public static List<FallenEmpireRecord> Save() => Records;

    // 解散之前调用(核心国还在，取得到文化、国号)
    public static void Record(Empire empire, bool known = true)
    {
        if (empire?.data == null || Records.Any(record => record?.id == empire.data.id)) return;
        string culture = "";
        try
        {
            culture = empire.GetCulture() ?? "";
        }
        catch
        {
            // 旧档已亡帝国没有核心王国
        }
        EmpireCraftHistory last = empire.data.currentHistory ?? empire.data.history?.LastOrDefault();
        double established = empire.data.timestamp_established_time;
        int recorded = empire.data.history?.Sum(history => history?.total_time ?? 0) ?? 0;
        int years = known ? EmpireCraft.Scripts.GeneralSystems.RealmAge.Years(empire) : recorded;
        string ruler = last?.emperor;
        if (string.IsNullOrWhiteSpace(ruler)) ruler = empire.EmperorPerson.Name;
        string name = "";
        try
        {
            name = empire.GetEmpireFullName();
        }
        catch
        {
            name = last?.empire_full_name ?? "";
        }
        var record = new FallenEmpireRecord
        {
            id = empire.data.id,
            name = string.IsNullOrWhiteSpace(name) ? last?.empire_full_name ?? empire.data.name ?? "" : name,
            culture = culture,
            established_at = established,
            fallen_at = known ? World.world?.getCurWorldTime() ?? -1d : -1d,
            years = years < 1 ? 1 : years,
            last_ruler = ruler
        };
        if (empire.data.western_ordinal >= 2) record.ordinal = empire.data.western_ordinal;
        if (known) NoteEnd(empire, record);
        try
        {
            record.styled_king = EmpireCraft.Scripts.GeneralSystems.WesternTitles.StyledAtFall(empire);
        }
        catch (Exception)
        {
            // 取不到等级就按帝国
        }
        try
        {
            record.flags = EmpireCraft.Scripts.GeneralSystems.KingdomFlagSystem.HistoryCopy(empire.CoreKingdom);
        }
        catch (Exception)
        {
            // 取不到旗就不记沿革
        }
        Records.Add(record);
    }

    // 亡国报一条，点开是这一国的总论(见 ScreenFeedPatch、AnnalsPage)；历年太短、没填写作接口的不报
    public static void Announce(long id, Kingdom core)
    {
#if !EC_SERVER
        if (!EmpireCraft.Scripts.GeneralSystems.ScribeSettings.Current.Ready) return;
#endif
        FallenEmpireRecord record = Records.Find(item => item?.id == id);
        if (record == null || record.fallen_at < 0d || record.years < EmpireCraft.Scripts.GeneralSystems.ScribeArchive.Rules.fall_notice_years) return;
        // 国祚只算本朝，君主也只数本朝的
        List<EmpireCraftHistory> pages = Histories(record).Where(reign => !string.IsNullOrEmpty(reign.emperor)).ToList();
        int rulers = pages.Count - EmpireCraft.Scripts.GeneralSystems.ReignClock.DynastyStart(pages);
        EmpireCraft.Scripts.GamePatches.ScreenFeedPatch.PendingFallen = id;
        try
        {
            EmpireCraft.Scripts.HelperFunc.TranslateHelper.LogMajor(string.Format(NeoModLoader.General.LM.Get("scribe_fall_notice"), record.name, record.years, Math.Max(1, rulers)), core);
        }
        finally
        {
            EmpireCraft.Scripts.GamePatches.ScreenFeedPatch.PendingFallen = -1L;
        }
    }

    // 亡时情形：末都(中央国的都城，中央国没了取原都)此刻在谁手里；中央国还在就是余部
    private static void NoteEnd(Empire empire, FallenEmpireRecord record)
    {
        try
        {
            record.core_id = EmpireCoreManager.Get(empire)?.id ?? -1L;
            Kingdom core = empire.CoreKingdom;
            bool coreAlive = core?.data != null && !core.isRekt();
            City capital = coreAlive ? core.capital : null;
            if (capital?.data == null || capital.isRekt()) capital = empire.OriginalCapital;
            if (capital?.data != null && !capital.isRekt())
            {
                record.capital = capital.GetCityName();
                Kingdom holder = capital.kingdom;
                if (holder?.data != null && !holder.isRekt() && holder != core && holder.GetEmpire() != empire)
                    record.fallen_by = holder.GetKingdomFullName();
            }
            if (coreAlive) record.remnant = core.GetKingdomFullName();
        }
        catch (Exception)
        {
            // 取不到就只记年份
        }
    }

    // 旧档：以前解散不从管理器移除，已亡帝国还留在管理器里，补进名录
    public static void AdoptArchived(IEnumerable<Empire> empires)
    {
        foreach (Empire empire in empires?.ToList() ?? new List<Empire>())
            if (empire?.data != null && empire.IsArchived()) Record(empire, known: false);
    }

    public static List<EmpireCraftHistory> Histories(FallenEmpireRecord record)
    {
        if (record == null || ModClass.ALL_HISTORY_DATA == null ||
            !ModClass.ALL_HISTORY_DATA.TryGetValue(record.id, out List<EmpireCraftHistory> histories) || histories == null)
            return new List<EmpireCraftHistory>();
        return histories.Where(history => history != null).ToList();
    }

    // 清理灭亡超过若干年的(旧档补记的不知何时灭亡，按立国算)；史书仍留在 ALL_HISTORY_DATA，帝国法理窗口照样查得到
    public static void PurgeOlderThanYears(int years)
    {
        Records.RemoveAll(record =>
        {
            double at = record.fallen_at >= 0d ? record.fallen_at : record.established_at;
            return at > 0d && Date.getYearsSince(at) > years;
        });
    }
}
