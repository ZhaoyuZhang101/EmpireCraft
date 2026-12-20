using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.UI.Windows;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Shell.Pages;

// 帝国议会(封建制帝国，见 HolyRomanSystem)：
//   议会：三院席位的半圆、皇位、选帝侯七席、可颁的事与所费；皇位：帝国权威的收支、会选、历次会选、选举让步；
//   纷争：私战与诉讼、帝国直属(请愿、陪臣化、典押)、诸侯同盟、帝国存续；纪事：历次议会的三院票数
public sealed class DietPage
{
    private const int Chamber = 0, Crown = 1, Strife = 2, Annals = 3;
    private const float Gap = 8f;
    private static readonly (int college, string key, string icon, int color)[] Colleges =
    {
        (HolyRomanSystem.CollegeElectors, "diet_college_electors", "crown", 0xB08A3E),
        (HolyRomanSystem.CollegePrinces, "diet_college_princes", "shield", 0x3D5590),
        (HolyRomanSystem.CollegeCities, "diet_college_cities", "city", 0x4C7A55)
    };

    private readonly Action _redraw;
    private readonly Action _close;
    private Empire _empire;
    private HolyRomanState _state;
    private int _authority, _tab, _deed;
    // 皇帝退位按钮已点过一下的帝国(再点一下才生效)
    private long _abdicationArmed = -1L;

    public DietPage(Action redraw, Action close)
    {
        _redraw = redraw;
        _close = close;
    }

    public void Reset()
    {
        _tab = _deed = 0;
        _abdicationArmed = -1L;
    }

    private static string L(string key) => LM.Get(key);
    private static string F(string key, params object[] args) => string.Format(LM.Get(key), args);
    private static Color32 Grade(float value, float good, float fair) => value >= good ? ShellColors.Green : value >= fair ? ShellColors.Orange : ShellColors.Red;

    public void Draw(RealmShell shell, Kingdom realm)
    {
        _empire = realm.GetEmpire();
        Pane page = shell.OpenPage();
        if (!HolyRomanSystem.HasDiet(_empire))
        {
            float at = RealmShell.Head(page, null);
            Pane none = page.Card(0f, at, page.W, page.H - at, L("empire_diet"), "diet");
            none.Empty("diet", L("diet_none_title"));
            none.Text(L("diet_none_hint"), 0f, none.H / 2f + 46f, none.W, 24f, ShellColors.Muted, 14f, TextAnchor.MiddleCenter);
            return;
        }
        _state = HolyRomanSystem.State(_empire);
        _authority = HolyRomanSystem.Authority(_empire);
        void Turn(int tab)
        {
            _tab = tab;
            _redraw();
        }
        var facts = new List<(string, string, Color32, string)>
        {
            ("crown", _authority.ToString(), Grade(_authority, 60, 30), $"{L("diet_authority")} · {HolyRomanSystem.AuthorityTierText(_authority)}"),
            ("book", _state.last_diet_at < 0d ? L("diet_never") : PageBits.Ago(_state.last_diet_at), ShellColors.Text, L("diet_last"))
        };
        if (_state.banned_kingdom_id >= 0) facts.Add(("edict", _state.banned_name, ShellColors.Red, L("diet_ban")));
        if (_state.interregnum_since >= 0d) facts.Add(("minister", _state.vicar_name, ShellColors.Orange, F("diet_interregnum_chip", _state.vicar_name)));
        float top = RealmShell.Head(page, new (string, bool, UnityEngine.Events.UnityAction)[]
        {
            (L("diet_tab_chamber"), _tab == Chamber, () => Turn(Chamber)), (L("diet_crown_title"), _tab == Crown, () => Turn(Crown)),
            (L("diet_tab_strife"), _tab == Strife, () => Turn(Strife)), (L("diet_tab_annals"), _tab == Annals, () => Turn(Annals))
        }, facts.ToArray());
        switch (_tab)
        {
            case Crown: DrawCrownTab(page, top); break;
            case Strife: DrawStrife(page, top); break;
            case Annals: DrawAnnals(page, top); break;
            default: DrawChamber(page, top); break;
        }
    }

