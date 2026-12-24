using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems.EmpireLaw;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 议会政局：组阁、倒阁、内阁分配与跨届施政议程。
//
//   · 议席：基础议席(Settings.json 的 parliament_seats) + 人口每 100 人一席，最多 45 席，总数保持奇数；
//   · 组阁：一党过半单独组阁；否则第一大党(不成再由第二大党)按理念远近拉拢其他政党，凑够过半组成联合政府，
//     理念相距太远的不入阁；都凑不够就由第一大党组建少数派政府；
//   · 内阁：中央部门主官按执政联盟各党议席比例分配；
//     部门主官始终属于政治任命；职业文官制保护事务官和常任副职，分肥制也轮换这些职位；
//   · 倒阁：少数派政府、联盟内部分歧、部长丑闻、民怨、国库亏空都会让在野党发起不信任投票；
//     通过后能凑出新的过半联盟就重新组阁，否则解散议会提前大选；
//   · 施政议程：执政党每次提出修改一条宪法条款，攒够票数后通过；换届后新政府主张一致就接手，否则废止。
public static partial class ParliamentSystem
{
    private const int MaxSeats = 45;
    // 人口每增长十倍增加的议席
    private const float SeatsPerTenfold = 6f;
    // 理念相距超过这个距离的政党不会结成联合政府(见 PartySystem 的理念光谱坐标)
    private const float MaxCoalitionDistance = 110f;
    // 一边拥宪一边反宪的两派之间额外的隔阂
    private const float ConstitutionalRift = 100f;
    // 施政议程票数不够、卡在二读满这么多年就搁置
    private const int StalledAgendaYears = 3;

    private sealed class GovernmentPlan
    {
        public FixedFaction Formateur;
        public List<(FixedFaction faction, int seats)> Members = new();
        public string Type = "";
        public int Seats;
    }

    #region 查询

    // 本届议会的议席数(下次大选生效)
    public static int SeatCount(Empire empire)
    {
        int baseSeats = Math.Max(1, Config.parliament_seats);
        // 按人口的数量级定议席：100 人以下为基础议席，人口每增长十倍多 SeatsPerTenfold 席
        // (100 人 9 席、1 万人 21 席、100 万人 33 席)。无小人模式下用真实人口(可达百万)，两种模式同一条规则
        float population = CityPopulationSystem.AbstractPopulationEnabled
            ? CityPopulationSystem.CitiesOf(empire?.kingdoms_list).Sum(city => CityPopulationSystem.GetTotal(city))
            : empire?.CountPopulation() ?? 0;
        int extra = Mathf.RoundToInt(SeatsPerTenfold * Mathf.Log10(Mathf.Max(1f, population / 100f)));
        int seats = Mathf.Clamp(baseSeats + extra, baseSeats, MaxSeats);
        if (seats % 2 == 0) seats += seats + 1 > MaxSeats ? -1 : 1;
        return Math.Max(1, seats);
    }

    // 执政党控制内阁：责任政府(共和国、君主立宪的责任内阁阶段)才由议会多数派出任部长
    public static bool ControlsMinistries(Empire empire) =>
        HasResponsibleGovernment(empire) && !RepublicSystem.IsTransitioning(empire);

    public static ConstitutionCivilService CivilService(Empire empire) =>
        ConstitutionSystem.GetClauses(empire)?.civil_service ?? ConstitutionCivilService.Mixed;

    // 文官制度约束事务岗位，不把部长变成常任文官。
    public static bool PartyAppointsMinisters(Empire empire) =>
        ControlsMinistries(empire);

    // division 配置包含财政部长等部门主官，并非天然就是下级事务岗位。
    public static bool PartyAppointsDivisions(Empire empire) =>
        ControlsMinistries(empire);

    public static bool PartyAppointsOffice(Empire empire, long officeId)
    {
        CenterOffice center = empire?.data?.centerOffice;
        if (!ControlsMinistries(empire) || center == null ||
            !(center.CoreOffices.Contains(officeId) || center.Divisions.Contains(officeId)) ||
            !OfficeManager.Offices.TryGetValue(officeId, out OfficeObject office) || office.is_local) return false;
        return office.political_appointment != false || CivilService(empire) == ConstitutionCivilService.Spoils;
    }

    public static bool IsCareerCivilServiceOffice(Empire empire, long officeId)
    {
        CenterOffice center = empire?.data?.centerOffice;
        return ControlsMinistries(empire) && center != null &&
               (center.CoreOffices.Contains(officeId) || center.Divisions.Contains(officeId)) &&
               OfficeManager.Offices.TryGetValue(officeId, out OfficeObject office) && !office.is_local &&
               office.political_appointment == false && CivilService(empire) != ConstitutionCivilService.Spoils;
    }

    // 政党分肥制下换了执政党后的两年：官员大换血
    public static bool InSpoilsTurnover(Empire empire)
    {
        ConstitutionalEconomyState state = empire?.data?.constitutional_economy;
        return state != null && state.spoils_turnover_at >= 0d && Date.getYearsSince(state.spoils_turnover_at) < 2 &&
               CivilService(empire) == ConstitutionCivilService.Spoils;
    }

    public static List<string> GetCoalitionIds(Empire empire)
    {
        if (!HasParliament(empire)) return new List<string>();
        return GetGoverningFactionIds(empire, GetState(empire)).ToList();
    }

    public static GovernmentAgenda GetAgenda(Empire empire) =>
        HasParliament(empire) ? GetState(empire)?.government_agenda : null;

