using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.GeneralSystems;

// 办的一件事与结果。why 是没办成的缘由(本地化键)
public sealed class AiRulerDeed : AiRulerTrack
{
    public string act = "", value = "", target = "", from = "", to = "", why = "";
    // AI 自己说的为什么办这一件
    public string reason = "";
    // 宣的那场仗；-1 是还没打起来
    public long war = -1L;
    // 花了国库多少、得了什么；note 是没办成的细处(权威差多少)
    public long spent;
    public string gain = "", note = "";
    // 落在哪座城(地图上的落点标记用，见 AiRulerMap)：点城的事是 target_id，主攻、煽动、索地这些另记在这；-1 是没有
    public long city = -1L;
}

// 一次决策：当时的国力一并记下，好看后来涨落
public sealed class AiRulerDecision
{
    public double at;
    public int year;
    public string era = "", cause = "", title = "", reason = "", model = "";
    // 当时的形势(见 AiRulerBrief.Situation)
    public string situation = "";
    public List<AiRulerDeed> deeds = new();
    public int cities, army, heart;
    public long money;
    // 这一问发出、命中缓存、写回多少 token，约花多少元(执政页用度卡看，用户 2026-12-20 选「用量看板」)。旧档为 0
    public long sent, cached, received;
    public double cost;
    // 这一回下的诏(AI 自己的话)、廷上递来的奏章与批红(见 AiRulerCouncil)
    public string edict = "";
    public List<AiRulerMemo> memos = new();
}

// 君主记着的一件事(见 AiRulerMind)：kind 是 grudge 旧恨、favor 恩义、vow 誓言、elder 先君遗恨、shame 愧；
// weight 一到三，久了会淡(誓言不淡)；lord 为真是今上亲历，假的是先君留下的
public sealed class AiRulerMemory
{
    public string kind = "", text = "", era = "";
    // 誓言的办法：take 夺地、peace 不与之和、other 别的
    public string how = "";
    public long target = -1L, city = -1L;
    public double at;
    public int weight = 1;
    // 誓言：1 在行、2 已偿、4 落空(同 AiRulerTrack)
    public int state;
    public double closed = -1d;
    public bool lord = true;
    // 立誓时对方握着的城：夺回其一就算偿了
    public List<long> cities = new();
}

// 一道奏章(见 AiRulerCouncil)：谁、为哪件事、怎么说的，批红怎么批
public sealed class AiRulerMemo
{
    public long person = -1L, target = -1L;
    public string name = "", post = "", faction = "", issue = "", stance = "", text = "";
    // adopt 采纳、half 半从、shelve 留中、reject 驳回；空是没批到
    public string ruling = "", say = "";
}

// 一回神谕(见 AiRulerOmens)：托梦、天书、异象降下的一句话，或召见时上天当面说的(form 为 talk)；君主怎么回、信不信、后来办了什么
public sealed class AiRulerOracle
{
    public string form = "", text = "", era = "";
    public double at, answered_at = -1d;
    // obey 奉行、half 半信、reject 以为妖言；空是还没回
    public string belief = "", answer = "", then = "";
    // 天命(用户 2026-12-19"可以对话影响他的决策")：应允要办的事、编号(议政时写作 H 编号)、到哪天为止、
    // 1 在行、2 已办(同 AiRulerTrack)；没应允的 state 为 0
    public string charge = "";
    public int no, state;
    public double until = -1d, closed = -1d;
}

// 君主一生的一个关口(见 AiRulerMind)：即位、大婚、得子、兴兵、崩；line 是本人的一句话，由下一回问 AI 时补上
public sealed class AiRulerMoment
{
    public int no;
    public string kind = "", text = "", line = "", era = "";
    public long person = -1L, other = -1L;
    public string other_name = "";
    public double at;
    // 上过屏没有
    public bool shown;
}

// 君主身边的一个人(见 AiRulerRetinue)：所图、对君主的亲疏(0~100)、递来的话、君主怎么回
public sealed class AiRulerAide
{
    public long person = -1L;
    public string role = "", name = "", aim = "", say = "", grant = "", reply = "", era = "";
    public int lean = 60;
}

