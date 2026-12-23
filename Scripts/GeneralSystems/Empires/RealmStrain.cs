using System;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;

namespace EmpireCraft.Scripts.GeneralSystems;

// 一般王国的积弊(用户 2026-12-21 "或者是给一般的王国也加上积弊"，起因是乱世里没归入帝国的小国年年爆民间起义、越分越碎)。
// 没归入帝国的近代以前的国家各记各的，涨法照王朝积弊(见 DynasticCycleRules)：立国从零攒起，只涨不降，治世、明君只给增长打折，
// 昏君、亏空、腐败、连年苛政加速。快慢另算：王朝那套是按三百年国祚排的(头八十年只有二成)，一般王国大多活不到，
// 照搬过来一百五十年最高才攒到 9(核心实跑)，等于没有；改成立国头十年不涨、之后一直两倍，平常治理一百多年进末世，治世更久，昏乱的几十年。
//   · 没攒到危机线(60)的，境内不爆民间起义(见 RisenRealms)；过了危机线算末世，打着仗也爆；满额每年必有民变；
//   · 起义起家的从起事那年算；从帝国里出来的从出来那年算；
//   · 君主换了别的宗族算改朝换代：照王朝的规矩只留四分之一；
//   · 归了帝国就照帝国的王朝积弊走，自己的清掉；
//   · 旧档头一次结算按年岁补入一部分(至多 50)，不会一读档就满地末世。
// 快慢在 UprisingRules.json 的 realm_strain_pace、realm_strain_grace_years。只在主线程调用
public static class RealmStrain
{
    // 一次至多补算几年(国多时年结会拖几个月，不会差太远)
    private const int MaxYears = 5;

    private static bool InEmpire(Kingdom kingdom) => kingdom.GetEmpire() is Empire empire && !empire.isRekt();

    public static bool Applies(Kingdom kingdom) =>
        kingdom?.data != null && !kingdom.isRekt() && !kingdom.wild && !InEmpire(kingdom) && !ModernStability.IsModern(kingdom);

    public static float Of(Kingdom kingdom) => Applies(kingdom) ? Math.Max(0f, Math.Min(100f, kingdom.GetOrCreate().realm_strain)) : 0f;

    public static bool InCrisis(Kingdom kingdom) => Of(kingdom) >= DynasticCycleRules.CrisisPressure;

    public static bool IsSaturated(Kingdom kingdom) => Of(kingdom) >= DynasticCycleRules.SaturatedPressure;

    // 满额几年(没满额是 0)
    public static float SaturatedYears(Kingdom kingdom)
    {
        if (!IsSaturated(kingdom)) return 0f;
        double since = kingdom.GetOrCreate().realm_strain_full_at;
        return since < 0d || Now < since ? 0f : Math.Max(0, Date.getYearsSince(since));
    }

    private static double Now => World.world?.getCurWorldTime() ?? 0d;

    // 国祚：从积弊起算的那年数
    private static int Age(double since) => since < 0d || Now < since ? 0 : Math.Max(0, Date.getYearsSince(since));

    // 归在帝国里的：自己的清掉，记下这时候——哪天出来就从那年算起(每年问一次，见 HarshRuleSystem.TryYearlyKingdomScan)
    public static void Forget(Kingdom kingdom)
    {
        if (kingdom?.data == null) return;
        var data = kingdom.GetOrCreate();
        data.realm_strain = -1f;
        data.realm_strain_full_at = -1d;
        data.realm_strain_house = -1L;
        data.realm_strain_since = data.realm_strain_at = Now;
    }

    // 头一次结算从哪年算起：起义起家的从起事，在帝国里待过的从出来，别的从立国
    private static double Start(Kingdom kingdom, KingdomExtension.KingdomExtraData data)
    {
        double at = data.last_rebellion_cause?.timestamp ?? -1d;
        at = Math.Max(at, Math.Max(data.left_empire_at, data.realm_strain_since));
        if (at < 0d) at = kingdom.data.created_time;
        return at < 0d || at > Now ? Now : at;
    }

