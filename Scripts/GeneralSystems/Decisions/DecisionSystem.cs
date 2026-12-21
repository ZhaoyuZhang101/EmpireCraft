using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using EmpireCraft.Scripts.AI;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems.Decisions;

// 决议(用户叫"帝国决策"，也叫谋划)的运行：模组自己的一套，游戏和独立服务器都走它，日后移植新工程时照搬(用户 2026-11-14
// "记得用自己的方式实现，因为这个核心我之后要移植到 unity 新项目"，选"模组自建决议框架")。
// 2026-12-02(朝堂人物纯数据化第 7 期第 2 步)：谋划按人记、脱离原版 Plot——发起人是人物视图(可没有实体)，数据、索引、查询见
// DecisionSystem.Schemes.cs；定义的条件与结果都收上下文(SchemeContext/SchemeDef)，要实体的只在结果里落成。
// 决议的内容(谁能办、办成了做什么)仍写在各决议的定义里(EmpireCraftPlotsAddition 等，group_id = empirecraft_diplomacy)；
// 怎么发起、办多久、何时作罢由这里定，规则是模组自己的：
//   · 发起走天平(见 DecisionScale)：君主、城主、权臣、派系首领每 ConsiderMonths 个月、只是族长的每 ChiefConsiderMonths 个月想一回；
//     月初主线程给本月该想的人取快照(Plan)，在别的核上逐人逐项过秤(推力÷阻力)，排出候选；到了各人的时候(Dispatch)，
//     主线程按候选从高到低跑决议自己的条件(读活的世界)、看付不付得起，第一项过的就发起；经过记进 LastCouncil 给天平页看；
//     门槛：身份(定义允许的 SchemeRole，见 AllowedRoles)、资望(见 Standing，按名望折算，定义的 min_level 当资望档)、定义里的才干与名望下限、
//     世界法则、花费(先出个人钱袋，君主城主不够的走国库公费，见 Pay)、定义自己的条件；
//     别处直接发起的(国家 AI 点名、窗口按钮、终端)走 Start，旧代码直接 newPlot 的也一并收进来(见 DecisionPatch、OnPlotCreated)；
//   · 推进：每月一回，进度加 PaceBase + 才干/2(才干取内政、军事、智力、外交里最高的一项，按人物视图读)；
//     办满就执行(开战类先等大军集结，见 WarReadinessSystem.Hold)；每月复核还该不该办(定义的 Continue / check_should_continue、目标还在、
//     发起人没身故卸任换国，见 StillFit)，不该办了就作罢；办了 LapseFactor 倍预计工期(至少 LapseMinMonths 个月)还没办成也作罢；
//   · 原版的谋划对象只当个"牌子"：发起人有实体时挂一块(地图图标、人物谋划页照常显示)，进度由这里写上去，原版不推进(见 DecisionPatch)；
//     没实体的不挂。目标以谋划数据为准，每月写到牌子上(旧代码直接 newPlot 立的，立项后从牌子上抄一回目标、名字)；
//   · 存档：随模组存档(SaveData.decisions)；读档时旧档的记录补编号、补发起人身份与国城，有实体的重新挂牌子(独立服务器不存原版谋划)。
// 帧率：过秤在别的核(ParallelWork)；主线程每月取一回快照，平时每帧只验到了时候的几个人、推几件到期的决议，合计限时 TickMilliseconds。
public sealed class DecisionCase
{
    // 谋划编号(模组发的，存档里唯一；旧档没有的读档时补发)
    public long id = -1;
    // 挂着的原版牌子的编号(发起人有实体时挂一块显示用；没挂为 -1)。旧档里这是谋划的主键
    public long plot = -1;
    public string def;
    // 发起人的人物编号(= 单位编号；凭空入谱的 = 族谱 actor_id；取人 PersonView.Of(initiator, -1L))，落成换号时跟到新号(见 Remap)
    public long initiator = -1;
    // 以什么身份发起(SchemeRole 的一样；别处点名发起、不在常设身份里的为 None)
    public SchemeRole role;
    // 发起时发起人所属的国、所在的城
    public long realm = -1, home = -1;
    public double started;
    // 下一回推进的世界时刻：各件错开在一个月里，免得月初一帧推完全部
    public double next;
    public float effort, progress;
    // 发起时天平的读数与砝码(天平页看；别处点名发起的没有)
    public float ratio;
    public List<ScaleWeight> weights;
    // 亲自掌着的君主点名发起的(手机上，见 TerminalHost.DecisionScale)
    public bool personal;
    // 上帝强令/别处点名强行发起的(同原版 plot.data.forced)
    public bool forced;
    // 目标：战争、国、城、人(人物编号)、同盟(旧档就是这几个字段名)
    public long war = -1, kingdom = -1, city = -1, actor = -1, alliance = -1;
    // 附议的人(人物编号)
    public List<long> supporters;
    // 牌子上的名字(empire_plots 这类按名字认是哪件诉求的；没有为空)
    public string label;
}

public static partial class DecisionSystem
{
    public const string Group = "empirecraft_diplomacy";
    // 君主、城主半年想一回，只是族长的一年想一回
    private const int ConsiderMonths = 6, ChiefConsiderMonths = 12, LapseMinMonths = 24, AdvancePerTick = 16;
    private const float PaceBase = 6f, LapseFactor = 4f, StandingPerTier = 85f, MinEffort = 10f;
    // 每帧推进与发起合用的时限(毫秒)；到了就留到下一帧
    private const double TickMilliseconds = 0.35d;
    // 发起每帧验条件的时限(毫秒)；排在最前的逾期半个月以上时放宽，免得越积越多
    private const double DispatchMs = 3d, OverdueDispatchMs = 6d;
    // 世界走得比 x20 还快时，发起的时限按倍数放宽，至多这么多倍(见 WorldPace)
    private const double MaxDispatchRush = 3d;
    // 想事勤的身份(半年想一回)；别的(只是族长)一年一回
    private const SchemeRole Frequent = SchemeRole.King | SchemeRole.CityLeader | SchemeRole.Minister | SchemeRole.FactionLeader | SchemeRole.Commander;
    // 君主、城主办的是公事：个人钱不够由国库出
    private const SchemeRole PublicRoles = SchemeRole.King | SchemeRole.CityLeader;

    private static readonly Dictionary<string, PlotAsset> Defs = new();
    private static readonly List<PlotAsset> Initiable = new();
    private static readonly List<DecisionCase> Queue = new();
    private static int _queueCursor;
    // 在办的谋划(按谋划编号)；按牌子、发起人、目标人的索引见 DecisionSystem.Schemes.cs
    private static readonly Dictionary<long, DecisionCase> Cases = new();
    private static readonly List<DecisionCase> Pending = new();
    private static readonly Dictionary<long, double> NextConsider = new();
    // 想发起决议的人(人物编号；有实体的记着实体，到了时候才建人物视图)；standard = 君主、城主、族长(各项都上秤)，
    // 否则是只因权臣、派系首领、统帅入名单的(只称定义点了这几样身份的)
    private static readonly List<(long id, Actor body, bool standard)> Pool = new();
    private static readonly Stopwatch Clock = new();
    private static bool _adopted, _restoring, _defInfosStale;
    // 落成换号撞上新编号已另有一件的(见 Remap)：下回推进时作罢(Remap 可能发生在别处遍历谋划的时候，不当场改集合)
    private static readonly HashSet<long> Superseded = new();
    // 定义的委托出过错的(按"定义:阶段"只记一回日志)
    private static readonly HashSet<string> FailedCalls = new();
    private static int _month = -1;
    // 各项定义允许的身份合起来(取快照时只查这几样)、权臣派系首领统帅里有定义收的(这几样的人进名单)
    private static SchemeRole _defRoles = SchemeRole.All, _askRoles = SchemeRole.All, _poolExtras;

    public static int Started, Finished, Lapsed, Dropped;

    // 有人亲自掌着的(手机席位上的君主，见 TerminalHost)：天平不替他发起，只在他的"可议之事"里给群臣建议；
    // 别处点名发起的(打仗时的征粮、勤王、驰援、求援等)照旧
    public static Func<Actor, bool> Steered;
    // 同上，按人认(君主改纯数据后席位上的君主多半没有实体，见 KingdomRulers)：挂了这个就照它判
    public static Func<PersonView, bool> SteeredPerson;
    public static readonly Dictionary<string, int> FinishedBy = new();

