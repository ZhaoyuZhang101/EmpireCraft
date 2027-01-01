using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 西方古典共和(城邦)阶段：一城一国(名下多出来的城每月分出一座，见 EnforceOneCity)。
//   · 城邦不占第二座城：攻下的城由本地贵族立为新城邦、加入攻城方的同盟；对方只剩这一座城时整国入盟；
//   · 城邦的国民新建城市即独立为殖民城邦，与母邦结盟；
//   · 联盟只用于没有称帝的城邦：攻城方/母邦已属于帝国时，新城邦或被征服的城邦直接并入该帝国
//     (本模组里帝国和原版联盟是互不兼容的两套东西)；
//   · 城邦国名默认用城市名，不能建立法理；
//   · 称帝后是古典共和帝国：成员完全自治；首领在施行「元老院」之前由最强者担任，之后由元老院推举；
//   · 施行「元首制」后：元首在家族里相传；核心与它的行省不再一城一国——核心打下的城归核心，再设行省派总督
//     (见 Empire.IsPrincipate)，原有的自治城邦照旧。
public static class CityStateService
{
    public static bool IsCityState(Kingdom kingdom) =>
        kingdom != null && !kingdom.isRekt() && kingdom.GetRegime()?.type == RegimeType.ClassicalRepublic;

    // 元首制的核心与行省(没有外交权的成员)：不再一城一国
    public static bool IsPrincipateRealm(Kingdom kingdom)
    {
        Empire empire = kingdom?.GetEmpire();
        if (empire == null || !IsCityState(kingdom) || !empire.IsPrincipate()) return false;
        return kingdom == empire.CoreKingdom || kingdom.GetRegime()?.IsAllowDiplomacy() == false;
    }

    // 元老院推举由制度特性 senate_election 提供
    public static bool HasSenate(Empire empire) =>
        empire != null && InstitutionSystem.HasFeature(empire, InstitutionFeatures.SenateElection);

    public static void ApplyCityName(Kingdom kingdom)
    {
        if (!IsCityState(kingdom) || kingdom.capital == null || kingdom.capital.isRekt()) return;
        string name = kingdom.capital.GetCityName();
        if (string.IsNullOrWhiteSpace(name)) return;
        kingdom.data.name = name;
        kingdom.RememberInitialRandomKingdomName(name, overwrite: true);
        kingdom.SetKingdomCoreName(name, name);
    }

    // 城邦加入古典共和帝国(诸侯加入封建制帝国)后完全自治：保留外交权和军队，不向中央输兵。
    // "不交税"是不向中央上缴(古典共和的自治城邦不交，封建诸侯照封建成员的分成交，见 TreasurySystem.TaxShares)，
    // 不是本国不收税：以前把税级设成"无"，成员一分税收不上；现在税级为"无"的改回"低"，原有的税级不动。
    // 帝国自由城市、主教领(见 HolyRomanSystem.Members)本就没有外交开战权，不给
    public static void GrantAutonomy(Kingdom kingdom)
    {
        Regime regime = kingdom?.GetRegime();
        if (regime == null) return;
        if (HolyRomanSystem.Estate(kingdom) == HolyRomanSystem.EstateNone)
        {
            regime.SetAllowDiplomacy(true);
            regime.SetAllowArmy(true);
            regime.SetAllowSupportCenterArmy(false);
        }
        TreasurySystem.EnsureCollectsTax(regime);
    }

    // 旧档修补(每年随帝国年度结算，见 ConstitutionalEconomySystem)：帝国自由城市、主教领入帝国时被 GrantAutonomy
    // 误给了外交开战权，收回；诸侯订立和约、各家取得完全主权之后不收
    public static void RepairEstateAutonomy(Empire empire)
    {
        if (empire?.data == null || empire.kingdoms_list == null || empire.data.holy_roman?.sovereign_princes == true) return;
        foreach (Kingdom member in empire.kingdoms_list)
        {
            if (member?.data == null || member.isRekt() || member == empire.CoreKingdom ||
                HolyRomanSystem.Estate(member) == HolyRomanSystem.EstateNone) continue;
            Regime regime = member.GetRegime();
            if (regime == null || !regime.IsAllowDiplomacy()) continue;
            regime.SetAllowDiplomacy(false);
            regime.SetAllowSupportCenterArmy(false);
        }
    }

