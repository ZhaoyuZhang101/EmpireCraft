using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;
using Random = UnityEngine.Random;

namespace EmpireCraft.Scripts.GeneralSystems;

// 分封制(周制)的宗法继承(用户 2026-12-12 "尽量还原历史，包括春秋时的诸侯国和中央的国君继承关系")：
//   · 大宗小宗各传各的：天子之位只在王室里传，诸侯之位只在本国公室里传。已在别国为君的人一概不入继——
//     天子不下来承袭封国，诸侯不入继大统，诸侯之间也不因血缘兼领(见 EmpireCraftKingdomBehCheckHeir.ForeignRealm)；
//   · 先君的子孙以外，旁支得是住在本国的宗亲(公子、公孙、公族)：王畿里的王子不去承袭封国，
//     别国的公族也不来；本国一个可立的都没有，照旧从本国远支宗亲里入谱一位(见 EnsureKinsman)；
//   · 天子驳回嗣君另立，只在这一国先君的诸子里挑，不派自己的兄弟、皇子去(见 VassalInvestitureService.ReplacementCandidates)。
// 另有三出继承戏(每年结算，见 Yearly)：
//   · 公子争立与出奔：诸侯换君时，先君另有成年之子的可能起而争立——胜则逐新君自立、新君出奔，败则自己出奔别国；
//   · 大国送公子归国：出奔之人寄居的大国(霸主在先)可能以师送他归国即位，国力压得过才成，原来的国君出奔；
//   · 王位之争：春秋以后天子换代时王子可能争立、天子出居；次年诸侯(霸主在先)勤王定位，王子出奔，
//     没有霸主时勤王之国因此称霸；无人来救则王子逐王自立。
//   · 国人暴动、诸侯摄政：西周、春秋时天子昏暴(或天命低落)，国人可能起而逐之——天子出奔别国，诸侯推一国之君摄行天子事；
//     摄政期间王室管不了诸侯立嗣；天子死在外头、嗣君即位时摄政之君归政(至多 RegencyMaxYears 年)。
// 出奔在外的人不在本国，按宗法不入寻常的继承之列，只能由大国送回。
public static class ZhouSuccession
{
    // 这一国按宗法传位：自己行分封制，或在分封制帝国里
    public static bool Applies(Kingdom kingdom)
    {
        if (kingdom?.data == null || kingdom.isRekt()) return false;
        if (kingdom.GetRegime()?.type == RegimeType.ZhouFeudalism) return true;
        Empire empire = kingdom.GetEmpire();
        return empire != null && !empire.isRekt() && empire.CoreKingdom?.GetRegime()?.type == RegimeType.ZhouFeudalism;
    }

    // 这人不在本国公室之内：出奔在外，或不是先君的子孙、又不住在本国
    public static bool OutsideHouse(Kingdom kingdom, PersonalClanIdentity person, PersonalClanIdentity late)
    {
        if (person == null || !Applies(kingdom)) return false;
        if (IsExile(kingdom, person)) return true;
        if (DescendsFrom(person, late)) return false;
        Kingdom home = KinRoster.KingdomOf(person);
        return home != null && home != kingdom;
    }

    // 先君的子、孙、曾孙
    private static bool DescendsFrom(PersonalClanIdentity person, PersonalClanIdentity late)
    {
        if (late == null) return false;
        PersonalClanIdentity current = person;
        for (int step = 0; step < 3 && current != null; step++)
        {
            if (current.father == late.id || current.mother == late.id) return true;
            current = SpecificClanManager.getPerson(current.father) ?? SpecificClanManager.getPerson(current.mother);
        }
        return false;
    }

    #region 争立、出奔、归国、勤王

    // 争立：诸侯换君时起事的概率(新君年幼加倍)、争立者得胜的概率(新君年幼的另算)
    public const float ContestChance = 0.2f, ContestWin = 0.35f, ContestWinOverMinor = 0.6f;
    // 送归：寄居之国每年起意的概率、国力要压过本国的倍数；出奔满多少年不再记
    public const float RestoreChance = 0.08f, RestorePower = 1.5f;
    public const int ExileYears = 40, RestoreAfterYears = 3;
    // 王位之争：天子换代时王子争立的概率、有诸侯可救时勤王成事的概率
    public const float RoyalContestChance = 0.25f, RoyalRescueChance = 0.85f;
    private const int MinorAge = 16;