// 一封国书(见 AiRulerLetters)：发的一方记着，回书写在同一封上
public sealed class AiRulerLetter
{
    // 各国国书统一编号(回书按号认)
    public int no;
    public long from = -1L, to = -1L;
    public string from_name = "", to_name = "", kind = "", text = "", era = "";
    public double at;
    public string answer = "", answer_kind = "", answer_era = "";
    public double answered_at = -1d;
}

// 一国交给 AI 的账，随存档
// 离间(见 AiRulerReach)：两国之间到哪天为止好感减多少
// 离间、资助、调停、煽动被看破(见 AiRulerReach)：两国之间的好感从 at 到 until 由 amount 渐渐淡到零，负的是交恶
public sealed class AiRulerRift
{
    public long a = -1L, b = -1L;
    public double at, until;
    public int amount;
    public string kind = "";
}

public sealed class AiRulerSeat
{
    public long kingdom = -1L;
    public string name = "", person = "hero", provider = "";
    public List<string> powers = new();
    // most：一回至多办几件；spend：一回至多动用国库几成。0 = 照默认(旧档)
    public int interval = 1, most, spend;
    // 放权、详略各在第几挡，1 起；0 是旧档，照「寻常」
    public int freedom, detail;
    // 换挡、换性格、换接口时的问数与花费：往后的平均从这里算起
    public int mark_asks;
    public long mark_tokens;
    public double mark_cost;
    // 收回了的留着历年决策；stopped 是收回的缘由(budget 额度用完，空 = 自己收回)
    public bool active = true;
    public string stopped = "";
    // 等着加问的事(见 AiRuler.Watch)与相关的名字
    public string pending = "", pending_name = "";
    // 看过了的奏议(见 AiRulerBook.HoldsMemorial)
    public string court_seen = "";
    public double affair_seen = -1d;
    public double since, next_at, asked_at = -1d;
    public string strategy = "", strategy_era = "";
    public double strategy_at = -1d;
    // 上回没问成的缘由(见 ScribeRules.Failure)；空 = 正常
    public string failed = "";
    public int failed_status;
    // 看出换君主、丢都城、被宣战用的底账
    public long ruler = -1L, capital = -1L;
    // 议过国号的是哪个帝国：称了帝、还没议过的，专门议一回
    public long named = -1L;
    public List<long> wars = new();
    // 许它开战的对象与到哪天为止(集结要几个月，开战时凭此放行)
    public long sworn = -1L;
    public double sworn_until = -1d;
    public Dictionary<long, double> gifts = new();
    // 管几年的方略，与照方略每月攒下的款子
    public AiRulerPlan plan;
    // 先前的几份，成没成留着看
    public List<AiRulerPlan> plans_past = new();
    public Dictionary<string, double> pots = new();
    // 各样名号、各城修治上回是哪天：隔得太近的不再办。did: 哪项职权上回定过，dud: 哪件事没办成、没效果，post、office 哪人哪官动过
    public Dictionary<string, double> last = new();
    // 入主之后它定的治理路线(见 CompositeEmpireService.UpdateRoute)；0 = 照局势
    public int route;
    public List<AiRulerDecision> decisions = new();
    // 一共议过几回(decisions 只留最近若干回)：国情里的前事照这个按整段取，开头几回不变，接口那头的缓存才命中(见 AiRulerBrief.PastFrom)。旧档为 0，第一回补上
    public int made;
    // 生气四样(用户 2026-12-19 "让别人感觉到这个国家是活的""需要给玩家一个开关")：人格与记忆、朝议、天意回应、诏书国书上屏；
    // 各国各开各的，AI 设置里另有总开关(见 AiRulerLively)
    public bool mind = true, council = true, omens = true, edicts = true;
    public List<AiRulerMemory> memories = new();
    // 上月握着的城、结着的盟：看出失城、新盟
    public List<long> held = new(), allies = new();
    // 本国发出的国书
    public List<AiRulerLetter> letters = new();
    // AI 自述的心绪与哪一年说的；记忆是哪位君主的
    public string heart = "", heart_era = "";
    public long mind_ruler = -1L;
    // 一生关口、左右记事两样的开关(神谕由人降下，不设开关)
    public bool story = true, retinue = true;
    public List<AiRulerOracle> oracles = new();
    // 信神 0~100：信得多往后更肯照办
    public int faith = 50;
    public List<AiRulerMoment> moments = new();
    public List<AiRulerAide> aides = new();
    // 身边人对君主的亲疏，按人记(换了人选也留着)
    public Dictionary<long, int> leans = new();
    // 配偶、子女数：看出大婚、得子
    public long spouse = -1L;
    public int kids = -1;
    // 「随本人」时按特质算出的好战与否(见 AiRulerMind.Persona)
    public bool self_warlike;
    // 天意：这几月落在本国的神力(好、坏)，与上回为天意问的时候
    public int omen_bad, omen_good;
    public string omen_names = "";
    public double omen_at = -1d;
    // 发问时递上的奏章，回话到了再记进决策
    public List<AiRulerMemo> memos = new();
    // 影响格局(用户 2026-12-20"ai能影响世界格局还是太有限了")：AI 下的军令(主攻、固守之城)、手令(军 → 城)，读档后照旧挂上，
    // 下于哪天(久了作罢)；离间的两国；上月握着的城、在打的仗、盟国在打的仗(看出失城、得城、罢兵、盟国被攻就另议)
    public long attack_city = -1L, hold_city = -1L;
    public double orders_at = -1d;
    public Dictionary<long, long> corps_orders = new();
    public List<AiRulerRift> rifts = new();
    public List<long> reach_cities = new(), reach_wars = new(), reach_ally_wars = new();
    public int asks;
    public long tokens;
    public double cost;

