using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.GeneralSystems.EmpireLaw;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using NeoModLoader.General;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EmpireCraft.Scripts.Terminal;

// 终端第二期续：暗探、主动降罪、招募新军(群里 2026-11-11 补的要求)。
//   · 暗探——"皇帝可以用自己的钱买暗探去刺探情报""拿回来模糊情报""另一个玩家可以搜寻暗探，然后收买或者怎么样给个假情报"
//     "哪怕没接壤也可以""也不是一次性获取所有的情报""也取决于暗探的能力"。游戏里没有这套东西，整个做在终端这一头：
//     君主拿私财(人物自己的钱，不是国库)雇一名暗探进一国(已知、传闻之国都行)，每半年带回一项密报(库银、兵额、丁口、积弊、城数轮着来)，
//     数是约数、能力越低越不准；每回都可能失陷。对面要是别的席位领着、又在彻查暗探，失陷的暗探落到他手里听候发落：
//     诛杀、收买(放回去接着报，报的都是假的，主人不知情)、纵归。彻查要花库银，管两年
//   · 降罪——君主点一位要人、定一个罪名，交律法论处(量刑照量刑天平走，硬判的代价照旧)
//   · 招募——在本国一座城招一军(走军事页"组建新军"的同一个入口，钱从国库出)
public static partial class TerminalHost
{
    internal sealed class Spy
    {
        public long Id, Target;
        public string TargetName, Last = "";
        public int Skill, Next, Round;
        // 被对面收买了：照常回报，报的是假数
        public bool Turned;
    }

    internal sealed class CaughtSpy
    {
        public long Id;
        public Seat Owner;
        public Spy Spy;
        public string From;
        public float Since;
    }

    private const int MaxSpies = 6, SpyMonths = 6, SweepMonths = 24, SweepShare = 50, MaxNotables = 24, MaxRecruitCities = 20;
    // 一至三等暗探：雇金(君主私财)、密报的出入、每回失陷的机会
    private static readonly int[] SpyCost = { 0, 20, 60, 150 };
    private static readonly double[] SpyError = { 0d, 0.4d, 0.2d, 0.08d }, SpyRisk = { 0d, 0.12d, 0.08d, 0.04d };
    private static readonly string[] SpyItems = { "treasury", "army", "people", "corruption", "cities" };
    // 君主能直接点的罪名(本朝没有这条律的办不了)
    private static readonly LawType[] Charges = { LawType.贪污, LawType.受贿, LawType.滥用职权, LawType.玩忽职守, LawType.私通敌国, LawType.谋反 };

    // 本国的要人：中枢各官职的现任、各城的长官。按人认(2026-12-01 第 7 期)：纯净地图下中枢官员是纯数据，
    // 照官职表上的任上者列(OfficeObject.GetHolder)，编号是人物编号；城主也按人认(12-02 第 7 期第 4 步，多是纯数据人，见 CityLeaders)
    private static List<(PersonView person, string post)> Notables(Seat seat)
    {
        var found = new List<(PersonView, string)>();
        var seen = new HashSet<long>();
        long ruler = seat.RulerId;
        void Take(PersonView person, string post)
        {
            if (!Serving(person) || person.Id == ruler || found.Count >= MaxNotables || !seen.Add(person.Id)) return;
            found.Add((person, post));
        }
        Empire empire = OwnEmpire(seat);
        // 帝国官职表连各城的城官职也算在内：城主不在这里列，下面按城列(以前大帝国的名单被城主占满，中枢的官排不上)
        if (empire != null)
            foreach (OfficeObject office in empire.data.centerOffice?.GetAllOffices(empire) ?? new List<OfficeObject>())
                if (office != null && !(office.is_local && office.meta_object is City))
                    Take(office.GetHolder(), TerminalIntel.Strip(office.GetOfficeName(office.meta_object) ?? ""));
        // 各城的长官：先本国与流官行政区的(朝廷管得着账的城)，再帝国里其余各国的——范围同以前
        // (以前靠官职表里的城官职带进来，诸侯、藩属的城主也在列，照旧能构陷、问罪)
        foreach (City city in AuditCities(seat))
            if (city?.data != null && !city.isRekt()) Take(CityHead(city, empire != null), city.data.name);
        if (empire != null)
            foreach (City city in empire.AllCities())
                if (city?.data != null && !city.isRekt()) Take(CityHead(city, true), city.data.name);
        return found;
    }

