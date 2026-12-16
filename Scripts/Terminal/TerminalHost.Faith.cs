using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EmpireCraft.Scripts.Terminal;

// 手机宗教(用户 2026-12-16 认可的参考稿 Tasks/ui-mockups/phone-faith.png；页面在 Terminal/faith.js)：
//   · 国教(各教几成、待异教、兴教)、诸城(谁家信什么、一城怎么劝)、教义(融哪一条)、教门(声势与处置)、殿前辩经、改奉；
//     教廷、圣战两屏见 TerminalHost.FaithSee；
//   · 规矩与账本都在 FaithAffairs，这里只出数据、接谕令。取页走 /api/diplomacy 的同一条路(fa:<页>)，办事走谕令 fai:<办法>
public static partial class TerminalHost
{
    private const int FaithMapWide = 110;
    private static int _faithPrune = -1;

    // 手机上亲自理政的国(圣战响应不替他应，见 PapacySystem.Rally)
    internal static bool Governs(Kingdom kingdom)
    {
        if (kingdom == null) return false;
        foreach (Seat seat in SeatByToken.Values)
            if (seat.Held && seat.Realm == kingdom) return true;
        return false;
    }

    // 说法随所奉之教：教会、伊斯兰各有自己的叫法(键尾 _c、_i)，没另写的照旧
    private static string FaithWords(string key, Religion religion)
    {
        string full = "tfa_" + key + (ReligionFaith.IsPapal(religion) ? "_c" : ReligionFaith.IsCaliphal(religion) ? "_i" : "");
        string text = LM.Get(full);
        return string.IsNullOrEmpty(text) || text == full ? LM.Get("tfa_" + key) : text;
    }

    private static JObject FaithOf(Religion religion) => religion?.data == null ? null : new JObject
    {
        ["id"] = religion.data.id.ToString(), ["n"] = TerminalIntel.Strip(religion.name ?? ""), ["c"] = HexOf(religion.getColor()) ?? "#8a9a6a"
    };

    private static string FaithOff(Kingdom realm, string code, string wait = null)
    {
        if (code == null) return null;
        if (code == "wait") return DipF("tfa_off_wait", Mathf.Max(1, FaithAffairs.Waiting(realm, wait ?? "")));
        if (code == "cooldown" && wait == "absorb") return DipF("tfa_off_absorb", Mathf.Max(1, SyncretismSystem.CooldownLeft(realm.religion)));
        return LM.Get("tfa_off_" + code);
    }

    // 管不管得了：朝廷那一国，或独立的王国
    private static string FaithBar(Seat seat) => FaithAffairs.Realm(seat.Realm) == seat.Realm ? null : LM.Get("tfa_off_court");

    private static JObject FaithAct(string id, string icon, string name, string off) => new() { ["id"] = id, ["i"] = icon, ["n"] = name, ["off"] = off };

    // 教首：有教廷的是教宗(哈里发)，别的是本国有名号的一位。名字照教与国取定，几十年才换一位
    private static JObject HeadJson(Kingdom realm, Religion religion, bool other = false)
    {
        FaithType type = ReligionFaith.Of(religion);
        long seed = religion.data.id * 131 + realm.id * 7 + Date.getCurrentYear() / 25;
        string culture = CultureService.GetRealmCulture(realm);
        return new JObject
        {
            ["name"] = PersonView.InventName(culture, seed, type != FaithType.Dharmic), ["title"] = LM.Get("tfa_head_" + type),
            ["kin"] = "faith" + seed, ["look"] = LookText(true, other ? 46 : 58, HeadRole(type, other), realm)
        };
    }

    // 同台两家要分得开：客座的换一身
    private static string HeadRole(FaithType type, bool other)
    {
        bool plain = type is FaithType.Dharmic or FaithType.Folk or FaithType.Tengri;
        return plain != other ? "commoner" : "minister";
    }

    private static JObject FaithPage(Seat seat, string[] parts)
    {
        string arg = parts.Length > 1 ? parts[1] : "";
        Kingdom realm = seat.Realm;
        // 还没有国教的，只有立国教那一屏可看
        string page = realm.hasReligion() || parts[0] == "towns" ? parts[0] : "convert";
        JObject json = page switch
        {
            "state" => FaithStateJson(seat), "towns" => FaithTownsJson(seat, arg), "tenets" => TenetsJson(seat, arg), "sects" => SectsJson(seat),
            "debate" => DebateJson(seat), "convert" => ConvertJson(seat, arg), "see" => SeeJson(seat), "war" => CrusadeJson(seat), _ => null
        };
        if (json == null) return null;
        WithFlag(json, realm);
        json["faith"] = FaithOf(realm.religion);
        json["none"] = !realm.hasReligion();
        json["see"] = HasSeeTab(realm);
        json["caliph"] = ReligionFaith.IsCaliphal(realm.religion);
        json["money"] = realm.GetMoney();
        json["bar"] = FaithBar(seat);
        json["line"] ??= RealmNamingSystem.LineOf(realm) ?? "";
        json["modernSet"] = ModernCourt(realm);
        (int debate, int tenets, int sects, int see) = FaithHot(seat);
        json["hot"] = new JObject { ["state"] = debate, ["tenets"] = tenets, ["sects"] = sects, ["see"] = see };
        return json;
    }

