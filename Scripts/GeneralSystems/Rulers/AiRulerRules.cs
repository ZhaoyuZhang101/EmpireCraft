using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

namespace EmpireCraft.Scripts.GeneralSystems;

// AI 君主能办的一件事(见根目录 AiRuler.json)
public sealed class AiRulerAct
{
    public string id = "", power = "", note = "";
    // 要点名一国
    public bool target;
    // 要点名一人：子嗣(族谱编号)、官员(人物编号)
    public bool person;
    // 要点一座城
    public bool city;
    // 能点一国，也能不点(决议里有的要对象国)
    public bool aim;
    // 一回能办几件：不同的城、不同的官职
    public bool many;
    // 自拟的名字：最多几个字，写的是 AiRulerRules 里那一项的名目；空 = 不是自拟的
    public string free = "";
    // 点的是别的编号(敌城、军)：由 AiRulerReach 自己认，见各事的说明
    public bool pick;
    public bool Points => target || person || city || pick;
    // 对方对本国的好感至少多少才答应；不写就是不问对方
    public int? opinion;
    public List<string> goals = new(), values = new();
}

// 回话里要办的一件事
public sealed class AiRulerOrder
{
    public string Act = "", Value = "", Why = "";
    public long Target = -1L;
}

public sealed class AiRulerReply
{
    public string Strategy = "", Title = "", Reason = "";
    // 生气七样(见 AiRulerLively)：诏书原话、心绪、批红、立誓、国书、回书、对神谕的回话、关口上的一句话、对身边人的答复
    public string Edict = "", Heart = "", Belief = "", Answer = "", Charge = "";
    // 【天命】里这回办妥的几条(H 编号)
    public readonly List<int> Kept = new();
    public readonly List<(int memo, string how, string say)> Rulings = new();
    public readonly List<(long target, string how, string text)> Vows = new();
    public readonly List<(long to, string kind, string text)> Letters = new();
    public readonly List<(int letter, string text)> Replies = new();
    public readonly Dictionary<int, string> Lines = new();
    public readonly List<(int aide, string grant, string say)> Grants = new();
    public readonly List<AiRulerOrder> Orders = new();
    // 另立的方略；没写就是照旧
    public AiRulerPlan Plan;
}

// 说过要办的一件：方略里的一步、每回办的一件事都是。办到哪儿了每月核一遍(见 AiRulerTally)
public class AiRulerTrack
{
    public const int Going = 1, Done = 2, Stalled = 3, Failed = 4;
    // 0 是还没记过的(旧档)，读档时照 done 补上
    public int state;
    // size 是要办到的数，start 是开头的数，now 是上回核的数
    public long target_id = -1L, size, start, now;
    public bool done;
    // 上回有进展、了结的时间；到哪天为止(小于 0 不限)
    public double moved = -1d, closed = -1d, until = -1d;
    // 了结时办到了几成、是哪一年、后来怎样
    public float reached;
    public string closed_era = "", later = "";
}

// 方略里的一步：结好、取地、休养、练兵、安民，或别的(见 AiRulerCourse)
public sealed class AiRulerStep : AiRulerTrack
{
    public string kind = "", text = "", name = "";
    public long target = -1L;
}

// 管几年的方略(用户 2026-12-16 "感觉ai执政感觉影响力有限")：平时的行军、开战、花钱也照它走，见 AiRulerBook.Aims、Spares、Guards 与 AiRulerCourse
public sealed class AiRulerPlan
{
    public double at, until;
    public int years;
    public string era = "";
    public List<AiRulerStep> steps = new();
    // 先打的、几年不主动开战的、留兵提防的
    public List<long> first = new(), spare = new(), guard = new();
    // 每月盈余怎么分，合计一百
    public int army, build, relief, keep;
}

// 放权的一挡(用户 2026-12-17 "ai操控国家可以再自由一点""玩家可以调挡位")：一回几件、动用国库几成；
// opinion 加在要对方的好感上，power 乘在要强过对方的倍数上；tax 一次至多挪几个百分点；summon 一回能召见几人，多问一次多花钱
public sealed class AiRulerFreedom
{
    public int acts = 5, spend = 3, opinion, tax = 10, name_years = 10, summon;
    public float power = 1f;
    // 一年例行议政几回(放手那挡半年一议，见 AiRulerReach.Month)
    public int councils = 1;
}

// 详略的一挡：国情里列几国、几城、前几回，每件事的缘由、理由、方略写几个字，回话上限；reads、writes 是估花费用的字数；note 写在国情里
public sealed class AiRulerDetail
{
    public int targets = 10, cities = 12, past = 4, why = 16, reason = 320, strategy = 90, tokens = 7000, reads = 4000, writes = 800;
    public string note = "";
}

