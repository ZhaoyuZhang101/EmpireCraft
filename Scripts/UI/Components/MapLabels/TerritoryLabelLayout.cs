using System.Collections.Generic;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Components;

internal struct TerritoryPlacement
{
    public bool valid;
    public Vector3 center;
    public Vector3 axis;
    public Vector3 normal;
    public float half_width;
    public float half_height;
    public float curvature;

    public static TerritoryPlacement Create(Vector3 center, Vector3 axis, float halfWidth, float halfHeight,
        float curvature = 0f)
    {
        axis.Normalize();
        return new TerritoryPlacement
        {
            valid = halfWidth > 0f && halfHeight > 0f,
            center = center,
            axis = axis,
            normal = new Vector3(-axis.y, axis.x),
            half_width = halfWidth,
            half_height = halfHeight,
            curvature = curvature
        };
    }
}

// 领土铭牌的排版：在一片国土里找一个角度、一个位置，让名字放得最大。只认地块，不碰界面(见 TerritoryLabelRenderer)。
// 打起仗来国土一直在变，排版一直在重算，这里是铭牌最重的一块(用户 2026-12-15 诊断日志：每 0.75 秒一次、一次一两百毫秒)：
//   · 归属查表：先把国土铺成一张格子表(每格一块地，连同允许跨过的小空地)，试位置时按坐标取格，不逐点查散列表；
//   · 二分找一个位置能放多大时，上界一低过眼下最好的就停；
//   · 连片判断用按地块编号的标记表。
// 几张表共用，只在主线程用。
internal static class TerritoryLabelLayout
{
    private const int MaxCandidateCenters = 48;
    private const int SearchIterations = 7;
    private const int ZoneSize = 8;
    private const float SampleSpacing = 3.25f;
    // 两三个区块大小的无主缺口也允许文字跨过(160 格)：缺口总是整块整块的，一块 64 格，所以至多两块
    private const int MaxGapZones = 2;

    // 国土格子表：以国土外框左下角那块地为原点，一格一块地，真为文字可以压在上面
    private static bool[] _cells = new bool[0];
    private static int _cellsX, _cellsY, _cellsWidth, _cellsHeight;
    // 按地块编号的标记：等于当前批号才算
    private static int[] _member = new int[0], _visited = new int[0], _bridge = new int[0];
    private static byte[] _bridgeGap = new byte[0];
    private static int _stamp;
    private static readonly Queue<(TileZone zone, int gap)> BridgeQueue = new();
    private static readonly List<TileZone> Walk = new(), Largest = new(), Gap = new();

    // 国土(zones)里最大的一片排一个铭牌；飞地不连在一起算
    public static TerritoryPlacement BuildZonePlacement(List<TileZone> zones, string text, TerritoryLabelStyle style)
    {
        FindLargestConnectedComponent(zones);
        List<TileZone> component = Largest;
        TerritoryPlacement placement = default;
        if (component.Count > 0)
        {
            FillCells(component, style.bridge_internal_gaps);
            placement = Fit(component, text, style);
        }
        Walk.Clear();
        Largest.Clear();
        return placement;
    }

