using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GameLibrary;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Windows
{
    // 王国法理：概况(辖地图、归属与上级、属城、沿革)、各城(改名)、亲疏、文化(各城占比、默认文化)、地名(各文化叫法)、旗色(颜色旗帜窗口)
    public class KingdomTitleWindow : ShellWindow<KingdomTitleWindow>, IShellRealm
    {
        private const string Overview = "overview", Cities = "cities", Affinity = "affinity", Culture = "culture", Names = "names", Colors = "colors";
        private const int CitiesPerPage = 12, HistoryPerPage = 5, CultureRows = 9;

        private string _page = Overview;
        private int _turn, _past;
        private string _selectedCulture;
        private bool _defaults, _pickingParent;
        private long _cityId = -1L;

        // 亲疏页各行的次序：翻到这页时按亲疏排好就不动，免得加减时两行对调、连点点到别的法理上
        private readonly List<long> _affinityOrder = new();

        // 「文化」页选中那座城的各文化，同上；换一座城重排
        private readonly List<string> _shareOrder = new();
        private long _shareCity = -1L;

        // 次序里没有的按现在的先后添在后面，再照记着的次序排
        internal static List<T> Keep<T, TKey>(List<T> items, List<TKey> order, Func<T, TKey> key)
        {
            foreach (T item in items)
                if (!order.Contains(key(item))) order.Add(key(item));
            return items.OrderBy(item => order.IndexOf(key(item))).ToList();
        }

        // 「地名」页里点了添加、还没输入名字的文化：空名字不进存档，窗口关掉前靠这个占个位置，输入了就转成正式记录
        private HashSet<string> _manualNameHistoryCultures = new();

        public KingdomTitle title { get; set; }

        public Kingdom ShellRealm => Holder;

        private Kingdom Holder => title?.main_kingdom != null && !title.main_kingdom.isRekt() ? title.main_kingdom : null;

        private List<City> Towns => title.city_list.Where(city => city != null && !city.isRekt())
            .OrderByDescending(city => city == title.title_capital).ThenBy(city => city.GetCityName()).ToList();

        protected override void OnOpen()
        {
            _page = Overview;
            Pick(EmpireCraftMetaTypeLibrary.selected_kingdomTitle);
            RealmMiniMap.Invalidate();
            ClaimTargetMap.ForgetViews();
        }

        private void Pick(KingdomTitle picked)
        {
            title = picked;
            _turn = _past = 0;
            _cityId = -1L;
            _affinityOrder.Clear();
            _shareOrder.Clear();
            _pickingParent = false;
            _manualNameHistoryCultures = new HashSet<string>();
            if (title?.data == null || title.isRekt()) return;
            EmpireCraftMetaTypeLibrary.selected_kingdomTitle = title;
            title.checkActive();
            title.isBeenControlled();
            _selectedCulture = CultureService.GetEffectiveTitleCulture(title);
        }

        private void Go(string page)
        {
            _page = page;
            _turn = 0;
            _affinityOrder.Clear();
            _shareOrder.Clear();
            Refresh();
        }

        // 法理颜色：原版色板任选一色，法理图层和铭牌随之变化。法理自己没有旗，铭牌上挂的是持有之国的圆徽，
        // 窗口左边照样挂那面旗看个样子(改旗到那一国的旗帜与颜色里改)
        internal static void OpenColors(KingdomTitle target)
        {
            if (target == null || target.isRekt() || target.data == null) return;
            MetaColorWindow.Open("kingdom_title_color", () => AssetManager.kingdom_colors_library,
                () => target.data.color_id,
                index => target.updateColor(AssetManager.kingdom_colors_library.list[index]),
                () => KingdomFlagSystem.TitleHolder(target));
        }

        // ───────── 左栏 ─────────
        protected override void DrawRail()
        {
            if (title?.data == null || title.isRekt())
            {
                Shell.DrawRail(new RealmShell.RailHead { Centered = true, Icon = ShellArt.Icon("title"), Nation = ShellArt.DefaultNation, Name = LM.Get("label_none") },
                    "", Array.Empty<RailNavItem>());
                return;
            }
            RailNavItem Nav(string id, string key, string icon, UnityAction open = null) => new()
                { Id = id, Label = LM.Get(key), Icon = ShellArt.Icon(icon), Open = open ?? (() => Go(id)), Leaves = open != null };
            Kingdom holder = Holder;
            WesternTitles.FiefKind kind = WesternTitles.TitleKind(title, out int fiefs);
            string facts = $"{LM.Get("kingdom_title_capital")} {title.title_capital?.GetCityName() ?? LM.Get("label_none")}\n" +
                           $"{LM.Get("kingdom_title_zones")} {title.countZones()}";
            // 封地：西方这块法理是公爵领、周制是封国，辖下的城是伯爵领、采邑(见 WesternTitles)
            if (kind != WesternTitles.FiefKind.None)
                facts = LM.Get(kind == WesternTitles.FiefKind.Caiyi ? "fief_fengguo" : "fief_duchy") + " · " +
                        $"{LM.Get(kind == WesternTitles.FiefKind.Caiyi ? "fief_caiyi" : "fief_county").Trim()} {fiefs} / {title.city_list.Count}\n" + facts;
            EmpireCore core = EmpireCoreManager.LawfulCoreOf(title);
            Shell.DrawRail(new RealmShell.RailHead
            {
                Centered = true, Flag = holder == null ? null : KingdomFlagSystem.FlagPicture(holder) ?? KingdomFlagSystem.BadgePicture(holder),
                Icon = holder == null ? ShellArt.Icon("title") : null, Nation = ShellArt.Nation(holder), Name = title.data.name ?? LM.Get("label_none"),
                Line = core != null ? string.Format(LM.Get("title_under_core"), EmpireCoreManager.GetDisplayName(core)) : LM.Get("title_no_core"), Facts = facts
            }, _page, new[]
            {
                Nav(Overview, "title_nav_overview", "title"), Nav(Cities, "title_nav_cities", "city"), Nav(Affinity, "title_nav_affinity", "road_connect"),
                Nav(Culture, "title_nav_culture", "open_book"), Nav(Names, "title_nav_names", "tablet"), Nav(Colors, "title_nav_colors", "banners", () => OpenColors(title))
            });
        }

        protected override void DrawPage(Pane page)
        {
            if (title?.data == null || title.isRekt())
            {
                page.Empty("title", LM.Get("label_none"));
                return;
            }
            string culture = CultureService.GetEffectiveTitleCulture(title);
            (string, string, Color32, string) lockFact = ("lock", LM.Get(title.data.culture_locked ? "title_locked" : "title_unlocked"),
                title.data.culture_locked ? ShellColors.Gold : ShellColors.Muted,
                LM.Get(title.data.culture_locked ? "kingdom_title_culture_locked" : "kingdom_title_culture_unlocked"));
            if (_page == Culture)
            {
                float down = RealmShell.Head(page, new (string, bool, UnityAction)[]
                {
                    (LM.Get("title_nav_cities"), !_defaults, () => { _defaults = false; Refresh(); }), (LM.Get("title_tab_default"), _defaults, () => { _defaults = true; Refresh(); }),
                    (LM.Get("culture_names"), false, () => Go(Names))
                }, ("open_book", Label(culture), ShellColors.Gold, LM.Get("kingdom_title_effective_culture")), lockFact);
                if (_defaults) DrawDefaultCulture(page, down, culture);
                else DrawCityCultures(page, down);
                return;
            }
            float top = RealmShell.Head(page, Array.Empty<(string, bool, UnityAction)>(),
                ("city", string.Format(LM.Get("empire_cities_value"), title.city_list.Count), ShellColors.Text, null),
                ("people", UIHelper.ShortCount(title.countPopulation()), ShellColors.Text, null),
                ("open_book", Label(culture), ShellColors.Gold, LM.Get("kingdom_title_effective_culture")));
            switch (_page)
            {
                case Cities: DrawCities(page, top); break;
                case Affinity: DrawAffinity(page, top); break;
                case Names: DrawNames(page, top, culture); break;
                default: DrawOverview(page, top); break;
            }
        }

        private static string Label(string culture) => CultureService.IsValidCulture(culture) ? culture.GetCultureTranslate() : LM.Get("label_none");

        private static Sprite Mark(string culture) => CultureIcons.Get(culture) ?? ShellArt.Icon("open_book");

        // 各文化的颜色：按文化清单的次序轮着取
        private static readonly Color32[] CultureTones =
        {
            ShellColors.Hex(0x8F3428), ShellColors.Hex(0x8A7434), ShellColors.Hex(0x3F5A8F), ShellColors.Hex(0x4E7F55), ShellColors.Hex(0x7A4F86), ShellColors.Hex(0x4A7F86),
            ShellColors.Hex(0xA0653A), ShellColors.Hex(0x66703C), ShellColors.Hex(0x7F4760), ShellColors.Hex(0x6A7078), ShellColors.Hex(0xA58B5E), ShellColors.Hex(0x35655C)
        };

        internal static Color32 CultureTone(string culture)
        {
            int index = 0;
            foreach (string key in CultureService.CultureKeys)
            {
                if (key == culture) return CultureTones[index % CultureTones.Length];
                index++;
            }
            return ShellColors.Neutral;
        }

        private static Color32 CultureText(string culture) => Color32.Lerp(CultureTone(culture), new Color32(255, 250, 235, 255), 0.45f);

        // ───────── 概况 ─────────
        private void DrawOverview(Pane page, float top)
        {
            const float left = 586f, upper = 412f;
            List<Kingdom> administrations = KingdomTitleRelationResolver.FindCurrentAdministrations(title);
            DrawMap(page.Card(0f, top, left, upper, LM.Get("title_land"), "title", LM.Get("title_map_hint")));
            DrawBelonging(page.Card(left + 8f, top, page.W - left - 8f, upper, LM.Get("title_belong"), "imperial_seal", null, true), administrations);

            float below = top + upper + 8f, lower = page.H - below;
            List<City> towns = Towns;
            WesternTitles.FiefKind kind = WesternTitles.TitleKind(title, out _);
            int pages = Mathf.Max(1, (towns.Count + CitiesPerPage - 1) / CitiesPerPage);
            _turn = Mathf.Clamp(_turn, 0, pages - 1);
            Pane card = page.Card(0f, below, 690f, lower, LM.Get(kind switch
            {
                WesternTitles.FiefKind.County => "fief_title_counties",
                WesternTitles.FiefKind.Caiyi => "fief_title_caiyi",
                _ => "kingdom_title_cities"
            }), "city", pages > 1 ? null : towns.Count.ToString());
            card.Pager(card.W, -36f, _turn, pages, turn => { _turn = turn; Refresh(); });
            float width = (card.W - 12f) / 3f, tall = (card.H - 18f) / 4f;
            for (int i = 0; i < CitiesPerPage && _turn * CitiesPerPage + i < towns.Count; i++)
            {
                City city = towns[_turn * CitiesPerPage + i];
                bool seat = city == title.title_capital;
                Pane cell = card.Cell(i % 3 * (width + 6f), i / 3 * (tall + 6f), width, tall, seat);
                cell.Icon("city", 8f, (tall - 28f) / 2f);
                cell.Text(WesternTitles.FiefName(city), 42f, 0f, width - 152f, tall, seat ? ShellColors.Gold : ShellColors.Text);
                cell.Text(UIHelper.ShortCount(city.getPopulationPeople()), width - 108f, 0f, 60f, tall, ShellColors.Muted, 14f, TextAnchor.MiddleRight);
                if (city.kingdom != null) cell.Flag(city.kingdom, width - 42f, (tall - 24f) / 2f, 34f);
                cell.Hit(0f, 0f, width, tall, () => MetaType.City.getAsset().selectAndInspect(city), WesternTitles.FiefName(city),
                    (seat ? LM.Get("kingdom_title_capital") + " · " : "") + (city.kingdom?.GetKingdomName() ?? LM.Get("label_none")));
            }
            DrawPast(page, 698f, below, page.W - 698f, lower, administrations);
        }

        private void DrawMap(Pane card)
        {
            var shared = new HashSet<City>(DeJureShareSystem.SharedCities(title));
            var tones = new Dictionary<KingdomTitle, Color32>();
            Color32 Tone(KingdomTitle of)
            {
                if (!tones.TryGetValue(of, out Color32 tone))
                    tones[of] = tone = ShellColors.Shade(ColorOf(of), of == title ? 0.95f : 0.5f);
                return tone;
            }
            List<Kingdom> focus = title.city_list.Where(city => city?.kingdom != null).Select(city => city.kingdom).Distinct().ToList();
            ShellMap.Cities(card, 0f, 0f, card.W, card.H, "title:" + title.id, focus,
                shared.Count > 0 ? string.Format(LM.Get("title_map_shared"), shared.Count) : LM.Get("mini_map_zoom_hint"),
                city => shared.Contains(city) ? ShellColors.Shade(Tone(title), 0.7f) : city.GetTitle() is KingdomTitle of && of.data != null ? Tone(of) : (Color32?)null,
                city => shared.Contains(city) ? "shared" : city.GetTitle(), city => city.GetTitle() == title,
                city => city.kingdom?.capital == city ? KingdomFlagSystem.FlagPicture(city.kingdom) : null,
                city => $"{city.GetTitle()?.data?.name ?? LM.Get("label_none")} · {city.GetCityName()}{(shared.Contains(city) ? " · " + LM.Get("title_shared") : "")}",
                city =>
                {
                    if (city.GetTitle() is not KingdomTitle other || other == title) return;
                    Pick(other);
                    Refresh();
                });
        }

        internal static Color32 ColorOf(KingdomTitle of)
        {
            ColorAsset color = of?.getColor();
            return color == null ? ShellColors.Neutral : (Color32)color.getColorMain();
        }

        private static string FormatPeerageName(Actor holder, Empire empire)
        {
            string peerageName = holder?.GetPeerageDisplayName() ?? "";
            string empireName = empire?.GetEmpireName() ?? "";
            if (string.IsNullOrWhiteSpace(empireName)) return peerageName;
            return string.IsNullOrWhiteSpace(peerageName) ? empireName : $"{empireName} · {peerageName}";
        }

        // 归属：持有者、授权的行政区、各国据有几城、上级帝国法理(含兼属)
        private void DrawBelonging(Pane card, List<Kingdom> administrations)
        {
            const float foot = 42f;
            List<KingdomTitleHolderRelation> holders = KingdomTitleRelationResolver.ResolveCurrentHolders(title);
            List<(Kingdom kingdom, int cities)> held = title.city_list.Where(city => city?.kingdom != null && !city.isRekt()).GroupBy(city => city.kingdom)
                .Select(group => (group.Key, group.Count())).OrderByDescending(item => item.Item2).ToList();
            EmpireCore lawful = EmpireCoreManager.LawfulCoreOf(title);
            List<EmpireCore> shared = DeJureShareSystem.SharedCores(title);
            Kingdom controller = title.control_kingdom;
            if (controller?.isRekt() == true || controller == title.main_kingdom || administrations.Contains(controller)) controller = null;
            List<EmpireCore> options = !_pickingParent ? new List<EmpireCore>()
                : EmpireCoreManager.EmpireCores.Values.Where(core => core != null && core != lawful && !shared.Contains(core)).OrderBy(EmpireCoreManager.GetDisplayName).ToList();

            float content = _pickingParent ? options.Count * 42f + 30f
                : Mathf.Max(1, holders.Count) * 74f + administrations.Count * 44f + (controller != null ? 44f : 0f) + 8f + held.Count * 32f + 34f +
                  Mathf.Max(1, shared.Count + (lawful != null ? 1 : 0)) * 44f;
            Pane list = card.Scroll(0f, 0f, card.W, card.H - foot, content, (_pickingParent ? "title_parents:" : "title_belong:") + title.id);
            float y = 0f, width = list.W;
            if (_pickingParent)
            {
                list.Text(LM.Get("title_pick_parent"), 0f, 0f, width, 24f, ShellColors.Muted, 14f);
                y = 30f;
                foreach (EmpireCore core in options)
                {
                    EmpireCore option = core;
                    Parent(list, y, width, core, null).Hit(0f, 0f, width, 36f, () =>
                    {
                        if (!DeJureShareSystem.ShareCore(title, option, true)) ActionLibrary.showWhisperTip("title_share_failed");
                        _pickingParent = false;
                        Refresh();
                    });
                    y += 42f;
                }
                card.Button(LM.Get("shell_back"), 0f, card.H - 34f, card.W, 34f, () => { _pickingParent = false; Refresh(); }, true);
                return;
            }

            if (holders.Count == 0)
            {
                list.Avatar(default, 0f, 0f, 64f);
                list.Text(LM.Get("kingdom_title_holder"), 78f, 10f, width - 78f, 22f, ShellColors.Muted, 14f);
                list.Text(LM.Get("label_vacant"), 78f, 32f, width - 78f, 22f, ShellColors.Orange);
                y = 74f;
            }
            foreach (KingdomTitleHolderRelation relation in holders)
            {
                // 持有人没有实体时(纯数据君主，见 TitleHolders)按人显示名字与头像
                Actor holder = relation.Holder;
                PersonView person = relation.Person.Exists ? relation.Person : holder != null ? PersonView.Of(holder) : default;
                bool vacant = holder == null && !person.Exists;
                list.Avatar(person, 0f, y, 64f, null, vacant ? null : () => ShellPeople.Open(person));
                list.Text(LM.Get(relation.Unlanded ? "kingdom_title_unlanded_holder" : "kingdom_title_holder"), 78f, y + 2f, width - 78f, 20f, ShellColors.Muted, 14f);
                list.Text(vacant ? LM.Get("label_vacant") : holder?.getName() ?? person.Name, 78f, y + 22f, width - 78f, 22f, vacant ? ShellColors.Orange : ShellColors.Gold, 18f);
                list.Text(holder != null ? FormatPeerageName(holder, relation.Empire) : "", 78f, y + 44f, width - 78f, 19f, ShellColors.Purple, 14f);
                y += 74f;
            }
            foreach ((Kingdom kingdom, string note) in administrations.Select(kingdom => (kingdom, kingdom.GetKingdomTypeSuffixText()))
                         .Concat(controller == null ? Array.Empty<(Kingdom, string)>() : new[] { (controller, LM.Get("kingdom_title_controller")) }))
            {
                Kingdom realm = kingdom;
                Pane row = list.Cell(0f, y, width, 38f);
                row.Flag(kingdom, 8f, 4f, 42f);
                float wide = Pane.TextWidth(note, 14f) + 4f;
                row.Text(kingdom.GetKingdomFullName(), 58f, 0f, width - 74f - wide, 38f);
                row.Text(note, width - wide - 8f, 0f, wide, 38f, kingdom == controller ? ShellColors.Red : ShellColors.Muted, 14f, TextAnchor.MiddleRight);
                row.Hit(0f, 0f, width, 38f, () => MetaType.Kingdom.getAsset().selectAndInspect(realm),
                    LM.Get(kingdom == controller ? "kingdom_title_controller" : "kingdom_title_administration"));
                y += 44f;
            }
            list.Fill(0f, y, width, 2f, ShellColors.Rule);
            y += 8f;
            foreach ((Kingdom kingdom, int cities) in held)
            {
                Kingdom realm = kingdom;
                list.Flag(kingdom, 0f, y + 3f, 32f);
                list.Text(kingdom.GetKingdomName(), 40f, y, 84f, 28f, ShellColors.Text, 15f);
                list.Bar(130f, y + 9f, width - 190f, 10f, (cities / (float)Mathf.Max(1, title.city_list.Count), ShellArt.Nation(kingdom)));
                list.Text(string.Format(LM.Get("empire_cities_value"), cities), width - 54f, y, 54f, 28f, ShellColors.Text, 15f, TextAnchor.MiddleRight);
                list.Hit(0f, y, width, 28f, () => MetaType.Kingdom.getAsset().selectAndInspect(realm));
                y += 32f;
            }
            list.Text(LM.Get("title_parents"), 0f, y + 4f, width, 24f, ShellColors.Muted, 14f);
            y += 34f;
            if (lawful != null)
            {
                Pane row = Parent(list, y, width, lawful, null);
                row.Icon("imperial_seal", width - 36f, 4f);
                row.Hit(0f, 0f, width, 36f, () => TianxiaWindow.OpenCore(lawful));
                y += 44f;
            }
            else if (shared.Count == 0) list.Text(LM.Get("title_no_core"), 0f, y, width, 36f, ShellColors.Muted);
            foreach (EmpireCore core in shared)
            {
                EmpireCore parent = core;
                Pane row = Parent(list, y, width, core, LM.Get("title_shared"));
                row.Hit(0f, 0f, width - 36f, 36f, () => TianxiaWindow.OpenCore(parent));
                row.Square(width - 32f, 5f, "×", () =>
                {
                    City seat = parent.GetCoreCapital();
                    DeJureShareSystem.UnshareCore(title, parent);
                    if (DeJureShareSystem.SeatNote(parent, seat, title) is { Length: > 0 } note)
                        WorldTip.showNow(string.Format(LM.Get("core_share_removed"), title.data.name, EmpireCoreManager.GetDisplayName(parent)) + note, false, "top", 3f);
                    Refresh();
                }, LM.Get("title_unshare"));
                y += 44f;
            }
            float button = (card.W - 8f) / 2f;
            card.Button(LM.Get("title_add_parent"), 0f, card.H - 34f, button, 34f, () => { _pickingParent = true; Refresh(); }, true,
                shared.Count < DeJureShareSystem.CoreShareLimit, LM.Get("title_add_parent"), LM.Get("title_add_parent_hint"));
            card.Button(LM.Get("empire_list_open_core"), button + 8f, card.H - 34f, button, 34f, () => TianxiaWindow.OpenCore(lawful), false, lawful != null);
        }

        private static Pane Parent(Pane list, float y, float width, EmpireCore core, string note)
        {
            Pane row = list.Cell(0f, y, width, 36f);
            Kingdom owner = EmpireCoreManager.GetEmpires(core).FirstOrDefault(empire => !empire.IsArchived())?.CoreKingdom;
            if (owner != null) row.Flag(owner, 8f, 4f, 40f);
            else row.Icon("title", 14f, 4f, 28f, true);
            row.Text(EmpireCoreManager.GetDisplayName(core), 56f, 0f, width - 150f, 36f);
            if (note != null) row.Text(note, width - 96f, 0f, 56f, 36f, ShellColors.Muted, 14f, TextAnchor.MiddleRight);
            return row;
        }

        private static string FormatPeriod(double start, double end) =>
            $"{(start > 0 ? HistoryDateFormatter.GetYear(start) : LM.Get("kingdom_title_unknown_date"))} — {(end < 0 ? LM.Get("kingdom_title_current") : HistoryDateFormatter.GetYear(end))}";

        // 沿革：历代封国与行政区，新的在前；创建的国家排在最后
        private void DrawPast(Pane page, float x, float y, float width, float height, List<Kingdom> administrations)
        {
            if (Holder != null) title.RecordJurisdiction(title.main_kingdom, KingdomTitle.JurisdictionHolder);
            foreach (Kingdom administration in administrations) title.RecordJurisdiction(administration, KingdomTitle.JurisdictionAdministration);
            var rows = new List<(Kingdom live, string name, string period, string relation, bool current)>();
            foreach (KingdomTitleJurisdictionRecord record in (title.data.jurisdiction_history ?? new List<KingdomTitleJurisdictionRecord>())
                         .Where(record => record != null).OrderByDescending(record => record.start_time))
            {
                Kingdom live = World.world.kingdoms.get(record.kingdom_id);
                if (live?.isRekt() == true) live = null;
                string name = live?.GetKingdomFullName();
                if (string.IsNullOrWhiteSpace(name)) name = string.IsNullOrWhiteSpace(record.kingdom_name) ? LM.Get("label_none") : record.kingdom_name;
                rows.Add((live, name, FormatPeriod(record.start_time, record.end_time),
                    LM.Get(record.relation == KingdomTitle.JurisdictionAdministration ? "kingdom_title_history_administration" : "kingdom_title_history_holder"), record.end_time < 0));
            }
            if (!string.IsNullOrWhiteSpace(title.data.founder_kingdom_name) &&
                title.data.jurisdiction_history?.Any(record => record?.kingdom_id == title.data.founder_kingdom_id) != true)
                rows.Add((null, title.data.founder_kingdom_name, title.data.timestamp_established_time > 0
                    ? HistoryDateFormatter.GetYear(title.data.timestamp_established_time) : LM.Get("kingdom_title_unknown_date"), LM.Get("kingdom_title_history_founder"), false));
            int pages = Mathf.Max(1, (rows.Count + HistoryPerPage - 1) / HistoryPerPage);
            _past = Mathf.Clamp(_past, 0, pages - 1);
            Pane card = page.Card(x, y, width, height, LM.Get("title_past"), "tablet");
            card.Pager(card.W, -36f, _past, pages, turn => { _past = turn; Refresh(); });
            if (rows.Count == 0) card.Empty("tablet", LM.Get("label_none"));
            float tall = card.H / HistoryPerPage;
            for (int i = 0; i < HistoryPerPage && _past * HistoryPerPage + i < rows.Count; i++)
            {
                var row = rows[_past * HistoryPerPage + i];
                float at = i * tall;
                if (row.live != null) card.Flag(row.live, 0f, at + 5f, 36f);
                else card.Icon("tablet", 4f, at + 4f, 28f, true);
                card.Text(row.name, 44f, at, card.W - 44f, 20f, row.current ? ShellColors.Gold : ShellColors.Text, 15f);
                card.Text(row.period, 44f, at + 19f, card.W - 44f, 17f, ShellColors.Muted, 13f);
                Kingdom target = row.live;
                card.Hit(0f, at, card.W, tall, target == null ? null : () => MetaType.Kingdom.getAsset().selectAndInspect(target), row.name, $"{row.relation}\n{row.period}");
            }
        }

        // ───────── 各城 ─────────
        private void DrawCities(Pane page, float top)
        {
            List<City> towns = Towns;
            Pane card = page.Card(0f, top, page.W, page.H - top, LM.Get("kingdom_title_cities"), "city", towns.Count.ToString());
            if (towns.Count == 0) card.Empty("city", LM.Get("label_none"));
            Pane list = card.Scroll(0f, 0f, card.W, card.H, towns.Count * 50f, "title_cities:" + title.id);
            for (int i = 0; i < towns.Count; i++)
            {
                City city = towns[i];
                bool seat = city == title.title_capital;
                Pane row = list.Cell(0f, i * 50f, list.W, 44f, seat);
                row.Icon(seat ? "palace" : "city", 10f, 8f);
                row.Text(WesternTitles.FiefName(city), 46f, 0f, 150f, 44f, seat ? ShellColors.Gold : ShellColors.Text);
                row.Hit(0f, 0f, 200f, 44f, () => MetaType.City.getAsset().selectAndInspect(city), WesternTitles.FiefName(city), seat ? LM.Get("kingdom_title_capital") : null);
                row.Input(206f, 6f, 190f, 32f, city.data.name, LM.Get("kingdom_title_city_name"), value => CityNameChange(city, value));
                row.IconText("people", UIHelper.ShortCount(city.getPopulationPeople()), 420f, 8f);
                string main = CultureService.GetMainCulture(city);
                row.IconText(Mark(main), Label(main), 540f, 8f, CultureText(main), 16f, 100f);
                if (city.kingdom == null) continue;
                Kingdom realm = city.kingdom;
                row.Flag(realm, 690f, 6f, 44f);
                row.Text(realm.GetKingdomFullName(), 742f, 0f, list.W - 752f, 44f, ShellColors.Text);
                row.Hit(690f, 0f, list.W - 694f, 44f, () => MetaType.Kingdom.getAsset().selectAndInspect(realm));
            }
        }

        // ───────── 亲疏(见 TitleAffinitySystem)：上面是同系各块的排位，下面相邻各块一行写明是哪一档、管出什么，翻到这页时亲的在前；
        // 点图标即固定，再点恢复自动；分数与分项在悬停里(画法见 TitleBondView) ─────────
        private void DrawAffinity(Pane page, float top)
        {
            TitleAffinitySystem.Fresh();
            List<(KingdomTitle other, TitleAffinitySystem.Parts parts)> near = TitleAffinitySystem.Neighbours(title).Select(item => (item.title, item.parts)).ToList();
            near = Keep(near, _affinityOrder, item => item.other.id);
            DrawRank(page.Card(0f, top, page.W, 102f, LM.Get("title_importance"), "crown", LM.Get("title_rank_hint"), true));
            Pane card = page.Card(0f, top + 110f, page.W, page.H - top - 110f, LM.Get("title_affinity"), "road_connect", LM.Get("title_bond_hint"));
            if (near.Count == 0) card.Empty("road_connect", LM.Get("label_none"));
            Pane list = card.Scroll(0f, 0f, card.W, card.H, near.Count * 48f, "title_affinity:" + title.id);
            for (int i = 0; i < near.Count; i++)
            {
                (KingdomTitle next, TitleAffinitySystem.Parts parts) = near[i];
                TitleBond bond = TitleAffinitySystem.Bond(parts);
                Pane row = list.Cell(0f, i * 48f, list.W, 42f);
                Swatch(row, 12f, 12f, next);
                row.Text(next.data.name, 40f, 0f, 130f, 42f);
                row.Text(TitleBondView.Label(bond), 176f, 0f, 100f, 42f, TitleBondView.Tint(bond));
                float x = 286f, choice = list.W - 234f;
                // 隔着长城、不接壤、各是地区中心的同系宣称得了，拼不进一个省
                if (TitleAffinitySystem.CanMerge(parts) && !(TitleImportanceSystem.IsCentre(title) && TitleImportanceSystem.IsCentre(next))) x += row.IconText("governance", LM.Get("title_bond_effect_province"), x, 7f, null, 15f) + 18f;
                if (bond == TitleBond.Kin) row.IconText("flag", LM.Get("title_bond_effect_claim"), x, 7f, null, 15f);
                row.Hit(0f, 0f, choice - 8f, 42f, () => { Pick(next); Refresh(); }, title.data.name + " · " + next.data.name + "  " + TitleBondView.Score(parts),
                    TitleBondView.Detail(parts));
                TitleBondView.Choice(row, choice, 5f, 60f, 32f, parts, value =>
                {
                    TitleAffinitySystem.Pin(title, next, value);
                    Refresh();
                }, (cell, action, head, body) => cell.Hit(0f, 0f, cell.W, cell.H, action, head, body));
                if (parts.pinned) row.Icon("lock", list.W - 36f, 7f);
            }
        }

        private static void Swatch(Pane pane, float x, float y, KingdomTitle of)
        {
            pane.Fill(x, y, 18f, 18f, ShellColors.Edge);
            pane.Fill(x + 2f, y + 2f, 14f, 14f, ColorOf(of));
        }

        // 同系各块按名次排开，地区中心带冠：点哪块哪块设为地区中心，再点撤掉。排不下的省去后面的，自己那块总在
        private void DrawRank(Pane card)
        {
            List<KingdomTitle> rank = TitleImportanceSystem.Rank(title);
            // 右边写明省名、国号各取哪个：上面有帝国法理的，国号先取它；没有的取起家这块，这块是地名才取同系第 1(见 RealmNamingSystem.Founding)
            EmpireCore core = RealmNamingSystem.NameCore(title);
            string none = LM.Get("label_none"), first = LM.Get("title_rank_first"), seat = EmpireCoreManager.GetHomeCity(core)?.GetCityName();
            string empireName = core != null ? RealmNamingSystem.CoreName(core)
                : rank.Prepend(title).Where(item => !RealmNamingSystem.PlaceTitle(item)).Select(item => item.data.name).FirstOrDefault() ?? none;
            float end = card.W;
            foreach ((string icon, string label, string name, string tip) in new[]
                     {
                         ("imperial_seal", LM.Get("title_rank_empire"), empireName,
                             core == null ? LM.Get("title_rank_own") : string.Format(LM.Get("title_rank_core"), seat ?? none)),
                         ("tablet", LM.Get("title_rank_province"), rank[0].GetTitleProvinceName() ?? none, first)
                     })
            {
                float wide = Pane.TextWidth(label, 14f) + 6f, value = Mathf.Min(110f, Pane.TextWidth(name, 16f) + 2f), all = 31f + wide + value;
                end -= all;
                card.Icon(icon, end, 8f);
                card.Text(label, end + 31f, 0f, wide, 44f, ShellColors.Muted, 14f);
                card.Text(name, end + 31f + wide, 0f, value, 44f, ShellColors.Gold);
                card.Hit(end, 0f, all, 44f, null, label + " " + name, tip);
                end -= 16f;
            }
            float Width(KingdomTitle of) => 64f + Mathf.Min(120f, Pane.TextWidth(of.data.name, 16f) + 2f) + (TitleImportanceSystem.IsCentre(of) ? 32f : 0f);
            float room = end - 16f, used = 0f;
            var shown = new List<KingdomTitle>();
            foreach (KingdomTitle item in rank)
            {
                float width = Width(item) + 8f;
                // 还没排到自己，先给自己留出位子
                float keep = item == title || shown.Contains(title) ? 0f : Width(title) + 8f;
                if (used + width + keep > room) continue;
                shown.Add(item);
                used += width;
            }
            float x = 0f;
            foreach (KingdomTitle item in shown)
            {
                KingdomTitle of = item;
                bool lead = of == rank[0], centre = TitleImportanceSystem.IsCentre(of);
                float width = Width(of);
                Pane cell = card.Cell(x, 0f, width, 44f, of == title);
                cell.Text((rank.IndexOf(of) + 1).ToString(), 10f, 0f, 20f, 44f, lead ? ShellColors.Gold : ShellColors.Muted);
                Swatch(cell, 30f, 13f, of);
                float at = width - 6f;
                if (centre) cell.Icon("crown", at -= 28f, 8f);
                cell.Text(of.data.name, 56f, 0f, at - 58f, 44f, lead ? ShellColors.Gold : ShellColors.Text);
                cell.Hit(0f, 0f, width, 44f, () =>
                {
                    TitleImportanceSystem.SetCentre(of, !centre);
                    Refresh();
                }, LM.Get(centre ? "title_centre_unset" : "title_centre_set"), LM.Get("title_centre_note") + "\n" + TitleBondView.Detail(TitleImportanceSystem.Explain(of)));
                x += width + 8f;
            }
        }

        // ───────── 文化 ─────────
        private void DrawCityCultures(Pane page, float top)
        {
            List<City> towns = Towns;
            City picked = towns.FirstOrDefault(city => city.id == _cityId) ?? towns.FirstOrDefault();
            float height = page.H - top;
            int pages = Mathf.Max(1, (towns.Count + CultureRows - 1) / CultureRows);
            _turn = Mathf.Clamp(_turn, 0, pages - 1);
            Pane card = page.Card(0f, top, 650f, height, LM.Get("title_city_cultures"), "city", pages > 1 ? null : towns.Count.ToString());
            card.Pager(card.W, -36f, _turn, pages, turn => { _turn = turn; Refresh(); });
            if (towns.Count == 0) card.Empty("city", LM.Get("label_none"));
            float tall = (card.H - 6f * (CultureRows - 1)) / CultureRows;
            for (int i = 0; i < CultureRows && _turn * CultureRows + i < towns.Count; i++)
            {
                City city = towns[_turn * CultureRows + i];
                List<KeyValuePair<string, float>> shares = CultureService.GetCityCultureShares(city).OrderByDescending(pair => pair.Value).ToList();
                string main = CultureService.GetMainCulture(city);
                Pane row = card.Cell(0f, i * (tall + 6f), card.W, tall, city == picked);
                row.Icon(city == title.title_capital ? "palace" : "city", 10f, (tall - 28f) / 2f);
                row.Text(city.GetCityName(), 46f, 0f, 100f, tall);
                row.Bar(150f, (tall - 12f) / 2f, card.W - 250f, 12f, shares.Select(pair => (pair.Value / 100f, CultureTone(pair.Key))).ToArray());
                row.Text(Label(main), card.W - 90f, 0f, 80f, tall, CultureText(main), 15f);
                row.Hit(0f, 0f, card.W, tall, () => { _cityId = city.id; Refresh(); }, city.GetCityName(),
                    string.Join("\n", shares.Select(pair => $"{Label(pair.Key)} {pair.Value:0.#}%")));
            }
            const float x = 658f;
            float width = page.W - x, upper = height - 258f;
            if (picked != null) DrawOneCity(page.Card(x, top, width, upper, picked.GetCityName(), "city", UIHelper.ShortCount(picked.getPopulationPeople()), true), picked);
            Pane all = page.Card(x, top + upper + 8f, width, 250f, LM.Get("title_all_cities"), "edification", Label(_selectedCulture));
            float cell = (all.W - 6f) / 2f, half = (all.H - 6f) / 2f;
            all.Tile(0f, 0f, cell, half, Mark(_selectedCulture), LM.Get("title_convert_all"), Label(_selectedCulture), action: ConvertAllCities,
                body: LM.Get("kingdom_title_all_cities_convert"));
            all.Tile(cell + 6f, 0f, cell, half, "people", LM.Get("title_share_all"), Label(_selectedCulture) + " 100%", action: SetAllCitiesShare,
                body: LM.Get("kingdom_title_all_cities_share"));
            all.Tile(0f, half + 6f, cell, half, "imperial_seal", LM.Get("title_make_default"), Label(_selectedCulture), action: SetSelectedTitleCulture,
                body: LM.Get("kingdom_title_set_default_culture"));
            all.Tile(cell + 6f, half + 6f, cell, half, "lock", LM.Get(title.data.culture_locked ? "title_unlock" : "title_lock"), on: title.data.culture_locked,
                action: ToggleCultureLock, body: LM.Get(title.data.culture_locked ? "kingdom_title_culture_locked" : "kingdom_title_culture_unlocked"));
        }

        // 选中那座城：饼图、各文化加减、添一种
        private void DrawOneCity(Pane card, City city)
        {
            List<KeyValuePair<string, float>> shares = CultureService.GetCityCultureShares(city).OrderByDescending(pair => pair.Value).ToList();
            if (_shareCity != city.id) _shareOrder.Clear();
            _shareCity = city.id;
            shares = Keep(shares, _shareOrder, pair => pair.Key);
            const float foot = 42f;
            float side = 0f;
            if (shares.Count > 0)
                side = card.Pie(shares.Select(pair => (pair.Value, CultureTone(pair.Key), (Sprite)null)).ToList(), 0f, 0f, 30, 16, ShellArt.Icon("open_book"));
            string main = CultureService.GetMainCulture(city);
            card.Text(LM.Get("kingdom_title_main_culture"), side + 14f, 6f, card.W - side - 14f, 20f, ShellColors.Muted, 14f);
            card.Text(Label(main), side + 14f, 26f, card.W - side - 14f, 26f, CultureText(main), 18f);
            card.Input(side + 14f, 62f, card.W - side - 14f, 32f, city.data.name, LM.Get("kingdom_title_city_name"), value => CityNameChange(city, value));
            float y = Mathf.Max(side, 100f) + 8f;
            Pane list = card.Scroll(0f, y, card.W, card.H - y - foot, shares.Count * 40f, "title_city_culture:" + city.id);
            for (int i = 0; i < shares.Count; i++)
            {
                string culture = shares[i].Key;
                float share = shares[i].Value;
                Pane row = list.Cell(0f, i * 40f, list.W, 35f, culture == _selectedCulture);
                row.Picture(Mark(culture), 8f, 4f, 28f, 28f);
                row.Text(Label(culture), 42f, 0f, list.W - 222f, 35f, ShellColors.Text, 15f);
                row.Hit(0f, 0f, list.W - 180f, 35f, () => { _selectedCulture = culture; Refresh(); });
                row.Stepper(list.W - 178f, 4f, 112f, $"{share:0.#}%", share > 0f ? () => AdjustCityCulture(city, culture, -5f) : null,
                    share < 100f ? () => AdjustCityCulture(city, culture, 5f) : null);
                row.Button("100%", list.W - 60f, 4f, 54f, 27f, () => AdjustCityCulture(city, culture, 100f), true, share < 100f, size: 13f);
            }
            float half = (card.W - 8f) / 2f;
            card.Button(LM.Get("title_pick_culture"), 0f, card.H - 34f, half, 34f, () => { _defaults = true; Refresh(); }, true);
            card.Button(string.Format(LM.Get("title_add_culture"), Label(_selectedCulture)), half + 8f, card.H - 34f, half, 34f, () => AddSelectedCulture(city), size: 15f);
        }

        // 默认文化：左边各文化点选，右边这块法理的默认、初始、继承与锁
        private void DrawDefaultCulture(Pane page, float top, string effective)
        {
            if (!CultureService.IsValidCulture(_selectedCulture)) _selectedCulture = effective;
            List<string> cultures = CultureService.CultureKeys.ToList();
            Pane card = page.Card(0f, top, 650f, page.H - top, LM.Get("kingdom_title_select_culture"), "open_book", cultures.Count.ToString());
            Pane list = card.Scroll(0f, 0f, card.W, card.H, (cultures.Count + 3) / 4 * 98f, "title_palette");
            float width = (list.W - 18f) / 4f;
            for (int i = 0; i < cultures.Count; i++)
            {
                string culture = cultures[i];
                list.Tile(i % 4 * (width + 6f), i / 4 * 98f, width, 92f, Mark(culture), Label(culture),
                    culture == effective ? LM.Get("title_tab_default") : null, ShellColors.Gold, culture == _selectedCulture, true, () => { _selectedCulture = culture; Refresh(); },
                    iconSize: 36f);
            }
            const float x = 658f;
            Pane side = page.Card(x, top, page.W - x, page.H - top, Label(_selectedCulture), Mark(_selectedCulture), null, true);
            side.Line(0f, 0f, side.W, "imperial_seal", LM.Get("kingdom_title_effective_culture"), Label(effective), ShellColors.Gold);
            side.Line(0f, 32f, side.W, "tablet", LM.Get("kingdom_title_initial_culture"), Label(CultureService.GetInitialTitleCulture(title)));
            side.Line(0f, 64f, side.W, "chain", LM.Get("title_culture_source"),
                LM.Get(CultureService.IsInheritingEmpireCulture(title) ? "title_source_empire" : "title_source_own"), ShellColors.Muted);
            side.Line(0f, 96f, side.W - 52f, "lock", LM.Get("title_lock"), "");
            side.Toggle(side.W - 46f, 99f, title.data.culture_locked, ToggleCultureLock, LM.Get("title_lock"),
                LM.Get(title.data.culture_locked ? "kingdom_title_culture_locked" : "kingdom_title_culture_unlocked"));
            float y = side.H - 4f * 40f;
            side.Button(LM.Get("title_restore_initial"), 0f, y, side.W, 34f, RestoreInitialCulture, true, true, LM.Get("title_restore_initial"), LM.Get("kingdom_title_restore_initial_culture"));
            side.Button(LM.Get("title_follow_empire"), 0f, y + 40f, side.W, 34f, ClearCultureOverride, true, !CultureService.IsInheritingEmpireCulture(title),
                LM.Get("title_follow_empire"), LM.Get("kingdom_title_clear_override"));
            side.Button(LM.Get("title_make_initial"), 0f, y + 80f, side.W, 34f, SetInitialCulture, true, true, LM.Get("title_make_initial"), LM.Get("kingdom_title_set_initial_culture"));
            side.Button(LM.Get("title_make_default"), 0f, y + 120f, side.W, 34f, SetSelectedTitleCulture, false, true, LM.Get("title_make_default"),
                LM.Get("kingdom_title_set_default_culture"));
        }

        private bool Picked()
        {
            if (CultureService.IsValidCulture(_selectedCulture)) return true;
            ActionLibrary.showWhisperTip("kingdom_title_culture_invalid");
            return false;
        }

        private void SetSelectedTitleCulture()
        {
            string before = CultureNames.CultureOf(title);
            if (!CultureService.SetTitleCulture(title, _selectedCulture, explicitCulture: true, locked: title?.data?.culture_locked == true))
                ActionLibrary.showWhisperTip("kingdom_title_culture_invalid");
            else
            {
                CultureNames.AfterTitleCulture(title, before);
                Refresh();
            }
        }

        // 把所选文化设为这块法理的初始文化(不改现在的文化)
        private void SetInitialCulture()
        {
            if (!CultureService.SetInitialTitleCulture(title, _selectedCulture)) ActionLibrary.showWhisperTip("kingdom_title_culture_invalid");
            else Refresh();
        }

        private void RestoreInitialCulture()
        {
            CultureService.RestoreInitialTitleCulture(title);
            Refresh();
        }

        private void ToggleCultureLock()
        {
            CultureService.SetTitleCultureLock(title, !title.data.culture_locked);
            Refresh();
        }

        private void ClearCultureOverride()
        {
            title.data.culture_explicit = false;
            CultureService.RefreshCultureDependents(title);
            Refresh();
        }

        // 只改占比：城市主流文化要靠城主发起决议，法理主流文化要靠"文治"派系发起决议(见 TempFac_文化转化)
        private void AddSelectedCulture(City city)
        {
            if (!Picked()) return;
            CultureService.SetCityCultureShare(city, _selectedCulture, Math.Min(100f, CultureService.GetCultureShare(city, _selectedCulture) + 5f));
            Refresh();
        }

        private void AdjustCityCulture(City city, string culture, float delta)
        {
            CultureService.SetCityCultureShare(city, culture, Mathf.Clamp(CultureService.GetCultureShare(city, culture) + delta, 0f, 100f));
            Refresh();
        }

        // 一次改全部城(玩家反馈"更改很麻烦")：占比全设为所选文化；或整城易俗(百姓、人物、城名、主流文化一并改)
        private void SetAllCitiesShare()
        {
            if (!Picked()) return;
            foreach (City city in Towns) CultureService.SetCityCultureShare(city, _selectedCulture, 100f);
            Refresh();
        }

        private void ConvertAllCities()
        {
            if (!Picked()) return;
            foreach (City city in Towns) CultureService.ForceCityCulture(city, _selectedCulture);
            Refresh();
        }

        // ───────── 地名：一个文化一行，法理名与省名一起改、一起删 ─────────
        private void DrawNames(Pane page, float top, string effective)
        {
            Dictionary<string, string> titles = title.data.title_name_history, provinces = title.data.province_name_history;
            // 占比明显大于零、还没成为主流的文化也露面，可以提前给它定个名字
            Dictionary<string, float> shares = CultureService.GetTitleCultureShares(title);
            float Share(string culture) => shares.TryGetValue(culture, out float share) ? share : 0f;
            List<string> cultures = (titles?.Keys ?? Enumerable.Empty<string>()).Concat(provinces?.Keys ?? Enumerable.Empty<string>())
                .Concat(shares.Where(pair => pair.Value > 0.01f).Select(pair => pair.Key)).Concat(_manualNameHistoryCultures).Append(effective)
                .Where(CultureService.IsValidCulture).Distinct().OrderByDescending(culture => culture == effective).ThenByDescending(Share).ThenBy(Label).ToList();

            const float left = 690f;
            Pane card = page.Card(0f, top, left, page.H - top, LM.Get("kingdom_title_name_history"), "tablet", cultures.Count.ToString());
            card.Text(LM.Get("kingdom_title_name_history_title_section"), 170f, 0f, 210f, 24f, ShellColors.Muted, 14f);
            card.Text(LM.Get("kingdom_title_name_history_province_section"), 396f, 0f, 210f, 24f, ShellColors.Muted, 14f);
            if (cultures.Count == 0) card.Empty("tablet", LM.Get("label_none"));
            Pane list = card.Scroll(0f, 28f, card.W, card.H - 28f, cultures.Count * 56f, "title_names:" + title.id);
            for (int i = 0; i < cultures.Count; i++)
            {
                string culture = cultures[i];
                bool current = culture == effective;
                // 现在这个文化的名字还没记过就顺手记下；别的文化没记的留空
                string Name(Dictionary<string, string> history, string now, Action<string> record)
                {
                    if (history != null && history.TryGetValue(culture, out string name)) return name;
                    if (!current) return "";
                    if (!string.IsNullOrWhiteSpace(now)) record(now);
                    return now;
                }
                string titleName = Name(titles, title.data.name, name => CultureService.RecordTitleCulturalName(title, culture, name));
                string provinceName = Name(provinces, title.data.province_name, name => CultureService.RecordProvinceCulturalName(title, culture, name));
                Pane row = list.Cell(0f, i * 56f, list.W, 50f, current);
                row.Picture(Mark(culture), 8f, 11f, 28f, 28f);
                row.Text(Label(culture), 42f, 5f, 120f, 22f, current ? ShellColors.Gold : ShellColors.Text);
                row.Text($"{Share(culture):0.#}%", 42f, 26f, 120f, 18f, ShellColors.Muted, 13f);
                row.Hit(0f, 0f, 160f, 50f, null, Label(culture), $"{LM.Get("kingdom_title_culture_share")} {Share(culture):0.#}%" +
                    (current ? "" : "\n" + LM.Get("kingdom_title_not_mainstream_culture")));
                row.Input(170f, 8f, 216f, 34f, titleName, null, value => TitleHistoryNameChange(culture, value));
                row.Input(396f, 8f, 216f, 34f, provinceName, null, value => ProvinceHistoryNameChange(culture, value));
                row.Square(list.W - 34f, 12f, "×", () => DeleteNameHistoryForCulture(culture), LM.Get("title_drop_name"));
            }

            const float x = left + 8f;
            float width = page.W - x;
            Pane now = page.Card(x, top, width, 264f, LM.Get("title_name_now"), "brush", null, true);
            now.Text(LM.Get("title_name"), 0f, 0f, now.W, 22f, ShellColors.Muted, 14f);
            now.Input(0f, 24f, now.W, 34f, title.data.name, null, value =>
            {
                CultureNames.Set(title, effective, value);
                Refresh();
            });
            now.Text(LM.Get("province_name"), 0f, 68f, now.W, 22f, ShellColors.Muted, 14f);
            now.Input(0f, 92f, now.W, 34f, title.data.province_name, null, value =>
            {
                title.data.province_name = value;
                title.RefreshAdministrativeDivisionNames();
            });
            now.Text(LM.Get("prefecture_name"), 0f, 136f, now.W, 22f, ShellColors.Muted, 14f);
            now.Input(0f, 160f, now.W, 34f, title.data.prefecture_name, PrefectureNaming.AutoName(title), value =>
            {
                PrefectureNaming.Set(title, value);
                Refresh();
            });
            now.Hit(0f, 136f, now.W, 22f, null, LM.Get("prefecture_name"), LM.Get("prefecture_name_tip"));
            List<string> addable = CultureService.CultureKeys.Where(culture => !cultures.Contains(culture)).ToList();
            Pane add = page.Card(x, top + 272f, width, page.H - top - 272f, LM.Get("kingdom_title_name_history_add_culture"), "open_book", addable.Count.ToString());
            Pane grid = add.Scroll(0f, 0f, add.W, add.H, (addable.Count + 1) / 2 * 42f, "title_names_add");
            float half = (grid.W - 6f) / 2f;
            for (int i = 0; i < addable.Count; i++)
            {
                string culture = addable[i];
                Pane cell = grid.Cell(i % 2 * (half + 6f), i / 2 * 42f, half, 36f);
                cell.Picture(Mark(culture), 6f, 4f, 28f, 28f);
                cell.Text(Label(culture), 38f, 0f, half - 42f, 36f, ShellColors.Text, 15f);
                cell.Hit(0f, 0f, half, 36f, () => { _manualNameHistoryCultures.Add(culture); Refresh(); });
            }
        }

        private void TitleHistoryNameChange(string culture, string value)
        {
            if (title?.data == null || string.IsNullOrWhiteSpace(value)) return;
            CultureService.RecordTitleCulturalName(title, culture, value);
            // 改的正是现在生效的那个文化：同步现在的名字
            if (CultureService.GetEffectiveTitleCulture(title) == culture) title.data.name = value;
            Refresh();
        }

        private void ProvinceHistoryNameChange(string culture, string value)
        {
            if (title?.data == null || string.IsNullOrWhiteSpace(value)) return;
            CultureService.RecordProvinceCulturalName(title, culture, value);
            if (CultureService.GetEffectiveTitleCulture(title) == culture)
            {
                title.data.province_name = value;
                title.RefreshAdministrativeDivisionNames();
            }
            Refresh();
        }

        private void DeleteNameHistoryForCulture(string culture)
        {
            CultureService.RemoveTitleCulturalName(title, culture);
            CultureService.RemoveProvinceCulturalName(title, culture);
            _manualNameHistoryCultures.Remove(culture);
            Refresh();
        }

        // 手动改城市名字：新名字记进这座城当前主流文化的历史里，以后文化换来换去又换回来，这个名字不会丢
        private void CityNameChange(City city, string value)
        {
            if (city?.data == null || string.IsNullOrWhiteSpace(value) || city.data.name == value) return;
            city.setName(value);
            string main = CultureService.GetMainCulture(city);
            if (CultureService.IsValidCulture(main)) CultureService.RecordCityCulturalName(city, main, value);
            Refresh();
        }
    }
}
