using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.System;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Windows;

// 恩怨·往来(参考稿 f09)：本人在当中，恩(门生故旧、至亲)在右、怨在左，越要紧的越近、线越粗；线上的图标是由来。
// 右边是点着的那人与本人眼下可为的事。名单、刑狱、同党在第二种看法
public partial class SpecificClanWindow
{
    private sealed class Bond
    {
        public PersonalClanIdentity Other;
        public PersonalTie Tie;
        public bool Feud;
        // 0 ~ 1：多要紧
        public float Weight;
        public string Icon, Word;
        public float X, Y;
    }

    private bool _tieListed;
    private long _bondId = -1L;

    private void ShowTies(bool listed)
    {
        _tieListed = listed;
        Refresh();
    }

    private static (float weight, string icon) CauseOf(string cause) => cause switch
    {
        PersonalTieSystem.CauseKinKilled => (1f, "axe"), "confiscated" => (0.85f, "farmland"), PersonalTieSystem.CauseCaptured => (0.75f, "chain"),
        PersonalTieSystem.CauseImpeached => (0.7f, "sentencing"), PersonalTieSystem.CauseDismissed => (0.6f, "hu"), PersonalTieSystem.CauseRank => (0.5f, "token"),
        PersonalTieSystem.CauseExam => (0.6f, "open_book"), PersonalTieSystem.CauseFavourite => (0.4f, "heat_flag"), "marriage" => (0.7f, "phoenix"),
        "palace_favorite" => (0.6f, "crown"), "palace_rebuke" => (0.5f, "edict"), _ => (0.5f, null)
    };

    private List<Bond> Bonds()
    {
        var bonds = new List<Bond>();
        foreach (PersonalTie tie in _identity.ties ?? new List<PersonalTie>())
        {
            PersonalClanIdentity other = tie == null ? null : SpecificClanManager.getPerson(tie.other);
            if (other == null) continue;
            (float weight, string icon) = CauseOf(tie.cause);
            bool feud = tie.kind == PersonalTieSystem.Rival;
            string word = LM.Get(tie.kind switch { PersonalTieSystem.Patron => "clan_tie_patron", PersonalTieSystem.Protege => "clan_tie_protege", _ => "clan_tie_rival" });
            if (!string.IsNullOrEmpty(tie.cause) && LM.Has("tie_cause_" + tie.cause)) word = feud ? LM.Get("tie_cause_" + tie.cause) : word + " · " + LM.Get("tie_cause_" + tie.cause);
            bonds.Add(new Bond { Other = other, Tie = tie, Feud = feud, Weight = weight, Icon = icon ?? (feud ? "swords" : "staff"), Word = word });
        }
        // 至亲补在恩这一边，至多六人
        void Kin(ClanRelation relation, PersonalClanIdentity person, float weight, string icon)
        {
            if (person == null || !person.is_alive || bonds.Count(bond => !bond.Feud) >= 6 || bonds.Any(bond => bond.Other.id == person.id)) return;
            bonds.Add(new Bond { Other = person, Weight = weight, Icon = icon, Word = RelationTag(relation, person) });
        }
        if (_identity.hasLover()) Kin(ClanRelation.LOV, SpecificClanManager.getPerson(_identity.lover.identity), 0.9f, "phoenix");
        Kin(ClanRelation.FAT, SpecificClanManager.getPerson(_identity.father), 0.9f, "gentry");
        Kin(ClanRelation.MOM, SpecificClanManager.getPerson(_identity.mother), 0.85f, "gentry");
        foreach ((ClanRelation relation, PersonalClanIdentity person) in SpecificClanManager.getChildren(_identity)) Kin(relation, person, 0.75f, "bamboo");
        foreach ((ClanRelation relation, PersonalClanIdentity person) in SpecificClanManager.GetSiblingsWithRelation(_identity)) Kin(relation, person, 0.55f, "houses");
        return bonds;
    }

