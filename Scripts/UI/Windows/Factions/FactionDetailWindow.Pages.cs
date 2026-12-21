using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.Regimes.TemporaryFactions;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Windows;

// 派系窗口：成员、基础(各阶层)、派务/党务、往事
public partial class FactionDetailWindow
{
    private const int MembersPerPage = 8;
    private int _turn, _office, _order;
    private long _memberId = -1L;
    private string _search = "";
    private List<PersonView> _recruits;

    // ───────── 成员 ─────────
    // 按人物视图列(纯净地图下成员、首领可以没有实体，读族谱、人物表与扩展数据)
    private void DrawMembers(Pane page)
    {
        if (!_listed)
        {
            DrawPavilion(page);
            return;
        }
        PersonView leader = _faction.GetLeaderPerson();
        bool Leads(PersonView person) => leader.Exists && person.Id == leader.Id;
        List<PersonView> all = _faction.MemberViews.Where(person => person.Alive).ToList();
        int serving = all.Count(person => person.IsOnOffice());
        IEnumerable<PersonView> shown = all.Where(person => _office == 0 || person.IsOnOffice() == (_office == 1));
        if (!string.IsNullOrWhiteSpace(_search)) shown = shown.Where(person => person.Name.NameHas(_search.Trim()));
        double Order(PersonView person) => _order switch { 1 => person.Renown, 2 => person.Age, _ => FactionPeople.Performance(person) };
        List<PersonView> rows = shown.OrderByDescending(Leads).ThenByDescending(Order).ToList();
        int pages = Mathf.Max(1, (rows.Count + MembersPerPage - 1) / MembersPerPage);
        _turn = Mathf.Clamp(_turn, 0, pages - 1);

        (string, bool, UnityAction) Filter(int kind, string key) => (LM.Get(key), _office == kind, () =>
        {
            _office = kind;
            _turn = 0;
            Refresh();
        });
        (string text, bool on, UnityAction action)[] chips =
        {
            (LM.Get("scene_pavilion"), false, () => ShowMembers(false)), (LM.Get("scene_roster"), true, null),
            Filter(0, "faction_filter_all"), Filter(1, "faction_members_in_office"), Filter(2, "faction_filter_idle")
        };
        float top = RealmShell.Head(page, chips,
            ("people", all.Count.ToString(), ShellColors.Text, LM.Get("label_member_count")), ("hu", serving.ToString(), ShellColors.Gold, LM.Get("faction_members_in_office")),
            ("shield", UIHelper.ShortCount(all.Sum(person => person.Renown)), ShellColors.Text, LM.Get("faction_members_renown_total")));
        SearchMember(page, chips.Sum(chip => Pane.TextWidth(chip.text, 15f) + 31f) + 10f);

        const float left = 650f, x = left + 8f, upper = 404f;
        float height = page.H - top;
        Pane card = page.Card(0f, top, left, height, LM.Get("faction_roster"), "people");
        float tail = card.W - card.Pager(card.W, -36f, _turn, pages, turn =>
        {
            _turn = turn;
            Refresh();
        });
        card.Choice(pages > 1 ? card.W - 110f : card.W, -40f, new[] { "faction_order_perf", "faction_order_renown", "faction_order_age" }.Select((key, index) =>
            (LM.Get(key), index == _order, (UnityAction)(() =>
            {
                _order = index;
                Refresh();
            }))).ToArray());
        if (rows.Count == 0) card.Empty("people", LM.Get("faction_members_none"));
        float tall = (card.H - 6f * (MembersPerPage - 1)) / MembersPerPage, most = rows.Count == 0 ? 1f : Mathf.Max(1f, (float)rows.Max(Order));
        PersonView picked = rows.FirstOrDefault(person => person.Id == _memberId);
        if (!picked.Exists && rows.Count > 0) picked = rows[Mathf.Min(rows.Count - 1, _turn * MembersPerPage)];
        for (int i = 0; i < MembersPerPage && _turn * MembersPerPage + i < rows.Count; i++)
        {
            PersonView person = rows[_turn * MembersPerPage + i];
            string office = person.IsOnOffice() ? person.GetOffice()?.GetOfficeName() : null;
            Pane row = card.Person(0f, i * (tall + 6f), card.W, tall, person, person.Name, string.Format(LM.Get("faction_age"), person.Age), null, person.Id == picked.Id, null, _kingdom, () =>
            {
                _memberId = person.Id;
                Refresh();
            }, textWidth: 110f);
            row.Text(office ?? LM.Get("faction_commoner"), 190f, tall / 2f - 21f, 170f, 21f, office == null ? ShellColors.Muted : ShellColors.Gold, 15f);
            row.Text(ShellPeople.Rank(person), 190f, tall / 2f, 170f, 19f, ShellColors.Muted, 13f);
            if (Leads(person)) row.Icon("crown", 366f, (tall - 28f) / 2f);
            row.Bar(402f, (tall - 10f) / 2f, card.W - 402f - 62f, 10f, ((float)Order(person) / most, ShellColors.RingOn));
            row.Text($"{Order(person):0}", card.W - 58f, 0f, 50f, tall, ShellColors.Text, 15f, TextAnchor.MiddleRight);
        }
        DrawMember(page.Card(x, top, page.W - x, upper, picked.Exists ? picked.Name : LM.Get("label_none"), "minister", picked.Exists && Leads(picked) ? LM.Get("faction_leader") : null, true),
            picked, picked.Exists && Leads(picked));

        // 招揽：本帝国有官身、不在本派的，按绩效排
        Pane hire = page.Card(x, top + upper + 8f, page.W - x, height - upper - 8f, LM.Get("faction_recruit"), "party_affairs");
        bool realm = _faction.Empire != null && !_faction.Empire.isRekt();
        hire.Button(LM.Get("faction_recruit_more"), hire.W - 84f, -40f, 84f, 30f, () => ScrollWindow.showWindow(nameof(AddFactionMemberWindow)), true, realm, size: 14f);
        _recruits ??= AddFactionMemberWindow.Candidates(_faction).Take(12).ToList();
        List<PersonView> recruits = _recruits.Where(person => person.Alive && !_faction.IsMember(person.Id)).Take(3).ToList();
        if (recruits.Count == 0) hire.Text(LM.Get("label_none"), 0f, 0f, hire.W, hire.H, ShellColors.Muted, 15f, TextAnchor.MiddleCenter);
        float each = (hire.H - 12f) / 3f;
        for (int i = 0; i < recruits.Count; i++)
        {
            PersonView person = recruits[i];
            Pane row = hire.Person(0f, i * (each + 6f), hire.W, each, person, person.Name, person.GetOffice()?.GetOfficeName() ?? LM.Get("faction_commoner"),
                faction: FactionPeople.FactionOf(person, _faction.Empire), realm: _kingdom, textWidth: hire.W - each - 76f);
            row.Button(LM.Get("faction_recruit_join"), hire.W - 64f, (each - 30f) / 2f, 56f, 30f, () =>
            {
                FactionPeople.Join(person, _faction);
                Refresh();
            }, size: 15f);
        }
    }