    // 一城的长官：城主这个人(见 CityLeaders)。inTable=这城的城官职在帝国官职表里：有小人的模式、古战的城没有原版城主实体时，
    // 照以前看城官职上记的人(以前这些城是按官职表列的)
    private static PersonView CityHead(City city, bool inTable)
    {
        PersonView leader = city.LeaderPerson();
        if (leader.Exists || !inTable || CityLeaders.DataMode(city)) return leader;
        return city.GetOffice()?.GetHolder() ?? default;
    }

    // 从要人里按编号挑一位(没挑着给空)
    private static PersonView Notable(Seat seat, long id) => Notables(seat).Select(found => found.person).FirstOrDefault(person => person.Id == id);

    // 政令清单里这几样：降罪、暗探，以及拿获的暗探(待批)
    private static void AddIntrigue(Seat seat, JArray groups, JArray pending)
    {
        Kingdom realm = seat.Realm;
        int month = MonthNow();

        var people = new JArray();
        foreach ((PersonView person, string post) in Notables(seat))
            people.Add(new JObject
            {
                ["id"] = person.Id.ToString(), ["name"] = person.Name, ["post"] = post, ["look"] = Look(person, realm), ["pid"] = Pid(person)
            });
        var charges = new JArray();
        foreach (LawType charge in Charges)
            charges.Add(new JObject { ["id"] = charge.ToString(), ["name"] = TerminalIntel.Strip(EmpireLawSystem.GetLawName(charge)) });
        groups.Add(new JObject { ["id"] = "law", ["people"] = people, ["charges"] = charges });

        var spies = new JArray();
        foreach (Spy spy in seat.Spies)
            spies.Add(new JObject
            {
                ["id"] = spy.Id.ToString(), ["name"] = spy.TargetName, ["skill"] = spy.Skill, ["left"] = Math.Max(0, spy.Next - month), ["last"] = spy.Last
            });
        var targets = new JArray();
        foreach (long id in seat.Known.Concat(seat.Rumoured))
        {
            Kingdom other = World.world.kingdoms.get(id);
            if (other?.data == null || other.isRekt() || other == realm || targets.Count >= MaxTargets) continue;
            (string tianxia, string inEmpire) = Belong(other);
            targets.Add(new JObject
            {
                ["id"] = id.ToString(), ["name"] = NameOf(other), ["tianxia"] = tianxia, ["empire"] = inEmpire, ["kind"] = Role(other),
                ["cities"] = other.cities?.Count ?? 0, ["has"] = seat.Spies.Any(spy => spy.Target == id)
            });
        }
        groups.Add(new JObject
        {
            ["id"] = "spy", ["purse"] = seat.Who.Money, ["costs"] = new JArray(SpyCost[1], SpyCost[2], SpyCost[3]), ["spies"] = spies,
            ["targets"] = targets, ["room"] = seat.Spies.Count < MaxSpies, ["sweep"] = Math.Max(0, seat.SweepUntil - month),
            ["sweepShare"] = SweepShare / 10, ["months"] = SpyMonths
        });

        foreach (CaughtSpy held in seat.Caught)
            pending.Add(new JObject
            {
                ["id"] = "caught:" + held.Id, ["kind"] = "spy", ["title"] = string.Format(LM.Get("terminal_caught_title"), held.From),
                ["left"] = Mathf.Max(0, Mathf.RoundToInt((HoldSeconds - (Time.realtimeSinceStartup - held.Since)) / 60f)),
                ["choices"] = new JArray("kill", "turn", "release")
            });
    }

    // 对一国已经探到的几项
    private static JArray Dossier(Seat seat, long kingdomId)
    {
        var lines = new JArray();
        if (seat.Dossiers.TryGetValue(kingdomId, out Dictionary<string, string> known))
            foreach (string item in SpyItems)
                if (known.TryGetValue(item, out string line)) lines.Add(line);
        return lines;
    }

    private static JObject RecruitItem(Kingdom realm)
    {
        var cities = new JArray();
        foreach (City city in (realm.cities ?? new List<City>()).Where(city => city?.data != null && !city.isRekt())
                 .OrderByDescending(city => city == realm.capital).ThenByDescending(city => city.getPopulationPeople()).Take(MaxRecruitCities))
            cities.Add(new JObject { ["id"] = city.getID().ToString(), ["name"] = city.data.name });
        return new JObject { ["id"] = "recruit", ["ok"] = cities.Count > 0, ["cities"] = cities };
    }

