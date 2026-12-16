using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.GeneralSystems.Decisions;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Shell.Pages;

// 谋划·密室(参考稿 f01)：墙上挂着天下图，点哪一国，能对它办的事就绕着它摆一圈(点本国是国内的事)；案前坐着出得了面的人。
// 右边是谋主与选中那件事的成算、砝码、发起
public sealed partial class SchemePage
{
    private const int RingSize = 8, SeatCount = 7;
    // 还没定看哪一国：照选好的事找
    private const long FindTarget = -2L;

    private bool _listed;
    private long _target = FindTarget;
    private int _ring, _seat = -1;
    private bool _folded;
    private string _search = "";

    // 各件事能对哪几国办：跟着 _advice 一起重算
    private readonly Dictionary<string, List<Kingdom>> _aims = new();
    private List<DecisionSystem.Advice> _aimedFor;

    private List<Kingdom> AimsFor(DecisionSystem.Advice advice)
    {
        List<DecisionSystem.Advice> now = Advice();
        if (_aimedFor != now)
        {
            _aims.Clear();
            _aimedFor = now;
        }
        if (_aims.TryGetValue(advice.id, out List<Kingdom> known)) return known;
        return _aims[advice.id] = advice.blocked != null ? new List<Kingdom>() : DecisionSystem.AimsOf(Person, advice.id);
    }

    private void DrawChamber(Pane page, float top, float height, List<(PersonView person, string role)> people)
    {
        PersonView person = Person;
        List<DecisionSystem.Advice> all = !person.Alive ? new List<DecisionSystem.Advice>() : Advice().GroupBy(advice => advice.id).Select(group => group.First())
            .OrderBy(advice => advice.blocked != null).ThenByDescending(advice => advice.ratio).ToList();
        if (_target == FindTarget)
        {
            DecisionSystem.Advice asked = all.FirstOrDefault(advice => advice.id == _matter);
            Kingdom first = asked == null ? null : AimsFor(asked).FirstOrDefault();
            _target = first?.data?.id ?? _realm.data.id;
        }
        Kingdom target = _target == _realm.data.id ? _realm : World.world.kingdoms.get(_target);
        if (target?.data == null || target.isRekt()) target = _realm;
        _target = target.data.id;
        bool home = target == _realm;
        // 有对象国的事归到那一国，其余是国内的事
        List<DecisionSystem.Advice> matters = all.Where(advice => home ? AimsFor(advice).Count == 0 || AimsFor(advice).Contains(_realm) : AimsFor(advice).Contains(target)).ToList();
        if (matters.All(advice => advice.id != _matter)) _matter = matters.FirstOrDefault()?.id;
        if (!home) _aim = _target;

        Pane stage = Chamber(height).Place(page, 0f, top, SceneParts.StageWidth, height);
        var counts = new Dictionary<Kingdom, int>();
        foreach (DecisionSystem.Advice advice in all)
            foreach (Kingdom aim in AimsFor(advice)) counts[aim] = counts.TryGetValue(aim, out int before) ? before + 1 : 1;
        ShellMap.Realms(stage, 64f, 60f, 524f, 424f, "scheme:" + _realm.data.id, new HashSet<Kingdom> { _realm, target }, target.GetKingdomName(),
            kingdom => kingdom.GetKingdomName() + (counts.TryGetValue(kingdom, out int count) ? $" · {LM.Get("scheme_page")} {count}" : ""), Aim);
        DrawRing(stage, target, matters);
        DrawSeats(stage, people);
        DrawPlan(page, top, height, person, target, home);
    }

    private void Aim(Kingdom kingdom)
    {
        if (kingdom?.data == null) return;
        // 再点同一国：收起、摊开那一圈
        _folded = kingdom.data.id == _target && !_folded;
        _target = kingdom.data.id;
        _aim = -1L;
        _ring = 0;
        _redraw();
    }

