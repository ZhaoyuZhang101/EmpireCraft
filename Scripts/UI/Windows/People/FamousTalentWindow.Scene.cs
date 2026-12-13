using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Windows;

// 名臣名将·凌烟阁(参考稿 f04)：画像挂在壁上，左边名将、右边名臣(只看一类时挂满两边)；右边是点着的人
public partial class FamousTalentWindow
{
    private const int PerWall = 4;
    private bool _listed;
    private int _turn;

    private float Views(Pane page) =>
        14f + page.Chips(0f, 0f, (LM.Get("scene_gallery"), !_listed, () => Show(false)), (LM.Get("scene_roster"), _listed, () => Show(true)));

    private void Show(bool listed)
    {
        _listed = listed;
        _turn = 0;
        Refresh();
    }

    private void DrawGallery(Pane page, List<IGrouping<string, TalentRecord>> realms, List<TalentRecord> shown)
    {
        // 名声大的挂在前头
        List<TalentRecord> ordered = shown.OrderByDescending(record => record.alive).ThenByDescending(record => record.fame).ToList();
        List<TalentRecord> left, right;
        if (_kind >= 0)
        {
            left = ordered.Where((_, index) => index / PerWall % 2 == 0).ToList();
            right = ordered.Where((_, index) => index / PerWall % 2 == 1).ToList();
        }
        else
        {
            left = ordered.Where(record => record.kind == TalentKind.General).ToList();
            right = ordered.Where(record => record.kind != TalentKind.General).ToList();
        }
        int pages = Mathf.Max(1, Mathf.CeilToInt(Mathf.Max(left.Count, right.Count) / (float)PerWall));
        _turn = Mathf.Clamp(_turn, 0, pages - 1);
        RealmShell.Head(page, new (string, bool, UnityAction)[0]);
        float at = Views(page), edge = page.W - page.Pager(page.W, 0f, _turn, pages, target =>
        {
            _turn = target;
            Refresh();
        }) - 12f;
        foreach ((string icon, int count, string key) in new[] { ("hu", shown.Count(record => record.kind == TalentKind.Minister), "talent_kind_minister"),
                     ("swords", shown.Count(record => record.kind == TalentKind.General), "talent_kind_general") })
        {
            float width = 33f + Pane.TextWidth(count.ToString());
            page.IconText(icon, count.ToString(), edge - width, 1f, ShellColors.Text);
            page.Hit(edge - width, 0f, width, 30f, null, LM.Get(key));
            edge -= width + 12f;
        }
        if (realms.Count >= 2) RealmChipsAt(page, realms, at);

        float tall = page.H - Top, wide = page.W - SceneParts.SideLeft;
        List<TalentRecord> here = left.Skip(_turn * PerWall).Take(PerWall).Concat(right.Skip(_turn * PerWall).Take(PerWall)).ToList();
        if (here.Count > 0 && (_picked == null || !shown.Contains(_picked))) _picked = here.OrderByDescending(record => record.fame).First();

        var canvas = new SceneCanvas(SceneParts.StageWidth, tall, SceneCanvas.Rgb(58, 42, 32));
        int bottom = canvas.H - 1;
        for (int x = 0; x < canvas.W; x += 6) canvas.Down(x, 12, 300, SceneCanvas.Rgb(54, 39, 30));
        canvas.Beam(0, 11);
        foreach (int y in new[] { 152, 300 })
        {
            canvas.Box(0, y, canvas.W, y + 8, SceneCanvas.Rgb(84, 54, 34));
            canvas.Across(0, canvas.W, y, SceneCanvas.Rgb(140, 98, 58));
            canvas.Across(0, canvas.W, y + 8, SceneCanvas.Rgb(30, 20, 14));
        }
        canvas.Planks(0, 311, canvas.W, bottom, SceneCanvas.Rgb(52, 40, 30), 9);
        canvas.Pillar(158, 13, 310, 15);
        canvas.Box(154, 306, 176, 314, SceneCanvas.Rgb(100, 96, 82));
        foreach (int x in new[] { 40, 118, 212, 290 })
            foreach (int y in new[] { 60, 208 }) canvas.Glow(x, y, 40f, strength: 38);

        var slots = new List<(TalentRecord record, float x, float y, Color32 color)>();
        for (int wall = 0; wall < 2; wall++)
        {
            List<TalentRecord> side = (wall == 0 ? left : right).Skip(_turn * PerWall).Take(PerWall).ToList();
            for (int i = 0; i < PerWall; i++)
            {
                float x = 12f + i % 2 * 152f + wall * 342f, y = 34f + i / 2 * 296f;
                if (i >= side.Count)
                {
                    // 没人的地方留个空钉子
                    canvas.Dot((int)x / 2 + 35, (int)y / 2, SceneCanvas.Brass);
                    continue;
                }
                Kingdom realm = KingdomOf(side[i]);
                Color32 color = realm != null ? ShellArt.Nation(realm) : SceneCanvas.Rgb(92, 84, 72);
                Scroll(canvas, (int)x / 2, (int)y / 2, side[i].alive ? color : SceneCanvas.Shade(color, 0.6f), side[i] == _picked);
                slots.Add((side[i], x, y, color));
            }
        }

        Pane stage = canvas.Place(page, 0f, Top, SceneParts.StageWidth, tall);
        string Sign(int wall) => LM.Get(_kind >= 0 ? _kind == (int)TalentKind.General ? "talent_kind_general" : "talent_kind_minister" : wall == 0 ? "talent_kind_general" : "talent_kind_minister");
        for (int wall = 0; wall < 2; wall++)
        {
            if (_kind >= 0 && wall == 1) break;
            string text = Sign(wall), icon = _kind >= 0 ? _kind == (int)TalentKind.General ? "swords" : "hu" : wall == 0 ? "swords" : "hu";
            float width = Pane.TextWidth(text, 15f) + 40f;
            stage.Label((_kind >= 0 ? 330f : wall == 0 ? 158f : 502f) - width / 2f, 3f, text, icon);
        }
        foreach ((TalentRecord record, float x, float y, Color32 _) in slots) DrawPortrait(stage, record, x, y);
        if (shown.Count == 0)
        {
            stage.Plate(SceneParts.StageWidth / 2f, 210f, 420f, LM.Get(_view == View.Fallen ? "talent_empty_fallen" : "talent_empty"), size: 18f);
            page.Card(SceneParts.SideLeft, Top, wide, tall).Empty("book", LM.Get("talent_empty_hint"));
            return;
        }
        DrawFamed(page, _picked, wide, tall);
    }