    private static TerritoryPlacement Fit(List<TileZone> component, string text, TerritoryLabelStyle style)
    {
        float textAspect = EstimateTextAspect(text, style.rich_text);
        Vector3 centroid = CalculateZoneCentroid(component);
        float principalAngle = CalculatePrincipalAngle(component, centroid);
        List<float> angles = BuildCandidateAngles(principalAngle, style.orientation);
        List<Vector3> centers = BuildCandidateCenters(component, centroid);
        float bestHalfHeight = 0f;
        Vector3 bestCenter = default;
        Vector3 bestAxis = Vector3.right;

        for (int angleIndex = 0; angleIndex < angles.Count; angleIndex++)
        {
            float radians = angles[angleIndex] * Mathf.Deg2Rad;
            Vector3 axis = new Vector3(Mathf.Cos(radians), Mathf.Sin(radians));
            Vector3 normal = new Vector3(-axis.y, axis.x);
            GetProjectedBounds(component, axis, normal, out float minAlong, out float maxAlong,
                out float minAcross, out float maxAcross);
            for (int centerIndex = 0; centerIndex < centers.Count; centerIndex++)
            {
                Vector3 center = centers[centerIndex];
                float centerAlong = Vector3.Dot(center, axis);
                float centerAcross = Vector3.Dot(center, normal);
                float high = Mathf.Min(
                    Mathf.Min(centerAlong - minAlong, maxAlong - centerAlong) / textAspect,
                    Mathf.Min(centerAcross - minAcross, maxAcross - centerAcross));
                if (high <= bestHalfHeight) continue;
                float low = 0f;
                // 上界已经不比眼下最好的大，再找也不会更好
                for (int iteration = 0; iteration < SearchIterations && high > bestHalfHeight; iteration++)
                {
                    float candidate = (low + high) * 0.5f;
                    if (FitsInsideSparse(center, axis, normal, candidate * textAspect, candidate)) low = candidate;
                    else high = candidate;
                }
                if (low <= bestHalfHeight) continue;
                bestHalfHeight = low;
                bestCenter = center;
                bestAxis = axis;
            }
        }

        if (bestHalfHeight <= 0.2f) return default;
        float halfHeight = bestHalfHeight * Mathf.Clamp(style.territory_padding, 0.5f, 0.98f);
        float halfWidth = halfHeight * textAspect;
        Vector3 bestNormal = new Vector3(-bestAxis.y, bestAxis.x);
        for (int attempt = 0; attempt < 12 &&
             !FitsInsideDense(bestCenter, bestAxis, bestNormal, halfWidth, halfHeight); attempt++)
        {
            halfWidth *= 0.9f;
            halfHeight *= 0.9f;
        }
        if (!FitsInsideDense(bestCenter, bestAxis, bestNormal, halfWidth, halfHeight)) return default;
        float curvature = CalculateTerritoryCurvature(component, bestCenter, bestAxis, halfWidth,
            halfHeight, style.arc_curvature);
        return TerritoryPlacement.Create(bestCenter, bestAxis, halfWidth, halfHeight, curvature);
    }

    private static bool FitsInsideSparse(Vector3 center, Vector3 axis, Vector3 normal, float halfWidth, float halfHeight)
    {
        if (halfWidth <= 0f || halfHeight <= 0f) return false;
        int steps = Mathf.Max(4, Mathf.CeilToInt(halfWidth * 2f / SampleSpacing));
        for (int stripe = 0; stripe < 5; stripe++)
            if (!RowInside(center, axis, normal, Mathf.Lerp(-halfHeight, halfHeight, stripe * 0.25f), halfWidth, steps))
                return false;
        return true;
    }

    private static bool FitsInsideDense(Vector3 center, Vector3 axis, Vector3 normal, float halfWidth, float halfHeight)
    {
        int xSteps = Mathf.Max(2, Mathf.CeilToInt(halfWidth * 2f / SampleSpacing));
        int ySteps = Mathf.Max(2, Mathf.CeilToInt(halfHeight * 2f / SampleSpacing));
        for (int y = 0; y <= ySteps; y++)
            if (!RowInside(center, axis, normal, Mathf.Lerp(-halfHeight, halfHeight, y / (float)ySteps), halfWidth, xSteps))
                return false;
        return true;
    }

    // 沿长轴一行取样，各点都在国土里(两端最容易出界，先看)
    private static bool RowInside(Vector3 center, Vector3 axis, Vector3 normal, float across, float halfWidth, int steps)
    {
        float startX = center.x + normal.x * across, startY = center.y + normal.y * across;
        float axisX = axis.x, axisY = axis.y;
        if (!Inside(startX - axisX * halfWidth, startY - axisY * halfWidth) ||
            !Inside(startX + axisX * halfWidth, startY + axisY * halfWidth)) return false;
        float stride = halfWidth * 2f / steps;
        for (int step = 1; step < steps; step++)
        {
            float along = step * stride - halfWidth;
            if (!Inside(startX + axisX * along, startY + axisY * along)) return false;
        }
        return true;
    }

    private static bool Inside(float pointX, float pointY)
    {
        // 地图坐标不为负；负的取整会往零靠，先挡掉
        if (pointX < 0f || pointY < 0f) return false;
        int x = (int)pointX / ZoneSize - _cellsX, y = (int)pointY / ZoneSize - _cellsY;
        return x >= 0 && y >= 0 && x < _cellsWidth && y < _cellsHeight && _cells[y * _cellsWidth + x];
    }

