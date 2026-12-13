using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using EmpireCraft.Scripts.UI.Components;
using NeoModLoader.General;
using NeoModLoader.General.UI.Window.Layout;
using NeoModLoader.General.UI.Window.Utils.Extensions;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Windows;

// 大族(参考稿 Tasks/ui-mockups/great-house-1、2，用户 2026-12-13 认可)：宗族、豪族、世家是同一族的三等，都在这一个窗口里看。
//   总览上半：走到哪一等、差什么(DrawLadder) → 与本朝的恩义 | 左右着什么 → 最近做过 → 施加影响(GentrySystem.Acts)；
//   与王朝：历朝各一张卡——起止、亲疏、在那一朝的中枢、后妃、世爵、抄没，和那一朝里做过的事(GentrySystem.Bonds)
public partial class SpecificClanWindow
{
    private const int RecentDeeds = 3, DynastyDeeds = 8, MarkRows = 5;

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
            : (Icon("iconWorldLog", "iconClock"), WideKit.Soft, null);

    private static Sprite Art(string path) => SpriteTextureLoader.getSprite(path);

    private static void AddDeedRow(AutoVertLayoutGroup card, float width, int index, PersonalHistoryRecord record)
    {
        (Sprite icon, string hex, string label) = DeedStyle(record);
        card.AddTimelineRow(width, index, Year(record.timestamp), record.content, WideKit.Soft, dateWidth: 34f, icon: icon, tag: label, tagHex: hex);
    }

    private static (string text, string hex) StanceText(int stance) =>
        (LM.Get(stance > 0 ? "gentry_stance_loyal" : stance < 0 ? "gentry_stance_estranged" : "gentry_stance_neutral"),
            stance > 0 ? WideKit.Green : stance < 0 ? WideKit.Red : WideKit.Value);

    private static string Signed(float value) => (value >= 0f ? "+" : "−") + Mathf.Abs(value).ToString("0");

    private static string SignHex(float value) => value >= 0.5f ? WideKit.Green : value <= -0.5f ? WideKit.Red : WideKit.Muted;

    // ───────── 总览上半 ─────────
    private void DrawHouse(AutoVertLayoutGroup page)
    {
        DrawLadder(page);
        if (!GentrySystem.IsLanded(_sc)) return;
        CompanyRealm realm = GentrySystem.RealmOf(_sc);
        if (realm != null && !GentrySystem.IsRoyal(_sc, realm))
        {
            var columns = page.BeginColumns(PageWidth);
            DrawRegard(columns.BeginColumnCard(UIHelper.PageColumnWidth, string.Format(LM.Get("clan_card_regard"), realm.ShortName),
                WideKit.Gold, null, "ui/icons/iconKings"), realm);
            DrawSway(columns.BeginColumnCard(UIHelper.PageColumnWidth, LM.Get("clan_card_sway"), WideKit.Gold, null, "ui/icons/iconCity"), realm);
        }
        DrawRecent(page);
        DrawActs(page);
    }

    // 宗族 → 豪族 → 世家：到了哪一等，下一等差什么
    private void DrawLadder(AutoVertLayoutGroup page)
    {
        var card = page.BeginCard(PageWidth, LM.Get("clan_card_ladder"), WideKit.Gold, null, "ui/icons/iconClan");
        bool great = _sc.gentry, landed = GentrySystem.IsLanded(_sc);
        float pedigree = GentrySystem.Pedigree(_sc);
        (float years, int cities, bool office) = GentrySystem.HouseProgress(_sc);
        int met = (years >= GentryHouseRules.HouseYears ? 1 : 0) + (cities >= GentryHouseRules.HouseCities ? 1 : 0) +
                  (office ? 1 : 0) + (pedigree >= GentryHouseRules.HouseEnter ? 1 : 0);
        bool noble = GentrySystem.IsNobility(_sc);
        string Hex(bool reached, bool current) => current ? WideKit.Gold : reached ? WideKit.Green : WideKit.Muted;
        card.AddGateRow(PageWidth,
            (LM.Get("clan_ladder_clan"), LM.Get("clan_ladder_clan_rule"), true,
                string.Format(LM.Get("clan_ladder_clan_value"), Generations(), UIHelper.ShortCount(_living.Count)), Hex(true, !landed), 1f),
            (GentrySystem.Term("gentry_word_local", _sc), string.Format(LM.Get("clan_ladder_local_rule"), GentrySystem.EnterAt), landed,
                string.Format(LM.Get("clan_ladder_local_value"), Mathf.RoundToInt(pedigree)), Hex(landed, landed && !great),
                pedigree / GentrySystem.EnterAt),
            noble ? (GentrySystem.Term("gentry_word_house", _sc), LM.Get("noble_ladder_rule"), great,
                great ? GentrySystem.GradeName(_sc) : LM.Get("noble_ladder_none"), Hex(great, great), great ? 1f : 0f)
            : (GentrySystem.Term("gentry_word_house", _sc), string.Format(LM.Get("clan_ladder_house_rule"), GentryHouseRules.HouseYears,
                    GentryHouseRules.HouseCities, GentryHouseRules.HouseEnter), great,
                string.Format(LM.Get("clan_ladder_house_value"), Mathf.RoundToInt(years), cities,
                    LM.Get(office ? "clan_ladder_office" : "clan_ladder_no_office")), Hex(great, great), great ? 1f : met / 4f));
    }

