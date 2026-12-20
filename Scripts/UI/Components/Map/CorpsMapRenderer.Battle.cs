using System.Collections.Generic;
using EmpireCraft.Scripts.GeneralSystems;
using UnityEngine;
using UnityEngine.UI;

namespace EmpireCraft.Scripts.UI.Components;

// 交战铭牌(参考稿 2026-12-21 用户认可；玩家要求"至少体现出他们在打仗，还有动画")，与兵牌同一套印、铭带、大图：
//   · 两头各一枚小印：左边攻方，朱环举剑；右边守方，石青环立盾；印面是各自的国色。海战换成各国那一档的船；
//   · 牌顶：陆战双剑相击迸火星；海战两船对轰，楼船那时没有炮，射火箭(各画各国的船)；
//   · 牌上一行战役名，下面占领条：陆战分十格，是这座城被占了几成，海战不分格，是本月胜算。交界处冒火星，
//     人字朝被压的一边推，交界跟着一进一退，占上风的那枚印反光；相持时两边顶在一处。几成、占了几块地写在悬停提示里
public static partial class CorpsMapRenderer
{
    // 牌高；小印的边长(原图大小)；牌顶的画伸出牌子多高(帧是 56 像素的大框)；牌子摆在交战地块下面多远
    private const float MarkerHeight = 26f, MedalSide = 28f, DuelRise = 33f, GunRise = 31f, BattleBelow = 36f;
    // 两枚小印之间至少多宽；字两边留多少
    private const float LeastBody = 64f, TitleRoom = 6f;
    // 占领条：下沿、高；两头伸进小印底下多少
    private const float BarLow = 4f, BarHigh = 6f, BarTuck = 4f;
    private const int MarkerCells = 10, MarkerChevrons = 3;
    // 海战胜算离一半这么多才算占上风
    private const float NavalEdge = 0.05f;

    private static readonly Color BandColor = new Color32(122, 44, 32, 255), SeaBandColor = new Color32(28, 66, 88, 255),
        TickColor = new Color32(255, 226, 140, 255), CellColor = new Color32(15, 13, 10, 150), ShineColor = new Color32(255, 255, 255, 60),
        ShadeColor = new Color32(0, 0, 0, 70);

    private sealed class Medal
    {
        public RectTransform Box;
        public Image Field, Ring, Emblem, Glint;
    }

    private sealed class Marker
    {
        public RectTransform Root;
        public Image Above, Facing, Swell, Frame, Band, Attacker, Defender, Tick, Flare;
        public readonly Image[] Fixed = new Image[4];
        public readonly Image[] Cells = new Image[MarkerCells - 1], Chevrons = new Image[MarkerChevrons];
        public Medal Left, Right;
        public Text Title;
        public float TitleWidth, Width = -1f;
        // 眼下画的：交界在哪、谁占上风(1 攻方、0 相持、-1 守方)、是不是海战、错开的节拍
        public float Split;
        public int Trend, Beat;
        public bool Naval;
        public Sprite[] AboveReel = NoReel, FacingReel = NoReel;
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

    private static Image NewPart(Transform parent, string name, Color color, string picture = "white")
    {
        Image image = NewImage(parent, name, color);
        image.sprite = Cut(picture);
        image.rectTransform.anchorMin = image.rectTransform.anchorMax = Vector2.zero;
        return image;
    }

    private static Image NewPicture(Transform parent, string name, float side, string picture)
    {
        Image image = NewPart(parent, name, Color.white, picture);
        image.rectTransform.sizeDelta = new Vector2(side, side);
        return image;
    }

    private static Medal NewMedal(Transform parent, string tone, float face)
    {
        var medal = new Medal { Box = NewBox(parent, "Medal") };
        medal.Field = NewPicture(medal.Box, "Field", MedalSide, "field");
        medal.Ring = NewPicture(medal.Box, "Ring", MedalSide, "ring_" + tone);
        medal.Emblem = NewPicture(medal.Box, "Emblem", MedalSide, "side_sword");
        medal.Emblem.rectTransform.localScale = new Vector3(face, 1f, 1f);
        medal.Glint = NewPicture(medal.Box, "Glint", MedalSide, "glint");
        return medal;
    }