    // ───────── 议会 ─────────
    private void DrawChamber(Pane page, float top)
    {
        const float upper = 208f, middle = 178f, left = 658f;
        List<HolyRomanSystem.DietVoter> voters = HolyRomanSystem.Voters(_empire);
        Pane house = page.Card(0f, top, left, upper, L("diet_colleges_title"), "diet", F("diet_seats", voters.Count));
        Hemicycle(house, 0f, 0f, 290f, house.H, Colleges.Select(item => (voters.Count(voter => voter.college == item.college), ShellColors.Hex(item.color))).ToList());
        float most = Mathf.Max(1, Colleges.Max(item => voters.Count(voter => voter.college == item.college)));
        for (int i = 0; i < Colleges.Length; i++)
        {
            (int college, string key, string icon, int color) = Colleges[i];
            List<HolyRomanSystem.DietVoter> seats = voters.Where(voter => voter.college == college).ToList();
            string names = seats.Count == 0 ? L("label_none") : string.Join("\n", seats.Select(voter => college == HolyRomanSystem.CollegeElectors
                ? voter.who.Exists ? voter.who.Name : voter.person?.getName() ?? voter.realm.GetKingdomName() : voter.realm.GetKingdomName()));
            house.Meter(304f, 8f + i * 36f, house.W - 304f, icon, L(key), seats.Count / most, ShellColors.Hex(color), seats.Count.ToString(), 76f, 30f, names);
        }
        List<Kingdom> church = HolyRomanSystem.Members(_empire).Where(HolyRomanSystem.IsChurchEstate).ToList();
        house.Meter(304f, 8f + 3 * 36f, house.W - 304f, "temple", L("diet_church_princes"), church.Count / most, ShellColors.Hex(0x6D4A7C), church.Count.ToString(), 76f, 30f, Names(church));

        // 皇位：在位者、加冕、储君、家族领地
        bool elective = HolyRomanSystem.IsElective(_empire);
        float x = left + Gap;
        Pane crown = page.Card(x, top, page.W - x, upper, L("diet_crown_title"), "crown", L(elective ? "diet_elective_vote" : "diet_elective_hereditary"));
        PersonView emperor = _empire.EmperorPerson;
        crown.Avatar(emperor, 0f, 0f, 70f, null, emperor.Alive ? () => ShellPeople.Open(emperor) : null, _empire.CoreKingdom);
        crown.Text(emperor.Alive ? emperor.Name : L("office_vacant"), 82f, 4f, crown.W - 82f, 24f, ShellColors.Gold, 17f);
        crown.Text(F("diet_house_terms", _state.house_terms), 82f, 27f, crown.W - 82f, 20f, ShellColors.Muted, 14f);
        (string status, Color32 tone) = CrownStatus();
        crown.Text(status, 82f, 48f, crown.W - 82f, 20f, tone, 14f);
        PersonView heir = HolyRomanSystem.KingOfRomansPerson(_empire);
        crown.Line(0f, 82f, crown.W, "token", L("diet_heir"), heir.Exists ? heir.Name : L("label_none"), heir.Exists ? ShellColors.Text : ShellColors.Muted, null,
            heir.Exists ? () => ShellPeople.Open(heir) : null);
        float share = HolyRomanSystem.HouseShare(_empire);
        crown.Meter(0f, 114f, crown.W, "gentry", L("diet_house"), share, share >= 0.25f ? ShellColors.For : ShellColors.Gold, $"{share:P0}", 64f);

        DrawElectors(page, top + upper + Gap, middle);
        DrawDeeds(page, top + upper + middle + 2f * Gap, page.H - top - upper - middle - 2f * Gap);
    }

    // 半圆席：四排，按角度从左到右排各院；席位太多就按比例折成 72 席
    internal static void Hemicycle(Pane pane, float x, float y, float width, float height, List<(int seats, Color32 color)> parts)
    {
        int total = parts.Sum(part => part.seats);
        if (total == 0) return;
        const int rows = 4, cap = 72;
        int shown = Mathf.Min(cap, total);
        float outer = Mathf.Min(width / 2f - 8f, height - 12f), inner = outer * 0.45f;
        var spots = new List<(float angle, float radius)>();
        float[] radii = Enumerable.Range(0, rows).Select(row => Mathf.Lerp(inner, outer, row / (rows - 1f))).ToArray();
        int placed = 0;
        for (int row = 0; row < rows; row++)
        {
            int count = row == rows - 1 ? shown - placed : Mathf.Min(shown - placed, Mathf.RoundToInt(shown * radii[row] / radii.Sum()));
            for (int i = 0; i < count; i++) spots.Add((count == 1 ? 0.5f : i / (count - 1f), radii[row]));
            placed += count;
        }
        spots = spots.OrderBy(spot => spot.angle).ToList();
        int at = 0, passed = 0;
        for (int i = 0; i < spots.Count; i++)
        {
            while (at < parts.Count - 1 && i * total / spots.Count >= passed + parts[at].seats) passed += parts[at++].seats;
            float angle = Mathf.PI * (1f - spots[i].angle);
            float px = Mathf.Round((x + width / 2f + Mathf.Cos(angle) * spots[i].radius) / 2f) * 2f - 6f, py = Mathf.Round((y + height - 8f - Mathf.Sin(angle) * spots[i].radius) / 2f) * 2f - 6f;
            pane.Fill(px, py, 12f, 12f, ShellColors.Body);
            pane.Fill(px + 2f, py + 2f, 8f, 8f, parts[at].color);
        }
    }