    // 与本朝：亲附、中立、离心，和这个数是怎么来的
    private void DrawRegard(AutoVertLayoutGroup card, CompanyRealm realm)
    {
        float width = UIHelper.PageColumnWidth, regard = GentrySystem.Regard(_sc, realm);
        (string text, string hex) = StanceText(GentrySystem.Stance(_sc, realm));
        card.AddMeterRow(width, 0, text, hex, regard, 100f, Signed(regard), hex, nameWidth: 26f, textWidth: 24f);
        int index = 1;
        float favor = GentrySystem.Favor(realm) * GentryBondRules.FavorShare;
        card.AddScoreRow(width, index++, Art("ui/icons/iconKingdom"), LM.Get("clan_regard_favor"), Signed(favor), SignHex(favor));
        int serving = GentrySystem.InOffice(_sc);
        if (serving > 0)
            card.AddScoreRow(width, index++, Art("ui/icons/godpowers/bestow_famous_minister"), string.Format(LM.Get("clan_regard_office"), serving),
                Signed(GentryBondRules.OfficePoints(serving)), WideKit.Green);
        double now = World.world.getCurWorldTime();
        foreach ((BondMark mark, float value) in GentrySystem.LiveMarks(GentrySystem.BondWith(_sc, realm)).Take(MarkRows))
            card.AddScoreRow(width, index++, Art(value >= 0f ? "ui/icons/iconArrowUP" : "ui/icons/iconArrowDOWN"),
                string.Format(LM.Get("clan_regard_mark"), LM.Get("gentry_bond_" + mark.key), GentrySystem.MarkYears(mark, now)), Signed(value), SignHex(value));
        card.AddParagraph(width, LM.Get("clan_regard_hint"), 6, WideKit.Muted);
    }

    // 左右着什么：朝堂、郡望之城、改革
    private void DrawSway(AutoVertLayoutGroup card, CompanyRealm realm)
    {
        float width = UIHelper.PageColumnWidth;
        int index = 0, held = GentrySystem.SeatsOf(realm, _sc).Count;
        card.AddScoreRow(width, index++, Art("ui/icons/godpowers/bestow_famous_minister"), LM.Get(realm.IsEmpire ? "clan_sway_court" : "clan_sway_posts"),
            $"{held}/{GentrySystem.Picture(realm).seats}", held > 0 ? WideKit.Gold : WideKit.Muted);
        City seat = GentrySystem.Seat(_sc);
        if (seat != null)
        {
            float tax = GentrySystem.TaxFactor(seat) - 1f;
            if (tax <= -0.005f)
                card.AddScoreRow(width, index++, Art("ui/icons/iconMoney"), string.Format(LM.Get("clan_sway_tax"), seat.GetCityName()),
                    Percent(tax), WideKit.Red);
            if (GentrySystem.FortressOf(seat) == _sc)
                card.AddScoreRow(width, index++, Art("ui/icons/iconArmyDefenders"), string.Format(LM.Get("clan_sway_defence"), seat.GetCityName()),
                    Percent(GentrySystem.FortressFactor(seat) - 1f), WideKit.Green);
        }
        int retainers = GentrySystem.Retainers(_sc);
        if (retainers > 0)
            card.AddScoreRow(width, index++, Art("ui/icons/iconArmy"), LM.Get("clan_pedigree_retainers"), UIHelper.ShortCount(retainers), WideKit.Orange);
        float resist = GentrySystem.ReformResistance(_sc);
        if (resist >= 0.5f)
            card.AddScoreRow(width, index++, Art("ui/icons/iconBooks"), LM.Get("clan_sway_reform"),
                string.Format(LM.Get("clan_sway_reform_value"), resist.ToString("0")), WideKit.Red);
        FixedFaction faction = GentrySystem.Faction(_sc);
        if (faction != null)
            card.AddScoreRow(width, index++, Art("ui/icons/iconPlotList"), LM.Get("clan_court_faction"), faction.Name, WideKit.Value);
        if (index == 1) card.AddParagraph(width, LM.Get("clan_sway_none"), 6, WideKit.Muted);
    }

