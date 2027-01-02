using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Compatibility;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Windows;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Shell.Pages;

// 国情的天下一页：夜空里各国的火箭比着往上走，底下两大阵营隔墙相对、当中是紧张，再下是公会与制裁；
// 右栏是选中的那一国(点旗换)与本国的三项国策
public sealed partial class ConditionPage
{
    private static Empire Alive(long id)
    {
        Empire empire = id > 0 ? ModClass.EMPIRE_MANAGER?.get(id) : null;
        return empire?.data != null && !empire.isRekt() && !empire.IsArchived() && PageBits.Alive(empire.CoreKingdom) ? empire : null;
    }

    private void Pick(Empire empire)
    {
        if (empire == null || empire == _empire) return;
        _foreign = empire.id;
        _redraw();
    }

    // 看哪一场冷战：本国有份的先，不然最紧张的
    private ColdWarData Contest()
    {
        BlocData own = WorldOrderSystem.BlocOf(_empire);
        return WorldOrderSystem.ColdWars.OrderByDescending(war => own != null && (war.a == own.id || war.b == own.id)).ThenByDescending(war => war.tension).FirstOrDefault();
    }

    private void DrawWorld(Pane page, (string, bool, UnityAction)[] chips)
    {
        List<Empire> states = WorldOrderSystem.Sovereigns();
        ColdWarData war = Contest();
        int nuclear = states.Count(empire => NuclearDoctrineSystem.IsNuclearPower(empire.CoreKingdom));
        var facts = new List<(string, string, Color32, string)>();
        if (war != null) facts.Add(("swords", F("condition_tension", Mathf.RoundToInt(war.tension)), PageBits.Worry(war.tension), L("condition_tension_tip")));
        facts.Add(("atom", nuclear.ToString(), ShellColors.Text, L("condition_nuclear_states")));
        float top = RealmShell.Head(page, chips, facts.ToArray());

        // 左右两边：冷战的两家(本国那家在左)；没有冷战就一边一个阵营，再没有就都是大国
        BlocData left = null, right = null;
        if (war != null)
        {
            left = WorldOrderSystem.Bloc(war.a);
            right = WorldOrderSystem.Bloc(war.b);
            if (right != null && right == WorldOrderSystem.BlocOf(_empire)) (left, right) = (right, left);
        }
        else if (WorldOrderSystem.Blocs.Count > 0)
        {
            left = WorldOrderSystem.BlocOf(_empire) ?? WorldOrderSystem.Blocs[0];
            right = WorldOrderSystem.Blocs.FirstOrDefault(bloc => bloc != left);
        }
        Empire picked = Alive(_foreign);
        if (picked == _empire || picked == null || !WorldOrderSystem.Sovereign(picked))
            picked = WorldOrderSystem.LeaderOf(right) is { } rival && rival != _empire ? rival
                : WorldOrderSystem.LeaderOf(left) is { } lead && lead != _empire ? lead
                : states.Where(other => other != _empire).OrderByDescending(other => other.GetNationalPower()).FirstOrDefault();

        Pane stage = ModernScenes.World(SceneParts.StageWidth, page.H - top, war != null).Place(page, 0f, top, SceneParts.StageWidth, page.H - top);
        DrawRace(stage, states, picked);
        if (left == null && right == null) DrawPowers(stage, states, picked);
        else
        {
            DrawBloc(stage, left, 12f, 286f, ShellColors.Hex(0x547CAA), picked);
            DrawBloc(stage, right, 362f, 286f, ShellColors.Hex(0xB03C30), picked);
        }
        if (war != null)
        {
            Color32 color = PageBits.Worry(war.tension);
            Pane dial = stage.Sub(290f, 384f, 80f, 110f, "Tension");
            float side = dial.Ring(2f, 0f, 35, war.tension / 100f, null, color, 1f);
            dial.Icon("swords", 2f + side / 2f - 14f, side / 2f - 14f);
            dial.Fill(18f, side + 2f, 44f, 26f, ShellColors.Edge);
            dial.Text($"{war.tension:0}", 18f, side + 2f, 44f, 26f, color, 18f, TextAnchor.MiddleCenter);
            dial.Hit(0f, 0f, 80f, 108f, null, F("condition_tension", Mathf.RoundToInt(war.tension)), L("condition_tension_tip"));
        }
        DrawLeague(stage, picked);

        float width = page.W - SceneParts.SideLeft, tall = 396f;
        if (picked == null) page.Card(SceneParts.SideLeft, top, width, tall).Empty("globe", L("condition_no_other"));
        else DrawForeign(page, SceneParts.SideLeft, top, width, tall, picked);
        Pane programs = page.Card(SceneParts.SideLeft, top + tall + Gap, width, page.H - top - tall - Gap, L("condition_programs"), "governance", Money(_empire.CoreKingdom.GetMoney()));
        float step = Mathf.Min(72f, (programs.H - 62f) / 2f);
        for (int kind = 0; kind < NationalProgramSystem.Kinds; kind++) DrawProgram(programs, kind * step, kind);
    }

