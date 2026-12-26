using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.AI.KingdomAI;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 列强拆解朝贡(用户 2026-12-27 "朝鲜称帝是有条件的，日本想让他脱离朝贡体系的第一步就是让他称帝""然后才合并")：只对外藩，一步一步来——
//   1. 扶其称帝：近代列强够得着它、国力压过它和它的宗主，扶它称帝、断了朝贡。单向外国朝贡的(朝鲜之于清)照旧称王；
//   2. 立为傀儡：满 puppet_years 年，列强仍压得住；
//   3. 合并：再满 merge_years 年。没走过第一步的外藩，外国不能和平并入(见 Unripe)。
// 合并以前共主都可以出兵夺回(见 Recover)，扶立它的列强会来帮它打。列强亡了、压不住了就散，去帝号复称王(见 Descend)。
// 数值见 GenealogyRules.json 的 vassal_court
public static partial class SubTianxia
{
    // 扶它称帝的列强
    public static Kingdom Sponsor(Kingdom kingdom)
    {
        long id = kingdom?.data == null || kingdom.isRekt() ? -1L : kingdom.GetOrCreate().sub_tianxia_sponsor;
        Kingdom sponsor = id < 0 ? null : World.world?.kingdoms?.get(id);
        return sponsor?.data == null || sponsor.isRekt() ? null : sponsor;
    }

    // 外国还不能和平并入它：外藩没被它扶着称帝、年头不够
    public static bool Unripe(Kingdom lord, Kingdom kingdom) =>
        Is(kingdom) && TierOf(kingdom) == Outer && !StateModernization.IsModernPower(kingdom) && Outsider(kingdom, Core(lord)) != null &&
        (Sponsor(kingdom) != Core(lord) || !Aged(kingdom, Rules.puppet_years + Rules.merge_years));

    private static GenealogyRules.VassalCourts Rules => GenealogyRules.Config.vassal_court;

    private static bool Aged(Kingdom kingdom, int years)
    {
        double since = kingdom.GetOrCreate().sub_tianxia_sponsored_at;
        return since >= 0d && World.world.getCurWorldTime() >= since && Date.getYearsSince(since) >= years;
    }

    private static void Back(Kingdom kingdom, Kingdom sponsor)
    {
        KingdomExtension.KingdomExtraData data = kingdom.GetOrCreate();
        data.sub_tianxia_sponsor = sponsor?.id ?? -1L;
        data.sub_tianxia_sponsored_at = sponsor == null ? -1d : World.world.getCurWorldTime();
    }

    // 每月：没人扶的看有没有列强来扶，扶着的往下走一步。返回 true = 已并入
    private static bool Sever(Kingdom kingdom)
    {
        KingdomExtension.KingdomExtraData data = kingdom.GetOrCreate();
        if (data.sub_tianxia_sponsor < 0 && (UnityEngine.Random.value >= Rules.sever_chance || DiplomacyLaws.VassalBlocked)) return false;
        if (!Is(kingdom) || TierOf(kingdom) != Outer || StateModernization.IsModernPower(kingdom))
        {
            Back(kingdom, null);
            return false;
        }
        if (data.sub_tianxia_sponsor < 0)
        {
            if (Coveter(kingdom) is Kingdom coveter) Enthrone(kingdom, coveter);
            return false;
        }
        Kingdom sponsor = Outsider(kingdom, Sponsor(kingdom));
        if (sponsor == null || sponsor.isInWarWith(kingdom) || WarSituation.Power(sponsor) < WarSituation.Power(kingdom))
        {
            if (PuppetStateSystem.Master(kingdom) is Kingdom master && master == sponsor) PuppetStateSystem.Release(kingdom, null);
            Back(kingdom, null);
            return false;
        }
        if (Shield(kingdom, sponsor) || sponsor.hasEnemies() || DiplomacyLaws.VassalBlocked) return false;
        bool ward = ColonySystem.MetropoleOf(kingdom) == sponsor;
        // 总督府、公司这类属地归殖民地的规矩管，只有保护国往下合并
        if (ward && ColonySystem.Of(kingdom).kind != EmpireCraft.Scripts.Data.ColonyState.Protectorate) return false;
        bool held = ward || PuppetStateSystem.Master(kingdom) == sponsor;
        if (!held)
        {
            if (Aged(kingdom, Rules.puppet_years)) PuppetStateSystem.Establish(sponsor, kingdom);
            return false;
        }
        return Aged(kingdom, Rules.puppet_years + Rules.merge_years) && Merge(kingdom, sponsor);
    }

