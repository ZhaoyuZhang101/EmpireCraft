using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.GeneralSystems.Succession;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;

namespace EmpireCraft.Scripts.UI.Windows;

// 世家世系表(宽窗口)：一家历代宗子，见 GentrySystem.House。方框上行是所持世爵(没有的写第几代宗子)，副题是官职，
// 下行是对上一代宗子的亲属关系；近支入继、过继、远支入承、立功受封的标红。建树、布局、画图在基类 LineageChartWindow。
// 从宗族窗口概览的「宗子」一行、帝国窗口世家页的世爵卡打开
public class GentryLineageWindow : LineageChartWindow<GentryLineageWindow>
{
    private static SpecificClan _pendingClan;
    private SpecificClan _clan;

    public static void Open(SpecificClan clan)
    {
        if (GentrySystem.HeadOf(clan) == null) return;
        _pendingClan = clan;
        ScrollWindow.showWindow(nameof(GentryLineageWindow));
    }

    protected override void TakePending() => _clan = _pendingClan ?? _clan;

    protected override string ChartTitle => _clan == null ? "" : GentrySystem.JunWang(_clan);

    protected override List<Entry> Entries()
    {
        var entries = new List<Entry>();
        foreach (HouseHead head in _clan?.house?.heads ?? new List<HouseHead>())
        {
            PersonalClanIdentity person = SpecificClanManager.getPerson(head.identity);
            entries.Add(new Entry
            {
                person = person, name = head.name,
                title = head.peerage.Length > 0 ? head.peerage : string.Format(LM.Get("lineage_reign_n"), entries.Count + 1),
                subtitle = person?.officeName, relation = Relation(entries.LastOrDefault()?.person, person, head.way),
                flagged = head.way is not (HeirWay.Founder or HeirWay.Direct)
            });
        }
        return entries;
    }

    private static string Relation(PersonalClanIdentity previous, PersonalClanIdentity person, HeirWay way)
    {
        if (way == HeirWay.Founder) return LM.Get("lineage_way_founder");
        string kin = KinTerm(previous, person);
        if (way == HeirWay.Direct) return kin;
        string mark = LM.Get("lineage_way_" + way.ToString().ToLowerInvariant());
        return kin.Length == 0 ? mark : kin + "·" + mark;
    }
}