    // 挑中的一名成员：品爵、四项才干、绩效加减、立为首领、移出
    private void DrawMember(Pane card, PersonView person, bool leads)
    {
        if (!person.Exists)
        {
            card.Empty("people", LM.Get("faction_members_none"));
            return;
        }
        card.Avatar(person, 0f, 0f, 84f, _faction, () => ShellPeople.Open(person), _kingdom);
        card.Text(person.IsOnOffice() ? person.GetOffice()?.GetOfficeName() ?? "" : LM.Get("faction_commoner"), 98f, 4f, card.W - 98f, 22f, ShellColors.Gold);
        card.Text(ShellPeople.Peerage(person), 98f, 27f, card.W - 98f, 20f, ShellColors.Purple, 15f);
        card.Text(ShellPeople.Rank(person), 98f, 47f, card.W - 98f, 18f, ShellColors.Muted, 14f);
        card.IconText("shield", person.Renown.ToString(), 98f, 64f, ShellColors.Text, 14f);
        (string stat, string icon)[] stats = { ("stewardship", "cash_coins"), ("intelligence", "open_book"), ("diplomacy", "envoy"), ("warfare", "swords") };
        for (int i = 0; i < stats.Length; i++)
        {
            int value = person.Stat(stats[i].stat);
            card.Meter(0f, 100f + i * 32f, card.W, stats[i].icon, LM.Get(stats[i].stat), value / 30f, ShellColors.RingOn, value.ToString());
        }
        float y = card.H - 114f;
        card.Text(LM.Get("faction_order_perf"), 0f, y, 80f, 30f, ShellColors.Muted, 15f);
        JudgeStepper(card, card.W - 160f, y, 160f, person);
        float half = (card.W - 6f) / 2f;
        card.Button(LM.Get("court_page_view"), 0f, card.H - 74f, half, 34f, () => ShellPeople.Open(person), true);
        card.Button(LM.Get("faction_member_lead"), half + 6f, card.H - 74f, half, 34f, () =>
        {
            _faction.SetLeader(person);
            Refresh();
        }, true, !leads);
        card.Button(LM.Get("faction_member_remove"), 0f, card.H - 34f, card.W, 34f, () => Expel(person));
    }

