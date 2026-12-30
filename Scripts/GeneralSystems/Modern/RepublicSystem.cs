using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.AI.KingdomAI;
using EmpireCraft.Scripts.AI.CityAI;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GameLibrary;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 共和改制。制度"废除君主制"(特性 abolish_monarchy)只是让本文化的帝国可以改制，各帝国各自走：
//   · 军方支持的改制：单一执政党完成本理念的文化支线、取得过半军队支持和足够议席，
//     推动"建立共和"诉求 → 皇帝退位，改为现代共和政体；
//   · 革命：政党在正统崩溃(<30)、其所依靠的阶层怨气高涨时推动"建立共和"；
//     革命战争胜利后废除帝制，共产/法西斯建立一党制；战败后该党被取缔。
//   · 复辟：共和之后保守主义政党完成路线、执政过半并掌握军队，推动"复辟帝制"。
// 改制后国号后缀按执政党理念从词库里取；本文化第一次有帝国以某理念共和，这个理念就成为本文化的
// 主导理念，开始向接壤的异文化传播(见 IdeologySpreadSystem)。
public static class RepublicSystem
{
    public const int CommonEraCalendar = 1;
    public const int RepublicEraCalendar = 2;
    public const string FeatureAbolishMonarchy = "abolish_monarchy";
    private const float SupermajorityShare = 2f / 3f;
    private const int RevolutionMandate = 30;
    private const float RevolutionGrievance = 50f;
    private const float CoreClassAffinity = 40f;
    private const int DraftingStartsAfterYears = 1;
    private const int FirstElectionAfterYears = 3;

    // 以这些理念立国时，宪法即规定一党专政(社会主义、共产主义为统一战线：中间派作为友党保留)
    private static readonly HashSet<PartyIdeology> OnePartyIdeologies =
        new() { PartyIdeology.Socialism, PartyIdeology.Communism, PartyIdeology.Fascism };

    private static ConstitutionalEconomyState State(Empire empire) => empire?.data?.constitutional_economy;

    public static bool IsRepublic(Empire empire) => State(empire)?.is_republic == true;

    // 改制共和的帝国不受文化政体同步(复合帝国区域制度、文化变更、制度同步)的影响，否则刚改制就被拉回君主制
    public static bool IsRegimeLocked(Kingdom kingdom) => IsRepublic(kingdom?.GetEmpire());

    public static bool IsOneParty(Empire empire) => !string.IsNullOrWhiteSpace(State(empire)?.one_party_id);

    // 多党制共和国的权力中心(宪法"权力中心"条款；没有宪法时按总统制)：
    //   · 总统制：大选后执政党领袖出任元首兼政府首脑(占总理之位)，任期固定，议会不能倒阁；任期限制管这个人；
    //   · 议会制：元首是议会选出的虚位元首(执政联盟中总理以外威望最高的人)，每届大选后改选；
    //     总理对议会负责，可被倒阁；任期限制管元首，不管总理；
    //   · 代表大会制(民主集中制)：元首为执政党领袖(见一党制逻辑)
    public static bool IsParliamentaryRepublic(Empire empire) =>
        IsRepublic(empire) && !IsOneParty(empire) && !PartyBanSystem.UsesDemocraticCentralism(empire) &&
        ConstitutionSystem.GetClauses(empire)?.power_center == ConstitutionPowerCenter.Parliamentary;

    public static bool IsPresidentialRepublic(Empire empire) =>
        IsRepublic(empire) && !IsOneParty(empire) && !PartyBanSystem.UsesDemocraticCentralism(empire) &&
        (ConstitutionSystem.GetClauses(empire)?.power_center ?? ConstitutionPowerCenter.Presidential) ==
        ConstitutionPowerCenter.Presidential;

    // 独裁度达到这个值，元首不再经过任何选举，由前任指定或直接接任(如朝鲜)
    public const float DesignatedSuccessionAutocracy = 80f;

    // 元首更替的史书措辞按产生方式：前任指定/接任(独裁度高) / 人民代表大会(民主集中制) / 全民普选 /
    // 议会选举 / 执政党推举(没有议会)。{0} 新任 {1} 前任 {2} 称号 {3} 执政党
    private static string HeadOfStateHistory(Empire empire, Actor head, string previous)
    {
        string key = ConstitutionSystem.TryGetLockedHeadSelection(empire, out ConstitutionHeadSelection selection)
            ? selection switch
            {
                ConstitutionHeadSelection.Designated => "republic_head_of_state_history_designated",
                ConstitutionHeadSelection.PartyNomination => "republic_head_of_state_history_party",
                ConstitutionHeadSelection.CongressVote => "republic_head_of_state_history_congress",
                ConstitutionHeadSelection.PopularVote => "republic_head_of_state_history_suffrage",
                _ => "republic_head_of_state_history_parliament"
            }
            : PartyBanSystem.GetAutocracy(empire) >= DesignatedSuccessionAutocracy
            ? "republic_head_of_state_history_designated"
            : !ParliamentSystem.HasParliament(empire) ? "republic_head_of_state_history_party"
            : PartyBanSystem.UsesDemocraticCentralism(empire) ? "republic_head_of_state_history_congress"
            : PartySystem.HasUniversalSuffrage(empire) ? "republic_head_of_state_history_suffrage"
            : "republic_head_of_state_history_parliament";
        string party = PartySystem.GetGovernmentParty(empire)?.Name;
        if (key == "republic_head_of_state_history_party" && string.IsNullOrWhiteSpace(party))
            key = "republic_head_of_state_history";
        return string.Format(LM.Get(key), head?.getName() ?? LM.Get("label_none"), previous,
            GetHeadOfStateTitle(empire), party ?? "");
    }

    // 共和国元首的称号按执政理念(执政党理念，没有则按建国理念)：主席、总统、执政、元首……
    // 语言文件里可按文化覆盖：head_of_state_<文化>_<理念> → head_of_state_<理念> → head_of_state
    public static string GetHeadOfStateTitle(Empire empire)
    {
        // 复辟帝制期间元首改称皇帝(见 RestorationSystem)
        if (RestorationSystem.IsProclaimed(empire)) return LM.Get("emperor");
        if (CustomHeadTitle(empire) is string custom) return custom;
        PartyIdeology ideology = IdeologyFamilies.StateIdeology(empire);
        // 元首称号照风俗文化(见 InstitutionSystem.GetCustomsCulture)
        string culture = InstitutionSystem.GetCustomsCulture(empire);
        foreach (string key in new[] { $"head_of_state_{culture}_{ideology}", $"head_of_state_{ideology}", "head_of_state" })
        {
            if (!LM.Has(key)) continue;
            string text = LM.Get(key);
            if (!string.IsNullOrWhiteSpace(text) && text != key) return text;
        }
        return "";
    }

    // 剧本定下的元首职位(委员长、总书记、元首、国王……用户 2026-11-10"不能按照历史职位来?")：
    // 政体没改(共和或君主与定下时一样)、没复辟才用，否则 null，照理念与文化的通称
    public static string CustomHeadTitle(Empire empire)
    {
        EmpireData data = empire?.data;
        // 日本的君主称天皇，受人册封也不改(见 JapanCourt)
        if (data != null && string.IsNullOrWhiteSpace(data.head_title) && JapanCourt.HasTenno(empire)) return LM.Get("bakufu_emperor");
        // 从属之国的君主不称皇帝，称国主(见 EmpireFormationService.StyledAsSubject)
        if (data != null && !IsRepublic(empire) && EmpireFormationService.StyledAsSubject(empire.CoreKingdom))
            return LM.Get("subject_ruler_title");
        // 藩国的君主称王，霸府里受封国公的称国公(见 VassalCourt)；战国诸侯照自己的爵位
        if (data != null && !IsRepublic(empire) && VassalCourt.StyledAsKing(empire.CoreKingdom))
            return HegemonCourt.RankOf(empire.CoreKingdom) == HegemonRules.StageDuke ? LM.Get("tang_peerage_guogong")
                : ZhouEraSystem.IsDetachedVassal(empire.CoreKingdom)
                    ? LM.Get(DynastyNaming.RankKey(EmpireCraft.Scripts.Regimes.RegimeType.ZhouFeudalism, ZhouEraSystem.PeerageOffice(empire.CoreKingdom), empire.CoreKingdom))
                    : LM.Get("sub_tianxia_king_title");
        // 西方只领一国的封建君主称国王(见 WesternTitles)
        if (data != null && !IsRepublic(empire) && WesternTitles.StyledAsKingdom(empire))
            return LM.Get("west_king_title");
        if (data == null || string.IsNullOrWhiteSpace(data.head_title) || IsRepublic(empire) != data.head_title_republic ||
            RestorationSystem.IsProclaimed(empire)) return null;
        string text = WorldMap.WorldMapData.PickParts(data.head_title);
        return string.IsNullOrWhiteSpace(text) ? null : text;
    }

    public static bool IsTransitioning(Empire empire) => IsRepublic(empire) &&
        State(empire)?.republic_transition_stage > 0;

    // 万世一系的日本皇室不废(用户 10-29 "天皇不应该是万世一系的吗"；以前废君压力照样把日本改成共和，见 ConstitutionalSuccessionSystem.Unbroken)
    public static bool CanAbolish(Empire empire) =>
        !TechnologySystem.EraLockBlocksModern &&
        empire?.CoreKingdom != null && !IsRepublic(empire) &&
        RegimeManager.IsMonarchy(empire.CoreKingdom.GetRegime()?.type) &&
        InstitutionSystem.GetFeature(empire, FeatureAbolishMonarchy) > 0f &&
        !ConstitutionalSuccessionSystem.Unbroken(empire);

    #region 废君压力

    private const float AbolitionMajority = 0.5f;

    // 本文化已能废除君主制，君主国却迟迟不废、议会里非保守派占优时，压力逐年加剧(拖得越久涨得越快)：
    //   · 每年加重执政一方所依靠阶层的怨气，压力过半后天命逐年流失——革命战争的条件(怨气 ≥50、天命 <30)越来越容易满足；
    //   · 每年按压力掷一次危机：保守派执政则内阁倒台、提前大选重组内阁；非保守派执政则推动废除君主制
    //     (够三分之二和平退位，否则满足条件时爆发革命战争)。
    // 条件不再成立(已废除、保守派重新占优)时压力逐年消退。
    public static void UpdateAbolitionPressure(Empire empire)
    {
        ConstitutionalEconomyState state = State(empire);
        if (state == null || World.world == null) return;
        FixedFaction leading = LeadingReformParty(empire, out float share);
        bool active = CanAbolish(empire) && PartySystem.IsActive(empire) && leading != null &&
                      share > AbolitionMajority && !HasActiveRevolutionWar(empire);
        if (!active)
        {
            state.abolition_pressure = Mathf.Max(0f, state.abolition_pressure - 10f);
            if (state.abolition_pressure <= 0f) state.abolition_pressure_since = -1d;
            return;
        }
        if (state.abolition_pressure_since < 0d) state.abolition_pressure_since = World.world.getCurWorldTime();
        int years = Date.getYearsSince(state.abolition_pressure_since);
        float before = state.abolition_pressure;
        state.abolition_pressure = Mathf.Min(100f, state.abolition_pressure + 5f + years);
        if (before < 50f && state.abolition_pressure >= 50f)
            Record(empire, string.Format(LM.Get("republic_abolition_pressure_history"), empire.GetEmpireFullName(),
                leading.Name), LeaderOf(leading));

        InstitutionEmpireState institutions = empire.data.institution_state;
        if (institutions != null)
        {
            institutions.class_grievances ??= new Dictionary<SocialClass, float>();
            foreach (SocialClass socialClass in Enum.GetValues(typeof(SocialClass)).Cast<SocialClass>()
                         .Where(socialClass => PartySystem.GetAffinity(leading.Ideology, socialClass) >= CoreClassAffinity))
            {
                institutions.class_grievances.TryGetValue(socialClass, out float current);
                institutions.class_grievances[socialClass] = Mathf.Min(100f, current + state.abolition_pressure * 0.05f);
            }
        }
        if (state.abolition_pressure >= 50f) empire.AddMandate(-1);

        if (UnityEngine.Random.value >= state.abolition_pressure / 200f) return;
        FixedFaction governing = PartySystem.GetGovernmentParty(empire);
        if (ParliamentSystem.HasParliament(empire) && governing?.Ideology == PartyIdeology.Conservatism)
        {
            // 刚选过(冷却中)：内阁勉强撑住，今年不倒阁
            if (!ParliamentSystem.CanCallSnapElection(state)) return;
            // 保守派内阁顶不住压力倒台：提前大选，重组内阁
            state.last_parliament_election = -1d;
            state.abolition_pressure = Mathf.Max(0f, state.abolition_pressure - 15f);
            Record(empire, string.Format(LM.Get("republic_abolition_cabinet_fall_history"), empire.GetEmpireFullName(),
                governing.Name), LeaderOf(governing));
            return;
        }
        // 先判断能否真正推动(和平改制/退位/革命)，只有真的动起来才记"废君危机"，否则记为僵持并实打实地损失天命
        bool revolutionBefore = HasActiveRevolutionWar(empire);
        if (PushRepublic(empire, leading, () => Record(empire, string.Format(LM.Get("republic_abolition_crisis_history"),
                empire.GetEmpireFullName(), leading.Name), LeaderOf(leading))))
        {
            if (IsRepublic(empire) || (!revolutionBefore && HasActiveRevolutionWar(empire))) state.abolition_pressure = 0f;
            return;
        }
        empire.AddMandate(-5);
        Record(empire, string.Format(LM.Get("republic_abolition_crisis_stalled_history"), empire.GetEmpireFullName(),
            leading.Name), LeaderOf(leading));
    }

