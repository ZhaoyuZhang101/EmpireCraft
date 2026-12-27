using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GameLibrary;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Shell;
using EmpireCraft.Scripts.UI.Shell.Pages;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Windows;

// 任命官员(参考稿 c08)：左栏是这个官位与现任，下面按合适 / 本派 / 同族 / 白身 / 虚拟挑；页首搜人与全部 / 在官 / 待选；
// 一排权能点哪项就按哪项排；候选一人一行(派、四项权能、合适条)，点了右边出详情，「任命」在最底下。
// 不搜的时候只列贡士、进士，搜了放宽到全国能出任的人(见 Collect)；后宫官位列后妃与适龄未婚的。默认页是「登阶」场景(见 .Scene)，这里的名册是第二种看法
public partial class ChangeUnitWindow : ShellWindow<ChangeUnitWindow>, IShellRealm
{
    private enum Group { Fit, Party, Kin, Plain, Virtual }
    private enum State { All, Serving, Waiting }

    private const int PowerColumns = 4, PerPage = 7;
    // 纯净地图下没有实体的候选至多列几人(候补的举人、前任官员可能成千，排序要逐人算权能)
    private const int DataShown = 120;
    private const float ListW = 706f, NameW = 214f, PartyW = 40f, PowerW = 74f;

    private Empire _empire;
    private OfficeObject _office;
    private Kingdom _realm;
    private Group _group = Group.Fit;
    private State _state = State.All;
    private OfficerPowerType _power = OfficerPowerType.审核;
    private string _search = "";
    private int _page;
    private bool _listed;
    // 名单要逐人核资格、算权能：打开、换了搜索或排序才重取
    private List<PersonView> _candidates = new();
    private Dictionary<long, int> _scores = new();
    private PersonView _picked;

    public Kingdom ShellRealm => _realm;

    protected override void OnOpen()
    {
        _office = ConfigData.CURRENT_SELECTED_OFFICE;
        Empire empire = EmpireCraftMetaTypeLibrary.selected_empire;
        // 官署挂在哪一国就按哪一国的帝国算，没挂的按选中的帝国
        Kingdom home = _office?.meta_object as Kingdom ?? (_office?.meta_object as City)?.kingdom;
        Empire owner = home?.data != null && !home.isRekt() ? home.GetEmpire() : null;
        _empire = owner?.data != null && !owner.isRekt() ? owner : home == null && empire?.data != null && !empire.isRekt() ? empire : null;
        _realm = _empire?.CoreKingdom ?? home;
        _group = Group.Fit;
        _state = State.All;
        _search = "";
        _page = 0;
        _picked = default;
        Collect();
    }

    // ───────── 名单 ─────────
    // 中枢的官位连称藩的子天下之国一起列(见 GuestOfficials)
    private IEnumerable<Kingdom> Realms() => _empire != null ? _empire.kingdoms_list.Where(kingdom => kingdom?.data != null && !kingdom.isRekt())
            .Concat(GuestOfficials.Sources(_office))
        : _realm?.data != null && !_realm.isRekt() ? new[] { _realm } : Enumerable.Empty<Kingdom>();

    private void Collect()
    {
        var found = new List<PersonView>();
        if (_office.IsHarem())
            // 后宫列后妃与适龄未婚的，不看科名
            found.AddRange(OfficeSelector.HaremCandidates(_office, _empire, DataShown, person => _search.Length == 0 || person.Name.NameHas(_search) ||
                (person.Identity?._specificClan?.GetDisplayName()).NameHas(_search) || (person.City?.GetCityName()).NameHas(_search) ||
                int.TryParse(_search, out int most) && most >= person.Age));
        else if (_office != null)
        {
            foreach (Kingdom kingdom in Realms())
                foreach (Actor actor in kingdom.units)
                {
                    if (actor?.data == null || actor.isRekt() || !CanServe(actor) || !actor.isUnitFitToRule() || KingdomRulerChecks.IsRulerPerson(actor)) continue;
                    if (_search.Length == 0 ? actor.hasTrait("jingshi") || actor.hasTrait("gongshi") : Matches(actor, _search)) found.Add(PersonView.Of(actor));
                }
            found.AddRange(DataCandidates());
        }
        _candidates = found.Where(person => person.Exists).GroupBy(person => person.Id).Select(group => group.First()).ToList();
        Score();
    }

    // 民间选秀(后宫官位)：选出来的列进名单，翻到第一位那页
    private string MusterBlocker => MaidenSelection.Blocker(OfficeSelector.Sovereign(_office));

