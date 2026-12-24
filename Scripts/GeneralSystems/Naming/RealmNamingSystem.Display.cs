using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;

namespace EmpireCraft.Scripts.GeneralSystems;

// 天下之名的界面文字：帝国窗口档案栏的国号来源、各京与第二直隶；天下窗口改基名
public static partial class RealmNamingSystem
{
    // 国号来源一行(旧规则定的不显示)
    // 西方说公爵领、王国(见 WesternTerms)
    public static string NameSourceLine(Empire empire) =>
        WesternTerms.Text(NameSourceLineRaw(empire), WesternTerms.Western(empire));

    private static string NameSourceLineRaw(Empire empire)
    {
        if (empire?.data == null) return "";
        if (empire.data.title_claim_yielded)
            return string.Format(LM.Get("realm_name_source_yielded"), empire.data.title_claim_name);
        switch (empire.data.name_source)
        {
            case SourceEmpireTitle:
            {
                string core = CoreName(EmpireCoreManager.Get(empire.data.named_core_id));
                return string.IsNullOrWhiteSpace(core) ? "" : string.Format(LM.Get("realm_name_source_title"), core);
            }
            case SourceRestoration:
                return string.Format(LM.Get("realm_name_source_restored"), empire.GetEmpireName(),
                    LM.Get(string.IsNullOrWhiteSpace(empire.data.founding_prefix) ? RealmNameRules.Later : empire.data.founding_prefix));
            case SourceGrandName:
                return string.IsNullOrWhiteSpace(empire.data.name_place_title)
                    ? LM.Get("realm_name_source_grand")
                    : string.Format(LM.Get("realm_name_source_grand_place"), empire.data.name_place_title);
            case SourceKingdomTitle:
                return string.IsNullOrWhiteSpace(empire.data.name_blocked_core)
                    ? string.Format(LM.Get("realm_name_source_own"), empire.GetEmpireName())
                    : string.Format(LM.Get("realm_name_source_own_blocked"), empire.GetEmpireName(), empire.data.name_blocked_core);
            case SourceScenario:
                return LM.Get("realm_name_source_scenario");
            case SourceRebelBanner:
                return string.Format(LM.Get("realm_name_source_banner"), empire.GetEmpireName());
            case SourceUsurper:
                return string.Format(LM.Get("realm_name_source_usurper"), empire.GetEmpireName());
            case SourceEnfeoffed:
                return string.Format(LM.Get("realm_name_source_enfeoffed"), empire.GetEmpireName());
            case SourceAncestral:
                return string.Format(LM.Get("realm_name_source_ancestral"), empire.GetEmpireName(), empire.data.ancestral_surname ?? "");
            case SourceGranted:
                return string.Format(LM.Get("realm_name_source_granted"), empire.GetEmpireName(), empire.data.ancestral_surname ?? "");
            case SourceTianxia:
            {
                EmpireCore lead = NamedTianxia(empire);
                return lead == null ? "" : string.Format(LM.Get("realm_name_source_tianxia"), TianxiaSystem.Name(lead));
            }
            default:
                return "";
        }
    }

