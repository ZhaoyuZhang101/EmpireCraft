using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.GeneralSystems.EmpireLaw;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.System;
using EmpireCraft.Scripts.UI.Components;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Shell.Pages;

// 律法(帝国、王国共用，按论处的主体 EmpireLawSystem.RealmKingdom 画)：
//   执法——宽严表盘与来由、近年罪名的饼图、近案、断案的司法官、在押；律条——按门类的格子；卷宗、在押——全部；王国另有量刑。
// 未发觉的罪行是秘密，不在这里显示
public sealed class LawPage
{
    private const int Overview = 0, Articles = 1, Cases = 2, Prisoners = 3, Sentencing = 4;
    private const int CasesPerPage = 20;

    private readonly Action _redraw;
    private readonly SentencingBoard _board;
    private int _tab, _casePage;
    private LawCategory? _category;

    private Kingdom _realm;
    private Empire _empire;
    private List<EffectiveLawInfo> _laws;
    private List<LawCaseRecord> _cases;
    private List<PersonalClanIdentity> _prisoners;

    public LawPage(Action redraw)
    {
        _redraw = redraw;
        _board = new SentencingBoard(redraw);
    }

    public void Reset()
    {
        _tab = _casePage = 0;
        _category = null;
        _board.Reset();
    }

    private void Turn(int tab)
    {
        _tab = tab;
        _casePage = 0;
        _redraw();
    }

    public void Draw(RealmShell shell, Kingdom kingdom)
    {
        Pane page = shell.OpenPage();
        _realm = EmpireLawSystem.RealmKingdom(kingdom);
        if (_realm == null)
        {
            page.Empty("tablet", LM.Get("kov_gone"));
            return;
        }
        _empire = EmpireLawSystem.RealmEmpire(_realm);
        _laws = EmpireLawSystem.GetEffectiveLaws(_realm);
        _cases = EmpireLawSystem.GetRealmRecentCases(_realm, 400).Where(record => record != null).ToList();
        _prisoners = LawPanel.RealmPrisoners(_realm);
        // 帝国的量刑在「天平」页
        if (_empire != null && _tab == Sentencing) _tab = Overview;

        var tabs = new List<(string, bool, UnityAction)>
        {
            (LM.Get("law_card_overview"), _tab == Overview, () => Turn(Overview)),
            (LM.Get("law_tab_articles"), _tab == Articles, () => Turn(Articles)),
            (LM.Get("law_tab_cases"), _tab == Cases, () => Turn(Cases)),
            (LM.Get("law_kpi_prisoners"), _tab == Prisoners, () => Turn(Prisoners))
        };
        if (_empire == null) tabs.Add((LM.Get("law_tab_sentencing"), _tab == Sentencing, () => Turn(Sentencing)));
        JudicialStrengthInfo judicial = EmpireLawSystem.GetJudicialStrength(_realm, true);
        float top = RealmShell.Head(page, tabs.ToArray(), Facts(judicial).ToArray());
        switch (_tab)
        {
            case Articles: DrawArticles(page, top); break;
            case Cases: DrawAllCases(page, top); break;
            case Prisoners: DrawAllPrisoners(page, top); break;
            case Sentencing: _board.Draw(page, top, _realm); break;
            default: DrawOverview(page, top, judicial); break;
        }
    }

