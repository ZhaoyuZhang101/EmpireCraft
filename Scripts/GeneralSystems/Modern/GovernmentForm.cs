using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using NeoModLoader.General;

namespace EmpireCraft.Scripts.GeneralSystems;

// 政制(用户 2026-12-20 选"一二期都做""叫政制")：「政体」是律令、封建这类行政体制，「政制」另是一根轴——
// 谁当元首、单一还是联邦、实际谁掌权、是不是过渡政府。不另存，按现行制度推出来(判定见 GovernmentFormLogic，门槛见 ModernRules.json government_form)。
// 只记一笔沿革(state.government_forms)：每年结算时变了就记。
// 国号跟结构走(用户选"国号跟政制结构走")：联邦制才用联邦、合众国一类后缀，邦联用邦联，单一制不用；军管不改国号。
public static class GovernmentForm
{
    private static GovernmentFormRules R => ModernRules.Config.government_form;
    private const int MaxRecords = 12;
    private const double CacheSeconds = 2d;
    private static readonly Dictionary<long, (double at, GovResult result)> Cache = new();

    private static ConstitutionalEconomyState State(Empire empire) => empire?.data?.constitutional_economy;

    public static void ResetWorldState() => Cache.Clear();

    public static void Invalidate(Empire empire)
    {
        if (empire?.data != null) Cache.Remove(empire.data.id);
    }

    public static GovResult Of(Empire empire)
    {
        if (empire?.data == null || empire.CoreKingdom == null) return default;
        double now = World.world?.getCurWorldTime() ?? 0d;
        if (Cache.TryGetValue(empire.data.id, out var hit) && now >= hit.at && now - hit.at < CacheSeconds) return hit.result;
        GovResult result;
        try
        {
            result = GovernmentFormLogic.Decide(Facts(empire));
        }
        catch (Exception exception)
        {
            NeoModLoader.services.LogService.LogWarning($"[EmpireCraft][政制] 推导失败: {exception.Message}");
            result = new GovResult { Key = "absolute_monarchy" };
        }
        Cache[empire.data.id] = (now, result);
        return result;
    }

    public static GovFacts Facts(Empire empire)
    {
        ConstitutionalEconomyState state = State(empire);
        Kingdom core = empire.CoreKingdom;
        RegimeType? regime = core.GetRegime()?.type;
        ConstitutionData constitution = ConstitutionSystem.Get(empire);
        ConstitutionClauses clauses = constitution?.clauses;
        bool republic = state?.is_republic == true || regime is RegimeType.Modern or RegimeType.Republic;
        bool transmigrant = TransmigrantSystem.Governs(empire);
        bool principate = empire.IsPrincipate();
        var facts = new GovFacts
        {
            Republic = republic && !transmigrant,
            // 元首制名为共和(古典共和政体)，按君主一路判定
            Monarchy = !republic && (RegimeManager.IsMonarchy(regime) || principate),
            Tribal = regime is RegimeType.Origin or RegimeType.HuaxiaOrigin or RegimeType.YouMu,
            Principate = principate,
            Colonial = regime == RegimeType.Colonial,
            Company = regime == RegimeType.Company,
            Transmigrant = transmigrant,
            ClassicalRepublic = regime == RegimeType.ClassicalRepublic,
            Senate = InstitutionSystem.IsEnacted(empire, "western_senate"),
            Feudal = regime is RegimeType.Feudalism or RegimeType.ZhouFeudalism or RegimeType.NomadFeudalism or RegimeType.OriginFeudalism,
            Shogunate = regime == RegimeType.Bakufu,
            Elective = HolyRomanSystem.IsElective(empire) || ShanrangSystem.Elective(empire),
            Constitutional = !republic && (state?.constitutional_monarchy == true ||
                                           clauses?.form_of_state == ConstitutionFormOfState.ConstitutionalMonarchy),
            Responsible = ParliamentSystem.HasResponsibleGovernment(empire),
            Provisional = WarlordEraSystem.IsProvisionalGovernment(empire),
            Transitioning = state?.republic_transition_stage > 0,
            Origin = state?.republic_origin ?? 0,
            JuntaMembers = JuntaSystem.Active(empire) ? state.junta_member_ids.Count : 0,
            OneParty = RepublicSystem.IsOneParty(empire),
            HasConstitution = constitution != null,
            Cities = empire.countCities(),
            DirectDemocracyCities = R.direct_democracy_cities,
            DictatorLine = R.dictator_autocracy
        };
        if (facts.Republic)
        {
            facts.Autocracy = PartyBanSystem.GetAutocracy(empire);
            PersonView leader = PartySystem.GetGovernmentParty(empire)?.GetLeaderPerson() ?? default;
            facts.PersonalRule = leader.Exists && empire.HasEmperorPerson() && leader.Id == empire.EmperorPerson.Id;
            facts.Democratic = ParliamentSystem.HasParliament(empire);
            facts.PropertySuffrage = facts.Democratic && !PartySystem.HasUniversalSuffrage(empire);
            // 党禁着却没有一党执政(政党被一体取缔)：元首一人说了算
            facts.NoParties = state != null && state.party_ban_since >= 0d && !facts.OneParty;
            facts.Executive = PartyBanSystem.UsesDemocraticCentralism(empire) ? GovHead.Congress
                : clauses == null ? GovHead.Presidential
                : clauses.power_center switch
                {
                    ConstitutionPowerCenter.Parliamentary => GovHead.Parliamentary,
                    ConstitutionPowerCenter.SemiPresidential => GovHead.SemiPresidential,
                    ConstitutionPowerCenter.Congress => GovHead.Congress,
                    ConstitutionPowerCenter.Assembly => GovHead.Assembly,
                    _ => GovHead.Presidential
                };
        }
        facts.Structure = clauses == null ? GovStructure.None : clauses.territory switch
        {
            ConstitutionTerritory.Federal => GovStructure.Federal,
            ConstitutionTerritory.Confederal => GovStructure.Confederal,
            _ => GovStructure.Unitary
        };
        // 古代：部落联盟、封建联盟一类制度算邦联(没有宪法也显示结构)
        if (constitution == null && AncientConfederacy(empire))
        {
            facts.HasConstitution = true;
            facts.Structure = GovStructure.Confederal;
        }
        return facts;
    }

