using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;

namespace EmpireCraft.Scripts.GeneralSystems;

// 界面上写的国祚、在位年数都从这里取，国史、左栏、总览、名录、手机终端是同一个数。
//   · 国祚只算本朝；称帝以前当王国的年头另写；换过朝代的，历朝合计也另写
//   · 与 DynasticCycleSystem.GetAge 不是一回事：那是积弊用的王朝年岁，朝廷里易代、分裂都承接旧朝的，不拿来显示
public static class RealmAge
{
    private static double Now => World.world?.getCurWorldTime() ?? 0d;

    public static List<EmpireCraftHistory> Pages(Empire empire)
    {
        List<EmpireCraftHistory> pages = (empire?.data?.history ?? new List<EmpireCraftHistory>()).Where(page => page != null).ToList();
        if (empire?.data?.currentHistory is { } current && !pages.Contains(current)) pages.Add(current);
        return pages;
    }

    // pages 是 Pages(empire) 或从中挑出来的(次序不变)
    public static ReignSpan[] Spans(Empire empire, IReadOnlyList<EmpireCraftHistory> pages)
    {
        EmpireCraftHistory current = empire?.data?.currentHistory;
        bool living = current != null && pages.Count > 0 && pages[pages.Count - 1] == current;
        return ReignClock.Lay(pages, living, living ? ReignRecordSystem.ReignStart(empire, current.id) : 0d, Now);
    }

    public static ReignSpan[] Spans(FallenEmpireRecord record, IReadOnlyList<EmpireCraftHistory> pages) =>
        ReignClock.Lay(pages, false, 0d, record.fallen_at >= 0d ? record.fallen_at : Now);

    // 本朝国祚。共和国从本届共和算起
    public static int Years(Empire empire)
    {
        if (empire?.data == null) return 0;
        if (RepublicSystem.IsRepublic(empire)) return RegimeAgeingSystem.Age(empire);
        List<EmpireCraftHistory> pages = Pages(empire);
        if (pages.Count == 0) return ReignClock.Count(empire.data.timestamp_established_time, Now);
        int first = ReignClock.DynastyStart(pages);
        int years = ReignClock.Count(Spans(empire, pages)[first].From, Now);
        // 剧本写明开局时本朝已立几年、史册却没写先帝的，照剧本
        return first == 0 && (empire.data.constitutional_economy?.dynastic_age_offset ?? 0) > 0
            ? Math.Max(years, DynasticCycleSystem.GetAge(empire) + 1) : years;
    }

    // 帝国写本朝国祚，王国写立国以来
    public static int Years(Kingdom kingdom)
    {
        if (kingdom?.data == null) return 0;
        Empire empire = kingdom.GetEmpire();
        return empire?.data != null && !empire.isRekt() && empire.CoreKingdom == kingdom ? Years(empire) : ReignClock.Count(kingdom.data.created_time, Now);
    }

    // 史册头一位君主到眼下，历朝合计
    public static int Total(Empire empire)
    {
        List<EmpireCraftHistory> pages = Pages(empire);
        return pages.Count == 0 ? Years(empire) : ReignClock.Count(Spans(empire, pages)[0].From, Now);
    }

    // 称帝以前：做了几年王国、开国之君当了几年王。没有这一段的为 0(藩国一直称王，不分)
    public static (int realm, int king) Before(Empire empire)
    {
        Kingdom core = empire?.CoreKingdom;
        List<EmpireCraftHistory> pages = Pages(empire);
        if (core?.data == null || pages.Count == 0 || VassalCourt.StyledAsKing(core)) return (0, 0);
        double origin = Spans(empire, pages)[0].From, since = empire.data.kingdom_since, king = empire.data.founder_king_since;
        if (since < 0d)
        {
            // 旧档没记：立国的就是现在的中央国才算得出，照原版记的历任国君认
            LeaderEntry founder = core.data.past_rulers?.LastOrDefault(entry => entry != null && entry.id == pages[0].id && entry.timestamp_ago >= 0d);
            if (founder == null) return (0, 0);
            since = core.data.created_time;
            king = founder.timestamp_ago;
        }
        int Whole(double from) => from >= 0d && origin - from >= ReignClock.Year ? ReignClock.Count(from, origin) : 0;
        return (Whole(since), Whole(king));
    }

    // 国祚的悬停：王国时期、历朝合计分开写；都没有为空
    public static string Note(Empire empire)
    {
        if (empire?.data == null) return null;
        var lines = new List<string>();
        int realm = Before(empire).realm;
        if (realm > 0) lines.Add(string.Format(LM.Get("annals_kingdom_years"), realm));
        if (ReignClock.DynastyStart(Pages(empire)) > 0) lines.Add(string.Format(LM.Get("annals_all_years"), Total(empire)));
        return lines.Count == 0 ? null : string.Join("\n", lines);
    }
}