    // 称帝定号的来由(华夏)，照史书口吻：据某故地、兴于某地、先封某王、取美名(连同取义)、复祖号、打前朝旗号、攀附同姓；
    // 与前朝同号加了方位的补一句"史称某"。别的来源、别的文化返回空(照旧写"以某为依据，定国号为某")
    public static string FoundingNameReason(Empire empire, EmpireFoundingNameChoice choice, string founder)
    {
        if (!Enabled || empire?.data == null || choice == null ||
            !IsHuaxia(empire) && choice.Source != EmpireFoundingNameSource.GrantedSurname) return "";
        string name = EmpireCoreManager.NormalizeCoreName(empire.GetEmpireName());
        string extra = "", key;
        switch (choice.Source)
        {
            case EmpireFoundingNameSource.DominionCore:
                key = "empire_name_reason_dominion";
                break;
            case EmpireFoundingNameSource.Ancestral:
                key = "empire_name_reason_ancestral";
                extra = choice.SourceName;
                break;
            case EmpireFoundingNameSource.GrantedSurname:
                key = "empire_name_reason_granted";
                extra = choice.SourceName;
                break;
            case EmpireFoundingNameSource.Enfeoffed:
                key = "empire_name_reason_enfeoffed";
                break;
            case EmpireFoundingNameSource.GrandName:
                extra = GrandNameMeaning(CultureService.GetRealmCulture(empire.CoreKingdom), choice.Name);
                key = string.IsNullOrWhiteSpace(extra) ? "empire_name_reason_grand" : "empire_name_reason_grand_meaning";
                break;
            case EmpireFoundingNameSource.RestoredAncestral:
                key = "empire_name_reason_restored";
                break;
            case EmpireFoundingNameSource.RebelBanner:
                key = "empire_name_reason_banner";
                break;
            case EmpireFoundingNameSource.MainTitle when empire.data.name_source == SourceKingdomTitle:
                key = "empire_name_reason_own";
                break;
            default:
                return "";
        }
        string text = string.Format(LM.Get(key), founder, name, extra);
        if (choice.Source != EmpireFoundingNameSource.GrandName && !string.IsNullOrWhiteSpace(empire.data.directPre))
            text += string.Format(LM.Get("empire_name_reason_prefix"), empire.GetEmpireFullName());
        return text;
    }

    // 各京一行：京师 某城 · 东京 某城……
    public static string JingLine(Empire empire)
    {
        List<Data.JingRecord> records = empire?.data?.jing;
        if (records == null || records.Count == 0) return "";
        IEnumerable<string> parts = records.Where(record => record != null).Select(record =>
            $"{MultiCapitalSystem.JingName(record)} {World.world?.cities?.get(record.city_id)?.GetCityName() ?? ""}");
        return string.Format(LM.Get("realm_jing_line"), string.Join(" · ", parts));
    }

    // 第二直隶一行：国名(储君名 / 空缺)
    public static string ZhiliLine(Empire empire)
    {
        long id = empire?.data?.zhili_kingdom_id ?? -1L;
        Kingdom zhili = id < 0 ? null : World.world?.kingdoms?.get(id);
        if (zhili == null || !MultiCapitalSystem.IsZhili(zhili)) return "";
        string ruler = zhili.HasRulerPerson() ? zhili.RulerPerson().Name : LM.Get("realm_zhili_vacant");
        return string.Format(LM.Get("realm_zhili_line"), zhili.GetKingdomFullName(), ruler);
    }

    // 天下窗口改天下基名：已以天下之名为号的(普世皇帝、唯一合法政府)跟着改
    public static void SetTianxiaBase(EmpireCore anyCore, string value)
    {
        EmpireCore lead = TianxiaSystem.Lead(anyCore);
        if (lead == null) return;
        lead.tianxia_base_name = value?.Trim() ?? "";
        string baseName = TianxiaBaseName(lead);
        if (string.IsNullOrWhiteSpace(baseName) || ModClass.EMPIRE_MANAGER == null) return;
        foreach (Empire empire in ModClass.EMPIRE_MANAGER.ToList())
        {
            if (empire?.data == null || empire.isRekt() || empire.IsArchived()) continue;
            // 日本的国号就是天下名
            if (JapanCourt.RealmName(empire) == baseName) JapanCourt.RefreshName(empire);
            var papal = PapacySystem.State(empire);
            bool universal = papal != null && papal.universal_lead_id == lead.id && !papal.universal_suspended;
            bool modern = empire.data.constitutional_economy?.named_after_tianxia_lead_id == lead.id;
            if (!universal && !modern) continue;
            empire.SetEmpireName(baseName, preserveEmpireType: true);
            if (universal) papal.universal_name = empire.data.core_name ?? "";
        }
    }
}
