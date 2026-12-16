using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;

namespace EmpireCraft.Scripts.GeneralSystems;

// 外来制度的采纳(用户 2026-12-17 选"朝廷议定才采纳"；群友"像滚木一样""接壤几年就能吸制度""没办法禁止和退回")：
//   · 往来久了只是「学得到」(ForeignReady)，不再自动得到；要由一国(帝国、独立王国)当成一次变法来推：占着改革线、花年头、
//     看阶层与派系的支持反对，另有一份异制的抵触(foreign_opposition)；推完归全文化共有，记在 absorbed_node_ids 里；
//   · 各国自己只在对方确实领先时才议(制度总分高出 adopt_lead)，同文化隔 adopt_interval_years 年才采纳下一项，
//     本线还有可推的多半先推本线的(adopt_chance)；议而不成、推到一半崩了、退掉了的，搁置 shelve_years 年；
//   · 学来的不再转手教人(spread_absorbed)；别的线定政体的制度不学(学了也不改政体，白占一项)；
//   · 「固定法理文化」开着、或本国主封号锁了文化的，自己不采纳；亲自推仍可以；
//   · 拒学(Shun)的不再接触；退回(Return)连同拒学一起办，免得过几年又学回来。
// 数值在 InstitutionTrees/Settings.json 的 absorption。
public static partial class InstitutionSystem
{
    private static InstitutionAbsorptionRuleConfig Absorption => InstitutionDefinitionRegistry.Global.absorption;

    private static float NeededExposure(InstitutionNodeConfig node) =>
        node.absorb.minimum_exposure >= 0f ? node.absorb.minimum_exposure : Absorption.minimum_exposure;

    private static int NeededContactYears(InstitutionNodeConfig node) =>
        node.absorb.minimum_contact_years >= 0 ? node.absorb.minimum_contact_years : Absorption.minimum_contact_years;

    // 不在本文化制度线上的节点
    public static bool IsForeignNode(string culture, InstitutionNodeConfig node) => node != null && !IsSameLine(node.line, GetCultureLine(culture));

    // 接触够了没有
    private static bool ExposureReady(CultureInstitutionState state, InstitutionNodeConfig node) => InstitutionRules.IsExposureSatisfied(
        state.exposure.TryGetValue(node.id, out float exposure) ? exposure : 0f, state.contact_years.TryGetValue(node.id, out int years) ? years : 0,
        NeededExposure(node), NeededContactYears(node));

    // 外来的这一项眼下学不学得到(文化这一头；科技、君威、支持反对由 CanStartReform 接着查)
    private static bool CanLearn(string culture, CultureInstitutionState state, InstitutionNodeConfig node, out string reason)
    {
        reason = "";
        InstitutionAbsorptionRuleConfig rule = Absorption;
        if (rule?.enabled != true || node == null) reason = "institution_reform_wrong_line";
        else if (state.shunned_node_ids.Contains(node.id)) reason = "institution_status_foreign_shunned";
        else if (!IsForeignCandidate(node, GetCultureLine(culture), state, culture)) reason = "institution_reform_wrong_line";
        else if (!InstitutionRules.IsTierAbsorbable(node.advancement, GetCultureLevel(culture), rule.max_tier_gap)) reason = "institution_status_foreign_locked";
        else if (!ExposureReady(state, node)) reason = "institution_status_foreign_contacting";
        return reason.Length == 0;
    }

    // 正在推的这一项还算不算数：本线的，或当初就是当外来制度采纳、退回的(文化改了线、对它拒了学的作罢)
    private static bool ReformStillFits(string culture, InstitutionNodeConfig node, InstitutionReformState reform)
    {
        if (!IsForeignNode(culture, node)) return true;
        if (!reform.foreign) return false;
        return reform.revert || GetOrCreateCultureState(culture)?.shunned_node_ids.Contains(node.id) != true;
    }

    // 搁置到几时(没搁置返回 -1)
    public static double ShelvedUntil(string culture, string nodeId)
    {
        CultureInstitutionState state = GetOrCreateCultureState(culture);
        return state != null && state.shelved_until.TryGetValue(nodeId, out double until) && World.world != null && until > World.world.getCurWorldTime() ? until : -1d;
    }

    private static void Shelve(string culture, InstitutionNodeConfig node)
    {
        CultureInstitutionState state = GetOrCreateCultureState(culture);
        if (state == null || !IsForeignNode(culture, node) || World.world == null) return;
        state.shelved_until[node.id] = World.world.getCurWorldTime() + Absorption.shelve_years * SecondsPerYear;
    }

    private static void ForgetContact(CultureInstitutionState state, string nodeId)
    {
        state.exposure.Remove(nodeId);
        state.contact_years.Remove(nodeId);
        state.last_exposure_timestamp.Remove(nodeId);
        state.exposure_sources.Remove(nodeId);
    }

