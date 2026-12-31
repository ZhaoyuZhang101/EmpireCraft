using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Shell.Pages;

// 王位·次序(参考稿 heirs01、heirs04，用户 2026-12-27 认可)：上面一级级矮下去的台阶是继位次序；
// 西方下面是今日传位归谁、外邦谁有指望，别处是不在次序里的近亲与和亲。算法见 HeirLine
public sealed partial class ThronePage
{
    private const float StairsHeight = 412f;
    private const int StairCount = 6;
    private static readonly float[] StairTall = { 184f, 158f, 134f, 114f, 98f, 84f };
    private static readonly Color32 Seat = ShellColors.Hex(0x7A2C20), SeatEdge = ShellColors.Hex(0xA8493A), First = ShellColors.Hex(0x5A4A20), Stair = ShellColors.Hex(0x3A3D33);

    private int _stair;

    private static string H(string key) => LM.Get("heirs_" + key);
    private static string H(string key, params object[] args) => string.Format(LM.Get("heirs_" + key), args);

    private static (string, string, Color32, string)[] OrderFacts(Kingdom realm)
    {
        SpecificClan house = KingdomRulers.HouseOf(realm);
        int kin = house == null ? 0 : SpecificClanManager.LineageClans(house).Sum(clan => clan.LivingPeople.Count);
        return new[]
        {
            LawFact(realm),
            ("gentry", H("people", kin), ShellColors.Text, H("house_tip"))
        };
    }

    // 西方照本家规矩传位的写规矩名(见 WesternThrones)，别的写继承法
    private static (string, string, Color32, string) LawFact(Kingdom realm)
    {
        WesternThroneRules.Custom custom = WesternThrones.Of(realm);
        if (custom == WesternThroneRules.Custom.None)
            return ("tablet", LM.Get("option_succession_law" + (int)realm.GetSuccessionLaw()), ShellColors.Text, H("law_tip"));
        string key = "west_custom_" + custom.ToString().ToLowerInvariant();
        return ("tablet", LM.Get(key), ShellColors.Text, LM.Get(key + "_tip"));
    }

    private void DrawOrder(Pane page, float top)
    {
        List<HeirLine.Entry> line = HeirLine.Of(_realm);
        List<(Kingdom realm, PersonalClanIdentity heir, HeirLine.BequestKind kind)> bequest = HeirLine.Bequest(_realm);
        foreach (HeirLine.Entry entry in line) entry.Gains = bequest.Where(item => item.heir?.id == entry.Identity.id).Select(item => item.realm).ToList();
        List<(PersonalClanIdentity person, string why)> barred = HeirLine.Barred(_realm, line);
        DrawStairs(page, top, line, West && line.Count <= StairCount ? barred : new List<(PersonalClanIdentity, string)>(), bequest.Count);
        float y = top + StairsHeight + Gap, height = page.H - y, half = (page.W - Gap) / 2f;
        if (West)
        {
            int heirs = bequest.Where(item => item.heir != null).Select(item => item.heir.id).Distinct().Count();
            DrawBequest(page.Card(0f, y, half, height, H("bequest"), "banners", bequest.Count > 1 ? H("bequest_sum", bequest.Count, heirs) : null), bequest);
            List<HeirLine.Entry> abroad = line.Where(entry => entry.Abroad != null).ToList();
            DrawAbroad(page.Card(half + Gap, y, half, height, H("abroad"), "envoy", H("people", abroad.Count)), abroad);
            return;
        }
        DrawBarred(page.Card(0f, y, half, height, H("barred"), "edict", H("people", barred.Count)), barred);
        DrawMatches(page.Card(half + Gap, y, half, height, H("heqin"), "envoy", H("heqin_note")), HeirLine.Couples(_realm), false);
    }

