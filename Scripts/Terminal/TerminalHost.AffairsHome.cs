using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.GeneralSystems.EmpireLaw;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EmpireCraft.Scripts.Terminal;

// 料理国事：度支、律法、诸道、朝局、施政，和这几页自己的动作(sta:)
public static partial class TerminalHost
{
    private const int CutRows = 8, BenchRows = 5, BenchFactors = 4, UnitCities = 12;

    // ───────── ③ 度支 ─────────
    private static JObject TreasuryJson(Seat seat)
    {
        Kingdom realm = seat.Realm;
        (long half, float years) = Balance(seat);
        long purse = seat.Who.Money;
        var shares = new JArray();
        for (int i = 0; i < StateAffairsRules.Config.purse.shares.Length; i++)
            shares.Add(new JObject { ["id"] = i.ToString(), ["v"] = (long)(purse * StateAffairsRules.Config.purse.shares[i]), ["p"] = Mathf.RoundToInt(StateAffairsRules.Config.purse.shares[i] * 100f) });
        List<CorpsData> idle = CorpsSystem.Of(realm).Where(item => Idle(item) && item.order_id < 0).ToList();
        float rate = KingdomTax.BaseRate(realm) * 100f;
        long tax = 0L;
        foreach (JToken row in seat.Fiscals.Count > 0 ? seat.Fiscals[0]["in"] as JArray ?? new JArray() : new JArray())
            if ((string)row["k"] == "tax") tax = row["v"].Value<long>();
        long gain = rate < 1f ? 0L : (long)(tax * 2f * TaxSteps / rate);
        string TaxOff(int steps) => !SetsTax(seat) ? LM.Get("tst_notmine") : !KingdomTax.Allowed(realm) ? LM.Get("fiscal_tax_locked") : !KingdomTax.CanStep(realm, steps) ? LM.Get("fiscal_tax_limit") : null;
        var json = new JObject
        {
            ["years"] = YearsText(years), ["deficit"] = half < 0, ["purse"] = purse, ["shares"] = shares, ["renown"] = StateAffairsRules.Config.purse.renown,
            ["rate"] = Mathf.RoundToInt(rate), ["step"] = TaxSteps, ["gain"] = gain, ["mandate"] = OwnEmpire(seat) != null ? TaxSteps : 0, ["upOff"] = TaxOff(TaxSteps), ["downOff"] = TaxOff(-TaxSteps),
            ["idle"] = idle.Count, ["idleMen"] = idle.Sum(item => Mathf.RoundToInt(item.strength)), ["save"] = (long)idle.Sum(CorpsCost)
        };
        string state = seat.Fiscals.Count == 0 ? "new" : half >= 0 ? "good" : years <= 0f ? "empty" : years < 3f ? "short" : "bad";
        return Spoken(json, CourtMinister(seat, OfficerPowerType.财政, "tst_t_purse"), state switch { "good" or "new" => "calm", "bad" => "worry", _ => "urgent" },
            DipF("tst_say_purse_" + state, YearsText(years)));
    }

    // 养着它一年多少钱(报价同军饷，见 CorpsSystem.MonthlyBill)
    private static double CorpsCost(CorpsData corps) => CityStabilityRules.CorpsAnnual(
        Mathf.Max(0f, corps.strength) * CorpsArmSystem.Upkeep(CorpsArmSystem.Of(corps)) * FormationSystem.UpkeepFactor(corps), World.world.kingdoms.get(corps.kingdom_id)?.hasEnemies() == true);

    private static JObject CutJson(Seat seat)
    {
        var rows = new JArray();
        foreach (CorpsData corps in CorpsSystem.Of(seat.Realm).Where(item => Idle(item) && item.order_id < 0).OrderByDescending(CorpsCost).Take(CutRows))
        {
            JObject row = CorpsRow(seat, corps);
            row["save"] = (long)CorpsCost(corps);
            row["home"] = CorpsSystem.Home(corps)?.GetCityName();
            rows.Add(row);
        }
        return Spoken(new JObject { ["rows"] = rows }, CourtMinister(seat, OfficerPowerType.军事, "tst_t_war", "general"), "worry",
            LM.Get(seat.Realm.hasEnemies() ? "tst_say_cut_war" : "tst_say_cut"));
    }

