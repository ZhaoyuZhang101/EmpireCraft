using System;
using System.Collections.Generic;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 整图画布的笔触(见 ColorZone)：
//   · 挨着的两方压暗之后太像，编号靠后的一方明暗错开一档(错开了就一直用着，免得来回变色)；
//   · 国界往里几格逐渐加深；国家、帝国图层上城界是淡虚线。
public static partial class SmoothBorders
{
    // 平常往里加深 4 格；国色只在边界晕开的风格伸到 8 格(至多一块地：国界变了只重涂周围一圈块)
    private const int GlowNear = 4, GlowFar = ZoneSize, GlowSide = ZoneSize + GlowFar * 2;
    private static int _toneVersion;
    private const float ToneSeconds = 15f, ToneClash = 46f;
    private static readonly float[] ToneSteps = { 0f, 0.1f, -0.09f, 0.18f };
    // 离国界(正交 2、斜 3 为一步)越远越淡；0 是界上没画线的那一侧
    private static readonly float[] GlowDepth = { 0.36f, 0.33f, 0.3f, 0.25f, 0.2f, 0.15f, 0.1f, 0.06f, 0.03f };

    private static readonly Dictionary<IMetaObject, int> OwnerTones = new();
    private static readonly HashSet<long> TonePairs = new(EmpireCraft.Scripts.HelperFunc.PackedKeyComparer.Instance);
    private static readonly Dictionary<int, List<int>> ToneNear = new();
    private static float _toneAt = -100f;

    // 眼下的图层是按各方国色画的(不是热力图)
    internal static bool Toned => World.world?.getCachedMapMetaAsset() is MetaTypeAsset layer && Smoothable(layer) && !LegendColored(layer);

    // 颜色就是图例上的几色(热力图、AI 势力)：照原样涂，不压暗、不错开明暗，图上的颜色同图例对得上
    private static bool LegendColored(MetaTypeAsset layer) =>
        layer != null && (layer.map_mode == MetaTypeExtension.AiRealm || LegendLayers.Owns(layer));

    private static float ToneShift(IMetaObject meta) =>
        meta != null && OwnerTones.TryGetValue(meta, out int step) ? ToneSteps[step] : 0f;

    // 一块地眼下显示的国色(城市精细图拿它打底)；不归这里画的图层返回 false
    internal static bool DisplayTint(TileZone zone, out Color32 tint)
    {
        tint = default;
        IMetaObject meta = DisplayMeta(zone);
        ColorAsset color = SafeColor(meta);
        if (color == null) return false;
        tint = color.getColorBorderInsideAlpha32();
        if (!LegendColored(World.world?.getCachedMapMetaAsset())) tint = MapTone.Nation(tint, ToneShift(meta));
        return true;
    }

    // 每隔一阵重看一遍谁和谁挨着；明暗变了的几方重涂
    private static void ToneTick()
    {
        if (Time.unscaledTime - _toneAt < ToneSeconds) return;
        using var timing = FrameProfiler.Measure("画布·错开明暗");
        SeparateTones(true);
    }

    private static int ToneOwnerAt(int zone) => _zoneShade[zone] != 0 ? _zoneShade[zone] : _zoneFill[zone];

    private static void SeparateTones(bool repaint)
    {
        _toneAt = Time.unscaledTime;
        if (LegendColored(_canvasLayer)) return;
        TonePairs.Clear();
        ToneNear.Clear();
        for (int zy = 0; zy < _zonesY; zy++)
        for (int zx = 0; zx < _zonesX; zx++)
        {
            int owner = ToneOwnerAt(zy * _zonesX + zx);
            if (owner == 0) continue;
            if (zx + 1 < _zonesX) Pair(owner, ToneOwnerAt(zy * _zonesX + zx + 1));
            if (zy + 1 < _zonesY) Pair(owner, ToneOwnerAt((zy + 1) * _zonesX + zx));
        }
        HashSet<int> changed = null;
        for (int owner = 1; owner < OwnerTable.Count; owner++)
        {
            if (!ToneNear.TryGetValue(owner, out List<int> near)) continue;
            IMetaObject meta = OwnerTable[owner];
            OwnerTones.TryGetValue(meta, out int current);
            int step = ToneFor(meta, near, current);
            if (step == current) continue;
            OwnerTones[meta] = step;
            (changed ??= new HashSet<int>()).Add(owner);
        }
        if (!repaint || changed == null) return;
        MarkGpuOwners();
        for (int id = 0; id < _zoneShade.Length; id++)
            if (changed.Contains(ToneOwnerAt(id))) CanvasDirty.Add(id);
    }

    private static void MarkGpuOwners()
    {
#if !EC_SERVER
        _gpuOwnerAll = true;
#endif
    }