    // 两个派系/政党在政治上的距离：理念光谱上的距离，拥宪与反宪之间再加一道隔阂
    public static float PoliticalDistance(FixedFaction a, FixedFaction b, bool budding)
    {
        if (a == null || b == null) return float.MaxValue;
        if (a == b) return 0f;
        // 两个都是政党：按纲领位置(会随选民漂移，见 PartyPlatformSystem)
        float distance = a.IsParty && b.IsParty ? PartyPlatformSystem.Distance(a, b)
            : PartySystem.IdeologyDistance(PartySystem.LeaningOf(a), PartySystem.LeaningOf(b));
        if (!(a.IsParty && b.IsParty) && ConstitutionalEconomySystem.IsConstitutionalist(a, budding) !=
            ConstitutionalEconomySystem.IsConstitutionalist(b, budding))
            distance += ConstitutionalRift;
        return distance;
    }

    private static List<(FixedFaction faction, int seats)> Blocs(Empire empire, ConstitutionalEconomyState state) =>
        state.parliament_seats
            .GroupBy(seat => seat.faction_id)
            .Select(group => (faction: FindFaction(empire, group.Key), seats: group.Count()))
            .Where(item => item.faction != null)
            .OrderByDescending(item => item.seats)
            .ThenByDescending(item => item.faction.CentralRatio)
            .ToList();

    #endregion

    #region 组阁

    private static GovernmentPlan FormGovernment(Empire empire, ConstitutionalEconomyState state,
        List<(FixedFaction faction, int seats)> blocs, int total, HashSet<string> excluded)
    {
        List<(FixedFaction faction, int seats)> eligible = blocs
            .Where(item => excluded == null || !excluded.Contains(item.faction.GetID())).ToList();
        if (eligible.Count == 0) return null;
        if (eligible[0].seats * 2 > total)
            return new GovernmentPlan
            {
                Formateur = eligible[0].faction, Members = { eligible[0] }, Type = GovernmentMajority,
                Seats = eligible[0].seats
            };
        // 第一大党先谈，谈不拢再由第二大党试
        foreach ((FixedFaction formateur, int seats) in eligible.Take(2))
        {
            GovernmentPlan coalition = TryCoalition(eligible, formateur, seats, total, state.capitalist_budding);
            if (coalition != null) return coalition;
        }
        return new GovernmentPlan
        {
            Formateur = eligible[0].faction, Members = { eligible[0] }, Type = GovernmentMinority,
            Seats = eligible[0].seats
        };
    }

    // 组阁人按理念远近依次拉拢，凑够过半为止(最小获胜联盟)
    private static GovernmentPlan TryCoalition(List<(FixedFaction faction, int seats)> blocs, FixedFaction formateur,
        int formateurSeats, int total, bool budding)
    {
        var plan = new GovernmentPlan
        {
            Formateur = formateur, Members = { (formateur, formateurSeats) }, Type = GovernmentCoalition,
            Seats = formateurSeats
        };
        // 党际好感太差的不肯入阁(见 PartyRelations)(用户 2026-11-10 "政党总感觉是空壳")
        foreach ((FixedFaction faction, int seats) in blocs
                     .Where(item => item.faction != formateur &&
                                    PoliticalDistance(formateur, item.faction, budding) <= MaxCoalitionDistance &&
                                    !PartyRelations.RefusesCoalition(formateur, item.faction))
                     .OrderBy(item => PoliticalDistance(formateur, item.faction, budding))
                     .ThenByDescending(item => item.seats))
        {
            if (plan.Seats * 2 > total) break;
            plan.Members.Add((faction, seats));
            plan.Seats += seats;
        }
        return plan.Seats * 2 > total && plan.Members.Count > 1 ? plan : null;
    }

    // announce：election 大选后组阁 / no_confidence 倒阁后重新组阁；为空表示补选后的例行确认
    private static void ElectPrimeMinister(Empire empire, ConstitutionalEconomyState state, string announce = null,
        HashSet<string> excluded = null)
    {
        state.coalition_faction_ids ??= new List<string>();
        long previous = state.prime_minister_id;
        // 上一任按族谱身份认(没有实体的首相这回就任时落成换了编号，按编号比会当成换了人、重复记"当选首相")
        PersonalClanIdentity previousIdentity = PartyPeople.Person(previous).Identity;
        string previousFaction = state.prime_minister_faction_id;
        var previousCoalition = new HashSet<string>(state.coalition_faction_ids);
        int total = state.parliament_seats.Count;
        List<(FixedFaction faction, int seats)> blocs = Blocs(empire, state);
        // 补选、领袖更替不改变政府：执政一方仍然站得住就只换总理人选
        if (announce == null && excluded == null && TryKeepGovernment(empire, state, blocs, total)) return;

        GovernmentPlan plan = FormGovernment(empire, state, blocs, total, excluded);
        // 大选后组阁受宪法任期限制：党魁已做满届数就由本党另推一人
        bool termLimited = announce == "election";
        PersonView primeMinister = plan == null ? default : FindPartyLeader(empire, state, plan.Formateur, termLimited);
        // 选中的派系一个合格人选都没有时，按议席顺序往下找能组阁的派系
        if (!primeMinister.Exists)
        {
            plan = null;
            foreach ((FixedFaction faction, int seats) in blocs)
            {
                if (excluded != null && excluded.Contains(faction.GetID())) continue;
                primeMinister = FindPartyLeader(empire, state, faction, termLimited);
                if (!primeMinister.Exists) continue;
                plan = new GovernmentPlan
                    { Formateur = faction, Members = { (faction, seats) }, Type = GovernmentMinority, Seats = seats };
                break;
            }
        }
        if (!primeMinister.Exists || plan == null)
        {
            state.prime_minister_id = -1L;
            state.prime_minister_faction_id = "";
            state.government_type = "";
            state.government_seats = 0;
            state.coalition_faction_ids.Clear();
            return;
        }

        primeMinister = SeatPrimeMinister(empire, state, primeMinister);
        // 落成复核不过、人已不在党里的不就任：保留上一届政府，下次再组
        if (!primeMinister.Exists) return;
        state.prime_minister_faction_id = plan.Formateur.GetID();
        // 总统制共和国：记下赢得大选出任总理(兼元首)的届数
        if (termLimited && RepublicSystem.IsPresidentialRepublic(empire))
        {
            state.head_terms ??= new Dictionary<long, int>();
            state.head_terms[primeMinister.Id] = (state.head_terms.TryGetValue(primeMinister.Id, out int served) ? served : 0) + 1;
        }
        state.government_type = plan.Type;
        state.government_seats = plan.Seats;
        state.coalition_faction_ids = plan.Members.Select(item => item.faction.GetID()).ToList();
        bool newGovernment = previousFaction != state.prime_minister_faction_id ||
                             !previousCoalition.SetEquals(state.coalition_faction_ids);
        if (newGovernment || announce != null) state.government_formed_at = World.world.getCurWorldTime();
        if (previousFaction != state.prime_minister_faction_id && !string.IsNullOrEmpty(previousFaction) &&
            CivilService(empire) == ConstitutionCivilService.Spoils)
            state.spoils_turnover_at = World.world.getCurWorldTime();
        if (announce != null) AnnounceGovernment(empire, state, plan, primeMinister, total, announce);
        if (newGovernment) HandOverAgenda(empire, state, plan.Formateur);
        if (newGovernment || announce != null) AssignMinisters(empire, state, announce: true);
        if (announce != null || SamePerson(primeMinister, previous, previousIdentity)) return;
        RecordPrimeMinister(empire, primeMinister, plan.Formateur, plan.Type, plan.Seats, total);
    }

