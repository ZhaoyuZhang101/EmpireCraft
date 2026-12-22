using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.AI.KingdomAI;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 议立新君(朝堂奏议)：皇帝驾崩，身后没有子孙、生前未立储君时，皇位不再按亲疏直接落到某位宗亲头上，
// 而是由朝廷议立——
//   ① 开列人选：议程官(首辅、丞相、中书令)召集群臣，从宗室里开列立亲(血缘最近)、立长(年长之君)、
//      立贤(最有声望)、立幼(年幼的近支)几位；
//   ② 廷议：各派按自己的盘算拥立——尊王、血脉看亲疏，文臣要长君贤君，权臣所在的一派想立幼主好把持朝政；
//      本派的人优先；
//   ③ 定策：太后降懿旨，没有太后由权臣、再没有由议程官拍板，多半从廷议多数，也会偏向对自己有利的人；
//   ④ 迎立：定下的人入继大统(继承人就位，下一次王位检查登基)。
// 皇族已无可立之人：天下无主、各地散伙，京城由权臣据而称帝(见 InterregnumSystem)；
// 周制天下、原始部落联盟等不裂土的群臣劝进——权臣、重臣，或由尊王、血脉派拥立一位宗室远支，劝进外姓即改朝换代，定策后直接即位。
// 每步隔一个月，空位约两个月。有议会、共和、选帝制、宪制保护皇位的帝国不走这条路，照继承法递补。
public static class SuccessionCouncilSystem
{
    public const string Elder = "elder", Kin = "kin", Worthy = "worthy", Young = "young",
        Cadet = "cadet", Minister = "minister", Acclaim = "acclaim", Commoner = "commoner", Union = "union";
    private const int StageMonths = 1, StaleMonths = 6, MaxAttempts = 3, AdultAge = 18, EnthroneMonths = 2;

    public static bool Applies(Kingdom kingdom)
    {
        if (kingdom?.data == null || kingdom.isRekt() || !kingdom.IsEmpire()) return false;
        Empire empire = kingdom.GetEmpire();
        Regime regime = kingdom.GetRegime();
        return empire?.data != null && regime != null && RegimeManager.IsMonarchy(regime.type) &&
               CourtSystem.Applies(empire) && !RepublicSystem.IsRepublic(empire) &&
               !HolyRomanSystem.IsElective(empire) && !ConstitutionalSuccessionSystem.ThroneBound(empire);
    }

    public static CourtSuccession Current(Empire empire) => empire?.data?.court?.succession;

    private static bool Vacant(Empire empire)
    {
        // 空位按人判(君主改纯数据后原版 king 恒为空，不能再拿它当空位，否则每轮都议立)
        return empire == null || !empire.EmperorPerson.Alive;
    }

    // 王位空缺时由继承检查调用(EmpireCraftKingdomBehCheckHeir.ResolveHeir)：议立未完返回空(皇位暂缺)，
    // 定策后返回迎立的人；handled 为假(屡次迎立不成)时照原来的继承顺序递补
    public static (Actor actor, string relation, bool handled) Resolve(Kingdom core, PersonalClanIdentity predecessor)
    {
        Empire empire = core.GetEmpire();
        CourtState state = CourtSystem.State(empire);
        if (state == null || predecessor == null || World.world == null) return (null, "", false);
        CourtSuccession council = state.succession;
        if (council == null || council.predecessor != predecessor.id)
        {
            state.succession = new CourtSuccession
            {
                predecessor = predecessor.id, stage = -1, stage_time = World.world.getCurWorldTime()
            };
            return (null, "", true);
        }
        if (council.gave_up) return (null, "", false);
        if (council.stage < 2) return (null, "", true);
        Actor chosen = ChosenActor(council);
        if (chosen?.data != null && !chosen.isRekt() && chosen.isAlive() && !EmpireCraftKingdomBehCheckHeir.BarredBySex(core, chosen))
            return (chosen, CourtCustoms.Text("court_succession_relation", empire).ColorString(pColor: new Color(0.95f, 0.76f, 0.29f)), true);
        // 迎立的人没等到登基就死了，或是不立女主的国定了女子(旧档)：重新议立
        council.attempts++;
        council.gave_up = council.attempts >= MaxAttempts;
        council.stage = -1;
        council.chosen = -1;
        council.chosen_actor = -1L;
        return (null, "", !council.gave_up);
    }