    // 当场办的几样(降罪、雇暗探、召回、彻查、发落拿获的暗探)：是这几样就办了并返回真
    private static bool Intrigue(Seat seat, string id, string target, string choice)
    {
        Kingdom realm = seat.Realm;
        int month = MonthNow();
        if (id == "charge")
        {
            if (!long.TryParse(target, out long accusedId) || !Enum.TryParse(choice, out LawType charge) || !Charges.Contains(charge)) return true;
            // 按人降罪：有实体的照 Prosecute；没有实体的(纯净地图下的数据官员)按族谱论处，同一套量刑(见 Sentence)
            PersonView accused = Notable(seat, accusedId);
            if (!accused.Alive) return true;
            string name = accused.Name, law = TerminalIntel.Strip(EmpireLawSystem.GetLawName(charge));
            LawEnforcementContext context;
            _passCase = true;
            try
            {
                // 管辖按官职所属(中枢官看所在朝廷)，不在任的看所在城(见 FactionPeople.KingdomOf)
                context = Sentence(accused, charge, FactionPeople.KingdomOf(accused) ?? realm, "terminal_reason_decree", seat.Body, seat.Who);
            }
            finally
            {
                _passCase = false;
            }
            if (context == null) Notify(seat, string.Format(LM.Get("terminal_charge_fail"), name, law));
            else
            {
                string sentence = string.Join(LM.Get("list_separator"), context.AppliedPunishments.Select(level => EmpireLawSystem.GetPunishmentName(level)));
                Notify(seat, string.Format(LM.Get("terminal_charge_done"), name, law, sentence.Length > 0 ? sentence : LM.Get("terminal_charge_none")));
            }
            return true;
        }
        if (id == "spy.hire")
        {
            if (!long.TryParse(target, out long kingdomId) || !int.TryParse(choice, out int skill) || skill < 1 || skill > 3) return true;
            Kingdom other = World.world.kingdoms.get(kingdomId);
            if (other?.data == null || other.isRekt() || other == realm || !(seat.Known.Contains(kingdomId) || seat.Rumoured.Contains(kingdomId)) ||
                seat.Spies.Count >= MaxSpies || seat.Spies.Any(spy => spy.Target == kingdomId)) return false;
            // 私财按人记(没有实体的君主是族谱里的钱包)
            if (seat.Who.Money < SpyCost[skill])
            {
                Notify(seat, LM.Get("terminal_spy_poor"));
                return true;
            }
            seat.Who.AddMoney(-SpyCost[skill]);
            seat.Spies.Add(new Spy { Id = ++_seq, Target = kingdomId, TargetName = NameOf(other), Skill = skill, Next = month + SpyMonths });
            Notify(seat, string.Format(LM.Get("terminal_spy_sent"), NameOf(other)));
            return true;
        }
        if (id == "spy.recall")
        {
            Spy spy = seat.Spies.FirstOrDefault(found => found.Id.ToString() == target);
            if (spy == null) return false;
            seat.Spies.Remove(spy);
            Notify(seat, string.Format(LM.Get("terminal_spy_recalled"), spy.TargetName));
            return true;
        }
        if (id == "sweep")
        {
            long cost = Math.Max(0L, realm.GetTreasuryBalance()) * SweepShare / 1000;
            if (cost <= 0)
            {
                Notify(seat, LM.Get("terminal_sweep_broke"));
                return true;
            }
            realm.AddMoney(-(int)Math.Min(int.MaxValue, cost));
            seat.SweepUntil = month + SweepMonths;
            Notify(seat, LM.Get("terminal_sweep_on"));
            return true;
        }
        if (id.StartsWith("caught:", StringComparison.Ordinal))
        {
            CaughtSpy held = seat.Caught.FirstOrDefault(found => "caught:" + found.Id == id);
            if (held == null || (choice != "kill" && choice != "turn" && choice != "release")) return false;
            Dispose(seat, held, choice);
            return true;
        }
        return false;
    }

