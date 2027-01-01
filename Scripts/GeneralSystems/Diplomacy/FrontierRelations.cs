using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 农耕与游牧之间(用户 2026-10-19 选"和亲互市与降部戍边")，每年一次：
//   · 和亲：定居的君主制帝国与接壤的游牧政权(有游牧特性的文化)，对方兵力不弱于本国八成、或近十年来劫掠过本国时，
//     有一定机会和亲——君主的女儿或宗室女嫁给可汗或其储君(找不到合适的人也照样议和)，此后每年送岁币
//     (见 KingdomExtension.JoinGivenAlliance，二十年；岁币两国互不开战，见 WarGate)，正打着的仗就此罢兵；
//   · 互市：游牧与定居的邻国相安(不在打仗、近五年没劫掠过)，两边每年各得一笔市易之利，按两国中较少的人口算；
//     本文化施行了商队贸易(特性 caravan_trade)的，与任何异族邻国都有陆路商路，所得多两成半
//     (以前多五成；用户 2026-10-21 选文明平衡 A2"阿拉伯财政降一档"：互市、人头税、早早到高税叠在一起，前中期最富)；
//     通达层算好后(用户 2026-11-06 同意"先信息类、再贸易迁徙"，见 ConnectivitySystem)：两国人员往来的通达(取好的一边)
//     不到 frontier_market_min 的不通市——接壤却隔着雪山大漠、商旅过不去的，互市开不起来；
//   · 降部戍边：游牧政权战败、要向施行了羁縻的帝国称臣时，改为内附——整部并入帝国为羁縻州，承担边防(见 WarGoalSystem、
//     JimiSystem 的边防义务)。
public static class FrontierRelations
{
    public const string CaravanFeature = "caravan_trade";
    private const float HeqinChance = 0.2f, HeqinPowerShare = 0.8f, CaravanBonus = 1.25f;
    private const int HeqinRaidYears = 10, MarketRaidYears = 5;
    private static double _lastScan = -1d;

    public static void ResetWorldState() => _lastScan = -1d;

    public static bool IsNomadRealm(Kingdom kingdom) =>
        kingdom?.data != null && !kingdom.isRekt() && CultureService.GetRealmCulture(kingdom).IsNomadCulture();