    private static readonly string[] ConfederacyNodes =
        { "huaxia_tribal_alliance", "origins_tribal_alliance", "origins_feudal_alliance", "youmu_tribal_confederation" };

    private static bool AncientConfederacy(Empire empire)
    {
        foreach (string node in ConfederacyNodes)
            if (InstitutionSystem.IsEnacted(empire, node)) return true;
        return false;
    }

    #region 显示

    public static string Name(Empire empire) => Name(Of(empire));

    public static string Name(GovResult result)
    {
        if (string.IsNullOrEmpty(result.Key)) return "";
        string name = LM.Get("gov_form_" + result.Key);
        return GovernmentFormLogic.FederalPrefix(result) ? string.Format(LM.Get("gov_federal_wrap"), name) : name;
    }

    public static string Description(GovResult result) =>
        string.IsNullOrEmpty(result.Key) ? "" : LM.Get("gov_form_" + result.Key + "_desc");

    public static string HeadName(GovHead head) => head == GovHead.None ? "" : LM.Get("gov_head_" + head);
    public static string StructureName(GovStructure structure) => structure == GovStructure.None ? "" : LM.Get("gov_structure_" + structure);
    public static string PowerName(GovPower power) => power == GovPower.None ? "" : LM.Get("gov_power_" + power);

    // 悬停：主名、元首/结构/掌权三行、一句说明；共治、军管另起一行
    public static string Tooltip(Empire empire)
    {
        GovResult result = Of(empire);
        if (string.IsNullOrEmpty(result.Key)) return "";
        string colon = LM.Get("punct_colon");
        var lines = new List<string> { Name(result) };
        void Row(string label, string value)
        {
            if (!string.IsNullOrEmpty(value)) lines.Add(LM.Get(label) + colon + value);
        }
        Row("gov_tip_head", HeadName(result.Head));
        Row("gov_tip_structure", StructureName(result.Structure));
        Row("gov_tip_power", PowerName(result.Power));
        if (Cohabitation(empire)) lines.Add(LM.Get("gov_cohabitation"));
        string description = Description(result);
        if (!string.IsNullOrEmpty(description)) lines.Add(description);
        return string.Join("\n", lines);
    }

    #endregion

    #region 半总统制的共治

    public static bool IsSemiPresidential(Empire empire) =>
        RepublicSystem.IsRepublic(empire) && !RepublicSystem.IsOneParty(empire) && !PartyBanSystem.UsesDemocraticCentralism(empire) &&
        ConstitutionSystem.GetClauses(empire)?.power_center == ConstitutionPowerCenter.SemiPresidential;

    public static bool IsAssembly(Empire empire) =>
        RepublicSystem.IsRepublic(empire) && ConstitutionSystem.GetClauses(empire)?.power_center == ConstitutionPowerCenter.Assembly;

    // 共治：半总统制下总统与总理分属两党(倒阁后换了总理，总统任期未满不跟着换)
    public static bool Cohabitation(Empire empire)
    {
        if (!IsSemiPresidential(empire) || !empire.HasEmperorPerson()) return false;
        PersonView primeMinister = ParliamentSystem.GetPrimeMinisterPerson(empire);
        if (!primeMinister.Exists || primeMinister.Id == empire.EmperorPerson.Id) return false;
        string head = FactionPeople.FactionOf(empire.EmperorPerson)?.GetID() ?? "";
        string premier = FactionPeople.FactionOf(primeMinister)?.GetID() ?? "";
        return head != "" && premier != "" && head != premier;
    }

