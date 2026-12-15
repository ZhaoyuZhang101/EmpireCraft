using System;
using System.Collections.Generic;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 国旗图层(用户 2026-12-01："为什么不加一个帝国图层国界用国旗覆盖的模式""也不显示地形什么的""就直接拿地图当底图"；
// 图层页加「国旗」按钮)。
// 做成帝国图层(模式一)上的一种上色：归属、轮廓、铭牌、点击、悬停全照帝国图层，只换各方领土的内色与国界的颜色——
//   · 一方(帝国算一方，取中央国的旗；不在帝国里的国取自己的)的领土整片涂它那面旗的底色，旗上的主纹缩小摆在领土中间
//     (先试过整面旗等比放大铺满，用户看了："这样子太乱了""能不能把核心元素居中缩小，然后底色扩展")；
//   · 中间 = 这一方各格的重心；主纹的边长取领土范围(各格在横竖两个方向上 2%~98% 的那一段，海外飞地不算进去)短边的一半，
//     至多 FlagMarkMax 格、至少 FlagMarkMin 格；底色与主纹的取法见 Flags/FlagMapMark；
//   · 撞色(用户："大家的底色经常撞色导致分不太清"——旗的底色就那十来种，旧铜调一压更近)：挨着的两方底色太近时，
//     编号靠后的那一方底色往它自己的国家色(帝国图层上本来用的颜色，各方互不相同)上偏一档，还近再偏，至多三档；
//     国界不用国家色的深框：深底描浅线、浅底描深线，两方同色也看得出界；
//   · 一律不透明、连图层整体的透明度也顶到 1(见 FlagMapPatch)，地形看不见；没人的陆地涂素色，水面不涂(露出原版的水)；
//   · 没有生成旗的(原始政体、部落、穿越政权)整片涂这一方的国家色，不摆主纹；
//   · 战线朱红照旧；兼属斜纹、近看清空内部不管。
// 重心、范围、谁挨着谁每几秒分帧重数一遍(各方各记横竖两条按块的直方图)。主纹挪得多了(超过一块或它边长的四分之一)、
// 大小变了一成半以上才重摆，只重涂主纹原先与现在盖着的块；换了旗、底色偏了档才整片重涂。偏的档只加不减(整张重排时才从头来)，免得来回变色。
// 开着时不走显卡上色(见 SmoothBorders.Gpu：它只会按表查纯色)。离开帝国图层模式一就自动关。
public static partial class SmoothBorders
{
    private sealed class FlagFace
    {
        public KingdomFlagSystem.FlagPixels Flag;
        // 主纹摆在哪(格)、半边长
        public float Cx, Cy, Half;
        // 眼下用的底色、国界色；底色往国家色上偏了几档
        public Color32 Ground, Edge;
        public int Tone;
        // 有格的那些块的范围(整片重涂用)
        public int Zx0, Zx1, Zy0, Zy1;
        public bool Seen;
    }

    private static bool _flagFill, _flagHideLabels;
    private static int _flagGraceFrame;
    private static FlagFace[] _flagFaces = Array.Empty<FlagFace>();
    private static int[][] _flagHx = Array.Empty<int[]>(), _flagHy = Array.Empty<int[]>();
    private static int _flagScanRow = -1;
    private static float _flagScanAt;
    private static readonly Queue<int> FlagRepaint = new();
    private static bool[] _flagQueued = Array.Empty<bool>();
    // 挨着的两方(小号 << 16 | 大号)
    private static readonly HashSet<int> FlagPairs = new();
    private static readonly Dictionary<int, List<int>> FlagNear = new();
    // 没人的陆地；深底、浅底上的国界
    private static readonly Color32 FlagBlank = new(204, 198, 184, 255), FlagEdgeLight = new(236, 226, 198, 255), FlagEdgeDark = new(30, 24, 22, 255);
    private const float FlagScanSeconds = 3f, FlagTrim = 0.02f;
    // 主纹的边长：领土范围短边的几成，至多、至少几格；挪了它边长的几成、大小变了几成才重摆
    private const float FlagMarkShare = 0.5f, FlagMarkMax = 112f, FlagMarkMin = 10f, FlagMoveShare = 0.25f, FlagSizeShare = 0.15f;
    // 撞色：两个底色差得不到这么多就算近；一档往国家色上偏多少，至多几档
    private const float FlagClash = 64f, FlagToneStep = 0.28f;
    private const int FlagToneMax = 3;
    private const int FlagRowsPerFrame = 96, FlagZonesPerFrame = 512;

    // 开关变了(界面上的按钮跟着亮灭，见 FlagMapButton)
    public static event Action FlagFillChanged;

    public static bool FlagFill => _flagFill;

    // 「隐藏铭牌」(用户 2026-12-01："既然这样那也可以加个隐藏铭牌的开关""就在国旗开关的旁边")：国旗图层铺着时不画铭牌与地图上的国名。
    // 只在铺旗时起作用；开关自己记着，下回开国旗图层还照它(见 EmpireCraftNamePlateLibrary 的帝国图层铭牌)。
    // 城市平面图与路网跟着一起藏(用户 2026-12-01 "城市路线也一起隐藏，只有放大到城市才显示")：拉近到近景才显示，见 UI.Components.MapZoomTier.FlagCityFade
    public static bool FlagHideLabels => _flagHideLabels;

    public static bool FlagLabelsHidden => _flagHideLabels && _flagFill;

    public static void SetFlagHideLabels(bool on) => _flagHideLabels = on;

    // 画布眼下是不是按铺旗上色(帝国图层模式一)
    private static bool FlagFillShown =>
        _flagFill && _canvasCityKeyed && _canvasOption == 0 && _canvasLayer != null && _canvasLayer.map_mode == MetaTypeExtension.Empire;

    // 铺旗已经画在图层上了(图层整体不透明，见 FlagMapPatch)
    public static bool FlagFillVisible => _canvasReady && FlagFillShown;

    public static void SetFlagFill(bool on)
    {
        if (_flagFill == on) return;
        _flagFill = on;
        // 开的同时在切图层：等几帧再查是不是还在帝国图层
        _flagGraceFrame = Time.frameCount + 10;
        FlagForget();
        if (!on) KingdomFlagSystem.ForgetPixels();
        // 上色设置的指纹里有它(见 PaletteStamp)：下一帧整张重涂
        FlagFillChanged?.Invoke();
    }

    // 每帧(FrameTick)：不在帝国图层模式一了就关
    private static void FlagWatch()
    {
        if (!_flagFill || Time.frameCount < _flagGraceFrame) return;
        MetaTypeAsset layer = World.world?.getCachedMapMetaAsset();
        if (layer != null && layer.map_mode == MetaTypeExtension.Empire && layer.getZoneOptionState() == 0) return;
        SetFlagFill(false);
    }

    private static void FlagForget()
    {
        Array.Clear(_flagFaces, 0, _flagFaces.Length);
        FlagRepaint.Clear();
        Array.Clear(_flagQueued, 0, _flagQueued.Length);
        FlagPairs.Clear();
        _flagScanRow = -1;
    }

    private static void FlagEnsure()
    {
        int owners = Math.Max(OwnerTable.Count, 64);
        if (_flagFaces.Length < owners)
        {
            int size = Math.Max(owners, _flagFaces.Length * 2);
            Array.Resize(ref _flagFaces, size);
            Array.Resize(ref _flagHx, size);
            Array.Resize(ref _flagHy, size);
        }
        int zones = _zonesX * _zonesY;
        if (_flagQueued.Length != zones) _flagQueued = new bool[zones];
    }

    // 整张涂之前(CanvasBuild、CanvasPalette)：各方的重心、范围、邻居整个重数，旗重取、底色从头排，接着的整张上色就按它
    private static void FlagLayoutAll()
    {
        if (!FlagFillShown) return;
        FlagEnsure();
        FlagForget();
        FlagClearCounts();
        FlagCountRows(0, _canvasH);
        FlagSettle(true);
        _flagScanAt = Time.unscaledTime;
    }

    // 每帧(画布照常画完之后)：分帧重数，变了的重摆；排着队的块分帧重涂
    private static void FlagTick(ZoneCalculator calc)
    {
        if (!FlagFillShown) return;
        using var timing = FrameProfiler.Measure("平滑国界·国旗图层");
        FlagEnsure();
        if (_flagScanRow < 0)
        {
            if (Time.unscaledTime - _flagScanAt >= FlagScanSeconds)
            {
                FlagClearCounts();
                _flagScanRow = 0;
            }
        }
        else
        {
            int end = Math.Min(_canvasH, _flagScanRow + FlagRowsPerFrame);
            FlagCountRows(_flagScanRow, end);
            _flagScanRow = end;
            if (end >= _canvasH)
            {
                _flagScanRow = -1;
                _flagScanAt = Time.unscaledTime;
                FlagSettle(false);
            }
        }
        if (FlagRepaint.Count == 0) return;
        BeginCanvasColors();
        for (int done = 0; done < FlagZonesPerFrame && FlagRepaint.Count > 0; done++)
        {
            int id = FlagRepaint.Dequeue();
            _flagQueued[id] = false;
            PrepareColors(id % _zonesX, id / _zonesX);
            ColorZone(calc.pixels, id % _zonesX, id / _zonesX);
            // 正在翻的块：新样子换成眼下的，牌照旧翻(同 CanvasProcess)
            if (!Transitions.TryGetValue(id, out Transition running)) continue;
            TileZone zone = calc.getZone(id % _zonesX, id / _zonesX);
            if (zone == null) continue;
            running.newPixels = BaseFace(zone);
            running.phase = -1;
            WriteFlip(calc.pixels, zone, running, Time.unscaledTime);
        }
        calc.setDirty();
    }

    private static void FlagClearCounts()
    {
        for (int i = 0; i < _flagHx.Length; i++)
        {
            if (_flagHx[i] != null) Array.Clear(_flagHx[i], 0, _flagHx[i].Length);
            if (_flagHy[i] != null) Array.Clear(_flagHy[i], 0, _flagHy[i].Length);
        }
        FlagPairs.Clear();
    }

    // 这几行的格各归谁：记进各方按块的横、竖两条直方图；同左边、下边的格不是一方的记一对邻居
    private static void FlagCountRows(int from, int to)
    {
        int width = _canvasW, zonesX = _zonesX, zonesY = _zonesY;
        int[][] allX = _flagHx, allY = _flagHy;
        for (int y = from; y < to; y++)
        {
            int row = y * width, zy = y / ZoneSize, last = 0, left = 0;
            int[] hx = null, hy = null;
            for (int x = 0; x < width; x++)
            {
                int owner = _owner[row + x];
                if (owner == 0)
                {
                    left = 0;
                    continue;
                }
                if (owner != left && left != 0) FlagPair(owner, left);
                left = owner;
                if (y > 0)
                {
                    int below = _owner[row - width + x];
                    if (below != owner && below != 0) FlagPair(owner, below);
                }
                if (owner != last)
                {
                    if (owner >= allX.Length) continue;
                    hx = allX[owner];
                    if (hx == null || hx.Length != zonesX) hx = allX[owner] = new int[zonesX];
                    hy = allY[owner];
                    if (hy == null || hy.Length != zonesY) hy = allY[owner] = new int[zonesY];
                    last = owner;
                }
                hx[x / ZoneSize]++;
                hy[zy]++;
            }
        }
    }

    private static void FlagPair(int a, int b)
    {
        if (a > 65535 || b > 65535) return;
        FlagPairs.Add(a < b ? a << 16 | b : b << 16 | a);
    }

    // 数完一遍：各方的重心、范围、旗对一下，变了的重摆；再排底色(all：整张正要重涂，全照新的来、不用排队)
    private static void FlagSettle(bool all)
    {
        int count = Math.Min(OwnerTable.Count, _flagFaces.Length);
        for (int owner = 1; owner < count; owner++)
        {
            FlagFace face = _flagFaces[owner];
            if (face != null) face.Seen = false;
            int[] hx = _flagHx[owner], hy = _flagHy[owner];
            if (hx == null || hy == null) continue;
            if (!FlagSpan(hx, out int ax0, out int ax1, out int fx0, out int fx1, out float mx) ||
                !FlagSpan(hy, out int ay0, out int ay1, out int fy0, out int fy1, out float my)) continue;
            Kingdom kingdom = OwnerTable[owner] is Kingdom realm ? realm : (OwnerTable[owner] as Empire)?.CoreKingdom;
            KingdomFlagSystem.FlagPixels flag = null;
            try
            {
                if (kingdom?.data != null && !kingdom.isRekt()) flag = KingdomFlagSystem.PixelsOf(kingdom);
            }
            catch (Exception)
            {
                flag = null;
            }
            float cx = (mx + 0.5f) * ZoneSize, cy = (my + 0.5f) * ZoneSize;
            float shorter = Math.Min(ax1 - ax0 + 1, ay1 - ay0 + 1) * ZoneSize;
            float half = Math.Min(FlagMarkMax, Math.Max(FlagMarkMin, shorter * FlagMarkShare)) * 0.5f;
            bool swapped = face == null || face.Flag?.Key != flag?.Key;
            bool moved = !swapped && flag != null && FlagMoved(face, cx, cy, half);
            face ??= _flagFaces[owner] = new FlagFace();
            face.Seen = true;
            face.Zx0 = fx0;
            face.Zx1 = fx1;
            face.Zy0 = fy0;
            face.Zy1 = fy1;
            if (!all && !swapped && !moved) continue;
            if (!all && !swapped) FlagQueueMark(face);
            face.Flag = flag;
            face.Cx = cx;
            face.Cy = cy;
            face.Half = half;
            if (swapped || all) face.Tone = 0;
            if (all) continue;
            if (swapped) FlagQueueOwner(owner, face);
            else FlagQueueMark(face);
        }
        FlagTones(all, count);
    }

    // 排底色：挨着的两方底色太近，编号靠后的那一方往自己的国家色上偏一档，至多三档；底色变了的整片重涂
    private static void FlagTones(bool all, int count)
    {
        FlagNear.Clear();
        foreach (int pair in FlagPairs)
        {
            int a = pair >> 16, b = pair & 65535;
            if (a >= count || b >= count) continue;
            if (!FlagNear.TryGetValue(b, out List<int> list)) FlagNear[b] = list = new List<int>();
            list.Add(a);
        }
        for (int owner = 1; owner < count; owner++)
        {
            FlagFace face = _flagFaces[owner];
            if (face == null || !face.Seen) continue;
            Palette(owner);
            Color32 nation = _palOut[owner];
            Color32 ground = FlagMix(face.Flag, nation, face.Tone);
            if (face.Flag != null && FlagNear.TryGetValue(owner, out List<int> near))
                while (face.Tone < FlagToneMax && FlagClashes(ground, near))
                    ground = FlagMix(face.Flag, nation, ++face.Tone);
            Color32 edge = ground.r * 0.3f + ground.g * 0.59f + ground.b * 0.11f > 140f ? FlagEdgeDark : FlagEdgeLight;
            bool changed = !FlagSame(face.Ground, ground) || !FlagSame(face.Edge, edge);
            face.Ground = ground;
            face.Edge = edge;
            if (changed && !all) FlagQueueOwner(owner, face);
        }
    }

    private static bool FlagSame(Color32 a, Color32 b) => a.r == b.r && a.g == b.g && a.b == b.b && a.a == b.a;

    // 旗的底色往国家色上偏 tone 档；没有旗的就是国家色
    private static Color32 FlagMix(KingdomFlagSystem.FlagPixels flag, Color32 nation, int tone)
    {
        if (flag == null) return new Color32(nation.r, nation.g, nation.b, 255);
        float k = tone * FlagToneStep;
        Color32 g = flag.Ground;
        return new Color32((byte)(g.r + (nation.r - g.r) * k), (byte)(g.g + (nation.g - g.g) * k), (byte)(g.b + (nation.b - g.b) * k), 255);
    }

    // 同已经排好的邻居(编号比它小的)里哪一方的底色太近
    private static bool FlagClashes(Color32 ground, List<int> near)
    {
        for (int i = 0; i < near.Count; i++)
        {
            FlagFace other = _flagFaces[near[i]];
            if (other == null || !other.Seen) continue;
            float dr = ground.r - other.Ground.r, dg = ground.g - other.Ground.g, db = ground.b - other.Ground.b;
            if (2f * dr * dr + 4f * dg * dg + 3f * db * db < FlagClash * FlagClash) return true;
        }
        return false;
    }

    // 一条直方图：截去两头各 2% 之后的那一段(trim)、有格的首尾(full)、重心(mean，按块)
    private static bool FlagSpan(int[] counts, out int trim0, out int trim1, out int full0, out int full1, out float mean)
    {
        trim0 = trim1 = full0 = full1 = -1;
        mean = 0f;
        long total = 0;
        double weighted = 0;
        for (int i = 0; i < counts.Length; i++)
        {
            if (counts[i] == 0) continue;
            if (full0 < 0) full0 = i;
            full1 = i;
            total += counts[i];
            weighted += (double)counts[i] * i;
        }
        if (total == 0) return false;
        mean = (float)(weighted / total);
        long cut = (long)(total * FlagTrim), sum = 0;
        for (int i = full0; i <= full1; i++)
        {
            sum += counts[i];
            if (sum > cut)
            {
                trim0 = i;
                break;
            }
        }
        sum = 0;
        for (int i = full1; i >= full0; i--)
        {
            sum += counts[i];
            if (sum > cut)
            {
                trim1 = i;
                break;
            }
        }
        if (trim0 < 0 || trim1 < trim0)
        {
            trim0 = full0;
            trim1 = full1;
        }
        return true;
    }

    // 主纹挪得多了、大小变得多了才算
    private static bool FlagMoved(FlagFace face, float cx, float cy, float half)
    {
        float slack = Math.Max(ZoneSize, face.Half * 2f * FlagMoveShare);
        return Math.Abs(cx - face.Cx) > slack || Math.Abs(cy - face.Cy) > slack || Math.Abs(half - face.Half) > face.Half * FlagSizeShare;
    }

    // 这一方有格的那些块排队重涂(换了旗、底色变了)
    private static void FlagQueueOwner(int owner, FlagFace face)
    {
        for (int zy = Math.Max(0, face.Zy0); zy <= face.Zy1 && zy < _zonesY; zy++)
        for (int zx = Math.Max(0, face.Zx0); zx <= face.Zx1 && zx < _zonesX; zx++)
            if (FlagZoneHas(zx, zy, owner)) FlagQueueZone(zx, zy);
    }

    // 主纹盖着的那些块排队重涂(挪之前、挪之后各调一回)
    private static void FlagQueueMark(FlagFace face)
    {
        if (face?.Flag == null) return;
        int zx0 = (int)Math.Floor((face.Cx - face.Half) / ZoneSize), zx1 = (int)Math.Floor((face.Cx + face.Half) / ZoneSize);
        int zy0 = (int)Math.Floor((face.Cy - face.Half) / ZoneSize), zy1 = (int)Math.Floor((face.Cy + face.Half) / ZoneSize);
        for (int zy = Math.Max(0, zy0); zy <= zy1 && zy < _zonesY; zy++)
        for (int zx = Math.Max(0, zx0); zx <= zx1 && zx < _zonesX; zx++)
            FlagQueueZone(zx, zy);
    }

    private static void FlagQueueZone(int zx, int zy)
    {
        int id = zy * _zonesX + zx;
        if (id < 0 || id >= _flagQueued.Length || _flagQueued[id]) return;
        _flagQueued[id] = true;
        FlagRepaint.Enqueue(id);
    }

    private static bool FlagZoneHas(int zx, int zy, int owner)
    {
        for (int y = zy * ZoneSize; y < zy * ZoneSize + ZoneSize && y < _canvasH; y++)
        {
            int row = y * _canvasW;
            for (int x = zx * ZoneSize; x < zx * ZoneSize + ZoneSize && x < _canvasW; x++)
                if (_owner[row + x] == owner) return true;
        }
        return false;
    }

    // 这一方还没排上(刚冒出来、下一遍才数到它)：先涂国家色
    private static Color32 FlagPlain(int owner)
    {
        Color32 plain = _palIn[owner];
        if (plain.a == 0) plain = _palOut[owner];
        plain.a = 255;
        return plain;
    }

    // 这一格的内色(见 ColorZone)：这一方的底色，落在主纹上的取主纹
    private static Color32 FlagTexel(int owner, int x, int y)
    {
        FlagFace face = owner < _flagFaces.Length ? _flagFaces[owner] : null;
        if (face == null || !face.Seen) return FlagPlain(owner);
        KingdomFlagSystem.FlagPixels flag = face.Flag;
        if (flag == null) return face.Ground;
        float dx = x + 0.5f - face.Cx, dy = y + 0.5f - face.Cy, half = face.Half;
        if (dx <= -half || dx >= half || dy <= -half || dy >= half) return face.Ground;
        float scale = flag.Size / (half * 2f);
        int u = (int)((dx + half) * scale), v = (int)((dy + half) * scale);
        if (u < 0 || u >= flag.Size || v < 0 || v >= flag.Size) return face.Ground;
        Color32 texel = flag.Mark[v * flag.Size + u];
        return texel.a == 0 ? face.Ground : texel;
    }

    // 这一方的国界色(见 ColorZone)：深底描浅线、浅底描深线
    private static Color32 FlagEdgeOf(int owner)
    {
        FlagFace face = owner < _flagFaces.Length ? _flagFaces[owner] : null;
        return face != null && face.Seen ? face.Edge : FlagEdgeLight;
    }
}
