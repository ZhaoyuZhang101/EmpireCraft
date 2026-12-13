using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.GeneralSystems.Decisions;
using EmpireCraft.Scripts.GeneralSystems.EmpireLaw;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Shell;
using EmpireCraft.Scripts.UI.Shell.Pages;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Windows;

// 恩怨(参考稿 c03)：左边一人一条——恩主、门生、宿敌，由来写在后面，恩往右(绿)、怨往左(红)；
// 右边此人眼下可为的几件事(点了带着去谋划)、刑狱概要、同党
public partial class SpecificClanWindow
{
    private enum TieFilter { All, Grace, Feud }

    private const int MatterCount = 6, MateCount = 6;
    private TieFilter _tieFilter = TieFilter.All;

    private void SetTieFilter(TieFilter filter)
    {
        _tieFilter = filter;
        Pane.ForgetScroll("clan_grudge");
        Refresh();
    }

    private void DrawGrudge(Pane page)
    {
        if (!_tieListed)
        {
            DrawWeb(page);
            return;
        }
        PersonalClanIdentity person = _identity;
        List<(PersonalTie tie, PersonalClanIdentity other)> ties = (person.ties ?? new List<PersonalTie>()).Where(tie => tie != null)
            .Select(tie => (tie, other: SpecificClanManager.getPerson(tie.other))).Where(item => item.other != null)
            .OrderBy(item => item.tie.kind == PersonalTieSystem.Rival ? 0 : item.tie.kind).ToList();
        int feuds = ties.Count(item => item.tie.kind == PersonalTieSystem.Rival);
        RealmShell.Head(page, new (string, bool, UnityEngine.Events.UnityAction)[]
            {
                (LM.Get("scene_web"), false, () => ShowTies(false)), (LM.Get("scene_roster"), true, null),
                (LM.Get("clan_chronicle_all"), _tieFilter == TieFilter.All, () => SetTieFilter(TieFilter.All)),
                (LM.Get("clanw_tie_grace"), _tieFilter == TieFilter.Grace, () => SetTieFilter(TieFilter.Grace)),
                (LM.Get("clanw_tie_feud"), _tieFilter == TieFilter.Feud, () => SetTieFilter(TieFilter.Feud))
            },
            ("phoenix", (ties.Count - feuds).ToString(), ShellColors.Green, LM.Get("clanw_tie_grace")),
            ("swords", feuds.ToString(), ShellColors.Red, LM.Get("clanw_tie_feud")));
        List<(PersonalTie tie, PersonalClanIdentity other)> shown = ties.Where(item =>
            _tieFilter == TieFilter.All || _tieFilter == TieFilter.Feud == (item.tie.kind == PersonalTieSystem.Rival)).ToList();

        Pane card = page.Card(0f, Top, 606f, BodyH, LM.Get("clanw_nav_grudge"), "swords", shown.Count.ToString());
        if (shown.Count == 0) card.Empty("swords", LM.Get("clan_ties_none"));
        else
        {
            const float step = 72f;
            Pane list = card.Scroll(0f, 0f, card.W + 6f, card.H, shown.Count * step, "clan_grudge");
            for (int i = 0; i < shown.Count; i++) TieRow(list, i * step, step - 6f, shown[i].tie, shown[i].other);
        }

        const float right = 614f;
        float width = page.W - right;
        DrawMatters(page.Card(right, Top, width, 262f, LM.Get("clanw_matters"), "brush"));
        DrawRecord(page.Card(right, Top + 270f, width, 150f, LM.Get("clanw_nav_justice"), "chain"), person);
        DrawMates(page, right, Top + 428f, width, BodyH - 428f);
    }

    private void TieRow(Pane list, float y, float height, PersonalTie tie, PersonalClanIdentity other)
    {
        bool feud = tie.kind == PersonalTieSystem.Rival;
        Color32 color = feud ? ShellColors.Red : ShellColors.Green;
        string label = LM.Get(tie.kind switch { 1 => "clan_tie_patron", 2 => "clan_tie_protege", _ => "clan_tie_rival" });
        string cause = string.IsNullOrEmpty(tie.cause) || !LM.Has("tie_cause_" + tie.cause) ? null : LM.Get("tie_cause_" + tie.cause);
        PersonView view = PersonView.Of(other);
        Pane row = list.Cell(0f, y, list.W, height);
        row.Avatar(view, 8f, (height - 50f) / 2f, 50f, ShellPeople.Faction(view, Realm));
        row.Text(other.name, 68f, 10f, 150f, 22f, other.is_alive ? ShellColors.Text : ShellColors.Muted, 17f);
        row.Text(Post(other), 68f, 33f, 150f, 20f, OnOffice(other) ? ShellColors.Gold : ShellColors.Muted, 14f);
        row.Icon(feud ? "swords" : tie.kind == 1 ? "staff" : "open_book", 226f, (height - 28f) / 2f);
        row.Text(label + (cause == null ? "" : " · " + cause), 260f, 8f, list.W - 340f, 24f, color, 15f);
        // 只有恩怨两头，没有深浅：条只分往哪边
        row.Balance(260f, 38f, list.W - 350f, 10f, feud ? -1f : 1f, ShellColors.For, ShellColors.Against);
        string since = tie.since > 0d ? Year(tie.since) : null;
        if (since != null) row.Text(since, list.W - 84f, 0f, 76f, height, ShellColors.Muted, 14f, TextAnchor.MiddleRight);
        row.Hit(0f, 0f, list.W, height, () => Focus(other), other.name, string.Join(" · ", new[] { label, cause, since }.Where(part => part != null)));
    }

