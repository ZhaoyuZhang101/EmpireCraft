using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Shell.Pages;

// 王位·联姻(参考稿 heirs03，用户 2026-12-27 认可)：同出一家的各国连成一片，金线是同奉一君，虚线是联姻；
// 右边是各家王朝君临几国、本家与外国的婚事
public sealed partial class ThronePage
{
    private const int MaxFamily = 5, MaxTies = 6;
    private static readonly Color32 FamilyLand = ShellColors.Hex(0x5F3328), Thread = ShellColors.Hex(0xC9CCBE);

    // 翻到这一页时算一遍(见 Draw)，页首和各张卡共用
    private List<Kingdom> _family, _partners;
    private List<HeirLine.Couple> _couples;

    private void ReadTies()
    {
        _family = HeirLine.FamilyRealms(_realm);
        _couples = HeirLine.Couples(_realm);
        _partners = Partners(_realm, _couples);
    }

    private void DrawTies(Pane page, float top)
    {
        const float side = 320f;
        List<Kingdom> family = _family, partners = _partners.Where(realm => !_family.Contains(realm)).ToList();
        List<HeirLine.Couple> couples = _couples;
        DrawGraph(page.Card(0f, top, page.W - side - Gap, page.H - top, H("ties"), "envoy", H("ties_note")), family, partners, couples);
        float x = page.W - side, height = page.H - top, upper = Mathf.Round(height * 0.42f);
        List<HeirLine.House> houses = HeirLine.Houses(family.Concat(partners));
        DrawHouses(page.Card(x, top, side, upper, H("houses"), "west_crown", null), houses);
        // 西方王国：婚事底下留一条，办比武、去朝圣(见 ChivalrySystem、RelicSystem)；再上一条编法典(见 JusticeSystem)
        bool pilgrim = RelicSystem.Applies(_realm);
        float tourney = ChivalrySystem.Applies(_realm) ? 34f + Gap : 0f, half = (side - Gap) / 2f;
        if (tourney > 0f) DrawTourney(page, x, page.H - 34f, pilgrim ? half : side);
        if (tourney > 0f && pilgrim) DrawPilgrim(page, x + half + Gap, page.H - 34f, half);
        if (JusticeSystem.Applies(_realm))
        {
            DrawCode(page, x, page.H - 34f - tourney, side);
            tourney += 34f + Gap;
        }
        // 种姓文明：向婆罗门大布施(见 CasteSystem)
        if (CasteSystem.CanPatronize(_realm))
        {
            DrawEndow(page, x, page.H - 34f - tourney, side);
            tourney += 34f + Gap;
        }
        DrawMatches(page.Card(x, top + upper + Gap, side, height - upper - Gap - tourney, H("matches"), "phoenix", H("people", couples.Count)), couples, West);
    }

    private void DrawTourney(Pane page, float x, float y, float width)
    {
        string blocked = ChivalrySystem.TourneyBlocker(_realm), title = LM.Get("tourney_hold");
        page.Button(title, x, y, width, 34f, () =>
        {
            if (ChivalrySystem.HoldTourney(_realm)) _redraw();
        }, true, blocked == null, title, blocked != null ? LM.Get(blocked) : string.Format(LM.Get("tourney_hold_tip"), MoneyDisplay.Format(ChivalrySystem.TourneyCost(_realm))), 14f);
    }

    private void DrawEndow(Pane page, float x, float y, float width)
    {
        string blocked = CasteSystem.EndowBlocker(_realm), title = LM.Get("caste_endow");
        page.Button(title, x, y, width, 34f, () =>
        {
            if (CasteSystem.Endow(_realm)) _redraw();
        }, true, blocked == null, title, blocked != null ? LM.Get(blocked)
            : string.Format(LM.Get("caste_endow_tip"), MoneyDisplay.Format(CasteSystem.EndowCost(_realm)), Mathf.RoundToInt(CasteRules.Config.endow_favor)), 14f);
    }

    private void DrawPilgrim(Pane page, float x, float y, float width)
    {
        string blocked = RelicSystem.TripBlocker(_realm), title = LM.Get("pilgrim_go"), away = RelicSystem.TripText(_realm);
        page.Button(title, x, y, width, 34f, () =>
        {
            if (RelicSystem.Depart(_realm)) _redraw();
        }, true, blocked == null, title, away ?? (blocked != null ? LM.Get(blocked)
            : string.Format(LM.Get("pilgrim_go_tip"), RelicSystem.Goal(_realm).city?.GetCityName(), MoneyDisplay.Format(RelicSystem.TripCost(_realm)))), 14f);
    }

