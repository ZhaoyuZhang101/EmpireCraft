using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.GeneralSystems.Decisions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.UI.Components;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Shell.Pages;

// 总览的「民情」(积弊、草原形势、阶层归附)与「细目」(各项读数、复合帝国的文化特点)
public sealed partial class EmpireSummaryPage
{
    private static readonly int[] ClassTones = { 0x8A6238, 0x3D5590, 0x9C3328, 0xC07038, 0x4C7A55, 0x6D4A7C, 0x626A74, 0x8A7434, 0x4A7F86, 0xB08A3E };

    private static readonly Dictionary<string, string> MaladyIcons = new()
    {
        ["graft"] = "money_bag", ["annexation"] = "farmland", ["bloat"] = "hu", ["military"] = "helmet", ["factionalism"] = "party_affairs", ["levies"] = "ingots"
    };

    private void DrawPeopleTab(Pane page, float top)
    {
        float height = page.H - top;
        var side = new PageBits.Stack();
        AddMalady(side);
        AddSteppe(side);
        float left = side.Count > 0 ? 500f : page.W;
        DrawClasses(page.Card(0f, top, left, height, LM.Get("empire_class_alignment"), "people", LM.Get("empire_class_alignment_hint")));
        side.Draw(page, left + 8f, top, page.W - left - 8f, height, "empire_people_side");
    }

    // ───────── 阶层 ─────────
    private void DrawClasses(Pane card)
    {
        List<FixedFaction> factions = Factions().Where(faction => !faction.Ban).ToList();
        Dictionary<SocialClass, float> shares = InstitutionSystem.BuildClassShares(_empire);
        // 占比四舍五入后为 0% 的阶层不显示
        List<SocialClass> classes = Enum.GetValues(typeof(SocialClass)).Cast<SocialClass>()
            .Where(kind => shares.TryGetValue(kind, out float share) && share * 100f >= 0.5f).OrderByDescending(kind => shares[kind]).ToList();
        if (classes.Count == 0)
        {
            card.Empty("people", LM.Get("faction_group_empty"));
            return;
        }
        Color32 Tone(int i) => ShellColors.Hex(ClassTones[i % ClassTones.Length]);
        float side = card.Pie(classes.Select((kind, i) => (shares[kind], Tone(i), (Sprite)null)).ToList(), (card.W - 212f) / 2f, 0f, 50, 22, ShellArt.Icon("people"));
        const float row = 46f;
        float top = side + 10f;
        Pane list = card.Scroll(0f, top, card.W, card.H - top, classes.Count * row, "empire_classes");
        for (int i = 0; i < classes.Count; i++)
        {
            SocialClass kind = classes[i];
            FixedFaction preferred = factions.OrderByDescending(faction => faction.ClassSupport.TryGetValue(kind, out float support) ? support : 0f).FirstOrDefault();
            float allegiance = preferred != null && preferred.ClassSupport.TryGetValue(kind, out float value) ? value : 0f;
            Pane line = list.Cell(0f, i * row, list.W, row - 5f);
            line.Fill(2f, 2f, 4f, row - 9f, Tone(i));
            line.Text(kind.ToTranslate(), 14f, 0f, 110f, row - 5f);
            line.Text($"{shares[kind]:P0}", 126f, 0f, 50f, row - 5f, ShellColors.Gold, 16f, TextAnchor.MiddleRight);
            if (preferred == null || allegiance <= 0f)
            {
                line.Text(LM.Get("empire_class_unaligned"), 192f, 0f, line.W - 200f, row - 5f, ShellColors.Muted, 15f);
                continue;
            }
            line.Picture(ShellArt.Emblem(preferred, _realm), 190f, 6f, 28f, 28f);
            line.Text(preferred.Name, 224f, 0f, 90f, row - 5f, ShellColors.Text, 15f);
            line.Bar(320f, 15f, Mathf.Max(20f, line.W - 320f - 56f), 10f, (allegiance / 100f, allegiance >= 50f ? ShellColors.For : ShellColors.Neutral));
            line.Text($"{allegiance:0}%", line.W - 52f, 0f, 46f, row - 5f, ShellColors.Text, 15f, TextAnchor.MiddleRight);
            line.Hit(186f, 0f, line.W - 186f, row - 5f, () => UIHelper.OpenFactionDetail(preferred, _realm), preferred.Name,
                string.Join("\n", factions.Select(faction => (faction, support: faction.ClassSupport.TryGetValue(kind, out float support) ? support : 0f))
                    .Where(item => item.support >= 0.5f).OrderByDescending(item => item.support).Select(item => $"{item.faction.Name}  {item.support:0}%")));
        }
    }

