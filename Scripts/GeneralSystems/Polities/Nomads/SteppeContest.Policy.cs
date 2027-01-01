using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 中原应对草原(每年逐对看，见 FrontierRelations.Scan)：边警够响，几年拿一回主意，四条路按强弱挑——
//   · 和亲岁币：嫁宗室女、每年给岁赐(见 FrontierRelations.Heqin)；
//   · 开互市：十年为期(见 NomadRaidSystem.MarketTreaty)；
//   · 出塞：打到称臣为止，施行了羁縻的收作内附(见 WarGoalSystem)；
//   · 扶一部打一部：给钱，让挨着它的另一部去争草场。
// 草原拿着好处压力就降(Favor)；对方衰了、自己又饿了，照样背约南下(BreakPact)。
public static partial class SteppeContest
{
    private const int Heqin = 0, Market = 1, Campaign = 2, Divide = 3;
    // 甥舅：可汗与对方君主几代以内有血亲
    private const int KinSteps = 6;

    private static bool Raided(Kingdom core) => YearsSince(core.GetOrCreate().raided_at) < 10f;

    // 返回这一对归不归这里管
    public static bool Respond(Empire empire, Kingdom khan)
    {
        Kingdom core = empire?.CoreKingdom;
        if (!Alive(core) || !Alive(khan) || !NomadSouth.Settled(empire) || !core.HasRulerPerson() || !khan.HasRulerPerson()) return false;
        Subsidize(empire, khan);
        if (!Steppe(khan)) return false;
        // 正冲着它集结的，别又派人去和亲，把自己的仗搅黄
        if (core.isInWarWith(khan) || khan.GetTakenAllianceEmpire() == empire || WarMuster.Against(core, khan)) return true;
        SteppeState state = NomadRaidSystem.State(khan);
        // 各家各算各的，唐拿过主意不耽误宋
        if (state.policy_times != null && state.policy_times.TryGetValue(core.id, out double last) && YearsSince(last) < Rules.policy_years) return true;
        float heat = HeatOf(khan, core), riders = Riders(khan);
        bool raided = Raided(core);
        float power = riders / UnityEngine.Mathf.Max(1f, empire.kingdoms_list.Where(Alive).Sum(Troops));
        float alarm = Rules.Alarm(NomadRaidSystem.Menace(khan), heat, raided, power);
        if (UnityEngine.Random.value >= Rules.PolicyChance(alarm)) return true;
        int funds = StateSettlementSystem.DiscretionaryFunds(core);
        bool monarchy = RegimeManager.IsMonarchy(core.GetRegime()?.type) && !RepublicSystem.IsRepublic(empire);
        bool heqin = monarchy && !khan.HasGivenAlliance() && !DiplomacyLaws.MarriageBlocked && !DiplomacyLaws.PactBlocked && funds > 0;
        bool market = !DiplomacyLaws.PactBlocked && !NomadRaidSystem.MarketTreaty(core, khan);
        // 开国、雄才之主不等寇边，主动出塞
        bool hero = RulerTraitSystem.FounderReigns(core);
        string blocked = !Rules.CanCampaign(power, empire.Legitimacy, heat, raided || hero) ? $"兵力正统积怨({power:0.00}/{empire.Legitimacy:0}/{heat:0.0})"
            : DynasticCycleSystem.InCrisis(empire) ? "末世" : funds <= 0 ? "国库空" : WarSituation.TooBusyForWar(core) ? "战事多"
            : !FeudalConquestService.HasTributeInstitution(empire) ? "没有朝贡制度" : !WarGate.CanDeclare(core, khan) ? "开不了战"
            : !WarReach.Reachable(core, khan) ? "够不着" : null;
        bool campaign = blocked == null;
        Kingdom rival = funds > 0 ? Rival(khan, riders) : null;
        float[] weights = Rules.Weights(alarm, power, NomadSouth.EmpireGap(empire), heqin, market, campaign, rival != null,
            hero);
        int pick = SteppeContestRules.Pick(weights, UnityEngine.Random.value);
        if (pick < 0) return true;
        LogService.LogInfo($"{LogTag} {empire.GetEmpireName()} 应对 {khan.GetKingdomName()}：{new[] { "和亲岁币", "互市", "出塞", "扶一部打一部" }[pick]}" +
                           $"(边警{alarm:0.00} 骑兵比{power:0.00} 积怨{heat:0.0} 分{string.Join("/", weights.Select(weight => weight.ToString("0.0")))}{(blocked == null ? "" : " 不出塞：" + blocked)})");
        switch (pick)
        {
            case Heqin:
                FrontierRelations.MakeHeqin(empire, khan);
                Decided(state, core);
                return true;
            case Market:
                NomadRaidSystem.OpenMarket(state, core.id);
                Decided(state, core);
                Chronicle(string.Format(LM.Get("steppe_market_history"), empire.GetEmpireName(), khan.GetKingdomName()), core, khan);
                return true;
            case Campaign:
                // 受理了只是开始集结，真开战才算拿过主意、写史(见 OnWarStarted)；作罢了来年再议
                state.policy_pending = core.id;
                if (!WarMuster.Declare(core, khan, EmpireWarType.迫使朝贡, announce: false)) state.policy_pending = -1L;
                return true;
            default:
                int cost = (int)(funds * Rules.divide_cost);
                string names = empire.GetEmpireName(), victim = khan.GetKingdomName();
                if (!SteppeOrderSystem.Incite(rival, khan)) return true;
                Decided(state, core);
                if (cost > 0)
                {
                    core.SubMoney(cost, TreasuryCategory.Tribute);
                    rival.AddMoney(cost, TreasuryCategory.Tribute);
                }
                Chronicle(string.Format(LM.Get("steppe_divide_history"), names, rival.GetKingdomName(), victim), core, rival);
                return true;
        }
    }

