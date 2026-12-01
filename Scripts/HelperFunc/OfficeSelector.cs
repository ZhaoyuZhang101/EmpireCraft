using System.Collections.Generic;
using System.Linq;
using ai;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GameLibrary;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.HelperFunc;

public static class OfficeSelector
{
    public static bool IsPreferredOfficeCandidate(Actor actor, Kingdom kingdom)
    {
        if (actor == null) return false;
        if (kingdom == null) return true;
        // 现代、共和政体任官不分性别
        if (kingdom.GetRegime()?.type is RegimeType.Modern or RegimeType.Republic) return true;
        string culture = CultureService.GetRealmCulture(kingdom);
        if (string.IsNullOrEmpty(culture)) return true;
        if (!OnomasticsRule.ALL_CULTURE_RULE.TryGetValue(culture, out Setting setting) || setting?.traits == null)
            return true;
        if (setting.traits.Contains("patriarchy")) return actor.isSexMale();
        if (setting.traits.Contains("matriarchy")) return actor.isSexFemale();
        return true;
    }

    public static void Select(this OfficeObject office, Kingdom pKingdom, string debugType = "中央")
    {
        Actor actor = null;
        // 为即位刚落成的罗马人民的国王(见 HolyRomanSystem.CrownKingOfRomans)：最终没坐上君位的要并回人口
        Actor crowned = null;
        Regime regime = pKingdom.GetRegime();
        LeaderSelectMethod method = office.leader_select_method;
        if (office.leader_select_method == LeaderSelectMethod.Default)
        {
            method =  regime.GetLeaderSelectMethod();
        }
        // 古典共和帝国首领：施行「元老院」之前谁强谁上，之后由元老院推举；施行「元首制」后元首在家族里相传
        if (regime?.type == RegimeType.ClassicalRepublic && pKingdom.IsEmpire() && office == pKingdom.GetOffice())
            method = pKingdom.GetEmpire()?.IsPrincipate() == true ? LeaderSelectMethod.Succession
                : CityStateService.HasSenate(pKingdom.GetEmpire()) ? LeaderSelectMethod.Vote : LeaderSelectMethod.Army;
        // 殖民地总督府：总督由宗主国派(见 ColonySystem.PickGovernor)；特许公司照投票由董事会选
        if (office == pKingdom.GetOffice() && ColonySystem.PickGovernor(pKingdom) is Actor governor)
        {
            office.SetActor(governor);
            return;
        }
        switch (method)
        {
            case LeaderSelectMethod.Exam:
                // 科举之下世家子弟仍有恩荫补官的机会(见 GentrySystem.Monopoly)
                actor = GentrySystem.Candidate(pKingdom, unit => unit.isUnitFitToRule() && unit.CanServeOffice(pKingdom) &&
                                                                 IsPreferredOfficeCandidate(unit, pKingdom) && office.Accepts(unit))
                        ?? TryGetExamOfficer(office, pKingdom)??TryGetClanOfficer(pKingdom, office)??TryGetProfessionOfficer(pKingdom, office);
                break;
            case LeaderSelectMethod.Succession:
                // 世家子弟入仕(九品中正、察举、世卿世禄，见 GentrySystem)
                actor = GentrySystem.Candidate(pKingdom, unit => unit.isUnitFitToRule() && unit.CanServeOffice(pKingdom) &&
                                                                 IsPreferredOfficeCandidate(unit, pKingdom) && office.Accepts(unit))
                        ?? TryGetClanOfficer(pKingdom, office)??TryGetProfessionOfficer(pKingdom, office);
                break;
            case LeaderSelectMethod.Vote:
                // 穿越政体：执委会主席由元老院全体大会从元老里选(见 TransmigrantSystem.ElectChairman)，选不出也不找外人
                if (office == pKingdom.GetOffice() && TransmigrantSystem.IsTransmigrant(pKingdom))
                {
                    actor = TransmigrantSystem.ElectChairman(pKingdom);
                    if (actor == null) return;
                    break;
                }
                actor = TryGetFeudalElectiveRuler(office, pKingdom, out bool crownFresh);
                if (actor != null && crownFresh) crowned = actor;
                actor ??= TryGetProfessionOfficer(pKingdom, office);
                break;
            case LeaderSelectMethod.Army:
                actor = TryGetStrongerLeader(office, pKingdom)??TryGetProfessionOfficer(pKingdom, office);
                break;
            case LeaderSelectMethod.Harem:
                if (!EmpireCraftWorldLawLibrary.empirecraft_law_allow_harem.isEnabled())
                {
                    break;
                }
                actor = TryGetHarem(office, pKingdom);
                break;
            default:
                actor = TryGetProfessionOfficer(pKingdom, office);
                break;
        }

        // 等着起事的流寇不任官(见 ScenarioEventSystem.IsReserved)，换人
        if (EmpireCraft.Scripts.GeneralSystems.WorldMap.ScenarioEventSystem.IsReserved(actor)) actor = null;
        // 华夏一系的君主国不立女主(见 EmpireCraftKingdomBehCheckHeir.BarredBySex)：择官偏好只是先后，没有合偏好的人时会选出女子——
        // 君主之位选出女子就换本国一位够格的男子，没有就先空着(无小人模式由王位检查从都城人口里落成一位)
        if (actor != null && office == pKingdom.GetOffice() && regime != null && RegimeManager.IsMonarchy(regime.type) &&
            EmpireCraft.Scripts.AI.KingdomAI.EmpireCraftKingdomBehCheckHeir.BarredBySex(pKingdom, actor))
            actor = MaleRuler(office, pKingdom);
        // 选出的人任不上(妃嫔、君主配偶……)就当没选出，下面从人口里补；以前 SetActor 拒掉后官位空着，下一轮又选中同一人
        // (君主之位照旧：选帝、立宪皇位有自己的规矩)
        if (actor != null && office != pKingdom.GetOffice() && !office.Accepts(actor)) actor = null;
        // 前现代父系(母系)文化：选出的人不合择官偏好时，无小人模式先从人口里补一名合偏好的人，补不出才用原人选
        // (选帝侯预先选立的储君不换人)
        if (actor != null && method != LeaderSelectMethod.Harem && regime?.type != RegimeType.Transmigrant &&
            !IsPreferredOfficeCandidate(actor, pKingdom) &&
            actor != HolyRomanSystem.KingOfRomans(pKingdom.GetEmpire()))
            actor = CityPopulationSystem.SpawnForOffice(office, pKingdom, preferredOnly: true) ?? actor;

        // 无小人模式：没有合适人选就从人口里生成一人补上(后宫除外)
        if (actor == null && method != LeaderSelectMethod.Harem)
            actor = CityPopulationSystem.SpawnForOffice(office, pKingdom);

        if (actor != null)
        {
            // 选帝制：选帝侯推举的皇帝即位(含带着家族领国入主中央)不按普通即位扣正统，见 Empire.NewEmperor
            bool election = method == LeaderSelectMethod.Vote && office == pKingdom.GetOffice() && pKingdom.IsEmpire() &&
                            HolyRomanSystem.IsElective(pKingdom.GetEmpire());
            if (election) HolyRomanSystem.Electing = true;
            try
            {
                office.SetActor(actor);
            }
            finally
            {
                if (election) HolyRomanSystem.Electing = false;
            }
        }
        // 刚落成的储君最终没坐上君位(流寇保留、不立女主换了男子、SetActor 没设成)：当场并回人口，下次空缺再落成
        if (crowned != null && pKingdom.king != crowned) PersonRef.Release(crowned, true);
    }

