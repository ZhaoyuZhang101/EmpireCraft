#if !EC_SERVER
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.UI.Shell;
using EmpireCraft.Scripts.UI.Shell.Pages;
using EmpireCraft.Scripts.UI.Windows;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Components;

// AI 执政之国在地图上的作为(用户 2026-12-20"在地图上也显示不出来"，2026-12-21"太乱了""减少文字尽量用图例"，参考稿 ai_clean01、ai_clean02 认可)。
// 平常只画两样，都不带字：主攻的宽箭头(本国色金边，神力下的白色)；先打、提防之国名字前的小图标(见 AiRealmMark，AI 势力图层靠地色区分，不挂)。
// 其余的指到了才亮：
//   · AI 势力图层上指着哪一国，画从都城指向它的方略箭头(先打红、提防黄、不犯白虚线)，有离间、国书的连线；指着本国亮出手令、固守与落点；
//   · 别的图层上指着那枚小图标，画那一支箭头；指着 AI 执政的徽记(见 AiRulerBadge)，这一国的全亮出来。
// 落点是近两年办过事的城(一年内亮、再一年淡)，修官道连金线到都城。缘由写在悬停里，点开执政页(见 CorpsPatch.BeforeInspectClick)。
// 开关在 AI 诸国页(ScribeSettings.ai_map_*)
public static class AiRulerMap
{
    public const string TooltipType = "empirecraft_ai_map";
    private const float RefreshSeconds = 0.5f, ChipTall = 30f, Pixel = 0.75f, TipRefresh = 1f, Margin = 80f;
    // 主攻箭头在屏幕上至少这么长(短了往后延)；指着箭头多近算指着；移开后再亮多久(好移到亮出来的图标上)
    private const float LeastArrow = 96f, ArrowReach = 11f, Linger = 1.6f;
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
        public string Key = "", Icon = "", Title = "", Body = "";
        public Color32 Tint = Gold;
        public float Alpha = 1f, Lift;
        public Vector3 From, To, At;
        public AiRulerMapArrows.Look Look;
        // Always：一直画；Own：指着本国才亮；都不是的，指着 A、B 哪一国才亮
        public bool Arrow, Always, Own;
        public long A = -1L, B = -1L;
        public readonly List<(string label, string value, string color)> Lines = new();
        public Vector2 Screen, Start, End;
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
    // 名字前挂小图标的各国(国家编号)：先打、提防的那一条
    private static readonly Dictionary<long, Item> Marked = new();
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
    // 眼下指着的那一国，亮到什么时候
    private static Kingdom _about, _viewed;
    private static float _aboutUntil;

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
            Marked.Clear();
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
        Marked.Clear();
        _about = null;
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
        Marked.Clear();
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

    // 这一国名字前挂哪枚小图标(见 AiRealmMark)
    public static bool MarkOf(Kingdom kingdom, out string icon, out Color32 tint)
    {
        icon = "";
        tint = default;
        if (Marked.Count == 0 || kingdom == null || !Marked.TryGetValue(kingdom.id, out Item item)) return false;
        (icon, tint) = (item.Icon, item.Tint);
        return true;
    }

    private static Item Add(Kingdom realm, string key, string icon, Color32 tint, string title)
    {
        var item = new Item { Realm = realm, Key = realm.id + ":" + key, Icon = icon, Tint = tint, Title = title };
        Items.Add(item);
        return item;
    }