    // ───────── ⑤ 律法 ─────────
    private static int LawGrade(PunishmentLevel level) => level switch
    {
        PunishmentLevel.无罪 => 0, PunishmentLevel.罚金 or PunishmentLevel.笞刑 => 1, PunishmentLevel.流放 or PunishmentLevel.监禁 => 3, PunishmentLevel.死刑 or PunishmentLevel.夷三族 => 4, _ => 2
    };

    private static JArray Factors(List<LawFactor> factors)
    {
        var list = new JArray();
        foreach (LawFactor factor in (factors ?? new List<LawFactor>()).OrderByDescending(factor => Math.Abs(factor.Value)).Take(BenchFactors))
            list.Add(new JObject { ["n"] = TerminalIntel.Strip(factor.Label), ["v"] = Math.Round(factor.Value, 1) });
        return list;
    }

    private static JObject BenchJson(Seat seat, string pick)
    {
        Kingdom realm = EmpireLawSystem.RealmKingdom(seat.Realm) ?? seat.Realm;
        LawStanceInfo stance = EmpireLawSystem.GetLawStance(realm, true);
        var cases = new JArray();
        foreach (Case held in seat.Cases) cases.Add(new JObject { ["id"] = held.Id.ToString(), ["n"] = held.Name, ["law"] = held.LawName });
        var json = new JObject
        {
            ["docket"] = cases, ["stance"] = LM.Get("law_stance_" + stance.Tier) is { } words && words != "law_stance_" + stance.Tier ? words : stance.Tier.ToString(),
            ["severity"] = Mathf.RoundToInt(stance.Severity * 100f), ["laws"] = EmpireLawSystem.GetEffectiveLaws(realm).Count, ["jail"] = LawPrisoners(realm).Count,
            ["amnesty"] = EmpireLawSystem.GetLastAmnesty(realm) >= 0d ? LawAgo(EmpireLawSystem.GetLastAmnesty(realm)) : LM.Get("law_amnesty_never")
        };
        // 近来被参的：参他的人越多越在前
        var accused = new JArray();
        foreach (IGrouping<long, Charge> group in seat.Charges.GroupBy(charge => charge.Target).OrderByDescending(group => group.Count()).ThenByDescending(group => group.Max(charge => charge.Month)))
        {
            PersonView person = Notable(seat, group.Key);
            if (!person.Alive || seat.Cases.Any(held => held.ActorId == group.Key) || accused.Count >= BenchRows) continue;
            accused.Add(new JObject
            {
                ["id"] = group.Key.ToString(), ["n"] = person.Name, ["look"] = Look(person, seat.Realm), ["kin"] = Pid(person), ["hits"] = group.Count(),
                ["by"] = string.Join(" ", group.OrderByDescending(charge => charge.Month).Select(charge => charge.AccuserName).Distinct().Take(2)), ["city"] = group.Max(charge => charge.City)
            });
        }
        json["accused"] = accused;

        if (pick.StartsWith("p", StringComparison.Ordinal) && long.TryParse(pick.Substring(1), out long suspectId) && Notable(seat, suspectId) is { Alive: true } suspect)
        {
            // 提审被参的人：天平照寻常罪名读，罪名由君主定
            Charge latest = seat.Charges.LastOrDefault(charge => charge.Target == suspectId);
            json["suspect"] = suspectId.ToString();
            json["who"] = PersonOf(suspect, seat.Realm, PostOf(seat, suspectId), "minister", "p");
            if (latest != null && Notable(seat, latest.Accuser) is { Alive: true } speaker) json["accuser"] = PersonOf(speaker, seat.Realm, latest.AccuserFaction ?? "", "minister", "a");
            json["say"] = DipF("tst_say_suspect", suspect.Name, latest?.AccuserName ?? "");
            json["mood"] = LM.Get("tst_mood_accuse");
            Scales(json, EmpireLawSystem.GetScale(suspect, realm), 2);
            var charges = new JArray();
            foreach (LawType charge in Charges)
                charges.Add(new JObject { ["id"] = charge.ToString(), ["n"] = TerminalIntel.Strip(EmpireLawSystem.GetLawName(charge)), ["top"] = TopPunishment(charge) });
            json["charges"] = charges;
            return json;
        }
        Case now = seat.Cases.FirstOrDefault(held => held.Id.ToString() == pick) ?? seat.Cases.FirstOrDefault();
        if (now == null) return Spoken(json, CourtMinister(seat, OfficerPowerType.司法, "tst_t_law"), "calm", LM.Get(accused.Count > 0 ? "tst_say_bench_accused" : "tst_say_bench_clear"));
        PersonView person2 = FactionPeople.Of(now.ActorId), accuser = now.AccuserId >= 0 ? FactionPeople.Of(now.AccuserId) : default;
        json["case"] = now.Id.ToString();
        json["who"] = PersonOf(person2, seat.Realm, PostOf(seat, now.ActorId), "minister", "c");
        json["accuser"] = accuser.Alive ? PersonOf(accuser, seat.Realm, FactionName(seat, accuser), "minister", "a") : CourtMinister(seat, OfficerPowerType.司法, "tst_t_law");
        json["law"] = now.LawName;
        json["mood"] = LM.Get("tst_mood_accuse");
        json["say"] = DipF("tst_say_case", now.Name, now.LawName, now.Reason);
        Scales(json, EmpireLawSystem.GetScale(person2, World.world.kingdoms.get(now.KingdomId) ?? realm), TopGrade(now.Type));
        Law law = now.Type.GetConfig();
        string side = FactionName(seat, person2);
        var acts = new JArray();
        foreach (string verdict in new[] { "law", "mild", "death", "redeem" })
        {
            if (!StateAffairsRules.Config.verdicts.TryGetValue(verdict, out VerdictRule rule)) continue;
            acts.Add(new JObject
            {
                ["id"] = verdict, ["graft"] = Mathf.RoundToInt(rule.graft), ["grievance"] = side.Length == 0 ? 0 : Mathf.RoundToInt(rule.grievance), ["side"] = side,
                ["renown"] = Mathf.RoundToInt(rule.renown_cut * 100f), ["sub"] = verdict == "law" && law?.Punishments?.Count > 0
                    ? string.Join(LawSep, law.Punishments.Select(EmpireLawSystem.GetPunishmentName).Take(3)) : null
            });
        }
        json["acts"] = acts;
        return json;
    }