    private static void Pair(int a, int b)
    {
        if (b == 0 || a == b) return;
        int low = Math.Min(a, b), high = Math.Max(a, b);
        if (!TonePairs.Add(((long)low << 32) | (uint)high)) return;
        // 只记编号靠前的邻居：前面的先定，后面的让
        if (!ToneNear.TryGetValue(high, out List<int> list)) ToneNear[high] = list = new List<int>();
        list.Add(low);
    }

    // 眼下这一档不撞就不动；撞了挑头一个不撞的，都撞挑差得最远的
    private static int ToneFor(IMetaObject meta, List<int> near, int current)
    {
        ColorAsset asset = SafeColor(meta);
        if (asset == null) return 0;
        Color32 raw = asset.getColorBorderInsideAlpha32();
        float currentGap = ToneGap(raw, current, near);
        if (currentGap >= ToneClash) return current;
        int best = current;
        float bestGap = currentGap;
        for (int step = 0; step < ToneSteps.Length; step++)
        {
            float gap = ToneGap(raw, step, near);
            if (gap >= ToneClash) return step;
            if (gap <= bestGap + 1f) continue;
            best = step;
            bestGap = gap;
        }
        return best;
    }

    private static float ToneGap(Color32 raw, int step, List<int> near)
    {
        Color32 mine = MapTone.Nation(raw, ToneSteps[step]);
        float gap = float.MaxValue;
        foreach (int other in near)
        {
            ColorAsset asset = SafeColor(OwnerTable[other]);
            if (asset == null) continue;
            Color32 theirs = MapTone.Nation(asset.getColorBorderInsideAlpha32(), ToneShift(OwnerTable[other]));
            float dr = mine.r - theirs.r, dg = mine.g - theirs.g, db = mine.b - theirs.b;
            gap = Mathf.Min(gap, Mathf.Sqrt(2f * dr * dr + 4f * dg * dg + 3f * db * db));
        }
        return gap;
    }

    // 这块地各格离国界多近(写进本线程的 Scratch.GlowZone，0 = 不加深)；周围全归一方(大多数块)返回 false，不用算
    private static bool MeasureGlow(int zx, int zy)
    {
        bool wash = MapTone.Style.core < 1f;
        int GlowReach = wash ? GlowFar : GlowNear, GlowSide = ZoneSize + GlowReach * 2;
        int x0 = zx * ZoneSize - GlowReach, y0 = zy * ZoneSize - GlowReach;
        int only = -1;
        bool mixed = false;
        for (int j = 0; j < GlowSide && !mixed; j++)
        for (int i = 0; i < GlowSide; i++)
        {
            int owner = GlowOwner(x0 + i, y0 + j);
            if (owner < 0 || owner == only) continue;
            if (only >= 0)
            {
                mixed = true;
                break;
            }
            only = owner;
        }
        if (!mixed) return false;
        const byte far = 100;
        Scratch mine = Mine;
        byte[] window = mine.GlowWindow;
        float[] depths = mine.GlowZone;
        for (int j = 0; j < GlowSide; j++)
        for (int i = 0; i < GlowSide; i++)
        {
            int owner = GlowOwner(x0 + i, y0 + j);
            window[j * GlowSide + i] = owner > 0 && (GlowDiffers(owner, x0 + i + 1, y0 + j) || GlowDiffers(owner, x0 + i - 1, y0 + j) ||
                                                         GlowDiffers(owner, x0 + i, y0 + j + 1) || GlowDiffers(owner, x0 + i, y0 + j - 1)) ? (byte)0 : far;
        }
        for (int j = 0; j < GlowSide; j++)
        for (int i = 0; i < GlowSide; i++)
        {
            int at = j * GlowSide + i, value = window[at];
            if (i > 0) value = Math.Min(value, window[at - 1] + 2);
            if (j > 0)
            {
                value = Math.Min(value, window[at - GlowSide] + 2);
                if (i > 0) value = Math.Min(value, window[at - GlowSide - 1] + 3);
                if (i + 1 < GlowSide) value = Math.Min(value, window[at - GlowSide + 1] + 3);
            }
            window[at] = (byte)value;
        }
        for (int j = GlowSide - 1; j >= 0; j--)
        for (int i = GlowSide - 1; i >= 0; i--)
        {
            int at = j * GlowSide + i, value = window[at];
            if (i + 1 < GlowSide) value = Math.Min(value, window[at + 1] + 2);
            if (j + 1 < GlowSide)
            {
                value = Math.Min(value, window[at + GlowSide] + 2);
                if (i > 0) value = Math.Min(value, window[at + GlowSide - 1] + 3);
                if (i + 1 < GlowSide) value = Math.Min(value, window[at + GlowSide + 1] + 3);
            }
            window[at] = (byte)value;
        }
        for (int y = 0; y < ZoneSize; y++)
        for (int x = 0; x < ZoneSize; x++)
        {
            int step = window[(y + GlowReach) * GlowSide + x + GlowReach];
            // 0~1：1 是挨着国界
            depths[y * ZoneSize + x] = wash ? MapReliefBaker.Ease(Mathf.Clamp01(1f - step / (GlowFar * 2f))) : step < GlowDepth.Length ? GlowDepth[step] / GlowDepth[0] : 0f;
        }
        return true;
    }

