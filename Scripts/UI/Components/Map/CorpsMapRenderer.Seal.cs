using System;
using System.Collections.Generic;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GeneralSystems;
using UnityEngine;
using UnityEngine.UI;
using Part = EmpireCraft.Scripts.UI.Components.CorpsSealMesh.Part;
using Pose = EmpireCraft.Scripts.GeneralSystems.FrontSystem.Pose;

namespace EmpireCraft.Scripts.UI.Components;

// 兵牌的样子与动作(玩家反映"不知道这些军队在干嘛，实际感觉就是他们像是在无所事事"；参考稿 2026-12-21 用户认可"圆印横牌")：
//   · 印：同皇帝标记一套，国色印面、铜环，正中是兵种器物(舰队是船)，印就立在军所在的地方。环色是差事：
//     进攻朱漆，守城、增援石青，溃退铁灰，海上海青，平时旧铜；
//   · 铭带：印后面伸出来的一条，写兵力与支数，下面兵力条(绿)、组织度条(青)。要往右去的铭带放到左边，印总在前头；
//   · 动作：照这支军眼下在做的事画(见 FrontSystem.PoseOf)——驻守飘军旗，补兵有新兵走进来，休整点营火，行军摆旗落尘一步一颠，
//     接战双剑相击，守城立城垛，溃退拖着败旗，渡海坐船，等大军会齐的旗下陆续来人，大军开拔成列的旗往前走。几支并成一块时：有一成以上在交战的先画交战的，否则取兵最多的那一样。
//   · 标识(用户 2026-12-23 定稿，见 CorpsIdentity)：中央军、十字军、骑士团、教廷的军比别的略大，印后垫一圈本文明的纹环(玉璧、桂冠、八角星……)，
//     不动、不抢眼(用户 2026-12-23 嫌双龙、双头鹰那版"太浮夸了")；印心换成国徽，主力兵种压在正下方，别的兵种压暗缩小排两旁。没有标识、几支合成一股的只在下方两旁添别的兵种。
// 帧都在一张大图里(Tools/IconForge/corps_seal_forge.py，切图表 CorpsSealSheet)，一块牌子除了字合成一张网格(见 CorpsSealMesh)；
// 每秒换 12 帧，各块错开节拍，这一拍没换样子的不重建
public static partial class CorpsMapRenderer
{
    // 印的边长(原图 28 像素)，一个原图像素多大；铭带的高
    private const float SealSide = 36f, SealHalf = 18f, SealPixel = SealSide / 28f, PlateHeight = 19f;
    // 字从印心往外多远起；字至少按这么宽留(条太短看不清)
    private const float LabelFrom = 20f, LeastLabel = 26f;
    private const float SealFps = 12f;
    private const float SealHover = 1.25f;
    // 标识(整框 132 细格、印占 56 格，图稿一像素两细格)：一细格多大、整框多大、框心比印心低多少；国徽圆片的半径
    private const float CrestCell = SealSide / 56f, CrestSide = 132f * CrestCell, CrestDrop = 6f * CrestCell, BadgeRadius = SealSide * 0.36f;
    // 有标识的牌子大这么多；字从印心往外多远起，让到纹环外头
    private const float CrestScale = 1.06f, LabelFromCrest = 33f;
    // 主力印、两旁的小印：边长，离印心往下、往旁多远；小印压暗几成
    private const float MainSide = 32f * CrestCell, MainDrop = 34f * CrestCell, FlankSide = 22f * CrestCell, FlankDrop = 34f * CrestCell, FlankOut = 25f * CrestCell, FlankShade = 0.74f;
    // 没有标识的牌子，两旁的小印贴着印脚
    private const float PlainDrop = 17f, PlainOut = 13f;
    // 别的兵种占到这么多才摆出来
    private const float ArmShare = 0.08f;
    // 交战的占到这么多才算整块在交战
    private const float WarShare = 0.1f;

    private enum Gait { Still, Walk, Flee, Shake, Jolt, Breathe, Float, Bob }