    // 议会(没有议会看中央占比)里的非保守派政党合计占比，以及其中最大的党
    private static FixedFaction LeadingReformParty(Empire empire, out float share)
    {
        share = 0f;
        ConstitutionalEconomyState state = State(empire);
        bool constitutional = state?.constitutional_monarchy == true;
        List<FixedFaction> reformers = PartySystem.GetParties(empire)
            .Where(party => AbolitionistWeight(party.Ideology, constitutional) > 0f).ToList();
        if (reformers.Count == 0) return null;
        int total = state?.parliament_seats?.Count ?? 0;
        Func<FixedFaction, float> weight = ParliamentSystem.HasParliament(empire) && total > 0
            ? party => state.parliament_seats.Count(seat => seat.faction_id == party.GetID()) / (float)total *
                       AbolitionistWeight(party.Ideology, constitutional)
            : party => party.CentralRatio / 100f * AbolitionistWeight(party.Ideology, constitutional);
        share = reformers.Sum(weight);
        return reformers.OrderByDescending(weight).First();
    }

    public static float GetAbolitionPressure(Empire empire) => State(empire)?.abolition_pressure ?? 0f;

    // 一个党有几分想废君(以前凡不是保守派的都算废君派，英国式的君主立宪怎么也维持不住)：
    //   社会主义、共产主义、无政府主义一心共和；社会民主、社会自由、自由意志一路在专制君主下要共和，君主立宪了只剩四成；
    //   别的(中间派、保守自由、宗教民主……)专制之下三成想废，立了宪就不想了；保守派拥护君主
    private static float AbolitionistWeight(PartyIdeology ideology, bool constitutional) => ideology switch
    {
        PartyIdeology.Socialism or PartyIdeology.Communism or PartyIdeology.Anarchism => 1f,
        PartyIdeology.Conservatism => 0f,
        _ when ModernizationRules.Republican(ideology) => constitutional ? 0.4f : 1f,
        _ => constitutional ? 0f : 0.3f
    };

    #endregion

    #region 建立共和

    public static bool CanAbdicate(Empire empire, FixedFaction party)
    {
        if (!CanAbolish(empire) || party == null || !party.IsParty || party.Ban ||
            party.Ideology == PartyIdeology.Conservatism || !CanCoup(empire, party)) return false;
        if (DynasticCycleSystem.TooDecayedToReform(empire)) return false;
        ConstitutionalEconomyState state = State(empire);
        int total = state?.parliament_seats?.Count ?? 0;
        if (ParliamentSystem.HasParliament(empire) && total > 0)
        {
            int abolitionSeats = state.parliament_seats.Count(seat => seat.faction_id == party.GetID());
            return ParliamentSystem.IsGoverningFaction(empire, party.GetID()) &&
                   abolitionSeats >= Mathf.CeilToInt(total * SupermajorityShare);
        }
        // 没有议会：主导朝局、中央占比达到三分之二的政党
        return empire.CoreKingdom.GetRegime()?.GetDominateFaction() == party &&
               party.CentralRatio >= Mathf.CeilToInt(100f * SupermajorityShare);
    }

    // A party cannot substitute a coalition's seats for its own completed program
    // or for actual support among the empire's soldiers.
    public static bool CanCoup(Empire empire, FixedFaction party)
    {
        if (empire?.CoreKingdom == null || party?.IsParty != true || party.Ban) return false;
        string culture = InstitutionSystem.GetPrimaryCulture(empire);
        if (InstitutionSystem.GetFeature(culture,
                IdeologyInstitutionPaths.StageFeature(party.Ideology, 3)) <= 0f) return false;
        return IdeologyPopulationSystem.GetMilitaryShare(empire, party.Ideology) > 0.5f;
    }

    public static bool CanRevolt(Empire empire, FixedFaction party)
    {
        if (!CanAbolish(empire) || party == null || !party.IsParty || party.Ban ||
            party.Ideology == PartyIdeology.Conservatism || !party.HasLeader) return false;
        if (HasActiveRevolutionWar(empire)) return false;
        // 以前看正统 <30、本党所靠阶层怨气 ≥50 两条线，过线当年就起兵；现在要过"革命形势"的门：
        // 矛盾攒够、组织成形，今年还得有事点火(见 RevolutionSystem.Ready)。正统与怨气都是形势的成因
        return RevolutionSystem.Ready(empire) &&
               (FindRebelKingdom(empire, party) != null || FindSplitLeader(empire, party).Exists);
    }

    // Once workers and peasants are a durable majority, universal suffrage gives a
    // non-conservative governing party a constitutional route that does not require an army coup.
    public static bool CanMassPoliticsTransition(Empire empire, FixedFaction party)
    {
        if (!CanAbolish(empire) || party == null || !party.IsParty || party.Ban ||
            party.Ideology == PartyIdeology.Conservatism || !PartySystem.HasUniversalSuffrage(empire)) return false;
        // 积弊深重的老王朝不能和平改制，只剩革命(见 DynasticCycleSystem.TooDecayedToReform)
        if (DynasticCycleSystem.TooDecayedToReform(empire)) return false;
        Dictionary<SocialClass, float> shares = InstitutionSystem.BuildClassShares(empire);
        float workingMajority = (shares.TryGetValue(SocialClass.Labour, out float labour) ? labour : 0f) +
                                (shares.TryGetValue(SocialClass.Peasant, out float peasant) ? peasant : 0f);
        if (workingMajority < 0.55f) return false;
        FixedFaction governing = PartySystem.GetGovernmentParty(empire) ??
                                 empire.CoreKingdom.GetRegime()?.GetDominateFaction();
        return governing == party && party.CentralRatio >= 50;
    }

    // 本文化废除君主制之后才成立的君主国不被承认：强制改建现代国家(走与退位相同的建立共和流程)。
    // 废君之前就存在的君主国不在此列，仍按废君压力、退位、革命改制
    // 修宪改变国体(立国理念)：国号后缀、临时政府称呼、中央机构随之按新理念重取
    public static void SetFoundingIdeology(Empire empire, PartyIdeology ideology)
    {
        ConstitutionalEconomyState state = State(empire);
        if (state == null || !state.is_republic || state.republic_ideology == ideology) return;
        state.republic_ideology = ideology;
        empire.CoreKingdom.GetOrCreate().ideology_country_suffix = PartySystem.PickCountrySuffix(empire, ideology);
        EnsureIdeologyBureau(empire);
    }

    // 首都起义得手(见 RevolutionSeizure)：君主当场被推翻，起事的党组建临时政府，君主与王室的处置同内战胜利。返回是否建成
    public static bool SeizeCapital(Empire empire, FixedFaction party, PartyIdeology ideology)
    {
        if (empire?.data == null || IsRepublic(empire) || State(empire) == null || empire.CoreKingdom == null) return false;
        Actor formerMonarch = KingdomRulerSummon.Take(empire, null, out _);
        List<PersonView> royalFamily = SnapshotImmediateRoyalFamily(formerMonarch);
        float grievance = party == null ? RevolutionGrievance : GetCoreGrievance(empire, party);
        Actor head = Establish(empire, party, ideology, LeaderOf(party), OnePartyIdeologies.Contains(ideology) && party != null,
            "republic_capital_uprising_history");
        if (!IsRepublic(empire)) return false;
        ResolveRevolutionaryRoyalFate(empire, formerMonarch, royalFamily, ideology, grievance, head);
        RevolutionSystem.OnVictory(empire, ideology, head, null);
        return true;
    }

    // 革命战争打赢(见 RevolutionExportSystem)：败国推翻君主，照战胜国的理念建立共和(革命政府)。返回是否建成
    // historyKey：别的来路(近代帝国战败，见 ModernEmpires)另写史书
    public static bool EstablishByLiberation(Empire empire, PartyIdeology ideology, string historyKey = "republic_liberation_history")
    {
        if (empire?.data == null || IsRepublic(empire) || State(empire) == null || empire.CoreKingdom == null) return false;
        FixedFaction party = PartySystem.GetParties(empire).FirstOrDefault(item => item != null && !item.Ban && item.Ideology == ideology);
        Establish(empire, party, ideology, LeaderOf(party), OnePartyIdeologies.Contains(ideology) && party != null,
            historyKey);
        return IsRepublic(empire);
    }

    public static bool TryModernizeLateMonarchy(Empire empire)
    {
        if (empire?.data == null || IsRepublic(empire) || !CanAbolish(empire)) return false;
        // 剧本开局就有的君主国(英、意、泰、伪满)与傀儡：不算"废君以后才立的"，照常走废君压力、革命(见 WorldMapPolity.modern)
        if (empire.CoreKingdom.GetOrCreate().scenario_monarchy) return false;
        double abolishedAt = InstitutionSystem.GetFeatureEnactedTime(InstitutionSystem.GetPrimaryCulture(empire),
            FeatureAbolishMonarchy);
        if (abolishedAt < 0d || empire.data.timestamp_established_time <= abolishedAt) return false;
        FixedFaction party = PartySystem.GetGovernmentParty(empire) ??
                             empire.CoreKingdom.GetRegime()?.GetDominateFaction();
        if (party != null && (!party.IsParty || party.Ban)) party = null;
        PartyIdeology ideology = party?.Ideology ?? IdeologyFamilies.StateIdeology(empire);
        Establish(empire, party, ideology, LeaderOf(party), false, "republic_late_monarchy_history");
        return true;
    }

    public static bool TryMassPoliticsTransition(Empire empire)
    {
        if (empire == null || IsRepublic(empire) || IsTransitioning(empire)) return false;
        FixedFaction party = PartySystem.GetGovernmentParty(empire) ??
                             empire.CoreKingdom?.GetRegime()?.GetDominateFaction();
        if (!CanMassPoliticsTransition(empire, party)) return false;
        // 不再当年就换：先谈判一年，君主可能拒绝(见 RevolutionSystem.BeginTalks)
        return RevolutionSystem.BeginTalks(empire, party, "mass");
    }

    // 逊位谈判谈成(RevolutionSystem.ResolveTalks)：coup = 握有军队的议会多数逼宫，否则是凭选票的群众政治转型
    internal static void CompleteAbdication(Empire empire, FixedFaction party, bool coup) =>
        Establish(empire, party, false, coup ? "republic_coup_history" : "republic_mass_transition_history");

    // 本文化已能废除君主制，帝国正统却跌到革命线以下：各地不再等政党政治成熟，
    // 高概率组成互保同盟另立革命政府，打赢了就逼皇帝退位(见 ResolveRegionalRepublicCoalition)。
    // 不要求开放党禁：没有政党时以帝国里势力最大的非保守理念为纲领。每年由 ConstitutionalEconomySystem 调用。
    // 正统一时跌破线不算：矛盾要攒到成熟(见 RevolutionSystem)，各地才敢另立
    public static bool TryMandateCollapseCoalition(Empire empire) =>
        empire != null && empire.Legitimacy < RevolutionMandate &&
        RevolutionSystem.Tension(empire) >= RevolutionSystem.RipeAt && TryRegionalRepublicCoalition(empire, true);