    public bool Holds(string power) => powers.Contains(power);
}

// 交给 AI 执政的国家名册。游戏与独立服务器都编：服务器那头没有 AI 来问，存档原样带着，各国照现有规则走(见 Reserves)。
// 发问、执行见 AiRuler
public static class AiRulerBook
{
    private static List<AiRulerSeat> _seats = new();
    private static AiRulerRules _rules;

    public static int Revision { get; private set; }
    public static IReadOnlyList<AiRulerSeat> Seats => _seats;

    public static AiRulerRules Rules
    {
        get
        {
            if (_rules != null) return _rules;
            try
            {
                string path = Path.Combine(ModClass._declare.FolderPath, "AiRuler.json");
                if (File.Exists(path)) _rules = JsonConvert.DeserializeObject<AiRulerRules>(File.ReadAllText(path));
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][AI执政] AiRuler.json 读取失败：{exception.Message}");
            }
            return _rules ??= new AiRulerRules();
        }
    }

    public static void Touch() => Revision++;

    // 名册只有几条，逐条看
    public static AiRulerSeat Of(Kingdom kingdom)
    {
        if (_seats.Count == 0 || kingdom?.data == null) return null;
        foreach (AiRulerSeat seat in _seats)
            if (seat.kingdom == kingdom.id) return seat;
        return null;
    }

    public static Kingdom RealmOf(AiRulerSeat seat)
    {
        Kingdom kingdom = World.world?.kingdoms?.get(seat.kingdom);
        return kingdom?.data == null || kingdom.isRekt() ? null : kingdom;
    }

    public static void Add(AiRulerSeat seat)
    {
        // 整份换掉：军团分派在后台线程里也看名册
        _seats = _seats.Where(old => old.kingdom != seat.kingdom).Append(seat).ToList();
        Touch();
    }

    public static void Remove(AiRulerSeat seat)
    {
        if (!_seats.Contains(seat)) return;
        _seats = _seats.Where(old => old != seat).ToList();
        Touch();
    }

    // 这一项由 AI 拿主意，现有规则让开。没有回话时让回现有规则
    public static bool Reserves(Kingdom kingdom, string power)
    {
#if EC_SERVER
        return false;
#else
        AiRulerSeat seat = Of(kingdom);
        return seat is { active: true } && seat.failed.Length == 0 && seat.Holds(power);
#endif
    }

    // 这一项是它定的，还没过几年：现有规则不来改。没定过、定了多年的照现有规则自动办，免得没人管
    public static bool Settled(Kingdom kingdom, string power) => _seats.Count > 0 && Reserves(kingdom, power) &&
        Of(kingdom).last.TryGetValue("did:" + power, out double at) && World.world.getCurWorldTime() - at < Rules.hold_years * 60d;

    // AI 自己问"能不能打"时，不拿下面那道闸拦自己
    [ThreadStatic] private static int _free;

    public static bool Freely(Func<bool> ask)
    {
        _free++;
        try { return ask(); }
        finally { _free--; }
    }

    // AI 管着战争的国：照常由现有规则抓时机开战，只避开方略里说了不犯的；守成、昏君在休养、安民那几步不开战。
    // 起兵内乱由开战总入口先行放行(见 WarReach.LawForbids)；剧本、神力照旧
    public static bool Forbids(Kingdom attacker, Kingdom target)
    {
        if (_seats.Count == 0 || _free > 0 || !Reserves(attacker, "war")) return false;
        if (MembershipCooldown.GodActing || DiplomacyLaws.Forced || DiplomacyLaws.Scenario) return false;
        AiRulerSeat seat = Of(attacker);
        // 朝议也归它管的，准了的诉求正在施行，里头开的仗算数
        if (seat.Holds("court") && ClaimRunning(attacker)) return false;
        // 方略里先打的那国：别的系统看准了时机就去打，不必等它再点头
        if (target != null && Aims(attacker, target)) return false;
        if (target != null && seat.sworn == target.id && World.world.getCurWorldTime() <= seat.sworn_until) return false;
        // 方略里说了不犯的不打；守成、昏君只在方略休养、安民那几步按兵不动，别的时候也照现有规则抓时机开战
        // (以前守成、昏君只打自己点过头的，比照旧例的国还少打仗。用户 2026-12-20 选「守成性格不再拦普通 AI 会开的仗」)
        if (target != null && Listed(attacker, target, plan => plan.spare)) return true;
        if (Rules.warlike.Contains(seat.person) || seat.person == "self" && seat.self_warlike) return false;
        return Resting(attacker);
    }

    // 方略眼下这一步是休养、安民之类(AiRuler.json reach.rest_steps)
    public static bool Resting(Kingdom kingdom) =>
        PlanOf(kingdom)?.steps.Find(step => !step.done) is { } now && Rules.reach.rest_steps.Contains(now.kind);

    private static bool ClaimRunning(Kingdom kingdom) =>
        kingdom.IsEmpire() && kingdom.GetEmpire()?.RunningTemporaryFaction?.IsStarted() == true;

    // 集结那道口(WarMuster.Declare)：不许的当场退回；准了的诉求开的仗记下对象，集结完诉求多半已办结，届时凭此放行
    public static bool Refuses(Kingdom attacker, Kingdom target)
    {
        if (_seats.Count == 0) return false;
        if (Forbids(attacker, target)) return true;
        if (target != null && Reserves(attacker, "war") && ClaimRunning(attacker)) Swear(Of(attacker), target);
        return false;
    }

    public static void Swear(AiRulerSeat seat, Kingdom target)
    {
        seat.sworn = target.id;
        seat.sworn_until = World.world.getCurWorldTime() + 180d;
        // 改了主意：原说不犯的不再算数
        if (seat.plan?.spare?.Contains(target.id) == true) seat.plan.spare = seat.plan.spare.Where(id => id != target.id).ToList();
    }

    // ───────── 方略：平时的开战、行军也照它走 ─────────
    // 正在行的方略；满期的、收回了的、没有回话的不算
    public static AiRulerPlan PlanOf(Kingdom kingdom)
    {
        if (_seats.Count == 0 || !Reserves(kingdom, "war")) return null;
        AiRulerPlan plan = Of(kingdom)?.plan;
        return plan != null && World.world.getCurWorldTime() < plan.until ? plan : null;
    }

    private static bool Listed(Kingdom kingdom, Kingdom other, Func<AiRulerPlan, List<long>> list) =>
        _seats.Count > 0 && other?.data != null && PlanOf(kingdom) is { } plan && list(plan)?.Contains(other.id) == true;

    // 先打的：开战先挑它，打起来先攻它
    public static bool Aims(Kingdom kingdom, Kingdom other) => Listed(kingdom, other, plan => plan.first);
    // 提防的：太平时往那边屯兵，别处开战时留几成兵不动
    public static bool Guards(Kingdom kingdom, Kingdom other) => Listed(kingdom, other, plan => plan.guard);

    // 方略里先打的、还在的那国
    public static Kingdom Aim(Kingdom kingdom)
    {
        if (_seats.Count == 0 || PlanOf(kingdom) is not { first: { } first }) return null;
        foreach (long id in first)
            if (World.world.kingdoms.get(id) is { } other && other.data != null && !other.isRekt()) return other;
        return null;
    }

    // 别处开战时，为提防之国留下几成兵：还没投入战线的军里，从小的起留，凑够为止。
    // 正跟提防之国打的、没有这样的国的，一支也不留
    public static HashSet<T> HoldBack<T>(Kingdom kingdom, IReadOnlyCollection<T> ready, Func<T, float> strength, Func<T, bool> engaged)
    {
        var held = new HashSet<T>();
        if (_seats.Count == 0 || PlanOf(kingdom) is not { guard: { Count: > 0 } guard }) return held;
        bool watch = false;
        foreach (long id in guard)
        {
            Kingdom other = World.world.kingdoms.get(id);
            if (other?.data == null || other.isRekt()) continue;
            if (kingdom.isInWarWith(other)) return held;
            watch = true;
        }
        if (!watch) return held;
        float most = ready.Sum(strength) * Rules.guard_share, kept = 0f;
        foreach (T corps in ready.Where(corps => !engaged(corps)).OrderBy(strength))
        {
            if (kept + strength(corps) > most) break;
            kept += strength(corps);
            held.Add(corps);
        }
        return held;
    }

    // AI 给征服王朝定的治理路线；没定、没交改制的是 0
    public static int RouteOf(Empire empire) => _seats.Count > 0 && Reserves(empire?.CoreKingdom, "reform") ? Of(empire.CoreKingdom).route : 0;

    // 廷议已毕该批红了(CourtSystem.Decide)：朝议归 AI 管的先等它看过，过了 court_hold_months 没等到就由朝廷自决
    public static bool HoldsMemorial(Empire empire, CourtMemorial memorial)
    {
        if (_seats.Count == 0 || !Reserves(empire?.CoreKingdom, "court") || memorial.decision == "approve") return false;
        AiRulerSeat seat = Of(empire.CoreKingdom);
        if (seat.court_seen == Mark(memorial) || CourtSystem.DeciderPerson(empire).role != "emperor" ||
            Date.getMonthsSince(memorial.stage_time) > Rules.court_hold_months) return false;
        if (seat.pending.Length == 0)
        {
            seat.pending = "court";
            seat.pending_name = CourtSystem.IssueName(memorial.claim, empire);
        }
        return true;
    }

    // 丁忧、死谏这类待决之事(QingyiSystem.Tick)：同样先等它看过；到期前轮不到再问的，不等
    public static bool HoldsAffair(Empire empire, CourtAffair affair)
    {
        if (_seats.Count == 0 || !Reserves(empire?.CoreKingdom, "court")) return false;
        AiRulerSeat seat = Of(empire.CoreKingdom);
        if (seat.affair_seen == affair.since || CourtSystem.DeciderPerson(empire).role != "emperor") return false;
        double month = HelperFunc.WorldPace.MonthSeconds, wait = seat.asked_at < 0d ? 0d : Rules.court_gap_months - (World.world.getCurWorldTime() - seat.asked_at) / month;
        if (wait >= QingyiSystem.AffairMonths - Date.getMonthsSince(affair.since)) return false;
        if (seat.pending.Length == 0)
        {
            seat.pending = "court";
            seat.pending_name = affair.name;
        }
        return true;
    }

    private static string Mark(CourtMemorial memorial) => memorial.claim + "@" + (long)memorial.proposed;

    public static void Seen(AiRulerSeat seat, Kingdom realm)
    {
        if (!realm.IsEmpire() || CourtSystem.State(realm.GetEmpire()) is not { } state) return;
        if (state.memorial != null) seat.court_seen = Mark(state.memorial);
        if (state.affair != null) seat.affair_seen = state.affair.since;
    }

    // AI 管着外交的国，开战头几年的和谈由它提；过了年限照旧按局势议和，免得仗打不完
    // 打到存亡关头的那一方不再等它(见 LetsGo)：原生议和台照常替两边谈
    public static bool HoldsPeace(War war) => _seats.Count > 0 && war?.data != null &&
        (Reserves(war.main_attacker, "diplomacy") && !LetsGo(war, war.main_attacker) || Reserves(war.main_defender, "diplomacy") && !LetsGo(war, war.main_defender)) &&
        WarSituation.WarYears(war) < Rules.peace_hold_years;

    // 原生的"打不过就降"(SurrenderSystem.Consider)：它管着战争时先等它，打到存亡关头放手
    public static bool HoldsSurrender(War war, Kingdom self) => _seats.Count > 0 && Reserves(self, "war") && !LetsGo(war, self);

    // 丢城到几成或都城失守：放手让原生的议和、请降照常走(用户 2026-12-20 选「打不过就放手」)
    public static bool LetsGo(War war, Kingdom self)
    {
        if (war?.data == null || self == null) return false;
        (bool _, float lost, bool capital, float _) = SurrenderSystem.Plight(war, self);
        return Rules.war.LetsGo(lost, capital);
    }

    // 遣使馈赠攒下的好感，双方都有，随年月淡去(好感项 opinion_ai_gift)
    // 离间、资助、调停留下的好恶，各国 AI 记的都算(登记在 EmpireCraftOpinionAddition)
    public static int RiftOpinion(Kingdom main, Kingdom target)
    {
        if (_seats.Count == 0 || main?.data == null || target?.data == null) return 0;
        double now = World.world.getCurWorldTime();
        int sum = 0;
        foreach (AiRulerSeat seat in _seats)
            foreach (AiRulerRift rift in seat.rifts)
                if ((rift.a == main.id && rift.b == target.id || rift.a == target.id && rift.b == main.id) && now < rift.until && rift.until > rift.at)
                    sum += (int)Math.Round(rift.amount * (rift.until - now) / (rift.until - rift.at));
        return sum;
    }

    public static int GiftOpinion(Kingdom main, Kingdom target)
    {
        if (_seats.Count == 0) return 0;
        return Math.Max(Gift(main, target), Gift(target, main));
    }

    private static int Gift(Kingdom giver, Kingdom taker)
    {
        AiRulerSeat seat = Of(giver);
        if (seat == null || taker?.data == null || !seat.gifts.TryGetValue(taker.id, out double at)) return 0;
        double years = (World.world.getCurWorldTime() - at) / 60d, whole = Math.Max(1, Rules.gift_gap_years * 2);
        return (int)Math.Round(Rules.gift_opinion * Math.Max(0d, 1d - years / whole));
    }

    // ───────── 存档 ─────────
    public static void ResetWorldState()
    {
        _seats = new List<AiRulerSeat>();
        Touch();
    }

    public static List<AiRulerSeat> Save() => _seats.Count == 0 ? null : _seats.ToList();

    public static void Load(List<AiRulerSeat> seats)
    {
        _seats = (seats ?? new List<AiRulerSeat>()).Where(seat => seat != null && seat.kingdom >= 0).ToList();
        foreach (AiRulerSeat seat in _seats)
        {
            seat.powers ??= new List<string>();
            seat.wars ??= new List<long>();
            seat.gifts ??= new Dictionary<long, double>();
            seat.decisions ??= new List<AiRulerDecision>();
            seat.failed ??= "";
            seat.strategy ??= "";
            seat.stopped ??= "";
            seat.pending ??= "";
            seat.pending_name ??= "";
            seat.pots ??= new Dictionary<string, double>();
            seat.last ??= new Dictionary<string, double>();
            seat.plans_past = (seat.plans_past ?? new List<AiRulerPlan>()).Where(past => past != null).ToList();
            foreach (AiRulerDecision made in seat.decisions)
            {
                made.deeds ??= new List<AiRulerDeed>();
                made.situation ??= "";
                foreach (AiRulerDeed deed in made.deeds)
                    if (deed.state == 0) deed.state = deed.done ? AiRulerTrack.Done : AiRulerTrack.Failed;
            }
            foreach (AiRulerPlan plan in seat.plans_past.Append(seat.plan).Where(plan => plan != null))
            {
                plan.steps = (plan.steps ?? new List<AiRulerStep>()).Where(step => step != null).ToList();
                plan.first ??= new List<long>();
                plan.spare ??= new List<long>();
                plan.guard ??= new List<long>();
                foreach (AiRulerStep step in plan.steps)
                    if (step.state == 0) step.state = step.done ? AiRulerTrack.Done : AiRulerTrack.Going;
            }
        }
        Touch();
    }
}