    // 首相就任(记人物编号)。总统制共和国的首相兼任元首(即位要实体，见 RepublicSystem.UpdateHeadOfState)：
    // 纯净地图下没有实体的这时落成——先挪到京师再落成(落成在族谱记的城，京师才算本帝国的人，复核同议员资格)，
    // 换了编号的党籍、议席、届数跟到新编号(见 PartyPeople.Embody)。落不成的按族谱身份重新取人：还是合格党员的
    // 以没有实体之身就任(元首另由 RepublicSystem 兜底)；已不合格的不就任(返回空，首相编号不动)
    private static PersonView SeatPrimeMinister(Empire empire, ConstitutionalEconomyState state, PersonView primeMinister)
    {
        if (PureMapMode.Enabled && primeMinister.Body == null && primeMinister.Identity != null && HeadsState(empire))
        {
            PersonalClanIdentity identity = primeMinister.Identity;
            long oldId = primeMinister.Id;
            Actor body = PartyPeople.Embody(primeMinister, actor => IsValidMember(empire, actor), out _, empire.CoreKingdom?.capital);
            PersonView now = body != null ? PersonView.Of(body) : PersonView.Of(identity);
            if (!IsValidMember(empire, now) || FactionPeople.FactionOf(now) == null) return default;
            if (now.Id != oldId) RemapSeats(state, oldId, now.Id);
            primeMinister = now;
        }
        state.prime_minister_id = primeMinister.Id;
        return primeMinister;
    }

    // 落成换了编号：议席、元首届数跟到新编号
    private static void RemapSeats(ConstitutionalEconomyState state, long oldId, long newId)
    {
        if (oldId <= 0 || newId <= 0 || oldId == newId) return;
        foreach (ParliamentSeat seat in state.parliament_seats ?? new List<ParliamentSeat>())
            if (seat != null && seat.actor_id == oldId) seat.actor_id = newId;
        if (state.head_terms != null && state.head_terms.TryGetValue(oldId, out int terms))
        {
            state.head_terms.Remove(oldId);
            state.head_terms[newId] = (state.head_terms.TryGetValue(newId, out int kept) ? kept : 0) + terms;
        }
    }

    // 同一个人：编号相同，或族谱身份相同(落成换了编号)
    private static bool SamePerson(PersonView person, long previousId, PersonalClanIdentity previousIdentity) =>
        person.Id == previousId || previousIdentity != null && person.Identity?.id == previousIdentity.id;

    // 首相兼任元首：总统制共和国(一党制的元首是执政党领袖，不看首相)
    private static bool HeadsState(Empire empire) =>
        RepublicSystem.IsRepublic(empire) && !RepublicSystem.IsParliamentaryRepublic(empire) && !RepublicSystem.IsOneParty(empire);

    // 剧本开局的首相(近卫文麿、张伯伦、墨索里尼)：第一届议会照剧本组阁——这人出任首相，他的党执政。
    // 他同时是这个党的党魁，下届大选前补选、换届复核都留着他(见 TryKeepGovernment)
    public static bool ScenarioAppoint(Empire empire, Actor primeMinister, FixedFaction party)
    {
        ConstitutionalEconomyState state = GetState(empire);
        if (state == null || primeMinister == null || party == null || !HasParliament(empire) || !IsValidMember(empire, primeMinister))
            return false;
        if (party.GetLeader() != primeMinister)
        {
            primeMinister.SetFaction(party);
            party.SetLeader(primeMinister);
        }
        int seats = state.parliament_seats.Count(seat => seat.faction_id == party.GetID());
        int total = state.parliament_seats.Count;
        state.coalition_faction_ids ??= new List<string>();
        state.prime_minister_id = primeMinister.id;
        state.prime_minister_faction_id = party.GetID();
        state.government_type = seats * 2 > total ? GovernmentMajority : GovernmentMinority;
        state.government_seats = seats;
        state.coalition_faction_ids = new List<string> { party.GetID() };
        state.government_formed_at = World.world.getCurWorldTime();
        AssignMinisters(empire, state, announce: false);
        return true;
    }