    // 议立期间不从虚拟族谱里直接落成继承人(见 EmpireCraftKingdomBehCheckKing)
    public static bool InSession(Kingdom kingdom)
    {
        if (!Applies(kingdom)) return false;
        Empire empire = kingdom.GetEmpire();
        CourtSuccession council = Current(empire);
        return council != null && !council.gave_up && Vacant(empire);
    }

    #region 每月推进(RoyalHouseSystem.Tick)

    public static void Monthly()
    {
        if (ModClass.EMPIRE_MANAGER == null || World.world == null) return;
        double now = World.world.getCurWorldTime();
        foreach (Empire empire in ModClass.EMPIRE_MANAGER.ToList())
        {
            CourtState state = empire?.data?.court;
            CourtSuccession council = state?.succession;
            if (council == null) continue;
            if (!Vacant(empire) || !Applies(empire.CoreKingdom) || council.gave_up)
            {
                if (!Vacant(empire) || !Applies(empire.CoreKingdom)) state.succession = null;
                continue;
            }
            if (council.stage >= 2)
            {
                // 定了人两个月还没登基(玩家截图：迎立外姓重臣入继大统，却一直没有皇帝上位)：直接扶上去
                Actor chosen = Date.getMonthsSince(council.stage_time) >= EnthroneMonths ? ChosenActor(council) : null;
                if (chosen?.data != null && chosen.isAlive() &&
                    !chosen.isRekt() && !EmpireCraftKingdomBehCheckHeir.BarredBySex(empire.CoreKingdom, chosen) &&
                    // 劝进外姓：封前朝宗室奉祀，不清除(见 FallenDynastySystem)
                    FallenDynastySystem.Expect(empire, FallenDynastySystem.Mode.Acclaimed, () => empire.InstallHeadOfState(chosen)))
                {
                    LogService.LogInfo($"[EmpireCraft][议立] {empire.GetEmpireFullName()} 定策后迟迟未登基，直接扶 {chosen.getName()} 即位");
                    state.succession = null;
                    continue;
                }
                // 定了人却迟迟没能登基：作罢，照原来的继承顺序递补
                if (Date.getMonthsSince(council.stage_time) >= StaleMonths) council.gave_up = true;
                continue;
            }
            if (council.stage >= 0 && Date.getMonthsSince(council.stage_time) < StageMonths) continue;
            switch (council.stage)
            {
                case -1:
                    Open(empire, state, council, now);
                    break;
                case 0:
                    Debate(empire, state, council, now);
                    break;
                case 1:
                    Decide(empire, state, council, now, -1);
                    break;
            }
        }
    }

    #endregion

    #region ① 开列人选

