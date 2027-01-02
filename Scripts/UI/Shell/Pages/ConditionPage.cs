using System;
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
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Shell.Pages;

// 近代国家的国情(用户 2026-12-13 认可的参考稿)：
//   国内：一座近代城市，六处各挂一块环牌(工潮、市面、城市、制空、民情、核与航天)，点哪处右栏就是哪处，能应对的按钮在最下；
//         远山上一排地方旗，条是离中央有多远；右下是产业；
//   天下(见 ConditionPage.World)：夜空航天竞赛，底下两大阵营隔墙相对，公会与制裁；右栏是选中的那一国与三项国策
public sealed partial class ConditionPage
{
    private const int Labour = 0, Market = 1, Town = 2, Sky = 3, Mood = 4, Space = 5;
    private const float Gap = 8f;
    private readonly Action _redraw;
    private readonly Action<string> _open;
    private Empire _empire;
    private ConstitutionalEconomyState _state;
    private int _tab, _spot;
    private long _foreign = -1L;

    public ConditionPage(Action redraw, Action<string> open)
    {
        _redraw = redraw;
        _open = open;
    }

    public void Reset()
    {
        _tab = _spot = 0;
        _foreign = -1L;
    }

    private static string L(string key) => LM.Get(key);
    private static string F(string key, params object[] args) => string.Format(LM.Get(key), args);
    private static string Pct(float share) => Mathf.RoundToInt(share * 100f) + "%";
    private static string Money(long value) => MoneyDisplay.Format(value);

    // 办不成就把缘由说出来，办成了重画
    private void Act(string error)
    {
        if (error != null) ActionLibrary.showWhisperTip(error);
        else _redraw();
    }

    private void Deed(Pane pane, float x, float y, float width, string icon, string text, string tip, string why, Func<string> run, bool quiet = true) =>
        pane.Deed(x, y, width, 42f, icon, text, tip, why, () => Act(run()), quiet);

    public void Draw(RealmShell shell, Kingdom realm)
    {
        _empire = realm.GetEmpire();
        _state = _empire?.data?.constitutional_economy;
        Pane page = shell.OpenPage();
        var chips = new (string, bool, UnityAction)[]
        {
            (L("condition_tab_home"), _tab == 0, () => Tab(0)),
            (L("condition_tab_world"), _tab == 1, () => Tab(1))
        };
        if (_empire == null || _state == null)
        {
            page.Empty("globe", L("program_reason_not_modern"));
            return;
        }
        if (_tab == 1)
        {
            DrawWorld(page, chips);
            return;
        }
        float urban = UrbanizationSystem.UrbanShare(Cities());
        float top = RealmShell.Head(page, chips,
            ("people", UIHelper.ShortCount(_empire.CountPopulation()), ShellColors.Text, L("i_population")),
            ("city", Pct(urban), ShellColors.Cyan, L("condition_urban_tip")),
            ("seal", _empire.Legitimacy.ToString(), _empire.Legitimacy >= 60 ? ShellColors.Green : _empire.Legitimacy >= 35 ? ShellColors.Gold : ShellColors.Red, L("condition_legitimacy")));
        DrawCity(page, top, urban);
        DrawSpot(page, top, urban);
    }

    private void Tab(int tab)
    {
        _tab = tab;
        _redraw();
    }

    private IEnumerable<City> Cities() => _empire.kingdoms_list.Where(PageBits.Alive).SelectMany(kingdom => kingdom.cities).Where(city => city?.data != null && !city.isRekt());

    // ───────── 六处 ─────────
    private struct Spot
    {
        public string Name, Icon, Value;
        public float Share;
        public Color32 Color;
    }

    private bool Striking => _state.strike_stage > LabourSystem.NoStrike;

