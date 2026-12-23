using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems.Succession;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;

namespace EmpireCraft.Scripts.GeneralSystems;

// 推恩令(华夏制度树「推恩令」节点)。本文化施行后，帝国内实行世袭的封国国王去世时(用户 2026-12-12 改定"封侯食邑，城归郡县"；
// 以前诸子各立一国，小国越分越多，永远走不到郡县)：
//   · 各房子孙算起(子亡孙继，见 FiefLine)：嫡长一房承袭封国(都城与原法理头衔不变)，其余各房封侯食邑，
//     那座城由朝廷设郡县治理(见 CityPeerageSystem)。一次至多分去都城以外的一半，几代下来只剩都城；
//   · 只剩一城：该城也改设郡县，嗣子留王号食邑；本来就没有法理头衔的小封国留侯爵；
//   · 绝嗣(没有可以承袭的子孙)：封国全部城市收归帝国，设为行政区(郡县)，原法理由行政区接管；
//   · 强藩抗命：封国自主压过朝廷权威时可能拒行推恩，朝廷兴兵(胜则除国)或作罢(见 VassalInvestitureService.AnswerDefiance)。
// 只有一房子孙、又不止一城的照常继承。世袭的军府、羁縻之地不在推恩之列，只在绝嗣时收回。
// 西方封建制的分割继承(partible)也走这里：诸子各得一城立国，不封侯、不设郡县。
public static class GraceEdictService
{
    // 推恩令 / 郡国并行(封国绝嗣则除国为郡，分封制下也能设郡) 分别由制度特性
    // grace_edict / commandery_kingdom 提供，任何线的节点都可以声明。

    public static bool IsCommanderyKingdomActive(Empire empire) =>
        empire != null && !empire.isRekt() && !empire.IsArchived() &&
        InstitutionSystem.HasFeature(empire, InstitutionFeatures.CommanderyKingdom);