    // 选帝侯七席：三教会席(随主教领与宗教等级而定) + 四世俗席(绑定领国：停权橙、出缺灰)；卡上"授予""褫夺"
    private void DrawElectors(Pane page, float y, float height)
    {
        // 教会席按人列(主教、城主多半没有实体，见 HolyRomanSystem.ChurchElectorPeople)
        List<PersonView> church = HolyRomanSystem.ChurchElectorPeople(_empire);
        var seats = new List<(PersonView who, Kingdom realm, int status, bool church)>();
        for (int i = 0; i < HolyRomanSystem.ChurchSeats; i++)
            seats.Add(i < church.Count ? (church[i], church[i].Kingdom, 0, true) : (default, null, 2, true));
        foreach ((Kingdom realm, PersonView holder, int status) in HolyRomanSystem.SecularSeatPeople(_empire)) seats.Add((holder, realm, realm == null ? 2 : status, false));
        Kingdom core = _empire.CoreKingdom;
        int Lean(Kingdom realm) => realm == null ? 0 : realm == core ? 1 : (World.world.diplomacy?.getOpinion(realm, core)?.total ?? 0) is var value && value >= 20 ? 1 : value <= -20 ? -1 : 0;
        Pane card = page.Card(0f, y, page.W, height, L("diet_electors_title"), "shield", F("diet_electors_header", seats.Count(seat => seat.status == 0)));
        float titled = 60f + Pane.TextWidth(L("diet_electors_title"), 18f);
        string last = _state.elector_log?.LastOrDefault();
        page.Hit(0f, y, titled, 40f, null, L("diet_electors_title"), L("diet_elector_note") + (string.IsNullOrEmpty(last) ? "" : "\n\n" + last));
        void Act(Action act)
        {
            act();
            _redraw();
        }
        if (HolyRomanSystem.HasVacantSeat(_empire))
        {
            page.Button(L("diet_elector_grant"), titled, y + 7f, 76f, 26f, () => Act(() => HolyRomanSystem.ActGrantElector(_empire)), true, true, L("diet_elector_grant"), Price(HolyRomanSystem.ElectorGrantThreshold, HolyRomanSystem.ElectorGrantCost), 14f);
            titled += 82f;
        }
        if (HolyRomanSystem.BannedHoldsSeat(_empire))
            page.Button(L("diet_elector_strip"), titled, y + 7f, 76f, 26f, () => Act(() => HolyRomanSystem.ActStripElector(_empire)), true, true, L("diet_elector_strip"), Price(0, HolyRomanSystem.ElectorStripCost), 14f);
        float cell = (card.W - 6f * (seats.Count - 1)) / Mathf.Max(1, seats.Count);
        for (int i = 0; i < seats.Count; i++)
        {
            (PersonView who, Kingdom realm, int status, bool clergy) = seats[i];
            Pane seat = card.Cell(i * (cell + 6f), 0f, cell, card.H);
            seat.Icon(clergy ? "temple" : "crown", 4f, 4f, 22f, status != 0);
            seat.Avatar(who, (cell - 42f) / 2f, 5f, 42f, null, null, realm);
            if (realm != null) seat.Flag(realm, (cell - 34f) / 2f, 51f, 34f);
            seat.Text(realm == null ? L("diet_elector_vacant") : realm.GetKingdomName(), 2f, 75f, cell - 4f, 22f, status == 2 ? ShellColors.Locked : ShellColors.Text, 15f, TextAnchor.MiddleCenter);
            int lean = Lean(realm);
            string line = status == 1 ? L("diet_elector_suspended") : status == 2 ? L(clergy ? "diet_elector_church" : "diet_elector_secular")
                : L(lean > 0 ? "gentry_stance_loyal" : lean < 0 ? "gentry_stance_estranged" : "gentry_stance_neutral");
            seat.Text(line, 2f, 97f, cell - 4f, 20f, status == 1 ? ShellColors.Orange : status == 2 ? ShellColors.Locked : lean > 0 ? ShellColors.Green : lean < 0 ? ShellColors.Red : ShellColors.Muted, 14f,
                TextAnchor.MiddleCenter);
            seat.Hit(0f, 0f, cell, card.H, realm == null ? null : () => KingdomOverviewWindow.Open(realm), L(clergy ? "diet_elector_church" : "diet_elector_secular"),
                realm == null ? L("diet_elector_vacant") : $"{realm.GetKingdomFullName()}\n{(who.Exists ? who.Name : L("label_none"))}");
        }
    }

    private static string Price(int threshold, int cost) => threshold > 0 ? F("diet_spend_detail", threshold, cost) : F("diet_spend_free", cost);

    private sealed class Deed
    {
        public string Title, Icon, Body, Tip, Blocked;
        public int Threshold, Cost;
        public Func<string> Act;
    }

    // 可颁的事：每件的门槛、所费、做不成的缘由；Act 返回要说给人听的结果(空 = 不必说)
    private List<Deed> Deeds()
    {
        string failed = L("diet_act_failed");
        string Voted(DietRecord record) => record == null ? failed : record.outcome;
        bool banned = _state.banned_kingdom_id >= 0, reformed = HolyRomanSystem.ReformEnacted(_empire);
        string reform = reformed ? L("diet_reform_done_tip") : !HolyRomanSystem.ReformNodeEnacted(_empire) ? L("diet_reform_need_node_tip") : null;
        bool low = _authority < HolyRomanSystem.CollapseAuthority;
        string abdication = !HolyRomanSystem.DissolutionEnabled ? L("diet_survival_disabled") : HolyRomanSystem.AbdicationBlocker(_empire, _state);
        return new List<Deed>
        {
            new() { Title = L("diet_act_convene"), Icon = "diet", Act = () => Voted(HolyRomanSystem.ActConvene(_empire)) },
            new()
            {
                Title = L(banned ? "diet_act_lift" : "diet_act_ban"), Icon = "edict", Threshold = banned ? 0 : HolyRomanSystem.BanThreshold, Cost = banned ? 0 : HolyRomanSystem.BanCost,
                Body = banned ? _state.banned_name : null,
                Act = () => banned ? HolyRomanSystem.ActLiftBan(_empire) ? null : failed : Voted(HolyRomanSystem.ActProposeBan(_empire))
            },
            new()
            {
                Title = L("diet_act_reform"), Icon = "governance", Threshold = HolyRomanSystem.ReformThreshold, Cost = HolyRomanSystem.ReformCost, Blocked = reform,
                Body = reformed ? F("diet_reform_on", HolyRomanSystem.CircleCount(_empire), _state.court_rulings) : null, Act = () => Voted(HolyRomanSystem.ActEnactReform(_empire))
            },
            new() { Title = L("diet_act_charter"), Icon = "city", Act = () => HolyRomanSystem.ActCharterFreeCity(_empire) == null ? failed : null },
            new()
            {
                Title = L("diet_act_church"), Icon = "temple", Blocked = HolyRomanSystem.ChurchBlocker(_empire) == null ? null : failed,
                Act = () => HolyRomanSystem.ActEndowChurch(_empire) == null ? failed : null
            },
            new() { Title = L("diet_act_pawn"), Icon = "ingots", Act = () => HolyRomanSystem.PawnFreeCity(_empire) ? null : failed },
            new()
            {
                Title = L("diet_pawn_redeem"), Icon = "cash_coins", Body = string.Join("\n", (_state.pawns ?? new List<PawnRecord>()).Select(Pawn)),
                Blocked = _state.pawns?.Count > 0 ? null : L("diet_no_pawn"), Act = () => HolyRomanSystem.ActRedeem(_empire) ? null : L("diet_pawn_redeem_tip")
            },
            new()
            {
                Title = L("diet_survival_abdication"), Icon = "broken_chain", Blocked = low && HolyRomanSystem.DissolutionEnabled ? null : abdication ?? failed,
                Body = abdication ?? L("diet_survival_abdication_ready"), Act = null
            }
        };
    }

