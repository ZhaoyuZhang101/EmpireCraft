using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EmpireCraft.Scripts.Terminal;

// 来使：别国遣使上殿，当面提要求，君主答话即是决断(用户 2026-12-16 认可的参考稿 Tasks/ui-mockups/phone-diplomacy.png ②)。
//   · 几时来、为什么事来照两国眼下的情形(好感、兵势、接壤、战事、府库)，规矩与数值在 TerminalDiplomacy.json；
//   · 照办、拖延、回绝、扣使都落在世界里的真事上：割城、赔款、联姻、借道、参战、称臣，惹恼了真的集结开战；
//   · 拖得过一时，逼上门来的过一年再来，话一回比一回重；借出去的钱到期有还有赖；
//   · 来使、出使落下的情面另记一本账，随年月淡去(好感项 opinion_envoy_ties)。
// 只给席位上的君主：没人领着的国照旧由朝廷自理。进度随模组存档(SaveData.terminal_envoys)
public sealed class EnvoyCase
{
    public const string Here = "here", Away = "away", Wrath = "wrath", Debt = "debt";

    public long id, realm, from;
    public string kind, phase = Here;
    public int round = 1;
    // 这一步几时到期(月)：here 使者自去，away 再来，wrath 动手，debt 还钱
    public int due;
    // 来的是谁(族谱编号；-1 没有真人)
    public long envoy = -1L;
    // 所求之物：城、战争的编号，赔款的档，钱数
    public long subject = -1L;
    public int tier, amount;
    public float odds;
}

public sealed class EnvoyTie
{
    public long from, to;
    public int value;
    public double at;
}

public sealed class EnvoyLedger
{
    public long next = 1;
    public List<EnvoyCase> cases = new();
    public List<EnvoyTie> ties = new();
    // 每一国上回来使是几月
    public Dictionary<long, int> last = new();
}

public static class EnvoyBook
{
    internal static EnvoyLedger Data = new();
    private static readonly Dictionary<(long, long), EnvoyTie> Ties = new();

    public static void ResetWorldState()
    {
        Data = new EnvoyLedger();
        Ties.Clear();
    }

    public static EnvoyLedger Save() => Data;

    public static void Load(EnvoyLedger saved)
    {
        ResetWorldState();
        if (saved == null) return;
        Data = saved;
        Data.cases = (saved.cases ?? new List<EnvoyCase>()).Where(item => item?.kind != null).ToList();
        Data.ties = (saved.ties ?? new List<EnvoyTie>()).Where(item => item != null).ToList();
        Data.last ??= new Dictionary<long, int>();
        foreach (EnvoyTie tie in Data.ties) Ties[(tie.from, tie.to)] = tie;
    }

    // 好感项：main 记着 target 的情面
    public static int Opinion(Kingdom main, Kingdom target) =>
        Ties.Count > 0 && main?.data != null && target?.data != null && Ties.TryGetValue((main.id, target.id), out EnvoyTie tie) ? Value(tie) : 0;

    private static int Value(EnvoyTie tie) =>
        TerminalDiplomacyRules.Faded(TerminalDiplomacyRules.Config, tie.value, (float)((World.world.getCurWorldTime() - tie.at) / 60d));

    public static void Shift(Kingdom a, Kingdom b, int delta)
    {
        if (a?.data == null || b?.data == null || a == b || delta == 0) return;
        foreach ((Kingdom main, Kingdom target) in new[] { (a, b), (b, a) })
        {
            if (!Ties.TryGetValue((main.id, target.id), out EnvoyTie tie))
                Data.ties.Add(Ties[(main.id, target.id)] = tie = new EnvoyTie { from = main.id, to = target.id, at = World.world.getCurWorldTime() });
            tie.value = TerminalDiplomacyRules.Goodwill(TerminalDiplomacyRules.Config, Value(tie), delta);
            tie.at = World.world.getCurWorldTime();
        }
    }

    // 亡了的国、淡尽的情面销账
    internal static void Prune()
    {
        bool Gone(long id) => World.world.kingdoms.get(id) is not { } kingdom || kingdom.data == null || kingdom.isRekt();
        Data.cases.RemoveAll(item => Gone(item.realm) || Gone(item.from));
        foreach (EnvoyTie tie in Data.ties.Where(tie => Gone(tie.from) || Gone(tie.to) || Value(tie) == 0).ToList())
        {
            Data.ties.Remove(tie);
            Ties.Remove((tie.from, tie.to));
        }
    }
}