// 对人物下手的数目(见 AiRulerHands)：妃嫔至多几位、纳几岁以下的、几年求嗣一回、同一家豪族几年才再打压、下狱几年、
// 下狱、赐死、贬黜、赐爵时他那一派的圣眷与怨望各动多少(赐死另给别派添怨)、赐死后几位亲族记血仇
public sealed class AiRulerHandRules
{
    public int consorts_most = 12, bride_age = 25, beget_gap_years = 1, clan_gap_years = 3, jail_years = 5, avengers = 2;
    public float jail_favor = -6f, jail_grievance = 8f, death_favor = -20f, death_grievance = 25f, death_others = 3f, demote_favor = -6f, demote_grievance = 10f, ennoble_favor = 4f;
}

// 额度怎么算：本机的不花钱；知道单价的按元；不知道单价的按 token；充值的按余额
public enum AiBudgetKind { Free, Money, Tokens, Prepaid }

// AI 执政的规则(用户 2026-12-16 "可不可以只让他操作指定的国家""为什么不直接限制credit呢")。
// 数值、嘱咐、可办之事都在根目录 AiRuler.json；这里只管估花费、拼嘱咐、认回话，不碰世界对象，也不联网
// 生气七样的数目与说法(用户 2026-12-19"让别人感觉到这个国家是活的")：人格与记忆、朝议、天意、诏书国书、神谕、一生关口、左右。
// 数目、特质的说法、身边人所图都在 AiRuler.json 的 lively 里
public sealed class AiRulerLively
{
    public int memories = 12, brief_memories = 6, fade_years = 8, elder_fade_years = 15, vow_years = 10, vows = 3, memo_most = 3, aides = 4,
        omen_least = 6, omen_good_least = 4, omen_gap_years = 3, oracle_gap_months = 1, oracles_kept = 12, moments_kept = 40, letters_kept = 30, letters = 2,
        charge_years = 5, charges_most = 6, talk_gap_months = 1;
    public int edict_chars = 60, heart_chars = 30, say_chars = 40, answer_chars = 90, letter_chars = 90, vow_chars = 30, line_chars = 40, oracle_chars = 40, charge_chars = 30;
    public int faith_obey = 6, faith_half = 2, faith_reject = -8, lean_grant = 12, lean_part = 4, lean_deny = -14, lean_sore = 25, lean_drift = 2,
        favor_adopt = 8, favor_half = 3, grievance_reject = 6, grievance_shelve = 2, renown_grant = 5;
    // 好战、守成的特质(随本人时)；坏的、好的神力；上屏要大诏的事
    public List<string> warlike_traits = new(), meek_traits = new(), omen_bad = new(), omen_good = new(), grave_acts = new(), grave_causes = new(), letter_kinds = new();
    // 特质的说法、神力的叫法、身边人的身份与所图、所图的话、奏章的说法
    public Dictionary<string, string> traits = new(), omens = new(), roles = new(), aims = new(), whispers = new(), memos = new();
    // 生气开着时添在嘱咐末尾(各国一样，命中缓存)
    public string system = "";
}

// 左右天下大势的几样的数目(见 AiRulerReach，用户 2026-12-20"ai能影响世界格局还是太有限了")，都在 AiRuler.json 的 reach 里
// 战时(群友 2026-12-20"战期间基本就直接躺地上睡着""太喜欢做无用操作了，所以打不过原生 AI"，用户选了战时财政护栏、求和学乖、
// 打不过就放手、战时简报四样)
public sealed class AiRulerWarRules
{
    // 打着仗时这几件不花在兵上的先停，国库留够 reserve_months 个月的开销(至少 reserve_least)才放开
    public List<string> purse_acts = new() { "gift", "flourish", "road", "settle", "frontier", "migrate", "relief", "lighten", "back", "buy", "invest" };
    public int reserve_months = 6, reserve_least = 100;
    public int reports = 2, previous = 2;
    // 打着仗时不办、也不列的：改名、修路拓边、平时的政令(查 12-17 存档：打着仗连改四回同一样财政)
    public List<string> idle_acts = new() { "realm_name", "main_title", "realm_suffix", "surname", "city_name", "flag", "road", "settle", "frontier", "migrate",
        "cleanse", "trade", "migration", "finance", "own", "union", "labour", "education", "seize_firm", "take_firm", "seize_clan", "invest" };
    // 打着仗不减税，民心低过这个数的除外
    public int tax_heart = 30;
    // 求和被拒：同一国要过这么多个月、或又丢了城才再求
    public int peace_gap_months = 12;
    // 丢城到这几成或都城失守：原生的议和、请降照常走，不再等它
    public float let_go_share = 0.3f;
    // 打着仗时这几样起因的临时加议只讲战事(诸国、城池少列，前事、朝议、子嗣不列，只列下面这些事)
    public List<string> causes = new() { "city_lost", "city_won", "ally_attacked", "attacked", "peril", "war_over" };
    public List<string> acts = new() { "attack", "hold", "order", "declare", "stand", "peace", "yield", "aid", "ally", "league", "back", "refit", "arm", "raise", "tax" };
    public int targets = 6, cities = 6, past = 1;

