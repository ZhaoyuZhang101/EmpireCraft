using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GameLibrary;
using EmpireCraft.Scripts.GamePatches;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.GeneralSystems.EmpireLaw;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.UI.Components;
using NeoModLoader.General;
using NeoModLoader.services;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EmpireCraft.Scripts.Terminal;

// 终端模式(用户 2026-11-11，群里的主意)：离开电脑后用手机网页接着管一国。电脑前是神，终端上只是那一位君主——
// "手机终端模拟的是现实统治者的这个身份"：看得到的只有他拿得到的消息(见 TerminalIntel)。
//   · 设置里开终端模式(默认关)，游戏里开一个端口(TerminalServer)，手机填六位配对码连上；
//   · 一部手机一个席位(Seat)，可以好几个人各连各的："我可以选择一个君主，另一个也可以选一个""最后大家都用终端这一台服务器"。
//     各席位各领一位君主(同一位不能两人领)，奏报、地图、国势各算各的，互相看不到；
//   · 领的是君主本人(帝国的皇帝、普通的国王、帝国里的成员国君主都行)：他驾崩、失位、亡国，席位不撤，手机上再挑一位在世的；
//   · 有席位领着君主、手机也还连着的时候世界走得慢(设置里的终端流速，默认一成；"终端模式下地图的事件流速会变慢")，消息也就细；
//     手机都断了(ClientSeconds 秒没来取过)世界照常速走，再连上又放慢——以前只看领没领君主，手机一断线世界就一直拖着一成的流速
//     (用户 2026-11-12 "我更新终端后变卡了""游戏整体变卡了"，选"断线就恢复全速")；
//   · 这一期只读：奏报、地图、国势。下命令(外交、批奏、立储、改元之类，只下简单的令、剩下让下面的人去办)是下一期。
// 线程：游戏对象只在主线程碰。Tick 每秒把各席位的状态拼成字符串放着，网络线程只读这些字符串、往 Commands 里放要办的事。
// 手机版游戏上不启用(终端就是给电脑上的游戏配的)
public static partial class TerminalHost
{
    public static bool Enabled;
    // 终端这一头的版本：手机网页每次打开都读磁盘上最新的文件，游戏里跑的却是启动时编译的那一份。
    // 网页要的版本比这个高，就提示重启游戏(用户 2026-11-11 进游戏后："很多政令我点了都没有回应"——新按钮发给了旧服务)。
    // 加了网页用得着的新命令、新字段就加一
    public const int Version = 44;
    public static int Port = 8765;
    // 有席位领着君主时世界流速的百分比
    public static int SpeedPercent = 10;

    private const float StateSeconds = 2f, SightSeconds = 15f, IdleSightSeconds = 60f, ClientSeconds = 30f, RetrySeconds = 30f;
    private const int MaxReports = 200, MaxPending = 500, MaxCities = 40, MaxRulers = 120;
    // 眼界的远近按地块(TileZone，8×8 格)算：隔着水、无主地至多 BorderGap 块算接壤，看得见的地往外 FogRadius 块以内的山川也看得见
    private const int BorderGap = 2, FogRadius = 3;

    internal sealed class Report
    {
        public long Id;
        public string Text, Kind;
        public double At;
        public int DueMonth, Late;
        public bool Own;
        // 这道奏报说的是哪座城(岁入见少的那座，手机上点它可以遣官彻查，见 TerminalHost.Audit)
        public long City;
    }

    // 一部配过对的手机
    public sealed class Seat
    {
        public string Token, Name;
        public long RulerId = -1;
        // 所领之君按人认(2026-12-02 君主改纯数据，见 KingdomRulers)：纯净地图下君主多是没有实体的纯数据人(国官职的任上者)，
        // 席位跟的是这个人——Who 是每轮 Resolve 取的人物视图，Held 是"眼下领着一位在位的君主"(以前的 Ruler != null)，
        // Body 是他眼下的实体(纯数据君主为空；真要本人出面的谕令那一刻才落成，见 Summon)。
        // 落成、并回会换单位编号(见 PersonExtras.Inherit)：RulerKin 记他的族谱编号，编号对不上了照它找回来
        public PersonView Who
        {
            get
            {
                // 上一轮取的实体这会儿已并回人口(纯数据君主办完事就并回)：当场重取，不拿着没了的实体读写。
                // 只在主线程重取(网络线程拼席位名时也会读这里，重取要读世界、改席位)；别的线程照上一轮的，主线程下一轮自会理
                if (_who.Body != null && FrameStamp.OnMainThread && !PersonRef.Alive(_who.Body) && RulerId >= 0 && WorldReady())
                    _who = SeatPerson(this);
                return _who;
            }
            set => _who = value;
        }
        private PersonView _who;
        internal long RulerKin = -1;
        public bool Held => Who.Exists;
        public Actor Body => Who.Body;
        public Kingdom Realm;
        internal string VacantReason = "none", FormerRuler = "", FormerRealm = "";
        // 流官(见 Resolve)：上一任是不是朝廷派的(不是世袭)，离任后等改派从哪个月起等
        internal bool Appointed;
        internal int AwaitSince = int.MinValue;
        internal double Corruption;
        internal TerminalIntel.Sight Sight;
        // 上回算的眼界：已知之国
        internal readonly HashSet<long> Known = new();
        internal readonly List<string> KnownNames = new();
        internal readonly List<Report> Reports = new(), Pending = new();
        internal int Lost, LedgerYear = int.MinValue;
        // 衣冠(见 TerminalHost.Wardrobe)：买来的("哪一样:名字")、眼下穿着的(哪一样 → 名字)
        internal readonly HashSet<string> Wardrobe = new();
        internal readonly Dictionary<string, string> Wear = new();
        // 考课与弹章(见 TerminalHost.Review)：近三年的弹章、上回是哪一季看的、各官头一回见到是哪个月、
        // 各城上缴与积弊的两年之数(上年、前年)、查过的记号
        internal readonly List<Charge> Charges = new();
        internal int ChargeQuarter = int.MinValue;
        internal readonly Dictionary<long, int> Tenure = new();
        internal readonly Dictionary<long, (long last, long prev)> RemitYears = new();
        internal readonly Dictionary<long, (double last, double prev)> CorrYears = new();
        internal readonly Dictionary<long, (int at, string kind)> Marks = new();
        // 查账(见 TerminalHost.Books)：封存着的账册、哪个月起才能再查；哪些城的账眼下照实报(查账问责过、彻查查实过，记的是哪个月)
        internal BookCase Books;
        // 朝会(见 TerminalHost.Session)
        internal CourtSession Session;
        // 事件抉择(见 TerminalHost.Events)
        internal RulerEvent Event;
        internal int EventNext = int.MinValue;
        internal readonly List<string> EventLog = new();
        // 来使与外交各屏(见 TerminalHost.Envoys、TerminalHost.Diplomacy)：上回按月算的是哪个月、最近一句回话
        internal int EnvoyMonth = int.MinValue, DipNoteId;
        internal string DipNote;
        internal bool DipNoteOk;
        // 制度与科技(见 TerminalHost.Reform)：这个月跑过没有、变法走到哪(有变动才报)、角标数
        internal int ReformMonth = int.MinValue, ReformCount;
        internal string ReformStamp;
        // 宗教(见 TerminalHost.Faith)：这个月跑过没有、角标数、圣战报过没有
        internal int FaithMonth = int.MinValue, FaithCount;
        internal bool FaithAsked;
        // 志向与青史(见 TerminalHost.Ambition)：在记的是哪位君主(族谱编号)
        internal long AmbKin = -1;
        // 扮演皇子(见 TerminalHost.Prince)：做的是哪位皇子(族谱编号)，上回发月入是哪个月
        internal long PrinceKin = -1;
        // 扮演世家子弟(见 TerminalHost.Gentry)
        internal long GentryKin = -1;
        // 扮演边将(见 TerminalHost.General)
        internal long GeneralKin = -1;
        // 扮演帝国治下的官员(见 TerminalHost.Official)
        internal long OfficialKin = -1;
        internal int OfficialMonth = int.MinValue;
        // 身份玩法(见 TerminalHost.Life)：后宫、城主、闲居之人用 LifeKin(族谱编号)；上一轮坐的是谁、是哪种席位(身后传给子嗣用)、
        // 等新君从哪个月等起；身后那一屏功过；绝嗣后先列的同族；选人页的后宫、城主名单
        internal long LifeKin = -1, LifeSeen = -1;
        internal string LifeSeenSeat = "";
        internal int LifeWait = int.MinValue;
        internal JObject Elegy;
        internal readonly List<long> LifeKindred = new();
        internal JArray LifeRoster;
        internal float NextLifeRoster;
        internal int GeneralMonth = int.MinValue;
        internal int GentryMonth = int.MinValue;
        internal int PrinceMonth = int.MinValue;
        internal int BooksNext;
        internal readonly Dictionary<long, int> TrueBooks = new();
        // 半年财报(见 TerminalHost.Fiscal)：最近几份(新的在前)、上回是哪半年出的
        internal readonly List<JObject> Fiscals = new();
        internal int FiscalHalf = int.MinValue;
        // 上年各城的岁入(每年岁计时记一回，见 TaxWatch)
        internal readonly Dictionary<long, long> CityIncome = new();
        internal long LedgerTreasury, LedgerPeople, LedgerArmy;
        // 国势总览的国力排名(见 TerminalHost.Overview)：扫全图，几秒算一回
        internal JObject OverviewRank;
        internal float NextOverviewRank;
        internal volatile string StateJson, MapJson;
        // 图上看得见的城(手机拉近要精细图只给这些，见 TerminalHost.CityDetail)
        internal volatile HashSet<long> DetailCities;
        // 第二期(见 TerminalHost.Decrees.cs)：下了还没办结的命令、待批的案子、等着批红的奏议
        internal readonly List<Order> Orders = new();
        internal readonly List<Case> Cases = new();
        internal readonly Dictionary<long, int> Judged = new();
        internal string HoldMark;
        internal bool Abdicated;
        // 委首辅代批(奏议、案子都不等手机)、这件奏议上用过的筹码
        internal bool Delegated;
        // 受理过几道命令(下了令、当场办了、回了话都算；一道命令进来这个数没动就是没受理)
        internal int Acks;
        internal int DelegateMonth;
        internal readonly HashSet<string> Chips = new();
        // 暗探(见 TerminalHost.Intrigue.cs)：派出去的、拿获别人的、各国已探到的几项、彻查到哪个月；传闻之国也派得了暗探
        // 别的席位递来、等着裁的外交提议(见 TerminalHost.Scale.cs)
        internal readonly List<Offer> Offers = new();
        // 君主在外(见 TerminalHost.Journey.cs)：campaign 亲征、tour 私访；私访看过的城(哪个月看的)；朝廷还不该知道的叛军
        internal string Away;
        internal long AwayCity;
        internal int AwayUntil, AwayRolled;
        internal readonly Dictionary<long, int> Toured = new();
        internal readonly HashSet<long> Hidden = new();
        internal readonly List<string> HiddenNames = new();
        internal readonly List<Spy> Spies = new();
        internal readonly List<CaughtSpy> Caught = new();
        internal readonly Dictionary<long, Dictionary<string, string>> Dossiers = new();
        internal readonly HashSet<long> Rumoured = new();
        internal int SweepUntil;
        internal float HoldSince, NextDecrees;
        internal JObject DecreesCache;
        // 可议之事(见 TerminalHost.DecisionScale)：每 DecreeSeconds 秒重算一回
        internal JArray DecisionOptions;
        internal float NextDecisionOptions;
        internal long LastClientTicks;
        // 附身(见 TerminalHost.Possess)：这是哪位管理员的附身席位(管理员令牌；普通席位为空)；
        // 管理员自己那一份(AdminByToken 里的)记着他附身席位的令牌
        internal string Possessor, PossessToken;
        internal float NextState, NextSight;
        // 开盘模式(见 TerminalHost.Open)：领着哪一国、战功、等着答的事
        internal readonly OpenSeat Open = new();
        // 主位认不出时把各国扫一遍认新任：上回为谁扫的、下回几时再扫(见 RulingRealm(Seat, PersonView))
        internal long SweptFor = -1L;
        internal float NextRealmSweep;
        // 上回备总图时战线动到第几回(FrontSystem.TerritoryStamp)
        internal int FrontSeen;
        // 舆图(见 TerminalHost.Field.cs)：上回备的总图(格、各国在图上的编号与几等)、手机要的细节那一片、
        // 上回报来的军情(哪个月的)、还在路上的手令
        internal byte[] MapCells;
        internal int MapW, MapH, MapTile = 1;
        internal readonly Dictionary<long, int> Slots = new();
        internal int[] SlotTier = new int[0];
        // 图上哪些编号是本朝的行政区、羁縻、封国(帝国之主才有，见 BuildMap)
        internal bool[] SlotProv = new bool[0];
        internal volatile ArmyReport ArmySnapshot;
        internal string ArmyJson => ArmySnapshot?.Body;
        // 探路的人走过、买来的舆图上画着的地方(总图的格，见 TerminalHost.Survey)：不在眼界里也看得见
        internal readonly HashSet<int> Charted = new();
        internal int ChartedW, ChartedH;
        // 总图：上回发的那一份(不带 stamp)、第几版；地貌：眼下该是哪一版(MapTs)、备好的是哪一版、各片、手机来要过没有
        internal string MapBody;
        internal volatile int MapStamp, MapTs, TerrainTs;
        internal volatile string[] TerrainParts;
        // 上回发给这部手机的地貌(抹过迷雾的)是哪一版；手机报上来它手上是哪一版；备好的这几片是补在哪一版上的(0 = 整份)
        internal byte[] TerrainBase;
        internal int TerrainBaseTs;
        internal volatile int TerrainHave, TerrainFrom;
        internal volatile bool TerrainWant;
        internal JArray ArmySeen;
        internal string ArmySeenText;
        internal int ArmyMonth, ArmyStamp;
        internal float NextArmy;
        internal bool ArmyDirty;
        internal readonly List<Writ> Writs = new();
        // 给哪些行政区的军下过手令(席位腾空时一并撤掉)
        internal readonly HashSet<long> HostOrdered = new();

        public bool Watched => DateTime.UtcNow.Ticks - Interlocked.Read(ref LastClientTicks) < TimeSpan.FromSeconds(ClientSeconds).Ticks;