    // 把这一片国土铺成格子表。allowGaps：四面都是本片国土、至多 MaxGapZones 块的无主空地也算国土；
    // 挨着别家的城(哪怕很小的国)、地图边的不算
    private static void FillCells(List<TileZone> component, bool allowGaps)
    {
        int minX = int.MaxValue, minY = int.MaxValue, maxX = int.MinValue, maxY = int.MinValue;
        for (int i = 0; i < component.Count; i++)
        {
            TileZone zone = component[i];
            if (zone.x < minX) minX = zone.x;
            if (zone.x > maxX) maxX = zone.x;
            if (zone.y < minY) minY = zone.y;
            if (zone.y > maxY) maxY = zone.y;
        }
        _cellsX = minX;
        _cellsY = minY;
        _cellsWidth = maxX - minX + 1;
        _cellsHeight = maxY - minY + 1;
        int size = _cellsWidth * _cellsHeight;
        if (_cells.Length < size) _cells = new bool[size];
        else global::System.Array.Clear(_cells, 0, size);
        int member = NextStamp();
        for (int i = 0; i < component.Count; i++)
        {
            TileZone zone = component[i];
            _cells[(zone.y - minY) * _cellsWidth + zone.x - minX] = true;
            Mark(ref _member, zone.id, member);
        }
        if (!allowGaps) return;
        for (int i = 0; i < component.Count; i++)
        {
            TileZone[] neighbours = component[i].neighbours;
            if (neighbours == null) continue;
            for (int n = 0; n < neighbours.Length; n++)
            {
                TileZone start = neighbours[n];
                if (start == null || start.city != null || Marked(_member, start.id, member) ||
                    Marked(_visited, start.id, member)) continue;
                bool closed = CloseGap(start, member);
                for (int g = 0; closed && g < Gap.Count; g++)
                    _cells[(Gap[g].y - minY) * _cellsWidth + Gap[g].x - minX] = true;
            }
        }
        Gap.Clear();
    }

    private static bool CloseGap(TileZone start, int member)
    {
        Gap.Clear();
        Gap.Add(start);
        Mark(ref _visited, start.id, member);
        for (int index = 0; index < Gap.Count; index++)
        {
            TileZone[] neighbours = Gap[index].neighbours;
            // 少一面就是挨着地图边
            if (neighbours == null || neighbours.Length < 4) return false;
            for (int n = 0; n < neighbours.Length; n++)
            {
                TileZone next = neighbours[n];
                if (next == null) return false;
                if (Marked(_member, next.id, member)) continue;
                if (next.city != null) return false;
                if (Gap.Contains(next)) continue;
                if (Gap.Count >= MaxGapZones) return false;
                Gap.Add(next);
                Mark(ref _visited, next.id, member);
            }
        }
        return true;
    }

    // 国土中间的无主空地(没有任何城市的区块)不该把领土切成两块：连通判断允许跨过最多
    // MaxNeutralBridgeZones 个无主区块把两侧桥接起来；第三方国家的区块一律不能跨。
    private const int MaxNeutralBridgeZones = 2;

    private static void FindLargestConnectedComponent(List<TileZone> zones)
    {
        Largest.Clear();
        int member = NextStamp();
        for (int i = 0; i < zones.Count; i++) Mark(ref _member, zones[i].id, member);
        for (int i = 0; i < zones.Count; i++)
        {
            TileZone start = zones[i];
            if (Marked(_visited, start.id, member)) continue;
            Mark(ref _visited, start.id, member);
            // 桥的标记各片各算：同一块空地可以给几片当桥
            int walk = NextStamp();
            Walk.Clear();
            BridgeQueue.Clear();
            BridgeQueue.Enqueue((start, 0));
            while (BridgeQueue.Count > 0)
            {
                (TileZone zone, int gap) = BridgeQueue.Dequeue();
                bool friendly = Marked(_member, zone.id, member);
                if (friendly) Walk.Add(zone);
                TileZone[] neighbours = zone.neighbours;
                if (neighbours == null) continue;
                for (int n = 0; n < neighbours.Length; n++)
                {
                    TileZone neighbour = neighbours[n];
                    if (neighbour == null) continue;
                    int id = neighbour.id;
                    if (Marked(_member, id, member))
                    {
                        if (Marked(_visited, id, member)) continue;
                        Mark(ref _visited, id, member);
                        BridgeQueue.Enqueue((neighbour, 0));
                        continue;
                    }
                    // 只有无国籍空地可以当桥；别国领土(含中立部落的城)不能跨
                    if (neighbour.city != null) continue;
                    int nextGap = (friendly ? 0 : gap) + 1;
                    if (nextGap > MaxNeutralBridgeZones) continue;
                    if (Marked(_bridge, id, walk) && _bridgeGap[id] <= nextGap) continue;
                    Mark(ref _bridge, id, walk);
                    if (_bridgeGap.Length < _bridge.Length) global::System.Array.Resize(ref _bridgeGap, _bridge.Length);
                    _bridgeGap[id] = (byte)nextGap;
                    BridgeQueue.Enqueue((neighbour, nextGap));
                }
            }
            if (Walk.Count <= Largest.Count) continue;
            Largest.Clear();
            Largest.AddRange(Walk);
        }
    }

