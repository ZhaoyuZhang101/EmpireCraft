using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.GeneralSystems.EmpireLaw;
using EmpireCraft.Scripts.GeneralSystems.Decisions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.UI.Components;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Shell.Pages;

// 内政(用户 2026-12-13 "内政能不能再丰富点")：君主自己能做的事归到一处——大政(迁都、设京、改制)、恩典(大赦、改元)、
// 赋税与内帑、权臣与各派、裁军。规则都在各系统里(RulerDecrees、CourtActions、PrivyPurse、CorpsSystem)，这里只摆按钮；
// 帝国、王国共用，王国没有的(权臣、朝争)不列
public sealed class AffairsPage
{
    private static readonly string[] Decrees =
    {
        RulerDecrees.MoveCapital, RulerDecrees.AddJing, RulerDecrees.RemoveJing, RulerDecrees.SetZhili,
        RulerDecrees.ReformCabinet, RulerDecrees.ReformEnfeoff, RulerDecrees.ReformPrefecture, RulerDecrees.ReformProvince,
        RulerDecrees.TennoRule
    };

    private readonly Action _redraw;
    private Kingdom _realm;
    private Empire _empire;
    private bool _troops;

    // 点一件大政：翻到谋划页，选好君主与这件事
    public Action<PersonView, string> SchemeRequested;

    public AffairsPage(Action redraw) => _redraw = redraw;

    public void Reset() => _troops = false;

    public void Draw(RealmShell shell, Kingdom realm)
    {
        _realm = realm;
        Empire empire = realm.GetEmpire();
        _empire = empire != null && !empire.isRekt() && empire.CoreKingdom == realm ? empire : null;
        Pane page = shell.OpenPage();
        PersonView ruler = realm.RulerPerson();
        float top = RealmShell.Head(page, new (string, bool, UnityAction)[]
            {
                (LM.Get("affairs_state"), !_troops, () => Switch(false)),
                (LM.Get("fiscal_disband_title"), _troops, () => Switch(true))
            },
            ("crown", RulerDecrees.Authority(realm).ToString(), ShellColors.Gold, LM.Get("affairs_authority")),
            ("cash_coins", MoneyDisplay.Format(realm.GetTreasuryBalance()), ShellColors.Text, LM.Get("label_national_treasury")),
            ("money_bag", ruler.Alive ? MoneyDisplay.Format(ruler.Money) : "—", ShellColors.Text, LM.Get("purse_title")));
        float height = page.H - top;
        if (_troops)
        {
            DrawTroops(page, top, height);
            return;
        }
        const float left = 486f;
        float right = page.W - left - 8f;
        DrawDecrees(page, 0f, top, left, 232f, ruler);
        DrawPurse(page, 0f, top + 240f, left, height - 240f, ruler);
        if (_empire != null)
        {
            DrawMinister(page, left + 8f, top, right, 160f);
            DrawFactions(page, left + 8f, top + 168f, right, height - 168f);
        }
        else DrawCourtiers(page, left + 8f, top, right, height);
    }

    // 「天平」页的朝局一签：权臣与罢朝在左，各派在右(只帝国中央有)
    public void DrawCourt(Pane page, float top, Kingdom realm)
    {
        _realm = realm;
        _empire = realm.GetEmpire();
        const float left = 420f;
        float height = page.H - top;
        DrawMinister(page, 0f, top, left, 176f);
        int crisis = CourtSystem.State(_empire)?.crisis_years ?? 0;
        Pane card = page.Card(0f, top + 184f, left, height - 184f, LM.Get("scales_court_shares"), "diet",
            crisis > 0 ? string.Format(Words("court_lbl_crisis"), crisis) : null);
        List<FixedFaction> factions = CourtSystem.Factions(_empire).Where(faction => faction.CentralRatio > 0).OrderByDescending(faction => faction.CentralRatio).ToList();
        const int radius = 62;
        const float side = (2 * radius + 6) * 2f;
        card.Pie(factions.Select(faction => ((float)faction.CentralRatio, ShellArt.ColorOf(faction), ShellArt.Emblem(faction, realm))).ToList(),
            (card.W - side) / 2f, 0f, radius);
        Pane list = card.Scroll(0f, side + 8f, card.W, card.H - side - 8f, Mathf.Ceil(factions.Count / 2f) * 30f, "scales_shares");
        float half = (list.W - 12f) / 2f;
        for (int i = 0; i < factions.Count; i++)
        {
            FixedFaction faction = factions[i];
            list.Line(i % 2 * (half + 12f), i / 2 * 30f, half, ShellArt.Emblem(faction, realm), faction.Name, faction.CentralRatio + "%", ShellColors.Gold,
                action: () => UIHelper.OpenFactionDetail(faction, realm));
        }
        DrawFactions(page, left + 8f, top, page.W - left - 8f, height);
    }