        internal void ClearIntel()
        {
            Reports.Clear();
            Pending.Clear();
            Known.Clear();
            KnownNames.Clear();
            Lost = 0;
            Orders.Clear();
            Chips.Clear();
            Spies.Clear();
            Offers.Clear();
            Away = null;
            Toured.Clear();
            Hidden.Clear();
            HiddenNames.Clear();
            Caught.Clear();
            Dossiers.Clear();
            Rumoured.Clear();
            SweepUntil = 0;
            Delegated = false;
            Cases.Clear();
            Judged.Clear();
            HoldMark = null;
            DecreesCache = null;
            NextDecrees = 0f;
            LedgerYear = int.MinValue;
            CityIncome.Clear();
            Fiscals.Clear();
            Books = null;
            Session = null;
            BooksNext = 0;
            Wardrobe.Clear();
            Wear.Clear();
            WornChanged();
            Charges.Clear();
            ChargeQuarter = int.MinValue;
            Tenure.Clear();
            RemitYears.Clear();
            CorrYears.Clear();
            Marks.Clear();
            TrueBooks.Clear();
            FiscalHalf = int.MinValue;
            NextSight = NextState = 0f;
            MapJson = null;
            MapCells = null;
            Slots.Clear();
            ArmySnapshot = null;
            MapBody = null;
            Charted.Clear();
            TerrainParts = null;
            TerrainBase = null;
            TerrainWant = false;
            ArmySeen = null;
            ArmyDirty = false;
            Writs.Clear();
        }

        internal void Vacate(string reason)
        {
            // 君主不在位了：点名调过的军交还朝廷自己调度(见 CorpsDirectOrders)
            if (Realm != null) CorpsDirectOrders.ClearKingdom(Realm);
            foreach (long hostId in Writs.Where(writ => writ.Kingdom != 0).Select(writ => writ.Kingdom).Distinct().ToList())
                CorpsDirectOrders.ClearKingdom(World.world?.kingdoms?.get(hostId));
            foreach (long hostId in HostOrdered) CorpsDirectOrders.ClearKingdom(World.world?.kingdoms?.get(hostId));
            HostOrdered.Clear();
            RulerId = -1;
            RulerKin = -1;
            Who = default;
            Realm = null;
            VacantReason = reason;
            Event = null;
            ClearIntel();
        }
    }

    private static TerminalServer _server;
    // 局域网里的固定名字(empirecraft.local)，见 TerminalMdns
    private static TerminalMdns _mdns;
    private static readonly TerminalPairing Pairing = new();
    private static readonly ConcurrentDictionary<string, Seat> SeatByToken = new();
    private static readonly ConcurrentQueue<Action> Commands = new();
    private static string _pagePath;
    private static byte[] _page;
    private static DateTime _pageStamp;
    private static float _nextTick, _retryAt;
    private static long _seq;
    private static int _clockWorld;
    private static volatile bool _anyRuler;
    // 领着君主的席位里有没有手机还连着的(定世界放不放慢，见 SpeedFactor)
    private static volatile bool _anyWatching;

    public static bool Running => _server?.Running == true;
    public static bool Lan => _server?.Lan == true;
    public static string Error => _server?.Error;
    public static string Code => Pairing.Code;
    // 不随电脑的地址变的那个地址；FixedReady 为真是正在局域网里应答这个名字
    public static string FixedAddress => TerminalMdns.FullName + ":" + Port;
    public static bool FixedReady => _mdns?.Running == true && _mdns.Listening > 0;

    // 世界流速的倍数(见 TerminalPatch)：有席位领着君主、手机还连着时放慢；手机都断线了照常速走。
    // 独立核心上还能加快到 MaxSpeedPercent(用户 2026-11-16 "即便流速是100也好慢""最少是能到1000")：快过常速的不论手机连没连着都照快的走；
    // 游戏里不加快(原版的小人、动画按一帧一步走，一帧跨太长会乱)，封顶 100%
#if EC_SERVER
    // (2026-11-17 用户要"至少 3000 以上"，上限放到 5000；跑不跑得到看主机算力，算不过来照实际流速走并显示出来)
    public const int MaxSpeedPercent = 5000;
#else
    public const int MaxSpeedPercent = 100;
#endif
    public static float SpeedFactor
    {
        get
        {
            int percent = Mathf.Clamp(SpeedPercent, 1, MaxSpeedPercent);
            if (!Enabled || percent == 100) return 1f;
            return percent > 100 || _anyWatching ? percent / 100f : 1f;
        }
    }
    // 世界眼下是不是按终端流速走着(终端窗口显示用)
    public static bool Slowed => Enabled && _anyWatching;
    // 实际流速(百分比，同 SpeedPercent 一个口径)：独立核心每两秒报一回(见 .server/Program.cs 的 Pace)。
    // 算不过来时世界照算得过来的速度走，这个数就比设定的低，管理页、顶栏上标出来；负数是没在报(游戏里、世界没在走)
    public static volatile int ActualSpeedPercent = -1;
    // 算不过来时的实际流速(比眼下该走的流速低一成以上才算)；跟得上、没在报时为负
    public static int LaggingSpeedPercent
    {
        get
        {
            int actual = ActualSpeedPercent;
            return actual >= 0 && actual < SpeedFactor * 90f ? actual : -1;
        }
    }
    // 终端模式开着、世界在跑：山川水陆不许改(用户 2026-11-12 "服务端终端模式开启后禁止地形的变更")。
    // 手机上的山川是整份取下来的，各位君主也是照着这张图调兵的；见 TerminalPatch.BeforeTerraform
    public static bool TerrainLocked => Enabled && WorldReady();

    // 开局、读档的进度(独立服务器接上，见 .server/Program.cs)：剧本名、百分比、已用秒数；手机等待页画进度条。游戏里不接，为空
    public static Func<JObject> LoadingProgress;

    private static string WaitingJson(bool admin)
    {
        var body = new JObject { ["loaded"] = false };
        if (admin) body["admin"] = true;
        try
        {
            JObject loading = LoadingProgress?.Invoke();
            if (loading != null) body["loading"] = loading;
        }
        catch (Exception)
        {
            // 进度取不到就不带
        }
        return body.ToString(Newtonsoft.Json.Formatting.None);
    }

    public static void NewCode() => Pairing.NewCodeNow();

    // 设置刚改(开关、端口)：下一帧就重开，不等重试的间隔
    public static void Kick() => _retryAt = 0f;

    // 窗口要显示地址和二维码：这就把端口开起来(刚打开开关的那一下，还没轮到 Tick)
    public static void EnsureNow()
    {
        if (!Enabled || Application.isMobilePlatform || ModClass._declare == null || CoreHost.OwnsPort) return;
        if (_server != null && _server.Running && _server.Port == Port) return;
        _retryAt = 0f;
        EnsureServer(Time.realtimeSinceStartup);
    }

    // 手机该连的那个地址：本机往外走的那块网卡的地址(只查路由，不发包)；查不到就用列表里头一个
    private static string _primary;
    private static float _primaryAt = -100f;

    public static string PrimaryAddress()
    {
        if (!Lan) return "127.0.0.1:" + Port;
        float now = Time.realtimeSinceStartup;
        if (_primary != null && now - _primaryAt < 10f) return _primary + ":" + Port;
        string found = null;
        try
        {
            using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            socket.Connect("8.8.8.8", 53);
            if (socket.LocalEndPoint is IPEndPoint local && !IPAddress.IsLoopback(local.Address)) found = local.Address.ToString();
        }
        catch
        {
            // 没有往外的路：用下面的
        }
        if (found == null)
        {
            string first = Addresses().FirstOrDefault();
            found = first == null ? "127.0.0.1" : first.Substring(0, first.LastIndexOf(':'));
        }
        _primary = found;
        _primaryAt = now;
        return found + ":" + Port;
    }

    // 扫码用的整条地址(带配对码，扫了直接进)
    // 接着联机大厅时用大厅里本机的房间地址(用户 2026-11-11 "二维码能扫描后直接进大厅的房间""不需要手动输入配对码")：
    // 手机在哪个网络都扫得进来，地址里带着配对码，网页打开就自己配上；没接大厅才用外网地址、局域网地址
    public static string PairUrl() =>
        (LobbyOnline ? RoomUrl : PublicUrl.Length > 0 ? PublicUrl : "http://" + PrimaryAddress()) + "/?c=" + Code;

    // 外网地址(用户 2026-11-11 "那还是考虑第三方的吧")：模组只在本机开端口；不在同一个网络时，由第三方隧道工具(组网、内网穿透)
    // 把这个端口引出去，它给一个固定网址。把网址填在终端窗口里，二维码、手机桌面图标就都用它，手机不用知道电脑的地址
    // 填的是什么就存什么(PublicText)，用的时候再补全(PublicUrl)：只填了组网地址 100.x.x.x 的，补上 http:// 和端口
    // (用户 2026-11-11 填了组网工具给的地址、没带 http://，被整条清掉，二维码还是局域网地址)。端口后来改了也跟着走
    public static string PublicText = "";

    public static string PublicUrl => TerminalIntel.OutsideUrl(PublicText, Port);

    // 填了、但不成个地址(窗口里要说一声，不能悄悄当没填)
    public static bool PublicBad => (PublicText ?? "").Trim().Length > 0 && PublicUrl.Length == 0;

    // 组网工具给本机的地址(100.64.0.0/10 这一段是组网工具专用的)：有的话窗口里给个按钮，一点就拿它作外网地址
    public static string MeshAddress()
    {
        foreach (string address in Addresses())
        {
            string host = address.Substring(0, address.LastIndexOf(':'));
            if (TerminalIntel.IsMesh(host)) return host;
        }
        return null;
    }

    // 窗口上显示的东西变了没有(配对码、席位、谁领着谁、在不在线)：变了窗口自己重画
    private static string _signature;

    private static void NotifyWindows()
    {
        var signature = new global::System.Text.StringBuilder();
        signature.Append(Running ? Code : "-").Append(Lan ? 'L' : 'l').Append(Port).Append(LobbyState).Append(RoomOpen ? 'O' : 'o');
        signature.Append(OpenOn ? 'P' : 'p').Append(SpeedPercent).Append(VoteLine() ?? "").Append(TerminalPairing.Limit).Append(AdminLine());
        foreach (Seat seat in Seats()) signature.Append('|').Append(seat.Token, 0, 4).Append(seat.RulerId).Append('/').Append(seat.Open.Realm).Append(seat.Name).Append(seat.Watched ? '+' : '-');
        string now = signature.ToString();
        if (now == _signature) return;
        bool first = _signature == null;
        _signature = now;
        if (first) return;
        EmpireCraft.Scripts.UI.Windows.TerminalWindow.RefreshIfOpen();
        EmpireCraft.Scripts.UI.Windows.ModSettingsWindow.RefreshTerminalPage();
    }

    // 各席位，按配对先后
    public static List<Seat> Seats()
    {
        var seats = new List<Seat>();
        foreach (KeyValuePair<string, string> paired in Pairing.Seats())
            if (SeatByToken.TryGetValue(paired.Key, out Seat seat)) seats.Add(seat);
        return seats;
    }

    // 这一国真有电报：科技树对它的文化生效、又采纳了电报。科技树没开时 TechnologySystem.RealmHasTech 一律回"有"(别处拿它当
    // "不设限"用)，眼界不能照这个算——用户 2026-11-11 "还有我的迷雾呢""怎么我进了一个存档全世界都是亮的"：
    // 没开科技树的存档里人人都算有电报，地图全亮、各国全知。没开科技树时按没有电报、时代第一档算(只知接壤)
    internal static bool HasTelegraph(Kingdom realm) =>
        realm != null && TechnologySystem.IsActiveFor(TechnologySystem.GetCultureOf(realm)) && TechnologySystem.RealmHasTech(realm, "telegraph");

    // 除名(房主踢人，用户 2026-11-11 "房主可以踢出成员")：这部手机要重新配对才进得来。
    // 配对码当场换掉；接着联机大厅、房间又是公开的，同时改为凭配对码——不然被除名的人从大厅点一下又进来了
    public static void Remove(Seat seat)
    {
        if (seat == null) return;
        if (seat.Open.Realm >= 0) OpenRelease(seat);
        Pairing.Remove(seat.Token);
        SeatByToken.TryRemove(seat.Token, out _);
        DropBallot(seat.Token);
        Pairing.NewCodeNow();
        // 开盘给观众进的，除名一个人不把房间关了
        if (LobbyEnabled && RoomOpen && !OpenOn) EmpireCraft.Scripts.UI.Windows.ModSettingsWindow.SetSwitch("terminal_room_open_toggle", false);
    }

    // 电脑上给席位指定君主(随时能换；actorId < 0 是收回)。同一位君主不能两个席位领
    public static bool Assign(Seat seat, long actorId)
    {
        if (seat == null) return false;
        if (actorId >= 0 && (!WorldReady() || !Free(PersonView.Of(actorId, -1L), seat))) return false;
        // 管理员附身着这位君主：让给来领的席位(见 TerminalHost.Possess)
        if (actorId >= 0 && seat.Possessor == null) YieldPossession(actorId);
        seat.Vacate("none");
        // 开盘时收回、改派：先交还手里那一国(见 TerminalHost.Open 的 OpenTick)
        if (seat.Open.Realm >= 0) OpenRelease(seat);
        seat.PrinceKin = -1;
        seat.GentryKin = -1;
        seat.GeneralKin = -1;
        seat.OfficialKin = -1;
        seat.LifeKin = -1;
        seat.RulerId = actorId;
        if (WorldReady()) Resolve(seat);
        return true;
    }

    // 换世界、读档：各席位所领的君主、奏报都清掉(席位留着)
    public static void ResetWorldState()
    {
        _clockWorld++;
        EventCooldown.Clear();
        foreach (Seat seat in SeatByToken.Values)
        {
            seat.Vacate("none");
            seat.PrinceKin = -1;
            seat.GentryKin = -1;
            seat.GeneralKin = -1;
            seat.OfficialKin = -1;
            seat.LifeKin = seat.LifeSeen = -1;
            seat.LifeWait = int.MinValue;
            seat.Elegy = null;
            seat.LifeKindred.Clear();
            seat.LifeRoster = null;
            seat.AmbKin = -1;
            seat.Event = null;
            seat.EventNext = int.MinValue;
            seat.EventLog.Clear();
            seat.FormerRuler = seat.FormerRealm = "";
            ForgetLegacy(seat);
            seat.StateJson = null;
        }
        RulerPacts.Clear();
        ResetOpen();
        RebellionNoticed.Clear();
        ResetHistory();
        _campaigning = Array.Empty<Kingdom>();
        _anyRuler = _anyWatching = false;
    }

