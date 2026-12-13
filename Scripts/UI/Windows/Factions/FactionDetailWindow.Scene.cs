using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Windows;

// 派系成员·楼阁(参考稿 f02)：顶层首领，二层在朝，底层地方，没有官职的站在阶下，门外是招揽得来的人。屋子照本国文化的样子
public partial class FactionDetailWindow
{
    private const int CourtSeats = 4, LocalSeats = 5, YardSeats = 3;

    private bool _listed;

    private void ShowMembers(bool listed)
    {
        _listed = listed;
        _turn = 0;
        Refresh();
    }

    private void SearchMember(Pane page, float x) => page.Search(x, 0f, 170f, _search, LM.Get("faction_search_person"), value =>
    {
        _search = value ?? "";
        _turn = 0;
        Refresh();
    });

    private void DrawPavilion(Pane page)
    {
        PersonView leader = _faction.GetLeaderPerson();
        List<PersonView> all = _faction.MemberViews.Where(person => person.Alive).OrderByDescending(FactionPeople.Performance).ToList();
        float top = RealmShell.Head(page, NoChips, ("people", all.Count.ToString(), ShellColors.Text, LM.Get("label_member_count")),
            ("hu", all.Count(person => person.IsOnOffice()).ToString(), ShellColors.Gold, LM.Get("faction_members_in_office")));
        SearchMember(page, 14f + page.Chips(0f, 0f, (LM.Get("scene_pavilion"), true, null), (LM.Get("scene_roster"), false, () => ShowMembers(true))));
        string wanted = _search.Trim();
        List<PersonView> rest = all.Where(person => (!leader.Exists || person.Id != leader.Id) &&
            (wanted.Length == 0 || person.Name.IndexOf(wanted, StringComparison.OrdinalIgnoreCase) >= 0)).ToList();
        List<PersonView> court = rest.Where(person => person.IsOnOffice() && person.GetOffice()?.is_local != true).ToList();
        List<PersonView> local = rest.Where(person => person.IsOnOffice() && person.GetOffice()?.is_local == true).ToList();
        List<PersonView> yard = rest.Where(person => !person.IsOnOffice()).ToList();
        _recruits ??= AddFactionMemberWindow.Candidates(_faction).Take(12).ToList();
        List<PersonView> outside = _recruits.Where(person => person.Alive && !_faction.IsMember(person.Id)).Take(3).ToList();
        int pages = Mathf.Max(1, Mathf.CeilToInt(Mathf.Max(court.Count / (float)CourtSeats, local.Count / (float)LocalSeats, yard.Count / (float)YardSeats)));
        _turn = Mathf.Clamp(_turn, 0, pages - 1);
        court = court.Skip(_turn * CourtSeats).Take(CourtSeats).ToList();
        local = local.Skip(_turn * LocalSeats).Take(LocalSeats).ToList();
        yard = yard.Skip(_turn * YardSeats).Take(YardSeats).ToList();

        float tall = page.H - top, wide = page.W - SceneParts.SideLeft;
        Color32 color = ShellArt.ColorOf(_faction);
        Pane stage = Pavilion(tall, SceneCanvas.RoofOf(_kingdom)).Place(page, 0f, top, SceneParts.StageWidth, tall);
        stage.Pager(SceneParts.StageWidth - 8f, 72f, _turn, pages, turn =>
        {
            _turn = turn;
            Refresh();
        });
        Pane sign = stage.Sub(252f, 84f, 92f, 32f, "Sign");
        sign.Fill(0f, 0f, 92f, 32f, ShellColors.RingOn);
        sign.Fill(3f, 3f, 86f, 26f, ShellColors.Shade(color, 0.5f));
        sign.Text(_faction.Name, 4f, 0f, 84f, 32f, ShellColors.Hex(0xF3D588), 16f, TextAnchor.MiddleCenter);

        List<PersonView> everyone = new[] { leader }.Where(person => person.Alive).Concat(court).Concat(local).Concat(yard).Concat(outside).ToList();
        PersonView picked = everyone.FirstOrDefault(person => person.Id == _memberId);
        if (!picked.Exists && everyone.Count > 0) picked = everyone[0];
        float most = Mathf.Max(1f, everyone.Select(person => (float)FactionPeople.Performance(person)).DefaultIfEmpty(1f).Max());
        void Stand(PersonView person, float x, float feet, float scale, float room)
        {
            void Pick()
            {
                _memberId = person.Id;
                Refresh();
            }
            string office = person.IsOnOffice() ? person.GetOffice()?.GetOfficeName() : null;
            stage.Figure(person, x, feet, scale, null, Pick, _kingdom);
            stage.Bar(x - 26f, feet + 2f, 52f, 5f, ((float)FactionPeople.Performance(person) / most, ShellColors.RingOn));
            stage.Plate(x, feet + 9f, room, person.Name, office, person.Id == picked.Id, null, 14f, Pick, $"{office ?? LM.Get("faction_commoner")}\n{ShellPeople.Rank(person)}");
        }
        if (leader.Alive) Stand(leader, 298f, 192f, 5f, 140f);
        for (int i = 0; i < court.Count; i++) Stand(court[i], 298f + (i - (court.Count - 1) / 2f) * 91f, 352f, 4.6f, 89f);
        for (int i = 0; i < local.Count; i++) Stand(local[i], 298f + (i - (local.Count - 1) / 2f) * 96f, 532f, 4.6f, 94f);
        for (int i = 0; i < yard.Count; i++) Stand(yard[i], 120f + i * 86f, 652f, 3.2f, 84f);
        for (int i = 0; i < outside.Count; i++) Stand(outside[i], 446f + i * 86f, 634f, 3.2f, 84f);
        stage.Label(8f, 134f, LM.Get("faction_leader"));
        stage.Label(8f, 294f, LM.Get("faction_members_in_office"));
        stage.Label(8f, 476f, LM.Get("court_page_local"));
        stage.Label(8f, 600f, LM.Get("faction_filter_idle"));
        stage.Label(338f, 600f, LM.Get("faction_recruit"));

        if (!picked.Exists) page.Card(SceneParts.SideLeft, top, wide, tall).Empty("people", LM.Get("faction_members_none"));
        else DrawFellow(page, top, tall, wide, picked, leader.Exists && leader.Id == picked.Id, color);
    }

