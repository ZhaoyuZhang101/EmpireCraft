using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GameLibrary;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.System;
using EmpireCraft.Scripts.UI.Components;
using NeoModLoader.api;
using NeoModLoader.General;
using NeoModLoader.General.UI.Window.Layout;
using NeoModLoader.General.UI.Window.Utils.Extensions;
using UnityEngine;
using UnityEngine.UI;

namespace EmpireCraft.Scripts.UI.Windows;

// 世系图(宽窗口)：一个王朝的历代君主连同把他们连起来的祖先，画成自上而下的方框连线图(像史书后附的"某朝世系图")。
//   · 取本帝国史书里这一朝(按朝代名分)的历代君主，在宗族里沿父系往上找，直到接上已画的人；只画君主和连接他们的祖先，
//     开国之君之上至多留三代(追尊的祖先)；不同宗族(篡位、易姓)的君主各成一棵树并排；
//   · 方框上行是庙号(没有庙号写谥号，在位的写"今上"，非君主的祖先写其封号、官职)，中行是名字，
//     君主下行写怎么继的位——对上一位君主是长子、第几子、孙、兄弟、侄、旁支入继、易姓，废立、兵变、争位、宫变上台的
//     另标红字(见 PrinceStruggleSystem)；君主金框，祖先灰框；
//   · 顶上一排按钮切换朝代。建树、布局、画图在基类 LineageChartWindow。
// 从历代君主窗口(EmpireHistoryWindow)左栏的"世系图"按钮打开。
public class DynastyLineageWindow : LineageChartWindow<DynastyLineageWindow>
{
    private static Empire _pendingEmpire;
    private Empire _empire;
    private string _dynasty;

    public static void Open(Empire empire)
    {
        if (empire?.data == null) return;
        _pendingEmpire = empire;
        ScrollWindow.showWindow(nameof(DynastyLineageWindow));
    }

    protected override void TakePending()
    {
        if (_pendingEmpire == null || _pendingEmpire == _empire) return;
        _empire = _pendingEmpire;
        _dynasty = null;
    }

    protected override string ChartTitle => _dynasty;

    // 本帝国史书里的历代君主(按在位先后)，含今上
    private List<EmpireCraftHistory> Histories()
    {
        var result = new List<EmpireCraftHistory>();
        if (_empire?.data?.history != null) result.AddRange(_empire.data.history.Where(history => history != null));
        EmpireCraftHistory current = _empire?.data?.currentHistory;
        if (current != null && !result.Contains(current)) result.Add(current);
        return result.Where(history => !history.is_republic).ToList();
    }

    private static string DynastyOf(EmpireCraftHistory history) =>
        !string.IsNullOrWhiteSpace(history.dynasty_name) ? history.dynasty_name
        : !string.IsNullOrWhiteSpace(history.royal_surname) ? history.royal_surname
        : history.empire_name ?? "";

    // 朝代切换按钮
    protected override void DrawTabs(AutoHoriLayoutGroup header)
    {
        List<string> dynasties = Histories().Select(DynastyOf).Distinct().ToList();
        foreach (string dynasty in dynasties.Skip(Mathf.Max(0, dynasties.Count - 8)))
        {
            string target = dynasty;
            bool selected = dynasty == _dynasty;
            header.AddButtonIntoHoriLayout($"lineage_dynasty_{dynasty}", (selected ? "【" + dynasty + "】" : dynasty),
                () =>
                {
                    if (_dynasty == target) return;
                    _dynasty = target;
                    Rebuild();
                }, size: new Vector2(Mathf.Clamp(UIHelper.EstimateTextWidth(dynasty, 6) + 14f, 30f, 70f), 12f));
        }
    }