    private static int TopGrade(LawType type) => type.GetConfig()?.Punishments is { Count: > 0 } list ? list.Max(LawGrade) : 2;

    private static string TopPunishment(LawType type) => type.GetConfig()?.Punishments is { Count: > 0 } list
        ? TerminalIntel.Strip(EmpireLawSystem.GetPunishmentName(list.OrderByDescending(LawGrade).First())) : "";

    private static void Scales(JObject json, SentencingScaleInfo scale, int grade)
    {
        json["guilt"] = Factors(scale.Guilt);
        json["mercy"] = Factors(scale.Mercy);
        json["guiltSum"] = Math.Round(scale.GuiltWeight, 1);
        json["mercySum"] = Math.Round(scale.MercyWeight, 1);
        json["shift"] = TerminalIntel.Strip(EmpireLawSystem.ShiftText(scale.Shift));
        json["grade"] = Math.Round(StateAffairsRules.Severity(grade, scale.Shift), 1);
    }

    private static string PostOf(Seat seat, long id) => Officials(seat).FirstOrDefault(found => found.person.Id == id).post ?? "";

    // ───────── ⑥ 诸道 ─────────
    // 一道：行政区、封国算一道，直辖各城合一道；没有朝廷的王国，一城就是一道
    private sealed class Unit
    {
        public string Id, Name;
        public Kingdom Member;
        public City Town;
        public List<City> Cities;
        public float Control, Remit, Loyalty;
    }

    private static float ControlOf(City city, City capital) => city == capital || !AdministrativeControlSystem.Known(city) ? 1f : AdministrativeControlSystem.Get(city);

    private static Unit UnitOf(Seat seat, Kingdom member, City town, List<City> cities)
    {
        var unit = new Unit { Member = member, Town = town, Cities = cities };
        unit.Id = member != null ? member.id.ToString() : town != null ? "c" + town.data.id : "own";
        unit.Name = member != null ? DipName(member) : town != null ? town.GetCityName() : LM.Get("tst_direct");
        City capital = seat.Realm.capital;
        unit.Control = cities.Average(city => ControlOf(city, capital));
        // 收上来的赋税有几成进了库：积弊吞掉的剩下
        unit.Remit = 1f - cities.Average(city => (float)CorruptionRules.Bound(city.GetCorruptionRate()));
        float calm = cities.Average(city => CityStabilitySystem.State(city)?.stability ?? 50f);
        unit.Loyalty = member == null ? calm : Mathf.Clamp(50f + DiplomacyLedger.Opinion(member, seat.Realm) / 2f, 0f, 100f);
        return unit;
    }

