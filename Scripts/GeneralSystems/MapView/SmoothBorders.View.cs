using System.Collections.Generic;
using EmpireCraft.Scripts.UI.Components;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 镜头外不画(用户 2026-11-28 "看不到的地方就简单模拟, 看到的就精细模拟"；问答定"规则照常算，镜头外只是不画、拉过去时分帧补画")。
// 整图画布上变了的块：镜头连同外扩一圈(预载圈，四面各外扩一屏)以内的当帧重画；圈外的先记着(CanvasDeferred)，不算、不涂、不上传——
// 打仗时全图到处在变，以前每帧全画，脏块一多(超过 MaxChunkUploads)就整张八兆的贴图重传。镜头挪过去时：
//   · 进了镜头的当帧补画(拉过去就看到对的)；进了预载圈的每帧补一批，离镜头中心近的先(拉到那儿时多半已补好)；
//   · 补画的块不翻牌(换主是早先的事，不在镜头前演)；
//   · 拉远到大半张图都在镜头里时不分内外。
// 只管画：地块归属、版图、战线这些照常当场算，画布只是把它们涂出来；换图层、进图照旧整张画(见 CanvasBuild)
public static partial class SmoothBorders
{
    // 预载圈四面各外扩几屏；镜头占全图这么多以上就不分内外；预载圈里每帧至多补画几块
    private const float PreloadScreens = 1f, WholeMapShare = 0.6f;
    private const int DeferredPerFrame = 384;
    private static readonly HashSet<int> CanvasDeferred = new();
    private static readonly HashSet<int> DeferredReshape = new();
    private static readonly List<(float distance, int id)> ReleaseOrder = new();
    private static readonly List<int> ReleaseNow = new();
    private static int _viewFrame = -1;
    private static int _viewX0, _viewY0, _viewX1, _viewY1, _preX0, _preY0, _preX1, _preY1, _viewZonesX, _viewZonesY;
    private static bool _viewAll = true;
    // 上回补画时的镜头：没挪、圈里也补完了就不必再翻一遍记着的块
    private static long _releaseKey;
    private static bool _releaseDone;

    // 这块地在镜头连同预载圈里(城市平面图层、无人区图层只画这里的，圈外的等镜头挪过去，见 CityPlanOverlay、WildernessOverlay)
    internal static bool InPreload(TileZone zone)
    {
        if (zone == null) return false;
        UpdateView();
        return InPreloadZone(zone.id);
    }

    // 预载圈的指纹(镜头挪了才变；拉远到不分内外为 -1)：城市平面图层挂起的圈外块据此判断要不要再翻一遍(见 CityPlanOverlay)
    internal static long PreloadKey
    {
        get
        {
            UpdateView();
            return _viewAll ? -1L : ((long)_preX0 << 48) ^ ((long)_preY0 << 32) ^ ((long)_preX1 << 16) ^ _preY1;
        }
    }

    // 诊断：圈外记着、还没画的块
    public static int DeferredZoneCount => CanvasDeferred.Count;

    private static void UpdateView()
    {
        int frame = Time.frameCount;
        if (frame == _viewFrame) return;
        _viewFrame = frame;
        _viewAll = true;
        ZoneCalculator calc = World.world?.zone_calculator;
        _viewZonesX = calc?.zones_total_x ?? 0;
        _viewZonesY = calc?.zones_total_y ?? 0;
        if (_viewZonesX <= 0 || _viewZonesY <= 0) return;
        Rect view = ZoneFlipOverlay.CameraView();
        int x0 = Mathf.Max(0, Mathf.FloorToInt(view.xMin / ZoneSize) - 1), y0 = Mathf.Max(0, Mathf.FloorToInt(view.yMin / ZoneSize) - 1);
        int x1 = Mathf.Min(_viewZonesX - 1, Mathf.CeilToInt(view.xMax / ZoneSize) + 1), y1 = Mathf.Min(_viewZonesY - 1, Mathf.CeilToInt(view.yMax / ZoneSize) + 1);
        if (x1 < x0 || y1 < y0) return;
        int w = x1 - x0 + 1, h = y1 - y0 + 1;
        if (w * (float)h >= _viewZonesX * (float)_viewZonesY * WholeMapShare) return;
        _viewAll = false;
        _viewX0 = x0;
        _viewY0 = y0;
        _viewX1 = x1;
        _viewY1 = y1;
        int mx = Mathf.CeilToInt(w * PreloadScreens), my = Mathf.CeilToInt(h * PreloadScreens);
        _preX0 = Mathf.Max(0, x0 - mx);
        _preY0 = Mathf.Max(0, y0 - my);
        _preX1 = Mathf.Min(_viewZonesX - 1, x1 + mx);
        _preY1 = Mathf.Min(_viewZonesY - 1, y1 + my);
    }