    // 页首右边：八议、死刑、司法、大赦只有图标与一两个字，细说在悬停
    private List<(string, string, Color32, string)> Facts(JudicialStrengthInfo judicial)
    {
        var facts = new List<(string, string, Color32, string)>();
        if (!EmpireLawSystem.Enabled) facts.Add(("broken_chain", LM.Get("law_chip_off"), ShellColors.Orange, LM.Get("law_off_hint")));
        LawPanel.PenalView view = LawPanel.PenalView.Of(_realm);
        facts.Add(("shield", LM.Get(view.Modern ? "law_privilege_off" : "law_privilege_on"), view.Modern ? ShellColors.Muted : ShellColors.Gold,
            LM.Get("law_kpi_privilege") + "\n" + LM.Get(view.Modern ? "law_tip_privilege_modern" : "law_tip_privilege")));
        string death = view.AbolishDeath
            ? "\n" + string.Format(LM.Get("law_tip_death_abolished"), (EmpireLawSystem.Eras ?? EmpireLawEraConfig.Defaults()).LifeImprisonmentYears)
            : view.Modern ? "\n" + LM.Get("law_tip_death_kept_modern") : "";
        facts.Add(("axe", LM.Get(view.AbolishDeath ? "law_death_abolished" : "law_death_kept"), view.AbolishDeath ? ShellColors.Green : ShellColors.Red,
            LM.Get("law_kpi_death") + death));
        facts.Add(("sentencing", $"×{judicial.Factor:0.00}", judicial.Factor >= 1.05f ? ShellColors.Green : judicial.Factor < 0.85f ? ShellColors.Orange : ShellColors.Text,
            LM.Get("law_kpi_judicial") + "\n" + LawPanel.JudicialTip(judicial)));
        double amnesty = EmpireLawSystem.GetLastAmnesty(_realm);
        bool granted = amnesty >= 0d && World.world != null && World.world.getCurWorldTime() >= amnesty;
        int years = granted ? Date.getYearsSince(amnesty) : 0;
        facts.Add(("keys", !granted ? LM.Get("label_none") : years <= 0 ? LM.Get("law_this_year") : string.Format(LM.Get("law_years_ago"), years),
            granted ? ShellColors.Gold : ShellColors.Muted,
            LM.Get("law_kpi_amnesty") + (granted ? " " + Date.getDate(amnesty) : "") + "\n" + LM.Get("law_tip_amnesty_note")));
        return facts;
    }

    // ───────── 执法 ─────────
    private void DrawOverview(Pane page, float top, JudicialStrengthInfo judicial)
    {
        const float left = 593f, upper = 224f;
        float right = page.W - left - 8f;
        DrawStance(page, 0f, top, left, upper);
        DrawCrimes(page, left + 8f, top, right, upper);
        float below = top + upper + 8f, height = page.H - below;
        Pane cases = page.Card(0f, below, left, height, LM.Get("law_card_cases"), "book", _cases.Count.ToString());
        if (_cases.Count == 0) cases.Empty("book", LM.Get("law_cases_none"));
        int shown = Mathf.Min(6, _cases.Count);
        float step = cases.H / 6f;
        for (int i = 0; i < shown; i++) CaseRow(cases, 0f, i * step, cases.W, step - 6f, _cases[i]);
        if (_cases.Count > shown) cases.Hit(cases.W - 60f, -36f, 60f, 30f, () => Turn(Cases), LM.Get("law_card_cases"));
        const float judges = 212f;
        DrawJudges(page, left + 8f, below, right, judges, judicial);
        DrawJail(page, left + 8f, below + judges + 8f, right, height - judges - 8f);
    }

    // 宽严：表盘一根针，右边各项来由往右是严、往左是宽
    private void DrawStance(Pane page, float x, float y, float width, float height)
    {
        LawStanceInfo stance = EmpireLawSystem.GetLawStance(_realm, true);
        string name = EmpireLawSystem.GetStanceName(stance.Tier);
        Pane card = page.Card(x, y, width, height, LM.Get("law_kpi_stance"), "sentencing");
        Color32 color = stance.Tier == LawStanceTier.严苛 ? ShellColors.Red : stance.Tier == LawStanceTier.宽仁 ? ShellColors.Green : ShellColors.Gold;
        card.Text(name, card.W - 120f, -38f, 120f, 26f, color, 16f, TextAnchor.MiddleRight);
        card.Picture(ShellArt.Gauge((stance.Severity + 1f) / 2f), 0f, 0f, 184f, card.H);
        card.Hit(0f, 0f, 184f, card.H, null, string.Format(LM.Get("law_tip_stance_title"), name + " " + stance.Severity.ToString("+0.00;-0.00;0")),
            LawPanel.StanceTip(stance));
        const float left = 200f, row = 32f;
        List<LawFactor> factors = stance.Breakdown.OrderByDescending(factor => Mathf.Abs(factor.Value)).ToList();
        Pane list = card.Scroll(left, 0f, card.W - left, card.H, factors.Count * row);
        if (factors.Count == 0) list.Text(LM.Get("law_tip_stance_none"), 0f, 0f, list.W, list.H, ShellColors.Muted, 15f, TextAnchor.MiddleCenter);
        float start = Mathf.Max(0f, (card.H - factors.Count * row) / 2f);
        for (int i = 0; i < factors.Count; i++)
        {
            LawFactor factor = factors[i];
            float at = start + i * row;
            list.Text(factor.Label, 0f, at, 150f, 28f, ShellColors.Text, 14f);
            list.Balance(156f, at + 9f, list.W - 156f - 52f, 10f, factor.Value, ShellColors.Against, ShellColors.For);
            list.Text(factor.Value.ToString("+0.00;-0.00"), list.W - 48f, at, 48f, 28f, factor.Value > 0f ? ShellColors.Red : ShellColors.Green, 14f,
                TextAnchor.MiddleRight);
        }
    }