    private static bool HasSeeTab(Kingdom realm) => realm.hasReligion() && ReligionFaith.HasHierarchy(realm.religion) && PapacySystem.HasSee(realm.religion);

    // 角标：辩经等着听、有教义可融、教门聚众了、圣战等着答话
    private static (int debate, int tenets, int sects, int see) FaithHot(Seat seat)
    {
        Kingdom realm = seat.Realm;
        if (!realm.hasReligion() || FaithBar(seat) != null) return (0, 0, 0, 0);
        FaithRealm book = FaithAffairs.Peek(realm);
        int ready = FaithAffairs.TenetBlocker(realm) != null ? 0
            : SyncretismSystem.Progress(realm.religion, 4).Count(item => SyncretismSystem.AbsorbBlocker(realm.religion, item.source) == null) > 0 ? 1 : 0;
        return (book?.debate != null ? 1 : 0, ready,
            book?.sect != null && FaithAffairsRules.SectStage(FaithAffairsRules.Config, book.sect.momentum) >= 2 ? 1 : 0, AskedToCrusade(realm) ? 1 : 0);
    }

    // ───────── 每月 ─────────
    private static void RunFaith(Seat seat)
    {
        int month = MonthNow();
        AffairsMonthly(seat);
        if (seat.FaithMonth == month || !Standing(seat.Realm)) return;
        seat.FaithMonth = month;
        if (_faithPrune != month / 12)
        {
            _faithPrune = month / 12;
            FaithAffairs.Prune();
        }
        Kingdom realm = seat.Realm;
        if (FaithBar(seat) == null && realm.hasReligion())
        {
            foreach ((string key, object[] args, string kind) in FaithAffairs.Tick(realm)) Notify(seat, DipF(key, args), kind);
            if (PapacySystem.KeepPledge(realm) is { } how)
            {
                Notify(seat, LM.Get("tfa_n_joined_" + how), "war");
                if (how == "lead") Journey(seat, "campaign", null);
            }
            // 圣战新起：报一声
            bool asked = AskedToCrusade(realm);
            if (asked && !seat.FaithAsked) Notify(seat, DipF("tfa_n_call", TerminalIntel.Strip(realm.religion.name ?? "")), "war");
            seat.FaithAsked = asked;
        }
        (int debate, int tenets, int sects, int see) = FaithHot(seat);
        seat.FaithCount = debate + tenets + sects + see;
    }

    // ───────── ① 国教 ─────────
    private static JObject FaithStateJson(Seat seat)
    {
        Kingdom realm = seat.Realm;
        Religion religion = realm.religion;
        FaithAffairsConfig rules = FaithAffairsRules.Config;
        FaithRealm book = FaithAffairs.Peek(realm);
        ReligiousTension.Policy policy = ReligiousTension.PolicyOf(realm);
        List<(Religion religion, float share, int cities)> shares = FaithAffairs.Shares(realm);
        List<City> cities = FaithAffairs.Towns(realm);
        int others = cities.Count(ReligiousTension.IsHeterodox);
        string bar = FaithBar(seat);
        string Why(string code, string wait = null) => bar ?? FaithOff(realm, code, wait);
        string debate = FaithAffairs.DebateBlocker(realm);
        JObject Work(string id, string icon, int money, float mission, int years, int mandate, int wait)
        {
            FaithBoost boost = book?.boosts.FirstOrDefault(item => item.why == id);
            JObject act = FaithAct(id, icon, FaithWords("w_" + id, religion), Why(FaithAffairs.WorkBlocker(realm, id), id));
            act["money"] = money;
            act["v"] = Mathf.RoundToInt(mission * 100f);
            act["y"] = years;
            act["mandate"] = FaithAffairs.OwnEmpire(realm) == null ? 0 : mandate;
            act["left"] = boost == null || boost.until < 0 ? 0 : Math.Max(1, (boost.until - MonthNow() + 11) / 12);
            return act;
        }
        JObject ordain = Work("ordain", "token", -FaithAffairs.OrdainCost(realm), rules.ordain.mission, 0, 0, 0);
        ordain["on"] = book?.ordain == true;
        string mind = others == 0 ? "calm" : policy == ReligiousTension.Policy.Intolerant ? "stern" : others * 2 >= cities.Count ? "worry" : "ask";
        return new JObject
        {
            ["who"] = HeadJson(realm, religion), ["say"] = FaithWords("say_head_" + mind, religion), ["mood"] = LM.Get("tfa_mood_" + mind),
            ["native"] = ReligionSphere.IsNative(religion), ["others"] = others, ["cities"] = cities.Count,
            ["shares"] = new JArray(shares.Take(5).Select(item =>
            {
                JObject row = FaithOf(item.religion);
                row["v"] = Mathf.RoundToInt(item.share * 100f);
                return row;
            })),
            ["policy"] = policy.ToString(), ["policyOff"] = Why(FaithAffairs.PolicyBlocker(realm), "policy"), ["poll"] = FaithAffairs.PollTax(realm),
            ["works"] = new JArray(
                Work("temple", "houses", -FaithAffairs.Cost(realm, rules.temple.cost), rules.temple.mission, rules.temple.years, 0, rules.temple.wait_months), ordain,
                Work("audit", "cash_coins", FaithAffairs.AuditGain(realm), rules.audit.mission, rules.audit.years, rules.audit.mandate, rules.audit.wait_months)),
            ["dual"] = FaithOf(FaithAffairs.ReligionBy(book?.dual ?? -1L)),
            ["debate"] = book?.debate != null ? LM.Get("tfa_round_" + FaithAffairs.DebateRoundName(book.debate)) : null,
            ["debateOff"] = book?.debate != null ? null : Why(debate, "debate")
        };
    }

