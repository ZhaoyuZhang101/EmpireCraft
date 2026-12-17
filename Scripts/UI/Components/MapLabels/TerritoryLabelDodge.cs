using System;
using System.Collections.Generic;

namespace EmpireCraft.Scripts.UI.Components;

// 国名让开地图上的皇帝、权臣、教宗标记(用户 2026-12-18 "这个文字会挡着图标")：标记是固定像素大小，国名按国土排版，
// 镜头一拉远两样就叠在一起。只算数，不碰界面：坐标以国名原来的中心为原点、字的长轴为横，单位是屏幕像素。
//   · 没撞上的不动；撞上了横竖各找贴着标记边的几个位置，挑挪得最近、又还在自己国土里的；
//   · 原大小挪不开，缩到八五成、七成再找；都不行就留在原处(标记画在字上面，图标总看得见)；
//   · 上一帧让到哪边，这一帧差不多就还在哪边，缩放镜头时不来回跳
public static class TerritoryLabelDodge
{
    public readonly struct Spot
    {
        public readonly float X, Y, Radius;
        public Spot(float x, float y, float radius) { X = x; Y = y; Radius = radius; }
    }

    public readonly struct Move
    {
        public readonly float X, Y, Scale;
        public Move(float x, float y, float scale) { X = x; Y = y; Scale = scale; }
        public static readonly Move None = new(0f, 0f, 1f);
        public bool Still => X == 0f && Y == 0f && Scale == 1f;
    }

    // 与标记之间至少留几像素；让开以后出自己国土的部分至多比原来多几成；缩一成折合多挪几像素、出界一成折合几像素
    public const float Clearance = 3f, MaxSpill = 0.4f, ShrinkCost = 16f, SpillCost = 12f;
    // 还在上一帧那一边的少算几成
    private const float KeepSide = 0.7f;
    private static readonly float[] Sizes = { 1f, 0.85f, 0.7f };
    private static readonly List<float> Xs = new(), Ys = new();

    public static bool Hits(float x, float y, float halfWidth, float halfHeight, IReadOnlyList<Spot> spots)
    {
        for (int i = 0; i < spots.Count; i++)
        {
            float dx = Math.Max(0f, Math.Abs(spots[i].X - x) - halfWidth), dy = Math.Max(0f, Math.Abs(spots[i].Y - y) - halfHeight);
            float reach = spots[i].Radius + Clearance - 0.01f;
            if (dx * dx + dy * dy < reach * reach) return true;
        }
        return false;
    }

    // inside(x, y, 半宽, 半高)：字挪到那里，有几成落在自己国土里
    public static Move Find(float halfWidth, float halfHeight, IReadOnlyList<Spot> spots, Func<float, float, float, float, float> inside, Move last)
    {
        if (spots.Count == 0 || halfWidth <= 0f || halfHeight <= 0f || !Hits(0f, 0f, halfWidth, halfHeight, spots)) return Move.None;
        float home = inside(0f, 0f, halfWidth, halfHeight), best = float.MaxValue;
        Move found = Move.None;
        foreach (float size in Sizes)
        {
            float width = halfWidth * size, height = halfHeight * size, shrink = (1f - size) * 10f * ShrinkCost;
            if (shrink >= best) break;
            Xs.Clear();
            Ys.Clear();
            Xs.Add(0f);
            Ys.Add(0f);
            for (int i = 0; i < spots.Count; i++)
            {
                float reach = spots[i].Radius + Clearance;
                Xs.Add(spots[i].X + reach + width);
                Xs.Add(spots[i].X - reach - width);
                Ys.Add(spots[i].Y + reach + height);
                Ys.Add(spots[i].Y - reach - height);
            }
            foreach (float x in Xs)
            foreach (float y in Ys)
            {
                float cost = (float)Math.Sqrt(x * x + y * y) + shrink;
                if (!last.Still && SameSide(x, last.X) && SameSide(y, last.Y)) cost *= KeepSide;
                if (cost >= best || Hits(x, y, width, height, spots)) continue;
                float spill = home - inside(x, y, width, height);
                if (spill > MaxSpill) continue;
                cost += Math.Max(0f, spill) * 10f * SpillCost;
                if (cost >= best) continue;
                best = cost;
                found = new Move(x, y, size);
            }
        }
        return found;
    }

    private static bool SameSide(float a, float b) => Math.Abs(a) < 1f ? Math.Abs(b) < 1f : a * b > 0f;
}