    private readonly struct Look
    {
        public readonly string Tone, Cloth, Back, Front;
        public readonly bool Glint;
        public readonly Gait Gait;

        public Look(string tone, string cloth, string back, string front, Gait gait = Gait.Still, bool glint = false)
        {
            Tone = tone;
            Cloth = cloth;
            Back = back;
            Front = front;
            Gait = gait;
            Glint = glint;
        }
    }

    // 动作 → 环色、染国色的一层、印后、印前、步态
    private static readonly Dictionary<Pose, Look> Looks = new()
    {
        [Pose.Camp] = new Look("bronze", "camp_cloth", "camp", null, Gait.Still, true),
        [Pose.Rest] = new Look("bronze", null, "rest", "fire", Gait.Breathe),
        [Pose.Refill] = new Look("bronze", "recruits_cloth", "recruits", null),
        [Pose.March] = new Look("bronze", "march_cloth", "march", "dust", Gait.Walk),
        [Pose.Hold] = new Look("azure", null, null, "wall", Gait.Still, true),
        [Pose.Retreat] = new Look("ash", "retreat_cloth", "retreat", "dust", Gait.Flee),
        [Pose.Sea] = new Look("sea", null, null, "hull", Gait.Float),
        [Pose.Fleet] = new Look("sea", null, null, "waves", Gait.Bob),
        [Pose.Gather] = new Look("bronze", "gather_cloth", "gather", "summon"),
        [Pose.Muster] = new Look("lacquer", null, "lance_red", null, Gait.Still, true),
        [Pose.Aid] = new Look("azure", null, "lance_azure", "dust", Gait.Walk),
        [Pose.Advance] = new Look("lacquer", null, "lance_red", "dust", Gait.Walk),
        [Pose.Host] = new Look("lacquer", "host_cloth", "host", "dust", Gait.Walk),
        [Pose.Siege] = new Look("azure", null, null, "siege", Gait.Jolt, true),
        [Pose.Fight] = new Look("lacquer", null, "clash", null, Gait.Shake)
    };

    // 大印下面的一枚兵种印
    private sealed class ArmSeal
    {
        public readonly Part Field = new(), Ring = new(), Emblem = new();
        // 离印心多远、边长(0 是不画)
        public Vector2 Off;
        public float Side;
    }

    private sealed class Counter
    {
        public RectTransform Root;
        // 有标识时国徽夹在两张网格中间，环和它上面的都挪到 Top 去；平时全在 Mesh
        public CorpsSealMesh Mesh, Top;
        public CorpsBadgeDisc Badge;
        public Part[] Whole, Under, Over;
        public CorpsIdentity.Crest Crest;
        public Sprite[] CrestReel;
        // 正下方的主力、左右两旁的别的兵种
        public readonly ArmSeal[] Arms = { new(), new(), new() };
        public float Scale => Crest == CorpsIdentity.Crest.None ? 1f : CrestScale;
        // 标识往两边伸出多宽
        public float Wing => Crest == CorpsIdentity.Crest.None ? SealHalf : LabelFrom - 1f;
        public float LabelFrom => Crest == CorpsIdentity.Crest.None ? CorpsMapRenderer.LabelFrom : LabelFromCrest;
        // 先后就是谁压着谁
        public readonly Part Cloth = new(), Back = new(), Frame = new() { Sliced = true }, Track = new() { Color = InkColor },
            Strength = new() { Color = StrengthColor }, Org = new() { Color = OrgColor },
            Emblazon = new(), Field = new(), Ring = new(), Emblem = new(), Glint = new(), Ahead = new();
        public Text Label;
        public float LabelWidth;
        // 上一回摆的：牌宽、两根条长、铭带在哪边(没变就不重摆)
        public float Width = -1f, StrengthBar = -1f, OrgBar = -1f, Face = 1f;
        public bool OrgLow, PlateLeft;
        public Color PlateColor;
        // 眼下的动作：各层的帧与错开的节拍
        public Sprite[] ClothReel, BackReel, AheadReel, GlintReel;
        public Gait Gait;
        public int Beat;
        // 平时的框与环；悬停、定位时换成金的
        public Sprite Plate, Hoop;
        public bool Gilded { get; private set; }
        // 改过、网格还没重建
        public bool Stale;

