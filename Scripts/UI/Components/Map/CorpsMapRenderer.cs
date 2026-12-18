using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.GodPowers;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.UI.Windows;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace EmpireCraft.Scripts.UI.Components;

// 军团在地图上的样子(借鉴钢铁雄心)：
//   · 战线：交战双方控制区相接的地块边，画成朱红粗线(金色留给帝国、周室的外围边框)；
//   · 兵牌：帝国卷册小框(Tools/IconForge/frame_forge.py 的 CorpsFrame_*)，边色表示任务——
//     进攻朱漆、防守石青、溃退铁灰、驻守橄榄青铜；左边国色印面上一枚棋子(中央禁军为后、军区为车、
//     军府为马、义军为兵)，右边兵力与兵力条(绿)、组织度条(青)；有统领实体时跟在统领头顶；
//     同一地块同一国的几支军合并成一块(标"×N"、兵力相加)，不同国并排；镜头拉远、同一国的兵牌在屏幕上挤在一起时
//     再折叠成一块(拉近分开后各自显示)，悬停详情与点击打开军事页都包括折进来的全部军；
//     镜头越远并得越宽：近处只并同一国、在屏幕上互相压住的；拉远后范围放宽到约三块兵牌、行军途中的也并进去；
//     再远，互不交战的各国并成一块(兵力最大那国的颜色，×N 是合计几支，悬停逐支列出)，敌对的始终分开；舰队同理。拉近后各自分开；
//     行军不再一格一格跳：每支军、每支舰队记着自己画在哪，行军途中按进度画在所在地块与下一块之间，
//     每个游戏秒(一次行军结算)里匀速滑到新位置，所以慢速行军也是连续地走，
//     暂停时不动；途中的兵牌单独画在上层(同路同步的几支并成一块)，到位后再并进所在地块的那一块；
//   · 交战标记：正在交战的城，朱漆框绛红底，两侧是攻守双方国色，中间是本月攻方胜算；
//   · 舰队兵牌(见 NavySystem)：画在海上，船形图标按舰种(楼船/帆舰/铁甲/现代)，数字是战舰数(+运输船)，
//     条是战舰编制与组织度；海战标记同交战标记，写本月胜算；
//   · 渡海中的军团(运兵船)：海青边、深海底的框，印面是本军棋子站在船上，与舰队兵牌一眼分开；
//   · 鼠标悬停兵牌或交战标记：放大、换金边、置顶，并显示详情提示；
//     点击打开军事页(属于帝国的国家开帝国窗口的军团页，独立王国开本国军事窗口)，点进来的那几支军、那处交战高亮。
// 画在地名画布上，按屏幕像素定大小(不随界面缩放放大)，镜头拉远时略缩小。
public static class CorpsMapRenderer
{
    // 以屏幕像素计(镜头远近再乘 0.85~1.15)；框的九宫格边距 6，见 frame_forge.py
    private const float CounterWidth = 64f, CounterHeight = 20f;
    private const float MarkerWidth = 88f, MarkerHeight = 24f;   // 上行战役名，下行双方国色的胜算条
    private const float FrameBorder = 6f;
    private const float HoverScale = 1.4f;
    private const float LineWidth = 2.5f;
    private const float TooltipRefresh = 1f;
    private const float LocateSeconds = 4f;
    private static long _locatedCorps = -1L;
    private static float _locateUntil;
    private static MapBox _locateWorld;

    public static void ClearLocate()
    {
        _locatedCorps = -1L;
        _locateWorld = null;
        _locateUntil = 0f;
    }

    private static bool Located(CorpsData corps) => corps.id == _locatedCorps &&
        ReferenceEquals(_locateWorld, World.world) && Time.unscaledTime < _locateUntil;

    // 关闭窗口后跳到兵牌实际位置；即使驻军开关关闭，也临时显示这支军。
    public static bool Locate(CorpsData corps)
    {
        if (!CorpsSystem.Enabled || corps == null || World.world == null || MoveCamera.instance == null) return false;
        Kingdom owner = World.world.kingdoms.get(corps.kingdom_id);
        CorpsData current = CorpsSystem.Find(owner, corps.id);
        TileZone zone = CorpsSystem.Zone(current);
        if (current == null || zone?.centerTile == null) return false;
        Vector3 target = CounterTarget(current, zone, out _);
        _locatedCorps = current.id;
        _locateWorld = World.world;
        _locateUntil = Time.unscaledTime + LocateSeconds;
        _corpsGliders[current.id] = new Glider { At = target, Target = target };
        EnsureHost();
        ScrollWindow.hideAllEvent();
        MoveCamera.instance.focusOn(target);
        return true;
    }

    private static Vector3 CounterTarget(CorpsData corps, TileZone zone, out bool follows) =>
        CounterTarget(corps, zone, out follows, out _);

    // 跟随统领的军牌：≤2 格才开始跟随，拉开到 >3 格才松开(滞回)。群友 2026-11-10「军牌为啥会前后抽搐」：
    // 以前判定是「离统领 ≤2 格」一刀切，统领正好在 2 格边界上来回，follows 就逐帧翻 true/false，军牌在统领位置和军团位置间来回弹
    private const float FollowEngageZones = 2f, FollowReleaseZones = 3f;
    private static readonly HashSet<long> _followingCorps = new();

    // marching：正在行军，位置已按节拍逐帧插值(见 CorpsSystem.DrawPosition)
    private static Vector3 CounterTarget(CorpsData corps, TileZone zone, out bool follows, out bool marching)
    {
        marching = false;
        Actor general = corps.general_id >= 0 ? World.world.units.get(corps.general_id) : null;
        bool alive = general?.data != null && !general.isRekt() && general.isAlive() && general.current_tile?.zone != null;
        follows = alive && CorpsSystem.ZoneDistance(general.current_tile.zone, zone)
                  <= (_followingCorps.Contains(corps.id) ? FollowReleaseZones : FollowEngageZones);
        if (follows) _followingCorps.Add(corps.id); else _followingCorps.Remove(corps.id);
        // 跟随时画在统领所在格子的中心(不取统领每帧的动画实时坐标 current_position——统领在格子里走动、待机小晃都会让军牌
        // 前后抽搐，群友 2026-11-10 反馈)，再经 Glide 平滑(见调用处)；不跟随时按军团自己的行军插值位置走
        return follows ? general.current_tile.posV3 + new Vector3(0f, 3f) : CorpsSystem.DrawPosition(corps, out marching);
    }

    private sealed class Counter
    {
        public RectTransform Root;
        public Image Frame, Plate, Piece, Strength, Org;
        public Text Label;
        public float LabelWidth;
        // 上一帧摆的牌宽与两根条长(没变就不重摆)
        public float Width = -1f, StrengthBar = -1f, OrgBar = -1f;
        public bool OrgLow;
        public Color PlateColor;
    }

    private sealed class Marker
    {
        public RectTransform Root;
        public Image Frame, Attacker, Defender;
        public RectTransform Tick;
        public Text Title;
        public float TitleWidth;
        // 战役名的缓存：同一场交战半秒内不重拼字
        public long TextKey = long.MinValue;
        public float TextAt = float.NegativeInfinity;

        public bool TextStale(long key, float now)
        {
            if (TextKey == key && now - TextAt < MarkerTextSeconds) return false;
            TextKey = key;
            TextAt = now;
            return true;
        }
    }

    private const float MarkerTextSeconds = 0.5f;

    private struct Hit
    {
        public int Kind, Index;
        public long A, B;
        public Vector2 Center, Half;
    }

    private const int HoverNone = 0, HoverCounter = 1, HoverMarker = 2, HoverFleet = 3, HoverNaval = 4;

    private static RectTransform _root;
    private static Canvas _canvas;
    private static Font _font;
    private static Sprite _white;
    private static readonly List<Counter> Counters = new();
    private static readonly List<Image> Lines = new();
    private static readonly List<Marker> Markers = new();
    private static readonly Dictionary<int, float> StackOffsets = new();
    private static readonly List<Hit> Hits = new();
    private static readonly Dictionary<string, Sprite> Frames = new();

    // 悬停中的兵牌(A 地块 B 国)或交战标记(A 城)
    private static int _hoverKind;
    private static long _hoverA = -1L, _hoverB = -1L;
    private static float _tipAt = float.NegativeInfinity;
    private static readonly object CounterTipOwner = new();
    private static readonly object BattleTipOwner = new();
    private static readonly object FleetTipOwner = new();
    private static readonly object NavalTipOwner = new();
    private static PointerEventData _pointer;
    private static readonly List<RaycastResult> RaycastHits = new();

    public const string CounterTooltip = "empirecraft_corps_counter";
    public const string BattleTooltip = "empirecraft_corps_battle";
    public const string FleetTooltip = "empirecraft_navy_fleet";
    public const string NavalTooltip = "empirecraft_navy_battle";

    // 悬停兵牌时原版地图提示让路(见 CorpsPatch)
    public static bool Hovering => _hoverKind != HoverNone;

    // 折叠的先后(兵力大的先放)：表复用，不每次重排新建
    private static readonly List<CounterGroup> FoldOrder = new();
    private static readonly Comparison<CounterGroup> ByStrength = (a, b) =>
    {
        int order = b.Strength.CompareTo(a.Strength);
        return order != 0 ? order : a.SortIndex.CompareTo(b.SortIndex);
    };

    // 远看留哪几块(按兵力排)：表复用
    private static readonly List<CounterGroup> FarKeep = new();

    private sealed class CounterGroup
    {
        public int SortIndex;
        public Kingdom Kingdom;
        public TileZone Zone;
        public Vector3 World;
        public Vector3 Screen;
        public string Task;
        public int Count, Rank;
        public float Strength, Full, Org;
        // 兵牌图标的兵种：兵力最大那支军的兵种(见 CorpsArmSystem)
        public CorpsArmSystem.Arm Arm;
        public float ArmStrength = -1f;
        // 行军途中(还没滑到所在地块)：镜头近时不与别的兵牌折叠，不按地块错开
        public bool Moving;
        // 途中的：领头那支军与它画的位置，两次重排之间逐帧照它挪(见 Follow)
        public CorpsData Lead;
        public Glider Course;
        public bool Marching;
        // 跟着统领、还在滑过去的：算到位(折叠、错开照旧)，但逐帧照样滑
        public bool Drifting;
        public bool Located;
        public readonly List<int> Zones = new();
        // 并进来的各国(第一个是兵力最大、颜色所用的那国)
        public readonly List<Kingdom> Realms = new();
        // 附编在这里的军各属哪国(见 CorpsAttachment)
        public readonly List<Kingdom> Guests = new();
        // 最差的补给(断绝时灰边)；有军在船上(换船形图标)
        public float MinSupply = 1f;
        public bool Embarked;
    }

    private sealed class FleetGroup
    {
        public Kingdom Kingdom;
        public TileZone Zone;
        public FleetData Lead;
        public Vector3 World, Screen;
        public int Warships, Transports, Count;
        public float Org;
        public bool Sailing;
        public Glider Course;
        public bool Underway;
        public string Task;
    }

    private static readonly List<FleetGroup> FleetGroups = new();
    private static readonly List<FleetGroup> FoldedFleets = new();
    // 悬停舰队时：这块合并了几支舰队(键：领头舰队)
    private static readonly Dictionary<long, int> FoldedFleetCounts = new();
    // 悬停兵牌时：这块并进来哪些国(键：代表地块 + 领头国)
    private static readonly Dictionary<(long zone, long kingdom), List<Kingdom>> FoldedRealms = new();

    // 一块地块在屏幕上不小于这么多像素时算"近"(只并互相压住的同国兵牌)，不大于后者时算"远"
    private const float NearZonePixels = 40f, FarZonePixels = 12f;
    // 远近程度到这里时行军途中的也并、互不交战的各国也并
    private const float FoldMoversFar = 0.3f, MixRealmsFar = 0.45f;