    private void Switch(bool troops)
    {
        _troops = troops;
        _redraw();
    }

    private string Words(string key) => _empire != null ? CourtCustoms.Text(key, _empire) : LM.Get(key);

    // 办一件事：不成弹缘由，成了弹 done(可空)，再重画
    private void Act(string failed, string done = null)
    {
        if (failed != null) WorldTip.showNow(Words(failed), false, "top", 2.5f);
        else if (!string.IsNullOrEmpty(done)) WorldTip.showNow(done, false, "top", 2.5f);
        _redraw();
    }

    // ───────── 大政与恩典 ─────────
    private void DrawDecrees(Pane page, float x, float y, float width, float height, PersonView ruler)
    {
        int authority = RulerDecrees.Authority(_realm);
        Pane card = page.Card(x, y, width, height, LM.Get("affairs_decrees"), "seal");
        var tiles = new List<(Sprite icon, string name, string note, bool open, UnityAction action, string tip)>();
        foreach (string id in Decrees)
        {
            // 帝国中央才有陪京、直隶
            if (_empire == null && id is RulerDecrees.AddJing or RulerDecrees.RemoveJing or RulerDecrees.SetZhili) continue;
            // 只有日本的朝廷有天皇亲政，已经亲政的不列
            if (id == RulerDecrees.TennoRule && (!JapanCourt.IsCourt(_empire) || JapanCourt.DirectRule(_empire))) continue;
            int need = RulerDecrees.MinAuthority(id);
            string decree = id;
            tiles.Add((SchemePage.IconOf(id), SchemePage.NameOf(id), need.ToString(), ruler.Alive && authority >= need,
                () => SchemeRequested?.Invoke(ruler, decree), string.Format(LM.Get("affairs_need_authority"), need, authority) + "\n" + SchemePage.InfoOf(id)));
        }
        double last = EmpireLawSystem.GetLastAmnesty(_realm);
        bool pardon = EmpireLawSystem.Enabled && (last < 0d || Date.getYearsSince(last) >= 1);
        tiles.Add((ShellArt.Icon("keys"), LM.Get("affairs_amnesty"), "", pardon, () =>
        {
            bool done = EmpireLawSystem.GrantAmnesty(_realm, "law_amnesty_reason_grace");
            Act(done ? null : "decision_outcome_unfit", done ? LM.Get("affairs_amnesty_done") : null);
        }, LM.Get("affairs_amnesty_tip")));
        if (_empire != null && _empire.IsAllowToMakeYearName())
        {
            int wait = _empire.CanChangeYearName() ? 0 : _empire.YearsUntilYearName();
            tiles.Add((ShellArt.Icon("calendar"), LM.Get("affairs_era"), wait > 0 ? string.Format(LM.Get("affairs_years"), wait) : "", wait == 0, () =>
            {
                _empire.ChangeYearName();
                EmpireLawSystem.OnEraNameChanged(_empire);
                Act(null, _empire.data.year_name);
            }, LM.Get("affairs_era_tip")));
        }
        const int columns = 5;
        float cell = (card.W - 6f * (columns - 1)) / columns, tall = (card.H - 6f) / 2f;
        for (int i = 0; i < tiles.Count; i++)
        {
            var tile = tiles[i];
            Pane box = card.Cell(i % columns * (cell + 6f), i / columns * (tall + 6f), cell, tall);
            box.Picture(tile.icon, (cell - 32f) / 2f, 6f, 32f, 32f, dim: !tile.open);
            box.Text(tile.name, 2f, 40f, cell - 4f, 20f, tile.open ? ShellColors.Text : ShellColors.Locked, 14f, TextAnchor.MiddleCenter);
            if (tile.note.Length > 0)
                box.Text(tile.note, 2f, 59f, cell - 4f, 18f, tile.open ? ShellColors.Green : ShellColors.Red, 13f, TextAnchor.MiddleCenter);
            box.Hit(0f, 0f, cell, tall, tile.open ? tile.action : null, tile.name, tile.tip);
        }
    }

