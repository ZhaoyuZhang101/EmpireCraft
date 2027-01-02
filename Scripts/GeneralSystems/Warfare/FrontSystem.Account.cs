using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 一仗打成这样是因为什么(界面、战报用，见 BattleAccount)。这里只读各军的数、照 ResolveCity 的系数分项记账，不改结算
public static partial class FrontSystem
{
    // 一场仗留近几个月的折损
    private const int HistoryMonths = 6;
    // 城里的粮还够几个月(见 Invests)
    private static float _cityFood = -1f;

    private static BattleAccount AccountOf(List<(Kingdom kingdom, CorpsData corps)> attackers, List<(Kingdom kingdom, CorpsData corps)> holders, float militia,
        bool breach, bool landing, bool walled, bool vanguard, float wall, float ground, string field, float attackFront, float holdFront, float fort, float famine, float attackPlan, float holdPlan, float attack, float defend)
    {
        // 按兵力取平均；没有军的一边(只有团练)按 1
        float Mean(List<(Kingdom kingdom, CorpsData corps)> side, Func<(Kingdom kingdom, CorpsData corps), float> factor)
        {
            float men = 0f, sum = 0f;
            foreach (var entry in side)
            {
                float weight = Mathf.Max(0.01f, entry.corps.strength);
                men += weight;
                sum += weight * factor(entry);
            }
            return men <= 0f ? 1f : sum / men;
        }
        float Men(List<(Kingdom kingdom, CorpsData corps)> side) => side.Sum(entry => entry.corps.strength * PalaceArmySystem.RealShare(entry.corps));
        var account = new BattleAccount();
        void Both(BattleAccount.Factor factor, Func<(Kingdom kingdom, CorpsData corps), float> value) => account.Note(factor, Mean(attackers, value), Mean(holders, value));
        account.Note(BattleAccount.Factor.Men, Men(attackers), Men(holders) + militia);
        Both(BattleAccount.Factor.Org, entry => 0.25f + 0.75f * Mathf.Clamp01(entry.corps.org / 100f));
        Both(BattleAccount.Factor.Veteran, entry => CorpsVeterancy.CombatFactor(entry.corps));
        Both(BattleAccount.Factor.Drill, entry => RegularArmy.CombatFactor(entry.corps));
        Both(BattleAccount.Factor.Might, entry => CorpsSystem.MightFactor(entry.corps));
        Both(BattleAccount.Factor.Arm, entry => Firepower(entry.kingdom, entry.corps));
        Both(BattleAccount.Factor.General, entry => GeneralFactor(entry.corps));
        Both(BattleAccount.Factor.Supply, entry => LogisticsSystem.AttackFactor(entry.corps));
        account.Note(BattleAccount.Factor.Tactics, Mean(attackers, entry => CorpsTactics.Power(entry.corps, true)), Mean(holders, entry => CorpsTactics.Power(entry.corps, false)));
        account.Note(BattleAccount.Factor.Stratagem, attackPlan, holdPlan);
        account.Note(BattleAccount.Factor.Terrain, ground, 1f);
        Both(BattleAccount.Factor.Match, entry => MatchFactor(entry.corps, field));
        Dictionary<string, float> attackKinds = MakeUp(attackers), holdKinds = MakeUp(holders);
        float attackMix = TroopRules.Config.Mix(attackKinds), holdMix = TroopRules.Config.Mix(holdKinds);
        account.Note(BattleAccount.Factor.Mix, Mean(attackers, entry => PairFactor(entry.corps, attackMix, holdKinds)), Mean(holders, entry => PairFactor(entry.corps, holdMix, attackKinds)));
        account.Note(BattleAccount.Factor.Front, attackFront, holdFront);
        if (walled) account.Note(BattleAccount.Factor.Wall, WallAttackFactor(breach) * (vanguard ? VanguardWall : 1f), 1f);
        if (landing) account.Note(BattleAccount.Factor.Landing, LandingAttack, 1f);
        if (holders.Count > 0)
            account.Note(BattleAccount.Factor.Dug, 1f, Mean(holders, entry => breach
                ? BreachedDefenderBonus + Entrench(entry.kingdom, entry.corps) * BreachedEntrench : DefenderBonus + Entrench(entry.kingdom, entry.corps)));
        account.Note(BattleAccount.Factor.Fort, 1f, fort);
        account.Note(BattleAccount.Factor.Famine, 1f, famine);
        account.Note(BattleAccount.Factor.CityWall, 1f, wall);
        return account.Close(attack, defend) ? account : null;
    }

    private static int MonthsLeft(List<(Kingdom kingdom, CorpsData corps)> side, List<float> before) =>
        BattleAccount.MonthsLeft(side.Select((entry, i) => (before[i], entry.corps.org)), RetreatOrg);

    // 接着上个月的往下记；换了攻方、另开一场的从头记
    private static List<BattleMonth> HistoryOf(City city, Kingdom attacker, int months, BattleMonth month)
    {
        var history = new List<BattleMonth>();
        if (months != 1 && Battles.TryGetValue(city.id, out BattleView last) && last.history != null && last.attacker_id == attacker.id)
            history.AddRange(last.history.Skip(Math.Max(0, last.history.Count - HistoryMonths + 1)));
        history.Add(month);
        return history;
    }

    // 「攻方兵多」一类的短语：strong 占便宜的一边、weak 吃亏的一边怎么称呼
    public static string ReasonText(BattleAccount.Factor factor, string strong, string weak) =>
        string.Format(LM.Get("battle_why_" + factor.ToString().ToLowerInvariant()), strong, weak);

    public static string FactorName(BattleAccount.Factor factor) => LM.Get("battle_factor_" + factor.ToString().ToLowerInvariant());

    // 战报后半句：赢在哪里、两边折了多少
    private static string WonBecause(BattleAccount account, bool attackersWon, Kingdom winner, Kingdom loser, float lostWinner, float lostLoser)
    {
        string strong = winner.GetKingdomName(), weak = loser.GetKingdomName();
        List<BattleAccount.Factor> reasons = account?.Reasons(attackersWon, 2);
        string why = reasons == null || reasons.Count == 0 ? "" : string.Format(LM.Get("corps_log_battle_why"),
            string.Join(LM.Get("punct_comma"), reasons.Select(reason => ReasonText(reason, strong, weak))));
        return why + string.Format(LM.Get("corps_log_battle_losses"), strong, CorpsSystem.ShortStrength(lostWinner), weak, CorpsSystem.ShortStrength(lostLoser));
    }

    // 真打起来的战力：人数乘组织度、老兵、军械、统领、补给(地形、据守、国策等看在哪打，不算在内)
    public static float RealPower(Kingdom kingdom, CorpsData corps) =>
        Effective(corps) * Firepower(kingdom, corps) * GeneralFactor(corps) * LogisticsSystem.AttackFactor(corps);

    public static float GeneralBonus(CorpsData corps) => GeneralFactor(corps);

    // 围城围得多紧(0~1，见 SiegeTightness)：地图上围城的圈缺口多大
    public static float SiegeGrip(City city) => city?.data == null || city.kingdom == null ? 0f : Mathf.Clamp01(SiegeTightness(city));
}
