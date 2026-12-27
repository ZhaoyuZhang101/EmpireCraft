using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 统治者皈依(用户 2026-10-26 选"统治者皈依"：克洛维、弗拉基米尔受洗，汗国皈依伊斯兰、佛教)。以前君主从不主动改宗，
// 国教只会被原版"国王改国教"决策顺手带走(已拦，见 ReligionPatch)：
//   · 每年，独立王国与帝国中央看周边：接壤(帝国按全体成员)、不在交战的国家所奉的世界性宗教(普世教会、伊斯兰、法教、三教，
//     见 ReligionFaith.IsWorldFaith)，按对方城数 / 本国城数(至多 MaxStrengthRatio)加权；境内奉该教的城按占比 ×2 加权；
//   · 皈依几率 = BaseChance × 权重 × 意愿(多神、萨满、无教 1，三教、法教、神道 0.15，一神教 0.03；握着本教圣地的再 ×0.1)；
//     皈依后 CooldownYears 年不再皈依；
//   · 皈依：君主、国家、都城改奉；帝国中央皈依的，帝国国教同改，成员国君主每年 MemberFollowChance 随之改宗；
//     此后 ConversionPushYears 年国教势能加倍(无小人模式见 BackgroundReligionSystem.StateFactor；有小人时每年 ManualCityChance 逐城改宗)。
//   · 入主从俗(用户 2026-10-27 选"做"，伊儿汗国改宗伊斯兰、元崇佛)：君主奉的是民族宗教(不是教会、伊斯兰、法教)，治下过半人口
//     奉另一个天下的本土大教，每年 AdoptSubjectsChance 改奉治下的大教，不看皈依冷却；握着本教圣地的不改。
//   · 别的系统借用的口子(这里的规则照旧)：宗教改革的诸侯择教、君主率国改奉新教会，东西大分裂随之改宗的帝国中央，都记下
//     religion_converted_at(见 PapacySystem.Reformation、ReligionSchismSystem)——独立王国、帝国中央因此 ConversionPushYears 年内
//     国教势能加倍(RecentlyConverted)、成员国陆续随中央(FollowRealm)、有小人时逐城改宗(ManualCityConversion)，CooldownYears 年不再皈依。
// 2026-11-06(用户"古典时代全世界都信基督"，问答全按推荐，传播"要考虑距离和地形""和通信技术挂钩")：
//   · 通达：邻国的权重 × min(1, 通达强度/0.6)(ConnectivitySystem.LearnStrength，消息口径，不算电报)；不接壤但通达在"往来"(0.25)
//     以上的(隔海、隔无人区)也算；通达层没算好时照旧只看接壤、不打折；
//   · 本土抗皈依：国教是本天下的本土宗教、国家文化也在本天下的君主，皈依外天下的宗教意愿 ×0.3(加成"中")，
//     神国之类的教义再折(ReligionTenets.Resist)；同一天下里的宗教(古神与启示宗教)照旧；
//   · 以融合御同化：本国国教从对方一系融过教义的，意愿再 ×0.85ⁿ(至多 ×0.55)；权重 ≥1 却没成的，本国国教取对方仪轨
//     (融合接触 +10，见 SyncretismSystem)，皈依后新教收旧教的本地圣徒(+20)；
//   · 本天下正教在本天下也是候选(被外来宗教皈依过去的国，在本土正教包围下可以复归)；升格的民族宗教同此；
//     两段式的启示宗教还没成正教时，对本天下奉古神的君主每年另有 realm_pull 的拉力(不必接壤，见 NativeFaithSystem)；
//   · 普世宗教君主从俗：国教是外天下的普世宗教、治下过半人口奉本天下正教的，每年 NativeReturnChance 复归(冷却照旧)；
// 国教不易改(StateFaithRules)：已有成熟宗教(教会、伊斯兰、犹太、佛教、三教、神道)的国家，境内先有够多的城信了新教，君主才可能改奉；
// 各方拉力合计也封顶。以前只看邻国、逐国累加，国内没人信，天主教之国照样改奉伊斯兰。复归本土、和约逼人改奉同一口径；
//   · 有小人时逐城改宗也看天下：外天下宗教 × 跨天下折扣(0.25/0.05)，本城奉本天下宗教的再 ×0.5。
public static class ReligionConversionSystem
{
    private const float AdoptSubjectsChance = 0.1f;
    public const int ConversionPushYears = 40;
    private const int CooldownYears = 50;
    private const float BaseChance = 0.02f;
    private const float MaxStrengthRatio = 3f;
    private const float MinorityWeight = 2f;
    private const float HolyCityReluctance = 0.1f;
    private const float MemberFollowChance = 0.1f;
    private const float ManualCityChance = 0.05f;
    // 普世宗教君主从俗(复归本天下正教)
    private const float NativeReturnChance = 0.03f;
    // 皈依没成也算"见识过"：权重到这么多
    private const float FailedNoteWeight = 1f;