    // 顺应民意(PublicOpinionSystem.AcceptPreferred)：把民意所向之党邀入执政联盟——它在议会有席位、不在执政一方、
    // 理念与首相党相距不超过 MaxCoalitionDistance；邀入后按新联盟重分部长(用户 2026-11-10 "政党机制也完善下"，问答选"一并修")
    public static bool InviteIntoGovernment(Empire empire, FixedFaction party)
    {
        ConstitutionalEconomyState state = GetState(empire);
        if (state?.parliament_seats == null || party == null || !HasParliament(empire) || RepublicSystem.IsOneParty(empire)) return false;
        FixedFaction leader = FindFaction(empire, state.prime_minister_faction_id);
        state.coalition_faction_ids ??= new List<string>();
        if (leader == null || leader == party || state.coalition_faction_ids.Contains(party.GetID())) return false;
        if (PoliticalDistance(leader, party, state.capitalist_budding) > MaxCoalitionDistance) return false;
        int seats = state.parliament_seats.Count(seat => seat.faction_id == party.GetID());
        if (seats <= 0) return false;
        if (state.coalition_faction_ids.Count == 0) state.coalition_faction_ids.Add(leader.GetID());
        state.coalition_faction_ids.Add(party.GetID());
        state.government_seats += seats;
        state.government_type = state.government_seats * 2 > state.parliament_seats.Count ? GovernmentCoalition : GovernmentMinority;
        state.government_formed_at = World.world.getCurWorldTime();
        AssignMinisters(empire, state, announce: true);
        return true;
    }

    private static bool TryKeepGovernment(Empire empire, ConstitutionalEconomyState state,
        List<(FixedFaction faction, int seats)> blocs, int total)
    {
        if (string.IsNullOrWhiteSpace(state.prime_minister_faction_id)) return false;
        FixedFaction leaderParty = FindFaction(empire, state.prime_minister_faction_id);
        if (leaderParty == null) return false;
        var members = new HashSet<string>(state.coalition_faction_ids) { state.prime_minister_faction_id };
        int seats = blocs.Where(item => members.Contains(item.faction.GetID())).Sum(item => item.seats);
        if (seats == 0) return false;
        bool hadMajority = state.government_type == GovernmentMajority || state.government_type == GovernmentCoalition;
        if (hadMajority && seats * 2 <= total) return false;
        PersonView primeMinister = FindPartyLeader(empire, state, leaderParty);
        if (!primeMinister.Exists) return false;
        long previous = state.prime_minister_id;
        PersonalClanIdentity previousIdentity = PartyPeople.Person(previous).Identity;
        primeMinister = SeatPrimeMinister(empire, state, primeMinister);
        if (!primeMinister.Exists) return false;
        state.government_seats = seats;
        if (state.coalition_faction_ids.Count == 0) state.coalition_faction_ids.Add(state.prime_minister_faction_id);
        if (!SamePerson(primeMinister, previous, previousIdentity))
            RecordPrimeMinister(empire, primeMinister, leaderParty, state.government_type, seats, total);
        return true;
    }

    private static void RecordPrimeMinister(Empire empire, PersonView primeMinister, FixedFaction party, string type,
        int seats, int total)
    {
        string content = string.Format(LM.Get("parliament_prime_minister_elected_history"), primeMinister.Name,
            party.Name, LM.Get($"parliament_government_{type}"), seats, total);
        empire.RecordHistory(directContent: content, actorId: primeMinister.Id, kingdomId: empire.CoreKingdom.id);
        primeMinister.Note(content);
    }

    private static void AnnounceGovernment(Empire empire, ConstitutionalEconomyState state, GovernmentPlan plan,
        PersonView primeMinister, int total, string reason)
    {
        string partners = string.Join(LM.Get("list_separator"), plan.Members.Skip(1).Select(item => item.faction.Name));
        string formation = string.Format(LM.Get($"parliament_formed_{plan.Type}"), primeMinister.Name,
            plan.Formateur.Name, plan.Seats, total, partners);
        string key = reason == "election" ? "parliament_election_result_history" : "parliament_new_government_history";
        string content = string.Format(LM.Get(key), empire.GetEmpireFullName(), state.parliament_term, formation);
        PartyPeople.RecordRoutine(empire, content, primeMinister);
        primeMinister.Note(content);
    }

    #endregion

    #region 内阁

    // 政治主官按执政联盟议席分配；分肥制另纳入配置为常任事务官的职位。
    // 本党已在任的留任，空出来的由该党推举
    // 有官职空缺时立即补任(内阁成员去世、调任后不必等到年度政局审查)
    public static void FillVacantMinistries(Empire empire)
    {
        ConstitutionalEconomyState state = GetState(empire);
        if (state != null) AssignMinisters(empire, state, announce: false);
    }

