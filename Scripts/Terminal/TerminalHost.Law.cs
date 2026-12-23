using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.GeneralSystems.EmpireLaw;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EmpireCraft.Scripts.Terminal;

// 律法与量刑天平(用户 2026-12-08 要把游戏里的律法页、量刑天平搬到手机，并且"按手机竖屏交互的逻辑去做"，参考稿用户认可)：
//   · 国势里的律法一节只放一屏总览(state["law"])：宽严刻度、司法、在押、上次大赦，四个入口——量刑天平、近来卷宗、现行律条、在押之人；
//   · 点入口推进到二级页(/api/law，点进去才要)：
//       scale     本朝要人若论寻常罪名的天平读数(照 LawPanel.RenderScaleBoard 的名单)，按身份筛；
//       person    一人的天平：两边砝码、若论罪加减几等、规矩、名望、在押与前科；席位对要人可降罪(照政令里的 charge)，
//                 管理员另有神力(添罪名、保释、自定砝码、当场开审，同游戏里人物页的神力)；
//       laws      现行律条按门类折叠，原刑→今刑与缘由、律文点开看；八议、死刑、刑制三格；
//       cases     近来卷宗，点开看案由、量刑说明与当时的天平；
//       prisoners 在押之人，点人看他的天平。
// 律法页在 Scripts/UI 下(独立核心不编)，这里照它的口径自己取数，字用游戏已有的 LM 键。
// 范围：论处的主体(帝国之内是帝国核心国，见 EmpireLawSystem.RealmKingdom)连各成员国；席位看本国这一份，管理员点哪国看哪国。
// 未发之罪是秘密：只有管理员(神力)看得到
public static partial class TerminalHost
{
    private static readonly HashSet<string> LawPages = new() { "hub", "scale", "person", "laws", "cases", "prisoners" };
    private static readonly ConcurrentDictionary<string, bool> LawWant = new();
    private static readonly ConcurrentDictionary<string, string> LawReady = new();
    private static readonly Dictionary<long, (float at, JObject hub)> LawHubCache = new();
    private const int LawBoardRows = 40, LawCaseRows = 30, LawPrisonRows = 40;
    private const float LawHubSeconds = 4f;

    // ───────── 网络线程 ─────────
    private static TerminalServer.Reply LawReply(Seat seat, string body, bool god)
    {
        string page = Field(body, "page") ?? "scale";
        string who = Field(body, "who") ?? "";
        string act = god ? Field(body, "act") : null;
        long.TryParse(Field(body, "kingdom"), out long kingdomId);
        if (!god) kingdomId = 0;
        if (!LawPages.Contains(page)) return TerminalServer.Reply.Error(400, "bad_request");
        // 神力：排进主线程去办，办完把这人的那一页作废，手机再要就是新的
        if (!string.IsNullOrEmpty(act))
        {
            Commands.Enqueue(() =>
            {
                try
                {
                    LawDivine(who, act);
                }
                catch (Exception exception)
                {
                    NeoModLoader.services.LogService.LogWarning($"[EmpireCraft][终端] 律法神力出错: {exception.Message}");
                }
            });
            return TerminalServer.Reply.Json("{\"ok\":true}");
        }
        string key = seat.Token + "|" + kingdomId + "|" + page + "|" + who;
        if (LawReady.TryRemove(key, out string built)) return TerminalServer.Reply.Json(built);
        if (LawWant.Count < 32 && LawWant.TryAdd(key, true))
            Commands.Enqueue(() =>
            {
                LawWant.TryRemove(key, out _);
                if (LawReady.Count > 64) LawReady.Clear();
                try
                {
                    LawReady[key] = LawPage(seat, god, kingdomId, page, who).ToString(Newtonsoft.Json.Formatting.None);
                }
                catch (Exception exception)
                {
                    NeoModLoader.services.LogService.LogWarning($"[EmpireCraft][终端] 备律法页出错: {exception.Message}");
                    LawReady[key] = new JObject { ["ready"] = true, ["gone"] = true, ["note"] = LM.Get("kov_gone") }.ToString(Newtonsoft.Json.Formatting.None);
                }
            });
        return TerminalServer.Reply.Json("{\"ready\":false}");
    }

    // ───────── 主线程：取数的小工具 ─────────
    private static bool LawAlive(Kingdom kingdom) => kingdom?.data != null && !kingdom.isRekt();

    // 论处的范围：本国连帝国各成员国
    private static HashSet<Kingdom> LawScope(Kingdom realm)
    {
        var scope = new HashSet<Kingdom> { realm };
        Empire empire = EmpireLawSystem.RealmEmpire(realm);
        if (empire?.kingdoms_list != null)
            foreach (Kingdom member in empire.kingdoms_list)
                if (LawAlive(member)) scope.Add(member);
        return scope;
    }

    // 人的编号：单位编号_族谱编号(两样都记，有实体的、虚拟族人、故人都找得回)
    private static string LawWho(PersonView person) =>
        (person.Body?.data?.id ?? (person.Identity != null && person.Identity.actor_id > 0 ? person.Identity.actor_id : person.Id)) + "_" +
        (person.Identity?.id ?? -1L);

    private static string LawWho(long actorId, long identityId) => actorId + "_" + identityId;

    private static PersonView LawPerson(string who)
    {
        string[] parts = (who ?? "").Split('_');
        if (parts.Length != 2 || !long.TryParse(parts[0], out long actorId) || !long.TryParse(parts[1], out long identityId)) return default;
        return PersonView.Of(actorId, identityId);
    }

    private static string LawSigned(float value) => (value >= 0f ? "+" : "") + value.ToString("0.00");

    private static string LawStanceTone(LawStanceTier tier) => tier == LawStanceTier.严苛 ? "b" : tier == LawStanceTier.宽仁 ? "g" : "m";

    private static string LawShiftTone(int shift) => shift > 0 ? "b" : shift < 0 ? "g" : "m";

    private static bool LawLethal(PunishmentLevel punishment) => punishment == PunishmentLevel.死刑 || punishment == PunishmentLevel.夷三族;

    private static string LawSep => LM.Has("law_list_separator") ? LM.Get("law_list_separator") : ", ";