    // 国库要留多少：近来每月开销 × 几个月
    public long Reserve(long expense, int months) => Math.Max(reserve_least, expense / Math.Max(1, months) * reserve_months);

    // 打着仗时这件事办不成的缘由(本地化键)；wanted = 要改到的税率，没给为空
    public string Blocks(string act, long money, long reserve, int tax, int? wanted, int heart)
    {
        if (idle_acts.Contains(act)) return "ai_ruler_why_war_idle";
        if (purse_acts.Contains(act) && money < reserve) return "ai_ruler_why_war_purse";
        return act == "tax" && wanted < tax && heart >= tax_heart ? "ai_ruler_why_war_tax" : null;
    }

    // 求和被拒：记下何时、那时本国几城(记在座位的 last 里)
    public static void Refused(Dictionary<string, double> last, long foe, double now, int cities)
    {
        last["peace_no:" + foe] = now;
        last["peace_cities:" + foe] = cities;
    }

    public static void Made(Dictionary<string, double> last, long foe)
    {
        last.Remove("peace_no:" + foe);
        last.Remove("peace_cities:" + foe);
    }

    // 还不该再求：被拒没过多久，城也没再丢
    public bool Barred(Dictionary<string, double> last, long foe, double now, double month, int cities) =>
        last.TryGetValue("peace_no:" + foe, out double at) && now - at < peace_gap_months * month &&
        !(last.TryGetValue("peace_cities:" + foe, out double then) && cities < then);

    // 打到存亡关头：丢城到几成或都城失守
    public bool LetsGo(float lost, bool capital) => capital || lost >= let_go_share;
}

public sealed class AiRulerReachRules
{
    // 守成、昏君在方略哪几步不开战；军务里列几座敌城、几支军；军令、手令下了几年没了结就作罢
    public List<string> rest_steps = new();
    public int front_cities = 8, corps_listed = 10, order_years = 2;
    // 一月里得几城另议；放手那挡半年一议时，距上回至少几月
    public int won_least = 2, midyear_months = 5;
    // 离间：花费按两国城数、好感降多少、管几年、同一对几年一回；结着盟的几成当即解盟
    public int sow_per_city = 12, sow_opinion = 40, sow_years = 5, sow_gap_years = 5;
    public float sow_break = 0.35f;
    // 煽动：花费按对方城数、那城安定降多少、被看破后好感降多少、同一国几年一回；几成被看破
    public int incite_per_city = 15, incite_drop = 25, incite_caught_opinion = 30, incite_gap_years = 3;
    public float incite_caught = 0.3f;
    // 资助：动用国库几成、至少多少、同一国几年一回、受资助的好感加多少
    public float back_share = 0.1f;
    public int back_least = 60, back_gap_years = 2, back_opinion = 15;
    // 合纵：至多约几国、对方好感至少多少
    public int league_most = 3, league_opinion = 30;
    // 调停：名望、双方好感各加多少、几年一回
    public int mediate_renown = 6, mediate_opinion = 15, mediate_gap_years = 2;
    // 索地：国力是对方几倍才索得、同一国几年一回、拒了好感降多少
    public float demand_power = 2f;
    public int demand_gap_years = 3, demand_refused_opinion = 15;
    // 买城：每口人几钱、至少多少、赎回旧城打几折、对方好感至少多少、同一国几年一回
    public float buy_per_people = 0.5f, redeem_share = 0.6f;
    public int buy_least = 150, buy_opinion = 0, buy_gap_years = 2;
    // 册封：国力是对方几倍、对方好感至少多少、每城花费、君主名望
    public float invest_power = 1.2f;
    public int invest_opinion = 20, invest_per_city = 30, invest_renown = 10;
    // 拓边：一回并几块无人区地、花费、同一城几年一回
    public int frontier_tiles = 8, frontier_cost = 40, frontier_gap_years = 2;
    // 移民：迁腹地几成人口、至少迁多少人、每百人花费、同一城几年一回
    public float migrate_share = 0.08f;
    public int migrate_least = 300, migrate_cost = 30, migrate_gap_years = 2;
}