    private Spot SpotOf(int spot, float urban)
    {
        switch (spot)
        {
            case Labour:
                bool union = Striking || LabourSystem.Applies(_empire);
                float strength = union ? Mathf.Clamp01(_state.union_strength / Mathf.Max(1f, LabourSystem.StrikeAt)) : 0f;
                return new Spot
                {
                    Name = L("condition_labour"), Icon = "factory", Share = Striking ? 1f : strength,
                    Value = L(!Striking ? strength >= 0.7f ? "condition_labour_restless" : "condition_calm" : _state.strike_stage >= LabourSystem.GeneralStrike ? "condition_general_strike" : "condition_strike"),
                    Color = Striking ? ShellColors.Red : strength >= 0.7f ? ShellColors.Orange : ShellColors.Green
                };
            case Market:
                int phase = _state.cycle_phase;
                bool slump = EconomicCycleSystem.InCrisis(_empire);
                return new Spot
                {
                    Name = L("condition_market"), Icon = "market", Value = EconomicCycleSystem.PhaseName(phase),
                    Share = slump ? 1f : Mathf.Clamp01(_state.cycle_heat / Mathf.Max(1f, EconomicCycleSystem.OverheatAt)),
                    Color = slump ? ShellColors.Red : phase == EconomicCycleSystem.Overheat ? ShellColors.Orange : phase == EconomicCycleSystem.None ? ShellColors.Muted : ShellColors.Green
                };
            case Town:
                return new Spot { Name = L("condition_town"), Icon = "houses", Value = Pct(urban), Share = urban, Color = ShellColors.Cyan };
            case Sky:
                float mine = AirPowerSystem.Strength(_empire);
                int standing = AirPowerSystem.Standing(_empire.CoreKingdom);
                return new Spot
                {
                    Name = L("condition_sky"), Icon = "plane",
                    Share = mine <= 0f ? 0f : Mathf.Clamp01(mine / Mathf.Max(mine, Rivals().Select(AirPowerSystem.Strength).DefaultIfEmpty(0f).Max())),
                    Value = L(mine <= 0f ? "condition_sky_none" : standing > 0 ? "condition_sky_win" : standing < 0 ? "condition_sky_lose" : "condition_sky_even"),
                    Color = mine <= 0f ? ShellColors.Muted : standing > 0 ? ShellColors.Green : standing < 0 ? ShellColors.Red : ShellColors.Gold
                };
            case Mood:
                int revolution = RevolutionSystem.Stage(_empire), street = HarshRuleSystem.GetStreetStage(_empire), stage = Mathf.Max(revolution, street);
                return new Spot
                {
                    Name = L("condition_mood"), Icon = "people",
                    Share = Mathf.Max(stage / 3f, Mathf.Clamp01(_state.revolution_tension / Mathf.Max(1f, RevolutionSystem.RipeAt))),
                    Value = street > revolution ? HarshRuleSystem.GetStageName(stage) : L("revolution_stage_" + Mathf.Clamp(stage, 0, 3)),
                    Color = stage >= 2 ? ShellColors.Red : stage == 1 ? ShellColors.Orange : ShellColors.Green
                };
            default:
                int level = SpaceRaceSystem.Level(_empire);
                float progress = SpaceRaceSystem.Progress(_empire) / 100f;
                bool done = level >= SpaceRaceSystem.Moon;
                return new Spot
                {
                    Name = L("condition_space"), Icon = "rocket", Share = done ? 1f : progress, Color = ShellColors.Cyan,
                    Value = SpaceRaceSystem.StepName(level) + (!done && progress > 0f ? " " + Pct(progress) : "")
                };
        }
    }

    // 够分量的别国：比空中力量用
    private List<Empire> Rivals() => WorldOrderSystem.Sovereigns().Where(other => other != _empire && WorldOrderSystem.IsGreatPower(other)).ToList();

    private static readonly (int spot, float x, float y)[] Places =
    {
        (Labour, 106f, 342f), (Market, 330f, 342f), (Town, 548f, 342f), (Sky, 106f, 520f), (Mood, 330f, 520f), (Space, 548f, 520f)
    };