    // 加减绩效：有实体的当场按绩效升降品级；没有实体的只改绩效，品级等年度考评
    private void JudgeStepper(Pane card, float x, float y, float width, PersonView person)
    {
        OfficeIdentity identity = person.GetIdentity();
        if (identity == null)
        {
            card.Text("—", x, y, width, 30f, ShellColors.Muted, 15f, TextAnchor.MiddleRight);
            return;
        }
        Actor actor = person.Body;
        void Judge(int delta)
        {
            identity.TotalPerformance = Math.Max(0, identity.TotalPerformance + delta);
            if (actor?.data != null && !actor.isRekt()) actor.JudgeOfficeLevel();
            Refresh();
        }
        card.Stepper(x, y, width, $"{identity.TotalPerformance:0}", identity.TotalPerformance > 0 ? () => Judge(-100) : null, () => Judge(100));
    }

    // 移出本派：名单剔掉，有没有实体都清掉本派的记号
    private void Expel(PersonView person)
    {
        _faction.RemoveMember(person.Id);
        if (FactionPeople.FactionOf(person) == _faction) FactionPeople.Leave(person);
        _memberId = -1L;
        Refresh();
    }

    // ───────── 基础：各阶层给本派出多少力 ─────────
    private void DrawBase(Pane page)
    {
        Empire empire = CurrentEmpire;
        float top = Head(page), height = page.H - top;
        if (empire == null)
        {
            page.Card(0f, top, page.W, height).Empty("houses", LM.Get("label_none"));
            return;
        }
        FactionClassSystem.EnsureEmpireProfiles(empire, empire.CoreKingdom?.GetRegime()?.GetPlayerFactions() ?? new List<FixedFaction>());
        Dictionary<SocialClass, float> population = InstitutionSystem.BuildClassShares(empire);
        float Support(SocialClass social) => _faction.ClassSupport.TryGetValue(social, out float value) ? value : 0f;
        // 出多少力看阶级的势力，不看人头(见 ClassPowerSystem)，与年结同一口径；这里只看不改
        Dictionary<SocialClass, float> strength = ClassPowerSystem.Shares(InstitutionRealm.Of(empire), population);
        float Given(SocialClass social) => (strength.TryGetValue(social, out float value) ? value : 0f) * Support(social);
        float total = strength.Keys.Sum(Given);
        List<SocialClass> classes = Enum.GetValues(typeof(SocialClass)).Cast<SocialClass>().Where(social => population.TryGetValue(social, out float share) && share > 0f)
            .OrderByDescending(Given).ToList();

        Pane sum = page.Card(0f, top, 290f, height, LM.Get("faction_card_class_summary"), "houses", $"{total:0.#}%", true);
        var slices = classes.Select((social, index) => (power: Given(social), social, color: ClassTone(index))).Where(item => item.power > 0.05f).ToList();
        if (slices.Count > 0)
            sum.Pie(slices.Select(item => (item.power, item.color, item.power >= total * 0.14f ? ShellArt.Icon(IssueArt.Icon(item.social)) : null)).ToList(), (sum.W - 220f) / 2f, 0f, 52);
        sum.Hit(0f, 0f, sum.W, 220f, null, LM.Get("faction_rail_class_power"), LM.Get("faction_class_model_hint"));
        Rows(sum, "faction_class_sum", slices.Select(item => new Row
        {
            Icon = ShellArt.Icon(IssueArt.Icon(item.social)), Label = item.social.ToTranslate(), Value = $"{item.power:0.#}%", Share = item.power / Mathf.Max(0.1f, slices[0].power), Color = item.color
        }).ToList(), LM.Get("label_none"), 230f, labelWidth: 70f);

        Pane card = page.Card(298f, top, page.W - 298f, height, LM.Get("faction_card_class_table"), "people", classes.Count.ToString());
        if (classes.Count == 0)
        {
            card.Empty("people", LM.Get("label_none"));
            return;
        }
        string[] heads = { "faction_class_col_class", "faction_class_col_population", "faction_class_col_affinity", "faction_class_col_favor", "faction_class_col_support", "faction_class_col_power" };
        float[] at = { 42f, 190f, 270f, 360f, 490f, 600f };
        for (int i = 0; i < heads.Length; i++) card.Text(LM.Get(heads[i]), at[i], 0f, (i + 1 < at.Length ? at[i + 1] : card.W) - at[i] - 6f, 24f, ShellColors.Muted, 14f);
        const float step = 48f;
        Pane list = card.Scroll(0f, 28f, card.W, card.H - 28f, classes.Count * step, "faction_classes");
        for (int i = 0; i < classes.Count; i++)
        {
            SocialClass social = classes[i];
            float share = population[social] * 100f, affinity = _faction.ClassAffinities.TryGetValue(social, out float lean) ? lean : 0f,
                favor = _faction.ClassFavor.TryGetValue(social, out float liking) ? liking : 50f, support = Support(social), tall = step - 6f;
            Pane row = list.Cell(0f, i * step, list.W, tall);
            row.Icon(IssueArt.Icon(social), 8f, 7f);
            row.Text(social.ToTranslate(), at[0], 2f, 140f, 22f);
            row.Text(LM.Get(FactionClassSystem.GetStratumKey(social)), at[0], 22f, 140f, 17f, ShellColors.Muted, 13f);
            row.Text($"{share:0.#}%", at[1], 0f, 74f, tall, ShellColors.Text, 15f);
            row.Text(AffinityText(affinity), at[2], 0f, 84f, tall, affinity >= 20f ? ShellColors.Green : affinity <= -20f ? ShellColors.Red : ShellColors.Text, 14f);
            row.Bar(at[3], (tall - 10f) / 2f, 78f, 10f, (favor / 100f, favor >= 60f ? ShellColors.For : favor <= 40f ? ShellColors.Against : ShellColors.RingOn));
            row.Text($"{favor:0}", at[3] + 84f, 0f, 36f, tall, ShellColors.Text, 14f);
            row.Text($"{support:0.#}%", at[4], 0f, 100f, tall, ShellColors.Text, 15f);
            row.Text($"{Given(social):0.#}%", at[5], 0f, list.W - at[5] - 6f, tall, ShellColors.Cyan);
            // 悬停看近来恩怨与本派哪些诉求在拉拢它
            List<string> courting = (_faction.TemporaryFactionTypesRecord ?? new List<TemporaryFactionType>())
                .Select(claim => (claim, effect: FactionClassSystem.GetClaimClassEffect(claim, social))).Where(item => item.effect > 0f).OrderByDescending(item => item.effect).Take(3)
                .Select(item => $"{TranslateHelper.GetTemporaryFactionClaimText(item.claim, empire)} +{item.effect:0}").ToList();
            row.Hit(0f, 0f, list.W, tall, null, social.ToTranslate(), string.Format(LM.Get("faction_class_recent_source"), FactionClassSystem.GetFavorSourceText(_faction, social)) + "\n" +
                string.Format(LM.Get("faction_class_courting_options"), courting.Count == 0 ? LM.Get("faction_class_no_courting_option") : string.Join(" · ", courting)));
        }
    }