    // 本国够格当君主的男子里声望最高的一位
    private static Actor MaleRuler(OfficeObject office, Kingdom kingdom)
    {
        Actor best = null;
        if (kingdom?.units == null) return null;
        foreach (Actor unit in kingdom.units)
        {
            if (unit == null || unit.isRekt() || !unit.isAlive() || !unit.isSexMale() || !unit.isAdult() || unit.isKing() ||
                !unit.isUnitFitToRule() || !unit.CanServeOffice(kingdom) || unit.IsSkeleton() || !office.Accepts(unit)) continue;
            if (best == null || unit.renown > best.renown) best = unit;
        }
        return best;
    }

    public static Actor TryGetHarem(OfficeObject pOffice, Kingdom pKingdom)
    {
        if (pOffice.meta_object.isRekt()) return null;
        if (pKingdom.king.isRekt()) return null;
        if (pKingdom.IsEmpire())
        {
            Empire empire = pKingdom.GetEmpire();
            if (empire != null)
            {
                var emperor = empire.Emperor;
                var concubines = emperor.GetPersonalIdentity().concubines;
                // 在世的妃嫔(族谱，含虚拟族人)：以前直接取 _actor，虚拟妃嫔是空引用；这份名单也只用来排除，
                // 后宫官职空出来总是另纳新人，已有的妃嫔从不补位
                List<PersonalClanIdentity> livingConsorts = concubines
                    .Select(pValueTuple => SpecificClanManager.getPerson(pValueTuple.identity))
                    .Where(a => a != null && a.is_alive).ToList();
                var lives = livingConsorts.Where(KinRoster.OnMap).Select(a => a._actor)
                    .Where(a => a.CanServeOffice(pKingdom) && !a.IsSkeleton()).ToList();
                if (pOffice.officeType != 13)
                {
                    // 先从已有、没在任的妃嫔里补；地图上没有就落成一位在本帝国的(这就入宫任职，之后作妃嫔留在地图上，见 PersonRef.Keeps)。
                    // 落成后照这个官位复核(Select 里任不上的会被退回)，任不上的当场并回人口，换下一位(至多试两位)
                    Actor consort = lives.FirstOrDefault(a => !a.IsOnOffice()) ??
                                    KinRoster.RealizeFirst(livingConsorts.Where(a => KinRoster.Virtual(a) && a.age >= KinRoster.AdultAge &&
                                            KinRoster.KingdomOf(a)?.GetEmpire() == empire),
                                        a => a.CanServeOffice(pKingdom) && !a.IsSkeleton() && !a.IsOnOffice() && pOffice.Accepts(a), 2);
                    if (consort != null)
                    {
                        if (consort.city != emperor.city && emperor.city != null) consort.joinCity(emperor.city);
                        return consort;
                    }
                    var lover = empire.getUnits().ToList().Find(a =>
                        a.CanServeOffice(pKingdom) && a.isSexFemale() && a.isAdult() && a.age <= 25 &&
                        (a.clan == null || a.clan != emperor.clan) &&
                        !a.hasLover() && !lives.Contains(a) && !KinshipRules.AreCloseKin(emperor, a));
                    if (lover != null)
                    {
                        lover.lover = emperor;
                        emperor.GetPersonalIdentity().setLover(lover, isCus:true);
                        lover.joinCity(emperor.city);
                        return lover;
                    }
                }
                else
                {
                    if (emperor.hasLover() && emperor.lover.CanServeOffice(pKingdom))
                    {
                        return emperor.lover;
                    }
                    // 族谱上在世的正室还没有实体(皇帝作储君时按族谱娶的，见 RoyalHouseSystem.PresentSpouse)：先按族谱判她任不任得了后位
                    // (在押、禁锢、未成年的任不了)，任得了才落成立后；任不了、落成不了的后位空着，不另娶(他已有正室)
                    if (!emperor.hasLover() && VirtualWife(emperor) is PersonalClanIdentity spouse)
                    {
                        if (!SpouseMayServe(spouse, pKingdom)) return null;
                        Actor wife = RoyalHouseSystem.PresentSpouse(emperor);
                        return wife != null && wife.CanServeOffice(pKingdom) ? wife : null;
                    }

                    var lover = empire.getUnits().ToList().Find(a =>
                        a.CanServeOffice(pKingdom) && a.isSexFemale() && a.isAdult() && a.age <= 25 &&
                        (a.clan == null || a.clan != emperor.clan) &&
                        !a.hasLover() && !a.IsSkeleton() && !KinshipRules.AreCloseKin(emperor, a));
                    if (lover != null)
                    {
                        lover.lover = emperor;
                        emperor.setLover(lover);
                        emperor.GetPersonalIdentity().setLover(lover, isCus:false);
                        lover.joinCity(emperor.city);
                        return lover;
                    }
                }
            }
        }

        return null;
    }
    // 君主族谱上在世、还没有实体的正室
    private static PersonalClanIdentity VirtualWife(Actor ruler)
    {
        PersonalClanIdentity self = ruler?.GetPersonalIdentity();
        PersonalClanIdentity spouse = self != null && self.hasLover() ? SpecificClanManager.getPerson(self.lover.identity) : null;
        return KinRoster.Virtual(spouse) ? spouse : null;
    }