    public static void ResetWorldState()
    {
        Cases.Clear();
        Pending.Clear();
        NextConsider.Clear();
        Pool.Clear();
        Queue.Clear();
        ReadyList.Clear();
        _deciding = null;
        LastCouncil.Clear();
        Unfit.Clear();
        LastDone.Clear();
        DoneDefs.Clear();
        ByPlot.Clear();
        ByInitiator.Clear();
        ByTarget = new Dictionary<long, List<DecisionCase>>();
        Fresh.Clear();
        Superseded.Clear();
        _targetsDirty = true;
        _nextId = 1;
        _month = -1;
        _queueCursor = _readyCursor = 0;
        _decided = 0;
        _decidedPerMonth = 0d;
        _plannedAt = -1d;
    }

    public static bool Manages(PlotAsset asset) => asset != null && Adopt() && Defs.ContainsKey(asset.id);
    public static bool Manages(Plot plot) => plot?.data != null && ByPlot.ContainsKey(plot.data.id);
    public static PlotAsset Def(string id) => id != null && Adopt() && Defs.TryGetValue(id, out PlotAsset asset) ? asset : null;

    // 接手模组的决议：原版人物 AI(try_new_plot)从 basic_plots 里挑谋划，把模组的拿出来，改由这里发起；
    // 定义里 is_basic_plot 的由人物自行发起，其余只由别处点名发起
    private static bool Adopt()
    {
        if (_adopted) return true;
        PlotsLibrary library = AssetManager.plots_library;
        if (library == null || library.list.Count == 0) return false;
        _adopted = true;
        foreach (PlotAsset asset in library.list)
        {
            if (asset?.id == null || asset.group_id != Group || Defs.ContainsKey(asset.id)) continue;
            Defs[asset.id] = asset;
            if (!asset.is_basic_plot) continue;
            Initiable.Add(asset);
        }
        library.basic_plots.RemoveAll(asset => asset != null && Defs.ContainsKey(asset.id));
        LogService.LogInfo($"[EmpireCraft][决议] 接手 {Defs.Count} 项决议，其中 {Initiable.Count} 项由人物自行发起");
        // 没有上下文版定义的(漏了 DecisionSystem.Define)：发起不了，记一笔
        string[] bare = Defs.Keys.Where(id => SchemeOf(id) == null).ToArray();
        if (bare.Length > 0) LogService.LogWarning($"[EmpireCraft][决议] {bare.Length} 项没有上下文版定义，不发起：{string.Join("、", bare)}");
        return true;
    }

    // ───────── 立项 ─────────
    // 旧代码直接立的牌子(原版 newPlot 之后，见 DecisionPatch)：收进来；目标、名字是调用方立完牌子才写的，下回查询前抄(Fresh)
    public static void OnPlotCreated(Plot plot, Actor author, PlotAsset asset)
    {
        if (_restoring || _attaching || plot?.data == null || author?.data == null || !Manages(asset)) return;
        PersonView person = PersonView.Of(author);
        if (!person.Alive) return;
        // 同一人另有在办的：原版 setPlot 已把旧牌子换下(同以前"发起人换了别的"作罢)
        if (ByInitiator.TryGetValue(person.Id, out DecisionCase old))
        {
            Untrack(old);
            Unhang(PlotOf(old), PlotState.Cancelled);
            Dropped++;
        }
        double now = World.world.getCurWorldTime();
        var item = new DecisionCase
        {
            id = _nextId++, plot = plot.data.id, def = asset.id, initiator = person.Id, role = PrimaryRole(person, AllowedRoles(asset)),
            realm = author.kingdom?.data != null ? author.kingdom.data.id : -1L, home = author.city?.data != null ? author.city.data.id : -1L,
            started = now, next = now + WorldPace.MonthSeconds, effort = Math.Max(MinEffort, asset.progress_needed), forced = plot.data.forced
        };
        Track(item);
        Fresh.Add(item);
        Started++;
    }

    // 点名发起：别处(国家 AI、窗口按钮、终端、战时系统)替某人发起一项谋划，不过天平、不付花费。
    // check 为真时先验可否发起(Possible)；aim 在发起前预写目标。
    // 在忙不发起(replace 为真时先撤下他手上别的那件、身上原版自己的谋划，再发起；Begin 没过就不撤)；
    // 不沾定义允许的身份的，forced 才发起(记 None 身份)。古战争兼容模组接管的国家不发起。
    // 成了返回谋划；Begin 里附议了别人在办的同一件(ctx.Join)返回那件(发起人不是 person)；不成为空
    public static DecisionCase Start(PersonView person, string id, bool forced = true, bool check = false, Action<SchemeContext> aim = null,
        bool replace = false)
    {
        PlotAsset def = Def(id);
        SchemeDef scheme = SchemeOf(def);
        if (def == null || scheme == null || !person.Alive || World.world == null || Isolated(person)) return null;
        EnsureRestored();
        try
        {
            SchemeRole role = PrimaryRole(person, AllowedRoles(def));
            if (role == SchemeRole.None && !forced) return null;
            SchemeContext ctx = NewContext(person, def, scheme, role, null, forced);
            aim?.Invoke(ctx);
            if (check && scheme.Possible != null && !scheme.Possible(ctx)) return null;
            DecisionCase made = Open(person, def, ctx, forced, replace);
            if (made != null) return made;
            if (ctx.Joined != null) return ctx.Joined;
            // Begin 可能直接改了别人那件的附议名单(没走 ctx.Join)：重建索引再看
            _targetsDirty = true;
            return Schemes.Supports(person, id);
        }
        catch (Exception exception)
        {
            NoteFailure(id, "Start", exception);
            return null;
        }
    }

    // 作罢(不算办成)：别处要撤下某件(诉求不再显示成谋划、谕令探针试完)。quiet：不计进作罢数(探针试完撤下的)
    public static bool Cancel(DecisionCase item, bool quiet = false)
    {
        if (item == null || !Cases.ContainsKey(item.id)) return false;
        Close(item, PlotOf(item), finished: false, quiet);
        return true;
    }

    // 附议：把这人记进某件的附议名单(定义的 Begin 发现已有人在办同一件事时用，见 SchemeContext.Join)
    public static void AddSupporter(DecisionCase item, PersonView person)
    {
        if (item == null || !person.Exists || person.Id <= 0 || person.Id == item.initiator) return;
        item.supporters ??= new List<long>();
        if (item.supporters.Contains(person.Id)) return;
        item.supporters.Add(person.Id);
        _targetsDirty = true;
    }

    // 古战争兼容模组接管的国家(及其君主臣民)：用古战自己的一套，模组谋划不发起、在办的作罢(同 AncientWarfareIsolation 对委托的隔离)
    private static bool Isolated(PersonView person)
    {
        if (!EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.Loaded || !person.Alive) return false;
        return person.Body != null
            ? EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.Owns(person.Body)
            : EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.Owns(RealmOf(person));
    }

    // 上帝强令(原版谋划窗口先 cancelPlot 再发起，见 Define 的桥)：此人在办的那件牌子已被摘掉的，先了结，不然它还占着"在忙"
    internal static void ReapUnplated(PersonView person)
    {
        DecisionCase old = OfPerson(person.Id);
        Actor body = person.Body;
        if (old == null || old.plot < 0 || body == null) return;
        Plot plot = PlotOf(old);
        if (plot == null || body.plot != plot) Cancel(old);
    }

    // 定义的委托出错：只记一回日志，当作不成
    private static void NoteFailure(string def, string stage, Exception exception)
    {
        if (FailedCalls.Add(def + ":" + stage))
            LogService.LogWarning($"[EmpireCraft][决议] {def} 的 {stage} 出错，当作不成：{exception.GetType().Name}: {exception.Message}");
    }

    private static bool Guarded(Func<SchemeContext, bool> call, SchemeContext ctx, string stage)
    {
        if (call == null) return true;
        try
        {
            return call(ctx);
        }
        catch (Exception exception)
        {
            NoteFailure(ctx?.Id, stage, exception);
            return false;
        }
    }

    // 顶替：撤下这人手上别的那件模组谋划、身上原版自己的谋划(以前点名立牌子会把身上的牌子顶掉)
    private static void Displace(PersonView person, string id)
    {
        DecisionCase old = OfPerson(person.Id);
        if (old != null && old.def != id) Cancel(old);
        Plot worn = person.Body?.plot;
        if (worn?.data != null && worn.isActive() && !Manages(worn.getAsset())) worn.finishPlot(PlotState.Cancelled, null);
    }

    public static bool Cancel(PersonView person, string def = null)
    {
        DecisionCase item = Schemes.Of(person);
        return item != null && (def == null || item.def == def) && Cancel(item);
    }

