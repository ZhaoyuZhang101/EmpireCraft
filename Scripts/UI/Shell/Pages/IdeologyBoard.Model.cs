using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Windows;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Shell.Pages;

// 理念坐标页要的数：民心(IdeologyClimate.Of)、各党纲领或朝中各派的立场、政府站哪、十年前那一笔、眼下几股劲。
// 点来点去整页重画，同一国一个月里只数一遍
public sealed partial class IdeologyBoard
{
    private const float Fresh = 5f;
    private long _of = -1L;
    private double _at;
    private Model _model;

    public Model For(Empire empire, IReadOnlyList<(FixedFaction faction, int share)> shares)
    {
        double now = World.world.getCurWorldTime();
        if (_model != null && _of == empire.getID() && now >= _at && now - _at < Fresh) return _model;
        _of = empire.getID();
        _at = now;
        return _model = Build(empire, shares);
    }

    public static Model Build(Empire empire, IReadOnlyList<(FixedFaction faction, int share)> shares)
    {
        IdeologySurvey survey = IdeologyClimate.Of(empire);
        string culture = InstitutionSystem.GetPrimaryCulture(empire);
        var model = new Model
        {
            Survey = survey, Culture = culture, Parties = PartySystem.IsActive(empire), Seat = IdeologyClimate.Government(empire), Past = IdeologyClimate.Past(empire),
            Pulls = IdeologyClimate.Forces(empire).Pulls(survey), Open = IdeologyInfoWindow.Open, Wants = axis => Wants(axis, culture)
        };
        AddMarks(model, empire, shares);
        // 只在朝堂里的身份立场(外戚、宦官……)民间没人信，不占地方
        model.Places = survey.Places.Concat(survey.Shares.Where(pair => pair.Value >= 0.005f).Select(pair => pair.Key)).Concat(model.Marks.Select(mark => mark.Creed))
            .Where(ideology => IdeologyAxes.HasAnchor(ideology) && !IdeologyFamilies.IsCourtOnly(ideology)).Distinct().OrderBy(ideology => ideology).ToList();
        if (model.Seat is not { } seat) return model;
        string creed = PartySystem.GetIdeologyName(seat.Creed, culture);
        model.SeatName = seat.Party != null ? seat.Party.Name : seat.Orthodox ? string.Format(LM.Get("ideology_kpi_orthodox"), creed) : creed;
        return model;
    }

    // 政党各按各的纲领；没有政党时朝中各派按立场，同一立场的并成一个
    private static void AddMarks(Model model, Empire empire, IReadOnlyList<(FixedFaction faction, int share)> shares)
    {
        Kingdom realm = empire.CoreKingdom;
        float total = Mathf.Max(1f, shares.Sum(item => item.share));
        string Part(float share) => string.Format(LM.Get("ideology_mark_share"), Mathf.RoundToInt(share / total * 100f));
        FixedFaction governing = model.Seat?.Party;
        foreach (IGrouping<string, (FixedFaction faction, int share)> group in shares.Where(item => item.faction != null && (item.share > 0 || item.faction == governing))
                     .Where(item => !model.Parties || item.faction.IsParty).GroupBy(item => item.faction.IsParty ? item.faction.GetID() : PartySystem.LeaningOf(item.faction).ToString()))
        {
            List<(FixedFaction faction, int share)> members = group.OrderByDescending(item => item.share).ToList();
            FixedFaction first = members[0].faction;
            PartyIdeology creed = PartySystem.LeaningOf(first);
            if (!IdeologyAxes.HasAnchor(creed)) continue;
            model.Marks.Add(new Mark
            {
                Creed = creed, Point = first.IsParty ? PartyPlatformSystem.Platform(first) : PartySystem.GetPosition(creed), Emblem = ShellArt.Emblem(first, realm),
                Name = string.Join(LM.Get("list_separator"), members.Select(item => item.faction.Name)), Share = Part(members.Sum(item => item.share)),
                Governing = governing != null && members.Any(item => item.faction == governing), Open = () => UIHelper.OpenFactionDetail(first, realm)
            });
        }
    }

    // 这根轴等哪几项科技
    private static string Wants(int axis, string culture)
    {
        List<string> techs = IdeologyAxes.Rules.axes[axis]?.unlock_techs;
        return techs == null ? "" : string.Join(LM.Get("list_separator"), techs.Where(tech => !string.IsNullOrEmpty(tech) && !TechnologySystem.HasTech(culture, tech))
            .Select(tech => TechnologySystem.GetTechName(tech, culture)));
    }
}