    public static bool TryRegionalRepublicCoalition(Empire empire, bool mandateCollapse = false)
    {
        if (!CanAbolish(empire) || IsRepublic(empire) || HasActiveRevolutionWar(empire) ||
            EmpireCraftWorldLawLibrary.empirecraft_law_ban_empire.isEnabled()) return false;
        // 正统崩溃时正在打仗的省份也会倒戈，只排除已经在造反的
        List<Kingdom> members = empire.kingdoms_list.Where(kingdom => kingdom != null && !kingdom.isRekt() &&
            kingdom != empire.CoreKingdom && kingdom.HasRulerPerson() && kingdom.HasMainTitle() &&
            RebellionSystem.CanAttempt(kingdom) && CityStabilitySystem.CanRise(kingdom.capital) &&
            (mandateCollapse || !kingdom.getWars().Any()) &&
            !kingdom.IsFactionRebelling() && !kingdom.IsLocalRebelling()).ToList();
        if (members.Count < 2) return false;
        FixedFaction party = PartySystem.GetParties(empire)
            .Where(candidate => candidate.HasLeader && candidate.Ideology != PartyIdeology.Conservatism &&
                IdeologyPopulationSystem.GetEmpireShare(empire, candidate.Ideology) >=
                IdeologyPopulationSystem.PartyFoundingShare)
            .OrderByDescending(candidate => members.Sum(member =>
                IdeologyPopulationSystem.GetKingdomShare(member, candidate.Ideology)))
            .ThenByDescending(candidate => candidate.CentralRatio).FirstOrDefault();
        if (party == null && !mandateCollapse) return false;
        PartyIdeology ideology = party?.Ideology ?? StrongestReformIdeology(empire);
        float chance = mandateCollapse
            ? 0.3f + 0.5f * Mathf.Clamp01((RevolutionMandate - empire.Legitimacy) / (float)RevolutionMandate)
            : 0.03f + (empire.CoreKingdom.hasEnemies() ? 0.06f : 0f) +
              Mathf.Clamp01((60f - empire.Legitimacy) / 60f) * 0.09f;
        if (UnityEngine.Random.value >= chance * RebellionSystem.ChanceFactor(empire.CoreKingdom)) return false;

        Dictionary<Kingdom, int> presence = MemberCounts(party);
        List<Kingdom> coalition = members
            .Where(member => IdeologyPopulationSystem.GetKingdomShare(member, ideology) >= 0.12f ||
                             presence.ContainsKey(member))
            .OrderByDescending(member => IdeologyPopulationSystem.GetKingdomShare(member, ideology))
            .ThenByDescending(member => member.GetNationalPower()).Take(4).ToList();
        // 正统崩溃时理念不够的省份也会跟着离心：按理念、忠诚补足两家
        if (mandateCollapse && coalition.Count < 2)
            coalition.AddRange(members.Except(coalition)
                .OrderByDescending(member => IdeologyPopulationSystem.GetKingdomShare(member, ideology))
                .ThenBy(member => member.capital?.getLoyalty() ?? 0)
                .Take(2 - coalition.Count).ToList());
        if (coalition.Count < 2) return false;
        Kingdom leaderRealm = coalition[0];
        var causes = coalition.ToDictionary(member => member, member => RebellionSystem.Capture(member,
            member.capital, "rebellion_reason_republic", party?.Name ?? PartySystem.GetIdeologyName(ideology)));
        foreach (Kingdom member in coalition) empire.leave(member, pRecalc: false, isLeave: true);
        empire.recalculate();

        Alliance alliance = World.world.alliances.newAlliance(coalition[0], coalition[1]);
        if (alliance == null)
        {
            foreach (Kingdom member in coalition) empire.join(member, pForce: true, pLegitimacyTransfer: true);
            return false;
        }
        ModAllianceService.Mark(alliance);
        alliance.setName(string.Format(LM.Get("regional_republic_alliance_name"),
            leaderRealm.GetKingdomName()));
        foreach (Kingdom member in coalition.Skip(2)) alliance.join(member, true, true);
        foreach (Kingdom member in coalition) member.StartFactionRebelling(party);

        War war = World.world.diplomacy.startWar(leaderRealm, empire.CoreKingdom, WarTypeLibrary.rebellion);
        if (war == null)
        {
            World.world.alliances.dissolveAlliance(alliance);
            foreach (Kingdom member in coalition)
            {
                member.EndFactionRebelling();
                empire.join(member, pForce: true, pLegitimacyTransfer: true);
            }
            return false;
        }
        foreach (Kingdom member in coalition.Skip(1)) war.joinAttackers(member);
        war.SetEmpireWarType(EmpireWarType.派系叛乱);
        foreach (Kingdom member in coalition) RebellionSystem.Record(member, war, causes[member]);
        war.data.name = string.Format(LM.Get("regional_republic_war_name"), alliance.name);
        WarExtension.WarExtraData snapshot = war.GetOrCreate();
        snapshot.republic_revolution_empire_id = empire.id;
        snapshot.republic_revolution_party_id = party?.GetID() ?? "";
        snapshot.republic_revolution_party_name = party?.Name ?? alliance.name;
        snapshot.republic_revolution_ideology = ideology;
        snapshot.republic_revolution_leader_id = leaderRealm.HasRulerPerson() ? leaderRealm.RulerPerson().Id
            : party != null && party.HasLeader ? LeaderOf(party).Id : -1L;
        snapshot.republic_regional_coalition = true;
        snapshot.republic_regional_forced_abdication = mandateCollapse;
        snapshot.republic_regional_leader_kingdom_id = leaderRealm.id;
        snapshot.republic_regional_alliance_id = alliance.id;
        snapshot.republic_revolution_allied_kingdom_ids = coalition.Skip(1).Select(member => member.id).ToList();
        string text = string.Format(LM.Get(mandateCollapse ? "regional_republic_collapse_started_history"
                : "regional_republic_started_history"), alliance.name,
            empire.GetEmpireFullName(), PartySystem.GetIdeologyName(ideology));
        Record(empire, text, party != null && party.HasLeader ? LeaderOf(party) : leaderRealm.RulerPerson());
        return true;
    }

    public static PartyIdeology ReformIdeology(Empire empire) => StrongestReformIdeology(empire);

    // 没有政党时的纲领：帝国里人口占比最大的非保守理念
    private static PartyIdeology StrongestReformIdeology(Empire empire) =>
        Enum.GetValues(typeof(PartyIdeology)).Cast<PartyIdeology>()
            .Where(ideology => ideology != PartyIdeology.Conservatism)
            .OrderByDescending(ideology => IdeologyPopulationSystem.GetEmpireShare(empire, ideology))
            .ThenBy(ideology => ideology == PartyIdeology.SocialLiberalism ? 0 : 1)
            .First();

    // 该党所依靠的阶层(理念对其吸引力高的)平均怨气
    private static float GetCoreGrievance(Empire empire, FixedFaction party)
    {
        IReadOnlyDictionary<SocialClass, float> grievances = InstitutionSystem.GetClassGrievances(empire);
        List<float> values = Enum.GetValues(typeof(SocialClass)).Cast<SocialClass>()
            .Where(socialClass => PartySystem.GetAffinity(party.Ideology, socialClass) >= CoreClassAffinity)
            .Select(socialClass => grievances.TryGetValue(socialClass, out float value) ? value : 0f).ToList();
        return values.Count == 0 ? 0f : values.Average();
    }

    // "建立共和"诉求执行：能和平退位就退位，否则走革命
    // 返回是否真的推动了改制(和平改制、退位或革命战争)；beforeAct 在真正动手前调用，用于先记下起因
    public static bool PushRepublic(Empire empire, FixedFaction party, Action beforeAct = null)
    {
        // 和平的两条路不再当年就换：先谈判一年(见 RevolutionSystem.BeginTalks)；已经在谈的不重提
        if (RevolutionSystem.InTalks(empire)) return false;
        // 君主新近拒绝过逊位：不再谈，够条件就起兵
        if (RevolutionSystem.RefusedRecently(empire))
        {
            if (!CanRevolt(empire, party)) return false;
            beforeAct?.Invoke();
            return StartRevolutionWar(empire, party);
        }
        if (CanMassPoliticsTransition(empire, party))
        {
            beforeAct?.Invoke();
            return RevolutionSystem.BeginTalks(empire, party, "mass");
        }
        if (CanAbdicate(empire, party))
        {
            beforeAct?.Invoke();
            return RevolutionSystem.BeginTalks(empire, party, "coup");
        }
        if (!CanRevolt(empire, party)) return false;
        beforeAct?.Invoke();
        return StartRevolutionWar(empire, party);
    }

    private static Kingdom FindRebelKingdom(Empire empire, FixedFaction party)
    {
        Dictionary<Kingdom, int> presence = MemberCounts(party);
        return empire.kingdoms_list
            .Where(kingdom => kingdom != null && !kingdom.isRekt() && kingdom != empire.CoreKingdom &&
                              RebellionSystem.CanAttempt(kingdom) && CityStabilitySystem.CanRise(kingdom.capital) &&
                              kingdom.HasRulerPerson() && !kingdom.IsFactionRebelling() &&
                              !kingdom.IsLocalRebelling() && !kingdom.getWars().Any() &&
                              (presence.ContainsKey(kingdom) ||
                               // 无小人模式：党员实体很少，本藩国该理念支持率达到两成也算有群众基础
                               CityPopulationSystem.AbstractPopulationEnabled &&
                               IdeologyPopulationSystem.GetKingdomShare(kingdom, party.Ideology) >= 0.2f))
            .OrderByDescending(kingdom => IdeologyPopulationSystem.GetKingdomShare(kingdom, party.Ideology))
            .ThenByDescending(kingdom => presence.TryGetValue(kingdom, out int count) ? count : 0)
            .ThenByDescending(kingdom => kingdom.countTotalWarriors()).FirstOrDefault();
    }

    // 另立一方的人：地图上的党员与帝国人口照旧；纯净地图下另加没有实体的党员(看族谱记的城)。真起事时才落成(见 StartRevolutionWar)
    private static PersonView FindSplitLeader(Empire empire, FixedFaction party)
    {
        IEnumerable<PersonView> people = party.AllMembers
            .Concat(EmpirePopulation.Enumerate(empire.kingdoms_hashset))
            .Where(actor => actor != null && !actor.isRekt() && actor.isAlive() && actor.isAdult() &&
                            actor.hasCity() && SplitSeat(empire, actor.city) != null && !actor.IsRulerPerson() &&
                            PartySystem.GetAffinity(party.Ideology, actor.GetOrCreate().socialClass) >= CoreClassAffinity)
            .Distinct().Select(PersonView.Of).Where(person => person.Exists);
        if (PureMapMode.Enabled)
            people = people.Concat(PartyPeople.LivingMembers(party).Where(person =>
                person.Body == null && person.Adult && SplitSeat(empire, person.City) != null &&
                PartySystem.GetAffinity(party.Ideology, PartyPeople.ClassOf(person)) >= CoreClassAffinity));
        return people.OrderByDescending(person => IdeologyPopulationSystem.GetCityShare(person.City, party.Ideology))
            .ThenByDescending(person => FactionPeople.FactionOf(person) == party)
            .ThenByDescending(person => person.Renown).FirstOrDefault();
    }

    // 能另立一方的城：本帝国的、能起事的外城(不是都城)
    private static City SplitSeat(Empire empire, City city) =>
        city?.kingdom != null && empire.kingdoms_hashset.Contains(city.kingdom) && RebellionSystem.CanAttempt(city.kingdom) &&
        CityStabilitySystem.CanRise(city) && city != city.kingdom.capital ? city : null;

    // 党员在各国的人数(按人认：纯净地图下没有实体的党员看所在城国)
    private static Dictionary<Kingdom, int> MemberCounts(FixedFaction party)
    {
        var counts = new Dictionary<Kingdom, int>();
        if (party == null) return counts;
        foreach (PersonView member in PartyPeople.LivingMembers(party))
        {
            Kingdom kingdom = FactionPeople.KingdomOf(member);
            if (kingdom == null) continue;
            counts[kingdom] = (counts.TryGetValue(kingdom, out int count) ? count : 0) + 1;
        }
        return counts;
    }

    // 现代革命：共和国里民意所向的理念迟迟不能经选举上台，其政党起兵推翻现政府。
    // 条件：已是共和国(不在过渡期)、没有进行中的革命战争、该党有领袖且找得到起兵的地方
    public static bool StartModernRevolution(Empire empire, FixedFaction party)
    {
        if (!IsRepublic(empire) || IsTransitioning(empire) || HasActiveRevolutionWar(empire) || party == null ||
            !party.IsParty || party.Ban || !party.HasLeader) return false;
        if (!ModernStability.PassRebellionGate(empire.CoreKingdom)) return false;
        // 同君主国的革命：要过"革命形势"的门
        if (!RevolutionSystem.Ready(empire)) return false;
        if (FindRebelKingdom(empire, party) == null && !FindSplitLeader(empire, party).Exists) return false;
        return StartRevolutionWar(empire, party, modern: true);
    }

