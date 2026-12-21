using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.AI.KingdomAI;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Windows;

// 政体窗口(参考稿 Tasks/ui-mockups/full/b04.png)：
//   政体 → 左上各政体一格，左下政体选项(开关与档位)，右边是点中的政体：今 › 改、派系格局、规矩差在哪、改行
//   国名 → 自定义国名与后缀；地方政治(办地方选举的行政区才有) → 各党在本省几成、资助与打压
public class RegimeWindow : ShellWindow<RegimeWindow>, IShellRealm
{
    private const string Main = "regime", Naming = "naming", Local = "local";
    private const float Top = 38f;

    private Kingdom _kingdom;
    private string _page = Main;
    // 右边看的是哪个政体：空 = 现行的
    private int _looking = -1;

    public Kingdom ShellRealm => _kingdom?.data != null && !_kingdom.isRekt() ? _kingdom : null;

    public static void Open(Kingdom kingdom)
    {
        SelectedMetas.selected_kingdom = kingdom;
        ScrollWindow.showWindow(nameof(RegimeWindow));
    }

    protected override void OnOpen()
    {
        _kingdom = SelectedMetas.selected_kingdom;
        _page = Main;
        _looking = -1;
        if (_kingdom?.data != null && _kingdom.GetRegime() == null) _kingdom.LoadRegime();
        RefreshKingdomStatus();
    }

    protected override void DrawRail()
    {
        if (ShellRealm != null) RealmNav.Draw(Shell, ShellRealm, RealmNav.Regime);
    }

    private void Go(string page)
    {
        _page = page;
        Refresh();
    }

    // 地方政治(见 ProvincialPoliticsSystem)：帝国办选举、本国是它的行政区才有
    private bool HasLocalPolitics(out Empire empire)
    {
        empire = _kingdom.GetEmpire();
        return ProvincialPoliticsSystem.IsProvince(empire, _kingdom) && PartySystem.IsActive(empire) && ProvincialPoliticsSystem.GetShares(empire, _kingdom).Count > 0;
    }

    protected override void DrawPage(Pane page)
    {
        Regime regime = ShellRealm?.GetRegime();
        if (regime == null)
        {
            page.Empty("token", LM.Get("label_none"));
            return;
        }
        bool named = !EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.Owns(_kingdom), local = HasLocalPolitics(out Empire empire);
        if (_page == Naming && !named || _page == Local && !local) _page = Main;
        var tabs = new List<(string, bool, UnityAction)> { (LM.Get("regime_title"), _page == Main, () => Go(Main)) };
        if (named) tabs.Add((LM.Get("regime_tab_naming"), _page == Naming, () => Go(Naming)));
        if (local) tabs.Add((LM.Get("local_politics_title"), _page == Local, () => Go(Local)));
        page.Chips(0f, 0f, tabs.ToArray());
        DrawFacts(page, regime);
        if (_page == Naming) DrawNaming(page);
        else if (_page == Local) DrawLocalPolitics(page, empire);
        else DrawMain(page, regime);
    }

    // 页首右边：国家类别、君主立宪到了哪一步
    private void DrawFacts(Pane page, Regime regime)
    {
        Empire empire = _kingdom.GetEmpire();
        string status = LM.Get("constitution_status_pending");
        if (empire?.CoreKingdom == _kingdom)
        {
            ConstitutionalEconomyView economy = ConstitutionalEconomySystem.GetView(empire);
            if (economy.constitutional) status = LM.Get("constitution_status_enacted");
            else if (economy.reforming) status = LM.Get("constitution_status_reforming");
        }
        string tip = string.Format(LM.Get("regime_current_line"), CompositeEmpireService.GetRegimeName(regime.type), LM.Get("constitution_title"), status);
        float right = page.W;
        foreach ((string icon, string text, Color32 color) in new[]
                 {
                     ("diet", status, ShellColors.Text), ("banners", LM.Get(_kingdom.GetKingdomTypeDisplayKey()), ShellColors.Cyan),
                     (IconOf(regime.type), CompositeEmpireService.GetRegimeName(regime.type), ShellColors.Gold)
                 })
        {
            float wide = Pane.TextWidth(text) + 33f;
            right -= wide;
            page.IconText(icon, text, right, 1f, color);
            page.Hit(right, 0f, wide, 30f, null, LM.Get("regime_title"), tip);
            right -= 12f;
        }
    }

