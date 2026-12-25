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
    // 帝国法理：概况(版图、称帝的各国、王国法理)、历代(此法理上的各朝与君主)、文化(默认文化、锁定)、天下(所属天下、改名、退出联合)
    public class EmpireCoreWindow : ShellWindow<EmpireCoreWindow>, IShellRealm
    {
        private const string Overview = "overview", Dynasties = "dynasties", Culture = "culture", Names = "names", Tianxia = "tianxia", Colors = "colors";
        private const int RulersPerPage = 14;

        private string _page = Overview;
        private EmpireCore _core;
        private long _dynasty = -1L;
        private int _turn;

        private Empire Owner => _core == null ? null : EmpireCoreManager.GetEmpires(_core).FirstOrDefault(empire => !empire.IsArchived());
        public Kingdom ShellRealm => Owner?.CoreKingdom;

        protected override void OnOpen()
        {
            _core = EmpireCraftMetaTypeLibrary.selected_empireCore;
            _page = Overview;
            _dynasty = -1L;
            _turn = 0;
            RealmMiniMap.Invalidate();
            ClaimTargetMap.ForgetViews();
        }

        private void Go(string page)
        {
            _page = page;
            Refresh();
        }

        private void Pick(EmpireCore core)
        {
            if (core == null || core == _core) return;
            _core = EmpireCraftMetaTypeLibrary.selected_empireCore = core;
            _dynasty = -1L;
            _turn = 0;
            Refresh();
        }

        protected override void DrawRail()
        {
            if (_core == null)
            {
                Shell.DrawRail(new RealmShell.RailHead { Centered = true, Icon = ShellArt.Icon("title"), Nation = ShellArt.DefaultNation, Name = LM.Get("label_none") },
                    "", Array.Empty<RailNavItem>());
                return;
            }
            RailNavItem Nav(string id, string key, string icon, UnityAction open = null) => new()
                { Id = id, Label = LM.Get(key), Icon = ShellArt.Icon(icon), Open = open ?? (() => Go(id)), Leaves = open != null };
            Kingdom owner = ShellRealm;
            string founding = EmpireCoreManager.GetFoundingEmpireName(_core);
            Empire legitimate = EmpireCoreManager.GetLegitimateEmpire(_core);
            string facts = $"{LM.Get("empire_core_plate_name")} {EmpireCoreManager.GetPlateName(_core)}\n" +
                           $"{LM.Get("empire_core_founding_empire")} {(string.IsNullOrWhiteSpace(founding) ? LM.Get("empire_core_none") : founding)}\n" +
                           $"{LM.Get("empire_core_created_time")} {Date.getDate(_core.create_timestamp)}" +
                           (legitimate != null ? $"\n{LM.Get("empire_core_legitimate_empire")} {legitimate.GetEmpireFullName()}" : "");
            Shell.DrawRail(new RealmShell.RailHead
            {
                Centered = true, Flag = owner == null ? null : KingdomFlagSystem.FlagPicture(owner) ?? KingdomFlagSystem.BadgePicture(owner),
                Icon = owner == null ? ShellArt.Icon("title") : null, Nation = ShellArt.Nation(owner), Name = EmpireCoreManager.GetStatusDisplayName(_core),
                Line = string.Format(LM.Get("title_under_core"), TianxiaSystem.Name(TianxiaSystem.Lead(_core))), Facts = facts,
                Foot = new List<(Sprite, string, UnityAction, string)> { (ShellArt.Icon("sun"), LM.Get("tianxia_label"), () => TianxiaWindow.Open(_core), LM.Get("tianxia_open")) }
            }, _page, new[]
            {
                Nav(Overview, "title_nav_overview", "title"), Nav(Dynasties, "core_nav_dynasties", "tablet"), Nav(Culture, "title_nav_culture", "open_book"),
                Nav(Names, "culture_names", "brush"),
                Nav(Tianxia, "tianxia_label", "sun"), Nav(Colors, "title_nav_colors", "banners", () => KingdomTitleWindow.OpenColors(EmpireCoreManager.GetColorTitle(_core)))
            });
        }

        protected override void DrawPage(Pane page)
        {
            if (_core == null)
            {
                page.Empty("title", LM.Get("empire_core_none"));
                return;
            }
            float top = RealmShell.Head(page, Array.Empty<(string, bool, UnityAction)>(),
                ("title", string.Format(LM.Get("core_titles_value"), EmpireCoreManager.GetTitles(_core).Count), ShellColors.Text, null),
                ("city", string.Format(LM.Get("empire_cities_value"), EmpireCoreManager.GetCities(_core).Count), ShellColors.Text, null),
                ("tablet", string.Format(LM.Get("core_dynasties_value"), _core.empire_history_ids?.Distinct().Count() ?? 0), ShellColors.Text, null));
            switch (_page)
            {
                case Dynasties: DrawDynasties(page, top); break;
                case Culture: DrawCulture(page, top); break;
                case Names: DrawNames(page, top); break;
                case Tianxia: DrawTianxia(page, top); break;
                default: DrawOverview(page, top); break;
            }
        }

        // ───────── 概况 ─────────
        private void DrawOverview(Pane page, float top)
        {
            const float left = 586f, upper = 412f, x = left + 8f;
            List<Empire> empires = EmpireCoreManager.GetEmpires(_core).ToList();
            Pane map = page.Card(0f, top, left, upper, LM.Get("empire_rail_territory"), "title", LM.Get("tianxia_core_map_hint"));
            TianxiaWindow.CoreMap(map, 0f, 0f, map.W, map.H, "core:" + _core.id, EmpireCoreManager.EmpireCores.Values.Where(core => core != null).ToList(), _core, Pick);
            Pane side = page.Card(x, top, page.W - x, upper, LM.Get("empire_core_current_empires"), "crown", empires.Count.ToString(), true);
            side.Text(LM.Get("empire_core_name"), 0f, 0f, side.W, 20f, ShellColors.Muted, 14f);
            side.Input(0f, 22f, side.W, 34f, EmpireCoreManager.GetDisplayName(_core), null, value =>
            {
                DeJureEditing.Rename(DeJureLayer.Core, _core, value);
                Refresh();
            });
            if (empires.Count == 0) side.Text(LM.Get("tianxia_core_unclaimed"), 0f, 70f, side.W, 60f, ShellColors.Muted, 16f, TextAnchor.MiddleCenter);
            float Tall(Empire empire) => CompositeEmpireService.IsComposite(empire) ? 200f : 104f;
            Pane list = side.Scroll(0f, 68f, side.W, side.H - 68f, empires.Sum(empire => Tall(empire) + 6f), "core_empires:" + _core.id);
            float y = 0f;
            foreach (Empire empire in empires)
            {
                DrawEmpire(list, y, Tall(empire), empire);
                y += Tall(empire) + 6f;
            }

            List<KingdomTitle> titles = EmpireCoreManager.GetTitles(_core).Where(title => title?.data != null && !title.isRekt()).ToList();
            float below = top + upper + 8f;
            Pane card = page.Card(0f, below, page.W, page.H - below, LM.Get("core_titles"), "imperial_seal", titles.Count.ToString());
            if (titles.Count == 0) card.Empty("title", LM.Get("empire_core_none"));
            Pane grid = card.Scroll(0f, 0f, card.W, card.H, (titles.Count + 3) / 4 * 52f, "core_titles:" + _core.id);
            float width = (grid.W - 18f) / 4f;
            for (int i = 0; i < titles.Count; i++)
            {
                KingdomTitle title = titles[i];
                Pane cell = grid.Cell(i % 4 * (width + 6f), i / 4 * 52f, width, 46f);
                cell.Fill(2f, 2f, 5f, 42f, KingdomTitleWindow.ColorOf(title));
                Kingdom holder = title.main_kingdom;
                bool living = holder != null && !holder.isRekt();
                if (living) cell.Flag(holder, 14f, 8f, 40f);
                else cell.Icon("title", 20f, 9f, 28f, true);
                cell.Text(title.data.name, 62f, 0f, width - 130f, 46f);
                cell.Text(string.Format(LM.Get("empire_cities_value"), title.city_list.Count), width - 68f, 0f, 60f, 46f, ShellColors.Muted, 14f, TextAnchor.MiddleRight);
                cell.Hit(0f, 0f, width, 46f, () =>
                {
                    EmpireCraftMetaTypeLibrary.selected_kingdomTitle = title;
                    ScrollWindow.showWindow(nameof(KingdomTitleWindow));
                }, title.data.name, living ? holder.GetKingdomFullName() : null);
            }
        }

        // 称帝的一国；辽金清这类复合帝国另写统治族、制度、军制与两重正统
        private static void DrawEmpire(Pane list, float y, float tall, Empire empire)
        {
            bool composite = CompositeEmpireService.IsComposite(empire);
            Pane cell = list.Cell(0f, y, list.W, tall);
            if (empire.CoreKingdom != null) cell.Flag(empire.CoreKingdom, 8f, 8f, 66f);
            cell.Text(empire.GetEmpireFullName(), 84f, 6f, cell.W - 92f, 24f, ShellColors.Gold);
            cell.Text($"{LM.Get("empire_core_royal_surname")} {empire.EmpireSpecificClan?.name ?? LM.Get("empire_core_none")}", 84f, 30f, cell.W - 92f, 20f, ShellColors.Muted, 14f);
            cell.IconText("people", UIHelper.ShortCount(empire.CountPopulation()), 8f, 64f);
            cell.Meter(120f, 64f, cell.W - 128f, "imperial_seal", LM.Get(empire.LegitimacyLabelKey), empire.Legitimacy / 100f, ShellColors.Gold, empire.Legitimacy.ToString(), 50f, 32f);
            if (composite)
            {
                string Name(string culture) => CultureService.IsValidCulture(culture) ? culture.GetCultureTranslate() : culture;
                cell.Line(8f, 94f, cell.W - 16f, "crown", LM.Get("composite_empire_ruling_culture"), Name(CompositeEmpireService.GetRulingCulture(empire)));
                cell.Line(8f, 119f, cell.W - 16f, "bamboo", LM.Get("composite_empire_institutional_culture"), Name(CompositeEmpireService.GetInstitutionalCulture(empire)));
                cell.Line(8f, 144f, cell.W - 16f, "military", LM.Get("composite_empire_military_tradition"), CompositeEmpireService.GetMilitaryTraditionName(empire));
                cell.Line(8f, 169f, cell.W - 16f, "chain", CompositeEmpireService.GetStageName(empire), empire.data.composite_integration + "%");
            }
            cell.Hit(0f, 0f, cell.W, tall, () =>
            {
                EmpireCraftMetaTypeLibrary.selected_empire = empire;
                ScrollWindow.showWindow(nameof(EmpireWindow));
            }, empire.GetEmpireFullName(), composite
                ? $"{LM.Get("composite_empire_dual_legitimacy")} {empire.data.central_plains_legitimacy} / {empire.data.ruling_tradition_legitimacy}\n{LM.Get("composite_route_label")} {CompositeEmpireService.GetRouteName(empire)}"
                : null);
        }

        // ───────── 历代 ─────────
        private void DrawDynasties(Pane page, float top)
        {
            List<Empire> living = EmpireCoreManager.GetEmpires(_core).ToList();
            var all = (_core.empire_history_ids ?? new List<long>()).Distinct().Select(id => (id, histories: GetHistoriesForEmpire(id))).Where(item => item.histories.Count > 0).ToList();
            string heading = WesternTerms.Get("empire_core_history_collection", WesternTerms.Western(_core));
            Pane card = page.Card(0f, top, 450f, page.H - top, heading, "tablet", all.Count.ToString());
            if (all.Count == 0)
            {
                card.Empty("tablet", LM.Get("empire_core_none"));
                page.Card(458f, top, page.W - 458f, page.H - top, LM.Get("empire_core_history_emperors"), "crown").Empty("crown", LM.Get("empire_core_none"));
                return;
            }
            if (all.All(item => item.id != _dynasty)) _dynasty = all[all.Count - 1].id;
            Pane list = card.Scroll(0f, 0f, card.W, card.H, all.Count * 70f, "core_dynasties:" + _core.id);
            string picked = "";
            for (int i = 0; i < all.Count; i++)
            {
                (long id, List<EmpireCraftHistory> histories) = all[i];
                Empire live = living.FirstOrDefault(empire => empire != null && empire.id == id);
                Empire stored = ModClass.EMPIRE_MANAGER.get(id);
                EmpireCraftHistory last = histories[histories.Count - 1];
                string name = live?.GetEmpireFullName() ?? EmpireHistoryDisplay.FullName(last?.empire_full_name, last?.empire_name, stored?.data?.name,
                    string.IsNullOrWhiteSpace(stored?.data?.name) ? null : stored.GetEmpireName(), LM.Get("empire_core_none"));
                string surnames = string.Join(" / ", histories.Select(history => history.royal_surname).Where(text => !string.IsNullOrWhiteSpace(text)).Distinct());
                if (string.IsNullOrWhiteSpace(surnames)) surnames = stored?.EmpireSpecificClan?.name ?? LM.Get("empire_core_none");
                bool exists = live != null && !live.isRekt() && !live.IsArchived();
                if (id == _dynasty) picked = name;
                Pane cell = list.Cell(0f, i * 70f, list.W, 64f, id == _dynasty);
                if (exists && live.CoreKingdom != null) cell.Flag(live.CoreKingdom, 8f, 12f, 56f);
                else cell.Icon("tablet", 22f, 18f, 28f, true);
                cell.Text(name, 74f, 8f, cell.W - 170f, 24f, exists ? ShellColors.Gold : ShellColors.Text);
                cell.Text(surnames, 74f, 33f, cell.W - 170f, 20f, ShellColors.Muted, 14f);
                cell.Text($"{SpanOf(id, histories, live)}{LM.Get("Year")}", cell.W - 92f, 8f, 84f, 24f, ShellColors.Text, 16f, TextAnchor.MiddleRight);
                cell.Text(LM.Get(exists ? "core_alive" : "core_gone"), cell.W - 92f, 33f, 84f, 20f, exists ? ShellColors.Green : ShellColors.Muted, 14f, TextAnchor.MiddleRight);
                cell.Hit(0f, 0f, cell.W, 64f, () =>
                {
                    _dynasty = id;
                    _turn = 0;
                    Refresh();
                });
            }

            List<EmpireCraftHistory> rulers = all.First(item => item.id == _dynasty).histories;
            Empire current = living.FirstOrDefault(empire => empire != null && empire.id == _dynasty);
            FallenEmpireRecord gone = current != null ? null : FallenEmpireRecords.Records.Find(record => record?.id == _dynasty);
            ReignSpan[] spans = gone != null ? RealmAge.Spans(gone, rulers) : RealmAge.Spans(current, rulers);
            int pages = Mathf.Max(1, (rulers.Count + RulersPerPage - 1) / RulersPerPage);
            _turn = Mathf.Clamp(_turn, 0, pages - 1);
            Pane side = page.Card(458f, top, page.W - 458f, page.H - top, $"{picked} · {LM.Get("empire_core_history_emperors")}", "crown", pages > 1 ? null : rulers.Count.ToString(), true);
            side.Pager(side.W, -36f, _turn, pages, turn =>
            {
                _turn = turn;
                Refresh();
            });
            float tall = (side.H - 5f * (RulersPerPage - 1)) / RulersPerPage, longest = Mathf.Max(1, spans.Max(span => span.Years));
            for (int i = 0; i < RulersPerPage && _turn * RulersPerPage + i < rulers.Count; i++)
            {
                EmpireCraftHistory history = rulers[_turn * RulersPerPage + i];
                long id = _dynasty;
                int years = spans[_turn * RulersPerPage + i].Years;
                Pane row = side.Cell(0f, i * (tall + 5f), side.W, tall);
                row.Text((_turn * RulersPerPage + i + 1).ToString(), 8f, 0f, 26f, tall, ShellColors.Muted, 14f);
                row.Text(history.emperor ?? "", 38f, 0f, 110f, tall, ShellColors.Text, 15f);
                row.Text(BuildEmperorTitleText(history), 152f, 0f, 156f, tall, ShellColors.Gold, 14f);
                row.Text(history.year_name ?? "", 312f, 0f, 70f, tall, ShellColors.Muted, 14f);
                row.Bar(386f, (tall - 8f) / 2f, side.W - 386f - 62f, 8f, (years / longest, ShellColors.Gold));
                row.Text($"{years}{LM.Get("Year")}", side.W - 56f, 0f, 50f, tall, ShellColors.Text, 14f, TextAnchor.MiddleRight);
                string held = CoTitleSystem.Names(history);
                row.Hit(0f, 0f, side.W, tall, () => EmpireHistoryWindow.Open(id, history),
                    string.IsNullOrEmpty(held) ? null : history.emperor, string.IsNullOrEmpty(held) ? null : $"{LM.Get("co_title_label")}{held}");
            }
        }

        // 国祚：在的、亡了的都与别处同一个数(见 RealmAge)
        private static int SpanOf(long id, List<EmpireCraftHistory> histories, Empire live)
        {
            if (live?.data != null) return RealmAge.Years(live);
            return FallenEmpireRecords.Records.Find(record => record?.id == id)?.years ?? histories.Sum(history => Math.Max(1, history.total_time));
        }

        private List<EmpireCraftHistory> GetHistoriesForEmpire(long empireId)
        {
            var result = new List<EmpireCraftHistory>();
            var seen = new HashSet<long>();
            Empire activeEmpire = ModClass.EMPIRE_MANAGER.get(empireId);
            if (activeEmpire != null && !activeEmpire.isRekt() && activeEmpire.data?.history != null)
            {
                foreach (var history in activeEmpire.data.history)
                    if (history != null)
                    {
                        result.Add(history);
                        seen.Add(history.id);
                    }
            }

            if (ModClass.ALL_HISTORY_DATA.TryGetValue(empireId, out var archivedHistories) && archivedHistories != null)
            {
                foreach (var history in archivedHistories)
                {
                    if (history == null) continue;
                    if (seen.Add(history.id))
                    {
                        result.Add(history);
                    }
                }
            }

            if (activeEmpire != null && !activeEmpire.isRekt() && activeEmpire.data?.currentHistory != null &&
                seen.Add(activeEmpire.data.currentHistory.id))
                result.Add(activeEmpire.data.currentHistory);
            return result;
        }

        private string BuildEmperorTitleText(EmpireCraftHistory history)
        {
            string titleText = "";

            if (!string.IsNullOrEmpty(history?.miaohao_name))
            {
                titleText += $"{history.empire_name}{LM.Get(history.miaohao_name)}{LM.Get(history.miaohao_suffix)}";
            }

            if (!string.IsNullOrEmpty(history?.shihao_name))
            {
                if (!string.IsNullOrEmpty(titleText))
                {
                    titleText += " / ";
                }
                titleText += PosthumousNameGenerator.ShiTitle(history);
            }

            // 这一朝兼领过的称号(见 CoTitleSystem)
            string coTitles = CoTitleSystem.Names(history);
            if (!string.IsNullOrEmpty(coTitles))
                titleText += string.IsNullOrEmpty(titleText) ? coTitles : LM.Get("co_title_separator") + coTitles;

            return titleText;
        }

        // ───────── 文化 ─────────
        private void DrawCulture(Pane page, float top)
        {
            if (!CultureService.IsValidCulture(_core.default_culture))
                _core.default_culture = CultureService.GetRealmCulture(Owner?.CoreKingdom ?? _core.GetCoreCapital()?.kingdom);
            List<string> cultures = CultureService.CultureKeys.ToList();
            Pane card = page.Card(0f, top, 650f, page.H - top, LM.Get("empire_core_default_culture"), "open_book", cultures.Count.ToString());
            Pane list = card.Scroll(0f, 0f, card.W, card.H, (cultures.Count + 3) / 4 * 94f, "core_cultures");
            float width = (list.W - 18f) / 4f;
            for (int i = 0; i < cultures.Count; i++)
            {
                string culture = cultures[i];
                list.Tile(i % 4 * (width + 6f), i / 4 * 94f, width, 88f, CultureIcons.Get(culture) ?? ShellArt.Icon("open_book"), culture.GetCultureTranslate(),
                    on: culture == _core.default_culture, action: () => ChangeCulture(culture), iconSize: 36f);
            }
            string now = CultureService.IsValidCulture(_core.default_culture) ? _core.default_culture.GetCultureTranslate() : LM.Get("label_none");
            Pane side = page.Card(658f, top, page.W - 658f, page.H - top, now, CultureIcons.Get(_core.default_culture) ?? ShellArt.Icon("open_book"), null, true);
            side.Line(0f, 0f, side.W - 52f, "lock", LM.Get("title_lock"), "");
            side.Toggle(side.W - 46f, 3f, _core.culture_locked, () =>
            {
                // 锁定状态经 CultureService 级联到帝国旗下所有王国法理
                CultureService.SetEmpireCultureLock(_core, !_core.culture_locked);
                Refresh();
            }, LM.Get("title_lock"), LM.Get(_core.culture_locked ? "kingdom_title_culture_locked" : "kingdom_title_culture_unlocked"));
            // 各王国法理现用的文化占几块
            var parts = EmpireCoreManager.GetTitles(_core).Where(title => title?.data != null).GroupBy(title => CultureService.GetEffectiveTitleCulture(title))
                .Select(group => (culture: group.Key, count: group.Count())).OrderByDescending(item => item.count).ToList();
            if (parts.Count > 0)
            {
                side.Pie(parts.Select(item => ((float)item.count, KingdomTitleWindow.CultureTone(item.culture), (Sprite)null)).ToList(),
                    (side.W - 172f) / 2f, 42f, 40, 22, ShellArt.Icon("title"));
                Pane legend = side.Scroll(0f, 224f, side.W, side.H - 224f - 44f, parts.Count * 30f, "core_culture_parts");
                for (int i = 0; i < parts.Count; i++)
                {
                    legend.Fill(0f, i * 30f + 3f, 4f, 22f, KingdomTitleWindow.CultureTone(parts[i].culture));
                    legend.Line(10f, i * 30f, legend.W - 10f, CultureIcons.Get(parts[i].culture) ?? ShellArt.Icon("open_book"),
                        CultureService.IsValidCulture(parts[i].culture) ? parts[i].culture.GetCultureTranslate() : LM.Get("label_none"), parts[i].count.ToString());
                }
            }
            side.Button(LM.Get("core_restore_cultures"), 0f, side.H - 34f, side.W, 34f, () =>
            {
                int restored = EmpireCoreManager.GetTitles(_core).Count(CultureService.RestoreInitialTitleCulture);
                ActionLibrary.showWhisperTip(string.Format(LM.Get("empire_core_restored_title_cultures"), restored));
                Refresh();
            }, true, true, LM.Get("core_restore_cultures"), LM.Get("empire_core_restore_title_cultures"));
        }

        private void ChangeCulture(string value)
        {
            if (!CultureService.SetEmpireDefaultCulture(_core, value, _core.culture_locked)) ActionLibrary.showWhisperTip("empire_core_culture_taken");
            else Refresh();
        }

        // ───────── 各文化名：眼下是什么文化就用什么名 ─────────
        private void DrawNames(Pane page, float top)
        {
            Pane card = page.Card(0f, top, page.W, page.H - top, LM.Get("culture_names"), "brush", LM.Get("culture_names_rule"));
            CultureNamesView.Draw(card, 0f, 0f, card.W, card.H, 3, _core, (culture, name) =>
            {
                DeJureEditing.SetCultureName(DeJureLayer.Core, _core, culture, name);
                Refresh();
            }, "core_culture_names:" + _core.id);
        }

        // ───────── 天下 ─────────
        private void DrawTianxia(Pane page, float top)
        {
            EmpireCore lead = TianxiaSystem.Lead(_core);
            List<EmpireCore> members = TianxiaSystem.Members(lead).ToList();
            Kingdom holder = TianxiaSystem.Holder(lead);
            Pane card = page.Card(0f, top, 490f, page.H - top, TianxiaSystem.Name(lead), "sun", null, true);
            if (holder != null) card.Flag(holder, 0f, 4f, 80f);
            else card.Icon("sun", 12f, 4f, 56f, true);
            card.Text(holder != null ? holder.GetKingdomName() : LM.Get("label_vacant"), 92f, 2f, card.W - 92f, 26f, ShellColors.Gold, 18f);
            card.Text(TianxiaSystem.MandateText(lead), 92f, 30f, card.W - 92f, 44f, ShellColors.Muted, 14f, TextAnchor.UpperLeft, true);
            card.Text(LM.Get("tianxia_name_input"), 0f, 88f, card.W, 22f, ShellColors.Muted, 14f);
            card.Input(0f, 112f, card.W, 34f, TianxiaSystem.Name(lead), null, value =>
            {
                TianxiaSystem.Rename(_core, value);
                Refresh();
            });
            string id = TianxiaSystem.TianxiaId(lead);
            if (!string.IsNullOrEmpty(id)) card.Text(string.Format(LM.Get("tianxia_id_label"), id), 0f, 156f, card.W, 24f, ShellColors.Muted, 14f);
            float half = (card.W - 8f) / 2f;
            card.Button(LM.Get("tianxia_leave"), 0f, card.H - 34f, half, 34f, () =>
            {
                TianxiaSystem.Leave(_core);
                Refresh();
            }, true, members.Count > 1);
            card.Button(LM.Get("tianxia_open"), half + 8f, card.H - 34f, half, 34f, () => TianxiaWindow.Open(_core));

            Pane side = page.Card(498f, top, page.W - 498f, page.H - top, LM.Get("tianxia_section_cores"), "title", members.Count.ToString());
            Pane list = side.Scroll(0f, 0f, side.W, side.H, members.Count * 56f, "core_tianxia:" + lead.id);
            for (int i = 0; i < members.Count; i++)
            {
                EmpireCore core = members[i];
                Kingdom owner = EmpireCoreManager.GetEmpires(core).FirstOrDefault(empire => !empire.IsArchived())?.CoreKingdom;
                Pane cell = list.Cell(0f, i * 56f, list.W, 50f, core == _core);
                cell.Fill(2f, 2f, 5f, 46f, TianxiaWindow.CoreColor(core));
                if (owner != null) cell.Flag(owner, 14f, 8f, 46f);
                else cell.Icon("title", 24f, 11f, 28f, true);
                cell.Text(EmpireCoreManager.GetStatusDisplayName(core), 70f, 0f, cell.W - 180f, 50f);
                cell.Text(string.Format(LM.Get("empire_cities_value"), EmpireCoreManager.GetCities(core).Count), cell.W - 108f, 0f, 100f, 50f, ShellColors.Muted, 15f, TextAnchor.MiddleRight);
                cell.Hit(0f, 0f, cell.W, 50f, () => Pick(core));
            }
        }
    }
}