public static partial class TerminalHost
{
    private const int MaxSuitors = 10;
    private static int _envoyPrune = -1;

    private static string DipF(string key, params object[] args) => string.Format(LM.Get(key), args);

    // 来使的话：近代国家有自己的说法(键尾 _m)，没另写的照旧
    private static string EnvoyWords(string key, bool modern)
    {
        string text = modern ? LM.Get(key + "_m") : null;
        return string.IsNullOrEmpty(text) || text == key + "_m" ? LM.Get(key) : text;
    }

    private static bool Standing(Kingdom kingdom) => kingdom?.data != null && !kingdom.isRekt();

    private static EnvoyDemand DemandOf(EnvoyCase item) => TerminalDiplomacyRules.Config.demands.FirstOrDefault(demand => demand.id == item.kind);

    private static List<EnvoyCase> CasesOf(Seat seat) => seat.Realm?.data == null ? new List<EnvoyCase>()
        : EnvoyBook.Data.cases.Where(item => item.realm == seat.Realm.id && item.phase == EnvoyCase.Here).ToList();

    private static DiplomacyActions.Action ActionOf(string suffix) =>
        DiplomacyActions.Groups.SelectMany(group => group.actions).FirstOrDefault(action => Suffix(action.key) == suffix);

    // ───────── 每月 ─────────
    private static void RunEnvoys(Seat seat)
    {
        int month = MonthNow();
        Kingdom realm = seat.Realm;
        if (seat.EnvoyMonth == month || !Standing(realm)) return;
        seat.EnvoyMonth = month;
        if (_envoyPrune != month / 12)
        {
            _envoyPrune = month / 12;
            EnvoyBook.Prune();
        }
        foreach (EnvoyCase item in EnvoyBook.Data.cases.Where(item => item.realm == realm.id && item.due <= month).ToList())
        {
            Kingdom from = World.world.kingdoms.get(item.from);
            if (!Standing(from) || DemandOf(item) == null || realm.isInWarWith(from) && item.phase != EnvoyCase.Debt)
            {
                EnvoyBook.Data.cases.Remove(item);
                continue;
            }
            switch (item.phase)
            {
                case EnvoyCase.Here:
                    EnvoyExpire(seat, item, from);
                    break;
                case EnvoyCase.Away:
                    EnvoyReturn(seat, item, from);
                    break;
                case EnvoyCase.Wrath:
                    EnvoyBook.Data.cases.Remove(item);
                    if (UnityEngine.Random.value < item.odds && WarGate.CanDeclare(from, realm) &&
                        WarMuster.Declare(from, realm, EmpireWarType.None, WarGoal.夺城))
                        Notify(seat, DipF("tdip_wrath", DipName(from)), "war");
                    break;
                case EnvoyCase.Debt:
                    EnvoyBook.Data.cases.Remove(item);
                    float will = TerminalDiplomacyRules.Config.loan_odds + DiplomacyLedger.Opinion(from, realm) / 200f;
                    int back = Mathf.RoundToInt(item.amount * TerminalDiplomacyRules.Config.loan_back);
                    bool paid = !realm.isInWarWith(from) && from.GetMoney() >= back && UnityEngine.Random.value < will;
                    if (paid)
                    {
                        from.AddMoney(-back);
                        realm.AddMoney(back);
                    }
                    else EnvoyBook.Shift(realm, from, -8);
                    Notify(seat, DipF(paid ? "tdip_loan_back" : "tdip_loan_lost", DipName(from), back), "order");
                    break;
            }
        }
        TerminalDiplomacyConfig rules = TerminalDiplomacyRules.Config;
        if (EnvoyBook.Data.cases.Any(item => item.realm == realm.id && item.phase == EnvoyCase.Here)) return;
        // 头一个月只记个数：刚坐上来就有人闯殿，看着突兀
        if (!EnvoyBook.Data.last.TryGetValue(realm.id, out int last))
        {
            EnvoyBook.Data.last[realm.id] = month - rules.gap_months + 2;
            return;
        }
        if (month - last < rules.gap_months || UnityEngine.Random.value >= rules.chance) return;
        EnvoyArrive(seat, month);
    }