    private static List<Unit> Units(Seat seat)
    {
        Kingdom realm = seat.Realm;
        var units = new List<Unit>();
        List<City> own = LiveCities(realm);
        Empire court = realm.GetEmpire() is { } empire && empire.CoreKingdom == realm ? empire : null;
        List<Kingdom> members = court == null ? new List<Kingdom>() : court.kingdoms_list.Where(member => Standing(member) && member != realm && !Unnoticed(seat, member) && LiveCities(member).Count > 0)
            .OrderByDescending(member => member.IsAdministrativeKingdomType()).ThenByDescending(member => member.cities.Count).Take(MaxProvinces).ToList();
        if (members.Count == 0)
        {
            foreach (City city in own) units.Add(UnitOf(seat, null, city, new List<City> { city }));
            return units;
        }
        if (own.Count > 0) units.Add(UnitOf(seat, null, null, own));
        foreach (Kingdom member in members) units.Add(UnitOf(seat, member, null, LiveCities(member)));
        return units;
    }

    private static (Kingdom member, float control) WeakestProvince(Seat seat)
    {
        Empire court = OwnEmpire(seat);
        if (court == null) return (null, 1f);
        City capital = seat.Realm.capital;
        Kingdom weak = null;
        float least = 1f;
        foreach (Kingdom member in court.kingdoms_list)
        {
            if (!PlainProvince(seat, court, member)) continue;
            List<City> cities = LiveCities(member);
            float control = cities.Count == 0 ? 1f : cities.Average(city => ControlOf(city, capital));
            if (control >= least) continue;
            least = control;
            weak = member;
        }
        return (weak, least);
    }

    private static JObject ProvincesJson(Seat seat, string pick)
    {
        Kingdom realm = seat.Realm;
        List<Unit> units = Units(seat).Where(unit => unit.Cities.Any(city => city.zones is { Count: > 0 })).ToList();
        if (units.Count == 0) return new JObject { ["none"] = true };
        int x0 = int.MaxValue, y0 = int.MaxValue, x1 = int.MinValue, y1 = int.MinValue;
        var cells = new List<(int x, int y, int who)>();
        for (int i = 0; i < units.Count; i++)
            foreach (City city in units[i].Cities)
                foreach (TileZone zone in city.zones)
                {
                    if (zone == null) continue;
                    x0 = Math.Min(x0, zone.x);
                    x1 = Math.Max(x1, zone.x);
                    y0 = Math.Min(y0, zone.y);
                    y1 = Math.Max(y1, zone.y);
                    cells.Add((zone.x, zone.y, i));
                }
        int step = Math.Max(1, Mathf.CeilToInt(Math.Max((x1 - x0 + 3) / (float)FaithMapWide, (y1 - y0 + 3) / (float)FaithMapWide)));
        (int wide, int high, JArray runs) = GridRuns(x0, y0, x1, y1, step, cells);
        Unit chosen = units.FirstOrDefault(unit => unit.Id == pick) ?? units.Where(unit => unit.Member != null || unit.Town != null).OrderBy(unit => unit.Control).FirstOrDefault() ?? units[0];
        var rows = new JArray();
        foreach (Unit unit in units)
        {
            City seatCity = unit.Town ?? unit.Member?.capital ?? realm.capital ?? unit.Cities[0];
            TileZone zone = seatCity.getTile()?.zone;
            rows.Add(new JObject
            {
                ["id"] = unit.Id, ["n"] = unit.Name, ["c"] = Mathf.RoundToInt(unit.Control * 100f), ["z"] = unit.Cities.Sum(city => city.zones.Count), ["cap"] = unit.Member == null && seatCity == realm.capital,
                ["x"] = zone == null ? -1f : (zone.x - x0) / (float)step + 1.5f, ["y"] = zone == null ? -1f : high - 1.5f - (zone.y - y0) / (float)step
            });
        }
        return new JObject
        {
            ["w"] = wide, ["h"] = high, ["runs"] = runs, ["units"] = rows, ["pick"] = chosen.Id, ["unit"] = UnitJson(seat, chosen), ["total"] = units.Sum(unit => unit.Cities.Count),
            ["own"] = LiveCities(realm).Count, ["court"] = OwnEmpire(seat) != null
        };
    }