    public static void TryYearlyScan()
    {
        if (World.world?.kingdoms == null || ModClass.EMPIRE_MANAGER == null || ModClass.IS_CLEAR) return;
        double now = World.world.getCurWorldTime();
        if (_lastScan >= 0d && now >= _lastScan && Date.getYearsSince(_lastScan) < 1) return;
        _lastScan = now;
        var settled = new HashSet<(long, long)>();
        foreach (Empire empire in ModClass.EMPIRE_MANAGER.ToList())
        {
            try
            {
                Scan(empire, settled);
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][边地] {empire?.GetEmpireName()} 和亲互市结算失败: {exception.Message}");
            }
        }
    }

    private static void Scan(Empire empire, HashSet<(long, long)> settled)
    {
        Kingdom core = empire?.CoreKingdom;
        if (empire?.data == null || empire.isRekt() || empire.IsArchived() || core?.data == null || core.isRekt()) return;
        bool nomad = IsNomadRealm(core);
        foreach (Kingdom neighbour in empire.GetKingdomNeighbours())
        {
            Kingdom realm = neighbour?.IsInEmpire() == true ? neighbour.GetEmpire().CoreKingdom : neighbour;
            if (realm?.data == null || realm.isRekt() || realm.wild || realm == core) continue;
            (long, long) pair = core.id < realm.id ? (core.id, realm.id) : (realm.id, core.id);
            if (!settled.Add(pair)) continue;
            bool frontier = nomad != IsNomadRealm(realm);
            // 谁先被扫到都一样：总由定居的那一方拿主意
            Empire court = nomad ? realm.GetEmpire() : empire;
            Kingdom khan = nomad ? core : realm;
            if (frontier && court?.CoreKingdom != null)
            {
                // 中原按边警拿主意：和亲、互市、出塞、扶一部打一部；不归它管的才照旧掷和亲(见 SteppeContest.Respond)
                if (!SteppeContest.Respond(court, khan)) TryHeqin(court, khan);
            }
            Market(core, realm, frontier);
        }
    }

    // 和亲：本国定居、对方游牧
    private static void TryHeqin(Empire empire, Kingdom khan)
    {
        Kingdom core = empire.CoreKingdom;
        // 世界法则「禁止AI和亲」：整件和亲(连同岁币、停战)都不办
        if (DiplomacyLaws.MarriageBlocked) return;
        if (!RegimeManager.IsMonarchy(core.GetRegime()?.type) || khan.HasGivenAlliance() || empire.given_Kingdoms.Contains(khan) ||
            RepublicSystem.IsRepublic(empire) || UnityEngine.Random.value >= HeqinChance) return;
        bool raided = RaidedWithin(core, HeqinRaidYears);
        if (!raided && WarSituation.Power(khan) < WarSituation.Power(empire) * HeqinPowerShare) return;
        MakeHeqin(empire, khan);
    }

    public static void MakeHeqin(Empire empire, Kingdom khan)
    {
        Kingdom core = empire.CoreKingdom;
        PersonView bride = RoyalMarriageSystem.ArrangeHeqin(core, khan);
        khan.JoinGivenAlliance(empire);
        khan.EndWarWith(core);
        string text = bride.Exists
            ? string.Format(LM.Get("frontier_heqin_history"), empire.GetEmpireName(), bride.Name, khan.GetKingdomName())
            : string.Format(LM.Get("frontier_heqin_plain_history"), empire.GetEmpireName(), khan.GetKingdomName());
        empire.RecordHistory(directContent: text, kingdomId: core.id);
        khan.GetEmpire()?.RecordHistory(directContent: text, kingdomId: khan.id);
        TranslateHelper.LogEventMessage(text, core);
    }

    // 互市、商路：两国相安时各得市易之利
    private static void Market(Kingdom a, Kingdom b, bool frontier)
    {
        bool caravanA = HasCaravan(a), caravanB = HasCaravan(b);
        bool foreign = !CultureService.SameKin(CultureService.GetRealmCulture(a), CultureService.GetRealmCulture(b));
        if (!frontier && !(foreign && (caravanA || caravanB))) return;
        // 买和开的互市(见 NomadRaidSystem)：期内遭劫过也照常通市
        if (a.isInWarWith(b) || (RaidedWithin(a, MarketRaidYears) || RaidedWithin(b, MarketRaidYears)) &&
            !NomadRaidSystem.MarketTreaty(a, b)) return;
        if (ConnectivitySystem.Ready)
        {
            float reach = Math.Max(ConnectivitySystem.Strength(a, b, ConnectivityMode.People),
                ConnectivitySystem.Strength(b, a, ConnectivityMode.People));
            if (reach >= 0f && reach < ConnectivitySystem.Config.frontier_market_min) return;
        }
        int amount = Mathf.Min(Population(a), Population(b)) / 10;
        if (amount <= 0) return;
        Pay(a, caravanA ? Mathf.RoundToInt(amount * CaravanBonus) : amount);
        Pay(b, caravanB ? Mathf.RoundToInt(amount * CaravanBonus) : amount);
        // 游牧一方记下互市(断了两年算互市断绝，见 NomadRaidSystem 草原压力)
        if (!frontier) return;
        NomadRaidSystem.NoteMarket(a, b);
        // 互市的边城胡汉杂居
        SteppeContest.Mingle(a, b);
    }

    private static void Pay(Kingdom kingdom, int amount)
    {
        if (amount > 0 && TreasurySystem.Enabled(kingdom)) kingdom.AddMoney(amount, TreasuryCategory.PublicTrade);
    }

    private static bool HasCaravan(Kingdom kingdom) =>
        InstitutionSystem.HasFeature(CultureService.GetInstitutionCulture(kingdom), CaravanFeature);

    private static int Population(Kingdom kingdom) =>
        CityPopulationSystem.AbstractPopulationEnabled ? CityPopulationSystem.Households(kingdom) : kingdom.units?.Count ?? 0;

    private static bool RaidedWithin(Kingdom kingdom, int years)
    {
        double at = kingdom.GetOrCreate().raided_at;
        return at >= 0d && Date.getYearsSince(at) < years;
    }

    // 降部戍边：游牧政权要向施行了羁縻的帝国称臣时，改为整部内附为羁縻州；返回是否内附了
    public static bool SettleSurrenderedTribe(Kingdom lord, Kingdom tribe)
    {
        Empire empire = lord?.GetEmpire();
        if (empire?.CoreKingdom == null || tribe?.data == null || tribe.isRekt() || tribe.IsEmpire() || tribe.IsInEmpire() ||
            !IsNomadRealm(tribe) || IsNomadRealm(empire.CoreKingdom) || !JimiSystem.Enacted(empire)) return false;
        if (tribe.HasTakenAlliance()) tribe.RemoveTakenAlliance();
        empire.join(tribe, true, true);
        if (tribe.GetEmpire() != empire) return false;
        EmpireCraft.Scripts.AI.KingdomAI.EmpireCraftKingdomBehCheckKingdomType.SyncKingdomStatus(tribe);
        string text = string.Format(LM.Get("frontier_tribe_settled_history"), tribe.GetKingdomName(), empire.GetEmpireName());
        empire.RecordHistory(directContent: text, kingdomId: tribe.id);
        TranslateHelper.LogEventMessage(text, lord);
        return true;
    }
}
