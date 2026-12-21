using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.GeneralSystems.Decisions;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Shell.Pages;

// 谋划(用户 2026-12-13 "玩家也可以手动谋划""毕竟现在原版小人没有了之后谋划就没有入口了")：
// 默认是「密室」场景(见 .Scene)；「名册」是左栏挑人 → 中间挑一件事 → 右边看天平、点对象、发起；「在办」一页列全国正在办的，可以撤下。
// 一律按人记的数据走(DecisionSystem.AdviseFor / Launch)，没有实体的人也能发起
public sealed partial class SchemePage
{
    private readonly Action _redraw;
    private Kingdom _realm;
    private Empire _empire;
    private bool _running;

    private long _personId = -1L, _identityId = -1L;
    private string _matter;
    private long _aim = -1L;

    // 眼下这人能议的事：过秤要验几十项条件，换人、发起之后才重算
    private List<DecisionSystem.Advice> _advice;
    private long _advisedFor = -1L;
    private double _advisedAt;

    public SchemePage(Action redraw) => _redraw = redraw;

    // 选中一个人(别处点「谋划」进来)；matter 不为空时连事也选好
    public void Pick(PersonView person, string matter = null)
    {
        _personId = person.Id;
        _identityId = person.Identity?.id ?? -1L;
        _matter = matter;
        _aim = -1L;
        _advice = null;
        _running = _folded = false;
        _target = FindTarget;
        _ring = 0;
    }

    // 别的窗口点「谋划」：先记下是谁、什么事，本页下次画时选上
    private static (PersonView person, string matter)? _asked;

    public static void Ask(PersonView person, string matter = null) => _asked = (person, matter);

    public void Reset()
    {
        _personId = _identityId = _aim = -1L;
        _matter = null;
        _advice = null;
        _running = false;
        _target = FindTarget;
        _ring = 0;
        _seat = -1;
        _search = "";
    }

    private PersonView Person => _personId > 0 || _identityId > 0 ? PersonView.Of(_personId, _identityId) : default;

    public static string NameOf(string id) => LM.Has("plot_" + id) ? LM.Get("plot_" + id) : id;

    public static string InfoOf(string id) => LM.Has("plot_" + id + "_info_base") ? LM.Get("plot_" + id + "_info_base") : null;

    public static Sprite IconOf(string id)
    {
        string path = DecisionSystem.Def(id)?.path_icon;
        Sprite sprite = string.IsNullOrEmpty(path) ? null : SpriteTextureLoader.getSprite(path);
        return sprite != null ? sprite : ShellArt.Icon("brush");
    }

    public void Draw(RealmShell shell, Kingdom realm)
    {
        if (_asked.HasValue)
        {
            Pick(_asked.Value.person, _asked.Value.matter);
            _asked = null;
            _seat = -1;
        }
        _realm = realm;
        Empire empire = realm.GetEmpire();
        _empire = empire != null && !empire.isRekt() && empire.CoreKingdom == realm ? empire : null;
        Pane page = shell.OpenPage();
        List<DecisionCase> cases = Cases();
        (string text, bool on, UnityAction action)[] views =
        {
            (LM.Get("scene_chamber"), !_running && !_listed, () => Switch(false)), (LM.Get("scene_roster"), !_running && _listed, () => Switch(false, true)),
            (LM.Get("scheme_running") + " " + cases.Count, _running, () => Switch(true, _listed))
        };
        float top = RealmShell.Head(page, views,
            ("crown", RulerDecrees.Authority(realm).ToString(), ShellColors.Gold, LM.Get("affairs_authority")));
        float height = page.H - top;
        if (_running)
        {
            DrawRunning(page, top, height, cases);
            return;
        }
        List<(PersonView person, string role)> people = People();
        if (!Person.Alive && people.Count > 0) Pick(people[0].person, _matter);
        if (!_listed)
        {
            page.Search(views.Sum(view => Pane.TextWidth(view.text, 15f) + 31f) + 10f, 0f, 170f, _search, LM.Get("faction_search_person"), text =>
            {
                _search = (text ?? "").Trim();
                _seat = 0;
                _redraw();
            });
            DrawChamber(page, top, height, people);
            return;
        }
        DrawPeople(page.Card(0f, top, 232f, height, LM.Get("scheme_who"), "people", people.Count.ToString()), people);
        DrawMatters(page, 240f, top, 430f, height);
        DrawMatter(page, 678f, top, page.W - 678f, height);
    }