    protected override List<Entry> Entries()
    {
        List<EmpireCraftHistory> all = Histories();
        List<string> dynasties = all.Select(DynastyOf).Distinct().ToList();
        if (_dynasty == null || !dynasties.Contains(_dynasty))
            _dynasty = _empire?.data?.currentHistory != null ? DynastyOf(_empire.data.currentHistory) : dynasties.LastOrDefault();
        List<EmpireCraftHistory> reigns = all.Where(history => DynastyOf(history) == _dynasty).ToList();
        // 君主对应的宗族人物
        var byActor = new Dictionary<long, PersonalClanIdentity>();
        var byName = new Dictionary<string, PersonalClanIdentity>();
        var actorIds = new HashSet<long>(reigns.Where(history => history.id > 0).Select(history => history.id));
        var names = new HashSet<string>(reigns.Where(history => !string.IsNullOrWhiteSpace(history.emperor)).Select(history => history.emperor));
        foreach (PersonalClanIdentity identity in SpecificClanManager._globalPersonLookup.Values)
        {
            if (identity == null) continue;
            if (actorIds.Contains(identity.actor_id) && !byActor.ContainsKey(identity.actor_id)) byActor[identity.actor_id] = identity;
            if (identity.name != null && names.Contains(identity.name))
                byName[identity.name] = byName.ContainsKey(identity.name) ? null : identity;
        }
        var entries = new List<Entry>();
        for (int i = 0; i < reigns.Count; i++)
        {
            EmpireCraftHistory history = reigns[i];
            // 记着族谱身份的按身份认(落成换了编号的也认得，见 Empire.ReignPerson)，再按单位编号、名字
            PersonalClanIdentity identity = history.identity_id > 0 ? SpecificClanManager.getPerson(history.identity_id) : null;
            if (identity == null)
                identity = history.id > 0 && byActor.TryGetValue(history.id, out var found) ? found
                    : !string.IsNullOrWhiteSpace(history.emperor) && byName.TryGetValue(history.emperor, out found) ? found : null;
            entries.Add(new Entry
            {
                person = identity, name = history.emperor, title = Title(history, i), subtitle = Posthumous(history),
                relation = Relation(i > 0 ? entries[i - 1].person : null, identity, history, i > 0 ? Designation(reigns[i - 1]) : null),
                flagged = !string.IsNullOrEmpty(history.succession_note)
            });
        }
        return entries;
    }

    // 先帝怎么称呼：庙号；没有庙号写谥号(单字谥 + 帝)；都没有写名字
    private static string Designation(EmpireCraftHistory history)
    {
        if (history == null) return null;
        if (!string.IsNullOrEmpty(history.miaohao_name)) return LM.Get(history.miaohao_name) + LM.Get(history.miaohao_suffix);
        if (history.shihao_name == PosthumousNameGenerator.ScriptedTitle) return PosthumousNameGenerator.ShiTitle(history);
        if (!string.IsNullOrEmpty(history.shihao_name)) return history.empire_name + LM.Get(history.shihao_name) + LM.Get("emperor_suffix");
        return history.emperor;
    }

    // 继位关系是对上一位君主说的(图上的连线按父子画，两者对不上时容易看糊涂)：称谓前写上一位的庙号，
    // 如"睿宗兄·蒙古王""懿宗第四子"(用户 2026-10-16："把上一位庙号写进去")
    private static string Relation(PersonalClanIdentity previous, PersonalClanIdentity current, EmpireCraftHistory history,
        string predecessor)
    {
        string relation;
        if (history.is_first) relation = LM.Get("lineage_rel_founder");
        else if (previous == null || current == null) relation = "";
        // 同一世系(分出去的诸王各支)不算易姓
        else if (current.specific_clan_id != previous.specific_clan_id &&
                 !SpecificClanManager.SameLineage(current._specificClan, previous._specificClan))
            relation = LM.Get("lineage_rel_other_clan");
        // 对先君的亲属称谓(父母两边都算，见 LineageKinship)；子女写第几子；受封过王的写上王号
        else
        {
            relation = KinTerm(previous, current);
            if (!string.IsNullOrWhiteSpace(predecessor)) relation = predecessor + relation;
            if (!string.IsNullOrWhiteSpace(current.prince_title)) relation += "·" + current.prince_title;
        }
        string note = history.succession_note;
        if (string.IsNullOrEmpty(note)) return relation;
        string mark = LM.Get("lineage_note_" + note);
        return string.IsNullOrEmpty(relation) ? mark : relation + "·" + mark;
    }

    // 有庙号又有谥号的君主：谥号(太长的只写单字谥 + 帝)
    private string Posthumous(EmpireCraftHistory history)
    {
        if (history == null || string.IsNullOrEmpty(history.miaohao_name) || string.IsNullOrEmpty(history.shihao_name)) return null;
        string full = PosthumousNameGenerator.ShiTitle(history, _empire);
        return full.Length <= 8 ? full : history.empire_name + LM.Get(history.shihao_name) + LM.Get("emperor_suffix");
    }

    // 方框上行：庙号(没有庙号写谥号，在位的写今上)
    private string Title(EmpireCraftHistory history, int reign)
    {
        if (history == _empire?.data?.currentHistory && string.IsNullOrEmpty(history.miaohao_name) &&
            string.IsNullOrEmpty(history.shihao_name)) return LM.Get("lineage_reigning");
        if (!string.IsNullOrEmpty(history.miaohao_name)) return LM.Get(history.miaohao_name) + LM.Get(history.miaohao_suffix);
        if (!string.IsNullOrEmpty(history.shihao_name)) return PosthumousNameGenerator.ShiTitle(history, _empire);
        return string.Format(LM.Get("lineage_reign_n"), reign + 1);
    }
}