    private void DrawCode(Pane page, float x, float y, float width)
    {
        string blocked = JusticeSystem.DraftBlocker(_realm), title = LM.Get("justice_draft");
        page.Button(title, x, y, width, 34f, () =>
        {
            if (JusticeSystem.Begin(_realm)) _redraw();
        }, true, blocked == null, title, blocked != null ? LM.Get(blocked) + "\n" + JusticeSystem.Text(_realm)
            : string.Format(LM.Get("justice_draft_tip"), MoneyDisplay.Format(JusticeSystem.DraftCost(_realm)), JusticeRules.Config.draft_years), 14f);
    }

    // 婚约没过期的，和两家眼下有夫妻的
    private static List<Kingdom> Partners(Kingdom kingdom, List<HeirLine.Couple> couples) =>
        World.world.kingdoms.list.Where(realm => HeirLine.Alive(realm) && realm != kingdom && RoyalMarriageSystem.PactLeft(kingdom, realm) > 0)
            .Concat(couples.Select(couple => couple.Realm)).Distinct().OrderByDescending(realm => RoyalMarriageSystem.PactLeft(kingdom, realm)).ThenBy(realm => realm.id).ToList();

    private void DrawGraph(Pane card, List<Kingdom> family, List<Kingdom> partners, List<HeirLine.Couple> couples)
    {
        const float foot = 34f;
        float width = card.W, height = card.H - foot, middleX = width * (family.Count > 1 && partners.Count > 0 ? 0.47f : 0.5f), middleY = height * 0.52f;
        float reachX = Mathf.Min(middleX, width - middleX) - 74f, reachY = height / 2f - 76f;
        var spots = new Dictionary<Kingdom, Vector2> { [_realm] = new(middleX, middleY) };
        void Spread(List<Kingdom> realms, float from, float to, bool ring)
        {
            for (int i = 0; i < realms.Count; i++)
            {
                float angle = (ring ? from + (to - from) * i / realms.Count : realms.Count == 1 ? (from + to) / 2f : Mathf.Lerp(from, to, i / (realms.Count - 1f))) * Mathf.Deg2Rad;
                spots[realms[i]] = new Vector2(middleX + Mathf.Cos(angle) * reachX, middleY + Mathf.Sin(angle) * reachY);
            }
        }
        List<Kingdom> kin = family.Where(realm => realm != _realm).Take(MaxFamily).ToList(), others = partners.Take(MaxTies).ToList();
        if (kin.Count > 0) Spread(kin, 118f, 242f, others.Count == 0 && kin.Count > 3);
        if (others.Count > 0) Spread(others, kin.Count == 0 ? -90f : -68f, kin.Count == 0 ? 270f : 68f, kin.Count == 0);

        var canvas = new SceneCanvas(width, height, SceneCanvas.Rgb(38, 42, 34));
        Vector2 Half(Kingdom realm) => spots[realm] / 2f;
        // 一家之国：各国脚下一团底色，彼此连成一片
        if (kin.Count > 0)
        {
            Vector2 heart = Half(_realm);
            for (int i = 0; i < kin.Count; i++)
            {
                Vector2 at = Half(kin[i]);
                canvas.Oval(at.x, at.y, 33f, 33f, FamilyLand);
                canvas.Line(heart.x, heart.y, at.x, at.y, FamilyLand, 31);
                if (i > 0) canvas.Shape(FamilyLand, heart, Half(kin[i - 1]), at);
            }
            canvas.Oval(heart.x, heart.y, 33f, 33f, FamilyLand);
        }
        PersonView ruler = _realm.RulerPerson();
        foreach (Kingdom realm in kin.Where(realm => KingdomRulers.IsRulerOf(ruler, realm))) canvas.Line(Half(_realm).x, Half(_realm).y, Half(realm).x, Half(realm).y, ShellColors.Gold, 3);
        List<Kingdom> all = spots.Keys.ToList();
        for (int i = 0; i < all.Count; i++)
            for (int j = i + 1; j < all.Count; j++)
                if (RoyalMarriageSystem.PactLeft(all[i], all[j]) > 0 || i == 0 && others.Contains(all[j]))
                    canvas.Dashes(Half(all[i]).x, Half(all[i]).y, Half(all[j]).x, Half(all[j]).y, Thread);
        Pane stage = canvas.Place(card, 0f, 0f, width, height);

        // 线上的小牌：谁嫁谁、婚约还余几年
        foreach (Kingdom realm in others)
        {
            HeirLine.Couple couple = couples.FirstOrDefault(item => item.Realm == realm);
            int left = RoyalMarriageSystem.PactLeft(_realm, realm);
            Vector2 at = Vector2.Lerp(spots[_realm], spots[realm], 0.55f);
            string years = left > 0 ? H("pact_left", left) : H("pact_over");
            // 名牌底色是半透的，线从正中穿过，年数那行先垫实
            float room = Mathf.Min(132f, Pane.TextWidth(years, 12f) + 10f);
            if (couple != null) stage.Fill(at.x - room / 2f, at.y - 1f, room, 16f, ShellColors.Trough);
            stage.Plate(at.x, at.y - 20f, 132f, couple == null ? years : couple.Ours.name + " — " + couple.Theirs.name, couple == null ? null : years, lineColor: ShellColors.Muted, size: 14f,
                tip: couple == null ? H("pact_tip") : Pairing(couple) + "\n" + years);
        }
        foreach (KeyValuePair<Kingdom, Vector2> spot in spots)
        {
            Kingdom realm = spot.Key;
            float size = realm == _realm ? 72f : 58f, tall = size * 86f / 120f;
            UnityEngine.Events.UnityAction open = realm == _realm ? null : () => Windows.KingdomOverviewWindow.Open(realm, Id);
            stage.Flag(realm, spot.Value.x - size / 2f, spot.Value.y - tall, size, open);
            stage.Plate(spot.Value.x, spot.Value.y + 3f, 128f, realm.GetKingdomName(), null, realm == _realm, action: open);
        }
        if (family.Count > 1)
        {
            string name = Dynasty(KingdomRulers.HouseOf(_realm)), sum = H("one_house", family.Count);
            float wide = 52f + Pane.TextWidth(name, 18f) + Pane.TextWidth(sum, 14f) + 16f;
            stage.Fill(16f, 14f, wide, 38f, FamilyLand);
            stage.Outline(16f, 14f, wide, 38f, ShellColors.Edge);
            stage.Icon("west_crown", 24f, 19f);
            stage.Text(name, 58f, 18f, Pane.TextWidth(name, 18f) + 4f, 30f, ShellColors.Gold, 18f);
            stage.Text(sum, wide - Pane.TextWidth(sum, 14f) + 4f, 18f, Pane.TextWidth(sum, 14f) + 4f, 30f, ShellColors.Text, 14f);
        }
        else if (others.Count == 0)
            stage.Text(H("ties_none"), 0f, middleY + 60f, width, 26f, ShellColors.Muted, 15f, TextAnchor.MiddleCenter);
        float x = 6f, line = height + 10f;
        void Legend(string text, global::System.Action<float> mark, float wide)
        {
            mark(x);
            card.Text(text, x + wide + 7f, line, Pane.TextWidth(text, 14f) + 4f, 22f, ShellColors.Text, 14f);
            x += wide + 7f + Pane.TextWidth(text, 14f) + 22f;
        }
        Legend(H("legend_crown"), at => card.Fill(at, line + 8f, 24f, 5f, ShellColors.Gold), 24f);
        Legend(H("legend_match"), at =>
        {
            for (int i = 0; i < 3; i++) card.Fill(at + i * 9f, line + 9f, 6f, 3f, Thread);
        }, 24f);
        Legend(H("legend_house"), at => card.Fill(at, line + 3f, 16f, 16f, FamilyLand), 16f);
        if (partners.Count > others.Count || family.Count - 1 > kin.Count)
            card.Text("+" + (partners.Count - others.Count + family.Count - 1 - kin.Count), card.W - 60f, line, 56f, 22f, ShellColors.Muted, 14f, TextAnchor.MiddleRight);
    }