    private static void Open(Empire empire, CourtState state, CourtSuccession council, double now)
    {
        Kingdom core = empire.CoreKingdom;
        PersonalClanIdentity predecessor = SpecificClanManager.getPerson(council.predecessor);
        council.candidates = new List<CourtSuccessionCandidate>();
        council.backing = new Dictionary<string, int>();
        council.weights = new Dictionary<string, float>();
        council.chosen = -1;
        council.chosen_actor = -1L;
        council.outsider = false;
        if (predecessor != null) Nominate(core, predecessor, council.candidates);
        // 宗室里开列不出人：远支宗亲入谱再开列一次(见 EmpireCraftKingdomBehCheckHeir.EnsureKinsman)，不轻易"皇族绝嗣、天下无主"
        if (council.candidates.Count == 0 && predecessor != null)
        {
            EmpireCraftKingdomBehCheckHeir.EnsureKinsman(core, predecessor, force: true);
            Nominate(core, predecessor, council.candidates);
        }
        if (council.candidates.Count == 0)
        {
            council.outsider = true;
            NominateOutsiders(empire, core, council.candidates);
            // 皇族绝嗣、天下无主：京城由权臣重臣(没有就京城官员)据而称帝，各地散伙(见 InterregnumSystem)
            CourtSuccessionCandidate first = council.candidates.FirstOrDefault(candidate => candidate.basis != Commoner) ??
                                             council.candidates.FirstOrDefault();
            // 权臣重臣没有实体的(纯净地图)：京城要由他据而称帝，这时落成。先判裂不裂得了土(政体、不许自立)，裂得了才落成；
            // 落成了却没裂成(京城立不上)的当场并回人口，不带着官职白留在地图上(以前先落成后判)
            Actor strongman = null;
            bool fresh = false;
            if (first != null && MayFracture(empire) && !SecessionGate.Forbids())
            {
                if (first.basis == Commoner)
                {
                    strongman = Enthrone(empire, core, first);
                    fresh = strongman != null;
                }
                else
                {
                    strongman = CandidateActor(first);
                    if (strongman == null)
                    {
                        strongman = CandidateActor(first, realize: true, actor => actor?.data != null && !actor.isRekt() && actor.isAlive());
                        fresh = strongman != null;
                    }
                }
            }
            if (InterregnumSystem.TryFracture(empire, predecessor, strongman))
            {
                state.succession = null;
                return;
            }
            PersonRef.Release(strongman, fresh);
        }
        // 分治的另一朝皇帝同出一宗：可迎立他兼承大统，两朝复归一统(见 EmpirePartitionSystem)
        if (EmpirePartitionSystem.CanUnite(empire, out Empire twin))
            council.candidates.Insert(0, new CourtSuccessionCandidate
            {
                actor = twin.EmperorPerson.Id, name = twin.EmperorPerson.Name, basis = Union, age = twin.EmperorPerson.Age,
                kinship = 4
            });
        if (council.candidates.Count == 0)
        {
            council.gave_up = true;
            return;
        }
        council.stage = 0;
        council.stage_time = now;
        // 召集人按人认(纯净地图下议程官、权臣多半没有实体)
        PersonView setter = CourtSystem.AgendaSetterPerson(empire);
        if (!setter.Alive) setter = CourtSystem.MinisterPerson(empire);
        string convener = setter.Alive ? setter.Name : CourtCustoms.Text("court_succession_convener", empire);
        string names = string.Join(LM.Get("list_separator"), council.candidates.Select(Describe));
        string text = string.Format(CourtCustoms.Text(council.outsider ? "court_succession_open_acclaim" : "court_succession_open", empire),
            convener, names);
        Publish(empire, state, text);
    }

    // 绝嗣裂土适不适用(同 InterregnumSystem.Applies，那边是私有的)：君主制、不是共和与禅让推举、不是周制与原始政体、
    // 没有可迎立的分治同宗。只用来决定要不要为据京称帝落成人，裂不裂仍由 InterregnumSystem.TryFracture 定
    private static bool MayFracture(Empire empire)
    {
        Kingdom core = empire?.CoreKingdom;
        if (core == null || core.isRekt() || RepublicSystem.IsRepublic(empire) || ShanrangSystem.Elective(empire)) return false;
        RegimeType? type = core.GetRegime()?.type;
        if (type == null || type == RegimeType.ZhouFeudalism || RegimeManager.IsPrimitive(type) || !RegimeManager.IsMonarchy(type))
            return false;
        return !EmpirePartitionSystem.CanUnite(empire, out _);
    }