    private static string LawYear(double timestamp, string date) =>
        timestamp >= 0d ? string.Format(LM.Get("clan_lineage_year"), Date.getYear(timestamp)) : date ?? "";

    private static string LawAgo(double timestamp)
    {
        if (timestamp < 0d || World.world == null) return "";
        int years = Date.getYearsSince(timestamp);
        return years <= 0 ? LM.Get("law_this_year") : string.Format(LM.Get("law_years_ago"), years);
    }

    private static int LawYearsLeft(LawImprisonment imprisonment) =>
        imprisonment == null ? 0 : Mathf.Max(1, imprisonment.years - Date.getYearsSince(imprisonment.since));

    private static string LawCategoryName(LawCategory category)
    {
        string key = "law_category_" + category;
        return LM.Has(key) ? LM.Get(key) : category.ToString();
    }

    // 全境在押的人：本国与(帝国之内)各成员国的狱中，新下狱的在前
    private static List<PersonalClanIdentity> LawPrisoners(Kingdom realm)
    {
        var result = new List<PersonalClanIdentity>();
        var seen = new HashSet<long>();
        foreach (Kingdom kingdom in LawScope(realm))
        foreach (PersonalClanIdentity person in EmpireLawSystem.GetPrisoners(kingdom))
            if (person != null && seen.Add(person.id)) result.Add(person);
        return result.OrderByDescending(person => person.law_imprisonment?.since ?? -1d).ToList();
    }

    // 天平的两边(砝码一项一行)与读数
    private static JObject LawScaleJson(List<LawFactor> guilt, List<LawFactor> mercy, float guiltWeight, float mercyWeight, int shift, bool ignored)
    {
        JArray Side(List<LawFactor> factors)
        {
            var list = new JArray();
            foreach (LawFactor factor in factors ?? new List<LawFactor>())
                list.Add(new JObject { ["label"] = TerminalIntel.Strip(factor.Label), ["v"] = Math.Round(factor.Value, 2) });
            return list;
        }
        return new JObject
        {
            ["g"] = Math.Round(guiltWeight, 2), ["m"] = Math.Round(mercyWeight, 2), ["shift"] = shift,
            ["v"] = TerminalIntel.Strip(EmpireLawSystem.ShiftText(shift)), ["tone"] = LawShiftTone(shift), ["ignored"] = ignored,
            ["guilt"] = Side(guilt), ["mercy"] = Side(mercy)
        };
    }

    private static JObject LawScaleJson(SentencingScaleInfo info) =>
        LawScaleJson(info.Guilt, info.Mercy, info.GuiltWeight, info.MercyWeight, info.Shift, info.MercyIgnored);

    // ───────── 国势里的总览(随 state 发，几秒算一回) ─────────
    private static JObject LawHubJson(Seat seat)
    {
        Kingdom realm = seat.Realm == null ? null : EmpireLawSystem.RealmKingdom(seat.Realm);
        if (!LawAlive(realm)) return null;
        float now = Time.realtimeSinceStartup;
        if (LawHubCache.TryGetValue(realm.id, out var cached) && now - cached.at < LawHubSeconds) return cached.hub;
        JObject hub = LawHub(realm);
        if (LawHubCache.Count > 64) LawHubCache.Clear();
        LawHubCache[realm.id] = (now, hub);
        return hub;
    }