        public void Turn(Part part, Sprite sprite)
        {
            if (ReferenceEquals(part.Sprite, sprite)) return;
            part.Sprite = sprite;
            Stale = true;
        }

        public void Tint(Part part, Color color)
        {
            if (part.Color == color) return;
            part.Color = color;
            Stale = true;
        }

        public void Lay(Part part, float left, float low, float right, float high) =>
            Put(part, new Vector2(left + right, low + high) * 0.5f, new Vector2(right - left, high - low));

        public void Put(Part part, Vector2 center, Vector2 size)
        {
            if (part.Center == center && part.Size == size) return;
            part.Center = center;
            part.Size = size;
            Stale = true;
        }

        public void Gild(bool on)
        {
            Gilded = on;
            Turn(Frame, on ? Cut("plate_gold") : Plate);
            Turn(Ring, on ? Cut("ring_gold") : Hoop);
            Flush();
        }

        public void Flush()
        {
            if (!Stale) return;
            Stale = false;
            Mesh.SetVerticesDirty();
            if (Crest != CorpsIdentity.Crest.None) Top.SetVerticesDirty();
        }

        // 换标识：各层分到哪张网格，铭带重摆
        public void Bear(CorpsIdentity.Crest crest)
        {
            if (Crest == crest) return;
            Crest = crest;
            bool split = crest != CorpsIdentity.Crest.None;
            Mesh.Parts = split ? Under : Whole;
            Top.gameObject.SetActive(split);
            Badge.gameObject.SetActive(split);
            Width = -1f;
            Stale = true;
        }

        // 淡入淡出：不重建网格
        public void SetAlpha(float alpha)
        {
            Top.canvasRenderer.SetAlpha(alpha);
            Badge.canvasRenderer.SetAlpha(alpha);
            Mesh.canvasRenderer.SetAlpha(alpha);
            Label.canvasRenderer.SetAlpha(alpha);
        }
    }

    private static readonly string[] CrestNames =
    {
        null, "crest_huaxia", "crest_west", "crest_arabic", "crest_youmu", "crest_india", "crest_japan", "crest_aztec", "crest_ojibwe",
        "crest_other", "crest_crusade", "crest_order", "crest_papal", "crest_islam", null
    };

    // 各国的国徽，隔这么多秒重取(换旗、改朝)
    private const float BadgeKeep = 2f;
    private static readonly Dictionary<long, (Kingdom kingdom, Sprite badge, float at)> Badges = new();

    private static Sprite BadgeOf(Kingdom kingdom)
    {
        float now = Time.unscaledTime;
        if (Badges.TryGetValue(kingdom.id, out var known) && ReferenceEquals(known.kingdom, kingdom) && known.badge != null && now - known.at < BadgeKeep) return known.badge;
        Sprite badge = KingdomFlagSystem.BadgeIcon(kingdom);
        Badges[kingdom.id] = (kingdom, badge, now);
        return badge;
    }

    private static readonly Dictionary<long, (Sprite badge, float at)> HouseBadges = new();

    private static Sprite HouseBadge(long house)
    {
        float now = Time.unscaledTime;
        if (HouseBadges.TryGetValue(house, out var known) && known.badge != null && now - known.at < BadgeKeep) return known.badge;
        Sprite badge = KingdomFlagSystem.HouseIcon(house);
        HouseBadges[house] = (badge, now);
        return badge;
    }

    // 大图里的一条帧(单张的就是一帧)
    private static readonly Dictionary<string, Sprite[]> Reels = new(StringComparer.Ordinal);
    private static readonly Sprite[] NoReel = new Sprite[0];

