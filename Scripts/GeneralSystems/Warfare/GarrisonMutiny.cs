using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 戍卒久戍哗变、裁驿裁兵(用户 2026-12-22 "继续做后面几条末年设定"，选了"戍卒久戍哗变"，对策走朝堂奏议)：
//   · 边镇的军(见 BorderPostSystem)戍满几年还不得归，朝廷又欠饷，每年有机会哗变：军中推一个小校为首，杀了主将，
//     以镇城自成一军(同边将据镇起兵，见 ThroneSuspicion.Secede)，誓还家乡——家乡是这支军兵员出得最多的那座城，离镇城够远才想家；
//     哗变的戍卒当流寇(见 RovingBands)，每月往家乡方向打一座守军单薄的城，打到家乡、或走够两年，就地成了寻常流寇；
//   · 裁驿裁兵(见 TempFac_裁驿裁兵)：国库吃紧时裁掉驿站和一部分常备军(边镇、禁军不裁)，几年内养路钱打折(见 RoadBuildingSystem.Upkeep)；
//     被裁的驿卒营兵流落民间，这几年里民间起事声势更大(见 LateDynasty.OnRebellion)。
// 数在 LateDynastyRules.json 的 mutiny 一节。年结(见 LateDynasty)，只在主线程
public static class GarrisonMutiny
{
    private static LateDynastyRules.MutinyRules Rules => LateDynastyRules.Config.mutiny;
    private const string Tag = "[EmpireCraft][戍卒]";

    private static bool Alive(City city) => city?.data != null && !city.isRekt();

    #region 对外

    // 哗变戍卒的家乡(还在往家走的；没有为空)
    public static City Home(Kingdom band)
    {
        if (band?.data == null || band.isRekt()) return null;
        var data = band.GetOrCreate();
        if (data.mutiny_home_city_id < 0) return null;
        City home = World.world.cities.get(data.mutiny_home_city_id);
        return Alive(home) ? home : null;
    }

    // 走够了还没到家
    public static bool Overdue(Kingdom band)
    {
        var data = band.GetOrCreate();
        return data.mutiny_at >= 0d && World.world.getCurWorldTime() >= data.mutiny_at && Date.getMonthsSince(data.mutiny_at) >= Rules.march_months;
    }

    public static float MarchChance => Rules.march_chance;

    // 不再往家走了(到家、走够了、家乡没了)
    public static void Arrive(Kingdom band) => band.GetOrCreate().mutiny_home_city_id = -1L;

    // 国库吃紧：入不敷出、余钱不够补半年
    public static bool Tight(Empire empire)
    {
        Kingdom core = empire?.CoreKingdom;
        if (core == null) return false;
        if (EmpireBankruptcySystem.IsBankrupt(empire)) return true;
        TreasuryReport report = TreasurySystem.Report(core);
        if (report.months <= 0 || report.operating_balance >= 0) return false;
        return core.GetMoney() < -report.operating_balance / (float)report.months * 6f;
    }

    public static bool RelayCut(Empire empire) =>
        empire?.data != null && empire.data.relay_cut_until >= 0d && World.world.getCurWorldTime() < empire.data.relay_cut_until;

    // 养路钱打几折：裁了驿的帝国
    public static float RoadFactor(Kingdom payer) => RelayCut(payer?.GetEmpire()) ? Rules.road_factor : 1f;

    // 被裁的人投了民间起事，多几成声势
    public static float LaidOffBonus(Empire origin, string reasonKey) =>
        RelayCut(origin) && LateDynasty.Commoner(reasonKey) ? Rules.laid_off : 0f;

    // 裁驿裁兵(见 TempFac_裁驿裁兵)：裁驿管几年；中央的常备军从弱的裁起，至多裁到几成(边镇、禁军、正在打仗的不裁)。返回裁了几支、多少人
    public static (int corps, int men) Cut(Empire empire)
    {
        Kingdom core = empire.CoreKingdom;
        empire.data.relay_cut_until = World.world.getCurWorldTime() + Rules.cut_years * YearlyStagger.YearSeconds;
        List<CorpsData> standing = CorpsSystem.Of(core).Where(corps => corps != null && corps.parent_id < 0 && !corps.militia).ToList();
        float budget = standing.Sum(corps => Mathf.Max(0f, corps.strength)) * Rules.disband_share;
        float cut = 0f;
        int count = 0;
        foreach (CorpsData corps in standing.Where(corps => corps.task == "reserve" && !BorderPostSystem.Posted(corps) &&
                                                            !PalaceArmySystem.IsPalace(core, corps)).OrderBy(corps => corps.strength).ToList())
        {
            if (cut + corps.strength > budget) break;
            cut += corps.strength;
            count++;
            CorpsSystem.Disband(core, corps);
        }
        // 受抚安插的各镇怕被裁，当场看叛不叛(见 Pacification)
        Pacification.OnCut(empire);
        return (count, Mathf.RoundToInt(cut));
    }

