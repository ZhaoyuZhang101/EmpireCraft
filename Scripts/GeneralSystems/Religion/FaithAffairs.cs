using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Terminal;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 一样管几年的传教加减：哪一教、几成、到哪个月(-1 一直)
public sealed class FaithBoost
{
    public long religion;
    public string why;
    public float value;
    public int until = -1;
}

// 正在劝化的一城：faith 是劝它改奉的国教，due 是讲经下回付钱的月份
public sealed class FaithTown
{
    public long city, faith;
    public float progress;
    public bool preach, shrine;
    public int due;
}

// 民间教门。rise 是定下起事的月份(-1 还没定)，known 已经探明
public sealed class FaithSect
{
    public string name, leader;
    public long city;
    public float momentum;
    public int rise = -1, since;
    public bool known;
}

// 殿前辩经。results 各场胜负：1 甲、-1 乙
public sealed class FaithDebate
{
    public long a, b;
    public int wit_a, wit_b;
    public string name_a, name_b;
    public List<int> results = new();
}

public sealed class FaithRealm
{
    public long realm;
    // 待异教：空着照制度，不然是 ReligiousTension.Policy 的名字
    public string policy = "";
    public List<FaithBoost> boosts = new();
    public bool ordain;
    public int ordain_due;
    public long translate = -1L;
    public int translate_due;
    // 与国教并尊的另一教；王子先受了哪一教的戒、几月受的；圣战里答应了怎么出力
    public long dual = -1L, prince_faith = -1L;
    public int prince_at;
    public string pledge = "";
    public bool tithe_off;
    public FaithSect sect;
    public FaithDebate debate;
    public Dictionary<string, int> waits = new();
}

public sealed class FaithLedger
{
    public List<FaithRealm> realms = new();
    public List<FaithTown> towns = new();
}

// 宗教施政(2026-12-16 参考稿 phone-faith；界面在手机终端，见 TerminalHost.Faith)：君主亲自拿主意的那几样——
//   · 待异教宽严(盖过制度定的那一档)、敕修大寺、开放度牒、清查寺产；
//   · 劝化一城：讲经、建寺逐月添归化，满了改奉国教；免税劝人、勒令、逐出；
//   · 译经场添两教往来，够了当场定融哪一条；斥为外道断了往来；
//   · 民间教门：亲自理政的君主治下另记一本声势账，起因在就涨、没了就消，过线才起事(别国照旧按 SectUprisingSystem 的几率)；
//   · 殿前辩经、两教并尊、王子受戒、改奉、自立一教；截留什一税。
// 数值在 FaithAffairs.json。没有动过手的国账本上没有它，规则与从前一样。账本随存档(SaveData.faith_affairs)
public static class FaithAffairs
{
    internal static FaithLedger Data = new();
    // 按国查账；别的线程也会来问宽严，只整个换、不就地改
    private static Dictionary<long, FaithRealm> _index = new();

    private static FaithAffairsConfig Config => FaithAffairsRules.Config;

    public static int Month => World.world == null ? 0 : (int)(World.world.getCurWorldTime() / 5.0);

    public static void ResetWorldState()
    {
        Data = new FaithLedger();
        _index = new Dictionary<long, FaithRealm>();
    }

    public static FaithLedger Save() => Data;

    public static void Load(FaithLedger saved)
    {
        ResetWorldState();
        if (saved == null) return;
        Data = saved;
        Data.realms = (saved.realms ?? new List<FaithRealm>()).Where(item => item != null).ToList();
        Data.towns = (saved.towns ?? new List<FaithTown>()).Where(item => item != null).ToList();
        foreach (FaithRealm item in Data.realms)
        {
            item.boosts ??= new List<FaithBoost>();
            item.waits ??= new Dictionary<string, int>();
            item.policy ??= "";
            item.pledge ??= "";
            if (item.debate != null) item.debate.results ??= new List<int>();
        }
        Reindex();
    }

    private static void Reindex()
    {
        var next = new Dictionary<long, FaithRealm>();
        foreach (FaithRealm item in Data.realms) next[item.realm] = item;
        _index = next;
    }

    public static Kingdom Realm(Kingdom kingdom) => kingdom?.GetEmpire()?.CoreKingdom ?? kingdom;

    private static bool Alive(Kingdom kingdom) => kingdom?.data != null && !kingdom.isRekt() && !kingdom.wild;

    private static bool Alive(Religion religion) => religion?.data != null && !religion.isRekt();

    private static bool Alive(City city) => city?.data != null && !city.isRekt();

    public static Religion ReligionBy(long id) => id < 0 ? null : World.world?.religions?.get(id) is { } found && Alive(found) ? found : null;

    // 只查不建
    public static FaithRealm Peek(Kingdom kingdom)
    {
        Dictionary<long, FaithRealm> index = _index;
        if (index.Count == 0 || kingdom?.data == null) return null;
        Kingdom realm = Realm(kingdom);
        return realm?.data != null && index.TryGetValue(realm.id, out FaithRealm found) ? found : null;
    }

    public static FaithRealm Of(Kingdom realm)
    {
        if (Peek(realm) is { } found) return found;
        found = new FaithRealm { realm = Realm(realm).id };
        Data.realms.Add(found);
        Reindex();
        return found;
    }

    #region 各系统来问

    // 君主定下的待异教宽严(见 ReligiousTension.PolicyOf)
    public static ReligiousTension.Policy? PolicyOf(Kingdom kingdom)
    {
        string policy = Peek(kingdom)?.policy;
        return !string.IsNullOrEmpty(policy) && Enum.TryParse(policy, out ReligiousTension.Policy found) ? found : (ReligiousTension.Policy?)null;
    }

