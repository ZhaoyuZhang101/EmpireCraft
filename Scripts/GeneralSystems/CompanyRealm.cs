using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.System;

namespace EmpireCraft.Scripts.GeneralSystems;

// 公司、商号所属的"政权"(用户 2026-11-28 "独立王国也需要有公司")：帝国，或不在帝国里的王国——独立王国、部落、附庸、殖民地、
// 近代没组成政府的军阀与自治军，各开各的商号、公司，各结各的行会、皇商，各开各的交易所。
// 帝国照旧用 ConstitutionalEconomyState(市面兴衰、国有化、财阀、外资都在那里)；王国只有一份轻账 KingdomExtraData.company_ledger
// (行业把持、本国企业形态、加价)，市面兴衰、国有化、财阀、外资这些帝国朝廷的事王国没有，按平常年景、混合所有制算。
// 只是个轻量包装，用时现取，不进存档；比较用 Key(帝国、王国编号各占一半，不会撞)。
public sealed class CompanyRealm
{
    public readonly Empire Empire;
    public readonly Kingdom Kingdom;

    private CompanyRealm(Empire empire, Kingdom kingdom)
    {
        Empire = empire;
        Kingdom = kingdom;
    }

    public static CompanyRealm Of(Empire empire) =>
        empire?.data == null || empire.isRekt() || empire.IsArchived() || empire.CoreKingdom == null ? null : new CompanyRealm(empire, null);

    // 帝国核心、成员国归所在的帝国；其余的王国各算各的(开化的才有)
    public static CompanyRealm Of(Kingdom kingdom)
    {
        if (kingdom?.data == null || kingdom.isRekt() || !kingdom.isCiv() || kingdom.wild) return null;
        if (kingdom.IsEmpire() || kingdom.IsInEmpire()) return Of(kingdom.GetEmpire());
        if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.Owns(kingdom)) return null;
        return new CompanyRealm(null, kingdom);
    }

    public static CompanyRealm Of(City city) => city?.data == null || city.isRekt() ? null : Of(city.kingdom);

    public bool IsEmpire => Empire != null;

    // 帝国编号×2、王国编号×2+1
    public long Key => Empire != null ? EmpireKey(Empire.id) : Kingdom.id * 2L + 1L;
    public static long EmpireKey(long empireId) => empireId * 2L;

    public Kingdom Core => Empire != null ? Empire.CoreKingdom : Kingdom;

    public bool IsAlive => Empire != null
        ? Empire.data != null && !Empire.isRekt() && !Empire.IsArchived() && Empire.CoreKingdom != null
        : Kingdom?.data != null && !Kingdom.isRekt() && !Kingdom.IsInEmpire() && !Kingdom.IsEmpire();

    public string Name => Empire != null ? Empire.GetEmpireFullName() : Kingdom.GetKingdomFullName();
    public string ShortName => Empire != null ? Empire.GetEmpireName() : Kingdom.GetKingdomName();

    public IEnumerable<City> Cities => Empire != null
        ? ClaimPolicySystem.Cities(Empire)
        : Kingdom.cities.Where(city => city?.data != null && !city.isRekt());

    public string Culture => Empire != null ? InstitutionSystem.GetPrimaryCulture(Empire) : CultureService.GetInstitutionCulture(Kingdom);
    public int Era => TechnologySystem.GetEraTier(Culture);
    public bool HasTech(string tech) => Empire != null ? TechnologySystem.HasTech(Culture, tech) : TechnologySystem.RealmHasTech(Kingdom, tech);

    // 君主国(“皇家”“帝国”这类名头只有君主国用)
    public bool Crowned => Empire != null ? !RepublicSystem.IsRepublic(Empire) : Kingdom.HasRulerPerson();

    // 王室的宗族(东家不挑王室)
    public long RoyalClan
    {
        get
        {
            // 君主按人认(纯数据君主没有实体，看族谱上的宗族，见 KingdomRulers)
            PersonView ruler = Empire != null ? RepublicSystem.IsRepublic(Empire) ? default : Empire.EmperorPerson : Kingdom.RulerPerson();
            return ruler.Exists ? EmpireCraft.Scripts.Regimes.FactionPeople.ClanOf(ruler)?.id ?? -1L : -1L;
        }
    }

    // 穿越政权自有一套经济
    public bool Transmigrant => Empire != null ? TransmigrantSystem.Governs(Empire) : TransmigrantSystem.IsTransmigrant(Kingdom);

    // 记一笔：帝国入史书(例行，屏幕日志限流)；王国只进日志，不上屏幕
    public void Record(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        if (Empire != null) EventRecorder.RecordRoutine(Empire, text);
        else TranslateHelper.LogEventOnly(text, Kingdom);
    }

    #region 账

    private ConstitutionalEconomyState Economy => Empire?.data?.constitutional_economy;

    private CompanyLedger Ledger
    {
        get
        {
            KingdomExtension.KingdomExtraData data = Kingdom.GetOrCreate();
            data.company_ledger ??= new CompanyLedger();
            data.company_ledger.cartel_sectors ??= new List<string>();
            return data.company_ledger;
        }
    }

    public bool HasLedger => Empire != null ? Economy != null : Kingdom?.data != null;

    public List<string> CartelSectors => Economy is { } state ? state.cartel_sectors ??= new List<string>() : Ledger.cartel_sectors;

    public string FormId
    {
        get => Economy is { } state ? state.company_form : Ledger.company_form;
        set
        {
            if (Economy is { } state) state.company_form = value;
            else Ledger.company_form = value;
        }
    }

    public float PriceGouging
    {
        get => Economy is { } state ? state.price_gouging : Ledger.price_gouging;
        set
        {
            if (Economy is { } state) state.price_gouging = value;
            else Ledger.price_gouging = value;
        }
    }

    // 下面这些是帝国朝廷的事，王国按平常年景、混合所有制、没有财阀算
    public int Nationalization => Economy?.nationalization ?? ModernPolicySystem.Mixed;
    public int CyclePhase => Economy?.cycle_phase ?? EconomicCycleSystem.None;
    public float CycleHeat => Economy?.cycle_heat ?? 0f;
    public string CycleResponse => Economy?.cycle_response ?? "";
    public int FinancePolicy => Economy?.finance_policy ?? 0;
    public double AntitrustAt => Economy?.antitrust_at ?? -1d;

    public IReadOnlyList<ConglomerateData> Conglomerates =>
        Economy?.conglomerates ?? (IReadOnlyList<ConglomerateData>)Array.Empty<ConglomerateData>();

    // 外国资本(只在帝国之间)
    public Dictionary<long, float> ForeignControl => Economy?.foreign_control;
    public Dictionary<long, double> Seizures => Economy?.seizures;

    #endregion

    public override bool Equals(object obj) => obj is CompanyRealm other && other.Key == Key;
    public override int GetHashCode() => Key.GetHashCode();

    public static bool operator ==(CompanyRealm a, CompanyRealm b) =>
        ReferenceEquals(a, b) || a is not null && b is not null && a.Key == b.Key;

    public static bool operator !=(CompanyRealm a, CompanyRealm b) => !(a == b);
}