    private static JObject LawHub(Kingdom realm)
    {
        LawStanceInfo stance = EmpireLawSystem.GetLawStance(realm, true);
        JudicialStrengthInfo judicial = EmpireLawSystem.GetJudicialStrength(realm, true);
        List<EffectiveLawInfo> laws = EmpireLawSystem.GetEffectiveLaws(realm);
        List<PersonalClanIdentity> prisoners = LawPrisoners(realm);

        // 宽严：刻度与后果(犯罪多少、天平上压哪边)，构成点开看
        var effect = new List<string> { string.Format(LM.Get("law_tip_crime_rate"), stance.CrimeRateFactor.ToString("0.00")) };
        if (stance.Severity > 0.001f) effect.Add(string.Format(LM.Get("law_tip_shift_harsh"), SentencingScale.HarshFactor(stance.Severity).ToString("0.00")));
        else if (stance.Severity < -0.001f) effect.Add(string.Format(LM.Get("law_tip_shift_lenient"), SentencingScale.LenientFactor(stance.Severity).ToString("0.00")));
        var why = stance.Breakdown.Select(factor => $"{TerminalIntel.Strip(factor.Label)}  {LawSigned(factor.Value)}").ToList();
        if (why.Count == 0) why.Add(LM.Get("law_tip_stance_none"));
        why.Add(string.Format(LM.Get("law_tip_fine_prison"), stance.FineFactor.ToString("0.00"), stance.PrisonFactor.ToString("0.00")));
        if (stance.AmnestyChance > 0f) why.Add(string.Format(LM.Get("law_tip_amnesty_chance"), $"{stance.AmnestyChance:P0}"));
        if (stance.Tier == LawStanceTier.严苛) why.Add(LM.Get("law_tip_harsh_note"));

        double amnesty = EmpireLawSystem.GetLastAmnesty(realm);
        bool amnestied = amnesty >= 0d && World.world.getCurWorldTime() >= amnesty;
        string judicialWhy = string.Join("\n", judicial.Breakdown.Select(factor => $"{TerminalIntel.Strip(factor.Label)}  ×{factor.Value:0.00}")
            .Concat(new[] { LM.Get("law_tip_judicial_note") }));
        var tiles = new JArray
        {
            new JObject
            {
                ["label"] = LM.Get("law_kpi_judicial"), ["value"] = $"×{judicial.Factor:0.00}",
                ["tone"] = judicial.Factor >= 1.05f ? "g" : judicial.Factor < 0.85f ? "a" : "o", ["why"] = judicialWhy
            },
            new JObject
            {
                ["label"] = LM.Get("law_kpi_prisoners"), ["value"] = string.Format(LM.Get("law_people_count"), prisoners.Count),
                ["tone"] = prisoners.Count > 0 ? "a" : "m"
            },
            new JObject
            {
                ["label"] = LM.Get("law_kpi_amnesty"), ["value"] = amnestied ? LawAgo(amnesty) : LM.Get("law_amnesty_never"),
                ["tone"] = amnestied ? "o" : "m", ["why"] = (amnestied ? Date.getDate(amnesty) + "\n" : "") + LM.Get("law_tip_amnesty_note")
            }
        };

        // 四个入口的小字
        LawCaseRecord last = EmpireLawSystem.GetRealmRecentCases(realm, 1).FirstOrDefault();
        string peek = last == null ? LM.Get("law_cases_none") : LawCasePeek(last);
        int grave = laws.Count(item => item.Grave), changed = laws.Count(item => item.AdaptationNotes != null && item.AdaptationNotes.Count > 0);
        int graveHeld = prisoners.Count(person => person.law_imprisonment?.grave == true);
        var go = new JArray
        {
            new JObject { ["id"] = "scale", ["label"] = LM.Get("empire_law_scale"), ["icon"] = "scale" },
            new JObject { ["id"] = "cases", ["label"] = LM.Get("law_card_cases"), ["sub"] = peek, ["peek"] = last != null, ["icon"] = "cases" },
            new JObject
            {
                ["id"] = "laws", ["label"] = LM.Get("law_card_laws"), ["n"] = laws.Count, ["grave"] = grave, ["changed"] = changed, ["icon"] = "laws",
                ["sub"] = laws.Count == 0 ? LM.Get("law_laws_none") : string.Format(LM.Get("law_laws_header"), laws.Count, grave)
            },
            new JObject
            {
                ["id"] = "prisoners", ["label"] = LM.Get("law_card_prisoners"), ["n"] = prisoners.Count, ["graveHeld"] = graveHeld, ["icon"] = "prison",
                ["sub"] = prisoners.Count == 0 ? LM.Get("law_prisoners_none") : string.Format(LM.Get("law_people_count"), prisoners.Count)
            }
        };

        // 断案的人：司法官(点人看他的天平)；没有司法官的由君主亲断
        var judges = new JArray();
        if (judicial.HasJudicialOffices)
            foreach (JudicialOfficeInfo office in judicial.Offices)
            {
                PersonView holder = office.Person;
                var row = new JObject
                {
                    ["post"] = TerminalIntel.Strip(office.Office?.GetName() ?? "?"),
                    ["name"] = holder.Alive ? holder.Name : LM.Get("law_office_vacant"),
                    ["tone"] = !holder.Alive ? "m" : office.Score >= 0.7f ? "g" : office.Score >= 0.45f ? "o" : "a"
                };
                if (holder.Alive) row["who"] = LawWho(holder);
                judges.Add(row);
            }
        else
        {
            judges.Add(new JObject
            {
                ["post"] = LM.Get("law_judge_label"),
                ["name"] = TerminalIntel.Strip(judicial.Breakdown.Count > 0 ? judicial.Breakdown[0].Label : LM.Get("law_judicial_none")), ["tone"] = "m"
            });
        }

        var hub = new JObject
        {
            ["kingdom"] = realm.id.ToString(), ["name"] = NameOf(realm),
            ["stance"] = new JObject
            {
                ["v"] = Math.Round(Mathf.Clamp(stance.Severity, -1f, 1f), 2), ["name"] = EmpireLawSystem.GetStanceName(stance.Tier),
                ["signed"] = LawSigned(stance.Severity), ["tone"] = LawStanceTone(stance.Tier), ["line"] = string.Join(" · ", effect),
                ["why"] = string.Join("\n", why)
            },
            ["tiles"] = tiles, ["go"] = go, ["judges"] = judges
        };
        if (!EmpireLawSystem.Enabled) hub["off"] = LM.Get("law_off_hint");
        return hub;
    }

    // 卷宗一句话：几年前 · 人犯 · 罪名 · 结果 刑罚
    private static string LawCasePeek(LawCaseRecord record)
    {
        bool amnesty = record.outcome == LawCaseOutcome.大赦;
        if (amnesty) return LawAgo(record.timestamp) + " · " + TerminalIntel.Strip(string.Format(LM.Get("law_note_amnesty_released"), record.count));
        string crime = record.Crime is LawType type ? EmpireLawSystem.GetLawName(type) : "—";
        string sentence = EmpireLawSystem.GetPunishmentsText(record.punishments);
        return TerminalIntel.Strip(string.Join(" · ", new[] { LawAgo(record.timestamp), record.actor_name, crime,
            EmpireLawSystem.GetOutcomeName(record.outcome) + (string.IsNullOrEmpty(sentence) ? "" : " " + sentence) }.Where(part => !string.IsNullOrEmpty(part))));
    }

    // ───────── 二级页 ─────────
    private static JObject LawPage(Seat seat, bool god, long kingdomId, string page, string who)
    {
        Kingdom picked = god && kingdomId > 0 ? World.world?.kingdoms?.get(kingdomId) : seat.Realm;
        if (!WorldReady() || !LawAlive(picked) || !god && !seat.Held) return new JObject { ["ready"] = true, ["gone"] = true, ["note"] = LM.Get("kov_gone") };
        Kingdom realm = EmpireLawSystem.RealmKingdom(picked);
        if (!LawAlive(realm)) return new JObject { ["ready"] = true, ["gone"] = true, ["note"] = LM.Get("kov_gone") };
        JObject json = page switch
        {
            "person" => LawPersonPage(seat, god, realm, who),
            "laws" => LawLawsPage(realm),
            "cases" => LawCasesPage(realm),
            "prisoners" => LawPrisonPage(realm),
            "hub" => LawHub(realm),
            _ => LawBoardPage(realm)
        };
        json["ready"] = true;
        json["page"] = page;
        json["realm"] = NameOf(realm);
        return json;
    }

