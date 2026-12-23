using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.AI;
using EmpireCraft.Scripts.AI.KingdomAI;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.GeneralSystems.EmpireLaw;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.Regimes.TemporaryFactions;
using NeoModLoader.General;
using NeoModLoader.services;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EmpireCraft.Scripts.Terminal;

// 终端第二期：下命令(用户 2026-11-11 "现实中统治者能看到的获取到的信息能办到的事情都可以办到"
// "但是都只能做简单的命令，剩下的让下面的人去办")。君主不是神，所以——
//   · 命令"只迟不改"：下了照原样办，但要过些日子才办到(都城里的事一月，遣使按远近)，办结回一条奏报；
//   · 外交要对方答应：游戏里的外交动作都是强写(神力口径，见 DiplomacyActions.Do)，这里先按对方的好感判答不答应；
//     议和走议和台，两边都肯才签(PeaceTable.Sign)；
//   · 朝议照原样走：上奏只是替某一派把奏议递上去，之后票拟、廷议、批红照旧(正统越高批红越不看廷议)；
//     廷议毕该批红时，奏议停下来等手机批(准、驳、留中)，过 HoldSeconds 没批朝廷自决；
//   · 改元没有对应的诉求，按君主权威掷一回(权威越高越易成：成算 = 两成 + 七成 × 权威)；
//   · 称帝、立储接现成的入口，前提照旧。
// 还没做的：定罪待批、禅让、改国号改名、暗探、亲征私访
public static partial class TerminalHost
{
    // 待批的事等手机多久(现实秒)：过了朝廷自决
    private const float HoldSeconds = 1800f, DecreeSeconds = 10f;
    private const int MaxOrders = 40, MaxClaims = 30, MaxTargets = 40;

    internal sealed class Order
    {
        public long Id;
        public string Kind, Arg, Text, State = "sent", Note = "";
        public long Target;
        public double At;
        public int Due;
        // 走天平的外交带的条件(条件的编号用逗号连着，见 TerminalHost.Scale.cs)
        public string Extra = "";
    }

    // 开放给终端的外交动作(DiplomacyActions 里 key 的结尾) → 对方的好感至少多少才答应；int.MinValue = 单方面的事，不用对方答应
    private static readonly Dictionary<string, int> DiplomacyNeeds = new()
    {
        ["declare"] = int.MinValue, ["peace"] = int.MinValue, ["ally"] = 30, ["leave_alliance"] = int.MinValue, ["marry"] = 0,
        ["pact"] = 10, ["opinion_up"] = int.MinValue,
        // 关税战(见 TradeWarSystem)：加征是单方面的事；议定关税要对方不太记恨才肯
        ["trade_war"] = int.MinValue, ["trade_peace"] = -20,
        // 借道、保护约、称贡、附庸(用户 2026-12-16 认可的手机外交参考稿)：要对方点头的走天平(见 ScaleDeals)
        ["access_short"] = 0, ["access_long"] = 10, ["access_end"] = int.MinValue, ["protect"] = 0,
        ["tribute"] = int.MinValue, ["end_tribute"] = int.MinValue, ["vassalize"] = 30, ["release_vassal"] = int.MinValue
    };

    private static string Suffix(string key) => key != null && key.StartsWith("diplomacy_act_", StringComparison.Ordinal)
        ? key.Substring("diplomacy_act_".Length) : key ?? "";

    private static IEnumerable<DiplomacyActions.Action> OpenActions() =>
        DiplomacyActions.Groups.SelectMany(group => group.actions).Where(action => DiplomacyNeeds.ContainsKey(Suffix(action.key)));

    private static string Words(string keyOrText) =>
        string.IsNullOrEmpty(keyOrText) ? "" : LM.Has(keyOrText) ? TerminalIntel.Strip(LM.Get(keyOrText)) : TerminalIntel.Strip(keyOrText);

    private static int Authority(Kingdom realm)
    {
        Empire empire = realm.GetEmpire();
        return empire != null && empire.CoreKingdom == realm ? empire.Legitimacy : RealmAuthority.Get(realm);
    }

    private static float EraChance(Kingdom realm) => Mathf.Clamp(0.2f + 0.7f * Authority(realm) / 100f, 0.05f, 0.95f);

    // 本国是帝国的中央、且这位君主就是皇帝
    private static Empire OwnEmpire(Seat seat)
    {
        Empire empire = seat.Realm?.GetEmpire();
        // 皇帝按人认(君主改纯数据后皇帝多半没有实体，见 KingdomRulers)
        return empire != null && empire.CoreKingdom == seat.Realm && IsSeatRuler(seat, empire.EmperorPerson) ? empire : null;
    }

    // 这个人是不是席位所领之君本人(按人物编号认，落成、并回换了编号的照族谱编号认)
    private static bool IsSeatRuler(Seat seat, PersonView person) =>
        seat.Held && person.Exists &&
        (person.Id > 0 && person.Id == seat.RulerId || person.Identity != null && seat.RulerKin > 0 && person.Identity.id == seat.RulerKin);

    // ───────── 待批：廷议已毕的奏议 ─────────
    // 朝议每月推进到批红时问这里(TerminalPatch 拦 CourtSystem.Decide)：这位皇帝被席位领着、亲自批红、还没等过头，就先不批
    public static bool HoldsMemorial(Empire empire)
    {
        if (!Enabled || !_anyRuler || empire?.CoreKingdom == null) return false;
        CourtMemorial memorial = CourtSystem.State(empire)?.memorial;
        if (memorial == null) return false;
        foreach (Seat seat in SeatByToken.Values)
        {
            if (!seat.Held || seat.Realm != empire.CoreKingdom || !RulesInPerson(seat, empire)) continue;
            if (seat.Delegated || seat.Away != null) return false;
            string mark = memorial.claim + "@" + memorial.stage_time;
            if (seat.HoldMark != mark)
            {
                seat.HoldMark = mark;
                seat.HoldSince = Time.realtimeSinceStartup;
                seat.NextDecrees = seat.NextState = 0f;
            }
            return Time.realtimeSinceStartup - seat.HoldSince < HoldSeconds;
        }
        return false;
    }

    // 朝堂之事(丁忧、死谏伏阙，见 QingyiSystem)：领着这位皇帝、人在宫里(没托管、没出巡)的席位在手机上定，朝廷不替他自定
    public static bool HoldsAffair(Empire empire)
    {
        if (!Enabled || !_anyRuler || empire?.CoreKingdom == null) return false;
        foreach (Seat seat in SeatByToken.Values)
        {
            if (!seat.Held || seat.Realm != empire.CoreKingdom || !IsSeatRuler(seat, empire.CoreKingdom.RulerPerson())) continue;
            return !seat.Delegated && seat.Away == null;
        }
        return false;
    }

    private static bool RulesInPerson(Seat seat, Empire empire)
    {
        // 批红的人按人认(纯净地图下代批的首辅、权臣多半没有实体)；亲自批红的是皇帝本人(君主改纯数据后也多半没有实体)
        (PersonView decider, string role) = CourtSystem.DeciderPerson(empire);
        return role == "emperor" && IsSeatRuler(seat, decider);
    }