    private static JObject UnitJson(Seat seat, Unit unit)
    {
        Kingdom realm = seat.Realm;
        Empire court = OwnEmpire(seat);
        PersonView head = unit.Member != null ? unit.Member.RulerPerson() : unit.Town != null ? CityHead(unit.Town, court != null) : seat.Who;
        bool plain = PlainProvince(seat, court, unit.Member);
        int years = unit.Member?.data != null && unit.Member.data.timestamp_king_rule >= 0d ? Date.getYearsSince(unit.Member.data.timestamp_king_rule)
            : seat.Tenure.TryGetValue(head.Id, out int since) ? Math.Max(0, (MonthNow() - since) / 12) : 0;
        var json = new JObject
        {
            ["n"] = unit.Name, ["cities"] = unit.Cities.Count, ["control"] = Mathf.RoundToInt(unit.Control * 100f), ["remit"] = Mathf.RoundToInt(unit.Remit * 100f),
            ["loyal"] = Mathf.RoundToInt(unit.Loyalty), ["years"] = years, ["direct"] = unit.Id == "own", ["plain"] = plain,
            ["realm"] = unit.Member != null && !plain ? unit.Member.id.ToString() : null, ["town"] = unit.Town?.data.id.ToString()
        };
        if (head.Alive)
        {
            json["head"] = PersonOf(head, unit.Member ?? realm, "", "minister", "h");
            json["grade"] = LM.Get("tst_grade_" + StateAffairsRules.Grade((unit.Control + unit.Remit + unit.Loyalty / 100f) / 3f));
        }
        var acts = new JArray();
        if (plain)
        {
            RecallRule recall = StateAffairsRules.Config.recall;
            SplitRule split = StateAffairsRules.Config.split;
            int wait = AffairsWait(seat, "recall" + unit.Id, recall.wait_months), again = AffairsWait(seat, "split" + unit.Id, split.wait_months), cost = split.cost * unit.Cities.Count;
            acts.Add(new JObject
            {
                ["id"] = "recall", ["i"] = "minister", ["refuse"] = Mathf.RoundToInt(RefuseOdds(seat, unit, years) * 100f), ["months"] = recall.months,
                ["off"] = wait > 0 ? DipF("tst_wait", wait) : !head.Alive ? LM.Get("tst_nohead") : null
            });
            acts.Add(new JObject { ["id"] = "road", ["i"] = "road_connect", ["months"] = RoadMonths, ["cost"] = RoadCost, ["off"] = unit.Member.capital == null || realm.capital == null ? LM.Get("tst_noseat") : null });
            acts.Add(new JObject
            {
                ["id"] = "split", ["i"] = "broken_chain", ["cost"] = cost, ["months"] = split.months,
                ["off"] = unit.Cities.Count < split.min_cities ? DipF("tst_fewcities", split.min_cities) : again > 0 ? DipF("tst_wait", again) : cost > realm.GetMoney() ? LM.Get("tst_poor") : null
            });
        }
        else if (unit.Town != null && unit.Town != realm.capital) acts.Add(new JObject { ["id"] = "road", ["i"] = "road_connect", ["months"] = RoadMonths, ["cost"] = RoadCost });
        json["acts"] = acts;
        if (unit.Id == "own")
        {
            var towns = new JArray();
            foreach (City city in unit.Cities.OrderBy(city => ControlOf(city, realm.capital)).Take(UnitCities))
                towns.Add(new JObject { ["id"] = city.data.id.ToString(), ["n"] = city.GetCityName(), ["c"] = Mathf.RoundToInt(ControlOf(city, realm.capital) * 100f), ["cap"] = city == realm.capital });
            json["towns"] = towns;
        }
        return json;
    }

    private static float RefuseOdds(Seat seat, Unit unit, int years)
    {
        float theirs = CorpsSystem.Of(unit.Member).Sum(corps => Mathf.Max(0f, corps.strength)), ours = CorpsSystem.Of(seat.Realm).Sum(corps => Mathf.Max(0f, corps.strength));
        return StateAffairsRules.RefuseChance(StateAffairsRules.Config.recall, unit.Control, unit.Loyalty, years, theirs <= 0f ? 0f : theirs / Mathf.Max(1f, theirs + ours), Authority(seat.Realm) / 100f);
    }

