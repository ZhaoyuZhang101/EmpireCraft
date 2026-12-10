using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.UI.Components;
using NeoModLoader.api.attributes;
using NeoModLoader.General;
using NeoModLoader.General.UI.Window.Layout;
using NeoModLoader.General.UI.Window.Utils.Extensions;
using UnityEngine;
using UnityEngine.UI;

namespace EmpireCraft.Scripts.UI.Windows;

// 帝国行政页顶部的两种议事会卡(朝堂博弈的议事会，见 CourtSystem)：
//   · 内阁(律令制)：首辅单独突出(掌票拟)，右侧阁席构成条；阁臣两人一行，写派系与才干；底部吏治效果与皇帝方略；
//   · 选帝侯(封建)：首席选帝侯居首，教会三席、世俗四席分两栏；下面是皇位出缺时按选帝侯派系票数的选举次序。
public partial class EmpireBeaurauWindow
{
    [Hotfixable]
    private void InitialTopPartInfoLvLing()
    {
        if (_empire?.CoreKingdom?.data == null) return;
        topSpace = null;
        switch (CourtSystem.Stage(_empire))
        {
            case HuaxiaCourtStage.Han:
                InitialTopPartInfoCentralCourt("han_court_title", "han_court_header", "han_court_ministers",
                    new[] { ("han_duty_chancellor", "#FFCC00"), ("han_duty_commandant", "#E9A85B"),
                        ("han_duty_censor", "#59D9FF") }, "han_court_process", "han_court_body", "han_court_unlock");
                return;
            case HuaxiaCourtStage.Tang:
                InitialTopPartInfoCentralCourt("three_departments_title", "three_departments_header",
                    "three_departments_ministries",
                    new[] { ("three_departments_duty_zhongshu", "#FFCC00"), ("three_departments_duty_shangshu", "#59D9FF"),
                        ("three_departments_duty_menxia", "#E9A85B") },
                    "three_departments_process", "three_departments_body", "three_departments_unlock");
                return;
        }
        // 阁员按人认(纯净地图下阁员多半没有实体，见 Empire.GetCabinetPeople)
        List<PersonView> members = _empire.GetCabinetPeople();
        int size = Mathf.Max(members.Count, CourtSystem.CabinetSize(_empire));
        var (card, left, right, column) = BeginTopCard(LM.Get("cabinet_title"),
            string.Format(LM.Get("cabinet_header"), members.Count, size), "ui/icons/iconKingdom");
        float inner = _contentWidth - 12f;

        // 首辅：掌票拟
        PersonView leader = members.FirstOrDefault();
        AddPersonCell(left, column, leader, LM.Get("cabinet_leader"), "#FFCC00",
            JoinDetail(FactionTag(leader), CompetenceTag(leader)));
        SimpleText drafting = AddColumnLabel(left, column, LM.Get("cabinet_drafting_power"));
        UIHelper.AttachTextTooltip(drafting.gameObject, $"cabinet_drafting_{_empire.id}", LM.Get("cabinet_leader"),
            LM.Get("cabinet_drafting_body"));

        // 阁席构成
        AddColumnLabel(right, column, LM.Get("cabinet_composition"));
        List<IGrouping<FixedFaction, PersonView>> blocs = members.GroupBy(person => CourtSystem.FactionOf(_empire, person))
            .OrderByDescending(group => group.Count()).ToList();
        var segments = blocs.Select(group => (FactionColor(group.Key), group.Count())).ToList();
        if (size > members.Count) segments.Add((new Color(0.2f, 0.22f, 0.19f), size - members.Count));
        if (segments.Count > 0) LegislatureCharts.CreateControlBar(right.transform, new Vector2(column, 8f), segments,
            majorityLine: true);
        foreach (IGrouping<FixedFaction, PersonView> group in blocs)
        {
            string name = group.Key?.Name ?? LM.Get("senate_no_faction");
            AddColumnLabel(right, column, $"{name.ColorString(pColor: FactionColor(group.Key))} " +
                                          string.Format(LM.Get("cabinet_seats"), group.Count()));
        }

        // 阁臣：两人一行
        if (size > 1)
        {
            var columns = card.BeginColumns(inner);
            var ministersLeft = TopColumn(columns, column);
            var ministersRight = TopColumn(columns, column);
            for (int i = 1; i < size; i++)
            {
                PersonView minister = i < members.Count ? members[i] : default;
                AddPersonCell(i % 2 == 1 ? ministersLeft : ministersRight, column, minister,
                    LM.Get("cabinet_minister"), "#59D9FF",
                    !minister.Alive ? LM.Get("cabinet_vacant").ColorString("#8FA0A8")
                        : JoinDetail(FactionTag(minister), CompetenceTag(minister)));
            }
        }

        // 吏治与方略
        AddFooterSpacer(card, inner);
        float efficiency = CourtSystem.CabinetEfficiency(_empire);
        float average = members.Count == 0 ? 0f : members.Average(person => CourtSystem.Competence(person));
        string corruption = (efficiency > 0f ? "-" : "+") + Mathf.Abs(efficiency * 2f).ToString("0.0") + "%";
        AddFooterLine(card, inner, string.Format(LM.Get("cabinet_efficiency"), average.ToString("0"), corruption)
            .ColorString(efficiency >= 0f ? "#65D66E" : "#E9A85B"));
        AddStrategyLine(card, inner);
    }

