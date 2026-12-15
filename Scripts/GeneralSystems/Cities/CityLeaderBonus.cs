using System;
using System.Collections.Generic;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GamePatches;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;

namespace EmpireCraft.Scripts.GeneralSystems;

// 按城主这个人算的东西(2026-12-02 朝堂人物纯数据化第 7 期第 4 步，见 Docs/virtual-people-phase7-2026-12-01.md「7.4」)：
// 纯净地图下城主是城官职上的纯数据人，原版 City.leader 留空(见 CityLeaders)，原版与模组里按城主实体的才干、特质、宗族、
// 文化宗教算的几样就都落了空。这里按城主这个人(city.LeaderPerson)照原样补上：
//   · 城市忠诚里原版按城主算的几项：才干离心、特质与相性、异族、亚种、同族、通都城(WrapVanillaLoyalty，用户定"各城忠诚大体不变")；
//   · 品行定贪腐(城腐败年变、征税漏损归谁)、城间转运计时、哨塔上限；
//   · 城的文化、宗教随城主(原版城主职业的决策，见 FollowLeader)。
// 这几项里连着君主的(城主与君主的特质相性、君主排外、城主与君主同族)，君主一侧也按人取(7.5，见 KingdomRulerBonus)。
// 有小人的模式、古战接管的城照旧是原版城主实体，原版自己算，这里不重复；纯数据城主为办事落成了实体的，按那个实体算(同原版)
public static class CityLeaderBonus
{
    #region 才干、特质、品行

    // 特质给的某项属性之和：实体的属性由特质、宗族、身份状态、物品合成，纯数据人只有特质这一份(人物表记着)
    public static float TraitStat(PersonView person, string key)
    {
        float total = 0f;
        foreach (string id in person.Traits())
        {
            ActorTrait trait = string.IsNullOrEmpty(id) ? null : AssetManager.traits?.get(id);
            if (trait?.base_stats != null) total += trait.base_stats[key];
        }
        return total;
    }

    // 人的物种：有实体的看实体，没有的看人物表、族谱记的
    public static string SpeciesOf(PersonView person)
    {
        string species = person.Body?.asset?.id ?? person.Record?.species;
        return string.IsNullOrEmpty(species) ? person.Identity?.species : species;
    }

    // 贪腐倾向(同 ActorExtension.CalcCorruptionValue：0.5 − 个人品行，品行按特质)
    public static double CorruptionValue(PersonView person)
    {
        if (person.Body != null) return person.Body.CalcCorruptionValue();
        double value = 0.5d - PerformanceEvents.GetPersonalPerformance(person);
        return value > 0d ? value / 0.5d : 0d;
    }

    // 主官任上一年给城的腐败率加减(同 CorruptionSystem.AnnualOfficeChange：贪的按倾向涨，清的按品行整顿，不在帝国里的回落)
    public static double AnnualOfficeChange(PersonView person, Kingdom kingdom, double corruptibility)
    {
        if (person.Body != null) return CorruptionSystem.AnnualOfficeChange(person.Body, kingdom, corruptibility);
        if (!person.Alive || kingdom == null) return 0d;
        double integrity = Math.Max(0d, PerformanceEvents.GetPersonalPerformance(person) - 0.5d) / 0.5d;
        return CorruptionRules.AnnualOfficeChange(corruptibility, kingdom.IsInEmpire(), integrity);
    }

    #endregion

    #region 转运、哨塔

    // 城间转运的冷却倍率(原版 CityBehSupplyKingdomCities 乘城主的 multiplier_supply_timer：种族底数 1，知足、和平主义减，
    // 多疑、嗜血、弑君者、贪婪加)：城主有实体的照实体；纯数据城主按种族底数加特质；没有城主为 1(同原版)
    public static float SupplyMultiplier(City city)
    {
        PersonView leader = city.LeaderPerson();
        if (!leader.Exists) return 1f;
        if (leader.Body?.stats != null) return leader.Body.stats["multiplier_supply_timer"];
        string species = SpeciesOf(leader);
        ActorAsset asset = string.IsNullOrEmpty(species) ? null : AssetManager.actor_library?.get(species);
        float baseline = asset?.base_stats != null ? asset.base_stats["multiplier_supply_timer"] : 1f;
        return baseline + TraitStat(leader, "multiplier_supply_timer");
    }