    // ───────── 给手机的清单 ─────────
    private static JObject Decrees(Seat seat)
    {
        Kingdom realm = seat.Realm;
        var groups = new JArray();
        var pending = new JArray();
        Empire empire = OwnEmpire(seat);

        // 朝议
        if (empire != null && CourtSystem.Applies(empire))
        {
            CourtMemorial memorial = CourtSystem.State(empire)?.memorial;
            if (memorial != null && memorial.stage == 2 && RulesInPerson(seat, empire) && seat.HoldMark == memorial.claim + "@" + memorial.stage_time)
            {
                var claim = CourtSystem.FindClaim(empire, memorial);
                var proposer = CourtSystem.FindFaction(empire, memorial.proposer);
                var item = new JObject
                {
                    ["id"] = "memorial", ["kind"] = "memorial", ["title"] = TerminalIntel.Strip(CourtSystem.IssueName(memorial.claim, empire)),
                    ["left"] = Mathf.Max(0, Mathf.RoundToInt((HoldSeconds - (Time.realtimeSinceStartup - seat.HoldSince)) / 60f)),
                    ["choices"] = new JArray("approve", "reject", "shelve")
                };
                if (memorial.support >= 0f) item["support"] = Mathf.RoundToInt(memorial.support * (memorial.support <= 1f ? 100f : 1f));
                if (claim != null && proposer != null)
                {
                    item["chance"] = Mathf.RoundToInt(CourtSystem.ApprovalChance(empire, memorial, claim.type, proposer) * 100f);
                    // 各派表态，和还能对它用的筹码
                    var sides = new JArray();
                    foreach ((FixedFaction faction, int stance, float weight) in CourtSystem.DebateStances(empire, claim, proposer, memorial))
                    {
                        string factionId = faction.GetID();
                        var chips = new JArray();
                        if (faction != proposer && stance < 1)
                            foreach (string kind in ChipKinds)
                                if (!seat.Chips.Contains(seat.HoldMark + "|" + factionId + "|" + kind)) chips.Add(kind);
                        sides.Add(new JObject
                        {
                            ["id"] = factionId, ["name"] = TerminalIntel.Strip(faction.Name ?? ""), ["stance"] = stance,
                            ["weight"] = Math.Round(weight, 1), ["favor"] = Mathf.RoundToInt(CourtSystem.FactionState(empire, faction).favor),
                            ["own"] = faction == proposer, ["chips"] = chips
                        });
                    }
                    item["sides"] = sides;
                }
                pending.Add(item);
            }
            var court = new JArray();
            if (memorial == null && empire.RunningTemporaryFaction?.IsStarted() != true)
            {
                var seen = new HashSet<string>();
                foreach (var faction in CourtSystem.Factions(empire))
                foreach (var claim in faction.TemporaryFactions)
                {
                    if (court.Count >= MaxClaims) break;
                    string type = claim.type.ToString();
                    // 只是列出能发起的：朝廷挑中还没落成的族谱人也不落成(见 ClaimTargetRules.Preview)
                    if (!seen.Add(type) ||
                        ClaimTargetRules.Preview(() => CourtSystem.CannotGodPropose(empire, faction, claim)) != null) continue;
                    court.Add(new JObject { ["id"] = "court:" + type, ["name"] = TerminalIntel.Strip(CourtSystem.IssueName(claim.type, empire)) });
                }
            }
            groups.Add(new JObject { ["id"] = "court", ["busy"] = memorial != null, ["items"] = court });
        }

        // 人事：中枢官职任免、立首辅、委首辅代批(用户 2026-11-11 "皇帝可以封小人虚官，让某个人升值，成为自己的首辅，替自己批阅奏折")。
        // 任上的人、人选、首辅都按人认(2026-12-01 第 7 期：纯净地图下官员是纯数据)：没有实体的也列，编号记人物编号
        if (empire != null)
        {
            var offices = new JArray();
            List<OfficeObject> all = empire.data.centerOffice?.GetAllOffices(empire) ?? new List<OfficeObject>();
            for (int i = 0; i < all.Count && offices.Count < MaxOffices; i++)
            {
                if (all[i] == null) continue;
                PersonView holder = all[i].GetHolder();
                var office = new JObject { ["id"] = i.ToString(), ["name"] = TerminalIntel.Strip(all[i].GetOfficeName(all[i].meta_object) ?? "") };
                if (holder.Alive)
                {
                    office["holder"] = holder.Name;
                    office["pid"] = Pid(holder);
                }
                offices.Add(office);
            }
            var people = new JArray();
            foreach (PersonView candidate in CourtSystem.CabinetCandidatePeople(empire).Take(MaxCandidates))
            {
                var person = new JObject
                {
                    ["id"] = candidate.Id.ToString(), ["name"] = candidate.Name, ["age"] = candidate.Age, ["look"] = Look(candidate, empire.CoreKingdom),
                    ["pid"] = Pid(candidate)
                };
                FixedFaction side = FactionOf(empire, candidate);
                if (side != null) person["faction"] = TerminalIntel.Strip(side.Name ?? "");
                people.Add(person);
            }
            var staff = new JObject { ["id"] = "staff", ["offices"] = offices, ["people"] = people, ["delegated"] = seat.Delegated };
            PersonView chief = CourtSystem.AgendaSetterPerson(empire);
            if (chief.Alive) staff["chief"] = chief.Name;
            groups.Add(staff);
        }

        foreach (Case held in seat.Cases)
            pending.Add(new JObject
            {
                ["id"] = "case:" + held.Id, ["kind"] = "case", ["title"] = held.Name + " · " + held.LawName, ["detail"] = held.Reason,
                ["left"] = Mathf.Max(0, Mathf.RoundToInt((HoldSeconds - (Time.realtimeSinceStartup - held.Since)) / 60f)),
                ["choices"] = new JArray("law", "redeem", "death")
            });

        // 宫廷
        var palace = new JArray();
        Empire anyEmpire = realm.GetEmpire();
        if (empire != null)
        {
            // 改元：政体设年号，且距上次定年号满五年(见 Empire.CanChangeYearName)
            int wait = empire.IsAllowToMakeYearName() ? empire.YearsUntilYearName() : 0;
            var era = new JObject { ["id"] = "era", ["ok"] = empire.CanChangeYearName(), ["chance"] = Mathf.RoundToInt(EraChance(realm) * 100f) };
            if (wait > 0) era["why"] = string.Format(LM.Get("terminal_era_wait"), Empire.YearNameIntervalYears, wait);
            palace.Add(era);
        }
        if (anyEmpire == null)
        {
            bool can = EmpireCraftKingdomBehCheckEmpire.CanStartEmpireFormation(realm);
            var item = new JObject { ["id"] = "empire", ["ok"] = can };
            if (!can) item["why"] = Words(EmpireFormationService.Diagnose(realm));
            palace.Add(item);
        }
        var heirs = new JArray();
        // 储君按人认(立储不落成)：没有实体的储君、皇子照人物视图列，编号记成负的族谱编号(见 HeirTarget)
        PersonView heir = realm.GetHeirPerson();
        foreach (Actor candidate in EmpireCraftKingdomBehCheckHeir.HeirCandidates(realm) ?? new List<Actor>())
        {
            if (candidate == null || !candidate.isAlive() || heirs.Count >= 12) continue;
            heirs.Add(new JObject
            {
                ["id"] = candidate.getID().ToString(), ["name"] = candidate.getName(), ["age"] = candidate.getAge(), ["now"] = candidate == heir.Body, ["look"] = Look(candidate),
                ["pid"] = Pid(PersonView.Of(candidate))
            });
        }
        foreach (var person in EmpireCraftKingdomBehCheckHeir.VirtualHeirCandidates(realm))
        {
            if (heirs.Count >= 12) break;
            PersonView view = PersonView.Of(person);
            heirs.Add(new JObject
            {
                ["id"] = (-person.id).ToString(), ["name"] = view.Name, ["age"] = view.Age, ["now"] = heir.Identity?.id == person.id, ["look"] = Look(view, realm),
                // 定脸按人物编号(同别处列他的行)，不按点选用的负族谱编号
                ["pid"] = Pid(view)
            });
        }
        // 立储：没有可继位的子嗣时列宗室诸王(见 DesignationPool)；禅让仍只给亲生子嗣
        JArray named = heirs;
        if (heirs.Count == 0)
            named = new JArray(EmpireCraftKingdomBehCheckHeir.DesignationPool(realm).Select(person => new JObject
            {
                ["id"] = (person.Body != null ? person.Body.getID() : -person.Identity.id).ToString(), ["name"] = person.Name, ["age"] = person.Age,
                ["now"] = heir.Identity != null && heir.Identity.id == person.Identity?.id, ["look"] = Look(person, realm), ["pid"] = Pid(person)
            }));
        var heirItem = new JObject { ["id"] = "heir", ["ok"] = named.Count > 0, ["targets"] = named };
        if (heir.Alive) heirItem["current"] = heir.Name;
        // 君位世袭的才谈得上立储、禅让；流官的位子是朝廷的。国号也只有一国之主改得了
        bool hereditary = Hereditary(realm);
        if (hereditary)
        {
            palace.Add(heirItem);
            palace.Add(new JObject { ["id"] = "abdicate", ["ok"] = heirs.Count > 0, ["targets"] = heirs.DeepClone() });
        }
        if (realm.GetEmpire() == null || empire != null) palace.Add(new JObject
        {
            ["id"] = "rename_realm", ["ok"] = true, ["text"] = true, ["current"] = NameOf(realm),
            ["chance"] = Mathf.RoundToInt(ScaleChance(realm, RealmNameBase, RealmNameSlope) * 100f)
        });
        palace.Add(new JObject
        {
            ["id"] = "rename_ruler", ["ok"] = true, ["text"] = true, ["current"] = seat.Who.Name,
            ["chance"] = Mathf.RoundToInt(ScaleChance(realm, RulerNameBase, RulerNameSlope) * 100f)
        });
        AddJourney(seat, palace);
        groups.Add(new JObject { ["id"] = "palace", ["items"] = palace });

        // 内政：拨库银整饬吏治(用户 2026-11-11 "玩家可以设计如果花掉库银子用于减少积弊")
        var tiers = new JArray();
        for (int i = 0; i < PurgeShare.Length; i++)
            tiers.Add(new JObject { ["id"] = (i + 1).ToString(), ["share"] = PurgeShare[i] / 10, ["drop"] = Mathf.RoundToInt((float)PurgeDrop[i] * 100f) });
        groups.Add(new JObject
        {
            ["id"] = "home", ["items"] = new JArray(new JObject { ["id"] = "purge", ["ok"] = realm.GetTreasuryBalance() > 0, ["tiers"] = tiers },
                RecruitItem(realm))
        });

        // 外交：已知之国各能办什么
        var actions = OpenActions().ToList();
        var names = new JObject();
        foreach (DiplomacyActions.Action action in actions) names[Suffix(action.key)] = Words(action.key);
        names[Trade] = Words("diplomacy_act_" + Trade);
        names[Submit] = Words("diplomacy_act_" + Submit);
        var realms = new JArray();
        // 玩家领着的国排在前头：已知之国多了列表要截断，真人的国不能被截掉
        foreach (long id in seat.Known.OrderByDescending(known => HostOf(World.world.kingdoms.get(known), seat) != null).ToList())
        {
            if (realms.Count >= MaxTargets) break;
            Kingdom other = World.world.kingdoms.get(id);
            if (other?.data == null || other.isRekt() || other == realm) continue;
            var can = new JArray();
            var cannot = new JObject();
            foreach (DiplomacyActions.Action action in actions)
            {
                // 对面是真人：结盟不看游戏里的条件(他应允就成)；有盟约在，随时可以背盟
                string suffix = Suffix(action.key);
                bool free = suffix == "ally" && HostOf(other, seat) != null && !Allied(realm, other) || suffix == "leave_alliance" && Allied(realm, other);
                string reason = free ? null : DiplomacyActions.Check(action, realm, other);
                if (reason == null) can.Add(Suffix(action.key));
                else cannot[Suffix(action.key)] = Words(reason);
            }
            // 互换(见 TerminalHost.Scale)：交战之国之间不谈
            if (!realm.isInWarWith(other)) can.Add(Trade);
            // 归附：办得成的列出来；对方是帝国、能收属国却办不成的说个缘由，别的国不列
            string submitWhy = SubmitBlock(realm, other, out Kingdom submitLord);
            if (submitWhy == null) can.Add(Submit);
            else if (Heads(submitLord) || FeudalVassalService.UsesFeudalVassals(submitLord)) cannot[Submit] = submitWhy;
            (string tianxia, string inEmpire) = Belong(other);
            realms.Add(new JObject
            {
                ["id"] = id.ToString(), ["name"] = NameOf(other), ["opinion"] = Opinion(other, realm), ["can"] = can, ["cannot"] = cannot,
                ["months"] = EnvoyMonths(seat, other), ["tianxia"] = tianxia, ["empire"] = inEmpire, ["kind"] = Role(other),
                ["cities"] = other.cities?.Count ?? 0, ["dossier"] = Dossier(seat, id),
                ["scale"] = ScaleJson(seat, other), ["pact"] = Allied(realm, other), ["player"] = PlayerOf(other, seat)
            });
        }
        groups.Add(new JObject
        {
            ["id"] = "diplomacy", ["names"] = names, ["realms"] = realms,
            ["consent"] = new JArray(ScaleDeals.Keys.ToArray())
        });

        // 附庸博弈与招安(见 TerminalHost.Vassal.cs)
        AddVassals(seat, groups);
        // 行政区划：新设、撤销、改隶(见 TerminalHost.Division.cs)
        AddDivision(seat, groups);
        AddOffers(seat, pending);
        AddIntrigue(seat, groups, pending);

        var orders = new JArray();
        for (int i = seat.Orders.Count - 1; i >= 0; i--)
        {
            Order order = seat.Orders[i];
            orders.Add(new JObject
            {
                ["id"] = order.Id, ["text"] = order.Text, ["state"] = order.State, ["note"] = order.Note,
                ["year"] = Date.getYear(order.At), ["month"] = Date.getMonth(order.At), ["left"] = Math.Max(0, order.Due - MonthNow())
            });
        }
        return new JObject
        {
            ["groups"] = groups, ["pending"] = pending, ["orders"] = orders, ["home"] = HomeMonths(seat),
            // 遣官彻查：派得出去的官员(见 TerminalHost.Audit)
            ["audit"] = AuditJson(seat),
            // 考课：各官的硬数与被参的记录(见 TerminalHost.Review)
            ["review"] = ReviewJson(seat),
            // 衣冠：君主的私财、衣柜、穿着与铺子的价钱(见 TerminalHost.Wardrobe)
            ["shop"] = ShopJson(seat),
            // 查账：到哪一步、封存着的账册(见 TerminalHost.Books)
            ["books"] = BooksJson(seat),
            // 探路、购舆图眼下各要多少库银(见 TerminalHost.Survey)
            ["survey"] = new JObject
            {
                ["explore"] = SurveyCost(realm, ExploreShare, ExploreFloor), ["chart"] = SurveyCost(realm, ChartShare, ChartFloor)
            }
        };
    }