    // 统一战争的胜仗消积弊(见 UnifyMerit)；还没结算过的不动
    public static void Relieve(Kingdom kingdom, float amount)
    {
        if (amount <= 0f || !Applies(kingdom)) return;
        var data = kingdom.GetOrCreate();
        if (data.realm_strain <= 0f) return;
        data.realm_strain = DynasticCycleRules.Advance(data.realm_strain, -amount);
        if (data.realm_strain < DynasticCycleRules.SaturatedPressure) data.realm_strain_full_at = -1d;
    }

    // 每年一次(HarshRuleSystem.UpdateKingdom)；burden 是不含积弊本身的苛政
    public static void Update(Kingdom kingdom, float burden)
    {
        if (!Applies(kingdom) || World.world == null) return;
        var data = kingdom.GetOrCreate();
        double now = Now;
        bool bankrupt = kingdom.GetMoney() < 0, atWar = kingdom.hasEnemies();
        double corruption = CorruptionSystem.GetRate(kingdom);
        PersonView ruler = kingdom.RulerPerson();
        bool vacant = !ruler.Alive;
        long house = ruler.Identity?._specificClan?.id ?? -1L;
        if (data.realm_strain < 0f || data.realm_strain_at < 0d || now < data.realm_strain_at)
        {
            data.realm_strain_since = Start(kingdom, data);
            bool good = !bankrupt && !atWar && burden <= 20f && corruption <= 0.25d && !vacant;
            data.realm_strain = DynasticCycleRules.LegacyPressure(Age(data.realm_strain_since), burden, good);
            data.realm_strain_at = now;
            data.realm_strain_house = house;
            return;
        }
        int years = Math.Min(MaxYears, Date.getYearsSince(data.realm_strain_at));
        if (years < 1) return;
        data.realm_strain_at = now;
        if (house > 0L)
        {
            if (data.realm_strain_house > 0L && data.realm_strain_house != house &&
                !SpecificClanManager.SameLineage(SpecificClanManager.Get(data.realm_strain_house), ruler.Identity._specificClan))
            {
                data.realm_strain = DynasticCycleRules.Carry(data.realm_strain, DynasticCycleSystem.Transition.Clear);
                data.realm_strain_since = now;
                data.realm_strain_full_at = -1d;
            }
            data.realm_strain_house = house;
        }
        int age = Age(data.realm_strain_since);
        float quality = vacant ? 0f : RulerQualitySystem.StrainDelta(ruler);
        float growth = DynasticCycleRules.AnnualGrowth(age, burden, bankrupt, atWar, corruption, vacant,
            RulerTraitSystem.ReignedBy(kingdom, RulerTraitSystem.Restorer), quality < 0f, Math.Max(0f, quality));
        // 立国头几年不涨；隔几年才结到的，只算过了头几年的那几年
        years = Math.Max(0, Math.Min(years, age - UprisingRules.Config.realm_strain_grace_years));
        float change = growth * Math.Max(0f, UprisingRules.Config.realm_strain_pace);
        float before = data.realm_strain;
        data.realm_strain = DynasticCycleRules.Advance(before, change * years);
        string name = kingdom.GetKingdomName();
        if (before < DynasticCycleRules.CrisisPressure && data.realm_strain >= DynasticCycleRules.CrisisPressure)
            EventRecorder.Record(kingdom, string.Format(LM.Get("realm_strain_crisis_history"), name), ruler);
        if (data.realm_strain < DynasticCycleRules.SaturatedPressure) data.realm_strain_full_at = -1d;
        else if (data.realm_strain_full_at < 0d)
        {
            data.realm_strain_full_at = now;
            EventRecorder.Record(kingdom, string.Format(LM.Get("dynastic_saturated_history"), name), ruler);
        }
    }
}