    private static readonly int[] ClassTones = { 0x3D5590, 0x8A7434, 0x4C7A55, 0x6D4A7C, 0x8F3428, 0x4A7F86, 0xA0653A, 0x66703C, 0x7F4760, 0x6A7078 };
    private static Color32 ClassTone(int index) => ShellColors.Hex(ClassTones[index % ClassTones.Length]);

    private static string AffinityText(float affinity) => LM.Get(affinity >= 60f ? "faction_class_affinity_core" : affinity >= 20f ? "faction_class_affinity_friendly"
        : affinity > -20f ? "faction_class_affinity_neutral" : affinity > -60f ? "faction_class_affinity_distant" : "faction_class_affinity_hostile");

    // ───────── 派务 / 党务 ─────────
    private void DrawAffairs(Pane page)
    {
        Empire empire = CurrentEmpire;
        float top = Head(page);
        if (empire != null && _faction.IsParty) DrawParty(page, top, empire);
        else if (empire != null && CourtSystem.Applies(empire)) DrawCourtAffairs(page, top, empire);
        else page.Card(0f, top, page.W, page.H - top).Empty("envoy", CourtCustoms.Text("faction_affairs_no_court", empire));
    }

    // 朝堂派系：政治本钱(资本、圣眷、怨望，可加减)、结盟与席位、人情账；下面赞成、反对、观望的议题
    private void DrawCourtAffairs(Pane page, float top, Empire empire)
    {
        const float upper = 218f;
        float third = (page.W - 16f) / 3f;
        string T(string key) => CourtCustoms.Text(key, empire);
        CourtFactionState data = CourtSystem.FactionState(empire, _faction);
        Pane capital = page.Card(0f, top, third, upper, LM.Get("faction_card_court_capital"), "ingots", CourtSystem.IsBoycotting(data) ? T("court_boycotting") : null, true);
        void Adjust(string field, float delta)
        {
            CourtSystem.AdjustFaction(empire, _faction, field, delta);
            Refresh();
        }
        (string field, string icon, float value, Color32 color)[] funds =
        {
            ("capital", "ingots", data.capital, ShellColors.Gold), ("favor", "sun", data.favor, data.favor >= 60f ? ShellColors.Green : data.favor <= 30f ? ShellColors.Red : ShellColors.Text),
            ("grievance", "heat_flag", data.grievance, data.grievance >= 60f ? ShellColors.Red : ShellColors.Text)
        };
        for (int i = 0; i < funds.Length; i++)
        {
            (string field, string icon, float value, Color32 color) = funds[i];
            capital.IconText(icon, T("court_col_" + field), 0f, 6f + i * 46f, color);
            capital.Stepper(capital.W - 160f, 5f + i * 46f, 160f, $"{value:0}", value > 0f ? () => Adjust(field, -10f) : null, () => Adjust(field, 10f));
        }

        Pane ally = page.Card(third + 8f, top, third, upper, LM.Get("faction_card_court_ally"), "envoy");
        FixedFaction friend = CourtSystem.FindFaction(empire, data.ally);
        string doing = string.IsNullOrEmpty(data.last_action) ? LM.Get("label_none") : T("court_action_" + data.last_action);
        string detail = string.IsNullOrEmpty(data.last_action_detail) ? null : data.last_action_detail;
        ally.Line(0f, 6f, ally.W, friend == null ? ShellArt.Icon("envoy") : ShellArt.Emblem(friend, _kingdom), T("faction_affairs_ally"), friend?.Name ?? LM.Get("label_none"),
            friend == null ? ShellColors.Muted : ShellColors.Cyan, null, friend == null ? null : () => UIHelper.OpenFactionDetail(friend, _kingdom));
        ally.Line(0f, 46f, ally.W, "diet", T("faction_affairs_seats"), CourtSystem.Seats(empire, _faction).ToString());
        ally.Line(0f, 86f, ally.W, "book", T("faction_affairs_action"), doing, ShellColors.Text, detail);

        Pane ledger = page.Card(2f * (third + 8f), top, third, upper, LM.Get("faction_card_court_ledger"), "list", data.reneged > 0 ? $"{T("faction_affairs_reneged")} {data.reneged}" : null);
        var debts = data.owed.Where(pair => pair.Value > 0).Select(pair => (faction: CourtSystem.FindFaction(empire, pair.Key), name: pair.Key, count: -pair.Value)).ToList();
        debts.AddRange(CourtSystem.Factions(empire).Where(other => other != _faction)
            .Select(other => (faction: other, name: "", count: CourtSystem.FactionState(empire, other).owed.TryGetValue(_faction.GetID(), out int count) ? count : 0)).Where(item => item.count > 0));
        Rows(ledger, "faction_ledger", debts.Select(item => new Row
        {
            Icon = item.faction == null ? ShellArt.Icon("party_affairs") : ShellArt.Emblem(item.faction, _kingdom), Label = item.faction?.Name ?? item.name, Value = item.count.ToString("+0;-0"),
            Color = Good(item.count > 0), Tip = T(item.count > 0 ? "faction_affairs_owed_by" : "faction_affairs_owes")
        }).ToList(), LM.Get("label_none"));

        // 各议题立场(独特议题与公共议题一起排)
        var issues = CourtIssues.UniqueIssues(_faction).Concat(CourtIssues.PublicIssuesFor(_faction)).Distinct().Select(issue => (issue, score: CourtIssues.Stance(_faction, issue)))
            .OrderByDescending(item => Mathf.Abs(item.score)).ToList();
        float low = top + upper + 8f;
        void Issues(float x, string key, string icon, int side)
        {
            var list = issues.Where(item => Math.Sign(CourtIssues.StanceLevel(item.score)) == side).ToList();
            Rows(page.Card(x, low, third, page.H - low, string.Format(LM.Get(key), list.Count), icon), key, list.Select(item => new Row
            {
                Icon = ShellArt.Icon(IssueArt.Icon(item.issue)), Label = TranslateHelper.GetTemporaryFactionClaimText(item.issue, empire), Value = Signed(item.score), Lean = item.score / 100f,
                Color = side > 0 ? ShellColors.Green : side < 0 ? ShellColors.Red : ShellColors.Muted, Tip = CourtSystem.StanceName(CourtIssues.StanceLevel(item.score))
            }).ToList(), LM.Get("label_none"));
        }
        Issues(0f, "faction_card_issue_support", "flag", 1);
        Issues(third + 8f, "faction_card_issue_oppose", "broken_chain", -1);
        Issues(2f * (third + 8f), "faction_card_issue_neutral", "sentencing", 0);
    }