    // 没有实体的人按族谱能不能任官(同 CanServeOffice 与官位的成年要求：成年、不在押、本人与祖上没被禁锢)
    private static bool SpouseMayServe(PersonalClanIdentity person, Kingdom kingdom) =>
        person.age >= KinRoster.AdultAge && !EmpireCraft.Scripts.GeneralSystems.EmpireLaw.EmpireLawSystem.IsImprisoned(person) &&
        !OfficeBans.Banned(person, kingdom?.GetEmpireID() ?? -1L, kingdom: false);

    // fresh：选立的储君是为这次即位刚落成的(见 HolyRomanSystem.CrownKingOfRomans)
    private static Actor TryGetFeudalElectiveRuler(OfficeObject office, Kingdom pKingdom, out bool fresh)
    {
        fresh = false;
        if (office == null || pKingdom == null || !pKingdom.IsEmpire() ||
            pKingdom.GetRegime()?.type is not (RegimeType.Feudalism or RegimeType.ClassicalRepublic) ||
            office != pKingdom.GetOffice())
        {
            return null;
        }
        // 选立的储君直接即位，不再另选(并回人口的储君这时才落成复核，见 HolyRomanSystem.CrownKingOfRomans)
        Actor designated = HolyRomanSystem.CrownKingOfRomans(pKingdom.GetEmpire(), out fresh);
        if (designated != null) return designated;
        return RankElectiveCandidates(pKingdom).Select(item => item.candidate).FirstOrDefault();
    }

