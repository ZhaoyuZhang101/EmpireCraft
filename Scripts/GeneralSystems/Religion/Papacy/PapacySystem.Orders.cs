using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 骑士团(宗教武装组织，存在宗教的 ReligionExtraData.Orders，每年随教权结算)：
//   · 成立：圣战告捷时没有闲着的骑士团就必定成立一个，已有的再有一半可能添一个(每个宗教最多 3 个)，驻在号召国；名号按游戏里的地名取(某某圣殿骑士团、某某医院骑士团、某某骑士团)；
//   · 大团长：驻在国里兵略最好的成年人(不是君主)，死了另选；
//   · 团库：同教国家每年捐献(政教合一捐年度经常收入的 1%，国教限制 0.5%)，养军花销从团库出；
//   · 军：团库够养几支就养几支(最多 3 支，兵额按本教人口算、每支至多 2 万人)，驻在国都；攻防按 1.4 倍计、缺粮断供只受一半损耗，
//     不随驻在国动员复员(见 CorpsSystem)；驻在国有圣战时响应概率 +40%；
//   · 镇压：驻在国欠着国债、团库超过它两年经常收入，而教权不到 40 或教廷落在世俗强国手里，每年三成可能被镇压——
//     团库充公、在该国的军就地解散；教权不到 30 或教廷之囚时骑士团就此解散，否则迁到教廷另起炉灶；
//   · 骑士团国：圣战收复圣地而圣地不归教廷的，在圣地立国；打下异教边地的，在边地立国，大团长为君(原型圣殿、条顿骑士团，见 OrderCharter)。君位推举、类别见 OrderStates。
public static partial class PapacySystem
{
    private const int MaxOrders = 3;
    private const int MaxOrderCorps = 3;
    private const float OrderCorpsPeople = 20000f;
    private const float OrderStrength = 1.4f;
    private const float SuppressChance = 0.3f;

    public static float OrderFactor(CorpsData corps) => corps != null && corps.order_id >= 0 && !CorpsSystem.IsBanner(corps) ? OrderStrength : 1f;

    public static IEnumerable<KnightOrderData> Orders(Religion religion) =>
        religion?.data == null ? Enumerable.Empty<KnightOrderData>()
            : (religion.GetOrCreate().Orders ??= new List<KnightOrderData>()).Where(order => !order.dissolved);

    public static KnightOrderData FindOrder(long id)
    {
        foreach (Religion religion in World.world.religions)
            foreach (KnightOrderData order in Orders(religion))
                if (order.id == id) return order;
        return null;
    }

    // 圣战告捷后成立骑士团
    private static void TryFoundOrder(Religion religion, Kingdom host)
    {
        // 骑士团只有普世教会有(吉哈德告捷不建圣殿、医院骑士团，见 ReligionFaith)
        if (host?.data == null || host.isRekt() || !ReligionFaith.FoundsOrders(religion) || Orders(religion).Count() >= MaxOrders ||
            IdleOrder(religion) != null && UnityEngine.Random.value >= ReligionTenets.KnightOrders.extra_chance) return;
        var data = religion.GetOrCreate();
        data.Orders ??= new List<KnightOrderData>();
        int index = data.Orders.Count % 3 + 1;
        string place = index == 1 ? CrusadeCity(religion)?.GetCityName() ?? host.capital?.GetCityName()
            : host.capital?.GetCityName() ?? host.GetKingdomName();
        var order = new KnightOrderData
        {
            id = OverallHelperFunc.IdGenerator.NextId(),
            name = string.Format(LM.Get("knight_order_name_" + index), place),
            host_kingdom_id = host.id,
            founded_at = World.world.getCurWorldTime()
        };
        data.Orders.Add(order);
        PickGrandMaster(order, host);
        RecordReligion(host, string.Format(LM.Get("knight_order_founded_history"), order.name, host.GetKingdomName()));
        TranslateHelper.LogEventMessage(string.Format(LM.Get("knight_order_founded_history"), order.name,
            host.GetKingdomName()), host);
        ReligionChronicle.Record(religion, ReligionChronicle.KindHolyWar,
            string.Format(LM.Get("knight_order_founded_history"), order.name, host.GetKingdomName()));
    }

    private static void PickGrandMaster(KnightOrderData order, Kingdom host)
    {
        Actor best = null;
        foreach (Actor actor in host.units)
        {
            if (actor?.data == null || actor.isRekt() || !actor.isAlive() || !actor.isAdult() || actor.IsRulerPerson() ||
                actor.asset == null || !actor.asset.civ || CityPopulationSystem.IsVehicle(actor)) continue;
            if (best == null || actor.warfare > best.warfare) best = actor;
        }
        // 记进族谱(没有宗族的先立一族)：并回人口后照样认得是他，不算出缺(见 GrandMasterPerson)
        best?.CheckSpecificClan(false);
        // 纯净地图上没有小人可挑：从本教同文化的城里记一位入谱
        if (best == null && RoleRecruit.Active && host.capital?.data != null && RecruitBrother(host) is { Identity: not null } recruit)
        {
            SeatGrandMaster(order, recruit);
            recruit.Identity.RecordPersonalHistory(string.Format(LM.Get("knight_order_master_history"), order.name));
            return;
        }
        order.grand_master_id = best?.id ?? -1L;
        order.grand_master_identity = best?.GetPersonalIdentity()?.id ?? -1L;
        best?.RecordPersonalHistory(string.Format(LM.Get("knight_order_master_history"), order.name));
    }

