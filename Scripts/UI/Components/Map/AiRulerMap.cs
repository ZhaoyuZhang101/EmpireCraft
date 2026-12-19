#if !EC_SERVER
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.UI.Shell;
using EmpireCraft.Scripts.UI.Shell.Pages;
using EmpireCraft.Scripts.UI.Windows;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Components;

// AI 执政之国在地图上的作为(用户 2026-12-20"在地图上也显示不出来"，参考稿 ai_map01~03 认可)：
//   · 方略：从都城画到先打(红)、不犯(白虚线)、提防(黄)之国，离间的两国连紫虚线，国书往来细点线(默认关)；
//   · 军令：主攻画宽箭头(本国色金边，神力下的白色)，固守的城挂盾牌，手令从那支军画到所去之城；
//   · 落点：近两年办过事的城挂小牌(一年内亮、再一年淡)，修官道连金线到都城。
// 只画 AI 执政之国；开关在 AI 诸国页(ScribeSettings.ai_map_*)。牌子悬停看缘由，点开执政页(见 CorpsPatch.BeforeInspectClick)
public static class AiRulerMap
{
    public const string TooltipType = "empirecraft_ai_map";
    private const float RefreshSeconds = 0.5f, ChipTall = 30f, Pixel = 0.75f, TipRefresh = 1f, Margin = 80f;
    private const double Year = 60d;

    private static readonly Color32 Red = new(217, 80, 60, 255), Cream = new(239, 231, 210, 255), Amber = new(232, 176, 64, 255), Purple = new(169, 139, 224, 255),
        Gold = new(232, 195, 90, 255), Edge = new(28, 18, 10, 235), White = new(246, 241, 230, 255);

    private static readonly AiRulerMapArrows.Look FirstLook = new(Red, Edge, 2.6f, 1.6f, 13f, from: 26f, until: 22f),
        SpareLook = new(Cream, Edge, 1.9f, 1.4f, 11f, 10f, 7f, 26f, 22f),
        GuardLook = new(Amber, Edge, 2.2f, 1.5f, 11f, from: 26f, until: 22f, bend: -0.12f),
        RiftLook = new(Purple, Edge, 1.7f, 1.2f, 0f, 9f, 6f, 20f, 20f, 0.06f),
        LetterLook = new(Cream, Edge, 1.1f, 0.8f, 0f, 3f, 5f, 24f, 24f, -0.2f),
        RoadLook = new(Gold, Edge, 2.2f, 1.2f, 0f, from: 10f, until: 10f, bend: 0.02f);

    private sealed class Item
    {
        public Kingdom Realm;
        public string Key = "", Icon = "", Text = "", Title = "", Body = "";
        public Color32 Tint = Gold;
        public float Alpha = 1f, Lift;
        public Vector3 From, To, At;
        public AiRulerMapArrows.Look Look;
        public bool Arrow, OnArrow;
        public readonly List<(string label, string value, string color)> Lines = new();
        public Vector2 Screen;
        public bool Placed;
    }

    private sealed class Chip
    {
        public Pane Pane;
        public CanvasGroup Group;
        public string Built = "";
        public float Wide;
        public bool Used;
    }

    private static readonly List<Item> Items = new();
    private static readonly Dictionary<string, Chip> Chips = new();
    private static readonly object TipOwner = new();
    private static GameObject _root;
    private static RectTransform _host;
    private static AiRulerMapArrows _arrows;
    private static Canvas _canvas;
    private static float _collectAt;
    private static Item _hover;
    private static float _tipAt;
    private static object _world;

    public static bool Hovering => _hover != null;

    private static bool Any() => AiRulerBook.Seats.Any(seat => seat.active);

    private static bool Wanted(ScribeSettings set) => set.ai_map_plan || set.ai_map_orders || set.ai_map_marks || set.ai_map_letters;

