using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 权威与号召(用户 2026-12-18 "号召其他尊唐的诸侯攻伐僭越称帝的人, 然后积攒自己的权威值, 满了就可以加九锡, 封王禅让"
// "天子也可以尝试博弈")：
//   · 权臣权威(hegemon_authority)：入京、争到天子时起步，年年自涨；讨平一镇、招抚一镇、讨僭越下一城、去其帝号、
//     救下一镇都涨；打输了、有镇不奉诏就跌。够数封国公，满了加九锡、进爵为王，再满两年压得住别镇才受禅；
//   · 讨僭越：同天下另有人称帝的，权臣代天子下诏，诸镇按他的权威、交情、远近应不应召。凑够了兵才打；
//     打赢了对方元气大伤的去其帝号，重新奉本朝正朔，仍领原地为军府；
//   · 天子威望(hegemon_throne)：明君年年涨，昏庸的跌；权臣打输、天子走对一步棋都涨，权臣进爵就跌。
//     诸镇供奉的多也涨(见 HegemonCourt.Upkeep)。够高了权臣得奉他还都(见 Restore)；
//   · 天子的棋：衣带诏(密诏强镇讨权臣，事泄则威望大跌)、驳九锡(权威回落)、亲封别镇(分权臣之势)
public static partial class HegemonCourt
{
    private static void AddAuthority(Empire empire, float amount) =>
        empire.data.hegemon_authority = HegemonRules.Clamp(Math.Max(0f, empire.data.hegemon_authority) + amount);

    private static void AddThrone(Empire empire, float amount) =>
        empire.data.hegemon_throne = HegemonRules.Clamp(Math.Max(0f, empire.data.hegemon_throne) + amount);

    // 旧档没有这两个数：照已有的爵位、掌朝年数补
    private static void Fill(Empire empire)
    {
        EmpireData data = empire.data;
        if (data.hegemon_throne < 0f) data.hegemon_throne = HegemonRules.Clamp(empire.Legitimacy * Rules.throne_start);
        if (data.hegemon_kingdom_id < 0) return;
        if (data.hegemon_authority < 0f)
            data.hegemon_authority = HegemonRules.Clamp(Math.Max(Rules.authority_enter + YearsSince(data.hegemon_since) * Rules.authority_year,
                data.powerful_minister_stage >= HegemonRules.StageKing ? Rules.king_authority
                : data.powerful_minister_stage >= HegemonRules.StageDuke ? Rules.duke_authority : 0f));
        if (data.powerful_minister_stage >= HegemonRules.StageKing && data.hegemon_king_at < 0d) data.hegemon_king_at = World.world.getCurWorldTime();
    }

    private static int Grade(PersonView emperor) => RulerQualitySystem.Of(emperor) switch
    {
        RulerQualitySystem.Grade.Wise => 1,
        RulerQualitySystem.Grade.Average => 0,
        _ => -1
    };

    // 每年：权威、威望各自涨落。当权者越压得住别镇，权威涨得越快(见 HegemonRules.YearAuthority)
    private static void Wax(Empire empire, Kingdom holder, List<(Kingdom seat, List<Kingdom> bloc, double power)> blocs)
    {
        int grade = Grade(empire.EmperorPerson);
        Provision(empire, holder);
        AddThrone(empire, (grade > 0 ? Rules.throne_wise : grade < 0 ? Rules.throne_dull : 0f) + TributeThrone(empire) +
                         (50f - Math.Max(0f, empire.data.hegemon_throne)) * Rules.throne_settle);
        if (holder == null) return;
        double power = Power(Bloc(empire, holder));
        AddAuthority(empire, Rules.YearAuthority(power, blocs.Where(entry => !entry.bloc.Contains(holder)).Sum(entry => entry.power)));
    }

    #region 讨僭越

    private static bool Touches(List<Kingdom> bloc, Empire foe) => foe.kingdoms_list.Any(member => Alive(member) && Borders(bloc, member));

    // 同天下另称帝的。对方也是一朝霸府(东西两个朝廷并立)照样算
    private static bool Pretender(Empire empire, Empire other, Kingdom holder) =>
        other?.data != null && other != empire && !other.isRekt() && !other.IsArchived() && Alive(other.CoreKingdom) &&
        // 自立朝堂的国公(连同权臣自己)、只称王的诸侯没有僭号
        !VassalCourt.IsCourt(other) &&
        other.kingdoms_list.Any(member => Alive(member) && member.cities?.Count > 0) &&
        UnificationSystem.SameSphere(other.CoreKingdom, empire.CoreKingdom) && SameWorld(other, holder);

    private static War Crusading(Empire empire)
    {
        if (empire.data.hegemon_call_war_id < 0) return null;
        War war = World.world.wars.get(empire.data.hegemon_call_war_id);
        return war?.data == null || war.hasEnded() ? null : war;
    }

    // 地图上的号召箭头：正在讨谁、哪几镇应召。没有为空
    public static Empire CallTarget(Empire empire) =>
        !Active(empire) || Crusading(empire) == null ? null : ModClass.EMPIRE_MANAGER?.get(empire.data.hegemon_call_foe_id);

    public static IEnumerable<Kingdom> Called(Empire empire)
    {
        if (!Active(empire) || empire.data.hegemon_called == null || Crusading(empire) is not War war) yield break;
        foreach (long id in empire.data.hegemon_called)
            if (World.world.kingdoms.get(id) is Kingdom lord && IsLord(lord) && war.isAttacker(lord)) yield return lord;
    }

    private static bool Crusade(Empire empire, Kingdom holder, List<(Kingdom seat, List<Kingdom> bloc, double power)> blocs)
    {
        EmpireData data = empire.data;
        if (Crusading(empire) != null) return true;
        data.hegemon_call_war_id = data.hegemon_call_foe_id = -1L;
        List<Kingdom> ours = Bloc(empire, holder);
        if (Busy(ours) || UnityEngine.Random.value >= Rules.call_chance) return false;
        double power = Power(ours);
        var others = blocs.Where(entry => !entry.bloc.Contains(holder) && !Busy(entry.bloc)).ToList();
        // 先讨打得过的里头最强的：各镇都应召也打不过的不提
        double all = power + others.Sum(entry => entry.power);
        Empire foe = ModClass.EMPIRE_MANAGER.Where(other => Pretender(empire, other, holder) &&
                (Touches(ours, other) || others.Any(entry => Touches(entry.bloc, other))) && WarSituation.Power(other) * Rules.edict_ratio <= all)
            .OrderByDescending(WarSituation.Power).FirstOrDefault();
        if (foe == null) return false;
        var answered = new List<(Kingdom seat, List<Kingdom> bloc, double power)>();
        int refused = 0;
        foreach (var entry in others.OrderByDescending(entry => Touches(entry.bloc, foe)).ThenByDescending(entry => entry.power))
        {
            if (answered.Count >= Rules.call_max) break;
            bool near = Touches(entry.bloc, foe);
            if (!near && !WarReach.Reachable(entry.seat, foe.CoreKingdom)) continue;
            if (UnityEngine.Random.value < Rules.AnswerChance(data.hegemon_authority, Friendly(entry.seat, holder), near)) answered.Add(entry);
            else refused++;
        }
        double gathered = power + answered.Sum(entry => entry.power), theirs = WarSituation.Power(foe);
        string name = foe.GetEmpireFullName();
        // 接壤的作主攻：权臣自己挨着就自己领头
        Kingdom front = new[] { ours }.Concat(answered.Select(entry => entry.bloc)).SelectMany(bloc => bloc)
            .FirstOrDefault(member => foe.kingdoms_list.Any(other => Alive(other) && member.IsNeighbourWith(other)));
        War war = null;
        if (front != null && gathered >= theirs)
        {
            Kingdom aim = front.IsNeighbourWith(foe.CoreKingdom) || WarReach.Reachable(front, foe.CoreKingdom) ? foe.CoreKingdom
                : foe.kingdoms_list.First(other => Alive(other) && front.IsNeighbourWith(other));
            if (aim.capital != null) war = World.world.diplomacy.startWar(front, aim, WarTypeLibrary.normal);
            if (war?.data != null)
            {
                WarGoalSystem.Preset(war, WarGoal.夺城, aim.capital);
            }
        }
        if (war?.data == null)
        {
            AddAuthority(empire, -Rules.authority_defied);
            Say(empire, holder.RulerPerson(), holder, "hegemon_call_fail_history", false, holder.RulerPerson().Name, name);
            return false;
        }
        foreach (Kingdom member in ours) ZhouEraSystem.JoinSide(war, member, true);
        foreach (var entry in answered)
            foreach (Kingdom member in entry.bloc) ZhouEraSystem.JoinSide(war, member, true);
        data.hegemon_call_war_id = war.data.id;
        data.hegemon_call_foe_id = foe.id;
        data.hegemon_called = answered.Where(entry => war.isAttacker(entry.seat)).Select(entry => entry.seat.id).ToList();
        AddAuthority(empire, -Rules.authority_defied * Math.Min(2, refused) * 0.5f);
        if (data.hegemon_called.Count > 0)
            Say(empire, holder.RulerPerson(), holder, "hegemon_call_history", true, holder.RulerPerson().Name, name,
                Join(answered.Where(entry => war.isAttacker(entry.seat)).Select(entry => entry.seat.GetKingdomName()).ToList()));
        else Say(empire, holder.RulerPerson(), holder, "hegemon_edict_history", true, holder.RulerPerson().Name, name);
        return true;
    }

    // 诸镇打下一座城(见 CityPatch)：讨僭越时算权臣号令有功
    public static void OnCityTaken(Kingdom former, Kingdom victor)
    {
        if (CourtOf(victor) is not Empire empire || !Active(empire) || !Seized(empire) || former?.GetEmpire() is not Empire foe ||
            foe.id != empire.data.hegemon_call_foe_id || !IsLord(victor)) return;
        AddAuthority(empire, Rules.authority_crusade_city);
    }

    // 去其帝号：打输了、剩下的国力不到讨伐各镇合计的，帝号取消，连同各部重奉本朝正朔，仍领原地为军府
    private static void Humble(Empire empire, Kingdom holder, Empire foe)
    {
        string name = foe.GetEmpireFullName(), ruler = foe.HasEmperorPerson() ? foe.EmperorPerson.Name : foe.CoreKingdom.GetKingdomName();
        double ours = Power(Bloc(empire, holder).Concat(Realm(empire).Where(member => empire.data.hegemon_called?.Contains(member.id) == true)).Distinct());
        if (WarSituation.Power(foe) > ours)
        {
            AddAuthority(empire, Rules.authority_crusade * 0.4f);
            return;
        }
        List<Kingdom> members = foe.kingdoms_list.Where(Alive).ToList();
        ModClass.EMPIRE_MANAGER.dissolveEmpire(foe);
        foreach (Kingdom member in members)
            if (Alive(member) && member.cities?.Count > 0 && !member.IsInEmpire()) empire.join(member, pRecalc: false, pForce: true, pLegitimacyTransfer: true);
        empire.recalculate();
        SouthernGarrisonSystem.Enfeoff(empire);
        AddAuthority(empire, Rules.authority_crusade);
        World.world.zone_calculator?.dirtyAndClear();
        Say(empire, holder.RulerPerson(), holder, "hegemon_humble_history", true, holder.RulerPerson().Name, name, ruler, empire.GetEmpireFullName());
    }

    #endregion

    #region 天子的棋

    // 天子博弈：成年才下得动。走了衣带诏那一步的，这一年权臣顾不上别的
    private static bool Gambit(Empire empire, Kingdom holder, List<(Kingdom seat, List<Kingdom> bloc, double power)> blocs)
    {
        PersonView emperor = empire.EmperorPerson;
        if (!emperor.Adult || UnityEngine.Random.value >= Rules.GambitChance(Grade(emperor))) return false;
        EmpireData data = empire.data;
        string hegemon = holder.RulerPerson().Name;
        var others = blocs.Where(entry => !entry.bloc.Contains(holder) && entry.seat.RulerPerson().Adult).ToList();
        // 眼看权臣要加九锡：驳回去
        if (data.powerful_minister_stage < HegemonRules.StageKing && data.hegemon_authority >= Rules.king_authority * 0.75f &&
            (data.hegemon_refused_at < 0d || YearsSince(data.hegemon_refused_at) >= Rules.refuse_years))
        {
            data.hegemon_refused_at = World.world.getCurWorldTime();
            AddAuthority(empire, -Rules.gambit_refuse);
            AddThrone(empire, Rules.throne_gain);
            Say(empire, emperor, empire.CoreKingdom, "hegemon_refuse_history", true, emperor.Name, hegemon);
            return false;
        }
        // 衣带诏：有一镇够强、又不服权臣
        double power = Power(Bloc(empire, holder));
        bool free = empire.data.hegemon_war_id < 0 || World.world.wars.get(empire.data.hegemon_war_id) is not War pending || pending.hasEnded();
        var champion = others.FirstOrDefault(entry => free && entry.power >= power * Rules.contest_ratio * 0.75f && !Busy(entry.bloc) &&
                                                      !Friendly(entry.seat, holder) &&
                                                      (Bloc(empire, holder).Any(member => Borders(entry.bloc, member)) || WarReach.Reachable(entry.seat, holder)));
        if (champion.seat != null && UnityEngine.Random.value < 0.6f)
        {
            if (UnityEngine.Random.value < Rules.gambit_leak)
            {
                AddThrone(empire, -Rules.throne_drop);
                AddAuthority(empire, Rules.authority_submit);
                Say(empire, holder.RulerPerson(), holder, "hegemon_girdle_leak_history", true, emperor.Name, champion.seat.GetKingdomName(), hegemon);
                return false;
            }
            War war = Attack(empire, champion.seat, holder, champion.bloc, Bloc(empire, holder));
            if (war != null)
            {
                empire.data.hegemon_war_id = war.data.id;
                AddThrone(empire, Rules.throne_gain * 0.5f);
                Say(empire, emperor, champion.seat, "hegemon_girdle_history", true, emperor.Name, champion.seat.RulerPerson().Name,
                    champion.seat.GetKingdomName(), hegemon);
                return true;
            }
        }
        // 亲封别镇：与权臣不睦、还没受封的最强一镇
        Kingdom lord = others.Where(entry => RankOf(entry.seat) < HegemonRules.StageDuke && !Friendly(entry.seat, holder) &&
                                             FiefOf(empire, entry.seat, wide: false) != null)
            .Select(entry => entry.seat).FirstOrDefault();
        if (lord == null) return false;
        string former = lord.GetKingdomName(), fief = FiefName(FiefOf(empire, lord, wide: false));
        Bestow(empire, lord, HegemonRules.StageDuke);
        AddThrone(empire, Rules.throne_gain * 0.5f);
        AddAuthority(empire, -Rules.authority_submit);
        Say(empire, emperor, lord, "hegemon_favor_history", true, emperor.Name, former, lord.RulerPerson().Name, hegemon, fief);
        return false;
    }

    #endregion

    // 仗打完：争奉天子、奉诏讨伐、讨僭越、救下同朝的镇，各记权威
    private static void Settle(Empire empire, War war, WarWinner winner)
    {
        EmpireData data = empire.data;
        long id = war.data.id;
        Kingdom holder = HolderOf(empire);
        if (data.hegemon_call_war_id == id)
        {
            Empire foe = ModClass.EMPIRE_MANAGER.get(data.hegemon_call_foe_id);
            data.hegemon_call_war_id = data.hegemon_call_foe_id = -1L;
            if (holder == null) return;
            if (winner == WarWinner.Attackers)
            {
                if (foe?.data != null && !foe.isRekt() && !foe.IsArchived() && Alive(foe.CoreKingdom)) Humble(empire, holder, foe);
                else AddAuthority(empire, Rules.authority_crusade);
            }
            else if (winner == WarWinner.Defenders) Setback(empire, holder);
            data.hegemon_called = null;
            return;
        }
        if (data.hegemon_edict_war_id == id)
        {
            data.hegemon_edict_war_id = -1L;
            // 没人挟制时是天子自己下的诏(见 Decree)
            if (holder == null)
            {
                if (winner == WarWinner.Attackers) AddThrone(empire, Rules.decree_gain);
                else if (winner == WarWinner.Defenders) AddThrone(empire, -Rules.decree_gain * 0.5f);
                return;
            }
            if (winner == WarWinner.Attackers) AddAuthority(empire, Rules.authority_edict);
            else if (winner == WarWinner.Defenders) Setback(empire, holder);
            return;
        }
        // 外敌来犯被打退，当权的也出了兵
        if (holder != null && winner == WarWinner.Defenders && war.isDefender(holder) && CourtOf(war.main_attacker) != empire)
            AddAuthority(empire, Rules.authority_guard);
    }

    private static void Setback(Empire empire, Kingdom holder)
    {
        AddAuthority(empire, -Rules.authority_loss);
        AddThrone(empire, Rules.throne_gain);
        LogService.LogInfo($"{Tag} {holder.GetKingdomName()} 兵败，权威 {empire.data.hegemon_authority:0}，天子威望 {empire.data.hegemon_throne:0}");
    }
}