public sealed class AiRulerRules
{
    public int most_realms = 3, max_acts = 5, acts_most = 8, spend = 3, spend_most = 8, interval_years = 1, interval_most = 10, extra_gap_months = 3, court_gap_months = 6, court_hold_months = 8, max_tokens = 6000, idle_seconds = 180,
        max_targets = 10, max_heirs = 8, max_proposals = 8, keep_decisions = 80, peace_hold_years = 4, tax_least = 1, tax_most = 60, gift_per_city = 20, gift_gap_years = 5, gift_opinion = 20,
        title_chars = 24;
    // 定过的几年内现有规则不来改；没办成、没效果的几年内不再列；几年没进展算停滞；一件事最多核几年；同一人、同一官几年内不再挪
    public int hold_years = 5, dud_years = 3, stall_years = 2, track_years = 5, post_years = 5, cleanse_gap_years = 5, lighten_gap_years = 3, lighten_least = 40, content_heart = 75, plans_kept = 3, peril_gap_years = 2, summon_ministers = 4;
    // 兵额缺到几成才整训；蠲免花年入的几成
    public float refit_least = 0.08f, lighten_share = 0.15f;
    // 召见一回约收发多少(估花费用)；来使一方肯签的，本国许出去的钱一回至多占限额几成
    public int summon_reads = 2500, summon_writes = 450;
    public float summon_share = 0.5f;
    // 自己看准了时机也会开战的性格；召见时能由 AI 一方许出去的条款
    public List<string> warlike = new(), summon_gives = new();
    public List<AiRulerFreedom> freedoms = new();
    public List<AiRulerDetail> details = new();
    public AiRulerReachRules reach = new();
    public AiRulerWarRules war = new();
    // 城、可选之事、官职、人选一回至多列几条；立村筑关一回试几块地
    public int max_cities = 12, max_options = 10, max_offices = 8, max_officials = 10, fort_tries = 16, flourish_base = 40, flourish_gap_years = 2, settle_cost = 60, road_cost = 15,
        name_chars = 6, title_name_chars = 5, plan_years = 5, plan_most_years = 10, plan_steps = 5, step_chars = 8, friend_opinion = 40, pot_months = 36;
    // 国力是对方几倍才收得附庸、责得朝贡；先打之国在挑战线时加的分；提防之国算几分边患、留几成兵
    public float refit_per_man = 0.1f, relief_per_grain = 0.5f, flourish_per_building = 1.5f, vassal_power = 3f, tribute_power = 2f, aim_score = 0.6f, guard_threat = 3.5f, guard_share = 0.3f;
    public float budget_step = 1f, budget_most = 500f;
    public long token_budget_step = 200000, token_budget_most = 50000000;
    // ponder：思考选「自动」时，哪几种缘由才先想一遍；例行的直接答
    public List<string> powers = new(), powers_off = new(), propose_skip = new(), ponder = new();
    public List<AiRulerAct> acts = new();
    public AiRulerLively lively = new();
    public AiRulerHandRules hands = new();
    public Dictionary<string, string> persons = new(), languages = new(), heads = new(), causes = new(), say = new();
    // heaven_system：神谕与天命的说明，不随生气开关(人降下的话总要回)，添在嘱咐末尾
    public string system = "", heaven_system = "";

    public AiRulerAct Find(string id) => acts.Find(act => act.id == id);

    // 各国各年都一字不差：接口的缓存只认一样的开头，会变的数目全放到国情里去(见 AiRulerBrief)；各国不一样的性格放最后
    public string SystemText(string person, string language, string more = "") => string.Join("\n",
        new[] { system, Of(heads, "catalog") }.Concat(acts.Select(act => act.id + "：" + act.note)).Concat(new[] { more, Of(languages, language), Of(persons, person) }).Where(line => line.Length > 0));

    // 一回办几件、动用国库几成：旧档没记的照默认
    public int Most(int set) => set > 0 ? Math.Min(set, acts_most) : max_acts;
    public int Spend(int set) => set > 0 ? Math.Min(set, spend_most) : spend;

    // 在行的一件，眼下的数是 value：够了就成，过了期落空，几年没再往前算停滞
    public void Track(AiRulerTrack track, long value, double now)
    {
        if (track.state is AiRulerTrack.Done or AiRulerTrack.Failed) return;
        if (value > track.now || track.moved < 0d) (track.now, track.moved) = (Math.Max(value, track.now), now);
        track.state = value >= track.size ? AiRulerTrack.Done : track.until >= 0d && now >= track.until ? AiRulerTrack.Failed
            : now - track.moved > stall_years * 60d ? AiRulerTrack.Stalled : AiRulerTrack.Going;
    }