    // 与国教并尊的教不算异教(见 ReligiousTension.IsHeterodox)
    public static bool Honoured(Kingdom kingdom, Religion religion) =>
        religion?.data != null && Peek(kingdom) is { } found && found.dual == religion.data.id;

    // 传教加成(见 BackgroundReligionSystem.Pressure)：敕修大寺、度牒、查寺产、辩经胜负
    public static float Mission(Kingdom kingdom, Religion religion)
    {
        if (religion?.data == null || Peek(kingdom) is not { } found) return 1f;
        bool state = Realm(kingdom).religion == religion;
        int month = Month;
        var values = new List<float>();
        foreach (FaithBoost item in found.boosts)
            if (item.religion == religion.data.id && (item.until < 0 || item.until > month)) values.Add(item.value);
        if (found.ordain && state) values.Add(Config.ordain.mission);
        float factor = values.Count == 0 ? 1f : FaithAffairsRules.Mission(values);
        // 两教并尊：国教不再独占，改宗慢一半
        return found.dual >= 0 && state ? factor * Config.dual_pace : factor;
    }

    // 教门另有声势账的国，不再按几率起事(见 SectUprisingSystem)
    public static bool KeepsSects(Kingdom realm) => Peek(realm) is { } found && (found.sect != null || Waiting(realm, "sect_quiet") > 0);

    public static bool WithholdsTithe(Kingdom realm) => Peek(realm)?.tithe_off == true;

    #endregion

    #region 公用

    public static int Waiting(Kingdom realm, string what) =>
        Peek(realm) is { } found && found.waits.TryGetValue(what, out int until) ? Math.Max(0, until - Month) : 0;

    internal static void Wait(Kingdom realm, string what, int months) => Of(realm).waits[what] = Month + months;

    public static Empire OwnEmpire(Kingdom realm) => realm?.GetEmpire() is { } empire && empire.CoreKingdom == realm ? empire : null;

    internal static void Mandate(Kingdom realm, int delta)
    {
        if (delta != 0) OwnEmpire(realm)?.AddMandate(delta);
    }

    public static List<City> Towns(Kingdom realm) => ReligiousPersecution.Cities(realm);

    public static int Cost(Kingdom realm, float perCity) => FaithAffairsRules.Price(perCity, Towns(realm).Count);

    internal static bool Pay(Kingdom realm, int amount, TreasuryCategory category = TreasuryCategory.Policy)
    {
        if (amount <= 0) return true;
        if (realm.GetMoney() < amount) return false;
        realm.AddMoney(-amount, category);
        return true;
    }

    private static string Short(Kingdom realm, int amount) => realm.GetMoney() < amount ? "poor" : null;

    private static string Held(Kingdom realm, string what) => Waiting(realm, what) > 0 ? "wait" : null;

    // 邻国里奉这一教的独立之国
    public static List<Kingdom> Friends(Kingdom realm, Religion religion) => religion == null
        ? new List<Kingdom>()
        : DiplomacyLedger.NeighboursOf(realm).Select(Realm).Where(other => Alive(other) && other != realm && other.religion == religion).Distinct().ToList();

    internal static void Goodwill(Kingdom realm, Religion religion, int delta)
    {
        foreach (Kingdom other in Friends(realm, religion)) EnvoyBook.Shift(realm, other, delta);
    }

    // 境内各教占人口几成
    public static List<(Religion religion, float share, int cities)> Shares(Kingdom realm)
    {
        var people = new Dictionary<Religion, (float people, int cities)>();
        float total = 0f;
        foreach (City city in Towns(realm))
        {
            float count = Mathf.Max(1, CityPopulationSystem.Households(city));
            total += count;
            if (!city.hasReligion()) continue;
            people.TryGetValue(city.religion, out (float people, int cities) now);
            people[city.religion] = (now.people + count, now.cities + 1);
        }
        return people.OrderByDescending(pair => pair.Value.people)
            .Select(pair => (pair.Key, pair.Value.people / Mathf.Max(1f, total), pair.Value.cities)).ToList();
    }

    public static float Share(Kingdom realm, Religion religion) => Shares(realm).FirstOrDefault(item => item.religion == religion).share;

    private static void Boost(Kingdom realm, Religion religion, string why, float value, int years)
    {
        if (religion?.data == null || value == 0f) return;
        FaithRealm book = Of(realm);
        book.boosts.RemoveAll(item => item.why == why && item.religion == religion.data.id);
        book.boosts.Add(new FaithBoost { religion = religion.data.id, why = why, value = value, until = Month + years * 12 });
    }

    #endregion

    #region 国教：待异教、兴教

    // 近代国家立了法许人自由信仰，宽严由不得人；古时的"自由信仰"只是惯例，君主一句话就改
    internal static bool Bound(Kingdom realm) =>
        ReligiousTension.FreeBelief(realm) && (realm?.GetEmpire()?.CoreKingdom ?? realm)?.GetRegime()?.type == EmpireCraft.Scripts.Regimes.RegimeType.Modern;

    public static string PolicyBlocker(Kingdom realm) =>
        !realm.hasReligion() ? "nofaith" : Bound(realm) ? "free" : Held(realm, "policy");