    // ───────── 赋税与内帑 ─────────
    private void DrawPurse(Pane page, float x, float y, float width, float height, PersonView ruler)
    {
        Pane card = page.Card(x, y, width, height, LM.Get("affairs_purse_page"), "cash_coins");
        float at = 0f;
        // 帝国、王国都能调(见 KingdomTax)；王国自定过的多一个「×」，点了不再自定
        card.IconText("ingots", $"{Mathf.RoundToInt(KingdomTax.BaseRate(_realm) * 100f)}%", 0f, at, ShellColors.Gold, 20f);
        card.Hit(0f, at, 84f, 28f, null, FiscalAdjustment.RateLabel(_realm), KingdomTax.Note(_realm));
        if (KingdomTax.Custom(_realm))
            card.Square(86f, at + 1f, "×", KingdomTax.Allowed(_realm) ? () =>
            {
                KingdomTax.Reset(_realm);
                _redraw();
            } : null, LM.Get("fiscal_tax_reset"));
        int[] steps = { -10, -5, -1, 1, 5, 10 };
        float cell = (card.W - 116f - 5f * 5f) / 6f;
        for (int i = 0; i < steps.Length; i++)
        {
            int step = steps[i];
            card.Button((step > 0 ? "+" : "-") + Math.Abs(step), 116f + i * (cell + 5f), at, cell, 28f, () =>
            {
                KingdomTax.Step(_realm, step);
                _redraw();
            }, quiet: true, enabled: KingdomTax.CanStep(_realm, step), title: LM.Get(step > 0 ? "fiscal_tax_up" : "fiscal_tax_down"), body: KingdomTax.Note(_realm));
        }
        at += 36f;
        if (!ruler.Alive) return;

        // 内帑：每月拨多少
        PrivyPurseData book = PrivyPurse.Book(_realm);
        card.Fill(0f, at, card.W, 2f, ShellColors.Rule);
        at += 8f;
        card.IconText("money_bag", LM.Get("purse_tier_title"), 0f, at, ShellColors.Gold);
        card.Hit(0f, at, card.W, 28f, null, LM.Get("purse_tier_title"), LM.Get("purse_tier_help"));
        at += 32f;
        int tiers = PrivyPurse.TierShare.Length;
        float wide = (card.W - 6f * (tiers - 1)) / tiers;
        for (int tier = 0; tier < tiers; tier++)
        {
            int pick = tier;
            bool on = book.tier == tier;
            Pane box = card.Cell(tier * (wide + 6f), at, wide, 50f, on);
            box.Text(LM.Get("purse_tier_" + tier), 2f, 3f, wide - 4f, 22f, on ? ShellColors.Cream : ShellColors.Text, 15f, TextAnchor.MiddleCenter);
            box.Text(PrivyPurse.AllowanceOf(_realm, tier).ToString(), 2f, 25f, wide - 4f, 20f, ShellColors.Muted, 14f, TextAnchor.MiddleCenter);
            box.Hit(0f, 0f, wide, 50f, on ? null : () => Act(PrivyPurse.SetTier(_realm, pick)), LM.Get("purse_tier_" + tier),
                string.Format(LM.Get("purse_tier_note"), Math.Round(PrivyPurse.TierShare[tier] * 100f), PrivyPurse.AllowanceOf(_realm, tier)));
        }
        at += 58f;

        // 皇庄、卖官、挪用
        float land = PrivyPurse.RoyalLand(_realm, out _);
        List<City> buyable = _realm.cities.Where(city => PrivyPurse.CanBuyLand(_realm, city))
            .OrderByDescending(city => city == _realm.capital).ThenByDescending(city => city.getPopulationPeople()).Take(3).ToList();
        at = Row(card, at, "farmland", LM.Get("purse_land_title"), land.ToString("0.#"),
            string.Format(LM.Get("purse_land_line"), Math.Round(land, 1), Math.Round(PrivyPurse.MonthlyRent(_realm), 1)),
            buyable.Select(city => (city.GetCityName() + " " + PrivyPurse.LandPrice(city), ruler.Money >= PrivyPurse.LandPrice(city),
                (UnityAction)(() => Act(PrivyPurse.BuyLand(_realm, city))),
                string.Format(LM.Get("purse_land_buy"), PrivyPurse.BuyPoints, PrivyPurse.LandPrice(city)))).ToArray());
        if (_empire != null)
            at = Row(card, at, "hu", LM.Get("purse_office_title"), PrivyPurse.OfficePrice(_realm).ToString(), LM.Get("purse_office_help"),
                PrivyPurse.VacantOffices(_empire).Take(3).Select(item => (item.office.GetOfficeName(null) ?? "", true, (UnityAction)(() =>
                {
                    string failed = PrivyPurse.SellOffice(_empire, item.slot, out string buyer);
                    Act(failed, buyer == null ? null : string.Format(LM.Get("purse_sold_to"), buyer));
                }), string.Format(LM.Get("purse_sell"), PrivyPurse.OfficePrice(_realm)))).ToArray());
        Row(card, at, "chain", LM.Get("purse_take_title"), "", LM.Get("purse_take_help"),
            new[] { PrivyPurse.SmallTake, PrivyPurse.BigTake }.Select(share => (PrivyPurse.TakeAmount(_realm, share).ToString(),
                PrivyPurse.TakeAmount(_realm, share) > 0, (UnityAction)(() =>
                {
                    string failed = PrivyPurse.Embezzle(_realm, share, out bool exposed, out int taken);
                    Act(failed, string.Format(LM.Get(exposed ? "purse_take_exposed" : "purse_take_quiet"), taken));
                }), string.Format(LM.Get("purse_take"), PrivyPurse.TakeAmount(_realm, share)))).ToArray());
    }

