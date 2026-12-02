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

namespace EmpireCraft.Scripts.UI.Windows;

// 古典共和(城邦同盟)的帝国行政页顶部：
//   · 施行「元老院」后画元老院：每席一位元老(见 SenateSystem)，按派系上色、同派系坐在一起，
//     支持推举第一人选的派系加金框；右栏是执政官出缺时元老按派系投票的次序(与 OfficeSelector.RankElectiveCandidates 同一套)；
//   · 之前画城邦同盟：一城邦一席(城邦旗色，首领出身的城邦加金框)，右栏按兵力排接任次序(最强者为首)。
public partial class EmpireBeaurauWindow
{
    private const int SenateRankRows = 6;

    [Hotfixable]
    private void InitialTopPartInfoSenate()
    {
        if (_empire?.CoreKingdom?.data == null) return;
        topSpace = null;
        Kingdom core = _empire.CoreKingdom;
        bool senate = CityStateService.HasSenate(_empire);
        List<Kingdom> states = _empire.kingdoms_list
            .Where(kingdom => kingdom != null && !kingdom.isRekt() && kingdom != core)
            .OrderByDescending(kingdom => kingdom.countTotalWarriors()).ToList();
        // 元老按人列(纯净地图下城邦里没有小人，元老多是没有实体的城主，见 SenateSystem)
        List<PersonView> senators = senate ? _empire.GetCabinetPeople() : new List<PersonView>();
        var (card, left, right, column) = BeginTopCard(LM.Get(senate ? "senate_title" : "city_league_title"),
            string.Format(LM.Get(senate ? "senate_header" : "city_league_header"), senate ? senators.Count : states.Count),
            "ui/icons/iconKingdom");
        float inner = _contentWidth - 12f;

        // 执政官：出身的城邦
        // 执政官、各城邦之主按人认(君主改纯数据后多半没有实体，见 KingdomRulers)
        PersonView consul = _empire.EmperorPerson;
        Kingdom home = consul.Alive ? states.FirstOrDefault(kingdom => KingdomRulers.IsRulerOf(consul, kingdom)) : null;
        string consulKey = DynastyNaming.RankKey(RegimeType.ClassicalRepublic, 0, _empire.CoreKingdom);
        string consulTitle = LM.Has(consulKey) ? LM.Get(consulKey) : LM.Get("legislature_head_of_state");
        AddPersonCell(left, column, consul, consulTitle, "#FFCC00",
            JoinDetail(home == null ? "" : string.Format(LM.Get("senate_leader_detail"), home.GetKingdomName())
                .ColorString("#C8C2B4"), PartyOf(consul)));

        // 右栏的次序先算出来(元老院的金框要标出支持第一人选的派系)
        List<(PersonView candidate, Kingdom realm, long metric, string value)> ranking;
        string rankTitle;
        List<(PersonView candidate, Kingdom realm, int votes)> elective = senate ? OfficeSelector.RankElectivePeople(core) : null;

        if (senate && senators.Count > 0)
        {
            // 元老院：每席一位元老，同派系坐在一起(人多的派系在左)
            FixedFaction frontRunner = elective.Count > 0 && elective[0].votes > 0 ? FactionOfPerson(elective[0].candidate) : null;
            List<IGrouping<FixedFaction, PersonView>> blocs = senators.GroupBy(person => FactionOfPerson(person))
                .OrderByDescending(group => group.Count()).ToList();
            var seats = blocs.SelectMany(group => group.Select(_ => new HemicycleChart.Seat
            {
                Color = FactionColor(group.Key), Governing = elective.Count > 0 && elective[0].votes > 0 && group.Key == frontRunner
            })).ToList();
            GameObject chamber = HemicycleChart.Create(left.transform, new Vector2(column, Mathf.Round(column * 0.5f)), seats);
            UIHelper.AttachTextTooltip(chamber, $"senate_chamber_{_empire.id}", LM.Get("senate_title"),
                string.Join("\n", blocs.Select(group =>
                    $"{FactionLabel(group.Key).ColorString(pColor: FactionColor(group.Key))} {group.Count()}")) + "\n" +
                string.Join("\n", senators.GroupBy(person => HomeOf(person)).Where(group => group.Key != null).Select(group =>
                    $"{group.Key.GetKingdomName().ColorString(pColor: StateColor(group.Key))}：" +
                    string.Join("、", group.Select(person => person.Name)))) +
                "\n" + LM.Get("senate_chamber_legend").ColorString("#8FA0A8"));
        }
        else
        {
            // 城邦同盟(或元老院还没组成)：一城邦一席，首领出身的城邦加金框
            var seats = states.Select(kingdom => new HemicycleChart.Seat
            {
                Color = StateColor(kingdom), Governing = kingdom == home, Vacant = !kingdom.HasRulerPerson()
            }).ToList();
            GameObject chamber = HemicycleChart.Create(left.transform, new Vector2(column, Mathf.Round(column * 0.5f)), seats);
            UIHelper.AttachTextTooltip(chamber, $"senate_chamber_{_empire.id}", LM.Get(senate ? "senate_title" : "city_league_title"),
                string.Join("\n", states.Select(kingdom =>
                    $"{kingdom.GetKingdomName().ColorString(pColor: StateColor(kingdom))} · " +
                    $"{(kingdom.RulerPerson() is { Exists: true } lord ? lord.Name : LM.Get("label_none"))} · {FactionName(kingdom.RulerPerson())}")) +
                "\n" + LM.Get("city_league_chamber_legend").ColorString("#8FA0A8"));
        }

        if (senate)
        {
            bool byVotes = elective.Any(item => item.votes > 0);
            rankTitle = LM.Get(byVotes ? "senate_rank_votes" : "senate_rank_renown");
            ranking = elective.Select(item => byVotes
                ? (item.candidate, item.realm, (long)item.votes, string.Format(LM.Get("senate_votes"), item.votes))
                : (item.candidate, item.realm, (long)item.candidate.Renown, item.candidate.Renown.ToString())).ToList();
        }
        else
        {
            rankTitle = LM.Get("city_league_rank");
            ranking = OfficeSelector.RankStrongestPeople(core).Select(item =>
            {
                long warriors = item.realm?.countTotalWarriors() ?? 0;
                return (item.candidate, item.realm, warriors, UIHelper.ShortCount(warriors));
            }).ToList();
        }
        AddColumnLabel(right, column, rankTitle);
        long max = ranking.Count == 0 ? 1 : global::System.Math.Max(1L, ranking.Max(item => item.metric));
        for (int i = 0; i < ranking.Count && i < SenateRankRows; i++)
            AddSenateRankRow(right, column, i + 1, ranking[i].realm, ranking[i].candidate.Name, ranking[i].metric / (float)max,
                ranking[i].value, consul.Exists && ranking[i].candidate.Id == consul.Id);

        // 通栏：推举规则、派系构成、各城邦席位
        AddFooterSpacer(card, inner);
        AddFooterLine(card, inner, LM.Get(senate ? "senate_rule" : "city_league_rule").ColorString("#7FD8EA"));
        if (senate && senators.Count == 0)
            AddFooterLine(card, inner, LM.Get("senate_forming").ColorString("#E9A85B"), 6);
        IEnumerable<string> memberFactions = senate && senators.Count > 0
            ? senators.Select(person => FactionLabel(FactionOfPerson(person)))
            : states.Select(kingdom => kingdom.RulerPerson()).Where(lord => lord.Exists).Select(lord => FactionName(lord));
        string factions = string.Join(" · ", memberFactions.GroupBy(faction => faction).OrderByDescending(group => group.Count())
            .Select(group => $"{group.Key} {group.Count()}"));
        if (!string.IsNullOrEmpty(factions))
            AddFooterLine(card, inner, string.Format(LM.Get("senate_factions"), factions).ColorString("#8FA0A8"), 6);
        if (senate && senators.Count > 0)
            AddFooterLine(card, inner, string.Format(LM.Get("senate_seats_line"), string.Join(" · ", states
                .Select(kingdom => (kingdom, count: senators.Count(person => HomeOf(person) == kingdom)))
                .Where(item => item.count > 0)
                .Select(item => $"{item.kingdom.GetKingdomName()}{item.count}"))).ColorString("#8FA0A8"), 6);
    }