    private void Muster()
    {
        List<PersonView> called = MaidenSelection.Muster(OfficeSelector.Sovereign(_office));
        PeopleKit.MusterTold(called.Count);
        if (called.Count == 0) return;
        _group = Group.Fit;
        _state = State.All;
        _search = "";
        Collect();
        int at = _candidates.FindIndex(person => called.Any(one => one.Id == person.Id));
        if (at >= 0)
        {
            _picked = _candidates[at];
            _page = at / PerPage;
        }
        Refresh();
    }

    private void Score()
    {
        _scores = _candidates.ToDictionary(person => person.Id, person => Power(person, _power));
        _candidates = _candidates.OrderByDescending(person => _scores[person.Id]).ToList();
    }

    // 没有帝国时「审核」没有朝中主导派系可比，按才智算
    private int Power(PersonView person, OfficerPowerType power)
    {
        if (_empire == null && power == OfficerPowerType.审核) return person.Stat("intelligence");
        return OfficePeople.CalcPower(person, power, _empire).addition.TryGetValue(power, out int value) ? value : 0;
    }

    private bool Allowed(PersonView person) => _office.IsHarem() ? OfficeSelector.MayEnterHarem(_office, person)
        : person.Body != null ? CanServe(person.Body) : _office.Accepts(person);

    private bool CanServe(Actor actor) => actor.CanServeOffice(_empire?.CoreKingdom ?? _realm ?? actor.kingdom);

    // 按名字、岁数、品级勋爵、科名、所在国与城搜(写法沿用旧窗口)
    private static bool Matches(Actor actor, string content)
    {
        string culture = ConfigData.speciesCulturePair.TryGetValue(actor.asset.id, out string pair) ? pair : "Western";
        var texts = new List<string> { actor.getName(), actor.kingdom?.GetKingdomFullName(), actor.city?.GetCityName(), actor.isOfficer() ? "officer" + LM.Get("actor_officer") : "" };
        OfficeIdentity identity = actor.GetIdentity();
        if (identity != null)
        {
            string merit = string.Join("_", culture, "meritlevel", identity.peerageType.ToString(), identity.meritLevel);
            string honorary = string.Join("_", culture, "honoraryofficial", identity.peerageType.ToString(), identity.honoraryOfficial);
            string level = string.Join("_", culture, identity.officialLevel.ToString());
            texts.Add(merit + LM.Get(merit));
            texts.Add(honorary + LM.Get(honorary) + OfficialRankSystem.SearchText(actor));
            texts.Add(level + LM.Get(level));
        }
        texts.AddRange(Exams.Where(actor.hasTrait).Select(trait => "trait_" + trait + LM.Get("trait_" + trait)));
        string peerage = string.Join("_", culture, actor.GetPeeragesLevel().ToString());
        texts.Add(peerage + TranslateHelper.PeerageName(peerage));
        int age = actor.getAge();
        return texts.Any(text => !string.IsNullOrEmpty(text) && text.Contains(content)) || int.TryParse(content, out int most) && most >= age;
    }

    private static readonly string[] Exams = { "jingshi", "gongshi", "juren" };

    // 没有实体的候选(纯净地图，见 OfficeCandidateRoster.DataPeople)：在世、成年、能出任这个官位、不在任的
    private List<PersonView> DataCandidates()
    {
        var result = new List<PersonView>();
        if (!PureMapMode.Enabled) return result;
        foreach (PersonView person in OfficeCandidateRoster.DataPeople(Realms().ToList()))
        {
            if (result.Count >= DataShown) break;
            if (person.InOffice || !_office.Accepts(person)) continue;
            if (_search.Length == 0)
            {
                if (!person.HasTrait("jingshi") && !person.HasTrait("gongshi")) continue;
            }
            else
            {
                string exam = string.Join("/", Exams.Where(person.HasTrait).Select(trait => LM.Get("trait_" + trait)));
                if (!(person.Name.NameHas(_search) || exam.Contains(_search) || (person.Kingdom?.GetKingdomFullName()).NameHas(_search) ||
                      int.TryParse(_search, out int most) && most >= person.Age)) continue;
            }
            result.Add(person);
        }
        return result;
    }

    // ───────── 分类 ─────────
    private FixedFaction RulingFaction => _realm?.GetRegime()?.GetDominateFaction();