    public static string SetPolicy(Kingdom realm, string id)
    {
        if (!Enum.TryParse(id, out ReligiousTension.Policy policy) || !Enum.IsDefined(typeof(ReligiousTension.Policy), policy)) return "none";
        if (PolicyBlocker(realm) is { } off) return off;
        if (ReligiousTension.PolicyOf(realm) == policy) return "same";
        FaithRealm book = Of(realm);
        book.policy = policy.ToString();
        // 严起来就容不下两教并尊
        if (policy != ReligiousTension.Policy.Tolerant) book.dual = -1L;
        Wait(realm, "policy", Config.switch_months);
        return null;
    }

    // 时局逼着改的(见 ConfessionSystem)：不看改政的间隔，间隔照样从头算
    internal static void Impose(Kingdom realm, ReligiousTension.Policy policy)
    {
        if (!realm.hasReligion() || Bound(realm) || ReligiousTension.PolicyOf(realm) == policy) return;
        FaithRealm book = Of(realm);
        book.policy = policy.ToString();
        if (policy != ReligiousTension.Policy.Tolerant) book.dual = -1L;
        Wait(realm, "policy", Config.switch_months);
    }

    public static int PollTax(Kingdom realm) => Towns(realm).Where(ReligiousTension.IsHeterodox).Sum(ReligiousTension.PollTaxOf);

    public static int OrdainCost(Kingdom realm) => Mathf.Max(1, Mathf.RoundToInt(StateDebtSystem.AnnualStableIncome(realm) * Config.ordain.tax));

    public static int AuditGain(Kingdom realm) => Mathf.Max(1, Mathf.RoundToInt(StateDebtSystem.AnnualStableIncome(realm) * Config.audit.years_income));

    public static string WorkBlocker(Kingdom realm, string id) => !realm.hasReligion() ? "nofaith" : id switch
    {
        "temple" => Held(realm, "temple") ?? Short(realm, Cost(realm, Config.temple.cost)),
        "ordain" => Peek(realm)?.ordain == true ? null : Short(realm, OrdainCost(realm)),
        _ => Held(realm, "audit")
    };

    public static string Work(Kingdom realm, string id)
    {
        if (id is not ("temple" or "ordain" or "audit")) return "none";
        if (WorkBlocker(realm, id) is { } off) return off;
        FaithRealm book = Of(realm);
        switch (id)
        {
            case "temple":
                Pay(realm, Cost(realm, Config.temple.cost), TreasuryCategory.Construction);
                Boost(realm, realm.religion, "temple", Config.temple.mission, Config.temple.years);
                Wait(realm, "temple", Config.temple.wait_months);
                break;
            case "ordain":
                if (book.ordain)
                {
                    book.ordain = false;
                    break;
                }
                // 当场付头一年的；停了再开不重收，免得来回点
                if (book.ordain_due <= Month)
                {
                    Pay(realm, OrdainCost(realm));
                    book.ordain_due = Month + 12;
                }
                book.ordain = true;
                break;
            default:
                realm.AddMoney(AuditGain(realm), TreasuryCategory.RecoveredFunds);
                Boost(realm, realm.religion, "audit", Config.audit.mission, Config.audit.years);
                Mandate(realm, Config.audit.mandate);
                Wait(realm, "audit", Config.audit.wait_months);
                break;
        }
        return null;
    }

    #endregion

    #region 诸城

    public static FaithTown TownOf(City city)
    {
        long faith = city?.kingdom?.religion?.data?.id ?? -1L;
        return city?.data == null || faith < 0 ? null : Data.towns.FirstOrDefault(item => item.city == city.data.id && item.faith == faith);
    }

    private static FaithTown Town(City city)
    {
        if (TownOf(city) is { } found) return found;
        Data.towns.RemoveAll(item => item.city == city.data.id);
        found = new FaithTown { city = city.data.id, faith = city.kingdom.religion.data.id };
        Data.towns.Add(found);
        return found;
    }

    private static float InertiaOf(City city) => city.hasReligion() ? ReligionFaith.Inertia(city.religion) : 0.5f;

    public static float Pace(City city, bool preach, bool shrine) => FaithAffairsRules.Pace(Config, preach, shrine,
        ReligiousTension.PolicyOf(city.kingdom).ToString(), InertiaOf(city), Mission(city.kingdom, city.kingdom.religion));

    public static float ForceOdds(City city) => FaithAffairsRules.ForceOdds(Config, TownOf(city)?.progress ?? 0f,
        Share(Realm(city.kingdom), city.kingdom.religion), InertiaOf(city));

    public static int ShrineCost => FaithAffairsRules.Price(Config.shrine_cost, 1);

    public static int PreachCost => FaithAffairsRules.Price(Config.preach_cost, 1);

    // 免税几年少收多少：照本城户数与眼下税率估
    public static int ExemptCost(City city) => Mathf.Max(Mathf.RoundToInt(Config.exempt_floor),
        ReligiousTension.PollTaxOf(city) * 2 * Config.exempt_years);

    public static string TownBlocker(Kingdom realm, City city, string id)
    {
        if (!Alive(city) || Realm(city.kingdom) != realm || !city.kingdom.hasReligion() || city.religion == city.kingdom.religion) return "faithful";
        FaithTown town = TownOf(city);
        return id switch
        {
            "preach" => town?.preach == true ? null : Short(realm, PreachCost),
            "shrine" => town?.shrine == true ? "built" : Short(realm, ShrineCost),
            "exempt" => Held(realm, "exempt" + city.data.id) ?? Short(realm, ExemptCost(city)),
            "force" => Held(realm, "force" + city.data.id),
            "expel" => city == realm.capital ? "capital" : city.hasReligion() ? null : "noothers",
            _ => "none"
        };
    }

