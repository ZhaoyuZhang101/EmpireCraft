using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Windows;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Shell.Pages;

// 帝国的「总览」：概要一屏看完(疆域图、国力六项、眼下要紧的事、朝中要人、派系、国势)；
// 朝局(各派、议立、奏议、清议、分裂)与天下大势(周制)见 .Court.cs，民情与细目见 .Detail.cs，理念坐标见 .Ideology.cs
public sealed partial class EmpireSummaryPage
{
    public const int Brief = 0, Court = 1, People = 2, Detail = 3, Zhou = 4, Government = 5, Ideology = 6;

    // 去本窗口的哪一页、天平的哪一格；采纳属地制度要君主本人出面，由窗口去办
    private readonly Action _redraw, _adopt;
    private readonly Action<string> _open;
    private readonly Action<int> _scales;
    private Kingdom _realm;
    private Empire _empire;

    public int Tab { get; set; }

    public EmpireSummaryPage(Action redraw, Action<string> open, Action<int> scales, Action adopt)
    {
        _redraw = redraw;
        _open = open;
        _scales = scales;
        _adopt = adopt;
    }

    private bool Republic => RepublicSystem.IsRepublic(_empire);
    private bool Transmigrant => _realm.GetRegime()?.type == RegimeType.Transmigrant;

    private void Turn(int tab)
    {
        Tab = tab;
        _moving = false;
        _redraw();
    }

    private static List<War> Wars(Kingdom realm) => realm.getWars().Where(war => war?.data != null && war.isAlive() && !war.hasEnded())
        .OrderByDescending(war => war.getDeadAttackers() + war.getDeadDefenders()).ToList();

    private List<Kingdom> Members() => _empire.kingdoms_list.Where(PageBits.Alive).ToList();

    public void Draw(RealmShell shell, Kingdom realm)
    {
        if (_realm != realm) _moving = false;
        _realm = realm;
        _empire = realm.GetEmpire();
        bool zhou = ZhouEraSystem.Applies(_empire);
        if (Tab == Zhou && !zhou) Tab = Brief;
        var tabs = new List<(string text, bool on, UnityAction action)>();
        foreach ((string key, int tab) in new[] { ("brief", Brief), ("court", Court), ("people", People), ("ideology", Ideology), ("detail", Detail), ("government", Government) })
            tabs.Add((LM.Get("empire_overview_tab_" + key), Tab == tab, () => Turn(tab)));
        if (zhou) tabs.Add((LM.Get("zhou_title"), Tab == Zhou, () => Turn(Zhou)));
        List<War> wars = Wars(realm);
        // 共和国从本届共和立国算起(见 RegimeAgeingSystem)，以前算的是这个国家对象的年纪，改了几回朝也不归零
        int age = MonarchyLegitimacy.Applies(_empire) ? DynasticCycleSystem.GetAge(_empire) : Republic ? RegimeAgeingSystem.Age(_empire) : realm.getAge();
        string ageNote = string.Format(LM.Get("empire_age_note"), age);
        if (TallLayout.On && Tab is not (Court or People or Detail or Zhou or Government or Ideology))
        {
            DrawTall(shell.OpenTall(), tabs.ToArray(), wars, Republic || Transmigrant ? ageNote : _empire.GetYearNameWithTime());
            return;
        }
        Pane page = shell.OpenPage();
        string warNote = wars.Count > 0 ? string.Format(LM.Get("empire_rail_wars_value"), wars.Count) : LM.Get("empire_rail_peace");
        float top = RealmShell.Head(page, tabs.ToArray(),
            ("calendar", ageNote, ShellColors.Text, null),
            ("swords", warNote, wars.Count > 0 ? ShellColors.Red : ShellColors.Green, LM.Get("empire_rail_wars")));
        switch (Tab)
        {
            case Court: DrawCourtTab(page, top); break;
            case People: DrawPeopleTab(page, top); break;
            case Detail: DrawDetailTab(page, top); break;
            case Zhou: DrawZhouTab(page, top); break;
            case Government: DrawGovernmentTab(page, top); break;
            case Ideology: DrawIdeologyTab(page, top); break;
            default: DrawBrief(page, top, wars); break;
        }
        // 页首右边几个数的左边挂政制签(指着浮出三轴、元首、议席，点了去政制签)；最后画，浮出的那块才盖得住下面的卡
        DrawGovernmentChip(page, page.W - (31f + Pane.TextWidth(ageNote) + 2f) - (31f + Pane.TextWidth(warNote) + 2f) - 24f);
    }