    // 一面小旗，点了看那一国；本国描暗金，眼下看的描亮金
    private void Ensign(Pane pane, Empire empire, float x, float y, float width, Empire picked, string note = null) =>
        pane.Ensign(empire.CoreKingdom, x, y, width, empire == picked ? SceneCanvas.Picked : empire == _empire ? ShellColors.RingOn : ShellColors.Edge,
            empire == _empire ? null : () => Pick(empire), empire.GetEmpireFullName(), note);

    private void DrawRace(Pane stage, List<Empire> states, Empire picked)
    {
        foreach ((int step, int line) in new[] { (3, ModernScenes.MoonLine), (2, ModernScenes.CrewLine), (1, ModernScenes.SatelliteLine) })
        {
            stage.Text(SpaceRaceSystem.StepName(step), 16f, line * 2f - 28f, 90f, 24f, ShellColors.Cyan, 14f);
            if (SpaceRaceSystem.Firsts?.FirstOrDefault(item => item.kind == step) is not { } first) continue;
            if (Alive(first.empire_id) is { } winner) Ensign(stage, winner, 24f, line * 2f - 2f, 30f, picked, F("condition_space_first", first.name));
            else stage.Text(first.name, 16f, line * 2f, 110f, 22f, ShellColors.Gold, 13f);
        }
        static float Reach(Empire empire) => SpaceRaceSystem.Level(empire) + SpaceRaceSystem.Progress(empire) / 100f;
        List<Empire> racers = states.Where(empire => Reach(empire) > 0f).OrderByDescending(Reach).Take(5).ToList();
        if (Reach(_empire) > 0f && !racers.Contains(_empire)) racers[racers.Count - 1] = _empire;
        int[] lines = { ModernScenes.Ground, ModernScenes.SatelliteLine, ModernScenes.CrewLine, ModernScenes.MoonLine };
        for (int i = 0; i < racers.Count; i++)
        {
            Empire empire = racers[i];
            float reach = Mathf.Min(3f, Reach(empire));
            int from = Mathf.Min(2, (int)reach);
            // 火箭的中腰对着刻度
            float x = 130f + i * 84f, y = Mathf.Lerp(lines[from], lines[from + 1], reach - from) * 2f - 28f;
            for (int k = 0; k < 5 && y + 66f + k * 10f < 356f; k++)
                stage.Fill(x + 18f + k % 2 * 4f, y + 58f + k * 10f, 12f, 8f, ShellColors.Alpha(ShellColors.Hex(0xAAA096), 1f - k * 0.18f));
            stage.Icon("rocket", x, y, 56f);
            Ensign(stage, empire, x + 42f, y + 24f, 30f, picked, SpaceRaceSystem.StepName(SpaceRaceSystem.Level(empire)) + " · " + Pct(SpaceRaceSystem.Progress(empire) / 100f));
        }
    }

    private void DrawBloc(Pane stage, BlocData bloc, float x, float width, Color32 color, Empire picked)
    {
        Empire leader = WorldOrderSystem.LeaderOf(bloc);
        if (leader == null) return;
        stage.Fill(x, 380f, width, 4f, color);
        float middle = x + width / 2f;
        Ensign(stage, leader, middle - 44f, 392f, 84f, picked, L("condition_bloc_leader"));
        stage.Text(WorldOrderSystem.BlocName(bloc), x, 460f, width, 24f, ShellColors.Cream, 16f, TextAnchor.MiddleCenter);
        List<Empire> members = bloc.members.Select(Alive).Where(empire => empire != null && empire != leader).OrderByDescending(empire => empire == _empire)
            .ThenByDescending(empire => empire.GetNationalPower()).ToList();
        int shown = members.Count > 5 ? 4 : members.Count;
        float from = middle - (shown + (members.Count > shown ? 0.7f : 0f)) * 25f + 2f;
        for (int i = 0; i < shown; i++) Ensign(stage, members[i], from + i * 50f, 490f, 40f, picked);
        if (members.Count > shown)
        {
            stage.Text("+" + (members.Count - shown), from + shown * 50f, 490f, 44f, 32f, ShellColors.Muted, 15f);
            stage.Hit(from + shown * 50f, 490f, 44f, 32f, null, WorldOrderSystem.BlocName(bloc), string.Join("\n", members.Skip(shown).Take(16).Select(empire => empire.GetEmpireFullName())));
        }
        for (int i = 0; i < 3; i++) stage.Icon("tank", middle - 50f + i * 36f, 534f, 28f, i >= bloc.arms_level);
        stage.Hit(middle - 50f, 534f, 100f, 28f, null, L("condition_bloc_arms"), L("condition_bloc_arms_tip"));
    }