    private static Sprite[] Reel(string name)
    {
        if (name == null) return NoReel;
        if (Reels.TryGetValue(name, out Sprite[] made) && made[0] != null) return made;
        Sprite sheet = SpriteTextureLoader.getSprite(CorpsSealSheet.Picture);
        if (sheet == null || !CorpsSealSheet.Places.TryGetValue(name, out var place)) return NoReel;
        sheet.texture.filterMode = FilterMode.Point;
        // 铭带小框是九宫格，边距 3
        Vector4 border = name.StartsWith("plate_", StringComparison.Ordinal) ? new Vector4(3f, 3f, 3f, 3f) : Vector4.zero;
        var frames = new Sprite[place.frames];
        for (int i = 0; i < frames.Length; i++)
            frames[i] = Sprite.Create(sheet.texture,
                new Rect(sheet.rect.x + place.x + i * place.side, sheet.rect.y + CorpsSealSheet.Height - place.y - place.side, place.side, place.side),
                new Vector2(0.5f, 0.5f), sheet.pixelsPerUnit, 0, SpriteMeshType.FullRect, border);
        return Reels[name] = frames;
    }

    private static Sprite Cut(string name)
    {
        Sprite[] reel = Reel(name);
        return reel.Length > 0 ? reel[0] : White;
    }

    private static readonly Dictionary<CorpsArmSystem.Arm, string> ArmNames = new();

    private static Sprite ArmEmblem(CorpsArmSystem.Arm arm)
    {
        if (!ArmNames.TryGetValue(arm, out string name)) ArmNames[arm] = name = "arm_" + arm.ToString().ToLowerInvariant();
        return Cut(name);
    }

    // 各档战船的器物、开火的样子：楼船、帆舰、铁甲、现代
    private static readonly string[] ShipNames = { "ship_0", "ship_1", "ship_2", "ship_3" }, GunNames = { "gun_0", "gun_1", "gun_2", "gun_3" };

    private static int ShipTier(Kingdom kingdom)
    {
        float tier = kingdom?.data == null ? 1f : NavySystem.Tier(kingdom);
        return tier >= 4f ? 3 : tier >= 2.5f ? 2 : tier >= 1.5f ? 1 : 0;
    }

    private static Sprite ShipEmblem(Kingdom kingdom) => Cut(ShipNames[ShipTier(kingdom)]);

    // 舰队的环色：护航、封锁朱漆，巡逻石青，败退铁灰，别的海青
    private static string FleetTone(string task) => task switch
    {
        "escort" or "blockade" => "lacquer",
        "patrol" => "azure",
        "retreat" => "ash",
        _ => "sea"
    };

    // 一块兵牌上几支军合起来在做什么
    private static Pose PoseOf(CounterGroup group)
    {
        for (int i = group.Poses.Length - 1; i >= (int)Pose.Muster; i--)
            if (group.Poses[i] > 0f && group.Poses[i] >= group.Strength * WarShare) return (Pose)i;
        int best = 0;
        for (int i = 1; i < (int)Pose.Muster; i++)
            if (group.Poses[i] > group.Poses[best]) best = i;
        return (Pose)best;
    }

    private static RectTransform NewBox(Transform parent, string name)
    {
        var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        rect.anchorMin = rect.anchorMax = Vector2.zero;
        rect.sizeDelta = Vector2.zero;
        return rect;
    }

    // 新做一块兵牌(用完的收进 Spare 再用，见 PlateView)
    private static Counter NewCounter()
    {
        var go = new GameObject("CorpsCounter", typeof(RectTransform));
        go.transform.SetParent(_root, false);
        var counter = new Counter { Root = go.GetComponent<RectTransform>() };
        // 底色块也取自大图，和别的层同一张
        counter.Track.Sprite = counter.Strength.Sprite = counter.Org.Sprite = Cut("white");
        counter.Field.Sprite = Cut("field");
        var under = new List<Part> { counter.Cloth, counter.Back, counter.Frame, counter.Track, counter.Strength, counter.Org, counter.Emblazon, counter.Field };
        // 兵种印压着城垛、船身；两旁的小印先画，主力的压在上面
        var over = new List<Part> { counter.Ring, counter.Emblem, counter.Glint, counter.Ahead };
        for (int i = counter.Arms.Length - 1; i >= 0; i--)
        {
            ArmSeal arm = counter.Arms[i];
            arm.Field.Sprite = counter.Field.Sprite;
            arm.Emblem.Color = Shade(Color.white, i);
            over.Add(arm.Field);
            over.Add(arm.Ring);
            over.Add(arm.Emblem);
        }
        counter.Under = under.ToArray();
        counter.Over = over.ToArray();
        under.AddRange(over);
        counter.Whole = under.ToArray();
        Texture sheet = counter.Field.Sprite.texture;
        counter.Mesh = CorpsSealMesh.Create(go.transform, sheet, counter.Whole);
        counter.Badge = CorpsBadgeDisc.Create(go.transform);
        counter.Top = CorpsSealMesh.Create(go.transform, sheet, counter.Over);
        counter.Badge.gameObject.SetActive(false);
        counter.Top.gameObject.SetActive(false);
        counter.Label = NewText(go.transform, 10);
        return counter;
    }