    // ───────── 概要 ─────────
    private void DrawBrief(Pane page, float top, List<War> wars)
    {
        const float left = 546f, upper = 412f;
        float x = left + 8f, right = page.W - x, below = top + upper + 8f, lower = page.H - below;
        List<Kingdom> members = Members();
        if (_moving) DrawMove(page, 0f, top, left, upper);
        else DrawLand(page, top, left, upper, members);
        DrawPower(page, x, top, right, 244f, members);
        DrawUrgent(page, x, top + 252f, right, upper - 252f, wars);
        DrawKeyPeople(page.Card(0f, below, 270f, lower, LM.Get("realm_court"), "palace"));
        DrawFactionShares(page, 278f, below, 436f, lower);
        DrawState(page, 722f, below, page.W - 722f, lower);
    }

    private void DrawLand(Pane page, float top, float left, float upper, List<Kingdom> members)
    {
        const float bar = 34f;
        Pane land = page.Card(0f, top, left, upper, LM.Get("empire_rail_territory"), "title",
            string.Format(LM.Get("empire_cities_value"), members.Sum(kingdom => kingdom.countCities())));
        ShellMap.Realms(land, 0f, 0f, land.W, land.H - bar - 6f, "empire:" + _realm.id, new HashSet<Kingdom>(members), LM.Get("mini_map_zoom_hint"),
            kingdom => kingdom.GetKingdomFullName(), kingdom =>
            {
                if (kingdom != _realm && PageBits.Alive(kingdom)) KingdomOverviewWindow.Open(kingdom);
            });
        DrawCapitalBar(land, 0f, land.H - bar, land.W, bar);
    }

    // 六个主要的数；点了去哪一页(空 = 点不动)
    private (string icon, string name, string value, Color32 color, string more, Color32 moreColor, string page)[] Figures(List<Kingdom> members)
    {
        bool ledger = TreasurySystem.Enabled(_realm);
        long balance = ledger ? TreasurySystem.Report(_realm).operating_balance : 0L;
        return new (string icon, string name, string value, Color32 color, string more, Color32 moreColor, string page)[]
        {
            ("crown", LM.Get("kov_kpi_power"), UIHelper.ShortCount(_empire.GetNationalPower()), ShellColors.Gold, "", ShellColors.Muted, null),
            ("city", LM.Get("kov_kpi_cities"), members.Sum(kingdom => kingdom.countCities()).ToString(), ShellColors.Text, "", ShellColors.Muted, EmpireWindow.Members),
            ("people", LM.Get("kov_kpi_population"), UIHelper.ShortCount(_empire.CountPopulation()), ShellColors.Text, "", ShellColors.Muted, null),
            ("helmet", LM.Get("kov_kpi_army"), UIHelper.ShortCount(_empire.countWarriors()), ShellColors.Text, "", ShellColors.Muted, "empire_military"),
            ("cash_coins", LM.Get("label_national_treasury"), MoneyDisplay.Format(ledger ? _realm.GetTreasuryBalance() : _realm.GetMoney()), ShellColors.Text,
                ledger ? PageBits.Signed(balance) : "", balance < 0L ? ShellColors.Red : ShellColors.Green, "empire_finance"),
            ("wheat", LM.Get("granary"), UIHelper.ShortCount(GranarySystem.Stock(_realm)), ShellColors.Text, "", ShellColors.Muted, "empire_finance")
        };
    }