    // 返回 (缘由, 结果)：缘由空着是办成了；结果 done 照办、stop 停了、won 当场改了、lost 没成、revolt 反了
    public static (string off, string end) TownAct(Kingdom realm, City city, string id)
    {
        if (TownBlocker(realm, city, id) is { } off) return (off, null);
        FaithTown town = Town(city);
        switch (id)
        {
            case "preach":
                if (town.preach)
                {
                    town.preach = false;
                    return (null, "stop");
                }
                if (town.due <= Month)
                {
                    Pay(realm, PreachCost);
                    town.due = Month + 12;
                }
                town.preach = true;
                return (null, "done");
            case "shrine":
                Pay(realm, ShrineCost, TreasuryCategory.Construction);
                town.shrine = true;
                return (null, "done");
            case "exempt":
                Pay(realm, ExemptCost(city), TreasuryCategory.Welfare);
                Wait(realm, "exempt" + city.data.id, Config.exempt_years * 12);
                town.progress += Config.exempt_gain;
                return (null, Settle(city, town) ? "won" : "done");
            case "force":
                Wait(realm, "force" + city.data.id, Config.force_wait);
                bool won = UnityEngine.Random.value < ForceOdds(city);
                city.GetOrCreate().persecuted_at = World.world.getCurWorldTime();
                if (won)
                {
                    Data.towns.Remove(town);
                    BackgroundReligionSystem.Convert(city, city.kingdom.religion, city.religion);
                    return (null, "won");
                }
                // 起事了城就分出去了
                ReligiousTension.TryPersecutionRevolt(city, Config.force_revolt);
                return (null, city.kingdom == null || Realm(city.kingdom) != realm ? "revolt" : "lost");
            default:
                Religion faith = city.religion;
                Data.towns.Remove(town);
                ReligiousPersecution.ExpelTown(realm, city, Config.expel_share);
                Goodwill(realm, faith, -Config.expel_goodwill);
                return (null, "won");
        }
    }

    private static bool Settle(City city, FaithTown town)
    {
        if (town.progress < 100f) return false;
        Data.towns.Remove(town);
        BackgroundReligionSystem.Convert(city, city.kingdom.religion, city.religion);
        return true;
    }

    #endregion

    #region 教义

    // 教义由谁定：有教廷、哈里发座的归那一座；没有的归奉本教各国里最大的
    public static Kingdom Steward(Religion religion)
    {
        if (!Alive(religion)) return null;
        if (PapacySystem.HasSee(religion) && PapacySystem.Papacy(religion) is { } see) return Realm(see);
        Kingdom best = null;
        int most = -1;
        foreach (Kingdom kingdom in World.world.kingdoms.list)
        {
            if (!Alive(kingdom) || kingdom.religion != religion || Realm(kingdom) != kingdom) continue;
            int cities = kingdom.GetEmpire()?.countCities() ?? kingdom.cities.Count;
            if (cities <= most) continue;
            most = cities;
            best = kingdom;
        }
        return best;
    }

    public static string TenetBlocker(Kingdom realm) => !realm.hasReligion() ? "nofaith" : Steward(realm.religion) != realm ? "steward" : null;

    public static int TranslateCost(Kingdom realm) => Cost(realm, Config.translate_cost);

    public static string Translate(Kingdom realm, Religion source)
    {
        if (TenetBlocker(realm) is { } off) return off;
        if (source == null || source == realm.religion) return "none";
        FaithRealm book = Of(realm);
        if (book.translate == source.data.id)
        {
            book.translate = -1L;
            return null;
        }
        if (book.translate_due <= Month)
        {
            if (!Pay(realm, TranslateCost(realm), TreasuryCategory.Research)) return "poor";
            book.translate_due = Month + 12;
        }
        book.translate = source.data.id;
        return null;
    }

    public static string AbsorbBlocker(Kingdom realm, Religion source) => TenetBlocker(realm) ?? SyncretismSystem.AbsorbBlocker(realm.religion, source);

    public static string Absorb(Kingdom realm, Religion source, string tenet)
    {
        if (AbsorbBlocker(realm, source) is { } off) return off;
        if (!SyncretismSystem.AbsorbNow(realm.religion, source, tenet)) return "none";
        Mandate(realm, Config.absorb_mandate);
        if (Of(realm).translate == source.data.id) Of(realm).translate = -1L;
        return null;
    }

    public static string DenounceBlocker(Kingdom realm, Religion source) =>
        source == null || source == realm.religion ? "none" : TenetBlocker(realm) ?? Held(realm, "denounce");

    public static string Denounce(Kingdom realm, Religion source)
    {
        if (DenounceBlocker(realm, source) is { } off) return off;
        SyncretismSystem.Sever(realm.religion, source);
        if (Of(realm).translate == source.data.id) Of(realm).translate = -1L;
        Mandate(realm, Config.denounce_mandate);
        Goodwill(realm, source, -Config.denounce_goodwill);
        Wait(realm, "denounce", Config.denounce_wait);
        return null;
    }

    #endregion

    #region 教门

    // 起因：饥荒、赋税过重、城不安稳
    public static (bool famine, bool tax, bool unrest) Causes(Kingdom realm)
    {
        List<City> cities = Towns(realm);
        float burden = OwnEmpire(realm) is { } empire ? HarshRuleSystem.GetBurden(empire) : HarshRuleSystem.GetBurden(realm);
        return (cities.Any(FamineUnrestSystem.InFamine), burden >= Config.sect_burden,
            cities.Count(city => CityStabilitySystem.Effective(city) < CityStabilityRules.RebellionThreshold) * 5 >= Math.Max(1, cities.Count));
    }

