using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.UI.Shell;
using EmpireCraft.Scripts.UI.Shell.Pages;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Windows;

// 任命·登阶(参考稿 f05)：空席在高处，一阶站一人，越合适站得越高、越靠近；右边是点着的人与「任命」
public partial class ChangeUnitWindow
{
    private const int StepW = 36;

    // 页首的「登阶 / 名册」，返回后面从哪里接着摆
    private float Views(Pane page)
    {
        RealmShell.Head(page, new (string, bool, UnityAction)[0]);
        return 14f + page.Chips(0f, 0f, (LM.Get("scene_ascent"), !_listed, () => Show(false)), (LM.Get("scene_roster"), _listed, () => Show(true)));
    }

    private void Show(bool listed)
    {
        _listed = listed;
        Refresh();
    }

    private void DrawAscent(Pane page, List<PersonView> shown, int pages)
    {
        float left = Views(page);
        page.Search(left, 0f, 170f, _search, LM.Get("input_name_for_unit"), text =>
        {
            _search = text;
            _page = 0;
            Collect();
            this.Later(Refresh);
        });
        if (_office.IsHarem()) page.MusterIcon(left + 178f, 0f, MusterBlocker, Muster);
        float pager = page.Pager(page.W, 0f, _page, pages, target =>
        {
            _page = target;
            Refresh();
        });
        page.Text(string.Format(LM.Get("talent_chip_count"), shown.Count), page.W - pager - 132f, 0f, 120f, 30f, ShellColors.Gold, 15f, TextAnchor.MiddleRight);

        const float top = 38f;
        float tall = page.H - top;
        // 从左到右越来越合适
        List<PersonView> row = shown.Skip(_page * PerPage).Take(PerPage).Reverse().ToList();
        if (row.Count > 0 && (!_picked.Exists || shown.All(person => person.Id != _picked.Id))) _picked = row[row.Count - 1];
        int bottom = Mathf.RoundToInt(tall / 2f) - 1;
        SceneRoof roof = SceneCanvas.RoofOf(_realm);
        var canvas = new SceneCanvas(SceneParts.StageWidth, tall, SceneCanvas.Rgb(46, 34, 27));
        bool eastern = roof == SceneRoof.Eave;
        if (eastern)
        {
            for (int x = 0; x < canvas.W; x += 8) canvas.Down(x, 9, bottom, SceneCanvas.Rgb(42, 30, 24));
            canvas.Beam(0, 7);
        }
        else
        {
            canvas.Bricks(0, 0, canvas.W, bottom, SceneCanvas.Rgb(58, 54, 48), 24, 10);
            canvas.Box(0, 0, canvas.W, 6, SceneCanvas.Rgb(92, 86, 74));
            canvas.Box(0, 7, canvas.W, 8, SceneCanvas.Brass);
        }
        foreach (int x in new[] { 8, 108 }) canvas.Pillar(x, 10, bottom, 14, SceneCanvas.PostColor(roof));
        canvas.Glow(282f, 60f, 80f, strength: 110);

        // 每阶多高：一半看名次、一半看分差，分数一样也分得出先后
        int count = row.Count, least = count == 0 ? 0 : row.Min(ScoreOf), most = count == 0 ? 0 : row.Max(ScoreOf), shift = StepW * (PerPage - count);
        var high = new int[count];
        for (int i = 0; i < count; i++)
        {
            float rank = count < 2 ? 1f : i / (count - 1f), share = most == least ? rank : (ScoreOf(row[i]) - least) / (float)(most - least);
            high[i] = Mathf.RoundToInt(Mathf.Lerp(bottom - 48f, 122f, (rank + share) / 2f));
        }
        for (int i = 0; i < count; i++)
        {
            int x = shift + i * StepW, y = high[i], below = i == 0 ? bottom : high[i - 1];
            Color32 stone = SceneCanvas.Rgb(118 + i * 5, 112 + i * 5, 96 + i * 4), thread = SceneCanvas.Rgb(184, 142, 66);
            canvas.Bricks(x, y, canvas.W, bottom, SceneCanvas.Shade(stone, 0.62f), 18, 9);
            canvas.Box(x, y, canvas.W, y + 4, stone);
            canvas.Across(x, canvas.W, y, SceneCanvas.Shade(stone, 1.3f));
            canvas.Box(x, y + 5, canvas.W, y + 6, SceneCanvas.Ink);
            canvas.Box(x + 9, y, x + 27, y + 4, SceneCanvas.Rgb(140, 44, 32));
            canvas.Box(x + 9, y + 5, x + 27, below, SceneCanvas.Rgb(104, 32, 24));
            canvas.Down(x + 9, y, below, thread);
            canvas.Down(x + 27, y, below, thread);
            if (row[i].Id == _picked.Id) canvas.Glow(x + 18f, y - 20f, 30f, strength: 170);
        }
        const int seat = 66;
        DrawSeatStone(canvas, seat, bottom, roof);

        Pane stage = canvas.Place(page, 0f, top, SceneParts.StageWidth, tall);
        stage.Chips(64f, 34f, (LM.Get("clan_members_all"), _state == State.All, () => Set(() => _state = State.All)),
            (LM.Get("clanw_pick_serving"), _state == State.Serving, () => Set(() => _state = State.Serving)),
            (LM.Get("clanw_pick_waiting"), _state == State.Waiting, () => Set(() => _state = State.Waiting)));
        PersonView holder = _office.GetHolder();
        // 现任坐在上面，空着就写空缺
        if (holder.Alive) stage.Figure(holder, 582f, seat * 2f - 22f, 5f, null, () => ShellPeople.Open(holder), _realm);
        Pane plate = stage.Sub(514f, seat * 2f + 14f, 140f, 52f, "Seat").Style(ShellStyle.CardOn);
        plate.Text(_office.GetName(), 6f, 5f, 128f, 24f, ShellColors.Gold, 19f, TextAnchor.MiddleCenter);
        plate.Text(holder.Alive ? holder.Name : LM.Get("office_vacant"), 6f, 28f, 128f, 20f, holder.Alive ? ShellColors.Muted : ShellColors.Orange, 14f, TextAnchor.MiddleCenter);

        // 这个官位所司的几项：点哪项就按哪项排
        List<OfficerPowerType> owned = _office.powers?.Distinct().ToList() ?? new List<OfficerPowerType>();
        if (!owned.Contains(_power)) owned.Insert(0, _power);
        owned = owned.Take(5).ToList();
        Pane duty = stage.Sub(514f, seat * 2f + 72f, 140f, owned.Count * 30f + 8f, "Duty");
        duty.Fill(0f, 0f, 140f, duty.H, ShellColors.Alpha(ShellColors.Trough, 0.82f));
        for (int i = 0; i < owned.Count; i++)
        {
            OfficerPowerType power = owned[i];
            bool on = power == _power;
            if (on) duty.Outline(2f, 4f + i * 30f, 136f, 30f, ShellColors.RingOn);
            duty.IconText(CourtPage.PowerIcon(power), power.ToString(), 8f, 5f + i * 30f, on ? ShellColors.Gold : ShellColors.Text, 15f, 96f);
            duty.Hit(2f, 4f + i * 30f, 136f, 30f, () => SortBy(power), power.ToString(), LM.Get("clan_members_sort"));
        }

        for (int i = 0; i < count; i++)
        {
            PersonView person = row[i];
            float x = (shift + i * StepW) * 2f + 36f, y = high[i] * 2f;
            void Pick()
            {
                _picked = person;
                Refresh();
            }
            stage.Figure(person, x, y + 2f, 5f, ShellPeople.Faction(person, _empire), Pick, _realm);
            stage.Plate(x, y - 110f, 78f, person.Name, PostOf(person), person.Id == _picked.Id, person.OnOffice ? ShellColors.Gold : ShellColors.Muted, 14f, Pick,
                PostOf(person) + "\n" + string.Format(LM.Get("realm_age"), person.Age));
            stage.Text(ScoreOf(person).ToString(), x - 36f, y + 12f, 72f, 28f, Tone(ScoreOf(person)), 20f, TextAnchor.MiddleCenter);
        }

        float wide = page.W - SceneParts.SideLeft;
        if (count == 0)
        {
            stage.Plate(250f, tall / 2f, 400f, LM.Get("clanw_pick_none"), size: 17f);
            if (_office.IsHarem()) stage.MusterButton(250f, tall / 2f + 44f, MusterBlocker, Muster);
            page.Card(SceneParts.SideLeft, top, wide, tall).Empty("people", LM.Get("label_none"));
            return;
        }
        DrawAscended(page, top, tall, wide, owned);
    }