    private bool Fits(PersonView person, Group group)
    {
        switch (group)
        {
            case Group.Party:
                FixedFaction ruling = RulingFaction;
                return ruling != null && ShellPeople.Faction(person, _empire) == ruling;
            case Group.Kin:
                SpecificClan house = _realm == null ? null : _realm.RulerPerson().Identity?._specificClan;
                return house != null && person.Identity?._specificClan == house;
            case Group.Plain: return !person.OnOffice && string.IsNullOrEmpty(ShellPeople.Rank(person));
            case Group.Virtual: return person.Virtual;
            default: return true;
        }
    }

    private void Set(global::System.Action change)
    {
        change();
        _page = 0;
        Refresh();
    }

    protected override void DrawRail()
    {
        if (_office == null) return;
        PersonView holder = _office.GetHolder();
        RailNavItem Nav(string icon, string key, Group group) => new()
        {
            Id = group.ToString(), Icon = ShellArt.Icon(icon), Label = LM.Get(key), Count = _candidates.Count(person => Fits(person, group)).ToString(),
            Open = () => Set(() => _group = group)
        };
        var foot = new List<(Sprite, string, UnityAction, string)>();
        if (_realm?.data != null)
            foot.Add((KingdomFlagSystem.FlagPicture(_realm) ?? KingdomFlagSystem.BadgePicture(_realm), _realm.GetKingdomName(), () => KingdomOverviewWindow.Open(_realm), _realm.GetKingdomFullName()));
        Shell.DrawRail(new RealmShell.RailHead
        {
            Centered = true, Portrait = true, Person = holder, Faction = ShellPeople.Faction(holder, _empire), Nation = ShellArt.Nation(_realm),
            Name = _office.GetName(), Line = holder.Alive ? holder.Name : LM.Get("office_vacant"), Vacant = !holder.Alive, Title = _office.GetName(),
            Facts = string.Format(LM.Get("office_history_count"), _office.history_officers?.Count ?? 0), Open = holder.Alive ? () => ShellPeople.Open(holder) : null, Foot = foot
        }, _group.ToString(), new List<RailNavItem>
        {
            Nav("staff", "clanw_pick_fit", Group.Fit), Nav("party_affairs", "clanw_pick_party", Group.Party), Nav("gentry", "clanw_pick_kin", Group.Kin),
            Nav("houses", "clanw_pick_plain", Group.Plain), Nav("people", "clanw_pick_virtual", Group.Virtual)
        });
    }