    // ───────── 台阶 ─────────
    private void DrawStairs(Pane page, float top, List<HeirLine.Entry> line, List<(PersonalClanIdentity person, string why)> barred, int realms)
    {
        int pages = Mathf.Max(1, Mathf.CeilToInt(line.Count / (float)StairCount));
        _stair = Mathf.Clamp(_stair, 0, pages - 1);
        Pane card = page.WholeCard(0f, top, page.W, StairsHeight, H(West ? "who" : "who_east"), West ? "west_crown" : "tablet", pages > 1 ? null : H(West ? "who_note" : "who_east_note"));
        card.Pager(card.W - Pane.CardPadX, 7f, _stair, pages, turn =>
        {
            _stair = turn;
            _redraw();
        });
        Pane stage = card.Sub(Pane.CardPadX, Pane.CardPadY + Pane.CardHead + 2f, card.W - 2f * Pane.CardPadX, StairsHeight - 2f * Pane.CardPadY - Pane.CardHead - 2f, "Stairs");
        const float seat = 150f;
        DrawSeat(stage, seat, realms);
        List<HeirLine.Entry> shown = line.Skip(_stair * StairCount).Take(StairCount).ToList();
        // 位子有余才把不能继位的近亲摆在最后
        int left = _stair == pages - 1 ? Mathf.Min(barred.Count, StairCount - shown.Count, 1) : 0, slots = shown.Count + left;
        if (slots == 0)
        {
            stage.Text(H("nobody"), seat + 20f, 0f, stage.W - seat - 20f, stage.H, ShellColors.Muted, 16f, TextAnchor.MiddleCenter);
            return;
        }
        float width = Mathf.Min(190f, (stage.W - seat - slots * Gap) / slots);
        for (int i = 0; i < shown.Count; i++) DrawStair(stage, shown[i], i, seat + Gap + i * (width + Gap), width);
        for (int i = 0; i < left; i++) DrawOut(stage, barred[i], shown.Count + i, seat + Gap + (shown.Count + i) * (width + Gap), width);
    }

    private void DrawSeat(Pane stage, float width, int realms)
    {
        const float tall = 178f, face = 76f;
        float y = stage.H - tall;
        PersonView ruler = _realm.RulerPerson();
        stage.Fill(0f, y, width, tall, Seat);
        stage.Fill(0f, y, width, 4f, SeatEdge);
        if (!ruler.Exists)
        {
            stage.Text(H("vacant"), 0f, y - 34f, width, 24f, ShellColors.Muted, 16f, TextAnchor.MiddleCenter);
        }
        else
        {
            stage.Icon("west_crown", width / 2f - 14f, y - 48f - face - 27f);
            stage.Avatar(ruler, (width - face) / 2f, y - 48f - face, face, null, () => ShellPeople.Open(ruler), _realm);
            stage.Text(ruler.Name, 0f, y - 46f, width, 24f, ShellColors.Gold, 16f, TextAnchor.MiddleCenter);
            stage.Text(string.Format(LM.Get("realm_age"), ruler.Age), 0f, y - 23f, width, 20f, ShellColors.Muted, 14f, TextAnchor.MiddleCenter);
        }
        List<Kingdom> held = ruler.Exists ? PersonalUnionService.GetRealms(ruler).OrderByDescending(realm => realm == _realm).ToList() : new List<Kingdom>();
        if (held.Count == 0) held.Add(_realm);
        stage.Text(held.Count > 1 ? H("holds", held.Count) : _realm.GetKingdomName(), 4f, y + 12f, width - 8f, 24f, ShellColors.Gold, 16f, TextAnchor.MiddleCenter);
        DrawFlags(stage, held, 0f, y + 44f, width, held.Count > 1 ? 40f : 60f);
        if (RegencySystem.Of(_realm) != null)
        {
            DrawRegent(stage, y + 100f, width);
            return;
        }
        if (!WedlockSystem.Applies(_realm)) return;
        DrawSuit(stage, WedlockCase.Annul, "annul", y + 102f, width);
        DrawSuit(stage, WedlockCase.Legitimate, "legit", y + 138f, width);
    }

