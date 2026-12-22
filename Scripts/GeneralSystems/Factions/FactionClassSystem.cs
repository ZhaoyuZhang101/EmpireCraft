using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.Regimes.TemporaryFactions;
using NeoModLoader.General;

namespace EmpireCraft.Scripts.GeneralSystems;

// 派系的抽象社会基础。具体人物仍负责领导与官场活动；阶层支持则代表农民、商人、官僚等
// 社会集团整体把多少政治期待投向该派系。一个阶层在各活跃派系间的支持份额总和约为 100%。
public static class FactionClassSystem
{
    private const float AnnualAlignmentRate = 0.25f;
    private const float AnnualFavorDecay = 0.05f;

    public static void EnsureProfile(FixedFaction faction)
    {
        if (faction == null) return;
        faction.ClassAffinities ??= new Dictionary<SocialClass, float>();
        faction.ClassFavor ??= new Dictionary<SocialClass, float>();
        faction.ClassSupport ??= new Dictionary<SocialClass, float>();
        faction.ClassFavorSources ??= new Dictionary<SocialClass, string>();
        foreach (SocialClass socialClass in Enum.GetValues(typeof(SocialClass)).Cast<SocialClass>())
        {
            // 旧档里后来才有的阶级(资本家、旗人……)记成 0：照本派的定位补；政党、朋党的由理念定(见 IdeologyAxes)
            if (!faction.ClassAffinities.TryGetValue(socialClass, out float known) || known == 0f && !faction.IsParty && !faction.IsClique)
                faction.ClassAffinities[socialClass] = GetDefaultAffinity(faction.Type, socialClass);
            if (!faction.ClassFavor.ContainsKey(socialClass)) faction.ClassFavor[socialClass] = 50f;
            if (!faction.ClassSupport.ContainsKey(socialClass)) faction.ClassSupport[socialClass] = 0f;
            if (!faction.ClassFavorSources.ContainsKey(socialClass)) faction.ClassFavorSources[socialClass] = "";
            faction.ClassAffinities[socialClass] = Clamp(faction.ClassAffinities[socialClass], -100f, 100f);
            faction.ClassFavor[socialClass] = Clamp(faction.ClassFavor[socialClass], 0f, 100f);
            faction.ClassSupport[socialClass] = Clamp(faction.ClassSupport[socialClass], 0f, 100f);
            faction.ClassFavorSources[socialClass] ??= "";
        }
    }

    public static void UpdateEmpire(Empire empire, IEnumerable<FixedFaction> configuredFactions) =>
        UpdateRealm(InstitutionRealm.Of(empire), configuredFactions);

    // 政权(帝国或独立王国)的阶层支持年度演变；阶层人口按政权范围统计(帝国全体成员 / 王国本国)。
    // populationShares 可传入已算好的阶层构成，免得同一年里重复扫人口
    public static void UpdateRealm(InstitutionRealm realm, IEnumerable<FixedFaction> configuredFactions,
        Dictionary<SocialClass, float> populationShares = null)
    {
        List<FixedFaction> factions = configuredFactions?.Where(faction => faction != null).ToList() ?? new();
        if (realm == null || factions.Count == 0) return;
        EnsureRealmProfiles(realm, factions, populationShares);
        List<FixedFaction> active = factions.Where(faction => !faction.Ban).ToList();
        if (active.Count == 0) return;

        foreach (SocialClass socialClass in Enum.GetValues(typeof(SocialClass)).Cast<SocialClass>())
        {
            var scores = new Dictionary<FixedFaction, float>();
            foreach (FixedFaction faction in active)
            {
                float favor = faction.ClassFavor[socialClass];
                favor += (50f - favor) * AnnualFavorDecay;
                faction.ClassFavor[socialClass] = Clamp(favor, 0f, 100f);
                // 先天定位决定长期基本盘，近期好感决定同一阶层在相近派系间向谁移动(见 Appeal)。
                scores[faction] = Appeal(faction, socialClass);
            }
            float scoreTotal = scores.Values.Sum();
            float currentTotal = active.Sum(faction => faction.ClassSupport[socialClass]);
            foreach (FixedFaction faction in factions.Where(faction => faction.Ban))
                faction.ClassSupport[socialClass] = 0f;
            foreach (FixedFaction faction in active)
            {
                float target = scoreTotal > 0f ? scores[faction] / scoreTotal * 100f : 100f / active.Count;
                faction.ClassSupport[socialClass] = currentTotal <= 0.1f
                    ? target
                    : faction.ClassSupport[socialClass] +
                      (target - faction.ClassSupport[socialClass]) * AnnualAlignmentRate;
            }
            float normalizedTotal = active.Sum(faction => faction.ClassSupport[socialClass]);
            if (normalizedTotal > 0f)
                foreach (FixedFaction faction in active)
                    faction.ClassSupport[socialClass] = faction.ClassSupport[socialClass] / normalizedTotal * 100f;
        }

        RecalculateClassPower(realm, factions, populationShares);
    }