    private static bool Alive(Kingdom kingdom) => kingdom?.data != null && !kingdom.isRekt() && !kingdom.wild;

    private static Kingdom Realm(Kingdom kingdom) => kingdom?.GetEmpire()?.CoreKingdom ?? kingdom;

    private static bool Within(double at, int years) =>
        at >= 0d && World.world.getCurWorldTime() >= at && Date.getYearsSince(at) < years;

    // 本国(帝国按中央)近年皈依、而且本国仍奉中央皈依的宗教
    public static bool RecentlyConverted(Kingdom kingdom)
    {
        Kingdom realm = Realm(kingdom);
        return Alive(realm) && kingdom.hasReligion() && kingdom.religion == realm.religion &&
               Within(realm.GetOrCreate().religion_converted_at, ConversionPushYears);
    }

    // 与 realm.IsNeighbourWith 同一口径的邻国全表：帝国中央按全体成员(连已亡的)的城，其余按本国的城
    private static HashSet<Kingdom> BorderKingdoms(Kingdom realm)
    {
        var result = new HashSet<Kingdom>();
        if (realm == null) return result;
        if (realm.IsEmpire())
        {
            Empire empire = realm.GetEmpire();
            if (empire == null || empire.isRekt() || empire.IsArchived()) return result;
            foreach (Kingdom member in empire.kingdoms_list)
                if (member?.cities != null)
                    foreach (City city in member.cities)
                        if (city?.neighbours_kingdoms != null) result.UnionWith(city.neighbours_kingdoms);
            return result;
        }
        if (realm.cities == null) return result;
        foreach (City city in realm.cities)
            if (city?.neighbours_kingdoms != null) result.UnionWith(city.neighbours_kingdoms);
        return result;
    }

    private static List<Kingdom> Members(Kingdom realm)
    {
        Empire empire = realm.GetEmpire();
        return empire != null && empire.CoreKingdom == realm
            ? empire.kingdoms_list.Where(Alive).ToList()
            : new List<Kingdom> { realm };
    }

    internal static int Cities(Kingdom realm) => Members(realm).Sum(member => member.cities.Count);

    // 境内(帝国按全体成员)几成的城信这教
    internal static float HomeShare(Kingdom realm, Religion faith)
    {
        int total = 0, held = 0;
        foreach (Kingdom member in Members(realm))
        foreach (City city in member.cities)
        {
            if (city?.data == null || city.isRekt()) continue;
            total++;
            if (city.religion == faith) held++;
        }
        return total == 0 ? 0f : held / (float)total;
    }

    // 从这教改奉那教，境内至少要几成的城信
    internal static float Need(Religion current, Religion candidate)
    {
        FaithType type = current?.data == null ? FaithType.Folk : ReligionFaith.Of(current);
        return StateFaithRules.Config.Need(type is FaithType.Church or FaithType.Islam or FaithType.Judaism,
            type is FaithType.Folk or FaithType.Tengri, current?.data != null && ReligionSphere.Root(current) == ReligionSphere.Root(candidate));
    }