    // 有摄政的：座下写摄政是谁、势力几分，成年不还政的可以夺权(见 RegencySystem)
    private void DrawRegent(Pane stage, float y, float width)
    {
        const float face = 30f;
        PersonView regent = RegencySystem.Regent(_realm);
        string blocked = RegencySystem.Blocker(_realm), title = LM.Get("regency_strike");
        stage.Avatar(regent, 8f, y, face, null, () => ShellPeople.Open(regent), _realm);
        stage.Text(regent.Name, 8f + face + 5f, y - 2f, width - face - 17f, 18f, ShellColors.Text, 14f);
        stage.Text(LM.Get("regency_kind_" + RegencySystem.Of(_realm).kind), 8f + face + 5f, y + 15f, width - face - 17f, 18f, RegencySystem.Overdue(_realm) ? ShellColors.Red : ShellColors.Muted, 13f);
        stage.Hit(0f, y, width, face + 3f, () => ShellPeople.Open(regent), LM.Get("regency_label"), RegencySystem.Text(_realm) + "\n" + LM.Get("regency_tip"));
        stage.Button(title, 8f, y + 40f, width - 16f, 30f, () =>
        {
            if (RegencySystem.Strike(_realm)) _redraw();
        }, true, blocked == null, title, blocked != null ? LM.Get(blocked) : string.Format(LM.Get("regency_strike_tip"), Percent(RegencySystem.Odds(_realm))), 14f);
    }

    // 君主座下的两个按钮：求判婚姻无效、替私生子求准正(见 WedlockSystem)。悬停写几成准，或为什么递不上去
    private void DrawSuit(Pane stage, int kind, string name, float y, float width)
    {
        string blocked = WedlockSystem.Blocker(_realm, kind), title = LM.Get("wedlock_" + name);
        bool waiting = WedlockSystem.Pending(_realm)?.kind == kind;
        string body = LM.Get("wedlock_" + name + "_tip") + "\n" + (blocked != null ? LM.Get(blocked)
            : string.Format(LM.Get("wedlock_odds"), WedlockSystem.Court(_realm), Percent(WedlockSystem.Odds(_realm, kind, true))));
        stage.Button(waiting ? LM.Get("wedlock_waiting") : title, 8f, y, width - 16f, 30f, () =>
        {
            if (WedlockSystem.Ask(_realm, kind)) _redraw();
        }, true, blocked == null, title, body, 14f);
    }

    // 居中的一排旗，至多三面，余下的写 +N
    private static void DrawFlags(Pane pane, List<Kingdom> realms, float x, float y, float width, float size)
    {
        List<Kingdom> shown = realms.Take(3).ToList();
        string more = realms.Count > shown.Count ? "+" + (realms.Count - shown.Count) : null;
        float extra = more == null ? 0f : Pane.TextWidth(more, 14f) + 4f, fit = Mathf.Min(size, (width - 10f - extra) / shown.Count - 3f);
        float at = x + (width - shown.Count * (fit + 3f) - extra) / 2f;
        foreach (Kingdom realm in shown)
        {
            pane.Flag(realm, at, y, fit, () => Windows.KingdomOverviewWindow.Open(realm, Id));
            at += fit + 3f;
        }
        if (more != null) pane.Text(more, at, y, extra, fit * 86f / 120f, ShellColors.Muted, 14f);
    }

    private void DrawStair(Pane stage, HeirLine.Entry entry, int index, float x, float width)
    {
        bool first = entry.Rank == 1;
        // 翻到后面几页：台阶照旧一级级矮下去，只是第一级不再描金
        float tall = StairTall[index], face = first ? 58f : 50f, y = stage.H - tall;
        Color32 name = first ? ShellColors.Gold : entry.Reigns != null ? ShellColors.Cyan : ShellColors.Text;
        stage.Fill(x, y, width, tall, first ? First : Stair);
        stage.Fill(x, y, width, 4f, first ? ShellColors.Brass : ShellColors.Neutral);
        stage.Avatar(entry.Person, x + (width - face) / 2f, y - 46f - face, face, null, () => ShellPeople.Open(entry.Person), _realm);
        stage.Text(entry.Person.Name, x, y - 45f, width, 24f, name, 15f, TextAnchor.MiddleCenter);
        string sub = entry.Reigns != null ? entry.Kin + " · " + string.Format(LM.Get("throne_role_foreign"), entry.Reigns.GetKingdomName()) : entry.Kin;
        stage.Text(sub, x, y - 22f, width, 20f, ShellColors.Muted, 14f, TextAnchor.MiddleCenter);
        stage.Text(entry.Rank.ToString(), x, y + 10f, width, 28f, first ? ShellColors.TabOn : ShellColors.Muted, 22f, TextAnchor.MiddleCenter);
        (string note, Color32 color, List<Kingdom> flags) = Prospect(entry);
        float at = y + 40f;
        // 最矮的几级摆不下旗，只写字
        if (flags.Count > 0 && tall >= 110f)
        {
            DrawFlags(stage, flags, x, at, width, 34f);
            at += 27f;
        }
        if (note.Length > 0) stage.Text(note, x + 3f, at, width - 6f, 22f, color, 14f, TextAnchor.MiddleCenter);
        stage.Hit(x, y - 45f, width, tall + 45f, () => ShellPeople.Open(entry.Person), entry.Person.Name, Story(entry));
    }