    [Hotfixable]
    private void InitialTopPartInfoFeudalism()
    {
        if (_empire?.CoreKingdom?.data == null) return;
        topSpace = null;
        // 选帝侯按人列(主教、城主、诸侯多半没有实体，见 KingdomRulers / CityLeaders)
        List<PersonView> electors = _empire.GetCabinetPeople() ?? new List<PersonView>();
        var (card, left, right, column) = BeginTopCard(LM.Get("electors_title"),
            string.Format(LM.Get("electors_header"), electors.Count, 7), "ui/icons/iconCrown");
        float inner = _contentWidth - 12f;
        PersonView chief = electors.FirstOrDefault();

        // 教会选帝侯是高神权国的城主，世俗选帝侯是最强的几位成员国君主
        // 君主按人认(君主改纯数据的国里落成的君主实体 isKing() 是假，见 KingdomRulers)
        List<PersonView> ecclesiastical = electors.Where(person => !KingdomRulers.IsRuler(person)).ToList();
        List<PersonView> secular = electors.Where(person => KingdomRulers.IsRuler(person)).ToList();
        AddColumnLabel(left, column, LM.Get("electors_ecclesiastical_group"));
        for (int i = 0; i < 3; i++)
            AddElectorRow(left, column, i < ecclesiastical.Count ? ecclesiastical[i] : default, chief, "#C9A7E8");
        AddColumnLabel(right, column, LM.Get("electors_secular_group"));
        for (int i = 0; i < 4; i++)
            AddElectorRow(right, column, i < secular.Count ? secular[i] : default, chief, "#FFCC00");

        // 皇位出缺时的选举次序
        AddFooterSpacer(card, inner);
        // 候选的诸侯按人排(没有实体的国君也在)
        List<(PersonView candidate, Kingdom realm, int votes)> ranking = OfficeSelector.RankElectivePeople(_empire.CoreKingdom);
        AddFooterLine(card, inner, LM.Get("electors_ranking").ColorString("#8FA0A8"), 6);
        int max = ranking.Count == 0 ? 1 : Mathf.Max(1, ranking.Max(item => item.votes));
        PersonView emperor = _empire.EmperorPerson;
        for (int i = 0; i < ranking.Count && i < 4; i++)
            AddSenateRankRow(card, inner, i + 1, ranking[i].realm, ranking[i].candidate.Name, ranking[i].votes / (float)max,
                string.Format(LM.Get("senate_votes"), ranking[i].votes), emperor.Exists && ranking[i].candidate.Id == emperor.Id);

        AddFooterLine(card, inner, LM.Get("electors_rule").ColorString("#7FD8EA"));
        string factions = string.Join(" · ", electors.GroupBy(person => FactionLabel(FactionOfPerson(person)))
            .OrderByDescending(group => group.Count())
            .Select(group => $"{group.Key} {group.Count()}"));
        if (!string.IsNullOrEmpty(factions))
            AddFooterLine(card, inner, string.Format(LM.Get("senate_factions"), factions).ColorString("#8FA0A8"), 6);
        AddStrategyLine(card, inner);
    }