    private void DrawPower(Pane page, float x, float y, float width, float height, List<Kingdom> members)
    {
        double power = _empire.GetNationalPower();
        int rank = 1 + ModClass.EMPIRE_MANAGER.list.Count(other => other != null && other != _empire && !other.isRekt() && !other.IsArchived() &&
                                                                   other.GetNationalPower() > power);
        Pane card = page.Card(x, y, width, height, LM.Get("kov_kpi_power"), "staff", string.Format(LM.Get("empire_rank_value"), rank));
        var cells = Figures(members);
        float cell = (card.W - 6f) / 2f, tall = (card.H - 12f) / 3f;
        for (int i = 0; i < cells.Length; i++)
        {
            var item = cells[i];
            Pane box = card.Cell(i % 2 * (cell + 6f), i / 2 * (tall + 6f), cell, tall);
            box.Icon(item.icon, 10f, (tall - 28f) / 2f);
            box.Text(item.name, 46f, 5f, cell - 50f, 20f, ShellColors.Muted, 14f);
            float wide = Mathf.Min(cell - 50f, Pane.TextWidth(item.value, 18f) + 2f);
            box.Text(item.value, 46f, 25f, wide, 26f, item.color, 18f);
            if (item.more.Length > 0) box.Text(item.more, 46f + wide + 6f, 27f, cell - 56f - wide, 22f, item.moreColor, 14f);
            string to = item.page;
            if (to != null) box.Hit(0f, 0f, cell, tall, () => _open(to));
        }
    }

    // 眼下最要紧的事，按轻重排：大位空悬、分裂、交战、国库、奏议、储位、改革
    private IEnumerable<(string icon, string text, Color32 color, string go, UnityAction open)> Urgent(List<War> wars)
    {
        CourtState court = CourtSystem.Applies(_empire) ? CourtSystem.State(_empire) : null;
        if (court?.succession is { gave_up: false, stage: >= 0 })
            yield return ("crown", LM.Get("empire_urgent_succession"), ShellColors.Red, LM.Get("empire_overview_tab_court"), () => Turn(Court));
        if (SchismSystem.Active(_empire))
            yield return ("broken_chain", string.Format(LM.Get("empire_urgent_schism"), SchismSystem.KindLabel(_empire), SchismSystem.StageLabel(_empire)),
                ShellColors.Red, LM.Get("empire_members"), () => _open(EmpireWindow.Members));
        if (wars.Count > 0)
        {
            Kingdom foe = wars[0].isAttacker(_realm) ? wars[0].main_defender : wars[0].main_attacker;
            yield return ("swords", string.Format(LM.Get("empire_urgent_war"), foe?.GetKingdomName() ?? "?", wars.Count), ShellColors.Red,
                LM.Get("empire_military"), () => _open("empire_military"));
        }
        if (TreasurySystem.Enabled(_realm))
        {
            if (_realm.GetTreasuryBalance() <= 0L)
                yield return ("cash_coins", LM.Get("empire_urgent_broke"), ShellColors.Red, LM.Get("empire_page_treasury"), () => _open("empire_finance"));
            else if (TreasurySystem.Report(_realm).operating_balance < 0L)
                yield return ("cash_coins", LM.Get("empire_urgent_deficit"), ShellColors.Orange, LM.Get("empire_page_treasury"), () => _open("empire_finance"));
        }
        if (court?.memorial != null && !string.IsNullOrEmpty(court.memorial.claim))
            yield return ("list", string.Format(LM.Get("empire_urgent_memorial"), CourtSystem.IssueName(court.memorial.claim, _empire)), ShellColors.Gold,
                LM.Get("empire_scales"), () => _scales(1));
        if (!Republic && _realm.GetRegime()?.type is not (RegimeType.Transmigrant or RegimeType.ClassicalRepublic) && _empire.HasEmperorPerson() &&
            !_realm.GetHeirPerson().Exists)
            yield return ("phoenix", LM.Get("empire_urgent_heir"), ShellColors.Orange, LM.Get("annals_title"), () => _open("past_emperors"));
        InstitutionReformState reform = _empire.data.institution_state?.active_reform;
        if (reform != null)
            yield return ("bamboo", string.Format(LM.Get("empire_reform_chip"), InstitutionSystem.ReformName(_empire, reform), reform.progress.ToString("0.0")),
                ShellColors.Cyan, LM.Get("empire_page_institutions"), () => InstitutionWindow.Open(_empire));
    }