    // ───────── ② 诸城 ─────────
    private static JObject FaithTownsJson(Seat seat, string pick)
    {
        Kingdom realm = seat.Realm;
        List<City> cities = FaithAffairs.Towns(FaithAffairs.Realm(realm)).Where(city => city.zones != null && city.zones.Count > 0).ToList();
        if (cities.Count == 0) return new JObject();
        int x0 = int.MaxValue, y0 = int.MaxValue, x1 = int.MinValue, y1 = int.MinValue;
        foreach (City city in cities)
            foreach (TileZone zone in city.zones)
            {
                if (zone == null) continue;
                x0 = Math.Min(x0, zone.x);
                x1 = Math.Max(x1, zone.x);
                y0 = Math.Min(y0, zone.y);
                y1 = Math.Max(y1, zone.y);
            }
        int step = Math.Max(1, Mathf.CeilToInt(Math.Max((x1 - x0 + 3) / (float)FaithMapWide, (y1 - y0 + 3) / (float)FaithMapWide)));
        int wide = (x1 - x0) / step + 3, high = (y1 - y0) / step + 3;
        var grid = new int[wide * high];
        for (int i = 0; i < cities.Count; i++)
            foreach (TileZone zone in cities[i].zones)
                // 网页的纵轴往下，地图的往上
                if (zone != null) grid[(high - 2 - (zone.y - y0) / step) * wide + (zone.x - x0) / step + 1] = i + 1;
        var runs = new JArray();
        for (int y = 0; y < high; y++)
            for (int x = 0; x < wide;)
            {
                int who = grid[y * wide + x], from = x;
                while (x < wide && grid[y * wide + x] == who) x++;
                if (who <= 0) continue;
                runs.Add(y);
                runs.Add(from);
                runs.Add(x - from);
                runs.Add(who - 1);
            }
        // 没点城时先看一座异教之城(已经在劝的、人口多的在前)
        City chosen = cities.FirstOrDefault(city => city.data.id.ToString() == pick) ??
                      cities.Where(ReligiousTension.IsHeterodox).OrderByDescending(city => FaithAffairs.TownOf(city)?.progress ?? -1f).ThenByDescending(city => CityPopulationSystem.Households(city)).FirstOrDefault() ??
                      realm.capital ?? cities[0];
        var faiths = cities.Where(city => city.hasReligion()).GroupBy(city => city.religion).OrderByDescending(group => group.Count()).Select(group => group.Key).ToList();
        return new JObject
        {
            ["w"] = wide, ["h"] = high, ["runs"] = runs, ["faiths"] = new JArray(faiths.Select(FaithOf)),
            ["cities"] = new JArray(cities.Select(city =>
            {
                WorldTile tile = city.getTile();
                return new JObject
                {
                    ["id"] = city.data.id.ToString(), ["n"] = city.GetCityName(), ["f"] = city.hasReligion() ? faiths.IndexOf(city.religion) : -1, ["cap"] = city == realm.capital,
                    ["x"] = tile?.zone == null ? -1f : (tile.zone.x - x0) / (float)step + 1.5f, ["y"] = tile?.zone == null ? -1f : high - 1.5f - (tile.zone.y - y0) / (float)step,
                    ["z"] = city.zones.Count
                };
            })),
            ["same"] = cities.Count(city => city.hasReligion() && !ReligiousTension.IsHeterodox(city)), ["pick"] = chosen.data.id.ToString(), ["town"] = TownJson(seat, chosen)
        };
    }