    // 一行：图标、名字、数，右边几个钮
    private static float Row(Pane card, float at, string icon, string name, string value, string tip,
        (string text, bool open, UnityAction action, string tip)[] buttons)
    {
        card.Cell(0f, at, card.W, 44f);
        card.Icon(icon, 8f, at + 8f);
        card.Text(name, 42f, at, 84f, 44f);
        card.Text(value, 128f, at, 52f, 44f, ShellColors.Gold);
        card.Hit(0f, at, 182f, 44f, null, name, tip);
        float room = card.W - 188f - 6f;
        if (buttons.Length == 0) card.Text(LM.Get("label_none"), 188f, at, room, 44f, ShellColors.Locked, 15f, TextAnchor.MiddleCenter);
        float cell = (room - 5f * (buttons.Length - 1)) / Mathf.Max(1, buttons.Length);
        for (int i = 0; i < buttons.Length; i++)
            card.Button(buttons[i].text, 188f + i * (cell + 5f), at + 7f, cell, 30f, buttons[i].action, quiet: true, enabled: buttons[i].open,
                title: buttons[i].text, body: buttons[i].tip, size: 14f);
        return at + 50f;
    }

    // ───────── 权臣 ─────────
    private void DrawMinister(Pane page, float x, float y, float width, float height)
    {
        PersonView minister = _empire.GetPowerfulMinisterPerson();
        Pane card = page.Card(x, y, width, height, Words("court_lbl_minister"), "hu");
        if (!minister.Alive)
        {
            card.Text(Words("court_lbl_no_minister"), 0f, 0f, card.W, card.H, ShellColors.Muted, 16f, TextAnchor.MiddleCenter);
            return;
        }
        bool able = CourtSystem.MinisterPerson(_empire).Alive;
        int progress = (int)_empire.data.powerful_minister_progress;
        FixedFaction side = CourtActions.MinisterFaction(_empire, minister);
        card.Avatar(minister, 0f, 4f, 92f, side, () => ShellPeople.Open(minister), _realm);
        float left = 104f, room = card.W - left;
        card.Text(minister.Name, left, 0f, 130f, 26f, ShellColors.Text, 18f);
        card.Text((_empire.GetPowerfulMinisterStatusText() ?? "").Replace("\n", " · "), left + 134f, 0f, room - 134f, 26f, ShellColors.Orange, 14f,
            TextAnchor.MiddleRight);
        card.Bar(left, 32f, room, 12f, (progress / 100f, ShellColors.Against));
        card.Hit(left, 26f, room, 22f, null, Words("court_lbl_minister"), progress + "%");
        if (!able) return;
        var weights = new List<ScaleWeight>();
        float ratio = CourtActions.CurbScale(_empire, weights);
        string verdict = string.Format(Words(ratio >= CourtActions.CurbHigh ? "court_curb_dismiss" : ratio >= 1f ? "court_curb_ok" : "court_curb_fail"), ratio);
        int appease = CourtActions.Wait(_empire, "minister", "appease"), curb = CourtActions.Wait(_empire, "minister", "curb");
        float half = (room - 6f) / 2f;
        card.Button(Words("court_act_appease"), left, 62f, half, 32f, () => Act(CourtActions.Appease(_empire)), quiet: true, enabled: appease == 0,
            title: Words("court_act_appease"), body: appease > 0 ? string.Format(Words("court_act_wait"), appease)
                : string.Format(Words("court_act_cost"), CourtActions.AppeaseCost(_empire)));
        card.Button(Words("court_act_curb") + " " + ratio.ToString("0.00"), left + half + 6f, 62f, half, 32f, () =>
        {
            string failed = CourtActions.Curb(_empire, out bool dismissed);
            Act(failed, dismissed ? Words("court_curb_dismissed") : null);
        }, enabled: curb == 0, title: Words("court_act_curb"), body: (curb > 0 ? string.Format(Words("court_act_wait"), curb) + "\n" : "") + verdict + "\n" +
            string.Join("\n", weights.Select(weight => (weight.push ? "+ " : "- ") + LM.Get(weight.key) + " ×" + weight.factor.ToString("0.00"))));
    }