    // 盯上它的列强：近代强国，国力是它的 sever_power 倍、又压过它的宗主。宗主派了驻官、已从属于外国、正在打仗的插不进手
    private static Kingdom Coveter(Kingdom kingdom)
    {
        if (kingdom.hasEnemies() || Commanded(kingdom) || OutsideLord(kingdom) != null || !kingdom.IsEmpire() && !VassalCourt.Roomy(kingdom)) return null;
        Kingdom guard = Suzerain(kingdom) ?? HolderOf(MainOf(kingdom));
        double floor = Math.Max(WarSituation.Power(kingdom) * Rules.sever_power, guard == null ? 0d : WarSituation.Power(guard));
        return World.world.kingdoms.list.Where(other => other?.data != null && !other.isRekt() && Core(other) == other && other != kingdom &&
                                                        ColonySystem.ColonialPower(other) && Outsider(kingdom, other) != null &&
                                                        WarSituation.Power(other) > floor && WarReach.Reachable(other, kingdom))
            .OrderByDescending(other => WarSituation.Power(other)).FirstOrDefault();
    }

    // 扶它称帝：断了朝贡，国号改称帝国(见 Elevate)
    internal static bool Enthrone(Kingdom kingdom, Kingdom sponsor)
    {
        if (!kingdom.IsEmpire() && !VassalCourt.Open(kingdom, kingdom.GetOrCreate(), Suzerain(kingdom)?.GetEmpire())) return false;
        Back(kingdom, sponsor);
        return Elevate(kingdom);
    }

    // 共主来夺：扶立它的一同守。返回它是不是正在打仗
    private static bool Shield(Kingdom kingdom, Kingdom sponsor)
    {
        if (!kingdom.hasEnemies()) return false;
        foreach (War war in kingdom.getWars().ToList())
            if (war?.data != null && !war.hasEnded() && war.isDefender(kingdom) && !war.hasKingdom(sponsor) &&
                !GamePatches.EmpirePeacePatch.HasLeft(sponsor, war, joiningAttackers: false))
                EmpireCraftKingdomBehCheckPlots.TryJoinWarOnSameSide(war, kingdom, sponsor);
        return true;
    }

    // 并入列强：连同各道的城，过几帧逐城易主(见 WarGoalSystem.QueueAnnex)
    private static bool Merge(Kingdom kingdom, Kingdom sponsor)
    {
        string name = kingdom.GetEmpire()?.GetEmpireFullName() ?? kingdom.GetKingdomFullName();
        List<Kingdom> parts = kingdom.IsEmpire() ? kingdom.GetEmpire().kingdoms_list.Where(part => part?.data != null && !part.isRekt()).ToList() : new List<Kingdom> { kingdom };
        if (!parts.Contains(kingdom)) parts.Add(kingdom);
        if (parts.Sum(part => WarGoalSystem.QueueAnnex(part, sponsor)) == 0) return false;
        string text = string.Format(LM.Get("sub_tianxia_merge_history"), name, sponsor.GetKingdomName());
        EventRecorder.Record(sponsor, text);
        TranslateHelper.LogEventMessage(text, sponsor);
        LogService.LogInfo($"[EmpireCraft][子天下] {name} 并入 {sponsor.GetKingdomName()}");
        return true;
    }
}