    private static JObject TownJson(Seat seat, City city)
    {
        Kingdom realm = FaithAffairs.Realm(seat.Realm);
        FaithAffairsConfig rules = FaithAffairsRules.Config;
        FaithTown town = FaithAffairs.TownOf(city);
        var json = new JObject
        {
            ["id"] = city.data.id.ToString(), ["n"] = city.GetCityName(), ["faith"] = FaithOf(city.hasReligion() ? city.religion : null), ["people"] = city.getPopulationPeople(),
            ["hetero"] = ReligiousTension.IsHeterodox(city), ["loss"] = Mathf.RoundToInt(ReligiousTension.StabilityLoss(city))
        };
        if (!city.kingdom.hasReligion() || city.religion == city.kingdom.religion) return json;
        Religion state = city.kingdom.religion;
        bool preach = town?.preach == true, shrine = town?.shrine == true;
        json["p"] = Mathf.RoundToInt(town?.progress ?? 0f);
        json["y"] = FaithAffairsRules.YearsLeft(town?.progress ?? 0f, FaithAffairs.Pace(city, preach, shrine));
        string bar = FaithBar(seat), key = city.data.id.ToString();
        JObject Act(string id, string icon)
        {
            string off = FaithAffairs.TownBlocker(realm, city, id);
            return FaithAct(id, icon, FaithWords("t_" + id, state), off == "built" ? null : bar ?? FaithOff(realm, off, id + key));
        }
        // 再添这一样，一年多归化多少
        string Gain(float value) => value >= 10f ? Mathf.RoundToInt(value).ToString() : (Mathf.Round(value * 10f) / 10f).ToString("0.#", global::System.Globalization.CultureInfo.InvariantCulture);
        JObject preachAct = Act("preach", "open_book"), shrineAct = Act("shrine", "temple"), exempt = Act("exempt", "wheat"), force = Act("force", "swords"), expel = Act("expel", "people");
        preachAct["on"] = preach;
        preachAct["money"] = -FaithAffairs.PreachCost;
        preachAct["gain"] = Gain(FaithAffairs.Pace(city, true, false));
        shrineAct["built"] = shrine;
        shrineAct["money"] = -FaithAffairs.ShrineCost;
        shrineAct["gain"] = Gain(FaithAffairs.Pace(city, false, true));
        exempt["money"] = -FaithAffairs.ExemptCost(city);
        exempt["once"] = Mathf.RoundToInt(rules.exempt_gain);
        force["odds"] = Mathf.RoundToInt(FaithAffairs.ForceOdds(city) * 100f);
        expel["people"] = Mathf.RoundToInt(rules.expel_share * 100f);
        json["acts"] = new JArray(preachAct, shrineAct, exempt, force, expel);
        return json;
    }

    // ───────── ③ 教义 ─────────
    private static string TenetIcon(string kind) => kind switch
    {
        ReligionTenets.KindDoctrine => "sun", ReligionTenets.KindEthic => "ding", ReligionTenets.KindPractice => "fire", ReligionTenets.KindOrganization => "people", _ => "tablet"
    };

    private static JObject TenetRow(string id, string sphere = "", string from = null)
    {
        ReligionTenetDef def = ReligionTenets.Def(id);
        return new JObject { ["id"] = id, ["n"] = SyncretismSystem.TenetName(id, sphere), ["i"] = TenetIcon(def?.kind), ["d"] = LM.Get("tenet_" + id + "_desc"), ["from"] = from };
    }

