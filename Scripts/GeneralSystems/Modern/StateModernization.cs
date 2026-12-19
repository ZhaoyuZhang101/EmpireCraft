using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.GeneralSystems.WorldMap;
using EmpireCraft.Scripts.Regimes;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 近代化按国家各自走的判定数(见 StateModernization)；不碰游戏对象，回归测试直接调
public static class ModernizationRules
{
    // 共和革命每年的机会：底子 + 共和派人口 + 民心离散的城 + 邻国是共和国(示范)，封顶；剧本定下的君主国减半
    public const float RevolutionBase = 0.005f, RevolutionPerRepublican = 0.12f, RevolutionPerUnrest = 0.06f,
        RevolutionPerRepublicanNeighbour = 0.04f, RevolutionCap = 0.15f;
    // 共和派要到这么多人口才算有了革命的种子
    public const float RepublicanSeed = 0.15f;

    public static float RevolutionChance(float republicanShare, float unrestShare, float republicanNeighbourShare, bool scenarioMonarchy)
    {
        if (republicanShare < RepublicanSeed) return 0f;
        float chance = RevolutionBase + RevolutionPerRepublican * republicanShare + RevolutionPerUnrest * unrestShare +
                       RevolutionPerRepublicanNeighbour * republicanNeighbourShare;
        if (scenarioMonarchy) chance *= 0.5f;
        return Math.Min(RevolutionCap, Math.Max(0f, chance));
    }

    // 主张废君共和的理念(社会主义、共产、无政府、自由派)；保守、权威、法西斯、教派民主可与君主并存，中间派看出身
    public static bool Republican(PartyIdeology ideology) => ideology is PartyIdeology.SocialDemocracy or PartyIdeology.Socialism
        or PartyIdeology.Communism or PartyIdeology.Anarchism or PartyIdeology.SocialLiberalism or PartyIdeology.Libertarianism;

    // 立宪示范：本文化已有国家立宪 +10，相邻的立宪国、共和国每个 +5，合计封顶 20(从 AI 发起立宪要的议会支持里扣)
    public const float PioneerDemonstration = 10f, NeighbourDemonstration = 5f, DemonstrationCap = 20f;

    public static float ConstitutionDemonstration(bool culturePioneer, int constitutionalNeighbours) =>
        Math.Min(DemonstrationCap, (culturePioneer ? PioneerDemonstration : 0f) + NeighbourDemonstration * Math.Max(0, constitutionalNeighbours));
}

// 近代化按国家各自走(用户 2026-11-10 "这个旧机制其实并不合理, 我希望能改的更加符合历史上的近代史一点, 我是说这个全文明一同现代化的设定")。
// 以前本文化一废君(废除君主制的制度节点)：此后新立的同文化国家一律现代政体；每年把同文化的独立君主国统统改成现代政体；
// 废君以后才立的君主国强改共和；同文化一国立宪，别的君主国直接跟着立宪。英国立宪、法国共和、俄国革命、日本维新本是各走各的路。
// 现在文化里的制度只代表思潮传到了(知道共和、立宪、政党为何物)，国家要自己走过去：
//   · 立国：文化本身就是现代文化(现代中国)、本来就是现代政体、从共和国分出来或由共和派起事所立的，才一立国就是现代政体；
//     从君主国割据、自立的照旧是本文化的君主政体(见 AdjustFounding、MarkFounding)；
//   · 独立君主国：不再每年统一改制，按本国条件掷共和革命——共和派人口(不到 RepublicanSeed 不起)、民心离散的城、
//     邻国是共和国，越多越容易(见 TryRevolution)；帝国照旧走废君压力、退位、政变、革命(RepublicSystem)；
//   · 立宪：同文化先立宪的、相邻的立宪国与共和国只是示范，降低本国 AI 发起立宪要的议会支持(见 ConstitutionSupportBonus)，不再代办。
public static class StateModernization
{
    // 本文化的默认政体就是现代政体(现代中国、企业文化)：本来就以现代国家起步
    private static bool CultureIsModern(string culture) =>
        OnomasticsRule.ALL_CULTURE_RULE.TryGetValue(culture ?? "", out Setting setting) &&
        setting?.regime is RegimeType.Modern or RegimeType.Republic;