    // 宗室人选：立亲、立长、立贤、立幼各一位(同一人不重复)
    private static void Nominate(Kingdom core, PersonalClanIdentity predecessor, List<CourtSuccessionCandidate> result)
    {
        List<(PersonalClanIdentity person, int kinship)> pool = EmpireCraftKingdomBehCheckHeir.CollateralPool(core, predecessor);
        if (pool.Count == 0) return;
        int nearest = pool.Min(item => item.kinship);
        var used = new HashSet<long>();
        void Add((PersonalClanIdentity person, int kinship) item, string basis)
        {
            if (item.person == null || !used.Add(item.person.id)) return;
            result.Add(new CourtSuccessionCandidate
            {
                identity = item.person.id, name = item.person._actor?.getName() ?? item.person.name ?? "",
                basis = basis, age = item.person.age, kinship = item.kinship
            });
        }
        // 立亲：血缘最近的，近支里先挑成年、年长的
        Add(pool.Where(item => item.kinship == nearest).OrderByDescending(item => item.person.age >= AdultAge)
            .ThenByDescending(item => item.person.age).ThenBy(item => item.person.id).First(), Kin);
        // 立长：近支(最近的再往外两代以内)里年纪最大的成年人(六十以下)
        var elder = pool.Where(item => item.kinship <= nearest + 2 && item.person.age >= AdultAge && item.person.age <= 60)
            .OrderByDescending(item => item.person.age).ThenBy(item => item.kinship).FirstOrDefault();
        if (elder.person != null) Add(elder, Elder);
        // 立贤：近支里有声望的成年人(虚拟族人按并回人口时记下的声望折算，见 VirtualGenealogySystem.VirtualRenown)
        var worthy = pool.Where(item => item.kinship <= nearest + 3 && item.person.age >= AdultAge && Merit(item.person) > 0)
            .OrderByDescending(item => Merit(item.person)).FirstOrDefault();
        if (worthy.person != null) Add(worthy, Worthy);
        // 立幼：近支里五到十五岁的
        var young = pool.Where(item => item.kinship <= nearest + 2 && item.person.age >= 5 && item.person.age < 16)
            .OrderBy(item => item.kinship).ThenBy(item => item.person.age).FirstOrDefault();
        if (young.person != null) Add(young, Young);
    }

    private static int Merit(PersonalClanIdentity person)
    {
        if (KinRoster.Virtual(person)) return VirtualGenealogySystem.VirtualRenown(person);
        Actor actor = person?.is_virtual == false ? person._actor : null;
        return actor?.data == null || actor.isRekt() ? 0 : actor.renown;
    }

    // 皇族无人可继：权臣、两位声望最高的重臣，尊王一派可拥立一位宗室远支(从都城人口里认一位，改用皇族的姓)
    private static void NominateOutsiders(Empire empire, Kingdom core, List<CourtSuccessionCandidate> result)
    {
        var used = new HashSet<long>();
        // 外姓人选按人认：有实体的记单位编号；纯净地图下没有实体的权臣、阁员记族谱身份，迎立时才落成(见 Enthrone)
        void Add(PersonView person, string basis)
        {
            if (!person.Alive || !person.Adult || person.Id <= 0 || BarredBySex(core, person) || !used.Add(person.Id)) return;
            bool body = person.Body != null;
            if (!body && person.Identity == null) return;
            result.Add(new CourtSuccessionCandidate
            {
                actor = body ? person.Id : -1L, identity = body ? -1L : person.Identity.id, name = person.Name, basis = basis,
                age = person.Age, kinship = 99
            });
        }
        Add(CourtSystem.MinisterPerson(empire), Minister);
        foreach (PersonView person in CourtSystem.CouncilPeople(empire).Concat(empire.GetCabinetPeople())
                     .Where(person => person.Alive && person.Adult)
                     .OrderByDescending(person => person.Renown).Take(4))
        {
            if (result.Count(candidate => candidate.basis == Acclaim) >= 2) break;
            Add(person, Acclaim);
        }
        // 不再从都城百姓里认一位"宗室远支"：宗室人选只从世系里真实的支脉开列(见 Nominate)，那里都没人就是真的绝嗣
        if (result.Count == 0 && core.capital != null)
            result.Add(new CourtSuccessionCandidate
            {
                name = LM.Get("court_succession_commoner_name"), basis = Commoner, age = 0, kinship = 99
            });
    }