    private static string Pawn(PawnRecord pawn) =>
        F("diet_pawn_detail", pawn.city_name, pawn.holder_name, MoneyDisplay.Format((long)(pawn.price * 1.2f)), Mathf.Max(0, 30 - Date.getYearsSince(pawn.at)));

    private void DrawDeeds(Pane page, float y, float height)
    {
        const float left = 566f;
        List<Deed> deeds = Deeds();
        _deed = Mathf.Clamp(_deed, 0, deeds.Count - 1);
        bool Ready(Deed deed) => deed.Blocked == null && _authority >= deed.Threshold;
        Pane card = page.Card(0f, y, left, height, L("diet_actions_title"), "edict", $"{deeds.Count(Ready)} / {deeds.Count}");
        float wide = (card.W - 18f) / 4f, tall = (card.H - 6f) / 2f;
        for (int i = 0; i < deeds.Count; i++)
        {
            Deed deed = deeds[i];
            int index = i;
            bool ready = Ready(deed);
            card.Tile(i % 4 * (wide + 6f), i / 4 * (tall + 6f), wide, tall, deed.Icon, deed.Title, deed.Cost > 0 ? "−" + deed.Cost : null, ready ? ShellColors.Gold : ShellColors.Locked, _deed == i, true,
                () =>
                {
                    _deed = index;
                    _abdicationArmed = -1L;
                    _redraw();
                }, deed.Blocked, 44f);
            if (!ready) card.Icon("lock", i % 4 * (wide + 6f) + wide - 26f, i / 4 * (tall + 6f) + 4f, 20f, true);
        }

        Deed chosen = deeds[_deed];
        Pane side = page.Card(left + Gap, y, page.W - left - Gap, height, chosen.Title, chosen.Icon, null, true);
        float foot = side.H - 36f, pie = side.Pie(new List<(float, Color32, Sprite)>
        {
            (_authority, _authority >= chosen.Threshold ? ShellColors.For : ShellColors.Against, null), (100 - _authority, ShellColors.Hex(0x3A3F3C), null)
        }, 0f, Mathf.Max(0f, (foot - 148f) / 2f - 2f), 33, 18, ShellArt.Icon(chosen.Icon));
        float x = pie + 16f, wide2 = side.W - x;
        side.Line(x, 2f, wide2, "crown", L("diet_authority"), $"{_authority} · {HolyRomanSystem.AuthorityTierText(_authority)}", Grade(_authority, 60, 30));
        side.Line(x, 32f, wide2, "sentencing", L("diet_threshold"), chosen.Threshold > 0 ? chosen.Threshold.ToString() : "—", _authority >= chosen.Threshold ? ShellColors.Green : ShellColors.Red);
        side.Line(x, 62f, wide2, "ingots", L("diet_cost"), chosen.Cost > 0 ? "−" + chosen.Cost : "—", chosen.Cost > 0 ? ShellColors.Orange : ShellColors.Muted, L("diet_spend_note"));
        string note = chosen.Blocked ?? chosen.Body;
        if (!string.IsNullOrEmpty(note))
        {
            side.Paragraph(x, 96f, wide2, note.Length > 60 ? note.Substring(0, 58) + "…" : note, chosen.Blocked != null ? ShellColors.Orange : ShellColors.Muted, 14f);
            side.Hit(x, 94f, wide2, Mathf.Max(20f, foot - 98f), null, chosen.Title, note);
        }
        if (chosen.Act != null)
        {
            side.Button(chosen.Title, 0f, foot + 2f, side.W, 34f, () =>
            {
                string said = chosen.Act();
                if (!string.IsNullOrEmpty(said)) WorldTip.showNow(said, false, "top", 3f);
                _redraw();
            }, false, chosen.Blocked == null);
            return;
        }
        // 权威不到 10：皇帝退位(点两下才生效)
        bool armed = _abdicationArmed == _empire.data.id;
        side.Button(L(armed ? "diet_act_abdicate_confirm" : "diet_act_abdicate"), 0f, foot + 2f, side.W, 34f, () =>
        {
            if (!armed)
            {
                _abdicationArmed = _empire.data.id;
                _redraw();
                return;
            }
            _abdicationArmed = -1L;
            if (HolyRomanSystem.ActAbdicate(_empire)) _close();
            else _redraw();
        }, false, chosen.Blocked == null);
    }

