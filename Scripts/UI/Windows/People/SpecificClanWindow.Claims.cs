using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.System;
using EmpireCraft.Scripts.UI.Shell;
using EmpireCraft.Scripts.UI.Shell.Pages;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Windows;

// 继承权(参考稿 heirs02，用户 2026-12-27"每个人能详细的看到自己的继承权")：一国一行——排第几、谁排在前面、血缘怎么连上、结果如何；
// 另有子女各自的指望、与配偶的婚事。算法见 HeirLine
public partial class SpecificClanWindow
{
    private const float ClaimHead = 90f;
    private int _claimTab;
    // 一页里要问几回，算过的这一轮接着用
    private (long person, float at, List<HeirLine.Claim> claims) _claims = (-1L, 0f, null);

    private static string H(string key) => LM.Get("heirs_" + key);
    private static string H(string key, params object[] args) => string.Format(LM.Get("heirs_" + key), args);

    // 有王族血缘(或正当着君主)的才摆
    private bool ClaimsShown() => _identity is { is_alive: true } && (KingdomRulers.IsRuler(_view) || HeirLine.HasBlood(_identity) || _page == Page.Claims);

    private List<HeirLine.Claim> Claims(PersonalClanIdentity person)
    {
        if (person.id != _identity.id) return HeirLine.Claims(person);
        if (_claims.claims == null || _claims.person != person.id || Time.unscaledTime - _claims.at > 1f) _claims = (person.id, Time.unscaledTime, HeirLine.Claims(person));
        return _claims.claims;
    }

    private static (string icon, Color32 bar, Color32 word) ToneOf(HeirLine.Standing standing) => standing switch
    {
        HeirLine.Standing.Crown => ("west_crown", ShellColors.Hex(0xC9A040), ShellColors.Gold),
        HeirLine.Standing.Union => ("banners", ShellColors.Hex(0x7FAEE8), ShellColors.Cyan),
        HeirLine.Standing.Contest => ("great_helm", ShellColors.Orange, ShellColors.Orange),
        HeirLine.Standing.Next => ("tablet", ShellColors.Neutral, ShellColors.Text),
        HeirLine.Standing.Barred => ("edict", ShellColors.Neutral, ShellColors.Muted),
        _ => ("book", ShellColors.Neutral, ShellColors.Muted)
    };

    private static string WordOf(HeirLine.Claim claim) =>
        claim.Standing == HeirLine.Standing.Barred ? H("why_" + claim.Why) : H("end_" + claim.Standing.ToString().ToLowerInvariant());

    private void DrawClaims(Pane page)
    {
        void Turn(int tab)
        {
            _claimTab = tab;
            Refresh();
        }
        string house = _sc == null ? LM.Get("label_none") : _sc.GetDisplayName();
        RealmShell.Head(page, new[] { "claims", "children", "matches" }.Select((name, i) => (H("tab_" + name), _claimTab == i, (UnityEngine.Events.UnityAction)(() => Turn(i)))).ToArray(),
            ("gentry", house, ShellColors.Text, _standing.text));
        if (_claimTab == 1) DrawClaimChildren(page);
        else if (_claimTab == 2) DrawClaimMatches(page);
        else DrawClaimRows(page);
    }

    private void DrawClaimRows(Pane page)
    {
        List<HeirLine.Claim> claims = Claims(_identity);
        List<Kingdom> reigns = PersonalUnionService.GetRealms(_view), firsts = claims.Where(claim => claim.Rank == 1).Select(claim => claim.Realm).ToList();
        Pane head = page.WholeCard(0f, Top, page.W, ClaimHead);
        List<Kingdom> crowns = reigns.Concat(firsts).ToList();
        float x = 16f;
        foreach (Kingdom realm in crowns.Take(4))
        {
            head.Flag(realm, x, 26f, 54f, () => KingdomOverviewWindow.Open(realm, ThronePage.Id));
            x += 57f;
        }
        if (crowns.Count == 0) head.Icon("book", x, 31f);
        x += crowns.Count == 0 ? 42f : 14f;
        // 眼下的一句话：在位几国、将得几国、最近的一国排第几
        string title = reigns.Count > 0 && firsts.Count > 0 ? H("sum_more", reigns.Count, firsts.Count) : reigns.Count > 0 ? H("sum_reigns", reigns.Count)
            : firsts.Count > 1 ? H("sum_crowns", firsts.Count) : firsts.Count == 1 ? H("sum_crown", firsts[0].GetKingdomName())
            : claims.FirstOrDefault(claim => claim.Rank > 0) is { } best ? H("sum_best", best.Realm.GetKingdomName(), best.Rank) : H("sum_none");
        (string icon, string text)[] counts =
        {
            ("west_crown", H("count_first", firsts.Count)), ("great_helm", H("count_contest", claims.Count(claim => claim.Standing == HeirLine.Standing.Contest))),
            ("tablet", H("count_all", claims.Count(claim => claim.Standing != HeirLine.Standing.Barred)))
        };
        float right = head.W - 14f;
        foreach ((string icon, string text) in counts.Reverse())
        {
            right -= 33f + Pane.TextWidth(text, 15f);
            head.IconText(icon, text, right, 31f, size: 15f);
            right -= 18f;
        }
        head.Text(title, x, 20f, right - x, 26f, ShellColors.Gold, 18f);
        head.Text(Post(_identity) + " · " + string.Format(LM.Get("realm_age"), _identity.age), x, 47f, right - x, 22f, ShellColors.Muted, 14f);

        float y = Top + ClaimHead + Gap, height = BodyH - ClaimHead - Gap;
        if (claims.Count == 0)
        {
            page.Card(0f, y, page.W, height).Empty("west_crown", H("claims_none"));
            return;
        }
        float row = Mathf.Clamp((height + Gap) / claims.Count, 104f, 146f);
        Pane list = page.Scroll(0f, y, page.W, height, claims.Count * row - Gap, "clan_claims");
        for (int i = 0; i < claims.Count; i++) DrawClaim(list, claims[i], i * row, row - Gap);
    }

