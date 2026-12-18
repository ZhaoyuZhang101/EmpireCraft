using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.AI.KingdomAI;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 末世民变的落点与收场(用户 2026-12-19，见 UprisingRules)：苛政民变(HarshRuleSystem.TryUprising)的名额照旧按王朝积弊算，
//   · 偏向朝廷直辖：世袭军府(割据的节度使)的城挑起事时排到后面，忠诚惩罚也只吃帝国苛政的几成；
//   · 藩镇拥兵自保：轮到军府境内起事，按强弱有机会当场镇压或招安，不立新政权；
//   · 合流：附近已有民变军的，新起的城投过去，不每城另立一个小政权(王仙芝、黄巢那样的大股横穿诸镇)；
//   · 久不成事就散：满几年还只一两座城的民变军，近旁有大股就归附，没有就溃散，城回原主。
// 只认本帝国苛政、地权起事的民变军(缘由记在 last_rebellion_cause)，别的叛乱不管。只在主线程调用
public static class LateUprisings
{
    private static UprisingRules Rules => UprisingRules.Config;

    // 割据的世袭军府(朝廷之外、自掌军政的一镇)
    private static bool Garrison(Kingdom kingdom, Empire empire) =>
        kingdom?.data != null && !kingdom.isRekt() && empire != null && kingdom.GetEmpire() == empire && kingdom != empire.CoreKingdom &&
        EmpireCraftKingdomBehCheckKingdomType.IsHereditaryGarrison(kingdom, kingdom.GetRegime());

    private static bool Strong(Kingdom kingdom) => (kingdom.cities?.Count ?? 0) >= Rules.strong_cities;

    // 这座城吃帝国苛政的几成(忠诚惩罚用)
    public static float BurdenShare(Kingdom kingdom, Empire empire)
    {
        bool garrison = Garrison(kingdom, empire);
        return Rules.BurdenShare(garrison, garrison && Strong(kingdom));
    }

    // 挑起事之城的排序：忠诚加上这个，军府的排到后面
    public static float Bias(Kingdom kingdom, Empire empire)
    {
        bool garrison = Garrison(kingdom, empire);
        return Rules.Bias(garrison, garrison && Strong(kingdom));
    }

    // 军府当场镇下去了：答 true 不再起事(记冷却与史书)
    public static bool Suppressed(Empire empire, City city)
    {
        Kingdom lord = city?.kingdom;
        bool garrison = Garrison(lord, empire);
        if (!garrison || Random.value >= Rules.SuppressChance(true, Strong(lord))) return false;
        city.GetOrCreate().last_harsh_uprising = World.world.getCurWorldTime();
        bool pacified = Random.value < Rules.pacify_share;
        string text = string.Format(LM.Get(pacified ? "late_uprising_pacified" : "late_uprising_suppressed"), city.GetCityName(), lord.GetKingdomName());
        EventRecorder.Record(empire, text, lord.RulerPerson(), lord);
        return true;
    }

    // 本帝国眼下的民变军(苛政、地权起事，正与本帝国的成员交战)
    private static List<Kingdom> Rebels(Empire empire)
    {
        var result = new List<Kingdom>();
        if (empire == null || World.world?.wars == null) return result;
        foreach (War war in World.world.wars)
        {
            if (war == null || war.hasEnded()) continue;
            Kingdom rebel = war.getMainAttacker(), lord = war.getMainDefender();
            if (rebel?.data == null || rebel.isRekt() || lord?.data == null || lord.GetEmpire() != empire || rebel.GetEmpire() == empire ||
                result.Contains(rebel) || (rebel.cities?.Count ?? 0) == 0) continue;
            var cause = rebel.GetOrCreate().last_rebellion_cause;
            if (cause == null || cause.origin_empire_id != empire.id ||
                cause.reason_key is not ("rebellion_reason_harsh_rule" or "rebellion_reason_land")) continue;
            result.Add(rebel);
        }
        return result;
    }