    // 选举制首领(封建选帝、古典共和元老院)的推举次序：同派系的选帝侯/元老票数 → 偏好人选 → 威望 → 兵力。
    // 候选人是帝国各成员国(不含中央)的君主。帝国窗口的元老院示意图也按这个次序画
    public static List<(Actor candidate, int votes)> RankElectiveCandidates(Kingdom pKingdom)
    {
        Empire empire = pKingdom?.GetEmpire();
        if (empire == null) return new List<(Actor, int)>();
        List<Actor> electors = empire.GetCabinetMembers()
            .Where(elector => elector != null && !elector.isRekt())
            .ToList();

        // 帝国自由城市的市长、主教领的主教不是诸侯，不当选皇帝(以前自由城市的市长当选，整座城成了帝国中央，见 HolyRomanSystem.Members)
        return empire.kingdoms_list
            .Where(kingdom => kingdom != null && !kingdom.isRekt() && kingdom != pKingdom && kingdom.hasKing() &&
                              HolyRomanSystem.Estate(kingdom) == HolyRomanSystem.EstateNone)
            .Select(kingdom => kingdom.king)
            .Where(candidate => candidate != null && !candidate.isRekt() && candidate.isAdult() &&
                                candidate.isUnitFitToRule() && candidate.CanServeOffice(pKingdom) &&
                                !candidate.IsSkeleton())
            .Select(candidate => (candidate, votes: electors.Count(elector => elector.GetFaction() == candidate.GetFaction())))
            .OrderByDescending(item => item.votes)
            .ThenByDescending(item => IsPreferredOfficeCandidate(item.candidate, pKingdom))
            .ThenByDescending(item => item.candidate.renown)
            .ThenByDescending(item => item.candidate.kingdom?.countTotalWarriors() ?? 0)
            .ToList();
    }

    // 没有元老院的古典共和：偏好人选优先，其次兵力最强的成员国君主(同 TryGetStrongerLeader)
    public static List<Actor> RankStrongestCandidates(Kingdom pKingdom)
    {
        Empire empire = pKingdom?.GetEmpire();
        if (empire == null) return new List<Actor>();
        return empire.kingdoms_list
            .Where(kingdom => kingdom != null && !kingdom.isRekt() && kingdom.hasKing() &&
                              kingdom.king.CanServeOffice(pKingdom))
            .OrderByDescending(kingdom => IsPreferredOfficeCandidate(kingdom.king, pKingdom))
            .ThenByDescending(kingdom => kingdom.countTotalWarriors())
            .Select(kingdom => kingdom.king).ToList();
    }