    private void DrawWeb(Pane page)
    {
        List<Bond> bonds = Bonds();
        int feuds = bonds.Count(bond => bond.Feud);
        RealmShell.Head(page, new (string, bool, UnityEngine.Events.UnityAction)[] { (LM.Get("scene_web"), true, null), (LM.Get("scene_roster"), false, () => ShowTies(true)) });
        const float middleX = SceneParts.StageWidth / 2f, middleY = BodyH / 2f;
        var canvas = new SceneCanvas(SceneParts.StageWidth, BodyH, SceneCanvas.Rgb(30, 33, 28));
        int cx = canvas.W / 2, cy = canvas.H / 2;
        for (int x = 0; x < canvas.W; x++)
        {
            float part = (x - cx) / (float)cx, left = Mathf.Max(0f, -part), right = Mathf.Max(0f, part);
            canvas.Down(x, 0, canvas.H - 1, SceneCanvas.Rgb(30 + (int)(34f * left), 33 + (int)(18f * right) - (int)(8f * left), 28 - (int)(4f * Mathf.Abs(part))));
        }
        foreach (float radius in new[] { 70f, 104f, 140f }) canvas.Oval(cx, cy, radius, radius, SceneCanvas.Rgb(58, 62, 50), true);
        for (int y = 0; y < canvas.H; y += 8) canvas.Down(cx, y, y + 3, SceneCanvas.Rgb(84, 88, 72));
        foreach (bool feud in new[] { true, false })
        {
            List<Bond> side = bonds.Where(bond => bond.Feud == feud).ToList();
            for (int i = 0; i < side.Count; i++)
            {
                float angle = side.Count == 1 ? 0f : Mathf.Lerp(-76f, 76f, i / (side.Count - 1f)), reach = Mathf.Lerp(278f, 222f, side[i].Weight);
                side[i].X = middleX + Mathf.Cos(angle * Mathf.Deg2Rad) * reach * (feud ? -1f : 1f);
                side[i].Y = middleY - 8f + Mathf.Sin(angle * Mathf.Deg2Rad) * reach;
            }
        }
        foreach (Bond bond in bonds)
        {
            int thick = 1 + Mathf.RoundToInt(bond.Weight * 3f);
            canvas.Line(cx, cy, bond.X / 2f, bond.Y / 2f, SceneCanvas.Ink, thick + 2);
            canvas.Line(cx, cy, bond.X / 2f, bond.Y / 2f, bond.Feud ? ShellColors.Against : ShellColors.For, thick);
        }
        Pane stage = canvas.Place(page, 0f, Top, SceneParts.StageWidth, BodyH);
        stage.IconText("swords", $"{LM.Get("clanw_tie_feud")} {feuds}", 16f, 14f, ShellColors.Red, 20f);
        string grace = $"{LM.Get("clanw_tie_grace")} {bonds.Count - feuds}";
        stage.IconText("phoenix", grace, SceneParts.StageWidth - 52f - Pane.TextWidth(grace, 20f), 14f, ShellColors.Green, 20f);
        Bond picked = bonds.FirstOrDefault(bond => bond.Other.id == _bondId) ?? bonds.OrderByDescending(bond => bond.Tie != null).ThenByDescending(bond => bond.Weight).FirstOrDefault();
        foreach (Bond bond in bonds) DrawBond(stage, bond, bond == picked, middleX, middleY);
        stage.Fill(middleX - 61f, middleY - 61f, 122f, 122f, ShellColors.RingOn);
        stage.Fill(middleX - 58f, middleY - 58f, 116f, 116f, ShellColors.Trough);
        stage.Avatar(_view, middleX - 58f, middleY - 58f, 116f, ShellPeople.Faction(_view, Realm), () => ShellPeople.Open(_view), _realm);

        float wide = page.W - SceneParts.SideLeft;
        const float upper = 312f;
        if (picked == null) page.Card(SceneParts.SideLeft, Top, wide, upper).Empty("swords", LM.Get("clan_ties_none"));
        else DrawBondCard(page, picked, wide, upper);
        DrawMatters(page.Card(SceneParts.SideLeft, Top + upper + Gap, wide, BodyH - upper - Gap, LM.Get("clanw_matters"), "brush"));
    }

    private void DrawBond(Pane stage, Bond bond, bool on, float middleX, float middleY)
    {
        const float size = 72f;
        PersonView view = PersonView.Of(bond.Other);
        Color32 color = bond.Feud ? ShellColors.Against : ShellColors.For;
        float markX = Mathf.Lerp(middleX, bond.X, 0.52f), markY = Mathf.Lerp(middleY, bond.Y, 0.52f);
        stage.Fill(markX - 17f, markY - 17f, 34f, 34f, color);
        stage.Fill(markX - 15f, markY - 15f, 30f, 30f, ShellColors.Trough);
        stage.Icon(bond.Icon, markX - 14f, markY - 14f);
        void Pick()
        {
            _bondId = bond.Other.id;
            Refresh();
        }
        if (on) stage.Fill(bond.X - size / 2f - 3f, bond.Y - size / 2f - 3f, size + 6f, size + 6f, SceneCanvas.Picked);
        stage.Fill(bond.X - size / 2f, bond.Y - size / 2f, size, size, ShellColors.Trough);
        stage.Avatar(view, bond.X - size / 2f, bond.Y - size / 2f, size, ShellPeople.Faction(view, Realm), Pick, _realm);
        stage.Plate(bond.X, bond.Y + size / 2f + 4f, 124f, bond.Other.name, bond.Word, false, bond.Feud ? ShellColors.Red : ShellColors.Green, 14f, Pick);
    }

    private void DrawBondCard(Pane page, Bond bond, float wide, float height)
    {
        PersonalClanIdentity other = bond.Other;
        PersonView view = PersonView.Of(other);
        (Pane card, float at) = page.Hero(SceneParts.SideLeft, Top, wide, height, new SceneParts.HeroHead
        {
            Ground = bond.Feud ? ShellColors.Hex(0x7D2C22) : ShellColors.Hex(0x3E5A38), Person = view, Faction = ShellPeople.Faction(view, Realm), Realm = _realm, Name = other.name,
            Note = LM.Get(bond.Feud ? "clanw_tie_feud" : "clanw_tie_grace"), Role = Post(other), RoleColor = OnOffice(other) ? ShellColors.Gold : ShellColors.Muted,
            Line = SceneParts.Standing(view), Open = () => ShellPeople.Open(view)
        });
        card.Line(13f, at, wide - 26f, bond.Icon, bond.Word, bond.Tie != null && bond.Tie.since > 0d ? Year(bond.Tie.since) : "", bond.Feud ? ShellColors.Red : ShellColors.Green);
        card.Buttons(13f, height - 43f, wide - 26f, 32f, (LM.Get("court_page_view"), () => Focus(other), true, true, null),
            (LM.Get("scene_reconcile"), () =>
            {
                PersonalTieSystem.Reconcile(_identity, other);
                Refresh();
            }, false, bond.Feud, LM.Get("scene_reconcile_tip")));
    }
}