    private static int Opinion(Kingdom from, Kingdom about)
    {
        try
        {
            return World.world.diplomacy.getOpinion(from, about).total;
        }
        catch (Exception)
        {
            return 0;
        }
    }

    // 都城里办的事要几个月、遣使来回要几个月(有电报就当月)
    private static int HomeMonths(Seat seat) => seat.Sight == TerminalIntel.Sight.World ? 0 : 1;

    private static int EnvoyMonths(Seat seat, Kingdom other)
    {
        if (seat.Sight == TerminalIntel.Sight.World) return 0;
        return ConnectivitySystem.CanContact(seat.Realm, other) == false ? 6 : 3;
    }

    // ───────── 下令(网络线程排进队列，主线程办) ─────────
    // 手机发来一道命令。受理不受理都得有回音(用户 2026-11-11 进游戏后："为什么修官道点了没反应")：
    // 受理的进"已下政令"或当场回一条奏报；条件变了、办不了的回一条"未受理"
    private static void Issue(Seat seat, string id, string target, string choice)
    {
        int before = seat.Acks;
        IssueCore(seat, id, target, choice);
        if (seat.Acks == before && seat.Held && WorldReady()) Notify(seat, LM.Get("terminal_order_rejected"));
    }

    private static void IssueCore(Seat seat, string id, string target, string choice)
    {
        if (!seat.Held || !WorldReady() || string.IsNullOrEmpty(id)) return;
        Kingdom realm = seat.Realm;
        seat.NextDecrees = seat.NextState = 0f;
        if (id == "speed_propose" || id == "speed_vote")
        {
            // 流速之议(见 TerminalHost.Speed)；管理员附身时不议(他在管理页上直接定)
            if (seat.Possessor == null) SpeedDecree(seat, id, target, choice);
            return;
        }
        // 查账里当场办的：抽查、问责、结案(见 TerminalHost.Books)
        if (BooksDecree(seat, id, target)) return;
        // 衣冠：买一件、换上(见 TerminalHost.Wardrobe)
        if (WearDecree(seat, id, target)) return;
        // 教廷：请冕、悔罪、绝罚赦免、圣战、骑士团(见 TerminalHost.Papacy)
        if (PapacyDecree(seat, id, target)) return;
        // 朝会：裁决议题、扶与压、另立新党(见 TerminalHost.Session)
        if (SessionDecree(seat, id, target, choice)) return;
        if (id == "memorial")
        {
            // 批红：皇帝就在宫里，当场生效
            Empire empire = OwnEmpire(seat);
            if (empire == null || !RulesInPerson(seat, empire) || (choice != "approve" && choice != "reject" && choice != "shelve")) return;
            CourtMemorial memorial = CourtSystem.State(empire)?.memorial;
            if (memorial == null || memorial.stage != 2) return;
            string name = TerminalIntel.Strip(CourtSystem.IssueName(memorial.claim, empire));
            if (CourtSystem.RulerDecide(empire, choice))
                Notify(seat, string.Format(LM.Get("terminal_decided_" + choice), name));
            return;
        }
        if (id == "chip")
        {
            Empire court = OwnEmpire(seat);
            if (court != null && target != null && ChipKinds.Contains(choice)) UseChip(seat, court, target, choice);
            return;
        }
        if (id == "delegate")
        {
            if (OwnEmpire(seat) == null) return;
            seat.Delegated = choice == "on";
            seat.DelegateMonth = MonthNow();
            Notify(seat, LM.Get(seat.Delegated ? "terminal_delegate_on" : "terminal_delegate_off"));
            return;
        }
        if (id.StartsWith("offer:", StringComparison.Ordinal))
        {
            Offer offer = seat.Offers.FirstOrDefault(found => "offer:" + found.Id == id);
            if (offer != null && (choice == "accept" || choice == "refuse")) Answer(seat, offer, choice == "accept");
            return;
        }
        if (Journey(seat, id, target)) return;
        if (FieldDecree(seat, id, target, choice)) return;
        if (Intrigue(seat, id, target, choice)) return;
        if (id.StartsWith("case:", StringComparison.Ordinal))
        {
            Case held = seat.Cases.FirstOrDefault(c => "case:" + c.Id == id);
            if (held != null && (choice == "law" || choice == "redeem" || choice == "death")) Judge(seat, held, choice);
            return;
        }
        if (seat.Orders.Count(order => order.State == "sent") >= 12) return;
        var made = new Order { Id = ++_seq, At = World.world.getCurWorldTime(), Due = MonthNow() + HomeMonths(seat) };
        if (id.StartsWith("court:", StringComparison.Ordinal))
        {
            made.Kind = "court";
            made.Arg = id.Substring(6);
            Empire empire = OwnEmpire(seat);
            var found = empire == null ? default : FindProposal(empire, made.Arg);
            if (found.claim == null) return;
            made.Text = string.Format(LM.Get("terminal_order_court"), TerminalIntel.Strip(CourtSystem.IssueName(found.claim.type, empire)));
        }
        else if (PurseOrder(seat, id, made))
        {
            // 内帑(见 TerminalHost.Purse)
        }
        else if (FiscalOrder(seat, id, made))
        {
            // 开源节流：调税、裁军(见 TerminalHost.FiscalLevers)
        }
        else if (PolicyOrder(seat, id, made) || BuildOrder(seat, id, made))
        {
            // 国策、营建(见 TerminalHost.Policy)
        }
        else if (ModernOrder(seat, id, made))
        {
            // 近世：萧条对策、工潮、革命形势、公司(见 TerminalHost.Modern)
        }
        else if (CourtOrder(seat, id, made))
        {
            // 朝局：对各派、对权臣(见 TerminalHost.Court)
        }
        else if (id.StartsWith("plot:", StringComparison.Ordinal))
        {
            // 亲自发起决议(见 TerminalHost.DecisionScale)：一个月后办，到时再验条件与用度
            made.Kind = "plot";
            made.Arg = id.Substring(5);
            if (EmpireCraft.Scripts.GeneralSystems.Decisions.DecisionSystem.Def(made.Arg) == null) return;
            // 要点一座城的大政(迁都、设陪京……，见 RulerDecrees)：点的那座城随令带着
            made.Target = -1L;
            City aimed = long.TryParse(target, out long aimedId) ? World.world.cities.get(aimedId) : null;
            if (EmpireCraft.Scripts.GeneralSystems.Decisions.RulerDecrees.HasTargets(made.Arg))
            {
                if (aimed?.data == null) return;
                made.Target = aimed.data.id;
            }
            made.Text = string.Format(LM.Get("terminal_order_plot"), DecisionName(made.Arg) + (made.Target >= 0 ? " · " + TerminalIntel.Strip(aimed.GetCityName()) : ""));
            seat.NextDecisionOptions = 0f;
        }
        else if (id == "era" && OwnEmpire(seat) != null)
        {
            made.Kind = "era";
            made.Text = LM.Get("terminal_order_era");
        }
        else if (id == "empire" && realm.GetEmpire() == null)
        {
            made.Kind = "empire";
            made.Text = LM.Get("terminal_order_empire");
        }
        else if (id == "heir" && Hereditary(realm) && long.TryParse(target, out long heirId))
        {
            PersonView heir = HeirTarget(realm, heirId);
            if (!heir.Alive) return;
            made.Kind = "heir";
            made.Target = heirId;
            made.Text = string.Format(LM.Get("terminal_order_heir"), heir.Name);
        }
        else if (id == "abdicate" && Hereditary(realm) && long.TryParse(target, out long successorId))
        {
            PersonView successor = HeirTarget(realm, successorId);
            if (!successor.Alive || IsSeatRuler(seat, successor)) return;
            made.Kind = "abdicate";
            made.Target = successorId;
            made.Text = string.Format(LM.Get("terminal_order_abdicate"), successor.Name);
        }
        else if (id == "books_open")
        {
            if (!BooksOrder(seat, made, choice)) return;
        }
        else if (id == "audit")
        {
            if (!AuditOrder(seat, made, target, choice)) return;
        }
        else if (id == "prov_create" || id == "prov_dissolve" || id == "prov_move")
        {
            if (!DivisionOrder(seat, made, id, target, choice)) return;
        }
        else if (id == "explore" || id == "buy_map")
        {
            if (!SurveyOrder(seat, made, id, target)) return;
        }
        else if (id == "dejure_main" || id == "name_prefix" || id == "name_suffix")
        {
            if (!AnnalsOrder(seat, made, id, target, choice)) return;
        }
        else if (id == "rename_ruler" || id == "rename_realm" && (realm.GetEmpire() == null || OwnEmpire(seat) != null))
        {
            string name = CleanText(choice);
            if (name == null) return;
            made.Kind = id;
            made.Arg = name;
            made.Text = string.Format(LM.Get("terminal_order_" + id), name);
        }
        else if (id == "purge" && (choice == "1" || choice == "2" || choice == "3"))
        {
            made.Kind = "purge";
            made.Arg = choice;
            made.Text = string.Format(LM.Get("terminal_order_purge"), PurgeShare[int.Parse(choice) - 1] / 10);
        }
        else if ((id == "appoint" || id == "dismiss" || id == "chief") && OwnEmpire(seat) != null && target != null)
        {
            Empire court = OwnEmpire(seat);
            string[] parts = target.Split(':');
            // 按人认：编号是人物编号(有实体的就是单位编号)，纯净地图下没有实体的官员、人选也任得
            PersonView person = default;
            if (id != "dismiss")
            {
                if (!long.TryParse(parts[parts.Length - 1], out long personId)) return;
                person = FactionPeople.Of(personId);
                if (!Serving(person)) return;
                made.Target = person.Id;
            }
            made.Kind = id;
            if (id == "chief") made.Text = string.Format(LM.Get("terminal_order_chief"), person.Name);
            else
            {
                List<OfficeObject> all = court.data.centerOffice?.GetAllOffices(court);
                if (all == null || !int.TryParse(parts[0], out int slot) || slot < 0 || slot >= all.Count || all[slot] == null) return;
                made.Arg = slot.ToString();
                string office = TerminalIntel.Strip(all[slot].GetOfficeName(all[slot].meta_object) ?? "");
                made.Text = id == "appoint" ? string.Format(LM.Get("terminal_order_appoint"), person.Name, office)
                    : string.Format(LM.Get("terminal_order_dismiss"), office);
            }
        }
        else if (id == "recruit" && long.TryParse(target, out long homeId))
        {
            City home = World.world.cities.get(homeId);
            if (home?.data == null || home.isRekt() || home.kingdom != realm) return;
            made.Kind = "recruit";
            made.Target = homeId;
            made.Text = string.Format(LM.Get("terminal_order_recruit"), home.data.name);
        }
        else if (id == "road" && long.TryParse(target, out long cityId))
        {
            City city = World.world.cities.get(cityId);
            if (city?.data == null || city.isRekt() || city.kingdom != realm || city == realm.capital) return;
            made.Kind = "road";
            made.Target = cityId;
            made.Due = MonthNow() + RoadMonths;
            made.Text = string.Format(LM.Get("terminal_order_road"), city.data.name);
        }
        else if (id.StartsWith("diplo:", StringComparison.Ordinal) && long.TryParse(target, out long otherId))
        {
            Kingdom other = World.world.kingdoms.get(otherId);
            bool trade = id.Substring(6) == Trade, submit = id.Substring(6) == Submit;
            DiplomacyActions.Action action = trade || submit ? null : OpenActions().FirstOrDefault(a => Suffix(a.key) == id.Substring(6));
            if (other?.data == null || other.isRekt() || action == null && !trade && !submit || !seat.Known.Contains(otherId)) return;
            // 互换总得有东西换
            if (trade && (realm.isInWarWith(other) || ParseTerms(choice, realm, other).Count == 0))
            {
                Notify(seat, LM.Get("terminal_trade_empty"));
                return;
            }
            made.Kind = "diplo";
            made.Arg = trade ? Trade : submit ? Submit : Suffix(action.key);
            made.Target = otherId;
            made.Due = MonthNow() + EnvoyMonths(seat, other);
            // 走天平的事(结盟、和亲、通好)带上摆在台上的条件
            if (ScaleDeals.ContainsKey(made.Arg)) made.Extra = string.Join(",", ParseTerms(choice, realm, other).Select(term => term.Id).Concat(SpeakerOf(choice)));
            string terms = made.Extra.Length > 0 ? Describe(ParseTerms(made.Extra, realm, other)) : "";
            made.Text = string.Format(LM.Get("terminal_order_diplo"), NameOf(other), Words(trade ? "diplomacy_act_" + Trade : submit ? "diplomacy_act_" + Submit : Suffix(action.key) == "opinion_up" ? "tdip_a_opinion_up" : action.key)) +
                        (terms.Length > 0 ? string.Format(LM.Get("paren_wrap"), terms) : "");
        }
        else if (id == "vassal")
        {
            if (!VassalOrder(seat, made, target, choice)) return;
        }
        else return;
        // 同一道令已经在办，不再下第二遍
        if (seat.Orders.Any(order => order.State == "sent" && order.Kind == made.Kind && order.Target == made.Target && order.Arg == made.Arg))
        {
            Notify(seat, string.Format(LM.Get("terminal_order_dup"), made.Text));
            return;
        }
        seat.Orders.Add(made);
        seat.Acks++;
        if (seat.Orders.Count > MaxOrders) seat.Orders.RemoveAt(0);
    }