    private ModernScenes.CityView View(float urban) => new()
    {
        Strike = Striking, Slump = EconomicCycleSystem.InCrisis(_empire), Urban = urban, Crowd = SpotOf(Mood, urban).Share,
        Reactor = NuclearDoctrineSystem.IsNuclearPower(_empire.CoreKingdom),
        Rocket = SpaceRaceSystem.Level(_empire) > 0 || NationalProgramSystem.Level(_empire, NationalProgramSystem.Space) > 0,
        Jets = AirPowerSystem.Strength(_empire) <= 0f ? 0 : 2 + NationalProgramSystem.Level(_empire, NationalProgramSystem.Air)
    };

    private void DrawCity(Pane page, float top, float urban)
    {
        Pane stage = ModernScenes.City(SceneParts.StageWidth, page.H - top, View(urban)).Place(page, 0f, top, SceneParts.StageWidth, page.H - top);
        DrawProvinces(stage);
        foreach ((int spot, float x, float y) in Places)
        {
            Spot info = SpotOf(spot, urban);
            stage.RingPlate(x, y, info.Icon, info.Name, info.Value, info.Share, info.Color, _spot == spot, () =>
            {
                _spot = spot;
                _redraw();
            });
        }
    }

    // 远山上的地方旗：条越长离中央越远(见 ModernAutonomySystem)，点了去成员国页
    private void DrawProvinces(Pane stage)
    {
        List<Kingdom> members = _empire.kingdoms_list.Where(kingdom => PageBits.Alive(kingdom) && kingdom != _empire.CoreKingdom)
            .OrderByDescending(ModernAutonomySystem.Tier).ThenByDescending(kingdom => kingdom.cities.Count).ToList();
        if (members.Count == 0) return;
        float from = 16f + stage.Label(16f, 26f, L("condition_provinces")) + 12f;
        int room = Mathf.Min(9, Mathf.FloorToInt((stage.W - from - 50f) / 56f));
        for (int i = 0; i < Mathf.Min(members.Count, room); i++)
        {
            Kingdom member = members[i];
            int tier = ModernAutonomySystem.Tier(member);
            Color32 color = tier >= ModernAutonomySystem.Defiant ? ShellColors.Red : tier >= ModernAutonomySystem.Strongman ? ShellColors.Orange : tier > 0 ? ShellColors.Gold : ShellColors.Green;
            Pane pole = stage.Sub(from + i * 56f, 24f, 50f, 96f, "Province");
            pole.Fill(0f, 0f, 2f, 92f, ShellColors.Hex(0x463828));
            pole.Fill(2f, 0f, 46f, 34f, ShellColors.Edge);
            pole.Flag(member, 4f, 2f, 42f);
            pole.Bar(4f, 37f, 42f, 5f, (0.25f + tier * 0.25f, color));
            pole.Hit(0f, 0f, 50f, 46f, () => _open(EmpireWindow.Members), member.GetKingdomFullName(),
                ModernAutonomySystem.StatusText(member) ?? L("modern_autonomy_tier_0"));
        }
        if (members.Count > room) stage.Text("+" + (members.Count - room), from + room * 56f, 28f, 44f, 28f, ShellColors.Muted, 15f);
    }

    // ───────── 右栏：选中的那一处 ─────────
    // 大像从城市底图里剪哪一块(格子)
    private static readonly (int x, int y)[] Views = { (2, 118), (110, 110), (222, 100), (2, 198), (112, 202), (222, 190) };

    private void DrawSpot(Pane page, float top, float urban)
    {
        float width = page.W - SceneParts.SideLeft, tall = 448f;
        Spot info = SpotOf(_spot, urban);
        Pane card = page.Sub(SceneParts.SideLeft, top, width, tall, "Spot").Style(ShellStyle.CardOn);
        (int x, int y) = Views[_spot];
        ModernScenes.City(SceneParts.StageWidth, page.H - top, View(urban)).Crop(x, y, 104, 50, width - 8f, 154f).Place(card, 4f, 4f, width - 8f, 154f);
        float inner = width - 32f, note = Mathf.Min(inner * 0.5f, Pane.TextWidth(info.Value) + 4f);
        card.Text(info.Name, 16f, 166f, inner - note - 6f, 30f, ShellColors.Gold, 22f);
        card.Text(info.Value, 16f + inner - note, 166f, note, 30f, info.Color, 16f, TextAnchor.MiddleRight);
        Pane body = card.Sub(16f, 204f, inner, tall - 204f - 14f, "Body");
        switch (_spot)
        {
            case Labour: DrawLabour(body); break;
            case Market: DrawMarket(body); break;
            case Town: DrawTown(body); break;
            case Sky: DrawSky(body); break;
            case Mood: DrawMood(body); break;
            default: DrawSpace(body); break;
        }
        DrawIndustry(page.Card(SceneParts.SideLeft, top + tall + Gap, width, page.H - top - tall - Gap, L("label_industry"), "loom",
            F("company_count", CompanySystem.All.Count(company => CompanySystem.RealmOf(company) == _empire))));
    }