    // 镜头远近：0 近、1 远(按一块地块在屏幕上的像素宽，不随分辨率与界面缩放变)
    // 镜头看得到的世界范围，四边各放宽 margin 个屏幕像素
    private static Rect ViewRect(Camera camera, float margin)
    {
        Vector3 low = camera.ScreenToWorldPoint(new Vector3(-margin, -margin, 0f));
        Vector3 high = camera.ScreenToWorldPoint(new Vector3(Screen.width + margin, Screen.height + margin, 0f));
        return Rect.MinMaxRect(Mathf.Min(low.x, high.x), Mathf.Min(low.y, high.y), Mathf.Max(low.x, high.x), Mathf.Max(low.y, high.y));
    }

    private static float FarFactor(Camera camera)
    {
        float pixels = Mathf.Abs(camera.WorldToScreenPoint(new Vector3(Config.CITY_ZONE_SIZE, 0f)).x -
                                 camera.WorldToScreenPoint(Vector3.zero).x);
        return Mathf.InverseLerp(NearZonePixels, FarZonePixels, pixels);
    }

    private static bool Mergeable(Kingdom a, Kingdom b, bool mixRealms) =>
        a == b || mixRealms && a != null && b != null && !FrontSystem.Hostile(a, b);

    // 兵牌画在哪：换了目标就定一个速度，在 GlideSeconds 个游戏秒里匀速滑过去
    private struct Glider
    {
        public Vector3 At, Target;
        public float Speed;
    }

    // 军团每游戏秒行军一次(见 CorpsSystem.SecondTick)，舰队同样
    private const float GlideSeconds = 1f;
    // 慢于这个速度(格/游戏秒)就太拖沓了
    private const float MinGlideSpeed = 4f;
    // 一下子挪得太远(新征召、读档、跨海直接到位)就直接放过去，不滑
    private const float SnapDistance = 160f;
    // 途中几支军相距这么近(格)就并成一块画
    private const float MoverMerge = 1.5f;

    private static Dictionary<long, Glider> _corpsGliders = new(), _nextCorpsGliders = new();
    private static Dictionary<long, Glider> _fleetGliders = new(), _nextFleetGliders = new();
    private static readonly List<CounterGroup> Movers = new();
    private static double _lastWorldTime = -1d;
    private static MapBox _glideWorld;

    private static float WorldDelta()
    {
        if (!ReferenceEquals(_glideWorld, World.world))
        {
            _glideWorld = World.world;
            _corpsGliders.Clear();
            _fleetGliders.Clear();
            _followingCorps.Clear();
            _lastWorldTime = -1d;
        }
        // 按画面时钟(原版模拟几帧并一遍时世界时间一跳一跳，见 SimStepMergePatch.RenderWorldTime)
        double now = EmpireCraft.Scripts.GamePatches.SimStepMergePatch.RenderWorldTime();
        double delta = _lastWorldTime < 0d || now < _lastWorldTime ? 0d : now - _lastWorldTime;
        _lastWorldTime = now;
        return (float)Math.Min(delta, 5d);
    }

    // 上次重排到现在过了多少世界时间(只看，不记)
    private static float PeekWorldDelta()
    {
        double now = EmpireCraft.Scripts.GamePatches.SimStepMergePatch.RenderWorldTime();
        return _lastWorldTime < 0d || now < _lastWorldTime ? 0f : (float)Math.Min(now - _lastWorldTime, 5d);
    }

    private static Glider Glide(Dictionary<long, Glider> gliders, long id, Vector3 target, float delta)
    {
        if (!gliders.TryGetValue(id, out Glider glider) || (target - glider.At).sqrMagnitude > SnapDistance * SnapDistance)
            return new Glider { At = target, Target = target };
        if (glider.Target != target)
        {
            glider.Target = target;
            glider.Speed = Mathf.Max(MinGlideSpeed, (target - glider.At).magnitude / GlideSeconds);
        }
        glider.At = Vector3.MoveTowards(glider.At, target, glider.Speed * delta);
        return glider;
    }

    private static void Add(CounterGroup group, CorpsData corps, TileZone zone)
    {
        group.Count++;
        group.Rank = Mathf.Max(group.Rank, Rank(corps));
        if (corps.strength > group.ArmStrength)
        {
            group.ArmStrength = corps.strength;
            group.Arm = CorpsArmSystem.Of(corps);
        }
        group.Strength += corps.strength;
        group.Full += corps.full;
        group.Org += corps.org;
        // 进攻优先显示，其次防守
        if (corps.task == "attack" || corps.task == "defend" && group.Task != "attack") group.Task = corps.task;
        if (group.Moving && !group.Zones.Contains(zone.id)) group.Zones.Add(zone.id);
        group.MinSupply = Mathf.Min(group.MinSupply, corps.supply);
        if (corps.embarked) group.Embarked = true;
    }

    // 航线虚线
    private const float DashLength = 7f, DashGap = 6f, RouteWidth = 2f;
    private const int MaxDashes = 600;