    // ───────── ⑦ 朝局、⑧ 施政(其余的数手机上有) ─────────
    private static JObject CourtroomJson(Seat seat)
    {
        var people = new JArray();
        if (SessionJson(seat) == null)
            foreach (PersonView person in Ministers(seat, seat.Who))
                people.Add(new JObject { ["n"] = person.Name, ["post"] = PostOf(seat, person.Id), ["age"] = person.Age, ["look"] = Look(person, seat.Realm), ["kin"] = Pid(person) });
        return Spoken(new JObject { ["people"] = people }, CourtMinister(seat, null, "tst_t_chief"), "calm", LM.Get("tst_say_nocourt"));
    }

    private static JObject DecideJson(Seat seat)
    {
        JObject scale = DecisionScaleJson(seat);
        int fit = (scale?["options"] as JArray)?.Count(option => (bool?)option["fit"] == true) ?? 0, running = (scale?["running"] as JArray)?.Count ?? 0;
        return Spoken(new JObject(), CourtMinister(seat, null, "tst_t_chief"), fit > 0 ? "ask" : "calm", fit > 0 ? DipF("tst_say_decide", fit) : LM.Get(running > 0 ? "tst_say_decide_run" : "tst_say_decide_none"));
    }

    private static JObject OfficersJson(Seat seat)
    {
        int suspects = seat.Charges.Select(charge => charge.Target).Distinct().Count(id => Notable(seat, id).Alive);
        return Spoken(new JObject(), CourtMinister(seat, OfficerPowerType.人事, "tst_t_staff"), suspects > 0 ? "worry" : "calm", suspects > 0 ? DipF("tst_say_staff_bad", suspects) : LM.Get("tst_say_staff"));
    }

    private static JObject DeskJson(Seat seat)
    {
        Kingdom realm = seat.Realm;
        return new JObject
        {
            ["authority"] = Authority(realm), ["anger"] = Mathf.RoundToInt(PopularGrievance.Index(realm)), ["rate"] = Mathf.RoundToInt(KingdomTax.BaseRate(realm) * 100f), ["step"] = TaxSteps,
            ["faith"] = realm.hasReligion() ? TerminalIntel.Strip(realm.religion.name ?? "") : null, ["capital"] = realm.capital?.GetCityName(),
            ["upOff"] = !SetsTax(seat) ? LM.Get("tst_notmine") : !KingdomTax.Allowed(realm) ? LM.Get("fiscal_tax_locked") : !KingdomTax.CanStep(realm, TaxSteps) ? LM.Get("fiscal_tax_limit") : null,
            ["downOff"] = !SetsTax(seat) ? LM.Get("tst_notmine") : !KingdomTax.Allowed(realm) ? LM.Get("fiscal_tax_locked") : !KingdomTax.CanStep(realm, -TaxSteps) ? LM.Get("fiscal_tax_limit") : null
        };
    }

    // ───────── 动作 ─────────
    private static bool AffairsDecree(Seat seat, string id, string target, string choice)
    {
        if (id == null || !id.StartsWith("sta:", StringComparison.Ordinal)) return false;
        if (!seat.Held || !WorldReady() || !Standing(seat.Realm)) return true;
        string what = id.Substring(4);
        switch (what)
        {
            case "judge":
                JudgeCase(seat, target, choice);
                break;
            case "refit":
            {
                JObject state = RefitJson(seat);
                if ((string)state["off"] is { } off)
                {
                    DipNote(seat, off, false);
                    break;
                }
                // 征得到多少补多少，银子照实补的算
                int added = CorpsSystem.Refit(seat.Realm), cost = StateAffairsRules.RefitPrice(StateAffairsRules.Config.refit, added);
                if (added < 1)
                {
                    DipNote(seat, LM.Get("tst_norecruit"), false);
                    break;
                }
                TreasurySystem.TrySpend(seat.Realm, cost, TreasuryCategory.Military, false);
                AffairsOf(seat).Waits["refit"] = MonthNow();
                DipNote(seat, DipF("tst_n_refit", added, cost), true);
                break;
            }
            case "purse":
                OpenPurse(seat, choice);
                break;
            case "recall":
            case "split":
            case "road":
                SendAffair(seat, what, target);
                break;
        }
        seat.NextState = seat.NextDecrees = 0f;
        return true;
    }