    private static int NextStamp()
    {
        if (_stamp == int.MaxValue)
        {
            _stamp = 0;
            _member = new int[_member.Length];
            _visited = new int[_visited.Length];
            _bridge = new int[_bridge.Length];
        }
        return ++_stamp;
    }

    private static bool Marked(int[] marks, int id, int stamp) => id >= 0 && id < marks.Length && marks[id] == stamp;

    private static void Mark(ref int[] marks, int id, int stamp)
    {
        if (id < 0) return;
        if (id >= marks.Length) global::System.Array.Resize(ref marks, Mathf.Max(id + 1, marks.Length * 2));
        marks[id] = stamp;
    }

    public static int CalculateZoneSignature(List<TileZone> zones)
    {
        unchecked
        {
            int sum = 0, xor = 0;
            for (int i = 0; i < zones.Count; i++)
            {
                int value = zones[i].id * 397;
                sum += value;
                xor ^= value + (value << 11);
            }
            return (zones.Count * 486187739) ^ sum ^ xor;
        }
    }

    public static TerritoryPlacement BuildPointPlacement(List<Vector3> points, string text, TerritoryLabelStyle style)
    {
        if (points == null || points.Count == 0) return default;
        Vector3 centroid = Vector3.zero;
        for (int i = 0; i < points.Count; i++) centroid += points[i];
        centroid /= points.Count;
        float angle = style.orientation == TerritoryLabelOrientation.Horizontal ? 0f :
            style.orientation == TerritoryLabelOrientation.Vertical ? 90f : CalculatePrincipalAngle(points, centroid);
        float radians = angle * Mathf.Deg2Rad;
        Vector3 axis = new Vector3(Mathf.Cos(radians), Mathf.Sin(radians));
        Vector3 normal = new Vector3(-axis.y, axis.x);
        GetProjectedBounds(points, axis, normal, out float minAlong, out float maxAlong,
            out float minAcross, out float maxAcross);
        float aspect = EstimateTextAspect(text, style.rich_text);
        float halfHeight = Mathf.Min((maxAlong - minAlong) / (2f * aspect),
            (maxAcross - minAcross) * 0.5f) * Mathf.Clamp(style.territory_padding, 0.5f, 0.94f);
        if (halfHeight <= 0.2f) return default;
        float halfWidth = halfHeight * aspect;
        float curvature = CalculateTerritoryCurvature(points, centroid, axis, halfWidth, halfHeight,
            style.arc_curvature);
        return TerritoryPlacement.Create(centroid, axis, halfWidth, halfHeight, curvature);
    }

    private static List<float> BuildCandidateAngles(float principalAngle, TerritoryLabelOrientation orientation)
    {
        List<float> result = new List<float>(9);
        if (orientation == TerritoryLabelOrientation.Horizontal) result.Add(0f);
        else if (orientation == TerritoryLabelOrientation.Vertical) result.Add(90f);
        else
        {
            for (int offset = -30; offset <= 30; offset += 10) AddUniqueAngle(result, principalAngle + offset);
            AddUniqueAngle(result, 0f);
            AddUniqueAngle(result, 90f);
        }
        return result;
    }

    private static void AddUniqueAngle(List<float> angles, float angle)
    {
        angle = NormalizeReadableAngle(angle);
        for (int i = 0; i < angles.Count; i++)
            if (Mathf.Abs(Mathf.DeltaAngle(angles[i], angle)) < 1f) return;
        angles.Add(angle);
    }

    private static float NormalizeReadableAngle(float angle)
    {
        while (angle > 90f) angle -= 180f;
        while (angle < -90f) angle += 180f;
        return angle;
    }