    private static void EnvoyArrive(Seat seat, int month)
    {
        Kingdom realm = seat.Realm;
        HashSet<Kingdom> near = DiplomacyLedger.NeighboursOf(realm);
        var busy = new HashSet<long>(EnvoyBook.Data.cases.Where(item => item.realm == realm.id).Select(item => item.from));
        List<Kingdom> suitors = seat.Known.Select(id => World.world.kingdoms.get(id))
            .Where(other => Standing(other) && other != realm && !busy.Contains(other.id) && HostOf(other, seat) == null && !realm.isInWarWith(other) &&
                            !other.IsInSameEmpire(realm) && (other.GetEmpire() == null || other.IsEmpire()) && other.HasRulerPerson())
            .OrderByDescending(near.Contains).ThenBy(_ => UnityEngine.Random.value).Take(MaxSuitors).OrderBy(_ => UnityEngine.Random.value).ToList();
        foreach (Kingdom from in suitors)
        {
            Func<string, float> gauge = EnvoyGauge(realm, from, near.Contains(from));
            EnvoyDemand demand = TerminalDiplomacyRules.Pick(TerminalDiplomacyRules.Config.demands, gauge, UnityEngine.Random.value);
            if (demand == null) continue;
            var item = new EnvoyCase { id = EnvoyBook.Data.next++, realm = realm.id, from = from.id, kind = demand.id, due = month + TerminalDiplomacyRules.Config.expire_months };
            if (!EnvoySubject(item, realm, from)) continue;
            item.envoy = EnvoyPerson(from);
            EnvoyBook.Data.cases.Add(item);
            EnvoyBook.Data.last[realm.id] = month;
            Notify(seat, DipF("tdip_came", DipName(from), LM.Get("tdip_c_" + item.kind)), "order");
            return;
        }
    }

    // 两国之间的读数：开销大的(兵力、邻国)用到才算，算过就记着
    private static Func<string, float> EnvoyGauge(Kingdom realm, Kingdom from, bool near)
    {
        var known = new Dictionary<string, float>();
        float Open(string action, Kingdom a, Kingdom b) => DiplomacyActions.Check(ActionOf(action), a, b) == null ? 1f : 0f;
        return key =>
        {
            if (known.TryGetValue(key, out float value)) return value;
            return known[key] = key switch
            {
                "opinion" => DiplomacyLedger.Opinion(from, realm), "ratio" => ArmyRatio(from, realm), "near" => near ? 1f : 0f,
                "city" => EnvoyCity(realm, from) != null ? 1f : 0f, "bound" => WarGate.Forbidden(from, realm) ? 1f : 0f,
                "same" => DiplomacyLedger.SameBloc(from, realm) ? 1f : 0f, "modern" => ModernOf(realm) != null ? 1f : 0f,
                "theirwar" => from.hasEnemies() ? 1f : 0f, "join" => EnvoyWar(realm, from) != null ? 1f : 0f,
                "passage" => MilitaryAccessSystem.Find(realm, from) == null ? Open("access_short", from, realm) : 0f,
                "marry" => Open("marry", realm, from) > 0f && RoyalMarriageSystem.HasMatch(realm, from) ? 1f : 0f, "ally" => Open("ally", realm, from), "pact" => Open("pact", realm, from),
                "submit" => SubmitBlock(from, realm, out _) == null ? 1f : 0f,
                "poor" => from.GetMoney() < EnvoyLoan(realm, from) && realm.GetMoney() > EnvoyLoan(realm, from) * 3 ? 1f : 0f, _ => float.NaN
            };
        };
    }

    // a 的兵力是 b 的几倍(连同各自的属下)
    private static float ArmyRatio(Kingdom a, Kingdom b) =>
        Mathf.Clamp(DiplomacyLedger.StrengthOf(a, true).army / Mathf.Max(1f, DiplomacyLedger.StrengthOf(b, true).army), 0.01f, 99f);