    private static void OpenPurse(Seat seat, string choice)
    {
        PurseRule rule = StateAffairsRules.Config.purse;
        if (!int.TryParse(choice, out int tier) || tier < 0 || tier >= rule.shares.Length) return;
        PersonView ruler = seat.Who;
        int amount = (int)Math.Min(int.MaxValue, ruler.Money * rule.shares[tier]);
        if (amount <= 0 || !KingdomRulers.IsRulerOf(ruler, seat.Realm))
        {
            DipNote(seat, LM.Get("tst_emptypurse"), false);
            return;
        }
        ruler.AddMoney(-amount);
        seat.Realm.AddMoney(amount, TreasuryCategory.RecoveredFunds);
        ruler.AddRenown(rule.renown);
        DipNote(seat, DipF("tst_n_purse", Brief(amount)), true);
    }

    // 断案：照律、赎免、处死走原来的路子(见 Judge)；贬官留任是罚银、损名望，官还做。几种判法另记清弊与本派怨望
    private static void JudgeCase(Seat seat, string target, string choice)
    {
        Case held = seat.Cases.FirstOrDefault(found => found.Id.ToString() == target);
        if (held == null || choice == null || !StateAffairsRules.Config.verdicts.TryGetValue(choice, out VerdictRule rule)) return;
        PersonView person = FactionPeople.Of(held.ActorId);
        Kingdom kingdom = World.world.kingdoms.get(held.KingdomId);
        Empire empire = Standing(kingdom) ? kingdom.GetEmpire() : null;
        bool served = Serving(person) && Standing(kingdom);
        // 判完他可能就不在派里了，先记下
        FixedFaction side = served && empire != null ? FactionOf(empire, person) : null;
        if (choice != "mild") Judge(seat, held, choice);
        else
        {
            seat.Cases.Remove(held);
            seat.Judged[held.ActorId] = MonthNow();
            LawEnforcementContext context = served ? EmpireLawSystem.PrepareEnforcement(person, held.Type, kingdom) : null;
            if (context == null || !EmpireLawSystem.ApplyPunishment(context, PunishmentLevel.罚金))
            {
                Notify(seat, string.Format(LM.Get("terminal_case_void"), held.Name));
                return;
            }
            person.AddRenown(-Mathf.RoundToInt(person.Renown * rule.renown_cut));
            Notify(seat, DipF("tst_n_mild", held.Name));
        }
        if (!served || empire == null) return;
        if (side != null) CourtSystem.AdjustFaction(empire, side, "grievance", rule.grievance);
        // 赎免添的弊已经在 Judge 里记过
        if (choice == "redeem") return;
        if (rule.graft < 0f) MaladySystem.Relieve(empire, MaladySystem.Graft, -rule.graft);
        else if (rule.graft > 0f) MaladySystem.Aggravate(empire, MaladySystem.Graft, rule.graft);
    }

    // 调任、修路、析道：要走几个月，同别的政令一道列在「已下政令」里
    private static void SendAffair(Seat seat, string what, string target)
    {
        Empire court = OwnEmpire(seat);
        Kingdom member = long.TryParse(target, out long id) ? World.world.kingdoms.get(id) : null;
        if (!PlainProvince(seat, court, member)) return;
        Unit unit = UnitOf(seat, member, null, LiveCities(member));
        JObject act = ((JArray)UnitJson(seat, unit)["acts"]).OfType<JObject>().FirstOrDefault(found => (string)found["id"] == what);
        if (act == null) return;
        if ((string)act["off"] is { } off)
        {
            DipNote(seat, off, false);
            return;
        }
        if (seat.Orders.Any(order => order.State == "sent" && order.Kind == "affairs" && order.Target == id && order.Arg == what))
        {
            DipNote(seat, LM.Get("tst_sentalready"), false);
            return;
        }
        if (what == "split" && !TreasurySystem.TrySpend(seat.Realm, (int)act["cost"], TreasuryCategory.Administration, false))
        {
            DipNote(seat, LM.Get("tst_poor"), false);
            return;
        }
        if (what != "road") AffairsOf(seat).Waits[what + id] = MonthNow();
        var made = new Order
        {
            Id = ++_seq, At = World.world.getCurWorldTime(), Due = MonthNow() + (int)act["months"], Kind = "affairs", Arg = what, Target = id, Text = DipF("tst_o_" + what, DipName(member))
        };
        seat.Orders.Add(made);
        seat.Acks++;
        if (seat.Orders.Count > MaxOrders) seat.Orders.RemoveAt(0);
        DipNote(seat, DipF("tst_n_sent", made.Text, (int)act["months"]), true);
    }