    // pick：来源之教的编号，或 编号-教义
    private static JObject TenetsJson(Seat seat, string pick)
    {
        Kingdom realm = seat.Realm;
        Religion religion = realm.religion;
        FaithAffairsConfig rules = FaithAffairsRules.Config;
        ReligionSyncretismConfig syncretism = ReligionTenets.Syncretism;
        FaithRealm book = FaithAffairs.Peek(realm);
        string bar = FaithBar(seat);
        List<ReligionExtension.SyncreticTenetData> own = ReligionTenets.Absorbed(religion);
        int slots = ReligionTenets.Slots(religion, ReligionTenets.Tolerant(religion));
        List<(Religion source, float exposure, int years)> near = SyncretismSystem.Progress(religion, 4);
        string[] want = (pick ?? "").Split('-');
        Religion source = near.FirstOrDefault(item => item.source.data.id.ToString() == want[0]).source ??
                          near.FirstOrDefault(item => SyncretismSystem.AbsorbBlocker(religion, item.source) == null).source ?? near.FirstOrDefault().source;
        Kingdom steward = FaithAffairs.Steward(religion);
        var json = new JObject
        {
            ["innate"] = new JArray(ReligionTenets.Innate(religion).Select(id => TenetRow(id))),
            ["own"] = new JArray(own.Select(item => TenetRow(item.tenet, item.sphere, TerminalIntel.Strip(item.from_name ?? "")))),
            ["free"] = Math.Max(0, slots - own.Count), ["mark"] = syncretism.min_exposure,
            ["steward"] = steward == realm || steward == null ? null : DipName(steward),
            ["near"] = new JArray(near.Select(item =>
            {
                JObject row = FaithOf(item.source);
                string off = SyncretismSystem.AbsorbBlocker(religion, item.source);
                row["v"] = Mathf.RoundToInt(item.exposure);
                row["y"] = Math.Max(0, syncretism.min_years - item.years);
                row["ok"] = off == null;
                row["count"] = ReligionTenets.Candidates(religion, item.source).Count;
                return row;
            }))
        };
        if (source == null) return json;
        List<ReligionTenetDef> candidates = ReligionTenets.Candidates(religion, source).Take(4).ToList();
        ReligionTenetDef chosen = candidates.FirstOrDefault(def => want.Length > 1 && def.id == want[1]) ?? candidates.FirstOrDefault();
        string sphere = ReligionSphere.SphereOf(source);
        json["pick"] = source.data.id.ToString();
        json["source"] = FaithOf(source);
        json["list"] = new JArray(candidates.Select(def => TenetRow(def.id, def.kind == ReligionTenets.KindSaint ? sphere : "")));
        json["tenet"] = chosen == null ? null : TenetRow(chosen.id, chosen.kind == ReligionTenets.KindSaint ? sphere : "");
        json["off"] = chosen == null ? FaithOff(realm, "nothing") : bar ?? FaithOff(realm, FaithAffairs.AbsorbBlocker(realm, source), "absorb");
        json["rest"] = syncretism.cooldown_years;
        json["mandate"] = FaithAffairs.OwnEmpire(realm) == null ? 0 : rules.absorb_mandate;
        bool on = book != null && book.translate == source.data.id;
        JObject translate = FaithAct("translate", "brush", FaithWords("x_translate", religion),
            bar ?? FaithOff(realm, FaithAffairs.TenetBlocker(realm) ?? (!on && candidates.Count == 0 ? "nothing" : !on && realm.GetMoney() < FaithAffairs.TranslateCost(realm) ? "poor" : null)));
        translate["on"] = on;
        translate["money"] = -FaithAffairs.TranslateCost(realm);
        translate["gain"] = Mathf.RoundToInt(rules.translate_gain);
        JObject denounce = FaithAct("denounce", "sentencing", FaithWords("x_denounce", religion), bar ?? FaithOff(realm, FaithAffairs.DenounceBlocker(realm, source), "denounce"));
        denounce["mandate"] = FaithAffairs.OwnEmpire(realm) == null ? 0 : rules.denounce_mandate;
        denounce["op"] = -rules.denounce_goodwill;
        denounce["friends"] = FaithAffairs.Friends(realm, source).Count;
        json["acts"] = new JArray(translate, denounce);
        return json;
    }