    // ───────── 朝政积弊 ─────────
    private void AddMalady(PageBits.Stack side)
    {
        if (!MaladySystem.Applies(_empire)) return;
        const float row = 34f;
        float imbalance = FactionBalanceSystem.Imbalance(_empire);
        bool skewed = imbalance >= 5f;
        side.Add(56f + row + 40f + MaladySystem.All.Length * row + (skewed ? row : 0f), (pane, y, width, height) =>
        {
            float average = MaladySystem.Average(_empire), strain = DynasticCycleSystem.GetPressure(_empire);
            Pane card = pane.Card(0f, y, width, height, LM.Get("malady_title"), "broken_chain", string.Format(LM.Get("malady_header"), average.ToString("0")));
            float at = 0f;
            void Row(string icon, string label, float value, string tip)
            {
                card.Meter(0f, at, card.W, icon, label, value / 100f, PageBits.WorryBar(value), $"{value:0}", 76f, 36f, tip);
                at += row;
            }
            Row("ding", LM.Get("label_dynastic_strain"), strain, LM.Get("malady_strain_note"));
            void Set(float value)
            {
                DynasticCycleSystem.SetPressure(_empire, value);
                _redraw();
            }
            float wide = (card.W - 18f) / 4f;
            card.Button(LM.Get("malady_strain_zero"), 0f, at, wide, 30f, () => Set(0f), true, strain > 0f, null, null, 14f);
            card.Button(LM.Get("malady_strain_down"), wide + 6f, at, wide, 30f, () => Set(strain - 10f), true, strain > 0f, null, null, 14f);
            card.Button(LM.Get("malady_strain_up"), 2f * (wide + 6f), at, wide, 30f, () => Set(strain + 10f), true, strain < 100f, null, null, 14f);
            card.Button(LM.Get("malady_strain_full"), 3f * (wide + 6f), at, wide, 30f, () => Set(100f), true, strain < 100f, null, null, 14f);
            at += 40f;
            foreach (string key in MaladySystem.All)
                Row(MaladyIcons.TryGetValue(key, out string icon) ? icon : "chain", LM.Get("malady_" + key), MaladySystem.Get(_empire, key), MaladySystem.EffectText(_empire, key));
            if (!skewed) return;
            // 派系失衡：哪一派独大、走向哪种乱局(见 FactionBalanceSystem)
            FixedFaction dominant = FactionBalanceSystem.Dominant(_empire);
            FactionBalanceSystem.Direction direction = FactionBalanceSystem.Current(_empire);
            Row("sentencing", LM.Get("faction_imbalance_title"), imbalance, direction == FactionBalanceSystem.Direction.None || dominant == null
                ? LM.Get("faction_imbalance_rising")
                : string.Format(LM.Get("faction_imbalance_detail"), dominant.Name, FactionBalanceSystem.DirectionName(direction)));
        });
    }