    private static List<Vector3> BuildCandidateCenters(List<TileZone> component, Vector3 centroid)
    {
        List<Vector3> result = new List<Vector3>(Mathf.Min(component.Count, MaxCandidateCenters) + 1);
        Vector3 nearest = ZoneCenter(component[0]);
        float nearestDistance = (nearest - centroid).sqrMagnitude;
        for (int i = 1; i < component.Count; i++)
        {
            Vector3 point = ZoneCenter(component[i]);
            float distance = (point - centroid).sqrMagnitude;
            if (distance >= nearestDistance) continue;
            nearestDistance = distance;
            nearest = point;
        }
        result.Add(nearest);
        int count = Mathf.Min(component.Count, MaxCandidateCenters);
        for (int i = 0; i < count; i++)
        {
            int index = count == 1 ? 0 : Mathf.RoundToInt(i * (component.Count - 1f) / (count - 1f));
            Vector3 point = ZoneCenter(component[index]);
            if ((point - nearest).sqrMagnitude > 0.1f) result.Add(point);
        }
        return result;
    }

    private static float CalculatePrincipalAngle(List<TileZone> zones, Vector3 centroid)
    {
        float xx = 0f, xy = 0f, yy = 0f;
        for (int i = 0; i < zones.Count; i++)
        {
            Vector3 delta = ZoneCenter(zones[i]) - centroid;
            xx += delta.x * delta.x;
            xy += delta.x * delta.y;
            yy += delta.y * delta.y;
        }
        return NormalizeReadableAngle(0.5f * Mathf.Atan2(2f * xy, xx - yy) * Mathf.Rad2Deg);
    }

    private static float CalculatePrincipalAngle(List<Vector3> points, Vector3 centroid)
    {
        float xx = 0f, xy = 0f, yy = 0f;
        for (int i = 0; i < points.Count; i++)
        {
            Vector3 delta = points[i] - centroid;
            xx += delta.x * delta.x;
            xy += delta.x * delta.y;
            yy += delta.y * delta.y;
        }
        return NormalizeReadableAngle(0.5f * Mathf.Atan2(2f * xy, xx - yy) * Mathf.Rad2Deg);
    }

    private static Vector3 CalculateZoneCentroid(List<TileZone> zones)
    {
        Vector3 result = Vector3.zero;
        for (int i = 0; i < zones.Count; i++) result += ZoneCenter(zones[i]);
        return result / zones.Count;
    }

    // Measure the territory's middle path in seven slices. This preserves a straight label for
    // straight countries and only bends labels where the country itself bends.
    private static float CalculateTerritoryCurvature(List<TileZone> zones, Vector3 center, Vector3 axis,
        float halfWidth, float halfHeight, float maximumCurvature)
    {
        if (zones == null || zones.Count < 3) return 0f;
        Vector3[] points = new Vector3[zones.Count];
        for (int i = 0; i < zones.Count; i++) points[i] = ZoneCenter(zones[i]);
        return CalculateTerritoryCurvature(points, center, axis, halfWidth, halfHeight, maximumCurvature);
    }

    private static float CalculateTerritoryCurvature(IList<Vector3> points, Vector3 center, Vector3 axis,
        float halfWidth, float halfHeight, float maximumCurvature)
    {
        const int sliceCount = 7;
        if (points == null || points.Count < 3 || halfWidth <= 0.01f || halfHeight <= 0.01f) return 0f;
        Vector3 normal = new Vector3(-axis.y, axis.x);
        float minAlong = float.MaxValue;
        float maxAlong = float.MinValue;
        for (int i = 0; i < points.Count; i++)
        {
            float along = Vector3.Dot(points[i] - center, axis);
            minAlong = Mathf.Min(minAlong, along);
            maxAlong = Mathf.Max(maxAlong, along);
        }
        float span = maxAlong - minAlong;
        if (span <= 0.1f) return 0f;

        float[] offsets = new float[sliceCount];
        int[] counts = new int[sliceCount];
        for (int i = 0; i < points.Count; i++)
        {
            Vector3 delta = points[i] - center;
            float along = Vector3.Dot(delta, axis);
            int slice = Mathf.Clamp(Mathf.FloorToInt((along - minAlong) / span * sliceCount), 0,
                sliceCount - 1);
            offsets[slice] += Vector3.Dot(delta, normal);
            counts[slice]++;
        }

        int first = -1;
        int last = -1;
        for (int i = 0; i < sliceCount; i++)
        {
            if (counts[i] == 0) continue;
            offsets[i] /= counts[i];
            if (first < 0) first = i;
            last = i;
        }
        if (first < 0 || last - first < 2) return 0f;

        float residualSum = 0f;
        float weightSum = 0f;
        for (int i = first + 1; i < last; i++)
        {
            if (counts[i] == 0) continue;
            float progress = (i - first) / (float)(last - first);
            float baseline = Mathf.Lerp(offsets[first], offsets[last], progress);
            float profile = 4f * progress * (1f - progress);
            residualSum += (offsets[i] - baseline) * profile;
            weightSum += profile * profile;
        }
        if (weightSum <= 0.01f) return 0f;

        float bend = residualSum / weightSum;
        float usableCurvature = Mathf.Min(Mathf.Abs(maximumCurvature), halfHeight * 0.45f / halfWidth);
        return Mathf.Clamp(bend / halfWidth, -usableCurvature, usableCurvature);
    }