    private void Switch(bool running, bool listed = false)
    {
        _running = running;
        _listed = listed;
        _redraw();
    }

    // 本国(帝国算上成员国)在办的
    private List<DecisionCase> Cases()
    {
        var realms = new HashSet<long> { _realm.data.id };
        if (_empire != null)
            foreach (Kingdom member in _empire.kingdoms_list)
                if (member?.data != null) realms.Add(member.data.id);
        return Schemes.All().Where(item => realms.Contains(item.realm)).OrderByDescending(item => item.progress / Mathf.Max(1f, item.effort)).ToList();
    }

    // ───────── 谁 ─────────
    // 能发起谋划的人：君主、储君、权臣、派系首领、统帅、中枢官、成员国之君、城主
    private List<(PersonView person, string role)> People()
    {
        var list = new List<(PersonView, string)>();
        var seen = new HashSet<long>();
        void Add(PersonView person, string role)
        {
            if (person.Alive && list.Count < 90 && seen.Add(person.Id)) list.Add((person, role));
        }
        PersonView picked = Person;
        Add(_realm.RulerPerson(), LM.Get("village_statistics_king"));
        Add(_realm.GetHeirPerson(), LM.Get("empire_heir"));
        if (_empire != null) Add(_empire.GetPowerfulMinisterPerson(), LM.Get("court_lbl_minister"));
        foreach (FixedFaction faction in _empire != null ? CourtSystem.Factions(_empire) : _realm.GetRegime()?.GetPlayerFactions() ?? new List<FixedFaction>())
            Add(faction.GetLeaderPerson(), faction.Name);
        foreach (CorpsData corps in CorpsSystem.Of(_realm)) Add(CorpsSystem.GeneralView(corps), CorpsSystem.Name(corps));
        if (_empire?.data.centerOffice is { } office)
            foreach (long id in (office.CoreOffices ?? new List<long>()).Concat(office.Divisions ?? new List<long>()))
                if (OfficeManager.Offices.TryGetValue(id, out OfficeObject seat) && seat != null) Add(seat.GetHolder(), seat.GetOfficeName(null));
        if (_empire != null)
            foreach (Kingdom member in _empire.kingdoms_list)
                if (member?.data != null && !member.isRekt() && member != _realm) Add(member.RulerPerson(), member.GetKingdomName());
        // 宗室：没有官职的也能谋夺大位
        foreach (PersonView royal in PrinceStruggleSystem.Royals(_realm)) Add(royal, LM.Get("claim_target_identity_royal"));
        foreach (City city in _realm.cities)
            if (city?.data != null && !city.isRekt()) Add(city.LeaderPerson(), city.GetCityName());
        // 从别处点进来、不在这些身份里的人排在最前
        if (picked.Alive && !seen.Contains(picked.Id)) list.Insert(0, (picked, ShellPeople.Rank(picked)));
        return list;
    }

    private void DrawPeople(Pane card, List<(PersonView person, string role)> people)
    {
        const float step = 56f;
        Pane list = card.Scroll(0f, 0f, card.W + 6f, card.H, people.Count * step, "scheme_people");
        for (int i = 0; i < people.Count; i++)
        {
            (PersonView person, string role) = people[i];
            bool on = person.Id == _personId, busy = Schemes.Busy(person);
            Pane row = list.Cell(0f, i * step, list.W, step - 4f, on);
            row.Avatar(person, 4f, 4f, 44f, ShellPeople.Faction(person, _realm.GetEmpire()), () => Select(person), _realm);
            float room = row.W - 60f - (busy ? 30f : 0f);
            row.Text(person.Name, 56f, 4f, room, 22f, on ? ShellColors.Cream : ShellColors.Text);
            row.Text(role, 56f, 26f, room, 20f, ShellColors.Muted, 14f);
            string doing = busy ? NameOf(Schemes.Doing(person)) : null;
            if (busy) row.Icon("brush", row.W - 32f, 12f);
            row.Hit(50f, 0f, row.W - 50f, row.H, () => Select(person), person.Name, doing == null ? role : role + "\n" + LM.Get("scheme_running") + " " + doing);
        }
    }