    #endregion

    #region 哗变

    public static void Yearly(Empire empire)
    {
        if (!Rules.enabled || empire?.CoreKingdom == null) return;
        var seen = new HashSet<Kingdom>();
        foreach (Kingdom kingdom in new[] { empire.CoreKingdom }.Concat(empire.kingdoms_list?.ToList() ?? new List<Kingdom>()))
        {
            if (kingdom?.data == null || kingdom.isRekt() || !seen.Add(kingdom)) continue;
            var pay = kingdom.GetOrCreate();
            foreach (CorpsData corps in CorpsSystem.Of(kingdom).ToList())
            {
                if (!BorderPostSystem.Posted(corps) || corps.strength < 1f) continue;
                City post = BorderPostSystem.PostOf(corps);
                City home = post == null ? null : HomeOf(corps, post);
                if (home == null || Vector2.Distance(At(post), At(home)) < Rules.far) continue;
                float chance = Rules.Chance(BorderPostSystem.YearsAt(corps), pay.corps_pay_shortfall, pay.corps_unpaid_months);
                if (chance <= 0f || UnityEngine.Random.value >= chance) continue;
                // 一个帝国一年至多一起
                if (Mutiny(empire, kingdom, corps, post, home)) return;
            }
        }
    }

    private static Vector2 At(City city) => city.city_center / 8f;

    // 家乡：兵员出得最多的那座城(还在、不是镇城本身)
    private static City HomeOf(CorpsData corps, City post)
    {
        var sizes = new Dictionary<long, float>();
        foreach (LegionPopulationContribution part in corps.population ?? new List<LegionPopulationContribution>())
            if (part != null && part.city_id >= 0 && part.city_id != post.data.id)
                sizes[part.city_id] = (sizes.TryGetValue(part.city_id, out float had) ? had : 0f) + part.size;
        foreach (KeyValuePair<long, float> pair in sizes.OrderByDescending(pair => pair.Value))
            if (World.world.cities.get(pair.Key) is City city && Alive(city)) return city;
        return null;
    }

    private static bool Mutiny(Empire empire, Kingdom kingdom, CorpsData corps, City post, City home)
    {
        if (post.kingdom != kingdom || post == kingdom.capital || SecessionGate.Forbids("戍卒哗变", post.GetCityName()) ||
            !RebellionSystem.CanAttempt(kingdom)) return false;
        PersonView general = CorpsSystem.GeneralView(corps);
        PersonView leader = RoleRecruit.Rebel(post);
        if (!leader.Exists) return false;
        int years = Mathf.FloorToInt(BorderPostSystem.YearsAt(corps));
        int men = Mathf.RoundToInt(corps.strength);
        string postName = post.GetCityName(), homeName = home.GetCityName();
        RebellionCauseData cause = RebellionSystem.Capture(kingdom, post, "rebellion_reason_mutiny",
            string.Format(LM.Get("mutiny_detail"), years, homeName));
        Kingdom rebel = ThroneSuspicion.Secede(leader, corps, post, kingdom);
        if (rebel == null) return false;
        War war = rebel.getWars().FirstOrDefault(item => item?.data != null && !item.hasEnded() && item.getMainAttacker() == rebel);
        RebellionSystem.Record(rebel, war, cause);
        var data = rebel.GetOrCreate();
        data.mutiny_home_city_id = home.data.id;
        data.mutiny_at = World.world.getCurWorldTime();
        // 杀主将
        string generalName = general.Exists ? general.Name : "";
        if (general.Alive && general.Id != leader.Id)
        {
            CorpsSystem.LoseGeneral(general);
            FactionPeople.Execute(general, LM.Get("death_cause_mutiny"), leader);
        }
        PersonView head = rebel.RulerPerson() is { Exists: true } king ? king : leader;
        string text = generalName.Length > 0
            ? string.Format(LM.Get("mutiny_history"), postName, years, generalName, head.Name, homeName, men)
            : string.Format(LM.Get("mutiny_nogeneral_history"), postName, years, head.Name, homeName, men);
        EventRecorder.Record(empire, text, head, kingdom);
        TranslateHelper.LogEventMessage(text, rebel);
        LogService.LogInfo($"{Tag} {kingdom.GetKingdomName()} {text}");
        return true;
    }

    #endregion
}