    // ───────── 每帧(AiRuler.Tick 调)：没有画布就建 ─────────
    public static void Tick()
    {
        if (!ReferenceEquals(_world, World.world))
        {
            _world = World.world;
            Forget();
        }
        if (World.world == null || !Any() || !Wanted(ScribeSettings.Current))
        {
            if (_root != null && _root.activeSelf) _root.SetActive(false);
            Leave();
            return;
        }
        Canvas canvas = MapOverlayCanvas.Ensure();
        if (canvas == null) return;
        if (_root == null || _canvas != canvas) Build(canvas);
        if (!_root.activeSelf) _root.SetActive(true);
    }

    // 读档、换世界：都清掉
    public static void Forget()
    {
        Items.Clear();
        foreach (Chip chip in Chips.Values)
            if (chip.Pane != null && chip.Pane.Object != null) Object.Destroy(chip.Pane.Object);
        Chips.Clear();
        _collectAt = 0f;
        Leave();
    }

    // 方略换了、办了事：下一帧就重收
    public static void Dirty() => _collectAt = 0f;

    private sealed class Host : MonoBehaviour
    {
        private void LateUpdate() => Draw();
    }

    private static void Build(Canvas canvas)
    {
        if (_root != null) Object.Destroy(_root);
        Chips.Clear();
        _canvas = canvas;
        _root = new GameObject("EmpireCraftAiMap", typeof(RectTransform), typeof(Host));
        var rect = (RectTransform)_root.transform;
        rect.SetParent(canvas.transform, false);
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
        // 箭头垫在国名、兵牌底下，牌子在国名上面
        var line = new GameObject("Arrows", typeof(RectTransform), typeof(Canvas), typeof(AiRulerMapArrows));
        var lineRect = (RectTransform)line.transform;
        lineRect.SetParent(rect, false);
        lineRect.anchorMin = Vector2.zero;
        lineRect.anchorMax = Vector2.one;
        lineRect.offsetMin = lineRect.offsetMax = Vector2.zero;
        Canvas own = line.GetComponent<Canvas>();
        own.overrideSorting = true;
        own.sortingOrder = canvas.sortingOrder - 1;
        _arrows = line.GetComponent<AiRulerMapArrows>();
        _arrows.raycastTarget = false;
        _host = (RectTransform)new GameObject("Chips", typeof(RectTransform), typeof(CanvasGroup)).transform;
        _host.SetParent(rect, false);
        _host.anchorMin = _host.anchorMax = _host.pivot = Vector2.zero;
        CanvasGroup group = _host.GetComponent<CanvasGroup>();
        group.blocksRaycasts = false;
        group.interactable = false;
    }

    // ───────── 收：半秒一回 ─────────
    private static void Collect()
    {
        _collectAt = Time.unscaledTime + RefreshSeconds;
        Items.Clear();
        ScribeSettings set = ScribeSettings.Current;
        foreach (AiRulerSeat seat in AiRulerBook.Seats)
        {
            if (!seat.active || AiRulerBook.RealmOf(seat) is not { } realm || realm.capital?.getTile() == null) continue;
            if (set.ai_map_plan) Plan(seat, realm);
            if (set.ai_map_orders) Orders(seat, realm);
            if (set.ai_map_marks) Marks(seat, realm);
            if (set.ai_map_letters) Letters(seat, realm);
        }
        // 不再出现的牌子销毁(长局里城、军换来换去，不攒着)
        if (Chips.Count <= Items.Count) return;
        var keys = new HashSet<string>(Items.Select(item => item.Key));
        foreach (string key in Chips.Keys.Where(key => !keys.Contains(key)).ToList())
        {
            if (Chips[key].Pane?.Object != null) Object.Destroy(Chips[key].Pane.Object);
            Chips.Remove(key);
        }
    }

    private static bool Alive(Kingdom kingdom) => kingdom?.data != null && !kingdom.isRekt() && kingdom.capital?.getTile() != null;

    private static bool Alive(City city) => city?.data != null && !city.isRekt() && city.getTile() != null;