    // 由 EmpireCraftKingdomBehCheckKing 在封国没有国王时调用；返回 true 表示已按推恩令处理完毕。
    public static bool TryHandleVacancy(Kingdom fief)
    {
        if (fief == null || fief.isRekt() || fief.HasRulerPerson()) return false;
        KingdomExtension.KingdomExtraData data = fief.GetOrCreate();
        long lastKingIdentityId = data.last_king_identity_id;
        if (lastKingIdentityId < 0) return false;
        data.last_king_identity_id = -1L;

        Empire empire = fief.GetEmpire();
        if (fief.IsEmpire() || empire == null || empire.isRekt() || empire.IsArchived() ||
            empire.CoreKingdom == null || empire.CoreKingdom == fief || ZhouEraSystem.RoyalReclaimBlocked(empire) ||
            // 霸府时局里受过封的镇也是世袭军府，朝廷分不动、收不回
            HegemonCourt.IsLord(fief))
            return false;
        bool graceEdict = InstitutionSystem.HasFeature(empire, InstitutionFeatures.GraceEdict);
        bool commanderyKingdom = IsCommanderyKingdomActive(empire);
        // 封建制帝国的分割继承(见 HolyRomanSystem.RollPartible)：诸子分城，绝嗣照常继承
        bool partible = !graceEdict && HolyRomanSystem.RollPartible(empire, fief);
        // 附庸王国、亲王封地、行省制汗国的兀鲁思：绝嗣并为行省/辖区(见 PartialEnfeoffment.RevertsOnExtinction)
        bool partialGrant = PartialEnfeoffment.RevertsOnExtinction(empire, fief);
        if (!graceEdict && !commanderyKingdom && !partible && !partialGrant) return false;
        Regime regime = fief.GetRegime();
        if (regime == null || regime.GetLeaderSelectMethod() != LeaderSelectMethod.Succession) return false;

        PersonalClanIdentity lastKing = SpecificClanManager.getPerson(lastKingIdentityId);
        if (lastKing == null) return false;
        // 各房子孙按族谱判、不落成(2026-12-01 第 5 期)：地图上的照实体判，虚拟族人看族谱(在世、可承嗣、所在的城属本帝国)；
        // 真要承袭、立国时才落成复核，不合格的当场并回人口
        bool Fit(Actor actor) => FiefLine.Fit(empire, actor);
        List<PersonalClanIdentity> sons = new FiefLine(empire, lastKing).Branches(lastKing).Distinct().ToList();

        // 绝嗣：除国为郡(推恩令、郡国并行)，或并为行省(附庸王国、亲王封地、兀鲁思)
        bool Extinct()
        {
            if (!graceEdict && !commanderyKingdom && !partialGrant) return false;
            string fiefName = fief.GetKingdomName();
            Kingdom division = Reclaim(empire, fief, lastKing.name, announce: graceEdict);
            if (!graceEdict && commanderyKingdom)
                Record(empire, null, "commandery_kingdom_reclaim_history", lastKing.name, fiefName);
            else if (!graceEdict)
                Record(empire, null, "partial_grant_reclaim_history", lastKing.name, fiefName,
                    division?.GetKingdomFullName() ?? empire.CoreKingdom.GetKingdomName());
            return true;
        }

        if (sons.Count == 0) return Extinct();
        sons = FiefHeirSystem.HeirFirst(fief, sons);
        // 该请封却没册过世子的(见 FiefHeirSystem)：名分不定，朝廷可能就势除国，嗣子只留都城的食邑；强藩朝廷不敢动
        bool lacksPatent = FiefHeirSystem.NeedsPatent(empire, fief) && !sons.Any(son => FiefHeirSystem.Invested(fief, son));
        if (lacksPatent && (graceEdict || commanderyKingdom) && empire.SupportsAdministration() && FiefHeirSystem.RollRevert() &&
            !VassalInvestitureService.DefiesPartition(empire, fief) &&
            Dissolve(empire, fief, lastKing.name, sons[0], "fief_heir_revert_history"))
        {
            VassalReduction.Alarm(empire, null, VassalReductionRules.AlarmPeace);
            return true;
        }
        List<City> otherCities = (fief.cities ?? new List<City>())
            .Where(city => city != null && !city.isRekt() && city != fief.capital)
            .OrderByDescending(city => city.GetCityStrategicValue().Total).ThenBy(city => city.id)
            .ToList();
        // 推恩令要有郡县可设；设不了行政区的政体(别的文化吸收了推恩令)照老办法，诸子各立一小国
        if (graceEdict && empire.SupportsAdministration())
        {
            // 世袭的埃米尔是行省坐大来的，不是封国，另有收放(见 EmirateSystem)
            if (EmirateSystem.Applies(empire) || fief.IsAdministrativeKingdomType() || JimiSystem.IsJimiAdministration(fief)) return false;
            if (otherCities.Count == 0) return Dissolve(empire, fief, lastKing.name, sons[0]);
            return sons.Count > 1 && Partition(empire, fief, lastKing.name, sons, otherCities, lacksPatent);
        }
        // 只有郡国并行、没有推恩令时，有子嗣就照常继承，不拆分(不落成，即位时再落成)
        if (!partible && !graceEdict) return false;
        if (sons.Count < 2 || otherCities.Count == 0) return false;

        // 嫡长子承袭、其余诸子各得一城(城多于子时多出的归嫡长子)：嫡长子即位要落成(即位眼下带着实体办)；
        // 君主改纯数据的国里其余诸子按人受封立国，不落成(见 KingdomFounding.Found)，别的照旧要几位落成几位
        bool byPerson = KingdomRulers.DataMode(fief);
        var heirs = new List<(PersonView son, bool fresh)>();
        foreach (PersonalClanIdentity identity in sons)
        {
            if (heirs.Count > otherCities.Count) break;
            PersonView son;
            bool fresh = false;
            if (byPerson && heirs.Count > 0)
            {
                son = PersonView.Of(identity);
                if (!son.Alive || son.Body != null && !Fit(son.Body) || KingdomRulers.IsRuler(son)) continue;
            }
            else
            {
                Actor actor = PersonRef.Take(identity, Fit, out fresh);
                if (actor == null) continue;
                son = PersonView.Of(actor);
            }
            if (heirs.All(entry => entry.son.Id != son.Id)) heirs.Add((son, fresh));
        }
        // 族谱上的子嗣一个都落成不了：同绝嗣(以前落成不了的也不算子嗣)
        if (heirs.Count == 0) return Extinct();
        if (heirs.Count < 2)
        {
            // 落成复核下来不到两位：不拆分，照常继承(刚落成的并回人口，即位时再落成)
            foreach ((PersonView son, bool fresh) in heirs) PersonRef.Release(son.Body, fresh);
            return false;
        }

        Actor eldest = heirs[0].son.Body;
        var granted = new List<string>();
        foreach (var ((son, fresh), city) in heirs.Skip(1).Zip(otherCities, (entry, city) => (entry, city)))
        {
            if (CreateCityFief(empire, regime, city, son))
                granted.Add($"{son.Name}({city.GetCityName()})");
            else PersonRef.Release(son.Body, fresh);
        }
        Crown(fief, eldest);

        string content = string.Format(LM.Get("hre_partible_history"), lastKing.name, eldest.getName(),
            fief.GetKingdomName(), string.Join(LM.Get("list_separator"), granted));
        empire.RecordHistory(directContent: content, actorId: eldest.id, kingdomId: fief.id);
        EmpireCraft.Scripts.HelperFunc.TranslateHelper.LogEventMessage(content, fief);
        return true;
    }

