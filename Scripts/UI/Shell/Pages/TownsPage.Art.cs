using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.UI.Components;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Shell.Pages;

// 名家(见 RenaissanceSystem)：一座城的陈列厅(摆法见 GalleryLayout)、点中的那件、供养的名家与四个按钮、各城文风、流落在外的作品。
// 参考稿 Tasks/ui-mockups/build_art_gallery.py，素材 Tools/IconForge/gallery_forge.py
public sealed partial class TownsPage
{
    private static readonly string[] Trades = { "palette", "bust", "dome", "open_book", "lyre" };
    private static readonly Color32 Backing = ShellColors.Hex(0x43201C), Taken = ShellColors.Hex(0xFF8A73), Faint = ShellColors.Hex(0x6F6A4C);
    private long _hall = -1L, _work = -1L;

    private static string Trade(int kind) => Trades[Mathf.Clamp(kind, 0, Trades.Length - 1)];
    private static Sprite Gallery(string name) => ShellArt.Icon("ui/shell/gallery/" + name);
    private static Sprite WorkArt(ArtWork work) => Gallery($"work_{work.kind}_{RenaissanceSystem.FormOf(work)}");
    // 单独摆出来的名字：两头的书名号不要，西文开头大写
    private static string Bare(string name)
    {
        name = name.Trim('《', '》');
        return name.Length == 0 ? name : char.ToUpperInvariant(name[0]) + name.Substring(1);
    }

    private void DrawArt(Pane page, float top, List<City> cities)
    {
        List<ArtWork> lost = RenaissanceSystem.LostOf(_realm);
        const float stage = SceneParts.StageWidth, tall = GalleryLayout.Height * 2f, piece = 240f;
        float side = page.W - SceneParts.SideLeft, lower = top + tall + Gap;
        if (cities.Count == 0)
        {
            // 本地文风消退、最后一件藏品被掳走后，仍能查到它的下落
            if (lost.Count > 0)
                DrawLost(page.Card(SceneParts.SideLeft, top, side, page.H - top, L("art_lost"), "broken_chain", L("art_lost_note")), lost);
            Pane none = page.Card(0f, top, lost.Count == 0 ? page.W : stage, page.H - top, L("tab_art"), "palette");
            none.Empty("palette", L("art_none"));
            none.Text(L("art_none_hint"), 0f, none.H / 2f + 46f, none.W, 24f, ShellColors.Muted, 14f, TextAnchor.MiddleCenter);
            return;
        }
        City city = cities.FirstOrDefault(item => item.id == _hall) ?? cities[0];
        _hall = city.id;
        List<ArtWork> works = RenaissanceSystem.WorksIn(city);
        int at = Mathf.Max(0, works.FindIndex(work => work.id == _work));
        ArtWork picked = works.Count == 0 ? null : works[at];
        DrawGallery(page.Sub(0f, top, stage, tall, "Gallery"), city, works, picked);
        DrawPiece(page.Card(SceneParts.SideLeft, top, side, piece, picked == null ? L("art_empty") : Bare(picked.name), picked == null ? "palette" : Trade(picked.kind),
            picked == null ? null : picked.great ? L("art_great") : PageBits.Ago(picked.at)), works, at);
        ArtMaster master = RenaissanceSystem.MasterIn(city);
        PersonView person = RenaissanceSystem.PersonOf(master);
        DrawMaster(page.Card(SceneParts.SideLeft, top + piece + Gap, side, tall - piece - Gap,
            person.Exists ? $"{RenaissanceSystem.KindName(master.kind)} {person.Name}" : L("art_nobody"), "brush"), city, master, person);
        DrawLearning(page.Card(0f, lower, stage, page.H - lower, L("art_learning"), "sun", L("art_learning_note")), cities, city);
        DrawLost(page.Card(SceneParts.SideLeft, lower, side, page.H - lower, L("art_lost"), "broken_chain", L("art_lost_note")), lost);
    }