    // 号召力按指数拉开：以前是直线，亲疏差一百也只差一倍，各派的阶层基础几乎一样(实档 13.0~16.1)
    private static float Appeal(FixedFaction faction, SocialClass socialClass) =>
        (float)ClassRules.Config.Appeal(faction.ClassAffinities[socialClass], faction.ClassFavor[socialClass]);

    public static void EnsureEmpireProfiles(Empire empire, IEnumerable<FixedFaction> configuredFactions) =>
        EnsureRealmProfiles(InstitutionRealm.Of(empire), configuredFactions);

    public static void EnsureRealmProfiles(InstitutionRealm realm, IEnumerable<FixedFaction> configuredFactions,
        Dictionary<SocialClass, float> populationShares = null)
    {
        List<FixedFaction> factions = configuredFactions?.Where(faction => faction != null).ToList() ?? new();
        if (realm == null || factions.Count == 0) return;
        foreach (FixedFaction faction in factions) EnsureProfile(faction);
        List<FixedFaction> active = factions.Where(faction => !faction.Ban).ToList();
        if (active.Count == 0) return;
        foreach (SocialClass socialClass in Enum.GetValues(typeof(SocialClass)).Cast<SocialClass>())
        {
            if (active.Sum(faction => faction.ClassSupport[socialClass]) > 0.1f) continue;
            Dictionary<FixedFaction, float> scores = active.ToDictionary(faction => faction,
                faction => Appeal(faction, socialClass));
            float total = scores.Values.Sum();
            foreach (FixedFaction faction in active)
                faction.ClassSupport[socialClass] = scores[faction] / total * 100f;
        }
        RecalculateClassPower(realm, factions, populationShares);
    }

    // 派系的阶层势力：各阶级的势力(不是人头，见 ClassPowerSystem)乘这一派在其中的支持
    private static void RecalculateClassPower(InstitutionRealm realm, IEnumerable<FixedFaction> factions,
        Dictionary<SocialClass, float> populationShares)
    {
        Dictionary<SocialClass, float> power = ClassPowerSystem.Shares(realm, populationShares);
        foreach (FixedFaction faction in factions)
        {
            faction.ClassPower = faction.Ban ? 0f : power.Sum(pair =>
                pair.Value * faction.ClassSupport[pair.Key]);
        }
    }

    public static float GetClassPowerContribution(Empire empire, FixedFaction faction, SocialClass socialClass)
    {
        if (empire == null || faction == null) return 0f;
        EnsureProfile(faction);
        return ClassRules.Get(ClassPowerSystem.Shares(InstitutionRealm.Of(empire)), socialClass) * faction.ClassSupport[socialClass];
    }

    public static void ModifyFavor(FixedFaction faction, SocialClass socialClass, float amount, string source)
    {
        if (faction == null || Math.Abs(amount) < 0.01f) return;
        EnsureProfile(faction);
        faction.ClassFavor[socialClass] = Clamp(faction.ClassFavor[socialClass] + amount, 0f, 100f);
        faction.ClassFavorSources[socialClass] = source ?? "";
    }

    public static void ApplyInstitutionOutcome(Empire empire, InstitutionNodeConfig node, FixedFaction sponsor) =>
        ApplyInstitutionOutcome(InstitutionRealm.Of(empire), node, sponsor);

    // 改革推成后各派系在阶层里的好感变化：帝国看核心王国的派系，王国看本国的
    public static void ApplyInstitutionOutcome(InstitutionRealm realm, InstitutionNodeConfig node, FixedFaction sponsor)
    {
        if (realm == null || node?.politics == null) return;
        string source = $"institution:{node.id}";
        foreach (FixedFaction faction in realm.Core?.GetRegime()?.GetPlayerFactions() ??
                 Enumerable.Empty<FixedFaction>())
        {
            float supportRole = node.politics.support_factions.TryGetValue(faction.Type, out float support)
                ? Math.Max(0.25f, support)
                : 0f;
            float opposeRole = node.politics.oppose_factions.TryGetValue(faction.Type, out float oppose)
                ? Math.Max(0.25f, oppose)
                : 0f;
            if (faction == sponsor) supportRole = Math.Max(1.25f, supportRole + 0.35f);
            if (supportRole <= 0f && opposeRole <= 0f) continue;

            foreach (KeyValuePair<SocialClass, float> pair in node.politics.support_classes)
                ModifyFavor(faction, pair.Key, pair.Value * (supportRole * 10f - opposeRole * 6f), source);
            foreach (KeyValuePair<SocialClass, float> pair in node.politics.oppose_classes)
                ModifyFavor(faction, pair.Key, pair.Value * (opposeRole * 9f - supportRole * 8f), source);
        }
    }