    // 推恩：嫡长一房承袭，其余各房封侯食邑，所食之城改设郡县。强藩可能抗命，那就一城不分
    private static bool Partition(Empire empire, Kingdom fief, string lastKingName, List<PersonalClanIdentity> sons, List<City> otherCities, bool lacksPatent)
    {
        Actor eldest = null;
        foreach (PersonalClanIdentity son in sons)
        {
            eldest = PersonRef.Take(son, actor => FiefLine.Fit(empire, actor), out _);
            if (eldest != null) break;
        }
        // 族谱上有人却一个都落成不了：照常继承，不当绝嗣收国
        if (eldest == null) return false;
        long heirId = PersonView.Of(eldest).Identity?.id ?? -1L;
        List<PersonalClanIdentity> younger = sons.Where(son => son.id != heirId).ToList();

        string fiefName = fief.GetKingdomName();
        if (VassalInvestitureService.DefiesPartition(empire, fief))
        {
            Crown(fief, eldest);
            bool war = VassalInvestitureService.AnswerDefiance(empire, fief, eldest);
            // 兴兵讨伐：其余藩属自危(见 VassalReduction)
            if (war) VassalReduction.Alarm(empire, fief, VassalReductionRules.AlarmForce);
            Record(empire, fief, war ? "grace_edict_defiance_war_history" : "grace_edict_defiance_yield_history",
                lastKingName, eldest.getName(), fiefName);
            return true;
        }

        var granted = new List<string>();
        foreach ((PersonalClanIdentity son, City city) in younger.Zip(otherCities, (son, city) => (son, city))
                     .Take(FiefHeirSystem.Cuts(lacksPatent, otherCities.Count, younger.Count)))
        {
            city.joinAnotherKingdom(empire.CoreKingdom);
            if (city.kingdom != empire.CoreKingdom) continue;
            // 先记爵再设郡：记了爵的城不会被按法理还给封国(见 Empire.CanTransferPartitionCity)
            string name = CityPeerageSystem.Grant(empire, city, PersonView.Of(son), PeeragesLevel.peerages_4, city.GetCityName());
            empire.SettleAdministration(new List<City> { city }, city.GetTitle());
            granted.Add($"{son.name}({name})");
        }
        Crown(fief, eldest);
        if (granted.Count == 0) return true;
        // 诸子感恩朝廷，承国的嫡长失了地，心里记着
        VassalInvestitureService.RaiseCourtFaction(empire, 1);
        VassalReduction.Resent(empire, fief, VassalReductionRules.AlarmPeace);
        Record(empire, fief, "grace_edict_partition_history", lastKingName, eldest.getName(), fiefName, string.Join(LM.Get("list_separator"), granted));
        return true;
    }

    // 只剩一城：也改设郡县，嗣子留爵号食邑(有法理头衔的封国留王号，以城立的小国留侯爵)
    // 没册过世子而除国的(historyKey 另给)：不止一城，全国的城一并收归郡县
    private static bool Dissolve(Empire empire, Kingdom fief, string lastKingName, PersonalClanIdentity heir,
        string historyKey = "grace_edict_dissolve_history")
    {
        City seat = fief.capital ?? fief.cities?.FirstOrDefault();
        if (seat == null || seat.isRekt()) return false;
        List<City> others = (fief.cities ?? new List<City>()).Where(city => city != null && !city.isRekt() && city != seat).ToList();
        KingdomTitle title = fief.GetMainTitle();
        string fiefName = fief.GetKingdomName();
        // 同 Partition：城归朝廷，先记爵再设郡
        seat.joinAnotherKingdom(empire.CoreKingdom);
        if (seat.kingdom != empire.CoreKingdom) return false;
        string name = CityPeerageSystem.Grant(empire, seat, PersonView.Of(heir),
            title != null ? PeeragesLevel.peerages_2 : PeeragesLevel.peerages_4, title?.data?.name ?? seat.GetCityName());
        foreach (City city in others) city.joinAnotherKingdom(empire.CoreKingdom);
        empire.SettleAdministration(others.Where(city => city.kingdom == empire.CoreKingdom).Prepend(seat).ToList(), title);
        Record(empire, null, historyKey, lastKingName, fiefName, heir.name, name);
        return true;
    }