    // ───────── ④ 教门 ─────────
    private static JObject SectsJson(Seat seat)
    {
        Kingdom realm = seat.Realm;
        FaithAffairsConfig rules = FaithAffairsRules.Config;
        FaithSect sect = FaithAffairs.Peek(realm)?.sect;
        (bool famine, bool tax, bool unrest) = FaithAffairs.Causes(realm);
        JObject Cause(string id, string icon, bool on, float value) => new() { ["n"] = LM.Get("tfa_cause_" + id), ["i"] = icon, ["on"] = on, ["v"] = Mathf.RoundToInt(value) };
        var json = new JObject
        {
            ["stages"] = new JArray(Enumerable.Range(0, 4).Select(i => LM.Get("tfa_sect_" + i))), ["mark"] = Mathf.RoundToInt(rules.sect_rise),
            ["year"] = Mathf.RoundToInt(FaithAffairs.SectYear(realm)),
            ["causes"] = new JArray(Cause("famine", "wheat", famine, rules.sect_famine), Cause("tax", "money_bag", tax, rules.sect_tax), Cause("unrest", "houses", unrest, rules.sect_unrest))
        };
        if (sect == null)
        {
            json["who"] = HeadJson(realm, realm.religion);
            json["say"] = LM.Get(famine || tax || unrest ? "tfa_say_sect_brew" : "tfa_say_sect_none");
            json["mood"] = LM.Get(famine || tax || unrest ? "tfa_mood_worry" : "tfa_mood_calm");
            return json;
        }
        int stage = Math.Min(3, FaithAffairsRules.SectStage(rules, sect.momentum));
        City home = World.world.cities.get(sect.city);
        string bar = FaithBar(seat);
        JObject Act(string id, string icon) => FaithAct(id, icon, LM.Get("tfa_s_" + id), bar ?? FaithOff(realm, FaithAffairs.SectBlocker(realm, id), id));
        JObject relief = Act("relief", "wheat"), seal = Act("seal", "seal"), spy = Act("spy", "eye"), arrest = Act("arrest", "swords");
        relief["money"] = -FaithAffairs.ReliefCost(realm);
        relief["v"] = -Mathf.RoundToInt(rules.relief);
        seal["mission"] = Mathf.RoundToInt(rules.seal_mission * 100f);
        spy["money"] = -FaithAffairs.SpyCost(realm);
        spy["odds"] = Mathf.RoundToInt(rules.spy_odds * 100f);
        arrest["v"] = -Mathf.RoundToInt(rules.arrest);
        arrest["revolt"] = Mathf.RoundToInt(FaithAffairs.ArrestRevolt(sect) * 100f);
        json["name"] = sect.name;
        json["town"] = home?.data == null ? "" : home.GetCityName();
        json["stage"] = stage;
        json["v"] = Mathf.RoundToInt(sect.momentum);
        json["who"] = new JObject
        {
            ["name"] = sect.leader ?? "", ["title"] = LM.Get("tfa_sect_head"), ["kin"] = "sect" + realm.id + "-" + sect.since, ["look"] = LookText(true, 36, "commoner", realm)
        };
        json["say"] = LM.Get("tfa_say_sect_" + stage);
        json["mood"] = LM.Get("tfa_mood_sect_" + stage);
        // 探明了：还有几个月起事(还没到线的说还没定)
        if (sect.known) json["known"] = sect.rise < 0 ? LM.Get("tfa_known_none") : DipF("tfa_known", Math.Max(1, sect.rise - MonthNow()));
        json["acts"] = new JArray(relief, seal, spy, arrest);
        return json;
    }

    // ───────── ⑤ 殿前辩经 ─────────
    private static JObject DebateJson(Seat seat)
    {
        Kingdom realm = seat.Realm;
        FaithAffairsConfig rules = FaithAffairsRules.Config;
        FaithDebate debate = FaithAffairs.Peek(realm)?.debate;
        string bar = FaithBar(seat);
        var json = new JObject { ["rounds"] = new JArray(rules.debate_rounds.Select(id => LM.Get("tfa_round_" + id))), ["mission"] = Mathf.RoundToInt(rules.debate_mission * 100f), ["towns"] = rules.debate_towns };
        Religion a = debate == null ? null : FaithAffairs.ReligionBy(debate.a), b = debate == null ? null : FaithAffairs.ReligionBy(debate.b);
        if (a == null || b == null)
        {
            json["who"] = HeadJson(realm, realm.religion);
            json["say"] = LM.Get("tfa_say_debate_open");
            json["off"] = bar ?? FaithOff(realm, FaithAffairs.DebateBlocker(realm), "debate");
            json["cost"] = FaithAffairs.DebateCost(realm);
            json["rivals"] = new JArray(FaithAffairs.Rivals(realm).Select(other =>
            {
                JObject row = FaithOf(other);
                row["v"] = Mathf.RoundToInt(FaithAffairs.Share(realm, other) * 100f);
                row["title"] = LM.Get("tfa_head_" + ReligionFaith.Of(other));
                return row;
            }));
            return json;
        }
        string round = FaithAffairs.DebateRoundName(debate);
        int wonA = debate.results.Count(result => result > 0), wonB = debate.results.Count - wonA;
        bool alike = HeadRole(ReligionFaith.Of(a), false) == HeadRole(ReligionFaith.Of(b), false);
        JObject Side(Religion religion, string name, int wit, int won, string kin)
        {
            JObject side = FaithOf(religion);
            FaithType type = ReligionFaith.Of(religion);
            side["who"] = new JObject
            {
                ["name"] = name ?? "", ["title"] = LM.Get("tfa_head_" + type), ["kin"] = kin + debate.a + "-" + debate.b + "-" + wit,
                ["look"] = LookText(true, 40 + wit / 4, HeadRole(type, religion == b && alike && FaithAffairs.HostOf(realm, b) == realm), FaithAffairs.HostOf(realm, religion))
            };
            side["wit"] = wit;
            side["won"] = won;
            return side;
        }
        int odds = Mathf.RoundToInt(FaithAffairs.DebateOdds(debate, 0f) * 100f);
        bool second = debate.results.Count % 2 == 1;
        json["stage"] = debate.results.Count;
        json["a"] = Side(a, debate.name_a, debate.wit_a, wonA, "da");
        json["b"] = Side(b, debate.name_b, debate.wit_b, wonB, "db");
        json["odds"] = odds;
        json["turn"] = second ? "b" : "a";
        json["say"] = FaithWords("say_debate_" + round, second ? b : a);
        json["help"] = Mathf.RoundToInt(rules.debate_help * 100f);
        json["op"] = rules.debate_goodwill;
        json["mandate"] = debate.results.Count == 0 && FaithAffairs.OwnEmpire(realm) != null ? rules.debate_mandate : 0;
        json["off"] = bar;
        json["honourOff"] = bar ?? FaithOff(realm, FaithAffairs.HonourBlocker(realm, b), "dual");
        return json;
    }