    private static bool Near(Kingdom rebel, City city)
    {
        if (rebel.cities == null) return false;
        Vector2 at = city.city_center;
        foreach (City own in rebel.cities)
        {
            if (own == null || own.isRekt()) continue;
            if (city.neighbours_cities != null && city.neighbours_cities.Contains(own)) return true;
            if (Rules.Near(Vector2.Distance(at, own.city_center))) return true;
        }
        return false;
    }

    private static bool AtWar(Kingdom a, Kingdom b) => a.isInWarWith(b) || b.isInWarWith(a);

    // 合流：附近有民变军就投过去(要与这城的原主开战)。答 true 是投成了
    public static bool TryMerge(Empire empire, City city, float burden)
    {
        Kingdom origin = city?.kingdom;
        if (empire == null || origin == null) return false;
        Kingdom host = Rebels(empire).Where(rebel => rebel != origin && Near(rebel, city))
            .OrderByDescending(rebel => rebel.cities.Count).FirstOrDefault();
        if (host == null) return false;
        if (!AtWar(host, origin))
        {
            War war = World.world.diplomacy.startWar(host, origin, WarTypeLibrary.rebellion);
            if (war == null) return false;
            war.SetEmpireWarType(EmpireWarType.地方叛乱);
            war.data.name = string.Format(LM.Get("harsh_uprising_war_name"), city.GetCityName());
        }
        string name = city.GetCityName();
        city.joinAnotherKingdom(host, pCaptured: true, pRebellion: true);
        if (city.kingdom != host) return false;
        city.GetOrCreate().last_harsh_uprising = World.world.getCurWorldTime();
        RebellionStartupService.RaiseUprisingMilitia(host, burden / 100f, new[] { city });
        EventRecorder.Record(empire, string.Format(LM.Get("late_uprising_merged"), name, host.GetKingdomName()), host.RulerPerson(), host);
        return true;
    }

    // 每年(HarshRuleSystem.Update 末尾)：久不成事的小股归附近旁大股，或溃散、城回原主
    public static void Tidy(Empire empire)
    {
        List<Kingdom> rebels = Rebels(empire);
        if (rebels.Count == 0) return;
        int done = 0;
        foreach (Kingdom rebel in rebels.OrderBy(rebel => rebel.cities.Count).ToList())
        {
            if (done >= Rules.tidy_most) break;
            if (rebel.isRekt() || rebel.cities == null) continue;
            int years = Date.getYearsSince(rebel.data.created_time);
            if (!Rules.Fades(rebel.cities.Count, years)) continue;
            List<City> cities = rebel.cities.Where(city => city != null && !city.isRekt()).ToList();
            if (cities.Count == 0) continue;
            Kingdom host = rebels.Where(other => other != rebel && !other.isRekt() && other.cities.Count > rebel.cities.Count &&
                                                 cities.Any(city => Near(other, city)))
                .OrderByDescending(other => other.cities.Count).FirstOrDefault();
            string name = rebel.GetKingdomName();
            if (host != null)
            {
                foreach (City city in cities) city.joinAnotherKingdom(host, pCaptured: true, pRebellion: true);
                EventRecorder.Record(empire, string.Format(LM.Get("late_uprising_joined"), name, host.GetKingdomName()), host.RulerPerson(), host);
                done++;
                continue;
            }
            // 散了：城回与它交战的那一家(本帝国的成员)
            Kingdom lord = rebel.getWars().Where(war => war != null && !war.hasEnded() && war.getMainAttacker() == rebel)
                .Select(war => war.getMainDefender()).FirstOrDefault(kingdom => kingdom?.data != null && !kingdom.isRekt() && kingdom.GetEmpire() == empire);
            if (lord == null) continue;
            foreach (City city in cities) city.joinAnotherKingdom(lord, pCaptured: true, pRebellion: false);
            EventRecorder.Record(empire, string.Format(LM.Get("late_uprising_faded"), name, lord.GetKingdomName()), lord.RulerPerson(), lord);
            done++;
        }
    }
}