    // 近代国家：现代政体、改制共和、君主立宪(有议会)，或科技进了电气时代(流亡政府、近代占领都看它)
    public static bool IsModernPower(Kingdom kingdom)
    {
        if (kingdom?.data == null || kingdom.isRekt()) return false;
        Empire empire = kingdom.GetEmpire();
        bool modern = kingdom.GetRegime()?.type is RegimeType.Modern or RegimeType.Republic || RepublicSystem.IsRepublic(empire);
        bool constitutional = empire != null && (empire.data?.constitutional_economy?.constitutional_monarchy == true ||
                                                 ParliamentSystem.HasParliament(empire)) ||
                              kingdom.GetOrCreate().kingdom_constitution >= 1;
        return ExileRules.ModernEnough(modern, constitutional, TechnologySystem.GetEraTier(CultureService.GetRealmCulture(kingdom)));
    }

    private static bool IsModern(Kingdom kingdom) =>
        kingdom?.data != null && !kingdom.isRekt() &&
        (kingdom.GetRegime()?.type is RegimeType.Modern or RegimeType.Republic || RepublicSystem.IsRepublic(kingdom.GetEmpire()));

    // 文化解析出现代政体(本文化已废君)时，这一国立国定政体：够格的照现代，不够格的改用本文化的君主政体
    public static RegimeType AdjustFounding(Kingdom kingdom, string culture, RegimeType resolved)
    {
        if (kingdom?.data == null) return resolved;
        if (resolved is not (RegimeType.Modern or RegimeType.Republic))
        {
            // 近代立国(见 MarkFounding)：本文化没废君也不照文化的君主政体立。以前 1950 剧本跑两百年，英国、苏联、西德分出来的城
            // 都立成了边疆伯爵领、公国、苏丹国、汗国，四成多的城归了它们，伯爵领还拥核。剧本定下的君主国、原始政体不改
            KingdomExtension.KingdomExtraData founding = kingdom.GetOrCreate();
            return founding.modern_founding && !founding.scenario_monarchy && !RegimeManager.IsPrimitive(resolved) && !WorldMapScenario.Building
                ? RegimeType.Modern
                : resolved;
        }
        if (CultureIsModern(culture)) return resolved;
        KingdomExtension.KingdomExtraData data = kingdom.GetOrCreate();
        // 本来就是现代政体(官职丢了重建)、从共和国分出来或共和派起事所立的、剧本按文化定的
        if (data.regimeType is RegimeType.Modern or RegimeType.Republic || data.modern_origin == 1) return resolved;
        if (InstitutionSystem.TryResolveMonarchyRegime(culture, out RegimeType monarchy) && !RegimeManager.IsPrimitive(monarchy))
            return monarchy;
        return OnomasticsRule.ALL_CULTURE_RULE.TryGetValue(culture ?? "", out Setting setting) && RegimeManager.IsMonarchy(setting?.regime)
            ? setting.regime
            : RegimeType.Feudalism;
    }

    // 立国时记下出身(CityPatch.makeOwnKingdom)：从共和国(现代政体)分出来，或起事的领头人是共和派
    public static void MarkFounding(Kingdom kingdom, Kingdom origin, Actor founder, bool rebellion)
    {
        if (kingdom?.data == null) return;
        bool republicanFounder = rebellion && founder?.data != null && ModernizationRules.Republican(IdeologyPopulationSystem.Get(founder));
        bool modern = IsModern(origin) || republicanFounder;
        KingdomExtension.KingdomExtraData data = kingdom.GetOrCreate();
        data.modern_origin = modern ? 1 : 2;
        // 近代立国：从现代政体分出，或起事时母国已是近代国家(立宪君主国、到了电气时代的)，或共和派起事。
        // 分家、分封这类不是起事的，从立宪君主国分出照旧君主政体
        data.modern_founding = modern || rebellion && IsModernPower(origin);
    }