    // 发落拿获的暗探：诛杀(主人只知道失陷了)、收买(放回去报假数，主人不知情)、纵归(放回去照常报)
    private static void Dispose(Seat seat, CaughtSpy held, string choice)
    {
        seat.Caught.Remove(held);
        seat.NextDecrees = seat.NextState = 0f;
        Seat owner = held.Owner;
        bool ownerThere = owner?.Held == true && SeatByToken.ContainsKey(owner.Token);
        if (choice == "kill" || !ownerThere)
        {
            if (ownerThere) Notify(owner, string.Format(LM.Get("terminal_spy_lost"), held.Spy.TargetName));
            Notify(seat, string.Format(LM.Get("terminal_caught_kill"), held.From));
            return;
        }
        held.Spy.Turned = choice == "turn";
        held.Spy.Next = MonthNow() + SpyMonths;
        owner.Spies.Add(held.Spy);
        Notify(seat, string.Format(LM.Get("terminal_caught_" + choice), held.From));
    }

    // 每秒：到了日子的暗探回一项密报，或者失陷；拿获的暗探搁太久照诛杀办
    private static void RunSpies(Seat seat)
    {
        for (int i = seat.Caught.Count - 1; i >= 0; i--)
            if (Time.realtimeSinceStartup - seat.Caught[i].Since >= HoldSeconds) Dispose(seat, seat.Caught[i], "kill");
        int month = MonthNow();
        for (int i = seat.Spies.Count - 1; i >= 0; i--)
        {
            Spy spy = seat.Spies[i];
            if (spy.Next > month) continue;
            Kingdom other = World.world.kingdoms.get(spy.Target);
            if (other?.data == null || other.isRekt())
            {
                seat.Spies.RemoveAt(i);
                Notify(seat, string.Format(LM.Get("terminal_spy_gone"), spy.TargetName));
                continue;
            }
            spy.Round++;
            spy.Next = month + SpyMonths;
            uint seed = TerminalIntel.Hash(spy.Id, spy.Round, month);
            // 那一国要是别的席位领着、又在彻查，失陷的机会三倍，人落到他手里
            Seat host = SeatByToken.Values.FirstOrDefault(found => found != seat && found.Held && found.Realm == other);
            bool swept = host != null && host.SweepUntil > month;
            if (!spy.Turned && TerminalIntel.Unit(seed) < SpyRisk[spy.Skill] * (swept ? 3d : 1d))
            {
                seat.Spies.RemoveAt(i);
                if (swept)
                {
                    host.Caught.Add(new CaughtSpy { Id = ++_seq, Owner = seat, Spy = spy, From = NameOf(seat.Realm), Since = Time.realtimeSinceStartup });
                    host.NextDecrees = 0f;
                    Notify(host, string.Format(LM.Get("terminal_caught"), NameOf(seat.Realm)));
                }
                else Notify(seat, string.Format(LM.Get("terminal_spy_lost"), spy.TargetName));
                continue;
            }
            string item = SpyItems[(spy.Round - 1) % SpyItems.Length];
            long truth = item switch
            {
                "treasury" => other.GetTreasuryBalance(),
                "army" => other.countTotalWarriors(),
                "people" => other.getPopulationPeople(),
                "corruption" => (long)Math.Round(CorruptionSystem.GetRate(other) * 100d),
                _ => other.cities?.Count ?? 0
            };
            double roll = TerminalIntel.Unit(TerminalIntel.Hash(spy.Id, spy.Round, 99));
            // 被收买的报假数(四成到两倍半之间乱报)；没被收买的按能力有出入。城数、积弊不取整到太粗
            double factor = spy.Turned ? 0.4d + roll * 2.1d : 1d + (roll * 2d - 1d) * SpyError[spy.Skill];
            long shown = (long)Math.Round(truth * factor);
            if (item == "treasury" || item == "army" || item == "people") shown = TerminalIntel.RoundSig(shown, spy.Skill >= 3 ? 2 : 1);
            else if (item == "corruption") shown = Math.Max(0, Math.Min(100, shown));
            else shown = Math.Max(1, shown);
            string line = string.Format(LM.Get("terminal_spy_" + item), NameOf(other), shown);
            spy.Last = line;
            if (!seat.Dossiers.TryGetValue(spy.Target, out Dictionary<string, string> known)) seat.Dossiers[spy.Target] = known = new Dictionary<string, string>();
            known[item] = string.Format(LM.Get("terminal_spy_dated"), line, Date.getCurrentYear());
            Notify(seat, line, "spy");
        }
    }
}