    // ───────── ⑧ 改奉国教 ─────────
    private static JObject ConvertJson(Seat seat, string pick)
    {
        Kingdom realm = seat.Realm;
        FaithAffairsConfig rules = FaithAffairsRules.Config;
        Religion own = realm.hasReligion() ? realm.religion : null;
        FaithRealm book = FaithAffairs.Peek(realm);
        string bar = FaithBar(seat);
        List<(Religion religion, float share, int cities)> shares = FaithAffairs.Shares(realm);
        List<Religion> choices = FaithAffairs.Choices(realm);
        Religion chosen = choices.FirstOrDefault(item => item.data.id.ToString() == pick) ?? choices.FirstOrDefault(item => FaithAffairs.ConvertBlocker(realm, item) == null) ?? choices.FirstOrDefault();
        float ShareOf(Religion religion) => shares.FirstOrDefault(item => item.religion == religion).share;
        var json = new JObject
        {
            ["choices"] = new JArray(choices.Select(item =>
            {
                JObject row = FaithOf(item);
                row["v"] = Mathf.RoundToInt(ShareOf(item) * 100f);
                row["near"] = FaithAffairs.Friends(realm, item).Count;
                return row;
            })),
            ["foundOff"] = own == null ? null : bar ?? FaithOff(realm, FaithAffairs.FoundBlocker(realm)), ["foundMandate"] = rules.found_mandate
        };
        json["who"] = own != null ? HeadJson(realm, own) : chosen != null ? HeadJson(realm, chosen) : null;
        json["say"] = own == null ? LM.Get("tfa_say_convert_none") : FaithWords("say_convert", own);
        if (chosen == null) return json;
        bool prince = FaithAffairs.PrinceReady(realm, chosen), sworn = book?.prince_faith == chosen.data.id;
        float share = ShareOf(chosen);
        int loss = FaithAffairs.ConvertLoss(realm, chosen);
        float revolt = own == null ? 0f : FaithAffairs.ConvertRevolt(realm, chosen);
        int oldTowns = own == null ? 0 : realm.cities.Count(city => city != realm.capital && city.hasReligion() && city.religion == own);
        json["guest"] = own == null ? null : HeadJson(FaithAffairs.HostOf(realm, chosen), chosen, FaithAffairs.HostOf(realm, chosen) == realm && HeadRole(ReligionFaith.Of(own), false) == HeadRole(ReligionFaith.Of(chosen), false));
        json["pick"] = chosen.data.id.ToString();
        json["pickName"] = TerminalIntel.Strip(chosen.name ?? "");
        json["share"] = Mathf.RoundToInt(share * 100f);
        json["friends"] = FaithAffairs.Friends(realm, chosen).Count;
        json["foes"] = own == null ? 0 : FaithAffairs.Friends(realm, own).Count;
        json["op"] = rules.convert_goodwill;
        json["eased"] = shares.Where(item => item.religion == chosen).Sum(item => item.cities);
        json["loss"] = FaithAffairs.OwnEmpire(realm) == null ? 0 : loss;
        json["revolt"] = Mathf.RoundToInt(revolt * 100f);
        json["oldTowns"] = oldTowns;
        json["off"] = bar ?? FaithOff(realm, FaithAffairs.ConvertBlocker(realm, chosen));
        if (own == null) return json;
        JObject vow = FaithAct("prince", "people", FaithWords("c_prince", chosen), bar ?? (sworn ? null : FaithOff(realm, FaithAffairs.PrinceBlocker(realm, chosen))));
        vow["on"] = sworn;
        vow["ready"] = prince;
        vow["left"] = sworn ? Math.Max(0, (rules.prince_months - (MonthNow() - book.prince_at) + 11) / 12) : rules.prince_months / 12;
        JObject honour = FaithAct("honour", "hands", LM.Get("tfa_c_honour"), bar ?? FaithOff(realm, FaithAffairs.HonourBlocker(realm, chosen), "dual"));
        honour["on"] = FaithAffairs.Honoured(realm, chosen);
        json["acts"] = new JArray(vow, honour);
        return json;
    }