    // ───────── 草原形势 ─────────
    // 游牧汗国：纪元、草原压力的构成、依附来的兀鲁思
    private void AddSteppe(PageBits.Stack side)
    {
        if (!NomadRaidSystem.IsNomad(_realm)) return;
        SteppeState state = NomadRaidSystem.State(_realm);
        bool assessed = state.pressure_at >= 0d;
        WorldAgeAsset age = World.world_era;
        side.Add(56f + 34f + (assessed ? 30f : 0f) + 60f + (age != null ? 30f : 0f), (pane, y, width, height) =>
        {
            float pressure = assessed ? state.pressure : 0f;
            Pane card = pane.Card(0f, y, width, height, LM.Get("steppe_card_title"), "farmland", null);
            pane.Hit(0f, y, width, 40f, null, LM.Get("steppe_row_rule"), LM.Get("steppe_rule_value"));
            string effect = !assessed ? "steppe_parts_pending" : pressure >= SteppeRules.RaidThreshold ? "steppe_effect_raid"
                : pressure >= SteppeRules.AttachPressure ? "steppe_effect_attach" : "steppe_effect_calm";
            Color32 tone = pressure >= SteppeRules.RaidThreshold ? ShellColors.Against : pressure >= SteppeRules.AttachPressure ? ShellColors.Hex(0xC07038) : ShellColors.For;
            card.Meter(0f, 0f, card.W, "heat_flag", string.Format(LM.Get("steppe_card_header"), "").TrimEnd(), pressure / 100f, tone, assessed ? $"{pressure:0}" : "—", 76f, 36f, LM.Get(effect));
            float at = 34f;
            if (assessed)
            {
                var parts = new (string icon, float value)[] { ("calendar", state.era), ("wheat", state.herd), ("cash_coins", state.treasury), ("market", state.market) };
                float part = card.W / parts.Length;
                for (int i = 0; i < parts.Length; i++) card.IconText(parts[i].icon, $"{parts[i].value:0}", i * part, at, ShellColors.Text, 15f, part - 36f);
                card.Hit(0f, at, card.W, 28f, null, LM.Get("steppe_row_parts"), string.Format(LM.Get("steppe_parts_value"), state.era.ToString("0"), state.herd.ToString("0"),
                    state.treasury.ToString("0"), state.market.ToString("0")));
                at += 30f;
            }
            if (age != null)
            {
                string key = age.flag_winter ? "steppe_era_winter" : !age.flag_crops_grow ? "steppe_era_dark" : "steppe_era_calm";
                card.IconText("sun", string.Format(LM.Get(key), LocalizedTextManager.getText(age.getLocaleID())), 0f, at,
                    SteppeRules.HardEra(age.flag_winter, age.flag_crops_grow) ? ShellColors.Cyan : ShellColors.Text, 14f, card.W - 34f);
                at += 30f;
            }
            int attached = SteppeOrderSystem.AttachedCount(_empire);
            card.Line(0f, at, card.W, "banners", LM.Get("steppe_row_uluses"), attached > 0 ? attached.ToString() : LM.Get("label_none"), null, LM.Get("steppe_rule_value"));
            card.IconText("seal", LM.Get(effect), 0f, at + 30f, ShellColors.Muted, 14f, card.W - 34f);
        });
    }

    // ───────── 细目 ─────────
    private void DrawDetailTab(Pane page, float top)
    {
        float height = page.H - top;
        CompositeEmpireService.AdoptionStatus adoption = CompositeEmpireService.IsComposite(_empire) ? null : CompositeEmpireService.GetAdoptionStatus(_empire);
        // 只有游牧统治传统、或治下有比本族先进的被征服文化的帝国才走得上复合帝国这条路，其余不显示
        bool composite = CompositeEmpireService.IsComposite(_empire), shown = composite || adoption?.Applicable == true;
        float left = shown ? 640f : page.W;
        const float flags = 170f;
        Pane card = page.Card(0f, top, left, height, LM.Get("empire_rail_state"), "list");
        // 国旗与圆徽(按帝国中央，见 KingdomFlagSystem)
        card.Picture(KingdomFlagSystem.FlagPicture(_realm), 0f, 0f, flags, flags * 86f / 120f);
        card.Hit(0f, 0f, flags, flags * 86f / 120f, null, LM.Get("nation_wiki_flag"));
        card.Picture(KingdomFlagSystem.BadgePicture(_realm), 20f, flags * 86f / 120f + 14f, 130f, 130f);
        card.Hit(20f, flags * 86f / 120f + 14f, 130f, 130f, null, LM.Get("nation_wiki_badge"));
        Pane body = card.Sub(flags + 16f, 0f, card.W - flags - 16f, card.H);
        body.Facts(Facts(), "empire_detail", shown ? 1 : 2);
        if (composite) DrawComposite(page.Card(left + 8f, top, page.W - left - 8f, height, LM.Get("composite_empire_identity_title"), "edification",
            CompositeEmpireService.GetStageName(_empire), true));
        else if (shown) DrawAdoption(page.Card(left + 8f, top, page.W - left - 8f, height, LM.Get("composite_empire_identity_title"), "edification",
            LM.Get("composite_empire_stage_None")), adoption);
    }

