using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 阶级势力的取数与年结(规则见 ClassRules)。帝国在 InstitutionSystem.UpdateSocialUnrest、独立王国在 InstitutionSystem.UpdateKingdomUnrest 里
// 每年结一次；别处(派系的阶层势力、制度与诉求的支持度)只读结好的。只在主线程调用
public static class ClassPowerSystem
{
    private static ClassRules Rules => ClassRules.Config;

    // 这一国谁当家(见 ClassRules.Ruling)；还没结算过的返回空
    public static SocialClass? Ruling(ClassStruggleState state) => state == null || state.power.Count == 0 ? null
        : ClassRules.Config.Ruling(state.power, state.regard, Tide(state, "industry"), Tide(state, "masses"), PopularGrievance.IsCommoner, state.owned, state.martial);

    public static float Tide(ClassStruggleState state, string id) => state != null && state.tides.TryGetValue(id, out float value) ? value : 0f;

    public static ClassStruggleState Of(Empire empire) => empire?.data?.institution_state?.classes;

    // 这一国归哪一份：在帝国里的按帝国
    public static ClassStruggleState Of(Kingdom kingdom)
    {
        if (kingdom?.data == null) return null;
        Empire empire = kingdom.GetEmpire();
        return empire != null && !empire.isRekt() ? Of(empire) : kingdom.GetOrCreate().institution_state?.classes;
    }

    // 势力份额(合计 1)。今年还没结过的当场结；people 可传入已算好的人口份额，免得重扫人口
    public static Dictionary<SocialClass, float> Shares(InstitutionRealm realm, Dictionary<SocialClass, float> people = null)
    {
        if (realm?.Core == null || World.world == null) return people ?? new Dictionary<SocialClass, float>();
        ClassStruggleState state = realm.State?.classes;
        if (state == null || state.power.Count == 0 || state.settled_at < 0d || World.world.getCurWorldTime() < state.settled_at ||
            Date.getYearsSince(state.settled_at) >= 2)
            state = Settle(realm, WithSoldiers(realm, people ?? InstitutionSystem.BuildClassShares(realm)));
        return state?.power ?? people ?? new Dictionary<SocialClass, float>();
    }

    #region 年结

    // people 要先过 WithSoldiers
    public static ClassStruggleState Settle(InstitutionRealm realm, Dictionary<SocialClass, float> people)
    {
        InstitutionEmpireState host = InstitutionSystem.EnsureRealmState(realm);
        Kingdom core = realm?.Core;
        if (host == null || core == null || people == null || World.world == null) return null;
        ClassStruggleState state = host.classes ??= new ClassStruggleState();
        double now = World.world.getCurWorldTime();
        bool first = state.settled_at < 0d || now < state.settled_at || state.sway.Count == 0;
        float years = first ? 0f : Mathf.Clamp((float)((now - state.settled_at) / 60d), 0f, 10f);
        state.settled_at = now;

        float industry = Industry(realm), landless = Landless(core);
        state.tides = Rules.Tides(tech => TechnologySystem.RealmHasTech(core, tech), driver => Driver(driver, realm, people, landless, industry));
        Dictionary<SocialClass, float> techs = TechWeights(core), institutions = InstitutionWeights(realm);
        state.regard = Regard(core);
        var pushes = new Dictionary<SocialClass, float>();
        foreach (SocialClass social in ClassRules.All)
        {
            float target = Rules.Sway(social, ClassRules.Get(techs, social), ClassRules.Get(institutions, social), state.tides);
            state.pull[social] = target;
            state.sway[social] = first ? target : Rules.Drift(ClassRules.Get(state.sway, social), target, ClassRules.Get(state.held, social), years);
            float fortune = ClassRules.Get(state.fortune, social) * (float)Math.Pow(1f - Mathf.Clamp01(Rules.fortune_fade), years);
            if (Math.Abs(fortune) < 0.01f) state.fortune.Remove(social);
            else state.fortune[social] = fortune;
            pushes[social] = state.sway[social] + ClassRules.Get(state.fortune, social);
        }
        state.owned = Owned(realm);
        state.martial = ModernAutonomySystem.IsClique(core) || realm.IsEmpire && JuntaSystem.Active(realm.Empire);
        state.power = Rules.Power(people, landless, industry, pushes, state.owned);
        Press(host, state);
        return state;
    }

