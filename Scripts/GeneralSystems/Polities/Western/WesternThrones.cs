using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.AI.KingdomAI;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;
using Custom = EmpireCraft.Scripts.GeneralSystems.WesternThroneRules.Custom;

namespace EmpireCraft.Scripts.GeneralSystems;

// 西方六种文化各自的传位(用户 2026-12-27 "照这张表开工"；数值见 WesternThroneRules.json)：
//   日耳曼、法兰克早期诸子分国；斯拉夫兄弟轮位、族中长者迁坐大位；希腊生前立共治皇帝，没立的将军可能夺位；
//   罗马皇帝指定或收养，没有指定的各军拥立主将；维京从王族成年男子里推举。推行封建契约、中央集权、封建化后改长子继承。
// 改过继承法的国家(手工、诉求)照改过的来；强者继承、选帝、教宗国不归这里管
public static class WesternThrones
{
    private static WesternThroneRules Rules => WesternThroneRules.Config;
    private static bool Alive(Kingdom kingdom) => kingdom?.data != null && !kingdom.isRekt();
    private static bool Alive(City city) => city?.data != null && !city.isRekt();

    #region 哪一种

    // 本国文化该用的传位，不看有没有改过继承法
    private static Custom Native(Kingdom kingdom)
    {
        if (!Alive(kingdom)) return Custom.None;
        Empire empire = kingdom.GetEmpire();
        // 别人的成员国跟着宗主安排，不在这里
        if (empire != null && empire.CoreKingdom != kingdom) return Custom.None;
        bool principate = empire != null && empire.IsPrincipate();
        if (!principate && !WesternRealm.Applies(kingdom) || PapacySystem.ElectsRuler(kingdom) || HolyRomanSystem.IsElective(empire)) return Custom.None;
        string culture = CultureService.GetRealmCulture(kingdom);
        // 城邦共和国照旧推举首领，不传给家里人；行了元首制的，或是希腊的帝国，才有君位可传
        if (!principate && kingdom.GetRegime()?.type == RegimeType.ClassicalRepublic && !(culture == "Hellenic" && empire != null)) return Custom.None;
        string line = CultureService.GetInstitutionCulture(kingdom);
        return WesternThroneRules.Of(culture, InstitutionSystem.IsEnacted(line, "western_feudal_contract"),
            InstitutionSystem.IsEnacted(line, "western_centralized_monarchy"), !principate && (kingdom.GetRegime()?.type == RegimeType.Feudalism || InstitutionSystem.IsEnacted(line, "western_feudalization")));
    }

    public static Custom Of(Kingdom kingdom)
    {
        Custom custom = Native(kingdom);
        if (custom == Custom.None) return custom;
        KingdomExtension.KingdomExtraData data = kingdom.GetOrCreate();
        return data.west_own_law || kingdom.GetSuccessionLaw() == SuccessionLawType.强者继承法 ? Custom.None : custom;
    }

    // 继承法跟着本家规矩走。上回定的和眼下的对不上，就是别处改过，从此不再动它；
    // 旧档头一回见到时已不是嫡长子的，也当改过
    private static void SyncLaw(Kingdom kingdom)
    {
        Custom custom = Native(kingdom);
        if (custom == Custom.None) return;
        KingdomExtension.KingdomExtraData data = kingdom.GetOrCreate();
        SuccessionLawType now = kingdom.GetSuccessionLaw(), law = WesternThroneRules.LawOf(custom);
        if (data.west_own_law || now == SuccessionLawType.强者继承法) return;
        if (data.west_law < 0 ? now != SuccessionLawType.嫡长子继承法 && now != law : now != (SuccessionLawType)data.west_law)
        {
            data.west_own_law = true;
            return;
        }
        data.west_law = (int)law;
        if (now == law) return;
        if (kingdom.GetRegime() is { } regime) regime.SetSuccessionLaw(law);
        if (kingdom.GetSuccessionLaw() != law) kingdom.SetSuccessionLaw(law);
        LogService.LogInfo($"[EmpireCraft][西方传位] {kingdom.GetKingdomName()} 用{custom}：{law}");
    }

    #endregion

    #region 次序