    public static float SectYear(Kingdom realm)
    {
        (bool famine, bool tax, bool unrest) = Causes(realm);
        return FaithAffairsRules.SectYear(Config, famine, tax, unrest, ReligiousTension.PolicyOf(realm) == ReligiousTension.Policy.Intolerant);
    }

    private static City SectCity(Kingdom realm) =>
        Towns(realm).Where(city => city != realm.capital).OrderBy(CityStabilitySystem.Effective).FirstOrDefault();

    // 教门名照文明取：华夏一线是原有的那几家，别处另有一批
    private static string SectName(Kingdom realm)
    {
        string line = InstitutionSystem.GetCultureLine(CultureService.GetRealmCulture(realm));
        string pool = line is "Huaxia" or "Japan" ? "sect_name_"
            : ReligionFaith.IsCaliphal(realm.religion) ? "sect_moon_"
            : ReligionFaith.IsPapal(realm.religion) ? "sect_west_" : "sect_folk_";
        return LM.Get(pool + UnityEngine.Random.Range(1, (pool == "sect_name_" ? 8 : 5) + 1));
    }

    private static void RunSect(Kingdom realm, List<(string key, object[] args, string kind)> notes)
    {
        (bool famine, bool tax, bool unrest) = Causes(realm);
        FaithSect sect = Peek(realm)?.sect;
        if (sect == null)
        {
            int causes = (famine ? 1 : 0) + (tax ? 1 : 0) + (unrest ? 1 : 0);
            if (causes == 0 || Waiting(realm, "sect_quiet") > 0 || UnityEngine.Random.value >= Config.sect_spawn * causes || SectCity(realm) is not { } seat) return;
            sect = new FaithSect
            {
                name = SectName(realm), city = seat.data.id, momentum = Config.sect_start, since = Month,
                leader = PersonView.InventName(CultureService.GetRealmCulture(realm), seat.data.id * 31 + Month)
            };
            Of(realm).sect = sect;
            notes.Add(("tfa_n_sect", new object[] { seat.GetCityName(), sect.name }, "order"));
            return;
        }
        FaithRealm book = Of(realm);
        City city = World.world.cities.get(sect.city);
        if (!Alive(city) || Realm(city.kingdom) != realm)
        {
            city = SectCity(realm);
            if (city == null)
            {
                book.sect = null;
                return;
            }
            sect.city = city.data.id;
        }
        int before = FaithAffairsRules.SectStage(Config, sect.momentum);
        sect.momentum = Mathf.Min(100f, sect.momentum + FaithAffairsRules.SectYear(Config, famine, tax, unrest,
            ReligiousTension.PolicyOf(realm) == ReligiousTension.Policy.Intolerant) / 12f);
        if (sect.momentum <= 0f)
        {
            book.sect = null;
            notes.Add(("tfa_n_sect_gone", new object[] { sect.name }, "order"));
            return;
        }
        int stage = FaithAffairsRules.SectStage(Config, sect.momentum);
        if (sect.momentum < Config.sect_rise) sect.rise = -1;
        else if (sect.rise < 0) sect.rise = Month + UnityEngine.Random.Range(Config.sect_rise_min, Config.sect_rise_max + 1);
        if (stage > before) notes.Add(("tfa_n_sect_stage", new object[] { sect.name, LM.Get("tfa_sect_" + Math.Min(3, stage)) }, stage >= 3 ? "war" : "order"));
        if (sect.rise < 0 || Month < sect.rise || Rise(realm, book)) return;
        // 官府还镇得住：这一回没起来，声势泄下去
        sect.momentum = Config.sect_failed;
        sect.rise = -1;
        sect.known = false;
    }

    // 起事：本城起不了就挑最乱的一城
    private static bool Rise(Kingdom realm, FaithRealm book)
    {
        FaithSect sect = book.sect;
        City home = World.world.cities.get(sect.city);
        City city = new[] { home }.Concat(Towns(realm).OrderBy(CityStabilitySystem.Effective))
            .FirstOrDefault(found => Alive(found) && Realm(found.kingdom) == realm && found != realm.capital && ReligiousTension.CanRevolt(found));
        if (city == null || !SectUprisingSystem.Rise(city, sect.name)) return false;
        book.sect = null;
        Wait(realm, "sect_quiet", 120);
        return true;
    }

    public static int ReliefCost(Kingdom realm) => Cost(realm, Config.relief_cost);

    public static int SpyCost(Kingdom realm) => Cost(realm, Config.spy_cost);

    public static string SectBlocker(Kingdom realm, string id) => Peek(realm)?.sect is not { } sect ? "nosect" : id switch
    {
        "relief" => Held(realm, "relief") ?? Short(realm, ReliefCost(realm)),
        "spy" => sect.known ? "known" : Held(realm, "spy") ?? Short(realm, SpyCost(realm)),
        "arrest" => Held(realm, "arrest"),
        "seal" => null,
        _ => "none"
    };