    private static bool StartRevolutionWar(Empire empire, FixedFaction party, bool modern = false)
    {
        Kingdom rebel = FindRebelKingdom(empire, party);
        City splitSeat = null;
        Kingdom splitOrigin = null;
        var cause = rebel == null ? null : RebellionSystem.Capture(rebel, rebel.capital,
            "rebellion_reason_republic", party.Name);
        if (rebel == null)
        {
            PersonView candidate = FindSplitLeader(empire, party);
            splitSeat = candidate.Exists ? SplitSeat(empire, candidate.City) : null;
            splitOrigin = splitSeat?.kingdom;
            if (splitSeat == null) return false;
            // 起事的人另立一国为君：纯数据君主的世界里按人立国不落成(见 KingdomFounding.Found)；古战接管的城没有实体的这时落成，
            // 起不了事的并回人口。有小人模式照旧：没有实体的候选人起不了事(以前 PartyPeople.Embody 在那边不落成)
            if (!candidate.Alive || candidate.Body == null && (!KingdomRulers.Active || !candidate.Adult || KingdomRulers.IsRuler(candidate)))
                return false;
            cause = RebellionSystem.Capture(splitOrigin, splitSeat, "rebellion_reason_republic", party.Name);
            rebel = KingdomFounding.Found(splitSeat, candidate, rebellion: true,
                fit: actor => actor?.data != null && !actor.isRekt() && actor.isAlive() && actor.isAdult() && !actor.IsRulerPerson());
            if (rebel == null) return false;
        }
        if (splitSeat == null) rebel.StartFactionRebelling(party);
        else if (!rebel.StartLocalRebelling(EmpireWarType.地方叛乱))
        {
            RebellionStartupService.RollbackCitySplit(splitSeat, splitOrigin, rebel);
            return false;
        }
        War war = World.world.diplomacy.startWar(rebel, empire.CoreKingdom, WarTypeLibrary.rebellion);
        if (war == null)
        {
            if (splitSeat == null) rebel.EndFactionRebelling();
            else
            {
                rebel.EndLocalRebelling();
                RebellionStartupService.RollbackCitySplit(splitSeat, splitOrigin, rebel);
            }
            return false;
        }
        war.SetEmpireWarType(splitSeat == null ? EmpireWarType.派系叛乱 : EmpireWarType.地方叛乱);
        RebellionSystem.Record(rebel, war, cause);
        war.data.name = string.Format(LM.Get(modern ? "republic_modern_revolution_war_name"
            : "republic_revolution_war_name"), party.Name);
        WarExtension.WarExtraData snapshot = war.GetOrCreate();
        snapshot.republic_revolution_empire_id = empire.id;
        snapshot.republic_revolution_party_id = party.GetID();
        snapshot.republic_revolution_party_name = party.Name;
        snapshot.republic_revolution_ideology = party.Ideology;
        snapshot.republic_revolution_leader_id = party.HasLeader ? LeaderOf(party).Id : -1L;
        snapshot.republic_revolution_split_realm = splitSeat != null;
        snapshot.republic_modern_revolution = modern;
        int alliedRealms = RecruitRevolutionaryRealms(empire, party, war, rebel, snapshot);
        int volunteers = RaiseRevolutionaryMilitia(empire, rebel, party.Ideology, splitSeat != null);
        int defectors = DefectImperialSoldiers(empire, party, war, rebel);
        snapshot.republic_revolution_defected_soldiers = defectors;
        OrganizeRevolutionaryGarrison(rebel.capital, rebel);
        Record(empire, string.Format(LM.Get(modern ? "republic_modern_revolution_started_history"
                : "republic_revolution_started_history"), party.Name,
            rebel.GetKingdomName(), empire.GetEmpireFullName()), LeaderOf(party));
        if (alliedRealms > 0)
            Record(empire, string.Format(LM.Get("republic_revolution_allies_history"), alliedRealms),
                LeaderOf(party));
        if (defectors > 0 || volunteers > 0)
            Record(empire, string.Format(LM.Get("republic_revolution_forces_history"), defectors, volunteers,
                rebel.GetKingdomName()), LeaderOf(party));
        return true;
    }

    private static int RecruitRevolutionaryRealms(Empire empire, FixedFaction party, War war, Kingdom rebel,
        WarExtension.WarExtraData snapshot)
    {
        float grievance = GetCoreGrievance(empire, party) / 100f;
        Dictionary<Kingdom, int> presence = MemberCounts(party);
        int joined = 0;
        foreach (Kingdom member in empire.kingdoms_list.ToList())
        {
            if (member == null || member.isRekt() || member == empire.CoreKingdom || member == rebel ||
                member.IsFactionRebelling() || member.IsLocalRebelling() ||
                !RebellionSystem.CanAttempt(member) || !CityStabilitySystem.CanRise(member.capital) ||
                member.getWars().Any(other => other != war && !other.hasEnded())) continue;
            if (war._list_attackers.Contains(member) || war._list_defenders.Contains(member)) continue;

            int supporters = presence.TryGetValue(member, out int present) ? present : 0;
            float localSupport = IdeologyPopulationSystem.GetKingdomShare(member, party.Ideology);
            float chance = Mathf.Clamp(0.12f + 0.10f * Mathf.Min(4, supporters) +
                0.22f * localSupport + 0.32f * grievance +
                0.18f * (RevolutionMandate - empire.Legitimacy) / RevolutionMandate,
                0.12f, 0.85f);
            if (UnityEngine.Random.value < chance)
            {
                war.joinAttackers(member);
                if (war._list_attackers.Contains(member))
                {
                    member.StartFactionRebelling(party);
                    snapshot.republic_revolution_allied_kingdom_ids.Add(member.id);
                    joined++;
                }
            }
            else if (UnityEngine.Random.value < 0.35f)
            {
                war.joinDefenders(member);
            }
        }
        return joined;
    }

    private static int DefectImperialSoldiers(Empire empire, FixedFaction party, War war, Kingdom rebel)
    {
        City capital = rebel.capital;
        if (capital == null || capital.isRekt()) return 0;
        IReadOnlyDictionary<SocialClass, float> grievances = InstitutionSystem.GetClassGrievances(empire);
        string culture = InstitutionSystem.GetPrimaryCulture(empire);
        float programBonus = InstitutionSystem.GetFeature(culture,
            IdeologyInstitutionPaths.StageFeature(party.Ideology, 3)) > 0f
            ? IdeologyInstitutionPaths.GetProfile(party.Ideology).DefectionBonus : 0f;
        int total = 0;
        foreach (Kingdom source in empire.kingdoms_list.ToList())
        {
            if (source?.units == null || source == rebel || source.isRekt() ||
                !war._list_defenders.Contains(source)) continue;
            List<Actor> soldiers = source.units.ToList().Where(actor => actor != null && !actor.isRekt() &&
                actor.isAlive() && actor.isWarrior() && !actor.IsRulerPerson()).ToList();
            int limit = Mathf.CeilToInt(soldiers.Count * 0.45f);
            List<Actor> defectors = new();
            foreach (Actor soldier in soldiers.OrderByDescending(actor => actor.city == capital))
            {
                if (defectors.Count >= limit) break;
                SocialClass socialClass = soldier.GetOrCreate().socialClass;
                float grievance = grievances.TryGetValue(socialClass, out float value) ? value / 100f : 0f;
                float affinity = Mathf.Max(0f, PartySystem.GetAffinity(party.Ideology, socialClass)) / 100f;
                float chance = Mathf.Clamp(0.02f + 0.22f * affinity + 0.23f * grievance +
                    (IdeologyPopulationSystem.Get(soldier) == party.Ideology ? 0.24f : -0.08f) +
                    (soldier.GetFaction() == party ? 0.18f : 0f) +
                    (soldier.city == capital ? 0.15f : 0f) +
                    programBonus +
                    0.10f * (RevolutionMandate - empire.Legitimacy) / RevolutionMandate, 0.02f, 0.7f);
                if (UnityEngine.Random.value < chance) defectors.Add(soldier);
            }
            total += InstitutionSystem.TransferDefectingSoldiers(source, rebel, defectors);
        }
        return total;
    }

    private static int RaiseRevolutionaryMilitia(Empire empire, Kingdom rebel, PartyIdeology ideology, bool splitRealm)
    {
        City capital = rebel.capital;
        if (capital == null || capital.isRekt() || capital.units == null) return 0;
        float organization = InstitutionSystem.GetFeature(InstitutionSystem.GetPrimaryCulture(empire),
            IdeologyInstitutionPaths.StageFeature(ideology, 3)) > 0f
            ? IdeologyInstitutionPaths.GetProfile(ideology).MilitiaMultiplier : 1f;
        int target = Mathf.Clamp(Mathf.CeilToInt(empire.CoreKingdom.countTotalWarriors() * 0.3f * organization), 8, 52);
        int needed = Mathf.Max(0, target - rebel.countTotalWarriors());
        if (splitRealm) needed = Mathf.Max(8, needed);
        int raised = 0;
        // 无小人模式：从都城背景人口里武装革命军
        if (CityPopulationSystem.AbstractPopulationEnabled)
            raised += CityPopulationSystem.RaiseMilitia(capital, needed, 0.1f);
        foreach (Actor resident in capital.units.ToList())
        {
            if (raised >= needed) break;
            if (resident == null || resident.isRekt() || !resident.isAlive() || resident.isWarrior() ||
                !capital.checkCanMakeWarrior(resident)) continue;
            capital.makeWarrior(resident);
            if (resident.isWarrior()) raised++;
        }
        return raised;
    }

    private static void OrganizeRevolutionaryGarrison(City capital, Kingdom rebel)
    {
        if (capital == null || capital.isRekt() || capital.units == null) return;
        capital.checkArmyExistence();
        if (!capital.hasArmy()) EmpireCraftCityBehCheckArmy.CreateNewArmy(capital);
        Army army = capital.army;
        if (army != null && army._captain?.kingdom == rebel)
        {
            foreach (Actor warrior in capital.units.ToList().Where(actor => actor != null && actor.isAlive() &&
                         actor.isWarrior() && actor.kingdom == rebel && !actor.hasArmy()))
            {
                if (army.units.Count >= army._captain.warfare) break;
                warrior.setArmy(army);
            }
        }
    }

    public static bool IsRevolutionWar(War war) =>
        war != null && war.GetOrCreate().republic_revolution_empire_id > 0;

    public static bool HasActiveRevolutionWar(Empire empire) => empire?.CoreKingdom?.getWars()
        ?.Any(war => war != null && !war.hasEnded() && IsRevolutionWar(war)) == true;

    public static void ResolveRevolutionWar(War war, WarWinner winner)
    {
        if (!IsRevolutionWar(war)) return;
        WarExtension.WarExtraData snapshot = war.GetOrCreate();
        if (snapshot.republic_regional_coalition)
        {
            ResolveRegionalRepublicCoalition(war, winner, snapshot);
            return;
        }
        foreach (long kingdomId in snapshot.republic_revolution_allied_kingdom_ids ?? new List<long>())
        {
            Kingdom ally = World.world.kingdoms?.get(kingdomId);
            if (ally != null && !ally.isRekt()) ally.EndFactionRebelling();
        }
        Empire empire = ModClass.EMPIRE_MANAGER?.get(snapshot.republic_revolution_empire_id);
        if (empire?.CoreKingdom == null || empire.IsArchived()) return;
        FixedFaction party = PartySystem.GetParties(empire)
            .FirstOrDefault(candidate => candidate.GetID() == snapshot.republic_revolution_party_id);
        // 领袖按人认(纯净地图下党魁可以没有实体)：出任元首时才落成(见 InstallHead)；不在了的由起事一方的君主代
        PersonView leader = PartyPeople.Person(snapshot.republic_revolution_leader_id);
        if (!leader.Exists) leader = war.getMainAttacker().RulerPerson();
        Kingdom rebelKingdom = war.getMainAttacker();
        // 打成僵局、被强制停战：立宪收场或各据一方(见 RevolutionSystem.OnPeace)
        if (winner == WarWinner.Peace)
        {
            RevolutionSystem.OnPeace(empire, war, party, snapshot.republic_revolution_ideology,
                snapshot.republic_revolution_split_realm);
            return;
        }
        if (snapshot.republic_modern_revolution && IsRepublic(empire))
        {
            if (winner == WarWinner.Attackers && rebelKingdom != null && !rebelKingdom.isRekt())
            {
                if (snapshot.republic_revolution_split_realm)
                    empire.join(rebelKingdom, pForce: true, pLegitimacyTransfer: true);
                Actor head = ApplyModernRevolution(empire, party, snapshot.republic_revolution_ideology, leader);
                RevolutionSystem.OnVictory(empire, snapshot.republic_revolution_ideology, head ?? leader.Body, war);
                RegimeAgeingSystem.Refound(empire, "regime_refound_revolution_history", false);
                return;
            }
            if (winner == WarWinner.Defenders)
            {
                party?.BanFaction();
                Record(empire, string.Format(LM.Get("republic_revolution_failed_history"),
                    snapshot.republic_revolution_party_name, empire.GetEmpireName()), leader);
                RevolutionSystem.OnDefeat(empire, snapshot.republic_revolution_ideology);
            }
            return;
        }
        if (winner == WarWinner.Attackers && rebelKingdom != null && !rebelKingdom.isRekt())
        {
            // 废君要本人出面受处置：纯数据君主这时落成(见 KingdomRulerSummon)；共和既立他不再是君主，不并回，照常人去留
            Actor formerMonarch = KingdomRulerSummon.Take(empire, null, out _);
            List<PersonView> royalFamily = SnapshotImmediateRoyalFamily(formerMonarch);
            float revolutionaryGrievance = party == null ? RevolutionGrievance : GetCoreGrievance(empire, party);
            if (snapshot.republic_revolution_split_realm)
                empire.join(rebelKingdom, pForce: true, pLegitimacyTransfer: true);
            Actor head = Establish(empire, party, snapshot.republic_revolution_ideology, leader,
                OnePartyIdeologies.Contains(snapshot.republic_revolution_ideology),
                "republic_revolution_history") ?? leader.Body;
            ResolveRevolutionaryRoyalFate(empire, formerMonarch, royalFamily,
                snapshot.republic_revolution_ideology, revolutionaryGrievance, head);
            RevolutionSystem.OnVictory(empire, snapshot.republic_revolution_ideology, head, war);
            return;
        }
        if (winner == WarWinner.Defenders)
        {
            party?.BanFaction();
            Record(empire, string.Format(LM.Get("republic_revolution_failed_history"),
                snapshot.republic_revolution_party_name, empire.GetEmpireName()), leader);
            RevolutionSystem.OnDefeat(empire, snapshot.republic_revolution_ideology);
        }
    }