    private static float Industry(InstitutionRealm realm) =>
        realm.IsEmpire ? IndustrializationSystem.Empire(realm.Empire) : IndustrializationSystem.Kingdom(realm.Core);

    private static float Landless(Kingdom core) => LandEconomySystem.IsLandMarketOpen(core) ? Mathf.Clamp01(LandEconomySystem.GetRealmLandlessRatio(core)) : 0f;

    // 产业归公几成：只有近代国家分公私
    private static float Owned(InstitutionRealm realm)
    {
        if (!realm.IsEmpire || realm.Empire.data?.constitutional_economy == null || Rules.state_owned.Length < 3) return 0f;
        return Rules.state_owned[Mathf.Clamp(ModernPolicySystem.Nationalization(realm.Empire) + 1, 0, 2)];
    }

    // 这个阶级各样家底占全国几成(界面看"凭什么强")。people 要先过 WithSoldiers
    public static Dictionary<string, float> Estates(InstitutionRealm realm, SocialClass social, Dictionary<SocialClass, float> people) =>
        Rules.Estates(social, people, Landless(realm.Core), Industry(realm), Owned(realm));

    // 怨气最重的(不满 least 的不算)
    public static (SocialClass? social, float value) Angriest(InstitutionEmpireState host, float least)
    {
        SocialClass? who = null;
        float top = least;
        if (host?.classes == null || host.class_grievances == null) return (null, 0f);
        foreach (KeyValuePair<SocialClass, float> pair in host.class_grievances)
        {
            if (pair.Value < top || ClassRules.Get(host.classes.power, pair.Key) < 0.005f) continue;
            top = pair.Value;
            who = pair.Key;
        }
        return (who, who == null ? 0f : top);
    }

    // 头上的压制随怨气、驻军变：怨气结完再算一遍
    public static void Press(InstitutionEmpireState host, ClassStruggleState state)
    {
        foreach (SocialClass social in ClassRules.All)
            state.held[social] = Rules.Held(social, state.power, host.class_grievances, host.social_suppression);
    }

    // 背景人口里没有军人这一类(见 CityPopulationSystem.TargetClassShares)，按现役兵数对户数补上
    public static Dictionary<SocialClass, float> WithSoldiers(InstitutionRealm realm, Dictionary<SocialClass, float> people)
    {
        int soldiers = 0;
        float households = 0f;
        foreach (Kingdom kingdom in realm.Scope)
        {
            if (kingdom?.data == null || kingdom.isRekt()) continue;
            soldiers += Math.Max(0, kingdom.countTotalWarriors());
            households += CityPopulationSystem.Households(kingdom);
        }
        float army = households > 0f ? Mathf.Clamp(soldiers / households, 0f, 0.12f) : 0f;
        if (army <= ClassRules.Get(people, SocialClass.Army)) return people;
        return new Dictionary<SocialClass, float>(people) { [SocialClass.Army] = army };
    }

    // 时代潮的国情那一半
    private static float Driver(string key, InstitutionRealm realm, Dictionary<SocialClass, float> people, float landless, float industry)
    {
        Kingdom core = realm.Core;
        switch (key)
        {
            case "slaves": return Mathf.Clamp01(ClassRules.Get(people, SocialClass.Slave) / 0.15f);
            case "fief":
                return core.GetRegime()?.type is RegimeType.Feudalism or RegimeType.ZhouFeudalism or RegimeType.YouMu or RegimeType.NomadFeudalism ? 1f : 0f;
            case "landless": return LandEconomySystem.IsLandMarketOpen(core) ? Mathf.Clamp01(0.15f + landless / 0.35f) : 0f;
            case "office": return GranarySystem.Enabled(core) ? 1f : 0.4f;
            case "trade": return Mathf.Clamp01((ClassRules.Get(people, SocialClass.Merchant) + ClassRules.Get(people, SocialClass.Citizen)) / 0.2f);
            case "arms": return Mathf.Clamp01(ClassRules.Get(people, SocialClass.Army) / 0.03f);
            case "industry": return Mathf.Clamp01(industry);
            case "letters": return Mathf.Clamp01(MediaSystem.PrintLevel(core) / (float)MediaSystem.PrintPress);
            default: return 1f;
        }
    }