    // 政党：党产与收支、民调走势、党内(党魁、党纪、一翼)、党际好感
    private void DrawParty(Pane page, float top, Empire empire)
    {
        float half = (page.W - 8f) / 2f, height = (page.H - top - 8f) / 2f, low = top + height + 8f;
        string Whole(float value) => Mathf.RoundToInt(value).ToString("+0;-0;0");

        var parts = new Dictionary<string, float>();
        float income = PartyFinanceSystem.Income(empire, _faction, parts);
        Pane funds = page.Card(0f, top, half, height, LM.Get("party_affairs_funds"), "money_bag", Whole(income));
        bool campaign = _faction.CampaignAt >= 0d && Date.getYearsSince(_faction.CampaignAt) < 1;
        float third = (funds.W - 12f) / 3f;
        funds.Stat(0f, 0f, third, 52f, "money_bag", LM.Get("party_affairs_funds_now"), $"{_faction.PartyFunds:0}", ShellColors.Gold, $"{_faction.PartyFunds:0} / {PartyFinanceSystem.FundsCap:0}");
        funds.Stat(third + 6f, 0f, third, 52f, "ingots", LM.Get("party_affairs_income"), Whole(income), Good(income >= 0f));
        funds.Stat(2f * (third + 6f), 0f, third, 52f, "flag", LM.Get("party_affairs_campaign"), _faction.CampaignAt < 0d ? "—" : $"{_faction.CampaignSpend:0}", campaign ? ShellColors.Cyan : ShellColors.Muted);
        Rows(funds, "party_funds", parts.Select(pair => new Row { Label = LM.Get(pair.Key), Value = Whole(pair.Value), Color = Good(pair.Value >= 0f), Lean = pair.Value / Mathf.Max(1f, parts.Values.Max(value => Mathf.Abs(value))) })
            .ToList(), LM.Get("label_none"), 60f, funds.H - 90f);
        funds.Text(string.Format(LM.Get("party_affairs_vote_factors"), PartyFinanceSystem.CampaignFactor(empire, _faction).ToString("0.00"), PartyFinanceSystem.ProvinceFactor(empire, _faction).ToString("0.00"),
            PartyFinanceSystem.ApprovalFactor(empire, _faction).ToString("0.00")), 0f, funds.H - 24f, funds.W, 24f, ShellColors.Muted, 14f);

        List<float> polls = _faction.PollHistory ?? new List<float>();
        string latest = polls.Count == 0 ? "—" : $"{polls[polls.Count - 1]:0.#}%";
        Pane poll = page.Card(half + 8f, top, half, height, LM.Get("party_affairs_polls"), "people", latest);
        float foot = 0f;
        // 执政党：执政表现
        if (ParliamentSystem.IsGoverningFaction(empire, _faction.GetID()))
        {
            float approval = PartyFinanceSystem.Approval(empire);
            poll.Meter(0f, poll.H - 28f, poll.W, "sentencing", LM.Get("claim_scale_approval"), approval / 100f, approval >= 50f ? ShellColors.For : approval >= 35f ? ShellColors.RingOn : ShellColors.Against,
                $"{approval:0}", 80f);
            foot = 34f;
        }
        if (empire.data?.constitutional_economy?.vote_shares is { } votes && votes.TryGetValue(_faction.GetID(), out float share) && polls.Count > 0)
        {
            poll.Text(string.Format(LM.Get("party_affairs_polls_vs_election"), $"{share * 100f:0.#}%", latest), 0f, poll.H - foot - 24f, poll.W, 24f, ShellColors.Muted, 14f);
            foot += 28f;
        }
        if (polls.Count > 1) poll.Curve(0f, 0f, poll.W, poll.H - foot - 4f, polls, ShellArt.ColorOf(_faction));
        else poll.Text(polls.Count == 0 ? LM.Get("party_affairs_polls_none") : latest, 0f, 0f, poll.W, poll.H - foot, ShellColors.Muted, 16f, TextAnchor.MiddleCenter);

        // 党魁按人认(纯净地图下多半没有实体)
        PersonView leader = _faction.GetLeaderPerson();
        bool elected = leader.Exists && _faction.ElectedLeaderId == leader.Id && _faction.LeaderElectedAt >= 0d;
        Pane inner = page.Card(0f, low, half, height, LM.Get("party_affairs_inner"), "party_affairs");
        inner.Hit(0f, -40f, inner.W, 34f, null, LM.Get("party_affairs_inner"), LM.Get("party_affairs_inner_rule"));
        inner.Person(0f, 0f, inner.W, 76f, leader, leader.Exists ? leader.Name : LM.Get("office_vacant"), leader.Exists ? LM.Get("faction_leader") : null, !leader.Exists ? null
            : elected ? string.Format(LM.Get("party_affairs_leader_elected"), leader.Name, Date.getYearsSince(_faction.LeaderElectedAt)) : string.Format(LM.Get("party_affairs_leader_interim"), leader.Name));
        third = (inner.W - 12f) / 3f;
        string wing = Enum.TryParse(_faction.WingIdeology, out PartyIdeology ideology) ? PartySystem.GetIdeologyName(ideology) : LM.Get("label_none");
        float split = PartyInnerSystem.SplitFactor(_faction);
        inner.Stat(0f, 84f, third, 52f, "seal", LM.Get("party_affairs_discipline"), $"{_faction.Discipline:0}", _faction.Discipline >= 60f ? ShellColors.Green : ShellColors.Text);
        inner.Stat(third + 6f, 84f, third, 52f, "flag", LM.Get("party_affairs_wing"), _faction.WingShare <= 0f ? LM.Get("label_none") : $"{_faction.WingShare * 100f:0}%",
            _faction.WingShare >= 0.3f ? ShellColors.Red : _faction.WingShare >= 0.2f ? ShellColors.Orange : ShellColors.Text, _faction.WingShare <= 0f ? null : wing);
        inner.Stat(2f * (third + 6f), 84f, third, 52f, "broken_chain", LM.Get("party_affairs_split"), $"×{split:0.00}", split > 1.5f ? ShellColors.Red : ShellColors.Text);
        inner.Line(0f, 148f, inner.W, "calendar", LM.Get("party_affairs_next_congress"), elected
            ? string.Format(LM.Get("party_affairs_years"), Math.Max(0, PartyInnerSystem.CongressYears - Date.getYearsSince(_faction.LeaderElectedAt))) : LM.Get("party_affairs_congress_due"));
        inner.Line(0f, 182f, inner.W, "diet", LM.Get("party_affairs_seat_loss"), _faction.LastSeatLoss <= 0f ? "—" : $"{_faction.LastSeatLoss * 100f:0}%",
            _faction.LastSeatLoss >= 0.3f ? ShellColors.Red : ShellColors.Text);

        List<FixedFaction> others = PartySystem.GetParties(empire).Where(other => other != _faction && !other.Ban).ToList();
        Pane bonds = page.Card(half + 8f, low, half, height, LM.Get("party_affairs_relations"), "envoy", others.Count.ToString());
        bonds.Hit(0f, -40f, bonds.W, 34f, null, LM.Get("party_affairs_relations"), LM.Get("party_affairs_relations_rule"));
        bool governs = ParliamentSystem.IsGoverningFaction(empire, _faction.GetID());
        Rows(bonds, "party_bonds", others.Select(other => (other, relation: PartyRelations.Relation(_faction, other))).OrderByDescending(item => item.relation).Select(item =>
        {
            bool partner = governs && ParliamentSystem.IsGoverningFaction(empire, item.other.GetID()), refuses = PartyRelations.RefusesCoalition(_faction, item.other);
            return new Row
            {
                Icon = ShellArt.Emblem(item.other, _kingdom), Label = item.other.Name, Value = Whole(item.relation), Lean = item.relation / 100f,
                Color = item.relation >= 40f ? ShellColors.Green : item.relation <= -30f ? ShellColors.Red : ShellColors.Text,
                Tip = partner ? LM.Get("party_affairs_partner") : refuses ? LM.Get("party_affairs_refuses") : null, Action = () => UIHelper.OpenFactionDetail(item.other, _kingdom)
            };
        }).ToList(), LM.Get("party_affairs_relations_none"));
    }