    // 台阶上写什么：得几国、即位便是共主、监国、王爵、城主
    private (string note, Color32 color, List<Kingdom> flags) Prospect(HeirLine.Entry entry)
    {
        var none = new List<Kingdom>();
        if (entry.Reigns != null) return (H("if_union"), ShellColors.Cyan, new List<Kingdom> { entry.Reigns });
        if (entry.Gains.Count > 1) return (H("gains", entry.Gains.Count), ShellColors.Gold, entry.Gains);
        if (entry.Gains.Count == 1 && entry.Gains[0] != _realm) return (H("gains_share"), ShellColors.Text, entry.Gains);
        if (EasternPalace.Regent(_realm.GetEmpire()) is { Alive: true } regent && HeirLine.IdentityOf(regent)?.id == entry.Identity.id) return (H("regent"), ShellColors.Gold, none);
        string peerage = ShellPeople.Peerage(entry.Person);
        if (peerage.Length > 0) return (peerage, entry.Rank == 1 ? ShellColors.Gold : ShellColors.Text, none);
        if (entry.Rank == 1) return (H("heir"), ShellColors.Gold, none);
        return (entry.Abroad != null ? entry.Abroad.GetKingdomName() : "", ShellColors.Muted, entry.Abroad != null ? new List<Kingdom> { entry.Abroad } : none);
    }

    private string Story(HeirLine.Entry entry)
    {
        var lines = new List<string> { H("rank", entry.Rank) + " · " + entry.Kin + " · " + string.Format(LM.Get("realm_age"), entry.Person.Age) };
        string chain = ChainText(LineageKinship.Chain(HeirLine.IdentityOf(_realm.RulerPerson()), entry.Identity));
        if (chain.Length > 0) lines.Add(chain);
        if (entry.Reigns != null) lines.Add(string.Format(LM.Get("throne_role_foreign"), entry.Reigns.GetKingdomName()));
        else if (entry.Abroad != null) lines.Add(entry.Abroad.GetKingdomFullName());
        if (entry.Gains.Count > 0) lines.Add(H("gains_tip", string.Join(LM.Get("list_separator"), entry.Gains.Select(realm => realm.GetKingdomName()))));
        return string.Join("\n", lines);
    }

    public static string ChainText(List<PersonalClanIdentity> chain) => chain.Count < 2 ? "" : string.Join(" — ", chain.Select(person => person.name));

    private void DrawOut(Pane stage, (PersonalClanIdentity person, string why) item, int index, float x, float width)
    {
        const float face = 50f;
        float tall = StairTall[Mathf.Min(index, StairTall.Length - 1)], y = stage.H - tall;
        PersonView person = PersonView.Of(item.person);
        stage.Fill(x, y, width, tall, ShellColors.Cell);
        stage.Avatar(person, x + (width - face) / 2f, y - 46f - face, face, null, () => ShellPeople.Open(person), _realm);
        stage.Text(person.Name, x, y - 45f, width, 24f, ShellColors.Muted, 15f, TextAnchor.MiddleCenter);
        stage.Text(LineageKinship.Term(HeirLine.IdentityOf(_realm.RulerPerson()), item.person), x, y - 22f, width, 20f, ShellColors.Muted, 14f, TextAnchor.MiddleCenter);
        stage.Text("×", x, y + 12f, width, 26f, ShellColors.Muted, 20f, TextAnchor.MiddleCenter);
        stage.Text(H("why_" + item.why), x + 3f, y + 42f, width - 6f, 22f, ShellColors.Muted, 14f, TextAnchor.MiddleCenter);
        stage.Hit(x, y - 45f, width, tall + 45f, () => ShellPeople.Open(person), person.Name, H("why_" + item.why));
    }