    #endregion

    #region ② 廷议

    private static void Debate(Empire empire, CourtState state, CourtSuccession council, double now)
    {
        List<FixedFaction> factions = CourtSystem.Factions(empire);
        Dictionary<FixedFaction, float> weights = CourtSystem.Weights(empire, factions);
        PersonView minister = CourtSystem.MinisterPerson(empire);
        council.backing.Clear();
        council.weights.Clear();
        var items = new List<string>();
        foreach (FixedFaction faction in factions)
        {
            int best = -1;
            float bestScore = float.MinValue;
            for (int i = 0; i < council.candidates.Count; i++)
            {
                float score = Backing(faction, council.candidates[i], minister, council.outsider);
                if (score <= bestScore) continue;
                bestScore = score;
                best = i;
            }
            if (best < 0) continue;
            council.backing[faction.GetID()] = best;
            council.weights[faction.GetID()] = weights.TryGetValue(faction, out float weight) ? weight : 0f;
            items.Add(string.Format(CourtCustoms.Text("court_succession_debate_item", empire), faction.Name, council.candidates[best].name));
        }
        // 在朝的大家族也拥立一人(见 GentrySystem.BackSuccession)
        GentrySystem.BackSuccession(empire, council, items);
        council.stage = 1;
        council.stage_time = now;
        if (items.Count > 0)
            Publish(empire, state, string.Format(CourtCustoms.Text("court_succession_debate", empire), string.Join("，", items)));
    }

    // 人选、权臣按人认(纯净地图下没有实体的权臣、阁员也算派系、名望)
    private static float Backing(FixedFaction faction, CourtSuccessionCandidate candidate, PersonView minister, bool council_outsider)
    {
        PersonView person = CandidateView(candidate);
        bool legitimist = faction.Type is FactionType.尊王 or FactionType.血脉;
        float score = Random.Range(0f, 8f);
        if (person.Alive && FactionPeople.FactionOf(person) == faction) score += 25f;
        switch (candidate.basis)
        {
            case Union:
                // 另一朝皇帝同出一宗，按从兄弟一支算亲疏；本朝还有近支宗亲时多立近支，只剩远支或无人可立时才兼承大统
                return score - 4f * (legitimist ? 12f : 6f) + 20f + (council_outsider ? 40f : 0f);
            case Cadet:
                return score + (legitimist || faction.Type == FactionType.神权 ? 45f : 5f);
            case Commoner:
                return score;
            case Minister:
            case Acclaim:
                if (legitimist) score -= 20f;
                if (person.Alive && CorpsSystem.IsGeneral(person) && faction.Type is FactionType.攘夷 or FactionType.僭主) score += 20f;
                if (candidate.basis == Minister && minister.Alive && FactionPeople.FactionOf(minister) == faction) score += 30f;
                return score + (person.Alive ? person.Renown : 0) * 0.05f;
        }
        score -= Mathf.Min(candidate.kinship, 12) * (legitimist ? 12f : 6f);
        bool adult = candidate.age >= AdultAge;
        bool regencyFaction = minister.Alive && FactionPeople.FactionOf(minister) == faction;
        if (adult)
            score += faction.Type switch
            {
                FactionType.绥靖 => 18f,
                FactionType.攘夷 or FactionType.僭主 => 15f,
                FactionType.诸侯 or FactionType.自治 => 6f,
                _ => 12f
            };
        else score += regencyFaction ? 40f : -8f;
        if (candidate.basis == Worthy) score += faction.Type == FactionType.绥靖 ? 15f : 6f;
        if (candidate.basis == Kin && legitimist) score += 6f;
        // 诸侯、自治派不想要强君：年长有为的扣一点
        if (adult && candidate.basis is Elder or Worthy && faction.Type is FactionType.诸侯 or FactionType.自治) score -= 6f;
        return score;
    }