    private static int EnvoyLoan(Kingdom realm, Kingdom from) =>
        Mathf.RoundToInt(TerminalDiplomacyRules.Config.loan_per_city * Math.Min(CityCount(realm), CityCount(from)));

    // 看上哪座城：挨着它的、不是都城的，挑最小的
    private static City EnvoyCity(Kingdom realm, Kingdom from) => realm.cities?.Where(city => city?.data != null && !city.isRekt() && city != realm.capital &&
        city.neighbours_kingdoms != null && city.neighbours_kingdoms.Contains(from)).OrderBy(PeaceTermRules.CityValue).FirstOrDefault();

    private static War EnvoyWar(Kingdom realm, Kingdom from) => from.getWars().FirstOrDefault(war => war?.data != null && !war.hasEnded() &&
        CanJoinWar(war, realm, from, war.isAttacker(from) ? war.main_defender : war.main_attacker));

    private static Kingdom WarFoe(War war, Kingdom side) => war == null ? null : war.isAttacker(side) ? war.main_defender : war.main_attacker;

    private static bool EnvoySubject(EnvoyCase item, Kingdom realm, Kingdom from)
    {
        switch (item.kind)
        {
            case "city":
                item.subject = EnvoyCity(realm, from)?.getID() ?? -1L;
                return item.subject >= 0;
            case "silver":
                item.tier = ArmyRatio(from, realm) >= 1.6f ? 1 : 0;
                item.amount = (int)Math.Min(int.MaxValue, PeaceTermRules.IndemnityAmount(realm, item.tier));
                return item.amount > 0;
            case "help":
                item.subject = EnvoyWar(realm, from)?.getID() ?? -1L;
                return item.subject >= 0;
            case "loan":
                item.amount = EnvoyLoan(realm, from);
                return true;
            case "gift":
                item.amount = (int)Math.Min(from.GetMoney() / 20, EnvoyLoan(realm, from));
                return item.amount > 0;
            default:
                return true;
        }
    }

    // 使者：对方朝中的官，挑个口才好的；没有官的用无名使者
    private static long EnvoyPerson(Kingdom from)
    {
        Empire empire = from.GetEmpire();
        List<PersonView> people = (empire != null && empire.CoreKingdom == from && CourtSystem.Applies(empire) ? CourtSystem.CouncilPeople(empire) : CourtSystem.CoreOfficeHolders(from))
            .Where(person => person.Alive && person.Adult && person.Identity != null && !person.IsKing).Take(12).ToList();
        return people.Count == 0 ? -1L : people.OrderByDescending(Tongue).Take(4).ElementAt(UnityEngine.Random.Range(0, Math.Min(4, people.Count))).Identity.id;
    }

    private static int Tongue(PersonView person)
    {
        int[] talents = PrinceBook.Talents(person.Identity.id, person);
        return Mathf.Clamp((talents[0] + talents[2]) / 2, 5, 95);
    }

    private static void EnvoyReturn(Seat seat, EnvoyCase item, Kingdom from)
    {
        item.round = Math.Min(TerminalDiplomacyRules.Config.rounds, item.round + 1);
        // 一年过去所求的换了样：城已易主，重挑一座；没得挑了就此作罢
        if (!EnvoySubject(item, seat.Realm, from) || DiplomacyLedger.Opinion(from, seat.Realm) > TerminalDiplomacyRules.Config.warm)
        {
            EnvoyBook.Data.cases.Remove(item);
            return;
        }
        item.phase = EnvoyCase.Here;
        item.due = MonthNow() + TerminalDiplomacyRules.Config.expire_months;
        EnvoyBook.Data.last[seat.Realm.id] = MonthNow();
        Notify(seat, DipF("tdip_again", DipName(from), LM.Get("tdip_c_" + item.kind)), "order");
    }

    // 久不答话：使者自去。逼上门来的当作回绝，机会减半
    private static void EnvoyExpire(Seat seat, EnvoyCase item, Kingdom from)
    {
        EnvoyBook.Shift(from, seat.Realm, -5);
        EnvoyDemand demand = DemandOf(item);
        float wrath = demand.hostile ? demand.opts.Max(option => option.wrath) / 2f : 0f;
        EnvoyClose(item, seat.Realm, from, wrath);
        Notify(seat, DipF("tdip_left", DipName(from)), "order");
    }