    private static Color FactionColor(FixedFaction faction)
    {
        if (faction == null) return new Color(0.55f, 0.58f, 0.52f);
        Color color = UIHelper.IdeologyColor(PartySystem.LeaningOf(faction));
        color.a = 1f;
        return color;
    }

    // 一行候选人："1. 雅典 · 某某(·现任)"，下面一条按次序指标(票数/威望/兵力)占最大者比例的条
    private void AddSenateRankRow(AutoVertLayoutGroup column, float width, int rank, Actor candidate, float fill,
        string value, bool incumbent) =>
        AddSenateRankRow(column, width, rank, candidate?.kingdom, candidate.getName(), fill, value, incumbent);

    // 按人(各部之主改纯数据后多半没有实体，见 KingdomRulers)
    private void AddSenateRankRow(AutoVertLayoutGroup column, float width, int rank, PersonView candidate, float fill,
        string value, bool incumbent) =>
        AddSenateRankRow(column, width, rank, KingdomRulers.RealmOf(candidate) ?? candidate.Kingdom, candidate.Name, fill, value, incumbent);

    private void AddSenateRankRow(AutoVertLayoutGroup column, float width, int rank, Kingdom state, string candidateName, float fill,
        string value, bool incumbent)
    {
        string name = $"{rank}. " + (state == null ? "" : state.GetKingdomName().ColorString(pColor: StateColor(state)) + " · ") +
                      candidateName.ColorString(incumbent ? "#F3C34A" : "#F2EEE2") +
                      (incumbent ? LM.Get("senate_incumbent").ColorString("#F3C34A") : "");
        SimpleText label = column.AddTextIntoVertLayout(name, true, TextAnchor.MiddleLeft, new Vector2(width, 10f));
        label.UseFixedFontSize(7, HorizontalWrapMode.Overflow);
        HoverMarqueeText.Attach(label);
        const float valueWidth = 34f;
        var bar = column.BeginHoriGroup(new Vector2(width, 6f), TextAnchor.MiddleLeft, 3, new RectOffset(0, 0, 0, 0));
        UIHelper.AddShareBar(bar.transform, new Vector2(width - valueWidth - 3f, 3f), Mathf.Clamp01(fill),
            incumbent ? new Color(0.95f, 0.76f, 0.29f) : new Color(0.62f, 0.68f, 0.56f));
        bar.AddTextIntoHoriLayout(value.ColorString("#C8C2B4"), true, TextAnchor.MiddleRight, new Vector2(valueWidth, 6f))
            .UseFixedFontSize(6, HorizontalWrapMode.Overflow);
    }

    private static Color StateColor(Kingdom kingdom)
    {
        Color color = kingdom?.getColor()?.getColorMain() ?? Color.gray;
        color.a = 1f;
        return color;
    }

    // 按人取派系(有实体照实体，没有的照派系名单查本朝)、派系的叫法、出身之国(国君看君位，城主看他的城，其余看所在国)
    private FixedFaction FactionOfPerson(PersonView person) => person.Alive ? CourtSystem.FactionOf(_empire, person) : null;

    private static string FactionLabel(FixedFaction faction) =>
        string.IsNullOrWhiteSpace(faction?.Name) ? LM.Get("senate_no_faction") : faction.Name;

    private static Kingdom HomeOf(PersonView person) => person.Body?.kingdom ?? HolyRomanSystem.RealmOfPrince(person);

    private static string FactionName(PersonView person)
    {
        string name = person.Alive ? FactionPeople.FactionOf(person)?.Name : null;
        return string.IsNullOrWhiteSpace(name) ? LM.Get("senate_no_faction") : name;
    }

    private static string FactionName(Actor actor)
    {
        string name = Serving(actor) ? actor.GetFaction()?.Name : null;
        return string.IsNullOrWhiteSpace(name) ? LM.Get("senate_no_faction") : name;
    }
}