    private static Marker GetMarker(int index)
    {
        while (Markers.Count <= index)
        {
            var go = new GameObject("CorpsBattle", typeof(RectTransform));
            go.transform.SetParent(_root, false);
            Transform root = go.transform;
            var marker = new Marker { Root = go.GetComponent<RectTransform>() };
            marker.Above = NewPicture(root, "Above", 56f, "duel");
            // 对面那条船是同一套图左右翻过来
            marker.Facing = NewPicture(root, "Facing", 56f, "gun_0");
            marker.Facing.rectTransform.localScale = new Vector3(-1f, 1f, 1f);
            marker.Swell = NewPicture(root, "Swell", 56f, "swell");
            marker.Frame = NewFrame(root, Cut("plate_bronze"));
            marker.Band = NewPart(root, "Band", BandColor);
            marker.Fixed[0] = NewPart(root, "Rule", InkColor);
            marker.Fixed[1] = NewPart(root, "Track", InkColor);
            marker.Attacker = NewPart(root, "Attacker", Color.gray);
            marker.Defender = NewPart(root, "Defender", Color.gray);
            marker.Fixed[2] = NewPart(root, "Shine", ShineColor);
            marker.Fixed[3] = NewPart(root, "Shade", ShadeColor);
            for (int i = 0; i < marker.Cells.Length; i++) marker.Cells[i] = NewPart(root, "Cell", CellColor);
            for (int i = 0; i < marker.Chevrons.Length; i++) marker.Chevrons[i] = NewPicture(root, "Chevron", 12f, "chevron");
            marker.Tick = NewPart(root, "Tick", TickColor);
            marker.Flare = NewPicture(root, "Flare", 14f, "flare");
            marker.Left = NewMedal(root, "lacquer", 1f);
            marker.Right = NewMedal(root, "azure", -1f);
            marker.Title = NewText(root, 10);
            marker.Title.alignment = TextAnchor.MiddleCenter;
            marker.Title.color = PieceColor;
            Markers.Add(marker);
        }
        return Markers[index];
    }

    private static void SetTitle(Marker marker, string title)
    {
        title = EmpireCraft.Scripts.HelperFunc.NameGap.Hide(title);
        if (marker.Title.text == title) return;
        marker.Title.text = title;
        marker.TitleWidth = marker.Title.preferredWidth;
    }

    private static void Lay(Image image, float left, float low, float right, float high) =>
        Place(image.rectTransform, Vector2.zero, Vector2.zero, new Vector2(left, low), new Vector2(right, high));

    // 牌宽变了才重摆的
    private static void LayMarker(Marker marker, float width)
    {
        marker.Width = width;
        marker.Root.sizeDelta = new Vector2(width, MarkerHeight);
        float left = MedalSide * 0.5f, right = width - left, from = BarFrom, to = width - BarFrom;
        Lay(marker.Frame, left, 0f, right, MarkerHeight);
        Lay(marker.Band, left + 2f, 12f, right - 2f, MarkerHeight - 2f);
        Lay(marker.Fixed[0], left + 2f, 11f, right - 2f, 12f);
        Lay(marker.Fixed[1], from - BarTuck, BarLow - 1f, to + BarTuck, BarLow + BarHigh + 1f);
        Lay(marker.Fixed[2], from - BarTuck, BarLow + BarHigh - 1f, to + BarTuck, BarLow + BarHigh);
        Lay(marker.Fixed[3], from - BarTuck, BarLow, to + BarTuck, BarLow + 1f);
        for (int i = 0; i < marker.Cells.Length; i++)
        {
            float at = from + (to - from) * (i + 1) / MarkerCells;
            Lay(marker.Cells[i], at - 0.5f, BarLow, at + 0.5f, BarLow + BarHigh);
        }
        Place(marker.Title.rectTransform, Vector2.zero, Vector2.zero, new Vector2(left, 12f), new Vector2(right, MarkerHeight - 2f));
        marker.Above.rectTransform.anchoredPosition = marker.Facing.rectTransform.anchoredPosition =
            marker.Swell.rectTransform.anchoredPosition = new Vector2(width * 0.5f, 0f);
    }

    // 占领条两头离牌边多远
    private const float BarFrom = MedalSide - 1f;

    // key：哪一仗(动画按它错开)；share：占领条左边几成；trend：1 攻方占上风、0 相持、-1 守方占上风。返回牌宽
    private static float FillMarker(Marker marker, long key, Kingdom attacker, Kingdom defender, float share, int trend, bool naval)
    {
        float width = Mathf.Max(LeastBody, Mathf.Ceil(marker.TitleWidth) + TitleRoom) + MedalSide * 2f;
        if (marker.Width != width) LayMarker(marker, width);
        SetFrame(marker.Frame, Cut("plate_bronze"));
        marker.Band.color = naval ? SeaBandColor : BandColor;
        marker.Left.Field.color = marker.Attacker.color = KingdomColor(attacker);
        marker.Right.Field.color = marker.Defender.color = KingdomColor(defender);
        Show(marker.Left.Emblem, naval ? ShipEmblem(attacker) : Cut("side_sword"));
        Show(marker.Right.Emblem, naval ? ShipEmblem(defender) : Cut("side_shield"));
        marker.AboveReel = naval ? Reel(GunNames[ShipTier(attacker)]) : Reel("duel");
        marker.FacingReel = naval ? Reel(GunNames[ShipTier(defender)]) : NoReel;
        marker.Above.rectTransform.anchoredPosition = new Vector2(width * 0.5f, MarkerHeight + (naval ? GunRise : DuelRise) - 28f);
        marker.Facing.rectTransform.anchoredPosition = marker.Swell.rectTransform.anchoredPosition = marker.Above.rectTransform.anchoredPosition;
        foreach (Image cell in marker.Cells)
            if (cell.gameObject.activeSelf == naval) cell.gameObject.SetActive(!naval);
        marker.Naval = naval;
        marker.Trend = trend;
        marker.Beat = BeatOf(key);
        // 占了一点也露出一线
        marker.Split = BarFrom + Mathf.Max(share > 0f ? 2f : 0f, Mathf.Round((width - BarFrom * 2f) * Mathf.Clamp01(share)));
        Animate(marker, _sealTick);
        return width;
    }