    private void Select(PersonView person)
    {
        Pick(person);
        Pane.ForgetScroll("scheme_matters");
        _redraw();
    }

    // ───────── 什么事 ─────────
    private List<DecisionSystem.Advice> Advice()
    {
        double now = World.world.getCurWorldTime();
        if (_advice != null && _advisedFor == _personId && Math.Abs(now - _advisedAt) < 5d) return _advice;
        _advice = DecisionSystem.AdviseFor(Person);
        _advisedFor = _personId;
        _advisedAt = now;
        return _advice;
    }

    private void DrawMatters(Pane page, float x, float y, float width, float height)
    {
        PersonView person = Person;
        // 要点城的大政每座城一条，这里合成一件，城在右边点
        List<DecisionSystem.Advice> matters = !person.Alive ? new List<DecisionSystem.Advice>()
            : Advice().GroupBy(advice => advice.id).Select(group => group.First())
                .OrderBy(advice => advice.blocked != null).ThenByDescending(advice => advice.ratio).ToList();
        int open = matters.Count(advice => advice.blocked == null);
        Pane card = page.Card(x, y, width, height, LM.Get("scheme_what"), "brush", $"{open} / {matters.Count}");
        if (matters.Count == 0)
        {
            card.Text(LM.Get("decision_scale_none_fit"), 0f, 0f, card.W, card.H, ShellColors.Muted, 16f, TextAnchor.MiddleCenter);
            return;
        }
        if (_matter == null || matters.All(advice => advice.id != _matter)) _matter = matters[0].id;
        const int columns = 4;
        const float step = 98f;
        Pane list = card.Scroll(0f, 0f, card.W + 6f, card.H, Mathf.Ceil(matters.Count / (float)columns) * step, "scheme_matters");
        float cell = (list.W - 6f * (columns - 1)) / columns;
        for (int i = 0; i < matters.Count; i++)
        {
            DecisionSystem.Advice advice = matters[i];
            bool on = advice.id == _matter, blocked = advice.blocked != null;
            Pane tile = list.Cell(i % columns * (cell + 6f), i / columns * step, cell, step - 6f, on);
            tile.Picture(IconOf(advice.id), (cell - 36f) / 2f, 6f, 36f, 36f, dim: blocked);
            tile.Text(NameOf(advice.id), 3f, 43f, cell - 6f, 22f, blocked ? ShellColors.Locked : on ? ShellColors.Cream : ShellColors.Text, 14f,
                TextAnchor.MiddleCenter);
            tile.Text(blocked ? LM.Get(advice.blocked) : advice.ratio.ToString("0.00"), 3f, 65f, cell - 6f, 20f,
                blocked ? ShellColors.Locked : advice.ratio >= DecisionScale.Threshold ? ShellColors.Green : ShellColors.Orange, 14f, TextAnchor.MiddleCenter);
            tile.Hit(0f, 0f, cell, tile.H, () =>
            {
                _matter = advice.id;
                _aim = -1L;
                _redraw();
            }, NameOf(advice.id), InfoOf(advice.id));
        }
    }