    // 只取姓氏：家族名里的"宗族"二字不带进王朝名
    private static string Dynasty(SpecificClan clan) => clan == null ? "" : H("dynasty", clan.GetDisplayName().Replace(LM.Get("specific_clan"), "").Trim());

    private static string Pairing(HeirLine.Couple couple) =>
        couple.Ours.name + " — " + couple.Theirs.name + "\n" + H("born_of", couple.Theirs.name, couple.Realm.GetKingdomName());

    // 各家王朝：君临几国，多的在前，本家描金
    private void DrawHouses(Pane card, List<HeirLine.House> houses)
    {
        SpecificClan own = KingdomRulers.HouseOf(_realm);
        List<HeirLine.House> sorted = houses.OrderByDescending(house => SpecificClanManager.SameLineage(house.Clan, own)).ThenByDescending(house => house.Realms.Count).ToList();
        if (sorted.Count == 0)
        {
            card.Empty("west_crown", H("vacant"));
            return;
        }
        (Pane list, float row) = Rows(card, sorted.Count, "heirs_houses", 66f);
        for (int i = 0; i < sorted.Count; i++)
        {
            HeirLine.House house = sorted[i];
            bool mine = i == 0 && SpecificClanManager.SameLineage(house.Clan, own);
            Pane cell = list.Cell(0f, i * row, list.W, row - 7f, mine);
            float middle = cell.H / 2f;
            cell.Fill(0f, 0f, 5f, cell.H, mine ? Tones[0] : Tones[1]);
            cell.Avatar(house.Head, 14f, middle - 23f, 46f, null, () => ShellPeople.Open(house.Head), house.Realms[0]);
            int flags = Mathf.Min(3, house.Realms.Count);
            float right = flags * 33f + (house.Realms.Count > 3 ? 26f : 8f);
            cell.Text(house.Clan.GetDisplayName(), 70f, middle - 23f, cell.W - 74f - right, 23f, mine ? ShellColors.Gold : ShellColors.Text, 15f);
            cell.Text(house.Realms.Count > 1 ? H("one_house", house.Realms.Count) : house.Realms[0].GetKingdomName(), 70f, middle + 1f, cell.W - 74f - right, 20f, ShellColors.Muted, 13f);
            DrawFlags(cell, house.Realms, cell.W - right - 6f, middle - 11f, right, 30f);
        }
    }