    // 没记的(旧档)是第二挡「寻常」
    // 前事从第几条起(made = 一共议过几回，count = 留着的几条)：按半段取整，往后几回开头都是同几条，接口那头的缓存才命中
    public static int PastFrom(int made, int count, int most)
    {
        if (most <= 0) return count;
        int step = Math.Max(1, most / 2), before = Math.Max(0, Math.Max(made, count) - count);
        int first = Math.Max(0, before + count - most) / step * step;
        return Math.Max(0, Math.Min(count, first - before));
    }

    public static int Level(int set, int count) => Math.Max(1, Math.Min(count, set > 0 ? set : 2));
    public AiRulerFreedom Freedom(int set) => freedoms.Count == 0 ? new AiRulerFreedom() : freedoms[Level(set, freedoms.Count) - 1];
    public AiRulerDetail Detail(int set) => details.Count == 0 ? new AiRulerDetail() : details[Level(set, details.Count) - 1];

    private int Chars(AiRulerAct act) => act.free switch { "name_chars" => name_chars, "title_name_chars" => title_name_chars, _ => 0 };

    public static string Of(Dictionary<string, string> table, string key) =>
        table.TryGetValue(key ?? "", out string found) ? found : table.Values.FirstOrDefault() ?? "";

    // ───────── 花费 ─────────
    // 往多里估：中日韩文一字一个 token，别的三个字符一个
    public static long Tokens(string text)
    {
        long wide = 0, narrow = 0;
        foreach (char letter in text ?? "")
            if (letter >= 0x2E80) wide++;
            else narrow++;
        return wide + (narrow + 2) / 3;
    }

    // 单价：每百万 token 多少元
    public static double Cost(long sent, long received, double priceIn, double priceOut) => (sent * priceIn + received * priceOut) / 1e6d;

    // 发出的里头命中缓存的照缓存价
    public static double Cost(long sent, long cached, long received, (double sent, double received) price, double cachedPrice) =>
        Cost(sent - cached, received, price.sent, price.received) + Cost(cached, 0L, cachedPrice, 0d);

    // 接口自己报的用量(没报的是 0)；cached 是发出去的里头命中缓存的
    public static (long sent, long received, long cached) Used(JToken usage)
    {
        if (usage is not JObject) return (0L, 0L, 0L);
        long sent = (long?)usage["prompt_tokens"] ?? 0L, cached = (long?)usage["prompt_cache_hit_tokens"] ?? (long?)(usage["prompt_tokens_details"] as JObject)?["cached_tokens"] ?? 0L;
        return (sent, (long?)usage["completion_tokens"] ?? 0L, Math.Max(0L, Math.Min(sent, cached)));
    }

    // 再问一次最多花这么多，够不够：剩下的要够最坏的情形，免得花过头
    public static bool Affords(AiBudgetKind kind, double spent, double budget, long spentTokens, long tokenBudget, double worst, long worstTokens) => kind switch
    {
        AiBudgetKind.Money => spent + worst <= budget + 1e-9,
        AiBudgetKind.Tokens => spentTokens + worstTokens <= tokenBudget,
        // 余额没查过(负数)的先问着，中转自己会拦
        AiBudgetKind.Prepaid => budget < 0d || worst <= budget + 1e-9,
        _ => true
    };

    // ───────── 发问与回话 ─────────
    // limitKey：多数接口叫 max_tokens，有的新模型只认 max_completion_tokens(回 400 时换一个再试)
    public static string Body(string model, string system, string user, int limit, string limitKey = "max_tokens", JObject extra = null) => ScribeRules.With(new JObject
    {
        ["model"] = model, ["stream"] = false, [limitKey] = limit,
        ["messages"] = new JArray
        {
            new JObject { ["role"] = "system", ["content"] = system },
            new JObject { ["role"] = "user", ["content"] = user }
        }
    }, extra).ToString(Newtonsoft.Json.Formatting.None);

    // 整段回话：正文与接口自己报的用量(见 Used)
    public static (string text, long sent, long received, long cached) Read(string body)
    {
        try
        {
            JObject root = JObject.Parse(body);
            string text = (string)(root["choices"] as JArray)?.FirstOrDefault()?["message"]?["content"] ?? "";
            (long sent, long received, long cached) = Used(root["usage"]);
            return (text, sent, received, cached);
        }
        catch (Exception)
        {
            return ("", 0L, 0L, 0L);
        }
    }

    // 接口说的停笔缘由：stop 写完了、length 写到字数上限被截断；没说的是空
    public static string Finish(string body)
    {
        try
        {
            return Tidy(Word((JObject.Parse(body)["choices"] as JArray)?.FirstOrDefault()?["finish_reason"]), 20);
        }
        catch (Exception)
        {
            return "";
        }
    }