    // 大团长按族谱身份认人(2026-12-01 第 6 期)，不落成：并回人口的虚拟族人照样在任(以前人一并回人口每年就另选)；
    // 要他在圣地立国为君时才落成(见 TryFoundOrderState)。故去的、"悬空"的算出缺
    public static PersonView GrandMasterPerson(KnightOrderData order)
    {
        // 骑士团国的国君就是大团长
        if (OrderState(order)?.RulerPerson() is { Exists: true } ruler) return ruler;
        if (order == null || order.grand_master_id < 0 && order.grand_master_identity <= 0) return default;
        // 族谱判不在世时再看记着的编号上的实体(见 Empire.LivingPerson)
        PersonView person = Empire.LivingPerson(order.grand_master_id, order.grand_master_identity);
        if (!person.Exists) return default;
        // 旧档没记身份的补上；落成换了编号的改记新编号
        if (person.Identity != null) order.grand_master_identity = person.Identity.id;
        if (person.Body != null) order.grand_master_id = person.Body.id;
        return person;
    }

    // 地图上的大团长(只读；并回人口的为空，见 GrandMasterPerson)
    public static Actor GrandMaster(KnightOrderData order) => GrandMasterPerson(order).Body;

    // 大团长的名字(出缺为"无")
    public static string GrandMasterName(KnightOrderData order)
    {
        PersonView person = GrandMasterPerson(order);
        return person.Exists ? person.Name : LM.Get("label_none");
    }

    public static Kingdom Host(KnightOrderData order)
    {
        Kingdom host = order?.host_kingdom_id >= 0 ? World.world.kingdoms.get(order.host_kingdom_id) : null;
        return host?.data != null && !host.isRekt() && !host.wild ? host : null;
    }

    public static List<CorpsData> OrderCorps(KnightOrderData order)
    {
        Kingdom host = Host(order);
        return host == null ? new List<CorpsData>() : CorpsSystem.Of(host).Where(corps => corps.order_id == order.id).ToList();
    }

    // 驻在国有骑士团时响应圣战更积极
    private static float OrderHostBonus(Kingdom kingdom, Religion religion) =>
        Orders(religion).Any(order => Host(order) is Kingdom host && Realm(host) == Realm(kingdom)) ? 0.4f : 0f;