    public static void ApplyClaimOutcome(Empire empire, string factionId, TemporaryFactionType claim)
    {
        FixedFaction faction = empire?.CoreKingdom?.GetRegime()?.GetPlayerFactions()
            ?.FirstOrDefault(candidate => candidate?.GetID() == factionId);
        if (faction == null) return;
        string source = $"claim:{claim}";
        foreach (KeyValuePair<SocialClass, float> pair in GetClaimClassEffects(claim))
        {
            ModifyFavor(faction, pair.Key, pair.Value, source);
            // 办成了：得利的消气，吃亏的记恨。自己已经加减过怨气的诉求不重复
            if (!SettlesGrievance.Contains(claim)) ClaimPolicySystem.AddGrievance(empire, pair.Key, -pair.Value * ClassRules.Config.claim_grievance);
        }
    }

    private static readonly HashSet<TemporaryFactionType> SettlesGrievance = new()
    {
        TemporaryFactionType.劳动立法, TemporaryFactionType.承认工会, TemporaryFactionType.取缔工会, TemporaryFactionType.国有化, TemporaryFactionType.私有化,
        TemporaryFactionType.反托拉斯, TemporaryFactionType.削减福利, TemporaryFactionType.严查科场, TemporaryFactionType.修筑城防, TemporaryFactionType.兴修水利,
        TemporaryFactionType.和亲, TemporaryFactionType.增设官署, TemporaryFactionType.大赦天下, TemporaryFactionType.封禅, TemporaryFactionType.屯田实边,
        TemporaryFactionType.开放互市, TemporaryFactionType.招募新军, TemporaryFactionType.整军经武, TemporaryFactionType.特开恩科, TemporaryFactionType.盐铁专营,
        TemporaryFactionType.营建宫室, TemporaryFactionType.裁省用度, TemporaryFactionType.赈济灾荒, TemporaryFactionType.通商减税, TemporaryFactionType.重农抑商,
        TemporaryFactionType.重定律令
    };

    public static float GetClaimClassEffect(TemporaryFactionType claim, SocialClass socialClass)
    {
        Dictionary<SocialClass, float> effects = GetClaimClassEffects(claim);
        return effects.TryGetValue(socialClass, out float value) ? value : 0f;
    }

    public static string GetFavorSourceText(FixedFaction faction, SocialClass socialClass)
    {
        EnsureProfile(faction);
        string source = faction.ClassFavorSources[socialClass];
        if (string.IsNullOrWhiteSpace(source)) return LM.Get("faction_class_source_inherited");
        if (source.StartsWith("institution:", StringComparison.Ordinal))
        {
            InstitutionNodeConfig node = InstitutionDefinitionRegistry.Get(source.Substring("institution:".Length));
            return node == null
                ? LM.Get("faction_class_source_inherited")
                : string.Format(LM.Get("faction_class_source_institution"), InstitutionSystem.GetNodeName(faction.Empire, node));
        }
        if (source.StartsWith("claim:", StringComparison.Ordinal) &&
            Enum.TryParse(source.Substring("claim:".Length), out TemporaryFactionType claim))
            return string.Format(LM.Get("faction_class_source_claim"),
                EmpireCraft.Scripts.HelperFunc.TranslateHelper.GetTemporaryFactionClaimText(claim, faction.Empire));
        return LM.Get("faction_class_source_inherited");
    }

    public static string GetStratumKey(SocialClass socialClass) => socialClass switch
    {
        SocialClass.Peasant or SocialClass.Labour or SocialClass.Slave or SocialClass.Guoren or SocialClass.Yeren =>
            "faction_class_group_common",
        SocialClass.Merchant or SocialClass.Officer or SocialClass.Citizen or SocialClass.Intellectual => "faction_class_group_middle",
        SocialClass.Noble or SocialClass.Landlord or SocialClass.SlaveOwner or SocialClass.Capitalist => "faction_class_group_elite",
        SocialClass.Army => "faction_class_group_military",
        _ => "faction_class_group_common"
    };