    // ───────── 下面几张卡 ─────────
    // 一列等高的行：少的撑满，多的滚
    private static (Pane list, float row) Rows(Pane card, int count, string keep, float least = 62f, float most = 92f)
    {
        float row = Mathf.Clamp((card.H + 7f) / Mathf.Max(1, count), least + 7f, most + 7f);
        return (card.Scroll(0f, 0f, card.W, card.H, count * row - 7f, keep), row);
    }

    private void DrawBequest(Pane card, List<(Kingdom realm, PersonalClanIdentity heir, HeirLine.BequestKind kind)> bequest)
    {
        (Pane list, float row) = Rows(card, bequest.Count, "heirs_bequest");
        for (int i = 0; i < bequest.Count; i++)
        {
            (Kingdom realm, PersonalClanIdentity heir, HeirLine.BequestKind kind) = bequest[i];
            Pane cell = list.Cell(0f, i * row, list.W, row - 7f);
            float middle = cell.H / 2f;
            cell.Flag(realm, 10f, middle - 21f, 58f, () => Windows.KingdomOverviewWindow.Open(realm, Id));
            if (heir == null)
            {
                cell.Text(H("nobody"), 84f, 0f, cell.W - 94f, cell.H, ShellColors.Muted, 15f);
                continue;
            }
            bool main = kind != HeirLine.BequestKind.Share;
            float name = cell.W - 168f, wire = name - 46f - 84f;
            Color32 tone = main ? ShellColors.Trim : ShellColors.Neutral;
            cell.Fill(84f, middle - 1f, wire / 2f - 18f, 3f, tone);
            cell.Fill(84f + wire / 2f + 18f, middle - 1f, wire / 2f - 18f, 3f, tone);
            cell.Icon(kind == HeirLine.BequestKind.Kept ? "phoenix" : main ? "west_crown" : "tablet", 84f + wire / 2f - 14f, middle - 14f);
            PersonView person = PersonView.Of(heir);
            cell.Avatar(person, name - 38f, middle - 21f, 42f, null, () => ShellPeople.Open(person), realm);
            cell.Text(person.Name, name + 12f, middle - 22f, 150f, 22f, ShellColors.Text, 15f);
            cell.Text(H("bequest_" + kind.ToString().ToLowerInvariant()), name + 12f, middle + 1f, 150f, 20f, ShellColors.Muted, 13f);
        }
    }

    private void DrawAbroad(Pane card, List<HeirLine.Entry> abroad)
    {
        if (abroad.Count == 0)
        {
            card.Empty("envoy", H("abroad_none"));
            return;
        }
        (Pane list, float row) = Rows(card, abroad.Count, "heirs_abroad");
        for (int i = 0; i < abroad.Count; i++)
        {
            HeirLine.Entry entry = abroad[i];
            Pane cell = list.Cell(0f, i * row, list.W, row - 7f, i == 0);
            float middle = cell.H / 2f;
            string rank = H("rank", entry.Rank);
            float right = Pane.TextWidth(rank, 16f) + 14f;
            cell.Avatar(entry.Person, 10f, middle - 21f, 42f, null, () => ShellPeople.Open(entry.Person), entry.Abroad);
            cell.Flag(entry.Abroad, 62f, middle - 14f, 40f, () => Windows.KingdomOverviewWindow.Open(entry.Abroad, Id));
            cell.Text(entry.Person.Name, 114f, middle - 22f, cell.W - 120f - right, 22f, ShellColors.Text, 15f);
            cell.Text(entry.Reigns != null ? entry.Kin + " · " + string.Format(LM.Get("throne_role_foreign"), entry.Reigns.GetKingdomName()) : entry.Kin + " · " + entry.Abroad.GetKingdomName(),
                114f, middle + 1f, cell.W - 120f - right, 20f, ShellColors.Muted, 13f);
            cell.Text(rank, cell.W - right, 0f, right - 8f, cell.H, ShellColors.Cyan, 16f, TextAnchor.MiddleRight);
            cell.Hit(108f, 0f, cell.W - 108f, cell.H, () => ShellPeople.Open(entry.Person), entry.Person.Name, Story(entry));
        }
    }