    private void DrawUrgent(Pane page, float x, float y, float width, float height, List<War> wars)
    {
        List<(string icon, string text, Color32 color, string go, UnityAction open)> urgent = Urgent(wars).ToList();
        Pane card = page.Card(x, y, width, height, LM.Get("empire_urgent_title"), "heat_flag", urgent.Count > 0 ? urgent.Count.ToString() : null);
        if (urgent.Count == 0)
        {
            card.Text(LM.Get("empire_urgent_none"), 0f, 0f, card.W, card.H, ShellColors.Muted, 16f, TextAnchor.MiddleCenter);
            return;
        }
        Pane list = card.Scroll(0f, 0f, card.W, card.H, urgent.Count * 39f - 5f);
        for (int i = 0; i < urgent.Count; i++)
        {
            var item = urgent[i];
            Pane line = list.Cell(0f, i * 39f, list.W, 34f);
            float go = Pane.TextWidth(item.go + " ›") + 4f;
            line.Icon(item.icon, 9f, 3f);
            line.Text(item.text, 44f, 0f, line.W - 60f - go, 34f, item.color);
            line.Text(item.go + " ›", line.W - go - 8f, 0f, go, 34f, ShellColors.Muted, 16f, TextAnchor.MiddleRight);
            line.Hit(0f, 0f, line.W, 34f, item.open);
        }
    }

    // ───────── 朝中要人 ─────────
    // 元首怎么称呼：共和国照元首头衔，日本称天皇，其余皇帝、女皇
    public static string HeadTitle(Empire empire, Kingdom realm)
    {
        if (RepublicSystem.IsRepublic(empire)) return RepublicSystem.GetHeadOfStateTitle(empire);
        // 剧本定下的君主职位(英国国王、伊朗沙阿)
        if (RepublicSystem.CustomHeadTitle(empire) is string custom) return custom;
        if (realm.GetRegime()?.type is RegimeType.ClassicalRepublic or RegimeType.Transmigrant) return LM.Get(DynastyNaming.RankKey(realm.GetRegime().type, 0, realm));
        // 日本一系的君主称天皇
        if (InstitutionSystem.GetCultureLine(CultureService.GetRealmCulture(realm)) == "Japan") return LM.Get("bakufu_emperor");
        return LM.Get(empire.EmperorPerson is { Exists: true, Male: false } ? "actor_emperor_G" : "actor_emperor_B");
    }