    // 绕着选中的国摆一圈事
    private void DrawRing(Pane stage, Kingdom target, List<DecisionSystem.Advice> matters)
    {
        const float x = 330f, y = 268f, spreadX = 164f, spreadY = 130f, size = 74f;
        int pages = Mathf.Max(1, (matters.Count + RingSize - 1) / RingSize);
        _ring = Mathf.Clamp(_ring, 0, pages - 1);
        List<DecisionSystem.Advice> here = _folded ? new List<DecisionSystem.Advice>() : matters.Skip(_ring * RingSize).Take(RingSize).ToList();
        Vector2 Spot(int index)
        {
            float angle = index * 2f * Mathf.PI / Mathf.Max(3, here.Count);
            return new Vector2(x + Mathf.Sin(angle) * spreadX, y - Mathf.Cos(angle) * spreadY);
        }
        var lines = new SceneCanvas(stage.W, stage.H, new Color32(0, 0, 0, 0));
        for (int i = 0; i < here.Count; i++)
        {
            Vector2 spot = Spot(i) / 2f;
            if (here[i].id == _matter) lines.Line(x / 2f, y / 2f, spot.x, spot.y, SceneCanvas.Picked, 2);
            else lines.Dashes(x / 2f, y / 2f, spot.x, spot.y, SceneCanvas.Rgb(58, 42, 26));
        }
        Pane over = lines.Place(stage, 0f, 0f, stage.W, stage.H);
        Pane middle = over.Sub(x - 46f, y - 46f, 92f, 92f, "Target");
        middle.Fill(0f, 0f, 92f, 92f, SceneCanvas.Picked);
        middle.Fill(3f, 3f, 86f, 86f, ShellColors.Trough);
        middle.Flag(target, 16f, 12f, 60f);
        middle.Text(target.GetKingdomName(), 4f, 60f, 84f, 24f, ShellColors.Gold, 16f, TextAnchor.MiddleCenter);
        middle.Hit(0f, 0f, 92f, 92f, () => Aim(target), target.GetKingdomFullName(), LM.Get("scene_fold_tip"));
        for (int i = 0; i < here.Count; i++)
        {
            DecisionSystem.Advice advice = here[i];
            Vector2 spot = Spot(i);
            bool on = advice.id == _matter, blocked = advice.blocked != null;
            Pane tile = over.Sub(spot.x - size / 2f, spot.y - size / 2f, size, size, "Matter");
            tile.Fill(0f, 0f, size, size, on ? SceneCanvas.Picked : blocked ? ShellColors.Hex(0x45423A) : ShellColors.Hex(0x8A6A3A));
            tile.Fill(3f, 3f, size - 6f, size - 6f, on ? ShellColors.Hex(0x4A1C14) : ShellColors.Hex(0x26211A));
            tile.Picture(IconOf(advice.id), size / 2f - 15f, 5f, 30f, 30f, dim: blocked);
            tile.Text(NameOf(advice.id), 4f, 35f, size - 8f, 18f, blocked ? ShellColors.Locked : ShellColors.Text, 13f, TextAnchor.MiddleCenter);
            tile.Text(blocked ? "—" : advice.ratio.ToString("0.00"), 4f, 52f, size - 8f, 17f,
                blocked ? ShellColors.Locked : advice.ratio >= DecisionScale.Threshold ? ShellColors.Green : ShellColors.Orange, 13f, TextAnchor.MiddleCenter);
            tile.Hit(0f, 0f, size, size, () =>
            {
                _matter = advice.id;
                _aim = -1L;
                _redraw();
            }, NameOf(advice.id), blocked ? LM.Get(advice.blocked) + "\n" + InfoOf(advice.id) : InfoOf(advice.id));
        }
        if (matters.Count == 0) over.Plate(x, y + 58f, 260f, LM.Get("decision_scale_none_fit"));
        over.Pager(600f, 29f, _ring, pages, ring =>
        {
            _ring = ring;
            _matter = matters[ring * RingSize].id;
            _aim = -1L;
            _redraw();
        });
    }