    private static (FixedFaction faction, TemporaryFaction claim) FindProposal(Empire empire, string type)
    {
        foreach (FixedFaction faction in CourtSystem.Factions(empire))
        foreach (TemporaryFaction claim in faction.TemporaryFactions)
            // 找出要发起的那条：只是看看，真发起(GodPropose)时再挑目标、落成
            if (claim.type.ToString() == type &&
                ClaimTargetRules.Preview(() => CourtSystem.CannotGodPropose(empire, faction, claim)) == null)
                return (faction, claim);
        return default;
    }

    // 办结(成不成都算)直接回一条奏报，不再另算迟报：来回的日子已经算在命令里
    private static void Notify(Seat seat, string text, string kind = "order")
    {
        seat.Acks++;
        seat.Reports.Add(new Report { Id = ++_seq, Text = text, Kind = kind, At = World.world.getCurWorldTime(), Late = 0, Own = true });
        if (seat.Reports.Count > MaxReports) seat.Reports.RemoveRange(0, seat.Reports.Count - MaxReports);
        seat.NextState = seat.NextDecrees = 0f;
    }

    // 每秒：到了日子的命令办掉
    private static void RunOrders(Seat seat)
    {
        int month = MonthNow();
        // 委首辅代批的代价：首辅那一派的政治资本月月见长(容易被架空)
        if (seat.Delegated && month != seat.DelegateMonth)
        {
            seat.DelegateMonth = month;
            Empire court = OwnEmpire(seat);
            PersonView chief = court == null ? default : CourtSystem.AgendaSetterPerson(court);
            FixedFaction side = chief.Alive ? FactionOf(court, chief) : null;
            if (side != null) CourtSystem.AdjustFaction(court, side, "capital", DelegateCapital);
        }
        for (int index = 0; index < seat.Orders.Count; index++)
        {
            Order order = seat.Orders[index];
            if (order.State != "sent" || order.Due > month) continue;
            string failure;
            try
            {
                failure = Execute(seat, order);
            }
            catch (Exception exception)
            {
                failure = LM.Get("terminal_fail_generic");
                LogService.LogWarning($"[EmpireCraft][终端] 政令 {order.Kind} 没办成: {exception.Message}");
            }
            if (failure == Waiting)
            {
                // 提议递到对面真人手里了：这道令算送到，成不成等他回话
                order.State = "done";
                order.Note = LM.Get("terminal_offer_waiting_note");
                Notify(seat, string.Format(LM.Get("terminal_offer_waiting"), order.Text));
                continue;
            }
            order.State = failure == null ? "done" : "failed";
            // 办成时办理的一方可以留一句附注(买官的是谁、挪用有没有被察觉……)，奏报里带上
            order.Note = failure ?? order.Note ?? "";
            Notify(seat, failure == null
                ? string.Format(LM.Get("terminal_order_done"), order.Text) + (string.IsNullOrEmpty(order.Note) ? "" : LM.Get("punct_colon") + order.Note)
                : string.Format(LM.Get("terminal_order_failed"), order.Text, failure));
        }
        // 禅让办成了：这位已不在位，席位空出来等着再挑(用户："跟君主本人，可以立嗣或者禅让")
        if (seat.Abdicated)
        {
            seat.Abdicated = false;
            seat.Vacate("abdicated");
        }
    }