    // 哨塔上限另加几座(原版 City.getLimitOfBuildingsType：城有文化时加城主的 bonus_towers，即每十点武略一座)：
    // 原版城主实体由原版加，这里只补纯数据城主
    public static int TowerBonus(City city, BuildOrder order)
    {
        if (!CityLeaders.DataMode(city) || city.leader != null || order == null || !city.hasCulture()) return 0;
        if (order.getBuildingAsset(city)?.type != "type_watch_tower") return 0;
        PersonView leader = city.LeaderPerson();
        if (!leader.Exists) return 0;
        if (leader.Body?.stats != null) return (int)leader.Body.stats["bonus_towers"];
        return Math.Max(0, leader.Stat("warfare")) / 10;
    }

    #endregion

    #region 文化、宗教

    // 人的原版文化、宗教对象：有实体的看实体；没有的看人物表记的(有过实体的人才记着，凭空入谱的没有)
    internal static Culture VanillaCulture(PersonView person)
    {
        if (person.Body != null) return person.Body.culture;
        long id = person.Record?.culture ?? -1L;
        Culture culture = id > 0 ? World.world?.cultures?.get(id) : null;
        return culture?.data != null && !culture.isRekt() ? culture : null;
    }

    internal static Religion VanillaReligion(PersonView person)
    {
        if (person.Body != null) return person.Body.religion;
        long id = person.Record?.religion ?? -1L;
        Religion religion = id > 0 ? World.world?.religions?.get(id) : null;
        return religion?.data != null && !religion.isRekt() ? religion : null;
    }

    // 城主奉的教(迫害异教问罪用)：有实体的看实体；纯数据城主看人物表，没记过的(凭空入谱、就在本城人口里出来的)随本城
    // ——城改宗时城主一并改信(见 BackgroundReligionSystem.Convert)，实体城主也是这样一直跟着城的
    public static Religion ReligionOf(PersonView person, City city)
    {
        if (person.Body != null) return person.Body.religion;
        return VanillaReligion(person) ?? (city != null && city.hasReligion() ? city.religion : null);
    }

    // 改奉某教：有实体的照原版(君主不在这里改)；纯数据人记进人物表
    public static void SetReligion(PersonView person, Religion religion)
    {
        if (religion?.data == null || !person.Alive) return;
        if (person.Body != null)
        {
            if (!person.Body.isKing() && person.Body.religion != religion) person.Body.setReligion(religion);
            return;
        }
        if (person.Record != null) person.Record.religion = religion.id;
    }

    // 改从某文化(城易俗、复俗、文化改革、整体转化时，见 CultureService.ForceCityCulture 等)：那几处只把实体的原版文化改过去，
    // 没有实体的人不在 units 里，人物表记的原版文化(VanillaCulture 读它)还是旧的——纯数据城主就会在下一次年结把城拉回旧文化
    // (FollowLeader)。有实体的由各处自己 setCulture，这里只记没有实体的人
    public static void SetCulture(PersonView person, Culture culture)
    {
        if (culture?.data == null || person.Body != null || !person.Alive) return;
        if (person.Record != null) person.Record.culture = culture.id;
    }

    // 整体转化(RealmCultureSystem.ConvertAll)：没有实体的人记着的原版文化是 from 的，改记 to 的
    public static void ConvertCulture(PersonView person, string from, Culture to)
    {
        if (person.Body != null || !person.Alive) return;
        Culture own = VanillaCulture(person);
        if (own != null && own != to && string.Equals(CulturePatch.GetInjectedCultureName(own), from, StringComparison.Ordinal))
            SetCulture(person, to);
    }