    // 回话认不出来的缘由，只进日志；原话不写进去，只写断在哪儿
    public static string Trouble(string text, string finish, long received)
    {
        text = Thinking.Replace(text ?? "", "");
        int from = text.IndexOf('{'), to = text.LastIndexOf('}');
        string why = finish == "length" ? "写到字数上限被截断" : from < 0 ? "没有 JSON" : to <= from ? "JSON 没写完" : "";
        if (why.Length == 0)
            try
            {
                JObject.Parse(text.Substring(from, to - from + 1));
                why = "JSON 里缺要紧的几项";
            }
            catch (Newtonsoft.Json.JsonReaderException broken)
            {
                why = $"JSON 格式不对(第 {broken.LineNumber} 行第 {broken.LinePosition} 字)";
            }
        return $"{why}，停笔 {(finish.Length > 0 ? finish : "没说")}，正文 {text.Length} 字，回 {received} token";
    }

    // 花费怎么写：到分为止；不足一分的写到厘，免得看着像没花钱
    public static string Yuan(double value) =>
        value is > 0d and < 0.0005d ? "<0.001" : value.ToString(value is > 0d and < 0.01d ? "0.000" : value < 10d ? "0.00" : "0.0", CultureInfo.InvariantCulture);

    private static readonly Regex Thinking = new("<think>.*?(</think>|$)", RegexOptions.Singleline);

    // 回话里那个 JSON 对象(有的模型会先写一段思量、或包上代码框)；没有返回空
    internal static JObject ObjectOf(string text)
    {
        text = Thinking.Replace(text ?? "", "");
        int from = text.IndexOf('{'), to = text.LastIndexOf('}');
        if (from < 0 || to <= from) return null;
        try
        {
            return JObject.Parse(text.Substring(from, to - from + 1));
        }
        catch (Exception)
        {
            return null;
        }
    }

