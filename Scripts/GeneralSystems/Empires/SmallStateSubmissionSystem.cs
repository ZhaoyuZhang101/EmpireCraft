using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 小国归附(用户 2026-10-27 截图欧洲、西亚版图星罗棋布："这个地块真的太碎了一点都不符合历史实际"，问答四条全选)：
// 一两座城的独立小国，陆上四邻大半(MinShare)是同一家(按宗主、帝国中央算)，那一家国力是它的 PowerRatio 倍以上，
// 两家不在交战——每年 Chance 向它称臣：行封建附庸的为附庸，收朝贡的帝国为朝贡国(版图随宗主色)，都不整国吞并。
// 起义起家的另有一条(用户 2026-12-21 "这个诸侯割据时代最后越来越碎"，存档里九十来个起义立的一两城小国，八十来个早已停战、
// 谁也不去收)：起事满 settle_years 年的，不必四邻尽属一家，接壤的同文化强国占它边界 lord_share、国力 lord_power 倍以上，
// 每年有机会举国并入(数值见 UprisingRules)；西方、行封建附庸的、部落不吞并，照上面的规矩；
// 立国不满 GraceYears 年的、开国雄主在位的、城邦、正在打仗的不判；每年每个大国至多收 PerLordYearly 家。
public static class SmallStateSubmissionSystem
{
    private const int MaxCities = 2, GraceYears = 10, PerLordYearly = 1;
    private const float MinShare = 0.75f, PowerRatio = 5f, Chance = 0.1f;

    private static object _world;
    private static double _lastYear = -1d;

    private static bool Alive(Kingdom kingdom) => kingdom?.data != null && !kingdom.isRekt();