    // 量刑天平：要人名单
    private static JObject LawBoardPage(Kingdom realm)
    {
        var people = LawBoardPeople(realm);
        var list = new JArray();
        var filters = new Dictionary<string, (string label, int n)>();
        foreach ((PersonView person, string role, string kind, SentencingScaleInfo info) in people)
        {
            list.Add(new JObject
            {
                ["who"] = LawWho(person), ["name"] = person.Name, ["role"] = role, ["f"] = kind,
                ["rt"] = kind == "royal" ? "o" : kind == "fav" ? "i" : kind == "prison" ? "b" : "m",
                ["look"] = Look(person, realm), ["pid"] = Pid(person),
                ["g"] = Math.Round(info.GuiltWeight, 2), ["m"] = Math.Round(info.MercyWeight, 2), ["shift"] = info.Shift,
                ["v"] = TerminalIntel.Strip(EmpireLawSystem.ShiftText(info.Shift)), ["tone"] = LawShiftTone(info.Shift), ["ignored"] = info.MercyIgnored
            });
            filters[kind] = filters.TryGetValue(kind, out var had) ? (had.label, had.n + 1) : (LawKindLabel(kind, role), 1);
        }
        var chips = new JArray();
        foreach (string kind in new[] { "royal", "fav", "king", "official", "city", "noble", "prison", "other" })
            if (filters.TryGetValue(kind, out var entry)) chips.Add(new JObject { ["id"] = kind, ["label"] = entry.label, ["n"] = entry.n });
        return new JObject
        {
            ["title"] = LM.Get("empire_law_scale"), ["intro"] = LM.Get("law_scale_board_intro"),
            ["rules"] = new JArray(LM.Get("law_scale_rule_general"), LM.Get("law_scale_rule_royal"), LM.Get("law_scale_rule_heir")),
            ["filters"] = chips, ["people"] = list, ["none"] = LM.Get("law_scale_board_none")
        };
    }

    private static string LawKindLabel(string kind, string role) => kind switch
    {
        "royal" => LM.Get("law_scale_royal_kin"),
        "official" => LM.Get("law_scale_role_official"),
        "city" => LM.Get("law_scale_role_city"),
        "noble" => LM.Get("law_scale_role_noble"),
        "king" => LM.Get("law_scale_role_king"),
        "fav" => LM.Get("law_scale_role_favourite"),
        "prison" => LM.Get("law_person_imprisoned_tag"),
        _ => role
    };

    // 要人(照 LawPanel.ScaleBoardPeople)：本朝(帝国连同成员国)在世的成年人里，储君、宗室、宠臣、封君、官员、城主、有爵封的；君主本人不论。
    // 再加地图上没有实体的储君、宠臣、数据官员与城主，和辖内有未发之罪或在押的虚拟族人。情面最重(最动不得)的在前
    private static List<(PersonView person, string role, string kind, SentencingScaleInfo info)> LawBoardPeople(Kingdom realm)
    {
        var result = new List<(PersonView person, string role, string kind, SentencingScaleInfo info)>();
        if (World.world?.units == null) return result;
        Empire empire = EmpireLawSystem.RealmEmpire(realm);
        HashSet<Kingdom> kingdoms = LawScope(realm);
        // 君主本人不论(君主多半没有实体，按人认)
        PersonView lord = EmpireLawSystem.RealmRulerPerson(realm);
        Actor ruler = lord.Body;
        long lordId = lord.Exists ? lord.Id : -1L;
        Actor heir = realm.HasHeir() ? realm.GetHeir() : null;
        Actor favourite = empire != null ? FavouriteSystem.Of(empire) : null;
        foreach (Actor actor in World.world.units)
        {
            if (actor?.data == null || actor.isRekt() || !actor.isAlive() || !actor.isAdult() || actor == ruler || actor.IsWarMachine()) continue;
            if (actor.kingdom == null || !kingdoms.Contains(actor.kingdom) || lordId > 0 && actor.data.id == lordId) continue;
            bool royal = actor == heir || EmpireLawSystem.IsRoyalKin(actor, realm);
            bool dataLeader = PureMapMode.Enabled && !actor.isCityLeader() && actor.IsCityLeaderPerson();
            (string role, string kind) = actor == heir ? (LM.Get("law_scale_heir"), "royal")
                : actor == favourite ? (LM.Get("law_scale_role_favourite"), "fav")
                : actor.IsRulerPerson() ? (LM.Get("law_scale_role_king"), "king")
                : royal ? (LM.Get("law_scale_royal_kin"), "royal")
                : dataLeader ? (LM.Get("law_scale_role_city"), "city")
                : actor.IsOnOffice() ? (LM.Get("law_scale_role_official"), "official")
                : actor.isCityLeader() ? (LM.Get("law_scale_role_city"), "city")
                : actor.HasTitle() || actor.GetPeeragesLevel() != PeeragesLevel.peerages_6 ? (LM.Get("law_scale_role_noble"), "noble")
                : (null, null);
            if (role == null) continue;
            result.Add((PersonView.Of(actor), role, kind, EmpireLawSystem.GetScale(actor, actor.kingdom)));
        }
        PersonView virtualHeir = realm.GetHeirPerson();
        if (virtualHeir.Virtual && virtualHeir.Adult)
        {
            Kingdom heirKingdom = virtualHeir.Kingdom;
            if (heirKingdom == null || kingdoms.Contains(heirKingdom))
                result.Add((virtualHeir, LM.Get("law_scale_heir"), "royal", EmpireLawSystem.GetScale(virtualHeir, heirKingdom ?? realm)));
        }
        var listed = new HashSet<long>(result.Select(item => item.person.Id));
        void AddData(PersonView person, string role, string kind)
        {
            if (!person.Virtual || !person.Adult || person.Id <= 0 || person.Id == lordId || listed.Contains(person.Id)) return;
            Kingdom home = FactionPeople.KingdomOf(person);
            if (home != null && !kingdoms.Contains(home)) return;
            listed.Add(person.Id);
            result.Add((person, role, kind, EmpireLawSystem.GetScale(person, home ?? realm)));
        }
        (string role, string kind) DataRole(PersonView person) => EmpireLawSystem.IsRoyalKin(person, realm) ? (LM.Get("law_scale_royal_kin"), "royal")
            : person.IsCityLeader ? (LM.Get("law_scale_role_city"), "city") : (LM.Get("law_scale_role_official"), "official");
        if (empire != null)
        {
            AddData(FavouriteSystem.Person(empire), LM.Get("law_scale_role_favourite"), "fav");
            foreach (PersonView holder in FactionPeople.VirtualHolders(empire))
            {
                (string role, string kind) = DataRole(holder);
                AddData(holder, role, kind);
            }
        }
        foreach (Kingdom kingdom in kingdoms)
        foreach (City city in kingdom.cities ?? new List<City>())
        {
            PersonView governor = city.LeaderPerson();
            if (!governor.Virtual) continue;
            (string role, string kind) = DataRole(governor);
            AddData(governor, role, kind);
        }
        // 辖内有未发之罪或在押的虚拟族人
        PersonalClanIdentity heirIdentity = virtualHeir.Virtual ? virtualHeir.Identity : null;
        foreach (PersonalClanIdentity identity in SpecificClanManager._globalPersonLookup.Values)
        {
            if (identity == null || !identity.is_alive || !identity.is_virtual || identity.id == heirIdentity?.id ||
                identity.actor_id > 0 && listed.Contains(identity.actor_id)) continue;
            bool imprisoned = EmpireLawSystem.IsImprisoned(identity);
            if (!imprisoned && (identity.crime_records == null || identity.crime_records.Count == 0)) continue;
            if (!KinRoster.Virtual(identity)) continue;
            PersonView person = PersonView.Of(identity);
            if (lordId > 0 && person.Id == lordId) continue;
            Kingdom kingdom = person.Kingdom;
            if (kingdom == null || !kingdoms.Contains(kingdom) || !person.Adult) continue;
            if (!imprisoned && EmpireLawSystem.PendingCrimes(person).Count == 0) continue;
            (string role, string kind) = EmpireLawSystem.IsRoyalKin(person, realm) ? (LM.Get("law_scale_royal_kin"), "royal")
                : !string.IsNullOrWhiteSpace(identity.officeName) ? (LM.Get("law_scale_role_official"), "official")
                : EmpireLawSystem.VirtualPeerage(identity) != PeeragesLevel.peerages_6 || EmpireLawSystem.VirtualHasTitle(identity)
                    ? (LM.Get("law_scale_role_noble"), "noble")
                : imprisoned ? (LM.Get("law_person_imprisoned_tag"), "prison") : (RoyalStyle.PostOf(identity), "other");
            result.Add((person, role, kind, EmpireLawSystem.GetScale(person, kingdom)));
        }
        return result.OrderByDescending(item => item.info.MercyWeight / Mathf.Max(0.01f, item.info.GuiltWeight))
            .ThenByDescending(item => item.person.Renown).Take(LawBoardRows).ToList();
    }