    // 每项科技对各阶级的利弊合计(见 TechDriveSystem.ClassEffects)，没写到的照近亲推
    private static readonly Dictionary<string, Dictionary<SocialClass, float>> TechCache = new();

    private static Dictionary<SocialClass, float> TechWeights(Kingdom core)
    {
        var sum = new Dictionary<SocialClass, float>();
        if (!TechnologySystem.IsActiveFor(TechnologySystem.GetCultureOf(core))) return sum;
        foreach (TechNodeConfig tech in TechnologySystem.Techs)
        {
            if (tech == null || !TechnologySystem.RealmHasTech(core, tech.id)) continue;
            if (!TechCache.TryGetValue(tech.id, out Dictionary<SocialClass, float> effects))
                TechCache[tech.id] = effects = Filled(TechDriveSystem.ClassEffects(tech.id));
            foreach (KeyValuePair<SocialClass, float> pair in effects) sum[pair.Key] = ClassRules.Get(sum, pair.Key) + pair.Value;
        }
        return sum;
    }

    // 已施行的制度抬了谁、压了谁
    private static Dictionary<SocialClass, float> InstitutionWeights(InstitutionRealm realm)
    {
        var sum = new Dictionary<SocialClass, float>();
        foreach (InstitutionNodeConfig node in InstitutionSystem.InForce(realm))
        {
            foreach (KeyValuePair<SocialClass, float> pair in node.politics.support_classes) sum[pair.Key] = ClassRules.Get(sum, pair.Key) + pair.Value;
            foreach (KeyValuePair<SocialClass, float> pair in node.politics.oppose_classes) sum[pair.Key] = ClassRules.Get(sum, pair.Key) - pair.Value;
        }
        return sum;
    }

    // 朝中向着谁：各派按占比，乘它对这个阶级的亲疏
    private static Dictionary<SocialClass, float> Regard(Kingdom core)
    {
        var result = new Dictionary<SocialClass, float>();
        foreach (FixedFaction faction in core.GetRegime()?.GetPlayerFactions() ?? Enumerable.Empty<FixedFaction>())
        {
            if (faction == null || faction.Ban) continue;
            float share = core.GetFactionRatioValue(faction) / 100f;
            if (share <= 0f) continue;
            FactionClassSystem.EnsureProfile(faction);
            foreach (SocialClass social in ClassRules.All)
                result[social] = Mathf.Clamp(ClassRules.Get(result, social) + share * ClassRules.Get(faction.ClassAffinities, social) / 100f, -1f, 1f);
        }
        return result;
    }

    // 把没写到的阶级照近亲补进一张利害表
    public static Dictionary<SocialClass, float> Filled(Dictionary<SocialClass, float> effects)
    {
        var result = new Dictionary<SocialClass, float>(effects);
        foreach (SocialClass social in Rules.derived.Keys)
        {
            if (effects.ContainsKey(social)) continue;
            float value = Rules.Derive(effects, social);
            if (Math.Abs(value) >= 0.05f) result[social] = value;
        }
        return result;
    }

    // 制度节点的支持与反对两张表一起补：明写在任何一边的不动，推出来的正负归到该去的那边
    public static void Fill(Dictionary<SocialClass, float> support, Dictionary<SocialClass, float> oppose)
    {
        if (support == null || oppose == null || support.Count + oppose.Count == 0) return;
        var net = new Dictionary<SocialClass, float>(support);
        foreach (KeyValuePair<SocialClass, float> pair in oppose) net[pair.Key] = ClassRules.Get(net, pair.Key) - pair.Value;
        foreach (KeyValuePair<SocialClass, float> pair in Filled(net))
        {
            if (net.ContainsKey(pair.Key)) continue;
            float value = (float)Math.Round(Math.Abs(pair.Value), 2);
            if (value < 0.1f) continue;
            (pair.Value > 0f ? support : oppose)[pair.Key] = value;
        }
    }