    // 海战看本月胜算
    private static int NavalTrend(float ratio) => ratio > 0.5f + NavalEdge ? 1 : ratio < 0.5f - NavalEdge ? -1 : 0;

    // 交界这一拍往前顶多少：占上风的往对面压，相持的来回顶
    private static readonly int[] LungeOn = { 0, 0, 1, 2, 3, 3, 3, 2, 1, 1, 0, 0 }, LungeHeld = { 0, 1, 1, 1, 0, 0, 0, -1, -1, -1, 0, 0 };

    private static void Animate(Marker marker, int tick)
    {
        int frame = Mathf.Abs(tick + marker.Beat), beat = frame % 12;
        Play(marker.Above, marker.AboveReel, frame);
        // 对面的船错开半圈：一来一回
        Play(marker.Facing, marker.FacingReel, frame + 12);
        Play(marker.Swell, marker.Naval ? Reel("swell") : NoReel, frame);

        float from = BarFrom, to = marker.Width - BarFrom, middle = BarLow + BarHigh * 0.5f;
        float split = Mathf.Clamp(marker.Split + (marker.Trend == 0 ? LungeHeld[beat] : LungeOn[beat] * marker.Trend), from, to);
        Lay(marker.Attacker, from - BarTuck, BarLow, split, BarLow + BarHigh);
        Lay(marker.Defender, split, BarLow, to + BarTuck, BarLow + BarHigh);
        Lay(marker.Tick, split - 1f, BarLow - 1f, split + 1f, BarLow + BarHigh + 1f);
        // 顶得最狠的几拍冒火星
        bool spark = beat is >= 3 and <= 6;
        if (marker.Flare.gameObject.activeSelf != spark) marker.Flare.gameObject.SetActive(spark);
        if (spark)
        {
            Show(marker.Flare, Reel("flare") is { Length: > 3 } reel ? reel[beat - 3] : White);
            marker.Flare.rectTransform.anchoredPosition = new Vector2(split, middle);
        }
        for (int i = 0; i < marker.Chevrons.Length; i++)
        {
            (float at, float face, float seen) = ChevronAt(marker, i, beat / 12f);
            Image chevron = marker.Chevrons[i];
            bool shown = seen > 0.02f && at > from - 2f && at < to + 2f;
            if (chevron.gameObject.activeSelf != shown) chevron.gameObject.SetActive(shown);
            if (!shown) continue;
            chevron.rectTransform.anchoredPosition = new Vector2(at, middle);
            chevron.rectTransform.localScale = new Vector3(face, 1f, 1f);
            chevron.color = new Color(1f, 1f, 1f, seen);
        }
        // 剑碰上时两枚印各往外一震
        float bump = beat is 6 or 7 ? 1f : 0f;
        marker.Left.Box.anchoredPosition = new Vector2(MedalSide * 0.5f - bump, MarkerHeight * 0.5f);
        marker.Right.Box.anchoredPosition = new Vector2(marker.Width - MedalSide * 0.5f + bump, MarkerHeight * 0.5f);
        Play(marker.Left.Glint, marker.Trend > 0 ? Reel("glint") : NoReel, frame);
        Play(marker.Right.Glint, marker.Trend < 0 ? Reel("glint") : NoReel, frame);
    }

    // 第几个人字这一拍在哪、朝哪边、多浓：占上风的一边三个接着推过交界；相持时两边各一个往交界顶
    private static (float at, float face, float seen) ChevronAt(Marker marker, int index, float beat)
    {
        if (marker.Trend != 0)
        {
            float along = Mathf.Repeat(beat + index / (float)MarkerChevrons, 1f);
            return (marker.Split + marker.Trend * (along * 26f - 20f), marker.Trend, Mathf.Clamp01(Mathf.Min(along, 1f - along) * 4f));
        }
        if (index > 1) return (0f, 1f, 0f);
        float side = index == 0 ? -1f : 1f;
        return (marker.Split + side * (12f - beat * 9f), -side, Mathf.Clamp01(beat * 3f));
    }
}