    // 认不出来的返回空。只认清单里有、没重复的事；多收一倍备着，前头办不成的由后头的补上(见 AiRuler.Collect)
    public AiRulerReply Parse(string text, int most = 0, int detail = 0)
    {
        AiRulerDetail set = Detail(detail);
        JObject root = ObjectOf(text);
        if (root == null) return null;
        try
        {
            var reply = new AiRulerReply
            {
                Strategy = Tidy(Word(root["strategy"]), set.strategy), Title = Tidy(Word(root["title"]), title_chars), Reason = Tidy(Word(root["reason"]), set.reason)
            };
            if (reply.Strategy.Length + reply.Title.Length + reply.Reason.Length == 0) return null;
            foreach (JToken item in root["acts"] as JArray ?? new JArray())
            {
                if (item is not JObject made || reply.Orders.Count >= Most(most) * 2) continue;
                AiRulerAct act = Find(Word(made["act"]).Trim());
                if (act == null) continue;
                var order = new AiRulerOrder { Act = act.id, Target = act.Points || act.aim ? Number(Word(made["target"])) : -1L, Why = set.why > 0 ? Tidy(Word(made["why"]), set.why) : "" };
                order.Value = Word(act.goals.Count > 0 ? made["goal"] ?? made["value"] : made["value"]).Trim().TrimEnd('%');
                if (act.goals.Count > 0 && !act.goals.Contains(order.Value)) order.Value = act.goals[0];
                if (act.values.Count > 0)
                {
                    string fit = act.values.Find(value => string.Equals(value, order.Value, StringComparison.OrdinalIgnoreCase));
                    if (fit == null) continue;
                    order.Value = fit;
                }
                if (act.free.Length > 0 && (order.Value = CleanName(order.Value, Chars(act))).Length == 0) continue;
                if (act.Points && order.Target < 0 || reply.Orders.Exists(other => other.Act == order.Act && (!act.many && !act.target || other.Target == order.Target && (act.target || other.Value == order.Value)))) continue;
                reply.Orders.Add(order);
            }
            reply.Plan = PlanOf(root["plan"] as JObject);
            Lively(root, reply);
            return reply;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static readonly string[] Rulings = { "adopt", "half", "shelve", "reject" }, Beliefs = { "obey", "half", "reject" }, Grants = { "yes", "part", "no" }, VowWays = { "take", "peace", "other" };

    // 生气七样的字段：认不出的略过，不连累大计
    private void Lively(JObject root, AiRulerReply reply)
    {
        AiRulerLively set = lively;
        reply.Edict = Tidy(Word(root["edict"]), set.edict_chars);
        reply.Heart = Tidy(Word(root["heart"]), set.heart_chars);
        foreach (JObject item in (root["rulings"] as JArray ?? new JArray()).OfType<JObject>())
            if (Pick(Rulings, item["how"]) is { } how && Number(Word(item["memo"])) is var memo and > 0 && !reply.Rulings.Exists(one => one.memo == memo))
                reply.Rulings.Add(((int)memo, how, Tidy(Word(item["say"]), set.say_chars)));
        foreach (JObject item in (root["vows"] as JArray ?? new JArray()).OfType<JObject>())
            if (reply.Vows.Count < set.vows && Number(Word(item["target"])) is var target and > 0 && Tidy(Word(item["text"]), set.vow_chars) is { Length: > 0 } text)
                reply.Vows.Add((target, Pick(VowWays, item["how"]) ?? "other", text));
        foreach (JObject item in (root["letters"] as JArray ?? new JArray()).OfType<JObject>())
            if (reply.Letters.Count < set.letters && Number(Word(item["to"])) is var to and > 0 && Tidy(Word(item["text"]), set.letter_chars) is { Length: > 0 } text &&
                !reply.Letters.Exists(one => one.to == to))
                reply.Letters.Add((to, set.letter_kinds.Contains(Word(item["kind"]).Trim()) ? Word(item["kind"]).Trim() : "other", text));
        foreach (JObject item in (root["replies"] as JArray ?? new JArray()).OfType<JObject>())
            if (Number(Word(item["letter"])) is var letter and > 0 && Tidy(Word(item["text"]), set.letter_chars) is { Length: > 0 } text)
                reply.Replies.Add(((int)letter, text));
        if (root["oracle"] is JObject oracle && Pick(Beliefs, oracle["belief"]) is { } belief)
            (reply.Belief, reply.Answer, reply.Charge) = (belief, Tidy(Word(oracle["answer"]), set.answer_chars), belief == "reject" ? "" : Tidy(Word(oracle["charge"]), set.charge_chars));
        foreach (JToken item in root["charges"] as JArray ?? new JArray())
            if (Number(Word(item)) is var kept and > 0 && !reply.Kept.Contains((int)kept)) reply.Kept.Add((int)kept);
        if (root["lines"] is JObject lines)
            foreach (JProperty line in lines.Properties())
                if (Number(line.Name) is var at and > 0 && Tidy(Word(line.Value), set.line_chars) is { Length: > 0 } said) reply.Lines[(int)at] = said;
        foreach (JObject item in (root["aides"] as JArray ?? new JArray()).OfType<JObject>())
            if (Pick(Grants, item["grant"]) is { } grant && Number(Word(item["who"])) is var who and > 0 && !reply.Grants.Exists(one => one.aide == who))
                reply.Grants.Add(((int)who, grant, Tidy(Word(item["say"]), set.say_chars)));
    }

    private static string Pick(string[] words, JToken token) => words.FirstOrDefault(word => string.Equals(word, Word(token).Trim(), StringComparison.OrdinalIgnoreCase));

    // 记着的事日久淡去：每过 fadeYears 年轻一分，誓言不淡
    public static int Fade(int weight, double years, int fadeYears) => fadeYears <= 0 ? weight : Math.Max(0, weight - (int)Math.Floor(Math.Max(0d, years) / fadeYears));

    // 信神：照办的多信几分，斥为妖言的少信几分
    public int Faith(int faith, string belief) => Math.Max(0, Math.Min(100, faith + belief switch
    {
        "obey" => lively.faith_obey, "half" => lively.faith_half, "reject" => lively.faith_reject, _ => 0
    }));

    // 身边人的亲疏：准了的近、驳了的远
    public int Lean(int lean, string grant) => Math.Max(0, Math.Min(100, lean + grant switch
    {
        "yes" => lively.lean_grant, "part" => lively.lean_part, "no" => lively.lean_deny, _ => 0
    }));

    // 心绪三样(0~100)：旧恨越重越愤懑，誓言偿了、恩义在身越自得，存亡关头、失城越多越忧惧
    public static (int anger, int pride, int fear) Mood(IEnumerable<(string kind, int weight, int state)> memories, bool peril, float lostShare)
    {
        int anger = 0, pride = 0;
        foreach ((string kind, int weight, int state) memory in memories)
            switch (memory.kind)
            {
                case "grudge": anger += memory.weight * 14; break;
                case "elder": anger += memory.weight * 8; break;
                case "shame": anger += memory.weight * 6; pride -= memory.weight * 10; break;
                case "favor": pride += memory.weight * 6; break;
                case "vow": pride += memory.state == AiRulerTrack.Done ? 22 : memory.state == AiRulerTrack.Failed ? -16 : 0; break;
            }
        int fear = (peril ? 55 : 0) + (int)Math.Round(Math.Max(0f, Math.Min(1f, lostShare)) * 60f);
        return (Clamp(anger), Clamp(pride + 20), Clamp(fear));
    }

    private static int Clamp(int value) => Math.Max(0, Math.Min(100, value));

    private static readonly string[] StepKinds = { "friend", "take", "rest", "arm", "calm" };

    // 方略：没有一步写得清楚的不算
    public AiRulerPlan PlanOf(JObject made)
    {
        if (made == null) return null;
        var plan = new AiRulerPlan { years = (int)Math.Max(1L, Math.Min(plan_most_years, Whole(made["years"], plan_years))) };
        foreach (JToken item in made["steps"] as JArray ?? new JArray())
        {
            if (item is not JObject line || plan.steps.Count >= plan_steps) continue;
            var step = new AiRulerStep { kind = Word(line["do"]).Trim(), text = Tidy(Word(line["text"]), step_chars), target = Number(Word(line["target"])), size = Math.Max(0L, Whole(line["size"], 0L)) };
            if (!StepKinds.Contains(step.kind)) step.kind = "other";
            // 结好、取地要有对象；别的至少要有名目
            if (step.kind is "friend" or "take" && step.target < 0L || step.kind == "other" && step.text.Length == 0) continue;
            plan.steps.Add(step);
        }
        if (plan.steps.Count == 0) return null;
        plan.first = Ids(made["first"]);
        plan.spare = Ids(made["spare"]).Where(id => !plan.first.Contains(id)).ToList();
        plan.guard = Ids(made["guard"]).Where(id => !plan.first.Contains(id)).ToList();
        int[] share = Shares(Whole(made["army"], 0L), Whole(made["build"], 0L), Whole(made["relief"], 0L), Whole(made["keep"], 0L));
        (plan.army, plan.build, plan.relief, plan.keep) = (share[0], share[1], share[2], share[3]);
        return plan;
    }

    private static List<long> Ids(JToken list) => (list as JArray ?? new JArray()).Select(item => Number(Word(item))).Where(id => id >= 0L).Distinct().Take(4).ToList();

    internal static long Whole(JToken token, long otherwise) =>
        double.TryParse(Word(token).Trim().TrimEnd('%'), NumberStyles.Float, CultureInfo.InvariantCulture, out double value) && Math.Abs(value) < 1e12 ? (long)Math.Round(value) : otherwise;

    // 凑成一百：没写的、写乱的不算，都没写就全存着
    public static int[] Shares(params long[] parts)
    {
        double total = parts.Sum(part => (double)Math.Max(0L, part));
        var share = new int[parts.Length];
        if (total <= 0d)
        {
            share[parts.Length - 1] = 100;
            return share;
        }
        for (int i = 0; i < parts.Length; i++) share[i] = (int)Math.Floor(Math.Max(0L, parts[i]) * 100d / total);
        share[parts.Length - 1] += 100 - share.Sum();
        return share;
    }

    // 自拟的名字：只留文字、数字与名字里常见的几个符号；太长的、没有字的不要
    public static string CleanName(string text, int most)
    {
        text = Regex.Replace(Regex.Replace(text ?? "", "<[^>]*>", ""), @"[^\p{L}\p{M}\p{Nd} '’·\-]", "").Trim(' ', '-', '·', '\'', '’');
        text = Regex.Replace(text, @"\s+", " ");
        if (!text.Any(char.IsLetter)) return "";
        if (text.Count(letter => letter >= 0x2E80) * 2 < text.Length) most *= 4;
        return text.Length <= most ? text : "";
    }

    internal static string Word(JToken token) => token is JValue value ? Convert.ToString(value.Value, CultureInfo.InvariantCulture) ?? "" : "";

    internal static long Number(string text)
    {
        Match found = Regex.Match(text ?? "", @"\d+");
        return found.Success && long.TryParse(found.Value, out long id) ? id : -1L;
    }

    // 写给人看的字：去掉富文本标签的尖括号与换行，太长的截短
    public static string Tidy(string text, int most)
    {
        text = Regex.Replace(text ?? "", "[<>]", "");
        text = Regex.Replace(text, @"\s+", " ").Trim();
        // 英文一个词好几个字母，放宽
        if (text.Length > 0 && text.Count(letter => letter >= 0x2E80) * 4 < text.Length) most *= 3;
        return text.Length <= most ? text : text.Substring(0, most) + "…";
    }

    // 税率一次至多挪几个百分点，不出上下限
    public int TaxTo(int now, int wanted, int change) =>
        Math.Max(tax_least, Math.Min(tax_most, Math.Max(now - change, Math.Min(now + change, wanted))));
}