    // 一轴画：挂绳、天地杆、绫边、画心
    private static void Scroll(SceneCanvas canvas, int x, int y, Color32 color, bool picked)
    {
        if (picked) canvas.Glow(x + 35f, y + 66f, 84f, SceneCanvas.Picked, 120);
        Color32 rod = SceneCanvas.Rgb(70, 40, 24), knob = SceneCanvas.Rgb(190, 148, 70), cord = SceneCanvas.Rgb(120, 90, 50), shadow = new(0, 0, 0, 90);
        canvas.Box(x + 7, y + 13, x + 67, y + 130, shadow);
        canvas.Line(x + 35, y, x + 14, y + 7, cord);
        canvas.Line(x + 35, y, x + 55, y + 7, cord);
        canvas.Box(x + 5, y + 11, x + 64, y + 124, SceneCanvas.Shade(color, 0.8f));
        for (int a = x + 7; a < x + 64; a += 4)
            for (int b = y + 13; b < y + 124; b += 4) canvas.Dot(a, b, SceneCanvas.Shade(color, 1.05f));
        foreach (int bar in new[] { y + 7, y + 125 })
        {
            canvas.Box(x + 2, bar, x + 67, bar + 3, rod);
            canvas.Box(x, bar, x + 2, bar + 3, knob);
            canvas.Box(x + 67, bar, x + 69, bar + 3, knob);
        }
        canvas.Box(x + 10, y + 20, x + 59, y + 104, SceneCanvas.Rgb(214, 198, 154));
        canvas.Box(x + 10, y + 20, x + 59, y + 21, SceneCanvas.Rgb(236, 222, 184));
        canvas.Box(x + 10, y + 96, x + 59, y + 104, SceneCanvas.Rgb(190, 172, 128));
        foreach ((int a, int b) in new[] { (14, 99), (22, 102), (48, 100), (42, 103) }) canvas.Across(x + a, x + a + 6, y + b, SceneCanvas.Rgb(170, 152, 110));
        if (picked) canvas.Frame(x + 3, y + 9, x + 66, y + 126, SceneCanvas.Picked);
    }