    // ───────── 政体 ─────────
    private static string IconOf(RegimeType type) => type switch
    {
        RegimeType.LvLing => "hall_huaxia", RegimeType.Feudalism => "crown", RegimeType.ZhouFeudalism => "token", RegimeType.Modern => "party_affairs",
        RegimeType.Arabic => "temple", RegimeType.YouMu => "banners", RegimeType.Republic => "diet", RegimeType.Origin => "axe", RegimeType.HuaxiaOrigin => "ding",
        RegimeType.ClassicalRepublic => "hall_stone", RegimeType.Bakufu => "helmet", RegimeType.NomadFeudalism => "cocoons", RegimeType.Transmigrant => "locomotive",
        RegimeType.Colonial => "sailboat", RegimeType.Company => "ingots", RegimeType.OriginFeudalism => "tower", _ => "governance"
    };

    // 帝国核心开放党禁以后，政体只能靠革命或改制换
    private bool PartyLocked()
    {
        Empire empire = _kingdom.GetEmpire();
        return empire?.CoreKingdom == _kingdom && PartySystem.IsActive(empire);
    }

    private void DrawMain(Pane page, Regime regime)
    {
        const float side = 372f, gap = 8f;
        float left = page.W - side - gap;
        bool locked = PartyLocked();
        List<RegimeType> regimes = (RegimeManager.regimes?.Keys ?? Enumerable.Empty<RegimeType>()).OrderBy(type => (int)type).ToList();
        const int columns = 6;
        const float tall = 86f, space = 6f;
        int rows = Math.Max(1, (regimes.Count + columns - 1) / columns);
        float height = 54f + Math.Min(3, rows) * (tall + space);
        RegimeType looking = _looking >= 0 && regimes.Contains((RegimeType)_looking) ? (RegimeType)_looking : regime.type;

        Pane grid = page.Card(0f, Top, left, height, LM.Get("regime_card_change"), "token", regimes.Count.ToString());
        Pane list = grid.Scroll(0f, 0f, grid.W, grid.H, rows * (tall + space) - space, "regime:grid");
        float width = (list.W - space * (columns - 1)) / columns;
        for (int i = 0; i < regimes.Count; i++)
        {
            RegimeType type = regimes[i];
            bool now = type == regime.type;
            list.Tile(i % columns * (width + space), i / columns * (tall + space), width, tall, ShellArt.Icon(IconOf(type)), CompositeEmpireService.GetRegimeName(type),
                now ? LM.Get("regime_now") : null, ShellColors.Gold, type == looking, true, () =>
                {
                    _looking = (int)type;
                    Refresh();
                }, locked ? LM.Get("regime_party_transition_locked") : RegimeManager.GetTemplate(type)?.description ?? "", 38f);
        }
        DrawOptions(page.Card(0f, Top + height + gap, left, page.H - Top - height - gap, LM.Get("regime_card_options"), "seal"), regime);
        DrawLooking(page.Card(left + gap, Top, side, page.H - Top, CompositeEmpireService.GetRegimeName(looking), IconOf(looking), looking == regime.type ? LM.Get("regime_now") : null, true),
            regime, looking, locked);
    }

