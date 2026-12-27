using System;
using System.Collections.Generic;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.GameClassExtensions;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 这支军是什么来头，地图上照它在兵牌外面画一圈标识(用户 2026-12-23 "中央军也没有单独的图标吗"
// "西方的话也要区分十字军""宗教的军和骑士团什么的")。只读，只给画图用：
//   · 骑士团的军；教廷的军；正在打圣战的国家的军(伊斯兰的画新月，别的画十字)；
//   · 帝国中央自己的军，照皇帝冠图的分法各文明一种(用户 2026-12-23 "稍微多点文明细节")，没有自己纹样的用素环。
//     只守本地的地方军、民兵没有标识；
//   · 带自己旗号出征的伯爵军：印心换家徽，不加外圈
public static class CorpsIdentity
{
    public enum Crest { None, Huaxia, West, Arabic, Youmu, India, Japan, Aztec, Ojibwe, Other, Crusade, Order, Papal, Islam, House }

    // 谱系(CultureDoctrines.SetOf，与皇帝的冠同一口径) → 中央军的标识；没列的(澳宋)用素环
    private static readonly Dictionary<string, Crest> Central = new(StringComparer.Ordinal)
    {
        [CultureDoctrines.Huaxia] = Crest.Huaxia,
        ["roma"] = Crest.West,
        ["arabic"] = Crest.Arabic,
        ["youmu"] = Crest.Youmu,
        ["india"] = Crest.India,
        ["japan"] = Crest.Japan,
        ["aztec"] = Crest.Aztec,
        ["ojibwe"] = Crest.Ojibwe
    };

    // 一国的来头记这么多秒：要翻帝国、宗教、战争，兵牌每次重排都要问
    private const float KeepSeconds = 2f;
    private static readonly Dictionary<long, (Crest crest, float at)> ByKingdom = new();
    private static MapBox _world;

    public static Crest Of(Kingdom kingdom, CorpsData corps)
    {
        if (kingdom?.data == null || corps == null || corps.militia) return Crest.None;
        if (CorpsSystem.IsBanner(corps)) return Crest.House;
        if (corps.order_id >= 0) return corps.company_id >= 0 ? Crest.None : Crest.Order;
        Crest crest = OfRealm(kingdom);
        return crest != Crest.None && FormationSystem.LocalCommand(corps) ? Crest.None : crest;
    }

    private static Crest OfRealm(Kingdom kingdom)
    {
        if (!ReferenceEquals(_world, World.world))
        {
            _world = World.world;
            ByKingdom.Clear();
        }
        float now = Time.unscaledTime;
        if (ByKingdom.TryGetValue(kingdom.id, out var known) && now >= known.at && now - known.at < KeepSeconds) return known.crest;
        Crest crest = Judge(kingdom);
        ByKingdom[kingdom.id] = (crest, now);
        return crest;
    }

    private static Crest Judge(Kingdom kingdom)
    {
        if (kingdom.isRekt()) return Crest.None;
        if (kingdom.GetKingdomType() == KingdomType.Feudalism_papal_state) return Crest.Papal;
        string set = CultureDoctrines.SetOf(CultureService.GetRealmCulture(kingdom));
        // 号召来的一方才算；守方是被讨伐的
        if (PapacySystem.ActiveCrusade(kingdom.religion) is { } crusade &&
            (crusade.isAttacker(kingdom) || FrontSystem.Realm(kingdom) is { } realm && crusade.isAttacker(realm)))
            return set == "arabic" ? Crest.Islam : Crest.Crusade;
        if (kingdom.GetEmpire()?.CoreKingdom != kingdom) return Crest.None;
        return Central.TryGetValue(set, out Crest crest) ? crest : Crest.Other;
    }
}