    private static Color32 Heat(float value, float warn = 0.5f, float bad = 0.85f) => value >= bad ? ShellColors.Red : value >= warn ? ShellColors.Orange : ShellColors.Green;

    private static void Gauge(Pane body, int row, string icon, string label, float share, Color32 color, string value, string tip = null) =>
        body.Meter(0f, row * 34f, body.W, icon, label, Mathf.Clamp01(share), color, value, 52f, 62f, tip);

    private void DrawLabour(Pane body)
    {
        float strength = _state.union_strength / Mathf.Max(1f, LabourSystem.StrikeAt);
        Gauge(body, 0, "banners", L("labour_stat_union"), strength, Heat(strength), $"{_state.union_strength:0}/{LabourSystem.StrikeAt:0}", LabourSystem.UnionStatusName(_state.union_status));
        Gauge(body, 1, "cash_coins", L("labour_stat_wage"), _state.wage_level / 3f, ShellColors.Gold, _state.wage_level + "/3");
        Gauge(body, 2, "edict", L("labour_stat_law"), _state.labour_law / 2f, ShellColors.Gold, _state.labour_law + "/2");
        Gauge(body, 3, "houses", L("labour_stat_welfare"), _state.welfare_level / 3f, ShellColors.Gold, _state.welfare_level + "/3");
        string why = LabourSystem.CanPlayerRespond(_empire);
        float half = (body.W - Gap) / 2f;
        Deed(body, 0f, body.H - 42f, half, "wheat", L("labour_response_concede"), L("labour_response_concede_tip"), why, () => LabourSystem.PlayerRespond(_empire, false), false);
        Deed(body, half + Gap, body.H - 42f, half, "shield", L("labour_response_repress"), L("labour_response_repress_tip"), why, () => LabourSystem.PlayerRespond(_empire, true));
    }

    private void DrawMarket(Pane body)
    {
        bool slump = EconomicCycleSystem.InCrisis(_empire);
        float heat = _state.cycle_heat / Mathf.Max(1f, EconomicCycleSystem.OverheatAt);
        if (slump)
            Gauge(body, 0, "calendar", L("condition_slump_left"), _state.cycle_depression_years / 6f, ShellColors.Red, F("condition_years", Mathf.Max(1, _state.cycle_depression_years)),
                L("economic_cycle_cause_" + (string.IsNullOrEmpty(_state.cycle_cause) ? "bubble" : _state.cycle_cause)));
        else
            Gauge(body, 0, "heat_flag", L("condition_heat"), heat, Heat(heat, 0.7f, 1f), $"{_state.cycle_heat:0}/{EconomicCycleSystem.OverheatAt:0}",
                _state.cycle_phase == EconomicCycleSystem.None ? null : L("economic_cycle_hint_" + Mathf.Clamp(_state.cycle_phase, 1, 3)));
        if (_state.prosperity_history is { Count: > 1 } curve)
        {
            body.Fill(0f, 40f, body.W, 84f, ShellColors.Trough);
            body.Curve(4f, 44f, body.W - 8f, 76f, curve, slump ? ShellColors.Red : ShellColors.Green);
        }
        string[] kinds = { EconomicCycleSystem.Stimulus, EconomicCycleSystem.Austerity, EconomicCycleSystem.Tariff, EconomicCycleSystem.Laissez };
        string[] icons = { "axe", "lock", "wall", "water_wheel" };
        float half = (body.W - Gap) / 2f;
        for (int i = 0; i < kinds.Length; i++)
        {
            string kind = kinds[i];
            string tip = kind == EconomicCycleSystem.Stimulus ? F("economic_cycle_response_stimulus_tip", EconomicCycleSystem.StimulusCost(_empire)) : L("economic_cycle_response_" + kind + "_tip");
            Deed(body, i % 2 * (half + Gap), body.H - 92f + i / 2 * 50f, half, icons[i], L("economic_cycle_response_" + kind), tip,
                EconomicCycleSystem.CanPlayerRespond(_empire, kind), () => EconomicCycleSystem.PlayerRespond(_empire, kind), kind != _state.cycle_response);
        }
    }