    // ───────── 往事：本派上过的奏议、倡议过的革新 ─────────
    private void DrawPast(Pane page)
    {
        Empire empire = CurrentEmpire;
        float top = Head(page), height = page.H - top;
        List<CourtMemorialRecord> records = empire != null && CourtSystem.Applies(empire)
            ? (CourtSystem.State(empire)?.history ?? new List<CourtMemorialRecord>()).Where(record => record.proposer == _faction.GetID()).OrderByDescending(record => record.closed).ToList()
            : new List<CourtMemorialRecord>();
        int won = records.Count(ClaimScalePanel.Succeeded);
        Pane card = page.Card(0f, top, 600f, height, LM.Get("faction_past_claims"), "edict", records.Count == 0 ? null : string.Format(LM.Get("faction_claim_history_header"), won, records.Count - won));
        if (records.Count == 0) card.Empty("edict", LM.Get("faction_past_none"));
        else Rows(card, "faction_past", RecordRows(empire, records, true), "");
        const float x = 608f;
        Pane rate = page.Card(x, top, page.W - x, 240f, LM.Get("faction_past_rate"), "sentencing", null, true);
        if (records.Count == 0) rate.Text("—", 0f, 0f, rate.W, rate.H, ShellColors.Muted, 18f, TextAnchor.MiddleCenter);
        else
        {
            rate.Pie(new List<(float, Color32, Sprite)> { (Mathf.Max(0.01f, won), ShellColors.For, null), (Mathf.Max(0.01f, records.Count - won), ShellColors.Against, null) }, 10f, 4f, 40, 22, ShellArt.Icon("edict"));
            rate.Text($"{100f * won / records.Count:0}%", 200f, 40f, rate.W - 200f, 40f, ShellColors.Gold, 28f);
            rate.Text(string.Format(LM.Get("faction_claim_history_header"), won, records.Count - won), 200f, 84f, rate.W - 200f, 24f, ShellColors.Muted, 15f);
        }
        Rows(page.Card(x, top + 248f, page.W - x, height - 248f, LM.Get("faction_card_tech_history"), "compass"), "faction_past_tech",
            empire?.CoreKingdom == null ? new List<Row>() : TechPast(empire, _faction.Name), LM.Get("faction_tech_history_none"));
    }
}