    // 一人的天平
    private static JObject LawPersonPage(Seat seat, bool god, Kingdom realm, string who)
    {
        PersonView person = LawPerson(who);
        if (!person.Exists) return new JObject { ["gone"] = true, ["note"] = LM.Get("kov_gone") };
        Kingdom home = person.Alive ? FactionPeople.KingdomOf(person) ?? person.Kingdom : null;
        HashSet<Kingdom> scope = LawScope(realm);
        PersonalClanIdentity identity = person.Identity;
        // 席位只看本朝辖内的人；在本朝狱里的、本朝卷宗里的故人也看得(他们的家可能已不在本朝)
        bool ours = home != null && scope.Contains(home) ||
                    identity?.law_imprisonment != null && scope.Any(kingdom => kingdom.id == identity.law_imprisonment.kingdom_id);
        if (!god && !ours && person.Alive) return new JObject { ["gone"] = true, ["note"] = LM.Get("kov_gone") };

        var json = new JObject
        {
            ["who"] = who, ["name"] = person.Name, ["look"] = Look(person, home ?? realm), ["pid"] = Pid(person), ["alive"] = person.Alive
        };
        if (identity?._specificClan != null) json["clan"] = identity.id.ToString();
        if (home != null && home != realm) json["home"] = NameOf(home);

        // 在押与前科
        if (identity != null)
        {
            LawImprisonment imprisonment = person.Alive && EmpireLawSystem.IsImprisoned(identity) ? identity.law_imprisonment : null;
            if (imprisonment != null)
            {
                var parts = new List<string> { string.Format(LM.Get("law_person_imprisoned"), LawYearsLeft(imprisonment)) };
                if (imprisonment.law_type >= 0) parts.Add(EmpireLawSystem.GetLawName((LawType)imprisonment.law_type));
                Kingdom held = World.world.kingdoms.get(imprisonment.kingdom_id);
                if (LawAlive(held)) parts.Add(NameOf(held));
                json["prison"] = TerminalIntel.Strip(string.Join(" · ", parts));
                if (imprisonment.grave) json["prisonGrave"] = LM.Get("law_prisoner_grave");
            }
            var priors = new JArray();
            foreach (LawConvictionRecord record in EmpireLawSystem.GetConvictions(identity))
            {
                if (record == null) continue;
                Kingdom kingdom = World.world.kingdoms.get(record.kingdom_id);
                priors.Add(new JObject
                {
                    ["year"] = LawYear(record.timestamp, record.date), ["realm"] = LawAlive(kingdom) ? NameOf(kingdom) : TerminalIntel.Strip(record.kingdom_name ?? ""),
                    ["crime"] = record.Crime is LawType type ? TerminalIntel.Strip(EmpireLawSystem.GetLawName(type)) : "—",
                    ["grave"] = record.Crime is LawType grave && EmpireLawSystem.IsGraveCrime(grave),
                    ["sentence"] = TerminalIntel.Strip(EmpireLawSystem.GetPunishmentsText(record.punishments)),
                    ["outcome"] = TerminalIntel.Strip(EmpireLawSystem.GetOutcomeName(record.outcome))
                });
            }
            if (priors.Count > 0) json["priors"] = priors;
        }
        if (!person.Alive || !EmpireLawSystem.Enabled) return json;

        Kingdom court = home ?? realm;
        if (EmpireLawSystem.RealmRulerPerson(court) is { Exists: true } lord && lord.Id > 0 && lord.Id == person.Id)
        {
            json["exempt"] = LM.Get("law_scale_ruler_exempt");
            json["exemptNote"] = LM.Get("law_scale_ruler_note");
            return json;
        }
        SentencingScaleInfo info = EmpireLawSystem.GetScale(person, court);
        json["scale"] = LawScaleJson(info);
        var rules = new JArray();
        if (info.Tyrant) rules.Add(LM.Get("law_scale_rule_tyrant"));
        if (info.Royal) rules.Add(LM.Get(info.Heir ? "law_scale_rule_heir" : "law_scale_rule_royal"));
        rules.Add(LM.Get("law_scale_rule_general"));
        json["rules"] = rules;
        var renownParts = new List<(string key, int value)>();
        int income = RenownSystem.Income(person, renownParts);
        string sources = renownParts.Count == 0 ? LM.Get("renown_income_none")
            : string.Join(LawSep, renownParts.Select(part => $"{LM.Get(part.key)} {part.value}"));
        json["renown"] = TerminalIntel.Strip(string.Format(LM.Get("renown_income_line"), person.Renown, income, sources));

        // 席位：本朝要人可降罪(照政令里的 charge，罪名同政令那几条)
        if (!god && seat.Held && Notables(seat).Any(found => found.person.Id == person.Id))
        {
            var charges = new JArray();
            foreach (LawType charge in Charges)
                charges.Add(new JObject { ["id"] = charge.ToString(), ["name"] = TerminalIntel.Strip(EmpireLawSystem.GetLawName(charge)) });
            json["charge"] = new JObject { ["target"] = person.Id.ToString(), ["list"] = charges };
        }
        if (god) json["divine"] = LawDivineJson(person);
        return json;
    }