    // 旧党反扑(革命之后的激进期，见 RevolutionSystem.Aftermath)：保守民心最盛的一座外城举兵，要把旧秩序请回来。
    // 打赢了(攻下都城)：原是君主国的迎回旧主、复辟帝制，原是共和国的由举兵者主政、取缔革命党(见 ResolveCounterRevolution)
    public static bool StartCounterRevolution(Empire empire)
    {
        if (!IsRepublic(empire) || HasActiveRevolutionWar(empire) || empire.CoreKingdom == null) return false;
        City seat = empire.AllCities()
            .Where(city => city != null && !city.isRekt() && city.kingdom != null && city != city.kingdom.capital &&
                           RebellionSystem.CanAttempt(city.kingdom) && CityStabilitySystem.CanRise(city) &&
                           IdeologyPopulationSystem.GetCityShare(city, PartyIdeology.Conservatism) >= 0.3f)
            .OrderByDescending(city => IdeologyPopulationSystem.GetCityShare(city, PartyIdeology.Conservatism))
            .FirstOrDefault();
        if (seat == null) return false;
        Actor leader = EmpirePopulation.Enumerate(empire.kingdoms_hashset)
            .Where(actor => actor != null && !actor.isRekt() && actor.isAlive() && actor.isAdult() && !actor.IsRulerPerson() &&
                            actor.city == seat)
            .OrderByDescending(actor => actor.renown).FirstOrDefault();
        if (leader == null) return false;
        Kingdom origin = seat.kingdom;
        var cause = RebellionSystem.Capture(origin, seat, "rebellion_reason_counter_revolution");
        Kingdom rebel = seat.makeOwnKingdom(leader, pRebellion: true);
        if (rebel == null) return false;
        if (!rebel.StartLocalRebelling(EmpireWarType.地方叛乱))
        {
            RebellionStartupService.RollbackCitySplit(seat, origin, rebel);
            return false;
        }
        War war = World.world.diplomacy.startWar(rebel, empire.CoreKingdom, WarTypeLibrary.rebellion);
        if (war == null)
        {
            rebel.EndLocalRebelling();
            RebellionStartupService.RollbackCitySplit(seat, origin, rebel);
            return false;
        }
        war.SetEmpireWarType(EmpireWarType.地方叛乱);
        RebellionSystem.Record(rebel, war, cause);
        war.data.name = string.Format(LM.Get("counter_revolution_war_name"), seat.GetCityName());
        war.GetOrCreate().counter_revolution_empire_id = empire.id;
        Record(empire, string.Format(LM.Get("counter_revolution_started_history"), leader.getName(), seat.GetCityName(),
            empire.GetEmpireFullName()), leader);
        return true;
    }

    public static void ResolveCounterRevolution(War war, WarWinner winner)
    {
        long empireId = war?.GetOrCreate().counter_revolution_empire_id ?? -1L;
        if (empireId <= 0) return;
        Empire empire = ModClass.EMPIRE_MANAGER?.get(empireId);
        ConstitutionalEconomyState state = State(empire);
        if (state == null || empire.CoreKingdom == null || empire.IsArchived() || !IsRepublic(empire)) return;
        Kingdom rebel = war.getMainAttacker();
        if (winner != WarWinner.Attackers || rebel == null || rebel.isRekt())
        {
            if (winner == WarWinner.Defenders)
                Record(empire, string.Format(LM.Get("counter_revolution_failed_history"), empire.GetEmpireFullName()),
                    empire.EmperorPerson);
            return;
        }
        // 举兵者本人(要他登基或出任元首)：纯数据君主这时落成
        Actor chief = KingdomRulerSummon.Take(rebel, null, out _);
        empire.join(rebel, pForce: true, pLegitimacyTransfer: true);
        FixedFaction governing = PartySystem.GetGovernmentParty(empire);
        state.post_revolution_phase = 4;
        if (state.previous_regime >= 0)
        {
            // 原皇族有在世的成年人就迎回，否则举兵者自己登基
            Actor monarch = VirtualGenealogySystem.RealizeFirst(SpecificClanManager.Get(state.deposed_royal_clan_id)
                                    ?.all_valid_members.Where(identity => !RealisticAgeSystem.Overdue(identity)).OrderByDescending(identity => identity.age),
                                actor => !actor.isRekt() && actor.isAdult())
                            ?? chief;
            RestoreByStrongman(empire, monarch);
            Record(empire, string.Format(LM.Get("counter_revolution_restored_history"), chief?.getName() ?? LM.Get("label_none"),
                monarch?.getName() ?? LM.Get("label_none"), empire.GetEmpireFullName()), monarch);
            return;
        }
        if (governing != null && !governing.Ban) governing.BanFaction();
        if (IsOneParty(empire)) PartyBanSystem.Open(empire, "party_ban_reopened_core_history");
        if (chief != null && !chief.isRekt() && chief.isAlive()) empire.InstallHeadOfState(chief);
        state.last_parliament_election = -1d;
        RegimeAgeingSystem.Refound(empire, "regime_refound_revolution_history");
        Record(empire, string.Format(LM.Get("counter_revolution_won_history"), chief?.getName() ?? LM.Get("label_none"),
            empire.GetEmpireFullName()), chief);
    }

    // 现代革命胜利：革命党组建新政府——改以其理念立国、领袖出任元首；一党专政理念关闭党禁，
    // 其余理念重开选举；旧宪法作废，下次更新时颁布新宪法(第 N 部)。返回出任元首的实体(没装上为空)
    private static Actor ApplyModernRevolution(Empire empire, FixedFaction party, PartyIdeology ideology, PersonView leader)
    {
        ConstitutionalEconomyState state = State(empire);
        if (state == null) return null;
        string oldName = empire.GetEmpireFullName();
        if (IsOneParty(empire)) PartyBanSystem.Open(empire, "party_ban_reopened_revolution_history");
        state.republic_ideology = ideology;
        empire.CoreKingdom.GetOrCreate().ideology_country_suffix = PartySystem.PickCountrySuffix(empire, ideology);
        if (party != null && !party.Ban && OnePartyIdeologies.Contains(ideology))
            PartyBanSystem.Close(empire, party, null, "party_ban_one_party_history");
        else
            state.last_parliament_election = -1d;
        Actor head = InstallHead(empire, leader);
        state.constitution = null;
        EnsureIdeologyBureau(empire);
        Record(empire, string.Format(LM.Get("republic_modern_revolution_history"), party?.Name ?? "",
            PartySystem.GetIdeologyName(ideology), oldName, empire.GetEmpireFullName()), head != null ? PersonView.Of(head) : leader);
        return head;
    }

    private static void ResolveRegionalRepublicCoalition(War war, WarWinner winner,
        WarExtension.WarExtraData snapshot)
    {
        Empire origin = ModClass.EMPIRE_MANAGER?.get(snapshot.republic_revolution_empire_id);
        Kingdom leaderRealm = World.world.kingdoms?.get(snapshot.republic_regional_leader_kingdom_id) ??
                              war.getMainAttacker();
        List<Kingdom> coalition = new[] { leaderRealm }.Concat(
                (snapshot.republic_revolution_allied_kingdom_ids ?? new List<long>())
                .Select(id => World.world.kingdoms?.get(id)))
            .Where(kingdom => kingdom != null && !kingdom.isRekt()).Distinct().ToList();
        Alliance alliance = World.world.alliances?.get(snapshot.republic_regional_alliance_id);
        // 正统崩溃时的互保同盟打赢了：不另立国家，逼皇帝退位，各省回归，原帝国改行共和
        if (winner == WarWinner.Attackers && snapshot.republic_regional_forced_abdication && origin != null &&
            !origin.isRekt() && !origin.IsArchived() && origin.CoreKingdom != null && !origin.CoreKingdom.isRekt() &&
            !IsRepublic(origin))
        {
            foreach (Kingdom member in coalition)
            {
                member.EndFactionRebelling();
                origin.join(member, pForce: true, pLegitimacyTransfer: true);
            }
            FixedFaction party = PartySystem.GetParties(origin)
                .FirstOrDefault(candidate => candidate.GetID() == snapshot.republic_revolution_party_id);
            PersonView leader = LeaderOf(party);
            if (!leader.Exists) leader = PartyPeople.Person(snapshot.republic_revolution_leader_id);
            if (!leader.Exists) leader = leaderRealm.RulerPerson();
            Establish(origin, party, snapshot.republic_revolution_ideology, leader, false,
                "regional_republic_abdication_history");
            // 进入革命之后的激进期(以前同盟这一路不经过这里，打赢了也没有清洗、回摆)
            RevolutionSystem.OnVictory(origin, snapshot.republic_revolution_ideology, leader.Body, war);
        }
        // 各省陆续独立(见 ProvincialCollapseSystem)：议和收场、三省以上的，联合建立共和国
        else if ((winner == WarWinner.Attackers ||
                  snapshot.republic_provincial && winner == WarWinner.Peace && coalition.Count >= 3) &&
                 leaderRealm != null && (leaderRealm.HasMainTitle() || snapshot.republic_provincial))
        {
            foreach (Kingdom member in coalition)
            {
                member.EndFactionRebelling();
                member.SetRegimeType(RegimeType.Modern);
                member.LoadRegime();
                member.SystemChange();
            }
            // 禁止帝国：各省只各自独立改行近代政体，不联合另建(用户 2026-12-08 "世界法则不生效")
            Empire republic = EmpireCraftWorldLawLibrary.empirecraft_law_ban_empire.isEnabled() ? null
                : ModClass.EMPIRE_MANAGER?.NewEmpire(leaderRealm, allowCultureRival: true, suppressFoundingLog: true);
            if (republic != null)
            {
                foreach (Kingdom member in coalition.Where(member => member != leaderRealm))
                    republic.join(member, pForce: true, pLegitimacyTransfer: true);
                RepublicSystem.SyncWithRegime(republic, foundingIdeology: snapshot.republic_revolution_ideology);
                if (republic.data?.constitutional_economy != null)
                    republic.data.constitutional_economy.revolutionary_government = true;
                EmpireCraftKingdomBehCheckKingdomType.SyncKingdomStatus(leaderRealm);
                string text = string.Format(LM.Get("regional_republic_victory_history"),
                    republic.GetEmpireFullName(), origin?.GetEmpireFullName() ?? LM.Get("label_none"));
                republic.RecordHistory(directContent: text, actorId: leaderRealm.RulerPerson().Id,
                    kingdomId: leaderRealm.id);
                TranslateHelper.LogEventMessage(text, leaderRealm);
            }
            if (origin != null && !origin.IsArchived()) RevolutionSystem.OnBreakaway(origin);
        }
        else if (origin != null && !origin.IsArchived())
        {
            foreach (Kingdom member in coalition)
            {
                member.EndFactionRebelling();
                origin.join(member, pForce: true, pLegitimacyTransfer: true);
            }
            FixedFaction party = PartySystem.GetParties(origin)
                .FirstOrDefault(candidate => candidate.GetID() == snapshot.republic_revolution_party_id);
            party?.BanFaction();
            string text = string.Format(LM.Get("regional_republic_failed_history"),
                snapshot.republic_revolution_party_name, origin.GetEmpireFullName());
            Record(origin, text, PartyPeople.Person(snapshot.republic_revolution_leader_id));
            // 余党转入地下(以前同盟兵败不经过这里，形势、组织原样留着)
            RevolutionSystem.OnDefeat(origin, snapshot.republic_revolution_ideology);
        }
        if (alliance != null && alliance.isAlive()) World.world.alliances.dissolveAlliance(alliance);
    }

    // 王室近亲(革命后处置的名单)：君主、配偶、子女。子女是虚拟族人的(纯净地图下多是这样)按族谱一起算、不落成——
    // 以前为此把虚拟子女全部落成留在地图上(以前更早只数地图上的，王室子女全都漏掉、族谱上照旧是王子公主)；
    // 王室一并处决时虚拟族人按族谱处死(见 ExecuteRevolutionaryVictim)
    private static List<PersonView> SnapshotImmediateRoyalFamily(Actor monarch)
    {
        var family = new List<PersonView>();
        if (monarch == null || monarch.isRekt()) return family;
        var seenBodies = new HashSet<long>();
        var seenPeople = new HashSet<long>();
        void Add(PersonView person)
        {
            if (!person.Alive) return;
            if (person.Identity != null && !seenPeople.Add(person.Identity.id)) return;
            if (person.Body != null && !seenBodies.Add(person.Body.id)) return;
            family.Add(person);
        }
        foreach (Actor actor in new[] { monarch, monarch.lover }.Concat(monarch.getChildren() ?? Enumerable.Empty<Actor>()))
            if (actor != null && !actor.isRekt() && actor.isAlive()) Add(PersonView.Of(actor));
        foreach (PersonalClanIdentity child in KinRoster.Children(monarch).Where(KinRoster.Virtual)) Add(PersonView.Of(child));
        return family;
    }