    // ───────── 筹码 ─────────
    // (用户 2026-11-11 "可以用筹码，比如封官，比如人情")奏议等批红时，对还没赞成的一派用一样筹码，它的表态进一档
    // (反对→观望→赞成；写进奏议的表态覆盖 stance_overrides，廷议赞成率跟着重算)。每派每件奏议每样只用一回：
    //   grant 授它的领袖一个虚衔(圣眷另 +5)；favor 动用情分(圣眷 −15，不足 20 用不了)；silver 赏银(库银 3%，它的政治资本 +5)
    private static readonly string[] ChipKinds = { "grant", "favor", "silver" };
    private const int MaxOffices = 24, MaxCandidates = 16;
    private const float DelegateCapital = 1f;

    // 所在的派系(按人认)：派系名单记的是人物编号(有实体的就是单位编号)，没有实体的成员一样认得出
    private static FixedFaction FactionOf(Empire empire, PersonView person) => person.Id > 0 ? FactionOf(empire, person.Id) : null;

    private static FixedFaction FactionOf(Empire empire, long id) =>
        CourtSystem.Factions(empire).FirstOrDefault(faction => faction.Members != null && faction.Members.Contains(id));

    // 在朝能用的人：地图上的；纯净地图下族谱里在世的虚拟族人也算(有小人的模式只认实体，同 CourtSystem.Present)
    private static bool Serving(PersonView person) => person.Id > 0 && FactionPeople.Living(person) && CourtSystem.Present(person);

    private const string AnleTitle = "tang_honorary_anle_gong";

    // 授一个虚衔(筹码"封官")：有实体的照 GrantHonoraryPeerage，取本朝恩赏爵位里头一个没人占的；
    // 没有实体的(纯净地图下的数据官员)照失位之君封安乐公的写法只记在他名下，落成时爵位接回他身上(见 Empire.ReattachHonoraryPeerages)——
    // 本朝得有人管这一爵的承袭(KeepsHonoraryPeerage)，安乐公留给失位之君，已持一爵的不再给
    internal static bool GrantTitle(Empire empire, PersonView person)
    {
        Regime regime = empire?.CoreKingdom?.GetRegime();
        List<string> titles = regime?.virtual_honorary_peerages;
        if (titles == null || EmpireCraft.Scripts.GeneralSystems.Succession.HeldPeerages.AboveHonorary(person, empire)) return false;
        if (person.Body != null)
        {
            string title = titles.FirstOrDefault(key => !empire.IsHonoraryPeerageReserved(key));
            return title != null && person.Body.GrantHonoraryPeerage(empire, title);
        }
        if (regime.type == RegimeType.Modern || !KinRoster.Virtual(person.Identity) || HoldsTitle(person)) return false;
        string granted = titles.FirstOrDefault(key => key != AnleTitle && empire.KeepsHonoraryPeerage(key) && !empire.IsHonoraryPeerageReserved(key));
        if (granted == null) return false;
        empire.RememberHonoraryPeerageHolder(granted, person);
        person.Note(string.Format(LM.Get("personal_history_peerage_granted"), empire.GetEmpireFullName(), LM.Get(granted)),
            relatedActorId: empire.EmperorPerson.Id);
        return true;
    }