    #endregion

    #region ③ 定策、④ 迎立

    // 定策者按人物视图认：太后没有实体的不落成(以前一问就落成，界面上看一眼定策者也会)
    public static (PersonView decider, string role) Decider(Empire empire)
    {
        PersonView dowager = empire != null ? empire.EmpressDowagerForCouncil() : default;
        if (dowager.Alive) return (dowager, "dowager");
        // 宦官掌着禁军的由他定策，偏立年幼的(见 EunuchCoup)
        PersonView eunuch = empire != null ? EunuchCoup.Commander(empire) : default;
        if (eunuch.Alive) return (eunuch, "eunuch");
        // 权臣、议程官按人认(纯净地图下没有实体的也定得了策；有小人的模式只认地图上的，同以前)
        PersonView minister = empire != null ? CourtSystem.MinisterPerson(empire) : default;
        if (minister.Alive) return (minister, "minister");
        PersonView setter = empire != null ? CourtSystem.AgendaSetterPerson(empire) : default;
        return setter.Alive ? (setter, "regent") : (default, "court");
    }

    // 各人选的廷议支持率(0~100)
    public static float Support(CourtSuccession council, int index)
    {
        float total = council.weights.Values.Sum();
        if (total <= 0f) return 0f;
        return council.backing.Where(pair => pair.Value == index)
            .Sum(pair => council.weights.TryGetValue(pair.Key, out float weight) ? weight : 0f) / total * 100f;
    }

    // 定策；forced ≥ 0 时直接立这一位(神力钦定)
    private static void Decide(Empire empire, CourtState state, CourtSuccession council, double now, int forced)
    {
        // 定策者按人物视图认(没有实体的太后也定得了策，名字照族谱)
        PersonView decider = default;
        string role = "god";
        if (forced < 0) (decider, role) = Decider(empire);
        bool ambitious = CourtSystem.MinisterPerson(empire).Alive &&
                         (empire.data.powerful_minister_progress >= 20 || Random.value < 0.5f);
        bool benevolent = role == "dowager" && Random.value < 0.3f;
        string deciderFaction = decider.Alive ? FactionPeople.FactionOf(decider)?.GetID() : null;
        var order = Enumerable.Range(0, council.candidates.Count).OrderByDescending(index =>
        {
            if (forced >= 0) return index == forced ? 1f : 0f;
            CourtSuccessionCandidate candidate = council.candidates[index];
            float score = Support(council, index) + Random.Range(0f, 10f);
            bool young = candidate.basis is Kin or Elder or Worthy or Young && candidate.age < AdultAge;
            if (candidate.basis == Union && role is "dowager" or "minister" or "eunuch") score -= 15f;
            switch (role)
            {
                case "eunuch":
                    if (young) score += EunuchCoup.YoungBonus;
                    break;
                case "dowager":
                    // 立幼主便于太后临朝称制；贤后从众
                    if (!benevolent && young) score += 25f;
                    break;
                case "minister":
                    if (ambitious && young) score += 35f;
                    if (IsCandidate(candidate, decider)) score += 60f;
                    break;
                case "regent":
                    if (deciderFaction != null && council.backing.TryGetValue(deciderFaction, out int backed) && backed == index)
                        score += 20f;
                    if (IsCandidate(candidate, decider)) score += 30f;
                    break;
            }
            return score;
        }).ToList();
        Kingdom core = empire.CoreKingdom;
        foreach (int index in order)
        {
            CourtSuccessionCandidate candidate = council.candidates[index];
            if (candidate.basis == Union)
            {
                if (!EmpirePartitionSystem.CanUnite(empire, out Empire heirEmpire)) continue;
                string unionText = string.Format(CourtCustoms.Text("court_succession_decided_" + role, empire), decider.Name,
                    heirEmpire.EmperorPerson.Name);
                Publish(empire, state, unionText);
                state.succession = null;
                EmpirePartitionSystem.Reunite(empire, heirEmpire);
                return;
            }
            Actor actor = Enthrone(empire, core, candidate);
            // 不立女主的国不迎立女子(人选开列时已筛过，这里防旧档里开列好的名单和神力钦定)
            if (actor?.data == null || actor.isRekt() || !actor.isAlive() ||
                EmpireCraftKingdomBehCheckHeir.BarredBySex(core, actor)) continue;
            council.chosen = index;
            council.chosen_actor = actor.id;
            council.decider = decider.Name;
            council.decider_role = role;
            council.stage = 2;
            council.stage_time = now;
            candidate.name = actor.getName();
            PrinceStruggleSystem.Note(core, actor, council.outsider && candidate.basis != Cadet
                ? PrinceStruggleSystem.NoteAcclaimed : PrinceStruggleSystem.NoteCourtChoice);
            string text = string.Format(CourtCustoms.Text("court_succession_decided_" + role, empire), council.decider, actor.getName());
            Publish(empire, state, text);
            // 大家族拥立的人选立了有拥立之功(见 GentrySystem.OnEnthroned)
            GentrySystem.OnEnthroned(empire, council);
            // 劝进外姓：直接即位(以前立为继承人等王位检查，外姓重臣常常登不了基，皇位一直空着)
            // 前朝宗室封公奉祀，不清除(见 FallenDynastySystem)
            if (council.outsider && candidate.basis != Cadet &&
                FallenDynastySystem.Expect(empire, FallenDynastySystem.Mode.Acclaimed, () => empire.InstallHeadOfState(actor)))
            {
                state.succession = null;
                return;
            }
            // 继承人就位，下一次王位检查即登基
            core.SetHeir(actor);
            return;
        }
        council.attempts++;
        council.gave_up = council.attempts >= MaxAttempts;
        council.stage = -1;
    }

