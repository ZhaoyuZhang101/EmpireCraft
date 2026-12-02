using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GamePatches;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.UI.Components;
using NeoModLoader.General;
using NeoModLoader.General.UI.Window.Layout;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Windows
{
    // 宗教窗口(用户 2026-10-27 定稿示意图 Tasks/ui-mockups/religion-wide.png ②~⑥)：点宗教图层、原版宗教链接
    // (见 ReligionWindowRedirectPatch)、天下宗教名册打开。
    //   · 左栏：宗教档案(名、地位、类型 · 天下 · 立教)、圣地(伊斯兰分出的另标分支：什叶派、伊斯玛仪派、对立哈里发自成一派)、
    //     教首(教宗、哈里发、兼管的皇帝；大分裂中加对立教宗)、页目、原版宗教窗口；
    //   · 右栏六页：概况(主指标、宗教性质、近况、奉为国教的国家——大分裂中标出各国奉哪位教宗)、
    //     教廷(教权、教宗正统构成、西方大分裂两边与各自服从的国、对立一线历任或上次大分裂、各帝国与教廷；
    //     伊斯兰是哈里发座：对立哈里发、各对立哈里发的历任、已废的对立哈里发、复古运动，见 IslamicSchismSystem)、
    //     分布(各国信众、本教为国教的国家里的异教城)、谱系(母教与分出的教会、宗教改革各支的改革者与传布、并入的地方教会、与各分支的关系)、
    //     圣战与骑士团、大事记(按类筛选，见 ReligionChronicle)。
    //   · 概况页另有教义卡与融合进度卡(用户 2026-11-06，见 ReligionInfoWindow.Tenets.cs)。
    public partial class ReligionInfoWindow : WideScrollWindow<ReligionInfoWindow>
    {
        public enum Page { Overview, Papacy, Distribution, Lineage, HolyWar, Chronicle }

        private const int MaxStates = 6, MaxHolders = 12, MaxEvents = ReligionChronicle.MaxEvents, MaxRealms = 8, MaxHeads = 20;
        private const float ColumnWidth = UIHelper.PageColumnWidth;

        private static Religion _pending;
        private static Page _pendingPage;
        private Religion _religion;
        private Page _page;
        private int _chronicleKind = -1;
        private int _distributionFilter;

        private readonly List<City> _cities = new();
        private float _people, _worldPeople;
        private List<Kingdom> _states = new();
        // 各天下：本教信众、天下总人口(概况页"奉本教的天下")
        private readonly Dictionary<EmpireCore, float> _realmFollowers = new(), _realmPeople = new();

        public static void Open(Religion religion, Page page = Page.Overview)
        {
            if (!ReligionDisplay.Alive(religion)) return;
            _pending = religion;
            _pendingPage = page;
            ScrollWindow.showWindow(nameof(ReligionInfoWindow));
        }

        protected override void OnOpen()
        {
            if (_pending == null) return;
            if (_pending != _religion)
            {
                _chronicleKind = -1;
                _distributionFilter = 0;
            }
            _religion = _pending;
            _page = _pendingPage;
            _pending = null;
        }

        private void Go(Page page)
        {
            _page = page;
            Refresh(resetScroll: true);
        }

        protected override void Prepare()
        {
            _cities.Clear();
            _people = _worldPeople = 0f;
            _states = new List<Kingdom>();
            _realmFollowers.Clear();
            _realmPeople.Clear();
            if (!ReligionDisplay.Alive(_religion)) return;
            ReligionHeads.Note(_religion);
            foreach (City city in World.world.cities.list)
            {
                if (city?.data == null || city.isRekt()) continue;
                float count = city.CountLivingPopulation();
                _worldPeople += count;
                EmpireCore realm = TianxiaSystem.LeadOf(city);
                if (realm != null)
                {
                    _realmPeople.TryGetValue(realm, out float all);
                    _realmPeople[realm] = all + count;
                }
                if (city.religion != _religion) continue;
                _cities.Add(city);
                _people += count;
                if (realm == null) continue;
                _realmFollowers.TryGetValue(realm, out float followers);
                _realmFollowers[realm] = followers + count;
            }
            _states = World.world.kingdoms.list.Where(kingdom => kingdom?.data != null && !kingdom.isRekt() && !kingdom.wild &&
                                                                  kingdom.religion == _religion)
                .OrderByDescending(kingdom => kingdom.cities.Count).ToList();
        }

        // ───────── 左栏 ─────────
        protected override void DrawRail(AutoVertLayoutGroup rail)
        {
            if (!ReligionDisplay.Alive(_religion))
            {
                rail.AddRailTitle(LM.Get("ReligionInfoWindow Title"));
                return;
            }
            Religion religion = _religion;
            float cardWidth = UIHelper.RailWidth + 4f, rowWidth = UIHelper.RailWidth - 8f;
            var head = rail.BeginRailCard("FactionFrame_dominate");
            head.AddColorStrip(cardWidth, ReligionDisplay.MainColor(religion), 3f);
            head.AddRailText(religion.name.ColorString(WideKit.Gold), 10, 14f);
            (string standing, string standingHex) = ReligionDisplay.Standing(religion);
            head.AddRailText(standing.ColorString(standingHex), 7, 10f);
            head.AddRailText(string.Format(LM.Get("religion_rail_summary"), ReligionDisplay.FaithName(religion),
                ReligionDisplay.SphereName(religion)).ColorString(WideKit.Muted), 6, 9f);
            head.AddRailText(string.Format(LM.Get("religion_rail_age"), religion.getAge()).ColorString(WideKit.Muted), 6, 9f);

            // 圣地一个天下一处：教派随本宗，地方教会没有；它们自己那座城只是中心(见 ReligionSphere"教派与圣地")
            City holy = ReligionSphere.HolySite(religion), center = ReligionSphere.Center(religion);
            bool local = ReligionSphere.IsLocalChurch(religion);
            var seat = rail.BeginRailCard();
            int seatRow = 0;
            seat.AddRailRow(rowWidth, LM.Get("papacy_holy_city"),
                holy != null ? holy.GetCityName() : LM.Get(local ? "label_none" : "papacy_see_lost"),
                holy != null ? WideKit.Gold : local ? WideKit.Soft : WideKit.Red, seatRow++);
            if (holy?.kingdom != null)
                seat.AddRailRow(rowWidth, LM.Get("religion_holy_owner"), holy.kingdom.GetKingdomName(), WideKit.Soft, seatRow++);
            if (center != null && center != holy)
                seat.AddRailRow(rowWidth, LM.Get("religion_center_city"), center.GetCityName(), WideKit.Soft, seatRow++);
            City crusadeCity = PapacySystem.CallsHolyWar(religion) ? PapacySystem.CrusadeCity(religion) : null;
            if (crusadeCity != null && crusadeCity != holy && crusadeCity != religion.GetCity())
                seat.AddRailRow(rowWidth, LM.Get("religion_crusade_city"), crusadeCity.GetCityName(), WideKit.Red, seatRow++);
            // 伊斯兰分出的分支(见 IslamicSchismSystem.BranchLabel)
            string branch = IslamicSchismSystem.BranchLabel(religion);
            if (branch.Length > 0) seat.AddRailRow(rowWidth, LM.Get("religion_row_branch"), branch, ReligionDisplay.Purple, seatRow);

            Religion root = ReligionSphere.Root(religion);
            if (PapacySystem.HasSee(religion))
            {
                // 教宗按人认(君主改纯数据后多半没有实体，见 PapacySystem.PopePerson)
                PersonView leader = PapacySystem.PopePerson(religion);
                var who = rail.BeginRailCard();
                who.AddPersonRow(cardWidth, leader, ReligionDisplay.HeadCaption(religion, leader),
                    leader.Exists ? leader.Name : LM.Get("label_none"),
                    PopeLegitimacy.Applies(religion)
                        ? string.Format(LM.Get("religion_pope_legitimacy_short"), PopeLegitimacy.Get(religion))
                        : null);
                // 西方大分裂：对立教宗与对立教廷
                PapalSchismData schism = PapacySystem.ActiveSchism(religion);
                if (schism != null)
                {
                    // 对立教宗按人认：并回人口的照族谱画(见 PapacySystem.AntipopePerson)
                    PersonView antipope = PapacySystem.AntipopePerson(religion);
                    if (antipope.Body == null && antipope.Identity != null)
                        who.AddIdentityRow(cardWidth, antipope.Identity, LM.Get("papacy_antipope"), schism.see_city_name);
                    else
                        who.AddPersonRow(cardWidth, antipope.Body, LM.Get("papacy_antipope"),
                            antipope.Body != null ? antipope.Name : LM.Get("label_none"), schism.see_city_name);
                }
            }
            else if (root != religion && ReligionDisplay.Alive(root))
            {
                // 教派没有自己的教宗：号召力在本宗，这里给出本宗的教宗
                PersonView leader = PapacySystem.PopePerson(root);
                var who = rail.BeginRailCard();
                who.AddPersonRow(cardWidth, leader, string.Format(LM.Get("religion_hierarchy_branch"), root.name),
                    leader.Exists ? leader.Name : LM.Get("label_none"), null);
            }

            var menu = rail.BeginRailMenu(LM.Get("religion_rail_group"));
            int index = 0;
            menu.AddRailOption(Icon("iconReligion"), LM.Get("religion_page_overview"), null, _page == Page.Overview,
                () => Go(Page.Overview), index++);
            menu.AddRailOption(Icon("iconKings", "iconKingdom"), ReligionDisplay.HierarchyName(religion), null, _page == Page.Papacy,
                () => Go(Page.Papacy), index++);
            menu.AddRailOption(Icon("iconCity"), LM.Get("religion_page_distribution"), _cities.Count.ToString(),
                _page == Page.Distribution, () => Go(Page.Distribution), index++);
            menu.AddRailOption(Icon("iconFamily"), LM.Get("religion_page_lineage"),
                ReligionDisplay.Children(religion).Count.ToString(), _page == Page.Lineage, () => Go(Page.Lineage), index++);
            menu.AddRailOption(Icon("iconWar"), LM.Get("religion_page_holywar"), PapacySystem.Orders(religion).Count().ToString(),
                _page == Page.HolyWar, () => Go(Page.HolyWar), index++);
            menu.AddRailOption(Icon("iconWorldLog", "iconClock"), LM.Get("religion_page_chronicle"),
                ReligionChronicle.Events(religion).Count.ToString(), _page == Page.Chronicle, () => Go(Page.Chronicle), index++);

            rail.AddRailButton("religion_open_vanilla", LM.Get("religion_open_vanilla"),
                () => ReligionWindowRedirectPatch.OpenVanilla(religion));
        }

        private static Sprite Icon(params string[] names) => UIHelper.FirstSprite(names.Select(name => "ui/icons/" + name).ToArray());

        // ───────── 右栏 ─────────
        protected override void DrawPage(AutoVertLayoutGroup page)
        {
            if (!ReligionDisplay.Alive(_religion))
            {
                page.AddEmptyCard(PageWidth, LM.Get("ReligionInfoWindow Title"), LM.Get("religion_gone_hint"));
                return;
            }
            switch (_page)
            {
                case Page.Papacy: DrawPapacy(page); break;
                case Page.Distribution: DrawDistribution(page); break;
                case Page.Lineage: DrawLineage(page); break;
                case Page.HolyWar: DrawHolyWar(page); break;
                case Page.Chronicle: DrawChronicle(page); break;
                default: DrawOverview(page); break;
            }
        }

        private string Share() => _worldPeople > 0f ? $"{_people / _worldPeople:P0}" : "—";

        // 概况
        private void DrawOverview(AutoVertLayoutGroup page)
        {
            Religion religion = _religion;
            (string standing, _) = ReligionDisplay.Standing(religion);
            page.AddPageHeader(PageWidth, LM.Get("religion_page_overview"), standing);
            bool hierarchy = PapacySystem.HasSee(religion);
            page.AddKpiRow(PageWidth,
                (string.Format(LM.Get("religion_kpi_people"), Share()), UIHelper.ShortCount(_people), WideKit.Green),
                (LM.Get("religion_kpi_cities"), _cities.Count.ToString(), WideKit.Gold),
                (LM.Get("religion_kpi_states"), _states.Count.ToString(), WideKit.Cyan),
                hierarchy
                    ? (LM.Get("papacy_authority"), $"{PapacySystem.Authority(religion):0}", WideKit.Orange)
                    : (LM.Get("religion_kpi_age"), religion.getAge().ToString(), WideKit.Muted));

            var columns = page.BeginColumns(PageWidth);
            var nature = columns.BeginColumnCard(ColumnWidth, LM.Get("religion_card_nature"), WideKit.Gold,
                ReligionDisplay.FaithName(religion));
            int row = 0;
            nature.AddValueRow(ColumnWidth, row++, LM.Get("religion_row_hierarchy"), ReligionDisplay.HierarchyValue(religion),
                hierarchy ? WideKit.Gold : WideKit.Soft);
            nature.AddValueRow(ColumnWidth, row++, LM.Get("religion_row_exclusive"), ReligionDisplay.ExclusiveName(religion));
            nature.AddValueRow(ColumnWidth, row++, LM.Get("religion_row_mission"), ReligionDisplay.MissionName(religion), WideKit.Green);
            nature.AddValueRow(ColumnWidth, row++, LM.Get("religion_row_inertia"), ReligionDisplay.InertiaName(religion));
            nature.AddValueRow(ColumnWidth, row, LM.Get("religion_row_holywar"), ReligionDisplay.HolyWarName(religion),
                ReligionFaith.WagesHolyWar(religion) ? WideKit.Red : WideKit.Soft);

            var data = religion.GetOrCreate();
            War crusade = PapacySystem.ActiveCrusade(religion);
            var recent = columns.BeginColumnCard(ColumnWidth, LM.Get("religion_card_recent"), WideKit.Gold);
            row = 0;
            recent.AddValueRow(ColumnWidth, row++, LM.Get("religion_row_crusade"),
                crusade != null ? crusade.data.name : LM.Get("label_none"), crusade != null ? WideKit.Red : WideKit.Soft);
            recent.AddValueRow(ColumnWidth, row++, LM.Get("papacy_orders_title"), PapacySystem.Orders(religion).Count().ToString(), WideKit.Gold);
            PapalSchismData schism = PapacySystem.ActiveSchism(religion);
            recent.AddValueRow(ColumnWidth, row++, LM.Get("religion_row_antipope"),
                schism != null
                    ? $"{PapacySystem.AntipopeName(religion)} · {schism.see_city_name}"
                    : LM.Get(data.Schism ? "religion_yes" : "religion_no"), data.Schism ? WideKit.Red : WideKit.Green);
            recent.AddValueRow(ColumnWidth, row++, LM.Get("papacy_state_captive"),
                LM.Get(PapacySystem.IsCaptive(religion) ? "religion_yes" : "religion_no"),
                PapacySystem.IsCaptive(religion) ? WideKit.Red : WideKit.Green);
            recent.AddValueRow(ColumnWidth, row++, LM.Get("religion_row_children"), ReligionDisplay.Children(religion).Count.ToString(),
                ReligionDisplay.Purple);
            // 分出的教会：发端；有教廷的普世教会：宗教改革分出几支(见 PapacySystem.Reformation)
            string origin = ReligionDisplay.OriginText(religion);
            if (origin.Length > 0)
                recent.AddValueRow(ColumnWidth, row, LM.Get("religion_row_origin"), origin, ReligionDisplay.Purple);
            else if (ReligionFaith.IsPapal(religion))
                recent.AddValueRow(ColumnWidth, row, LM.Get("religion_row_reformations"),
                    PapacySystem.Reformations(religion).Count.ToString(), ReligionDisplay.Purple);

            DrawTenets(page);

            var states = page.BeginCard(PageWidth, LM.Get("religion_card_states"), WideKit.Gold, _states.Count.ToString());
            if (_states.Count == 0) states.AddParagraph(PageWidth, LM.Get("religion_states_none"), hex: WideKit.Muted);
            int index = 0;
            foreach (Kingdom kingdom in _states.Take(MaxStates))
            {
                Kingdom target = kingdom;
                states.AddListRow(PageWidth, index++, null, kingdom.GetKingdomName(), StateDetail(kingdom), () => OpenKingdom(target),
                    WideKit.Hex(kingdom.getColor()?._color_text ?? Color.white), 110f);
            }

            // 奉本教的天下：信众多的在前，教廷所在的标出来(天下之名只有它能授，见 RealmNamingSystem.SeeLead)
            EmpireCore see = RealmNamingSystem.SeeLead(religion);
            var realms = _realmFollowers.Where(pair => pair.Value > 0f).OrderByDescending(pair => pair.Value).ToList();
            var realmCard = page.BeginCard(PageWidth, LM.Get("religion_card_realms"), WideKit.Gold, realms.Count.ToString());
            if (realms.Count == 0) realmCard.AddParagraph(PageWidth, LM.Get("religion_realms_none"), hex: WideKit.Muted);
            index = 0;
            foreach (KeyValuePair<EmpireCore, float> pair in realms.Take(MaxRealms))
            {
                EmpireCore realm = pair.Key;
                _realmPeople.TryGetValue(realm, out float all);
                string detail = string.Format(LM.Get("religion_realm_detail"), UIHelper.ShortCount(pair.Value),
                    all > 0f ? $"{pair.Value / all:P0}" : "—");
                if (realm == see) detail += " · " + LM.Get("religion_realm_see");
                realmCard.AddListRow(PageWidth, index++, null, TianxiaSystem.Name(realm), detail, () => TianxiaWindow.Open(realm),
                    realm == see ? WideKit.Gold : WideKit.Soft, 110f);
            }
        }

        private static string StateDetail(Kingdom kingdom)
        {
            string detail = string.Format(LM.Get("religion_state_cities"), kingdom.cities.Count);
            Empire empire = kingdom.GetEmpire();
            if (empire != null && empire.CoreKingdom == kingdom && PapacySystem.Applies(empire))
            {
                var state = PapacySystem.State(empire);
                detail += " · " + LM.Get(PapacySystem.IsCrowned(empire)
                    ? state.self_crowned ? "papacy_crown_self" : "papacy_crown_pope"
                    : "papacy_crown_none");
            }
            if (ReligionConversionSystem.RecentlyConverted(kingdom)) detail += " · " + LM.Get("religion_state_converted");
            string obedience = ReligionDisplay.ObedienceTag(kingdom);
            if (obedience.Length > 0) detail += " · " + obedience;
            return detail;
        }

        // 教廷
        private void DrawPapacy(AutoVertLayoutGroup page)
        {
            Religion religion = _religion;
            if (!ReligionFaith.HasHierarchy(religion))
            {
                page.AddEmptyCard(PageWidth, ReligionDisplay.HierarchyName(religion), LM.Get("religion_no_hierarchy_hint"));
                return;
            }
            if (!PapacySystem.HasSee(religion))
            {
                DrawNoSee(page, religion);
                return;
            }
            Kingdom see = PapacySystem.Papacy(religion);
            page.AddPageHeader(PageWidth, ReligionDisplay.HierarchyName(religion),
                see != null ? see.GetKingdomName() : LM.Get("papacy_see_lost"), SeeState(religion));
            List<Empire> empires = EmpiresOf(religion);
            int crowned = empires.Count(PapacySystem.IsCrowned), banned = empires.Count(PapacySystem.IsExcommunicated);
            bool papal = PopeLegitimacy.Applies(religion);
            int legitimacy = PopeLegitimacy.Get(religion);
            // 伊斯兰没有绝罚：第四格换成对立哈里发几位(见 IslamicSchismSystem)
            bool caliphal = ReligionFaith.IsCaliphal(religion);
            int rivals = caliphal ? IslamicSchismSystem.ActiveRivals(religion).Count : 0;
            page.AddKpiRow(PageWidth,
                (LM.Get("papacy_authority"), $"{PapacySystem.Authority(religion):0}", WideKit.Orange),
                (LM.Get("religion_pope_legitimacy"), papal ? legitimacy.ToString() : "—",
                    papal ? WideKit.Grade(legitimacy, 60, PopeLegitimacy.AntipopeBelow) : WideKit.Muted),
                (LM.Get("religion_kpi_crowned"), $"{crowned} / {empires.Count}", WideKit.Cyan),
                caliphal
                    ? (LM.Get("religion_card_rival_caliphs"), rivals.ToString(), rivals > 0 ? WideKit.Red : WideKit.Green)
                    : (LM.Get("religion_kpi_banned"), banned.ToString(), banned > 0 ? WideKit.Red : WideKit.Green));

            var columns = page.BeginColumns(PageWidth);
            PersonView head = PapacySystem.PopePerson(religion);
            var who = columns.BeginColumnCard(ColumnWidth, ReligionDisplay.HeadTitle(religion), WideKit.Gold);
            who.AddPersonRow(ColumnWidth, head, ReligionDisplay.HeadCaption(religion, head),
                head.Exists ? head.Name : LM.Get("label_none"));
            var data = religion.GetOrCreate();
            // 记着的现任教宗是不是他：单位编号、族谱编号两种记法都认(见 RulerKeys)
            int chosen = head.Exists && RulerKeys.Is(PapacySystem.Papacy(religion), head, data.LeaderID) ? data.PopeChosenBy : 0;
            who.AddValueRow(ColumnWidth, 0, LM.Get("religion_row_chosen"), LM.Get("religion_chosen_" + chosen),
                chosen == PapalElection.ByConclave ? WideKit.Green : chosen == PapalElection.ByImposition ? WideKit.Red : WideKit.Soft);
            who.AddValueRow(ColumnWidth, 1, LM.Get("papacy_holy_city"), PapacySystem.HolyCity(religion)?.GetCityName() ?? LM.Get("papacy_see_lost"),
                WideKit.Gold);

            var parts = columns.BeginColumnCard(ColumnWidth, LM.Get("religion_card_pope_legitimacy"), WideKit.Gold,
                papal ? legitimacy.ToString() : "—");
            if (!papal)
                parts.AddParagraph(ColumnWidth, LM.Get("religion_caliph_legitimacy_hint"), hex: WideKit.Muted);
            int row = 0;
            foreach ((string key, int value) in PopeLegitimacy.Breakdown(religion))
                parts.AddValueRow(ColumnWidth, row++, LM.Get(key), value > 0 && key != "pope_legit_base" ? $"+{value}" : value.ToString(),
                    value < 0 ? WideKit.Red : key == "pope_legit_base" ? WideKit.Soft : WideKit.Green);

            // 伊斯兰：对立哈里发、各自的历任、已废的对立哈里发、复古运动
            if (caliphal) DrawCaliphates(page, religion);

            // 西方大分裂：两位教宗与各自服从的国；没在闹的列上次(见 PapacySystem.Antipope)
            PapalSchismData schism = PapacySystem.ActiveSchism(religion);
            if (schism != null) DrawSchism(page, religion, schism);
            else if (data.PapalSchism != null && data.PapalSchism.ended_at >= 0d)
            {
                var last = page.BeginCard(PageWidth, LM.Get("religion_schism_last"), WideKit.Muted);
                last.AddValueRow(PageWidth, 0, ReligionDisplay.SchismCause(data.PapalSchism),
                    string.Format(LM.Get("religion_schism_last_value"), HistoryDateFormatter.GetYear(data.PapalSchism.started_at),
                        HistoryDateFormatter.GetYear(data.PapalSchism.ended_at), ReligionDisplay.SchismOutcome(data.PapalSchism)),
                    WideKit.Soft);
            }

            // 天下之名：只有教廷能授，也只授教廷所在天下这一个(见 RealmNamingSystem.SeeLead)
            if (ReligionFaith.IsPapal(religion))
            {
                EmpireCore realm = RealmNamingSystem.SeeLead(religion);
                Empire universal = realm == null ? null : RealmNamingSystem.OtherUniversal(realm, null);
                string baseName = realm == null ? "" : RealmNamingSystem.TianxiaBaseName(realm);
                var naming = page.BeginCard(PageWidth, LM.Get("religion_card_tianxia_name"), WideKit.Gold,
                    string.IsNullOrWhiteSpace(baseName) ? LM.Get("label_none") : baseName);
                naming.AddValueRow(PageWidth, 0, LM.Get("religion_row_see_realm"),
                    realm == null ? LM.Get("label_none") : TianxiaSystem.Name(realm), WideKit.Gold);
                naming.AddValueRow(PageWidth, 1, LM.Get("religion_row_grant_name"),
                    string.IsNullOrWhiteSpace(baseName) ? LM.Get("label_none") : baseName, WideKit.Gold);
                naming.AddValueRow(PageWidth, 2, LM.Get("religion_row_universal"),
                    universal != null ? universal.GetEmpireFullName() : LM.Get("religion_universal_none"),
                    universal != null ? WideKit.Cyan : WideKit.Soft);
                naming.AddParagraph(PageWidth, LM.Get("religion_tianxia_name_hint"), hex: WideKit.Muted);
            }

            DrawEmpires(page, empires);

            // 历代教首：新的在前
            List<ReligionExtension.ReligionHeadRecord> heads = ReligionHeads.Of(religion);
            var lineage = page.BeginCard(PageWidth, string.Format(LM.Get("religion_card_heads"), ReligionDisplay.HeadTitle(religion)),
                WideKit.Gold, heads.Count.ToString());
            if (heads.Count == 0) lineage.AddParagraph(PageWidth, LM.Get("religion_heads_none"), hex: WideKit.Muted);
            int index = 0;
            foreach (ReligionExtension.ReligionHeadRecord record in Enumerable.Reverse(heads).Take(MaxHeads))
            {
                // 按族谱认人(并回人口的也取得到现在的名字，见 ReligionHeads.Person)
                PersonView person = ReligionHeads.Person(record);
                lineage.AddListRow(PageWidth, index++, null, ReligionHeads.Alive(person) ? person.Name : record.name, HeadDetail(record), null,
                    record.to < 0d ? WideKit.Gold : WideKit.Soft, 110f);
            }
        }

        // 伊斯兰分裂(见 IslamicSchismSystem)：现存对立哈里发(点开其国)、各对立哈里发的历任、已废的(新的在前)、复古运动(新的在前)
        private void DrawCaliphates(AutoVertLayoutGroup page, Religion religion)
        {
            List<RivalCaliphateData> active = IslamicSchismSystem.ActiveRivals(religion);
            var card = page.BeginCard(PageWidth, LM.Get("religion_card_rival_caliphs"), WideKit.Red, active.Count.ToString());
            if (active.Count == 0) card.AddParagraph(PageWidth, LM.Get("religion_rival_caliphs_none"), hex: WideKit.Muted);
            int index = 0;
            foreach (RivalCaliphateData rival in active)
            {
                Kingdom seat = IslamicSchismSystem.Seat(rival);
                card.AddListRow(PageWidth, index++, null, IslamicSchismSystem.RivalSummary(rival), null,
                    seat != null ? () => OpenKingdom(seat) : null, WideKit.Gold, PageWidth - 20f);
            }
            foreach (RivalCaliphateData rival in active)
            {
                List<ReligionExtension.ReligionHeadRecord> heads = rival.heads ?? new List<ReligionExtension.ReligionHeadRecord>();
                if (heads.Count == 0) continue;
                Kingdom seat = IslamicSchismSystem.Seat(rival);
                string realm = seat?.capital?.GetCityName() ?? rival.seat_name;
                var lineage = page.BeginCard(PageWidth, string.Format(LM.Get("religion_card_rival_heads"), realm), WideKit.Gold,
                    heads.Count.ToString());
                index = 0;
                foreach (ReligionExtension.ReligionHeadRecord record in Enumerable.Reverse(heads).Take(MaxHeads))
                {
                    PersonView person = ReligionHeads.Person(record);
                    lineage.AddListRow(PageWidth, index++, null, ReligionHeads.Alive(person) ? person.Name : record.name, HeadDetail(record),
                        null, record.to < 0d ? WideKit.Gold : WideKit.Soft, 110f);
                }
            }
            List<RivalCaliphateData> ended = IslamicSchismSystem.AllRivals(religion).Where(rival => rival.ended_at >= 0d)
                .OrderByDescending(rival => rival.ended_at).ToList();
            if (ended.Count > 0)
            {
                var past = page.BeginCard(PageWidth, LM.Get("religion_card_rival_caliphs_ended"), WideKit.Muted, ended.Count.ToString());
                index = 0;
                foreach (RivalCaliphateData rival in ended.Take(MaxHolders))
                    past.AddListRow(PageWidth, index++, null, IslamicSchismSystem.RivalEndedSummary(rival), null, null, WideKit.Soft,
                        PageWidth - 20f);
            }
            List<ReformMovementData> movements = IslamicSchismSystem.Movements(religion).OrderByDescending(movement => movement.founded_at)
                .ToList();
            if (movements.Count == 0) return;
            var reform = page.BeginCard(PageWidth, LM.Get("religion_card_reform_movements"), WideKit.Orange, movements.Count.ToString());
            index = 0;
            foreach (ReformMovementData movement in movements.Take(MaxHolders))
                reform.AddListRow(PageWidth, index++, null, IslamicSchismSystem.MovementSummary(movement), null, null,
                    movement.stage == 2 ? WideKit.Soft : WideKit.Orange, PageWidth - 20f);
        }

        // 西方大分裂：页眉一行起因与年数、对立一线历任，下面两栏各一位教宗与服从的国
        private void DrawSchism(AutoVertLayoutGroup page, Religion religion, PapalSchismData schism)
        {
            (List<Kingdom> rome, List<Kingdom> rival) = PapacySystem.Obediences(religion);
            float share = PapacySystem.AntipopeShare(religion);
            var card = page.BeginCard(PageWidth, LM.Get("religion_card_schism"), WideKit.Red,
                string.Format(LM.Get("religion_schism_header"), Date.getYearsSince(schism.started_at), ReligionDisplay.SchismCause(schism)));
            string line = string.Join("、", (schism.line ?? new List<RivalPopeRecord>()).Select(record =>
                string.Format(LM.Get("religion_schism_line_entry"), record.name, HistoryDateFormatter.GetYear(record.from),
                    record.to < 0d ? LM.Get("religion_head_now") : HistoryDateFormatter.GetYear(record.to))));
            card.AddValueRow(PageWidth, 0, LM.Get("religion_schism_line"), line.Length > 0 ? line : LM.Get("label_none"), WideKit.Soft);

            var columns = page.BeginColumns(PageWidth);
            PersonView pope = PapacySystem.PopePerson(religion);
            var left = columns.BeginColumnCard(ColumnWidth, LM.Get("religion_schism_side_rome"), WideKit.Gold,
                string.Format(LM.Get("religion_schism_side_detail"), rome.Count, $"{1f - share:P0}"));
            left.AddPersonRow(ColumnWidth, pope, LM.Get("papacy_pope"), pope.Exists ? pope.Name : LM.Get("label_none"),
                PapacySystem.HolyCity(religion)?.GetCityName() ?? LM.Get("papacy_see_lost"));
            left.AddParagraph(ColumnWidth, ReligionDisplay.RealmNames(rome), hex: WideKit.Soft);

            PersonView antipope = PapacySystem.AntipopePerson(religion);
            Kingdom patron = PapacySystem.AntipopeSee(religion);
            var right = columns.BeginColumnCard(ColumnWidth, LM.Get("religion_schism_side_antipope"), WideKit.Red,
                string.Format(LM.Get("religion_schism_side_detail"), rival.Count, $"{share:P0}"));
            string seeDetail = string.Format(LM.Get("religion_schism_see_detail"), schism.see_city_name,
                patron?.GetKingdomName() ?? LM.Get("label_none"));
            // 对立教宗按人认：并回人口的照族谱画
            if (antipope.Body == null && antipope.Identity != null)
                right.AddIdentityRow(ColumnWidth, antipope.Identity, LM.Get("papacy_antipope"), seeDetail);
            else
                right.AddPersonRow(ColumnWidth, antipope.Body, LM.Get("papacy_antipope"),
                    antipope.Body != null ? antipope.Name : LM.Get("label_none"), seeDetail);
            right.AddParagraph(ColumnWidth, ReligionDisplay.RealmNames(rival), hex: WideKit.Soft);
        }

        private static string HeadDetail(ReligionExtension.ReligionHeadRecord record)
        {
            bool reigning = record.to < 0d;
            int years = reigning ? Date.getYearsSince(record.from) : Mathf.Max(0, Date.getYear(record.to) - Date.getYear(record.from));
            string chosen = LM.Get(record.chosen_by > 0 ? "religion_chosen_" + record.chosen_by : "religion_head_succeeded");
            string detail = string.Format(LM.Get("religion_head_detail"), HistoryDateFormatter.GetYear(record.from),
                reigning ? LM.Get("religion_head_now") : HistoryDateFormatter.GetYear(record.to), years, chosen);
            return reigning || string.IsNullOrEmpty(record.end) ? detail : detail + " · " + LM.Get(record.end);
        }

        private static List<Empire> EmpiresOf(Religion religion) =>
            (ModClass.EMPIRE_MANAGER?.ToList() ?? new List<Empire>())
            .Where(empire => empire?.data != null && !empire.IsArchived() && !empire.isRekt() &&
                             PapacySystem.ReligionOf(empire) == religion).ToList();

        private void DrawEmpires(AutoVertLayoutGroup page, List<Empire> empires)
        {
            var relations = page.BeginCard(PageWidth, LM.Get("religion_card_empires"), WideKit.Gold, empires.Count.ToString());
            if (empires.Count == 0) relations.AddParagraph(PageWidth, LM.Get("religion_empires_none"), hex: WideKit.Muted);
            int index = 0;
            foreach (Empire empire in empires)
            {
                Kingdom core = empire.CoreKingdom;
                relations.AddListRow(PageWidth, index++, null, empire.GetEmpireFullName(), EmpireDetail(empire),
                    () => OpenKingdom(core), WideKit.Hex(core?.getColor()?._color_text ?? Color.white), 120f);
            }
        }

        // 教派、地方教会没有教廷(一个天下一处圣地、一位教宗，见 ReligionSphere"教派与圣地")：给出号召力所在的本宗/正教与本教的中心
        private void DrawNoSee(AutoVertLayoutGroup page, Religion religion)
        {
            bool branch = ReligionSphere.IsBranch(religion);
            Religion root = branch ? ReligionSphere.Root(religion) : ReligionSphere.OrthodoxOf(ReligionSphere.SphereOf(religion));
            bool rooted = ReligionDisplay.Alive(root) && root != religion;
            page.AddPageHeader(PageWidth, ReligionDisplay.HierarchyName(religion), ReligionDisplay.HierarchyValue(religion));
            List<Empire> empires = EmpiresOf(religion);
            page.AddKpiRow(PageWidth,
                (LM.Get("papacy_authority"), rooted && PapacySystem.HasSee(root) ? $"{PapacySystem.Authority(root):0}" : "—",
                    WideKit.Orange),
                (LM.Get("religion_kpi_crowned"), $"{empires.Count(PapacySystem.IsCrowned)} / {empires.Count}", WideKit.Cyan),
                (LM.Get("religion_kpi_cities"), _cities.Count.ToString(), WideKit.Gold));

            var columns = page.BeginColumns(PageWidth);
            PersonView pope = rooted ? PapacySystem.PopePerson(root) : default;
            Kingdom papacy = rooted ? PapacySystem.Papacy(root) : null;
            City holy = ReligionSphere.HolySite(religion) ?? (rooted ? PapacySystem.HolyCity(root) : null);
            var see = columns.BeginColumnCard(ColumnWidth, LM.Get("religion_card_root_see"), WideKit.Gold,
                rooted ? root.name : LM.Get("label_none"));
            see.AddPersonRow(ColumnWidth, pope, rooted ? ReligionDisplay.HeadCaption(root, pope) : LM.Get("label_none"),
                pope.Exists ? pope.Name : LM.Get("label_none"));
            see.AddValueRow(ColumnWidth, 0, LM.Get("papacy_holy_city"), holy?.GetCityName() ?? LM.Get("label_none"), WideKit.Gold);
            see.AddValueRow(ColumnWidth, 1, rooted ? ReligionDisplay.HierarchyName(root) : LM.Get("religion_hierarchy_papacy"),
                papacy != null ? papacy.GetKingdomName() : LM.Get("papacy_see_lost"), papacy != null ? WideKit.Soft : WideKit.Red);

            City center = ReligionSphere.Center(religion);
            var own = columns.BeginColumnCard(ColumnWidth, religion.name, ReligionDisplay.Purple);
            int row = 0;
            own.AddValueRow(ColumnWidth, row++, LM.Get("religion_center_city"), center?.GetCityName() ?? LM.Get("label_none"));
            own.AddValueRow(ColumnWidth, row++, LM.Get("religion_holy_owner"), center?.kingdom?.GetKingdomName() ?? LM.Get("label_none"));
            if (branch)
                own.AddValueRow(ColumnWidth, row, LM.Get("religion_row_split_cause"), ReligionDisplay.SplitCause(religion), ReligionDisplay.Purple);
            string rootName = rooted ? root.name : LM.Get("label_none");
            own.AddParagraph(ColumnWidth, string.Format(LM.Get(branch ? "religion_branch_hint" : "religion_local_hint"), religion.name, rootName,
                    rooted ? ReligionDisplay.HeadTitle(root) : LM.Get("papacy_pope"), holy?.GetCityName() ?? LM.Get("label_none"),
                    center?.GetCityName() ?? LM.Get("label_none")),
                hex: WideKit.Muted);

            DrawEmpires(page, empires);
        }

        private static string SeeState(Religion religion)
        {
            var data = religion.GetOrCreate();
            if (data.Caesaropapist) return LM.Get("religion_state_caesaropapist");
            if (data.Schism) return LM.Get("papacy_state_schism");
            if (PapacySystem.IsCaptive(religion)) return LM.Get("papacy_state_captive");
            if (PapacySystem.Papacy(religion) == null) return LM.Get("papacy_see_lost");
            return LM.Get("papacy_state_free");
        }

        private static string EmpireDetail(Empire empire)
        {
            // 大分裂中先标奉哪位教宗(见 PapacySystem.Antipope)；有对立哈里发时末尾标奉哪位哈里发(见 IslamicSchismSystem)
            string obedience = ReligionDisplay.ObedienceTag(empire.CoreKingdom);
            string detail = EmpirePapalDetail(empire);
            if (obedience.Length > 0) detail = obedience + " · " + detail;
            string caliph = IslamicSchismSystem.ObedienceLabel(empire);
            return caliph.Length > 0 ? detail + " · " + caliph : detail;
        }

        private static string EmpirePapalDetail(Empire empire)
        {
            if (!PapacySystem.Applies(empire) && !PapacySystem.AppliesCaliphal(empire)) return LM.Get("religion_empire_na");
            var state = PapacySystem.State(empire);
            if (PapacySystem.IsExcommunicated(empire)) return LM.Get("papacy_crown_banned");
            string crown = LM.Get(PapacySystem.IsCrowned(empire)
                ? state.self_crowned ? "papacy_crown_self" : state.crowned_by_rival ? "papacy_crown_antipope" : "papacy_crown_pope"
                : HolyRomanSystem.Romzug(empire) == HolyRomanSystem.RomzugTravelling ? "religion_romzug" : "papacy_crown_none");
            if (!PapacySystem.Applies(empire)) return crown;
            return string.Format(LM.Get("religion_empire_detail"), crown, LM.Get("papacy_investiture_" + PapacySystem.Investiture(empire)),
                MoneyDisplay.Format(state.tithe_paid));
        }

        // 分布
        private void DrawDistribution(AutoVertLayoutGroup page)
        {
            Religion religion = _religion;
            page.AddPageHeader(PageWidth, LM.Get("religion_page_distribution"), string.Format(LM.Get("religion_state_cities"), _cities.Count));
            page.AddChipRow(PageWidth,
                (LM.Get("religion_filter_all"), _distributionFilter == 0, () => SetDistribution(0)),
                (LM.Get("religion_filter_state"), _distributionFilter == 1, () => SetDistribution(1)),
                (LM.Get("religion_filter_minority"), _distributionFilter == 2, () => SetDistribution(2)));
            int stateCities = _cities.Count(city => city.kingdom?.religion == religion);
            page.AddKpiRow(PageWidth,
                (LM.Get("religion_kpi_cities"), _cities.Count.ToString(), WideKit.Gold),
                (LM.Get("religion_kpi_state_cities"), stateCities.ToString(), WideKit.Cyan),
                (LM.Get("religion_kpi_minority_cities"), (_cities.Count - stateCities).ToString(), WideKit.Orange),
                (LM.Get("religion_kpi_share"), Share(), WideKit.Green));

            var holders = _cities.Where(city => city.kingdom != null)
                .Where(city => _distributionFilter == 0 || (_distributionFilter == 1) == (city.kingdom.religion == religion))
                .GroupBy(city => city.kingdom).OrderByDescending(group => group.Count()).ToList();
            var card = page.BeginCard(PageWidth, LM.Get("religion_card_holders"), WideKit.Gold, holders.Count.ToString());
            if (holders.Count == 0) card.AddParagraph(PageWidth, LM.Get("religion_holders_none"), hex: WideKit.Muted);
            int index = 0;
            foreach (IGrouping<Kingdom, City> group in holders.Take(MaxHolders))
            {
                Kingdom kingdom = group.Key;
                bool state = kingdom.religion == religion;
                string detail = state
                    ? string.Format(LM.Get("religion_holder_state"), group.Count())
                    : string.Format(LM.Get("religion_holder_minority"), group.Count(),
                        LM.Get("religion_policy_" + ReligiousTension.PolicyOf(kingdom)));
                card.AddListRow(PageWidth, index++, null, kingdom.GetKingdomName(), detail, () => OpenKingdom(kingdom),
                    state ? WideKit.Gold : WideKit.Red, 110f);
            }

            // 本教为国教的国家里的异教城
            var heterodox = _states.SelectMany(kingdom => kingdom.cities).Where(ReligiousTension.IsHeterodox).ToList();
            var tension = page.BeginCard(PageWidth, LM.Get("religion_card_heterodox"), WideKit.Gold, heterodox.Count.ToString());
            int row = 0;
            foreach (ReligiousTension.Policy policy in new[]
                         { ReligiousTension.Policy.Intolerant, ReligiousTension.Policy.PollTax, ReligiousTension.Policy.Tolerant })
            {
                int count = heterodox.Count(city => ReligiousTension.PolicyOf(city.kingdom) == policy);
                tension.AddValueRow(PageWidth, row++, LM.Get("religion_policy_" + policy),
                    string.Format(LM.Get("religion_heterodox_" + policy), count),
                    policy == ReligiousTension.Policy.Tolerant ? WideKit.Green : policy == ReligiousTension.Policy.PollTax ? WideKit.Orange : WideKit.Red);
            }
            int persecuted = heterodox.Count(city => ReligiousPersecution.StabilityLoss(city) > 0f);
            tension.AddValueRow(PageWidth, row, LM.Get("stability_persecution_detail"),
                string.Format(LM.Get("religion_heterodox_persecuted"), persecuted), persecuted > 0 ? WideKit.Red : WideKit.Soft);
        }

        private void SetDistribution(int filter)
        {
            _distributionFilter = filter;
            Refresh();
        }

        // 谱系
        private void DrawLineage(AutoVertLayoutGroup page)
        {
            Religion religion = _religion;
            Religion root = religion;
            for (int depth = 0; depth < 8 && ReligionDisplay.Parent(root) is Religion parent; depth++) root = parent;
            List<Religion> children = ReligionDisplay.Children(root);
            var absorbed = root.GetOrCreate().Absorbed ?? new List<ReligionExtension.ReligionEventData>();
            page.AddPageHeader(PageWidth, LM.Get("religion_page_lineage"),
                string.Format(LM.Get("religion_lineage_summary"), children.Count, absorbed.Count));

            var tree = page.BeginCard(PageWidth, LM.Get("religion_card_tree"), WideKit.Gold);
            int index = 0;
            AddTreeRow(tree, index++, root, "", religion);
            for (int i = 0; i < children.Count; i++)
            {
                Religion child = children[i];
                AddTreeRow(tree, index++, child, i == children.Count - 1 ? "└ " : "├ ", religion);
                foreach (Religion grandchild in ReligionDisplay.Children(child))
                    AddTreeRow(tree, index++, grandchild, "　└ ", religion);
            }

            // 宗教改革各支：改革者、发端之城与年份、传布到几城几国(见 PapacySystem.Reformation)
            if (ReligionFaith.IsPapal(root))
            {
                List<Religion> reforms = PapacySystem.Reformations(root);
                var reformCard = page.BeginCard(PageWidth, LM.Get("religion_card_reformation"), WideKit.Gold, reforms.Count.ToString());
                if (reforms.Count == 0) reformCard.AddParagraph(PageWidth, LM.Get("religion_reformation_none"), hex: WideKit.Muted);
                index = 0;
                foreach (Religion church in reforms.Take(MaxHolders))
                {
                    Religion target = church;
                    reformCard.AddListRow(PageWidth, index++, null, church.name, ReligionDisplay.ReformationDetail(church),
                        church == religion ? null : () => Open(target, Page.Lineage), church == religion ? WideKit.Gold : ReligionDisplay.TextHex(church),
                        110f);
                }
            }

            var merged = page.BeginCard(PageWidth, LM.Get("religion_card_absorbed"), WideKit.Gold, absorbed.Count.ToString());
            if (absorbed.Count == 0) merged.AddParagraph(PageWidth, LM.Get("religion_absorbed_none"), hex: WideKit.Muted);
            index = 0;
            foreach (var entry in Enumerable.Reverse(absorbed).Take(MaxHolders))
                merged.AddListRow(PageWidth, index++, null, entry.text,
                    string.Format(LM.Get("religion_absorbed_at"), HistoryDateFormatter.GetYear(entry.at)), null, WideKit.Soft);

            if (children.Count == 0) return;
            var relations = page.BeginCard(PageWidth, LM.Get("religion_card_branch_relations"), WideKit.Gold);
            index = 0;
            foreach (Religion child in children)
            {
                bool heretic = ReligionDisplay.Heretic(child, out string until);
                relations.AddValueRow(PageWidth, index++, child.name,
                    heretic ? string.Format(LM.Get("religion_branch_heretic"), until) : LM.Get("religion_branch_peace"),
                    heretic ? WideKit.Red : WideKit.Green);
            }
        }

        private void AddTreeRow(AutoVertLayoutGroup card, int index, Religion religion, string branch, Religion current)
        {
            var data = religion.GetOrCreate();
            int cities = religion.cities?.Count ?? 0;
            string detail = data.ParentReligionId >= 0
                ? string.Format(LM.Get("religion_tree_split"), ReligionDisplay.SplitCause(religion), HistoryDateFormatter.GetYear(data.SplitAt),
                    cities)
                : string.Format(LM.Get("religion_tree_native"), HistoryDateFormatter.GetYear(religion.data.created_time), cities);
            Religion target = religion;
            card.AddListRow(PageWidth, index, null, branch + religion.name, detail,
                religion == current ? null : () => Open(target, Page.Lineage), religion == current ? WideKit.Gold : ReligionDisplay.TextHex(religion),
                120f);
        }

        // 圣战与骑士团
        private void DrawHolyWar(AutoVertLayoutGroup page)
        {
            Religion religion = _religion;
            if (!ReligionFaith.WagesHolyWar(religion))
            {
                page.AddEmptyCard(PageWidth, LM.Get("religion_page_holywar"), LM.Get("religion_no_holywar_hint"));
                return;
            }
            var data = religion.GetOrCreate();
            War active = PapacySystem.ActiveCrusade(religion);
            List<KnightOrderData> orders = PapacySystem.Orders(religion).ToList();
            page.AddPageHeader(PageWidth, LM.Get("religion_page_holywar"), ReligionDisplay.HolyWarName(religion));
            page.AddKpiRow(PageWidth,
                (LM.Get("religion_kpi_crusades"), data.CrusadeCount.ToString(), WideKit.Gold),
                (LM.Get("religion_kpi_crusade_losses"), data.CrusadeLosses.ToString(), data.CrusadeLosses > 0 ? WideKit.Red : WideKit.Green),
                (LM.Get("religion_row_crusade"), active != null ? LM.Get("religion_yes") : LM.Get("religion_no"),
                    active != null ? WideKit.Red : WideKit.Soft),
                (LM.Get("papacy_orders_title"), orders.Count.ToString(), WideKit.Cyan));

            var war = page.BeginCard(PageWidth, LM.Get("religion_card_crusade"), WideKit.Red);
            if (active == null)
                war.AddParagraph(PageWidth, World.world.getCurWorldTime() < data.CrusadeCooldownUntil
                    ? string.Format(LM.Get("religion_crusade_cooldown"), HistoryDateFormatter.GetYear(data.CrusadeCooldownUntil))
                    : LM.Get("papacy_crusade_idle"), hex: WideKit.Muted);
            else
            {
                war.AddValueRow(PageWidth, 0, LM.Get("religion_row_crusade"), active.data.name, WideKit.Red);
                war.AddValueRow(PageWidth, 1, LM.Get("religion_crusade_sides"),
                    string.Format(LM.Get("religion_crusade_sides_value"), active.main_attacker?.GetKingdomName() ?? "—",
                        active._list_attackers.Count, active.main_defender?.GetKingdomName() ?? "—", active._list_defenders.Count));
            }

            var card = page.BeginCard(PageWidth, LM.Get("papacy_orders_title"), WideKit.Gold, orders.Count.ToString());
            if (orders.Count == 0) card.AddParagraph(PageWidth, LM.Get("papacy_orders_hint"), hex: WideKit.Muted);
            for (int i = 0; i < orders.Count; i++)
            {
                KnightOrderData order = orders[i];
                List<CorpsData> corps = PapacySystem.OrderCorps(order);
                card.AddListRow(PageWidth, i, null, order.name, string.Format(LM.Get("papacy_order_detail"),
                    PapacySystem.GrandMasterName(order),
                    PapacySystem.Host(order)?.GetKingdomName() ?? LM.Get("label_none"),
                    corps.Count, UIHelper.ShortCount(corps.Sum(item => item.strength)), MoneyDisplay.Format(order.treasury)), titleWidth: 110f);
            }
        }

        // 大事记
        private void DrawChronicle(AutoVertLayoutGroup page)
        {
            List<ReligionExtension.ReligionEventData> events = ReligionChronicle.Events(_religion);
            page.AddPageHeader(PageWidth, LM.Get("religion_page_chronicle"), string.Format(LM.Get("religion_chronicle_count"), events.Count));
            page.AddChipRow(PageWidth,
                (LM.Get("religion_filter_all"), _chronicleKind < 0, () => SetChronicle(-1)),
                (ReligionDisplay.KindName(ReligionChronicle.KindPapacy), _chronicleKind == ReligionChronicle.KindPapacy,
                    () => SetChronicle(ReligionChronicle.KindPapacy)),
                (ReligionDisplay.KindName(ReligionChronicle.KindHolyWar), _chronicleKind == ReligionChronicle.KindHolyWar,
                    () => SetChronicle(ReligionChronicle.KindHolyWar)),
                (ReligionDisplay.KindName(ReligionChronicle.KindSchism), _chronicleKind == ReligionChronicle.KindSchism,
                    () => SetChronicle(ReligionChronicle.KindSchism)),
                (ReligionDisplay.KindName(ReligionChronicle.KindConversion), _chronicleKind == ReligionChronicle.KindConversion,
                    () => SetChronicle(ReligionChronicle.KindConversion)),
                (ReligionDisplay.KindName(ReligionChronicle.KindSyncretism), _chronicleKind == ReligionChronicle.KindSyncretism,
                    () => SetChronicle(ReligionChronicle.KindSyncretism)));
            List<ReligionExtension.ReligionEventData> shown = Enumerable.Reverse(events)
                .Where(entry => _chronicleKind < 0 || entry.kind == _chronicleKind).Take(MaxEvents).ToList();
            var card = page.BeginCard(PageWidth, LM.Get("religion_card_chronicle"), WideKit.Gold, shown.Count.ToString());
            if (shown.Count == 0)
            {
                card.AddParagraph(PageWidth, LM.Get("religion_chronicle_none"), hex: WideKit.Muted);
                return;
            }
            int index = 0;
            foreach (ReligionExtension.ReligionEventData entry in shown)
                card.AddTimelineRow(PageWidth, index++, HistoryDateFormatter.GetYear(entry.at), entry.text, ReligionDisplay.KindHex(entry.kind),
                    dateWidth: 56f);
        }

        private void SetChronicle(int kind)
        {
            _chronicleKind = kind;
            Refresh();
        }

        private static void OpenKingdom(Kingdom kingdom)
        {
            if (kingdom?.data == null || kingdom.isRekt()) return;
            Empire empire = kingdom.GetEmpire();
            if (empire != null && empire.CoreKingdom != null && !empire.isRekt())
            {
                SelectedMetas.selected_kingdom = empire.CoreKingdom;
                GameLibrary.EmpireCraftMetaTypeLibrary.selected_empire = empire;
                ScrollWindow.showWindow(nameof(EmpireWindow));
                return;
            }
            KingdomOverviewWindow.Open(kingdom);
        }
    }
}