    private static string Percent(float share) => (share >= 0f ? "+" : "−") + Mathf.RoundToInt(Mathf.Abs(share) * 100f) + "%";

    private List<PersonalHistoryRecord> Deeds() => _sc?.clan_history == null
        ? new List<PersonalHistoryRecord>() : _sc.clan_history.Where(GentrySystem.IsDeed).OrderByDescending(record => record.timestamp).ToList();

    private void DrawRecent(AutoVertLayoutGroup page)
    {
        List<PersonalHistoryRecord> deeds = Deeds();
        var card = page.BeginCard(PageWidth, LM.Get("clan_card_recent"), WideKit.Gold,
            deeds.Count > RecentDeeds ? string.Format(LM.Get("clan_recent_all"), deeds.Count) : null, "ui/icons/iconWorldLog");
        if (deeds.Count == 0) card.AddParagraph(PageWidth, LM.Get("clan_chronicle_empty"), 6, WideKit.Muted);
        int index = 0;
        foreach (PersonalHistoryRecord record in deeds.Take(RecentDeeds)) AddDeedRow(card, PageWidth, index++, record);
        UIHelper.MakeClickable(card.gameObject, () => Go(Page.Chronicle));
    }

    // 施加影响：两列；办不了的写明缘由、按钮灰着
    private void DrawActs(AutoVertLayoutGroup page)
    {
        const float height = 25f, gap = UIHelper.CardGap;
        var card = page.BeginCard(PageWidth, LM.Get("clan_card_acts"), WideKit.Gold, null, "ui/icons/iconKings");
        float inner = PageWidth - 12f, width = (inner - gap) / 2f;
        for (int start = 0; start < GentrySystem.Acts.Count; start += 2)
        {
            var row = card.BeginColumns(inner);
            foreach (GentryAct act in GentrySystem.Acts.Skip(start).Take(2))
            {
                GentryAct target = act;
                string blocked = act.Blocked(_sc);
                var cell = row.BeginHoriGroup(new Vector2(width, height), TextAnchor.MiddleLeft, 3, new RectOffset(3, 3, 0, 0));
                UIHelper.AddInsetBackground(cell, new Vector2(width, height));
                UIHelper.AddLayoutIcon(cell.transform, Art(act.Icon), 14f);
                float button = Mathf.Ceil(UIHelper.EstimateTextWidth(act.Label, 6)) + 10f, textWidth = width - 6f - 14f - 6f - button;
                var lines = cell.BeginVertGroup(new Vector2(textWidth, height), pSpacing: 0, pAlignment: TextAnchor.MiddleLeft,
                    pPadding: new RectOffset(0, 0, 0, 0));
                lines.AddTextIntoVertLayout(act.Title.ColorString(blocked == null ? WideKit.Gold : WideKit.Soft), true, TextAnchor.MiddleLeft,
                    new Vector2(textWidth, 11f)).UseFixedFontSize(7, HorizontalWrapMode.Overflow);
                var hint = lines.AddTextIntoVertLayout((blocked == null ? act.Hint : LM.Get(blocked)).ColorString(blocked == null ? WideKit.Muted : WideKit.Orange),
                    true, TextAnchor.MiddleLeft, new Vector2(textWidth, 9f));
                hint.UseFixedFontSize(6, HorizontalWrapMode.Overflow);
                HoverMarqueeText.Attach(hint);
                cell.AddPixelButton(act.Label, act.Harsh ? WideKit.ButtonTone.Red : WideKit.ButtonTone.Gold, () => Perform(target), blocked == null);
            }
        }
    }