    // 本家与外国王室的夫妻。hopes：写他们的子女在对方那一国排第几(西方)，不然写互不相侵几年(和亲之后裔不入继)
    private void DrawMatches(Pane card, List<HeirLine.Couple> couples, bool hopes)
    {
        if (couples.Count == 0)
        {
            card.Empty("phoenix", H("matches_none"));
            return;
        }
        (Pane list, float row) = Rows(card, couples.Count, "heirs_matches", 66f, 104f);
        var lines = new Dictionary<Kingdom, List<HeirLine.Entry>>();
        for (int i = 0; i < couples.Count; i++)
        {
            HeirLine.Couple couple = couples[i];
            Pane cell = list.Cell(0f, i * row, list.W, row - 7f);
            float middle = cell.H / 2f;
            PersonView ours = PersonView.Of(couple.Ours), theirs = PersonView.Of(couple.Theirs);
            cell.Avatar(ours, 8f, middle - 20f, 40f, null, () => ShellPeople.Open(ours), _realm);
            cell.Fill(52f, middle - 1f, 14f, 3f, ShellColors.Gold);
            cell.Avatar(theirs, 70f, middle - 20f, 40f, null, () => ShellPeople.Open(theirs), couple.Realm);
            cell.Text(couple.Realm.GetKingdomName(), 118f, middle - 22f, cell.W - 170f, 22f, ShellColors.Text, 15f);
            string note;
            Color32 color = ShellColors.Muted;
            if (!hopes)
            {
                int left = RoyalMarriageSystem.PactLeft(_realm, couple.Realm);
                note = left > 0 ? H("truce", left) : H("pact_over");
                if (left > 0) color = ShellColors.Green;
            }
            else
            {
                if (!lines.TryGetValue(couple.Realm, out List<HeirLine.Entry> line)) lines[couple.Realm] = line = HeirLine.Of(couple.Realm);
                var children = new HashSet<long>(couple.Ours.children ?? new List<long>());
                HeirLine.Entry child = line.FirstOrDefault(entry => children.Contains(entry.Identity.id));
                bool any = children.Select(SpecificClanManager.getPerson).Any(person => person?.is_alive == true);
                note = child != null ? H("child_rank", child.Rank) : H(any ? "child_far" : "child_none");
                if (child is { Rank: <= 3 }) color = ShellColors.Gold;
            }
            cell.Text(note, 118f, middle + 1f, cell.W - 170f, 20f, color, 13f);
            cell.Flag(couple.Realm, cell.W - 46f, middle - 13f, 38f, () => Windows.KingdomOverviewWindow.Open(couple.Realm, Id));
            cell.Hit(116f, 0f, cell.W - 166f, cell.H, () => ShellPeople.Open(theirs), couple.Realm.GetKingdomName(), Pairing(couple) + "\n" + note);
        }
    }
}
