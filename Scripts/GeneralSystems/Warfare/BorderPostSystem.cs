using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 边镇(群友 2026-12-22 "现在应该完善边军的设定了"，用户选"草原压力高时提前往北边增兵；边镇军常驻不轮调，靠屯田省军饷，
// 久驻的将领会坐大")。数值在根目录 BorderPostRules.json。
//   · 草原警报：邻近的草原离起兵多近(见 NomadRaidSystem.Menace)。警报一响，那一边的边患加重(见 FrontSystem.BorderThreat)，
//     平时多征兵(见 CorpsSystem.Mobilize)，中央往成员国最吃紧的边城增兵(见 FrontSystem.Reinforce)；
//   · 立镇：在边患重的边城各定一支军常驻，记在军上(border_city_id)。大营怎么排都不挪它(见 FrontSystem.Stations)，
//     军数压下来也先并别的军(见 CorpsSystem.AutoMerge)；边患平了、城丢了才撤。打着仗只动闲着的军、只防草原——
//     寒冬里年年有劫掠，等太平再立就永远立不起来(2026-12-22 核心实测：唐十三年里只立得起零座)；跟别国打仗而草原还吃紧的，边镇的军不抽走(见 Stays)；
//   · 军号：立镇就给这支军一个号(用户 2026-12-23 "也不存在什么镇北军之类的边军机制"——立了镇名字还是"某某第几军"，看不出来)：
//     华夏一线按镇城在都城哪一方叫镇北军、安北军、靖北军、宁北军；别的文化用镇城的名字。撤镇改回原番号；
//   · 屯田：在镇年久，军饷、口粮逐年自给(见 PayFactor、RationFactor)；
//   · 坐大：统领久镇一方，跋扈逐年涨，君上压得住就涨不起来。跋扈的截下屯田所出，再深就不奉调；朝廷要调离，
//     肯听的走，不肯的据镇起兵；跋扈到顶、朝廷兵少，自己也会反。
// 只管定居的古代国家：草原、部落、起义军、近代国家没有边镇。立镇要制度树里有边镇之制(用户 2026-12-22 "可以考虑用制度树来解锁")；
// 国内叛乱坐大时从镇里分出几成人马入援，本镇留大头(见 SuppressionSystem.CallPosts)。
public static class BorderPostSystem
{
    private const string Tag = "[EmpireCraft][边镇]";
    private const double MenaceSeconds = 30d;
    private static readonly Dictionary<long, (double at, float value)> Menaces = new();
    private static readonly Dictionary<long, (double at, long city, float alarm)> AlarmPosts = new();
    private static readonly YearlySlices Yearly = new("年度扫描·边镇·分帧");
    private static double _lastScan = -1d;

    private static BorderPostRules Rules => BorderPostRules.Config;

    public static void Reset()
    {
        Menaces.Clear();
        AlarmPosts.Clear();
        _lastScan = -1d;
    }

    #region 读

    public static bool Posted(CorpsData corps) => corps != null && corps.border_city_id >= 0;

    // 镇着哪座城；不是边镇的军、城没了为空
    public static City PostOf(CorpsData corps) =>
        Posted(corps) && World.world?.cities?.get(corps.border_city_id) is City city && city.data != null && !city.isRekt() ? city : null;

    // 边镇的军号；不是边镇、还没定号为空
    public static string ArmyName(CorpsData corps) =>
        !Posted(corps) || string.IsNullOrEmpty(corps.border_name) ? null : string.Format(LM.Get(corps.border_name), PostOf(corps)?.GetCityName() ?? "");

    // 镇城在都城哪一方，同一方已经用掉的号往下排；四个号都用了、不是华夏一线的用镇城的名字
    private static void NameArmy(Kingdom kingdom, CorpsData corps, City post, List<CorpsData> all)
    {
        corps.border_name = "border_army_generic";
        if (!RealmNamingSystem.IsHuaxia(kingdom)) return;
        // 帝国的成员国从朝廷的都城看方位
        TileZone seat = (FrontSystem.Realm(kingdom) ?? kingdom).capital?.getTile()?.zone, at = post?.getTile()?.zone;
        if (seat == null || at == null) return;
        string side = BorderPostRules.Side(at.x - seat.x, at.y - seat.y);
        for (int i = 0; i < 4; i++)
        {
            string key = $"border_army_{side}_{i}";
            if (all.Any(other => other != corps && Posted(other) && other.border_name == key)) continue;
            corps.border_name = key;
            return;
        }
    }

    // 在镇几年
    public static float YearsAt(CorpsData corps) =>
        !Posted(corps) || corps.border_since < 0d || World.world == null ? 0f
            : Mathf.Max(0f, (float)(World.world.getCurWorldTime() - corps.border_since) / WorldPace.YearSeconds);

    // 人在镇上(没在打仗、没在路上)，屯田才有所出
    private static bool AtPost(CorpsData corps) =>
        corps.task == "reserve" && CorpsSystem.Zone(corps)?.city is City city && city.data != null && city.data.id == corps.border_city_id;

    // 屯田：军饷、口粮各要几成(见 FormationSystem.UpkeepFactor、LogisticsSystem.Feed)
    public static float PayFactor(CorpsData corps) => Posted(corps) && AtPost(corps) ? Rules.Pay(YearsAt(corps), corps.border_clout) : 1f;
    public static float RationFactor(CorpsData corps) => Posted(corps) && AtPost(corps) ? Rules.Ration(YearsAt(corps)) : 1f;

    // 统领跋扈，不奉调
    public static bool Refuses(CorpsData corps) => Posted(corps) && Rules.Refuses(corps.border_clout);

    // 界面上的一行：驻了几年、眼下省几成饷、统领跋扈多少
    public static string Line(CorpsData corps) => string.Format(LM.Get("corps_tip_border_format"), Mathf.FloorToInt(YearsAt(corps)),
        Mathf.RoundToInt((1f - PayFactor(corps)) * 100f), Mathf.RoundToInt(corps.border_clout));

    // 草原警报：这一国(连同它的汗国)离南下多近(0~1)
    private static float MenaceOf(Kingdom other)
    {
        double now = World.world.getCurWorldTime();
        if (Menaces.TryGetValue(other.id, out var cached) && now >= cached.at && now - cached.at < MenaceSeconds) return cached.value;
        float value = NomadRaidSystem.Menace(other);
        if (Menaces.Count > 4096) Menaces.Clear();
        Menaces[other.id] = (now, value);
        return value;
    }

    // 边患添多少(见 FrontSystem.BorderThreat)：草原各部之间不算
    public static float AlarmThreat(Kingdom kingdom, Kingdom other) =>
        MenaceOf(other) is var menace && menace > 0f && !NomadRaidSystem.IsNomad(kingdom) ? Rules.steppe_threat * menace : 0f;

    // 这座城挨着的草原里警报最响的
    private static float CityAlarm(Kingdom kingdom, City city)
    {
        float worst = 0f;
        if (city?.neighbours_cities == null) return worst;
        foreach (City next in city.neighbours_cities)
        {
            Kingdom other = next?.kingdom;
            if (next?.data == null || next.isRekt() || other?.data == null || other == kingdom || other.wild || FrontSystem.Friendly(kingdom, other)) continue;
            worst = Mathf.Max(worst, MenaceOf(other));
        }
        return worst;
    }

    // 平时多征几成兵源(见 CorpsSystem.Mobilize)
    public static float AlarmPool(Kingdom kingdom)
    {
        if (kingdom?.cities == null || !Applies(kingdom)) return 0f;
        float worst = 0f;
        foreach (City city in kingdom.cities) worst = Mathf.Max(worst, CityAlarm(kingdom, city));
        return Rules.alarm_pool * worst;
    }

    // 帝国里草原警报最响的边城(中央往那里增兵，见 FrontSystem.Reinforce)：听调遣的成员国与核心一起比，
    // 最响的就在核心自己边上的给空(自家的军已照边患驻过去)
    public static City AlarmPost(Empire empire, out float alarm)
    {
        alarm = 0f;
        Kingdom core = empire?.CoreKingdom;
        if (core?.data == null || !Applies(core)) return null;
        double now = World.world.getCurWorldTime();
        if (!AlarmPosts.TryGetValue(core.id, out var cached) || now < cached.at || now - cached.at >= MenaceSeconds)
        {
            City best = null;
            float worst = 0f;
            foreach (Kingdom member in empire.kingdoms_list)
            {
                if (member?.data == null || member.isRekt() || member.cities == null ||
                    member != core && !GamePatches.EmpirePeacePatch.Obeys(empire, member)) continue;
                foreach (City city in member.cities)
                {
                    if (city?.data == null || city.isRekt()) continue;
                    float value = CityAlarm(member, city);
                    if (value <= worst) continue;
                    worst = value;
                    best = city;
                }
            }
            if (AlarmPosts.Count > 1024) AlarmPosts.Clear();
            AlarmPosts[core.id] = cached = (now, best?.data.id ?? -1L, worst);
        }
        if (cached.city < 0L || World.world.cities.get(cached.city) is not City post || post.data == null || post.isRekt() ||
            post.kingdom == core || post.kingdom?.GetEmpire() != empire) return null;
        alarm = cached.alarm;
        return post;
    }

    // 立镇的国：定居的古代国家
    private static bool Applies(Kingdom kingdom) =>
        kingdom?.data != null && !kingdom.isRekt() && !kingdom.wild && !ModernStability.IsModern(kingdom) && !TribalFissionService.IsTribal(kingdom) &&
        !NomadRaidSystem.IsNomad(kingdom) && !BannerSystem.SelfSupplied(kingdom) && !CorpsSystem.Insurgent(kingdom);

    // 能常驻的军：正规的整军，不在船上、没附编、没奉手令
    private static bool Fit(CorpsData corps) =>
        !corps.militia && !corps.manual && !corps.vanguard && corps.order_id < 0 && corps.parent_id < 0 && corps.attached_to < 0 && !corps.embarked &&
        corps.strength >= 1f && !CorpsDirectOrders.Has(corps);

    // 打着仗，这支边镇的军抽不抽得动(见 FrontSystem.Assign)：镇城、邻城受攻照常上阵；统领跋扈的抽不动；
    // 草原还吃紧的不抽，除非打的就是这家草原，或者国家存亡之际。已经在打的打完再说
    public static bool Stays(Kingdom kingdom, CorpsData corps, Func<City, bool> attacked)
    {
        if (!Posted(corps) || Engaged(corps) || PostOf(corps) is not City post) return false;
        return Quiet(kingdom, post, attacked, out float alarm) && (Refuses(corps) || Guarding(kingdom, alarm));
    }

    // 打着别国，中央也先扣下一两支往最吃紧的边城去(驻过去见 FrontSystem.Reinforce)，不全压上前线。
    // 以前有仗打就全军上阵，警报响满了边上也没有增兵(2026-12-22 核心实测：唐七年里中央军三到十支，一支也没去)
    public static void HoldBack(Kingdom kingdom, List<CorpsData> ready, Func<City, bool> attacked)
    {
        if (kingdom.GetEmpire() is not Empire empire || empire.CoreKingdom != kingdom || AlarmPost(empire, out float alarm) is not City post ||
            post.getTile()?.zone is not TileZone station || !Quiet(kingdom, post, attacked, out _) || !Guarding(kingdom, alarm)) return;
        List<CorpsData> free = FrontSystem.Movable(ready);
        foreach (CorpsData corps in FrontSystem.Nearest(kingdom, free.Where(corps => !Engaged(corps)), station, Rules.Sent(free.Count, alarm)))
            ready.Remove(corps);
    }

    private static bool Engaged(CorpsData corps) => corps.task is "attack" or "defend" || CorpsDirectOrders.Has(corps);

    private static bool Guarding(Kingdom kingdom, float alarm) => alarm >= Rules.hold_from && !WarGoalSystem.FightingForSurvival(kingdom);

    // 这座边城眼下没有战事：本城、邻城没受攻，挨着的草原也没跟本国打起来。alarm = 挨着的草原里最响的警报
    private static bool Quiet(Kingdom kingdom, City post, Func<City, bool> attacked, out float alarm)
    {
        alarm = 0f;
        if (attacked(post)) return false;
        if (post.neighbours_cities != null)
            foreach (City next in post.neighbours_cities)
            {
                Kingdom other = next?.kingdom;
                if (next?.data == null || next.isRekt() || other?.data == null) continue;
                if (other == kingdom || other == post.kingdom)
                {
                    if (attacked(next)) return false;
                    continue;
                }
                float menace = other.wild ? 0f : MenaceOf(other);
                if (menace <= 0f) continue;
                if (FrontSystem.Hostile(kingdom, other)) return false;
                alarm = Mathf.Max(alarm, menace);
            }
        return true;
    }

    #endregion

    #region 每月：立镇、撤镇

    public static void Monthly(Kingdom kingdom)
    {
        if (World.world == null || kingdom?.data == null) return;
        List<CorpsData> all = CorpsSystem.Of(kingdom);
        bool any = false;
        foreach (CorpsData corps in all) any |= Posted(corps);
        if (!any && all.Count < 2) return;
        // 有边镇之制才立(见 SuppressionSystem.Posts，制度树里解锁)
        bool settled = Applies(kingdom);
        if (!settled || !SuppressionSystem.Unlocked(kingdom, SuppressionSystem.Posts))
        {
            foreach (CorpsData corps in all) Lift(kingdom, corps, settled ? "没有边镇之制" : "不再是定居的古代国家");
            return;
        }
        IReadOnlyDictionary<City, float> threats = FrontSystem.StationThreats(kingdom);
        if (threats == null) return;
        BorderPostRules rules = Rules;
        var held = new Dictionary<City, CorpsData>();
        foreach (CorpsData corps in all)
        {
            if (!Posted(corps)) continue;
            City post = PostOf(corps);
            if (post == null || post.kingdom != kingdom || !threats.TryGetValue(post, out float threat)) Lift(kingdom, corps, "城丢了");
            else if (Calmed(corps, threat)) Lift(kingdom, corps, $"边患平了({threat:0.0})");
            else if (corps.strength < 1f) Lift(kingdom, corps, "军打光了");
            else if (held.ContainsKey(post)) Lift(kingdom, corps, "一城两军");
            else
            {
                // 旧档里立着的镇补上军号
                if (string.IsNullOrEmpty(corps.border_name)) NameArmy(kingdom, corps, post, all);
                NoteCommander(corps);
                held[post] = corps;
            }
        }
        // 打着仗：只动闲着的军，只往草原警报响着的边城立；军一时抽去打仗的，镇不撤
        bool war = CorpsSystem.IsAtWar(kingdom);
        List<CorpsData> fit = all.Where(corps => Fit(corps) && (!war || corps.task == "reserve" || Posted(corps))).ToList();
        // 京师留一支禁军
        CorpsData guard = fit.Where(corps => !Posted(corps) && PalaceArmySystem.IsPalace(kingdom, corps)).OrderByDescending(corps => corps.strength).FirstOrDefault();
        if (guard != null) fit.Remove(guard);
        List<City> sites = threats.Where(pair => pair.Value >= rules.post_threat && pair.Key != kingdom.capital && !held.ContainsKey(pair.Key) &&
                                               (!war || CityAlarm(kingdom, pair.Key) >= rules.alarm_from))
            .OrderByDescending(pair => pair.Value).ThenBy(pair => pair.Key.data.id).Select(pair => pair.Key).ToList();
        int quota = rules.Posts(fit.Count + (guard != null ? 1 : 0), held.Count + sites.Count);
        // 军少到留不下一支机动的：边患轻的先撤
        int keeps = rules.Keeps(all.Count(corps => !corps.militia && corps.order_id < 0 && corps.parent_id < 0 && corps.strength >= 1f));
        if (!war)
            foreach (KeyValuePair<City, CorpsData> pair in held.OrderBy(pair => threats[pair.Key]).Take(Math.Max(0, held.Count - keeps)).ToList())
            {
                Lift(kingdom, pair.Value, $"军少，养不住{held.Count}镇");
                held.Remove(pair.Key);
            }
        List<CorpsData> free = fit.Where(corps => !Posted(corps)).ToList();
        foreach (City site in sites)
        {
            if (held.Count >= quota || free.Count == 0) break;
            TileZone zone = site.getTile()?.zone;
            if (zone == null) continue;
            // 就近调：禁军排在各镇之后
            CorpsData pick = free.Where(corps => FrontSystem.Walkable(kingdom, corps, zone))
                .OrderBy(corps => PalaceArmySystem.IsPalace(kingdom, corps)).ThenBy(corps => CorpsSystem.ZoneDistance(CorpsSystem.Zone(corps), zone))
                .ThenBy(corps => corps.id).FirstOrDefault();
            if (pick == null) continue;
            pick.border_city_id = site.data.id;
            pick.border_since = World.world.getCurWorldTime();
            pick.border_calm = -1d;
            pick.refusing = false;
            pick.commander_seen = -1L;
            NoteCommander(pick);
            free.Remove(pick);
            held[site] = pick;
            string former = CorpsSystem.Name(pick);
            NameArmy(kingdom, pick, site, all);
            PersonView general = CorpsSystem.GeneralView(pick);
            string text = general.Alive
                ? string.Format(LM.Get("border_post_raised_history"), kingdom.GetKingdomName(), site.GetCityName(), CorpsSystem.Name(pick), general.Name)
                : string.Format(LM.Get("border_post_raised_vacant_history"), kingdom.GetKingdomName(), site.GetCityName(), CorpsSystem.Name(pick));
            Report(kingdom, text, general);
            LogService.LogInfo($"{Tag} {kingdom.GetKingdomName()} 立镇{site.GetCityName()}：{former}改号{CorpsSystem.Name(pick)} {pick.strength:0}人(边患{threats[site]:0.0})");
        }
    }

    // 边患平了几年没有。一签和约边患当场落到底，立刻就撤的话，下回再来又得从头立镇、从头垦田
    private static bool Calmed(CorpsData corps, float threat)
    {
        double now = World.world.getCurWorldTime();
        if (threat >= Rules.lift_threat) corps.border_calm = -1d;
        else if (corps.border_calm < 0d || corps.border_calm > now) corps.border_calm = now;
        return corps.border_calm >= 0d && now - corps.border_calm >= Rules.lift_years * WorldPace.YearSeconds;
    }

    private static void Lift(Kingdom kingdom, CorpsData corps, string why)
    {
        if (!Posted(corps)) return;
        LogService.LogInfo($"{Tag} {kingdom.GetKingdomName()} 撤镇{PostOf(corps)?.GetCityName()}：{CorpsSystem.Name(corps)}，{why}，驻{YearsAt(corps):0.0}年");
        corps.border_city_id = -1L;
        corps.border_name = null;
        corps.border_since = corps.border_calm = -1d;
    }

    // 换了统领：在镇年数从头算，部曲仍认旧主，跋扈剩几成
    private static void NoteCommander(CorpsData corps)
    {
        long commander = CorpsSystem.GeneralKey(corps);
        if (commander == corps.commander_seen) return;
        if (corps.commander_seen >= 0) corps.border_clout *= Rules.clout_inherit;
        corps.commander_seen = commander;
        corps.commander_since = World.world.getCurWorldTime();
    }

    #endregion

    #region 每年：统领坐大

    public static void TryYearlyScan()
    {
        if (World.world?.kingdoms == null || ModClass.IS_CLEAR || !CorpsSystem.Enabled) return;
        double now = World.world.getCurWorldTime();
        if (_lastScan >= 0d && now >= _lastScan && Date.getYearsSince(_lastScan) < 1) return;
        _lastScan = now;
        Yearly.StartEach(() => World.world.kingdoms.list.ToList(), kingdom =>
        {
            try
            {
                if (kingdom?.data != null && !kingdom.isRekt() && !kingdom.wild) Scan(kingdom);
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"{Tag} 年结出错：{exception}");
            }
        });
    }

    private static void Scan(Kingdom kingdom)
    {
        foreach (CorpsData corps in CorpsSystem.Of(kingdom).ToList())
        {
            if (!Posted(corps))
            {
                if (corps.border_clout > 0f) corps.border_clout = Mathf.Max(0f, corps.border_clout - Rules.clout_fade);
                continue;
            }
            // 起了兵，带走的不止这一支，余下的明年再看
            if (Review(kingdom, corps)) return;
        }
    }

    // 返回是否起了兵
    private static bool Review(Kingdom kingdom, CorpsData corps)
    {
        BorderPostRules rules = Rules;
        NoteCommander(corps);
        PersonView general = CorpsSystem.GeneralView(corps);
        City post = PostOf(corps);
        if (post == null || !general.Alive || general.IsKing) return false;
        Empire empire = kingdom.GetEmpire();
        Kingdom centre = empire?.CoreKingdom ?? kingdom;
        float own = Mathf.Max(0f, corps.strength);
        float all = CommandAreaSystem.Troops(empire != null ? empire.kingdoms_list.Where(member => member?.data != null && !member.isRekt()) : new[] { kingdom });
        float rest = CommandAreaSystem.Troops(new[] { centre }) - (centre == kingdom ? own : 0f);
        float years = corps.commander_since < 0d ? 0f
            : (float)(World.world.getCurWorldTime() - corps.commander_since) / WorldPace.YearSeconds;
        float grip = CommandAreaSystem.Grip(kingdom);
        bool ambitious = CommandAreaSystem.Ambitious(general), busy = Preoccupied(centre);
        corps.border_clout = Mathf.Clamp(corps.border_clout + rules.Growth(years, rules.Farm(YearsAt(corps)), all <= 0f ? 0f : own / all, ambitious,
            kingdom.GetOrCreate().corps_pay_shortfall, grip), 0f, 100f);
        if (rules.MayRebel(corps.border_clout, own, rest, busy) && UnityEngine.Random.value < rules.rebel_chance &&
            Rebel(kingdom, corps, general, post, "border_post_rebel_history")) return true;
        // 外敌当前，朝廷先不动他
        if (busy || UnityEngine.Random.value >= rules.RotateChance(corps.border_clout, grip)) return false;
        if (UnityEngine.Random.value < rules.Resist(corps.border_clout, own, rest, ambitious) &&
            Rebel(kingdom, corps, general, post, "border_post_defy_history")) return true;
        Rotate(kingdom, corps, general, post);
        return false;
    }

    // 朝廷腾不出手：跟别国打着仗。草原来抢的不算——寒冬里年年有，算进去就永远动不了边将
    private static bool Preoccupied(Kingdom centre) =>
        centre.getWars().Any(war => war?.data != null && !war.hasEnded() && war.GetEmpireWarType() != EmpireWarType.劫掠);

    // 调离：卸下兵权，这支军另择统领，不再挑他
    private static void Rotate(Kingdom kingdom, CorpsData corps, PersonView general, City post)
    {
        float clout = corps.border_clout;
        corps.border_dismissed = general.Identity?.id ?? -1L;
        CorpsSystem.LoseGeneral(general);
        corps.border_clout *= Rules.clout_rotated;
        corps.commander_seen = -1L;
        string text = string.Format(LM.Get("border_post_rotated_history"), general.Name, post.GetCityName());
        Report(kingdom, text, general);
        general.Note(text, major: true);
        LogService.LogInfo($"{Tag} {kingdom.GetKingdomName()} {text}(跋扈{clout:0})");
    }

    // 据镇起兵：镇城自成一国，邻城各有机会跟着走，与朝廷开战
    private static bool Rebel(Kingdom kingdom, CorpsData corps, PersonView general, City post, string key)
    {
        if (post.kingdom != kingdom || post == kingdom.capital || SecessionGate.Forbids("边将起兵", general.Name) ||
            !RebellionSystem.CanAttempt(kingdom)) return false;
        BorderPostRules rules = Rules;
        float clout = corps.border_clout, follow = rules.Follow(clout);
        List<City> others = (post.neighbours_cities ?? Enumerable.Empty<City>())
            .Where(city => city?.data != null && !city.isRekt() && city.kingdom == kingdom && city != kingdom.capital)
            .OrderBy(city => city.data.id).Where(_ => UnityEngine.Random.value < follow).Take(rules.follow_most).ToList();
        int men = Mathf.RoundToInt(corps.strength);
        Kingdom rebel = ThroneSuspicion.Secede(general, corps, post, kingdom, others);
        if (rebel == null) return false;
        // 他自己成了一国之君
        corps.border_clout = 0f;
        string text = string.Format(LM.Get(key), general.Name, post.GetCityName(), others.Count + 1, men);
        Report(kingdom, text, rebel.RulerPerson() is { Exists: true } king ? king : general);
        TranslateHelper.LogEventMessage(text, rebel);
        general.Note(text, major: true);
        LogService.LogInfo($"{Tag} 起兵：{kingdom.GetKingdomName()} {text}(跋扈{clout:0})");
        return true;
    }

    private static void Report(Kingdom kingdom, string text, PersonView person)
    {
        if (kingdom.GetEmpire() is Empire empire && !empire.isRekt()) EventRecorder.Record(empire, text, person, kingdom);
        else EventRecorder.Record(kingdom, text, person);
    }

    #endregion
}