    // 每年一次(挂在 ReligiousTension 的年度扫描上)
    // 一口气做完(分帧推进见 StepYearly)
    public static void YearlyPass()
    {
        AbortYearly();
        while (StepYearly()) { }
    }

    // 分帧推进(挂在 ReligiousTension 的年度分帧上)：以前一段把各政权的皈依一起算完(每国都要和全世界各政权比一遍)，
    // 核心里一次十几毫秒、游戏里四五十毫秒，正落在一帧里(12-15 尖峰帧)。现在一段 RealmsPerStep 个政权，政权名单开轮时定，
    // 途中亡了的跳过；最后一段做无小人之外的逐城改宗
    private const int RealmsPerStep = 6;
    private static readonly List<Kingdom> YearRealms = new();
    private static int _yearCursor = -1;

    public static void AbortYearly()
    {
        YearRealms.Clear();
        _yearCursor = -1;
    }

    // 做一段，还有剩下的返回 true
    public static bool StepYearly()
    {
        if (World.world?.kingdoms == null || ModClass.IS_CLEAR)
        {
            AbortYearly();
            return false;
        }
        if (_yearCursor < 0)
        {
            YearRealms.Clear();
            YearRealms.AddRange(World.world.kingdoms.list.Where(kingdom => Alive(kingdom) && Realm(kingdom) == kingdom &&
                !EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.Owns(kingdom)));
            _yearCursor = 0;
        }
        List<Kingdom> realms = YearRealms.Where(Alive).ToList();
        if (_yearCursor < YearRealms.Count)
        {
            int end = Math.Min(YearRealms.Count, _yearCursor + RealmsPerStep);
            while (_yearCursor < end)
            {
                Kingdom realm = YearRealms[_yearCursor++];
                if (Alive(realm))
                    try
                    {
                        if (!TryAdoptSubjectsFaith(realm) && !TryReturnToNative(realm)) TryConvert(realm, realms);
                        FollowRealm(realm);
                    }
                    catch (Exception exception)
                    {
                        LogService.LogWarning($"[EmpireCraft][宗教] {realm.data?.name} 皈依结算失败: {exception.Message}");
                    }
                if (YearlySlices.StepDue()) break;
            }
            return true;
        }
        AbortYearly();
        if (!BackgroundReligionSystem.Active) ManualCityConversion(realms);
        return false;
    }