    // 名单记下以后人还在不在世(有实体的看实体，虚拟族人看族谱)
    private static PersonView Current(PersonView person) =>
        person.Body != null ? PersonView.Of(person.Body) : person.Identity != null ? PersonView.Of(person.Identity) : default;

    private static void ResolveRevolutionaryRoyalFate(Empire republic, Actor formerMonarch,
        List<PersonView> royalFamily, PartyIdeology ideology, float grievance, Actor revolutionaryLeader)
    {
        if (republic?.CoreKingdom == null || formerMonarch == null || formerMonarch.isRekt() ||
            !formerMonarch.isAlive()) return;
        float anger = Mathf.Clamp01((grievance - RevolutionGrievance) / 50f);
        float executeChance = ideology switch
        {
            PartyIdeology.Anarchism => 0.55f,
            PartyIdeology.Communism => 0.52f,
            PartyIdeology.Fascism => 0.45f,
            PartyIdeology.Authoritarianism => 0.35f,
            PartyIdeology.Socialism => 0.28f,
            PartyIdeology.SocialDemocracy => 0.16f,
            PartyIdeology.SocialLiberalism => 0.18f,
            PartyIdeology.ConservativeLiberalism => 0.15f,
            PartyIdeology.Libertarianism => 0.14f,
            _ => 0.10f
        } + anger * 0.20f;
        float familyChance = ideology switch
        {
            PartyIdeology.Communism => 0.24f,
            PartyIdeology.Anarchism => 0.20f,
            PartyIdeology.Fascism => 0.16f,
            PartyIdeology.Authoritarianism => 0.10f,
            PartyIdeology.Socialism => 0.06f,
            _ => 0f
        } + anger * 0.10f;

        if (royalFamily.Count > 1 && UnityEngine.Random.value < familyChance)
        {
            List<PersonView> victims = royalFamily.Select(Current)
                .Where(person => person.Alive && (person.Body == null || person.Body != revolutionaryLeader)).ToList();
            if (victims.Count == 0) return;
            string text = string.Format(LM.Get("republic_royal_family_executed_history"),
                formerMonarch.getName(), victims.Count, republic.GetEmpireFullName(),
                PartySystem.GetIdeologyName(ideology));
            RecordRevolutionaryFate(republic, text, formerMonarch);
            foreach (PersonView victim in victims) ExecuteRevolutionaryVictim(victim, text, revolutionaryLeader);
            return;
        }
        if (UnityEngine.Random.value >= executeChance)
        {
            // 没被处决的：温和一路多半放逐出境，激进一路软禁看管(以前只记处决，其余什么也没发生)
            bool exile = UnityEngine.Random.value < ideology switch
            {
                PartyIdeology.Communism or PartyIdeology.Anarchism or PartyIdeology.Fascism => 0.3f,
                PartyIdeology.Socialism or PartyIdeology.Authoritarianism => 0.5f,
                _ => 0.75f
            };
            Kingdom refuge = exile ? Refuge(republic) : null;
            string fate = refuge != null
                ? string.Format(LM.Get("republic_monarch_exiled_history"), formerMonarch.getName(), republic.GetEmpireFullName(),
                    refuge.GetKingdomFullName())
                : string.Format(LM.Get("republic_monarch_confined_history"), formerMonarch.getName(), republic.GetEmpireFullName());
            RecordRevolutionaryFate(republic, fate, formerMonarch);
            ConstitutionalEconomyState fallen = State(republic);
            if (fallen != null && refuge != null)
            {
                fallen.exiled_monarch_id = formerMonarch.id;
                fallen.exiled_monarch_refuge = refuge.id;
            }
            return;
        }
        string execution = string.Format(LM.Get("republic_monarch_executed_history"),
            formerMonarch.getName(), republic.GetEmpireFullName(), PartySystem.GetIdeologyName(ideology));
        RecordRevolutionaryFate(republic, execution, formerMonarch);
        ExecuteRevolutionaryVictim(PersonView.Of(formerMonarch), execution, revolutionaryLeader);
    }

    // 流亡去处：邻近的君主国里最大的一个
    private static Kingdom Refuge(Empire republic) => World.world.kingdoms.list
        .Where(kingdom => kingdom?.data != null && !kingdom.isRekt() && !kingdom.wild && kingdom.GetEmpire() != republic &&
                          RegimeManager.IsMonarchy(kingdom.GetRegime()?.type) && (kingdom.cities?.Count ?? 0) > 0 &&
                          (kingdom.GetEmpire() == null || !IsRepublic(kingdom.GetEmpire())))
        .OrderByDescending(kingdom => republic.IsNeighbourWith(kingdom) ? 1 : 0)
        .ThenByDescending(kingdom => kingdom.cities.Count).FirstOrDefault();

    private static void RecordRevolutionaryFate(Empire republic, string history, Actor subject)
    {
        republic.RecordHistory(directContent: history, actorId: subject?.id ?? -1L,
            kingdomId: republic.CoreKingdom?.id ?? -1L);
        TranslateHelper.LogEventMessage(history, republic.CoreKingdom);
    }

    private static void ExecuteRevolutionaryVictim(PersonView person, string history, Actor revolutionaryLeader)
    {
        // 没有实体的王室子女按族谱处死(不落成)：死因、下手的人照记
        if (person.Body == null)
        {
            if (!KinRoster.Virtual(person.Identity)) return;
            person.Note(history, "revolution_execution", revolutionaryLeader?.id ?? -1L);
            VirtualGenealogySystem.Kill(person.Identity, LM.Get("death_cause_revolution"), killer: PersonView.Of(revolutionaryLeader),
                executed: true);
            return;
        }
        Actor victim = person.Body;
        if (victim.isRekt() || !victim.isAlive()) return;
        victim.RecordPersonalHistory(history, "revolution_execution", revolutionaryLeader?.id ?? -1L);
        BiographySystem.NoteDeath(victim, LM.Get("death_cause_revolution"), revolutionaryLeader, executed: true);
        victim.addTrait("death_mark");
        victim.ChangeDeathRate(1f);
        victim.setHealth(0);
    }

    // 皇室绝嗣是宪制下的必然改制，不受废除君主制科技、党派议席或军方支持门槛限制。
    public static bool ForceRepublicAfterDynastyExtinction(Empire empire)
    {
        if (!ConstitutionalSuccessionSystem.IsProtected(empire) ||
            ConstitutionalSuccessionSystem.HasLivingDynasty(empire) || World.world == null) return false;
        if (empire.EmperorPerson.Alive) return false;
        // 时代锁在工业时代以前的不改共和(调用处另立新君，见 ConstitutionalSuccessionSystem.TryHandleVacancy)
        if (TechnologySystem.EraLockBlocksModern) return false;
        PersonView leader = ParliamentSystem.GetHeadOfGovernmentPerson(empire);
        FixedFaction party = leader.Exists ? FactionPeople.FactionOf(leader) : null;
        if (party?.IsParty != true)
            party = PartySystem.GetParties(empire).OrderByDescending(candidate => candidate.CentralRatio).FirstOrDefault();
        if (!leader.Exists) leader = LeaderOf(party);
        if (!leader.Exists)
            leader = PersonView.Of(empire.CoreKingdom.units?.Where(actor => actor != null && !actor.isRekt() &&
                    actor.isAlive() && actor.isAdult() && actor.isUnitFitToRule())
                .OrderByDescending(actor => actor.GetIdentity()?.TotalPerformance ?? 0d)
                .ThenByDescending(actor => actor.stewardship).ThenByDescending(actor => actor.renown).FirstOrDefault());
        PartyIdeology ideology = party?.Ideology ?? IdeologyFamilies.StateIdeology(empire);
        Establish(empire, party, ideology, leader, false, "constitutional_dynasty_extinct_history");
        ConstitutionalEconomyState state = State(empire);
        state.constitutional_monarchy = false;
        state.constitutional_reform_active = false;
        state.constitutional_reform_stage = 0;
        state.constitutional_reform_progress = 0f;
        ConstitutionSystem.Update(empire, state);
        EnsureHeadOfState(empire);
        return IsRepublic(empire);
    }

    private static void Establish(Empire empire, FixedFaction party, bool oneParty, string historyKey) =>
        Establish(empire, party, party.Ideology, LeaderOf(party), oneParty, historyKey);

    // 建立共和：领袖按人认，出任元首时才落成(见 InstallHead)。返回出任元首的实体(没装上为空)
    private static Actor Establish(Empire empire, FixedFaction party, PartyIdeology ideology, PersonView leader,
        bool oneParty, string historyKey)
    {
        ConstitutionalEconomyState state = State(empire);
        if (state == null) return null;
        string formerEmperor = RulerPersonText.NameOr(empire.EmperorPerson, LM.Get("label_none"));
        state.previous_regime = (int)empire.CoreKingdom.GetRegime().type;
        state.deposed_royal_clan_id = empire.data.empire_specific_clan;
        state.is_republic = true;
        state.republic_ideology = ideology;
        state.republic_since = World.world.getCurWorldTime();
        ChooseCalendar(state);
        state.one_party_id = "";
        // 来路(用户 2026-12-20 政制)：革命、逼宫、各省联合起来的是革命政府，其余和平转型的是临时政府
        state.republic_origin = historyKey is "republic_revolution_history" or "republic_coup_history" or
            "regional_republic_abdication_history" or "republic_liberation_history" or "republic_capital_uprising_history" ? 1 : 2;
        state.junta_member_ids?.Clear();
        BeginTransition(state);

        TransitionRegime(empire, RegimeType.Modern);
        // 现代政体不设地主阶层：土地收归国有，私有土地市场关闭，地主不复存在
        Record(empire, string.Format(LM.Get("republic_land_nationalized_history"), empire.GetEmpireFullName()), leader);
        empire.CoreKingdom.RemoveHeir();
        empire.CoreKingdom.GetOrCreate().is_need_to_choose_heir = false;
        empire.CoreKingdom.GetOrCreate().ideology_country_suffix = PartySystem.PickCountrySuffix(empire, ideology);
        if (oneParty && party != null) ApplyFoundingPartyRule(empire);
        Actor head = InstallHead(empire, leader);
        if (head != null) leader = PersonView.Of(head);
        empire.data.year_name = "";

        EnsureIdeologyBureau(empire);
        IdeologySpreadSystem.SetStateIdeology(InstitutionSystem.GetPrimaryCulture(empire), ideology, empire);
        EmpireCraftKingdomBehCheckKingdomType.SyncKingdomStatus(empire.CoreKingdom);
        Record(empire, string.Format(LM.Get(historyKey), formerEmperor, party?.Name ?? "",
            PartySystem.GetIdeologyName(ideology), empire.GetEmpireFullName()), leader);
        Record(empire, LM.Get("republic_provisional_government_history"), leader);
        RecordCalendarChoice(empire);
        TributaryAbolitionService.OnMonarchyAbolished(empire);
        return head;
    }

    private static void BeginTransition(ConstitutionalEconomyState state)
    {
        state.republic_transition_stage = 1;
        state.republic_transition_started = World.world.getCurWorldTime();
        state.republic_first_election_pending = true;
        ParliamentSystem.Dissolve(state);
    }

    public static void UpdateTransition(Empire empire)
    {
        if (!IsTransitioning(empire)) return;
        ConstitutionalEconomyState state = State(empire);
        if (state.republic_transition_started < 0)
            state.republic_transition_started = World.world.getCurWorldTime();
        int years = Date.getYearsSince(state.republic_transition_started);
        if (years >= FirstElectionAfterYears)
        {
            state.republic_transition_stage = 0;
            Record(empire, LM.Get("republic_constitution_adopted_history"), empire.EmperorPerson);
        }
        else if (years >= DraftingStartsAfterYears && state.republic_transition_stage == 1)
        {
            state.republic_transition_stage = 2;
            Record(empire, LM.Get("republic_constitution_drafting_history"), empire.EmperorPerson);
        }
    }

    public static void OnFirstRepublicElection(Empire empire)
    {
        ConstitutionalEconomyState state = State(empire);
        if (state?.republic_first_election_pending != true || IsTransitioning(empire) ||
            state.parliament_seats?.Count == 0) return;
        state.republic_first_election_pending = false;
        Record(empire, LM.Get("republic_first_election_history"), ParliamentSystem.GetPrimeMinisterPerson(empire));
    }

    #endregion

    #region 复辟帝制

    public static bool CanRestore(Empire empire, FixedFaction party)
    {
        if (!IsRepublic(empire) || party == null || !party.IsParty || party.Ban ||
            party.Ideology != PartyIdeology.Conservatism) return false;
        // 本文化已废除君主制(文化制度里的"废除君主制")：帝制不可能再复辟
        if (InstitutionSystem.GetFeature(InstitutionSystem.GetPrimaryCulture(empire), FeatureAbolishMonarchy) > 0f)
            return false;
        ConstitutionalEconomyState state = State(empire);
        int total = state?.parliament_seats?.Count ?? 0;
        return total > 0 && CanCoup(empire, party) &&
               ParliamentSystem.IsGoverningFaction(empire, party.GetID()) &&
               state.parliament_seats.Count(seat => seat.faction_id == party.GetID()) * 2 > total;
    }