    private static Item Arrow(Kingdom realm, string key, Vector3 from, Vector3 to, AiRulerMapArrows.Look look, string icon, Color32 tint, string title)
    {
        Item item = Add(realm, key, icon, tint, title);
        (item.From, item.To, item.Look, item.Arrow) = (from, to, look, true);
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
                    Item item = Arrow(realm, kind + id, home, Seat(other), look, icon, tint, LM.Get("ai_realm_kind_" + kind) + " " + other.GetKingdomName());
                    item.A = id;
                    Line(item, "realm", realm.GetKingdomName(), "#C9C3B2");
                    AiRulerStep take = kind == "first" ? plan.steps.Find(step => step.kind == "take" && step.target == id && !step.done) : null;
                    if (take != null)
                    {
                        (float _, string now, string want) = AiRulerCourse.Figures(realm, take);
                        Line(item, "taken", now + "/" + want, "#F0A08C");
                    }
                    int opinion = DiplomacyLedger.Opinion(other, realm);
                    Line(item, "opinion", opinion.ToString(), opinion < 0 ? "#E07A62" : "#7FD8C8");
                    int letters = seat.letters.Count(letter => letter.to == id || letter.from == id);
                    if (letters > 0) Line(item, "letters", letters.ToString(), "#C9C3B2");
                    item.Body = strategy;
                    // 几国都盯着它的挂头一国的；先打的压过提防的(先打的先收)
                    if (kind != "spare" && !Marked.ContainsKey(id)) Marked[id] = item;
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
            Item item = Arrow(realm, "rift" + rift.a + ":" + rift.b, Seat(a), Seat(b), RiftLook, "broken_chain", Purple, label + " " + a.GetKingdomName() + LM.Get("list_separator") + b.GetKingdomName());
            (item.A, item.B) = (rift.a, rift.b);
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
            var look = new AiRulerMapArrows.Look(mine ? Color32.Lerp(tone, White, 0.12f) : White, mine ? Gold : Edge, 6.5f, 2f, 18f, from: 16f, until: 24f, bend: 0.18f);
            string label = string.Format(LM.Get("ai_map_attack"), target.GetCityName());
            Item item = Arrow(realm, "attack", from != null ? Spot(from) : Seat(realm), Spot(target), look, "swords", mine ? Gold : White, label);
            item.Always = true;
            if (!mine) Line(item, "from", LM.Get("ai_map_god"), "#F6F1E6");
            List<CorpsData> going = CorpsSystem.Of(realm).Where(corps => corps.task == "attack" && !corps.militia).ToList();
            Line(item, "force", string.Format(LM.Get("ai_map_force"), going.Count, CorpsSystem.ShortStrength(going.Sum(corps => corps.strength))));
            if (mine) Said(item, seat, "attack");
        }
        if (CorpsCommandSystem.HoldCity(realm) is { } hold && Alive(hold))
        {
            bool mine = seat.hold_city == hold.data.id;
            Item item = Add(realm, "hold", "wall", mine ? Gold : White, LM.Get("ai_map_hold") + " " + hold.GetCityName());
            (item.At, item.Lift, item.Own) = (Spot(hold), 30f, true);
            if (!mine) Line(item, "from", LM.Get("ai_map_god"), "#F6F1E6");
            Line(item, "share", Mathf.RoundToInt(CorpsCommandSystem.HoldShare * 100f) + "%");
            if (mine) Said(item, seat, "hold");
        }
        var light = new AiRulerMapArrows.Look(Color32.Lerp(tone, White, 0.35f), Edge, 1.8f, 1.2f, 10f, 9f, 6f, 12f, 18f, 0.1f);
        foreach (CorpsData corps in CorpsSystem.Of(realm))
        {
            if (CorpsDirectOrders.Target(realm, corps) is not { } goal || !Alive(goal) || CorpsSystem.Zone(corps)?.centerTile is not { } at) continue;
            bool mine = seat.corps_orders.TryGetValue(corps.id, out long wanted) && wanted == goal.data.id;
            string how = LM.Get(goal.kingdom == realm || CorpsDirectOrders.Ours(realm, goal.kingdom) ? "ai_ruler_order_stay" : "ai_ruler_order_strike");
            Item item = Arrow(realm, "hand" + corps.id, at.posV, Spot(goal), mine ? light : new AiRulerMapArrows.Look(White, Edge, 1.6f, 1f, 9f, 8f, 6f, 10f, 18f, 0.1f),
                "flag", mine ? Gold : White, CorpsSystem.Name(corps) + " › " + goal.GetCityName());
            item.Own = true;
            item.Lines.Add((LM.Get("ai_ruler_act_order"), how, "#C9C3B2"));
            if (!mine) Line(item, "from", LM.Get("ai_map_god"), "#F6F1E6");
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
                Item item = Add(realm, "mark" + id, AiRulerPage.DeedIcon(deed.act), city.kingdom == realm ? Gold : Red, city.GetCityName() + " · " + name);
                (item.At, item.Lift, item.Alpha, item.Own) = (Spot(city), 34f, age < Year ? 1f : 0.45f, true);
                Line(item, "when", made.era, "#C9C3B2");
                if (deed.spent > 0L) Line(item, "cost", deed.spent.ToString());
                string got = deed.gain.Length > 0 ? deed.gain : deed.to;
                if (got.Length > 0) Line(item, "gain", AiRulerBrief.Plain(got), "#7FD8C8");
                item.Body = deed.reason;
                if (deed.act == "road" && city.kingdom?.capital is { } capital && capital != city && Alive(capital))
                {
                    Item road = Arrow(realm, "road" + id, Spot(city), Spot(capital), RoadLook, "", Gold, name);
                    (road.Alpha, road.Own) = (item.Alpha, true);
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
            Item item = Arrow(realm, "letter" + other, Seat(realm), Seat(kingdom), LetterLook, "tablet", Cream, label + " " + kingdom.GetKingdomName());
            item.A = other;
            Line(item, "when", letter.era, "#C9C3B2");
            item.Body = AiRulerBrief.Plain(letter.text);
        }
    }