    // 没有实体的人已持恩赏爵位：扩展数据里记着，或哪个帝国的持爵名单记着他的族谱身份
    internal static bool HoldsTitle(PersonView person)
    {
        if (!string.IsNullOrEmpty(PersonExtras.Get(person.Id)?.honorary_peerage_key)) return true;
        long identity = person.Identity?.id ?? -1L;
        if (identity <= 0 || ModClass.EMPIRE_MANAGER == null) return false;
        foreach (Empire empire in ModClass.EMPIRE_MANAGER)
            if (empire?.data?.honorary_peerage_holder_identities?.ContainsValue(identity) == true) return true;
        return false;
    }

    private static void UseChip(Seat seat, Empire empire, string factionId, string kind)
    {
        CourtMemorial memorial = CourtSystem.State(empire)?.memorial;
        if (memorial == null || memorial.stage != 2 || !RulesInPerson(seat, empire)) return;
        FixedFaction faction = CourtSystem.FindFaction(empire, factionId), proposer = CourtSystem.FindFaction(empire, memorial.proposer);
        TemporaryFaction claim = CourtSystem.FindClaim(empire, memorial);
        if (faction == null || proposer == null || claim == null || faction == proposer) return;
        int stance = CourtSystem.DebateStances(empire, claim, proposer, memorial).Where(side => side.faction == faction).Select(side => side.stance)
            .DefaultIfEmpty(1).First();
        string mark = seat.HoldMark + "|" + factionId + "|" + kind;
        if (stance >= 1 || !seat.Chips.Add(mark)) return;
        string name = TerminalIntel.Strip(faction.Name ?? "");
        bool worked = false;
        switch (kind)
        {
            case "grant":
            {
                // 首领按人认：有实体的照 GrantHonoraryPeerage；纯净地图下没有实体的首领只记在他名下(见 GrantTitle)
                PersonView leader = faction.GetLeaderPerson();
                worked = leader.Alive && GrantTitle(empire, leader);
                if (worked) CourtSystem.AdjustFaction(empire, faction, "favor", 5f);
                break;
            }
            case "favor":
                worked = CourtSystem.FactionState(empire, faction).favor >= 20f;
                if (worked) CourtSystem.AdjustFaction(empire, faction, "favor", -15f);
                break;
            case "silver":
            {
                long cost = Math.Max(0L, seat.Realm.GetTreasuryBalance()) * 30 / 1000;
                worked = cost > 0;
                if (worked)
                {
                    seat.Realm.AddMoney(-(int)Math.Min(int.MaxValue, cost));
                    CourtSystem.AdjustFaction(empire, faction, "capital", 5f);
                }
                break;
            }
        }
        if (!worked)
        {
            Notify(seat, string.Format(LM.Get("terminal_chip_fail_" + kind), name));
            return;
        }
        memorial.stance_overrides[factionId] = stance + 1;
        memorial.stances[factionId] = stance + 1;
        memorial.support = CourtSystem.SupportShare(CourtSystem.DebateStances(empire, claim, proposer, memorial));
        Notify(seat, string.Format(LM.Get("terminal_chip_done_" + kind), name));
    }

    // 没有对应诉求的事(改元、改国号、更名)按君主权威掷一回：成算 = 底数 + 斜率 × 权威，夹在 5%~95%
    private const float RealmNameBase = 0.1f, RealmNameSlope = 0.6f, RulerNameBase = 0.4f, RulerNameSlope = 0.5f;
    // 拨库银的几成(千分数)整饬吏治，中央腐败降多少(各城降一半)
    private static readonly int[] PurgeShare = { 100, 250, 500 };
    private static readonly double[] PurgeDrop = { 0.02d, 0.05d, 0.10d };

    // 修官道：工期几个月、每段多少库银
    private const int RoadMonths = 6, RoadCost = 15;

    private static float ScaleChance(Kingdom realm, float floor, float slope) =>
        Mathf.Clamp(floor + slope * Authority(realm) / 100f, 0.05f, 0.95f);

    private static bool ScaleRoll(Order order, Kingdom realm, float chance) =>
        TerminalIntel.Unit(TerminalIntel.Hash(order.Id, realm.getID(), order.Due)) < chance;

    // 手机上填的名字：去掉标记符号和控制符，至多十二个字
    private static string CleanText(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var clean = new global::System.Text.StringBuilder();
        foreach (char c in text.Trim())
            if (!char.IsControl(c) && c != '<' && c != '>' && c != '{' && c != '}' && clean.Length < 12) clean.Append(c);
        string result = clean.ToString().Trim();
        return result.Length == 0 ? null : result;
    }