    // ───────── 发令 ─────────
    private static bool FaithDecree(Seat seat, string id, string target, string choice)
    {
        if (id == null || !id.StartsWith("fai:", StringComparison.Ordinal)) return false;
        if (!seat.Held || !WorldReady() || !Standing(seat.Realm)) return true;
        Kingdom realm = seat.Realm;
        string what = id.Substring(4);
        if (FaithBar(seat) is { } bar)
        {
            DipNote(seat, bar, false);
            return true;
        }
        Religion faith = long.TryParse(target, out long number) ? FaithAffairs.ReligionBy(number) : null;
        // 改奉、立国教之外的都要先有国教
        if (!realm.hasReligion() && what != "convert")
        {
            DipNote(seat, LM.Get("tfa_off_nofaith"), false);
            return true;
        }
        if (SeeDecree(seat, what, target, choice)) return true;
        void Tell(string off, string wait, string done, params object[] args) => DipNote(seat, off != null ? FaithOff(realm, off, wait) : DipF(done, args), off == null);
        string Name(Religion religion) => TerminalIntel.Strip(religion?.name ?? "");
        switch (what)
        {
            case "policy":
                Tell(FaithAffairs.SetPolicy(realm, target), "policy", "tfa_r_policy_" + target);
                break;
            case "work":
                bool stopping = target == "ordain" && FaithAffairs.Peek(realm)?.ordain == true;
                Tell(FaithAffairs.Work(realm, target), target, stopping ? "tfa_r_ordain_stop" : "tfa_r_" + target);
                break;
            case "town":
            {
                City city = number > 0 ? World.world.cities.get(number) : null;
                if (city?.data == null || city.isRekt()) break;
                string name = city.GetCityName(), old = Name(city.religion);
                (string off, string end) = FaithAffairs.TownAct(realm, city, choice);
                Tell(off, choice + number, $"tfa_r_t_{choice}_{end}", name, old);
                if (off == null && end is "lost" or "revolt") seat.DipNoteOk = false;
                break;
            }
            case "translate":
                bool off0 = faith != null && FaithAffairs.Peek(realm)?.translate == faith.data.id;
                Tell(FaithAffairs.Translate(realm, faith), null, off0 ? "tfa_r_translate_stop" : "tfa_r_translate", Name(faith));
                break;
            case "absorb":
            {
                ReligionTenetDef def = ReligionTenets.Def(choice);
                string tenet = def == null ? "" : SyncretismSystem.TenetName(choice, def.kind == ReligionTenets.KindSaint ? ReligionSphere.SphereOf(faith) : "");
                Tell(FaithAffairs.Absorb(realm, faith, choice), "absorb", "tfa_r_absorb", tenet);
                break;
            }
            case "denounce":
                Tell(FaithAffairs.Denounce(realm, faith), "denounce", "tfa_r_denounce", Name(faith));
                break;
            case "sect":
            {
                string sect = FaithAffairs.Peek(realm)?.sect?.name ?? "";
                (string off, string end) = FaithAffairs.SectAct(realm, target);
                Tell(off, target, $"tfa_r_s_{target}_{end}", sect);
                if (off == null && end is "lost" or "revolt") seat.DipNoteOk = false;
                break;
            }
            case "debate":
                Tell(FaithAffairs.OpenDebate(realm, faith), "debate", "tfa_r_debate", Name(faith));
                break;
            case "round":
            {
                FaithDebate debate = FaithAffairs.Peek(realm)?.debate;
                string a = Name(FaithAffairs.ReligionBy(debate?.a ?? -1L)), b = Name(FaithAffairs.ReligionBy(debate?.b ?? -1L));
                (string off, int round, int end, Religion winner) = FaithAffairs.DebateRound(realm, target);
                if (end == 0) Tell(off, null, "tfa_r_round", round > 0 ? a : b);
                else Tell(off, null, winner == realm.religion ? "tfa_r_debate_won" : "tfa_r_debate_lost", Name(winner));
                break;
            }
            case "honour":
                bool ending = FaithAffairs.Honoured(realm, faith);
                Tell(FaithAffairs.Honour(realm, faith), "dual", ending ? "tfa_r_honour_stop" : "tfa_r_honour", Name(realm.religion), Name(faith));
                break;
            case "prince":
                Tell(FaithAffairs.Prince(realm, faith), null, "tfa_r_prince", Name(faith));
                break;
            case "convert":
            {
                (string off, int _, int risen) = FaithAffairs.Convert(realm, faith);
                Tell(off, null, risen > 0 ? "tfa_r_convert_risen" : "tfa_r_convert", Name(faith), risen);
                break;
            }
            case "found":
                Tell(FaithAffairs.Found(realm), null, "tfa_r_found", Name(realm.religion));
                break;
        }
        seat.NextState = 0f;
        return true;
    }
}