    // 了结；惹恼了的留一笔，几个月后看动不动手
    private static void EnvoyClose(EnvoyCase item, Kingdom realm, Kingdom from, float wrath)
    {
        EnvoyBook.Data.last[realm.id] = MonthNow();
        float odds = TerminalDiplomacyRules.WrathOdds(TerminalDiplomacyRules.Config, wrath, ArmyRatio(from, realm), item.round);
        if (odds <= 0f)
        {
            EnvoyBook.Data.cases.Remove(item);
            return;
        }
        item.phase = EnvoyCase.Wrath;
        item.odds = odds;
        item.due = MonthNow() + TerminalDiplomacyRules.Config.wrath_months;
    }

    // ───────── 答话 ─────────
    private static int EnvoyPrice(Seat seat, EnvoyCase item, EnvoyOption option) => TerminalDiplomacyRules.Price(TerminalDiplomacyRules.Config, option, CityCount(seat.Realm), item.kind == "silver" ? item.amount : 0);

    private static string EnvoyBlocked(Seat seat, EnvoyCase item, EnvoyOption option)
    {
        if (option.id == "delay" && item.round >= TerminalDiplomacyRules.Config.rounds) return LM.Get("tdip_no_delay");
        int need = EnvoyPrice(seat, item, option) + (item.kind == "loan" && option.id == "grant" ? item.amount : 0);
        return need > 0 && seat.Realm.GetMoney() < need ? LM.Get("tdip_no_money") : null;
    }

    private static void EnvoyAnswer(Seat seat, EnvoyCase item, string choice)
    {
        Kingdom realm = seat.Realm, from = World.world.kingdoms.get(item.from);
        EnvoyOption option = DemandOf(item)?.opts.FirstOrDefault(found => found.id == choice);
        if (option == null || item.phase != EnvoyCase.Here || option.id == "table" || !Standing(from)) return;
        if (EnvoyBlocked(seat, item, option) is string off)
        {
            DipNote(seat, off, false);
            return;
        }
        int price = EnvoyPrice(seat, item, option);
        if (price > 0)
        {
            realm.AddMoney(-price, TreasuryCategory.Diplomacy);
            if (option.id != "grant" || item.kind == "protest") from.AddMoney(price);
        }
        if (option.id == "delay")
        {
            bool won = UnityEngine.Random.value < TerminalDiplomacyRules.DelayOdds(TerminalDiplomacyRules.Config, option.odds, DiplomacyLedger.Opinion(from, realm), ArmyRatio(from, realm));
            if (won) EnvoyGain(seat, from, option);
            item.phase = EnvoyCase.Away;
            // 拖不成的转眼又来，话更重
            item.due = MonthNow() + (won ? TerminalDiplomacyRules.Config.return_months : 2);
            EnvoyBook.Data.last[realm.id] = MonthNow();
            DipNote(seat, DipF(won ? "tdip_r_delay" : "tdip_r_delay_l", DipName(from)), won);
            return;
        }
        if (option.id == "grant" && EnvoyGrant(seat, item, from) is string failure)
        {
            DipNote(seat, failure, false);
            return;
        }
        EnvoyGain(seat, from, option);
        if (item.phase == EnvoyCase.Debt) EnvoyBook.Data.last[realm.id] = MonthNow();
        else EnvoyClose(item, realm, from, option.wrath);
        DipNote(seat, DipF("tdip_r_" + option.id, DipName(from)), option.id != "detain" && option.id != "refuse");
    }

    private static void EnvoyGain(Seat seat, Kingdom from, EnvoyOption option)
    {
        foreach (KeyValuePair<string, float> gain in option.gain)
        {
            int value = Mathf.RoundToInt(gain.Value);
            if (gain.Key == "goodwill") EnvoyBook.Shift(from, seat.Realm, value);
            else if (gain.Key == "mandate") OwnEmpire(seat)?.AddMandate(value);
            else if (gain.Key == "renown") seat.Who.AddRenown(value);
        }
    }