    // 城的文化、宗教随城主(每年，见 BackgroundReligionSystem.YearlyPass)。原版城主职业有三条决策(leader_change_city_culture /
    // _language / _religion，冷却 10 秒)：城主的与城的不同，就把城的改成城主的。纯净地图下城主实体照跑——文化一条主流文化锁定时
    // 不走、同一模组文化的两个原版对象不互改(见 CultureService.AllowLeaderCityCulture)，宗教一条只放无教之城(城的宗教是背景人口
    // 所信，见 ReligionPatch.GuardVanillaReligionDecisions)。纯数据城主没有原版决策，这里照同样的条件补；
    // 语言照人物表记的(有过实体的按实体记，凭空入谱的随入谱时所在的城，见 People.FillOrigin)：城主的与城的不同就改成城主的，同原版决策
    public static void FollowLeader(City city)
    {
        if (!CityLeaders.DataMode(city) || city.leader != null || city.kingdom == null) return;
        PersonView leader = city.LeaderPerson();
        if (!leader.Alive || leader.IsKing) return;
        Culture culture = VanillaCulture(leader);
        if (culture != null && city.culture != culture && AllowsCulture(city, leader, culture))
        {
            // 同原版 City.setCulture(同 CultureService.SyncVanillaCityCulture 的写法)
            city.culture = culture;
            World.world?.cultures?.setDirtyCities();
        }
        Religion religion = VanillaReligion(leader);
        if (religion != null && !city.hasReligion()) city.setReligion(religion);
        Language language = VanillaLanguage(leader);
        if (language != null && city.language != language) city.setLanguage(language);
    }

    // 人的原版语言、亚种对象：有实体的看实体；没有的看人物表记的(对象没了为空)
    internal static Language VanillaLanguage(PersonView person)
    {
        if (person.Body != null) return person.Body.language;
        long id = person.Record?.language ?? -1L;
        Language language = id > 0 ? World.world?.languages?.get(id) : null;
        return language?.data != null && !language.isRekt() ? language : null;
    }

    internal static Subspecies VanillaSubspecies(PersonView person)
    {
        if (person.Body != null) return person.Body.subspecies;
        long id = person.Record?.subspecies ?? -1L;
        Subspecies subspecies = id > 0 ? World.world?.subspecies?.get(id) : null;
        return subspecies?.data != null && !subspecies.isRekt() ? subspecies : null;
    }

    // 同 CultureService.AllowLeaderCityCulture(按人)：主流文化锁定时不改(原版对象拉回官方文化)；城主与城本是同一模组文化的不改
    private static bool AllowsCulture(City city, PersonView leader, Culture culture)
    {
        if (leader.Body != null) return CultureService.AllowLeaderCityCulture(leader.Body);
        if (CultureService.IsCityMainCultureLocked(city))
        {
            CultureService.SyncVanillaCityCulture(city);
            return false;
        }
        string own = CulturePatch.GetInjectedCultureName(culture);
        return !CultureService.IsValidCulture(own) ||
               !string.Equals(own, CulturePatch.GetInjectedCultureName(city.culture), StringComparison.Ordinal);
    }

    #endregion

    #region 城市忠诚

    // 原版城市忠诚(LoyaltyLibrary)里按城主算的几项，纯净地图下城主为纯数据人时按这个人照原版算法补
    // (用户 2026-12-02 定"照原样按人补，各城忠诚大体不变")：库建好后按资产 id 给原版的计算委托包一层，纯净地图(古战接管的城除外)
    // 走按人的算法，其余照原版。按人的算法对原版城主实体(读完档还没转换的旧档)与原版一模一样。
    //   · 心情(mood)不用补：原版的心情库没有注册(AssetManager 里没有 MoodLibrary)，城主的 loyalty_mood 恒为 0，纯数据城主同样 0；
    //   · 核心(独立服务器)里原版这几项都没有，替身层只有"有没有城主"一条(server_leader)，它自己按人认(见 .server/Shim/World/Loyalty.cs)，
    //     这里不再包
    public static void WrapVanillaLoyalty()
    {
#if !EC_SERVER
        Wrap("leader_diplomacy", LeaderDiplomacy);
        Wrap("leader_loyalty", LeaderTraits);
        Wrap("connected_to_capital", ConnectedToCapital);
        Wrap("species", SpeciesLoyalty);
        Wrap("subspecies", SubspeciesLoyalty);
        Wrap("clan", ClanLoyalty);
#endif
    }

#if !EC_SERVER
    private static void Wrap(string id, Func<City, int> byPerson)
    {
        if (AssetManager.loyalty_library?.dict == null ||
            !AssetManager.loyalty_library.dict.TryGetValue(id, out LoyaltyAsset asset) || asset?.calc == null) return;
        LoyaltyDelegateCalc original = asset.calc;
        asset.calc = city => CityLeaders.DataMode(city) ? byPerson(city) : original(city);
    }