    // 神力(同游戏人物页的神力卡)：未发之罪、添罪名、保释、自定砝码、当场开审
    private static JObject LawDivineJson(PersonView person)
    {
        List<CrimeRecord> pending = EmpireLawSystem.PendingCrimes(person);
        var crimes = new JArray();
        foreach (LawType type in EmpireLawSystem.AddableCrimes(person))
            crimes.Add(new JObject
            {
                ["id"] = "crime:" + type, ["label"] = TerminalIntel.Strip(EmpireLawSystem.GetLawName(type)),
                ["on"] = pending.Any(record => record.law_type == (int)type)
            });
        LawBail bail = person.Identity?.law_bail;
        string state = bail == null ? LM.Get("law_divine_bail_none") : bail.revoked ? LM.Get("law_divine_bail_revoked")
            : string.Join(LawSep, bail.conditions.Select(condition => LawBailText(person, bail, condition)));
        var bails = new JArray();
        foreach (string condition in EmpireLawSystem.BailConditions)
        {
            bool on = bail?.conditions?.Contains(condition) == true;
            string reason = on ? null : EmpireLawSystem.CannotBail(person, condition);
            var chip = new JObject { ["id"] = "bail:" + condition, ["label"] = TerminalIntel.Strip(LawBailText(person, bail, condition)), ["on"] = on };
            if (reason != null) chip["off"] = LM.Get(reason);
            bails.Add(chip);
        }
        if (bail != null) bails.Add(new JObject { ["id"] = "unbail", ["label"] = LM.Get("law_bail_revoke"), ["on"] = false, ["tone"] = "b" });
        JArray Weights(string[] keys)
        {
            var list = new JArray();
            foreach (string key in keys)
            {
                float current = EmpireLawSystem.CustomWeight(person, key);
                bool on = Mathf.Abs(current - 1f) > 0.001f;
                list.Add(new JObject
                {
                    ["id"] = "weight:" + key, ["label"] = LM.Get("law_custom_" + key), ["on"] = on, ["v"] = on ? $"×{current:0.##}" : ""
                });
            }
            return list;
        }
        return new JObject
        {
            ["hint"] = LM.Get("law_divine_hint"),
            ["pending"] = pending.Count,
            ["pendingText"] = pending.Count == 0 ? "" : TerminalIntel.Strip(string.Format(LM.Get("law_divine_pending_list"), string.Join(LawSep,
                pending.Select(record => EmpireLawSystem.GetLawName((LawType)record.law_type) + (record.amount > 0 ? $"({record.amount})" : ""))))),
            ["pendingTitle"] = string.Format(LM.Get("law_divine_pending"), pending.Count),
            ["crimes"] = crimes, ["crimePick"] = LM.Get("law_divine_crime_pick"),
            ["bail"] = TerminalIntel.Strip(state), ["bailTone"] = bail?.revoked == true ? "b" : "m", ["bails"] = bails,
            ["custom"] = LM.Get("law_divine_custom"),
            ["guilt"] = Weights(EmpireLawSystem.CustomGuiltKeys), ["mercy"] = Weights(EmpireLawSystem.CustomMercyKeys),
            ["trial"] = TerminalIntel.Strip(string.Format(LM.Get("law_divine_trial"), pending.Count)),
            ["addCrime"] = LM.Get("law_divine_add_crime"), ["bailLabel"] = LM.Get("law_divine_bail")
        };
    }

    private static string LawBailText(PersonView person, LawBail bail, string condition) => condition switch
    {
        "bond" => string.Format(LM.Get("law_bail_bond"), bail?.bond > 0 ? bail.bond : EmpireLawSystem.BailBond),
        "guarantor" => string.Format(LM.Get("law_bail_guarantor"), bail != null && bail.guarantor >= 0
            ? SpecificClanManager.getPerson(bail.guarantor)?.name ?? ""
            : EmpireLawSystem.FindGuarantor(person)?.name ?? ""),
        _ => LM.Get("law_bail_" + condition)
    };

    // 神力落地(管理员)：添罪名、开审、保释、撤保、自定砝码换一档(×1.25 → ×1.5 → ×2 → 去掉)
    private static void LawDivine(string who, string act)
    {
        PersonView person = LawPerson(who);
        if (!WorldReady() || !person.Alive) return;
        foreach (string key in LawReady.Keys.Where(key => key.EndsWith("|person|" + who)).ToList()) LawReady.TryRemove(key, out _);
        LawHubCache.Clear();
        if (act == "trial")
        {
            EmpireLawSystem.GodTrial(person);
            return;
        }
        if (act == "unbail")
        {
            EmpireLawSystem.GodRevokeBail(person);
            return;
        }
        if (act.StartsWith("crime:") && Enum.TryParse(act.Substring(6), out LawType type))
        {
            if (EmpireLawSystem.AddableCrimes(person).Contains(type)) EmpireLawSystem.GodAddCrime(person, type);
            return;
        }
        if (act.StartsWith("bail:"))
        {
            string condition = act.Substring(5);
            if (EmpireLawSystem.BailConditions.Contains(condition)) EmpireLawSystem.GodBail(person, condition);
            return;
        }
        if (act.StartsWith("weight:"))
        {
            string key = act.Substring(7);
            bool guilt = EmpireLawSystem.CustomGuiltKeys.Contains(key);
            if (!guilt && !EmpireLawSystem.CustomMercyKeys.Contains(key)) return;
            float current = EmpireLawSystem.CustomWeight(person, key);
            float[] tiers = EmpireLawSystem.CustomFactors;
            int index = Array.FindIndex(tiers, tier => Mathf.Abs(tier - current) < 0.001f);
            float next = index < 0 ? tiers[0] : index + 1 < tiers.Length ? tiers[index + 1] : current;
            EmpireLawSystem.GodCustomWeight(person, key, guilt, next);
        }
    }