    // 罪名：近案按门类分几成
    private void DrawCrimes(Pane page, float x, float y, float width, float height)
    {
        var category = new Dictionary<LawType, LawCategory>();
        foreach (EffectiveLawInfo law in _laws) category[law.Type] = law.Category;
        List<(LawCategory key, int count)> groups = _cases.Where(record => record.Crime is LawType type && category.ContainsKey(type))
            .GroupBy(record => category[(LawType)record.Crime]).Select(group => (group.Key, group.Count())).OrderByDescending(item => item.Item2).ToList();
        int total = groups.Sum(group => group.count);
        Pane card = page.Card(x, y, width, height, LM.Get("law_col_crime"), "tablet", total > 0 ? total.ToString() : null);
        if (total == 0)
        {
            card.Empty("tablet", LM.Get("law_cases_none"));
            return;
        }
        const int radius = 37;
        const float side = (2 * radius + 6) * 2f;
        card.Pie(groups.Select(group => ((float)group.count, LawArt.CategoryColor(group.key), (Sprite)null)).ToList(), 0f, (card.H - side) / 2f, radius, 17);
        const float left = side + 10f;
        float room = card.W - left;
        int rows = Mathf.Min(5, groups.Count);
        for (int i = 0; i < rows; i++)
        {
            bool rest = i == 4 && groups.Count > 5;
            int count = rest ? groups.Skip(4).Sum(group => group.count) : groups[i].count;
            string name = rest ? LM.Get("law_other_crimes") : LawPanel.CategoryName(groups[i].key);
            float at = i * 32f;
            card.Fill(left, at + 1f, 3f, 26f, rest ? ShellColors.Neutral : LawArt.CategoryColor(groups[i].key));
            card.Line(left + 8f, at, room - 8f, rest ? "list" : LawArt.CategoryIcon(groups[i].key), name, Mathf.RoundToInt(100f * count / total) + "%",
                tip: count.ToString());
        }
    }

    // 司法官；没有司法官的国家由君主亲断
    private void DrawJudges(Pane page, float x, float y, float width, float height, JudicialStrengthInfo judicial)
    {
        Pane card = page.Card(x, y, width, height, LM.Get("law_judge_label"), "temple", judicial.HasJudicialOffices ? $"{judicial.Filled} / {judicial.Total}" : null);
        if (!judicial.HasJudicialOffices)
        {
            PersonView ruler = EmpireLawSystem.RealmRulerPerson(_realm);
            card.Person(0f, 0f, card.W, 76f, ruler, ruler.Alive ? ruler.Name : LM.Get("law_office_vacant"),
                judicial.Breakdown.Count > 0 ? judicial.Breakdown[0].Label : LM.Get("law_judicial_none"));
            return;
        }
        const float step = 78f;
        Pane list = card.Scroll(0f, 0f, card.W, card.H, Mathf.Ceil(judicial.Offices.Count / 2f) * step - 6f, "law_judges");
        float cell = (list.W - 6f) / 2f;
        for (int i = 0; i < judicial.Offices.Count; i++)
        {
            JudicialOfficeInfo office = judicial.Offices[i];
            PersonView holder = office.Person;
            string post = office.Office?.GetName() ?? "?";
            Pane box = list.Cell(i % 2 * (cell + 6f), i / 2 * step, cell, step - 6f);
            box.Avatar(holder, 7f, 11f, 50f, ShellPeople.Faction(holder, _empire), null, _realm);
            box.Text(post, 68f, 6f, cell - 72f, 20f, ShellColors.Gold, 15f);
            box.Text(holder.Alive ? holder.Name : LM.Get("law_office_vacant"), 68f, 27f, cell - 72f, 20f, holder.Alive ? ShellColors.Text : ShellColors.Orange, 15f);
            if (holder.Alive)
                box.Bar(68f, 54f, cell - 78f, 7f, (office.Score, office.Score >= 0.7f ? ShellColors.For : office.Score >= 0.45f ? ShellColors.RingOn : ShellColors.Against));
            box.Hit(0f, 0f, cell, step - 6f, holder.Alive ? () => ShellPeople.Open(holder) : null, post,
                holder.Alive ? (holder.Name + " " + ShellPeople.Rank(holder)).Trim() + "\n" + string.Format(LM.Get("law_judge_score"), Mathf.RoundToInt(office.Score * 100f))
                    : LM.Get("law_office_vacant"));
        }
    }

