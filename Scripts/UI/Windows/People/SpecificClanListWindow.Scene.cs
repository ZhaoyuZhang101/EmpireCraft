using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.System;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Windows;

// 天下宗族·门第坊(参考稿 f03)：沿坡五层街坊，门第越高的越在上、门楼越大；族长站在门里。右边是点着的一族与天下门第的分布
public partial class SpecificClanListWindow
{
    private static readonly int[] RowSizes = { 3, 3, 3, 4, 5 }, Ground = { 102, 160, 214, 262, 314 }, GateWidth = { 66, 58, 50, 42, 32 }, GateHeight = { 62, 54, 44, 36, 26 };

    private bool _listed;
    private long _pickedClan = -1L;

    private float Views(Pane page) => 14f + page.Chips(0f, 0f, (LM.Get("scene_quarter"), !_listed, () => Set(() => _listed = false)), (LM.Get("scene_roster"), _listed, () => Set(() => _listed = true)));

    // 站在第几层：皇族与头等世家、二等、三四等、豪族、寒门
    private static int Tier(Entry entry) => entry.ruling != null ? 0
        : entry.clan.gentry ? Mathf.Clamp(GentrySystem.Grade(entry.Pedigree) - 1, 0, 2) : entry.clan.gentry_local ? 3 : 4;

    private void DrawQuarter(Pane page, List<Entry> shown)
    {
        List<Entry>[] tiers = Enumerable.Range(0, RowSizes.Length).Select(tier => shown.Where(entry => Tier(entry) == tier).ToList()).ToArray();
        // 看全部、各等都有人家时一等一层；筛过，或世家还没长出来，就照次序一层层往下摆
        bool tiered = _filter == Filter.All && _sort == Sort.Pedigree && _search.Length == 0 && tiers.Count(tier => tier.Count > 0) >= 3;
        int each = RowSizes.Sum();
        int pages = Mathf.Max(1, tiered ? Enumerable.Range(0, 4).Max(tier => Mathf.CeilToInt(tiers[tier].Count / (float)RowSizes[tier])) : Mathf.CeilToInt(shown.Count / (float)each));
        _page = Mathf.Clamp(_page, 0, pages - 1);
        float left = Views(page);
        page.Search(left, 0f, 180f, _search, LM.Get("clan_list_search"), text =>
        {
            _search = text;
            _page = 0;
            this.Later(Refresh);
        });
        float pager = page.Pager(page.W, 0f, _page, pages, target =>
        {
            _page = target;
            Refresh();
        });
        page.Text(string.Format(LM.Get("clan_list_count"), shown.Count), page.W - pager - 132f, 0f, 120f, 30f, ShellColors.Gold, 15f, TextAnchor.MiddleRight);

        const float top = 38f;
        float tall = page.H - top, wide = page.W - SceneParts.SideLeft;
        var rows = new List<Entry>[RowSizes.Length];
        int skip = _page * each;
        for (int row = 0; row < rows.Length; row++)
        {
            rows[row] = tiered ? tiers[row].Skip(_page * RowSizes[row]).Take(RowSizes[row]).ToList() : shown.Skip(skip).Take(RowSizes[row]).ToList();
            skip += RowSizes[row];
        }
        Entry picked = rows.SelectMany(row => row).FirstOrDefault(entry => entry.clan.id == _pickedClan) ?? rows.SelectMany(row => row).FirstOrDefault();

        var canvas = new SceneCanvas(SceneParts.StageWidth, tall, SceneCanvas.Rgb(40, 48, 44));
        DrawSlope(canvas);
        var gates = new List<(Entry entry, PersonView head, int x, int y, int size, int count)>();
        for (int row = 0; row < rows.Length; row++)
            for (int i = 0; i < rows[row].Count; i++)
            {
                Entry entry = rows[row][i];
                int size = Mathf.Max(row, Tier(entry)), count = rows[row].Count;
                int x = 48 + Mathf.RoundToInt((i + 0.5f) * 270f / count), y = Ground[row];
                PersonalClanIdentity heir = SpecificClanWindow.Heir(entry.clan) ?? SpecificClanManager.getPerson(entry.clan.founder);
                PersonView head = heir == null ? default : PersonView.Of(heir);
                if (entry == picked) canvas.Glow(x, y - GateHeight[size] / 2f, GateWidth[size] * 0.95f, SceneCanvas.Picked, 170);
                Gate(canvas, x - GateWidth[size] / 2, y, size, entry, SceneCanvas.RoofOf(Realm(entry, head)));
                gates.Add((entry, head, x, y, size, count));
            }
        Pane stage = canvas.Place(page, 0f, top, SceneParts.StageWidth, tall);
        if (tiered)
            for (int row = 0; row < rows.Length; row++)
            {
                Entry sample = tiers[row].FirstOrDefault(entry => entry.clan.gentry);
                string name = row == 3 ? LM.Get("clan_list_local") : row == 4 ? LM.Get("clanw_list_humble") : sample != null ? GentrySystem.GradeName(sample.clan)
                    : LM.Get(row == 0 ? "clan_list_ruling" : "gentry_grade_" + (row + 1));
                stage.Label(6f, Ground[row] * 2f - 42f, name);
            }
        foreach ((Entry entry, PersonView head, int x, int y, int size, int count) in gates)
        {
            int width = GateWidth[size], height = GateHeight[size];
            string score = entry.ruling != null || !entry.clan.gentry_assessed ? "" : " " + Mathf.RoundToInt(entry.Pedigree);
            stage.Hit((x - width / 2f) * 2f, (y - height) * 2f, width * 2f, height * 2f + 24f, () => Pick(entry), entry.clan.GetDisplayName(),
                Detail(entry, head.Identity, _branches.TryGetValue(entry.group, out int siblings) ? siblings : 1));
            stage.Figure(head, x * 2f, y * 2f - 2f, size < 3 ? 3.4f : size < 4 ? 2.6f : 2f, null, () => Pick(entry));
            Kingdom realm = Realm(entry, head);
            if (size < 3 && realm != null) stage.Flag(realm, (x + width / 2f) * 2f - 20f, (y - height) * 2f + 8f, 32f);
            stage.Plate(x * 2f, y * 2f + 3f, 540f / Mathf.Max(3, count), entry.clan.GetDisplayName() + score, on: entry == picked, size: 14f);
        }
        if (picked == null)
        {
            stage.Plate(SceneParts.StageWidth / 2f, tall / 2f, 400f, LM.Get("clan_list_none"), size: 18f);
            page.Card(SceneParts.SideLeft, top, wide, 400f).Empty("gentry", LM.Get("label_none"));
        }
        else DrawHouse(page, top, wide, picked);
        DrawSpread(page.Card(SceneParts.SideLeft, top + 408f, wide, tall - 408f, LM.Get("scene_spread"), "gentry"));
    }