    private static SceneCanvas Pavilion(float tall, SceneRoof roof)
    {
        Color32 tile = SceneCanvas.RoofColor(roof), wall = SceneCanvas.WallColor(roof), post = SceneCanvas.PostColor(roof), lattice = SceneCanvas.Shade(wall, 1.65f);
        var canvas = new SceneCanvas(SceneParts.StageWidth, tall, SceneCanvas.Rgb(28, 36, 46));
        int bottom = canvas.H - 1;
        canvas.Fade(0, 0, canvas.W, 304, SceneCanvas.Rgb(26, 34, 48), SceneCanvas.Rgb(51, 61, 73));
        foreach ((int x, int y) in new[] { (30, 22), (60, 50), (300, 60), (280, 80), (18, 90), (46, 120) }) canvas.Dot(x, y, SceneCanvas.Rgb(220, 220, 190));
        canvas.Oval(297f, 20f, 9f, 9f, SceneCanvas.Rgb(226, 214, 170));
        canvas.Oval(292f, 18f, 8f, 8f, SceneCanvas.Rgb(27, 35, 49));
        canvas.Bricks(0, 288, canvas.W, bottom, SceneCanvas.Rgb(66, 63, 52), 26, 9);
        (int left, int right, int eave, int ground)[] floors = { (92, 206, 40, 96), (56, 242, 112, 176), (22, 276, 198, 266) };
        if (roof == SceneRoof.Eave)
        {
            canvas.Shape(tile, new Vector2(149, 14), new Vector2(80, 40), new Vector2(218, 40));
            for (int i = 0; i < 6; i++)
            {
                canvas.Line(149 - i * 10, 14 + i * 4, 149 - i * 12, 40, SceneCanvas.Shade(tile, 0.7f));
                canvas.Line(149 + i * 10, 14 + i * 4, 149 + i * 12, 40, SceneCanvas.Shade(tile, 0.7f));
            }
            canvas.Box(140, 10, 158, 15, SceneCanvas.Brass);
        }
        else canvas.Roof(roof, 96, 202, 12, tile, 28, 4);
        // 上下两层之间的坡檐
        for (int i = 1; i < floors.Length; i++)
            canvas.Shape(SceneCanvas.Shade(roof == SceneRoof.Eave ? tile : wall, 0.78f), new Vector2(floors[i - 1].left - 4, floors[i - 1].ground + 5),
                new Vector2(floors[i - 1].right + 4, floors[i - 1].ground + 5), new Vector2(floors[i].right + 3, floors[i].eave + 1), new Vector2(floors[i].left - 3, floors[i].eave + 1));
        foreach ((int left, int right, int eave, int ground) in floors)
        {
            canvas.Box(left, eave + 8, right, ground, wall);
            canvas.Box(left, eave + 8, right, eave + 14, SceneCanvas.Shade(wall, 0.65f));
            for (int x = left + 6; x < right - 12; x += 22)
            {
                canvas.Box(x, eave + 16, x + 14, ground - 12, lattice);
                canvas.Box(x + 1, eave + 17, x + 13, ground - 13, SceneCanvas.Shade(wall, 1.25f));
                foreach (int bar in new[] { 5, 9 }) canvas.Down(x + bar, eave + 17, ground - 13, lattice);
            }
            foreach (int x in new[] { left, (left + right) / 2 - 3, right - 6 }) canvas.Pillar(x, eave + 8, ground, 7, post);
            if (roof == SceneRoof.Eave) canvas.Roof(roof, left - 4, right + 4, eave, tile);
            else
            {
                // 石楼：每层一道挑出的檐口与垛子
                canvas.Box(left - 6, eave + 2, right + 6, eave + 8, SceneCanvas.Shade(post, 1.1f));
                for (int x = left - 6; x < right + 4; x += 10) canvas.Box(x, eave - 2, x + 5, eave + 1, SceneCanvas.Shade(post, 1.1f));
                canvas.Across(left - 6, right + 6, eave + 9, SceneCanvas.Ink);
            }
            canvas.Box(left - 8, ground, right + 8, ground + 5, SceneCanvas.Rgb(94, 62, 36));
            canvas.Across(left - 8, right + 8, ground, SceneCanvas.Rgb(150, 108, 60));
        }
        for (int i = 0; i < 3; i++) canvas.Box(14 - i * 6, 272 + i * 6, 284 + i * 6, 278 + i * 6, SceneCanvas.Rgb(104 - i * 15, 100 - i * 14, 86 - i * 12));
        if (roof == SceneRoof.Eave)
        {
            canvas.Lantern(98, 50, 40);
            canvas.Lantern(200, 50, 40);
        }
        canvas.Box(163, 298, 164, bottom, SceneCanvas.Brass);
        return canvas;
    }

