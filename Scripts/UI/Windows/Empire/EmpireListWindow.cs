using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GameLibrary;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Windows
{
    // 帝国列表：左栏按文化(或按政制，参考稿 gf4)筛选；页首 现存 / 已亡 / 全部 与搜国号；左边各国一张卡(已亡的一行一国，点开国史条目)，
    // 右上各帝国法理着色的图(点图选法理)，右下选中那国的法理(据有几成、默认文化、王国法理)
    public class EmpireListWindow : ShellWindow<EmpireListWindow>
    {
        private enum Filter { Alive, Archived, All }

        private Filter _filter = Filter.Alive;
        // 空 = 全部文化
        private string _culture = "", _search = "";
        private long _coreId = -1L;
        private List<Empire> _alive = new();
        // 已亡帝国按名录取(解散的帝国已从帝国管理器移除，见 FallenEmpireRecords)
        private List<FallenEmpireRecord> _fallen = new();
        // 筛选之后
        private List<Empire> _living = new();
        private List<FallenEmpireRecord> _gone = new();
        private List<(string culture, int count)> _cultures = new();
        // 左栏按政制分(用户 2026-12-20 认可的参考稿 gf4)：_culture 这时存的是政制键
        private bool _byForm;
        private const string FallenForm = "_fallen";

        protected override void OnOpen()
        {
            RealmMiniMap.Invalidate();
            ClaimTargetMap.ForgetViews();
            _search = "";
        }

        private void Prepare()
        {
            _alive = ModClass.EMPIRE_MANAGER.Where(empire => empire?.data != null && !empire.IsArchived()).ToList();
            _fallen = FallenEmpireRecords.Records.Where(record => record != null).ToList();
            var living = _filter == Filter.Archived ? new List<(Empire empire, string culture)>()
                : _alive.Select(empire => (empire, culture: GroupOf(empire))).ToList();
            var gone = _filter == Filter.Alive ? new List<(FallenEmpireRecord record, string culture)>()
                : _fallen.Select(record => (record, culture: GroupOf(record))).ToList();
            _cultures = living.Select(item => item.culture).Concat(gone.Select(item => item.culture)).GroupBy(culture => culture)
                .Select(group => (group.Key, group.Count())).OrderByDescending(item => living.Count(one => one.culture == item.Key))
                .ThenByDescending(item => item.Item2).ThenBy(item => GroupName(item.Key)).ToList();
            if (_culture != "" && _cultures.All(item => item.culture != _culture)) _culture = "";
            _living = living.Where(item => (_culture == "" || item.culture == _culture) && Matches(item.empire.GetEmpireFullName())).Select(item => item.empire)
                .OrderByDescending(ZhouEraSystem.SphereCities).ToList();
            _gone = gone.Where(item => (_culture == "" || item.culture == _culture) && Matches(item.record.name)).Select(item => item.record)
                .OrderByDescending(record => record.fallen_at).ThenByDescending(record => record.established_at).ToList();
        }

        private bool Matches(string name) => _search == "" || name != null && name.NameHas(_search);

        private void Set(Filter filter)
        {
            _filter = filter;
            _culture = "";
            Pane.ForgetScroll("empire_list");
            Refresh();
        }

        private void SetMode(bool byForm)
        {
            if (_byForm == byForm) return;
            _byForm = byForm;
            _culture = "";
            Pane.ForgetScroll("empire_list");
            Refresh();
        }

        // 分组：按文化，或按政制(已亡的没有政制，归一组)
        private string GroupOf(Empire empire) => _byForm ? FormKey(empire) : GetEmpireCulture(empire);
        private string GroupOf(FallenEmpireRecord record) => _byForm ? FallenForm : GetRecordCulture(record);

        private static string FormKey(Empire empire)
        {
            GovResult form = GovernmentForm.Of(empire);
            if (string.IsNullOrEmpty(form.Key)) return "unknown";
            return GovernmentFormLogic.FederalPrefix(form) ? "federal_" + form.Key : form.Key;
        }

        private string GroupName(string key) => !_byForm ? GetCultureDisplayName(key)
            : key == FallenForm ? LM.Get("empire_list_archived")
            : key == "unknown" ? LM.Get("empire_list_culture_unknown")
            : GovernmentForm.RecordName(new GovernmentFormRecord { form = key });

        private Sprite GroupIcon(string key) => !_byForm ? CultureIcons.Get(key)
            : ShellArt.Icon(key == FallenForm ? "tablet" : global::EmpireCraft.Scripts.UI.Shell.Pages.EmpireSummaryPage.GovIcon(key));

        protected override void DrawRail()
        {
            Prepare();
            var items = new List<RailNavItem> { Culture("", LM.Get(_byForm ? "empire_list_all_forms" : "empire_list_all_cultures"), ShellArt.Icon("list"), _cultures.Sum(item => item.count)) };
            items.AddRange(_cultures.Select(item => Culture(item.culture, GroupName(item.culture), GroupIcon(item.culture), item.count)));
            var head = new RealmShell.RailHead
            {
                Centered = true, Icon = ShellArt.Icon("crown"), Nation = ShellArt.DefaultNation, Name = LM.Get("empire_list_rail_title"),
                Line = string.Format(LM.Get("empire_list_rail_summary"), _alive.Count, _fallen.Count),
                Foot = new List<(Sprite, string, UnityAction, string)>()
            };
            if (_filter != Filter.Alive && _fallen.Count > 0)
                head.Foot.Add((ShellArt.Icon("broken_chain"), LM.Get("empire_list_purge"), () =>
                {
                    ModClass.EMPIRE_MANAGER.PurgeArchivedOlderThanYears(100);
                    Refresh();
                }, LM.Get("purge_recent_100_years")));
            if (TianxiaSystem.Leads().FirstOrDefault() is EmpireCore lead)
                head.Foot.Add((ShellArt.Icon("sun"), LM.Get("tianxia_label") + " ›", () => TianxiaWindow.Open(Core() ?? lead), LM.Get("tianxia_open")));
            Shell.DrawRail(head, _culture, items);
        }

        private RailNavItem Culture(string culture, string label, Sprite icon, int count) => new()
        {
            Id = culture, Label = label, Icon = icon, Count = count.ToString(), Open = () =>
            {
                _culture = culture;
                Pane.ForgetScroll("empire_list");
                Refresh();
            }
        };

        private EmpireCore Core() => EmpireCoreManager.Get(_coreId) ?? _living.Select(EmpireCoreManager.Get).FirstOrDefault(core => core != null);

        protected override void DrawPage(Pane page)
        {
            (string, bool, UnityAction) Chip(string key, Filter filter) => (LM.Get(key), _filter == filter, () => Set(filter));
            var chips = new[] { Chip("empire_list_tab_alive", Filter.Alive), Chip("empire_list_tab_gone", Filter.Archived), Chip("empire_list_all", Filter.All) };
            float top = RealmShell.Head(page, chips,
                ("crown", string.Format(LM.Get("empire_list_alive_value"), _alive.Count), ShellColors.Text, null),
                ("tablet", string.Format(LM.Get("empire_list_gone_value"), _fallen.Count), ShellColors.Text, null));
            float at = chips.Sum(chip => Pane.TextWidth(chip.Item1, 15f) + 31f);
            page.Search(at, 0f, 180f, _search, LM.Get("empire_list_search"), text =>
            {
                _search = text;
                Refresh();
            });
            page.Chips(at + 190f, 0f, (LM.Get("empire_list_cultures"), !_byForm, () => SetMode(false)), (LM.Get("empire_list_forms"), _byForm, () => SetMode(true)));

            float height = page.H - top;
            const float left = 396f;
            Pane card = page.Card(0f, top, left, height, LM.Get("empire_list_rail_title"), "crown", (_living.Count + _gone.Count).ToString());
            if (_living.Count + _gone.Count == 0)
            {
                card.Empty("crown", LM.Get(_filter == Filter.Archived ? "empire_list_empty_archived" : "empire_list_empty"));
                if (_filter != Filter.Archived)
                    card.Text(LM.Get("empire_list_empty_hint"), 10f, card.H / 2f + 50f, card.W - 20f, 120f, ShellColors.Muted, 14f, TextAnchor.UpperCenter, true);
            }
            else
            {
                const float tall = 126f, row = 50f;
                Pane list = card.Scroll(0f, 0f, card.W, card.H, _living.Count * (tall + 6f) + _gone.Count * (row + 5f), "empire_list");
                float y = 0f;
                foreach (Empire empire in _living)
                {
                    DrawEmpire(list, y, tall, empire);
                    y += tall + 6f;
                }
                foreach (FallenEmpireRecord record in _gone)
                {
                    DrawFallen(list, y, row, record);
                    y += row + 5f;
                }
            }

            const float upper = 358f, x = left + 8f;
            List<EmpireCore> cores = EmpireCoreManager.EmpireCores.Values.Where(core => core != null).ToList();
            EmpireCore picked = Core();
            Pane map = page.Card(x, top, page.W - x, upper, LM.Get("tianxia_cores_count"), "title", LM.Get("empire_list_map_hint"));
            TianxiaWindow.CoreMap(map, 0f, 0f, map.W, map.H, "empire_list", cores, picked, core =>
            {
                _coreId = core.id;
                Refresh();
            });
            DrawCore(page, x, top + upper + 8f, page.W - x, height - upper - 8f, picked);
        }

        // 现存帝国：旗、国号与政体年份、元首，城/人口/兵与正统；点开帝国窗口，点旁边的法理签在右边看法理
        private void DrawEmpire(Pane list, float y, float tall, Empire empire)
        {
            EmpireCore core = EmpireCoreManager.Get(empire);
            bool on = core != null && core == Core();
            Pane cell = list.Cell(0f, y, list.W, tall, on);
            cell.Flag(empire.CoreKingdom, 9f, 9f, 80f);
            // 战国周室：城与人口按"天下"(连同离开帝国的诸侯)算，悬停注明诸侯数
            int detached = ZhouEraSystem.DetachedVassals(empire).Count;
            PersonView shogun = MilitaryRegency.LeadingShogun(empire.CoreKingdom), head = shogun.Alive ? shogun : empire.EmperorPerson;
            bool republic = RepublicSystem.IsRepublic(empire);
            string ruler = republic ? RepublicSystem.GetHeadOfStateTitle(empire) : MilitaryRegency.LeaderTitle(empire.CoreKingdom, LM.Get(DynastyNaming.Term(empire, "emperor")));
            // 在位年数、年号是天皇的，将军不写
            string reign = !head.Alive || shogun.Alive ? "" : string.Format(LM.Get("empire_list_reign"), empire.GetEmperorYear());
            if (head.Alive && !shogun.Alive && !republic && !string.IsNullOrWhiteSpace(empire.data.year_name)) reign = empire.data.year_name + " · " + reign;
            cell.Text(empire.GetEmpireFullName(), 100f, 8f, cell.W - 172f, 24f, ShellColors.Text, 18f);
            // 政制一个金签(参考稿 gf4)，取不到政制的照旧写君主制/共和制
            string form = GovernmentForm.Name(empire);
            float tag = string.IsNullOrEmpty(form) ? 0f : cell.Tag(100f, 31f, form, LedgerParts.TagGold) + 6f;
            cell.Text(tag > 0f ? $"{Years(empire)}{LM.Get("Year")}" : $"{RegimeLabel(empire)} · {Years(empire)}{LM.Get("Year")}", 100f + tag, 32f,
                cell.W - 172f - tag, 20f, ShellColors.Muted, 14f);
            float part = (cell.W - 18f) / 3f;
            cell.IconText("city", ZhouEraSystem.SphereCities(empire).ToString(), 9f, 66f);
            cell.IconText("people", UIHelper.ShortCount(ZhouEraSystem.SpherePopulation(empire)), 9f + part, 66f);
            cell.IconText("helmet", UIHelper.ShortCount(empire.CoreKingdom == null ? 0 : WarSituation.Power(empire.CoreKingdom)), 9f + 2f * part, 66f);
            int legitimacy = empire.Legitimacy;
            cell.Meter(9f, 94f, cell.W - 18f, "imperial_seal", LM.Get("empire_list_metric_legitimacy"), legitimacy / 100f, ShellColors.Gold, legitimacy.ToString(), 40f, 34f);
            cell.Hit(0f, 0f, cell.W, tall, () => OpenEmpire(empire), empire.GetEmpireFullName(),
                detached > 0 ? string.Format(LM.Get("dependency_chip_zhou"), detached) : null);
            cell.Avatar(head.Alive ? head : default, cell.W - 64f, 8f, 54f, null, head.Alive ? () => ShellPeople.Open(head) : null);
            cell.Hit(cell.W - 64f, 8f, 54f, 54f, head.Alive ? () => ShellPeople.Open(head) : null, $"{ruler} {(head.Alive ? head.Name : LM.Get("label_none"))}", reign);
            if (core == null) return;
            cell.Hit(9f, 9f, 80f, 57f, () =>
            {
                _coreId = core.id;
                Refresh();
            }, LM.Get("empire_list_see_core"));
        }

        // 已亡：照最后一面旗，点开国史条目(条目参见里有史书原文)
        private void DrawFallen(Pane list, float y, float tall, FallenEmpireRecord record)
        {
            Pane cell = list.Cell(0f, y, list.W, tall);
            Sprite badge = record.flags is { Count: > 0 } flags ? KingdomFlagSystem.EntryIcon(flags[flags.Count - 1]) : null;
            cell.Picture(badge ?? ShellArt.Icon("tablet"), 10f, 8f, 34f, 34f, badge == null);
            string founded = record.established_at > 0 ? HistoryDateFormatter.GetYear(record.established_at) + " · " : "";
            string line = $"{founded}{Mathf.Max(1, record.years)}{LM.Get("Year")}";
            if (!string.IsNullOrWhiteSpace(record.last_ruler)) line += $" · {LM.Get("empire_list_last_ruler")} {record.last_ruler}";
            cell.Text(record.name, 54f, 5f, cell.W - 62f, 20f, ShellColors.Text);
            cell.Text(line, 54f, 25f, cell.W - 62f, 19f, ShellColors.Muted, 13f);
            cell.Hit(0f, 0f, cell.W, tall, () => NationWikiWindow.Open(record));
        }

        private void DrawCore(Pane page, float x, float y, float width, float height, EmpireCore core)
        {
            if (core == null)
            {
                page.Card(x, y, width, height, LM.Get("tianxia_cores_count"), "title").Empty("title", LM.Get("empire_core_none"));
                return;
            }
            Pane card = page.Card(x, y, width, height, EmpireCoreManager.GetStatusDisplayName(core), "imperial_seal", null, true);
            List<KingdomTitle> titles = EmpireCoreManager.GetTitles(core).Where(title => title != null && !title.isRekt()).ToList();
            Empire owner = EmpireCoreManager.GetEmpires(core).FirstOrDefault(empire => !empire.IsArchived());
            List<City> cities = EmpireCoreManager.GetCities(core);
            int held = owner == null ? 0 : cities.Count(city => city.kingdom?.GetEmpire() == owner);
            if (owner?.CoreKingdom != null) card.Flag(owner.CoreKingdom, 0f, 6f, 90f, () => OpenEmpire(owner));
            else card.Icon("title", 17f, 8f, 56f, true);
            const float at = 106f;
            float wide = card.W - at;
            card.Line(at, 0f, wide, "crown", LM.Get("empire_list_owner"), owner != null ? owner.GetEmpireFullName() : LM.Get("tianxia_core_unclaimed"),
                owner != null ? ShellColors.Gold : ShellColors.Muted);
            card.Meter(at, 30f, wide, "city", LM.Get("tianxia_kpi_share"), cities.Count == 0 ? 0f : held / (float)cities.Count, ShellColors.For,
                $"{held} / {cities.Count}", 60f, 76f);
            string culture = CultureService.IsValidCulture(core.default_culture) ? core.default_culture.GetCultureTranslate() : "—";
            card.Line(at, 60f, wide, CultureIcons.Get(core.default_culture) ?? ShellArt.Icon("open_book"), LM.Get("empire_core_default_culture"), culture);
            card.Line(at, 90f, wide, "sun", LM.Get("tianxia_label"), TianxiaSystem.Name(TianxiaSystem.Lead(core)), ShellColors.Gold, null, () => TianxiaWindow.Open(core));
            card.Fill(0f, 124f, card.W, 2f, ShellColors.Rule);
            // 各王国法理一个小格，挤不下的滚
            const float cellWidth = 133f;
            int columns = Mathf.Max(1, (int)((card.W - 8f) / (cellWidth + 6f)));
            float room = card.H - 132f - 42f;
            Pane list = card.Scroll(0f, 132f, card.W, room, (titles.Count + columns - 1) / columns * 35f, "empire_list_titles:" + core.id);
            for (int i = 0; i < titles.Count; i++)
            {
                KingdomTitle title = titles[i];
                Pane cell = list.Cell(i % columns * (cellWidth + 6f), i / columns * 35f, cellWidth, 30f);
                cell.Fill(2f, 2f, 5f, 26f, title.getColor()?.getColorMain() ?? Color.gray);
                cell.Text(title.data.name, 14f, 0f, cellWidth - 20f, 30f, ShellColors.Text, 15f);
                cell.Hit(0f, 0f, cellWidth, 30f, () =>
                {
                    EmpireCraftMetaTypeLibrary.selected_kingdomTitle = title;
                    ScrollWindow.showWindow(nameof(KingdomTitleWindow));
                });
            }
            float button = (card.W - 8f) / 2f;
            card.Button(LM.Get("empire_list_open_core"), 0f, card.H - 34f, button, 34f, () => TianxiaWindow.OpenCore(core));
            card.Button(LM.Get("empire_list_open_empire"), button + 8f, card.H - 34f, button, 34f, () => OpenEmpire(owner), true, owner != null);
        }

        private static string RegimeLabel(Empire empire)
        {
            if (WarlordEraSystem.IsProvisionalGovernment(empire)) return LM.Get("empire_list_regime_provisional");
            if (RepublicSystem.IsRepublic(empire)) return LM.Get("empire_list_regime_republic");
            if (empire.CoreKingdom?.GetRegime()?.type == RegimeType.Modern) return LM.Get("empire_list_regime_modern");
            return LM.Get("empire_list_regime_monarchy");
        }

        // ───────── 数据 ─────────
        private static int Years(Empire empire) => empire.data.timestamp_established_time > 0
            ? Mathf.Max(1, Date.getYearsSince(empire.data.timestamp_established_time) + 1) : 1;

        private string GetEmpireCulture(Empire empire)
        {
            try
            {
                string activeCulture = empire.GetCulture();
                if (!string.IsNullOrWhiteSpace(activeCulture)) return activeCulture;
            }
            catch
            {
                // 已亡帝国没有核心王国，退回末代君主的文化
            }
            EmpireCraftHistory history = GetRepresentativeHistory(empire);
            PersonalClanIdentity identity = FindPersonByActorId(history?.id ?? empire.data.emperor, history?.emperor);
            return string.IsNullOrWhiteSpace(identity?.culture) ? "unknown" : identity.culture;
        }

        private static string GetRecordCulture(FallenEmpireRecord record)
        {
            if (!string.IsNullOrWhiteSpace(record.culture)) return record.culture;
            // 旧档补记的取不到文化：退回末代君主的文化
            EmpireCraftHistory last = FallenEmpireRecords.Histories(record).LastOrDefault();
            PersonalClanIdentity identity = FindPersonByActorId(last?.id ?? -1L, last?.emperor);
            return string.IsNullOrWhiteSpace(identity?.culture) ? "unknown" : identity.culture;
        }

        private static string GetCultureDisplayName(string culture)
        {
            if (string.IsNullOrWhiteSpace(culture) || culture == "unknown") return LM.Get("empire_list_culture_unknown");
            return OnomasticsRule.ALL_CULTURE_TRANSLATE.ContainsKey(culture) ? culture.GetCultureTranslate() : culture;
        }

        private static EmpireCraftHistory GetRepresentativeHistory(Empire empire) =>
            empire.data.currentHistory ?? empire.data.history?.LastOrDefault();

        private static PersonalClanIdentity FindPersonByActorId(long actorId, string actorName = null)
        {
            if (actorId > 0)
            {
                foreach (PersonalClanIdentity identity in SpecificClanManager._globalPersonLookup.Values)
                    if (identity.actor_id == actorId) return identity;
            }
            if (string.IsNullOrWhiteSpace(actorName)) return null;
            List<PersonalClanIdentity> legacyMatches = SpecificClanManager._globalPersonLookup.Values
                .Where(identity => identity != null && !identity.is_alive && identity.actor_id <= 0 &&
                                   identity.name == actorName).Take(2).ToList();
            return legacyMatches.Count == 1 ? legacyMatches[0] : null;
        }

        private static void OpenEmpire(Empire empire)
        {
            if (empire.CoreKingdom == null) return;
            SelectedMetas.selected_kingdom = empire.CoreKingdom;
            EmpireCraftMetaTypeLibrary.selected_empire = empire;
            ScrollWindow.showWindow(nameof(EmpireWindow));
        }
    }
}