    // ───────── 皇位 ─────────
    private void DrawCrownTab(Pane page, float top)
    {
        const float left = 440f;
        bool elective = HolyRomanSystem.IsElective(_empire);
        float height = page.H - top, upper = 356f, x = left + Gap, right = page.W - x;

        // 帝国权威：表盘、近来收支、各事项所费(够门槛的亮着)
        Pane card = page.Card(0f, top, left, height, L("diet_authority_title"), "crown", HolyRomanSystem.AuthorityTierText(_authority));
        card.Picture(ShellArt.Gauge(_authority / 100f), (card.W - 240f) / 2f, 0f, 240f, 132f);
        card.Text(_authority.ToString(), 0f, 92f, card.W, 34f, Grade(_authority, 60, 30), 26f, TextAnchor.MiddleCenter);
        var costs = new List<(string key, string icon, int threshold, int cost)>
        {
            ("diet_cost_reform", "governance", HolyRomanSystem.ReformThreshold, HolyRomanSystem.ReformCost), ("diet_cost_peace", "shield", HolyRomanSystem.PeaceThreshold, HolyRomanSystem.PeaceCost),
            ("diet_cost_ban", "edict", HolyRomanSystem.BanThreshold, HolyRomanSystem.BanCost), ("diet_cost_privilege", "token", 0, HolyRomanSystem.PrivilegeCost),
            ("diet_cost_grant", "imperial_seal", HolyRomanSystem.ElectorGrantThreshold, HolyRomanSystem.ElectorGrantCost), ("diet_cost_strip", "broken_chain", 0, HolyRomanSystem.ElectorStripCost)
        };
        if (elective) costs.Add(("diet_cost_hereditary", "gentry", HolyRomanSystem.HereditaryThreshold, HolyRomanSystem.HereditaryCost));
        const int columns = 4;
        float cell = (card.W - 6f * (columns - 1)) / columns, block = Mathf.Ceil(costs.Count / (float)columns) * 62f - 6f;
        Pane log = card.Sub(0f, 140f, card.W, card.H - 140f - block - 12f, "AuthorityLog");
        log.Log((_state.authority_log ?? new List<AuthorityEntry>()).AsEnumerable().Reverse().Select(entry =>
            ($"{entry.delta:+0;-0;0} · {PageBits.Ago(entry.at)}".ColorString(ShellColors.Tag(entry.delta > 0 ? ShellColors.Green : ShellColors.Red)), entry.text)), L("diet_authority_none"), "diet_authority", 104f);
        for (int i = 0; i < costs.Count; i++)
        {
            (string key, string icon, int threshold, int cost) = costs[i];
            bool enough = _authority >= threshold;
            Pane tile = card.Cell(i % columns * (cell + 6f), card.H - block + i / columns * 62f, cell, 56f);
            tile.Icon(icon, 6f, 14f, 28f, !enough);
            tile.Text(L(key), 38f, 7f, cell - 42f, 20f, enough ? ShellColors.Text : ShellColors.Locked, 14f);
            tile.Text((threshold > 0 ? threshold + " / " : "") + "−" + cost, 38f, 28f, cell - 42f, 20f, enough ? ShellColors.Gold : ShellColors.Locked, 14f);
            tile.Hit(0f, 0f, cell, 56f, null, L(key), Price(threshold, cost) + "\n" + L("diet_spend_note"));
        }

        // 皇位近况：改革、诸侯主权、帝国战争、会选、对立国王、帝国代理
        Pane crown = page.Card(x, top, right, upper, L("diet_crown_title"), "palace", L(elective ? "diet_elective_vote" : "diet_elective_hereditary"));
        var rows = new List<(string icon, string label, string value, Color32 color, string tip)>();
        (string status, Color32 tone) = CrownStatus();
        rows.Add(("crown", L("diet_coronation"), status, tone, null));
        PersonView heir = HolyRomanSystem.KingOfRomansPerson(_empire);
        if (elective) rows.Add(("token", L("diet_heir"), heir.Exists ? heir.Name : L("label_none"), ShellColors.Text, null));
        rows.Add(("governance", L("diet_reform"), HolyRomanSystem.ReformEnacted(_empire) ? F("diet_reform_on", HolyRomanSystem.CircleCount(_empire), _state.court_rulings)
            : HolyRomanSystem.ReformNodeEnacted(_empire) ? F("diet_reform_pending", _authority, HolyRomanSystem.ReformThreshold) : L("diet_reform_off"),
            HolyRomanSystem.ReformEnacted(_empire) ? ShellColors.Green : ShellColors.Muted, null));
        rows.Add(("banners", L("diet_sovereignty"), _state.sovereign_princes ? _state.peace_name : L("label_none"), _state.sovereign_princes ? ShellColors.Red : ShellColors.Muted, null));
        War war = HolyRomanSystem.ImperialWar(_empire);
        if (war != null) rows.Add(("swords", L("diet_imperial_war"), war.data.name, ShellColors.Red, null));
        if (elective && _state.anti_king_id >= 0)
        {
            War contest = HolyRomanSystem.ContestWar(_empire);
            rows.Add(("heat_flag", L("diet_anti_king"), _state.anti_king_name, ShellColors.Red, contest?.data.name));
        }
        if (elective && _state.interregnum_since >= 0d)
            rows.Add(("minister", L("diet_vicar"), F("diet_vicar_detail", _state.vicar_name, Date.getYearsSince(_state.interregnum_since)), ShellColors.Orange, null));
        for (int i = 0; i < rows.Count; i++) crown.Line(0f, i * 30f, crown.W, rows[i].icon, rows[i].label, rows[i].value, rows[i].color, rows[i].tip);
        // 拉票：各候选眼下的票(没有实体的诸侯也在)
        List<(HolyRomanSystem.Prince candidate, int votes)> standing = elective ? HolyRomanSystem.CampaignStandingPeople(_empire).OrderByDescending(item => item.votes).ToList()
            : new List<(HolyRomanSystem.Prince, int)>();
        float at = rows.Count * 30f + 8f;
        crown.Fill(0f, at - 5f, crown.W, 2f, ShellColors.Rule);
        int fit = Mathf.FloorToInt((crown.H - at) / 38f);
        for (int i = 0; i < standing.Count && i < fit; i++)
        {
            (HolyRomanSystem.Prince prince, int votes) = standing[i];
            float y = at + i * 38f;
            crown.Avatar(prince.who, 0f, y, 34f, null, () => ShellPeople.Open(prince.who), prince.realm);
            crown.Meter(40f, y + 3f, crown.W - 40f, (Sprite)null, prince.Name, votes / 7f, i == 0 ? ShellColors.Gold : ShellColors.Neutral, votes.ToString(), 120f, 30f, prince.realm?.GetKingdomName());
        }
        if (standing.Count == 0)
        {
            ElectionRecord last = _state.elections?.LastOrDefault();
            if (last != null) crown.Line(0f, at, crown.W, "hu", L("diet_election"), last.winner, ShellColors.Gold, $"{last.outcome}\n{last.tally}");
        }

        float below = top + upper + Gap, lower = height - upper - Gap, half = (right - Gap) / 2f;
        page.Card(x, below, half, lower, L("diet_elections_title"), "tablet").Log((_state.elections ?? new List<ElectionRecord>()).AsEnumerable().Reverse()
            .Select(record => (PageBits.Ago(record.at), $"{record.winner.ColorString(ShellColors.Tag(ShellColors.Gold))} · {record.outcome} · {record.tally}")), L("diet_elections_none"), "diet_elections");
        List<string> concessions = (_state.concessions ?? new List<string>()).AsEnumerable().Reverse().ToList();
        page.Card(x + half + Gap, below, half, lower, L("diet_concessions_title"), "envoy", concessions.Count.ToString())
            .Log(concessions.Select((text, i) => ((concessions.Count - i).ToString(), text)), L("label_none"), "diet_concessions", 34f);
    }