    // 轮位、共治、推举的次序(只列人，合不合格由调用方复核)；别的规矩照继承法，返回空
    public static IEnumerable<PersonalClanIdentity> Order(Kingdom kingdom, PersonalClanIdentity parent,
        Func<List<PersonalClanIdentity>> children, Func<List<(PersonalClanIdentity person, int kinship)>> kin)
    {
        switch (Of(kingdom))
        {
            case Custom.Rota: return Rota(parent, children(), kin());
            case Custom.Colleague:
                int reign = Reign(kingdom);
                return children().Where(child => child.sex == ActorSex.Male).OrderByDescending(child => child.age <= reign)
                    .ThenByDescending(child => child.age).ThenBy(child => child.id);
            case Custom.Acclaim:
                List<CorpsData> corps = CorpsSystem.Of(kingdom);
                double total = Math.Max(1d, corps.Sum(item => Math.Max(0f, item.strength)));
                double Worth(PersonalClanIdentity person)
                {
                    PersonView view = PersonView.Of(person);
                    double own = corps.Where(item => CorpsSystem.GeneralView(item).Identity?.id == person.id).Sum(item => Math.Max(0f, item.strength));
                    return Rules.Acclaim(view.Renown, own / total);
                }
                return kin().Select(item => item.person).Where(person => person.sex == ActorSex.Male && person.age >= 16)
                    .Select(person => (person, worth: Worth(person))).OrderByDescending(item => item.worth).ThenByDescending(item => item.person.age)
                    .ThenBy(item => item.person.id).Select(item => item.person).ToList();
            default: return Enumerable.Empty<PersonalClanIdentity>();
        }
    }

    // 弟弟按长幼 → 长兄之子、次兄之子……(先君自己的儿子按先君的排行插在中间) → 族中辈分高、年纪大的
    private static List<PersonalClanIdentity> Rota(PersonalClanIdentity parent, List<PersonalClanIdentity> children,
        List<(PersonalClanIdentity person, int kinship)> kin)
    {
        PersonalClanIdentity father = parent.father > 0 ? SpecificClanManager.getPerson(parent.father) : null;
        List<PersonalClanIdentity> brothers = father == null ? new List<PersonalClanIdentity> { parent }
            : SpecificClanManager.getChildren(father).Select(item => item.Item2).Where(child => child != null && child.sex == ActorSex.Male)
                .OrderBy(child => child.rank).ThenBy(child => child.id).ToList();
        if (brothers.All(brother => brother.id != parent.id)) brothers.Add(parent);
        var line = brothers.Where(brother => brother.id != parent.id && brother.is_alive).ToList();
        foreach (PersonalClanIdentity brother in brothers)
            line.AddRange((brother.id == parent.id ? children : SpecificClanManager.getChildren(brother).Select(item => item.Item2))
                .Where(son => son is { is_alive: true, sex: ActorSex.Male }).OrderByDescending(son => son.age).ThenBy(son => son.id));
        line.AddRange(kin.Where(item => item.person.sex == ActorSex.Male).OrderBy(item => Generation(item.person))
            .ThenByDescending(item => item.person.age).ThenBy(item => item.person.id).Select(item => item.person));
        return line.GroupBy(person => person.id).Select(group => group.First()).ToList();
    }

    // 往上数得到几代祖先：越少辈分越高
    private static int Generation(PersonalClanIdentity person) => EmpireCraftKingdomBehCheckHeir.Ancestors(person).Count;

    // 在位几年(换君那年记下的；没记过按原版的即位时间)
    private static int Reign(Kingdom kingdom)
    {
        double since = kingdom.GetOrCreate().west_throne_since;
        if (since < 0d) since = kingdom.data.timestamp_king_rule;
        return since < 0d ? 0 : Date.getYearsSince(since);
    }

    #endregion

    #region 每年：定继承法、立共治、收养、看争位打出结果没有