    // 高台与座椅：华夏是朱漆屏风，别处是石座
    private static void DrawSeatStone(SceneCanvas canvas, int y, int bottom, SceneRoof roof)
    {
        Color32 stone = SceneCanvas.Rgb(168, 160, 138), back = roof == SceneRoof.Eave ? SceneCanvas.Rgb(120, 34, 28) : SceneCanvas.Rgb(74, 66, 92);
        canvas.Bricks(252, y + 6, canvas.W, bottom, SceneCanvas.Rgb(104, 98, 84), 18, 9);
        canvas.Box(252, y, canvas.W, y + 5, stone);
        canvas.Across(252, canvas.W, y, SceneCanvas.Shade(stone, 1.25f));
        canvas.Box(266, y - 46, 316, y, back);
        canvas.Box(264, y - 50, 318, y - 45, SceneCanvas.Brass);
        for (int x = 270; x < 316; x += 6)
            for (int dot = y - 42; dot < y - 2; dot += 6) canvas.Dot(x, dot, SceneCanvas.Rgb(190, 148, 70));
        canvas.Box(278, y - 32, 304, y - 20, SceneCanvas.Rgb(78, 48, 24));
        canvas.Box(276, y - 20, 306, y, SceneCanvas.Rgb(134, 92, 40));
        canvas.Box(276, y - 20, 306, y - 18, SceneCanvas.Rgb(196, 152, 76));
        canvas.Box(274, y - 34, 278, y, SceneCanvas.Rgb(160, 114, 52));
        canvas.Box(304, y - 34, 308, y, SceneCanvas.Rgb(160, 114, 52));
    }

