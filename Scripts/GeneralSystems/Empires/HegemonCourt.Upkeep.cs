using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 霸府时局里朝廷靠什么维持(用户 2026-12-18 "如果中央完全没有领土那中央怎么维持")：
//   · 名分：还有一镇奉它的正朔就不算亡国，没城也在(见 HegemonCourt.Lodging)。诸镇都没了、受禅、被别家去了帝号才亡；
//   · 钱粮：诸镇供奉，从各镇的赋税里拨(见 TreasurySystem.TaxShares)。挟制天子的那一方供养天子，一定出；别镇出不出一年定一回，
//     看权臣的权威与天子的威望哪个高、与当权者的交情、受没受过封。正与当权者交战的不出；
//   · 出的镇过半，天子威望年年涨；稀稀拉拉的就跌
public static partial class HegemonCourt
{
    // 这一镇的赋税拿出几成供奉朝廷(百分数)；不在时局里为 0
    public static int TributePercent(Kingdom kingdom) => IsLord(kingdom) ? kingdom.GetOrCreate().hegemon_tribute : 0;

    // 供奉的几镇、一共几镇
    public static (int paying, int lords) Tribute(Empire empire)
    {
        int paying = 0, lords = 0;
        if (Active(empire))
            foreach (Kingdom lord in Lords(empire))
            {
                lords++;
                if (TributePercent(lord) > 0) paying++;
            }
        return (paying, lords);
    }

    // 一镇对另一镇、对朝廷亲不亲附。原版的好感在这里分不出高下：同朝 +100、受封 +100，十几镇彼此永远"交好"，
    // 一篡位没人反对。这里去掉这两份名分，看权威、强弱、受没受过封和各家本来的亲疏(见 HegemonRules.Regard)
    private static bool Friendly(Kingdom lord, Kingdom toward) => Regard(lord, toward) >= 0f;

    private static float Regard(Kingdom lord, Kingdom toward)
    {
        if (!Alive(lord) || !Alive(toward)) return 0f;
        if (lord == toward) return 100f;
        Empire empire = toward.GetEmpire();
        bool court = empire != null && empire.CoreKingdom == toward, holder = IsHolder(toward);
        // 对朝廷不算恩怨：原版里成员对中央的好感跟着正统走，时局里早跌到底了
        float ties = 0f;
        if (!court && World.world.diplomacy.getOpinion(lord, toward) is { } opinion)
        {
            ties = opinion.total;
            foreach (var part in opinion.results)
                if (part.Key?.id is "opinion_in_same_empire" or "opinion_just_enfeoff") ties -= part.Value;
        }
        float weight = court ? empire.data.hegemon_throne : holder ? empire.data.hegemon_authority : 50f;
        double ratio = holder ? lord.GetNationalPower() / Math.Max(1d, Power(Bloc(empire, toward))) : 0.5d;
        return Rules.Regard(ties, weight, ratio, RankOf(lord) >= HegemonRules.StageDuke, Temper(lord.RulerPerson().Id, toward.RulerPerson().Id));
    }

    // 两人之间本来的亲疏，同两个人总是一样
    private static float Temper(long mine, long theirs)
    {
        unchecked
        {
            ulong mixed = ((ulong)mine * 11400714819323198485UL) ^ ((ulong)theirs * 14029467366897019727UL);
            mixed = (mixed ^ (mixed >> 29)) * 1609587929392839161UL;
            return (mixed >> 44) / (float)(1 << 20);
        }
    }

    // 定这一年谁供奉
    private static void Provision(Empire empire, Kingdom holder)
    {
        Kingdom host = holder ?? empire.CoreKingdom;
        float prestige = Math.Max(0f, holder == null ? empire.data.hegemon_throne : Math.Max(empire.data.hegemon_authority, empire.data.hegemon_throne));
        foreach (var (seat, bloc, _) in Blocs(empire))
        {
            bool keeper = holder != null && bloc.Contains(holder);
            int share = keeper ? Rules.tribute_holder
                : !bloc.Any(member => member.isInWarWith(host)) && UnityEngine.Random.value <
                  Rules.TributeChance(prestige, Friendly(seat, host), RankOf(seat) >= HegemonRules.StageDuke) ? Rules.tribute_lord : 0;
            foreach (Kingdom member in bloc) member.GetOrCreate().hegemon_tribute = share;
        }
        var (paying, lords) = Tribute(empire);
        LogService.LogInfo($"{Tag} {empire.GetEmpireFullName()} 供奉 {paying}/{lords} 镇，国库 {empire.CurrentMoney}，朝廷 {empire.CoreKingdom.cities.Count} 城");
    }

    // 国家窗口、权臣标记："诸镇供奉 3 / 7"
    public static string TributeText(Empire empire)
    {
        var (paying, lords) = Tribute(empire);
        return Text("hegemon_status_tribute", paying, lords);
    }

    private static float TributeThrone(Empire empire)
    {
        var (paying, lords) = Tribute(empire);
        return Rules.TributeThrone(paying, lords);
    }
}