    private static Actor TryGetStrongerLeader(OfficeObject pOffice, Kingdom pKingdom)
    {
        if (pOffice.meta_object.isRekt()) return null;
        if (pKingdom.IsEmpire()&&pOffice.meta_object.meta_type == MetaType.Kingdom)
        {
            Kingdom kingdom =  null;
            int currentWarriors = 0;
            Empire empire = pKingdom.GetEmpire();
            foreach (var k in empire.kingdoms_list)
            {
                if (!k.hasKing() || !k.king.CanServeOffice(pKingdom)) continue;
                if (k.countTotalWarriors() >= currentWarriors)
                {
                    kingdom = k;
                    currentWarriors = k.countTotalWarriors();
                }
            }
            Actor preferred = empire.kingdoms_list
                .Where(k => k != null && !k.isRekt() && k.hasKing() && k.king.CanServeOffice(pKingdom) &&
                            IsPreferredOfficeCandidate(k.king, pKingdom))
                .OrderByDescending(k => k.countTotalWarriors())
                .Select(k => k.king).FirstOrDefault();
            return preferred ?? kingdom?.king;
        }
        return null;
    }

    // 已经在别处主政的人(别城城主、别国君主)不调来补地方主官：调走了原处又空缺，下一轮又按同样的分数被调回，
    // 城主在两座城之间来回跳(无小人模式补位出来的城主不算在任官员，以前挡不住)。中央官职不挪人，不受此限
    private static bool LeadsElsewhere(Actor unit, OfficeObject office)
    {
        if (unit == null || office == null || !office.is_local) return false;
        object target = office.meta_object;
        if (unit.isKing()) return !ReferenceEquals(target, unit.kingdom);
        return unit.isCityLeader() && unit.city != null && unit.city.leader == unit && !ReferenceEquals(target, unit.city);
    }