    // 现行律条：八议、死刑、刑制三格；按门类分组，每条现行刑罚(改过的记原刑与缘由)、律文
    private static JObject LawLawsPage(Kingdom realm)
    {
        bool modern = EmpireLawSystem.IsModernLaw(realm);
        bool abolish = modern && !EmpireLawSystem.KeepsDeathPenalty(realm);
        List<EffectiveLawInfo> laws = EmpireLawSystem.GetEffectiveLaws(realm);
        string culture = TechnologySystem.GetCultureOf(realm);
        string era = string.IsNullOrEmpty(culture) ? "" : TechnologySystem.GetEraName(culture);
        List<string> adaptations = laws.SelectMany(item => item.AdaptationNotes ?? new List<string>()).Distinct()
            .Select(EmpireLawSystem.FormatNote).Where(text => !string.IsNullOrEmpty(text)).ToList();
        var tiles = new JArray
        {
            new JObject
            {
                ["label"] = LM.Get("law_kpi_privilege"), ["value"] = LM.Get(modern ? "law_privilege_off" : "law_privilege_on"), ["tone"] = modern ? "m" : "o",
                ["why"] = LM.Get(modern ? "law_tip_privilege_modern" : "law_tip_privilege")
            },
            new JObject
            {
                ["label"] = LM.Get("law_kpi_death"), ["value"] = LM.Get(abolish ? "law_death_abolished" : "law_death_kept"), ["tone"] = abolish ? "g" : "b",
                ["why"] = abolish ? string.Format(LM.Get("law_tip_death_abolished"), (EmpireLawSystem.Eras ?? EmpireLawEraConfig.Defaults()).LifeImprisonmentYears)
                    : modern ? LM.Get("law_tip_death_kept_modern") : ""
            },
            new JObject
            {
                ["label"] = LM.Get("law_kpi_penal"), ["value"] = modern ? LM.Get("law_penal_modern") : string.IsNullOrWhiteSpace(era) ? LM.Get("law_penal_classic") : era,
                ["tone"] = modern ? "i" : "o", ["why"] = adaptations.Count > 0 ? string.Join("\n", adaptations.Select(TerminalIntel.Strip)) : LM.Get("law_penal_none_adapted")
            }
        };
        var groups = new JArray();
        foreach (IGrouping<LawCategory, EffectiveLawInfo> group in laws.GroupBy(item => item.Category).OrderBy(entry => (int)entry.Key))
        {
            var list = new JArray();
            foreach (EffectiveLawInfo law in group.OrderBy(item => (int)item.Type)) list.Add(LawRowJson(realm, law));
            groups.Add(new JObject { ["name"] = LawCategoryName(group.Key), ["laws"] = list, ["grave"] = group.Count(item => item.Grave) });
        }
        return new JObject
        {
            ["title"] = LM.Get("law_card_laws"), ["tiles"] = tiles, ["groups"] = groups, ["n"] = laws.Count,
            ["head"] = string.Format(LM.Get("law_laws_header"), laws.Count, laws.Count(item => item.Grave)), ["none"] = LM.Get("law_laws_none"),
            ["graveMark"] = LM.Get("law_grave_mark")
        };
    }

    // 一条律：现行刑罚拆成几段(改过的一段记原刑)、律文与改动缘由
    private static JObject LawRowJson(Kingdom realm, EffectiveLawInfo law)
    {
        var mapped = new List<(PunishmentLevel before, PunishmentLevel after, List<string> notes)>();
        foreach (PunishmentLevel punishment in law.BasePunishments ?? new List<PunishmentLevel>())
        {
            if (punishment == PunishmentLevel.无罪) continue;
            var notes = new List<string>();
            mapped.Add((punishment, EmpireLawSystem.AdaptPunishment(realm, punishment, notes), notes));
        }
        var effective = new HashSet<PunishmentLevel>((law.EffectivePunishments ?? new List<PunishmentLevel>()).Where(punishment => punishment != PunishmentLevel.无罪));
        var parts = new JArray();
        var why = new List<string>();
        bool changed = false;
        if (!string.IsNullOrWhiteSpace(law.Description)) why.Add(TerminalIntel.Strip(law.Description));
        if (mapped.Count == 0) parts.Add(new JObject { ["t"] = LM.Get("law_outcome_no_punishment") });
        else if (!effective.SetEquals(mapped.Select(item => item.after).Where(punishment => punishment != PunishmentLevel.无罪)))
        {
            // 对不上逐项的改法：整串原律 → 现行
            changed = true;
            parts.Add(new JObject
            {
                ["was"] = TerminalIntel.Strip(EmpireLawSystem.GetPunishmentsText(law.BasePunishments)),
                ["t"] = TerminalIntel.Strip(EmpireLawSystem.GetPunishmentsText(law.EffectivePunishments)), ["tone"] = "a"
            });
            why.AddRange((law.AdaptationNotes ?? new List<string>()).Select(EmpireLawSystem.FormatNote).Where(text => !string.IsNullOrEmpty(text)).Select(TerminalIntel.Strip));
        }
        else
        {
            var targets = new HashSet<PunishmentLevel>(mapped.Where(item => item.before != item.after).Select(item => item.after));
            var seen = new HashSet<string>();
            foreach ((PunishmentLevel before, PunishmentLevel after, List<string> notes) in mapped)
            {
                JObject part;
                if (before == after)
                {
                    if (targets.Contains(after)) continue;
                    part = new JObject { ["t"] = TerminalIntel.Strip(EmpireLawSystem.GetPunishmentName(after)) };
                    if (LawLethal(after)) part["tone"] = "b";
                }
                else
                {
                    changed = true;
                    string afterName = after == PunishmentLevel.无罪 ? LM.Get("law_outcome_no_punishment") : EmpireLawSystem.GetPunishmentName(after);
                    part = new JObject
                    {
                        ["was"] = TerminalIntel.Strip(EmpireLawSystem.GetPunishmentName(before)), ["t"] = TerminalIntel.Strip(afterName),
                        ["tone"] = LawLethal(after) ? "b" : "a"
                    };
                    why.Add(TerminalIntel.Strip(string.Format(LM.Get("law_tip_change"), EmpireLawSystem.GetPunishmentName(before), afterName,
                        string.Join(LawSep, notes.Select(EmpireLawSystem.FormatNote).Where(text => !string.IsNullOrEmpty(text))))));
                }
                if (seen.Add(part.ToString(Newtonsoft.Json.Formatting.None))) parts.Add(part);
            }
        }
        if (law.Grave) why.Add(LM.Get("law_tip_grave"));
        if (law.Law?.AffectDescendants == true) why.Add(LM.Get("law_tip_descendants"));
        var row = new JObject { ["name"] = TerminalIntel.Strip(law.Name), ["parts"] = parts, ["why"] = new JArray(why) };
        if (law.Grave) row["grave"] = true;
        if (changed) row["changed"] = true;
        return row;
    }