    // ───────── 指着哪一国 ─────────
    private static void Watch()
    {
        Kingdom now = null;
        // AI 势力图层看的是哪一国(一帧取一次)
        _viewed = AiRealmMap.Active ? AiRealmMap.Focus : null;
        if (!ScrollWindow.isWindowActive() && !World.world.isOverUI())
            now = AiRulerBadge.HoverRealm ?? AiRealmMark.Under(Input.mousePosition) ??
                  (AiRealmMap.Active ? AiRealmMap.SeatOf(WildernessTerritory.KingdomAt(World.world.getMouseTilePosCachedFrame()?.zone)) : null);
        bool kept = _hover != null && !_hover.Arrow;
        if (now != null && !kept) _about = now;
        if (now != null || kept) _aboutUntil = Time.unscaledTime + (AiRealmMap.Active ? 0f : Linger);
        else if (Time.unscaledTime >= _aboutUntil) _about = null;
    }

    private static bool Shows(Item item)
    {
        bool layer = AiRealmMap.Active;
        if (layer && item.Realm != _viewed) return false;
        if (item.Always) return true;
        if (_about == null) return false;
        return item.Own ? _about == item.Realm : _about.id == item.A || _about.id == item.B || !layer && _about == item.Realm;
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
        Watch();
        _arrows.Begin();
        foreach (Item item in Items)
        {
            item.Placed = false;
            if (!Shows(item)) continue;
            if (item.Arrow)
            {
                if (!Project(camera, item.From, out Vector2 a) || !Project(camera, item.To, out Vector2 b) || !Near(a) && !Near(b)) continue;
                AiRulerMapArrows.Look look = item.Look;
                if (item.Always && (b - a).magnitude < LeastArrow * Screen.height / 900f)
                    a = b - ((b - a).sqrMagnitude < 1f ? new Vector2(0.6f, -0.8f) : (b - a).normalized) * (LeastArrow * Screen.height / 900f);
                if (item.Alpha < 1f) look = new AiRulerMapArrows.Look(Fade(look.Ink, item.Alpha), Fade(look.Edge, item.Alpha), look.Half, look.Rim, look.Head, look.Dash, look.Space, look.From, look.Until, look.Bend);
                _arrows.Add(a, b, look);
                (item.Start, item.End, item.Placed) = (a, b, true);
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

    // 城上的小图标(固守、落点)：内容变了才重做；挨着的往上错开
    private static void PlaceChips(float unit)
    {
        foreach (Chip chip in Chips.Values) chip.Used = false;
        var placed = new List<(Item item, Chip chip, Rect area)>();
        foreach (Item item in Items.Where(item => item.Placed && !item.Arrow).OrderBy(item => item.Screen.y))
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
        string built = item.Icon + "|" + item.Tint.r + item.Tint.g + item.Tint.b + "|" + item.Alpha.ToString("0.00");
        if (Chips.TryGetValue(item.Key, out Chip chip) && chip.Pane?.Object != null)
        {
            if (chip.Built == built) return chip;
            Object.Destroy(chip.Pane.Object);
        }
        const float wide = 32f;
        Pane pane = Pane.Create(_host, 0f, 0f, wide, ChipTall, "AiMapChip").Style(ShellStyle.Cell);
        RectTransform rect = pane.Rect;
        rect.anchorMin = rect.anchorMax = Vector2.zero;
        rect.pivot = new Vector2(0.5f, 0f);
        pane.Paint.raycastTarget = false;
        pane.Outline(0f, 0f, wide, ChipTall, item.Tint, 2f);
        if (item.Icon.Length > 0) pane.Icon(item.Icon, 4f, 3f, 24f);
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
            if (AiRealmMark.Under(mouse) is { } target) Marked.TryGetValue(target.id, out found);
            foreach (Item item in Items)
                if (item.Placed && item.Always && found == null && _arrows.Distance(item.Start, item.End, item.Look, mouse) <= item.Look.Half + ArrowReach * 0.5f) found = item;
            foreach (Item item in Items)
                if (item.Placed && !item.Arrow && Chips.TryGetValue(item.Key, out Chip chip) && chip.Used && chip.Pane.Object.activeSelf &&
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