    // ───────── 右页 ─────────
    protected override void DrawPage(Pane page)
    {
        if (_office == null)
        {
            page.Card(0f, 0f, page.W, page.H).Empty("hu", LM.Get("office_vacant"));
            return;
        }
        List<PersonView> shown = _candidates.Where(person => person.Alive && Fits(person, _group) &&
            (_state == State.All || person.OnOffice == (_state == State.Serving))).ToList();
        int pages = Mathf.Max(1, Mathf.CeilToInt(shown.Count / (float)PerPage));
        _page = Mathf.Clamp(_page, 0, pages - 1);

        if (!_listed)
        {
            DrawAscent(page, shown, pages);
            return;
        }
        float left = Views(page);
        page.Search(left, 0f, 150f, _search, LM.Get("input_name_for_unit"), text =>
        {
            _search = text;
            _page = 0;
            Collect();
            this.Later(Refresh);
        });
        float chips = page.Chips(left + 158f, 0f, (LM.Get("clan_members_all"), _state == State.All, () => Set(() => _state = State.All)),
            (LM.Get("clanw_pick_serving"), _state == State.Serving, () => Set(() => _state = State.Serving)),
            (LM.Get("clanw_pick_waiting"), _state == State.Waiting, () => Set(() => _state = State.Waiting)));
        if (_office.IsHarem()) page.MusterIcon(left + 158f + chips + 8f, 0f, MusterBlocker, Muster);
        float pager = page.Pager(page.W, 0f, _page, pages, target =>
        {
            _page = target;
            Refresh();
        });
        page.Text(string.Format(LM.Get("talent_chip_count"), shown.Count), page.W - pager - 132f, 0f, 120f, 30f, ShellColors.Gold, 15f, TextAnchor.MiddleRight);

        // 按哪项权能排：本官所司的字亮一些
        List<OfficerPowerType> owned = _office.powers?.Distinct().ToList() ?? new List<OfficerPowerType>(), all = OfficeManager.AllPower.ToList();
        float chip = (page.W - 4f * (all.Count - 1)) / all.Count;
        for (int i = 0; i < all.Count; i++)
        {
            OfficerPowerType power = all[i];
            Pane cell = page.Sub(i * (chip + 4f), 38f, chip, 30f, "Power").Style(power == _power ? ShellStyle.ChipOn : ShellStyle.Chip);
            cell.Text(power.ToString(), 2f, 0f, chip - 4f, 30f, power == _power ? ShellColors.TabOn : owned.Contains(power) ? ShellColors.Gold : ShellColors.Muted, 14f,
                TextAnchor.MiddleCenter);
            cell.Hit(0f, 0f, chip, 30f, () => SortBy(power), power.ToString(), owned.Contains(power) ? LM.Get("clanw_pick_owned") : null);
        }

        const float top = 76f;
        Pane card = page.Card(0f, top, ListW, page.H - top);
        Pane aside = page.Card(ListW + 8f, top, page.W - ListW - 8f, page.H - top, null, (Sprite)null, null, true);
        if (shown.Count == 0)
        {
            card.Empty("hu", LM.Get("clanw_pick_none"));
            if (_office.IsHarem()) card.MusterButton(card.W / 2f, card.H / 2f + 54f, MusterBlocker, Muster);
            aside.Empty("people", LM.Get("label_none"));
            return;
        }
        if (!_picked.Exists || shown.All(person => person.Id != _picked.Id)) _picked = shown[_page * PerPage];

        // 列：正在排的那项打头，然后是本官所司，再拿常用的补满四列
        List<OfficerPowerType> columns = new[] { _power }.Concat(owned).Concat(new[]
            { OfficerPowerType.审核, OfficerPowerType.财政, OfficerPowerType.人事, OfficerPowerType.军事, OfficerPowerType.执行 }).Distinct().Take(PowerColumns).ToList();
        const float head = 34f, partyX = NameW, powerX = NameW + PartyW + 8f;
        float fitX = powerX + PowerColumns * PowerW + 8f, fitW = card.W - fitX;
        for (int i = 0; i < columns.Count; i++)
        {
            OfficerPowerType power = columns[i];
            card.Icon(CourtPage.PowerIcon(power), powerX + i * PowerW + (PowerW - 28f) / 2f, 0f, 28f, power != _power);
            card.Hit(powerX + i * PowerW, 0f, PowerW, 30f, () => SortBy(power), power.ToString(), LM.Get("clan_members_sort"));
        }
        card.Text(_power.ToString(), fitX, 0f, fitW, 28f, ShellColors.Gold, 14f);
        card.Fill(0f, head - 4f, card.W, 2f, ShellColors.Rule);
        int best = Mathf.Max(1, shown.Max(person => Mathf.Abs(ScoreOf(person))));
        float step = (card.H - head) / PerPage;
        int index = 0;
        foreach (PersonView person in shown.Skip(_page * PerPage).Take(PerPage))
        {
            DrawCandidate(card, head + index * step, step - 6f, person, columns, partyX, powerX, fitX, fitW, best);
            index++;
        }
        DrawPicked(aside, _picked, owned.Count > 0 ? owned : columns);
    }

    private int ScoreOf(PersonView person) => _scores.TryGetValue(person.Id, out int score) ? score : 0;

    private void SortBy(OfficerPowerType power)
    {
        _power = power;
        _page = 0;
        Score();
        Refresh();
    }

    private static Color32 Tone(int value) => value > 0 ? ShellColors.Green : value < 0 ? ShellColors.Red : ShellColors.Muted;

    private static string PostOf(PersonView person) => person.CurrentOffice?.GetName() is { Length: > 0 } name ? name : LM.Get("clanw_pick_waiting");

