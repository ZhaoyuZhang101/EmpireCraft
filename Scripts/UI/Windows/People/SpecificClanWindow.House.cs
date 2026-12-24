using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Windows;

// 大族与朝廷(参考稿 c04，用户 2026-12-13 认可)：宗族、豪族、世家是同一族的三等，都在这一个窗口里看。
// 门第页右半：朝廷处置(施加影响，见 GentrySystem.Acts) → 与本朝的恩义、左右着什么；往事的图标与说法也在这里，历朝、族史共用
public partial class SpecificClanWindow
{
    private const int MarkRows = 5;

    // 大事的图标、颜色；右侧结果标签的文案键是 clan_deed_<短名>(没有短名的不贴)
    private static readonly Dictionary<string, (string icon, string hex, string label)> DeedStyles = new()
    {
        ["clan_history_gentry_rise"] = ("ui/icons/iconKingdom", WideKit.Gold, "rise"),
        ["clan_history_gentry_decline"] = ("ui/icons/iconArrowDOWN", WideKit.Red, "decline"),
        ["clan_history_gentry_consort"] = ("ui/icons/iconFamily", WideKit.Gold, "consort"),
        ["clan_history_gentry_relief"] = ("ui/icons/iconMoney", WideKit.Green, "relief"),
        ["clan_history_gentry_feud"] = ("ui/icons/iconAngry", WideKit.Orange, "feud"),
        ["clan_history_gentry_peerage"] = ("ui/icons/godpowers/famous_talents", WideKit.Gold, "peerage"),
        ["clan_history_gentry_adopt"] = ("ui/icons/iconChildren", WideKit.Cyan, "adopt"),
        ["clan_history_gentry_branch"] = ("ui/icons/iconFamily", WideKit.Cyan, "adopt"),
        ["clan_history_gentry_retained"] = ("ui/icons/iconKings", WideKit.Green, "retained"),
        ["clan_history_gentry_sage"] = ("ui/icons/godpowers/famous_talents", WideKit.Gold, "sage"),
        ["clan_history_lineage_fled"] = ("ui/icons/iconArrowDOWN", WideKit.Red, "fled"),
        ["clan_history_lineage_granted"] = ("ui/icons/iconKings", WideKit.Gold, "granted"),
        ["clan_history_lineage_reformed"] = ("ui/icons/iconBooks", WideKit.Cyan, "reformed"),
        ["clan_history_lineage_restored"] = ("ui/icons/iconFamily", WideKit.Green, "restored"),
        ["clan_history_lineage_revise"] = ("ui/icons/iconBooks", WideKit.Cyan, "revise"),
        ["clan_history_lineage_claim"] = ("ui/icons/iconFamily", WideKit.Gold, "claim"),
        ["clan_history_lineage_exposed"] = ("ui/icons/iconArrowDOWN", WideKit.Red, "exposed"),
        ["gentry_cause_enthroned"] = ("ui/icons/iconKings", WideKit.Gold, "enthroned"),
        ["gentry_cause_backed_won"] = ("ui/icons/iconKings", WideKit.Gold, "founding"),
        ["gentry_cause_backed_lost"] = ("ui/icons/iconArrowDOWN", WideKit.Red, "backed_lost"),
        ["gentry_cause_backed"] = ("ui/icons/iconWar", WideKit.Red, "backed"),
        ["gentry_cause_autonomy"] = ("ui/icons/iconWar", WideKit.Red, "autonomy"),
        ["gentry_cause_retainers"] = ("ui/icons/iconArmy", WideKit.Cyan, "retainers"),
        ["gentry_cause_exile"] = ("ui/icons/iconCity", WideKit.Orange, "exile"),
        ["gentry_cause_seat_fell"] = ("ui/icons/iconCityConquered", WideKit.Red, "seat_fell"),
        ["gentry_cause_curbed"] = ("TabSentencing", WideKit.Red, "curbed"),
        ["gentry_cause_suppressed"] = ("TabSentencing", WideKit.Red, "suppressed"),
        ["gentry_cause_courted"] = ("ui/icons/godpowers/bestow_famous_minister", WideKit.Green, "courted"),
        ["gentry_cause_endowed"] = ("ui/icons/godpowers/wealth_layer", WideKit.Green, "endowed"),
        ["gentry_cause_intermarry"] = ("ui/icons/iconFamily", WideKit.Cyan, "intermarry"),
        ["gentry_cause_jinshi"] = ("ui/icons/iconBooks", WideKit.Green, "jinshi"),
        ["gentry_cause_juren"] = ("ui/icons/iconBooks", WideKit.Soft, "juren")
    };