    // 每年(随教权结算)：大团长、捐献、养军、镇压
    private static void UpdateOrders(Religion religion)
    {
        foreach (KnightOrderData order in Orders(religion).ToList())
        {
            try
            {
                UpdateOrder(religion, order);
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][骑士团] {order.name} 结算失败: {exception.Message}");
            }
        }
    }

    private static void UpdateOrder(Religion religion, KnightOrderData order)
    {
        if (SecularizeOrderState(order)) return;
        CheckOrderState(religion, order);
        Kingdom host = Host(order);
        if (host == null || host.religion != religion)
        {
            Kingdom papacy = Papacy(religion);
            if (papacy == null || papacy == host)
            {
                Dissolve(religion, order, LM.Get("knight_order_dissolved_homeless"));
                return;
            }
            order.host_kingdom_id = papacy.id;
            host = papacy;
        }
        // 大团长按人认：并回人口的照样在任；故去了、不在驻在国了才另选
        PersonView master = GrandMasterPerson(order);
        if (OrderState(order) == null && (!master.Exists || master.Kingdom != host)) PickGrandMaster(order, host);
        // 捐献
        foreach (Kingdom kingdom in World.world.kingdoms)
        {
            if (kingdom?.data == null || kingdom.isRekt() || kingdom.wild || kingdom.religion != religion ||
                Realm(kingdom) != kingdom) continue;
            float rate = kingdom.GetRegime()?.GetReligionLevel() switch
            {
                ReligionLevel.High => 0.01f,
                ReligionLevel.Medium => 0.005f,
                _ => 0f
            };
            if (rate <= 0f) continue;
            long gift = Math.Min(Math.Max(0L, (long)kingdom.GetMoney()), (long)(StateDebtSystem.AnnualStableIncome(kingdom) * rate));
            if (gift <= 0) continue;
            kingdom.SubMoney((int)gift, TreasuryCategory.Gift);
            order.treasury += gift;
        }
        // 养军：每支军每年按人头付饷(同野战军)，付不起就解散一支
        List<CorpsData> corps = OrderCorps(order);
        bool war = CorpsSystem.IsAtWar(host);
        long upkeep = (long)corps.Sum(item => CityStabilityRules.CorpsAnnual(item.strength, war));
        order.treasury -= upkeep;
        if (order.treasury < 0 && corps.Count > 0)
        {
            CorpsSystem.Disband(host, corps[corps.Count - 1]);
            corps.RemoveAt(corps.Count - 1);
            order.treasury = 0;
        }
        float people = OrderPeople(religion);
        long perCorps = (long)Math.Max(1d, CityStabilityRules.CorpsAnnual(people, false) * 2d);
        int affordable = (int)Mathf.Clamp(order.treasury / perCorps, 0, MaxOrderCorps);
        City seat = host.capital;
        if (seat != null)
            for (int i = corps.Count; i < affordable; i++)
            {
                Volunteers(religion, seat, people);
                if (CorpsSystem.RaiseOrderCorps(host, seat, people, order.id) is CorpsData raised) corps.Add(raised);
            }
        foreach (CorpsData item in corps)
            if (item.strength < people)
            {
                float lack = (people - item.strength) * 0.5f;
                Volunteers(religion, seat, lack);
                CorpsSystem.ReinforceOrderCorps(host, item, lack);
            }
        TrySuppress(religion, order, host);
    }

    private static void TrySuppress(Religion religion, KnightOrderData order, Kingdom host)
    {
        Kingdom realm = Realm(host);
        if (realm == null || realm == Papacy(religion)) return;
        float authority = Authority(religion);
        bool weakChurch = authority < 40f || IsCaptive(religion);
        long income = StateDebtSystem.AnnualStableIncome(realm);
        if (!weakChurch || StateDebtSystem.Outstanding(realm) <= 0 || order.treasury <= income * 2 ||
            UnityEngine.Random.value >= SuppressChance) return;
        long seized = order.treasury;
        order.treasury = 0;
        if (seized > 0) realm.AddMoney((int)Math.Min(int.MaxValue, seized), TreasuryCategory.RecoveredFunds);
        foreach (CorpsData item in OrderCorps(order)) CorpsSystem.Disband(host, item);
        RecordReligion(realm, string.Format(LM.Get("knight_order_suppressed_history"), realm.GetKingdomName(), order.name,
            MoneyDisplay.Format(seized)));
        Kingdom papacy = Papacy(religion);
        if (authority < 30f || IsCaptive(religion) || papacy == null || Realm(papacy) == realm)
            Dissolve(religion, order, string.Format(LM.Get("knight_order_dissolved_suppressed"), order.name));
        else order.host_kingdom_id = papacy.id;
    }

    private static void Dissolve(Religion religion, KnightOrderData order, string text)
    {
        Kingdom host = Host(order);
        if (host != null)
            foreach (CorpsData item in OrderCorps(order)) CorpsSystem.Disband(host, item);
        order.dissolved = true;
        if (host != null) RecordReligion(host, text.Contains("{0}") ? string.Format(text, order.name) : text);
    }

    // 还没有自己国家、有驻地的骑士团
    private static KnightOrderData IdleOrder(Religion religion) =>
        Orders(religion).FirstOrDefault(item => item.state_kingdom_id < 0 && Host(item) != null);

    // 骑士团在圣地或异教边地立国，大团长为君。text 是记事的文案键(骑士团、城)
    private static bool TryFoundOrderState(Religion religion, City holy, string text)
    {
        KnightOrderData order = IdleOrder(religion);
        PersonView person = order == null ? default : GrandMasterPerson(order);
        if (order == null || !person.Exists || holy?.data == null) return false;
        // 纯数据君主的世界里按人立国不落成；别的照旧要他在圣地立国为君了才落成，立国不成的当场并回人口(见 KingdomFounding.Found)
        if (!person.Alive || person.Body == null && KingdomRulers.IsRuler(person)) return false;
        Kingdom former = Host(order);
        string culture = CultureService.GetRealmCulture(former);
        City origin = person.City;
        person.MoveTo(holy);
        // 圣战收复圣地(战果)：不许自立的闸放行(见 SecessionGate)
        Kingdom state = SecessionGate.Sanctioned(() =>
            KingdomFounding.Found(holy, person, fit: actor => actor.isAlive() && !actor.IsRulerPerson()));
        if (state?.data == null)
        {
            // 立国不成：挪回原来的城——不然族谱记的所在城成了圣地，次年按"不在驻在国"另选大团长
            if (origin?.data != null && !origin.isRekt() && origin != holy && person.City != origin) person.MoveTo(origin);
            return false;
        }
        // 为立国刚落成的换了编号：按新君认
        PersonView seated = state.RulerPerson();
        order.grand_master_id = seated.Exists && seated.Identity != null && seated.Identity == person.Identity ? seated.Id : person.Id;

        holy.setReligion(religion);
        foreach (CorpsData item in OrderCorps(order)) CorpsSystem.Disband(former, item);
        // 国家文化随骑士团原来的驻在国，不随当地百姓：不然立在外族城里的下个月就按当地文化改了政体(巴格达的骑士团成了哈里发国)
        CultureService.SetRealmCulture(state, culture, allowLegacyInstitutions: false);
        Proclaim(order, state);
        string founded = string.Format(LM.Get(text), order.name, holy.GetCityName());
        TranslateHelper.LogEventMessage(founded, state);
        RecordReligion(former, founded);
        ReligionChronicle.Record(religion, ReligionChronicle.KindHolyWar, founded);
        LogService.LogInfo($"[EmpireCraft][骑士团] {founded}");
        return true;
    }
}