    private void Pick(Entry entry)
    {
        _pickedClan = entry.clan.id;
        Refresh();
    }

    private static Kingdom Realm(Entry entry, PersonView head)
    {
        Kingdom realm = head.Alive ? head.Kingdom : null;
        if (realm?.data == null || realm.isRekt()) realm = entry.ruling?.CoreKingdom;
        return realm?.data == null || realm.isRekt() ? null : realm;
    }

    private static void DrawSlope(SceneCanvas canvas)
    {
        canvas.Fade(0, 0, canvas.W, 119, SceneCanvas.Rgb(44, 56, 62), SceneCanvas.Rgb(62, 74, 74));
        canvas.Shape(SceneCanvas.Rgb(52, 66, 66), new Vector2(0, 70), new Vector2(50, 30), new Vector2(96, 64), new Vector2(150, 22), new Vector2(210, 62), new Vector2(262, 26),
            new Vector2(330, 66), new Vector2(330, 120), new Vector2(0, 120));
        canvas.Shape(SceneCanvas.Rgb(46, 58, 54), new Vector2(0, 92), new Vector2(70, 58), new Vector2(140, 90), new Vector2(220, 54), new Vector2(330, 92), new Vector2(330, 130), new Vector2(0, 130));
        int[] terraces = { 72, 130, 184, 232, 280 };
        for (int i = 0; i < terraces.Length; i++)
        {
            int y = terraces[i];
            Color32 grass = SceneCanvas.Rgb(82 - i * 6, 92 - i * 8, 70 - i * 5);
            canvas.Box(0, y, canvas.W, canvas.H - 1, grass);
            canvas.Bricks(0, y, canvas.W, y + 8, SceneCanvas.Rgb(104 - i * 8, 100 - i * 8, 84 - i * 7), 16, 4);
            canvas.Across(0, canvas.W, y, SceneCanvas.Rgb(140 - i * 10, 134 - i * 10, 112 - i * 9));
            for (int k = 0; k < 26; k++) canvas.Dot((k * 37 + i * 11) % 330, y + 12 + k * 7 % 34, SceneCanvas.Shade(grass, 1.3f));
            // 上坡的石阶，左右错开
            if (i == 0) continue;
            int step = i % 2 == 0 ? 20 : 308;
            for (int line = -2; line <= 12; line++) canvas.Across(step, step + 18, y + line, line % 3 == 1 ? SceneCanvas.Rgb(78, 74, 62) : SceneCanvas.Rgb(112, 106, 90));
        }
    }