    private static readonly Dictionary<TemporaryFactionType, Dictionary<SocialClass, float>> ClaimEffects = new();

    // 诉求对各阶级的利害；没写到的照近亲推(见 ClassRules.derived)
    private static Dictionary<SocialClass, float> GetClaimClassEffects(TemporaryFactionType claim)
    {
        if (!ClaimEffects.TryGetValue(claim, out Dictionary<SocialClass, float> effects))
            ClaimEffects[claim] = effects = ClassPowerSystem.Filled(WrittenClaimEffects(claim));
        return effects;
    }

    private static Dictionary<SocialClass, float> WrittenClaimEffects(TemporaryFactionType claim)
    {
        return claim switch
        {
            TemporaryFactionType.降低赋税 => Effects((SocialClass.Peasant, 14), (SocialClass.Merchant, 8),
                (SocialClass.Officer, -4)),
            TemporaryFactionType.提高赋税 => Effects((SocialClass.Officer, 10), (SocialClass.Army, 6),
                (SocialClass.Peasant, -14), (SocialClass.Merchant, -8)),
            // 现代议题(2026-11-24)
            TemporaryFactionType.劳动立法 => Effects((SocialClass.Labour, 16), (SocialClass.Peasant, 4), (SocialClass.Citizen, 4), (SocialClass.Merchant, -12), (SocialClass.Capitalist, -18)),
            TemporaryFactionType.承认工会 => Effects((SocialClass.Labour, 14), (SocialClass.Citizen, 3), (SocialClass.Merchant, -10), (SocialClass.Capitalist, -14)),
            TemporaryFactionType.取缔工会 => Effects((SocialClass.Merchant, 10), (SocialClass.Capitalist, 14), (SocialClass.Officer, 3), (SocialClass.Labour, -16)),
            TemporaryFactionType.削减福利 => Effects((SocialClass.Merchant, 10), (SocialClass.Landlord, 6), (SocialClass.Labour, -14), (SocialClass.Peasant, -10)),
            TemporaryFactionType.国有化 => Effects((SocialClass.Labour, 10), (SocialClass.Officer, 8), (SocialClass.Merchant, -18), (SocialClass.Capitalist, -24), (SocialClass.Landlord, -6)),
            TemporaryFactionType.私有化 => Effects((SocialClass.Merchant, 16), (SocialClass.Capitalist, 20), (SocialClass.Citizen, 3), (SocialClass.Labour, -10), (SocialClass.Officer, -6)),
            TemporaryFactionType.关税壁垒 => Effects((SocialClass.Labour, 6), (SocialClass.Peasant, 4), (SocialClass.Merchant, -4), (SocialClass.Citizen, -4)),
            TemporaryFactionType.自由贸易 => Effects((SocialClass.Merchant, 10), (SocialClass.Citizen, 6), (SocialClass.Labour, -5), (SocialClass.Peasant, -4)),
            TemporaryFactionType.救市纾困 => Effects((SocialClass.Labour, 14), (SocialClass.Citizen, 8), (SocialClass.Peasant, 4), (SocialClass.Merchant, 4)),
            TemporaryFactionType.反托拉斯 => Effects((SocialClass.Citizen, 10), (SocialClass.Labour, 8), (SocialClass.Merchant, 2), (SocialClass.Capitalist, -18)),
            TemporaryFactionType.普及教育 => Effects((SocialClass.Citizen, 12), (SocialClass.Labour, 6), (SocialClass.Peasant, 6), (SocialClass.Officer, 4), (SocialClass.Noble, -4)),
            TemporaryFactionType.提高福利 => Effects((SocialClass.Labour, 16), (SocialClass.Peasant, 12),
                (SocialClass.Merchant, -6), (SocialClass.Capitalist, -9), (SocialClass.Noble, -5)),
            TemporaryFactionType.拓展金融霸权 => Effects((SocialClass.Merchant, 16),
                (SocialClass.Officer, 5), (SocialClass.Peasant, -6)),
            TemporaryFactionType.缩减金融霸权 => Effects((SocialClass.Peasant, 9),
                (SocialClass.Labour, 9), (SocialClass.Merchant, -16)),
            TemporaryFactionType.开科取士 => Effects((SocialClass.Officer, 16), (SocialClass.Peasant, 8),
                (SocialClass.Noble, -12)),
            TemporaryFactionType.削藩 or TemporaryFactionType.夺取诸侯开战权 or
                TemporaryFactionType.颁布帝国治安令 => Effects((SocialClass.Officer, 12),
                    (SocialClass.Peasant, 5), (SocialClass.Noble, -15)),
            TemporaryFactionType.分封 or TemporaryFactionType.允许诸侯自由开战 or
                TemporaryFactionType.确认诸侯特权 => Effects((SocialClass.Noble, 16),
                    (SocialClass.Army, 6), (SocialClass.Officer, -10), (SocialClass.Peasant, -5)),
            TemporaryFactionType.对外扩张 or TemporaryFactionType.游牧扩张 or
                TemporaryFactionType.劫掠 or TemporaryFactionType.迫使朝贡 => Effects((SocialClass.Army, 16),
                    (SocialClass.Noble, 5), (SocialClass.Peasant, -8), (SocialClass.Merchant, -6)),
            TemporaryFactionType.提供岁币 or TemporaryFactionType.割让城池 => Effects(
                (SocialClass.Merchant, 8), (SocialClass.Peasant, 6), (SocialClass.Army, -14)),
            TemporaryFactionType.开放移民 => Effects((SocialClass.Merchant, 9), (SocialClass.Officer, 5),
                (SocialClass.Labour, -6)),
            TemporaryFactionType.清除移民 => Effects((SocialClass.Labour, 9),
                (SocialClass.Merchant, -7), (SocialClass.Officer, -4)),
            TemporaryFactionType.加强神权 or TemporaryFactionType.确立国教 or
                TemporaryFactionType.划地给教廷 or TemporaryFactionType.恢复圣地 => Effects(
                    (SocialClass.Noble, 8), (SocialClass.Peasant, 7), (SocialClass.Merchant, -7)),
            TemporaryFactionType.自由信仰 or TemporaryFactionType.渴望共和 => Effects(
                (SocialClass.Merchant, 12), (SocialClass.Officer, 8), (SocialClass.Noble, -8)),
            TemporaryFactionType.输出革命 or TemporaryFactionType.扶持革命党 => Effects(
                (SocialClass.Labour, 15), (SocialClass.Peasant, 12), (SocialClass.Noble, -15)),
            TemporaryFactionType.禁党 => Effects((SocialClass.Officer, 5), (SocialClass.Army, 5),
                (SocialClass.Labour, -10), (SocialClass.Merchant, -8)),
            TemporaryFactionType.供养宗室 or TemporaryFactionType.恢复世袭皇权 or
                TemporaryFactionType.转世袭 => Effects((SocialClass.Noble, 15),
                    (SocialClass.Officer, -6), (SocialClass.Peasant, -5)),
            TemporaryFactionType.国_打击贪腐 or TemporaryFactionType.整顿吏治 => Effects((SocialClass.Peasant, 8),
                (SocialClass.Merchant, 8), (SocialClass.Officer, 6), (SocialClass.Noble, -7)),
            TemporaryFactionType.争夺主教叙任权 => Effects((SocialClass.Officer, 10), (SocialClass.Noble, 5),
                (SocialClass.Peasant, -4)),
            TemporaryFactionType.制度融入 => Effects((SocialClass.Officer, 8), (SocialClass.Merchant, 6),
                (SocialClass.Army, -6), (SocialClass.Noble, -4)),
            TemporaryFactionType.土地改革 => Effects((SocialClass.Peasant, 18), (SocialClass.Labour, 6),
                (SocialClass.Landlord, -18), (SocialClass.Noble, -12)),
            TemporaryFactionType.宗教同化 => Effects((SocialClass.Noble, 6), (SocialClass.Officer, 4),
                (SocialClass.Peasant, -6), (SocialClass.Merchant, -6)),
            TemporaryFactionType.宗教融入 => Effects((SocialClass.Merchant, 8), (SocialClass.Peasant, 6),
                (SocialClass.Noble, -5)),
            TemporaryFactionType.强者继承法 => Effects((SocialClass.Army, 14), (SocialClass.Noble, -10),
                (SocialClass.Officer, -4)),
            TemporaryFactionType.扩张地盘 or TemporaryFactionType.收回地盘 => Effects((SocialClass.Army, 14),
                (SocialClass.Noble, 6), (SocialClass.Peasant, -8), (SocialClass.Merchant, -4)),
            TemporaryFactionType.撤销军府 => Effects((SocialClass.Officer, 10), (SocialClass.Merchant, 6),
                (SocialClass.Army, -14)),
            TemporaryFactionType.转军府 => Effects((SocialClass.Army, 16), (SocialClass.Noble, 4),
                (SocialClass.Officer, -10), (SocialClass.Merchant, -6)),
            TemporaryFactionType.文化同化 => Effects((SocialClass.Officer, 8), (SocialClass.Army, 4),
                (SocialClass.Peasant, -6), (SocialClass.Merchant, -4)),
            TemporaryFactionType.文化转化 => Effects((SocialClass.Merchant, 8), (SocialClass.Peasant, 6),
                (SocialClass.Officer, -4), (SocialClass.Noble, -6)),
            TemporaryFactionType.游牧化 => Effects((SocialClass.Army, 12), (SocialClass.Noble, 6),
                (SocialClass.Peasant, -10), (SocialClass.Officer, -8), (SocialClass.Merchant, -6)),
            TemporaryFactionType.神授君权 => Effects((SocialClass.Noble, 10), (SocialClass.Peasant, 4),
                (SocialClass.Officer, -6), (SocialClass.Merchant, -6)),
            TemporaryFactionType.设置行政区 => Effects((SocialClass.Officer, 14), (SocialClass.Peasant, 4),
                (SocialClass.Noble, -14)),
            TemporaryFactionType.谋求统一 => Effects((SocialClass.Army, 14), (SocialClass.Officer, 6),
                (SocialClass.Peasant, -8), (SocialClass.Merchant, -6)),
            TemporaryFactionType.转周制 => Effects((SocialClass.Noble, 16), (SocialClass.Landlord, 8),
                (SocialClass.Officer, -14), (SocialClass.Peasant, -4)),
            TemporaryFactionType.转天朝制度 or TemporaryFactionType.推行三省六部 => Effects((SocialClass.Officer, 14),
                (SocialClass.Peasant, 5), (SocialClass.Noble, -14), (SocialClass.Landlord, -6)),
            TemporaryFactionType.设立内阁 => Effects((SocialClass.Officer, 16), (SocialClass.Merchant, 4),
                (SocialClass.Noble, -10), (SocialClass.Army, -4)),
            TemporaryFactionType.颁布金玺诏书 => Effects((SocialClass.Noble, 14), (SocialClass.Officer, -8)),
            TemporaryFactionType.建立共和 => Effects((SocialClass.Merchant, 14), (SocialClass.Citizen, 12),
                (SocialClass.Officer, 6), (SocialClass.Noble, -16)),
            TemporaryFactionType.推行普选 => Effects((SocialClass.Labour, 12), (SocialClass.Peasant, 10),
                (SocialClass.Citizen, 8), (SocialClass.Noble, -10), (SocialClass.Landlord, -8)),
            TemporaryFactionType.开放党禁 => Effects((SocialClass.Merchant, 10), (SocialClass.Citizen, 10),
                (SocialClass.Labour, 6), (SocialClass.Noble, -8), (SocialClass.Army, -4)),
            TemporaryFactionType.复辟帝制 => Effects((SocialClass.Noble, 14), (SocialClass.Landlord, 8),
                (SocialClass.Merchant, -8), (SocialClass.Labour, -8)),
            TemporaryFactionType.索取皇位 or TemporaryFactionType.地方官叛乱 => Effects((SocialClass.Army, 6),
                (SocialClass.Peasant, -6), (SocialClass.Merchant, -6)),
            TemporaryFactionType.册立储君 => Effects((SocialClass.Noble, 6), (SocialClass.Officer, 6)),
            TemporaryFactionType.赈济灾荒 => Effects((SocialClass.Peasant, 16), (SocialClass.Labour, 8),
                (SocialClass.Landlord, -6), (SocialClass.Merchant, -4)),
            TemporaryFactionType.兴修水利 => Effects((SocialClass.Peasant, 12), (SocialClass.Landlord, 4)),
            TemporaryFactionType.盐铁专营 => Effects((SocialClass.Merchant, -12), (SocialClass.Officer, 6), (SocialClass.Peasant, -3)),
            TemporaryFactionType.屯田实边 => Effects((SocialClass.Army, 10), (SocialClass.Peasant, -3)),
            TemporaryFactionType.封禅 => Effects((SocialClass.Noble, 3), (SocialClass.Peasant, -4)),
            TemporaryFactionType.裁省用度 => Effects((SocialClass.Peasant, 6), (SocialClass.Noble, -6)),
            TemporaryFactionType.大赦天下 => Effects((SocialClass.Peasant, 4), (SocialClass.Slave, 4), (SocialClass.Officer, -2)),
            TemporaryFactionType.重定律令 => Effects((SocialClass.Officer, 6), (SocialClass.Noble, -4), (SocialClass.Landlord, -2)),
            TemporaryFactionType.重农抑商 => Effects((SocialClass.Peasant, 8), (SocialClass.Merchant, -14), (SocialClass.Landlord, 4)),
            TemporaryFactionType.诛宦官 => Effects((SocialClass.Officer, 6)),
            TemporaryFactionType.党锢 => Effects((SocialClass.Officer, -6)),
            // 新议题(用户 2026-11-11 "增加更多的议题，比如开战，或者其他的符合利益的"，问答全选)
            TemporaryFactionType.兴兵讨伐 => Effects((SocialClass.Army, 16), (SocialClass.Noble, 6), (SocialClass.Peasant, -8), (SocialClass.Merchant, -8)),
            TemporaryFactionType.罢兵议和 => Effects((SocialClass.Peasant, 10), (SocialClass.Merchant, 10), (SocialClass.Army, -12)),
            TemporaryFactionType.整军经武 => Effects((SocialClass.Army, 16), (SocialClass.Officer, 4), (SocialClass.Peasant, -8)),
            TemporaryFactionType.招募新军 => Effects((SocialClass.Army, 18), (SocialClass.Noble, 2), (SocialClass.Peasant, -10), (SocialClass.Merchant, -4)),
            TemporaryFactionType.特开恩科 => Effects((SocialClass.Officer, 8), (SocialClass.Peasant, 6), (SocialClass.Noble, -6)),
            TemporaryFactionType.严查科场 => Effects((SocialClass.Peasant, 8), (SocialClass.Officer, -6), (SocialClass.Noble, -4)),
            TemporaryFactionType.修筑城防 => Effects((SocialClass.Army, 8), (SocialClass.Landlord, 4), (SocialClass.Peasant, -6)),
            TemporaryFactionType.开放互市 => Effects((SocialClass.Merchant, 14), (SocialClass.Citizen, 4), (SocialClass.Army, -4)),
            TemporaryFactionType.通商减税 => Effects((SocialClass.Merchant, 14), (SocialClass.Citizen, 6), (SocialClass.Landlord, -6), (SocialClass.Officer, -4)),
            TemporaryFactionType.营建宫室 => Effects((SocialClass.Noble, 10), (SocialClass.Officer, 2), (SocialClass.Peasant, -10), (SocialClass.Labour, -4)),
            TemporaryFactionType.和亲 => Effects((SocialClass.Officer, 6), (SocialClass.Merchant, 6), (SocialClass.Army, -10)),
            TemporaryFactionType.增设官署 => Effects((SocialClass.Officer, 14), (SocialClass.Landlord, 2), (SocialClass.Peasant, -8), (SocialClass.Merchant, -4)),
            // 末年诸事的对策(见 LateDynasty)
            TemporaryFactionType.限宗禄 => Effects((SocialClass.Noble, -12), (SocialClass.Peasant, 6), (SocialClass.Officer, 4)),
            TemporaryFactionType.整顿钱法 => Effects((SocialClass.Merchant, 12), (SocialClass.Peasant, 6), (SocialClass.Officer, -2)),
            TemporaryFactionType.治河 => Effects((SocialClass.Peasant, 10), (SocialClass.Landlord, 6)),
            TemporaryFactionType.裁驿裁兵 => Effects((SocialClass.Officer, 6), (SocialClass.Army, -12), (SocialClass.Peasant, -4)),
            TemporaryFactionType.招抚流寇 => Effects((SocialClass.Peasant, 6), (SocialClass.Officer, 4), (SocialClass.Army, -6), (SocialClass.Landlord, -6)),
            TemporaryFactionType.派矿监税使 => Effects((SocialClass.Noble, 4), (SocialClass.Merchant, -14), (SocialClass.Labour, -6), (SocialClass.Officer, -6)),
            TemporaryFactionType.撤矿监税使 => Effects((SocialClass.Merchant, 12), (SocialClass.Labour, 4), (SocialClass.Officer, 4)),
            TemporaryFactionType.海禁 => Effects((SocialClass.Landlord, 4), (SocialClass.Army, 2), (SocialClass.Merchant, -14), (SocialClass.Labour, -4)),
            TemporaryFactionType.招抚海寇 => Effects((SocialClass.Merchant, 6), (SocialClass.Peasant, 4), (SocialClass.Army, -6)),
            _ => new Dictionary<SocialClass, float>()
        };
    }