    // 离开帝国(见 MembershipCooldown.OnLeft)：母国是近代国家(现代政府、立宪君主国、到了电气时代的)，记为近代立国——
    // 正统崩坏、土崩瓦解时各自独立的成员原是公国、伯爵领这类旧政体，下一次年检改行共和(见 TryRevolution)
    public static void OnLeftEmpire(Kingdom kingdom, Empire empire)
    {
        Kingdom core = empire?.CoreKingdom;
        if (kingdom?.data == null || core?.data == null || core == kingdom || WorldMapScenario.Building) return;
        if (IsModernPower(core)) kingdom.GetOrCreate().modern_founding = true;
    }

    #region 共和革命(独立君主国)

    // 本国条件下今年起共和革命的机会
    public static float RevolutionChance(Kingdom kingdom)
    {
        if (kingdom?.data == null || kingdom.isRekt() || kingdom.cities == null || kingdom.cities.Count == 0) return 0f;
        float republican = Enum.GetValues(typeof(PartyIdeology)).Cast<PartyIdeology>().Where(ModernizationRules.Republican)
            .Sum(ideology => IdeologyPopulationSystem.GetKingdomShare(kingdom, ideology));
        int unrest = kingdom.cities.Count(city => CityStabilitySystem.Disaffected(city));
        var neighbours = new HashSet<Kingdom>();
        foreach (City city in kingdom.cities)
            if (city?.neighbours_kingdoms != null)
                foreach (Kingdom other in city.neighbours_kingdoms)
                    if (other?.data != null && other != kingdom && !other.isRekt() && !other.wild) neighbours.Add(other);
        float republicanNeighbours = neighbours.Count == 0 ? 0f : neighbours.Count(IsModern) / (float)neighbours.Count;
        return ModernizationRules.RevolutionChance(Math.Min(1f, republican), unrest / (float)kingdom.cities.Count, republicanNeighbours,
            kingdom.GetOrCreate().scenario_monarchy);
    }

    // 独立君主国的共和革命(用户 2026-11-24 "政权更替大多数情况下都是自发的")：以前每年按机会掷一次，掷中当场改现代政体。
    // 现在同帝国的革命(见 RevolutionSystem)一样有先后：
    //   · 风潮逐年积累(本国条件越坏涨得越快，一年至多 TensionRise)，到 BrewingAt 记一笔"共和之议日盛"；
    //   · 攒满 ReadyAt 之后还得有事点火：有民心离散的城、正在打仗、幼主在位或君位空悬，或一桩偶然的冲突；
    //   · 君主抉择：明君、庸弱、冲龄、昏聩的顺势逊位(和平废君)；其余弹压，共和派起事成败看风潮有多盛——
    //     成了被迫退位，败了风潮退回去重新攒。
    // 返回是否已改成现代政体(组建政府交给 ModernStateFormationSystem)
    private const float TensionRise = 10f, TensionFall = 6f, BrewingAt = 60f, ReadyAt = 85f, CalmAt = 40f;
    private const float IncidentChance = 0.15f, UprisingBase = 0.3f, UprisingPerChance = 0.4f, CrushedTension = 30f;
    public const float TyrantRevokeChance = 0.5f;

    public static float ConstitutionDamping(int stage) => stage >= 2 ? 0.5f : stage == 1 ? 0.75f : 1f;
    private const int NotableCities = 3, MinorAge = 16;