    // ───────── 在押 ─────────
    private void DrawJail(Pane page, float x, float y, float width, float height)
    {
        Pane card = page.Card(x, y, width, height, LM.Get("law_kpi_prisoners"), "chain", _prisoners.Count.ToString());
        if (_prisoners.Count == 0)
        {
            card.Empty("chain", LM.Get("law_prisoners_none"));
            return;
        }
        int shown = Mathf.Min(5, _prisoners.Count);
        float cell = (card.W - 4f * 5f) / 5f;
        for (int i = 0; i < shown; i++) Inmate(card, i * (cell + 5f), 0f, cell, card.H, _prisoners[i]);
        if (_prisoners.Count > shown) card.Hit(card.W - 60f, -36f, 60f, 30f, () => Turn(Prisoners), LM.Get("law_card_prisoners"));
    }

    // 一个在押的人：头像上一道栅栏，下面刑期剩几成
    private void Inmate(Pane parent, float x, float y, float width, float height, PersonalClanIdentity person)
    {
        LawImprisonment held = person.law_imprisonment;
        Pane cell = parent.Cell(x, y, width, height);
        float size = Mathf.Min(58f, width - 10f), left = (width - size) / 2f, top = Mathf.Max(6f, (height - size - 42f) / 2f);
        cell.Avatar(PersonView.Of(person), left, top, size);
        Pane bars = cell.Sub(left, top, size, size, "Bars");
        for (int i = 1; i < 5; i++) bars.Fill(size * i / 5f - 1f, 6f, 3f, size - 12f, ShellColors.Hex(0x8B938C));
        cell.Text(person.name, 3f, top + size + 4f, width - 6f, 20f, held?.grave == true ? ShellColors.Red : ShellColors.Text, 14f, TextAnchor.MiddleCenter);
        int years = Mathf.Max(1, held?.years ?? 1), rest = LawPanel.YearsLeft(held);
        cell.Bar(8f, top + size + 28f, width - 16f, 8f, (rest / (float)years, ShellColors.RingOn));
        string crime = held != null && held.law_type >= 0 ? EmpireLawSystem.GetLawName((LawType)held.law_type) : "?";
        string detail = string.Format(LM.Get("law_prisoner_detail"), crime, rest);
        Kingdom where = held != null ? World.world.kingdoms.get(held.kingdom_id) : null;
        if (where?.data != null && !where.isRekt() && where != _realm) detail += "\n" + where.GetKingdomName();
        if (held?.grave == true) detail += "\n" + LM.Get("law_prisoner_grave");
        cell.Hit(0f, 0f, width, height, LawPanel.PersonAction(person.actor_id, person.id), person.name, detail);
    }

    private void DrawAllPrisoners(Pane page, float top)
    {
        Pane card = page.Card(0f, top, page.W, page.H - top, LM.Get("law_card_prisoners"), "chain", _prisoners.Count.ToString());
        if (_prisoners.Count == 0)
        {
            card.Empty("chain", LM.Get("law_prisoners_none"));
            return;
        }
        const int columns = 10;
        const float step = 130f;
        Pane list = card.Scroll(0f, 0f, card.W, card.H, Mathf.Ceil(_prisoners.Count / (float)columns) * step, "law_prisoners");
        float cell = (list.W - 5f * (columns - 1)) / columns;
        for (int i = 0; i < _prisoners.Count; i++) Inmate(list, i % columns * (cell + 5f), i / columns * step, cell, step - 6f, _prisoners[i]);
    }

