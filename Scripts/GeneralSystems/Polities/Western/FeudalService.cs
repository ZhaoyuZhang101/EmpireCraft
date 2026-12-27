using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 封臣服役：西方封建之国出兵在外，各伯爵领一家一家表态(规则见 FeudalServiceRules)。
//   · 国王出征时各家或带兵应召、或交钱免役(要有封建契约)、或抗命不来；被夺了邑的听夺它的那家；
//   · 应召的打满期限就回家，歇过了再征；立了契约、国库付得起的，加饷再留一阵；圣战、雄主亲征期限加倍；
//   · 都城的兵归国王自己，不限期；有人打上门来，全国都守到底；军事革命以后有了常备军，不再论期限；
//   · 应召的里头出兵最多的几家各自成军，伯爵亲自统领，兵不再归国王那一份；期满回本领解散(见 CorpsSystem.Banners)；
//   · 收兵以后算账：王权够就追究抗命的，削其私兵；不够，他私兵更盛，王权再跌。
// 随宗主出征的附庸国同此，期满后都城也只留几成兵。兵源在 CityPopulationSystem.LevyBackground 打折，回家与再征见 CorpsSystem.ScaleService
public static class FeudalService
{
    private const string NodeContract = "western_feudal_contract", NodeStanding = "western_military_revolution";
    // 份额差这么多才动兵，免得人口微动就来回增减
    private const float Slack = 0.05f;
    // 算全数兵源时不打折
    private static bool _whole;

    private static FeudalServiceRules Rules => FeudalServiceRules.Config;

    private static bool Has(Kingdom kingdom, string node) => InstitutionSystem.IsEnacted(CultureService.GetRealmCulture(kingdom), node);

    public static bool Applies(Kingdom kingdom) => Rules.enabled && CorpsSystem.Enabled && CityPopulationSystem.AbstractPopulationEnabled &&
        RoyalPower.Applies(kingdom) && WesternRealm.Applies(kingdom) && !Has(kingdom, NodeStanding);

    private static bool Alive(City city) => city?.data != null && !city.isRekt();

    // 自家的事，不算替国王出征
    private static bool OwnCause(War war) => war.GetEmpireWarType() is EmpireWarType.附庸独立 or EmpireWarType.王位之争 or EmpireWarType.贵族起兵 or
        EmpireWarType.市镇自立 or EmpireWarType.地方独立 or EmpireWarType.派系叛乱 or EmpireWarType.地方叛乱 or EmpireWarType.民族叛乱 or EmpireWarType.宗教叛乱;

    // 国王从这城征得到几成(CityPopulationSystem.LevyBackground)
    public static float LevyFactor(City city)
    {
        if (_whole || city?.kingdom?.data == null) return 1f;
        var data = city.kingdom.GetOrCreate();
        // 自己成了军的：兵都在他那支军里，国王不能再征一遍
        if (city.GetOrCreate().fief_service == FeudalServiceRules.Bannered && CorpsSystem.BannerOf(city.kingdom, (RoyalPower.SeatOf(city) ?? city).id) != null) return 0f;
        return data.service_phase == FeudalServiceRules.None ? 1f
            : Rules.Levy(data.service_phase, city.GetOrCreate().fief_service, city == city.kingdom.capital, data.service_follows, data.service_threat);
    }