    // ───────── 各派 ─────────
    private void DrawFactions(Pane page, float x, float y, float width, float height)
    {
        List<FixedFaction> factions = CourtSystem.Factions(_empire).OrderByDescending(faction => faction.CentralRatio).ToList();
        Pane card = page.Card(x, y, width, height, Words("court_card_title"), "party_affairs", factions.Count.ToString());
        const float step = 86f;
        Pane list = card.Scroll(0f, 0f, card.W + 6f, card.H, factions.Count * step, "affairs_factions");
        for (int i = 0; i < factions.Count; i++)
        {
            FixedFaction faction = factions[i];
            string id = faction.GetID();
            CourtFactionState state = CourtSystem.FactionState(_empire, faction);
            PersonView leader = faction.GetLeaderPerson();
            Pane row = list.Cell(0f, i * step, list.W, step - 6f);
            row.Fill(2f, 2f, 5f, row.H - 4f, ShellArt.ColorOf(faction));
            row.Avatar(leader, 12f, 8f, 64f, faction, () => ShellPeople.Open(leader), _realm);
            row.Text(faction.Name, 86f, 4f, 130f, 24f);
            row.Text(faction.CentralRatio + "%", 218f, 4f, 50f, 24f, ShellColors.Gold);
            row.Hit(86f, 0f, 180f, 30f, () => UIHelper.OpenFactionDetail(faction, _realm), faction.Name, leader.Alive ? leader.Name : null);
            // 圣眷、怨望、资本三条
            float meter = (row.W - 280f) / 3f;
            Meter(row, 272f, meter, "sun", state.favor, ShellColors.For, Words("court_lbl_favor"));
            Meter(row, 272f + meter, meter, "heat_flag", state.grievance, ShellColors.Against, Words("court_lbl_grievance"));
            Meter(row, 272f + 2f * meter, meter, "ingots", state.capital, ShellColors.RingOn, Words("court_lbl_capital"));

            bool office = CourtActions.LeaderOffices(_empire, faction).Count > 0;
            float cell = (row.W - 92f - 12f) / 3f;
            void Button(int slot, string kind, Func<string> run, bool open, string extra)
            {
                int wait = CourtActions.Wait(_empire, id, kind);
                row.Button(Words("court_act_" + kind), 86f + slot * (cell + 5f), 42f, cell, 30f, () => Act(run()), quiet: true, enabled: open && wait == 0,
                    title: Words("court_act_" + kind), body: wait > 0 ? string.Format(Words("court_act_wait"), wait) : extra, size: 15f);
            }
            Button(0, "reward", () => CourtActions.Reward(_empire, faction), true, string.Format(Words("court_act_cost"), CourtActions.RewardCost(_empire)));
            Button(1, "rebuke", () => CourtActions.Rebuke(_empire, faction), true, null);
            Button(2, "dismiss", () => CourtActions.DismissLeader(_empire, faction), office, office ? null : Words("court_act_no_office"));
        }
    }

    private static void Meter(Pane row, float x, float width, string icon, float value, Color32 color, string name)
    {
        row.Icon(icon, x, 4f, 24f);
        row.Bar(x + 27f, 12f, width - 34f, 8f, (Mathf.Clamp01(value / 100f), color));
        row.Hit(x, 0f, width, 30f, null, name, value.ToString("0"));
    }