    // 一座城一次忠诚计算里各项都要取城主，其中三项还要取都城的城主(全国各城算的都是同一座都城)：各记住上一回取的。
    // 认"还是不是那一回"看四样：同一座城、同一世界时刻、原版城主实体没换、城官职上记的人没换
    // ——后两样是为暂停时换城主(神力、问罪)：世界时刻不走，只看前两样会一直按前任算到取消暂停
    private struct LeaderSlot
    {
        private City _city;
        private double _at;
        private Actor _body;
        private long _holder;
        private PersonView _leader;

        public PersonView Get(City city)
        {
            double now = World.world?.getCurWorldTime() ?? -1d;
            Actor body = city.leader;
            long holder = city.GetOffice()?.actor_id ?? -1L;
            if (!ReferenceEquals(city, _city) || now != _at || !ReferenceEquals(body, _body) || holder != _holder)
            {
                _city = city;
                _at = now;
                _body = body;
                _holder = holder;
                _leader = city.LeaderPerson();
            }
            return _leader;
        }
    }

    private static LeaderSlot _ownSlot, _capitalSlot;

    private static PersonView Leader(City city) => _ownSlot.Get(city);

    private static PersonView CapitalLeader(City capital) => _capitalSlot.Get(capital);

    // 城的物种(原版 City.getSpecies 先看城主)：原版城主实体照原版；纯数据城主看这个人；没有城主照原版(建城的物种)
    private static string CitySpecies(City city, PersonView leader)
    {
        if (city.leader != null || !leader.Exists) return city.getSpecies();
        string species = SpeciesOf(leader);
        return string.IsNullOrEmpty(species) ? city.getSpecies() : species;
    }

    // 城的主亚种(原版 City.getMainSubspecies 先看城主)：原版城主实体照原版；纯数据城主有实体的看实体，没有实体的看人物表记的
    // (见 People.FillOrigin)，人物表也没记、对象没了的才不知道；没有城主照原版
    private static Subspecies CitySubspecies(City city, PersonView leader, out bool known)
    {
        known = true;
        if (city.leader != null || !leader.Exists) return city.getMainSubspecies();
        if (leader.Body != null) return leader.Body.subspecies;
        Subspecies recorded = VanillaSubspecies(leader);
        known = recorded != null;
        return recorded;
    }

    // 才干离心(原版 leader_diplomacy)：城主越能干城越不服，−(外交 + 治事 × 2)
    private static int LeaderDiplomacy(City city)
    {
        PersonView leader = Leader(city);
        if (!leader.Exists) return 0;
        if (leader.Body?.stats != null) return -(int)(leader.Body.stats["diplomacy"] + leader.Body.stats["stewardship"] * 2f);
        return -(leader.Stat("diplomacy") + leader.Stat("stewardship") * 2);
    }

    // 特质(原版 leader_loyalty)：城主特质的 loyalty_traits，加上与君主特质的好恶(ActorTraitLibrary.checkTraitsMod)
    private static int LeaderTraits(City city)
    {
        PersonView leader = Leader(city);
        if (!leader.Exists) return 0;
        // 君主按人取(君主改纯数据的国 king 留空，见 KingdomRulers；有小人的模式、古战就是原版 king 实体)
        PersonView ruler = KingdomRulerBonus.Ruler(city.kingdom);
        int own = leader.Body?.stats != null ? (int)leader.Body.stats["loyalty_traits"] : (int)TraitStat(leader, "loyalty_traits");
        return ruler.Alive ? own + TraitsMod(leader, ruler) : own;
    }