    private static Vector3 Seat(Kingdom kingdom) => kingdom.capital.getTile().posV;

    private static Vector3 Spot(City city) => city.getTile().posV;

    private static Color32 Tone(Kingdom kingdom)
    {
        Color color = kingdom.getColor()?.getColorMain() ?? Color.white;
        color.a = 1f;
        return color;
    }

    private static Item Add(Kingdom realm, string key, string icon, string text, Color32 tint, string title)
    {
        var item = new Item { Realm = realm, Key = realm.id + ":" + key, Icon = icon, Text = text, Tint = tint, Title = title };
        Items.Add(item);
        return item;
    }

    private static Item Arrow(Kingdom realm, string key, Vector3 from, Vector3 to, AiRulerMapArrows.Look look, string icon, string text, Color32 tint, string title)
    {
        Item item = Add(realm, key, icon, text, tint, title);
        (item.From, item.To, item.Look, item.Arrow, item.OnArrow) = (from, to, look, true, text.Length > 0 || icon.Length > 0);
        return item;
    }

    private static void Line(Item item, string key, string value, string color = "#E8C35A") => item.Lines.Add((LM.Get("ai_map_tip_" + key), value, color));

    // ───────── 方略 ─────────
    private static void Plan(AiRulerSeat seat, Kingdom realm)
    {
        Vector3 home = Seat(realm);
        string strategy = seat.strategy.Length > 0 ? seat.strategy : "";
        AiRulerPlan plan = AiRulerBook.PlanOf(realm);
        if (plan != null)
        {
            void Toward(List<long> ids, string kind, AiRulerMapArrows.Look look, string icon, Color32 tint)
            {
                foreach (long id in ids)
                {
                    Kingdom other = World.world.kingdoms.get(id);
                    if (!Alive(other) || other == realm) continue;
                    string label = LM.Get("ai_map_" + kind), text = label;
                    AiRulerStep take = kind == "first" ? plan.steps.Find(step => step.kind == "take" && step.target == id && !step.done) : null;
                    if (take != null)
                    {
                        (float _, string now, string want) = AiRulerCourse.Figures(realm, take);
                        text += " · " + now + "/" + want;
                    }
                    Item item = Arrow(realm, kind + id, home, Seat(other), look, icon, text, tint, label + " " + other.GetKingdomName());
                    Line(item, "realm", realm.GetKingdomName(), "#C9C3B2");
                    Line(item, "opinion", DiplomacyLedger.Opinion(other, realm).ToString(), "#7FD8C8");
                    int letters = seat.letters.Count(letter => letter.to == id || letter.from == id);
                    if (letters > 0) Line(item, "letters", letters.ToString(), "#C9C3B2");
                    item.Body = strategy;
                }
            }
            Toward(plan.first, "first", FirstLook, "swords", Red);
            Toward(plan.spare, "spare", SpareLook, "hands", Cream);
            Toward(plan.guard, "guard", GuardLook, "shield", Amber);
        }
        double now = World.world.getCurWorldTime();
        foreach (AiRulerRift rift in seat.rifts)
        {
            if (rift.kind != "sow" || now >= rift.until) continue;
            Kingdom a = World.world.kingdoms.get(rift.a), b = World.world.kingdoms.get(rift.b);
            if (!Alive(a) || !Alive(b)) continue;
            string label = LM.Get("ai_map_rift");
            Item item = Arrow(realm, "rift" + rift.a + ":" + rift.b, Seat(a), Seat(b), RiftLook, "broken_chain", label, Purple, label + " " + a.GetKingdomName() + LM.Get("list_separator") + b.GetKingdomName());
            Line(item, "opinion", AiRulerBook.RiftOpinion(a, b).ToString(), "#D86A5C");
            Line(item, "until", Date.getYear(rift.until).ToString(), "#C9C3B2");
        }
    }

