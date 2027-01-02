using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 劫掠之战(只抢不占，EmpireWarType.劫掠)：
//   · 攻方破城不易主，改为洗劫(见 CityPatch.FinishedCapture → OnSack)：拿走这座城金帛三成(都城拿国库三成)、各样存粮三成、
//     背景人口百分之八(掳到出兵各部的都城)，按开战时各部出兵多少分；同一座城一场仗只洗劫一回；遭劫之国五年内不再遭劫；
//   · 抢够就退：洗劫的城数到了要抢的数(单国一城，联盟每部一城，至多四城)，当场判攻方胜、罢兵；
//   · 踏进守方地界后打满 RaidYears 年还没抢够也退兵：抢到过就算得手(攻方胜)，一城没抢到算被打退(守方胜)；
//     开战 MarchYears 年还没走到的作罢(以前从开战算一年，路远的部还在半路就算打满)；
//   · 收场：战争结束、联盟解散，出过兵的部从这时起 RaidCooldownYears 年内不再出兵；守方胜不索赔(打退就是，见 WarGoalSystem)；
//     买了和、判攻方胜(抢够了或守方求和)、议和时抢到过都算得手，判守方胜或一城没抢到就罢兵算被打退；
//     得手、被打退、联盟散伙各记一笔。旧档里打着的劫掠之战补一份记录(盟主 = 主攻方，抢一城即退，同旧规；一年从读档起算)。
public static partial class NomadRaidSystem
{
    private const float RaidYears = 1f, MarchYears = 2f;

    // 劫掠之战的记录(旧档补出来)
    private static RaidWarState Ensure(War war)
    {
        var extra = war.GetOrCreate();
        if (extra.raid != null) return extra.raid;
        Kingdom leader = war.main_attacker, target = war.main_defender;
        List<Kingdom> members = war._list_attackers.Where(Alive).ToList();
        extra.raid = new RaidWarState
        {
            leader_id = leader?.id ?? -1L, leader_name = leader?.GetKingdomName() ?? "", target_name = target?.GetKingdomName() ?? "",
            members = members.Select(member => member.id).ToList(),
            troops = members.ToDictionary(member => member.id, member => Mathf.Max(1f, Troops(member))),
            goal = 1f, started_at = World.world.getCurWorldTime()
        };
        return extra.raid;
    }

    // 劫掠打了几年(从开战或读档后头一回看到时起算)
    private static float RaidAge(War war, RaidWarState state) =>
        state.started_at >= 0d ? YearsSince(state.started_at) : WarSituation.WarYears(war);

    // 出兵各部有一支军踏进守方地界了；没有军团的(关了军团)开战就算到了
    private static bool Reached(War war, RaidWarState state)
    {
        if (!CorpsSystem.Enabled) return true;
        foreach (long id in state.members)
        {
            Kingdom member = LiveKingdom(id);
            if (member == null || !war.isAttacker(member)) continue;
            foreach (CorpsData corps in CorpsSystem.Of(member))
                if (!corps.militia && CorpsSystem.Zone(corps)?.city?.kingdom is Kingdom host && war.isDefender(host)) return true;
        }
        return false;
    }

    // 只在外头劫掠、没有别的仗要打(见 FrontSystem.Assign：这样的不为几十人来犯掉头)
    public static bool OnlyRaiding(Kingdom kingdom)
    {
        SteppeState state = kingdom?.data == null ? null : kingdom.GetOrCreate().steppe;
        if (state == null || LiveWar(state.raid_war_id) == null) return false;
        return kingdom.getWars().All(war => war?.data == null || war.hasEnded() ||
                                            war.GetEmpireWarType() == EmpireWarType.劫掠 && war.isAttacker(kingdom));
    }

    private static List<War> RaidWars() =>
        World.world.wars.list.Where(war => war?.data != null && war.isAlive() && !war.hasEnded() &&
                                           war.GetEmpireWarType() == EmpireWarType.劫掠).ToList();

    private static void MonthTick()
    {
        Aftermath();
        SteppeOrderSystem.Monthly();
        foreach (War war in RaidWars())
        {
            RaidWarState state = Ensure(war);
            if (state.reached_at < 0d && Reached(war, state)) state.reached_at = World.world.getCurWorldTime();
            bool arrived = state.reached_at >= 0d;
            if (arrived ? YearsSince(state.reached_at) >= RaidYears : RaidAge(war, state) >= MarchYears)
            {
                LogService.LogInfo($"{LogTag} {war.data.name} {(arrived ? "打满一年退兵" : "两年没走到，作罢")}(洗劫{state.sacked:0.#}/{state.goal:0.#}城)");
                World.world.wars.endWar(war, state.sacked > 0f ? WarWinner.Attackers : WarWinner.Defenders);
                continue;
            }
            MonthlyCourse(war, state);
        }
    }