    // 抗命的封国被王师平定：除国，改设郡县
    // fief 可能已在战中被打光；cityIds 是开战时它的城(都城排第一)，战中归了别家诸侯的也收回来(人家的都城、已是郡县的不动)
    public static void Abolish(Empire empire, Kingdom fief, string fiefName, string kingName, List<long> cityIds)
    {
        bool standing = fief != null && !fief.isRekt();
        List<City> former = (cityIds ?? new List<long>()).Select(id => World.world.cities.get(id)).Where(city => city != null && !city.isRekt()).ToList();
        KingdomTitle title = (standing ? fief.GetMainTitle() : null) ?? former.FirstOrDefault()?.GetTitle();
        IEnumerable<City> taken = former.Where(city => city.kingdom != fief && city.kingdom?.GetEmpire() == empire &&
                                                       !city.kingdom.IsAdministrativeKingdomType() && !EnfeoffmentHelper.IsRealmCapital(city));
        Annex(empire, (standing ? fief.cities : new List<City>()).Concat(taken).ToList(), title);
        Record(empire, null, "grace_edict_defiance_crushed_history", kingName, fiefName);
    }

    // 分割继承的次子们各得一城：立为只用城市名的小封国，不带法理头衔，同样世袭、归属帝国
    private static bool CreateCityFief(Empire empire, Regime parentRegime, City city, PersonView son)
    {
        if (city == null || city.isRekt() || EnfeoffmentHelper.IsRealmCapital(city)) return false;
        // 推恩：受命立国，不许自立的闸放行(见 SecessionGate)；没有实体的次子按人立国(见 KingdomFounding.Found)
        Kingdom cityFief = SecessionGate.Sanctioned(() => KingdomFounding.Found(city, son));
        if (cityFief == null) return false;
        // 受封的次子原是别城的城主(纯净地图下按城官职认)：那城的城主之位空出来，不兼着当国君
        CityLeaders.CityOf(son)?.removeLeader();

        cityFief.SetRegimeType(parentRegime.type);
        cityFief.LoadRegime();
        Regime regime = cityFief.GetRegime();
        if (regime != null)
        {
            regime.SetLeaderSelectMethod(LeaderSelectMethod.Succession);
            regime.SetAllowSupportCenterArmy(false);
            // 税级是本国向百姓收税的税率(见 KingdomExtension.GetTaxRate)：以前设成"无"，分出来的小封国一分税收不上
            regime.SetTaxLevel(TaxLevel.Low);
        }
        if (cityFief.HasMainTitle()) cityFief.RemoveMainTitle();
        string cityName = city.GetCityName();
        cityFief.data.name = cityName;
        cityFief.SetKingdomCoreName(cityName, cityName);
        cityFief.SetFiedTimestamp(World.world.getCurWorldTime());
        empire.join(cityFief, true, true);
        return true;
    }

    internal static void Crown(Kingdom fief, Actor heir)
    {
        heir.removeFromArmy();
        // 原是城主的，城主之位空出来(纯净地图下按城官职认，见 CityLeaderSummon.StepDown)
        CityLeaderSummon.StepDown(heir);
        // 君位(国官职，没有就新设)任上他；设君主走 KingdomRulers(君主改纯数据的国不设原版 king)
        OfficeObject office = KingdomRulers.Seat(fief);
        if (office != null) office.SetActor(heir);
        else KingdomRulers.Appoint(fief, heir);
    }

    public static bool IsActive(Empire empire) =>
        empire != null && !empire.isRekt() && !empire.IsArchived() && InstitutionSystem.HasFeature(empire, InstitutionFeatures.GraceEdict);

    // 推恩令下一人不得兼领两国：某人刚成为 kingdom 的国王时，如果他还是同一帝国里别的封国的国王，
    // 那个封国从他的宗室里另立一君(子女→兄弟姐妹→同宗族其他成年人)；宗室无人可立则收归郡县。
    // 由 KingdomPatch 的 setKing 补丁调用。帝国核心王国不会被这样处理。
    public static void OnKingCrowned(Kingdom kingdom, Actor king)
    {
        if (king == null || king.isRekt()) return;
        OnKingCrowned(kingdom, PersonView.Of(king));
    }