    private static void AssignMinisters(Empire empire, ConstitutionalEconomyState state, bool announce)
    {
        if (!PartyAppointsMinisters(empire) || empire.data?.centerOffice == null) return;
        IEnumerable<long> appointed = empire.data.centerOffice.CoreOffices
            .Concat(empire.data.centerOffice.Divisions).Where(id => PartyAppointsOffice(empire, id));
        List<OfficeObject> offices = appointed
            .Select(id => OfficeManager.Offices.TryGetValue(id, out OfficeObject office) ? office : null)
            .Where(office => office != null).ToList();
        if (offices.Count == 0) return;
        var coalition = new HashSet<string>(GetGoverningFactionIds(empire, state));
        List<(FixedFaction faction, int seats)> members = Blocs(empire, state)
            .Where(item => coalition.Contains(item.faction.GetID())).ToList();
        if (members.Count == 0)
        {
            // 没有执政联盟时先按一般选官规则补空缺，岗位仍属于政治主官。
            foreach (OfficeObject office in offices.Where(office => office.GetActor() == null && !office.GetHolder().Virtual))
                office.Select(empire.CoreKingdom);
            return;
        }
        Dictionary<string, int> quota = AllocateSeats(members.Select(item => item.faction).ToList(), offices.Count,
                faction => members.First(item => item.faction == faction).seats)
            .ToDictionary(pair => pair.Key.GetID(), pair => pair.Value);

        var vacancies = new List<OfficeObject>();
        var used = new HashSet<long>();
        if (state.prime_minister_id > 0) used.Add(state.prime_minister_id);
        foreach (OfficeObject office in offices)
        {
            PersonView holder = Holder(office);
            if (holder.Exists) used.Add(holder.Id);
            string party = holder.Exists ? FactionPeople.FactionOf(holder)?.GetID() : null;
            if (party != null && quota.TryGetValue(party, out int left) && left > 0) quota[party] = left - 1;
            else vacancies.Add(office);
        }
        bool changed = false;
        foreach (OfficeObject office in vacancies)
        {
            string partyId = quota.Where(pair => pair.Value > 0).OrderByDescending(pair => pair.Value)
                .Select(pair => pair.Key).FirstOrDefault();
            if (partyId == null) break;
            quota[partyId]--;
            FixedFaction party = FindFaction(empire, partyId);
            if (party == null) continue;
            // 优先没有官职的党员，免得为了凑部长把行政区长官调空(纯净地图下没有实体的党员也能出任)
            PersonView candidate = RankCandidates(empire, party, used)
                .Where(person => person.CanServeOffice(empire.CoreKingdom) && Fits(office, person))
                .OrderBy(person => person.IsOnOffice() ? 1 : 0).FirstOrDefault();
            if (!candidate.Exists) candidate = RecruitMinister(empire, office, party, used);
            if (!candidate.Exists) continue;
            office.SetPerson(candidate);
            if (Holder(office).Id != candidate.Id) continue;
            used.Add(candidate.Id);
            changed = true;
        }
        // 按配额补不上的(某党人手不够、党员都不能任官)：先由联盟其他党的党员补，再不行由文官补任。
        // 还坐着联盟以外的人的也在这里换：以前只补空位，换届后执政党挑不出人，在野党的部长就原地留任，
        // 内阁里一个执政党的人都没有(宪法写着部长随党)
        foreach (OfficeObject office in vacancies.Where(office => !coalition.Contains(FactionPeople.FactionOf(Holder(office))?.GetID() ?? "")))
        {
            PersonView before = Holder(office);
            PersonView candidate = members.SelectMany(item => RankCandidates(empire, item.faction, used))
                .Where(person => person.CanServeOffice(empire.CoreKingdom) && Fits(office, person))
                .OrderBy(person => person.IsOnOffice() ? 1 : 0).FirstOrDefault();
            if (candidate.Exists) office.SetPerson(candidate);
            // 纯数据的部长(纯净地图)还在任的不另选(没有党员顶替时留任)
            if (office.GetActor() == null && !office.GetHolder().Virtual) office.Select(empire.CoreKingdom);
            PersonView now = Holder(office);
            if (!now.Exists || now.Id == before.Id) continue;
            used.Add(now.Id);
            changed = true;
        }
        if (!announce || !changed) return;
        RecordCabinet(empire, offices);
    }

    // 部长位上的人：有小人的模式只认地图上的人(同以前 GetActor)；纯净地图下没有实体的部长也算
    private static PersonView Holder(OfficeObject office)
    {
        if (office == null) return default;
        if (!PureMapMode.Enabled) return office.GetActor() is Actor actor ? PersonView.Of(actor) : default;
        PersonView holder = office.GetHolder();
        return holder.Alive ? holder : default;
    }

    // 没有实体的人只任收他的官位(见 OfficeObject.Accepts(PersonView))；有实体的照旧由 SetActor 自己把关
    private static bool Fits(OfficeObject office, PersonView person) => person.Body != null || office.Accepts(person);

    // 执政党实体党员不够分部长时补一名党员：无小人模式从京城人口里推举(同组党时推举发起人，见 PartySystem.SpawnFounder)，
    // 有小人模式吸收京城里没入派、没任官的成年人。补上的人记入本党，理念随党。
    // 纯净地图不为部长从人口生成实体：从京城背景人口记一位读书人入谱(见 PartyPeople.RecruitScholar)
    private static PersonView RecruitMinister(Empire empire, OfficeObject office, FixedFaction party, HashSet<long> used)
    {
        Kingdom core = empire?.CoreKingdom;
        if (core == null || party == null) return default;
        PersonView recruit = default;
        // 先看与人无关的条件(京师在本帝国、这个官位不要实体、不归兼容模组接管)，不合的不记新人入谱(免得入谱后用不上，成了无着落的人)
        if (PureMapMode.Enabled && core.capital?.kingdom?.GetEmpire() == empire && !office.RequiresBody &&
            !EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(office.meta_object))
        {
            PersonView scholar = PartyPeople.RecruitScholar(core.capital, party.IsParty || party.IsClique ? (PartyIdeology?)party.Ideology : null);
            if (scholar.Exists && !used.Contains(scholar.Id) && IsValidMember(empire, scholar) && scholar.CanServeOffice(core) &&
                office.Accepts(scholar))
                recruit = scholar;
        }
        if (!recruit.Exists)
        {
            Actor actor = (PureMapMode.Enabled ? null : CityPopulationSystem.SpawnForOffice(office, core)) ??
                          core.capital?.units?
                              .Where(unit => IsValidMember(empire, unit) && !used.Contains(unit.id) && !unit.HasFaction() &&
                                             !unit.IsOnOffice() && !unit.IsRulerPerson() && CityLeaders.CityOf(unit) == null &&
                                             unit.CanServeOffice(core) && office.Accepts(unit))
                              .OrderByDescending(unit => unit.renown).FirstOrDefault();
            if (actor == null) return default;
            recruit = PersonView.Of(actor);
        }
        if (party.IsParty || party.IsClique) FactionPeople.SetIdeology(recruit, party.Ideology);
        FactionPeople.Join(recruit, party);
        return recruit;
    }