    // 右边：今 › 改、说明、规矩差在哪、派系格局(点某派进派系窗口)、改行
    private void DrawLooking(Pane card, Regime regime, RegimeType looking, bool locked)
    {
        Regime target = RegimeManager.GetTemplate(looking);
        bool same = looking == regime.type;
        float y = 0f;
        if (!same)
        {
            const float cell = 108f;
            card.Tile(0f, 0f, cell, 86f, ShellArt.Icon(IconOf(regime.type)), CompositeEmpireService.GetRegimeName(regime.type), LM.Get("regime_now"), ShellColors.Muted, false, true, null, null, 38f);
            card.Text("›", cell, 0f, card.W - cell * 2f, 86f, ShellColors.Gold, 34f, TextAnchor.MiddleCenter);
            card.Tile(card.W - cell, 0f, cell, 86f, ShellArt.Icon(IconOf(looking)), CompositeEmpireService.GetRegimeName(looking), null, null, true, true, null, null, 38f);
            y = 96f;
        }
        string description = locked && !same ? LM.Get("regime_party_transition_locked") : target?.description ?? "";
        if (!string.IsNullOrWhiteSpace(description))
        {
            float need = ShellText.HeightOf(description, card.W - 14f, 14f), room = Mathf.Min(need, 96f);
            Pane text = card.Scroll(0f, y, card.W, room, need, "regime:about");
            text.Paragraph(0f, 0f, card.W - 14f, description, locked && !same ? ShellColors.Orange : ShellColors.Muted, 14f);
            y += room + 8f;
        }

        // 规矩：君主世袭、内阁、地主、成员能否自立；与现行不同的亮出来
        Regime mine = RegimeManager.GetTemplate(regime.type);
        (string icon, string key, Func<Regime, bool> read)[] rules =
        {
            ("crown", "regime_rule_monarchy", item => item.is_monarchy), ("hall_seat", "regime_rule_cabinet", item => item.has_cabinet),
            ("houses", "regime_rule_landlord", item => item.allows_landlord_class), ("broken_chain", "regime_rule_secede", item => item.members_can_secede)
        };
        if (target != null)
        {
            float half = (card.W - 10f) / 2f;
            for (int i = 0; i < rules.Length; i++)
            {
                bool on = rules[i].read(target), changed = mine != null && rules[i].read(mine) != on;
                card.Line(i % 2 * (half + 10f), y + i / 2 * 28f, half, rules[i].icon, LM.Get(rules[i].key), on ? "✔" : "✘", changed ? ShellColors.Gold : on ? ShellColors.Green : ShellColors.Muted);
            }
            y += 64f;
        }

        float foot = same ? 0f : 42f;
        if (!same && target?.options != null)
        {
            // 换过去以后各项的起始档位(改行后照新政体的底子来)
            List<string> differ = Keys(target).Where(key => regime.options.TryGetValue(key, out int[] old) && Value(regime, key, old) != Value(target, key, target.options[key])).Take(4).ToList();
            foreach (string key in differ)
            {
                card.Line(0f, y, card.W, OptionIcon(key), LM.Get(key), $"{Label(key, Value(regime, key, regime.options[key]))} › {Label(key, Value(target, key, target.options[key]))}", ShellColors.Gold);
                y += 28f;
            }
            if (differ.Count > 0) y += 6f;
        }
        DrawFactions(card, y, card.H - y - foot);
        if (!same) card.Button(LM.Get("regime_card_change"), 0f, card.H - 34f, card.W, 34f, () => ChangeRegime(looking), false, !locked, LM.Get("regime_card_change"),
            locked ? LM.Get("regime_party_transition_locked") : null);
    }

    // 派系格局：各派占中央几成；点一行进派系窗口
    private void DrawFactions(Pane card, float y, float height)
    {
        if (height < 90f) return;
        List<FixedFaction> factions = _kingdom.GetRegime()?.GetPlayerFactions()?.Where(faction => faction != null).ToList() ?? new List<FixedFaction>();
        card.Fill(0f, y, card.W, 2f, ShellColors.Rule);
        card.Text(LM.Get(factions.Any(faction => faction.IsParty) ? "empire_party_landscape" : "empire_faction_landscape"), 0f, y + 4f, card.W, 24f, ShellColors.Muted, 14f);
        y += 32f;
        height -= 32f;
        List<FixedFaction> shown = factions.OrderByDescending(faction => faction.CentralRatio).ToList();
        if (shown.Count == 0)
        {
            card.Text(LM.Get("faction_group_empty"), 0f, y, card.W, height, ShellColors.Muted, 15f, TextAnchor.MiddleCenter);
            return;
        }
        float total = Mathf.Max(1f, shown.Sum(faction => Mathf.Max(0, faction.CentralRatio))), left = 0f;
        if (shown.Any(faction => faction.CentralRatio > 0) && height >= 130f)
            left = card.Pie(shown.Where(faction => faction.CentralRatio > 0).Select(faction => ((float)faction.CentralRatio, ShellArt.ColorOf(faction), ShellArt.Emblem(faction, _kingdom))).ToList(),
                0f, y, 30) + 12f;
        Pane list = card.Scroll(left, y, card.W - left, height, shown.Count * 30f, "regime:factions");
        for (int i = 0; i < shown.Count; i++)
        {
            FixedFaction faction = shown[i];
            list.Fill(0f, i * 30f + 2f, 3f, 26f, ShellArt.ColorOf(faction));
            list.Picture(ShellArt.Emblem(faction, _kingdom), 8f, i * 30f + 2f, 26f, 26f);
            list.Text(faction.Name, 40f, i * 30f, list.W - 92f, 30f, null, 15f);
            list.Text($"{Mathf.Max(0, faction.CentralRatio) / total * 100f:0}%", list.W - 50f, i * 30f, 48f, 30f, ShellColors.Text, 15f, TextAnchor.MiddleRight);
            list.Hit(0f, i * 30f, list.W, 30f, () => UIHelper.OpenFactionDetail(faction, _kingdom));
        }
    }