    private void Look(ArtWork work)
    {
        _work = work.id;
        _redraw();
    }

    private static string WorkTip(ArtWork work)
    {
        string text = F("art_tip", work.author, work.patron, PageBits.Ago(work.at));
        if (work.great) text += "\n" + L("art_great");
        if (work.from_city >= 0L) text += "\n" + F("art_from", Merchants.CityOf(work.from_city)?.GetCityName() ?? L("art_gone"));
        return text;
    }

    // ───────── 陈列厅 ─────────
    private void DrawGallery(Pane hall, City city, List<ArtWork> works, ArtWork picked)
    {
        var art = works.Select(WorkArt).ToList();
        var items = new List<GalleryLayout.Item>();
        for (int i = 0; i < works.Count; i++)
            if (art[i] != null) items.Add(new GalleryLayout.Item(i, works[i].kind, (int)art[i].rect.width, (int)art[i].rect.height));
        List<GalleryLayout.Spot> buildings = GalleryLayout.Buildings(items), statues = GalleryLayout.Statues(items), books = GalleryLayout.Books(items),
            paintings = GalleryLayout.Paintings(items);
        void Put(Sprite sprite, float x, float y)
        {
            if (sprite != null) hall.Picture(sprite, x * 2f, y * 2f, sprite.rect.width * 2f, sprite.rect.height * 2f, keepAspect: false);
        }
        void Shade(float middle, float feet, float wide) =>
            hall.Picture(Gallery("shadow"), (middle - wide / 2f) * 2f, (feet - 4f) * 2f, wide * 2f, 16f, keepAspect: false);
        Put(Gallery("view"), 0f, 0f);
        foreach (GalleryLayout.Spot spot in buildings) Put(art[spot.Index], spot.X, spot.Y);
        Put(Gallery("hall"), 0f, 0f);
        foreach (GalleryLayout.Spot spot in paintings) Put(art[spot.Index], spot.X, spot.Y);
        foreach (GalleryLayout.Spot spot in statues)
        {
            float wide = art[spot.Index].rect.width;
            Shade(spot.X + wide / 2f, spot.Y + art[spot.Index].rect.height, wide + 6f);
            Put(art[spot.Index], spot.X, spot.Y);
        }
        ArtMaster master = RenaissanceSystem.MasterIn(city);
        PersonView person = RenaissanceSystem.PersonOf(master);
        if (person.Exists)
        {
            Shade(136f, 185f, 32f);
            Put(master.kind == ArtMaster.Painter ? Gallery("easel") : null, 122f, 146f);
        }
        if (books.Count > 0)
        {
            Shade(GalleryLayout.DeskX + 35f, GalleryLayout.DeskY + 41f, 76f);
            Put(Gallery("desk"), GalleryLayout.DeskX, GalleryLayout.DeskY);
            foreach (GalleryLayout.Spot spot in books) Put(art[spot.Index], spot.X, spot.Y);
        }
        // 记号与点按：点中的描金框、写名字
        foreach (GalleryLayout.Spot spot in buildings.Concat(paintings).Concat(statues).Concat(books))
        {
            ArtWork work = works[spot.Index];
            float x = spot.X * 2f, y = spot.Y * 2f, w = art[spot.Index].rect.width * 2f, h = art[spot.Index].rect.height * 2f;
            if (work == picked) hall.Outline(x - 6f, y - 6f, w + 12f, h + 12f, SceneCanvas.Picked);
            if (work.from_city >= 0L) Mark(hall, x + w - 18f, y - 4f, false);
            else if (work.great) Mark(hall, x + w - 18f, y - 4f, true);
            hall.Hit(x, y, w, h, () => Look(work), work.name, WorkTip(work));
        }
        if (person.Exists) hall.Figure(person, 222f, 376f, 5f, action: () => ShellPeople.Open(person), realm: _realm);
        (PersonView person, string name, long money, bool exists) patron = RenaissanceSystem.PatronIn(city);
        if (patron.person.Exists) hall.Figure(patron.person, 366f, 404f, 5f, action: () => ShellPeople.Open(patron.person), realm: _realm);
        if (person.Exists) hall.Plate(222f, 384f, Mathf.Min(220f, Pane.TextWidth(person.Name, 15f) + 16f), person.Name, on: true);
        foreach (GalleryLayout.Spot spot in buildings.Concat(paintings).Concat(statues).Concat(books))
        {
            if (works[spot.Index] != picked) continue;
            float wide = Mathf.Min(hall.W - 8f, Pane.TextWidth(Bare(picked.name), 15f) + 16f);
            float middle = (spot.X + art[spot.Index].rect.width / 2f) * 2f, under = (spot.Y + art[spot.Index].rect.height) * 2f + 10f;
            hall.Plate(Mathf.Clamp(middle, wide / 2f, hall.W - wide / 2f), Mathf.Min(under, hall.H - 24f), wide, Bare(picked.name), on: true);
        }
        string named = city.GetCityName(), held = F("art_held", works.Count, RenaissanceRules.Config.works_most);
        float nameWide = Pane.TextWidth(named, 16f) + 8f, heldWide = Pane.TextWidth(held, 14f) + 4f;
        Pane sign = hall.Sub(10f, 8f, 48f + nameWide + heldWide, 30f, "Sign");
        sign.Fill(0f, 0f, sign.W, 30f, SceneCanvas.Brass);
        sign.Fill(2f, 2f, sign.W - 4f, 26f, SceneCanvas.Ink);
        sign.Icon("city", 5f, 1f);
        sign.Text(named, 38f, 0f, nameWide, 30f, ShellColors.Gold, 16f);
        sign.Text(held, 38f + nameWide, 0f, heldWide, 30f, ShellColors.Muted, 14f);
        hall.Outline(0f, 0f, hall.W, hall.H, ShellColors.Trim);
    }