    public static bool TryRevolution(Kingdom kingdom)
    {
        // 时代锁在工业时代以前(见 TechnologySystem.EraLock)：君主国不再新起共和革命
        if (TechnologySystem.EraLockBlocksModern) return false;
        KingdomExtension.KingdomExtraData data = kingdom.GetOrCreate();
        string name = kingdom.GetKingdomName();
        PersonView king = kingdom.RulerPerson();
        string kingName = RulerPersonText.NameOr(king, LM.Get("label_none"));
        // 革命打成僵局后自立的那一块(见 RevolutionSystem.OnPeace)：本就是革命政权，不必再攒
        if (data.revolutionary_seat)
        {
            data.revolutionary_seat = false;
            Convert(kingdom, data, depose: false);
            return true;
        }
        // 近代立国却还是旧君主政体的(离开近代国家时原是公国、伯爵领，或旧档里分出来立成了君主国的)：改行共和，原来的君主下台
        if (data.modern_founding && !data.scenario_monarchy && !RegimeManager.IsPrimitive(kingdom.GetRegime()?.type ?? RegimeType.Origin))
        {
            string founded = string.Format(LM.Get("state_modern_founding_history"), name);
            Convert(kingdom, data, depose: true);
            EventRecorder.Record(kingdom, founded);
            LogService.LogInfo($"[EmpireCraft][近代化] {name} 近代立国，改行共和");
            return true;
        }
        float chance = RevolutionChance(kingdom);
        // 立了宪，不满有处可说：钦定宪法风潮目标打七五折，责任内阁打五折
        float target = Math.Min(100f, chance / ModernizationRules.RevolutionCap * 100f) * ConstitutionDamping(data.kingdom_constitution);
        data.revolution_tension = target > data.revolution_tension
            ? Math.Min(target, data.revolution_tension + TensionRise)
            : Math.Max(target, data.revolution_tension - TensionFall);
        bool notable = (kingdom.cities?.Count ?? 0) >= NotableCities;
        if (data.revolution_tension < CalmAt) data.revolution_warned = false;
        if (data.revolution_tension >= BrewingAt && !data.revolution_warned)
        {
            data.revolution_warned = true;
            if (notable) TranslateHelper.LogEventMessage(string.Format(LM.Get("state_revolution_brewing_history"), name), kingdom);
        }
        if (data.revolution_tension < ReadyAt) return false;
        bool unrest = kingdom.cities != null && kingdom.cities.Any(city => CityStabilitySystem.Disaffected(city));
        bool weakThrone = !king.Alive || king.Age < MinorAge;
        if (!unrest && !weakThrone && !kingdom.hasEnemies() && UnityEngine.Random.value >= IncidentChance) return false;

        RulerQualitySystem.Grade grade = RulerQualitySystem.Of(king);
        string text;
        // 明君头一回碰上共和之势：开明新政、广开言路，颁布钦定宪法(一朝一次)；以前明君和昏君一样直接逊位改共和
        if (!weakThrone && grade == RulerQualitySystem.Grade.Wise && king.Exists && data.enlightened_reform_ruler != king.Id)
        {
            data.enlightened_reform_ruler = king.Id;
            data.revolution_tension = CrushedTension;
            data.revolution_warned = false;
            bool octroy = data.kingdom_constitution < 1;
            if (octroy) data.kingdom_constitution = 1;
            text = string.Format(LM.Get(octroy ? "state_octroyed_constitution_history" : "state_enlightened_reform_history"), name, kingName);
            EventRecorder.Record(kingdom, text, king.Body);
            LogService.LogInfo($"[EmpireCraft][近代化] {name} 明君推行新政，共和之议暂息");
            return false;
        }
        bool concedes = weakThrone || grade is RulerQualitySystem.Grade.Wise or RulerQualitySystem.Grade.Weak or
            RulerQualitySystem.Grade.Minor or RulerQualitySystem.Grade.Fatuous;
        // 肯让步的君主先让出权柄：专制→钦定宪法→责任内阁，到了责任内阁还压不住才逊位(以前一让步就逊位改共和)
        if (concedes && data.kingdom_constitution < 2)
        {
            data.kingdom_constitution++;
            data.revolution_tension = CrushedTension;
            data.revolution_warned = false;
            text = string.Format(LM.Get(data.kingdom_constitution >= 2 ? "state_responsible_cabinet_history" : "state_octroyed_constitution_history"),
                name, kingName);
            EventRecorder.Record(kingdom, text, king.Body);
            return false;
        }
        // 暴君翻脸废宪：风潮更烈
        if (grade == RulerQualitySystem.Grade.Tyrant && data.kingdom_constitution > 0 && UnityEngine.Random.value < TyrantRevokeChance)
        {
            data.kingdom_constitution = 0;
            data.revolution_tension = Math.Min(100f, data.revolution_tension + 10f);
            EventRecorder.Record(kingdom, string.Format(LM.Get("state_constitution_revoked_history"), name, kingName), king.Body);
            return false;
        }
        if (concedes) text = string.Format(LM.Get("state_republican_abdication_history"), name, kingName);
        else if (UnityEngine.Random.value < UprisingBase + UprisingPerChance * chance / ModernizationRules.RevolutionCap)
            text = string.Format(LM.Get("state_republican_revolution_history"), name, kingName);
        else
        {
            data.revolution_tension = CrushedTension;
            data.revolution_warned = false;
            text = string.Format(LM.Get("state_revolution_crushed_history"), name, kingName);
            EventRecorder.Record(kingdom, text, king.Body);
            LogService.LogInfo($"[EmpireCraft][近代化] {name} 共和党人起事失败");
            return false;
        }
        EventRecorder.Record(kingdom, text, king.Body);
        Convert(kingdom, data, depose: true);
        LogService.LogInfo($"[EmpireCraft][近代化] {name} 共和革命(本国条件 {chance:P1}，{(concedes ? "逊位" : "起事成功")})");
        return true;
    }

