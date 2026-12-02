using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;

namespace EmpireCraft.Scripts.GeneralSystems;

// 推恩令(华夏制度树「推恩令」节点)。本文化施行后，帝国内实行世袭的封国国王去世时：
//   · 有多个儿子、封国不止一城：嫡长子承袭封国(都城与原法理头衔不变)，其余城市按重要程度
//     逐一分给诸子，各自立为只用城市名、没有法理头衔的小封国；城多于子时多出的城归嫡长子；
//   · 绝嗣(没有可以继承的儿子)：封国全部城市收归帝国，设为行政区(郡县)，原法理由行政区接管；
//   · 其余情况(只有一个儿子、只有一座城)照常继承，不在这里处理。
// 法理的归属逻辑没有变：原法理头衔仍在嫡长子一支手里，分出去的只是城市。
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
            empire.CoreKingdom == null || empire.CoreKingdom == fief || ZhouEraSystem.RoyalReclaimBlocked(empire))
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
        // 诸子按族谱判、不落成(2026-12-01 第 5 期)：地图上的照实体判，虚拟族人看族谱(在世、可承嗣、所在的城属本帝国)；
        // 真要承袭、分城时才按长幼落成复核，不合格的当场并回人口。以前一上来全部落成，不拆分、子多城少时用不上的都留在地图上
        bool Fit(Actor actor) => !actor.isRekt() && actor.isAlive() && !actor.IsRulerPerson() && actor.kingdom?.GetEmpire() == empire;
        // 族谱那半同口径排除已是君主的(纯数据君主并回后也是族谱人，IsRulerPerson 对他不起作用)，免得分到一城成了兼领
        bool FitPerson(PersonalClanIdentity person) =>
            KinRoster.KingdomOf(person)?.GetEmpire() == empire && !KingdomRulers.IsRuler(PersonView.Of(person));
        List<PersonalClanIdentity> sons = SpecificClanManager.getChildren(lastKing)
            .Select(item => item.Item2)
            .Where(identity => identity != null && identity.CanHeir() && KinRoster.Counts(identity, FitPerson, Fit))
            .Distinct().OrderBy(identity => identity.rank).ToList();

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
        // 只有郡国并行、没有推恩令时，有子嗣就照常继承，不拆分(不落成，即位时再落成)
        if (!graceEdict && !partible) return false;

        List<City> otherCities = (fief.cities ?? new List<City>())
            .Where(city => city != null && !city.isRekt() && city != fief.capital)
            .OrderByDescending(city => city.GetCityStrategicValue().Total).ThenBy(city => city.id)
            .ToList();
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

        string content = string.Format(LM.Get(partible ? "hre_partible_history" : "grace_edict_partition_history"), lastKing.name, eldest.getName(),
            fief.GetKingdomName(), string.Join("、", granted));
        empire.RecordHistory(directContent: content, actorId: eldest.id, kingdomId: fief.id);
        EmpireCraft.Scripts.HelperFunc.TranslateHelper.LogEventMessage(content, fief);
        return true;
    }

    // 次子们各得一城：立为只用城市名的小封国，不带法理头衔，同样世袭、归属帝国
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
            list.Select(item => item.Item2).Where(person => person != null && person.CanHeir())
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

    // 绝嗣：城市收归核心王国，再一并设为行政区；有法理的由行政区接管原法理
    private static Kingdom Reclaim(Empire empire, Kingdom fief, string lastKingName, bool announce = true)
    {
        KingdomTitle title = fief.GetMainTitle();
        string fiefName = fief.GetKingdomName();
        List<City> cities = (fief.cities ?? new List<City>()).Where(city => city != null && !city.isRekt()).ToList();
        foreach (City city in cities) city.joinAnotherKingdom(empire.CoreKingdom);
        List<City> reclaimed = cities.Where(city => city.kingdom == empire.CoreKingdom).ToList();
        Kingdom division = reclaimed.Count > 0 ? empire.EstablishAdministrativeDivision(reclaimed, title) : null;
        if (!announce) return division;

        string content = string.Format(LM.Get("grace_edict_reclaim_history"), lastKingName, fiefName);
        empire.RecordHistory(directContent: content, kingdomId: empire.CoreKingdom.id);
        EmpireCraft.Scripts.HelperFunc.TranslateHelper.LogEventMessage(content, empire.CoreKingdom);
        return division;
    }
}
