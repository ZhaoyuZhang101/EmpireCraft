using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GamePatches;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 借兵(唐借回纥、沙陀，石敬瑭割燕云；用户 2026-12-22 选"做")：定居帝国的内战(争位、成员相攻、叛军打朝廷，见 NomadSouth.InCivilWar)
// 打了 hire_after_months(4)个月起，兵力不到对方 hire_losing(七成)的一方每月 hire_chance 的机会向游牧借兵：
//   · 借谁：与借兵一方或它的对头接壤、够得着对头、不在这场仗里、闲得下来的游牧之主(独立的国或汗国核心)，连同借兵一方要凑得到
//     对方 hire_power(八成)——对方是帝国中央的，肯来救的成员都算对方(EnemyStrength)，挑最强的一家；同一场仗只借一家；
//   · 价码(谁借谁付，成员国借兵不动帝国国库)：借兵一方挨着这家游牧的边城许 hire_cities(两)座；没有挨着的城，许岁币(借兵的是
//     帝国核心、游牧还没受别家岁币时)或一笔钱(国库 hire_money_share 成)；三样都给不了的借不成；
//   · 收场(仗打完下个月办)：借兵一方还在、没输，就该给——按 DefaultChance 赖账(自己比游牧强得越多越敢赖)；
//     给了城的照议和割地的规矩易手(WarGoalSystem.QueueCession)；赖了账的游牧记仇 grudge_years 年：劫掠时这家分数加倍、
//     草原压力照岁币停付算(见 NomadRaidSystem.Assess、Grievance)。借兵一方输了或亡了，约就作废。
// 约记在游牧一方的 SteppeState(hire_*)里，随存档保存。诊断日志 [EmpireCraft][游牧南下]。
public static class NomadHire
{
    private static SteppeSouthRules Rules => SteppeSouthRules.Config;

    private static object _world;
    private static double _lastMonth = -1d;
    private const int HostileOpinion = -20;

    private static bool Alive(Kingdom kingdom) => kingdom?.data != null && !kingdom.isRekt() && kingdom.cities?.Count > 0;

    private static Kingdom LiveKingdom(long id)
    {
        Kingdom kingdom = id >= 0 ? World.world.kingdoms.get(id) : null;
        return Alive(kingdom) ? kingdom : null;
    }

    // 记着仇的那家(grudge_years 年内、还在)；没有返回 null
    public static Kingdom Grudge(SteppeState state)
    {
        if (state == null || state.hire_grudge_id < 0 || state.hire_grudge_at < 0d) return null;
        double now = World.world?.getCurWorldTime() ?? 0d;
        if (now < state.hire_grudge_at || Date.getYearsSince(state.hire_grudge_at) >= Rules.grudge_years) return null;
        return LiveKingdom(state.hire_grudge_id);
    }