    // 落成人选：宗室族人从族谱落成实体，远支从都城人口里认一位，外姓用现成的人。
    // 纯净地图下远支、庶民不从人口生成实体：记一位新人入谱(远支编进皇族)，这时从族谱落成，即位后由王位检查并回(见 RoleRecruit)
    private static Actor Enthrone(Empire empire, Kingdom core, CourtSuccessionCandidate candidate)
    {
        switch (candidate.basis)
        {
            case Cadet:
                return VirtualGenealogySystem.SpawnCadet(core, empire.EmpireSpecificClan);
            case Commoner:
            {
                Actor official = core.capital == null ? null : RoleRecruit.Body(core.capital, core, out _);
                if (EmpireCraftKingdomBehCheckHeir.BarredBySex(core, official)) official.data.sex = ActorSex.Male;
                return official;
            }
        }
        // 宗室族人这时落成，照定策那边的规矩复核(在世、不立女主的国不是女子)，不合格的当场并回人口，定策照原顺序换下一位
        return CandidateActor(candidate, realize: true,
            actor => actor?.data != null && !actor.isRekt() && actor.isAlive() && !EmpireCraftKingdomBehCheckHeir.BarredBySex(core, actor));
    }

    // 定了的人选(按单位编号记)：纯净地图下办事租约过了会并回人口(见 CourtBodies)——按族谱认回来，要扶上去时才落成，编号跟到新实体
    private static Actor ChosenActor(CourtSuccession council)
    {
        long id = council.chosen_actor, identity = -1L;
        Actor actor = PersonRef.Resolve(ref id, ref identity, realize: true);
        if (actor != null) council.chosen_actor = id;
        return actor;
    }

    // 人选的人物视图(不落成)：外姓有实体的按单位编号，宗室与没有实体的外姓按族谱身份
    // (外姓开列时有实体、后来并回了人口的，按单位编号在族谱里认回来)
    private static PersonView CandidateView(CourtSuccessionCandidate candidate)
    {
        if (candidate == null) return default;
        if (candidate.actor > 0)
        {
            Actor actor = World.world.units.get(candidate.actor);
            if (actor?.data != null && !actor.isRekt()) return PersonView.Of(actor);
            PersonalClanIdentity folded = SpecificClanManager.PersonByActorId(candidate.actor);
            return folded != null && folded.is_alive ? PersonView.Of(folded) : default;
        }
        PersonalClanIdentity person = candidate.identity > 0 ? SpecificClanManager.getPerson(candidate.identity) : null;
        return person == null ? default : PersonView.Of(person);
    }

