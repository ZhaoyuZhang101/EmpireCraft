using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 入主中原(用户 2027-01-01 "重点是入主中原""和与中原的互动"；雄主从哪来见 Confederate，打谁、何时打见 NomadSouth、NomadCampaign)：
//   · 比兵：能上马的对挨打那国的守军、肯来救的兵，不比以人口为主的国力(试跑里回纥 127 对唐 4014，永远够不上)；
//   · 野战：雄主的骑兵打定居之国战力加成，对方越乱加得越多；
//   · 开关迎降：对方有隙，挨着的边城每月有机会不战而降；
//   · 请和：对方吃了亏就割地纳币请和。对方越乱雄主越不许，一场仗只回绝一次；
//   · 入主以后怎么待中原：每十年拿一回主意，安抚(减赋开科)或强压(圈地分给部众)，动两边的正统与城里的稳定。
public static partial class SteppeContest
{
    private const int Soothe = 1, Press = 2;
    private const int AimOccupy = 1, AimSubmit = 2;

    // 打 target 要对付多少兵：它自己的，连同民壮
    public static float Defenders(Kingdom target) =>
        !Alive(target) ? 1f : UnityEngine.Mathf.Max(1f, Rules.Border(Troops(target), CityPopulationSystem.KingdomLevyBackground(target), 0f));

    // 攻方这支军占不占南下骑兵的便宜(见 FrontSystem)：只给骑兵军，步兵、火炮、民壮、战车坦克都不算；守城的不问这里
    public static float RiderEdge(CorpsData corps, Kingdom side, Kingdom foe) =>
        corps != null && !corps.militia && CorpsArmSystem.Of(corps) == CorpsArmSystem.Arm.Cavalry ? RiderEdge(side, foe) : 1f;

    // 游牧扩张打下 kingdom 的城是占是收：挨打的那国照开战时定下的，来援的、旧档没记的看眼下
    public static bool Occupies(War war, Kingdom kingdom)
    {
        int aim = war?.data == null ? 0 : war.GetOrCreate().steppe_aim;
        return aim != 0 && Alive(war.main_defender) && Core(kingdom) == Core(war.main_defender) ? aim == AimOccupy : NomadSouth.Ripe(kingdom);
    }

    // 治下(连同成员国)有没有定居文化的城；征服别的游牧不算占着定居之地
    public static bool HoldsSettled(Empire empire) => empire?.kingdoms_list != null && empire.kingdoms_list.Where(Alive).Any(kingdom => kingdom.cities.Any(city =>
    {
        string culture = city?.data == null || city.isRekt() ? "" : CultureService.GetMainCulture(city, initialize: false);
        return CultureService.IsValidCulture(culture) && !CompositeEmpireService.IsNomadicCulture(culture);
    }));

    // 雄主领着的骑兵打定居之国能多出几成
    public static float RiderEdge(Kingdom side, Kingdom foe)
    {
        Kingdom khan = Alive(side) ? Core(side) : null;
        if (khan == null || !Alive(foe) || !NomadRaidSystem.IsNomad(khan) || NomadRaidSystem.IsNomad(Core(foe)) ||
            CompositeEmpireService.FixedCourt(khan) || !RulerTraitSystem.FounderReigns(khan)) return 1f;
        return Rules.RiderEdge(NomadSouth.GapOf(foe));
    }

    // 雄主(不是定居立朝的)麾下的游牧各部
    private static bool HeroRealm(Kingdom kingdom)
    {
        if (!Alive(kingdom) || !FrontierRelations.IsNomadRealm(kingdom)) return false;
        Kingdom khan = Core(kingdom);
        return Alive(khan) && NomadRaidSystem.IsNomad(khan) && !CompositeEmpireService.FixedCourt(khan) && RulerTraitSystem.FounderReigns(khan);
    }

    // 雄主正在南下(连同集结)：因粮于敌，掳获当饷；这期间不另去收草原小部，免得大军被牵走(见 WarMuster)
    public static bool SouthBound(Kingdom kingdom) => HeroRealm(kingdom) && (GatheringSouth(Core(kingdom)) || Core(kingdom).getWars().Any(war =>
        war?.data != null && !war.hasEnded() && war.GetEmpireWarType() == EmpireWarType.游牧扩张 && war.isAttacker(Core(kingdom)) &&
        Alive(war.main_defender) && !NomadRaidSystem.IsNomad(Core(war.main_defender))));