    // 点着的人：才干、看人、谋划；下面绩效加减与立首领、移出(不在本派的是招揽)
    private void DrawFellow(Pane page, float top, float tall, float wide, PersonView person, bool leads, Color32 color)
    {
        const float upper = 398f;
        bool ours = leads || _faction.IsMember(person.Id);
        FixedFaction own = ours ? _faction : FactionPeople.FactionOf(person, _faction.Empire);
        string office = person.IsOnOffice() ? person.GetOffice()?.GetOfficeName() : null;
        (Pane hero, float at) = page.Hero(SceneParts.SideLeft, top, wide, upper, new SceneParts.HeroHead
        {
            Ground = ours ? ShellColors.Shade(color, 0.72f) : ShellColors.Hex(0x3A3D33), Person = person, Faction = own, Realm = _kingdom, Name = person.Name,
            Note = string.Format(LM.Get("faction_age"), person.Age) + (leads ? " · " + LM.Get("faction_leader") : ""), Role = office ?? LM.Get("faction_commoner"),
            RoleColor = office == null ? ShellColors.Muted : ShellColors.Gold, Line = SceneParts.Standing(person), Open = () => ShellPeople.Open(person)
        });
        (string stat, string icon)[] stats = { ("stewardship", "cash_coins"), ("intelligence", "open_book"), ("diplomacy", "envoy"), ("warfare", "swords") };
        for (int i = 0; i < stats.Length; i++)
        {
            int value = person.Stat(stats[i].stat);
            hero.Meter(13f, at + i * 28f, wide - 26f, stats[i].icon, LM.Get(stats[i].stat), value / 30f, ShellColors.RingOn, value.ToString());
        }
        hero.Buttons(13f, upper - 43f, wide - 26f, 32f, (LM.Get("court_page_view"), () => ShellPeople.Open(person), true, true, null),
            (LM.Get("scheme_page"), () => PeopleKit.Scheme(person), false, PeopleKit.CanScheme(person), null));

        Pane card = page.Card(SceneParts.SideLeft, top + upper + 8f, wide, tall - upper - 8f, own?.Name ?? LM.Get("faction_recruit"),
            own == null ? ShellArt.Icon("party_affairs") : ShellArt.Emblem(own, _kingdom), null, true);
        if (!ours)
        {
            card.Line(0f, 8f, card.W, "shield", LM.Get("faction_order_perf"), $"{FactionPeople.Performance(person):0}");
            card.Button(LM.Get("faction_recruit_join"), 0f, card.H - 48f, card.W, 48f, () =>
            {
                FactionPeople.Join(person, _faction);
                Refresh();
            }, size: 18f);
            return;
        }
        card.Text(LM.Get("faction_order_perf"), 0f, 8f, 90f, 30f, ShellColors.Muted, 15f);
        JudgeStepper(card, card.W - 180f, 8f, 180f, person);
        float each = (card.H - 56f) / 2f;
        card.Button(LM.Get("faction_member_lead"), 0f, 52f, card.W, each - 4f, () =>
        {
            _faction.SetLeader(person);
            Refresh();
        }, true, !leads, size: 17f);
        card.Button(LM.Get("faction_member_remove"), 0f, 52f + each + 4f, card.W, each - 4f, () => Expel(person), size: 17f);
    }
}