    // 还没有阵营：几个大国一字排开
    private void DrawPowers(Pane stage, List<Empire> states, Empire picked)
    {
        List<Empire> powers = states.Where(WorldOrderSystem.IsGreatPower).OrderByDescending(empire => empire.GetNationalPower()).Take(5).ToList();
        stage.Text(L("condition_no_bloc"), 0f, 386f, stage.W, 26f, ShellColors.Muted, 15f, TextAnchor.MiddleCenter);
        float from = stage.W / 2f - powers.Count * 58f;
        for (int i = 0; i < powers.Count; i++)
        {
            Ensign(stage, powers[i], from + i * 116f + 14f, 426f, 84f, picked);
            stage.Text(powers[i].GetEmpireFullName(), from + i * 116f, 496f, 116f, 24f, ShellColors.Cream, 14f, TextAnchor.MiddleCenter);
        }
    }

    private void DrawLeague(Pane stage, Empire picked)
    {
        LeagueData league = WorldOrderSystem.League;
        stage.Icon("globe", 18f, 596f, 28f, league == null);
        stage.Text(L("condition_league"), 50f, 596f, 60f, 28f, league == null ? ShellColors.Muted : ShellColors.Gold);
        if (league == null) stage.Text("—", 112f, 596f, 40f, 28f, ShellColors.Muted);
        else
        {
            List<Empire> members = league.members.Select(Alive).Where(empire => empire != null).OrderByDescending(empire => empire.id == league.founder_id)
                .ThenByDescending(empire => empire == _empire).ThenByDescending(empire => empire.GetNationalPower()).ToList();
            const int room = 5;
            for (int i = 0; i < Mathf.Min(room, members.Count); i++)
            {
                stage.Fill(112f + i * 54f, 594f, 2f, 66f, ShellColors.Hex(0x50402C));
                Ensign(stage, members[i], 114f + i * 54f, 594f, 42f, picked);
            }
            if (members.Count > room) stage.Text("+" + (members.Count - room), 114f + room * 54f, 594f, 46f, 34f, ShellColors.Muted, 15f);
            stage.Hit(18f, 596f, 92f, 28f, null, L("condition_league"), F("condition_league_tip", members.Count, league.resolutions, league.failures));
        }
        List<Empire> targets = WorldOrderSystem.Sanctions.Select(sanction => Alive(sanction.target_id)).Where(empire => empire != null).Distinct().ToList();
        stage.Icon("chain", 440f, 596f, 28f, targets.Count == 0);
        stage.Text(L("condition_sanctions"), 472f, 596f, 48f, 28f, targets.Count == 0 ? ShellColors.Muted : ShellColors.Red);
        for (int i = 0; i < Mathf.Min(2, targets.Count); i++) Ensign(stage, targets[i], 524f + i * 54f, 594f, 42f, picked, SanctionNote(targets[i]));
        if (targets.Count > 2) stage.Text("+" + (targets.Count - 2), 630f, 594f, 28f, 34f, ShellColors.Muted, 14f);
    }

    // 谁在制裁它、还有几年
    private static string SanctionNote(Empire target) => string.Join("\n", WorldOrderSystem.Sanctions.Where(sanction => sanction.target_id == target.id)
        .Select(sanction => (sanction.by_empire >= 0 ? Alive(sanction.by_empire)?.GetEmpireFullName() : L("condition_league")) + " · " +
                            F("condition_years", Mathf.Max(1, sanction.years - Date.getYearsSince(sanction.since)))));