    private static bool GatheringSouth(Kingdom khan)
    {
        KingdomExtension.KingdomExtraData data = khan.GetOrCreate();
        if (data.muster_target_id < 0 || data.muster_war_type != (int)EmpireWarType.游牧扩张) return false;
        Kingdom target = World.world.kingdoms.get(data.muster_target_id);
        return Alive(target) && !NomadRaidSystem.IsNomad(Core(target));
    }

    #region 开关迎降、请和

    // 每月看雄主南下的各场仗
    private static void Southward()
    {
        foreach (War war in World.world.wars.list.ToList())
        {
            if (war?.data == null || war.hasEnded() || war.GetEmpireWarType() != EmpireWarType.游牧扩张) continue;
            Kingdom khan = war.main_attacker, foe = war.main_defender;
            if (!Alive(khan) || !Alive(foe) || NomadRaidSystem.IsNomad(Core(foe)) || !RulerTraitSystem.FounderReigns(Core(khan))) continue;
            float gap = NomadSouth.GapOf(foe);
            if (Sue(war, Core(khan), foe, gap) || Withdraw(war, khan, foe)) continue;
            OpenGates(war, khan, gap);
        }
    }

    // 挨着来犯一方的边城(都城不降)，守军最少的在先
    // 只在挨打那国自己(连同它的帝国)的城里挑，来援的盟友不算
    private static City Frontier(War war, Kingdom khan) =>
        war.getDefenders().Where(kingdom => Alive(kingdom) && Core(kingdom) == Core(war.main_defender)).SelectMany(kingdom => kingdom.cities)
            .Where(city => city?.data != null && !city.isRekt() && !city.isCapitalCity() && !WarGoalSystem.Pledged(city) && city.neighbours_cities != null &&
                           city.neighbours_cities.Any(next => next?.kingdom != null && (next.kingdom == khan || next.kingdom.IsInSameEmpire(khan))))
            .OrderBy(Garrison).FirstOrDefault();

    private static float Garrison(City city) => !CorpsSystem.Enabled ? city.countWarriors()
        : CorpsSystem.Of(city.kingdom).Where(corps => corps.strength > 0f && CorpsSystem.Zone(corps)?.city == city).Sum(corps => corps.strength);

    private static void OpenGates(War war, Kingdom khan, float gap)
    {
        float chance = Rules.GatesChance(gap);
        if (chance <= 0f || UnityEngine.Random.value >= chance) return;
        City city = Frontier(war, khan);
        // 有大军守着的不降
        if (city == null || Garrison(city) >= Riders(Core(khan)) * Rules.gates_garrison) return;
        Kingdom before = city.kingdom;
        // 真易了主才写史；轮到时仗打完了、城已被别家拿走、成了都城的作罢
        WarGoalSystem.PledgeCession(city, khan, war, () =>
        {
            Chronicle(string.Format(LM.Get("steppe_gates_history"), Name(before), city.GetCityName(), Name(khan)), before, khan);
            LogService.LogInfo($"{LogTag} 开关迎降：{before.GetKingdomName()}的{city.GetCityName()}降{khan.GetKingdomName()}(有隙{gap:0.00})");
        });
    }

    // 打了几年没占到便宜就撤，不让一座打不下的小城占着雄主的手脚
    private static bool Withdraw(War war, Kingdom khan, Kingdom foe)
    {
        // 对方仍衰、骑兵仍压得过：再打几年
        bool ahead = NomadSouth.GapOf(foe) >= SteppeSouthRules.Config.campaign_gap && NomadSouth.Overwhelms(khan.GetEmpire(), Core(foe));
        if (Date.getYearsSince(war.data.created_time) < Rules.WithdrawYears(ahead)) return false;
        (int gained, int lost) = WarGoalSystem.Gains(war);
        if (gained > lost) return false;
        World.world.wars.endWar(war, WarWinner.Nobody);
        Chronicle(string.Format(LM.Get("steppe_withdraw_history"), Name(khan), Name(foe)), Core(khan), foe);
        LogService.LogInfo($"{LogTag} 撤兵：{Name(khan)} 攻 {Name(foe)} 不下");
        return true;
    }

