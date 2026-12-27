using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Components;

// 一仗、一支军眼下怎么样，用一句话说清：地图短签、悬停提示、军事页共用，三处说法一致
public static class BattleText
{
    public const string AttackHex = "#FFB3A8", DefendHex = "#A8CCFF", EvenHex = "#E8C35A", GoodHex = "#9BD27A", BadHex = "#E8584F";
    // 补给：够、吃紧(同提示里的分法)
    public const float SupplyGood = 0.75f, SupplyCut = 0.3f;
    private const float Ahead = 0.55f;

    public static string Attacker => LM.Get("corps_tip_attacker");
    public static string Defender => LM.Get("corps_tip_defender");

    // 1 攻方占优、-1 守方占优、0 相持
    public static int Leader(FrontSystem.BattleView battle) => battle.ratio >= Ahead ? 1 : battle.ratio <= 1f - Ahead ? -1 : 0;

    public static string Hex(int leader) => leader > 0 ? AttackHex : leader < 0 ? DefendHex : EvenHex;

    public static string State(FrontSystem.BattleView battle) => LM.Get(
        battle.invest ? "battle_state_invest" : battle.storm ? "battle_state_storm" : battle.relief ? "battle_state_relief"
        : battle.defend_corps == 0 && battle.shut_men >= 1f ? "battle_state_shut" : battle.defend_corps == 0 ? battle.household >= 1f ? "battle_state_household" : "battle_state_open"
        : Leader(battle) switch { > 0 => "battle_state_attacker", < 0 => "battle_state_defender", _ => "battle_state_even" });

    public static string StateHex(FrontSystem.BattleView battle) => battle.invest || battle.storm || battle.defend_corps == 0 ? AttackHex : Hex(Leader(battle));

    public static string Name(FrontSystem.BattleView battle, City city) =>
        string.Format(LM.Get(battle.landing ? "corps_battle_name_landing" : "corps_battle_name"), city.GetCityName());

    // 占上风的一边凭什么(相持的各说一条)；说不出来的为空
    public static List<string> Reasons(FrontSystem.BattleView battle, int count)
    {
        if (battle.account == null) return new List<string>();
        string Say(BattleAccount.Factor factor, bool attacking) => FrontSystem.ReasonText(factor, attacking ? Attacker : Defender, attacking ? Defender : Attacker);
        int leader = Leader(battle);
        if (leader != 0) return battle.account.Reasons(leader > 0, count).Select(factor => Say(factor, leader > 0)).ToList();
        return battle.account.Reasons(true, 1).Select(factor => Say(factor, true))
            .Concat(battle.account.Reasons(false, 1).Select(factor => Say(factor, false))).Take(count).ToList();
    }

    // 城中粮：还够几个月、断了几个月；没到城下或没有存粮账的为空
    public static string CityFood(FrontSystem.BattleView battle, City city)
    {
        CityPopulationData data = battle.city_food < 0f ? null : CityPopulationSystem.Get(city);
        if (data == null) return null;
        return data.siege_famine_months > 0 ? string.Format(LM.Get("battle_city_starving"), data.siege_famine_months)
            : string.Format(LM.Get("battle_city_food"), Mathf.Max(1, Mathf.CeilToInt(battle.city_food)));
    }

    // 接战正面：两边各有几成人上了阵；都全上了的为空
    public static string Front(FrontSystem.BattleView battle) => battle.attack_front >= 0.995f && battle.defend_front >= 0.995f ? null
        : string.Format(LM.Get("corps_tip_versus"), Percent(battle.attack_front) + "%", Percent(battle.defend_front) + "%");

    // 城墙还剩几成；没到城下的为空
    public static string Wall(FrontSystem.BattleView battle) => battle.wall_left < 0f ? null : Percent(battle.wall_left) + "%";

    // 退守城里、这个月没打到的兵
    public static string Shut(FrontSystem.BattleView battle) => battle.shut_men < 1f ? null : CorpsSystem.ShortStrength(battle.shut_men);

    // 上墙守城的城主私兵
    public static string Household(FrontSystem.BattleView battle) => battle.household < 1f ? null : CorpsSystem.ShortStrength(battle.household);