    // 周室：三公(太师、太傅、太保)与卿士，天子临朝、诸臣直陈
    [Hotfixable]
    private void InitialTopPartInfoZhou()
    {
        if (_empire?.CoreKingdom?.data == null) return;
        topSpace = null;
        InitialTopPartInfoCentralCourt("zhou_court_title", "zhou_court_header", "zhou_court_ministers",
            new[] { ("zhou_duty_shi", "#FFCC00"), ("zhou_duty_fu", "#E9A85B"), ("zhou_duty_bao", "#59D9FF") },
            "zhou_court_process", "zhou_court_body", "zhou_court_unlock");
    }

    // 周、汉、唐共用的中央朝廷卡：左栏三位核心长官(按中央核心官职顺序)，右栏各部/卿
    private void InitialTopPartInfoCentralCourt(string titleKey, string headerKey, string ministersKey,
        (string duty, string hex)[] cores, string processKey, string bodyKey, string unlockKey)
    {
        var (card, left, right, column) = BeginTopCard(LM.Get(titleKey), LM.Get(headerKey), "ui/icons/iconKingdom");
        float inner = _contentWidth - 12f;
        List<OfficeObject> coreOffices = CourtSystem.CoreOfficeObjects(_empire);
        for (int i = 0; i < coreOffices.Count && i < cores.Length; i++)
        {
            OfficeObject office = coreOffices[i];
            // 长官按人认(纯净地图下官员多半没有实体)
            PersonView holder = CourtSystem.HolderOf(office);
            string rank = office.GetName(null);
            AddPersonCell(left, column, holder, string.IsNullOrWhiteSpace(rank) ? LM.Get(cores[i].duty) : rank, cores[i].hex,
                JoinDetail(FactionTag(holder), LM.Get(cores[i].duty).ColorString("#C8C2B4")));
        }
        AddColumnLabel(right, column, LM.Get(ministersKey));
        foreach (OfficeObject office in CourtSystem.DivisionOfficeObjects(_empire)) AddOfficeRow(right, column, office);

        AddFooterSpacer(card, inner);
        SimpleText process = AddFooterLine(card, inner, LM.Get(processKey).ColorString("#7FD8EA"));
        UIHelper.AttachTextTooltip(process.gameObject, $"{titleKey}_{_empire.id}", LM.Get(titleKey), LM.Get(bodyKey));
        AddFooterLine(card, inner, LM.Get(unlockKey).ColorString("#8FA0A8"), 6);
        AddStrategyLine(card, inner);
    }

    // 部/卿一行：色条 | 官职名(金) 长官 · 派系
    private void AddOfficeRow(AutoVertLayoutGroup column, float width, OfficeObject office)
    {
        PersonView holder = CourtSystem.HolderOf(office);
        var row = column.BeginHoriGroup(new Vector2(width, 12f), TextAnchor.MiddleLeft, 3, new RectOffset(0, 0, 0, 0));
        AddColorStrip(row, !holder.Alive ? new Color(0.2f, 0.22f, 0.19f) : FactionColor(CourtSystem.FactionOf(_empire, holder)));
        string name = office.GetOfficeName(null);
        string text = name.ColorString("#F3C34A") + " " +
                      (!holder.Alive ? LM.Get("cabinet_vacant").ColorString("#8FA0A8")
                          : holder.Name + " · " + FactionTag(holder));
        SimpleText label = row.AddTextIntoHoriLayout(text, true, TextAnchor.MiddleLeft, new Vector2(width - 6f, 12f));
        label.UseFixedFontSize(7, HorizontalWrapMode.Overflow);
        HoverMarqueeText.Attach(label);
    }