    // 照办：所求的真给出去。办不成给缘由
    private static string EnvoyGrant(Seat seat, EnvoyCase item, Kingdom from)
    {
        Kingdom realm = seat.Realm;
        string reason = null;
        switch (item.kind)
        {
            case "city":
                City city = World.world.cities.get(item.subject);
                if (city?.data == null || city.isRekt() || city.kingdom != realm) return LM.Get("terminal_fail_gone");
                WarGoalSystem.QueueCession(city, from);
                Truce(realm, from);
                break;
            case "silver":
                (double share, bool installments) = PeaceTermRules.IndemnityTiers[item.tier];
                WarReparationsSystem.Impose(realm, from, share, installments);
                Truce(realm, from);
                break;
            case "passage":
                reason = DiplomacyActions.Do(ActionOf("access_short"), from, realm, DiplomacyActions.Goals[0]);
                break;
            case "marry":
            case "ally":
            case "pact":
                reason = DiplomacyActions.Do(ActionOf(item.kind), realm, from, DiplomacyActions.Goals[0]);
                break;
            case "help":
                War war = World.world.wars.get(item.subject);
                if (war?.data == null || war.hasEnded() || !CanJoinWar(war, realm, from, WarFoe(war, from))) return LM.Get("terminal_fail_gone");
                if (war.isAttacker(from)) war.joinAttackers(realm);
                else war.joinDefenders(realm);
                break;
            case "loan":
                realm.AddMoney(-item.amount, TreasuryCategory.Diplomacy);
                from.AddMoney(item.amount);
                item.phase = EnvoyCase.Debt;
                item.due = MonthNow() + TerminalDiplomacyRules.Config.loan_months;
                break;
            case "submit":
                reason = DoSubmit(from, realm);
                break;
            case "gift":
                int amount = (int)Math.Min(item.amount, Math.Max(0L, from.GetMoney()));
                from.AddMoney(-amount);
                realm.AddMoney(amount, TreasuryCategory.Gift);
                break;
        }
        return reason == null ? null : Words(reason);
    }

    // 互不相犯：停战的年月从今天起算
    private static void Truce(Kingdom a, Kingdom b)
    {
        if (World.world.diplomacy?.getRelation(a, b)?.data is { } relation) relation.timestamp_last_war_ended = World.world.getCurWorldTime();
    }

    // ───────── 给手机 ─────────
    private static JObject EnvoyJson(Seat seat, EnvoyCase item)
    {
        Kingdom realm = seat.Realm, from = World.world.kingdoms.get(item.from);
        EnvoyDemand demand = DemandOf(item);
        if (demand == null || !Standing(from) || item.phase != EnvoyCase.Here || item.realm != realm.id) return null;
        TerminalDiplomacyConfig rules = TerminalDiplomacyRules.Config;
        float ratio = ArmyRatio(from, realm);
        int opinion = DiplomacyLedger.Opinion(from, realm);
        PersonView envoy = LifeOf(item.envoy);
        string thing = item.kind switch
        {
            "city" => World.world.cities.get(item.subject)?.data?.name ?? "", "help" => DipName(WarFoe(World.world.wars.get(item.subject), from)), _ => item.amount.ToString()
        };
        string say = "tdip_c_" + item.kind + "_" + (demand.hostile ? item.round : 1);
        bool modern = ModernOf(from) != null;
        var opts = new JArray();
        foreach (EnvoyOption option in demand.opts)
        {
            int price = EnvoyPrice(seat, item, option);
            var gains = new JArray();
            foreach (KeyValuePair<string, float> gain in option.gain)
                if (gain.Key != "mandate" || OwnEmpire(seat) != null)
                    gains.Add(new JObject { ["k"] = gain.Key, ["n"] = LM.Get("tdip_g_" + gain.Key), ["v"] = Mathf.RoundToInt(gain.Value) });
            var row = new JObject { ["id"] = option.id, ["label"] = string.Format(EnvoyWords("tdip_o_" + item.kind + "_" + option.id, modern), DipName(from), DipName(realm), thing), ["gain"] = gains };
            if (price > 0) row["cost"] = price;
            if (option.odds < 1f) row["odds"] = Mathf.RoundToInt(TerminalDiplomacyRules.DelayOdds(rules, option.odds, opinion, ratio) * 100f);
            if (option.wrath > 0f) row["wrath"] = Mathf.RoundToInt(TerminalDiplomacyRules.WrathOdds(rules, option.wrath, ratio, item.round) * 100f);
            if (EnvoyBlocked(seat, item, option) is string off) row["off"] = off;
            opts.Add(row);
        }
        Empire empire = OwnEmpire(seat);
        var json = new JObject
        {
            ["id"] = item.id, ["from"] = from.id.ToString(), ["realm"] = DipName(from), ["title"] = LM.Get("tdip_c_" + item.kind), ["bg"] = demand.bg,
            ["name"] = envoy.Alive ? envoy.Name : LM.Get("tdip_envoy"), ["kin"] = envoy.Alive ? item.envoy.ToString() : "envoy" + item.from,
            ["look"] = envoy.Alive ? Look(envoy, from) : LookText(true, 42, "minister", from),
            ["mood"] = LM.Get(demand.hostile ? "tdip_mood_" + Math.Min(3, item.round) : opinion >= rules.warm ? "tdip_mood_warm" : "tdip_mood_calm"),
            ["say"] = string.Format(EnvoyWords(say, modern), DipName(from), DipName(realm), thing), ["opts"] = opts, ["left"] = Math.Max(0, item.due - MonthNow()),
            ["round"] = item.round, ["rounds"] = demand.hostile ? rules.rounds : 1,
            ["prestige"] = empire != null ? empire.Legitimacy : Mathf.RoundToInt(Authority(realm)), ["opinion"] = opinion, ["force"] = Mathf.RoundToInt(100f / (1f + ratio))
        };
        return WithFlag(json, from);
    }