    // ───────── 政体选项 ─────────
    private static IEnumerable<string> Keys(Regime regime) => regime.options.Keys.Where(key => key.Contains("toggle_") || key.Contains("option_"));

    private static bool IsToggle(string key) => key.Contains("toggle_");

    // 税级按实际生效的那档：存着的值超过可选档数时(见 Regime.MaxTaxLevel)按最高一档算
    private static int Value(Regime regime, string key, int[] option) => key == "option_tax_level" ? (int)regime.GetTaxLevel() : option.Length > 0 ? option[0] : 0;

    private static int Count(Regime regime, string key, int[] option) => IsToggle(key) ? 2
        : key == "option_tax_level" ? Math.Min(option[1], (int)regime.MaxTaxLevel() + 1) : option.Length > 1 ? option[1] : 1;

    private static string Label(string key, int index) => IsToggle(key) ? LM.Get(index != 0 ? "regime_switch_on" : "regime_switch_off")
        : LM.Has($"{key}{index}_short") ? LM.Get($"{key}{index}_short") : LM.Get($"{key}{index}");

    private static string OptionIcon(string key) => key switch
    {
        "toggle_allow_diplomacy" => "envoy", "toggle_allow_army" => "swords", "toggle_support_army_to_center" => "helmet", "option_tax_level" => "cash_coins",
        "option_leader_select_method" => "crown", "option_religion_type" => "temple", "option_succession_law" => "people", _ => "seal"
    };

    private void DrawOptions(Pane card, Regime regime)
    {
        List<string> keys = Keys(regime).ToList();
        if (keys.Count == 0)
        {
            card.Empty("seal", LM.Get("label_none"));
            return;
        }
        float row = Mathf.Clamp(card.H / keys.Count, 38f, 46f);
        Pane list = card.Scroll(0f, 0f, card.W, card.H, row * keys.Count, "regime:options");
        var laws = (SuccessionLawType[])Enum.GetValues(typeof(SuccessionLawType));
        for (int i = 0; i < keys.Count; i++)
        {
            string key = keys[i];
            int now = Value(regime, key, regime.options[key]), count = Count(regime, key, regime.options[key]);
            Pane cell = list.Cell(0f, i * row, list.W, row - 4f);
            float middle = (cell.H - 28f) / 2f;
            cell.IconText(OptionIcon(key), LM.Get(key), 8f, middle, ShellColors.Text, 15f);
            cell.Hit(0f, 0f, 166f, cell.H, null, LM.Get(key), LM.Has(key + "_description") ? LM.Get(key + "_description") : null);
            float room = cell.W - 174f, wide = Mathf.Min(96f, (room - 4f * (count - 1)) / Math.Max(1, count));
            for (int at = 0; at < count; at++)
            {
                // 开关：先「开」后「关」
                int index = IsToggle(key) ? 1 - at : at;
                bool on = IsToggle(key) ? now != 0 == (index != 0) : index == now;
                bool open = key != "option_succession_law" || index >= laws.Length || SuccessionLawSystem.IsSuccessionLawUnlocked(_kingdom, laws[index]);
                Pane chip = cell.Sub(168f + at * (wide + 4f), middle, wide, 28f, "Choice").Style(on ? ShellStyle.ChipOn : ShellStyle.Chip);
                chip.Text(Label(key, index), 1f, 0f, wide - 2f, 28f, on ? ShellColors.TabOn : open ? ShellColors.Tab : ShellColors.Locked, 14f, TextAnchor.MiddleCenter);
                string about = $"{key}{index}_description", tip = !open ? LM.Get("succession_law_locked_description") : LM.Has(about) ? LM.Get(about) : null;
                chip.Hit(0f, 0f, wide, 28f, !open || on ? null : () => Choose(key, index), IsToggle(key) ? null : LM.Get($"{key}{index}"), tip);
            }
        }
    }