    // 结果：done、won、lost、revolt
    public static (string off, string end) SectAct(Kingdom realm, string id)
    {
        if (SectBlocker(realm, id) is { } off) return (off, null);
        FaithRealm book = Of(realm);
        FaithSect sect = book.sect;
        switch (id)
        {
            case "relief":
                Pay(realm, ReliefCost(realm), TreasuryCategory.Welfare);
                sect.momentum = Mathf.Max(0.1f, sect.momentum - Config.relief);
                if (sect.momentum < Config.sect_rise) sect.rise = -1;
                Wait(realm, "relief", Config.relief_wait);
                return (null, "done");
            case "seal":
                book.sect = null;
                Wait(realm, "sect_quiet", Config.seal_quiet);
                Boost(realm, realm.religion, "seal", Config.seal_mission, Config.seal_years);
                Mandate(realm, Config.seal_mandate);
                return (null, "done");
            case "spy":
                Pay(realm, SpyCost(realm), TreasuryCategory.Diplomacy);
                Wait(realm, "spy", Config.spy_wait);
                sect.known = UnityEngine.Random.value < Config.spy_odds;
                return (null, sect.known ? "won" : "lost");
            default:
                Wait(realm, "arrest", Config.arrest_wait);
                if (UnityEngine.Random.value < ArrestRevolt(sect) && Rise(realm, book)) return (null, "revolt");
                sect.momentum -= Config.arrest;
                if (sect.momentum < Config.sect_rise) sect.rise = -1;
                if (sect.momentum <= 0f) book.sect = null;
                return (null, "done");
        }
    }

    public static float ArrestRevolt(FaithSect sect) => sect.known ? Config.arrest_revolt_known : Config.arrest_revolt;

    #endregion

    #region 辩经

    public static List<Religion> Rivals(Kingdom realm) => !realm.hasReligion()
        ? new List<Religion>()
        : Shares(realm).Select(item => item.religion).Concat(SyncretismSystem.Progress(realm.religion, 4).Select(item => item.source))
            .Where(found => Alive(found) && found != realm.religion).Distinct().Take(4).ToList();

    public static int DebateCost(Kingdom realm) => Cost(realm, Config.debate_cost);

    public static string DebateBlocker(Kingdom realm) => !realm.hasReligion() ? "nofaith" : Peek(realm)?.debate != null ? null
        : Rivals(realm).Count == 0 ? "noothers" : Held(realm, "debate") ?? Short(realm, DebateCost(realm));

    // 外天下的教，来人是那边的：按奉它最盛、又在它本天下的一国取名着装。法教的僧人各地自有，照本国
    internal static Kingdom HostOf(Kingdom realm, Religion faith)
    {
        string home = ReligionSphere.SphereOf(faith);
        if (string.IsNullOrEmpty(home) || ReligionFaith.Of(faith) == FaithType.Dharmic ||
            ReligionSphere.SphereOfCulture(CultureService.GetRealmCulture(realm)) == home) return realm;
        Kingdom best = null;
        foreach (Kingdom kingdom in World.world.kingdoms)
            if (kingdom?.data != null && !kingdom.isRekt() && !kingdom.wild && kingdom.religion == faith &&
                ReligionSphere.SphereOfCulture(CultureService.GetRealmCulture(kingdom)) == home &&
                (best == null || kingdom.cities.Count > best.cities.Count)) best = kingdom;
        return best ?? realm;
    }

    public static string OpenDebate(Kingdom realm, Religion rival)
    {
        if (DebateBlocker(realm) is { } off) return off;
        if (Peek(realm)?.debate != null || !Rivals(realm).Contains(rival)) return "none";
        Pay(realm, DebateCost(realm));
        // 出家人只称名号
        string Name(Religion faith, int seed) => PersonView.InventName(CultureService.GetRealmCulture(HostOf(realm, faith)), realm.id * 17 + Month * 2 + seed, ReligionFaith.Of(faith) != FaithType.Dharmic);
        Of(realm).debate = new FaithDebate
        {
            a = realm.religion.data.id, b = rival.data.id, wit_a = UnityEngine.Random.Range(55, 91), wit_b = UnityEngine.Random.Range(55, 91),
            name_a = Name(realm.religion, 0), name_b = Name(rival, 1)
        };
        return null;
    }

    public static string DebateRoundName(FaithDebate debate) => Config.debate_rounds[Math.Min(debate.results.Count, Config.debate_rounds.Count - 1)];

    public static float DebateOdds(FaithDebate debate, float help) => FaithAffairsRules.DebateOdds(Config, DebateRoundName(debate),
        ReligionFaith.Of(ReligionBy(debate.a)).ToString(), ReligionFaith.Of(ReligionBy(debate.b)).ToString(), debate.wit_a, debate.wit_b, help);

    // 听一场。how：a、b 帮那一家，court 命百官设问。返回这一场谁胜，以及全场定没定(1 甲胜 -1 乙胜 0 还没完)
    public static (string off, int round, int end, Religion winner) DebateRound(Kingdom realm, string how)
    {
        FaithRealm book = Peek(realm);
        FaithDebate debate = book?.debate;
        Religion a = debate == null ? null : ReligionBy(debate.a), b = debate == null ? null : ReligionBy(debate.b);
        if (a == null || b == null)
        {
            if (book != null) book.debate = null;
            return ("none", 0, 0, null);
        }
        float help = how == "a" ? Config.debate_help : how == "b" ? -Config.debate_help
            : how == "court" ? UnityEngine.Random.Range(-Config.debate_swing, Config.debate_swing) : 0f;
        int round = UnityEngine.Random.value < DebateOdds(debate, help) ? 1 : -1;
        debate.results.Add(round);
        if (how is "a" or "b") Goodwill(realm, how == "a" ? b : a, -Config.debate_goodwill);
        // 百官设问只在头一场添正统，免得三场都点它
        if (how == "court" && debate.results.Count == 1) Mandate(realm, Config.debate_mandate);
        int end = FaithAffairsRules.DebateWinner(debate.results, Config.debate_rounds.Count);
        if (end == 0) return (null, round, 0, null);
        Religion winner = end > 0 ? a : b, loser = end > 0 ? b : a;
        Boost(realm, winner, "debate", Config.debate_mission, Config.debate_years);
        Boost(realm, loser, "debate", -Config.debate_mission, Config.debate_years);
        // 国教胜了：败的那一教的几座城人心松动
        if (winner == realm.religion)
            foreach (City city in Towns(realm).Where(city => city.religion == loser && city.kingdom.religion == winner)
                         .OrderBy(city => CityPopulationSystem.Households(city)).Take(Config.debate_towns).ToList())
            {
                FaithTown town = Town(city);
                town.progress += Config.debate_town_gain;
                Settle(city, town);
            }
        book.debate = null;
        Wait(realm, "debate", Config.debate_wait);
        ReligionChronicle.Record(winner, loser, ReligionChronicle.KindConversion,
            string.Format(LM.Get("tfa_debate_log"), realm.GetKingdomName(), winner.name, loser.name));
        return (null, round, end, winner);
    }