    private static void RecordCabinet(Empire empire, List<OfficeObject> offices)
    {
        string lineup = string.Join(LM.Get("list_separator"), offices.Select(office => FactionPeople.FactionOf(Holder(office)))
            .Where(party => party != null).GroupBy(party => party.Name)
            .Select(group => string.Format(LM.Get("parliament_cabinet_party_entry"), group.Key, group.Count())));
        if (!string.IsNullOrEmpty(lineup))
            EventRecorder.RecordRoutine(empire, string.Format(LM.Get("parliament_cabinet_formed_history"),
                empire.GetEmpireFullName(), lineup));
    }

    #endregion

    #region 年度政局：倒阁与施政议程

    private static void ReviewGovernment(Empire empire, ConstitutionalEconomyState state)
    {
        if (!HasParliament(empire) || !GetPrimeMinisterPerson(empire).Exists) return;
        AssignMinisters(empire, state, announce: false);
        // 文官制度与腐败：职业文官廉洁自律，政党分肥滋生腐败
        if (ControlsMinistries(empire))
        {
            ConstitutionCivilService civilService = CivilService(empire);
            if (civilService == ConstitutionCivilService.Professional) empire.CoreKingdom.AddCorruptionRate(-0.02);
            else if (civilService == ConstitutionCivilService.Spoils) empire.CoreKingdom.AddCorruptionRate(0.02);
        }
        if (TryNoConfidence(empire, state)) return;
        UpdateAgenda(empire, state);
    }

    private static bool CanHoldNoConfidence(Empire empire, ConstitutionalEconomyState state)
    {
        if (!HasResponsibleGovernment(empire) || RepublicSystem.IsOneParty(empire) ||
            PartyBanSystem.UsesDemocraticCentralism(empire)) return false;
        // 总统制：总统任期固定，议会不能倒阁
        if (RepublicSystem.IsPresidentialRepublic(empire)) return false;
        if (state.government_formed_at < 0d || Date.getYearsSince(state.government_formed_at) < 1) return false;
        if (state.last_no_confidence >= 0d && Date.getYearsSince(state.last_no_confidence) < 2) return false;
        // 临近大选不再倒阁
        return state.last_parliament_election >= 0d &&
               Date.getYearsSince(state.last_parliament_election) < TermYears(empire) - 1;
    }

    // 在野党发起不信任投票；返回本年是否发生了倒阁(之后不再结算议程)
    private static bool TryNoConfidence(Empire empire, ConstitutionalEconomyState state)
    {
        if (!CanHoldNoConfidence(empire, state)) return false;
        FixedFaction leaderParty = GetGoverningFaction(empire);
        PersonView primeMinister = GetPrimeMinisterPerson(empire);
        if (leaderParty == null || !primeMinister.Exists) return false;
        bool budding = state.capitalist_budding;
        var coalition = new HashSet<string>(GetGoverningFactionIds(empire, state));
        List<(FixedFaction faction, int seats)> blocs = Blocs(empire, state);
        int total = state.parliament_seats.Count;

        var reasons = new List<string>();
        float pressure = 0f;
        if (state.government_type == GovernmentMinority)
        {
            pressure += 0.35f;
            reasons.Add(LM.Get("parliament_nc_reason_minority"));
        }
        float rift = blocs.Where(item => coalition.Contains(item.faction.GetID()))
            .Select(item => PoliticalDistance(leaderParty, item.faction, budding)).DefaultIfEmpty(0f).Max();
        if (rift > 60f)
        {
            pressure += (rift - 40f) / 200f;
            reasons.Add(LM.Get("parliament_nc_reason_rift"));
        }
        bool scandal = false;
        foreach (PersonView minister in Ministers(empire).Prepend(primeMinister))
        {
            string crime = PartyPeople.CrimeName(minister, empire.CoreKingdom);
            if (string.IsNullOrEmpty(crime)) continue;
            scandal = true;
            pressure += 0.3f;
            reasons.Add(string.Format(LM.Get("parliament_nc_reason_scandal"), minister.Name, crime));
            break;
        }
        int unrest = PublicOpinionSystem.GetLevel(empire);
        if (unrest > PublicOpinionSystem.Content)
        {
            pressure += 0.12f * unrest;
            reasons.Add(LM.Get("parliament_nc_reason_unrest"));
        }
        if (state.bankrupt_since >= 0d)
        {
            pressure += 0.15f;
            reasons.Add(LM.Get("parliament_nc_reason_bankrupt"));
        }
        // 执政表现低于 35(见 PartyFinanceSystem)(用户 2026-11-10 "政党总感觉是空壳")
        float approval = PartyFinanceSystem.Approval(empire);
        if (approval < 35f)
        {
            pressure += (35f - approval) / 100f;
            reasons.Add(string.Format(LM.Get("parliament_nc_reason_approval"), Mathf.RoundToInt(approval)));
        }
        if (pressure < 0.2f || UnityEngine.Random.value >= Mathf.Min(0.6f, pressure - 0.1f)) return false;

        // 表决：在野党多半投赞成(理念接近执政党的可能弃权)，联盟小党视分歧与丑闻倒戈
        int yes = 0;
        foreach ((FixedFaction faction, int seats) in blocs)
        {
            if (faction == leaderParty) continue;
            float distance = PoliticalDistance(leaderParty, faction, budding);
            float chance = coalition.Contains(faction.GetID())
                ? Mathf.Clamp01((distance - 30f) / 150f + (scandal ? 0.15f : 0f) + pressure * 0.2f +
                                PartyRelations.NoConfidenceBias(faction, leaderParty))
                : distance > 40f ? 0.85f : 0.5f;
            if (UnityEngine.Random.value < chance) yes += seats;
        }
        state.last_no_confidence = World.world.getCurWorldTime();
        string country = empire.GetEmpireFullName();
        if (yes * 2 <= total)
        {
            PartyPeople.RecordRoutine(empire, string.Format(LM.Get("parliament_no_confidence_failed_history"), country,
                primeMinister.Name, yes, total, string.Join(LM.Get("list_separator"), reasons)), primeMinister);
            return false;
        }
        PartyPeople.RecordRoutine(empire, string.Format(LM.Get("parliament_no_confidence_passed_history"), country,
            primeMinister.Name, yes, total, string.Join(LM.Get("list_separator"), reasons)), primeMinister);
        primeMinister.Note(string.Format(LM.Get("parliament_no_confidence_personal_history"), country));

        RegimeAgeingSystem.OnCabinetFall(empire);
        // 能凑出新的过半政府就重新组阁，否则解散议会、提前大选
        var excluded = new HashSet<string> { leaderParty.GetID() };
        GovernmentPlan alternative = FormGovernment(empire, state, blocs, total, excluded);
        if (alternative != null && alternative.Type != GovernmentMinority &&
            FindPartyLeader(empire, state, alternative.Formateur).Exists)
        {
            ElectPrimeMinister(empire, state, "no_confidence", excluded);
            RepublicSystem.UpdateHeadOfState(empire);
        }
        else if (!CanCallSnapElection(state))
        {
            // 刚选过不久(提前大选冷却中)：不解散议会，由其余政党组建看守(少数派)政府
            ElectPrimeMinister(empire, state, "no_confidence", excluded);
            RepublicSystem.UpdateHeadOfState(empire);
        }
        else
        {
            EventRecorder.RecordRoutine(empire, string.Format(LM.Get("parliament_snap_election_history"), country));
            HoldGeneralElection(empire, state);
        }
        return true;
    }

