using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.System;
using global::System.Text.RegularExpressions;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 文艺复兴与赞助(用户 2026-12-31 选定；数值见 RenaissanceRules.json)，只在西方各国：
//   · 兴起：时代到了、有了特许市镇，从一座富城起(大学、古典旧地、港市更容易；古典之都陷于外邦，学者西奔，机会大增)，再一城一城传开；
//   · 赞助：自治的市镇由市政会出钱，都城由君主，别的城由城主(手头紧的由城里富室)，各延揽一位名家；发不出年俸的，名家投奔别处，富的还会来挖人；
//   · 作品：画、雕像、建筑、著述、诗，偶有传世之作；赞助人得名望，城里文风长(文风盛的文化科技走得快，见 Humanism)；教廷大兴土木、摊派四方，教权受损；
//   · 破城：画、像、书被掳往敌都，日后打回来的各归原处；
//   · 人文之学使人不那么守旧教；大疫、异端之后，有人登坛痛斥浮华，焚书毁画。
// 各城错开月份，一年轮一回，只在主线程
public static class RenaissanceSystem
{
    private static RenaissanceRules Rules => RenaissanceRules.Config;
    public static RenaissanceWorld Book { get; private set; } = new();
    private static int _months;

    private static double Now => World.world.getCurWorldTime();

    #region 存取

    public static void ResetWorldState()
    {
        Book = new RenaissanceWorld();
        _months = 0;
    }

    public static void Load(RenaissanceWorld saved)
    {
        ResetWorldState();
        if (saved != null) Book = saved;
    }

    public static RenaissanceWorld Save() => Book.began_at < 0d && Book.exile_at < 0d ? null : Book;

    #endregion

    #region 别处来问

    public static float Level(City city) => city?.data != null && Book.cities.TryGetValue(city.data.id, out float level) ? level : 0f;
    public static ArtMaster MasterIn(City city) => city?.data == null ? null : Book.masters.FirstOrDefault(master => master.city_id == city.data.id);
    public static List<ArtWork> WorksIn(City city) => city?.data == null ? new List<ArtWork>()
        : Book.works.Where(work => work.city_id == city.data.id).OrderByDescending(work => work.great).ThenBy(work => work.at).ToList();
    public static PersonView PersonOf(ArtMaster master) => PersonView.Of(master == null ? null : SpecificClanManager.getPerson(master.person_id));

    // 作者与出资人；早先的存档没记的认不出
    public static PersonView AuthorOf(ArtWork work) => PersonView.Of(work.author_id < 0L ? null : SpecificClanManager.getPerson(work.author_id));
    public static PersonView PatronOf(ArtWork work) => PersonView.Of(work.patron_id < 0L ? null : SpecificClanManager.getPerson(work.patron_id));
    // 名家的作品还存世的有几件
    public static int WorksBy(ArtMaster master) => master == null ? 0 : Book.works.Count(work => work.author_id == master.person_id);

    // 三种样式里的哪一种：没记的按名字里固定的那几个字认，换过语言认不出的随便取一种(同一件总是同一种)
    public static int FormOf(ArtWork work)
    {
        if (work.form >= 0) return work.form % Names;
        for (int i = 0; i < Names; i++)
        {
            string[] fixedParts = Regex.Split(LM.Get($"renaissance_work_{work.kind}_{i}"), @"\{\d\}").Where(part => part.Trim().Length > 0).ToArray();
            if (fixedParts.Length > 0 && fixedParts.All(part => work.name.Contains(part))) return i;
        }
        return (int)(work.id % Names);
    }

    // 有文风、有藏品或供养着名家的城，文风盛的在前
    public static List<City> CitiesOf(Kingdom realm) => !Merchants.Alive(realm) ? new List<City>()
        : realm.cities.Where(city => Merchants.Alive(city) && (Level(city) > 0f || MasterIn(city) != null || Book.works.Any(work => work.city_id == city.data.id)))
            .OrderByDescending(Level).ThenByDescending(city => WorksIn(city).Count).ToList();

    // 本国的城早年作的，如今藏在外国
    public static List<ArtWork> LostOf(Kingdom realm) => Book.works.Where(work => work.from_city >= 0L && Merchants.CityOf(work.from_city)?.kingdom == realm
        && Merchants.CityOf(work.city_id) is { } held && held.kingdom != realm).OrderByDescending(work => work.great).ThenBy(work => work.at).ToList();