    private void DrawPortrait(Pane stage, TalentRecord record, float x, float y)
    {
        void Pick()
        {
            _picked = record;
            Refresh();
        }
        string tip = FamousTalentSystem.TitleText(record) + "\n" + LastLine(record);
        stage.Hit(x, y, 140f, 262f, Pick, record.name, tip);
        PersonView view = FamousTalentSystem.ViewOf(record);
        Color32 ink = ShellColors.Hex(0x3A2416);
        bool upright = stage.Vertical(record.name, x + 92f, y + 46f, ink);
        if (!upright) stage.Text(record.name, x + 52f, y + 46f, 64f, 24f, ink, 14f, TextAnchor.MiddleRight);
        stage.Figure(view, x + (upright ? 60f : 70f), y + 202f, 7f, null, Pick);
        Kingdom realm = KingdomOf(record);
        if (realm != null) stage.Flag(realm, x + 24f, y + 46f, 30f);
        stage.Text(FamousTalentSystem.TitleText(record), x + 12f, y + 210f, 116f, 20f, ShellColors.Hex(0xF3E3B8), 14f, TextAnchor.MiddleCenter);
        stage.Text(Mathf.RoundToInt(record.fame).ToString(), x + 12f, y + 228f, 116f, 20f, PeopleKit.Tone(FamousTalentSystem.RankHex(record.rank)), 16f, TextAnchor.MiddleCenter);
    }

    private void DrawFamed(Pane page, TalentRecord record, float wide, float tall)
    {
        PersonView view = FamousTalentSystem.ViewOf(record);
        Kingdom kingdom = KingdomOf(record);
        const float upper = 396f;
        var identity = view.Identity;
        // 没有实体的去宗族窗口的档案页，有实体没有族谱的开原版人物窗口
        UnityAction open = identity?._specificClan != null ? () => SpecificClanWindow.ShowFor(identity, SpecificClanWindow.Page.Profile)
            : view.Body != null ? () => UIHelper.actorClick(view.Body) : null;
        (Pane hero, float at) = page.Hero(SceneParts.SideLeft, Top, wide, upper, new SceneParts.HeroHead
        {
            Ground = ShellArt.Nation(kingdom), Person = view, Faction = ShellPeople.Faction(view, view.Kingdom?.GetEmpire()), Realm = kingdom, Icon = ShellArt.Icon(KindIcon(record)),
            Name = record.name, NameColor = record.alive ? ShellColors.Text : ShellColors.Muted, Note = string.Format(LM.Get("realm_age"), Age(record)),
            Role = FamousTalentSystem.TitleText(record), RoleColor = PeopleKit.Tone(FamousTalentSystem.KindHex(record.kind)),
            Line = view.Alive ? SceneParts.Standing(view) : LastLine(record), Open = open
        });
        const float gap = 6f, high = 46f;
        float half = (wide - 26f - gap) / 2f;
        hero.Stat(13f, at, half, high, KindIcon(record), LM.Get(record.kind == TalentKind.General ? "talent_kind_general" : "talent_kind_minister"), FamousTalentSystem.RankName(record.rank),
            PeopleKit.Tone(FamousTalentSystem.RankHex(record.rank)));
        hero.Stat(13f + half + gap, at, half, high, "seal", LM.Get("talent_metric_fame"), Mathf.RoundToInt(record.fame).ToString(), ShellColors.Gold);
        at += high + gap;
        hero.Stat(13f, at, half, high, "flag", LM.Get("talent_metric_years"), $"{Mathf.Max(0, Date.getYearsSince(record.founded_at))}{LM.Get("Year")}", ShellColors.Cyan);
        hero.Stat(13f + half + gap, at, half, high, "swords", LM.Get("warfare"), view.Exists ? view.Stat("warfare").ToString() : "—");
        hero.Buttons(13f, upper - 43f, wide - 26f, 32f, (LM.Get("court_page_view"), open, true, open != null, null),
            (LM.Get("scheme_page"), () => PeopleKit.Scheme(view), false, PeopleKit.CanScheme(view), null));

        Pane card = page.Card(SceneParts.SideLeft, Top + upper + 8f, wide, tall - upper - 8f, LM.Get("scene_deeds"), "tablet", HistoryDateFormatter.GetYear(record.founded_at));
        float line = 2f;
        if (kingdom != null || !string.IsNullOrEmpty(record.realm_name))
        {
            card.Line(0f, line, card.W, kingdom == null ? ShellArt.Icon("banners") : KingdomFlagSystem.FlagPicture(kingdom) ?? ShellArt.Icon("banners"), RealmName(record), null, null, null,
                kingdom == null ? null : () => KingdomOverviewWindow.Open(kingdom));
            line += 32f;
        }
        card.Line(0f, line, card.W, record.alive ? "hu" : "tablet", LastLine(record), null);
        line += 40f;
        float trait = Mathf.Min(64f, card.H - line);
        card.Trait(TraitOf(record), 0f, line, trait);
        card.Text(FamousTalentSystem.EffectLine(record), trait + 12f, line, card.W - trait - 12f, card.H - line, ShellColors.Green, 14f, TextAnchor.UpperLeft, true);
    }
}