    // 同 ActorTraitLibrary.checkTraitsMod，两头都按人(外交好感里两君主的相性也用，见 KingdomRulerBonus)：两头都有实体的照原版；
    // 否则按特质名比——同有一个特质加 same_trait_mod，对方有它的对立特质加 opposite_trait_mod
    internal static int TraitsMod(PersonView main, PersonView target)
    {
        if (main.Body != null && target.Body != null) return AssetManager.traits.checkTraitsMod(main.Body, target.Body);
        int total = 0;
        foreach (string id in main.Traits())
        {
            ActorTrait trait = string.IsNullOrEmpty(id) ? null : AssetManager.traits?.get(id);
            if (trait == null) continue;
            if (trait.same_trait_mod != 0 && target.HasTrait(trait.id)) total += trait.same_trait_mod;
            if (trait.opposite_trait_mod == 0 || trait.opposite_traits == null) continue;
            foreach (ActorTrait opposite in trait.opposite_traits)
                if (opposite != null && target.HasTrait(opposite.id)) total += trait.opposite_trait_mod;
        }
        return total;
    }

    // 通都城(原版 connected_to_capital)：同种的城连得上都城 +20、连不上 −35；物种按城主比(同原版)
    private static int ConnectedToCapital(City city)
    {
        Kingdom kingdom = city.kingdom;
        if (!kingdom.hasCapital() || city.isCapitalCity()) return 0;
        City capital = kingdom.capital;
        if (CitySpecies(capital, CapitalLeader(capital)) != CitySpecies(city, Leader(city))) return 0;
        return ConnectedToCapital(kingdom, city) ? 20 : -35;
    }

    // 同原版 City.isConnectedToCapital：由都城起，沿本国相邻的城走至多 31 程走得到。原版每座城每问一回都把全国各城的邻城重算一遍、
    // 再从都城搜起，一国几十座城一轮查忠诚就是几十遍(大地图大战时每帧两毫秒多)。这里一国算一遍连通的城，ConnectedSeconds 内同国各城共用；
    // 城数、都城变了当场重算
    private const double ConnectedSeconds = 2d;
    private const int ConnectedWaves = 31;
    private sealed class Connection
    {
        public double At;
        public City Capital;
        public int Cities;
        public readonly HashSet<City> Reached = new();
    }

    private static readonly Dictionary<long, Connection> Connections = new();
    private static readonly List<City> Wave = new(), NextWave = new();
    private static object _connectionWorld;

    internal static bool ConnectedToCapital(Kingdom kingdom, City city)
    {
#if EC_SERVER
        return city.isConnectedToCapital();
#else
        if (!kingdom.hasCapital()) return false;
        if (!ReferenceEquals(_connectionWorld, World.world))
        {
            Connections.Clear();
            _connectionWorld = World.world;
        }
        double now = World.world.getCurWorldTime();
        int count = kingdom.cities.Count;
        if (!Connections.TryGetValue(kingdom.id, out Connection connection))
        {
            if (Connections.Count > 1024) Connections.Clear();
            Connections[kingdom.id] = connection = new Connection { At = double.NegativeInfinity };
        }
        if (connection.Capital != kingdom.capital || connection.Cities != count || now < connection.At || now - connection.At >= ConnectedSeconds)
        {
            connection.At = now;
            connection.Capital = kingdom.capital;
            connection.Cities = count;
            Spread(kingdom, connection.Reached);
        }
        return connection.Reached.Contains(city);
#endif
    }