    // 复辟回到哪种君主政体：记下的前一个君主政体；没记(联军建立的共和等)就取本文化制度树上已施行的最晚的君主政体，
    // 再不行取文化配置的默认政体，最后才是封建(以前一律落到封建，华夏复辟成了封建)
    private static RegimeType PreviousMonarchy(Empire empire, ConstitutionalEconomyState state)
    {
        if (state.previous_regime >= 0) return (RegimeType)state.previous_regime;
        return InstitutionSystem.TryResolveMonarchyRegime(InstitutionSystem.GetPrimaryCulture(empire), out RegimeType regime)
            ? regime
            : RegimeType.Feudalism;
    }

    public static void Restore(Empire empire, FixedFaction party)
    {
        if (!CanRestore(empire, party)) return;
        ConstitutionalEconomyState state = State(empire);
        RegimeType previous = PreviousMonarchy(empire, state);
        state.is_republic = false;
        state.republic_calendar_mode = 0;
        state.one_party_id = "";
        state.republic_transition_stage = 0;
        state.republic_first_election_pending = false;
        empire.CoreKingdom.GetOrCreate().ideology_country_suffix = "";
        TransitionRegime(empire, previous);
        empire.data.has_year_name = empire.CoreKingdom.GetRegime()?.HasEraName() == true && RealmNamingSystem.UsesCourtNames(empire);
        // 原皇族有能继承的在世者就迎回，否则由执政的保守党领袖登基
        Actor monarch = VirtualGenealogySystem.RealizeFirst(SpecificClanManager.Get(state.deposed_royal_clan_id)
                                ?.all_valid_members.Where(identity => !RealisticAgeSystem.Overdue(identity)).OrderByDescending(identity => identity.age),
                            actor => !actor.isRekt() && actor.isAdult());
        bool fresh = false;
        if (monarch == null)
            monarch = PartyPeople.Embody(LeaderOf(party), actor => actor?.data != null && !actor.isRekt() && actor.isAlive(),
                out fresh, empire.CoreKingdom.capital);
        if (monarch != null)
        {
            if (KingdomRulers.IsRulerOf(PersonView.Of(monarch), empire.CoreKingdom))
            {
                empire.EmperorLeft();
                empire.NewEmperor(monarch, isNew: true);
            }
            else if (!empire.InstallHeadOfState(monarch) && fresh)
            {
                PartyPeople.Release(monarch, true);
                monarch = null;
            }
        }
        EnsureIdeologyBureau(empire);
        EmpireCraftKingdomBehCheckKingdomType.SyncKingdomStatus(empire.CoreKingdom);
        Record(empire, string.Format(LM.Get("republic_restoration_history"), party.Name,
            monarch?.getName() ?? LM.Get("label_none"), empire.GetEmpireFullName()), monarch);
    }

    // 强人复辟成功(见 RestorationSystem)：称帝的元首本人登基，共和国改回君主制。
    // 调用前文化里的"废除君主制"已撤销(InstitutionSystem.RevokeAbolishMonarchy)
    public static void RestoreByStrongman(Empire empire, Actor monarch)
    {
        ConstitutionalEconomyState state = State(empire);
        if (state == null || !IsRepublic(empire)) return;
        RegimeType previous = PreviousMonarchy(empire, state);
        state.is_republic = false;
        state.republic_calendar_mode = 0;
        state.one_party_id = "";
        state.republic_transition_stage = 0;
        state.republic_first_election_pending = false;
        empire.CoreKingdom.GetOrCreate().ideology_country_suffix = "";
        TransitionRegime(empire, previous);
        empire.data.has_year_name = empire.CoreKingdom.GetRegime()?.HasEraName() == true && RealmNamingSystem.UsesCourtNames(empire);
        if (monarch != null && !monarch.isRekt())
        {
            if (KingdomRulers.IsRulerOf(PersonView.Of(monarch), empire.CoreKingdom))
            {
                empire.EmperorLeft();
                empire.NewEmperor(monarch, isNew: true);
            }
            else empire.InstallHeadOfState(monarch);
        }
        EnsureIdeologyBureau(empire);
        EmpireCraftKingdomBehCheckKingdomType.SyncKingdomStatus(empire.CoreKingdom);
    }

    #endregion

    #region 元首更替

    // 共和国元首：总统制下每届大选后由执政党领袖(总理)出任；议会制下为议会选出的虚位元首(见 IsParliamentaryRepublic)；
    // 一党制下为执政党领袖，领袖换人即换。afterElection：刚举行完大选(议会制据此改选元首)
    public static void UpdateHeadOfState(Empire empire, bool afterElection = false)
    {
        if (!IsRepublic(empire) || IsTransitioning(empire) ||
            State(empire)?.republic_first_election_pending == true) return;
        // 军管：主席即元首(见 JuntaSystem)
        if (JuntaSystem.Active(empire))
        {
            PersonView chair = JuntaSystem.Chair(empire);
            if (chair.Alive && (!empire.HasEmperorPerson() || empire.EmperorPerson.Id != chair.Id)) InstallHead(empire, chair);
            return;
        }
        if (IsParliamentaryRepublic(empire) && UpdateCeremonialHead(empire, afterElection)) return;
        // 半总统制：总统任期内不随总理更替，大选后或出缺才换——倒阁后总理换了党就是共治(见 GovernmentForm.Cohabitation)
        if (!afterElection && GovernmentForm.IsSemiPresidential(empire) && empire.EmperorPerson.Alive &&
            (empire.EmperorPerson.Body == null || empire.EmperorPerson.Body.kingdom?.GetEmpire() == empire)) return;
        // 党魁、首相按人认(纯净地图下多半没有实体)：出任元首时才落成(见 InstallHead)
        PersonView head = IsOneParty(empire)
            ? LeaderOf(PartySystem.GetParties(empire).FirstOrDefault(party => party.GetID() == State(empire).one_party_id))
            : ParliamentSystem.GetPrimeMinisterPerson(empire);
        if (!head.Exists) head = LeaderOf(empire.CoreKingdom.GetRegime()?.GetDominateFaction());
        if (head.Exists && !FactionPeople.Living(head)) head = default;
        // 总理、党魁、主导派系都没有合适人选时元首不能一直空着(没有元首的国家不会宣战、结盟，正统也上不去)：
        // 先找任一政党领袖，再从核心国里挑威望最高、适合执政的成年人代理
        // 空位按人判(君主改纯数据后原版 king 恒为空，不能再拿它当空位)
        bool vacant = !empire.EmperorPerson.Alive;
        if (!head.Exists && vacant)
        {
            head = PartySystem.GetParties(empire).Select(LeaderOf).FirstOrDefault(leader => leader.Exists && FactionPeople.Living(leader));
            if (!head.Exists)
                head = PersonView.Of(empire.CoreKingdom.units?.Where(actor => actor != null && !actor.isRekt() && actor.isAlive() &&
                                                                              actor.isAdult() && actor.isUnitFitToRule())
                    .OrderByDescending(actor => actor.renown).FirstOrDefault());
        }
        if (!head.Exists || head.Body != null && head.Body.isRekt() ||
            empire.HasEmperorPerson() && head.Id == empire.EmperorPerson.Id) return;
        string previous = RulerPersonText.NameOr(empire.EmperorPerson, LM.Get("label_none"));
        Actor installed = InstallHead(empire, head);
        if (installed == null) return;
        Record(empire, HeadOfStateHistory(empire, installed, previous), installed);
    }

    #endregion

    // 议会制的虚位元首：在任者仍然合格(在世、身在本国、不是总理)且不是刚大选完就留任；
    // 否则由议会从执政联盟里选总理以外威望最高、未做满任期的人。返回是否已处理(没选出人时交回总统制逻辑兜底)
    private static bool UpdateCeremonialHead(Empire empire, bool afterElection)
    {
        ConstitutionalEconomyState state = State(empire);
        PersonView primeMinister = ParliamentSystem.GetPrimeMinisterPerson(empire);
        long primeMinisterId = primeMinister.Exists ? primeMinister.Id : -1L;
        // 在任元首按人认(纯数据元首没有实体，身在本国不用再验)
        PersonView current = empire.EmperorPerson;
        bool currentValid = current.Alive && current.Adult &&
                            (current.Body == null || current.Body.kingdom?.GetEmpire() == empire) && current.Id != primeMinisterId;
        int limit = ConstitutionSystem.GetClauses(empire)?.max_terms ?? 0;
        state.head_terms ??= new Dictionary<long, int>();
        bool TermLimited(long id) => limit > 0 && state.head_terms.TryGetValue(id, out int served) && served >= limit;
        if (currentValid && !afterElection) return true;
        if (currentValid && afterElection && !TermLimited(current.Id))
        {
            // 议会连选连任
            state.head_terms[current.Id] = (state.head_terms.TryGetValue(current.Id, out int kept) ? kept : 0) + 1;
            return true;
        }
        var coalition = new HashSet<string>(ParliamentSystem.GetCoalitionIds(empire));
        IEnumerable<FixedFaction> parties = PartySystem.GetParties(empire);
        // 党员按人认(纯净地图下没有实体的也在内)，选中了出任时才落成(见 InstallHead)
        PersonView pick = parties.Where(party => coalition.Contains(party.GetID()))
                         .Concat(parties.Where(party => !coalition.Contains(party.GetID())))
                         .SelectMany(PartyPeople.LivingMembers)
                         .Where(person => person.Adult && FactionPeople.EmpireOf(person) == empire && person.Id != primeMinisterId &&
                                          (person.Body == null || !person.Body.isRekt() && person.Body.isAlive() &&
                                              !person.Body.IsWarMachine()) &&
                                          !TermLimited(person.Id))
                         .OrderByDescending(person => coalition.Contains(FactionPeople.FactionOf(person)?.GetID() ?? "") ? 1 : 0)
                         .ThenByDescending(person => person.Renown)
                         .FirstOrDefault();
        if (!pick.Exists) return currentValid;
        string previous = RulerPersonText.NameOr(current, LM.Get("label_none"));
        Actor head = InstallHead(empire, pick);
        if (head == null) return currentValid;
        state.head_terms[head.id] = (state.head_terms.TryGetValue(head.id, out int served) ? served : 0) + 1;
        Record(empire, string.Format(LM.Get("republic_ceremonial_head_history"), head.getName(), previous,
            GetHeadOfStateTitle(empire), head.GetFaction()?.Name ?? ""), head);
        return true;
    }

    #region 理念政体机构(只作用于本帝国，不随文化同步)

    private sealed class IdeologyBureau
    {
        public List<BureauSetting> cores = new();
        public List<BureauSetting> division = new();
    }

    private static Dictionary<string, IdeologyBureau> _bureaus;

    private static Dictionary<string, IdeologyBureau> Bureaus
    {
        get
        {
            if (_bureaus != null) return _bureaus;
            _bureaus = new Dictionary<string, IdeologyBureau>();
            try
            {
                string path = global::System.IO.Path.Combine(ModClass._declare.FolderPath, "IdeologyBureaus.json");
                if (global::System.IO.File.Exists(path))
                    _bureaus = Newtonsoft.Json.JsonConvert.DeserializeObject<Dictionary<string, IdeologyBureau>>(
                        global::System.IO.File.ReadAllText(path)) ?? _bureaus;
            }
            catch (Exception exception)
            {
                NeoModLoader.services.LogService.LogError($"读取 IdeologyBureaus.json 失败: {exception}");
            }
            return _bureaus;
        }
    }

    // 共和国核心国的中央机构按执政理念成套；其他情况返回 null(用政体默认机构)
    public static BureauConfig GetBureauOverride(Kingdom kingdom, BureauConfig fallback)
    {
        Empire empire = kingdom?.GetEmpire();
        if (empire == null || empire.CoreKingdom != kingdom || !IsRepublic(empire)) return null;
        if (!Bureaus.TryGetValue(BureauIdeology(empire).ToString(), out IdeologyBureau bureau) ||
            bureau?.cores == null || bureau.division == null) return null;
        return new BureauConfig
        {
            cores = bureau.cores,
            division = bureau.division,
            harems = new List<BureauSetting>(),
            kingdoms = fallback?.kingdoms,
            cities = fallback?.cities,
            armies = fallback?.armies
        };
    }

    // 中央机构跟执政党的理念走(用户 2026-11-10 "政党机制也完善下"，问答选"一并修")：以前一直按建国时的理念，换了执政党也不改组。
    // 有议会的，新政府上台满一年才改组(频繁倒阁时不反复改)；没有执政党就按建国理念
    public static PartyIdeology BureauIdeology(Empire empire)
    {
        ConstitutionalEconomyState state = State(empire);
        FixedFaction governing = PartySystem.GetGovernmentParty(empire);
        if (state == null || governing == null) return state?.republic_ideology ?? PartyIdeology.Centrism;
        bool settled = !ParliamentSystem.HasParliament(empire) || state.government_formed_at < 0d ||
                       Date.getYearsSince(state.government_formed_at) >= 1;
        if (settled) return governing.Ideology;
        return Enum.TryParse(state.bureau_ideology, out PartyIdeology current) ? current : state.republic_ideology;
    }

