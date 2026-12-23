using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.AI.KingdomAI;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 受封国公、王的镇自立朝堂(用户 2026-12-23 "霸府阶段封国公的都可以这么做""为什么不能立帝国实体，可以改")：
//   · 离开帝国另立自己的朝堂(见 VassalCourt.Open)，另记所奉的朝廷(KingdomExtraData.served_empire)。奉天子、挟天子、九锡、受禅
//     一律按"所奉的朝廷"认(CourtOf)，不再看是不是帝国成员；自己朝堂下的各道算它的人马，不算诸镇；
//   · 受禅、就地称帝、不奉新朝而起兵、另立宗室、时局收场以前，先撤朝堂并回原朝廷(Recall)，再走原来的流程；
//   · 所奉的朝廷没了、自己又没并回去的：不再是藩国，日后自己称帝(见 VassalCourt.Monthly)
public static partial class HegemonCourt
{
    // 立了自己朝堂的国公所奉的朝廷；没有为空
    public static Empire ServedBy(Kingdom kingdom)
    {
        if (!Alive(kingdom) || !kingdom.IsEmpire()) return null;
        long id = kingdom.GetOrCreate().served_empire;
        Empire court = id < 0 ? null : ModClass.EMPIRE_MANAGER?.get(id);
        return Active(court) && court.CoreKingdom != kingdom ? court : null;
    }

    // 这一国奉的朝廷：立了自己朝堂的国公连同它各道，算所奉的；其余就是所在的帝国
    public static Empire CourtOf(Kingdom kingdom)
    {
        Empire own = kingdom?.GetEmpire();
        return own == null ? null : ServedBy(own.CoreKingdom) ?? own;
    }

    // 奉这个朝廷的各国：帝国成员，加上另立了朝堂的国公(不含它们的各道)
    internal static List<Kingdom> Realm(Empire empire)
    {
        List<Kingdom> realm = empire.kingdoms_list.ToList();
        if (ModClass.EMPIRE_MANAGER == null) return realm;
        foreach (Empire other in ModClass.EMPIRE_MANAGER)
            if (other != null && other != empire && !other.IsArchived() && other.CoreKingdom is Kingdom lord && ServedBy(lord) == empire) realm.Add(lord);
        return realm;
    }

    // 一镇的国力：立了朝堂的连同各道
    private static double PowerOf(Kingdom kingdom) =>
        ServedBy(kingdom) == null ? kingdom.GetNationalPower() : kingdom.GetEmpire().kingdoms_list.Where(Alive).Sum(member => (double)member.GetNationalPower());

    // 每月(见 VassalCourt.Monthly)：受过封、手头没仗的镇自立朝堂
    internal static void OpenCourt(Kingdom lord)
    {
        if (RankOf(lord) < HegemonRules.StageDuke || !lord.HasMainTitle() || !lord.hasCapital() || !lord.HasRulerPerson() || lord.hasEnemies() ||
            lord.IsCountingSelfPlot() || !VassalCourt.Roomy(lord) || GameLibrary.EmpireCraftWorldLawLibrary.empirecraft_law_ban_empire.isEnabled()) return;
        Empire court = lord.GetEmpire();
        // 几镇归一人的，一镇立朝堂，别的照旧是它兼领的
        if (CommandAreaSystem.MapSeat(lord) != lord) return;
        KingdomExtension.KingdomExtraData data = lord.GetOrCreate();
        int rank = data.hegemon_rank;
        court.leave(lord);
        if (lord.GetEmpire() == court) return;
        data.hegemon_rank = rank;
        data.served_empire = court.id;
        if (VassalCourt.Open(lord, data, court)) return;
        LogService.LogWarning($"{Tag} {lord.name} 没立成朝堂，仍归 {court.GetEmpireName()}");
        Rejoin(court, lord, rank);
    }

    // 撤朝堂、并回所奉的朝廷。没有另立朝堂的不动
    private static void Recall(Kingdom lord)
    {
        if (!Alive(lord) || lord.GetOrCreate().served_empire < 0) return;
        Empire court = ModClass.EMPIRE_MANAGER?.get(lord.GetOrCreate().served_empire);
        int rank = lord.GetOrCreate().hegemon_rank;
        if (lord.IsEmpire()) VassalCourt.Fold(lord);
        if (court?.data != null && !court.isRekt() && !court.IsArchived() && !lord.IsInEmpire()) Rejoin(court, lord, rank);
        else lord.GetOrCreate().served_empire = -1L;
    }

    private static void RecallAll(Empire empire)
    {
        foreach (Kingdom lord in Realm(empire))
            if (ServedBy(lord) == empire) Recall(lord);
    }

    private static void Rejoin(Empire court, Kingdom lord, int rank)
    {
        KingdomExtension.KingdomExtraData data = lord.GetOrCreate();
        data.served_empire = -1L;
        court.join(lord, true, pForce: true, pLegitimacyTransfer: true);
        data.hegemon_rank = rank;
        lord.SetKingdomType(KingdomType.LvLing_jiedushi);
        EmpireCraftKingdomBehCheckKingdomType.SyncKingdomStatus(lord);
        World.world.zone_calculator?.dirtyAndClear();
    }

    // 所奉的朝廷已不是霸府时局(没经 End 的旧局)：朝廷还在就并回去，没了就只清记号。返回有没有动
    internal static bool Unserve(Kingdom lord)
    {
        if (!Alive(lord) || lord.GetOrCreate().served_empire < 0 || ServedBy(lord) != null) return false;
        Recall(lord);
        return true;
    }
}