    // 角上的记号：金框星是传世之作，红框断链是掳来的
    private static void Mark(Pane pane, float x, float y, bool great)
    {
        pane.Fill(x, y, 26f, 26f, great ? SceneCanvas.Picked : Taken);
        pane.Fill(x + 2f, y + 2f, 22f, 22f, SceneCanvas.Ink);
        if (great) pane.Text("★", x, y, 26f, 26f, SceneCanvas.Picked, 16f, TextAnchor.MiddleCenter);
        else pane.Icon("broken_chain", x + 1f, y + 1f, 24f);
    }

    // ───────── 点中的那件 ─────────
    private void DrawPiece(Pane card, List<ArtWork> works, int at)
    {
        if (works.Count == 0)
        {
            card.Empty("palette", L("art_empty_note"));
            return;
        }
        ArtWork work = works[at];
        const float show = 130f;
        card.Fill(0f, 0f, card.W, show, ShellColors.Trough);
        card.Fill(2f, 2f, card.W - 4f, show - 4f, Backing);
        Sprite art = WorkArt(work);
        if (art != null)
        {
            // 整数倍放大，像素才方正
            float times = Mathf.Max(1f, Mathf.Floor(Mathf.Min((card.W - 80f) / art.rect.width, (show - 10f) / art.rect.height)));
            float w = art.rect.width * Mathf.Min(times, 4f), h = art.rect.height * Mathf.Min(times, 4f);
            card.Picture(art, (card.W - w) / 2f, (show - h) / 2f, w, h, keepAspect: false);
        }
        card.Hit(0f, 0f, card.W, show, null, work.name, WorkTip(work));
        if (work.from_city >= 0L) Mark(card, 8f, 8f, false);
        if (works.Count > 1)
        {
            card.Square(8f, show - 34f, "‹", () => Look(works[(at + works.Count - 1) % works.Count]));
            card.Square(card.W - 34f, show - 34f, "›", () => Look(works[(at + 1) % works.Count]));
        }
        float half = (card.W - 8f) / 2f, y = show + 10f;
        Maker(card, 0f, y, half, RenaissanceSystem.AuthorOf(work), Trade(work.kind), L("art_author"), work.author);
        Maker(card, half + 8f, y, half, RenaissanceSystem.PatronOf(work), "money_bag", L("art_patron"), work.patron);
    }