    // ───────── 来使的事上天平 ─────────
    // 要抵的分量：逼上门来的照所求之物的几成；有求而来的照这桩事平常的要价减去它的急切
    private static int EnvoyNeed(Seat seat, EnvoyCase item, Kingdom from)
    {
        EnvoyDemand demand = DemandOf(item);
        double value = item.kind switch
        {
            "city" => World.world.cities.get(item.subject) is { } city && city.data != null ? PeaceTermRules.CityValue(city) : 0,
            "silver" => PeaceTermRules.MoneyValue(seat.Realm, item.amount), _ => 0
        };
        if (value > 0) return (int)Math.Round(value * demand.price);
        int usual = ScaleDeals.ContainsKey(item.kind) ? Need(item.kind, seat.Realm, from) : 0;
        double eager = item.kind == "help" && WarFoe(World.world.wars.get(item.subject), from) is { } foe
            ? PeaceTermRules.RealmValue(foe) * WarShare : PeaceTermRules.RealmValue(from) * TerminalDiplomacyRules.Config.eager_share;
        return (int)Math.Round(Math.Min(0, usual) - eager);
    }

    private static void EnvoyTable(Seat seat, EnvoyCase item, string choice)
    {
        Kingdom realm = seat.Realm, from = World.world.kingdoms.get(item.from);
        EnvoyDemand demand = DemandOf(item);
        if (demand == null || item.phase != EnvoyCase.Here || !Standing(from) || demand.opts.All(option => option.id != "table")) return;
        List<Term> terms = ParseTerms(choice, realm, from);
        int need = EnvoyNeed(seat, item, from);
        if (!Persuaded(seat, choice, from, terms, need, out string aside))
        {
            // 谈崩了：逼上门来的过些日子再来，有求而来的扫兴而去
            EnvoyBook.Shift(from, realm, -3);
            EnvoyBook.Data.last[realm.id] = MonthNow();
            if (demand.hostile)
            {
                item.phase = EnvoyCase.Away;
                item.due = MonthNow() + 3;
            }
            else EnvoyBook.Data.cases.Remove(item);
            DipNote(seat, DipF("tdip_r_table_l", DipName(from)) + aside, false);
            return;
        }
        string failure = demand.hostile ? null : EnvoyGrant(seat, item, from);
        if (failure != null)
        {
            DipNote(seat, failure, false);
            return;
        }
        Settle(realm, from, null, terms);
        if (demand.hostile) Truce(realm, from);
        EnvoyBook.Shift(from, realm, 8);
        EnvoyClose(item, realm, from, 0f);
        DipNote(seat, DipF("tdip_r_table", DipName(from)) + aside, true);
    }
}