    // 全世界扫描(见 WorldYearlyScans)：每月一次，先结旧约、再看哪场内战要借兵
    public static void TryScan()
    {
        if (World.world?.kingdoms == null || World.world.wars == null || ModClass.IS_CLEAR) return;
        if (!ReferenceEquals(_world, World.world))
        {
            _world = World.world;
            _lastMonth = -1d;
        }
        double now = World.world.getCurWorldTime();
        if (_lastMonth >= 0d && now >= _lastMonth && Date.getMonthsSince(_lastMonth) < 1) return;
        bool first = _lastMonth < 0d;
        _lastMonth = now;
        if (first) return;
        using var timing = FrameProfiler.Measure("游牧南下·借兵");
        var hired = new HashSet<long>();
        foreach (Kingdom kingdom in World.world.kingdoms.list.ToList())
        {
            SteppeState state = kingdom?.data == null || kingdom.isRekt() ? null : kingdom.GetOrCreate().steppe;
            if (state == null || state.hire_war_id < 0) continue;
            try
            {
                if (!Keep(kingdom, state, now)) Clear(state);
                else hired.Add(state.hire_war_id);
            }
            catch (Exception exception)
            {
                Clear(state);
                LogService.LogWarning($"{NomadSouth.LogTag} {kingdom.GetKingdomName()} 借兵之约结算失败: {exception.Message}");
            }
        }
        foreach (War war in World.world.wars.list.ToList())
        {
            if (war?.data == null || war.hasEnded() || hired.Contains(war.data.id)) continue;
            try
            {
                TryHire(war, now);
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"{NomadSouth.LogTag} {war.data.name} 借兵失败: {exception.Message}");
            }
        }
    }

    // 收场(WarPatch.end_war 调用)：记下借兵一方是否没输，下个月结账
    public static void OnWarEnded(War war, WarWinner winner)
    {
        if (war?.data == null || World.world?.kingdoms == null) return;
        foreach (Kingdom kingdom in World.world.kingdoms.list)
        {
            SteppeState state = kingdom?.data == null || kingdom.isRekt() ? null : kingdom.GetOrCreate().steppe;
            if (state == null || state.hire_war_id != war.data.id) continue;
            Kingdom client = LiveKingdom(state.hire_client_id);
            bool lost = client == null || winner == WarWinner.Attackers && war.isDefender(client) ||
                        winner == WarWinner.Defenders && war.isAttacker(client);
            state.hire_due = lost ? 2 : 1;
        }
    }

    private static void Clear(SteppeState state)
    {
        state.hire_war_id = -1L;
        state.hire_client_id = -1L;
        state.hire_cities = null;
        state.hire_money = 0L;
        state.hire_at = -1d;
        state.hire_due = 0;
    }

    // 约还留不留：仗还打着且借兵一方还在 → 留；仗打完了结账，结完不留
    private static bool Keep(Kingdom nomad, SteppeState state, double now)
    {
        Kingdom client = LiveKingdom(state.hire_client_id);
        War war = World.world.wars.get(state.hire_war_id);
        bool alive = war?.data != null && war.isAlive() && !war.hasEnded();
        if (alive) return client != null && war.hasKingdom(client) && war.hasKingdom(nomad);
        if (state.hire_due == 1 && client != null && Alive(nomad)) Settle(nomad, client, state, now);
        return false;
    }

    // 结账：给城、给岁币或给钱；按机会赖账
    private static void Settle(Kingdom nomad, Kingdom client, SteppeState state, double now)
    {
        // 谁借谁付：成员国之间的内战，借兵的成员自己出，不动帝国国库(试跑里陕西借清兵打山西，钱从明朝出、仇也记到明朝头上)
        Kingdom payer = client;
        double clientPower = OwnPower(client), nomadPower = WarSituation.Power(nomad);
        float defaultChance = Rules.DefaultChance(clientPower, nomadPower);
        string clientName = client.GetKingdomName(), nomadName = nomad.GetKingdomName();
        if (UnityEngine.Random.value < defaultChance)
        {
            state.hire_grudge_id = payer.id;
            state.hire_grudge_at = now;
            Chronicle(string.Format(LM.Get("nomad_hire_default_history"), clientName, nomadName), client, nomad);
            LogService.LogInfo($"{NomadSouth.LogTag} {clientName} 赖了借{nomadName}兵的账(机会{defaultChance:0.00})，{nomadName}记仇");
            return;
        }
        List<City> cities = (state.hire_cities ?? new List<long>()).Select(id => World.world.cities.get(id))
            .Where(city => city?.data != null && !city.isRekt() && city.kingdom == client && city != client.capital).ToList();
        if (cities.Count > 0)
        {
            foreach (City city in cities) WarGoalSystem.QueueCession(city, nomad);
            string names = string.Join(LM.Get("list_separator"), cities.Select(city => city.GetCityName()));
            Chronicle(string.Format(LM.Get("nomad_hire_cede_history"), clientName, nomadName, names), client, nomad);
            LogService.LogInfo($"{NomadSouth.LogTag} {clientName} 按约割{names}给{nomadName}");
            return;
        }
        Empire payerEmpire = payer.GetEmpire();
        if (payerEmpire?.CoreKingdom == payer && !nomad.IsInEmpire() && !nomad.HasGivenAlliance())
        {
            nomad.JoinGivenAlliance(payerEmpire);
            if (nomad.GetGivenAllianceEmpire() == payerEmpire)
            {
                Chronicle(string.Format(LM.Get("nomad_hire_tribute_history"), payerEmpire.GetEmpireName(), nomadName), client, nomad);
                LogService.LogInfo($"{NomadSouth.LogTag} {payerEmpire.GetEmpireName()} 按约年年给{nomadName}岁币");
                return;
            }
        }
        long money = Math.Min(state.hire_money, Math.Max(0L, payer.GetTreasuryBalance()));
        if (money <= 0L) return;
        int amount = (int)Math.Min(int.MaxValue, money);
        payer.SubMoney(amount, TreasuryCategory.Tribute);
        nomad.AddMoney(amount, TreasuryCategory.Tribute);
        Chronicle(string.Format(LM.Get("nomad_hire_money_history"), clientName, nomadName, amount), client, nomad);
        LogService.LogInfo($"{NomadSouth.LogTag} {clientName} 按约付{nomadName} {amount}");
    }

    // 一场内战：落了下风的一方向游牧借兵
    private static void TryHire(War war, double now)
    {
        if (war.data.created_time < 0d || now < war.data.created_time ||
            Date.getMonthsSince(war.data.created_time) < Rules.hire_after_months) return;
        if (war.GetEmpireWarType() == EmpireWarType.劫掠 || !NomadSouth.IsCivilWar(war)) return;
        List<Kingdom> attackers = war.getAttackers().Where(Alive).ToList(), defenders = war.getDefenders().Where(Alive).ToList();
        if (attackers.Count == 0 || defenders.Count == 0) return;
        // 借过兵的游牧已在这场仗里：不再借第二家
        if (attackers.Concat(defenders).Any(NomadRaidSystem.IsNomad)) return;
        double attack = attackers.Sum(k => k.GetNationalPower()), defend = defenders.Sum(k => k.GetNationalPower());
        float months = Date.getMonthsSince(war.data.created_time);
        bool attackersLosing = Rules.Losing(attack, defend, months), defendersLosing = Rules.Losing(defend, attack, months);
        if (!attackersLosing && !defendersLosing) return;
        if (UnityEngine.Random.value >= Rules.hire_chance) return;
        bool asAttacker = attackersLosing;
        Kingdom client = asAttacker ? war.main_attacker : war.main_defender, enemy = asAttacker ? war.main_defender : war.main_attacker;
        if (!Alive(client) || !Alive(enemy) || !client.HasRulerPerson()) return;
        double ours = asAttacker ? attack : defend;
        double enemyPower = EnemyStrength(enemy, asAttacker ? attackers : defenders, asAttacker ? defend : attack);
        Kingdom nomad = PickNomad(war, client, enemy, ours, enemyPower, asAttacker);
        if (nomad == null) return;
        // 价码：挨着这家游牧的边城(人少的先许)；没有就许钱
        List<City> promised = client.cities.Where(city => city?.data != null && !city.isRekt() && city != client.capital &&
                                                          city.neighbours_kingdoms?.Contains(nomad) == true)
            .OrderBy(city => city.getPopulationPeople()).Take(Math.Max(0, Rules.hire_cities)).ToList();
        Kingdom payer = client;
        long money = (long)(Math.Max(0L, payer.GetTreasuryBalance()) * Rules.hire_money_share);
        // 许不了城、给不了岁币(见 Settle)、国库又空的，开不出价，借不动
        bool tribute = payer.GetEmpire()?.CoreKingdom == payer && !nomad.IsInEmpire() && !nomad.HasGivenAlliance();
        if (promised.Count == 0 && !tribute && money <= 0L)
        {
            LogService.LogInfo($"{NomadSouth.LogTag} {client.GetKingdomName()} 想向{nomad.GetKingdomName()}借兵，没城可许、国库又空，借不动");
            return;
        }
        NomadRaidSystem.Declaring = true;
        try
        {
            if (asAttacker) war.joinAttackers(nomad);
            else war.joinDefenders(nomad);
        }
        finally
        {
            NomadRaidSystem.Declaring = false;
        }
        if (asAttacker ? !war.isAttacker(nomad) : !war.isDefender(nomad)) return;
        WarScopeSystem.Dispatch(nomad, war);
        SteppeState state = NomadRaidSystem.State(nomad);
        state.hire_war_id = war.data.id;
        state.hire_client_id = client.id;
        state.hire_cities = promised.Select(city => city.id).ToList();
        state.hire_money = money;
        state.hire_at = now;
        state.hire_due = 0;
        string price = promised.Count > 0
            ? string.Format(LM.Get("nomad_hire_price_cities"), string.Join(LM.Get("list_separator"), promised.Select(city => city.GetCityName())))
            : LM.Get("nomad_hire_price_money");
        string text = string.Format(LM.Get("nomad_hire_history"), client.GetKingdomName(), enemy.GetKingdomName(), nomad.GetKingdomName(), price);
        Chronicle(text, client, nomad);
        TranslateHelper.LogMajor(text, client);
        LogService.LogInfo($"{NomadSouth.LogTag} 借兵：{client.GetKingdomName()}(兵力{ours:0}对{enemyPower:0}，游牧{WarSituation.Power(nomad):0}) " +
                           $"向{nomad.GetKingdomName()}借兵打{enemy.GetKingdomName()}，许{(promised.Count > 0 ? $"{promised.Count}城" : tribute ? "岁币" : $"钱{money}")}");
    }

    // 借兵一方自己的兵力(赖不赖账看它)：帝国中央算肯来救的成员，成员国、独立之国只算自己(WarSituation.Power 对成员国给的是整个帝国)
    private static double OwnPower(Kingdom kingdom)
    {
        Empire empire = kingdom.GetEmpire();
        return empire != null && empire.CoreKingdom == kingdom ? NomadSouth.ReliefPower(empire) : kingdom.GetNationalPower();
    }

    // 对面真正的兵力：对面是帝国中央的，肯来救的成员都算上(借兵一方这边的成员除外)；否则只算场上的
    private static double EnemyStrength(Kingdom enemy, List<Kingdom> ours, double onField)
    {
        Empire empire = enemy.GetEmpire();
        if (empire == null || empire.CoreKingdom != enemy) return onField;
        double relief = NomadSouth.ReliefPower(empire) - ours.Where(kingdom => kingdom.GetEmpire() == empire).Sum(kingdom => kingdom.GetNationalPower());
        return Math.Max(onField, relief);
    }

    // 借得动的游牧：与借兵一方或对头接壤、够得着对头、闲得下来、不交恶、不在这场仗里，兵力够；挑最强的
    private static Kingdom PickNomad(War war, Kingdom client, Kingdom enemy, double ours, double enemyPower, bool asAttacker)
    {
        var seen = new HashSet<long>();
        Kingdom best = null;
        double bestPower = 0d;
        foreach (Kingdom side in new[] { client, enemy })
            foreach (City city in side.cities)
                foreach (Kingdom neighbour in city?.neighbours_kingdoms ?? new HashSet<Kingdom>())
                {
                    if (!Alive(neighbour)) continue;
                    Kingdom nomad = FrontSystem.Realm(neighbour) ?? neighbour;
                    if (!Alive(nomad) || !seen.Add(nomad.id) || !NomadRaidSystem.IsNomad(nomad)) continue;
                    if (war.hasKingdom(nomad) || nomad.IsInSameEmpire(client) || nomad.IsInSameEmpire(enemy) || !nomad.HasRulerPerson()) continue;
                    if (WarSituation.TooBusyForWar(nomad) || CorpsSystem.CannotFundWar(nomad) || nomad.hasEnemies()) continue;
                    SteppeState state = nomad.GetOrCreate().steppe;
                    if (state != null && state.hire_war_id >= 0) continue;
                    if ((World.world.diplomacy?.getOpinion(nomad, client)?.total ?? 0) < HostileOpinion) continue;
                    if (WarGate.Forbidden(nomad, enemy) || EmpirePeacePatch.HasLeft(nomad, war, asAttacker) || !WarReach.Reachable(nomad, enemy))
                        continue;
                    double power = WarSituation.Power(nomad);
                    if (!Rules.CanHelp(power, ours, enemyPower) || power <= bestPower) continue;
                    best = nomad;
                    bestPower = power;
                }
        return best;
    }

    private static void Chronicle(string text, Kingdom client, Kingdom nomad)
    {
        var empires = new HashSet<Empire>();
        foreach (Kingdom kingdom in new[] { client, nomad })
        {
            Empire empire = kingdom?.GetEmpire();
            if (empire != null && empires.Add(empire)) empire.RecordHistory(directContent: text, kingdomId: kingdom.id);
        }
        TranslateHelper.LogEventOnly(text, client);
    }
}