    private void Choose(string key, int option)
    {
        Regime regime = _kingdom.GetRegime();
        if (key == "option_succession_law") regime.SetSuccessionLaw((SuccessionLawType)option);
        // 议会掌握征税同意权时，税率可能被否决：重画时以实际生效的值为准
        else if (key == "option_tax_level") regime.SetTaxLevel((TaxLevel)option);
        else regime.options[key][0] = option;
        RefreshKingdomStatus();
        Refresh();
    }

    private void RefreshKingdomStatus()
    {
        if (_kingdom?.data == null || _kingdom.isRekt()) return;
        EmpireCraftKingdomBehCheckKingdomType.SyncKingdomStatus(_kingdom);
    }

    private void ChangeRegime(RegimeType pType)
    {
        RegimeType? previous = _kingdom.GetRegime()?.type;
        if (previous == pType || PartyLocked()) return;
        Empire empire = _kingdom.GetEmpire();
        // 有政党的话换政体时保留下来；帝国核心国换政体后立即同步共和/君主状态
        RepublicSystem.CarryPartiesAcrossRegimeChange(_kingdom, () =>
        {
            _kingdom.SetRegimeType(pType);
            _kingdom.GetOrCreate().regime_manually_selected = true;
            // 手选的不再算水土出路改的(读档改回、出路的政体判断都按手选对待)
            _kingdom.GetOrCreate().shuitu_regime = -1;
            _kingdom.LoadRegime();
        });
        if (empire != null && empire.CoreKingdom == _kingdom)
        {
            RepublicSystem.SyncWithRegime(empire, manual: true);
            // 帝国核心手动换政体同样开幕府/大政奉还、离开阿拉伯政体时不再分苏丹哈里发
            BakufuSystem.OnRegimeChanged(empire, previous, pType);
            EmirateSystem.OnRegimeChanged(empire, previous, pType);
        }
        RefreshKingdomStatus();
        _looking = -1;
        Refresh();
    }

    // ───────── 国名 ─────────
    private void DrawNaming(Pane page)
    {
        Pane card = page.Card(0f, Top, page.W, 260f, LM.Get("kingdom_custom_naming"), "flag");
        card.Flag(_kingdom, 0f, 0f, 190f, null);
        const float left = 214f, label = 110f;
        card.Text(_kingdom.GetKingdomFullName(), left, 0f, card.W - left, 34f, ShellColors.Gold, 24f);
        card.Text(LM.Get("kingdom_custom_name"), left, 52f, label, 34f, ShellColors.Muted);
        card.Input(left + label, 52f, 280f, 34f, _kingdom.GetCustomCountryName(), _kingdom.GetKingdomName(), ChangeKingdomName);
        card.Text(LM.Get("kingdom_custom_suffix"), left, 96f, label, 34f, ShellColors.Muted);
        card.Input(left + label, 96f, 280f, 34f, _kingdom.GetCustomCountrySuffix(), LM.Get("kingdom_custom_suffix"), ChangeCustomCountrySuffix);
    }

    public void ChangeKingdomName(string text)
    {
        if (_kingdom?.data == null || text == _kingdom.GetCustomCountryName()) return;
        _kingdom.SetCustomCountryName(text);
        RefreshKingdomStatus();
        Refresh();
    }

    private void ChangeCustomCountrySuffix(string text)
    {
        if (_kingdom?.data == null || text == _kingdom.GetCustomCountrySuffix()) return;
        _kingdom.SetCustomCountrySuffix(text);
        RefreshKingdomStatus();
        Refresh();
    }