    public static void Tick()
    {
        MapBox world = World.world;
        if (world?.kingdoms == null || ModClass.IS_CLEAR) return;
        // 世界法则「禁止AI归附」(见 DiplomacyLaws)
        if (DiplomacyLaws.VassalBlocked) return;
        if (!ReferenceEquals(_world, world))
        {
            _world = world;
            _lastYear = -1d;
        }
        double now = world.getCurWorldTime();
        if (_lastYear >= 0d && now >= _lastYear && Date.getYearsSince(_lastYear) < 1) return;
        bool first = _lastYear < 0d;
        _lastYear = now;
        // 读档后头一年不判(免得一读档就成批称臣)
        if (first) return;
        try
        {
            var taken = new Dictionary<long, int>();
            foreach (Kingdom small in world.kingdoms.list.ToList())
            {
                if (!Candidate(small)) continue;
                if (Yields(small, taken) || UnityEngine.Random.value >= Chance) continue;
                // 起义起家的满 settle_years 年就轮到上面那条，称臣照旧要立国满 GraceYears 年
                if (Age(small.data.created_time) < GraceYears) continue;
                Kingdom lord = Dominant(small);
                if (lord == null || taken.TryGetValue(lord.id, out int count) && count >= PerLordYearly) continue;
                if (!Submit(lord, small)) continue;
                taken[lord.id] = count + 1;
            }
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][小国归附] 结算失败: {exception.Message}");
        }
    }

    private static bool Candidate(Kingdom small)
    {
        if (!Alive(small) || small.wild || !small.isCiv() || !small.HasRulerPerson() || small.capital == null) return false;
        int cities = small.cities?.Count ?? 0;
        if (cities == 0 || cities > MaxCities || small.IsInEmpire() || small.IsEmpire() ||
            FeudalVassalService.GetOverlord(small) != null || small.GetTakenAllianceEmpire() != null) return false;
        if (small.getWars().Any(war => war != null && !war.hasEnded()) || CityStateService.IsCityState(small) ||
            RulerTraitSystem.FounderShield(small) || UnificationSystem.InGrace(small) ||
            Compatibility.AncientWarfareCompatibility.Owns(small)) return false;
        return Age(small.data.created_time) >= GraceYears || RisenRealms.Rose(small);
    }

    // 过了几年，没记时间的算 -1
    private static int Age(double at) => at >= 0d && World.world.getCurWorldTime() >= at ? Date.getYearsSince(at) : -1;

    // 起义起家、不成气候的：并入接壤的强国。taken：各强国今年已收了几家
    private static bool Yields(Kingdom small, Dictionary<long, int> taken)
    {
        UprisingRules rules = UprisingRules.Config;
        if (!RisenRealms.Rose(small) || !rules.Settles(small.cities.Count, RisenRealms.Years(small)) ||
            UnityEngine.Random.value >= rules.settle_chance || TribalFissionService.IsTribal(small)) return false;
        Kingdom lord = Stronger(small, rules, taken);
        if (lord == null) return false;
        taken[lord.id] = (taken.TryGetValue(lord.id, out int count) ? count : 0) + 1;
        // 高原之国只称臣，不并入(见 PlateauTributary)
        if (PlateauTributary.SubmitsInstead(lord, small)) return true;
        string name = small.GetKingdomName(), lordName = lord.GetEmpire()?.GetEmpireName() ?? lord.GetKingdomName();
        int cities = WarGoalSystem.QueueAnnex(small, lord);
        if (cities == 0) return false;
        string text = string.Format(LM.Get("unify_submit_history"), name, lordName);
        EventRecorder.Record(lord, text);
        TranslateHelper.LogEventMessage(text, lord);
        LogService.LogInfo($"[EmpireCraft][小国归附] {name}({cities}城，起事{RisenRealms.Years(small)}年) 并入 {lordName}");
        return true;
    }

    // 接壤各家里收得下它的，国力最强的一家
    private static Kingdom Stronger(Kingdom small, UprisingRules rules, Dictionary<long, int> taken)
    {
        Dictionary<Kingdom, int> contacts = Contacts(small, out int total);
        string line = InstitutionSystem.GetCultureLine(CultureService.GetRealmCulture(small));
        double own = WarSituation.Power(small), best = 0d;
        Kingdom lord = null;
        foreach (KeyValuePair<Kingdom, int> pair in contacts)
        {
            Kingdom top = pair.Key;
            if (taken.TryGetValue(top.id, out int count) && count >= rules.settle_most) continue;
            double power = WarSituation.Power(top);
            if (power <= best || !rules.Takes(WarSituation.SideCities(top), pair.Value / (float)total, power, own) ||
                InstitutionSystem.GetCultureLine(CultureService.GetRealmCulture(top)) != line ||
                EmpireCraft.Scripts.GeneralSystems.WesternRealm.Applies(top) || FeudalVassalService.UsesFeudalVassals(top) ||
                TribalFissionService.IsTribal(top) || Compatibility.AncientWarfareCompatibility.Owns(top) ||
                top.isInWarWith(small) || FrontSystem.Hostile(top, small) || SubTianxia.Bars(top, small) || SubTianxia.Unripe(top, small) ||
                AdministrativeControlSystem.OutOfReach(top, small.capital)) continue;
            best = power;
            lord = top;
        }
        return lord;
    }

    // 陆上四邻各家(宗主、帝国中央)各挨着它几格
    private static Dictionary<Kingdom, int> Contacts(Kingdom small, out int total)
    {
        var contacts = new Dictionary<Kingdom, int>();
        total = 0;
        foreach (City city in small.cities)
            foreach (TileZone zone in city?.border_zones ?? new HashSet<TileZone>())
                foreach (TileZone next in zone?.neighbours ?? Array.Empty<TileZone>())
                {
                    Kingdom other = next?.city?.kingdom;
                    if (!Alive(other) || other == small || other.wild) continue;
                    Kingdom top = EmpireCoreControl.Sovereign(other);
                    if (!Alive(top)) continue;
                    contacts.TryGetValue(top, out int count);
                    contacts[top] = count + 1;
                    total++;
                }
        return contacts;
    }

    // 陆上四邻里占 MinShare 以上的那一家，国力够、两家不交战
    private static Kingdom Dominant(Kingdom small)
    {
        Dictionary<Kingdom, int> contacts = Contacts(small, out int total);
        if (total == 0) return null;
        var best = contacts.OrderByDescending(pair => pair.Value).First();
        Kingdom lord = best.Key;
        if (best.Value < total * MinShare || lord.isInWarWith(small) || FrontSystem.Hostile(lord, small)) return null;
        return WarSituation.Power(lord) >= WarSituation.Power(small) * PowerRatio ? lord : null;
    }

    // 行封建附庸的为附庸，收朝贡的帝国为朝贡国；都不行就不归附。
    // 附庸按和平收附庸的规矩(FeudalVassalService.Bind：宗主收得了附庸、层级、冷却……)——以前用强制附庸，宗主文化行封建附庸、
    // 政体却不是封建的(收不得附庸)，当月月度同步就把它放了，不留记录：世界日志说称臣、地图上仍是独立之国
    // (玩家："就是这样称臣又独立""也没有进附庸和属国"，用户 2026-10-27 转)
    public static bool Submit(Kingdom lord, Kingdom small)
    {
        if (FeudalVassalService.TooFar(lord, small)) return false;
        bool bound = FeudalVassalService.UsesFeudalVassals(lord)
            ? FeudalVassalService.Bind(lord, small)
            : TributaryRelations.Submit(lord, small);
        if (!bound) return false;
        string lordName = lord.GetEmpire()?.GetEmpireName() ?? lord.GetKingdomName();
        string text = string.Format(LM.Get("small_state_submit_history"), small.GetKingdomName(), lordName);
        EventRecorder.Record(lord, text);
        TranslateHelper.LogEventMessage(text, lord);
        LogService.LogInfo($"[EmpireCraft][小国归附] {small.GetKingdomName()}({small.cities.Count}城) 向 {lordName} 称臣");
        return true;
    }
}