    private static void TryConvert(Kingdom realm, List<Kingdom> realms)
    {
        PersonView king = realm.RulerPerson();
        if (!king.Alive || Within(realm.GetOrCreate().religion_converted_at, CooldownYears)) return;
        Religion current = realm.hasReligion() ? realm.religion : null;
        string sphere = ReligionSphere.SphereOfCulture(CultureService.GetRealmCulture(realm));
        bool holdsHoly = PapacySystem.HoldsHolyCity(realm);
        List<Kingdom> members = Members(realm);
        int own = Mathf.Max(1, members.Sum(member => member.cities.Count));
        var weights = new Dictionary<Religion, float>();
        bool weighted = ConnectivitySystem.Ready;
        // 本国(帝国按全体成员)的邻国先收齐一回，再逐国比(以前每对国都把本国全部城的邻国过一遍，大帝国一年几万回；
        // 用户 2026-12-18 帧数不稳)；接壤只在用得着时才查
        HashSet<Kingdom> borders = BorderKingdoms(realm);
        foreach (Kingdom other in realms)
        {
            if (other == realm || !other.hasReligion() || other.religion == current || !Candidate(other.religion, sphere) ||
                realm.isInWarWith(other)) continue;
            // 帝国中央的 IsNeighbourWith 已按全体成员的城算
            bool Adjacent() => Members(other).Any(borders.Contains);
            float reach = 1f;
            if (weighted)
            {
                float strength = ConnectivitySystem.LearnStrength(realm, other, telecom: false);
                if (strength < 0f)
                {
                    if (!Adjacent()) continue;
                }
                else
                {
                    if (strength < ConnectivitySystem.Config.contact_strength && !Adjacent()) continue;
                    reach = Mathf.Clamp01(strength / Mathf.Max(0.05f, ConnectivitySystem.Config.close_strength));
                }
            }
            else if (!Adjacent()) continue;
            if (reach <= 0f) continue;
            Add(weights, other.religion, Mathf.Min(MaxStrengthRatio, Cities(other) / (float)own) * reach);
        }
        // 境内的少数派
        var minorities = new Dictionary<Religion, int>();
        foreach (Kingdom member in members)
        foreach (City city in member.cities)
            if (city?.data != null && city.hasReligion() && city.religion != current && Candidate(city.religion, sphere))
            {
                minorities.TryGetValue(city.religion, out int count);
                minorities[city.religion] = count + 1;
            }
        foreach (KeyValuePair<Religion, int> pair in minorities) Add(weights, pair.Key, MinorityWeight * pair.Value / own);
        // 两段式：启示宗教还没成正教时，拉本天下奉古神的君主(不必接壤)
        Religion revealed = NativeFaithSystem.RevealedOf(sphere);
        if (revealed != null && revealed != current && current != null && current == ReligionSphere.OrthodoxOf(sphere))
            Add(weights, revealed, ReligionTenets.Revelation.realm_pull);
        // 哈里发国只改奉伊斯兰(别的教派可以，见 CaliphateFaith)；按 权重 × 意愿 挑
        Religion best = null;
        float bestWeight = 0f, bestWilling = 0f;
        foreach (KeyValuePair<Religion, float> pair in weights)
        {
            if (!CaliphateFaith.MayAdopt(realm, pair.Key)) continue;
            minorities.TryGetValue(pair.Key, out int believers);
            if (!StateFaithRules.Config.Ready(believers / (float)own, Need(current, pair.Key))) continue;
            float weight = StateFaithRules.Config.Pull(pair.Value);
            float willing = Willingness(current, pair.Key, sphere, holdsHoly) * WesternSpheres.ChurchPull(realm, pair.Key);
            if (best != null && weight * willing <= bestWeight * bestWilling) continue;
            best = pair.Key;
            bestWeight = weight;
            bestWilling = willing;
        }
        if (best == null) return;
        if (UnityEngine.Random.value >= BaseChance * bestWeight * bestWilling)
        {
            if (current != null && bestWeight >= FailedNoteWeight) SyncretismSystem.NoteFailedConversion(current, best);
            return;
        }
        Convert(realm, best, current);
    }

    // 皈依意愿：类型(多神萨满无教 1、三教法教神道 0.15、一神教 0.03) × 握圣地 0.1 × 本土抗皈依(外天下宗教 ×0.3、神国再折) × 融合
    public static float Willingness(Religion current, Religion candidate, string realmSphere, bool holdsHoly)
    {
        float willing = ReligionFaith.Receptiveness(current);
        if (holdsHoly) willing *= HolyCityReluctance;
        if (current?.data == null || candidate?.data == null) return willing;
        if (HomeFaith(current, realmSphere) && ReligionSphere.SphereOf(candidate) != realmSphere)
            willing *= ReligionTenets.Home.resist * (1f - ReligionTenets.Resist(current));
        return willing * ReligionTenets.Pull(current, candidate);
    }

    // 国教是本天下的本土宗教(国家文化的天下)
    private static bool HomeFaith(Religion religion, string realmSphere) =>
        !string.IsNullOrEmpty(realmSphere) && ReligionSphere.IsNative(religion) && ReligionSphere.SphereOf(religion) == realmSphere;