    // ───────── 地方政治 ─────────
    // 各党在本省几成；可花国库资助、打压某党
    private void DrawLocalPolitics(Pane page, Empire empire)
    {
        List<(FixedFaction party, float share)> shares = ProvincialPoliticsSystem.GetShares(empire, _kingdom).OrderByDescending(item => item.share).ToList();
        FixedFaction governing = ProvincialPoliticsSystem.GetGoverningParty(empire, _kingdom);
        bool opposition = ProvincialPoliticsSystem.IsOppositionHeld(empire, _kingdom);
        int years = ProvincialPoliticsSystem.YearsUntilLocalElection(empire), cost = ProvincialPoliticsSystem.InfluenceCost(_kingdom);
        const float side = 330f;
        Pane pie = page.Card(0f, Top, side, page.H - Top, LM.Get("local_politics_title"), "diet");
        float wide = pie.Pie(shares.Where(item => item.share > 0f).Select(item => (item.share, ShellArt.ColorOf(item.party), ShellArt.Emblem(item.party, _kingdom))).ToList(),
            (pie.W - 212f) / 2f, 4f, 50);
        float y = wide + 18f;
        if (governing != null)
        {
            pie.Text(string.Format(LM.Get("local_politics_governing"), governing.Name), 0f, y, pie.W, 28f, opposition ? ShellColors.Orange : ShellColors.Green, 17f, TextAnchor.MiddleCenter);
            y += 32f;
        }
        string status = years < 0 ? LM.Get("local_politics_no_elections")
            : string.Format(LM.Get("local_politics_next_election"), years) + (opposition ? "\n" + LM.Get("local_politics_resistance") : "");
        y += pie.Paragraph(0f, y, pie.W, status, ShellColors.Text) + 8f;
        pie.Paragraph(0f, y, pie.W, LM.Get("local_politics_help_body"), ShellColors.Muted, 13f);

        Pane card = page.Card(side + 8f, Top, page.W - side - 8f, page.H - Top, LM.Get("regime_local_parties"), "party_affairs", shares.Count.ToString());
        const float row = 60f;
        Pane list = card.Scroll(0f, 0f, card.W, card.H, shares.Count * row, "regime:local");
        for (int i = 0; i < shares.Count; i++)
        {
            (FixedFaction party, float share) = shares[i];
            Pane cell = list.Cell(0f, i * row, list.W, row - 6f, party == governing);
            cell.Picture(ShellArt.Emblem(party, _kingdom), 8f, 8f, 38f, 38f);
            cell.Text(party.Name, 54f, 4f, 170f, 26f, party == governing ? ShellColors.Gold : ShellColors.Text);
            cell.Bar(54f, 36f, cell.W - 290f, 8f, (Mathf.Clamp01(share), ShellArt.ColorOf(party)));
            cell.Text($"{share * 100f:0}%", cell.W - 290f, 4f, 54f, 26f, ShellColors.Purple, 16f, TextAnchor.MiddleRight);
            float influence = ProvincialPoliticsSystem.GetInfluence(empire, _kingdom, party);
            if (Mathf.Abs(influence) >= 0.01f)
                cell.Text(string.Format(LM.Get("local_politics_influence"), (influence > 0 ? "+" : "") + Mathf.RoundToInt(influence * 100f)), 226f, 4f, 110f, 26f,
                    influence > 0 ? ShellColors.Green : ShellColors.Red, 14f);
            cell.Button(LM.Get("local_politics_fund"), cell.W - 218f, 11f, 100f, 32f, () => Influence(empire, party, 1), true, true, LM.Get("local_politics_fund"),
                string.Format(LM.Get("local_politics_fund_tip"), cost), 15f);
            cell.Button(LM.Get("local_politics_suppress"), cell.W - 110f, 11f, 100f, 32f, () => Influence(empire, party, -1), true, true, LM.Get("local_politics_suppress"),
                string.Format(LM.Get("local_politics_suppress_tip"), cost), 15f);
        }
    }

    private void Influence(Empire empire, FixedFaction party, int direction)
    {
        string error = ProvincialPoliticsSystem.Influence(empire, _kingdom, party, direction);
        if (error != null) ActionLibrary.showWhisperTip(error);
        else Refresh();
    }
}