    // 两教并尊：另一教不再算异教，国教改宗慢一半。两教都有圣战传统的容不下彼此
    public static string HonourBlocker(Kingdom realm, Religion other)
    {
        if (other == null || !realm.hasReligion() || other == realm.religion) return "none";
        return Peek(realm)?.dual == other.data.id ? null : ReligionFaith.WagesHolyWar(realm.religion) && ReligionFaith.WagesHolyWar(other) ? "exclusive" : Held(realm, "dual");
    }

    public static string Honour(Kingdom realm, Religion other)
    {
        if (HonourBlocker(realm, other) is { } off) return off;
        FaithRealm book = Of(realm);
        if (book.dual == other.data.id)
        {
            book.dual = -1L;
            return null;
        }
        book.dual = other.data.id;
        if (!Bound(realm)) book.policy = ReligiousTension.Policy.Tolerant.ToString();
        if (book.debate != null)
        {
            book.debate = null;
            Wait(realm, "debate", Config.debate_wait);
        }
        Mandate(realm, Config.dual_mandate);
        Goodwill(realm, other, Config.debate_goodwill);
        // 来回撤立只算一回好感
        Wait(realm, "dual", Config.switch_months);
        return null;
    }

    #endregion

    #region 改奉

    public static List<Religion> Choices(Kingdom realm)
    {
        Religion own = realm.hasReligion() ? realm.religion : null;
        IEnumerable<Religion> near = DiplomacyLedger.NeighboursOf(realm).Select(Realm).Where(other => Alive(other) && other.hasReligion()).Select(other => other.religion);
        return Shares(realm).Select(item => item.religion).Concat(near).Where(found => Alive(found) && found != own).Distinct().Take(6).ToList();
    }

    public static string ConvertBlocker(Kingdom realm, Religion faith)
    {
        if (faith == null || faith == realm.religion || !realm.HasRulerPerson()) return "none";
        if (!CaliphateFaith.MayAdopt(realm, faith)) return "caliph";
        if (PapacySystem.HoldsHolyCity(realm)) return "holy";
        double at = realm.GetOrCreate().religion_converted_at;
        return at >= 0d && World.world.getCurWorldTime() >= at && Date.getYearsSince(at) < Config.convert_years ? "recent" : null;
    }

    public static bool PrinceReady(Kingdom realm, Religion faith) =>
        faith?.data != null && Peek(realm) is { } book && book.prince_faith == faith.data.id && Month - book.prince_at >= Config.prince_months;

    public static string PrinceBlocker(Kingdom realm, Religion faith) => faith == null || faith == realm.religion ? "none"
        : Peek(realm)?.prince_faith == faith.data.id ? "sworn" : realm.GetHeirPerson().Alive ? null : "noheir";

    public static string Prince(Kingdom realm, Religion faith)
    {
        if (PrinceBlocker(realm, faith) is { } off) return off;
        FaithRealm book = Of(realm);
        book.prince_faith = faith.data.id;
        book.prince_at = Month;
        PersonView heir = realm.GetHeirPerson();
        RulerPersonText.SetReligion(heir, faith);
        return null;
    }

    public static int ConvertLoss(Kingdom realm, Religion faith)
    {
        int loss = FaithAffairsRules.ConvertLoss(Config, Share(realm, faith), PrinceReady(realm, faith));
        return Honoured(realm, faith) ? loss / 2 : loss;
    }

    public static float ConvertRevolt(Kingdom realm, Religion faith) =>
        Honoured(realm, faith) ? 0f : FaithAffairsRules.ConvertRevolt(Config, Share(realm, faith), PrinceReady(realm, faith));

    // 改奉。返回 (缘由, 折了多少正统, 起事几城)
    public static (string off, int loss, int risen) Convert(Kingdom realm, Religion faith)
    {
        if (ConvertBlocker(realm, faith) is { } off) return (off, 0, 0);
        Religion old = realm.hasReligion() ? realm.religion : null;
        int loss = ConvertLoss(realm, faith);
        float revolt = ConvertRevolt(realm, faith);
        FaithRealm book = Of(realm);
        // 两教并尊着的：改过去以后旧教照旧同尊，旧部不闹
        bool kept = old != null && book.dual == faith.data.id;
        ReligionConversionSystem.Convert(realm, faith, old, "tfa_convert_log");
        book.dual = kept ? old.data.id : -1L;
        book.prince_faith = -1L;
        book.ordain = false;
        book.debate = null;
        book.translate = -1L;
        book.tithe_off = false;
        Mandate(realm, -loss);
        Goodwill(realm, faith, Config.convert_goodwill);
        Goodwill(realm, old, -Config.convert_goodwill);
        int risen = 0;
        if (old != null && revolt > 0f)
            foreach (City city in realm.cities.Where(city => Alive(city) && city.religion == old && city != realm.capital).ToList())
            {
                ReligiousTension.TryPersecutionRevolt(city, revolt);
                if (Alive(city) && Realm(city.kingdom) != realm) risen++;
            }
        return (null, loss, risen);
    }

