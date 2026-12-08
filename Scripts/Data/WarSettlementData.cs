using System.Collections.Generic;

namespace EmpireCraft.Scripts.Data;

// 战后结算(见 WarSettlement)：分出胜负后挂在战败国名下，和约生效就摘掉；随存档走
public sealed class SettlementVictor
{
    public long kingdom_id = -1L;
    // 战功，及其来历(占领、破城、歼敌、会战)
    public int merit, occupation, cities, kills, battles;
}

// 停火那一刻谁占着战败国哪座城几成地块(战争一结束占领就清了，结算按这一刻的算)
public sealed class SettlementHold
{
    public long city_id = -1L, kingdom_id = -1L;
    public float share;
}

// 一项所求：谁要、要什么、花多少点
public sealed class SettlementClaim
{
    public long buyer_id = -1L;
    // PeaceTermKind
    public int kind;
    public long city_id = -1L;
    public int tier = 1;
    public string resource;
    public int price;
    // goal = 开战目标里的主项(战功不够也给，花光为止)；added = 神力加的
    public bool goal, added;
}

public sealed class WarSettlementData
{
    public long war_id = -1L;
    public string war_name = "";
    public double started_at;
    public long loser_id = -1L, lead_id = -1L, main_city_id = -1L;
    public bool attackers_won;
    // 0 报所求、1 已裁定(等和约生效)
    public int stage;
    // 开战目标(WarGoal)
    public int goal;
    // 战败国停火时的全境点数、失点几成；deep = 许割都城、过半城池(失点过半请降的，或开战目标就是吞并)
    public int loser_realm;
    public float lost_share;
    public bool deep, unification;
    public List<SettlementVictor> victors = new List<SettlementVictor>();
    public List<SettlementHold> holds = new List<SettlementHold>();
    public List<SettlementClaim> claims = new List<SettlementClaim>();
    // 裁定时写下的话(谁和谁撞了、归谁)
    public List<string> rulings = new List<string>();
    // 开战目标里的城(主战胜国求它们不看远近：仗就是为它们打的)
    public List<long> goal_cities = new List<long>();
}

// 这场仗里易过手的城(见 WarMerit)：现在在谁手里、原来是谁的、当时值多少点
public sealed class MeritCity
{
    public long city_id = -1L, taker_id = -1L, from_id = -1L;
    public int points;
}