    // 主力的印照原样，两旁的压暗
    private static Color Shade(Color color, int arm) =>
        arm == 0 ? color : new Color(color.r * FlankShade, color.g * FlankShade, color.b * FlankShade, color.a);

    // 大印下面摆哪几枚兵种印：有标识的主力在正下方；别的兵种取兵最多的两样排两旁
    private static void SeatArms(Counter counter, string tone, Color color, CorpsArmSystem.Arm main, float[] arms, bool badged)
    {
        int second = -1, third = -1;
        float total = 0f;
        if (arms != null)
        {
            foreach (float men in arms) total += men;
            for (int i = 0; i < arms.Length; i++)
            {
                if (i == (int)main || arms[i] <= 0f || arms[i] < total * ArmShare) continue;
                if (second < 0 || arms[i] > arms[second]) (second, third) = (i, second);
                else if (third < 0 || arms[i] > arms[third]) third = i;
            }
        }
        bool crested = counter.Crest != CorpsIdentity.Crest.None;
        Sprite ring = Cut("ring_" + tone);
        for (int i = 0; i < counter.Arms.Length; i++)
        {
            ArmSeal seal = counter.Arms[i];
            int arm = i == 0 ? badged ? (int)main : -1 : i == 1 ? second : third;
            float side = arm < 0 ? 0f : i == 0 ? MainSide : FlankSide;
            Vector2 off = i == 0 ? new Vector2(0f, -MainDrop)
                : new Vector2((crested ? FlankOut : PlainOut) * (i == 1 ? -1f : 1f), -(crested ? FlankDrop : PlainDrop));
            if (seal.Side != side || seal.Off != off)
            {
                seal.Side = side;
                seal.Off = off;
                counter.Stale = true;
            }
            if (side <= 0f) continue;
            counter.Turn(seal.Ring, ring);
            counter.Turn(seal.Emblem, ArmEmblem((CorpsArmSystem.Arm)arm));
            counter.Tint(seal.Field, Shade(color, i));
            counter.Tint(seal.Ring, Shade(Color.white, i));
        }
    }