    // 改行共和。depose：原来的君主下台(逊位、被推翻)——以前只改政体，史书写着"逊位"，国王却照旧在位，
    // 组建政府时还以他为立国者。记为共和出身(modern_origin = 1)：组建政府时不再按本文化解析回君主国
    private static void Convert(Kingdom kingdom, KingdomExtension.KingdomExtraData data, bool depose)
    {
        kingdom.SetRegimeType(RegimeType.Modern);
        kingdom.LoadRegime();
        kingdom.SystemChange();
        data.scenario_monarchy = false;
        data.revolution_tension = 0f;
        data.revolution_warned = false;
        data.modern_origin = 1;
        data.modern_founding = true;
        if (depose && kingdom.HasRulerPerson()) KingdomRulers.Vacate(kingdom);
    }

    #endregion

    #region 立宪示范

    // 从 AI 发起立宪要的议会支持里扣掉的示范分：本文化已有国家立宪、相邻的立宪国与共和国
    public static float ConstitutionSupportBonus(Empire empire)
    {
        Kingdom core = empire?.CoreKingdom;
        if (core?.data == null) return 0f;
        bool pioneer = ConstitutionalEconomySystem.IsCultureConstitutional(empire);
        var neighbours = new HashSet<Kingdom>();
        foreach (City city in empire.cities_list ?? core.cities ?? new List<City>())
            if (city?.neighbours_kingdoms != null)
                foreach (Kingdom other in city.neighbours_kingdoms)
                    if (other?.data != null && !other.isRekt() && !other.wild && other.GetEmpire() != empire) neighbours.Add(other);
        int modern = neighbours.Select(other => other.GetEmpire()?.CoreKingdom ?? other).Distinct().Count(other =>
            IsModern(other) || other.GetEmpire() is Empire state && ConstitutionalEconomySystem.HasConstitution(state));
        return ModernizationRules.ConstitutionDemonstration(pioneer, modern);
    }

    #endregion
}