    // 整句：谁占优、因为什么
    public static string Headline(FrontSystem.BattleView battle, City city)
    {
        string state = State(battle).ColorString(StateHex(battle));
        string why = battle.invest && battle.storm_ratio >= 0f ? string.Format(LM.Get("battle_say_invest"), Percent(battle.storm_ratio))
            : string.Join(LM.Get("punct_comma"), Reasons(battle, 2));
        return why.Length == 0 ? state : state + LM.Get("punct_colon") + why;
    }

    // 照此打下去：哪一边先撑不住，或至多几个月按战况判；没在会战的为空
    public static string Outlook(FrontSystem.BattleView battle, out string hex)
    {
        hex = EvenHex;
        if (battle.months <= 0) return null;
        int attack = battle.attack_break > 0 ? battle.attack_break : int.MaxValue, defend = battle.defend_break > 0 ? battle.defend_break : int.MaxValue;
        int judge = Mathf.Max(1, BattleRules.Config.max_months - battle.months), first = Mathf.Min(attack, defend);
        if (first > judge || attack == defend) return string.Format(LM.Get("battle_outlook_judge"), judge);
        hex = attack < defend ? DefendHex : AttackHex;
        return string.Format(LM.Get("battle_outlook_break"), attack < defend ? Attacker : Defender, first);
    }

    public static int Percent(float share) => Mathf.RoundToInt(share * 100f);

    // 提示框里的长条：竖线一格一格拼，share 归左边
    public static string Bar(float share, int cells, string left, string right)
    {
        int fill = Mathf.Clamp(Mathf.RoundToInt(share * cells), share > 0f ? 1 : 0, share < 1f ? cells - 1 : cells);
        return new string('|', fill).ColorString(left) + new string('|', cells - fill).ColorString(right);
    }

    // 战力增减：1.22 写 +22%
    public static string Change(float factor)
    {
        int percent = Mathf.RoundToInt((factor - 1f) * 100f);
        return (percent >= 0 ? "+" : "") + percent + "%";
    }

    public static string SupplyHex(float supply) => supply >= SupplyGood ? GoodHex : supply >= SupplyCut ? EvenHex : BadHex;

    // 这支军正在做什么、有什么难处
    public static string Situation(CorpsData corps)
    {
        City city = corps.sector_city_id >= 0 ? World.world.cities.get(corps.sector_city_id) : null;
        string place = city?.data != null && !city.isRekt() ? city.GetCityName() : null;
        int eta = corps.task == "reserve" ? -1 : CorpsSystem.EtaMonths(corps);
        string doing = corps.task == "retreat" ? LM.Get("corps_say_retreat")
            : corps.task == CorpsSystem.Homeward ? LM.Get("corps_say_homeward")
            : place == null || corps.task == "reserve" ? LM.Get("corps_say_reserve")
            : corps.embarked ? string.Format(LM.Get("corps_say_sea"), place)
            : eta > 0 && !FrontSystem.EngagedLastMonth(corps) ? string.Format(LM.Get("corps_say_march"), place, eta)
            : string.Format(LM.Get(corps.task == "defend" ? "corps_say_defend" : corps.task == "attack" ? "corps_say_attack" : "corps_say_go"), place);
        string trouble = corps.pocket_months > 0 ? "corps_say_pocket"
            : corps.embarked ? null
            : corps.supply <= 0f ? "corps_say_cut"
            : corps.org < FrontSystem.ReadyOrg ? "corps_say_org"
            : corps.supply < SupplyGood ? "corps_say_supply" : null;
        return trouble == null ? doing : doing + LM.Get("punct_comma") + LM.Get(trouble).ColorString(BadHex);
    }

    // 粮从哪座城运来、断在哪里；就在自己城里、在船上的为空
    public static string Route(LogisticsSystem.SupplyRoute route)
    {
        if (route == null) return null;
        string from = route.Source != null ? route.Source.GetCityName() : LM.Get("corps_route_sea");
        if (route.CutAt < 0) return string.Format(LM.Get("corps_route_from"), from);
        City at = route.Zones[route.CutAt].city;
        return string.Format(LM.Get("corps_route_cut"), from, at?.data != null && !at.isRekt() ? at.GetCityName() : LM.Get("corps_route_wild"));
    }
}