    // 兵牌上的国色、字与两根条；字长时加宽，条随之拉长。tone 空着就用这个动作的环色，plate 空着铭带与环同色；
    // heading：往左去 -1、往右去 1、不往哪去 0。返回印心左边、右边各伸出多宽
    private static (float left, float right) FillCounter(Counter counter, Pose pose, string tone, string plate, Sprite emblem, Kingdom kingdom,
        string label, float strength, float org, int heading, long face, CorpsIdentity.Crest crest = CorpsIdentity.Crest.None,
        CorpsArmSystem.Arm main = default, float[] arms = null, long house = -1L)
    {
        counter.Bear(crest);
        Look look = Looks[pose];
        tone ??= look.Tone;
        Color color = KingdomColor(kingdom);
        if (counter.PlateColor != color)
        {
            counter.PlateColor = color;
            counter.Tint(counter.Field, color);
            counter.Tint(counter.Cloth, color);
        }
        counter.Plate = Cut("plate_" + (plate ?? tone));
        counter.Hoop = Cut("ring_" + tone);
        counter.CrestReel = Reel(CrestNames[(int)crest]);
        // 国徽还没画好的，印心照旧画兵种
        Sprite badge = crest == CorpsIdentity.Crest.None ? null : crest == CorpsIdentity.Crest.House ? HouseBadge(house) : BadgeOf(kingdom);
        if (crest != CorpsIdentity.Crest.None) counter.Badge.Set(badge, BadgeRadius);
        SeatArms(counter, tone, color, main, arms, badge != null);
        counter.Turn(counter.Emblem, badge != null ? null : emblem);
        counter.ClothReel = Reel(look.Cloth);
        counter.BackReel = Reel(look.Back);
        counter.AheadReel = Reel(look.Front);
        counter.GlintReel = look.Glint ? Reel("glint") : NoReel;
        counter.Gait = look.Gait;
        counter.Beat = BeatOf(face);

        label = EmpireCraft.Scripts.HelperFunc.NameGap.Hide(label);
        if (counter.Label.text != label)
        {
            counter.Label.text = label;
            counter.LabelWidth = counter.Label.preferredWidth;
        }
        float from = SealHalf + counter.LabelFrom, width = from + 6f + Mathf.Max(LeastLabel, Mathf.Ceil(counter.LabelWidth));
        bool plateLeft = heading > 0;
        float barFrom = plateLeft ? 4f : from, bar = width - from - 4f;
        float low = SealHalf - PlateHeight * 0.5f, barAt = low + 2.5f;
        if (counter.Width != width || counter.PlateLeft != plateLeft)
        {
            counter.Width = width;
            counter.PlateLeft = plateLeft;
            counter.StrengthBar = counter.OrgBar = -1f;
            counter.Root.sizeDelta = new Vector2(width, SealSide);
            float seal = plateLeft ? width - SealHalf : SealHalf;
            Vector2 middle = new(seal, SealHalf), wide = new Vector2(56f, 56f) * SealPixel;
            // 旗、尘的帧是 56 像素的大框(印占正中一半)
            counter.Put(counter.Cloth, middle, wide);
            counter.Put(counter.Back, middle, wide);
            counter.Put(counter.Ahead, middle, wide);
            counter.Lay(counter.Frame, plateLeft ? 0f : seal, low, plateLeft ? seal : width, low + PlateHeight);
            Place(counter.Label.rectTransform, Vector2.zero, Vector2.zero, new Vector2(barFrom, low + 7f),
                new Vector2(width, low + PlateHeight - 0.5f));
            counter.Lay(counter.Track, barFrom, barAt, barFrom + bar, barAt + 4.5f);
        }
        float facing = heading < 0 ? -1f : 1f;
        if (counter.Face != facing)
        {
            counter.Face = facing;
            counter.Cloth.Flip = counter.Back.Flip = counter.Ahead.Flip = counter.Emblem.Flip = facing < 0f;
            counter.Stale = true;
        }
        // 条长取到半个像素
        float strengthBar = Mathf.Round(bar * strength * 2f) * 0.5f, orgBar = Mathf.Round(bar * org * 2f) * 0.5f;
        if (counter.StrengthBar != strengthBar)
        {
            counter.StrengthBar = strengthBar;
            counter.Lay(counter.Strength, barFrom, barAt + 2.5f, barFrom + strengthBar, barAt + 4.5f);
        }
        if (counter.OrgBar != orgBar)
        {
            counter.OrgBar = orgBar;
            counter.Lay(counter.Org, barFrom, barAt, barFrom + orgBar, barAt + 2f);
        }
        bool tired = org < 0.3f;
        if (counter.OrgLow != tired)
        {
            counter.OrgLow = tired;
            counter.Tint(counter.Org, tired ? OrgLowColor : OrgColor);
        }
        Animate(counter, _sealTick);
        counter.Gild(false);
        return plateLeft ? (width - SealHalf, SealHalf) : (SealHalf, width - SealHalf);
    }

    // 各块错开的节拍
    private static int BeatOf(long id) => (int)((unchecked((ulong)id * 0x9E3779B97F4A7C15UL) >> 40) % 24);

    private static void Show(Image image, Sprite sprite)
    {
        if (image.sprite != sprite) image.sprite = sprite;
    }