    private void DrawCandidate(Pane card, float y, float height, PersonView person, List<OfficerPowerType> columns, float partyX, float powerX, float fitX, float fitW, int best)
    {
        FixedFaction faction = ShellPeople.Faction(person, _empire);
        Pane row = card.Cell(0f, y, card.W, height, person.Id == _picked.Id);
        void Pick()
        {
            _picked = person;
            Refresh();
        }
        float size = Mathf.Min(60f, height - 12f);
        row.Hit(0f, 0f, card.W, height, Pick, person.Name, PostOf(person) + "\n" + string.Format(LM.Get("realm_age"), person.Age));
        row.Avatar(person, 6f, (height - size) / 2f, size, action: Pick);
        row.Text(person.Name, size + 16f, height / 2f - 24f, partyX - size - 20f, 24f, ShellColors.Text, 17f);
        row.Text(PostOf(person), size + 16f, height / 2f + 2f, partyX - size - 20f, 20f, person.OnOffice ? ShellColors.Gold : ShellColors.Muted, 14f);
        if (faction != null)
        {
            row.Picture(ShellArt.Emblem(faction, _realm), partyX + 2f, (height - 34f) / 2f, 34f, 34f);
            row.Hit(partyX, (height - 36f) / 2f, 38f, 36f, Pick, faction.Name);
        }
        for (int i = 0; i < columns.Count; i++)
        {
            int value = Power(person, columns[i]);
            row.Text(value.ToString(), powerX + i * PowerW, 0f, PowerW, height, Tone(value), 17f, TextAnchor.MiddleCenter);
        }
        int score = ScoreOf(person);
        row.Bar(fitX, (height - 10f) / 2f, fitW - 12f, 10f, (Mathf.Clamp01(Mathf.Abs(score) / (float)best), Tone(score)));
    }

    private void DrawPicked(Pane card, PersonView person, List<OfficerPowerType> powers)
    {
        card.Avatar(person, (card.W - 96f) / 2f, 2f, 96f, ShellPeople.Faction(person, _empire));
        float at = 102f;
        void Line(string text, float size, Color32 color)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            card.Text(text, 0f, at, card.W, size + 8f, color, size, TextAnchor.MiddleCenter);
            at += size + 8f;
        }
        Line(person.Name, 20f, ShellColors.Text);
        Line(PostOf(person), 15f, person.OnOffice ? ShellColors.Gold : ShellColors.Muted);
        Line(ShellPeople.Rank(person), 14f, ShellColors.Text);
        Line(ShellPeople.PeerageBeside(PostOf(person), person), 14f, ShellColors.Purple);
        at += 4f;
        SpecificClan clan = person.Identity?._specificClan;
        FixedFaction faction = ShellPeople.Faction(person, _empire);
        const float foot = 112f;
        float room = card.H - foot;
        card.Line(0f, at, card.W, "calendar", string.Format(LM.Get("realm_age"), person.Age), person.City?.GetCityName() ?? "", ShellColors.Muted);
        at += 30f;
        if (clan != null)
        {
            card.Line(0f, at, card.W, "gentry", clan.GetDisplayName(), "", ShellColors.Cyan, "", () => SpecificClanWindow.ShowClan(clan));
            at += 30f;
        }
        if (faction != null)
        {
            card.Line(0f, at, card.W, ShellArt.Emblem(faction, _realm), faction.Name, "", ShellColors.Text);
            at += 30f;
        }
        card.Fill(0f, at + 2f, card.W, 2f, ShellColors.Rule);
        at += 10f;
        // 这个官位所司的几项，此人各有多少
        int best = Mathf.Max(1, powers.Max(power => Mathf.Abs(Power(person, power))));
        foreach (OfficerPowerType power in powers)
        {
            if (at + 30f > room) break;
            int value = Power(person, power);
            card.Meter(0f, at, card.W, CourtPage.PowerIcon(power), power.ToString(), Mathf.Abs(value) / (float)best, Tone(value), value.ToString());
            at += 30f;
        }

        bool allowed = Allowed(person);
        card.Button(LM.Get("clanw_pick_appoint"), 0f, card.H - 108f, card.W, 36f, () => Appoint(person), enabled: allowed, title: _office.GetName(), body: person.Name, size: 18f);
        card.Button(LM.Get("court_page_view"), 0f, card.H - 66f, card.W, 30f, () => ShellPeople.Open(person), quiet: true, size: 15f);
        card.Button(LM.Get("scheme_page"), 0f, card.H - 30f, card.W, 30f, () => PeopleKit.Scheme(person), quiet: true, enabled: PeopleKit.CanScheme(person), size: 15f);
    }

    // 任命：有实体的走 SetActor，没有实体的走 SetPerson，办完回到来处
    private void Appoint(PersonView person)
    {
        if (_office == null) return;
        // 后宫：先立后、纳妃，再给位号
        if (_office.IsHarem() && !OfficeSelector.EnterHarem(_office, person)) return;
        if (person.Body != null)
        {
            if (person.Body.isRekt() || !CanServe(person.Body)) return;
            _office.SetActor(person.Body);
        }
        else
        {
            if (!_office.Accepts(person)) return;
            _office.SetPerson(person);
        }
        ScrollWindow.getCurrentWindow().clickBack();
    }
}