    // 一座门楼：x 是左边，y 是地面；皇族金瓦，豪族灰瓦，寒门茅草
    private static void Gate(SceneCanvas canvas, int x, int y, int size, Entry entry, SceneRoof roof)
    {
        int width = GateWidth[size], right = x + width, top = y - GateHeight[size], eave = new[] { 14, 12, 10, 9, 8 }[size];
        Color32 house = PeopleKit.Tone(SpecificClanWindow.ClanHex(entry.clan)), post = size < 3 ? SceneCanvas.PostColor(roof) : SceneCanvas.Rgb(90, 66, 44);
        canvas.Box(x, top + eave, right, y, SceneCanvas.Shade(house, 0.5f));
        canvas.Box(x, top + eave, right, top + eave + 3, SceneCanvas.Shade(house, 0.28f));
        if (size < 4)
        {
            canvas.Pillar(x, top + eave, y, 6, post);
            canvas.Pillar(right - 5, top + eave, y, 6, post);
        }
        int middle = x + width / 2, door = new[] { 15, 14, 12, 10, 7 }[size], tall = size < 3 ? 26 : 17;
        canvas.Box(middle - door, y - tall, middle + door, y, SceneCanvas.Rgb(18, 15, 12));
        canvas.Box(middle - door, y - tall, middle + door, y - tall + 1, SceneCanvas.Brass);
        Color32 tile = entry.ruling != null ? SceneCanvas.Rgb(150, 108, 40) : size < 3 ? SceneCanvas.RoofColor(roof) : size == 3 ? SceneCanvas.Slate : SceneCanvas.Thatch;
        canvas.Roof(size == 4 ? SceneRoof.Gable : roof, x, right, top, tile, eave, size < 4 ? 7 : 4);
        if (size < 2) canvas.Box(x - 3, y - 1, right + 3, y + 1, SceneCanvas.Rgb(120, 114, 98));
    }

    private void DrawHouse(Pane page, float top, float wide, Entry entry)
    {
        SpecificClan clan = entry.clan;
        PersonalClanIdentity heir = SpecificClanWindow.Heir(clan) ?? SpecificClanManager.getPerson(clan.founder);
        PersonView head = heir == null ? default : PersonView.Of(heir);
        (string standing, string hex) = SpecificClanWindow.Standing(clan, entry.ruling);
        const float height = 400f;
        (Pane card, float at) = page.Hero(SceneParts.SideLeft, top, wide, height, new SceneParts.HeroHead
        {
            Ground = ShellColors.Shade(PeopleKit.Tone(SpecificClanWindow.ClanHex(clan)), 0.6f), Person = head, Name = clan.GetDisplayName(),
            Note = string.Format(LM.Get("clan_kpi_people"), UIHelper.ShortCount(entry.members)), Role = standing, RoleColor = PeopleKit.Tone(hex),
            Line = heir == null ? "" : $"{LM.Get(entry.living > 0 ? "clan_list_heir" : "clan_list_last")} {heir.name} · {SpecificClanWindow.Post(heir)}", Open = () => ShellPeople.Open(head)
        });
        bool assessed = entry.ruling == null && clan.gentry_assessed;
        int retainers = GentrySystem.IsLanded(clan) ? GentrySystem.Retainers(clan) : 0;
        float inner = wide - 26f;
        card.Meter(13f, at, inner, "gentry", LM.Get("clan_pedigree_score"), assessed ? entry.Pedigree / 100f : 0f, ShellColors.RingOn, assessed ? Mathf.RoundToInt(entry.Pedigree).ToString() : "—");
        card.Meter(13f, at + 29f, inner, "hu", LM.Get("clan_list_officials"), entry.Officials / 12f, ShellColors.RingOn, entry.Officials.ToString());
        card.Meter(13f, at + 58f, inner, "farmland", LM.Get("clan_list_land"), entry.Land / 8f, ShellColors.RingOn, entry.Land.ToString());
        card.Meter(13f, at + 87f, inner, "helmet", LM.Get("gentry_retainers"), retainers / 1000f, ShellColors.RingOn, retainers.ToString());
        card.Buttons(13f, height - 43f, inner, 32f, (LM.Get("clan_page_tree"), () => SpecificClanWindow.ShowClan(clan, SpecificClanWindow.Page.Tree), true, true, null),
            (LM.Get("scene_open_clan"), () => SpecificClanWindow.ShowClan(clan), false, true, null));
    }

    // 天下在世各族分几等；点一项只看这一等
    private void DrawSpread(Pane card)
    {
        var kinds = new (Filter filter, string key, string icon, Color32 color)[]
        {
            (Filter.Ruling, "clan_list_ruling", "crown", ShellColors.Hex(0xB08A3E)), (Filter.Gentry, "clan_list_gentry", "gentry", ShellColors.Hex(0x7A4A34)),
            (Filter.Local, "clan_list_local", "farmland", ShellColors.Hex(0x4E6A5A)), (Filter.Humble, "clanw_list_humble", "houses", ShellColors.Hex(0x5C5240))
        };
        int[] counts = kinds.Select(kind => _entries.Count(entry => Fits(entry, kind.filter))).ToArray();
        if (counts.Sum() == 0)
        {
            card.Empty("gentry", LM.Get("label_none"));
            return;
        }
        const int radius = 33;
        const float side = (2 * radius + 6) * 2f;
        card.Pie(kinds.Select((kind, i) => ((float)counts[i], kind.color, (Sprite)null)).ToList(), 0f, (card.H - side) / 2f, radius, 17, ShellArt.Icon("gentry"));
        float y = (card.H - kinds.Length * 36f) / 2f;
        for (int i = 0; i < kinds.Length; i++)
        {
            Filter filter = kinds[i].filter;
            card.Fill(side + 8f, y, 4f, 32f, kinds[i].color);
            card.Line(side + 18f, y + 2f, card.W - side - 18f, kinds[i].icon, LM.Get(kinds[i].key), counts[i].ToString(), null, null, () => Set(() => _filter = filter));
            y += 36f;
        }
    }
}