    // 政府在街头抗争中倒台(见 HarshRuleSystem)：能凑出新的过半政府就重新组阁，否则解散议会提前大选。
    // 只适用于多党制的责任政府；返回是否倒台
    public static bool ForceGovernmentCollapse(Empire empire)
    {
        if (!HasResponsibleGovernment(empire) || RepublicSystem.IsOneParty(empire) ||
            PartyBanSystem.UsesDemocraticCentralism(empire)) return false;
        ConstitutionalEconomyState state = GetState(empire);
        FixedFaction leaderParty = GetGoverningFaction(empire);
        if (state == null || leaderParty == null) return false;
        state.last_no_confidence = World.world.getCurWorldTime();
        RegimeAgeingSystem.OnCabinetFall(empire);
        var excluded = new HashSet<string> { leaderParty.GetID() };
        List<(FixedFaction faction, int seats)> blocs = Blocs(empire, state);
        GovernmentPlan alternative = FormGovernment(empire, state, blocs, state.parliament_seats.Count, excluded);
        if (alternative != null && alternative.Type != GovernmentMinority &&
            FindPartyLeader(empire, state, alternative.Formateur).Exists)
        {
            ElectPrimeMinister(empire, state, "no_confidence", excluded);
            RepublicSystem.UpdateHeadOfState(empire);
        }
        else if (!CanCallSnapElection(state))
        {
            // 刚选过不久(提前大选冷却中)：由其余政党组建看守(少数派)政府
            ElectPrimeMinister(empire, state, "no_confidence", excluded);
            RepublicSystem.UpdateHeadOfState(empire);
        }
        else
        {
            EventRecorder.RecordRoutine(empire, string.Format(LM.Get("parliament_snap_election_history"),
                empire.GetEmpireFullName()));
            HoldGeneralElection(empire, state);
        }
        return true;
    }

    private static IEnumerable<PersonView> Ministers(Empire empire) =>
        (empire.data?.centerOffice?.CoreOffices ?? new List<long>())
        .Select(id => OfficeManager.Offices.TryGetValue(id, out OfficeObject office) ? Holder(office) : default)
        .Where(person => person.Exists);

    private static string AgendaText(GovernmentAgenda agenda, string from) =>
        string.Format(LM.Get("government_agenda_change"), LM.Get($"constitution_clause_{agenda.clause}"),
            ConstitutionSystem.ValueText(agenda.clause, from), ConstitutionSystem.ValueText(agenda.clause, agenda.target));