    // 普世宗教君主从俗：国教是外天下的普世宗教(不是自己天下的)，治下过半人口奉本天下正教——复归本土
    private static bool TryReturnToNative(Kingdom realm)
    {
        PersonView king = realm.RulerPerson();
        Religion current = realm.hasReligion() ? realm.religion : null;
        if (!king.Alive || current == null || !ReligionFaith.IsUniversal(current) ||
            PapacySystem.HoldsHolyCity(realm) || Within(realm.GetOrCreate().religion_converted_at, CooldownYears)) return false;
        string sphere = ReligionSphere.SphereOfCulture(CultureService.GetRealmCulture(realm));
        if (sphere.Length == 0 || ReligionSphere.SphereOf(current) == sphere) return false;
        Religion native = ReligionSphere.OrthodoxOf(sphere);
        if (native == null || native == current || !CaliphateFaith.MayAdopt(realm, native)) return false;
        float total = 0f, faithful = 0f;
        foreach (Kingdom member in Members(realm))
        foreach (City city in member.cities)
        {
            if (city?.data == null || city.isRekt()) continue;
            float count = Mathf.Max(1, city.CountLivingPopulation());
            total += count;
            if (city.religion == native) faithful += count;
        }
        if (total <= 0f || faithful * 2f < total || UnityEngine.Random.value >= NativeReturnChance) return false;
        Convert(realm, native, current, "native_revert_log");
        return true;
    }

    // 入主从俗：民族宗教的君主治下过半人口奉另一个天下的本土大教
    private static bool TryAdoptSubjectsFaith(Kingdom realm)
    {
        PersonView king = realm.RulerPerson();
        Religion current = realm.hasReligion() ? realm.religion : null;
        if (!king.Alive || current == null || ReligionFaith.IsUniversal(current) ||
            PapacySystem.HoldsHolyCity(realm)) return false;
        var people = new Dictionary<Religion, float>();
        float total = 0f;
        foreach (Kingdom member in Members(realm))
        foreach (City city in member.cities)
        {
            if (city?.data == null || city.isRekt()) continue;
            float count = Mathf.Max(1, city.CountLivingPopulation());
            total += count;
            if (!city.hasReligion()) continue;
            people.TryGetValue(city.religion, out float sum);
            people[city.religion] = sum + count;
        }
        if (people.Count == 0) return false;
        KeyValuePair<Religion, float> top = people.OrderByDescending(pair => pair.Value).First();
        Religion faith = top.Key;
        if (faith == current || top.Value * 2f < total || !ReligionSphere.IsNative(faith) || ReligionSphere.IsLocalChurch(faith) ||
            ReligionSphere.SphereOf(faith) == ReligionSphere.SphereOf(current) || !CaliphateFaith.MayAdopt(realm, faith)) return false;
        if (UnityEngine.Random.value >= AdoptSubjectsChance) return false;
        Convert(realm, faith, current, "ruler_adopts_subjects_log");
        return true;
    }

    private static bool Candidate(Religion religion) =>
        religion?.data != null && !religion.isRekt() && ReligionFaith.IsWorldFaith(religion) && !ReligionSphere.IsLocalChurch(religion);

    // 对某天下的君主：世界性宗教，加上本天下的正教、升格了的本天下民族宗教
    private static bool Candidate(Religion religion, string realmSphere)
    {
        if (Candidate(religion)) return true;
        if (religion?.data == null || religion.isRekt() || string.IsNullOrEmpty(realmSphere) ||
            ReligionSphere.SphereOf(religion) != realmSphere) return false;
        return ReligionSphere.OrthodoxOf(realmSphere) == religion || ReligionTenets.IsOrganized(religion) && !ReligionSphere.IsLocalChurch(religion);
    }

    private static void Add(Dictionary<Religion, float> weights, Religion religion, float weight)
    {
        weights.TryGetValue(religion, out float current);
        weights[religion] = current + weight;
    }