    public static void Monthly()
    {
        foreach (Kingdom kingdom in World.world.kingdoms.list.ToList())
        {
            if (kingdom?.data == null || kingdom.isRekt() || kingdom.wild) continue;
            try
            {
                Step(kingdom);
                TendBanners(kingdom);
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][服役] {kingdom.data.name} 推进失败: {exception}");
            }
        }
    }

    private static void Step(Kingdom kingdom)
    {
        var data = kingdom.GetOrCreate();
        bool campaign = false, defending = false, holy = false, follows = false;
        if (Applies(kingdom))
        {
            Kingdom lord = FeudalVassalService.GetOverlord(kingdom);
            foreach (War war in kingdom.getWars())
            {
                if (war?.data == null || war.hasEnded()) continue;
                if (OwnCause(war) || !war.isAttacker(kingdom))
                {
                    defending = true;
                    continue;
                }
                campaign = true;
                holy |= war.GetEmpireWarType() == EmpireWarType.神圣;
                follows |= lord != null && war.isAttacker(lord);
            }
        }
        if (!campaign)
        {
            if (data.service_phase != FeudalServiceRules.None) Dismiss(kingdom);
            return;
        }
        data.service_follows = follows;
        data.service_threat = defending || kingdom.cities.Any(city => Alive(city) && FrontSystem.Battles.ContainsKey(city.id));
        bool cause = data.service_cause = holy || WesternRealm.Conqueror(kingdom);
        bool called = data.service_phase == FeudalServiceRules.None;
        if (called) Call(kingdom);
        else if (!data.service_threat)
        {
            // 在营的只数打着仗的月份：行军、对峙不算
            if (data.service_phase != FeudalServiceRules.Serving || CorpsSystem.Of(kingdom).Any(FrontSystem.EngagedLastMonth)) data.service_months++;
            bool canStay = data.service_phase is FeudalServiceRules.Serving or FeudalServiceRules.Staying && Has(kingdom, NodeContract) && PayStay(kingdom, data.service_phase);
            int next = Rules.Next(data.service_phase, data.service_months, cause, canStay);
            if (next == FeudalServiceRules.None)
            {
                Call(kingdom);
                called = true;
            }
            else if (next != data.service_phase)
            {
                data.service_phase = next;
                data.service_months = 0;
                if (Counties(kingdom).Any(city => FeudalServiceRules.Answered(city.GetOrCreate().fief_service)))
                    Tell(next == FeudalServiceRules.Home ? "fief_service_expired" : "fief_service_stayed", kingdom, kingdom.GetKingdomName());
            }
        }
        Scutage(kingdom);
        Muster(kingdom);
        if (called) RaiseBanners(kingdom);
    }

    private static IEnumerable<City> Counties(Kingdom kingdom) => kingdom.cities.Where(city => Alive(city) && city != kingdom.capital);

    // 征召：各家表态，兼着几城的一家只表一次态
    private static void Call(Kingdom kingdom)
    {
        var data = kingdom.GetOrCreate();
        data.service_phase = FeudalServiceRules.Serving;
        data.service_months = 0;
        bool contract = Has(kingdom, NodeContract);
        float power = RoyalPower.Of(kingdom);
        var stances = new Dictionary<long, int>();
        var count = new int[4];
        foreach (City city in Counties(kingdom).ToList())
        {
            City seat = RoyalPower.SeatOf(city) ?? city;
            if (!stances.TryGetValue(seat.id, out int stance))
            {
                stance = Rules.Stance(power, RoyalPower.PrivateShare(seat), AdministrativeControlSystem.Yield(seat), contract,
                    Merchants.Cash(seat) >= Fee(seat) * 24d, UnityEngine.Random.value, UnityEngine.Random.value);
                stances[seat.id] = stance;
                count[stance]++;
            }
            city.GetOrCreate().fief_service = stance;
        }
        PickBanners(kingdom);
        if (stances.Count > 0)
            Tell("fief_service_called", kingdom, kingdom.GetKingdomName(), count[FeudalServiceRules.Came], count[FeudalServiceRules.Paid], count[FeudalServiceRules.Refused]);
    }

    private static IEnumerable<IGrouping<long, City>> Houses(Kingdom kingdom, int stance) => Counties(kingdom)
        .Where(city => city.GetOrCreate().fief_service == stance).GroupBy(city => (RoyalPower.SeatOf(city) ?? city).id);

    private static float _fill = 1f;

    // 出兵最多、伯爵自己带得了兵的几家，各打各的旗号
    private static void PickBanners(Kingdom kingdom)
    {
        List<IGrouping<long, City>> houses = Houses(kingdom, FeudalServiceRules.Came).Where(house => CorpsSystem.CanBanner(World.world.cities.get(house.Key))).ToList();
        // 国王的兵是逐月征满的，还看养不养得起；伯爵按同样的成数出人，不然一开战就凭空多出一倍的兵
        _fill = Rules.BannerFill(CorpsSystem.Of(kingdom).Where(corps => corps.order_id < 0 && !corps.militia).Sum(corps => corps.strength),
            kingdom.cities.Where(Alive).Sum(Men));
        List<long> afield = CorpsSystem.Of(kingdom).Where(CorpsSystem.IsBanner).Select(corps => corps.banner_city_id).ToList();
        List<long> picked = Rules.Banners(houses.Select(house => new KeyValuePair<long, float>(house.Key, house.Sum(Men) * _fill)).ToList(), afield);
        foreach (IGrouping<long, City> house in houses.Where(house => picked.Contains(house.Key)))
            foreach (City city in house.ToList()) city.GetOrCreate().fief_service = FeudalServiceRules.Bannered;
    }

    // 国王那份先减下来(见 Muster)，再各自成军
    private static void RaiseBanners(Kingdom kingdom)
    {
        foreach (IGrouping<long, City> house in Houses(kingdom, FeudalServiceRules.Bannered).ToList())
        {
            City seat = World.world.cities.get(house.Key);
            PersonView lord = seat.LeaderPerson();
            SpecificClan clan = lord.Identity == null ? null : SpecificClanManager.Get(lord.Identity.specific_clan_id);
            CorpsData corps = CorpsSystem.RaiseBanner(kingdom, seat, clan == null ? seat.id : KingdomFlagSystem.LineageId(clan), house.Select(city => (city, Men(city) * _fill)).ToList());
            if (corps != null) Tell("fief_banner_raised", kingdom, lord.Name, seat.GetCityName(), CorpsSystem.ShortStrength(corps.strength));
        }
    }

    // 各伯爵军每月看一回：城易了主的另行安置；期满、收兵、变了卦的往家走，到家解散；半路上有人打上门的掉头回来
    private static void TendBanners(Kingdom kingdom)
    {
        if (!CorpsSystem.Of(kingdom).Exists(CorpsSystem.IsBanner)) return;
        var data = kingdom.GetOrCreate();
        foreach (CorpsData corps in CorpsSystem.Of(kingdom).Where(CorpsSystem.IsBanner).ToList())
        {
            City seat = World.world.cities.get(corps.banner_city_id);
            if (!Alive(seat) || seat.kingdom != kingdom || seat == kingdom.capital) CorpsSystem.SettleBanner(kingdom, corps, seat);
            else if (corps.strength < 1f) CorpsSystem.DisbandBanner(kingdom, corps);
            else if (FeudalServiceRules.Afield(data.service_phase, seat.GetOrCreate().fief_service, data.service_threat))
            {
                if (corps.task == CorpsSystem.Homeward) corps.task = "reserve";
            }
            else if (CorpsSystem.SendHome(corps, seat, Rules.banner_walk))
            {
                Tell("fief_banner_home", kingdom, CorpsSystem.Name(corps));
                CorpsSystem.DisbandBanner(kingdom, corps);
            }
        }
    }

    private static float Men(City city)
    {
        _whole = true;
        try
        {
            return CityPopulationSystem.LevyBackground(city) * CityPopulationSystem.DoctrineOf(city.kingdom).LevyShare;
        }
        finally
        {
            _whole = false;
        }
    }

    // 一个月的免役钱
    private static double Fee(City city) => CityStabilityRules.CorpsAnnual(Men(city), true) / 12d * Rules.scutage_share;

    private static void Scutage(Kingdom kingdom)
    {
        if (!TreasurySystem.Enabled(kingdom)) return;
        long paid = 0L;
        foreach (City city in Counties(kingdom))
            if (city.GetOrCreate().fief_service == FeudalServiceRules.Paid) paid += Merchants.Take(city, (long)Math.Ceiling(Fee(city)));
        if (paid <= 0L) return;
        kingdom.AddMoney(Merchants.Int(paid), TreasuryCategory.Scutage);
        // 收来的钱雇佣兵
        if (MercenarySystem.HiredBy(kingdom).Count == 0) MercenarySystem.HireBest(kingdom);
    }

    // 留营的月饷；还在头一期的只看付不付得起
    private static bool PayStay(Kingdom kingdom, int phase)
    {
        float men = Counties(kingdom).Where(city => FeudalServiceRules.Answered(city.GetOrCreate().fief_service)).Sum(Men);
        int bill = Mathf.CeilToInt((float)(CityStabilityRules.CorpsAnnual(men, true) / 12d) * Rules.stay_pay);
        if (men < 1f || !TreasurySystem.Enabled(kingdom)) return false;
        return phase == FeudalServiceRules.Staying ? TreasurySystem.TrySpend(kingdom, bill, TreasuryCategory.War)
            : StateSettlementSystem.DiscretionaryFunds(kingdom) >= bill * 3L;
    }

    // 按眼下征得到的份额收放军队
    private static void Muster(Kingdom kingdom)
    {
        var data = kingdom.GetOrCreate();
        float whole = kingdom.cities.Where(Alive).Sum(Men);
        float share = whole < 1f ? 1f : kingdom.cities.Where(Alive).Sum(city => Men(city) * LevyFactor(city)) / whole;
        // 一城一兵也不剩的国，留个看家的底
        share = Mathf.Clamp(share, 0.05f, 1f);
        if (Mathf.Abs(share - data.service_share) < Slack && share < 1f || share == data.service_share) return;
        CorpsSystem.ScaleService(kingdom, share / Mathf.Max(0.05f, data.service_share));
        data.service_share = share;
    }

    // 收兵：论功过，各家记的表态清掉
    private static void Dismiss(Kingdom kingdom)
    {
        var data = kingdom.GetOrCreate();
        bool judged = RoyalPower.Applies(kingdom);
        float power = RoyalPower.Of(kingdom);
        bool punish = power >= Rules.punish_power, any = false;
        foreach (City city in kingdom.cities.Where(Alive))
        {
            var fief = city.GetOrCreate();
            bool refused = fief.fief_service == FeudalServiceRules.Refused && city != kingdom.capital;
            fief.fief_service = 0;
            if (!refused || !judged) continue;
            any = true;
            fief.fief_private = Mathf.Clamp(fief.fief_private + (punish ? -Rules.punish_private : Rules.defy_private), 0f, RoyalPowerRules.MaxPrivate);
            if (RoyalPower.SeatOf(city) == city)
                Tell(punish ? "fief_service_punished" : "fief_service_defied", kingdom, kingdom.GetKingdomName(), city.GetCityName());
        }
        if (any && !punish) RoyalPower.Shift(kingdom, -Rules.defy_power);
        data.service_phase = FeudalServiceRules.None;
        data.service_months = 0;
        data.service_share = 1f;
        data.service_threat = data.service_follows = data.service_cause = false;
    }

    private static void Tell(string key, Kingdom realm, params object[] args)
    {
        string text = string.Format(LM.Get(key), args);
        TranslateHelper.LogEventOnly(text, realm);
        LogService.LogInfo($"[EmpireCraft][服役] {text}");
    }

    // 界面用：这家眼下的服役情形；没在征召的为空
    public static (string text, string hex) Text(City city)
    {
        if (city?.kingdom?.data == null || city == city.kingdom.capital) return (null, null);
        var data = city.kingdom.GetOrCreate();
        int stance = city.GetOrCreate().fief_service;
        if (data.service_phase == FeudalServiceRules.None || stance == 0) return (null, null);
        if (stance == FeudalServiceRules.Refused) return (LM.Get("fief_service_refused"), "#D0604C");
        if (stance == FeudalServiceRules.Paid) return (LM.Get("fief_service_paid"), "#E8BC55");
        if (data.service_threat) return (LM.Get("fief_service_guard"), "#7DB86A");
        if (data.service_phase == FeudalServiceRules.Home) return (LM.Get("fief_service_home"), "#8D9690");
        return (string.Format(LM.Get(data.service_phase == FeudalServiceRules.Staying ? "fief_service_stay" : "fief_service_came"),
            Mathf.Max(1, Rules.Term(data.service_phase, data.service_cause) - data.service_months)), "#7DB86A");
    }
}