    private static void UpdateAgenda(Empire empire, ConstitutionalEconomyState state)
    {
        FixedFaction governing = GetGoverningFaction(empire);
        ConstitutionData constitution = ConstitutionSystem.Get(empire);
        if (governing == null || constitution?.clauses == null || constitution.provisional ||
            !PartySystem.IsActive(empire)) return;
        string country = empire.GetEmpireFullName();
        GovernmentAgenda agenda = state.government_agenda;
        if (agenda != null && (ConstitutionSystem.IsPlayerLocked(empire, agenda.clause) ||
                               ConstitutionSystem.CurrentValue(constitution.clauses, agenda.clause) == agenda.target))
            agenda = state.government_agenda = null;

        if (agenda == null)
        {
            PartyIdeology ideology = PartySystem.LeaningOf(governing);
            List<(string clause, string target)> options = ConstitutionSystem.AgendaClauses
                .Where(clause => !ConstitutionSystem.IsPlayerLocked(empire, clause))
                .Select(clause => (clause, target: ConstitutionSystem.PartyPosition(empire, ideology, clause)))
                .Where(option => !string.IsNullOrEmpty(option.target) &&
                                 option.target != ConstitutionSystem.CurrentValue(constitution.clauses, option.clause))
                .ToList();
            if (options.Count == 0) return;
            (string clause, string target) pick = options[UnityEngine.Random.Range(0, options.Count)];
            agenda = state.government_agenda = new GovernmentAgenda
            {
                clause = pick.clause, target = pick.target, party_id = governing.GetID(),
                started_at = World.world.getCurWorldTime(), threshold = ConstitutionSystem.AmendmentThreshold(empire)
            };
            EventRecorder.RecordRoutine(empire, string.Format(LM.Get("government_agenda_proposed_history"), country,
                governing.Name, AgendaText(agenda, ConstitutionSystem.CurrentValue(constitution.clauses, pick.clause))));
            return;
        }

        // 计票：主张一致的赞成；联盟伙伴随政府投票，但主张维持现状的弃权并要价；在野党主张现状的反对
        int total = state.parliament_seats.Count;
        if (total == 0) return;
        string current = ConstitutionSystem.CurrentValue(constitution.clauses, agenda.clause);
        var coalition = new HashSet<string>(GetGoverningFactionIds(empire, state));
        // 政治协商：参加协商的友党像联盟伙伴一样参与议程——主张一致的推动，主张维持现状的保留意见、拖慢进度
        coalition.UnionWith(PartyBanSystem.GetConsultativeParties(empire).Select(party => party.GetID()));
        int support = 0, oppose = 0, reluctantPartners = 0;
        foreach ((FixedFaction faction, int seats) in Blocs(empire, state))
        {
            string position = ConstitutionSystem.PartyPosition(empire, PartySystem.LeaningOf(faction), agenda.clause);
            bool inGovernment = coalition.Contains(faction.GetID());
            if (position == agenda.target || inGovernment && position != current) support += seats;
            else if (inGovernment) reluctantPartners++;
            else if (position == current) oppose += seats;
        }
        float supportShare = support / (float)total;
        float opposeShare = oppose / (float)total;
        float threshold = ConstitutionSystem.AmendmentThreshold(empire);
        agenda.support = supportShare;
        agenda.threshold = threshold;
        agenda.stalled = supportShare < threshold;
        // 卡在二读太久(票数始终不够)就搁置，让政府改提别的议程，不能一条议程挂到换届
        if (!agenda.stalled) agenda.stalled_since = -1d;
        else if (agenda.stalled_since < 0d) agenda.stalled_since = World.world.getCurWorldTime();
        else if (Date.getYearsSince(agenda.stalled_since) >= StalledAgendaYears)
        {
            EventRecorder.RecordRoutine(empire, string.Format(LM.Get("government_agenda_shelved_history"), country,
                governing.Name, AgendaText(agenda, current)));
            state.government_agenda = null;
            return;
        }
        float gain = agenda.stalled ? 12f * supportShare / threshold : 34f * (1f - 0.4f * opposeShare);
        gain *= Mathf.Pow(0.7f, reluctantPartners);
        // 地方抗衡：在野党执政的行政区抵制中央议程(见 ProvincialPoliticsSystem)
        gain *= 0.6f + 0.4f * ProvincialPoliticsSystem.CoalitionProvinceShare(empire);
        // 执政党对官僚系统的控制力：职业文官不听党派调遣，分肥制下官员都是自己人
        gain *= CivilService(empire) switch
        {
            ConstitutionCivilService.Professional => 0.8f,
            ConstitutionCivilService.Spoils => 1.25f,
            _ => 1f
        };
        // 票数不够只能把议程推到二读，过不了最后表决
        agenda.progress = agenda.stalled
            ? Mathf.Max(agenda.progress, Mathf.Min(agenda.progress + gain, 80f))
            : Mathf.Min(100f, agenda.progress + gain);
        if (agenda.progress < 100f) return;
        FixedFaction sponsor = FindFaction(empire, agenda.party_id) ?? governing;
        if (ConstitutionSystem.AmendByGovernment(empire, agenda.clause, agenda.target, sponsor.GetID()))
            EventRecorder.RecordRoutine(empire, string.Format(LM.Get("government_agenda_passed_history"), country,
                sponsor.Name, AgendaText(agenda, current)));
        state.government_agenda = null;
    }

    // 换了执政党：新政府主张一致就接手上届议程(保留进度)，否则废止
    private static void HandOverAgenda(Empire empire, ConstitutionalEconomyState state, FixedFaction newParty)
    {
        GovernmentAgenda agenda = state.government_agenda;
        if (agenda == null || newParty == null || agenda.party_id == newParty.GetID()) return;
        ConstitutionData constitution = ConstitutionSystem.Get(empire);
        if (constitution?.clauses == null) return;
        string current = ConstitutionSystem.CurrentValue(constitution.clauses, agenda.clause);
        string position = ConstitutionSystem.PartyPosition(empire, PartySystem.LeaningOf(newParty), agenda.clause);
        string country = empire.GetEmpireFullName();
        if (position == agenda.target)
        {
            agenda.party_id = newParty.GetID();
            EventRecorder.RecordRoutine(empire, string.Format(LM.Get("government_agenda_continued_history"), country,
                newParty.Name, AgendaText(agenda, current)));
            return;
        }
        state.government_agenda = null;
        EventRecorder.RecordRoutine(empire, string.Format(LM.Get("government_agenda_abandoned_history"), country,
            newParty.Name, AgendaText(agenda, current)));
    }

    #endregion
}
