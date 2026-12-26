using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GameLibrary;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Windows
{
    // 天下窗口(见 TianxiaSystem、Layer/TianxiaMap)：
    //   天下 = 版图(点图开国家)、天命、周期、诸家；诸家、法理、子天下、来朝、历代各一页；一览 = 各天下切换与改名；帝国 = 帝国列表窗口
    public partial class TianxiaWindow : ShellWindow<TianxiaWindow>, IShellRealm
    {
        private const string Main = "main", Houses = "houses", Cores = "cores", Tribute = "tribute", Dynasties = "dynasties", All = "all", Empires = "empires";
        private const int HousesPerPage = 18, RowsPerPage = 16;

        private static EmpireCore _selected;
        private string _page = Main;
        private int _turn;
        private Dictionary<Kingdom, int> _held = new();
        private List<KeyValuePair<Kingdom, int>> _houses = new();
        private int _total;
        private Kingdom _holder;
        private List<EmpireCore> _leads = new();

        public Kingdom ShellRealm => _holder;

        public static void Open(EmpireCore core)
        {
            _selected = TianxiaSystem.Lead(core);
            if (_selected == null) return;
            ScrollWindow.showWindow(nameof(TianxiaWindow));
        }

        protected override void OnOpen()
        {
            _page = Main;
            _turn = 0;
            RealmMiniMap.Invalidate();
            ClaimTargetMap.ForgetViews();
        }

        private void Prepare()
        {
            _leads = TianxiaSystem.Leads().OrderByDescending(lead => TianxiaSystem.Cities(lead).Count).ToList();
            _selected = TianxiaSystem.Lead(_selected);
            if (_selected == null || !EmpireCoreManager.EmpireCores.ContainsKey(_selected.id)) _selected = _leads.FirstOrDefault();
            _held = new Dictionary<Kingdom, int>();
            _total = 0;
            _holder = null;
            if (_selected != null)
            {
                (_held, _total) = TianxiaSystem.Holdings(_selected);
                _holder = TianxiaSystem.Holder(_selected);
            }
            _subs = SubTianxia.Of(_selected);
            _houses = _held.OrderByDescending(pair => pair.Key == _holder).ThenByDescending(pair => pair.Value).ToList();
        }

        private void Go(string page)
        {
            _page = page;
            _turn = 0;
            Refresh();
        }

        private void Turn(int page)
        {
            _turn = page;
            Refresh();
        }

        private RailNavItem Nav(string id, string key, string icon, int count = 0, UnityAction open = null) => new()
        {
            Id = id, Label = LM.Get(key), Icon = ShellArt.Icon(icon), Count = count > 0 ? count.ToString() : null, Open = open ?? (() => Go(id)), Leaves = open != null
        };

        protected override void DrawRail()
        {
            Prepare();
            var head = new RealmShell.RailHead
            {
                Centered = true, Icon = ShellArt.Icon("sun"), Nation = ShellArt.Nation(_holder),
                Name = _selected == null ? LM.Get("tianxia_label") : TianxiaSystem.Name(_selected),
                Line = _holder != null ? $"{LM.Get("tianxia_holder_mark")} {_holder.GetKingdomName()}" : LM.Get("tianxia_vacant_short"),
                Facts = _selected == null ? null : Facts(_selected)
            };
            if (_holder != null)
            {
                Kingdom holder = _holder;
                head.Foot = new List<(Sprite, string, UnityAction, string)>
                {
                    (KingdomFlagSystem.FlagPicture(holder) ?? KingdomFlagSystem.BadgePicture(holder), LM.Get("tianxia_holder_mark") + " ›", () => OpenHouse(holder),
                        holder.GetKingdomFullName())
                };
            }
            Shell.DrawRail(head, _page, _selected == null ? new[] { Nav(Empires, "tianxia_nav_empires", "crown", 0, OpenEmpires) } : new[]
            {
                Nav(Main, "tianxia_label", "sun"), Nav(Houses, "tianxia_houses_count", "banners", _held.Count),
                Nav(Cores, "tianxia_metric_titles", "title", TianxiaSystem.Members(_selected).Count),
                Nav(Subs, "tianxia_nav_subs", "envoy", _subs.Count),
                Nav(Tribute, "tianxia_metric_tributaries", "hands", TianxiaSystem.Tributaries(_selected).Count),
                Nav(Dynasties, "tianxia_nav_dynasties", "tablet", _selected.mandate_history?.Count ?? 0),
                Nav(All, "tianxia_nav_all", "list", _leads.Count), Nav(Empires, "tianxia_nav_empires", "crown", 0, OpenEmpires)
            });
        }

        private static void OpenEmpires() => ScrollWindow.showWindow(nameof(EmpireListWindow));

        // 天命一句、天下标识、受命的规矩：都进左栏抬头的悬停
        private static string Facts(EmpireCore lead)
        {
            string id = TianxiaSystem.TianxiaId(lead);
            return TianxiaSystem.MandateText(lead) + (id != "" ? "\n" + string.Format(LM.Get("tianxia_id_label"), id) : "") + "\n" + Rule();
        }

        private static string Rule() => string.Format(LM.Get("tianxia_rule_hint"), $"{TianxiaSystem.ClaimShare:P0}", $"{TianxiaSystem.SealClaimShare:P0}",
            $"{TianxiaSystem.KeepShare:P0}", TianxiaSystem.MinMandateCities);

        protected override void DrawPage(Pane page)
        {
            if (_selected == null)
            {
                page.Empty("sun", LM.Get("tianxia_none_hint"));
                return;
            }
            float top = RealmShell.Head(page, global::System.Array.Empty<(string, bool, UnityAction)>(),
                ("city", string.Format(LM.Get("empire_cities_value"), _total), ShellColors.Text, null),
                ("banners", string.Format(LM.Get("tianxia_houses_value"), _held.Count), ShellColors.Text, null),
                ("sun", TianxiaSystem.PhaseName(TianxiaSystem.Phase(_selected)), PhaseColor(TianxiaSystem.Phase(_selected)), TianxiaSystem.MandateText(_selected)));
            float height = page.H - top;
            switch (_page)
            {
                case Houses: DrawHouses(page, top, height); break;
                case Cores: DrawCores(page, top, height); break;
                case Subs: DrawSubs(page, top, height); break;
                case Tribute: DrawTribute(page, top, height); break;
                case Dynasties: DrawDynasties(page, top, height); break;
                case All: DrawAll(page, top, height); break;
                default: DrawMain(page, top, height); break;
            }
        }

        private static Color32 PhaseColor(int phase) => phase switch
        {
            TianxiaSystem.Peace => ShellColors.Green,
            TianxiaSystem.Unrest => ShellColors.Orange,
            TianxiaSystem.Chaos => ShellColors.Red,
            _ => ShellColors.Muted
        };

        private float Share(Kingdom kingdom) => _total > 0 && _held.TryGetValue(kingdom, out int cities) ? cities / (float)_total : 0f;

        // ───────── 天下 ─────────
        private void DrawMain(Pane page, float top, float height)
        {
            const float upper = 444f, left = 630f;
            DrawMap(page.Card(0f, top, left, upper, LM.Get("empire_rail_territory"), "title", LM.Get("tianxia_map_hint")));
            float x = left + 8f, right = page.W - x;
            DrawMandate(page.Card(x, top, right, 252f, LM.Get("tianxia_mandate_short"), "sun", null, true));
            DrawPhase(page.Card(x, top + 260f, right, upper - 260f, LM.Get("tianxia_phase_label"), "calendar"));
            float below = top + upper + 8f;
            Pane card = page.Card(0f, below, page.W, page.H - below, LM.Get("tianxia_houses_count"), "banners", _held.Count.ToString());
            Grid(card, _houses.Take(6).ToList(), 2);
        }

        private void DrawMap(Pane card)
        {
            var cities = new HashSet<City>(TianxiaSystem.Cities(_selected));
            ShellMap.Cities(card, 0f, 0f, card.W, card.H, "tianxia:" + _selected.id, _held.Keys.ToList(), LM.Get("mini_map_zoom_hint"),
                city => cities.Contains(city) && city.kingdom != null ? ShellMap.Tone(city.kingdom, false) : (Color32?)null,
                city => cities.Contains(city) ? city.kingdom : null,
                city => _holder != null && city.kingdom == _holder && cities.Contains(city),
                city => cities.Contains(city) && city.kingdom?.capital == city ? KingdomFlagSystem.FlagPicture(city.kingdom) : null,
                city => city.kingdom == null ? city.name : $"{city.kingdom.GetKingdomFullName()} · {city.name}",
                city => OpenHouse(city.kingdom));
        }

        private void DrawMandate(Pane card)
        {
            float share = _holder == null ? 0f : Share(_holder);
            var parts = new List<(float, Color32, Sprite)>();
            if (share > 0f) parts.Add((share, ShellArt.Nation(_holder), null));
            parts.Add((Mathf.Max(0.0001f, 1f - share), ShellColors.Blank, null));
            float side = card.Pie(parts, 0f, 14f, 34, 20, ShellArt.Icon("sun"));
            card.Text($"{share:P0}", 0f, side + 16f, side, 24f, ShellColors.Gold, 18f, TextAnchor.MiddleCenter);
            card.Hit(0f, 14f, side, side + 26f, null, LM.Get("tianxia_kpi_share"), Rule());
            float x = side + 14f, width = card.W - x;
            if (_holder == null)
            {
                int phase = TianxiaSystem.Phase(_selected);
                card.Text(LM.Get("tianxia_vacant_short"), x, 0f, width, 30f, ShellColors.Muted, 20f);
                card.Text(phase == TianxiaSystem.Minor ? string.Format(LM.Get("tianxia_minor_hint"), TianxiaSystem.MinMandateCities)
                    : TianxiaSystem.MandateText(_selected), x, 38f, width, 110f, ShellColors.Muted, 15f, TextAnchor.UpperLeft, true);
                return;
            }
            Empire empire = _holder.GetEmpire();
            PersonView ruler = MilitaryRegency.LeaderOf(_holder);
            card.Avatar(ruler.Alive ? ruler : default, x, 0f, 48f, null, ruler.Alive ? () => ShellPeople.Open(ruler) : null);
            card.Text(_holder.GetKingdomName(), x + 56f, 0f, width - 56f, 26f, ShellColors.Gold, 20f);
            card.Text(ruler.Alive ? ruler.Name : LM.Get("office_vacant"), x + 56f, 26f, width - 56f, 20f, ShellColors.Muted, 14f);
            float y = 56f;
            if (empire != null)
            {
                int legitimacy = empire.Legitimacy;
                card.Meter(x, y, width, "imperial_seal", LM.Get("empire_list_metric_legitimacy"), legitimacy / 100f, ShellColors.Gold, legitimacy.ToString(), 40f, 34f);
                float pressure = DynasticCycleSystem.GetPressure(empire);
                card.Meter(x, y + 30f, width, "heat_flag", LM.Get("tianxia_metric_pressure"), pressure / 100f, ShellColors.Against, $"{pressure:0}", 40f, 34f);
                y += 60f;
            }
            int grace = UnificationSystem.GraceYearsLeft(_holder);
            card.Line(x, y, width, "wheat", LM.Get("tianxia_metric_grace"), grace >= 0 ? string.Format(LM.Get("tianxia_years_value"), grace) : "—",
                grace >= 0 ? ShellColors.Green : ShellColors.Muted);
            y += 30f;
            PartyIdeology? school = CliqueSystem.OfficialSchool(empire);
            if (school != null)
                card.Line(x, y, width, ShellArt.Emblem(school.Value, empire.GetCulture()), LM.Get("tianxia_school"), PartySystem.GetIdeologyName(school.Value), ShellColors.Cyan);
        }

        private void DrawPhase(Pane card)
        {
            int phase = TianxiaSystem.Phase(_selected);
            if (phase == TianxiaSystem.Minor)
            {
                card.Icon("peaks", card.W / 2f - 28f, 12f, 56f, true);
                card.Text(TianxiaSystem.PhaseName(phase), 0f, 70f, card.W, 24f, ShellColors.Muted, 18f, TextAnchor.MiddleCenter);
                card.Hit(0f, 0f, card.W, card.H, null, TianxiaSystem.PhaseName(phase), string.Format(LM.Get("tianxia_minor_hint"), TianxiaSystem.MinMandateCities));
                return;
            }
            var steps = new[] { (TianxiaSystem.Chaos, "swords"), (TianxiaSystem.Peace, "wheat"), (TianxiaSystem.Unrest, "heat_flag") };
            float part = card.W / 3f;
            for (int i = 0; i < steps.Length; i++)
            {
                (int at, string icon) = steps[i];
                bool on = at == phase;
                float size = on ? 56f : 28f;
                card.Icon(icon, i * part + (part - size) / 2f, 34f - size / 2f, size, !on);
                card.Text(TianxiaSystem.PhaseName(at), i * part, 66f, part, 24f, on ? PhaseColor(at) : ShellColors.Locked, on ? 18f : 16f, TextAnchor.MiddleCenter);
                if (i < 2) card.Text("›", (i + 1) * part - 10f, 20f, 20f, 28f, ShellColors.Muted, 18f, TextAnchor.MiddleCenter);
            }
            string since = _selected.tianxia_phase_since >= 0d
                ? string.Format(LM.Get("tianxia_years_value"), Date.getYearsSince(_selected.tianxia_phase_since)) : "";
            List<string> reasons = phase == TianxiaSystem.Unrest ? TianxiaSystem.ShakenReasons(_selected) : null;
            card.Text(reasons is { Count: > 0 } ? string.Join(" · ", reasons) : $"{TianxiaSystem.PhaseName(phase)} {since}", 0f, card.H - 26f, card.W, 24f,
                reasons is { Count: > 0 } ? ShellColors.Orange : ShellColors.Muted, 14f);
        }

        // 各家：旗、君主、国名、城数、占几成
        private void Grid(Pane card, List<KeyValuePair<Kingdom, int>> houses, int rows)
        {
            if (houses.Count == 0)
            {
                card.Empty("banners", LM.Get("empire_core_none"));
                return;
            }
            float width = (card.W - 12f) / 3f, tall = Mathf.Min(96f, (card.H - 6f * (rows - 1)) / rows);
            for (int i = 0; i < houses.Count; i++)
            {
                Kingdom kingdom = houses[i].Key;
                PersonView ruler = MilitaryRegency.LeaderOf(kingdom);
                Empire empire = kingdom.IsEmpire() ? kingdom.GetEmpire() : null;
                Pane cell = card.Cell(i % 3 * (width + 6f), i / 3 * (tall + 6f), width, tall, kingdom == _holder);
                cell.Flag(kingdom, 8f, (tall - 40f) / 2f, 56f);
                cell.Avatar(ruler.Alive ? ruler : default, 72f, (tall - 48f) / 2f, 48f);
                string cities = string.Format(LM.Get("empire_cities_value"), houses[i].Value);
                float wide = Pane.TextWidth(cities) + 4f, middle = tall / 2f;
                cell.Text(empire != null ? empire.GetEmpireFullName() : kingdom.GetKingdomName(), 128f, middle - 30f, width - 142f - wide, 22f, ShellColors.Text);
                cell.Text(cities, width - wide - 8f, middle - 30f, wide, 22f, ShellColors.Gold, 16f, TextAnchor.MiddleRight);
                cell.Text(ruler.Alive ? ruler.Name : LM.Get("office_vacant"), 128f, middle - 9f, width - 136f, 18f, ShellColors.Muted, 13f);
                float share = Share(kingdom);
                cell.Bar(128f, middle + 16f, width - 138f, 8f, (share, ShellArt.Nation(kingdom)));
                cell.Hit(0f, 0f, width, tall, () => OpenHouse(kingdom), kingdom.GetKingdomFullName(),
                    $"{LM.Get("tianxia_kpi_share")} {share:P0}\n{LM.Get("tianxia_metric_power")} {UIHelper.ShortCount(WarSituation.Power(kingdom))}");
            }
        }

        private void DrawHouses(Pane page, float top, float height)
        {
            int pages = Mathf.Max(1, (_houses.Count + HousesPerPage - 1) / HousesPerPage);
            _turn = Mathf.Clamp(_turn, 0, pages - 1);
            Pane card = page.Card(0f, top, page.W, height, LM.Get("tianxia_section_houses"), "banners", pages > 1 ? null : _houses.Count.ToString());
            card.Pager(card.W, -36f, _turn, pages, Turn);
            Grid(card, _houses.Skip(_turn * HousesPerPage).Take(HousesPerPage).ToList(), 6);
        }

        // ───────── 法理 ─────────
        private void DrawCores(Pane page, float top, float height)
        {
            List<EmpireCore> cores = TianxiaSystem.Members(_selected);
            Pane map = page.Card(0f, top, 560f, height, LM.Get("tianxia_section_cores"), "title", LM.Get("tianxia_core_map_hint"));
            CoreMap(map, 0f, 0f, map.W, map.H, "tianxia_cores:" + _selected.id, cores, null, OpenCore);
            Pane card = page.Card(568f, top, page.W - 568f, height, LM.Get("tianxia_cores_count"), "imperial_seal", cores.Count.ToString());
            Pane list = card.Scroll(0f, 0f, card.W, card.H, cores.Count * 106f - 6f, "tianxia_cores");
            for (int i = 0; i < cores.Count; i++)
            {
                EmpireCore core = cores[i];
                Empire owner = EmpireCoreManager.GetEmpires(core).FirstOrDefault(empire => !empire.IsArchived());
                City capital = core.GetCoreCapital();
                Pane cell = list.Cell(0f, i * 106f, list.W, 100f, core == _selected && cores.Count > 1);
                cell.Fill(2f, 2f, 5f, 96f, CoreColor(core));
                if (owner?.CoreKingdom != null) cell.Flag(owner.CoreKingdom, 14f, 10f, 56f);
                else cell.Icon("title", 28f, 14f, 28f, true);
                cell.Text(EmpireCoreManager.GetStatusDisplayName(core), 80f, 8f, cell.W - 90f, 22f, ShellColors.Gold);
                cell.Text(string.Format(LM.Get("tianxia_core_owner"), owner != null ? owner.GetEmpireFullName() : LM.Get("tianxia_core_unclaimed"),
                    capital?.data != null && !capital.isRekt() ? capital.name : "—"), 80f, 30f, cell.W - 90f, 20f, ShellColors.Muted, 14f);
                string culture = CultureService.IsValidCulture(core.default_culture) ? core.default_culture.GetCultureTranslate() : "—";
                float part = (cell.W - 20f) / 4f;
                cell.IconText("city", EmpireCoreManager.GetCities(core).Count.ToString(), 14f, 62f, null, 15f, part);
                cell.IconText("title", EmpireCoreManager.GetTitles(core).Count.ToString(), 14f + part, 62f, null, 15f, part);
                cell.IconText("open_book", culture, 14f + 2f * part, 62f, null, 15f, part - 33f);
                cell.IconText("calendar", HistoryDateFormatter.GetYear(core.create_timestamp), 14f + 3f * part, 62f, ShellColors.Muted, 14f, part - 33f);
                cell.Hit(0f, 0f, cell.W, 100f, () => OpenCore(core));
            }
        }

        internal static Color32 CoreColor(EmpireCore core)
        {
            Color? color = EmpireCoreManager.GetColorTitle(core)?.getColor()?.getColorMain();
            return color.HasValue ? ShellColors.Shade(color.Value, 0.85f) : ShellColors.Neutral;
        }

        // 各帝国法理着色的图；picked 描金边
        internal static void CoreMap(Pane pane, float x, float y, float width, float height, string key, ICollection<EmpireCore> cores, EmpireCore picked,
            global::System.Action<EmpireCore> pick)
        {
            var colors = cores.ToDictionary(core => core, CoreColor);
            var seats = new Dictionary<City, EmpireCore>();
            foreach (EmpireCore core in cores)
                // 几家共一座首府的，旗画现有帝国的那家
                if (EmpireCoreManager.GetRepresentativeCity(core) is City seat &&
                    (!seats.ContainsKey(seat) || EmpireCoreManager.GetEmpires(core).Any(empire => !empire.IsArchived()))) seats[seat] = core;
            IEnumerable<Kingdom> focus = (picked != null ? new[] { picked } : cores).SelectMany(EmpireCoreManager.EnumerateCities)
                .Select(city => city.kingdom).Where(kingdom => kingdom != null).Distinct().ToList();
            ShellMap.Cities(pane, x, y, width, height, key, focus, LM.Get("mini_map_zoom_hint"),
                city => city.GetEmpireCore() is EmpireCore core && colors.TryGetValue(core, out Color32 color) ? color : (Color32?)null,
                city => city.GetEmpireCore(), city => picked != null && city.GetEmpireCore() == picked,
                city => seats.TryGetValue(city, out EmpireCore core) && EmpireCoreManager.GetEmpires(core).FirstOrDefault(empire => !empire.IsArchived())?.CoreKingdom is Kingdom owner
                    ? KingdomFlagSystem.FlagPicture(owner) : null,
                city => city.GetEmpireCore() is EmpireCore core ? $"{EmpireCoreManager.GetDisplayName(core)} · {city.name}" : city.name,
                city =>
                {
                    if (city.GetEmpireCore() is EmpireCore core) pick(core);
                });
        }

        internal static void OpenCore(EmpireCore core)
        {
            if (core == null) return;
            EmpireCraftMetaTypeLibrary.selected_empireCore = core;
            ScrollWindow.showWindow(nameof(EmpireCoreWindow));
        }

        // ───────── 来朝 ─────────
        private void DrawTribute(Pane page, float top, float height)
        {
            List<Kingdom> tributaries = TianxiaSystem.Tributaries(_selected);
            Pane card = page.Card(0f, top, page.W, height, LM.Get("tianxia_section_tributaries"), "envoy", tributaries.Count.ToString());
            if (tributaries.Count == 0)
            {
                card.Empty("envoy", LM.Get("tianxia_no_tributaries"));
                return;
            }
            float width = (card.W - 26f) / 3f;
            Pane list = card.Scroll(0f, 0f, card.W, card.H, (tributaries.Count + 2) / 3 * 82f, "tianxia_tribute");
            for (int i = 0; i < tributaries.Count; i++)
            {
                Kingdom kingdom = tributaries[i];
                PersonView ruler = MilitaryRegency.LeaderOf(kingdom);
                Pane cell = list.Cell(i % 3 * (width + 6f), i / 3 * 82f, width, 76f);
                cell.Flag(kingdom, 8f, 18f, 56f);
                cell.Avatar(ruler.Alive ? ruler : default, 72f, 14f, 48f);
                cell.Text(kingdom.GetKingdomName(), 128f, 16f, width - 136f, 22f);
                cell.Text($"{(ruler.Alive ? ruler.Name : LM.Get("office_vacant"))} · {string.Format(LM.Get("tianxia_tributary_detail"), kingdom.cities?.Count ?? 0)}",
                    128f, 39f, width - 136f, 20f, ShellColors.Muted, 14f);
                cell.Hit(0f, 0f, width, 76f, () => OpenHouse(kingdom));
            }
        }

        // ───────── 历代共主 ─────────
        private void DrawDynasties(Pane page, float top, float height)
        {
            List<MandateRecord> history = Enumerable.Reverse(_selected.mandate_history ?? new List<MandateRecord>()).ToList();
            int pages = Mathf.Max(1, (history.Count + RowsPerPage - 1) / RowsPerPage);
            _turn = Mathf.Clamp(_turn, 0, pages - 1);
            Pane card = page.Card(0f, top, page.W, height, LM.Get("tianxia_section_history"), "tablet", pages > 1 ? null : history.Count.ToString());
            card.Pager(card.W, -36f, _turn, pages, Turn);
            if (history.Count == 0)
            {
                card.Empty("tablet", LM.Get("tianxia_mandate_never"));
                return;
            }
            double first = history[history.Count - 1].claimed_at, now = World.world.getCurWorldTime(), span = global::System.Math.Max(1d, now - first);
            float row = 0f;
            foreach (MandateRecord record in history.Skip(_turn * RowsPerPage).Take(RowsPerPage))
            {
                bool current = record.lost_at < 0d;
                Kingdom kingdom = World.world.kingdoms.get(record.kingdom_id);
                bool living = kingdom?.data != null && !kingdom.isRekt();
                Pane cell = card.Cell(0f, row, card.W, 34f, current);
                if (living) cell.Flag(kingdom, 8f, 3f, 39f);
                else cell.Icon("tablet", 14f, 3f, 28f, true);
                cell.Text(string.IsNullOrWhiteSpace(record.dynasty) ? record.kingdom_name : $"{record.kingdom_name} · {record.dynasty}", 56f, 0f, 250f, 34f,
                    current ? ShellColors.Gold : ShellColors.Text);
                // 这一家在整段历史里占哪一截
                float from = (float)((record.claimed_at - first) / span), to = (float)(((current ? now : record.lost_at) - first) / span);
                cell.Fill(316f, 12f, 400f, 10f, ShellColors.Trough);
                cell.Fill(316f + from * 400f, 12f, Mathf.Max(3f, (to - from) * 400f), 10f, living ? ShellArt.Nation(kingdom) : ShellColors.Neutral);
                cell.Text($"{HistoryDateFormatter.GetYear(record.claimed_at)} — {(current ? LM.Get("tianxia_until_now") : HistoryDateFormatter.GetYear(record.lost_at))}",
                    730f, 0f, card.W - 740f, 34f, ShellColors.Muted, 14f, TextAnchor.MiddleRight);
                if (living) cell.Hit(0f, 0f, card.W, 34f, () => OpenHouse(kingdom));
                row += 39f;
            }
        }

        // ───────── 一览与改名 ─────────
        private void DrawAll(Pane page, float top, float height)
        {
            EmpireCore lead = _selected;
            Pane card = page.Card(0f, top, 620f, height, LM.Get("tianxia_section_all"), "list", _leads.Count.ToString());
            Pane list = card.Scroll(0f, 0f, card.W, card.H, _leads.Count * 56f, "tianxia_all");
            for (int i = 0; i < _leads.Count; i++)
            {
                EmpireCore target = _leads[i];
                Kingdom holder = TianxiaSystem.Holder(target);
                Pane cell = list.Cell(0f, i * 56f, list.W, 50f, target == lead);
                if (ColorUtility.TryParseHtmlString(TianxiaMap.HexOf(target), out Color color)) cell.Fill(2f, 2f, 5f, 46f, color);
                if (holder != null) cell.Flag(holder, 14f, 8f, 48f);
                else cell.Icon("sun", 24f, 11f, 28f, true);
                cell.Text(TianxiaSystem.Name(target), 74f, 4f, 250f, 22f, target == lead ? ShellColors.Gold : ShellColors.Text);
                cell.Text(holder != null ? holder.GetKingdomName() : LM.Get("tianxia_vacant_short"), 74f, 26f, 250f, 18f, ShellColors.Muted, 13f);
                int phase = TianxiaSystem.Phase(target);
                cell.Text(TianxiaSystem.PhaseName(phase), 330f, 0f, 80f, 50f, PhaseColor(phase));
                cell.IconText("city", TianxiaSystem.Cities(target).Count.ToString(), 430f, 11f);
                cell.Hit(0f, 0f, cell.W, 50f, () =>
                {
                    _selected = target;
                    Refresh();
                });
            }
            Pane edit = page.Card(628f, top, page.W - 628f, height, TianxiaSystem.Name(lead), "brush", null, true);
            edit.Text(LM.Get("tianxia_name_input"), 0f, 0f, edit.W, 24f, ShellColors.Muted, 14f);
            edit.Input(0f, 26f, edit.W, 34f, TianxiaSystem.Name(lead), null, value =>
            {
                TianxiaSystem.Rename(lead, value);
                Refresh();
            });
            // 天下基名：普世之名、唯一合法政府国号所用(见 RealmNamingSystem)
            edit.Text(LM.Get("tianxia_base_input"), 0f, 72f, edit.W, 24f, ShellColors.Muted, 14f);
            edit.Input(0f, 98f, edit.W, 34f, RealmNamingSystem.TianxiaBaseName(lead), null, value =>
            {
                RealmNamingSystem.SetTianxiaBase(lead, value);
                Refresh();
            });
            edit.Line(0f, 150f, edit.W, "title", LM.Get("tianxia_cores_count"), TianxiaSystem.Members(lead).Count.ToString());
            edit.Line(0f, 182f, edit.W, "city", LM.Get("empire_core_cities_count"), _total.ToString());
            edit.Line(0f, 214f, edit.W, "banners", LM.Get("tianxia_houses_count"), _held.Count.ToString());
            edit.Line(0f, 246f, edit.W, "tablet", LM.Get("tianxia_dynasties_count"), (lead.mandate_history?.Count ?? 0).ToString());
        }

        internal static void OpenHouse(Kingdom kingdom)
        {
            if (kingdom?.data == null || kingdom.isRekt()) return;
            Empire empire = kingdom.GetEmpire();
            if (empire != null && empire.CoreKingdom != null && !empire.isRekt())
            {
                SelectedMetas.selected_kingdom = empire.CoreKingdom;
                EmpireCraftMetaTypeLibrary.selected_empire = empire;
                ScrollWindow.showWindow(nameof(EmpireWindow));
                return;
            }
            KingdomOverviewWindow.Open(kingdom);
        }
    }
}
