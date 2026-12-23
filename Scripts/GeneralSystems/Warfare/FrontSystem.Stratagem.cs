using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 名将用计(用户 2026-12-24)：统领武略够高，开打时按地形、兵力、对面虚实挑一计——诱敌、断粮道、背水、夜袭。
// 成算看两边统领武略之差，对面也是良将就容易被识破；识破了自己吃亏。成了战力大涨、对面阵脚大乱，兵少也能赢。
// 一位统领用过一回要歇几个月。手令里指了打法的军照手令，不另用计(见 CorpsTactics)。数值在 GeneralshipRules.json
public static partial class FrontSystem
{
    private sealed class Stratagem
    {
        public string Key;
        public GeneralshipRules.Plan Plan;
        public PersonView General;
        public Kingdom Kingdom;
        public float Chance, Depth;
        public bool Won;

        public float Power => Won ? GeneralshipRules.Scale(Plan.power, Depth) : Plan.fail;
        public float FoePower => Won ? GeneralshipRules.Scale(Plan.foe_power, Depth) : 1f;
        public float FoeOrg => Won ? Plan.foe_org * Depth : 0f;
        public float FoeLoss => Won ? GeneralshipRules.Scale(Plan.foe_loss, Depth) : 1f;
        public float OwnLoss => Won ? Plan.own_loss : Plan.fail_loss;
        public float Hope => GeneralshipRules.Hope(Plan, Chance, Depth);
    }

    // 统领 → 上回用计的时刻
    private static readonly Dictionary<long, double> PlanRest = new();

    // 这一边武略最高的统领，连同他在哪一国
    private static (PersonView person, Kingdom kingdom, CorpsData corps, int warfare) Brain(List<(Kingdom kingdom, CorpsData corps)> side)
    {
        (PersonView person, Kingdom kingdom, CorpsData corps, int warfare) best = (default, null, null, 0);
        foreach (var entry in side)
        {
            void Consider(PersonView person)
            {
                if (!person.Alive || person.Id <= 0) return;
                int warfare = person.Stat("warfare");
                if (best.corps == null || warfare > best.warfare) best = (person, entry.kingdom, entry.corps, warfare);
            }
            Consider(CorpsSystem.GeneralView(entry.corps));
            Consider(HostCommand.Marshal(HostCommand.Of(entry.corps)));
        }
        return best;
    }

    // 这一边有没有计可用(还没用)
    private static Stratagem Scheme(City city, List<(Kingdom kingdom, CorpsData corps)> side, List<(Kingdom kingdom, CorpsData corps)> foes, bool attacking,
        string terrain, bool walls)
    {
        GeneralshipRules rules = GeneralshipRules.Config;
        if (!rules.use_stratagem || side.Count == 0 || foes.Count == 0) return null;
        var brain = Brain(side);
        if (brain.corps == null || brain.warfare < rules.plan_warfare || CorpsDirectOrders.Has(brain.corps)) return null;
        double now = World.world.getCurWorldTime();
        if (PlanRest.TryGetValue(brain.person.Id, out double last) && now >= last && Date.getMonthsSince(last) < rules.plan_rest) return null;
        int foeWarfare = Brain(foes).warfare;
        float men = side.Sum(entry => entry.corps.strength), foeMen = foes.Sum(entry => entry.corps.strength);
        float foeSupply = foeMen <= 0f ? 1f : foes.Sum(entry => entry.corps.strength * entry.corps.supply) / foeMen;
        // 守方对着的攻方就是深入在外的
        string key = rules.Pick(attacking, !attacking, foeSupply, men, foeMen, brain.warfare, foeWarfare, terrain, walls);
        if (key == null) return null;
        GeneralshipRules.Plan plan = rules.plans[key];
        return new Stratagem
        {
            Key = key, Plan = plan, General = brain.person, Kingdom = brain.kingdom,
            Chance = rules.Chance(plan, brain.warfare, foeWarfare, terrain), Depth = rules.Depth(brain.warfare, foeWarfare)
        };
    }

    // 真用出来：定成败、断粮、写战报
    private static void Play(Stratagem plan, City city, List<(Kingdom kingdom, CorpsData corps)> foes, Kingdom foe)
    {
        if (plan == null) return;
        if (PlanRest.Count > 4096) PlanRest.Clear();
        PlanRest[plan.General.Id] = World.world.getCurWorldTime();
        plan.Won = UnityEngine.Random.value < plan.Chance;
        if (plan.Won) PlansWon++;
        else PlansLost++;
        if (plan.Won && plan.Plan.foe_supply > 0f)
            foreach (var entry in foes) entry.corps.supply = Mathf.Max(0.05f, entry.corps.supply - plan.Plan.foe_supply * plan.Depth);
        string text = string.Format(LM.Get($"stratagem_{plan.Key}_{(plan.Won ? "won" : "lost")}"), plan.General.Name, city.GetCityName(), foe.GetKingdomName());
        Log(plan.Kingdom, text);
        Log(foe, text);
        if (!plan.Won) return;
        WarChronicle.Record(plan.Kingdom, foe, WarChronicle.Commander, text);
        plan.General.Note(text, "battle", major: FamousTalentSystem.IsFamous(plan.General));
    }
}