    private static bool Alive(Kingdom kingdom) => kingdom?.data != null && !kingdom.isRekt();

    private static long RulerKey(Kingdom kingdom)
    {
        PersonView ruler = kingdom.RulerPerson();
        return ruler.Alive && ruler.Identity != null ? ruler.Identity.id : -1L;
    }

    // 一个王室底下的诸侯(战国时各自为政的也算)
    private static List<Kingdom> Lords(Empire empire) =>
        ZhouEraSystem.Vassals(empire).Concat(ZhouEraSystem.DetachedVassals(empire)).Where(Alive).Distinct().ToList();

    public static bool IsExile(Kingdom kingdom, PersonalClanIdentity person)
    {
        Empire empire = ZhouEraSystem.SphereOf(kingdom) ?? kingdom?.GetEmpire();
        if (empire == null || person == null || !ZhouEraSystem.Applies(empire)) return false;
        List<ZhouExile> exiles = ZhouEraSystem.State(empire)?.exiles;
        if (exiles == null) return false;
        foreach (ZhouExile exile in exiles) if (exile.person == person.id) return true;
        return false;
    }

    // 由 ZhouEraSystem.Yearly 每年调
    public static void Yearly(Empire empire, ZhouEraState state)
    {
        try
        {
            state.exiles ??= new List<ZhouExile>();
            Prune(state);
            ResolveRoyalContest(empire, state);
            Kingdom core = empire.CoreKingdom;
            PersonalClanIdentity lateKing = null;
            bool newKing = Alive(core) && Changed(core, out lateKing);
            // 摄政之时(连同归政的那一年)不起王位之争：嗣君是摄政之君扶上去的
            if (Regency(empire, state, core)) { }
            else if (newKing && state.era >= ZhouEraSystem.Spring) StartRoyalContest(empire, state, core, lateKing);
            foreach (Kingdom lord in Lords(empire))
                if (lord != core && Changed(lord, out PersonalClanIdentity late)) Contest(empire, state, lord, late);
            Restore(empire, state);
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][宗法] {empire.GetEmpireName()} 继承结算失败: {exception.Message}");
        }
    }

    // 这一国换了君、先君已故：返回先君
    private static bool Changed(Kingdom kingdom, out PersonalClanIdentity late)
    {
        late = null;
        long key = RulerKey(kingdom);
        if (key < 0) return false;
        var data = kingdom.GetOrCreate();
        long before = data.zhou_ruler_key;
        if (before == key) return false;
        data.zhou_ruler_key = key;
        if (before <= 0) return false;
        late = SpecificClanManager.getPerson(before);
        return late != null && !late.is_alive;
    }

    // 先君另一位成年、住在本国、可以承袭的儿子(年长的在前)
    private static PersonalClanIdentity Rival(Kingdom kingdom, PersonalClanIdentity late, long rulerKey) =>
        SpecificClanManager.getChildren(late).Select(item => item.Item2)
            .Where(son => son != null && son.id != rulerKey && son.is_alive && son.age >= MinorAge && son.CanHeir() &&
                          !son.disinherited && !KingdomRulers.IsRuler(PersonView.Of(son)) && KinRoster.KingdomOf(son) == kingdom &&
                          !IsExile(kingdom, son) &&
                          !(EmpireCraft.Scripts.AI.KingdomAI.EmpireCraftKingdomBehCheckHeir.MaleOnlyThrone(kingdom) && son.sex != ActorSex.Male))
            .Distinct().OrderBy(son => son.rank).FirstOrDefault();

    // 出奔去的国：霸主在先，其次同一王室底下最强的别国；交着战的不去
    private static Kingdom Refuge(Empire empire, ZhouEraState state, Kingdom home, Kingdom except = null)
    {
        Kingdom hegemon = World.world.kingdoms.get(state.hegemon_id);
        return Lords(empire).Where(lord => lord != home && lord != except && !lord.isInWarWith(home))
            .OrderByDescending(lord => lord == hegemon).ThenByDescending(ZhouEraSystem.Power).FirstOrDefault();
    }

    private static void Flee(ZhouEraState state, PersonalClanIdentity person, Kingdom home, Kingdom host)
    {
        state.exiles.RemoveAll(exile => exile.person == person.id);
        state.exiles.Add(new ZhouExile { person = person.id, home = home.id, host = host.id, since = World.world.getCurWorldTime() });
    }

    // 立为君：按人设(纯数据的国不落成)，不成再取实体设；坐上了没有
    private static bool Enthrone(Kingdom kingdom, PersonalClanIdentity person)
    {
        PersonView view = PersonView.Of(person);
        if (KingdomRulers.Appoint(kingdom, view) && KingdomRulers.IsRulerOf(PersonView.Of(person), kingdom)) return true;
        Actor body = PersonRef.Take(person, null, out bool fresh);
        if (body == null) return false;
        if (KingdomRulers.Appoint(kingdom, body) && KingdomRulers.IsRulerOf(PersonView.Of(body), kingdom)) return true;
        PersonRef.Release(body, fresh);
        return false;
    }

    // 公子争立：胜则逐新君自立，败则出奔
    private static void Contest(Empire empire, ZhouEraState state, Kingdom lord, PersonalClanIdentity late)
    {
        if (SecessionGate.Forbids()) return;
        PersonView ruler = lord.RulerPerson();
        PersonalClanIdentity seated = ruler.Identity;
        if (seated == null) return;
        bool minor = ruler.Age < MinorAge;
        if (Random.value > ContestChance * (minor ? 2f : 1f)) return;
        PersonalClanIdentity rival = Rival(lord, late, seated.id);
        Kingdom host = rival == null ? null : Refuge(empire, state, lord);
        if (rival == null || host == null) return;
        string name = lord.GetKingdomName();
        if (Random.value < (minor ? ContestWinOverMinor : ContestWin) && Enthrone(lord, rival))
        {
            lord.GetOrCreate().zhou_ruler_key = rival.id;
            Flee(state, seated, lord, host);
            ZhouEraSystem.Announce(empire, string.Format(LM.Get("zhou_log_contest_win"), name, rival.name, seated.name, host.GetKingdomName()),
                lord, history: true);
            LogService.LogInfo($"[EmpireCraft][宗法] {name} 公子 {rival.name} 争立得胜，{seated.name} 出奔 {host.GetKingdomName()}");
            return;
        }
        Flee(state, rival, lord, host);
        ZhouEraSystem.Announce(empire, string.Format(LM.Get("zhou_log_contest_fail"), name, rival.name, host.GetKingdomName()), lord);
        LogService.LogInfo($"[EmpireCraft][宗法] {name} 公子 {rival.name} 争立不克，出奔 {host.GetKingdomName()}");
    }

    // 人没了、国没了、已在别处为君、出奔太久的划掉；寄居之国没了的另投一国
    private static void Prune(ZhouEraState state)
    {
        state.exiles.RemoveAll(exile =>
        {
            PersonalClanIdentity person = SpecificClanManager.getPerson(exile.person);
            return person == null || !person.is_alive || !Alive(World.world.kingdoms.get(exile.home)) ||
                   KingdomRulers.IsRuler(PersonView.Of(person)) || Date.getYearsSince(exile.since) >= ExileYears;
        });
    }

    // 大国以师送出奔之人归国即位：一年至多一起
    private static void Restore(Empire empire, ZhouEraState state)
    {
        foreach (ZhouExile exile in state.exiles.ToList())
        {
            Kingdom home = World.world.kingdoms.get(exile.home), host = World.world.kingdoms.get(exile.host);
            PersonalClanIdentity person = SpecificClanManager.getPerson(exile.person);
            if (person == null || !Alive(home)) continue;
            if (!Alive(host) || host == home)
            {
                host = Refuge(empire, state, home);
                if (host == null) continue;
                exile.host = host.id;
            }
            // 争立的王子出奔在外不送归(王位由诸侯勤王而定)
            // 出奔未满 RestoreAfterYears 年的不送(免得刚被逐的旧君转年就被送回，两人来回换)
            if (home == empire.CoreKingdom || Date.getYearsSince(exile.since) < RestoreAfterYears || Random.value > RestoreChance ||
                host.isInWarWith(home)) continue;
            PersonView ruler = home.RulerPerson();
            PersonalClanIdentity seated = ruler.Identity;
            if (seated == null || seated.id == person.id) continue;
            string hostName = host.GetKingdomName(), homeName = home.GetKingdomName();
            if (ZhouEraSystem.Power(host) < ZhouEraSystem.Power(home) * RestorePower || !Enthrone(home, person))
            {
                ZhouEraSystem.Announce(empire, string.Format(LM.Get("zhou_log_restore_fail"), hostName, person.name, homeName), home);
                LogService.LogInfo($"[EmpireCraft][宗法] {hostName} 送 {person.name} 归 {homeName} 不成");
                return;
            }
            home.GetOrCreate().zhou_ruler_key = person.id;
            state.exiles.Remove(exile);
            Kingdom refuge = Refuge(empire, state, home, host) ?? host;
            Flee(state, seated, home, refuge);
            ZhouEraSystem.Announce(empire, string.Format(LM.Get("zhou_log_restore"), hostName, person.name, homeName, seated.name,
                refuge.GetKingdomName()), home, history: true);
            LogService.LogInfo($"[EmpireCraft][宗法] {hostName} 送 {person.name} 归 {homeName} 即位，{seated.name} 出奔 {refuge.GetKingdomName()}");
            return;
        }
    }

    // 失都之后的王位(见 ZhouAllegiance)：王位空缺、在位的是昏暴之君，或诸侯另有主张，从王室族人里推一位即位；
    // 不然旧王随朝廷迁到新都。储君、先王之子在先，其次兄弟，再其次王室族人里年长的；已在别国为君的不推
    internal static void SettleKing(Empire empire, ZhouEraState state, Kingdom core, Kingdom usurper, City seat)
    {
        PersonView king = core.RulerPerson();
        PersonalClanIdentity old = king.Alive ? king.Identity : null;
        bool bad = old != null && RulerQualitySystem.Of(king) is RulerQualitySystem.Grade.Tyrant or RulerQualitySystem.Grade.Fatuous
            or RulerQualitySystem.Grade.Dissolute;
        if (old == null || bad || Random.value < ZhouRules.Config.elect_chance)
        {
            PersonalClanIdentity heir = core.GetHeirPerson().Identity, late = old ?? heir;
            bool maleOnly = EmpireCraft.Scripts.AI.KingdomAI.EmpireCraftKingdomBehCheckHeir.MaleOnlyThrone(core);
            var kin = new List<PersonalClanIdentity> { heir };
            if (late != null)
            {
                kin.AddRange(KinRoster.Children(late).OrderBy(son => son?.rank ?? 99));
                kin.AddRange(KinRoster.Siblings(late));
            }
            if (empire.EmpireSpecificClan != null)
                kin.AddRange(KinRoster.Lineage(empire.EmpireSpecificClan).Where(person => person != null && person.is_alive)
                    .OrderByDescending(person => person.age));
            foreach (PersonalClanIdentity person in kin.Where(person => person != null && person != old && person.is_alive &&
                         !RealisticAgeSystem.Overdue(person) && KinRoster.Adult(person) && person.CanHeir() && !person.disinherited && !KingdomRulers.IsRuler(PersonView.Of(person)) &&
                         !IsExile(core, person) && (!maleOnly || KinRoster.Male(person))).Distinct().Take(3).ToList())
            {
                PersonView.Of(person).MoveTo(seat);
                if (!Enthrone(core, person)) continue;
                core.GetOrCreate().zhou_ruler_key = person.id;
                state.royal_rival_id = -1L;
                if (old != null) Flee(state, old, core, usurper);
                ZhouEraSystem.Announce(empire, old != null
                    ? string.Format(LM.Get("zhou_log_elect"), person.name, old.name)
                    : string.Format(LM.Get("zhou_log_elect_vacant"), person.name), core, history: true);
                LogService.LogInfo($"[EmpireCraft][宗法] {empire.GetEmpireName()} 诸侯推举 {person.name} 为王，旧王 {old?.name ?? "无"}");
                return;
            }
        }
        if (old != null) core.RulerPerson().MoveTo(seat);
    }

    // 国人暴动：天子昏暴每年起事的概率、天命低落(不到 RegencyMandate、天子不算明君)时的概率；摄政至多几年
    public const float RegencyChance = 0.05f, RegencyLowMandateChance = 0.02f;
    public const int RegencyMandate = 30, RegencyMaxYears = 20;

    // 摄政之国：霸主在先，其次最强的诸侯；称了王的、正和王室交战的不推
    private static Kingdom Regent(Empire empire, ZhouEraState state, Kingdom core)
    {
        Kingdom hegemon = World.world.kingdoms.get(state.hegemon_id);
        return Lords(empire).Where(lord => lord != core && !lord.isInWarWith(core) && !state.kings.Contains(lord.id) &&
                                           lord.HasRulerPerson())
            .OrderByDescending(lord => lord == hegemon).ThenByDescending(ZhouEraSystem.Power).FirstOrDefault();
    }

    // 国人暴动、诸侯摄政。返回这一年是不是在摄政之中(连同刚归政的那一年)
    private static bool Regency(Empire empire, ZhouEraState state, Kingdom core)
    {
        if (!Alive(core)) return false;
        PersonView king = core.RulerPerson();
        double now = World.world.getCurWorldTime();
        if (state.regent_kingdom >= 0)
        {
            Kingdom regent = World.world.kingdoms.get(state.regent_kingdom);
            bool changed = RulerKey(core) != state.regent_king;
            // 摄政之国没了、离了王室、和王室翻了脸：另推一国
            if (!changed && (!Alive(regent) || ZhouEraSystem.SphereOf(regent) != empire || regent.isInWarWith(core)))
            {
                regent = Regent(empire, state, core);
                if (regent != null) state.regent_kingdom = regent.id;
            }
            if (!changed && regent != null && Date.getYearsSince(state.regent_since) < RegencyMaxYears) return true;
            // 归政：天子死在外头、嗣君即位；或摄政日久，天子还都
            string regentName = Alive(regent) ? regent.GetKingdomName() : "";
            string exiled = SpecificClanManager.getPerson(state.regent_king)?.name ?? "";
            state.regent_kingdom = state.regent_king = -1L;
            state.regent_since = -1d;
            empire.AddMandate(8);
            if (Alive(regent))
            {
                state.zuo[regent.id] = now;
                ZhouEraSystem.Announce(empire, changed
                        ? string.Format(LM.Get("zhou_log_regency_end_heir"), exiled, regentName, king.Name)
                        : string.Format(LM.Get("zhou_log_regency_end"), regentName, king.Name), core, history: true);
                // 归政之功：春秋时没有霸主，摄政之国主盟
                if (state.era == ZhouEraSystem.Spring && !Alive(World.world.kingdoms.get(state.hegemon_id)))
                    ZhouEraSystem.HoldConference(empire, state, regent);
            }
            LogService.LogInfo($"[EmpireCraft][宗法] {empire.GetEmpireName()} {regentName} 归政，天子 {king.Name}");
            return true;
        }
        if (state.era > ZhouEraSystem.Spring || state.royal_rival_id > 0 || king.Identity == null || SecessionGate.Forbids()) return false;
        RulerQualitySystem.Grade grade = RulerQualitySystem.Of(king);
        float chance = grade is RulerQualitySystem.Grade.Tyrant or RulerQualitySystem.Grade.Fatuous or RulerQualitySystem.Grade.Dissolute
            ? RegencyChance
            : empire.Mandate < RegencyMandate && grade != RulerQualitySystem.Grade.Wise ? RegencyLowMandateChance : 0f;
        if (chance <= 0f || Random.value > chance) return false;
        Kingdom chosen = Regent(empire, state, core);
        if (chosen == null) return false;
        Kingdom refuge = Refuge(empire, state, core, chosen) ?? chosen;
        state.regent_kingdom = chosen.id;
        state.regent_king = king.Identity.id;
        state.regent_since = now;
        state.zuo[chosen.id] = now;
        empire.AddMandate(-10);
        ZhouEraSystem.Announce(empire, string.Format(LM.Get("zhou_log_regency"), king.Name, refuge.GetKingdomName(),
            chosen.GetKingdomName(), chosen.RulerPerson().Name), core, history: true);
        LogService.LogInfo($"[EmpireCraft][宗法] {empire.GetEmpireName()} 国人暴动，天子 {king.Name} 出奔 {refuge.GetKingdomName()}，{chosen.GetKingdomName()} 摄政");
        return true;
    }

    // 王位之争起：先王另有成年之子，起而争立，天子出居
    private static void StartRoyalContest(Empire empire, ZhouEraState state, Kingdom core, PersonalClanIdentity late)
    {
        if (state.royal_rival_id > 0 || SecessionGate.Forbids() || Random.value > RoyalContestChance) return;
        PersonView king = core.RulerPerson();
        if (king.Identity == null) return;
        PersonalClanIdentity rival = Rival(core, late, king.Identity.id);
        if (rival == null) return;
        state.royal_rival_id = rival.id;
        state.royal_rival_since = World.world.getCurWorldTime();
        empire.AddMandate(-5);
        ZhouEraSystem.Announce(empire, string.Format(LM.Get("zhou_log_royal_contest"), rival.name, king.Name), core, history: true);
        LogService.LogInfo($"[EmpireCraft][宗法] {empire.GetEmpireName()} 王子 {rival.name} 争立，天子 {king.Name} 出居");
    }

    // 次年定位：诸侯(霸主在先)勤王则王子出奔；无人来救则王子逐王自立
    private static void ResolveRoyalContest(Empire empire, ZhouEraState state)
    {
        if (state.royal_rival_id <= 0) return;
        PersonalClanIdentity rival = SpecificClanManager.getPerson(state.royal_rival_id);
        state.royal_rival_id = -1L;
        state.royal_rival_since = -1d;
        Kingdom core = empire.CoreKingdom;
        if (rival == null || !rival.is_alive || !Alive(core)) return;
        PersonView king = core.RulerPerson();
        PersonalClanIdentity seated = king.Identity;
        if (seated == null || seated.id == rival.id) return;
        Kingdom hegemon = World.world.kingdoms.get(state.hegemon_id);
        Kingdom rescuer = Lords(empire).Where(lord => lord != core && !lord.isInWarWith(core) && !state.kings.Contains(lord.id))
            .OrderByDescending(lord => lord == hegemon).ThenByDescending(ZhouEraSystem.Power).FirstOrDefault();
        if (rescuer != null && Random.value < RoyalRescueChance)
        {
            Kingdom refuge = Refuge(empire, state, core, rescuer);
            if (refuge != null) Flee(state, rival, core, refuge);
            empire.AddMandate(3);
            ZhouEraSystem.Announce(empire, string.Format(LM.Get(refuge != null ? "zhou_log_royal_restored" : "zhou_log_royal_restored_alone"),
                rescuer.GetKingdomName(), king.Name, rival.name, refuge?.GetKingdomName() ?? ""), rescuer, history: true);
            LogService.LogInfo($"[EmpireCraft][宗法] {rescuer.GetKingdomName()} 勤王，定 {king.Name} 之位，王子 {rival.name} 出奔");
            // 勤王而霸：春秋时没有霸主，勤王之国主盟
            if (state.era == ZhouEraSystem.Spring && !Alive(hegemon)) ZhouEraSystem.HoldConference(empire, state, rescuer);
            return;
        }
        if (!Enthrone(core, rival)) return;
        core.GetOrCreate().zhou_ruler_key = rival.id;
        Kingdom host = Refuge(empire, state, core);
        if (host != null) Flee(state, seated, core, host);
        empire.AddMandate(-5);
        ZhouEraSystem.Announce(empire, string.Format(LM.Get("zhou_log_royal_usurped"), rival.name, seated.name), core, history: true);
        LogService.LogInfo($"[EmpireCraft][宗法] {empire.GetEmpireName()} 无人勤王，王子 {rival.name} 逐 {seated.name} 自立");
    }

    #endregion
}
