using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 正规军(用户 2027-01-02 "正规常备军因为独立训练帝国的钱单独养他们所以与其他军队不是一个量级的""临时征召的和正规军队不是一回事")：
//   · 哪些军算：制度上有了常备军(army_standing：募兵制、新军、马穆鲁克、怯薛、军事革命……)的中央军，近代国家连同军区；
//     府兵、征召军、乡勇这些守本地的不算，镇军、诸侯军算一般军队。骑士团、佣兵自己养，练得比一般军队好，到不了正规军；
//   · 员额固定：战时多征的兵不塞进正规军，另编征召营(见 CorpsSystem.Levies)，仗打完回乡；正规军自己只补缺额，新兵会冲淡操练；
//   · 操练跟着军队走：整支投敌、被收编、随将自立，只要新主发得起饷，仍是那支精兵；
//   · 欠饷：钱先紧着正规军发；还是欠了，怨气攒过线就兵变——有野心、出得起犒赏的势力(敌国、邻国、不听调的军阀)先来争取；
//     没人要就推主将据城自立；都不成就地哗变，抢库、抢城，多半整支出走成流军(见 StrayArmies)。一国一月至多一起。
// 数在 RegularArmyRules.json。只在主线程
public static class RegularArmy
{
    public static RegularArmyRules Rules => RegularArmyRules.Config;
    public const string LevyFormation = "war_levy";
    private const string Tag = "[EmpireCraft][正规军]";

    #region 身份

    // 这种军镇上的中央(近代连同军区)的军，本国养不养得成正规军
    private static bool Sustained(Kingdom kingdom, string formation, CityPopulationSystem.ArmyPost post)
    {
        if (!Rules.enabled || kingdom?.data == null || post == CityPopulationSystem.ArmyPost.Prefecture || !FormationSystem.LineFormation(formation)) return false;
        CityPopulationSystem.ArmyDoctrine doctrine = CityPopulationSystem.DoctrineOf(kingdom);
        bool member = kingdom.IsInEmpire() && !kingdom.IsEmpire();
        return doctrine.CentralStanding && (!member || doctrine.DistrictStanding);
    }

    private static bool Sustained(Kingdom kingdom, CorpsData corps) =>
        !corps.militia && !corps.levied && corps.order_id < 0 && Sustained(kingdom, corps.formation, (CityPopulationSystem.ArmyPost)corps.post);

    // 这座军镇编的是不是正规军(战时多征的另编征召营)
    public static bool Seat(Kingdom kingdom, City city)
    {
        if (!Rules.enabled || city == null) return false;
        var post = CityPopulationSystem.PostOf(city, CityPopulationSystem.DoctrineOf(kingdom));
        return post is CityPopulationSystem.ArmyPost.Central or CityPopulationSystem.ArmyPost.District &&
               Sustained(kingdom, FormationSystem.Resolve(kingdom, new CorpsData { post = (int)post }), post);
    }

    public static RegularArmyRules.Grade GradeOf(CorpsData corps) =>
        corps == null || corps.militia || corps.levied ? RegularArmyRules.Grade.Levy
        : corps.order_id >= 0 ? RegularArmyRules.Grade.Hired
        : corps.regular ? RegularArmyRules.Grade.Regular
        : FormationSystem.LineFormation(corps.formation) ? RegularArmyRules.Grade.Line : RegularArmyRules.Grade.Levy;

    public static bool Is(CorpsData corps) => Rules.enabled && corps?.regular == true;

    public static float Drill(CorpsData corps) => corps == null ? 0f : corps.drill >= 0f ? corps.drill : Rules.Cap(GradeOf(corps)) * (corps.regular ? 0.6f : 1f);

    public static float CombatFactor(CorpsData corps) => Rules.Power(Drill(corps));

    public static float OrgLossFactor(CorpsData corps) => Rules.OrgLoss(Drill(corps));

    public static string GradeName(CorpsData corps) => LM.Get("army_grade_" + GradeOf(corps).ToString().ToLowerInvariant());