    // 人物身故(统一入口 PersonDeath 调)：他发起的那件当场失主作罢(以前等月底推进才发现发起人没了)。
    // 正在推进的那件(结果里当场处死了发起人)不在这里作罢：记进 Superseded，推进那边照常了结(办成就算办成，
    // 没了结的下回推进时作罢)，免得同一件既算作罢又算办成。
    // 以他为目标、他附议的照旧由推进时按定义查(目标还在不在、附议的人不论生死)
    public static void OnPersonGone(long personId)
    {
        if (personId <= 0 || Cases.Count == 0 && Pending.Count == 0) return;
        DecisionCase item = OfPerson(personId);
        if (item == null || !Cases.ContainsKey(item.id)) return;
        if (ReferenceEquals(item, _stepping))
        {
            Superseded.Add(item.id);
            return;
        }
        Drop(item, PlotOf(item));
    }

    // 正在推进(Step)的那件：结果、复核里可能当场处死发起人(见 OnPersonGone)
    private static DecisionCase _stepping;

    // 立项：建谋划(发起时挑目标见定义的 Begin)，有实体的挂牌子。replace：Begin 过了再撤下手上别的(见 Displace)
    private static DecisionCase Open(PersonView person, PlotAsset def, SchemeContext ctx, bool forced, bool replace = false)
    {
        SchemeDef scheme = SchemeOf(def);
        if (scheme == null || Isolated(person) || !replace && Schemes.Busy(person)) return null;
        double now = World.world.getCurWorldTime();
        ctx ??= NewContext(person, def, scheme, PrimaryRole(person, AllowedRoles(def)), null, forced);
        if (scheme.Begin != null && !Guarded(scheme.Begin, ctx, "Begin")) return null;
        if (replace) Displace(person, def.id);
        if (Schemes.Busy(person)) return null;
        var item = new DecisionCase
        {
            id = _nextId++, def = def.id, initiator = person.Id, role = ctx.Role,
            realm = ctx.Realm?.data != null ? ctx.Realm.data.id : -1L, home = ctx.City?.data != null ? ctx.City.data.id : -1L,
            started = now, next = now + WorldPace.MonthSeconds, effort = Math.Max(MinEffort, def.progress_needed), forced = forced
        };
        ctx.Case = item;
        ctx.Write(item);
        Track(item);
        Started++;
        Hang(item, person);
        return item;
    }

    // 已立项和已过秤的谋划每帧分批处理。只有月度名单和过秤会按共享预算顺延。
    public static void Tick()
    {
        if (World.world?.plots == null || !Config.game_loaded || Config.paused || SmoothLoader.isLoading() || !Adopt()) return;
        if (Pending.Count > 0) Restore();
        SyncFresh();
        Clock.Restart();
        using (FrameProfiler.Measure("决议·推进")) Advance();
        using (FrameProfiler.Measure("决议·发起")) Dispatch();
        if (CurrentMonth != _month)
            FrameJobs.Run("决议·筹划", FrameJobs.Priority.Normal, PlanMonth, measure: false);
    }

    private static int CurrentMonth => Date.getCurrentYear() * 12 + Date.getCurrentMonth();

    private static void PlanMonth()
    {
        if (_month < 0) AdoptOrphans();
        _month = CurrentMonth;
        using (FrameProfiler.Measure("决议·名单")) RebuildPool();
        Plan();
    }