    // ───────── 军令 ─────────
    private static void Orders(AiRulerSeat seat, Kingdom realm)
    {
        if (!realm.hasEnemies()) return;
        Color32 tone = Tone(realm);
        if (CorpsCommandSystem.AttackCity(realm) is { } target && Alive(target))
        {
            bool mine = seat.attack_city == target.data.id;
            City from = Nearest(realm, target);
            var look = new AiRulerMapArrows.Look(mine ? tone : White, mine ? Gold : Edge, 6.5f, 2f, 18f, from: 16f, until: 24f, bend: 0.18f);
            string label = string.Format(LM.Get("ai_map_attack"), target.GetCityName());
            Item item = Arrow(realm, "attack", from != null ? Spot(from) : Seat(realm), Spot(target), look, "swords", mine ? label : LM.Get("ai_map_god") + " · " + label, mine ? Gold : White, label);
            List<CorpsData> going = CorpsSystem.Of(realm).Where(corps => corps.task == "attack" && !corps.militia).ToList();
            Line(item, "force", string.Format(LM.Get("ai_map_force"), going.Count, CorpsSystem.ShortStrength(going.Sum(corps => corps.strength))));
            if (mine) Said(item, seat, "attack");
        }
        if (CorpsCommandSystem.HoldCity(realm) is { } hold && Alive(hold))
        {
            bool mine = seat.hold_city == hold.data.id;
            Item item = Add(realm, "hold", "shield", mine ? LM.Get("ai_map_hold") : LM.Get("ai_map_god"), mine ? Gold : White, LM.Get("ai_map_hold") + " " + hold.GetCityName());
            (item.At, item.Lift) = (Spot(hold), 30f);
            Line(item, "share", Mathf.RoundToInt(CorpsCommandSystem.HoldShare * 100f) + "%");
            if (mine) Said(item, seat, "hold");
        }
        var light = new AiRulerMapArrows.Look(Color32.Lerp(tone, White, 0.35f), Edge, 1.8f, 1.2f, 10f, 9f, 6f, 12f, 18f, 0.1f);
        foreach (CorpsData corps in CorpsSystem.Of(realm))
        {
            if (CorpsDirectOrders.Target(realm, corps) is not { } goal || !Alive(goal) || CorpsSystem.Zone(corps)?.centerTile is not { } at) continue;
            bool mine = seat.corps_orders.TryGetValue(corps.id, out long wanted) && wanted == goal.data.id;
            string how = LM.Get(goal.kingdom == realm || CorpsDirectOrders.Ours(realm, goal.kingdom) ? "ai_ruler_order_stay" : "ai_ruler_order_strike");
            string label = string.Format(LM.Get("ai_map_hand"), how);
            Item item = Arrow(realm, "hand" + corps.id, at.posV, Spot(goal), mine ? light : new AiRulerMapArrows.Look(White, Edge, 1.6f, 1f, 9f, 8f, 6f, 10f, 18f, 0.1f),
                "flag", mine ? label : LM.Get("ai_map_god"), mine ? Gold : White, CorpsSystem.Name(corps) + " › " + goal.GetCityName());
            Line(item, "force", CorpsSystem.ShortStrength(corps.strength));
        }
    }

    // 主攻从哪座城出发：本国挨着那城的城里离它最近的，没有就离它最近的本国城
    private static City Nearest(Kingdom realm, City target)
    {
        WorldTile goal = target.getTile();
        IEnumerable<City> mine = (realm.cities ?? new List<City>()).Where(Alive);
        List<City> near = mine.Where(city => target.neighbours_cities?.Contains(city) == true).ToList();
        return (near.Count > 0 ? near : mine).OrderBy(city => Toolbox.SquaredDistTile(city.getTile(), goal)).FirstOrDefault();
    }

    // 这道令是哪年下的、为什么
    private static void Said(Item item, AiRulerSeat seat, string act)
    {
        foreach (AiRulerDecision made in Enumerable.Reverse(seat.decisions))
        {
            AiRulerDeed deed = made.deeds.LastOrDefault(one => one.act == act && one.done);
            if (deed == null) continue;
            Line(item, "when", made.era, "#C9C3B2");
            if (deed.reason.Length > 0) item.Body = deed.reason;
            return;
        }
    }