    // ───────── 怎么办 ─────────
    private void DrawMatter(Pane page, float x, float y, float width, float height)
    {
        PersonView person = Person;
        List<DecisionSystem.Advice> same = person.Alive ? Advice().Where(advice => advice.id == _matter).ToList() : new List<DecisionSystem.Advice>();
        DecisionSystem.Advice matter = same.FirstOrDefault();
        if (matter == null)
        {
            page.Card(x, y, width, height);
            return;
        }
        Pane card = page.Card(x, y, width, height, NameOf(matter.id), "sentencing",
            matter.cost > 0 ? string.Format(LM.Get("decision_scale_cost"), matter.cost) : null, on: true);
        card.Avatar(person, 0f, 2f, 64f, null, () => ShellPeople.Open(person));
        card.Picture(IconOf(matter.id), card.W - 62f, 4f, 56f, 56f, dim: matter.blocked != null);
        card.Text(person.Name, 72f, 8f, card.W - 140f, 24f);
        card.Text(ShellPeople.Rank(person), 72f, 34f, card.W - 140f, 20f, ShellColors.Muted, 14f);
        card.Hit(72f, 0f, card.W - 72f, 64f, null, NameOf(matter.id), InfoOf(matter.id));

        // 天平：推力往右、阻力往左，各砝码一条
        List<ScaleWeight> weights = (matter.weights ?? new List<ScaleWeight>()).OrderByDescending(weight => weight.push)
            .ThenByDescending(weight => weight.factor).Take(9).ToList();
        float at = 74f;
        bool enough = matter.ratio >= DecisionScale.Threshold;
        card.Text(LM.Get("decision_scale_push"), 0f, at, 80f, 24f, ShellColors.Green, 14f);
        card.Text(matter.ratio.ToString("0.00"), 0f, at, card.W, 24f, enough ? ShellColors.Green : ShellColors.Orange, 20f, TextAnchor.MiddleCenter);
        card.Text(LM.Get("decision_scale_pull"), card.W - 80f, at, 80f, 24f, ShellColors.Red, 14f, TextAnchor.MiddleRight);
        at += 26f;
        float share = matter.ratio <= 0f ? 0f : matter.ratio / (1f + matter.ratio);
        card.Bar(0f, at, card.W, 12f, (share, ShellColors.For), (1f - share, ShellColors.Against));
        at += 20f;
        foreach (ScaleWeight weight in weights)
        {
            card.Text(LM.Get(weight.key), 0f, at, 130f, 22f, ShellColors.Text, 14f);
            card.Bar(134f, at + 7f, card.W - 190f, 8f,
                (Mathf.Clamp01((weight.factor - 1f) / 1.5f), weight.push ? ShellColors.For : ShellColors.Against));
            card.Text("×" + weight.factor.ToString("0.00"), card.W - 54f, at, 54f, 22f, weight.push ? ShellColors.Green : ShellColors.Red, 14f,
                TextAnchor.MiddleRight);
            at += 22f;
        }
        at += 6f;

        // 对象：大政点城、外交与开战点国
        var aims = new List<(long id, string name, Kingdom flag)>();
        bool people = matter.person;
        foreach (DecisionSystem.Advice advice in same)
            if (advice.targetName != null) aims.Add((advice.target, advice.targetName, null));
        if (aims.Count == 0 && matter.blocked == null)
            aims.AddRange(DecisionSystem.AimsOf(person, matter.id).Select(kingdom => (kingdom.data.id, kingdom.GetKingdomName(), kingdom)));
        if (aims.Count > 0)
        {
            if (aims.All(aim => aim.id != _aim)) _aim = aims[0].id;
            card.Text(LM.Get("scheme_aim"), 0f, at, 120f, 24f, ShellColors.Gold);
            card.Text(aims.Count.ToString(), card.W - 60f, at, 60f, 24f, ShellColors.Muted, 14f, TextAnchor.MiddleRight);
            at += 26f;
            float room = Mathf.Max(40f, card.H - 44f - at);
            const float step = 38f;
            Pane list = card.Scroll(0f, at, card.W + 6f, room, Mathf.Ceil(aims.Count / 2f) * step, "scheme_aims" + matter.id);
            float half = (list.W - 6f) / 2f;
            for (int i = 0; i < aims.Count; i++)
            {
                (long id, string name, Kingdom flag) = aims[i];
                Pane cell = list.Cell(i % 2 * (half + 6f), i / 2 * step, half, step - 4f, id == _aim);
                if (flag != null) cell.Flag(flag, 4f, 6f, 30f);
                else cell.Icon(people ? "people" : "city", 4f, 3f);
                cell.Text(name, 38f, 0f, half - 42f, cell.H, id == _aim ? ShellColors.Cream : ShellColors.Text, 14f);
                cell.Hit(0f, 0f, half, cell.H, () =>
                {
                    _aim = id;
                    _redraw();
                }, name);
            }
        }
        else _aim = -1L;

        bool busy = Schemes.Busy(person);
        string why = busy ? "decision_fail_busy" : matter.blocked;
        card.Button(why == null ? LM.Get("decision_scale_launch") : busy ? LM.Get("scheme_busy") : LM.Get(why), 0f, card.H - 36f, card.W, 36f, Launch,
            enabled: why == null, title: why == null ? null : LM.Get(why), size: 18f);
    }