    private void DrawTown(Pane body)
    {
        UrbanizationSystem.Demography people = UrbanizationSystem.Of(InstitutionSystem.GetPrimaryCulture(_empire));
        float cell = (body.W - 2f * Gap) / 3f;
        body.Stat(0f, 0f, cell, 44f, "houses", L("condition_housing"), "+" + Pct(people.Housing), ShellColors.Cyan, L("condition_housing_tip"));
        body.Stat(cell + Gap, 0f, cell, 44f, "flask", L("condition_death"), "-" + Pct(1f - people.Death), ShellColors.Green, L("condition_death_tip"));
        body.Stat(2f * (cell + Gap), 0f, cell, 44f, "people", L("condition_birth"), "-" + Pct(1f - people.Birth), ShellColors.Orange, L("condition_birth_tip"));
        List<(City city, float people)> cities = Cities().Select(city => (city, CityPopulationSystem.GetBackgroundTotal(city))).OrderByDescending(item => item.Item2).Take(6).ToList();
        float most = Mathf.Max(1f, cities.Count == 0 ? 1f : cities[0].people);
        for (int i = 0; i < cities.Count; i++)
        {
            (City city, float count) = cities[i];
            body.Meter(0f, 54f + i * 29f, body.W, "city", city.GetCityName(), count / most, ShellColors.Cyan, UIHelper.ShortCount(Mathf.RoundToInt(count)), 84f, 58f,
                F("condition_city_urban", Pct(UrbanizationSystem.UrbanShare(CityPopulationSystem.Get(city)))));
        }
    }

    private void DrawSky(Pane body)
    {
        List<(Empire empire, float force)> forces = Rivals().Append(_empire).Select(empire => (empire, AirPowerSystem.Strength(empire))).OrderByDescending(item => item.Item2).ToList();
        int mine = forces.FindIndex(item => item.empire == _empire);
        if (mine >= 4) (forces[3], forces[mine]) = (forces[mine], forces[3]);
        float most = Mathf.Max(1f, forces.Max(item => item.force));
        for (int i = 0; i < Mathf.Min(4, forces.Count); i++)
        {
            (Empire empire, float force) = forces[i];
            body.Flag(empire.CoreKingdom, 0f, i * 34f + 1f, 36f);
            body.Bar(46f, i * 34f + 8f, body.W - 116f, 12f, (force / most, empire == _empire ? ShellColors.Gold : ShellColors.Cyan));
            body.Text(UIHelper.ShortCount(Mathf.RoundToInt(force)), body.W - 64f, i * 34f, 64f, 28f, ShellColors.Text, 15f, TextAnchor.MiddleRight);
            body.Hit(0f, i * 34f, body.W, 30f, null, empire.GetEmpireFullName(), L("condition_air_tip"));
        }
        DrawProgram(body, body.H - 62f, NationalProgramSystem.Air);
    }