    // ───────── 纷争 ─────────
    private void DrawStrife(Pane page, float top)
    {
        float height = page.H - top, half = (page.W - Gap) / 2f, x = half + Gap;
        List<string> departed = _state.departed_log ?? new List<string>();
        List<Kingdom> league = HolyRomanSystem.LeagueMembers(_empire);
        bool leagued = _state.league_leader_id >= 0 && league.Count > 0, waning = _authority < HolyRomanSystem.LowRecover || departed.Count > 0;
        float upper = leagued || waning ? Mathf.Round(height * 0.64f) : height;

        // 进行中的私战(帝国改革后只有违禁私战，红字)、待裁的诉讼；下接最近的裁决
        Pane feuds = page.Card(0f, top, half, upper, L("diet_feud_title"), "swords", F("diet_feud_header", _state.private_war_count, _state.court_rulings));
        var cases = new List<(string icon, long from, long to, string title, string line, Color32 color)>();
        foreach (PrivateWarRecord record in (_state.private_wars ?? new List<PrivateWarRecord>()).Where(item => item.ended_at < 0d))
            cases.Add(("swords", record.attacker_id, record.defender_id, $"{record.attacker_name} — {record.defender_name}",
                F(record.illegal ? "diet_feud_illegal_row" : "diet_feud_row", record.city_names, Date.getYearsSince(record.at) + 1), record.illegal ? ShellColors.Red : ShellColors.Orange));
        foreach (LawsuitRecord suit in _state.lawsuits ?? new List<LawsuitRecord>())
            cases.Add(("sentencing", suit.plaintiff_id, suit.defendant_id, F("diet_lawsuit_title", suit.plaintiff_name, suit.defendant_name),
                F("diet_lawsuit_row", suit.city_name, Date.getYearsSince(suit.filed_at)) + (suit.bribed ? L("diet_lawsuit_bribed") : ""), ShellColors.Cyan));
        float listHeight = cases.Count == 0 ? 96f : Mathf.Min(cases.Count * 56f, feuds.H * 0.6f);
        if (cases.Count == 0)
        {
            feuds.Icon("shield", (feuds.W - 42f) / 2f, 2f, 42f, true);
            feuds.Text(L("diet_feud_quiet"), 0f, 46f, feuds.W, 22f, ShellColors.Green, 16f, TextAnchor.MiddleCenter);
            feuds.Text(L(HolyRomanSystem.ReformEnacted(_empire) ? "diet_feud_quiet_reformed" : "diet_feud_quiet_hint"), 0f, 68f, feuds.W, 20f, ShellColors.Muted, 13f, TextAnchor.MiddleCenter);
        }
        Pane list = feuds.Scroll(0f, 0f, feuds.W, listHeight, cases.Count * 56f, "diet_feuds");
        for (int i = 0; i < cases.Count; i++)
        {
            var item = cases[i];
            Kingdom from = World.world.kingdoms.get(item.from), to = World.world.kingdoms.get(item.to);
            Pane row = list.Cell(0f, i * 56f, list.W, 50f);
            if (PageBits.Alive(from)) row.Flag(from, 6f, 8f, 48f, () => KingdomOverviewWindow.Open(from));
            row.Icon(item.icon, 60f, 11f);
            if (PageBits.Alive(to)) row.Flag(to, 94f, 8f, 48f, () => KingdomOverviewWindow.Open(to));
            row.Text(item.title, 152f, 4f, row.W - 158f, 22f, ShellColors.Text, 15f);
            row.Text(item.line, 152f, 25f, row.W - 158f, 20f, item.color, 14f);
        }
        feuds.Fill(0f, listHeight + 5f, feuds.W, 2f, ShellColors.Rule);
        List<string> rulings = (_state.court_log ?? new List<string>()).AsEnumerable().Reverse().ToList();
        feuds.Sub(0f, listHeight + 12f, feuds.W, feuds.H - listHeight - 12f, "Rulings").Log(rulings.Select((text, i) => ("", text)), L("label_none"), "diet_rulings", 8f);

        // 帝国直属：待决的请愿、近年的陪臣化与受阻、典押中的自由城市；"维护"驳回请愿、"赎回"最早一笔典押
        (Kingdom lord, Kingdom small) = HolyRomanSystem.PendingPetition(_empire);
        List<PawnRecord> pawns = _state.pawns ?? new List<PawnRecord>();
        List<MediatizationRecord> history = _state.mediatizations ?? new List<MediatizationRecord>();
        Pane near = page.Card(x, top, half, upper, L("diet_immediacy_title"), "city", F("diet_immediacy_header", history.Count(record => !record.blocked), history.Count(record => record.blocked)));
        float y = 0f;
        if (lord != null)
        {
            Pane row = near.Cell(0f, y, near.W, 56f, true);
            row.Flag(lord, 6f, 11f, 48f, () => KingdomOverviewWindow.Open(lord));
            row.Icon("envoy", 60f, 14f);
            row.Flag(small, 94f, 11f, 48f, () => KingdomOverviewWindow.Open(small));
            row.Text(L("diet_petition"), 152f, 7f, row.W - 250f, 22f, ShellColors.Orange, 15f);
            row.Text(F("diet_petition_detail", lord.GetKingdomName(), small.GetKingdomName()), 152f, 28f, row.W - 250f, 20f, ShellColors.Muted, 13f);
            row.Button(L("diet_immediacy_defend"), row.W - 90f, 12f, 82f, 32f, () =>
            {
                if (!HolyRomanSystem.ActDefendImmediacy(_empire)) WorldTip.showNow(L("diet_act_failed"), false, "top", 3f);
                _redraw();
            }, false, true, L("diet_immediacy_defend"), Price(HolyRomanSystem.VetoThreshold, HolyRomanSystem.VetoCost));
            y += 62f;
        }
        for (int i = 0; i < pawns.Count && y + 44f < near.H * 0.6f; i++)
        {
            Pane row = near.Cell(0f, y, near.W, 40f);
            row.Icon("ingots", 8f, 6f);
            row.Text(Pawn(pawns[i]), 42f, 0f, row.W - (i == 0 ? 142f : 50f), 40f, ShellColors.Text, 14f);
            if (i == 0)
                row.Button(L("diet_pawn_redeem"), row.W - 90f, 5f, 82f, 30f, () =>
                {
                    if (!HolyRomanSystem.ActRedeem(_empire)) WorldTip.showNow(L("diet_pawn_redeem_tip"), false, "top", 3f);
                    _redraw();
                }, true);
            y += 46f;
        }
        near.Sub(0f, y, near.W, near.H - y, "Mediatized").Log(history.AsEnumerable().Reverse().Select(record => (L("diet_mediatize_route_" + record.route),
            F(record.blocked ? "diet_mediatize_blocked" : "diet_mediatize_done", record.small, record.lord, Date.getYearsSince(record.at))
                .ColorString(ShellColors.Tag(record.blocked ? ShellColors.Green : ShellColors.Red)))), L("diet_immediacy_none"), "diet_mediatized", 64f);

        float below = top + upper + Gap, lower = height - upper - Gap;
        if (leagued)
        {
            Kingdom head = World.world.kingdoms.get(_state.league_leader_id);
            bool fighting = HolyRomanSystem.LeagueWar(_empire) != null;
            Pane card = page.Card(0f, below, waning ? half : page.W, lower, _state.league_name, "chain", L(fighting ? "diet_league_at_war" : "diet_league_peace"));
            card.Text(F("diet_league_detail", head?.GetKingdomName() ?? L("label_none"), league.Count, L(fighting ? "diet_league_at_war" : "diet_league_peace")), 0f, 0f, card.W, 22f, ShellColors.Orange, 14f);
            const float cell = 92f;
            int columns = Mathf.Max(1, Mathf.FloorToInt((card.W - 14f) / cell));
            Pane flags = card.Scroll(0f, 28f, card.W, card.H - 28f, Mathf.Ceil(league.Count / (float)columns) * 62f, "diet_league");
            List<Kingdom> order = league.OrderByDescending(kingdom => kingdom == head).ToList();
            for (int i = 0; i < order.Count; i++)
            {
                Kingdom member = order[i];
                float left = i % columns * cell, up = i / columns * 62f;
                flags.Flag(member, left + 20f, up + 2f, 48f, () => KingdomOverviewWindow.Open(member));
                flags.Text(member.GetKingdomName(), left, up + 36f, cell - 4f, 20f, member == head ? ShellColors.Gold : ShellColors.Text, 13f, TextAnchor.MiddleCenter);
            }
        }
        if (!waning) return;
        // 帝国存续：式微年数、退位还差什么、已离去的同盟与保护人
        Pane fate = page.Card(leagued ? x : 0f, below, leagued ? half : page.W, lower, L("diet_survival_title"), "broken_chain", $"{_authority} · {HolyRomanSystem.AuthorityTierText(_authority)}");
        fate.Text(_state.authority_low_since >= 0d ? F("diet_survival_low", HolyRomanSystem.LowAuthority, Date.getYearsSince(_state.authority_low_since), HolyRomanSystem.ProtectorLowYears)
            : F("diet_survival_recovering", HolyRomanSystem.LowAuthority), 0f, 0f, fate.W, 22f, ShellColors.Orange, 14f);
        string blocker = HolyRomanSystem.DissolutionEnabled ? HolyRomanSystem.AbdicationBlocker(_empire, _state) : L("diet_survival_disabled");
        fate.Line(0f, 24f, fate.W, "crown", L("diet_survival_abdication"), blocker ?? L("diet_survival_abdication_ready"), blocker == null ? ShellColors.Red : ShellColors.Muted, blocker);
        fate.Sub(0f, 58f, fate.W, fate.H - 58f, "Departed").Log(departed.AsEnumerable().Reverse().Select(text => (L("diet_survival_departed"), text)), L("label_none"), "diet_departed", 52f);
    }