    private void DrawClaim(Pane list, HeirLine.Claim claim, float y, float height)
    {
        (string icon, Color32 bar, Color32 word) = ToneOf(claim.Standing);
        Pane card = list.WholeCard(0f, y, list.W, height, on: claim.Rank == 1);
        float middle = height / 2f;
        card.Fill(0f, 0f, 6f, height, bar);
        card.Flag(claim.Realm, 18f, middle - 24f, 66f, () => KingdomOverviewWindow.Open(claim.Realm, ThronePage.Id));
        card.Text(claim.Realm.GetKingdomName(), 100f, middle - 27f, 104f, 25f, ShellColors.Text, 16f);
        card.Text(claim.Rank > 0 ? H("rank", claim.Rank) : H("rank_none"), 100f, middle + 2f, 104f, 24f, claim.Rank == 1 ? ShellColors.Gold : ShellColors.Muted, 15f);

        // 排在前面的人
        const float ahead = 208f;
        card.Text(H("ahead"), ahead, middle - 32f, 180f, 20f, ShellColors.Muted, 13f);
        if (claim.Rank == 1) card.Text(H("ahead_none"), ahead, middle - 6f, 180f, 26f, ShellColors.Gold, 15f);
        else if (claim.Ahead.Count == 0) card.Text(claim.Rank == 0 && claim.Why == null ? H("ahead_many") : "—", ahead, middle - 6f, 180f, 26f, ShellColors.Muted, 15f);
        else
        {
            for (int i = 0; i < claim.Ahead.Count && i < 4; i++)
            {
                PersonView before = PersonView.Of(claim.Ahead[i]);
                card.Avatar(before, ahead + i * 37f, middle - 10f, 35f, null, () => ShellPeople.Open(before), claim.Realm);
            }
            if (claim.Ahead.Count > 4) card.Text("+" + (claim.Ahead.Count - 4), ahead + 4f * 37f + 2f, middle - 6f, 40f, 26f, ShellColors.Muted, 14f);
        }

        string end = WordOf(claim);
        float tail = Pane.TextWidth(end, 15f) + 48f, x = 404f;
        card.IconText(icon, end, card.W - tail, middle - 14f, word, 15f);
        // 血缘怎么连上：从那一国的君主到本人，各写是本人的什么人
        if (claim.Chain.Count < 2) card.Text(H("same_clan"), x, middle - 13f, 260f, 26f, ShellColors.Muted, 15f);
        else
        {
            List<PersonalClanIdentity> chain = claim.Chain;
            float step = Mathf.Min(82f, (card.W - tail - x - 12f) / chain.Count);
            for (int i = 0; i < chain.Count; i++)
            {
                PersonalClanIdentity link = chain[i];
                bool self = link.id == _identity.id;
                PersonView view = PersonView.Of(link);
                if (i > 0) card.Fill(x + i * step - step + 40f, middle - 12f, step - 44f, 3f, ShellColors.Neutral);
                card.Avatar(view, x + i * step, middle - 30f, 36f, null, () => ShellPeople.Open(view), claim.Realm);
                card.Text(self ? LM.Get("clan_rel_self") : LineageKinship.Term(_identity, link), x + i * step + 18f - step / 2f, middle + 10f, step, 20f,
                    self ? ShellColors.Gold : ShellColors.Muted, 13f, TextAnchor.MiddleCenter);
                card.Hit(x + i * step, middle - 30f, 36f, 60f, () => ShellPeople.Open(view), link.name, Life(link));
            }
        }
        card.Hit(card.W - tail, 0f, tail, height, null, end, H("end_" + claim.Standing.ToString().ToLowerInvariant() + "_tip"));
    }