    private List<(string icon, string label, string value, Color32 color, string tip)> Facts()
    {
        var facts = new List<(string icon, string label, string value, Color32 color, string tip)>();
        void Add(string icon, string label, string value, Color32? color = null, string tip = null) => facts.Add((icon, label, value, color ?? ShellColors.Text, tip));
        if (Republic)
        {
            FixedFaction governing = ParliamentSystem.GetGoverningFaction(_empire) ?? _realm.GetRegime()?.GetDominateFaction();
            Add("party_affairs", LM.Get("republic_ruling_party"), governing?.Name ?? LM.Get("label_none"), ShellColors.Purple);
        }
        else if (Transmigrant)
            Add("diet", LM.Get("transmigrant_senate_window"), string.Format(LM.Get("transmigrant_senate_chip_seats"), TransmigrantSystem.Of(_realm)?.seats.Count ?? 0), ShellColors.Cyan);
        else Add("gentry", LM.Get(DynastyNaming.Term(_empire, "empire_clan")), JapanCourt.HouseText(_empire) ?? _empire.EmpireSpecificClan?.name ?? LM.Get("label_none"), ShellColors.Gold);
        // 武家执政：征夷大将军、苏丹(见 MilitaryRegency)
        if (MilitaryRegency.Regent(_empire) is Actor regent)
            Add("sword", LM.Get(DynastyNaming.CultureVariant(MilitaryRegency.TitleKey(_empire), CultureService.GetRealmCulture(_realm)) ?? MilitaryRegency.TitleKey(_empire)),
                regent.getName(), ShellColors.Gold);
        Add("people", LM.Get("i_population"), $"{UIHelper.ShortCount(_empire.CountPopulation())}/{UIHelper.ShortCount(_empire.countMaxPopulation())}");
        // 战国：连同离开帝国的诸侯的天下城与人口
        if (ZhouEraSystem.DetachedVassals(_empire).Count > 0)
            Add("title", LM.Get("zhou_sphere_rail"), string.Format(LM.Get("zhou_sphere_rail_value"), ZhouEraSystem.SphereCities(_empire),
                UIHelper.ShortCount(ZhouEraSystem.SpherePopulation(_empire))), ShellColors.Gold);
        Add("crown", LM.Get("national_power"), UIHelper.ShortCount(_empire.GetNationalPower()));
        Add("calendar", LM.Get("i_age"), _realm.getAge().ToString());
        Add("calligraphy", LM.Get("official_students_num"), string.Join(" / ", new[] { "jingshi", "gongshi", "juren" }.Select(trait => _empire.GetMembersWithTrait(trait).Count)));
        float sentiment = NationalSentimentSystem.GetEmpire(_empire);
        Add("heat_flag", LM.Get("national_sentiment"), $"{sentiment:0}%", PageBits.Worry(sentiment));
        Add("imperial_seal", LM.Get(_empire.LegitimacyLabelKey), _empire.Legitimacy.ToString(), ShellColors.Gold);
        // 分裂进程紧跟正统
        if (SchismSystem.Active(_empire))
            Add("broken_chain", LM.Get("schism_rail"), $"{SchismSystem.KindLabel(_empire)}·{SchismSystem.StageLabel(_empire)}",
                SchismSystem.StageOf(_empire) >= SchismSystem.Breakaway ? ShellColors.Red : ShellColors.Orange);
        float corruption = (float)CorruptionSystem.GetRate(_empire) * 100f;
        Add("chain", LM.Get("empire_rail_corruption"), $"{corruption:0}%", PageBits.Worry(corruption));
        List<Kingdom> members = Members();
        Add("city", LM.Get("empire_rail_territory"), string.Format(LM.Get("empire_rail_territory_value"), members.Sum(kingdom => kingdom.cities?.Count ?? 0), members.Count));
        string capital = _realm.capital?.GetCityName();
        if (!string.IsNullOrWhiteSpace(capital)) Add("palace", LM.Get("empire_rail_capital"), capital);
        int wars = Wars(_realm).Count;
        Add("swords", LM.Get("empire_rail_wars"), wars > 0 ? string.Format(LM.Get("empire_rail_wars_value"), wars) : LM.Get("empire_rail_peace"), wars > 0 ? ShellColors.Red : ShellColors.Green);
        float burden = HarshRuleSystem.GetBurden(_empire);
        if (burden >= 1f) Add("sentencing", LM.Get("label_harsh_rule"), $"{burden:0}", PageBits.Worry(burden));
        int street = HarshRuleSystem.GetStreetStage(_empire);
        if (ModernLegitimacy.Applies(_empire) && street > 0)
            Add("banners", LM.Get("label_street_unrest"), HarshRuleSystem.GetStageName(street), street >= 3 ? ShellColors.Red : ShellColors.Orange);
        if (MonarchyLegitimacy.Applies(_empire))
        {
            Add("tablet", LM.Get("empire_rail_dynasty_age"), DynasticCycleSystem.GetAge(_empire).ToString());
            float strain = DynasticCycleSystem.GetPressure(_empire);
            Add("ding", LM.Get("label_dynastic_strain"), $"{strain:0}", DynasticCycleSystem.InCrisis(_empire) ? ShellColors.Red : ShellColors.Text, LM.Get("malady_strain_note"));
        }
        Add("helmet", LM.Get("empire_rail_warriors"), $"{UIHelper.ShortCount(_empire.countWarriors())}/{UIHelper.ShortCount(_empire.countWarriorsMax())}");
        if (TreasurySystem.Enabled(_realm))
        {
            long balance = TreasurySystem.Report(_realm).operating_balance;
            Add("cash_coins", LM.Get("label_national_treasury"), MoneyDisplay.Format(_realm.GetTreasuryBalance()), ShellColors.Gold);
            Add("ingots", LM.Get("empire_rail_balance"), PageBits.Signed(balance), balance < 0L ? ShellColors.Red : ShellColors.Green);
        }
        int tributaries = World.world.kingdoms.list.Count(kingdom => PageBits.Alive(kingdom) && kingdom.GetTakenAllianceEmpire() == _empire);
        int vassals = FeudalVassalService.GetDirectVassals(_realm).Count();
        if (tributaries + vassals > 0) Add("envoy", LM.Get("empire_rail_dependencies"), string.Format(LM.Get("empire_rail_dependencies_value"), tributaries, vassals));
        // 华夏：定于一尊的正统学说，或百家争鸣(见 AncientSchoolsSystem)
        string culture = InstitutionSystem.GetPrimaryCulture(_empire);
        if (AncientSchoolsSystem.Orthodox(culture) is PartyIdeology orthodox) Add("book", LM.Get("empire_rail_orthodoxy"), PartySystem.GetIdeologyName(orthodox), ShellColors.Gold);
        else if (AncientSchoolsSystem.Contending(culture)) Add("book", LM.Get("empire_rail_orthodoxy"), LM.Get("empire_rail_hundred_schools"), ShellColors.Gold);
        if (Republic)
        {
            Add("flag", LM.Get("empire_rail_ideology"), PartySystem.GetIdeologyName(IdeologyFamilies.StateIdeology(_empire)), ShellColors.Purple);
            float autocracy = PartyBanSystem.GetAutocracy(_empire);
            Add("governance", LM.Get("empire_rail_autocracy"), $"{autocracy:0}", PageBits.Worry(autocracy));
        }
        if (ParliamentSystem.HasParliament(_empire))
            Add("diet", LM.Get("empire_rail_next_election"), string.Format(LM.Get("empire_rail_years_later"), ParliamentSystem.GetView(_empire).YearsUntilElection));
        if (GranarySystem.Enabled(_realm)) Add("wheat", LM.Get("empire_rail_granary"), $"{GranarySystem.Stock(_realm):0}");
        string alliance = _realm.getAlliance()?.data?.name;
        if (!string.IsNullOrWhiteSpace(alliance)) Add("envoy", LM.Get("empire_rail_alliance"), alliance, ShellColors.Cyan);
        return facts;
    }