    // ───────── 落点 ─────────
    private static readonly HashSet<string> Ordered = new() { "attack", "hold", "order" };

    private static void Marks(AiRulerSeat seat, Kingdom realm)
    {
        double now = World.world.getCurWorldTime();
        var seen = new HashSet<long>();
        foreach (AiRulerDecision made in Enumerable.Reverse(seat.decisions))
        {
            double age = now - made.at;
            if (age >= 2d * Year) break;
            foreach (AiRulerDeed deed in Enumerable.Reverse(made.deeds))
            {
                if (!deed.done || Ordered.Contains(deed.act)) continue;
                long id = deed.city >= 0L ? deed.city : AiRulerBook.Rules.Find(deed.act)?.city == true ? deed.target_id : -1L;
                City city = id < 0L ? null : World.world.cities.get(id);
                // 同一座城只挂最近的一件
                if (!Alive(city) || !seen.Add(id)) continue;
                string name = LM.Get("ai_ruler_act_" + deed.act);
                Item item = Add(realm, "mark" + id, AiRulerPage.DeedIcon(deed.act), name, city.kingdom == realm ? Gold : Red, city.GetCityName() + " · " + name);
                (item.At, item.Lift, item.Alpha) = (Spot(city), 34f, age < Year ? 1f : 0.45f);
                Line(item, "when", made.era, "#C9C3B2");
                if (deed.spent > 0L) Line(item, "cost", deed.spent.ToString());
                string got = deed.gain.Length > 0 ? deed.gain : deed.to;
                if (got.Length > 0) Line(item, "gain", AiRulerBrief.Plain(got), "#7FD8C8");
                item.Body = deed.reason;
                if (deed.act == "road" && city.kingdom?.capital is { } capital && capital != city && Alive(capital))
                {
                    Item road = Arrow(realm, "road" + id, Spot(city), Spot(capital), RoadLook, "", "", Gold, name);
                    road.Alpha = item.Alpha;
                }
            }
        }
    }

    // 诏书小牌上的定位：这一国两年内最近办过事的城，没有就是都城
    public static City Focus(Kingdom realm)
    {
        if (realm?.data == null || realm.isRekt()) return null;
        AiRulerSeat seat = AiRulerBook.Seats.FirstOrDefault(one => one.kingdom == realm.id);
        double now = World.world.getCurWorldTime();
        if (seat != null)
            foreach (AiRulerDecision made in Enumerable.Reverse(seat.decisions))
            {
                if (now - made.at >= 2d * Year) break;
                foreach (AiRulerDeed deed in Enumerable.Reverse(made.deeds))
                {
                    if (!deed.done) continue;
                    long id = deed.city >= 0L ? deed.city : AiRulerBook.Rules.Find(deed.act)?.city == true ? deed.target_id : -1L;
                    if (id >= 0L && World.world.cities.get(id) is { } city && Alive(city)) return city;
                }
            }
        return Alive(realm.capital) ? realm.capital : null;
    }

    // ───────── 国书 ─────────
    private static void Letters(AiRulerSeat seat, Kingdom realm)
    {
        double now = World.world.getCurWorldTime();
        var seen = new HashSet<long>();
        foreach (AiRulerLetter letter in Enumerable.Reverse(seat.letters))
        {
            if (now - letter.at >= 2d * Year) break;
            long other = letter.from == realm.id ? letter.to : letter.from;
            Kingdom kingdom = World.world.kingdoms.get(other);
            if (!Alive(kingdom) || kingdom == realm || !seen.Add(other)) continue;
            string label = LM.Get("ai_map_letter");
            Item item = Arrow(realm, "letter" + other, Seat(realm), Seat(kingdom), LetterLook, "tablet", "", Cream, label + " " + kingdom.GetKingdomName());
            Line(item, "when", letter.era, "#C9C3B2");
            item.Body = AiRulerBrief.Plain(letter.text);
        }
    }