    private void Perform(GentryAct act)
    {
        string error = act.Act(_sc);
        WorldTip.showNow(error != null ? LM.Get(error) : string.Format(LM.Get("gentry_act_done"), GentrySystem.JunWang(_sc), act.Title), false, "top", 3f);
        Refresh();
    }

    // ───────── 与王朝 ─────────
    private void DrawDynasties(AutoVertLayoutGroup page)
    {
        List<GentryBond> bonds = _sc.bonds ?? new List<GentryBond>();
        page.AddPageHeader(PageWidth, LM.Get("clan_page_dynasties"), string.Format(LM.Get("clan_dynasties_chip"), bonds.Count));
        if (bonds.Count == 0)
        {
            page.AddEmptyCard(PageWidth, LM.Get(GentrySystem.IsLanded(_sc) ? "clan_dynasties_waiting" : "clan_dynasties_none"));
            return;
        }
        ILookup<GentryBond, PersonalHistoryRecord> deeds = Deeds().ToLookup(record => GentrySystem.BondAt(_sc, record.timestamp, record.empire_id));
        foreach (GentryBond bond in bonds.OrderByDescending(bond => bond.Active).ThenByDescending(bond => bond.until)) DrawDynasty(page, bond, deeds[bond].ToList());
    }

    private void DrawDynasty(AutoVertLayoutGroup page, GentryBond bond, List<PersonalHistoryRecord> deeds)
    {
        CompanyRealm realm = bond.Active ? GentrySystem.RealmOf(bond) : null;
        float regard = realm != null && GentrySystem.BondWith(_sc, realm) == bond ? GentrySystem.Regard(_sc, realm) : GentrySystem.Regard(bond);
        // 做过独立王国的一朝，出仕的也有城守
        bool local = bond.kingdom_id >= 0;
        (string stance, string hex) = StanceText(GentryBondRules.Stance(regard));
        // 亲疏后面跟分量最重的那一桩
        BondMark chief = GentrySystem.LiveMarks(bond).Select(entry => entry.mark).FirstOrDefault();
        if (chief != null) stance += "·" + LM.Get("gentry_bond_" + chief.key);
        var card = page.BeginPanel(PageWidth, gold: bond.Active);
        card.AddCardHead(PageWidth, Art("ui/icons/iconKingdom"), bond.name, WideKit.Gold,
            bond.Active ? string.Format(LM.Get("clan_dynasty_now"), Year(bond.since)) : string.Format(LM.Get("clan_dynasty_span"), Year(bond.since), Year(bond.until)),
            (stance, hex));
        var tags = card.BeginButtonStrip(PageWidth);
        int count = 0;
        void Tag(bool shown, string text, string tone)
        {
            if (!shown) return;
            tags.AddTag(text, tone);
            count++;
        }
        Tag(bond.court.Count > 0, string.Format(LM.Get(local ? "clan_dynasty_posts" : "clan_dynasty_court"), bond.court.Count), WideKit.Cyan);
        Tag(bond.consorts > 0, string.Format(LM.Get("clan_dynasty_consorts"), bond.consorts), WideKit.Gold);
        Tag(!string.IsNullOrEmpty(bond.peerage), bond.peerage, WideKit.Gold);
        Tag(bond.seizures > 0, string.Format(LM.Get("clan_dynasty_seizures"), bond.seizures), WideKit.Red);
        Tag(count == 0, LM.Get(local ? "clan_dynasty_plain_posts" : "clan_dynasty_plain"), WideKit.Muted);
        int index = 0;
        foreach (PersonalHistoryRecord record in deeds.Take(DynastyDeeds)) AddDeedRow(card, PageWidth, index++, record);
        if (deeds.Count == 0) card.AddParagraph(PageWidth, LM.Get("clan_dynasty_quiet"), 6, WideKit.Muted);
        else if (deeds.Count > DynastyDeeds)
            card.AddParagraph(PageWidth, string.Format(LM.Get("clan_chronicle_more"), deeds.Count - DynastyDeeds), 6, WideKit.Muted);
    }
}