    // 子女：每人在哪几国有名次
    private void DrawClaimChildren(Pane page)
    {
        List<PersonalClanIdentity> children = SpecificClanManager.getChildren(_identity).Select(pair => pair.Item2).Where(person => person is { is_alive: true })
            .Distinct().OrderByDescending(person => person.age).ThenBy(person => person.id).ToList();
        Pane card = page.Card(0f, Top, page.W, BodyH, H("tab_children"), "phoenix", H("people", children.Count));
        if (children.Count == 0)
        {
            card.Empty("phoenix", H("children_none"));
            return;
        }
        const float row = 84f;
        Pane list = card.Scroll(0f, 0f, card.W, card.H, children.Count * row, "clan_heirs");
        for (int i = 0; i < children.Count; i++) DrawHopeful(list, children[i], LineageKinship.Term(_identity, children[i]), i * row, row - Gap, null);
    }

    // 一个人一行：头像、名字、各国的旗与名次
    private void DrawHopeful(Pane list, PersonalClanIdentity person, string kin, float y, float height, Kingdom born)
    {
        PersonView view = PersonView.Of(person);
        Pane cell = list.Cell(0f, y, list.W, height);
        float middle = height / 2f;
        cell.Avatar(view, 12f, middle - 25f, 50f, null, () => ShellPeople.Open(view), _realm);
        cell.Text(person.name, 76f, middle - 24f, 190f, 24f, ShellColors.Text, 16f);
        cell.Text(kin + " · " + string.Format(LM.Get("realm_age"), person.age) + (born == null ? "" : " · " + born.GetKingdomName()), 76f, middle + 1f, 190f, 22f, ShellColors.Muted, 14f);
        cell.Hit(70f, 0f, 200f, height, () => Focus(person, Page.Claims), person.name, H("see_claims"));
        List<Kingdom> reigns = PersonalUnionService.GetRealms(view);
        List<(Kingdom realm, string word, Color32 color)> marks = reigns.Select(realm => (realm, H("reigning"), ShellColors.Gold))
            .Concat(Claims(person).Where(claim => claim.Rank > 0).Select(claim => (claim.Realm, H("rank", claim.Rank), ToneOf(claim.Standing).word))).ToList();
        if (marks.Count == 0)
        {
            cell.Text(H("claims_none"), 284f, 0f, cell.W - 294f, height, ShellColors.Muted, 15f);
            return;
        }
        const float wide = 128f;
        int room = Mathf.Max(1, Mathf.FloorToInt((cell.W - 284f) / wide));
        for (int i = 0; i < marks.Count && i < room; i++)
        {
            (Kingdom realm, string word, Color32 color) = marks[i];
            float x = 284f + i * wide;
            cell.Flag(realm, x, middle - 14f, 40f, () => KingdomOverviewWindow.Open(realm, ThronePage.Id));
            cell.Text(realm.GetKingdomName(), x + 47f, middle - 23f, wide - 52f, 22f, ShellColors.Text, 14f);
            cell.Text(word, x + 47f, middle, wide - 52f, 22f, color, 14f);
        }
    }

    // 婚约：配偶是哪一国王室的、有什么继承权；两国婚约还余几年
    private void DrawClaimMatches(Pane page)
    {
        List<PersonalClanIdentity> spouses = new[] { _identity.lover.identity }.Concat(_identity.concubines.Select(pair => pair.identity)).Where(id => id > 0L).Distinct()
            .Select(SpecificClanManager.getPerson).Where(person => person is { is_alive: true }).ToList();
        Pane card = page.Card(0f, Top, page.W, BodyH, H("tab_matches"), "phoenix", H("people", spouses.Count));
        if (spouses.Count == 0)
        {
            card.Empty("phoenix", H("spouse_none"));
            return;
        }
        const float row = 84f;
        Kingdom home = KinRoster.KingdomOf(_identity);
        Pane list = card.Scroll(0f, 0f, card.W, card.H, spouses.Count * row, "clan_heirs");
        for (int i = 0; i < spouses.Count; i++)
        {
            PersonalClanIdentity spouse = spouses[i];
            SpecificClan born = SpecificClanManager.getPerson(spouse.father)?._specificClan ?? spouse._specificClan;
            Kingdom realm = home == null ? null : World.world.kingdoms.list.FirstOrDefault(kingdom => kingdom != home && RoyalMarriageSystem.PactLeft(home, kingdom) > 0 &&
                                                                                                     SpecificClanManager.SameLineage(KingdomRulers.HouseOf(kingdom), born));
            string kin = LM.Get(i > 0 || spouse.id != _identity.lover.identity ? "clan_rel_consort" : spouse.sex == ActorSex.Male ? "clan_rel_husband" : "clan_rel_wife");
            DrawHopeful(list, spouse, kin, i * row, row - Gap, realm);
            if (realm != null)
                list.Text(H("pact_left", RoyalMarriageSystem.PactLeft(home, realm)), list.W - 150f, i * row + 4f, 140f, 20f, ShellColors.Green, 13f, TextAnchor.MiddleRight);
        }
    }
}