    private static string AffairsExecute(Seat seat, Order order)
    {
        Empire court = OwnEmpire(seat);
        Kingdom realm = seat.Realm, member = World.world.kingdoms.get(order.Target);
        if (!PlainProvince(seat, court, member)) return LM.Get("terminal_fail_prov");
        List<City> cities = LiveCities(member);
        switch (order.Arg)
        {
            case "recall":
            {
                RecallRule rule = StateAffairsRules.Config.recall;
                PersonView old = member.RulerPerson();
                if (!old.Alive) return LM.Get("tst_nohead");
                Unit unit = UnitOf(seat, member, null, cities);
                int years = member.data.timestamp_king_rule >= 0d ? Date.getYearsSince(member.data.timestamp_king_rule) : 0;
                if (UnityEngine.Random.value < RefuseOdds(seat, unit, years))
                {
                    foreach (City city in cities) Stab(city, rule.refuse_stability);
                    court.AddMandate(rule.refuse_authority);
                    return DipF("tst_f_refused", old.Name);
                }
                PersonView heir = realm.GetHeirPerson();
                PersonView next = CourtSystem.CabinetCandidatePeople(court).FirstOrDefault(person => person.Alive && person.Adult && person.Id != old.Id && !person.IsKing && !IsSeatRuler(seat, person) &&
                                                                                                    !IsHeirOf(heir, person));
                KingdomRulers.Vacate(member);
                if (!next.Alive || !KingdomRulers.Appoint(member, next)) KingdomRulers.Fill(member);
                foreach (City city in cities)
                {
                    city.SetCorruptionRate(Math.Max(0d, city.GetCorruptionRate() * (1d - rule.corruption_cut)));
                    Stab(city, rule.stability);
                }
                PersonView now = member.RulerPerson();
                order.Note = now.Alive ? DipF("tst_r_recall", old.Name, now.Name) : DipF("tst_r_recall0", old.Name);
                return null;
            }
            case "road":
            {
                if (realm.capital == null || member.capital == null) return LM.Get("tst_noseat");
                if (RoadBuildingSystem.ConnectByPower(realm.capital, member.capital, out int built) < 0) return LM.Get("terminal_fail_road");
                if (built <= 0) return LM.Get("terminal_fail_road_done");
                realm.AddMoney(-built * RoadCost);
                AdministrativeControlSystem.Refresh(realm);
                return null;
            }
            case "split":
            {
                if (cities.Count < StateAffairsRules.Config.split.min_cities || member.capital?.getTile()?.zone is not { } heart) return LM.Get("terminal_fail_prov");
                // 离治所远的一半另成一道，其中人口最多的作新治所；先收归直辖再照「新设行政区」办，没设成的还回去
                List<City> far = cities.Where(city => city != member.capital && city.getTile()?.zone != null).OrderByDescending(city => CorpsSystem.ZoneDistance(city.getTile().zone, heart))
                    .Take(cities.Count / 2).OrderByDescending(city => city.getPopulationPeople()).ToList();
                if (far.Count == 0) return LM.Get("terminal_fail_prov");
                foreach (City city in far) city.joinAnotherKingdom(realm);
                string failure = DivisionExecute(seat, realm, new Order { Kind = "prov_create", Arg = string.Join(",", far.Select(city => city.data.id)) });
                if (failure == null)
                {
                    order.Note = DipF("tst_r_split", far[0].kingdom != null ? DipName(far[0].kingdom) : "", far.Count);
                    return null;
                }
                foreach (City city in far)
                    if (city.kingdom == realm) city.joinAnotherKingdom(member);
                World.world.zone_calculator.dirtyAndClear();
                return failure;
            }
        }
        return LM.Get("terminal_fail_generic");
    }
}