    #endregion

    #region 怨气

    // 时代与朝局给这个阶级添的怨气，以及最重的那一桩(界面键 social_cause_*)
    public static (float value, string cause) Grievance(InstitutionRealm realm, SocialClass social)
    {
        ClassStruggleState state = realm?.State?.classes;
        if (state == null) return (0f, "");
        float power = ClassRules.Get(state.power, social), sway = ClassRules.Get(state.sway, social);
        (float burden, string tide) = Rules.Burden(social, state.tides, Relief(realm, social));
        float lag = Rules.Lag(power, sway, ClassRules.Get(state.regard, social));
        float decline = Rules.Decline(power, sway);
        float strain = Rules.Strain(social, Crisis(realm));
        float top = burden;
        string cause = "tide_" + tide;
        void Weigh(float value, string key)
        {
            if (value <= top) return;
            top = value;
            cause = key;
        }
        Weigh(lag, "lag");
        Weigh(decline, "decline");
        Weigh(strain, "strain");
        return (burden + lag + decline + strain, top > 0f ? cause : "");
    }

    // 有没有替他说话的制度：施行越久越走样。工人另看劳动法、工钱、福利；军人看饷发不发得出
    private static float Relief(InstitutionRealm realm, SocialClass social)
    {
        CultureInstitutionState culture = InstitutionSystem.GetOrCreateCultureState(realm.Culture);
        float relief = Rules.Relief(InstitutionSystem.InForce(realm)
            .Where(node => ClassRules.Get(node.politics.support_classes, social) > 0f)
            .Select(node => (node.politics.support_classes[social],
                culture?.enacted_timestamps != null && culture.enacted_timestamps.TryGetValue(node.id, out double at) ? (float)Math.Max(0, Date.getYearsSince(at)) : 0f)));
        if (social == SocialClass.Army) return realm.State.arrears_months > 0f ? 1f - Mathf.Clamp01(realm.State.arrears_months / 6f) : 1f;
        if (social == SocialClass.Labour)
        {
            // 前朝的老制度管不到工厂里的事：只认劳动立法、工钱、福利，别的抵两成
            ConstitutionalEconomyState economy = realm.Empire?.data?.constitutional_economy;
            relief *= 0.2f;
            if (economy != null) relief += Rules.LabourRelief(economy.labour_law, economy.wage_level, economy.welfare_funded ? economy.welfare_level : 0);
        }
        return Mathf.Clamp01(relief);
    }

    // 世道乱到几成(0~1)：王朝积弊过了危机线往上
    public static float Crisis(InstitutionRealm realm)
    {
        if (realm?.Core == null) return 0f;
        float strain = realm.IsEmpire ? DynasticCycleSystem.GetPressure(realm.Empire) : RealmStrain.Of(realm.Kingdom);
        float dynasty = Mathf.Clamp01((strain - DynasticCycleRules.CrisisPressure) / Math.Max(1f, DynasticCycleRules.SaturatedPressure - DynasticCycleRules.CrisisPressure));
        return realm.IsEmpire && EconomicCycleSystem.InCrisis(realm.Empire) ? Math.Max(0.6f, dynasty) : dynasty;
    }

    #endregion

    // 时代潮让哪些阶级人多起来(见 CityPopulationSystem.TargetClassShares；工业那一波的工人、资本家由工厂岗位自己算)
    public static void Swell(Kingdom kingdom, Dictionary<SocialClass, float> shares)
    {
        ClassStruggleState state = Of(kingdom);
        if (state?.tides == null || state.tides.Count == 0) return;
        foreach (ClassTide tide in Rules.tides)
        {
            if (tide.people.Count == 0 || !state.tides.TryGetValue(tide.id, out float at) || at <= 0f) continue;
            foreach (KeyValuePair<SocialClass, float> pair in tide.people)
                if (shares.TryGetValue(pair.Key, out float share) && share > 0f) shares[pair.Key] = share * (1f + pair.Value * at);
        }
    }
}