    public static string FoundBlocker(Kingdom realm)
    {
        Empire empire = OwnEmpire(realm);
        if (empire == null) return "empire";
        if (!realm.hasReligion() || !empire.EmperorPerson.Alive || realm.capital == null) return "nofaith";
        if (PapacySystem.HoldsHolyCity(realm)) return "holy";
        if (CaliphateFaith.Bound(empire)) return "caliph";
        return ReligionSphere.IsBranch(realm.religion) ? "branch" : null;
    }

    public static string Found(Kingdom realm)
    {
        if (FoundBlocker(realm) is { } off) return off;
        Religion old = realm.religion;
        if (!ReligionSchismSystem.FoundNational(OwnEmpire(realm))) return "none";
        Mandate(realm, Config.found_mandate);
        Goodwill(realm, old, -Config.convert_goodwill);
        return null;
    }

    #endregion

    #region 每月

    // 亲自理政的君主每月算一回。返回要报的事：文字键、填的字、哪一类
    public static List<(string key, object[] args, string kind)> Tick(Kingdom realm)
    {
        var notes = new List<(string key, object[] args, string kind)>();
        if (!Alive(realm) || Realm(realm) != realm || !realm.hasReligion()) return notes;
        int month = Month;
        if (Peek(realm) is { } book)
        {
            book.boosts.RemoveAll(item => item.until >= 0 && item.until <= month || ReligionBy(item.religion) == null);
            foreach (string key in book.waits.Where(pair => pair.Value <= month).Select(pair => pair.Key).ToList()) book.waits.Remove(key);
            if (book.dual >= 0 && (ReligionBy(book.dual) == null || book.dual == realm.religion.data.id)) book.dual = -1L;
            if (book.debate != null && (ReligionBy(book.debate.a) == null || ReligionBy(book.debate.b) == null || book.debate.a != realm.religion.data.id)) book.debate = null;
            if (book.prince_faith >= 0 && month - book.prince_at == Config.prince_months && ReligionBy(book.prince_faith) is { } sworn)
                notes.Add(("tfa_n_prince", new object[] { sworn.name }, "order"));
            if (book.ordain && month >= book.ordain_due)
            {
                if (Pay(realm, OrdainCost(realm))) book.ordain_due = month + 12;
                else
                {
                    book.ordain = false;
                    notes.Add(("tfa_n_ordain", Array.Empty<object>(), "order"));
                }
            }
            RunTranslate(realm, book, month, notes);
        }
        RunTowns(realm, month, notes);
        RunSect(realm, notes);
        return notes;
    }

    private static void RunTranslate(Kingdom realm, FaithRealm book, int month, List<(string key, object[] args, string kind)> notes)
    {
        if (book.translate < 0) return;
        Religion source = ReligionBy(book.translate);
        if (source == null || source == realm.religion)
        {
            book.translate = -1L;
            return;
        }
        if (month >= book.translate_due)
        {
            if (!Pay(realm, TranslateCost(realm), TreasuryCategory.Research))
            {
                book.translate = -1L;
                notes.Add(("tfa_n_translate", new object[] { source.name }, "order"));
                return;
            }
            book.translate_due = month + 12;
        }
        bool before = SyncretismSystem.AbsorbBlocker(realm.religion, source) == null;
        SyncretismSystem.Bump(realm.religion, source, Config.translate_gain / 12f);
        if (!before && SyncretismSystem.AbsorbBlocker(realm.religion, source) == null) notes.Add(("tfa_n_absorb", new object[] { source.name }, "order"));
    }

    private static void RunTowns(Kingdom realm, int month, List<(string key, object[] args, string kind)> notes)
    {
        if (Data.towns.Count == 0) return;
        foreach (FaithTown town in Data.towns.ToList())
        {
            City city = World.world.cities.get(town.city);
            if (!Alive(city))
            {
                Data.towns.Remove(town);
                continue;
            }
            if (Realm(city.kingdom) != realm) continue;
            Religion state = city.kingdom.religion;
            // 换了国教、已经归化的销账
            if (state?.data == null || state.data.id != town.faith || city.religion == state)
            {
                Data.towns.Remove(town);
                continue;
            }
            if (town.preach && month >= town.due)
            {
                if (Pay(realm, PreachCost)) town.due = month + 12;
                else
                {
                    town.preach = false;
                    notes.Add(("tfa_n_preach", new object[] { city.GetCityName() }, "order"));
                }
            }
            town.progress += Pace(city, town.preach, town.shrine) / 12f;
            if (Settle(city, town)) notes.Add(("tfa_n_town", new object[] { city.GetCityName(), state.name }, "order"));
        }
    }

    // 亡了的国、没了的城销账(随终端的账一起清)
    public static void Prune()
    {
        int before = Data.realms.Count;
        Data.realms.RemoveAll(item => !Alive(World.world.kingdoms.get(item.realm)));
        Data.towns.RemoveAll(item => !Alive(World.world.cities.get(item.city)));
        if (Data.realms.Count == before) return;
        Reindex();
        LogService.LogInfo($"[EmpireCraft][宗教施政] 销账 {before - Data.realms.Count} 国");
    }

    #endregion
}