    private static string CultureName(string culture) => CultureService.IsValidCulture(culture) ? culture.GetCultureTranslate() : LM.Get("label_none");

    // 复合帝国：统治与制度两种文化、治理路线、融合度与双正统
    private void DrawComposite(Pane card)
    {
        float at = 0f;
        void Line(string icon, string key, string value, Color32? color = null, string tip = null)
        {
            card.Line(0f, at, card.W, icon, LM.Get(key), value, color, tip);
            at += 32f;
        }
        Line("crown", "composite_empire_ruling_culture", CultureName(CompositeEmpireService.GetRulingCulture(_empire)), ShellColors.Gold);
        Line("calligraphy", "composite_empire_court_culture", CultureName(CompositeEmpireService.GetInstitutionalCulture(_empire)), ShellColors.Cyan);
        Line("palace", "composite_empire_court_system", CompositeEmpireService.GetInstitutionalRegimeName(_empire));
        Line("compass", "composite_route_label", CompositeEmpireService.GetRouteName(_empire), ShellColors.Gold,
            CompositeEmpireService.GetRouteDetail(_empire, CompositeEmpireService.GetRoute(_empire)));
        Line("helmet", "composite_empire_military_tradition", CompositeEmpireService.GetMilitaryTraditionName(_empire), ShellColors.Orange);
        Line("envoy", "composite_empire_external_identity", CultureName(_empire.data.external_identity_culture));
        if (_empire.data.composite_cultural_name_adopted && !string.IsNullOrWhiteSpace(_empire.data.composite_cultural_name))
            Line("seal", "composite_empire_cultural_name", _empire.data.composite_cultural_name, ShellColors.Gold, CultureName(_empire.data.composite_cultural_name_culture));
        if (CompositeEmpireService.NativistActive(_empire))
        {
            card.IconText("flag", LM.Get("composite_nativist_active"), 0f, at, ShellColors.Orange, 14f, card.W - 34f);
            at += 32f;
        }
        card.Fill(0f, at + 3f, card.W, 2f, ShellColors.Rule);
        at += 10f;
        card.Meter(0f, at, card.W, "edification", LM.Get("composite_empire_integration"), _empire.data.composite_integration / 100f, ShellColors.Hex(0x4A7F86),
            $"{_empire.data.composite_integration}%", 76f);
        at += 34f;
        // 双正统：属地(左)与部族(右)对着比
        float local = Mathf.Max(0f, _empire.data.central_plains_legitimacy), tribe = Mathf.Max(0f, _empire.data.ruling_tradition_legitimacy), sum = Mathf.Max(1f, local + tribe);
        card.Text(LM.Get("composite_empire_dual_legitimacy"), 0f, at, card.W, 24f, ShellColors.Muted, 14f);
        card.Bar(0f, at + 26f, card.W, 14f, (local / sum, ShellColors.Hex(0x3F5A86)), (tribe / sum, ShellColors.Hex(0xB08A3E)));
        card.Text($"{local:0}", 0f, at + 42f, 80f, 24f, ShellColors.Cyan);
        card.Text($"{tribe:0}", card.W - 80f, at + 42f, 80f, 24f, ShellColors.Gold, 16f, TextAnchor.MiddleRight);
        at += 72f;
        card.Text(LM.Get("composite_empire_regional_systems"), 0f, at, card.W, 24f, ShellColors.Muted, 14f);
        string regions = CompositeEmpireService.GetRegionalInstitutionSummary(_empire);
        float tall = ShellText.HeightOf(regions, card.W - 14f, 14f);
        card.Scroll(0f, at + 26f, card.W, Mathf.Max(30f, card.H - at - 26f), tall, "empire_composite").Paragraph(0f, 0f, card.W - 14f, regions, ShellColors.Text, 14f);
    }