    // 办成了才记：core 几年内不再对这一部拿主意
    private static void Decided(SteppeState state, Kingdom core)
    {
        state.policy_times ??= new Dictionary<long, double>();
        foreach (long id in state.policy_times.Where(entry => YearsSince(entry.Value) >= Rules.policy_years).Select(entry => entry.Key).ToList()) state.policy_times.Remove(id);
        state.policy_times[core.id] = World.world.getCurWorldTime();
    }

    // 定了策的仗真开打(当场开战、集结完的都走这里，见 WarMuster.Start)
    public static void OnWarStarted(Kingdom attacker, Kingdom target, War war, EmpireWarType type)
    {
        if (type == EmpireWarType.游牧扩张)
        {
            war.GetOrCreate().steppe_aim = target.IsInEmpire() || NomadSouth.Ripe(target) ? AimOccupy : AimSubmit;
            NomadCampaign.OnWarStarted(attacker, target);
            return;
        }
        SteppeState state = type == EmpireWarType.迫使朝贡 ? target.GetOrCreate().steppe : null;
        if (state == null || state.policy_pending != attacker.id) return;
        state.policy_pending = -1L;
        Decided(state, attacker);
        Chronicle(string.Format(LM.Get("steppe_campaign_history"), target.GetKingdomName(), Name(attacker)), attacker, target);
    }

    // 挨着它、打得过它几成、挑得起一场的另一部
    private static Kingdom Rival(Kingdom khan, float riders)
    {
        Kingdom best = null;
        float most = riders * Rules.divide_power;
        foreach (City city in khan.cities)
            foreach (Kingdom next in city?.neighbours_kingdoms ?? new HashSet<Kingdom>())
            {
                if (next == best || !SteppeOrderSystem.Incitable(next, khan)) continue;
                float theirs = Riders(next);
                if (theirs < most) continue;
                best = next;
                most = theirs;
            }
        return best;
    }

    // 岁赐：岁币按受方户数算，部小就没几个钱；中原另按自己的家底添一份
    private static void Subsidize(Empire empire, Kingdom khan)
    {
        if (khan.GetGivenAllianceEmpire() != empire || !TreasurySystem.Enabled(khan)) return;
        int gift = Rules.Subsidy(StateSettlementSystem.DiscretionaryFunds(empire.CoreKingdom),
            empire.kingdoms_list.Where(Alive).Sum(CityPopulationSystem.Households));
        if (gift <= 0) return;
        empire.CoreKingdom.SubMoney(gift, TreasuryCategory.Tribute);
        khan.AddMoney(gift, TreasuryCategory.Tribute);
    }

    // 得着的好处降几分草原压力(见 NomadRaidSystem.Assess)
    public static float Favor(Kingdom nomad, SteppeState state)
    {
        Kingdom payer = nomad.GetGivenAllianceEmpire()?.CoreKingdom, lord = nomad.GetTakenAllianceEmpire()?.CoreKingdom;
        Kingdom partner = payer ?? lord;
        return Rules.Favor(payer != null, YearsSince(state.market_at) < 2f, SteppeOrderSystem.Gifted(state),
            partner != null && (Kin(nomad, partner) || HostageSystem.Binds(nomad)));
    }

    // 甥舅之国：可汗是对方皇家的外孙、外甥
    public static bool Kin(Kingdom nomad, Kingdom settled)
    {
        int steps = RoyalMarriageSystem.BloodDistance(nomad.RulerPerson().Identity, settled.RulerPerson().Identity, KinSteps);
        return steps > 0;
    }

    // 背约：拿着岁币，对方衰了或自己饿了
    private static void BreakPact(Kingdom nomad, SteppeState state)
    {
        Empire payer = nomad.GetGivenAllianceEmpire();
        if (!Alive(payer?.CoreKingdom) || NomadRaidSystem.IsNomad(payer.CoreKingdom) || !Steppe(nomad)) return;
        bool kin = Kin(nomad, payer.CoreKingdom);
        float gap = NomadSouth.GapOf(payer.CoreKingdom);
        if (UnityEngine.Random.value >= Rules.BreakChance(gap, state.pressure >= SteppeRules.RaidThreshold, kin)) return;
        nomad.RemoveGivenAlliance();
        // 自己背的约，不算对方停付
        state.tribute_payer_id = -1L;
        RoyalMarriageSystem.Dissolve(nomad, payer.CoreKingdom);
        Chronicle(string.Format(LM.Get("steppe_pact_broken_history"), nomad.GetKingdomName(), payer.GetEmpireName()), nomad, payer.CoreKingdom);
        LogService.LogInfo($"{LogTag} 背约：{nomad.GetKingdomName()} 弃了 {payer.GetEmpireName()} 的岁币(有隙{gap:0.00} 压力{state.pressure:0}{(kin ? " 甥舅" : "")})");
    }
}