    // ───────── 画：每帧 ─────────
    private static void Draw()
    {
        Camera camera = World.world?.camera;
        if (camera == null || _arrows == null || _host == null) return;
        bool show = !FullScreen.IsOpen;
        if (_host.gameObject.activeSelf != show) _host.gameObject.SetActive(show);
        if (_arrows.gameObject.activeSelf != show) _arrows.gameObject.SetActive(show);
        if (!show)
        {
            Leave();
            return;
        }
        if (Time.unscaledTime >= _collectAt) Collect();
        MapOverlayCanvas.Sync();
        float scale = Mathf.Max(0.01f, _canvas.scaleFactor), unit = Pixel * Screen.height / 900f;
        float hostScale = unit / (Pane.K * scale);
        if (!Mathf.Approximately(_host.localScale.x, hostScale)) _host.localScale = Vector3.one * hostScale;
        _arrows.Begin();
        foreach (Item item in Items)
        {
            item.Placed = false;
            if (item.Arrow)
            {
                if (!Project(camera, item.From, out Vector2 a) || !Project(camera, item.To, out Vector2 b) || !Near(a) && !Near(b)) continue;
                AiRulerMapArrows.Look look = item.Look;
                if (item.Alpha < 1f) look = new AiRulerMapArrows.Look(Fade(look.Ink, item.Alpha), Fade(look.Edge, item.Alpha), look.Half, look.Rim, look.Head, look.Dash, look.Space, look.From, look.Until, look.Bend);
                _arrows.Add(a, b, look);
                if (item.OnArrow) (item.Screen, item.Placed) = (_arrows.Middle(a, b, look), true);
            }
            else if (Project(camera, item.At, out Vector2 at) && Near(at)) (item.Screen, item.Placed) = (at + new Vector2(0f, item.Lift * unit), true);
        }
        _arrows.Flush();
        PlaceChips(unit);
        Track();
    }

    private static Color32 Fade(Color32 color, float alpha) => new(color.r, color.g, color.b, (byte)(color.a * alpha));

    private static bool Project(Camera camera, Vector3 world, out Vector2 screen)
    {
        Vector3 point = camera.WorldToScreenPoint(world);
        screen = new Vector2(point.x, point.y);
        return point.z >= 0f;
    }

    private static bool Near(Vector2 point) => point.x >= -Margin && point.x <= Screen.width + Margin && point.y >= -Margin && point.y <= Screen.height + Margin;

    // 牌子：内容变了才重做；挨着的往上错开
    private static void PlaceChips(float unit)
    {
        foreach (Chip chip in Chips.Values) chip.Used = false;
        var placed = new List<(Item item, Chip chip, Rect area)>();
        foreach (Item item in Items.Where(item => item.Placed && (item.Text.Length > 0 || item.Icon.Length > 0)).OrderBy(item => item.Screen.y))
        {
            Chip chip = ChipOf(item);
            chip.Used = true;
            float wide = chip.Wide * unit, tall = ChipTall * unit;
            var area = new Rect(item.Screen.x - wide / 2f, item.Screen.y, wide, tall);
            for (int tries = 0; tries < 6; tries++)
            {
                bool clash = false;
                foreach ((Item _, Chip _, Rect other) in placed)
                    if (other.Overlaps(area))
                    {
                        area.y = other.yMax + 2f;
                        clash = true;
                    }
                if (!clash) break;
            }
            placed.Add((item, chip, area));
            if (!chip.Pane.Object.activeSelf) chip.Pane.Object.SetActive(true);
            chip.Pane.Rect.position = new Vector3(area.center.x, area.y, 0f);
            item.Screen = area.center;
        }
        foreach (Chip chip in Chips.Values)
            if (!chip.Used && chip.Pane.Object.activeSelf) chip.Pane.Object.SetActive(false);
    }