    // 公民议政只许小国、普选的国家选
    public static bool CanAssembly(Empire empire) =>
        empire != null && empire.countCities() <= R.direct_democracy_cities && PartySystem.HasUniversalSuffragePolicy(empire);

    #endregion

    #region 国号跟结构

    public static GovStructure SuffixClass(string suffix)
    {
        if (string.IsNullOrEmpty(suffix)) return GovStructure.Unitary;
        if (R.confederal_words?.Any(word => !string.IsNullOrEmpty(word) && suffix.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0) == true)
            return GovStructure.Confederal;
        if (R.federal_words?.Any(word => !string.IsNullOrEmpty(word) && suffix.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0) == true)
            return GovStructure.Federal;
        return GovStructure.Unitary;
    }

    // 国号后缀该照哪种结构取：有宪法照宪法；还没有(刚改制)按立国理念的主张
    public static GovStructure SuffixStructure(Empire empire, PartyIdeology ideology)
    {
        ConstitutionClauses clauses = ConstitutionSystem.GetClauses(empire);
        ConstitutionTerritory territory = clauses?.territory ?? ConstitutionSystem.IdeologyTerritory(ideology);
        return territory switch
        {
            ConstitutionTerritory.Federal => GovStructure.Federal,
            ConstitutionTerritory.Confederal => GovStructure.Confederal,
            _ => GovStructure.Unitary
        };
    }

    // 从词库里挑合结构的；联邦没有现成的拿单一的冠「联邦」，邦联没有现成的用「邦联」
    public static string FitSuffix(List<string> pool, GovStructure structure, Func<int, int> pick)
    {
        List<string> fit = pool.Where(suffix => SuffixClass(suffix) == structure).ToList();
        if (fit.Count > 0) return fit[pick(fit.Count)];
        if (structure == GovStructure.Confederal) return LM.Get("gov_confederal_suffix");
        List<string> unitary = pool.Where(suffix => SuffixClass(suffix) == GovStructure.Unitary).ToList();
        if (unitary.Count == 0) return null;
        string basis = unitary[pick(unitary.Count)];
        return structure == GovStructure.Federal ? string.Format(LM.Get("gov_federal_suffix_wrap"), basis) : basis;
    }

    // 修宪改了结构、旧档的后缀和结构对不上：换一个(自定国号、过渡期、军管不动)
    private static void FitCountrySuffix(Empire empire, ConstitutionalEconomyState state)
    {
        Kingdom core = empire.CoreKingdom;
        if (!state.is_republic || state.republic_transition_stage > 0 || JuntaSystem.Active(empire) ||
            core.HasCustomCountryNaming()) return;
        ConstitutionData constitution = ConstitutionSystem.Get(empire);
        if (constitution == null || constitution.provisional) return;
        KingdomExtension.KingdomExtraData extra = core.GetOrCreate();
        string suffix = extra.ideology_country_suffix;
        if (string.IsNullOrWhiteSpace(suffix)) return;
        GovStructure want = SuffixStructure(empire, state.republic_ideology);
        if (SuffixClass(suffix) == want) return;
        string before = empire.GetEmpireFullName();
        string next = PartySystem.PickCountrySuffix(empire, state.republic_ideology);
        if (string.IsNullOrWhiteSpace(next) || next == suffix) return;
        extra.ideology_country_suffix = next;
        EventRecorder.Record(empire, string.Format(LM.Get("gov_suffix_changed_history"), before, empire.GetEmpireFullName(),
            StructureName(want)));
    }

    #endregion

    // 每年(ConstitutionalEconomySystem 年结)：记沿革、对国号
    public static void Yearly(Empire empire)
    {
        ConstitutionalEconomyState state = State(empire);
        if (state == null || empire.CoreKingdom == null || World.world == null) return;
        Invalidate(empire);
        FitCountrySuffix(empire, state);
        GovResult result = Of(empire);
        if (string.IsNullOrEmpty(result.Key)) return;
        string key = GovernmentFormLogic.FederalPrefix(result) ? "federal_" + result.Key : result.Key;
        state.government_forms ??= new List<GovernmentFormRecord>();
        if (state.government_forms.Count > 0 && state.government_forms[state.government_forms.Count - 1].form == key) return;
        state.government_forms.Add(new GovernmentFormRecord { since = World.world.getCurWorldTime(), form = key });
        while (state.government_forms.Count > MaxRecords) state.government_forms.RemoveAt(0);
    }

    // 沿革一笔的显示名(federal_ 前缀冠联邦)
    public static string RecordName(GovernmentFormRecord record)
    {
        if (string.IsNullOrEmpty(record?.form)) return "";
        bool federal = record.form.StartsWith("federal_");
        string name = LM.Get("gov_form_" + (federal ? record.form.Substring(8) : record.form));
        return federal ? string.Format(LM.Get("gov_federal_wrap"), name) : name;
    }
}