    // CityManager.buildNewCity 之后调用：开国的第一座城用来定国名，之后新建的城独立为殖民城邦
    public static void OnCityBuilt(City city, Actor founder)
    {
        Kingdom mother = city?.kingdom;
        if (!IsCityState(mother)) return;
        if (mother.cities.Count <= 1 || city == mother.capital)
        {
            ApplyCityName(mother);
            return;
        }
        if (IsPrincipateRealm(mother)) return;
        // 建城人不在、城里也没有合适实体的(纯净地图)：新城的城主出面(多是纯数据人，见 CityLeaders，按人立国不落成)
        PersonView leader = founder != null && !founder.isRekt() && founder.isAlive() && !founder.IsRulerPerson() &&
                            founder.city == city
            ? PersonView.Of(founder)
            : Local(FindLocalLeader(city, null), city, null);
        if (!leader.Exists) return;
        Kingdom colony = SpinOff(city, leader, mother);
        if (colony == null) return;
        PolisSystem.Bear(mother, colony);
        bool inEmpire = Attach(mother, colony);
        Record(mother, inEmpire ? "city_state_colony_empire_history" : "city_state_colony_history",
            mother.GetKingdomName(), colony.GetKingdomName());
    }

    // 一城一国：城邦名下多出来的城(建城时还没施行城邦共和、后来才改制；和约割让、归附等别的来路)每月分出一座，
    // 由本城的主事者立为殖民城邦，与母邦结盟、共用一位君主(母邦在帝国里的并入帝国)。RoyalHouseSystem 每月调用
    public static void EnforceOneCity()
    {
        if (World.world?.kingdoms == null) return;
        foreach (Kingdom mother in World.world.kingdoms.list.ToList())
        {
            if (!IsCityState(mother) || mother.capital == null || mother.cities == null || mother.cities.Count <= 1 ||
                EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(mother) ||
                IsPrincipateRealm(mother)) continue;
            City city = mother.cities.Where(candidate => candidate?.data != null && !candidate.isRekt() &&
                                                         candidate != mother.capital && !candidate.GetOrCreate().placed_by_hand)
                .OrderBy(candidate => candidate.id).FirstOrDefault();
            if (city == null) continue;
            // 城主按人认(纯净地图下多是纯数据人，见 CityLeaders)：没有先补；按人分出城邦，不落成
            if (!city.HasLeaderPerson()) CityPopulationSystem.EnsureLeader(city);
            PersonView leader = Local(null, city, null);
            if (!leader.Exists)
            {
                Actor local = FindLocalLeader(city, mother.RulerBody());
                if (local != null) leader = PersonView.Of(local);
            }
            if (!leader.Exists) continue;
            Kingdom colony = null;
            try
            {
                colony = SpinOff(city, leader, mother);
                if (colony == null) continue;
                PolisSystem.Bear(mother, colony);
                bool inEmpire = Attach(mother, colony);
                Record(mother, inEmpire ? "city_state_colony_empire_history" : "city_state_colony_history",
                    mother.GetKingdomName(), colony.GetKingdomName());
            }
            catch (global::System.Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][城邦] {mother.GetKingdomName()} 分出殖民城邦失败: {exception.Message}");
            }
        }
    }

    // CityPatch.FinishedCapture 调用。返回 true 表示已按城邦规则处理，城市不归攻城方。
    public static bool TryResolveCapture(City city, Kingdom captor, Kingdom defender)
    {
        if (city == null || !IsCityState(captor) || defender == null || defender == captor || defender.isRekt() ||
            IsPrincipateRealm(captor))
            return false;
        string captorName = captor.GetKingdomName();

        // 对方只剩这一座城：整国加入攻城方的同盟
        if (defender.cities.Count <= 1 && !defender.IsEmpire())
        {
            EndWarsBetween(captor, defender);
            bool joinedEmpire = Attach(captor, defender);
            Record(captor, joinedEmpire ? "city_state_submit_empire_history" : "city_state_submit_alliance_history",
                captorName, defender.GetKingdomName());
            return true;
        }

        // 否则由本地贵族把这座城立为新城邦，加入攻城方的同盟；找不到人就守不住，城仍归原主。
        // 城里没有合适实体的(纯净地图)由本城城主出面(多是纯数据人，见 CityLeaders，按人立国不落成)
        Actor defenderLord = defender.RulerBody();
        PersonView leader = Local(FindLocalLeader(city, defenderLord), city, defenderLord);
        if (!leader.Exists) return true;
        // 君主在这城里：有实体的照原版出奔；纯数据君主(见 KingdomRulers)改记到都城，免得跟着这城归了别国
        if (defender.king?.city == city) defender.kingFledCity();
        else if (KingdomRulers.DataMode(defender))
        {
            PersonView lord = defender.RulerPerson();
            if (lord.Virtual && lord.City == city && defender.capital != null && defender.capital != city) lord.MoveTo(defender.capital);
        }
        Kingdom newState = SpinOff(city, leader, captor);
        if (newState == null) return true;
        bool spunIntoEmpire = Attach(captor, newState);
        Record(captor, spunIntoEmpire ? "city_state_capture_spin_empire_history" : "city_state_capture_spin_history",
            captorName, newState.GetKingdomName(), leader.Name);
        return true;
    }

    // 本地领袖这个人：城里现成的实体(local)优先，其次本城城主(纯数据的不落成，见 KingdomFounding.Leader)
    private static PersonView Local(Actor local, City city, Actor exclude)
    {
        if (local != null) return PersonView.Of(local);
        PersonView leader = KingdomFounding.Leader(city);
        return leader.Exists && (leader.Body == null || LocalFit(exclude)(leader.Body)) ? leader : default;
    }

    // leader 已由调用方挑过(实体照 LocalFit 判过)
    private static Kingdom SpinOff(City city, PersonView leader, Kingdom parent)
    {
        // 攻下的城立为城邦(战果)：不许自立的闸放行(见 SecessionGate)；城主按人立国不落成(见 KingdomFounding.Found)
        Kingdom state = SecessionGate.Sanctioned(() => KingdomFounding.Found(city, leader));


        if (state == null) return null;
        // 同文化的殖民城邦先继承母邦现行制度，之后再由各国逐步完成封建化。
        if (parent != null && IsCityState(parent) &&
            CultureService.GetRealmCulture(state) == CultureService.GetRealmCulture(parent) &&
            state.GetRegime()?.type != RegimeType.ClassicalRepublic)
        {
            state.SetRegimeType(RegimeType.ClassicalRepublic);
            state.LoadRegime();
            state.SystemChange();
        }
        if (state.HasMainTitle()) state.RemoveMainTitle();
        ApplyCityName(state);
        return state;
    }

    // 本地领袖：优先贵族阶层，其次城中其他成年人，按威望取最高者(只看城里的实体；城主按人认另见 CityLeaderSummon)
    internal static Actor FindLocalLeader(City city, Actor exclude)
    {
        List<Actor> locals = (city.units ?? new List<Actor>()).ToList().Where(LocalFit(exclude)).ToList();
        return locals.Where(actor => actor.GetOrCreate().socialClass == SocialClass.Noble)
                   .OrderByDescending(actor => actor.data?.renown ?? 0).FirstOrDefault()
               ?? locals.OrderByDescending(actor => actor.data?.renown ?? 0).FirstOrDefault();
    }

    // 能当本地领袖：在世、成年、不是君主、能执政
    private static global::System.Func<Actor, bool> LocalFit(Actor exclude) => actor =>
        actor != null && actor != exclude && !actor.isRekt() && actor.isAlive() && actor.isAdult() && !actor.IsRulerPerson() &&
        actor.isUnitFitToRule();

    // 都城城主立为本国之君：纯净地图下城主多是纯数据人(见 CityLeaders)，即位那一刻才落成，没立成并回人口
    public static bool TryCrownLocalRuler(Kingdom realm)
    {
        City city = realm?.capital;
        if (city == null || city.isRekt()) return false;
        Actor leader = CityLeaderSummon.Take(city, actor => actor.isAdult() && !actor.IsRulerPerson(), out bool fresh) ??
                       FindLocalLeader(city, realm.RulerBody());
        if (leader == null) return false;
        GraceEdictService.Crown(realm, leader);
        if (KingdomRulers.IsRulerOf(PersonView.Of(leader), realm)) return true;
        CityLeaderSummon.Release(leader, fresh);
        return false;
    }

    private static void EndWarsBetween(Kingdom victor, Kingdom loser)
    {
        foreach (War war in loser.getWars().ToList())
        {
            bool opposing = (war._list_attackers.Contains(victor) && war._list_defenders.Contains(loser)) ||
                            (war._list_defenders.Contains(victor) && war._list_attackers.Contains(loser));
            if (opposing && war.isAlive() && !war.hasEnded()) war.lostWar(loser);
        }
    }

    // 攻城方/母邦在帝国里：并入该帝国(先退出原版联盟，两者不兼容)，返回 true；否则入盟，返回 false
    private static bool Attach(Kingdom leader, Kingdom member)
    {
        Empire empire = leader?.GetEmpire();
        if (empire != null && !empire.isRekt() && !empire.IsArchived())
        {
            if (member.hasAlliance()) member.getAlliance().leave(member);
            empire.join(member, pForce: true);
            return true;
        }
        // 别的帝国的成员被城邦打下、入城邦同盟：先退出原帝国(帝国与同盟互不兼容)。以前留在帝国里，帝国的仗又把它拉回去，
        // 对面的城邦一打再打，同一座城一会儿入这家同盟、一会儿入那家，日志里成串地刷"即将被…捕获"
        Empire former = member.GetEmpire();
        if (former != null && !former.isRekt() && !former.IsArchived() && former.CoreKingdom != member) former.leave(member);
        PersonalUnionService.JoinAlliance(leader, member);
        ShareSovereign(leader, member);
        return false;
    }

    // 入盟的城邦同步盟主(战胜国/母邦)的颜色，并与盟主共用同一位君主；联盟以盟主城邦的名字命名。
    // 这里直接 setKing 而不走官职任命：任命会把君主迁到对方都城，他就离开了自己的城邦。
    private static void ShareSovereign(Kingdom leader, Kingdom member)
    {
        if (leader == null || member == null || member.isRekt()) return;
        member.updateColor(leader.getColor());
        // 盟主之君本人兼领(纯数据君主这时落成，挂上名并回，见 KingdomRulerSummon)
        Actor sovereign = KingdomRulerSummon.Take(leader, null, out bool fresh);
        if (sovereign == null || sovereign.isRekt() || !sovereign.isAlive()) return;
        PersonalUnionService.CrownInUnion(member, sovereign);
        PersonalUnionService.NameAllianceAfterLeader(leader);
        KingdomRulerSummon.Release(sovereign, fresh);
    }

    private static void Record(Kingdom kingdom, string key, params object[] args)
    {
        string content = string.Format(LM.Get(key), args);
        LogService.LogInfo(content);
        Empire empire = kingdom?.GetEmpire();
        if (empire != null && !empire.isRekt()) empire.RecordHistory(directContent: content, kingdomId: kingdom.id);
    }
}