    // 一条折线(屏幕坐标)画成虚线，虚实跨段连续，弯处的一截按各段方向拼起来
    private static void DrawDashedPath(IReadOnlyList<Vector3> points, Color color, ref int lineCount, float scale)
    {
        const float cycle = DashLength + DashGap;
        float phase = 0f;
        for (int i = 0; i + 1 < points.Count && lineCount < MaxDashes; i++)
        {
            Vector3 from = points[i], to = points[i + 1];
            Vector2 delta = to - from;
            float length = delta.magnitude;
            if (length < 0.01f) continue;
            bool visible = OnScreen(from, 200f) || OnScreen(to, 200f);
            Vector2 direction = delta / length;
            Quaternion rotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg);
            for (float travelled = 0f; travelled < length;)
            {
                bool on = phase < DashLength;
                float piece = Mathf.Min((on ? DashLength : cycle) - phase, length - travelled);
                if (on && visible && piece > 0.2f && lineCount < MaxDashes)
                {
                    Image line = GetLine(lineCount++);
                    line.gameObject.SetActive(true);
                    line.color = color;
                    RectTransform rect = line.rectTransform;
                    rect.position = from + (Vector3)(direction * (travelled + piece * 0.5f));
                    rect.sizeDelta = new Vector2(piece / scale, RouteWidth / scale);
                    rect.localRotation = rotation;
                }
                travelled += piece;
                phase = (phase + piece) % cycle;
            }
        }
    }

    // 折叠后每块兵牌包括哪些地块(键：代表地块 + 国)，悬停详情与点击用
    private static readonly Dictionary<(long zone, long kingdom), List<int>> FoldedZones = new();
    private static readonly List<CounterGroup> Folded = new();

    // 棋子：义军为兵、军府为马、军区为车、中央禁军为后
    private static int Rank(CorpsData corps) => corps.militia ? 0 : corps.post switch
    {
        (int)CityPopulationSystem.ArmyPost.Central => 3,
        (int)CityPopulationSystem.ArmyPost.District => 2,
        (int)CityPopulationSystem.ArmyPost.Prefecture => 1,
        _ => 0
    };

    private static readonly string[] PieceNames = { "pawn", "knight", "rook", "queen" };
    private static readonly Sprite[] Pieces = new Sprite[4];

    private static Sprite Piece(int rank)
    {
        rank = Mathf.Clamp(rank, 0, 3);
        return Pieces[rank] ??= SpriteTextureLoader.getSprite("ui/icons/corps/chess_" + PieceNames[rank]) ?? White;
    }

    // 兵种图标(步兵、骑兵、坦克、战斗机……见 CorpsArmSystem)；缺图时退回编制棋子
    private static readonly Dictionary<CorpsArmSystem.Arm, Sprite> ArmIcons = new();

    private static Sprite ArmIcon(CorpsArmSystem.Arm arm)
    {
        if (ArmIcons.TryGetValue(arm, out Sprite sprite) && sprite != null) return sprite;
        sprite = SpriteTextureLoader.getSprite(CorpsArmSystem.IconPath(arm)) ?? Piece(0);
        ArmIcons[arm] = sprite;
        return sprite;
    }

    private static readonly Sprite[] Troopships = new Sprite[4];

    // 运兵船：本军棋子站在船上
    private static Sprite Troopship(int rank)
    {
        rank = Mathf.Clamp(rank, 0, 3);
        return Troopships[rank] ??= SpriteTextureLoader.getSprite("ui/icons/corps/troopship_" + PieceNames[rank]) ?? Piece(rank);
    }

    private static readonly Sprite[] Ships = new Sprite[4];

    private static Sprite Ship(Kingdom kingdom)
    {
        float tier = NavySystem.Tier(kingdom);
        int index = tier >= 4f ? 3 : tier >= 2.5f ? 2 : tier >= 1.5f ? 1 : 0;
        return Ships[index] ??= SpriteTextureLoader.getSprite("ui/icons/corps/ship_" + index) ?? Piece(0);
    }

    private static Sprite FleetFrame(string task) => Frame(task switch
    {
        "escort" or "blockade" => "CorpsFrame_lacquer",
        "patrol" => "CorpsFrame_azure",
        "retreat" => "CorpsFrame_ash",
        _ => "CorpsFrame_olive"
    });

    private static readonly Dictionary<(int zone, long kingdom), CounterGroup> Groups = new();

    private static readonly Color PieceColor = new Color32(255, 239, 196, 255);
    private static readonly Color InkColor = new Color32(15, 13, 10, 255);
    private static readonly Color LabelColor = new Color32(230, 224, 208, 255);
    private static readonly Color StrengthColor = new Color32(125, 184, 106, 255);
    private static readonly Color OrgColor = new Color32(143, 184, 188, 255);
    private static readonly Color OrgLowColor = new Color32(208, 96, 76, 255);
    private static readonly Color BandColor = new Color32(122, 44, 32, 255);
    private static readonly Color GoldColor = new Color32(232, 188, 85, 255);
    // 战线朱红：帝国、周室外围边框是金色，战线不能同色
    private static readonly Color FrontColor = new Color32(214, 98, 78, 235);

    private static bool ShowsCorps(Kingdom kingdom, CorpsData corps) =>
        corps.task != "reserve" || SwitchGarrisonButton.Shown || CorpsSystem.IsAtWar(kingdom) || Located(corps);

    // 兵牌画在地图浮层画布上(见 MapOverlayCanvas)：以前挂在地名画布下，原版关掉「地图名称」时跟着一起看不见
    public static void EnsureHost()
    {
        Canvas canvas = MapOverlayCanvas.Ensure();
        if (canvas == null) return;
        if (_root != null && _root.parent == canvas.transform) return;
        if (_root != null) UnityEngine.Object.Destroy(_root.gameObject);
        Counters.Clear();
        Lines.Clear();
        Markers.Clear();
        Followers.Clear();
        _litFrame = null;
        _shift = Vector2.zero;
        _arrangedAt = float.NegativeInfinity;
        ClearHover();
        var rootObject = new GameObject("EmpireCraftCorps", typeof(RectTransform), typeof(CorpsMapRendererHost));
        _root = rootObject.GetComponent<RectTransform>();
        _root.SetParent(canvas.transform, false);
        _root.anchorMin = Vector2.zero;
        _root.anchorMax = Vector2.one;
        _root.offsetMin = Vector2.zero;
        _root.offsetMax = Vector2.zero;
        // 皇帝标记在兵牌之上(见 EmperorMarkerRenderer)
        _root.SetAsFirstSibling();
        _canvas = canvas;
        _font = MapOverlayCanvas.NameplateFont();
    }

    // 绘制出错只记一次(每段各记一次)：以前出错一律吞掉，前面一段(比如航线)一出错，整帧的兵牌都不画
    private static readonly HashSet<string> ReportedErrors = new();

    private static void ReportError(string part, Exception error)
    {
        if (ReportedErrors.Add(part))
            NeoModLoader.services.LogService.LogWarning($"[EmpireCraft][兵牌] {part}绘制出错：{error}");
    }

    private static Sprite White
    {
        get
        {
            if (_white != null) return _white;
            var texture = new Texture2D(2, 2) { filterMode = FilterMode.Point };
            texture.SetPixels(new[] { Color.white, Color.white, Color.white, Color.white });
            texture.Apply();
            _white = Sprite.Create(texture, new Rect(0, 0, 2, 2), new Vector2(0.5f, 0.5f));
            return _white;
        }
    }

    // 九宫格小框(边距 6)；取不到图时退回纯色块
    private static Sprite Frame(string name)
    {
        if (Frames.TryGetValue(name, out Sprite sliced) && sliced != null) return sliced;
        Sprite source = SpriteTextureLoader.getSprite("ui/" + name);
        if (source == null) return White;
        source.texture.filterMode = FilterMode.Point;
        sliced = Sprite.Create(source.texture, source.rect, new Vector2(0.5f, 0.5f), source.pixelsPerUnit, 0,
            SpriteMeshType.FullRect, new Vector4(FrameBorder, FrameBorder, FrameBorder, FrameBorder));
        Frames[name] = sliced;
        return sliced;
    }

    private static Sprite TaskFrame(string task) => Frame(task switch
    {
        "attack" => "CorpsFrame_lacquer",
        "defend" => "CorpsFrame_azure",
        "retreat" => "CorpsFrame_ash",
        _ => "CorpsFrame_olive"
    });

    private static void SetFrame(Image image, Sprite sprite)
    {
        if (image.sprite == sprite) return;
        image.sprite = sprite;
        // 框的一个像素对一个单位：九宫格边距按画布的参考像素换算
        float reference = _canvas == null ? 100f : _canvas.referencePixelsPerUnit;
        image.pixelsPerUnitMultiplier = sprite.pixelsPerUnit <= 0f ? 1f : reference / sprite.pixelsPerUnit;
    }

    private static Image NewImage(Transform parent, string name, Color color)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        go.transform.SetParent(parent, false);
        var image = go.GetComponent<Image>();
        image.sprite = White;
        image.color = color;
        image.raycastTarget = false;
        return image;
    }

    private static Image NewFrame(Transform parent, Sprite sprite)
    {
        Image image = NewImage(parent, "Frame", Color.white);
        image.type = Image.Type.Sliced;
        image.fillCenter = true;
        SetFrame(image, sprite);
        Place(image.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
        return image;
    }

    private static Text NewText(Transform parent, int size)
    {
        var go = new GameObject("Text", typeof(RectTransform), typeof(CanvasRenderer), typeof(Text));
        go.transform.SetParent(parent, false);
        var text = go.GetComponent<Text>();
        text.font = _font ?? Resources.GetBuiltinResource<Font>("Arial.ttf");
        text.fontSize = size;
        text.fontStyle = FontStyle.Bold;
        text.alignment = TextAnchor.MiddleLeft;
        text.horizontalOverflow = HorizontalWrapMode.Overflow;
        text.verticalOverflow = VerticalWrapMode.Overflow;
        text.supportRichText = true;
        text.color = LabelColor;
        text.raycastTarget = false;
        return text;
    }

    private static void Place(RectTransform rect, Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax)
    {
        rect.anchorMin = anchorMin;
        rect.anchorMax = anchorMax;
        rect.offsetMin = offsetMin;
        rect.offsetMax = offsetMax;
    }

    // 织纹底(见 frame_forge.weave)：灰度图，染成国色
    private static Image NewWeave(Transform parent, string name, Color color)
    {
        Image image = NewImage(parent, name, color);
        Sprite source = SpriteTextureLoader.getSprite("ui/MapWeave");
        if (source == null) return image;
        source.texture.filterMode = FilterMode.Point;
        SetFrame(image, source);
        image.type = Image.Type.Tiled;
        return image;
    }

    // 兵牌(单位：像素，左下为原点)：框 64×20；左边国色织纹印面 (3,3)-(19,17)，一道墨线隔开；
    // 兵力字在 (22,8) 起；条槽 (22,3)-(右-4,8)，兵力条 (…,6)-(…,8)，组织度条 (…,3)-(…,5)
    private const float BarLeft = 22f, CounterExtra = 26f;

    private static Counter GetCounter(int index)
    {
        while (Counters.Count <= index)
        {
            var go = new GameObject("CorpsCounter", typeof(RectTransform));
            go.transform.SetParent(_root, false);
            var counter = new Counter { Root = go.GetComponent<RectTransform>() };
            counter.Root.sizeDelta = new Vector2(CounterWidth, CounterHeight);
            counter.Frame = NewFrame(go.transform, TaskFrame("reserve"));
            counter.Plate = NewWeave(go.transform, "Plate", Color.gray);
            Place(counter.Plate.rectTransform, Vector2.zero, Vector2.zero, new Vector2(3f, 3f), new Vector2(19f, 17f));
            Image rule = NewImage(go.transform, "Rule", InkColor);
            Place(rule.rectTransform, Vector2.zero, Vector2.zero, new Vector2(19f, 3f), new Vector2(20f, 17f));
            counter.Piece = NewImage(go.transform, "Piece", PieceColor);
            counter.Piece.preserveAspect = true;
            Place(counter.Piece.rectTransform, Vector2.zero, Vector2.zero, new Vector2(4f, 3f), new Vector2(18f, 17f));
            counter.Label = NewText(go.transform, 10);
            Place(counter.Label.rectTransform, Vector2.zero, new Vector2(1f, 0f), new Vector2(BarLeft, 8.5f), new Vector2(-3f, 18f));
            Image track = NewImage(go.transform, "Track", InkColor);
            Place(track.rectTransform, Vector2.zero, new Vector2(1f, 0f), new Vector2(BarLeft, 3f), new Vector2(-4f, 8f));
            counter.Strength = NewImage(go.transform, "Strength", StrengthColor);
            counter.Org = NewImage(go.transform, "Org", OrgColor);
            Counters.Add(counter);
        }
        return Counters[index];
    }

    // 兵牌上的国色、字与两根条；字长时加宽，条随之拉长。返回牌宽
    private static float FillCounter(Counter counter, Kingdom kingdom, string label, float strength, float org)
    {
        Color plate = KingdomColor(kingdom);
        if (counter.PlateColor != plate) counter.Plate.color = counter.PlateColor = plate;
        label = EmpireCraft.Scripts.HelperFunc.NameGap.Hide(label);
        if (counter.Label.text != label)
        {
            counter.Label.text = label;
            counter.LabelWidth = counter.Label.preferredWidth;
        }
        float width = Mathf.Max(CounterWidth, CounterExtra + counter.LabelWidth);
        if (counter.Width != width)
        {
            counter.Width = width;
            counter.Root.sizeDelta = new Vector2(width, CounterHeight);
        }
        // 条长取到半个像素
        float bar = width - CounterExtra, strengthBar = Mathf.Round(bar * strength * 2f) * 0.5f, orgBar = Mathf.Round(bar * org * 2f) * 0.5f;
        if (counter.StrengthBar != strengthBar)
        {
            counter.StrengthBar = strengthBar;
            Place(counter.Strength.rectTransform, Vector2.zero, Vector2.zero, new Vector2(BarLeft, 6f), new Vector2(BarLeft + strengthBar, 8f));
        }
        if (counter.OrgBar != orgBar)
        {
            counter.OrgBar = orgBar;
            Place(counter.Org.rectTransform, Vector2.zero, Vector2.zero, new Vector2(BarLeft, 3f), new Vector2(BarLeft + orgBar, 5f));
        }
        bool low = org < 0.3f;
        if (counter.OrgLow != low || counter.Width < 0f)
        {
            counter.OrgLow = low;
            counter.Org.color = low ? OrgLowColor : OrgColor;
        }
        return width;
    }

    // 交战标记：框 88×24(字长时加宽)；上面暗朱织纹底写战役名，下面一根胜算条——左边攻方国色、右边守方国色，交界处一道金线。
    // 胜算几成、占了几块地写在悬停提示里
    private static Marker GetMarker(int index)
    {
        while (Markers.Count <= index)
        {
            var go = new GameObject("CorpsBattle", typeof(RectTransform));
            go.transform.SetParent(_root, false);
            var marker = new Marker { Root = go.GetComponent<RectTransform>() };
            marker.Root.sizeDelta = new Vector2(MarkerWidth, MarkerHeight);
            marker.Frame = NewFrame(go.transform, Frame("CorpsBattle"));
            Image band = NewWeave(go.transform, "Band", BandColor);
            Place(band.rectTransform, Vector2.zero, Vector2.one, new Vector2(3f, 10f), new Vector2(-3f, -3f));
            Image rule = NewImage(go.transform, "Rule", InkColor);
            Place(rule.rectTransform, Vector2.zero, new Vector2(1f, 0f), new Vector2(3f, 9f), new Vector2(-3f, 10f));
            marker.Attacker = NewImage(go.transform, "Attacker", Color.gray);
            marker.Defender = NewImage(go.transform, "Defender", Color.gray);
            marker.Tick = NewImage(go.transform, "Tick", GoldColor).rectTransform;
            marker.Title = NewText(go.transform, 10);
            marker.Title.alignment = TextAnchor.MiddleCenter;
            marker.Title.color = PieceColor;
            Place(marker.Title.rectTransform, Vector2.zero, Vector2.one, new Vector2(3f, 10f), new Vector2(-3f, -3f));
            Markers.Add(marker);
        }
        return Markers[index];
    }

    // 交战标记的战役名与胜算条。返回牌宽
    private static float FillMarker(Marker marker, long attacker, long defender, float odds)
    {
        float width = Mathf.Max(MarkerWidth, 14f + marker.TitleWidth);
        marker.Root.sizeDelta = new Vector2(width, MarkerHeight);
        marker.Attacker.color = KingdomColor(attacker);
        marker.Defender.color = KingdomColor(defender);
        float split = 5f + Mathf.Round((width - 10f) * Mathf.Clamp01(odds));
        Place(marker.Attacker.rectTransform, Vector2.zero, Vector2.zero, new Vector2(5f, 4f), new Vector2(split, 8f));
        Place(marker.Defender.rectTransform, Vector2.zero, Vector2.zero, new Vector2(split, 4f), new Vector2(width - 5f, 8f));
        Place(marker.Tick, Vector2.zero, Vector2.zero, new Vector2(split - 1f, 3f), new Vector2(split + 1f, 9f));
        return width;
    }

    private static void SetTitle(Marker marker, string title)
    {
        title = EmpireCraft.Scripts.HelperFunc.NameGap.Hide(title);
        if (marker.Title.text == title) return;
        marker.Title.text = title;
        marker.TitleWidth = marker.Title.preferredWidth;
    }

    private static Image GetLine(int index)
    {
        while (Lines.Count <= index)
        {
            Image line = NewImage(_root, "FrontLine", FrontColor);
            line.rectTransform.pivot = new Vector2(0.5f, 0.5f);
            Lines.Add(line);
        }
        return Lines[index];
    }

    // ───────── 两次重排之间 ─────────
    // 归组、折叠、拼字、摆牌每 ArrangeSeconds(真实秒)做一次，以前每帧做，几百支军时一帧八九毫秒，暂停着也一样。中间各帧：
    //   · 镜头只能平移，所有牌子挪的距离一样，整层一起挪(_shift)；
    //   · 途中的军、航行的舰队逐帧照常走(见 Follow)；
    //   · 悬停照常判断(见 UpdateHover)。
    // 镜头缩放、平移超过 ArrangeShift 像素(重排时镜头外多留了这么多)、改分辨率、换世界、正定位着一支军的，当帧就重排
    private const float ArrangeSeconds = 0.25f, ArrangeShift = 80f;
    private static float _arrangedAt = float.NegativeInfinity, _arrangedSize, _arrangedScale;
    private static int _arrangedWidth, _arrangedHeight;
    private static Vector2 _arrangedOrigin, _shift;
    private static Vector3 _pixelScale = Vector3.one;

    private struct Follower
    {
        public CounterGroup Corps;
        public FleetGroup Fleet;
        public RectTransform Root;
        public int Hit;
        // 牌子离所画位置多少屏幕像素(同一地块错开的)
        public Vector3 Offset;
    }

    private static readonly List<Follower> Followers = new();

    private static bool NeedsArrange(Camera camera)
    {
        if (Time.unscaledTime - _arrangedAt >= ArrangeSeconds || Time.unscaledTime < _arrangedAt ||
            _locatedCorps >= 0 && Time.unscaledTime < _locateUntil + ArrangeSeconds ||
            !ReferenceEquals(_glideWorld, World.world) || camera.orthographicSize != _arrangedSize || _canvas.scaleFactor != _arrangedScale ||
            Screen.width != _arrangedWidth || Screen.height != _arrangedHeight) return true;
        Vector2 moved = (Vector2)camera.WorldToScreenPoint(Vector3.zero) - _arrangedOrigin;
        return Mathf.Abs(moved.x) > ArrangeShift || Mathf.Abs(moved.y) > ArrangeShift;
    }

    private static void ShiftRoot(Vector2 shift)
    {
        if (_shift == shift) return;
        _shift = shift;
        _root.anchoredPosition = shift / Mathf.Max(0.01f, _canvas.scaleFactor);
    }

    private static void BeginArrange(Camera camera)
    {
        ShiftRoot(Vector2.zero);
        Followers.Clear();
        // 各块的框、大小这一轮都重摆，悬停改过的不用还原
        _litFrame = null;
        _arrangedAt = Time.unscaledTime;
        _arrangedSize = camera.orthographicSize;
        _arrangedScale = _canvas.scaleFactor;
        _arrangedWidth = Screen.width;
        _arrangedHeight = Screen.height;
        _arrangedOrigin = camera.WorldToScreenPoint(Vector3.zero);
    }

    // 两次重排之间的一帧
    private static void Follow(Camera camera)
    {
        ShiftRoot((Vector2)camera.WorldToScreenPoint(Vector3.zero) - _arrangedOrigin);
        float elapsed = PeekWorldDelta();
        foreach (Follower follower in Followers)
        {
            Vector3 world;
            if (follower.Corps != null)
                world = follower.Corps.Marching ? CorpsSystem.DrawPosition(follower.Corps.Lead) : Ahead(follower.Corps.Course, elapsed);
            else
                world = follower.Fleet.Underway ? NavySystem.DrawPosition(follower.Fleet.Lead, out _) : Ahead(follower.Fleet.Course, elapsed);
            Vector3 screen = camera.WorldToScreenPoint(world) + follower.Offset;
            follower.Root.position = screen;
            Hit hit = Hits[follower.Hit];
            // 命中范围按重排那时的镜头记(见 UpdateHover)
            hit.Center = (Vector2)screen - _shift;
            Hits[follower.Hit] = hit;
        }
        UpdateHover(_pixelScale);
    }

    private static Vector3 Ahead(Glider glider, float elapsed) =>
        Vector3.MoveTowards(glider.At, glider.Target, glider.Speed * elapsed);

    internal static void HostLateUpdate()
    {
        int counters = 0, lines = 0, markers = 0;
        bool rendered = false;
        try
        {
            if (_root != null && CorpsSystem.Enabled && World.world?.camera != null && Config.game_loaded &&
                !SmoothLoader.isLoading())
            {
                MapOverlayCanvas.Sync();
                Camera camera = World.world.camera;
                if (!NeedsArrange(camera))
                    try
                    {
                        Follow(camera);
                        return;
                    }
                    catch (Exception error)
                    {
                        // 当帧改走重排
                        ReportError("逐帧跟随", error);
                    }
                BeginArrange(camera);
                Render(out counters, out lines, out markers);
                rendered = true;
            }
        }
        catch (Exception error)
        {
            // 各段自己兜住了错(见 Render)，到这里的是段外的；本帧不画，下一帧再试
            ReportError("整帧", error);
            _arrangedAt = float.NegativeInfinity;
        }
        if (!rendered)
        {
            _arrangedAt = float.NegativeInfinity;
            ClearHover();
        }
        for (int i = counters; i < Counters.Count; i++) Counters[i].Root.gameObject.SetActive(false);
        for (int i = lines; i < Lines.Count; i++) Lines[i].gameObject.SetActive(false);
        for (int i = markers; i < Markers.Count; i++) Markers[i].Root.gameObject.SetActive(false);
    }

    private static bool OnScreen(Vector3 screen, float margin) =>
        screen.z >= 0f && screen.x > -margin && screen.x < Screen.width + margin &&
        screen.y > -margin && screen.y < Screen.height + margin;

    private static void Render(out int counterCount, out int lineCount, out int markerCount)
    {
        Camera camera = World.world.camera;
        float scale = Mathf.Max(0.01f, _canvas.scaleFactor);
        counterCount = lineCount = markerCount = 0;
        Hits.Clear();

        // 下面各段各自兜错(见 ReportError)：一段出错不连累别的段，兵牌照画
        // 战线(平滑国界下战线逐像素画在国界上，见 SmoothBorders，这里不再沿地块边画)
        const int zoneSize = Config.CITY_ZONE_SIZE;
        try
        {
            foreach ((TileZone a, TileZone b) in SmoothBorders.Enabled
                         ? Array.Empty<(TileZone, TileZone)>() : FrontSystem.ContestedEdges())
            {
                Vector3 from, to;
                if (b == a.zone_right)
                {
                    float x = (a.x + 1) * zoneSize - 0.5f;
                    from = new Vector3(x, a.y * zoneSize - 0.5f);
                    to = new Vector3(x, (a.y + 1) * zoneSize - 0.5f);
                }
                else
                {
                    float y = (a.y + 1) * zoneSize - 0.5f;
                    from = new Vector3(a.x * zoneSize - 0.5f, y);
                    to = new Vector3((a.x + 1) * zoneSize - 0.5f, y);
                }
                Vector3 p1 = camera.WorldToScreenPoint(from), p2 = camera.WorldToScreenPoint(to);
                if (!OnScreen(p1, 40f + ArrangeShift) && !OnScreen(p2, 40f + ArrangeShift)) continue;
                Image line = GetLine(lineCount++);
                line.gameObject.SetActive(true);
                line.color = FrontColor;
                Vector2 delta = p2 - p1;
                RectTransform rect = line.rectTransform;
                rect.position = (p1 + p2) * 0.5f;
                rect.sizeDelta = new Vector2((delta.magnitude + LineWidth) / scale, LineWidth / scale);
                rect.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg);
            }
        }
        catch (Exception error)
        {
            ReportError("战线", error);
        }

        // 跨海运兵的航线：船走的海上路线(见 CorpsSystem.Voyage)平滑成曲线，画成本国颜色的虚线(同一支船队只画一次)；
        // 旧存档没有路线的，从所在海区经剩下的海区到登陆点
        try
        {
            var drawnRoutes = new HashSet<(long kingdom, int step, int first, int last)>();
            foreach ((Kingdom kingdom, CorpsData corps) in CorpsSystem.All())
            {
                if (!corps.embarked || corps.sea_route == null || corps.sea_route.Count == 0) continue;
                if (!drawnRoutes.Add((kingdom.id, corps.sea_step, corps.sea_route[0], corps.sea_route[corps.sea_route.Count - 1])))
                    continue;
                Color routeColor = kingdom.getColor()?.getColorMain() ?? Color.white;
                routeColor.a = 0.9f;
                var points = new List<Vector3>();
                if (corps.sea_path != null && corps.sea_path.Count >= 2)
                {
                    List<TileZone> zones = corps.sea_path.Select(CorpsSystem.ZoneById).Where(zone => zone?.centerTile != null).ToList();
                    if (zones.Count >= 2)
                        foreach (Vector2 point in RoadNetwork.Smooth(zones, zones[0].centerTile, zones[zones.Count - 1].centerTile))
                            points.Add(camera.WorldToScreenPoint(new Vector3(point.x, point.y)));
                }
                else
                {
                    for (int i = Mathf.Max(0, corps.sea_step); i <= corps.sea_route.Count; i++)
                    {
                        TileZone stop = i < corps.sea_route.Count ? SeaRegionSystem.Get(corps.sea_route[i])?.Center : FrontSystem.TargetZone(corps);
                        if (stop?.centerTile != null) points.Add(camera.WorldToScreenPoint(stop.centerTile.posV));
                    }
                }
                DrawDashedPath(points, routeColor, ref lineCount, scale);
            }
        }
        catch (Exception error)
        {
            ReportError("航线", error);
        }

        // 以屏幕像素定大小：抵消画布缩放，镜头拉远时最多缩到八成五、拉近时最多放大一成五
        float zoom = Mathf.Clamp(40f / Mathf.Max(1f, camera.orthographicSize), 0.85f, 1.15f);
        Vector3 pixelScale = _pixelScale = Vector3.one * (zoom / scale);

        // 兵牌：同一地块同一国、已经到位的军合并成一块，不同国并排；行军途中的按画的位置滑过去。
        // 拉近(一块地在屏幕上放得下两三块兵牌)：同一地块的军各画一块，上下错开，每支军都看得清
        float glideDelta = WorldDelta();
        float zonePixels = Mathf.Abs(camera.WorldToScreenPoint(new Vector3(Config.CITY_ZONE_SIZE, 0f)).x -
                                     camera.WorldToScreenPoint(Vector3.zero).x);
        bool split = zonePixels >= CounterHeight * zoom * 2.5f;
        float stepWorld = CounterHeight * zoom * 1.45f * Config.CITY_ZONE_SIZE / Mathf.Max(1f, zonePixels);
        var stacked = new Dictionary<(int, long), int>();
        Groups.Clear();
        Movers.Clear();
        _nextCorpsGliders.Clear();
        // 镜头外一大圈(远景折叠范围加兵牌的大小)以外的军不归组：折叠时本来就丢掉，几百支军时归组、并牌占了大半
        Rect view = ViewRect(camera, 120f + ArrangeShift);
        // 粗筛：所在地块离镜头还有这么远的，兵牌(跟着统领至多偏 FollowReleaseZones 块、行军至多偏一两块)不可能进镜头，
        // 不必算统领、行军插值的位置(用户 2026-12-18 大图打仗时每次重排都把全世界几千支军算一遍)
        float reach = (FollowReleaseZones + 2f) * Config.CITY_ZONE_SIZE;
        Rect coarse = new Rect(view.xMin - reach, view.yMin - reach, view.width + reach * 2f, view.height + reach * 2f);
        var groupTiming = FrameProfiler.Measure("军团牌子·归组");
        foreach ((Kingdom kingdom, CorpsData corps) in CorpsSystem.All())
        {
            try
            {
                if (!ShowsCorps(kingdom, corps)) continue;
                TileZone zone = CorpsSystem.Zone(corps);
                if (zone?.centerTile != null && !corps.embarked && !coarse.Contains(zone.centerTile.posV) && !Located(corps)) continue;
                // 附编的(见 CorpsAttachment)：到了大军所在的地块就画在大军那块牌子里，用大军的国色
                var lead = CorpsAttachment.HostOf(corps);
                bool joined = lead.corps != null && lead.corps.zone_id == corps.zone_id && !Located(corps) && !Located(lead.corps);
                Kingdom shown = lead.corps != null && !Located(corps) ? lead.kingdom : kingdom;
                if (zone?.centerTile == null) continue;
                // 有统领实体时跟在统领头顶
                // 行军途中按进度画在两块地之间，进度逐帧插值，匀速往前走(见 CorpsSystem.DrawPosition)
                Vector3 target = CounterTarget(corps, zone, out bool follows, out bool marching);
                if (!view.Contains(target) && !Located(corps))
                {
                    // 进镜头时从实际位置画起，不从老地方滑过来
                    _nextCorpsGliders[corps.id] = new Glider { At = target, Target = target };
                    continue;
                }
                // 行军中已按节拍逐帧插值的，兵牌直接画在那里；别的(跟随统领、改派、调防换位)都经 Glide 平滑。
                // 以前行军也靠滑：每拍滑到位后被当成"已到"并进所在地块那块兵牌，下一拍又弹出来，一顿一顿。
                // 跟随统领以前也直接贴(follows 不滑)，统领一动军牌就抽搐，改为同样走 Glide(群友 2026-11-10)
                Glider glider = marching
                    ? new Glider { At = target, Target = target }
                    : Glide(_corpsGliders, corps.id, target, glideDelta);
                _nextCorpsGliders[corps.id] = glider;
                bool arrived = !marching && (follows || glider.At == target);
                CounterGroup group;
                if (Located(corps))
                {
                    // 定位的军单独画在真实位置，不被同城堆叠挤出镜头，也不被远景折叠吞掉。
                    group = new CounterGroup
                        { Kingdom = kingdom, Zone = zone, World = glider.At, Task = corps.task, Located = true };
                    Groups[(zone.id, -corps.id - 1L)] = group;
                }
                else if (arrived && split && Groups.TryGetValue((zone.id, -(joined ? lead.corps.id : corps.id) - 1L), out group)) { }
                else if (arrived && split)
                {
                    // 拉近：各画一块，绕地块中心上下交替错开(间距大于折叠范围，不会再并回去)
                    var zoneKey = (zone.id, shown.id);
                    stacked.TryGetValue(zoneKey, out int index);
                    stacked[zoneKey] = index + 1;
                    float offset = (index + 1) / 2 * (index % 2 == 1 ? 1f : -1f) * stepWorld;
                    group = new CounterGroup
                        { Kingdom = shown, Zone = zone, World = glider.At + new Vector3(0f, offset), Task = corps.task };
                    Groups[(zone.id, -(joined ? lead.corps.id : corps.id) - 1L)] = group;
                }
                else if (arrived)
                {
                    var key = (zone.id, joined ? shown.id : kingdom.id);
                    if (!Groups.TryGetValue(key, out group))
                    {
                        group = new CounterGroup { Kingdom = joined ? shown : kingdom, Zone = zone, World = glider.At, Task = corps.task };
                        Groups[key] = group;
                    }
                }
                else
                {
                    group = null;
                    foreach (CounterGroup mover in Movers)
                        if (mover.Kingdom == shown && (mover.World - glider.At).sqrMagnitude < MoverMerge * MoverMerge)
                        {
                            group = mover;
                            break;
                        }
                    if (group == null)
                    {
                        group = new CounterGroup { Kingdom = shown, Zone = zone, World = glider.At, Task = corps.task, Moving = true,
                            Lead = corps, Course = glider, Marching = marching };
                        Movers.Add(group);
                    }
                }
                // 这块牌子的第一支军还在往统领那里滑
                if (group.Count == 0 && arrived && glider.At != glider.Target)
                {
                    group.Lead = corps;
                    group.Course = glider;
                    group.Drifting = true;
                }
                if (group.Kingdom != kingdom && !group.Guests.Contains(kingdom)) group.Guests.Add(kingdom);
                Add(group, corps, zone);
            }
            catch (Exception error)
            {
                ReportError("军团", error);
            }
        }
        (_corpsGliders, _nextCorpsGliders) = (_nextCorpsGliders, _corpsGliders);
        groupTiming.Dispose();
        // 折叠(先放兵力大的，挨着它的并进去)：镜头越远并得越宽，拉近后各自分开——
        // 近处只并同一国、在屏幕上互相压住的；拉远后范围放宽到约三块兵牌，行军途中的也并进去；
        // 再远，互不交战的各国并成一块(兵力最大那国的颜色)，敌对的始终分开；船上的(运兵船)不与岸上的并
        float far = FarFactor(camera);
        bool foldMovers = far >= FoldMoversFar, mixRealms = far >= MixRealmsFar;
        float foldX = CounterWidth * zoom * Mathf.Lerp(0.9f, 3f, far), foldY = CounterHeight * zoom * Mathf.Lerp(1.3f, 4.5f, far);
        RectTransform locatedRoot = null;
        using (FrameProfiler.Measure("军团牌子·兵牌"))
        try
        {
            Folded.Clear();
            FoldedZones.Clear();
            FoldedRealms.Clear();
            FoldOrder.Clear();
            FoldOrder.AddRange(Groups.Values);
            if (foldMovers) FoldOrder.AddRange(Movers);
            // 稳定排序(同 OrderByDescending)：兵力相同的照原来的先后
            for (int i = 0; i < FoldOrder.Count; i++) FoldOrder[i].SortIndex = i;
            FoldOrder.Sort(ByStrength);
            foreach (CounterGroup group in FoldOrder)
            {
                group.Screen = camera.WorldToScreenPoint(group.World);
                if (!OnScreen(group.Screen, 80f + ArrangeShift)) continue;
                CounterGroup into = null;
                foreach (CounterGroup other in Folded)
                    if (!group.Located && !other.Located && other.Embarked == group.Embarked && Mergeable(other.Kingdom, group.Kingdom, mixRealms) &&
                        Mathf.Abs(other.Screen.x - group.Screen.x) < foldX &&
                        Mathf.Abs(other.Screen.y - group.Screen.y) < foldY)
                    {
                        into = other;
                        break;
                    }
                if (into == null)
                {
                    // 途中的兵牌已记下所经地块；到位的只算自己那块
                    if (!group.Moving)
                    {
                        group.Zones.Clear();
                        group.Zones.Add(group.Zone.id);
                    }
                    group.Realms.Clear();
                    group.Realms.Add(group.Kingdom);
                    group.Realms.AddRange(group.Guests);
                    Folded.Add(group);
                    continue;
                }
                into.Count += group.Count;
                into.Rank = Mathf.Max(into.Rank, group.Rank);
                if (group.ArmStrength > into.ArmStrength)
                {
                    into.ArmStrength = group.ArmStrength;
                    into.Arm = group.Arm;
                }
                into.Strength += group.Strength;
                into.Full += group.Full;
                into.Org += group.Org;
                if (group.Task == "attack" || group.Task == "defend" && into.Task != "attack") into.Task = group.Task;
                if (group.Moving)
                {
                    foreach (int zoneId in group.Zones)
                        if (!into.Zones.Contains(zoneId)) into.Zones.Add(zoneId);
                }
                else if (!into.Zones.Contains(group.Zone.id)) into.Zones.Add(group.Zone.id);
                if (!into.Realms.Contains(group.Kingdom)) into.Realms.Add(group.Kingdom);
                foreach (Kingdom guest in group.Guests)
                    if (!into.Realms.Contains(guest)) into.Realms.Add(guest);
                into.MinSupply = Mathf.Min(into.MinSupply, group.MinSupply);
                into.Embarked |= group.Embarked;
            }
            // 远看不画零星小军：眼前有大军时，太平驻着、走着的小股兵牌藏起来；交战的、出海的、定位的照画(见 CommandRules.Hides)
            if (far > 0f && Folded.Count > 1)
            {
                float strongest = Folded.Max(group => group.Strength);
                Folded.RemoveAll(group => !group.Located && !group.Embarked && group.Task is not ("attack" or "defend") &&
                                          CommandRules.Config.Hides(group.Strength, strongest, far));
                // 交战中的零头也藏；再远屏上只留最大的几块(定位的照留)。用户 2026-12-19 "地图看着好乱"
                Folded.RemoveAll(group => !group.Located && group.Task is ("attack" or "defend") && CommandRules.Config.HidesAtWar(group.Strength, strongest, far));
                int most = CommandRules.Config.FarMost(far);
                if (Folded.Count > most)
                {
                    FarKeep.Clear();
                    FarKeep.AddRange(Folded);
                    FarKeep.Sort((a, b) => b.Strength.CompareTo(a.Strength));
                    for (int i = most; i < FarKeep.Count; i++)
                        if (!FarKeep[i].Located) Folded.Remove(FarKeep[i]);
                }
            }
            foreach (CounterGroup group in Folded)
            {
                FoldedZones[(group.Zone.id, group.Kingdom.id)] = group.Zones;
                FoldedRealms[(group.Zone.id, group.Kingdom.id)] = group.Realms;
            }
            // 镜头近时途中的兵牌画在已到位的上面，不折叠
            if (!foldMovers)
                foreach (CounterGroup group in Movers)
                {
                    group.Screen = camera.WorldToScreenPoint(group.World);
                    if (!OnScreen(group.Screen, 80f + ArrangeShift)) continue;
                    Folded.Add(group);
                    var key = (group.Zone.id, group.Kingdom.id);
                    if (!FoldedZones.ContainsKey(key)) FoldedZones[key] = group.Zones;
                }

            StackOffsets.Clear();
            foreach (CounterGroup group in Folded)
            {
                Vector3 screen = group.Screen;
                Counter counter = GetCounter(counterCount++);
                counter.Root.gameObject.SetActive(true);
                counter.Root.localScale = pixelScale;
                // 在船上(运兵船)换海青框、棋子站在船上；否则补给断绝换灰边
                SetFrame(counter.Frame, group.Embarked ? Frame("CorpsFrame_sea")
                    : group.MinSupply < 0.25f ? Frame("CorpsFrame_ash") : TaskFrame(group.Task));
                if (group.Located)
                {
                    locatedRoot = counter.Root;
                    if (Mathf.Repeat(Time.unscaledTime, 0.6f) < 0.4f)
                        SetFrame(counter.Frame, Frame("CorpsFrame_gold"));
                }
                counter.Piece.sprite = group.Embarked ? Troopship(group.Rank) : ArmIcon(group.Arm);
                string label = group.Count > 1
                    ? $"{CorpsSystem.ShortStrength(group.Strength)}<color=#E8BC55>×{group.Count}</color>"
                    : CorpsSystem.ShortStrength(group.Strength);
                float width = FillCounter(counter, group.Kingdom, label,
                    group.Full <= 0f ? 0f : Mathf.Clamp01(group.Strength / group.Full), Mathf.Clamp01(group.Org / group.Count / 100f));
                // 同一地块的第二国、第三国往右错开(途中的不错开)
                float offset = 0f;
                if (!group.Moving && !group.Located)
                {
                    StackOffsets.TryGetValue(group.Zone.id, out offset);
                    StackOffsets[group.Zone.id] = offset + width + 3f;
                }
                Vector3 center = screen + new Vector3(offset * zoom, 0f);
                counter.Root.position = center;
                if (group.Moving || group.Drifting)
                    Followers.Add(new Follower
                    {
                        Corps = group, Root = counter.Root, Hit = Hits.Count,
                        Offset = group.Drifting ? center - camera.WorldToScreenPoint(group.Course.At) : Vector3.zero
                    });
                Hits.Add(new Hit
                {
                    Kind = HoverCounter, Index = counterCount - 1, A = group.Zone.id, B = group.Kingdom.id,
                    Center = center, Half = new Vector2(width, CounterHeight) * (0.5f * zoom)
                });
            }
        }
        catch (Exception error)
        {
            ReportError("兵牌", error);
        }

        // 交战标记(画在交战地块下方，不压住兵牌)
        using (FrameProfiler.Measure("军团牌子·交战"))
        try
        {
            foreach (FrontSystem.BattleView battle in FrontSystem.Battles.Values)
            {
                TileZone zone = CorpsSystem.ZoneById(battle.zone_id);
                if (zone?.centerTile == null) continue;
                Vector3 screen = camera.WorldToScreenPoint(zone.centerTile.posV);
                if (!OnScreen(screen, 80f + ArrangeShift)) continue;
                Marker marker = GetMarker(markerCount++);
                marker.Root.gameObject.SetActive(true);
                marker.Root.localScale = pixelScale;
                SetFrame(marker.Frame, Frame("CorpsBattle"));
                if (marker.TextStale(battle.city_id * 2 + (battle.landing ? 1 : 0), Time.unscaledTime))
                {
                    // 战役名(辽阳之战 / 辽阳登陆战)；渡海登陆的一仗画在抢滩的那块地(见 FrontSystem.Record)
                    City seat = World.world.cities.get(battle.city_id);
                    SetTitle(marker, seat?.data == null ? ""
                        : string.Format(LM.Get(battle.landing ? "corps_battle_name_landing" : "corps_battle_name"), seat.GetCityName()));
                }
                float width = FillMarker(marker, battle.attacker_id, battle.defender_id, battle.ratio);
                Vector3 center = screen - new Vector3(0f, (CounterHeight + MarkerHeight) * 0.5f * zoom + 3f);
                marker.Root.position = center;
                Hits.Add(new Hit
                {
                    Kind = HoverMarker, Index = markerCount - 1, A = battle.city_id,
                    Center = center, Half = new Vector2(width, MarkerHeight) * (0.5f * zoom)
                });
            }
        }
        catch (Exception error)
        {
            ReportError("交战标记", error);
        }

        // 舰队兵牌(折叠规则同上)
        using (FrameProfiler.Measure("军团牌子·舰队"))
        try
        {
            _nextFleetGliders.Clear();
            FleetGroups.Clear();
            foreach ((Kingdom kingdom, FleetData fleet) in NavySystem.All())
            {
                if (fleet.warships + fleet.transports <= 0) continue;
                TileZone zone = CorpsSystem.ZoneById(fleet.zone_id);
                if (zone?.centerTile == null) continue;
                // 航行中沿航线逐帧插值(见 NavySystem.DrawPosition)，直接画；别的(就近挪、到位)才滑过去
                Vector3 target = NavySystem.DrawPosition(fleet, out bool sailing);
                Glider glider = sailing ? new Glider { At = target, Target = target } : Glide(_fleetGliders, fleet.id, target, glideDelta);
                _nextFleetGliders[fleet.id] = glider;
                FleetGroups.Add(new FleetGroup
                {
                    Kingdom = kingdom, Zone = zone, Lead = fleet, World = glider.At, Warships = fleet.warships,
                    Transports = fleet.transports, Count = 1, Org = fleet.org, Sailing = sailing || glider.At != glider.Target, Task = fleet.task,
                    Course = glider, Underway = sailing
                });
            }
            (_fleetGliders, _nextFleetGliders) = (_nextFleetGliders, _fleetGliders);
            FoldedFleets.Clear();
            FoldedFleetCounts.Clear();
            foreach (FleetGroup group in FleetGroups.OrderByDescending(group => group.Warships + group.Transports))
            {
                group.Screen = camera.WorldToScreenPoint(group.World);
                if (!OnScreen(group.Screen, 80f + ArrangeShift)) continue;
                FleetGroup into = null;
                if (foldMovers || !group.Sailing)
                    foreach (FleetGroup other in FoldedFleets)
                        if ((foldMovers || !other.Sailing) && Mergeable(other.Kingdom, group.Kingdom, mixRealms) &&
                            Mathf.Abs(other.Screen.x - group.Screen.x) < foldX && Mathf.Abs(other.Screen.y - group.Screen.y) < foldY)
                        {
                            into = other;
                            break;
                        }
                if (into == null)
                {
                    FoldedFleets.Add(group);
                    continue;
                }
                into.Warships += group.Warships;
                into.Transports += group.Transports;
                into.Count += group.Count;
                into.Org += group.Org;
            }
            foreach (FleetGroup group in FoldedFleets)
            {
                FoldedFleetCounts[group.Lead.id] = group.Count;
                Kingdom kingdom = group.Kingdom;
                TileZone zone = group.Zone;
                bool sailing = group.Sailing;
                Vector3 screen = group.Screen;
                Counter counter = GetCounter(counterCount++);
                counter.Root.gameObject.SetActive(true);
                counter.Root.localScale = pixelScale;
                SetFrame(counter.Frame, FleetFrame(group.Task));
                counter.Piece.sprite = Ship(kingdom);
                string label = (group.Transports > 0
                    ? $"{group.Warships}<color=#C8C2B4>+{group.Transports}</color>"
                    : group.Warships.ToString()) + (group.Count > 1 ? $"<color=#E8BC55>×{group.Count}</color>" : "");
                float width = FillCounter(counter, kingdom, label,
                    Mathf.Clamp01(group.Warships / (6f * group.Count)), Mathf.Clamp01(group.Org / group.Count / 100f));
                float offset = 0f;
                if (!sailing)
                {
                    StackOffsets.TryGetValue(zone.id, out offset);
                    StackOffsets[zone.id] = offset + width + 3f;
                }
                Vector3 center = screen + new Vector3(offset * zoom, 0f);
                counter.Root.position = center;
                if (sailing) Followers.Add(new Follower { Fleet = group, Root = counter.Root, Hit = Hits.Count });
                Hits.Add(new Hit
                {
                    Kind = HoverFleet, Index = counterCount - 1, A = group.Lead.id, B = kingdom.id,
                    Center = center, Half = new Vector2(width, CounterHeight) * (0.5f * zoom)
                });
            }
        }
        catch (Exception error)
        {
            ReportError("舰队", error);
        }

        // 海战标记
        try
        {
            foreach (NavySystem.BattleView battle in NavySystem.Battles.Values)
            {
                TileZone zone = CorpsSystem.ZoneById(battle.zone_id);
                if (zone?.centerTile == null) continue;
                Vector3 screen = camera.WorldToScreenPoint(zone.centerTile.posV);
                if (!OnScreen(screen, 80f + ArrangeShift)) continue;
                Marker marker = GetMarker(markerCount++);
                marker.Root.gameObject.SetActive(true);
                marker.Root.localScale = pixelScale;
                SetFrame(marker.Frame, Frame("CorpsBattle"));
                // 海战的键取负数，不跟陆上交战(城编号)撞
                if (marker.TextStale(~unchecked(battle.attacker_id * 1000003L + battle.defender_id), Time.unscaledTime))
                {
                    // 交战两国
                    SetTitle(marker, string.Format(LM.Get("navy_battle_name"),
                        World.world.kingdoms.get(battle.attacker_id)?.GetKingdomName() ?? "?",
                        World.world.kingdoms.get(battle.defender_id)?.GetKingdomName() ?? "?"));
                }
                float width = FillMarker(marker, battle.attacker_id, battle.defender_id, battle.ratio);
                Vector3 center = screen - new Vector3(0f, (CounterHeight + MarkerHeight) * 0.5f * zoom + 3f);
                marker.Root.position = center;
                Hits.Add(new Hit
                {
                    Kind = HoverNaval, Index = markerCount - 1, A = battle.region_id,
                    Center = center, Half = new Vector2(width, MarkerHeight) * (0.5f * zoom)
                });
            }
        }
        catch (Exception error)
        {
            ReportError("海战标记", error);
        }

        if (locatedRoot != null) locatedRoot.SetAsLastSibling();
        try
        {
            UpdateHover(pixelScale);
        }
        catch (Exception error)
        {
            ReportError("悬停", error);
        }
    }

    private static Color KingdomColor(long id) => KingdomColor(World.world.kingdoms.get(id));

    // 同地图上的国色一个色调
    private static Color KingdomColor(Kingdom kingdom) =>
        kingdom?.getColor() is { } color ? (Color)MapTone.Nation(color.getColorMain()) : Color.gray;

    #region 悬停

    private static void ClearHover()
    {
        if (_hoverKind == HoverNone) return;
        _hoverKind = HoverNone;
        _hoverA = _hoverB = -1L;
        Tooltip.hideTooltip(null, true, string.Empty);
    }

    // 悬停的兵牌折叠了哪些地块(没折叠就是它自己那块)
    private static List<int> HoverZones(long kingdomId) =>
        FoldedZones.TryGetValue((_hoverA, kingdomId), out List<int> zones) ? zones : new List<int> { (int)_hoverA };

    // 悬停的兵牌并进来哪些国(镜头远时互不交战的各国并成一块)
    private static List<Kingdom> HoverRealms(Kingdom kingdom) =>
        FoldedRealms.TryGetValue((_hoverA, kingdom.id), out List<Kingdom> realms) && realms.Count > 0
            ? realms
            : new List<Kingdom> { kingdom };

    private static bool CanHover() =>
        InputHelpers.mouseSupported && !ScrollWindow.isWindowActive() && !ScrollWindow.isAnimationActive();

    // 按住鼠标(点击、拖地图)时不换悬停对象，只看还在不在原来那块上：松开那一帧还能认出点的是谁
    private static bool MouseHeld => Input.GetMouseButton(0) || Input.GetMouseButton(1) || Input.GetMouseButton(2);

    // 鼠标压在界面面板上(地名画布、兵牌画布以外的 UI)时不算悬停
    private static bool PointerOverPanels()
    {
        if (EventSystem.current == null) return false;
        _pointer ??= new PointerEventData(EventSystem.current);
        _pointer.position = Input.mousePosition;
        RaycastHits.Clear();
        EventSystem.current.RaycastAll(_pointer, RaycastHits);
        foreach (RaycastResult hit in RaycastHits)
            if (hit.gameObject != null && !MapOverlayCanvas.IsMap(hit.gameObject.transform))
                return true;
        return false;
    }

    // 悬停那块换上的金框与原来的框(两次重排之间挪开时换回来)
    private static Image _litFrame;
    private static Sprite _litNormal;
    private static RectTransform _litRoot;

    private static void Light(Image frame, RectTransform root, string sprite)
    {
        _litFrame = frame;
        _litNormal = frame.sprite;
        _litRoot = root;
        SetFrame(frame, Frame(sprite));
    }

    private static void UpdateHover(Vector3 pixelScale)
    {
        if (_litFrame != null)
        {
            SetFrame(_litFrame, _litNormal);
            _litRoot.localScale = pixelScale;
            _litFrame = null;
        }
        int kind = HoverNone, index = -1;
        long a = -1L, b = -1L;
        if (CanHover())
        {
            bool held = MouseHeld;
            // 命中范围按重排那时的镜头记，镜头挪了多少就把鼠标挪回多少
            Vector2 mouse = (Vector2)Input.mousePosition - _shift;
            // 兵牌优先；后画的在上面。已悬停的那块按放大后的范围算，免得边缘来回闪
            for (int pass = HoverCounter; pass <= HoverNaval && kind == HoverNone; pass++)
            {
                for (int i = Hits.Count - 1; i >= 0; i--)
                {
                    Hit hit = Hits[i];
                    if (hit.Kind != pass) continue;
                    bool current = hit.Kind == _hoverKind && hit.A == _hoverA && hit.B == _hoverB;
                    if (held && !current) continue;
                    float grow = current ? HoverScale : 1f;
                    if (Mathf.Abs(mouse.x - hit.Center.x) > hit.Half.x * grow ||
                        Mathf.Abs(mouse.y - hit.Center.y) > hit.Half.y * grow) continue;
                    kind = hit.Kind;
                    index = hit.Index;
                    a = hit.A;
                    b = hit.B;
                    break;
                }
            }
            if (kind != HoverNone && PointerOverPanels()) kind = HoverNone;
        }
        if (kind == HoverNone)
        {
            ClearHover();
            return;
        }
        if (kind != _hoverKind || a != _hoverA || b != _hoverB)
        {
            _hoverKind = kind;
            _hoverA = a;
            _hoverB = b;
            _tipAt = float.NegativeInfinity;
        }
        RectTransform root;
        if (kind is HoverCounter or HoverFleet)
        {
            Counter counter = Counters[index];
            root = counter.Root;
            Light(counter.Frame, root, "CorpsFrame_gold");
        }
        else
        {
            Marker marker = Markers[index];
            root = marker.Root;
            Light(marker.Frame, root, "CorpsBattle_gold");
        }
        root.localScale = pixelScale * HoverScale;
        root.SetAsLastSibling();

        float now = Time.unscaledTime;
        if (MouseHeld || now - _tipAt < TooltipRefresh) return;
        _tipAt = now;
        if (kind == HoverCounter)
            Tooltip.show(CounterTipOwner, CounterTooltip, new TooltipData
            {
                kingdom = World.world.kingdoms.get(b), tooltip_scale = 0.7f, is_sim_tooltip = true, sound_allowed = false
            });
        else if (kind == HoverFleet)
            Tooltip.show(FleetTipOwner, FleetTooltip, new TooltipData
            {
                kingdom = World.world.kingdoms.get(b), tooltip_scale = 0.7f, is_sim_tooltip = true, sound_allowed = false
            });
        else if (kind == HoverNaval)
            Tooltip.show(NavalTipOwner, NavalTooltip, new TooltipData
            {
                tooltip_scale = 0.7f, is_sim_tooltip = true, sound_allowed = false
            });
        else
            Tooltip.show(BattleTipOwner, BattleTooltip, new TooltipData
            {
                city = World.world.cities.get(a), tooltip_scale = 0.7f, is_sim_tooltip = true, sound_allowed = false
            });
    }

    // 点击(原版"点一下查看"的时机，见 CorpsPatch)：兵牌开军事页；交战牌子(陆上攻城、海战)开这场仗的战争页
    // (用户 2026-11-09"我说的牌子是前线的交战牌子"——以前点交战牌子开的是军事页，对不上)
    public static bool TryClick()
    {
        Kingdom kingdom;
        War war = null;
        List<long> corps = null;
        long city = -1L;
        if (_hoverKind == HoverCounter)
        {
            kingdom = World.world.kingdoms.get(_hoverB);
            if (kingdom?.data == null || kingdom.isRekt()) return false;
            List<int> zones = HoverZones(kingdom.id);
            corps = CorpsSystem.Of(kingdom).Where(entry => zones.Contains(entry.zone_id) && ShowsCorps(kingdom, entry))
                .Select(entry => entry.id).ToList();
        }
        else if (_hoverKind == HoverFleet)
        {
            kingdom = World.world.kingdoms.get(_hoverB);
            if (kingdom?.data == null || kingdom.isRekt()) return false;
        }
        else if (_hoverKind == HoverNaval && NavySystem.Battles.TryGetValue((int)_hoverA, out var naval))
        {
            kingdom = PickSide(naval.attacker_id, naval.defender_id);
            if (kingdom == null) return false;
            war = FindWar(naval.attacker_id, naval.defender_id);
        }
        else if (_hoverKind == HoverMarker && FrontSystem.Battles.TryGetValue(_hoverA, out var battle))
        {
            Kingdom attacker = World.world.kingdoms.get(battle.attacker_id);
            Kingdom defender = World.world.kingdoms.get(battle.defender_id);
            bool attackerAlive = attacker?.data != null && !attacker.isRekt();
            bool defenderAlive = defender?.data != null && !defender.isRekt();
            // 攻方优先；攻方不在帝国里而守方在，就开守方帝国的军团页
            kingdom = attackerAlive && (attacker.GetEmpire() != null || !defenderAlive || defender.GetEmpire() == null)
                ? attacker : defenderAlive ? defender : null;
            if (kingdom == null) return false;
            city = battle.city_id;
            war = FindWar(battle.attacker_id, battle.defender_id);
        }
        else return false;
        ClearHover();
        if (war != null) { WarInfoWindow.Open(war, WarInfoWindow.Page.Fronts); return true; }
        Empire empire = kingdom.GetEmpire();
        if (empire?.CoreKingdom != null && !empire.isRekt()) EmpireWindow.OpenMilitary(empire, corps, city);
        else KingdomOverviewWindow.OpenMilitary(kingdom, corps, city);
        return true;
    }

    // 这两国正在打的那场仗(交战牌子点进去的战争页)；找不到就退回军事页
    private static War FindWar(long attackerId, long defenderId)
    {
        Kingdom attacker = World.world.kingdoms.get(attackerId);
        Kingdom defender = World.world.kingdoms.get(defenderId);
        if (attacker?.data == null || defender?.data == null) return null;
        return WarChronicle.Between(attacker, defender).FirstOrDefault(WarDisplay.Alive);
    }

    // 攻方优先；攻方不在帝国里而守方在，就开守方帝国的军事页
    private static Kingdom PickSide(long attackerId, long defenderId)
    {
        Kingdom attacker = World.world.kingdoms.get(attackerId);
        Kingdom defender = World.world.kingdoms.get(defenderId);
        bool attackerAlive = attacker?.data != null && !attacker.isRekt();
        bool defenderAlive = defender?.data != null && !defender.isRekt();
        return attackerAlive && (attacker.GetEmpire() != null || !defenderAlive || defender.GetEmpire() == null)
            ? attacker : defenderAlive ? defender : null;
    }

    #endregion

    #region 详情提示

    private static string TaskLine(CorpsData corps)
    {
        string text = LM.Get("corps_task_" + corps.task);
        City sector = corps.sector_city_id >= 0 ? World.world.cities.get(corps.sector_city_id) : null;
        if (sector?.data != null && !sector.isRekt()) text += " · " + sector.GetCityName();
        return text;
    }

    private static string TaskHex(string task) => task switch
    {
        "attack" => "#FFB3A8",
        "defend" => "#A8CCFF",
        "march" => "#E6DCA8",
        "retreat" => "#E8584F",
        _ => "#C9E6A8"
    };

    // 兵牌：所属国与番号、任务，合计兵力、平均组织度、所在，单支时加统领、驻地，几支时逐支列出
    public static void ShowCounterTooltip(Tooltip tooltip, string type, TooltipData data)
    {
        Kingdom kingdom = data?.kingdom;
        if (kingdom?.data == null || kingdom.isRekt() || _hoverKind != HoverCounter) return;
        List<int> zones = HoverZones(kingdom.id);
        List<Kingdom> realms = HoverRealms(kingdom);
        var owners = new Dictionary<CorpsData, Kingdom>();
        foreach (Kingdom owner in realms)
        {
            if (owner?.data == null || owner.isRekt()) continue;
            foreach (CorpsData corps in CorpsSystem.Of(owner))
                if (zones.Contains(corps.zone_id) && ShowsCorps(owner, corps)) owners[corps] = owner;
        }
        List<CorpsData> list = owners.Keys.OrderByDescending(Rank).ThenByDescending(corps => corps.strength).ToList();
        if (list.Count == 0) return;
        tooltip.clear();
        string colorHex = kingdom.getColor()?.color_text ?? "#FFFFFF";
        string task = list.Any(corps => corps.task == "attack") ? "attack"
            : list.Any(corps => corps.task == "defend") ? "defend" : list[0].task;
        string title = list.Count == 1 ? CorpsSystem.Name(list[0]) : string.Format(LM.Get("corps_chip_count"), list.Count);
        string realmName = owners.Values.Distinct().Count() > 1
            ? string.Format(LM.Get("corps_chip_realms"), kingdom.GetKingdomName(), owners.Values.Distinct().Count())
            : kingdom.GetKingdomName();
        // 渡海中的军团副标题写"渡海"，与舰队区分
        if (list.Any(corps => corps.embarked)) task = "embarked";
        tooltip.setTitle($"{realmName} · {title}", "corps_task_" + task, colorHex);

        float strength = list.Sum(corps => corps.strength), full = list.Sum(corps => corps.full);
        float org = list.Average(corps => corps.org);
        tooltip.addLineText(LM.Get("corps_col_strength"),
            $"{CorpsSystem.ShortStrength(strength)}/{CorpsSystem.ShortStrength(full)}", "#7DB86A",
            pPercent: false, pLocalize: false, pLimitValue: 40);
        tooltip.addLineText(LM.Get("corps_col_org"), Mathf.RoundToInt(org).ToString(), org < 30f ? "#E8584F" : "#8FB8BC",
            pPercent: false, pLocalize: false);
        // 后勤(见 LogisticsSystem)：补给、口粮、海上航行
        float supply = list.Average(corps => corps.supply);
        string supplyState = LM.Get(supply >= 0.75f ? "corps_supply_good" : supply >= 0.3f ? "corps_supply_tight" : "corps_supply_cut");
        tooltip.addLineText(LM.Get("corps_tip_supply"), string.Format(LM.Get("corps_tip_supply_format"),
                Mathf.RoundToInt(supply * 100f), supplyState), supply >= 0.75f ? "#9BD27A" : supply >= 0.3f ? "#E8C35A" : "#E8584F",
            pPercent: false, pLocalize: false, pLimitValue: 40);
        float rations = list.Min(corps => corps.rations);
        // 补给是运粮的路通不通，口粮是有没有粮可运：路通而口粮不足，是本国各城与粮仓已无余粮(群友 2026-11-22
        // "补给充足和口粮为 0 是怎么回事")，写明白
        if (rations < 0.99f)
            tooltip.addLineText(LM.Get("corps_tip_rations"),
                supply >= 0.75f ? string.Format(LM.Get("corps_tip_rations_empty"), Mathf.RoundToInt(rations * 100f))
                    : $"{Mathf.RoundToInt(rations * 100f)}%", "#E8584F", pPercent: false, pLocalize: false, pLimitValue: 40);
        // 禁军的忠诚与空饷(见 PalaceArmySystem)
        List<CorpsData> palace = list.Where(corps => owners.TryGetValue(corps, out Kingdom owner) &&
                                                     PalaceArmySystem.IsPalace(owner, corps)).ToList();
        if (palace.Count > 0)
        {
            float loyalty = palace.Average(corps => corps.loyalty);
            tooltip.addLineText(LM.Get("corps_tip_palace"), string.Format(LM.Get("corps_tip_palace_format"),
                    Mathf.RoundToInt(loyalty), Mathf.RoundToInt(palace.Average(corps => corps.phantom) * 100f)),
                loyalty < 40f ? "#E8584F" : loyalty < 70f ? "#E8C35A" : "#9BD27A", pPercent: false, pLocalize: false);
        }
        CorpsData sailing = list.FirstOrDefault(corps => corps.embarked && corps.sea_route != null);
        if (sailing != null)
            tooltip.addLineText(LM.Get("corps_tip_at_sea"), string.Format(LM.Get("corps_tip_at_sea_format"),
                sailing.sea_step + 1, sailing.sea_route.Count), "#8FC3E8", pPercent: false, pLocalize: false);
        TileZone zone = CorpsSystem.ZoneById((int)_hoverA);
        City at = zone?.city;
        if (at?.data != null && !at.isRekt())
            tooltip.addLineText(LM.Get("corps_tip_location"), at.GetCityName(), "#C8C2B4", pPercent: false,
                pLocalize: false, pLimitValue: 40);
        if (zone != null)
            tooltip.addLineText(LM.Get("corps_tip_terrain"), WarWeather.Tag(TerrainSystem.OfBattle(at, zone)), "#C9E6A8",
                pPercent: false, pLocalize: false, pLimitValue: 40);
        // 外来的军队在高寒高原上(见 PlateauTributary)
        float thinAir = list.Max(corps => owners.TryGetValue(corps, out Kingdom owner) ? PlateauTributary.OrgLoss(owner, zone) : 0f);
        if (thinAir > 0f)
            tooltip.addLineText(LM.Get("corps_tip_plateau"), string.Format(LM.Get("corps_tip_plateau_format"), thinAir.ToString("0.#")), "#E8C35A",
                pPercent: false, pLocalize: false, pLimitValue: 60);
        // 老兵(见 CorpsVeterancy)、被围(见 EncirclementSystem)
        CorpsData seasoned = list.OrderByDescending(item => item.veterancy).First();
        tooltip.addLineText(LM.Get("corps_tip_veterancy"), string.Format(LM.Get("corps_tip_veterancy_format"),
                CorpsVeterancy.TierName(seasoned), Mathf.RoundToInt((CorpsVeterancy.CombatFactor(seasoned) - 1f) * 100f)),
            CorpsVeterancy.TierHex(seasoned), pPercent: false, pLocalize: false, pLimitValue: 40);
        int pocket = list.Max(item => item.pocket_months);
        if (pocket > 0)
            tooltip.addLineText(LM.Get("corps_tip_pocket"), string.Format(LM.Get("corps_tip_pocket_format"), pocket), "#E8584F",
                pPercent: false, pLocalize: false, pLimitValue: 40);

        if (list.Count == 1)
        {
            CorpsData corps = list[0];
            tooltip.addLineText(LM.Get("corps_col_task"), TaskLine(corps), TaskHex(corps.task), pPercent: false,
                pLocalize: false, pLimitValue: 40);
            // 统领按人认(纯净地图下是没有实体的挂名统领，见 CorpsSystem.GeneralName)
            string general = CorpsSystem.GeneralName(corps);
            if (!string.IsNullOrEmpty(general))
                tooltip.addLineText(LM.Get("corps_tip_general"), general, "#E8BC55", pPercent: false,
                    pLocalize: false, pLimitValue: 40);
            City home = CorpsSystem.Home(corps);
            if (home != null)
                tooltip.addLineText(LM.Get("corps_col_home"), home.GetCityName(), "#C8C2B4", pPercent: false,
                    pLocalize: false, pLimitValue: 40);
            if (corps.entrench > 0.01f)
                tooltip.addLineText(LM.Get("corps_tip_entrench"), $"+{Mathf.RoundToInt(corps.entrench * 100f)}%",
                    "#A8CCFF", pPercent: false, pLocalize: false);
            tooltip.addBottomDescription(LM.Get("corps_tip_click"));
            return;
        }

        const int shown = 8;
        tooltip.addLineBreak();
        bool mixed = owners.Values.Distinct().Count() > 1;
        foreach (CorpsData corps in list.Take(shown))
        {
            string name = CorpsSystem.Name(corps);
            if (mixed) name = $"{owners[corps].GetKingdomName()} {name}";
            string general = CorpsSystem.GeneralName(corps);
            if (!string.IsNullOrEmpty(general)) name += " · " + general;
            string value = $"{CorpsArmSystem.Name(CorpsArmSystem.Of(corps))} · {CorpsSystem.ShortStrength(corps.strength)} · " +
                           $"{Mathf.RoundToInt(corps.org)} · " + LM.Get("corps_task_" + corps.task);
            tooltip.addLineText(name, value, TaskHex(corps.task), pPercent: false, pLocalize: false, pLimitValue: 40);
        }
        tooltip.addBottomDescription((list.Count > shown
            ? string.Format(LM.Get("corps_tip_more"), list.Count - shown) + "\n"
            : "") + LM.Get("corps_tip_click"));
    }

    // 舰队：所属国与舰队名、任务，舰种、战舰、运输船(运力)、组织度、所在海区的制海权
    public static void ShowFleetTooltip(Tooltip tooltip, string type, TooltipData data)
    {
        Kingdom kingdom = data?.kingdom;
        if (kingdom?.data == null || kingdom.isRekt() || _hoverKind != HoverFleet) return;
        FleetData fleet = NavySystem.Of(kingdom).FirstOrDefault(entry => entry.id == _hoverA);
        if (fleet == null) return;
        tooltip.clear();
        tooltip.setTitle($"{kingdom.GetKingdomName()} · {NavySystem.Name(fleet)}", "navy_task_" + fleet.task,
            kingdom.getColor()?.color_text ?? "#FFFFFF");
        tooltip.addLineText(LM.Get("navy_tip_tier"), LM.Get(NavySystem.TierKey(kingdom)), "#E8BC55", pPercent: false,
            pLocalize: false, pLimitValue: 40);
        tooltip.addLineText(LM.Get("navy_tip_warships"), fleet.warships.ToString(), "#7DB86A", pPercent: false, pLocalize: false);
        float capacity = fleet.transports * NavySystem.ShipCapacity(kingdom);
        tooltip.addLineText(LM.Get("navy_tip_transports"),
            string.Format(LM.Get("navy_tip_capacity"), fleet.transports, CorpsSystem.ShortStrength(capacity)), "#C8C2B4",
            pPercent: false, pLocalize: false, pLimitValue: 40);
        tooltip.addLineText(LM.Get("corps_col_org"), Mathf.RoundToInt(fleet.org).ToString(),
            fleet.org < 30f ? "#E8584F" : "#8FB8BC", pPercent: false, pLocalize: false);
        Kingdom controller = NavySystem.Controller(SeaRegionSystem.Get(fleet.region_id));
        tooltip.addLineText(LM.Get("navy_tip_control"), controller?.GetKingdomName() ?? LM.Get("navy_tip_none"),
            controller?.getColor()?.color_text ?? "#8D9690", pPercent: false, pLocalize: false, pLimitValue: 40);
        // 镜头远时几支舰队并成一块：这里只列领头的一支
        string folded = FoldedFleetCounts.TryGetValue(fleet.id, out int count) && count > 1
            ? string.Format(LM.Get("navy_tip_folded"), count) + "\n"
            : "";
        tooltip.addBottomDescription(folded + LM.Get("corps_tip_click"));
    }

    // 海战：交战双方、胜算、双方舰只与击沉
    public static void ShowNavalTooltip(Tooltip tooltip, string type, TooltipData data)
    {
        if (_hoverKind != HoverNaval || !NavySystem.Battles.TryGetValue((int)_hoverA, out var battle)) return;
        tooltip.clear();
        Kingdom attacker = World.world.kingdoms.get(battle.attacker_id);
        Kingdom defender = World.world.kingdoms.get(battle.defender_id);
        tooltip.setTitle(LM.Get("navy_tip_battle"), "", "#FFB3A8");
        tooltip.addLineText(attacker?.GetKingdomName() ?? "?",
            string.Format(LM.Get("navy_tip_ships_sunk"), battle.attacker_ships, battle.sunk_attacker),
            attacker?.getColor()?.color_text ?? "#FFB3A8", pPercent: false, pLocalize: false, pLimitValue: 40);
        tooltip.addLineText(defender?.GetKingdomName() ?? "?",
            string.Format(LM.Get("navy_tip_ships_sunk"), battle.defender_ships, battle.sunk_defender),
            defender?.getColor()?.color_text ?? "#A8CCFF", pPercent: false, pLocalize: false, pLimitValue: 40);
        int odds = Mathf.RoundToInt(battle.ratio * 100f);
        tooltip.addLineText(LM.Get("navy_tip_odds"), odds + "%", odds >= 50 ? "#FFB3A8" : "#A8CCFF", pPercent: false,
            pLocalize: false);
        tooltip.addBottomDescription(LM.Get("navy_tip_battle_hint") + "\n" + LM.Get("corps_tip_click_war"));
    }

    // 交战：攻守双方、攻方胜算、兵力对比、参战军数、已占地块
    public static void ShowBattleTooltip(Tooltip tooltip, string type, TooltipData data)
    {
        City city = data?.city;
        if (city?.data == null || city.isRekt() || !FrontSystem.Battles.TryGetValue(city.id, out var battle)) return;
        tooltip.clear();
        Kingdom attacker = World.world.kingdoms.get(battle.attacker_id);
        Kingdom defender = World.world.kingdoms.get(battle.defender_id);
        tooltip.setTitle(city.GetCityName(), "corps_tip_battle", "#FFB3A8");
        tooltip.addLineText(LM.Get("corps_tip_attacker"), attacker?.GetKingdomName() ?? "?",
            attacker?.getColor()?.color_text ?? "#FFB3A8", pPercent: false, pLocalize: false, pLimitValue: 40);
        tooltip.addLineText(LM.Get("corps_tip_defender"), defender?.GetKingdomName() ?? "?",
            defender?.getColor()?.color_text ?? "#A8CCFF", pPercent: false, pLocalize: false, pLimitValue: 40);
        int odds = Mathf.RoundToInt(battle.ratio * 100f);
        tooltip.addLineText(LM.Get("corps_tip_odds"), odds + "%", odds >= 50 ? "#FFB3A8" : "#A8CCFF",
            pPercent: false, pLocalize: false);
        tooltip.addLineText(LM.Get("corps_col_strength"),
            string.Format(LM.Get("corps_tip_versus"), CorpsSystem.ShortStrength(battle.attack),
                CorpsSystem.ShortStrength(battle.defend)), "#E6DCA8", pPercent: false, pLocalize: false, pLimitValue: 40);
        // 军数与上面的兵力是同一批：上回结算时到了城下的(攻方连同友邦)。以前数的是眼下派到这座城的、只数领头那一国，
        // 与兵力对不上(群友 2026-12-19 截图：兵力 1071 对 74，参战军数 0 对 2，旁边几块兵牌都不算)
        tooltip.addLineText(LM.Get("corps_tip_engaged"),
            string.Format(LM.Get("corps_tip_versus"), battle.attack_corps, battle.defend_corps),
            "#E6DCA8", pPercent: false, pLocalize: false, pLimitValue: 40);
        // 派来了、还没到城下的：下回结算才算进去
        FrontSystem.EnRouteView route = FrontSystem.EnRoute(city);
        if (route.AttackCorps + route.DefendCorps > 0)
            tooltip.addLineText(LM.Get("corps_tip_en_route"), string.Format(LM.Get("corps_tip_versus"),
                    route.AttackCorps > 0 ? string.Format(LM.Get("corps_tip_corps_men"), route.AttackCorps, CorpsSystem.ShortStrength(route.AttackMen)) : "0",
                    route.DefendCorps > 0 ? string.Format(LM.Get("corps_tip_corps_men"), route.DefendCorps, CorpsSystem.ShortStrength(route.DefendMen)) : "0"),
                "#C8C2B4", pPercent: false, pLocalize: false, pLimitValue: 40);
        int occupied = city.zones?.Count(zone => FrontSystem.Hostile(city.kingdom, FrontSystem.Controller(zone))) ?? 0;
        tooltip.addLineText(LM.Get("corps_tip_occupied"), $"{occupied}/{city.zones?.Count ?? 0}", "#C8C2B4",
            pPercent: false, pLocalize: false);
        tooltip.addLineText(LM.Get("corps_tip_terrain"), WarWeather.Tag(battle.terrain), "#C9E6A8",
            pPercent: false, pLocalize: false, pLimitValue: 40);
        // 渡海登陆：还没在这座城站住脚，攻方战力打折(见 FrontSystem.Landing)
        string wall = "";
        if (battle.landing)
        {
            tooltip.addLineText(LM.Get("corps_tip_landing"), LM.Get("corps_tip_landing_value"), "#8FC3E8",
                pPercent: false, pLocalize: false, pLimitValue: 40);
            wall = string.Format(LM.Get("corps_tip_landing_effect"), FrontSystem.LandingAttack.ToString("0.##")) + "\n";
        }
        // 隔城墙攻坚(见 FrontSystem.Wall)
        if (battle.wall)
        {
            tooltip.addLineText(LM.Get("corps_tip_wall"),
                LM.Get(battle.wall_breach ? "corps_tip_wall_breached" : "corps_tip_wall_across"), "#E6C8A8",
                pPercent: false, pLocalize: false, pLimitValue: 40);
            wall += string.Format(LM.Get(battle.wall_breach ? "corps_tip_wall_effect_breached" : "corps_tip_wall_effect"),
                FrontSystem.WallAttackFactor(battle.wall_breach).ToString("0.##"),
                FrontSystem.WallPaceFactor(battle.wall_breach).ToString("0.##")) + "\n";
        }
        tooltip.addBottomDescription(wall + TerrainSystem.Describe(battle.terrain) + "\n" + LM.Get("corps_tip_battle_hint") +
                                     "\n" + LM.Get("corps_tip_click_war"));
    }

    #endregion
}

[DefaultExecutionOrder(10001)]
public sealed class CorpsMapRendererHost : MonoBehaviour
{
    private void LateUpdate()
    {
        using var timing = FrameProfiler.Measure("军团牌子·绘制");
        CorpsMapRenderer.HostLateUpdate();
    }
}