    // "正规军 · 操练 80/100，战力 ×2.6"
    public static string Line(CorpsData corps) => string.Format(LM.Get("army_drill_format"), GradeName(corps), Mathf.RoundToInt(Drill(corps)),
        CombatFactor(corps).ToString("0.0"));

    // 成军：剧本开局的按练好的算，别的从头练
    public static void Enlist(Kingdom kingdom, CorpsData corps, bool opening)
    {
        corps.regular = Sustained(kingdom, corps);
        corps.quota = corps.regular ? corps.full : 0f;
        corps.drill = corps.regular ? opening ? Rules.drill_open : Rules.drill_new : Rules.Cap(GradeOf(corps));
    }

    // 每回征召前：改了制的升为正规军、旧存档补上操练与员额
    public static void Refresh(Kingdom kingdom, List<CorpsData> list)
    {
        if (!Rules.enabled) return;
        foreach (CorpsData corps in list)
        {
            bool sustained = corps.parent_id < 0 && Sustained(kingdom, corps);
            bool old = corps.drill < 0f;
            if (sustained && !corps.regular)
            {
                corps.regular = true;
                corps.quota = corps.full;
                if (old) corps.drill = Rules.drill_old_save;
            }
            else if (old) corps.drill = corps.regular ? Rules.drill_old_save : Rules.Cap(GradeOf(corps));
            if (corps.regular && !sustained && corps.parent_id < 0 && corps.drill < Rules.disband_drill)
            {
                corps.regular = false;
                corps.grudge = 0f;
            }
        }
    }

    #endregion

    #region 每月

    public static void Monthly(Kingdom kingdom, List<CorpsData> list)
    {
        if (!Rules.enabled || list == null) return;
        bool war = CorpsSystem.IsAtWar(kingdom);
        bool roams = CorpsSystem.Insurgent(kingdom) || SteppeContest.Mounted(kingdom);
        foreach (CorpsData corps in list)
        {
            RegularArmyRules.Grade grade = GradeOf(corps);
            float cap = Rules.Cap(grade);
            // 八旗练到多少随八旗战力(见 BannerSystem)
            if (FormationSystem.BannerSource(corps)) cap = Mathf.Min(cap, FormationSystem.VeteranCap(corps));
            corps.drill = Rules.NextDrill(Drill(corps), cap, war, corps.pay_short, grade != RegularArmyRules.Grade.Regular || corps.parent_id >= 0 || Sustained(kingdom, corps));
            bool away = war && !roams && CorpsSystem.Zone(corps) is { } at && CorpsSystem.Home(corps)?.getTile()?.zone is { } home &&
                        CorpsSystem.ZoneDistance(at, home) > Rules.sick_zones;
            corps.field_months = away ? corps.field_months + 1 : Math.Max(0, corps.field_months - 3);
            corps.grudge = Is(corps) ? Rules.NextGrudge(corps.grudge, corps.pay_short) : 0f;
        }
    }

    // 久在外面打仗思归，压低多少组织度上限
    public static float Homesick(CorpsData corps) => Rules.Homesick(GradeOf(corps), corps.field_months);

    #endregion

    #region 兵变

    private static bool Alive(Kingdom kingdom) => kingdom?.data != null && !kingdom.isRekt() && !kingdom.wild && !kingdom.isNeutral();