    // 不再够格的(已有同源制度、时代过了、拒了学)销掉接触度
    private static void PruneContacts(string culture, CultureInstitutionState state)
    {
        string line = GetCultureLine(culture);
        foreach (string nodeId in state.exposure.Keys.ToList())
            if (!IsForeignCandidate(InstitutionDefinitionRegistry.Get(nodeId), line, state, culture)) ForgetContact(state, nodeId);
    }

    // 采纳成了：记作外来的
    private static void NoteAdopted(CultureInstitutionState state, InstitutionNodeConfig node)
    {
        if (!state.absorbed_node_ids.Contains(node.id)) state.absorbed_node_ids.Add(node.id);
        state.shelved_until.Remove(node.id);
        ForgetContact(state, node.id);
    }

    // 文化锁住了，各国自己不采纳外来制度
    public static bool AdoptionLocked(Kingdom core) =>
        CultureService.IsFixedDeJureCultureEnabled() || core?.GetMainTitle()?.data?.culture_locked == true;

    // 各国自己议外来制度：挑接触最深、条件都齐的一项交朝议；支持不过反对的搁置。开推了返回 true
    private static bool TryStartAdoption(InstitutionRealm realm, Dictionary<SocialClass, float> shares, HashSet<string> takenElsewhere, bool ownWork)
    {
        InstitutionAbsorptionRuleConfig rule = Absorption;
        string culture = realm.Culture;
        CultureInstitutionState state = GetOrCreateCultureState(culture);
        if (rule?.enabled != true || state == null || state.exposure.Count == 0 || AdoptionLocked(realm.Core)) return false;
        if (state.last_adoption_timestamp >= 0d && Date.getYearsSince(state.last_adoption_timestamp) < rule.adopt_interval_years) return false;
        if (ownWork && !Randy.randomChance(rule.adopt_chance)) return false;
        int own = GetCultureAdvancement(culture);
        foreach (string nodeId in state.exposure.OrderByDescending(pair => pair.Value).ThenBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => pair.Key).ToList())
        {
            InstitutionNodeConfig node = InstitutionDefinitionRegistry.Get(nodeId);
            if (node == null || takenElsewhere?.Contains(nodeId) == true || ShelvedUntil(culture, nodeId) >= 0d || !ExposureReady(state, node)) continue;
            // 对方不比本国强，没什么好学的
            if (!state.exposure_sources.TryGetValue(nodeId, out string source) || GetCultureAdvancement(source) < own + rule.adopt_lead) continue;
            InstitutionPoliticalBalance balance = CalculatePoliticalBalance(realm, node, shares);
            bool ok = CanStartReform(realm, node, out string reason, false, balance);
            if (!ok && reason != "institution_reform_opposition_dominant") continue;
            if (ok && balance.Support >= balance.Opposition + 5f) return StartReform(realm, nodeId);
            Shelve(culture, node);
            realm.Record(string.Format(LM.Get("institution_adopt_shelved_history"), realm.Name, GetNodeName(node, culture), source.GetCultureTranslate()),
                actorId: realm.RulerPerson.Id, kingdomId: realm.Core?.id ?? -1L);
            return false;
        }
        return false;
    }

    // 眼下学得到、没搁置的外来制度(AI 执政选制度时一并列出)；锁了文化的不列
    public static List<InstitutionNodeConfig> Learnable(InstitutionRealm realm)
    {
        CultureInstitutionState state = GetOrCreateCultureState(realm?.Culture);
        if (state == null || Absorption?.enabled != true || AdoptionLocked(realm.Core)) return new List<InstitutionNodeConfig>();
        return state.exposure.OrderByDescending(pair => pair.Value).Select(pair => InstitutionDefinitionRegistry.Get(pair.Key))
            .Where(node => node != null && ExposureReady(state, node) && ShelvedUntil(realm.Culture, node.id) < 0d).ToList();
    }

    // 神力：当场采纳一项外来制度(不补它在原线上的前置)
    public static bool ForceAdopt(string culture, string nodeId)
    {
        CultureInstitutionState state = GetOrCreateCultureState(culture);
        InstitutionNodeConfig node = InstitutionDefinitionRegistry.Get(nodeId);
        if (state == null || !IsForeignNode(culture, node) || state.enacted_node_ids.Contains(nodeId) || HasEquivalentEnacted(state, node)) return false;
        state.shunned_node_ids.Remove(nodeId);
        state.enacted_node_ids.Add(nodeId);
        state.enacted_timestamps ??= new Dictionary<string, double>();
        state.enacted_timestamps[nodeId] = World.world?.getCurWorldTime() ?? 0d;
        NoteAdopted(state, node);
        AfterForceEnact(culture, new List<InstitutionNodeConfig> { node });
        return true;
    }

    // 神力：退回一项外来制度，并且不再学它
    public static bool Return(string culture, string nodeId)
    {
        if (ForceRevokeNode(culture, nodeId) <= 0) return false;
        Shun(culture, nodeId, false);
        return true;
    }
}