    // 换到第几拍；两次重排之间也照样换(见 HostLateUpdate)
    private static int _sealTick, _markerCount;

    private static void AnimateSeals()
    {
        int tick = Mathf.FloorToInt(Time.unscaledTime * SealFps);
        if (tick == _sealTick) return;
        _sealTick = tick;
        foreach (PlateView view in Views) Animate(view.Counter, tick);
        for (int i = 0; i < _markerCount && i < Markers.Count; i++) Animate(Markers[i], tick);
        if (_arrows != null) _arrows.Flow(tick / SealFps);
    }

    private static void Animate(Counter counter, int tick)
    {
        int frame = Mathf.Abs(tick + counter.Beat);
        counter.Turn(counter.Cloth, FrameOf(counter.ClothReel, frame));
        counter.Turn(counter.Back, FrameOf(counter.BackReel, frame));
        counter.Turn(counter.Ahead, FrameOf(counter.AheadReel, frame));
        counter.Turn(counter.Glint, FrameOf(counter.GlintReel, frame));
        Vector2 sway = Sway(counter.Gait, frame) * SealPixel;
        sway.x *= counter.Face;
        Vector2 body = new Vector2(counter.PlateLeft ? counter.Width - SealHalf : SealHalf, SealHalf) + sway, side = new(SealSide, SealSide);
        counter.Put(counter.Field, body, side);
        counter.Put(counter.Ring, body, side);
        counter.Put(counter.Emblem, body, side);
        counter.Put(counter.Glint, body, side);
        foreach (ArmSeal arm in counter.Arms)
        {
            Vector2 at = body + arm.Off, size = new(arm.Side, arm.Side);
            counter.Put(arm.Field, at, size);
            counter.Put(arm.Ring, at, size);
            counter.Put(arm.Emblem, at, size);
        }
        if (counter.Crest != CorpsIdentity.Crest.None)
        {
            counter.Turn(counter.Emblazon, FrameOf(counter.CrestReel, 0));
            counter.Put(counter.Emblazon, body - new Vector2(0f, CrestDrop), new Vector2(CrestSide, CrestSide));
            if (counter.Badge.rectTransform.anchoredPosition != body) counter.Badge.rectTransform.anchoredPosition = body;
        }
        else counter.Turn(counter.Emblazon, null);
        counter.Flush();
    }

    private static Sprite FrameOf(Sprite[] reel, int frame) => reel == null || reel.Length == 0 ? null : reel[frame % reel.Length];

    private static void Play(Image image, Sprite[] reel, int frame)
    {
        bool shown = reel != null && reel.Length > 0;
        if (image.gameObject.activeSelf != shown) image.gameObject.SetActive(shown);
        if (shown) Show(image, reel[frame % reel.Length]);
    }

    private static readonly int[] StepUp = { 0, 1, 2, 1, 0, 0 };

    // 印这一拍偏多少(原图像素，x 朝着去的方向)：行军一步一颠，溃退跌撞，接战碰剑时一震，守城挨箭时一跳，休整、坐船轻轻起伏
    private static Vector2 Sway(Gait gait, int frame)
    {
        float wave = Mathf.Sin(frame / 24f * 2f * Mathf.PI);
        return gait switch
        {
            Gait.Walk => new Vector2(0f, StepUp[frame % 6]),
            Gait.Flee => new Vector2(frame % 4 < 2 ? 0f : -1f, frame % 4 is 1 or 2 ? 1f : 0f),
            Gait.Shake => new Vector2(frame % 12 is 6 or 8 ? 1f : frame % 12 == 7 ? -1f : 0f, 0f),
            Gait.Jolt => new Vector2(0f, frame % 8 == 5 ? 1f : 0f),
            Gait.Breathe => new Vector2(0f, Mathf.Round(wave * 0.6f)),
            Gait.Float => new Vector2(0f, 3f + Mathf.Round(wave)),
            Gait.Bob => new Vector2(0f, Mathf.Round(wave)),
            _ => Vector2.zero
        };
    }
}