    private void Launch()
    {
        PersonView person = Person;
        string failed = person.Alive ? DecisionSystem.Launch(person, _matter, _aim) : "decision_outcome_unfit";
        WorldTip.showNow(failed != null ? LM.Get(failed) : string.Format(LM.Get("scheme_started"), person.Name, NameOf(_matter)), false, "top", 2.5f);
        _advice = null;
        if (failed == null) _running = true;
        _redraw();
    }

    // ───────── 在办 ─────────
    private void DrawRunning(Pane page, float top, float height, List<DecisionCase> cases)
    {
        Pane card = page.Card(0f, top, page.W, height, LM.Get("scheme_running"), "brush", cases.Count.ToString());
        if (cases.Count == 0)
        {
            card.Text(LM.Get("decision_scale_running_none"), 0f, 0f, card.W, card.H, ShellColors.Muted, 16f, TextAnchor.MiddleCenter);
            return;
        }
        const int columns = 3;
        const float step = 138f;
        Pane list = card.Scroll(0f, 0f, card.W + 6f, card.H, Mathf.Ceil(cases.Count / (float)columns) * step, "scheme_running");
        float width = (list.W - 8f * (columns - 1)) / columns;
        for (int i = 0; i < cases.Count; i++) DrawCase(list, i % columns * (width + 8f), i / columns * step, width, step - 8f, cases[i]);
    }

    private void DrawCase(Pane parent, float x, float y, float width, float height, DecisionCase item)
    {
        PersonView initiator = Schemes.Initiator(item);
        Kingdom realm = Schemes.Realm(item);
        Pane cell = parent.Cell(x, y, width, height);
        cell.Avatar(initiator, 8f, 8f, 56f, ShellPeople.Faction(initiator, _realm.GetEmpire()), () => ShellPeople.Open(initiator), realm);
        cell.Picture(IconOf(item.def), width - 40f, 8f, 32f, 32f);
        cell.Text(NameOf(item.def), 72f, 8f, width - 116f, 22f, ShellColors.Gold);
        cell.Text(initiator.Alive ? initiator.Name : LM.Get("label_none"), 72f, 30f, width - 116f, 20f, ShellColors.Text, 14f);

        // 对着谁
        Kingdom against = Schemes.TargetKingdom(item);
        City city = Schemes.TargetCity(item);
        PersonView target = Schemes.TargetPerson(item);
        string aim = target.Alive ? target.Name : city?.data != null ? city.GetCityName() : against?.GetKingdomName();
        if (aim != null) cell.Text("→ " + aim, 72f, 50f, width - 116f, 20f, ShellColors.Orange, 14f);
        else if (realm != null) cell.Text(realm.GetKingdomName(), 72f, 50f, width - 116f, 20f, ShellColors.Muted, 14f);

        float done = item.progress / Mathf.Max(1f, item.effort), pace = DecisionSystem.PaceOf(item);
        cell.Bar(8f, 76f, width - 16f, 10f, (done, ShellColors.For));
        int months = pace > 0f ? Mathf.CeilToInt((item.effort - item.progress) / pace) : 0;
        cell.Text(string.Format(LM.Get("scheme_months_left"), months), 8f, 92f, width - 90f, 28f, ShellColors.Muted, 14f);
        string label = Schemes.LabelOf(item);
        cell.Hit(72f, 8f, width - 80f, 80f, null, NameOf(item.def), string.Join("\n", new[]
        {
            label, string.Format(LM.Get("decision_scale_progress"), item.progress, item.effort, pace,
                (int)((World.world.getCurWorldTime() - item.started) / HelperFunc.WorldPace.MonthSeconds), DecisionSystem.LapseMonthsOf(item))
        }.Where(line => !string.IsNullOrEmpty(line))));
        long id = item.id;
        cell.Button(LM.Get("scheme_cancel"), width - 76f, 92f, 68f, 28f, () =>
        {
            DecisionCase live = Schemes.Get(id);
            if (live != null) DecisionSystem.Cancel(live);
            _advice = null;
            _redraw();
        }, quiet: true, size: 14f);
    }
}