    public static void Yearly()
    {
        foreach (Kingdom kingdom in World.world.kingdoms.list.ToList())
        {
            if (!Alive(kingdom)) continue;
            try
            {
                if (kingdom.GetOrCreate().west_claim_of >= 0L) Settle(kingdom);
                if (!Alive(kingdom)) continue;
                SyncLaw(kingdom);
                Custom custom = Of(kingdom);
                PersonView ruler = kingdom.RulerPerson();
                if (custom == Custom.None || !ruler.Alive || ruler.Identity == null) continue;
                KingdomExtension.KingdomExtraData data = kingdom.GetOrCreate();
                if (data.west_throne_ruler != ruler.Identity.id)
                {
                    if (data.west_throne_ruler >= 0L && SpecificClanManager.getPerson(data.west_throne_ruler) is { } before)
                        LogService.LogInfo($"[EmpireCraft][西方换君] {Date.getYear(World.world.getCurWorldTime())}年 {CultureService.GetRealmCulture(kingdom)} {kingdom.GetKingdomName()} " +
                                           $"{custom} {before.name} → {ruler.Name}，{(SpecificClanManager.SameLineage(before._specificClan, ruler.Identity._specificClan) ? "同家" : "换家")}，前任{(before.is_alive ? "在世" : "已故")}、本宗在世 {before._specificClan?.LivingPeople.Count ?? 0}，{kingdom.cities.Count} 城");
                    data.west_throne_since = data.west_throne_ruler < 0L ? kingdom.data.timestamp_king_rule : World.world.getCurWorldTime();
                    data.west_throne_ruler = ruler.Identity.id;
                }
                if (custom == Custom.Colleague) NameColleague(kingdom, ruler);
                else if (custom == Custom.Adoption) NameSuccessor(kingdom, ruler);
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][西方传位] {kingdom.data?.name} 年结失败: {exception}");
            }
        }
    }

    private static bool HasSuccessor(Kingdom kingdom) => kingdom.HasDesignatedHeir() && kingdom.DesignatedHeirPerson().Alive;

    private static List<PersonalClanIdentity> Sons(PersonalClanIdentity ruler) => SpecificClanManager.getChildren(ruler).Select(item => item.Item2)
        .Where(son => son is { is_alive: true, disinherited: false, sex: ActorSex.Male } && !RealisticAgeSystem.Overdue(son) &&
                      !EmpireCraftKingdomBehCheckHeir.InJail(son) && !KingdomRulers.IsRuler(PersonView.Of(son))).ToList();

    private static void NameColleague(Kingdom kingdom, PersonView ruler)
    {
        int reign = Reign(kingdom);
        if (HasSuccessor(kingdom) || !Rules.MayNameColleague(ruler.Age, reign)) return;
        PersonalClanIdentity son = Sons(ruler.Identity).OrderByDescending(item => item.age <= reign).ThenByDescending(item => item.age).ThenBy(item => item.id).FirstOrDefault();
        if (son == null || UnityEngine.Random.value >= Rules.name_yearly) return;
        kingdom.DesignateHeir(PersonView.Of(son));
        Record(kingdom, "west_colleague_named", ruler.Name, son.name, kingdom.GetKingdomName());
    }

    private static void NameSuccessor(Kingdom kingdom, PersonView ruler)
    {
        if (HasSuccessor(kingdom)) return;
        PersonalClanIdentity son = Sons(ruler.Identity).Where(item => item.age >= 18).OrderByDescending(item => item.age).ThenBy(item => item.id).FirstOrDefault();
        if (son != null)
        {
            kingdom.DesignateHeir(PersonView.Of(son));
            return;
        }
        if (ruler.Age < Rules.adopt_age || ruler.Identity._specificClan == null || UnityEngine.Random.value >= Rules.name_yearly) return;
        PersonView able = Marshals(kingdom).FirstOrDefault(general => general.Male && general.Age < ruler.Age);
        if (able.Identity == null) return;
        SpecificClanManager.MoveToClan(able.Identity, ruler.Identity._specificClan);
        SurnameInheritanceSystem.EnforceClanSurname(able.Identity);
        // 不走 setParent：它按生子处理，没有实体的人(挂名的主将)会取空
        if (ruler.Male) able.Identity.father = ruler.Identity.id;
        else able.Identity.mother = ruler.Identity.id;
        if (!ruler.Identity.children.Contains(able.Identity.id)) ruler.Identity.children.Add(able.Identity.id);
        able = PersonView.Of(able.Identity);
        kingdom.DesignateHeir(able);
        Record(kingdom, "west_heir_adopted", ruler.Name, able.Name, kingdom.GetKingdomName());
    }

    // 带兵的主将，兵多的在前；君主、储君不算
    private static List<PersonView> Marshals(Kingdom kingdom) => CorpsSystem.Of(kingdom)
        .Select(corps => (person: CorpsSystem.GeneralView(corps), corps.strength))
        .Where(item => item.person.Alive && item.person.Adult && item.person.Identity != null && !KingdomRulers.IsRuler(item.person) &&
                       !EmpireCraftKingdomBehCheckHeir.InJail(item.person.Identity))
        .GroupBy(item => item.person.Identity.id).OrderByDescending(group => group.Sum(item => item.strength)).ThenBy(group => group.Key)
        .Select(group => group.First().person).ToList();

    #endregion

    #region 空位(EmpireCraftKingdomBehCheckKing，在王位之争之前)

    // 返回 true：君位已经有人坐了
    public static bool TryHandleVacancy(Kingdom kingdom)
    {
        Custom custom = Of(kingdom);
        if (custom is not (Custom.Rota or Custom.Colleague or Custom.Adoption) || kingdom.capital == null) return false;
        PersonalClanIdentity late = EmpireCraftKingdomBehCheckHeir.PredecessorOf(kingdom);
        KingdomExtension.KingdomExtraData data = kingdom.GetOrCreate();
        // 只管去世，一位先君只问一回
        if (late == null || late.is_alive || data.west_vacancy_checked == late.id) return false;
        data.west_vacancy_checked = late.id;
        try
        {
            return custom switch
            {
                Custom.Rota => TakeGreatSeat(kingdom, late),
                Custom.Colleague => Usurp(kingdom, late),
                _ => Proclaim(kingdom, late)
            };
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][西方传位] {kingdom.GetKingdomName()} 空位处理失败: {exception}");
            return false;
        }
    }

    // 同一家分占的各国(不算别人的成员国)
    public static List<Kingdom> HouseRealms(Kingdom kingdom, SpecificClan house) => house == null ? new List<Kingdom>()
        : World.world.kingdoms.list.Where(realm => Alive(realm) && (realm == kingdom || Of(realm) == Custom.Rota &&
            SpecificClanManager.SameLineage(KingdomRulers.HouseOf(realm), house))).ToList();

    // 大位：一家占几国以上，其中最大的那国
    public static Kingdom GreatSeat(Kingdom kingdom, SpecificClan house)
    {
        List<Kingdom> realms = HouseRealms(kingdom, house);
        return realms.Count < Rules.senior_realms ? null
            : realms.OrderByDescending(realm => realm.cities?.Count ?? 0).ThenBy(realm => realm.id).First();
    }

    private static bool TakeGreatSeat(Kingdom kingdom, PersonalClanIdentity late)
    {
        SpecificClan house = late._specificClan;
        if (GreatSeat(kingdom, house) != kingdom) return false;
        (Kingdom realm, PersonView ruler) = HouseRealms(kingdom, house).Where(realm => realm != kingdom && !realm.IsEmpire())
            .Select(realm => (realm, ruler: realm.RulerPerson())).Where(item => item.ruler.Alive && item.ruler.Male && item.ruler.Adult && item.ruler.Identity != null)
            .OrderBy(item => Generation(item.ruler.Identity)).ThenByDescending(item => item.ruler.Age).ThenBy(item => item.realm.id).FirstOrDefault();
        if (realm == null) return false;
        PersonalClanIdentity son = Sons(late).Where(item => item.age >= 18).OrderByDescending(item => item.age).FirstOrDefault();
        if (!Seat(kingdom, ruler)) return false;
        Record(kingdom, "west_great_seat", kingdom.RulerPerson().Name, realm.GetKingdomName(), kingdom.GetKingdomName());
        if (son != null && UnityEngine.Random.value < Rules.son_defies) Contend(kingdom, new List<PersonView> { PersonView.Of(son) });
        return true;
    }

    // 没立共治就去世：兵最多的将军有机会入主。国号、疆土、成员国都不变(见 KeepsRealm)
    private static bool Usurp(Kingdom kingdom, PersonalClanIdentity late)
    {
        if (HasSuccessor(kingdom) || UnityEngine.Random.value >= Rules.usurp) return false;
        PersonView general = Marshals(kingdom).FirstOrDefault(person => person.Male && !SpecificClanManager.SameLineage(person.Identity._specificClan, late._specificClan));
        if (general.Identity == null || !Seat(kingdom, general)) return false;
        Record(kingdom, "west_general_usurps", kingdom.RulerPerson().Name, late.name, kingdom.GetKingdomName());
        return true;
    }

    // 没有指定继承人就去世：兵最多的主将据都城，其余各据一方，打到只剩一家
    private static bool Proclaim(Kingdom kingdom, PersonalClanIdentity late)
    {
        if (HasSuccessor(kingdom) || Sons(late).Any(son => son.age >= 18)) return false;
        List<PersonView> generals = Marshals(kingdom).Where(person => person.Male).Take(Rules.claimants).ToList();
        if (generals.Count == 0 || !Seat(kingdom, generals[0])) return false;
        Record(kingdom, "west_army_proclaims", kingdom.RulerPerson().Name, late.name, kingdom.GetKingdomName());
        Contend(kingdom, generals.Skip(1).ToList());
        return true;
    }

    private static bool Seat(Kingdom kingdom, PersonView person)
    {
        PersonalClanIdentity identity = person.Identity;
        KingdomExtension.KingdomExtraData data = kingdom.GetOrCreate();
        data.west_seated = identity.id;
        KingdomFounding.Crown(kingdom, person, kingdom.capital);
        if (KingdomRulers.IsRulerOf(PersonView.Of(identity), kingdom)) return true;
        data.west_seated = -1L;
        return false;
    }

    // 这样上位的换了皇家，国号、颜色、成员国都照旧(Empire.NewEmperor 用)
    public static bool KeepsRealm(Kingdom core, PersonalClanIdentity ruler) => core?.data != null && ruler != null && core.GetOrCreate().west_seated == ruler.id;

    #endregion

    #region 各据一方

    // 每人带几座离都城远、挨在一起的城自立，向都城里的那位开战
    private static void Contend(Kingdom kingdom, List<PersonView> rivals)
    {
        if (DiplomacyLaws.WarBlocked || SecessionGate.Forbids()) return;
        long seat = kingdom.capital.id;
        foreach (PersonView rival in rivals)
        {
            List<City> free = kingdom.cities.Where(city => Alive(city) && city != kingdom.capital).ToList();
            // 都城那位至少留一半
            int share = Math.Min(free.Count / 2, Math.Max(Rules.claimant_cities, kingdom.cities.Count / (rivals.Count + 2)));
            if (share < 1 || !rival.Alive) continue;
            City home = CorpsSystem.CorpsOf(rival) is { } corps ? CorpsSystem.Home(corps) : null;
            if (home == null || !free.Contains(home))
                home = free.OrderByDescending(city => (city.city_center - kingdom.capital.city_center).sqrMagnitude).First();
            List<City> block = free.OrderBy(city => (city.city_center - home.city_center).sqrMagnitude).Take(share).ToList();
            Kingdom realm = AdministrativeControlSystem.ReleaseToLocal(kingdom, block, _ => "marshal", out _, rival);
            if (!Alive(realm)) continue;
            War war = InnerWar.Start(realm, kingdom, EmpireWarType.王位之争, string.Format(LM.Get("throne_war_name"), kingdom.GetKingdomName()));
            KingdomExtension.KingdomExtraData data = realm.GetOrCreate();
            data.west_claim_of = kingdom.id;
            data.west_claim_seat = seat;
            data.west_claim_war = war?.data == null ? -1L : war.id;
            data.west_claim_cities = block.Select(city => city.id).ToList();
            Record(kingdom, "west_rival_rises", rival.Name, realm.GetKingdomName(), kingdom.GetKingdomName());
        }
    }

    // 僭称皇帝的那一国：打下都城就入主，仗停了还没打下就只是一方之君
    public static bool Claimant(Kingdom kingdom) => Alive(kingdom) && kingdom.GetOrCreate().west_claim_of >= 0L;

    private static void Settle(Kingdom realm)
    {
        KingdomExtension.KingdomExtraData data = realm.GetOrCreate();
        Kingdom crown = World.world.kingdoms.get(data.west_claim_of);
        War war = InnerWar.Of(data.west_claim_war);
        City seat = World.world.cities.get(data.west_claim_seat);
        bool taken = Alive(crown) && Alive(seat) && seat.kingdom == realm;
        if (Alive(crown) && war != null && !taken) return;
        List<long> cities = data.west_claim_cities ?? new List<long>();
        data.west_claim_of = -1L;
        data.west_claim_cities = null;
        if (!taken) return;
        PersonView winner = realm.RulerPerson();
        if (!winner.Alive || winner.Identity == null) return;
        seat.joinAnotherKingdom(crown);
        if (crown.HasRulerPerson()) KingdomRulers.Vacate(crown);
        if (!Seat(crown, winner)) return;
        InnerWar.Return(cities, crown, realm, war, true);
        if (war != null) World.world.wars.endWar(war, WarWinner.Attackers);
        Record(crown, "west_rival_wins", crown.RulerPerson().Name, crown.GetKingdomName());
    }

    #endregion

    private static void Record(Kingdom kingdom, string key, params object[] args)
    {
        string text = string.Format(LM.Get(key), args);
        kingdom.GetEmpire()?.RecordHistory(directContent: text, kingdomId: kingdom.id);
        TranslateHelper.LogEventMessage(text, kingdom);
        LogService.LogInfo($"[EmpireCraft][西方传位] {text}");
    }
}