    private static Chip ChipOf(Item item)
    {
        string built = item.Icon + "|" + item.Text + "|" + item.Tint.r + item.Tint.g + item.Tint.b + "|" + item.Alpha.ToString("0.00");
        if (Chips.TryGetValue(item.Key, out Chip chip) && chip.Pane?.Object != null)
        {
            if (chip.Built == built) return chip;
            Object.Destroy(chip.Pane.Object);
        }
        float wide = item.Text.Length > 0 ? 40f + Pane.TextWidth(item.Text, 14f) : 32f;
        Pane pane = Pane.Create(_host, 0f, 0f, wide, ChipTall, "AiMapChip").Style(ShellStyle.Cell);
        RectTransform rect = pane.Rect;
        rect.anchorMin = rect.anchorMax = Vector2.zero;
        rect.pivot = new Vector2(0.5f, 0f);
        pane.Paint.raycastTarget = false;
        pane.Outline(0f, 0f, wide, ChipTall, item.Tint, 2f);
        if (item.Icon.Length > 0) pane.Icon(item.Icon, 4f, 3f, 24f);
        if (item.Text.Length > 0) pane.Text(item.Text, 32f, 0f, wide - 34f, ChipTall, ShellColors.Cream, 14f);
        CanvasGroup group = pane.Object.AddComponent<CanvasGroup>();
        group.alpha = item.Alpha;
        group.blocksRaycasts = false;
        chip = new Chip { Pane = pane, Group = group, Built = built, Wide = wide };
        Chips[item.Key] = chip;
        return chip;
    }

    // ───────── 悬停与点开 ─────────
    private static void Leave()
    {
        if (_hover == null) return;
        _hover = null;
        Tooltip.hideTooltip(null, true, string.Empty);
    }

    private static void Track()
    {
        Item found = null;
        if (!ScrollWindow.isWindowActive() && !World.world.isOverUI())
        {
            Camera eye = _canvas == null || _canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : _canvas.worldCamera;
            Vector3 mouse = Input.mousePosition;
            foreach (Item item in Items)
                if (item.Placed && Chips.TryGetValue(item.Key, out Chip chip) && chip.Used && chip.Pane.Object.activeSelf &&
                    RectTransformUtility.RectangleContainsScreenPoint(chip.Pane.Rect, mouse, eye))
                    found = item;
        }
        if (found?.Key != _hover?.Key)
        {
            Leave();
            _hover = found;
            _tipAt = -TipRefresh;
        }
        else if (found != null) _hover = found;
        if (_hover == null || Input.GetMouseButton(0) || Time.unscaledTime - _tipAt < TipRefresh) return;
        _tipAt = Time.unscaledTime;
        Tooltip.show(TipOwner, TooltipType, new TooltipData { kingdom = _hover.Realm, tooltip_scale = 0.7f, is_sim_tooltip = true, sound_allowed = false });
    }

    // 点了一下：打开那一国的执政页；答 true 是这里接了
    public static bool TryClick()
    {
        Kingdom realm = _hover?.Realm;
        if (realm?.data == null || realm.isRekt()) return false;
        Leave();
        KingdomOverviewWindow.Open(realm, KingdomOverviewWindow.AiRule);
        return true;
    }

    public static void ShowTooltip(Tooltip tooltip, string type, TooltipData data)
    {
        Item item = _hover;
        if (item == null) return;
        tooltip.clear();
        tooltip.name.text = item.Title;
        foreach ((string label, string value, string color) in item.Lines)
            tooltip.addLineText(label, value, color, pPercent: false, pLocalize: false, pLimitValue: 60);
        if (item.Body.Length > 0) tooltip.addDescription("\n" + item.Body);
        tooltip.addLineText(LM.Get("ai_map_tip_click"), "", "#8D9690", pPercent: false, pLocalize: false);
    }
}
#endif