    private static bool InViewZone(int id)
    {
        if (_viewAll) return true;
        int zx = id % _viewZonesX, zy = id / _viewZonesX;
        return zx >= _viewX0 && zx <= _viewX1 && zy >= _viewY0 && zy <= _viewY1;
    }

    private static bool InPreloadZone(int id)
    {
        if (_viewAll) return true;
        int zx = id % _viewZonesX, zy = id / _viewZonesX;
        return zx >= _preX0 && zx <= _preX1 && zy >= _preY0 && zy <= _preY1;
    }

    // 圈外的块记着不画(连同"无人区的格变了、轮廓要重算"的记号)；返回 true 表示这块这一帧照画
    private static bool KeepForView(int id)
    {
        if (InPreloadZone(id)) return true;
        // 圈外的块要等镜头挪过去才补，镜头没挪就不必为它再翻一遍记着的块(见 ReleaseDeferred)
        CanvasDeferred.Add(id);
        if (CanvasReshape.Contains(id)) DeferredReshape.Add(id);
        return false;
    }

    // 镜头挪过去了：进了镜头的记着的块当帧补画，进了预载圈的补一批(近的先)，都不翻牌
    private static void ReleaseDeferred()
    {
        if (CanvasDeferred.Count == 0) return;
        UpdateView();
        long key = _viewAll ? -1L : ((long)_preX0 << 48) ^ ((long)_preY0 << 32) ^ ((long)_preX1 << 16) ^ _preY1;
        if (key == _releaseKey && _releaseDone) return;
        _releaseKey = key;
        using var timing = FrameProfiler.Measure("平滑国界·补画镜头外");
        ReleaseNow.Clear();
        ReleaseOrder.Clear();
        float cx = _viewAll ? _viewZonesX * 0.5f : (_viewX0 + _viewX1) * 0.5f, cy = _viewAll ? _viewZonesY * 0.5f : (_viewY0 + _viewY1) * 0.5f;
        foreach (int id in CanvasDeferred)
        {
            if (!InPreloadZone(id)) continue;
            if (_viewAll || InViewZone(id))
            {
                ReleaseNow.Add(id);
                continue;
            }
            float dx = id % _viewZonesX - cx, dy = id / _viewZonesX - cy;
            ReleaseOrder.Add((dx * dx + dy * dy, id));
        }
        // 拉远到不分内外时一帧补太多会卡：同预载圈一样每帧一批，镜头中心近的先
        if (_viewAll && ReleaseNow.Count > DeferredPerFrame)
        {
            foreach (int id in ReleaseNow)
            {
                float dx = id % _viewZonesX - cx, dy = id / _viewZonesX - cy;
                ReleaseOrder.Add((dx * dx + dy * dy, id));
            }
            ReleaseNow.Clear();
        }
        if (ReleaseOrder.Count > DeferredPerFrame) ReleaseOrder.Sort((a, b) => a.distance.CompareTo(b.distance));
        for (int i = 0; i < ReleaseOrder.Count && i < DeferredPerFrame; i++) ReleaseNow.Add(ReleaseOrder[i].id);
        _releaseDone = ReleaseOrder.Count <= DeferredPerFrame;
        foreach (int id in ReleaseNow)
        {
            CanvasDeferred.Remove(id);
            CanvasDirty.Add(id);
            CanvasNoFlip.Add(id);
            if (DeferredReshape.Remove(id)) CanvasReshape.Add(id);
        }
    }

    private static void ForgetDeferred()
    {
        CanvasDeferred.Clear();
        DeferredReshape.Clear();
        _releaseDone = false;
    }
}