    // 月结末尾(军饷之后)：怨气过线的正规军闹事，怨气最大的一支先闹
    public static void Unrest(Kingdom kingdom, int months)
    {
        if (!Rules.enabled || !Alive(kingdom) || CorpsSystem.Insurgent(kingdom)) return;
        List<CorpsData> angry = null;
        foreach (CorpsData corps in CorpsSystem.Of(kingdom))
            if (corps.regular && corps.grudge >= Rules.grudge_line && corps.parent_id < 0 && corps.order_id < 0 && !corps.embarked &&
                corps.pocket_months <= 0 && corps.strength >= Rules.mutiny_men) (angry ??= new List<CorpsData>()).Add(corps);
        if (angry == null) return;
        CorpsData first = angry.OrderByDescending(corps => corps.grudge).ThenByDescending(corps => corps.strength).First();
        if (UnityEngine.Random.value >= Rules.MutinyChance(first.grudge) * Math.Max(1, months)) return;
        try
        {
            bool allowed = !SecessionGate.Forbids("正规军兵变", kingdom.GetKingdomName()) && RebellionSystem.CanAttempt(kingdom);
            if (!(allowed && UnityEngine.Random.value < Rules.court_chance && Courted(kingdom, first)) &&
                !(allowed && UnityEngine.Random.value < Rules.secede_chance && Breaks(kingdom, first)))
                Riot(kingdom, first, allowed && UnityEngine.Random.value < StrayArmies.Rules.roam_chance);
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"{Tag} {kingdom.data.name} 兵变结算失败: {exception}");
        }
        first.grudge = 0f;
        foreach (CorpsData corps in angry) corps.grudge = Mathf.Max(0f, corps.grudge - Rules.calm_after);
    }

    // 谁来争取：同本国交战的、接壤的、同一帝国里不听调的军阀；自己发得起饷，库里拿得出犒赏
    private static Kingdom Suitor(Kingdom kingdom, CorpsData corps, int bounty)
    {
        Kingdom realm = FrontSystem.Realm(kingdom) ?? kingdom;
        Empire empire = kingdom.GetEmpire();
        var near = new HashSet<Kingdom>();
        foreach (City city in kingdom.cities)
            if (city?.neighbours_cities != null)
                foreach (City next in city.neighbours_cities)
                    if (next?.kingdom != null && next.kingdom != kingdom) near.Add(next.kingdom);
        foreach (Kingdom enemy in kingdom.getEnemiesKingdoms()) near.Add(enemy);
        if (empire?.kingdoms_list != null)
            foreach (Kingdom member in empire.kingdoms_list) near.Add(member);
        float total = 0f;
        // 离得太远的招揽不到(隔着大半个世界的敌国)
        TileZone here = CorpsSystem.Zone(corps);
        bool Close(Kingdom other) => here != null && other.cities.Any(city => city?.getTile()?.zone is { } zone && CorpsSystem.ZoneDistance(here, zone) <= Rules.court_zones);
        var suitors = new List<(Kingdom kingdom, float weight)>();
        foreach (Kingdom other in near)
        {
            if (!Alive(other) || other == kingdom || other == realm || other.capital?.data == null || other.capital.isRekt()) continue;
            bool member = empire != null && other.GetEmpire() == empire;
            if (member && GamePatches.EmpirePeacePatch.Obeys(empire, other)) continue;
            if (!CorpsSystem.PaysWell(other) || other.GetMoney() < bounty * 2 || !Close(other)) continue;
            float weight = kingdom.getEnemiesKingdoms().Contains(other) ? Rules.court_foe : member ? Rules.court_warlord : 1f;
            suitors.Add((other, weight));
            total += weight;
        }
        float roll = UnityEngine.Random.value * total;
        foreach ((Kingdom other, float weight) in suitors)
            if ((roll -= weight) <= 0f) return other;
        return suitors.Count > 0 ? suitors[suitors.Count - 1].kingdom : null;
    }

    private static bool Courted(Kingdom kingdom, CorpsData corps)
    {
        int men = Mathf.RoundToInt(corps.strength), bounty = Mathf.CeilToInt(men * Rules.court_bounty);
        if (Suitor(kingdom, corps, bounty) is not { } suitor) return false;
        string name = CorpsSystem.Name(corps);
        PersonView general = CorpsSystem.GeneralView(corps);
        suitor.SubMoney(bounty, TreasuryCategory.Military);
        EnterpriseSystem.ReturnToLocal(suitor.capital, bounty);
        CorpsSystem.Desert(kingdom, corps, suitor);
        Report(kingdom, suitor, string.Format(LM.Get("army_mutiny_courted"), kingdom.GetKingdomName(), name, men, suitor.GetKingdomName()), general);
        return true;
    }

    // 据哪座城：驻着的城；驻在京师的，出据兵员出得最多的那座城
    private static City Base(Kingdom kingdom, CorpsData corps)
    {
        bool Fits(City city) => city?.data != null && !city.isRekt() && city.kingdom == kingdom && city != kingdom.capital;
        if (CorpsSystem.Zone(corps)?.city is { } here && Fits(here)) return here;
        if (CorpsSystem.Home(corps) is { } home && Fits(home)) return home;
        City best = null;
        float most = 0f;
        foreach (IGrouping<long, LegionPopulationContribution> group in corps.population.Where(part => part != null).GroupBy(part => part.city_id))
        {
            float size = group.Sum(part => part.size);
            if (size <= most || World.world.cities.get(group.Key) is not { } city || !Fits(city)) continue;
            best = city;
            most = size;
        }
        return best;
    }

    private static bool Breaks(Kingdom kingdom, CorpsData corps)
    {
        if (Base(kingdom, corps) is not { } seat) return false;
        string name = CorpsSystem.Name(corps);
        int men = Mathf.RoundToInt(corps.strength);
        // 主将为首；没有主将、或主将立不了国，军中另推一人
        PersonView leader = CorpsSystem.GeneralView(corps);
        if (!leader.Alive || KingdomRulers.IsRuler(leader)) leader = RoleRecruit.Rebel(seat);
        if (!leader.Exists) return false;
        RebellionCauseData cause = RebellionSystem.Capture(kingdom, seat, "rebellion_reason_mutiny", LM.Get("army_mutiny_cause"));
        string seatName = seat.GetCityName();
        Kingdom rebel = ThroneSuspicion.Secede(leader, corps, seat, kingdom);
        if (rebel == null) return false;
        War war = rebel.getWars().FirstOrDefault(item => item?.data != null && !item.hasEnded() && item.getMainAttacker() == rebel);
        RebellionSystem.Record(rebel, war, cause);
        PersonView head = rebel.RulerPerson() is { Exists: true } king ? king : leader;
        Report(kingdom, rebel, string.Format(LM.Get("army_mutiny_secede"), name, head.Name, seatName, men), head);
        return true;
    }

    // 抢库、抢城；roam 整支离营，带着抢来的钱成了没有地盘的流军(见 StrayArmies)，
    // 不然逃散一部分，抢到的钱落在兵手里，还在这座城的民间
    private static void Riot(Kingdom kingdom, CorpsData corps, bool roam)
    {
        City city = CorpsSystem.Zone(corps)?.city;
        if (city?.data == null || city.isRekt() || city.kingdom != kingdom) city = CorpsSystem.Home(corps) ?? kingdom.capital;
        if (city?.data == null) return;
        int loot = Mathf.Max(0, Mathf.FloorToInt(kingdom.GetMoney() * Rules.loot_treasury));
        if (loot > 0)
        {
            kingdom.SubMoney(loot, TreasuryCategory.Military);
        }
        TroopConduct.Rout(city, Rules.loot_abuse);
        string name = CorpsSystem.Name(corps);
        PersonView general = CorpsSystem.GeneralView(corps);
        if (roam && StrayArmies.Leave(kingdom, corps, true, loot) is { } army)
        {
            Report(kingdom, null, string.Format(LM.Get("army_mutiny_roam"), name, city.GetCityName(), Mathf.RoundToInt(army.corps.strength)), general);
            return;
        }
        if (loot > 0) EnterpriseSystem.ReturnToLocal(city, loot);
        int gone = Mathf.RoundToInt(corps.strength * Rules.loot_desert);
        CorpsSystem.Scatter(kingdom, corps, gone);
        Report(kingdom, null, string.Format(LM.Get("army_mutiny_riot"), name, city.GetCityName(), gone), general);
    }

    private static void Report(Kingdom kingdom, Kingdom other, string text, PersonView person)
    {
        Empire empire = kingdom.GetEmpire();
        if (empire != null && !empire.isRekt()) EventRecorder.Record(empire, text, person, kingdom);
        else EventRecorder.Record(kingdom, text, person);
        FrontSystem.Log(kingdom, text);
        if (other != null) FrontSystem.Log(other, text);
        TranslateHelper.LogEventMessage(text, kingdom);
        LogService.LogInfo($"{Tag} {kingdom.GetKingdomName()} {text}");
    }

    #endregion
}