    // 头像、小字、名字；没有这个人的(市政会、富室、早先没记的)画一枚图标
    private void Maker(Pane card, float x, float y, float width, PersonView person, string icon, string label, string name)
    {
        if (person.Exists) card.Avatar(person, x, y, 44f, null, () => ShellPeople.Open(person), _realm);
        else card.Icon(icon, x + 8f, y + 8f);
        card.Text(label, x + 52f, y + 1f, width - 52f, 20f, ShellColors.Muted, 14f);
        card.Text(name, x + 52f, y + 20f, width - 52f, 24f, ShellColors.Text, 16f);
    }

    // ───────── 名家 ─────────
    private void DrawMaster(Pane card, City city, ArtMaster master, PersonView person)
    {
        RenaissanceRules rules = RenaissanceRules.Config;
        (PersonView person, string name, long money, bool exists) patron = RenaissanceSystem.PatronIn(city);
        const float left = 66f;
        float foot = card.H - 34f;
        void Pair(string label, string value, float y, Color32 color)
        {
            float said = Pane.TextWidth(label, 14f) + 8f;
            card.Text(label, left, y, said, 22f, ShellColors.Muted, 14f);
            card.Text(value, left + said, y, card.W - left - said, 22f, color, 15f);
        }
        card.Avatar(person, 0f, 2f, 56f, null, person.Exists ? () => ShellPeople.Open(person) : null, _realm);
        string name = patron.exists ? patron.name : L("nobody");
        Pair(L(person.Exists ? "art_keeper" : "art_patron"), name, 0f, ShellColors.Text);
        Pair(L("art_purse"), Money(patron.money), 22f, patron.money >= rules.hire_cost ? ShellColors.Text : ShellColors.Red);
        if (!person.Exists)
        {
            string why = RenaissanceSystem.WhyNotHire(city);
            card.Button(F("art_act_hire", Money(rules.hire_cost)), 0f, foot, card.W, 34f, () => Act(() => RenaissanceSystem.Hire(city)), false, why == null, L("art_hire"),
                why == null ? F("art_hire_tip", Money(rules.stipend)) : L("art_no_" + why));
            return;
        }
        Pair(L("art_stipend"), F("art_stipend_line", Money(rules.stipend), RenaissanceSystem.WorksBy(master)), 44f, ShellColors.Text);
        card.Hit(left, 0f, card.W - left, 66f, null, person.Name, F("since_master", PageBits.Ago(master.since)));
        string plain = RenaissanceSystem.WhyNotCreate(city, false), great = RenaissanceSystem.WhyNotCreate(city, true);
        void Order(bool masterpiece) => Act(() =>
        {
            if (RenaissanceSystem.Commission(city, masterpiece, out ArtWork made)) _work = made.id;
        });
        float room = card.W - 12f, first = room * 0.32f, second = room * 0.42f, third = room - first - second;
        card.Button(F("art_act_work", Money(rules.work_cost)), 0f, foot, first, 34f, () => Order(false), false, plain == null, L("art_work"),
            L(plain == null ? "art_work_tip" : "art_no_" + plain), 14f);
        card.Button(F("art_act_great", Money(rules.great_cost)), first + 6f, foot, second, 34f, () => Order(true), true, great == null,
            L("art_masterwork"), great == null ? F("art_masterwork_tip", rules.great_renown) : L("art_no_" + great), 14f);
        card.Button(L("art_act_dismiss"), first + second + 12f, foot, third, 34f, () => Act(() => RenaissanceSystem.Dismiss(city)), true, true, L("art_act_dismiss"), L("art_dismiss_tip"), 14f);
    }