    private static Dictionary<SocialClass, float> Effects(params (SocialClass socialClass, float amount)[] values) =>
        values.ToDictionary(value => value.socialClass, value => value.amount);

    private static float GetDefaultAffinity(FactionType faction, SocialClass socialClass)
    {
        Dictionary<SocialClass, float> profile = faction switch
        {
            FactionType.尊王 => Affinities((SocialClass.Officer, 85), (SocialClass.Peasant, 25), (SocialClass.Guoren, 45),
                (SocialClass.Yeren, 15), (SocialClass.Noble, -25)),
            FactionType.诸侯 => Affinities((SocialClass.Noble, 95), (SocialClass.Army, 45),
                (SocialClass.Landlord, 70), (SocialClass.SlaveOwner, 70), (SocialClass.Officer, -45), (SocialClass.Peasant, -25),
                (SocialClass.Yeren, -25)),
            // 君主是农民对抗领主与教会的靠山：中央派系也亲农民
            FactionType.中央 => Affinities((SocialClass.Officer, 90), (SocialClass.Army, 45),
                (SocialClass.Merchant, 30), (SocialClass.Peasant, 25), (SocialClass.Noble, -55)),
            FactionType.自治 => Affinities((SocialClass.Merchant, 75), (SocialClass.Noble, 65),
                (SocialClass.Landlord, 55), (SocialClass.Officer, 20)),
            FactionType.攘夷 => Affinities((SocialClass.Army, 95), (SocialClass.Noble, 35),
                (SocialClass.Peasant, 20), (SocialClass.Merchant, -35)),
            FactionType.绥靖 => Affinities((SocialClass.Officer, 80), (SocialClass.Merchant, 65),
                (SocialClass.Peasant, 25), (SocialClass.Army, -50)),
            FactionType.血脉 => Affinities((SocialClass.Noble, 100), (SocialClass.SlaveOwner, 50), (SocialClass.Officer, 20)),
            FactionType.僭主 => Affinities((SocialClass.Army, 90), (SocialClass.Labour, 30), (SocialClass.Slave, 40),
                (SocialClass.Noble, -35)),
            // 以前农民 60、贵族 55、官员 45，样样都亲，神权派系天然比别的派系长得快(世俗永远打不过教会)
            FactionType.神权 => Affinities((SocialClass.Peasant, 45), (SocialClass.Noble, 35),
                (SocialClass.Officer, 15), (SocialClass.Merchant, -30)),
            FactionType.共和 => Affinities((SocialClass.Merchant, 95), (SocialClass.Officer, 65),
                (SocialClass.Landlord, 35), (SocialClass.Noble, -45)),
            FactionType.民主 => Affinities((SocialClass.Merchant, 70), (SocialClass.Labour, 65),
                (SocialClass.Peasant, 55), (SocialClass.Noble, -55)),
            FactionType.革命 => Affinities((SocialClass.Labour, 100), (SocialClass.Peasant, 85),
                (SocialClass.Army, 30), (SocialClass.Noble, -100), (SocialClass.Landlord, -90),
                (SocialClass.Merchant, -45)),
            FactionType.融入 => Affinities((SocialClass.Merchant, 65), (SocialClass.Officer, 65),
                (SocialClass.Labour, 30)),
            FactionType.同化 => Affinities((SocialClass.Army, 55), (SocialClass.Officer, 50),
                (SocialClass.Noble, 30)),
            FactionType.共产 => Affinities((SocialClass.Labour, 100), (SocialClass.Peasant, 90),
                (SocialClass.Officer, 30), (SocialClass.Noble, -100), (SocialClass.Landlord, -100),
                (SocialClass.Merchant, -80)),
            FactionType.原始 => Affinities((SocialClass.Peasant, 45), (SocialClass.Noble, 20), (SocialClass.SlaveOwner, 30),
                (SocialClass.Guoren, 35), (SocialClass.Yeren, 35)),
            // 后党靠后族与贵戚，阉党没有阶层根基(靠君主宠信)
            FactionType.外戚 => Affinities((SocialClass.Noble, 70), (SocialClass.Landlord, 30), (SocialClass.Officer, -25)),
            FactionType.宦官 => Affinities((SocialClass.Army, 15), (SocialClass.Officer, -40), (SocialClass.Noble, -30)),
            _ => new Dictionary<SocialClass, float>()
        };
        // 没写到的照近亲推(资本家照商人、旗人照贵族与军人……见 ClassRules.derived)
        return ClassRules.Config.Derive(profile, socialClass);
    }

    private static Dictionary<SocialClass, float> Affinities(
        params (SocialClass socialClass, float affinity)[] values) =>
        values.ToDictionary(value => value.socialClass, value => value.affinity);

    private static float Clamp(float value, float minimum, float maximum) =>
        Math.Max(minimum, Math.Min(maximum, value));
}