    // 办一道命令：成了返回 null，不成返回缘由
    private static string Execute(Seat seat, Order order)
    {
        Kingdom realm = seat.Realm;
        switch (order.Kind)
        {
            case "court":
            {
                Empire empire = OwnEmpire(seat);
                if (empire == null) return LM.Get("terminal_fail_generic");
                var found = FindProposal(empire, order.Arg);
                if (found.claim == null || !CourtSystem.GodPropose(empire, found.faction, found.claim)) return LM.Get("terminal_fail_court");
                return null;
            }
            case "era":
            {
                Empire empire = OwnEmpire(seat);
                if (empire == null || !empire.IsAllowToMakeYearName()) return LM.Get("terminal_fail_generic");
                if (!empire.CanChangeYearName())
                    return string.Format(LM.Get("terminal_era_wait"), Empire.YearNameIntervalYears, empire.YearsUntilYearName());
                float chance = EraChance(realm);
                if (TerminalIntel.Unit(TerminalIntel.Hash(order.Id, realm.getID(), order.Due)) >= chance)
                    return string.Format(LM.Get("terminal_fail_era"), Mathf.RoundToInt(chance * 100f));
                empire.ChangeYearName();
                LogNewEra(seat, empire);
                EmpireLawSystem.OnEraNameChanged(empire);
                return null;
            }
            case "empire":
                if (realm.GetEmpire() != null) return LM.Get("terminal_fail_generic");
                if (!EmpireCraftKingdomBehCheckEmpire.CanStartEmpireFormation(realm)) return Words(EmpireFormationService.Diagnose(realm));
            {
                // 称帝要君主本人出面：纯数据君主这时落成，办完并回(他照旧在位)
                Actor founder = Summon(seat, out bool fresh);
                if (founder == null) return LM.Get("terminal_fail_generic");
                bool crowned = EmpireCraftPlotsAddition.BecomeEmpireAndStartEnfeoff(founder);
                Dismiss(seat, founder, fresh);
                return crowned ? null : LM.Get("terminal_fail_generic");
            }
            case "fiscal":
                return FiscalExecute(seat, order);
            case "affairs":
                return AffairsExecute(seat, order);
            case "modern":
                return ModernExecute(seat, order);
            case "policy":
                return PolicyExecute(seat, order);
            case "build":
                return BuildExecute(seat, order);
            case "purse":
                return PurseExecute(seat, order);
            case "faction":
            case "minister":
                return CourtExecute(seat, order);
            case "plot":
            {
                // 亲自发起按人办(DecisionSystem.Launch 的人物版)：纯数据君主不用为点一下落成
                if (!seat.Who.Alive) return LM.Get("decision_outcome_unfit");
                string failed = EmpireCraft.Scripts.GeneralSystems.Decisions.DecisionSystem.Launch(seat.Who, order.Arg, order.Target);
                seat.NextDecisionOptions = 0f;
                return failed == null ? null : LM.Get(failed);
            }
            case "heir":
            {
                // 钦定并立为储君(只立不钦定，下一轮继承检查就照继承法改回去了)；没有实体的皇子只记族谱身份，
                // 不落成(立储不落成，即位才落成)
                PersonView heir = EmpireCraftKingdomBehCheckHeir.DesignationPool(realm).FirstOrDefault(person =>
                    order.Target >= 0L ? person.Body != null && person.Body.getID() == order.Target : person.Identity?.id == -order.Target);
                if (!heir.Alive) return LM.Get("terminal_fail_heir");
                realm.DesignateHeir(heir);
                realm.SetHeir(heir);
                return null;
            }
            case "abdicate":
            {
                // 禅让即是即位：没有实体的皇子这时落成，落成后照样要在储君人选里，不合格的并回人口
                PersonView pick = HeirTarget(realm, order.Target);
                Actor successor = pick.Body ?? (pick.Virtual
                    ? KinRoster.RealizeFirst(new[] { pick.Identity }, actor => EmpireCraftKingdomBehCheckHeir.HeirCandidates(realm).Contains(actor), 1)
                    : null);
                List<Actor> candidates = EmpireCraftKingdomBehCheckHeir.HeirCandidates(realm);
                City capital = realm.capital;
                if (successor == null || !successor.isAlive() || candidates == null || !candidates.Contains(successor) || capital == null)
                    return LM.Get("terminal_fail_heir");
                Empire empire = OwnEmpire(seat);
                if (empire != null)
                {
                    if (!empire.InstallHeadOfState(successor)) return LM.Get("terminal_fail_generic");
                }
                else
                {
                    // 照 Empire.InstallHeadOfState 的换法(任免按人走，见 KingdomRulers)：他在别国的君位、本国的君位都出缺，再坐上
                    Kingdom former = KingdomRulers.RealmOf(successor);
                    if (former != null && former != realm) KingdomRulers.Vacate(former);
                    KingdomRulers.Vacate(realm);
                    successor.joinCity(capital);
                    successor.setKingdom(realm);
                    if (!KingdomRulers.Appoint(realm, successor)) return LM.Get("terminal_fail_generic");
                }
                seat.Abdicated = true;
                return null;
            }
            case "audit":
                return AuditExecute(seat, realm, order);
            case "books_open":
                return BooksExecute(seat, realm, order);
            case "prov_create":
            case "prov_dissolve":
            case "prov_move":
                return DivisionExecute(seat, realm, order);
            case "explore":
            case "buy_map":
                return SurveyExecute(seat, realm, order);
            case "dejure_main":
            case "name_prefix":
            case "name_suffix":
                return AnnalsExecute(seat, realm, order);
            case "rename_realm":
            {
                float chance = ScaleChance(realm, RealmNameBase, RealmNameSlope);
                if (!ScaleRoll(order, realm, chance)) return string.Format(LM.Get("terminal_fail_era"), Mathf.RoundToInt(chance * 100f));
                // 照游戏里两个窗口改名的办法落地。王国：记成自定国名(KingdomWindowPatch.BeforeKingdomRename)——只写存名的话，
                // 每月按法理重拼国名时又改回去(群里 2026-11-12 "我改的国号怎么消失了")；帝国：现代政权、已另有称号的记成
                // 核心国的自定国名，其余改帝国名号(RealmRename.ApplyEmpire)
                Empire empire = OwnEmpire(seat);
                if (empire != null && realm.GetRegime()?.type != RegimeType.Modern && empire.GetEmpireFullName() == empire.GetBaseEmpireFullName())
                    empire.SetEmpireName(order.Arg);
                else
                {
                    realm.SetCustomCountryName(order.Arg);
                    realm.SetCustomCountrySuffix("");
                }
                return null;
            }
            case "rename_ruler":
            {
                float chance = ScaleChance(realm, RulerNameBase, RulerNameSlope);
                if (!ScaleRoll(order, realm, chance)) return string.Format(LM.Get("terminal_fail_era"), Mathf.RoundToInt(chance * 100f));
                RenameRuler(seat, order.Arg);
                return null;
            }
            case "purge":
            {
                int tier = order.Arg == "3" ? 2 : order.Arg == "2" ? 1 : 0;
                long treasury = realm.GetTreasuryBalance();
                if (treasury <= 0) return LM.Get("terminal_fail_treasury");
                long cost = treasury * PurgeShare[tier] / 1000;
                realm.AddMoney(-(int)Math.Min(int.MaxValue, cost));
                realm.AddCorruptionRate(-PurgeDrop[tier]);
                foreach (City city in realm.cities)
                    if (city?.data != null && !city.isRekt()) city.AddCorruptionRate(-PurgeDrop[tier] * 0.5d);
                return null;
            }
            case "appoint":
            case "dismiss":
            {
                Empire court = OwnEmpire(seat);
                List<OfficeObject> all = court?.data.centerOffice?.GetAllOffices(court);
                if (all == null || !int.TryParse(order.Arg, out int slot) || slot < 0 || slot >= all.Count || all[slot] == null)
                    return LM.Get("terminal_fail_generic");
                if (order.Kind == "dismiss")
                {
                    // 罢官(同 FactionPeople.Dismiss)：纯数据的官员 RemoveActor 也照实体的写法记历任、生平，扩展数据记不在任，官身留着
                    all[slot].RemoveActor();
                    return null;
                }
                // 按人任官：有实体的照 SetActor，没有实体的只任不要实体的官位(中枢、后宫都是)，官身记进扩展数据
                PersonView person = FactionPeople.Of(order.Target);
                if (!Serving(person) || !all[slot].Accepts(person)) return LM.Get("terminal_fail_office");
                if (all[slot].IsHarem() && !HelperFunc.OfficeSelector.EnterHarem(all[slot], person)) return LM.Get("terminal_fail_office");
                all[slot].SetPerson(person);
                return all[slot].actor_id == person.Id ? null : LM.Get("terminal_fail_office");
            }
            case "chief":
            {
                Empire court = OwnEmpire(seat);
                PersonView person = FactionPeople.Of(order.Target);
                if (court == null || !Serving(person)) return LM.Get("terminal_fail_generic");
                return court.SetCabinetLeader(person) ? null : LM.Get("terminal_fail_chief");
            }
            case "recruit":
            {
                // 招募新军：和军事页"组建新军"同一个入口，钱从国库出；没成时带上它给的缘由
                City home = World.world.cities.get(order.Target);
                if (home?.data == null || home.isRekt() || home.kingdom != realm) return LM.Get("terminal_fail_generic");
                return CorpsSystem.RaiseManual(realm, home, true) != null ? null : Words(CorpsSystem.LastManualFailure ?? "terminal_fail_generic");
            }
            case "road":
            {
                // 加强对一座城的管控(用户 2026-11-11 "政令到达不了的地方可以采取什么政策加强管控")：行政控制力按从都城出发的路程算，
                // 有路的地块阻力减半(AdministrativeControlSystem)，所以修一条官道通过去；按新修的段数扣库银
                City city = World.world.cities.get(order.Target);
                if (city?.data == null || city.isRekt() || city.kingdom != realm || realm.capital == null) return LM.Get("terminal_fail_generic");
                if (RoadBuildingSystem.ConnectByPower(realm.capital, city, out int built) < 0) return LM.Get("terminal_fail_road");
                if (built <= 0) return LM.Get("terminal_fail_road_done");
                realm.AddMoney(-built * RoadCost);
                AdministrativeControlSystem.Refresh(realm);
                return null;
            }
            case "vassal":
                return ExecuteVassal(seat, order);
            case "diplo":
            {
                Kingdom other = World.world.kingdoms.get(order.Target);
                DiplomacyActions.Action action = OpenActions().FirstOrDefault(a => Suffix(a.key) == order.Arg);
                if (other?.data == null || other.isRekt() || action == null && order.Arg != Trade && order.Arg != Submit) return LM.Get("terminal_fail_gone");
                if (order.Arg == Trade) return realm.isInWarWith(other) ? LM.Get("terminal_fail_gone") : Negotiate(seat, order, other, null);
                if (order.Arg == Submit) return SubmitTo(seat, order, other);
                bool free = order.Arg == "ally" && HostOf(other, seat) != null || order.Arg == "leave_alliance" && Allied(realm, other);
                string reason = free ? null : DiplomacyActions.Check(action, realm, other);
                if (reason != null) return Words(reason);
                return Negotiate(seat, order, other, action);
            }
        }
        return LM.Get("terminal_fail_generic");
    }

    // ───────── 待批：要人失职的案子 ─────────
    // (用户 2026-11-11 "还有派系给谁定罪这种""比如谁谁谁失守是否让其戴罪立功还是直接诛杀")
    // 律法本来是当场判完施刑(EmpireLawSystem.Prosecute)。这位君主被席位领着时，本国要人的军事失职(临阵脱逃、违抗军令)先不判，
    // 存成待批：依律论处(照原样量刑)、戴罪立功(不施刑、留任，吏治添弊)、诛杀(不是十恶而杀，君主添暴虐)。过 HoldSeconds 没批就依律论处。
    // 叛逆这类大罪不拦，照旧当场办
    internal sealed class Case
    {
        public long Id, ActorId, AccuserId, KingdomId;
        public LawType Type;
        public string ReasonKey, Name, LawName, Reason;
        public float Since;
    }

    private const int MaxCases = 8, CaseQuietMonths = 24;
    private static bool _passCase;

    // TerminalPatch 拦 EmpireLawSystem.Prosecute 时问这里：真 = 这案子终端接了(待批，或刚批过不再提)，原流程不走
    public static bool HoldsCase(Actor actor, LawType type, Kingdom kingdom, string reasonKey, Actor accuser) =>
        actor != null && HoldsCase(default, actor, type, kingdom, reasonKey, accuser);