    // 这座城谁出钱、手头多少
    public static (PersonView person, string name, long money, bool exists) PatronIn(City city)
    {
        var patron = new Patron(city.kingdom, city);
        return patron.Exists ? (patron.Person, patron.Name, patron.Money, true) : (default, "", 0L, false);
    }

    // 城里人守旧教的惯性(BackgroundReligionSystem.Pressure)
    public static float DoubtFactor(City city) => !Rules.enabled || Book.cities.Count == 0 ? 1f : Rules.Doubt(Level(city));
    // 改革者出在哪(PapacySystem.TrySpark)
    public static float SparkWeight(City city) => !Rules.enabled || Book.cities.Count == 0 ? 1f : Rules.SparkWeight(Level(city));

    // 一个文化各城的文风平均(0 到 1)，给科技快慢用；还没起的是 0
    public static float Humanism(string culture)
    {
        if (!Rules.enabled || Book.cities.Count == 0 || string.IsNullOrEmpty(culture)) return 0f;
        float sum = 0f;
        int count = 0;
        foreach (City city in World.world.cities.list)
        {
            if (!Merchants.Alive(city) || TechnologySystem.GetCultureOf(city) != culture) continue;
            count++;
            sum += Level(city);
        }
        return count == 0 ? 0f : sum / count;
    }

    public static string KindName(int kind) => LM.Get("renaissance_kind_" + kind);

    // 悬停：文风几成、供着哪位名家、藏着什么
    public static IEnumerable<(string label, string text, bool great)> Lines(City city)
    {
        if (!Rules.enabled) yield break;
        float level = Level(city);
        if (level > 0f) yield return (LM.Get("renaissance_level"), $"{Mathf.Max(1, Mathf.RoundToInt(level * 100f))}%", false);
        ArtMaster master = MasterIn(city);
        if (PersonOf(master) is { Exists: true } person) yield return (KindName(master.kind), person.Name, false);
        foreach (ArtWork work in WorksIn(city).Take(4))
            yield return (string.Format(LM.Get(work.from_city >= 0L ? "renaissance_work_taken" : "renaissance_work_by"), work.author), work.name, work.great);
    }

    #endregion

    #region 名家页的按钮

    // 做不成的缘由(文案键 towns_art_no_*)；null = 做得成。钱都由这座城的赞助人出
    public static string WhyNotHire(City city) => !Rules.enabled || !Merchants.Alive(city) || !Western(city.kingdom) || Level(city) <= 0f ? "level"
        : Era(city.kingdom) > Rules.until_era ? "era" : MasterIn(city) != null ? "held" : PatronIn(city) is { exists: true } patron && patron.money >= Rules.hire_cost ? null : "money";

    public static string WhyNotCreate(City city, bool great)
    {
        if (!Rules.enabled || !Merchants.Alive(city) || MasterIn(city) is not { } master || !Working(master)) return "master";
        if (!great && Full(city)) return "full";
        var patron = new Patron(city.kingdom, city);
        if (!patron.Exists || patron.Money < (great ? Rules.great_cost : Rules.work_cost)) return "money";
        return NewName(city, patron, master).name == null ? "names" : null;
    }

    public static bool Hire(City city) => WhyNotHire(city) == null && Recruit(city.kingdom, city, new Patron(city.kingdom, city)) != null;
    public static bool Commission(City city, bool great) => Commission(city, great, out _);

    public static bool Commission(City city, bool great, out ArtWork piece)
    {
        piece = WhyNotCreate(city, great) == null ? Create(city.kingdom, city, MasterIn(city), great) : null;
        return piece != null;
    }

    public static bool Dismiss(City city)
    {
        if (!Rules.enabled || !Merchants.Alive(city) || MasterIn(city) is not { } master) return false;
        Leave(master, city, true);
        return true;
    }

    #endregion

    #region 每月

    private static bool Western(Kingdom kingdom) => Merchants.Alive(kingdom) && kingdom.capital != null && WesternRealm.NoHegemony(kingdom);
    private static int Era(Kingdom kingdom) => TechnologySystem.GetEraTier(CultureService.GetRealmCulture(kingdom));
    private static bool Chartered(City city) => TownCharterSystem.Charter(city) != MerchantRules.None || HolyRomanSystem.IsFreeCity(city.kingdom);
    private static bool Classical(City city) => CultureService.GetMainCulture(city, false) is "Hellenic" or "Roma";
    private static bool Print(Kingdom kingdom) => TechnologySystem.RealmHasTech(kingdom, "printing") || TechnologySystem.RealmHasTech(kingdom, "movable_type");