    private static (Sprite icon, string hex, string label) DeedStyle(PersonalHistoryRecord record) =>
        DeedStyles.TryGetValue(record.event_key ?? "", out var style)
            ? (Art(style.icon), style.hex, LM.Get("clan_deed_" + style.label))
            : (ShellArt.Icon("book"), WideKit.Soft, null);

    private static Sprite Art(string path) => SpriteTextureLoader.getSprite(path);

    private static void DeedRow(Pane list, float y, float width, PersonalHistoryRecord record)
    {
        (Sprite icon, string hex, string label) = DeedStyle(record);
        list.TimeRow(y, width, Year(record.timestamp), icon, record.content, ShellColors.Text, tag: label, tagColor: PeopleKit.Tone(hex), dateWidth: 62f);
    }

    private static (string text, Color32 color) StanceText(int stance) =>
        (LM.Get(stance > 0 ? "gentry_stance_loyal" : stance < 0 ? "gentry_stance_estranged" : "gentry_stance_neutral"),
            stance > 0 ? ShellColors.Green : stance < 0 ? ShellColors.Red : ShellColors.Text);

    private static string Signed(float value) => (value >= 0f ? "+" : "−") + Mathf.Abs(value).ToString("0");

    private static Color32 SignColor(float value) => value >= 0.5f ? ShellColors.Green : value <= -0.5f ? ShellColors.Red : ShellColors.Muted;

    private static string Percent(float share) => (share >= 0f ? "+" : "−") + Mathf.RoundToInt(Mathf.Abs(share) * 100f) + "%";

    private List<PersonalHistoryRecord> Deeds() => _sc?.clan_history == null
        ? new List<PersonalHistoryRecord>() : _sc.clan_history.Where(GentrySystem.IsDeed).OrderByDescending(record => record.timestamp).ToList();

    // ───────── 朝廷处置 ─────────
    // 得罪这一家的写红字；办不了的灰着，悬停看缘由
    private void DrawActs(Pane card)
    {
        const int columns = 3;
        int rows = Mathf.Max(1, Mathf.CeilToInt(GentrySystem.Acts.Count / (float)columns));
        float width = (card.W - 6f * (columns - 1)) / columns, height = (card.H - 6f * (rows - 1)) / rows;
        for (int i = 0; i < GentrySystem.Acts.Count; i++)
        {
            GentryAct act = GentrySystem.Acts[i];
            string blocked = act.Blocked(_sc);
            card.Tile(i % columns * (width + 6f), i / columns * (height + 6f), width, height, Art(act.Icon), act.Label,
                blocked == null ? LM.Get(act.Harsh ? "clanw_act_harsh" : "clanw_act_kind") : null, act.Harsh ? ShellColors.Red : ShellColors.Green,
                enabled: blocked == null, action: () => Perform(act), body: act.Title + "\n" + (blocked == null ? act.Hint : LM.Get(blocked)), iconSize: 34f);
        }
    }

    private void Perform(GentryAct act)
    {
        string error = act.Act(_sc);
        WorldTip.showNow(error != null ? LM.Get(error) : string.Format(LM.Get("gentry_act_done"), GentrySystem.JunWang(_sc), act.Title), false, "top", 3f);
        Refresh();
    }