    // 吃了亏的一方请和；返回这场仗是不是就此了结
    private static bool Sue(War war, Kingdom khan, Kingdom foe, float gap)
    {
        WarExtension.WarExtraData record = war.GetOrCreate();
        if (record.steppe_sue_refused || DiplomacyLaws.PactBlocked ||
            Date.getMonthsSince(war.data.created_time) < Rules.sue_months || UnityEngine.Random.value >= Rules.sue_chance) return false;
        (int gained, int lost) = WarGoalSystem.Gains(war);
        if (gained <= lost) return false;
        Kingdom payer = Core(foe);
        // 先看拿得出什么：岁币只有帝国付得起，大汗一时只收一家的；许不了岁币的赔款。一样都拿不出就没得请和
        City ceded = Frontier(war, war.main_attacker);
        Empire empire = payer.GetEmpire() is Empire own && own.CoreKingdom == payer && !khan.HasGivenAlliance() &&
                        StateSettlementSystem.DiscretionaryFunds(payer) > 0 ? own : null;
        bool indemnity = empire == null && WarReparationsSystem.CanPay(payer, khan);
        if (empire == null && ceded == null && !indemnity) return false;
        if (UnityEngine.Random.value >= Rules.SueAccept(gap))
        {
            record.steppe_sue_refused = true;
            Chronicle(string.Format(LM.Get("steppe_sue_refused_history"), Name(foe), Name(khan)), payer, khan);
            LogService.LogInfo($"{LogTag} 请和不许：{Name(foe)} 向 {Name(khan)}(有隙{gap:0.00})");
            return false;
        }
        string text = indemnity ? ceded == null ? string.Format(LM.Get("steppe_sue_indemnity_history"), Name(foe), Name(khan))
                : string.Format(LM.Get("steppe_sue_land_indemnity_history"), Name(foe), ceded.GetCityName(), Name(khan))
            : empire == null ? string.Format(LM.Get("steppe_sue_land_history"), Name(foe), ceded.GetCityName(), Name(khan))
            : ceded == null ? string.Format(LM.Get("steppe_sue_pay_history"), Name(foe), Name(khan))
            : string.Format(LM.Get("steppe_sue_cede_history"), Name(foe), ceded.GetCityName(), Name(khan));
        World.world.wars.endWar(war, WarWinner.Attackers);
        if (!war.hasEnded()) return false;
        // 认准原主：轮到交割时已被第三家拿走的不再划
        if (ceded != null) WarGoalSystem.PledgeCession(ceded, war.main_attacker);
        if (indemnity) WarReparationsSystem.Impose(payer, khan);
        if (empire != null) khan.JoinGivenAlliance(empire);
        Chronicle(text, payer, khan);
        LogService.LogInfo($"{LogTag} 请和：{text}(有隙{gap:0.00})");
        return true;
    }

    #endregion

    #region 入主以后

    // 本族与属地还没融完、属地是定居文化的游牧王朝。编旗的另有剃发圈地(见 BannerSystem)，不在此列
    private static bool Governs(Empire empire) =>
        CompositeEmpireService.Unmerged(empire) && !BannerSystem.Practices(empire) &&
        CompositeEmpireService.IsNomadicCulture(CompositeEmpireService.GetRulingCulture(empire)) &&
        !CompositeEmpireService.IsNomadicCulture(CompositeEmpireService.GetInstitutionalCulture(empire));

    // 已在中原立朝的游牧朝廷：雄主不在了，后来的汗照样接着南下，只是比雄主慢(见 TempFac_游牧扩张)
    public static bool Seated(Empire empire) => empire?.data != null && Alive(empire.CoreKingdom) && Governs(empire);

    // 属地之民的城(汉化王朝治下的定居之地)
    public static bool Governed(City city) => city?.kingdom?.GetEmpire() is { } empire &&
        CultureService.SameKin(CultureService.GetMainCulture(city, initialize: false), CompositeEmpireService.GetInstitutionalCulture(empire));

    // 坐稳了中原：上一回拿的主意是安抚，钱给到了一半，属地人心也够。换汗时不那么容易散(见 NomadCycleSystem.OnKhanSucceeded、
    // EmpirePartitionSystem.KhanateSplit)；强压的、没得人心的照旧一散一大片
    public static bool Rooted(Empire empire) =>
        Seated(empire) && Rules.Rooted(empire.data.steppe_govern == Soothe, empire.data.steppe_govern_share, empire.data.central_plains_legitimacy);