    public static void Monthly()
    {
        if (!Rules.enabled || World.world == null || !CityPopulationSystem.AbstractPopulationEnabled) return;
        _months++;
        try
        {
            if (_months % 12 == 0)
            {
                Prune();
                // 没传开就熄了的，日后还能再起
                if (Book.cities.Count == 0) Begin();
            }
            if (Book.began_at < 0d) return;
            foreach (Kingdom kingdom in World.world.kingdoms.list.ToList())
            {
                if (!Western(kingdom)) continue;
                int era = -1;
                foreach (City city in kingdom.cities.ToList())
                {
                    if (!Merchants.Alive(city) || (city.id + _months) % 12 != 0) continue;
                    if (era < 0) era = Era(kingdom);
                    Yearly(kingdom, city, era);
                }
            }
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][文艺复兴] 每月结算失败: {exception}");
        }
    }

    // 城没了，藏的东西也就散了；名家死了、去做官做君主的，不再算
    private static void Prune()
    {
        foreach (long id in Book.cities.Keys.ToList())
            if (Merchants.CityOf(id) is not { } city || city.kingdom.wild) Book.cities.Remove(id);
        Book.works.RemoveAll(work => Merchants.CityOf(work.city_id) == null);
        Book.masters.RemoveAll(master => !Working(master));
    }

    private static bool Working(ArtMaster master) => Merchants.CityOf(master.city_id) != null && PersonOf(master) is { Exists: true, Alive: true } person && !person.IsKing && !person.IsCityLeader;

    private static void Begin()
    {
        int towns = 0;
        City best = null;
        float most = 0f;
        foreach (Kingdom kingdom in World.world.kingdoms.list)
        {
            if (!Western(kingdom) || Era(kingdom) < Rules.from_era) continue;
            foreach (City city in kingdom.cities)
            {
                if (!Merchants.Alive(city)) continue;
                bool charter = Chartered(city);
                if (charter) towns++;
                float appeal = Rules.Appeal(Merchants.Cash(city), AbbeySystem.School(city) != null, charter, Classical(city), NavySystem.IsPort(city)) * UnityEngine.Random.Range(0.6f, 1.4f);
                if (appeal <= most) continue;
                best = city;
                most = appeal;
            }
        }
        float exile = Book.exile_at < 0d ? float.MaxValue : Date.getYearsSince(Book.exile_at);
        if (best == null || !Rules.Begins(towns, exile, UnityEngine.Random.value)) return;
        Book.began_at = Now;
        Book.city_id = best.data.id;
        Book.cities[best.data.id] = Rules.seed;
        Tell(best.kingdom, exile <= Rules.exile_years ? "renaissance_began_exile_log" : "renaissance_began_log", best.GetCityName());
    }

    private static void Yearly(Kingdom kingdom, City city, int era)
    {
        // 时代过了：旧藏还在，不再另延名家
        if (era > Rules.until_era)
        {
            Book.masters.RemoveAll(master => master.city_id == city.data.id);
            return;
        }
        float level = Level(city);
        bool school = AbbeySystem.School(city) != null;
        if (level <= 0f)
        {
            float around = 0f;
            foreach (City near in city.neighbours_cities ?? new HashSet<City>())
                if (Level(near) is var next && next >= Rules.spread_from) around += next;
            if (Rules.Spreads(around, school, around > 0f && Print(kingdom), UnityEngine.Random.value)) Book.cities[city.data.id] = Rules.seed;
            return;
        }
        ArtMaster master = Keep(kingdom, city, level);
        level = Rules.Next(level, school, master != null, FrontSystem.Besieged(CityPopulationSystem.Get(city)), city.GetOrCreate().plague > 0f);
        if (level <= 0f)
        {
            Book.cities.Remove(city.data.id);
            return;
        }
        Book.cities[city.data.id] = level;
        if (master != null && Rules.Works(UnityEngine.Random.value)) Create(kingdom, city, master, Rules.Great(level, UnityEngine.Random.value));
        Burn(kingdom, city, level);
    }

    #endregion

    #region 赞助

    // 谁出钱：自治的市镇是市政会，都城是君主，别的城是城主；君主、城主没有或手头紧的，城里的富室出
    private readonly struct Patron
    {
        // Town：花的是民间的钱(市政会、富室)
        public readonly bool Town, Crown;
        private readonly bool _council;
        public readonly PersonView Person;
        private readonly City _city;

        public Patron(Kingdom kingdom, City city)
        {
            _city = city;
            // 一家握着的市镇，由这家的城主出钱(见 GuildSystem)
            _council = Town = !GuildSystem.Ruled(city) && (TownCharterSystem.Charter(city) >= MerchantRules.Commune || HolyRomanSystem.IsFreeCity(kingdom));
            Crown = !Town && city == kingdom.capital;
            Person = Town ? default : Crown ? kingdom.RulerPerson() : city.LeaderPerson();
            if (Town || Person.Exists && (Crown ? kingdom.GetMoney() : city.GetMoney()) >= (long)Rules.hire_cost * Rules.reserve) return;
            Town = true;
            Crown = false;
            Person = default;
        }

        public bool Exists => Town || Person.Exists;
        public string Name => Town ? string.Format(LM.Get(_council ? "renaissance_patron_town" : "renaissance_patron_rich"), _city.GetCityName()) : Person.Name;
        public long Money => Town ? Merchants.Cash(_city) : Crown ? _city.kingdom.GetMoney() : _city.GetMoney();

        public bool Pay(int amount, TreasuryCategory category)
        {
            if (Money < amount) return false;
            if (Town) Merchants.Take(_city, amount);
            else if (Crown) _city.kingdom.SubMoney(amount, category);
            else _city.SubMoney(amount, category);
            return true;
        }
    }

    // 供养名家一年：发年俸；发不出的走人；没有的看要不要请一位
    private static ArtMaster Keep(Kingdom kingdom, City city, float level)
    {
        var patron = new Patron(kingdom, city);
        ArtMaster master = MasterIn(city);
        if (master != null && !Working(master))
        {
            Book.masters.Remove(master);
            master = null;
        }
        if (master != null)
        {
            if (patron.Exists && patron.Pay(Rules.stipend, TreasuryCategory.Research)) return master;
            Leave(master, city);
            return null;
        }
        if (!patron.Exists || !Rules.Hires(level, patron.Money, UnityEngine.Random.value)) return null;
        // 先看能不能从穷主顾那里挖一位来
        foreach (ArtMaster other in Book.masters)
        {
            if (Merchants.CityOf(other.city_id) is not { } home || home == city || !Working(other) || !Rules.Lures(patron.Money, new Patron(home.kingdom, home).Money, UnityEngine.Random.value)) continue;
            patron.Pay(Rules.hire_cost, TreasuryCategory.Research);
            Move(other, city, patron);
            Tell(kingdom, "renaissance_lured_log", patron.Name, PersonOf(other).Name, home.GetCityName(), city.GetCityName());
            return other;
        }
        return Recruit(kingdom, city, patron);
    }

    // 从本城读书人里请一位
    private static ArtMaster Recruit(Kingdom kingdom, City city, Patron patron)
    {
        PersonalClanIdentity person = PersonRecruit.Record(city, PersonRecruit.Kind.Scholar);
        if (person == null || Book.masters.Any(known => known.person_id == person.id)) return null;
        if (!patron.Pay(Rules.hire_cost, TreasuryCategory.Research)) return null;
        var master = new ArtMaster { person_id = person.id, kind = UnityEngine.Random.Range(0, ArtMaster.Kinds) };
        Book.masters.Add(master);
        Move(master, city, patron);
        LogService.LogInfo($"[EmpireCraft][文艺复兴] {patron.Name}请{KindName(master.kind)}{person.name}到{city.GetCityName()}");
        return master;
    }

    private static void Move(ArtMaster master, City city, Patron patron)
    {
        PersonView person = PersonOf(master);
        master.city_id = city.data.id;
        master.since = Now;
        person.MoveTo(city);
        person.Note(string.Format(LM.Get("renaissance_hired_bio"), patron.Name, city.GetCityName(), KindName(master.kind)));
    }

    // 断了年俸：投奔文风盛、请得起、又还没有名家的城；没人要的就此赋闲
    private static void Leave(ArtMaster master, City from, bool dismissed = false)
    {
        City next = null;
        foreach (long id in Book.cities.OrderByDescending(pair => pair.Value).Select(pair => pair.Key))
        {
            if (Merchants.CityOf(id) is not { } city || city == from || !Western(city.kingdom) || MasterIn(city) != null) continue;
            var patron = new Patron(city.kingdom, city);
            if (!patron.Exists || patron.Money < (long)Rules.hire_cost * Rules.reserve) continue;
            next = city;
            break;
        }
        string name = PersonOf(master).Name;
        if (next == null) Book.masters.Remove(master);
        else Move(master, next, new Patron(next.kingdom, next));
        Tell(from.kingdom, dismissed ? next == null ? "renaissance_dismissed_log" : "renaissance_dismissed_to_log" : next == null ? "renaissance_idle_log" : "renaissance_left_log", from.GetCityName(), name, next?.GetCityName() ?? "");
    }

    #endregion

    #region 作品

    private const int Names = 3;

    // 藏满了传世之作：寻常的再作也留不下
    private static bool Full(City city) => WorksIn(city).Count(work => work.great) >= Rules.works_most;

    // 按钮只按顺序查有没有空名，实际创作时才随机指定起点
    private static (string name, int form) NewName(City city, Patron patron, ArtMaster master, int first = 0)
    {
        string author = PersonOf(master).Name;
        for (int i = 0; i < Names; i++)
        {
            int form = (first + i) % Names;
            string made = string.Format(LM.Get($"renaissance_work_{master.kind}_{form}"), city.GetCityName(), patron.Name, city.kingdom.GetKingdomName(), author);
            if (Book.works.All(work => work.name != made)) return (made, form);
        }
        return (null, -1);
    }

    private static ArtWork Create(Kingdom kingdom, City city, ArtMaster master, bool great)
    {
        var patron = new Patron(kingdom, city);
        PersonView author = PersonOf(master);
        if (!patron.Exists || !great && Full(city)) return null;
        (string name, int form) = NewName(city, patron, master, UnityEngine.Random.Range(0, Names));
        if (name == null || !patron.Pay(great ? Rules.great_cost : Rules.work_cost, master.kind == ArtMaster.Architect ? TreasuryCategory.Construction : TreasuryCategory.Research)) return null;
        var piece = new ArtWork
        {
            id = Book.next_id++, kind = master.kind, great = great, name = name, author = author.Name, patron = patron.Name, city_id = city.data.id, at = Now,
            form = form, author_id = master.person_id, patron_id = patron.Person.Identity?.id ?? -1L
        };
        Book.works.Add(piece);
        Trim(city);
        if (!patron.Town) patron.Person.AddRenown(great ? Rules.great_renown : Rules.renown);
        author.AddRenown(great ? Rules.great_renown : Rules.renown);
        author.Note(string.Format(LM.Get("renaissance_work_bio"), city.GetCityName(), name), major: great);
        if (!great)
        {
            LogService.LogInfo($"[EmpireCraft][文艺复兴] {city.GetCityName()}：{author.Name}成{name}");
            return piece;
        }
        Tell(kingdom, "renaissance_great_log", author.Name, city.GetCityName(), name, patron.Name);
        // 教廷大兴土木，钱从四方摊派来
        if (kingdom.hasReligion() && PapacySystem.Papacy(kingdom.religion) == kingdom) PapacySystem.AddAuthority(kingdom.religion, -Rules.see_authority);
        return piece;
    }

    // 藏不下的，先舍寻常的、旧的
    private static void Trim(City city)
    {
        List<ArtWork> held = WorksIn(city);
        foreach (ArtWork work in held.OrderBy(work => work.great).ThenBy(work => work.at).Take(held.Count - Rules.works_most)) Book.works.Remove(work);
    }

    // 登坛痛斥浮华，焚书毁画
    private static void Burn(Kingdom kingdom, City city, float level)
    {
        if (!kingdom.hasReligion() || !ReligionFaith.IsPapal(kingdom.religion)) return;
        PersonView ruler = kingdom.RulerPerson();
        bool strict = HeresySystem.Stance(kingdom) == HeresyRealm.Trial || ruler.Exists && (ruler.HasTrait("pious") || ruler.HasTrait("religious") || ruler.HasTrait("devout"));
        bool unrest = city.GetOrCreate().plague > 0f || HeresySystem.In(city).movement != null;
        if (!Rules.Burns(level, strict, unrest, UnityEngine.Random.value)) return;
        List<ArtWork> lost = WorksIn(city).Where(work => work.kind is ArtMaster.Painter or ArtMaster.Scholar or ArtMaster.Poet).OrderBy(_ => UnityEngine.Random.value).Take(Rules.burn_most).ToList();
        foreach (ArtWork work in lost) Book.works.Remove(work);
        Fall(city, Rules.burn_loss);
        Tell(kingdom, lost.Count > 0 ? "renaissance_burnt_log" : "renaissance_sermon_log", city.GetCityName(), string.Join(LM.Get("list_separator"), lost.Select(work => work.name)));
    }

    private static void Fall(City city, float loss)
    {
        float level = Level(city) - loss;
        if (level > 0f) Book.cities[city.data.id] = level;
        else Book.cities.Remove(city.data.id);
    }

    #endregion

    #region 破城

    // 攻下一座城，调用时城还在原主手里，但帝国中央可能已经迁走，是不是都城由外头给(CityPatch.FinishedCapture)
    public static void OnCityTaken(City city, Kingdom taker, Kingdom loser, bool capital)
    {
        if (!Rules.enabled || !Merchants.Alive(city) || !Merchants.Alive(taker) || loser == null || taker == loser) return;
        try
        {
            if (capital) Exile(city, taker, loser);
            if (Book.began_at < 0d) return;
            // 早先从这一方掳来的，物归原处
            List<ArtWork> home = WorksIn(city).Where(work => work.from_city >= 0L && Merchants.CityOf(work.from_city) is { } origin && origin.kingdom == taker).ToList();
            foreach (ArtWork work in home)
            {
                work.city_id = work.from_city;
                work.from_city = -1L;
            }
            if (home.Count > 0) Tell(taker, "renaissance_returned_log", taker.GetKingdomName(), city.GetCityName(), string.Join(LM.Get("list_separator"), home.Select(work => work.name)));
            Fall(city, Rules.taken_loss);
            City seat = taker.capital;
            // 本就是这一方的城收复回来，不算掳
            if (!Merchants.Alive(seat) || seat == city || WesternRealm.TopOf(taker) == WesternRealm.TopOf(loser)) return;
            List<ArtWork> spoils = WorksIn(city).Where(work => work.Movable).Take(Rules.loot_most).ToList();
            foreach (ArtWork work in spoils)
            {
                if (work.from_city < 0L) work.from_city = city.data.id;
                work.city_id = seat.data.id;
            }
            if (spoils.Count == 0) return;
            Trim(seat);
            Tell(taker, "renaissance_looted_log", taker.GetKingdomName(), city.GetCityName(), string.Join(LM.Get("list_separator"), spoils.Select(work => work.name)), seat.GetCityName());
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][文艺复兴] 破城结算失败: {exception.Message}");
        }
    }

    // 希腊文化之国的都城陷于西方以外的国家：学者携书西奔，最近一座请得起人的西方大城文风骤起
    private static void Exile(City city, Kingdom taker, Kingdom loser)
    {
        if (CultureService.GetMainCulture(city, false) != "Hellenic" || !Western(loser) || Western(taker)) return;
        Book.exile_at = Now;
        City refuge = Book.began_at < 0d ? null : World.world.cities.list.Where(other => Merchants.Alive(other) && other.kingdom != loser && Western(other.kingdom) && (Chartered(other) || AbbeySystem.School(other) != null))
            .OrderBy(other => Merchants.Distance(other, city)).FirstOrDefault();
        if (refuge != null) Book.cities[refuge.data.id] = Mathf.Min(1f, Level(refuge) + Rules.seed);
        Tell(loser, refuge == null ? "renaissance_exile_log" : "renaissance_exile_to_log", city.GetCityName(), refuge?.GetCityName() ?? "");
    }

    #endregion

    private static void Tell(Kingdom realm, string key, params object[] args)
    {
        string text = string.Format(LM.Get(key), args);
        TranslateHelper.LogEventMessage(text, realm);
        LogService.LogInfo($"[EmpireCraft][文艺复兴] {text}");
    }
}