    // 一格归谁；图外、水面不算(-1)
    private static int GlowOwner(int x, int y)
    {
        if (x < 0 || y < 0 || x >= _canvasW || y >= _canvasH) return -1;
        int t = y * _canvasW + x;
        return _water[t] ? -1 : _owner[t];
    }

    private static bool GlowDiffers(int owner, int x, int y)
    {
        int other = GlowOwner(x, y);
        return other >= 0 && other != owner;
    }

    // 同一方里两座城的分界：只画一侧，断续
    private static bool CitySeam(int t, int x, int y)
    {
        int city = _tileCity[t];
        if (city == 0 || (x + y) % 3 == 0) return false;
        return x + 1 < _canvasW && Seam(t + 1) || y + 1 < _canvasH && Seam(t + _canvasW);
        bool Seam(int next) => _tileCity[next] != 0 && _tileCity[next] != city && _owner[next] == _owner[t];
    }

    // 紧贴外圈金边里侧的一格(界线那一格自己不算，它在 BorderLine 里画)：往外两格是朝外的别家
    private static bool BoldRing(int owner, int x, int y)
    {
        Empire empire = _palEmpire[owner];
        for (int side = 0; side < 4; side++)
        {
            int nx = side == 0 ? x + 2 : side == 1 ? x - 2 : x, ny = side == 2 ? y + 2 : side == 3 ? y - 2 : y;
            if (nx < 0 || ny < 0 || nx >= _canvasW || ny >= _canvasH) continue;
            int next = ny * _canvasW + nx;
            if (!Differs(next, owner)) continue;
            int other = _owner[next];
            if (other == 0) return true;
            Palette(other);
            if (_palEmpire[other] != empire) return true;
        }
        return false;
    }

    // 界线按档(AI 势力图层)：两方里档高的一侧画自己那一色的线，同档编号靠前的画；虚线的断开处照常涂底色
    private static bool RankedLine(int owner, int x, int y, out Color32 color)
    {
        color = _palEdge[owner];
        bool mine = false;
        for (int side = 0; side < 4 && !mine; side++)
        {
            int nx = side == 0 ? x + 1 : side == 1 ? x - 1 : x, ny = side == 2 ? y + 1 : side == 3 ? y - 1 : y;
            if (nx < 0 || ny < 0 || nx >= _canvasW || ny >= _canvasH) continue;
            int next = ny * _canvasW + nx;
            if (!Differs(next, owner)) continue;
            int other = _owner[next];
            if (other != 0) Palette(other);
            int rank = _palRank[owner], theirs = other == 0 ? -1 : _palRank[other];
            mine = rank > theirs || rank == theirs && owner < other;
        }
        return mine && (!_palDash[owner] || (x + y) / 3 % 2 == 0);
    }

    // 这一格的界线颜色；返回 false = 界上但线画在对面那一侧
    private static bool BorderLine(int owner, int x, int y, int t, out Color32 color)
    {
        if (_canvasRanked) return RankedLine(owner, x, y, out color);
        int width = _canvasW, height = _canvasH;
        Empire empire = _canvasGold ? _palEmpire[owner] : null;
        bool front = false, frontLead = false, outer = false, outerLead = false, inner = false, plain = false;
        for (int side = 0; side < 4; side++)
        {
            int nx = side == 0 ? x + 1 : side == 1 ? x - 1 : x, ny = side == 2 ? y + 1 : side == 3 ? y - 1 : y;
            if (nx < 0 || ny < 0 || nx >= width || ny >= height) continue;
            int next = ny * width + nx;
            if (!Differs(next, owner)) continue;
            int other = _owner[next];
            if (_canvasFront && Hostile(owner, next))
            {
                front = true;
                frontLead |= owner < other;
                continue;
            }
            Empire theirs = null;
            if (_canvasGold && other != 0)
            {
                Palette(other);
                theirs = _palEmpire[other];
            }
            if (empire != null && theirs == empire) inner |= owner < other;
            else if (empire != null || theirs != null)
            {
                outer = true;
                outerLead |= empire != null && (theirs == null || owner < other || _palBold[owner]);
            }
            else if (other == 0 || owner < other || _canvasGold) plain = true;
        }
        color = default;
        if (front) color = frontLead && (x + y) / 2 % 2 == 0 ? MapTone.Front : MapTone.FrontDark;
        else if (outer) color = !outerLead ? MapTone.Ink : _palCopper[owner] ? MapTone.Copper : MapTone.Brass;
        else if (plain) color = _canvasGold ? MapTone.Ink : _palEdge[owner];
        else if (inner) color = _palEdge[owner];
        else return false;
        // 选中别国时这一方整个变淡：界线跟着淡
        color.a = _palOut[owner].a;
        return true;
    }
}
