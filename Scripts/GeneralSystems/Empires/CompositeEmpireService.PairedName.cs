using System;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 两套国号(用户 2026-12-24 "或者仿照元朝两套国号""哪个文化占优哪个国号放大另一个国号放下面小字")：
//   · 兼用、从俗：正式国号改成汉式的，本族旧号留着并用(大元、大蒙古)；
//   · 分治：朝廷照本族旧制，正式国号不动，对华夏之地另立一个汉式国号；
//   · 铭牌上哪种文化在治下人多，哪个国号写大字，另一个写在下面作小字；融合完成、易俗、北归以后只剩一个。
// 正式国号后来又改了(改朝、赐号、手改)的，这一对作废，不再显示
public static partial class CompositeEmpireService
{
    // 换大小字要多过对方几成(免得两边差不多时年年对调)
    private const float NameLeadMargin = 0.05f;

    private static void SetPair(Empire empire, string name, string prefix, bool han)
    {
        if (string.IsNullOrWhiteSpace(name)) return;
        empire.data.paired_name = name.Trim();
        empire.data.paired_pre = prefix ?? "";
        empire.data.paired_han = han;
        empire.data.paired_beside = empire.GetEmpireName();
        PopulationShares(empire, GetRulingCulture(empire), GetInstitutionalCulture(empire), out float ruling, out float institutional);
        empire.data.han_name_leads = institutional > ruling;
    }

    private static void ClearPair(Empire empire)
    {
        empire.data.paired_name = empire.data.paired_pre = empire.data.paired_beside = "";
        empire.data.paired_han = empire.data.han_name_leads = false;
    }

    private static void WeighNames(Empire empire, float rulingShare, float institutionalShare)
    {
        if (string.IsNullOrEmpty(empire.data.paired_name)) return;
        float lead = institutionalShare - rulingShare;
        if (Math.Abs(lead) > NameLeadMargin) empire.data.han_name_leads = lead > 0f;
    }

    // 并用的另一个国号(带"大"一类前缀)；没有为空。leads：它那种文化在治下人多，该写大字
    public static string PairedName(Empire empire, out bool leads)
    {
        leads = false;
        EmpireData data = empire?.data;
        if (string.IsNullOrEmpty(data?.paired_name) || !Unmerged(empire) || empire.CoreKingdom?.HasCustomCountryNaming() == true ||
            !string.Equals(data.paired_beside, empire.GetEmpireName(), StringComparison.Ordinal)) return null;
        leads = data.paired_han == data.han_name_leads;
        return string.IsNullOrEmpty(data.paired_pre) ? data.paired_name : OverallHelperFunc.JoinNameParts(LM.Get(data.paired_pre), data.paired_name);
    }

    // 分治的朝廷对华夏之地另立汉式国号：法理配好的汉名、主法理的汉名、都城所在的中原法理，都没有取美号
    private static void PairDualName(Empire empire)
    {
        if (!string.IsNullOrEmpty(empire.data.paired_name) || !Unmerged(empire) || empire.CoreKingdom?.data == null || empire.CoreKingdom.isRekt() ||
            empire.CoreKingdom.HasCustomCountryNaming() || SubTianxia.BestowedName(empire.CoreKingdom).Length > 0) return;
        string culture = GetInstitutionalCulture(empire), now = empire.GetEmpireName();
        if (InstitutionSystem.GetCultureLine(culture) != "Huaxia" || HanName(now, culture)) return;
        string prefix = "", source = "main_title_history", name = Free(empire, CultureNames.Configured(empire, culture));
        if (name != null && !string.IsNullOrWhiteSpace(RealmNamingSystem.GrandNameMeaning(culture, name))) prefix = RealmNamingSystem.GrandPrefix;
        if (name == null && (HanTitleName(empire, culture) ?? SeatTitleName(empire, culture)) is { } title)
        {
            name = title.Name;
            source = title.Source;
        }
        if (name == null)
        {
            // 取美号会顺手改正式国号的前缀与出处，取完还原
            string pre = empire.data.directPre;
            int origin = empire.data.name_source;
            name = RealmNamingSystem.ConquestGrandName(empire, culture);
            prefix = empire.data.directPre;
            source = "grand_name";
            empire.data.directPre = pre;
            empire.data.name_source = origin;
        }
        if (string.IsNullOrWhiteSpace(name) || name == now) return;
        SetPair(empire, name, prefix, true);
        string text = string.Format(LM.Get("conquest_name_paired_notice"), now, PairedName(empire, out _) ?? name);
        TranslateHelper.LogMajor(text, empire.CoreKingdom);
        empire.RecordHistory(directContent: text);
        LogService.LogInfo($"[EmpireCraft][入主定号] {text}({source})");
    }
}