    // 按人拦(人物版 Prosecute 没有实体的那一支：纯净地图下的数据官员、挂名统领)，同实体那一路，也守 _passCase
    public static bool HoldsCase(PersonView person, LawType type, Kingdom kingdom, string reasonKey, Actor accuser) =>
        HoldsCase(person, person.Body, type, kingdom, reasonKey, accuser);

    private static bool HoldsCase(PersonView person, Actor actor, LawType type, Kingdom kingdom, string reasonKey, Actor accuser)
    {
        if (_passCase || !Enabled || !_anyRuler || kingdom == null || actor == null && !person.Alive) return false;
        if (type != LawType.临阵脱逃 && type != LawType.违抗军令) return false;
        long id = actor != null ? actor.getID() : person.Id;
        if (id <= 0) return false;
        foreach (Seat seat in SeatByToken.Values)
        {
            if (!seat.Held || seat.RulerId == id || IsSeatRuler(seat, actor != null ? PersonView.Of(actor) : person)) continue;
            Empire empire = OwnEmpire(seat);
            if (seat.Realm != kingdom && (empire == null || kingdom.GetEmpire() != empire)) continue;
            bool notable = actor != null ? TranslateHelper.ShouldBroadcastLawActor(actor) : EmpireLawSystem.ShouldBroadcast(person);
            if (seat.Delegated || seat.Away != null || !notable) return false;
            if (seat.Cases.Any(held => held.ActorId == id)) return true;
            if (seat.Judged.TryGetValue(id, out int month) && MonthNow() - month < CaseQuietMonths) return true;
            if (seat.Cases.Count >= MaxCases) return false;
            string name = actor != null ? TranslateHelper.GetActorFullLogName(actor) : person.Name;
            seat.Cases.Add(new Case
            {
                Id = ++_seq, ActorId = id, AccuserId = accuser?.getID() ?? -1, KingdomId = kingdom.getID(), Type = type, ReasonKey = reasonKey,
                Name = TerminalIntel.Strip(name), LawName = TerminalIntel.Strip(EmpireLawSystem.GetLawName(type)),
                Reason = string.IsNullOrEmpty(reasonKey) ? "" : Words(reasonKey), Since = Time.realtimeSinceStartup
            });
            seat.NextDecrees = seat.NextState = 0f;
            return true;
        }
        return false;
    }

    private static void RunCases(Seat seat)
    {
        for (int i = seat.Cases.Count - 1; i >= 0; i--)
            if (Time.realtimeSinceStartup - seat.Cases[i].Since >= HoldSeconds) Judge(seat, seat.Cases[i], "law");
    }

    private static void Judge(Seat seat, Case held, string choice)
    {
        seat.Cases.Remove(held);
        seat.Judged[held.ActorId] = MonthNow();
        seat.NextDecrees = seat.NextState = 0f;
        // 按人认：案子记的是人物编号；待批期间并回了人口的(纯净地图下官员、将领多是纯数据)照族谱论处
        PersonView person = FactionPeople.Of(held.ActorId);
        Kingdom kingdom = World.world.kingdoms.get(held.KingdomId);
        if (!Serving(person) || kingdom?.data == null || kingdom.isRekt())
        {
            Notify(seat, string.Format(LM.Get("terminal_case_void"), held.Name));
            return;
        }
        Empire empire = kingdom.GetEmpire();
        Actor accuser = held.AccuserId >= 0 ? World.world.units.get(held.AccuserId) : null;
        switch (choice)
        {
            case "redeem":
                // 放过的代价照量刑天平"放过"一支(EmpireLawSystem 的 ApplyScaleCosts)：吏治添弊
                if (empire != null) MaladySystem.Aggravate(empire, MaladySystem.Graft, 2f);
                kingdom.AddCorruptionRate(0.005d);
                Notify(seat, string.Format(LM.Get("terminal_case_redeem"), held.Name));
                break;
            case "death":
            {
                LawEnforcementContext context = EmpireLawSystem.PrepareEnforcement(person, held.Type, kingdom);
                if (context == null || !EmpireLawSystem.ApplyPunishment(context, PunishmentLevel.死刑))
                {
                    Notify(seat, string.Format(LM.Get("terminal_case_void"), held.Name));
                    break;
                }
                if (!context.Grave) AddTyranny(seat, 3);
                if (empire != null && EmpireLawSystem.IsRoyalKin(person, kingdom)) empire.AddMandate(-2);
                Notify(seat, string.Format(LM.Get("terminal_case_death"), held.Name));
                break;
            }
            default:
                _passCase = true;
                try
                {
                    Sentence(person, held.Type, kingdom, held.ReasonKey, accuser);
                }
                finally
                {
                    _passCase = false;
                }
                Notify(seat, string.Format(LM.Get("terminal_case_law"), held.Name));
                break;
        }
    }

    // 交律法论处(按人，EmpireLawSystem.Prosecute 的人物版)：有实体的照原版当场拿获、按律论处；没有实体的(纯净地图下的数据官员)
    // 按族谱同一套量刑——案由、告发者进生平、天平、卷宗，同名罪的未发旧案一并了结
    private static LawEnforcementContext Sentence(PersonView person, LawType type, Kingdom kingdom, string reasonKey, Actor accuser,
        PersonView accuserPerson = default)
    {
        if (person.Body == null && !Serving(person)) return null;
        return EmpireLawSystem.Prosecute(person, type, kingdom, reasonKey, accuser, accuserPerson);
    }

    // ───────── 所领之君本人的几样(君主改纯数据后多半没有实体，按人读写) ─────────
    // 改元的史书与生平：有实体照原样；没有实体的照同一条日志署他的名、生平记进族谱
    private static void LogNewEra(Seat seat, Empire empire)
    {
        if (seat.Body != null)
        {
            TranslateHelper.LogEmperorNewYearName(seat.Body, empire);
            return;
        }
        PersonView emperor = seat.Who;
        if (!emperor.Exists || empire == null || !empire.HasYearName()) return;
        new WorldLogMessage(EmpireCraft.Scripts.GameLibrary.EmpireCraftWorldLogLibrary.history_emperor_new_year_name, empire.GetEmpireName(), empire.data.year_name, emperor.Name)
        {
            location = empire.CoreKingdom != null ? empire.CoreKingdom.location : default,
            color_special1 = empire.getColor()._color_text,
            color_special2 = empire.getColor()._color_text,
            color_special3 = empire.getColor()._color_text
        }.RecordIntoEmpire(empire);
        emperor.Note(string.Format(LM.Get("personal_history_new_year_name"), empire.data.year_name), "personal_history_new_year_name");
    }

    // 君主更名：有实体照原版改名；没有实体的改族谱与人物表里记的名字(落成时照族谱的名字)
    private static void RenameRuler(Seat seat, string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return;
        PersonView ruler = seat.Who;
        if (ruler.Body != null)
        {
            ruler.Body.setName(name);
            return;
        }
        // 姓、名拆开记(以后宗族改姓按名重拼，见 PersonView.SetSurname)：打的名字带着本姓的，去掉姓剩下的是名；
        // 不带本姓的(或族谱上没有这个人、拆不出姓的)只改全名，记的名不动——不把整个全名当名，免得改姓时拼成"姓+全名"
        var identity = ruler.Identity;
        string full = name.Trim();
        string given = null;
        string surname = identity?.surname ?? "";
        if (surname.Length > 0 && full.Length > surname.Length)
        {
            if (full.StartsWith(surname, StringComparison.Ordinal)) given = full.Substring(surname.Length).Trim();
            else if (full.EndsWith(surname, StringComparison.Ordinal)) given = full.Substring(0, full.Length - surname.Length).Trim();
        }
        if (string.IsNullOrEmpty(given)) given = null;
        if (identity != null)
        {
            identity.name = full;
            if (given != null) identity.given_name = given;
        }
        if (ruler.Record != null)
        {
            ruler.Record.name = full;
            if (given != null) ruler.Record.given = given;
        }
    }

    // 君主的暴虐值：有实体照 AddTyrantValue；没有实体的记在他官身上(同一个数，见 ActorExtension.SetTyrantValue)
    private static void AddTyranny(Seat seat, int amount)
    {
        PersonView ruler = seat.Who;
        if (ruler.Body != null)
        {
            ruler.Body.AddTyrantValue(amount);
            return;
        }
        var identity = ruler.Id > 0 ? PersonExtras.Get(ruler.Id)?.officeIdentity : null;
        if (identity != null) identity.ViolateLevel = Mathf.Clamp(Math.Max(0, identity.ViolateLevel) + amount, 0, 100);
    }
}