    // 推进到期的决议(每件每月一回，各自的时刻错开)：轮着看，每帧限量限时
    private static void Advance()
    {
        if (Queue.Count == 0) return;
        double now = World.world.getCurWorldTime(), rush = WorldPace.Rush;
        for (int seen = 0, steps = 0, n = Queue.Count; seen < n && steps < AdvancePerTick * rush && Queue.Count > 0; seen++)
        {
            if (seen > 0 && Clock.Elapsed.TotalMilliseconds > TickMilliseconds * rush) break;
            if (_queueCursor >= Queue.Count) _queueCursor = 0;
            DecisionCase item = Queue[_queueCursor];
            if (!Cases.TryGetValue(item.id, out DecisionCase live) || !ReferenceEquals(live, item))
            {
                Queue.RemoveAt(_queueCursor);
                continue;
            }
            if (now < item.next)
            {
                _queueCursor++;
                continue;
            }
            steps++;
            int months = DecisionPace.Months(now, item.next, WorldPace.MonthSeconds);
            item.next = DecisionPace.Next(now, item.next, WorldPace.MonthSeconds, months);
            bool closed;
            DecisionCase outer = _stepping;
            _stepping = item;
            try
            {
                closed = Step(item, now, months);
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][决议] {item.def} 推进出错，作罢：{exception.GetType().Name}: {exception.Message}");
                closed = Close(item, PlotOf(item), finished: false);
            }
            finally
            {
                _stepping = outer;
            }
            // 推进当中发起人身故记下的(见 OnPersonGone)：这一回已了结的不再留着
            if (closed) Superseded.Remove(item.id);
            if (closed) Queue.RemoveAt(_queueCursor);
            else _queueCursor++;
        }
    }

    // 推进一件：返回 true = 已了结(办成或作罢)。months：这一回算几个月的进度(晚了的补上，见 DecisionPace.Months)
    private static bool Step(DecisionCase item, double now, int months)
    {
        PlotAsset def = Def(item.def);
        SchemeDef scheme = SchemeOf(def);
        PersonView person = Schemes.Initiator(item);
        Plot plot = PlotOf(item);
        if (def == null || scheme == null || !person.Alive || Superseded.Remove(item.id)) return Drop(item, plot);
        Actor body = person.Body;
        if (item.plot >= 0 && (plot == null || body == null || body.plot != plot))
        {
            // 发起人身上换成了别的牌子(别处点名发起了别的、原版 AI 起了原版谋划)：照旧作罢
            Plot worn = body?.plot;
            if (worn?.data != null && worn.isActive() && worn != plot) return Drop(item, plot);
            // 原版摘了显示用的牌子(世界法则、不再是文明国、并回人口)：旧牌子收掉，接着办，有实体的下面重挂
            Unhang(plot, PlotState.Cancelled);
            SetPlot(item, null);
            plot = null;
        }
        if (!StillFit(item, person, def)) return Close(item, plot, finished: false);
        // 世界法则关了(外交、叛乱)：同原版谋划作罢
        if (!def.isAllowedByWorldLaws()) return Close(item, plot, finished: false);
        SchemeContext ctx = NewContext(person, def, scheme, item.role, item, item.forced);
        if (!TargetsAlive(def, ctx) || scheme.Continue != null && !scheme.Continue(ctx)) return Close(item, plot, finished: false);
        ctx.Write(item);
        plot ??= Hang(item, person);
        if (plot != null) Push(item, plot);
        item.progress = Math.Min(item.effort, item.progress + Pace(person) * months);
        Show(item, plot, now);
        if (item.progress < item.effort)
        {
            if (Date.getMonthsSince(item.started) > LapseMonths(item, person)) return Close(item, plot, finished: false);
            return false;
        }
        if (WarReadinessSystem.Hold(item.def, RealmOf(person), Schemes.TargetKingdom(item), HoldKey(item))) return false;
        bool done = scheme.Execute != null && scheme.Execute(ctx);
        if (done) scheme.After?.Invoke(ctx);
        // 结果里落成、即位的，牌子可能已换了实体
        return Close(item, PlotOf(item), finished: done);
    }

    // 开战暂缓按谋划记(与原版牌子编号错开，见 WarReadinessSystem.Hold)
    private static long HoldKey(DecisionCase item) => -1L - item.id;

    // 目标还在(同原版 Plot.checkInitiatorAndTargets，按谋划数据看)
    private static bool TargetsAlive(PlotAsset def, SchemeContext ctx)
    {
        if (def.check_target_actor && !ctx.TargetPerson.Alive) return false;
        if (def.check_target_alliance && ctx.TargetAlliance?.isAlive() != true) return false;
        if (def.check_target_city && ctx.TargetCity?.isAlive() != true) return false;
        if (def.check_target_kingdom && (ctx.TargetKingdom?.isAlive() != true || !ctx.TargetKingdom.hasCities())) return false;
        if (def.check_target_war && ctx.TargetWar?.isAlive() != true) return false;
        return true;
    }

    private static float Talent(PersonView person) =>
        Math.Max(0, Math.Min(30, Math.Max(Math.Max(person.Stat("intelligence"), person.Stat("stewardship")),
            Math.Max(person.Stat("diplomacy"), person.Stat("warfare")))));

    private static float Pace(PersonView person) => PaceBase + Talent(person) * 0.5f;

    private static int LapseMonths(DecisionCase item, PersonView person) =>
        Math.Max(LapseMinMonths, (int)Math.Ceiling(item.effort / Pace(person) * LapseFactor));

    // 有实体的发起人挂一块牌子(只为显示；身上已挂着别的谋划就不挂)，目标、名字照谋划数据写上
    // required：结果里原版流程要读牌子(见 Schemes.PlateFor)，纯净地图下也挂
    private static Plot Hang(DecisionCase item, PersonView person, bool required = false)
    {
        // 纯净地图只为显示的牌子不挂：谋划图标由本国都城中央画(见 EmpireCraftQuantumSpriteLibrary.DrawSchemePlots，不跟人走)
        if (PureMapMode.Enabled && !required) return null;
        Actor body = person.Body;
        PlotAsset def = Def(item.def);
        if (body?.data == null || def == null || World.world?.plots == null) return null;
        if (body.plot != null && body.plot.isActive())
        {
            Plot worn = body.plot;
            if (worn.data != null && ByPlot.TryGetValue(worn.data.id, out DecisionCase mine)) return ReferenceEquals(mine, item) ? worn : null;
            // 原版自己的谋划：不挂
            if (!Manages(worn.getAsset())) return null;
            // 模组谋划的牌子却不归哪件谋划(旧档迁移留下的、记录丢了的)：摘掉再挂自己的，不然它一直占着身上
            worn.finishPlot(PlotState.Cancelled, null);
            if (body.plot == worn) body.leavePlot();
        }
        Plot made;
        _attaching = true;
        try
        {
            // 强令立(原版不强令时要扣发起人的钱)，强不强令照谋划记的
            made = World.world.plots.newPlot(body, def, true);
        }
        finally
        {
            _attaching = false;
        }
        if (made?.data == null) return null;
        made.data.forced = item.forced;
        SetPlot(item, made);
        Push(item, made);
        return made;
    }

    // 牌子上的进度(游戏里谋划的进度条、别的系统查"进度满了没有")。last_update_progress 一直留 0：
    // 原版遗忘检查(PlotManager.checkForgottenPlots，约四个月没推进就摘)只看不为 0 的；托管牌子的去留由这里定
    // (大图快进时每帧推不完、休眠小人没有原版 AI 刷新，以前会被当作遗忘摘掉、整件作罢)
    private static void Show(DecisionCase item, Plot plot, double now)
    {
        if (plot?.data == null) return;
        plot.data.progress_current = item.progress;
        plot.progress_target = item.progress;
        plot.last_update_progress = 0d;
    }

    // 摘牌子：发起人身上已换了别的牌子的不动(原版名册清空后自己作罢；这里收会把发起人身上的新牌子一起摘掉，见原版 Plot.finishPlot)。
    // 发起人已不在世的不给他记心情、状态
    private static void Unhang(Plot plot, PlotState state)
    {
        if (plot?.data == null || !plot.isActive()) return;
        Actor author = plot.getAuthor();
        if (author?.data != null && author.plot != null && author.plot != plot) return;
        plot.finishPlot(state, author?.data != null && !author.isRekt() && author.isAlive() ? author : null);
        // 原版 finishPlot 只让名册(units)里的人离开牌子，名册要等谋划管理器下一轮刷新才收进新挂牌子的发起人：
        // 刚挂上就了结的(同一月里挂牌、办成或作罢)发起人身上还留着这块牌子，牌子回收后原版人物 AI 的
        // BehCheckPlotBase.shouldRetry 读到已回收的谋划(资产为空)就报空引用(一局上百次)。这里补一次离开
        if (author?.data != null && author.plot == plot) author.leavePlot();
    }

    private static bool Close(DecisionCase item, Plot plot, bool finished, bool quiet = false)
    {
        Untrack(item);
        if (finished)
        {
            NoteDone(item);
            Finished++;
            FinishedBy[item.def] = FinishedBy.TryGetValue(item.def, out int done) ? done + 1 : 1;
        }
        else if (!quiet) Lapsed++;
        Unhang(plot, finished ? PlotState.Finished : PlotState.Cancelled);
        return true;
    }

    // 失主(定义没了、发起人身故、牌子被别处摘了)
    private static bool Drop(DecisionCase item, Plot plot)
    {
        Untrack(item);
        Dropped++;
        Unhang(plot, PlotState.Cancelled);
        return true;
    }

    // ───────── 发起：天平(见 DecisionScale) ─────────
    // 资望：按名望折算的档次，定义里的 min_level 当资望档用(游戏存档里君主名望中位约 220、四分之三位约 340)
    public static int Standing(Actor actor) => Standing(PersonView.Of(actor));
    public static int Standing(PersonView person) => 1 + (int)(Math.Max(0, person.Renown) / StandingPerTier);

    // 过完秤、等主线程办的：某人到了时候(due)，按候选从高到低验条件、发起
    private sealed class Ready
    {
        public long actor;
        public double due;
        public List<DecisionScale.Option> options;
    }

    // 一回议决的经过(决议天平页看)：谁、何时、各候选的读数与砝码、结果
    public sealed class Council
    {
        public long actor;
        public string name;
        public double at;
        public readonly List<(string def, float ratio, List<ScaleWeight> weights, string outcome)> options = new();
    }

    private static readonly List<DecisionScale.DefInfo> DefInfos = new();
    private static readonly List<Ready> ReadyList = new();
    private static readonly Dictionary<long, Council> LastCouncil = new();
    // 各国各项决议上回办成的世界时刻(按 DefInfo.index)、各类上回办成的时刻(按 DecisionKind)；不存档，读档后从头记
    private static readonly Dictionary<long, (double[] byDef, double[] byKind)> LastDone = new();
    // 各国各项上回办成的时间，亲自发起的大政也在内
    private static readonly Dictionary<(long realm, string def), double> DoneDefs = new();
    // 各人各项决议上回验条件不合的时刻(见 DecisionScale.UnfitMonths)；不存档
    private static readonly Dictionary<long, double[]> Unfit = new();
    private static int _readyCursor;
    public static int Planned, Weighed;
    // 上回排名单以来议完几人、一个月议得完几人(见 DecisionPace)；君主在名单最前头的几个
    private static int _decided, _poolRulers;
    private static double _decidedPerMonth, _plannedAt = -1d;

    public static Council LastCouncilOf(Kingdom realm) => realm?.data != null && LastCouncil.TryGetValue(realm.data.id, out Council council) ? council : null;

    // 想发起决议的人(每月重排一回)：各国君主、各城城主、各族族长；有定义收权臣、派系首领、统帅的，再加这几样的人(可没有实体)
    private static void RebuildPool()
    {
        Pool.Clear();
        if (_defInfosStale || DefInfos.Count != Initiable.Count) BuildDefInfos();
        var seen = new HashSet<long>();
        void AddBody(Actor actor)
        {
            if (actor?.data != null && actor.isAlive() && !Isolated(PersonView.Of(actor)) && seen.Add(actor.data.id))
                Pool.Add((actor.data.id, actor, true));
        }
        void Add(PersonView person, bool standard)
        {
            if (person.Alive && person.Id > 0 && !Isolated(person) && seen.Add(person.Id)) Pool.Add((person.Id, person.Body, standard));
        }
        // 君主按人认(君主改纯数据的国里是国官职的任上者，没有实体也进名单，真要办事时才落成，见 KingdomRulers)
        foreach (Kingdom kingdom in World.world.kingdoms)
            if (kingdom?.data != null) Add(kingdom.RulerPerson(), true);
        _poolRulers = Pool.Count;
        // 城主按人认(纯净地图下多是纯数据人，城官职的任上者，见 CityLeaders)：没有实体的也进名单，真要办事时才落成
        foreach (City city in World.world.cities)
            if (city?.data != null) Add(city.LeaderPerson(), true);
        foreach (Clan clan in World.world.clans) AddBody(clan?.getChief());
        if ((_poolExtras & (SchemeRole.Minister | SchemeRole.FactionLeader)) != 0 && ModClass.EMPIRE_MANAGER != null)
        {
            foreach (Empire empire in ModClass.EMPIRE_MANAGER)
            {
                if (empire?.data == null || empire.isRekt() || empire.IsArchived()) continue;
                if ((_poolExtras & SchemeRole.Minister) != 0) Add(CourtSystem.MinisterPerson(empire), false);
                if ((_poolExtras & SchemeRole.FactionLeader) == 0) continue;
                List<EmpireCraft.Scripts.Regimes.FixedFaction> factions = empire.CoreKingdom?.GetRegime()?.GetPlayerFactions();
                if (factions == null) continue;
                foreach (EmpireCraft.Scripts.Regimes.FixedFaction faction in factions)
                    if (faction != null) Add(faction.GetLeaderPerson(), false);
            }
        }
        if ((_poolExtras & SchemeRole.Commander) != 0)
            foreach ((Kingdom _, EmpireCraft.Scripts.Data.CorpsData corps) in CorpsSystem.All())
                Add(CorpsSystem.GeneralView(corps), false);
        if (NextConsider.Count > Pool.Count * 4 + 500) NextConsider.Clear();
        if (Unfit.Count > Pool.Count * 2 + 500) Unfit.Clear();
    }

    private static void BuildDefInfos()
    {
        DefInfos.Clear();
        _defInfosStale = false;
        _defRoles = _askRoles = SchemeRole.None;
        for (int i = 0; i < Initiable.Count; i++)
        {
            PlotAsset def = Initiable[i];
            SchemeRole roles = AllowedRoles(def);
            // 只由人亲自发起的，不往天平的发起人名单里添身份
            bool picksPerson = SchemeOf(def)?.People != null;
            _askRoles |= roles;
            if (!picksPerson) _defRoles |= roles;
            var info = new DecisionScale.DefInfo
            {
                index = i, id = def.id, kind = DecisionScale.KindOf(def.id), minStanding = def.min_level, minRenown = def.min_renown_actor,
                minRealmRenown = def.min_renown_kingdom, minIntelligence = def.min_intelligence, minDiplomacy = def.min_diplomacy,
                minWarfare = def.min_warfare, minStewardship = def.min_stewardship, cost = def.money_cost,
                byKing = def.can_be_done_by_king, byLeader = def.can_be_done_by_leader, byClan = def.can_be_done_by_clan_member,
                roles = (int)roles,
                manual = picksPerson || RulerDecrees.IsManual(def.id), minAuthority = RulerDecrees.MinAuthority(def.id), gravity = RulerDecrees.Gravity(def.id)
            };
            DefInfos.Add(info);
        }
        _poolExtras = _defRoles & (SchemeRole.Minister | SchemeRole.FactionLeader | SchemeRole.Commander);
    }

    // 世界法则每月看一回(过秤时只读这一份)
    private static void RefreshLaws()
    {
        bool diplomacy = WorldLawLibrary.world_law_diplomacy?.isEnabled() != false;
        bool rebellion = WorldLawLibrary.world_law_rebellions?.isEnabled() != false;
        foreach (DecisionScale.DefInfo info in DefInfos)
        {
            PlotAsset def = Initiable[info.index];
            info.lawsAllow = (!def.requires_diplomacy || diplomacy) && (!def.requires_rebellion || rebellion);
        }
    }

    // 月初：本月该想事的人取快照(主线程)，交给别的核过秤，过完的排进 ReadyList 等到时候再办
    private static void Plan()
    {
        if (Initiable.Count == 0 || Pool.Count == 0) return;
        if (_defInfosStale || DefInfos.Count != Initiable.Count) BuildDefInfos();
        RefreshLaws();
        double now = World.world.getCurWorldTime();
        double month = WorldPace.MonthSeconds;
        var snapshots = new List<DecisionScale.Snapshot>();
        var dues = new List<double>();
        if (_plannedAt >= 0d && now > _plannedAt) _decidedPerMonth = DecisionPace.Rate(_decidedPerMonth, _decided, (now - _plannedAt) / month);
        _plannedAt = now;
        _decided = 0;
        int backlog = ReadyList.Count - _readyCursor;
        int intake = DecisionPace.Intake(backlog, backlog > 0 && ReadyList[_readyCursor].due < now - 0.5d * month, _decidedPerMonth);
        var realms = new Dictionary<long, DecisionScale.Snapshot>();
        Dictionary<long, int> busy = null;
        using (FrameProfiler.Measure("决议·取快照"))
        {
            // 没到想事的时候先跳过(身份、国要多查几张表)；到了的按先后排，收不下的(见 intake)不动它的时候，下个月先收
            var ready = new List<(int index, double order)>();
            for (int i = 0; i < Pool.Count; i++)
            {
                bool seen = NextConsider.TryGetValue(Pool[i].id, out double at);
                if (seen && at >= now + month) continue;
                ready.Add((i, (seen ? at : double.MinValue) - (i < _poolRulers ? DecisionPace.RulerLeadMonths * month : 0d)));
            }
            if (ready.Count > intake) ready.Sort((a, b) => a.order != b.order ? a.order.CompareTo(b.order) : a.index.CompareTo(b.index));
            foreach ((int index, double _) in ready)
            {
                if (snapshots.Count >= intake) break;
                (long id, Actor entry, bool standard) = Pool[index];
                bool known = NextConsider.TryGetValue(id, out double due);
                PersonView person = entry != null ? PersonView.Of(entry) : PersonView.Of(id, -1L);
                if (!person.Alive || person.Id != id || Schemes.Busy(person) || Isolated(person)) continue;
                Actor body = person.Body;
                if (body != null && !body.isKingdomCiv()) continue;
                Kingdom realm = RealmOf(person);
                if (realm == null) continue;
                // 只因权臣、派系首领、统帅入名单的，只称定义点了这几样身份的
                SchemeRole roles = RolesOf(person, standard ? _defRoles : _poolExtras);
                if (roles == SchemeRole.None) continue;
                double interval = ((roles & Frequent) != 0 ? ConsiderMonths : ChiefConsiderMonths) * month;
                if (!known)
                {
                    // 头一回见到：错开到往后一段里的某个时候，免得读档后大家同一个月一齐想
                    NextConsider[id] = due = now + Randy.randomFloat(0f, (float)interval);
                    if (due >= now + month) continue;
                }
                NextConsider[id] = Math.Max(due, now) + interval;
                if (SteeredPerson != null ? SteeredPerson(person) : body != null && Steered != null && Steered(body)) continue;
                busy ??= BusyByRealm();
                snapshots.Add(Take(person, roles, realm, now, month, realms, busy));
                dues.Add(Math.Max(due, now));
            }
        }
        if (snapshots.Count == 0) return;
        var results = new List<DecisionScale.Option>[snapshots.Count];
        using (FrameProfiler.Measure("决议·过秤"))
            ParallelWork.For(snapshots.Count, i => results[i] = DecisionScale.Weigh(snapshots[i], DefInfos));
        Planned += snapshots.Count;
        for (int i = 0; i < snapshots.Count; i++)
        {
            if (results[i] == null || results[i].Count == 0) continue;
            Weighed++;
            ReadyList.Add(new Ready { actor = snapshots[i].actor, due = dues[i], options = results[i] });
        }
        if (_readyCursor > 0) ReadyList.RemoveRange(0, Math.Min(_readyCursor, ReadyList.Count));
        _readyCursor = 0;
        ReadyList.Sort((a, b) => a.due.CompareTo(b.due));
    }

    private static Dictionary<long, int> BusyByRealm()
    {
        var busy = new Dictionary<long, int>();
        foreach (DecisionCase item in Cases.Values)
        {
            if (item.realm < 0) continue;
            busy[item.realm] = busy.TryGetValue(item.realm, out int count) ? count + 1 : 1;
        }
        return busy;
    }

    private static DecisionScale.Snapshot Take(PersonView person, SchemeRole roles, Kingdom realm, double now, double month,
        Dictionary<long, DecisionScale.Snapshot> realms, Dictionary<long, int> busy)
    {
        long realmId = realm.data.id;
        if (!realms.TryGetValue(realmId, out DecisionScale.Snapshot shared))
        {
            Empire empire = realm.GetEmpire();
            float authority = empire != null && empire.CoreKingdom == realm ? empire.Legitimacy / 100f : RealmAuthority.Get(realm) / 100f;
            LastDone.TryGetValue(realmId, out var done);
            realms[realmId] = shared = new DecisionScale.Snapshot
            {
                realm = realmId, realmRenown = realm.getRenown(), treasury = StateSettlementSystem.DiscretionaryFunds(realm),
                wars = realm.GetWarsCached(false).Count, busy = busy.TryGetValue(realmId, out int count) ? count : 0,
                authority = Math.Max(0f, Math.Min(1f, authority)), lastByDef = done.byDef, lastByKind = done.byKind
            };
        }
        Actor body = person.Body;
        bool king = (roles & SchemeRole.King) != 0;
        long id = person.Id;
        return new DecisionScale.Snapshot
        {
            actor = id, realm = realmId, king = king, leader = (roles & SchemeRole.CityLeader) != 0, roles = (int)roles,
            standing = Standing(person), skipsWarRulerGate = king && body != null && EmpireCraftPlotsAddition.SkipsWarPlotRulerGate(body),
            renown = person.Renown, intelligence = person.Stat("intelligence"), diplomacy = person.Stat("diplomacy"), warfare = person.Stat("warfare"),
            stewardship = person.Stat("stewardship"), talent = (int)Talent(person), money = (int)Math.Max(0L, Math.Min(int.MaxValue, person.Money)),
            realmRenown = shared.realmRenown, treasury = shared.treasury, wars = shared.wars, busy = shared.busy, authority = shared.authority,
            month = _month, now = now, lastByDef = shared.lastByDef, lastByKind = shared.lastByKind, monthSeconds = month,
            unfitByDef = Unfit.TryGetValue(id, out double[] unfit) ? unfit : null
        };
    }

    // 平时每帧：到了时候的，按候选从高到低跑决议自己的条件(读活的世界，只能在主线程)，过了且付得起就发起
    private static void Dispatch()
    {
        if (ReadyList.Count == 0 && _deciding == null) return;
        double now = World.world.getCurWorldTime();
        double stale = now - DecisionPace.StaleMonths * WorldPace.MonthSeconds;
        // 按时限办：一个人的候选有十几项，每项都在主线程跑决议自己的条件(开战类还要搜目标)，一项一项验，时限到了记下验到哪儿，下一帧接着
        // (以前每帧不看时限至少办掉两个人、逾期时四分之一，候选又一口气验完，性能日志"决议·发起"每十秒就有一下五六十毫秒)。
        // 每帧至少验一项；逾期半个月以上、世界走得快时放宽；议不完时月初少收人(见 DecisionPace)，不会越积越多
        bool overdue = _readyCursor < ReadyList.Count && ReadyList[_readyCursor].due < now - 0.5d * WorldPace.MonthSeconds;
        double limit = (overdue ? OverdueDispatchMs : DispatchMs) * Math.Min(MaxDispatchRush, WorldPace.Rush);
        long started = Stopwatch.GetTimestamp();
        bool Spent() => (Stopwatch.GetTimestamp() - started) * 1000d / Stopwatch.Frequency >= limit;
        while (true)
        {
            if (_deciding == null)
            {
                if (_readyCursor >= ReadyList.Count || ReadyList[_readyCursor].due > now) break;
                Ready ready = ReadyList[_readyCursor++];
                // 积得太久的：读数过时了，放回去重新过秤
                if (ready.due < stale)
                {
                    NextConsider[ready.actor] = ready.due;
                    continue;
                }
                _deciding = new Deciding { ready = ready };
            }
            try
            {
                if (DecideNext(_deciding))
                {
                    _deciding = null;
                    _decided++;
                }
            }
            catch (Exception exception)
            {
                _deciding = null;
                LogService.LogWarning($"[EmpireCraft][决议] 发起出错：{exception.GetType().Name}: {exception.Message}");
            }
            if (Spent()) break;
        }
        if (_readyCursor >= ReadyList.Count)
        {
            ReadyList.Clear();
            _readyCursor = 0;
        }
        else if (_readyCursor > 256)
        {
            ReadyList.RemoveRange(0, _readyCursor);
            _readyCursor = 0;
        }
    }

    private const double SlowDecideMs = 30d;
    private static int _slowDecideLogged;

    // 正议着的一个人：候选验到第几项、这一回的经过
    private sealed class Deciding
    {
        public Ready ready;
        public int next;
        public Council council;
        public bool done;
    }

    private static Deciding _deciding;
    // 各项决议验条件的计时段名(性能诊断看哪一项贵)
    private static readonly Dictionary<string, string> CheckLabels = new();

    private static string CheckLabel(string def)
    {
        if (!CheckLabels.TryGetValue(def, out string label)) CheckLabels[def] = label = "决议·验·" + def;
        return label;
    }

    // 接着验一项；这个人议完了(或中途议不成了)返回 true
    private static bool DecideNext(Deciding item)
    {
        PersonView person = PersonView.Of(item.ready.actor, -1L);
        if (!person.Alive || Schemes.Busy(person)) return true;
        Kingdom realm = RealmOf(person);
        if (realm == null) return true;
        if (SteeredPerson != null ? SteeredPerson(person) : person.Body != null && Steered != null && Steered(person.Body)) return true;
        List<DecisionScale.Option> options = item.ready.options;
        item.council ??= new Council { actor = person.Id, name = person.Name, at = World.world.getCurWorldTime() };
        if (item.next < options.Count)
        {
            DecisionScale.Option option = options[item.next++];
            // 定义改过(政体编辑器换了名单)：序号对不上的不验
            if (option.def < 0 || option.def >= Initiable.Count) return true;
            PlotAsset def = Initiable[option.def];
            string outcome;
            long started = FrameProfiler.Enabled ? Stopwatch.GetTimestamp() : 0L;
            using (FrameProfiler.Measure(CheckLabel(def.id))) outcome = Decide(person, def, option);
            item.done = outcome == "decision_outcome_started";
            item.council.options.Add((def.id, option.ratio, option.weights, outcome));
            // 性能诊断开着时：一件决议的条件、立项一回超过 SlowDecideMs 的记下是哪一件(决议·发起偶有上秒的尖峰，查是谁)
            if (started != 0L)
            {
                double ms = (Stopwatch.GetTimestamp() - started) * 1000d / Stopwatch.Frequency;
                if (ms >= SlowDecideMs && _slowDecideLogged++ < 20)
                    LogService.LogInfo($"[EmpireCraft][决议·慢] {def.id} {outcome} 用了 {ms:F1} ms(国 {realm.data.name})");
            }
        }
        // 发起了一件，余下的候选不再验
        if (item.done)
            for (; item.next < options.Count; item.next++)
                if (options[item.next].def >= 0 && options[item.next].def < Initiable.Count)
                    item.council.options.Add((Initiable[options[item.next].def].id, options[item.next].ratio, options[item.next].weights, "decision_outcome_skipped"));
        if (item.next < options.Count) return false;
        LastCouncil[realm.data.id] = item.council;
        return true;
    }

    // 验一项、合适就立项；返回结果的文字键
    private static string Decide(PersonView person, PlotAsset def, DecisionScale.Option option)
    {
        if (!Fits(person, def, out SchemeContext ctx))
        {
            NoteUnfit(person.Id, option.def);
            return "decision_outcome_unfit";
        }
        if (!CanPay(person, def.money_cost)) return "decision_outcome_cost";
        DecisionCase item = Open(person, def, ctx, true);
        if (item == null) return "decision_outcome_unfit";
        Pay(person, def.money_cost);
        item.ratio = option.ratio;
        item.weights = option.weights;
        return "decision_outcome_started";
    }

    // 可否发起(身份、定义自己的条件)：ctx 带上 Possible 顺手挑好的目标，发起时沿用
    private static bool Fits(PersonView person, PlotAsset def, out SchemeContext ctx, Kingdom aim = null)
    {
        ctx = null;
        SchemeDef scheme = SchemeOf(def);
        if (scheme == null || Isolated(person)) return false;
        SchemeRole role = PrimaryRole(person, AllowedRoles(def));
        if (role == SchemeRole.None) return false;
        ctx = NewContext(person, def, scheme, role, null, true);
        if (aim != null) ctx.TargetKingdom = aim;
        return Guarded(scheme.Possible, ctx, "Possible");
    }

    private static void NoteUnfit(long id, int def)
    {
        if (!Unfit.TryGetValue(id, out double[] unfit))
        {
            Unfit[id] = unfit = new double[Math.Max(1, Initiable.Count)];
            for (int i = 0; i < unfit.Length; i++) unfit[i] = -1d;
        }
        if (def >= 0 && def < unfit.Length) unfit[def] = World.world.getCurWorldTime();
    }

    // 办成了记下(新近办过的阻力)：记在发起时的国上
    private static void NoteDone(DecisionCase item)
    {
        if (item.realm < 0) return;
        DoneDefs[(item.realm, item.def ?? "")] = World.world.getCurWorldTime();
        int index = Initiable.FindIndex(def => def.id == item.def);
        if (!LastDone.TryGetValue(item.realm, out var done))
        {
            done = (new double[Math.Max(1, Initiable.Count)], new double[Enum.GetValues(typeof(DecisionKind)).Length]);
            for (int i = 0; i < done.byDef.Length; i++) done.byDef[i] = -1d;
            for (int i = 0; i < done.byKind.Length; i++) done.byKind[i] = -1d;
            LastDone[item.realm] = done;
        }
        double now = World.world.getCurWorldTime();
        if (index >= 0 && index < done.byDef.Length) done.byDef[index] = now;
        done.byKind[(int)DecisionScale.KindOf(item.def)] = now;
    }

    // 这一国上回办成这一项是哪天；没办成过的(或读档之后没记着的)小于 0
    public static double DoneAt(Kingdom realm, string def) => realm != null && DoneDefs.TryGetValue((realm.id, def ?? ""), out double at) ? at : -1d;

    // 花费：先出个人钱袋；君主、城主办的是公事，个人不够的由国库(可支配的部分)出
    private static bool Public(PersonView person) => RolesOf(person, PublicRoles) != SchemeRole.None;

    private static bool CanPay(PersonView person, int cost) =>
        cost <= 0 || person.Money >= cost || Public(person) && StateSettlementSystem.DiscretionaryFunds(RealmOf(person)) >= cost;

    private static void Pay(PersonView person, int cost)
    {
        if (cost <= 0) return;
        if (person.Money >= cost) person.AddMoney(-cost);
        else if (Public(person)) TreasurySystem.TrySpend(RealmOf(person), cost, TreasuryCategory.Administration);
    }

    // 在办的决议(天平页看)：发起时属于这个国的
    public static IEnumerable<DecisionCase> CasesOf(Kingdom realm) => Schemes.In(realm);

    public static float PaceOf(DecisionCase item)
    {
        PersonView person = Schemes.Initiator(item);
        return person.Alive ? Pace(person) : PaceBase;
    }

    public static int LapseMonthsOf(DecisionCase item)
    {
        PersonView person = Schemes.Initiator(item);
        return person.Alive ? LapseMonths(item, person) : LapseMinMonths;
    }

    // ───────── 亲自发起(手机席位) ─────────
    public sealed class Advice
    {
        public string id;
        public float ratio;
        public List<ScaleWeight> weights;
        public int cost;
        // null = 办得成；否则是缘由的文字键(decision_outcome_unfit、decision_outcome_cost)
        public string blocked;
        // 要点一座城的大政(迁都、设陪京……，见 RulerDecrees)：每座可选的城各列一条
        public long target = -1L;
        public string targetName;
        // 点的是人(夺位、立储，见 SchemeDef.People)，target 是人物编号
        public bool person;
    }

    // 亲自发起时点的那座城：决议立项时取(见 RulerDecrees)；天平自己过秤发起的没有
    public static City PendingTarget { get; private set; }

    // 这个人此刻能议的事：门槛过了的都过秤(读数从高到低)，前 maxChecks 项(通常就是全部)在主线程验条件与用度
    public static List<Advice> AdviseFor(Actor actor, int maxChecks = 64) => AdviseFor(PersonView.Of(actor), maxChecks);

    public static List<Advice> AdviseFor(PersonView person, int maxChecks = 64)
    {
        var list = new List<Advice>();
        Kingdom realm = RealmOf(person);
        if (!person.Alive || realm == null || !Adopt()) return list;
        if (Initiable.Count == 0) return list;
        if (_defInfosStale || DefInfos.Count != Initiable.Count) BuildDefInfos();
        RefreshLaws();
        double now = World.world.getCurWorldTime();
        Actor body = person.Body;
        SchemeRole roles = RolesOf(person, _askRoles);
        DecisionScale.Snapshot snapshot = Take(person, roles, realm, now, WorldPace.MonthSeconds, new Dictionary<long, DecisionScale.Snapshot>(), BusyByRealm());
        foreach (DecisionScale.Option option in DecisionScale.Weigh(snapshot, DefInfos, all: true))
        {
            PlotAsset def = Initiable[option.def];
            var advice = new Advice { id = def.id, ratio = option.ratio, weights = option.weights, cost = def.money_cost };
            bool major = RulerDecrees.IsManual(def.id);
            SchemeDef scheme = SchemeOf(def);
            SchemeContext ctx = null;
            if (list.Count >= maxChecks) advice.blocked = "decision_outcome_skipped";
            else if (!Fits(person, def, out ctx))
                advice.blocked = major ? RulerDecrees.WhyNot(def.id, person) : "decision_outcome_unfit";
            else if (!CanPay(person, def.money_cost)) advice.blocked = "decision_outcome_cost";
            // 大政要天平压得过去才办得成(别的决议亲自发起不看读数)
            else if (major && option.ratio < DecisionScale.Threshold) advice.blocked = "decision_outcome_scale";
            if (major && advice.blocked == null && RulerDecrees.HasTargets(def.id))
            {
                foreach (City city in RulerDecrees.Candidates(def.id, person))
                    list.Add(new Advice
                    {
                        id = def.id, ratio = option.ratio, weights = option.weights, cost = def.money_cost,
                        target = city.data.id, targetName = city.GetCityName()
                    });
                continue;
            }
            if (advice.blocked == null && scheme?.People != null)
            {
                foreach (PersonView candidate in PeopleOf(scheme, ctx))
                    list.Add(new Advice
                    {
                        id = def.id, ratio = option.ratio, weights = option.weights, cost = def.money_cost, person = true, target = candidate.Id,
                        targetName = candidate.Name + (scheme.PersonNote == null ? "" : " " + scheme.PersonNote(ctx, candidate))
                    });
                continue;
            }
            list.Add(advice);
        }
        return list;
    }

    private static List<PersonView> PeopleOf(SchemeDef scheme, SchemeContext ctx)
    {
        try
        {
            return scheme.People(ctx).Where(person => person.Alive).ToList();
        }
        catch (Exception exception)
        {
            NoteFailure(ctx?.Id, "People", exception);
            return new List<PersonView>();
        }
    }

    // 这件事能对哪几国办(亲自发起时从里头点)；对象由定义自己挑的返回空名单
    public static List<Kingdom> AimsOf(PersonView person, string id)
    {
        PlotAsset def = Def(id);
        SchemeDef scheme = SchemeOf(def);
        if (scheme?.Aims == null || !person.Alive || Isolated(person)) return new List<Kingdom>();
        try
        {
            SchemeContext ctx = NewContext(person, def, scheme, PrimaryRole(person, AllowedRoles(def)), null, true);
            return scheme.Aims(ctx).Where(kingdom => kingdom?.data != null && !kingdom.isRekt()).Distinct().ToList();
        }
        catch (Exception exception)
        {
            NoteFailure(id, "Aims", exception);
            return new List<Kingdom>();
        }
    }

    // 亲自发起：到了办的时候再验一遍条件与用度，过了就立项付钱；成了返回 null，否则返回缘由的文字键
    // target：要点一座城的大政(见 RulerDecrees)点的那座城；能点对象国的(见 AimsOf)点的那一国；要点人的点的那人(人物编号)
    public static string Launch(Actor actor, string id, long target = -1L) => Launch(PersonView.Of(actor), id, target);

    // 按人发起(君主改纯数据后亲自发起决议的君主多半没有实体，不用为点一下落成，见 KingdomRulers)
    public static string Launch(PersonView person, string id, long target = -1L)
    {
        PlotAsset def = Def(id);
        if (def == null || !Initiable.Contains(def) || !person.Alive || RealmOf(person) == null) return "decision_outcome_unfit";
        if (Schemes.Busy(person)) return "decision_fail_busy";
        bool major = RulerDecrees.IsManual(id);
        Kingdom aim = !major && target >= 0L && SchemeOf(def)?.Aims != null ? World.world.kingdoms.get(target) : null;
        if (!Fits(person, def, out SchemeContext ctx, aim)) return major ? RulerDecrees.WhyNot(id, person) : "decision_outcome_unfit";
        // 点的那国已经不合适了(定义改挑了别国)：不替人换对象
        if (aim != null && ctx.TargetKingdom != null && ctx.TargetKingdom != aim) return "decision_outcome_aim";
        if (SchemeOf(def)?.People != null)
        {
            ctx.TargetPerson = PeopleOf(SchemeOf(def), ctx).FirstOrDefault(candidate => candidate.Id == target);
            if (!ctx.TargetPerson.Alive) return "decision_outcome_person";
        }
        if (!CanPay(person, def.money_cost)) return "decision_outcome_cost";
        List<Advice> scale = null;
        City city = null;
        if (major)
        {
            // 大政要天平压得过去；要点城的，点的城得在眼下可选的里头
            scale = AdviseFor(person, 0);
            Advice weighed = scale.FirstOrDefault(advice => advice.id == id);
            if (weighed == null) return "decision_outcome_unfit";
            if (weighed.ratio < DecisionScale.Threshold) return "decision_outcome_scale";
            if (RulerDecrees.HasTargets(id))
            {
                city = RulerDecrees.Candidates(id, person).FirstOrDefault(candidate => candidate.data.id == target);
                if (city == null) return "decision_outcome_target";
            }
        }
        DecisionCase item;
        PendingTarget = city;
        try
        {
            if (ctx != null && city != null) ctx.TargetCity = city;
            item = Open(person, def, ctx, true);
        }
        finally
        {
            PendingTarget = null;
        }
        if (item == null) return "decision_outcome_unfit";
        Pay(person, def.money_cost);
        item.personal = true;
        scale ??= AdviseFor(person, 0);
        Advice mine = scale.FirstOrDefault(advice => advice.id == id);
        if (mine != null)
        {
            item.ratio = mine.ratio;
            item.weights = mine.weights;
        }
        return null;
    }

    // ───────── 存档 ─────────
    public static List<DecisionCase> Save()
    {
        SyncFresh();
        var list = new List<DecisionCase>(Cases.Values);
        // 读档后还没接上的(存档前没跑到 Tick)：原样存回
        list.AddRange(Pending);
        return list;
    }

    // 读档后、头一回 Tick 之前就有人来查(派系 AI 看诉求还在不在办、并回人口看保护、点名发起看在不在忙)：
    // 世界读完了就先接上存档里在办的，免得当作没有
    internal static void EnsureRestored()
    {
        if (Pending.Count == 0 || World.world?.plots == null || !Config.game_loaded || SmoothLoader.isLoading() || !Adopt()) return;
        Restore();
    }

    public static void Load(List<DecisionCase> saved)
    {
        ResetWorldState();
        if (saved == null) return;
        foreach (DecisionCase item in saved)
        {
            if (item?.def == null) continue;
            Pending.Add(item);
            // 编号从存档里最大的往后发(读档后、接上之前别处新立的不撞号)
            if (item.id >= _nextId) _nextId = item.id + 1;
        }
    }

    // 旧档里还在办的模组决议(以前由原版推进，没有记录)：按牌子上的进度接过来
    private static void AdoptOrphans()
    {
        // 发起人已另有谋划的那几块牌子(旧档迁移留下的幽灵)：遍历完再摘(独立核心摘牌子会改谋划名册)
        List<Plot> ghosts = null;
        foreach (Plot plot in World.world.plots)
        {
            if (plot?.data == null || !plot.isActive() || ByPlot.ContainsKey(plot.data.id) || !Manages(plot.getAsset())) continue;
            Actor author = plot.getAuthor();
            if (author?.data == null || !author.isAlive() || author.plot != plot) continue;
            PersonView person = PersonView.Of(author);
            if (!person.Alive) continue;
            if (ByInitiator.ContainsKey(person.Id))
            {
                (ghosts ??= new List<Plot>()).Add(plot);
                continue;
            }
            PlotAsset def = plot.getAsset();
            double now = World.world.getCurWorldTime();
            var item = new DecisionCase
            {
                id = _nextId++, plot = plot.data.id, def = def.id, initiator = person.Id, role = PrimaryRole(person, AllowedRoles(def)),
                realm = author.kingdom?.data != null ? author.kingdom.data.id : -1L, home = author.city?.data != null ? author.city.data.id : -1L,
                started = now, next = now + Randy.randomFloat(0f, WorldPace.MonthSeconds), forced = plot.data.forced,
                effort = Math.Max(MinEffort, def.progress_needed), progress = Math.Max(0f, plot.data.progress_current)
            };
            Pull(item, plot);
            Track(item);
        }
        if (ghosts == null) return;
        foreach (Plot ghost in ghosts)
        {
            Actor author = ghost.getAuthor();
            if (ghost.isActive()) ghost.finishPlot(PlotState.Cancelled, null);
            if (author?.plot == ghost) author.leavePlot();
        }
    }

    // 读档后接上：旧档的记录补编号、补发起人身份与国城；发起人有实体的接上原版牌子(游戏里随原版存档)，没了的照记下的目标重新挂；
    // 没实体的接着办(不挂牌子)
    private static void Restore()
    {
        // 先拿出来再接(接的过程中有人来查也不会重入，见 EnsureRestored)
        var saved = new List<DecisionCase>(Pending);
        Pending.Clear();
        int kept = 0, rebuilt = 0, gone = 0, busy = 0, migrated = 0;
        double now = World.world.getCurWorldTime();
        var order = new List<(DecisionCase item, PersonView person, Plot plot, bool linked)>();
        foreach (DecisionCase item in saved)
        {
            PlotAsset def = Def(item.def);
            PersonView person = Schemes.Initiator(item);
            if (def == null || SchemeOf(def) == null || !person.Alive)
            {
                gone++;
                continue;
            }
            if (item.id < 0) item.id = _nextId++;
            bool legacy = item.realm < 0;
            if (legacy)
            {
                // 旧档(12-02 前)：发起人身份与国城按眼下补
                migrated++;
                item.realm = RealmOf(person)?.data?.id ?? -1L;
                item.home = person.City?.data != null ? person.City.data.id : -1L;
                item.role = PrimaryRole(person, AllowedRoles(def));
            }
            Actor body = person.Body;
            Plot plot = item.plot >= 0 ? World.world.plots.get(item.plot) : null;
            bool linked = plot?.data != null && plot.isActive() && plot.getAsset() == def && body != null && body.plot == plot;
            if (!linked)
            {
                item.plot = -1;
                plot = null;
            }
            // 旧档没记名字(empire_plots 这类按名字认是哪件诉求)：从接上的牌子上抄目标、名字(旧档存的目标本就是存档时从牌子上抄的)
            else if (legacy) Pull(item, plot);
            order.Add((item, person, plot, linked));
        }
        // 同一发起人两件时(先旧后新)以身上牌子接得上的那件为准：先接它们，失效的那件后到、并进去或作罢
        foreach ((DecisionCase item, PersonView person, Plot plot, bool linked) in order.Where(entry => entry.linked).Concat(order.Where(entry => !entry.linked)))
        {
            // 诉求挂在皇帝名下的(empire_plots)没接上牌子、旧档又没记名字：照眼下在办的诉求补(派系 AI 按名字认，见 EmpireCraftKingdomBehCheckTemporaryFaction)
            if (string.IsNullOrEmpty(item.label) && item.def == "empire_plots")
                item.label = RealmOf(person)?.GetEmpire()?.RunningTemporaryFaction?.type.ToString();
            Actor body = person.Body;
            if (ByInitiator.TryGetValue(person.Id, out DecisionCase live))
            {
                // 读档后、接上之前别处已重新发起同一项(如征粮的月结)：并进那一件，进度取大的
                if (live.def == item.def)
                {
                    live.progress = Math.Max(live.progress, Math.Min(item.progress, live.effort));
                    live.started = Math.Min(live.started, item.started);
                    kept++;
                }
                else busy++;
                continue;
            }
            if (item.next < now || item.next > now + WorldPace.MonthSeconds) item.next = now + Randy.randomFloat(0f, WorldPace.MonthSeconds);
            Track(item);
            if (linked)
            {
                Show(item, plot, now);
                kept++;
                continue;
            }
            if (body != null)
            {
                Plot hung;
                _restoring = true;
                try
                {
                    hung = Hang(item, person);
                }
                finally
                {
                    _restoring = false;
                }
                // 身上挂着原版自己的谋划、挂不上牌子的照样办(牌子只为显示)
                if (hung != null) rebuilt++;
                Show(item, hung, now);
            }
            kept++;
        }
        LogService.LogInfo($"[EmpireCraft][决议] 读档接上在办的决议 {kept}/{saved.Count} 件(其中重挂牌子 {rebuilt} 件、旧档补记 {migrated} 件；发起人不在 {gone}、另有谋划在办 {busy})");
    }

    public static string Summary() =>
        $"决议：在办 {Cases.Count}，发起 {Started}、办成 {Finished}、作罢 {Lapsed}、失主 {Dropped}" +
        (FinishedBy.Count == 0 ? "" : "(办成的：" + string.Join(NeoModLoader.General.LM.Get("list_separator"), FinishedBy.OrderByDescending(pair => pair.Value).Take(12).Select(pair => pair.Key + "×" + pair.Value)) + ")");
}