    // 元首与身边要人(共和国是反对党领袖；君主国是储君、权臣或议会总理、皇后)；空缺的不列，元首与储君除外(empty 是空缺时写什么)
    private List<(PersonView person, string role, string status, string icon, string empty)> KeyPeople()
    {
        var people = new List<(PersonView person, string role, string status, string icon, string empty)>();
        void Add(PersonView person, string role, string icon, string status = null, string empty = null)
        {
            if (person.Alive || empty != null) people.Add((person, role, status, icon, empty));
        }
        RegimeType regime = _realm.GetRegime()?.type ?? RegimeType.Feudalism;
        string culture = CultureService.GetRealmCulture(_realm);
        string ruler = HeadTitle(_empire, _realm);
        // 藩国：最上面先写所奉的天子和他的朝廷(用户 2026-12-24 "他的宗主国应该放到王国主界面的还有天子")
        if (VassalCourt.LordOf(_realm) is { } suzerain && suzerain != _empire)
        {
            string title = HeadTitle(suzerain, suzerain.CoreKingdom);
            Add(suzerain.EmperorPerson, title == LM.Get("actor_emperor_B") ? LM.Get("actor_emperor") : title, "imperial_seal", suzerain.GetEmpireFullName());
        }
        // 幕府、摄关：征夷大将军、关白掌实权排在最上，天皇在他下面
        Actor shogun = !Republic && !Transmigrant && MilitaryRegency.UnderTenno(_empire) ? MilitaryRegency.Regent(_empire) : null;
        if (shogun != null) Add(PersonView.Of(shogun), LM.Get(MilitaryRegency.TitleKey(_empire)), "sword");
        Add(_empire.EmperorPerson, ruler, "crown", _empire.data.is_been_controlled
            // 天皇主祭祀，不问政事(见 JapanCourt)
            ? LM.Get(JapanCourt.IsCourt(_empire) ? "tenno_rites_status" : "powerful_minister_status_puppet") : null, LM.Get("label_none"));
        if (Republic)
        {
            // 一党领导、统一战线、民主集中制没有反对党(其他党派参加政治协商)
            if (!RepublicSystem.IsOneParty(_empire) && !PartyBanSystem.UsesDemocraticCentralism(_empire))
                Add(PersonView.Of(RepublicSystem.GetOppositionLeader(_empire)), LM.Get("republic_opposition_leader"), "party_affairs");
            return people;
        }
        // 穿越政体没有储君、权臣、后宫
        if (Transmigrant) return people;
        Add(_realm.GetHeirPerson(), LM.Get("empire_heir"), "phoenix", EasternPalace.Regent(_empire).Alive ? L("court_decider_heir") : null, LM.Get("empire_heir_unset"));
        if (ParliamentSystem.HasParliament(_empire))
        {
            // 议会存续期间，权臣的位置由议会选出的总理大臣占据
            ParliamentView parliament = ParliamentSystem.GetView(_empire);
            string status = parliament.PrimeMinisterPerson.Exists && !string.IsNullOrWhiteSpace(parliament.GovernmentType)
                ? string.Format(LM.Get("prime_minister_status"), LM.Get($"parliament_government_{parliament.GovernmentType}"), parliament.GovernmentSeats,
                    parliament.TotalSeats)
                : null;
            Add(parliament.PrimeMinisterPerson, LM.Get("prime_minister_title"), "diet", status);
        }
        else if (shogun == null)
        {
            // 太后、后宫干政(女子掌权)、权臣；按人物视图认，转成了虚拟族人的照族谱显示
            PersonView minister = _empire.GetPowerfulMinisterPerson();
            string role = _empire.data.powerful_minister_is_empress_dowager && VassalCourt.IsCourt(_empire) ? KingWording.Dowager(_realm)
                : LM.Get(_empire.data.powerful_minister_is_empress_dowager ? "empress_dowager_title"
                : minister.Alive && minister.Sex == ActorSex.Female ? "harem_power_title"
                : MilitaryRegency.Active(_empire)
                    ? DynastyNaming.CultureVariant(MilitaryRegency.TitleKey(_empire), culture) ?? MilitaryRegency.TitleKey(_empire)
                    : "powerful_minister_title");
            Add(minister, role, "hu", _empire.GetPowerfulMinisterStatusText()?.Replace("\n", " · "));
        }
        // 皇帝的配偶按人认：有实体的照实体的伴侣；没有实体的皇帝照族谱记的正配
        PersonView reigning = _empire.EmperorPerson;
        PersonView consort = PersonView.Of(reigning.Body?.lover);
        if (reigning.Body == null && reigning.Identity is { } self && self.hasLover() &&
            EmpireCraft.Scripts.System.SpecificClanManager.getPerson(self.lover.identity) is { is_alive: true } spouse)
            consort = PersonView.Of(spouse);
        Add(consort, !consort.Male && VassalCourt.IsCourt(_empire) ? KingWording.Consort(_realm)
            : LM.Get(consort.Exists && consort.Male ? "empire_lover_B" : "empire_lover_G"), "houses");
        return people;
    }