    // 君主率国皈依(异文明帝国复归本土大教也走这里，见 ReligionSchismSystem.TryNativeTurns)
    internal static void Convert(Kingdom realm, Religion faith, Religion old, string textKey = "ruler_conversion_log")
    {
        // 君主按人认(纯数据君主改奉记进人物表，生平记进族谱)
        PersonView king = realm.RulerPerson();
        RulerPersonText.SetReligion(king, faith);
        realm.setReligion(faith);
        if (realm.capital?.data != null && !realm.capital.isRekt() && realm.capital.religion != faith)
            BackgroundReligionSystem.Convert(realm.capital, faith, realm.capital.religion);
        Empire empire = realm.GetEmpire();
        if (empire != null && empire.CoreKingdom == realm) empire.Religion = faith;
        realm.GetOrCreate().religion_converted_at = World.world.getCurWorldTime();
        string text = string.Format(LM.Get(textKey), king.Name, realm.GetKingdomName(), faith.name);
        TranslateHelper.LogEventMessage(text, realm);
        if (king.Exists) king.Note(text);
        ReligionChronicle.Record(faith, old, ReligionChronicle.KindConversion, text);
        SyncretismSystem.NoteConversion(old, faith);
        ReligionDiagnostics.Add(textKey switch
        {
            "ruler_conversion_log" => ReligionDiagnostics.Ruler,
            "ruler_adopts_subjects_log" => ReligionDiagnostics.AdoptSubjects,
            "native_revert_log" => ReligionDiagnostics.NativeRevert,
            _ => ReligionDiagnostics.OtherRealm
        });
        LogService.LogInfo($"[EmpireCraft][宗教] {realm.GetKingdomName()} 由{old?.name ?? "无教"}皈依{faith.name}");
    }

    // 中央皈依后，成员国君主陆续随之改宗
    private static void FollowRealm(Kingdom realm)
    {
        if (!Within(realm.GetOrCreate().religion_converted_at, ConversionPushYears) || !realm.hasReligion()) return;
        Empire empire = realm.GetEmpire();
        if (empire == null || empire.CoreKingdom != realm) return;
        foreach (Kingdom member in empire.kingdoms_list.ToList())
        {
            if (!Alive(member) || member == realm || member.religion == realm.religion ||
                UnityEngine.Random.value >= MemberFollowChance) continue;
            member.setReligion(realm.religion);
            RulerPersonText.SetReligion(member.RulerPerson(), realm.religion);
            if (member.capital?.data != null && !member.capital.isRekt() && member.capital.religion != realm.religion)
                BackgroundReligionSystem.Convert(member.capital, realm.religion, member.capital.religion);
        }
    }

    // 有小人时(没有背景人口传教)：皈依后的国家每年逐城改宗；哈里发国过了皈依期也慢慢改(见 CaliphateFaith)
    private static void ManualCityConversion(List<Kingdom> realms)
    {
        foreach (Kingdom realm in realms)
        {
            float chance = Within(realm.GetOrCreate().religion_converted_at, ConversionPushYears) ? ManualCityChance
                : CaliphateFaith.Attracts(realm) ? CaliphateFaith.ManualCityChance : 0f;
            if (chance <= 0f) continue;
            foreach (Kingdom member in Members(realm))
            {
                if (!member.hasReligion() || member.religion != realm.religion) continue;
                foreach (City city in member.cities.ToList())
                {
                    if (city?.data == null || city.isRekt() || city.religion == member.religion ||
                        city.hasReligion() && city.religion.GetCity() == city) continue;
                    // 外天下的宗教按跨天下折扣，本城奉本天下宗教的再减半，融过它的教义的再折(2026-11-06)
                    string sphere = ReligionSphere.SphereOfCity(city);
                    float local = chance * ReligionSphere.CrossFactor(member.religion, sphere);
                    if (city.hasReligion())
                    {
                        if (ReligionTenets.AtHome(city.religion, sphere) && !ReligionTenets.AtHome(member.religion, sphere)) local *= 0.5f;
                        local *= ReligionTenets.Pull(city.religion, member.religion);
                    }
                    if (UnityEngine.Random.value >= local) continue;
                    BackgroundReligionSystem.Convert(city, member.religion, city.religion);
                    ReligionDiagnostics.Add(ReligionDiagnostics.Manual);
                }
            }
        }
    }
}