    // 近来卷宗：新的在前；点开看案由、量刑说明与当时的天平
    private static JObject LawCasesPage(Kingdom realm)
    {
        var list = new JArray();
        foreach (LawCaseRecord record in EmpireLawSystem.GetRealmRecentCases(realm, LawCaseRows))
        {
            if (record == null) continue;
            bool amnesty = record.outcome == LawCaseOutcome.大赦;
            string crime = record.Crime is LawType type ? EmpireLawSystem.GetLawName(type) : "—";
            string sentence = amnesty ? string.Format(LM.Get("law_note_amnesty_released"), record.count) : EmpireLawSystem.GetPunishmentsText(record.punishments);
            var row = new JObject
            {
                ["year"] = LawYear(record.timestamp, record.date), ["ago"] = LawAgo(record.timestamp),
                ["date"] = !string.IsNullOrEmpty(record.date) ? record.date : record.timestamp >= 0d ? Date.getDate(record.timestamp) : "",
                ["name"] = amnesty ? LM.Get("law_outcome_大赦") : TerminalIntel.Strip(record.actor_name ?? ""),
                ["crime"] = amnesty ? "" : TerminalIntel.Strip(crime), ["grave"] = record.Crime is LawType grave && EmpireLawSystem.IsGraveCrime(grave),
                ["outcome"] = TerminalIntel.Strip(EmpireLawSystem.GetOutcomeName(record.outcome)), ["ot"] = LawOutcomeTone(record.outcome),
                ["sentence"] = TerminalIntel.Strip(sentence),
                ["lethal"] = !amnesty && record.punishments != null && record.punishments.Any(LawLethal)
            };
            string notes = EmpireLawSystem.GetCaseNoteText(record);
            if (!string.IsNullOrEmpty(notes)) row["notes"] = TerminalIntel.Strip(notes);
            if (!amnesty && (record.actor_id > 0 || record.identity_id > 0)) row["who"] = LawWho(record.actor_id, record.identity_id);
            if (record.scale_guilt is { Count: > 0 } || record.scale_mercy is { Count: > 0 })
                row["scale"] = LawScaleJson(EmpireLawSystem.ScaleFactors(record.scale_guilt), EmpireLawSystem.ScaleFactors(record.scale_mercy),
                    record.scale_guilt_weight, record.scale_mercy_weight, record.scale_shift, record.scale_mercy_ignored);
            list.Add(row);
        }
        return new JObject
        {
            ["title"] = LM.Get("law_card_cases"), ["list"] = list, ["head"] = string.Format(LM.Get("law_cases_header"), list.Count),
            ["none"] = LM.Get("law_cases_none")
        };
    }

    private static string LawOutcomeTone(LawCaseOutcome outcome) => outcome switch
    {
        LawCaseOutcome.减等 => "g",
        LawCaseOutcome.开释 => "g",
        LawCaseOutcome.赎罪 => "i",
        LawCaseOutcome.大赦 => "o",
        LawCaseOutcome.从重 => "b",
        _ => "m"
    };

    // 在押之人：罪名、余下刑期、押在哪国(帝国之内)、十恶；点人看他的天平
    private static JObject LawPrisonPage(Kingdom realm)
    {
        bool empire = EmpireLawSystem.RealmEmpire(realm) != null;
        var list = new JArray();
        List<PersonalClanIdentity> prisoners = LawPrisoners(realm);
        foreach (PersonalClanIdentity person in prisoners.Take(LawPrisonRows))
        {
            LawImprisonment imprisonment = person.law_imprisonment;
            var row = new JObject
            {
                ["who"] = LawWho(person.actor_id, person.id), ["name"] = person.name,
                ["crime"] = imprisonment != null && imprisonment.law_type >= 0 ? TerminalIntel.Strip(EmpireLawSystem.GetLawName((LawType)imprisonment.law_type)) : "?",
                ["years"] = LawYearsLeft(imprisonment), ["grave"] = imprisonment?.grave == true,
                ["look"] = Look(PersonView.Of(person), realm), ["pid"] = Pid(PersonView.Of(person))
            };
            if (empire)
            {
                Kingdom held = imprisonment != null ? World.world.kingdoms.get(imprisonment.kingdom_id) : null;
                if (LawAlive(held) && held != realm) row["where"] = NameOf(held);
            }
            list.Add(row);
        }
        return new JObject
        {
            ["title"] = LM.Get("law_card_prisoners"), ["list"] = list, ["n"] = prisoners.Count, ["none"] = LM.Get("law_prisoners_none"),
            ["more"] = prisoners.Count > LawPrisonRows ? string.Format(LM.Get("law_more"), prisoners.Count - LawPrisonRows) : "",
            ["graveMark"] = LM.Get("law_prisoner_grave"), ["left"] = LM.Get("law_person_imprisoned")
        };
    }
}