    private void DrawMood(Pane body)
    {
        float tension = _state.revolution_tension / Mathf.Max(1f, RevolutionSystem.RipeAt), organised = _state.revolution_org / Mathf.Max(1f, RevolutionSystem.OrgNeeded);
        Gauge(body, 0, "flask", L("revolution_stat_tension"), tension, Heat(tension), $"{_state.revolution_tension:0}/{RevolutionSystem.RipeAt:0}", RevolutionSystem.MovementName(_empire));
        Gauge(body, 1, "party_affairs", L("revolution_stat_org"), organised, Heat(organised), $"{_state.revolution_org:0}/{RevolutionSystem.OrgNeeded:0}");
        float burden = HarshRuleSystem.GetBurden(_empire) / 100f;
        Gauge(body, 2, "sentencing", L("label_harsh_rule"), burden, Heat(burden, 0.3f, 0.6f), $"{burden * 100f:0}");
        float dissent = Mathf.Clamp01(_state.opinion_dissent);
        Gauge(body, 3, "people", L("condition_dissent"), dissent, Heat(dissent, 0.3f, 0.5f), Pct(dissent));
        // 革命形势应对得了就应对它，不然应对街头
        string revolution = RevolutionSystem.CanPlayerRespond(_empire);
        bool street = revolution != null && HarshRuleSystem.CanPlayerRespond(_empire) == null;
        string prefix = street ? "street_response" : "revolution_response", why = street ? null : revolution;
        string Run(bool repress) => street ? HarshRuleSystem.PlayerRespond(_empire, repress) : RevolutionSystem.PlayerRespond(_empire, repress);
        float half = (body.W - Gap) / 2f;
        Deed(body, 0f, body.H - 42f, half, "wheat", L(prefix + "_concede"), L(prefix + "_concede_tip"), why, () => Run(false), false);
        Deed(body, half + Gap, body.H - 42f, half, "shield", L(prefix + "_repress"), L(prefix + "_repress_tip"), why, () => Run(true));
    }

    private void DrawSpace(Pane body)
    {
        int level = SpaceRaceSystem.Level(_empire);
        float cell = (body.W - 2f * Gap) / 3f;
        for (int step = 1; step <= SpaceRaceSystem.Moon; step++)
        {
            SpaceFirstData first = SpaceRaceSystem.Firsts?.FirstOrDefault(item => item.kind == step);
            body.Tile((step - 1) * (cell + Gap), 0f, cell, 78f, step == SpaceRaceSystem.Moon ? "flag" : step == SpaceRaceSystem.Crewed ? "rocket" : "globe", SpaceRaceSystem.StepName(step),
                level >= step ? Pct(1f) : level == step - 1 ? Pct(SpaceRaceSystem.Progress(_empire) / 100f) : "—", level >= step ? ShellColors.Green : ShellColors.Muted,
                level >= step, level >= step - 1, null, first == null ? L("condition_space_open") : F("condition_space_first", first.name));
        }
        bool nuclear = NuclearDoctrineSystem.IsNuclearPower(_empire.CoreKingdom), renounced = NuclearDoctrineSystem.IsRenounced(_empire.CoreKingdom);
        body.Line(0f, 90f, body.W, "atom", L("condition_nuclear"), L(nuclear ? "condition_nuclear_yes" : renounced ? "condition_nuclear_renounced" : "condition_nuclear_no"),
            nuclear ? ShellColors.Orange : ShellColors.Muted, L("condition_nuclear_tip"));
        DrawProgram(body, body.H - 62f, NationalProgramSystem.Space);
    }

    private static readonly string[] ProgramIcons = { "tank", "rocket", "plane" };