    // ───────── 恩义与左右 ─────────
    // 上半：亲附、中立、离心，和这个数是怎么来的；下半：朝堂席位、郡望之城、改革、所属派系
    private void DrawRegard(Pane card, CompanyRealm realm)
    {
        var rows = new List<(Sprite icon, string label, string value, Color32 color)>();
        float regard = GentrySystem.Regard(_sc, realm);
        (string stance, Color32 tone) = StanceText(GentrySystem.Stance(_sc, realm));
        float favor = GentrySystem.Favor(realm) * GentryBondRules.FavorShare;
        rows.Add((ShellArt.Icon("crown"), LM.Get("clan_regard_favor"), Signed(favor), SignColor(favor)));
        int serving = GentrySystem.InOffice(_sc);
        if (serving > 0)
            rows.Add((ShellArt.Icon("hu"), string.Format(LM.Get("clan_regard_office"), serving), Signed(GentryBondRules.OfficePoints(serving)), ShellColors.Green));
        double now = World.world.getCurWorldTime();
        foreach ((BondMark mark, float value) in GentrySystem.LiveMarks(GentrySystem.BondWith(_sc, realm)).Take(MarkRows))
            rows.Add((ShellArt.Icon(value >= 0f ? "phoenix" : "swords"),
                string.Format(LM.Get("clan_regard_mark"), LM.Get("gentry_bond_" + mark.key), GentrySystem.MarkYears(mark, now)), Signed(value), SignColor(value)));
        int marks = rows.Count;

        int held = GentrySystem.SeatsOf(realm, _sc).Count;
        rows.Add((ShellArt.Icon("diet"), LM.Get(realm.IsEmpire ? "clan_sway_court" : "clan_sway_posts"), $"{held}/{GentrySystem.Picture(realm).seats}",
            held > 0 ? ShellColors.Gold : ShellColors.Muted));
        City seat = GentrySystem.Seat(_sc);
        if (seat != null)
        {
            float tax = GentrySystem.TaxFactor(seat) - 1f;
            if (tax <= -0.005f) rows.Add((ShellArt.Icon("cash_coins"), string.Format(LM.Get("clan_sway_tax"), seat.GetCityName()), Percent(tax), ShellColors.Red));
            if (GentrySystem.FortressOf(seat) == _sc)
                rows.Add((ShellArt.Icon("tower"), string.Format(LM.Get("clan_sway_defence"), seat.GetCityName()), Percent(GentrySystem.FortressFactor(seat) - 1f),
                    ShellColors.Green));
        }
        int retainers = GentrySystem.Retainers(_sc);
        if (retainers > 0) rows.Add((ShellArt.Icon("shield"), LM.Get("clan_pedigree_retainers"), UIHelper.ShortCount(retainers), ShellColors.Orange));
        float resist = GentrySystem.ReformResistance(_sc);
        if (resist >= 0.5f)
            rows.Add((ShellArt.Icon("edict"), LM.Get("clan_sway_reform"), string.Format(LM.Get("clan_sway_reform_value"), resist.ToString("0")), ShellColors.Red));
        FixedFaction faction = GentrySystem.Faction(_sc);
        if (faction != null) rows.Add((ShellArt.Emblem(faction, realm.Core), LM.Get("clan_court_faction"), faction.Name, ShellColors.Text));

        card.Text(stance, 0f, 0f, 70f, 26f, tone, 17f);
        card.Balance(76f, 8f, card.W - 126f, 10f, Mathf.Clamp(regard / 100f, -1f, 1f), ShellColors.For, ShellColors.Against);
        card.Text(Signed(regard), card.W - 44f, 0f, 44f, 26f, tone, 16f, TextAnchor.MiddleRight);
        card.Hit(0f, 0f, card.W, 26f, null, stance, LM.Get("clan_regard_hint"));
        Pane list = card.Scroll(0f, 30f, card.W + 6f, card.H - 30f, rows.Count * 29f + 8f, "clanw_regard");
        float y = 0f;
        for (int i = 0; i < rows.Count; i++)
        {
            if (i == marks)
            {
                list.Fill(0f, y + 2f, list.W, 2f, ShellColors.Rule);
                y += 8f;
            }
            list.Line(0f, y, list.W, rows[i].icon, rows[i].label, rows[i].value, rows[i].color, "");
            y += 29f;
        }
    }
}