    // 都城起逐程往外(同原版：都城本身不算，先重算全国各城的邻城)
    private static void Spread(Kingdom kingdom, HashSet<City> reached)
    {
        reached.Clear();
        kingdom.calculateNeighbourCities();
        Wave.Clear();
        NextWave.Clear();
        foreach (City first in kingdom.capital.neighbours_cities_kingdom)
            if (reached.Add(first)) Wave.Add(first);
        for (int wave = 1; wave < ConnectedWaves && Wave.Count > 0; wave++)
        {
            foreach (City city in Wave)
            foreach (City next in city.neighbours_cities_kingdom)
                if (reached.Add(next)) NextWave.Add(next);
            Wave.Clear();
            Wave.AddRange(NextWave);
            NextWave.Clear();
        }
        Wave.Clear();
    }

    // 异族(原版 species)：与都城不同种的城 −25，城主亲异族 −5，城主或君主排外 −50
    private static int SpeciesLoyalty(City city)
    {
        Kingdom kingdom = city.kingdom;
        if (city.isCapitalCity() || !kingdom.hasCapital()) return 0;
        City capital = kingdom.capital;
        PersonView leader = Leader(city);
        if (CitySpecies(capital, CapitalLeader(capital)) == CitySpecies(city, leader)) return 0;
        if (!leader.Exists) return -25;
        int result = HasCultureTrait(leader, city, "xenophiles") ? -5 : -25;
        if (HasCultureTrait(leader, city, "xenophobic") || KingdomRulerBonus.Xenophobic(kingdom)) result = -50;
        return result;
    }

    // 城主的文化有没有某个文化特质(原版 Actor.hasXenophiles / hasXenophobic 看本人的文化)：纯数据城主看人物表记的原版文化，
    // 没记过的(凭空入谱、从本城人口里出来的)按本城的文化
    private static bool HasCultureTrait(PersonView leader, City city, string trait)
    {
        if (leader.Body != null) return trait == "xenophiles" ? leader.Body.hasXenophiles() : leader.Body.hasXenophobic();
        Culture culture = VanillaCulture(leader) ?? city.culture;
        return culture?.data != null && culture.hasTrait(trait);
    }

    // 亚种(原版 subspecies)：同种的城与都城同亚种 +15、异亚种 −15。纯数据城主按人物表记的亚种比，没记的比不出来不计
    // (原版城主实体的亚种多是生成时随手取的，同种的城多半记岔成 −15，另有约四分之一 +15，不计与之平均最近)
    private static int SubspeciesLoyalty(City city)
    {
        Kingdom kingdom = city.kingdom;
        if (!kingdom.hasCapital() || city.isCapitalCity()) return 0;
        City capital = kingdom.capital;
        PersonView leader = Leader(city), capitalLeader = CapitalLeader(capital);
        if (CitySpecies(capital, capitalLeader) != CitySpecies(city, leader)) return 0;
        Subspecies mine = CitySubspecies(city, leader, out bool knownMine);
        Subspecies theirs = CitySubspecies(capital, capitalLeader, out bool knownTheirs);
        if (!knownMine || !knownTheirs) return 0;
        return theirs == mine ? 15 : -15;
    }

    // 同族(原版 clan)：城主与君主同亚种才比，同宗 +30、异宗 −20。纯数据城主不记亚种，改按同种；宗族按族谱
    // (原版氏族与模组宗族一一对应，见 ClanSystem.SyncVanillaClan)
    private static int ClanLoyalty(City city)
    {
        if (city.isCapitalCity()) return 0;
        Kingdom kingdom = city.kingdom;
        PersonView leader = Leader(city);
        if (!leader.Exists) return 0;
        // 君主按人取(纯数据君主同样不记亚种，改按同种、宗族按族谱)
        PersonView ruler = KingdomRulerBonus.Ruler(kingdom);
        if (!ruler.Alive) return 0;
        if (leader.Body != null && ruler.Body != null)
        {
            if (ruler.Body.subspecies != leader.Body.subspecies) return 0;
            return leader.Body.clan == ruler.Body.clan ? 30 : -20;
        }
        if (SpeciesOf(ruler) != SpeciesOf(leader)) return 0;
        return FactionPeople.ClanOf(leader)?.id == FactionPeople.ClanOf(ruler)?.id ? 30 : -20;
    }
#endif

    #endregion
}