    // ───────── 各城文风 ─────────
    private void DrawLearning(Pane card, List<City> cities, City picked)
    {
        const int columns = 4;
        float wide = (card.W - 6f * (columns - 1)) / columns, height = card.H;
        int rows = (cities.Count + columns - 1) / columns;
        Pane pane = rows > 1 ? card.Scroll(0f, 0f, card.W, card.H, rows * (height + 6f) - 6f, "towns_art") : card;
        for (int i = 0; i < cities.Count; i++)
        {
            City city = cities[i];
            ArtMaster master = RenaissanceSystem.MasterIn(city);
            PersonView person = RenaissanceSystem.PersonOf(master);
            float level = RenaissanceSystem.Level(city);
            List<ArtWork> works = RenaissanceSystem.WorksIn(city);
            Pane cell = pane.Cell(i % columns * (wide + 6f), i / columns * (height + 6f), wide, height, city == picked);
            cell.Avatar(person, 9f, 9f, 44f, null, null, _realm);
            cell.Text(city.GetCityName(), 60f, 8f, wide - 66f, 24f, ShellColors.Gold, 16f);
            cell.Text(person.Exists ? RenaissanceSystem.KindName(master.kind) : L("art_nobody"), 60f, 31f, wide - 66f, 20f, ShellColors.Muted, 14f);
            string part = $"{Mathf.RoundToInt(level * 100f)}%";
            cell.Bar(9f, 64f, wide - 62f, 10f, (level, level >= RenaissanceRules.Config.spread_from ? Rich : Faint));
            cell.Text(part, wide - 50f, 58f, 42f, 22f, ShellColors.Text, 14f, TextAnchor.MiddleRight);
            for (int k = 0; k < works.Count && k < 8; k++)
            {
                float x = 9f + k % 4 * 32f, y = 84f + k / 4 * 34f;
                cell.Icon(Trade(works[k].kind), x, y);
                if (works[k].great) cell.Fill(x + 2f, y + 29f, 24f, 2f, SceneCanvas.Picked);
            }
            cell.Hit(0f, 0f, wide, height, () =>
            {
                _hall = city.id;
                _work = -1L;
                _redraw();
            }, city.GetCityName(), string.Join("\n", RenaissanceSystem.Lines(city).Select(line => line.label + LM.Get("punct_colon") + line.text)));
        }
    }

    // ───────── 流落在外 ─────────
    private void DrawLost(Pane card, List<ArtWork> lost)
    {
        if (lost.Count == 0)
        {
            card.Text(L("art_lost_none"), 0f, 0f, card.W, card.H, ShellColors.Muted, 15f, TextAnchor.MiddleCenter);
            return;
        }
        const float row = 52f, step = row + 6f;
        Pane pane = lost.Count * step - 6f > card.H ? card.Scroll(0f, 0f, card.W, card.H, lost.Count * step - 6f, "towns_art_lost") : card;
        for (int i = 0; i < lost.Count; i++)
        {
            ArtWork work = lost[i];
            City held = Merchants.CityOf(work.city_id);
            Pane cell = pane.Cell(0f, i * step, card.W, row);
            cell.Picture(WorkArt(work), 8f, 6f, 40f, 40f);
            cell.Text(Bare(work.name), 58f, 4f, cell.W - 112f, 24f, work.great ? ShellColors.Gold : ShellColors.Text, 16f);
            cell.Text(F("art_held_at", held.GetCityName()), 58f, 27f, cell.W - 112f, 20f, ShellColors.Muted, 14f);
            cell.Flag(held.kingdom, cell.W - 48f, 12f, 40f);
            cell.Hit(0f, 0f, cell.W, row, null, work.name, WorkTip(work));
        }
    }
}