    // 此人可为：过秤读数最高的几件，办不成的灰着
    private void DrawMatters(Pane card)
    {
        PersonView view = _view;
        List<DecisionSystem.Advice> matters = !PeopleKit.CanScheme(view) ? new List<DecisionSystem.Advice>()
            : DecisionSystem.AdviseFor(view).GroupBy(advice => advice.id).Select(group => group.First())
                .OrderBy(advice => advice.blocked != null).ThenByDescending(advice => advice.ratio).Take(MatterCount).ToList();
        if (matters.Count == 0)
        {
            card.Text(LM.Get("decision_scale_none_fit"), 0f, 0f, card.W, card.H, ShellColors.Muted, 15f, TextAnchor.MiddleCenter);
            return;
        }
        float width = (card.W - 12f) / 3f, height = (card.H - 6f) / 2f;
        for (int i = 0; i < matters.Count; i++)
        {
            DecisionSystem.Advice advice = matters[i];
            bool blocked = advice.blocked != null;
            card.Tile(i % 3 * (width + 6f), i / 3 * (height + 6f), width, height, SchemePage.IconOf(advice.id), SchemePage.NameOf(advice.id),
                blocked ? LM.Get(advice.blocked) : advice.ratio.ToString("0.00"),
                blocked ? ShellColors.Locked : advice.ratio >= DecisionScale.Threshold ? ShellColors.Green : ShellColors.Orange, enabled: !blocked,
                action: () => PeopleKit.Scheme(view, advice.id), body: SchemePage.InfoOf(advice.id), iconSize: 36f);
        }
    }

    // 刑狱概要：前科饼、在押；点了去刑狱页
    private void DrawRecord(Pane card, PersonalClanIdentity person)
    {
        List<LawConvictionRecord> convictions = EmpireLawSystem.GetConvictions(person).Where(record => record != null).ToList();
        LawImprisonment prison = person.is_alive && EmpireLawSystem.IsImprisoned(person) ? person.law_imprisonment : null;
        if (convictions.Count == 0 && prison == null)
        {
            card.Icon("chain", card.W / 2f - 60f, (card.H - 28f) / 2f, 28f, true);
            card.Text(LM.Get("label_none"), card.W / 2f - 26f, 0f, 120f, card.H, ShellColors.Muted, 15f);
        }
        else
        {
            var kinds = convictions.GroupBy(record => record.Crime).OrderByDescending(group => group.Count()).Take(4).ToList();
            Color32[] colors = { ShellColors.Red, ShellColors.Orange, ShellColors.Purple, ShellColors.Muted };
            float side = kinds.Count == 0 ? 0f : card.Pie(kinds.Select((group, i) => ((float)group.Count(), colors[i], (Sprite)null)).ToList(), 0f, 0f, 20, 8) + 10f;
            float y = 0f;
            if (prison != null)
            {
                card.Text(string.Format(LM.Get("law_person_imprisoned"), LawPanel.YearsLeft(prison)), side, y, card.W - side, 24f, ShellColors.Orange, 15f);
                y += 24f;
            }
            for (int i = 0; i < kinds.Count && y + 22f <= card.H; i++)
            {
                card.Fill(side, y + 6f, 10f, 10f, colors[i]);
                card.Text((kinds[i].Key is LawType type ? EmpireLawSystem.GetLawName(type) : Dash) + " × " + kinds[i].Count(), side + 16f, y, card.W - side - 16f, 22f,
                    ShellColors.Text, 14f);
                y += 22f;
            }
        }
        card.Hit(0f, 0f, card.W, card.H, () => Go(Page.Justice), LM.Get("clanw_nav_justice"), string.Format(LM.Get("clan_profile_conviction_count"), convictions.Count));
    }

    // 同党：同一派里名望最高的几位
    private void DrawMates(Pane page, float x, float y, float width, float height)
    {
        FixedFaction faction = ShellPeople.Faction(_view, Realm);
        List<PersonView> mates = faction?.Members == null ? new List<PersonView>()
            : faction.Members.Where(id => id > 0 && id != _view.Id).Distinct().Take(400).Select(id => PersonView.Of(id, -1L)).Where(mate => mate.Alive)
                .OrderByDescending(mate => mate.Renown).Take(MateCount).ToList();
        Pane card = page.Card(x, y, width, height, faction == null ? LM.Get("clanw_mates") : faction.Name,
            faction == null ? ShellArt.Icon("banners") : ShellArt.Emblem(faction, _realm), faction?.Count.ToString());
        if (mates.Count == 0)
        {
            card.Text(LM.Get("label_none"), 0f, 0f, card.W, card.H, ShellColors.Muted, 15f, TextAnchor.MiddleCenter);
            return;
        }
        float cell = (card.W - 6f) / 2f, tall = (card.H - 12f) / 3f;
        for (int i = 0; i < mates.Count; i++)
        {
            PersonView mate = mates[i];
            PersonalClanIdentity identity = mate.Identity;
            card.Person(i % 2 * (cell + 6f), i / 2 * (tall + 6f), cell, tall, mate, mate.Name, identity == null ? ShellPeople.Rank(mate) : Post(identity),
                action: identity == null ? null : () => Focus(identity));
        }
    }
}