    private void DrawKeyPeople(Pane card)
    {
        List<(PersonView person, string role, string status, string icon, string empty)> people = KeyPeople();
        float tall = (card.H - 8f) / 3f;
        Pane list = card.Scroll(0f, 0f, card.W, card.H, people.Count * (tall + 4f) - 4f);
        for (int i = 0; i < people.Count; i++)
        {
            var item = people[i];
            Pane box = list.Cell(0f, i * (tall + 4f), list.W, tall);
            float size = Mathf.Min(52f, tall - 12f), x = size + 18f, wide = list.W - x - 40f;
            bool here = item.person.Alive;
            box.Text(item.role, x, 5f, wide, 20f, ShellColors.Gold, 15f);
            box.Text(here ? item.person.Name : item.empty, x, 24f, wide, 20f, here ? ShellColors.Text : ShellColors.Orange);
            string note = !here ? "" : !string.IsNullOrWhiteSpace(item.status) ? item.status
                : string.Join(" · ", new[] { ShellPeople.Peerage(item.person), string.Format(LM.Get("realm_age"), item.person.Age) }.Where(part => !string.IsNullOrWhiteSpace(part)));
            box.Text(note, x, 43f, wide + 4f, 18f, string.IsNullOrWhiteSpace(item.status) ? ShellColors.Muted : ShellColors.Orange, 13f);
            box.Icon(item.icon, list.W - 36f, (tall - 28f) / 2f);
            PersonView who = item.person;
            if (here) box.Hit(0f, 0f, list.W, tall, () => ShellPeople.Open(who), who.Name, ShellPeople.Rank(who));
            box.Avatar(who, 8f, (tall - size) / 2f, size);
        }
    }

    // ───────── 派系、国势 ─────────
    private void DrawFactionShares(Pane page, float x, float y, float width, float height)
    {
        List<(FixedFaction faction, int share)> factions = FactionShares();
        bool parties = factions.Any(item => item.faction.IsParty);
        Pane card = page.Card(x, y, width, height, LM.Get(parties ? "empire_party_landscape" : "empire_faction_landscape"), "diet", LM.Get("empire_overview_tab_court") + " ›");
        page.Hit(x, y, width, 40f, () => Turn(Court));
        factions = factions.Where(item => item.share > 0).OrderByDescending(item => item.share).ToList();
        if (factions.Count == 0)
        {
            card.Empty("diet", LM.Get("faction_group_empty"));
            return;
        }
        float total = Mathf.Max(1f, factions.Sum(item => item.share));
        float side = card.Pie(factions.Select(item => ((float)item.share, ShellArt.ColorOf(item.faction), ShellArt.Emblem(item.faction, _realm))).ToList(), 0f,
            (card.H - 172f) / 2f, 40);
        const float row = 34f;
        Pane list = card.Scroll(side + 12f, 0f, card.W - side - 12f, card.H, factions.Count * row);
        float start = Mathf.Max(0f, (card.H - factions.Count * row) / 2f);
        for (int i = 0; i < factions.Count; i++)
        {
            FixedFaction faction = factions[i].faction;
            float at = start + i * row;
            list.Fill(0f, at + 2f, 3f, row - 4f, ShellArt.ColorOf(faction));
            list.Picture(ShellArt.Emblem(faction, _realm), 9f, at + 3f, 28f, 28f);
            list.Text(faction.Name, 43f, at, list.W - 100f, row);
            list.Text($"{factions[i].share / total:P0}", list.W - 54f, at, 52f, row, ShellColors.Text, 16f, TextAnchor.MiddleRight);
            list.Hit(0f, at, list.W, row, () => UIHelper.OpenFactionDetail(faction, _realm));
        }
    }