    // ───────── 卷宗 ─────────
    // 一案一行：头像、人、罪名 › 刑罚、轻重五格、年
    private void CaseRow(Pane parent, float x, float y, float width, float height, LawCaseRecord record)
    {
        Pane row = parent.Cell(x, y, width, height);
        bool amnesty = record.outcome == LawCaseOutcome.大赦;
        float middle = height / 2f, size = Mathf.Min(42f, height - 6f);
        string crime = record.Crime is LawType type ? EmpireLawSystem.GetLawName(type) : "—";
        string sentence = amnesty ? string.Format(LM.Get("law_note_amnesty_released"), record.count) : EmpireLawSystem.GetPunishmentsText(record.punishments);
        if (amnesty) row.Icon("keys", 14f, middle - 14f);
        else row.Avatar(PersonView.Of(record.actor_id, record.identity_id), 8f, middle - size / 2f, size);
        row.Text(amnesty ? EmpireLawSystem.GetOutcomeName(record.outcome) : record.actor_name, 58f, 0f, 78f, height, amnesty ? ShellColors.Gold : ShellColors.Text);
        float end = width - 132f;
        if (amnesty) row.Text(sentence, 142f, 0f, end - 142f, height, ShellColors.Muted, 15f);
        else
        {
            PunishmentLevel heaviest = LawArt.Heaviest(record.punishments);
            bool grave = record.Crime is LawType bad && EmpireLawSystem.IsGraveCrime(bad);
            row.Icon(record.Crime is LawType known ? LawArt.CrimeIcon(known, _laws) : "tablet", 138f, middle - 14f);
            float half = (end - 230f) * 0.45f;
            row.Text(crime, 170f, 0f, half, height, grave ? ShellColors.Red : ShellColors.Text, 15f);
            row.Text("›", 172f + half, 0f, 12f, height, ShellColors.Muted);
            row.Icon(LawArt.PunishmentIcon(heaviest), 186f + half, middle - 14f);
            row.Text(sentence, 218f + half, 0f, end - 222f - half, height, OutcomeColor(record.outcome, heaviest), 15f);
            LawArt.Pips(row, width - 126f, middle - 6f, LawArt.Weight(heaviest));
        }
        row.Text(LawPanel.YearText(record.timestamp, record.date), width - 48f, 0f, 42f, height, ShellColors.Muted, 13f, TextAnchor.MiddleRight);
        var tip = new List<string>
        {
            LawPanel.FullDate(record.timestamp, record.date),
            string.Format(LM.Get("empire_law_outcome_detail"), EmpireLawSystem.GetOutcomeName(record.outcome), sentence),
            EmpireLawSystem.GetCaseNoteText(record), LawPanel.CaseScaleText(record)
        };
        row.Hit(0f, 0f, width, height, amnesty ? null : LawPanel.PersonAction(record.actor_id, record.identity_id),
            amnesty ? EmpireLawSystem.GetOutcomeName(record.outcome) : $"{record.actor_name} · {crime}",
            string.Join("\n", tip.Where(line => !string.IsNullOrEmpty(line))));
    }

    private static Color32 OutcomeColor(LawCaseOutcome outcome, PunishmentLevel heaviest) => outcome switch
    {
        LawCaseOutcome.减等 => ShellColors.Green,
        LawCaseOutcome.开释 => ShellColors.Green,
        LawCaseOutcome.赎罪 => ShellColors.Cyan,
        LawCaseOutcome.从重 => ShellColors.Red,
        _ => LawPanel.IsLethal(heaviest) ? ShellColors.Red : ShellColors.Text
    };

    private void DrawAllCases(Pane page, float top)
    {
        Pane card = page.Card(0f, top, page.W, page.H - top, LM.Get("law_card_cases"), "book");
        int pages = Mathf.Max(1, Mathf.CeilToInt(_cases.Count / (float)CasesPerPage));
        _casePage = Mathf.Clamp(_casePage, 0, pages - 1);
        card.Pager(card.W, -38f, _casePage, pages, to =>
        {
            _casePage = to;
            _redraw();
        });
        if (_cases.Count == 0)
        {
            card.Empty("book", LM.Get("law_cases_none"));
            return;
        }
        float step = card.H / (CasesPerPage / 2f), width = (card.W - 6f) / 2f;
        List<LawCaseRecord> shown = _cases.Skip(_casePage * CasesPerPage).Take(CasesPerPage).ToList();
        for (int i = 0; i < shown.Count; i++) CaseRow(card, i % 2 * (width + 6f), i / 2 * step, width, step - 5f, shown[i]);
    }