    // 还没走上复合帝国：候选的制度文化与采纳要满足的两条
    private void DrawAdoption(Pane card, CompositeEmpireService.AdoptionStatus adoption)
    {
        card.Line(0f, 0f, card.W, "crown", LM.Get("composite_empire_ruling_culture"), CultureName(adoption.RulingCulture), ShellColors.Gold);
        card.Line(0f, 32f, card.W, "helmet", LM.Get("composite_empire_current_system"), CompositeEmpireService.GetMilitaryTraditionName(_empire));
        card.Line(0f, 64f, card.W, "calligraphy", LM.Get("composite_empire_candidate_culture"),
            adoption.HasInstitutionalTarget ? CultureName(adoption.InstitutionalCulture) : LM.Get("label_none"), ShellColors.Cyan);
        card.Fill(0f, 99f, card.W, 2f, ShellColors.Rule);
        if (!adoption.HasInstitutionalTarget || !adoption.HasDistinctCultures)
        {
            card.Paragraph(0f, 108f, card.W, LM.Get(adoption.HasInstitutionalTarget ? "composite_empire_adoption_same_culture" : "composite_empire_adoption_no_core"), ShellColors.Muted);
            return;
        }
        void Need(float y, string icon, string text, bool met)
        {
            card.IconText(icon, text, 0f, y, met ? ShellColors.Green : ShellColors.Red, 15f, card.W - 34f);
        }
        Need(108f, "title", string.Format(LM.Get("composite_empire_adoption_title_progress"), adoption.ControlledTitles, adoption.TotalTitles, adoption.RequiredTitles), adoption.HasRequiredControl);
        Need(140f, "sun", string.Format(LM.Get("composite_empire_adoption_mandate_progress"), adoption.Mandate, adoption.RequiredMandate), adoption.HasRequiredMandate);
        bool running = Schemes.Running(_empire.EmperorPerson, "adopt_central_plains_institutions");
        card.Button(LM.Get(running ? "composite_empire_adoption_plotting" : "composite_empire_adoption_start"), 0f, card.H - 36f, card.W, 34f, () => _adopt(), false,
            !running && adoption.IsEligible);
    }
}