    // 王国：各派占比与首领，点了看派系
    private void DrawCourtiers(Pane page, float x, float y, float width, float height)
    {
        List<FixedFaction> factions = (_realm.GetRegime()?.GetPlayerFactions() ?? new List<FixedFaction>()).Where(faction => faction != null)
            .OrderByDescending(faction => faction.CentralRatio).ToList();
        Pane card = page.Card(x, y, width, height, LM.Get("court_card_title"), "party_affairs", factions.Count.ToString());
        var shares = factions.Where(faction => faction.CentralRatio > 0)
            .Select(faction => ((float)faction.CentralRatio, ShellArt.ColorOf(faction), ShellArt.Emblem(faction, _realm))).ToList();
        float top = 0f;
        if (shares.Count > 0)
        {
            const int radius = 52;
            float side = (2 * radius + 6) * 2f;
            card.Pie(shares, (card.W - side) / 2f, 0f, radius);
            top = side + 8f;
        }
        const float step = 62f;
        Pane list = card.Scroll(0f, top, card.W + 6f, card.H - top, Mathf.Ceil(factions.Count / 2f) * step, "affairs_factions");
        float half = (list.W - 6f) / 2f;
        for (int i = 0; i < factions.Count; i++)
        {
            FixedFaction faction = factions[i];
            PersonView leader = faction.GetLeaderPerson();
            Pane cell = list.Cell(i % 2 * (half + 6f), i / 2 * step, half, step - 6f);
            cell.Avatar(leader, 5f, 6f, 44f, faction, () => ShellPeople.Open(leader), _realm);
            cell.Text(faction.Name, 56f, 4f, half - 110f, 24f);
            cell.Text(leader.Alive ? leader.Name : LM.Get("office_vacant"), 56f, 28f, half - 110f, 22f, ShellColors.Muted, 14f);
            cell.Text(faction.CentralRatio + "%", half - 52f, 0f, 46f, cell.H, ShellColors.Gold, 16f, TextAnchor.MiddleRight);
            cell.Hit(54f, 0f, half - 54f, cell.H, () => UIHelper.OpenFactionDetail(faction, _realm), faction.Name);
        }
    }

    // ───────── 裁军 ─────────
    private void DrawTroops(Pane page, float top, float height)
    {
        List<CorpsData> idle = CorpsSystem.Of(_realm).Where(corps => corps != null && corps.task is not ("attack" or "defend"))
            .OrderByDescending(corps => corps.strength).ToList();
        Pane card = page.Card(0f, top, page.W, height, LM.Get("fiscal_disband_title"), "military", idle.Count.ToString());
        if (idle.Count == 0)
        {
            card.Text(LM.Get("fiscal_disband_none"), 0f, 0f, card.W, card.H, ShellColors.Muted, 16f, TextAnchor.MiddleCenter);
            return;
        }
        const int columns = 3;
        const float step = 84f;
        Pane list = card.Scroll(0f, 0f, card.W + 6f, card.H, Mathf.Ceil(idle.Count / (float)columns) * step, "affairs_troops");
        float width = (list.W - 8f * (columns - 1)) / columns, most = Mathf.Max(1f, idle[0].strength);
        for (int i = 0; i < idle.Count; i++)
        {
            CorpsData corps = idle[i];
            PersonView general = CorpsSystem.GeneralView(corps);
            City home = World.world.cities.get(corps.home_city_id);
            Pane cell = list.Cell(i % columns * (width + 8f), i / columns * step, width, step - 8f);
            cell.Avatar(general, 8f, 8f, 60f, null, general.Alive ? () => ShellPeople.Open(general) : null);
            cell.Text(CorpsSystem.Name(corps), 76f, 6f, width - 160f, 22f, ShellColors.Gold);
            cell.Text(home?.GetCityName() ?? "", 76f, 28f, width - 160f, 20f, ShellColors.Muted, 14f);
            cell.Bar(76f, 56f, width - 160f, 8f, (corps.strength / most, ShellColors.For));
            cell.Text(((int)corps.strength).ToString(), width - 80f, 6f, 72f, 22f, ShellColors.Text, 16f, TextAnchor.MiddleRight);
            cell.Button(LM.Get("fiscal_disband"), width - 80f, 38f, 72f, 30f, () =>
            {
                bool still = CorpsSystem.Of(_realm).Contains(corps) && corps.task is not ("attack" or "defend");
                if (still) CorpsSystem.Disband(_realm, corps);
                Act(still ? null : "fiscal_disband_busy");
            }, quiet: true, size: 14f);
        }
    }
}