    // ───────── 纪事 ─────────
    private void DrawAnnals(Pane page, float top)
    {
        List<DietRecord> records = (_state.diets ?? new List<DietRecord>()).AsEnumerable().Reverse().ToList();
        Pane card = page.Card(0f, top, page.W, page.H - top, L("diet_records_title"), "tablet", records.Count.ToString());
        if (records.Count == 0)
        {
            card.Empty("diet", L("diet_records_none"));
            return;
        }
        const float tall = 68f;
        Pane list = card.Scroll(0f, 0f, card.W, card.H, records.Count * (tall + 6f), "diet_records");
        for (int i = 0; i < records.Count; i++)
        {
            DietRecord record = records[i];
            Pane row = list.Cell(0f, i * (tall + 6f), list.W, tall);
            row.Fill(2f, 2f, 4f, tall - 4f, record.passed ? ShellColors.For : ShellColors.Against);
            row.Text(HolyRomanSystem.AgendaText(record.agenda, record.subject), 16f, 7f, 330f, 26f, record.passed ? ShellColors.Green : ShellColors.Red, 16f);
            row.Text(PageBits.Ago(record.at) + " · " + record.outcome, 16f, 35f, 340f, 24f, ShellColors.Muted, 14f);
            (int yes, int no)[] votes = { (record.electors_yes, record.electors_no), (record.princes_yes, record.princes_no), (record.cities_yes, record.cities_no) };
            float cell = (row.W - 370f) / 3f;
            for (int v = 0; v < votes.Length; v++)
            {
                float x = 364f + v * cell;
                row.Icon(Colleges[v].icon, x, 20f);
                row.Text(L(Colleges[v].key), x + 34f, 8f, cell - 90f, 20f, ShellColors.Muted, 13f);
                row.Text($"{votes[v].yes} : {votes[v].no}", x + cell - 70f, 8f, 56f, 20f, ShellColors.Text, 14f, TextAnchor.MiddleRight);
                float total = Mathf.Max(1, votes[v].yes + votes[v].no);
                row.Bar(x + 34f, 38f, cell - 48f, 10f, (votes[v].yes / total, ShellColors.For), (votes[v].no / total, ShellColors.Against));
            }
            row.Hit(0f, 0f, row.W, tall, null, HolyRomanSystem.AgendaText(record.agenda, record.subject), F("diet_record_detail", record.electors_yes, record.electors_no, record.princes_yes, record.princes_no,
                record.cities_yes, record.cities_no, record.outcome));
        }
    }

    private static string Names(List<Kingdom> kingdoms) => kingdoms.Count == 0 ? L("label_none") : string.Join("\n", kingdoms.Select(kingdom => kingdom.GetKingdomName()));

    // 加冕状态：已加冕 / 远征教廷途中 / 当选未加冕
    private (string text, Color32 color) CrownStatus() => PapacySystem.IsCrowned(_empire) || PapacySystem.IsHolySee(_empire) ? (L("diet_crowned"), ShellColors.Green)
        : HolyRomanSystem.RomzugUnderway(_empire) ? (L("diet_romzug"), ShellColors.Cyan) : (L("diet_uncrowned"), ShellColors.Orange);
}
