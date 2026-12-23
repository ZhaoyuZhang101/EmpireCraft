using System;
using System.Collections.Generic;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using HarmonyLib;
using NeoModLoader.api;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.GamePatches;

// 原版的战争标记(箭头 + 刀盾图标)从主攻方都城画到主守方都城：大国的都城离前线很远，
// 箭头横跨大半张地图，看起来像隔着别国开战。改为画在两边离得最近的两座城之间
// (帝国一方连同成员国的城一起算)，刀盾图标也放在这两座城上。最近的一对城每两秒重找一次。
// 屏上已经有这场仗的军团路径、进攻线(见 CorpsRoutes)时不画这一支，免得两种箭头各指各的；还没出兵的仗照画。
public class WarMarkerPatch : GamePatch
{
    public ModDeclare declare { get; set; }

    private const float RefreshSeconds = 2f;
    // 没指着哪国时(用户 2026-12-19 嫌满屏刀盾)：只画两边城最多的这么几场，刀盾也小一号；指着一国时它的仗全画
    private const int QuietWars = 6;
    private const float QuietScale = 0.36f;
    private static readonly HashSet<War> Shown = new();
    private static readonly List<War> Ranked = new();
    private static readonly Dictionary<War, int> Sizes = new();
    private static readonly Dictionary<long, (City from, City to, float at)> Ends = new();
    private static bool _failed;

    public void Initialize()
    {
        new Harmony(nameof(WarMarkerPatch)).Patch(AccessTools.Method(typeof(QuantumSpriteLibrary), "drawWars"),
            prefix: new HarmonyMethod(typeof(WarMarkerPatch), nameof(Before)));
    }

    private static bool Before(QuantumSpriteAsset pAsset)
    {
        if (_failed) return true;
        try
        {
            Draw(pAsset);
            return false;
        }
        catch (Exception exception)
        {
            _failed = true;
            LogService.LogWarning($"[EmpireCraft][战争标记] 改用原版画法: {exception.Message}");
            return true;
        }
    }

    // 同原版 drawWars，只把两端换成离得最近的两座城
    private static void Draw(QuantumSpriteAsset pAsset)
    {
        if (!PlayerConfig.optionBoolEnabled("marks_wars")) return;
        QuantumSpriteLibrary._wars_pos_sword_main.Clear();
        QuantumSpriteLibrary._wars_pos_shields_main.Clear();
        // AI 势力图层只画 AI 定的主攻(见 AiRulerMap)
        if (World.world.wars.Count == 0 || EmpireCraft.Scripts.Layer.AiRealmMap.Active) return;
        Kingdom hovered = null;
        foreach (Kingdom kingdom in World.world.kingdoms)
            if (kingdom.isCursorOver())
            {
                hovered = kingdom;
                break;
            }
        Shown.Clear();
        if (hovered == null)
        {
            Ranked.Clear();
            Sizes.Clear();
            foreach (War war in World.world.wars)
                if (!war.hasEnded() && !war.isTotalWar() && war.main_attacker?.data != null && war.main_defender?.data != null)
                {
                    Ranked.Add(war);
                    Sizes[war] = Size(war);
                }
            Ranked.Sort((a, b) => Sizes[b].CompareTo(Sizes[a]));
            for (int i = 0; i < Ranked.Count && i < QuietWars; i++) Shown.Add(Ranked[i]);
        }
        foreach (War war in World.world.wars)
        {
            // 两边够不着的不画(见 WarReach，久不接触自会判和)
            if (war.hasEnded() || war.isTotalWar() || EmpireCraft.Scripts.GeneralSystems.WarReach.IsFar(war)) continue;
            if (hovered == null && !Shown.Contains(war)) continue;
#if !EC_SERVER
            if (EmpireCraft.Scripts.UI.Components.CorpsMapRenderer.ShowsArrowsOf(war)) continue;
#endif
            float alpha = 1f;
            if (hovered != null)
            {
                bool involved = war.hasKingdom(hovered);
                pAsset.base_scale = involved ? 1f : 0.2f;
                alpha = involved ? 1f : 0.1f;
            }
            else pAsset.base_scale = QuietScale;
            Kingdom attacker = war.main_attacker, defender = war.main_defender;
            if (attacker.isRekt() || defender.isRekt() || !attacker.hasCapital() || !defender.hasCapital()) continue;
            (City from, City to) = Endpoints(war, attacker, defender);
            if (from == null || to == null) continue;
            Vector3 start = from.city_center, end = to.city_center;
            start.y -= 20f;
            end.y -= 20f;
            start.z = pAsset.base_scale;
            end.z = pAsset.base_scale;
            QuantumSpriteLibrary._wars_pos_sword_main.Add(start);
            QuantumSpriteLibrary._wars_pos_shields_main.Add(end);
            pAsset.base_scale *= 0.6f;
            QuantumSpriteArrows arrows = QuantumSpriteLibrary.drawArrowQuantumSprite(pAsset, start, end, ref Toolbox.color_white);
            Color color = attacker.getColor().getColorMainSecond();
            color.a = alpha;
            if (arrows != null)
            {
                arrows.spriteArrowMiddle.color = color;
                arrows.spriteArrowMiddle.sortingOrder = -1;
            }
        }
    }

    // 一场仗多大：两边(连同帝国成员)的城数
    private static int Size(War war) => Count(war.main_attacker) + Count(war.main_defender);

    private static int Count(Kingdom kingdom)
    {
        Empire empire = kingdom.GetEmpire();
        if (empire?.CoreKingdom != kingdom) return kingdom.cities?.Count ?? 0;
        int count = 0;
        foreach (Kingdom member in empire.kingdoms_list)
            if (member?.cities != null && !member.isRekt()) count += member.cities.Count;
        return count;
    }

    private static (City from, City to) Endpoints(War war, Kingdom attacker, Kingdom defender)
    {
        float now = Time.realtimeSinceStartup;
        long id = war.data.id;
        if (Ends.TryGetValue(id, out var cached) && now - cached.at < RefreshSeconds && Valid(cached.from, attacker) &&
            Valid(cached.to, defender))
            return (cached.from, cached.to);
        List<City> ours = Cities(attacker), theirs = Cities(defender);
        City bestFrom = attacker.capital, bestTo = defender.capital;
        float best = float.MaxValue;
        foreach (City a in ours)
        foreach (City b in theirs)
        {
            float distance = ((Vector2)a.city_center - (Vector2)b.city_center).sqrMagnitude;
            if (distance >= best) continue;
            best = distance;
            bestFrom = a;
            bestTo = b;
        }
        if (Ends.Count > 256) Ends.Clear();
        Ends[id] = (bestFrom, bestTo, now);
        return (bestFrom, bestTo);
    }

    private static bool Valid(City city, Kingdom side) =>
        city?.data != null && !city.isRekt() && city.kingdom != null && Realm(city.kingdom) == Realm(side);

    private static Kingdom Realm(Kingdom kingdom) => kingdom?.GetEmpire()?.CoreKingdom ?? kingdom;

    // 这一方的城：帝国中央连同成员国，其余就是本国
    private static List<City> Cities(Kingdom kingdom)
    {
        var result = new List<City>();
        Empire empire = kingdom.GetEmpire();
        IEnumerable<Kingdom> members = empire?.CoreKingdom == kingdom ? empire.kingdoms_list : new[] { kingdom };
        foreach (Kingdom member in members)
        {
            if (member?.cities == null || member.isRekt()) continue;
            foreach (City city in member.cities)
                if (city?.data != null && !city.isRekt() && city.isValidTargetForWar()) result.Add(city);
        }
        return result;
    }
}