    // 一项国策：图、名、今年花费、三格、加减
    private void DrawProgram(Pane pane, float y, int kind)
    {
        // 定的档、下回照几档拨款、眼下几档生效
        int level = NationalProgramSystem.Level(_empire, kind), target = NationalProgramSystem.Target(_empire, kind), active = NationalProgramSystem.Funded(_empire, kind);
        int cost = NationalProgramSystem.CostOf(_empire, kind, target);
        bool funded = !NationalProgramSystem.Short(_empire, kind);
        string note = target < level ? F("program_capped", target) : target > active ? F("program_pending", target) : null;
        Pane cell = pane.Cell(0f, y, pane.W, 62f);
        cell.Icon(ProgramIcons[kind], 10f, 17f);
        cell.Text(L("program_" + kind), 46f, 10f, 68f, 22f);
        cell.Text(level == 0 ? "—" : "-" + Money(cost), 46f, 33f, 68f, 20f, level == 0 ? ShellColors.Muted : funded ? ShellColors.Orange : ShellColors.Red, 14f);
        cell.Hit(0f, 0f, 112f, 62f, null, L("program_" + kind), L("program_" + kind + "_tip") + (funded ? "" : "\n" + L("program_unfunded").ColorString("#D98C8C")) + (note != null && funded ? "\n" + note : ""));
        const float from = 116f, square = 30f;
        float box = (pane.W - from - 2f * square - 32f) / 3f;
        void Step(float x, string mark, int next)
        {
            string why = NationalProgramSystem.Blocked(_empire, kind, next);
            cell.Button(mark, x, 16f, square, square, () => Act(NationalProgramSystem.Set(_empire, kind, next)), true, why == null, L("program_" + kind),
                why != null ? L(why) : next == 0 ? L("program_none") : F("program_cost", next, Money(NationalProgramSystem.CostOf(_empire, kind, next))));
        }
        Step(from, "−", level - 1);
        Step(pane.W - square - 10f, "+", level + 1);
        for (int i = 0; i < NationalProgramSystem.MaxLevel; i++)
        {
            float x = from + square + 6f + i * (box + 4f);
            cell.Fill(x, 20f, box, 22f, ShellColors.Trough);
            cell.Fill(x + 2f, 22f, box - 4f, 18f, i < level ? !funded ? ShellColors.Red : i < active ? ShellColors.Gold : ShellColors.Hex(0x6E5E34) : ShellColors.Hex(0x30332A));
        }
    }

    // ───────── 产业 ─────────
    private static readonly Color32[] Trades = { ShellColors.Hex(0xB08040), ShellColors.Hex(0x466482), ShellColors.Hex(0x7E4634), ShellColors.Hex(0x60784E), ShellColors.Hex(0x62625A) };

    private void DrawIndustry(Pane card)
    {
        var trades = CompanySystem.All.Where(company => CompanySystem.RealmOf(company) == _empire).GroupBy(company => company.sector)
            .Select(group => (sector: group.Key, worth: group.Sum(company => Mathf.Max(0.01f, CompanySystem.Worth(company))))).OrderByDescending(item => item.worth).ToList();
        if (trades.Count == 0)
        {
            card.Empty("loom", L("industry_no_houses"));
            return;
        }
        float total = trades.Sum(item => item.worth);
        var rows = trades.Take(trades.Count > 5 ? 4 : 5).Select(item => (name: CompanyNaming.SectorName(item.sector), icon: CompanyWindow.TradeIcon(item.sector), share: item.worth / total)).ToList();
        if (trades.Count > 5) rows.Add((L("condition_other_trades"), ShellArt.Icon("list"), trades.Skip(4).Sum(item => item.worth) / total));
        float side = card.Pie(rows.Select((row, i) => (row.share, Trades[i], (Sprite)null)).ToList(), 0f, Mathf.Max(0f, (card.H - 136f) / 2f), 31, 16, ShellArt.Icon("factory"));
        float left = side + 12f, each = card.H / 5f, most = rows.Max(row => row.share);
        for (int i = 0; i < rows.Count; i++)
        {
            float y = i * each + (each - 28f) / 2f;
            card.Fill(left, y + 1f, 4f, 26f, Trades[i]);
            card.Picture(rows[i].icon, left + 8f, y, 28f, 28f);
            card.Bar(left + 42f, y + 9f, card.W - left - 92f, 10f, (rows[i].share / most, Trades[i]));
            card.Text(Pct(rows[i].share), card.W - 46f, y, 46f, 28f, ShellColors.Text, 15f, TextAnchor.MiddleRight);
            card.Hit(left, y, card.W - left, 28f, () => CompanyWindow.OpenRealm(_empire, 4), rows[i].name, L("company_landscape_button"));
        }
    }
}