    // ───────── 律条 ─────────
    // 左边各门类，右边这一类的律条：律名、现行刑罚(改过的写"原→今")、十恶
    private void DrawArticles(Pane page, float top)
    {
        float height = page.H - top;
        List<IGrouping<LawCategory, EffectiveLawInfo>> groups = _laws.GroupBy(law => law.Category).OrderBy(group => (int)group.Key).ToList();
        if (groups.Count == 0)
        {
            page.Card(0f, top, page.W, height, LM.Get("law_card_laws"), "tablet").Empty("tablet", LM.Get("law_laws_none"));
            return;
        }
        IGrouping<LawCategory, EffectiveLawInfo> picked = groups.FirstOrDefault(group => group.Key == _category) ?? groups[0];
        const float side = 236f;
        Pane index = page.Card(0f, top, side, height, LM.Get("law_card_laws"), "tablet", _laws.Count.ToString());
        float step = Mathf.Min(58f, index.H / groups.Count);
        for (int i = 0; i < groups.Count; i++)
        {
            IGrouping<LawCategory, EffectiveLawInfo> group = groups[i];
            bool on = group.Key == picked.Key;
            Pane row = index.Cell(0f, i * step, index.W, step - 6f, on);
            row.Fill(2f, 2f, 4f, row.H - 4f, LawArt.CategoryColor(group.Key));
            row.Icon(LawArt.CategoryIcon(group.Key), 12f, (row.H - 28f) / 2f);
            row.Text(LawPanel.CategoryName(group.Key), 46f, 0f, row.W - 84f, row.H, on ? ShellColors.Gold : ShellColors.Text, 15f);
            row.Text(group.Count().ToString(), row.W - 36f, 0f, 28f, row.H, ShellColors.Muted, 14f, TextAnchor.MiddleRight);
            row.Hit(0f, 0f, row.W, row.H, () =>
            {
                _category = group.Key;
                Pane.ForgetScroll("law_articles");
                _redraw();
            });
        }
        List<EffectiveLawInfo> laws = picked.OrderBy(law => (int)law.Type).ToList();
        Pane card = page.Card(side + 8f, top, page.W - side - 8f, height, LawPanel.CategoryName(picked.Key), LawArt.CategoryIcon(picked.Key), laws.Count.ToString(), true);
        LawPanel.PenalView view = LawPanel.PenalView.Of(_realm);
        const float tall = 76f;
        Pane list = card.Scroll(0f, 0f, card.W, card.H, Mathf.Ceil(laws.Count / 2f) * tall, "law_articles");
        float width = (list.W - 6f) / 2f;
        for (int i = 0; i < laws.Count; i++)
        {
            EffectiveLawInfo law = laws[i];
            string punishments = LawPanel.PunishmentsText(law, view, out var changes);
            PunishmentLevel heaviest = LawArt.Heaviest(law.EffectivePunishments);
            Pane cell = list.Cell(i % 2 * (width + 6f), i / 2 * tall, width, tall - 6f);
            cell.Icon(LawArt.PunishmentIcon(heaviest), 10f, 21f);
            cell.Text(law.Name, 46f, 8f, width - 196f, 24f, law.Grave ? ShellColors.Red : ShellColors.Text);
            if (law.Grave) cell.Text(LM.Get("law_grave_mark"), width - 146f, 8f, 50f, 24f, ShellColors.Red, 13f, TextAnchor.MiddleRight);
            LawArt.Pips(cell, width - 86f, 14f, LawArt.Weight(heaviest));
            cell.Text(punishments, 46f, 36f, width - 56f, 24f, ShellColors.Muted, 14f);
            cell.Hit(0f, 0f, width, tall - 6f, null, law.Name, LawPanel.LawTip(law, changes));
        }
    }
}