    // 人选是不是这个人(定策者自立)
    private static bool IsCandidate(CourtSuccessionCandidate candidate, PersonView person)
    {
        if (!person.Alive || candidate == null) return false;
        if (candidate.actor > 0) return candidate.actor == person.Id;
        return candidate.identity > 0 && person.Identity != null && candidate.identity == person.Identity.id;
    }

    // 不立女主的国不迎立女子(按人认：没有实体的看族谱性别)
    private static bool BarredBySex(Kingdom core, PersonView person) =>
        person.Body != null ? EmpireCraftKingdomBehCheckHeir.BarredBySex(core, person.Body)
            : EmpireCraftKingdomBehCheckHeir.MaleOnlyThrone(core) && !person.Male;

    private static Actor CandidateActor(CourtSuccessionCandidate candidate, bool realize = false,
        global::System.Func<Actor, bool> fit = null)
    {
        if (candidate == null) return null;
        if (candidate.actor > 0)
        {
            // 并回了人口的外姓按族谱认回(realize 才落成，编号跟到新实体)
            long id = candidate.actor, identity = candidate.identity;
            Actor actor = PersonRef.Resolve(ref id, ref identity, realize);
            if (actor != null) candidate.actor = id;
            return actor;
        }
        if (candidate.identity <= 0) return null;
        PersonalClanIdentity person = SpecificClanManager.getPerson(candidate.identity);
        if (person == null || !person.is_alive) return null;
        if (realize) return KinRoster.RealizeFirst(new[] { person }, fit, 1);
        return person.is_virtual ? null : person._actor;
    }

    // 神力钦定：开列人选后、定策前直接立其中一位
    public static bool GodChoose(Empire empire, int index)
    {
        CourtState state = CourtSystem.State(empire);
        CourtSuccession council = state?.succession;
        if (council == null || council.stage < 0 || council.stage >= 2 || index < 0 || index >= council.candidates.Count)
            return false;
        Decide(empire, state, council, World.world.getCurWorldTime(), index);
        return council.stage == 2;
    }

    #endregion

    // 人选的称呼：名字(立亲/立长……，亲疏，年龄)
    public static string Describe(CourtSuccessionCandidate candidate)
    {
        string basis = LM.Get("court_succession_basis_" + candidate.basis);
        if (candidate.basis is Cadet or Commoner) return $"{candidate.name}({basis})";
        string relation = candidate.basis switch
        {
            Minister or Acclaim => LM.Get("court_succession_kin_outsider"),
            Union => LM.Get("court_succession_kin_union"),
            _ => KinLabel(candidate.kinship)
        };
        return string.Format(LM.Get("court_succession_candidate"), candidate.name, basis, relation, candidate.age);
    }

    public static string KinLabel(int kinship) => LM.Get(kinship switch
    {
        <= 2 => "court_succession_kin_2",
        3 => "court_succession_kin_3",
        4 => "court_succession_kin_4",
        <= 6 => "court_succession_kin_near",
        _ => "court_succession_kin_far"
    });

    // 朝局纪事 + 世界日志 + 史书(空位期间写进先帝那一朝的末尾，见 HistoryRecordSystem.RecordHistory)
    private static void Publish(Empire empire, CourtState state, string text)
    {
        state.log.Insert(0, new CourtLogEntry { time = World.world?.getCurWorldTime() ?? 0d, text = text });
        if (state.log.Count > 8) state.log.RemoveRange(8, state.log.Count - 8);
        TranslateHelper.LogEventMessage(text, empire.CoreKingdom);
    }
}
