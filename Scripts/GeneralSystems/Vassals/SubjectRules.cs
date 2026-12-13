using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;

namespace EmpireCraft.Scripts.GeneralSystems;

// 从属之国与天下、称帝(用户 2026-12-08"打仗附庸吃地很丑, 还会使国家无法称帝, 同一个天下的国家打仗能不选附庸投降吗"，
// 选了"割城或纳土归并""称帝算从属国的地、称帝后转成员国""附庸占地归宗主")：
//   · 同一天下里的仗不立附庸、傀儡、保护国、租借、托管：议和的"附庸/称臣"一项在天下内改为纳土归附——胜方是帝国的
//     败方整国做成员国，不是帝国的整国并入；西方封建攻下都城也不收附庸，照普通攻城易主；
//   · 称帝看实力时，直属的附庸、傀儡、属地都算宗主一份(见 EmpireFormationService.GetBlocMembers)；
//     称帝那一刻法理在本帝国核心里的附庸、傀儡改为帝国成员国(见 AbsorbSubjects)；
//   · 附庸随宗主打仗占下的城、地块归宗主(见 OccupierFor)。
public static class SubjectRules
{
    // 天下内纳土归附比立附庸贵：整国交出
    public const double AnnexShare = 0.9d;

    private static bool Alive(Kingdom kingdom) => kingdom?.data != null && !kingdom.isRekt();

    // 两国都城在同一个天下里
    public static bool SameTianxia(Kingdom a, Kingdom b)
    {
        if (!Alive(a) || !Alive(b) || a == b || a.capital == null || b.capital == null) return false;
        EmpireCore lead = TianxiaSystem.LeadOf(a.capital);
        return lead != null && lead == TianxiaSystem.LeadOf(b.capital);
    }

    // 议和里"附庸/称臣"一项的价钱比例
    public static double VassalShare(Kingdom giver, Kingdom receiver) =>
        SameTianxia(giver, receiver) ? AnnexShare : PeaceTermRules.VassalShare;

    // 纳土归附：胜方在帝国里就做帝国成员国，否则整国并入(逐城易主，见 WarGoalSystem.QueueAnnex)
    public static bool Incorporate(Kingdom lord, Kingdom subject)
    {
        if (!Alive(lord) || !Alive(subject) || lord == subject || subject.IsEmpire()) return false;
        // 西方一代只取一块王国法理：整国纳土也算(见 WesternRealm.MayTakeRealm)，取不得的由调用方改赔款
        if (!WesternRealm.MayTakeRealm(lord, subject)) return false;
        WesternRealm.NoteRealmTaken(lord, subject, subject.capital);
        if (FeudalVassalService.GetOverlord(subject) != null) FeudalVassalService.Break(subject);
        if (PuppetStateSystem.IsPuppet(subject)) PuppetStateSystem.Release(subject, null);
        Empire court = lord.GetEmpire();
        if (court != null && !court.isRekt() && !court.IsArchived())
        {
            Empire former = subject.GetEmpire();
            if (former == court) return true;
            if (former != null && former.CoreKingdom != subject) former.leave(subject);
            if (subject.hasAlliance()) subject.getAlliance().leave(subject);
            court.join(subject, pForce: true);
            if (subject.GetEmpire() == court) return true;
        }
        return WarGoalSystem.QueueAnnex(subject, lord) > 0;
    }

    // 直属的从属国：封建附庸、傀儡、属地
    public static IEnumerable<Kingdom> DirectSubjects(Kingdom lord)
    {
        if (!Alive(lord)) return Enumerable.Empty<Kingdom>();
        return FeudalVassalService.GetDirectVassals(lord)
            .Concat(PuppetStateSystem.PuppetsOf(lord))
            .Concat(ColonySystem.ColoniesOf(lord))
            .Where(Alive).Distinct();
    }

    // 称帝那一刻：法理在本帝国核心里的附庸、傀儡改为成员国(属地不动，殖民地另有独立与自治的路子)
    public static void AbsorbSubjects(Empire empire, Kingdom founder)
    {
        if (empire == null || empire.isRekt() || !Alive(founder)) return;
        EmpireCore core = founder.capital?.GetEmpireCore();
        if (core == null) return;
        var subjects = FeudalVassalService.GetDirectVassals(founder).Concat(PuppetStateSystem.PuppetsOf(founder))
            .Where(Alive).Distinct().ToList();
        foreach (Kingdom subject in subjects)
        {
            if (subject.IsEmpire() || subject.capital?.GetEmpireCore() != core) continue;
            if (FeudalVassalService.GetOverlord(subject) != null) FeudalVassalService.Break(subject);
            if (PuppetStateSystem.IsPuppet(subject)) PuppetStateSystem.Release(subject, null);
            Empire former = subject.GetEmpire();
            if (former != null && former != empire && former.CoreKingdom != subject) former.leave(subject);
            if (subject.hasAlliance()) subject.getAlliance().leave(subject);
            empire.join(subject, pForce: true);
            if (subject.GetEmpire() != empire) continue;
            empire.RecordHistory(directContent: string.Format(LM.Get(WesternTitles.KingKey("empire_formation_subject_joined",
                    WesternTitles.StyledAsKingdom(empire))),
                subject.GetKingdomName(), empire.GetEmpireName()), kingdomId: subject.id);
        }
    }

    // 附庸随宗主打仗：占下的城、地块记在宗主名下(宗主也在这场仗的同一边才算)
    public static Kingdom OccupierFor(Kingdom occupier, War war)
    {
        if (!Alive(occupier) || war == null) return occupier;
        Kingdom lord = FeudalVassalService.GetOverlord(occupier) ?? PuppetStateSystem.Master(occupier);
        if (!Alive(lord)) return occupier;
        bool sameSide = war._list_attackers.Contains(occupier) && war._list_attackers.Contains(lord) ||
                        war._list_defenders.Contains(occupier) && war._list_defenders.Contains(lord);
        return sameSide ? lord : occupier;
    }
}