    private static void GetProjectedBounds(List<TileZone> zones, Vector3 axis, Vector3 normal,
        out float minAlong, out float maxAlong, out float minAcross, out float maxAcross)
    {
        minAlong = minAcross = float.MaxValue;
        maxAlong = maxAcross = float.MinValue;
        float alongRadius = ZoneSize * 0.5f * (Mathf.Abs(axis.x) + Mathf.Abs(axis.y));
        float acrossRadius = ZoneSize * 0.5f * (Mathf.Abs(normal.x) + Mathf.Abs(normal.y));
        for (int i = 0; i < zones.Count; i++)
        {
            Vector3 center = ZoneCenter(zones[i]);
            float along = Vector3.Dot(center, axis);
            float across = Vector3.Dot(center, normal);
            minAlong = Mathf.Min(minAlong, along - alongRadius);
            maxAlong = Mathf.Max(maxAlong, along + alongRadius);
            minAcross = Mathf.Min(minAcross, across - acrossRadius);
            maxAcross = Mathf.Max(maxAcross, across + acrossRadius);
        }
    }

    private static void GetProjectedBounds(List<Vector3> points, Vector3 axis, Vector3 normal,
        out float minAlong, out float maxAlong, out float minAcross, out float maxAcross)
    {
        minAlong = minAcross = float.MaxValue;
        maxAlong = maxAcross = float.MinValue;
        for (int i = 0; i < points.Count; i++)
        {
            float along = Vector3.Dot(points[i], axis);
            float across = Vector3.Dot(points[i], normal);
            minAlong = Mathf.Min(minAlong, along);
            maxAlong = Mathf.Max(maxAlong, along);
            minAcross = Mathf.Min(minAcross, across);
            maxAcross = Mathf.Max(maxAcross, across);
        }
    }

    private static Vector3 ZoneCenter(TileZone zone)
    {
        return new Vector3(zone.x * ZoneSize + ZoneSize * 0.5f, zone.y * ZoneSize + ZoneSize * 0.5f);
    }

    private static float EstimateTextAspect(string value, bool richText)
    {
        if (string.IsNullOrWhiteSpace(value)) return 1.5f;
        float width = 0f;
        float maxWidth = 0f;
        int lineCount = 1;
        // 小字行：平常在名字下面，以 <size= 开头的是写在名字上方(见 TerritoryLabelRenderer)
        bool above = richText && value.TrimStart().StartsWith("<size=", global::System.StringComparison.Ordinal);
        for (int i = 0; i < value.Length; i++)
        {
            char character = value[i];
            if (richText && character == '<')
            {
                int tagEnd = value.IndexOf('>', i + 1);
                if (tagEnd >= 0) { i = tagEnd; continue; }
            }
            if (character == '\n')
            {
                maxWidth = Mathf.Max(maxWidth, width);
                width = 0f;
                lineCount++;
                continue;
            }
            float glyphScale = richText && (above ? lineCount == 1 : lineCount > 1) ? 0.55f : 1f;
            if (char.IsWhiteSpace(character)) width += 0.35f * glyphScale;
            else if (character >= '\u3400' && character <= '\u9fff') width += glyphScale;
            else if (char.IsUpper(character)) width += 0.72f * glyphScale;
            else width += 0.58f * glyphScale;
        }
        maxWidth = Mathf.Max(maxWidth, width);
        return Mathf.Clamp(maxWidth * 1.08f / Mathf.Max(1f, lineCount * 0.92f), 1.4f, 24f);
    }
}