    private void DrawBarred(Pane card, List<(PersonalClanIdentity person, string why)> barred)
    {
        if (barred.Count == 0)
        {
            card.Empty("tablet", H("barred_none"));
            return;
        }
        (Pane list, float row) = Rows(card, barred.Count, "heirs_barred");
        for (int i = 0; i < barred.Count; i++)
        {
            (PersonalClanIdentity identity, string why) = barred[i];
            PersonView person = PersonView.Of(identity);
            Pane cell = list.Cell(0f, i * row, list.W, row - 7f);
            float middle = cell.H / 2f;
            cell.Avatar(person, 10f, middle - 21f, 42f, null, () => ShellPeople.Open(person), _realm);
            cell.Text(person.Name, 66f, middle - 22f, cell.W - 110f, 22f, ShellColors.Text, 15f);
            cell.Text(H("why_" + why), 66f, middle + 1f, cell.W - 110f, 20f, ShellColors.Muted, 13f);
            cell.Icon(why == "jailed" ? "chain" : why == "deposed" ? "edict" : why == "foreign" ? "envoy" : "tablet", cell.W - 40f, middle - 14f);
        }
    }

    // ───────── 藩王 ─────────
    // 宗室在本朝据有一国的，附他在大统里的次序
    private void DrawPrinces(Pane page, float top)
    {
        SpecificClan house = KingdomRulers.HouseOf(_realm);
        List<Kingdom> fiefs = _realm.GetEmpire() is { } empire && house != null
            ? empire.kingdoms_list.Where(realm => HeirLine.Alive(realm) && realm != _realm && SpecificClanManager.SameLineage(KingdomRulers.HouseOf(realm), house))
                .OrderByDescending(realm => realm.cities?.Count ?? 0).ThenBy(realm => realm.id).ToList()
            : new List<Kingdom>();
        Pane card = page.Card(0f, top, page.W, page.H - top, H("princes"), "gentry", H("realms", fiefs.Count));
        if (fiefs.Count == 0)
        {
            card.Empty("gentry", H("princes_none"));
            return;
        }
        List<HeirLine.Entry> line = HeirLine.Of(_realm);
        const float row = 76f;
        float width = (card.W - 14f - Gap) / 2f;
        Pane list = card.Scroll(0f, 0f, card.W, card.H, Mathf.CeilToInt(fiefs.Count / 2f) * row, "heirs_princes");
        for (int i = 0; i < fiefs.Count; i++)
        {
            Kingdom fief = fiefs[i];
            PersonView prince = fief.RulerPerson();
            PersonalClanIdentity identity = HeirLine.IdentityOf(prince);
            HeirLine.Entry place = identity == null ? null : line.FirstOrDefault(entry => entry.Identity.id == identity.id);
            Pane cell = list.Cell(i % 2 * (width + Gap), i / 2 * row, width, row - 8f, place != null);
            string rank = place == null ? H("rank_far") : H("rank", place.Rank);
            float middle = cell.H / 2f, right = Pane.TextWidth(rank, 15f) + 14f;
            cell.Flag(fief, 10f, middle - 18f, 50f, () => Windows.KingdomOverviewWindow.Open(fief));
            cell.Avatar(prince, 70f, middle - 21f, 42f, null, () => ShellPeople.Open(prince), fief);
            cell.Text(prince.Name, 122f, middle - 22f, cell.W - 126f - right, 22f, ShellColors.Text, 15f);
            string kin = LineageKinship.Term(HeirLine.IdentityOf(_realm.RulerPerson()), identity);
            cell.Text(kin + " · " + fief.GetKingdomName() + " · " + string.Format(LM.Get("throne_cities"), fief.cities?.Count ?? 0), 122f, middle + 1f, cell.W - 126f - right, 20f, ShellColors.Muted, 13f);
            cell.Text(rank, cell.W - right, 0f, right - 8f, cell.H, place == null ? ShellColors.Muted : ShellColors.Gold, 15f, TextAnchor.MiddleRight);
        }
    }
}