    // 执政理念变了(改制共和、换了执政党、复辟……)就把中央机构重建一次
    public static void EnsureIdeologyBureau(Empire empire)
    {
        ConstitutionalEconomyState state = State(empire);
        if (state == null || empire.CoreKingdom == null || empire.CoreKingdom.GetRegime()?.bureau_config == null) return;
        string wanted = IsRepublic(empire) ? BureauIdeology(empire).ToString() : "";
        if ((state.bureau_ideology ?? "") == wanted) return;
        state.bureau_ideology = wanted;
        empire.data.centerOffice ??= new CenterOffice();
        empire.data.centerOffice.Init(empire.CoreKingdom);
    }

    #endregion

    #region 与实际政体同步(玩家可随时在政体窗口切换国家制度)

    // 共和标记跟着实际政体走：切到现代共和政体就算改行共和(召开议会，理念取第一大党的，没有政党取本文化
    // 主导理念，再没有就是中间派)；切回任何君主政体就恢复君主制。君主制期间记下最近的君主政体，复辟时回到它。
    // manual = 玩家在政体窗口手动切换。只有手动切换(或复辟帝制)才算真的恢复君主制；
    // 其他代码路径把共和国的政体改回君主制，一律视为误改，直接改回现代共和政体。
    public static void SyncWithRegime(Empire empire, bool manual = false,
        PartyIdeology? foundingIdeology = null)
    {
        ConstitutionalEconomyState state = State(empire);
        RegimeType? current = empire?.CoreKingdom?.GetRegime()?.type;
        if (state == null || current == null || World.world == null) return;
        if (RegimeManager.IsMonarchy(current))
        {
            if (!state.is_republic)
            {
                state.previous_regime = (int)current.Value;
                return;
            }
            if (!manual)
            {
                // 改回失败(配置问题等)就放弃这次改制，别每次更新都重试刷一遍错误
                try
                {
                    TransitionRegime(empire, RegimeType.Modern);
                    return;
                }
                catch (Exception exception)
                {
                    NeoModLoader.services.LogService.LogError($"共和国政体恢复失败，改为君主制: {exception}");
                }
            }
            state.previous_regime = (int)current.Value;
            state.is_republic = false;
            state.republic_calendar_mode = 0;
            state.one_party_id = "";
            state.republic_transition_stage = 0;
            state.republic_first_election_pending = false;
            empire.CoreKingdom.GetOrCreate().ideology_country_suffix = "";
            empire.data.empire_type_key = "";
            empire.data.has_year_name = empire.CoreKingdom.GetRegime()?.HasEraName() == true && RealmNamingSystem.UsesCourtNames(empire);
            // 即位登记只收实体：没有实体的皇帝(见 KingdomRulers)请本人出面重新登记，办完并回
            bool freshMonarch = false;
            Actor monarch = empire.EmperorBody ?? KingdomRulerSummon.Take(empire, null, out freshMonarch);
            if (monarch != null && !monarch.isRekt())
            {
                empire.EmperorLeft();
                empire.NewEmperor(monarch, isNew: true);
                KingdomRulerSummon.Release(monarch, freshMonarch);
            }
            Record(empire, string.Format(LM.Get("republic_manual_monarchy_history"), empire.GetEmpireFullName()), null);
            return;
        }
        if (state.is_republic || current != RegimeType.Modern) return;
        FixedFaction largest = PartySystem.GetParties(empire).OrderByDescending(party => party.CentralRatio).FirstOrDefault();
        PartyIdeology ideology = foundingIdeology ?? largest?.Ideology ??
            (IdeologySpreadSystem.TryGetStateIdeology(InstitutionSystem.GetPrimaryCulture(empire), out PartyIdeology stateIdeology)
                ? stateIdeology : PartyIdeology.Centrism);
        state.is_republic = true;
        state.republic_ideology = ideology;
        state.republic_since = World.world.getCurWorldTime();
        ChooseCalendar(state);
        state.one_party_id = "";
        state.deposed_royal_clan_id = empire.data.empire_specific_clan;
        BeginTransition(state);
        if (largest != null || foundingIdeology.HasValue)
            empire.CoreKingdom.GetOrCreate().ideology_country_suffix = PartySystem.PickCountrySuffix(empire, ideology);
        empire.data.empire_type_key = "";
        empire.data.year_name = "";
        IdeologySpreadSystem.SetStateIdeology(InstitutionSystem.GetPrimaryCulture(empire), ideology, empire);
        Record(empire, string.Format(LM.Get("republic_manual_republic_history"), empire.GetEmpireFullName()), null);
        RecordCalendarChoice(empire);
        TributaryAbolitionService.OnMonarchyAbolished(empire);
    }

    // 立国即一党专政的理念(社会主义、共产主义、法西斯……)
    public static bool FoundsOneParty(PartyIdeology ideology) => OnePartyIdeologies.Contains(ideology);

    // 社会主义一党制的统一战线里能留下的友党
    public static bool UnitedFrontAlly(PartyIdeology ruling, PartyIdeology ally) => IdeologyFamilies.IsSocialist(ruling) &&
        ally is PartyIdeology.Centrism or PartyIdeology.Socialism or PartyIdeology.Communism;

    public static void ApplyFoundingPartyRule(Empire empire)
    {
        ConstitutionalEconomyState state = State(empire);
        if (state?.is_republic != true || !OnePartyIdeologies.Contains(state.republic_ideology) ||
            !string.IsNullOrWhiteSpace(state.one_party_id)) return;
        FixedFaction ruling = PartySystem.GetParties(empire)
            .FirstOrDefault(party => party.Ideology == state.republic_ideology);
        if (ruling == null) return;
        List<FixedFaction> allies = PartySystem.GetParties(empire)
            .Where(party => party != ruling && UnitedFrontAlly(ruling.Ideology, party.Ideology)).ToList();
        PartyBanSystem.Close(empire, ruling, allies, "party_ban_founding_history");
    }

    // 换政体会从模板重建政体(派系表被重置)：有政党时把政党和中央占比原样搬到新政体上
    public static void CarryPartiesAcrossRegimeChange(Kingdom core, Action change)
    {
        List<FixedFaction> factions = core?.GetRegime()?.GetPlayerFactions()?.ToList() ?? new List<FixedFaction>();
        bool hasParties = factions.Any(faction => faction != null && faction.IsParty);
        Dictionary<FixedFaction, int> ratios = new(core?.GetOrCreate().FactionRatio ?? new Dictionary<FixedFaction, int>());
        change();
        if (!hasParties || core == null) return;
        Regime regime = core.GetRegime();
        Empire empire = core.GetEmpire();
        if (regime == null || empire == null) return;
        regime.PlayerFactions = factions;
        foreach (FixedFaction faction in factions)
        {
            faction.EmpireId = empire.getID();
            faction.FixMissedTemporaryFactions();
        }
        core.GetOrCreate().FactionRatio = ratios;
        core.ReconcileFactionRatios(factions);
        regime.FactionSpace = null;
    }

    #endregion

    #region 元首与反对党

    // 元首去世/离任：立即由总理(没有就是主导派系领袖)接任，不等下一届大选
    public static void EnsureHeadOfState(Empire empire)
    {
        if (!IsRepublic(empire)) return;
        // 空位按人判(君主改纯数据后原版 king 恒为空)
        if (empire.EmperorPerson.Alive) return;
        // 前任的名字：原版 king 的引用还挂着(已故)才取得到，同以前
        Actor head = empire.CoreKingdom?.king;
        if (IsTransitioning(empire) || State(empire)?.republic_first_election_pending == true)
        {
            // 建国理念那一党的党魁(按人认，出任时才落成)，没有就从核心国里挑
            PersonView pick = LeaderOf(PartySystem.GetParties(empire)
                .FirstOrDefault(party => party.Ideology == State(empire).republic_ideology));
            if (!pick.Exists)
                pick = PersonView.Of(empire.CoreKingdom.units?.Where(actor => actor != null && !actor.isRekt() &&
                    actor.isAlive() && actor.isAdult()).OrderByDescending(actor => actor.renown).FirstOrDefault());
            Actor successor = InstallHead(empire, pick);
            if (successor != null)
                Record(empire, HeadOfStateHistory(empire, successor, head?.getName() ?? LM.Get("label_none")), successor);
            return;
        }
        UpdateHeadOfState(empire);
    }

    // 反对党领袖的实体(没有实体的为空；读名字、判有没有用 GetOppositionLeaderPerson)
    public static Actor GetOppositionLeader(Empire empire) => GetOppositionLeaderPerson(empire).Body;

    // 反对党领袖(人物视图，纯净地图下可以没有实体)
    public static PersonView GetOppositionLeaderPerson(Empire empire)
    {
        ConstitutionalEconomyState state = State(empire);
        if (state?.parliament_seats == null || state.parliament_seats.Count == 0) return default;
        FixedFaction opposition = state.parliament_seats
            .Where(seat => !ParliamentSystem.IsGoverningFaction(empire, seat.faction_id))
            .GroupBy(seat => seat.faction_id).OrderByDescending(group => group.Count())
            .Select(group => PartySystem.GetParties(empire).FirstOrDefault(party => party.GetID() == group.Key))
            .FirstOrDefault(party => party != null);
        return LeaderOf(opposition);
    }

    public static int GetRepublicYears(Empire empire)
    {
        ConstitutionalEconomyState state = State(empire);
        return state == null || state.republic_since < 0 ? 0 : Date.getYearsSince(state.republic_since) + 1;
    }

    public static int GetCalendarMode(Empire empire)
    {
        int mode = State(empire)?.republic_calendar_mode ?? 0;
        return mode == CommonEraCalendar ? CommonEraCalendar : RepublicEraCalendar;
    }

    public static string GetCalendarText(Empire empire)
    {
        if (!IsRepublic(empire)) return "";
        int mode = GetCalendarMode(empire);
        int year = mode == CommonEraCalendar
            ? Date.getYearsSince(0d) + 1
            : GetRepublicYears(empire);
        return string.Format(LM.Get(mode == CommonEraCalendar
            ? "republic_common_era_format" : "republic_calendar_format"), year);
    }

    public static void SetCalendarMode(Empire empire, int mode)
    {
        if (!IsRepublic(empire) || (mode != CommonEraCalendar && mode != RepublicEraCalendar)) return;
        ConstitutionalEconomyState state = State(empire);
        if (state.republic_calendar_mode == mode) return;
        state.republic_calendar_mode = mode;
        RecordCalendarChoice(empire);
    }

    private static void ChooseCalendar(ConstitutionalEconomyState state)
    {
        state.republic_calendar_mode = UnityEngine.Random.value < 0.5f
            ? CommonEraCalendar : RepublicEraCalendar;
    }

    private static void RecordCalendarChoice(Empire empire)
    {
        string content = string.Format(LM.Get("republic_calendar_chosen_history"),
            empire.GetEmpireFullName(), GetCalendarMode(empire) == CommonEraCalendar
                ? LM.Get("republic_common_era_label") : LM.Get("republic_era_label"));
        Record(empire, content, null);
    }

    #endregion

    #region 工具

    private static void TransitionRegime(Empire empire, RegimeType regimeType)
    {
        CarryPartiesAcrossRegimeChange(empire.CoreKingdom,
            () => InstitutionSystem.ChangeRegimeForTransition(empire, regimeType));
        empire.data.empire_type_key = "";
    }

    private static void Record(Empire empire, string content, Actor actor)
    {
        empire.RecordHistory(directContent: content, actorId: actor?.id ?? -1L, kingdomId: empire.CoreKingdom.id);
        actor?.RecordPersonalHistory(content, "republic");
        TranslateHelper.LogEventMessage(content, empire.CoreKingdom);
    }

    // 同上，人可以没有实体(生平记进族谱)
    private static void Record(Empire empire, string content, PersonView person)
    {
        if (person.Body != null || !person.Exists)
        {
            Record(empire, content, person.Body);
            return;
        }
        empire.RecordHistory(directContent: content, actorId: person.Id, kingdomId: empire.CoreKingdom.id);
        person.Note(content, "republic");
        TranslateHelper.LogEventMessage(content, empire.CoreKingdom);
    }

    // 派系首领(人物视图；派系为空给空)
    private static PersonView LeaderOf(FixedFaction party) => party?.GetLeaderPerson() ?? default;

    // 选中的人出任元首(元首是原版君位，要实体)：有实体的直接装；纯净地图下没有实体的这时落成(先到京师，见 PartyPeople.Embody)；
    // 装不上的、为此刚落成的并回人口。返回装上的实体
    internal static Actor InstallHead(Empire empire, PersonView person)
    {
        if (!person.Exists || empire?.CoreKingdom == null) return null;
        Actor body = PartyPeople.Embody(person, actor => actor?.data != null && !actor.isRekt() && actor.isAlive(),
            out bool fresh, empire.CoreKingdom.capital);
        if (body == null) return null;
        if (empire.InstallHeadOfState(body)) return body;
        PartyPeople.Release(body, fresh);
        return null;
    }

    #endregion
}