    // 坐稳的朝廷换汗，记一笔
    public static void NoteRooted(Empire empire)
    {
        Chronicle(string.Format(LM.Get("steppe_rooted_history"), empire.GetEmpireName(), empire.EmperorPerson.Name), empire.CoreKingdom);
        LogService.LogInfo($"{LogTag} 坐稳：{empire.GetEmpireName()} 换汗，属地正统{empire.data.central_plains_legitimacy}，汉地不散");
    }

    private static void Govern(Empire empire)
    {
        Kingdom core = empire.CoreKingdom;
        if (!Governs(empire) || !core.HasRulerPerson()) return;
        EmpireData data = empire.data;
        if (YearsSince(data.steppe_govern_at) < Rules.govern_years)
        {
            // 安抚的钱没给足：减掉的赋税先抵，国库有了余钱接着补
            CreditRelief(empire);
            if (TreasurySystem.Enabled(core)) PayDue(empire, StateSettlementSystem.DiscretionaryFunds(core));
            return;
        }
        float soothe = Rules.SootheWeight(CompositeEmpireService.GetRoute(empire), data.central_plains_legitimacy / 100f);
        float press = Rules.PressWeight(CompositeEmpireService.GetRoute(empire), data.ruling_tradition_legitimacy / 100f,
            core.RulerPerson().HasTrait(RulerQualitySystem.Tyrant));
        // 兼用的朝廷刚入主先收人心，头一回总是安抚(暴君除外)
        bool welcome = data.steppe_govern == 0 && CompositeEmpireService.GetRoute(empire) == CompositeEmpireService.RouteJoint &&
                       !core.RulerPerson().HasTrait(RulerQualitySystem.Tyrant);
        bool gentle = welcome || UnityEngine.Random.value * (soothe + press) < soothe;
        // 安抚要花钱(年入的 govern_price)，付得出几成就得几成；圈来的地折成钱归朝廷。关了国库的照给
        float paid = 1f;
        if (TreasurySystem.Enabled(core))
        {
            int funds = StateSettlementSystem.DiscretionaryFunds(core);
            if (gentle)
            {
                int price = Rules.SoothePrice(StateDebtSystem.AnnualStableIncome(core)), spent = global::System.Math.Min(price, global::System.Math.Max(0, funds));
                paid = Rules.SootheShare(price, spent);
                if (spent > 0) core.SubMoney(spent, TreasuryCategory.Tribute);
            }
            else if ((int)(funds * Rules.govern_cost) is > 0 and int gain) core.AddMoney(gain, TreasuryCategory.Tribute);
        }
        data.steppe_govern = gentle ? Soothe : Press;
        data.steppe_govern_at = World.world.getCurWorldTime();
        data.steppe_govern_share = paid;
        data.steppe_relief = 0f;
        ApplyGovern(empire, 0f, gentle ? paid : -1f);
        // 一文钱都拿不出的，没有减赋可记(补上了再记，见 PayDue)
        if (!gentle) Chronicle(string.Format(LM.Get("steppe_govern_press_history"), empire.GetEmpireName(),
            CompositeEmpireService.GetInstitutionalCulture(empire).GetCultureTranslate()), core);
        else if (paid > 0f) NoteSoothe(empire);
        LogService.LogInfo($"{LogTag} 入主：{empire.GetEmpireName()} {(gentle ? "安抚" : "强压")}中原" +
                           $"(钱给到{paid:P0} 属地正统{data.central_plains_legitimacy} 部族正统{data.ruling_tradition_legitimacy} 分{soothe:0.0}/{press:0.0})");
    }

    private static int Clamp100(int value) => UnityEngine.Mathf.Clamp(value, 0, 100);

    // 属地之城的稳定(见 CityStabilitySystem)
    public static float StabilityShift(City city)
    {
        Empire empire = city?.kingdom?.GetEmpire();
        EmpireData data = empire?.data;
        if (data == null || data.steppe_govern == 0 || YearsSince(data.steppe_govern_at) >= Rules.govern_years || !Governs(empire) ||
            !Governed(city)) return 0f;
        return data.steppe_govern == Soothe ? Rules.govern_calm * data.steppe_govern_share : -Rules.govern_anger;
    }

    // 城市稳定明细里怎么写：开科只说华夏(见 CityStabilitySystem)
    public static string StabilityKey(City city, float shift) => shift <= 0f ? "steppe_govern_anger"
        : CultureDoctrines.IsHuaxia(CompositeEmpireService.GetInstitutionalCulture(city.kingdom.GetEmpire())) ? "steppe_govern_calm" : "steppe_govern_calm_other";

    #endregion
}