    // 劫掠之战每月的进展(关隘折损、买和，见应对一节)
    static partial void MonthlyCourse(War war, RaidWarState state);

    #region 洗劫

    // 劫掠之战里攻方破城(CityPatch.FinishedCapture)：洗劫，城不易主；返回是否抢够(调用处随即判攻方胜、罢兵)
    public static bool OnSack(War war, City city, Kingdom raider)
    {
        try
        {
            Kingdom victim = city?.kingdom;
            if (war?.data == null || victim?.data == null) return false;
            RaidWarState state = Ensure(war);
            victim.GetOrCreate().raided_at = World.world.getCurWorldTime();
            if (state.sacked_cities.Contains(city.id)) return state.sacked >= state.goal;
            state.sacked_cities.Add(city.id);
            float factor = SteppeRules.LootFactor(state.defense);
            float moneyFactor = factor, foodFactor = factor, peopleFactor = factor;
            bool held = Steadfast(city);
            if (held)
            {
                moneyFactor *= SteadfastMoney;
                foodFactor *= SteadfastFood;
                peopleFactor *= SteadfastPeople;
            }
            List<(Kingdom member, float share)> shares = Shares(war, state);
            int money = TakeMoney(city, victim, moneyFactor);
            int food = 0;
            float people = 0f;
            if (shares.Count > 0)
            {
                // 抢来的金帛记作贡金(经常收入，见 TreasuryRules.StableIncomeKey)，同岁币一样进养兵预算(CorpsSystem 按年经常收入
                // 定军费)：用户 2026-10-21 选"劫掠所得能养兵"。以前记在外交类目，不算经常收入，抢得再多也养不了兵。
                // 被抢的一方照旧记外交类目(一次性损失，不算经常收支)；劫掠仍只抢不占
                foreach ((Kingdom member, float share) in shares)
                    member.AddMoney(Mathf.FloorToInt(money * share), TreasuryCategory.Tribute);
                food = TakeFood(city, shares, foodFactor);
                people = TakePeople(city, shares, peopleFactor);
            }
            state.loot_money += money;
            state.loot_food += food;
            state.loot_people += Mathf.RoundToInt(people);
            state.sacked += held ? 0.5f : 1f;
            string name = raider?.GetKingdomName() ?? state.leader_name;
            TranslateHelper.LogEventOnly(string.Format(LM.Get(held ? "nomad_raid_sack_held_log" : "nomad_raid_sack_log"), name,
                victim.GetKingdomName(), city.GetCityName(), money, food, Mathf.RoundToInt(people)), raider ?? victim);
            LogService.LogInfo($"{LogTag} {war.data.name}：{name}洗劫{victim.GetKingdomName()}的{city.GetCityName()}" +
                               $"{(held ? "(屯田边城，守住大半)" : "")}，金帛{money} 粮{food} 人口{people:0}，" +
                               $"已抢{state.sacked:0.#}/{state.goal:0.#}城，关隘之固{state.defense:0.00}");
            return state.sacked >= state.goal;
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"{LogTag} 洗劫{city?.data?.name}结算失败: {exception.Message}");
            return true;
        }
    }

    // 出兵各部分战利品的份额：开战时的兵力占比；已退出、亡了的不分
    private static List<(Kingdom member, float share)> Shares(War war, RaidWarState state)
    {
        var alive = new List<(Kingdom, float)>();
        foreach (long id in state.members)
        {
            Kingdom member = LiveKingdom(id);
            if (member == null || !war.isAttacker(member)) continue;
            alive.Add((member, state.troops.TryGetValue(id, out float troops) ? Mathf.Max(1f, troops) : 1f));
        }
        if (alive.Count == 0 && war.main_attacker is Kingdom main && Alive(main)) alive.Add((main, 1f));
        float total = alive.Sum(entry => entry.Item2);
        return alive.Select(entry => (entry.Item1, entry.Item2 / Mathf.Max(1f, total))).ToList();
    }

    // 金帛：都城拿国库、别的城拿城库，只拿现钱(欠债不能当战利品转给胜方)
    private static int TakeMoney(City city, Kingdom victim, float factor)
    {
        bool capital = city.isCapitalCity();
        int amount = Mathf.Max(0, Mathf.FloorToInt((capital ? victim.GetMoney() : city.GetMoney()) * SteppeRules.MoneyShare * factor));
        if (amount <= 0) return 0;
        if (capital) victim.SubMoney(amount, TreasuryCategory.Diplomacy);
        else city.SubMoney(amount, TreasuryCategory.Diplomacy);
        return amount;
    }

    // 攻下一座城，照洗劫的成数掠走金帛、存粮、百姓，粮与人运到 court 的都城；金帛由调用处入账(见 SteppeContest.OnCityTaken)
    internal static (int money, int food, float people) Haul(City city, Kingdom victim, Kingdom court, float factor)
    {
        var shares = new List<(Kingdom member, float share)> { (court, 1f) };
        return (TakeMoney(city, victim, factor), TakeFood(city, shares, factor), TakePeople(city, shares, factor));
    }

    private static List<string> _foodIds;

    private static List<string> FoodIds() =>
        _foodIds ??= AssetManager.resources?.list?.Where(asset => asset != null && asset.food).Select(asset => asset.id).ToList()
                     ?? new List<string>();

    // 各样存粮拿走几成，运到各部都城
    private static int TakeFood(City city, List<(Kingdom member, float share)> shares, float factor)
    {
        int moved = 0;
        foreach (string id in FoodIds())
        {
            int have = city.getResourcesAmount(id);
            int take = Mathf.FloorToInt(have * SteppeRules.FoodShare * factor);
            if (take <= 0) continue;
            foreach ((Kingdom member, float share) in shares)
            {
                City home = member.capital;
                int part = Mathf.FloorToInt(take * share);
                if (home?.data == null || home.isRekt() || part <= 0) continue;
                moved += CityResourceTransferSystem.Move(city, home, id, part);
            }
        }
        return moved;
    }

    // 掳掠背景人口(无小人模式)，迁到各部都城
    private static float TakePeople(City city, List<(Kingdom member, float share)> shares, float factor)
    {
        if (!CityPopulationSystem.AbstractPopulationEnabled) return 0f;
        float take = CityPopulationSystem.CivilianBackground(city) * SteppeRules.PeopleShare * factor;
        if (take < 1f) return 0f;
        float moved = 0f;
        foreach ((Kingdom member, float share) in shares)
        {
            City home = member.capital;
            if (home?.data == null || home.isRekt() || home == city) continue;
            moved += CityPopulationSystem.TransferCivilianBackground(city, home, take * share);
        }
        return moved;
    }

    #endregion

    // 秋季寇边(见 SteppeContest.Foray)：不打成战争，抢这座城的近郊。得手没有由 noted 记怨
    internal static void Foray(Kingdom raider, City city, Action<bool> noted)
    {
        SteppeContestRules rules = SteppeContestRules.Config;
        Kingdom victim = city.kingdom;
        var raiders = new List<Kingdom> { raider };
        float wall = Defense(raiders, victim);
        bool posted = CorpsSystem.Enabled && CorpsSystem.Of(victim).Any(corps => BorderPostSystem.Posted(corps) && corps.border_city_id == city.id);
        float riders = SteppeContest.Riders(raider), guard = SteppeContest.BorderGuard(victim, raiders);
        bool hit = UnityEngine.Random.value < rules.ForayOdds(riders, guard, wall, posted);
        if (hit)
        {
            var shares = new List<(Kingdom member, float share)> { (raider, 1f) };
            float factor = rules.foray_loot * SteppeRules.LootFactor(wall) * (Steadfast(city) ? SteadfastPeople : 1f);
            int money = TakeMoney(city, victim, factor), food = TakeFood(city, shares, factor);
            raider.AddMoney(money, TreasuryCategory.Tribute);
            int people = Mathf.RoundToInt(TakePeople(city, shares, factor));
            TranslateHelper.LogEventOnly(string.Format(LM.Get("steppe_foray_log"), raider.GetKingdomName(), victim.GetKingdomName(), city.GetCityName(), money, food, people), raider);
        }
        else
        {
            if (CorpsSystem.Enabled)
                foreach (CorpsData corps in CorpsSystem.Of(raider).ToList())
                    if (corps.strength > 0f) CorpsSystem.Casualties(corps, corps.strength * rules.foray_loss);
            TranslateHelper.LogEventOnly(string.Format(LM.Get("steppe_foray_failed_log"), raider.GetKingdomName(), victim.GetKingdomName(), city.GetCityName()), raider);
        }
        LogService.LogInfo($"{SteppeContest.LogTag} 寇边：{raider.GetKingdomName()}→{victim.GetKingdomName()}的{city.GetCityName()} {(hit ? "得手" : "无功")}" +
                           $"(骑{riders:0} 守{guard:0} 关隘{wall:0.00}{(posted ? " 边镇" : "")} 压力{State(raider).pressure:0})");
        noted(hit);
    }

    #region 收场

    // 战争收尾(WarPatch.end_war，结算占领之前)：联盟散伙、记史书，盟主威望(见雄主一节)
    public static void OnWarEnded(War war, WarWinner winner)
    {
        if (war?.data == null || war.GetEmpireWarType() != EmpireWarType.劫掠) return;
        try
        {
            RaidWarState state = Ensure(war);
            if (state.settled) return;
            state.settled = true;
            double now = World.world.getCurWorldTime();
            // 得手：买了和、判攻方胜(抢够了，或守方欠饷求和)、议和时抢到过；被打退：判守方胜，或一城没抢到就罢兵
            bool success = state.bought_off > 0 || winner == WarWinner.Attackers || winner != WarWinner.Defenders && state.sacked > 0f;
            var members = state.members.Select(LiveKingdom).Where(member => member != null).ToList();
            foreach (Kingdom member in members)
            {
                SteppeState steppe = State(member);
                if (steppe.raid_war_id == war.data.id) steppe.raid_war_id = -1L;
                steppe.last_raid_at = now;
            }
            Kingdom leader = LiveKingdom(state.leader_id);
            Kingdom target = war.main_defender;
            var involved = members.Concat(new[] { target }).ToList();
            if (state.bought_off == 0)
            {
                string key = success ? "nomad_raid_withdraw_history" : "nomad_raid_repulsed_history";
                Chronicle(string.Format(LM.Get(key), state.leader_name, state.target_name, Mathf.CeilToInt(state.sacked),
                    state.loot_money, state.loot_food, state.loot_people), involved);
            }
            if (state.members.Count > 1)
                Chronicle(string.Format(LM.Get("nomad_raid_disband_history"), state.leader_name), members);
            LogService.LogInfo($"{LogTag} {war.data.name} 收场({winner}{(state.bought_off > 0 ? "，买和" + state.bought_off : "")})：" +
                               $"{(success ? "得手" : "被打退")}，洗劫{state.sacked:0.#}/{state.goal:0.#}城，金帛{state.loot_money}" +
                               $" 粮{state.loot_food} 人口{state.loot_people}，买和金{state.ransom}，出兵{state.members.Count}部");
            AfterRaid(war, state, leader, members, success);
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"{LogTag} {war.data.name} 收场结算失败: {exception.Message}");
        }
    }

    // 盟主威望与成雄主、失败内讧(见雄主一节)
    static partial void AfterRaid(War war, RaidWarState state, Kingdom leader, List<Kingdom> members, bool success);

    #endregion

    #region 单国劫掠诉求(TempFac_劫掠)

    // 有劫掠传统的帝国朝堂提"劫掠"：要今年草原压力够、能出兵，挑一家比自己弱的接壤定居之国；没有返回 null
    public static Kingdom ClaimTarget(Kingdom core) => ClaimTargets(core).FirstOrDefault();

    // 同上，可劫的各家按分从高到低(发起劫掠诉求时选目标用，见 TempFac_劫掠.BuiltinCandidates)；第一家就是朝堂自己会挑的
    public static List<Kingdom> ClaimTargets(Kingdom core)
    {
        if (!IsRealm(core) || !IsRaider(core) || !CanRaid(core)) return new List<Kingdom>();
        SteppeState state = State(core);
        if (state.pressure_at < 0d || YearsSince(state.pressure_at) > 1.5f || state.pressure < SteppeRules.RaidThreshold) return new List<Kingdom>();
        return RankTargets(core, new List<Kingdom> { core }).Select(item => item.target).ToList();
    }

    // 诉求施行：单独劫掠(开战前再查一遍)
    public static void RaidFromClaim(Kingdom core, Kingdom target)
    {
        if (!IsRealm(core) || !CanRaid(core) || !Alive(target) || RaidBlock(core, new List<Kingdom> { core }, target) != null) return;
        Launch(new List<Kingdom> { core }, target, 0d);
    }

    #endregion
}