    // 本机在局域网里的地址(给窗口显示)
    public static List<string> Addresses()
    {
        var found = new List<string>();
        try
        {
            foreach (IPAddress address in Dns.GetHostAddresses(Dns.GetHostName()))
                if (address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(address))
                    found.Add(address + ":" + Port);
        }
        catch
        {
            // 查不到就只给本机
        }
        if (found.Count == 0 || !Lan) found.Insert(0, "127.0.0.1:" + Port);
        return found;
    }

    private static bool WorldReady() => World.world != null && global::Config.game_loaded && !SmoothLoader.isLoading();

    // 每帧(ModClass.Update，暂停时也走)
    public static void Tick()
    {
        // 服务器核心接手着这一局(见 CoreHost)：端口归它，本体的服务停下
        if (!Enabled || Application.isMobilePlatform || CoreHost.OwnsPort)
        {
            if (_server != null)
            {
                _server.Stop();
                _server = null;
                _mdns?.Stop();
                _anyRuler = _anyWatching = false;
            }
            StopLobby();
            return;
        }
        float now = Time.realtimeSinceStartup;
        EnsureServer(now);
        // 席位上的君主由玩家亲自发起决议，天平不替他办(用户 2026-11-15 选"不代办，只给群臣建议")
        EmpireCraft.Scripts.GeneralSystems.Decisions.DecisionSystem.SteeredPerson ??= SteeredBySeat;
        // 联机大厅(见 TerminalHost.Lobby)：端口开着才连
        TickLobby(now);
        while (Commands.TryDequeue(out Action command))
        {
            try
            {
                command();
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][终端] 命令没办成: {exception.Message}");
            }
        }
        RunTerrain(now);
        RunAnnals(now);
        RunDiplo();
        if (now < _nextTick) return;
        _nextTick = now + 1f;
        bool ready = WorldReady();
        string waiting = ready ? null : WaitingJson(false);
        bool any = false, watching = false, mapped = false;
        // 开盘模式(见 TerminalHost.Open)
        try
        {
            RunOpen(ready, now);
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][开盘] 看天下出错: {exception}");
        }
        foreach (Seat seat in SeatByToken.Values)
        {
            if (!ready)
            {
                seat.StateJson = waiting;
                seat.MapJson = seat.MapBody = null;
                seat.TerrainParts = null;
                seat.TerrainBase = null;
                // 换了世界：地貌下回重取
                _terrain = null;
                continue;
            }
            try
            {
                if (OpenOn && seat.Possessor == null)
                {
                    OpenTick(seat, now);
                    continue;
                }
                Resolve(seat);
                RunPrince(seat);
                RunGentry(seat);
                RunGeneral(seat);
                RunOfficial(seat);
                RunLife(seat);
                RunAmbition(seat);
                if (seat.Held)
                {
                    any = true;
                    if (seat.Watched) watching = true;
                    seat.Corruption = CorruptionSystem.GetRate(seat.Realm);
                    seat.Sight = TerminalIntel.SightOf(EmpireLawSystem.GetEraTier(seat.Realm), HasTelegraph(seat.Realm));
                    Ledger(seat);
                    RunFiscal(seat);
                    RunBooks(seat);
                    RunReview(seat);
                    Deliver(seat);
                    RunOrders(seat);
                    RunCases(seat);
                    RunSpies(seat);
                    RunOffers(seat);
                    RunJourney(seat);
                    RunSession(seat);
                    RunEvents(seat);
                    RunPalace(seat);
                    RunRites(seat);
                    RunWrits(seat);
                    RunEnvoys(seat);
                    RunReforms(seat);
                    RunFaith(seat);
                }
                bool watched = seat.Watched;
                // 地图取样费些工夫：一秒里至多给一个席位算
                // 没君主的席位也给一张全图：在图上点国选人(用户 2026-11-12 "选人界面可不可以直接在地图选, 不要给列表")
                // 同时在线制下(独立服务器)账号可以很多：离线的席位不算图，回来了再算
                if (!mapped && SightDue(seat, now, watched) && (watched || !TerminalPairing.ConcurrentMode))
                {
                    seat.NextSight = now + (watched ? SightSeconds : IdleSightSeconds);
                    BuildMap(seat);
                    mapped = true;
                }
                if (seat.Held) RunArmies(seat, now);
                else RunPersonaArmies(seat, now);
                if (now >= seat.NextState && (watched || seat.StateJson == null))
                {
                    seat.NextState = now + StateSeconds;
                    JObject built = BuildState(seat, now);
                    // 流速之议(见 TerminalHost.Speed)：各席位都看得到
                    AddSpeed(built, seat);
                    // 身份玩法(见 TerminalHost.Life)：眼前的事、身边的人、前程、家业；选人页的后宫与城主
                    AddLife(built, seat);
                    // 军情有没有新的(见 TerminalHost.Field)：手机见这个数变了才去取
                    built["armyStamp"] = seat.ArmyStamp;
                    // 总图有没有新的(见 BuildMap)：同上
                    built["mapStamp"] = seat.MapStamp;
                    built["monthNo"] = MonthNow();
                    // 等着答话的来使、自家卷进去的危机(见 TerminalHost.Diplomacy)
                    if (seat.Held) built["envoys"] = CasesOf(seat).Count + (ModernOf(seat.Realm) is { } own && CrisisSystem.Involving(own) != null ? 1 : 0);
                    // 变法告急、民怨沸腾的有几处(见 TerminalHost.Reform)
                    if (seat.Held) built["reforms"] = seat.ReformCount;
                    // 教门聚众、教义可融、辩经与圣战等着答话的有几处(见 TerminalHost.Faith)
                    if (seat.Held) built["faiths"] = seat.FaithCount;
                    seat.StateJson = built.ToString(Newtonsoft.Json.Formatting.None);
                }
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][终端] 备状态出错: {exception.Message}");
            }
        }
        if (ready && OpenOn) RunOpenMap(now, ref mapped);
        // 管理员看的全图、军情、房间(见 TerminalHost.Admin)
        RunAdmins(ready, now, ref mapped);
        _anyRuler = any;
        _anyWatching = watching;
        if (ready) RunPacts();
        if (ready) RunSpeedVote(now);
        if (ready) RunRebellions();
        NotifyWindows();
    }

    private static void EnsureServer(float now)
    {
        if (_server != null && _server.Running && _server.Port == Port) return;
        if (now < _retryAt) return;
        _retryAt = now + RetrySeconds;
        _server?.Stop();
        _server = new TerminalServer { Handler = Handle };
        _pagePath = Path.Combine(ModClass._declare.FolderPath, "Terminal", "index.html");
        Pairing.Load(Path.Combine(ModClass.ModsConfigFolder(), "EmpireCraft.terminal.tokens"));
        foreach (KeyValuePair<string, string> paired in Pairing.Seats())
            SeatByToken.GetOrAdd(paired.Key, token => new Seat { Token = token, Name = paired.Value });
        // 管理员码与已登入的管理员(见 TerminalHost.Admin)
        LoadAdmins();
        if (_server.Start(Port))
        {
            LogService.LogInfo($"[EmpireCraft][终端] 已开在 {Port} 端口" + (_server.Lan ? "" : "(只听本机)"));
            if (_server.Lan)
            {
                _mdns ??= new TerminalMdns();
                _mdns.Start();
            }
        }
        else
            LogService.LogWarning($"[EmpireCraft][终端] {Port} 端口开不了: {_server.Error}");
    }

    // ───────── 网络线程 ─────────
    private static TerminalServer.Reply Handle(string method, string path, string token, string body)
    {
        // 独立服务器自己的接口(账号、上传剧本、托管编辑器网页)先过一遍；它不管的照常往下走(见 TerminalHost.Standalone)
        TerminalServer.Reply? extra = ServerRoutes?.Invoke(method, path, token, body);
        if (extra.HasValue) return extra.Value;
        // 国旗图(见 TerminalHost.Flags)：图本身不涉机密，不验令牌
        TerminalServer.Reply? flag = FlagReply(method, path);
        if (flag.HasValue) return flag.Value;
        // 开盘时大家共用的地图与各国的数(见 TerminalHost.OpenWorld)
        TerminalServer.Reply? shared = OpenPublic(method, path);
        if (shared.HasValue) return shared.Value;
        // 特质格的图标与说明(见 TerminalHost.Traits)：同国旗，不验令牌
        TerminalServer.Reply? trait = TraitReply(method, path);
        if (trait.HasValue) return trait.Value;
        // 城市精细图(见 TerminalHost.CityDetail)：同国旗，地址里带指纹，不验令牌
        TerminalServer.Reply? detail = CityDetailPng(method, path);
        if (detail.HasValue) return detail.Value;
        if (method == "GET" && (path == "/" || path == "/index.html"))
        {
            byte[] page = Page();
            return page == null ? TerminalServer.Reply.Error(404, "no_page") : TerminalServer.Reply.Html(page);
        }
        // 添加到手机桌面的资源和按内容命名的高清立绘分片。
        // 派系的理念圆徽(见 TerminalHost.Session)
        // 新版外壳的图标(GameResources/ui/shell，见 ShellAsset)
        if (method == "GET" && ShellAsset(path, out string shellFile))
            return new TerminalServer.Reply { Status = 200, Type = "image/png", Body = StaticFiles.GetOrAdd(path, _ => File.ReadAllBytes(shellFile)) };
        if (method == "GET" && IdeologyAsset(path, out string ideoFile))
        {
            byte[] file = StaticFiles.GetOrAdd(path, _ => File.ReadAllBytes(ideoFile));
            return new TerminalServer.Reply { Status = 200, Type = "image/png", Body = file };
        }
        bool celPortrait = method == "GET" && TerminalServer.IsCelPortrait(path);
        if (method == "GET" && (StaticTypes.TryGetValue(path, out string staticType) || HostAsset(path, out staticType) || TerminalServer.IsPortraitPage(path) || celPortrait))
        {
            byte[] file = StaticFile(path.Substring(1));
            return file == null ? TerminalServer.Reply.Error(404, "not_found")
                : new TerminalServer.Reply { Status = 200, Type = staticType ?? "image/webp", Body = file, MaxAge = celPortrait ? 31536000 : 0 };
        }
        if (method == "POST" && path == "/api/pair")
        {
            string name = Field(body, "name");
            string paired = Pairing.TryPair(Field(body, "code"), name, out bool locked, out bool full);
            if (paired == null)
                return locked ? TerminalServer.Reply.Error(429, "locked")
                    : full ? TerminalServer.Reply.Error(403, "full") : TerminalServer.Reply.Error(403, "wrong_code");
            string kept = Pairing.Seats().FirstOrDefault(seat => seat.Key == paired).Value ?? "";
            SeatByToken[paired] = new Seat { Token = paired, Name = kept };
            return TerminalServer.Reply.Json("{\"token\":\"" + paired + "\"}");
        }
        // 管理员(见 TerminalHost.Admin)：凭管理员码登入；令牌是管理员的，走管理员那一头
        if (method == "POST" && path == "/api/admin/pair") return AdminPair(body);
        if (!string.IsNullOrEmpty(token) && AdminByToken.TryGetValue(token, out Seat god)) return AdminHandle(god, method, path, body);
        if (string.IsNullOrEmpty(token) || !SeatByToken.TryGetValue(token, out Seat mine))
            return TerminalServer.Reply.Error(401, "unpaired");
        Interlocked.Exchange(ref mine.LastClientTicks, DateTime.UtcNow.Ticks);
        TerminalServer.Reply? opened = OpenHandle(mine, method, path, body);
        if (opened.HasValue) return opened.Value;
        if (method == "GET" && path == "/api/state") return TerminalServer.Reply.Json(mine.StateJson ?? "{\"loaded\":false}");
        if (method == "GET" && path == "/api/map") return TerminalServer.Reply.Json(mine.MapJson ?? "{\"ready\":false}");
        if (method == "GET" && path == "/api/armies") return TerminalServer.Reply.Json(mine.ArmyJson ?? "{\"ready\":false}");
        if (method == "POST" && path == "/api/armies") return ArmiesReply(mine, body);
        if (method == "POST" && path == "/api/terrain") return TerrainReply(mine, body);
        if (method == "POST" && path == "/api/citydetail") return CityDetailReply(mine, body);
        // 地图上点城的卡片(见 TerminalHost.CityCard)
        if (method == "POST" && path == "/api/city") return CityCardReply(mine, body);
        if (method == "POST" && path == "/api/lens") return LensReply(mine);
        if (method == "POST" && path == "/api/annals") return AnnalsReply(mine);
        // 宗族页：总览、名录、大事记、亲属树、列传(见 TerminalHost.Clan)
        if (method == "POST" && path == "/api/clan") return ClanReply(mine, body);
        // 公司、财富榜、股市(见 TerminalHost.Modern.cs)
        if (method == "POST" && path == "/api/firms") return FirmsReply(mine, body);
        // 外交各屏(见 TerminalHost.Diplomacy)
        if (method == "POST" && path == "/api/diplomacy") return DiploReply(mine, body);
        // 议和台(见 TerminalHost.Peace)
        if (method == "POST" && path == "/api/peace") return PeaceReply(mine, body);
        // 战事详情(见 TerminalHost.WarRoom)
        if (method == "POST" && path == "/api/war") return WarRoomReply(mine, body, false);
        // 律法与量刑天平(见 TerminalHost.Law)
        if (method == "POST" && path == "/api/law") return LawReply(mine, body, false);
        // 军务点进去的几页(见 TerminalHost.MilitaryHub)
        if (method == "POST" && path == "/api/military") return MilitaryReply(mine, body);
        if (method == "POST" && path == "/api/choose")
        {
            if (!long.TryParse(Field(body, "id"), out long id)) return TerminalServer.Reply.Error(400, "bad_request");
            // 手机上只能在没有所领之君的时候挑(在位的君主要换，得回电脑前)
            Commands.Enqueue(() =>
            {
                if (!mine.Held && WorldReady()) Assign(mine, Listed(id));
                mine.NextState = 0f;
            });
            return TerminalServer.Reply.Json("{\"ok\":true}");
        }
        if (method == "POST" && path == "/api/decree")
        {
            string id = Field(body, "id"), target = Field(body, "target"), choice = Field(body, "choice");
            if (string.IsNullOrEmpty(id) || id.Length > 80) return TerminalServer.Reply.Error(400, "bad_request");
            Commands.Enqueue(() =>
            {
                // 皇子的命令(见 TerminalHost.Prince)：席位不领国，不走君主的谕令
                if (!DipDecree(mine, id, target, choice) && !ReformDecree(mine, id, target, choice) && !FaithDecree(mine, id, target, choice) && !AffairsDecree(mine, id, target, choice) && !LifeDecree(mine, id, target, choice) && !PrinceDecree(mine, id, target, choice) && !GentryDecree(mine, id, target, choice) &&
                    !GeneralDecree(mine, id, target, choice) && !OfficialDecree(mine, id, target, choice) && !EventDecree(mine, id, choice) && !AmbitionDecree(mine, id, choice) && !PalaceDecree(mine, id, target, choice) && !RitesDecree(mine, id, choice)) Issue(mine, id, target, choice);
            });
            return TerminalServer.Reply.Json("{\"ok\":true}");
        }
        return TerminalServer.Reply.Error(404, "not_found");
    }

    private static string Field(string body, string name)
    {
        try
        {
            return string.IsNullOrEmpty(body) ? null : JObject.Parse(body)[name]?.ToString();
        }
        catch
        {
            return null;
        }
    }

    private static readonly Dictionary<string, string> StaticTypes = new()
    {
        ["/manifest.json"] = "application/manifest+json", ["/icon-192.png"] = "image/png", ["/icon-512.png"] = "image/png",
        ["/apple-touch-icon.png"] = "image/png",
        // 身份玩法的几页(见 TerminalHost.Life)
        ["/persona.js"] = "text/javascript",
        // 开盘模式(见 TerminalHost.Open)
        ["/openmode.js"] = "text/javascript",
        // 外交各屏(见 TerminalHost.Diplomacy)
        ["/diplomacy.js"] = "text/javascript",
        // 制度与科技各屏(见 TerminalHost.Reform)
        ["/reform.js"] = "text/javascript",
        // 宗教各屏(见 TerminalHost.Faith)
        ["/faith.js"] = "text/javascript",
        // 奏报、国势、朝局、施政各页(见 TerminalHost.Affairs)
        ["/affairs.js"] = "text/javascript",
        // 卡片的像素框(GameResources/ui 里那两张的副本，网页卡片用同一张图)
        ["/FactionFrame.png"] = "image/png", ["/FactionFrame_dominate.png"] = "image/png"
    };

    // 服务器核心的小界面(Terminal/host.html，见 .server 的窗口壳)和它用的图标、字体(Terminal/host/ 下，文件名只许字母数字横线下划线)
    private static bool HostAsset(string path, out string type)
    {
        type = null;
        if (path == "/host.html") type = "text/html; charset=utf-8";
        else if (path.Length is > 6 and < 80 && path.StartsWith("/host/", StringComparison.Ordinal))
        {
            string name = path.Substring(6);
            int dot = name.LastIndexOf('.');
            if (dot <= 0) return false;
            for (int i = 0; i < dot; i++)
                if (!char.IsLetterOrDigit(name[i]) && name[i] != '-' && name[i] != '_') return false;
            type = name.Substring(dot) switch { ".png" => "image/png", ".woff2" => "font/woff2", _ => null };
        }
        return type != null;
    }

    private static readonly ConcurrentDictionary<string, byte[]> StaticFiles = new();

    private static byte[] StaticFile(string name)
    {
        try
        {
            if (StaticFiles.TryGetValue(name, out byte[] cached)) return cached;
            string path = _pagePath == null ? null : Path.Combine(Path.GetDirectoryName(_pagePath) ?? "", name);
            if (path == null || !File.Exists(path)) return null;
            // 小界面的页面不留缓存：改了文件，下回打开就是新的
            if (name == "host.html") return File.ReadAllBytes(path);
            return StaticFiles[name] = File.ReadAllBytes(path);
        }
        catch
        {
            return null;
        }
    }

    // 网页文件的版本(改的时间，秒)：随 state 发给手机，变了手机就重新载入网页，不接着跑旧代码。至多五秒看一回文件
    private static long _pageVersion;
    private static float _pageVersionAt = -100f;

    private static long PageVersion()
    {
        float now = Time.realtimeSinceStartup;
        if (now - _pageVersionAt < 5f) return _pageVersion;
        _pageVersionAt = now;
        try
        {
            if (_pagePath != null && File.Exists(_pagePath)) _pageVersion = File.GetLastWriteTimeUtc(_pagePath).Ticks / TimeSpan.TicksPerSecond;
        }
        catch (Exception)
        {
            // 读不到就照上回的
        }
        return _pageVersion;
    }

    private static byte[] Page()
    {
        try
        {
            if (_pagePath == null || !File.Exists(_pagePath)) return null;
            DateTime stamp = File.GetLastWriteTimeUtc(_pagePath);
            if (_page == null || stamp != _pageStamp)
            {
                _page = File.ReadAllBytes(_pagePath);
                _pageStamp = stamp;
            }
            return _page;
        }
        catch
        {
            return null;
        }
    }

    // ───────── 所领之君 ─────────
    // 在位的君主：按人认(原版 king 实体，或君主改纯数据的国里国官职的任上者，见 KingdomRulers)
    private static bool Eligible(PersonView person) => person.Alive && person.Id > 0 && RulingRealm(person) != null;

    private static bool Eligible(Actor actor) => Eligible(PersonView.Of(actor));

    // 在位、且没被别的席位领着
    private static bool Free(PersonView person, Seat asking) => Eligible(person) && TakenBy(person.Id, asking) == null;

    // 席位领着的这个人：照人物编号取；落成、并回换了编号的照族谱编号找回来，席位的编号跟上
    private static PersonView SeatPerson(Seat seat)
    {
        PersonView person = PersonView.Of(seat.RulerId, -1L);
        if (seat.RulerKin > 0 && (!person.Exists || person.Identity == null || person.Identity.id != seat.RulerKin))
        {
            PersonView kin = PersonView.Of(-1L, seat.RulerKin);
            if (kin.Exists) person = kin;
        }
        if (person.Exists && person.Id > 0 && person.Id != seat.RulerId) Rekey(seat, person.Id);
        return person;
    }

    // 席位的君主换了单位编号(落成、并回)：存着旧编号的几样跟上
    private static void Rekey(Seat seat, long id)
    {
        long old = seat.RulerId;
        seat.RulerId = id;
        if (Legacies.TryGetValue(seat, out Legacy legacy) && legacy.RulerId == old) legacy.RulerId = id;
    }

    // 要所领之君本人出面的谕令(称帝、禅让、分封时的封君……)：有实体用实体，纯数据君主这一刻才落成(落在都城)。
    // 办完(成不成都一样)交给 Dismiss 并回，他照旧是君主；落成换了编号，席位当场跟上
    private static Actor Summon(Seat seat, out bool fresh)
    {
        fresh = false;
        // 眼下在位的得还是席位领着的这个人(这一轮里刚换了君的不办)
        if (!seat.Held || seat.Realm == null || !IsSeatRuler(seat, seat.Realm.RulerPerson())) return null;
        Actor body = KingdomRulerSummon.Take(seat.Realm, null, out fresh);
        if (body == null) return null;
        seat.Who = PersonView.Of(body);
        if (seat.Who.Identity != null) seat.RulerKin = seat.Who.Identity.id;
        if (body.getID() != seat.RulerId) Rekey(seat, body.getID());
        return body;
    }

    private static void Dismiss(Seat seat, Actor body, bool fresh)
    {
        if (!fresh || body == null) return;
        KingdomRulerSummon.Release(body, true);
        // 并回后编号可能又换：马上照族谱编号认回来(不等下一轮)，免得这一轮剩下的事按旧编号找不到人
        if (seat.RulerId >= 0 && WorldReady()) Resolve(seat);
    }

    // 管理员的附身席位不挡普通席位(来领就让，见 TerminalHost.Possess)；附身要挑的得是谁都没领着的
    // 有人在手机上扮演的
    internal static bool Played(long actorId) => actorId > 0 && TakenBy(actorId) != null;

    private static Seat TakenBy(long actorId, Seat except = null)
    {
        bool possessing = except?.Possessor != null;
        foreach (Seat seat in SeatByToken.Values)
            if (seat != except && (seat.RulerId == actorId || actorId > 0 && seat.Open.Ruler == actorId) && (seat.Possessor == null || possessing)) return seat;
        return null;
    }

    private static void Resolve(Seat seat)
    {
        if (seat.RulerId < 0)
        {
            seat.Who = default;
            seat.Realm = null;
            return;
        }
        PersonView actor = SeatPerson(seat);
        Kingdom ruling = RulingRealm(seat, actor);
        if (ruling != null)
        {
            // 新到任(流官改派到别处也是)：地图、眼界重算
            if (!seat.Held || seat.Realm != ruling) seat.NextSight = seat.NextState = 0f;
            seat.Who = actor;
            if (actor.Identity != null) seat.RulerKin = actor.Identity.id;
            seat.Realm = ruling;
            seat.FormerRuler = actor.Name;
            seat.FormerRealm = NameOf(seat.Realm);
            seat.Appointed = !Hereditary(ruling);
            seat.AwaitSince = int.MinValue;
            // 身后可以接着领谁(见 TerminalHost.Succession)：在位时记下子孙、国、都城
            RememberLegacy(seat);
            return;
        }
        // 流官离任、人还在(任满改派、调任别处)：席位跟着这个人，一年之内派到哪里就跟到哪里
        // (用户 2026-11-14 "流官换执政区后玩家的视角也会换到那个行政区")；这期间也可以另择一君
        bool alive = actor.Alive;
        if (alive && seat.Appointed)
        {
            int now = MonthNow();
            if (seat.AwaitSince == int.MinValue) seat.AwaitSince = now;
            if (now - seat.AwaitSince < TransferMonths)
            {
                if (seat.Held || seat.VacantReason != "transfer")
                {
                    long keep = seat.RulerId, kin = seat.RulerKin;
                    seat.Vacate("transfer");
                    seat.RulerId = keep;
                    seat.RulerKin = kin;
                }
                return;
            }
        }
        seat.AwaitSince = int.MinValue;
        // 驾崩、失位、亡国：席位不撤，等着再挑一位(用户："死后终端也不结束，可以再选地图上存活的任意君主")
        seat.Vacate(!alive ? "dead" : seat.Realm == null || seat.Realm.isRekt() ? "fallen" : "deposed");
    }

    // 流官离任后等改派至多几个月
    private const int TransferMonths = 12;

    // 这人眼下在哪一国为君(流官改派时人还记在旧任上的，也认新任)
    // 按人认：主位照 KingdomRulers.RealmOf(原版 king 看 isKing，纯数据君主看他任着的国官职)；认不出再把各国扫一遍
    private static Kingdom RulingRealm(PersonView person)
    {
        if (!person.Alive) return null;
        Kingdom home = KingdomRulers.RealmOf(person);
        if (home?.data != null && !home.isRekt() && !home.wild) return home;
        foreach (Kingdom kingdom in World.world.kingdoms)
            if (kingdom?.data != null && kingdom.isAlive() && !kingdom.wild && KingdomRulers.IsRulerOf(person, kingdom)) return kingdom;
        return null;
    }

    // 席位每轮都来问的那一份：主位认不出时(流官等改派的那一年、失位之后)才要把各国扫一遍，这种时候隔几秒扫一回就够，
    // 不必每轮都扫。上一轮还在位这一轮认不出的、换了人的(连落成换了编号的)当场就扫，不等
    private static Kingdom RulingRealm(Seat seat, PersonView person)
    {
        if (!person.Alive) return null;
        Kingdom home = KingdomRulers.RealmOf(person);
        if (home?.data != null && !home.isRekt() && !home.wild) return home;
        float clock = Time.realtimeSinceStartup;
        bool due = seat.Held || seat.SweptFor != person.Id || clock >= seat.NextRealmSweep ||
                   clock < seat.NextRealmSweep - RealmSweepSeconds;
        if (!due) return null;
        seat.SweptFor = person.Id;
        seat.NextRealmSweep = clock + RealmSweepSeconds;
        return RulingRealm(person);
    }

    // 主位认不出时隔几秒(现实时间)把各国扫一遍
    private const float RealmSweepSeconds = 5f;

    public struct RulerInfo
    {
        public long Id, KingdomId;
        public string Ruler, Realm, Kind, TakenBy;
        // 归在哪个天下、哪个帝国之下(独立的国 Empire 为空；不在任何天下里 Tianxia 为空)
        public string Tianxia, Empire;
        internal int GroupCities, WorldCities;
        public int Cities, Age;
    }

    // 名单上发出去的人物编号 → 族谱编号(手机拿着名单点选，这期间那位君主恰好落成或并回换了编号，按族谱找回眼下的编号)
    private static readonly ConcurrentDictionary<long, long> ListedKin = new();

    // 手机点选的编号：还认得出就用它；认不出(换了编号)按名单发出时记的族谱编号找回眼下的编号
    private static long Listed(long id)
    {
        if (id < 0 || PersonView.Of(id, -1L).Alive) return id;
        if (!ListedKin.TryGetValue(id, out long kin) || kin <= 0) return id;
        PersonView person = PersonView.Of(EmpireCraft.Scripts.System.SpecificClanManager.getPerson(kin));
        return person.Alive && person.Id > 0 ? person.Id : id;
    }

    // 在世的君主(皇帝、国王、帝国里的成员国君主都算)，城多的在前；TakenBy 是领着他的席位的称呼
    public static List<RulerInfo> Rulers()
    {
        var rulers = new List<RulerInfo>();
        if (!WorldReady()) return rulers;
        foreach (Kingdom kingdom in World.world.kingdoms)
        {
            if (kingdom?.data == null || kingdom.isRekt() || kingdom.wild) continue;
            // 君主按人列(纯数据君主也能领，编号是人物编号)
            PersonView ruler = kingdom.RulerPerson();
            if (!ruler.Alive || ruler.Id <= 0) continue;
            if (ruler.Identity != null)
            {
                if (ListedKin.Count >= 4096) ListedKin.Clear();
                ListedKin[ruler.Id] = ruler.Identity.id;
            }
            Seat taken = TakenBy(ruler.Id);
            // 天下按都城所在的帝国核心算；帝国里的行政区跟着中央归同一个天下
            Empire empire = kingdom.GetEmpire();
            City heart = (empire?.CoreKingdom ?? kingdom).capital;
            var lead = heart == null ? null : TianxiaSystem.LeadOf(heart);
            rulers.Add(new RulerInfo
            {
                Id = ruler.Id, KingdomId = kingdom.getID(), Ruler = ruler.Name, Realm = NameOf(kingdom), Kind = Role(kingdom),
                Cities = kingdom.cities?.Count ?? 0, Age = Math.Max(0, ruler.Age), TakenBy = taken == null ? null : SeatLabel(taken),
                Tianxia = lead == null ? "" : TerminalIntel.Strip(TianxiaSystem.Name(lead) ?? ""), Empire = empire?.data?.name ?? ""
            });
        }
        // 排成 天下 → 帝国或王国 → 行政区(用户 2026-11-11 "请按照天下->帝国/王国->行政区做归类，不然太乱了")：
        // 天下大的在前、不在任何天下里的垫后；一个天下里帝国、王国按城数排；帝国里中央在前、行政区在后
        var worldCities = new Dictionary<string, int>();
        var groupCities = new Dictionary<string, int>();
        string Group(RulerInfo info) => info.Tianxia + "/" + (info.Empire.Length > 0 ? "e:" + info.Empire : "k:" + info.Id);
        foreach (RulerInfo info in rulers)
        {
            worldCities[info.Tianxia] = (worldCities.TryGetValue(info.Tianxia, out int world) ? world : 0) + info.Cities;
            groupCities[Group(info)] = (groupCities.TryGetValue(Group(info), out int group) ? group : 0) + info.Cities;
        }
        for (int i = 0; i < rulers.Count; i++)
        {
            RulerInfo info = rulers[i];
            info.WorldCities = worldCities[info.Tianxia];
            info.GroupCities = groupCities[Group(info)];
            rulers[i] = info;
        }
        rulers.Sort((a, b) =>
        {
            int order = (a.Tianxia.Length == 0).CompareTo(b.Tianxia.Length == 0);
            if (order == 0) order = b.WorldCities.CompareTo(a.WorldCities);
            if (order == 0) order = string.CompareOrdinal(a.Tianxia, b.Tianxia);
            if (order == 0) order = b.GroupCities.CompareTo(a.GroupCities);
            if (order == 0) order = string.CompareOrdinal(Group(a), Group(b));
            if (order == 0) order = (a.Kind == "member").CompareTo(b.Kind == "member");
            return order != 0 ? order : b.Cities.CompareTo(a.Cities);
        });
        if (rulers.Count > MaxRulers) rulers.RemoveRange(MaxRulers, rulers.Count - MaxRulers);
        return rulers;
    }

    // 一国归在哪个天下、哪个帝国之下(凡是列国家的地方都按 天下 → 帝国或王国 → 行政区 归类，
    // 用户 2026-11-11 "凡是涉及到国家列表的都应该分类")。天下按都城所在的帝国核心算，帝国里的行政区跟着中央
    internal static (string tianxia, string empire) Belong(Kingdom kingdom)
    {
        Empire empire = kingdom.GetEmpire();
        City heart = (empire?.CoreKingdom ?? kingdom).capital;
        var lead = heart == null ? null : TianxiaSystem.LeadOf(heart);
        return (lead == null ? "" : TerminalIntel.Strip(TianxiaSystem.Name(lead) ?? ""), empire?.data?.name ?? "");
    }

    public static string SeatLabel(Seat seat) =>
        string.IsNullOrEmpty(seat.Name) ? seat.Token.Substring(0, 4).ToUpperInvariant() : seat.Name;

    // 这一国是哪位玩家在领(不算 except 自己)：给外交、战事、舆图标上。没人领回 null
    private static JObject PlayerOf(Kingdom kingdom, Seat except)
    {
        if (kingdom == null) return null;
        Seat host = OpenHolders.TryGetValue(kingdom.getID(), out Seat opened) ? opened : HostOf(kingdom, except);
        return host == null ? null : new JObject { ["name"] = SeatLabel(host), ["online"] = host.Watched };
    }

    private static string Role(Kingdom kingdom)
    {
        Empire empire = kingdom.GetEmpire();
        return empire == null ? "king" : empire.CoreKingdom == kingdom ? "emperor" : Hereditary(kingdom) ? "member" : "official";
    }

    // 这国的君位是世袭的(不是朝廷任命、考选、推举出来的)。帝国里的行政区多是流官：位子是朝廷的，不是他家的
    // (用户 2026-11-11 进游戏后："南直隶任官是只能立太子吧，怎么把普通官员也算上了")
    private static bool Hereditary(Kingdom kingdom) =>
        kingdom?.GetRegime()?.GetLeaderSelectMethod() == EmpireCraft.Scripts.Regimes.LeaderSelectMethod.Succession;

    // 立储、禅让点的人：编号是单位编号；负数是没有实体的皇子(立储不落成)的族谱编号，要还在储君人选里
    // 按族谱编号点的皇子后来落成了(列名单之后被别的事落成)：照地图上的储君人选认他的实体
    private static PersonView HeirTarget(Kingdom realm, long target)
    {
        if (target >= 0L) return PersonView.Of(World.world.units.get(target));
        var person = EmpireCraft.Scripts.System.SpecificClanManager.getPerson(-target);
        if (person == null || !person.is_alive) return default;
        if (KinRoster.OnMap(person))
            return EmpireCraft.Scripts.AI.KingdomAI.EmpireCraftKingdomBehCheckHeir.HeirCandidates(realm).Contains(person._actor)
                ? PersonView.Of(person._actor) : default;
        return EmpireCraft.Scripts.AI.KingdomAI.EmpireCraftKingdomBehCheckHeir.VirtualHeirCandidates(realm)
            .Any(candidate => candidate.id == person.id) ? PersonView.Of(person) : default;
    }

    // ───────── 奏报 ─────────
    private static int MonthNow() => (int)(World.world.getCurWorldTime() / 5.0);

    // 世界日志每来一条都过这里(ScreenFeedPatch.BeforeNewHistory)：各席位只收与本国、已知之国有关的，再按吏治定迟几个月、丢不丢
    public static void Feed(WorldLogMessage message)
    {
        if (!Enabled || !_anyRuler || message == null) return;
        try
        {
            string id = message.asset_id ?? "";
            bool modEvent = id == EmpireCraftWorldLogLibrary.empirecraft_event_log?.id;
            Kingdom about = modEvent ? ScreenFeedPatch.PendingKingdom ?? message.kingdom : message.kingdom;
            bool major = modEvent
                ? ScreenFeedPatch.Pending >= ScreenFeedPatch.Level.History
                : id.Contains("war") || id.StartsWith("king_", StringComparison.Ordinal) ||
                  id.StartsWith("worldlog_disaster_", StringComparison.Ordinal) || id.Contains("emperor") || id.Contains("empire");
            string text = TerminalIntel.Strip(message.GetEmpireHistoryFormatedText());
            if (string.IsNullOrWhiteSpace(text)) return;
            bool publicNews = ScreenFeedPatch.PublicNews(message);
            foreach (Seat seat in SeatByToken.Values)
            {
                if (!seat.Held || seat.Realm?.data == null) continue;
                // 朝廷还不该知道的叛乱：开战的消息、提到叛军的消息都不报(见 TerminalHost.Journey.cs)
                if (about != null && seat.Hidden.Contains(about.getID()) || seat.HiddenNames.Any(text.Contains) ||
                    id.Contains("war") && FreshRebellionAgainst(seat)) continue;
                string realmName = NameOf(seat.Realm);
                bool own = about == seat.Realm || !string.IsNullOrEmpty(realmName) && text.Contains(realmName);
                // 皇帝治下各行政区的事也算本国的，照吏治迟报、缺报；只是小事另丢一半(皇权不下乡)
                if (!own && about != null && OwnEmpire(seat) is { } court && about.GetEmpire() == court)
                {
                    if (!major && TerminalIntel.Unit(TerminalIntel.Hash(_seq + 1, about.getID(), 7)) < 0.5d)
                    {
                        seat.Lost++;
                        continue;
                    }
                    own = true;
                }
                if (!own)
                {
                    // 别国的事只听得到军国大事(开战、议和、换君、称帝、亡国这类)；国库、吏治、任免这些内情没有暗探不该知道
                    // (用户 2026-11-11 进游戏后："邻国的信息也太详细了""我连暗探都没派呢就直接知道了国库亏空?")
                    // 再收紧(群里看了截图："这情报还是太详细了""皇上还是上帝""得再加强迷雾")：进了史书的也不够，
                    // 得是别国也听得到的事(ScreenFeedPatch.PublicNews)。别国判了谁的罪、朝里议什么、派系涨落都不报
                    if (!publicNews) continue;
                    bool known = about != null && seat.Known.Contains(about.getID());
                    for (int i = 0; !known && i < seat.KnownNames.Count; i++) known = text.Contains(seat.KnownNames[i]);
                    if (!known) continue;
                }
                Add(seat, text, own, major, "event");
            }
        }
        catch (Exception)
        {
            // 这条读不出来就不报
        }
    }

    private static void Add(Seat seat, string text, bool own, bool major, string kind, long city = 0L)
    {
        long id = ++_seq;
        uint seed = TerminalIntel.Hash(id, seat.Realm.getID(), MonthNow());
        if (TerminalIntel.Lost(seat.Corruption, major, seat.Sight, seed))
        {
            seat.Lost++;
            return;
        }
        int late = TerminalIntel.DelayMonths(seat.Corruption, own, major, seat.Sight, seed);
        // 君主亲征在军中：军国大事当月就知道
        if (seat.Away == "campaign" && own && major) late = 0;
        if (seat.Pending.Count >= MaxPending)
        {
            seat.Pending.RemoveAt(0);
            seat.Lost++;
        }
        seat.Pending.Add(new Report
        {
            Id = id, Text = text, Kind = major ? "major" : kind, At = World.world.getCurWorldTime(), DueMonth = MonthNow() + late,
            Late = late, Own = own, City = city
        });
    }

    private static void Deliver(Seat seat)
    {
        if (seat.Pending.Count == 0) return;
        int month = MonthNow();
        bool any = false;
        for (int i = 0; i < seat.Pending.Count;)
        {
            if (seat.Pending[i].DueMonth > month)
            {
                i++;
                continue;
            }
            seat.Reports.Add(seat.Pending[i]);
            seat.Pending.RemoveAt(i);
            any = true;
        }
        if (seat.Reports.Count > MaxReports) seat.Reports.RemoveRange(0, seat.Reports.Count - MaxReports);
        if (any) seat.NextState = 0f;
    }

    // 岁计：每年一条，按报上来的数(不是真数)说库银、丁口、兵额比去年多了少了——游戏里没有这条，是终端给统治者看的账
    private static void Ledger(Seat seat)
    {
        int year = Date.getCurrentYear();
        if (year == seat.LedgerYear) return;
        long treasury = Figure(seat, seat.Realm.GetTreasuryBalance(), 1, 1, out _),
            people = Figure(seat, seat.Realm.getPopulationPeople(), -1, 2, out _),
            army = Figure(seat, seat.Realm.countTotalWarriors(), 1, 3, out _);
        if (seat.LedgerYear != int.MinValue)
            Add(seat, string.Format(LM.Get("terminal_ledger"), treasury, Signed(treasury - seat.LedgerTreasury), people,
                Signed(people - seat.LedgerPeople), army, Signed(army - seat.LedgerArmy)), true, false, "ledger");
        if (seat.LedgerYear != int.MinValue) FalseReport(seat, year);
        // 各城岁入同上年比，少得多的报上来(见 TerminalHost.Audit)
        TaxWatch(seat, seat.LedgerYear != int.MinValue);
        // 考课用的年数：各城这一年的上缴与积弊(见 TerminalHost.Review)
        ReviewSnapshot(seat);
        seat.LedgerYear = year;
        seat.LedgerTreasury = treasury;
        seat.LedgerPeople = people;
        seat.LedgerArmy = army;
    }

    // 假奏报(群里定的："也可能有假情报""所以玩家要积极反腐，不然收不到情报两眼一抹黑")：吏治坏到一定地步，
    // 地方上每年可能递一道报喜的假奏报上来(境内安靖、剿寇大捷、岁稔足额、河工告成)，和真的混在一起、不作标记
    private static void FalseReport(Seat seat, int year)
    {
        if (seat.Corruption <= 0.4d || seat.Realm.cities == null || seat.Realm.cities.Count == 0) return;
        uint roll = TerminalIntel.Hash(seat.Realm.getID(), 11, year);
        if (TerminalIntel.Unit(roll) >= (seat.Corruption - 0.4d) * 1.5d) return;
        City city = seat.Realm.cities[(int)(TerminalIntel.Hash(seat.Realm.getID(), 12, year) % (uint)seat.Realm.cities.Count)];
        if (city?.data == null) return;
        Add(seat, string.Format(LM.Get("terminal_false_" + (1 + roll % 4)), city.data.name), true, false, "event");
    }

    private static string Signed(long value) => value > 0 ? "+" + value : value.ToString();

    private static long Figure(Seat seat, long truth, int bias, int which, out bool vague) =>
        TerminalIntel.Reported(truth, seat.Corruption, bias, TerminalIntel.Hash(seat.Realm.getID(), which, Date.getCurrentYear()),
            out vague);

    // ───────── 状态 ─────────
    private static JArray WorldClock(float now) =>
        new JArray(_clockWorld, now, World.world.getCurWorldTime() / WorldPace.MonthSeconds);

    private static JObject BuildState(Seat seat, float now)
    {
        var state = new JObject
        {
            ["loaded"] = true, ["v"] = Version, ["lang"] = LocalizedTextManager.instance?.language is "cz" or "ch" ? LocalizedTextManager.instance.language : "en", ["seat"] = SeatLabel(seat),
            ["year"] = Date.getCurrentYear(), ["month"] = Date.getCurrentMonth(), ["speed"] = SpeedPercent,
            ["paused"] = global::Config.paused, ["page"] = PageVersion(), ["clock"] = WorldClock(now)
        };
        if (LaggingSpeedPercent >= 0) state["actual"] = LaggingSpeedPercent;
        if (!seat.Held)
        {
            state["vacant"] = true;
            state["reason"] = seat.VacantReason;
            state["former"] = new JObject { ["ruler"] = seat.FormerRuler, ["realm"] = seat.FormerRealm };
            var rulers = new JArray();
            foreach (RulerInfo info in Rulers())
                rulers.Add(new JObject
                {
                    ["id"] = info.Id.ToString(), ["kid"] = info.KingdomId.ToString(), ["ruler"] = info.Ruler, ["realm"] = info.Realm, ["kind"] = info.Kind,
                    ["cities"] = info.Cities, ["age"] = info.Age, ["taken"] = info.TakenBy, ["tianxia"] = info.Tianxia,
                    ["empire"] = info.Empire, ["look"] = Look(PersonView.Of(info.Id, -1L), World.world.kingdoms.get(info.KingdomId))
                });
            state["rulers"] = rulers;
            // 身后可以接着领的君主：即位的子孙、原国新君、占着故都的、受天命的(见 TerminalHost.Succession)
            state["next"] = LegacyJson(seat);
            // 扮演皇子(见 TerminalHost.Prince)：选人页的皇子名单；做着皇子时的全套
            state["princes"] = PrinceList(seat);
            JObject prince = PrinceJson(seat);
            if (prince != null) state["prince"] = prince;
            state["gentries"] = GentryList(seat);
            JObject gentry = GentryJson(seat);
            if (gentry != null) state["gentry"] = gentry;
            state["generals"] = GeneralList(seat);
            JObject general = GeneralJson(seat);
            if (general != null) state["general"] = general;
            state["officials"] = OfficialList(seat);
            JObject official = OfficialJson(seat);
            if (official != null) state["official"] = official;
            return state;
        }
        Kingdom realm = seat.Realm;
        Empire empire = realm.GetEmpire();
        state["vacant"] = false;
        state["ruler"] = new JObject
        {
            ["id"] = seat.RulerId.ToString(), ["name"] = seat.Who.Name, ["age"] = Math.Max(0, seat.Who.Age), ["look"] = Look(seat.Who, realm)
        };
        state["realm"] = new JObject
        {
            ["name"] = NameOf(realm), ["color"] = Hex(RealmMiniMap.KingdomColor(realm)), ["role"] = Role(realm),
            ["empire"] = empire?.data?.name, ["era"] = TechnologySystem.GetEraName(TechnologySystem.GetCultureOf(realm)),
            ["sight"] = (int)seat.Sight, ["cities"] = realm.cities?.Count ?? 0,
            // 手机界面主色照本国五德走(0 木 1 火 2 土 3 金 4 水)
            ["virtue"] = KingdomFlagSystem.VirtueOf(realm),
            // 新版外壳的国色(标题栏、选中页签的底色，见 FlagTint)
            ["tint"] = FlagTint(realm)
        };
        WithFlag((JObject)state["realm"], realm);
        state["intel"] = new JObject
        {
            ["corruption"] = Math.Round(seat.Corruption, 2), ["trust"] = TerminalIntel.Trust(seat.Corruption), ["lost"] = seat.Lost,
            ["pending"] = seat.Pending.Count
        };
        state["figures"] = new JObject
        {
            ["treasury"] = FigureJson(seat, realm.GetTreasuryBalance(), 1, 1),
            ["people"] = FigureJson(seat, realm.getPopulationPeople(), -1, 2),
            ["army"] = FigureJson(seat, realm.countTotalWarriors(), 1, 3)
        };
        if (seat.DecreesCache == null || Time.realtimeSinceStartup >= seat.NextDecrees)
        {
            seat.NextDecrees = Time.realtimeSinceStartup + DecreeSeconds;
            // 政令清单要问好几个系统，哪一处出了错不该连奏报、国势一起拖垮：出错就先用上一份
            try
            {
                seat.DecreesCache = Decrees(seat);
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][终端] 备政令清单出错: {exception.Message}");
            }
        }
        state["decrees"] = seat.DecreesCache;
        state["wars"] = Wars(seat);
        state["away"] = AwayJson(seat);
        state["cities"] = Cities(seat);
        state["provinces"] = Provinces(seat);
        // 半年财报：最新一份与上一份(手机上对着看)
        state["fiscal"] = new JArray(seat.Fiscals.Take(2));
        state["fiscalTrend"] = FiscalTrend(seat);
        // 决议天平(见 TerminalHost.DecisionScale.cs)、朝局(见 TerminalHost.Court.cs)：出错不拖垮整份国势
        try
        {
            state["decisions"] = DecisionScaleJson(seat);
            state["courtp"] = CourtJson(seat);
            state["session"] = SessionJson(seat);
            state["event"] = EventJson(seat);
            state["ambition"] = AmbitionJson(seat);
            state["palace"] = PalaceJson(seat);
            state["rites"] = RitesJson(seat);
            state["fiscalDetail"] = FiscalDetailJson(seat);
            state["purse"] = PurseJson(seat);
            // 近世国势：市面、劳工、产业、革命形势、世界格局(见 TerminalHost.Modern.cs)
            state["modern"] = ModernJson(seat);
            // 施政页的国策、营建页(见 TerminalHost.Policy.cs)
            state["govern"] = GovernJson(seat);
            state["build"] = BuildJson(seat);
            // 军务(见 TerminalHost.Military)
            state["military"] = MilitaryJson(seat);
            // 律法总览(见 TerminalHost.Law)
            state["law"] = LawHubJson(seat);
            // 国势总览(见 TerminalHost.Overview)
            state["overview"] = OverviewJson(seat);
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][终端] 备决议天平出错: {exception.Message}");
        }
        var reports = new JArray();
        for (int i = seat.Reports.Count - 1; i >= 0 && reports.Count < 80; i--)
        {
            Report report = seat.Reports[i];
            var row = new JObject
            {
                ["id"] = report.Id, ["text"] = report.Text, ["kind"] = report.Kind, ["own"] = report.Own, ["late"] = report.Late,
                ["year"] = Date.getYear(report.At), ["month"] = Date.getMonth(report.At)
            };
            if (report.City > 0)
            {
                row["city"] = report.City.ToString();
                row["cityName"] = World.world.cities.get(report.City)?.data?.name ?? "";
            }
            reports.Add(row);
        }
        state["reports"] = reports;
        // 教廷页(西方君主、教宗才有，见 TerminalHost.Papacy)
        AddPapacy(state, seat);
        return state;
    }

    private static JObject FigureJson(Seat seat, long truth, int bias, int which)
    {
        long value = Figure(seat, truth, bias, which, out bool vague);
        return new JObject { ["v"] = value, ["vague"] = vague };
    }

    private static JArray Wars(Seat seat)
    {
        Kingdom realm = seat.Realm;
        var wars = new JArray();
        foreach (War war in realm.getWars())
        {
            if (war?.data == null || war.hasEnded()) continue;
            bool attacker = war.isAttacker(realm);
            Kingdom enemy = attacker ? war.main_defender : war.main_attacker;
            if (Unnoticed(seat, enemy)) continue;
            wars.Add(new JObject
            {
                ["enemy"] = enemy?.data?.name ?? "", ["attacker"] = attacker, ["months"] = Date.getMonthsSince(war.data.created_time),
                ["color"] = enemy == null ? null : Hex(RealmMiniMap.KingdomColor(enemy)), ["player"] = PlayerOf(enemy, seat),
                ["flag"] = FlagTag(enemy),
                // 本国是主攻、主守的国战才上议和台(见 TerminalHost.Peace)
                ["id"] = war.data.id.ToString(),
                ["table"] = PeaceTable.Usable(war) && (war.main_attacker == realm || war.main_defender == realm)
            });
        }
        // 分出胜负、正在按战功分战果的仗(见 WarSettlement)：点开看结算
        // 帝国之主连各成员一起算(同军务)
        List<Kingdom> mine = OwnEmpire(seat) is Empire own
            ? own.kingdoms_list.Where(kingdom => kingdom?.data != null && !kingdom.isRekt()).ToList()
            : new List<Kingdom> { realm };
        foreach (EmpireCraft.Scripts.Data.WarSettlementData settling in WarSettlement.Involving(mine))
        {
            bool won = settling.victors.Any(victor => mine.Any(kingdom => kingdom.id == victor.kingdom_id));
            wars.Add(new JObject
            {
                ["id"] = settling.war_id.ToString(), ["settle"] = TerminalIntel.Strip(string.Format(LM.Get("settle_military_row"), settling.war_name,
                    LM.Get(won ? "settle_military_won" : "settle_military_lost"), Math.Min(3, WarSettlement.Months(settling) + 1))), ["won"] = won
            });
        }
        return wars;
    }

    // 各城：行政控制力够的给数(仍照吏治虚报)，差一档只有约数，再差不详——皇权不下乡
    private static JArray Cities(Seat seat)
    {
        Kingdom realm = seat.Realm;
        var cities = new JArray();
        if (realm.cities == null) return cities;
        foreach (City city in realm.cities.Where(city => city?.data != null && !city.isRekt())
                     .OrderByDescending(city => city == realm.capital).ThenByDescending(city => city.getPopulationPeople()).Take(MaxCities))
            cities.Add(CityRow(seat, city, realm.capital, 0, true));
        return cities;
    }

    // 行政区与藩属(用户 2026-11-12 看国势页："这好歹让我能看到我的行政区啊""怎么只有直辖城市")：帝国之主才有。
    // 帝国的成员一家一条——流官的行政区、羁縻之地、世袭的封国——各带它的城(都城在前、人多的在前，至多 MaxProvinceCities 座)。
    // 行政区的城同直辖的城一个看法(政令到得了才有确数)；羁縻与封国自治，朝廷至多知道个约数。朝廷还不知道的叛军不列
    private const int MaxProvinces = 24, MaxProvinceCities = 10;

    private static JArray Provinces(Seat seat)
    {
        var list = new JArray();
        Kingdom realm = seat.Realm;
        Empire empire = realm.GetEmpire();
        if (empire == null || empire.CoreKingdom != realm) return list;
        foreach (Kingdom member in empire.kingdoms_list
                     .Where(found => found?.data != null && !found.isRekt() && found != realm && !seat.Hidden.Contains(found.getID()))
                     .OrderByDescending(found => found.IsAdministrativeKingdomType()).ThenByDescending(found => found.cities?.Count ?? 0)
                     .Take(MaxProvinces).ToList())
        {
            bool jimi = JimiSystem.IsJimiAdministration(member);
            // 世袭的军府(藩镇)单算一类：它算行政区的类型，却是世袭的
            bool garrison = !jimi && EmpireCraft.Scripts.AI.KingdomAI.EmpireCraftKingdomBehCheckKingdomType.IsHereditaryGarrison(member, member.GetRegime());
            string kind = jimi ? "jimi" : garrison ? "garrison" : member.IsAdministrativeKingdomType() || !Hereditary(member) ? "province" : "fief";
            var rows = new JArray();
            long people = 0;
            List<City> cities = (member.cities ?? new List<City>()).Where(city => city?.data != null && !city.isRekt()).ToList();
            foreach (City city in cities.OrderByDescending(city => city == member.capital).ThenByDescending(city => city.getPopulationPeople())
                         .Take(MaxProvinceCities))
            {
                JObject row = CityRow(seat, city, member.capital, kind == "province" ? 0 : 1, false);
                if (row["people"] != null) people += (long)row["people"];
                rows.Add(row);
            }
            var item = new JObject
            {
                ["id"] = member.getID().ToString(), ["name"] = NameOf(member), ["kind"] = kind, ["n"] = cities.Count, ["cities"] = rows
            };
            if (people > 0) item["people"] = TerminalIntel.RoundSig(people, 2);
            PersonView head = member.RulerPerson();
            if (head.Alive) item["ruler"] = head.Name;
            list.Add(item);
        }
        return list;
    }

    // 一座城给手机的那一条。capital：它所在那一国的都城(治所)；floor：最清楚也只到这一档(羁縻、封国的城朝廷至多知道约数)；
    // details：要不要点进去看的细节(兵、库银、村镇)
    private static JObject CityRow(Seat seat, City city, City capital, int floor, bool details)
    {
        {
            float control = city == capital || !AdministrativeControlSystem.Known(city) ? 1f : AdministrativeControlSystem.Get(city);
            int clarity = Math.Max(floor, TerminalIntel.Clarity(control));
            // 微服私访亲眼看过的城：一年之内按真数给(不照吏治虚报、不管政令达不达)
            bool toured = seat.Toured.TryGetValue(city.getID(), out int seenAt) && MonthNow() - seenAt < TourTruthMonths;
            double padding = toured ? 0d : seat.Corruption;
            if (toured) clarity = 0;
            if (!details && clarity == 0) details = false;
            long people = TerminalIntel.Reported(city.getPopulationPeople(), padding, -1,
                TerminalIntel.Hash(city.getID(), 2, Date.getCurrentYear()), out _);
            var row = new JObject
            {
                ["id"] = city.getID().ToString(), ["name"] = city.data.name, ["capital"] = city == capital, ["control"] = Math.Round(control, 2), ["clarity"] = clarity, ["toured"] = toured
            };
            if (clarity < 2)
            {
                row["people"] = clarity == 0 ? people : TerminalIntel.RoundSig(people, 1);
                // 城主按人认(纯净地图下多是没有实体的纯数据人，见 CityLeaders)
                PersonView leader = city.LeaderPerson();
                if (leader.Exists) row["leader"] = leader.Name;
            }
            if (clarity == 0 && !details)
                row["villages"] = RuralSettlementSystem.InCity(city)?.Count ?? 0;
            if (clarity == 0 && details)
            {
                // 点进去看的细节(用户 2026-11-11 "单个行政区也可以点进去查看细节")：政令到得了的城才有，数照吏治虚报
                List<EmpireCraft.Scripts.Data.RuralSettlement> rural = RuralSettlementSystem.InCity(city);
                int year = Date.getCurrentYear();
                row["villages"] = rural?.Count ?? 0;
                row["towns"] = rural?.Count(place => place.town) ?? 0;
                row["forts"] = rural?.Count(place => place.fort) ?? 0;
                row["troops"] = TerminalIntel.Reported(city.countWarriors(), padding, 1, TerminalIntel.Hash(city.getID(), 3, year), out _);
                row["treasury"] = TerminalIntel.Reported(city.GetTreasuryBalance(), padding, 1, TerminalIntel.Hash(city.getID(), 1, year), out _);
                row["corruption"] = Math.Round(CorruptionRules.Bound(city.GetCorruptionRate()), 2);
                row["zones"] = city.countZones();
            }
            string admin = AdministrativeControlSystem.Describe(city);
            if (admin != null) row["admin"] = admin;
            return row;
        }
    }

    // 人物的外貌依据(用户 2026-11-12 "预制大概20来个人物立绘要求能换装，换发型胡子面部纹理肤色瞳色，用于表现客户端的各个人物")：
    // 性别|年岁|身份|文化线|是否近代|科技时代档|穿着(见 TerminalHost.Wardrobe)|肤色|是否清制(施行八旗)|国家文化|是否儿童。
    // 长什么样不在这里定——手机按这几样挑一套预制的立绘，再拿人物编号定细处(脸型、胡子…)，同一个人每回都是同一张脸(见网页的 lookParts)
    // 没有实体的人(虚拟族人)：照族谱的性别、岁数；身份只分储君、统领、城主、官员、平人；肤色照人物表记的长相(表型与深浅，
    // 同地图上的小人、游戏里的头像，见 People)，人物表还没定长相的给空(手机照文化配)。
    // 君主改纯数据后(见 KingdomRulers)没有实体的君主照君主穿戴(皇帝、国王、行政区主官)，席位给他买的衣着照人物编号认
    internal static string Look(PersonView person, Kingdom realm)
    {
        if (person.Body != null) return Look(person.Body);
        if (!person.Alive) return "";
        try
        {
            Kingdom throne = KingdomRulers.RealmOf(person);
            Kingdom kingdom = throne ?? person.Kingdom ?? realm;
            // 挂名统领(纯净地图下没有实体，见 CorpsSystem.Generals)照统领穿戴；城主按人认(纯净地图下多是纯数据人，见 CityLeaders)
            string role = throne != null ? RulerRole(throne)
                : realm != null && realm.IsHeir(person.Identity) ? "heir"
                : CorpsSystem.IsGeneral(person) ? "general" : person.IsCityLeader ? "governor" : person.OnOffice ? "minister" : "commoner";
            return LookText(person.Male, person.Age, role, kingdom, throne != null ? WearOf(person.Id) : "", SkinOf(person.Record));
        }
        catch (Exception)
        {
            return "";
        }
    }

    internal static string Look(Actor actor)
    {
        if (actor?.data == null) return "";
        try
        {
            Kingdom kingdom = actor.kingdom;
            // 纯净地图下为办事落成的城主不设原版 City.leader、按城官职认(见 CityLeaders)：他有官身，得在官员之前认，不然成了官员的穿戴；
            // 原版城主实体(有小人的模式、古战的城)照旧先认官员再认城主，显示不变
            bool dataLeader = PureMapMode.Enabled && !actor.isCityLeader() && actor.IsCityLeaderPerson();
            // 纯数据君主为办事落成的实体(isKing 是假，见 KingdomRulers)也照君主穿戴，照他君临的那一国定是皇帝、国王还是地方官
            Kingdom throne = actor.isKing() ? kingdom : KingdomRulers.Active ? KingdomRulers.RealmOf(actor) : null;
            string role = throne != null ? RulerRole(throne)
                : kingdom != null && kingdom.GetHeir() == actor ? "heir"
                : CorpsSystem.IsGeneral(actor) ? "general"
                : dataLeader ? "governor"
                : actor.HasOfficeIdentity() ? "minister"
                : actor.city != null && actor.city.leader == actor ? "governor" : "commoner";
            return LookText(actor.isSexMale(), actor.getAge(), role, throne ?? kingdom, WearOf(actor.data.id), SkinOf(actor), !actor.isAdult());
        }
        catch (Exception)
        {
            return "";
        }
    }

    // 一国之主算什么身份：帝国之主是皇帝；帝国里的行政区(郡、省、节度使…)在游戏里也是一国，主官却是朝廷命官，照地方官
    // (用户 2026-11-12 "官员为什么也是皇帝的冕冠")；别的(含封国之主)是国王
    private static string RulerRole(Kingdom kingdom)
    {
        if (kingdom == null) return "king";
        if (kingdom.IsEmpire()) return "emperor";
        Empire court = kingdom.GetEmpire();
        if (court?.CoreKingdom == null || court.CoreKingdom == kingdom) return "king";
        return kingdom.IsAdministrativeKingdomType() ? "governor" : "king";
    }

    internal static string LookText(bool male, int age, string role, Kingdom kingdom, string wear = "", string skin = "", bool? child = null)
    {
        if (male && (role == "king" || role == "emperor") && kingdom?.GetKingdomType() == KingdomType.Feudalism_papal_state)
            role = "pope";
        bool childFit = child ?? (age >= 0 && age < KinRoster.AdultAge);
        return (male ? "m" : "f") + "|" + Math.Max(0, age) + "|" + role + "|" + RealmNamingSystem.LineOf(kingdom) + "|" +
            (kingdom?.GetRegime()?.type == EmpireCraft.Scripts.Regimes.RegimeType.Modern ? 1 : 0) + "|" + EmpireLawSystem.GetEraTier(kingdom) + "|" +
            wear + "|" + skin + "|" + (BannerSystem.Organized(kingdom) ? 1 : 0) + "|" + CultureService.GetRealmCulture(kingdom) + "|" + (childFit ? 1 : 0);
    }

    // 这个人在地图上的肤色(原版按亚种的表型与深浅给小人上色，见 PhenotypeLibrary.createShades)，六位十六进制；取不到给空，手机照文化配
    private static string SkinOf(Actor actor) => SkinOf(actor.data.phenotype_index, actor.data.phenotype_shade);

    // 没有实体的人照人物表记的表型与深浅(有过实体的照实体记下的，凭空的人随父母族人掷的，见 People.Roll)；长相还没定的给空
    internal static string SkinOf(EmpireCraft.Scripts.Data.Person record) =>
        record != null && (record.bodied || record.dressed) ? SkinOf(record.phenotype, record.shade) : "";

    private static string SkinOf(int phenotype, int shade)
    {
        try
        {
            PhenotypeAsset asset = AssetManager.phenotype_library?.getAssetByPhenotypeIndex(phenotype);
            if (asset?.colors == null || asset.colors.Length == 0) return "";
            Color32 color = asset.colors[Mathf.Clamp(shade, 0, asset.colors.Length - 1)];
            return color.r.ToString("x2") + color.g.ToString("x2") + color.b.ToString("x2");
        }
        catch (Exception)
        {
            return "";
        }
    }

    // 手机按人物编号定脸(见网页的 lookParts)：发人物表的长相种子(Person.seed，建条目时的编号，以后不变——虚拟族人落成换了单位编号，
    // 人物表条目挪到新编号下，种子不变，同一个人落成前后是同一张脸，同游戏里的头像)；没有种子的发单位编号、人物表编号(PersonView.Id)；
    // 都没有给空(手机照外貌依据散列)。都是正数，与点选用的负族谱编号不撞
    internal static string Pid(PersonView person)
    {
        long id = person.Record != null && person.Record.seed > 0 ? person.Record.seed : person.Body?.data?.id ?? person.Id;
        return id > 0 ? id.ToString() : null;
    }

    // 手机上写的国名。改过名的国(自定国名，见 rename_realm)照显示的全称：存名每月按法理重拼，改的名不在那里头
    // (群里 2026-11-12 "我改的国号怎么消失了")；其余照存名
    internal static string NameOf(Kingdom kingdom)
    {
        if (kingdom?.data == null) return "";
        try
        {
            if (kingdom.HasCustomCountryNaming())
            {
                string full = kingdom.GetKingdomFullName();
                if (!string.IsNullOrWhiteSpace(full)) return TerminalIntel.Strip(full);
            }
        }
        catch (Exception)
        {
            // 国号还拼不出来：照存名
        }
        return kingdom.data.name ?? "";
    }

    // 手机舆图上的帝国名：照游戏里显示的全称(共和国按理念挑的"民国""共和国"、军阀时期的称谓、复辟帝号都在里头)。
    // 存名 data.name 是每月按政体拼的"核心名+政体帝国类别"，现代政体那个类别是"现代国家"，直接读就成了"燕现代国家"
    // (用户 2026-11-16 "这个现代国家的后缀是什么鬼")
    private static string EmpireLabel(Empire empire)
    {
        try
        {
            string full = empire.GetEmpireFullName();
            if (!string.IsNullOrWhiteSpace(full)) return full;
        }
        catch (Exception)
        {
            // 国号还拼不出来：照存名
        }
        return empire.data.name ?? "";
    }

    private static string Hex(Color32 color) => "#" + color.r.ToString("x2") + color.g.ToString("x2") + color.b.ToString("x2");

    // ───────── 地图与眼界 ─────────
    // 手机上的舆图是它自己画的(用户 2026-11-12 转来的意见："应该把一些东西放到本地去计算，而不是服务器发包图像过来"
    // "首先服务器发过来地图结构，然后就算每个地块的政治数据，在本地进行计算")。这里只给数据：
    //   · 每块地(TileZone，8×8 格)归哪国、哪座城——就是这一份，变了手机才来取(state 里的 mapStamp)；
    //   · 山川地貌另发一份(TerminalHost.Field 的 /api/terrain)，迷雾变了才重发(这一份里的 ts)；
    //   · 各国属哪个帝国、哪个天下：手机上分层级看(用户 "地图可以像模组一样分层级")。
    // 谁看得见按眼界定：本国、同一帝国、交战国、接壤(隔 BorderGap 块水或无主地也算)的都知道，
    // 眼界到"通达"档时使节到得了的也知道、通达层里有一点往来的算传闻；看得见的国四周 FogRadius 块以内的山川也看得见，其余是迷雾
    // 战线动了(用户 2026-11-16 "而且战线也不是实时推进的")：有人看着的图不等满 SightSeconds，隔 FrontSightSeconds 就重算一回，
    // 占领一片片推进时手机上跟得上；没打仗、没人看着的照旧
    private const float FrontSightSeconds = 5f;

    private static bool SightDue(Seat seat, float now, bool watched) =>
        now >= seat.NextSight || watched && seat.FrontSeen != FrontSystem.TerritoryStamp && now >= seat.NextSight - (SightSeconds - FrontSightSeconds);

    private static void BuildMap(Seat seat)
    {
        Kingdom realm = seat.Realm;
        seat.FrontSeen = FrontSystem.TerritoryStamp;
        ZoneCalculator calc = World.world.zone_calculator;
        int width = calc.zones_total_x, height = calc.zones_total_y;
        if (width < 1 || height < 1) return;
        var owner = new int[width * height];
        var cityAt = new int[width * height];
        var kingdoms = new List<Kingdom>();
        var kingdomIndex = new Dictionary<long, int>();
        var cities = new List<City>();
        var cityIndex = new Dictionary<long, int>();
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            int at = y * width + x;
            owner[at] = -1;
            cityAt[at] = -1;
            TileZone zone = calc.getZone(x, y);
            if (zone == null)
            {
                owner[at] = -2;
                continue;
            }
            City city = zone.city;
            if (city?.data == null || city.isRekt()) city = null;
            Kingdom kingdom = city?.kingdom ?? WildernessSystem.OwnerOf(zone);
            if (kingdom?.data == null || kingdom.isRekt() || kingdom.wild) kingdom = null;
            if (kingdom == null)
            {
                // 没有主的：正中是水的算水域，其余是无主之地
                if (zone.centerTile?.Type == null || zone.centerTile.Type.liquid) owner[at] = -2;
                continue;
            }
            if (!kingdomIndex.TryGetValue(kingdom.getID(), out int kingdomAt))
            {
                kingdomIndex[kingdom.getID()] = kingdomAt = kingdoms.Count;
                kingdoms.Add(kingdom);
            }
            owner[at] = kingdomAt;
            if (city == null) continue;
            if (!cityIndex.TryGetValue(city.getID(), out int cityIdx))
            {
                cityIndex[city.getID()] = cityIdx = cities.Count;
                cities.Add(city);
            }
            cityAt[at] = cityIdx;
        }
        // 被敌军占着的地算占领方的(同游戏里的图，见 SmoothBorders.RealMetaOf)：以前只看城归谁，一座城被一块块打下来在手机上看不出，
        // 要等整城陷落才一下子换色。城号不动(那块地还是那座城的)；beneath 记下城主，占领方这部手机不认得时照城主画
        var beneath = new Dictionary<int, int>();
        for (int i = 0, known = cities.Count; i < known; i++)
        {
            City city = cities[i];
            Dictionary<long, List<int>> occupied = city.GetOrCreate().OccupiedStatus;
            if (occupied == null || occupied.Count == 0 || city.kingdom == null) continue;
            foreach (KeyValuePair<long, List<int>> pair in occupied)
            {
                if (pair.Value == null || pair.Value.Count == 0) continue;
                Kingdom occupier = World.world.kingdoms.get(pair.Key);
                if (occupier?.data == null || occupier.isRekt() || occupier.wild ||
                    !FrontSystem.Hostile(city.kingdom, occupier)) continue;
                if (!kingdomIndex.TryGetValue(occupier.getID(), out int occupierAt))
                {
                    kingdomIndex[occupier.getID()] = occupierAt = kingdoms.Count;
                    kingdoms.Add(occupier);
                }
                foreach (int zoneId in pair.Value)
                {
                    TileZone zone = CorpsSystem.ZoneById(zoneId);
                    if (zone == null || zone.x < 0 || zone.y < 0 || zone.x >= width || zone.y >= height) continue;
                    int at = zone.y * width + zone.x;
                    if (cityAt[at] != i || owner[at] < 0) continue;
                    beneath[at] = owner[at];
                    owner[at] = occupierAt;
                }
            }
        }
        // 没君主的席位(选人时)：realm 为空，天下各国都算已知，不加迷雾
        int self = realm != null && kingdomIndex.TryGetValue(realm.getID(), out int found) ? found : -1;
        // 朝廷还不该知道的叛军：它占的地在图上还算本国的
        if (self >= 0)
            foreach (long hiddenId in seat.Hidden)
                if (kingdomIndex.TryGetValue(hiddenId, out int rebelIndex))
                    for (int cell = 0; cell < owner.Length; cell++)
                        if (owner[cell] == rebelIndex) owner[cell] = self;
        HashSet<int> neighbours = Neighbours(owner, width, height, self);

        // 各国几等：0 本国、1 已知、2 传闻、3 不知
        var tier = new int[kingdoms.Count];
        Empire empire = realm?.GetEmpire();
        var enemies = new HashSet<Kingdom>();
        if (realm != null)
        foreach (War war in realm.getWars())
        {
            if (war?.data == null || war.hasEnded()) continue;
            enemies.Add(war.main_attacker);
            enemies.Add(war.main_defender);
        }
        seat.Known.Clear();
        seat.KnownNames.Clear();
        seat.Rumoured.Clear();
        for (int i = 0; i < kingdoms.Count; i++)
        {
            Kingdom kingdom = kingdoms[i];
            if (kingdom != null && seat.Hidden.Contains(kingdom.getID()))
            {
                tier[i] = 3;
                continue;
            }
            if (i == self) tier[i] = 0;
            else if (kingdom?.data == null || kingdom.isRekt()) tier[i] = 3;
            else if (realm == null || seat.Sight == TerminalIntel.Sight.World || neighbours.Contains(i) || enemies.Contains(kingdom) ||
                     empire != null && kingdom.GetEmpire() == empire) tier[i] = 1;
            else if (seat.Sight == TerminalIntel.Sight.Reach)
                tier[i] = ConnectivitySystem.CanContact(realm, kingdom) == true ? 1
                    : ConnectivitySystem.ContactStrength(realm, kingdom) > 0f ? 2 : 3;
            else tier[i] = 3;
            if (tier[i] == 2) seat.Rumoured.Add(kingdom.getID());
            if (tier[i] != 1) continue;
            seat.Known.Add(kingdom.getID());
            if (!string.IsNullOrEmpty(kingdom.data.name)) seat.KnownNames.Add(kingdom.data.name);
        }

        // 探路的人走过、买来的舆图上画着的地方(见 TerminalHost.Survey)：那里的国至少算有了传闻
        bool charted = seat.Charted.Count > 0 && seat.ChartedW == width && seat.ChartedH == height;
        if (charted)
            foreach (int cell in seat.Charted)
            {
                int who = owner[(height - 1 - cell / width) * width + cell % width];
                if (who < 0 || tier[who] != 3 || kingdoms[who]?.data == null || kingdoms[who].isRekt() || seat.Hidden.Contains(kingdoms[who].getID())) continue;
                tier[who] = 2;
                seat.Rumoured.Add(kingdoms[who].getID());
            }

        // 看得见的国重新编号(行 0 在上：游戏里 y 朝上，这里翻过来)。各国顺带标上属哪个帝国、哪个天下：
        // 手机上按天下、帝国、王国、城四个层级看这张图
        var slot = new int[kingdoms.Count];
        var realms = new JArray();
        var empires = new JArray();
        var worlds = new JArray();
        var empireAt = new Dictionary<Empire, int>();
        var worldAt = new Dictionary<object, int>();
        var sumX = new List<float>();
        var sumY = new List<float>();
        var count = new List<int>();
        for (int i = 0; i < slot.Length; i++)
        {
            slot[i] = -1;
            if (tier[i] > 2 || realms.Count >= TerminalIntel.MaxRealms) continue;
            Kingdom kingdom = kingdoms[i];
            slot[i] = realms.Count;
            var row = new JObject
            {
                ["id"] = kingdom.getID().ToString(), ["name"] = NameOf(kingdom),
                ["color"] = Hex(RealmMiniMap.KingdomColor(kingdom)), ["tier"] = tier[i]
            };
            // 哪位玩家领着(传闻之国不说)
            if (tier[i] <= 1 && PlayerOf(kingdom, seat) is { } player) row["player"] = player;
            Empire court = kingdom.GetEmpire();
            if (court?.data != null)
            {
                if (!empireAt.TryGetValue(court, out int courtAt))
                {
                    empireAt[court] = courtAt = empires.Count;
                    empires.Add(new JObject
                    {
                        ["name"] = TerminalIntel.Strip(EmpireLabel(court)), ["color"] = Hex(RealmMiniMap.KingdomColor(court.CoreKingdom ?? kingdom)),
                        // 帝国之主(核心国)：舆图拉远标着帝国时，点它就落到这一家(见网页 empireHead)
                        ["core"] = court.CoreKingdom?.getID().ToString()
                    });
                }
                row["emp"] = courtAt;
            }
            try
            {
                City heart = (court?.CoreKingdom ?? kingdom).capital;
                var lead = heart == null ? null : TianxiaSystem.LeadOf(heart);
                if (lead != null)
                {
                    if (!worldAt.TryGetValue(lead, out int leadAt))
                    {
                        worldAt[lead] = leadAt = worlds.Count;
                        worlds.Add(new JObject { ["name"] = TerminalIntel.Strip(TianxiaSystem.Name(lead) ?? "") });
                    }
                    row["tx"] = leadAt;
                }
            }
            catch (Exception)
            {
                // 天下还没排好：这一国先不标
            }
            // 帝国之主的图上，帝国的成员(行政区、羁縻、封国)标成本朝之地：手机照本国的颜色画，彼此之间画行政区界
            // (用户 2026-11-12 "地图上也要能看到行政区的边界")
            if (tier[i] == 1 && empire != null && empire.CoreKingdom == realm && court == empire) row["prov"] = true;
            // 国旗(手机上点到这一国，条子上挂它的旗)
            if (tier[i] == 1 && FlagTag(kingdom) is string flagTag) row["ft"] = flagTag;
            // 交战之敌：手机下令时它的城能去(同 FieldDecree 的判法)
            if (realm != null && i != self && kingdom?.data != null && realm.isInWarWith(kingdom))
            {
                row["war"] = true;
                // 是它打过来的：手机上的战争箭头由攻方指向守方(用户 2026-11-12 "开战的时候还是显示箭头和战线吧")
                try
                {
                    foreach (War war in realm.getWars())
                        if (war.getAttackers().Contains(kingdom) && war.getDefenders().Contains(realm))
                        {
                            row["atk"] = true;
                            break;
                        }
                }
                catch (Exception)
                {
                    // 战争正在结束：不标方向
                }
            }
            realms.Add(row);
            sumX.Add(0f);
            sumY.Add(0f);
            count.Add(0);
        }
        // 军情、点选都按这回的编号与几等认国(见 TerminalHost.Field)；朝廷还不知道的叛军算在本国头上
        seat.Slots.Clear();
        seat.SlotTier = new int[realms.Count];
        seat.SlotProv = new bool[realms.Count];
        for (int i = 0; i < slot.Length; i++)
        {
            if (slot[i] < 0) continue;
            seat.Slots[kingdoms[i].getID()] = slot[i];
            seat.SlotTier[slot[i]] = tier[i];
            seat.SlotProv[slot[i]] = realms[slot[i]]["prov"] != null;
        }
        if (self >= 0 && slot[self] >= 0)
            foreach (long hiddenId in seat.Hidden) seat.Slots[hiddenId] = slot[self];
        var cells = new byte[width * height];
        var keep = new bool[cells.Length];
        var reach = new int[cells.Length];
        // 本国各城看得到多远按政令(都城看满)；已知的别国只看得到它的地、往外一块
        var cityReach = new int[cities.Count];
        for (int i = 0; i < cityReach.Length; i++)
        {
            City city = cities[i];
            if (city?.data == null || city.kingdom != realm) continue;
            float control = city == realm.capital || !AdministrativeControlSystem.Known(city) ? 1f : AdministrativeControlSystem.Get(city);
            cityReach[i] = TerminalIntel.CityReach(control, FogRadius);
        }
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            int from = y * width + x, to = (height - 1 - y) * width + x, who = owner[from];
            if (who >= 0 && slot[who] < 0 && beneath.TryGetValue(from, out int holder)) who = holder;
            reach[to] = -1;
            if (who == -2) cells[to] = TerminalIntel.Water;
            else if (who < 0 || slot[who] < 0) cells[to] = TerminalIntel.Wild;
            else
            {
                int index = slot[who];
                cells[to] = (byte)index;
                reach[to] = who == self ? (cityAt[from] >= 0 ? cityReach[cityAt[from]] : 1) : tier[who] == 1 ? 1 : -1;
                keep[to] = tier[who] == 2;
                sumX[index] += x;
                sumY[index] += height - 1 - y;
                count[index]++;
            }
        }
        if (charted)
            foreach (int cell in seat.Charted)
                if (reach[cell] < 0) reach[cell] = 0;
        if (realm != null && seat.Sight != TerminalIntel.Sight.World) TerminalIntel.ApplyFog(cells, reach, keep, width, height);
        for (int i = 0; i < realms.Count; i++)
        {
            realms[i]["n"] = count[i];
            if (count[i] == 0) continue;
            realms[i]["x"] = Math.Round(sumX[i] / count[i], 1);
            realms[i]["y"] = Math.Round(sumY[i] / count[i], 1);
        }
        seat.MapCells = cells;
        seat.MapW = width;
        seat.MapH = height;
        seat.MapTile = Mathf.Max(1, MapBox.width / width);
        // 图上的城，和每块地是哪座城的(两个字节，城多的图一个字节不够)；迷雾里的、不知道的国的不给
        JArray shown = MapCities(seat, cities, out Dictionary<long, int> shownAt, out JObject dejure);
        seat.DetailCities = new HashSet<long>(shownAt.Keys);
        var cityLow = new byte[cells.Length];
        var cityHigh = new byte[cells.Length];
        uint fog = 2166136261u;
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            int from = y * width + x, to = (height - 1 - y) * width + x, index = 0xFFFF;
            bool fogged = cells[to] == TerminalIntel.Fog;
            if (!fogged && cityAt[from] >= 0 && shownAt.TryGetValue(cities[cityAt[from]].getID(), out int at)) index = at;
            cityLow[to] = (byte)index;
            cityHigh[to] = (byte)(index >> 8);
            unchecked
            {
                fog = (fog ^ (fogged ? 1u : 0u)) * 16777619u;
            }
        }
        // 地貌那一份跟着迷雾走：迷雾变了、山川改了，这个数就变，手机见了重新取(见 TerminalHost.Field)
        int terrainVersion = TerrainNow(seat.Watched).Version;
        seat.MapTs = (int)(unchecked(fog * 31u + (uint)terrainVersion) & 0x7fffffff) | 1;
        var json = new JObject
        {
            ["ready"] = true, ["w"] = width, ["h"] = height, ["sight"] = (int)seat.Sight,
            ["cells"] = Convert.ToBase64String(TerminalIntel.Rle(cells)), ["realms"] = realms, ["empires"] = empires, ["worlds"] = worlds,
            ["tile"] = seat.MapTile, ["cities"] = shown, ["dejure"] = dejure, ["ts"] = seat.MapTs,
            ["zc"] = new JArray(Convert.ToBase64String(TerminalIntel.Rle(cityLow)), Convert.ToBase64String(TerminalIntel.Rle(cityHigh)))
        };
        // 没有本国的图(管理员、还没选君主的)：全图的战事，一场一对(攻方主国, 守方主国)，手机在两国最近的两座城之间画箭头
        // (用户 2026-11-15 "管理员模式也能看到谁在打谁, 有箭头的")
        if (realm == null)
        {
            var wars = new JArray();
            var seenPairs = new HashSet<(int, int)>();
            // 战线(用户 2026-11-16 "战线也没显示")：每场战事攻守两边的各国(连同参战的)两两一对，手机把这两国版图相接处描成朱红线
            var fronts = new JArray();
            var seenFronts = new HashSet<(int, int)>();
            foreach (War war in World.world.wars)
            {
                if (war?.data == null || war.hasEnded()) continue;
                Kingdom attacker = war.main_attacker, defender = war.main_defender;
                if (attacker?.data == null || defender?.data == null) continue;
                if (kingdomIndex.TryGetValue(attacker.getID(), out int a) && kingdomIndex.TryGetValue(defender.getID(), out int d) &&
                    slot[a] >= 0 && slot[d] >= 0 && seenPairs.Add((slot[a], slot[d])))
                    wars.Add(new JArray(slot[a], slot[d]));
                try
                {
                    foreach (Kingdom left in war.getAttackers())
                    foreach (Kingdom right in war.getDefenders())
                    {
                        if (fronts.Count >= 2000) break;
                        if (left?.data == null || right?.data == null || !kingdomIndex.TryGetValue(left.getID(), out int l) ||
                            !kingdomIndex.TryGetValue(right.getID(), out int r) || slot[l] < 0 || slot[r] < 0) continue;
                        int lo = Math.Min(slot[l], slot[r]), hi = Math.Max(slot[l], slot[r]);
                        if (lo != hi && seenFronts.Add((lo, hi))) fronts.Add(new JArray(lo, hi));
                    }
                }
                catch (Exception)
                {
                    // 参战名单一时取不到：这一场只画箭头
                }
            }
            if (wars.Count > 0) json["warPairs"] = wars;
            if (fronts.Count > 0) json["frontPairs"] = fronts;
        }
        City capital = realm?.capital;
        if (capital?.data != null && !capital.isRekt())
        {
            (double cx, double cy) = CellOf(seat, capital.city_center.x, capital.city_center.y);
            json["capital"] = new JArray(cx, cy);
        }
        string text = json.ToString(Newtonsoft.Json.Formatting.None);
        // 同上回一样就不算新图：手机见 state 里的 mapStamp 变了才来取
        if (text != seat.MapBody)
        {
            seat.MapBody = text;
            seat.MapStamp++;
            json["stamp"] = seat.MapStamp;
            seat.MapJson = json.ToString(Newtonsoft.Json.Formatting.None);
        }
    }

    // 本国的格往外走，隔着水、无主地至多 BorderGap 格碰到的国
    private static HashSet<int> Neighbours(int[] owner, int width, int height, int self)
    {
        var neighbours = new HashSet<int>();
        if (self < 0) return neighbours;
        var distance = new int[owner.Length];
        var queue = new Queue<int>();
        for (int i = 0; i < owner.Length; i++)
        {
            distance[i] = owner[i] == self ? 0 : -1;
            if (owner[i] == self) queue.Enqueue(i);
        }
        while (queue.Count > 0)
        {
            int at = queue.Dequeue(), d = distance[at], x = at % width, y = at / width;
            if (x > 0) Visit(at - 1);
            if (x + 1 < width) Visit(at + 1);
            if (y > 0) Visit(at - width);
            if (y + 1 < height) Visit(at + width);

            void Visit(int next)
            {
                if (distance[next] >= 0) return;
                int who = owner[next];
                if (who >= 0)
                {
                    neighbours.Add(who);
                    return;
                }
                if (d >= BorderGap) return;
                distance[next] = d + 1;
                queue.Enqueue(next);
            }
        }
        return neighbours;
    }
}
