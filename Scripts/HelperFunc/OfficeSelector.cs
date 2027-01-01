using System;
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
    // 世界法则「后宫」：关了纳妃、后宫官位、虚拟妃嫔生育都不走(外戚按正妻/太后，不在此列)(2026-12-08 用户：世界法则不生效)
    public static bool HaremAllowed => EmpireCraftWorldLawLibrary.empirecraft_law_allow_harem?.isEnabled() != false;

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

    // 按人(没有实体的按族谱的性别)，规矩同上
    public static bool IsPreferredOfficeCandidate(PersonView person, Kingdom kingdom)
    {
        if (person.Body != null) return IsPreferredOfficeCandidate(person.Body, kingdom);
        if (!person.Exists) return false;
        ActorSex? wanted = PreferredSex(kingdom);
        return wanted == null || person.Sex == wanted;
    }

    // 合不合本国择官偏好，规矩同上：一次选官要把名册从头问到尾，偏好(看政体、文化)只算一回
    private static Func<PersonView, bool> Preference(Kingdom kingdom)
    {
        ActorSex? wanted = PreferredSex(kingdom);
        return person => person.Exists && (wanted == null || person.Sex == wanted);
    }

    // 本国任官偏好的性别(不分为空)
    private static ActorSex? PreferredSex(Kingdom kingdom)
    {
        if (kingdom == null || kingdom.GetRegime()?.type is RegimeType.Modern or RegimeType.Republic) return null;
        string culture = CultureService.GetRealmCulture(kingdom);
        if (string.IsNullOrEmpty(culture) || !OnomasticsRule.ALL_CULTURE_RULE.TryGetValue(culture, out Setting setting) ||
            setting?.traits == null) return null;
        if (setting.traits.Contains("patriarchy")) return ActorSex.Male;
        if (setting.traits.Contains("matriarchy")) return ActorSex.Female;
        return null;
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
        // 称藩的子天下之国偶尔有人入朝补中枢的缺(见 GuestOfficials)
        if (GuestOfficials.Opens(office) && GuestPerson(office, pKingdom) is { Exists: true } guest)
        {
            office.SetPerson(guest);
            return;
        }
        // 纯净地图下非君主、非城主的官位(中枢、后宫、军职)按人挑：地图上现成的人与族谱、人物表里没有实体的人一起挑，不落成；
        // 都没有就从城的背景人口记一位新人入谱，不再从人口生成实体(2026-12-01 朝堂人物纯数据化第 7 期)
        // 君主之位在君主改纯数据的国里也不要实体(RequiresBody 为假，见 KingdomRulers.DataMode)：一样按人挑、选不出记新人入谱，
        // 不再由王位检查从都城人口生成实体(2026-12-03 第 7 期收尾)
        if (PureMapMode.Enabled && !office.RequiresBody)
        {
            if (office == pKingdom.GetOffice()) SelectRuler(office, pKingdom, method, regime);
            else SelectPerson(office, pKingdom, method, regime);
            return;
        }
        switch (method)
        {
            case LeaderSelectMethod.Exam:
                // 科举之下世家子弟仍有恩荫补官的机会(见 GentrySystem.Monopoly)
                actor = GentrySystem.Candidate(pKingdom, unit => unit.isUnitFitToRule() && unit.CanServeOffice(pKingdom) &&
                                                                 IsPreferredOfficeCandidate(unit, pKingdom) && office.Accepts(unit),
                            throne: office == pKingdom.GetOffice())
                        ?? TryGetExamOfficer(office, pKingdom)??TryGetClanOfficer(pKingdom, office)??TryGetProfessionOfficer(pKingdom, office);
                break;
            case LeaderSelectMethod.Succession:
                // 世家子弟入仕(九品中正、察举、世卿世禄，见 GentrySystem)
                actor = GentrySystem.Candidate(pKingdom, unit => unit.isUnitFitToRule() && unit.CanServeOffice(pKingdom) &&
                                                                 IsPreferredOfficeCandidate(unit, pKingdom) && office.Accepts(unit),
                            throne: office == pKingdom.GetOffice())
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
        if (crowned != null && !KingdomRulers.IsRulerOf(PersonView.Of(crowned), pKingdom)) PersonRef.Release(crowned, true);
    }

    #region 纯净地图：按人选官(2026-12-01 朝堂人物纯数据化第 7 期)
    // 非君主、非城主的官位：各选法照原来的先后(世家恩荫 → 科举 → 宗族 → 职业)，每一步先看地图上现成的人(原样的挑法，不落成)，
    // 再看族谱、人物表里没有实体的人——候补的数据官员与有科名的人(OfficeCandidateRoster.DataPeople)、宗室与豪强子弟；
    // 资格(年龄、性别、在押、禁锢、本国……)按族谱判，与实体同一口径(OfficeObject.Accepts(PersonView))。
    // 都没有就从官职所在城(否则本国都城)的背景人口记一位新人入谱(OfficePeople.Recruit)，不生成实体
    private static void SelectPerson(OfficeObject office, Kingdom kingdom, LeaderSelectMethod method, Regime regime)
    {
        PersonView pick = default;
        Func<PersonView, bool> prefers = Preference(kingdom);
        switch (method)
        {
            case LeaderSelectMethod.Exam:
                using (global::FrameProfiler.Measure("选官·世家"))
                    pick = GentrySystem.CandidatePerson(kingdom, person => Fits(person, office, kingdom) && prefers(person));
                if (!pick.Exists) using (global::FrameProfiler.Measure("选官·科举实体")) pick = PersonView.Of(TryGetExamOfficer(office, kingdom));
                if (!pick.Exists) using (global::FrameProfiler.Measure("选官·科举数据")) pick = DataExamOfficer(office, kingdom);
                if (!pick.Exists) using (global::FrameProfiler.Measure("选官·宗族")) pick = ClanPerson(office, kingdom);
                if (!pick.Exists) using (global::FrameProfiler.Measure("选官·职业")) pick = ProfessionPerson(office, kingdom);
                break;
            case LeaderSelectMethod.Succession:
                using (global::FrameProfiler.Measure("选官·世家"))
                    pick = GentrySystem.CandidatePerson(kingdom, person => Fits(person, office, kingdom) && prefers(person));
                if (!pick.Exists) using (global::FrameProfiler.Measure("选官·宗族")) pick = ClanPerson(office, kingdom);
                if (!pick.Exists) using (global::FrameProfiler.Measure("选官·职业")) pick = ProfessionPerson(office, kingdom);
                break;
            case LeaderSelectMethod.Army:
                using (global::FrameProfiler.Measure("选官·军功")) pick = PersonView.Of(TryGetStrongerLeader(office, kingdom));
                if (!pick.Exists) using (global::FrameProfiler.Measure("选官·职业")) pick = ProfessionPerson(office, kingdom);
                break;
            case LeaderSelectMethod.Harem:
                if (!EmpireCraftWorldLawLibrary.empirecraft_law_allow_harem.isEnabled()) break;
                pick = HaremPerson(office, kingdom);
                break;
            default:
                // 推举(选帝、元老院)只管君主之位；中枢官位照职业补
                using (global::FrameProfiler.Measure("选官·职业")) pick = ProfessionPerson(office, kingdom);
                break;
        }
        using var tail = global::FrameProfiler.Measure("选官·复核任命");
        // 等着起事的剧本人物不任官(没有实体的按族谱身份认)
        if (pick.Exists && EmpireCraft.Scripts.GeneralSystems.WorldMap.ScenarioEventSystem.IsReserved(pick)) pick = default;
        // 城主不挑剧本点名的人、名将名臣、在任统领(见 SpokenFor)；挑中了换一位，挑不出就记新人
        if (pick.Exists && office.is_local && office.meta_object is City && SpokenFor(pick))
        {
            City seat = (City)office.meta_object;
            using var swap = global::FrameProfiler.Measure("选官·换人");
            pick = BestData(new[] { kingdom }, person => (!office.select_from_local || person.City == seat) && !SpokenFor(person) &&
                                                         Fits(person, office, kingdom), kingdom);
        }
        if (pick.Exists && !office.Accepts(pick)) pick = default;
        // 城主不由军人兼任(同有小人模式选中士兵换文官)：上面各挑法先看地图上现成的人，不筛统领与征召兵
        if (pick.Body != null && office.is_local && office.meta_object is City &&
            CityPopulationSystem.AbstractPopulationEnabled && CityPopulationSystem.IsSoldier(pick.Body)) pick = default;
        // 前现代父系文化：选出的人不合择官偏好，先记一位合偏好的新人(新人都是男子，母系文化不补)
        // 新人入谱前先判官位本身收不收没有实体的人，免得谁都任不上的官缺每轮记一位
        bool recruits = method != LeaderSelectMethod.Harem && office.OpenToRecruits;
        if (pick.Exists && recruits && regime?.type != RegimeType.Transmigrant &&
            !IsPreferredOfficeCandidate(pick, kingdom) && PreferredSex(kingdom) == ActorSex.Male)
        {
            PersonView fresh;
            using (global::FrameProfiler.Measure("选官·记新人")) fresh = RecruitFor(office, kingdom);
            if (fresh.Exists && office.Accepts(fresh)) pick = fresh;
        }
        // 前朝故地的名士不肯出仕新朝(见 LoyalistSystem)
        if (!pick.Exists && recruits && !LoyalistSystem.Refuses(office, kingdom))
            using (global::FrameProfiler.Measure("选官·记新人")) pick = RecruitFor(office, kingdom);
        if (pick.Exists) using (global::FrameProfiler.Measure("选官·上任")) office.SetPerson(pick);
    }

    // 君主之位(纯净地图，君主改纯数据的国；2026-12-03 第 7 期收尾)：各选法照实体那条路的先后按人挑——
    // 穿越政体的执委会主席由元老院从元老里选(选不出也不找外人)；封建选帝、古典共和推举成员国君主；军功挑兵力最强的成员国君主
    // (这几样要别国君主本人出面，挑中的这一刻落成，没坐上的并回)；其余同中枢官位(世家 → 科举 → 宗族 → 职业，地图上现成的人与
    // 族谱、人物表里的人一起挑)。不立女主的国选出女子换一位男子；都没有就从都城的背景人口记一位新人入谱，不再从人口生成实体。
    // 坐上君位：有实体的照旧 SetActor(选帝换家族走 TryElectHouse)；没有实体的走 KingdomRulers.Appoint(即位那一刻落成，办完并回)
    private static void SelectRuler(OfficeObject office, Kingdom kingdom, LeaderSelectMethod method, Regime regime)
    {
        PersonView pick = default;
        // 为即位刚落成的(选立的储君、推举第一的诸侯、兵力最强的国君)：最终没坐上的当场并回人口
        Actor summoned = null;
        bool summonedFresh = false;
        switch (method)
        {
            case LeaderSelectMethod.Exam:
                pick = GentrySystem.CandidatePerson(kingdom, person => Fits(person, office, kingdom) &&
                                                                     IsPreferredOfficeCandidate(person, kingdom), throne: true);
                if (!pick.Exists) pick = PersonView.Of(TryGetExamOfficer(office, kingdom));
                if (!pick.Exists) pick = DataExamOfficer(office, kingdom);
                if (!pick.Exists) pick = ClanPerson(office, kingdom);
                if (!pick.Exists) pick = ProfessionPerson(office, kingdom);
                break;
            case LeaderSelectMethod.Succession:
                pick = GentrySystem.CandidatePerson(kingdom, person => Fits(person, office, kingdom) &&
                                                                     IsPreferredOfficeCandidate(person, kingdom), throne: true);
                if (!pick.Exists) pick = ClanPerson(office, kingdom);
                if (!pick.Exists) pick = ProfessionPerson(office, kingdom);
                break;
            case LeaderSelectMethod.Vote:
                if (TransmigrantSystem.IsTransmigrant(kingdom))
                {
                    pick = PersonView.Of(TransmigrantSystem.ElectChairman(kingdom));
                    if (!pick.Exists) return;
                    break;
                }
                summoned = TryGetFeudalElectiveRuler(office, kingdom, out summonedFresh);
                pick = PersonView.Of(summoned);
                if (!pick.Exists) pick = ProfessionPerson(office, kingdom);
                break;
            case LeaderSelectMethod.Army:
                summoned = TryGetStrongerLeader(office, kingdom, out summonedFresh);
                pick = PersonView.Of(summoned);
                if (!pick.Exists) pick = ProfessionPerson(office, kingdom);
                break;
            case LeaderSelectMethod.Harem:
                if (!EmpireCraftWorldLawLibrary.empirecraft_law_allow_harem.isEnabled()) break;
                pick = HaremPerson(office, kingdom);
                break;
            default:
                pick = ProfessionPerson(office, kingdom);
                break;
        }
        // 等着起事的剧本人物不即位(没有实体的按族谱身份认)
        if (pick.Exists && EmpireCraft.Scripts.GeneralSystems.WorldMap.ScenarioEventSystem.IsReserved(pick)) pick = default;
        // 行省(行政区)的主政同城主：不挑剧本点名的人、名将名臣、在任统领(见 SpokenFor)，换一位，挑不出就记新人
        if (pick.Exists && kingdom.IsAdministrativeKingdomType() && SpokenFor(pick))
            pick = BestData(new[] { kingdom }, person => !SpokenFor(person) && Fits(person, office, kingdom), kingdom);
        // 华夏一系的君主国不立女主(同实体那条路换 MaleRuler)：换本国一位够格的男子，没有就记一位新人(新人都是男子)
        bool maleOnly = regime != null && RegimeManager.IsMonarchy(regime.type) &&
                        EmpireCraft.Scripts.AI.KingdomAI.EmpireCraftKingdomBehCheckHeir.MaleOnlyThrone(kingdom);
        if (pick.Exists && maleOnly && !pick.Male)
        {
            pick = PersonView.Of(MaleRuler(office, kingdom));
            if (!pick.Exists)
                pick = BestData(new[] { kingdom }, person => person.Male && Fits(person, office, kingdom), kingdom);
        }
        // 前现代父系文化：选出的人不合择官偏好，先记一位合偏好的新人(同实体那条路换人、同 SelectPerson；新人都是男子，母系文化不补)。
        // 选帝侯预先选立的储君不换人
        bool recruits = method != LeaderSelectMethod.Harem && office.OpenToRecruits;
        if (pick.Exists && recruits && regime?.type != RegimeType.Transmigrant &&
            !IsPreferredOfficeCandidate(pick, kingdom) && PreferredSex(kingdom) == ActorSex.Male &&
            pick.Id != HolyRomanSystem.KingOfRomansPerson(kingdom.GetEmpire()).Id)
        {
            PersonView fresh = RecruitFor(office, kingdom);
            if (fresh.Exists && office.Accepts(fresh)) pick = fresh;
        }
        if (pick.Exists && !office.Accepts(pick)) pick = default;
        if (!pick.Exists && recruits) pick = RecruitFor(office, kingdom);
        if (pick.Exists)
        {
            // 选帝制：选帝侯推举的皇帝即位不按普通即位扣正统(同实体那条路，见 Empire.NewEmperor)
            bool election = method == LeaderSelectMethod.Vote && kingdom.IsEmpire() && HolyRomanSystem.IsElective(kingdom.GetEmpire());
            if (election) HolyRomanSystem.Electing = true;
            try
            {
                if (pick.Body != null) office.SetActor(pick.Body);
                else KingdomRulers.Appoint(kingdom, pick);
            }
            finally
            {
                if (election) HolyRomanSystem.Electing = false;
            }
        }
        if (summoned != null && summonedFresh && !summoned.isRekt() && !KingdomRulers.IsRulerOf(PersonView.Of(summoned), kingdom))
            KingdomRulerSummon.Release(summoned, true);
    }

    // 记一位新人入谱补这个官位：官职所在的城(军职看军队驻城)，否则本国都城；宦官官位(要"eunuch"特质的)记宦官
    private static PersonView RecruitFor(OfficeObject office, Kingdom kingdom)
    {
        City city = office.meta_object as City ?? (office.meta_object as Army)?._city ?? kingdom?.capital;
        if (city?.data == null || city.isRekt() || city.kingdom == null) return default;
        bool eunuch = office.require_traits?.Contains(CliqueSystem.EunuchTrait) == true;
        PersonView person = OfficePeople.Recruit(city, eunuch ? PersonRecruit.Kind.Eunuch : PersonRecruit.Kind.Scholar);
        if (eunuch && person.Exists) person.AddTrait(CliqueSystem.EunuchTrait);
        return person;
    }

    // 另有戏份的人(纯净地图按人选城主、行省主政时不挑，2026-12-02 明清鼎革：卢象升、洪承畴被挑去当了省主，统不了军，
    // 剧本"某某之死"成了省主身故)：剧本点名、戏没演完的；名将名臣；在任统领(含挂名统领)
    internal static bool SpokenFor(PersonView person) =>
        person.Exists && (EmpireCraft.Scripts.GeneralSystems.WorldMap.ScenarioEventSystem.IsScripted(person) ||
                          EmpireCraft.Scripts.GeneralSystems.CorpsSystem.IsGeneral(person) ||
                          FamousTalentSystem.IsFamous(person));

    // 能补这个官位的人：在世、成年、不是君主城主、不在任；地图上的照实体判(同原来各挑法)，没有实体的按族谱判，
    // 早该寿终、族谱还没结到的不补(选出来的君主、日后出面立国的城主都从这里来，见 RealisticAgeSystem.Overdue)。
    // 名册上多半是在任的，在不在任一查便知，放在最前头
    private static bool Fits(PersonView person, OfficeObject office, Kingdom kingdom)
    {
        if (!person.Alive || person.InOffice || !person.Adult || person.IsKing || person.IsCityLeader) return false;
        if (person.Body != null)
            return person.Body.isUnitFitToRule() && person.Body.CanServeOffice(kingdom) && !person.Body.IsSkeleton() &&
                   office.Accepts(person.Body);
        return office.Accepts(person) && !RealisticAgeSystem.Overdue(person.Identity);
    }

    // 科举：候补的数据官员与有科名的人里，官阶够或有官职要的科名的(同 TryGetExamOfficer)
    private static PersonView DataExamOfficer(OfficeObject office, Kingdom kingdom)
    {
        if (office.meta_object.isRekt()) return default;
        City local = office.select_from_local ? office.meta_object as City : null;
        return BestData(Scope(office, kingdom), person =>
        {
            if (local != null && person.City != local || !Fits(person, office, kingdom)) return false;
            OfficeIdentity identity = person.GetIdentity();
            return identity != null &&
                   (identity.honoraryOfficial <= office.honorary || office.require_traits?.Any(person.HasTrait) == true);
        }, kingdom);
    }

    // 没有实体的候补里挑最合适的一位：先后同 BestPerson，按排好的名册从高往低找(见 OfficeCandidateRoster.Best)
    private static PersonView BestData(IEnumerable<Kingdom> scope, Func<PersonView, bool> fits, Kingdom kingdom) =>
        OfficeCandidateRoster.Best(scope, fits, Preference(kingdom),
            () => FavorsUpper(kingdom), person => IsUpper(kingdom, person));

    // 科举从哪些国挑(同 TryGetExamOfficer)：本地选的看官职所在的城、国；在帝国里看全帝国；不然看本国
    private static IEnumerable<Kingdom> Scope(OfficeObject office, Kingdom kingdom)
    {
        if (office.select_from_local)
            return new[] { office.meta_object as Kingdom ?? (office.meta_object as City)?.kingdom ?? kingdom };
        Kingdom realm = (office.meta_object as City)?.kingdom ?? office.meta_object as Kingdom ?? kingdom;
        return realm != null && realm.IsInEmpire() && realm.GetEmpire() is Empire empire ? empire.kingdoms_list : new[] { realm };
    }

    // 宗族：地图上的照 TryGetClanOfficer；再看没有实体的宗室(君主一族、帝室)与都城、官职所在城的豪强子弟(在本国、成年)，
    // 合择官偏好的宗室在先
    private static PersonView ClanPerson(OfficeObject office, Kingdom kingdom)
    {
        PersonView pick = PersonView.Of(TryGetClanOfficer(kingdom, office));
        if (pick.Exists) return pick;
        var royal = new List<PersonView>();
        var other = new List<PersonView>();
        // 储君不补官(立储不落成，储君多半没有实体)
        var seen = new HashSet<long> { kingdom.GetHeirPerson().Identity?.id ?? -1L };
        void Consider(PersonalClanIdentity identity, List<PersonView> list)
        {
            // 未成年的先跳过(收的都是没有实体的人，成不成年只看族谱)：不必为满门幼童逐个查人物表、所在城
            if (identity == null || identity.is_concubine || !seen.Add(identity.id) || identity.age < KinRoster.AdultAge) return;
            PersonView person = PersonView.Of(identity);
            if (person.Virtual && person.Kingdom == kingdom && Fits(person, office, kingdom)) list.Add(person);
        }
        Empire empire = kingdom.GetEmpire();
        var clans = new List<SpecificClan>();
        if (kingdom.RulerPerson().Identity?._specificClan is SpecificClan own) clans.Add(own);
        if (empire?.CoreKingdom == kingdom && empire.EmpireSpecificClan is SpecificClan imperial && !clans.Contains(imperial))
            clans.Add(imperial);
        foreach (SpecificClan clan in clans)
            foreach (PersonalClanIdentity identity in KinRoster.Lineage(clan).ToList())
                Consider(identity, royal);
        City seat = office.meta_object as City ?? kingdom.capital;
        foreach (City city in new[] { kingdom.capital, seat }.Where(city => city?.data != null).Distinct())
            foreach (SpecificClan clan in VirtualGenealogySystem.MagnatesOf(city))
                foreach (PersonalClanIdentity identity in clan.LivingPeople.ToList())
                    Consider(identity, other);
        Func<PersonView, bool> prefers = Preference(kingdom);
        if (royal.Any(prefers)) return BestPerson(royal, kingdom);
        if (other.Any(prefers)) return BestPerson(other, kingdom);
        pick = BestPerson(royal, kingdom);
        return pick.Exists ? pick : BestPerson(other, kingdom);
    }

    // 外藩来的(见 GuestOfficials)：有科名或做过官、眼下闲居的，储君不来；没有实体的先挑
    private static PersonView GuestPerson(OfficeObject office, Kingdom kingdom)
    {
        List<Kingdom> homes = GuestOfficials.Sources(office);
        if (homes.Count == 0) return default;
        var heirs = new HashSet<long>(homes.Select(home => home.GetHeirPerson().Identity?.id ?? -1L));
        bool Free(PersonView person) => !heirs.Contains(person.Identity?.id ?? 0L) && Fits(person, office, kingdom) &&
                                        !EmpireCraft.Scripts.GeneralSystems.WorldMap.ScenarioEventSystem.IsReserved(person) && !SpokenFor(person);
        PersonView pick = OfficeCandidateRoster.Best(homes, Free, Preference(kingdom), () => false, _ => false);
        if (pick.Exists) return pick;
        return BestPerson(OfficeCandidateRoster.Empire(homes).Where(unit => unit.HasOfficeIdentity()).Select(PersonView.Of)
            .Where(Free).ToList(), kingdom);
    }

    // 职业：地图上的照 TryGetProfessionOfficer；再看本国候补的数据官员与有科名的人
    private static PersonView ProfessionPerson(OfficeObject office, Kingdom kingdom)
    {
        PersonView pick = PersonView.Of(TryGetProfessionOfficer(kingdom, office));
        if (pick.Exists) return pick;
        return BestData(new[] { kingdom }, person => Fits(person, office, kingdom), kingdom);
    }

    // 挑最合适的一位(同 SelectBestCandidate)：合择官偏好的在先，族群等第按配额先尽上等，再按科名、才干(智谋+治事+外交)、年长
    private static PersonView BestPerson(List<PersonView> pool, Kingdom kingdom)
    {
        if (pool == null || pool.Count == 0) return default;
        List<PersonView> candidates = pool.Where(Preference(kingdom)).ToList();
        if (candidates.Count == 0) candidates = pool;
        if (FavorsUpper(kingdom))
        {
            List<PersonView> upper = candidates.Where(person => IsUpper(kingdom, person)).ToList();
            if (upper.Count > 0) candidates = upper;
        }
        return candidates.OrderByDescending(OfficePeople.ExamRank)
            .ThenByDescending(person => person.Stat("intelligence") + person.Stat("stewardship") + person.Stat("diplomacy"))
            .ThenByDescending(person => person.Age).First();
    }

    // 这一次先尽上等：族群等第按配额，种姓文明先尽祭司、武士(见 CasteSystem)
    private static bool FavorsUpper(Kingdom kingdom) => EthnicRankSystem.FavorsUpper(kingdom) || CasteSystem.Favors(kingdom);

    // 上等之人(同 EthnicRankSystem.IsUpper，没有实体的按族谱记的文化)
    private static bool IsUpper(Kingdom kingdom, PersonView person)
    {
        if (CasteSystem.Upper(kingdom, person)) return true;
        if (person.Body != null) return EthnicRankSystem.IsUpper(kingdom, person.Body);
        Empire empire = kingdom?.GetEmpire();
        EthnicRankRules.Scheme scheme = EthnicRankSystem.SchemeOf(empire);
        string culture = person.Identity?.culture;
        if (scheme == EthnicRankRules.Scheme.None || string.IsNullOrEmpty(culture)) return false;
        if (string.Equals(culture, CompositeEmpireService.GetRulingCulture(empire), global::System.StringComparison.Ordinal)) return true;
        return scheme == EthnicRankRules.Scheme.FourClasses && CultureService.IsValidCulture(culture) &&
               !CultureService.SameKin(culture, CompositeEmpireService.GetInstitutionalCulture(empire));
    }
    #endregion

    // 本国够格当君主的男子里声望最高的一位
    private static Actor MaleRuler(OfficeObject office, Kingdom kingdom)
    {
        Actor best = null;
        if (kingdom?.units == null) return null;
        foreach (Actor unit in kingdom.units)
        {
            if (unit == null || unit.isRekt() || !unit.isAlive() || !unit.isSexMale() || !unit.isAdult() || unit.IsRulerPerson() ||
                !unit.isUnitFitToRule() || !unit.CanServeOffice(kingdom) || unit.IsSkeleton() || !office.Accepts(unit)) continue;
            if (best == null || unit.renown > best.renown) best = unit;
        }
        return best;
    }

    #region 后宫的资格(2026-12-23 用户："选后宫会选出男的""而且没有选妃")
    // 妃位坐到几岁(过了另选，见 EmpireCraftEmpireBehCheckInnerOffice)；补位也只补这个岁数以内的
    public const int ConsortSeatAge = 35;
    private const int BrideAgeMax = 25;

    public static bool IsHarem(this OfficeObject office) => office?.leader_select_method == LeaderSelectMethod.Harem;

    // 后妃与在位君主异性：男君选女子，女君选男子
    public static ActorSex ConsortSex(ActorSex ruler) => ruler == ActorSex.Male ? ActorSex.Female : ActorSex.Male;

    public static PersonView Sovereign(OfficeObject office) =>
        office?.meta_object is Kingdom realm && realm.data != null && !realm.isRekt() ? realm.RulerPerson() : default;

    // 内廷的人：妃嫔(记为妾室的)、君主的配偶、先君的遗孀，不任后宫以外的官，也不入阁(2026-12-23 用户："很多妃子有时候就当上官")。
    // 本人就是君主的不算。以前只认在位君主的配偶：先帝一死，皇后就成了"前任官员"，凭后位攒下的官身排在候补前头
    public static bool InnerPalace(PersonView person)
    {
        PersonalClanIdentity self = person.Identity;
        if (self == null || person.IsKing) return false;
        if (self.is_concubine) return true;
        PersonalClanIdentity spouse = self.hasLover() ? SpecificClanManager.getPerson(self.lover.identity) : null;
        if (spouse == null) return false;
        return spouse.is_alive ? PersonView.Of(spouse).IsKing : LateRuler(spouse, person.Kingdom);
    }

    // 已故的这位是不是本国、本朝的先君(只看君主国；共和国的元首遗孀照常任官)
    private static bool LateRuler(PersonalClanIdentity late, Kingdom realm)
    {
        if (realm?.data == null || realm.isRekt()) return false;
        Empire empire = realm.GetEmpire();
        Kingdom head = empire?.CoreKingdom ?? realm;
        if (!RegimeManager.IsMonarchy(head.GetRegime()?.type)) return false;
        return realm.GetOrCreate().last_ruler_identity_id == late.id || head.GetOrCreate().last_ruler_identity_id == late.id ||
               empire?.data?.history?.Any(reign => EmpireCraft.Scripts.Layer.Empire.ReignPerson(reign)?.id == late.id) == true;
    }

    // 入宫前原任的官先卸下(后宫位号、君位不动)
    private static void LeavePost(PersonView person)
    {
        OfficeObject post = person.CurrentOffice;
        if (post == null || post.IsHarem() || post.ThroneRealm != null) return;
        if (post.is_local && post.meta_object is City city)
        {
            if (CityLeaders.DataMode(city)) CityLeaders.Vacate(city);
            else city.removeLeader();
        }
        else if (person.Body == null) post.ReleaseVirtualHolder();
        else post.RemoveActor();
    }

    // 后宫官位收不收这个人：与君主异性，没有别的在世配偶。君主空缺时不判
    public static bool HaremAccepts(OfficeObject office, PersonView person)
    {
        PersonView lord = Sovereign(office);
        if (!lord.Alive || lord.Identity == null) return true;
        return person.Sex == ConsortSex(lord.Sex) && (person.Identity == null || person.Identity.IsFreeToMarry(lord.Identity.id));
    }

    // 任上的人还是不是当今君主的后妃：先帝的后妃、同性的都不算(以前先帝的妃嫔占着妃位，新君要等她们过了三十五岁才选得了妃)
    public static bool BelongsInHarem(PersonView person, PersonView lord)
    {
        if (!person.Alive || !lord.Alive || person.Sex != ConsortSex(lord.Sex)) return false;
        if (person.Identity != null && lord.Identity != null && person.Identity.lover.identity == lord.Identity.id) return true;
        return person.Body != null && lord.Body != null && person.Body.lover == lord.Body;
    }

    private static bool IsWife(PersonView person, PersonView lord) =>
        person.Identity != null && lord.Identity != null && !person.Identity.is_concubine && lord.Identity.lover.identity == person.Identity.id;

    // 指定入宫(任命窗口、手机)：后位要本来就是正室，或君主眼下没有正室；妃位不收正室。不同宗、不是近亲
    public static bool MayEnterHarem(OfficeObject office, PersonView person)
    {
        PersonView lord = Sovereign(office);
        if (!HaremAllowed || !lord.Alive || lord.Identity == null || !person.Alive || person.Identity == null || person.IsKing ||
            !office.Accepts(person)) return false;
        bool wife = IsWife(person, lord);
        if (office.officeType == 13 ? !wife && !lord.Identity.IsFreeToMarry(-2L) : wife) return false;
        return BelongsInHarem(person, lord) || !KinshipRules.AreCloseKin(lord.Identity, person.Identity) &&
            !(lord.Identity._specificClan != null && SpecificClanManager.SameLineage(person.Identity._specificClan, lord.Identity._specificClan));
    }

    // 指定入宫先成婚(以前任命窗口只给官位，不立后也不纳妃)
    public static bool EnterHarem(OfficeObject office, PersonView person)
    {
        if (!MayEnterHarem(office, person)) return false;
        PersonView lord = Sovereign(office);
        if (office.officeType == 13)
        {
            if (!IsWife(person, lord))
            {
                // 妃嫔扶正：先移出妾室名单
                if (person.Identity.is_concubine)
                {
                    person.Identity.is_concubine = false;
                    lord.Identity.concubines?.RemoveAll(pair => pair.identity == person.Identity.id);
                }
                if (!VirtualGenealogySystem.Wed(lord.Identity, person.Identity)) return false;
            }
            if (lord.Body != null && person.Body != null)
            {
                lord.Body.lover = person.Body;
                person.Body.lover = lord.Body;
            }
        }
        else
        {
            if (!person.Identity.is_concubine) TakeConsort(lord, person);
            if (lord.Body != null && person.Body != null) person.Body.lover = lord.Body;
        }
        if (lord.City != null)
        {
            if (person.Body == null) person.MoveTo(lord.City);
            else if (person.Body.city != lord.City) person.Body.joinCity(lord.City);
        }
        return true;
    }

    // 任命窗口的后宫人选：现有的后妃在前，再是民间选秀选出来的(见 MaidenSelection)、地图上与核心国大族里适龄未婚的
    public static List<PersonView> HaremCandidates(OfficeObject office, Empire empire, int most, Func<PersonView, bool> wanted)
    {
        var found = new List<PersonView>();
        PersonView lord = Sovereign(office);
        PersonalClanIdentity self = lord.Identity;
        if (self == null || empire?.CoreKingdom?.cities == null) return found;
        var seen = new HashSet<long>();
        void Add(PersonView person)
        {
            if (found.Count >= most || person.Identity == null || !seen.Add(person.Identity.id) || !wanted(person) || !MayEnterHarem(office, person)) return;
            found.Add(person);
        }
        bool Young(PersonView person) => person.Age <= ConsortSeatAge && person.Identity?.is_concubine != true;
        if (self.hasLover()) Add(PersonView.Of(SpecificClanManager.getPerson(self.lover.identity)));
        foreach ((long _, long id) in self.concubines ?? new List<(long, long)>()) Add(PersonView.Of(SpecificClanManager.getPerson(id)));
        foreach (PersonView person in MaidenSelection.Waiting(lord)) Add(person);
        foreach (Actor actor in empire.getUnits().ToList())
        {
            if (found.Count >= most) break;
            if (actor?.data == null || actor.isRekt() || actor.data.sex != ConsortSex(lord.Sex) || !actor.isAdult() || actor.IsSkeleton() || actor.hasLover()) continue;
            PersonView person = PersonView.Of(actor);
            if (Young(person)) Add(person);
        }
        foreach (City city in empire.CoreKingdom.cities.Where(city => city?.data != null && !city.isRekt()).ToList())
        foreach (SpecificClan clan in VirtualGenealogySystem.MagnatesOf(city))
        foreach (PersonalClanIdentity one in clan.LivingPeople.ToList())
        {
            if (found.Count >= most) return found;
            if (KinRoster.Virtual(one) && one.sex == ConsortSex(lord.Sex) && Young(PersonView.Of(one))) Add(PersonView.Of(one));
        }
        return found;
    }

    // 按族谱纳妾(同 PersonalClanIdentity.setLover 的妾室一支)：妾的配偶记君主，君主的妾室名单记妾，两边各记生平
    public static void TakeConsort(PersonView lord, PersonView bride)
    {
        LeavePost(bride);
        PersonalClanIdentity self = lord.Identity, consort = bride.Identity;
        consort.lover = (self.specific_clan_id, self.id);
        consort.is_main = false;
        consort.is_concubine = true;
        self.is_main = true;
        self.concubines ??= new List<(long specific_clan, long identity)>();
        if (!self.concubines.Contains((consort.specific_clan_id, consort.id))) self.concubines.Add((consort.specific_clan_id, consort.id));
        // 纳妃的时刻记在实体的扩展数据上(没有实体的皇帝不记)；生平按人记
        lord.Body?.RecordAddLoverTime();
        lord.Note(string.Format(LM.Get("personal_history_took_concubine"), bride.Name),
            "personal_history_took_concubine", bride.Body?.id ?? -1L, consort.id);
        bride.Note(string.Format(LM.Get("personal_history_became_concubine"), lord.Name), "personal_history_became_concubine",
            lord.Id, self.id);
    }
    #endregion

    public static Actor TryGetHarem(OfficeObject pOffice, Kingdom pKingdom)
    {
        if (pOffice.meta_object.isRekt()) return null;
        if (!pKingdom.HasRulerPerson()) return null;
        if (pKingdom.IsEmpire())
        {
            Empire empire = pKingdom.GetEmpire();
            if (empire != null)
            {
                // 这一路(有小人的模式)纳妃立后都落在皇帝实体上；没有实体的皇帝不走这里
                var emperor = empire.EmperorBody;
                if (emperor?.GetPersonalIdentity() == null) return null;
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
                    // 只补与皇帝异性、没过妃位年纪的：以前不看，男的也补，过了岁数的换来换去，再不纳新人
                    ActorSex wanted = ConsortSex(emperor.data.sex);
                    Actor consort = lives.FirstOrDefault(a => !a.IsOnOffice() && a.data.sex == wanted && a.getAge() <= ConsortSeatAge) ??
                                    KinRoster.RealizeFirst(livingConsorts.Where(a => KinRoster.Virtual(a) && a.age >= KinRoster.AdultAge &&
                                            a.sex == wanted && a.age <= ConsortSeatAge &&
                                            KinRoster.KingdomOf(a)?.GetEmpire() == empire),
                                        a => a.CanServeOffice(pKingdom) && !a.IsSkeleton() && !a.IsOnOffice() && pOffice.Accepts(a), 2);
                    if (consort != null)
                    {
                        if (consort.city != emperor.city && emperor.city != null) consort.joinCity(emperor.city);
                        return consort;
                    }
                    Actor lover = NewConsort(empire, emperor, pKingdom, lives);
                    if (lover != null) return lover;
                }
                else
                {
                    if (emperor.hasLover() && emperor.lover.CanServeOffice(pKingdom))
                    {
                        // 同性的配偶不坐后位(后位空着)
                        return pOffice.Accepts(emperor.lover) ? emperor.lover : null;
                    }
                    // 族谱上在世的正室还没有实体(皇帝作储君时按族谱娶的，见 RoyalHouseSystem.PresentSpouse)：先按族谱判她任不任得了后位
                    // (在押、禁锢、未成年的任不了)，任得了才落成立后；任不了、落成不了的后位空着，不另娶(他已有正室)
                    if (!emperor.hasLover() && VirtualWife(emperor) is PersonalClanIdentity spouse)
                    {
                        if (!SpouseMayServe(spouse, pKingdom)) return null;
                        Actor wife = RoyalHouseSystem.PresentSpouse(emperor);
                        return wife != null && wife.CanServeOffice(pKingdom) ? wife : null;
                    }

                    Actor lover = NewEmpress(empire, emperor, pKingdom);
                    if (lover != null) return lover;
                }
            }
        }

        return null;
    }

    // 另纳一位妃嫔：帝国里成年、二十五岁以下、没有配偶(族谱上的也算)、不同族、不是近亲、与皇帝异性的人(地图上的人)
    private static Actor NewConsort(Empire empire, Actor emperor, Kingdom pKingdom, List<Actor> lives)
    {
        var lover = empire.getUnits().ToList().Find(a =>
            a.CanServeOffice(pKingdom) && a.data.sex == ConsortSex(emperor.data.sex) && a.isAdult() && a.age <= BrideAgeMax &&
            a.GetPersonalIdentity()?.IsFreeToMarry(emperor.GetPersonalIdentity().id) != false &&
            (a.clan == null || a.clan != emperor.clan) &&
            !a.hasLover() && !lives.Contains(a) && !KinshipRules.AreCloseKin(emperor, a));
        if (lover == null) return null;
        lover.lover = emperor;
        emperor.GetPersonalIdentity().setLover(lover, isCus:true);
        lover.joinCity(emperor.city);
        return lover;
    }

    // 另立一位皇后(皇帝没有正室)：同上，结为配偶
    private static Actor NewEmpress(Empire empire, Actor emperor, Kingdom pKingdom)
    {
        var lover = empire.getUnits().ToList().Find(a =>
            a.CanServeOffice(pKingdom) && a.data.sex == ConsortSex(emperor.data.sex) && a.isAdult() && a.age <= BrideAgeMax &&
            a.GetPersonalIdentity()?.IsFreeToMarry(emperor.GetPersonalIdentity().id) != false &&
            (a.clan == null || a.clan != emperor.clan) &&
            !a.hasLover() && !a.IsSkeleton() && !KinshipRules.AreCloseKin(emperor, a));
        if (lover == null) return null;
        lover.lover = emperor;
        emperor.setLover(lover);
        emperor.GetPersonalIdentity().setLover(lover, isCus:false);
        lover.joinCity(emperor.city);
        return lover;
    }

    // 纯净地图的后宫(按人，2026-12-01 第 7 期)：族谱上没有实体的妃嫔、皇帝没有实体的正室直接任后宫官位，不落成；
    // 地图上现成的妃嫔与皇帝的配偶照旧；都没有再照原样从帝国里纳一位(地图上的人)
    private static PersonView HaremPerson(OfficeObject pOffice, Kingdom pKingdom)
    {
        if (pOffice.meta_object.isRekt() || !pKingdom.HasRulerPerson() || !pKingdom.IsEmpire()) return default;
        Empire empire = pKingdom.GetEmpire();
        // 皇帝按人认(君主改纯数据的国里皇帝没有实体，见 KingdomRulers)：有实体的照旧(地图上的配偶、从帝国里纳人)；
        // 没有实体的只走族谱那一路(族谱上的正室、妃嫔，再从豪强大族里按族谱立后纳妃)，不为选后宫落成
        PersonView sovereign = empire != null ? empire.EmperorPerson : default;
        Actor emperor = sovereign.Body;
        PersonalClanIdentity self = sovereign.Identity;
        if (!sovereign.Alive || self == null) return default;
        if (pOffice.officeType == 13)
        {
            if (emperor != null && emperor.hasLover() && emperor.lover.CanServeOffice(pKingdom))
                return pOffice.Accepts(emperor.lover) ? PersonView.Of(emperor.lover) : default;
            if ((emperor == null || !emperor.hasLover()) && VirtualWife(self) is PersonalClanIdentity spouse)
            {
                PersonView wife = PersonView.Of(spouse);
                return SpouseMayServe(spouse, pKingdom) && !wife.InOffice && pOffice.Accepts(wife) ? wife : default;
            }
            PersonView empress = emperor != null ? PersonView.Of(NewEmpress(empire, emperor, pKingdom)) : default;
            return empress.Exists ? empress : VirtualEmpress(empire, sovereign, pKingdom, pOffice);
        }
        List<PersonalClanIdentity> livingConsorts = (self.concubines ?? new List<(long, long)>())
            .Select(pair => SpecificClanManager.getPerson(pair.identity))
            .Where(person => person != null && person.is_alive).ToList();
        var lives = livingConsorts.Where(KinRoster.OnMap).Select(person => person._actor)
            .Where(actor => actor.CanServeOffice(pKingdom) && !actor.IsSkeleton()).ToList();
        // 过了妃位年纪的不补(以前补进来当场又嫌年长，几位年长的换来换去，再不纳新人)；男女由 Accepts 把关
        Actor present = lives.FirstOrDefault(actor => !actor.IsOnOffice() && actor.getAge() <= ConsortSeatAge && pOffice.Accepts(actor));
        if (present != null)
        {
            City court = sovereign.City;
            if (court != null && present.city != court) present.joinCity(court);
            return PersonView.Of(present);
        }
        foreach (PersonalClanIdentity person in livingConsorts.Where(KinRoster.Virtual))
        {
            PersonView consort = PersonView.Of(person);
            if (consort.Adult && consort.Age <= ConsortSeatAge && consort.Kingdom?.GetEmpire() == empire && !consort.InOffice && pOffice.Accepts(consort))
                return consort;
        }
        PersonView fresh = emperor != null ? PersonView.Of(NewConsort(empire, emperor, pKingdom, lives)) : default;
        return fresh.Exists ? fresh : VirtualConsort(empire, sovereign, pKingdom, pOffice);
    }

    // 地图上没有合适的人(纯净地图下多半如此)：从族谱里挑一位适龄、与皇帝异性的——核心国各城的豪强大族里没有实体、成年、二十五岁以下、
    // 未婚、不同族、不是近亲、能任这个官位的(同 NewConsort/NewEmpress 的条件)，按族谱纳为妃嫔/立为皇后，不落成，随驾住进皇帝所在的城
    private static PersonView VirtualBride(Empire empire, PersonView emperor, Kingdom kingdom, OfficeObject office)
    {
        PersonalClanIdentity self = emperor.Identity;
        Kingdom core = empire?.CoreKingdom;
        if (self == null || core?.cities == null) return default;
        SpecificClan own = self._specificClan;
        var seen = new HashSet<long>();
        foreach (City city in core.cities.Where(city => city?.data != null && !city.isRekt())
                     .OrderByDescending(city => city == core.capital).ToList())
        foreach (SpecificClan clan in VirtualGenealogySystem.MagnatesOf(city))
        foreach (PersonalClanIdentity person in clan.LivingPeople.ToList())
        {
            if (person == null || !seen.Add(person.id) || !KinRoster.Virtual(person) || person.sex != ConsortSex(emperor.Sex)) continue;
            if (person.age < KinRoster.AdultAge || person.age > BrideAgeMax || person.is_concubine || person.hasLover()) continue;
            if (own != null && SpecificClanManager.SameLineage(person._specificClan, own)) continue;
            if (KinshipRules.AreCloseKin(self, person)) continue;
            PersonView bride = PersonView.Of(person);
            if (!bride.CanServeOffice(kingdom) || bride.InOffice || !office.Accepts(bride)) continue;
            return bride;
        }
        // 各家都没有合适的：在一家大族里新记一位适龄的入谱(同 RoyalHouseSystem.FindVirtualConsort)，免得妃位一直空着
        if (!office.OpenToRecruits) return default;
        foreach (City city in core.cities.Where(city => city?.data != null && !city.isRekt()).OrderByDescending(city => city == core.capital).ToList())
        {
            SpecificClan host = VirtualGenealogySystem.MagnatesOf(city).FirstOrDefault(clan => own == null || !SpecificClanManager.SameLineage(clan, own));
            if (host == null) continue;
            PersonalClanIdentity fresh = VirtualGenealogySystem.RecordSpouse(host, city, ConsortSex(emperor.Sex),
                UnityEngine.Random.Range(KinRoster.AdultAge, BrideAgeMax + 1), self.species);
            PersonView recruit = fresh != null ? PersonView.Of(fresh) : default;
            return recruit.Exists && office.Accepts(recruit) ? recruit : default;
        }
        // 各城没有外姓大族：从民间选一位
        PersonView commoner = MaidenSelection.Recruit(emperor, core);
        return commoner.Exists && DirectHarem.Fits(emperor, commoner) && office.Accepts(commoner) ? commoner : default;
    }

    private static PersonView VirtualConsort(Empire empire, PersonView emperor, Kingdom kingdom, OfficeObject office)
    {
        PersonView bride = VirtualBride(empire, emperor, kingdom, office);
        PersonalClanIdentity self = emperor.Identity, consort = bride.Identity;
        if (consort == null || self == null || !consort.IsFreeToMarry(self.id)) return default;
        TakeConsort(emperor, bride);
        if (emperor.City != null) bride.MoveTo(emperor.City);
        return bride;
    }

    private static PersonView VirtualEmpress(Empire empire, PersonView emperor, Kingdom kingdom, OfficeObject office)
    {
        PersonalClanIdentity self = emperor.Identity;
        // 已有在世正室的不另娶(先看，免得白记一位入谱)
        if (self?.IsFreeToMarry(-2L) != true) return default;
        PersonView bride = VirtualBride(empire, emperor, kingdom, office);
        // 按族谱成婚，皇帝为主(见 VirtualGenealogySystem.Wed)
        if (bride.Identity == null || !VirtualGenealogySystem.Wed(self, bride.Identity)) return default;
        if (emperor.City != null) bride.MoveTo(emperor.City);
        return bride;
    }
    // 君主族谱上在世、还没有实体的正室
    private static PersonalClanIdentity VirtualWife(Actor ruler) => VirtualWife(ruler?.GetPersonalIdentity());

    private static PersonalClanIdentity VirtualWife(PersonalClanIdentity self)
    {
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
        // 推举次序按人排(候选的诸侯多半没有实体)，排第一的这一刻才请他本人出面；没坐上的由调用方并回(同储君)
        var first = RankElectivePeople(pKingdom).FirstOrDefault();
        if (!first.candidate.Alive) return null;
        return first.candidate.Body ?? KingdomRulerSummon.Take(first.realm, null, out fresh);
    }

    // 选举制首领(封建选帝、古典共和元老院)的推举次序：同派系的选帝侯/元老票数 → 偏好人选 → 威望 → 兵力。
    // 候选人是帝国各成员国(不含中央)的君主。帝国窗口的元老院示意图也按这个次序画
    public static List<(Actor candidate, int votes)> RankElectiveCandidates(Kingdom pKingdom) =>
        // 旧接口(只给有实体的候选)：界面改读 RankElectivePeople 之前留着
        RankElectivePeople(pKingdom).Where(item => item.candidate.Body != null)
            .Select(item => (item.candidate.Body, item.votes)).ToList();

    // 派系按人：有实体照实体，没有的照派系名单查
    private static FixedFaction FactionOfPerson(Empire empire, PersonView person) =>
        person.Body != null ? person.Body.GetFaction() : FactionPeople.FactionOf(person, empire);

    // 推举次序按人排(2026-12-02 君主改纯数据：选帝侯、元老与候选的诸侯多半没有实体，见 KingdomRulers)。realm 是候选人自家的国
    public static List<(PersonView candidate, Kingdom realm, int votes)> RankElectivePeople(Kingdom pKingdom)
    {
        Empire empire = pKingdom?.GetEmpire();
        if (empire == null) return new List<(PersonView, Kingdom, int)>();
        List<FixedFaction> electorFactions = empire.GetCabinetPeople()
            .Where(elector => elector.Alive)
            .Select(elector => FactionOfPerson(empire, elector))
            .ToList();

        // 帝国自由城市的市长、主教领的主教不是诸侯，不当选皇帝(以前自由城市的市长当选，整座城成了帝国中央，见 HolyRomanSystem.Members)
        return empire.kingdoms_list
            .Where(kingdom => kingdom != null && !kingdom.isRekt() && kingdom != pKingdom &&
                              HolyRomanSystem.Estate(kingdom) == HolyRomanSystem.EstateNone)
            .Select(kingdom => (realm: kingdom, candidate: kingdom.RulerPerson()))
            // 有实体的照旧另查能不能统治、不是骷髅(没有实体的是族谱里的常人，不查这两样)
            .Where(item => item.candidate.Alive && item.candidate.Adult && item.candidate.CanServeOffice(pKingdom) &&
                           (item.candidate.Body == null ||
                            item.candidate.Body.isUnitFitToRule() && !item.candidate.Body.IsSkeleton()))
            .Select(item =>
            {
                FixedFaction faction = FactionOfPerson(empire, item.candidate);
                return (item.candidate, item.realm, votes: electorFactions.Count(other => other == faction));
            })
            .OrderByDescending(item => item.votes)
            .ThenByDescending(item => IsPreferredOfficeCandidate(item.candidate, pKingdom))
            .ThenByDescending(item => item.candidate.Renown)
            .ThenByDescending(item => item.realm.countTotalWarriors())
            .ToList();
    }

    // 没有元老院的古典共和：偏好人选优先，其次兵力最强的成员国君主(同 TryGetStrongerLeader)。按人排，没有实体的国君也在
    public static List<(PersonView candidate, Kingdom realm)> RankStrongestPeople(Kingdom pKingdom)
    {
        Empire empire = pKingdom?.GetEmpire();
        if (empire == null) return new List<(PersonView, Kingdom)>();
        return empire.kingdoms_list
            .Where(kingdom => kingdom != null && !kingdom.isRekt() && kingdom.RulerPerson().CanServeOffice(pKingdom))
            .OrderByDescending(kingdom => IsPreferredOfficeCandidate(kingdom.RulerPerson(), pKingdom))
            .ThenByDescending(kingdom => kingdom.countTotalWarriors())
            .Select(kingdom => (kingdom.RulerPerson(), kingdom)).ToList();
    }

    // 旧接口(只给有实体的)：界面改读 RankStrongestPeople 之前留着
    public static List<Actor> RankStrongestCandidates(Kingdom pKingdom) =>
        RankStrongestPeople(pKingdom).Where(item => item.candidate.Body != null).Select(item => item.candidate.Body).ToList();

    private static Actor TryGetStrongerLeader(OfficeObject pOffice, Kingdom pKingdom) => TryGetStrongerLeader(pOffice, pKingdom, out _);

    // fresh：挑中的国君是为这次即位刚落成的(没坐上的由调用方并回，见 SelectRuler)
    private static Actor TryGetStrongerLeader(OfficeObject pOffice, Kingdom pKingdom, out bool fresh)
    {
        fresh = false;
        if (pOffice.meta_object.isRekt()) return null;
        if (pKingdom.IsEmpire()&&pOffice.meta_object.meta_type == MetaType.Kingdom)
        {
            Kingdom kingdom =  null;
            int currentWarriors = 0;
            Empire empire = pKingdom.GetEmpire();
            // 各成员国的国君按人挑(没有实体的也在候选里，见 KingdomRulers)，挑定了才请他本人出面：
            // 没有实体的这时落成；没坐上的照旧是原国的君主，闲着的实体由王位检查并回(KingdomRulers.FoldIdle)
            foreach (var k in empire.kingdoms_list)
            {
                if (k == null || k.isRekt() || !k.RulerPerson().CanServeOffice(pKingdom)) continue;
                if (k.countTotalWarriors() >= currentWarriors)
                {
                    kingdom = k;
                    currentWarriors = k.countTotalWarriors();
                }
            }
            Kingdom preferred = empire.kingdoms_list
                .Where(k => k != null && !k.isRekt() && k.RulerPerson().CanServeOffice(pKingdom) &&
                            IsPreferredOfficeCandidate(k.RulerPerson(), pKingdom))
                .OrderByDescending(k => k.countTotalWarriors())
                .FirstOrDefault();
            Kingdom chosen = preferred ?? kingdom;
            return chosen == null ? null : KingdomRulerSummon.Take(chosen, null, out fresh);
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
        // 君主改纯数据的国里落成的君主实体(isKing() 是假)：按国官职认他是哪国的君主
        if (unit.IsRulerPerson()) return !ReferenceEquals(target, KingdomRulers.RealmOf(unit));
        City led = CityLeaders.CityOf(unit);
        return led != null && !ReferenceEquals(target, led);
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
            if (unit.isUnitFitToRule() && unit.isAdult() && unit.CanServeOffice(pKingdom) && !unit.IsEmperorPerson() && !unit.IsOnOffice() && unit.hasClan()&& (!unit.IsRulerPerson()||(unit.IsRulerPerson()&&unit.kingdom.GetRegime().GetLeaderSelectMethod()!=LeaderSelectMethod.Succession)))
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

            if (unit.IsRulerPerson() || unit.IsCityLeaderPerson() || unit.IsOnOffice() || !unit.isAdult() || !unit.CanServeOffice(pKingdom) || unit.IsSkeleton())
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
        // 君主改纯数据的国：记着的原版氏族常被回收(纯净地图下没有实体成员)，王族子弟另照本国宗族认(见 KingdomRulers.HouseOf)
        SpecificClan house = KingdomRulers.DataMode(pKingdom) ? KingdomRulers.HouseOf(pKingdom) : null;
        using ListPool<Actor> listPool = new ListPool<Actor>();
        using ListPool<Actor> listPool2 = new ListPool<Actor>();
        foreach (City city in pKingdom.cities)
        {
            foreach (Actor unit in city.units)
            {
                if (unit.isUnitFitToRule() && unit.isAdult() && unit.CanServeOffice(pKingdom) && !unit.IsRulerPerson() && !unit.IsCityLeaderPerson() && unit.hasClan()&&!unit.IsOnOffice() && !unit.IsSkeleton() &&
                    (office == null || office.Accepts(unit)))
                {
                    if (clan != null && unit.clan == clan || house != null && unit.GetSpecificClan() == house)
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
        if (FavorsUpper(kingdom))
        {
            foreach (Actor unit in candidates)
                if (IsUpper(kingdom, PersonView.Of(unit))) upper.Add(unit);
            if (upper.Any()) candidates = upper;
        }
        if (kingdom.hasCulture())
            return ListSorters.getUnitSortedByAgeAndTraits(candidates, kingdom.culture);
        candidates.Sort(ListSorters.sortUnitByAgeOldFirst);
        return candidates.ElementAt(0);
    }
}