    private static Actor TryGetExamOfficer(OfficeObject pOffice, Kingdom  pKingdom)
    {
        IEnumerable<Actor> targetPool;
        if (pOffice.meta_object.isRekt()) return null;
        using ListPool<Actor> pool = new ListPool<Actor>();
        if (pOffice.select_from_local)
        {
            targetPool = pOffice.meta_object.meta_type == MetaType.City
                ? ((City)pOffice.meta_object).units
                : ((Kingdom)pOffice.meta_object).units;
        }
        else
        {
            Kingdom kingdom = pOffice.meta_object.meta_type == MetaType.City
                ? ((City)pOffice.meta_object).kingdom
                : (Kingdom)pOffice.meta_object;
            if (kingdom.IsInEmpire())
            {
                Empire empire = kingdom.GetEmpire();
                targetPool = CityPopulationSystem.AbstractPopulationEnabled ? OfficeCandidateRoster.Empire(empire.kingdoms_list) : empire.getUnits().ToList();
            }
            else
            {
                targetPool = pOffice.meta_object.meta_type == MetaType.City
                    ? ((City)pOffice.meta_object).units
                    : ((Kingdom)pOffice.meta_object).units;
            }
        }

        foreach (Actor unit in targetPool)
        {
            if (LeadsElsewhere(unit, pOffice)) continue;
            if (unit.isUnitFitToRule() && unit.isAdult() && unit.CanServeOffice(pKingdom) && !unit.IsEmperor() && !unit.IsOnOffice() && unit.hasClan()&& (!unit.isKing()||(unit.isKing()&&unit.kingdom.GetRegime().GetLeaderSelectMethod()!=LeaderSelectMethod.Succession)))
            {
                if (unit.IsSkeleton()) continue;
                if (!pOffice.Accepts(unit)) continue;
                if (unit.HasOfficeIdentity()&&unit.isActor()&&unit.hasCulture())
                {
                    var flag1 = false;
                    var flag2 = false;
                    OfficeIdentity identity = unit.GetIdentity();
                    if (identity.honoraryOfficial <= pOffice.honorary)
                    {
                        flag1 = true;
                    }
                    if (CityPopulationSystem.AbstractPopulationEnabled ? pOffice.require_traits.Any(t => unit.hasTrait(t)) :
                        pOffice.require_traits.FindAll(t => unit.hasTrait(t)).Any())
                    {
                        flag2 = true;
                    }

                    if (flag1 || flag2)
                    {
                        pool.Add(unit);
                    }
                }
            }
        }
        return SelectBestCandidate(pool, pKingdom);
    }
    private static Actor TryGetProfessionOfficer(Kingdom pKingdom, OfficeObject office = null)
    {
        if (pKingdom == null || pKingdom.isRekt() || pKingdom.units == null)
        {
            return null;
        }

        Actor actor = null;
        int num = 0;
        Actor fallback = null;
        int fallbackScore = 0;
        foreach (Actor unit in pKingdom.units)
        {
            if (unit == null || unit.isRekt())
            {
                continue;
            }

            if (unit.isKing() || unit.isCityLeader() || unit.IsOnOffice() || !unit.isAdult() || !unit.CanServeOffice(pKingdom) || unit.IsSkeleton())
            {
                continue;
            }
            if (office != null && !office.Accepts(unit)) continue;
            int num2 = 1;
            if (unit.is_profession_citizen)
            {
                if (unit.isFavorite())
                {
                    num2 += 2;
                }
                int num3 = ActorTool.attributeDice(unit, num2);
                if (IsPreferredOfficeCandidate(unit, pKingdom))
                {
                    if (actor == null || num3 > num)
                    {
                        actor = unit;
                        num = num3;
                    }
                }
                else if (fallback == null || num3 > fallbackScore)
                {
                    fallback = unit;
                    fallbackScore = num3;
                }
            }
        }
        return actor ?? fallback;
    }
    private static Actor TryGetClanOfficer(Kingdom pKingdom, OfficeObject office = null)
    {
        Clan clan = null;
        if (pKingdom.data.royal_clan_id.hasValue())
        {
            clan = World.world.clans.get(pKingdom.data.royal_clan_id);
        }
        using ListPool<Actor> listPool = new ListPool<Actor>();
        using ListPool<Actor> listPool2 = new ListPool<Actor>();
        foreach (City city in pKingdom.cities)
        {
            foreach (Actor unit in city.units)
            {
                if (unit.isUnitFitToRule() && unit.isAdult() && unit.CanServeOffice(pKingdom) && !unit.isKing() && !unit.isCityLeader() && unit.hasClan()&&!unit.IsOnOffice() && !unit.IsSkeleton() &&
                    (office == null || office.Accepts(unit)))
                {
                    if (clan != null && unit.clan == clan)
                    {
                        listPool.Add(unit);
                    }
                    else
                    {
                        listPool2.Add(unit);
                    }
                }
            }
        }
        using ListPool<Actor> preferredRoyal = new ListPool<Actor>();
        using ListPool<Actor> preferredOther = new ListPool<Actor>();
        foreach (Actor unit in listPool)
            if (IsPreferredOfficeCandidate(unit, pKingdom)) preferredRoyal.Add(unit);
        foreach (Actor unit in listPool2)
            if (IsPreferredOfficeCandidate(unit, pKingdom)) preferredOther.Add(unit);

        return SelectBestCandidate(preferredRoyal, pKingdom, alreadyPreferred: true) ??
               SelectBestCandidate(preferredOther, pKingdom, alreadyPreferred: true) ??
               SelectBestCandidate(listPool, pKingdom) ??
               SelectBestCandidate(listPool2, pKingdom);
    }

    private static Actor SelectBestCandidate(ListPool<Actor> pool, Kingdom kingdom, bool alreadyPreferred = false)
    {
        if (!pool.Any()) return null;
        using ListPool<Actor> preferred = new ListPool<Actor>();
        bool ready = alreadyPreferred && CityPopulationSystem.AbstractPopulationEnabled;
        if (!ready)
            foreach (Actor unit in pool)
                if (IsPreferredOfficeCandidate(unit, kingdom)) preferred.Add(unit);
        ListPool<Actor> candidates = ready ? pool : preferred.Any() ? preferred : pool;
        // 族群等第(见 EthnicRankSystem)：帝国核心的缺按配额先尽上等——四等人给国族色目，满汉复职的满缺给国族
        using ListPool<Actor> upper = new ListPool<Actor>();
        if (EthnicRankSystem.FavorsUpper(kingdom))
        {
            foreach (Actor unit in candidates)
                if (EthnicRankSystem.IsUpper(kingdom, unit)) upper.Add(unit);
            if (upper.Any()) candidates = upper;
        }
        if (kingdom.hasCulture())
            return ListSorters.getUnitSortedByAgeAndTraits(candidates, kingdom.culture);
        candidates.Sort(ListSorters.sortUnitByAgeOldFirst);
        return candidates.ElementAt(0);
    }
}