    private void DrawAscended(Pane page, float top, float tall, float wide, List<OfficerPowerType> powers)
    {
        PersonView person = _picked;
        FixedFaction faction = ShellPeople.Faction(person, _empire);
        const float upper = 418f;
        (Pane hero, float at) = page.Hero(SceneParts.SideLeft, top, wide, upper, new SceneParts.HeroHead
        {
            Ground = faction == null ? ShellArt.Nation(_realm) : ShellColors.Shade(ShellArt.ColorOf(faction), 0.8f), Person = person, Realm = _realm, Faction = faction, Name = person.Name,
            Note = string.Format(LM.Get("realm_age"), person.Age), Role = PostOf(person), RoleColor = person.OnOffice ? ShellColors.Gold : ShellColors.Muted,
            Line = SceneParts.Standing(person), Open = () => ShellPeople.Open(person)
        });
        int best = Mathf.Max(1, powers.Max(power => Mathf.Abs(Power(person, power))));
        foreach (OfficerPowerType power in powers)
        {
            if (at + 30f > upper - 46f) break;
            int value = Power(person, power);
            hero.Meter(13f, at, wide - 26f, CourtPage.PowerIcon(power), power.ToString(), Mathf.Abs(value) / (float)best, Tone(value), value.ToString());
            at += 30f;
        }
        hero.Buttons(13f, upper - 43f, wide - 26f, 32f, (LM.Get("court_page_view"), () => ShellPeople.Open(person), true, true, null),
            (LM.Get("scheme_page"), () => PeopleKit.Scheme(person), true, PeopleKit.CanScheme(person), null));

        // 换上去：现任 → 此人
        Pane card = page.Card(SceneParts.SideLeft, top + upper + 8f, wide, tall - upper - 8f, _office.GetName(), "seal", null, true);
        PersonView holder = _office.GetHolder();
        const float face = 64f;
        card.Avatar(holder, 24f, 0f, face, null, holder.Alive ? () => ShellPeople.Open(holder) : null, _realm);
        card.Text("→", card.W / 2f - 30f, 0f, 60f, face, ShellColors.Gold, 28f, TextAnchor.MiddleCenter);
        card.Avatar(person, card.W - face - 24f, 0f, face, faction, () => ShellPeople.Open(person), _realm);
        card.Text(holder.Alive ? holder.Name : LM.Get("office_vacant"), 0f, face + 4f, 112f, 20f, holder.Alive ? ShellColors.Muted : ShellColors.Orange, 15f, TextAnchor.MiddleCenter);
        card.Text(person.Name, card.W - 112f, face + 4f, 112f, 20f, ShellColors.Gold, 15f, TextAnchor.MiddleCenter);
        var clan = person.Identity?._specificClan;
        float line = face + 30f;
        if (clan != null && line + 28f < card.H - 44f)
        {
            card.Line(0f, line, card.W, "gentry", clan.GetDisplayName(), null, null, null, () => SpecificClanWindow.ShowClan(clan));
            line += 30f;
        }
        if (person.City is { } home && line + 28f < card.H - 44f) card.Line(0f, line, card.W, "city", home.GetCityName(), null);
        bool allowed = Allowed(person);
        card.Button(LM.Get("clanw_pick_appoint"), 0f, card.H - 38f, card.W, 38f, () => Appoint(person), enabled: allowed, title: _office.GetName(), body: person.Name, size: 18f);
    }
}