    // 国势的各条读数；次序固定：正统、民族情绪、苛政，第四条(有的话)是王朝积弊或独裁度
    private List<(string icon, string label, float value, bool risk, string shown)> Readings()
    {
        var rows = new List<(string icon, string label, float value, bool risk, string shown)>
        {
            ("imperial_seal", LM.Get(_empire.LegitimacyLabelKey), _empire.Legitimacy, false, null),
            ("heat_flag", LM.Get("national_sentiment"), NationalSentimentSystem.GetEmpire(_empire), true, null),
            ("sentencing", LM.Get("label_harsh_rule"), HarshRuleSystem.GetBurden(_empire), true, null)
        };
        if (MonarchyLegitimacy.Applies(_empire)) rows.Add(("broken_chain", LM.Get("label_dynastic_strain"), DynasticCycleSystem.GetPressure(_empire), true, null));
        else if (Republic) rows.Add(("governance", LM.Get("empire_rail_autocracy"), PartyBanSystem.GetAutocracy(_empire), true, null));
        rows.Add(("chain", LM.Get("empire_rail_corruption"), (float)CorruptionSystem.GetRate(_empire) * 100f, true, null));
        int warriors = _empire.countWarriors();
        rows.Add(("helmet", LM.Get("empire_rail_warriors"), warriors * 100f / Mathf.Max(1, _empire.countWarriorsMax()), false, UIHelper.ShortCount(warriors)));
        return rows;
    }

    // 正统(现代是宪政合法性)：滑条拖到几就是几，两头加减一点，点数字直接填；悬停看各项来源(见 LegitimacyEdit)
    private void DrawLegitimacy(Pane card, float y, string icon, string label)
    {
        int now = _empire.Legitimacy;
        List<(string key, int value)> sources = ModernLegitimacy.Applies(_empire) ? ModernLegitimacy.Breakdown(_empire)
            : MonarchyLegitimacy.Applies(_empire) ? MonarchyLegitimacy.Breakdown(_empire) : new List<(string key, int value)>();
        string tip = string.Join("\n", sources.Select(item => LM.Get(item.key) + " " + (item.value > 0 ? "+" : "") + item.value));
        void Set(double value)
        {
            LegitimacyEdit.Set(_empire, Mathf.RoundToInt(Mathf.Clamp((float)value, 0f, 100f)));
            _redraw();
        }
        const float value = 56f;
        card.Icon(icon, 0f, y);
        card.Hit(0f, y, 30f, 28f, null, label, tip);
        card.Square(34f, y + 1f, "−", now > 0 ? () => Set(now - 1) : null);
        float left = 66f, right = card.W - value - 32f;
        PixelLabel shown = card.Text(now.ToString(), card.W - value, y, value - 24f, 28f, ShellColors.Gold, 16f, TextAnchor.MiddleRight);
        Components.DragBar.Place(card, left, y + 1f, right - left - 6f, now / 100f, at => shown.Text = Mathf.RoundToInt(at * 100f).ToString(), at => Set(at * 100f));
        card.Square(right, y + 1f, "+", now < 100 ? () => Set(now + 1) : null);
        card.NumberPen(card.W - value, y, value, 28f, now.ToString(), Set, label, tip);
    }

    private void DrawState(Pane page, float x, float y, float width, float height)
    {
        Pane card = page.Card(x, y, width, height, LM.Get("empire_rail_state"), "tablet", null);
        var rows = Readings();
        float step = card.H / rows.Count;
        for (int i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            if (i == 0)
            {
                DrawLegitimacy(card, (step - 28f) / 2f, row.icon, row.label);
                continue;
            }
            float worry = row.risk ? row.value : 100f - row.value;
            card.Meter(0f, i * step + (step - 28f) / 2f, card.W, row.icon, row.label, row.value / 100f,
                row.shown != null ? ShellColors.Gold : PageBits.WorryBar(worry), row.shown ?? $"{row.value:0}", 64f, 50f);
        }
    }
}