    // 选帝侯一行：色条 | 头衔(首席标金) 姓名 · 所领之国 · 派系
    private void AddElectorRow(AutoVertLayoutGroup column, float width, PersonView person, PersonView chief, string titleHex)
    {
        bool seated = person.Alive;
        var row = column.BeginHoriGroup(new Vector2(width, 12f), TextAnchor.MiddleLeft, 3, new RectOffset(0, 0, 0, 0));
        AddColorStrip(row, !seated ? new Color(0.2f, 0.22f, 0.19f) : FactionColor(FactionOfPerson(person)));
        string text;
        if (!seated)
        {
            text = LM.Get("cabinet_vacant").ColorString("#8FA0A8");
        }
        else
        {
            string title = chief.Exists && person.Id == chief.Id ? LM.Get("electors_chief").ColorString("#F3C34A") + " " : "";
            text = title + person.Name.ColorString(titleHex) + " · " +
                   (HomeOf(person)?.GetKingdomName() ?? "").ColorString("#C8C2B4") + " · " + FactionTag(person);
        }
        SimpleText label = row.AddTextIntoHoriLayout(text, true, TextAnchor.MiddleLeft, new Vector2(width - 6f, 12f));
        label.UseFixedFontSize(7, HorizontalWrapMode.Overflow);
        HoverMarqueeText.Attach(label);
    }

    private static void AddColorStrip(AutoHoriLayoutGroup row, Color color)
    {
        var strip = new GameObject("FactionStrip", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image),
            typeof(LayoutElement));
        strip.transform.SetParent(row.transform, false);
        ((RectTransform)strip.transform).sizeDelta = new Vector2(3f, 9f);
        Image image = strip.GetComponent<Image>();
        image.color = color;
        image.raycastTarget = false;
        LayoutElement element = strip.GetComponent<LayoutElement>();
        element.preferredWidth = element.minWidth = 3f;
        element.preferredHeight = element.minHeight = 9f;
    }

    private static string FactionTag(Actor actor)
    {
        FixedFaction faction = Serving(actor) ? actor.GetFaction() : null;
        return FactionTag(faction);
    }

    private string FactionTag(PersonView person) =>
        FactionTag(person.Alive ? CourtSystem.FactionOf(_empire, person) : null);

    private static string FactionTag(FixedFaction faction) =>
        faction == null ? LM.Get("senate_no_faction").ColorString("#8FA0A8")
            : faction.Name.ColorString(pColor: FactionColor(faction));

    private static string CompetenceTag(PersonView person) => !person.Alive ? ""
        : string.Format(LM.Get("cabinet_competence"), CourtSystem.Competence(person).ToString("0")).ColorString("#C8C2B4");

    private void AddStrategyLine(AutoVertLayoutGroup card, float inner)
    {
        var state = CourtSystem.State(_empire);
        if (!CourtSystem.Applies(_empire) || string.IsNullOrEmpty(state?.strategy)) return;
        string strategy = CourtCustoms.Text("court_strategy_" + state.strategy, _empire);
        string target = CourtSystem.FindFaction(_empire, state.strategy_target)?.Name;
        if (!string.IsNullOrEmpty(target)) strategy += $"({target})";
        SimpleText line = AddFooterLine(card, inner, string.Format(LM.Get("cabinet_strategy"), strategy)
            .ColorString("#C8C2B4"), 6);
        UIHelper.AttachTextTooltip(line.gameObject, $"cabinet_strategy_{_empire.id}", CourtCustoms.Text("court_strategy_" + state.strategy, _empire),
            CourtCustoms.Text("court_strategy_desc_" + state.strategy, _empire));
    }
}