    // 案前坐的人
    private void DrawSeats(Pane stage, List<(PersonView person, string role)> people)
    {
        if (_search.Length > 0)
            people = people.Where(item => item.person.Name.IndexOf(_search, global::System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                item.role != null && item.role.IndexOf(_search, global::System.StringComparison.OrdinalIgnoreCase) >= 0).ToList();
        int pages = Mathf.Max(1, (people.Count + SeatCount - 1) / SeatCount);
        // 头一回画翻到选中的人那一页
        if (_seat < 0) _seat = Mathf.Max(0, people.FindIndex(item => item.person.Id == _personId)) / SeatCount;
        _seat = Mathf.Clamp(_seat, 0, pages - 1);
        const float floor = 612f;
        List<(PersonView person, string role)> here = people.Skip(_seat * SeatCount).Take(SeatCount).ToList();
        for (int i = 0; i < here.Count; i++)
        {
            (PersonView person, string role) = here[i];
            float x = 57f + i * 91f;
            bool on = person.Id == _personId, busy = Schemes.Busy(person);
            string doing = busy ? "\n" + LM.Get("scheme_running") + " " + NameOf(Schemes.Doing(person)) : "";
            stage.Figure(person, x, floor, 5.4f, ShellPeople.Faction(person, _realm.GetEmpire()), () => Select(person), _realm);
            if (busy) stage.Icon("brush", x - 44f, floor - 70f, 26f);
            stage.Plate(x, floor + 4f, 90f, person.Name, role, on, size: 15f, action: () => Select(person), tip: role + doing);
        }
        stage.Pager(SceneParts.StageWidth - 8f, 514f, _seat, pages, seat =>
        {
            _seat = seat;
            _redraw();
        });
    }

    // 谋主与这件事
    private void DrawPlan(Pane page, float top, float height, PersonView person, Kingdom target, bool home)
    {
        float wide = page.W - SceneParts.SideLeft;
        const float upper = 278f;
        if (!person.Alive)
        {
            page.Card(SceneParts.SideLeft, top, wide, height).Empty("people", LM.Get("label_none"));
            return;
        }
        bool busy = Schemes.Busy(person);
        (Pane hero, float _) = page.Hero(SceneParts.SideLeft, top, wide, upper, new SceneParts.HeroHead
        {
            Ground = ShellColors.Shade(ShellArt.Nation(_realm), 0.72f), Person = person, Faction = ShellPeople.Faction(person, _realm.GetEmpire()), Realm = _realm, Name = person.Name,
            Note = busy ? LM.Get("scheme_busy") : null, Role = People().FirstOrDefault(item => item.person.Id == person.Id).role, Line = SceneParts.Standing(person),
            Open = () => ShellPeople.Open(person)
        });
        hero.Buttons(13f, upper - 43f, wide - 26f, 32f, (LM.Get("court_page_view"), () => ShellPeople.Open(person), true, true, null));

        List<DecisionSystem.Advice> same = Advice().Where(advice => advice.id == _matter).ToList();
        DecisionSystem.Advice matter = same.FirstOrDefault();
        float y = top + upper + 8f, tall = height - upper - 8f;
        if (matter == null)
        {
            page.Card(SceneParts.SideLeft, y, wide, tall).Empty("brush", LM.Get("decision_scale_none_fit"));
            return;
        }
        Pane card = page.Card(SceneParts.SideLeft, y, wide, tall, NameOf(matter.id) + (home ? "" : " · " + target.GetKingdomName()), IconOf(matter.id),
            matter.cost > 0 ? string.Format(LM.Get("decision_scale_cost"), matter.cost) : null, true);
        card.Hit(0f, -36f, card.W, 34f, null, NameOf(matter.id), InfoOf(matter.id));
        bool enough = matter.ratio >= DecisionScale.Threshold;
        const int radius = 34;
        const float side = (2 * radius + 6) * 2f;
        // 够 1 才办得成：环走到头就是够了
        card.Ring(0f, 0f, radius, matter.ratio / DecisionScale.Threshold, IconOf(matter.id), enough ? ShellColors.For : ShellColors.Hex(0xB0763A));
        card.Text(matter.ratio.ToString("0.00"), side + 10f, 18f, card.W - side - 10f, 40f, enough ? ShellColors.Green : ShellColors.Orange, 30f);
        card.Text(LM.Get(enough ? "scene_enough" : "scene_short"), side + 10f, 58f, card.W - side - 10f, 24f, ShellColors.Muted, 14f);
        float share = matter.ratio <= 0f ? 0f : matter.ratio / (1f + matter.ratio);
        card.Bar(side + 10f, 90f, card.W - side - 10f, 12f, (share, ShellColors.For), (1f - share, ShellColors.Against));
        card.Text(LM.Get("decision_scale_push"), side + 10f, 106f, 70f, 22f, ShellColors.Green, 13f);
        card.Text(LM.Get("decision_scale_pull"), card.W - 70f, 106f, 70f, 22f, ShellColors.Red, 13f, TextAnchor.MiddleRight);

        // 要点一座城、一个人的：左右翻着挑
        List<DecisionSystem.Advice> cities = same.Where(advice => advice.targetName != null).ToList();
        float at = side + 6f, until = card.H - 42f;
        if (cities.Count > 0)
        {
            int index = Mathf.Max(0, cities.FindIndex(city => city.target == _aim));
            _aim = cities[index].target;
            void Turn(int step)
            {
                _aim = cities[(index + step + cities.Count) % cities.Count].target;
                _redraw();
            }
            until -= 36f;
            card.Icon(matter.person ? "people" : "city", 0f, until + 2f);
            card.Stepper(34f, until + 3f, card.W - 34f, cities[index].targetName, () => Turn(-1), () => Turn(1), LM.Get("scheme_aim") + $" {index + 1} / {cities.Count}");
        }
        else if (home) _aim = -1L;
        int room = Mathf.Max(0, Mathf.FloorToInt((until - at) / 22f));
        // 放不下的砝码取最重的
        foreach (ScaleWeight weight in (matter.weights ?? new List<ScaleWeight>()).OrderByDescending(weight => weight.factor).Take(room).OrderByDescending(weight => weight.push)
                     .ThenByDescending(weight => weight.factor))
        {
            card.Text(LM.Get(weight.key), 0f, at, 116f, 22f, ShellColors.Text, 14f);
            card.Bar(120f, at + 7f, card.W - 174f, 8f, (Mathf.Clamp01((weight.factor - 1f) / 1.5f), weight.push ? ShellColors.For : ShellColors.Against));
            card.Text("×" + weight.factor.ToString("0.00"), card.W - 50f, at, 50f, 22f, weight.push ? ShellColors.Green : ShellColors.Red, 14f, TextAnchor.MiddleRight);
            at += 22f;
        }
        string why = busy ? "decision_fail_busy" : matter.blocked;
        card.Button(why == null ? LM.Get("decision_scale_launch") : busy ? LM.Get("scheme_busy") : LM.Get(why), 0f, card.H - 36f, card.W, 36f, Launch,
            enabled: why == null, title: why == null ? null : LM.Get(why), size: 18f);
    }

    // 砖墙、木框里的羊皮地图、两支烛台、一张长案
    private static SceneCanvas Chamber(float height)
    {
        var canvas = new SceneCanvas(SceneParts.StageWidth, height, SceneCanvas.Rgb(26, 20, 16));
        int bottom = canvas.H - 1;
        Color32 wood = SceneCanvas.Rgb(92, 58, 34), brass = SceneCanvas.Rgb(190, 148, 70), rod = SceneCanvas.Rgb(70, 40, 24);
        canvas.Planks(0, 0, canvas.W, bottom, SceneCanvas.Rgb(44, 33, 24));
        canvas.Glow(165f, 140f, 170f, strength: 90);
        canvas.Box(14, 14, 316, 256, SceneCanvas.Rgb(20, 14, 10));
        canvas.Box(12, 10, 314, 252, wood);
        canvas.Box(12, 10, 314, 14, SceneCanvas.Rgb(134, 90, 52));
        canvas.Box(12, 246, 314, 252, SceneCanvas.Rgb(62, 38, 22));
        foreach (int x in new[] { 18, 308 })
            foreach (int y in new[] { 20, 242 }) canvas.Box(x - 2, y - 2, x + 2, y + 2, brass);
        canvas.Box(28, 26, 298, 244, SceneCanvas.Rgb(206, 186, 140));
        canvas.Box(28, 26, 298, 28, SceneCanvas.Rgb(232, 214, 170));
        canvas.Box(31, 230, 294, 242, ShellColors.Trough);
        foreach (int x in new[] { 24, 299 })
        {
            canvas.Box(x, 22, x + 4, 246, rod);
            canvas.Box(x, 22, x + 1, 246, SceneCanvas.Rgb(120, 76, 44));
            canvas.Box(x - 1, 20, x + 5, 23, brass);
            canvas.Box(x - 1, 244, x + 5, 247, brass);
        }
        foreach (int x in new[] { 18, 310 })
        {
            canvas.Glow(x, 56f, 34f, strength: 150);
            canvas.Box(x - 3, 60, x + 3, 74, SceneCanvas.Rgb(216, 206, 180));
            canvas.Box(x - 5, 74, x + 5, 77, SceneCanvas.Brass);
            canvas.Shape(SceneCanvas.Rgb(255, 190, 80), new Vector2(x, 50), new Vector2(x + 3, 59), new Vector2(x - 3, 59));
            canvas.Box(x - 1, 56, x, 58, SceneCanvas.Rgb(255, 240, 190));
        }
        canvas.Box(0, 306, canvas.W, bottom, SceneCanvas.Rgb(24, 17, 12));
        canvas.Box(0, 306, canvas.W, 309, SceneCanvas.Rgb(100, 66, 38));
        return canvas;
    }
}