    // 按人(纯数据君主即位没有实体，见 KingdomRulers 的即位入口)
    public static void OnKingCrowned(Kingdom kingdom, PersonView king)
    {
        if (kingdom == null || kingdom.isRekt() || !king.Exists) return;
        Empire empire = kingdom.GetEmpire();
        if (!IsActive(empire)) return;
        List<Kingdom> otherRealms = World.world.kingdoms.Where(other =>
                other != null && other != kingdom && !other.isRekt() && KingdomRulers.IsRulerOf(king, other) &&
                other.GetEmpire() == empire && other != empire.CoreKingdom)
            .ToList();
        foreach (Kingdom other in otherRealms)
        {
            Actor successor = FindClanSuccessor(empire, king);
            if (successor != null)
            {
                Crown(other, successor);
                Record(empire, other, "grace_edict_double_rule_history", king.Name, kingdom.GetKingdomName(),
                    other.GetKingdomName(), successor.getName());
            }
            else
            {
                string otherName = other.GetKingdomName();
                Reclaim(empire, other, king.Name, announce: false);
                Record(empire, null, "grace_edict_double_rule_reclaim_history", king.Name,
                    kingdom.GetKingdomName(), otherName);
            }
        }
    }

    private static Actor FindClanSuccessor(Empire empire, PersonView king)
    {
        PersonalClanIdentity identity = king.Identity;
        SpecificClan house = EmpireCraft.Scripts.Regimes.FactionPeople.ClanOf(king);
        bool IsAvailable(Actor actor) => actor != null && actor != king.Body && !actor.isRekt() && actor.isAlive() &&
                                         actor.isAdult() && !actor.IsRulerPerson() && actor.kingdom?.GetEmpire() == empire &&
                                         (identity == null || actor.GetPersonalIdentity() != identity);
        Actor Relative(IEnumerable<(ClanRelation, PersonalClanIdentity)> list) => VirtualGenealogySystem.RealizeFirst(
            list.Select(item => item.Item2).Where(person => person != null && person.CanHeir() && !RealisticAgeSystem.Overdue(person))
                .OrderBy(person => person.rank), IsAvailable);
        if (identity != null)
        {
            Actor child = Relative(SpecificClanManager.getChildren(identity));
            if (child != null) return child;
            Actor sibling = Relative(SpecificClanManager.GetSiblingsWithRelation(identity));
            if (sibling != null) return sibling;
        }
        // 同族远支：地图上没有就从族谱里落成一位(纯净地图下多是虚拟族人，以前找不到就把封国收归郡县)
        return house?.AllAliveMembers?.Where(IsAvailable)
                   .OrderByDescending(actor => actor.getAge()).FirstOrDefault() ??
               KinRoster.RealizeAdultKin(house, realm => realm?.GetEmpire() == empire, IsAvailable);
    }

    private static void Record(Empire empire, Kingdom kingdom, string key, params object[] args)
    {
        string content = string.Format(LM.Get(key), args);
        empire.RecordHistory(directContent: content, kingdomId: kingdom?.id ?? empire.CoreKingdom?.id ?? -1L);
        EmpireCraft.Scripts.HelperFunc.TranslateHelper.LogEventMessage(content, kingdom ?? empire.CoreKingdom);
    }

    // 把这些城收归核心王国，再合起来设为行政区
    private static Kingdom Annex(Empire empire, List<City> cities, KingdomTitle title)
    {
        cities.RemoveAll(city => city == null || city.isRekt());
        foreach (City city in cities) city.joinAnotherKingdom(empire.CoreKingdom);
        List<City> reclaimed = cities.Where(city => city.kingdom == empire.CoreKingdom).ToList();
        return reclaimed.Count > 0 ? empire.SettleAdministration(reclaimed, title) : null;
    }

    // 绝嗣：城市收归核心王国，再一并设为行政区；有法理的由行政区接管原法理
    private static Kingdom Reclaim(Empire empire, Kingdom fief, string lastKingName, bool announce = true)
    {
        KingdomTitle title = fief.GetMainTitle();
        string fiefName = fief.GetKingdomName();
        Kingdom division = Annex(empire, (fief.cities ?? new List<City>()).ToList(), title);
        if (!announce) return division;

        string content = string.Format(LM.Get("grace_edict_reclaim_history"), lastKingName, fiefName);
        empire.RecordHistory(directContent: content, kingdomId: empire.CoreKingdom.id);
        EmpireCraft.Scripts.HelperFunc.TranslateHelper.LogEventMessage(content, empire.CoreKingdom);
        return division;
    }
}