    private void DrawForeign(Pane page, float x, float y, float width, float tall, Empire other)
    {
        Kingdom core = other.CoreKingdom;
        int opinion = DiplomacyLedger.Opinion(_empire.CoreKingdom, core);
        Pane body = page.NationHero(x, y, width, tall, core, other.GetEmpireFullName(), PageBits.Signed((float)opinion), opinion >= 0 ? ShellColors.Green : ShellColors.Red,
            () => DiplomacyWindow.Open(_empire.CoreKingdom, core));
        float half = (body.W - Gap) / 2f;
        bool nuclear = NuclearDoctrineSystem.IsNuclearPower(core);
        float mine = AirPowerSystem.Strength(_empire), theirs = AirPowerSystem.Strength(other);
        int arms = Mathf.Max(WorldOrderSystem.BlocOf(other)?.arms_level ?? 0, NationalProgramSystem.Target(other, NationalProgramSystem.Arms));
        (string icon, string text, Color32 color, string tip)[] cells =
        {
            ("atom", L(nuclear ? "condition_nuclear_yes" : "condition_nuclear_no"), nuclear ? ShellColors.Orange : ShellColors.Muted, L("condition_nuclear")),
            ("rocket", SpaceRaceSystem.StepName(SpaceRaceSystem.Level(other)), ShellColors.Cyan, L("program_1")),
            ("tank", arms + "/3", arms >= 2 ? ShellColors.Orange : ShellColors.Text, L("condition_bloc_arms")),
            ("plane", theirs <= 0f ? L("condition_sky_none") : UIHelper.ShortCount(Mathf.RoundToInt(theirs)), theirs > mine ? ShellColors.Red : ShellColors.Green, L("condition_air_tip"))
        };
        for (int i = 0; i < cells.Length; i++)
        {
            Pane cell = body.Cell(i % 2 * (half + Gap), i / 2 * 40f, half, 34f);
            cell.Icon(cells[i].icon, 6f, 3f);
            cell.Text(cells[i].text, 42f, 0f, half - 46f, 34f, cells[i].color, 15f);
            cell.Hit(0f, 0f, half, 34f, null, cells[i].tip);
        }
        float deeds = body.H - 92f;
        bool sanctioning = WorldOrderSystem.SanctionBy(_empire, other) != null;
        Deed(body, 0f, deeds, half, "chain", L(sanctioning ? "condition_lift" : "condition_sanction"), L(sanctioning ? "condition_lift_tip" : "condition_sanction_tip"),
            sanctioning ? null : WorldOrderSystem.CanSanction(_empire, other), () => sanctioning ? WorldOrderSystem.LiftSanction(_empire, other) : WorldOrderSystem.ImposeSanction(_empire, other), false);
        bool aiding = ForeignAidSystem.Find(_empire, other, ForeignAidSystem.Economic) != null;
        Deed(body, half + Gap, deeds, half, "cash_coins", L(aiding ? "condition_aid_stop" : "condition_aid"),
            F(aiding ? "condition_aid_stop_tip" : "condition_aid_tip", Money(ForeignAidSystem.AmountOf(_empire, ForeignAidSystem.Economic)), ModernRules.Statecraft.aid_years),
            aiding ? null : ForeignAidSystem.CanGive(_empire, other, ForeignAidSystem.Economic),
            () => aiding ? ForeignAidSystem.Stop(_empire, other, ForeignAidSystem.Economic) : ForeignAidSystem.Give(_empire, other, ForeignAidSystem.Economic));
        // 入它那个阵营；已在同一阵营的是退盟
        BlocData bloc = WorldOrderSystem.BlocOf(other), own = WorldOrderSystem.BlocOf(_empire);
        bool leaving = own != null && own == bloc;
        Deed(body, 0f, deeds + 50f, half, "banners", L(leaving ? "condition_leave" : "condition_join"), bloc == null ? null : WorldOrderSystem.BlocName(bloc),
            leaving ? own.leader_id == _empire.id ? "statecraft_reason_leader" : null : WorldOrderSystem.CanJoin(_empire, bloc),
            () => leaving ? WorldOrderSystem.LeaveBloc(_empire) : WorldOrderSystem.JoinBloc(_empire, bloc));
        Deed(body, half + Gap, deeds + 50f, half, "phone", L("condition_summit"), L("condition_summit_tip"), WorldOrderSystem.CanSummit(_empire, other),
            () => WorldOrderSystem.Summit(_empire, other));
    }
}
